using System.Buffers;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GanJik.Core;

namespace GanJik.Windows;

public sealed record ImageEditApiConfig(
    string SelectedMode,
    string EffectiveProvider,
    string ApiKey,
    string UpscaleModel,
    string EraseModel) {
    public bool CanUpscale => EffectiveProvider is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate
        && !string.IsNullOrWhiteSpace(ApiKey);

    public bool CanErase => EffectiveProvider is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate
        or AppSettings.AiOpenAi or AppSettings.AiGemini
        && !string.IsNullOrWhiteSpace(ApiKey);

    public bool CanVideoErase => EffectiveProvider is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate
        && !string.IsNullOrWhiteSpace(ApiKey);

    public bool CanVideoUpscale => EffectiveProvider is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate
        && !string.IsNullOrWhiteSpace(ApiKey);

    public string ProviderDisplayName => EffectiveProvider switch {
        AppSettings.ImgEditFal => "fal.ai",
        AppSettings.ImgEditReplicate => "Replicate",
        AppSettings.AiOpenAi => "OpenAI",
        AppSettings.AiGemini => "Gemini",
        _ => "",
    };
}

public sealed record ImageEditApiResult(bool Ok, byte[] ImageBytes, string Error) {
    public static ImageEditApiResult Success(byte[] bytes) => new(true, bytes, "");
    public static ImageEditApiResult Fail(string error) => new(false, [], error);
}

/// <summary>
/// Native AOT-safe HTTP client for optional external photo AI editing APIs
/// (OpenAI Images Edits, Gemini image editing, fal.ai, Replicate).
/// Uses Utf8JsonWriter and JsonDocument exclusively with zero reflection.
/// </summary>
public static class ImageEditApiClient {
    static readonly HttpClient Http = new(new SocketsHttpHandler {
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(20),
    }) {
        Timeout = TimeSpan.FromMinutes(4),
    };

    static readonly HttpClient VideoHttp = new(new SocketsHttpHandler {
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(30),
    }) {
        Timeout = TimeSpan.FromMinutes(10),
    };

    public static string LoadKey(AppPaths? paths, string provider) {
        if (paths == null || provider == AppSettings.ImgEditOff) return "";
        if (provider is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate)
            return AiSecretStore.LoadKey(paths.ImageEditKeyFileFor(provider));
        return AiClient.LoadKey(paths, provider);
    }

    public static bool HasKey(AppPaths? paths, string provider) => LoadKey(paths, provider).Length > 0;

    public static bool SaveKey(AppPaths? paths, string provider, string key) {
        if (paths == null) return false;
        return AiSecretStore.SaveKey(paths.ImageEditKeyFileFor(provider), key);
    }

    public static void ClearKey(AppPaths? paths, string provider) {
        if (paths == null) return;
        AiSecretStore.ClearKey(paths.ImageEditKeyFileFor(provider));
    }

    /// <summary>Resolves the active photo AI editing API configuration from current settings and DPAPI keys.</summary>
    public static ImageEditApiConfig ResolveConfig(SettingsSnapshot settings, AppPaths? paths) {
        string mode = settings.Get(AppSettings.ImgEditProvider);
        string effective = AppSettings.ImgEditOff;
        string key = "";

        if (mode == AppSettings.ImgEditReuse) {
            // Prefer the general AI provider if it is OpenAI or Gemini; otherwise pick whichever has a saved key.
            string general = settings.Get(AppSettings.AiProvider);
            if (general is AppSettings.AiOpenAi or AppSettings.AiGemini && AiClient.HasKey(paths, general)) {
                effective = general;
                key = AiClient.LoadKey(paths, general);
            } else if (AiClient.HasKey(paths, AppSettings.AiOpenAi)) {
                effective = AppSettings.AiOpenAi;
                key = AiClient.LoadKey(paths, AppSettings.AiOpenAi);
            } else if (AiClient.HasKey(paths, AppSettings.AiGemini)) {
                effective = AppSettings.AiGemini;
                key = AiClient.LoadKey(paths, AppSettings.AiGemini);
            }
        } else if (mode is AppSettings.ImgEditFal or AppSettings.ImgEditReplicate) {
            effective = mode;
            key = LoadKey(paths, mode);
        }

        string upscale = settings.Get(AppSettings.ImgEditUpscaleModel).Trim();
        if (upscale.Length == 0) upscale = AppSettings.DefaultImgEditUpscaleModelFor(effective);

        string erase = settings.Get(AppSettings.ImgEditEraseModel).Trim();
        if (erase.Length == 0) erase = AppSettings.DefaultImgEditEraseModelFor(effective);

        return new ImageEditApiConfig(mode, effective, key, upscale, erase);
    }

