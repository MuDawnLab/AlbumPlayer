using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

public sealed record AiConfig(
    string Provider,
    string ApiKey,
    string Model,
    string Endpoint,
    string Effort = AppSettings.EffortAuto,
    AppPaths? Paths = null) {
    public bool ForSubtitles { get; init; }
    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) ? AppSettings.DefaultAiModelFor(Provider) : AppSettings.CurrentAiModelName(Provider, Model);
    public bool Thinks => Provider == AppSettings.AiDeepSeek
        ? EffectiveEffort.Length > 0 || Effort == AppSettings.EffortAuto && Model.Contains("reasoner", StringComparison.OrdinalIgnoreCase)
        : AiClient.IsReasoningModel(Provider, EffectiveModel);
    public string EffectiveEffort => (Provider, Effort) switch {
        (AppSettings.AiDeepSeek, "medium" or "xhigh") => "high",
        (AppSettings.AiDeepSeek, "max") => "max",
        (_, "low" or "medium" or "high") => Effort,
        _ => ""
    };
    public bool IsEnabled => Provider != AppSettings.AiOff;
    public bool IsReady => Provider switch {
        AppSettings.AiOff => false,
        AppSettings.AiChatGpt => Paths != null ? ChatGptOAuth.IsPlanReady(Paths) : !string.IsNullOrWhiteSpace(ApiKey),
        AppSettings.AiCustom => !string.IsNullOrWhiteSpace(Endpoint),
        _ => !string.IsNullOrWhiteSpace(ApiKey),
    };
}

public enum AiServiceIssue { None, Credit, Access, Limit, Model }

public sealed record AiResult(bool Ok, string Text, string Error, bool Transient = false) {
    public AiServiceIssue Issue { get; init; }
    /// <summary>Too many requests for now: sent again after a wait it goes through (an empty balance is not this).</summary>
    public bool RateLimited { get; init; }
    /// <summary>How long the service asked to wait, null when it did not say.</summary>
    public double? RetryAfterSec { get; init; }
    /// <summary>Only the person can mend it (a wrong key, no balance): sending again is no use.</summary>
    public bool Fatal { get; init; }
    public static AiResult Success(string text) => new(true, text, "");
    public static AiResult Fail(string error, bool transient = false) => new(false, "", error, transient);
}

public sealed record AiModelsResult(bool Ok, IReadOnlyList<string> Models, string Error) {
    public HttpStatusCode? Status { get; init; }
    /// <summary>Said in place of "N models loaded" when the list is a fixed one offered because the real one could not be read.</summary>
    public string Note { get; init; } = "";
    public static AiModelsResult Success(IReadOnlyList<string> models) => new(true, models, "");
    public static AiModelsResult Fail(string error) => new(false, Array.Empty<string>(), error);
}

