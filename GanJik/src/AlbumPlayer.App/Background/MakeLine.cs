using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>One making on the line: a GIF, a cut part, a moving picture made smaller, or a thumbnail's few seconds.</summary>
public sealed class MakeEntry {
    internal MakeEntry(JobRegistry.Handle job, bool asked, string title, Func<string?> source, Func<bool> ready) {
        Job = job;
        Asked = asked;
        Title = title;
        Source = source;
        Ready = ready;
    }

    public JobRegistry.Handle Job { get; }
    public long Id => Job.Id;
    /// <summary>The person asked for it (made before what is made by itself).</summary>
    public bool Asked { get; }
    public string Title { get; }
    /// <summary>Where its original is now (for "on the same drive as the video"); null when that is not known.</summary>
    internal Func<string?> Source { get; }
    /// <summary>Its original's drive is plugged in (asked of what is known in memory only).</summary>
    internal Func<bool> Ready { get; }
    /// <summary>What is written in the list of what waits, so that it is made at the next start too (null: it is not kept).</summary>
    public string? Stored { get; init; }
    /// <summary>Made only while no video plays, whatever the making settings say (a copy to play a 4K video from).</summary>
    public bool NeverWhilePlaying { get; set; }
    /// <summary>Supports cooperative pause between chunks/steps via <see cref="MakeTurn.WaitWhilePausedAsync"/> without restarting from scratch.</summary>
    public bool CooperativePause { get; set; }
    /// <summary>Started at once from a menu: it does not wait for [Start all], for [Stop all] or behind the others that wait, but it
    /// still rests while a video plays as <see cref="AppSettings.MakeWhen"/> says (unlike [Make now]).</summary>
    public bool Straight { get; init; }
    /// <summary>Optional live subtitle progress log (memo, streamed lines, partial .srt path) shown in QueueWindow.</summary>
    public SubtitleLiveLog? LiveLog { get; set; }
    /// <summary>Told why it waits or how it goes, whenever that changes ("" while it is simply made). Any thread.</summary>
    public Action<string>? Told { get; set; }

    internal long Order;
    internal long NowOrder;
    internal MakeTurn? Turn;
    internal TaskCompletionSource<MakeTurn>? Asking;
    internal string Why = "";
    internal MakeLine.Said Saying;

    /// <summary>It is being made now (it may stand still where it is meanwhile).</summary>
    public bool Running => Turn != null;
    /// <summary>It has a turn, but is currently held (paused by video playback, 4K, busy CPU, or Pause all).</summary>
    public bool Held => Turn?.Held == true;
    /// <summary>It is actively progressing right now (has a turn and is not held).</summary>
    public bool ActivelyRunning => Turn is { Held: false };
    /// <summary>[Make now] was pressed for it.</summary>
    public bool Now => NowOrder > 0;
}

/// <summary>
/// The line every file made behind stands in. One is made at a time, always: what the person asked for (a GIF, a part
/// cut out, a moving picture made smaller) before what is made by itself (a thumbnail's few seconds), each in the
/// order it came, unless the person moved it in the queue window or pressed [Make now]. When the next one may start,
/// and what the one being made does while a video plays, is the setting <see cref="AppSettings.MakeWhen"/>'s: - once no
/// video is open (the first value): while a large view has a video open, playing or paused, nothing starts and the one being
/// made stands still where it is, and goes on from there when none has; - after a video: the same while a large view plays
/// (its FFmpeg's group gets the smallest share of the processor there is), going on from there when nothing plays;
/// - kept until started: the same, and nothing starts before [Start all]; - slowly while a video plays: the one being
/// made goes on with at most <see cref="AppSettings.MakeCpu"/> percent of the whole computer's processor and without
/// the graphics card, stands still while the whole computer is busier than <see cref="AppSettings.MakeRestAbove"/>
/// percent (going on once it has been under that for five seconds), and one whose original is on the drive the video
/// plays from waits until the video ends. [Make now] makes that one at once, video or not (no share is taken from it,
/// the graphics card is still left alone). [Stop all] holds the one being made where it is and starts nothing until
/// [Start all]. Where Windows would not make the group or set its share, the one being made is stopped instead and
/// made again from its start when it may (as a thumbnail's few seconds always were).
/// </summary>
public sealed class MakeLine {
    const double CpuEmaAlpha = 0.35, PiMinCap = 5.0, PiIntegralLimit = 50.0;
    static volatile int lastPiCap;
    /// <summary>Current PI-controlled CPU cap (%) while encoding slowly beside a playing video; 0 when inactive.</summary>
    public static int LastPiCap => lastPiCap;

