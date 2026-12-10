using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>Notifies open UI panels (such as AskAiPanel) when the DPAPI API key is saved or cleared.</summary>
public static class AiConnectionNotice {
    public static event Action? Changed;
    public static void Raise() => Changed?.Invoke();
}

public sealed record SettingProposal(SettingDef Def, string RawValue, string CurrentDisplay, string ProposedDisplay, string Reason);

public sealed record DirectAskResult(bool Ok, string Answer, IReadOnlyList<SettingProposal> Changes, string SearchQuery, string Error);

public sealed record LagDiagnoseInfo(
    int Width, int Height, double Fps, string VideoCodec, string HwDec, bool Hdr,
    long DroppedFrames, string DriveKind, string Stutter, string StutterHelp) {

    /// <summary>Human-readable summary shown to the user before/during diagnosis (contains zero file names or paths).</summary>
    public string SummaryText() {
        var lines = new List<string>();
        if (Width > 0 && Height > 0) {
            string res = $"{Width}×{Height}" + (Fps > 0 ? $" · {Fps:0.##}fps" : "") + (VideoCodec.Length > 0 ? $" · {CodecNames.Of(VideoCodec)}" : "") + (Hdr ? " · HDR" : "");
            lines.Add(L.P("영상: ", "Video: ") + res);
        } else {
            lines.Add(L.P("영상: 현재 재생 중인 영상 없음 (일반 4K·버벅임 설정 기준)", "Video: none playing now (general 4K/lag settings review)"));
        }
        if (HwDec.Length > 0) lines.Add(L.P("하드웨어 가속: ", "Hardware acceleration: ") + (HwDec is "no" or "" ? L.P("꺼짐 (CPU로 재생)", "Off (CPU playback)") : L.P("켜짐 (그래픽 카드 가속)", "On (Graphics card acceleration)")));
        if (DroppedFrames > 0) lines.Add(L.P("놓친 장면: ", "Dropped frames: ") + DroppedFrames.ToString("N0", L.Culture));
        if (DriveKind.Length > 0) lines.Add(L.P("드라이브 종류: ", "Drive type: ") + DriveKind);
        if (Stutter.Length > 0) lines.Add(L.P("감지된 버벅임: ", "Detected stutter: ") + Stutter);
        return string.Join("\n", lines);
    }
}

public enum SubtitleAiMode { ToKorean, ToEnglish, Polish }

/// <summary>
/// Implements the 3 first-stage AI helpers using Native AOT-safe Utf8JsonWriter &amp; JsonDocument: 1) Direct Ask:
/// natural-language settings changes &amp; album search (sends only question + setting catalog/current values) 2)
/// Subtitle AI: chunked.srt translation/polishing (sends only subtitle text, writes a new.srt beside original) 3) Lag
/// Diagnosis: technical video/drive/settings diagnosis (sends zero file names or paths)
/// </summary>
public static class AiAssistant {
    // ----- 1. Direct Ask (Natural language settings & search) -----

    static string PromptLanguageName() => L.Current switch {
        AppLanguage.Korean => "Korean",
        AppLanguage.Japanese => "Japanese",
        AppLanguage.ChineseSimplified => "Simplified Chinese",
        AppLanguage.ChineseTraditional => "Traditional Chinese",
        _ => "English",
    };

