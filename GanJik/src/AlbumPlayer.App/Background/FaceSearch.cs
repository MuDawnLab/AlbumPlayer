using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Channels;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;

namespace AlbumPlayer.App.Background;

/// <summary>
/// Finding people by face, behind its window (the old app's FaceWindow and FaceScan without the screen): which pictures there
/// are to look at, looking at those not looked at yet, what was found, and what the person says of it. Looked at are pictures
/// that are on C: already (thumbnails, and the tiles of files without one): no drive of the person's is read, except when they
/// ask for the tiles that are still missing. The faces are found by a copy of the program, one picture at a time, behind
/// everything, and none while a video plays. It begins only when the person presses the button.
/// Lives as long as the window is open. What it holds is the screen thread's, except the reading and finding themselves.
/// </summary>
public sealed class FaceSearch {
    readonly Catalog catalog;
    readonly LibraryStore library;
    readonly CacheStore cache;
    readonly UiSignal signal;

    internal FaceSearch(Catalog catalog, LibraryStore library, CacheStore cache) {
        this.catalog = catalog;
        this.library = library;
        this.cache = cache;
        signal = new UiSignal(() => { if (!closed) Changed?.Invoke(); });
    }

    /// <summary>The words or the buttons changed (on the screen thread).</summary>
    public event Action? Changed;
    /// <summary>There are other faces now, or something else is said of them (on the screen thread).</summary>
    public event Action? FacesChanged;

    // ----- how things stand (screen thread) -----

    volatile bool closed;
    public bool Loading { get; private set; } = true;
    /// <summary>Pictures are being looked at, or missing tiles made.</summary>
    public bool Busy => stop != null;
    /// <summary>It waits because a video plays.</summary>
    public bool Resting { get; private set; }
    /// <summary>Why it can't be done here at all, or why it ended; null.</summary>
    public string? Problem { get; private set; }
    /// <summary>What was found before can't be read (damaged, or written by a newer version): it can only be deleted.</summary>
    public bool Closed { get; private set; }
    /// <summary>The models are beside the program.</summary>
    public bool Available { get; private set; } = true;
    /// <summary>The pictures there are to look at: thumbnails first, then tiles.</summary>
    public int Pictures { get; private set; }
    public int Unread => unread.Count;
    /// <summary>Some picture was looked at.</summary>
    public bool Any => pictures.Count > 0;
    /// <summary>Files in added folders that have no tile picture on C: yet, on drives that are here, and on others.</summary>
    public int Missing => missing.Count;
    public int MissingAway { get; private set; }
    /// <summary>While it runs: how many pictures were looked at, of how many, and how many faces that gave.</summary>
    public int Done { get; private set; }
    public int Total { get; private set; }
    public int Found { get; private set; }
    /// <summary>While missing tiles are made: how many had their turn, of how many (0: none are made).</summary>
    public int TilesDone { get; private set; }
    public int TilesTotal { get; private set; }

    List<FacePicture> pictures = new();              // everything that was looked at, hidden or not
    List<FacePicture> unread = new();
    List<TileWant> missing = new();
    readonly HashSet<string> givenUp = new(StringComparer.Ordinal);   // pictures and files nothing could be read from in this run
    Dictionary<FacePicture, List<FacePicture>> earlier = new();       // an unread picture → what was found in it before it changed
    Dictionary<(long, string), List<FacePicture>> stale = new();      // a place → what was found there in a file that is another one now
    Dictionary<long, List<FacePicture>> waiting = new();              // a file that got thumbnails → what was said of faces in its tile
    FaceNumbers numbers = new();
    public FaceNumbers Numbers => numbers;
    CancellationTokenSource? stop;
    JobRegistry.Handle? job;
    FaceStore? store;

    /// <summary>The faces that show, in the order they are grouped in (thumbnails by their number, then tiles).</summary>
    public List<FaceInfo> Faces() {
        var all = new List<FaceInfo>();
        foreach (var p in pictures) if (p.Current) foreach (var f in p.Faces) if (p.Shows(f)) all.Add(f);
        return all;
    }

    public int FaceCount { get; private set; }
    void CountFaces() => FaceCount = pictures.Sum(p => p.Current ? p.Faces.Count(p.Shows) : 0);

    void Tell() => signal.Raise();

    /// <summary>For the checks: where the models are.</summary>
    internal static string ModelFolder { get; set; } = FaceEngine.DefaultFolder;

    // ----- how alike two faces must be (a number beside the records, in a file of its own as in the old app) -----

    public const double DefaultLikeness = 0.36;

