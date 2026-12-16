using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>
/// "Similar photos": one search for the whole program, shown by any folder window as a collection. It lists the
/// files of the chosen folders, finds byte-for-byte copies and nearly the same pictures, and keeps the groups.
/// Everything that reads a disk runs on a worker; the screen gets finished groups. Fingerprints are read by a
/// helper copy of the program (<c>--similar</c>), so a picture that breaks a decoder ends only the helper.
/// What was worked out about files in added folders is kept in cache.sqlite; files of other folders are looked
/// at for this run only and nothing about them is written down.
/// </summary>
public sealed class SimilarSearch {
    readonly Catalog catalog;
    readonly LibraryStore library;
    readonly CacheStore cache;
    readonly UiSignal stateSignal, groupsSignal;

    /// <summary>The words or the buttons changed (on the screen thread).</summary>
    public event Action? Changed;
    /// <summary>The groups changed (on the screen thread).</summary>
    public event Action? GroupsChanged;

    // ----- what the person chose (screen thread) -----
    public List<string> Folders { get; } = new();
    public bool Inside { get; set; } = true;
    public int Level { get; private set; } = 1;
    public bool ShowOriginals { get; set; }
    public bool ShowNear { get; set; }
    /// <summary>[Tidy up…]: 0 ask each time, 1 one group at a time (choose the folder), 2 automatically.</summary>
    public int TidyWay { get; set; }
    public long LastRunUtc { get; private set; }

    // ----- what is going on -----
    /// <summary>A search is running (screen thread).</summary>
    public bool Busy { get; private set; }
    /// <summary>Files are going to the Recycle Bin or covers move (screen thread): nothing else starts meanwhile.</summary>
    public bool Working { get; private set; }
    /// <summary>[Stop] while every group is being tidied up: the group being done finishes, the rest wait.</summary>
    public bool StopWork { get; set; }
    public bool HasResult { get; private set; }
    public bool FromLastTime { get; private set; }
    public int Failed { get; private set; }
    volatile string phase = "";
    public string Phase => phase;

    IReadOnlyList<SimilarFile> files = [];
    IReadOnlyList<SimilarGroup> exact = [], near = [];
    public IReadOnlyList<SimilarFile> Files => files;
    public IReadOnlyList<SimilarGroup> Exact => exact;
    public IReadOnlyList<SimilarGroup> Near => near;
    /// <summary>The list on screen: nearly the same photos or exact copies.</summary>
    public IReadOnlyList<SimilarGroup> Shown => ShowNear ? near : exact;

    HashSet<(long, long)> notSame = new();
    bool notSameLoaded;
    // What was worked out in this run of the program, by path: a second search does not read these again.
    readonly Dictionary<string, SimilarFile> known = new(StringComparer.Ordinal);
    // (In a folder where Windows tells names apart by case, "A.jpg" and "a.jpg" are two files.)
    static string KnownKey(SimilarFile f) => f.CaseExact ? f.Path : f.Path.ToUpperInvariant();
    // Files of folders not added to GanJik get a number for this run only (never a record), for "these are different photos".
    readonly Dictionary<string, long> sessionIds = new(StringComparer.Ordinal);
    long SessionId(SimilarFile f) { lock (sessionIds) { string k = KnownKey(f); if (!sessionIds.TryGetValue(k, out long id)) sessionIds[k] = id = -(sessionIds.Count + 1); return id; } }
    bool quickRunning, wantFull;
    /// <summary>The quick look at last time's result is running (a real search may cut in).</summary>
    public bool QuickRunning => quickRunning;
    readonly Lock knownGate = new();
    CancellationTokenSource? scan;
    JobRegistry.Handle? job;
    int run;

    /// <summary>For the checks without the helper: pictures are read in this process instead.</summary>
    public static bool ReadInProcess { get; set; }
    /// <summary>How long the last search took and how it was split (for the checks).</summary>
    public (double ListMs, double ExactMs, double ReadMs, double GroupMs) LastTimes { get; private set; }

    internal SimilarSearch(Catalog catalog, LibraryStore library, CacheStore cache) {
        this.catalog = catalog;
        this.library = library;
        this.cache = cache;
        stateSignal = new UiSignal(() => Changed?.Invoke());
        groupsSignal = new UiSignal(() => GroupsChanged?.Invoke());
        LoadSettings();
    }

    void Tell() => stateSignal.Raise();

    // ----- settings: the folders (added ones only), "the folders inside", how alike, which list, covers or originals -----