    readonly PlayGate playing;
    readonly Lock gate = new();
    readonly List<MakeEntry> entries = new();
    readonly ProcessorUse use = new();
    readonly Timer clock;
    bool clockOn, resting, piActive;
    double smoothCpu = -1, piIntegral, piCap;
    long order, nowOrder;
    bool heldAll, started, finishing;

    /// <summary>Anything about the line changed (one came, went, began, waits for another reason). Any thread.</summary>
    public event Action? Changed;

    public MakeLine(PlayGate playing) {
        this.playing = playing;
        clock = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        playing.Changed += Arrange;
        AppState.SettingsChanged += Arrange;
        AlbumPlayer.Media.Mpv.ViewerEngine.AnyFrameDropped += OnVideoFrameDrop;
    }

    void OnVideoFrameDrop() {
        bool changed;
        lock (gate) {
            if (!piActive) return;
            double next = Math.Max(PiMinCap, piCap * 0.5);
            changed = Math.Abs(next - piCap) >= 0.5;
            piCap = next;
            if (piIntegral > 0) piIntegral = 0;
            lastPiCap = (int)Math.Round(piCap);
        }
        if (changed) Arrange();
    }

    static string Mode => AppState.Settings.Get(AppSettings.MakeWhen);

    /// <summary>Nothing new starts but what the person asked for (the program's windows are closed and it finishes those);
    /// off again when it is opened meanwhile.</summary>
    public void Finish(bool on) { lock (gate) finishing = on; Arrange(); }

    /// <summary>When the windows close: what the person asked for that goes on by itself (kept for the next start, and not stopped,
    /// kept until started or waiting for its drive).</summary>
    internal IReadOnlyList<MakeEntry> GoingOnWhenClosed() {
        lock (gate) {
            bool kept = Mode == AppSettings.MakeOnPress && !started;
            return Ordered().Where(e => e.Asked && e.Stored != null && (e.Now || (e.Straight || !heldAll && !kept) && e.Ready())).ToList();
        }
    }

    /// <summary>It can't go on now by itself: stopped with [Stop all], or its drive is not plugged in.</summary>
    internal bool Stuck(MakeEntry entry) { lock (gate) return entry.Turn == null && !entry.Now && (heldAll && !entry.Straight || !entry.Ready()); }

    /// <summary>[Stop all] was pressed (and is kept in the list of what waits).</summary>
    public bool HeldAll { get { lock (gate) return heldAll; } }

    /// <summary>What was kept from the last run: stopped with [Stop all]. (Before what was kept comes back to the line.)</summary>
    internal void Restore(bool held) { lock (gate) heldAll = held; Arrange(); }

    /// <summary>A making comes to the line (it waits until it asks for its turn with <see cref="Take"/>).</summary>
    /// <param name="stored">What is written for it in the list of what waits (null: it is not kept for the next start).</param>
    /// <param name="kept">It was kept from the last run. (Anything else that comes to an empty line finds it not stopped: [Stop all]
    /// was for what was on it then.)</param>
    public MakeEntry Add(JobRegistry.Handle job, bool asked, string title, Func<string?> source, Func<bool>? ready = null, string? stored = null, bool kept = false, bool straight = false) {
        var entry = new MakeEntry(job, asked, title, source, ready ?? (() => true)) { Stored = stored, Straight = straight };
        lock (gate) {
            if (entries.Count == 0 && !kept) heldAll = false;
            entry.Order = ++order;
            entries.Add(entry);
        }
        Arrange();
        return entry;
    }

