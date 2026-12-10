using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>What bringing things over from the old app did.</summary>
public sealed record OldAppReport {
    public int Folders { get; init; }
    public int Covers { get; init; }
    public int Tags { get; init; }
    /// <summary>The old app's cover files (JPG and GIF covers) that are tied to their originals now.</summary>
    public int Files { get; init; }
    /// <summary>What did not come in, by why, with their names.</summary>
    public IReadOnlyList<(OldAppWhy Why, int Count, IReadOnlyList<string> Names)> Left { get; init; } = [];
    /// <summary>Stopped before the end (by the person, or the program was closed): it goes on the next time.</summary>
    public bool Stopped { get; init; }
    /// <summary>It went on by itself when a drive was plugged in.</summary>
    public bool ByItself { get; init; }
    public bool Any => Folders + Covers + Tags + Files > 0;
}

// Bringing over what the old app (LoveMyShelf) keeps, for those who press the button. Its records and files are only ever
// read. Everything goes on behind, on one thread of the lowest kind, and rests while a video plays; what is there is written
// in portions, each whole, so wherever it stops all that came in is sound, and the next time goes on from there.
public sealed partial class Catalog {
    IReadOnlyList<string> oldRoots = [];
    volatile bool oldRunning, oldRan, oldStopped;
    volatile string oldWaiting = "";
    UiSignal? oldSignal;
    readonly Lock oldGate = new();

    /// <summary>Where the old app keeps its records on this computer. Looked for only by the program in its own place; a
    /// check, and a program started with --data, has only what it was given.</summary>
    internal Func<IReadOnlyList<string>> FindOldApp { get; set; } = () => [];

    /// <summary>The old app was used on this computer (its records are there).</summary>
    public bool OldAppThere => oldRoots.Count > 0;
    /// <summary>Where its records are (known from a moment after the first screen on).</summary>
    internal IReadOnlyList<string> OldAppRoots => oldRoots;
    /// <summary>The button was pressed in this library, now or at another time.</summary>
    public bool OldAppRan => oldRan;
    public bool OldAppRunning => oldRunning;
    /// <summary>It was stopped before the end: pressing the button goes on from there.</summary>
    public bool OldAppStopped => oldStopped && !oldRunning;
    /// <summary>It can be pressed: the old app's records are there, and this library can be written to.</summary>
    public bool OldAppCan => OldAppThere && canWrite;
    /// <summary>Something of the old app's is on a drive that was not there: it comes in by itself when the drive does.</summary>
    public bool OldAppWaits => oldWaiting.Length > 0;
    /// <summary>The few seconds of thumbnails that came over are being made, or wait for their drive.</summary>
    public bool OldClipsRunning => Volatile.Read(ref oldClips) != 0;
    /// <summary>How much is here of what came over.</summary>
    public Task<(int Covers, int Files, int Tags, int Folders)> CountOldApp() => library.CountOldApp();
    /// <summary>What bringing over did the last time in this run of the program; null: it did not run.</summary>
    public OldAppReport? OldAppLast { get; private set; }
    /// <summary>Whether it is there, runs, or is done changed. On the screen thread.</summary>
    public event Action? OldAppChanged;
    /// <summary>It ended. On the screen thread.</summary>
    public event Action<OldAppReport>? OldAppEnded;

