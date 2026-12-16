using System.Buffers.Binary;
using System.Globalization;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>One evaluated candidate frame around a video timestamp.</summary>
public sealed record SharpFrameCandidate(
    double TimeMs,
    double SharpnessScore,
    double RawLaplacianVariance,
    double MeanLuminance,
    double ExposureWeight);

/// <summary>Result of searching around a video timestamp for the sharpest frame.</summary>
public sealed class SharpestFrameResult : IDisposable {
    public required double CenterMs { get; init; }
    public required double BestTimeMs { get; init; }
    public required double BestScore { get; init; }
    public required double CenterScore { get; init; }
    public required double ImprovementPercent { get; init; }
    public required IReadOnlyList<SharpFrameCandidate> Candidates { get; init; }
    public SKBitmap? CenterFrame { get; init; }
    public SKBitmap? BestFrame { get; init; }

    public void Dispose() {
        CenterFrame?.Dispose();
        if (!ReferenceEquals(BestFrame, CenterFrame)) BestFrame?.Dispose();
    }
}

/// <summary>Result of multi-frame alignment and ghost-resistant temporal stacking.</summary>
public sealed class StackedFrameResult : IDisposable {
    public required double CenterMs { get; init; }
    public required int FramesUsed { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required double AverageShiftPx { get; init; }
    public required double GhostMaskedPercent { get; init; }
    public required SKBitmap ReferenceFrame { get; init; }
    public required SKBitmap StackedFrame { get; init; }

    public void Dispose() {
        ReferenceFrame.Dispose();
        StackedFrame.Dispose();
    }
}

/// <summary>
/// 100% offline video frame sharpness analysis and multi-frame noise-reduction stacking engine.
/// Uses only the bundled LGPL FFmpeg executable for upright frame extraction and SkiaSharp / C#
/// pixel math for Laplacian variance scoring, two-level pyramid block alignment, and cosine-weighted
/// ghost-resistant temporal fusion.
/// </summary>
public static class SharpFrameEngine {
    const int ScoreMaxSide = 640;

    internal readonly record struct RawBgrFrame(int Width, int Height, byte[] Pixels);

    /// <summary>
    /// Searches around <paramref name="centerSec"/> within ±searchRadiusSec for the sharpest frame
    /// using 3×3 discrete Laplacian variance weighted by exposure suitability.
    /// </summary>
    public static Task<SharpestFrameResult?> FindSharpestAsync(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        double centerSec,
        double? searchRadiusSec = null,
        int? maxSamples = null,
        bool includeFrames = false,
        Action<double>? progress = null,
        CancellationToken stop = default) =>
        Task.Run(() => FindSharpestCore(ffmpeg, ffprobe, videoPath, centerSec, searchRadiusSec, maxSamples, includeFrames, progress, stop), stop);

