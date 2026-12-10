namespace AlbumPlayer.Core;

/// <summary>
/// Which originals came to a page after its order was shuffled: they stand behind all the others, in the order the page is
/// sorted by, until it is shuffled again or gone to anew (the old app's shuffledOrder: what is not in it comes last).
/// One of these is made per shuffle. A folder that was still being read when it was shuffled is taken in with that reading.
/// </summary>
/// <param name="sinceUtc">When it was shuffled, or gone to with a shuffled order.</param>
public sealed class ShuffleArrivals(long sinceUtc) {
    sealed class Folder { public required FolderListing Known; public int Reads; public bool Settled; }

    /// <summary>A folder as it was then and as it is now.</summary>
    public readonly record struct Change(FolderListing Was, FolderListing Now);

    readonly Dictionary<string, Folder> folders = new(StringComparer.OrdinalIgnoreCase);
    readonly Lock gate = new();
    readonly Dictionary<FolderListing, HashSet<string>> names = new(ReferenceEqualityComparer.Instance);
    IReadOnlyList<Change> countedOf = [];
    object? countedNames;
    IReadOnlySet<string>? counted;
    HashSet<long>? items;

    /// <summary>The folders of the page that are not as they were. Only references are compared (screen thread).</summary>
    /// <param name="reading">Is the disk being read for this folder?</param>
    /// <param name="reads">How many times it was read so far.</param>
    public IReadOnlyList<Change> Note(IReadOnlyList<FolderListing> listings, Func<string, bool> reading, Func<string, int> reads) {
        List<Change>? changes = null;
        foreach (var listing in listings) {
            if (!folders.TryGetValue(listing.Path, out var folder)) {
                // A folder that its parent did not have then: all of it came since. Any other is only read in late.
                bool came = PathText.Parent(listing.Path) is { } parent && folders.TryGetValue(parent, out var above) && above.Settled &&
                    !above.Known.Folders.Any(f => string.Equals(f.Name, PathText.NameOf(listing.Path), StringComparison.OrdinalIgnoreCase));
                folder = folders[listing.Path] = new Folder {
                    Known = came ? new FolderListing { Path = listing.Path } : listing, Reads = reads(listing.Path),
                    Settled = came || listing.ReadUtc >= sinceUtc || !reading(listing.Path),
                };
            } else if (!folder.Settled && !ReferenceEquals(folder.Known, listing)) {
                // (Read more than once since: this is not that reading any more, and it changed nothing.)
                int since = reads(listing.Path) - folder.Reads;
                if (since <= 1) folder.Known = listing;
                folder.Settled = since >= 1;
            }
            if (!ReferenceEquals(folder.Known, listing)) (changes ??= []).Add(new Change(folder.Known, listing));
        }
        return changes ?? (IReadOnlyList<Change>)[];
    }

    /// <summary>The paths of the originals that came since; null when there are none. (On a worker, where there are many files.)</summary>
    /// <param name="namesBefore">Files that were given another name meanwhile, and the name each had: they did not come.</param>
    public IReadOnlySet<string>? In(IReadOnlyList<Change> changes, IReadOnlyDictionary<string, string>? namesBefore, CancellationToken stop = default) {
        if (changes.Count == 0) return null;
        lock (gate) {
            if (ReferenceEquals(countedNames, namesBefore) && countedOf.SequenceEqual(changes)) return counted;
            HashSet<string>? came = null;
            foreach (var (was, now) in changes) {
                stop.ThrowIfCancellationRequested();
                if (SameNames(was, now)) continue;
                if (!names.TryGetValue(was, out var known)) {
                    names[was] = known = new HashSet<string>(was.Files.Count, StringComparer.OrdinalIgnoreCase);
                    foreach (var file in was.Files) known.Add(file.Name);
                }
                foreach (var file in now.Files) {
                    if (known.Contains(file.Name)) continue;
                    string path = PathText.Join(now.Path, file.Name);
                    if (namesBefore != null && namesBefore.TryGetValue(path, out string? before) && known.Contains(before)) continue;
                    (came ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(path);
                }
            }
            (countedOf, countedNames, counted) = (changes, namesBefore, came);
            return came;
        }
    }

    /// <summary>The same for a page that is made of the records alone: its originals are known by their records.</summary>
    public IReadOnlySet<string>? In(IReadOnlyList<Tile> source) {
        lock (gate) {
            if (items == null) {
                items = [];
                foreach (var tile in source) items.Add(tile.ItemId);
                return null;
            }
            if (ReferenceEquals(countedNames, source)) return counted;
            HashSet<string>? came = null;
            foreach (var tile in source) if (!items.Contains(tile.ItemId)) (came ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(tile.Path);
            (countedNames, counted) = (source, came);
            return came;
        }
    }

    static bool SameNames(FolderListing a, FolderListing b) {
        if (a.Files.Count != b.Files.Count) return false;
        for (int i = 0; i < a.Files.Count; i++) if (!string.Equals(a.Files[i].Name, b.Files[i].Name, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
