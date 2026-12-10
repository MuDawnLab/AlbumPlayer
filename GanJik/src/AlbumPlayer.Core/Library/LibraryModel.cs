using System.Collections.Immutable;

namespace AlbumPlayer.Core;

/// <summary>
/// What the records hold, in memory, at one moment: the drives, the folders added to GanJik, the originals that
/// have a record and their covers. It never changes; every change makes a new one, so the screen and the workers
/// read it without locks and without asking the database.
/// </summary>
public sealed class LibraryModel {
    public static readonly LibraryModel Empty = new(VolumeTable.Empty, [], [], [], TagTable.Empty, MadeTable.Empty);

    readonly Dictionary<StoredPath, ItemRecord[]> itemsByPlace;
    readonly Dictionary<StoredPath, ItemRecord[]> recycledByPlace;
    readonly Dictionary<long, CoverRecord[]> coversByItem;
    readonly Dictionary<long, ItemRecord> itemsById;
    readonly Dictionary<long, CoverRecord> coversById;
    static readonly CoverRecord[] NoCovers = [];

    public VolumeTable Volumes { get; }
    /// <summary>The folders added to GanJik, in the order of the folder tree.</summary>
    public ImmutableArray<ShelfFolderRecord> Shelf { get; }
    public int ItemCount => itemsById.Count;
    public int CoverCount { get; }
    /// <summary>The tags and which originals carry them.</summary>
    public TagTable Tags { get; }
    /// <summary>What was made from which original (new files that stay tied to it).</summary>
    public MadeTable Made { get; }

