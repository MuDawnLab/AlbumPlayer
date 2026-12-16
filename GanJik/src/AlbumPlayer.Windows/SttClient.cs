using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

public sealed record SttConfig(string Provider, string ApiKey, string Model, string Endpoint, string Language) {
    /// <summary>The model sent: the one chosen, or the provider's default when none is chosen or the one kept is another
    /// provider's (one setting holds the model for whichever provider is chosen).</summary>
    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) || !SttClient.ModelFits(Provider, Model.Trim())
        ? AppSettings.DefaultSttModelFor(Provider) : Model.Trim();
    public bool IsReady => Provider switch {
        AppSettings.SttOff => false,
        AppSettings.SttCustom => !string.IsNullOrWhiteSpace(Endpoint),
        _ => !string.IsNullOrWhiteSpace(ApiKey),
    };
}

public sealed record SttResult(bool Ok, SttChunkResult? Chunk, string Error, HttpStatusCode? StatusCode = null) {
    public AiServiceIssue Issue => AiClient.ServiceIssue(StatusCode, RateLimited);
    /// <summary>How long the service asked to wait (429), null when it did not say.</summary>
    public double? RetryAfterSec { get; init; }
    /// <summary>Too many requests for now: sent again after a wait it goes through (an empty balance is not this).</summary>
    public bool RateLimited { get; init; }
    /// <summary>A passing fault of the line or the server: worth sending once more.</summary>
    public bool Passing { get; init; }
    public static SttResult Success(SttChunkResult chunk) => new(true, chunk, "", HttpStatusCode.OK);
    public static SttResult Fail(string error, HttpStatusCode? statusCode = null) => new(false, null, error, statusCode);
}

/// <summary>
/// Native AOT-safe HTTP client for Deepgram (/v1/listen), Groq Whisper, OpenAI Whisper, and
/// OpenAI-compatible /audio/transcriptions endpoints (such as local whisper.cpp).
/// Sends audio only (never video frames), uses JsonDocument exclusively (zero reflection),
/// UseCookies = false, explicit timeouts, and CancellationToken support.
/// </summary>
public static class SttClient {
    public static void Warm(SttConfig config, CancellationToken stop) => AiClient.WarmRoot(config.Provider switch {
        AppSettings.SttDeepgram => "https://api.deepgram.com",
        AppSettings.SttOpenAi => "https://api.openai.com",
        AppSettings.SttGroq => "https://api.groq.com",
        _ => null
    }, stop);

    static readonly string[] AllProviders = [
        AppSettings.SttDeepgram,
        AppSettings.SttGroq,
        AppSettings.SttOpenAi,
        AppSettings.SttCustom,
    ];

    // Offered when Deepgram's own list can't be read.
    static readonly string[] DeepgramModels = [
        "nova-3",
        "nova-2",
        "nova-2-general",
        "whisper-large",
    ];

    /// <summary>False for a model name that clearly belongs to another of the built-in providers (Groq's and OpenAI's
    /// Whisper names on Deepgram, Deepgram's Nova on the others). A custom server takes any name.</summary>
    public static bool ModelFits(string provider, string model) {
        if (model.Length == 0) return true;
        bool nova = model.StartsWith("nova", StringComparison.OrdinalIgnoreCase);
        bool openAiStyle = model.StartsWith("whisper-large-v3", StringComparison.OrdinalIgnoreCase)
            || model.Equals("whisper-1", StringComparison.OrdinalIgnoreCase)
            || model.StartsWith("distil-whisper", StringComparison.OrdinalIgnoreCase)
            || model.Contains("transcribe", StringComparison.OrdinalIgnoreCase);
        return provider switch {
            AppSettings.SttDeepgram => !openAiStyle,
            AppSettings.SttGroq or AppSettings.SttOpenAi => !nova,
            _ => true,
        };
    }

    public static SttConfig CurrentConfig(SettingsSnapshot settings, string? keyFilePath) {
        string provider = settings.Get(AppSettings.SttProvider);
        string model = settings.Get(AppSettings.SttModel);
        string endpoint = settings.Get(AppSettings.SttEndpoint);
        string language = settings.Get(AppSettings.SttLanguage);
        string key = AiSecretStore.LoadKey(keyFilePath);
        return new SttConfig(provider, key, model, endpoint, language);
    }