    // Asked once, after the first screen: is there anything of the old app here? For somebody who has nothing of it that is
    // all that ever happens.
    internal void StartOldApp() {
        try {
            oldSignal = new UiSignal(() => OldAppChanged?.Invoke());
            var (state, waiting, _, folders) = library.LoadOldAppState().GetAwaiter().GetResult();
            oldRan = state.Length > 0;
            oldWaiting = waiting;
            oldStopped = state == "stopped";
            oldFolders = folders;
            oldRoots = FindOldApp();
            if (OldAppThere || oldRan) oldSignal.Raise();
            // Cut short the last time (the program was closed): it goes on by itself, as it was asked for.
            if (canWrite && OldAppThere && state == "running") _ = BringOldApp();
            else if (oldRan) {
                // (Plugged in while the program was closed.)
                OldAppDrivesCame(drives);
                ResumeOldClips();
            }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    // A drive was plugged in: what waited for it comes in now (only for somebody who asked once).
    void OldAppDrivesCame(IReadOnlyCollection<MountedVolume> came) {
        if (!oldRan || oldRunning || !OldAppThere || oldWaiting.Length == 0 || closed) return;
        var waits = oldWaiting.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (came.Any(d => waits.Contains(d.Serial.ToString(CultureInfo.InvariantCulture)) || waits.Contains(d.Letter + ":", StringComparer.OrdinalIgnoreCase))) _ = BringOldApp(byItself: true);
    }

    /// <summary>
    /// Brings everything over: the folders of the old app's list, its covers as thumbnails, its cover files for the column at
    /// the left of the large view, its tags and the shape of the cells. What came in before does not come again, nor what
    /// was taken away here since. Ends when all of it is in (the few seconds that move are made after that, behind).
    /// </summary>
    public Task<OldAppReport?> BringOldApp(bool byItself = false) {
        lock (oldGate) {
            if (!canWrite || closed || oldRunning || !OldAppThere) return Task.FromResult<OldAppReport?>(null);
            oldRunning = true;
        }
        oldRan = true;
        oldSignal?.Raise();
        var job = Jobs.Start(JobKind2.Make, OldAppTexts.Job.Now, doing: OldAppTexts.Doing.Now);
        var done = new TaskCompletionSource<OldAppReport?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // A thread of its own, of the lowest kind: Windows gives its work and its reading the last place of all.
        var thread = new Thread(() => {
            using var quiet = new WorkBehind();
            OldAppReport? report = null;
            OldBringing? bringing = null;
            void Note(string state) {
                oldStopped = state == "stopped";
                try { library.SetOldAppState(state, bringing?.Waiting).GetAwaiter().GetResult(); }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            try {
                library.SetOldAppState("running").GetAwaiter().GetResult();
                bringing = new OldBringing(this, job, byItself);
                bringing.Run();
                report = bringing.Report();
                Note("done");
                job.Done(OldAppTexts.JobDone.Format(report.Covers));
            } catch (OperationCanceledException) {
                report = bringing?.Report() is { } so ? so with { Stopped = true } : null;
                // (Closed: it goes on at the next start. Stopped by the person: when the button is pressed again.)
                if (!closed) Note("stopped");
                job.Cancelled();
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                report = bringing?.Report() is { } so ? so with { Stopped = true } : new OldAppReport { Stopped = true };
                if (!closed) Note("stopped");
                job.Failed(problem.Message);
            } finally {
                oldWaiting = bringing?.Waiting ?? oldWaiting;
                OldAppLast = report;
                oldRunning = false;
                oldSignal?.Raise();
                done.TrySetResult(report);
                if (report != null && !closed) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!closed) OldAppEnded?.Invoke(report); });
                if (!closed) ResumeOldClips();
            }
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "GanJik old app" };
        thread.Start();
        return done.Task;
    }

    // ----- what comes in besides -----

    // The shape of the grid's cells, unless the person has chosen one here.
    void TakeOldShape(string shape) {
        if (closed || AppState.Settings.Stored(AppSettings.TileShape.Key) != null) return;
        AppState.Change(AppSettings.TileShape, shape == "1:1" ? AppSettings.Shape11 : shape == "3:4" ? AppSettings.Shape34 : AppSettings.Shape916);
    }

    // The folders of the old app's list that came in, and when: there a file named "photo_편집.jpg" beside a photo was made by
    // the old app (its [Save as new file]), and is tied to it.
    volatile IReadOnlyList<(StoredPath Place, long Utc)> oldFolders = [];

    bool OldAppMade(StoredPath folder, FileEntry file) {
        foreach (var (place, utc) in oldFolders)
            if (folder.IsUnder(place) && file.CreatedFt > 0 && DateTimeOffset.FromFileTime(file.CreatedFt).ToUnixTimeMilliseconds() <= utc) return true;
        return false;
    }

    // ----- the few seconds that move -----

    int oldClips;   // 1 while they are being made

    // Made one after another behind (the way every thumbnail's are), where the original is there and its drive awake: the
    // others when it is. No drive is woken for it. Kept in the records, so the rest is made the next time.
    internal void ResumeOldClips() {
        if (!canWrite || closed || clips == null || Interlocked.Exchange(ref oldClips, 1) != 0) return;
        _ = Task.Run(async () => {
            JobRegistry.Handle? job = null;
            var marks = new List<(long Id, OldClip How)>();
            try {
                await GiveOldGifParts().ConfigureAwait(false);
                var rows = (await library.LoadOldApp().ConfigureAwait(false)).Covers.Where(r => r.Clip is OldClip.Wanted or OldClip.Again && r.CoverId != 0 && r.State == OldCoverState.Whole).ToList();
                var waiting = rows.Select(r => r.CoverId).ToList();
                // (Made once more from its GIF's part: it has its few seconds from the scene already.)
                var again = rows.Where(r => r.Clip == OldClip.Again).Select(r => r.CoverId).ToHashSet();
                int made = 0, all = waiting.Count;
                while (waiting.Count > 0 && !closed && !oldRunning) {
                    long next = 0;
                    foreach (long id in waiting)
                        if (model.Cover(id) is not { } c || OriginalOf(c) is { } path && Awake(path)) { next = id; break; }
                    if (next == 0) {
                        // Nothing can be made now: looked at again in a while (only what is in memory is asked).
                        job?.Done();
                        job = null;
                        await Flush(marks).ConfigureAwait(false);
                        await Task.Delay(OldClipWaitMs, sweepStop.Token).ConfigureAwait(false);
                        continue;
                    }
                    waiting.Remove(next);
                    var cover = model.Cover(next);
                    // (Once more only while its part is still the GIF's: the person may have chosen another since, which made its own.)
                    bool redo = again.Contains(next) && cover is { ClipFromMs: not null };
                    if (cover is not { SceneMs: not null, TrashedUtc: 0 } || cover.HasClip && !redo || !cover.Drawings.IsEmpty || OldClipWanted(next)) { marks.Add((next, OldClip.Done)); continue; }
                    job ??= Jobs.Start(JobKind2.Make, OldAppTexts.ClipJob.Now, doing: FolderTexts.DoingClip.Now);
                    job.Report(made / (double)Math.Max(1, all), OldAppTexts.JobClips.Format(made + 1, all));
                    var answer = await OneOldClip(cover, job).ConfigureAwait(false);
                    if (closed) break;
                    made++;
                    // (Stopped: the person does not want them now; they are left for the next start.)
                    if (answer == ClipAnswer.Stopped && job.Stop.IsCancellationRequested) { job.Cancelled(); job = null; break; }
                    marks.Add((next, answer == ClipAnswer.Made ? OldClip.Done : answer == ClipAnswer.Stopped ? OldClip.Wanted : OldClip.GivenUp));
                    if (marks.Count >= 20) await Flush(marks).ConfigureAwait(false);
                }
                await Flush(marks).ConfigureAwait(false);
                job?.Done();
                job = null;
            } catch (OperationCanceledException) { }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) { ErrorLog.Quiet(problem); }
            finally {
                job?.Cancelled();
                Interlocked.Exchange(ref oldClips, 0);
            }
        });

        async Task Flush(List<(long Id, OldClip How)> marks) {
            foreach (var group in marks.Where(m => m.How != OldClip.Wanted).GroupBy(m => m.How)) await library.MarkOldCovers(group.Select(m => m.Id).ToList(), clip: group.Key).ConfigureAwait(false);
            marks.Clear();
        }
    }

