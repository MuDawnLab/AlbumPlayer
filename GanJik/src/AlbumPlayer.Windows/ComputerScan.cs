using System.Collections.Concurrent;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>What looking through the whole computer is asked to do.</summary>
public sealed class ScanRequest {
    /// <summary>Where to start: drive roots ("C:\") and any other folders.</summary>
    public List<string> Roots { get; init; } = new();
    public bool Hidden { get; init; }
    public bool SkipSystem { get; init; } = true;
    /// <summary>Folders left out whatever else is chosen (GanJik's own records, folders the person took out).</summary>
    public Func<string, bool> Excluded { get; init; } = _ => false;
    public int RootsAtOnce { get; init; } = 1;
    public int WorkersPerRoot { get; init; } = 3;
    /// <summary>False to never ask Everything (the checks).</summary>
    public bool AskEverything { get; init; } = true;
}

/// <summary>Counts while the computer is looked through; shown so it never looks frozen.</summary>
public sealed class ScanProgress {
    int folders, pictureFolders, unreadable;
    public int Folders => folders;
    public int PictureFolders => pictureFolders;
    public int Unreadable => unreadable;
    /// <summary>True when the list of folders came from Everything.</summary>
    public bool FromEverything { get; internal set; }
    internal void Folder() => Interlocked.Increment(ref folders);
    internal void Pictures() => Interlocked.Increment(ref pictureFolders);
    internal void CouldNotRead() => Interlocked.Increment(ref unreadable);
}

/// <summary>
/// Looks through the whole computer for folders that have photos or videos right inside them (for the "no cover
/// yet" collection). This is a place where lag is allowed: it runs behind, needs no administrator rights, and can
/// be stopped (what was found so far is kept).
///
/// Two ways to the same answer. When Everything (voidtools) is running and reads a drive whole, it is asked which
/// folders hold photos, and only those folders are read. Every other drive, every folder Everything was told to
/// leave out, and everything when Everything is not there or answers oddly, is read the plain way: folder by
/// folder, many names at a time, a few workers to a drive and only so many drives at once, so two hard disks
/// never fight. The same folders are left out either way.
/// </summary>
public static class ComputerScan {
    // Windows' own and programs' folders: thousands of icons nobody makes covers for.
    static readonly HashSet<string> TopSystem = new(StringComparer.OrdinalIgnoreCase) {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "PerfLogs", "$Recycle.Bin", "System Volume Information",
        "Recovery", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "Config.Msi", "MSOCache", "Intel", "AMD", "NVIDIA", "OneDriveTemp",
    };
    static readonly HashSet<string> AnywhereSystem = new(StringComparer.OrdinalIgnoreCase) {
        "AppData", "$Recycle.Bin", "System Volume Information", "node_modules", "__pycache__", ".git",
    };

    /// <summary>Is a folder left out: hidden, a system folder, or one the request excludes. top: it sits right on a drive.</summary>
    public static bool Skip(string name, bool hidden, bool system, bool top, string full, ScanRequest request) {
        if (!request.Hidden && hidden) return true;
        if (request.SkipSystem && (system || AnywhereSystem.Contains(name) || (top && TopSystem.Contains(name)))) return true;
        return request.Excluded(full);
    }