    public static SttConfig CurrentConfig(
        SettingsSnapshot settings,
        AppPaths? paths,
        string? providerOverride = null,
        string? modelOverride = null,
        string? languageOverride = null) {
        string provider = string.IsNullOrWhiteSpace(providerOverride) ? settings.Get(AppSettings.SttProvider) : providerOverride;
        string model = modelOverride ?? settings.Get(AppSettings.SttModel);
        string endpoint = settings.Get(AppSettings.SttEndpoint);
        string language = languageOverride ?? settings.Get(AppSettings.SttLanguage);
        string key = AiSecretStore.LoadKey(paths?.SttKeyFileFor(provider));
        return new SttConfig(provider, key, model, endpoint, language);
    }

    public static bool IsReady(SettingsSnapshot settings, string? keyFilePath) {
        string provider = settings.Get(AppSettings.SttProvider);
        if (provider == AppSettings.SttOff) return false;
        if (provider == AppSettings.SttCustom) return !string.IsNullOrWhiteSpace(settings.Get(AppSettings.SttEndpoint));
        return AiSecretStore.HasKey(keyFilePath);
    }

    public static bool IsProviderReady(SettingsSnapshot settings, AppPaths? paths, string provider) {
        if (provider == AppSettings.SttOff) return false;
        if (provider == AppSettings.SttCustom) return !string.IsNullOrWhiteSpace(settings.Get(AppSettings.SttEndpoint));
        return AiSecretStore.HasKey(paths?.SttKeyFileFor(provider));
    }

    public static bool IsReady(SettingsSnapshot settings, AppPaths? paths) =>
        IsProviderReady(settings, paths, settings.Get(AppSettings.SttProvider));

    public static string? FirstReadyProvider(SettingsSnapshot settings, AppPaths? paths) {
        foreach (string p in AllProviders) {
            if (IsProviderReady(settings, paths, p)) return p;
        }
        return null;
    }

    public static bool IsAnyReady(SettingsSnapshot settings, AppPaths? paths) =>
        FirstReadyProvider(settings, paths) != null;