    public LibraryModel(VolumeTable volumes, IEnumerable<ShelfFolderRecord> shelf, IEnumerable<ItemRecord> items, IEnumerable<CoverRecord> covers, TagTable? tags = null, MadeTable? made = null) {
        Volumes = volumes;
        Tags = tags ?? TagTable.Empty;
        Made = made ?? MadeTable.Empty;
        Shelf = [.. shelf.OrderBy(f => f.Rank).ThenBy(f => f.Id)];
        itemsById = new Dictionary<long, ItemRecord>();
        var byPlace = new Dictionary<StoredPath, List<ItemRecord>>();
        var recycled = new Dictionary<StoredPath, List<ItemRecord>>();
        foreach (var item in items) {
            itemsById[item.Id] = item;
            // The record of a file in the Recycle Bin is nobody's at its place: what is there now is another file until it
            // has been recognized.
            var places = item.RecycledUtc == 0 ? byPlace : recycled;
            if (!places.TryGetValue(item.Place, out var list)) places[item.Place] = list = new List<ItemRecord>(1);
            list.Add(item);
        }
        itemsByPlace = byPlace.ToDictionary(p => p.Key, p => p.Value.ToArray());
        recycledByPlace = recycled.ToDictionary(p => p.Key, p => p.Value.OrderByDescending(i => i.RecycledUtc).ToArray());
        coversByItem = covers.GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => CoverOrder.Sort(g));
        coversById = new Dictionary<long, CoverRecord>();
        foreach (var list in coversByItem.Values) foreach (var cover in list) coversById[cover.Id] = cover;
        CoverCount = coversById.Count;
    }

    public IEnumerable<ItemRecord> Items => itemsById.Values;
    public IEnumerable<CoverRecord> Covers => coversByItem.Values.SelectMany(list => list);
    public ItemRecord? Item(long id) => itemsById.GetValueOrDefault(id);

    /// <summary>
    /// The record of the original at this place, or null. Places are compared the way Windows compares names,
    /// without regard to case, except in a folder Windows was told to treat as case sensitive: there "A.jpg" and
    /// "a.jpg" are two files, and each has only the record written under exactly its own name.
    /// </summary>
    public ItemRecord? ItemAt(StoredPath place, bool caseSensitiveFolder = false) {
        if (!itemsByPlace.TryGetValue(place, out var found)) return null;
        if (caseSensitiveFolder) {
            foreach (var item in found) if (string.Equals(item.Place.Path, place.Path, StringComparison.Ordinal)) return item;
            return null;
        }
        // In an ordinary folder there is one file whatever the case; a record written while the folder was case
        // sensitive still belongs to it.
        return found[0];
    }

    /// <summary>The records of files that went to the Recycle Bin from this place, the last one first.</summary>
    public IReadOnlyList<ItemRecord> RecycledFrom(StoredPath place) => recycledByPlace.GetValueOrDefault(place, NoItems);
    public bool AnyRecycled => recycledByPlace.Count > 0;
    static readonly ItemRecord[] NoItems = [];

    /// <summary>The covers of an original that show in the grid (not hidden, not in the cover bin), in cover order.</summary>
    public IReadOnlyList<CoverRecord> ShownCoversOf(long itemId) {
        if (!coversByItem.TryGetValue(itemId, out var all)) return NoCovers;
        bool clean = true;
        foreach (var cover in all) if (cover.Hidden || cover.TrashedUtc != 0) { clean = false; break; }
        return clean ? all : all.Where(c => !c.Hidden && c.TrashedUtc == 0).ToArray();
    }

    public IReadOnlyList<CoverRecord> AllCoversOf(long itemId) => coversByItem.GetValueOrDefault(itemId, NoCovers);

    /// <summary>A cover by its number, or null.</summary>
    public CoverRecord? Cover(long coverId) => coversById.GetValueOrDefault(coverId);

    /// <summary>The covers in the cover bin, the one put there last first.</summary>
    public IReadOnlyList<CoverRecord> TrashedCovers() => Covers.Where(c => c.TrashedUtc != 0).OrderByDescending(c => c.TrashedUtc).ThenByDescending(c => c.Id).ToArray();

    /// <summary>How many covers of an original are hidden (and not in the bin).</summary>
    public int HiddenCoversOf(long itemId) => AllCoversOf(itemId).Count(c => c.Hidden && c.TrashedUtc == 0);

    /// <summary>The original as Windows names it now; null while its drive is not plugged in.</summary>
    public string? PathOf(ItemRecord item) => Volumes.FullPath(item.Place);

    // ----- the folders added to GanJik -----

    /// <summary>The added folder as Windows names it now; null while its drive is not plugged in.</summary>
    public string? PathOf(ShelfFolderRecord folder) => Volumes.FullPath(folder.Place);

    /// <summary>The added folder this path is in (the innermost one when added folders are nested), or null.
    /// Inside such a folder nothing may lag: its list and tile pictures are remembered on C:.</summary>
    public ShelfFolderRecord? ShelfFor(string fullPath) {
        if (Shelf.IsEmpty || !Volumes.TryStore(fullPath, out var place)) return null;
        return ShelfFor(place);
    }

    public ShelfFolderRecord? ShelfFor(StoredPath place) {
        ShelfFolderRecord? best = null;
        foreach (var folder in Shelf)
            if (place.IsUnder(folder.Place) && (best == null || folder.Place.Path.Length > best.Place.Path.Length)) best = folder;
        return best;
    }

    public bool IsKept(string fullPath) => ShelfFor(fullPath) != null;

    /// <summary>The added folder that is exactly this place, or null.</summary>
    public ShelfFolderRecord? ShelfAt(StoredPath place) {
        foreach (var folder in Shelf) if (folder.Place.Equals(place)) return folder;
        return null;
    }

    /// <summary>Added folders that are not inside another added folder: gathering all of them visits no file twice.</summary>
    public IReadOnlyList<ShelfFolderRecord> OutermostShelf(bool forUncovered = false) {
        var result = new List<ShelfFolderRecord>();
        foreach (var folder in Shelf) {
            if (forUncovered && folder.OffUncovered) continue;
            bool inside = false;
            foreach (var other in Shelf)
                if (other.Id != folder.Id && folder.Place.IsUnder(other.Place) && !folder.Place.Equals(other.Place) &&
                    !(forUncovered && other.OffUncovered)) { inside = true; break; }
            if (!inside) result.Add(folder);
        }
        return result;
    }

    // ----- changed copies -----

    public LibraryModel WithVolumes(VolumeTable volumes) => new(volumes, Shelf, itemsById.Values, Covers, Tags, Made);
    public LibraryModel WithShelf(IEnumerable<ShelfFolderRecord> shelf) => new(Volumes, shelf, itemsById.Values, Covers, Tags, Made);
    public LibraryModel WithItem(ItemRecord item) => new(Volumes, Shelf, itemsById.Values.Where(i => i.Id != item.Id).Append(item), Covers, Tags, Made);
    public LibraryModel WithCover(CoverRecord cover) => new(Volumes, Shelf, itemsById.Values, Covers.Where(c => c.Id != cover.Id).Append(cover), Tags, Made);
    public LibraryModel WithCovers(IEnumerable<CoverRecord> changed) {
        var byId = changed.ToDictionary(c => c.Id);
        return new(Volumes, Shelf, itemsById.Values, Covers.Where(c => !byId.ContainsKey(c.Id)).Concat(byId.Values), Tags, Made);
    }
    public LibraryModel WithoutCovers(IReadOnlyCollection<long> coverIds) => new(Volumes, Shelf, itemsById.Values, Covers.Where(c => !coverIds.Contains(c.Id)), Tags, Made);
    public LibraryModel WithTags(TagTable tags) => new(Volumes, Shelf, itemsById.Values, Covers, tags, Made);
    public LibraryModel WithMade(MadeTable made) => new(Volumes, Shelf, itemsById.Values, Covers, Tags, made);
    /// <summary>Several records at once (those that are there already are replaced).</summary>
    public LibraryModel WithItems(IReadOnlyCollection<ItemRecord> items) {
        if (items.Count == 0) return this;
        var ids = items.Select(i => i.Id).ToHashSet();
        return new(Volumes, Shelf, itemsById.Values.Where(i => !ids.Contains(i.Id)).Concat(items), Covers, Tags, Made);
    }

    /// <summary>
    /// The records as file work left them, in one go: originals that are at another place or look different now,
    /// originals whose records went (with their covers and tags), covers that went, and a folder that got another
    /// path (every original inside it and every added folder at or inside it follows; the record of a file in the
    /// Recycle Bin stays at the path Windows will put the file back to, as in the records on disk).
    /// </summary>
    public LibraryModel After(IReadOnlyCollection<ItemRecord> changed, IReadOnlyCollection<long> goneItems, IReadOnlyCollection<long> goneCovers,
            IReadOnlyList<(StoredPath From, StoredPath To)> folders, IReadOnlyList<ShelfFolderRecord>? shelfNow) {
        var gone = goneItems as HashSet<long> ?? new HashSet<long>(goneItems);
        var covers = goneCovers as HashSet<long> ?? new HashSet<long>(goneCovers);
        var items = new Dictionary<long, ItemRecord>(itemsById);
        foreach (long id in gone) items.Remove(id);
        foreach (var item in changed) if (!gone.Contains(item.Id)) items[item.Id] = item;
        foreach (var (from, to) in folders) {
            string was = from.Path.TrimEnd('\\'), now = to.Path.TrimEnd('\\');
            foreach (var item in items.Values.ToList())
                if (item.RecycledUtc == 0 && item.Place.IsUnder(from)) items[item.Id] = item with { Place = new StoredPath(to.VolumeId, now + item.Place.Path[was.Length..]) };
        }
        var tags = gone.Count == 0 ? Tags : Tags.WithoutItems(gone);
        return new LibraryModel(Volumes, shelfNow ?? Shelf, items.Values,
            gone.Count + covers.Count == 0 ? Covers : Covers.Where(c => !covers.Contains(c.Id) && !gone.Contains(c.ItemId)), tags,
            gone.Count == 0 ? Made : Made.WithoutItems(gone));
    }
}