    /// <summary>Verifies API key validity for fal.ai, Replicate, OpenAI, or Gemini without incurring inference cost.</summary>
    public static async Task<(bool Ok, string Message)> TestConnectionAsync(ImageEditApiConfig cfg, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(cfg.ApiKey) || cfg.EffectiveProvider == AppSettings.ImgEditOff)
            return (false, PhotoAiTexts.TestConnFail.Format(AiConnectTexts.KeyMissing.Now));

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(15));
        try {
            switch (cfg.EffectiveProvider) {
                case AppSettings.ImgEditFal: {
                    using var req = new HttpRequestMessage(HttpMethod.Get,
                        "https://queue.fal.run/fal-ai/esrgan/requests/00000000-0000-0000-0000-000000000000/status");
                    req.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);
                    using var resp = await Http.SendAsync(req, linked.Token).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    string body = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                    if (code is 200 or 400 or 404 or 422)
                        return (true, PhotoAiTexts.TestConnOk.Format("fal.ai"));
                    return (false, PhotoAiTexts.TestConnFail.Format(ExtractApiError(body, code)));
                }
                case AppSettings.ImgEditReplicate: {
                    using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.replicate.com/v1/account");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
                    using var resp = await Http.SendAsync(req, linked.Token).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    string body = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                        return (true, PhotoAiTexts.TestConnOk.Format("Replicate"));
                    return (false, PhotoAiTexts.TestConnFail.Format(ExtractApiError(body, code)));
                }
                case AppSettings.AiOpenAi: {
                    using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
                    using var resp = await Http.SendAsync(req, linked.Token).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    string body = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                        return (true, PhotoAiTexts.TestConnOk.Format("OpenAI"));
                    return (false, PhotoAiTexts.TestConnFail.Format(ExtractApiError(body, code)));
                }
                case AppSettings.AiGemini: {
                    using var req = new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1");
                    req.Headers.Add("x-goog-api-key", cfg.ApiKey);
                    using var resp = await Http.SendAsync(req, linked.Token).ConfigureAwait(false);
                    int code = (int)resp.StatusCode;
                    string body = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                        return (true, PhotoAiTexts.TestConnOk.Format("Gemini"));
                    return (false, PhotoAiTexts.TestConnFail.Format(ExtractApiError(body, code)));
                }
                default:
                    return (false, PhotoAiTexts.TestConnFail.Format("Unsupported provider"));
            }
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            return (false, PhotoAiTexts.TestConnFail.Format("Timeout"));
        } catch (OperationCanceledException) {
            return (false, PhotoAiTexts.Cancelled.Now);
        } catch (Exception ex) {
            return (false, PhotoAiTexts.TestConnFail.Format(ex.Message));
        }
    }

    public static string EstimateCost(ImageEditApiConfig cfg, bool isUpscale) {
        if (isUpscale) {
            return cfg.EffectiveProvider switch {
                AppSettings.ImgEditFal => L.P("약 7–15원 ($0.005–$0.01)", "~$0.005–$0.01"),
                AppSettings.ImgEditReplicate => L.P("약 7–15원 ($0.005–$0.01)", "~$0.005–$0.01"),
                _ => L.P("약 15원 ($0.01)", "~$0.01"),
            };
        }
        return cfg.EffectiveProvider switch {
            AppSettings.ImgEditFal => L.P("약 15–55원 ($0.01–$0.04)", "~$0.01–$0.04"),
            AppSettings.ImgEditReplicate => L.P("약 15–40원 ($0.01–$0.03)", "~$0.01–$0.03"),
            AppSettings.AiOpenAi => L.P("약 40–60원 ($0.03–$0.04)", "~$0.03–$0.04"),
            AppSettings.AiGemini => L.P("약 40–55원 ($0.03–$0.04)", "~$0.03–$0.04"),
            _ => L.P("약 30–60원 ($0.02–$0.04)", "~$0.02–$0.04"),
        };
    }

    /// <summary>Estimates the approximate cost for external video inpainting API based on clip duration in seconds.</summary>
    public static string EstimateVideoCost(ImageEditApiConfig cfg, double durationSeconds) {
        double sec = Math.Max(1.0, durationSeconds);
        double minUsd = sec * (cfg.EffectiveProvider == AppSettings.ImgEditReplicate ? 0.05 : 0.06);
        double maxUsd = sec * (cfg.EffectiveProvider == AppSettings.ImgEditReplicate ? 0.14 : 0.16);
        int minKrw = Math.Max(50, (int)Math.Round(minUsd * 1400 / 10.0) * 10);
        int maxKrw = Math.Max(minKrw + 50, (int)Math.Round(maxUsd * 1400 / 10.0) * 10);
        string usd = $"${minUsd.ToString("0.00", CultureInfo.InvariantCulture)}–${maxUsd.ToString("0.00", CultureInfo.InvariantCulture)}";
        return L.PF("약 {0}–{1}원 ({2})", "~{2}",
            minKrw.ToString("N0", CultureInfo.InvariantCulture),
            maxKrw.ToString("N0", CultureInfo.InvariantCulture),
            usd);
    }

    /// <summary>Estimates the approximate cost for external video upscaling API based on clip duration and scale.</summary>
    public static string EstimateVideoUpscaleCost(ImageEditApiConfig cfg, double durationSeconds, int scale) {
        double sec = Math.Max(1.0, durationSeconds);
        double scaleMult = scale >= 4 ? 1.5 : 1.0;
        double minUsd = sec * (cfg.EffectiveProvider == AppSettings.ImgEditReplicate ? 0.03 : 0.04) * scaleMult;
        double maxUsd = sec * (cfg.EffectiveProvider == AppSettings.ImgEditReplicate ? 0.10 : 0.12) * scaleMult;
        int minKrw = Math.Max(40, (int)Math.Round(minUsd * 1400 / 10.0) * 10);
        int maxKrw = Math.Max(minKrw + 40, (int)Math.Round(maxUsd * 1400 / 10.0) * 10);
        string usd = $"${minUsd.ToString("0.00", CultureInfo.InvariantCulture)}–${maxUsd.ToString("0.00", CultureInfo.InvariantCulture)}";
        return L.PF("약 {0}–{1}원 ({2})", "~{2}",
            minKrw.ToString("N0", CultureInfo.InvariantCulture),
            maxKrw.ToString("N0", CultureInfo.InvariantCulture),
            usd);
    }

    /// <summary>Upscales a short video clip via fal.ai or Replicate video upscaling API.</summary>
    public static async Task<ImageEditApiResult> UpscaleVideoAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        int scale,
        Action<double>? progress,
        CancellationToken ct) {
        if (!cfg.CanVideoUpscale)
            return ImageEditApiResult.Fail(L.P(
                "동영상 외부 AI 업스케일링은 fal.ai 또는 Replicate API 키가 필요해요.",
                "External video AI upscaling requires a fal.ai or Replicate API key."));

        scale = scale >= 4 ? 4 : 2;
        try {
            return cfg.EffectiveProvider switch {
                AppSettings.ImgEditFal => await UpscaleVideoFalAsync(cfg, videoMp4Bytes, scale, progress, ct).ConfigureAwait(false),
                AppSettings.ImgEditReplicate => await UpscaleVideoReplicateAsync(cfg, videoMp4Bytes, scale, progress, ct).ConfigureAwait(false),
                _ => ImageEditApiResult.Fail(L.P("선택한 제공자는 동영상 AI 업스케일링을 지원하지 않아요.", "The selected provider does not support video AI upscaling.")),
            };
        } catch (OperationCanceledException) {
            return ImageEditApiResult.Fail(PhotoAiTexts.Cancelled.Now);
        } catch (Exception ex) {
            return ImageEditApiResult.Fail(ex.Message);
        }
    }

    /// <summary>Erases masked regions from a short video clip via fal.ai or Replicate (e.g. ProPainter).</summary>
    public static async Task<ImageEditApiResult> EraseVideoAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        byte[] maskWhiteOnBlackPng,
        Action<double>? progress,
        CancellationToken ct) {
        if (!cfg.CanVideoErase)
            return ImageEditApiResult.Fail(L.P(
                "동영상 외부 AI 지우기는 fal.ai 또는 Replicate API 키가 필요해요.",
                "External video AI erasing requires a fal.ai or Replicate API key."));

        try {
            return cfg.EffectiveProvider switch {
                AppSettings.ImgEditFal => await EraseVideoFalAsync(cfg, videoMp4Bytes, maskWhiteOnBlackPng, progress, ct).ConfigureAwait(false),
                AppSettings.ImgEditReplicate => await EraseVideoReplicateAsync(cfg, videoMp4Bytes, maskWhiteOnBlackPng, progress, ct).ConfigureAwait(false),
                _ => ImageEditApiResult.Fail(L.P("선택한 제공자는 동영상 AI 지우기를 지원하지 않아요.", "The selected provider does not support video AI erasing.")),
            };
        } catch (OperationCanceledException) {
            return ImageEditApiResult.Fail(PhotoAiTexts.Cancelled.Now);
        } catch (Exception ex) {
            return ImageEditApiResult.Fail(ex.Message);
        }
    }

    /// <summary>Upscales a photo via fal.ai or Replicate Real-ESRGAN API.</summary>
    public static async Task<ImageEditApiResult> UpscaleAsync(
        ImageEditApiConfig cfg,
        byte[] imagePng,
        int scale,
        CancellationToken ct) {
        if (!cfg.CanUpscale)
            return ImageEditApiResult.Fail(L.P("외부 업스케일 API(fal.ai 또는 Replicate) 키가 설정되어 있지 않아요.", "External upscale API (fal.ai or Replicate) key is not configured."));

        try {
            return cfg.EffectiveProvider switch {
                AppSettings.ImgEditFal => await UpscaleFalAsync(cfg, imagePng, scale, ct).ConfigureAwait(false),
                AppSettings.ImgEditReplicate => await UpscaleReplicateAsync(cfg, imagePng, scale, ct).ConfigureAwait(false),
                _ => ImageEditApiResult.Fail(L.P("선택한 제공자는 업스케일 API를 지원하지 않아요.", "The selected provider does not support upscaling.")),
            };
        } catch (OperationCanceledException) {
            return ImageEditApiResult.Fail(PhotoAiTexts.Cancelled.Now);
        } catch (Exception ex) {
            return ImageEditApiResult.Fail(ex.Message);
        }
    }

    /// <summary>Erases masked regions from a photo via OpenAI, Gemini, fal.ai, or Replicate.</summary>
    /// <param name="maskWhiteOnBlackPng">White pixels = erase, black pixels = keep.</param>
    /// <param name="openAiAlphaMaskPng">Transparent pixels (alpha=0) = erase, opaque pixels = keep (for OpenAI Images Edits).</param>
    public static async Task<ImageEditApiResult> EraseAsync(
        ImageEditApiConfig cfg,
        byte[] imagePng,
        byte[] maskWhiteOnBlackPng,
        byte[] openAiAlphaMaskPng,
        CancellationToken ct) {
        if (!cfg.CanErase)
            return ImageEditApiResult.Fail(L.P("외부 AI 지우기 API 키가 설정되어 있지 않아요.", "External AI erase API key is not configured."));

        try {
            return cfg.EffectiveProvider switch {
                AppSettings.AiOpenAi => await EraseOpenAiAsync(cfg, imagePng, openAiAlphaMaskPng, ct).ConfigureAwait(false),
                AppSettings.AiGemini => await EraseGeminiAsync(cfg, imagePng, maskWhiteOnBlackPng, ct).ConfigureAwait(false),
                AppSettings.ImgEditFal => await EraseFalAsync(cfg, imagePng, maskWhiteOnBlackPng, ct).ConfigureAwait(false),
                AppSettings.ImgEditReplicate => await EraseReplicateAsync(cfg, imagePng, maskWhiteOnBlackPng, ct).ConfigureAwait(false),
                _ => ImageEditApiResult.Fail(L.P("지원하지 않는 제공자예요.", "Unsupported provider.")),
            };
        } catch (OperationCanceledException) {
            return ImageEditApiResult.Fail(PhotoAiTexts.Cancelled.Now);
        } catch (Exception ex) {
            return ImageEditApiResult.Fail(ex.Message);
        }
    }

    // ───────── OpenAI Images Edits (gpt-image-1) ─────────

    static async Task<ImageEditApiResult> EraseOpenAiAsync(ImageEditApiConfig cfg, byte[] imagePng, byte[] alphaMaskPng, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.EraseModel) ? "gpt-image-1" : cfg.EraseModel;
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("Remove the text, watermark, or object in the masked area seamlessly and reconstruct the natural background. Keep everything outside the mask unchanged."), "prompt");
        var imgContent = new ByteArrayContent(imagePng);
        imgContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(imgContent, "image", "image.png");
        var maskContent = new ByteArrayContent(alphaMaskPng);
        maskContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(maskContent, "mask", "mask.png");

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/images/edits") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0) {
            var first = data[0];
            if (first.TryGetProperty("b64_json", out var b64) && b64.ValueKind == JsonValueKind.String) {
                return ImageEditApiResult.Success(Convert.FromBase64String(b64.GetString()!));
            }
            if (first.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String) {
                return await DownloadImageBytesAsync(url.GetString()!, ct).ConfigureAwait(false);
            }
        }
        return ImageEditApiResult.Fail(L.P("OpenAI 응답에서 결과 이미지를 찾지 못했어요.", "No output image found in OpenAI response."));
    }

    // ───────── Gemini Image Editing ─────────

    static async Task<ImageEditApiResult> EraseGeminiAsync(ImageEditApiConfig cfg, byte[] imagePng, byte[] maskPng, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.EraseModel) ? "gemini-2.5-flash-image" : cfg.EraseModel;
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WritePropertyName("contents");
            w.WriteStartArray();
            w.WriteStartObject();
            w.WritePropertyName("parts");
            w.WriteStartArray();

            w.WriteStartObject();
            w.WriteString("text", "Image 1 is the original photo. Image 2 is a binary mask where white regions indicate text, watermarks, or objects to remove and black regions must stay unchanged. Return only the edited photo with the white-masked areas cleanly removed and naturally filled in.");
            w.WriteEndObject();

            w.WriteStartObject();
            w.WritePropertyName("inlineData");
            w.WriteStartObject();
            w.WriteString("mimeType", "image/png");
            w.WriteString("data", Convert.ToBase64String(imagePng));
            w.WriteEndObject();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WritePropertyName("inlineData");
            w.WriteStartObject();
            w.WriteString("mimeType", "image/png");
            w.WriteString("data", Convert.ToBase64String(maskPng));
            w.WriteEndObject();
            w.WriteEndObject();

            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WritePropertyName("generationConfig");
            w.WriteStartObject();
            w.WritePropertyName("responseModalities");
            w.WriteStartArray();
            w.WriteStringValue("IMAGE");
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new ByteArrayContent(buf.WrittenMemory.ToArray()),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Add("x-goog-api-key", cfg.ApiKey);

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.ValueKind == JsonValueKind.Array) {
            foreach (var cand in cands.EnumerateArray()) {
                if (cand.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array) {
                    foreach (var p in parts.EnumerateArray()) {
                        if (p.TryGetProperty("inlineData", out var inline) && inline.TryGetProperty("data", out var b64) && b64.ValueKind == JsonValueKind.String) {
                            return ImageEditApiResult.Success(Convert.FromBase64String(b64.GetString()!));
                        }
                    }
                }
            }
        }
        return ImageEditApiResult.Fail(L.P("Gemini 응답에서 결과 이미지를 찾지 못했어요.", "No output image found in Gemini response."));
    }

    // ───────── fal.ai (Upscale & Erase) ─────────

    static async Task<ImageEditApiResult> UpscaleFalAsync(ImageEditApiConfig cfg, byte[] imagePng, int scale, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.UpscaleModel) ? "fal-ai/esrgan" : cfg.UpscaleModel.TrimStart('/');
        string url = "https://fal.run/" + model;
        string dataUri = "data:image/png;base64," + Convert.ToBase64String(imagePng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WriteString("image_url", dataUri);
            w.WriteNumber("scale", scale == 2 ? 2 : 4);
            w.WriteEndObject();
        }
        return await SendFalRequestAsync(url, cfg.ApiKey, buf.WrittenMemory.ToArray(), ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> EraseFalAsync(ImageEditApiConfig cfg, byte[] imagePng, byte[] maskPng, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.EraseModel) ? "fal-ai/bria/eraser" : cfg.EraseModel.TrimStart('/');
        string url = "https://fal.run/" + model;
        string imgUri = "data:image/png;base64," + Convert.ToBase64String(imagePng);
        string maskUri = "data:image/png;base64," + Convert.ToBase64String(maskPng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WriteString("image_url", imgUri);
            w.WriteString("mask_url", maskUri);
            w.WriteEndObject();
        }
        return await SendFalRequestAsync(url, cfg.ApiKey, buf.WrittenMemory.ToArray(), ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> SendFalRequestAsync(string url, string apiKey, byte[] jsonBytes, CancellationToken ct) {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new ByteArrayContent(jsonBytes),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.TryAddWithoutValidation("Authorization", "Key " + apiKey);

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        using var doc = JsonDocument.Parse(body);
        string? outUrl = FindFirstImageUrl(doc.RootElement);
        if (string.IsNullOrEmpty(outUrl))
            return ImageEditApiResult.Fail(L.P("fal.ai 응답에서 결과 이미지 주소를 찾지 못했어요.", "No output image URL found in fal.ai response."));
        return await DownloadImageBytesAsync(outUrl, ct).ConfigureAwait(false);
    }

    // ───────── Replicate (Upscale & Erase) ─────────

    static async Task<ImageEditApiResult> UpscaleReplicateAsync(ImageEditApiConfig cfg, byte[] imagePng, int scale, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.UpscaleModel) ? "nightmareai/real-esrgan" : cfg.UpscaleModel.Trim('/');
        string dataUri = "data:image/png;base64," + Convert.ToBase64String(imagePng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WritePropertyName("input");
            w.WriteStartObject();
            w.WriteString("image", dataUri);
            w.WriteNumber("scale", scale == 2 ? 2 : 4);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return await RunReplicatePredictionAsync(model, cfg.ApiKey, buf.WrittenMemory.ToArray(), ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> EraseReplicateAsync(ImageEditApiConfig cfg, byte[] imagePng, byte[] maskPng, CancellationToken ct) {
        string model = string.IsNullOrWhiteSpace(cfg.EraseModel) ? "allenhooo/lama" : cfg.EraseModel.Trim('/');
        string imgUri = "data:image/png;base64," + Convert.ToBase64String(imagePng);
        string maskUri = "data:image/png;base64," + Convert.ToBase64String(maskPng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WritePropertyName("input");
            w.WriteStartObject();
            w.WriteString("image", imgUri);
            w.WriteString("mask", maskUri);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return await RunReplicatePredictionAsync(model, cfg.ApiKey, buf.WrittenMemory.ToArray(), ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> RunReplicatePredictionAsync(string modelSlug, string apiKey, byte[] jsonBytes, CancellationToken ct) {
        string url = $"https://api.replicate.com/v1/models/{modelSlug}/predictions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new ByteArrayContent(jsonBytes),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        req.Headers.TryAddWithoutValidation("Prefer", "wait=60");

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        string? pollUrl = null;
        string? status = null;
        string? outputUrl = null;
        string? errorMsg = null;

        void ParsePrediction(string json) {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            errorMsg = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() : null;
            if (root.TryGetProperty("urls", out var urls) && urls.TryGetProperty("get", out var g))
                pollUrl = g.GetString();
            if (root.TryGetProperty("output", out var output))
                outputUrl = FindFirstImageUrl(output);
        }

        ParsePrediction(body);
        int polls = 0;
        while (status is "starting" or "processing" && !string.IsNullOrEmpty(pollUrl) && polls < 45) {
            polls++;
            await Task.Delay(2000, ct).ConfigureAwait(false);
            using var pollReq = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            pollReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var pollResp = await Http.SendAsync(pollReq, ct).ConfigureAwait(false);
            string pollBody = await pollResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!pollResp.IsSuccessStatusCode)
                return ImageEditApiResult.Fail(ExtractApiError(pollBody, (int)pollResp.StatusCode));
            ParsePrediction(pollBody);
        }

        if (status != "succeeded")
            return ImageEditApiResult.Fail(string.IsNullOrWhiteSpace(errorMsg) ? $"Replicate status: {status ?? "unknown"}" : errorMsg);
        if (string.IsNullOrEmpty(outputUrl))
            return ImageEditApiResult.Fail(L.P("Replicate 응답에서 결과 이미지를 찾지 못했어요.", "No output image URL found in Replicate response."));
        return await DownloadImageBytesAsync(outputUrl, ct).ConfigureAwait(false);
    }

    // ───────── Video Inpainting (fal.ai Queue & Replicate ProPainter) ─────────

    static async Task<ImageEditApiResult> EraseVideoFalAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        byte[] maskPng,
        Action<double>? progress,
        CancellationToken ct) {
        const string model = "fal-ai/propainter";
        string videoUri = "data:video/mp4;base64," + Convert.ToBase64String(videoMp4Bytes);
        string maskUri = "data:image/png;base64," + Convert.ToBase64String(maskPng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WriteString("video_url", videoUri);
            w.WriteString("mask_url", maskUri);
            w.WriteEndObject();
        }

        progress?.Invoke(0.15);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://queue.fal.run/" + model) {
            Content = new ByteArrayContent(buf.WrittenMemory.ToArray()),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);

        using var resp = await VideoHttp.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        string? statusUrl = null;
        string? responseUrl = null;
        string? directUrl = null;
        using (var doc = JsonDocument.Parse(body)) {
            var root = doc.RootElement;
            if (root.TryGetProperty("status_url", out var su) && su.ValueKind == JsonValueKind.String) statusUrl = su.GetString();
            if (root.TryGetProperty("response_url", out var ru) && ru.ValueKind == JsonValueKind.String) responseUrl = ru.GetString();
            directUrl = FindFirstMediaUrl(root);
        }

        if (!string.IsNullOrEmpty(directUrl) && string.IsNullOrEmpty(statusUrl)) {
            progress?.Invoke(0.90);
            return await DownloadMediaBytesAsync(directUrl, ct).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(statusUrl) || string.IsNullOrEmpty(responseUrl))
            return ImageEditApiResult.Fail(L.P("fal.ai 동영상 작업 상태를 받지 못했어요.", "Did not receive fal.ai video queue status URL."));

        for (int poll = 0; poll < 150; poll++) {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(2000, ct).ConfigureAwait(false);
            progress?.Invoke(Math.Min(0.85, 0.20 + poll * 0.01));

            using var sReq = new HttpRequestMessage(HttpMethod.Get, statusUrl);
            sReq.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);
            using var sResp = await VideoHttp.SendAsync(sReq, ct).ConfigureAwait(false);
            string sBody = await sResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!sResp.IsSuccessStatusCode)
                return ImageEditApiResult.Fail(ExtractApiError(sBody, (int)sResp.StatusCode));

            string? st = null;
            using (var sDoc = JsonDocument.Parse(sBody)) {
                if (sDoc.RootElement.TryGetProperty("status", out var sp) && sp.ValueKind == JsonValueKind.String)
                    st = sp.GetString();
            }
            if (string.Equals(st, "COMPLETED", StringComparison.OrdinalIgnoreCase)) break;
            if (string.Equals(st, "FAILED", StringComparison.OrdinalIgnoreCase))
                return ImageEditApiResult.Fail(ExtractApiError(sBody, 500));
        }

        using var fReq = new HttpRequestMessage(HttpMethod.Get, responseUrl);
        fReq.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);
        using var fResp = await VideoHttp.SendAsync(fReq, ct).ConfigureAwait(false);
        string fBody = await fResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!fResp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(fBody, (int)fResp.StatusCode));

        string? outUrl = null;
        using (var fDoc = JsonDocument.Parse(fBody)) {
            outUrl = FindFirstMediaUrl(fDoc.RootElement);
        }
        if (string.IsNullOrEmpty(outUrl))
            return ImageEditApiResult.Fail(L.P("fal.ai 응답에서 결과 동영상 주소를 찾지 못했어요.", "No output video URL found in fal.ai response."));
        progress?.Invoke(0.92);
        return await DownloadMediaBytesAsync(outUrl, ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> EraseVideoReplicateAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        byte[] maskPng,
        Action<double>? progress,
        CancellationToken ct) {
        const string model = "sczhou/propainter";
        string videoUri = "data:video/mp4;base64," + Convert.ToBase64String(videoMp4Bytes);
        string maskUri = "data:image/png;base64," + Convert.ToBase64String(maskPng);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WritePropertyName("input");
            w.WriteStartObject();
            w.WriteString("video", videoUri);
            w.WriteString("mask", maskUri);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        progress?.Invoke(0.15);
        string url = $"https://api.replicate.com/v1/models/{model}/predictions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new ByteArrayContent(buf.WrittenMemory.ToArray()),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        req.Headers.TryAddWithoutValidation("Prefer", "wait=60");

        using var resp = await VideoHttp.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        string? pollUrl = null;
        string? status = null;
        string? outputUrl = null;
        string? errorMsg = null;

        void Parse(string json) {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            errorMsg = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() : null;
            if (root.TryGetProperty("urls", out var urls) && urls.TryGetProperty("get", out var g))
                pollUrl = g.GetString();
            if (root.TryGetProperty("output", out var output))
                outputUrl = FindFirstMediaUrl(output);
        }

        Parse(body);
        int polls = 0;
        while (status is "starting" or "processing" && !string.IsNullOrEmpty(pollUrl) && polls < 150) {
            polls++;
            await Task.Delay(2000, ct).ConfigureAwait(false);
            progress?.Invoke(Math.Min(0.88, 0.25 + polls * 0.01));
            using var pollReq = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            pollReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
            using var pollResp = await VideoHttp.SendAsync(pollReq, ct).ConfigureAwait(false);
            string pollBody = await pollResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!pollResp.IsSuccessStatusCode)
                return ImageEditApiResult.Fail(ExtractApiError(pollBody, (int)pollResp.StatusCode));
            Parse(pollBody);
        }

        if (status != "succeeded")
            return ImageEditApiResult.Fail(string.IsNullOrWhiteSpace(errorMsg) ? $"Replicate status: {status ?? "unknown"}" : errorMsg);
        if (string.IsNullOrEmpty(outputUrl))
            return ImageEditApiResult.Fail(L.P("Replicate 응답에서 결과 동영상 주소를 찾지 못했어요.", "No output video URL found in Replicate response."));
        progress?.Invoke(0.92);
        return await DownloadMediaBytesAsync(outputUrl, ct).ConfigureAwait(false);
    }

    // ───────── Video Upscaling (fal.ai Queue & Replicate) ─────────

    static async Task<ImageEditApiResult> UpscaleVideoFalAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        int scale,
        Action<double>? progress,
        CancellationToken ct) {
        const string model = "fal-ai/video-upscaler";
        string videoUri = "data:video/mp4;base64," + Convert.ToBase64String(videoMp4Bytes);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WriteString("video_url", videoUri);
            w.WriteNumber("scale", scale);
            w.WriteEndObject();
        }

        progress?.Invoke(0.15);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://queue.fal.run/" + model) {
            Content = new ByteArrayContent(buf.WrittenMemory.ToArray()),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);

        using var resp = await VideoHttp.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        string? statusUrl = null;
        string? responseUrl = null;
        string? directUrl = null;
        using (var doc = JsonDocument.Parse(body)) {
            var root = doc.RootElement;
            if (root.TryGetProperty("status_url", out var su) && su.ValueKind == JsonValueKind.String) statusUrl = su.GetString();
            if (root.TryGetProperty("response_url", out var ru) && ru.ValueKind == JsonValueKind.String) responseUrl = ru.GetString();
            directUrl = FindFirstMediaUrl(root);
        }

        if (!string.IsNullOrEmpty(directUrl) && string.IsNullOrEmpty(statusUrl)) {
            progress?.Invoke(0.90);
            return await DownloadMediaBytesAsync(directUrl, ct).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(statusUrl) || string.IsNullOrEmpty(responseUrl))
            return ImageEditApiResult.Fail(L.P("fal.ai 동영상 작업 상태를 받지 못했어요.", "Did not receive fal.ai video queue status URL."));

        for (int poll = 0; poll < 180; poll++) {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(2000, ct).ConfigureAwait(false);
            progress?.Invoke(Math.Min(0.86, 0.20 + poll * 0.008));

            using var sReq = new HttpRequestMessage(HttpMethod.Get, statusUrl);
            sReq.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);
            using var sResp = await VideoHttp.SendAsync(sReq, ct).ConfigureAwait(false);
            string sBody = await sResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!sResp.IsSuccessStatusCode)
                return ImageEditApiResult.Fail(ExtractApiError(sBody, (int)sResp.StatusCode));

            string? st = null;
            using (var sDoc = JsonDocument.Parse(sBody)) {
                if (sDoc.RootElement.TryGetProperty("status", out var sp) && sp.ValueKind == JsonValueKind.String)
                    st = sp.GetString();
            }
            if (string.Equals(st, "COMPLETED", StringComparison.OrdinalIgnoreCase)) break;
            if (string.Equals(st, "FAILED", StringComparison.OrdinalIgnoreCase))
                return ImageEditApiResult.Fail(ExtractApiError(sBody, 500));
        }

        using var fReq = new HttpRequestMessage(HttpMethod.Get, responseUrl);
        fReq.Headers.TryAddWithoutValidation("Authorization", "Key " + cfg.ApiKey);
        using var fResp = await VideoHttp.SendAsync(fReq, ct).ConfigureAwait(false);
        string fBody = await fResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!fResp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(fBody, (int)fResp.StatusCode));

        string? outUrl = null;
        using (var fDoc = JsonDocument.Parse(fBody)) {
            outUrl = FindFirstMediaUrl(fDoc.RootElement);
        }
        if (string.IsNullOrEmpty(outUrl))
            return ImageEditApiResult.Fail(L.P("fal.ai 응답에서 결과 동영상 주소를 찾지 못했어요.", "No output video URL found in fal.ai response."));
        progress?.Invoke(0.92);
        return await DownloadMediaBytesAsync(outUrl, ct).ConfigureAwait(false);
    }

    static async Task<ImageEditApiResult> UpscaleVideoReplicateAsync(
        ImageEditApiConfig cfg,
        byte[] videoMp4Bytes,
        int scale,
        Action<double>? progress,
        CancellationToken ct) {
        const string model = "lucataco/real-esrgan-video";
        string videoUri = "data:video/mp4;base64," + Convert.ToBase64String(videoMp4Bytes);

        var buf = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buf)) {
            w.WriteStartObject();
            w.WritePropertyName("input");
            w.WriteStartObject();
            w.WriteString("video_path", videoUri);
            w.WriteString("resolution", scale >= 4 ? "4k" : "2k");
            w.WriteEndObject();
            w.WriteEndObject();
        }

        progress?.Invoke(0.15);
        string url = $"https://api.replicate.com/v1/models/{model}/predictions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) {
            Content = new ByteArrayContent(buf.WrittenMemory.ToArray()),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        req.Headers.TryAddWithoutValidation("Prefer", "wait=60");

        using var resp = await VideoHttp.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail(ExtractApiError(body, (int)resp.StatusCode));

        string? pollUrl = null;
        string? status = null;
        string? outputUrl = null;
        string? errorMsg = null;

        void Parse(string json) {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            errorMsg = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() : null;
            if (root.TryGetProperty("urls", out var urls) && urls.TryGetProperty("get", out var g))
                pollUrl = g.GetString();
            if (root.TryGetProperty("output", out var output))
                outputUrl = FindFirstMediaUrl(output);
        }

        Parse(body);
        int polls = 0;
        while (status is "starting" or "processing" && !string.IsNullOrEmpty(pollUrl) && polls < 180) {
            polls++;
            await Task.Delay(2000, ct).ConfigureAwait(false);
            progress?.Invoke(Math.Min(0.88, 0.25 + polls * 0.008));
            using var pollReq = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            pollReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
            using var pollResp = await VideoHttp.SendAsync(pollReq, ct).ConfigureAwait(false);
            string pollBody = await pollResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!pollResp.IsSuccessStatusCode)
                return ImageEditApiResult.Fail(ExtractApiError(pollBody, (int)pollResp.StatusCode));
            Parse(pollBody);
        }

        if (status != "succeeded")
            return ImageEditApiResult.Fail(string.IsNullOrWhiteSpace(errorMsg) ? $"Replicate status: {status ?? "unknown"}" : errorMsg);
        if (string.IsNullOrEmpty(outputUrl))
            return ImageEditApiResult.Fail(L.P("Replicate 응답에서 결과 동영상 주소를 찾지 못했어요.", "No output video URL found in Replicate response."));
        progress?.Invoke(0.92);
        return await DownloadMediaBytesAsync(outputUrl, ct).ConfigureAwait(false);
    }

    static string? FindFirstMediaUrl(JsonElement el) {
        if (el.ValueKind == JsonValueKind.String) {
            string? s = el.GetString();
            if (!string.IsNullOrEmpty(s) && (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("data:", StringComparison.OrdinalIgnoreCase))) {
                return s;
            }
            return null;
        }
        if (el.ValueKind == JsonValueKind.Array) {
            foreach (var item in el.EnumerateArray()) {
                string? found = FindFirstMediaUrl(item);
                if (found != null) return found;
            }
        }
        if (el.ValueKind == JsonValueKind.Object) {
            foreach (string prop in new[] { "video", "output", "url", "image", "images" }) {
                if (el.TryGetProperty(prop, out var child)) {
                    string? found = FindFirstMediaUrl(child);
                    if (found != null) return found;
                }
            }
        }
        return null;
    }

    static async Task<ImageEditApiResult> DownloadMediaBytesAsync(string url, CancellationToken ct) {
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) {
            int comma = url.IndexOf(',');
            if (comma > 0) return ImageEditApiResult.Success(Convert.FromBase64String(url[(comma + 1)..]));
        }
        using var resp = await VideoHttp.GetAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail($"HTTP {(int)resp.StatusCode}");
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return ImageEditApiResult.Success(bytes);
    }

    static string? FindFirstImageUrl(JsonElement el) {
        if (el.ValueKind == JsonValueKind.String) {
            string? s = el.GetString();
            if (!string.IsNullOrEmpty(s) && (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))) {
                return s;
            }
            return null;
        }
        if (el.ValueKind == JsonValueKind.Array) {
            foreach (var item in el.EnumerateArray()) {
                string? found = FindFirstImageUrl(item);
                if (found != null) return found;
            }
        }
        if (el.ValueKind == JsonValueKind.Object) {
            if (el.TryGetProperty("image", out var img)) {
                string? found = FindFirstImageUrl(img);
                if (found != null) return found;
            }
            if (el.TryGetProperty("images", out var imgs)) {
                string? found = FindFirstImageUrl(imgs);
                if (found != null) return found;
            }
            if (el.TryGetProperty("url", out var url)) {
                string? found = FindFirstImageUrl(url);
                if (found != null) return found;
            }
        }
        return null;
    }

    static async Task<ImageEditApiResult> DownloadImageBytesAsync(string url, CancellationToken ct) {
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) {
            int comma = url.IndexOf(',');
            if (comma > 0) return ImageEditApiResult.Success(Convert.FromBase64String(url[(comma + 1)..]));
        }
        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return ImageEditApiResult.Fail($"HTTP {(int)resp.StatusCode}");
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return ImageEditApiResult.Success(bytes);
    }

    static string ExtractApiError(string body, int statusCode) {
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err)) {
                if (err.ValueKind == JsonValueKind.String) return err.GetString()!;
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    return msg.GetString()!;
            }
            if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                return detail.GetString()!;
            if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                return m.GetString()!;
        } catch { }
        return $"HTTP {statusCode}";
    }
}
