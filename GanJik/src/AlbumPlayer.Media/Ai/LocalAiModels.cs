using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.Media.Ai;

public enum LocalModelKind {
    RealEsrgan,
    LaMa,
}

public enum GpuTier {
    Unknown,
    Integrated,
    Discrete,
}

public sealed record GpuAdviceInfo(GpuTier Tier, string GpuName);

public sealed record ModelDownloadProgress(long BytesReceived, long TotalBytes, int Percent, string StageText);

public sealed record LocalModelStatus(bool Installed, long SizeBytes);

/// <summary>
/// Manages optional on-demand local AI models stored under %LOCALAPPDATA%\AlbumPlayer\models\
/// (Real-ESRGAN-ncnn-vulkan for photo upscaling, LaMa ONNX for text/object erasing)
/// so the base installer stays small while offering 100% offline, zero-cost AI editing.
/// </summary>
public static class LocalAiModels {
    // Official verified download endpoints
    public const string RealEsrganUrl =
        "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip";
    public const long RealEsrganExpectedBytes = 45_474_481;

    public const string LamaUrl =
        "https://huggingface.co/Carve/LaMa-ONNX/resolve/main/lama_fp32.onnx";
    public const long LamaExpectedBytes = 208_044_816;
    public const string LamaExpectedSha256 =
        "1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6";

