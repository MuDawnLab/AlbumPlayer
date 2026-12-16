using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

internal sealed class SubtitleTiming {
    readonly Stopwatch clock = Stopwatch.StartNew();
    internal long Turn = -1, Audio = -1, Request = -1, Source = -1, Translate = -1, Line = -1, Screen = -1;
    internal double Seconds;
    internal void Mark(ref long field) => Interlocked.CompareExchange(ref field, clock.ElapsedMilliseconds, -1);
    static readonly Lock gate = new();
    internal void Save(string root, SubtitleMakePlan plan) {
        try {
            static string Name(string? value) => Regex.Replace(value ?? "-", @"[^\p{L}\p{N}._:-]", "_");
            string row = FormattableString.Invariant($"{Name(plan.Stt.Provider)} {Name(plan.Stt.EffectiveModel)} {Name(plan.Ai?.Provider)} {Name(plan.Ai?.EffectiveModel)} audioSec={Seconds:0.###} click=0 turn={Turn} audio={Audio} request={Request} source={Source} translate={Translate} line={Line} screen={Screen}");
            lock (gate) {
                string file = Path.Combine(root, "subtitle-timing.txt");
                var rows = File.Exists(file) ? File.ReadLines(file).TakeLast(199).ToList() : [];
                rows.Add(row);
                File.WriteAllLines(file, rows);
            }
        } catch (Exception) { }
    }
}

/// <summary>How one video's subtitles are to be made.</summary>
public sealed record SubtitleMakePlan(string VideoPath) {
    internal double? DurationSeconds { get; init; }
    internal SubtitleTiming? Timing { get; init; }
    internal AiSource? StartedWith { get; init; }
    /// <summary>The speech-to-text service.</summary>
    public required SttConfig Stt { get; init; }
    /// <summary>The language to translate into, null for none.</summary>
    public SubtitleAiMode? Translate { get; init; }
    /// <summary>The AI that translates (only with <see cref="Translate"/>).</summary>
    public AiConfig? Ai { get; init; }
    internal Action<double, double, int?, int?>? OnDuration { get; init; }
    internal Action<SubtitleProgress>? OnSubtitleProgress { get; init; }
    internal BatchVideo? ExpectedBatch { get; init; }
    internal AiHistory.ResultGroup? Results { get; init; }
    internal string? ExpectedLanguage { get; init; }
    internal Func<SttConfig, string, CancellationToken, Task<SttResult>> Transcribe { get; init; } = SttClient.TranscribeAsync;
    public bool ReuseFinished { get; init; }
    internal SttSplitOptions? Split { get; init; }
    internal int? Batch { get; init; }
    internal SubtitleMakePlan Freeze(SettingsSnapshot settings) => this with {
        Split = Split ?? SttSplitOptions.From(settings),
        Batch = Batch ?? settings.Get(AppSettings.SubChunkLines),
        FirstMinutes = FirstMinutes ?? settings.Get(AppSettings.SttFirstPieceMinutes),
        NextMinutes = NextMinutes ?? settings.Get(AppSettings.SttPieceMinutes),
    };
    public int? FirstMinutes { get; init; }
    public int? NextMinutes { get; init; }
    internal double? PreviewSeconds { get; init; }
    internal double? PreviewSpeech { get; init; }
    internal int? PreviewCharacters { get; init; }
    internal AiSource? ExpectedInput { get; init; }
    internal string? ExpectedSubtitleHash { get; init; }
    public bool PreScan { get; init; }
    public bool KeepOriginal { get; init; }
    /// <summary>An original this program made before is taken over, and only what is missing is recognised.</summary>
    public bool PreserveExisting { get; init; }
    public bool Reuse { get; init; } = true;
    /// <summary>Only translate this subtitle file (the person's, or one made before); nothing is recognised.</summary>
    public string? FromOriginal { get; init; }
    /// <summary>Where the person is watching now, in seconds (any thread); null or no answer: from the start.</summary>
    public Func<double?>? Position { get; init; }
    internal Func<bool>? Dragging { get; init; }
    internal Action<CancellationToken>? DisplayStop { get; init; }
    internal Func<double>? Speed { get; init; }
    internal Action<SubtitleFile>? Preview { get; init; }
    internal Action<string, IReadOnlyList<SrtEntry>>? OnCorrection { get; init; }
    public bool Adaptive { get; init; } = true;
    public int OpeningSeconds { get; init; } = 10;
    public bool Review { get; init; }
    public bool StartAtCurrent { get; init; }
    /// <summary>When the AI leaves lines out, the next AI with a saved key goes on with them.</summary>
    public bool SwitchAi { get; init; }
    /// <summary>What is being done, in words (any thread).</summary>
    public Action<string>? OnProgress { get; init; }
    /// <summary>A subtitle file to show, new or written again (any thread).</summary>
    public Action<string>? OnShow { get; init; }

    /// <summary>The plan the settings make: what one press does.</summary>
    public static SubtitleMakePlan FromSettings(string videoPath, SettingsSnapshot settings, AppPaths paths) {
        var translate = AfterMake(settings);
        var ai = translate != null && AiClient.IsSubtitleReady(settings, paths) ? AiClient.SubtitleConfig(settings, paths) : null;
        return new SubtitleMakePlan(videoPath) {
            ReuseFinished = true,
            Split = SttSplitOptions.From(settings),
            Batch = settings.Get(AppSettings.SubChunkLines),
            Stt = SttClient.CurrentConfig(settings, paths),
            Translate = ai != null ? translate : null,
            Ai = ai,
            PreScan = settings.Get(AppSettings.SubPreScan),
            KeepOriginal = settings.Get(AppSettings.SubKeepOriginal),
            FirstMinutes = settings.Get(AppSettings.SttFirstPieceMinutes),
            NextMinutes = settings.Get(AppSettings.SttPieceMinutes),
            Adaptive = settings.AdaptiveSubtitles,
            OpeningSeconds = settings.Get(AppSettings.SubOpeningSeconds),
            Review = settings.Get(AppSettings.SubReview),
            StartAtCurrent = settings.Get(AppSettings.SubStart) == AppSettings.SubCurrent,
        };
    }

    /// <summary>The language the settings translate into right after making, null for none.</summary>
    public static SubtitleAiMode? AfterMake(SettingsSnapshot settings) => settings.Get(AppSettings.SubAfterMake) switch {
        AppSettings.SubAfterKo => SubtitleAiMode.ToKorean,
        AppSettings.SubAfterEn => SubtitleAiMode.ToEnglish,
        AppSettings.SubAfterNone => null,
        _ => L.Korean ? SubtitleAiMode.ToKorean : SubtitleAiMode.ToEnglish,
    };
}

/// <param name="Path">The file to show: the translation, or what was heard when nothing was translated.</param>
/// <param name="Original">What was heard, when it was left beside the translation.</param>
/// <param name="Note">Something worth a line although it went well ("" otherwise).</param>
/// <param name="LinesLeft">Lines the AI did not translate.</param>
public sealed record SubtitleMakeOutcome(bool Ok, string? Path, string? Original, string Error, string Note = "", bool Cancelled = false, bool Translated = false, int LinesLeft = 0) {
    internal ReviewResult Review { get; init; }
    internal AiServiceIssue Issue { get; init; }
}

internal enum ReviewResult { None, Complete, Skipped, Changed, Cancelled, Failed }

/// <summary>
/// Makes one video's subtitles piece by piece, from the beginning or optionally from the playback position.
/// Each piece knows its own place in the video, whatever came of the others.
/// While the next piece is being recognised the ones that are ready are translated, nearest to the person first, and the file
/// on screen grows with every few lines. What was heard is kept in a file of its own until the translation is whole, so it
/// never has to be recognised twice.
/// </summary>
sealed class SubtitleMaking {
    AiServiceIssue speechIssue, translationIssue;
    ReviewResult review;
    /// <summary>A little before where the person is, so that the line being spoken is whole.</summary>
    const double LeadSec = 4;
    /// <summary>A shorter rest than this joins the piece beside it.</summary>
    const double CrumbSec = 60;
    const int ExtractTimeoutMs = 10 * 60 * 1000;

    // Two videos' sound is cut out at a time, so that a playing video's drive is not asked for too much at once.
    static readonly Slots cutting = new(() => 2);
    static readonly Slots translating = new(() => AppState.Settings.Get(AppSettings.SubAtOnce));
    static readonly Slots urgent = new(() => 1);
    internal static Task<IDisposable> TranslationSlot(MakeTurn turn, CancellationToken stop) => translating.Enter(turn, stop);
    readonly Slots speech = new(() => 1);
    static readonly ConcurrentDictionary<string, Slots> oneByOne = new();

    // Choose at handoff, since the foreground window can change while requests are queued.
    sealed class Slots(Func<int> capacity) {
        readonly Lock sync = new();
        readonly List<(MakeTurn Turn, TaskCompletionSource Signal)> queue = [];
        int used;

        void Grant() {
            while (used < capacity() && queue.Count > 0) {
                int index = Math.Max(0, queue.FindIndex(q => q.Turn.Current));
                var next = queue[index];
                queue.RemoveAt(index);
                if (next.Signal.TrySetResult()) used++;
            }
        }

        sealed class Lease(Slots slots, MakeTurn turn) : IDisposable {
            public void Dispose() {
                turn.EndPiece();
                slots.Release();
            }
        }

