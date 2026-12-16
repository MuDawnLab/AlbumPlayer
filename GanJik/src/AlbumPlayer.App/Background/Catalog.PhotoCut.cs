using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Background;

/// <summary>How cutting the original of a photo went: why it was not cut (null: it was), and how many pixels more were kept at an
/// edge than the box had (a JPG's blocks; 0 for none).</summary>
public sealed record PhotoCutOutcome(string? Why, int Widened = 0) {
    public bool Done => Why == null;
}

// The original of a photo cut to a box, in place. Nobody is asked; the old photo goes to the Recycle Bin and can be
// put back from there (Ctrl+Z, [Undo]).
//
// The order, so that no photo is ever lost:
// 1. While it is worked on, the original is held (Guard): moving, renaming, deleting it in the program, and making a thumbnail of it,
//    wait for it, saying why.
// 2. It is read whole, and looked at again: it must be the very file that was read. The cut is made in memory (PhotoCutter), read
//    back whole as a picture of the size it should be, and written to the program's own work folder under the original's name, on
//    the disk (flushed), then read back byte by byte. It gets the original's dates and read-only mark.
// 3. Any large view showing the photo lets go of it (the player keeps the file open while it shows it).
// 4. It goes into the file queue as a copy onto the original's place, [Replace] for the very file that was read (its size and time),
//    read back after the copy: the queue writes it beside the original under a hidden name, compares it, sends the old one to the
//    Recycle Bin, gives the new one the name, and writes all of it down in its journal as it goes (TransferEngine: PutInPlace,
//    ReplacedButNotNamed, Recover). Where there is no Recycle Bin the old one is not sent there, nothing changes, and it says so.
//    The record of the photo, with its thumbnails and tags, stays with the new file in the same step (LibraryStore.FixRecords and
//    JobOptions.Cropped), and the thumbnails' cuts and spots are moved onto the new picture.
// 5. The views open it again; its tiles, its place on its drive's list and its fingerprint for similar photos are read anew (a new
//    size makes new keys). The work folder's copy goes.
// A stop in between: the queue's journal brings it to an end at the next start (the batch is gone on with at once), and the work
// folder's copies nothing waits for any more go.
public sealed partial class Catalog {
    const string CutFolderName = "cut-original";

    // Originals being cut now, by their path: where the old file went in the Recycle Bin ("" until it went).
    readonly ConcurrentDictionary<string, string> cutBins = new(StringComparer.OrdinalIgnoreCase);
    // Cuts waiting for their batch to stop running (done, stopped, or paused), by the batch's number.
    readonly ConcurrentDictionary<long, (Batch Batch, TaskCompletionSource<Batch> Ended)> cutWaits = new();
    readonly Lock undoGate = new();
    CutDone? lastCut;

    // The last cut of this run that can be put back: the photo, what was cut, where the old one is in the bin, and both files as they were.
    sealed record CutDone(string Path, PhotoCrop Crop, string Binned, FileStamp Old, FileStamp New);
    sealed record PreparedCut(string Temp, FileStamp Before, PhotoCrop Crop, int Widened);

    string CutFolder => Path.Combine(paths.WorkDir, CutFolderName);

