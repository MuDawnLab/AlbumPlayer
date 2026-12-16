using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using AlbumPlayer.App.Background;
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

public enum SubtitleAiMode { ToKorean, ToEnglish, Polish }

/// <summary>
/// Handles questions about settings, album search, subtitle translation and polishing.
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
- For a question about how to use the app, answer from the app guide below and the tasks sent with the request: name buttons and menus exactly as written in [ ], keys exactly as written in ` `, one step at a time. If the guide omits a detail, say it cannot be confirmed from the guide. Only deny support for explicitly unsupported features. Never make up features, menus or keys.

App guide:
{{guide.Fixed}}
""";
        string userPrompt = $"User request:\n{question.Trim()}\n\n{guide.Tasks}\nAvailable settings (key | title | current | allowed):\n{catalog}";
        var res = await AiClient.SendAsync(config, systemPrompt, userPrompt, jsonMode: true, timeoutSeconds: 90, ct).ConfigureAwait(false);
        if (!res.Ok) return new DirectAskResult(false, "", [], "", res.Error);
        return ParseDirectResponse(res.Text, settings);
    }

    // Free text can contain local paths, program names and connection details.
    static bool CanShare(SettingDef setting) => setting is not TextSetting && !AppSettings.IsConnection(setting);

    // Image editing choices can still be proposed and reviewed locally without disclosing their saved values.
    static bool CanPropose(SettingDef setting) => CanShare(setting) || setting == AppSettings.ImgEditProvider ||
        setting == AppSettings.ImgEditUpscaleModel || setting == AppSettings.ImgEditEraseModel;

    internal static string BuildSettingsCatalog(SettingsSnapshot settings) {
        var sb = new StringBuilder(4096);
        foreach (var def in AppSettings.All) {
            if (!CanPropose(def)) continue;
            string cur = CanShare(def) ? settings.Text(def) : "(private)";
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
            if (!seen.Add(key) || !byKey.TryGetValue(key, out var def) || !CanPropose(def)) continue;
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
        internal Action? OnRequest;
        internal Func<CancellationToken, Task<IDisposable>>? Enter;
        internal string[] Following = [];
        public int NextChunk;
        public int KeptOriginalChunks;
        public int SavedChunks;
        public int TotalChunks;
        public string? OutputPath;
        public string? OutputHash;
        public int Resumed;
        public string? StyleMemo;
        public string LastError = "";
        /// <summary>The last error is one only the person can mend (a wrong key, no balance).</summary>
        public bool Fatal;
        public AiServiceIssue Issue;
    }

    public static void WriteAllTextAtomic(string path, string content, bool overwrite = true) {
        IoGuard.AssertOffUi();
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (overwrite && FileKinds.Of(path) == MediaKind.Subtitle) SubtitleLedger.KeepCreationTime(path, tmp);
            File.Move(tmp, path, overwrite: overwrite);
        } catch {
            // A save that could not finish leaves no half file behind.
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            throw;
        }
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
        int braceDepth, arrayDepth;
        bool lines;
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
                    } else if (c == '[') {
                        if (arrayDepth++ == 0) {
                            int i = scanPos - 1;
                            while (i >= 0 && char.IsWhiteSpace(buf[i])) i--;
                            if (i >= 0 && buf[i] == ':') i--;
                            while (i >= 0 && char.IsWhiteSpace(buf[i])) i--;
                            lines = braceDepth == 0 || i >= 6 && buf.ToString(i - 6, 7) == "\"lines\"";
                        }
                    } else if (c == ']') arrayDepth = Math.Max(0, arrayDepth - 1);
                    else if (c == '{') {
                        braceDepth++;
                        // Inside {"lines": [ { ... } ]} an item starts at depth 2; inside [ { ... } ] at depth 1.
                        if (lines && arrayDepth == 1 && itemStart < 0 && braceDepth is 1 or 2) {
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

    // ----- translating a piece as soon as it has been recognised -----

    /// <summary>Lines already translated that go along before a batch, so that tone and names carry over.</summary>
    public const int SubtitleContextLines = 5;

    /// <summary>One piece of a video's subtitles being translated: the lines before it (already translated, only for context) come
    /// first, its own lines from <see cref="First"/> on.</summary>
    public sealed class SubtitlePiece {
        public required List<SubtitleCue> Cues { get; init; }
        public required int First { get; init; }
        public bool Context { get; init; } = true;
        internal Action? OnRequest { get; init; }
        internal Func<CancellationToken, Task<IDisposable>>? Enter { get; init; }
        internal string[] Following { get; init; } = [];
        public required string[] Results { get; init; }
        public required bool[] Done { get; init; }
        public int Left { get { int n = 0; for (int i = First; i < Done.Length; i++) if (!Done[i]) n++; return n; } }
    }

    /// <summary>Translates one piece, batch by batch. <paramref name="onLine"/> gets each line as it is written; lines the AI left out
    /// are asked for once more at the end. Returns the last error ("" when every line came), and whether only the person can mend it.</summary>
    public static async Task<(string Error, bool Fatal, AiServiceIssue Issue)> TranslatePieceAsync(
        SubtitlePiece piece, SubtitleAiMode mode, AiConfig config, string? memo, int chunkSize,
        Action<string>? onStatus, Action<int, string>? onLine, Func<CancellationToken, Task>? waitIfPaused, CancellationToken ct) {
        var (resolved, modelErr) = await AiClient.ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) return (modelErr, true, AiServiceIssue.None);
        config = resolved;
        var state = new SubtitleTranslateState { OnRequest = piece.OnRequest, Following = piece.Following, Enter = piece.Enter };
        string system = SubtitleSystemPrompt(mode, memo);
        int maxTokens = AiClient.RecommendedMaxTokens(config, forTranslation: true);
        int size = Math.Clamp(chunkSize, 20, 200), end = piece.Cues.Count;
        int total = (end - piece.First + size - 1) / size;
        for (int at = piece.First, n = 0; at < end && !state.Fatal; at += size, n++) {
            int stop = Math.Min(end, at + size);
            string label = AiConnectTexts.SubProgressPercent.Format(n + 1, total, (int)Math.Round(100.0 * n / Math.Max(1, total)));
            await TranslateRangeWithSplitAsync(piece.Cues, piece.Results, piece.Done, at, stop, piece.Context ? SubtitleContextLines : 0,
                config, system, maxTokens, label, state, save: null, waitIfPaused, onStatus,
                (i, _, _, text) => onLine?.Invoke(i, text), ct).ConfigureAwait(false);
        }
        if (piece.Left == 0) return ("", false, AiServiceIssue.None);
        return (state.LastError.Length > 0 ? state.LastError : L.P("AI가 일부 줄을 번역하지 않았어요.", "The AI left some lines untranslated."), state.Fatal, state.Issue);
    }

    /// <summary>The short note on characters and tone, "" when the AI refused or said nothing of use.</summary>
    public static async Task<string> MakeStyleMemoAsync(List<SubtitleCue> cues, SubtitleAiMode mode, AiConfig config, Action<string>? onStatus, CancellationToken ct, bool whole = true, Action<AiResult>? onMissingModel = null) {
        var (resolved, modelErr) = await AiClient.ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) return "";
        string memo = await RunPreScanAsync(cues, mode, resolved, onStatus, ct, whole, onMissingModel).ConfigureAwait(false);
        if (IsUsableStyleMemo(memo)) return memo;
        onStatus?.Invoke(AiConnectTexts.SubPreScanSkipped.Now);
        return "";
    }

    static string SubtitleSystemPrompt(SubtitleAiMode mode, string? memo) {
        string taskInstruction = mode switch {
            SubtitleAiMode.ToKorean => "Translate each subtitle line into natural, idiomatic Korean. Keep lines concise and easy to read on screen (1–2 lines max). Keep Korean word endings with their stems in the same timed entry. Preserve short independent replies as separate entries.",
            SubtitleAiMode.ToEnglish => "Translate each subtitle line into natural, idiomatic English. Keep lines concise and easy to read on screen (1–2 lines max).",
            _ => "Fix typos, spacing, punctuation, and awkward line breaks in the original language without changing the meaning.",
        };
        string memoBlock = string.IsNullOrWhiteSpace(memo)
            ? ""
            : $"\nReference notes for consistency across the entire video (follow these character names, forms of address, and speech levels strictly):\n{memo.Trim()}\n";
        // Fixed system prompt (including style memo) placed at the beginning of every chunk request so provider prompt caching applies automatically.
        return $$"""