    static SharpestFrameResult? FindSharpestCore(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        double centerSec,
        double? searchRadiusSec,
        int? maxSamples,
        bool includeFrames,
        Action<double>? progress,
        CancellationToken stop) {
        IoGuard.AssertOffUi();
        stop.ThrowIfCancellationRequested();

        var mp = MathParams.Current;
        double radius = Math.Clamp(searchRadiusSec ?? mp.SharpSearchRadius, 0.1, 3.0);
        int samples = Math.Clamp(maxSamples ?? mp.SharpMaxSamples, 5, 45);

        var facts = MediaFactsReader.Read(videoPath, ffmpeg, ffprobe);
        double durationSec = facts != null && facts.DurationMs > 0 ? facts.DurationMs / 1000.0 : 0;
        double nativeFps = !string.IsNullOrEmpty(ffprobe) ? Ffmpeg.PicturesASecond(ffprobe, videoPath, stop) : 0;
        if (nativeFps <= 0) nativeFps = 30.0;

        double clampedCenter = durationSec > 0 ? Math.Clamp(centerSec, 0, Math.Max(0, durationSec - 0.01)) : Math.Max(0, centerSec);
        double startSec = Math.Max(0, clampedCenter - radius);
        double endSec = durationSec > 0 ? Math.Min(durationSec, clampedCenter + radius) : clampedCenter + radius;
        double spanSec = Math.Max(0.05, endSec - startSec);

        // Compute sampling rate so we collect up to 'samples' evenly spaced frames across [startSec, endSec].
        double targetFps = Math.Min(nativeFps, Math.Max(1.0, samples / spanSec));
        progress?.Invoke(0.08);

        var candidates = new List<SharpFrameCandidate>(samples);
        string ssStr = startSec.ToString("0.######", CultureInfo.InvariantCulture);
        string spanStr = spanSec.ToString("0.######", CultureInfo.InvariantCulture);
        string fpsStr = targetFps.ToString("0.####", CultureInfo.InvariantCulture);
        string sideStr = ScoreMaxSide.ToString(CultureInfo.InvariantCulture);
        string vf = $"fps={fpsStr},scale=w='min({sideStr},iw)':h='min({sideStr},ih)':force_original_aspect_ratio=decrease";
        string args = $"-v error -nostdin -ss {ssStr} -i {Ffmpeg.Quote(videoPath)} -t {spanStr} -vf \"{vf}\" -an -sn -dn -frames:v {samples} -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1";

        int index = 0;
        Ffmpeg.Read(ffmpeg, args, stop, stream => {
            while (!stop.IsCancellationRequested && TryReadBmpFrame(stream, out var frame)) {
                var (meanY, varLap) = MeasureLaplacianAndLuminance(frame);
                double expWeight = ExposureWeight(meanY);
                double score = varLap * expWeight;
                double timeMs = Math.Clamp((startSec + (index + 0.5) / targetFps) * 1000.0, 0, durationSec > 0 ? durationSec * 1000.0 : double.MaxValue);
                candidates.Add(new SharpFrameCandidate(timeMs, score, varLap, meanY, expWeight));
                index++;
                double frac = 0.08 + 0.67 * Math.Min(1.0, index / (double)samples);
                progress?.Invoke(frac);
            }
        }, quiet: true);

        stop.ThrowIfCancellationRequested();
        if (candidates.Count == 0) return null;

        double centerMs = clampedCenter * 1000.0;
        SharpFrameCandidate centerCand = candidates[0];
        double minDist = Math.Abs(centerCand.TimeMs - centerMs);
        SharpFrameCandidate bestCand = candidates[0];

        foreach (var c in candidates) {
            double dist = Math.Abs(c.TimeMs - centerMs);
            if (dist < minDist) {
                minDist = dist;
                centerCand = c;
            }
            if (c.SharpnessScore > bestCand.SharpnessScore) {
                bestCand = c;
            }
        }

        double improvement = centerCand.SharpnessScore > 1e-6
            ? (bestCand.SharpnessScore - centerCand.SharpnessScore) / centerCand.SharpnessScore * 100.0
            : 0.0;

        SKBitmap? centerBmp = null;
        SKBitmap? bestBmp = null;
        if (includeFrames) {
            progress?.Invoke(0.80);
            centerBmp = Ffmpeg.SceneAt(ffmpeg, videoPath, centerMs, stop);
            progress?.Invoke(0.90);
            if (Math.Abs(bestCand.TimeMs - centerMs) < 15.0 && centerBmp != null) {
                bestBmp = centerBmp.Copy();
            } else {
                bestBmp = Ffmpeg.SceneAt(ffmpeg, videoPath, bestCand.TimeMs, stop);
            }
        }

        progress?.Invoke(1.0);
        return new SharpestFrameResult {
            CenterMs = centerMs,
            BestTimeMs = bestCand.TimeMs,
            BestScore = bestCand.SharpnessScore,
            CenterScore = centerCand.SharpnessScore,
            ImprovementPercent = improvement,
            Candidates = candidates,
            CenterFrame = centerBmp,
            BestFrame = bestBmp,
        };
    }

