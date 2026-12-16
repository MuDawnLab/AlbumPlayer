using System.IO;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

public sealed record SubtitleTranslateOutcome(bool Ok, string? NewPath, string Error, int KeptOriginalChunks = 0, bool Cancelled = false, int SavedChunks = 0, int TotalChunks = 0);

/// <summary>
/// Subtitles made from a video's sound (<see cref="SubtitleMaking"/>) and subtitle files translated or polished with AI. Both stand in
/// the line of what is made, beside the videos and GIFs: several at once, whatever plays.
/// </summary>
public sealed partial class Catalog {
    readonly HashSet<string> makingSubtitles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which subtitle files this program made.</summary>
    public SubtitleLedger SubtitlesMade => subtitlesMade ??= new SubtitleLedger(paths.SubtitlesMadeFile);
    SubtitleLedger? subtitlesMade;

    /// <summary>The making of some video's subtitles began or ended. Any thread.</summary>
    public event Action? SubtitleMakingChanged;

    /// <summary>True while this video's subtitles are being made (or wait to be).</summary>
    public bool IsMakingSubtitles(string? videoPath) {
        if (string.IsNullOrWhiteSpace(videoPath)) return false;
        lock (makingSubtitles) return makingSubtitles.Contains(videoPath);
    }

    /// <summary>Makes a video's subtitles in the background, translated as they come. Asked for twice, the second one only says so.</summary>
    public Task<SubtitleMakeOutcome> MakeSubtitles(SubtitleMakePlan plan, CancellationToken cancel = default) {
        var timing = plan.Timing ?? new SubtitleTiming();
        var settings = AppState.Settings;
        plan = plan.Freeze(settings) with {
            Timing = timing,
            Review = plan.Review || plan.ExpectedBatch is { Resumed: > 0 } && settings.Get(AppSettings.SubReview)
        };
        string path = plan.VideoPath, name = PathText.NameOf(path);
        lock (makingSubtitles) {
            if (!makingSubtitles.Add(path)) return Task.FromResult(new SubtitleMakeOutcome(false, null, null, AiConnectTexts.MakeAlready.Now));
            if (plan.FromOriginal is { } source) {
                lock (translatingSubtitles) {
                    if (!translatingSubtitles.Add(source)) {
                        makingSubtitles.Remove(path);
                        return Task.FromResult(new SubtitleMakeOutcome(false, null, null, AiConnectTexts.SubAlreadyTranslating.Now));
                    }
                }
            }
        }
        string title = plan.FromOriginal == null ? AiConnectTexts.SttJobTitle.Format(name) :
            (plan.Translate == SubtitleAiMode.ToEnglish ? AiConnectTexts.SubJobTitleEn : AiConnectTexts.SubJobTitleKo).Format(name);
        var job = Jobs.Start(JobKind2.Make, title, doing: AiConnectTexts.SttDoing.Now);
        var (now, ready, _) = Follow(path);
        var entry = Line.Add(job, asked: true, title, now, ready, beside: true);
        entry.LiveLog = new SubtitleLiveLog();
        AiHistory.Track(job, path, plan.Translate == null ? AiOperation.Listen : plan.FromOriginal != null ? AiOperation.Translate
            : plan.Translate == SubtitleAiMode.ToEnglish ? AiOperation.HearEnglish : AiOperation.Both, input: plan.ExpectedInput, results: plan.Results);
        AiHistory.Details(job.Id, row => row with {
            SpeechProvider = plan.FromOriginal == null ? plan.Stt.Provider : null,
            SpeechModel = plan.FromOriginal == null ? plan.Stt.EffectiveModel : null,
            TranslationProvider = plan.Ai?.Provider, TranslationModel = plan.Ai?.EffectiveModel,
            Language = plan.Translate == SubtitleAiMode.ToEnglish ? "en" : plan.Translate == null ? null : "ko"
        });
        void Price(double seconds, double audio, int? characters, int? allCharacters) => AiHistory.Estimate(job.Id, AiEstimate.For(seconds,
            plan.FromOriginal == null && audio > 0 ? plan.Stt.Provider : null, plan.Stt.EffectiveModel,
            plan.Translate != null ? plan.Ai?.Provider : null, plan.Ai?.EffectiveModel ?? "", audio, characters, allCharacters) with {
                Review = plan.Translate != null && plan.Review
            });
        if (plan.PreviewSeconds is { } length) Price(length, plan.PreviewSpeech ?? length, plan.PreviewCharacters, plan.ExpectedBatch?.AllCharacters);
        plan = plan with { OnDuration = Price, OnSubtitleProgress = data => AiHistory.SubtitleState(job.Id, data) };
        SubtitleMakingChanged?.Invoke();

        var work = Task.Run(async () => {
            SubtitleMakeOutcome outcome;
            string temp = Path.Combine(paths.WorkDir, "stt-" + Guid.NewGuid().ToString("N"));
            try {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, cancel);
                plan.DisplayStop?.Invoke(stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                if (plan.DurationSeconds == null && SubtitleMaking.Finished(plan, SubtitlesMade, FfprobePath, stop.Token) is { } done) {
                    outcome = done;
                    entry.LiveLog.SetOutputPath(done.Path);
                    if (!stop.IsCancellationRequested) plan.OnShow?.Invoke(done.Path!);
                } else if (FfmpegPath is not { } ffmpeg || FfprobePath == null && plan.DurationSeconds == null) outcome = new(false, null, null, AiConnectTexts.SttFfmpegMissing.Now);
                else {
                    using var turn = await Line.Take(entry, stop.Token).ConfigureAwait(false);
                    timing.Mark(ref timing.Turn);
                    var current = now() ?? path;
                    if (plan.ExpectedInput == null && AiSource.Read(current) is { } input) {
                        plan = plan with { StartedWith = input };
                        AiHistory.Details(job.Id, row => row with { Input = input });
                    }
                    using (turn.Tools())
                        outcome = await new SubtitleMaking(plan, current, ffmpeg, FfprobePath ?? "", temp, SubtitlesMade, job, entry.LiveLog, turn).RunAsync(stop.Token).ConfigureAwait(false);
                }
            } catch (OperationCanceledException) {
                outcome = new(false, null, null, AiConnectTexts.SttCancelled.Now, Cancelled: true);
            } catch (Exception ex) {
                ErrorLog.Note("STT", $"{name}: {ex.GetType().Name}: {ex.Message}");
                ErrorLog.Quiet(ex);
                outcome = new(false, null, null, FriendlyError.Explain(ex));
            } finally {
                timing.Save(paths.Root, plan);
                Line.Leave(entry);
                try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); } catch (Exception ex) { ErrorLog.Quiet(ex); }
                lock (makingSubtitles) makingSubtitles.Remove(path);
                if (plan.FromOriginal is { } source) lock (translatingSubtitles) translatingSubtitles.Remove(source);
            }
            AiHistory.Details(job.Id, row => row with {
                Review = outcome.Review, Issue = outcome.Issue, Original = outcome.Ok ? null : outcome.Original
            });
            if (outcome.Path is { } output && AiSource.Read(output) is { } saved) {
                AiHistory.RecordedOutput(job.Id, saved);
            }
            if (outcome.Ok) {
                string done = outcome.Path != null ? AiConnectTexts.MakeDone.Format(PathText.NameOf(outcome.Path)) : "";
                job.Done(outcome.Note.Length > 0 ? (done + " " + outcome.Note).Trim() : done);
            } else if (outcome.Cancelled) job.Cancelled();
            else {
                ErrorLog.Note("STT", $"Failed ({name}): {outcome.Error}");
                job.Failed(outcome.Error);
            }
            SubtitleMakingChanged?.Invoke();
            return outcome;
        });
        moving = Task.WhenAll(moving, work);
        return work;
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
        Action<string>? onPartialSaved = null,
        bool switchAiWhenUnfinished = false) {
        var settings = AppState.Settings;
        var initial = AiClient.SubtitleConfig(settings, paths);
        int chunkLines = settings.Get(AppSettings.SubChunkLines);
        bool preScan = settings.Get(AppSettings.SubPreScan);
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
        var entry = Line.Add(job, asked: true, title, now, ready, beside: true);
        entry.LiveLog = new SubtitleLiveLog();
        AiHistory.Track(job, subPath, mode switch {
            SubtitleAiMode.ToEnglish => AiOperation.English, SubtitleAiMode.Polish => AiOperation.Polish, _ => AiOperation.Korean
        });

        var work = Task.Run(async () => {
            SubtitleTranslateOutcome outcome;
            try {
                outcome = await TranslateSubtitlesInLine(entry, file, mode, job, initial, chunkLines, preScan, onProgress, onPartialSaved, switchAiWhenUnfinished).ConfigureAwait(false);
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
        AiConfig initial, int chunkLines, bool preScan,
        Action<string>? onProgress,
        Action<string>? onPartialSaved,
        bool switchAiWhenUnfinished = false) {
        var state = new AiAssistant.SubtitleTranslateState();
        // switchAiWhenUnfinished: when the AI refused part of it, answered empty or stopped (anything but a key problem),
        // the next AI with a saved key takes over from the lines still untranslated (DeepSeek first). Same output file.
        AiConfig? takeOver = null;
        var triedProviders = new HashSet<string>(StringComparer.Ordinal);
        try {
            while (true) {
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                try {
                    var cfg = takeOver ?? initial;
                    if (!cfg.IsReady)
                        return new SubtitleTranslateOutcome(false, null, AiConnectTexts.SubNeedAi.Now);
                    triedProviders.Add(cfg.Provider);

                    var liveLog = entry.LiveLog;
                    state.Enter = token => SubtitleMaking.TranslationSlot(turn, token);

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
                        ledger: SubtitlesMade,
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

                    AiHistory.Details(job.Id, row => row with { TranslationProvider = cfg.Provider,
                        TranslationModel = cfg.EffectiveModel, Issue = ok ? AiServiceIssue.None : state.Issue });
                    if (state.DoneMask is { } finished) AiHistory.SubtitleState(job.Id, new(null, cfg.EffectiveModel,
                        mode == SubtitleAiMode.ToEnglish ? "en" : mode == SubtitleAiMode.ToKorean ? "ko" : "polish",
                        0, true, finished.Length, finished.Count(x => x), state.Resumed));
                    if (!string.IsNullOrWhiteSpace(newPath) && AiSource.Read(newPath) is { } result) AiHistory.RecordedOutput(job.Id, result);
                    if (switchAiWhenUnfinished && state.Issue is not (AiServiceIssue.Model or AiServiceIssue.Access or AiServiceIssue.Credit) && !job.Stop.IsCancellationRequested
                        && state.DoneMask is { } doneMask && Array.IndexOf(doneMask, false) >= 0
                        && !SubtitleAiSwitch.LooksLikeKeyOrBalance(ok ? state.LastError : error)
                        && SubtitleAiSwitch.Next(paths, triedProviders) is { } next) {
                        string fromName = AiClient.ProviderShortName(cfg.Provider);
                        string toName = AiClient.ProviderShortName(next.Provider);
                        string why = string.IsNullOrWhiteSpace(ok ? state.LastError : error) ? "" : $" ({(ok ? state.LastError : error)})";
                        onProgress?.Invoke(AiConnectTexts.MakeSwitchAi.Format(fromName, toName) + why);
                        ErrorLog.Note("STT translate", $"switch {cfg.Provider} -> {next.Provider}");
                        takeOver = next;
                        state.NextChunk = 0;
                        state.KeptOriginalChunks = 0;
                        state.LastError = "";
                        state.Fatal = false;
                        continue;
                    }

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
}

/// <summary>Which subtitle AI takes over when one did not finish (personal one-click translation).</summary>
static class SubtitleAiSwitch {
    /// <summary>DeepSeek first, then the others whose key is saved.</summary>
    static readonly string[] Order = [
        AppSettings.AiDeepSeek, AppSettings.AiGrok, AppSettings.AiGemini, AppSettings.AiOpenRouter,
        AppSettings.AiOpenAi, AppSettings.AiAnthropic,
    ];

    public static AiConfig? Next(AppPaths? paths, ISet<string> tried) {
        foreach (string p in Order) {
            if (tried.Contains(p) || !AiClient.HasKey(paths, p)) continue;
            string key = AiClient.LoadKey(paths, p);
            if (string.IsNullOrWhiteSpace(key)) continue;
            return new AiConfig(p, key, "", "", AppSettings.EffortAuto, paths);
        }
        return null;
    }

    /// <summary>A wrong key or no money left: only the person can fix it, so no other AI is tried.</summary>
    public static bool LooksLikeKeyOrBalance(string? error) {
        string e = (error ?? "").ToLowerInvariant();
        return e.Contains("401") || e.Contains("403") || e.Contains("402") || e.Contains("unauthorized") || e.Contains("invalid api key")
            || e.Contains("incorrect api key") || e.Contains("insufficient") || e.Contains("balance") || e.Contains("quota")
            || e.Contains("키가") || e.Contains("잔액") || e.Contains("크레딧");
    }
}