    // Older records stored the threshold separately. An explicit reset in the settings takes precedence.
    internal static SettingsSnapshot WithStoredLikeness(AppPaths paths, SettingsSnapshot settings) {
        var def = AppSettings.MathFaceLikeness;
        if (settings.Stored(def.Key) != null) return settings;
        try {
            string file = paths.FaceLikenessFile;
            if (File.Exists(file) && double.TryParse(File.ReadAllText(file).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double saved)
                && saved >= def.Min && saved <= def.Max) return settings.With(def, saved);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return settings;
    }

    static readonly Lock likenessLock = new();
    static long latestWrite;
    internal static Task SaveLikeness(AppPaths paths, double value) {
        long ticket = Interlocked.Increment(ref latestWrite);
        return Task.Run(() => {
            lock (likenessLock) {
                if (ticket != Volatile.Read(ref latestWrite)) return;
                try { File.WriteAllText(paths.FaceLikenessFile, value.ToString("0.00", CultureInfo.InvariantCulture)); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            }
        });
    }

    // ----- what there is -----

    sealed class Plan {
        public List<FacePicture> Pictures = new(), Unread = new();
        public List<TileWant> Missing = new();
        public List<long> Orphans = new();
        public List<FacePicture> Moved = new();
        public Dictionary<FacePicture, List<FacePicture>> Earlier = new();
        public Dictionary<(long, string), List<FacePicture>> Stale = new();
        public Dictionary<long, List<FacePicture>> Waiting = new();
        public int Wanted, Away;
        public FaceNumbers? Numbers;
    }

    int loads;
    bool loadAgain, loadingNow;
    DispatcherTimer? soon;

    /// <summary>Files or tags changed elsewhere: what there is is looked at again in a moment (not while it runs: then when it ends).</summary>
    internal void LoadSoon() {
        if (closed) return;
        if (soon == null) { soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; soon.Tick += (_, _) => { soon.Stop(); if (!closed && !Busy) _ = Load(); }; }
        soon.Stop();
        soon.Start();
    }

    /// <summary>Reads what was found before and works out which pictures there are to look at, from what is in memory.</summary>
    public async Task Load() {
        IoGuard.AssertOnUi();
        if (closed) return;
        if (loadingNow) { loadAgain = true; return; }
        loadingNow = true;
        int mine = ++loads;
        Loading = true;
        Tell();
        Plan? plan = null;
        string? problem = null;
        bool shut = false, available = true;
        try {
            (plan, shut, available) = await Task.Run(async () => {
                bool there = FaceEngine.Available(ModelFolder);
                // Right after the start the remembered lists of the added folders may not be in memory yet.
                for (int i = 0; i < 300 && !catalog.RestLoaded && !closed; i++) await Task.Delay(100).ConfigureAwait(false);
                store = await catalog.FaceStoreNow(make: false).ConfigureAwait(false);
                var state = store == null ? DbOpenState.Ready : await store.Opened.ConfigureAwait(false);
                if (state != DbOpenState.Ready) return (null, true, there);
                var (rows, found) = store == null ? (new List<FacePicture>(), new FaceNumbers()) : await store.Load().ConfigureAwait(false);
                var made = await MakePlan(rows, found).ConfigureAwait(false);
                if (store != null) {
                    if (made.Orphans.Count > 0) await store.Delete(made.Orphans).ConfigureAwait(false);
                    if (made.Moved.Count > 0) await store.SavePlaces(made.Moved).ConfigureAwait(false);
                }
                return ((Plan?)made, false, there);
            });
        } catch (Exception failed) when (failed is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException) {
            ErrorLog.Quiet(failed);
            problem = failed.Message;
        }
        loadingNow = false;
        if (closed || mine != loads) return;
        if (loadAgain) { loadAgain = false; await Load(); return; }
        Loading = false;
        Available = available;
        Closed = shut;
        Problem = problem;
        if (plan != null) {
            pictures = plan.Pictures;
            unread = plan.Unread.Where(p => !givenUp.Contains(KeyOf(p))).ToList();
            missing = plan.Missing.Where(w => !givenUp.Contains(w.Key)).ToList();
            numbers = plan.Numbers!;
            (earlier, stale, waiting) = (plan.Earlier, plan.Stale, plan.Waiting);
            Pictures = plan.Wanted;
            MissingAway = plan.Away;
        }
        CountFaces();
        Tell();
        FacesChanged?.Invoke();
    }

    static string KeyOf(FacePicture p) => p.Kind == FacePictureKind.Cover ? "c" + p.CoverId.ToString(CultureInfo.InvariantCulture) + "." + p.Revision.ToString(CultureInfo.InvariantCulture)
        : p.Place.VolumeId.ToString(CultureInfo.InvariantCulture) + "|" + p.Place.Path.ToUpperInvariant() + "|" + p.Size.ToString(CultureInfo.InvariantCulture) + "|" + p.ModifiedFt.ToString(CultureInfo.InvariantCulture);

    // A place as a key: in a folder that tells names apart by case, the name exactly.
    static (long, string) PlaceKey(StoredPath place, bool caseExact) => (place.VolumeId, caseExact ? "=" + place.Path : place.Path.ToUpperInvariant());

    async Task<Plan> MakePlan(List<FacePicture> rows, FaceNumbers found) {
        IoGuard.AssertOffUi();
        var now = catalog.Model;
        var plan = new Plan { Numbers = found };
        var covers = new Dictionary<long, FacePicture>();
        var tiles = new Dictionary<(long, string), List<FacePicture>>();
        foreach (var row in rows) {
            if (row.Kind == FacePictureKind.Cover) {
                // A thumbnail that is gone for good: what was found in it goes too.
                if (now.Cover(row.CoverId) == null) { plan.Orphans.Add(row.Id); continue; }
                covers[row.CoverId] = row;
                continue;
            }
            // A file with a record is where its record says, wherever it was moved and by whom.
            if (row.ItemId != 0) {
                if (now.Item(row.ItemId) is not { } item) { row.ItemId = 0; plan.Moved.Add(row); }
                else if (!item.Place.Equals(row.Place) || item.CaseExact != row.CaseExact) { row.Place = item.Place; row.CaseExact = item.CaseExact; plan.Moved.Add(row); }
            }
            var key = PlaceKey(row.Place, row.CaseExact);
            if (!tiles.TryGetValue(key, out var same)) tiles[key] = same = new List<FacePicture>(1);
            same.Add(row);
        }
        bool oldCovers = now.Made.HasOld && !AppState.Settings.Get(AppSettings.OldCoverTiles);

        // ㉠ The thumbnails that show, also of files whose drive is away.
        foreach (var item in now.Items.OrderBy(i => i.Id)) {
            if (item.RecycledUtc != 0) continue;
            var shown = now.ShownCoversOf(item.Id);
            foreach (var cover in shown) {
                bool known = covers.TryGetValue(cover.Id, out var row) && row.Revision == cover.Revision;
                var p = known ? row! : new FacePicture { Kind = FacePictureKind.Cover, CoverId = cover.Id, Revision = cover.Revision };
                Set(p, item, now);
                p.File = catalog.Paths.CoverFile(cover.Id, cover.Revision);
                p.Trim = CoverTrim.Of(cover);
                (known ? plan.Pictures : plan.Unread).Add(p);
                if (!known && row != null) plan.Earlier[p] = [row];
                plan.Wanted++;
            }
            // What was found in the file's tile before it had a thumbnail: only what somebody said something of still shows.
            if (shown.Count > 0 && tiles.TryGetValue(PlaceKey(item.Place, item.CaseExact), out var before))
                foreach (var p in before) {
                    Set(p, item, now);
                    p.File = TileOf(p);
                    p.Covered = true;
                    p.Current = p.Faces.Any(f => f.Judged && !f.Handed);
                    if (!p.Current) continue;
                    if (!plan.Waiting.TryGetValue(item.Id, out var list)) plan.Waiting[item.Id] = list = new List<FacePicture>(1);
                    list.Add(p);
                }
        }

        // ㉡ The tiles of the files without one, in the added folders.
        var outermost = now.OutermostShelf().Where(f => !f.Hidden).ToList();
        void Look(StoredPath folder, string? path, IReadOnlyList<FileEntry> files, bool caseSensitive) {
            foreach (var file in files) {
                if (!FileKinds.IsMedia(file.Kind)) continue;
                var place = folder.Child(file.Name);
                string? full = path == null ? null : PathText.Join(path, file.Name);
                if (full != null && catalog.IsGoing(full)) continue;
                var item = now.ItemAt(place, caseSensitive);
                if (item != null) {
                    // (A file with thumbnails was looked at above; one whose thumbnails are all hidden is not looked at at all.)
                    if (now.AllCoversOf(item.Id).Any(c => c.TrashedUtc == 0)) continue;
                    if (oldCovers && now.Made.ByItem(item.Id) is { How: MadeHow.OldApp } && FaceOwner(item.Id) != item.Id) continue;
                }
                long FaceOwner(long id) => Catalog.FaceOwner(now, id);
                tiles.TryGetValue(PlaceKey(place, caseSensitive), out var known);
                var row = known?.FirstOrDefault(p => p.Size == file.Size && p.ModifiedFt == file.ModifiedFt);
                byte[] key = TileKeys.For(place, file.Size, file.ModifiedFt, caseSensitive);
                if (row == null && known != null) plan.Stale[PlaceKey(place, caseSensitive)] = known;
                if (row == null && !file.TileSaved) {
                    if (path == null) plan.Away++;
                    else if (catalog.WantFor(new Tile { Folder = path, File = file, CaseExact = caseSensitive }, 0) is { SaveTo: not null } want) plan.Missing.Add(want);
                    continue;
                }
                var p = row ?? new FacePicture { Kind = FacePictureKind.Tile, Place = place, CaseExact = caseSensitive, Size = file.Size, ModifiedFt = file.ModifiedFt };
                // (After the file was moved its tile's picture has another name; until that is there the old one is shown.)
                if (file.TileSaved) p.TileKey = key;
                p.ItemId = item?.Id ?? p.ItemId;
                Set(p, item, now);
                p.Name = file.Name;
                p.Path = full;
                p.File = TileOf(p);
                (row != null ? plan.Pictures : plan.Unread).Add(p);
                if (row == null && known != null) plan.Earlier[p] = known;
                plan.Wanted++;
            }
        }
        foreach (var shelf in outermost) {
            if (now.PathOf(shelf) is not { } root) continue;
            foreach (var listing in catalog.Listings.Tree(root))
                if (now.Volumes.TryStore(listing.Path, out var place)) Look(place, listing.Path, listing.Files, listing.CaseSensitive);
        }
        // Folders on a drive that is away: their lists are on C: too, and so are the pictures of their tiles.
        foreach (var shelf in now.Shelf) {
            if (now.PathOf(shelf) != null || !outermost.Any(o => shelf.Place.IsUnder(o.Place))) continue;
            foreach (var folder in await cache.LoadFolders(shelf.Id).ConfigureAwait(false))
                Look(folder.Place, null, CacheStore.ListingOf(@"?:" + folder.Place.Path, folder).Files, folder.CaseSensitive);
        }

        // The rest of what was found: of hidden and deleted thumbnails, and of files that are not there (any more). It does not
        // show; what was said of it stays. Of files that are certainly gone, and of which nothing was said, it goes.
        var current = plan.Pictures.ToHashSet();
        foreach (var row in rows) {
            if (current.Contains(row) || plan.Orphans.Contains(row.Id)) continue;
            if (row.Covered) { plan.Pictures.Add(row); continue; }
            if (row.Kind == FacePictureKind.Cover) {
                if (now.Cover(row.CoverId) is { } cover && now.Item(cover.ItemId) is { } item) Set(row, item, now);
            } else {
                var item = now.ItemAt(row.Place, row.CaseExact);
                if (item != null) Set(row, item, now); else (row.Name, row.Path) = (row.Place.Name, now.Volumes.FullPath(row.Place));
                string? folder = now.Volumes.FullPath(row.Place.Parent);
                if (item == null && !row.Faces.Any(f => f.Judged) && folder != null && catalog.Listings.Find(folder) is { Remembered: false } listing
                    && !listing.Files.Any(f => string.Equals(f.Name, row.Place.Name, listing.NameComparison))) { plan.Orphans.Add(row.Id); continue; }
            }
            row.Current = false;
            plan.Pictures.Add(row);
        }
        // In the order they are grouped in: thumbnails, then tiles.
        plan.Pictures = plan.Pictures.OrderBy(p => p.Kind).ThenBy(p => p.Kind == FacePictureKind.Cover ? p.CoverId : p.Id).ToList();
        return plan;
    }

    static void Set(FacePicture p, ItemRecord? item, LibraryModel now) {
        p.Current = true;
        p.Covered = false;
        if (item == null) { p.Owner = 0; return; }
        p.Owner = Catalog.FaceOwner(now, item.Id);
        p.Name = item.Place.Name;
        p.Path = now.PathOf(item);
        if (p.Kind == FacePictureKind.Tile) p.ItemId = item.Id;
    }

    string TileOf(FacePicture p) => p.TileKey == null ? "" : catalog.Paths.TileFile(TileKeys.Hex(p.TileKey));

    // ----- looking for faces -----

    /// <summary>[Find faces]: the pictures that were not looked at yet, thumbnails first.</summary>
    public void Start() => Run(withMissing: false);
    /// <summary>[Find these too]: tile pictures are made for the files that have none, and looked at as they come.</summary>
    public void StartMissing() => Run(withMissing: true);

    public void Stop() {
        var s = stop;
        // (Cancelling ends the copy of the program: never on the screen thread.)
        if (s != null) Task.Run(() => { try { s.Cancel(); } catch (ObjectDisposedException) { } });
    }

    async void Run(bool withMissing) {
        IoGuard.AssertOnUi();
        if (Busy || Loading || closed || Closed || !Available || unread.Count == 0 && !(withMissing && missing.Count > 0)) return;
        var handle = job = catalog.Jobs.Start(JobKind2.Faces, FaceTexts.JobTitle.Now, doing: FaceTexts.Doing.Now);
        var source = stop = CancellationTokenSource.CreateLinkedTokenSource(handle.Stop);
        var todo = unread.ToList();
        var wants = withMissing ? missing.ToList() : [];
        (Done, Total, Found, Problem, TilesDone, TilesTotal) = (0, todo.Count, 0, null, 0, wants.Count);
        Tell();
        string? error = null;
        try { await Task.Run(() => Find(todo, wants, handle, source.Token)); }
        catch (OperationCanceledException) { }
        catch (Exception problem) { ErrorLog.Quiet(problem); error = problem is FaceProblem ? FaceTexts.Stopped.Now : problem.Message; }
        if (error != null) handle.Failed(error); else if (source.IsCancellationRequested) handle.Cancelled(); else handle.Done();
        stop = null;
        job = null;
        source.Dispose();
        (TilesDone, TilesTotal) = (0, 0);
        Resting = false;
        if (closed) { LetGo(); return; }
        // (The lists learn of tiles that were just made a moment later.)
        if (wants.Count > 0) { Loading = true; Tell(); await Task.Delay(400); if (closed) { LetGo(); return; } }
        await Load();
        Problem = error ?? Problem;
        Tell();
    }

    sealed class FaceProblem(string what) : Exception(what);

    // On a worker. Pictures come out of a line that those whose tile was just made are put into as well.
    async Task Find(List<FacePicture> todo, List<TileWant> wants, JobRegistry.Handle handle, CancellationToken token) {
        IoGuard.AssertOffUi();
        var db = await catalog.FaceStoreNow(make: true).ConfigureAwait(false);
        if (db == null || await db.Opened.ConfigureAwait(false) != DbOpenState.Ready) throw new IOException(FaceTexts.CantOpen.Now);
        store = db;
        var line = Channel.CreateUnbounded<FacePicture>();
        foreach (var p in todo) line.Writer.TryWrite(p);
        Task tiles = Task.CompletedTask;
        if (wants.Count > 0) tiles = Task.Run(() => MakeMissing(wants, line.Writer, token), CancellationToken.None);
        else line.Writer.TryComplete();
        var old = await OldNames(todo).ConfigureAwait(false);
        // (These rows, also when the window is closed meanwhile.)
        var rows = numbers;
        var batch = new List<FacePicture>();
        var saved = Stopwatch.StartNew();
        Child? child = null;
        int done = 0, failures = 0;
        async Task Keep() {
            if (batch.Count == 0) return;
            var some = batch;
            batch = new List<FacePicture>();
            await KeepFound(db, some, rows, old).ConfigureAwait(false);
        }
        void Say() {
            int at = done;
            Dispatcher.UIThread.Post(() => {
                Done = at;
                Total = Math.Max(Total, at);
                handle.Report(Total + TilesTotal == 0 ? -1 : Math.Min(1, (at + TilesDone) / (double)(Total + TilesTotal)), FaceTexts.JobDetail.Format(Total, at, Found));
                Tell();
            }, DispatcherPriority.Background);
        }
        try {
            while (true) {
                token.ThrowIfCancellationRequested();
                if (catalog.Playing.Busy) {
                    // Somebody watches: the copy of the program goes (with its memory), and it goes on when nothing plays.
                    child?.Dispose();
                    child = null;
                    await Keep().ConfigureAwait(false);
                    Rest(true);
                    handle.Waiting(MakeTexts.WhilePlaying.Now);
                    await catalog.Playing.WhenFree().WaitAsync(token).ConfigureAwait(false);
                    Rest(false);
                    handle.Report(Total + TilesTotal == 0 ? -1 : Math.Min(1, (Done + TilesDone) / (double)(Total + TilesTotal)), FaceTexts.JobDetail.Format(Total, Done, Found));
                    continue;
                }
                if (!line.Reader.TryRead(out var picture)) {
                    await Keep().ConfigureAwait(false);
                    // (Nothing to do for a while: the copy of the program goes meanwhile.)
                    var more = line.Reader.WaitToReadAsync(token).AsTask();
                    if (await Task.WhenAny(more, Task.Delay(8000, token)).ConfigureAwait(false) != more) { child?.Dispose(); child = null; }
                    if (!await more.ConfigureAwait(false)) break;
                    continue;
                }
                List<FoundFace>? faces = null;
                bool ended = false;
                try {
                    child ??= await Child.Begin(catalog.Paths, token).ConfigureAwait(false);
                    faces = await child.Look(picture.File, picture.Trim, token).ConfigureAwait(false);
                    failures = 0;
                } catch (ChildEnded problem) {
                    // This picture ended the copy of the program: it is left out this time and the rest carries on. When it does
                    // not even start, or one after another ends it, it is given up.
                    ErrorLog.Quiet(problem);
                    child?.Dispose();
                    child = null;
                    ended = true;
                    if (++failures >= 3) throw new FaceProblem(problem.Message);
                }
                done++;
                // A picture that couldn't be read stays unread, so the next search tries it again.
                if (faces == null) { string key = KeyOf(picture); if (ended || picture.Kind == FacePictureKind.Tile) Dispatcher.UIThread.Post(() => givenUp.Add(key)); }
                else {
                    foreach (var f in faces) picture.Faces.Add(new FaceInfo { Picture = picture, X = f.X, Y = f.Y, W = f.W, H = f.H, Score = f.Score, Row = rows.Add(f.Vector) });
                    batch.Add(picture);
                }
                if (batch.Count >= 200 || saved.ElapsedMilliseconds > 1500) { Say(); await Keep().ConfigureAwait(false); saved.Restart(); }
            }
            await tiles.ConfigureAwait(false);
        } finally {
            child?.Dispose();
            line.Writer.TryComplete();
            try { await Keep().ConfigureAwait(false); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
    }

    void Rest(bool on) => Dispatcher.UIThread.Post(() => { Resting = on && Busy; Tell(); });

    // Pictures that were just looked at: what was said of the same faces before goes on to them, they are written down, and
    // they are among the pictures from now on.
    async Task KeepFound(FaceStore db, List<FacePicture> found, FaceNumbers rows, Dictionary<long, OldFaces.Record> old) {
        var named = await Task.Run(() => found.Where(p => p.Kind == FacePictureKind.Cover && p.Faces.Count > 0 && old.ContainsKey(p.CoverId))
            .Select(p => (Picture: p, Old: OldFaces.Read(old[p.CoverId]))).Where(x => x.Old is { Count: > 0 }).ToList()).ConfigureAwait(false);
        var (gone, handed) = await Dispatcher.UIThread.InvokeAsync(() => Carry(found, rows, named));
        await db.Add(found, rows, gone).ConfigureAwait(false);
        if (handed.Count > 0) await db.SaveJudged(handed.Select(Said).ToList()).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() => {
            if (closed) return;
            var went = gone.ToHashSet();
            if (went.Count > 0) pictures.RemoveAll(p => went.Contains(p.Id));
            pictures.AddRange(found);
            var looked = found.ToHashSet();
            unread.RemoveAll(looked.Contains);
            Found += found.Sum(p => p.Faces.Count);
            FaceCount += found.Sum(p => p.Faces.Count(p.Shows));
            FoundSome?.Invoke();
            Tell();
        }, DispatcherPriority.Background);
    }

    /// <summary>More faces were found while it goes on (screen thread).</summary>
    public event Action? FoundSome;

    static (long, string, string, bool) Said(FaceInfo f) => (f.Id, f.Name, FaceText.Join(f.Not), f.Handed);

    // On the screen thread (what was said of faces is its). Comes back: the rows these take the place of, and the faces that
    // handed what was said of them on.
    (List<long> Gone, List<FaceInfo> Handed) Carry(List<FacePicture> found, FaceNumbers rows, List<(FacePicture Picture, List<OldFaces.OldFace>? Old)> named) {
        var gone = new List<long>();
        var handed = new List<FaceInfo>();
        foreach (var p in found) {
            // The thumbnail was made again, or the file changed: what was found before goes.
            if (earlier.Remove(p, out var before) || p.Kind == FacePictureKind.Tile && stale.Remove(PlaceKey(p.Place, p.CaseExact), out before)) {
                Hand(before.SelectMany(r => r.Faces).Where(f => f.Judged && !f.Handed).ToList(), p.Faces);
                gone.AddRange(before.Select(r => r.Id).Where(id => id != 0));
            }
            // The file got a thumbnail: what was said of faces in its tile goes on to the same faces there.
            if (p.Kind == FacePictureKind.Cover && waiting.Count > 0 && catalog.Model.Cover(p.CoverId) is { } cover && waiting.TryGetValue(cover.ItemId, out var tile)) {
                var faces = tile.SelectMany(r => r.Faces).Where(f => f.Judged && !f.Handed).ToList();
                foreach (var f in Hand(faces, p.Faces)) { f.Handed = true; handed.Add(f); }
            }
        }
        // The old app's record of the same thumbnail knows who is in it.
        foreach (var (picture, old) in named) {
            var to = FaceCarry.Match(old!.Select(f => (ReadOnlyMemory<float>)f.Vector).ToList(), picture.Faces.Select(f => (ReadOnlyMemory<float>)rows.At(f.Row).ToArray()).ToList(), FaceCarry.SamePicture);
            for (int i = 0; i < old!.Count; i++) {
                if (to[i] < 0 || picture.Faces[to[i]] is not { Judged: false } face) continue;
                if (old[i].Name.Length > 0) face.Name = catalog.Model.Tags.SpellingOf(old[i].Name);
                face.Not = old[i].Not;
            }
        }
        return (gone, handed);

        List<FaceInfo> Hand(List<FaceInfo> from, List<FaceInfo> to) {
            var went = new List<FaceInfo>();
            if (from.Count == 0 || to.Count == 0) return went;
            var match = FaceCarry.Match(from.Select(f => (ReadOnlyMemory<float>)rows.At(f.Row).ToArray()).ToList(), to.Select(f => (ReadOnlyMemory<float>)rows.At(f.Row).ToArray()).ToList(), FaceCarry.SameFile);
            for (int i = 0; i < from.Count; i++) {
                if (match[i] < 0) continue;
                var face = to[match[i]];
                if (!face.Judged) (face.Name, face.Not) = (from[i].Name, from[i].Not);
                went.Add(from[i]);
            }
            return went;
        }
    }

    // The thumbnails among these that came over from the old app, where that has written what it knows about their faces.
    async Task<Dictionary<long, OldFaces.Record>> OldNames(List<FacePicture> todo) {
        var none = new Dictionary<long, OldFaces.Record>();
        var roots = catalog.OldAppRoots;
        if (roots.Count == 0 || !todo.Any(p => p.Kind == FacePictureKind.Cover)) return none;
        foreach (var row in (await library.LoadOldApp().ConfigureAwait(false)).Covers)
            if (row.CoverId != 0 && roots.Any(root => PathText.IsUnder(row.Folder, root))) none[row.CoverId] = new OldFaces.Record(row.Folder, row.Revision);
        return none;
    }

    // ----- tiles that are missing -----

    async Task MakeMissing(List<TileWant> wants, ChannelWriter<FacePicture> line, CancellationToken token) {
        var made = new HashSet<string>(StringComparer.Ordinal);
        var tries = new Dictionary<string, int>(StringComparer.Ordinal);
        var left = new HashSet<string>(wants.Select(w => w.Key), StringComparer.Ordinal);
        var scenes = new Queue<TileWant>();
        var gate = new Lock();
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int done = 0;
        void Came(TileMade one) {
            // (Also one that was made because it came on screen meanwhile.)
            if (one.SavedBytes <= 0) return;
            lock (gate) {
                if (!left.Contains(one.Want.Key) || !made.Add(one.Want.Key)) return;
                Over(one.Want.Key);
            }
            if (PictureOf(one.Want) is { } picture) {
                line.TryWrite(picture);
                Dispatcher.UIThread.Post(() => { Total++; Pictures++; });
            }
        }
        // One had its turn (made or not).
        void Ended(TileWant want) {
            lock (gate) {
                if (!left.Contains(want.Key)) return;
                // Windows has no picture for this video: its first scene is read, one at a time (below).
                if (catalog.Tiles.WantsScene(want.Key)) { scenes.Enqueue(want); return; }
                int tried = tries[want.Key] = tries.GetValueOrDefault(want.Key) + 1;
                if (tried < 3) { catalog.MakeFaceTileLater(want); return; }
                Dispatcher.UIThread.Post(() => givenUp.Add(want.Key));
                Over(want.Key);
            }
        }
        void Over(string key) {
            left.Remove(key);
            int now = ++done;
            if (left.Count == 0) over.TrySetResult();
            if (now % 10 == 0 || left.Count == 0) Dispatcher.UIThread.Post(() => { TilesDone = now; Tell(); }, DispatcherPriority.Background);
        }
        catalog.Tiles.Made += Came;
        try {
            catalog.MakeTilesForFaces(wants, Ended, token);
            TileWant? scene = null, shown = null;
            long began = 0;
            while (!over.Task.IsCompleted) {
                await Task.WhenAny(over.Task, Task.Delay(400, token)).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                catalog.NudgeFaceTiles();
                lock (gate) {
                    if (scene != null && (!left.Contains(scene.Key) || catalog.Tiles.IsFailed(scene.Key) || Environment.TickCount64 - began > 60000 && !catalog.Playing.Busy)) {
                        string key = scene.Key;
                        if (left.Contains(key)) { Dispatcher.UIThread.Post(() => givenUp.Add(key)); Over(key); }
                        scene = null;
                    }
                    if (scene == null && scenes.TryDequeue(out scene)) began = Environment.TickCount64;
                }
                if (scene == shown) continue;
                shown = scene;
                catalog.Tiles.Want(this, scene == null ? [] : [scene with { InView = true, Side = TileSupply<object>.SavedSide }]);
            }
        } finally {
            catalog.Tiles.Made -= Came;
            catalog.Tiles.Want(this, []);
            catalog.NoMoreFaceTiles();
            line.TryComplete();
        }
    }

    // The picture of a tile that was just made.
    FacePicture? PictureOf(TileWant want) {
        var now = catalog.Model;
        if (want.Tag is not byte[] key || !now.Volumes.TryStore(want.Path, out var place)) return null;
        string? folder = PathText.Parent(want.Path);
        bool exact = folder != null && catalog.Listings.Find(folder) is { CaseSensitive: true };
        var item = now.ItemAt(place, exact);
        var p = new FacePicture { Kind = FacePictureKind.Tile, Place = place, CaseExact = exact, Size = want.Size, ModifiedFt = want.ModifiedFt, TileKey = key, ItemId = item?.Id ?? 0 };
        Set(p, item, now);
        (p.Name, p.Path, p.File) = (place.Name, want.Path, want.SaveTo ?? "");
        return p;
    }

    // ----- what the person says -----

    /// <summary>These faces are this person: remembered of each, and the name becomes a tag of their originals.</summary>
    public async Task Name(IReadOnlyList<FaceInfo> faces, string name) {
        IoGuard.AssertOnUi();
        name = TagTable.Clean(name);
        if (faces.Count == 0 || name.Length == 0) return;
        name = catalog.Model.Tags.SpellingOf(name);
        foreach (var f in faces) f.Say(name);
        FacesChanged?.Invoke();
        await Save(faces);
        var records = await catalog.TagFaces(faces.Select(f => f.Picture).Distinct().ToList(), name, true);
        await Remember(records);
    }

    /// <summary>These faces are not this person. The tag comes off an original only when none of its pictures shows that person any more.</summary>
    public async Task NotThisPerson(IReadOnlyList<FaceInfo> faces, string name) {
        IoGuard.AssertOnUi();
        var touched = new HashSet<FacePicture>();
        foreach (var f in faces) {
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) touched.Add(f.Picture);
            f.SayNot(name);
        }
        FacesChanged?.Invoke();
        await Save(faces);
        // (A hidden thumbnail isn't shown in the window, but a face named on it still says the person is in that original. What
        // went on to a thumbnail, and what was found in a thumbnail that is in the bin, says nothing.)
        var still = new HashSet<long>();
        var model = catalog.Model;
        foreach (var p in pictures)
            if (p.Owner != 0 && !(p.Kind == FacePictureKind.Cover && model.Cover(p.CoverId) is not { TrashedUtc: 0 }) && p.Faces.Any(f => !(p.Covered && f.Handed) && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
                still.Add(p.Owner);
        var untag = touched.Where(p => p.Owner != 0 && !still.Contains(p.Owner)).ToList();
        if (untag.Count > 0) await catalog.TagFaces(untag, name, false);
    }

    /// <summary>[Take the chosen faces out]: they stay on their own and join no group.</summary>
    public async Task TakeOut(IReadOnlyList<FaceInfo> faces) {
        IoGuard.AssertOnUi();
        foreach (var f in faces) if (!f.Alone) f.Not = [.. f.Not, "*"];
        FacesChanged?.Invoke();
        await Save(faces);
    }

    async Task Save(IReadOnlyList<FaceInfo> faces) {
        var said = faces.Where(f => f.Id != 0).Select(Said).ToList();
        if (store is not { } db || said.Count == 0) return;
        try { await db.SaveJudged(said); }
        catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); Problem = problem.Message; Tell(); }
    }

    // The files got records with their tags: their tiles are followed by them from now on.
    async Task Remember(Dictionary<FacePicture, long> records) {
        var changed = new List<FacePicture>();
        var model = catalog.Model;
        foreach (var (p, id) in records) {
            p.Owner = Catalog.FaceOwner(model, id);
            if (p.Kind != FacePictureKind.Tile || p.ItemId == id) continue;
            p.ItemId = id;
            changed.Add(p);
        }
        if (changed.Count == 0 || store is not { } db) return;
        try { await db.SavePlaces(changed); }
        catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
    }

    /// <summary>A tag was renamed or deleted (here or anywhere in the program): so is the person.</summary>
    internal void Renamed(string name, string? newName) {
        if (closed) return;
        bool changed = false;
        foreach (var p in pictures) foreach (var f in p.Faces) changed |= f.Rename(name, newName);
        if (changed) { CountFaces(); FacesChanged?.Invoke(); }
    }

    /// <summary>[Delete all face information]: the file it is in is deleted. The tags that were given stay.</summary>
    public async Task<bool> Forget() {
        IoGuard.AssertOnUi();
        if (Busy || Loading) return false;
        Loading = true;
        Tell();
        store = null;
        bool gone = await catalog.DeleteFaces();
        pictures = new();
        numbers = new();
        givenUp.Clear();
        await Load();
        if (!gone) { Problem = FaceTexts.CantDelete.Now; Tell(); }
        return gone;
    }

    /// <summary>The window closes: what goes on stops, and everything is let go of.</summary>
    public void Close() {
        IoGuard.AssertOnUi();
        if (closed) return;
        closed = true;
        soon?.Stop();
        Stop();
        // (What was found and is not written down yet still is: then it is let go of.)
        if (!Busy) LetGo();
        catalog.FaceSearchEnded(this);
    }

    void LetGo() {
        (pictures, unread, missing, numbers) = (new(), new(), new(), new());
        (earlier, stale, waiting) = (new(), new(), new());
    }

    /// <summary>For the checks: everything that was looked at.</summary>
    internal IReadOnlyList<FacePicture> PicturesForChecks => pictures;
    internal IReadOnlyList<FacePicture> UnreadForChecks => unread;
    internal IReadOnlyList<TileWant> MissingForChecks => missing;
    /// <summary>For the checks: how many copies of the program are running now.</summary>
    internal static int ChildrenForChecks => Volatile.Read(ref children);
    static int children;

    /// <summary>For the checks: faces as if they had been found.</summary>
    internal void UseForChecks(List<FacePicture> found, FaceNumbers rows) {
        (pictures, numbers, Loading, Pictures) = (found, rows, false, found.Count);
        CountFaces();
        Tell();
        FacesChanged?.Invoke();
    }

    // ----- the copy of the program -----

    sealed class ChildEnded(string what) : Exception(what);

    sealed class Child : IDisposable {
        readonly Process process;
        readonly FaceChild.Reader reader = new();
        readonly StringBuilder errors = new();
        int number, disposed;

        Child(Process process) { this.process = process; }

        public static async Task<Child> Begin(AppPaths paths, CancellationToken token) {
            var start = new ProcessStartInfo(Environment.ProcessPath!) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            };
            var mp = MathParams.Current;
            start.ArgumentList.Add(StartArgs.FacesSwitch);
            start.ArgumentList.Add(ModelFolder);
            start.ArgumentList.Add(mp.FaceMinScore.ToString("0.###", CultureInfo.InvariantCulture));
            start.ArgumentList.Add(mp.FaceOverlap.ToString("0.###", CultureInfo.InvariantCulture));
            start.ArgumentList.Add(mp.FaceMinPx.ToString(CultureInfo.InvariantCulture));
            ChildJobs.UsePaths(start, paths);
            var process = new Process { StartInfo = start };
            var child = new Child(process);
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (child.errors) child.errors.AppendLine(e.Data); };
            try { process.Start(); }
            catch (System.ComponentModel.Win32Exception problem) { process.Dispose(); throw new ChildEnded(problem.Message); }
            Interlocked.Increment(ref children);
            try {
                try { process.PriorityClass = ProcessPriorityClass.Idle; } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                process.BeginErrorReadLine();
                if (await child.Line(token).ConfigureAwait(false) != "ready") throw child.Ended();
                return child;
            } catch { child.Dispose(); throw; }
        }

        ChildEnded Ended() {
            try { process.WaitForExit(500); } catch (Exception problem) when (problem is InvalidOperationException or SystemException) { }
            lock (errors) return new ChildEnded(errors.Length > 0 ? errors.ToString().Trim() : FaceTexts.Stopped.Now);
        }

        async Task<string?> Line(CancellationToken token) {
            try { return await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false); }
            catch (Exception problem) when (problem is IOException or ObjectDisposedException or InvalidOperationException) { return null; }
        }

        public async Task<List<FoundFace>?> Look(string file, CoverTrim? trim, CancellationToken token) {
            int mine = ++number;
            try {
                await process.StandardInput.WriteLineAsync(FaceChild.Ask(mine, file, trim)).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(token).ConfigureAwait(false);
            } catch (Exception problem) when (problem is IOException or ObjectDisposedException or InvalidOperationException) { throw Ended(); }
            while (await Line(token).ConfigureAwait(false) is { } line)
                if (reader.Take(line) is { } done && done.Number == mine) return done.Faces;
            throw Ended();
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { process.Kill(); } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
            Interlocked.Decrement(ref children);
        }
    }
}