    /// <summary>
    /// Extracts <paramref name="frameCount"/> consecutive frames around <paramref name="centerSec"/>,
    /// aligns minor camera shake via a two-level grayscale SAD pyramid, and performs cosine-weighted
    /// ghost-resistant temporal fusion to reduce noise without introducing motion ghosting.
    /// </summary>
    public static Task<StackedFrameResult?> StackFramesAsync(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        double centerSec,
        int? frameCount = null,
        int? ghostThreshold = null,
        int? alignRadius = null,
        Action<double>? progress = null,
        CancellationToken stop = default) =>
        Task.Run(() => StackFramesCore(ffmpeg, ffprobe, videoPath, centerSec, frameCount, ghostThreshold, alignRadius, progress, stop), stop);

    static StackedFrameResult? StackFramesCore(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        double centerSec,
        int? frameCount,
        int? ghostThreshold,
        int? alignRadius,
        Action<double>? progress,
        CancellationToken stop) {
        IoGuard.AssertOffUi();
        stop.ThrowIfCancellationRequested();

        var mp = MathParams.Current;
        int count = Math.Clamp(frameCount ?? mp.SharpStackCount, 3, 25);
        int tau = Math.Clamp(ghostThreshold ?? mp.SharpGhostThreshold, 5, 80);
        int maxRadius = Math.Clamp(alignRadius ?? mp.SharpAlignRadius, 0, 24);

        var facts = MediaFactsReader.Read(videoPath, ffmpeg, ffprobe);
        double durationSec = facts != null && facts.DurationMs > 0 ? facts.DurationMs / 1000.0 : 0;
        double fps = !string.IsNullOrEmpty(ffprobe) ? Ffmpeg.PicturesASecond(ffprobe, videoPath, stop) : 0;
        if (fps <= 0) fps = 30.0;

        double clampedCenter = durationSec > 0 ? Math.Clamp(centerSec, 0, Math.Max(0, durationSec - 0.01)) : Math.Max(0, centerSec);
        double halfWindow = (count / 2.0) / fps;
        double startSec = Math.Max(0, clampedCenter - halfWindow);
        if (durationSec > 0 && startSec + (count / fps) > durationSec) {
            startSec = Math.Max(0, durationSec - (count + 1) / fps);
        }

        progress?.Invoke(0.05);

        var frames = new List<RawBgrFrame>(count);
        string ssStr = startSec.ToString("0.######", CultureInfo.InvariantCulture);
        string args = $"-v error -nostdin -ss {ssStr} -i {Ffmpeg.Quote(videoPath)} -an -sn -dn -frames:v {count} -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1";

        Ffmpeg.Read(ffmpeg, args, stop, stream => {
            while (!stop.IsCancellationRequested && frames.Count < count && TryReadBmpFrame(stream, out var frame)) {
                if (frames.Count == 0 || (frame.Width == frames[0].Width && frame.Height == frames[0].Height)) {
                    frames.Add(frame);
                    progress?.Invoke(0.05 + 0.35 * (frames.Count / (double)count));
                }
            }
        }, quiet: true);

        stop.ThrowIfCancellationRequested();
        if (frames.Count == 0) return null;

        int w = frames[0].Width;
        int h = frames[0].Height;
        int refIdx = frames.Count / 2;
        var refFrame = frames[refIdx];

        // If only 1 frame could be extracted (e.g. near end of a very short clip), return it directly.
        if (frames.Count == 1) {
            var singleBmp = BgrToSkBitmap(refFrame.Pixels, w, h);
            progress?.Invoke(1.0);
            return new StackedFrameResult {
                CenterMs = clampedCenter * 1000.0,
                FramesUsed = 1,
                Width = w,
                Height = h,
                AverageShiftPx = 0,
                GhostMaskedPercent = 0,
                ReferenceFrame = singleBmp,
                StackedFrame = singleBmp.Copy(),
            };
        }

        // Step 1: Two-level pyramid grayscale block alignment (SAD) relative to the middle reference frame.
        var shifts = new (int Dx, int Dy)[frames.Count];
        double totalShiftMag = 0;

        if (maxRadius > 0) {
            int coarseStep = Math.Max(2, Math.Max(w, h) / 320);
            var refCoarse = DownsampleLuma(refFrame, coarseStep, out int cw, out int ch);

            var fine = ReferenceSamples(refFrame, maxRadius);
            for (int k = 0; k < frames.Count; k++) {
                stop.ThrowIfCancellationRequested();
                if (k == refIdx) continue;
                var (dx, dy) = AlignToReference(refFrame, refCoarse, cw, ch, frames[k], coarseStep, maxRadius, fine);
                shifts[k] = (dx, dy);
                totalShiftMag += Math.Sqrt(dx * dx + dy * dy);
                progress?.Invoke(0.40 + 0.25 * ((k + 1) / (double)frames.Count));
            }
        }
        double avgShift = totalShiftMag / Math.Max(1, frames.Count - 1);

        // Step 2: Ghost-resistant adaptive cosine-weighted temporal fusion across all aligned frames.
        byte[] outBgr = new byte[w * h * 3];
        long totalSamplesCompared = 0;
        long totalGhostRejected = 0;
        int frameCountLocal = frames.Count;
        byte[] refPixels = refFrame.Pixels;
        int rowBytes = w * 3;
        int tau3 = tau * 3; // Compare sum of |ΔR|+|ΔG|+|ΔB| against 3*tau to avoid division per pixel.

        // Precompute fine-grained weight table for sumDiff in [0 .. tau3 - 1].
        double[] weightSumLut = new double[tau3];
        for (int s = 0; s < tau3; s++) {
            double t = s / (double)tau3;
            weightSumLut[s] = 0.5 * (1.0 + Math.Cos(Math.PI * t));
        }

        int rowsDone = 0;
        Parallel.For(0, h, new ParallelOptions { CancellationToken = stop }, () => (Compared: 0L, Rejected: 0L), (y, _, local) => {
            int rowOff = y * rowBytes;
            for (int x = 0; x < w; x++) {
                int p = rowOff + x * 3;
                int b0 = refPixels[p];
                int g0 = refPixels[p + 1];
                int r0 = refPixels[p + 2];

                double sumB = b0;
                double sumG = g0;
                double sumR = r0;
                double sumW = 1.0;

                for (int k = 0; k < frameCountLocal; k++) {
                    if (k == refIdx) continue;
                    int sx = x + shifts[k].Dx;
                    int sy = y + shifts[k].Dy;
                    if ((uint)sx >= (uint)w || (uint)sy >= (uint)h) continue;

                    local.Compared++;
                    byte[] fk = frames[k].Pixels;
                    int sp = sy * rowBytes + sx * 3;
                    int bk = fk[sp];
                    int gk = fk[sp + 1];
                    int rk = fk[sp + 2];

                    int diffSum = Math.Abs(bk - b0) + Math.Abs(gk - g0) + Math.Abs(rk - r0);
                    if (diffSum < tau3) {
                        double weight = weightSumLut[diffSum];
                        sumB += weight * bk;
                        sumG += weight * gk;
                        sumR += weight * rk;
                        sumW += weight;
                    } else {
                        local.Rejected++;
                    }
                }

                double invW = 1.0 / sumW;
                outBgr[p] = (byte)Math.Clamp((int)Math.Round(sumB * invW), 0, 255);
                outBgr[p + 1] = (byte)Math.Clamp((int)Math.Round(sumG * invW), 0, 255);
                outBgr[p + 2] = (byte)Math.Clamp((int)Math.Round(sumR * invW), 0, 255);
            }

            int done = Interlocked.Increment(ref rowsDone);
            if ((done & 63) == 0) {
                progress?.Invoke(0.65 + 0.30 * (done / (double)h));
            }
            return local;
        }, local => {
            Interlocked.Add(ref totalSamplesCompared, local.Compared);
            Interlocked.Add(ref totalGhostRejected, local.Rejected);
        });

        stop.ThrowIfCancellationRequested();

        double ghostPct = totalSamplesCompared > 0 ? totalGhostRejected * 100.0 / totalSamplesCompared : 0.0;
        var refBmp = BgrToSkBitmap(refPixels, w, h);
        var stackedBmp = BgrToSkBitmap(outBgr, w, h);
        progress?.Invoke(1.0);

        return new StackedFrameResult {
            CenterMs = clampedCenter * 1000.0,
            FramesUsed = frames.Count,
            Width = w,
            Height = h,
            AverageShiftPx = avgShift,
            GhostMaskedPercent = ghostPct,
            ReferenceFrame = refBmp,
            StackedFrame = stackedBmp,
        };
    }

