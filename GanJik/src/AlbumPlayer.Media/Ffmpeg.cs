using System.Diagnostics;
using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>What ffprobe says about a video or picture file.</summary>
public sealed record MediaFacts(int Width, int Height, double DurationMs, int Rotation) {
    /// <summary>The size as it is shown: a file stored lying on its side is turned upright.</summary>
    public (int Width, int Height) Upright => Math.Abs(Rotation % 180) == 90 ? (Height, Width) : (Width, Height);
}

/// <summary>
/// Running the bundled FFmpeg (the LGPL build) as a separate program: never a window, never a console, and
/// never on the screen thread. Where the two programs are is found once, without asking the disk on the screen
/// thread: they sit in "tools" beside GanJik.exe.
/// </summary>
public static class Ffmpeg {
    // A few at a time, so a folder full of iPhone photos doesn't start dozens of copies at once.
    static readonly SemaphoreSlim Gate = new(Math.Max(2, Math.Min(4, Environment.ProcessorCount / 2)));

    /// <summary>The folder the bundled tools are in ("tools" beside the program).</summary>
    public static string ToolsFolder => Path.Combine(AppContext.BaseDirectory, "tools");

    /// <summary>Looks for ffmpeg.exe and ffprobe.exe. Asks the disk: call from a worker, once.</summary>
    public static (string? Ffmpeg, string? Ffprobe) Find(string? folder = null) {
        IoGuard.AssertOffUi();
        folder ??= ToolsFolder;
        string ffmpeg = Path.Combine(folder, "ffmpeg.exe"), ffprobe = Path.Combine(folder, "ffprobe.exe");
        return (File.Exists(ffmpeg) ? ffmpeg : null, File.Exists(ffprobe) ? ffprobe : null);
    }

    public static string Quote(string argument) => "\"" + argument.Replace("\"", "\\\"") + "\"";

    /// <summary>
    /// What a making asks of every tool it starts: each one is handed to <see cref="MakingScope.Adopt"/> the moment it
    /// starts (put in the group that keeps makings under a share of the processor, or holds them where they are), the time
    /// it is held or slowed so is not counted against how long it may take, and its video is made without the graphics
    /// card while <see cref="MakingScope.SoftOnly"/> says so. Set for the work of one making on its own thread (an
    /// AsyncLocal: work it starts carries it too); null everywhere else.
    /// </summary>
    public sealed class MakingScope {
        public required Action<Process> Adopt { get; init; }
        /// <summary>Milliseconds this making has been held or slowed so far.</summary>
        public Func<long> HeldMs { get; init; } = () => 0;
        public Func<bool> SoftOnly { get; init; } = () => false;
    }

    static readonly AsyncLocal<MakingScope?> making = new();

    /// <summary>The making the tools started here belong to (null: none).</summary>
    public static MakingScope? Making => making.Value;

    /// <summary>The tools started on this thread until the end of the using belong to this making.</summary>
    public static IDisposable Within(MakingScope scope) {
        var before = making.Value;
        making.Value = scope;
        return new Restore(before);
    }

    sealed class Restore(MakingScope? before) : IDisposable {
        public void Dispose() => making.Value = before;
    }

