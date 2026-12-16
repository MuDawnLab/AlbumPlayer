using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// A new video made from one: parts taken out of it, only one part of it kept, only a box of its picture kept, or
/// those together. The original is only read. What is kept is joined into one file in its order.
/// </summary>
public sealed record VideoEdit {
    /// <summary>The file the user saw when requesting an in-place edit. Kept while the job waits.</summary>
    public FileFacts? Seen { get; init; }
    /// <summary>The parts taken out, in order, none touching another (<see cref="RemovedParts"/>).</summary>
    public IReadOnlyList<Part> Removed { get; init; } = [];
    /// <summary>Only this part is kept (null: the whole video).</summary>
    public Part? Within { get; init; }
    /// <summary>The box of the picture that is kept, in parts of the upright picture (null: all of it), and the box's turn.</summary>
    public CropFraction? Crop { get; init; }
    public double Turn { get; init; }
    /// <summary>Explicitly picked parts of the video to join in this order. When non-empty, these parts are used directly (preserving order and duplicates) instead of <see cref="Removed"/>/<see cref="Within"/>.</summary>
    public IReadOnlyList<Part> Kept { get; init; } = [];

    /// <summary>The picked parts (<see cref="Kept"/>) are each saved as a new file of their own instead of joined.</summary>
    public bool OneByOne { get; init; }
    /// <summary>The subtitles shown, drawn into the new video's pictures (null: none).</summary>
    public SubtitleBurn? Burn { get; init; }

    public bool Boxed => Crop != null;
    public bool JoinedParts => Kept.Count > 0;
}

/// <summary>
/// The parts of a video marked to be taken out: a part marked with ' twice is added with [Take this part out], as many
/// as the person likes. Parts that touch or overlap are one.
/// </summary>
public sealed class RemovedParts {
    readonly List<Part> parts = new();

    public IReadOnlyList<Part> All => parts;
    public int Count => parts.Count;

    public void Clear() => parts.Clear();

    /// <summary>Adds a part; the ones it touches or overlaps become one with it.</summary>
    public void Add(Part part) {
        double a = part.StartMs, b = part.EndMs;
        for (int i = parts.Count - 1; i >= 0; i--) {
            var p = parts[i];
            if (p.EndMs < a || p.StartMs > b) continue;
            a = Math.Min(a, p.StartMs);
            b = Math.Max(b, p.EndMs);
            parts.RemoveAt(i);
        }
        int at = parts.FindIndex(p => p.StartMs > a);
        parts.Insert(at < 0 ? parts.Count : at, new Part(a, b));
    }

    /// <summary>Takes one away again (it is kept in the new file after all) and says which it was.</summary>
    public Part RemoveAt(int index) {
        var part = parts[index];
        parts.RemoveAt(index);
        return part;
    }

    /// <summary>The marks as they were (the same file is on again).</summary>
    public void Restore(IEnumerable<Part> kept) {
        parts.Clear();
        foreach (var part in kept) if (part.IsValid) Add(part);
    }
}

/// <summary>Where a part marked to be taken out is on the bar, and from where it stays in the new file all the same (with the quality as
/// it is, the part after it begins on the key picture before its end: <see cref="EditRules.Pieces"/>). Null: none of it stays.</summary>
public readonly record struct RemovedMark(double StartMs, double EndMs, double? StaysFromMs);

/// <summary>
/// What FFmpeg is asked to make a new video of the parts that are kept, and how those parts are found. Nothing here touches a file.
///
/// With the quality as it is, each part that is kept is copied on its own (<see cref="CutRules.CopyArguments"/>: it begins on the key
/// picture at or before its start), into a hidden file beside the new one, and the copies are then put one after the other into the
/// new file, still without making a picture again (FFmpeg's concat). Exactly, every part is read from its very start to its very end
/// and made again as one H.264 MP4 (the concat filter), with the box cut out first when there is one.
/// </summary>
public static class EditRules {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A part shorter than this is not kept (nothing a person would see).</summary>
    public const double ShortestKeptMs = 100;

    /// <summary>The parts of a video this long that are kept: those of <paramref name="within"/> (the whole video when null) that are not
    /// taken out, in order. Empty when nothing is left.</summary>
    public static List<Part> Kept(IReadOnlyList<Part> removed, double durationMs, Part? within = null) {
        double from = Math.Max(0, within?.StartMs ?? 0), to = Math.Min(durationMs, within?.EndMs ?? durationMs);
        var kept = new List<Part>();
        if (!(to > from)) return kept;
        double at = from;
        foreach (var part in removed.OrderBy(p => p.StartMs)) {
            if (part.EndMs <= at) continue;
            if (part.StartMs >= to) break;
            if (part.StartMs - at >= ShortestKeptMs) kept.Add(new Part(at, part.StartMs));
            at = Math.Max(at, part.EndMs);
            if (at >= to) break;
        }
        if (to - at >= ShortestKeptMs) kept.Add(new Part(at, to));
        return kept;
    }