    /// <summary>Computes mean luminance (0..255) and 3×3 discrete Laplacian variance on a top-down BGR24 frame.</summary>
    static (double MeanY, double VarLap) MeasureLaplacianAndLuminance(RawBgrFrame frame) {
        int w = frame.Width, h = frame.Height;
        if (w < 3 || h < 3) return (128, 0);

        int step = Math.Max(1, Math.Max(w, h) / 360);
        int gw = w / step, gh = h / step;
        if (gw < 3 || gh < 3) return (128, 0);

        var lum = new float[gw * gh];
        byte[] src = frame.Pixels;
        int rowBytes = w * 3;
        double sumY = 0;

        for (int gy = 0; gy < gh; gy++) {
            int sRow = (gy * step) * rowBytes;
            int dRow = gy * gw;
            for (int gx = 0; gx < gw; gx++) {
                int p = sRow + (gx * step) * 3;
                float y = 0.114f * src[p] + 0.587f * src[p + 1] + 0.299f * src[p + 2];
                lum[dRow + gx] = y;
                sumY += y;
            }
        }
        double meanY = sumY / (gw * gh);

        double sumLap = 0, sumLapSq = 0;
        int count = 0;
        for (int gy = 1; gy < gh - 1; gy++) {
            int r = gy * gw;
            for (int gx = 1; gx < gw - 1; gx++) {
                double lap = 4.0 * lum[r + gx] - lum[r + gx - 1] - lum[r + gx + 1] - lum[r - gw + gx] - lum[r + gw + gx];
                sumLap += lap;
                sumLapSq += lap * lap;
                count++;
            }
        }
        if (count == 0) return (meanY, 0);
        double meanLap = sumLap / count;
        double varLap = Math.Max(0.0, sumLapSq / count - meanLap * meanLap);
        return (meanY, varLap);
    }

