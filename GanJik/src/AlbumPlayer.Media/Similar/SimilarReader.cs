using System.Globalization;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>What reading one picture for "similar photos" gave.</summary>
public readonly record struct SimilarRead(int Width, int Height, ulong Hash, bool HasHash, bool Flat, bool Moving, bool Failed, double? BrightnessSpread = null);

/// <summary>
/// Reads a picture small (about 128 pixels on its long side, upright) and works out its fingerprint. Runs in the
/// helper copy of the program (<c>--similar</c>): a picture that makes a decoder fail badly ends only that copy,
/// and the search carries on with the rest. Moving pictures (animated GIF and WebP) get no fingerprint: only
/// exact copies of them are found.
/// </summary>
public static class SimilarReader {
    const int Small = 128;

    public static SimilarRead Read(string path, string? ffmpeg, string? ffprobe) {
        IoGuard.AssertOffUi();
        try {
            if (FileKinds.UsesFfmpeg(path)) {
                if (ffmpeg == null) return Failed;
                var facts = MediaFactsReader.Read(path, ffmpeg, ffprobe);
                using var still = Ffmpeg.DecodeStill(ffmpeg, path, Small);
                if (still == null) return Failed;
                return Finish(still, facts?.Width ?? 0, facts?.Height ?? 0);
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            using var codec = SKCodec.Create(stream);
            if (codec == null) return Failed;
            var info = codec.Info;
            bool sideways = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
            int width = sideways ? info.Height : info.Width, height = sideways ? info.Width : info.Height;
            if (codec.FrameCount > 1) return new SimilarRead(width, height, 0, false, false, true, false);
            int longer = Math.Max(info.Width, info.Height);
            if (longer <= 0) return Failed;
            float scale = longer > Small ? (float)Small / longer : 1f;
            var size = scale < 1f ? codec.GetScaledDimensions(TileSupply<object>.EighthAtOrAbove(scale)) : new SKSizeI(info.Width, info.Height);
            using var read = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            var result = codec.GetPixels(read.Info, read.GetPixels());
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) return Failed;
            using var upright = CoverRender.Upright(read, codec.EncodedOrigin);
            return Finish(upright, width, height);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) {
            return Failed;
        }
    }

    static readonly SimilarRead Failed = new(0, 0, 0, false, false, false, true);

    // The upright picture (opaque, on white) as 32×32 brightness values, then the fingerprint.
    static SimilarRead Finish(SKBitmap upright, int width, int height) {
        if (width <= 0 || height <= 0) { width = upright.Width; height = upright.Height; }
        var pixels = upright.GetPixelSpan();
        var gray = SimilarFiles.Gray(pixels, upright.Width, upright.Height, upright.RowBytes);
        ulong hash = SimilarFiles.Fingerprint(gray, out bool flat, out double spread);
        return new SimilarRead(width, height, hash, true, flat, false, false, spread);
    }

    // ----- the helper's lines -----

    /// <summary>"pic &lt;index&gt; &lt;width&gt; &lt;height&gt; &lt;hash|x|-&gt; &lt;flags&gt;_": one picture done. The closing "_"
    /// says the line is whole (the helper may be stopped in the middle of writing it).</summary>
    public static string Line(int index, SimilarRead read) {
        var inv = CultureInfo.InvariantCulture;
        string hash = read.HasHash ? read.Hash.ToString("x16", inv) : read.Moving ? "-" : "x";
        return "pic " + index.ToString(inv) + " " + read.Width.ToString(inv) + " " + read.Height.ToString(inv) + " " + hash + " " +
            (read.Flat ? "f" : "") + (read.Moving ? "m" : "") + (read.BrightnessSpread is { } sd ? ":" + sd.ToString("R", inv) : "") + "_";
    }

    /// <summary>A line the helper wrote, read back; null when it is not a whole picture line.</summary>
    public static (int Index, SimilarRead Read)? Parse(string line) {
        var p = line.Split(' ');
        if (p.Length != 6 || p[0] != "pic" || !p[5].EndsWith('_')) return null;
        var inv = CultureInfo.InvariantCulture;
        if (!int.TryParse(p[1], NumberStyles.Integer, inv, out int index) || index < 0) return null;
        int.TryParse(p[2], NumberStyles.Integer, inv, out int w);
        int.TryParse(p[3], NumberStyles.Integer, inv, out int h);
        ulong hash = 0;
        bool ok = p[4].Length == 16 && ulong.TryParse(p[4], NumberStyles.HexNumber, inv, out hash);
        string flags = p[5][..^1];
        double? spread = null;
        int separator = flags.IndexOf(':');
        if (separator >= 0) {
            if (!double.TryParse(flags.AsSpan(separator + 1), NumberStyles.Float, inv, out double sd) || !double.IsFinite(sd) || sd is < 0 or > 255) return null;
            spread = sd;
            flags = flags[..separator];
        }
        return (index, new SimilarRead(w, h, hash, ok, flags.Contains('f'), flags.Contains('m'), !ok && p[4] == "x", spread));
    }

    /// <summary>
    /// The helper itself: reads the pictures listed in <paramref name="list"/> (one path per line, UTF-8) with a few
    /// threads and writes a line for each to <paramref name="output"/> as soon as it is done, "go &lt;index&gt;" before
    /// each starts. Progress goes to the standard output as "progress &lt;done&gt; &lt;total&gt;".
    /// </summary>
    public static int RunChild(string list, string output, int threads, string? ffmpeg, string? ffprobe) {
        string[] paths;
        try { paths = File.ReadAllLines(list, System.Text.Encoding.UTF8); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return 2; }
        using var writer = new StreamWriter(output, false, new System.Text.UTF8Encoding(false));
        var gate = new Lock();
        int done = 0, next = -1;
        void Write(string line) { lock (gate) { writer.Write(line + "\n"); writer.Flush(); } }
        void Worker() {
            for (;;) {
                int i = Interlocked.Increment(ref next);
                if (i >= paths.Length) return;
                // Before it starts: if this picture ends the helper, the parent knows which ones were in hand.
                Write("go " + i.ToString(CultureInfo.InvariantCulture));
                var read = Read(paths[i], ffmpeg, ffprobe);
                Write(Line(i, read));
                int now = Interlocked.Increment(ref done);
                if (now % 16 == 0 || now == paths.Length) { lock (gate) { Console.Out.WriteLine("progress " + now + " " + paths.Length); Console.Out.Flush(); } }
            }
        }
        var workers = Enumerable.Range(0, Math.Clamp(threads, 1, 8)).Select(_ => new Thread(Worker) { IsBackground = true }).ToList();
        foreach (var t in workers) t.Start();
        foreach (var t in workers) t.Join();
        return 0;
    }
}