    /// <summary>The explicitly picked parts clamped to a video this long, preserving their chosen order and duplicates.</summary>
    public static List<Part> Picked(IReadOnlyList<Part> picked, double durationMs) {
        var kept = new List<Part>(picked.Count);
        if (!(durationMs > 0)) return kept;
        foreach (var part in picked) {
            double a = Math.Clamp(part.StartMs, 0, durationMs), b = Math.Clamp(part.EndMs, 0, durationMs);
            if (b - a >= ShortestKeptMs) kept.Add(new Part(a, b));
        }
        return kept;
    }

    /// <summary>One part copied with the quality as it is: asked from <see cref="StartMs"/> to <see cref="EndMs"/>, it really begins at
    /// <see cref="FromMs"/> (the key picture at or before its start).</summary>
    public readonly record struct Piece(double StartMs, double EndMs, double FromMs) {
        public double LengthMs => EndMs - FromMs;
    }

    /// <summary>
    /// The kept parts as they are copied with the quality as it is. <paramref name="keys"/>[i] is the key picture at or before the start
    /// of <paramref name="kept"/>[i] (null: not known, taken to be the start itself). A part whose copy would begin before the part before
    /// it ends (its key picture is not after the end of what was taken out between them) is copied together with that part: what was to
    /// be taken out there stays, rather than coming twice.
    /// </summary>
    public static List<Piece> Pieces(IReadOnlyList<Part> kept, IReadOnlyList<double?> keys) {
        var pieces = new List<Piece>();
        for (int i = 0; i < kept.Count; i++) {
            double from = Math.Min(kept[i].StartMs, keys.Count > i && keys[i] is { } key ? Math.Max(0, key) : kept[i].StartMs);
            if (pieces.Count > 0 && from <= pieces[^1].EndMs + 1) {
                pieces[^1] = pieces[^1] with { EndMs = kept[i].EndMs };
                continue;
            }
            pieces.Add(new Piece(kept[i].StartMs, kept[i].EndMs, from));
        }
        return pieces;
    }

    /// <summary>Each picked part as its own independent copied piece in the exact order chosen (no merging across overlapping, repeated, or reordered parts).</summary>
    public static List<Piece> PickedPieces(IReadOnlyList<Part> kept, IReadOnlyList<double?> keys) {
        var pieces = new List<Piece>(kept.Count);
        for (int i = 0; i < kept.Count; i++) {
            double from = Math.Min(kept[i].StartMs, keys.Count > i && keys[i] is { } key ? Math.Max(0, key) : kept[i].StartMs);
            pieces.Add(new Piece(kept[i].StartMs, kept[i].EndMs, from));
        }
        return pieces;
    }

    /// <summary>How much of what was taken out stays all the same in pieces copied with the quality as it is (what lies between the
    /// asked starts and the key pictures, and whole parts that could not be taken out).</summary>
    public static double StayedMs(IReadOnlyList<Part> kept, IReadOnlyList<Piece> pieces) =>
        Math.Max(0, pieces.Sum(p => p.LengthMs) - kept.Sum(p => p.LengthMs));

    /// <summary>The file FFmpeg's concat reads: the copies one after the other. Its lines are "file '…'", with ' written as '\''.</summary>
    public static string ConcatList(IEnumerable<string> files) {
        var b = new StringBuilder();
        foreach (string file in files) b.Append("file '").Append(file.Replace("'", "'\\''")).Append("'\n");
        return b.ToString();
    }

    /// <summary>The copies put one after the other into <paramref name="temp"/> (hidden, there already: "-truncate 0"), without making a
    /// picture again. <paramref name="way"/> as in <see cref="CutRules.Maps"/>. <paramref name="notes"/>: "-metadata" arguments with the
    /// original's notes (the date it was taken), which the joining does not carry by itself; "" for none.</summary>
    public static string JoinArguments(string list, string temp, int way, string notes, string sound = "") =>
        "-v error -nostdin -y -f concat -safe 0 -i " + Quote(list) + " " + CutRules.Maps(way) + " -c copy" + SoundRules.CopyOrMake(sound, temp) + " -ignore_unknown" + notes +
        (CopiesNotes(temp) ? " -movflags use_metadata_tags" : "") + " -avoid_negative_ts make_zero -truncate 0 -progress pipe:1 -nostats " + Quote(temp);

    // Writers that keep the notes of the original only when asked to: the MP4 family (as CutRules).
    static bool CopiesNotes(string file) => Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".3gp" or ".3g2";