    /// <summary>Waits for its turn. Cancelled with <paramref name="stop"/> while it waits.</summary>
    public async Task<MakeTurn> Take(MakeEntry entry, CancellationToken stop) {
        Task<MakeTurn> asked;
        lock (gate) {
            if (!entries.Contains(entry)) { entry.Order = ++order; entries.Add(entry); }
            entry.Asking = new TaskCompletionSource<MakeTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
            asked = entry.Asking.Task;
        }
        Arrange();
        using (stop.Register(() => Gave(entry, stop))) return await asked.ConfigureAwait(false);
    }

    // It stopped waiting (stopped on the list, or the program closed).
    void Gave(MakeEntry entry, CancellationToken stop) {
        lock (gate) {
            if (entry.Turn != null || entry.Asking is not { } asking) return;
            entry.Asking = null;
            asking.TrySetCanceled(stop);
        }
        Arrange();
    }

    /// <summary>It is done with the line for good (made, failed or stopped).</summary>
    public void Leave(MakeEntry entry) {
        lock (gate) {
            entries.Remove(entry);
            entry.Asking?.TrySetCanceled();
            entry.Asking = null;
        }
        Arrange();
    }

    // Its turn ended (the turn was disposed).
    internal void Ended(MakeEntry entry, MakeTurn turn) {
        lock (gate) if (ReferenceEquals(entry.Turn, turn)) entry.Turn = null;
        Arrange();
    }

    /// <summary>What is on the line now: the one being made first, then in the order they will be made.</summary>
    public IReadOnlyList<MakeEntry> Snapshot() { lock (gate) return Ordered().ToArray(); }

    public int Count { get { lock (gate) return entries.Count; } }

    /// <summary>Why it waits or how it goes, in words ("" when it is simply being made).</summary>
    public string WhyOf(MakeEntry entry) { lock (gate) return entry.Why; }

    // ----- the queue window's buttons -----

    public void StartAll() { lock (gate) { heldAll = false; started = true; } Arrange(); }
    public void HoldAll() { lock (gate) { heldAll = true; started = false; } Arrange(); }

    /// <summary>[Make now]: this one first, video or not.</summary>
    public void MakeNow(long id) {
        lock (gate) if (entries.Find(e => e.Id == id) is { } entry && entry.NowOrder == 0) entry.NowOrder = ++nowOrder;
        Arrange();
    }

    /// <summary>One place earlier (-1) or later (+1) among those of its kind that wait.</summary>
    public void Move(long id, int by) {
        lock (gate) {
            var line = Ordered().Where(e => e.Turn == null).ToList();
            int at = line.FindIndex(e => e.Id == id);
            int to = at + Math.Sign(by);
            if (at < 0 || to < 0 || to >= line.Count) return;
            var (one, other) = (line[at], line[to]);
            if (one.Asked != other.Asked || one.Now != other.Now || one.Straight != other.Straight) return;
            if (one.Now) (one.NowOrder, other.NowOrder) = (other.NowOrder, one.NowOrder);
            else (one.Order, other.Order) = (other.Order, one.Order);
        }
        Arrange();
    }

    /// <summary>Is the one being made asked to leave the graphics card to the video?</summary>
    internal bool SoftOnly => playing.Busy;

    IEnumerable<MakeEntry> Ordered() => entries.OrderBy(e => e.Turn == null).ThenBy(e => e.NowOrder == 0).ThenBy(e => e.NowOrder).ThenBy(e => !e.Straight).ThenBy(e => !e.Asked).ThenBy(e => e.Order);

    // May it go now, and if not, why.
    bool MayGo(MakeEntry e, string mode, bool busy, IReadOnlyList<string> files, out string why) {
        why = "";
        if (!e.Ready()) { why = MakeTexts.NeedsDrive.Now; return false; }
        if (heldAll && !e.Straight) { why = MakeTexts.Held.Now; return false; }
        if (e.Now) return true;
        if (mode == AppSettings.MakeOnPress && !started && !e.Straight) { why = MakeTexts.Kept.Now; return false; }
        // (While the program closes, only what the person asked for is finished.)
        if (finishing) { if (e.Asked) return true; why = MakeTexts.Behind.Now; return false; }
        if (!busy) return true;
        if (mode == AppSettings.MakeWhenClosed) { why = MakeTexts.WhileOpen.Now; return false; }
        if (mode != AppSettings.MakeSlowly || e.NeverWhilePlaying) { why = MakeTexts.WhilePlaying.Now; return false; }
        // (While a 4K video plays, all of it rests.)
        if (playing.Heavy && AppState.Settings.Get(AppSettings.RestOthers) == AppSettings.FourKAuto) { why = MakeTexts.While4K.Now; return false; }
        if (e.Source() is { } source && SameDrive(source, files)) { why = MakeTexts.SameDrive.Now; return false; }
        if (resting) { why = MakeTexts.ComputerBusy.Now; return false; }
        return true;
    }

