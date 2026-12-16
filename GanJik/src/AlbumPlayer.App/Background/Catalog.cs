using System.Collections.Concurrent;
using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

/// <summary>Why a folder could not be shown.</summary>
public enum FolderProblem { None, Missing, NoAccess, DriveGone, Locked, Other }

/// <summary>
/// Everything behind the folder windows, in one place: what the records hold (in memory), the folder lists, the
/// lines of disk work, the tile pictures and the work running behind. The screen thread asks it to do things and
/// returns at once; what comes of it arrives as events raised on the screen thread, at most once a frame.
/// Nothing in here is waited for by the screen.
/// </summary>
public sealed partial class Catalog {
    readonly AppPaths paths;
    readonly LibraryStore library;
    readonly CacheStore cache;
    readonly bool canWrite;
    readonly ConcurrentDictionary<long, long> shelfAlive = new();          // added folder → its generation while it is in GanJik
    readonly ConcurrentDictionary<long, ConcurrentDictionary<StoredPath, long>> rememberedFolders = new(); // shelfFolderId → (folder place → modifiedFt) for offline folder search
    readonly ConcurrentDictionary<string, FolderProblem> problems = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, (long At, int Times)> lastRead = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> reading = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> readAgain = new(StringComparer.OrdinalIgnoreCase);   // changed while being read
    readonly ConcurrentDictionary<long, int> walking = new();                                         // added folders whose whole tree is being read
    readonly ConcurrentDictionary<string, (long Tick, long VolumeId, bool Same)> volumeChecks = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte[]> touchedTiles = new(StringComparer.Ordinal);         // saved tile pictures shown lately
    readonly Timer touchTimer;
    int touchScheduled;
    long savedSinceTrim;
    readonly ConcurrentQueue<(string Folder, ListingBook.TileNote Note)> tileNotes = new();
    readonly Timer tileNotesTimer;
    int tileNotesScheduled;
    readonly Lock modelGate = new();
    readonly UiSignal modelSignal, listingSignal, jobSignal, tileSignal;
    readonly ConcurrentQueue<string> changedListings = new();
    readonly ConcurrentDictionary<string, Watch> watches = new(StringComparer.OrdinalIgnoreCase);
    volatile LibraryModel model = LibraryModel.Empty;
    volatile bool restLoaded, closed;
    Timer? drivesTimer;
    string lettersSeen = "";

    public ListingBook Listings { get; } = new();
    public VolumeQueues Disk { get; } = new(1);
    internal AiHistory AiHistory { get; }
    internal AiDrafts AiDrafts { get; }
    public JobRegistry Jobs { get; } = new();
    public TileSupply<Bitmap> Tiles { get; }
    public AppPaths Paths => paths;
    public LibraryStore Library => library;
    public CacheStore Cache => cache;
    /// <summary>What the records hold right now. Read from any thread; it never changes once made.</summary>
    public LibraryModel Model => model;
    /// <summary>True once every remembered list has been read into memory (a moment after the first screen).</summary>
    public bool RestLoaded => restLoaded;
    public string? FfmpegPath { get; private set; }
    public string? FfprobePath { get; private set; }

    /// <summary>Reads one folder from the disk. The checks put a made-up reader here.</summary>
    public Func<string, bool, CancellationToken, FolderListing> ReadFolder { get; set; } = FolderReader.Read;
    /// <summary>The drives that are plugged in. The checks put made-up drives here.</summary>
    public Func<Action<MountedVolume>, Task> ReadDrives { get; set; } = Volumes.ReadAll;
    public Func<IReadOnlyList<string>> DriveLetters { get; set; } = Volumes.Letters;
    /// <summary>Which volumes sit on which letters, as one text, without asking any drive (see Volumes.Signature).</summary>
    public Func<string> DriveSignature { get; set; } = Volumes.Signature;
    /// <summary>One drive, asked now. Only used on a drive that was just read, so it is awake.</summary>
    public Func<string, MountedVolume?> ReadDrive { get; set; } = Volumes.Read;

    // All raised on the screen thread, at most once a frame each.
    /// <summary>The added folders, the drives or the covers changed.</summary>
    public event Action? ModelChanged;
    /// <summary>These folders' lists are new or different.</summary>
    public event Action<IReadOnlyList<string>>? ListingsChanged;
    public event Action? JobsChanged;
    /// <summary>Tile pictures arrived: whoever shows tiles draws again.</summary>
    public event Action? TilesArrived;

    public Catalog(AppPaths paths, LibraryStore library, CacheStore cache, DbOpenState libraryState) {
        this.paths = paths;
        AiHistory = new(paths.Root, Jobs);
        AiDrafts = new(paths.Root);
        var results = new Windows.AiResultNotice(this);
        AiHistory.Finished += results.Finished;
        AiHistory.AttentionChanged += results.RefreshAttention;
        this.library = library;
        this.cache = cache;
        // (A letter that only stands for a folder or a share is, to the records, the place it stands for.)
        VolumeTable.RealPathOf = Volumes.RealPath;
        canWrite = libraryState == DbOpenState.Ready;
        modelSignal = new UiSignal(() => ModelChanged?.Invoke());
        listingSignal = new UiSignal(RaiseListings);
        jobSignal = new UiSignal(() => JobsChanged?.Invoke());
        tileSignal = new UiSignal(() => TilesArrived?.Invoke());
        computerSignal = new UiSignal(() => ComputerChanged?.Invoke());
        Tiles = new TileSupply<Bitmap>(ToScreenBitmap, image => Dispatcher.UIThread.Post(image.Dispose, DispatcherPriority.Background));
        Tiles.Arrived += tileSignal.Raise;
        Tiles.Made += TileWasMade;
        Tiles.SavedRead += want => {
            if (want.Tag is not byte[] key) return;
            touchedTiles[TileKeys.Hex(key)] = key;
            if (Interlocked.Exchange(ref touchScheduled, 1) == 0) touchTimer!.Change(20000, Timeout.Infinite);
        };
        Tiles.SavedUnreadable += want => {
            if (want.Tag is byte[] key) cache.ForgetTile(key).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        };
        Tiles.Ahead = NextTileAhead;
        Tiles.StandIn = (want, side) => want.Cover is { } cover ? CoverStandIn(cover, want.Path, side) : null;
        Tiles.HoldScenes = () => Playing.Busy;
        tileNotesTimer = new Timer(_ => FlushTileNotes(), null, Timeout.Infinite, Timeout.Infinite);
        touchTimer = new Timer(_ => FlushTouched(), null, Timeout.Infinite, Timeout.Infinite);
        Listings.Changed += path => { changedListings.Enqueue(path); listingSignal.Raise(); };
        Jobs.Changed += jobSignal.Raise;
        StartSpace();
        devicesSignal = new UiSignal(() => DevicesChanged?.Invoke());
        StartFileWork();
    }