    public static async Task<DirectAskResult> AskDirectAsync(string question, SettingsSnapshot settings, AiConfig config, CancellationToken ct) {
        string lang = PromptLanguageName();
        string catalog = BuildSettingsCatalog(settings);
        // How to use the app goes too: the part every answer may need leads, unchanged from one question to the next, and only
        // the tasks the question is about are written out after the request (AiGuideAsk).
        var guide = AiGuideAsk.For(L.IsKorean, settings, question);
        string systemPrompt = $$"""
You are a helpful assistant inside the Windows app "Album Player" (앨범 플레이어).
The user will ask a question, ask to change settings, or ask to search their album.
Reply ONLY with a single valid JSON object in this exact shape:
{
  "answer": "Friendly, concise explanation in {{lang}}.",
  "settings": [
    { "key": "<exact setting key>", "value": "<valid stored value>", "reason": "short reason in {{lang}}" }
  ],
  "search": "<optional search keyword for the album window, or empty string if not a search request>"
}
Rules:
- Only include keys from the provided settings list.
- For toggle settings, value MUST be "1" (on) or "0" (off).
- For choice settings, value MUST be one of the exact allowed values.
- For number/decimal settings, value MUST be a plain number within [min..max].
- Never include aiProvider, aiModel, aiEndpoint, aiEffort, subAiProvider, subAiModel, subAiEndpoint, subAiEffort, sttProvider, sttModel, or sttEndpoint in settings.
- If the user is only asking a question, leave "settings" as [] and "search" as "".
- For a question about how to use the app, answer from the app guide below and the tasks sent with the request: name buttons and menus exactly as written in [ ], keys exactly as written in ` `, one step at a time. If the guide does not have it, say the app does not have it. Never make up features, menus or keys.

App guide:
{{guide.Fixed}}
""";
        string userPrompt = $"User request:\n{question.Trim()}\n\n{guide.Tasks}\nAvailable settings (key | title | current | allowed):\n{catalog}";
        var res = await AiClient.SendAsync(config, systemPrompt, userPrompt, jsonMode: true, timeoutSeconds: 90, ct).ConfigureAwait(false);
        if (!res.Ok) return new DirectAskResult(false, "", [], "", res.Error);
        return ParseDirectResponse(res.Text, settings);
    }

    static string BuildSettingsCatalog(SettingsSnapshot settings) {
        var sb = new StringBuilder(4096);
        foreach (var def in AppSettings.All) {
            if (def.Key is "aiProvider" or "aiModel" or "aiEndpoint" or "aiEffort" or "subAiProvider" or "subAiModel" or "subAiEndpoint" or "subAiEffort" or "sttProvider" or "sttModel" or "sttEndpoint") continue;
            string cur = settings.Text(def);
            string allowed = def switch {
                ChoiceSetting c => string.Join(",", c.Choices.Select(x => $"{x.Value}({x.Label.Ko})")),
                ToggleSetting => "1(켬),0(끔)",
                NumberSetting n => $"{n.Min}..{n.Max}",
                DecimalSetting d => $"{d.Min}..{d.Max}",
                _ => "text",
            };
            sb.Append(def.Key).Append(" | ").Append(def.Title.Ko).Append(" | now=").Append(cur).Append(" | ").Append(allowed).Append('\n');
        }
        return sb.ToString();
    }

    static DirectAskResult ParseDirectResponse(string raw, SettingsSnapshot settings) {
        try {
            string json = AiClient.UnwrapJson(raw);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string answer = root.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
            string search = root.TryGetProperty("search", out var s) && s.ValueKind == JsonValueKind.String ? (s.GetString() ?? "").Trim() : "";
            var proposals = ParseProposals(root, settings);
            if (answer.Length == 0 && proposals.Count == 0 && search.Length == 0) answer = raw.Trim();
            return new DirectAskResult(true, answer, proposals, search, "");
        } catch {
            // Fallback: show raw text answer cleanly without failing
            return new DirectAskResult(true, raw.Trim(), [], "", "");
        }
    }