    /// <summary>Exposure weight (0.25..1.0): gently penalizes overly dark (&lt;25) or blown-out (&gt;235) frames.</summary>
    public static double ExposureWeight(double meanY) => 0.25 + 0.75 * AutoCoverAnalyzer.BrightnessScore(meanY);

    internal static byte[] DownsampleLuma(RawBgrFrame frame, int step, out int cw, out int ch) {
        cw = Math.Max(1, frame.Width / step);
        ch = Math.Max(1, frame.Height / step);
        byte[] luma = new byte[cw * ch];
        byte[] src = frame.Pixels;
        int rowBytes = frame.Width * 3;
        for (int y = 0; y < ch; y++) {
            int sRow = (y * step) * rowBytes;
            int dRow = y * cw;
            for (int x = 0; x < cw; x++) {
                int p = sRow + (x * step) * 3;
                luma[dRow + x] = (byte)((29 * src[p] + 150 * src[p + 1] + 77 * src[p + 2]) >> 8);
            }
        }
        return luma;
    }

    internal static byte[] ReferenceSamples(RawBgrFrame frame, int radius) {
        int w = frame.Width, h = frame.Height;
        int stride = Math.Max(2, Math.Max(w, h) / 240);
        int mx = Math.Max(radius + 2, w / 10), my = Math.Max(radius + 2, h / 10);
        int columns = Math.Max(0, (w - 2 * mx + stride - 1) / stride);
        int rows = Math.Max(0, (h - 2 * my + stride - 1) / stride);
        var samples = new byte[columns * rows];
        byte[] pixels = frame.Pixels;
        int i = 0;
        for (int y = my; y < h - my; y += stride)
            for (int x = mx; x < w - mx; x += stride) {
                int p = (w * y + x) * 3;
                samples[i++] = (byte)((29 * pixels[p] + 150 * pixels[p + 1] + 77 * pixels[p + 2]) >> 8);
            }
        return samples;
    }

