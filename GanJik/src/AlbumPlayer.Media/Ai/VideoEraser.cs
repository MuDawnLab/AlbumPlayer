using System.Diagnostics;
using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.Media.Ai;

public enum VideoEraseMethod {
    Delogo = 0,
    TemporalMedian = 1,
    LocalLama = 2,
    ExternalApi = 3,
}

/// <summary>Normalized rectangle (0..1) in upright video coordinates marking a region to erase.</summary>
public readonly record struct VideoEraseBox(double X, double Y, double W, double H);

public readonly record struct PixelBox(int X, int Y, int W, int H);

public sealed record VideoEraseRequest {
    public required string SourcePath { get; init; }
    public required string OutputTempPath { get; init; }
    public required IReadOnlyList<VideoEraseBox> Boxes { get; init; }
    public required VideoEraseMethod Method { get; init; }
    public double? StartSec { get; init; }
    public double? EndSec { get; init; }
    public int WindowRadius { get; init; } = 15;
    public int FeatherPx { get; init; } = 6;
    public AppPaths? Paths { get; init; }
    public ImageEditApiConfig? ApiConfig { get; init; }
}

public sealed record VideoEraseOutcome(bool Ok, bool Cancelled, string Error, double OutputDurationMs) {
    public static VideoEraseOutcome Success(double durationMs) => new(true, false, "", durationMs);
    public static VideoEraseOutcome Stopped() => new(false, true, "", 0);
    public static VideoEraseOutcome Fail(string error) => new(false, false, error, 0);
}

/// <summary>
/// Video text and watermark erasing engine supporting four modes:
/// 1) Offline FFmpeg delogo interpolation (fast, handles long videos),
/// 2) Offline streaming temporal median background restoration with cosine feathering,
/// 3) Offline local LaMa ONNX frame-by-frame inpainting (short clips),
/// 4) External AI video inpainting API (fal.ai / Replicate, short clips).
/// </summary>
public static class VideoEraser {
    const int EncodeQuality = 90;
    const int TimeoutMs = 6 * 3600 * 1000;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Extracts a single upright frame as an SKBitmap at the given timestamp for interactive preview.</summary>
    public static SKBitmap? ExtractFrameBitmap(string ffmpeg, string sourcePath, double timeSec, CancellationToken stop) {
        IoGuard.AssertOffUi();
        double t = Math.Max(0, timeSec);
        string args = $"-v error -nostdin -ss {t.ToString("0.######", Inv)} -i {Ffmpeg.Quote(sourcePath)} -frames:v 1 -f image2pipe -vcodec png -";
        try {
            var (exit, output, _) = Ffmpeg.Run(ffmpeg, args, 20000, stop, quiet: true);
            if (exit != 0 || output.Length < 32) return null;
            return SKBitmap.Decode(output);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return null;
        }
    }

    /// <summary>Converts normalized boxes to integer pixel rectangles safely clamped inside the frame (1px inset for delogo).</summary>
    public static List<PixelBox> ToPixelBoxes(IReadOnlyList<VideoEraseBox> boxes, int width, int height) {
        var result = new List<PixelBox>(boxes.Count);
        if (width < 8 || height < 8) return result;
        foreach (var b in boxes) {
            int x = Math.Clamp((int)Math.Round(b.X * width), 1, width - 3);
            int y = Math.Clamp((int)Math.Round(b.Y * height), 1, height - 3);
            int w = Math.Clamp((int)Math.Round(b.W * width), 2, width - 1 - x);
            int h = Math.Clamp((int)Math.Round(b.H * height), 2, height - 1 - y);
            if (w >= 2 && h >= 2) result.Add(new PixelBox(x, y, w, h));
        }
        return result;
    }

