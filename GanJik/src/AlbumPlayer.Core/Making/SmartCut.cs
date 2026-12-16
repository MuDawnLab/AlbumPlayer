using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AlbumPlayer.Core;

/// <summary>The two kinds of video a part can be cut "quickly and exactly" from.</summary>
/// <summary>How a part of a video is made: copied as it is (it may begin a little earlier), made again whole, or made again only near
/// the cuts with the rest copied (it falls back to made again whole when this video or this PC can't).</summary>
public enum CutHow { Copy, Exact, Quick }

public enum SmartCodec { None, H264, Hevc }

/// <summary>One packet of the video stream as ffprobe lists it, in the order it is stored (decode order). Times in seconds on the
/// file's own clock.</summary>
public readonly record struct VideoPacket(double Pts, double Dts, bool Key);

/// <summary>One stretch of a part: made again (the pictures before the first key picture of the part, and after its last one) or copied
/// as it is (from that first key picture to that last one). <see cref="From"/> and <see cref="To"/> are on the original's clock in seconds;
/// <see cref="Frames"/> is how many pictures a made stretch has (a copied one: how many it should have, -1 when the packets between were not read).</summary>
public readonly record struct SmartPiece(bool Made, double From, double To, int Frames) {
    public double Seconds => To - From;
}

/// <summary>How one part is cut: where it really begins and ends (the first picture at or after the times asked, so the new video begins on the
/// very picture that was chosen), its stretches, the distance between a copied key picture's showing time and its decoding time, the room in
/// front of the part's last key picture, and the last picture before that key picture (to check the copied stretch).</summary>
public sealed record SmartPlan(double Start, double End, IReadOnlyList<SmartPiece> Pieces, double Lead, double Gap, double LastBeforeEndKey, double FrameSeconds);