    void LoadSettings() {
        var s = AppState.Settings;
        Inside = s.Ui("similar.inside", "1") != "0";
        Level = Math.Clamp(s.UiNumber("similar.level", 1, 0, 2), 0, 2);
        ShowOriginals = s.UiFlag("similar.originals");
        ShowNear = s.UiFlag("similar.near");
        TidyWay = s.UiNumber("similar.tidy", 0, 0, 2);
        LastRunUtc = long.TryParse(s.Ui("similar.last"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long last) ? last : 0;
        foreach (string folder in s.Ui("similar.folders").Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (!Folders.Any(f => PathText.Same(f, folder))) Folders.Add(folder);
    }

    /// <summary>Kept for the next run. Only folders added to GanJik are written down (a folder that is not added
    /// is looked through this time only, so its name is never kept).</summary>
    public void SaveSettings() {
        var model = catalog.Model;
        AppState.Remember("similar.inside", Inside ? "1" : "0");
        AppState.Remember("similar.level", Level.ToString(CultureInfo.InvariantCulture));
        AppState.Remember("similar.originals", ShowOriginals ? "1" : "0");
        AppState.Remember("similar.near", ShowNear ? "1" : "0");
        AppState.Remember("similar.tidy", TidyWay.ToString(CultureInfo.InvariantCulture));
        if (LastRunUtc > 0) AppState.Remember("similar.last", LastRunUtc.ToString(CultureInfo.InvariantCulture));
        AppState.Remember("similar.folders", string.Join("|", Folders.Where(model.IsKept)));
    }

    public bool AddFolder(string folder) {
        if (Busy && !quickRunning || Working || string.IsNullOrEmpty(folder) || Folders.Any(f => PathText.Same(f, folder))) return false;
        Folders.Add(PathText.TrimEnd(folder));
        SaveSettings();
        Tell();
        return true;
    }

    public void RemoveFolders(Func<string, bool> which) {
        if (Busy || Working) return;
        Folders.RemoveAll(f => which(f));
        SaveSettings();
        // Nothing left to look through: last time's groups go too.
        if (Folders.Count == 0) {
            files = []; exact = []; near = []; HasResult = false; phase = "";
            groupsSignal.Raise();
        }
        Tell();
    }

    public void SetLevel(int level) {
        if (level < 0 || level > 2 || level == Level) return;
        Level = level;
        groupingStop?.Cancel();
        SaveSettings();
        Regroup();
    }

    /// <summary>Which list or covers/originals changed.</summary>
    public void ViewChanged() { SaveSettings(); groupsSignal.Raise(); Tell(); }

    // ----- looking -----

    // (Cancelling runs what was registered, such as ending the helper and its FFmpeg: never on the screen thread.)
    public void Stop() {
        var s = scan;
        if (s != null) Task.Run(() => { try { s.Cancel(); } catch (ObjectDisposedException) { } });
    }

    /// <summary>[Find]: a real search; when the quick look at last time's result is still running, right after it.</summary>
    public void StartFull() {
        if (Busy && quickRunning) { wantFull = true; Stop(); return; }
        Start(quick: false);
    }

    /// <summary>
    /// Looks through the folders. <paramref name="quick"/>: nothing new is read; only what the cache kept is used
    /// (shows last time's groups at once when the collection is opened).
    /// </summary>
    public void Start(bool quick) {
        IoGuard.AssertOnUi();
        if (Busy || Working || Folders.Count == 0) return;
        Busy = true;
        quickRunning = quick;
        Failed = 0;
        int mine = ++run;
        phase = SimilarTexts.Listing.Format(0);
        var roots = Folders.ToList();
        bool inside = Inside;
        var model = catalog.Model;
        var handle = job = quick ? null : catalog.Jobs.Start(JobKind2.Similar, SimilarTexts.JobTitle.Now, doing: FolderTexts.DoingSimilar.Now);
        var stopper = scan = handle != null ? CancellationTokenSource.CreateLinkedTokenSource(handle.Stop) : new CancellationTokenSource();
        var token = stopper.Token;
        Tell();
        Task.Run(() => Look(roots, inside, quick, model, handle, token), CancellationToken.None).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (mine != run) return;
            bool stopped = token.IsCancellationRequested || task.Exception?.InnerException is OperationCanceledException;
            string? error = task.Exception?.InnerException is { } problem and not OperationCanceledException ? problem.Message : null;
            Busy = false;
            quickRunning = false;
            scan = null;
            job = null;
            stopper.Dispose();
            HasResult = true;
            FromLastTime = quick;
            if (task.IsCompletedSuccessfully) files = task.Result;
            int pictures = files.Count(f => f.IsPicture), videos = files.Count - pictures;
            Failed = files.Count(f => f.Failed);
            if (!quick && !stopped && error == null) { LastRunUtc = Clock.NowUtc(); SaveSettings(); }
            phase = error ?? (stopped ? SimilarTexts.Stopped.Now
                : quick ? (LastRunUtc > 0 ? SimilarTexts.LastTime.Format(SimilarInfo.Minute(DateTimeOffset.FromUnixTimeMilliseconds(LastRunUtc).LocalDateTime)) : SimilarTexts.LastTimePlain.Now)
                : SimilarTexts.Done.Format(pictures, videos) + (Failed > 0 ? SimilarTexts.Unread.Format(Failed) : ""));
            if (handle != null) {
                if (error != null) handle.Failed(error);
                else if (stopped) handle.Cancelled();
                else handle.Done(phase);
            }
            Tell();
            Regroup();
            if (wantFull) { wantFull = false; Start(quick: false); }
        }, DispatcherPriority.Background), TaskScheduler.Default);
    }

    void Say(string text, double progress = -1) {
        phase = text;
        job?.Report(progress, text);
        Tell();
    }

    // Runs on a worker: lists the files, finds exact copies, then reads fingerprints a batch at a time.
    List<SimilarFile> Look(List<string> roots, bool inside, bool quick, LibraryModel model, JobRegistry.Handle? handle, CancellationToken token) {
        IoGuard.AssertOffUi();
        var clock = Stopwatch.StartNew();
        double listMs = 0, exactMs = 0, readMs = 0;
        if (!notSameLoaded) {
            try { var pairs = library.LoadNotSame().GetAwaiter().GetResult(); notSame = pairs.ToHashSet(); notSameLoaded = true; }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        }
        // Right after the start the remembered lists of the added folders may not be in memory yet: the quick look waits for them.
        for (int i = 0; quick && i < 300 && !catalog.RestLoaded; i++) { token.ThrowIfCancellationRequested(); Thread.Sleep(100); }
        var all = List(roots, inside, quick, model, token);
        // What was worked out before and is still true: in this run of the program, and in the cache for added folders.
        var cached = new Dictionary<(long, string), CacheStore.FingerprintRow>();
        try {
            foreach (var row in cache.LoadFingerprints(SimilarFiles.Model).GetAwaiter().GetResult()) cached[(row.VolumeId, row.Path.ToUpperInvariant())] = row;
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        var kept = new Dictionary<SimilarFile, StoredPath>();
        foreach (var f in all) {
            lock (knownGate) if (known.TryGetValue(KnownKey(f), out var before) && before.SameAs(f)) {
                SimilarCache.Take(before, f);
                if (!f.HasHash || f.BrightnessSpread.HasValue) continue;
            }
            // (The cache tells names apart regardless of case: files of a case-sensitive folder are not kept there.)
            if (f.CaseExact || !model.Volumes.TryStore(f.Path, out var place) || model.ShelfFor(f.Folder) == null) continue;
            kept[f] = place;
            if (cached.TryGetValue((place.VolumeId, place.Path.ToUpperInvariant()), out var row) && row.Size == f.Size && row.ModifiedFt == f.ModifiedFt)
                SimilarCache.Unpack(row.Data, f);
        }
        listMs = clock.Elapsed.TotalMilliseconds;
        lock (knownGate) foreach (var f in all) known[KnownKey(f)] = f;
        if (quick) { LastTimes = (listMs, 0, 0, 0); return all; }

        var touched = new List<SimilarFile>();
        void Save() {
            var rows = touched.Where(kept.ContainsKey).Where(SimilarCache.Worth)
                .Select(f => new CacheStore.FingerprintRow(kept[f].VolumeId, kept[f].Path, f.Size, f.ModifiedFt, SimilarCache.Pack(f))).ToList();
            touched.Clear();
            if (rows.Count == 0) return;
            try { cache.SaveFingerprints(rows, SimilarFiles.Model).GetAwaiter().GetResult(); }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        }
        try {
            // 1) Exactly the same: only files that share their size are read. A small one is read whole at once (its
            // SHA-256 is what is compared); a big one first only at its start and end, and whole only when that matches
            // another's. A few at a time: opening files is most of the cost, and it overlaps well.
            var sameSize = all.Where(f => f.Size > 0).GroupBy(f => f.Size).Where(g => g.Count() > 1).SelectMany(g => g)
                .Where(f => f.Sha == null).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var peeks = new System.Collections.Concurrent.ConcurrentDictionary<SimilarFile, string>();
            int readers = ReadersFor(all);
            var (driveKey, driveLine, isSsd) = PrimaryDriveOf(all);
            int done = 0;
            void Hash(SimilarFile f) {
                string sha = WholeSha(f.Path, token);
                lock (SimilarFiles.Gate) f.Sha = sha;
                lock (touched) touched.Add(f);
            }
            void RunReaders(IReadOnlyList<SimilarFile> list, Action<SimilarFile> work) {
                if (ReadersForChecks != null || driveKey.Length == 0) {
                    AlbumPlayer.Core.Readers.Run(list, readers, work, token, "GanJik similar reader");
                    return;
                }
                int maxThreads = Math.Max(readers, isSsd ? MathParams.Current.DiskConcMaxSsd : MathParams.Current.DiskConcMaxHdd);
                AlbumPlayer.Core.Readers.RunAdaptive(list, maxThreads,
                    () => DriveWaits.EffectiveConcurrency(driveKey, driveLine, isSsd),
                    work,
                    (secs, inFlight) => DriveWaits.RecordConcurrency(driveKey, driveLine, isSsd, secs, inFlight),
                    token, "GanJik similar reader");
            }
            RunReaders(sameSize, f => {
                int n = Interlocked.Increment(ref done);
                if (n % 50 == 0) Say(SimilarTexts.Peeking.Format(n, sameSize.Count), 0.02 + 0.08 * n / sameSize.Count);
                try { if (f.Size <= SmallWhole) Hash(f); else peeks[f] = Peek(f.Path); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            });
            // (A file of that size whose SHA-256 is known already, from the cache or from before, counts too: a new copy of it is read whole.)
            var whole = all.Where(f => f.Size > SmallWhole && (f.Sha != null || peeks.ContainsKey(f))).GroupBy(f => f.Size)
                .SelectMany(g => g.Where(f => f.Sha == null && g.Any(o => o != f && (o.Sha != null || peeks.TryGetValue(o, out var p) && p == peeks[f]))))
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            done = 0;
            RunReaders(whole, f => {
                int n = Interlocked.Increment(ref done);
                Say(SimilarTexts.Comparing.Format(n, whole.Count), 0.1 + 0.1 * n / whole.Count);
                try { Hash(f); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            });
            Save();
            exactMs = clock.Elapsed.TotalMilliseconds - listMs;
            // The exact copies show while the pictures are read.
            // (Copies: the search goes on changing its own while the screen shows these.)
            var partial = all.Select(f => f.Copy()).ToList();
            Dispatcher.UIThread.Post(() => { files = partial; Regroup(); }, DispatcherPriority.Background);

            // 2) Fingerprints of the pictures not read before.
            // Older cache rows stored only the verdict. Refresh those once on the next full scan.
            var todo = all.Where(f => f.IsPicture && (!f.HasHash || !f.BrightnessSpread.HasValue) && !f.Failed && !f.Moving).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            ReadPictures(todo, touched, Save, token);
            readMs = clock.Elapsed.TotalMilliseconds - listMs - exactMs;
        } finally {
            try { Save(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
            LastTimes = (listMs, exactMs, readMs, 0);
        }
        return all;
    }

    // Every photo and video in the folders (and the folders inside them), as File Explorer shows them. A full search
    // reads a reachable folder from its disk so files moved or deleted outside the app don't linger; a quick look (or an
    // offline folder added to GanJik) uses what is remembered in memory. Hidden and system folders and folder links
    // are left out; so are files on their way to the Recycle Bin.
    List<SimilarFile> List(List<string> roots, bool inside, bool quick, LibraryModel model, CancellationToken token) {
        var found = new List<SimilarFile>();
        // (In a folder where Windows tells names apart by case, "A.jpg" and "a.jpg" are two files.)
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenExact = new HashSet<string>(StringComparer.Ordinal);
        // (The old app's cover files are left out, as it left them out itself: each looks like its original, and like the others
        // of one video. Only where they don't show as tiles anyway.)
        string rule = MadeShow.RuleAt(AppState.Settings, PlaceKind.Similar);
        bool old = model.Made.HasOld && !AppState.Settings.Get(AppSettings.OldCoverTiles);
        void Take(FolderListing listing) {
            StoredPath folder = default;
            bool placed = old && model.Volumes.TryStore(listing.Path, out folder);
            foreach (var file in listing.Files) {
                if (!SimilarFiles.Looks(file.Kind)) continue;
                if (placed && model.ItemAt(folder.Child(file.Name), listing.CaseSensitive) is { } item && model.Made.ByItem(item.Id) is { How: MadeHow.OldApp } && MadeShow.Hidden(model, item.Id, rule)) continue;
                var f = SimilarFile.Of(listing.Path, file, listing.CaseSensitive);
                if (catalog.IsGoing(f.Path) || !(listing.CaseSensitive ? seenExact : seen).Add(f.Path)) continue;
                found.Add(f);
                if (found.Count % 500 == 0) Say(SimilarTexts.Listing.Format(found.Count), 0.01);
            }
        }
        // Each folder by its real path (a subst letter or a network letter is the folder it stands for), once; with the
        // folders inside, a folder inside another chosen one is already in it. Otherwise one file read by two names
        // would look like two copies of itself.
        roots = roots.Select(r => PathText.TrimEnd(AlbumPlayer.Windows.Volumes.RealPath(r))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (inside) roots = roots.Where(r => !roots.Any(o => !PathText.Same(o, r) && PathText.IsUnder(r, o))).ToList();
        foreach (string root in roots) {
            token.ThrowIfCancellationRequested();
            if ((quick || !Directory.Exists(root)) && model.IsKept(root)) {
                var lists = inside ? catalog.Listings.Tree(root) : catalog.Listings.Find(root) is { } one ? [one] : new List<FolderListing>();
                if (lists.Count > 0) { foreach (var listing in lists) Take(listing); continue; }
            }
            // (Quick: only what the cache kept is shown, and nothing is kept about a folder that is not added.)
            if (quick) continue;
            bool trustIds = AlbumPlayer.Windows.FileIdentity.IdsTrusted(root);
            var pending = new Stack<string>();
            pending.Push(root);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0) {
                token.ThrowIfCancellationRequested();
                string folder = pending.Pop();
                if (!visited.Add(PathText.TrimEnd(folder))) continue;
                FolderListing listing;
                try { listing = FolderReader.Read(folder, trustIds, token); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or System.Security.SecurityException) { continue; }
                Take(listing);
                if (!inside) continue;
                foreach (var sub in listing.Folders) if (!sub.Hidden && !sub.System && !sub.Link) pending.Push(PathText.Join(listing.Path, sub.Name));
            }
        }
        Say(SimilarTexts.Listing.Format(found.Count), 0.02);
        return found;
    }

    /// <summary>
    /// Files read at once to find exact copies. Most of the time a file takes is the virus scanner looking at it the
    /// first time it is opened (measured at step 6d with Windows Defender, 9,878 small pictures just copied to the
    /// SSD and already in the disk cache: opening them took 109 s one at a time, 48 s three at a time and 21 s eight
    /// at a time, while the scanner used one to eight processor cores and the disk read 1 to 3 MB a second; opened
    /// again, 0.3 to 2 s). The scanner looks at several files at once, so on drives that don't seek (SSDs) eight are
    /// read at once; on a spinning disk, a network folder or one that can't be told, three, where more would only
    /// make the disk seek back and forth.
    /// </summary>
    const int ReadersAtOnce = 3, ReadersAtOnceNoSeek = 8;

    /// <summary>For the checks: files read at once, whatever the drive.</summary>
    internal static int? ReadersForChecks { get; set; }

    internal static int ReadersFor(IEnumerable<SimilarFile> files) {
        if (ReadersForChecks is { } asked) return asked;
        var letters = files.Select(f => VolumeTable.LetterOf(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return letters.Count > 0 && letters.All(l => l != null && AlbumPlayer.Windows.FileIdentity.NoSeekPenalty(l + @":\") == true) ? ReadersAtOnceNoSeek : ReadersAtOnce;
    }

    static (string Key, string Line, bool IsSsd) PrimaryDriveOf(IEnumerable<SimilarFile> files) {
        var first = files.FirstOrDefault();
        if (first == null) return ("", "", false);
        string root = Path.GetPathRoot(first.Path) ?? "";
        if (root.Length == 0) return ("", "", false);
        string key = DriveWaits.KeyOf(root, FileIdentity.VolumeSerialOf(root));
        string line = VolumeQueues.LineOf(first.Path);
        bool ssd = FileIdentity.NoSeekPenalty(root) == true;
        return (key, line, ssd);
    }
    /// <summary>Up to this size a file of the same size as another is read whole at once (a look at its start and end
    /// would read most of it anyway).</summary>
    const long SmallWhole = 1 << 20;

    // A quick look first (the start and the end of the file), so files of the same size that differ aren't read whole.
    static string Peek(string path) {
        const int Part = 64 * 1024;
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, Part);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[Part];
        int n = s.ReadAtLeast(buffer, Part, throwOnEndOfStream: false);
        sha.AppendData(buffer, 0, n);
        if (s.Length > 2 * Part) {
            s.Seek(-Part, SeekOrigin.End);
            n = s.ReadAtLeast(buffer, Part, throwOnEndOfStream: false);
            sha.AppendData(buffer, 0, n);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    static string WholeSha(string path, CancellationToken token) {
        const int Chunk = 1 << 20;
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[(int)Math.Clamp(s.Length, 4096, Chunk)];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0) {
            token.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, n);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    // ----- reading pictures in the helper -----

    // The helper could not be started in this run of the program: pictures are read here instead.
    volatile bool helperBroken;

    /// <summary>Pictures handed to one helper run: enough that starting it costs little, few enough that a stop is quick.</summary>
    const int Batch = 600;

    void ReadPictures(List<SimilarFile> todo, List<SimilarFile> touched, Action save, CancellationToken token) {
        int total = todo.Count, done = 0;
        if (total == 0) return;
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        void Progress(int now) => Say(SimilarTexts.Reading.Format(Math.Min(total, done + now), total), 0.2 + 0.8 * Math.Min(total, done + now) / total);
        for (int at = 0; at < todo.Count; at += Batch) {
            token.ThrowIfCancellationRequested();
            var left = todo.Skip(at).Take(Batch).ToList();
            int helpers = threads;
            // A helper that ends on a picture leaves the pictures it had in hand unread: those are read again one by one,
            // and the one that ends a one-by-one helper is marked "couldn't be read". The rest carry on.
            for (int tries = 0; left.Count > 0 && tries < 40; tries++) {
                var batch = left;
                var inHand = ReadBatch(batch, helpers, Progress, token);
                token.ThrowIfCancellationRequested();
                foreach (var f in batch) lock (SimilarFiles.Gate) if (f.HasHash || f.Failed || f.Moving) touched.Add(f);
                if (inHand == null) break;
                var unread = batch.Where(f => { lock (SimilarFiles.Gate) return !f.HasHash && !f.Failed && !f.Moving; }).ToList();
                if (unread.Count == 0) break;
                if (helpers > 1) { helpers = 1; left = unread; continue; }
                var culprit = inHand.FirstOrDefault(i => i < batch.Count && unread.Contains(batch[i])) is var c && c < batch.Count && unread.Contains(batch[c]) ? batch[c] : unread[0];
                lock (SimilarFiles.Gate) culprit.Failed = true;
                touched.Add(culprit);
                left = unread.Where(f => f != culprit).ToList();
            }
            done = Math.Min(total, at + Batch);
            Progress(0);
            save();
        }
    }

    // Reads one batch. Null when the helper ended well; otherwise the indexes of the pictures it had begun.
    List<int>? ReadBatch(List<SimilarFile> batch, int threads, Action<int> progress, CancellationToken token) {
        // Without a helper (it could not be started at all) the pictures are read here, the way tile pictures are.
        if (ReadInProcess || helperBroken || Environment.ProcessPath == null) {
            int n = 0;
            foreach (var f in batch) {
                token.ThrowIfCancellationRequested();
                SimilarRead read;
                try { read = SimilarReader.Read(f.Path, catalog.FfmpegPath, catalog.FfprobePath); }
                catch (Exception problem) when (problem is not OperationCanceledException) { ErrorLog.Quiet(problem); read = new SimilarRead(0, 0, 0, false, false, false, true); }
                Keep(f, read);
                if (++n % 16 == 0) progress(n);
            }
            return null;
        }
        string folder = Path.Combine(catalog.Paths.WorkDir, "similar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            string list = Path.Combine(folder, "list.txt"), output = Path.Combine(folder, "found.txt");
            File.WriteAllLines(list, batch.Select(f => f.Path), new System.Text.UTF8Encoding(false));
            bool ended = RunHelper(list, output, threads, progress, token);
            var begun = new HashSet<int>();
            bool anyLine = false;
            if (File.Exists(output)) {
                foreach (string line in File.ReadLines(output, System.Text.Encoding.UTF8)) {
                    anyLine = true;
                    if (line.StartsWith("go ", StringComparison.Ordinal)) {
                        if (int.TryParse(line.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) begun.Add(i);
                        continue;
                    }
                    if (SimilarReader.Parse(line) is not { } read || read.Index >= batch.Count) continue;
                    Keep(batch[read.Index], read.Read);
                    begun.Remove(read.Index);
                }
            }
            // A helper that ended without a word did not run at all (not this program, or kept from starting):
            // the rest is read here.
            if (!ended && !anyLine) { helperBroken = true; return ReadBatch(batch, threads, progress, token); }
            return ended ? null : begun.Order().ToList();
        } finally {
            try { Directory.Delete(folder, true); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
    }

    static void Keep(SimilarFile file, SimilarRead read) {
        lock (SimilarFiles.Gate) {
            if (read.Width > 0) { file.Width = read.Width; file.Height = read.Height; }
            file.Flat = read.Flat;
            file.BrightnessSpread = read.BrightnessSpread;
            file.Moving = read.Moving;
            if (read.HasHash) { file.Hash = read.Hash; file.HasHash = true; }
            else if (read.Failed) file.Failed = true;
        }
    }

    // The helper: this same program with --similar. True when it ended well.
    bool RunHelper(string list, string output, int threads, Action<int> progress, CancellationToken token) {
        var start = new ProcessStartInfo(Environment.ProcessPath!) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (string a in new[] {
            StartArgs.SimilarSwitch, list, output,
            threads.ToString(CultureInfo.InvariantCulture),
            MathParams.Current.SimilarFlatStd.ToString("0.###", CultureInfo.InvariantCulture),
        }) start.ArgumentList.Add(a);
        ChildJobs.UsePaths(start, catalog.Paths);
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => {
            if (e.Data == null || !e.Data.StartsWith("progress ", StringComparison.Ordinal)) return;
            var parts = e.Data.Split(' ');
            if (parts.Length == 3 && int.TryParse(parts[1], out int n)) progress(n);
        };
        process.ErrorDataReceived += (_, _) => { };
        process.Start();
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using (token.Register(() => { try { process.Kill(entireProcessTree: true); } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { } })) {
            process.WaitForExit();
        }
        token.ThrowIfCancellationRequested();
        return process.ExitCode == 0;
    }

    // ----- groups -----

    bool grouping, groupAgain;
    CancellationTokenSource? groupingStop;
    int version;
    /// <summary>The groups are being made again.</summary>
    public bool Grouping => grouping || groupAgain;

    /// <summary>The groups are made again (on a worker) with what is newest; one at a time.</summary>
    public void Regroup() {
        IoGuard.AssertOnUi();
        int mine = ++version;
        if (grouping) { groupAgain = true; return; }
        grouping = true;
        groupAgain = false;
        var cancel = groupingStop = new CancellationTokenSource();
        var stop = cancel.Token;
        var snapshot = files;
        var model = catalog.Model;
        // What the person judged to be different photos; and an original is not matched with a file made from it (they are
        // the same picture, and one of them would be offered for deleting), unless the settings ask for that.
        var apart = notSame;
        string madeRule = MadeShow.RuleAt(AppState.Settings, PlaceKind.Similar);
        if (!MadeShow.ShowsAll(madeRule, model)) {
            var more = new HashSet<(long, long)>(notSame);
            MadeShow.AddApart(more, model, madeRule);
            apart = more;
        }
        int most = SimilarFiles.Levels[Level];
        Task.Run(() => {
            var clock = Stopwatch.StartNew();
            // Records and covers as they are now (a cover made meanwhile counts for "keep").
            foreach (var f in snapshot) {
                long id = model.Volumes.TryStore(f.Path, out var place) ? model.ItemAt(place, f.CaseExact)?.Id ?? 0 : 0;
                if (id == 0 && !model.IsKept(f.Folder)) id = SessionId(f);
                f.ItemId = id;
                f.HasCover = id != 0 && model.ShownCoversOf(id).Count > 0;
            }
            var e = SimilarGroups.Exact(snapshot);
            var n = SimilarGroups.Near(snapshot, most, apart, stop);
            // The dates shown on the tiles are read now, off the screen thread (a photo's "taken" date is in the file).
            foreach (var f in e.Concat(n).SelectMany(g => g.Files)) ReadDates(f);
            return (e, n, clock.Elapsed.TotalMilliseconds);
        }, stop).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            groupingStop = null;
            cancel.Dispose();
            grouping = false;
            if (task.IsCompletedSuccessfully && mine == version) {
                (exact, near, double ms) = task.Result;
                LastTimes = LastTimes with { GroupMs = ms };
                groupsSignal.Raise();
                Tell();
            } else if (task.Exception != null) ErrorLog.Quiet(task.Exception.InnerException ?? task.Exception);
            if (groupAgain) Regroup();
        }, DispatcherPriority.Background), TaskScheduler.Default);
    }

    static void ReadDates(SimilarFile file) {
        if (file.DatesRead) return;
        file.DatesRead = true;
        if (!ExifDate.Has(file.Name)) return;
        try {
            using var s = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024);
            var head = new byte[(int)Math.Min(ExifDate.HeadBytes, s.Length)];
            int n = s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            // (The camera wrote its local time: kept as it is, shown as it is.)
            if (ExifDate.Read(head.AsSpan(0, n)) is { } taken) file.TakenFt = DateTime.SpecifyKind(taken, DateTimeKind.Utc).ToFileTimeUtc();
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { }
    }

    /// <summary>Files that went to the Recycle Bin leave the groups.</summary>
    public void Removed(IEnumerable<SimilarFile> gone) {
        var set = gone.ToHashSet();
        if (set.Count == 0) return;
        files = files.Where(f => !set.Contains(f)).ToList();
        lock (knownGate) foreach (var f in set) known.Remove(KnownKey(f));
        Regroup();
    }

    /// <summary>The groups a file is in, exact ones first.</summary>
    public List<SimilarGroup> GroupsOf(SimilarFile file) => exact.Concat(near).Where(g => g.Files.Contains(file)).OrderByDescending(g => g.Exact).ToList();

    /// <summary>The person says these pictures aren't the same: remembered as pairs of their records (made for them
    /// if they have none), so they aren't grouped together again.</summary>
    public async Task NotSame(SimilarGroup group, SimilarFile? only) {
        var pairs = new List<(SimilarFile, SimilarFile)>();
        for (int i = 0; i < group.Files.Count; i++)
            for (int j = i + 1; j < group.Files.Count; j++) {
                var a = group.Files[i]; var b = group.Files[j];
                if (only != null && a != only && b != only) continue;
                pairs.Add((a, b));
            }
        if (pairs.Count == 0) return;
        try {
            var ids = new Dictionary<SimilarFile, long>();
            foreach (var f in pairs.SelectMany(p => new[] { p.Item1, p.Item2 }).Distinct()) {
                // A file of a folder not added to GanJik gets no record (its name is never written down): the judgement
                // holds for this run only.
                if (!catalog.Model.IsKept(f.Folder)) { ids[f] = f.ItemId = SessionId(f); continue; }
                var item = await catalog.ItemForSimilar(f);
                if (item != null) { ids[f] = item.Id; f.ItemId = item.Id; }
            }
            var known = pairs.Where(p => ids.ContainsKey(p.Item1) && ids.ContainsKey(p.Item2)).Select(p => (ids[p.Item1], ids[p.Item2])).ToList();
            await library.AddNotSame(known.Where(p => p.Item1 > 0 && p.Item2 > 0).ToList());
            var next = new HashSet<(long, long)>(notSame);
            foreach (var (a, b) in known) next.Add(a < b ? (a, b) : (b, a));
            notSame = next;
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) { ErrorLog.Quiet(problem); }
        Regroup();
    }

    // ----- one tidying up or recycling at a time in the whole program -----

    public bool TryBegin() {
        if (Busy || Working) return false;
        Working = true;
        StopWork = false;
        Tell();
        return true;
    }

    public void End() {
        Working = false;
        StopWork = false;
        Tell();
    }

    public void SetPhase(string text) { phase = text; Tell(); }

    /// <summary>For the checks: groups as if a search had found them.</summary>
    internal void UseForChecks(IReadOnlyList<SimilarFile> all, IReadOnlyList<SimilarGroup> exactGroups, IReadOnlyList<SimilarGroup> nearGroups) {
        files = all; exact = exactGroups; near = nearGroups;
        HasResult = true;
        phase = "";
        groupsSignal.Raise();
        Tell();
    }
}
