using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.Files;

/// <summary>
/// What the file work needs from the rest of the program, standing on its own: it reads the drives itself and
/// only notes what it is told. The program proper gives the file work its own host (the catalog); this one is for
/// running the file work without any window, in the tests and in tools.
/// </summary>
public sealed class StandaloneHost : IFileWorkHost {
    readonly LibraryStore library;
    readonly Lock gate = new();
    volatile VolumeTable table = VolumeTable.Empty;
    List<MountedVolume> mounted = new();
    readonly List<RecordsChange> changes = new();
    readonly HashSet<string> changedFolders = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> recycled = new();

    public StandaloneHost(LibraryStore library, string? dataRoot = null) { this.library = library; DataRoot = dataRoot; }

    public VolumeTable Volumes => table;
    public string? DataRoot { get; }
    /// <summary>Takes the place of the real Recycle Bin when set (a folder that plays it).</summary>
    public Action<string>? RecycleWith { get; set; }
    public Func<string, string>? RecycleTo { get; set; }

    public IReadOnlyList<RecordsChange> Changes { get { lock (gate) return changes.ToList(); } }
    public IReadOnlyCollection<string> ChangedFolders { get { lock (gate) return changedFolders.ToList(); } }
    /// <summary>Where each recycled file is inside the Recycle Bin, as Windows said ("" when it did not).</summary>
    public IReadOnlyList<string> RecycledTo { get { lock (gate) return recycled.ToList(); } }

    /// <summary>Asks the drives that are plugged in now and matches them with the known ones.</summary>
    public async Task Refresh() {
        var drives = new List<MountedVolume>();
        await AlbumPlayer.Windows.Volumes.ReadAll(drive => { lock (drives) drives.Add(drive); }).ConfigureAwait(false);
        await Use(drives).ConfigureAwait(false);
    }

    /// <summary>Takes these as the drives plugged in now (the tests plug in drives that don't exist).</summary>
    public async Task Use(IEnumerable<MountedVolume> drives) {
        var list = drives.ToList();
        var known = await library.LoadVolumes().ConfigureAwait(false);
        lock (gate) { mounted = list; table = new VolumeTable(known, list); }
    }

    public async Task<StoredPath?> StoreFor(string fullPath) {
        if (table.TryStore(fullPath, out var place)) return place;
        string? letter = VolumeTable.LetterOf(fullPath);
        if (letter == null) return null;
        List<MountedVolume> all;
        lock (gate) all = mounted.ToList();
        var drive = all.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
        if (drive == null) {
            drive = await Task.Run(() => AlbumPlayer.Windows.Volumes.Read(letter)).ConfigureAwait(false);
            if (drive == null) return null;
            all.Add(drive);
        }
        if (await library.EnsureVolume(drive, all).ConfigureAwait(false) == null) return null;
        await Use(all).ConfigureAwait(false);
        return table.TryStore(fullPath, out place) ? place : null;
    }

    public void Recycle(string path) => SendToBin(path, null);
    public string RecycleChecked(string path, FileStamp expected) => SendToBin(path, expected);
    string SendToBin(string path, FileStamp? expected) {
        if (RecycleTo != null) return RecycleTo(path);
        if (RecycleWith != null) { RecycleWith(path); return ""; }
        // Windows wants its shell work on a thread of the single-threaded kind.
        string where = StaWorker.Run(() => ShellCalls.Recycle(path, expected: expected)).GetAwaiter().GetResult();
        lock (gate) recycled.Add(where);
        return where;
    }

    public void RecordsChanged(RecordsChange change) { lock (gate) changes.Add(change); }

    public void FilesChanged(IReadOnlyCollection<string> folders) { lock (gate) foreach (string folder in folders) changedFolders.Add(folder); }
}