/// <summary>
/// Native AOT-safe HTTP client for optional external AI providers (Google Gemini, OpenAI, Anthropic, and
/// OpenAI-compatible endpoints such as local Ollama). Uses Utf8JsonWriter + JsonDocument exclusively (zero reflection),
/// UseCookies = false, explicit timeouts, and CancellationToken support.
/// </summary>
public static class AiClient {
    // Speech and translation share this transport. Remove echoed credentials before
    // an error body reaches either a status message or a diagnostic log.
    sealed class SafeErrors(HttpMessageHandler inner) : DelegatingHandler(inner) {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
            var response = await base.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;
            string? key = request.Headers.Authorization?.Parameter;
            if (request.Headers.TryGetValues("x-api-key", out var api)) key = api.FirstOrDefault();
            if (request.Headers.TryGetValues("x-goog-api-key", out var google)) key = google.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(key)) return response;
            try {
                var content = response.Content;
                string body = await content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string safe = body.Replace(key, "•••", StringComparison.Ordinal);
                if (safe != body) {
                    response.Content = new StringContent(safe, Encoding.UTF8, "application/json");
                    content.Dispose();
                }
                return response;
            } catch { response.Dispose(); throw; }
        }
    }

    internal static readonly HttpClient Client = new(new SafeErrors(new SocketsHttpHandler {
        UseCookies = false, AllowAutoRedirect = true, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })) { Timeout = Timeout.InfiniteTimeSpan };

    public static void Warm(AiConfig config, CancellationToken stop) => WarmRoot(config.Provider switch {
        AppSettings.AiGemini => "https://generativelanguage.googleapis.com",
        AppSettings.AiAnthropic => "https://api.anthropic.com",
        AppSettings.AiDeepSeek => DeepSeekBase,
        AppSettings.AiOpenAi => "https://api.openai.com",
        AppSettings.AiGrok => "https://api.x.ai",
        AppSettings.AiOpenRouter => "https://openrouter.ai",
        _ => null
    }, stop);

    internal static void WarmRoot(string? address, CancellationToken stop) {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.IsLoopback) return;
        _ = Task.Run(async () => {
            try {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(uri, "/"));
                using var response = await Client.SendAsync(request, timeout.Token).ConfigureAwait(false);
            } catch (Exception) { }
        });
    }

    public static string LoadKey(AppPaths? paths, string provider) {
        if (paths == null || provider == AppSettings.AiOff) return "";
        string key = AiSecretStore.LoadKey(paths.AiKeyFileFor(provider));
        if (key.Length == 0 && provider == AppSettings.AiGemini)
            key = AiSecretStore.LoadKey(paths.AiKeyFile);
        return key;
    }

    public static bool HasKey(AppPaths? paths, string provider) {
        if (paths == null || provider == AppSettings.AiOff) return false;
        if (AiSecretStore.HasKey(paths.AiKeyFileFor(provider))) return true;
        return provider == AppSettings.AiGemini && AiSecretStore.HasKey(paths.AiKeyFile);
    }

    public static void ClearKey(AppPaths? paths, string provider) {
        if (paths == null) return;
        AiSecretStore.ClearKey(paths.AiKeyFileFor(provider));
        if (provider == AppSettings.AiGemini) AiSecretStore.ClearKey(paths.AiKeyFile);
    }

    public static AiConfig CurrentConfig(SettingsSnapshot settings, AppPaths? paths) {
        string provider = settings.Get(AppSettings.AiProvider);
        string model = settings.Get(AppSettings.AiModel);
        string endpoint = settings.Get(AppSettings.AiEndpoint);
        string effort = settings.Get(AppSettings.AiEffort);
        string key = provider == AppSettings.AiChatGpt ? "" : LoadKey(paths, provider);
        return new AiConfig(provider, key, model, endpoint, effort, paths);
    }

    public static AiConfig CurrentConfig(SettingsSnapshot settings, string? keyFilePath) {
        string provider = settings.Get(AppSettings.AiProvider);
        string model = settings.Get(AppSettings.AiModel);
        string endpoint = settings.Get(AppSettings.AiEndpoint);
        string effort = settings.Get(AppSettings.AiEffort);
        string key = provider is AppSettings.AiOff or AppSettings.AiChatGpt ? "" : AiSecretStore.LoadKey(keyFilePath);
        return new AiConfig(provider, key, model, endpoint, effort);
    }

    public static bool IsReady(SettingsSnapshot settings, AppPaths? paths) {
        string provider = settings.Get(AppSettings.AiProvider);
        if (provider == AppSettings.AiOff) return false;
        if (provider == AppSettings.AiChatGpt) return ChatGptOAuth.IsPlanReady(paths);
        if (provider == AppSettings.AiCustom) return !string.IsNullOrWhiteSpace(settings.Get(AppSettings.AiEndpoint));
        return HasKey(paths, provider);
    }

    public static bool IsReady(SettingsSnapshot settings, string? keyFilePath) {
        string provider = settings.Get(AppSettings.AiProvider);
        if (provider == AppSettings.AiOff) return false;
        if (provider == AppSettings.AiChatGpt) return false;
        if (provider == AppSettings.AiCustom) return !string.IsNullOrWhiteSpace(settings.Get(AppSettings.AiEndpoint));
        return AiSecretStore.HasKey(keyFilePath);
    }

    public static AiConfig SubtitleConfig(SettingsSnapshot settings, AppPaths? paths) {
        string subProv = settings.Get(AppSettings.SubAiProvider);
        if (subProv == AppSettings.SubAiNone) return CurrentConfig(settings, paths);
        string model = settings.Get(AppSettings.SubAiModel);
        string endpoint = settings.Get(AppSettings.SubAiEndpoint);
        string effort = settings.Get(AppSettings.SubAiEffort);
        string key = subProv == AppSettings.AiChatGpt ? "" : LoadKey(paths, subProv);
        return new AiConfig(subProv, key, model, endpoint, effort, paths);
    }

    public static bool IsSubtitleReady(SettingsSnapshot settings, AppPaths? paths) {
        string subProv = settings.Get(AppSettings.SubAiProvider);
        if (subProv == AppSettings.SubAiNone) return IsReady(settings, paths);
        if (subProv == AppSettings.AiOff) return false;
        if (subProv == AppSettings.AiChatGpt) return ChatGptOAuth.IsPlanReady(paths);
        if (subProv == AppSettings.AiCustom) return !string.IsNullOrWhiteSpace(settings.Get(AppSettings.SubAiEndpoint));
        return HasKey(paths, subProv);
    }

    /// <summary>True when no translation AI is chosen and the general AI, which is connected, translates instead.</summary>
    public static bool SubtitleUsesGeneral(SettingsSnapshot settings, AppPaths? paths) =>
        settings.Get(AppSettings.SubAiProvider) == AppSettings.SubAiNone && IsReady(settings, paths);

    /// <summary>The one line that says which AI translates subtitles ("" when none can): the chosen one, or that the general
    /// AI translates because none was chosen.</summary>
    public static string SubtitleAiLine(SettingsSnapshot settings, AppPaths? paths) {
        if (!IsSubtitleReady(settings, paths)) return "";
        string summary = SubtitleDisplaySummary(settings, paths);
        if (string.IsNullOrWhiteSpace(summary)) return "";
        return SubtitleUsesGeneral(settings, paths) ? AiConnectTexts.SubFallbackGeneral.Format(summary) : AiConnectTexts.SubAiCurrentLabel.Format(summary);
    }

    public static string ProviderShortName(string provider) => provider switch {
        AppSettings.AiChatGpt => "ChatGPT",
        AppSettings.AiGemini => "Gemini",
        AppSettings.AiOpenAi => "OpenAI",
        AppSettings.AiAnthropic => "Claude",
        AppSettings.AiDeepSeek => "DeepSeek",
        AppSettings.AiGrok => "Grok",
        AppSettings.AiOpenRouter => "OpenRouter",
        AppSettings.AiCustom => AiConnectTexts.SttProviderShortCustom.Now,
        _ => "",
    };

    public static string SubtitleDisplaySummary(SettingsSnapshot settings, AppPaths? paths) {
        var cfg = SubtitleConfig(settings, paths);
        if (!cfg.IsEnabled) return "";
        string prov = ProviderShortName(cfg.Provider);
        string model = cfg.EffectiveModel;
        if (string.IsNullOrWhiteSpace(model)) return prov;
        return $"{prov} · {model}";
    }

    public static Task<AiResult> TestConnectionAsync(AiConfig config, CancellationToken ct = default) =>
        SendAsync(config, "Reply with only the single word OK.", "Ping", jsonMode: false, timeoutSeconds: 45, ct);

    public static async Task<AiModelsResult> ListModelsAsync(AiConfig config, CancellationToken ct = default) {
        if (!config.IsReady) {
            return AiModelsResult.Fail(config.Provider == AppSettings.AiChatGpt
                ? L.P("먼저 ChatGPT 구독 계정으로 로그인해 주세요.", "Please sign in with your ChatGPT subscription first.")
                : AiConnectTexts.ModelsNeedKey.Now);
        }
        try {
            if (config.Provider == AppSettings.AiChatGpt) {
                return await ListChatGptModelsAsync(config, ct).ConfigureAwait(false);
            }
            using var request = BuildListModelsRequest(config);
            if (request == null) {
                return AiModelsResult.Fail(AiConnectTexts.ModelsInvalidUrl.Now);
            }
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await Client.SendAsync(request, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return AiModelsResult.Fail(FriendlyHttpError(response.StatusCode, body, config.ApiKey)) with { Status = response.StatusCode };
            var models = ExtractModels(config.Provider, body);
            if (models.Count == 0)
                return AiModelsResult.Fail(AiConnectTexts.ModelsEmpty.Now);
            return AiModelsResult.Success(models);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return AiModelsResult.Fail(L.P("요청을 취소했어요.", "Request cancelled."));
        } catch (TaskCanceledException) {
            return AiModelsResult.Fail(AiConnectTexts.ModelsTimeout.Now);
        } catch (UriFormatException) {
            return AiModelsResult.Fail(AiConnectTexts.ModelsInvalidUrl.Now);
        } catch (HttpRequestException ex) {
            ErrorLog.Quiet(ex);
            return AiModelsResult.Fail(L.P("네트워크에 연결하지 못했어요. 인터넷 연결이나 서버 주소를 확인해 주세요.", "Could not connect to the network. Check your internet connection or endpoint URL."));
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return AiModelsResult.Fail(AiConnectTexts.ModelsError.Format(FriendlyError.Explain(ex)));
        }
    }

    static async Task<AiModelsResult> ListChatGptModelsAsync(AiConfig config, CancellationToken ct) {
        bool refreshed = false;
        while (true) {
            string token = config.Paths != null
                ? await ChatGptOAuth.GetAccessTokenAsync(config.Paths, ct).ConfigureAwait(false)
                : config.ApiKey;
            if (string.IsNullOrWhiteSpace(token)) {
                return AiModelsResult.Fail(L.P(
                    "ChatGPT 로그인이 만료됐어요. 설정에서 다시 로그인해 주세요.",
                    "ChatGPT sign-in expired. Please sign in again in Settings."));
            }
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var resp = await Client.SendAsync(req, requestTimeout.Token).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.Unauthorized && !refreshed && config.Paths != null) {
                refreshed = true;
                if (await ChatGptOAuth.RefreshNowAsync(config.Paths, ct).ConfigureAwait(false))
                    continue;
            }
            if (!resp.IsSuccessStatusCode)
                return AiModelsResult.Fail(FriendlyChatGptError(resp.StatusCode, body));
            var models = ExtractModels(AppSettings.AiChatGpt, body);
            if (models.Count == 0)
                return AiModelsResult.Fail(AiConnectTexts.ModelsEmpty.Now);
            return AiModelsResult.Success(models);
        }
    }

    static HttpRequestMessage? BuildListModelsRequest(AiConfig config) {
        if (config.Provider == AppSettings.AiGemini) {
            string url = $"https://generativelanguage.googleapis.com/v1beta/models?key={Uri.EscapeDataString(config.ApiKey)}&pageSize=100";
            return new HttpRequestMessage(HttpMethod.Get, url);
        }
        if (config.Provider == AppSettings.AiAnthropic) {
            var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models");
            req.Headers.Add("x-api-key", config.ApiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            return req;
        }
        string modelsUrl = config.Provider switch {
            AppSettings.AiOpenAi => "https://api.openai.com/v1/models",
            AppSettings.AiDeepSeek => DeepSeekBase + "/v1/models",
            AppSettings.AiGrok => "https://api.x.ai/v1/models",
            AppSettings.AiOpenRouter => "https://openrouter.ai/api/v1/models",
            _ => NormalizeModelsEndpoint(config.Endpoint),
        };
        if (string.IsNullOrWhiteSpace(modelsUrl) || !Uri.TryCreate(modelsUrl, UriKind.Absolute, out _))
            return null;
        var openReq = new HttpRequestMessage(HttpMethod.Get, modelsUrl);
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
            openReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        if (config.Provider == AppSettings.AiOpenRouter) {
            openReq.Headers.TryAddWithoutValidation("HTTP-Referer", "https://mudawnlab.com");
            openReq.Headers.TryAddWithoutValidation("X-Title", "Album Player");
        }
        return openReq;
    }

    internal static string NormalizeModelsEndpoint(string raw) {
        string url = (raw ?? "").Trim().TrimEnd('/');
        if (url.Length == 0) return "";
        url = EnsureHttpScheme(url);
        string[] suffixes = [
            "/chat/completions",
            "/completions",
            "/responses",
            "/audio/transcriptions",
            "/audio/translations",
            "/embeddings",
        ];
        foreach (string suffix in suffixes) {
            if (url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
                url = url[..^suffix.Length].TrimEnd('/');
                break;
            }
        }
        if (url.EndsWith("/models", StringComparison.OrdinalIgnoreCase)) return url;
        if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return url + "/models";
        return url + "/v1/models";
    }

    static List<string> ExtractModels(string provider, string body) {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (provider == AppSettings.AiGemini) {
                if (root.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array) {
                    foreach (var item in modelsArr.EnumerateArray()) {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        if (!SupportsGenerateContent(item)) continue;
                        if (!item.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) continue;
                        string name = (nameEl.GetString() ?? "").Trim();
                        if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) name = name[7..];
                        if (name.Length > 0 && seen.Add(name)) list.Add(name);
                    }
                }
                list.Sort(CompareGeminiModels);
                return list;
            }

            if (provider == AppSettings.AiChatGpt) {
                if (root.TryGetProperty("models", out var cgArr) && cgArr.ValueKind == JsonValueKind.Array) {
                    foreach (var item in cgArr.EnumerateArray()) {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        string vis = item.TryGetProperty("visibility", out var vEl) && vEl.ValueKind == JsonValueKind.String ? (vEl.GetString() ?? "list") : "list";
                        if (!string.Equals(vis, "list", StringComparison.OrdinalIgnoreCase)) continue;
                        string slug = item.TryGetProperty("slug", out var sEl) && sEl.ValueKind == JsonValueKind.String ? (sEl.GetString() ?? "").Trim() : "";
                        if (slug.Length == 0 && item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                            slug = (idEl.GetString() ?? "").Trim();
                        if (slug.Length > 0 && seen.Add(slug)) list.Add(slug);
                    }
                }
                if (list.Count == 0 && root.TryGetProperty("data", out var cgData) && cgData.ValueKind == JsonValueKind.Array) {
                    foreach (var item in cgData.EnumerateArray()) {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                        string id = (idEl.GetString() ?? "").Trim();
                        if (id.Length > 0 && IsOpenAiChatModel(id) && seen.Add(id)) list.Add(id);
                    }
                    list.Sort(CompareOpenAiModels);
                }
                return list;
            }

            if (root.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array) {
                foreach (var item in dataArr.EnumerateArray()) {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                    string id = (idEl.GetString() ?? "").Trim();
                    if (id.Length > 0 && seen.Add(id)) list.Add(id);
                }
            } else if (root.TryGetProperty("models", out var altArr) && altArr.ValueKind == JsonValueKind.Array) {
                foreach (var item in altArr.EnumerateArray()) {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string id = "";
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String) id = (idEl.GetString() ?? "").Trim();
                    else if (item.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String) id = (nameEl.GetString() ?? "").Trim();
                    if (id.Length > 0 && seen.Add(id)) list.Add(id);
                }
            }

            if (provider == AppSettings.AiOpenAi) {
                var chat = list.Where(IsOpenAiChatModel).ToList();
                if (chat.Count > 0) {
                    chat.Sort(CompareOpenAiModels);
                    return chat;
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
            } else if (provider == AppSettings.AiDeepSeek) {
                list.Sort(CompareDeepSeekModels);
            } else if (provider == AppSettings.AiGrok) {
                var chat = list.Where(id => !id.Contains("image", StringComparison.OrdinalIgnoreCase) && !id.Contains("video", StringComparison.OrdinalIgnoreCase)).ToList();
                if (chat.Count > 0) {
                    chat.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(b, a));
                    return chat;
                }
                list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(b, a));
            } else if (provider == AppSettings.AiCustom) {
                list.Sort(StringComparer.OrdinalIgnoreCase);
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        return list;
    }

    static bool SupportsGenerateContent(JsonElement modelObj) {
        if (!modelObj.TryGetProperty("supportedGenerationMethods", out var methods) || methods.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var m in methods.EnumerateArray()) {
            if (m.ValueKind == JsonValueKind.String && string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    static int CompareGeminiModels(string a, string b) {
        int ta = GeminiTier(a), tb = GeminiTier(b);
        if (ta != tb) return ta.CompareTo(tb);
        double va = ExtractGeminiVersion(a), vb = ExtractGeminiVersion(b);
        if (va != vb) return vb.CompareTo(va);
        bool pa = a.Contains("-preview", StringComparison.OrdinalIgnoreCase) || a.Contains("-exp", StringComparison.OrdinalIgnoreCase);
        bool pb = b.Contains("-preview", StringComparison.OrdinalIgnoreCase) || b.Contains("-exp", StringComparison.OrdinalIgnoreCase);
        if (pa != pb) return pa ? 1 : -1;
        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    static int GeminiTier(string id) {
        if (!id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) return 2;
        if (id.Contains("embedding", StringComparison.OrdinalIgnoreCase)
            || id.Contains("-tts", StringComparison.OrdinalIgnoreCase)
            || id.Contains("-image", StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    static double ExtractGeminiVersion(string id) {
        if (!id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) return 0;
        int start = 7;
        int end = start;
        bool dot = false;
        while (end < id.Length && (char.IsAsciiDigit(id[end]) || (!dot && id[end] == '.'))) {
            if (id[end] == '.') dot = true;
            end++;
        }
        if (end > start && double.TryParse(id[start..end], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double v))
            return v;
        return 0;
    }

    static bool IsOpenAiChatModel(string id) {
        bool prefix = id.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("o4", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("chatgpt-", StringComparison.OrdinalIgnoreCase);
        if (!prefix) return false;
        if (id.Contains("realtime", StringComparison.OrdinalIgnoreCase)
            || id.Contains("audio", StringComparison.OrdinalIgnoreCase)
            || id.Contains("transcribe", StringComparison.OrdinalIgnoreCase)
            || id.Contains("-tts", StringComparison.OrdinalIgnoreCase)
            || id.Contains("-image", StringComparison.OrdinalIgnoreCase)
            || id.Contains("instruct", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    static int CompareOpenAiModels(string a, string b) {
        int ra = OpenAiRank(a), rb = OpenAiRank(b);
        if (ra != rb) return ra.CompareTo(rb);
        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    static int OpenAiRank(string id) {
        if (id.StartsWith("gpt-6", StringComparison.OrdinalIgnoreCase)) return 0;
        if (id.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)) return 1;
        if (id.StartsWith("o4", StringComparison.OrdinalIgnoreCase)) return 2;
        if (id.StartsWith("o3", StringComparison.OrdinalIgnoreCase)) return 3;
        if (id.StartsWith("gpt-4.1", StringComparison.OrdinalIgnoreCase)) return 4;
        if (id.StartsWith("gpt-4o", StringComparison.OrdinalIgnoreCase)) return 5;
        if (id.StartsWith("o1", StringComparison.OrdinalIgnoreCase)) return 6;
        if (id.StartsWith("chatgpt-", StringComparison.OrdinalIgnoreCase)) return 7;
        return 8;
    }

    static int CompareDeepSeekModels(string a, string b) {
        int ra = DeepSeekRank(a), rb = DeepSeekRank(b);
        if (ra != rb) return ra.CompareTo(rb);
        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    static int DeepSeekRank(string id) {
        if (id.Equals("deepseek-flash", StringComparison.OrdinalIgnoreCase)) return 0;
        if (id.Contains("flash", StringComparison.OrdinalIgnoreCase)) return 1;
        if (id.Equals("deepseek-v4-pro", StringComparison.OrdinalIgnoreCase)) return 2;
        return 3;
    }

    /// <summary>DeepSeek's address (the checks put their own server here).</summary>
    internal static string DeepSeekBase = "https://api.deepseek.com";

    static bool SaysNoSuchModel(HttpStatusCode status, string body) =>
        status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
        && body.Contains("model", StringComparison.OrdinalIgnoreCase)
        && (body.Contains("not exist", StringComparison.OrdinalIgnoreCase) || body.Contains("not found", StringComparison.OrdinalIgnoreCase)
            || body.Contains("not_found", StringComparison.OrdinalIgnoreCase) || body.Contains("unknown model", StringComparison.OrdinalIgnoreCase)
            || body.Contains("invalid model", StringComparison.OrdinalIgnoreCase)
            || body.Contains("supported api model", StringComparison.OrdinalIgnoreCase));

    static AiResult MissingModel(AiConfig config) {
        string section = config.ForSubtitles ? L.P("자막 만들기·번역", "Make & translate subtitles") : L.P("AI 연결", "AI connection");
        return AiResult.Fail(L.PF("고른 모델({0})을 쓸 수 없습니다. 설정 > {1}에서 모델을 다시 골라 주세요.",
            "The selected model ({0}) is unavailable. Choose another model in Settings > {1}.", config.EffectiveModel, section))
            with { Fatal = true, Issue = AiServiceIssue.Model };
    }

    static AiResult HttpFailure(HttpResponseMessage response, string body, string key) {
        var status = response.StatusCode;
        bool outOfCredit = status == HttpStatusCode.PaymentRequired || status == HttpStatusCode.TooManyRequests && RateLimits.OutOfCredit(body);
        bool tooMany = status == HttpStatusCode.TooManyRequests && !outOfCredit;
        bool transient = tooMany || status is HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
        return AiResult.Fail(FriendlyHttpError(outOfCredit ? HttpStatusCode.PaymentRequired : status, body, key), transient) with {
            Issue = ServiceIssue(status, tooMany),
            RateLimited = tooMany,
            RetryAfterSec = tooMany ? RateLimits.RetryAfter(response, body) : null,
            Fatal = outOfCredit || status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
        };
    }

    static bool IsOpenAiReasoningModel(string model) =>
        model.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("o4", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("gpt-6", StringComparison.OrdinalIgnoreCase);

    public static bool IsReasoningModel(string provider, string model) {
        if (string.IsNullOrWhiteSpace(model)) return false;
        if (provider is AppSettings.AiOpenAi or AppSettings.AiChatGpt) return IsOpenAiReasoningModel(model);
        if (provider == AppSettings.AiDeepSeek) {
            return model.Contains("reasoner", StringComparison.OrdinalIgnoreCase)
                || model.Contains("pro", StringComparison.OrdinalIgnoreCase)
                || model.Contains("-r1", StringComparison.OrdinalIgnoreCase);
        }
        return IsOpenAiReasoningModel(model)
            || model.Contains("reasoner", StringComparison.OrdinalIgnoreCase)
            || model.Contains("thinking", StringComparison.OrdinalIgnoreCase)
            || model.Contains("-r1", StringComparison.OrdinalIgnoreCase);
    }

    public static int RecommendedMaxTokens(AiConfig config, bool forTranslation) =>
        forTranslation && config.Provider == AppSettings.AiDeepSeek ? (config.Thinks ? 32768 : 8192)
        : RecommendedMaxTokens(config.Provider, config.EffectiveModel, forTranslation);

    public static int RecommendedMaxTokens(string provider, string model, bool forTranslation) {
        if (!forTranslation) return provider == AppSettings.AiAnthropic ? 8192 : 0;
        bool reasoning = IsReasoningModel(provider, model);
        return provider switch {
            AppSettings.AiDeepSeek => reasoning ? 32768 : 8192,
            AppSettings.AiOpenAi or AppSettings.AiChatGpt => reasoning ? 32768 : 8192,
            AppSettings.AiAnthropic => 8192,
            AppSettings.AiGemini => (model.Contains("pro", StringComparison.OrdinalIgnoreCase) || model.Contains("2.5", StringComparison.OrdinalIgnoreCase) || model.Contains("thinking", StringComparison.OrdinalIgnoreCase)) ? 32768 : 8192,
            _ => reasoning ? 32768 : 8192,
        };
    }

    public static async Task<(AiConfig Config, string? Error)> ResolveModelAsync(AiConfig config, CancellationToken ct = default) {
        if (!string.IsNullOrWhiteSpace(config.EffectiveModel))
            return (config, null);
        var listed = await ListModelsAsync(config, ct).ConfigureAwait(false);
        if (listed.Ok && listed.Models.Count > 0)
            return (config with { Model = listed.Models[0] }, null);
        return (config, AiConnectTexts.CustomNeedModel.Now);
    }

    public static async Task<AiResult> SendAsync(
        AiConfig config,
        string systemPrompt,
        string userPrompt,
        bool jsonMode = false,
        int timeoutSeconds = 60,
        CancellationToken ct = default,
        int? maxTokens = null) {
        if (!config.IsReady) {
            return AiResult.Fail(config.Provider == AppSettings.AiChatGpt
                ? L.P("AI 연결 설정에서 먼저 ChatGPT 구독 계정으로 로그인해 주세요.", "Please sign in with your ChatGPT subscription in AI connection settings first.")
                : L.P("AI 연결 설정에서 제공자와 API 키(또는 서버 주소)를 먼저 입력해 주세요.", "Please set up a provider and API key (or endpoint URL) in AI connection settings first."));
        }
        var (resolved, modelErr) = await ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) {
            return AiResult.Fail(modelErr);
        }
        config = resolved;
        if (config.Provider == AppSettings.AiChatGpt) {
            return await SendChatGptResponsesAsync(config, systemPrompt, userPrompt, timeoutSeconds, null, null, ct).ConfigureAwait(false);
        }
        return await SendStandardAsync(config, systemPrompt, userPrompt, jsonMode, timeoutSeconds, ct, maxTokens, allowEffortFallback: true, omitTemperature: false).ConfigureAwait(false);
    }

    static bool IsTemperatureError(string body) {
        if (string.IsNullOrWhiteSpace(body)) return false;
        if (!body.Contains("temperature", StringComparison.OrdinalIgnoreCase)) return false;
        return body.Contains("deprecated", StringComparison.OrdinalIgnoreCase)
            || body.Contains("not supported", StringComparison.OrdinalIgnoreCase)
            || body.Contains("unsupported", StringComparison.OrdinalIgnoreCase)
            || body.Contains("cannot", StringComparison.OrdinalIgnoreCase)
            || body.Contains("invalid", StringComparison.OrdinalIgnoreCase)
            || body.Contains("only the default", StringComparison.OrdinalIgnoreCase)
            || body.Contains("not allowed", StringComparison.OrdinalIgnoreCase)
            || body.Contains("does not support", StringComparison.OrdinalIgnoreCase)
            || body.Contains("unrecognized", StringComparison.OrdinalIgnoreCase);
    }

    static bool ShouldOmitAnthropicTemperature(string model, string effort) {
        if (effort.Length > 0) return true;
        if (string.IsNullOrWhiteSpace(model)) return false;
        return model.Contains("-4-7", StringComparison.OrdinalIgnoreCase)
            || model.Contains("-4.7", StringComparison.OrdinalIgnoreCase)
            || model.Contains("-5-", StringComparison.OrdinalIgnoreCase)
            || model.Contains("-5.", StringComparison.OrdinalIgnoreCase)
            || model.EndsWith("-5", StringComparison.OrdinalIgnoreCase)
            || model.Contains("claude-5", StringComparison.OrdinalIgnoreCase)
            || model.Contains("claude-opus-5", StringComparison.OrdinalIgnoreCase)
            || model.Contains("claude-sonnet-5", StringComparison.OrdinalIgnoreCase)
            || model.Contains("claude-haiku-5", StringComparison.OrdinalIgnoreCase);
    }

    static async Task<AiResult> SendStandardAsync(
        AiConfig config,
        string systemPrompt,
        string userPrompt,
        bool jsonMode,
        int timeoutSeconds,
        CancellationToken ct,
        int? maxTokens,
        bool allowEffortFallback,
        bool omitTemperature) {
        try {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 10, 600)));
            using var request = BuildRequest(config, systemPrompt, userPrompt, jsonMode, maxTokens, stream: false, omitTemperature: omitTemperature);
            using var response = await Client.SendAsync(request, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                if (SaysNoSuchModel(response.StatusCode, body)) return MissingModel(config);
                if (response.StatusCode == HttpStatusCode.BadRequest) {
                    if (!omitTemperature && IsTemperatureError(body)) {
                        return await SendStandardAsync(config, systemPrompt, userPrompt, jsonMode, timeoutSeconds, ct, maxTokens, allowEffortFallback, omitTemperature: true).ConfigureAwait(false);
                    }
                    if (allowEffortFallback && config.Provider != AppSettings.AiDeepSeek && config.EffectiveEffort.Length > 0) {
                        return await SendStandardAsync(config with { Effort = AppSettings.EffortAuto }, systemPrompt, userPrompt, jsonMode, timeoutSeconds, ct, maxTokens, allowEffortFallback: false, omitTemperature).ConfigureAwait(false);
                    }
                }
                return HttpFailure(response, body, config.ApiKey);
            }
            var (text, blockReason) = ExtractText(config.Provider, body);
            if (string.IsNullOrWhiteSpace(text)) {
                return AiResult.Fail(!string.IsNullOrWhiteSpace(blockReason)
                    ? blockReason
                    : L.P("AI 응답에서 내용을 읽지 못했어요.", "Could not read text from the AI response."));
            }
            return AiResult.Success(text.Trim());
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return AiResult.Fail(L.P("요청을 취소했어요.", "Request cancelled."));
        } catch (TaskCanceledException) {
            return AiResult.Fail(L.P("응답 시간이 너무 오래 걸려 중단했어요. 잠시 뒤 다시 시도해 주세요.", "The request timed out. Please try again in a moment."), transient: true);
        } catch (HttpRequestException ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(L.P("네트워크에 연결하지 못했어요. 인터넷 연결이나 서버 주소를 확인해 주세요.", "Could not connect to the network. Check your internet connection or endpoint URL."), transient: true);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(FriendlyError.Explain(ex));
        }
    }

    public static async Task<AiResult> SendStreamingAsync(
        AiConfig config,
        string systemPrompt,
        string userPrompt,
        bool jsonMode = false,
        int timeoutSeconds = 600,
        int? maxTokens = null,
        Action<string>? onReasoningDelta = null,
        Action<string>? onContentDelta = null,
        CancellationToken ct = default) {
        if (!config.IsReady) {
            return AiResult.Fail(config.Provider == AppSettings.AiChatGpt
                ? L.P("AI 연결 설정에서 먼저 ChatGPT 구독 계정으로 로그인해 주세요.", "Please sign in with your ChatGPT subscription in AI connection settings first.")
                : L.P("AI 연결 설정에서 제공자와 API 키(또는 서버 주소)를 먼저 입력해 주세요.", "Please set up a provider and API key (or endpoint URL) in AI connection settings first."));
        }
        var (resolved, modelErr) = await ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) {
            return AiResult.Fail(modelErr);
        }
        config = resolved;
        if (config.Provider == AppSettings.AiChatGpt) {
            return await SendChatGptResponsesAsync(config, systemPrompt, userPrompt, timeoutSeconds, onReasoningDelta, onContentDelta, ct).ConfigureAwait(false);
        }
        return await SendStandardStreamingAsync(config, systemPrompt, userPrompt, jsonMode, timeoutSeconds, maxTokens, onReasoningDelta, onContentDelta, ct, allowEffortFallback: true, omitTemperature: false).ConfigureAwait(false);
    }

    static async Task<AiResult> SendStandardStreamingAsync(
        AiConfig config,
        string systemPrompt,
        string userPrompt,
        bool jsonMode,
        int timeoutSeconds,
        int? maxTokens,
        Action<string>? onReasoningDelta,
        Action<string>? onContentDelta,
        CancellationToken ct,
        bool allowEffortFallback,
        bool omitTemperature) {
        int totalSec = Math.Clamp(timeoutSeconds, 30, 600);
        const int IdleReadSeconds = 180;
        try {
            using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            totalCts.CancelAfter(TimeSpan.FromSeconds(totalSec));
            using var request = BuildRequest(config, systemPrompt, userPrompt, jsonMode, maxTokens, stream: true, omitTemperature: omitTemperature);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, totalCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                string errBody = await response.Content.ReadAsStringAsync(totalCts.Token).ConfigureAwait(false);
                if (SaysNoSuchModel(response.StatusCode, errBody)) return MissingModel(config);
                if (response.StatusCode == HttpStatusCode.BadRequest) {
                    if (!omitTemperature && IsTemperatureError(errBody)) {
                        return await SendStandardStreamingAsync(config, systemPrompt, userPrompt, jsonMode, timeoutSeconds, maxTokens, onReasoningDelta, onContentDelta, ct, allowEffortFallback, omitTemperature: true).ConfigureAwait(false);
                    }
                    if (allowEffortFallback && config.Provider != AppSettings.AiDeepSeek && config.EffectiveEffort.Length > 0) {
                        return await SendStandardStreamingAsync(config with { Effort = AppSettings.EffortAuto }, systemPrompt, userPrompt, jsonMode, timeoutSeconds, maxTokens, onReasoningDelta, onContentDelta, ct, allowEffortFallback: false, omitTemperature).ConfigureAwait(false);
                    }
                }
                return HttpFailure(response, errBody, config.ApiKey);
            }

            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            bool isSse = string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
            if (!isSse && string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase)) {
                // Fallback for servers that ignore stream=true and return a regular JSON payload.
                string body = await response.Content.ReadAsStringAsync(totalCts.Token).ConfigureAwait(false);
                var (text, blockReason) = ExtractText(config.Provider, body);
                if (string.IsNullOrWhiteSpace(text)) {
                    return AiResult.Fail(!string.IsNullOrWhiteSpace(blockReason)
                        ? blockReason
                        : L.P("AI 응답에서 내용을 읽지 못했어요.", "Could not read text from the AI response."));
                }
                onContentDelta?.Invoke(text);
                return AiResult.Success(text.Trim());
            }

            using var stream = await response.Content.ReadAsStreamAsync(totalCts.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var contentSb = new StringBuilder(4096);
            string? geminiBlockReason = null;

            while (true) {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(totalCts.Token);
                readCts.CancelAfter(TimeSpan.FromSeconds(IdleReadSeconds));
                string? line = await reader.ReadLineAsync(readCts.Token).ConfigureAwait(false);
                if (line == null) break;
                if (line.Length == 0 || line[0] == ':') continue;
                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                string data = line[5..].Trim();
                if (data.Length == 0) continue;
                if (data == "[DONE]") break;

                ParseStreamEvent(config.Provider, data, contentSb, onReasoningDelta, onContentDelta, ref geminiBlockReason);
            }

            string resultText = contentSb.ToString().Trim();
            if (resultText.Length == 0) {
                return AiResult.Fail(!string.IsNullOrWhiteSpace(geminiBlockReason)
                    ? geminiBlockReason
                    : L.P("AI 응답에서 내용을 읽지 못했어요.", "Could not read text from the AI response."));
            }
            return AiResult.Success(resultText);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return AiResult.Fail(L.P("요청을 취소했어요.", "Request cancelled."));
        } catch (OperationCanceledException) {
            return AiResult.Fail(L.P("응답 시간이 너무 오래 걸려 중단했어요. 잠시 뒤 다시 시도해 주세요.", "The request timed out. Please try again in a moment."), transient: true);
        } catch (HttpRequestException ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(L.P("네트워크에 연결하지 못했어요. 인터넷 연결이나 서버 주소를 확인해 주세요.", "Could not connect to the network. Check your internet connection or endpoint URL."), transient: true);
        } catch (IOException ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(L.P("네트워크 연결이 중간에 끊겼어요. 잠시 뒤 다시 시도해 주세요.", "The network stream was interrupted. Please try again in a moment."), transient: true);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(FriendlyError.Explain(ex));
        }
    }

    static void ParseStreamEvent(
        string provider,
        string data,
        StringBuilder contentSb,
        Action<string>? onReasoningDelta,
        Action<string>? onContentDelta,
        ref string? geminiBlockReason) {
        try {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (provider == AppSettings.AiGemini) {
                if (root.TryGetProperty("candidates", out var cands) && cands.ValueKind == JsonValueKind.Array && cands.GetArrayLength() > 0) {
                    var first = cands[0];
                    if (first.TryGetProperty("finishReason", out var frEl) && frEl.ValueKind == JsonValueKind.String) {
                        string fr = (frEl.GetString() ?? "").Trim();
                        if (fr.Length > 0 && !fr.Equals("STOP", StringComparison.OrdinalIgnoreCase))
                            geminiBlockReason = GeminiBlockReasonMessage(fr);
                    }
                    if (first.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object
                        && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array) {
                        foreach (var part in parts.EnumerateArray()) {
                            bool isThought = part.TryGetProperty("thought", out var thEl) && thEl.ValueKind == JsonValueKind.True;
                            if (part.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String) {
                                string chunk = tEl.GetString() ?? "";
                                if (chunk.Length == 0) continue;
                                if (isThought) onReasoningDelta?.Invoke(chunk);
                                else {
                                    contentSb.Append(chunk);
                                    onContentDelta?.Invoke(chunk);
                                }
                            }
                        }
                    }
                } else if (root.TryGetProperty("promptFeedback", out var fb) && fb.ValueKind == JsonValueKind.Object
                    && fb.TryGetProperty("blockReason", out var brEl) && brEl.ValueKind == JsonValueKind.String) {
                    string br = (brEl.GetString() ?? "").Trim();
                    if (br.Length > 0) geminiBlockReason = GeminiBlockReasonMessage(br);
                }
                return;
            }

            if (provider == AppSettings.AiAnthropic) {
                if (root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                    && typeEl.GetString() == "content_block_delta"
                    && root.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object) {
                    string deltaType = delta.TryGetProperty("type", out var dt) && dt.ValueKind == JsonValueKind.String ? (dt.GetString() ?? "") : "";
                    if (deltaType == "thinking_delta" && delta.TryGetProperty("thinking", out var th) && th.ValueKind == JsonValueKind.String) {
                        string chunk = th.GetString() ?? "";
                        if (chunk.Length > 0) onReasoningDelta?.Invoke(chunk);
                    } else if (deltaType == "text_delta" && delta.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String) {
                        string chunk = tx.GetString() ?? "";
                        if (chunk.Length > 0) {
                            contentSb.Append(chunk);
                            onContentDelta?.Invoke(chunk);
                        }
                    }
                }
                return;
            }

            // OpenAI / DeepSeek / OpenAI-compatible
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0) {
                var first = choices[0];
                if (first.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object) {
                    if (delta.TryGetProperty("reasoning_content", out var rcEl) && rcEl.ValueKind == JsonValueKind.String) {
                        string rc = rcEl.GetString() ?? "";
                        if (rc.Length > 0) onReasoningDelta?.Invoke(rc);
                    } else if (delta.TryGetProperty("reasoning", out var rEl) && rEl.ValueKind == JsonValueKind.String) {
                        string r = rEl.GetString() ?? "";
                        if (r.Length > 0) onReasoningDelta?.Invoke(r);
                    }
                    if (delta.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String) {
                        string c = cEl.GetString() ?? "";
                        if (c.Length > 0) {
                            contentSb.Append(c);
                            onContentDelta?.Invoke(c);
                        }
                    }
                }
            }
        } catch {
            // Ignore malformed keep-alive or partial SSE JSON chunks
        }
    }

    static HttpRequestMessage BuildRequest(AiConfig config, string systemPrompt, string userPrompt, bool jsonMode, int? maxTokens = null, bool stream = false, bool omitTemperature = false) {
        string model = config.EffectiveModel;
        if (config.Provider == AppSettings.AiGemini) {
            string action = stream ? "streamGenerateContent?alt=sse" : "generateContent";
            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:{action}";
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("x-goog-api-key", config.ApiKey);
            byte[] json = WriteJson(w => {
                w.WriteStartObject();
                if (!string.IsNullOrWhiteSpace(systemPrompt)) {
                    w.WritePropertyName("system_instruction");
                    w.WriteStartObject();
                    w.WritePropertyName("parts");
                    w.WriteStartArray();
                    w.WriteStartObject();
                    w.WriteString("text", systemPrompt);
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WritePropertyName("contents");
                w.WriteStartArray();
                w.WriteStartObject();
                w.WriteString("role", "user");
                w.WritePropertyName("parts");
                w.WriteStartArray();
                w.WriteStartObject();
                w.WriteString("text", userPrompt);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndArray();
                w.WritePropertyName("generationConfig");
                w.WriteStartObject();
                if (!omitTemperature) w.WriteNumber("temperature", 0.2);
                if (maxTokens is > 0) w.WriteNumber("maxOutputTokens", maxTokens.Value);
                if (jsonMode) w.WriteString("responseMimeType", "application/json");
                if (config.EffectiveEffort.Length > 0) {
                    w.WritePropertyName("thinkingConfig");
                    w.WriteStartObject();
                    w.WriteString("thinkingLevel", config.EffectiveEffort.ToUpperInvariant());
                    w.WriteEndObject();
                }
                w.WriteEndObject();
                w.WriteEndObject();
            });
            req.Content = new ByteArrayContent(json);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return req;
        }

        if (config.Provider == AppSettings.AiAnthropic) {
            var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            req.Headers.Add("x-api-key", config.ApiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            int tokens = maxTokens is > 0 ? maxTokens.Value : 8192;
            bool skipAnthropicTemp = omitTemperature || ShouldOmitAnthropicTemperature(model, config.EffectiveEffort);
            byte[] json = WriteJson(w => {
                w.WriteStartObject();
                w.WriteString("model", model);
                w.WriteNumber("max_tokens", tokens);
                if (!skipAnthropicTemp) w.WriteNumber("temperature", 0.2);
                if (stream) w.WriteBoolean("stream", true);
                if (!string.IsNullOrWhiteSpace(systemPrompt)) w.WriteString("system", systemPrompt);
                if (config.EffectiveEffort.Length > 0) {
                    w.WritePropertyName("output_config");
                    w.WriteStartObject();
                    w.WriteString("effort", config.EffectiveEffort);
                    w.WriteEndObject();
                }
                w.WritePropertyName("messages");
                w.WriteStartArray();
                w.WriteStartObject();
                w.WriteString("role", "user");
                w.WriteString("content", userPrompt);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            });
            req.Content = new ByteArrayContent(json);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return req;
        }

        // OpenAI, DeepSeek, Grok, OpenRouter, or Custom (OpenAI-compatible, e.g. local Ollama)
        string chatUrl = config.Provider switch {
            AppSettings.AiOpenAi => "https://api.openai.com/v1/chat/completions",
            AppSettings.AiDeepSeek => DeepSeekBase + "/v1/chat/completions",
            AppSettings.AiGrok => "https://api.x.ai/v1/chat/completions",
            AppSettings.AiOpenRouter => "https://openrouter.ai/api/v1/chat/completions",
            _ => NormalizeOpenAiEndpoint(config.Endpoint),
        };
        var openReq = new HttpRequestMessage(HttpMethod.Post, chatUrl);
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
            openReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        if (config.Provider == AppSettings.AiOpenRouter) {
            openReq.Headers.TryAddWithoutValidation("HTTP-Referer", "https://mudawnlab.com");
            openReq.Headers.TryAddWithoutValidation("X-Title", "Album Player");
        }
        bool openAiReasoning = config.Provider == AppSettings.AiOpenAi && IsOpenAiReasoningModel(model);
        bool deepSeekReasoning = config.Provider == AppSettings.AiDeepSeek && config.Thinks;
        bool skipOpenAiTemp = omitTemperature || openAiReasoning || deepSeekReasoning;
        byte[] openJson = WriteJson(w => {
            w.WriteStartObject();
            w.WriteString("model", model);
            if (!skipOpenAiTemp) w.WriteNumber("temperature", 0.2);
            if (maxTokens is > 0) {
                if (openAiReasoning) w.WriteNumber("max_completion_tokens", maxTokens.Value);
                else w.WriteNumber("max_tokens", maxTokens.Value);
            }
            if (config.EffectiveEffort.Length > 0) {
                w.WriteString("reasoning_effort", config.EffectiveEffort);
            }
            if (config.Provider == AppSettings.AiDeepSeek) {
                w.WritePropertyName("thinking");
                w.WriteStartObject();
                w.WriteString("type", deepSeekReasoning ? "enabled" : "disabled");
                w.WriteEndObject();
            }
            if (stream) w.WriteBoolean("stream", true);
            if (jsonMode && config.Provider is AppSettings.AiOpenAi or AppSettings.AiDeepSeek or AppSettings.AiGrok or AppSettings.AiOpenRouter) {
                w.WritePropertyName("response_format");
                w.WriteStartObject();
                w.WriteString("type", "json_object");
                w.WriteEndObject();
            }
            w.WritePropertyName("messages");
            w.WriteStartArray();
            if (!string.IsNullOrWhiteSpace(systemPrompt)) {
                w.WriteStartObject();
                w.WriteString("role", "system");
                w.WriteString("content", systemPrompt);
                w.WriteEndObject();
            }
            w.WriteStartObject();
            w.WriteString("role", "user");
            w.WriteString("content", userPrompt);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        });
        openReq.Content = new ByteArrayContent(openJson);
        openReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return openReq;
    }

    static string NormalizeOpenAiEndpoint(string raw) {
        string url = (raw ?? "").Trim().TrimEnd('/');
        if (url.Length == 0) return "";
        url = EnsureHttpScheme(url);
        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return url;
        if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return url + "/chat/completions";
        return url + "/v1/chat/completions";
    }

    /// <summary>
    /// Adds a scheme to an address typed without one: plain http for this PC and the home network
    /// (where local servers such as Ollama or LM Studio usually have no certificate), https for everything else.
    /// Shared with <see cref="SttClient"/> so both kinds of server address follow the same rule.
    /// </summary>
    internal static string EnsureHttpScheme(string url) {
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return url;
        return (IsLocalHostAddress(url) ? "http://" : "https://") + url;
    }

    internal static bool IsLocalHostAddress(string hostAndPath) {
        string authority = hostAndPath;
        int slash = authority.IndexOfAny(['/', '?', '#']);
        if (slash >= 0) authority = authority[..slash];
        string host;
        if (authority.StartsWith('[')) {
            int close = authority.IndexOf(']');
            host = close > 0 ? authority[1..close] : authority[1..];
        } else {
            int colon = authority.IndexOf(':');
            host = colon >= 0 ? authority[..colon] : authority;
        }
        if (host.Length == 0) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            return true;
        if (IPAddress.TryParse(host, out var ip)) {
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) {
                byte[] b = ip.GetAddressBytes();
                return b[0] == 10                                  // 10.0.0.0/8
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)   // 172.16.0.0/12
                    || (b[0] == 192 && b[1] == 168)                // 192.168.0.0/16
                    || (b[0] == 169 && b[1] == 254);               // 169.254.0.0/16 (link-local)
            }
            return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        }
        // A name with no dot (another PC or a container on the home network) is never a public site.
        return !host.Contains('.');
    }

    static byte[] WriteJson(Action<Utf8JsonWriter> write) {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer)) write(writer);
        return buffer.WrittenSpan.ToArray();
    }

    static (string? Text, string? BlockReason) ExtractText(string provider, string body) {
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (provider == AppSettings.AiGemini) {
                if (root.TryGetProperty("candidates", out var cands) && cands.ValueKind == JsonValueKind.Array && cands.GetArrayLength() > 0) {
                    var first = cands[0];
                    string finishReason = first.TryGetProperty("finishReason", out var frEl) && frEl.ValueKind == JsonValueKind.String
                        ? (frEl.GetString() ?? "").Trim()
                        : "";
                    string extracted = "";
                    if (first.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object
                        && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array) {
                        var sb = new StringBuilder();
                        foreach (var part in parts.EnumerateArray())
                            if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                        extracted = sb.ToString();
                    }
                    if (!string.IsNullOrWhiteSpace(extracted)) return (extracted, null);
                    if (finishReason.Length > 0 && !finishReason.Equals("STOP", StringComparison.OrdinalIgnoreCase))
                        return (null, GeminiBlockReasonMessage(finishReason));
                    return (null, null);
                }
                if (root.TryGetProperty("promptFeedback", out var fb) && fb.ValueKind == JsonValueKind.Object
                    && fb.TryGetProperty("blockReason", out var brEl) && brEl.ValueKind == JsonValueKind.String) {
                    string blockReason = (brEl.GetString() ?? "").Trim();
                    if (blockReason.Length > 0) return (null, GeminiBlockReasonMessage(blockReason));
                }
                return (null, null);
            }
            if (provider == AppSettings.AiAnthropic) {
                if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array) {
                    var sb = new StringBuilder();
                    foreach (var b in blocks.EnumerateArray())
                        if (b.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                    return (sb.ToString(), null);
                }
                return (null, null);
            }
            // OpenAI / DeepSeek / OpenAI-compatible
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0) {
                if (choices[0].TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object
                    && msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    return (content.GetString(), null);
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        return (null, null);
    }

    static string GeminiBlockReasonMessage(string reason) => reason.ToUpperInvariant() switch {
        "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "SPII" or "IMAGE_SAFETY" =>
            L.PF("Gemini 안전 필터에 걸려 응답이 차단되었어요 ({0}). 다른 AI 제공자를 쓰거나 내용을 확인해 주세요.",
                "Blocked by Gemini safety filter ({0}). Try another AI provider or check the content.", reason),
        "RECITATION" =>
            L.P("Gemini 저작권·인용 필터에 걸려 응답이 차단되었어요 (RECITATION).",
                "Blocked by Gemini recitation/copyright filter (RECITATION)."),
        "MAX_TOKENS" =>
            L.P("Gemini 응답 길이 한도(MAX_TOKENS)를 넘어 내용이 잘렸어요.",
                "Gemini response exceeded the maximum token limit (MAX_TOKENS)."),
        _ =>
            L.PF("Gemini가 응답을 완료하지 못했어요 (사유: {0}).",
                "Gemini did not complete the response (reason: {0}).", reason),
    };

    static async Task<AiResult> SendChatGptResponsesAsync(
        AiConfig config,
        string systemPrompt,
        string userPrompt,
        int timeoutSeconds,
        Action<string>? onReasoningDelta,
        Action<string>? onContentDelta,
        CancellationToken ct) {
        string model = config.EffectiveModel;
        string effort = config.EffectiveEffort;
        int totalSec = Math.Clamp(timeoutSeconds, 30, 600);
        const int IdleReadSeconds = 180;
        bool refreshed = false;

        try {
            using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            totalCts.CancelAfter(TimeSpan.FromSeconds(totalSec));

            while (true) {
                string token = config.Paths != null
                    ? await ChatGptOAuth.GetAccessTokenAsync(config.Paths, totalCts.Token).ConfigureAwait(false)
                    : config.ApiKey;
                if (string.IsNullOrWhiteSpace(token)) {
                    return AiResult.Fail(L.P(
                        "ChatGPT 로그인이 만료됐어요. 설정에서 [ChatGPT로 로그인]을 다시 눌러 주세요.",
                        "ChatGPT sign-in expired. Please click [Sign in with ChatGPT] in Settings again."));
                }

                byte[] reqJson = WriteJson(w => {
                    w.WriteStartObject();
                    w.WriteString("model", model);
                    w.WriteBoolean("store", false);
                    w.WriteBoolean("stream", true);
                    if (!string.IsNullOrWhiteSpace(systemPrompt))
                        w.WriteString("instructions", systemPrompt);
                    if (effort.Length > 0) {
                        w.WritePropertyName("reasoning");
                        w.WriteStartObject();
                        w.WriteString("effort", effort);
                        w.WriteEndObject();
                    }
                    w.WritePropertyName("input");
                    w.WriteStartArray();
                    w.WriteStartObject();
                    w.WriteString("role", "user");
                    w.WritePropertyName("content");
                    w.WriteStartArray();
                    w.WriteStartObject();
                    w.WriteString("type", "input_text");
                    w.WriteString("text", userPrompt);
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                });

                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                req.Content = new ByteArrayContent(reqJson);
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

                using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, totalCts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) {
                    string errBody = await resp.Content.ReadAsStringAsync(totalCts.Token).ConfigureAwait(false);
                    if (SaysNoSuchModel(resp.StatusCode, errBody)) return MissingModel(config);
                    var (errCode, errParam, _) = ExtractChatGptErrorFields(errBody);
                    if (errCode == "subscription_sharing_unsupported_capability" && effort.Length > 0 && errParam.Contains("reasoning", StringComparison.OrdinalIgnoreCase)) {
                        effort = "";
                        continue;
                    }
                    if (resp.StatusCode == HttpStatusCode.BadRequest && effort.Length > 0) {
                        effort = "";
                        continue;
                    }
                    if (resp.StatusCode == HttpStatusCode.Unauthorized && !refreshed && config.Paths != null && errCode != "subscription_sharing_invalid_user") {
                        refreshed = true;
                        if (await ChatGptOAuth.RefreshNowAsync(config.Paths, totalCts.Token).ConfigureAwait(false))
                            continue;
                    }
                    bool transient = resp.StatusCode is HttpStatusCode.BadGateway
                        or HttpStatusCode.ServiceUnavailable
                        or HttpStatusCode.GatewayTimeout;
                    return AiResult.Fail(FriendlyChatGptError(resp.StatusCode, errBody), transient);
                }

                string? mediaType = resp.Content.Headers.ContentType?.MediaType;
                if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase)) {
                    string body = await resp.Content.ReadAsStringAsync(totalCts.Token).ConfigureAwait(false);
                    string extracted = ExtractResponsesOutputText(body);
                    if (string.IsNullOrWhiteSpace(extracted))
                        return AiResult.Fail(L.P("ChatGPT 응답에서 내용을 읽지 못했어요.", "Could not read text from the ChatGPT response."));
                    onContentDelta?.Invoke(extracted);
                    return AiResult.Success(extracted.Trim());
                }

                using var stream = await resp.Content.ReadAsStreamAsync(totalCts.Token).ConfigureAwait(false);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var contentSb = new StringBuilder(4096);
                string finalOutputText = "";
                string failCode = "";
                string failMsg = "";
                string incompleteReason = "";

                while (true) {
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(totalCts.Token);
                    readCts.CancelAfter(TimeSpan.FromSeconds(IdleReadSeconds));
                    string? line = await reader.ReadLineAsync(readCts.Token).ConfigureAwait(false);
                    if (line == null) break;
                    if (line.Length == 0 || line[0] == ':') continue;
                    if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                    string data = line[5..].Trim();
                    if (data.Length == 0 || data == "[DONE]") continue;

                    try {
                        using var doc = JsonDocument.Parse(data);
                        var root = doc.RootElement;
                        string evType = root.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String ? (tEl.GetString() ?? "") : "";
                        if (evType == "response.output_text.delta") {
                            if (root.TryGetProperty("delta", out var dEl) && dEl.ValueKind == JsonValueKind.String) {
                                string chunk = dEl.GetString() ?? "";
                                if (chunk.Length > 0) {
                                    contentSb.Append(chunk);
                                    onContentDelta?.Invoke(chunk);
                                }
                            }
                        } else if (evType == "response.reasoning_summary_text.delta") {
                            if (root.TryGetProperty("delta", out var dEl) && dEl.ValueKind == JsonValueKind.String) {
                                string chunk = dEl.GetString() ?? "";
                                if (chunk.Length > 0) onReasoningDelta?.Invoke(chunk);
                            }
                        } else if (evType == "response.completed") {
                            if (root.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.Object) {
                                finalOutputText = ExtractResponsesOutputTextFromElement(respEl);
                            }
                        } else if (evType == "response.failed") {
                            if (root.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.Object
                                && respEl.TryGetProperty("error", out var eEl) && eEl.ValueKind == JsonValueKind.Object) {
                                failCode = eEl.TryGetProperty("code", out var cEl) && cEl.ValueKind == JsonValueKind.String ? (cEl.GetString() ?? "") : "";
                                failMsg = eEl.TryGetProperty("message", out var mEl) && mEl.ValueKind == JsonValueKind.String ? (mEl.GetString() ?? "") : "";
                            }
                        } else if (evType == "response.incomplete") {
                            if (root.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.Object
                                && respEl.TryGetProperty("incomplete_details", out var incEl) && incEl.ValueKind == JsonValueKind.Object
                                && incEl.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String) {
                                incompleteReason = rEl.GetString() ?? "incomplete";
                            }
                        } else if (evType == "error") {
                            failCode = root.TryGetProperty("code", out var cEl) && cEl.ValueKind == JsonValueKind.String ? (cEl.GetString() ?? "") : "";
                            failMsg = root.TryGetProperty("message", out var mEl) && mEl.ValueKind == JsonValueKind.String ? (mEl.GetString() ?? "") : "";
                        }
                    } catch {
                        // Ignore keep-alive or malformed SSE chunks
                    }
                }

                if (failCode.Length > 0 || failMsg.Length > 0) {
                    var status = failCode == "subscription_sharing_usage_limit_exceeded" ? HttpStatusCode.TooManyRequests : HttpStatusCode.InternalServerError;
                    bool transient = failCode is "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable" or "server_error" or "rate_limit_exceeded";
                    return AiResult.Fail(FriendlyChatGptErrorCode(status, failCode, failMsg), transient);
                }

                string resultText = (finalOutputText.Length > 0 ? finalOutputText : contentSb.ToString()).Trim();
                if (resultText.Length == 0) {
                    if (incompleteReason.Length > 0)
                        return AiResult.Fail(L.PF("ChatGPT 응답이 끝까지 오지 않았어요 ({0}). 다시 시도해 주세요.", "ChatGPT response was incomplete ({0}). Please try again.", incompleteReason));
                    return AiResult.Fail(L.P("ChatGPT 응답에서 내용을 읽지 못했어요.", "Could not read text from the ChatGPT response."));
                }
                return AiResult.Success(resultText);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return AiResult.Fail(L.P("요청을 취소했어요.", "Request cancelled."));
        } catch (OperationCanceledException) {
            return AiResult.Fail(L.P("응답 시간이 너무 오래 걸려 중단했어요. 잠시 뒤 다시 시도해 주세요.", "The request timed out. Please try again in a moment."), transient: true);
        } catch (HttpRequestException ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(L.P("네트워크에 연결하지 못했어요. 인터넷 연결을 확인해 주세요.", "Could not connect to the network. Please check your internet connection."), transient: true);
        } catch (IOException ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(L.P("네트워크 연결이 중간에 끊겼어요. 잠시 뒤 다시 시도해 주세요.", "The network stream was interrupted. Please try again in a moment."), transient: true);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return AiResult.Fail(FriendlyError.Explain(ex));
        }
    }

    static string ExtractResponsesOutputText(string body) {
        try {
            using var doc = JsonDocument.Parse(body);
            return ExtractResponsesOutputTextFromElement(doc.RootElement);
        } catch {
            return "";
        }
    }

    static string ExtractResponsesOutputTextFromElement(JsonElement root) {
        var sb = new StringBuilder();
        if (root.TryGetProperty("output_text", out var direct) && direct.ValueKind == JsonValueKind.String) {
            string s = direct.GetString() ?? "";
            if (s.Length > 0) return s;
        }
        if (root.TryGetProperty("output", out var outArr) && outArr.ValueKind == JsonValueKind.Array) {
            foreach (var item in outArr.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (item.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String && tEl.GetString() == "message"
                    && item.TryGetProperty("content", out var cs) && cs.ValueKind == JsonValueKind.Array) {
                    foreach (var c in cs.EnumerateArray()) {
                        if (c.ValueKind != JsonValueKind.Object) continue;
                        if (c.TryGetProperty("type", out var ctEl) && ctEl.ValueKind == JsonValueKind.String && ctEl.GetString() == "output_text"
                            && c.TryGetProperty("text", out var txEl) && txEl.ValueKind == JsonValueKind.String) {
                            sb.Append(txEl.GetString());
                        }
                    }
                }
            }
        }
        return sb.ToString();
    }

    static (string Code, string Param, string Message) ExtractChatGptErrorFields(string body) {
        if (string.IsNullOrWhiteSpace(body)) return ("", "", "");
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object) {
                string code = err.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? (c.GetString() ?? "") : "";
                if (code.Length == 0 && err.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String) code = t.GetString() ?? "";
                string param = err.TryGetProperty("param", out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";
                string msg = err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? Shorten(m.GetString() ?? "") : "";
                return (code, param, msg);
            }
        } catch { }
        return ("", "", ExtractErrorMessage(body));
    }

    static string FriendlyChatGptError(HttpStatusCode status, string body) {
        var (code, _, msg) = ExtractChatGptErrorFields(body);
        return FriendlyChatGptErrorCode(status, code, msg);
    }

    static string FriendlyChatGptErrorCode(HttpStatusCode status, string code, string msg) {
        if (code == "subscription_sharing_usage_limit_exceeded" || status == HttpStatusCode.TooManyRequests) {
            return L.P(
                "ChatGPT 요금제 사용량이 다 찼어요. 다른 결제로 자동 전환하지 않으니, ChatGPT 사용량 관리(https://chatgpt.com/settings/usage)에서 확인해 주세요.",
                "Your ChatGPT plan usage limit was reached. Album Player will not switch billing automatically—check your usage at https://chatgpt.com/settings/usage.");
        }
        if (code == "subscription_sharing_user_not_eligible") {
            return L.P(
                "이 ChatGPT 계정(또는 워크스페이스)은 외부 앱에서 요금제 사용을 지원하지 않아요. 설정에서 [API 키 사용]을 골라 주세요.",
                "This ChatGPT account or workspace is not eligible for plan usage in external apps. Please select [Use API key] in Settings.");
        }
        if (code == "subscription_sharing_invalid_user" || status == HttpStatusCode.Unauthorized) {
            return L.P(
                "ChatGPT 로그인이 만료됐어요. 설정에서 [ChatGPT로 로그인]을 다시 눌러 주세요.",
                "Your ChatGPT sign-in expired. Please click [Sign in with ChatGPT] in Settings again.");
        }
        if (code.StartsWith("chatpass_v2_", StringComparison.OrdinalIgnoreCase)) {
            return L.P(
                "ChatGPT 요금제 사용 권한이 부족해요. 설정에서 다시 로그인해 주세요.",
                "Missing ChatGPT plan usage permission. Please sign in again in Settings.");
        }
        if (status == HttpStatusCode.ServiceUnavailable || code is "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable") {
            return L.P(
                "ChatGPT 요금제 확인이 잠시 원활하지 않아요. 조금 뒤 다시 시도해 주세요.",
                "ChatGPT plan status is temporarily unavailable. Please try again shortly.");
        }
        return L.PF("ChatGPT가 응답하지 못했어요 ({0}).", "ChatGPT could not respond ({0}).", (int)status)
            + (msg.Length > 0 ? " " + msg : "");
    }

    internal static AiServiceIssue ServiceIssue(HttpStatusCode? status, bool limited) => status switch {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiServiceIssue.Access,
        HttpStatusCode.TooManyRequests when limited => AiServiceIssue.Limit,
        HttpStatusCode.PaymentRequired or HttpStatusCode.TooManyRequests => AiServiceIssue.Credit,
        HttpStatusCode.NotFound => AiServiceIssue.Model,
        _ => AiServiceIssue.None
    };

    static string FriendlyHttpError(HttpStatusCode status, string body, string key) {
        string Detail() {
            string detail = ExtractErrorMessage(body, key);
            return detail.Length == 0 ? "" : " " + detail;
        }
        return status switch {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => L.P(
                "API 키가 올바르지 않거나 권한이 없어요. 키를 다시 확인해 주세요.",
                "The API key is invalid or unauthorized. Please check your key."),
            HttpStatusCode.PaymentRequired => L.P(
                "이 AI 서비스의 잔액이 없어요. 그 서비스에서 충전한 뒤 다시 시도해 주세요.",
                "This AI service has no balance left. Top it up there and try again."),
            HttpStatusCode.TooManyRequests => L.P(
                "요청이 많습니다. 잠시 뒤 다시 시도하세요.",
                "Too many requests. Try again shortly."),
            HttpStatusCode.NotFound => L.P(
                "모델 이름이나 서버 주소를 찾지 못했어요. 모델 이름과 주소를 확인해 주세요.",
                "Model or endpoint not found. Please check the model name and URL."),
            _ => L.PF("서버 오류({0})입니다. 잠시 뒤 다시 시도하세요.", "Server error {0}. Try again later.", (int)status) + Detail(),
        };
    }

    static string ExtractErrorMessage(string body, string key = "") {
        string Safe(string value) => Shorten(string.IsNullOrWhiteSpace(key) ? value : value.Replace(key.Trim(), "•••", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(body)) return "";
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.String) return Safe(doc.RootElement.GetString() ?? "");
            if (doc.RootElement.TryGetProperty("error", out var err)) {
                if (err.ValueKind == JsonValueKind.String) return Safe(err.GetString() ?? "");
                if (err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String) return Safe(msg.GetString() ?? "");
            }
            if (doc.RootElement.TryGetProperty("message", out var top) && top.ValueKind == JsonValueKind.String)
                return Safe(top.GetString() ?? "");
        } catch (JsonException) { return body.TrimStart().StartsWith('<') ? "" : Safe(body); }
        catch (InvalidOperationException) { }
        return "";
    }

    static string Shorten(string s) {
        s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length > 140 ? s[..140] + "…" : s;
    }

    /// <summary>Strips optional ```json ... ``` fences around a JSON object or array returned by an LLM.</summary>
    public static string UnwrapJson(string raw) {
        string s = (raw ?? "").Trim();
        if (s.StartsWith("```", StringComparison.Ordinal)) {
            int firstNl = s.IndexOf('\n');
            if (firstNl >= 0) s = s[(firstNl + 1)..];
            int endFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (endFence >= 0) s = s[..endFence];
            s = s.Trim();
        }
        int objStart = s.IndexOf('{');
        int arrStart = s.IndexOf('[');
        if (arrStart >= 0 && (objStart < 0 || arrStart < objStart)) {
            int arrEnd = s.LastIndexOf(']');
            if (arrEnd > arrStart) return s[arrStart..(arrEnd + 1)];
        }
        if (objStart >= 0) {
            int objEnd = s.LastIndexOf('}');
            if (objEnd > objStart) return s[objStart..(objEnd + 1)];
        }
        return s;
    }
}