        void Release() { lock (sync) { used--; Grant(); } }

        internal async Task<IDisposable> Enter(MakeTurn turn, CancellationToken stop) {
            while (true) {
                await turn.WaitWhilePausedAsync(stop).ConfigureAwait(false);
                var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = stop.Register(() => signal.TrySetCanceled(stop));
                lock (sync) { queue.Add((turn, signal)); Grant(); }
                await signal.Task.ConfigureAwait(false);
                if (turn.BeginPiece()) return new Lease(this, turn);
                Release();
            }
        }
    }

    sealed class Piece(double from, double to, List<SrtEntry> lines, string language) {
        public readonly string Language = language;
        public readonly bool[] Copied = new bool[lines.Count];
        public readonly double From = from, To = to;
        public readonly List<SrtEntry> Lines = lines;
        public readonly string[] Texts = lines.Select(l => l.Text).ToArray();
        public readonly bool[] Done = new bool[lines.Count];
        public readonly bool[] Manual = new bool[lines.Count];
        public readonly bool[] Tried = new bool[lines.Count];
        public int Number;
        public int Left => Done.Count(d => !d);
    }

    readonly SubtitleMakePlan plan;
    readonly SubtitleTiming timing;
    readonly string video, videoKey, folder, stem, ffmpeg, ffprobe, tempDir;
    readonly SubtitleLedger ledger;
    readonly JobRegistry.Handle job;
    readonly SubtitleLiveLog? log;
    readonly MakeTurn turn;
    readonly SttSplitOptions split;
    readonly double firstSec, nextSec;
    readonly int batch;

    readonly Lock gate = new();
    readonly List<Piece> pieces = new();
    readonly SemaphoreSlim news = new(0);
    readonly SemaphoreSlim saving = new(1);
    SubtitleOut original, translated;
    readonly SttConfig stt;
    CancellationTokenSource? workers;
    int restored;
    int speechRequests;
    SubtitleAiMode? mode;
    double? duration;
    string heard = "", language = "", stopped = "", aiError = "", note = "";
    volatile bool decided, allHeard, aiStopped;
    // Hearing is over, whether all of it was heard or it stopped.
    volatile bool heardOut;
    string? memo;
    string recogniserSays = "", translatorSays = "";
    long saveAt;

    public SubtitleMaking(SubtitleMakePlan plan, string video, string ffmpeg, string ffprobe, string tempDir, SubtitleLedger ledger, JobRegistry.Handle job, SubtitleLiveLog? log, MakeTurn turn) {
        (this.plan, this.video, this.ffmpeg, this.ffprobe, this.tempDir, this.ledger, this.job, this.log, this.turn) = (plan, video, ffmpeg, ffprobe, tempDir, ledger, job, log, turn);
        timing = plan.Timing ?? new();
        folder = System.IO.Path.GetDirectoryName(video) ?? "";
        stem = System.IO.Path.GetFileNameWithoutExtension(video);
        videoKey = SubtitleMark.Key(video);
        split = plan.Split!;
        firstSec = plan.FirstMinutes!.Value * 60.0;
        nextSec = (plan.Adaptive && plan.Translate != null && plan.FromOriginal == null
            ? AppSettings.SttPieceMinutes.Default : plan.NextMinutes!.Value) * 60.0;
        batch = plan.Batch!.Value;
        stt = plan.Stt;
        mode = plan.Ai is { IsReady: true } ? plan.Translate : null;
        original = new SubtitleOut(ledger, _ => "");
        translated = new SubtitleOut(ledger, n => Named(n, mode == SubtitleAiMode.ToEnglish ? "eng" : "kor", plainFirst: true), plan.PreserveExisting, plan.FromOriginal);
    }

    // "video.srt", "video (kor).srt", "video (kor 2).srt", …
    string Named(int n, string tag, bool plainFirst) {
        if (!plainFirst) n++;
        return System.IO.Path.Combine(folder, stem + (n == 0 ? "" : n == 1 ? $" ({tag})" : $" ({tag} {n})") + ".srt");
    }

    string Target => mode == SubtitleAiMode.ToEnglish ? "en" : "ko";

    internal static SubtitleMakeOutcome? Finished(SubtitleMakePlan plan, SubtitleLedger ledger, string? probe, CancellationToken stop) {
        if (!plan.ReuseFinished || !plan.Reuse || plan.ExpectedBatch != null || plan.ExpectedInput != null) return null;
        string video = plan.VideoPath, stem = Path.GetFileNameWithoutExtension(video);
        string target = plan.Translate == SubtitleAiMode.ToEnglish ? "en" : "ko";
        string key = SubtitleMark.Key(video);
        double? length = plan.DurationSeconds;
        try {
            string? match = null;
            foreach (string path in Directory.EnumerateFiles(Path.GetDirectoryName(video) ?? "", "*.srt")) {
                stop.ThrowIfCancellationRequested();
                if (!NamedLikeOurs(Path.GetFileNameWithoutExtension(path), stem) || ledger.Of(path) is not { } mark) continue;
                if (mark.VideoKey.Length == 0 || key.Length == 0)
                    length ??= probe == null ? null : ReadSeconds(probe, video, stop);
                if (!mark.Matches(key, length)) continue;
                if (!mark.Whole) {
                    if (mark.Original || mark.Language == target && File.Exists(ledger.ResumeFile(video, target))) return null;
                    continue;
                }
                if (plan.Translate == null ? mark.Original : !mark.Original && mark.Language == target) match ??= path;
            }
            if (match != null) return new(true, match, plan.Translate == null ? match : null, "",
                L.PF("이미 만든 자막을 보여 드립니다. 다시 만들려면 [{0}]를 누르세요.",
                    "Showing the finished subtitles. To make them again, select [{0}].", AiConnectTexts.SttChooseButton.Now),
                Translated: plan.Translate != null);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(e); }
        return null;
    }

    internal static SubtitleMakePlan WithShown(SubtitleMakePlan plan, SubtitleFile? file, SubtitleLedger ledger, double? seconds) {
        if (file is not { Dirty: false, Extracted: false, Cues.Count: > 0 } || plan.Translate == null || plan.Ai is not { IsReady: true }) return plan;
        string target = plan.Translate == SubtitleAiMode.ToEnglish ? "en" : "ko";
        if (SubtitleResume.Supplied(ledger, plan.VideoPath, target, file.Path) is { } supplied)
            return plan with { FromOriginal = supplied, ExpectedSubtitleHash = SubtitleLedger.HashOfFile(supplied) };
        if (!file.Cues.Any(c => SpokenLanguage.ByLetters([c.Text]) is { Length: > 0 } code && code != target)) return plan;
        if (file.StampTime != 0) {
            try {
                var info = new FileInfo(file.Path);
                if (!info.Exists || info.Length != file.StampLength || info.LastWriteTimeUtc.Ticks != file.StampTime) return plan;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return plan; }
        }
        string hash = SubtitleLedger.HashOfFile(file.Path);
        if (hash.Length == 0 || ledger.OfHash(hash) is { } mark && (!mark.Whole || !mark.Matches(SubtitleMark.Key(plan.VideoPath), seconds))) return plan;
        return plan with { FromOriginal = file.Path, ExpectedSubtitleHash = hash };
    }

    public async Task<SubtitleMakeOutcome> RunAsync(CancellationToken stop) {
        try { return await MakeAsync(stop).ConfigureAwait(false); }
        finally { await DiscardAsync().ConfigureAwait(false); }
    }