    internal static (int Dx, int Dy) AlignToReference(
        RawBgrFrame refFull,
        byte[] refCoarse,
        int cw,
        int ch,
        RawBgrFrame candFull,
        int coarseStep,
        int maxRadius, byte[]? fine = null) {
        static IEnumerable<(int X, int Y)> Candidates(int left, int right, int top, int bottom) {
            if (left <= 0 && right >= 0 && top <= 0 && bottom >= 0) yield return (0, 0);
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    if (x != 0 || y != 0) yield return (x, y);
        }
        static bool Better(long score, int dx, int dy, long best, int bx, int by) =>
            score < best || score == best && dx * dx + dy * dy < bx * bx + by * by;

        // Level 1: Coarse search on downsampled grayscale image.
        var candCoarse = DownsampleLuma(candFull, coarseStep, out _, out _);
        int coarseR = Math.Max(1, (maxRadius + coarseStep - 1) / coarseStep);
        int marginX = Math.Max(coarseR + 1, cw / 10);
        int marginY = Math.Max(coarseR + 1, ch / 10);
        int bestCDx = 0, bestCDy = 0;
        long bestCSad = long.MaxValue;

        if (cw > marginX * 2 + 2 && ch > marginY * 2 + 2) {
            foreach (var (dx, dy) in Candidates(-coarseR, coarseR, -coarseR, coarseR)) {
                long sad = 0;
                for (int y = marginY; y < ch - marginY && sad <= bestCSad; y++) {
                    int rOff = y * cw;
                    int cOff = (y + dy) * cw + dx;
                    for (int x = marginX; x < cw - marginX; x++) {
                        sad += Math.Abs(refCoarse[rOff + x] - candCoarse[cOff + x]);
                    }
                }
                if (Better(sad, dx, dy, bestCSad, bestCDx, bestCDy)) {
                    bestCSad = sad;
                    bestCDx = dx;
                    bestCDy = dy;
                    if (sad == 0 && dx == 0 && dy == 0) break;
                }
            }
        }

        // Level 2: Fine 1-pixel refinement on full-resolution luma samples around coarse estimate.
        int estDx = Math.Clamp(bestCDx * coarseStep, -maxRadius, maxRadius);
        int estDy = Math.Clamp(bestCDy * coarseStep, -maxRadius, maxRadius);
        int fineMinDx = Math.Max(-maxRadius, estDx - coarseStep);
        int fineMaxDx = Math.Min(maxRadius, estDx + coarseStep);
        int fineMinDy = Math.Max(-maxRadius, estDy - coarseStep);
        int fineMaxDy = Math.Min(maxRadius, estDy + coarseStep);

        int w = refFull.Width, h = refFull.Height;
        int rowBytes = w * 3;
        int stride = Math.Max(2, Math.Max(w, h) / 240);
        int fMarginX = Math.Max(maxRadius + 2, w / 10);
        int fMarginY = Math.Max(maxRadius + 2, h / 10);

        if (w <= fMarginX * 2 + stride || h <= fMarginY * 2 + stride) return (estDx, estDy);

        fine ??= ReferenceSamples(refFull, maxRadius);
        byte[] cPix = candFull.Pixels;
        int bestDx = estDx, bestDy = estDy;
        long bestSad = long.MaxValue;

        foreach (var (dx, dy) in Candidates(fineMinDx, fineMaxDx, fineMinDy, fineMaxDy)) {
            long sad = 0;
            int sample = 0;
            for (int y = fMarginY; y < h - fMarginY && sad <= bestSad; y += stride) {
                int cRow = (y + dy) * rowBytes;
                for (int x = fMarginX; x < w - fMarginX; x += stride) {
                    int cp = cRow + (x + dx) * 3;
                    int rl = fine[sample++];
                    int cl = (29 * cPix[cp] + 150 * cPix[cp + 1] + 77 * cPix[cp + 2]) >> 8;
                    sad += Math.Abs(rl - cl);
                }
            }
            if (Better(sad, dx, dy, bestSad, bestDx, bestDy)) {
                bestSad = sad;
                bestDx = dx;
                bestDy = dy;
                if (sad == 0 && dx == 0 && dy == 0) break;
            }
        }

        return (bestDx, bestDy);
    }

