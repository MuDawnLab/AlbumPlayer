using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.Media.Ai;

public enum VideoUpscaleMethod {
    LocalRealEsrgan = 0,
    ExternalApi = 1,
}

public enum VideoUpscaleModel {
    FastAnime = 0,
    General = 1,
}

public sealed record VideoUpscaleRequest {
    public required string SourcePath { get; init; }
    public required string OutputTempPath { get; init; }
    public required VideoUpscaleMethod Method { get; init; }
    public int Scale { get; init; } = 2;
    public VideoUpscaleModel Model { get; init; } = VideoUpscaleModel.FastAnime;
    public double? StartSec { get; init; }
    public double? EndSec { get; init; }
    public AppPaths? Paths { get; init; }
    public ImageEditApiConfig? ApiConfig { get; init; }
}

public sealed record VideoUpscaleOutcome(bool Ok, bool Cancelled, string Error, double OutputDurationMs) {
    public static VideoUpscaleOutcome Success(double durationMs) => new(true, false, "", durationMs);
    public static VideoUpscaleOutcome Stopped() => new(false, true, "", 0);
    public static VideoUpscaleOutcome Fail(string error) => new(false, false, error, 0);
}

/// <summary>
/// Short video clip upscaling engine supporting:
/// 1) Free local Real-ESRGAN-ncnn-vulkan processed in bounded batches (120 frames at a time)
///    streamed into an FFmpeg H.264 encoder to prevent disk bloat, with immediate per-batch cleanup;
/// 2) External video upscaling API (fal.ai / Replicate) with original audio remuxing.
/// </summary>
public static class VideoUpscaler {
    const int BatchSize = 120;
    const int EncodeQuality = 90;
    const int TimeoutMs = 6 * 3600 * 1000;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static async Task<VideoUpscaleOutcome> RunAsync(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoUpscaleRequest req,
        Action<double>? progress,
        CancellationToken stop) {
        IoGuard.AssertOffUi();

        var facts = Ffmpeg.Probe(ffprobe, req.SourcePath, stop);
        if (facts is not { DurationMs: > 0 })
            return VideoUpscaleOutcome.Fail(CutTexts.Unreadable.Now);

        var (uprightW, uprightH) = facts.Upright;
        if (uprightW < 8 || uprightH < 8)
            return VideoUpscaleOutcome.Fail(CutTexts.Unreadable.Now);

        int scale = req.Scale >= 4 ? 4 : 2;
        double totalDurSec = facts.DurationMs / 1000.0;
        double startSec = req.StartSec is { } s ? Math.Clamp(s, 0, Math.Max(0, totalDurSec - 0.05)) : 0;
        double endSec = req.EndSec is { } e ? Math.Clamp(e, startSec + 0.05, totalDurSec) : totalDurSec;
        bool hasRange = req.StartSec.HasValue || req.EndSec.HasValue;
        double clipDurSec = Math.Max(0.05, endSec - startSec);
        double fps = Ffmpeg.PicturesASecond(ffprobe, req.SourcePath, stop);
        if (!double.IsFinite(fps) || fps <= 0.1 || fps > 240) fps = 30.0;

        bool hasAudio = ProbeHasAudio(ffprobe, req.SourcePath, stop);
        int outW = Math.Max(2, (uprightW * scale) / 2 * 2);
        int outH = Math.Max(2, (uprightH * scale) / 2 * 2);

        try {
            return req.Method switch {
                VideoUpscaleMethod.LocalRealEsrgan => await RunLocalRealEsrganAsync(
                    ffmpeg, ffprobe, encoders, req, scale, hasRange, startSec, clipDurSec,
                    uprightW, uprightH, outW, outH, fps, hasAudio, progress, stop).ConfigureAwait(false),
                VideoUpscaleMethod.ExternalApi => await RunExternalApiAsync(
                    ffmpeg, ffprobe, encoders, req, scale, hasRange, startSec, clipDurSec,
                    uprightW, uprightH, fps, hasAudio, progress, stop).ConfigureAwait(false),
                _ => VideoUpscaleOutcome.Fail("Unsupported method."),
            };
        } catch (OperationCanceledException) {
            return VideoUpscaleOutcome.Stopped();
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return VideoUpscaleOutcome.Fail(ex.Message);
        }
    }

