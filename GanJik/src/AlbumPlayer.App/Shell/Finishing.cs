using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// Handles background tasks still running after the last window is closed: GIFs and clips being
/// cut, and files being moved or copied. The windows are gone at once and the program finishes those with no window;
/// what it does by itself stops (<see cref="Catalog.Quiet"/>), and what was stopped (paused, or kept until started)
/// does not keep it here. A Windows notification says '움짤 2개를 마저 만들고 있어요. 끝나면 알려 줄게요.'; it, or the program's icon in
/// the notification area, brings a small window with [지금 그만두기]. Where notifications can't be shown, that small window
/// says it instead. When all of it is over, one notification says how it went ('움짤 2개를 다 만들었어요.', how many could not
/// be made and why; clicked, File Explorer opens the folder), and then the program ends. - [지금 그만두기] ends the program
/// at once: what was not made is made at the next start, a file being moved stays where it was. - Started again
/// meanwhile, the program that is still here opens its window (no second copy) and goes on as before. - Windows
/// shutting down or signing out is not held up: what is left goes on at the next start.
/// </summary>
internal sealed class Finishing {
    // Windows did not say it showed the notification within this long: the small window says it instead.
    const int ShownWithinMs = 3000;
    // The notification that it is done is up at most this long before the program ends (it ends sooner when it goes or is clicked).
    const int DoneUpMs = 30000;

    readonly Catalog catalog;
    readonly Action end;
    readonly List<(long Id, bool Gif)> makings;
    readonly HashSet<long> batches;
    readonly Dictionary<long, Batch> endedBatches = new();
    readonly Lock gate = new();
    string? lastFile;
    TrayNotice? tray;
    // The small window while it goes on (closing it only puts it away), and the one that says it is done (closing it is the end).
    FinishingWindow? window, doneWindow;
    DispatcherTimer? check, waitShown;
    IDisposable? doneWait;
    bool done, doneShown, over;

    Finishing(Catalog catalog, Action end, List<(long, bool)> makings, HashSet<long> batches) {
        this.catalog = catalog;
        this.end = end;
        this.makings = makings;
        this.batches = batches;
    }

    static string Title => L.P(AppInfo.NameKo, AppInfo.Name);

    /// <summary>Begins finishing when anything the person asked for goes on; null when nothing does (the program ends as before).</summary>
    public static Finishing? Begin(Catalog catalog, Action end) {
        var makings = catalog.Line.GoingOnWhenClosed().Select(e => (e.Id, e.Stored!.StartsWith("gif\t", StringComparison.Ordinal))).ToList();
        var batches = catalog.Files?.Batches.Where(b => b.State is BatchState.Waiting or BatchState.Running).Select(b => b.Id).ToHashSet() ?? [];
        if (makings.Count == 0 && batches.Count == 0) return null;
        var finishing = new Finishing(catalog, end, makings, batches);
        finishing.Start();
        return finishing;
    }

