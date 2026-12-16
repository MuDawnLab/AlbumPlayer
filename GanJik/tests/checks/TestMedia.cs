using System.Globalization;
using AlbumPlayer.Media;

namespace AlbumPlayer.Checks;

/// <summary>
/// Made-up videos and pictures for the checks, made once with the bundled FFmpeg and kept in App\out\test-media
/// (not in the repository). H.264 like the videos people have, each scene numbered, so a check can tell which
/// scene is on screen. No person's file is ever used.
/// </summary>
public static class TestMedia {
    public static string Root() {
        for (string? folder = AppContext.BaseDirectory; folder != null; folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar)))
            if (File.Exists(Path.Combine(folder, "Directory.Packages.props"))) return folder;
        throw new InvalidOperationException("The App folder was not found above " + AppContext.BaseDirectory);
    }

    // An isolated run must not pick up a previous run's frames or generated media with the same name.
    public static string Folder => Environment.GetEnvironmentVariable("GANJIK_TEMP_MEDIA") == "1"
        ? Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "test-media")
        : Path.Combine(Root(), "out", "test-media");

    /// <summary>
    /// The folder of sample videos and photos kept on this PC for checks that need real files (not in the repository).
    /// Named by the GANJIK_REAL environment variable, or else by the first line of App\.real-media.txt (a file kept
    /// out of the repository, so no one's own folder is written into the source). Null when neither names a folder
    /// that is there: the checks that need it then skip.
    /// </summary>
    public static string? RealFolder() {
        string? asked = Environment.GetEnvironmentVariable("GANJIK_REAL");
        if (string.IsNullOrWhiteSpace(asked)) {
            string note = Path.Combine(Root(), ".real-media.txt");
            if (File.Exists(note)) asked = File.ReadLines(note).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);
        }
        return !string.IsNullOrWhiteSpace(asked) && Directory.Exists(asked) ? Path.GetFullPath(asked) : null;
    }

    /// <summary>One file in <see cref="RealFolder"/>, or null when the folder or the file is not there.</summary>
    public static string? RealFile(string name) {
        string? path = RealFolder() is { } folder ? Path.Combine(folder, name) : null;
        return path != null && File.Exists(path) ? path : null;
    }

    public static string? Ffmpeg() {
        string exe = Path.Combine(Root(), ".ffmpeg", "bin", "ffmpeg.exe");
        return File.Exists(exe) ? exe : null;
    }

    public static string? Ffprobe() {
        string exe = Path.Combine(Root(), ".ffmpeg", "bin", "ffprobe.exe");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>
    /// A numbered test video. <paramref name="fps"/> scenes a second; every scene shows its own number and the
    /// picture keeps moving, so no two scenes are alike. With a sound track unless <paramref name="sound"/> is false
    /// (a track of silence: the speaker is opened and fed as for any sound, and nobody hears a check run).
    /// Returns null when FFmpeg is not there or could not make it.
    /// </summary>
    public static string? Video(string name, int width, int height, double fps, double seconds, bool sound = true, string extraFilter = "",
        string codec = "h264_mf", bool defaultKeyInterval = false, int timeoutMs = 180000) {
        string path = Path.Combine(Folder, name);
        if (File.Exists(path) && new FileInfo(path).Length > 1000) return path;
        string? ffmpeg = Ffmpeg();
        if (ffmpeg == null) return null;
        Directory.CreateDirectory(Folder);
        var inv = CultureInfo.InvariantCulture;
        string rate = fps.ToString("0.###", inv), length = seconds.ToString("0.###", inv);
        int font = Math.Max(24, height / 9);
        string picture = $"testsrc2=size={width}x{height}:rate={rate}:duration={length},drawtext=text='%{{n}}':fontcolor=white:fontsize={font}:box=1:boxcolor=black@0.7:x=(w-tw)/2:y=h/8,format=yuv420p{extraFilter}";
        string audio = sound ? $" -f lavfi -i anullsrc=r=48000:cl=mono:d={length}" : "";
        string encode = codec == "h264_mf" ? "-c:v h264_mf -rate_control quality -quality 70" : "-c:v " + codec;
        if (codec == "h264_mf" && !defaultKeyInterval) encode += " -g " + Math.Max(1, (int)Math.Round(fps));
        string temp = path + ".tmp" + Path.GetExtension(path);
        string arguments = $"-hide_banner -loglevel error -y -f lavfi -i {AlbumPlayer.Media.Ffmpeg.Quote(picture)}{audio} {encode}{(sound ? " -c:a aac -b:a 96k" : " -an")} -movflags +faststart {AlbumPlayer.Media.Ffmpeg.Quote(temp)}";
        try {
            var (exit, _, errors) = AlbumPlayer.Media.Ffmpeg.Run(ffmpeg, arguments, timeoutMs);
            if (exit != 0 || !File.Exists(temp)) { Harness.Say("      (could not make " + name + ": " + errors.Trim().Split('\n').LastOrDefault() + ")"); return null; }
            File.Move(temp, path, true);
            return path;
        } catch (Exception problem) { Harness.Say("      (could not make " + name + ": " + problem.Message + ")"); return null; }
    }

    /// <summary>A made-up JPEG of this size.</summary>
    public static string Photo(string name, int width, int height, int seed) {
        string path = Path.Combine(Folder, name);
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Folder);
        using var picture = Pictures.MadeUp(width, height, seed);
        if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) Pictures.SavePng(picture, path); else Pictures.SaveJpeg(picture, path, 92);
        return path;
    }

    /// <summary>Anything FFmpeg can make from a lavfi picture source (a moving GIF or WebP, an odd container).</summary>
    public static string? Made(string name, string arguments) {
        string path = Path.Combine(Folder, name);
        if (File.Exists(path) && new FileInfo(path).Length > 100) return path;
        string? ffmpeg = Ffmpeg();
        if (ffmpeg == null) return null;
        Directory.CreateDirectory(Folder);
        try {
            var (exit, _, errors) = AlbumPlayer.Media.Ffmpeg.Run(ffmpeg, "-hide_banner -loglevel error -y " + arguments + " " + AlbumPlayer.Media.Ffmpeg.Quote(path), 180000);
            if (exit != 0 || !File.Exists(path)) { Harness.Say("      (could not make " + name + ": " + errors.Trim().Split('\n').LastOrDefault() + ")"); return null; }
            return path;
        } catch (Exception problem) { Harness.Say("      (could not make " + name + ": " + problem.Message + ")"); return null; }
    }

    /// <summary>The usual set: five H.264 videos of different shapes and sizes.</summary>
    public static List<string> Videos() {
        var list = new List<string?> {
            Video("v1-1080p30.mp4", 1920, 1080, 30, 20),
            Video("v2-tall-1080x1920.mp4", 1080, 1920, 30, 12),
            Video("v3-square-1080.mp4", 1080, 1080, 30, 12),
            Video("v4-1080p60.mp4", 1920, 1080, 60, 12),
            Video("v5-4k30.mp4", 3840, 2160, 30, 10),
        };
        return list.Where(v => v != null).Select(v => v!).ToList();
    }
}