    async Task<SubtitleMakeOutcome> MakeAsync(CancellationToken stop) {
        if (plan.ExpectedInput is { } source && (!PathText.Same(video, source.Path) || !source.Current()) ||
            plan.ExpectedSubtitleHash is { } hash && (plan.FromOriginal == null || SubtitleLedger.HashOfFile(plan.FromOriginal) != hash))
            return new(false, null, null, Windows.AiWorkWindow.Changed);
        if (plan.ExpectedBatch is { } expected && AiBatch.Scan([video], false, false, ledger, stop, plan.ExpectedLanguage ?? Target).Videos.SingleOrDefault() != expected)
            return new(false, null, null, Windows.AiWorkWindow.Changed);
        if (plan.FromOriginal is { } given) {
            TakeGiven(given);
            if (pieces.Count == 0) return new(false, null, null, AiConnectTexts.SttEmptyResult.Now);
        } else {
            duration = plan.DurationSeconds is > 0 ? plan.DurationSeconds : ReadSeconds(ffprobe, video, stop);
            if (!Dragging && plan.DurationSeconds != null && plan.Adaptive && mode != null && stt.IsReady &&
                NextGap([], plan.StartAtCurrent ? Where() : 0, duration, true) is { } opening)
                Prepare(opening.From, Math.Min(opening.To, opening.From + nextSec), true, stop);
            if (plan.DurationSeconds != null && Finished(plan, ledger, ffprobe, stop) is { } done) {
                log?.SetOutputPath(done.Path);
                if (!stop.IsCancellationRequested) plan.OnShow?.Invoke(done.Path!);
                return done;
            }
            if (plan.Reuse) TakeOver();
        }
        if (pieces.Any(p => p.Lines.Count > 0)) timing.Mark(ref timing.Source);
        if (mode != null && plan.Reuse && !OnlyTarget()) RestoreTranslations();
        if (plan.PreviewSpeech is { } allowed && plan.FromOriginal == null && duration is { } seconds &&
            Remaining(seconds, Covered()) > allowed + 0.001)
            return new(false, null, null, Windows.AiWorkWindow.Changed);
        if ((plan.PreviewSeconds ?? duration) is { } length) plan.OnDuration?.Invoke(length, Remaining(length, Covered()),
            plan.FromOriginal != null || Whole(Covered()) ? pieces.Sum(p => p.Lines.Where((_, i) => !p.Done[i]).Sum(l => l.Text.Length)) : null,
            plan.FromOriginal != null || Whole(Covered()) ? pieces.Sum(p => p.Lines.Sum(l => l.Text.Length)) : null);
        Progress();
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
        previewStop = both.Token;
        workers = both;
        if (!stop.IsCancellationRequested && mode != null && pieces.Any(p => p.Done.Contains(true))) {
            Preview();
            if (OnlyTarget() && original.Path != null) plan.OnShow?.Invoke(original.Path);
        }
        Exception? problem = null;
        // (One that breaks stops the other; what was made stays.)
        async Task Guarded(Func<CancellationToken, Task> work) {
            try { await work(both.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (both.IsCancellationRequested) { }
            catch (Exception ex) {
                lock (gate) problem ??= ex;
                both.Cancel();
            }
        }
        await Task.WhenAll(Task.Run(() => Guarded(RecogniseAsync), CancellationToken.None), Task.Run(() => Guarded(TranslateAsync), CancellationToken.None)).ConfigureAwait(false);
        lock (previewGate) { previewClosed = true; previewTimer?.Dispose(); }
        if (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Note("STT save", problem.Message);
            return new(false, translated.Path ?? original.Path, original.Path, AiConnectTexts.SttSaveFailed.Format(stem + ".srt", FriendlyError.Explain(problem)));
        }
        if (problem != null) {
            ErrorLog.Note("STT", $"{problem.GetType().Name}: {problem.Message}");
            ErrorLog.Quiet(problem);
            stopped = FriendlyError.Explain(problem);
        }
        var outcome = await EndAsync(stop).ConfigureAwait(false);
        return outcome with {
            Review = review,
            Issue = !allHeard && !aiStopped ? speechIssue : outcome.Ok && review != ReviewResult.Failed ? AiServiceIssue.None : translationIssue
        };
    }

    // ----- what is there already -----

    internal static double? ReadSeconds(string ffprobe, string video, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, "-v error -show_entries format=duration -of default=nw=1:nk=1 " + Ffmpeg.Quote(video), 30000, stop, quiet: true);
            if (exit == 0 && double.TryParse(System.Text.Encoding.UTF8.GetString(output).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sec)
                && double.IsFinite(sec) && sec > 0) return sec;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { ErrorLog.Quiet(problem); }
        return null;
    }

    static List<SrtEntry> Entries(string path) =>
        SubtitleFile.Parse(path, File.ReadAllBytes(path), 0)?.Cues.OrderBy(c => c.StartMs)
            .Where(c => !string.IsNullOrWhiteSpace(c.Text)).Select(c => new SrtEntry(c.StartMs, c.EndMs, c.Text)).ToList() ?? [];

    // The person's own file (or one named by the caller): all of it is there.
    void TakeGiven(string path) {
        var lines = Entries(path);
        if (lines.Count == 0) return;
        duration = lines[^1].EndMs / 1000.0;
        var mark = ledger.Of(path);
        language = mark is { Language.Length: > 0 } ? mark.Language : SpokenLanguage.ByLetters(lines.Take(400).Select(l => l.Text));
        AddTaken(lines, [(0, duration.Value + 1)], mark);
        decided = true;
        original.Adopt(path);
        allHeard = true;
    }

    void RestoreTranslations() {
        var resume = SubtitleResume.Read(ledger, video, Target, Directory.EnumerateFiles(folder, "*.srt")
            .Where(p => NamedLikeOurs(Path.GetFileNameWithoutExtension(p), stem)));
        if (resume.Output == null || ledger.Of(resume.Output) is { } saved && !saved.Matches(videoKey, duration)) return;
        foreach (var piece in pieces) {
            for (int i = 0; i < piece.Lines.Count; i++) {
                var line = piece.Lines[i];
                if (piece.Copied[i]) continue;
                if (resume.Text(line) is not { } text) continue;
                restored++;
                piece.Done[i] = true;
                piece.Manual[i] = resume.Manual(line);
                piece.Texts[i] = text;
                log?.AddOrUpdateLine(piece.Number * 100000 + i, AiAssistant.FormatShortStamp(line.StartMs), line.Text, text);
            }
        }
        if (restored > 0 && !resume.Modified && ledger.Of(resume.Output) is { Original: false, Whole: false })
            translated.Adopt(resume.Output);
    }

    // What an earlier run heard of this video, as long as nobody changed it.
    internal static (string Path, SubtitleMark Mark)? Reusable(string video, double? duration, SubtitleLedger ledger) {
        string folder = System.IO.Path.GetDirectoryName(video) ?? "", stem = System.IO.Path.GetFileNameWithoutExtension(video);
        string key = SubtitleMark.Key(video);
        (string Path, SubtitleMark Mark)? best = null;
        try {
            foreach (string one in Directory.EnumerateFiles(folder, "*.srt")) {
                if (!NamedLikeOurs(System.IO.Path.GetFileNameWithoutExtension(one), stem) || ledger.Of(one) is not { Original: true } mark || mark.Covered.Count == 0) continue;
                if (!mark.Matches(key, duration)) continue;
                if (best is not { } b || b.Mark.Whole && !mark.Whole || b.Mark.Whole == mark.Whole && Length(mark.Covered) > Length(b.Mark.Covered)) best = (one, mark);
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return best;
    }

    internal static double Remaining(double length, IEnumerable<(double From, double To)> spans) {
        double missing = 0, end = 0;
        foreach (var (from, to) in spans.OrderBy(s => s.From)) {
            if (!double.IsFinite(from) || !double.IsFinite(to) || to <= from || from > length) continue;
            missing += Math.Max(0, from - end);
            end = Math.Max(end, to);
        }
        return missing + Math.Max(0, length - end);
    }

    bool originalWasWhole;
    void TakeOver() {
        if (Reusable(video, duration, ledger) is not { } found) return;
        var lines = Entries(found.Path);
        language = found.Mark.Language;
        string path = found.Path;
        original = OriginalOut();
        if (!plan.PreserveExisting || found.Mark.Whole) original.Adopt(path);
        originalWasWhole = allHeard = found.Mark.Whole;
        decided = true;
        duration ??= found.Mark.Duration > 0 ? found.Mark.Duration : null;
        AddTaken(lines, found.Mark.Covered, found.Mark);
        log?.SetOutputPath(path);
    }

    static bool NamedLikeOurs(string name, string stem) {
        if (name.Equals(stem, StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase)) return false;
        return Regex.IsMatch(name[stem.Length..], @"^ \([a-z]{2,4}( \d+)?\)$", RegexOptions.IgnoreCase);
    }

    void AddTaken(List<SrtEntry> lines, IReadOnlyList<(double From, double To)> covered, SubtitleMark? mark) {
        var changes = mark?.Languages ?? [];
        int at = 0;
        foreach (var (start, end) in covered)
            for (double from = start; from < end - 0.01;) {
                double to = end - from < nextSec + CrumbSec ? end : from + nextSec;
                while (at < changes.Count && changes[at].From <= from + .001) at++;
                if (at < changes.Count) to = Math.Min(to, changes[at].From);
                var part = lines.Where(l => l.StartMs >= Math.Round(from * 1000) && l.StartMs < Math.Round(to * 1000)).ToList();
                string code = at > 0 ? changes[at - 1].Code : SpokenLanguage.ByLetters(part.Select(l => l.Text));
                Add(from, to, part, at > 0 || code.Length > 0 ? code : mark?.Language ?? "");
                from = to;
            }
    }

    static double Length(IEnumerable<(double From, double To)> spans) => spans.Sum(s => s.To - s.From);

    internal static bool InTarget(string text, string language, string target) {
        string letters = SpokenLanguage.ByLetters([text]);
        return (letters.Length > 0 ? letters : SpokenLanguage.Code(language)) == target;
    }

    bool OnlyTarget() {
        lock (gate) return pieces.All(p => p.Copied.All(c => c));
    }

    internal static SrtEntry? JoinAtCut(SrtEntry left, SrtEntry right, double cut, SttSplitOptions options) {
        // The same spoken phrase may be reported by both requests when the cut falls within it.
        // Retain distinct short replies and any repetitions separated by silence.
        if (left.EndMs == Math.Round(cut * 1000) && right.StartMs == left.EndMs &&
            left.Text == right.Text && left.Text.Count(char.IsLetterOrDigit) > 1)
            return left with { EndMs = right.EndMs };
        return SubtitleSplitter.JoinEnding(left, right, options);
    }

    void Add(double from, double to, List<SrtEntry> lines, string code) {
        lock (gate) {
            int at = pieces.FindIndex(p => p.From > from);
            if (at < 0) at = pieces.Count;
            // Either side can have arrived first, including a piece restored from the ledger.
            // Keep the existing row's identity for the live view. Pick waits for an open word boundary.
            if (plan.FromOriginal == null && lines.Count > 0 && at > 0 && pieces[at - 1] is { Lines.Count: > 0 } earlier &&
                Math.Abs(earlier.To - from) < 0.01 &&
                JoinAtCut(earlier.Lines[^1], lines[0], from, split) is { } tail) {
                ReplaceEdge(earlier, earlier.Lines.Count - 1, tail);
                lines.RemoveAt(0);
            }
            if (plan.FromOriginal == null && lines.Count > 0 && at < pieces.Count && pieces[at] is { Lines.Count: > 0 } later &&
                Math.Abs(to - later.From) < 0.01 &&
                JoinAtCut(lines[^1], later.Lines[0], to, split) is { } head) {
                ReplaceEdge(later, 0, head);
                lines.RemoveAt(lines.Count - 1);
            }
            var piece = new Piece(from, to, lines, code);
            if (mode != null)
                for (int i = 0; i < lines.Count; i++)
                    piece.Done[i] = piece.Copied[i] = InTarget(lines[i].Text, code, Target);
            piece.Number = pieces.Count;
            pieces.Insert(at, piece);
            if (log != null)
                for (int i = 0; i < piece.Lines.Count; i++)
                    log.AddOrUpdateLine(piece.Number * 100000 + i, AiAssistant.FormatShortStamp(piece.Lines[i].StartMs), "", piece.Lines[i].Text);
        }
        news.Release();
    }

    void ReplaceEdge(Piece piece, int index, SrtEntry joined) {
        if (piece.Lines[index].Text != joined.Text) {
            piece.Tried[index] = false;
            piece.Done[index] = piece.Copied[index] = mode != null && InTarget(joined.Text, piece.Language, Target);
            piece.Texts[index] = joined.Text;
        }
        piece.Lines[index] = joined;
        log?.AddOrUpdateLine(piece.Number * 100000 + index, AiAssistant.FormatShortStamp(joined.StartMs),
            piece.Done[index] ? joined.Text : "", piece.Texts[index]);
    }

    // ----- hearing -----

    List<(double From, double To)> Covered() {
        lock (gate) {
            var all = new List<(double From, double To)>();
            foreach (var p in pieces) {
                if (all.Count > 0 && p.From <= all[^1].To + 0.01) all[^1] = (all[^1].From, Math.Max(all[^1].To, p.To));
                else all.Add((p.From, p.To));
            }
            return all;
        }
    }

    bool Dragging => turn.Playback?.Dragging() == true || plan.Dragging?.Invoke() == true;

    async Task Ready(CancellationToken stop) {
        do {
            await turn.WaitWhilePausedAsync(stop).ConfigureAwait(false);
            if (!Dragging) return;
            await Task.Delay(40, stop).ConfigureAwait(false);
        } while (true);
    }

    // Where translation looks first: the viewing position, or always the start when making in time order from the beginning.
    double Focus() => plan.StartAtCurrent ? Where() : 0;

    double Where() {
        double at = 0;
        try { at = turn.Playback?.Position() ?? plan.Position?.Invoke() ?? 0; } catch (Exception problem) { ErrorLog.Quiet(problem); }
        if (!double.IsFinite(at) || at < 0) return 0;
        return duration is { } d && at > d ? 0 : at;
    }

    /// <summary>The next stretch to hear: from where the person is, on to the end, then what is before. Null when all of it is there.</summary>
    internal static (double From, double To)? Next(IReadOnlyList<(double From, double To)> covered, double at, double? duration, double length, bool adaptive = false) =>
        NextGap(covered, at, duration, adaptive) is { } gap ? Take(gap, length, adaptive) : null;

    static (double From, double To)? NextGap(IReadOnlyList<(double From, double To)> covered, double at, double? duration, bool adaptive) {
        double end = duration ?? double.PositiveInfinity;
        double Open(double from) {
            foreach (var (a, b) in covered.OrderBy(c => c.From)) if (from >= a - 0.01 && from < b - 0.01) from = b;
            return from;
        }
        double start = Math.Max(0, at - LeadSec);
        double crumb = adaptive ? 0.5 : CrumbSec;
        if (start < crumb) start = 0;
        double next = Open(start);
        if (next >= end - 0.5) next = Open(0);
        if (next >= end - 0.5) return null;
        // (A small open stretch before it is taken along.)
        double before = 0;
        foreach (var (_, b) in covered) if (b <= next + 0.01) before = Math.Max(before, b);
        if (next - before < crumb) next = before;
        double limit = end;
        foreach (var (a, _) in covered) if (a > next + 0.01) limit = Math.Min(limit, a);
        return (next, limit);
    }

    static (double From, double To) Take((double From, double To) gap, double length, bool adaptive) {
        double to = gap.From + length;
        if (gap.To - to < (adaptive ? 0.5 : CrumbSec)) to = gap.To;
        return (gap.From, to);
    }

    // An encoder may pad a cut with sound after its end. Only the following piece owns those timestamps.
    internal static List<SrtEntry> HeardIn(SttChunkResult result, double from, double to, SttSplitOptions options) {
        int limit = (int)Math.Round(to * 1000);
        bool Inside(double start) => Math.Round((from + start) * 1000) < limit;
        // Discard padding before joining syllables: a suffix at the exact cut must not appear twice.
        if (result.Words.Any(w => !Inside(w.StartSec)) || result.Segments.Any(s => !Inside(s.StartSec))) {
            result = result with {
                Words = result.Words.Where(w => Inside(w.StartSec)).ToList(),
                Segments = result.Segments.Where(s => Inside(s.StartSec)).ToList(),
                FullText = ""
            };
        }
        return SubtitleSplitter.SplitChunk(result, from, options).Where(l => l.StartMs < limit)
            .Select(l => l.EndMs > limit ? l with { EndMs = limit } : l).OrderBy(l => l.StartMs).ToList();
    }

    double heardCost, translationCost;

    const double MinimumNextSeconds = 10;
    (double Ahead, double Pending) Buffer(double at) {
        lock (gate) {
            double end = at, ready = at, pending = 0;
            bool blocked = false;
            foreach (var p in pieces) {
                if (p.To <= end) continue;
                if (p.From > end + .01) break;
                double cursor = Math.Max(at, p.From);
                for (int i = 0; i < p.Lines.Count; i++) {
                    var line = p.Lines[i];
                    if (line.EndMs <= at * 1000) continue;
                    double until = i + 1 < p.Lines.Count ? p.Lines[i + 1].StartMs / 1000.0 : p.To;
                    if (!p.Done[i]) {
                        if (!blocked) ready = Math.Max(at, line.StartMs / 1000.0);
                        blocked = true;
                        pending += Math.Max(0, until - Math.Max(cursor, line.StartMs / 1000.0));
                    }
                    cursor = until;
                }
                end = p.To;
                if (!blocked) ready = end;
            }
            return (ready - at, pending);
        }
    }

    internal static double AdaptiveLength(double previous, double ahead, double speed, double hearing, double translating,
        double maximum, bool seekingSpeech, double opening, double behind = 0, double pending = 0, bool shown = false) {
        if (previous <= 0) return opening;
        // A request takes about as long for a few seconds of sound as for ten, so a short first phrase does not keep the next ones short.
        double cap = Math.Min(maximum, Math.Max(MinimumNextSeconds, previous * 2));
        if (seekingSpeech) return Math.Min(cap, opening * 4);
        if (behind > opening) return Math.Min(Math.Floor(behind), cap);
        if (speed == 0 && shown) return cap;
        if (!double.IsFinite(speed) || speed <= 0) speed = 1;
        double cost = hearing + translating;
        double affordable = cost > 0 ? ahead / speed / cost : cap;
        double backlog = hearing > 0 ? pending * translating / hearing : 0;
        return Math.Min(cap, Math.Max(MinimumNextSeconds, Math.Floor(Math.Max(affordable, backlog))));
    }

    // A speculative cut is local only. Recheck the gap and the requested length before uploading.
    (double From, double To, bool Edge) prepared;
    CancellationTokenSource? preparing;
    Task<(string? File, double To, string Error)>? cut;
    bool warmed;
    void Warm(CancellationToken stop) {
        if (warmed || plan.Transcribe != SttClient.TranscribeAsync || stt.Provider == AppSettings.SttCustom ||
            plan.Ai?.Provider == AppSettings.AiCustom) return;
        warmed = true;
        SttClient.Warm(stt, stop);
        if (mode != null) AiClient.Warm(plan.Ai!, stop);
    }

    void Prepare(double from, double to, bool edge, CancellationToken stop) {
        prepared = (from, to, edge);
        preparing = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = preparing.Token;
        double lead = edge && plan.StartAtCurrent ? Math.Clamp(Where() - from, 0, LeadSec) : 0;
        bool foreground = edge || timing.Request < 0;
        cut = Task.Run(() => CutAsync(from, to, edge, lead, foreground, token), token);
        if (edge) Warm(stop);
    }

    async Task DiscardAsync() {
        if (cut == null) return;
        preparing!.Cancel();
        try { await cut.ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { ErrorLog.Quiet(e); }
        catch (OperationCanceledException) { }
        preparing.Dispose();
        cut = null;
    }

    readonly List<(double From, double To)> failed = [];
    readonly List<(double From, double To)> missed = [];
    bool retrying;
    List<(double From, double To)> Scheduled() => [.. Covered(), .. failed, .. missed];

    async Task RecogniseAsync(CancellationToken stop) {
        try {
            bool first = true;
            double previous = 0, lastEnd = -1;
            while (!allHeard) {
                await Ready(stop).ConfigureAwait(false);
                double at = Where();
                bool adaptive = plan.Adaptive && mode != null;
                var open = NextGap(Scheduled(), plan.StartAtCurrent ? at : 0, duration, adaptive);
                if (open == null && failed.Count == 0) break;
                retrying = open == null;
                var gap = open ?? failed[0];
                bool edge = !retrying && adaptive && (first || plan.StartAtCurrent && Math.Abs(lastEnd - gap.From) > .01 && gap.From <= at && at < gap.To);
                var buffer = Buffer(at);
                double length = adaptive
                    ? AdaptiveLength(previous, buffer.Ahead, plan.Speed?.Invoke() ?? 1, heardCost, Volatile.Read(ref translationCost), nextSec,
                        !decided || aiStopped, plan.OpeningSeconds, at - gap.From, buffer.Pending, timing.Line >= 0)
                    : first ? firstSec : nextSec;
                var span = retrying ? gap : edge ? (From: gap.From, To: Math.Min(gap.To, gap.From + nextSec)) : Take(gap, length, adaptive);
                if (!stt.IsReady) { stopped = AiConnectTexts.SttNeedKey.Now; return; }
                SayHearing(AiConnectTexts.MakeHearing.Format(AiAssistant.FormatShortStamp((int)(span.From * 1000)), Percent()));
                long began = Stopwatch.GetTimestamp();
                if (first) Warm(stop);
                if (cut != null && edge && prepared.Edge && prepared.To == span.To && prepared.From <= span.From &&
                    span.From - prepared.From < LeadSec &&
                    !Covered().Any(c => c.To > prepared.From && c.From < span.From))
                    span = (prepared.From, prepared.To);
                if (cut != null && prepared != (span.From, span.To, edge)) await DiscardAsync().ConfigureAwait(false);
                if (cut == null) Prepare(span.From, span.To, edge, stop);
                var (file, to, error) = await cut!.ConfigureAwait(false);
                preparing!.Dispose();
                cut = null;
                if (error.Length > 0) { stopped = error; return; }
                if (duration == null && to < span.To - .001 && (!edge || to == span.From)) duration = to;
                await Ready(stop).ConfigureAwait(false);
                if (!retrying && plan.StartAtCurrent && Math.Abs(Where() - at) > LeadSec &&
                    NextGap(Scheduled(), Where(), duration, adaptive)?.From != span.From) { first = true; continue; }
                var lines = new List<SrtEntry>();
                string code = SpokenLanguage.Code(stt.Language);
                if (file != null) {
                    if (timing.Audio < 0) { timing.Seconds = to - span.From; timing.Mark(ref timing.Audio); }
                    // After a short opening the next length is known. Other adaptive cuts need the new rates.
                    if (!retrying && duration != null && to < gap.To - .5 && (!adaptive || (to - span.From) * 2 <= MinimumNextSeconds)) {
                        var next = Take((to, gap.To), adaptive ? MinimumNextSeconds : nextSec, adaptive);
                        Prepare(next.From, next.To, false, stop);
                    }
                    var (result, why) = await HearAsync(file, span.From, at, adaptive, stop).ConfigureAwait(false);
                    try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                    if (result == null && why.Length == 0) { first = true; continue; }
                    if (result == null) {
                        stopped = why;
                        if (speechIssue is AiServiceIssue.Access or AiServiceIssue.Credit or AiServiceIssue.Model or AiServiceIssue.Limit ||
                            why == Windows.AiWorkWindow.Changed || SubtitleAiSwitch.LooksLikeKeyOrBalance(why)) {
                            workers!.Cancel();
                            return;
                        }
                        if (retrying) {
                            failed.RemoveAt(0);
                            missed.Add(gap);
                        } else failed.Add((span.From, to));
                        first = false;
                        continue;
                    }
                    lines = HeardIn(result, span.From, to, split);
                    if (lines.Count > 0) timing.Mark(ref timing.Source);
                    if (result.Language.Length > 0) code = SpokenLanguage.Code(result.Language);
                    if (heard.Length == 0 && lines.Count > 0) heard = code;
                }
                if (retrying) failed.RemoveAt(0);
                if (to > span.From) {
                    previous = to - span.From;
                    lastEnd = to;
                    heardCost = Stopwatch.GetElapsedTime(began).TotalSeconds / (to - span.From);
                    Add(span.From, to, lines, code);
                    if (mode != null && lines.Any(l => InTarget(l.Text, code, Target))) Preview();
                }
                first = false;
                Decide();
                await SaveOriginalAsync().ConfigureAwait(false);
                ReportShare();
            }
            allHeard = missed.Count == 0;
        } finally {
            SayHearing("");
            Decide();
            await SaveOriginalAsync().ConfigureAwait(false);
            heardOut = true;
            news.Release();
        }
    }

    // The piece's sound as a small file. No file: nothing is to be heard there.
    async Task<(string? File, double To, string Error)> CutAsync(double from, double to, bool edge, double lead, bool foreground, CancellationToken stop) {
        using (await cutting.Enter(turn, stop).ConfigureAwait(false)) {
            Directory.CreateDirectory(tempDir);
            string file = System.IO.Path.Combine(tempDir, "part_" + Guid.NewGuid().ToString("N") + ".mp3");
            string Sec(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            double length = double.IsFinite(to) ? to - from : nextSec;
            // Short pieces that follow also end at a quiet moment, so that fewer words are split between two requests.
            bool trim = !retrying && !edge && plan.Adaptive && mode != null && length < 30 && duration is { } whole && to < whole - 0.5;
            if (edge || trim) {
                string wav = Path.ChangeExtension(file, ".wav");
                try {
                    var audio = trim ? SpeechEdge.Cut(ffmpeg, video, wav, from, length, double.PositiveInfinity, length - SpeechEdge.LookBackSeconds, ExtractTimeoutMs, stop)
                        : SpeechEdge.Cut(ffmpeg, video, wav, from, length, plan.OpeningSeconds, lead, ExtractTimeoutMs, stop);
                    if (audio.Ended && duration == null) duration = from + audio.Seconds;
                    length = audio.Seconds;
                    // If the audio track ends before the video, the rest of this gap has no samples.
                    if (!audio.Ended || duration == from + length) to = from + length;
                    if (audio.Silent) return (null, to, "");
                    if (length < 30) return (wav, to, "");
                } catch (InvalidDataException) { return (null, to, AiConnectTexts.SttNoAudio.Now); }
            }
            // Only the first sound track, one channel, small. Asked for from its place in the video, with silence where the sound has gaps, so
            // that a time in the piece is that time in the video.
            string args = $"-v error -nostdin -y -ss {Sec(from)} -t {Sec(length)} -i {Ffmpeg.Quote(video)} -map 0:a:0 -vn -sn -dn -af aresample=async=1:first_pts=0 -ac 1 -ar 16000 -c:a libmp3lame -b:a 64k {Ffmpeg.Quote(file)}";
            var (exit, _, errors) = Ffmpeg.Run(ffmpeg, args, ExtractTimeoutMs, stop, quiet: !foreground);
            stop.ThrowIfCancellationRequested();
            long size = File.Exists(file) ? new FileInfo(file).Length : 0;
            if (exit != 0) {
                string why = errors.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (why.Length > 0) ErrorLog.Note("STT audio extract", why);
                // (Past the end of a video whose length is not known: that was all.)
                if (duration == null && from > 0) { duration = from; return (null, from, ""); }
                string shortly = why.Length > 160 ? why[..160] + "…" : why;
                return (null, to, AiConnectTexts.SttNoAudio.Now + (shortly.Length > 0 ? $" ({shortly})" : ""));
            }
            double sound = size * 8 / 64000.0;
            if (duration == null && !edge) {
                // The length is not known: it ends where a piece comes out short.
                to = from + (sound < length - 5 ? sound : length);
            }
            return sound < 0.3 ? (null, to, "") : (file, to, "");
        }
    }

    async Task<(SttChunkResult? Result, string Why)> HearAsync(string file, double from, double position, bool adaptive, CancellationToken stop) {
        var line = stt.Provider is AppSettings.SttGroq or AppSettings.SttCustom
            ? oneByOne.GetOrAdd(stt.Provider, _ => new Slots(() => 1)) : speech;
        string at = AiAssistant.FormatShortStamp((int)(from * 1000));
        int refused = 0;
        bool again = false;
        while (true) {
            await Ready(stop).ConfigureAwait(false);
            SttResult res;
            using (await line.Enter(turn, stop).ConfigureAwait(false)) {
                SayHearing(AiConnectTexts.MakeHearing.Format(at, Percent()));
                if ((plan.ExpectedInput ?? plan.StartedWith) is { } expected && !expected.Current()) return (null, Windows.AiWorkWindow.Changed);
                // Playback may have jumped while another recording held the service slot.
                if (Dragging || turn.Held || !retrying && plan.StartAtCurrent && Math.Abs(Where() - position) > LeadSec &&
                    NextGap(Scheduled(), Where(), duration, adaptive)?.From != from) return (null, "");
                stop.ThrowIfCancellationRequested();
                Interlocked.Increment(ref speechRequests);
                Progress();
                timing.Mark(ref timing.Request);
                stop.ThrowIfCancellationRequested();
                try { res = await plan.Transcribe(stt, file, stop).ConfigureAwait(false); }
                catch (Exception e) when (!stop.IsCancellationRequested && e is IOException or System.Net.Http.HttpRequestException or TimeoutException or OperationCanceledException) {
                    res = SttResult.Fail(FriendlyError.Explain(e));
                }
            }
            if (res is { Ok: true, Chunk: { } chunk }) return (chunk, "");
            if (res.RateLimited && RateLimits.WaitBefore(res.RetryAfterSec, ++refused) is { } wait) {
                await AiAssistant.WaitOutAsync(wait, ServiceName(stt.Provider), SayHearing, stop).ConfigureAwait(false);
                continue;
            }
            // A short hiccup is tried again at once, so that the scene being watched does not wait for the rest of the video.
            if (res.Passing && !retrying && !again) {
                again = true;
                await Task.Delay(TimeSpan.FromSeconds(RateLimits.Scale), stop).ConfigureAwait(false);
                continue;
            }
            speechIssue = res.Issue;
            return (null, res.Error.Length == 0 ? AiConnectTexts.SttEmptyResult.Now : res.Error);
        }
    }

    internal static string ServiceName(string provider) => provider switch {
        AppSettings.SttDeepgram => AiConnectTexts.SttProviderShortDeepgram.Now,
        AppSettings.SttGroq => AiConnectTexts.SttProviderShortGroq.Now,
        AppSettings.SttOpenAi => AiConnectTexts.SttProviderShortOpenAi.Now,
        _ => AiConnectTexts.MakeOwnServer.Now,
    };

    // Which language it is, once enough was heard; then it is clear what the files are called and whether there is anything to translate.
    void Decide() {
        if (decided) return;
        List<SrtEntry> lines;
        lock (gate) lines = pieces.SelectMany(p => p.Lines).ToList();
        if (lines.Count == 0) return;
        string letters = SpokenLanguage.ByLetters(lines.Take(400).Select(l => l.Text));
        string told = SpokenLanguage.Code(stt.Language);
        language = told.Length > 0 ? told : heard.Length > 0 ? heard : letters;
        original = OriginalOut();
        decided = true;
        news.Release();
    }

    bool plainOriginal;
    SubtitleOut OriginalOut() => new(ledger, n => Named(n, SpokenLanguage.Tag(language), plainFirst: mode == null || plainOriginal), plan.PreserveExisting);

    async Task SaveOriginalAsync() {
        if (!decided || plan.FromOriginal != null || original.Adopted && (plan.PreserveExisting || originalWasWhole)) return;
        List<SrtEntry> lines;
        lock (gate) lines = pieces.SelectMany(p => p.Lines).ToList();
        if (lines.Count == 0) return;
        var covered = Covered();
        var changes = new List<(double From, string Code)>();
        foreach (var piece in pieces)
            if (changes.Count == 0 || changes[^1].Code != piece.Language) changes.Add((piece.From, piece.Language));
        await original.SaveAsync(SubtitleSplitter.BuildSrt(lines, preserveTimes: true), new SubtitleMark(true, allHeard || Whole(covered), language, duration ?? 0, covered, videoKey) {
            Languages = changes
        }).ConfigureAwait(false);
        if (mode != null && (!OnlyTarget() || plan.Preview != null)) return;
        log?.SetOutputPath(original.Path);
        if (!previewStop.IsCancellationRequested) plan.OnShow?.Invoke(original.Path!);
    }

    bool Whole(IReadOnlyList<(double From, double To)> covered) => duration is { } d && covered.Count == 1 && covered[0].From < 0.01 && covered[0].To >= d - .01;

    int Percent() => duration is > 0 and var d ? (int)Math.Clamp(Math.Round(Length(Covered()) * 100 / d), 0, 100) : 0;

    // ----- translating -----

    async Task TranslateAsync(CancellationToken stop) {
        var ai = plan.Ai is { } selected ? selected with { ForSubtitles = true } : null;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        if (ai != null) tried.Add(ai.Provider);
        if (mode == null) return;
        var active = new List<Task>();
        async Task Send((Piece Item, int Start, int End) range, bool extra) {
            try { await TranslateAsync(range.Item, range.Start, range.End, ai!, stop, extra).ConfigureAwait(false); }
            finally { news.Release(); }
        }
        double last = Focus();
        bool jump = false;
        try {
            while (!aiStopped) {
                await Ready(stop).ConfigureAwait(false);
                foreach (var task in active.Where(t => t.IsCompleted).ToArray()) {
                    active.Remove(task);
                    await task.ConfigureAwait(false);
                }
                double at = Focus();
                if (Math.Abs(at - last) > LeadSec) jump = true;
                last = at;
                bool extra = active.Count > 0;
                bool waitingForScene = jump && plan.StartAtCurrent && !heardOut && plan.FromOriginal == null &&
                    !Covered().Any(span => span.From <= at && at < span.To);
                bool styleReady = !plan.PreScan || plan.FromOriginal == null || memo != null || restored > 0;
                if (decided && !waitingForScene && (!extra || jump && active.Count == 1 && styleReady) &&
                    Pick(at, extra) is { } range) {
                    jump = false;
                    active.Add(Send(range, extra));
                    continue;
                }
                if (active.Count == 0) {
                    if (heardOut) {
                        if (!decided || Pick(at, false) is not { } final) break;
                        active.Add(Send(final, false));
                    } else if (waitingForScene) await news.WaitAsync(50, stop).ConfigureAwait(false);
                    else await news.WaitAsync(stop).ConfigureAwait(false);
                } else {
                    await news.WaitAsync(50, stop).ConfigureAwait(false);
                }
            }
        } finally { await Task.WhenAll(active).ConfigureAwait(false); }
        stop.ThrowIfCancellationRequested();
        if (!plan.SwitchAi) return;
        while (translationIssue != AiServiceIssue.Model && LinesLeft() > 0 && !SubtitleAiSwitch.LooksLikeKeyOrBalance(aiError) && SubtitleAiSwitch.Next(ai!.Paths, tried) is { } next) {
            SayTranslating(AiConnectTexts.MakeSwitchAi.Format(AiClient.ProviderShortName(ai.Provider), AiClient.ProviderShortName(next.Provider)));
            ErrorLog.Note("STT translate", $"switch {ai.Provider} -> {next.Provider}");
            ai = next with { ForSubtitles = true };
            tried.Add(next.Provider);
            aiStopped = false;
            foreach (var p in pieces) Array.Clear(p.Tried);
            while (!aiStopped && Pick(Focus(), false) is { } range)
                await TranslateAsync(range.Item, range.Start, range.End, ai, stop).ConfigureAwait(false);
        }
    }

    int LinesLeft() { lock (gate) return pieces.Sum(p => p.Left); }

    // The piece the person is in or comes to next, then the ones before.
    (Piece Item, int Start, int End)? Pick(double at, bool urgentOnly) {
        lock (gate) {
            (Piece Item, int Start, int End)? first = null;
            static (Piece Item, int Start, int End) Reserve((Piece Item, int Start, int End) range) {
                Array.Fill(range.Item.Tried, true, range.Start, range.End - range.Start);
                return range;
            }
            for (int i = 0; i < pieces.Count; i++) {
                var p = pieces[i];
                int start = 0, end = p.Lines.Count;
                if (end == 0 || urgentOnly && (at < p.From || at >= p.To)) continue;
                if (!heardOut && plan.FromOriginal == null) {
                    // Do not send either half of a possible word to the translator in isolation.
                    if (p.From > 0 && (i == 0 || pieces[i - 1].To < p.From - 0.01) &&
                        p.Lines[0].StartMs - Math.Round(p.From * 1000) < split.JoinGapSeconds * 1000 &&
                        SubtitleSplitter.MayBeEnding(p.Lines[0].Text)) start++;
                    if ((i + 1 == pieces.Count || pieces[i + 1].From > p.To + 0.01) &&
                        Math.Round(p.To * 1000) - p.Lines[^1].EndMs < split.JoinGapSeconds * 1000 &&
                        SubtitleSplitter.MayNeedEnding(p.Lines[^1].Text)) end--;
                }
                while (start < end && (p.Done[start] || p.Tried[start])) start++;
                if (start >= end) continue;
                (Piece, int, int) Range(int index) {
                    int until = index + 1;
                    while (until < end && until - index < batch && !p.Done[until] && !p.Tried[until]) until++;
                    return (p, index, until);
                }
                first ??= Range(start);
                while (start < end && (p.Lines[start].EndMs <= at * 1000 || p.Done[start] || p.Tried[start])) start++;
                if (start < end) return Reserve(Range(start));
            }
            return !urgentOnly && first is { } fallback ? Reserve(fallback) : null;
        }
    }

    static SubtitleCue Cue(SrtEntry e) => new() { Start = new SubtitleSlot { Ms = e.StartMs }, End = new SubtitleSlot { Ms = e.EndMs }, Text = e.Text };

    async Task TranslateAsync(Piece piece, int from, int to, AiConfig ai, CancellationToken stop, bool extra = false) {
        long began = Stopwatch.GetTimestamp();
        // A resumed job already has translated dialogue for tone and names.
        if (memo == null && plan.PreScan && restored == 0 && piece.Lines.Count > 0 && plan.FromOriginal != null) {
            bool whole = plan.FromOriginal != null || Whole(Covered());
            List<SubtitleCue> scan;
            lock (gate) scan = pieces.SelectMany(p => p.Lines.Where((_, i) => !p.Done[i])).Select(Cue).ToList();
            using (await translating.Enter(turn, stop).ConfigureAwait(false)) {
                memo = await AiAssistant.MakeStyleMemoAsync(scan, mode!.Value, ai, SayTranslating, stop, whole, failure => {
                    translationIssue = failure.Issue;
                    aiError = failure.Error;
                    aiStopped = true;
                }).ConfigureAwait(false);
            }
            if (aiStopped) { workers!.Cancel(); return; }
            if (memo.Length > 0) log?.SetMemo(memo);
        }
        var before = new List<(SrtEntry Line, string Text)>();
        var following = new List<string>();
        List<SrtEntry> selected;
        lock (gate) {
            selected = piece.Lines.GetRange(from, to - from);
            int index = pieces.IndexOf(piece);
            int start = selected[0].StartMs, end = selected[^1].EndMs;
            for (int n = index; n >= 0 && before.Count < AiAssistant.SubtitleContextLines; n--) {
                var p = pieces[n];
                if (n < index && pieces[n + 1].From - p.To > .01) break;
                int i = (n == index ? from : p.Lines.Count) - 1;
                for (; i >= 0 && before.Count < AiAssistant.SubtitleContextLines; i--) {
                    if (!p.Done[i] || !AiAssistant.Adjacent(p.Lines[i].EndMs, start)) break;
                    before.Insert(0, (p.Lines[i], p.Texts[i]));
                    start = p.Lines[i].StartMs;
                }
                if (i >= 0) break;
            }
            for (int n = index; n < pieces.Count && following.Count < AiAssistant.SubtitleContextLines; n++) {
                var p = pieces[n];
                if (n > index && p.From - pieces[n - 1].To > .01) break;
                int i = n == index ? to : 0;
                for (; i < p.Lines.Count && following.Count < AiAssistant.SubtitleContextLines; i++) {
                    if (!AiAssistant.Adjacent(end, p.Lines[i].StartMs)) break;
                    following.Add(p.Lines[i].Text);
                    end = p.Lines[i].EndMs;
                }
                if (i < p.Lines.Count) break;
            }
        }
        int first = before.Count;
        async Task<IDisposable> Enter(CancellationToken token) {
            while (true) {
                await Ready(token).ConfigureAwait(false);
                var lease = await (extra ? urgent : translating).Enter(turn, token).ConfigureAwait(false);
                if (!Dragging) return lease;
                lease.Dispose();
            }
        }
        var work = new AiAssistant.SubtitlePiece {
            Cues = [.. before.Select(b => Cue(b.Line)), .. selected.Select(Cue)],
            First = first, Following = following.ToArray(),
            Enter = Enter,
            OnRequest = () => timing.Mark(ref timing.Translate),
            Results = [.. before.Select(b => b.Text), .. piece.Texts[from..to]],
            Done = [.. before.Select(_ => true), .. piece.Done[from..to]],
        };
        string stamp = AiAssistant.FormatShortStamp((int)(piece.From * 1000));
        var (error, fatal, issue) = await AiAssistant.TranslatePieceAsync(work, mode!.Value, ai, memo, batch,
            say => SayTranslating($"{stamp} · {say}"),
            (i, text) => {
                int own = i - first + from;
                if (stop.IsCancellationRequested || own < from || own >= to) return;
                lock (gate) {
                    if (piece.Lines[own].Text != selected[own - from].Text || piece.Done[own] && piece.Texts[own] == text) return;
                    timing.Mark(ref timing.Line);
                    piece.Texts[own] = text;
                    piece.Done[own] = true;
                }
                Preview();
                log?.AddOrUpdateLine(piece.Number * 100000 + own, AiAssistant.FormatShortStamp(piece.Lines[own].StartMs), piece.Lines[own].Text, text);
                ReportShare();
                SaveSoon();
            }, Ready, stop).ConfigureAwait(false);
        double audioFrom = from == 0 ? piece.From : selected[0].StartMs / 1000.0;
        double audioTo = to == piece.Lines.Count ? piece.To : piece.Lines[to].StartMs / 1000.0;
        if (audioTo > audioFrom) Volatile.Write(ref translationCost, Stopwatch.GetElapsedTime(began).TotalSeconds / (audioTo - audioFrom));
        Preview(flush: true);
        if (error.Length > 0) { translationIssue = issue; aiError = error; ErrorLog.Note("STT translate", error); }
        if (fatal) {
            aiStopped = true;
            workers!.Cancel();
        }
        SayTranslating("");
        await SaveTranslatedAsync(last: false).ConfigureAwait(false);
    }

    readonly Lock previewGate = new();
    CancellationToken previewStop;
    System.Threading.Timer? previewTimer;
    bool previewClosed;
    long previewAt;
    bool pendingPreview;

    // The player gets an in-memory snapshot independently of writes to the video drive.
    void Preview(bool flush = false) {
        if (plan.Preview == null) return;
        lock (previewGate) {
            if (previewClosed || previewStop.IsCancellationRequested) return;
            if (!flush) pendingPreview = true;
            if (!pendingPreview) return;
            long delay = previewAt - Environment.TickCount64;
            if (!flush && delay > 0) {
                previewTimer ??= new System.Threading.Timer(_ => {
                    try { Preview(flush: true); } catch (Exception e) { ErrorLog.Quiet(e); }
                });
                previewTimer.Change(delay, Timeout.Infinite);
                return;
            }
            previewTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            SendPreview();
        }
    }

    void SendPreview() {
        List<SrtEntry> rows = [];
        lock (gate) {
            foreach (var p in pieces)
                for (int i = 0; i < p.Lines.Count; i++)
                    if (p.Done[i]) rows.Add(p.Lines[i] with { Text = p.Texts[i] });
        }
        if (plan.FromOriginal == null) SubtitleSplitter.JoinEndings(rows, split);
        string path = translated.Path ?? Named(0, "", true);
        var bytes = System.Text.Encoding.UTF8.GetBytes(SubtitleSplitter.BuildSrt(rows, preserveTimes: true));
        if (SubtitleFile.Parse(path, bytes) is { } file) {
            if (previewStop.IsCancellationRequested) return;
            plan.Preview!(file);
            timing.Mark(ref timing.Screen);
            previewAt = Environment.TickCount64 + 350;
            pendingPreview = false;
        }
    }

    // While lines are being written the file is renewed now and then: soon the first time, so that something is on screen, then seldom.
    void SaveSoon() {
        long now = Environment.TickCount64, at = Interlocked.Read(ref saveAt);
        if (now < at || Interlocked.CompareExchange(ref saveAt, now + (at == 0 ? 2500 : 10000), at) != at) return;
        _ = Task.Run(async () => {
            try { await SaveTranslatedAsync(last: false).ConfigureAwait(false); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
        });
    }

    bool ended;
    readonly List<SubtitleReview.Row> draft = [];
    readonly List<int> reviewRows = [];
    SrtEntry[]? corrections;

    async Task SaveTranslatedAsync(bool last) {
        await saving.WaitAsync().ConfigureAwait(false);
        try {
            // (A late renewal must not write over the last one.)
            if (ended) return;
            if (last) ended = true;
            var lines = new List<SrtEntry>();
            int left = 0;
            bool consecutive = false;
            var written = new List<(SrtEntry Line, bool Done, string Text, bool Manual)>();
            bool complete;
            List<(double From, double To)> covered;
            lock (gate) {
                covered = Covered();
                complete = last && (plan.FromOriginal != null || Whole(covered) || allHeard) && LinesLeft() == 0;
                foreach (var p in pieces)
                    for (int i = 0; i < p.Lines.Count; i++) {
                        // While it goes on, only what is translated is shown; at the end the lines the AI left out stay as they were said.
                        if (p.Done[i] || last) written.Add((p.Lines[i], p.Done[i], p.Texts[i], p.Manual[i]));
                        if (p.Done[i]) {
                            var line = p.Lines[i] with { Text = p.Texts[i] };
                            if (complete && consecutive && !p.Manual[i] && !p.Copied[i] && plan.FromOriginal == null && SubtitleSplitter.JoinEnding(lines[^1], line, split) is { } joined) {
                                lines[^1] = joined;
                                if (plan.Review) draft[^1] = new(draft[^1].Source + " " + p.Lines[i].Text, joined);
                            } else {
                                lines.Add(line);
                                if (complete && plan.Review) {
                                    if (!p.Copied[i] && !p.Manual[i]) reviewRows.Add(draft.Count);
                                    draft.Add(new(p.Lines[i].Text, line));
                                }
                            }
                        }
                        else { left++; if (last) lines.Add(p.Lines[i]); }
                        consecutive = p.Done[i] && !p.Copied[i] && !p.Manual[i];
                    }
            }
            if (lines.Count == 0 || left > 0 && last && lines.Count == left) return;
            await translated.SaveAsync(SubtitleSplitter.BuildSrt(lines, preserveTimes: !complete || plan.FromOriginal != null), new SubtitleMark(false, complete, Target, duration ?? 0, covered, videoKey)).ConfigureAwait(false);
            SubtitleResume.Write(ledger, video, Target, translated.Path!, translated.LastHash, written, complete, videoKey, plan.FromOriginal, original.LastHash);
            Progress();
            log?.SetOutputPath(translated.Path);
            if (!previewStop.IsCancellationRequested && (last || plan.Preview == null)) plan.OnShow?.Invoke(translated.Path!);
        } finally { saving.Release(); }
    }

    // ----- the end -----

    async Task<SubtitleMakeOutcome> EndAsync(CancellationToken stop) {
        bool cancelled = stop.IsCancellationRequested;
        int lines, left;
        lock (gate) { lines = pieces.Sum(p => p.Lines.Count); left = pieces.Sum(p => p.Left); }
        bool whole = plan.FromOriginal != null || Whole(Covered()) || allHeard;
        Progress();
        string Name(string? path) => path == null ? "" : PathText.NameOf(path);
        if (lines == 0)
            return cancelled ? new(false, null, null, AiConnectTexts.SttCancelled.Now, Cancelled: true)
                : new(false, null, null, stopped.Length > 0 ? stopped : AiConnectTexts.SttEmptyResult.Now);
        if (mode == null || OnlyTarget()) {
            if (mode != null) {
                plainOriginal = true;
                note = AiConnectTexts.MakeSkipTranslate.Now;
            }
            if (cancelled || !whole) return new(false, original.Path, original.Path, cancelled ? AiConnectTexts.SttCancelled.Now : AiConnectTexts.MakePartial.Format(Percent(), stopped), Cancelled: cancelled);
            if (!originalWasWhole && plan.FromOriginal == null) await original.PromoteAsync(stop).ConfigureAwait(false);
            log?.SetOutputPath(original.Path);
            if (!stop.IsCancellationRequested && original.Path != null) plan.OnShow?.Invoke(original.Path);
            return new(true, original.Path, original.Path, "", Join(note, original.KeptYours ? AiConnectTexts.MakeKeptYours.Format(Name(original.Path)) : ""));
        }
        // (Stopped by the person: only what is translated stays in it, as it was on screen.)
        await SaveTranslatedAsync(last: !cancelled).ConfigureAwait(false);
        ended = true;
        string? kept = original.Path;
        if (cancelled || stop.IsCancellationRequested) return new(false, translated.Path, kept, AiConnectTexts.SttCancelled.Now, Cancelled: true, Translated: translated.Path != null, LinesLeft: left);
        if (aiStopped && !whole)
            return new(false, translated.Path ?? kept, kept, L.PF("지금까지 만든 자막을 저장했습니다. 다시 누르면 남은 구간부터 이어서 만듭니다. {0}",
                "Subtitles made so far were saved. Press again to finish the remaining parts. {0}", aiError),
                Translated: translated.Path != null, LinesLeft: left);
        if (aiStopped && left > 0)
            return new(false, translated.Path ?? kept, kept, AiConnectTexts.MakeTranslateStopped.Format(Name(kept), aiError), Translated: translated.Path != null, LinesLeft: left);
        if (!whole) return new(false, translated.Path ?? kept, kept, AiConnectTexts.MakePartial.Format(Percent(), stopped), Translated: translated.Path != null, LinesLeft: left);
        if (left > 0 || translated.Path == null)
            return new(false, translated.Path ?? kept, kept, AiConnectTexts.MakeLinesLeft.Format(left, Name(kept)), Translated: translated.Path != null, LinesLeft: left);
        if (plan.Review && reviewRows.Count > 0) {
            review = ReviewResult.Skipped;
            note = await ReviewAsync(stop).ConfigureAwait(false);
        }
        if (!stop.IsCancellationRequested && SubtitleLedger.HashOfFile(translated.Path) == translated.LastHash && review is not (ReviewResult.Failed or ReviewResult.Cancelled or ReviewResult.Changed)) {
            if (plan.FromOriginal == null) {
                if (!plan.KeepOriginal && (!plan.PreserveExisting || !original.Adopted)) await original.RemoveAsync().ConfigureAwait(false);
                else if (!originalWasWhole) await original.PromoteAsync(stop).ConfigureAwait(false);
                else if (original.Path is { } raw && PathText.Same(raw, Named(0, "", true))) StepAside(raw);
            }
            if (await translated.PromoteAsync(stop, original.Path).ConfigureAwait(false)) {
                log?.SetOutputPath(translated.Path);
                if (corrections == null && !stop.IsCancellationRequested) plan.OnShow?.Invoke(translated.Path!);
            }
        }
        if (corrections != null && !stop.IsCancellationRequested) {
            if (plan.OnCorrection != null) plan.OnCorrection(translated.Path!, corrections);
            else plan.OnShow?.Invoke(translated.Path!);
        }
        return new(true, translated.Path, original.Path, "", Join(note, translated.KeptYours ? AiConnectTexts.MakeKeptYours.Format(Name(translated.Path)) : ""), Translated: true);
    }

    void StepAside(string path) {
        if (plan.PreserveExisting || SubtitleLedger.HashOfFile(path) != original.LastHash) return;
        for (int n = 0; n < 1000; n++) {
            string aside = Named(n, SpokenLanguage.Tag(language), plainFirst: false);
            if (File.Exists(aside)) continue;
            try { File.Move(path, aside); original.Adopt(aside); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(e); }
            break;
        }
    }

    async Task<string> ReviewAsync(CancellationToken stop) {
        review = ReviewResult.Changed;
        string path = translated.Path!, hash = translated.LastHash;
        bool Unchanged() => SubtitleLedger.HashOfFile(path) == hash
            && (plan.ExpectedInput == null || plan.ExpectedInput.Current())
            && (original.Path == null || SubtitleLedger.HashOfFile(original.Path) == original.LastHash);
        try {
            var edits = await SubtitleReview.RunAsync(reviewRows.Select(i => draft[i]).ToList(), batch, plan.Ai! with { ForSubtitles = true }, Target == "ko" ? "Korean" : "English",
                Ready, SayTranslating, Unchanged, stop, issue => translationIssue = issue, token => translating.Enter(turn, token)).ConfigureAwait(false);
            await turn.WaitWhilePausedAsync(stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if (!Unchanged()) return SubtitleReview.Changed;
            var rows = draft.Select(r => r.Draft).ToList();
            int changed = 0;
            foreach (var (index, text) in edits) {
                int i = reviewRows[index];
                if (rows[i].Text == text) continue;
                rows[i] = rows[i] with { Text = text };
                changed++;
            }
            if (changed == 0) { review = ReviewResult.Complete; return ""; }
            // Defer a reload while a corrected cue is on screen.
            var changedRows = edits.Keys.Select(i => rows[reviewRows[i]]).ToArray();
            var result = SubtitleSplitter.BuildSrt(rows, preserveTimes: plan.FromOriginal != null);
            stop.ThrowIfCancellationRequested();
            if (!Unchanged()) return SubtitleReview.Changed;
            await translated.SaveAsync(result, new SubtitleMark(false, true, Target, duration ?? 0, Covered(), videoKey)).ConfigureAwait(false);
            log?.SetOutputPath(translated.Path);
            corrections = changedRows;
            review = ReviewResult.Complete;
            return L.PF("전체 문맥을 확인하고 {0}줄을 고쳤습니다.", "Reviewed the whole transcript and corrected {0} lines.", changed);
        } catch (OperationCanceledException) when (stop.IsCancellationRequested) {
            review = ReviewResult.Cancelled;
            return L.P("교정을 중지했습니다. 초벌 번역은 남겨 두었습니다.", "Review cancelled. The draft was kept.");
        } catch (Exception e) {
            review = e is InvalidDataException && e.Message == SubtitleReview.Changed ? ReviewResult.Changed : ReviewResult.Failed;
            string why = e is InvalidDataException ? e.Message : e is System.Text.Json.JsonException or InvalidOperationException or FormatException
                ? L.P("번역 서비스의 교정 응답 형식이 맞지 않습니다.", "The service returned an invalid review.") : FriendlyError.Explain(e);
            return L.PF("교정을 마치지 못해 초벌 번역을 남겼습니다. {0}", "Kept the draft because review could not finish. {0}", why);
        }
    }

    static string Join(string one, string other) => one.Length == 0 ? other : other.Length == 0 ? one : one + " " + other;

    // ----- saying how far it is -----

    void SayHearing(string text) { recogniserSays = text; Say(); }
    void SayTranslating(string text) { translatorSays = text; Say(); }

    void Say() {
        // (What is being translated comes to the screen next, so it is the one said when both go on.)
        string text = translatorSays.Length > 0 ? translatorSays : recogniserSays;
        if (text.Length == 0) return;
        job.Say(text);
        plan.OnProgress?.Invoke(text);
    }

    void Progress() {
        if (plan.OnSubtitleProgress == null) return;
        lock (gate) {
            int count = pieces.Sum(p => p.Lines.Count);
            var spans = Covered();
            plan.OnSubtitleProgress(new(plan.FromOriginal == null && speechRequests > 0 ? stt.EffectiveModel : null,
                mode == null ? null : plan.Ai?.EffectiveModel, mode == null ? null : Target, speechRequests,
                allHeard || Whole(spans), count, mode == null ? 0 : count - LinesLeft(), restored));
        }
    }

    void ReportShare() {
        Progress();
        double hearing = duration is > 0 and var d ? Math.Clamp(Length(Covered()) / d, 0, 1) : 0;
        if (mode == null) { job.Report(0.02 + 0.96 * hearing); return; }
        int all, left;
        lock (gate) { all = pieces.Sum(p => p.Lines.Count); left = pieces.Sum(p => p.Left); }
        double translating = all == 0 ? 0 : hearing * (all - left) / all;
        job.Report(0.02 + 0.36 * hearing + 0.6 * translating);
    }
}