    /// <summary>ffprobe: the notes of the whole file ("TAG:creation_time=…" lines).</summary>
    public static string NotesArguments(string source) => "-v error -show_entries format_tags -of default=nw=1 " + Quote(source);

    /// <summary>The notes worth carrying into a new file as "-metadata" arguments: when and where it was taken, and the like; not the
    /// ones a writer puts there itself (which program wrote it, the kind of file).</summary>
    public static string NotesFrom(string probed) {
        var b = new StringBuilder();
        foreach (string raw in probed.Split('\n')) {
            string line = raw.Trim();
            if (!line.StartsWith("TAG:", StringComparison.Ordinal)) continue;
            int cut = line.IndexOf('=');
            if (cut <= 4) continue;
            string key = line[4..cut], value = line[(cut + 1)..];
            if (value.Length == 0 || key.Length > 64 || value.Length > 512 || key.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' or ':'))) continue;
            if (key.ToLowerInvariant() is "encoder" or "major_brand" or "minor_version" or "compatible_brands" or "handler_name" or "vendor_id" or "duration") continue;
            b.Append(" -metadata ").Append(Quote(key + "=" + value));
        }
        return b.ToString();
    }

    /// <summary>ffprobe: whether the file has sound (a line for each sound stream).</summary>
    public static string SoundArguments(string source) => "-v error -select_streams a -show_entries stream=index -of csv=p=0 " + Quote(source);

    /// <summary>
    /// Exactly: each kept part is read from its very start for its very length (an input of its own: only those parts are read), they
    /// are joined (FFmpeg's concat filter, the sound with them when the video has sound), and the pictures go through
    /// <paramref name="chain"/> (the box, an even size, NV12) to the encoder. One H.264 MP4 with AAC sound. Subtitles are not taken.
    /// </summary>
    /// <param name="burns">For each kept part, the filters that draw its subtitles before the parts are joined ("" or null: none).</param>
    public static string ExactArguments(string source, string temp, IReadOnlyList<Part> kept, bool sound, string chain, string encoder, string soundChain = "",
        IReadOnlyList<string>? burns = null) {
        var b = new StringBuilder("-v error -nostdin -y");
        foreach (var part in kept) b.Append(" -ss ").Append(Seconds(part.StartMs)).Append(" -t ").Append(Seconds(part.LengthMs)).Append(" -i ").Append(Quote(source));
        b.Append(" -filter_complex ").Append(Quote(ExactGraph(kept.Count, sound, chain, soundChain, burns)));
        b.Append(" -map [v]").Append(sound ? " -map [a]" : "").Append(" -sn -dn ").Append(encoder);
        if (sound) b.Append(" -c:a aac -b:a 192k");
        b.Append(" -map_metadata 0 -movflags use_metadata_tags -truncate 0 -progress pipe:1 -nostats -f mp4 ").Append(Quote(temp));
        return b.ToString();
    }

    /// <summary>The filter graph of <see cref="ExactArguments"/>: [v] the pictures, [a] the sound.</summary>
    public static string ExactGraph(int parts, bool sound, string chain, string soundChain = "", IReadOnlyList<string>? burns = null) {
        string heard = soundChain.Length > 0 ? soundChain : "anull";
        string Burn(int i) => burns != null && i < burns.Count ? burns[i] : "";
        if (parts <= 1) return "[0:V:0]" + (Burn(0).Length > 0 ? Burn(0) + "," : "") + chain + "[v]" + (sound ? ";[0:a:0]" + heard + "[a]" : "");
        var b = new StringBuilder();
        for (int i = 0; i < parts; i++)
            if (Burn(i).Length > 0) b.Append('[').Append(i.ToString(Inv)).Append(":V:0]").Append(Burn(i)).Append("[s").Append(i.ToString(Inv)).Append("];");
        for (int i = 0; i < parts; i++)
            b.Append(Burn(i).Length > 0 ? "[s" + i.ToString(Inv) + "]" : "[" + i.ToString(Inv) + ":V:0]").Append(sound ? "[" + i.ToString(Inv) + ":a:0]" : "");
        b.Append("concat=n=").Append(parts.ToString(Inv)).Append(":v=1:a=").Append(sound ? "1" : "0").Append("[j]").Append(sound ? (soundChain.Length > 0 ? "[ja]" : "[a]") : "");
        b.Append(";[j]").Append(chain).Append("[v]");
        if (sound && soundChain.Length > 0) b.Append(";[ja]").Append(soundChain).Append("[a]");
        return b.ToString();
    }

    /// <summary>What the pictures go through before Windows' encoder when a box of them is kept: the box cut out as a thumbnail's is
    /// (<see cref="FilterText.Cut"/>), at its own size made even, then the matrix and NV12 (<see cref="FilterText.ForH264"/>). The size of
    /// the new video comes with it.</summary>
    /// <param name="burn">The filters that draw the subtitles, on the box as it is cut out ("": none).</param>
    public static (string Chain, int Width, int Height) BoxChain(int uprightWidth, int uprightHeight, CropFraction crop, double turn, string? untagged, string burn = "") {
        var plan = CoverPlan.From(uprightWidth, uprightHeight, crop, turn, int.MaxValue / 4).Inside();
        var (w, h) = plan.ClipSize;
        var steps = FilterText.Cut(plan, w, h);
        if (burn.Length > 0) steps.Add(burn);
        steps.AddRange(FilterText.ForH264(w, h, untagged));
        return (FilterText.Chain(steps), w, h);
    }

    // ----- joining several videos into one -----

    /// <summary>ffprobe: what decides whether videos can be joined without making a picture again: each video and sound stream's kind,
    /// size, layout and rate.</summary>
    public static string KindArguments(string source) =>
        "-v error -show_entries stream=codec_type,codec_name,profile,width,height,pix_fmt,sample_rate,channels -of csv=p=0 " + Quote(source);

    /// <summary>The video and sound lines of <see cref="KindArguments"/>'s answer, with the file's turn and its kind of file: two videos
    /// with the same one can be joined with the quality as it is.</summary>
    public static string KindOf(string probed, int rotation, string file) {
        var lines = probed.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("video,", StringComparison.Ordinal) || l.StartsWith("audio,", StringComparison.Ordinal));
        return Path.GetExtension(file).ToLowerInvariant() + "|" + rotation.ToString(Inv) + "|" + string.Join("|", lines);
    }