    static void Adopted(Process process) {
        if (making.Value is not { } scope) return;
        try { scope.Adopt(process); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Waits for the tool to end; the time its making was held or slowed meanwhile is added to what it may take.
    static bool WaitFor(Process process, int timeoutMs) {
        if (making.Value is not { } scope) return process.WaitForExit(timeoutMs);
        long heldBefore = scope.HeldMs();
        var clock = Stopwatch.StartNew();
        while (true) {
            long left = timeoutMs + (scope.HeldMs() - heldBefore) - clock.ElapsedMilliseconds;
            if (left <= 0) return false;
            if (process.WaitForExit((int)Math.Min(left, 1000))) return true;
        }
    }

    /// <summary>Runs one of the tools and returns what it wrote. Its window never shows.</summary>
    /// <param name="feed">Writes what the tool reads from its input (raw pictures handed to an encoder); it runs on
    /// a thread of its own and the input is closed when it returns.</param>
    /// <param name="quiet">Lower priority than the rest of the program: making a file behind must never be felt on screen.</param>
    /// <param name="idle">The lowest priority: only what nothing else wants.</param>
    public static (int ExitCode, byte[] Output, string Errors) Run(string exe, string arguments, int timeoutMs = 60000, CancellationToken stop = default,
        Action<Stream>? feed = null, bool quiet = false, bool idle = false) {
        IoGuard.AssertOffUi();
        var info = new ProcessStartInfo(exe, arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = feed != null, StandardErrorEncoding = Encoding.UTF8, WindowStyle = ProcessWindowStyle.Hidden,
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start " + Path.GetFileName(exe));
        Adopted(process);
        if (quiet || idle) { try { process.PriorityClass = idle ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal; } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (e.Data != null && errors.Length < 8000) errors.AppendLine(e.Data); };
        process.BeginErrorReadLine();
        Task? feeding = null;
        if (feed != null) feeding = Task.Run(() => {
            try {
                using var input = process.StandardInput.BaseStream;
                feed(input);
            } catch (Exception problem) when (problem is IOException or ObjectDisposedException or InvalidOperationException) {
                // The tool stopped reading (it ended, or was stopped): nothing more to hand over.
            }
        });
        using var output = new MemoryStream();
        using (stop.Register(() => { try { process.Kill(true); } catch (Exception) { } })) {
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, stop);
            if (!WaitFor(process, timeoutMs)) {
                try { process.Kill(true); } catch (Exception) { }
                throw new TimeoutException(Path.GetFileName(exe) + " did not finish in time");
            }
            try { copy.Wait(5000, CancellationToken.None); } catch (AggregateException) { }
            process.WaitForExit();
            try { feeding?.Wait(5000, CancellationToken.None); } catch (AggregateException) { }
        }
        stop.ThrowIfCancellationRequested();
        return (process.ExitCode, output.ToArray(), errors.ToString());
    }

    /// <summary>Runs one of the tools with lower priority, hands over each line it writes as it comes, and returns how it
    /// ended and what it complained about.</summary>
    public static (int ExitCode, string Errors) RunLines(string exe, string arguments, int timeoutMs, CancellationToken stop, Action<string> line) {
        IoGuard.AssertOffUi();
        using var process = Start(exe, arguments, feeds: false, quiet: true, out var errors);
        using (stop.Register(() => { try { process.Kill(true); } catch (Exception) { } })) {
            var reading = Task.Run(() => {
                try { while (process.StandardOutput.ReadLine() is { } one) line(one); }
                catch (Exception problem) when (problem is IOException or ObjectDisposedException or InvalidOperationException) { }
            });
            if (!WaitFor(process, timeoutMs)) {
                try { process.Kill(true); } catch (Exception) { }
                throw new TimeoutException(Path.GetFileName(exe) + " did not finish in time");
            }
            try { reading.Wait(5000, CancellationToken.None); } catch (AggregateException) { }
            process.WaitForExit();
        }
        stop.ThrowIfCancellationRequested();
        lock (errors) return (process.ExitCode, errors.ToString());
    }

    /// <summary>Runs one of the tools and hands over what it writes as it comes (raw pictures: nothing is kept twice).
    /// Returns false when <paramref name="read"/> wanted no more, or the tool ended badly.</summary>
    /// <param name="said">Gets each line the tool writes to its error output (where FFmpeg tells about each picture
    /// with showinfo); by the time this returns, every line has been handed over.</param>
    public static bool Read(string exe, string arguments, CancellationToken stop, Action<Stream> read, Action<Stream>? feed = null, bool quiet = false,
        Action<string>? said = null) {
        IoGuard.AssertOffUi();
        using var process = Start(exe, arguments, feeds: feed != null, quiet, out var errors, said);
        using (stop.Register(() => { try { process.Kill(true); } catch (Exception) { } })) {
            Task? feeding = null;
            if (feed != null) feeding = Task.Run(() => {
                try { using var input = process.StandardInput.BaseStream; feed(input); }
                catch (Exception problem) when (problem is IOException or ObjectDisposedException or InvalidOperationException) { }
            });
            try { read(process.StandardOutput.BaseStream); }
            finally { if (!WaitFor(process, 4000)) { try { process.Kill(true); } catch (Exception) { } } }
            try { feeding?.Wait(3000, CancellationToken.None); } catch (AggregateException) { }
            // Waiting without a time also waits for the last lines of the error output to be handed over.
            if (said != null && process.HasExited) process.WaitForExit();
        }
        stop.ThrowIfCancellationRequested();
        return process.HasExited && process.ExitCode == 0;
    }

    static Process Start(string exe, string arguments, bool feeds, bool quiet, out StringBuilder errors, Action<string>? said = null) {
        var info = new ProcessStartInfo(exe, arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = feeds, StandardErrorEncoding = Encoding.UTF8, WindowStyle = ProcessWindowStyle.Hidden,
        };
        var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start " + Path.GetFileName(exe));
        Adopted(process);
        if (quiet) { try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
        var kept = new StringBuilder();
        process.ErrorDataReceived += (_, e) => {
            if (e.Data == null) return;
            if (said != null) { try { said(e.Data); } catch (Exception problem) { ErrorLog.Quiet(problem); } }
            lock (kept) if (kept.Length < 8000) kept.AppendLine(e.Data);
        };
        process.BeginErrorReadLine();
        errors = kept;
        return process;
    }

    /// <summary>How many pictures a second a file's first video stream has; 0 when ffprobe can't say.</summary>
    public static double PicturesASecond(string ffprobe, string path, CancellationToken stop = default) {
        try {
            var (exit, output, _) = Run(ffprobe, "-v error -select_streams v:0 -show_entries stream=avg_frame_rate,r_frame_rate -of default=nw=1 " + Quote(path), 30000, stop);
            if (exit != 0) return 0;
            double average = 0, stated = 0;
            foreach (string line in Encoding.UTF8.GetString(output).Split('\n')) {
                int cut = line.IndexOf('='), slash = line.IndexOf('/');
                if (cut <= 0 || slash < cut) continue;
                if (!double.TryParse(line.AsSpan(cut + 1, slash - cut - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double top) ||
                    !double.TryParse(line.AsSpan(slash + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double under) || under <= 0) continue;
                if (line.StartsWith("avg", StringComparison.Ordinal)) average = top / under; else stated = top / under;
            }
            return average > 0 && average < 1000 ? average : stated > 0 && stated < 1000 ? stated : 0;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return 0;
        }
    }

    /// <summary>
    /// The first picture of a file, upright, no longer than <paramref name="side"/> (0: full size). Used for HEIC,
    /// HEIF and AVIF: FFmpeg turns iPhone photos upright and joins their tiles the same way on every PC.
    /// It writes the whole picture and it is shrunk here: a tiled photo is put together by a filter of FFmpeg's own,
    /// which can't be followed by a size filter. Transparency is not kept. Null when it can't be read.
    /// </summary>
    public static SKBitmap? DecodeStill(string ffmpeg, string path, int side, CancellationToken stop = default) {
        SlowDiskSim.Touch(path);
        Gate.Wait(stop);
        try {
            var (exit, output, _) = Run(ffmpeg,
                "-v error -nostdin -i " + Quote(path) + " -an -sn -dn -frames:v 1 -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1", 60000, stop);
            if (exit != 0 || output.Length < 54) return null;
            var whole = SKBitmap.Decode(output);
            if (whole == null) return null;
            int longer = Math.Max(whole.Width, whole.Height);
            if (side <= 0 || longer <= side) return Opaque(whole);
            double scale = (double)side / longer;
            var info = new SKImageInfo(Math.Max(1, (int)Math.Round(whole.Width * scale)), Math.Max(1, (int)Math.Round(whole.Height * scale)),
                SKColorType.Bgra8888, SKAlphaType.Opaque);
            var small = whole.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            whole.Dispose();
            return small;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        } finally { Gate.Release(); }
    }

    /// <summary>The scene of a video at a moment, upright (FFmpeg turns a video stored on its side, upside down or the
    /// other way up as its file says) and at its own size: what a thumbnail was cut from, to save it again at the
    /// original's quality. Null when it can't be read.</summary>
    public static SKBitmap? SceneAt(string ffmpeg, string path, double ms, CancellationToken stop = default) {
        SlowDiskSim.Touch(path);
        Gate.Wait(stop);
        try {
            string at = Math.Max(0, ms / 1000).ToString("0.######", CultureInfo.InvariantCulture);
            var (exit, output, _) = Run(ffmpeg,
                "-v error -nostdin -ss " + at + " -i " + Quote(path) + " -an -sn -dn -frames:v 1 -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1", 60000, stop);
            if (exit != 0 || output.Length < 54) return null;
            return SKBitmap.Decode(output) is { } scene ? Opaque(scene) : null;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        } finally { Gate.Release(); }
    }

    /// <summary>Fast keyframe-based scene extraction scaled down to at most <paramref name="maxSide"/> pixels on the long side,
    /// used for offline candidate scoring during automatic thumbnail selection. Null when it can't be read.</summary>
    public static SKBitmap? SceneAtScaled(string ffmpeg, string path, double ms, int maxSide, CancellationToken stop = default) {
        SlowDiskSim.Touch(path);
        Gate.Wait(stop);
        try {
            string at = Math.Max(0, ms / 1000).ToString("0.######", CultureInfo.InvariantCulture);
            string scale = maxSide > 0 ? " -vf \"scale=w='min(" + maxSide.ToString(CultureInfo.InvariantCulture) + ",iw)':h='min(" + maxSide.ToString(CultureInfo.InvariantCulture) + ",ih)':force_original_aspect_ratio=decrease\"" : "";
            var (exit, output, _) = Run(ffmpeg,
                "-v error -nostdin -ss " + at + " -i " + Quote(path) + " -an -sn -dn -frames:v 1" + scale + " -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1", 30000, stop, quiet: true);
            if (exit != 0 || output.Length < 54) return null;
            return SKBitmap.Decode(output) is { } scene ? Opaque(scene) : null;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        } finally { Gate.Release(); }
    }

    /// <summary>The first scene of a video, no longer than <paramref name="side"/>, for a tile Windows has no picture for. One at
    /// a time is asked for, behind everything else. Null when it can't be read.</summary>
    public static SKBitmap? FirstScene(string ffmpeg, string path, int side, CancellationToken stop) {
        SlowDiskSim.Touch(path);
        try {
            string box = side.ToString(CultureInfo.InvariantCulture);
            var (exit, output, _) = Run(ffmpeg,
                "-v error -nostdin -threads 2 -i " + Quote(path) + " -an -sn -dn -frames:v 1 -vf scale=w='min(" + box + ",iw)':h='min(" + box + ",ih)':force_original_aspect_ratio=decrease" +
                " -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1", 20000, stop, quiet: true);
            if (exit != 0 || output.Length < 54) return null;
            return SKBitmap.Decode(output) is { } scene ? Opaque(scene) : null;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }

    static SKBitmap Opaque(SKBitmap bitmap) {
        if (bitmap.ColorType == SKColorType.Bgra8888) return bitmap;
        var copy = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.CopyTo(copy, SKColorType.Bgra8888);
        bitmap.Dispose();
        return copy;
    }

    /// <summary>The picture size, length and stored rotation of a file's first video stream. Null when ffprobe
    /// can't read it.</summary>
    public static MediaFacts? Probe(string ffprobe, string path, CancellationToken stop = default) {
        SlowDiskSim.Touch(path);
        try {
            var (exit, output, _) = Run(ffprobe,
                "-v error -select_streams v:0 -show_entries stream=width,height,duration:stream_side_data=rotation:stream_tags=rotate:format=duration -of default=nw=1 " +
                Quote(path), 30000, stop);
            if (exit != 0) return null;
            int width = 0, height = 0, rotation = 0;
            double stream = 0, format = 0;
            foreach (string line in Encoding.UTF8.GetString(output).Split('\n')) {
                int cut = line.IndexOf('=');
                if (cut <= 0) continue;
                string key = line[..cut].Trim(), value = line[(cut + 1)..].Trim();
                switch (key) {
                    case "width": int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width); break;
                    case "height": int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height); break;
                    case "rotation" or "TAG:rotate":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double turn)) rotation = (int)Math.Round(turn);
                        break;
                    case "duration":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)) {
                            // The stream's own length comes first in the output, the file's after it.
                            if (stream == 0 && format == 0 && line.Length > 0) stream = seconds; else format = seconds;
                        }
                        break;
                }
            }
            if (width <= 0 || height <= 0) return null;
            double length = format > 0 ? format : stream;
            return new MediaFacts(width, height, length * 1000, rotation);
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }
}

/// <summary>The picture size (upright) and length of a file, for "Details".</summary>
public static class MediaFactsReader {
    /// <summary>A photo's size comes from its header (FFmpeg for HEIC and AVIF); a video's size and length from
    /// ffprobe. Null when the file is not there or nothing can read it.</summary>
    public static MediaFacts? Read(string path, string? ffmpeg, string? ffprobe) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        try {
            if (!File.Exists(path)) return null;
            if (FileKinds.IsVideo(path)) {
                var facts = ffprobe == null ? null : Ffmpeg.Probe(ffprobe, path);
                if (facts == null) return new MediaFacts(0, 0, 0, 0);
                var (width, height) = facts.Upright;
                return new MediaFacts(width, height, facts.DurationMs, 0);
            }
            if (FileKinds.UsesFfmpeg(path)) {
                if (ffprobe != null && Ffmpeg.Probe(ffprobe, path) is { } probed) { var (w, h) = probed.Upright; return new MediaFacts(w, h, 0, 0); }
                if (ffmpeg != null) { using var still = Ffmpeg.DecodeStill(ffmpeg, path, 0); if (still != null) return new MediaFacts(still.Width, still.Height, 0, 0); }
                return new MediaFacts(0, 0, 0, 0);
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var codec = SKCodec.Create(stream);
            if (codec == null) return new MediaFacts(0, 0, 0, 0);
            bool sideways = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
            return sideways ? new MediaFacts(codec.Info.Height, codec.Info.Width, 0, 0) : new MediaFacts(codec.Info.Width, codec.Info.Height, 0, 0);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>
/// Every encoder, decoder, filter and format the program's code asks FFmpeg for, in one place. The LGPL build
/// leaves out what is GPL only; a parts check asks the bundled FFmpeg for each name here, so a missing one is
/// found on the day the build is swapped and not when a person presses a button.
/// </summary>
public static class FfmpegNeeds {
    /// <summary>Making files: MP4 through Windows' own H.264 encoder (no libx264 in the LGPL build), moving WebP,
    /// GIF, and sound for MP4.</summary>
    public static readonly IReadOnlyList<string> Encoders = ["h264_mf", "libwebp_anim", "libwebp", "gif", "aac", "bmp", "mjpeg", "png", "rawvideo"];
    /// <summary>Reading HEIC (HEVC) and AVIF (AV1) stills, and the common video kinds for thumbnails and facts.</summary>
    public static readonly IReadOnlyList<string> Decoders = ["hevc", "av1", "h264", "vp9", "mjpeg", "png", "webp", "gif", "bmp", "aac", "mp3"];
    /// <summary>The adjustments (lutyuv stands in for the GPL-only eq), cutting and turning, joining, palettes for
    /// GIF, text, and sound speed; picking pictures by their time and telling those times (automatic thumbnails).</summary>
    public static readonly IReadOnlyList<string> Filters = [
        "lutyuv", "lut", "blend", "maskedmerge", "extractplanes", "mergeplanes", "hue", "colortemperature", "unsharp", "xfade", "palettegen", "paletteuse", "drawtext",
        "scale", "crop", "pad", "rotate", "transpose", "fps", "format", "split", "overlay", "setpts", "trim", "concat", "atempo", "aresample", "volume",
        "select", "showinfo",
    ];
    public static readonly IReadOnlyList<string> Muxers = ["mp4", "gif", "webp", "image2pipe", "rawvideo", "mjpeg", "matroska"];
    public static readonly IReadOnlyList<string> Demuxers = ["mov", "matroska", "gif", "image2pipe", "rawvideo", "avi", "mpegts"];
    /// <summary>What writes into a made H.264 file which matrix its colors are in (Windows' encoder leaves that out).</summary>
    public static readonly IReadOnlyList<string> BitstreamFilters = ["h264_metadata"];
    /// <summary>GPL-only names the code must never ask for (the old app's one use of them was eq).</summary>
    public static readonly IReadOnlyList<string> NeverAsked = ["eq", "libx264", "libx265", "boxblur", "delogo", "hqdn3d", "smartblur"];

    /// <summary>The names missing from the bundled FFmpeg, as "kind: name". Empty when everything is there.</summary>
    public static List<string> Missing(string ffmpeg) {
        var missing = new List<string>();
        void Check(string what, string listSwitch, IReadOnlyList<string> names, Func<string, string?> nameOfLine) {
            var (exit, output, _) = Ffmpeg.Run(ffmpeg, "-hide_banner " + listSwitch, 30000);
            if (exit != 0) { missing.Add(what + ": the list could not be read"); return; }
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (string line in Encoding.UTF8.GetString(output).Split('\n')) {
                string? name = nameOfLine(line);
                if (name != null) foreach (string one in name.Split(',')) have.Add(one);
            }
            foreach (string name in names) if (!have.Contains(name)) missing.Add(what + ": " + name);
        }
        // Lines look like " V....D h264_mf   H264 via MediaFoundation" (codecs), " T.. lutyuv  V->V  …" (filters),
        // "  E mp4   MP4 (MPEG-4 Part 14)" (formats): the name is the second word.
        static string? Second(string line) {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && !parts[0].StartsWith('-') && !parts[0].EndsWith(':') ? parts[1] : null;
        }
        Check("encoder", "-encoders", Encoders, Second);
        Check("decoder", "-decoders", Decoders, Second);
        Check("filter", "-filters", Filters, Second);
        Check("muxer", "-muxers", Muxers, Second);
        Check("demuxer", "-demuxers", Demuxers, Second);
        // (This list is one name on each line.)
        Check("bitstream filter", "-bsfs", BitstreamFilters, line => line.Trim() is { Length: > 0 } name && !name.Contains(' ') ? name : null);
        return missing;
    }

    /// <summary>The license line of the bundled build: must say LGPL and must not have been configured with GPL parts.</summary>
    public static (bool Lgpl, string Line) License(string ffmpeg) {
        var (_, output, errors) = Ffmpeg.Run(ffmpeg, "-hide_banner -L", 30000);
        string text = Encoding.UTF8.GetString(output) + errors;
        var (_, version, versionErrors) = Ffmpeg.Run(ffmpeg, "-version", 30000);
        string configuration = Encoding.UTF8.GetString(version) + versionErrors;
        bool gpl = configuration.Contains("--enable-gpl", StringComparison.Ordinal) || configuration.Contains("--enable-nonfree", StringComparison.Ordinal);
        bool lgpl = text.Contains("GNU Lesser General Public", StringComparison.Ordinal) && !gpl;
        string line = text.Split('\n').FirstOrDefault(l => l.Contains("License", StringComparison.OrdinalIgnoreCase)) ?? "";
        return (lgpl, line.Trim());
    }
}
