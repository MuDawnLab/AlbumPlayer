using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

public sealed record SubtitleGenOutcome(bool Ok, string? SrtPath, string Error, bool Cancelled = false, int SavedChunks = 0, int TotalChunks = 0);
public sealed record SubtitleTranslateOutcome(bool Ok, string? NewPath, string Error, int KeptOriginalChunks = 0, bool Cancelled = false, int SavedChunks = 0, int TotalChunks = 0);

/// <summary>
/// Background speech-to-text subtitle generation queued in MakeLine (cancellable, progress-reporting).
/// Extracts lightweight mono 16kHz 64kbps MP3 audio split into 15-minute (900s) chunks so every chunk
/// stays safely below Whisper's 25MB limit, transcribes each chunk, merges timestamps with cumulative
/// duration offsets, splits into short readable cues, saves without overwriting existing subtitles,
/// and guarantees temp audio cleanup in finally.
/// </summary>
public sealed partial class Catalog {
    const int SttSegmentSeconds = 900; // 15 minutes (~7 MB at 64kbps, well under 25 MB limit)
    const int SttExtractTimeoutMs = 30 * 60 * 1000;

    public Task<SubtitleGenOutcome> GenerateSubtitles(
        string videoPath,
        Action<string>? onProgress = null,
        Action<string>? onPartialSaved = null,
        SttConfig? configOverride = null) {
        string title = AiConnectTexts.SttJobTitle.Format(PathText.NameOf(videoPath));
        var job = Jobs.Start(JobKind2.Make, title, doing: AiConnectTexts.SttDoing.Now);
        var (now, ready, _) = Follow(videoPath);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready);
        // Start right away when not paused even while watching the video; cooperative pause lets it pause between chunks.
        if (entry != null) {
            entry.CooperativePause = true;
            entry.LiveLog = new SubtitleLiveLog();
            Line.MakeNow(entry.Id);
        }