    public static async Task<AiModelsResult> ListModelsAsync(SttConfig config, CancellationToken ct = default) {
        if (!config.IsReady) {
            return AiModelsResult.Fail(AiConnectTexts.ModelsNeedKey.Now);
        }
        if (config.Provider == AppSettings.SttDeepgram) {
            return await ListDeepgramModelsAsync(config.ApiKey, ct).ConfigureAwait(false);
        }
        string url = config.Provider switch {
            AppSettings.SttGroq => "https://api.groq.com/openai/v1/models",
            AppSettings.SttOpenAi => "https://api.openai.com/v1/models",
            _ => AiClient.NormalizeModelsEndpoint(config.Endpoint),
        };
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _)) {
            return AiModelsResult.Fail(AiConnectTexts.ModelsInvalidUrl.Now);
        }
        try {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(config.ApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            using var response = await AiClient.Client.SendAsync(req, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return AiModelsResult.Fail(FriendlyHttpError(config.Provider, response.StatusCode, body)) with { Status = response.StatusCode };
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

    // Deepgram's list of its public speech-to-text models: GET /v1/models with "Token <key>"; the answer's "stt" items
    // carry canonical_name (the name /v1/listen takes as model=) and whether they take a recorded file (batch). When the
    // list can't be read (offline, a refused key, an answer of another shape) the fixed names are offered instead, with a
    // note that says so.
    static async Task<AiModelsResult> ListDeepgramModelsAsync(string apiKey, CancellationToken ct) {
        string why;
        try {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.deepgram.com/v1/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Token", apiKey.Trim());
            using var response = await AiClient.Client.SendAsync(req, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) {
                var models = ExtractDeepgramModels(body);
                if (models.Count > 0) return AiModelsResult.Success(models);
                ErrorLog.Note("STT", $"Deepgram models: no stt item read ({Shorten(body, 200)})");
                why = "";
            } else {
                ErrorLog.Note("STT", $"Deepgram models HTTP {(int)response.StatusCode}: {Shorten(body, 200)}");
                why = FriendlyHttpError(AppSettings.SttDeepgram, response.StatusCode, body);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return AiModelsResult.Fail(L.P("요청을 취소했어요.", "Request cancelled."));
        } catch (TaskCanceledException) {
            why = AiConnectTexts.ModelsTimeout.Now;
        } catch (HttpRequestException ex) {
            ErrorLog.Quiet(ex);
            why = L.P("네트워크에 연결하지 못했어요. 인터넷 연결이나 서버 주소를 확인해 주세요.", "Could not connect to the network. Check your internet connection or endpoint URL.");
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            why = FriendlyError.Explain(ex);
        }
        return AiModelsResult.Success(DeepgramModels) with { Note = AiConnectTexts.SttDeepgramListFallback.Format(DeepgramModels.Length, why).Trim() };
    }

    static List<string> ExtractDeepgramModels(string body) {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("stt", out var stt) || stt.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var item in stt.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                // A model that only listens live (no batch) can't take the recorded audio this app sends.
                if (item.TryGetProperty("batch", out var batch) && batch.ValueKind == JsonValueKind.False) continue;
                string id = "";
                if (item.TryGetProperty("canonical_name", out var canon) && canon.ValueKind == JsonValueKind.String) id = (canon.GetString() ?? "").Trim();
                if (id.Length == 0 && item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String) id = (name.GetString() ?? "").Trim();
                if (id.Length > 0 && seen.Add(id)) list.Add(id);
            }
        } catch (JsonException ex) {
            ErrorLog.Quiet(ex);
        }
        list.Sort(CompareDeepgramModels);
        return list;
    }

    // The newest general models first (nova-3, then its variants, then nova-2 and its variants), the rest by name.
    static int CompareDeepgramModels(string a, string b) {
        static int Rank(string id) =>
            id.Equals("nova-3", StringComparison.OrdinalIgnoreCase) ? 0
            : id.StartsWith("nova-3", StringComparison.OrdinalIgnoreCase) ? 1
            : id.Equals("nova-2", StringComparison.OrdinalIgnoreCase) ? 2
            : id.StartsWith("nova-2", StringComparison.OrdinalIgnoreCase) ? 3
            : 4;
        int ra = Rank(a), rb = Rank(b);
        return ra != rb ? ra.CompareTo(rb) : StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    static List<string> ExtractModels(string provider, string body) {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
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

            if (provider == AppSettings.SttGroq) {
                var whisper = list.Where(id => id.Contains("whisper", StringComparison.OrdinalIgnoreCase)).ToList();
                if (whisper.Count > 0) {
                    whisper.Sort(CompareSttModels);
                    return whisper;
                }
            } else if (provider == AppSettings.SttOpenAi) {
                var stt = list.Where(id =>
                    id.Contains("whisper", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("transcribe", StringComparison.OrdinalIgnoreCase)).ToList();
                if (stt.Count > 0) {
                    stt.Sort(CompareSttModels);
                    return stt;
                }
            } else {
                list.Sort(CompareSttModels);
                return list;
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        return list;
    }

    static int CompareSttModels(string a, string b) {
        int ra = SttModelRank(a), rb = SttModelRank(b);
        if (ra != rb) return ra.CompareTo(rb);
        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    static int SttModelRank(string id) {
        if (id.Equals("whisper-large-v3-turbo", StringComparison.OrdinalIgnoreCase)) return 0;
        if (id.Equals("whisper-large-v3", StringComparison.OrdinalIgnoreCase)) return 1;
        if (id.Equals("whisper-1", StringComparison.OrdinalIgnoreCase)) return 2;
        if (id.Contains("whisper", StringComparison.OrdinalIgnoreCase)) return 3;
        if (id.Contains("transcribe", StringComparison.OrdinalIgnoreCase)) return 4;
        return 5;
    }

    public static async Task<SttResult> TranscribeAsync(
        SttConfig config,
        string audioFilePath,
        CancellationToken ct = default) {
        if (!config.IsReady) {
            return SttResult.Fail(AiConnectTexts.SttNeedKey.Now);
        }
        if (config.Provider == AppSettings.SttDeepgram) {
            return await TranscribeDeepgramAsync(config, audioFilePath, ct).ConfigureAwait(false);
        }
        string url = config.Provider switch {
            AppSettings.SttGroq => "https://api.groq.com/openai/v1/audio/transcriptions",
            AppSettings.SttOpenAi => "https://api.openai.com/v1/audio/transcriptions",
            _ => NormalizeSttEndpoint(config.Endpoint),
        };
        if (string.IsNullOrWhiteSpace(url)) {
            return SttResult.Fail(L.P("음성 인식 서버 주소가 비어 있어요. 설정에서 주소를 입력해 주세요.", "Speech-to-text endpoint URL is empty. Please enter it in Settings."));
        }

        try {
            int sttTimeoutSec = config.Provider == AppSettings.SttCustom ? 600 : 360;
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(sttTimeoutSec));
            using var form = new MultipartFormDataContent();

            await using var fileStream = new FileStream(audioFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            string fileName = Path.GetFileName(audioFilePath);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "audio.mp3";
            var fileContent = new StreamContent(fileStream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(Path.GetExtension(audioFilePath).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav" : "audio/mpeg");
            fileContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") {
                Name = "\"file\"",
                FileName = "\"" + fileName.Replace("\"", "") + "\"",
            };
            form.Add(fileContent);

            // Standard multipart text fields without Content-Type: text/plain; charset=utf-8
            // so strict OpenAI-compatible / Groq proxies accept them identically to curl -F.
            AddFormField(form, "model", config.EffectiveModel);
            AddFormField(form, "response_format", "verbose_json");
            AddFormField(form, "timestamp_granularities[]", "word");
            AddFormField(form, "timestamp_granularities[]", "segment");
            if (!string.IsNullOrWhiteSpace(config.Language)) {
                AddFormField(form, "language", config.Language.Trim());
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            if (!string.IsNullOrWhiteSpace(config.ApiKey)) {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            }

            using var response = await AiClient.Client.SendAsync(req, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                ErrorLog.Note("STT", $"HTTP {(int)response.StatusCode} ({config.Provider}, model={config.EffectiveModel}): {Shorten(body, 300)}");
                return HttpFailure(config.Provider, response, body);
            }
            var parsed = ParseVerboseJson(body);
            if (parsed == null) {
                ErrorLog.Note("STT", $"ParseVerboseJson failed ({config.Provider}, model={config.EffectiveModel}): {Shorten(body, 300)}");
                return SttResult.Fail(L.P("음성 인식 응답을 읽지 못했어요.", "Could not parse the speech-to-text response."));
            }
            return SttResult.Success(parsed);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return SttResult.Fail(AiConnectTexts.SttCancelled.Now);
        } catch (TaskCanceledException ex) {
            ErrorLog.Note("STT", $"Timeout ({config.Provider}, model={config.EffectiveModel}): {ex.Message}");
            return SttResult.Fail(L.P("음성 인식 응답 시간이 너무 오래 걸려 중단했어요. 잠시 뒤 다시 시도해 주세요.", "Speech-to-text request timed out. Please try again in a moment."));
        } catch (HttpRequestException ex) {
            ErrorLog.Note("STT", $"HttpRequestException ({config.Provider}): {ex.Message}");
            ErrorLog.Quiet(ex);
            return SttResult.Fail(FriendlyError.Explain(ex)) with { Passing = true };
        } catch (Exception ex) {
            ErrorLog.Note("STT", $"Exception ({config.Provider}): {ex.GetType().Name}: {ex.Message}");
            ErrorLog.Quiet(ex);
            return SttResult.Fail(FriendlyError.Explain(ex));
        }
    }

    static async Task<SttResult> TranscribeDeepgramAsync(
        SttConfig config,
        string audioFilePath,
        CancellationToken ct) {
        var urlBuilder = new StringBuilder("https://api.deepgram.com/v1/listen?model=");
        urlBuilder.Append(Uri.EscapeDataString(config.EffectiveModel));
        urlBuilder.Append("&smart_format=true&punctuate=true&utterances=true");
        if (string.IsNullOrWhiteSpace(config.Language)) {
            urlBuilder.Append("&detect_language=true");
        } else {
            urlBuilder.Append("&language=").Append(Uri.EscapeDataString(config.Language.Trim()));
        }
        string url = urlBuilder.ToString();

        try {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(360));

            await using var fileStream = new FileStream(audioFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var content = new StreamContent(fileStream);
            content.Headers.ContentType = new MediaTypeHeaderValue(Path.GetExtension(audioFilePath).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav" : "audio/mpeg");

            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            req.Headers.Authorization = new AuthenticationHeaderValue("Token", config.ApiKey);

            using var response = await AiClient.Client.SendAsync(req, requestTimeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                ErrorLog.Note("STT", $"HTTP {(int)response.StatusCode} (deepgram, model={config.EffectiveModel}): {Shorten(body, 300)}");
                return HttpFailure(config.Provider, response, body);
            }
            var parsed = ParseDeepgramJson(body);
            if (parsed == null) {
                ErrorLog.Note("STT", $"ParseDeepgramJson failed (deepgram, model={config.EffectiveModel}): {Shorten(body, 300)}");
                return SttResult.Fail(L.P("음성 인식 응답을 읽지 못했어요.", "Could not parse the speech-to-text response."));
            }
            return SttResult.Success(parsed);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return SttResult.Fail(AiConnectTexts.SttCancelled.Now);
        } catch (TaskCanceledException ex) {
            ErrorLog.Note("STT", $"Timeout (deepgram, model={config.EffectiveModel}): {ex.Message}");
            return SttResult.Fail(L.P("음성 인식 응답 시간이 너무 오래 걸려 중단했어요. 잠시 뒤 다시 시도해 주세요.", "Speech-to-text request timed out. Please try again in a moment."));
        } catch (HttpRequestException ex) {
            ErrorLog.Note("STT", $"HttpRequestException (deepgram): {ex.Message}");
            ErrorLog.Quiet(ex);
            return SttResult.Fail(FriendlyError.Explain(ex)) with { Passing = true };
        } catch (Exception ex) {
            ErrorLog.Note("STT", $"Exception (deepgram): {ex.GetType().Name}: {ex.Message}");
            ErrorLog.Quiet(ex);
            return SttResult.Fail(FriendlyError.Explain(ex));
        }
    }

    static SttChunkResult? ParseDeepgramJson(string body) {
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Object)
                return null;

            string fullText = "", language = "";
            var words = new List<SttWord>();
            if (results.TryGetProperty("channels", out var channels) && channels.ValueKind == JsonValueKind.Array) {
                foreach (var channel in channels.EnumerateArray()) {
                    if (channel.ValueKind != JsonValueKind.Object) continue;
                    if (channel.TryGetProperty("detected_language", out var dl) && dl.ValueKind == JsonValueKind.String) language = dl.GetString() ?? "";
                    if (!channel.TryGetProperty("alternatives", out var alts) || alts.ValueKind != JsonValueKind.Array) continue;
                    foreach (var alt in alts.EnumerateArray()) {
                        if (alt.ValueKind != JsonValueKind.Object) continue;
                        if (alt.TryGetProperty("transcript", out var trEl) && trEl.ValueKind == JsonValueKind.String)
                            fullText = trEl.GetString() ?? "";
                        if (alt.TryGetProperty("words", out var wArr) && wArr.ValueKind == JsonValueKind.Array) {
                            foreach (var item in wArr.EnumerateArray()) {
                                if (item.ValueKind != JsonValueKind.Object) continue;
                                string word = "";
                                if (item.TryGetProperty("punctuated_word", out var pwEl) && pwEl.ValueKind == JsonValueKind.String)
                                    word = pwEl.GetString() ?? "";
                                if (string.IsNullOrEmpty(word) && item.TryGetProperty("word", out var wEl) && wEl.ValueKind == JsonValueKind.String)
                                    word = wEl.GetString() ?? "";
                                double start = ReadDouble(item, "start");
                                double end = ReadDouble(item, "end", start);
                                if (word.Length > 0) words.Add(new SttWord(word, start, end));
                            }
                        }
                        break;
                    }
                    break;
                }
            }

            var segments = new List<SttSegment>();
            if (results.TryGetProperty("utterances", out var uArr) && uArr.ValueKind == JsonValueKind.Array) {
                foreach (var item in uArr.EnumerateArray()) {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string transcript = item.TryGetProperty("transcript", out var utEl) && utEl.ValueKind == JsonValueKind.String
                        ? utEl.GetString() ?? ""
                        : "";
                    double start = ReadDouble(item, "start");
                    double end = ReadDouble(item, "end", start);
                    if (transcript.Length > 0) segments.Add(new SttSegment(transcript, start, end, 0));
                }
            }

            return new SttChunkResult(words, segments, fullText) { Language = SpokenLanguage.Code(language) };
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return null;
        }
    }

    static void AddFormField(MultipartFormDataContent form, string name, string value) {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") {
            Name = "\"" + name + "\"",
        };
        form.Add(content);
    }

    static string NormalizeSttEndpoint(string raw) {
        string url = (raw ?? "").Trim().TrimEnd('/');
        if (url.Length == 0) return "";
        url = AiClient.EnsureHttpScheme(url);
        if (url.EndsWith("/audio/transcriptions", StringComparison.OrdinalIgnoreCase)) return url;
        if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return url + "/audio/transcriptions";
        return url + "/v1/audio/transcriptions";
    }

    static SttChunkResult? ParseVerboseJson(string body) {
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string fullText = root.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String
                ? tEl.GetString() ?? ""
                : "";

            var words = new List<SttWord>();
            if (root.TryGetProperty("words", out var wArr) && wArr.ValueKind == JsonValueKind.Array) {
                foreach (var item in wArr.EnumerateArray()) {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string word = item.TryGetProperty("word", out var wEl) && wEl.ValueKind == JsonValueKind.String ? wEl.GetString() ?? "" : "";
                    double start = ReadDouble(item, "start");
                    double end = ReadDouble(item, "end", start);
                    if (word.Length > 0) words.Add(new SttWord(word, start, end));
                }
            }

            var segments = new List<SttSegment>();
            if (root.TryGetProperty("segments", out var sArr) && sArr.ValueKind == JsonValueKind.Array) {
                foreach (var item in sArr.EnumerateArray()) {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string text = item.TryGetProperty("text", out var stEl) && stEl.ValueKind == JsonValueKind.String ? stEl.GetString() ?? "" : "";
                    double start = ReadDouble(item, "start");
                    double end = ReadDouble(item, "end", start);
                    double noSpeech = ReadDouble(item, "no_speech_prob", 0);
                    segments.Add(new SttSegment(text, start, end, noSpeech));
                }
            }

            string language = root.TryGetProperty("language", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() ?? "" : "";
            return new SttChunkResult(words, segments, fullText) { Language = SpokenLanguage.Code(language) };
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return null;
        }
    }

    static double ReadDouble(JsonElement obj, string prop, double fallback = 0) {
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v) && double.IsFinite(v))
            return v;
        return fallback;
    }

    static SttResult HttpFailure(string provider, HttpResponseMessage response, string body) {
        var status = response.StatusCode;
        bool tooMany = status == HttpStatusCode.TooManyRequests && !RateLimits.OutOfCredit(body);
        return SttResult.Fail(FriendlyHttpError(provider, status, body), status) with {
            RateLimited = tooMany,
            RetryAfterSec = tooMany ? RateLimits.RetryAfter(response, body) : null,
            Passing = status is HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        };
    }

    static string FriendlyHttpError(string provider, HttpStatusCode status, string body) {
        string detail = ExtractErrorMessage(body);
        return status switch {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => L.P(
                "자막 API 키가 올바르지 않거나 권한이 없어요. 설정에서 키를 다시 확인해 주세요.",
                "The subtitle API key is invalid or unauthorized. Please check your key in Settings.") + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.RequestEntityTooLarge => L.P(
                "오디오 조각이 서버 용량 제한(25MB)을 넘었어요.",
                "An audio chunk exceeded the server's 25 MB limit.") + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.PaymentRequired => AiConnectTexts.SttNoCredit.Now + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.TooManyRequests when RateLimits.OutOfCredit(body) => AiConnectTexts.SttNoCredit.Now + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.TooManyRequests when provider != AppSettings.SttGroq => AiConnectTexts.SttTooMany.Now + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.TooManyRequests => L.P(
                "무료 요청 한도를 초과했어요. 카드를 등록하지 않았다면 자동 결제되지 않으니 잠시 뒤(또는 내일) 다시 시도해 주세요.",
                "Free rate limit exceeded. Without a card on file you will not be billed—please try again later or tomorrow.") + (detail.Length > 0 ? " (" + detail + ")" : ""),
            HttpStatusCode.NotFound => L.P(
                "음성 인식 모델 이름이나 서버 주소를 찾지 못했어요. 모델 이름과 주소를 확인해 주세요.",
                "Speech-to-text model or endpoint not found. Please check the model name and URL.") + (detail.Length > 0 ? " (" + detail + ")" : ""),
            _ => L.PF("음성 인식 서버가 오류({0})를 돌려줬어요.", "Speech-to-text server returned error {0}.", (int)status) + (detail.Length > 0 ? " " + detail : ""),
        };
    }

    static string ExtractErrorMessage(string body) {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err)) {
                if (err.ValueKind == JsonValueKind.String) return Shorten(err.GetString() ?? "", 180);
                if (err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String) return Shorten(msg.GetString() ?? "", 180);
            }
            if (doc.RootElement.TryGetProperty("err_msg", out var dgErr) && dgErr.ValueKind == JsonValueKind.String)
                return Shorten(dgErr.GetString() ?? "", 180);
            if (doc.RootElement.TryGetProperty("message", out var top) && top.ValueKind == JsonValueKind.String)
                return Shorten(top.GetString() ?? "", 180);
        } catch {
            string trimmed = body.Trim();
            if (trimmed.Length > 0 && !trimmed.StartsWith("<", StringComparison.Ordinal))
                return Shorten(trimmed, 180);
        }
        return "";
    }

    static string Shorten(string s, int max = 140) {
        s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }
}