    /// <summary>Cuts the original of this photo to the box, in place. Behind; the task ends when it is over.</summary>
    public Task<PhotoCutOutcome> CutOriginal(string path, DrawnArea box, FileFacts? seen = null) => Task.Run(async () => {
        if (!canWrite || closed || files is not { } engine) return new PhotoCutOutcome(PhotoCutTexts.Failed.Now);
        var kind = PhotoCut.KindOf(path);
        if (kind == PhotoCut.Kind.None) return new PhotoCutOutcome(PhotoCutTexts.NotThisKind.Format(Path.GetExtension(path).TrimStart('.').ToUpperInvariant()));
        if (Guard.Holds(path)) return new PhotoCutOutcome(PhotoCutTexts.Busy.Now);
        // (A batch the queue is sending would come first, and the view would wait with nothing on it meanwhile.)
        if (engine.Batches.Any(b => b.State is BatchState.Waiting or BatchState.Running)) return new PhotoCutOutcome(PhotoCutTexts.QueueBusy.Now);
        using var hold = Guard.Take(path, 0, PhotoCutTexts.Working.Now);
        using var marked = MarkCutting(path);
        var ready = PrepareCut(path, kind, box, out string? why, seen);
        if (ready == null) return new PhotoCutOutcome(why ?? PhotoCutTexts.Failed.Now);
        var (letGo, viewers) = await LetGoInViewers(path, PhotoCutTexts.Working.Now).ConfigureAwait(false);
        try {
            if (!letGo) { DeleteCutFolder(Path.GetDirectoryName(ready.Temp)); return new PhotoCutOutcome(PhotoCutTexts.Unsaved.Now); }
            cutBins[path] = "";
            var queued = await engine.Enqueue(new TransferRequest {
                Items = [new TransferItem { From = ready.Temp, TargetFolder = PathText.Parent(path) ?? "", Decided = ConflictChoice.Replace, SeenSize = ready.Before.Size, SeenModifiedFt = ready.Before.ModifiedFt, SeenFileId = ready.Before.FileId }],
                Copy = true, Verify = true, Title = PhotoCutTexts.Job.Format(PathText.NameOf(path)), Cropped = ready.Crop,
            }).ConfigureAwait(false);
            if (queued.Batch is not { } batch) {
                DeleteCutFolder(Path.GetDirectoryName(ready.Temp));
                return new PhotoCutOutcome(queued.Rejected.Count > 0 ? queued.Rejected[0] : PhotoCutTexts.Failed.Now);
            }
            var ended = await Ended(batch).ConfigureAwait(false);
            var file = ended.Files[0];
            if (file.Outcome != FileOutcome.Copied) {
                // (Paused in the list of work: the view has its photo back; the batch goes on or stops as the person says there.)
                string reason = file.Why is { Length: > 0 } said ? said : ended.State == BatchState.Paused ? PhotoCutTexts.Paused.Now : "";
                return new PhotoCutOutcome(reason.Length > 0 ? ReplaceTexts.Failed.Now + " · " + reason : ReplaceTexts.Failed.Now);
            }
            string binned = cutBins.TryGetValue(path, out string? where) ? where : "";
            if (file.Arrived is not { } destination || file.ArrivalStamp is not { } expected)
                return new PhotoCutOutcome(ReplaceTexts.CheckArrival.Format(path));
            if (!string.Equals(destination, path, StringComparison.Ordinal))
                return new PhotoCutOutcome(ReplaceTexts.OtherName.Format(destination));
            if (FileIdentity.Of(path) is not { IsFolder: false } now || !now.Matches(expected))
                return new PhotoCutOutcome(ReplaceTexts.CheckArrival.Format(path));
            if (binned.Length > 0) lock (undoGate) lastCut = new CutDone(path, ready.Crop, binned, ready.Before, now);
            foreach (var viewer in viewers) viewer.Engine?.FileReplaced(path, path, null, now.Facts);
            return new PhotoCutOutcome(null, ready.Widened);
        } finally {
            cutBins.TryRemove(path, out _);
            TakeBackInViewers(viewers);
        }
    });