/// <summary>
/// The fast and exact cut (the third way of "구간을 자를 때"; LosslessCut and Bandicut call it a smart cut): a copied video can only begin on a
/// key picture, so only the pictures from the chosen start to the next key picture and from the last key picture to the chosen end are made
/// again, with the same kind of video as the original (H.264 or HEVC, the same profile, level, size, picture format, rate, clock and colours),
/// and everything between them is copied as it is. The stretches are written as MPEG-TS (which keeps both clocks of every packet and carries
/// the parameter sets in the stream), joined by FFmpeg's concat reader, and the sound is made again in one piece for the whole new video, so it
/// can't slip at the joins. Nothing here touches a file: the arguments, and the reading of what the tools answer.
///
/// What makes the joins hold (each found with made-up and Pexels videos, see the tests):
///  - a key picture is used only when nothing stored after it is shown before it and nothing stored before it is shown after it (a "clean"
///    key picture; an open-GOP key picture is passed over);
///  - the made stretches have no B pictures, and their decoding clock is their showing clock moved back by the copied key picture's lead, so
///    the decoding clock never goes back at a join (the lead must be smaller than the room before the last key picture);
///  - the made stretches carry the original's colour notes exactly as its bitstream has them (not as the container says), or players see the
///    colours change at a join;
///  - a picture stored lying on its side is made lying on its side (-noautorotate), and the turn note is put on the whole new video;
///  - HEVC parameter sets are kept in the stream (hev1), since an hvc1 file may hold one set only and the made stretches have their own.
/// </summary>
public static class SmartCut {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The kinds of file the new video can be written as (the original's own kind).</summary>
    public static bool FileKindFits(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".mkv";

    static bool MovFamily(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov";

    public static SmartCodec CodecOf(string? name) => name switch { "h264" => SmartCodec.H264, "hevc" => SmartCodec.Hevc, _ => SmartCodec.None };

    // ----- reading the packets and planning -----

    /// <summary>ffprobe: the first video stream's packets between two times on the file's clock (seconds), their times and flags only.</summary>
    public static string PacketArguments(string source, double from, double to) =>
        "-v error -select_streams V:0 -read_intervals " + S(Math.Max(0, from)) + "%" + S(Math.Max(0, to)) +
        " -show_entries packet=pts_time,dts_time,flags -of csv=p=0 " + Q(source);

    /// <summary>ffprobe's "pts_time,dts_time,flags" lines as packets. A packet flagged to be thrown away ("_D_") is left out.</summary>
    public static List<VideoPacket> Packets(string csv) {
        var list = new List<VideoPacket>();
        foreach (string raw in csv.Split('\n')) {
            string[] p = raw.Trim().Split(',');
            if (p.Length < 3) continue;
            string flags = p[2];
            if (flags.Length > 1 && flags[1] == 'D') continue;
            if (!Number(p[0], out double pts)) continue;
            if (!Number(p[1], out double dts)) dts = pts;
            list.Add(new VideoPacket(pts, dts, flags.Length > 0 && flags[0] == 'K'));
        }
        return list;
    }

    // How far back and ahead in storing order a picture's neighbours are looked at (more than any encoder reorders).
    const int Reach = 32;

    /// <summary>The key pictures a copy can begin on: nothing stored before is shown after, nothing stored after is shown before.</summary>
    public static List<double> CleanKeys(IReadOnlyList<VideoPacket> packets) {
        var keys = new List<double>();
        for (int j = 0; j < packets.Count; j++) {
            if (!packets[j].Key) continue;
            double t = packets[j].Pts;
            bool clean = true;
            for (int i = Math.Max(0, j - Reach); i < j && clean; i++) clean = packets[i].Pts < t - 1e-6;
            for (int i = j + 1; i < Math.Min(packets.Count, j + 1 + Reach) && clean; i++) clean = packets[i].Pts >= t - 1e-6;
            if (clean) keys.Add(t);
        }
        return keys;
    }

    /// <summary>The time from one picture to the next (the middle of the steps), or 1/30 second when it can't be told.</summary>
    public static double FrameSeconds(IReadOnlyList<VideoPacket> packets) {
        var times = packets.Select(p => p.Pts).Distinct().OrderBy(t => t).ToList();
        var steps = new List<double>();
        for (int i = 1; i < times.Count; i++) if (times[i] - times[i - 1] > 1e-6) steps.Add(times[i] - times[i - 1]);
        if (steps.Count == 0) return 1 / 30.0;
        steps.Sort();
        return steps[steps.Count / 2];
    }

    /// <summary>The plan for one part from <paramref name="start"/> to <paramref name="end"/> (seconds on the file's clock; the end not included).
    /// <paramref name="nearStart"/> are the packets from a little before the start, <paramref name="nearEnd"/> those from before the end to a
    /// little after it (the same list when the part is short). <paramref name="madeAtMost"/>: the longest part that is made again whole when no key
    /// picture is found in it. Null when the part can't be cut this way.</summary>
    public static SmartPlan? Plan(IReadOnlyList<VideoPacket> nearStart, IReadOnlyList<VideoPacket> nearEnd, double start, double end, double madeAtMost) {
        if (nearStart.Count == 0 || nearEnd.Count == 0) return null;
        double fd = FrameSeconds(nearStart);
        var all = nearStart.Concat(nearEnd).Select(p => p.Pts).Distinct().OrderBy(t => t).ToList();
        var late = nearEnd.Select(p => p.Pts).Distinct().OrderBy(t => t).ToList();
        const double Eps = 0.001;
        double a = all.FirstOrDefault(t => t >= start - Eps, double.NaN);
        if (double.IsNaN(a)) return null;
        double b = late.FirstOrDefault(t => t >= end - Eps, double.NaN);
        // (Past the last picture: the end of the file.)
        if (double.IsNaN(b)) b = late[^1] + fd;
        if (b <= a + 1e-6) return null;
        int Count(double x, double y) => all.Count(t => t >= x - 1e-6 && t < y - 1e-6);

        double? k1 = CleanKeys(nearStart).Where(k => k >= a - 1e-6 && k < b - 1e-6).Select(k => (double?)k).FirstOrDefault();
        double? k2 = CleanKeys(nearEnd).Where(k => k >= a - 1e-6 && k <= b + 1e-6).Select(k => (double?)k).LastOrDefault();
        if (k1 is not { } first || k2 is not { } last || last < first - 1e-6) {
            if (b - a > madeAtMost) return null;
            return new SmartPlan(a, b, [new SmartPiece(true, a, b, Count(a, b))], 0, double.PositiveInfinity, a, fd);
        }
        // One key picture inside and nothing to copy: the two made stretches either side of it are made as one (one encoder start,
        // one check, the same pictures).
        if (last <= first + 1e-6 && first > a + 1e-6 && b > last + 1e-6)
            return new SmartPlan(a, b, [new SmartPiece(true, a, b, Count(a, b))], 0, double.PositiveInfinity, a, fd);
        var pieces = new List<SmartPiece>();
        if (first > a + 1e-6) pieces.Add(new SmartPiece(true, a, first, Count(a, first)));
        double lead = 0, gap = double.PositiveInfinity, lastBefore = first;
        if (last > first + 1e-6) {
            bool read = nearStart.Any(p => p.Pts >= last - 1e-6) || ReferenceEquals(nearStart, nearEnd);
            pieces.Add(new SmartPiece(false, first, last, read ? Count(first, last) : -1));
            int at = nearStart.ToList().FindIndex(p => Math.Abs(p.Pts - first) < 1e-6);
            lead = at < 0 ? 0 : Math.Max(0, nearStart[at].Pts - nearStart[at].Dts);
            int j = nearEnd.ToList().FindIndex(p => Math.Abs(p.Pts - last) < 1e-6);
            // (The packet stored before the last key picture is not among those read: without reordering it is at least a picture before.)
            gap = j > 0 ? last - nearEnd[j - 1].Dts : j == 0 && nearEnd[0].Pts - nearEnd[0].Dts < 1e-6 ? fd : 0;
            lastBefore = late.Where(t => t < last - 1e-6).DefaultIfEmpty(first).Max();
        }
        if (b > last + 1e-6) pieces.Add(new SmartPiece(true, last, b, Count(last, b)));
        return new SmartPlan(a, b, pieces, lead, gap, lastBefore, fd);
    }

    /// <summary>The lead every made stretch of a new video is given (the largest lead of its copied stretches), or null when the decoding clock
    /// would go back at some join: a copied stretch must end with more room before its end than whatever follows begins with (a made stretch
    /// begins the lead before its first picture, a copied one its own key picture's lead before it). Parts follow one another as listed.</summary>
    public static double? LeadFor(IReadOnlyList<SmartPlan> plans) {
        double lead = plans.Count == 0 ? 0 : plans.Max(p => p.Lead);
        var stretches = plans.SelectMany(plan => plan.Pieces.Select(piece => (piece.Made, plan.Lead, plan.Gap))).ToList();
        for (int i = 0; i + 1 < stretches.Count; i++) {
            if (stretches[i].Made) continue;
            double next = stretches[i + 1].Made ? lead : stretches[i + 1].Lead;
            if (!(next < stretches[i].Gap - 1e-6)) return null;
        }
        return lead;
    }

    // ----- what the bitstream says about itself -----

    /// <summary>FFmpeg: the first packet's headers written out field by field (trace_headers; the parameter sets and the VUI).</summary>
    public static string HeadersArguments(string file) =>
        "-hide_banner -nostdin -v info -i " + Q(file) + " -map 0:V:0 -c copy -frames:v 1 -bsf:v trace_headers -f null -";

    static readonly Regex Field = new(@"\]\s+\d+\s+([A-Za-z_][A-Za-z0-9_]*)\s+[01]+\s+=\s+(-?\d+)", RegexOptions.CultureInvariant);

    /// <summary>Each field's first value (the parameter sets come first).</summary>
    public static Dictionary<string, int> Fields(string trace) {
        var fields = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string line in trace.Split('\n')) {
            var m = Field.Match(line);
            if (m.Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, Inv, out int v)) fields.TryAdd(m.Groups[1].Value, v);
        }
        return fields;
    }

    /// <summary>What a stream's parameter sets say that the made stretches must say the same way.</summary>
    public sealed record Headers(int Profile, int Level, int Chroma, int BitDepth, bool Interlaced, bool SignalType, int VideoFormat, int FullRange,
        bool ColourDescription, int Primaries, int Transfer, int Matrix) {
        /// <summary>The colours as a player takes them (unsaid: limited range, unspecified).</summary>
        public (int Range, int Primaries, int Transfer, int Matrix) Colours =>
            (SignalType ? FullRange : 0, ColourDescription ? Primaries : 2, ColourDescription ? Transfer : 2, ColourDescription ? Matrix : 2);

        /// <summary>Whether a made stretch with these headers can stand beside the original's pictures.</summary>
        public bool Fits(Headers other) =>
            Profile == other.Profile && Level == other.Level && Chroma == other.Chroma && BitDepth == other.BitDepth && Interlaced == other.Interlaced && Colours == other.Colours;

        public override string ToString() =>
            $"profile {Profile}, level {Level}, chroma {Chroma}, {8 + BitDepth} bit{(Interlaced ? ", interlaced" : "")}, colours {Colours}";
    }

    public static Headers? HeadersOf(string trace, SmartCodec codec) {
        var f = Fields(trace);
        int Get(string name, int otherwise) => f.TryGetValue(name, out int v) ? v : otherwise;
        string profile = codec == SmartCodec.Hevc ? "general_profile_idc" : "profile_idc";
        string level = codec == SmartCodec.Hevc ? "general_level_idc" : "level_idc";
        if (!f.ContainsKey(profile) || !f.ContainsKey(level)) return null;
        bool interlaced = codec == SmartCodec.Hevc ? Get("field_seq_flag", 0) == 1 : Get("frame_mbs_only_flag", 1) == 0;
        return new Headers(f[profile], f[level], Get("chroma_format_idc", 1), Get("bit_depth_luma_minus8", 0), interlaced,
            Get("video_signal_type_present_flag", 0) == 1, Get("video_format", 5), Get("video_full_range_flag", 0),
            Get("colour_description_present_flag", 0) == 1, Get("colour_primaries", 2), Get("transfer_characteristics", 2), Get("matrix_coefficients", 2));
    }

    /// <summary>Whether the made stretches can be of this kind at all (4:2:0 pictures, 8 bits, or 10 bits for HEVC; not interlaced).</summary>
    public static bool CanMake(SmartCodec codec, Headers headers) =>
        headers.Chroma == 1 && !headers.Interlaced &&
        (codec == SmartCodec.H264 ? headers.BitDepth == 0 && headers.Profile is 66 or 77 or 100
            : codec == SmartCodec.Hevc && (headers.BitDepth == 0 && headers.Profile is 1 or 2 || headers.BitDepth == 2 && headers.Profile == 2));

    // ----- making the stretches -----

    /// <summary>The encoders a stretch is made with, in the order they are tried.</summary>
    public enum Encoder { H264WindowsHardware, H264WindowsSoftware, H264OpenH264, HevcWindowsHardware, HevcIntel }

    /// <summary>The HEVC encoders for this many bits (Windows' own encoder makes 8 bits only). The bundled build's software HEVC encoder
    /// (Kvazaar) is not used: it ended with an access violation on every Full HD video it was tried on.</summary>
    public static IReadOnlyList<Encoder> HevcOrder(int bitDepthMinus8) =>
        bitDepthMinus8 == 0 ? [Encoder.HevcWindowsHardware, Encoder.HevcIntel] : [Encoder.HevcIntel];

    public static bool IsHardware(Encoder e) => e is Encoder.H264WindowsHardware or Encoder.HevcWindowsHardware or Encoder.HevcIntel;

    /// <summary>The crf-like number for a quality of 0..100 (90 ≈ crf 17, as <see cref="H264.QualityForCrf"/> was measured).</summary>
    public static int CrfFor(int quality) => Math.Clamp((int)Math.Round(17 + (90 - quality) / 2.5), 1, 51);

    /// <summary>The encoder's part of the command line: no B pictures, one key picture only (the stretch is shorter than a group), the
    /// original's profile. <paramref name="quality"/> 0..100.</summary>
    public static string EncoderArguments(Encoder e, Headers h, int quality, int width, int height) {
        int crf = CrfFor(quality);
        string i = crf.ToString(Inv);
        return e switch {
            Encoder.H264WindowsHardware => $"-c:v h264_mf -hw_encoding 1 -rate_control quality -quality {quality} -g 100000 -bf 0 -profile:v {H264Profile(h.Profile)}",
            Encoder.H264WindowsSoftware => $"-c:v h264_mf -hw_encoding 0 -rate_control quality -quality {quality} -g 100000 -bf 0 -profile:v {H264Profile(h.Profile)}",
            Encoder.H264OpenH264 => "-c:v libopenh264 -b:v " + Math.Max(800, (int)(width * (long)height * (0.6 + quality / 25.0) / 1000)).ToString(Inv) + "k -g 100000 -bf 0" +
                (h.Profile == 66 ? " -profile:v constrained_baseline" : h.Profile == 77 ? " -profile:v main" : " -profile:v high"),
            Encoder.HevcWindowsHardware => $"-c:v hevc_mf -hw_encoding 1 -rate_control quality -quality {quality} -g 100000 -bf 0",
            Encoder.HevcIntel => $"-c:v hevc_qsv -global_quality {i} -g 100000 -bf 0 -profile:v " + (h.BitDepth == 2 ? "main10" : "main"),
            _ => throw new ArgumentOutOfRangeException(nameof(e)),
        };
    }

    static string H264Profile(int idc) => idc switch { 66 => "66", 77 => "77", _ => "100" };

    /// <summary>The picture format the encoder is handed (the original's range kept: a phone's full-range video stays full range).</summary>
    public static string PictureChain(Encoder e, Headers h) {
        string range = h.Colours.Range == 1 ? "full" : "limited";
        string format = h.BitDepth == 2 ? "p010le" : "nv12";
        return "scale=in_range=" + range + ":out_range=" + range + ",format=" + format;
    }

    /// <summary>What is written into a made stretch after the encoder: the original's colour notes as its bitstream says them, its level, the
    /// decoding clock moved back by <paramref name="leadTicks"/> (in the stream's own ticks), and the parameter sets before every key picture.</summary>
    public static string StretchFilters(SmartCodec codec, Headers h, long leadTicks) {
        var notes = new List<string>();
        if (h.SignalType) {
            notes.Add("video_format=" + h.VideoFormat.ToString(Inv));
            notes.Add("video_full_range_flag=" + h.FullRange.ToString(Inv));
            if (h.ColourDescription) {
                notes.Add("colour_primaries=" + h.Primaries.ToString(Inv));
                notes.Add("transfer_characteristics=" + h.Transfer.ToString(Inv));
                notes.Add("matrix_coefficients=" + h.Matrix.ToString(Inv));
            }
        }
        notes.Add("level=" + h.Level.ToString(Inv));
        string name = codec == SmartCodec.Hevc ? "hevc_metadata" : "h264_metadata";
        return name + "=" + string.Join(":", notes) + ",setts=dts=PTS-" + Math.Max(0, leadTicks).ToString(Inv) + ",dump_extra=freq=keyframe";
    }

    /// <summary>A made stretch: <paramref name="frames"/> pictures from <paramref name="from"/> (seconds from the file's start, as -ss counts),
    /// into <paramref name="into"/> (a hidden file there already: "-truncate 0"). The seek lands a quarter picture before it, so the decoder
    /// throws away everything before the very picture (and a file whose index can't seek still gives the right pictures).</summary>
    public static string MakeArguments(string source, double from, double frameSeconds, int frames, string chain, string encoder, string filters, string into) =>
        "-v error -nostdin -y -noautorotate -ss " + S(Math.Max(0, from - frameSeconds / 4)) + " -i " + Q(source) +
        " -map 0:V:0 -an -sn -dn -frames:v " + frames.ToString(Inv) + " -fps_mode passthrough -enc_time_base demux -vf " + Q(chain) + " " + encoder +
        " -bsf:v " + Q(filters) + " -truncate 0 -progress pipe:1 -nostats -f mpegts " + Q(into);

    /// <summary>The copied stretch from the key picture at <paramref name="first"/> up to (not with) the one at <paramref name="last"/> (seconds on
    /// the file's clock; <paramref name="fileStart"/> is where it begins). The clocks are kept as they are (-copyts) and the packets outside the
    /// stretch are dropped by their showing time, which for clean key pictures is exactly the stored order between them. The input is limited
    /// to a little more than the stretch (an output -t would count from the file's clock).</summary>
    public static string CopyArguments(string source, double fileStart, double first, double last, double frameSeconds, SmartCodec codec, string into) {
        double q = frameSeconds / 4;
        string keep = "noise=drop=lt(pts*tb\\," + S(first - q) + ")+gte(pts*tb\\," + S(last - q) + ")";
        string annexB = codec == SmartCodec.Hevc ? "hevc_mp4toannexb" : "h264_mp4toannexb";
        return "-v error -nostdin -y -ss " + S(Math.Max(0, first - fileStart + q)) + " -t " + S(last - first + 3) + " -i " + Q(source) +
            " -copyts -map 0:V:0 -c:v copy -bsf:v " + Q(keep + "," + annexB) + " -muxdelay 0 -muxpreload 0 -truncate 0 -progress pipe:1 -nostats -f mpegts " + Q(into);
    }

    /// <summary>ffprobe: a written stretch's packets (to check it).</summary>
    public static string WrittenArguments(string file) => "-v error -select_streams v:0 -show_entries packet=pts_time,dts_time,flags -of csv=p=0 " + Q(file);

    /// <summary>Whether a made stretch is right: as many pictures as asked, none stored out of showing order (no B pictures), the first a key picture.</summary>
    public static bool MadeRight(IReadOnlyList<VideoPacket> packets, int frames) {
        if (packets.Count != frames || frames == 0 || !packets[0].Key) return false;
        for (int i = 1; i < packets.Count; i++) if (packets[i].Pts <= packets[i - 1].Pts) return false;
        return true;
    }

    /// <summary>Whether the copied stretch is right: it begins on a key picture, spans from the first key picture to the last picture before
    /// the second (the TS writer may move the whole clock, never the steps), and has as many pictures as were counted when that is known.</summary>
    public static bool CopiedRight(IReadOnlyList<VideoPacket> packets, SmartPiece piece, double lastBefore, double frameSeconds) {
        if (packets.Count == 0 || !packets[0].Key) return false;
        if (piece.Frames >= 0 && packets.Count != piece.Frames) return false;
        double span = packets.Max(p => p.Pts) - packets.Min(p => p.Pts);
        return Math.Abs(span - (lastBefore - piece.From)) <= frameSeconds / 4;
    }

    /// <summary>The list FFmpeg's concat reader joins the stretches with: each file and how long it lasts (so the next begins right after,
    /// whatever clock the file itself has).</summary>
    public static string ListText(IEnumerable<(string File, double Seconds)> stretches) {
        var b = new StringBuilder("ffconcat version 1.0\n");
        foreach (var (file, seconds) in stretches)
            b.Append("file '").Append(file.Replace("'", "'\\''")).Append("'\nduration ").Append(seconds.ToString("0.######", Inv)).Append('\n');
        return b.ToString();
    }

    /// <summary>A subtitle stretch of one part (only the subtitles), into a file of the original's kind, to be joined beside the pictures.</summary>
    public static string SubtitleArguments(string source, double from, double seconds, string into, string kind) =>
        "-v error -nostdin -y -ss " + S(from) + " -t " + S(seconds) + " -i " + Q(source) + " -map 0:s -c:s copy -truncate 0 -f " + kind + " " + Q(into);

    /// <summary>
    /// The new video: the pictures joined from <paramref name="list"/> (copied as they are), the sound of every part read from the original
    /// (decoded from its very sample) and made again as AAC in one piece (with <paramref name="soundChain"/> when the sound switches are on),
    /// the subtitles (one part: from the original; several: joined from <paramref name="subtitleList"/>; none: null), the notes of the
    /// original (the date it was taken), its turn, and its clock's step. <paramref name="parts"/> are seconds from the file's start.
    /// </summary>
    public static string JoinArguments(string list, string source, IReadOnlyList<(double From, double Seconds)> parts, int soundTracks, bool subtitles,
        string? subtitleList, int rotation, SmartCodec codec, bool madeAny, string? sourceTag, int timescale, string soundChain, string temp) {
        var b = new StringBuilder("-v error -nostdin -y");
        if (rotation != 0) b.Append(" -display_rotation ").Append(rotation.ToString(Inv));
        b.Append(" -f concat -safe 0 -i ").Append(Q(list));
        foreach (var (from, seconds) in parts) b.Append(" -ss ").Append(S(from)).Append(" -t ").Append(S(seconds)).Append(" -i ").Append(Q(source));
        int subsInput = parts.Count + 1;
        if (subtitles && parts.Count > 1 && subtitleList != null) b.Append(" -f concat -safe 0 -i ").Append(Q(subtitleList));
        b.Append(" -map 0:v:0");
        string chain = soundChain.Length > 0 ? soundChain : "anull";
        if (soundTracks > 0) {
            var graph = new StringBuilder();
            for (int t = 0; t < soundTracks; t++) {
                string tt = t.ToString(Inv);
                if (graph.Length > 0) graph.Append(';');
                for (int p = 0; p < parts.Count; p++) graph.Append('[').Append((p + 1).ToString(Inv)).Append(":a:").Append(tt).Append(']');
                if (parts.Count > 1) graph.Append("concat=n=").Append(parts.Count.ToString(Inv)).Append(":v=0:a=1,");
                graph.Append(chain).Append("[a").Append(tt).Append(']');
            }
            b.Append(" -filter_complex ").Append(Q(graph.ToString()));
            for (int t = 0; t < soundTracks; t++) b.Append(" -map [a").Append(t.ToString(Inv)).Append(']');
            b.Append(" -c:a aac -b:a 192k");
        }
        if (subtitles) b.Append(parts.Count > 1 ? " -map " + subsInput.ToString(Inv) + ":s?" : " -map 1:s?").Append(" -c:s copy");
        b.Append(" -c:v copy -map_metadata 1 -map_chapters -1");
        if (MovFamily(temp)) {
            b.Append(" -movflags use_metadata_tags");
            if (timescale > 0) b.Append(" -video_track_timescale ").Append(timescale.ToString(Inv));
            string? tag = codec == SmartCodec.Hevc ? (madeAny || sourceTag == "hev1" ? "hev1" : "hvc1") : sourceTag is "avc1" or "avc3" ? sourceTag : null;
            if (tag != null) b.Append(" -tag:v ").Append(tag);
        }
        b.Append(" -truncate 0 -progress pipe:1 -nostats -f ").Append(Path.GetExtension(temp).ToLowerInvariant() switch { ".mov" => "mov", ".mkv" => "matroska", _ => "mp4" }).Append(' ').Append(Q(temp));
        return b.ToString();
    }

    /// <summary>ffprobe: what the original is (its clock's start, kind, streams and turn), as JSON.</summary>
    public static string FactsArguments(string source) =>
        "-v error -show_entries format=start_time:stream=index,codec_type,codec_name,codec_tag_string,time_base,width,height:stream_disposition=attached_pic:stream_side_data=rotation -of json " + Q(source);

    static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, Inv, out value) && double.IsFinite(value);
    static string S(double seconds) => Math.Max(0, seconds).ToString("0.######", Inv);
    static string Q(string argument) => "\"" + argument.Replace("\"", "\\\"") + "\"";
}