    // ----- the part a GIF cover moved in -----

    bool gifPartsLooked;   // in this run (the records say it for the next ones)

    // Thumbnails that came in before the GIF's part was taken over get it now, once, but only those the person has not touched
    // since. The part is read from the old record's own text kept with what came in; the old app's folder is not looked at. Their
    // few seconds are made once more behind, one after another like the rest, and no drive is woken for it.
    async Task GiveOldGifParts() {
        if (gifPartsLooked) return;
        gifPartsLooked = true;
        if (await library.OldGifPartsLooked().ConfigureAwait(false)) return;
        int usual = AppSettings.ClipSeconds.Clamp(AppState.Settings.Get(AppSettings.ClipSeconds));
        foreach (var (coverId, clip, xml) in await library.LoadOldGifRows().ConfigureAwait(false)) {
            if (closed) return;
            if (clip == OldClip.None || model.Cover(coverId) is not { } cover || OldAppReader.CoverOfText(xml) is not { } old) continue;
            double? scene = OldBringing.SceneOf(old);
            if (!AsItCameIn(cover, old, scene, usual) || old.GifPart(scene) is not { } part) continue;
            if (!await library.GiveOldGifPart(cover.Id, cover.Revision, cover.HasClip, cover.ClipMs, part.FromMs, part.LengthMs).ConfigureAwait(false)) continue;
            Swap(m => m.Cover(coverId) is { } now && now.Revision == cover.Revision && now.ClipFromMs == null ? m.WithCover(now with { ClipFromMs = part.FromMs, ClipMs = part.LengthMs }) : m);
        }
        await library.NoteOldGifPartsLooked().ConfigureAwait(false);
    }