    void Start() {
        catalog.Quiet(true);
        catalog.Line.Finish(true);
        catalog.BatchEnded += BatchEnded;
        catalog.FileMade += FileMade;
        string words = GoingOnWords();
        tray = TrayNotice.Create(Tip(words));
        if (tray != null) {
            tray.Shown += Shown;
            tray.Clicked += Clicked;
            tray.Gone += Gone;
        }
        if (tray != null && TrayNotice.Welcome && tray.Say(Title, words + " " + MakeTexts.ToStop.Now)) {
            waitShown = new DispatcherTimer(TimeSpan.FromMilliseconds(ShownWithinMs), DispatcherPriority.Background, (_, _) => { waitShown?.Stop(); ShowGoingOn(); });
            waitShown.Start();
        } else ShowGoingOn();
        check = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Check());
        check.Start();
    }

    static string Tip(string words) => Title + " · " + words;

    void BatchEnded(Batch batch) {
        lock (gate) {
            if (!batches.Contains(batch.Id)) return;
            endedBatches[batch.Id] = batch;
            if (batch.Files.LastOrDefault(f => f.Arrived != null)?.Arrived is { } arrived) lastFile = arrived;
        }
    }

    void FileMade(string file) { lock (gate) lastFile = file; }

    // ----- what is said -----

    static string Count(LocalText one, LocalText many, int n) => (n == 1 ? one : many).Format(n);

    // "A", "A와 B", "A, B와 C".
    static string Join(List<string> parts) => parts.Count switch {
        0 => "",
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + MakeTexts.And.Now + parts[^1],
    };

    string Things(int gifs, int cuts, int moved, int copied) {
        var parts = new List<string>();
        if (gifs > 0) parts.Add(Count(MakeTexts.GifOne, MakeTexts.GifMany, gifs));
        if (cuts > 0) parts.Add(Count(MakeTexts.CutOne, MakeTexts.CutMany, cuts));
        if (moved > 0 && copied > 0) parts.Add(MakeTexts.SendFiles.Format(moved + copied));
        else if (moved > 0) parts.Add(MakeTexts.MoveFiles.Format(moved));
        else if (copied > 0) parts.Add(MakeTexts.CopyFiles.Format(copied));
        return Join(parts);
    }

    string GoingOnWords() {
        int gifs = makings.Count(m => m.Gif), cuts = makings.Count - gifs, moved = 0, copied = 0;
        foreach (var batch in catalog.Files?.Batches.Where(b => batches.Contains(b.Id)) ?? []) {
            int left = batch.Files.Count(f => !f.Ended);
            if (batch.Copy) copied += left; else moved += left;
        }
        string things = Things(gifs, cuts, moved, copied);
        return (moved + copied > 0 ? MakeTexts.GoingOnDoing : MakeTexts.GoingOnMaking).Format(things);
    }

    // ----- while it goes on -----

    void Shown() {
        if (!done) waitShown?.Stop();
        else doneShown = true;
    }

    void Clicked() {
        if (over) return;
        if (done) { OpenAndEnd(); return; }
        ShowGoingOn(activate: true);
    }

    // (Only the notice that it is done, once it was shown: putting it up takes the one before it away.)
    void Gone() {
        if (done && doneShown && !over && doneWindow == null) End();
    }

    void ShowGoingOn(bool activate = false) {
        if (over || done) return;
        if (window == null) {
            var made = window = new FinishingWindow();
            made.Closed += (_, _) => { if (window == made) window = null; };
        }
        window.Say(GoingOnWords(), MakeTexts.StopNote.Now, (MakeTexts.StopNow.Now, StopNow));
        if (!window.IsVisible) window.Show();
        if (activate) window.Activate();
    }

    /// <summary>[지금 그만두기]: the program ends now. What was not made is made at the next start.</summary>
    void StopNow() {
        if (over) return;
        End();
    }

    /// <summary>The program was started again meanwhile: it goes on as before, with its window.</summary>
    public void Cancel() {
        if (over) return;
        over = true;
        Tidy();
        catalog.Line.Finish(false);
        catalog.Quiet(false);
    }

    // ----- when it is over -----

    void Check() {
        if (over || done) return;
        var line = catalog.Line.Snapshot();
        foreach (var (id, _) in makings) {
            if (catalog.Jobs.Find(id) is not { IsOpen: true }) continue;
            // (Stopped, or waiting for its drive: it is made at the next start.)
            if (line.FirstOrDefault(e => e.Id == id) is { } entry && catalog.Line.Stuck(entry)) continue;
            return;
        }
        var all = catalog.Files?.Batches ?? [];
        foreach (long id in batches)
            if (all.FirstOrDefault(b => b.Id == id) is { State: BatchState.Waiting or BatchState.Running }) return;
        Done();
    }

    void Done() {
        done = true;
        check?.Stop();
        waitShown?.Stop();
        string words = DoneWords(out string? file);
        bool folder = file != null;
        string said = words + (folder ? " " + MakeTexts.ClickOpens.Now : "");
        var going = window;
        window = null;
        going?.Close();
        if (tray != null && TrayNotice.Welcome && tray.Say(Title, said)) {
            tray.Tip(Tip(words));
            // Not shown within a few seconds: the small window says it. Shown, it ends the program when it goes, when it is clicked, or
            // after a while.
            doneWait = DispatcherTimer.RunOnce(() => {
                if (over) return;
                if (!doneShown) { ShowDone(words, file); return; }
                doneWait = DispatcherTimer.RunOnce(End, TimeSpan.FromMilliseconds(DoneUpMs));
            }, TimeSpan.FromMilliseconds(ShownWithinMs));
        } else ShowDone(words, file);
    }

    void ShowDone(string words, string? file) {
        if (over || doneWindow != null) return;
        var shown = doneWindow = new FinishingWindow();
        shown.Closed += (_, _) => { if (doneWindow == shown) { doneWindow = null; End(); } };
        if (file != null) shown.Say(words, null, (MakeTexts.OpenFolder.Now, OpenAndEnd), (MakeTexts.Close.Now, End));
        else shown.Say(words, null, (MakeTexts.Close.Now, End));
        shown.Show();
    }

    void OpenAndEnd() {
        string? file;
        lock (gate) file = lastFile;
        if (over) return;
        if (file == null) { End(); return; }
        // (File Explorer is asked first: the program ends once it was.)
        Feedback.ShowFile(file).ContinueWith(_ => Dispatcher.UIThread.Post(End), TaskScheduler.Default);
    }

    string DoneWords(out string? file) {
        int gifs = 0, cuts = 0, failed = 0, left = 0, moved = 0, copied = 0, stopped = 0;
        string why = "", stoppedWhy = "";
        foreach (var (id, gif) in makings) {
            var job = catalog.Jobs.Find(id);
            switch (job?.Phase) {
                case JobPhase.Done: if (gif) gifs++; else cuts++; break;
                case JobPhase.Failed:
                    failed++;
                    // (A cut says why in words; a GIF only when it was too long to play backward.)
                    if (why.Length == 0) why = gif ? job.Error == "long" ? MovingTexts.TooLong.Now : "" : job.Error;
                    break;
                case JobPhase.Waiting or JobPhase.Running: left++; break;
            }
        }
        var all = catalog.Files?.Batches ?? [];
        lock (gate) {
            foreach (long id in batches) {
                var batch = endedBatches.TryGetValue(id, out var ended) ? ended : all.FirstOrDefault(b => b.Id == id);
                if (batch == null) continue;
                int sent = batch.Files.Count(f => f.Outcome is FileOutcome.Moved or FileOutcome.Copied or FileOutcome.AlreadyThere or FileOutcome.CopiedOriginalKept);
                if (batch.Copy) copied += sent; else moved += sent;
                var bad = batch.Files.Where(f => f.Outcome == FileOutcome.Failed).ToList();
                failed += bad.Count;
                if (why.Length == 0 && bad.FirstOrDefault(f => !string.IsNullOrEmpty(f.Why)) is { } one) why = one.Why!;
                if (batch.State == BatchState.Paused) {
                    stopped += batch.Files.Count(f => !f.Ended);
                    if (stoppedWhy.Length == 0) stoppedWhy = batch.Note ?? "";
                }
            }
            file = lastFile;
        }
        var lines = new List<string>();
        string things = Things(gifs, cuts, moved, copied);
        if (things.Length > 0) lines.Add((moved + copied > 0 ? MakeTexts.DoneDoing : MakeTexts.DoneMaking).Format(things));
        if (failed > 0) lines.Add(why.Length > 0 ? MakeTexts.FailedWhy.Format(failed, why) : MakeTexts.FailedSome.Format(failed));
        if (left > 0) lines.Add(MakeTexts.LeftForDrive.Format(left));
        if (stopped > 0) lines.Add(MakeTexts.LeftStopped.Format(stopped, stoppedWhy));
        if (lines.Count == 0) lines.Add(MakeTexts.NothingDone.Now);
        return string.Join(" ", lines);
    }

    void End() {
        if (over) return;
        over = true;
        Tidy();
        end();
    }

    void Tidy() {
        check?.Stop();
        waitShown?.Stop();
        doneWait?.Dispose();
        catalog.BatchEnded -= BatchEnded;
        catalog.FileMade -= FileMade;
        tray?.Dispose();
        tray = null;
        var going = window;
        var told = doneWindow;
        window = doneWindow = null;
        going?.Close();
        told?.Close();
    }
}
