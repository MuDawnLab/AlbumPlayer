using System.Globalization;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>
/// Makes a GIF or WebP that is there already smaller (the old app's "make this moving picture smaller"): a copy under a
/// size, never over the file itself. What is see-through stays see-through, and it plays as often as it did. Smaller
/// pictures first; where that is as small as it makes sense, fewer pictures a second.
/// </summary>
public static class MovingShrink {
    // Not smaller than this on the long side; fewer pictures a second come next.
    const int SmallestSide = 240, FewestPictures = 5, MostTries = 24;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="Over">It is as small as it goes and still over what was asked for.</param>
    public sealed record Result(string File, long Bytes, bool Over);

    /// <summary>The smaller file, in the work folder (whoever asked moves it and deletes it). Null: not a moving picture.</summary>
    public static Result? Make(string ffmpeg, string path, string workFolder, double targetMb, int quality, Action<double>? progress, CancellationToken stop) {
        IoGuard.AssertOffUi();
        return Make(ffmpeg, Read(path), path, workFolder, targetMb, quality, progress, stop);
    }

    /// <summary>The file as it is on its drive: the only part of the work that asks the drive.</summary>
    public static byte[] Read(string path) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        return File.ReadAllBytes(path);
    }

    /// <summary>The same from a file that was read already (<see cref="Read"/>): the making asks nothing of the file's drive, so
    /// it need not hold that drive's line while it tries one size after another.</summary>
    /// <param name="path">Only its ending is looked at (.webp, else a GIF).</param>
    public static Result? Make(string ffmpeg, byte[] file, string path, string workFolder, double targetMb, int quality, Action<double>? progress, CancellationToken stop) {
        IoGuard.AssertOffUi();
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.FrameCount < 2) return null;
        var frames = codec.FrameInfo;
        int[] shown = frames.Select(f => Mpv.MovingPicture.ShownFor(f.Duration)).ToArray();
        double seconds = Math.Max(0.05, shown.Sum() / 1000.0);
        // Sampled as finely as its quickest picture, so a short picture between two long ones isn't lost.
        int rate = Math.Clamp((int)Math.Round(Math.Max(frames.Length / seconds, 1000.0 / shown.Min())), FewestPictures, 50);
        string ext = path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp" : ".gif";
        int plays = PlaysOf(file, ext), width = codec.Info.Width, height = codec.Info.Height, side = Math.Max(width, height);
        long limit = (long)(targetMb * 1048576);
        Directory.CreateDirectory(workFolder);
        string made = Path.Combine(workFolder, "moving-" + Guid.NewGuid().ToString("N")[..10] + ext);
        bool ok = false;
        try {
            for (int attempt = 0; ; attempt++) {
                stop.ThrowIfCancellationRequested();
                progress?.Invoke(0);
                double scale = Math.Min(1, (double)side / Math.Max(width, height));
                int w = Math.Max(2, (int)Math.Round(width * scale)), h = Math.Max(2, (int)Math.Round(height * scale));
                Encode(ffmpeg, codec, frames, shown, rate, w, h, ext, plays, Math.Clamp(quality, 1, 100), made, progress, stop);
                long bytes = new FileInfo(made).Length;
                if (bytes <= limit) { ok = true; return new Result(made, bytes, false); }
                if (attempt >= MostTries) { ok = true; return new Result(made, bytes, true); }
                double ratio = Math.Sqrt(limit * 0.9 / bytes);
                int next = (int)Math.Floor(side * ratio);
                if (next >= SmallestSide && next < side) side = next;
                else if (next >= SmallestSide) side = Math.Max(SmallestSide, side - 16);
                else if (side > SmallestSide) side = SmallestSide;
                else if (rate > FewestPictures) rate = Math.Max(FewestPictures, (int)Math.Floor(rate * ratio * ratio));
                else { ok = true; return new Result(made, bytes, true); }
            }
        } finally { if (!ok) MovingMaker.Delete(made); }
    }

    static void Encode(string ffmpeg, SKCodec codec, SKCodecFrameInfo[] frames, int[] shown, int rate, int w, int h, string ext, int plays, int quality, string made, Action<double>? progress, CancellationToken stop) {
        int width = codec.Info.Width, height = codec.Info.Height, total = Math.Max(1, (int)Math.Ceiling(shown.Sum() / 1000.0 * rate - 0.001));
        string graph = "[0:v]scale=" + w.ToString(Inv) + ":" + h.ToString(Inv) + ":flags=lanczos,format=rgba";
        if (ext == ".gif") {
            int colors = quality >= 88 ? 256 : Math.Max(16, (int)Math.Round(quality * 2.6));
            string dither = quality >= 85 ? "sierra2_4a" : "bayer:bayer_scale=" + (quality >= 60 ? "4" : "5");
            graph += ",split[a][b];[a]palettegen=stats_mode=full" + (colors < 256 ? ":max_colors=" + colors.ToString(Inv) : "") + ":reserve_transparent=1[p];[b][p]paletteuse=dither=" + dither + ":diff_mode=rectangle:alpha_threshold=128[out]";
        } else graph += "[out]";
        string output = ext == ".gif" ? "-loop " + (plays == 0 ? "0" : plays == 1 ? "-1" : (plays - 1).ToString(Inv)) + " -f gif"
            : "-c:v libwebp_anim -pix_fmt yuva420p -quality " + quality.ToString(Inv) + " -loop " + plays.ToString(Inv) + " -f webp";
        string arguments = string.Create(Inv, $"-v error -y -f rawvideo -pix_fmt rgba -s {width}x{height} -r {rate} -i pipe:0 -an -filter_complex \"{graph}\" -map [out] {output} ") + Ffmpeg.Quote(made);
        bool whole = Ffmpeg.Read(ffmpeg, arguments, stop, from => from.CopyTo(Stream.Null), to => {
            using var canvas = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            byte[] row = GC.AllocateUninitializedArray<byte>(width * 4 * height);
            int have = -1, at = 0;
            double until = shown[0];
            for (int n = 0; n < total; n++) {
                stop.ThrowIfCancellationRequested();
                double ms = n * 1000.0 / rate;
                while (at + 1 < frames.Length && ms >= until - 0.001) until += shown[++at];
                for (; have < at; have++)
                    if (codec.GetPixels(canvas.Info, canvas.GetPixels(), new SKCodecOptions(have + 1, have)) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new IOException("a picture could not be read");
                Marshal.Copy(canvas.GetPixels(), row, 0, row.Length);
                Solid(row);
                to.Write(row, 0, row.Length);
                progress?.Invoke(0.9 * (n + 1) / total);
            }
        }, quiet: true);
        if (!whole || !File.Exists(made) || new FileInfo(made).Length < 40) throw new InvalidOperationException("FFmpeg could not make the file");
        progress?.Invoke(1);
    }

    // The colors are multiplied by how solid they are while the pictures are put together; FFmpeg wants them plain.
    static void Solid(byte[] rgba) {
        for (int i = 0; i < rgba.Length; i += 4) {
            int a = rgba[i + 3];
            if (a is 0 or 255) continue;
            rgba[i] = (byte)Math.Min(255, (rgba[i] * 255 + a / 2) / a);
            rgba[i + 1] = (byte)Math.Min(255, (rgba[i + 1] * 255 + a / 2) / a);
            rgba[i + 2] = (byte)Math.Min(255, (rgba[i + 2] * 255 + a / 2) / a);
        }
    }

    /// <summary>How many times a GIF or WebP plays as made (0: for ever). GIF: no loop block is once; the block counts the
    /// plays after the first. WebP: the count of its ANIM part.</summary>
    public static int PlaysOf(byte[] file, string ext) {
        if (ext == ".webp") {
            int at = file.AsSpan().IndexOf("ANIM"u8);
            return at >= 0 && at + 14 <= file.Length ? file[at + 12] | file[at + 13] << 8 : 0;
        }
        int mark = file.AsSpan().IndexOf("NETSCAPE2.0"u8);
        if (mark < 0 || mark + 15 > file.Length) return 1;
        int block = mark + 11;   // size 3, id 1, count (2 bytes, little end)
        if (file[block] != 3 || file[block + 1] != 1) return 0;
        int loops = file[block + 2] | file[block + 3] << 8;
        return loops == 0 ? 0 : Math.Min(100, loops + 1);
    }
}