    // Untouched since it came in: no part chosen, not in the recycle bin, nothing drawn, no spots, made from a scene of a video
    // (not from a picture made outside), and at the very scene the old record says. Its picture the one it came in with (revision
    // 1), or the whole picture that took the place of the small one it came in with (revision 2: the only way to it that is not
    // the person's) with the record's cut, turn and five adjustments and nothing more. Its few seconds not made yet, or as long as
    // the settings say, or reaching the video's end: one of another length may be the person's own [Moving length…], so it is
    // left alone (so is every one when the setting was changed since they were made).
    bool AsItCameIn(CoverRecord cover, OldAppCover old, double? scene, int usual) {
        if (cover.ClipFromMs != null || cover.TrashedUtc != 0 || cover.IsOutside || !cover.Drawings.IsEmpty || !cover.Spots.IsEmpty || old.Drawings.Length > 0) return false;
        if (scene is not { } at || cover.SceneMs != at) return false;
        if (cover.Revision == 2) {
            var (a, b) = (cover.Adjust, old.Adjust);
            if (cover.Crop != old.Crop || cover.Rotation != old.Rotation || a.HasMore
                || (a.Brightness, a.Contrast, a.Saturation, a.Temperature, a.Sharpness) != (b.Brightness, b.Contrast, b.Saturation, b.Temperature, b.Sharpness)) return false;
        } else if (cover.Revision != 1) return false;
        if (!cover.HasClip || AppSettings.ClipSeconds.Clamp((int)Math.Round(cover.ClipMs / 1000.0)) == usual) return true;
        long whole = model.Item(cover.ItemId)?.DurationMs ?? 0;
        return cover.ClipMs > 0 && whole > 0 && at + cover.ClipMs >= whole - 100;
    }

    /// <summary>How long is waited before it is looked at again whether a drive is awake.</summary>
    internal int OldClipWaitMs { get; set; } = 20000;
    bool OldClipWanted(long coverId) { lock (wantsGate) return wants.ContainsKey(coverId); }

    async Task<ClipAnswer> OneOldClip(CoverRecord cover, JobRegistry.Handle job) {
        // A GIF cover's part is as long as it is, as a part the person chose; the others from the scene for as long as the
        // settings say.
        double seconds = cover.ClipFromMs != null && cover.ClipMs > 0 ? cover.ClipMs / 1000.0 : AppSettings.ClipSeconds.Clamp(AppState.Settings.Get(AppSettings.ClipSeconds));
        long number;
        lock (wantsGate) wants[cover.Id] = (seconds, number = ++wantNumber);
        try { return (await MakeClip(cover.Id, seconds, number, null, job).ConfigureAwait(false)).Item1; }
        catch (OperationCanceledException) { return ClipAnswer.Stopped; }
        catch (Exception problem) { ErrorLog.Quiet(problem); return ClipAnswer.Failed; }
        finally { lock (wantsGate) if (wants.TryGetValue(cover.Id, out var now) && now.Number == number) wants.Remove(cover.Id); }
    }
}