    static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler {
        UseCookies = false,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 10,
        ConnectTimeout = TimeSpan.FromSeconds(20),
    }) {
        Timeout = TimeSpan.FromMinutes(20),
    };

    static readonly object GpuGate = new();
    static GpuAdviceInfo? cachedGpu;

    static LocalAiModels() {
        DownloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd("AlbumPlayer/1.0");
    }

    public static string RealEsrganExePath(AppPaths paths) =>
        Path.Combine(paths.RealEsrganDir, "realesrgan-ncnn-vulkan.exe");

    public static string LamaModelPath(AppPaths paths) =>
        Path.Combine(paths.LamaDir, "lama_fp32.onnx");

    public static string ModelDirectory(AppPaths paths, LocalModelKind kind) => kind switch {
        LocalModelKind.RealEsrgan => paths.RealEsrganDir,
        LocalModelKind.LaMa => paths.LamaDir,
        _ => paths.ModelsDir,
    };

    public static LocalModelStatus GetStatus(AppPaths? paths, LocalModelKind kind) {
        if (paths == null) return new LocalModelStatus(false, 0);
        try {
            if (kind == LocalModelKind.RealEsrgan) {
                string exe = RealEsrganExePath(paths);
                string modelsDir = Path.Combine(paths.RealEsrganDir, "models");
                static bool Present(string path) => File.Exists(path) && new FileInfo(path).Length > 0;
                bool ok = Present(exe) && Present(Path.Combine(modelsDir, "realesrgan-x4plus.param"))
                    && Present(Path.Combine(modelsDir, "realesrgan-x4plus.bin"));
                return new LocalModelStatus(ok, ok ? DirectorySize(paths.RealEsrganDir) : 0);
            } else {
                string file = LamaModelPath(paths);
                if (!File.Exists(file)) return new LocalModelStatus(false, 0);
                long len = new FileInfo(file).Length;
                bool ok = len >= 150_000_000;
                return new LocalModelStatus(ok, ok ? len : 0);
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return new LocalModelStatus(false, 0);
        }
    }

    public static long DeleteModel(AppPaths? paths, LocalModelKind kind) {
        if (paths == null) return 0;
        string dir = ModelDirectory(paths, kind);
        try {
            if (!Directory.Exists(dir)) return 0;
            long size = DirectorySize(dir);
            Directory.Delete(dir, recursive: true);
            return size;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return 0;
        }
    }

    public static GpuAdviceInfo DetectGpuAdvice() {
        lock (GpuGate) {
            if (cachedGpu != null) return cachedGpu;
        }
        string? name = null;
        try {
            name = Graphics.StrongestName();
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        var info = ClassifyGpu(name);
        lock (GpuGate) cachedGpu = info;
        return info;
    }

    public static GpuAdviceInfo ClassifyGpu(string? name) {
        string clean = (name ?? "").Trim();
        if (clean.Length == 0) return new GpuAdviceInfo(GpuTier.Unknown, "");
        string u = clean.ToUpperInvariant();
        if (u.Contains("NVIDIA") || u.Contains("GEFORCE") || u.Contains("RTX") || u.Contains("GTX")
            || u.Contains("QUADRO") || u.Contains("RADEON RX") || u.Contains("RADEON PRO")
            || u.Contains("RADEON VII") || u.Contains("INTEL(R) ARC") || u.Contains("INTEL ARC")) {
            return new GpuAdviceInfo(GpuTier.Discrete, clean);
        }
        return new GpuAdviceInfo(GpuTier.Integrated, clean);
    }

    public static string FormatBytes(long bytes) {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }

    /// <summary>
    /// Downloads and verifies the requested local AI model into %LOCALAPPDATA%\AlbumPlayer\models\.
    /// Uses a temporary .part file and atomic move so partial downloads never corrupt the installed model.
    /// </summary>
    public static async Task DownloadModelAsync(
        AppPaths paths,
        LocalModelKind kind,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct) {
        Directory.CreateDirectory(paths.ModelsDir);
        string url = kind == LocalModelKind.RealEsrgan ? RealEsrganUrl : LamaUrl;
        long fallbackTotal = kind == LocalModelKind.RealEsrgan ? RealEsrganExpectedBytes : LamaExpectedBytes;
        string targetDir = ModelDirectory(paths, kind);
        string partFile = Path.Combine(paths.ModelsDir, (kind == LocalModelKind.RealEsrgan ? "realesrgan.zip" : "lama_fp32.onnx") + ".part");

        try {
            if (File.Exists(partFile)) File.Delete(partFile);
        } catch { }

        try {
            using var resp = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? fallbackTotal;
            if (total <= 0) total = fallbackTotal;

            await using (var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(partFile, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true)) {
                byte[] buffer = new byte[128 * 1024];
                long received = 0;
                long lastReport = 0;
                int read;
                while ((read = await net.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0) {
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;
                    if (received - lastReport >= 256 * 1024 || received >= total) {
                        lastReport = received;
                        int pct = (int)Math.Clamp(received * 100 / Math.Max(1, total), 0, 100);
                        progress?.Report(new ModelDownloadProgress(
                            received, total, pct,
                            PhotoAiTexts.ModelDownloading.Format(pct, FormatBytes(received), FormatBytes(total))));
                    }
                }
                await fs.FlushAsync(ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();

            if (kind == LocalModelKind.RealEsrgan) {
                progress?.Report(new ModelDownloadProgress(total, total, 100, PhotoAiTexts.ModelExtracting.Now));
                // The release asset carries no published SHA-256, so check its exact size (from the GitHub release API) before unzipping.
                VerifyZipHeaderAndSize(partFile, minBytes: 20_000_000);
                long gotBytes = new FileInfo(partFile).Length;
                if (gotBytes != RealEsrganExpectedBytes)
                    throw new InvalidDataException($"Downloaded archive size {gotBytes} does not match the release size {RealEsrganExpectedBytes}.");
                string stageDir = Path.Combine(paths.ModelsDir, "realesrgan_stage_" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(stageDir);
                try {
                    ExtractZipSafely(partFile, stageDir);
                    string exe = Path.Combine(stageDir, "realesrgan-ncnn-vulkan.exe");
                    if (!File.Exists(exe)) {
                        // Handle ZIP archives wrapped in a single top-level folder
                        string? nested = Directory.EnumerateFiles(stageDir, "realesrgan-ncnn-vulkan.exe", SearchOption.AllDirectories).FirstOrDefault();
                        if (nested == null) throw new InvalidDataException("realesrgan-ncnn-vulkan.exe not found in archive");
                        string nestedDir = Path.GetDirectoryName(nested)!;
                        string flatDir = Path.Combine(paths.ModelsDir, "realesrgan_flat_" + Guid.NewGuid().ToString("N")[..8]);
                        Directory.Move(nestedDir, flatDir);
                        try { Directory.Delete(stageDir, true); } catch { }
                        stageDir = flatDir;
                    }
                    if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                    Directory.Move(stageDir, targetDir);
                } catch {
                    try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                    throw;
                }
            } else {
                progress?.Report(new ModelDownloadProgress(total, total, 100, PhotoAiTexts.ModelVerifying.Now));
                await VerifySha256Async(partFile, LamaExpectedSha256, minBytes: 150_000_000, ct).ConfigureAwait(false);
                Directory.CreateDirectory(targetDir);
                string finalPath = LamaModelPath(paths);
                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(partFile, finalPath);
            }
        } finally {
            try { if (File.Exists(partFile)) File.Delete(partFile); } catch { }
        }
    }

    static void VerifyZipHeaderAndSize(string filePath, long minBytes) {
        var fi = new FileInfo(filePath);
        if (!fi.Exists || fi.Length < minBytes)
            throw new InvalidDataException($"Downloaded archive is too small ({fi.Length} bytes).");
        Span<byte> magic = stackalloc byte[4];
        using var fs = File.OpenRead(filePath);
        if (fs.Read(magic) < 4 || magic[0] != (byte)'P' || magic[1] != (byte)'K' || magic[2] != 3 || magic[3] != 4)
            throw new InvalidDataException("Downloaded file is not a valid ZIP archive.");
    }

    static async Task VerifySha256Async(string filePath, string expectedHex, long minBytes, CancellationToken ct) {
        var fi = new FileInfo(filePath);
        if (!fi.Exists || fi.Length < minBytes)
            throw new InvalidDataException($"Downloaded model file is too small ({fi.Length} bytes).");
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        string actual = Convert.ToHexString(hash).ToLowerInvariant();
        if (!string.Equals(actual, expectedHex, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 checksum mismatch for downloaded model.");
    }

    static void ExtractZipSafely(string zipPath, string destDir) {
        string fullDest = Path.GetFullPath(destDir);
        if (!fullDest.EndsWith(Path.DirectorySeparatorChar)) fullDest += Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries) {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            string outPath = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
            if (!outPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Blocked unsafe path in ZIP archive.");
            string? parent = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            entry.ExtractToFile(outPath, overwrite: true);
        }
    }

    static long DirectorySize(string dir) {
        long total = 0;
        foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) {
            try { total += new FileInfo(f).Length; } catch { }
        }
        return total;
    }

    // ───────── Local Real-ESRGAN Upscaling ─────────

    /// <summary>
    /// Runs Real-ESRGAN-ncnn-vulkan locally on the given source photo and returns the upscaled SKBitmap.
    /// Uses automatic Vulkan GPU acceleration and safe tile size on integrated GPUs.
    /// </summary>
    public static async Task<SKBitmap> RunUpscaleAsync(
        AppPaths paths,
        SKBitmap source,
        int scale,
        bool animeModel,
        CancellationToken ct) {
        IoGuard.AssertOffUi();
        string exe = RealEsrganExePath(paths);
        if (!File.Exists(exe))
            throw new FileNotFoundException("Real-ESRGAN executable not found.", exe);

        scale = scale == 2 ? 2 : 4;
        string modelName = animeModel ? "realesr-animevideov3" : "realesrgan-x4plus";
        // realesrgan-x4plus is natively a 4x model; for 2x we run 4x and downsample cleanly with Mitchell cubic filter.
        int nativeScale = animeModel ? scale : 4;
        var gpu = DetectGpuAdvice();
        int tileSize = gpu.Tier == GpuTier.Discrete ? 0 : 256;

        string workDir = Path.Combine(paths.WorkDir, "ai-upscale-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        string inPath = Path.Combine(workDir, "in.png");
        string outPath = Path.Combine(workDir, "out.png");

        try {
            using (var img = SKImage.FromBitmap(source))
            using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
            using (var fs = File.Create(inPath)) {
                data.SaveTo(fs);
            }

            var psi = new ProcessStartInfo {
                FileName = exe,
                WorkingDirectory = paths.RealEsrganDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(inPath);
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(outPath);
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(nativeScale.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-n");
            psi.ArgumentList.Add(modelName);
            if (tileSize > 0) {
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add(tileSize.ToString(CultureInfo.InvariantCulture));
            }
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("png");

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start realesrgan-ncnn-vulkan.exe");
            using var reg = ct.Register(() => {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });
            // Read both pipes at once: if only stderr is drained, a full stdout pipe can stall the process.
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            await Task.WhenAll(errTask, outTask).ConfigureAwait(false);
            string stderr = errTask.Result;
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (proc.ExitCode != 0 || !File.Exists(outPath)) {
                string msg = string.IsNullOrWhiteSpace(stderr)
                    ? $"Real-ESRGAN exited with code {proc.ExitCode}"
                    : stderr.Trim().Split('\n').LastOrDefault()?.Trim() ?? $"Exit {proc.ExitCode}";
                throw new InvalidOperationException(msg);
            }

            using var decoded = SKBitmap.Decode(outPath) ?? throw new InvalidDataException("Could not decode upscaled PNG.");
            int targetW = source.Width * scale;
            int targetH = source.Height * scale;
            if (decoded.Width == targetW && decoded.Height == targetH) {
                return decoded.Copy();
            }
            var resized = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(resized))
            using (var img = SKImage.FromBitmap(decoded)) {
                canvas.DrawImage(img, new SKRect(0, 0, targetW, targetH), new SKSamplingOptions(SKCubicResampler.Mitchell));
            }
            return resized;
        } finally {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    // ───────── Local LaMa ONNX Inpainting ─────────

    /// <summary>
    /// Runs LaMa ONNX locally using the bundled onnxruntime.dll.
    /// Crops a context region around the mask bounding box, runs 512x512 inference,
    /// and composites the inpainted region back onto the full-resolution photo with feathered edges.
    /// </summary>
    public static SKBitmap RunLamaInpaint(
        AppPaths paths,
        SKBitmap source,
        SKBitmap mask,
        CancellationToken ct) {
        IoGuard.AssertOffUi();
        string modelPath = LamaModelPath(paths);
        if (!File.Exists(modelPath))
            throw new FileNotFoundException("LaMa ONNX model not found.", modelPath);
        string runtimePath = Path.Combine(FaceEngine.DefaultFolder, "onnxruntime.dll");
        if (!File.Exists(runtimePath))
            throw new FileNotFoundException("onnxruntime.dll not found.", runtimePath);

        int w = source.Width, h = source.Height;
        if (mask.Width != w || mask.Height != h)
            throw new ArgumentException("Mask dimensions must match source bitmap.");

        // 1. Find bounding box of marked pixels
        int minX = w, minY = h, maxX = -1, maxY = -1;
        using var maskBgra = EnsureBgra8888(mask);
        var maskSpan = maskBgra.GetPixelSpan();
        int maskRow = maskBgra.RowBytes;
        for (int y = 0; y < h; y++) {
            int rowOff = y * maskRow;
            for (int x = 0; x < w; x++) {
                // Non-zero alpha or luminance marks the region to erase
                byte a = maskSpan[rowOff + x * 4 + 3];
                byte r = maskSpan[rowOff + x * 4 + 2];
                if (a > 20 && r > 20) {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        if (maxX < minX || maxY < minY)
            return EnsureBgra8888(source);

        ct.ThrowIfCancellationRequested();

        // 2. Compute context crop square around the mask so large photos retain full sharpness outside the crop
        int boxW = maxX - minX + 1;
        int boxH = maxY - minY + 1;
        int side = Math.Max(512, (int)Math.Ceiling(Math.Max(boxW, boxH) * 2.2));
        side = Math.Min(side, Math.Max(w, h));
        int cropW = Math.Min(w, side);
        int cropH = Math.Min(h, side);
        int cx = (minX + maxX) / 2;
        int cy = (minY + maxY) / 2;
        int cropX = Math.Clamp(cx - cropW / 2, 0, Math.Max(0, w - cropW));
        int cropY = Math.Clamp(cy - cropH / 2, 0, Math.Max(0, h - cropH));

        using var srcBgra = EnsureBgra8888(source);
        using var cropImg = new SKBitmap(new SKImageInfo(512, 512, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var cropMask = new SKBitmap(new SKImageInfo(512, 512, SKColorType.Bgra8888, SKAlphaType.Premul));

        var srcRect = new SKRect(cropX, cropY, cropX + cropW, cropY + cropH);
        var dst512 = new SKRect(0, 0, 512, 512);
        using (var c = new SKCanvas(cropImg))
        using (var img = SKImage.FromBitmap(srcBgra)) {
            c.DrawImage(img, srcRect, dst512, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        using (var c = new SKCanvas(cropMask))
        using (var img = SKImage.FromBitmap(maskBgra)) {
            c.Clear(SKColors.Black);
            // Slightly dilate mask for cleaner edge removal
            using var dilatePaint = new SKPaint { ImageFilter = SKImageFilter.CreateDilate(2, 2) };
            c.DrawImage(img, srcRect, dst512, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), dilatePaint);
        }

        // 3. Prepare CHW float32 tensors: image [1,3,512,512] in [0,1], mask [1,1,512,512] in {0,1}
        const int S = 512;
        const int Plane = S * S;
        float[] imageTensor = new float[3 * Plane];
        float[] maskTensor = new float[Plane];
        var imgPixels = cropImg.GetPixelSpan();
        var mskPixels = cropMask.GetPixelSpan();
        int imgRow = cropImg.RowBytes;
        int mskRow = cropMask.RowBytes;

        for (int y = 0; y < S; y++) {
            int iOff = y * imgRow;
            int mOff = y * mskRow;
            int dstRow = y * S;
            for (int x = 0; x < S; x++) {
                int idx = dstRow + x;
                byte b = imgPixels[iOff + x * 4];
                byte g = imgPixels[iOff + x * 4 + 1];
                byte r = imgPixels[iOff + x * 4 + 2];
                imageTensor[idx] = r / 255f;
                imageTensor[Plane + idx] = g / 255f;
                imageTensor[2 * Plane + idx] = b / 255f;

                byte ma = mskPixels[mOff + x * 4 + 3];
                byte mr = mskPixels[mOff + x * 4 + 2];
                maskTensor[idx] = (ma > 20 && mr > 20) ? 1f : 0f;
            }
        }

        ct.ThrowIfCancellationRequested();

        // 4. Run ONNX inference
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        float[] outData;
        using (var session = new OnnxSession(runtimePath, modelPath, threads, gpu: false)) {
            float[][] outs = session.RunMulti(
                [
                    ("image", imageTensor, [1, 3, S, S]),
                    ("mask", maskTensor, [1, 1, S, S]),
                ],
                ["output"]);
            outData = outs[0];
        }

        ct.ThrowIfCancellationRequested();

        // Auto-detect output scale ([0,255] vs [0,1])
        float maxVal = 0f;
        for (int i = 0; i < Math.Min(outData.Length, 4096); i++) {
            if (outData[i] > maxVal) maxVal = outData[i];
        }
        float scaleFactor = maxVal <= 2.0f ? 255f : 1f;

        using var out512 = new SKBitmap(new SKImageInfo(S, S, SKColorType.Bgra8888, SKAlphaType.Premul));
        var outPixels = out512.GetPixelSpan();
        int outRow = out512.RowBytes;
        for (int y = 0; y < S; y++) {
            int dstOff = y * outRow;
            int srcRow = y * S;
            for (int x = 0; x < S; x++) {
                int idx = srcRow + x;
                byte r = ClampByte(outData[idx] * scaleFactor);
                byte g = ClampByte(outData[Plane + idx] * scaleFactor);
                byte b = ClampByte(outData[2 * Plane + idx] * scaleFactor);
                outPixels[dstOff + x * 4] = b;
                outPixels[dstOff + x * 4 + 1] = g;
                outPixels[dstOff + x * 4 + 2] = r;
                outPixels[dstOff + x * 4 + 3] = 255;
            }
        }

        // 5. Resize inpainted crop back to cropW x cropH and feather-blend onto full-resolution original
        using var inpaintedCrop = new SKBitmap(new SKImageInfo(cropW, cropH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(inpaintedCrop))
        using (var img = SKImage.FromBitmap(out512)) {
            c.DrawImage(img, new SKRect(0, 0, cropW, cropH), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        // Build feathered alpha mask in crop space
        using var featherMask = new SKBitmap(new SKImageInfo(cropW, cropH, SKColorType.Bgra8888, SKAlphaType.Premul));
        float blurSigma = Math.Clamp(Math.Max(cropW, cropH) / 180f, 1.5f, 6f);
        using (var c = new SKCanvas(featherMask))
        using (var img = SKImage.FromBitmap(maskBgra)) {
            c.Clear(SKColors.Transparent);
            using var blurPaint = new SKPaint {
                ImageFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma),
            };
            c.DrawImage(img, srcRect, new SKRect(0, 0, cropW, cropH), new SKSamplingOptions(SKFilterMode.Linear), blurPaint);
        }

        var finalResult = srcBgra.Copy();
        var resSpan = finalResult.GetPixelSpan();
        var inpSpan = inpaintedCrop.GetPixelSpan();
        var feaSpan = featherMask.GetPixelSpan();
        int resRow = finalResult.RowBytes;
        int inpRow = inpaintedCrop.RowBytes;
        int feaRow = featherMask.RowBytes;

        for (int y = 0; y < cropH; y++) {
            int rOff = (cropY + y) * resRow + cropX * 4;
            int iOff = y * inpRow;
            int fOff = y * feaRow;
            for (int x = 0; x < cropW; x++) {
                int p = x * 4;
                // Feather alpha comes from blurred mask's red channel * alpha
                float alpha = (feaSpan[fOff + p + 2] / 255f) * (feaSpan[fOff + p + 3] / 255f);
                if (alpha <= 0.002f) continue;
                if (alpha >= 0.998f) {
                    resSpan[rOff + p] = inpSpan[iOff + p];
                    resSpan[rOff + p + 1] = inpSpan[iOff + p + 1];
                    resSpan[rOff + p + 2] = inpSpan[iOff + p + 2];
                } else {
                    float inv = 1f - alpha;
                    resSpan[rOff + p] = ClampByte(resSpan[rOff + p] * inv + inpSpan[iOff + p] * alpha);
                    resSpan[rOff + p + 1] = ClampByte(resSpan[rOff + p + 1] * inv + inpSpan[iOff + p + 1] * alpha);
                    resSpan[rOff + p + 2] = ClampByte(resSpan[rOff + p + 2] * inv + inpSpan[iOff + p + 2] * alpha);
                }
            }
        }
        return finalResult;
    }

    static SKBitmap EnsureBgra8888(SKBitmap src) {
        if (src.ColorType == SKColorType.Bgra8888) return src.Copy();
        var copy = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(copy);
        c.DrawBitmap(src, 0, 0);
        return copy;
    }

    static byte ClampByte(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)MathF.Round(v);

    /// <summary>
    /// Reusable LaMa ONNX session for multi-frame video inpainting so the 200 MB model
    /// is loaded once per job instead of once per frame.
    /// </summary>
    public sealed class LamaInpainter : IDisposable {
        const int S = 512;
        const int Plane = S * S;

        readonly OnnxSession session;
        readonly float[] imageTensor = new float[3 * Plane];
        readonly float[] maskTensor = new float[Plane];
        bool disposed;

        public LamaInpainter(AppPaths paths, int threads = 0) {
            IoGuard.AssertOffUi();
            string modelPath = LamaModelPath(paths);
            if (!File.Exists(modelPath))
                throw new FileNotFoundException("LaMa ONNX model not found.", modelPath);
            string runtimePath = Path.Combine(FaceEngine.DefaultFolder, "onnxruntime.dll");
            if (!File.Exists(runtimePath))
                throw new FileNotFoundException("onnxruntime.dll not found.", runtimePath);
            int t = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
            session = new OnnxSession(runtimePath, modelPath, t, gpu: false);
        }

        /// <summary>
        /// Runs LaMa on an RGB24 context crop and a pre-built 512×512 binary mask,
        /// returning the inpainted RGB24 pixels resized back to <paramref name="cropW"/>×<paramref name="cropH"/>.
        /// </summary>
        public void InpaintCropRgb24(
            ReadOnlySpan<byte> srcRgb24,
            int cropW,
            int cropH,
            ReadOnlySpan<float> mask512,
            Span<byte> dstRgb24) {
            if (disposed) throw new ObjectDisposedException(nameof(LamaInpainter));

            // Bilinearly sample srcRgb24 into 512×512 CHW float tensor
            float sxStep = cropW / (float)S;
            float syStep = cropH / (float)S;
            for (int y = 0; y < S; y++) {
                float fy = (y + 0.5f) * syStep - 0.5f;
                int y0 = Math.Clamp((int)MathF.Floor(fy), 0, cropH - 1);
                int y1 = Math.Min(y0 + 1, cropH - 1);
                float wy = Math.Clamp(fy - y0, 0f, 1f);
                float iwy = 1f - wy;
                int row0 = y0 * cropW * 3;
                int row1 = y1 * cropW * 3;
                int dstRow = y * S;

                for (int x = 0; x < S; x++) {
                    float fx = (x + 0.5f) * sxStep - 0.5f;
                    int x0 = Math.Clamp((int)MathF.Floor(fx), 0, cropW - 1);
                    int x1 = Math.Min(x0 + 1, cropW - 1);
                    float wx = Math.Clamp(fx - x0, 0f, 1f);
                    float iwx = 1f - wx;

                    int p00 = row0 + x0 * 3, p10 = row0 + x1 * 3;
                    int p01 = row1 + x0 * 3, p11 = row1 + x1 * 3;
                    float w00 = iwx * iwy, w10 = wx * iwy, w01 = iwx * wy, w11 = wx * wy;

                    int idx = dstRow + x;
                    imageTensor[idx] = (srcRgb24[p00] * w00 + srcRgb24[p10] * w10 + srcRgb24[p01] * w01 + srcRgb24[p11] * w11) / 255f;
                    imageTensor[Plane + idx] = (srcRgb24[p00 + 1] * w00 + srcRgb24[p10 + 1] * w10 + srcRgb24[p01 + 1] * w01 + srcRgb24[p11 + 1] * w11) / 255f;
                    imageTensor[2 * Plane + idx] = (srcRgb24[p00 + 2] * w00 + srcRgb24[p10 + 2] * w10 + srcRgb24[p01 + 2] * w01 + srcRgb24[p11 + 2] * w11) / 255f;
                }
            }

            mask512.Slice(0, Plane).CopyTo(maskTensor);

            float[][] outs = session.RunMulti(
                [
                    ("image", imageTensor, [1, 3, S, S]),
                    ("mask", maskTensor, [1, 1, S, S]),
                ],
                ["output"]);
            float[] outData = outs[0];

            float maxVal = 0f;
            for (int i = 0; i < Math.Min(outData.Length, 4096); i++) {
                if (outData[i] > maxVal) maxVal = outData[i];
            }
            float scaleFactor = maxVal <= 2.0f ? 255f : 1f;

            // Bilinearly resample 512×512 output back to cropW×cropH RGB24
            float oxStep = S / (float)cropW;
            float oyStep = S / (float)cropH;
            for (int y = 0; y < cropH; y++) {
                float fy = (y + 0.5f) * oyStep - 0.5f;
                int y0 = Math.Clamp((int)MathF.Floor(fy), 0, S - 1);
                int y1 = Math.Min(y0 + 1, S - 1);
                float wy = Math.Clamp(fy - y0, 0f, 1f);
                float iwy = 1f - wy;
                int r0 = y0 * S, r1 = y1 * S;
                int dRow = y * cropW * 3;

                for (int x = 0; x < cropW; x++) {
                    float fx = (x + 0.5f) * oxStep - 0.5f;
                    int x0 = Math.Clamp((int)MathF.Floor(fx), 0, S - 1);
                    int x1 = Math.Min(x0 + 1, S - 1);
                    float wx = Math.Clamp(fx - x0, 0f, 1f);
                    float iwx = 1f - wx;

                    int i00 = r0 + x0, i10 = r0 + x1, i01 = r1 + x0, i11 = r1 + x1;
                    float w00 = iwx * iwy, w10 = wx * iwy, w01 = iwx * wy, w11 = wx * wy;

                    float r = (outData[i00] * w00 + outData[i10] * w10 + outData[i01] * w01 + outData[i11] * w11) * scaleFactor;
                    float g = (outData[Plane + i00] * w00 + outData[Plane + i10] * w10 + outData[Plane + i01] * w01 + outData[Plane + i11] * w11) * scaleFactor;
                    float b = (outData[2 * Plane + i00] * w00 + outData[2 * Plane + i10] * w10 + outData[2 * Plane + i01] * w01 + outData[2 * Plane + i11] * w11) * scaleFactor;

                    int dp = dRow + x * 3;
                    dstRgb24[dp] = ClampByte(r);
                    dstRgb24[dp + 1] = ClampByte(g);
                    dstRgb24[dp + 2] = ClampByte(b);
                }
            }
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            session.Dispose();
        }
    }
}
