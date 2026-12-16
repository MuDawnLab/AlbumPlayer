using System.Collections.Concurrent;

namespace AlbumPlayer.Core;

/// <summary>
/// Every folder list the program holds in memory right now: the remembered lists of folders added to GanJik (and
/// the folders inside them), and the lists of other folders looked at in this run (those are never written down).
/// Workers put lists in; the screen and the view workers read them. Reading never waits.
/// </summary>
public sealed class ListingBook {
    readonly ConcurrentDictionary<string, FolderListing> lists = new(StringComparer.OrdinalIgnoreCase);
    readonly Lock writing = new();   // one change at a time; reading never takes it

    /// <summary>Raised (on the thread that put it) when a folder's list is new or different.</summary>
    public event Action<string>? Changed;

    public int Count => lists.Count;

    public FolderListing? Find(string path) => lists.GetValueOrDefault(PathText.TrimEnd(path));

    /// <summary>Every list there is, in no order.</summary>
    public IEnumerable<FolderListing> All => lists.Values;

    /// <summary>Puts a list in. Returns false when what was there is the same (nothing is raised).</summary>
    public bool Put(FolderListing listing, bool quiet = false) {
        string key = PathText.TrimEnd(listing.Path);
        bool same;
        // The newest list always takes the place of the old one (it may differ only in what is not shown, such as
        // which files have a saved tile picture); the screen is told only when something it lays out changed.
        lock (writing) {
            same = lists.TryGetValue(key, out var old) && Same(old, listing);
            lists[key] = listing;
        }
        if (!same && !quiet) Changed?.Invoke(key);
        return !same;
    }

    /// <summary>
    /// Changes a folder's list in one step: <paramref name="change"/> is given the list that is there now (null:
    /// none) and answers the list to put in its place (null: leave it as it is). Two workers that both start from
    /// "what is there" can never undo each other: a fresh reading of the disk and what tile making learned are each
    /// laid over whatever the other one just put in.
    /// </summary>
    /// <returns>The list that is there afterwards, and whether the screen has something to lay out again.</returns>
    public (FolderListing? Now, bool Changed) Change(string path, Func<FolderListing?, FolderListing?> change, bool quiet = false) {
        string key = PathText.TrimEnd(path);
        FolderListing? next;
        bool same;
        lock (writing) {
            lists.TryGetValue(key, out var old);
            next = change(old);
            if (next == null) return (old, false);
            same = old != null && Same(old, next);
            lists[key] = next;
        }
        if (!same && !quiet) Changed?.Invoke(key);
        return (next, !same);
    }

    public void Forget(string path) {
        bool gone;
        lock (writing) gone = lists.TryRemove(PathText.TrimEnd(path), out _);
        if (gone) Changed?.Invoke(PathText.TrimEnd(path));
    }

    /// <summary>Forgets a folder and everything under it (a folder taken out of GanJik, a drive unplugged for good).</summary>
    public void ForgetTree(string root) {
        lock (writing)
            foreach (string key in lists.Keys)
                if (PathText.IsUnder(key, root)) lists.TryRemove(key, out _);
    }

    /// <summary>The lists of a folder and of every folder under it that is known, the folder itself first, then in
    /// the order of their paths. Folders the lists themselves name as hidden, system or links are left out below
    /// the root (the old app's rule for gathering).</summary>
    public List<FolderListing> Tree(string root, bool skipHiddenAndLinks = true, CancellationToken stop = default) {
        string start = PathText.TrimEnd(root);
        var found = new List<FolderListing>();
        var pending = new Stack<string>();
        pending.Push(start);
        while (pending.Count > 0) {
            stop.ThrowIfCancellationRequested();
            string path = pending.Pop();
            if (!lists.TryGetValue(path, out var listing)) continue;
            found.Add(listing);
            // Pushed in reverse so they come off in name order.
            for (int i = listing.Folders.Count - 1; i >= 0; i--) {
                stop.ThrowIfCancellationRequested();
                var folder = listing.Folders[i];
                if (skipHiddenAndLinks && (folder.Hidden || folder.System || folder.Link)) continue;
                pending.Push(PathText.Join(path, folder.Name));
            }
        }
        return found;
    }

    /// <summary>Carries what is known about each picture's shape (and its saved tile) over to a fresh reading: a
    /// file that is the same file (name, size, changed time) keeps it.</summary>
    public static FolderListing KeepKnown(FolderListing fresh, FolderListing? old) {
        if (old == null || old.Files.Count == 0 || fresh.Files.Count == 0) return fresh;
        var known = new Dictionary<string, FileEntry>(old.Files.Count, old.CaseSensitive || fresh.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var file in old.Files) if (file.Width > 0 || file.TileSaved) known[file.Name] = file;
        if (known.Count == 0) return fresh;
        FileEntry[]? changed = null;
        for (int i = 0; i < fresh.Files.Count; i++) {
            var file = fresh.Files[i];
            if (!known.TryGetValue(file.Name, out var was) || was.Size != file.Size || was.ModifiedFt != file.ModifiedFt) continue;
            bool takeSize = file.Width <= 0 && was.Width > 0, takeSaved = !file.TileSaved && was.TileSaved;
            if (!takeSize && !takeSaved) continue;
            changed ??= fresh.Files.ToArray();
            changed[i] = file with {
                Width = takeSize ? was.Width : file.Width, Height = takeSize ? was.Height : file.Height, TileSaved = file.TileSaved || was.TileSaved,
            };
        }
        return changed == null ? fresh : new FolderListing {
            Path = fresh.Path, Files = changed, Folders = fresh.Folders, Subtitles = fresh.Subtitles, SubtitleCreated = fresh.SubtitleCreated,
            CaseSensitive = fresh.CaseSensitive, Remembered = fresh.Remembered, ReadUtc = fresh.ReadUtc,
        };
    }

