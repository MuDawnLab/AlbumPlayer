using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.Media;

/// <summary>
/// Finds the H.264 encoder that really works on this PC (design 12.3). Being listed by FFmpeg and writing a file
/// that plays are two things, so each one is tried once with a short made-up video, tall like the tallest cover,
/// and what it wrote is opened again. The answer is kept in a small file and asked again when FFmpeg or the
/// graphics driver changes.
/// </summary>
public sealed class H264Chooser {
    readonly string ffmpeg, stateFile, signature;
    readonly Lock gate = new();
    H264Encoder? chosen;
    readonly HashSet<H264Encoder> failedNow = new();

    /// <param name="stateFile">Where the answer is kept (a few words of text).</param>
    /// <param name="driver">What tells one graphics driver from another (its name and version), or "".</param>
    public H264Chooser(string ffmpeg, string stateFile, string driver) {
        this.ffmpeg = ffmpeg;
        this.stateFile = stateFile;
        string stamp = "";
        try { var about = new FileInfo(ffmpeg); stamp = about.Length.ToString(CultureInfo.InvariantCulture) + "-" + about.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        signature = stamp + "|" + driver;
    }

    /// <summary>The encoder to use, tried if it has not been yet. <see cref="H264Encoder.None"/> when none works.</summary>
    public H264Encoder Choose(CancellationToken stop = default) {
        IoGuard.AssertOffUi();
        lock (gate) {
            if (chosen is { } known && !failedNow.Contains(known)) return known;
            if (chosen == null) {
                try {
                    if (File.Exists(stateFile)) {
                        string[] lines = File.ReadAllLines(stateFile);
                        if (lines.Length >= 2 && lines[0] == signature && Enum.TryParse(lines[1], out H264Encoder kept) && Enum.IsDefined(kept) && !failedNow.Contains(kept)) {
                            chosen = kept;
                            return kept;
                        }
                    }
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            }
            var found = H264Encoder.None;
            foreach (var encoder in H264.Order) {
                stop.ThrowIfCancellationRequested();
                if (failedNow.Contains(encoder)) continue;
                if (Try(encoder, stop)) { found = encoder; break; }
                failedNow.Add(encoder);
            }
            if (found == H264Encoder.None) {
                // Not written down, and tried again next time it is asked for: it may have been a bad moment
                // (the graphics driver busy with something else), not a PC without an encoder.
                failedNow.Clear();
                ErrorLog.Note("Making videos", "no H.264 encoder of the bundled FFmpeg wrote a file that reads back");
                return found;
            }
            chosen = found;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(stateFile)!);
                File.WriteAllLines(stateFile, [signature, found.ToString()]);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            return found;
        }
    }

    /// <summary>The encoders after this one, in the order they are tried (for one file the chosen one could not make).</summary>
    public static IEnumerable<H264Encoder> After(H264Encoder encoder) => H264.Order.SkipWhile(e => e != encoder).Skip(1);

    /// <summary>The encoders one file is tried with: the chosen one, then those after it. While the making it belongs to
    /// is asked to leave the graphics card to the video (a video plays and makings go on slowly meanwhile), the card's own
    /// encoder is passed over.</summary>
    public static IEnumerable<H264Encoder> ToTry(H264Encoder usual) =>
        new[] { usual }.Concat(After(usual)).Where(e => e != H264Encoder.MediaFoundationHardware || Ffmpeg.Making?.SoftOnly() != true);

    /// <summary>
    /// An encoder that was chosen did not make a file. Its own made-up try is run again: only when that fails too
    /// is it given up on (one odd video must not take a working encoder away from every other video).
    /// </summary>
    public void Doubt(H264Encoder encoder, CancellationToken stop = default) {
        lock (gate) {
            if (chosen != encoder) return;
            if (Try(encoder, stop)) return;
            failedNow.Add(encoder);
            chosen = null;
            try { File.Delete(stateFile); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
    }

    // Six pictures of the tallest cover shape, written and read back.
    bool Try(H264Encoder encoder, CancellationToken stop) {
        string folder = Path.GetDirectoryName(stateFile) ?? Path.GetTempPath();
        string file = Path.Combine(folder, "encoder-try-" + Guid.NewGuid().ToString("N")[..8] + ".mp4");
        try {
            Directory.CreateDirectory(folder);
            const int w = 1350, h = 2400;
            string chain = FilterText.Chain(FilterText.ForH264(w, h));
            var (exit, _, _) = Ffmpeg.Run(ffmpeg,
                $"-v error -nostdin -y -f lavfi -i testsrc2=size={w}x{h}:rate=30 -frames:v 6 -vf {Ffmpeg.Quote(chain)} {H264.Arguments(encoder, H264.ClipQuality, w, h, 30)} -an -f mp4 {Ffmpeg.Quote(file)}",
                60000, stop, quiet: true);
            if (exit != 0 || !File.Exists(file) || new FileInfo(file).Length < 500) return false;
            // Opened again: every picture must come back out.
            var (read, _, errors) = Ffmpeg.Run(ffmpeg, $"-v error -nostdin -i {Ffmpeg.Quote(file)} -f null -", 60000, stop, quiet: true);
            return read == 0 && errors.Trim().Length == 0;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return false;
        } finally {
            try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>What a few seconds of video are made from.</summary>
public sealed record ClipRequest {
    /// <summary>The original, as Windows names it now.</summary>
    public required string Source { get; init; }
    /// <summary>Where the scene is in it, in milliseconds.</summary>
    public required double StartMs { get; init; }
    public required double Seconds { get; init; }
    /// <summary>The cut, as the still picture was made (the source's upright size is in it).</summary>
    public required CoverPlan Plan { get; init; }
    public AdjustValues Adjust { get; init; } = AdjustValues.None;
    /// <summary>The spots adjusted on their own, as parts of the source's upright picture.</summary>
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    /// <summary>The file to write (written under another name first).</summary>
    public required string Target { get; init; }
    public int Quality { get; init; } = H264.ClipQuality;
    /// <summary>Nobody waits for it: made slowly, so that nothing on screen is felt to slow down.</summary>
    public bool Behind { get; init; }
}

public sealed record ClipResult(bool Made, int LengthMs, long Bytes, H264Encoder Encoder, string Problem = "");

/// <summary>
/// The common video maker (the part without a screen; design 15 ④): cuts and turns a part of a video the way a
/// cover is cut, puts the adjustments on it, and writes H.264 with the encoder that works here. The few seconds
/// under a cover are made with it now; the GIF window's MP4 and "10 seconds to share" use it at step 6.
/// The result has no sound and no rotation flag (the turn is in the pictures: the tile's player can't turn),
/// and at most 30 pictures a second.
/// </summary>
public sealed class ClipMaker {
    readonly string ffmpeg, workFolder;
    readonly string? ffprobe;
    readonly H264Chooser chooser;

    /// <param name="ffprobe">Asked whether a video says which matrix its colors are in; without it every video is taken to say so.</param>
    public ClipMaker(string ffmpeg, string workFolder, H264Chooser chooser, string? ffprobe = null) {
        this.ffmpeg = ffmpeg;
        this.workFolder = workFolder;
        this.chooser = chooser;
        this.ffprobe = ffprobe;
    }

    public H264Chooser Encoders => chooser;

    /// <summary>The FFmpeg steps for a request: cut and size, adjustments, then what the encoder takes.</summary>
    /// <param name="untagged">The matrix to take a video to have that does not say (see <see cref="FilterText.ToRgb"/>), or null.</param>
    /// <param name="thin">The video has more than 30 pictures a second: the ones that are not kept are left out first, before
    /// anything is done to them (every picture of a 60-a-second video was cut, made smaller and brightened, and half of
    /// them thrown away after that). The first picture is the scene itself, then every picture a thirtieth of a second
    /// on.</param>
    public static string ChainFor(CoverPlan plan, AdjustValues adjust, string? untagged = null, bool thin = false) {
        var (width, height) = plan.ClipSize;
        var steps = FilterText.Cut(plan, width, height);
        // (The first picture's time is made 0 first: it is then the first one kept, whatever the video's rate.)
        if (thin) steps.InsertRange(0, ["setpts=PTS-STARTPTS", "fps=30:round=up"]);
        var tone = FilterText.Adjust(adjust);
        if (tone.Count > 0) {
            // The adjustments are put on RGB, as our own code does for the still picture.
            steps.AddRange(FilterText.ToRgb(untagged, width, height));
            steps.AddRange(tone);
            steps.AddRange(FilterText.ForH264(width, height));
        } else steps.AddRange(FilterText.ForH264(width, height, untagged));
        return FilterText.Chain(steps);
    }

    /// <summary>The same with spots, as a graph of its own (<see cref="ChainFor"/> is one chain): everything up to the
    /// adjustments, the spots, and what the encoder takes.</summary>
    /// <param name="video">Which input the video is (the masks of the spots come before it).</param>
    public static string GraphFor(CoverPlan plan, AdjustValues adjust, IReadOnlyList<SpotCut> spots, int video, string? untagged = null, bool thin = false) {
        var (width, height) = plan.ClipSize;
        var steps = FilterText.Cut(plan, width, height);
        if (thin) steps.InsertRange(0, ["setpts=PTS-STARTPTS", "fps=30:round=up"]);
        steps.AddRange(FilterText.ToRgb(untagged, width, height));
        steps.AddRange(FilterText.Adjust(adjust));
        return "[" + video.ToString(CultureInfo.InvariantCulture) + ":V:0]" + FilterText.Chain(steps) + "[whole]" + FilterText.Spots(spots, width, height, "whole", "spotted") +
            ";[spotted]" + FilterText.Chain(FilterText.ForH264(width, height)) + "[out]";
    }

    public ClipResult Make(ClipRequest request, CancellationToken stop = default) {
        IoGuard.AssertOffUi();
        var (width, height) = request.Plan.ClipSize;
        string chainFile = Path.Combine(workFolder, "chain-" + Guid.NewGuid().ToString("N")[..10] + ".txt");
        string temp = request.Target + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp.mp4";
        MovingPicture? moving = null;
        SpotMasks? masks = null;
        try {
            Directory.CreateDirectory(workFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(request.Target)!);
            var inv = CultureInfo.InvariantCulture;
            string input;
            string? untagged = null;
            bool thin = false;
            Action<Stream>? feed = null;
            if (request.Source.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) && (moving = OpenMoving(request.Source)) != null) {
                // A moving WebP is read by Skia (FFmpeg reads only its first picture) and handed over as plain pictures.
                var picture = moving;
                int first = Math.Clamp((int)Math.Floor(request.StartMs / 1000.0 * picture.TicksPerSecond + 0.0001), 0, Math.Max(0, picture.Ticks - 1));
                int count = Math.Max(1, Math.Min(picture.Ticks - first, (int)Math.Ceiling(request.Seconds * picture.TicksPerSecond)));
                input = $"-f rawvideo -pix_fmt bgr0 -s {picture.Width}x{picture.Height} -r {picture.TicksPerSecond.ToString("0.######", inv)} -i pipe:0";
                feed = to => {
                    using var reader = picture.NewReader();
                    if (reader == null) return;
                    reader.Seek(first * picture.TickBytes);
                    byte[] block = new byte[1 << 20];
                    long left = count * picture.TickBytes;
                    while (left > 0 && !stop.IsCancellationRequested) {
                        int got = reader.Read(block.AsSpan(0, (int)Math.Min(block.Length, left)));
                        if (got <= 0) break;
                        to.Write(block, 0, got);
                        left -= got;
                    }
                };
            } else {
                // A hair before the scene's own time, so the scene itself is the first picture and not the one after it.
                double start = Math.Max(0, request.StartMs / 1000.0 - 0.0005);
                input = "-ss " + start.ToString("0.######", inv) + " -i " + Ffmpeg.Quote(request.Source) + " -t " + request.Seconds.ToString("0.###", inv);
                (untagged, thin) = Facts(request.Source, stop);
            }
            // The chain goes in a file: with a table for every curve it can be longer than a command line may be.
            if (request.Spots.Shows) masks = new SpotMasks(request.Spots, SpotMap.Of(request.Plan, width, height), width, height, workFolder);
            bool spots = masks is { Count: > 0 };
            File.WriteAllText(chainFile, spots ? GraphFor(request.Plan, request.Adjust, masks!.Cuts(0, request.Adjust.Numbers), masks.Count, untagged, thin) : ChainFor(request.Plan, request.Adjust, untagged, thin), new UTF8Encoding(false));
            var usual = chooser.Choose(stop);
            if (usual == H264Encoder.None) return new ClipResult(false, 0, 0, usual, "no encoder works on this PC");
            string problem = "";
            bool usualTried = false;
            foreach (var encoder in H264Chooser.ToTry(usual)) {
                if (encoder == usual) usualTried = true;
                // On one thread and at the lowest priority: with all of them a tile that moved meanwhile showed 11 to 23 pictures a
                // second instead of 30 (measured, 4K, ten seconds); so it keeps 29.
                string arguments = "-v error -nostdin -y " + (spots ? masks!.Inputs : "") + (request.Behind ? "-threads 1 " : "") + input + (request.Behind ? " -filter_threads 1" : "") +
                    (spots ? (request.Behind ? " -filter_complex_threads 1" : "") + " -an -sn -dn -/filter_complex " + Ffmpeg.Quote(chainFile) + " -map [out]" : " -an -sn -dn -map 0:V:0 -/vf " + Ffmpeg.Quote(chainFile)) + " -fpsmax 30 " +
                    H264.Arguments(encoder, request.Quality, width, height, 30) + " -movflags +faststart -f mp4 " + Ffmpeg.Quote(temp);
                var (exit, _, errors) = Ffmpeg.Run(ffmpeg, arguments, Allowed(request.Seconds, request.Behind ? 3600000 : 300000, 120000), stop, feed, quiet: true, idle: request.Behind);
                stop.ThrowIfCancellationRequested();
                if (exit == 0 && File.Exists(temp) && new FileInfo(temp).Length > 500) {
                    int length = LengthOf(temp, request.Behind, request.Seconds, stop);
                    if (length > 0) {
                        long bytes = new FileInfo(temp).Length;
                        File.Move(temp, request.Target, true);
                        // (Only when it was tried: one passed over to leave the graphics card alone has not failed.)
                        if (encoder != usual && usualTried) chooser.Doubt(usual, stop);
                        return new ClipResult(true, length, bytes, encoder);
                    }
                }
                TryDelete(temp);
                problem = string.Join(" / ", errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3));
                if (problem.Length == 0) problem = "exit " + exit;
                ErrorLog.Note("Making a video", H264.NameOf(encoder) + " " + width + "x" + height + ": " + problem);
                // The source could not be read at all: no other encoder would do better.
                if (!LooksLikeEncoderTrouble(errors)) break;
            }
            return new ClipResult(false, 0, 0, usual, problem);
        } catch (OperationCanceledException) {
            TryDelete(temp);
            throw;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            TryDelete(temp);
            return new ClipResult(false, 0, 0, H264Encoder.None, problem.Message);
        } finally {
            TryDelete(chainFile);
            masks?.Dispose();
            moving?.Dispose();
        }
    }

    /// <summary>
    /// A copy to play a 4K video from, the whole of it at <paramref name="width"/>×<paramref name="height"/> in
    /// H.264 (the quality the person's own new videos are made with, 85 ≈ crf 20), its scenes a second as they are, its
    /// sound as it is, and, from a Matroska or WebM file, its subtitles and fonts as they are (Matroska as well). One
    /// thread at the lowest priority, as the few seconds of a thumbnail. The original is only read; what is made goes to
    /// <paramref name="target"/> once it is whole.
    /// </summary>
    public ClipResult MakePlayCopy(string source, int width, int height, double fps, string target, CancellationToken stop) {
        IoGuard.AssertOffUi();
        string chainFile = Path.Combine(workFolder, "chain-" + Guid.NewGuid().ToString("N")[..10] + ".txt");
        string temp = target + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp.mkv";
        try {
            Directory.CreateDirectory(workFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var (untagged, _) = Facts(source, stop);
            var inv = CultureInfo.InvariantCulture;
            var steps = new List<string> { "scale=" + width.ToString(inv) + ":" + height.ToString(inv) + ":flags=bicubic" };
            steps.AddRange(FilterText.ForH264(width, height, untagged));
            File.WriteAllText(chainFile, FilterText.Chain(steps), new UTF8Encoding(false));
            var usual = chooser.Choose(stop);
            if (usual == H264Encoder.None) return new ClipResult(false, 0, 0, usual, "no encoder works on this PC");
            bool matroska = source.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);
            string problem = "";
            bool usualTried = false;
            foreach (var encoder in H264Chooser.ToTry(usual)) {
                if (encoder == usual) usualTried = true;
                bool encoderTrouble = false;
                // (Its sound as it is; where Matroska can't hold that, made into AAC.)
                foreach (string sound in new[] { "-c:a copy", "-c:a aac -b:a 256k" }) {
                    string arguments = "-v error -nostdin -y -threads 1 -i " + Ffmpeg.Quote(source) + " -filter_threads 1 -map 0:V:0 -map 0:a? " +
                        (matroska ? "-map 0:s? -map 0:t? -c:s copy -c:t copy " : "-sn ") + "-dn -/vf " + Ffmpeg.Quote(chainFile) + " " +
                        H264.Arguments(encoder, 85, width, height, fps > 0 ? fps : 30) + " " + sound + " -f matroska " + Ffmpeg.Quote(temp);
                    var (exit, _, errors) = Ffmpeg.Run(ffmpeg, arguments, 12 * 3600000, stop, quiet: true, idle: true);
                    stop.ThrowIfCancellationRequested();
                    if (exit == 0 && File.Exists(temp) && new FileInfo(temp).Length > 500) {
                        long bytes = new FileInfo(temp).Length;
                        File.Move(temp, target, true);
                        if (encoder != usual && usualTried) chooser.Doubt(usual, stop);
                        return new ClipResult(true, 0, bytes, encoder);
                    }
                    TryDelete(temp);
                    problem = string.Join(" / ", errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3));
                    if (problem.Length == 0) problem = "exit " + exit;
                    ErrorLog.Note("Making a copy to play from", H264.NameOf(encoder) + " " + width + "x" + height + " " + sound + ": " + problem);
                    if (LooksLikeEncoderTrouble(errors)) { encoderTrouble = true; break; }
                }
                // (The source could not be read at all: no other encoder would do better.)
                if (!encoderTrouble) break;
            }
            return new ClipResult(false, 0, 0, usual, problem);
        } catch (OperationCanceledException) {
            TryDelete(temp);
            throw;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            TryDelete(temp);
            return new ClipResult(false, 0, 0, H264Encoder.None, problem.Message);
        } finally { TryDelete(chainFile); }
    }

    // A video that does not say which matrix its colors are in: the matrix the player takes it to have.
    public string? Untagged(string source, CancellationToken stop) => Facts(source, stop).Untagged;

    /// <summary>Whether a few seconds cut from this video at an odd left edge before 148 have their colors read wrong
    /// (<see cref="FilterText.OddEdgeHurt"/>). Null when it can't be asked (no ffprobe, or the video can't be read now).</summary>
    public bool? OddEdgeHurt(string source, CancellationToken stop) {
        if (ffprobe == null) return null;
        var (exit, output, _) = Ffmpeg.Run(ffprobe, "-v error -select_streams V:0 -show_entries stream=pix_fmt -of default=nw=1:nk=1 " + Ffmpeg.Quote(source), 30000, stop, quiet: true);
        if (exit != 0) return null;
        string layout = Encoding.UTF8.GetString(output).Split((char)10, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return layout.Length == 0 ? null : FilterText.OddEdgeHurt(layout);
    }

    // What the file says of itself, asked once: the matrix to take it to have when it does not say, and whether it has clearly
    // more than 30 pictures a second (both what it is said to have and what it has on average: a phone's video of uneven
    // pictures that is 30 on average is left as it is).
    (string? Untagged, bool Over30) Facts(string source, CancellationToken stop) {
        if (ffprobe == null) return (null, false);
        var (exit, output, _) = Ffmpeg.Run(ffprobe, "-v error -select_streams V:0 -show_entries stream=width,height,color_space,pix_fmt,r_frame_rate,avg_frame_rate -of default=nw=1 " + Ffmpeg.Quote(source), 30000, stop, quiet: true);
        if (exit != 0) return (null, false);
        int width = 0, height = 0;
        string space = "", layout = "";
        double said = 0, average = 0;
        static double Rate(string value) {
            string[] parts = value.Split('/');
            return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && b > 0 ? a / b : 0;
        }
        foreach (string line in Encoding.UTF8.GetString(output).Split((char)10, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) {
            int cut = line.IndexOf('=');
            if (cut <= 0) continue;
            string name = line[..cut], value = line[(cut + 1)..];
            if (name == "width") int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
            else if (name == "height") int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
            else if (name == "color_space") space = value;
            else if (name == "pix_fmt") layout = value;
            else if (name == "r_frame_rate") said = Rate(value);
            else if (name == "avg_frame_rate") average = Rate(value);
        }
        bool over30 = said > 30.5 && average > 30.5;
        if (width <= 0 || height <= 0 || space is not ("" or "unknown" or "unspecified")) return (null, over30);
        // Pictures kept as red, green and blue have no matrix to say.
        if (layout.Contains("rgb", StringComparison.Ordinal) || layout.Contains("bgr", StringComparison.Ordinal) || layout.StartsWith("gbr", StringComparison.Ordinal) || layout.StartsWith("pal", StringComparison.Ordinal) || layout.StartsWith("gray", StringComparison.Ordinal)) return (null, over30);
        return (FilterText.MatrixFor(width, height), over30);
    }

    static bool LooksLikeEncoderTrouble(string errors) =>
        errors.Contains("h264_mf", StringComparison.OrdinalIgnoreCase) || errors.Contains("libopenh264", StringComparison.OrdinalIgnoreCase) ||
        errors.Contains("Could not open encoder", StringComparison.OrdinalIgnoreCase) || errors.Contains("received no packets", StringComparison.OrdinalIgnoreCase) ||
        errors.Contains("Error while opening encoder", StringComparison.OrdinalIgnoreCase);

    static MovingPicture? OpenMoving(string path) {
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] head = new byte[32];
            int got = stream.ReadAtLeast(head, head.Length, false);
            if (!MovingPicture.LooksMoving(head.AsSpan(0, got)) || stream.Length > 512L << 20) return null;
            byte[] whole = GC.AllocateUninitializedArray<byte>((int)stream.Length);
            stream.Position = 0;
            stream.ReadExactly(whole);
            return MovingPicture.Open(whole);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    // How long FFmpeg may take: as long as it always could, and longer for a longer part (a part the person chose has no
    // longest, so it is never stopped for its length alone).
    static int Allowed(double seconds, int least, double perSecondMs) => (int)Math.Min(int.MaxValue, Math.Max(least, seconds * perSecondMs));

    // How long what was written really is, by reading it back whole (0: it can't be read).
    int LengthOf(string file, bool behind, double seconds, CancellationToken stop) {
        // (Only the last of what it says on the way is read, and only so much of that is kept: it says it no more often than the
        // part is long, so a long part's last word is never cut off.)
        string every = Math.Max(100, Math.Ceiling(seconds)).ToString("0", CultureInfo.InvariantCulture);
        var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -stats_period " + every + " -progress pipe:2 " + (behind ? "-threads 1 " : "") + "-i " + Ffmpeg.Quote(file) + " -f null -", Allowed(seconds, behind ? 600000 : 60000, 30000), stop, quiet: true, idle: behind);
        if (exit != 0) return 0;
        long best = 0;
        foreach (string line in errors.Split('\n')) {
            // "out_time_us=2966667"
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long us)) best = Math.Max(best, us);
        }
        return best > 0 ? (int)Math.Min(int.MaxValue, best / 1000) : 0;
    }

    static void TryDelete(string file) {
        try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }
}