    static List<SettingProposal> ParseProposals(JsonElement root, SettingsSnapshot settings) {
        var list = new List<SettingProposal>();
        if (!root.TryGetProperty("settings", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        var byKey = AppSettings.All.ToDictionary(d => d.Key, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in arr.EnumerateArray()) {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string key = item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? (k.GetString() ?? "").Trim() : "";
            if (key.Length == 0 || key is "aiProvider" or "aiModel" or "aiEndpoint" or "aiEffort" or "subAiProvider" or "subAiModel" or "subAiEndpoint" or "subAiEffort" or "sttProvider" or "sttModel" or "sttEndpoint" || !seen.Add(key)) continue;
            if (!byKey.TryGetValue(key, out var def)) continue;
            string rawVal = "";
            if (item.TryGetProperty("value", out var v)) {
                rawVal = v.ValueKind switch {
                    JsonValueKind.String => v.GetString() ?? "",
                    JsonValueKind.Number => v.GetRawText(),
                    JsonValueKind.True => "1",
                    JsonValueKind.False => "0",
                    _ => "",
                };
            }
            string normalized = def.Normalize(rawVal);
            string current = settings.Text(def);
            if (normalized == current) continue;
            string reason = item.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? (r.GetString() ?? "").Trim() : "";
            list.Add(new SettingProposal(def, normalized, DisplayValue(def, current), DisplayValue(def, normalized), reason));
        }
        return list;
    }

    public static string DisplayValue(SettingDef def, string stored) => def switch {
        ChoiceSetting c => c.Choices.FirstOrDefault(x => x.Value == stored)?.Label.Now ?? stored,
        ToggleSetting => stored == "1" ? Texts.On.Now : Texts.Off.Now,
        NumberSetting n => stored + (n.Unit != null ? " " + n.Unit.Now : ""),
        DecimalSetting d => stored + (d.Unit != null ? " " + d.Unit.Now : ""),
        _ => stored,
    };

    // ----- 2. Subtitle (.srt) AI translate / polish (never overwrites original) -----

    public sealed class SubtitleTranslateState {
        public List<SubtitleCue>? Cues;
        public string[]? Results;
        public bool[]? DoneMask;
        public int NextChunk;
        public int KeptOriginalChunks;
        public int SavedChunks;
        public int TotalChunks;
        public string? OutputPath;
        public string? StyleMemo;
        public string LastError = "";
    }

    public static void WriteAllTextAtomic(string path, string content) {
        IoGuard.AssertOffUi();
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    public static string FormatShortStamp(int ms) {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}");
    }

    /// <summary>
    /// Incrementally extracts completed {"i": ..., "t": "..."} objects from a streaming JSON response
    /// without reflection (Native AOT safe), handling escaped quotes and braces inside strings.
    /// </summary>
    sealed class SubtitleStreamLineParser {
        readonly StringBuilder buf = new(2048);
        int scanPos;
        bool inString;
        bool escaped;
        int braceDepth;
        int itemStart = -1;
        int itemDepth = -1;

        public void Feed(string delta, Action<int, string> onItem) {
            if (string.IsNullOrEmpty(delta)) return;
            buf.Append(delta);
            int len = buf.Length;
            while (scanPos < len) {
                char c = buf[scanPos];
                if (inString) {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                } else {
                    if (c == '"') {
                        inString = true;
                    } else if (c == '{') {
                        braceDepth++;
                        // Inside {"lines": [ { ... } ]} an item starts at depth 2; inside [ { ... } ] at depth 1.
                        if (itemStart < 0 && braceDepth is 1 or 2) {
                            // Check if this looks like an item object (preceded by '[' or ',' after skipping whitespace)
                            if (IsPrecededByArrayItemDelimiter(scanPos)) {
                                itemStart = scanPos;
                                itemDepth = braceDepth;
                            }
                        }
                    } else if (c == '}') {
                        if (itemStart >= 0 && braceDepth == itemDepth) {
                            string slice = buf.ToString(itemStart, scanPos - itemStart + 1);
                            itemStart = -1;
                            itemDepth = -1;
                            TryEmitItem(slice, onItem);
                        }
                        if (braceDepth > 0) braceDepth--;
                    }
                }
                scanPos++;
            }
        }

        bool IsPrecededByArrayItemDelimiter(int pos) {
            for (int i = pos - 1; i >= 0; i--) {
                char ch = buf[i];
                if (char.IsWhiteSpace(ch)) continue;
                return ch is '[' or ',';
            }
            return false;
        }

        static void TryEmitItem(string slice, Action<int, string> onItem) {
            try {
                using var doc = JsonDocument.Parse(slice);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return;
                if (!root.TryGetProperty("i", out var iEl) || !iEl.TryGetInt32(out int idx)) return;
                if (!root.TryGetProperty("t", out var tEl) || tEl.ValueKind != JsonValueKind.String) return;
                string text = (tEl.GetString() ?? "").Replace("\r\n", "\n").Trim();
                if (text.Length > 0) onItem(idx, text);
            } catch {
                // Ignore non-item or malformed slices
            }
        }
    }

    public static async Task<(bool Ok, string NewPath, string Error, int KeptOriginalChunks)> ProcessSubtitleAsync(
        SubtitleFile file,
        SubtitleAiMode mode,
        AiConfig config,
        Action<int, int> onProgress,
        CancellationToken ct,
        Func<CancellationToken, Task>? waitIfPaused = null,
        Action? onSaving = null,
        Action<string>? onPartialSaved = null,
        SubtitleTranslateState? state = null,
        int chunkSize = 80,
        bool preScan = true,
        Action<string>? onStatus = null,
        Action<string>? onMemoReady = null,
        Action<int, int, string, string>? onLinePreview = null) {
        state ??= new SubtitleTranslateState();
        var cues = state.Cues ??= file.Cues.OrderBy(c => c.StartMs).ToList();
        if (cues.Count == 0)
            return (false, "", L.P("처리할 자막 줄이 없어요.", "No subtitle lines to process."), 0);

        int effectiveChunkSize = Math.Clamp(chunkSize, 20, 200);
        const int ContextLines = 5;
        int totalChunks = (cues.Count + effectiveChunkSize - 1) / effectiveChunkSize;
        state.TotalChunks = totalChunks;

        if (state.Results == null) {
            state.Results = new string[cues.Count];
            state.DoneMask = new bool[cues.Count];
            for (int i = 0; i < cues.Count; i++) state.Results[i] = cues[i].Text;
        }
        var results = state.Results;
        var doneMask = state.DoneMask ??= new bool[cues.Count];

        string suffix = mode switch {
            SubtitleAiMode.ToKorean => ".ko.ai",
            SubtitleAiMode.ToEnglish => ".en.ai",
            _ => ".polished.ai",
        };
        string outputPath = state.OutputPath ??= NextAvailableSubtitlePath(file.Path, suffix);

        var (resolvedConfig, modelErr) = await AiClient.ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) {
            return (false, "", modelErr, 0);
        }
        config = resolvedConfig;

        // Optional pre-scan pass for long subtitles (2+ chunks): extract character names, forms of address, speech levels, and tone.
        if (preScan && totalChunks >= 2 && state.StyleMemo == null) {
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            string memo = await RunPreScanAsync(cues, mode, config, onStatus, ct).ConfigureAwait(false);
            state.StyleMemo = memo;
            if (!string.IsNullOrWhiteSpace(memo)) onMemoReady?.Invoke(memo);
        } else if (!string.IsNullOrWhiteSpace(state.StyleMemo)) {
            onMemoReady?.Invoke(state.StyleMemo);
        }

        string taskInstruction = mode switch {
            SubtitleAiMode.ToKorean => "Translate each subtitle line into natural, idiomatic Korean. Keep lines concise and easy to read on screen (1–2 lines max).",
            SubtitleAiMode.ToEnglish => "Translate each subtitle line into natural, idiomatic English. Keep lines concise and easy to read on screen (1–2 lines max).",
            _ => "Fix typos, spacing, punctuation, and awkward line breaks in the original language without changing the meaning.",
        };
        string memoBlock = string.IsNullOrWhiteSpace(state.StyleMemo)
            ? ""
            : $"\nReference notes for consistency across the entire video (follow these character names, forms of address, and speech levels strictly):\n{state.StyleMemo.Trim()}\n";
        // Fixed system prompt (including style memo) placed at the beginning of every chunk request so provider prompt caching applies automatically.
        string systemPrompt = $$"""
You are a professional subtitle editor.
{{taskInstruction}}{{memoBlock}}
Input is a JSON object: {"context": [{"orig": "...", "done": "..."}, ...], "lines": [{"i": 0, "t": "original text"}, ...]}.
"context" (when present) contains up to 5 previous lines for tone, politeness level, and pronoun consistency ONLY. Do NOT include "context" items in your output.
Return ONLY a valid JSON object: {"lines": [{"i": 0, "t": "edited text"}, ...]}.
Keep every "i" index matching the input "lines". Do not add or drop lines. Preserve line breaks with \n where helpful.
""";

        int maxTokens = AiClient.RecommendedMaxTokens(config.Provider, config.EffectiveModel, forTranslation: true);

        for (int chunk = state.NextChunk; chunk < totalChunks; chunk++) {
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            onProgress(chunk + 1, totalChunks);
            int start = chunk * effectiveChunkSize;
            int end = Math.Min(cues.Count, start + effectiveChunkSize);
            string baseLabel = (mode == SubtitleAiMode.Polish ? AiConnectTexts.SubPolishPercent : AiConnectTexts.SubProgressPercent)
                .Format(chunk + 1, totalChunks, (int)Math.Round((0.05 + 0.90 * ((double)chunk / Math.Max(1, totalChunks))) * 100));

            bool rangeOk = await TranslateRangeWithSplitAsync(
                cues, results, doneMask, start, end, ContextLines,
                config, systemPrompt, maxTokens, baseLabel,
                state, outputPath, waitIfPaused, onStatus, onLinePreview, onPartialSaved, ct).ConfigureAwait(false);

            state.NextChunk = chunk + 1;
            if (!rangeOk) {
                state.KeptOriginalChunks++;
            }
        }

        if (state.SavedChunks == 0) {
            return (false, "", state.LastError.Length > 0 ? state.LastError : L.P("자막 처리에 실패했어요.", "Subtitle processing failed."), state.KeptOriginalChunks);
        }

        if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        onSaving?.Invoke();

        try {
            WriteAllTextAtomic(outputPath, BuildSrtText(cues, results));
            return (true, outputPath, "", state.KeptOriginalChunks);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return (false, outputPath, L.P("새 자막 파일을 저장하지 못했어요: ", "Could not save the new subtitle file: ") + ex.Message, state.KeptOriginalChunks);
        }
    }

    static async Task<string> RunPreScanAsync(
        List<SubtitleCue> cues,
        SubtitleAiMode mode,
        AiConfig config,
        Action<string>? onStatus,
        CancellationToken ct) {
        try {
            string transcript = BuildPreScanTranscript(cues, maxChars: 36000);
            string targetLang = mode switch {
                SubtitleAiMode.ToKorean => "Korean",
                SubtitleAiMode.ToEnglish => "English",
                _ => "the original language of the subtitles",
            };
            string sys = $$"""
You are a professional subtitle editor preparing a brief style guide before translating a video.
Read the subtitle transcript and write a concise memo (5–10 short bullet lines) in {{targetLang}} covering:
- Main character/speaker names and consistent spelling
- Forms of address / titles (호칭) and politeness / speech levels (존댓말/반말) between speakers
- Key recurring terms, setting, and overall tone/mood
Output ONLY the short bullet memo. No preamble or extra commentary.
""";
            long startTick = Environment.TickCount64;
            long lastReportTick = 0;
            void Report(bool force = false) {
                long now = Environment.TickCount64;
                if (!force && now - lastReportTick < 500) return;
                lastReportTick = now;
                int sec = (int)Math.Max(0, (now - startTick) / 1000);
                onStatus?.Invoke(AiConnectTexts.SubPreScanning.Format(sec));
            }
            Report(force: true);
            int preScanMaxTokens = AiClient.IsReasoningModel(config.Provider, config.EffectiveModel) ? 8192 : 1024;
            var res = await AiClient.SendStreamingAsync(
                config, sys, transcript,
                jsonMode: false,
                timeoutSeconds: 240,
                maxTokens: preScanMaxTokens,
                onReasoningDelta: _ => Report(),
                onContentDelta: _ => Report(),
                ct: ct).ConfigureAwait(false);
            return res.Ok ? res.Text.Trim() : "";
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return "";
        }
    }

    static string BuildPreScanTranscript(List<SubtitleCue> cues, int maxChars) {
        var sb = new StringBuilder(Math.Min(maxChars, cues.Count * 40));
        int totalChars = 0;
        for (int i = 0; i < cues.Count; i++) totalChars += cues[i].Text.Length + 2;
        if (totalChars <= maxChars) {
            for (int i = 0; i < cues.Count; i++) {
                sb.Append(cues[i].Text.Replace("\n", " ")).Append('\n');
            }
            return sb.ToString();
        }
        // Sample evenly across the whole video so beginning, middle, and end characters/relationships are all captured.
        int step = Math.Max(2, (int)Math.Ceiling((double)totalChars / maxChars));
        for (int i = 0; i < cues.Count && sb.Length < maxChars; i += step) {
            sb.Append(cues[i].Text.Replace("\n", " ")).Append('\n');
        }
        return sb.ToString();
    }

    static async Task<bool> TranslateRangeWithSplitAsync(
        List<SubtitleCue> cues,
        string[] results,
        bool[] doneMask,
        int start,
        int end,
        int contextLines,
        AiConfig config,
        string systemPrompt,
        int maxTokens,
        string baseLabel,
        SubtitleTranslateState state,
        string outputPath,
        Func<CancellationToken, Task>? waitIfPaused,
        Action<string>? onStatus,
        Action<int, int, string, string>? onLinePreview,
        Action<string>? onPartialSaved,
        CancellationToken ct) {
        // Skip cues already translated on a previous run/yield
        while (start < end && doneMask[start]) start++;
        if (start >= end) return true;

        int rangeLen = end - start;
        int ctxStart = Math.Max(0, start - contextLines);
        string userJson = BuildSubtitleChunkJson(cues, results, ctxStart, start, end);

        int[] retryDelaysMs = [2000, 5000];
        AiResult res = default!;
        int applied = 0;

        for (int attempt = 0; attempt <= retryDelaysMs.Length; attempt++) {
            if (attempt > 0) {
                await Task.Delay(retryDelaysMs[attempt - 1], ct).ConfigureAwait(false);
                if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }

            long startTick = Environment.TickCount64;
            long lastReportTick = 0;
            bool writingContent = false;
            int streamedCount = 0;
            var parser = new SubtitleStreamLineParser();

            void ReportLive(bool force = false) {
                long now = Environment.TickCount64;
                if (!force && now - lastReportTick < 400) return;
                lastReportTick = now;
                int sec = (int)Math.Max(0, (now - startTick) / 1000);
                string msg = writingContent
                    ? AiConnectTexts.SubWritingLines.Format(baseLabel, sec, streamedCount, rangeLen)
                    : AiConnectTexts.SubThinking.Format(baseLabel, sec);
                onStatus?.Invoke(msg);
            }

            res = await AiClient.SendStreamingAsync(
                config, systemPrompt, userJson,
                jsonMode: true,
                timeoutSeconds: 600,
                maxTokens: maxTokens,
                onReasoningDelta: _ => ReportLive(),
                onContentDelta: delta => {
                    bool firstContent = !writingContent;
                    writingContent = true;
                    parser.Feed(delta, (idx, text) => {
                        if (idx < start || idx >= end) return;
                        if (!doneMask[idx]) streamedCount++;
                        results[idx] = text;
                        doneMask[idx] = true;
                        onLinePreview?.Invoke(idx, cues[idx].StartMs, cues[idx].Text, text);
                        ReportLive(force: true);
                    });
                    if (firstContent) ReportLive(force: true);
                    else ReportLive();
                },
                ct: ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (res.Ok) break;
            if (!res.Transient) break;
        }

        if (res.Ok) {
            int parsedFinal = ApplySubtitleChunk(res.Text, results, doneMask, cues, start, end, onLinePreview);
            // Count total completed in [start, end)
            applied = 0;
            for (int i = start; i < end; i++) if (doneMask[i]) applied++;
            if (applied > 0) {
                state.SavedChunks++;
                try {
                    WriteAllTextAtomic(outputPath, BuildSrtText(cues, results));
                    onPartialSaved?.Invoke(outputPath);
                } catch (Exception ex) {
                    ErrorLog.Quiet(ex);
                    state.LastError = L.P("새 자막 파일을 저장하지 못했어요: ", "Could not save the new subtitle file: ") + ex.Message;
                }
            }
            // If all or most lines in this range succeeded, we're done!
            if (applied >= rangeLen || (parsedFinal > 0 && applied >= (rangeLen * 2) / 3))
                return true;
            // If truncated halfway (some lines succeeded, tail missed), retry the remaining tail or split if > 10 lines.
            if (applied > 0 && rangeLen > 10) {
                int firstMissing = start;
                while (firstMissing < end && doneMask[firstMissing]) firstMissing++;
                if (firstMissing > start && firstMissing < end) {
                    onStatus?.Invoke(AiConnectTexts.SubSplittingRetry.Format(end - firstMissing));
                    return await TranslateRangeWithSplitAsync(
                        cues, results, doneMask, firstMissing, end, contextLines,
                        config, systemPrompt, maxTokens, baseLabel,
                        state, outputPath, waitIfPaused, onStatus, onLinePreview, onPartialSaved, ct).ConfigureAwait(false);
                }
            }
        }

        // Failed or truncated with 0 lines applied: split in half and retry if > 10 lines!
        if (rangeLen > 10) {
            int mid = start + rangeLen / 2;
            onStatus?.Invoke(AiConnectTexts.SubSplittingRetry.Format(rangeLen));
            bool leftOk = await TranslateRangeWithSplitAsync(
                cues, results, doneMask, start, mid, contextLines,
                config, systemPrompt, maxTokens, baseLabel,
                state, outputPath, waitIfPaused, onStatus, onLinePreview, onPartialSaved, ct).ConfigureAwait(false);
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            bool rightOk = await TranslateRangeWithSplitAsync(
                cues, results, doneMask, mid, end, contextLines,
                config, systemPrompt, maxTokens, baseLabel,
                state, outputPath, waitIfPaused, onStatus, onLinePreview, onPartialSaved, ct).ConfigureAwait(false);
            return leftOk && rightOk;
        }

        state.LastError = !res.Ok
            ? res.Error
            : L.P("AI 응답 형식을 읽지 못했어요.", "Could not parse the AI response.");
        return false;
    }

    static string BuildSubtitleChunkJson(List<SubtitleCue> cues, string[] results, int ctxStart, int start, int end) {
        var buffer = new ArrayBufferWriter<byte>(4096);
        using (var w = new Utf8JsonWriter(buffer)) {
            w.WriteStartObject();
            if (ctxStart < start) {
                w.WritePropertyName("context");
                w.WriteStartArray();
                for (int i = ctxStart; i < start; i++) {
                    w.WriteStartObject();
                    w.WriteString("orig", cues[i].Text);
                    w.WriteString("done", results[i]);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WritePropertyName("lines");
            w.WriteStartArray();
            for (int i = start; i < end; i++) {
                w.WriteStartObject();
                w.WriteNumber("i", i);
                w.WriteString("t", cues[i].Text);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    static int ApplySubtitleChunk(string raw, string[] results, bool[] doneMask, List<SubtitleCue> cues, int start, int end, Action<int, int, string, string>? onLinePreview) {
        int applied = 0;
        try {
            string json = AiClient.UnwrapJson(raw);
            using var doc = JsonDocument.Parse(json);
            JsonElement arr;
            if (doc.RootElement.ValueKind == JsonValueKind.Array) {
                arr = doc.RootElement;
            } else if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("lines", out var linesEl)
                && linesEl.ValueKind == JsonValueKind.Array) {
                arr = linesEl;
            } else {
                return 0;
            }
            foreach (var item in arr.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (!item.TryGetProperty("i", out var iEl) || !iEl.TryGetInt32(out int idx)) continue;
                if (idx < start || idx >= end) continue;
                if (item.TryGetProperty("t", out var tEl) && tEl.ValueKind == JsonValueKind.String) {
                    string text = (tEl.GetString() ?? "").Replace("\r\n", "\n").Trim();
                    if (text.Length > 0) {
                        bool wasDone = doneMask[idx];
                        results[idx] = text;
                        doneMask[idx] = true;
                        if (!wasDone) onLinePreview?.Invoke(idx, cues[idx].StartMs, cues[idx].Text, text);
                        applied++;
                    }
                }
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        return applied;
    }

    static string BuildSrtText(List<SubtitleCue> cues, string[] texts) {
        var sb = new StringBuilder(cues.Count * 48);
        int num = 1;
        for (int i = 0; i < cues.Count; i++) {
            int start = Math.Max(0, cues[i].StartMs);
            int end = Math.Max(start + 1, cues[i].EndMs);
            sb.Append(num++).Append("\r\n")
              .Append(FormatSrtTime(start)).Append(" --> ").Append(FormatSrtTime(end)).Append("\r\n")
              .Append(texts[i].Replace("\n", "\r\n")).Append("\r\n\r\n");
        }
        return sb.ToString();
    }

    static string FormatSrtTime(int ms) {
        var t = TimeSpan.FromMilliseconds(ms);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
    }

    static string NextAvailableSubtitlePath(string originalPath, string suffix) {
        IoGuard.AssertOffUi();
        string dir = Path.GetDirectoryName(originalPath) ?? "";
        string stem = Path.GetFileNameWithoutExtension(originalPath);
        string candidate = Path.Combine(dir, stem + suffix + ".srt");
        for (int n = 2; File.Exists(candidate) && n < 1000; n++)
            candidate = Path.Combine(dir, $"{stem}{suffix}-{n}.srt");
        return candidate;
    }

    // ----- 3. Lag / stutter one-click diagnosis (zero file names or paths) -----

    static readonly SettingDef[] LagSettings = [
        AppSettings.LightDrawing, AppSettings.DrawSize, AppSettings.DrawSizePercent, AppSettings.DrawScaler,
        AppSettings.PlayFps, AppSettings.PlayFpsLeast, AppSettings.PlayCopy, AppSettings.RestOthers,
        AppSettings.EaseWhenBusy, AppSettings.EaseFloor, AppSettings.SoundAhead, AppSettings.VideoFirst,
        AppSettings.AheadWhilePaused, AppSettings.MemoryHoldOn, AppSettings.SeekPreviewWidth,
    ];

    public static LagDiagnoseInfo CollectLagInfo(ViewerStatus? status, DriveKind? driveKind, bool isNetwork = false) {
        string driveText = isNetwork ? "Network drive" : driveKind switch {
            Core.DriveKind.Fixed => "Internal / Fixed drive",
            Core.DriveKind.Removable => "External / Removable USB drive",
            _ => "",
        };
        if (status == null || !status.Motion) {
            return new LagDiagnoseInfo(0, 0, 0, "", "", false, 0, driveText, "", "");
        }
        return new LagDiagnoseInfo(
            status.PictureWidth, status.PictureHeight, status.VideoFps,
            status.VideoCodec, status.HwDec, status.VideoHdr,
            status.DroppedFrames, driveText, status.Stutter, status.StutterHelp);
    }

    public static async Task<DirectAskResult> DiagnoseLagAsync(LagDiagnoseInfo info, SettingsSnapshot settings, AiConfig config, CancellationToken ct) {
        string lang = PromptLanguageName();
        var sb = new StringBuilder(1024);
        foreach (var def in LagSettings) {
            string cur = settings.Text(def);
            string allowed = def switch {
                ChoiceSetting c => string.Join(",", c.Choices.Select(x => $"{x.Value}({x.Label.Ko})")),
                ToggleSetting => "1(켬),0(끔)",
                NumberSetting n => $"{n.Min}..{n.Max}",
                DecimalSetting d => $"{d.Min}..{d.Max}",
                _ => "text",
            };
            sb.Append(def.Key).Append(" | ").Append(def.Title.Ko).Append(" | now=").Append(cur).Append(" | ").Append(allowed).Append('\n');
        }

        string systemPrompt = $$"""
You are a video playback performance specialist for "Album Player" (mpv-based Windows player).
Analyze the technical video specs and current lag settings, explain the likely cause of stuttering clearly in {{lang}}, and propose concrete setting changes to make playback smoother.
Reply ONLY with a single valid JSON object:
{
  "answer": "Clear, friendly diagnosis and practical explanation in {{lang}}.",
  "settings": [
    { "key": "<exact setting key from list>", "value": "<valid stored value>", "reason": "why this helps in {{lang}}" }
  ]
}
Rules:
- Only use keys from the provided lag settings list.
- For toggle settings, value MUST be "1" or "0".
- Only propose settings whose value differs from the current value.
""";
        string userPrompt = $"Technical info (no file name or path):\n{info.SummaryText()}\n\nCurrent lag-related settings:\n{sb}";
        var res = await AiClient.SendAsync(config, systemPrompt, userPrompt, jsonMode: true, timeoutSeconds: 90, ct).ConfigureAwait(false);
        if (!res.Ok) return new DirectAskResult(false, "", [], "", res.Error);
        return ParseDirectResponse(res.Text, settings);
    }
}