    // Steps 1 and 2: the cut, made and written to the work folder. Null, with why, when it can't be (nothing is left behind then).
    PreparedCut? PrepareCut(string path, PhotoCut.Kind kind, DrawnArea box, out string? why, FileFacts? seen) {
        using var behind = BehindThreads.Enter();
        why = null;
        if (FileIdentity.Of(path) is not { IsFolder: false } before) { why = FileTexts.NotThere.Now; return null; }
        if (seen is { } expected && !before.Matches(expected)) { why = PhotoCutTexts.ChangedMeanwhile.Now; return null; }
        if (before.Size > int.MaxValue / 2) { why = PhotoCutTexts.TooBig.Now; return null; }
        byte[] bytes;
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); why = PhotoCutTexts.Unreadable.Now; return null; }
        if (FileIdentity.Of(path) is not { } read || !read.Matches(before) || bytes.Length != before.Size) {
            why = PhotoCutTexts.ChangedMeanwhile.Now;
            return null;
        }
        var look = PhotoCutter.Look(bytes, kind, out var cannot);
        if (look == null) { why = (cannot ?? PhotoCutTexts.Unreadable).Now; return null; }
        // The whole picture is in memory once while it is cut and once while it is read back: not with less than twice that free.
        long free = FreeMemory.Bytes(), need = (long)look.StoredWidth * look.StoredHeight * 4 + bytes.Length * 3L;
        if (free > 0 && need > free / 2) { why = PhotoCutTexts.TooBig.Now; return null; }
        double turn = CoverPlan.NormalTurn(box.Turn);
        if (Math.Abs(turn - Math.Round(turn / 90) * 90) > 0.05) { why = PhotoCutTexts.Slanted.Now; return null; }
        if (PhotoCut.Upright(look.UprightWidth, look.UprightHeight, box.Crop, box.Turn) is not { } upright) { why = PhotoCutTexts.NoBox.Now; return null; }
        var stored = PhotoCut.ToStored(upright, look.StoredWidth, look.StoredHeight, look.Orientation);
        if (kind == PhotoCut.Kind.Jpeg) stored = PhotoCut.OnBlocks(stored, look.BlockWidth, look.BlockHeight);
        if (stored.X == 0 && stored.Y == 0 && stored.Width == look.StoredWidth && stored.Height == look.StoredHeight) { why = PhotoCutTexts.Whole.Now; return null; }
        var real = PhotoCut.ToUpright(stored, look.StoredWidth, look.StoredHeight, look.Orientation);
        int widened = Math.Max(Math.Max(upright.X - real.X, upright.Y - real.Y), Math.Max(real.Right - upright.Right, real.Bottom - upright.Bottom));
        var made = PhotoCutter.Cut(bytes, look, stored, out cannot);
        if (made == null) { why = (cannot ?? PhotoCutTexts.Failed).Now; return null; }
        if (!PhotoCutter.ReadsBack(made, stored.Width, stored.Height)) { why = PhotoCutTexts.BadCut.Now; return null; }
        // Under the original's name, in a folder of its own: the queue gives a file the name it has.
        string folder = Path.Combine(CutFolder, Guid.NewGuid().ToString("N")[..10]), temp = Path.Combine(folder, PathText.NameOf(path));
        try {
            Directory.CreateDirectory(folder);
            // What the copy is of, first: the folder is let go only while the photo's place holds the old photo as it was, or the cut one.
            File.WriteAllLines(Path.Combine(folder, CutNoteName), [path, before.Size.ToString(CultureInfo.InvariantCulture), before.ModifiedFt.ToString(CultureInfo.InvariantCulture)]);
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                output.Write(made);
                output.Flush(true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(made)) { DeleteCutFolder(folder); why = PhotoCutTexts.BadCut.Now; return null; }
            // The original's dates (a new size tells it from the old one everywhere a file is known by its size and time; were the size
            // the same, the time is two seconds on, which every drive keeps), and its read-only and hidden marks.
            long modified = before.ModifiedFt + (made.Length == before.Size ? 20_000_000 : 0);
            File.SetCreationTimeUtc(temp, DateTime.FromFileTimeUtc(before.CreatedFt));
            File.SetLastWriteTimeUtc(temp, DateTime.FromFileTimeUtc(modified));
            const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden;
            var marks = (FileAttributes)before.Attributes & Kept;
            if (marks != 0) File.SetAttributes(temp, File.GetAttributes(temp) | marks);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) {
            ErrorLog.Quiet(problem);
            DeleteCutFolder(folder);
            why = PhotoCutTexts.Failed.Now;
            return null;
        }
        return new PreparedCut(temp, before, new PhotoCrop(real.X, real.Y, real.Width, real.Height, look.UprightWidth, look.UprightHeight), widened);
    }

    /// <summary>Whether Ctrl+Z can put this photo back as it was before its last cut (in this run, while the old one is in the bin).</summary>
    public bool CanUndoCut(string path) { lock (undoGate) return lastCut is { } c && PathText.Same(c.Path, path); }

    /// <summary>
    /// The last cut of this photo is put back: the cut one goes to the Recycle Bin, the old one comes out of it to its place, and the
    /// record takes it again, its thumbnails' cuts moved back. Not when either file has changed since. Behind; says how it went.
    /// </summary>
    public Task<(bool Done, string Words)> UndoCut(string path) => Task.Run(async () => {
        CutDone? cut;
        lock (undoGate) cut = lastCut is { } c && PathText.Same(c.Path, path) ? c : null;
        if (cut == null || !canWrite || closed) return (false, PhotoCutTexts.UndoNothing.Now);
        if (Guard.Holds(path)) return (false, PhotoCutTexts.Busy.Now);
        using var hold = Guard.Take(path, 0, PhotoCutTexts.Undo.Now);
        using var marked = MarkCutting(path);
        void Forget() { lock (undoGate) if (ReferenceEquals(lastCut, cut)) lastCut = null; }
        if (FileIdentity.Of(path) is not { } now || !now.Matches(cut.New)) {
            Forget();
            return (false, PhotoCutTexts.UndoChanged.Now);
        }
        if (FileIdentity.Of(cut.Binned) is not { } old || !old.Matches(cut.Old)) {
            Forget();
            return (false, PhotoCutTexts.UndoGone.Now);
        }
        var (letGo, viewers) = await LetGoInViewers(path, PhotoCutTexts.Undo.Now).ConfigureAwait(false);
        try {
            if (!letGo) return (false, PhotoCutTexts.Unsaved.Now);
            string cutBinned;
            try { cutBinned = SendToBin(path, now); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or COMException) {
                // Nothing has changed.
                ErrorLog.Quiet(problem);
                return (false, problem.Message);
            }
            try { FileIdentity.RenameChecked(cut.Binned, path, old); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(problem);
                // The place is not left empty: the cut one comes back out of the bin.
                try {
                    if (cutBinned.Length == 0) throw new IOException("not told where it went");
                    FileIdentity.RenameChecked(cutBinned, path, now);
                    DropBinNote(cutBinned);
                } catch (Exception worse) when (worse is IOException or UnauthorizedAccessException) {
                    ErrorLog.Quiet(worse);
                    Forget();
                    return (false, PhotoCutTexts.UndoHalf.Now);
                }
                return (false, PhotoCutTexts.UndoGone.Now);
            }
            DropBinNote(cut.Binned);
            Forget();
            foreach (var viewer in viewers) viewer.Engine?.FileReplaced(path, path, null, cut.Old.Facts);
            if (FileIdentity.Of(path) is { } back && model.Volumes.TryStore(path, out var place) && model.ItemAt(place) is { } item) {
                var facts = new FileFacts(back.Size, back.ModifiedFt, back.CreatedFt, FileIdentity.IdsTrusted(path) ? back.FileId : 0);
                try {
                    if (await library.UncutRecords(item.Id, place, cut.Crop, facts).ConfigureAwait(false) is { } kept)
                        ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = [kept] });
                    await CoversAgain(item.Id).ConfigureAwait(false);
                } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
            }
            ((IFileWorkHost)this).FilesChanged([PathText.Parent(path) ?? path]);
            return (true, PhotoCutTexts.Undone.Now);
        } finally { TakeBackInViewers(viewers); }
    });

    // Photos whose original is being cut, or put back as it was, right now (by the path as it really is, with how many
    // times): from the moment the work holds the photo until its records are written. A thumbnail's picture made from it
    // meanwhile might be of the other file than the cut its record names.
    readonly ConcurrentDictionary<string, int> cutting = new(StringComparer.OrdinalIgnoreCase);

    sealed class CuttingMark(ConcurrentDictionary<string, int> marks, string real) : IDisposable {
        int done;
        public void Dispose() {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            if (marks.AddOrUpdate(real, 0, (_, n) => n - 1) <= 0) marks.TryRemove(new KeyValuePair<string, int>(real, 0));
        }
    }

    IDisposable MarkCutting(string path) {
        string real = Volumes.RealPath(path);
        cutting.AddOrUpdate(real, 1, (_, n) => n + 1);
        return new CuttingMark(cutting, real);
    }

    /// <summary>Is the original of this photo being cut, or put back as it was, right now? (Behind: it may ask Windows what a letter
    /// stands for.)</summary>
    bool BeingCut(string path) {
        if (cutting.ContainsKey(Volumes.RealPath(path))) return true;
        // (A cut gone on with after a restart holds nothing here: its batch in the queue tells. A cut's batch has its one photo.)
        if (files is not { } engine || !model.Volumes.TryStore(path, out var place)) return false;
        return engine.Batches.Any(b => b.Active && b.Files is [{ CutsOriginal: true } cut] && cut.TargetFolder.Child(cut.Name).Equals(place));
    }

    // The note Windows keeps beside a file in the Recycle Bin ($I…, with $R… the file itself) goes when the file was taken out.
    static void DropBinNote(string binned) {
        try {
            string name = Path.GetFileName(binned), folder = Path.GetDirectoryName(binned) ?? "";
            if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) || folder.Length == 0) return;
            string note = Path.Combine(folder, "$I" + name[2..]);
            if (File.Exists(note)) File.Delete(note);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    // Every large view that shows this file lets it go (the player keeps it open). False: one of them has subtitle
    // changes not saved. (The same file shown through another drive letter, a substituted or network one, or its real
    // path, is the same file. The paths are compared here, behind: asking Windows what a letter stands for is not the
    // screen's work.)
    async Task<(bool Ok, List<ViewerWindow> Viewers)> LetGoInViewers(string path, string saying) {
        var shown = await Dispatcher.UIThread.InvokeAsync(() =>
            ViewerWindows.Open_.Where(w => w.Engine != null && w.Status.Item?.Path != null).Select(w => (Viewer: w, Path: w.Status.Item!.Path)).ToList());
        string real = Volumes.RealPath(path);
        var viewers = shown.Where(s => PathText.Same(s.Path, path) || PathText.Same(Volumes.RealPath(s.Path), real)).Select(s => s.Viewer).ToList();
        var held = new List<ViewerWindow>();
        foreach (var viewer in viewers)
            if (viewer.Engine is { } engine) {
                held.Add(viewer);
                var answer = engine.LetGoOfFile(saying);
                if (await Task.WhenAny(answer, Task.Delay(5000)).ConfigureAwait(false) == answer && !answer.Result) return (false, held);
            }
        return (true, held);
    }

    static void TakeBackInViewers(List<ViewerWindow> viewers) {
        if (viewers.Count > 0) Dispatcher.UIThread.Post(() => { foreach (var viewer in viewers) viewer.Engine?.TakeFileBack(); });
    }

    // Ends when the batch has stopped running: done, stopped, or paused in the list of work.
    Task<Batch> Ended(Batch batch) {
        var ended = new TaskCompletionSource<Batch>(TaskCreationOptions.RunContinuationsAsynchronously);
        cutWaits[batch.Id] = (batch, ended);
        if (batch.State is not (BatchState.Waiting or BatchState.Running) && cutWaits.TryRemove(batch.Id, out _)) ended.TrySetResult(batch);
        return ended.Task;
    }

    // Told on the screen thread whenever the queue changed: cuts whose batch stopped running hear of it, and a batch of cuts that has
    // ended has its copies in the work folder taken away and its photos' thumbnails read again (also one gone on with after a restart).
    void CutsAfterFileWork() {
        foreach (var (id, wait) in cutWaits)
            if (wait.Batch.State is not (BatchState.Waiting or BatchState.Running) && cutWaits.TryRemove(id, out _)) wait.Ended.TrySetResult(wait.Batch);
    }

    void CutBatchEnded(Batch batch) {
        var cuts = batch.Files.Where(f => f.CutsOriginal).ToList();
        if (cuts.Count == 0) return;
        var volumes = model.Volumes;
        var sources = cuts.Select(f => volumes.FullPath(f.Source)).ToList();
        var places = cuts.Where(f => f.Outcome is FileOutcome.Copied or FileOutcome.Moved).Select(f => f.TargetFolder.Child(f.Name)).ToList();
        _ = Task.Run(async () => {
            // (A hidden folder beside a file is let go by the work that made it, or at the next start: an undone batch may leave its file there.)
            foreach (string? source in sources) if (source != null && PathText.IsUnder(source, CutFolder)) DeleteCutFolder(Path.GetDirectoryName(source));
            foreach (var place in places)
                if (model.ItemAt(place) is { } item)
                    try { await CoversAgain(item.Id).ConfigureAwait(false); }
                    catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        });
    }

    // The thumbnails of one original as they are kept now (their cuts were moved onto the cut photo, or back).
    async Task CoversAgain(long itemId) {
        var covers = await library.CoversOf(itemId).ConfigureAwait(false);
        if (covers.Count > 0) Swap(m => m.WithCovers(covers));
    }

    // At the start, once the queue has looked at what the last run left: a cut that was under way is gone on with at once (the person
    // asked for it, and its old photo may be in the bin already), and copies in the work folder that no batch waits for any more go.
    void CutsAfterRecover() {
        if (files is not { } engine) return;
        var batches = engine.Batches;
        foreach (var batch in batches)
            if (batch.State == BatchState.Paused && batch.Files.Any(f => f.CutsOriginal)) engine.Resume(batch);
        // A cut brought to its end right then: the records moved its thumbnails' cuts onto the cut photo, and memory takes
        // them anew, or [Edit thumbnail] would open on the old cut and saving it would write that over the right one.
        if (engine.CutsEndedAtStart is { Count: > 0 } ended)
            _ = Task.Run(async () => {
                foreach (var place in ended)
                    if (model.ItemAt(place) is { } item)
                        try { await CoversAgain(item.Id).ConfigureAwait(false); }
                        catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
            });
        try {
            var volumes = model.Volumes;
            var waiting = batches.Where(b => b.Active).SelectMany(b => b.Files).Where(f => f.CutsOriginal)
                .Select(f => volumes.FullPath(f.Source)).Where(p => p != null).Select(p => Path.GetDirectoryName(p!)).ToList();
            // (Hidden folders beside files, of a new file that was to take its original's place: Catalog.Replace.cs. Behind: a drive
            // may be asleep.)
            _ = Task.Run(() => SideFoldersAfterRecover(waiting));
            if (!Directory.Exists(CutFolder)) return;
            foreach (string folder in Directory.EnumerateDirectories(CutFolder))
                if (!waiting.Any(w => w != null && PathText.Same(w, folder))) DeleteCutFolder(folder);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    // A folder of the work folder's cuts, with what is in it (only ever one copy made here). Never anything outside it.
    // And only while the photo's place holds the old photo as it was (nothing was cut) or a file as big as the copy (the
    // cut one is there): were the place empty or another file, the copy here might be the only cut photo, and it stays. A
    // folder without its note (an earlier build's, or one whose note could not be written) goes only when it is empty. A
    // hidden folder of the program's beside a file (Catalog.Replace.cs) goes by the same rule, and also while its file is
    // still to be given back to where it came from (then it stays, and is looked at again at the next start).
    void DeleteCutFolder(string? folder) {
        if (string.IsNullOrEmpty(folder)) return;
        bool side = IsSideFolder(folder);
        if (!side && (!PathText.IsUnder(folder, CutFolder) || PathText.Same(folder, CutFolder))) return;
        try {
            if (!Directory.Exists(folder)) { if (side) ForgetSideFolder(folder); return; }
            if (!CopiesNeededNoMore(folder)) { ErrorLog.Note("Cutting an original", "a copy in the work folder was kept: its photo's place does not hold it"); return; }
            foreach (string file in Directory.EnumerateFiles(folder)) {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            Directory.Delete(folder);
            if (side) ForgetSideFolder(folder);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    const string CutNoteName = "cut-of.txt";

    static bool CopiesNeededNoMore(string folder) {
        string note = Path.Combine(folder, CutNoteName);
        var copies = Directory.EnumerateFiles(folder).Where(f => !PathText.Same(f, note)).ToList();
        if (copies.Count == 0) return true;
        if (!File.Exists(note)) return false;
        string[] lines = File.ReadAllLines(note);
        if (lines.Length < 3 || !long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out long oldSize) ||
            !long.TryParse(lines[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long oldTime)) return false;
        if (FileIdentity.Of(lines[0]) is not { IsFolder: false } there) return false;
        // (A new file beside its original, which is as it was: it did not take the place, and goes back where it came from first.)
        if (there.Size == oldSize && there.ModifiedFt == oldTime) return lines.Length < 4;
        return copies.All(copy => new FileInfo(copy).Length == there.Size);
    }
}