    /// <summary>
    /// Made again: every video as big as the first (the whole picture kept, black bars where the shape differs), each with its own sound
    /// or silence as long as it, joined in their order, one H.264 MP4. <paramref name="untagged"/>[i] as in <see cref="FilterText.ToRgb"/>.
    /// </summary>
    public static string JoinExactArguments(IReadOnlyList<string> sources, IReadOnlyList<double> lengthsMs, IReadOnlyList<bool> sounds,
        IReadOnlyList<string?> untagged, string temp, int width, int height, string encoder) {
        bool sound = sounds.Any(s => s);
        string matrix = FilterText.MatrixFor(width, height);
        var b = new StringBuilder("-v error -nostdin -y");
        foreach (string source in sources) b.Append(" -i ").Append(Quote(source));
        var graph = new StringBuilder();
        for (int i = 0; i < sources.Count; i++) {
            string n = i.ToString(Inv);
            graph.Append('[').Append(n).Append(":V:0]scale=").Append(width.ToString(Inv)).Append(':').Append(height.ToString(Inv))
                .Append(":force_original_aspect_ratio=decrease:force_divisible_by=2:")
                .Append(untagged.Count > i && untagged[i] is { } u ? "in_color_matrix=" + u + ":" : "")
                .Append("out_color_matrix=").Append(matrix).Append(":out_range=tv,pad=").Append(width.ToString(Inv)).Append(':').Append(height.ToString(Inv))
                .Append(":(ow-iw)/2:(oh-ih)/2:black,setsar=1,format=nv12[v").Append(n).Append("];");
            if (!sound) continue;
            if (sounds[i]) graph.Append('[').Append(n).Append(":a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a").Append(n).Append("];");
            else graph.Append("anullsrc=r=48000:cl=stereo,atrim=duration=").Append(Seconds(Math.Max(1, lengthsMs[i]))).Append("[a").Append(n).Append("];");
        }
        for (int i = 0; i < sources.Count; i++) graph.Append("[v").Append(i.ToString(Inv)).Append(']').Append(sound ? "[a" + i.ToString(Inv) + "]" : "");
        graph.Append("concat=n=").Append(sources.Count.ToString(Inv)).Append(":v=1:a=").Append(sound ? "1" : "0").Append("[v]").Append(sound ? "[a]" : "");
        b.Append(" -filter_complex ").Append(Quote(graph.ToString())).Append(" -map [v]").Append(sound ? " -map [a]" : "").Append(" -sn -dn ").Append(encoder);
        if (sound) b.Append(" -c:a aac -b:a 192k");
        b.Append(" -map_metadata 0 -movflags use_metadata_tags -truncate 0 -progress pipe:1 -nostats -f mp4 ").Append(Quote(temp));
        return b.ToString();
    }

    static string Seconds(double ms) => Math.Max(0, ms / 1000).ToString("0.######", Inv);
    static string Quote(string argument) => "\"" + argument.Replace("\"", "\\\"") + "\"";
}