        var work = Task.Run(async () => {
            SubtitleGenOutcome outcome;
            try {
                outcome = entry == null
                    ? new SubtitleGenOutcome(false, null, AiConnectTexts.SttFfmpegMissing.Now)
                    : await GenerateSubtitlesInLine(entry, now, videoPath, job, onProgress, onPartialSaved, configOverride).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                outcome = new SubtitleGenOutcome(false, null, AiConnectTexts.SttCancelled.Now, Cancelled: true);
            } catch (Exception ex) {
                ErrorLog.Note("STT", $"{PathText.NameOf(videoPath)}: {ex.GetType().Name}: {ex.Message}");
                ErrorLog.Quiet(ex);
                outcome = new SubtitleGenOutcome(false, null, FriendlyError.Explain(ex));
            }

            if (outcome.Ok) job.Done(outcome.SrtPath != null ? AiConnectTexts.SttDone.Format(PathText.NameOf(outcome.SrtPath)) : null);
            else if (outcome.Cancelled) job.Cancelled();
            else {
                ErrorLog.Note("STT", $"Failed ({PathText.NameOf(videoPath)}): {outcome.Error}");
                job.Failed(outcome.Error);
            }
            return outcome;
        });
        moving = Task.WhenAll(moving, work);
        return work;
    }

    sealed class SttGenState {
        public required string TempDir;
        public List<string>? Parts;
        public string? SrtPath;
        public readonly List<SrtEntry> AllEntries = new();
        public double OffsetSec;
        public int NextPartIndex;
        public int SavedChunks;
        public bool HasSavedFile;
        public SttConfig? ActiveConfig;
    }

    async Task<SubtitleGenOutcome> GenerateSubtitlesInLine(
        MakeEntry entry,
        Func<string?> now,
        string originalPath,
        JobRegistry.Handle job,
        Action<string>? onProgress,
        Action<string>? onPartialSaved,
        SttConfig? configOverride) {
        var state = new SttGenState { TempDir = Path.Combine(paths.WorkDir, "stt-" + Guid.NewGuid().ToString("N")) };
        try {
            while (true) {
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                try {
                    using (turn.Tools())
                        return await RunGenerateSubtitles(now() ?? originalPath, job, entry.LiveLog, turn, onProgress, onPartialSaved, configOverride, state, job.Stop, either.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
            }
        } finally {
            Line.Leave(entry);
            try {
                if (Directory.Exists(state.TempDir)) Directory.Delete(state.TempDir, recursive: true);
            } catch (Exception ex) {
                ErrorLog.Quiet(ex);
            }
        }
    }

    async Task<SubtitleGenOutcome> RunGenerateSubtitles(
        string videoPath,
        JobRegistry.Handle job,
        SubtitleLiveLog? liveLog,
        MakeTurn turn,
        Action<string>? onProgress,
        Action<string>? onPartialSaved,
        SttConfig? configOverride,
        SttGenState state,
        CancellationToken jobStop,
        CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe)
            return new SubtitleGenOutcome(false, null, AiConnectTexts.SttFfmpegMissing.Now);

        var settings = AppState.Settings;
        var config = state.ActiveConfig ??= configOverride ?? SttClient.CurrentConfig(settings, paths,
            providerOverride: settings.Get(AppSettings.SttProvider) == AppSettings.SttOff ? SttClient.FirstReadyProvider(settings, paths) : null);
        if (!config.IsReady)
            return new SubtitleGenOutcome(false, null, AiConnectTexts.SttNeedKey.Now);

        var splitOptions = SttSplitOptions.From(settings);
        try {
            if (state.Parts == null) {
                Directory.CreateDirectory(state.TempDir);
                string extractMsg = AiConnectTexts.SttExtracting.Now;
                job.Report(0.05, extractMsg);
                onProgress?.Invoke(extractMsg);

                // Extract first audio stream only (-map 0:a:0 -vn -sn -dn), mono 16kHz 64kbps mp3, auto-split into 15-minute (900s) parts.
                // Mapping 0:a:0 explicitly avoids segment muxer failure on videos with subtitle or data streams.
                string pattern = Path.Combine(state.TempDir, "part_%03d.mp3");
                string args = $"-v error -nostdin -i {Ffmpeg.Quote(videoPath)} -map 0:a:0 -vn -sn -dn -ac 1 -ar 16000 -c:a libmp3lame -b:a 64k -f segment -segment_time {SttSegmentSeconds} -reset_timestamps 1 {Ffmpeg.Quote(pattern)}";
                var (exit, _, errors) = Ffmpeg.Run(ffmpeg, args, SttExtractTimeoutMs, stop, quiet: true);
                stop.ThrowIfCancellationRequested();

                var extracted = Directory.GetFiles(state.TempDir, "part_*.mp3").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                if (exit != 0 || extracted.Count == 0) {
                    string errText = (errors ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
                    if (errText.Length > 0) ErrorLog.Note("STT audio extract", errText);
                    string snippet = errText.Length > 160 ? errText[..160] + "…" : errText;
                    string msg = snippet.Length > 0 ? $"{AiConnectTexts.SttNoAudio.Now} ({snippet})" : AiConnectTexts.SttNoAudio.Now;
                    return new SubtitleGenOutcome(false, null, msg);
                }

                state.Parts = extracted;
                state.SrtPath ??= NextAvailableGeneratedSrtPath(videoPath);
            }

            var parts = state.Parts;
            string srtPath = state.SrtPath!;

            for (int i = state.NextPartIndex; i < parts.Count; i++) {
                await turn.WaitWhilePausedAsync(stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                string partFile = parts[i];
                double share = 0.15 + 0.80 * ((double)i / parts.Count);
                int pct = (int)Math.Round(share * 100);
                string stepMsg = AiConnectTexts.SttSending.Format(i + 1, parts.Count, pct);
                job.Report(share, stepMsg);
                onProgress?.Invoke(stepMsg);

                // Probe actual duration of this audio chunk for accurate cumulative offset
                double chunkDurationSec = ProbeAudioDurationSec(ffprobe, partFile, stop) ?? SttSegmentSeconds;

                var sttRes = await SttClient.TranscribeAsync(config, partFile, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();

                // Groq 429 automatic model fallback: whisper-large-v3-turbo <-> whisper-large-v3 (retry once & keep for remaining chunks)
                if (!sttRes.Ok && sttRes.StatusCode == HttpStatusCode.TooManyRequests
                    && config.Provider == AppSettings.SttGroq
                    && !stop.IsCancellationRequested) {
                    string curModel = config.EffectiveModel;
                    string? fallbackModel = curModel.Equals("whisper-large-v3-turbo", StringComparison.OrdinalIgnoreCase)
                        ? "whisper-large-v3"
                        : curModel.Equals("whisper-large-v3", StringComparison.OrdinalIgnoreCase)
                            ? "whisper-large-v3-turbo"
                            : null;
                    if (fallbackModel != null) {
                        ErrorLog.Note("STT", $"Groq 429 on {curModel}; switching to {fallbackModel} for part {i + 1}/{parts.Count}");
                        config = config with { Model = fallbackModel };
                        state.ActiveConfig = config;
                        string switchMsg = AiConnectTexts.SttGroqFallback.Format(fallbackModel, i + 1, parts.Count);
                        job.Report(share, switchMsg);
                        onProgress?.Invoke(switchMsg);
                        sttRes = await SttClient.TranscribeAsync(config, partFile, stop).ConfigureAwait(false);
                        stop.ThrowIfCancellationRequested();
                    }
                }

                if (!sttRes.Ok || sttRes.Chunk == null) {
                    if (state.HasSavedFile) {
                        string partialMsg = AiConnectTexts.SttPartialSaved.Format(parts.Count, state.SavedChunks, PathText.NameOf(srtPath), sttRes.Error);
                        return new SubtitleGenOutcome(false, srtPath, partialMsg, Cancelled: stop.IsCancellationRequested, SavedChunks: state.SavedChunks, TotalChunks: parts.Count);
                    }
                    return new SubtitleGenOutcome(false, null, sttRes.Error, Cancelled: stop.IsCancellationRequested, SavedChunks: 0, TotalChunks: parts.Count);
                }

                var chunkEntries = SubtitleSplitter.SplitChunk(sttRes.Chunk, state.OffsetSec, splitOptions);
                int baseIndex = state.AllEntries.Count;
                state.AllEntries.AddRange(chunkEntries);
                if (liveLog != null) {
                    for (int k = 0; k < chunkEntries.Count; k++) {
                        var ce = chunkEntries[k];
                        liveLog.AddOrUpdateLine(baseIndex + k, AiAssistant.FormatShortStamp(ce.StartMs), "", ce.Text);
                    }
                }
                state.OffsetSec += chunkDurationSec;
                state.SavedChunks = i + 1;
                state.NextPartIndex = i + 1;

                // Flush accumulated cues to disk immediately after each chunk (atomic write) so subtitles appear right away
                // and earlier work is preserved if a later chunk fails or is cancelled.
                if (state.AllEntries.Count > 0) {
                    try {
                        AiAssistant.WriteAllTextAtomic(srtPath, SubtitleSplitter.BuildSrt(state.AllEntries));
                        state.HasSavedFile = true;
                        liveLog?.SetOutputPath(srtPath);
                        onPartialSaved?.Invoke(srtPath);
                    } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) {
                        ErrorLog.Note("STT save", $"{srtPath}: {ex.Message}");
                        return new SubtitleGenOutcome(false, state.HasSavedFile ? srtPath : null, AiConnectTexts.SttSaveFailed.Format(PathText.NameOf(srtPath), FriendlyError.Explain(ex)), SavedChunks: state.SavedChunks, TotalChunks: parts.Count);
                    }
                }

                double doneShare = 0.15 + 0.80 * ((double)(i + 1) / parts.Count);
                job.Report(doneShare);
            }

            if (state.AllEntries.Count == 0 || !state.HasSavedFile) {
                return new SubtitleGenOutcome(false, null, AiConnectTexts.SttEmptyResult.Now, SavedChunks: 0, TotalChunks: parts.Count);
            }

            job.Report(1.0);
            return new SubtitleGenOutcome(true, srtPath, "", SavedChunks: state.SavedChunks, TotalChunks: parts.Count);
        } catch (OperationCanceledException) {
            // Queue yield (turn.Again): let GenerateSubtitlesInLine resume from state.NextPartIndex without re-billing!
            if (!jobStop.IsCancellationRequested) throw;
            int totalParts = state.Parts?.Count ?? 0;
            if (state.HasSavedFile && state.SrtPath != null && totalParts > 0) {
                string partialMsg = AiConnectTexts.SttPartialSaved.Format(totalParts, state.SavedChunks, PathText.NameOf(state.SrtPath), AiConnectTexts.SttCancelled.Now);
                return new SubtitleGenOutcome(false, state.SrtPath, partialMsg, Cancelled: true, SavedChunks: state.SavedChunks, TotalChunks: totalParts);
            }
            return new SubtitleGenOutcome(false, null, AiConnectTexts.SttCancelled.Now, Cancelled: true, SavedChunks: state.SavedChunks, TotalChunks: totalParts);
        }
    }

    /// <summary>
    /// Chooses a non-overwriting subtitle path beside the video:
    /// video.srt -> video.ai.srt -> video.ai2.srt -> video.ai3.srt ...
    /// </summary>
    static string NextAvailableGeneratedSrtPath(string videoPath) {
        string dir = Path.GetDirectoryName(videoPath) ?? "";
        string stem = Path.GetFileNameWithoutExtension(videoPath);
        string first = Path.Combine(dir, stem + ".srt");
        if (!File.Exists(first)) return first;
        string second = Path.Combine(dir, stem + ".ai.srt");
        if (!File.Exists(second)) return second;
        for (int n = 2; n < 1000; n++) {
            string candidate = Path.Combine(dir, $"{stem}.ai{n}.srt");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}.ai-{DateTime.Now:yyyyMMddHHmmss}.srt");
    }

    readonly HashSet<string> translatingSubtitles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True while an AI translation or polish job for <paramref name="path"/> is currently queued or running.</summary>
    public bool IsTranslatingSubtitle(string? path) {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (translatingSubtitles) return translatingSubtitles.Contains(path);
    }

    /// <summary>
    /// Queues AI subtitle translation / polishing in the unified MakeLine queue (supports pause/resume between chunks, cancellation, and live progress).
    /// </summary>
    public Task<SubtitleTranslateOutcome> TranslateSubtitles(
        SubtitleFile file,
        SubtitleAiMode mode,
        Action<string>? onProgress = null,
        Action<string>? onPartialSaved = null) {
        string subPath = file.Path;
        lock (translatingSubtitles) {
            if (!translatingSubtitles.Add(subPath)) {
                return Task.FromResult(new SubtitleTranslateOutcome(false, null, AiConnectTexts.SubAlreadyTranslating.Now));
            }
        }
        string name = PathText.NameOf(subPath);
        string title = mode switch {
            SubtitleAiMode.ToKorean => AiConnectTexts.SubJobTitleKo.Format(name),
            SubtitleAiMode.ToEnglish => AiConnectTexts.SubJobTitleEn.Format(name),
            _ => AiConnectTexts.SubJobTitlePolish.Format(name),
        };
        string doing = mode == SubtitleAiMode.Polish
            ? AiConnectTexts.SubDoingPolish.Now
            : AiConnectTexts.SubDoingTranslate.Now;
        var job = Jobs.Start(JobKind2.Make, title, doing: doing);
        var (now, ready, _) = Follow(file.Path);
        var entry = Line.Add(job, asked: true, title, now, ready);
        entry.CooperativePause = true;
        entry.LiveLog = new SubtitleLiveLog();
        Line.MakeNow(entry.Id);

        var work = Task.Run(async () => {
            SubtitleTranslateOutcome outcome;
            try {
                outcome = await TranslateSubtitlesInLine(entry, file, mode, job, onProgress, onPartialSaved).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                outcome = new SubtitleTranslateOutcome(false, null, AiConnectTexts.SubCancelled.Now, Cancelled: true);
            } catch (Exception ex) {
                ErrorLog.Note("STT translate", $"{name}: {ex.GetType().Name}: {ex.Message}");
                ErrorLog.Quiet(ex);
                outcome = new SubtitleTranslateOutcome(false, null, FriendlyError.Explain(ex));
            } finally {
                lock (translatingSubtitles) translatingSubtitles.Remove(subPath);
            }

            if (outcome.Ok) job.Done(!string.IsNullOrEmpty(outcome.NewPath) ? AiConnectTexts.SubDone.Format(PathText.NameOf(outcome.NewPath)) : null);
            else if (outcome.Cancelled) job.Cancelled();
            else {
                ErrorLog.Note("STT translate", $"Failed ({name}): {outcome.Error}");
                job.Failed(outcome.Error);
            }
            return outcome;
        });
        moving = Task.WhenAll(moving, work);
        return work;
    }

    async Task<SubtitleTranslateOutcome> TranslateSubtitlesInLine(
        MakeEntry entry,
        SubtitleFile file,
        SubtitleAiMode mode,
        JobRegistry.Handle job,
        Action<string>? onProgress,
        Action<string>? onPartialSaved) {
        var state = new AiAssistant.SubtitleTranslateState();
        try {
            while (true) {
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                try {
                    var settings = AppState.Settings;
                    var cfg = AiClient.SubtitleConfig(settings, paths);
                    if (!cfg.IsReady)
                        return new SubtitleTranslateOutcome(false, null, AiConnectTexts.SubNeedAi.Now);

                    int chunkLines = settings.Get(AppSettings.SubChunkLines);
                    bool preScan = settings.Get(AppSettings.SubPreScan);
                    var liveLog = entry.LiveLog;

                    var (ok, newPath, error, keptOriginalChunks) = await AiAssistant.ProcessSubtitleAsync(
                        file, mode, cfg,
                        (done, total) => {
                            double share = 0.05 + 0.90 * ((double)(done - 1) / Math.Max(1, total));
                            int pct = (int)Math.Round(share * 100);
                            string stepMsg = (mode == SubtitleAiMode.Polish ? AiConnectTexts.SubPolishPercent : AiConnectTexts.SubProgressPercent)
                                .Format(done, total, pct);
                            job.Report(share, stepMsg);
                            onProgress?.Invoke(stepMsg);
                        },
                        either.Token,
                        waitIfPaused: turn.WaitWhilePausedAsync,
                        onSaving: () => {
                            string saveMsg = AiConnectTexts.SubSaving.Now;
                            job.Report(0.97, saveMsg);
                            onProgress?.Invoke(saveMsg);
                        },
                        onPartialSaved: savedPath => {
                            liveLog?.SetOutputPath(savedPath);
                            onPartialSaved?.Invoke(savedPath);
                        },
                        state: state,
                        chunkSize: chunkLines,
                        preScan: preScan,
                        onStatus: statusMsg => {
                            job.Say(statusMsg);
                            onProgress?.Invoke(statusMsg);
                        },
                        onMemoReady: memo => liveLog?.SetMemo(memo),
                        onLinePreview: (idx, startMs, orig, translated) => {
                            liveLog?.AddOrUpdateLine(idx, AiAssistant.FormatShortStamp(startMs), orig, translated);
                        }).ConfigureAwait(false);

                    if (!ok) {
                        string? savedPath = string.IsNullOrEmpty(newPath) ? null : newPath;
                        return new SubtitleTranslateOutcome(false, savedPath, error, keptOriginalChunks, Cancelled: job.Stop.IsCancellationRequested, SavedChunks: state.SavedChunks, TotalChunks: state.TotalChunks);
                    }

                    job.Report(1.0);
                    return new SubtitleTranslateOutcome(true, newPath, "", keptOriginalChunks, SavedChunks: state.SavedChunks, TotalChunks: state.TotalChunks);
                } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) {
                    // Queue yield: loop resumes from state.NextChunk with the same outputPath and results (zero double-billing).
                } catch (OperationCanceledException) when (job.Stop.IsCancellationRequested) {
                    if (state.SavedChunks > 0 && !string.IsNullOrEmpty(state.OutputPath) && state.TotalChunks > 0) {
                        string partialMsg = AiConnectTexts.SubPartialSaved.Format(state.TotalChunks, state.SavedChunks, PathText.NameOf(state.OutputPath), AiConnectTexts.SubCancelled.Now);
                        return new SubtitleTranslateOutcome(false, state.OutputPath, partialMsg, state.KeptOriginalChunks, Cancelled: true, SavedChunks: state.SavedChunks, TotalChunks: state.TotalChunks);
                    }
                    return new SubtitleTranslateOutcome(false, null, AiConnectTexts.SubCancelled.Now, state.KeptOriginalChunks, Cancelled: true, SavedChunks: state.SavedChunks, TotalChunks: state.TotalChunks);
                }
            }
        } finally {
            Line.Leave(entry);
        }
    }

    static double? ProbeAudioDurationSec(string ffprobe, string audioPath, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe,
                "-v error -show_entries format=duration -of default=nw=1:nk=1 " + Ffmpeg.Quote(audioPath),
                30000, stop, quiet: true);
            if (exit != 0) return null;
            string raw = Encoding.UTF8.GetString(output).Trim();
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) && double.IsFinite(sec) && sec > 0)
                return sec;
        } catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(ex);
        }
        return null;
    }
}