    // The pixels are copied into the screen toolkit's own bitmap; the Skia one is the caller's to let go.
    internal static Bitmap ToScreenBitmap(SKBitmap bitmap) => new(PixelFormat.Bgra8888,
        bitmap.AlphaType == SKAlphaType.Opaque ? AlphaFormat.Opaque : AlphaFormat.Premul, bitmap.GetPixels(),
        new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), bitmap.RowBytes);

    void RaiseListings() {
        var paths = new List<string>();
        while (changedListings.TryDequeue(out string? path)) if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);
        if (paths.Count > 0) ListingsChanged?.Invoke(paths);
    }

    void Swap(Func<LibraryModel, LibraryModel> change) {
        lock (modelGate) model = change(model);
        modelSignal.Raise();
    }

    // ----- start -----

    /// <summary>
    /// What the first screen needs, and nothing more: the records' model (drives taken to be where they were last
    /// seen, without asking any drive) and the remembered list of the folder that was on screen last.
    /// </summary>
    /// <summary>The files looked at and how each page was left (read on the screen thread once the first screen has come).</summary>
    public Watched Watched { get; private set; } = new(null, [], []);
    public AudioSyncStore AudioSync { get; private set; } = new(null, []);

    public async Task LoadFirst(Place? last) {
        IoGuard.AssertOffUi();
        try {
            var (volumes, shelf, items, covers) = await library.LoadModelParts().ConfigureAwait(false);
            var table = VolumeTable.Provisional(volumes, DriveLetters());
            var (tagNames, tagPairs) = await library.LoadTags().ConfigureAwait(false);
            var made = await library.LoadMade().ConfigureAwait(false);
            var first = new LibraryModel(table, shelf, items, covers, new TagTable(tagNames, tagPairs), new MadeTable(made));
            foreach (var folder in shelf) shelfAlive[folder.Id] = folder.Generation;
            lock (modelGate) model = first;
            // What was looked at, and how each page was left: in memory before the first window asks.
            var (viewed, resume) = await library.LoadWatched(VolumeTable.Empty).ConfigureAwait(false);
            Watched = new Watched(canWrite ? library : null, viewed, resume) { Drives = () => PlaybackVolumes };
            var audioSync = await library.LoadAudioSync(VolumeTable.Empty).ConfigureAwait(false);
            AudioSync = new AudioSyncStore(canWrite ? library : null, audioSync) { Drives = () => PlaybackVolumes };
            if (last is { HasPath: true } && first.Volumes.TryStore(last.Path, out var place) && first.ShelfFor(place) != null) {
                var remembered = await cache.LoadFolder(place).ConfigureAwait(false);
                if (remembered != null) Listings.Put(CacheStore.ListingOf(last.Path, remembered), quiet: true);
            }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) {
            ErrorLog.Quiet(problem);
        }
    }

    /// <summary>
    /// After the first screen is up: the drives are really asked (each on its own, answers taken as they come),
    /// every other remembered list is read into memory, and the bundled tools are looked for.
    /// </summary>
    public Task AfterFirstScreen() => Task.Run(async () => {
        try {
            _ = AiHistory.Saved.ContinueWith(_ => AiHistory.RestoreAttention(), TaskScheduler.Default);
            var tools = Ffmpeg.Find();
            FfmpegPath = tools.Ffmpeg;
            FfprobePath = tools.Ffprobe;
            Tiles.FfmpegPath = tools.Ffmpeg;
            StartMaking();
            await LoadRest().ConfigureAwait(false);
            // Taken before the drives are asked: a drive swapped while they answer shows as a change at the next look.
            lettersSeen = DriveSignature();
            await CheckDrives().ConfigureAwait(false);
            RefreshDevices();
            drivesTimer = new Timer(_ => DrivesTick(), null, 2000, 2000);
            TrimSavedTiles();
            // Last, once the drives have really answered: what an earlier run left in the middle of sending, and
            // (slowly) whether the originals of covers are still there.
            ResumeMakings();
            ResumeClips();
            RemakeOddEdgeClips();
            await StartFileWorkBehind().ConfigureAwait(false);
            // Files made by an earlier build are tied to their originals by their names (from the lists in memory).
            TieByNameAll();
            StartOldApp();
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    });

    internal async Task LoadRest() {
        var now = model;
        try {
            var all = await cache.LoadFolders().ConfigureAwait(false);
            foreach (var remembered in all) {
                if (!shelfAlive.ContainsKey(remembered.ShelfFolderId)) continue;
                NoteRememberedRows(remembered.ShelfFolderId, remembered.Place, remembered.Rows);
                string? full = now.Volumes.FullPath(remembered.Place);
                if (full == null || Listings.Find(full) != null) continue;
                Listings.Put(CacheStore.ListingOf(full, remembered), quiet: true);
            }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        restLoaded = true;
        // The collections and the search can now see everything.
        modelSignal.Raise();
    }

    /// <summary>For the checks: the drives are asked now.</summary>
    internal Task CheckDrivesForChecks() => CheckDrives();

    // The drives, each asked on its own. A sleeping one answers seconds later; the others are in by then.
    async Task CheckDrives() {
        var mounted = new ConcurrentBag<MountedVolume>();
        await ReadDrives(mounted.Add).ConfigureAwait(false);
        await ApplyDrives(mounted.ToList()).ConfigureAwait(false);
    }

    volatile IReadOnlyList<MountedVolume> drives = [];
    /// <summary>
    /// Reloads the in-memory library model, watched lists, and audio sync offsets from library.sqlite after a merge
    /// restore so every open album, viewer, and settings window reflects the newly added records immediately.
    /// </summary>
    public Task ReloadAfterMergeRestore() => OnRecordsLine(async () => {
        if (closed) return;
        var (volumes, shelf, items, covers) = await library.LoadModelParts().ConfigureAwait(false);
        var currentDrives = drives;
        var table = new VolumeTable(volumes, currentDrives);
        var (tagNames, tagPairs) = await library.LoadTags().ConfigureAwait(false);
        var made = await library.LoadMade().ConfigureAwait(false);
        var (viewed, resume) = await library.LoadWatched(table).ConfigureAwait(false);
        var audioSync = await library.LoadAudioSync(table).ConfigureAwait(false);

        foreach (var folder in shelf) shelfAlive[folder.Id] = folder.Generation;
        Swap(_ => new LibraryModel(table, shelf, items, covers, new TagTable(tagNames, tagPairs), new MadeTable(made)));
        AudioSync.Reload(audioSync);
        Tiles.DropAll();
        Dispatcher.UIThread.Post(() => Watched.Reload(viewed, resume));
    });

    /// <summary>The drives as they last answered (their names, for the folder tree). Empty until they were asked.</summary>
    public IReadOnlyList<MountedVolume> Drives => drives;

    /// <summary>The drives were asked and the table of them is made anew. Raised on the screen thread.</summary>
    public event Action? DrivesApplied;

    // Before the actual drives answer, guessed letters may be used for cached pictures only.
    internal VolumeTable PlaybackVolumes => drives.Count == 0 ? VolumeTable.Empty : model.Volumes;

    async Task ApplyDrives(List<MountedVolume> mounted) {
        var drivesBefore = drives;
        drives = mounted;
        var before = model;
        var table = new VolumeTable(before.Volumes.Known, mounted);
        Swap(m => m.WithVolumes(table));
        NoteSpaces(table);
        if (!closed) Dispatcher.UIThread.Post(() => DrivesApplied?.Invoke());
        // A drive that came back (not at the very start, when every drive is only assumed to be where it was):
        // the originals on it are looked over, since files may have been renamed or moved while it was elsewhere.
        if (restLoaded && drivesTimer != null) {
            var back = table.PluggedIn.Select(p => p.Record.Id).Where(id => !before.Volumes.IsPluggedIn(id)).ToHashSet();
            if (back.Count > 0) SweepOriginals(item => back.Contains(item.Place.VolumeId));
        }
        OldAppDrivesCame(mounted.Where(d => !drivesBefore.Any(b => b.Serial == d.Serial && b.Letter == d.Letter)).ToList());
        // An added folder whose drive came back, perhaps under another letter: its remembered lists are read in
        // under the path it has now. One whose drive left: its lists are let go.
        foreach (var folder in before.Shelf) {
            string? was = before.Volumes.FullPath(folder.Place), now = table.FullPath(folder.Place);
            if (was != null && !PathText.Same(was, now)) Listings.ForgetTree(was);
            if (now != null && !PathText.Same(was, now)) {
                // Whatever is listed under that path was read from the disk that sat on the letter before.
                Listings.ForgetTree(now);
                _ = LoadShelfLists(folder, table);
            }
        }
        // The record of a drive that holds an added folder keeps its letter and "last seen" up to date.
        if (canWrite) {
            foreach (var (record, drive) in table.PluggedIn) {
                if (record.LastLetter == drive.Letter) continue;
                _ = library.EnsureVolume(drive, mounted).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        if (closed || before.Volumes.Known.Count == 0 || library.Problem != null) return;
        try {
            var (viewed, resume) = await library.LoadWatched(table).ConfigureAwait(false);
            var audioSync = await library.LoadAudioSync(table).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() => {
                if (closed || !ReferenceEquals(drives, mounted)) return;
                Watched.Reload(viewed, resume);
                AudioSync.Reload(audioSync);
            });
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) {
            ErrorLog.Quiet(problem);
        }
    }

    async Task LoadShelfLists(ShelfFolderRecord folder, VolumeTable table) {
        try {
            foreach (var remembered in await cache.LoadFolders(folder.Id).ConfigureAwait(false)) {
                string? full = table.FullPath(remembered.Place);
                if (full != null && Listings.Find(full) == null) Listings.Put(CacheStore.ListingOf(full, remembered));
            }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
    }

    // Which volumes sit on which letters is looked at every two seconds (it touches no drive). Only when that
    // changed are the drives asked: a drive plugged in or out, and also another drive on a letter that was in use.
    void DrivesTick() {
        if (closed) return;
        try {
            string seen = DriveSignature();
            if (seen != lettersSeen) {
                string before = lettersSeen;
                lettersSeen = seen;
                volumeChecks.Clear();
                _ = Task.Run(() => CheckChangedDrives(before, seen));
                RefreshDevices();
            }
            SpaceTick();
            // Nothing done for thirty seconds: the idle workers of the awake drives that hold added folders are
            // asked whether there are tile pictures to make ahead. (They ask NextTileAhead, which decides; a drive
            // that was not read lately is not even nudged, so a sleeping one stays asleep.)
            if (canWrite && Environment.TickCount64 - Volatile.Read(ref lastInputTick) >= 30000 && AppState.Settings.Get(AppSettings.PremakeTiles) && !Playing.Busy) {
                var now = model;
                foreach (var shelf in now.OutermostShelf())
                    if (now.PathOf(shelf) is { } root && Disk.AwakeLately(root)) Tiles.NudgeAhead(root);
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Is the disk on this path's letter, asked right now, the volume the records take it for? The table of drives
    // is a moment old (and at the very start only assumed from last time): another disk can sit on the same
    // letter. Asked before anything is written down or forgotten under a volume's name, right after that drive
    // was read (so it is awake). Never on the screen thread.
    bool SameVolumeNow(string path, StoredPath place) {
        if (place.IsNetwork) return true;
        // (Through a letter that stands for a folder of another drive, that drive is the one asked.)
        string? letter = VolumeTable.LetterOf(Volumes.RealPath(path));
        var record = model.Volumes.Find(place.VolumeId);
        if (letter == null || record == null) return false;
        long now = Environment.TickCount64;
        if (volumeChecks.TryGetValue(letter, out var memo) && memo.VolumeId == place.VolumeId && now - memo.Tick < 1000) return memo.Same;
        MountedVolume? drive = null;
        try { drive = ReadDrive(letter); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        bool same = drive != null && drive.Serial == record.Serial && drive.TotalBytes == record.TotalBytes &&
            string.Equals(drive.FileSystem, record.FileSystem, StringComparison.OrdinalIgnoreCase);
        volumeChecks[letter] = (now, place.VolumeId, same);
        // The table is out of date: the drives are asked again, and the lists follow from what they answer.
        if (!same && !closed) _ = Task.Run(CheckDrives);
        return same;
    }

    // ----- folders -----

    public FolderProblem ProblemOf(string path) => problems.GetValueOrDefault(PathText.TrimEnd(path));

    /// <summary>True while the disk is being read for this folder.</summary>
    public bool IsReading(string path) => reading.ContainsKey(PathText.TrimEnd(path));

    /// <summary>How many times this folder was read from its disk in this run.</summary>
    public int TimesRead(string path) => lastRead.GetValueOrDefault(PathText.TrimEnd(path)).Times;

    void NoteRead(string path) => lastRead.AddOrUpdate(path, _ => (Environment.TickCount64, 1), (_, was) => (Environment.TickCount64, was.Times + 1));

    /// <summary>
    /// Brings a folder's list up to date. What is in memory (or remembered on C:) is there for the screen at once;
    /// the folder itself is then read on its drive's own line and only differences are passed on. On a sleeping
    /// drive that reading takes seconds, and nothing waits for it.
    /// </summary>
    /// <param name="fresh">True to read the disk even if it was read a moment ago (F5, a change seen by the watcher).</param>
    public void Open(string folder, WorkRank rank = WorkRank.OnScreen, bool fresh = false) {
        string path = PathText.TrimEnd(folder);
        if (closed || path.Length == 0) return;
        // Read within the last two seconds and nothing said it changed: that reading stands.
        if (!fresh && lastRead.TryGetValue(path, out var last) && Environment.TickCount64 - last.At < 2000) return;
        if (!reading.TryAdd(path, 0)) {
            // Being read right now. A change seen meanwhile may have come after the reading passed that file: the
            // folder is read once more when this reading is done.
            if (fresh) readAgain[path] = 0;
            return;
        }
        var kept = model.ShelfFor(path);
        _ = Disk.Run(path, rank, () => {
            try {
                // Remembered on C: but not in memory yet (the rest is still being read in): fetched first, so the
                // screen has it while the drive is still waking.
                if (kept != null && Listings.Find(path) == null && model.Volumes.TryStore(path, out var stored)) {
                    try {
                        var remembered = cache.LoadFolder(stored).GetAwaiter().GetResult();
                        if (remembered != null) Listings.Put(CacheStore.ListingOf(path, remembered));
                    } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
                }
                var drive = model.Volumes.TryStore(path, out var place) ? model.Volumes.Mounted(place.VolumeId) : null;
                var read = ReadFolder(path, drive?.FileIdsTrusted ?? false, CancellationToken.None);
                problems.TryRemove(path, out _);
                NoteRead(path);
                // Laid over what is there at this very moment: tile making may have added to it while the disk was read.
                var (listing, changed) = Listings.Change(path, old => ListingBook.KeepKnown(read, old));
                var keptNow = model.ShelfFor(path);
                if (keptNow != null && listing != null) {
                    if (changed || kept == null) Remember(path, listing, keptNow);
                    ReadNewFolders(path, listing, keptNow);
                }
                // A file that was restored from the Recycle Bin has its covers and tags again; one another program renamed
                // or moved into this folder brings them along.
                if (listing != null) { BringBackRestored(path, listing); FollowMovedFiles(path, listing); LookSoon(path, LostAround(path, listing)); TieByNameAround(path, listing); }
            } catch (Exception problem) {
                var kind = KindOf(path, problem);
                if (kind == FolderProblem.Other) ErrorLog.Quiet(problem);
                // A folder that is gone is forgotten; one that only could not be reached keeps what was remembered.
                // (Forgotten only when the disk on that letter really is the folder's own: see SameVolumeNow.)
                if (kind == FolderProblem.Missing) {
                    // A drive the records know nothing of: there is only what this run read, and it is out of date.
                    if (!model.Volumes.TryStore(path, out var place)) Listings.Forget(path);
                    else if (model.Volumes.IsPluggedIn(place.VolumeId) && SameVolumeNow(path, place)) {
                        Listings.Forget(path);
                        if (canWrite && model.ShelfFor(place) != null)
                            cache.ForgetFolder(place).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
                    }
                }
                problems[path] = kind;
                changedListings.Enqueue(path);
                listingSignal.Raise();
            } finally {
                reading.TryRemove(path, out _);
                if (readAgain.TryRemove(path, out _) && !closed) Open(path, WorkRank.Soon, fresh: true);
            }
        });
    }

    static FolderProblem KindOf(string path, Exception problem) {
        if (BitLocker.IsLocked(path, problem)) return FolderProblem.Locked;
        return problem switch {
            DirectoryNotFoundException => FolderProblem.Missing,
            UnauthorizedAccessException => FolderProblem.NoAccess,
            DriveNotFoundException => FolderProblem.DriveGone,
            _ => FolderProblem.Other,
        };
    }

    // A folder inside an added folder that the program holds no list of yet (it was just made there, or moved in
    // whole): it and everything under it is read once, behind, as when the folder was added. Without this its
    // photos would be missing from the collections until someone opened it.
    void ReadNewFolders(string path, FolderListing listing, ShelfFolderRecord shelf) {
        // Until everything remembered is in memory "no list" means nothing; and a tree being read whole needs no help.
        if (!restLoaded || walking.ContainsKey(shelf.Id)) return;
        List<string>? unknown = null;
        foreach (var sub in listing.Folders) {
            if (sub.Hidden || sub.System || sub.Link) continue;
            string inner = PathText.Join(path, sub.Name);
            if (Listings.Find(inner) == null && !reading.ContainsKey(inner) && !problems.ContainsKey(inner)) (unknown ??= new List<string>()).Add(inner);
        }
        if (unknown != null) WalkAndRemember(shelf, unknown, null);
    }

    // Writes a folder's list to the cache, unless its added folder was taken out of GanJik meanwhile, or the disk
    // on its letter turned out to be another one.
    void Remember(string path, FolderListing listing, ShelfFolderRecord shelf) {
        if (!canWrite || !model.Volumes.TryStore(path, out var place) || !SameVolumeNow(path, place)) return;
        long id = shelf.Id, generation = shelf.Generation;
        NoteRememberedListing(id, place, listing);
        var rows = CacheStore.RowsOf(listing, file => TileKeys.For(place.Child(file.Name), file.Size, file.ModifiedFt, listing.CaseSensitive));
        cache.SaveListing(place, id, generation, 0, rows, listing.CaseSensitive,
                stillWanted: () => shelfAlive.TryGetValue(id, out long alive) && alive == generation)
            .ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    void NoteRememberedRows(long shelfId, StoredPath folder, IReadOnlyList<ListingRow> rows) {
        var map = rememberedFolders.GetOrAdd(shelfId, _ => new ConcurrentDictionary<StoredPath, long>());
        map.TryAdd(folder, 0);
        foreach (var row in rows) {
            if (row.Kind != 5) continue;
            // Width holds folder flags: 1 hidden, 2 system, 4 link.
            if ((row.Width & 7) != 0) continue;
            map[folder.Child(row.Name)] = row.ModifiedFt;
        }
    }

    void NoteRememberedListing(long shelfId, StoredPath folder, FolderListing listing) {
        var map = rememberedFolders.GetOrAdd(shelfId, _ => new ConcurrentDictionary<StoredPath, long>());
        map.TryAdd(folder, 0);
        foreach (var sub in listing.Folders) {
            if (sub.Hidden || sub.System || sub.Link) continue;
            map[folder.Child(sub.Name)] = sub.ModifiedFt;
        }
    }

    /// <summary>Every remembered folder under an added folder (from memory only, never wakes a drive), used when searching
    /// folders on unplugged drives.</summary>
    public IEnumerable<(StoredPath Place, long ModifiedFt)> RememberedFoldersOf(long shelfFolderId) =>
        rememberedFolders.TryGetValue(shelfFolderId, out var map) ? map.Select(p => (p.Key, p.Value)) : [];

    /// <summary>Is this path a file, a folder, or not there? Asked on its drive's line; the answer comes back on the
    /// screen thread.</summary>
    public void Ask(string path, Action<FolderReader.PathKind> answer) {
        _ = Disk.Run(path, WorkRank.OnScreen, () => FolderReader.KindOf(path)).ContinueWith(task => {
            var kind = task.IsCompletedSuccessfully ? task.Result : FolderReader.PathKind.Missing;
            Dispatcher.UIThread.Post(() => answer(kind));
        }, TaskScheduler.Default);
    }

    /// <summary>The same as an answer to wait for.</summary>
    public Task<FolderReader.PathKind> KindOf(string path) => Disk.Run(path, WorkRank.Soon, () => FolderReader.KindOf(path));

    /// <summary>The names of the folders inside a folder (the address bar's lists and typing help), read on the
    /// drive's line and handed to the screen thread.</summary>
    public void Subfolders(string folder, Action<List<string>> answer, int most = int.MaxValue) {
        var known = Listings.Find(folder);
        if (known != null && !known.Remembered) {
            answer(known.Folders.Where(f => !f.Hidden && !f.System).Select(f => f.Name).Take(most).ToList());
            return;
        }
        _ = Disk.Run(folder, WorkRank.OnScreen, () => FolderReader.Subfolders(folder, most)).ContinueWith(task => {
            var names = task.IsCompletedSuccessfully ? task.Result : new List<string>();
            Dispatcher.UIThread.Post(() => answer(names));
        }, TaskScheduler.Default);
    }

    /// <summary>The names of the folders right inside a folder, as they are on its disk now. Null when it can't be read.</summary>
    internal Task<HashSet<string>?> FolderNames(string folder) => Disk.Run(folder, WorkRank.OnScreen, () => {
        try { return (HashSet<string>?)ReadFolder(folder, false, CancellationToken.None).Folders.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    });

    /// <summary>What File Explorer shows on its left: "pinned" (Quick access), "network", or "shares:\\computer".
    /// The shell is asked on a worker of its own kind (the network can take many seconds) and the answer comes
    /// back on the screen thread, whenever it comes.</summary>
    public void ShellPlacesOf(string what, Action<List<ShellPlace>> answer) {
        if (ShellPlacesForChecks != null) { answer(ShellPlacesForChecks(what)); return; }
        StaWorker.Run(() => what switch {
            "pinned" => ShellPlaces.Pinned(),
            "network" => ShellPlaces.Network(),
            _ when what.StartsWith("shares:", StringComparison.Ordinal) => ShellPlaces.Shares(what[7..]),
            _ => new List<ShellPlace>(),
        }).ContinueWith(task => {
            var found = task.IsCompletedSuccessfully ? task.Result : new List<ShellPlace>();
            if (!closed) Dispatcher.UIThread.Post(() => answer(found));
        }, TaskScheduler.Default);
    }

    /// <summary>The checks put fixed lists here, so their pictures never show the person's own folders.</summary>
    public Func<string, List<ShellPlace>>? ShellPlacesForChecks { get; set; }

    /// <summary>A file's picture size and, for a video, its length, read from the file on its drive's line. Null
    /// when the file can't be read. Answered on the screen thread.</summary>
    public void Facts(string path, Action<MediaFacts?> answer) {
        _ = Disk.Run(path, WorkRank.OnScreen, () => MediaFactsReader.Read(path, FfmpegPath, FfprobePath)).ContinueWith(task => {
            var facts = task.IsCompletedSuccessfully ? task.Result : null;
            if (!closed) Dispatcher.UIThread.Post(() => answer(facts));
        }, TaskScheduler.Default);
    }

    // ----- the folders added to GanJik -----

    /// <summary>
    /// Adds a folder to GanJik: from now on its list and tile pictures are remembered on C:, so it opens at once
    /// even while its drive is asleep. Its whole tree is read once behind (names only), shown as a job.
    /// </summary>
    public Task<ShelfFolderRecord?> AddFolder(string folder) => Task.Run(async () => {
        // (A letter that only stands for a folder or a share is taken for what it stands for.)
        string path = PathText.TrimEnd(Volumes.RealPath(folder));
        if (!canWrite) return null;
        try {
            StoredPath place;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) place = new StoredPath(StoredPath.NoVolume, path);
            else {
                string? letter = VolumeTable.LetterOf(path);
                if (letter == null) return null;
                // The drive is asked now (the person is looking at this folder, so it is awake).
                var mounted = new ConcurrentBag<MountedVolume>();
                await ReadDrives(mounted.Add).ConfigureAwait(false);
                var all = mounted.ToList();
                var drive = all.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
                if (drive == null) return null;
                var record = await library.EnsureVolume(drive, all).ConfigureAwait(false);
                // Two drives that can't be told apart (a disk cloned whole): nothing is linked to either.
                if (record == null) return null;
                var volumes = await library.LoadVolumes().ConfigureAwait(false);
                var table = new VolumeTable(volumes, all);
                Swap(m => m.WithVolumes(table));
                drives = all;
                NoteSpaces(table);
                if (!table.TryStore(path, out place)) return null;
            }
            var added = await library.AddShelfFolder(place).ConfigureAwait(false);
            shelfAlive[added.Id] = added.Generation;
            Swap(m => m.WithShelf(m.Shelf.Where(f => f.Id != added.Id).Append(added)));
            RememberTree(added, path);
            return (ShelfFolderRecord?)added;
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) {
            ErrorLog.Quiet(problem);
            return null;
        }
    });

    // Reads the whole tree of an added folder, folder by folder on its drive's line at the lowest rank, and writes
    // each list down. Hidden, system and linked folders are not gone into.
    void RememberTree(ShelfFolderRecord shelf, string root) {
        var job = Jobs.Start(JobKind2.Remember, Texts.JobRemember.Format(PathText.NameOf(root)), doing: FolderTexts.DoingRemember.Now);
        walking.AddOrUpdate(shelf.Id, 1, (_, count) => count + 1);
        WalkAndRemember(shelf, [root], job);
    }

    // Reads these folders and everything under them, one folder at a time on the drive's line at the lowest rank,
    // and writes each list down. With a job it shows among the work behind and can be stopped there.
    void WalkAndRemember(ShelfFolderRecord shelf, IReadOnlyList<string> starts, JobRegistry.Handle? job) {
        var stop = job?.Stop ?? CancellationToken.None;
        _ = Task.Run(async () => {
            int done = 0;
            var lost = new HashSet<long>();
            var pending = new Queue<string>(starts);
            try {
                while (pending.Count > 0) {
                    stop.ThrowIfCancellationRequested();
                    if (closed || !shelfAlive.TryGetValue(shelf.Id, out long alive) || alive != shelf.Generation) break;
                    string path = pending.Dequeue();
                    FolderListing read;
                    try {
                        read = await Disk.Run(path, WorkRank.Behind, () => {
                            var drive = model.Volumes.TryStore(path, out var place) ? model.Volumes.Mounted(place.VolumeId) : null;
                            return ReadFolder(path, drive?.FileIdsTrusted ?? false, stop);
                        }, stop).ConfigureAwait(false);
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                        // Said when the person opens it; and not tried again every time its parent is read.
                        problems[path] = KindOf(path, problem);
                        continue;
                    }
                    problems.TryRemove(path, out _);
                    NoteRead(path);
                    var (listing, _) = Listings.Change(path, old => ListingBook.KeepKnown(read, old));
                    if (listing == null) continue;
                    // A folder inside that was added on its own keeps its own lists.
                    var owner = model.ShelfFor(path) ?? shelf;
                    Remember(path, listing, owner);
                    lost.UnionWith(LostAround(path, listing));
                    foreach (var sub in listing.Folders)
                        if (!sub.Hidden && !sub.System && !sub.Link) pending.Enqueue(PathText.Join(path, sub.Name));
                    done++;
                    if (job != null && done % 20 == 0) job.Report(-1, Texts.JobFolders.Format(done));
                }
                job?.Done(Texts.JobFolders.Format(done));
            } catch (OperationCanceledException) { job?.Cancelled(); }
            catch (Exception problem) { ErrorLog.Quiet(problem); job?.Failed(problem.Message); }
            finally {
                if (job != null && walking.AddOrUpdate(shelf.Id, 0, (_, count) => count - 1) <= 0) walking.TryRemove(shelf.Id, out _);
            }
            // (Once all of it is known: the same file may be there twice.)
            if (starts.Count > 0) LookSoon(starts[0], lost);
            modelSignal.Raise();
        });
    }

    readonly ConcurrentDictionary<long, byte> rereading = new();

    /// <summary>
    /// F5 was pressed on a page that gathers the added folders: they are read from their disks again, with everything under
    /// them, behind and folder by folder, and what is different shows as it comes in. Only then is a disk asked for it (a
    /// sleeping one wakes because the person asked), not while a video plays, and no longer than the page is on screen.
    /// </summary>
    public void ReadShelfAgain(bool forUncovered, CancellationToken stop) {
        if (closed || !restLoaded) return;
        var now = model;
        foreach (var folder in now.OutermostShelf(forUncovered)) {
            if (folder.Hidden || now.PathOf(folder) is not { } root || walking.ContainsKey(folder.Id) || !rereading.TryAdd(folder.Id, 0)) continue;
            _ = Task.Run(async () => {
                var lost = new HashSet<long>();
                var pending = new Queue<string>();
                pending.Enqueue(PathText.TrimEnd(root));
                try {
                    while (pending.Count > 0) {
                        stop.ThrowIfCancellationRequested();
                        if (Playing.Busy) await Playing.WhenFree().WaitAsync(stop).ConfigureAwait(false);
                        if (closed || !shelfAlive.TryGetValue(folder.Id, out long alive) || alive != folder.Generation) break;
                        string path = pending.Dequeue();
                        FolderListing read;
                        try {
                            read = await Disk.Run(path, WorkRank.Behind, () => {
                                var drive = model.Volumes.TryStore(path, out var place) ? model.Volumes.Mounted(place.VolumeId) : null;
                                return ReadFolder(path, drive?.FileIdsTrusted ?? false, stop);
                            }, stop).ConfigureAwait(false);
                        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                            // (What was remembered of it stays; it is said when the person opens it.)
                            problems[path] = KindOf(path, problem);
                            continue;
                        }
                        problems.TryRemove(path, out _);
                        NoteRead(path);
                        bool known = Listings.Find(path) != null;
                        var (listing, changed) = Listings.Change(path, old => ListingBook.KeepKnown(read, old));
                        if (listing == null) continue;
                        if (changed || !known) Remember(path, listing, model.ShelfFor(path) ?? folder);
                        BringBackRestored(path, listing);
                        FollowMovedFiles(path, listing);
                        lost.UnionWith(LostAround(path, listing));
                        foreach (var sub in listing.Folders)
                            if (!sub.Hidden && !sub.System && !sub.Link) pending.Enqueue(PathText.Join(path, sub.Name));
                    }
                } catch (OperationCanceledException) { }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
                finally { rereading.TryRemove(folder.Id, out _); }
                if (lost.Count > 0) LookSoon(root, lost);
            });
        }
    }

    /// <summary>Takes a folder out of GanJik. Its remembered lists and tile pictures go; covers and tags of its
    /// files stay, as in the old app. A folder inside it that was added on its own keeps everything.</summary>
    public Task RemoveFolder(long shelfFolderId) => Task.Run(async () => {
        if (!canWrite) return;
        var before = model;
        var folder = before.Shelf.FirstOrDefault(f => f.Id == shelfFolderId);
        if (folder == null) return;
        // From this moment, late results of reading it are dropped instead of bringing it back.
        shelfAlive.TryRemove(shelfFolderId, out _);
        rememberedFolders.TryRemove(shelfFolderId, out _);
        try {
            await library.RemoveShelfFolder(shelfFolderId).ConfigureAwait(false);
            Swap(m => m.WithShelf(m.Shelf.Where(f => f.Id != shelfFolderId)));
            FacesOfRemovedFolder(folder.Place);
            var (_, keys) = await cache.ForgetShelfFolderWithTiles(shelfFolderId).ConfigureAwait(false);
            foreach (byte[] key in keys) DeleteQuietly(paths.TileFile(TileKeys.Hex(key)));
            // The lists in memory no longer count as remembered: their files have no saved tile any more.
            string? root = before.Volumes.FullPath(folder.Place);
            if (root != null)
                foreach (var listing in Listings.Tree(root, skipHiddenAndLinks: false)) {
                    if (model.ShelfFor(listing.Path) != null) continue;
                    Listings.Change(listing.Path, now => now == null ? null : new FolderListing {
                        Path = now.Path, Files = now.Files.Select(f => f.TileSaved ? f with { TileSaved = false } : f).ToArray(),
                        Folders = now.Folders, Subtitles = now.Subtitles, SubtitleCreated = now.SubtitleCreated, CaseSensitive = now.CaseSensitive, ReadUtc = now.ReadUtc,
                    }, quiet: true);
                }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
    });

    static void DeleteQuietly(string file) {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Changes an added folder: where it sits in the tree, whether it is hidden there, whether the
    /// "no cover yet" collection leaves it out. Shown at once, written behind.</summary>
    public void ChangeFolder(long id, double? rank = null, bool? hidden = null, bool? offUncovered = null) {
        if (!canWrite) return;
        Swap(m => m.WithShelf(m.Shelf.Select(f => f.Id != id ? f : f with {
            Rank = rank ?? f.Rank, Hidden = hidden ?? f.Hidden, OffUncovered = offUncovered ?? f.OffUncovered,
        })));
        library.ChangeShelfFolder(id, rank, hidden, offUncovered).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Puts an added folder just before another in the tree (or last, with null).</summary>
    public void MoveFolder(long id, long? beforeId) {
        var shelf = model.Shelf;
        var others = shelf.Where(f => f.Id != id).ToList();
        int at = beforeId == null ? others.Count : others.FindIndex(f => f.Id == beforeId);
        if (at < 0) at = others.Count;
        double before = at > 0 ? others[at - 1].Rank : (others.Count > 0 ? others[0].Rank - 2 : 0);
        double after = at < others.Count ? others[at].Rank : before + 2;
        ChangeFolder(id, rank: (before + after) / 2);
    }

    /// <summary>Has the corner hint "add this folder to GanJik" been shown for this folder before? Answered on the
    /// screen thread; asking counts as showing it, so it shows once per folder.</summary>
    public void AskHint(string folder, Action<bool> seenBefore) {
        if (!canWrite) { seenBefore(true); return; }
        library.HintSeenBefore(LibraryStore.HintAddFolder, TileKeys.OfPath(folder)).ContinueWith(task => {
            bool seen = !task.IsCompletedSuccessfully || task.Result;
            Dispatcher.UIThread.Post(() => seenBefore(seen));
        }, TaskScheduler.Default);
    }

    // ----- tile pictures -----

    sealed record TileKeysOf(string Memory, byte[]? Disk, string? SavedFile, string? SaveTo, bool Final, CoverTrim? Trim = null);

    /// <summary>What to ask the tile pictures for, for one tile at one size. Worked out once per tile and kept on it.</summary>
    public TileWant WantFor(Tile tile, int side) {
        if (tile.Tag is not TileKeysOf keys) {
            var now = model;
            if (tile.Cover != null) {
                // A cover is kept on C: by GanJik and is the best picture there is.
                string file = paths.CoverFile(tile.Cover.Id, tile.Cover.Revision);
                keys = new TileKeysOf("cover|" + tile.Cover.Id + "|" + tile.Cover.Revision, null, file, null, true, CoverTrim.Of(tile.Cover));
            } else {
                string memory = TileKeys.Memory(tile.Path, tile.File.Size, tile.File.ModifiedFt, tile.CaseExact);
                byte[]? disk = null;
                string? saved = null, saveTo = null;
                if (now.Volumes.TryStore(tile.Path, out var place) && now.ShelfFor(place) != null) {
                    disk = TileKeys.For(place, tile.File.Size, tile.File.ModifiedFt, tile.CaseExact);
                    string file = paths.TileFile(TileKeys.Hex(disk));
                    if (tile.File.TileSaved) saved = file; else if (canWrite) saveTo = file;
                }
                keys = new TileKeysOf(memory, disk, saved, saveTo, false);
            }
            tile.Tag = keys;
        }
        return new TileWant {
            Key = keys.Memory, Path = tile.Path, SavedFile = keys.SavedFile, SaveTo = keys.SaveTo, Side = side,
            SavedIsFinal = keys.Final, Size = tile.File.Size, ModifiedFt = tile.File.ModifiedFt, Trim = keys.Trim, Tag = keys.Disk,
            Cover = keys.Final ? tile.Cover : null,
        };
    }

    /// <summary>The shape of a tile's picture, however it was read: a cover's own, where its frame reaches past it; 0 when
    /// the picture that was read says it.</summary>
    public static double PictureShapeOf(Tile tile) => tile.Tag is TileKeysOf { Trim: { } trim } ? trim.Aspect : 0;

    public static string MemoryKeyOf(Tile tile) => tile.Tag is TileKeysOf keys ? keys.Memory
        : tile.Cover != null ? "cover|" + tile.Cover.Id + "|" + tile.Cover.Revision : TileKeys.Memory(tile.Path, tile.File.Size, tile.File.ModifiedFt, tile.CaseExact);

    // A tile was made from an original: the list learns the picture's shape (how many cells it takes) and, for a
    // file of an added folder, that a tile picture is now saved. Lists are swapped a few times a second at most,
    // however many tiles arrive, so the grid is laid out again in steps and not for every picture.
    void TileWasMade(TileMade made) {
        string path = made.Want.Path;
        string? folder = PathText.Parent(path);
        if (folder == null || closed) return;
        string name = PathText.NameOf(path);
        long size = made.Want.Size, modified = made.Want.ModifiedFt;
        bool saved = made.SavedBytes > 0;
        // Written down only for the volume that is really on that letter (see SameVolumeNow). A picture saved for
        // a disk that turned out to be another one is taken away again.
        StoredPath place = default;
        bool known = canWrite && model.Volumes.TryStore(folder, out place) && model.ShelfFor(place) != null && SameVolumeNow(folder, place);
        if (saved && !known) {
            if (made.Want.SaveTo != null) DeleteQuietly(made.Want.SaveTo);
            saved = false;
        }
        tileNotes.Enqueue((folder, new ListingBook.TileNote(name, size, modified, made.Width, made.Height, saved)));
        if (Interlocked.Exchange(ref tileNotesScheduled, 1) == 0) tileNotesTimer.Change(250, Timeout.Infinite);
        if (!known) return;
        cache.NoteTile(place, name, size, modified, made.Width, made.Height, saved ? made.Want.Tag as byte[] : null, made.SavedBytes, made.SavedWidth, made.SavedHeight)
            .ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        // The room the saved pictures may take is looked at again after every 64 MB of new ones, not only at the start.
        if (saved && Interlocked.Add(ref savedSinceTrim, made.SavedBytes) > 64L * 1024 * 1024) {
            Interlocked.Exchange(ref savedSinceTrim, 0);
            TrimSavedTiles();
        }
    }

    // Tile pictures that were read to be shown: their "last used" is moved up now and then, so the ones the person
    // keeps looking at are the last to go when room is needed.
    void FlushTouched() {
        Volatile.Write(ref touchScheduled, 0);
        if (!canWrite || touchedTiles.IsEmpty) return;
        var keys = new List<byte[]>();
        foreach (string hex in touchedTiles.Keys.ToList())
            if (touchedTiles.TryRemove(hex, out byte[]? key)) keys.Add(key);
        if (keys.Count > 0) cache.TouchTiles(keys).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    void FlushTileNotes() {
        Volatile.Write(ref tileNotesScheduled, 0);
        if (closed) return;
        var byFolder = new Dictionary<string, List<ListingBook.TileNote>>(StringComparer.OrdinalIgnoreCase);
        while (tileNotes.TryDequeue(out var one)) {
            if (!byFolder.TryGetValue(one.Folder, out var list)) byFolder[one.Folder] = list = new List<ListingBook.TileNote>();
            list.Add(one.Note);
        }
        foreach (var (folder, notes) in byFolder)
            // Laid over the list as it is at this very moment (a fresh reading of the disk may just have come in): a
            // note for a file that changed meanwhile no longer fits it and is dropped.
            Listings.Change(folder, now => now == null ? null : ListingBook.WithTiles(now, notes));
    }

    // ----- tile pictures made ahead of time -----

    long lastInputTick = Environment.TickCount64;
    readonly ConcurrentDictionary<string, Queue<TileWant>> aheadByLine = new(StringComparer.OrdinalIgnoreCase);
    long aheadFilledTick;

    /// <summary>The person did something: making tiles ahead waits another thirty seconds.</summary>
    public void NoteInput() => Volatile.Write(ref lastInputTick, Environment.TickCount64);

    // Asked by an idle slow worker of a drive. Tiles of added folders are made ahead only while nothing has been
    // done for thirty seconds and that drive was read within the last minute (a sleeping drive is never woken for
    // this: it is not asked whether it is awake either, since asking is what wakes it).
    TileWant? NextTileAhead(string line) {
        if (closed || !canWrite) return null;
        if (faceTiles != null) return NextTileForFaces(line);
        if (!AppState.Settings.Get(AppSettings.PremakeTiles)) return null;
        // (Not while a video plays, as the setting says:, 14.)
        if (Playing.Busy) return null;
        if (Environment.TickCount64 - Volatile.Read(ref lastInputTick) < 30000) return null;
        string probe = line.Length == 1 ? line + @":\" : line;
        if (!Disk.AwakeLately(probe)) return null;
        if (!aheadByLine.TryGetValue(line, out var queue) || queue.Count == 0) {
            if (Environment.TickCount64 - Volatile.Read(ref aheadFilledTick) < 5000) return null;
            Volatile.Write(ref aheadFilledTick, Environment.TickCount64);
            queue = new Queue<TileWant>();
            var now = model;
            foreach (var shelf in now.Shelf) {
                string? root = now.PathOf(shelf);
                if (root == null || !string.Equals(VolumeQueues.LineOf(root), line, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var listing in Listings.Tree(root)) {
                    foreach (var file in listing.Files) {
                        if (file.TileSaved || queue.Count >= 400) continue;
                        var tile = new Tile { Folder = listing.Path, File = file, CaseExact = listing.CaseSensitive };
                        var want = WantFor(tile, 0);
                        if (want.SaveTo != null && !Tiles.IsFailed(want.Key) && !Tiles.WantsScene(want.Key)) queue.Enqueue(want);
                    }
                    if (queue.Count >= 400) break;
                }
            }
            aheadByLine[line] = queue;
        }
        lock (queue) return queue.Count > 0 ? queue.Dequeue() : null;
    }

    // Past the limit, the saved tile pictures not used for longest are removed (covers never are).
    void TrimSavedTiles() {
        if (!canWrite) return;
        long limit = AppState.Settings.Get(AppSettings.TileCacheMb) * 1024L * 1024L;
        cache.TrimTiles(limit).ContinueWith(task => {
            if (!task.IsCompletedSuccessfully) { ErrorLog.Quiet(task.Exception!); return; }
            foreach (byte[] key in task.Result) DeleteQuietly(paths.TileFile(TileKeys.Hex(key)));
        }, TaskScheduler.Default);
    }

    /// <summary>The folder windows are all minimized: the pictures in memory are let go (they come back from C:). With
    /// <paramref name="giveBackMemory"/>, the memory is also given back to Windows at once (<see cref="GiveBackMemory"/>);
    /// while a large view is open it is not, so what the player has read ahead and its scenes are not pushed out to the
    /// page file.</summary>
    public void LetGoOfPictures(bool giveBackMemory = true) {
        Tiles.DropAll();
        if (giveBackMemory) GiveBackMemory();
    }

    /// <summary>All that is no longer used is collected and the program's memory given back to Windows, behind.</summary>
    public static void GiveBackMemory() =>
        _ = Task.Run(() => { GC.Collect(2, GCCollectionMode.Aggressive, true, true); WindowTools.TrimMemory(); });

    // ----- the whole computer, for the "no cover yet" collection -----

    /// <summary>How looking through the whole computer stands.</summary>
    /// <param name="Generation">Counts the looks that finished: a page that shows an older one has something new to take in.</param>
    public sealed record ComputerState(bool Running, bool HasList, bool Stopped, int FoldersSeen, int PictureFolders, bool FromEverything, int Generation);

    readonly Lock scanGate = new();
    volatile IReadOnlyList<FolderListing> computer = [];
    CancellationTokenSource? scanStop;
    ScanProgress? scanProgress;
    bool scanRunning, scanHasList, scanStopped;
    long scanReadTick;
    int scanGeneration, scanFinished;
    readonly UiSignal computerSignal;

    /// <summary>The whole-computer list changed, or its progress moved. Raised on the screen thread.</summary>
    public event Action? ComputerChanged;
    /// <summary>For the checks: the drives to look through, instead of this computer's own.</summary>
    public Func<List<string>>? ScanRootsForChecks { get; set; }

    public ComputerState Computer {
        get {
            lock (scanGate) {
                var p = scanProgress;
                return new ComputerState(scanRunning, scanHasList, scanStopped, p?.Folders ?? 0, scanHasList && !scanRunning ? computer.Count : p?.PictureFolders ?? 0,
                    p?.FromEverything ?? false, scanFinished);
            }
        }
    }

    /// <summary>The folders found on the whole computer that are not inside a folder added to GanJik (those come
    /// from what is remembered) and that the person did not leave out.</summary>
    public IEnumerable<FolderListing> ComputerListings() {
        var now = model;
        foreach (var listing in computer)
            if (now.ShelfFor(listing.Path) == null) yield return listing;
    }

    /// <summary>
    /// Looks through the whole computer, behind, unless a list fresh enough is there already. It goes on when the
    /// page is left; [Stop] ends it and keeps what was found. A stopped list stays as it is until asked again.
    /// </summary>
    public void ScanComputer(bool again = false) {
        var settings = AppState.Settings;
        int mine;
        CancellationToken stop;
        ScanProgress progress;
        lock (scanGate) {
            if (scanRunning) return;
            int minutes = settings.Get(AppSettings.UncoveredRecheckMinutes);
            bool fresh = scanHasList && (scanStopped || minutes == 0 || Environment.TickCount64 - scanReadTick < minutes * 60000L);
            if (!again && fresh) return;
            scanRunning = true;
            scanStopped = false;
            scanStop = new CancellationTokenSource();
            scanProgress = progress = new ScanProgress();
            mine = ++scanGeneration;
            stop = scanStop.Token;
        }
        bool removable = settings.Get(AppSettings.UncoveredRemovable), network = settings.Get(AppSettings.UncoveredNetwork);
        var now = model;
        string own = paths.Root;
        var leftOut = now.Shelf.Where(f => f.OffUncovered).Select(f => now.PathOf(f)).Where(p => p != null).Select(p => p!).ToList();
        var request = new ScanRequest {
            Hidden = settings.Get(AppSettings.UncoveredHidden), SkipSystem = settings.Get(AppSettings.UncoveredSkipSystem),
            AskEverything = ScanRootsForChecks == null,
            // (The old app's drivesAtOnce and workersPerDrive: the person's to set, 1 and 4 at first.)
            RootsAtOnce = settings.Get(AppSettings.UncoveredDrives), WorkersPerRoot = settings.Get(AppSettings.UncoveredWorkers),
            // GanJik's own records (covers, tile pictures) and the added folders the person took out of this collection.
            Excluded = path => PathText.IsUnder(path, own) || leftOut.Any(left => PathText.IsUnder(path, left)),
        };
        var job = Jobs.Start(JobKind2.Crawl, FolderTexts.CrawlJob.Now, doing: FolderTexts.DoingCrawl.Now);
        var ticker = new Timer(_ => { job.Report(-1, FolderTexts.Crawling.Format(progress.Folders, progress.PictureFolders)); computerSignal.Raise(); }, null, 400, 400);
        job.Stop.Register(() => { try { scanStop?.Cancel(); } catch (ObjectDisposedException) { } });
        _ = Task.Factory.StartNew(() => {
            List<FolderListing> found;
            try {
                // The roots are found here, off the screen thread: asking a network drive can take seconds.
                var roots = ScanRootsForChecks?.Invoke() ?? new List<string>();
                // (Windows calls an external hard disk "fixed": what can be taken out is told from the list of devices.)
                IReadOnlyList<DriveDevice> outside = [];
                if (!removable && ScanRootsForChecks == null) try { outside = ReadDevices(); } catch (Exception problem) { ErrorLog.Quiet(problem); outside = Devices; }
                if (ScanRootsForChecks == null)
                    foreach (string letter in DriveLetters()) {
                        if (outside.Any(d => d.Letters.Contains(letter, StringComparer.OrdinalIgnoreCase))) continue;
                        var kind = Volumes.KindOf(letter);
                        if (kind == Volumes.LetterKind.Fixed || kind == Volumes.LetterKind.Removable && removable || kind == Volumes.LetterKind.Network && network)
                            roots.Add(letter + @":\");
                    }
                found = ComputerScan.Run(new ScanRequest {
                    Roots = roots, Hidden = request.Hidden, SkipSystem = request.SkipSystem, Excluded = request.Excluded, AskEverything = request.AskEverything,
                    RootsAtOnce = request.RootsAtOnce, WorkersPerRoot = request.WorkersPerRoot,
                }, progress, stop);
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                found = new List<FolderListing>();
            }
            ticker.Dispose();
            lock (scanGate) {
                if (mine == scanGeneration) {
                    computer = found;
                    scanHasList = true;
                    scanStopped = stop.IsCancellationRequested;
                    scanReadTick = Environment.TickCount64;
                    scanRunning = false;
                    scanFinished++;
                }
            }
            if (stop.IsCancellationRequested) job.Cancelled(); else job.Done(FolderTexts.CrawlDone.Format(found.Count));
            computerSignal.Raise();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        computerSignal.Raise();
    }

    public void StopScan() {
        lock (scanGate) { try { scanStop?.Cancel(); } catch (ObjectDisposedException) { } }
    }

    /// <summary>Which range the "no cover yet" collection uses now: the added folders, unless the person chose the whole computer.</summary>
    public bool UncoveredUsesComputer => AppState.Settings.Get(AppSettings.UncoveredRange) == AppSettings.UncoveredComputer;

    // ----- watching the folders on screen -----

    sealed class Watch {
        public required string Path;
        public bool Under;
        public volatile FileSystemWatcher? Watcher;
        public int Users;
        public Timer? Soon;
        public readonly ConcurrentDictionary<string, byte> Changed = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Watches a folder that is on screen (with everything under it when the page gathers subfolders): when
    /// another program adds, removes or renames a file there, that folder alone is read again. If Windows says it
    /// lost track (too many changes at once), the folder is read again whole.
    /// Call <see cref="Unwatch"/> when the page is left.
    /// </summary>
    public void WatchFolder(string folder, bool withSubfolders) {
        string path = PathText.TrimEnd(folder);
        var watch = watches.GetOrAdd(path + (withSubfolders ? "|*" : ""), _ => new Watch { Path = path, Under = withSubfolders });
        if (Interlocked.Increment(ref watch.Users) != 1) return;
        StartWatching(watch);
    }

    void StartWatching(Watch watch) {
        string path = watch.Path;
        bool withSubfolders = watch.Under;
        _ = Disk.Run(path, WorkRank.Soon, () => {
            if (closed || Volatile.Read(ref watch.Users) <= 0) return;
            FileSystemWatcher? pending = null;
            try {
                var watcher = pending = new FileSystemWatcher(path) {
                    IncludeSubdirectories = withSubfolders, InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                void Touched(string? full) {
                    string? parent = full == null ? null : PathText.Parent(full);
                    // Many changes in a row (a copy in progress) are read once, a moment after the last of them.
                    lock (watch) {
                        if (closed || Volatile.Read(ref watch.Users) <= 0) return;
                        watch.Changed[parent ?? path] = 0;
                        watch.Soon ??= new Timer(_ => Flush(watch, path), null, Timeout.Infinite, Timeout.Infinite);
                        watch.Soon.Change(400, Timeout.Infinite);
                    }
                }
                watcher.Created += (_, e) => Touched(e.FullPath);
                watcher.Deleted += (_, e) => Touched(e.FullPath);
                watcher.Changed += (_, e) => Touched(e.FullPath);
                watcher.Renamed += (_, e) => { Touched(e.FullPath); Touched(e.OldFullPath); };
                watcher.Error += (_, _) => Touched(null);
                watcher.EnableRaisingEvents = true;
                lock (watch) {
                    if (Volatile.Read(ref watch.Users) > 0 && !closed && watch.Watcher == null) {
                        watch.Watcher = watcher;
                        pending = null;
                    }
                }
            } catch (Exception problem) when (problem is IOException or ArgumentException or UnauthorizedAccessException) {
                // A folder that can't be watched (a network place that does not tell, a drive that left) is simply
                // read again when the person presses F5.
            } finally { pending?.Dispose(); }
        });
    }

    void Flush(Watch watch, string root) {
        if (closed) return;
        foreach (string folder in watch.Changed.Keys.ToList()) {
            if (closed || Volatile.Read(ref watch.Users) <= 0) return;
            watch.Changed.TryRemove(folder, out _);
            // Only folders the program holds a list of matter: a new subfolder shows up through its parent's list.
            if (Listings.Find(folder) != null || PathText.Same(folder, root)) Open(folder, WorkRank.Soon, fresh: true);
        }
    }

    /// <summary>For the checks: what is being watched now ("path" or "path|*" with everything under it).</summary>
    internal IReadOnlyCollection<string> WatchedForChecks => watches.Keys.ToList();

    public void Unwatch(string folder, bool withSubfolders) {
        string key = PathText.TrimEnd(folder) + (withSubfolders ? "|*" : "");
        if (!watches.TryGetValue(key, out var watch) || Interlocked.Decrement(ref watch.Users) > 0) return;
        watches.TryRemove(key, out _);
        ReleaseWatch(watch);
    }

    static FileSystemWatcher? DetachWatcher(Watch watch) {
        lock (watch) {
            var watcher = watch.Watcher;
            watch.Watcher = null;
            watch.Soon?.Dispose();
            watch.Soon = null;
            return watcher;
        }
    }

    static void ReleaseWatch(Watch watch) {
        if (DetachWatcher(watch) is { } watcher) _ = Task.Run(watcher.Dispose);
    }

    // ----- end -----

    /// <summary>Stops everything behind. The stores are closed by whoever opened them.</summary>
    public void Close() {
        closed = true;
        similar?.Stop();
        CloseFaces();
        try { sweepStop.Cancel(); } catch (ObjectDisposedException) { }
        drivesTimer?.Dispose();
        tileNotesTimer.Dispose();
        touchTimer.Dispose();
        foreach (long id in spaces.Keys) SaveSpace(id, always: true);
        FlushTouched();
        StopScan();
        Jobs.CancelAll();
        foreach (var watch in watches.Values) ReleaseWatch(watch);
        TilePlayer.Dispose();
        Tiles.Dispose();
        Disk.Dispose();
    }
}

/// <summary>
/// "Something changed", told to the screen thread once however often it is raised: the worker only sets a mark,
/// and the screen takes it when it next has a moment, below input in priority. A burst of news never fills the
/// screen thread's line.
/// </summary>
public sealed class UiSignal {
    readonly Action onScreen;
    int pending;

    public UiSignal(Action onScreen) { this.onScreen = onScreen; }

    public void Raise() {
        if (Interlocked.Exchange(ref pending, 1) != 0) return;
        Dispatcher.UIThread.Post(() => {
            Volatile.Write(ref pending, 0);
            onScreen();
        }, DispatcherPriority.Background);
    }
}