    /// <summary>The folders that have photos or videos right inside them, each with its list. Files kept in the
    /// cloud only are left out (listing them must never start a download).</summary>
    public static List<FolderListing> Run(ScanRequest request, ScanProgress progress, CancellationToken stop) {
        IoGuard.AssertOffUi();
        var found = new ConcurrentBag<FolderListing>();
        var roots = request.Roots.Select(PathText.TrimEnd).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var plain = roots;
        if (request.AskEverything) {
            try { plain = FromEverything(roots, request, progress, found, stop); }
            catch (OperationCanceledException) { return found.ToList(); }
            catch (Exception problem) when (problem is IOException or TimeoutException) {
                // Everything went away or answered something unexpected: the plain way, from the start.
                ErrorLog.Quiet(problem);
                found = new ConcurrentBag<FolderListing>();
                plain = roots;
            }
        }
        if (plain.Count > 0 && !stop.IsCancellationRequested) {
            var seen = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try {
                Parallel.ForEach(plain, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, request.RootsAtOnce), CancellationToken = stop },
                    root => ReadTree(root, request, progress, found, seen, stop));
            } catch (OperationCanceledException) { } // what was found so far is kept: [Stop] shows it
        }
        // The same folder reached twice (a root inside another root) counts once.
        return found.GroupBy(l => l.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    // One tree, read by a few workers that share a stack of folders still to read.
    static void ReadTree(string root, ScanRequest request, ScanProgress progress, ConcurrentBag<FolderListing> found,
        ConcurrentDictionary<string, bool> seen, CancellationToken stop) {
        var waiting = new ConcurrentStack<string>();
        waiting.Push(root);
        int busy = 0;
        void Work() {
            using var behind = BehindThreads.Enter();
            while (!stop.IsCancellationRequested) {
                // Counted as busy before taking a folder, so no worker sees "empty and nobody busy" in between.
                Interlocked.Increment(ref busy);
                if (!waiting.TryPop(out string? path)) {
                    if (Interlocked.Decrement(ref busy) == 0 && waiting.IsEmpty) return;
                    Thread.Sleep(2);
                    continue;
                }
                try {
                    if (!seen.TryAdd(path, true)) continue;
                    progress.Folder();
                    var listing = ReadOne(path, request, out var inner);
                    if (listing == null) { progress.CouldNotRead(); continue; }
                    if (listing.Files.Count > 0) { found.Add(listing); progress.Pictures(); }
                    foreach (string folder in inner) waiting.Push(folder);
                } finally { Interlocked.Decrement(ref busy); }
            }
        }
        var workers = Enumerable.Range(0, Math.Max(1, request.WorkersPerRoot))
            .Select(_ => Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(workers);
    }

    // One folder: its list, and the folders inside to read next. Null when it could not be read.
    static FolderListing? ReadOne(string path, ScanRequest request, out List<string> inner) {
        inner = new List<string>();
        List<FolderReader.RawEntry> entries;
        bool caseSensitive;
        try { entries = FolderReader.ReadRaw(path, out caseSensitive); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
        bool top = PathText.IsRoot(path);
        foreach (var entry in entries) {
            if (!entry.IsFolder || entry.IsLink) continue;
            string full = PathText.Join(path, entry.Name);
            if (!Skip(entry.Name, entry.IsHidden, entry.IsSystem, top, full, request)) inner.Add(full);
        }
        return FolderReader.ListingOf(path, entries, caseSensitive, trustFileIds: false, skipCloudOnly: true);
    }

    // Asks Everything for the folders that hold photos on the drives it reads whole, and reads those folders.
    // Returns the roots (and folders) still to be read the plain way.
    static List<string> FromEverything(List<string> roots, ScanRequest request, ScanProgress progress, ConcurrentBag<FolderListing> found, CancellationToken stop) {
        var settings = EverythingSettings.Read();
        // Everything set to leave out files or hidden/system folders we want: it can't give the whole answer.
        if (settings == null || !settings.Usable(request.Hidden, request.SkipSystem)) return roots;
        using var everything = EverythingClient.Open();
        if (everything == null) return roots;
        // Only NTFS drives Everything reads whole are trusted; everything else is read the plain way.
        var indexed = new List<string>();
        var plain = new List<string>();
        foreach (string root in roots) {
            int drive = root.Length >= 2 && root[1] == ':' ? char.ToUpperInvariant(root[0]) - 'A' : -1;
            if (drive is >= 0 and < 26 && everything.DriveIndexed(drive)) indexed.Add(root); else plain.Add(root);
        }
        var verdicts = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // Folders the person told Everything to leave out are read the plain way, unless the plain way would have
        // left them out too (a folder under Windows or AppData, a hidden one, one the person took out).
        foreach (string left in settings.ExcludedFolders) {
            string? under = indexed.FirstOrDefault(r => PathText.IsUnder(left, r));
            if (under != null && !request.Excluded(left) && Allowed(left, under, request, verdicts, progress)) plain.Add(left);
        }
        if (indexed.Count == 0) return plain;

        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string search = "ext:" + string.Join(";", FileKinds.PhotoExtensions.Concat(FileKinds.VideoExtensions).Select(e => e.TrimStart('.')).Distinct());
        everything.Each(search, (folder, name) => { if (FileKinds.IsMedia(name)) folders.Add(PathText.TrimEnd(folder)); }, stop);
        progress.FromEverything = true;
        foreach (string folder in folders) {
            // [Stop] stops: the folders read so far are what it shows.
            if (stop.IsCancellationRequested) break;
            string? root = indexed.FirstOrDefault(r => PathText.IsUnder(folder, r));
            if (root == null || settings.ExcludedFolders.Any(x => PathText.IsUnder(folder, x))) continue;
            progress.Folder();
            if (!Allowed(folder, root, request, verdicts, progress)) continue;
            // The folder is read now: Everything said which folder, the disk says what is in it today.
            var listing = ReadOne(folder, request, out _);
            if (listing == null) { progress.CouldNotRead(); continue; }
            if (listing.Files.Count > 0) { found.Add(listing); progress.Pictures(); }
        }
        stop.ThrowIfCancellationRequested();
        return plain;
    }

    // The same folders the plain way leaves out: each folder between the root and this one is checked once.
    static bool Allowed(string folder, string root, ScanRequest request, Dictionary<string, bool> verdicts, ScanProgress progress) {
        if (folder.Length <= PathText.TrimEnd(root).Length) return true;
        if (verdicts.TryGetValue(folder, out bool known)) return known;
        string? parent = PathText.Parent(folder);
        bool ok;
        if (parent == null) ok = true;
        else if (!Allowed(parent, root, request, verdicts, progress)) ok = false;
        else {
            // The folder's own marks are in its parent's list.
            ok = false;
            try {
                string name = PathText.NameOf(folder);
                foreach (var entry in FolderReader.ReadRaw(parent, out _)) {
                    if (!entry.IsFolder) continue;
                    string full = PathText.Join(parent, entry.Name);
                    bool allowed = !entry.IsLink && !Skip(entry.Name, entry.IsHidden, entry.IsSystem, PathText.IsRoot(parent), full, request);
                    // Every folder of this parent is known now: its brothers need not read the parent again.
                    verdicts.TryAdd(full, allowed);
                    if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) ok = allowed;
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { progress.CouldNotRead(); }
        }
        verdicts[folder] = ok;
        return ok;
    }
}