    // ───────── Method 1: Free Local Real-ESRGAN-ncnn-vulkan (Batched Streaming) ─────────

    static async Task<VideoUpscaleOutcome> RunLocalRealEsrganAsync(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoUpscaleRequest req,
        int scale,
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
        if (req.Paths == null || !LocalAiModels.GetStatus(req.Paths, LocalModelKind.RealEsrgan).Installed)
            return VideoUpscaleOutcome.Fail(VideoUpscaleTexts.EsrganNeedDownload.Now);

        string exe = LocalAiModels.RealEsrganExePath(req.Paths);
        var usual = encoders.Choose(stop);
        if (usual == H264Encoder.None) return VideoUpscaleOutcome.Fail(CutTexts.NoEncoder.Now);

        string modelName = req.Model == VideoUpscaleModel.General ? "realesrgan-x4plus" : "realesr-animevideov3";
        // realesrgan-x4plus is natively 4x; when 2x is requested we infer at 4x and scale cleanly to exact 2x in FFmpeg.
        int nativeScale = req.Model == VideoUpscaleModel.General ? 4 : scale;
        var gpu = LocalAiModels.DetectGpuAdvice();
        int tileSize = gpu.Tier == GpuTier.Discrete ? 0 : 256;

        string workDir = Path.Combine(req.Paths.WorkDir, "video-upscale-" + Guid.NewGuid().ToString("N")[..8]);
        string inDir = Path.Combine(workDir, "in");
        string outDir = Path.Combine(workDir, "out");
        string videoOnlyPath = Path.Combine(workDir, "video_only.mp4");
        Directory.CreateDirectory(inDir);
        Directory.CreateDirectory(outDir);

        try {
            string trimArgs = hasRange
                ? $"-ss {startSec.ToString("0.###", Inv)} -t {clipDurSec.ToString("0.###", Inv)} "
                : "";

            string decArgs = $"-v error -nostdin {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
                + " -map 0:V:0 -an -sn -dn -f rawvideo -pix_fmt bgra -";

            var vfSteps = new List<string> { $"scale={outW}:{outH}:flags=lanczos" };
            vfSteps.AddRange(FilterText.ForH264(outW, outH));
            string vf = FilterText.Chain(vfSteps);

            long estTotalFrames = Math.Max(1, (long)Math.Round(clipDurSec * fps));
            int frameBytes = uprightW * uprightH * 4;
            var pngOpts = new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, zLibLevel: 1);

            bool usualTried = false;
            string lastErr = "";
            bool videoEncoded = false;

            foreach (var encoder in H264Chooser.ToTry(usual)) {
                stop.ThrowIfCancellationRequested();
                if (encoder == usual) usualTried = true;
                ClearFile(videoOnlyPath);

                string encArgs = H264.Arguments(encoder, EncodeQuality, outW, outH, fps);
                string fullEncArgs = $"-v error -nostdin -y -f image2pipe -vcodec png -framerate {fps.ToString("0.####", Inv)} -i pipe:0"
                    + $" -an -sn -dn -vf {Ffmpeg.Quote(vf)} {encArgs} -movflags +faststart -f mp4 {Ffmpeg.Quote(videoOnlyPath)}";

                var (ok, err) = await RunBatchedPipeAsync(
                    ffmpeg, decArgs, fullEncArgs, exe, req.Paths.RealEsrganDir,
                    modelName, nativeScale, tileSize, inDir, outDir,
                    uprightW, uprightH, frameBytes, estTotalFrames, pngOpts,
                    progress, stop).ConfigureAwait(false);

                if (ok && ProbeUsable(ffprobe, videoOnlyPath, stop)) {
                    if (encoder != usual && usualTried) encoders.Doubt(usual, stop);
                    videoEncoded = true;
                    break;
                }
                lastErr = err;
                ClearFile(videoOnlyPath);
            }

            if (!videoEncoded)
                return VideoUpscaleOutcome.Fail(string.IsNullOrWhiteSpace(lastErr) ? EditTexts.Failed.Now : lastErr);

            // Remux upscaled video with original audio stream (try stream copy first, fall back to AAC).
            progress?.Invoke(0.96);
            string[] audioModes = hasAudio ? ["-c:a copy", "-c:a aac -b:a 192k"] : ["-an"];
            bool remuxOk = false;
            foreach (string audioArg in audioModes) {
                stop.ThrowIfCancellationRequested();
                string remuxArgs = hasAudio
                    ? $"-v error -nostdin -y -i {Ffmpeg.Quote(videoOnlyPath)} {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)}"
                      + $" -map 0:v:0 -map 1:a? -c:v copy {audioArg} -shortest -map_metadata 1 -movflags use_metadata_tags+faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}"
                    : $"-v error -nostdin -y -i {Ffmpeg.Quote(videoOnlyPath)} -map 0:v:0 -c:v copy -an -movflags use_metadata_tags+faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

                var (exit, _, errText) = Ffmpeg.Run(ffmpeg, remuxArgs, 180000, stop, quiet: true);
                if (exit == 0 && ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                    remuxOk = true;
                    break;
                }
                lastErr = LastErrorLine(errText);
                ClearFile(req.OutputTempPath);
            }

            if (!remuxOk)
                return VideoUpscaleOutcome.Fail(string.IsNullOrWhiteSpace(lastErr) ? EditTexts.Failed.Now : lastErr);

            double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
            progress?.Invoke(1.0);
            return VideoUpscaleOutcome.Success(durMs);
        } finally {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    static async Task<(bool Ok, string Error)> RunBatchedPipeAsync(
        string ffmpeg,
        string decArgs,
        string encArgs,
        string esrganExe,
        string esrganWorkDir,
        string modelName,
        int nativeScale,
        int tileSize,
        string inDir,
        string outDir,
        int width,
        int height,
        int frameBytes,
        long estTotalFrames,
        SKPngEncoderOptions pngOpts,
        Action<double>? progress,
        CancellationToken stop) {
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
            byte[] frameBuf = new byte[frameBytes];
            var imgInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            long doneFrames = 0;

            using (var encIn = enc.StandardInput.BaseStream) {
                Stream decOut = dec.StandardOutput.BaseStream;

                while (true) {
                    stop.ThrowIfCancellationRequested();
                    ClearDirectoryFiles(inDir);
                    ClearDirectoryFiles(outDir);

                    // 1. Decode up to BatchSize frames into inDir as fast PNGs
                    int batchCount = 0;
                    for (int i = 0; i < BatchSize; i++) {
                        stop.ThrowIfCancellationRequested();
                        if (!ReadExact(decOut, frameBuf, frameBytes)) break;
                        string inPath = Path.Combine(inDir, $"f_{i:D5}.png");
                        SaveBgraAsPng(frameBuf, imgInfo, inPath, pngOpts);
                        batchCount++;
                    }
                    if (batchCount == 0) break;

                    // 2. Run Real-ESRGAN-ncnn-vulkan on the batch directory
                    var (esrOk, esrErr) = await RunRealEsrganBatchAsync(
                        esrganExe, esrganWorkDir, inDir, outDir,
                        modelName, nativeScale, tileSize,
                        doneFrames, estTotalFrames, progress, stop).ConfigureAwait(false);
                    if (!esrOk) {
                        try { if (!dec.HasExited) dec.Kill(true); } catch { }
                        try { if (!enc.HasExited) enc.Kill(true); } catch { }
                        return (false, esrErr);
                    }

                    // 3. Stream upscaled PNG frames in exact order into FFmpeg encoder stdin
                    for (int i = 0; i < batchCount; i++) {
                        stop.ThrowIfCancellationRequested();
                        string outPath = Path.Combine(outDir, $"f_{i:D5}.png");
                        if (!File.Exists(outPath))
                            return (false, $"Real-ESRGAN did not produce frame {i}.");
                        using var fs = File.OpenRead(outPath);
                        await fs.CopyToAsync(encIn, stop).ConfigureAwait(false);
                    }
                    await encIn.FlushAsync(stop).ConfigureAwait(false);

                    // 4. Immediately remove temporary batch frames so disk usage stays bounded
                    ClearDirectoryFiles(inDir);
                    ClearDirectoryFiles(outDir);

                    doneFrames += batchCount;
                    progress?.Invoke(Math.Clamp(doneFrames / (double)estTotalFrames * 0.94, 0, 0.94));
                }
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

    static async Task<(bool Ok, string Error)> RunRealEsrganBatchAsync(
        string exe,
        string workDir,
        string inDir,
        string outDir,
        string modelName,
        int nativeScale,
        int tileSize,
        long doneFrames,
        long estTotalFrames,
        Action<double>? progress,
        CancellationToken stop) {
        var psi = new ProcessStartInfo {
            FileName = exe,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inDir);
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outDir);
        psi.ArgumentList.Add("-n");
        psi.ArgumentList.Add(modelName);
        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add(nativeScale.ToString(Inv));
        if (tileSize > 0) {
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(tileSize.ToString(Inv));
        }
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("png");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start realesrgan-ncnn-vulkan.exe");
        if (Ffmpeg.Making is { } scope) {
            try { scope.Adopt(proc); } catch { }
        }
        try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

        using var reg = stop.Register(() => {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
        });

        var errTask = proc.StandardError.ReadToEndAsync(stop);
        var outTask = proc.StandardOutput.ReadToEndAsync(stop);

        // Poll output directory count while Vulkan batch runs to report smooth frame-level progress
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task pollTask = Task.Run(async () => {
            while (!pollCts.Token.IsCancellationRequested && !proc.HasExited) {
                try {
                    await Task.Delay(350, pollCts.Token).ConfigureAwait(false);
                    int ready = Directory.EnumerateFiles(outDir, "*.png").Count();
                    progress?.Invoke(Math.Clamp((doneFrames + ready) / (double)estTotalFrames * 0.94, 0, 0.94));
                } catch (OperationCanceledException) {
                    break;
                } catch { }
            }
        }, pollCts.Token);

        await proc.WaitForExitAsync(stop).ConfigureAwait(false);
        pollCts.Cancel();
        try { await pollTask.ConfigureAwait(false); } catch { }

        string stderr = "";
        try { stderr = await errTask.ConfigureAwait(false); } catch { }
        try { _ = await outTask.ConfigureAwait(false); } catch { }

        stop.ThrowIfCancellationRequested();

        if (proc.ExitCode != 0) {
            string msg = LastErrorLine(stderr);
            if (string.IsNullOrWhiteSpace(msg)) msg = $"Real-ESRGAN exited with code {proc.ExitCode}";
            return (false, msg);
        }
        return (true, "");
    }

    // ───────── Method 2: External Video Upscaling API (fal.ai / Replicate) ─────────

    static async Task<VideoUpscaleOutcome> RunExternalApiAsync(
        string ffmpeg,
        string ffprobe,
        H264Chooser encoders,
        VideoUpscaleRequest req,
        int scale,
        bool hasRange,
        double startSec,
        double clipDurSec,
        int uprightW,
        int uprightH,
        double fps,
        bool hasAudio,
        Action<double>? progress,
        CancellationToken stop) {
        if (req.ApiConfig is not { CanVideoUpscale: true } cfg)
            return VideoUpscaleOutcome.Fail(VideoUpscaleTexts.ApiNeedSetup.Now);

        string workDir = Path.Combine(req.Paths?.WorkDir ?? Path.GetTempPath(), "video-upscale-api-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        string clipPath = Path.Combine(workDir, "clip.mp4");
        string apiOutPath = Path.Combine(workDir, "api_out.mp4");

        try {
            progress?.Invoke(0.05);
            var usual = encoders.Choose(stop);
            if (usual == H264Encoder.None) return VideoUpscaleOutcome.Fail(CutTexts.NoEncoder.Now);

            int inW = Math.Max(2, uprightW / 2 * 2);
            int inH = Math.Max(2, uprightH / 2 * 2);
            string trimArgs = hasRange
                ? $"-ss {startSec.ToString("0.###", Inv)} -t {clipDurSec.ToString("0.###", Inv)} "
                : "";
            string vf = FilterText.Chain(FilterText.ForH264(inW, inH));
            string encArgs = H264.Arguments(usual, 82, inW, inH, fps);
            string clipArgs = $"-v error -nostdin -y {trimArgs}-i {Ffmpeg.Quote(req.SourcePath)} -map 0:V:0{(hasAudio ? " -map 0:a?" : "")} -sn -dn -vf {Ffmpeg.Quote(vf)} {encArgs}{(hasAudio ? " -c:a aac -b:a 160k" : " -an")} -movflags +faststart -f mp4 {Ffmpeg.Quote(clipPath)}";
            var (clipExit, _, clipErr) = Ffmpeg.Run(ffmpeg, clipArgs, TimeoutMs, stop, quiet: true);
            if (clipExit != 0 || !File.Exists(clipPath))
                return VideoUpscaleOutcome.Fail(LastErrorLine(clipErr));

            progress?.Invoke(0.12);
            byte[] clipBytes = await File.ReadAllBytesAsync(clipPath, stop).ConfigureAwait(false);

            var apiRes = await ImageEditApiClient.UpscaleVideoAsync(cfg, clipBytes, scale, progress, stop).ConfigureAwait(false);
            if (!apiRes.Ok || apiRes.ImageBytes.Length == 0)
                return VideoUpscaleOutcome.Fail(string.IsNullOrWhiteSpace(apiRes.Error) ? EditTexts.Failed.Now : apiRes.Error);

            await File.WriteAllBytesAsync(apiOutPath, apiRes.ImageBytes, stop).ConfigureAwait(false);

            // Remux API video with original clip's audio track if API dropped audio
            progress?.Invoke(0.95);
            bool apiHasAudio = ProbeHasAudio(ffprobe, apiOutPath, stop);
            string remuxArgs = hasAudio && !apiHasAudio
                ? $"-v error -nostdin -y -i {Ffmpeg.Quote(apiOutPath)} -i {Ffmpeg.Quote(clipPath)} -map 0:v:0 -map 1:a? -c:v copy -c:a copy -shortest -movflags +faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}"
                : $"-v error -nostdin -y -i {Ffmpeg.Quote(apiOutPath)} -map 0:v:0{(hasAudio ? " -map 0:a?" : "")} -c:v copy{(hasAudio ? " -c:a copy" : " -an")} -movflags +faststart -truncate 0 -f mp4 {Ffmpeg.Quote(req.OutputTempPath)}";

            var (remuxExit, _, _) = Ffmpeg.Run(ffmpeg, remuxArgs, 120000, stop, quiet: true);
            if (remuxExit != 0 || !ProbeUsable(ffprobe, req.OutputTempPath, stop)) {
                using var dst = new FileStream(req.OutputTempPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                dst.SetLength(0);
                await dst.WriteAsync(apiRes.ImageBytes, stop).ConfigureAwait(false);
                await dst.FlushAsync(stop).ConfigureAwait(false);
            }

            if (!ProbeUsable(ffprobe, req.OutputTempPath, stop))
                return VideoUpscaleOutcome.Fail(EditTexts.Failed.Now);

            double durMs = Ffmpeg.Probe(ffprobe, req.OutputTempPath, stop)?.DurationMs ?? clipDurSec * 1000;
            progress?.Invoke(1.0);
            return VideoUpscaleOutcome.Success(durMs);
        } finally {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    // ───────── Helpers ─────────

    static void SaveBgraAsPng(byte[] bgraBytes, SKImageInfo info, string path, SKPngEncoderOptions opts) {
        var handle = GCHandle.Alloc(bgraBytes, GCHandleType.Pinned);
        try {
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), info.RowBytes);
            using var fs = File.Create(path);
            pixmap.Encode(fs, opts);
        } finally {
            handle.Free();
        }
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

    static void ClearDirectoryFiles(string dir) {
        try {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.EnumerateFiles(dir)) {
                try { File.Delete(f); } catch { }
            }
        } catch { }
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
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            fs.SetLength(0);
        } catch { }
    }

    static string LastErrorLine(string stderr) {
        if (string.IsNullOrWhiteSpace(stderr)) return "";
        foreach (string line in stderr.Split('\n').Reverse()) {
            string t = line.Trim();
            if (t.Length > 0) return t;
        }
        return "";
    }
}