    /// <summary>The same files and folders (names, sizes, times, shapes)? Then the screen has nothing to redo.</summary>
    public static bool Same(FolderListing a, FolderListing b) {
        if (ReferenceEquals(a, b)) return true;
        if (a.Files.Count != b.Files.Count || a.Folders.Count != b.Folders.Count || a.Subtitles.Count != b.Subtitles.Count ||
            a.CaseSensitive != b.CaseSensitive) return false;
        for (int i = 0; i < a.Files.Count; i++) {
            var x = a.Files[i];
            var y = b.Files[i];
            if (x.Size != y.Size || x.ModifiedFt != y.ModifiedFt || x.Width != y.Width || x.Height != y.Height ||
                !string.Equals(x.Name, y.Name, StringComparison.Ordinal)) return false;
        }
        for (int i = 0; i < a.Folders.Count; i++) {
            var x = a.Folders[i];
            var y = b.Folders[i];
            if (x.Hidden != y.Hidden || x.System != y.System || x.Link != y.Link || !string.Equals(x.Name, y.Name, StringComparison.Ordinal)) return false;
        }
        for (int i = 0; i < a.Subtitles.Count; i++)
            if (!string.Equals(a.Subtitles[i], b.Subtitles[i], StringComparison.Ordinal) ||
                a.SubtitleCreated?.GetValueOrDefault(a.Subtitles[i]) != b.SubtitleCreated?.GetValueOrDefault(b.Subtitles[i])) return false;
        return true;
    }

    /// <summary>What making a tile learned about one file: the file it was (name, size, changed time), its picture's
    /// size, and whether a tile picture of it is now saved on C:.</summary>
    public readonly record struct TileNote(string Name, long Size, long ModifiedFt, int Width, int Height, bool Saved);

    /// <summary>A copy of a list with what tile making learned filled in, for as many files as there are notes.
    /// A note for a file that is no longer the same file (other size or time, or gone) is dropped. Null when
    /// nothing is new.</summary>
    public static FolderListing? WithTiles(FolderListing listing, IReadOnlyList<TileNote> notes) {
        if (notes.Count == 0) return null;
        var byName = new Dictionary<string, TileNote>(notes.Count, listing.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes) {
            // Several notes for one file (it was fetched small, then bigger): the size of the biggest, saved if any said so.
            if (byName.TryGetValue(note.Name, out var have))
                byName[note.Name] = (note.Width >= have.Width ? note : have) with { Saved = note.Saved || have.Saved };
            else byName[note.Name] = note;
        }
        FileEntry[]? files = null;
        for (int i = 0; i < listing.Files.Count; i++) {
            var file = listing.Files[i];
            if (!byName.TryGetValue(file.Name, out var note) || note.Size != file.Size || note.ModifiedFt != file.ModifiedFt) continue;
            int width = note.Width > 0 && note.Height > 0 ? note.Width : file.Width, height = note.Width > 0 && note.Height > 0 ? note.Height : file.Height;
            // The shape a tile was first laid out with stays unless the new picture really is another shape: a
            // bigger copy of the same picture differs by a rounding and must not shuffle the grid.
            if (file.Width > 0 && file.Height > 0 && Math.Abs((double)width / height - file.Aspect) < 0.02 * file.Aspect) { width = file.Width; height = file.Height; }
            bool saved = file.TileSaved || note.Saved;
            if (width == file.Width && height == file.Height && saved == file.TileSaved) continue;
            files ??= listing.Files.ToArray();
            files[i] = file with { Width = width, Height = height, TileSaved = saved };
        }
        return files == null ? null : new FolderListing {
            Path = listing.Path, Files = files, Folders = listing.Folders, Subtitles = listing.Subtitles, SubtitleCreated = listing.SubtitleCreated,
            CaseSensitive = listing.CaseSensitive, Remembered = listing.Remembered, ReadUtc = listing.ReadUtc,
        };
    }

    /// <summary>A copy of a list with what tile making learned about one file filled in: its picture's size and
    /// whether a tile picture is now saved on C:. Null when the file is not in the list (it changed meanwhile:
    /// size and time must still be the ones the tile was made from) or nothing is new.</summary>
    public static FolderListing? WithTile(FolderListing listing, string name, long size, long modifiedFt, int width, int height, bool saved) {
        for (int i = 0; i < listing.Files.Count; i++) {
            var file = listing.Files[i];
            if (!string.Equals(file.Name, name, listing.NameComparison)) continue;
            if (file.Size != size || file.ModifiedFt != modifiedFt) return null;
            bool tileSaved = file.TileSaved || saved;
            if (width <= 0 || height <= 0) { width = file.Width; height = file.Height; }
            if (file.Width == width && file.Height == height && file.TileSaved == tileSaved) return null;
            var files = listing.Files.ToArray();
            files[i] = file with { Width = width, Height = height, TileSaved = tileSaved };
            return new FolderListing {
                Path = listing.Path, Files = files, Folders = listing.Folders, Subtitles = listing.Subtitles, SubtitleCreated = listing.SubtitleCreated,
                CaseSensitive = listing.CaseSensitive, Remembered = listing.Remembered, ReadUtc = listing.ReadUtc,
            };
        }
        return null;
    }
}