    /// <summary>Reads one self-delimited 24-bit BGR BMP frame from an FFmpeg image2pipe stream into a top-down BGR24 buffer.</summary>
    static bool TryReadBmpFrame(Stream stream, out RawBgrFrame frame) {
        frame = default;
        byte[] header = new byte[54];
        if (!ReadExact(stream, header, 0, 54)) return false;
        if (header[0] != (byte)'B' || header[1] != (byte)'M') return false;

        int fileSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(2, 4));
        int pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(10, 4));
        int width = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(18, 4));
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(22, 4));
        ushort bpp = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28, 2));

        bool bottomUp = rawHeight > 0;
        int height = Math.Abs(rawHeight);
        if (width <= 0 || height <= 0 || bpp != 24 || fileSize < 54 || pixelOffset < 54) return false;

        long stride = ((long)width * 3 + 3) & ~3L;
        if (stride > int.MaxValue || pixelOffset + stride * height > fileSize) return false;
        int dstRowBytes = width * 3;
        byte[] packed = new byte[dstRowBytes * height];
        // Consume row padding and any metadata without retaining a second full frame.
        bool Skip(int bytes) {
            while (bytes > 0) {
                int n = Math.Min(header.Length, bytes);
                if (!ReadExact(stream, header, 0, n)) return false;
                bytes -= n;
            }
            return true;
        }
        if (!Skip(pixelOffset - 54)) return false;
        for (int y = 0; y < height; y++) {
            int dst = bottomUp ? height - 1 - y : y;
            if (!ReadExact(stream, packed, dst * dstRowBytes, dstRowBytes) || !Skip((int)stride - dstRowBytes)) return false;
        }
        if (!Skip(fileSize - pixelOffset - (int)stride * height)) return false;

        frame = new RawBgrFrame(width, height, packed);
        return true;
    }

    static bool ReadExact(Stream stream, byte[] buffer, int offset, int count) {
        int total = 0;
        while (total < count) {
            int read = stream.Read(buffer, offset + total, count - total);
            if (read <= 0) return false;
            total += read;
        }
        return true;
    }

    static SKBitmap BgrToSkBitmap(byte[] bgr, int width, int height) {
        var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var dst = bmp.GetPixelSpan();
        int dstRowBytes = bmp.RowBytes;
        int srcRowBytes = width * 3;

        for (int y = 0; y < height; y++) {
            int sOff = y * srcRowBytes;
            int dOff = y * dstRowBytes;
            for (int x = 0; x < width; x++) {
                dst[dOff] = bgr[sOff];
                dst[dOff + 1] = bgr[sOff + 1];
                dst[dOff + 2] = bgr[sOff + 2];
                dst[dOff + 3] = 255;
                sOff += 3;
                dOff += 4;
            }
        }
        return bmp;
    }
}