/// <summary>
/// The order of an original's covers. Left to itself: a picture made outside first, then by where the scene is
/// in the video, then by when it was made; where the scene of one that is not a picture from outside is not known, by when
/// they were made alone. Covers the person put somewhere come first, in the places they were given, and those made since follow
/// in the order they were made; "back to the automatic order" takes those places away again. (The old app's InCoverOrder.)
/// </summary>
public static class CoverOrder {
    public static CoverRecord[] Sort(IEnumerable<CoverRecord> covers) {
        var all = covers as IReadOnlyCollection<CoverRecord> ?? covers.ToArray();
        // (The place of one that is hidden does not count.)
        static bool Placed(CoverRecord c) => c is { Rank: < After, Hidden: false, TrashedUtc: 0 };
        static bool IsAfter(CoverRecord c) => c.Rank >= After;
        bool arranged = all.Any(Placed);
        bool scenes = !arranged && all.All(c => c.IsOutside || c.SceneMs != null || IsAfter(c));
        return all.OrderBy(IsAfter)
            .ThenBy(c => IsAfter(c) ? 0 : arranged ? Placed(c) ? 0 : 1 : c.IsOutside ? 0 : 1)
            .ThenBy(c => Placed(c) || IsAfter(c) ? c.Rank!.Value : 0)
            .ThenBy(c => scenes && !c.IsOutside && !IsAfter(c) ? c.SceneMs!.Value : 0)
            .ThenBy(c => c.Id).ToArray();
    }

    /// <summary>A place from here on is "after all the others, in this order": thumbnails brought over from the old app to an
    /// original that had thumbnails made here. It is not a place the person gave, and changes nothing about those before them.</summary>
    public const double After = 1e9;

    /// <summary>
    /// The places to give every shown cover of an original so that one of them moves: -1 one earlier, 1 one later,
    /// int.MinValue to the very front. Null when it is already there. (Every cover of the original gets a place,
    /// so the order on screen is exactly the order kept.)
    /// </summary>
    public static IReadOnlyList<(long CoverId, double Rank)>? Moved(IReadOnlyList<CoverRecord> shown, long coverId, int by) {
        int at = -1;
        for (int i = 0; i < shown.Count; i++) if (shown[i].Id == coverId) { at = i; break; }
        if (at < 0) return null;
        int to = by == int.MinValue ? 0 : Math.Clamp(at + by, 0, shown.Count - 1);
        if (to == at) return null;
        var order = shown.ToList();
        var moving = order[at];
        order.RemoveAt(at);
        order.Insert(to, moving);
        var ranks = new List<(long, double)>(order.Count);
        for (int i = 0; i < order.Count; i++) ranks.Add((order[i].Id, i + 1));
        return ranks;
    }
}

