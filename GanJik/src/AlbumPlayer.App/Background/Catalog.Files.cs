using System.Collections.Concurrent;
using System.IO;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Background;

// File work as the windows see it: the queue of moves and copies, renaming, the Recycle Bin, finding originals
// again. The engine (AlbumPlayer.Files) does the work on threads of its own; this part is what it needs from the rest of
// the program, and what the screen asks of it. Nothing here is waited for by the screen.
public sealed partial class Catalog : IFileWorkHost {
    TransferEngine? files;
    UiSignal? filesSignal, goingSignal;
    readonly HashSet<long> endedTold = new();                       // screen thread only
    readonly ConcurrentDictionary<string, byte> going = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentQueue<RecordsChange> recordChanges = new();
    readonly Lock recordsFlushGate = new();
    Task recordsFlush = Task.CompletedTask;
    readonly CancellationTokenSource sweepStop = new();

    /// <summary>The queue of moves and copies, renaming and the Recycle Bin. Null when the records are read only.</summary>
    public TransferEngine? Files => files;

    /// <summary>The queue's list or a batch's state changed. Raised on the screen thread, at most once a frame.</summary>
    public event Action? FileWorkChanged;
    /// <summary>A batch has ended (done or cancelled). Raised on the screen thread, once per batch.</summary>
    public event Action<Batch>? BatchEnded;
    /// <summary>Files are on their way to the Recycle Bin (or are not any more): pages leave them out meanwhile.</summary>
    public event Action? GoingChanged;
    /// <summary>A folder is at another path now (renamed, or moved whole). Raised on the screen thread.</summary>
    public event Action<string, string>? FolderMoved;
    internal event Action<IReadOnlyList<(string From, string To)>>? FilesRenamed;

    /// <summary>For the checks: what sends a file to the Recycle Bin, instead of Windows.</summary>
    public Action<string>? RecycleForChecks { get; set; }
    internal Func<string, string>? BinForChecks { get; set; }
    /// <summary>For the checks: how the last look over the originals went.</summary>
    internal OriginalFinder.SweepReport? LastSweepForChecks { get; private set; }

    void StartFileWork() {
        filesSignal = new UiSignal(OnFileWork);
        goingSignal = new UiSignal(() => GoingChanged?.Invoke());
        if (!canWrite) return;
        files = new TransferEngine(library, this, Guard, Jobs, new FileWorkOptions {
            CoolSettings = () => new CoolSettings(
                AppState.Settings.Get(AppSettings.CoolDrive),
                AppState.Settings.Get(AppSettings.CoolStartTemp),
                AppState.Settings.Get(AppSettings.CoolTargetTemp),
                AppState.Settings.Get(AppSettings.CoolTauMinutes),
                AppState.Settings.Get(AppSettings.MathCoolRoomTemp),
                AppState.Settings.Get(AppSettings.MathCoolEqTemp),
                AppState.Settings.Get(AppSettings.MathCoolBaseGbMin)),
            HoldDrives = (roots, hold) => {
                foreach (string root in roots) {
                    if (hold) { Disk.Hold(root); Tiles.HoldLine(root); }
                    else { Disk.Release(root); Tiles.ReleaseLine(root); }
                }
            },
        });
        files.Changed += () => { if (!closed) filesSignal.Raise(); };
    }