    /// <summary>
    /// Renders a fast single-frame preview at the given timestamp using Delogo, TemporalMedian, or LocalLama
    /// so the user can compare before/after before queuing the full video.
    /// </summary>
    public static SKBitmap? PreviewSingleFrame(
        string ffmpeg,
        string? ffprobe,
        string sourcePath,
        double timeSec,
        IReadOnlyList<VideoEraseBox> boxes,
        VideoEraseMethod method,
        int windowRadius,
        int featherPx,
        AppPaths? paths,
        CancellationToken stop, double from = 0, double until = double.PositiveInfinity) {
        IoGuard.AssertOffUi();
        if (boxes.Count == 0 || !double.IsFinite(timeSec) || !double.IsFinite(from)
            || from < 0 || timeSec < from || !(timeSec < until)) return null;
        double t = timeSec;

        if (method == VideoEraseMethod.Delogo) {
            int w = 0, h = 0;
            if (ffprobe != null && Ffmpeg.Probe(ffprobe, sourcePath, stop) is { } facts) {
                (w, h) = facts.Upright;
            }
            if (w < 8 || h < 8) {
                using var probeBmp = ExtractFrameBitmap(ffmpeg, sourcePath, t, stop);
                if (probeBmp == null) return null;
                w = probeBmp.Width;
                h = probeBmp.Height;
            }
            var pixelBoxes = ToPixelBoxes(boxes, w, h);
            if (pixelBoxes.Count == 0) return null;

            string maskPath = CreateRemoveLogoMask(w, h, pixelBoxes);
            try {
                string vf = BuildRemoveLogoFilter(maskPath);
                string args = $"-v error -nostdin -ss {t.ToString("0.######", Inv)} -i {Ffmpeg.Quote(sourcePath)} -frames:v 1 -vf {Ffmpeg.Quote(vf)} -f image2pipe -vcodec png -";
                var (exit, output, _) = Ffmpeg.Run(ffmpeg, args, 25000, stop, quiet: true);
                if (exit != 0 || output.Length < 32) return null;
                return SKBitmap.Decode(output);
            } finally {
                ClearFile(maskPath);
            }
        }

        using var rawTarget = ExtractFrameBitmap(ffmpeg, sourcePath, t, stop);
        if (rawTarget == null) return null;

        SKBitmap targetBgra;
        if (rawTarget.ColorType == SKColorType.Bgra8888) {
            targetBgra = rawTarget.Copy();
        } else {
            targetBgra = new SKBitmap(new SKImageInfo(rawTarget.Width, rawTarget.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var c = new SKCanvas(targetBgra);
            c.DrawBitmap(rawTarget, 0, 0);
        }

        try {
            var pixelBoxes = ToPixelBoxes(boxes, targetBgra.Width, targetBgra.Height);
            if (pixelBoxes.Count == 0) { targetBgra.Dispose(); return null; }

            if (method == VideoEraseMethod.LocalLama) {
                if (paths == null) { targetBgra.Dispose(); return null; }
                using var mask = new SKBitmap(new SKImageInfo(targetBgra.Width, targetBgra.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using (var mc = new SKCanvas(mask)) {
                    mc.Clear(SKColors.Black);
                    using var paint = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
                    foreach (var b in pixelBoxes)
                        mc.DrawRect(b.X, b.Y, b.W, b.H, paint);
                }
                var result = LocalAiModels.RunLamaInpaint(paths, targetBgra, mask, stop);
                targetBgra.Dispose();
                return result;
            }

            if (method == VideoEraseMethod.TemporalMedian) {
                double fps = ffprobe != null ? Ffmpeg.PicturesASecond(ffprobe, sourcePath, stop) : 30.0;
                if (!double.IsFinite(fps) || fps <= 0.1 || fps > 240) fps = 30.0;

                int radius = Math.Clamp(windowRadius, 3, 60);
                int feather = Math.Clamp(featherPx, 0, 24);

                var (stripW, stripH, offsets, turn) = Strip(pixelBoxes);
                int frameRgbBytes = checked(stripW * stripH * 3);
                if (frameRgbBytes <= 0) { targetBgra.Dispose(); return null; }

                int effRadius = EffectiveRadius(radius, frameRgbBytes);
                if (effRadius < 1) { targetBgra.Dispose(); return null; }
                long center = Math.Max(0, (long)Math.Round((t - from) * fps));
                long first = Math.Max(0, center - effRadius);
                int frameCount = (int)(center - first) + effRadius + 1;
                double winStart = from + first / fps;
                if (winStart >= until) { targetBgra.Dispose(); return null; }
                string duration = double.IsFinite(until) ? $"-t {(until - winStart).ToString("0.######", Inv)} " : "";
                string decFilter = BuildStripDecodeFilter(pixelBoxes, stripH, turn, fps);
                string decArgs = $"-v error -nostdin -ss {winStart.ToString("0.######", Inv)} {duration}-i {Ffmpeg.Quote(sourcePath)}"
                    + $" -frames:v {frameCount} -filter_complex {Ffmpeg.Quote(decFilter)} -map \"[out]\" -an -sn -dn -f rawvideo -pix_fmt rgb24 -";
                var (exit, output, _) = Ffmpeg.Run(ffmpeg, decArgs, 30000, stop, quiet: true);
                int nFrames = exit == 0 ? output.Length / frameRgbBytes : 0;
                if (nFrames <= 0) { targetBgra.Dispose(); return null; }

                byte[] rVals = new byte[nFrames];
                byte[] gVals = new byte[nFrames];
                byte[] bVals = new byte[nFrames];
                for (int bi = 0; bi < pixelBoxes.Count; bi++) {
                    var b = pixelBoxes[bi];
                    int ox = offsets[bi];
                    for (int y = 0; y < b.H; y++) {
                        int dy = Math.Min(y, b.H - 1 - y);
                        for (int x = 0; x < b.W; x++) {
                            int dx = Math.Min(x, b.W - 1 - x);
                            int d = Math.Min(dx, dy);
                            double alpha;
                            if (feather <= 0 || d >= feather) {
                                alpha = 1.0;
                            } else {
                                double u = (d + 0.5) / feather;
                                alpha = 0.5 * (1.0 - Math.Cos(Math.PI * Math.Clamp(u, 0, 1)));
                            }
                            if (alpha <= 0.001) continue;

                            int pixOff = (turn[bi] ? x * stripW + ox + b.H - 1 - y : y * stripW + ox + x) * 3;
                            for (int k = 0; k < nFrames; k++) {
                                int baseIdx = k * frameRgbBytes + pixOff;
                                rVals[k] = output[baseIdx];
                                gVals[k] = output[baseIdx + 1];
                                bVals[k] = output[baseIdx + 2];
                            }
                            Array.Sort(rVals);
                            Array.Sort(gVals);
                            Array.Sort(bVals);
                            int mid = nFrames >> 1;
                            byte mr = rVals[mid], mg = gVals[mid], mb = bVals[mid];

                            if (alpha >= 0.999) {
                                targetBgra.SetPixel(b.X + x, b.Y + y, new SKColor(mr, mg, mb, 255));
                            } else {
                                var orig = targetBgra.GetPixel(b.X + x, b.Y + y);
                                byte rr = (byte)Math.Clamp((int)Math.Round(orig.Red * (1 - alpha) + mr * alpha), 0, 255);
                                byte rg = (byte)Math.Clamp((int)Math.Round(orig.Green * (1 - alpha) + mg * alpha), 0, 255);
                                byte rb = (byte)Math.Clamp((int)Math.Round(orig.Blue * (1 - alpha) + mb * alpha), 0, 255);
                                targetBgra.SetPixel(b.X + x, b.Y + y, new SKColor(rr, rg, rb, 255));
                            }
                        }
                    }
                }
                return targetBgra;
            }

            targetBgra.Dispose();
            return null;
        } catch {
            targetBgra.Dispose();
            throw;
        }
    }

    /// <summary>Runs the selected video erasing pipeline and writes the finished MP4 into OutputTempPath.</summary>
    public static async Task<VideoEraseOutcome> RunAsync(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoEraseRequest req,
        Action<double>? progress,
        CancellationToken stop) {
        IoGuard.AssertOffUi();

        if (req.Boxes.Count == 0)
            return VideoEraseOutcome.Fail(L.P("지울 영역이 지정되지 않았어요.", "No area marked to erase."));

        var facts = Ffmpeg.Probe(ffprobe, req.SourcePath, stop);
        if (facts is not { DurationMs: > 0 })
            return VideoEraseOutcome.Fail(CutTexts.Unreadable.Now);

        var (uprightW, uprightH) = facts.Upright;
        if (uprightW < 8 || uprightH < 8)
            return VideoEraseOutcome.Fail(CutTexts.Unreadable.Now);

        var pixelBoxes = ToPixelBoxes(req.Boxes, uprightW, uprightH);
        if (pixelBoxes.Count == 0)
            return VideoEraseOutcome.Fail(L.P("지울 영역이 너무 작아요.", "The marked area is too small."));

        double totalDurSec = facts.DurationMs / 1000.0;
        var (startSec, endSec, validRange) = CutRules.VideoRangeSeconds(totalDurSec, req.StartSec, req.EndSec);
        if (!validRange) return VideoEraseOutcome.Fail(VideoAiTexts.InvalidRange.Now);
        bool hasRange = req.StartSec.HasValue || req.EndSec.HasValue;
        double clipDurSec = endSec - startSec;
        double fps = Ffmpeg.PicturesASecond(ffprobe, req.SourcePath, stop);
        if (!double.IsFinite(fps) || fps <= 0.1 || fps > 240) fps = 30.0;

        bool hasAudio = ProbeHasAudio(ffprobe, req.SourcePath, stop);
        int outW = Math.Max(2, uprightW / 2 * 2);
        int outH = Math.Max(2, uprightH / 2 * 2);

        try {
            return req.Method switch {
                VideoEraseMethod.Delogo => RunDelogo(ffmpeg, ffprobe, encoders, req, pixelBoxes, hasRange, startSec, clipDurSec, uprightW, uprightH, outW, outH, fps, hasAudio, progress, stop),
                VideoEraseMethod.TemporalMedian => RunTemporalMedian(ffmpeg, ffprobe, encoders, req, pixelBoxes, hasRange, startSec, clipDurSec, uprightW, uprightH, outW, outH, fps, hasAudio, progress, stop),
                VideoEraseMethod.LocalLama => RunLocalLama(ffmpeg, ffprobe, encoders, req, pixelBoxes, hasRange, startSec, clipDurSec, uprightW, uprightH, outW, outH, fps, hasAudio, progress, stop),
                VideoEraseMethod.ExternalApi => await RunExternalApiAsync(ffmpeg, ffprobe, encoders, req, pixelBoxes, hasRange, startSec, clipDurSec, uprightW, uprightH, outW, outH, fps, hasAudio, progress, stop).ConfigureAwait(false),
                _ => VideoEraseOutcome.Fail("Unsupported method."),
            };
        } catch (OperationCanceledException) {
            return VideoEraseOutcome.Stopped();
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return VideoEraseOutcome.Fail(ex.Message);
        }
    }

    // ───────── Method 1: Offline FFmpeg Surround Interpolation (removelogo, LGPL) ─────────

    static string CreateRemoveLogoMask(int width, int height, List<PixelBox> boxes) {
        string maskPath = Path.Combine(Path.GetTempPath(), $"ap-mask-{Guid.NewGuid():N}.png");
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bmp)) {
            canvas.Clear(SKColors.Black);
            using var paint = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
            foreach (var b in boxes)
                canvas.DrawRect(b.X, b.Y, b.W, b.H, paint);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(maskPath);
        data.SaveTo(fs);
        return maskPath;
    }

    static string BuildRemoveLogoFilter(string maskPath) {
        string escaped = maskPath
            .Replace("\\", "/", StringComparison.Ordinal)
            .Replace(":", "\\:", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);
        return $"removelogo='{escaped}'";
    }

    static VideoEraseOutcome RunDelogo(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoEraseRequest req,
        List<PixelBox> boxes,
        bool hasRange,
        double startSec,
        double clipDurSec,
        int uprightW,
        int uprightH,
        int outW,
        int outH,
        double fps,
        bool hasAudio,
        Action<double>? progress,
        CancellationToken stop) {
        var usual = encoders.Choose(stop);
        if (usual == H264Encoder.None) return VideoEraseOutcome.Fail(CutTexts.NoEncoder.Now);

        string maskPath = CreateRemoveLogoMask(uprightW, uprightH, boxes);
        try {
            var filters = new List<string>(5) { BuildRemoveLogoFilter(maskPath) };
            filters.AddRange(FilterText.ForH264(outW, outH));
            string vf = FilterText.Chain(filters);

            string trimArgs = hasRange
                ? $"-ss {startSec.ToString("0.######", Inv)} -t {clipDurSec.ToString("0.######", Inv)} "
                : "";

            bool usualTried = false;
            string lastErr = "";
            foreach (var encoder in H264Chooser.ToTry(usual)) {
                stop.ThrowIfCancellationRequested();
                if (encoder == usual) usualTried = true;
                string encArgs = H264.Arguments(encoder, EncodeQuality, outW, outH, fps);

                // Try audio stream copy first for speed, then fall back to AAC re-encode if container rejects copy.
                string[] audioModes = hasAudio ? ["-c:a copy", "-c:a aac -b:a 192k"] : ["-an"];
                foreach (string audioArg in audioModes) {
                    stop.ThrowIfCancellationRequested();
                    string args = $"-v error -nostdin -y {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
                        + $" -map 0:V:0{(hasAudio ? " -map 0:a?" : "")} -sn -dn -vf {Ffmpeg.Quote(vf)} {encArgs} {audioArg}"
                        + $" -map_metadata 0 -movflags use_metadata_tags+faststart -truncate 0 -progress pipe:1 -nostats -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

                    var (exit, errors) = Ffmpeg.RunLines(ffmpeg, args, TimeoutMs, stop, line => {
                        if (CutRules.Written(line) is { } secs)
                            progress?.Invoke(Math.Clamp(secs / clipDurSec, 0, 0.99));
                    });

                    if (exit == 0 && ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                        if (encoder != usual && usualTried) encoders.Doubt(usual, stop);
                        double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
                        progress?.Invoke(1.0);
                        return VideoEraseOutcome.Success(durMs);
                    }
                    lastErr = LastErrorLine(errors);
                    ClearFile(req.OutputTempPath);
                }
            }
            return VideoEraseOutcome.Fail(string.IsNullOrWhiteSpace(lastErr) ? EditTexts.Failed.Now : lastErr);
        } finally {
            ClearFile(maskPath);
        }
    }

    // ───────── Method 2: Offline Streaming Temporal Median Background Restoration ─────────

    internal static int EffectiveRadius(int radius, int bytes) =>
        bytes <= 0 ? 0 : Math.Min(radius, (int)((96L * 1024 * 1024 / bytes - 1) / 2));

    internal static (long First, int Count) Samples(long center, int radius, long available) {
        long first = Math.Max(0, center - radius);
        return (first, (int)(Math.Min(available, center + radius + 1) - first));
    }

    static VideoEraseOutcome RunTemporalMedian(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoEraseRequest req,
        List<PixelBox> boxes,
        bool hasRange,
        double startSec,
        double clipDurSec,
        int frameW,
        int frameH,
        int outW,
        int outH,
        double fps,
        bool hasAudio,
        Action<double>? progress,
        CancellationToken stop) {
        var usual = encoders.Choose(stop);
        if (usual == H264Encoder.None) return VideoEraseOutcome.Fail(CutTexts.NoEncoder.Now);

        int radius = Math.Clamp(req.WindowRadius, 3, 60);
        int feather = Math.Clamp(req.FeatherPx, 0, 24);

        var (stripW, stripH, offsets, turn) = Strip(boxes);
        int frameRgbBytes = checked(stripW * stripH * 3);
        int frameRgbaBytes = checked(stripW * stripH * 4);

        int effectiveRadius = EffectiveRadius(radius, frameRgbBytes);
        if (effectiveRadius < 1)
            return VideoEraseOutcome.Fail(L.P("지울 영역이 너무 커요. 영역을 줄여 주세요.", "Reduce the area to erase."));
        int windowLen = effectiveRadius * 2 + 1;

        // Precompute smooth cosine feather alpha mask [0..255] for each pixel in the strip.
        byte[] alphaStrip = new byte[stripW * stripH];
        for (int bi = 0; bi < boxes.Count; bi++) {
            var b = boxes[bi];
            int ox = offsets[bi];
            for (int y = 0; y < b.H; y++) {
                int dy = Math.Min(y, b.H - 1 - y);
                int rowOff = y * stripW + ox;
                for (int x = 0; x < b.W; x++) {
                    int dx = Math.Min(x, b.W - 1 - x);
                    int d = Math.Min(dx, dy);
                    byte a;
                    if (feather <= 0 || d >= feather) {
                        a = 255;
                    } else {
                        double t = (d + 0.5) / feather;
                        double smooth = 0.5 * (1.0 - Math.Cos(Math.PI * Math.Clamp(t, 0, 1)));
                        a = (byte)Math.Clamp((int)Math.Round(smooth * 255.0), 0, 255);
                    }
                    alphaStrip[turn[bi] ? x * stripW + ox + b.H - 1 - y : rowOff + x] = a;
                }
            }
        }

        string trimArgs = hasRange
            ? $"-ss {startSec.ToString("0.######", Inv)} -t {clipDurSec.ToString("0.######", Inv)} "
            : "";

        string decFilter = BuildStripDecodeFilter(boxes, stripH, turn, fps);
        string decArgs = $"-v error -nostdin {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
            + $" -filter_complex {Ffmpeg.Quote(decFilter)} -map \"[out]\" -an -sn -dn -f rawvideo -pix_fmt rgb24 -";

        long estTotalFrames = Math.Max(1, (long)Math.Round(clipDurSec * fps));
        bool usualTried = false;
        string lastErr = "";

        foreach (var encoder in H264Chooser.ToTry(usual)) {
            stop.ThrowIfCancellationRequested();
            if (encoder == usual) usualTried = true;
            string encArgs = H264.Arguments(encoder, EncodeQuality, outW, outH, fps);
            string overlayGraph = BuildStripOverlayFilter(boxes, offsets, turn, outW, outH, fps);

            string[] audioModes = hasAudio ? ["-c:a copy", "-c:a aac -b:a 192k"] : ["-an"];
            foreach (string audioArg in audioModes) {
                stop.ThrowIfCancellationRequested();
                string fullEncArgs = $"-v error -nostdin -y {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
                    + $" -f rawvideo -pix_fmt rgba -s {stripW}x{stripH} -r {fps.ToString("0.########", Inv)} -i pipe:0"
                    + $" -filter_complex {Ffmpeg.Quote(overlayGraph)} -map \"[vout]\"{(hasAudio ? " -map 0:a?" : "")} -sn -dn"
                    + $" {encArgs} {audioArg} -map_metadata 0 -movflags use_metadata_tags+faststart -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

                var (ok, err) = RunStreamingPipeline(
                    ffmpeg, decArgs, fullEncArgs, stop,
                    (decStream, encStream, ct) => {
                        var ring = new byte[windowLen][];
                        for (int i = 0; i < windowLen; i++) ring[i] = new byte[frameRgbBytes];
                        byte[] outFrame = new byte[frameRgbaBytes];

                        // Read into a spare buffer so a partial final frame cannot corrupt the ring.
                        byte[] spare = new byte[frameRgbBytes];
                        long framesWritten = 0;
                        long totalRead = 0;
                        (long First, int Count) previous = (-1, 0);
                        var ordered = new byte[windowLen][];

                        void EmitMedian() {
                            var samples = Samples(framesWritten, effectiveRadius, totalRead);
                            int validCount = samples.Count;
                            for (int i = 0; i < validCount; i++) ordered[i] = ring[(samples.First + i) % windowLen];
                            bool sliding = validCount == windowLen && previous.Count == windowLen && samples.First == previous.First + 1;
                            if (samples != previous) Parallel.For(0, stripH, y => {
                                Span<byte> rVals = stackalloc byte[validCount];
                                Span<byte> gVals = stackalloc byte[validCount];
                                Span<byte> bVals = stackalloc byte[validCount];
                                int rowPix = y * stripW;
                                int rgbRow = rowPix * 3;
                                int rgbaRow = rowPix * 4;

                                for (int x = 0; x < stripW; x++) {
                                    byte alpha = alphaStrip[rowPix + x];
                                    int dp = rgbaRow + x * 4;
                                    if (alpha == 0) {
                                        outFrame[dp] = 0;
                                        outFrame[dp + 1] = 0;
                                        outFrame[dp + 2] = 0;
                                        outFrame[dp + 3] = 0;
                                        continue;
                                    }
                                    int sp = rgbRow + x * 3;
                                    if (sliding) {
                                        byte[] incoming = ordered[validCount - 1];
                                        if (spare[sp] == incoming[sp] && spare[sp + 1] == incoming[sp + 1] &&
                                            spare[sp + 2] == incoming[sp + 2]) continue;
                                    }
                                    for (int k = 0; k < validCount; k++) {
                                        byte[] f = ordered[k];
                                        rVals[k] = f[sp];
                                        gVals[k] = f[sp + 1];
                                        bVals[k] = f[sp + 2];
                                    }
                                    rVals.Sort();
                                    gVals.Sort();
                                    bVals.Sort();
                                    int mid = validCount >> 1;
                                    outFrame[dp] = rVals[mid];
                                    outFrame[dp + 1] = gVals[mid];
                                    outFrame[dp + 2] = bVals[mid];
                                    outFrame[dp + 3] = alpha;
                                }
                            });

                            previous = samples;
                            encStream.Write(outFrame, 0, frameRgbaBytes);
                            framesWritten++;
                            if (framesWritten % 4 == 0)
                                progress?.Invoke(Math.Clamp(framesWritten / (double)estTotalFrames, 0, 0.98));
                        }

                        bool eof = false;
                        while (true) {
                            ct.ThrowIfCancellationRequested();
                            while (!eof && totalRead <= framesWritten + effectiveRadius) {
                                ct.ThrowIfCancellationRequested();
                                if (!ReadExact(decStream, spare, frameRgbBytes)) { eof = true; break; }
                                int slot = (int)(totalRead % windowLen);
                                (spare, ring[slot]) = (ring[slot], spare);
                                totalRead++;
                            }
                            if (framesWritten >= totalRead) break;
                            EmitMedian();
                        }
                    });

                if (ok && ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                    if (encoder != usual && usualTried) encoders.Doubt(usual, stop);
                    double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
                    progress?.Invoke(1.0);
                    return VideoEraseOutcome.Success(durMs);
                }
                lastErr = err;
                ClearFile(req.OutputTempPath);
            }
        }
        return VideoEraseOutcome.Fail(string.IsNullOrWhiteSpace(lastErr) ? EditTexts.Failed.Now : lastErr);
    }

    // ───────── Method 3: Offline Local LaMa ONNX (Frame-by-frame) ─────────

    static VideoEraseOutcome RunLocalLama(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoEraseRequest req,
        List<PixelBox> boxes,
        bool hasRange,
        double startSec,
        double clipDurSec,
        int frameW,
        int frameH,
        int outW,
        int outH,
        double fps,
        bool hasAudio,
        Action<double>? progress,
        CancellationToken stop) {
        if (req.Paths == null || !LocalAiModels.GetStatus(req.Paths, LocalModelKind.LaMa).Installed)
            return VideoEraseOutcome.Fail(PhotoAiTexts.ModelNeedDownloadHere.Now);

        var usual = encoders.Choose(stop);
        if (usual == H264Encoder.None) return VideoEraseOutcome.Fail(CutTexts.NoEncoder.Now);

        // Compute context crop around union of boxes so LaMa has enough surrounding background.
        int minX = frameW, minY = frameH, maxX = 0, maxY = 0;
        foreach (var b in boxes) {
            if (b.X < minX) minX = b.X;
            if (b.Y < minY) minY = b.Y;
            if (b.X + b.W > maxX) maxX = b.X + b.W;
            if (b.Y + b.H > maxY) maxY = b.Y + b.H;
        }
        int boxW = Math.Max(2, maxX - minX);
        int boxH = Math.Max(2, maxY - minY);
        int side = Math.Max(512, (int)Math.Ceiling(Math.Max(boxW, boxH) * 2.2));
        side = Math.Min(side, Math.Max(frameW, frameH));
        int cropW = Math.Min(frameW, side);
        int cropH = Math.Min(frameH, side);
        int cx = (minX + maxX) / 2;
        int cy = (minY + maxY) / 2;
        int cropX = Math.Clamp(cx - cropW / 2, 0, Math.Max(0, frameW - cropW));
        int cropY = Math.Clamp(cy - cropH / 2, 0, Math.Max(0, frameH - cropH));

        // Build 512×512 dilated binary mask for LaMa and feathered alpha mask in crop space.
        const int S = 512;
        float[] mask512 = new float[S * S];
        byte[] alphaCrop = new byte[cropW * cropH];
        int feather = Math.Clamp(req.FeatherPx, 2, 16);

        foreach (var b in boxes) {
            int lx0 = Math.Clamp(b.X - cropX, 0, cropW - 1);
            int ly0 = Math.Clamp(b.Y - cropY, 0, cropH - 1);
            int lx1 = Math.Clamp(b.X + b.W - cropX, 0, cropW);
            int ly1 = Math.Clamp(b.Y + b.H - cropY, 0, cropH);

            // Dilate slightly in 512 space (+3 px) for clean text edge removal
            int mx0 = Math.Clamp((int)Math.Floor(lx0 * (double)S / cropW) - 3, 0, S - 1);
            int my0 = Math.Clamp((int)Math.Floor(ly0 * (double)S / cropH) - 3, 0, S - 1);
            int mx1 = Math.Clamp((int)Math.Ceiling(lx1 * (double)S / cropW) + 3, 0, S);
            int my1 = Math.Clamp((int)Math.Ceiling(ly1 * (double)S / cropH) + 3, 0, S);
            for (int y = my0; y < my1; y++) {
                int row = y * S;
                for (int x = mx0; x < mx1; x++) mask512[row + x] = 1f;
            }

            // Feathered alpha in crop space
            int bw = Math.Max(1, lx1 - lx0);
            int bh = Math.Max(1, ly1 - ly0);
            for (int y = ly0; y < ly1; y++) {
                int dy = Math.Min(y - ly0, ly1 - 1 - y);
                int row = y * cropW;
                for (int x = lx0; x < lx1; x++) {
                    int dx = Math.Min(x - lx0, lx1 - 1 - x);
                    int d = Math.Min(dx, dy);
                    byte a = d >= feather ? (byte)255
                        : (byte)Math.Clamp((int)Math.Round(0.5 * (1.0 - Math.Cos(Math.PI * (d + 0.5) / feather)) * 255.0), 0, 255);
                    if (a > alphaCrop[row + x]) alphaCrop[row + x] = a;
                }
            }
        }

        string trimArgs = hasRange
            ? $"-ss {startSec.ToString("0.######", Inv)} -t {clipDurSec.ToString("0.######", Inv)} "
            : "";

        string decArgs = $"-v error -nostdin {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
            + $" -vf {Ffmpeg.Quote($"crop={cropW}:{cropH}:{cropX}:{cropY}")} -an -sn -dn -f rawvideo -pix_fmt rgb24 -";

        int rgbBytes = cropW * cropH * 3;
        int rgbaBytes = cropW * cropH * 4;
        long estTotalFrames = Math.Max(1, (long)Math.Round(clipDurSec * fps));

        using var inpainter = new LocalAiModels.LamaInpainter(req.Paths);
        bool usualTried = false;
        string lastErr = "";

        foreach (var encoder in H264Chooser.ToTry(usual)) {
            stop.ThrowIfCancellationRequested();
            if (encoder == usual) usualTried = true;
            string encArgs = H264.Arguments(encoder, EncodeQuality, outW, outH, fps);
            string h264Tail = FilterText.Chain(FilterText.ForH264(outW, outH));
            string overlayGraph = $"[0:v][1:v]overlay={cropX}:{cropY}:shortest=1,{h264Tail}[vout]";

            string[] audioModes = hasAudio ? ["-c:a copy", "-c:a aac -b:a 192k"] : ["-an"];
            foreach (string audioArg in audioModes) {
                stop.ThrowIfCancellationRequested();
                string fullEncArgs = $"-v error -nostdin -y {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
                    + $" -f rawvideo -pix_fmt rgba -s {cropW}x{cropH} -r {fps.ToString("0.####", Inv)} -i pipe:0"
                    + $" -filter_complex {Ffmpeg.Quote(overlayGraph)} -map \"[vout]\"{(hasAudio ? " -map 0:a?" : "")} -sn -dn"
                    + $" {encArgs} {audioArg} -map_metadata 0 -movflags use_metadata_tags+faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

                var (ok, err) = RunStreamingPipeline(
                    ffmpeg, decArgs, fullEncArgs, stop,
                    (decStream, encStream, ct) => {
                        byte[] srcBuf = new byte[rgbBytes];
                        byte[] dstRgb = new byte[rgbBytes];
                        byte[] outRgba = new byte[rgbaBytes];
                        long frameIdx = 0;

                        while (ReadExact(decStream, srcBuf, rgbBytes)) {
                            ct.ThrowIfCancellationRequested();
                            inpainter.InpaintCropRgb24(srcBuf, cropW, cropH, mask512, dstRgb);

                            int pixCount = cropW * cropH;
                            for (int i = 0; i < pixCount; i++) {
                                byte a = alphaCrop[i];
                                int dp = i * 4;
                                if (a == 0) {
                                    outRgba[dp] = 0;
                                    outRgba[dp + 1] = 0;
                                    outRgba[dp + 2] = 0;
                                    outRgba[dp + 3] = 0;
                                } else {
                                    int sp = i * 3;
                                    outRgba[dp] = dstRgb[sp];
                                    outRgba[dp + 1] = dstRgb[sp + 1];
                                    outRgba[dp + 2] = dstRgb[sp + 2];
                                    outRgba[dp + 3] = a;
                                }
                            }
                            encStream.Write(outRgba, 0, rgbaBytes);
                            frameIdx++;
                            progress?.Invoke(Math.Clamp(frameIdx / (double)estTotalFrames, 0, 0.98));
                        }
                    });

                if (ok && ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                    if (encoder != usual && usualTried) encoders.Doubt(usual, stop);
                    double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
                    progress?.Invoke(1.0);
                    return VideoEraseOutcome.Success(durMs);
                }
                lastErr = err;
                ClearFile(req.OutputTempPath);
            }
        }
        return VideoEraseOutcome.Fail(string.IsNullOrWhiteSpace(lastErr) ? EditTexts.Failed.Now : lastErr);
    }

    // ───────── Method 4: External Video Inpainting API (fal.ai / Replicate) ─────────

    static async Task<VideoEraseOutcome> RunExternalApiAsync(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoEraseRequest req,
        List<PixelBox> boxes,
        bool hasRange,
        double startSec,
        double clipDurSec,
        int frameW,
        int frameH,
        int outW,
        int outH,
        double fps,
        bool hasAudio,
        Action<double>? progress,
        CancellationToken stop) {
        if (req.ApiConfig is not { CanVideoErase: true } cfg)
            return VideoEraseOutcome.Fail(L.P(
                "동영상 외부 AI 지우기는 fal.ai 또는 Replicate API 키가 필요해요.",
                "External video AI erasing requires a fal.ai or Replicate API key."));

        string workDir = Path.Combine(req.Paths?.WorkDir ?? Path.GetTempPath(), "video-ai-api-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        string clipPath = Path.Combine(workDir, "clip.mp4");
        string apiOutPath = Path.Combine(workDir, "api_out.mp4");

        try {
            progress?.Invoke(0.05);
            // 1. Prepare clean MP4 clip for upload
            var usual = encoders.Choose(stop);
            if (usual == H264Encoder.None) return VideoEraseOutcome.Fail(CutTexts.NoEncoder.Now);
            string trimArgs = hasRange
                ? $"-ss {startSec.ToString("0.######", Inv)} -t {clipDurSec.ToString("0.######", Inv)} "
                : "";
            string vf = FilterText.Chain(FilterText.ForH264(outW, outH));
            string encArgs = H264.Arguments(usual, 80, outW, outH, fps);
            string clipArgs = $"-v error -nostdin -y {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)} -map 0:V:0{(hasAudio ? " -map 0:a?" : "")} -sn -dn -vf {Ffmpeg.Quote(vf)} {encArgs}{(hasAudio ? " -c:a aac -b:a 160k" : " -an")} -movflags +faststart -f mp4 {Ffmpeg.Quote(clipPath)}";
            var (clipExit, _, clipErr) = Ffmpeg.Run(ffmpeg, clipArgs, TimeoutMs, stop, quiet: true);
            if (clipExit != 0 || !File.Exists(clipPath))
                return VideoEraseOutcome.Fail(LastErrorLine(clipErr));

            progress?.Invoke(0.12);
            byte[] clipBytes = await File.ReadAllBytesAsync(clipPath, stop).ConfigureAwait(false);
            byte[] maskPng = RenderMaskPng(outW, outH, boxes);

            // 2. Call fal.ai or Replicate video inpainting API
            var apiRes = await ImageEditApiClient.EraseVideoAsync(cfg, clipBytes, maskPng, progress, stop).ConfigureAwait(false);
            if (!apiRes.Ok || apiRes.ImageBytes.Length == 0)
                return VideoEraseOutcome.Fail(string.IsNullOrWhiteSpace(apiRes.Error) ? EditTexts.Failed.Now : apiRes.Error);

            await File.WriteAllBytesAsync(apiOutPath, apiRes.ImageBytes, stop).ConfigureAwait(false);

            // 3. Remux API video with original clip's audio track (if API dropped audio) into OutputTempPath
            progress?.Invoke(0.95);
            string remuxArgs = hasAudio
                ? $"-v error -nostdin -y -i {Ffmpeg.Quote(apiOutPath)} -i {Ffmpeg.Quote(clipPath)} -map 0:v:0 -map 1:a? -c:v copy -c:a copy -shortest -movflags +faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}"
                : $"-v error -nostdin -y -i {Ffmpeg.Quote(apiOutPath)} -map 0:v:0 -c:v copy -an -movflags +faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

            var (remuxExit, _, _) = Ffmpeg.Run(ffmpeg, remuxArgs, 120000, stop, quiet: true);
            if (remuxExit != 0 || !ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                // Fall back to direct write if remux fails
                using var dst = new FileStream(req.OutputTempPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                dst.SetLength(0);
                await dst.WriteAsync(apiRes.ImageBytes, stop).ConfigureAwait(false);
                await dst.FlushAsync(stop).ConfigureAwait(false);
            }

            if (!ProbeUsable(ffprobe, req.OutputTempPath, stop))
                return VideoEraseOutcome.Fail(EditTexts.Failed.Now);

            double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
            progress?.Invoke(1.0);
            return VideoEraseOutcome.Success(durMs);
        } finally {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    // ───────── Helpers ─────────

    static byte[] RenderMaskPng(int width, int height, List<PixelBox> boxes) {
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bmp)) {
            canvas.Clear(SKColors.Black);
            using var paint = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = false };
            foreach (var b in boxes) {
                canvas.DrawRect(b.X, b.Y, b.W, b.H, paint);
            }
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // Try both orientations for mixed wide and tall boxes, retaining the unrotated layout on ties.
    internal static (int Width, int Height, int[] Offsets, bool[] Turn) Strip(List<PixelBox> boxes) {
        int height = boxes.Max(b => b.H);
        long best = (long)height * boxes.Sum(b => b.W);
        int minimum = boxes.Max(b => Math.Min(b.W, b.H));
        foreach (int candidate in boxes.Select(b => b.H).Append(minimum).Distinct()) {
            if (candidate < minimum) continue;
            long pixels = (long)candidate * boxes.Sum(b => b.H > candidate ? b.H : b.W);
            if (pixels < best) { height = candidate; best = pixels; }
        }
        int width = 0;
        int[] offsets = new int[boxes.Count];
        bool[] turn = new bool[boxes.Count];
        for (int i = 0; i < boxes.Count; i++) {
            var b = boxes[i];
            offsets[i] = width;
            turn[i] = b.H > height;
            width = checked(width + (turn[i] ? b.H : b.W));
        }
        return (width, height, offsets, turn);
    }

    static string BuildStripDecodeFilter(List<PixelBox> boxes, int stripH, bool[] turn, double fps) {
        string input = $"[0:v]fps={fps.ToString("0.########", Inv)}:start_time=0,";

        if (boxes.Count == 1) {
            var b = boxes[0];
            return $"{input}crop={b.W}:{b.H}:{b.X}:{b.Y}:exact=1[out]";
        }
        var sb = new StringBuilder();
        sb.Append($"{input}split={boxes.Count}");
        for (int i = 0; i < boxes.Count; i++) sb.Append($"[s{i}]");
        sb.Append(';');
        for (int i = 0; i < boxes.Count; i++) {
            var b = boxes[i];
            sb.Append($"[s{i}]crop={b.W}:{b.H}:{b.X}:{b.Y}:exact=1,format=rgb24");
            if (turn[i]) sb.Append(",transpose=clock");
            if ((turn[i] ? b.W : b.H) < stripH) sb.Append($",pad=iw:{stripH}:0:0:black");
            sb.Append($"[c{i}];");
        }
        for (int i = 0; i < boxes.Count; i++) sb.Append($"[c{i}]");
        sb.Append($"hstack=inputs={boxes.Count}[out]");
        return sb.ToString();
    }

    static string BuildStripOverlayFilter(List<PixelBox> boxes, int[] offsets, bool[] turn, int outW, int outH, double fps) {
        string source = $"[0:v]fps={fps.ToString("0.########", Inv)}:start_time=0[base];";
        string h264Tail = FilterText.Chain(FilterText.ForH264(outW, outH));
        if (boxes.Count == 1) {
            var b = boxes[0];
            return $"{source}[base][1:v]overlay={b.X}:{b.Y}:format=rgb:shortest=1,{h264Tail}[vout]";
        }
        var sb = new StringBuilder();
        sb.Append($"{source}[1:v]split={boxes.Count}");
        for (int i = 0; i < boxes.Count; i++) sb.Append($"[p{i}]");
        sb.Append(';');
        for (int i = 0; i < boxes.Count; i++) {
            var b = boxes[i];
            if (turn[i]) sb.Append($"[p{i}]crop={b.H}:{b.W}:{offsets[i]}:0,transpose=cclock[b{i}];");
            else sb.Append($"[p{i}]crop={b.W}:{b.H}:{offsets[i]}:0[b{i}];");
        }
        string prev = "[base]";
        for (int i = 0; i < boxes.Count; i++) {
            var b = boxes[i];
            bool last = i == boxes.Count - 1;
            string next = last ? "[ov]" : $"[v{i}]";
            sb.Append($"{prev}[b{i}]overlay={b.X}:{b.Y}:format=rgb{(last ? ":shortest=1" : "")}{next};");
            prev = next;
        }
        sb.Append($"[ov]{h264Tail}[vout]");
        return sb.ToString();
    }

    static (bool Ok, string Error) RunStreamingPipeline(
        string ffmpeg,
        string decArgs,
        string encArgs,
        CancellationToken stop,
        Action<Stream, Stream, CancellationToken> processFrames) {
        var decInfo = new ProcessStartInfo(ffmpeg, decArgs) {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        var encInfo = new ProcessStartInfo(ffmpeg, encArgs) {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = false,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        using var dec = Process.Start(decInfo) ?? throw new InvalidOperationException("Failed to start FFmpeg decoder.");
        using var enc = Process.Start(encInfo) ?? throw new InvalidOperationException("Failed to start FFmpeg encoder.");

        if (Ffmpeg.Making is { } scope) {
            try { scope.Adopt(dec); } catch { }
            try { scope.Adopt(enc); } catch { }
        }
        try { dec.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        try { enc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

        var decErr = new StringBuilder();
        var encErr = new StringBuilder();
        dec.ErrorDataReceived += (_, e) => { if (e.Data != null && decErr.Length < 4000) decErr.AppendLine(e.Data); };
        enc.ErrorDataReceived += (_, e) => { if (e.Data != null && encErr.Length < 4000) encErr.AppendLine(e.Data); };
        dec.BeginErrorReadLine();
        enc.BeginErrorReadLine();

        using var reg = stop.Register(() => {
            try { if (!dec.HasExited) dec.Kill(true); } catch { }
            try { if (!enc.HasExited) enc.Kill(true); } catch { }
        });

        try {
            using (var encIn = enc.StandardInput.BaseStream) {
                processFrames(dec.StandardOutput.BaseStream, encIn, stop);
                encIn.Flush();
            }
        } catch (OperationCanceledException) {
            try { if (!dec.HasExited) dec.Kill(true); } catch { }
            try { if (!enc.HasExited) enc.Kill(true); } catch { }
            throw;
        } catch (IOException) when (stop.IsCancellationRequested) {
            throw new OperationCanceledException(stop);
        } catch (Exception ex) {
            try { if (!dec.HasExited) dec.Kill(true); } catch { }
            try { if (!enc.HasExited) enc.Kill(true); } catch { }
            return (false, ex.Message);
        }

        if (!dec.WaitForExit(30000)) { try { dec.Kill(true); } catch { } }
        if (!enc.WaitForExit(120000)) { try { enc.Kill(true); } catch { } }
        stop.ThrowIfCancellationRequested();

        if (enc.ExitCode != 0) {
            string msg = LastErrorLine(encErr.ToString());
            if (string.IsNullOrWhiteSpace(msg)) msg = LastErrorLine(decErr.ToString());
            return (false, msg);
        }
        return (true, "");
    }

    static bool ReadExact(Stream stream, byte[] buffer, int count) {
        int offset = 0;
        while (offset < count) {
            int n = stream.Read(buffer, offset, count - offset);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    static bool ProbeHasAudio(string ffprobe, string source, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, EditRules.SoundArguments(source), 20000, stop, quiet: true);
            return exit == 0 && Encoding.UTF8.GetString(output).Trim().Length > 0;
        } catch {
            return false;
        }
    }

    static bool ProbeUsable(string ffprobe, string file, CancellationToken stop) {
        try {
            if (!File.Exists(file) || new FileInfo(file).Length < 512) return false;
            return Ffmpeg.Probe(ffprobe, file, stop) is { DurationMs: > 0 };
        } catch {
            return false;
        }
    }

    static void ClearFile(string path) {
        try {
            if (!File.Exists(path)) return;
            using var fs = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.None);
        } catch { }
    }

    static string LastErrorLine(string text) {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length > 0 ? lines[^1] : "";
    }
}