/// <summary>
/// The tags, in memory, at one moment: which originals carry which. A tag belongs to an original (not to a
/// cover), and the original's file is never touched. It never changes; a change makes a new one.
/// Names are compared the way Windows compares file names (the records do the same).
/// </summary>
public sealed class TagTable {
    public static readonly TagTable Empty = new([], []);

    static readonly string[] None = [];
    readonly Dictionary<long, string[]> byItem = new();
    readonly Dictionary<string, HashSet<long>> byTag = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> spelling = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="names">Every tag there is, also one no original carries any more.</param>
    public TagTable(IEnumerable<string> names, IEnumerable<(long ItemId, string Tag)> pairs) {
        foreach (string name in names) { spelling.TryAdd(name, name); byTag.TryAdd(name, new HashSet<long>()); }
        var lists = new Dictionary<long, List<string>>();
        foreach (var (item, tag) in pairs) {
            spelling.TryAdd(tag, tag);
            if (!byTag.TryGetValue(tag, out var items)) byTag[tag] = items = new HashSet<long>();
            if (!items.Add(item)) continue;
            if (!lists.TryGetValue(item, out var list)) lists[item] = list = new List<string>(2);
            list.Add(spelling[tag]);
        }
        foreach (var (item, list) in lists) { list.Sort(NaturalNameComparer.Instance); byItem[item] = list.ToArray(); }
        All = byTag.Select(t => (spelling[t.Key], t.Value.Count)).OrderBy(t => t.Item1, NaturalNameComparer.Instance).ToArray();
    }

    /// <summary>Every tag with how many originals carry it, by name.</summary>
    public IReadOnlyList<(string Name, int Count)> All { get; }
    public bool IsEmpty => All.Count == 0;

    /// <summary>The tags of an original, by name; empty for none.</summary>
    public IReadOnlyList<string> Of(long itemId) => itemId != 0 && byItem.TryGetValue(itemId, out var tags) ? tags : None;

    public bool Has(string tag) => byTag.ContainsKey(tag);
    public bool Carries(long itemId, string tag) => byTag.TryGetValue(tag, out var items) && items.Contains(itemId);
    public int CountOf(string tag) => byTag.TryGetValue(tag, out var items) ? items.Count : 0;
    /// <summary>The name as it was first written ("Dog" for "dog").</summary>
    public string SpellingOf(string tag) => spelling.GetValueOrDefault(tag, tag);

    /// <summary>The originals that carry any of these tags.</summary>
    public HashSet<long> ItemsWithAny(IEnumerable<string> tags) {
        var found = new HashSet<long>();
        foreach (string tag in tags) if (byTag.TryGetValue(tag, out var items)) found.UnionWith(items);
        return found;
    }

    IEnumerable<(long, string)> Pairs() {
        foreach (var (tag, items) in byTag) foreach (long item in items) yield return (item, spelling[tag]);
    }

    public TagTable With(IEnumerable<long> itemIds, string tag) => new(spelling.Values.Append(tag), Pairs().Concat(itemIds.Select(i => (i, tag))));
    public TagTable Without(IReadOnlyCollection<long> itemIds, string tag) =>
        new(spelling.Values, Pairs().Where(p => !(itemIds.Contains(p.Item1) && string.Equals(p.Item2, tag, StringComparison.OrdinalIgnoreCase))));
    /// <summary>The table without anything about these originals (their records are gone).</summary>
    public TagTable WithoutItems(IReadOnlyCollection<long> itemIds) => new(spelling.Values, Pairs().Where(pair => !itemIds.Contains(pair.Item1)));

    public TagTable Removed(string tag) =>
        new(spelling.Values.Where(n => !string.Equals(n, tag, StringComparison.OrdinalIgnoreCase)), Pairs().Where(p => !string.Equals(p.Item2, tag, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A tag under a new name; when that name is another tag's already, the two become one.</summary>
    public TagTable Renamed(string from, string to) {
        string kept = !string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && spelling.TryGetValue(to, out string? there) ? there : to;
        return new(spelling.Values.Where(n => !string.Equals(n, from, StringComparison.OrdinalIgnoreCase)).Append(kept),
            Pairs().Select(p => string.Equals(p.Item2, from, StringComparison.OrdinalIgnoreCase) ? (p.Item1, kept) : p));
    }

    /// <summary>A tag's name as it may be kept: no line breaks or tabs, no spaces at its ends, no # in front, 60
    /// letters at most; "" when nothing is left.</summary>
    public static string Clean(string? typed) {
        string name = (typed ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim().TrimStart('#').Trim();
        return name.Length > 60 ? name[..60].TrimEnd() : name;
    }
}