    void OnFileWork() {
        if (files == null) return;
        var now = files.Batches;
        foreach (var batch in now)
            if (!batch.Active && endedTold.Add(batch.Id)) {
                try { CutBatchEnded(batch); } catch (Exception problem) { ErrorLog.Quiet(problem); }
                try { BatchEnded?.Invoke(batch); } catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
        CutsAfterFileWork();
        if (endedTold.Count > 200) endedTold.IntersectWith(now.Select(b => b.Id));
        FileWorkChanged?.Invoke();
    }

    // After the first screen and once the drives have answered: what an earlier run left in the middle is looked
    // at, and then, slowly, whether the originals of covers and tags are still where the records say.
    async Task StartFileWorkBehind() {
        if (files == null) return;
        try { await files.Recover().ConfigureAwait(false); }
        catch (Exception problem) when (problem is RecordsClosedException or OperationCanceledException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        try { CutsAfterRecover(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        filesSignal?.Raise();
        SweepOriginals(null);
    }

    /// <summary>Looks over originals behind, one after another with a pause between them, and brings the records in
    /// line: a file renamed or moved on its drive is followed, one that is gone is marked as missing.</summary>
    void SweepOriginals(Func<ItemRecord, bool>? which, bool waitsForVideo = false, Action? ended = null) {
        if (!canWrite || closed || files == null) { ended?.Invoke(); return; }
        var items = model.Items.Where(i => which == null || which(i)).OrderBy(i => i.Place.VolumeId).ThenBy(i => i.Place.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (items.Count == 0) { ended?.Invoke(); return; }
        var stop = sweepStop.Token;
        var engine = files;
        _ = Task.Run(async () => {
            // Those that are not there are then looked for by what is in them, drive by drive, while it is awake from this.
            string lostOn = "";
            var lost = new List<long>();
            void LookNow() { LookSoon(lostOn, lost.ToList()); lost.Clear(); }
            void Lost(ItemRecord item) {
                string at = model.PathOf(item) ?? "";
                if (lost.Count > 0 && !string.Equals(VolumeQueues.LineOf(at), VolumeQueues.LineOf(lostOn), StringComparison.OrdinalIgnoreCase)) LookNow();
                lostOn = at;
                lost.Add(item.Id);
            }
            try {
                // (A file the queue is sending right now is at neither place for a moment: the look waits.)
                LastSweepForChecks = await OriginalFinder.Sweep(library, this, items, stop, pauseMs: SweepPauseMs, hold: () => engine.Running || !ejectingLetters.IsEmpty || waitsForVideo && Playing.Busy, lost: Lost).ConfigureAwait(false);
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            LookNow();
            ended?.Invoke();
        });
    }

    // The drives whose originals are being looked over because F5 was pressed.
    readonly ConcurrentDictionary<long, byte> lookingOver = new();

    /// <summary>
    /// F5 was pressed on this page: the originals are looked for where they are now, with their covers and tags (the old
    /// app's RelinkDrives and Tags.FollowFiles). Behind, one after another, and not while a video plays. Of a folder's page
    /// those on its drive, which F5 reads anyway; of a page that gathers folders those on their drives. On other drives, and of
    /// a page made from the records alone (which reads no drive), only where the drive is awake: none is woken for it. Those on
    /// a drive that sleeps are looked for when the program starts, when it is plugged in and when their folder opens.
    /// </summary>
    public void LookOver(Place place) {
        if (!canWrite || closed || files == null || !restLoaded) return;
        _ = Task.Run(() => {
            try {
                var now = model;
                var drives = new HashSet<long>();
                if (place.HasPath && now.Volumes.TryStore(place.Path, out var here)) drives.Add(here.VolumeId);
                foreach (string folder in place.Members) if (now.Volumes.TryStore(folder, out var its)) drives.Add(its.VolumeId);
                if (place.Kind is PlaceKind.Everything or PlaceKind.Uncovered) foreach (var folder in now.OutermostShelf()) drives.Add(folder.Place.VolumeId);
                bool Meant(ItemRecord item) => drives.Contains(item.Place.VolumeId) || now.PathOf(item) is { } path && Awake(path);
                var chosen = now.Items.Where(Meant).Select(i => i.Place.VolumeId).Distinct().Where(id => lookingOver.TryAdd(id, 0)).ToHashSet();
                if (chosen.Count == 0) return;
                SweepOriginals(item => chosen.Contains(item.Place.VolumeId) && Meant(item), waitsForVideo: true, ended: () => { foreach (long id in chosen) lookingOver.TryRemove(id, out _); });
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        });
    }

    /// <summary>Asking this file's drive wakes nothing: it was read a moment ago, or it is the one the records are on.</summary>
    public bool Awake(string path) => Disk.AwakeLately(path) || string.Equals(VolumeQueues.LineOf(path), VolumeQueues.LineOf(paths.Root), StringComparison.OrdinalIgnoreCase);

    /// <summary>How long the look over the originals rests between two files (the checks make it 0).</summary>
    public int SweepPauseMs { get; set; } = 15;

    /// <summary>Stops the file work for closing: the file being sent is let go of where it is. Ends when the
    /// queue's thread holds no file any more.</summary>
    public Task StopFileWork() {
        try { sweepStop.Cancel(); } catch (ObjectDisposedException) { }
        return files?.Shutdown() ?? Task.CompletedTask;
    }

    // ----- what the engine needs from the program -----

    VolumeTable IFileWorkHost.Volumes => model.Volumes;
    Task<StoredPath?> IFileWorkHost.StoreFor(string fullPath) => StoreFor(Volumes.RealPath(fullPath));
    string? IFileWorkHost.DataRoot => paths.Root;

    void IFileWorkHost.Recycle(string path) => ((IFileWorkHost)this).RecycleWithPath(path);
    void IFileWorkHost.RestoredFromBin(string path, string binned) {
        DropBinNote(binned);
        if (model.Volumes.TryStore(path, out var place))
            LookForRestored(model.RecycledFrom(place).Select(item => item.Id).ToArray()).GetAwaiter().GetResult();
    }
    string IFileWorkHost.RecycleWithPath(string path) => SendToBin(path, null);
    string IFileWorkHost.RecycleChecked(string path, FileStamp expected) => SendToBin(path, expected);
    string SendToBin(string path, FileStamp? expected) {
        if (BinForChecks == null && RecycleForChecks is { } play) { play(path); return ""; }
        // Windows wants this on a thread of the single-threaded kind; the engine's own thread waits for it.
        string where = BinForChecks is { } bin ? bin(path)
            : StaWorker.Run(() => ShellCalls.Recycle(path, expected: expected), "GanJik recycle").GetAwaiter().GetResult();
        // (An original being cut: where the old one is now, for an undo. The engine tells the real path; the photo may have
        // been opened through a substituted or network letter.)
        if (!cutBins.IsEmpty) foreach (string cut in cutBins.Keys) if (PathText.Same(cut, path) || PathText.Same(Volumes.RealPath(cut), path)) cutBins[cut] = where;
        return where;
    }

    void IFileWorkHost.FolderWent(string from, string to) { if (!closed) TellFolderMoved(from, to); }

    void IFileWorkHost.FilesChanged(IReadOnlyCollection<string> folders) {
        if (closed) return;
        var now = model;
        foreach (string folder in folders) {
            if (Listings.Find(folder) != null || now.IsKept(folder)) Open(folder, WorkRank.Soon, fresh: true);
            foreach (string other in Shown(folder).Skip(1)) if (Listings.Find(other) != null) Open(other, WorkRank.Soon, fresh: true);
        }
    }

    // The file work says where things are by their real paths. A window may show the same folder through a drive letter
    // that stands for a folder or a share (Z:\Dogs for \\nas\photos\Dogs): what it says is for that path too.
    static List<string> Shown(string path) {
        var all = new List<string> { path };
        try { all.AddRange(Volumes.OtherDoors(path)); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        return all;
    }

    // A folder is at another path now: the windows that show it, by its real path or through such a letter, follow it.
    void TellFolderMoved(string from, string to) {
        var pairs = new List<(string From, string To)> { (from, to) };
        var toOthers = Shown(to).Skip(1).ToList();
        foreach (string other in Shown(from).Skip(1)) {
            // (Through the same letter where the new path is behind it too; else the window goes to the path itself.)
            string? letter = VolumeTable.LetterOf(other);
            string through = toOthers.FirstOrDefault(p => letter != null && string.Equals(VolumeTable.LetterOf(p), letter, StringComparison.OrdinalIgnoreCase)) ?? to;
            pairs.Add((other, through));
        }
        Dispatcher.UIThread.Post(() => { foreach (var (a, b) in pairs) FolderMoved?.Invoke(a, b); });
    }

    void IFileWorkHost.FilesWent(IReadOnlyList<FileWent> files) => FacesWent(files);
    void IFileWorkHost.FilesRenamed(IReadOnlyList<(string From, string To)> pairs) =>
        Dispatcher.UIThread.Post(() => { if (!closed) FilesRenamed?.Invoke(pairs); });

    void IFileWorkHost.RecordsChanged(RecordsChange change) {
        if (closed || change.IsEmpty) return;
        recordChanges.Enqueue(change);
        lock (recordsFlushGate) {
            // One after another, each taking everything that has come in by then: however many files a batch
            // moves, the records in memory are made anew a few times, not once per file.
            recordsFlush = recordsFlush.ContinueWith(_ => FlushRecordChanges(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    sealed class RecordStep {
        public readonly Dictionary<long, ItemRecord> Moved = new();
        public (string From, string To)? Folder;
        // Only the added folder went to the new place (its files one by one): no record follows it.
        public bool AddedOnly;
        public bool IsEmpty => Moved.Count == 0 && Folder == null;
    }

    async Task FlushRecordChanges() {
        // In the order things happened: a folder that got another path, then files sent into a new folder of its
        // old name, must not be laid over each other the wrong way round. Changes of single files that follow one
        // another are taken together.
        var steps = new List<RecordStep>();
        var current = new RecordStep();
        var folders = new List<(string From, string To, bool AddedOnly)>();
        while (recordChanges.TryDequeue(out var change)) {
            if (change.Folder is { } folder) {
                if (!current.IsEmpty) steps.Add(current);
                steps.Add(new RecordStep { Folder = folder, AddedOnly = change.AddedFolderOnly });
                folders.Add((folder.From, folder.To, change.AddedFolderOnly));
                current = new RecordStep();
            }
            foreach (var item in change.Moved) current.Moved[item.Id] = item;
        }
        if (!current.IsEmpty) steps.Add(current);
        if (steps.Count == 0) return;
        try {
            List<ShelfFolderRecord>? shelfNow = null;
            if (folders.Count > 0) {
                // An added folder at or inside the folder has another path now (and counts as changed: lists
                // still being read under its old path are dropped instead of written down).
                shelfNow = await library.LoadShelf().ConfigureAwait(false);
                foreach (var folder in shelfNow) shelfAlive[folder.Id] = folder.Generation;
            }
            var before = model;
            Swap(m => {
                foreach (var step in steps) {
                    var pairs = new List<(StoredPath, StoredPath)>();
                    // (Of an added folder whose files were sent one by one, the records already are where they are on the disk:
                    // those of files that went came with them, those of files that were not there stayed.)
                    if (step.Folder is { } moved && !step.AddedOnly && m.Volumes.TryStore(moved.From, out var was) && m.Volumes.TryStore(moved.To, out var now)) pairs.Add((was, now));
                    m = m.After(step.Moved.Values, [], [], pairs, null);
                }
                return shelfNow != null ? m.WithShelf(shelfNow) : m;
            });
            foreach (var (from, to, addedOnly) in folders) {
                // (The faces of the files that went followed them one by one, like their records.)
                if (!addedOnly) FacesFolderWent(before, from, to);
                FolderWentTo(before, from, to);
            }
            SignArrived(steps.SelectMany(s => s.Moved.Values));
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) { ErrorLog.Quiet(problem); }
    }

    // A whole folder is at another path: what was listed and remembered under the old one is let go, the new one is
    // read (its added folders with everything under them), and windows that showed it follow it.
    void FolderWentTo(LibraryModel before, string from, string to) {
        foreach (var listing in Listings.Tree(from, skipHiddenAndLinks: false)) {
            if (canWrite && before.Volumes.TryStore(listing.Path, out var place) && before.ShelfFor(place) != null)
                cache.ForgetFolder(place).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        }
        // (Also what was read of it through a letter that stands for a folder or a share: the same folder.)
        foreach (string shown in Shown(from)) Listings.ForgetTree(shown);
        var now = model;
        foreach (var shelf in now.Shelf) {
            string? root = now.PathOf(shelf);
            if (root != null && PathText.IsUnder(root, to)) WalkAndRemember(shelf, [root], null);
        }
        if (!closed) TellFolderMoved(from, to);
    }

    // ----- a file restored from the Recycle Bin has its covers and tags again -----

    // Called where a folder was just read from its disk (never on the screen thread). The record of a file that went to the
    // Recycle Bin from here goes back to the file of its name, when that is certain to be the very file. Another file that
    // has the name by now gets nothing of it.
    void BringBackRestored(string path, FolderListing listing) {
        var now = model;
        if (!canWrite || closed || !now.AnyRecycled || listing.Files.Count == 0 || !now.Volumes.TryStore(path, out var place)) return;
        foreach (var file in listing.Files) {
            var here = place.Child(file.Name);
            var waiting = now.RecycledFrom(here);
            foreach (var item in waiting) {
                if (item.CaseExact && !string.Equals(item.Place.Path, here.Path, StringComparison.Ordinal)) continue;
                try {
                    var check = OriginalFinder.Check(item, now.Volumes);
                    if (check.State != OriginalState.There) continue;
                    OriginalFinder.Note(library, this, check).GetAwaiter().GetResult();
                    break;
                } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) {
                    ErrorLog.Quiet(problem);
                }
            }
        }
    }

    /// <summary>Looks whether the files of these records that wait for one in the Recycle Bin are back by now. Asked when
    /// the person opens one of them, and on F5. The records in memory have caught up when the task ends.</summary>
    public Task LookForRestored(IReadOnlyCollection<long> itemIds) => Task.Run(async () => {
        if (!canWrite || closed || files == null) return;
        foreach (long id in itemIds) {
            if (model.Item(id) is not { RecycledUtc: not 0 } item) continue;
            try { await OriginalFinder.Note(library, this, OriginalFinder.Check(item, model.Volumes)).ConfigureAwait(false); }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
        Task flush;
        lock (recordsFlushGate) flush = recordsFlush;
        await flush.ConfigureAwait(false);
    });

    /// <summary>File Explorer's own menu was used on these folders. One that is gone now went to the Recycle Bin whole: the
    /// records of its files wait for them, like those of files sent there one by one. (A drive that came loose in that
    /// moment says nothing: see CertainlyGone.)</summary>
    internal void FoldersMayBeGone(IReadOnlyList<string> folders) {
        if (!canWrite || closed || files == null) return;
        _ = Task.Run(async () => {
            foreach (string folder in folders) {
                try {
                    if (!model.Volumes.TryStore(folder, out var place) || place.IsNetwork || !SameVolumeNow(folder, place) || !FileIdentity.CertainlyGone(folder)) continue;
                    var went = await library.NoteFolderRecycled(place).ConfigureAwait(false);
                    if (went.Count > 0) ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = went });
                } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            }
        });
    }

    // ----- covers and tags follow a file that was renamed or moved by another program (design 8.5) -----

    (LibraryModel Model, Dictionary<(long Volume, ulong FileId), ItemRecord> ByNumber)? numbered;

    // Called where a folder was just read from its disk (never on the screen thread). A file here whose number is
    // the number of a recorded original that is no longer at its own place is that original: its record follows it.
    void FollowMovedFiles(string path, FolderListing listing) {
        var now = model;
        if (!canWrite || closed || files == null || files.Busy || now.ItemCount == 0 || listing.Files.Count == 0) return;
        // (What lies in the Recycle Bin's own folder has not moved there: it is restored from it.)
        if (path.Contains(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) return;
        if (!now.Volumes.TryStore(path, out var place) || place.IsNetwork) return;
        var lookup = numbered;
        if (lookup == null || !ReferenceEquals(lookup.Value.Model, now)) {
            var byNumber = new Dictionary<(long, ulong), ItemRecord>();
            // (Of two records with one number, the one that does not wait for a file in the Recycle Bin.)
            foreach (var item in now.Items.OrderBy(i => i.RecycledUtc == 0)) if (item.FileId != 0 && !item.Place.IsNetwork) byNumber[(item.Place.VolumeId, item.FileId)] = item;
            numbered = lookup = (now, byNumber);
        }
        if (lookup.Value.ByNumber.Count == 0) return;
        foreach (var file in listing.Files) {
            if (file.FileId == 0 || !lookup.Value.ByNumber.TryGetValue((place.VolumeId, file.FileId), out var item)) continue;
            var here = place.Child(file.Name);
            if (item.Place.Equals(here) || item.Size != file.Size || item.CreatedFt != file.CreatedFt) continue;
            if (now.ItemAt(here, listing.CaseSensitive) != null) continue;   // another original's record is at this place
            string? old = now.Volumes.FullPath(item.Place);
            if (old == null) continue;
            try {
                if (FileIdentity.Of(PathText.Join(path, file.Name)) is not { IsFolder: false } stamp) continue;
                // (A number is a number on the disk the records take the letter for: another disk there, at the start or swapped a
                // moment ago, has numbers of its own.)
                if (stamp.VolumeSerial != 0 && now.Volumes.Find(place.VolumeId) is { Serial: not 0 } drive && stamp.VolumeSerial != drive.Serial) continue;
                // (Where a file went to the Recycle Bin from, there may be another one by now: it has nothing to do with it.)
                bool oldHasFile = item.RecycledUtc == 0 && FileIdentity.Of(old) != null;
                if (!OriginalRules.MayFollow(item, oldHasFile, stamp.Size, stamp.CreatedFt, stamp.FileId, stamp.Links)) continue;
                var followed = library.FollowItem(item.Id, here, new FileFacts(stamp.Size, stamp.ModifiedFt, stamp.CreatedFt, stamp.FileId)).GetAwaiter().GetResult();
                if (followed != null) Swap(m => m.Item(followed.Id) != null ? m.WithItem(followed) : m);
            } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(problem);
            }
        }
    }

    // ----- what the windows ask for (each returns at once; the answer comes as a task) -----

    /// <summary>True while this file is on its way to the Recycle Bin: pages leave it out.</summary>
    public bool IsGoing(string path) => !going.IsEmpty && going.ContainsKey(path);
    public bool AnyGoing => !going.IsEmpty;

    /// <summary>
    /// Sends originals to the Windows Recycle Bin. They leave every page at once; the work itself runs behind
    /// (Windows' own file operation, on a thread of the kind it asks for). A file that could not be sent shows
    /// again in its place, and the report says why.
    /// </summary>
    public async Task<RecycleReport?> RecycleOriginals(IReadOnlyList<string> originals, IReadOnlyDictionary<string, FileFacts>? expected = null, bool undoable = false) {
        var engine = files;
        if (engine == null || originals.Count == 0) return null;
        var asked = originals.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // The engine says what went by the real path. A file asked for through a letter that stands for a folder or a share
        // (Z:\a.jpg for \\nas\photos\a.jpg) is left out, and taken off its list, by both.
        // (Asked once per folder: a thousand files of one folder are one question.)
        var realFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string RealOf(string path) {
            string folder = PathText.Parent(path) ?? path;
            if (!realFolders.TryGetValue(folder, out string? realFolder)) realFolders[folder] = realFolder = Volumes.RealPath(folder);
            return string.Equals(realFolder, folder, StringComparison.OrdinalIgnoreCase) ? path : PathText.Join(realFolder, PathText.NameOf(path));
        }
        var real = asked.ToDictionary(p => p, RealOf, StringComparer.OrdinalIgnoreCase);
        foreach (string path in asked) { going[path] = 0; going[real[path]] = 0; }
        goingSignal?.Raise();
        RecycleReport report;
        try { report = await engine.Recycle(asked, expected, undoable).ConfigureAwait(false); }
        catch (Exception problem) when (problem is OperationCanceledException or IOException or RecordsClosedException or UnauthorizedAccessException) {
            report = new RecycleReport([], 0, [problem.Message]);
        }
        try {
            // The lists in memory lose the files right away (the folders are read again behind, in their own time),
            // and the records in memory have caught up, before the files stop being left out.
            var went = report.Recycled.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lists = report.Recycled.Concat(asked.Where(p => went.Contains(real[p]) && !went.Contains(p))).ToList();
            foreach (var group in lists.GroupBy(p => PathText.Parent(p) ?? "", StringComparer.OrdinalIgnoreCase)) {
                var names = group.Select(PathText.NameOf).ToList();
                Listings.Change(group.Key, now => now == null ? null : new FolderListing {
                    Path = now.Path, Files = now.Files.Where(f => !names.Contains(f.Name, now.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)).ToArray(),
                    Folders = now.Folders, Subtitles = now.Subtitles, SubtitleCreated = now.SubtitleCreated, CaseSensitive = now.CaseSensitive, Remembered = now.Remembered, ReadUtc = now.ReadUtc,
                });
            }
            Task flush;
            lock (recordsFlushGate) flush = recordsFlush;
            await flush.ConfigureAwait(false);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        foreach (string path in asked) { going.TryRemove(path, out _); going.TryRemove(real[path], out _); }
        goingSignal?.Raise();
        return report;
    }

    /// <summary>For the checks: everything the engine said about the records has reached the records in memory.</summary>
    internal Task RecordChangesForChecks { get { lock (recordsFlushGate) return recordsFlush; } }

    /// <summary>
    /// [Find the original again]: the person points at a file. When it is the original (the same file by number,
    /// the same content, or the same place with nearly the same size) the record goes to it. When it is not, nothing
    /// changes unless <paramref name="evenIfDifferent"/>: the person may know it is the file, edited since.
    /// </summary>
    public Task<(ItemRecord? Linked, bool Matches)> LinkOriginal(long itemId, string chosen, bool evenIfDifferent) => Task.Run(async () => {
        var item = model.Item(itemId);
        if (item == null || files == null) return ((ItemRecord?)null, false);
        try {
            string path = Volumes.RealPath(chosen);
            // (A drive the records have not met yet gets its record first, so a file on it can be told by its number.)
            if (await StoreFor(path).ConfigureAwait(false) == null) return (null, false);
            bool matches = OriginalFinder.Matches(item, path, model.Volumes);
            if (!matches && !evenIfDifferent) return (null, false);
            var linked = await OriginalFinder.Link(library, this, item, path).ConfigureAwait(false);
            if (linked != null && PathText.Parent(path) is { } folder) Open(folder, WorkRank.Soon, fresh: true);
            return (linked, matches);
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            return (null, false);
        }
    });

    /// <summary>
    /// A file with a cover's picture and nothing around it. Usually that is the file the cover is kept in. A cover whose
    /// frame reaches past its picture and that was saved before such covers were saved without the black has a copy
    /// without it made in GanJik's working folder (its own file is left as it is). On a worker.
    /// </summary>
    public string CoverPicture(CoverRecord cover) {
        string saved = paths.CoverFile(cover.Id, cover.Revision);
        if (CoverTrim.Of(cover) is not { } trim) return saved;
        try {
            var about = new FileInfo(saved);
            if (!about.Exists) return saved;
            string folder = Path.Combine(paths.WorkDir, "inside");
            string file = Path.Combine(folder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cover.Id}-{cover.Revision}-{about.LastWriteTimeUtc.Ticks:x}.jpg"));
            if (File.Exists(file)) return file;
            var size = SkiaSharp.SKBitmap.DecodeBounds(saved);
            if (!trim.IsWhole(size.Width, size.Height)) return saved;
            using var picture = AlbumPlayer.Media.TileSupply<object>.ReadSaved(saved, 0, trim);
            if (picture == null) return saved;
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder))
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-2)) File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            AlbumPlayer.Media.Pictures.SaveJpeg(picture, file, 95);
            return file;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return saved; }
    }

    /// <summary>
    /// A cover's own file can't be read (damaged, or gone): the same cut made again for the moment, no longer than
    /// <paramref name="side"/>. From the few seconds that move in its tile when it has them (their first scene, on C:), else
    /// from the picture it was cut from (a photo, or the picture made outside). Null when neither is there (a video's scene
    /// without its few seconds, an original whose drive is away or asleep). Nothing is written, and the cover's own file is
    /// left as it is. (The old app kept a small copy beside every cover and showed that: TileImages.LoadSavedCopy,
    /// Viewer.ReadCover.) On a worker.
    /// </summary>
    /// <param name="evenAsleep">The original is read whatever its drive is doing (the person has that very file open).</param>
    public SkiaSharp.SKBitmap? CoverStandIn(CoverRecord cover, string original, int side, bool evenAsleep = false) {
        try {
            if (cover.HasClip && FfmpegPath is { } ffmpeg) {
                string clip = paths.ClipFile(cover.Id, cover.Revision);
                if (File.Exists(clip) && AlbumPlayer.Media.Ffmpeg.FirstScene(ffmpeg, clip, side, default) is { } scene) {
                    // Legacy clips may include letterbox borders; detect by comparing aspect ratios.
                    if (CoverTrim.Of(cover) is not { } trim || Math.Abs(scene.Width / (double)scene.Height - trim.Aspect) <= Math.Abs(scene.Width / (double)scene.Height - cover.Aspect)) return scene;
                    using (scene) {
                        var (x, y, wide, tall) = trim.Dots(scene.Width, scene.Height);
                        var part = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(wide, tall, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque));
                        using var pixels = scene.PeekPixels();
                        if (pixels.ReadPixels(part.Info, part.GetPixels(), part.RowBytes, x, y)) return part;
                        part.Dispose();
                        return null;
                    }
                }
            }
            if (cover.SceneMs != null && !cover.IsOutside) return null;
            string file = cover.IsOutside ? Path.Combine(paths.CoverFolder(cover.Id), cover.OutsidePicture) : original;
            if (!cover.IsOutside && !evenAsleep && !Awake(original)) return null;
            var size = AlbumPlayer.Media.CoverRender.SizeOf(file, FfmpegPath, FfprobePath);
            if (size == null) return null;
            var (w, h) = size.Value;
            var plan = CoverPlan.From(w, h, cover.Crop, cover.Rotation, Math.Max(64, side));
            double share = Math.Min(1.0, Math.Max(plan.Width / (double)plan.CutWidth, plan.Height / (double)plan.CutHeight));
            int need = (int)Math.Ceiling(Math.Max(w, h) * share);
            using var picture = AlbumPlayer.Media.CoverRender.ReadPicture(file, FfmpegPath, need >= Math.Max(w, h) ? 0 : need);
            return picture == null ? null : AlbumPlayer.Media.CoverRender.Render(picture, plan.Inside(), cover.Adjust.Clamped(), cover.Spots);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException) { ErrorLog.Quiet(problem); return null; }
    }

    /// <summary>The file the large view shows for a cover: its own picture (<see cref="CoverPicture"/>). When that can't be
    /// read as a picture, the same cut made for the moment; null when there is none either. On a worker.</summary>
    public string? CoverPictureToShow(CoverRecord cover, string original) {
        // Its picture at the original's size, when it has one that reads (looked at the same way as its own below).
        if (FullOf(cover) is { } full) {
            try {
                using var read = AlbumPlayer.Media.TileSupply<object>.ReadSaved(full, 256);
                if (read != null) return full;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        string saved = paths.CoverFile(cover.Id, cover.Revision);
        // Read through, small, the way the grid reads it: a file whose beginning is sound and whose rest is damaged says a
        // size and still is no picture (the player would show what it could of it, where the grid shows the stand-in).
        bool whole;
        try {
            using var read = AlbumPlayer.Media.TileSupply<object>.ReadSaved(saved, 256);
            whole = read != null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { whole = false; }
        return whole ? CoverPicture(cover) : CoverStandInFile(cover, original);
    }

    /// <summary>What stands in for a cover whose file can't be read, as a file for the large view, in GanJik's working folder
    /// on C: (files older than two days are taken away). Null when nothing can stand in.</summary>
    public string? CoverStandInFile(CoverRecord cover, string original) {
        try {
            string folder = Path.Combine(paths.WorkDir, "standin");
            string file = Path.Combine(folder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cover.Id}-{cover.Revision}.jpg"));
            if (File.Exists(file)) return file;
            using var picture = CoverStandIn(cover, original, CoverRecord.LongestSide, evenAsleep: true);
            if (picture == null) return null;
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder))
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-2)) File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            AlbumPlayer.Media.Pictures.SaveJpeg(picture, file, 95);
            return file;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
    }
}
