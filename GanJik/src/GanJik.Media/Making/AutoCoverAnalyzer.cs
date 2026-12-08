using GanJik.Core;
using GanJik.Media.Ai;
using SkiaSharp;

namespace GanJik.Media;

/// <summary>One chosen scene and its automatic framing for a video's automatic thumbnail.</summary>
public sealed record AutoCoverPick(double SceneMs, CropFraction Crop, double Score, bool HasFace);

/// <summary>
/// 100% offline scene selection and head + upper-body auto-framing engine for automatic thumbnails.
/// Extracts fast keyframe-seeked candidates with bundled FFmpeg (avoiding intro/outro 10%–90%),
/// scores each candidate with YuNet face detection (reusing the bundled ONNX model), Laplacian sharpness,
/// and brightness suitability, and computes a normalized crop framed for head + upper body (outfit).
/// </summary>
public static class AutoCoverAnalyzer {
    public const int CandidateMaxSide = 640;
    public const double RangeStart = 0.10, RangeEnd = 0.90;
    public const double IdealFaceMin = 0.10, IdealFaceMax = 0.35;
    public const double HeadMarginRatio = 0.60, BodyBelowRatio = 3.00;
    public const double SharpnessHalf = 250.0;

    /// <summary>
    /// Selects up to <paramref name="countPerVideo"/> (1–4) best scenes from <paramref name="videoPath"/>.
    /// Never runs on the UI thread. Supports cooperative pause between candidate frames.
    /// </summary>
    public static async Task<(List<AutoCoverPick> Picks, double DurationMs)> AnalyzeAsync(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        int countPerVideo,
        double targetAspect,
        YuNetDetector? detector,
        Action<double>? progress,
        Func<CancellationToken, Task>? waitWhilePaused,
        CancellationToken stop) {
        IoGuard.AssertOffUi();
        countPerVideo = Math.Clamp(countPerVideo, 1, 4);
        targetAspect = CoverShapes.Limit(targetAspect);

        var facts = MediaFactsReader.Read(videoPath, ffmpeg, ffprobe);
        if (facts == null) return ([], 0);
        double durationMs = facts.DurationMs;
        var (uprightW, uprightH) = facts.Upright;
        if (uprightW <= 0 || uprightH <= 0) return ([], durationMs);

        // Build segments inside [RangeStart%, RangeEnd%] to avoid logos and end credits.
        var mp = MathParams.Current;
        double rStart = Math.Clamp(mp.AutoRangeStart, 0, 40) / 100.0;
        double rEnd = Math.Max(rStart + 0.05, Math.Clamp(mp.AutoRangeEnd, 60, 100) / 100.0);
        int segments = durationMs < 2000 ? 1 : countPerVideo;
        int candsPerSeg = segments == 1 ? (durationMs < 2000 ? 1 : 7) : 4;
        int totalSteps = segments * candsPerSeg;
        int doneSteps = 0;

        var picks = new List<AutoCoverPick>(segments);

        for (int seg = 0; seg < segments; seg++) {
            double segStart = durationMs < 2000 ? 0 : durationMs * (rStart + (rEnd - rStart) * seg / segments);
            double segEnd = durationMs < 2000 ? durationMs : durationMs * (rStart + (rEnd - rStart) * (seg + 1) / segments);

            AutoCoverPick? best = null;
            for (int c = 0; c < candsPerSeg; c++) {
                stop.ThrowIfCancellationRequested();
                if (waitWhilePaused != null) await waitWhilePaused(stop).ConfigureAwait(false);

                double ms = durationMs < 2000 ? 0 : segStart + (segEnd - segStart) * (c + 0.5) / candsPerSeg;
                using var frame = Ffmpeg.SceneAtScaled(ffmpeg, videoPath, ms, CandidateMaxSide, stop);
                doneSteps++;
                progress?.Invoke(Math.Clamp((double)doneSteps / (totalSteps + segments) * 0.85, 0, 0.85));

                if (frame == null) continue;
                var scored = ScoreFrame(frame, detector);
                var crop = ComputeAutoCrop(frame.Width, frame.Height, scored.BestFace, targetAspect);
                if (best == null || scored.Total > best.Score)
                    best = new AutoCoverPick(ms, crop, scored.Total, scored.BestFace.HasValue);
            }

            if (best != null) picks.Add(best);
        }

        return (picks, durationMs);
    }

    public readonly record struct FrameScore(double Total, double FaceScore, double Sharpness, double Brightness, DetectedFace? BestFace);

    /// <summary>Scores a single upright BGRA8888 candidate frame.</summary>
    public static FrameScore ScoreFrame(SKBitmap bitmap, YuNetDetector? detector) {
        var (meanY, varLap) = MeasureLuminanceAndSharpness(bitmap);
        double scoreBright = BrightnessScore(meanY);
        double scoreSharp = SharpnessScore(varLap);

        DetectedFace? bestFace = null;
        double bestFaceScore = 0;

        if (detector != null) {
            try {
                var faces = detector.Detect(bitmap);
                foreach (var f in faces) {
                    double fit = FaceSizeFit(f.H);
                    double s = f.Score * (0.40 + 0.60 * fit);
                    if (s > bestFaceScore) {
                        bestFaceScore = s;
                        bestFace = f;
                    }
                }
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
            }
        }

        var mp = MathParams.Current;
        double wFace = mp.AutoWeightFace, wSharp = mp.AutoWeightSharp, wBright = mp.AutoWeightBright;
        double raw;
        if (bestFace.HasValue) {
            double wSum = wFace + wSharp + wBright;
            raw = wSum > 1e-6
                ? (wFace * bestFaceScore + wSharp * scoreSharp + wBright * scoreBright) / wSum
                : 0.55 * bestFaceScore + 0.30 * scoreSharp + 0.15 * scoreBright;
        } else {
            bool defaultNoFace = Math.Abs(wSharp - 0.30) < 1e-6 && Math.Abs(wBright - 0.15) < 1e-6;
            double sbSum = wSharp + wBright;
            raw = defaultNoFace || sbSum <= 1e-6
                ? 0.65 * scoreSharp + 0.35 * scoreBright
                : (wSharp * scoreSharp + wBright * scoreBright) / sbSum;
        }
        double total = raw * (0.30 + 0.70 * scoreBright);
        return new FrameScore(total, bestFaceScore, scoreSharp, scoreBright, bestFace);
    }