You are a professional subtitle editor.
{{taskInstruction}}{{memoBlock}}
Input is a JSON object: {"context": [{"orig": "...", "done": "..."}, ...], "lines": [{"i": 0, "t": "original text"}, ...]}.
"context" (when present) contains up to 5 previous lines for tone, politeness level, and pronoun consistency ONLY. Do NOT include "context" items in your output.
Keep names, terminology, forms of address and speech levels consistent between speakers. Never add details or guess unclear speech.
"following" contains unnumbered source lines for reference only. Never return them.
Return ONLY a valid JSON object: {"lines": [{"i": 0, "t": "edited text"}, ...]}.
Return lines in input order, starting with the first line. Keep every "i" index matching the input "lines". Do not add or drop lines. Preserve line breaks with \n where helpful.
""";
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
        bool preScan = false,
        Action<string>? onStatus = null,
        Action<string>? onMemoReady = null,
        Action<int, int, string, string>? onLinePreview = null,
        SubtitleLedger? ledger = null) {
        IoGuard.AssertOffUi();
        state ??= new SubtitleTranslateState();
        var cues = state.Cues ??= file.Cues.OrderBy(c => c.StartMs).ToList();
        if (cues.Count == 0)
            return (false, "", L.P("처리할 자막 줄이 없어요.", "No subtitle lines to process."), 0);

        int effectiveChunkSize = Math.Clamp(chunkSize, 20, 200);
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
        SrtEntry Entry(int i) => new(cues[i].StartMs, cues[i].EndMs, cues[i].Text);
        string target = mode == SubtitleAiMode.ToEnglish ? "en" : mode == SubtitleAiMode.ToKorean ? "ko" : "polish";
        if (ledger != null && state.OutputPath == null) {
            var resume = SubtitleResume.Read(ledger, file.Path, target, Directory.EnumerateFiles(Path.GetDirectoryName(file.Path)!, "*.srt"));
            if (resume.Output != null) {
                for (int i = 0; i < cues.Count; i++) {
                    if (resume.Text(Entry(i)) is not { } kept) continue;
                    state.Resumed++;
                    doneMask[i] = true;
                    results[i] = kept;
                    onLinePreview?.Invoke(i, cues[i].StartMs, cues[i].Text, kept);
                }
                if (!resume.Modified) { state.OutputPath = resume.Output; state.OutputHash = resume.Hash; }
            }
        }
        string outputPath = state.OutputPath ??= NextAvailableSubtitlePath(file.Path, suffix);

        var (resolvedConfig, modelErr) = await AiClient.ResolveModelAsync(config, ct).ConfigureAwait(false);
        if (modelErr != null) {
            return (false, "", modelErr, 0);
        }
        config = resolvedConfig with { ForSubtitles = true };

        // Optional pre-scan pass for long subtitles (2+ chunks): extract character names, forms of address, speech levels, and tone.
        if (preScan && state.Resumed == 0 && totalChunks >= 2 && state.StyleMemo == null) {
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            string memo = await RunPreScanAsync(cues, mode, config, onStatus, ct, onMissingModel: failure => {
                state.Issue = failure.Issue;
                state.LastError = failure.Error;
                state.Fatal = true;
            }).ConfigureAwait(false);
            if (state.Fatal) return (false, "", state.LastError, 0);
            // A refused or empty pre-scan must not stop the work, and a refusal must never ride along as the
            // "memo" on every batch (the model then refuses the lines too): drop it and go straight to the lines.
            if (!IsUsableStyleMemo(memo)) {
                memo = "";
                onStatus?.Invoke(AiConnectTexts.SubPreScanSkipped.Now);
            }
            state.StyleMemo = memo;
            if (!string.IsNullOrWhiteSpace(memo)) onMemoReady?.Invoke(memo);
        } else if (!string.IsNullOrWhiteSpace(state.StyleMemo)) {
            onMemoReady?.Invoke(state.StyleMemo);
        }

        string systemPrompt = SubtitleSystemPrompt(mode, state.StyleMemo);
        int maxTokens = AiClient.RecommendedMaxTokens(config, forTranslation: true);
        void Save() {
            IoGuard.AssertOffUi();
            if (File.Exists(outputPath) && (state.OutputHash == null || SubtitleLedger.HashOfFile(outputPath) != state.OutputHash)) {
                outputPath = state.OutputPath = NextAvailableSubtitlePath(file.Path, suffix);
                state.OutputHash = null;
            }
            string text = BuildSrtText(cues, results);
            WriteAllTextAtomic(outputPath, text, overwrite: state.OutputHash != null);
            string hash = SubtitleLedger.HashOf(Encoding.UTF8.GetBytes(text));
            bool complete = doneMask.All(x => x);
            if (ledger != null) {
                if (mode != SubtitleAiMode.Polish)
                    ledger.Put(hash, new(false, complete, target, cues[^1].EndMs / 1000d, []), state.OutputHash);
                SubtitleResume.Write(ledger, file.Path, target, outputPath, hash,
                    Enumerable.Range(0, cues.Count).Select(i => (Entry(i), doneMask[i], results[i], false)), complete);
            }
            state.OutputHash = hash;
            if (!ct.IsCancellationRequested) onPartialSaved?.Invoke(outputPath);
        }

        for (int chunk = state.NextChunk; chunk < totalChunks; chunk++) {
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            onProgress(chunk + 1, totalChunks);
            int start = chunk * effectiveChunkSize;
            int end = Math.Min(cues.Count, start + effectiveChunkSize);
            string baseLabel = (mode == SubtitleAiMode.Polish ? AiConnectTexts.SubPolishPercent : AiConnectTexts.SubProgressPercent)
                .Format(chunk + 1, totalChunks, (int)Math.Round((0.05 + 0.90 * ((double)chunk / Math.Max(1, totalChunks))) * 100));

            bool rangeOk;
            try {
                rangeOk = await TranslateRangeWithSplitAsync(
                    cues, results, doneMask, start, end, SubtitleContextLines,
                    config, systemPrompt, maxTokens, baseLabel,
                    state, Save, waitIfPaused, onStatus, onLinePreview, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                if (doneMask.Any(x => x)) { Save(); state.SavedChunks = Math.Max(1, state.SavedChunks); }
                throw;
            }

            state.NextChunk = chunk + 1;
            if (!rangeOk) {
                state.KeptOriginalChunks++;
            }
            // A wrong key or an empty balance: the other batches would only be refused the same way.
            if (state.Fatal) {
                if (state.SavedChunks > 0)
                    return (false, outputPath, AiConnectTexts.SubPartialSaved.Format(totalChunks, state.SavedChunks, PathText.NameOf(outputPath), state.LastError), state.KeptOriginalChunks);
                break;
            }
        }

        if (state.SavedChunks == 0 && !doneMask.Any(x => x)) {
            return (false, "", state.Fatal ? state.LastError : AiConnectTexts.MakeLinesLeft.Format(doneMask.Length, PathText.NameOf(file.Path)), state.KeptOriginalChunks);
        }

        if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        onSaving?.Invoke();

        try {
            Save();
            int missing = doneMask.Count(x => !x);
            if (missing > 0)
                return (false, outputPath, AiConnectTexts.MakeLinesLeft.Format(missing, PathText.NameOf(file.Path)), state.KeptOriginalChunks);
            return (true, outputPath, "", 0);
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
        CancellationToken ct, bool whole = true, Action<AiResult>? onMissingModel = null) {
        try {
            string transcript = BuildPreScanTranscript(cues, maxChars: 36000);
            string source = whole ? L.P("전체 원문", "Full transcript") : L.P("먼저 만든 구간", "First available section");
            string scope = source + " · " + L.PF("{0}/{1}줄", "{0}/{1} lines", transcript.Count(c => c == '\n'), cues.Count);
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
                onStatus?.Invoke(scope + " · " + AiConnectTexts.SubPreScanning.Format(sec));
            }
            Report(force: true);
            int preScanMaxTokens = config.Thinks ? 8192 : 1024;
            var res = await AiClient.SendStreamingAsync(
                config, sys, transcript,
                jsonMode: false,
                timeoutSeconds: 240,
                maxTokens: preScanMaxTokens,
                onReasoningDelta: _ => Report(),
                onContentDelta: _ => Report(),
                ct: ct).ConfigureAwait(false);
            if (res.Fatal || res.Issue == AiServiceIssue.Model) onMissingModel?.Invoke(res);
            return res.Ok ? res.Text.Trim() : "";
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return "";
        }
    }

    static readonly string[] RefusalMarks = [
        "i can't", "i cannot", "i can not", "i'm unable", "i am unable", "i won't", "i will not", "i'm sorry", "i apologize",
        "unable to help", "unable to assist", "can't help", "can't assist", "cannot help", "cannot assist", "not able to help",
        "against my", "content policy", "explicit content",
        "도와드릴 수 없", "도와 드릴 수 없", "도움을 드릴 수 없", "도와드리기 어렵", "작성할 수 없", "제공할 수 없", "응할 수 없", "할 수 없습니다", "죄송",
        "お手伝いできません", "対応できません", "申し訳",
        "无法", "不能协助", "不能帮助", "抱歉", "無法",
    ];

    /// <summary>Whether a pre-scan answer is a real character and tone memo rather than an empty answer or a refusal.
    /// A memo is short bullet lines; a refusal is usually one or two sentences that say it cannot help.</summary>
    internal static bool IsUsableStyleMemo(string? memo) {
        string m = (memo ?? "").Trim();
        if (m.Length < 8) return false;
        // A memo with several bullet lines is kept even if a word in it sounds like a refusal.
        int bullets = 0;
        foreach (string line in m.Split('\n')) {
            string t = line.TrimStart();
            if (t.Length > 1 && (t[0] is '-' or '*' or '•' or '・' or '·' || char.IsDigit(t[0]))) bullets++;
        }
        if (bullets >= 3) return true;
        string head = (m.Length > 300 ? m[..300] : m).ToLowerInvariant();
        foreach (string mark in RefusalMarks)
            if (head.Contains(mark, StringComparison.Ordinal)) return false;
        return true;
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

    internal static bool Adjacent(int end, int start) => start - (long)end <= 10000;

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
        Action? save,
        Func<CancellationToken, Task>? waitIfPaused,
        Action<string>? onStatus,
        Action<int, int, string, string>? onLinePreview,
        CancellationToken ct) {
        if (state.Fatal) return false;
        int[] pending = Enumerable.Range(start, end - start).Where(i => !doneMask[i]).ToArray();
        if (pending.Length == 0) return true;
        // Retry sparse omissions together. Only a refusal needs isolation, with a shared
        // budget sufficient to separate a single rejected line by binary subdivision.
        int budget = 3 + 2 * (int)Math.Ceiling(Math.Log2(pending.Length));
        var queue = new Queue<(int[] Rows, int Retry)>();
        queue.Enqueue((pending, 0));
        int refused = 0;
        bool saved = false;
        while (queue.TryDequeue(out var next) && budget-- > 0) {
            var (rows, retry) = next;
            int rangeLen = rows.Length;
            int first = rows[0], ctxStart = first;
            while (first - ctxStart < contextLines && ctxStart > 0 && doneMask[ctxStart - 1] &&
                Adjacent(cues[ctxStart - 1].EndMs, cues[ctxStart].StartMs)) ctxStart--;
            string userJson = BuildSubtitleChunkJson(cues, results, ctxStart, rows, state.Following);
            if (waitIfPaused != null) await waitIfPaused(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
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

            AiResult res;
            using (state.Enter == null ? null : await state.Enter(ct).ConfigureAwait(false)) {
                state.OnRequest?.Invoke();
                ct.ThrowIfCancellationRequested();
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
                            if (ct.IsCancellationRequested || Array.BinarySearch(rows, idx) < 0) return;
                            if (doneMask[idx] || string.IsNullOrWhiteSpace(text)) return;
                            streamedCount++;
                            results[idx] = text;
                            doneMask[idx] = true;
                            onLinePreview?.Invoke(idx, cues[idx].StartMs, cues[idx].Text, text);
                            ReportLive(force: true);
                        });
                        if (firstContent) ReportLive(force: true);
                        else ReportLive();
                    },
                    ct: ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            if (res.Ok) ApplySubtitleChunk(res.Text, results, doneMask, cues, rows, onLinePreview);
            var missing = rows.Where(i => !doneMask[i]).ToArray();
            if (missing.Length < rangeLen) {
                if (!saved) state.SavedChunks++;
                saved = true;
                save?.Invoke();
            }
            state.Issue = res.Issue;
            if (res.Fatal || res.Issue is AiServiceIssue.Access or AiServiceIssue.Credit or AiServiceIssue.Model) {
                state.Fatal = true;
                state.LastError = res.Error;
                return false;
            }
            if (missing.Length == 0) continue;
            state.LastError = !res.Ok ? res.Error : L.P("번역 답변에서 일부 줄을 읽지 못했습니다.", "Some lines were missing from the translation.");
            if (res.RateLimited) {
                if (RateLimits.WaitBefore(res.RetryAfterSec, ++refused) is not { } wait) { state.Fatal = true; return false; }
                await WaitOutAsync(wait, config.Provider == AppSettings.AiCustom ? AiConnectTexts.MakeOwnServer.Now : AiClient.ProviderShortName(config.Provider), onStatus, ct).ConfigureAwait(false);
                queue.Enqueue((missing, retry));
            } else if (!res.Ok && !res.Transient && missing.Length == rangeLen && rangeLen > 1 &&
                res.Error != L.P("AI 응답에서 내용을 읽지 못했어요.", "Could not read text from the AI response.")) {
                int mid = rangeLen / 2;
                queue.Enqueue((rows[..mid], 0));
                queue.Enqueue((rows[mid..], 0));
            } else if (retry < 2 && (rangeLen > 1 || res.Ok || res.Transient)) {
                if (res.Transient) await Task.Delay(retry == 0 ? 2000 : 5000, ct).ConfigureAwait(false);
                queue.Enqueue((missing, retry + 1));
            }
        }
        return pending.All(i => doneMask[i]);
    }

    /// <summary>Waits while a service takes no more requests, saying how long is left.</summary>
    public static async Task WaitOutAsync(TimeSpan wait, string service, Action<string>? say, CancellationToken ct) {
        long until = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        while (until - Environment.TickCount64 is > 0 and var left) {
            int sec = (int)Math.Ceiling(left / 1000.0);
            say?.Invoke(AiConnectTexts.MakeLimitWait.Format(service, sec >= 120 ? L.PF("{0}분", "{0} min", (sec + 59) / 60) : L.PF("{0}초", "{0} s", sec)));
            await Task.Delay((int)Math.Min(left, 1000), ct).ConfigureAwait(false);
        }
    }

    static string BuildSubtitleChunkJson(List<SubtitleCue> cues, string[] results, int ctxStart, int[] rows, string[] following) {
        int start = rows[0];
        var buffer = new ArrayBufferWriter<byte>(4096);
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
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
            if (following.Length > 0) {
                w.WriteStartArray("following");
                foreach (string text in following) w.WriteStringValue(text);
                w.WriteEndArray();
            }
            w.WritePropertyName("lines");
            w.WriteStartArray();
            foreach (int i in rows) {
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

    static int ApplySubtitleChunk(string raw, string[] results, bool[] doneMask, List<SubtitleCue> cues, int[] rows, Action<int, int, string, string>? onLinePreview) {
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
                if (!item.TryGetProperty("i", out var iEl) || iEl.ValueKind != JsonValueKind.Number || !iEl.TryGetInt32(out int idx)) continue;
                if (Array.BinarySearch(rows, idx) < 0) continue;
                if (item.TryGetProperty("t", out var tEl) && tEl.ValueKind == JsonValueKind.String) {
                    string text = (tEl.GetString() ?? "").Replace("\r\n", "\n").Trim();
                    if (text.Length > 0) {
                        if (doneMask[idx]) continue;
                        results[idx] = text;
                        doneMask[idx] = true;
                        onLinePreview?.Invoke(idx, cues[idx].StartMs, cues[idx].Text, text);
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
        if (File.Exists(candidate)) throw new IOException(FileTexts.NotThere.Now);
        return candidate;
    }
}