    static bool SameDrive(string source, IReadOnlyList<string> files) {
        string root = Root(source);
        return root.Length > 0 && files.Any(f => string.Equals(Root(f), root, StringComparison.OrdinalIgnoreCase));
    }

    static string Root(string path) {
        try { return Path.GetPathRoot(path) ?? ""; } catch (ArgumentException) { return ""; }
    }

    // Who goes, who stands still, who starts, and why the others wait. Run whenever anything changes, and each second while anything
    // is on the line (a setting changed, the computer got busy).
    void Arrange() {
        var said = new List<(MakeEntry Entry, string Why, Said How)>();
        string shape;
        lock (gate) {
            string mode = Mode;
            // (Once no video is open: a video open in a large view, paused too, counts as one playing.)
            bool busy = playing.Busy || mode == AppSettings.MakeWhenClosed && playing.Open;
            var files = busy ? playing.Files : [];
            int cap = AppState.Settings.Get(AppSettings.MakeCpu);
            int cMax = Math.Max((int)PiMinCap, cap);
            bool slowly = busy && mode == AppSettings.MakeSlowly && !finishing;
            if (!slowly) {
                resting = false;
                piActive = false;
                smoothCpu = -1;
                piIntegral = 0;
                piCap = 0;
                lastPiCap = 0;
            } else {
                resting = false;
                if (!piActive) { piActive = true; piCap = cMax; piIntegral = 0; smoothCpu = -1; }
                else piCap = Math.Clamp(piCap, PiMinCap, cMax);
                lastPiCap = (int)Math.Round(piCap);
            }
            int activeCap = slowly ? (int)Math.Clamp(Math.Round(piCap), PiMinCap, cMax) : 0;
            var line = Ordered().ToList();
            MakeEntry? working = null;
            // The ones being made: the first that may go goes (with or without a share), the others stand still.
            foreach (var e in line.Where(e => e.Turn != null)) {
                bool may = MayGo(e, mode, busy, files, out string why);
                if (may && working == null) {
                    working = e;
                    e.Turn!.Go(slowly && !e.Now ? activeCap : 0);
                    why = slowly && !e.Now ? MakeTexts.Slowly.Now : "";
                } else {
                    e.Turn!.Hold();
                    if (may) why = MakeTexts.Behind.Now;
                }
                Note(e, why, Said.Running);
            }
            // A new one starts only while none is being made. (One that has not asked for its turn yet is getting ready: nothing is said.)
            foreach (var e in line.Where(e => e.Turn == null && e.Asking is { Task.IsCompleted: false })) {
                bool may = MayGo(e, mode, busy, files, out string why);
                if (may && working == null) {
                    working = e;
                    var turn = new MakeTurn(this, e);
                    var asking = e.Asking!;
                    e.Turn = turn;
                    e.Asking = null;
                    turn.Go(slowly && !e.Now ? activeCap : 0);
                    asking.TrySetResult(turn);
                    Note(e, slowly && !e.Now ? MakeTexts.Slowly.Now : "", Said.Began);
                    continue;
                }
                if (may) why = MakeTexts.Behind.Now;
                Note(e, why, Said.Waiting);
            }
            shape = string.Join(",", line.Select(e => e.Id + (e.Turn != null ? (e.Held ? "h" : "r") : "") + (e.Now ? "n" : ""))) + (heldAll ? "|held" : "") + (started ? "|started" : "");
            bool any = entries.Count > 0;
            // (Kept until started: once all of them are made, the next ones are kept again.)
            if (!any) started = false;
            if (any != clockOn) {
                clockOn = any;
                clock.Change(any ? 1000 : Timeout.Infinite, any ? 1000 : Timeout.Infinite);
            }

            void Note(MakeEntry e, string why, Said how) {
                if (how != Said.Began && why == e.Why && how == e.Saying) return;
                e.Why = why;
                e.Saying = how;
                said.Add((e, why, how));
            }
        }
        // (Outside the lock: the list of work tells the screen.)
        foreach (var (entry, why, how) in said) {
            if (how == Said.Waiting) entry.Job.Waiting(why);
            else if (how == Said.Began) { if (why.Length > 0) entry.Job.Say(why); }
            else if (why.Length > 0) entry.Job.Say(why);
            try { entry.Told?.Invoke(why); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
        if (said.Count > 0 || shape != shown) { shown = shape; Changed?.Invoke(); }
    }

    string shown = "";

    internal enum Said { None, Waiting, Began, Running }

    // Each second while anything is on the line: PI closed-loop CPU cap control while encoding slowly beside a playing video.
    void Tick() {
        int percent = use.Percent();
        int most = AppState.Settings.Get(AppSettings.MakeRestAbove);
        int cMax = Math.Max((int)PiMinCap, AppState.Settings.Get(AppSettings.MakeCpu));
        var mp = MathParams.Current;
        lock (gate) {
            bool watch = playing.Busy && Mode == AppSettings.MakeSlowly && !finishing && entries.Any(e => e.Turn != null);
            resting = false;
            if (!watch) {
                piActive = false;
                smoothCpu = -1;
                piIntegral = 0;
                piCap = 0;
                lastPiCap = 0;
            } else if (most >= 100) {
                piActive = true;
                piCap = cMax;
                piIntegral = 0;
                lastPiCap = cMax;
            } else if (percent >= 0) {
                if (!piActive) { piActive = true; piCap = cMax; piIntegral = 0; }
                smoothCpu = smoothCpu < 0 ? percent : CpuEmaAlpha * percent + (1.0 - CpuEmaAlpha) * smoothCpu;
                double target = Math.Clamp(most - mp.MakeCpuTargetMargin, 10.0, 95.0);
                double error = target - smoothCpu;
                bool saturatedHigh = piCap >= cMax - 0.01 && error > 0;
                bool saturatedLow = piCap <= PiMinCap + 0.01 && error < 0;
                if (!saturatedHigh && !saturatedLow)
                    piIntegral = Math.Clamp(piIntegral + error, -PiIntegralLimit, PiIntegralLimit);
                piCap = Math.Clamp(piCap + mp.MakePiKp * error + mp.MakePiKi * piIntegral, PiMinCap, cMax);
                lastPiCap = (int)Math.Round(piCap);
            }
        }
        Arrange();
    }

    /// <summary>For the checks and the end: nothing is on the line any more.</summary>
    internal bool Empty { get { lock (gate) return entries.Count == 0; } }
}

/// <summary>
/// One making's turn: the Windows job its FFmpeg programs are put in (so that its share of the processor can be set, or it can stand
/// still), and what it may not use. Disposed when the making ends or must start again.
/// </summary>
public sealed class MakeTurn : IDisposable {
    readonly MakeLine line;
    readonly MakeEntry entry;
    readonly MakingGroup? group = MakingGroup.Create();
    readonly CancellationTokenSource again = new();
    readonly Lock gate = new();
    TaskCompletionSource<bool> resumeSignal = CompletedSignal();
    long slowedMs, slowSince = -1;
    bool held, disposed;

    /// <summary>Whether this turn is currently held (standing still while a video plays or paused).</summary>
    internal bool Held { get { lock (gate) return held; } }

    static TaskCompletionSource<bool> CompletedSignal() {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult(true);
        return tcs;
    }

    internal MakeTurn(MakeLine line, MakeEntry entry) {
        this.line = line;
        this.entry = entry;
    }

    /// <summary>Waits cleanly while the queue is paused, resuming immediately when resumed or cancelled.</summary>
    public async Task WaitWhilePausedAsync(CancellationToken stop) {
        while (true) {
            stop.ThrowIfCancellationRequested();
            Task wait;
            lock (gate) {
                if (!held || disposed) return;
                wait = resumeSignal.Task;
            }
            await wait.WaitAsync(stop).ConfigureAwait(false);
        }
    }

    /// <summary>Cancelled when it could not be held where it is: the making stops and asks for its turn again (made from its start).</summary>
    public CancellationToken Again => again.Token;

    /// <summary>The tools the making starts until the end of the using belong to this turn.</summary>
    public IDisposable Tools() => Ffmpeg.Within(new Ffmpeg.MakingScope { Adopt = process => group?.Add(process), HeldMs = SlowedMs, SoftOnly = () => line.SoftOnly });

    // How long it has stood still or gone slowly so far (not counted against how long a tool may take).
    long SlowedMs() {
        lock (gate) return slowedMs + (slowSince >= 0 ? Environment.TickCount64 - slowSince : 0);
    }

    void Slow(bool on) {
        lock (gate) {
            if (on && slowSince < 0) slowSince = Environment.TickCount64;
            else if (!on && slowSince >= 0) { slowedMs += Environment.TickCount64 - slowSince; slowSince = -1; }
        }
    }

    /// <summary>Goes on: with all of the processor (0), or at most this percent of it.</summary>
    internal void Go(int percent) {
        TaskCompletionSource<bool>? toRelease = null;
        lock (gate) {
            if (disposed) return;
            if (held) {
                held = false;
                toRelease = resumeSignal;
            }
        }
        toRelease?.TrySetResult(true);
        if (percent > 0) { group?.Limit(percent); Slow(true); }
        else { group?.Free(); Slow(false); }
    }

    /// <summary>Stands still where it is; where that can't be, it stops and is made again later.</summary>
    internal void Hold() {
        lock (gate) {
            if (disposed) return;
            if (!held) {
                held = true;
                if (resumeSignal.Task.IsCompleted)
                    resumeSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        Slow(true);
        if (entry.CooperativePause) { group?.Hold(); return; }
        if (group is { CanLimit: true }) { group.Hold(); return; }
        if (!again.IsCancellationRequested) _ = Task.Run(() => { try { again.Cancel(); } catch (ObjectDisposedException) { } });
    }

    public void Dispose() {
        TaskCompletionSource<bool>? toRelease;
        lock (gate) {
            if (disposed) return;
            disposed = true;
            held = false;
            toRelease = resumeSignal;
        }
        toRelease.TrySetResult(true);
        // (An ended turn is no longer slowed: what it was slowed by stops growing.)
        Slow(false);
        group?.Dispose();
        line.Ended(entry, this);
    }
}

public sealed record SubtitleLiveLine(int Index, string Time, string Original, string Translated);

/// <summary>
/// Thread-safe live log for subtitle generation and translation jobs so QueueWindow can show
/// the pre-scan memo, real-time translated/transcribed lines, and [Open partial file] without blocking.
/// </summary>
public sealed class SubtitleLiveLog {
    readonly Lock gate = new();
    readonly List<SubtitleLiveLine> lines = new();
    readonly Dictionary<int, int> indexToPos = new();
    string memo = "";
    string? outputPath;
    int version;

    public int Version { get { lock (gate) return version; } }
    public string? OutputPath { get { lock (gate) return outputPath; } }

    public void SetMemo(string text) {
        lock (gate) {
            string clean = (text ?? "").Trim();
            if (memo == clean) return;
            memo = clean;
            version++;
        }
    }

    public void SetOutputPath(string? path) {
        lock (gate) {
            if (outputPath == path) return;
            outputPath = path;
            version++;
        }
    }

    public void AddOrUpdateLine(int index, string time, string original, string translated) {
        lock (gate) {
            var item = new SubtitleLiveLine(index, time, original, translated);
            if (index >= 0 && indexToPos.TryGetValue(index, out int pos)) {
                lines[pos] = item;
            } else {
                if (index >= 0) indexToPos[index] = lines.Count;
                lines.Add(item);
            }
            version++;
        }
    }

    public (int Version, string Memo, string? OutputPath, SubtitleLiveLine[] Lines) Snapshot() {
        lock (gate) return (version, memo, outputPath, lines.ToArray());
    }
}