    /// <summary>Brightness suitability (0..1): penalizes very dark (&lt;25) and blown-out (&gt;235) frames.</summary>
    public static double BrightnessScore(double meanY) {
        if (meanY < 25.0) return Math.Max(0.0, meanY / 25.0) * 0.2;
        if (meanY < 40.0) return 0.2 + 0.8 * (meanY - 25.0) / 15.0;
        if (meanY <= 215.0) return 1.0;
        if (meanY <= 235.0) return 0.2 + 0.8 * (235.0 - meanY) / 20.0;
        return Math.Max(0.0, (255.0 - meanY) / 20.0) * 0.2;
    }

    /// <summary>Sharpness score (0..1) from Laplacian variance: varLap / (varLap + 250).</summary>
    public static double SharpnessScore(double varLap) => varLap <= 0 ? 0 : varLap / (varLap + SharpnessHalf);

    /// <summary>Upper-body &amp; outfit suitability of face height ratio r = faceH / imgH (best in 0.10–0.35).</summary>
    public static double FaceSizeFit(double r) {
        if (r >= IdealFaceMin && r <= IdealFaceMax) return 1.0;
        if (r < IdealFaceMin) return Math.Clamp(r / IdealFaceMin, 0.1, 1.0);
        return Math.Clamp(1.0 - (r - IdealFaceMax) / 0.45, 0.2, 1.0);
    }

    /// <summary>Computes mean luminance (0..255) and discrete Laplacian variance on an upright BGRA8888 bitmap.</summary>
    static (double MeanY, double VarLap) MeasureLuminanceAndSharpness(SKBitmap bitmap) {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 3 || h < 3 || bitmap.ColorType != SKColorType.Bgra8888) return (128, 0);

        // Downsample stride for speed while keeping accurate edge detail.
        int step = Math.Max(1, Math.Max(w, h) / 320);
        int gw = w / step, gh = h / step;
        if (gw < 3 || gh < 3) return (128, 0);

        var lum = new float[gw * gh];
        var span = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        double sumY = 0;

        for (int gy = 0; gy < gh; gy++) {
            int rowStart = (gy * step) * rowBytes;
            int dstRow = gy * gw;
            for (int gx = 0; gx < gw; gx++) {
                int p = rowStart + (gx * step) * 4;
                float y = 0.114f * span[p] + 0.587f * span[p + 1] + 0.299f * span[p + 2];
                lum[dstRow + gx] = y;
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

    /// <summary>
    /// Computes a normalized crop rectangle matching <paramref name="targetAspect"/> that frames
    /// the detected face with head headroom (0.6×faceH) and upper body/outfit (3.0×faceH below face).
    /// Falls back to a centered crop of <paramref name="targetAspect"/> when no face is present.
    /// </summary>
    public static CropFraction ComputeAutoCrop(int srcW, int srcH, DetectedFace? face, double targetAspect) {
        if (srcW <= 0 || srcH <= 0) return CropFraction.Whole;
        double srcAspect = srcW / (double)srcH;
        targetAspect = CoverShapes.Limit(targetAspect);

        if (face is not { } f) {
            // Centered largest crop with targetAspect.
            double w, h;
            if (srcAspect >= targetAspect) {
                h = 1.0;
                w = targetAspect / srcAspect;
            } else {
                w = 1.0;
                h = srcAspect / targetAspect;
            }
            return new CropFraction((1.0 - w) * 0.5, (1.0 - h) * 0.5, w, h);
        }

        var mp = MathParams.Current;
        double headTop = f.Y - mp.AutoHeadMargin * f.H;
        double bodyBottom = f.Y + mp.AutoBodyBottom * f.H;
        double cropH = Math.Clamp(bodyBottom - headTop, 0.35, 1.0);
        double cropW = cropH * (targetAspect / srcAspect);
        if (cropW > 1.0) {
            cropW = 1.0;
            cropH = Math.Min(1.0, srcAspect / targetAspect);
        }

        double cx = f.X + f.W * 0.5;
        double cropX = Math.Clamp(cx - cropW * 0.5, 0.0, 1.0 - cropW);
        double cropY = Math.Clamp(headTop, 0.0, 1.0 - cropH);

        // Keep the face itself comfortably inside the vertical crop bounds.
        if (f.Y < cropY) cropY = Math.Clamp(f.Y - 0.15 * f.H, 0.0, 1.0 - cropH);
        if (f.Y + f.H > cropY + cropH) cropY = Math.Clamp(f.Y + f.H - cropH + 0.10 * f.H, 0.0, 1.0 - cropH);

        return new CropFraction(cropX, cropY, cropW, cropH);
    }
}
