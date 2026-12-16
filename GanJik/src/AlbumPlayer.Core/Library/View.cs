namespace AlbumPlayer.Core;

/// <summary>Which tiles of what is on screen show: all, only covers, or only originals that have no cover yet.</summary>
public enum CoverFilter { All, Covered, Uncovered }

/// <summary>Where an album window search looks when a search term is typed.</summary>
public enum SearchScope { CurrentFolder, AddedAll, WholePc }

public enum SortKind { Name, Modified, CoverOrder, Size, Type, Relevance, SubtitleOrder, RecentlyViewed }

/// <summary>Creation times of a video's subtitle files. Zero means an undated track.</summary>
public readonly record struct SubtitleDates(long First, long Last) {
    public SubtitleDates Include(long created) => created <= 0 ? this :
        new(First == 0 ? created : Math.Min(First, created), Math.Max(Last, created));
}

/// <summary>
/// How the person wants what is on screen shown: which tiles, which formats, what the name must contain, in what
/// order. The screen never asks "which kind of page is this" by its name; it asks this.
/// </summary>
public sealed record ViewQuery {
    public CoverFilter Filter { get; init; }
    public bool SubtitlesOnly { get; init; }
    public IReadOnlyDictionary<string, SubtitleDates>? Subtitles { get; init; }
    public bool NeedsSubtitles => SubtitlesOnly || (Sort == SortKind.SubtitleOrder && ShuffleSeed == null && !AsGiven);
    /// <summary>When each file was last opened in a large view (UTC ticks), by path; used by <see cref="SortKind.RecentlyViewed"/>.
    /// Taken when the page is loaded or sorted again, so viewing a file does not move the tiles on screen.</summary>
    public IReadOnlyDictionary<string, long>? Viewed { get; init; }
    /// <summary>What the file name must contain; "" for no search.</summary>
    public string Search { get; init; } = "";
    /// <summary>Where a non-empty search looks: the current place, all added folders, or the whole PC.</summary>
    public SearchScope Scope { get; init; }
    /// <summary>The formats shown ("JPG", "MP4"…); null or empty for every format.</summary>
    public IReadOnlySet<string>? Formats { get; init; }
    public SortKind Sort { get; init; }
    public bool Descending { get; init; }
    /// <summary>Shuffled with this seed instead of sorted; null for the sort order.</summary>
    public int? ShuffleSeed { get; init; }
    /// <summary>Not sorted: the originals stay in the order the page gave them (the files looked at, the newest first). A
    /// shuffle still shuffles.</summary>
    public bool AsGiven { get; init; }
    /// <summary>Among the originals without a cover, one whose covers were all made since this moment stays where it is, with
    /// them: it was on the page without one, and the person may be making its next. It leaves when the page is loaded anew (0: none stay).</summary>
    public long KeptSinceUtc { get; init; }
    /// <summary>Files that were given another name while the page was on screen, and the names they were sorted by: they stay
    /// where they are until the page is loaded anew. By their paths now; null: none.</summary>
    public IReadOnlyDictionary<string, string>? NamesBefore { get; init; }
    /// <summary>Originals (by their paths) that came after the order was shuffled: they stand behind all the others. Null: none.</summary>
    public IReadOnlySet<string>? Arrived { get; init; }
    /// <summary>Files smaller than this are left out (the "no cover yet" collection of the whole computer: icons and stickers). 0: none.</summary>
    public long LeastBytes { get; init; }
    /// <summary>A shuffled order takes the files of these folders in turns, one of each folder after another, so a big
    /// folder does not fill the page ("폴더마다 고르게"). Null: shuffled as one heap.</summary>
    public IReadOnlyList<string>? EvenGroups { get; init; }

    public bool HasFormats => Formats is { Count: > 0 };
    public static readonly ViewQuery Plain = new();

    /// <summary>A new criterion starts in its natural direction: newest first for dates, highest first for relevance, otherwise A → Z, smallest first.</summary>
    public static bool NaturalDirection(SortKind sort) => sort is SortKind.Modified or SortKind.CoverOrder or SortKind.Relevance or SortKind.SubtitleOrder or SortKind.RecentlyViewed;
}

/// <summary>What a query gave: the tiles in order, and the counts the bottom row and [Format] show.</summary>
public sealed class ViewResult {
    public static readonly ViewResult Empty = new() { Tiles = [], Formats = new Dictionary<string, int>() };

    public required IReadOnlyList<Tile> Tiles { get; init; }
    /// <summary>Originals after the cover filter and the search, before the formats were applied ("11 of 16").</summary>
    public int BeforeFormats { get; init; }
    /// <summary>Tiles in the source before anything was filtered.</summary>
    public int InSource { get; init; }
    /// <summary>How many originals each format has, after the cover filter and the search.</summary>
    public required IReadOnlyDictionary<string, int> Formats { get; init; }
    /// <summary>How many originals the tiles are of (the covers of one are side by side).</summary>
    public int Originals {
        get {
            if (originals >= 0) return originals;
            int count = 0, family = int.MinValue;
            foreach (var tile in Tiles) if (tile.Family != family) { family = tile.Family; count++; }
            return originals = count;
        }
    }
    int originals = -1;
    public ViewQuery Query { get; init; } = ViewQuery.Plain;
}

/// <summary>Makes the tiles of folders: one per cover of each original, or the original itself without a cover.</summary>
public static class TileComposer {
    public static List<Tile> Compose(IEnumerable<FolderListing> listings, LibraryModel model, CancellationToken stop = default) {
        var tiles = new List<Tile>();
        int family = 0;
        foreach (var listing in listings) {
            stop.ThrowIfCancellationRequested();
            // Without any record, or on a drive that has none, no file can have a cover: nothing is looked up.
            StoredPath place = default;
            bool known = model.ItemCount > 0 && model.Volumes.TryStore(listing.Path, out place);
            int checkedSince = 0;
            foreach (var file in listing.Files) {
                if (++checkedSince >= 4096) { checkedSince = 0; stop.ThrowIfCancellationRequested(); }
                family++;
                ItemRecord? item = known ? model.ItemAt(place.Child(file.Name), listing.CaseSensitive) : null;
                if (item != null && !OriginalRules.MayBeSame(item, file.Size, file.ModifiedFt, file.CreatedFt, file.FileId)) item = null;
                var covers = item != null ? model.ShownCoversOf(item.Id) : [];
                var tags = item != null ? model.Tags.Of(item.Id) : [];
                if (covers.Count == 0) {
                    tiles.Add(new Tile { Folder = listing.Path, File = file, ItemId = item?.Id ?? 0, Family = family, CaseExact = listing.CaseSensitive, Tags = tags });
                    continue;
                }
                for (int i = 0; i < covers.Count; i++)
                    tiles.Add(new Tile {
                        Folder = listing.Path, File = file, Cover = covers[i], CoverNumber = i + 1, CoverCount = covers.Count,
                        ItemId = item!.Id, Family = family, CaseExact = listing.CaseSensitive, Tags = tags,
                    });
            }
        }
        return tiles;
    }
}

/// <summary>
/// One source of tiles (a folder, a folder with everything under it, a collection) and the queries asked of it.
/// Sorting a hundred thousand names takes a moment, so the sorted order is kept and a new search or filter only
/// walks it: each keystroke of a search is one pass over the list. Used from one worker at a time.
/// </summary>
public sealed class ViewSession {
    readonly IReadOnlyList<Tile> source;
    Tile[]? ordered;
    ViewResult? previous;
    (SortKind Sort, bool Descending, int? Seed, long Kept, object? Names, object? Arrived, object? Even, bool AsGiven, object? Subtitles) orderedBy;

    public ViewSession(IReadOnlyList<Tile> source) { this.source = source; }

    public IReadOnlyList<Tile> Source => source;

    public ViewResult Apply(ViewQuery query, CancellationToken stop = default) {
        var order = (query.Sort, query.Descending, query.ShuffleSeed, query.Filter == CoverFilter.Uncovered ? query.KeptSinceUtc : 0, (object?)query.NamesBefore, (object?)query.Arrived,
            query.ShuffleSeed != null ? (object?)query.EvenGroups : null, query.AsGiven, query.Sort == SortKind.SubtitleOrder ? (object?)query.Subtitles : query.Sort == SortKind.RecentlyViewed ? query.Viewed : null);
        if (ordered == null || orderedBy != order) {
            ordered = Order(source, query, stop);
            orderedBy = order;
            previous = null;
        }
        // A complete, unranked result is a safe subset only when each old term
        // is still required. Composing Korean syllables can replace the last letter.
        bool eligible = !query.SubtitlesOnly && !query.HasFormats && query.Filter == CoverFilter.All && query.Sort != SortKind.Relevance &&
            query.Scope != SearchScope.WholePc && !string.IsNullOrWhiteSpace(query.Search);
        IReadOnlyList<Tile> candidates = ordered;
        if (eligible && previous is { } old && old.Query.Scope == query.Scope &&
            old.Query.LeastBytes == query.LeastBytes && query.Search.StartsWith(old.Query.Search, StringComparison.Ordinal))
            candidates = old.Tiles;
        var result = Filter(candidates, query, source.Count, stop);
        previous = null;
        if (eligible && result.Tiles.Count < source.Count) {
            bool safe = true;
            foreach (var term in FolderSearch.Parse(query.Search.TrimStart().TrimStart('#')).Terms)
                if (term.Compact.Length == 0) safe = false;
            if (safe) previous = result;
        }
        return result;
    }

    static ViewResult Filter(IReadOnlyList<Tile> ordered, ViewQuery query, int inSource, CancellationToken stop) {
        string search = query.Search.Trim();
        // The search looks in file names and in tags; "#dog" looks in tags only ("#" alone: everything that has a tag).
        // Multiple words match in any order (AND), and separators (-, _,., spaces) are ignored.
        bool tagsOnly = search.StartsWith('#');
        string word = tagsOnly ? search[1..].Trim() : search;
        var terms = search.Length > 0 ? FolderSearch.Parse(word) : default;
        var formats = new Dictionary<string, int>(StringComparer.Ordinal);
        var shown = new List<Tile>(search.Length == 0 && !query.HasFormats && query.Filter == CoverFilter.All ? ordered.Count : 256);
        int before = 0, sinceCheck = 0, at = -1, family = int.MinValue, counted = int.MinValue;
        bool stays = false;
        foreach (var tile in ordered) {
            at++;
            if (++sinceCheck >= 8192) { sinceCheck = 0; stop.ThrowIfCancellationRequested(); }
            if (query.LeastBytes > 0 && tile.File.Size < query.LeastBytes) continue;
            if (query.SubtitlesOnly && (!tile.IsVideo || query.Subtitles?.ContainsKey(tile.Path) != true)) continue;
            if (query.Filter == CoverFilter.Covered && !tile.HasCover) continue;
            if (query.Filter == CoverFilter.Uncovered && tile.HasCover) {
                if (query.KeptSinceUtc == 0) continue;
                if (tile.Family != family) {
                    family = tile.Family;
                    stays = true;
                    for (int i = at; i < ordered.Count && ordered[i].Family == family; i++) stays &= ordered[i].Cover is { } cover && cover.CreatedUtc >= query.KeptSinceUtc;
                }
                if (!stays) continue;
            }
            if (search.Length > 0 && !terms.MatchesFile(tile.Name, tile.Tags, tagsOnly)) continue;
            string format = FileKinds.FormatOf(tile.Name);
            // (Originals are counted, not their tiles: one with five covers is one.)
            if (tile.Family != counted) {
                counted = tile.Family;
                before++;
                formats[format] = formats.GetValueOrDefault(format) + 1;
            }
            if (query.HasFormats && !query.Formats!.Contains(format)) continue;
            shown.Add(tile);
        }
        // Relevance sort: score ONLY items that passed matching (never run Math.Pow on the full list), keeping families together.
        if (query.Sort == SortKind.Relevance && query.ShuffleSeed == null && !query.AsGiven && search.Length > 0 && !terms.IsEmpty && shown.Count > 1) {
            var starts = new List<int>(shown.Count);
            for (int i = 0; i < shown.Count; i++)
                if (i == 0 || shown[i].Family != shown[i - 1].Family) starts.Add(i);
            if (starts.Count > 1) {
                long nowUtcFt = DateTime.UtcNow.ToFileTimeUtc();
                int fc = starts.Count;
                var scores = new double[fc];
                var fam = new int[fc];
                for (int i = 0; i < fc; i++) {
                    fam[i] = i;
                    var first = shown[starts[i]];
                    scores[i] = FolderSearch.Score(first.Name, first.Tags, first.File.ModifiedFt, nowUtcFt, terms);
                }
                bool desc = query.Descending;
                Array.Sort(fam, (a, b) => {
                    int byScore = desc ? scores[b].CompareTo(scores[a]) : scores[a].CompareTo(scores[b]);
                    if (byScore != 0) return byScore;
                    int byName = NaturalNameComparer.Compare(shown[starts[a]].Name, shown[starts[b]].Name);
                    return byName != 0 ? byName : a.CompareTo(b);
                });
                var reordered = new List<Tile>(shown.Count);
                foreach (int f in fam) {
                    int end = f + 1 < fc ? starts[f + 1] : shown.Count;
                    for (int k = starts[f]; k < end; k++) reordered.Add(shown[k]);
                }
                shown = reordered;
            }
        }
        return new ViewResult { Tiles = shown, BeforeFormats = before, InSource = inSource, Formats = formats, Query = query };
    }

    static ulong ShuffleKey(int seed, string folder, string name) {
        ulong key = 14695981039346656037 ^ (uint)seed * 0x9E3779B97F4A7C15;
        foreach (char c in folder) key = (key ^ char.ToUpperInvariant(c)) * 1099511628211;
        key = (key ^ '\\') * 1099511628211;
        foreach (char c in name) key = (key ^ char.ToUpperInvariant(c)) * 1099511628211;
        // (Names that differ by one letter at the end must not come out beside each other.)
        key = (key ^ key >> 33) * 0xFF51AFD7ED558CCD;
        key = (key ^ key >> 33) * 0xC4CEB9FE1A85EC53;
        return key ^ key >> 33;
    }

    // The shuffled families, each folder's in the order they have, taken in turns: one of every folder, then the next of every folder,
    // the folders in another shuffled order each turn. A folder whose files have all come drops out, and the rest go on.
    static int[] InTurns(int[] shuffled, IReadOnlyList<string> groups, Func<int, string> folderOf, int seed) {
        var heaps = new List<int>[groups.Count + 1];
        for (int g = 0; g < heaps.Length; g++) heaps[g] = new List<int>();
        foreach (int family in shuffled) {
            string folder = folderOf(family);
            // (The nearest chosen folder above it: one chosen folder may be inside another.)
            int at = groups.Count, length = -1;
            for (int g = 0; g < groups.Count; g++)
                if (groups[g].Length > length && PathText.IsUnder(folder, groups[g])) { at = g; length = groups[g].Length; }
            heaps[at].Add(family);
        }
        var result = new int[shuffled.Length];
        var next = new int[heaps.Length];
        var turn = Enumerable.Range(0, heaps.Length).ToArray();
        var keys = new ulong[heaps.Length];
        int put = 0;
        for (int round = 0; put < result.Length; round++) {
            // (One folder left: the rest of it as it is.)
            if (Enumerable.Range(0, heaps.Length).Count(g => next[g] < heaps[g].Count) == 1) {
                int last = Enumerable.Range(0, heaps.Length).First(g => next[g] < heaps[g].Count);
                while (next[last] < heaps[last].Count) result[put++] = heaps[last][next[last]++];
                break;
            }
            for (int g = 0; g < heaps.Length; g++) keys[g] = ShuffleKey(seed, g < groups.Count ? groups[g] : "", round.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Array.Sort(turn, (a, b) => keys[a].CompareTo(keys[b]) is not 0 and var byKey ? byKey : a.CompareTo(b));
            foreach (int g in turn)
                if (next[g] < heaps[g].Count) result[put++] = heaps[g][next[g]++];
        }
        return result;
    }

    // Tiles of one original stay together in every order, the first cover on the left: the order is an order of
    // families, and going backwards reverses the families, not the covers inside one.
    static Tile[] Order(IReadOnlyList<Tile> source, ViewQuery query, CancellationToken stop) {
        // Families as runs of the source (the composer makes them side by side).
        var starts = new List<int>(source.Count);
        for (int i = 0; i < source.Count; i++)
            if (i == 0 || source[i].Family != source[i - 1].Family) starts.Add(i);
        int[] families = new int[starts.Count];
        for (int i = 0; i < families.Length; i++) families[i] = i;
        var before = query.NamesBefore is { Count: > 0 } names ? names : null;
        string NameOf(int family) => before != null && before.TryGetValue(source[starts[family]].Path, out string? was) ? was : source[starts[family]].Name;

        if (query.ShuffleSeed is { } seed) {
            // The place of an original comes from the seed and from where it is: one that goes away, comes or is given another name
            // moves none of the others past each other, and the same shuffle is the same order every time (the old app's shuffledOrder).
            var keys = new ulong[families.Length];
            for (int i = 0; i < keys.Length; i++) keys[i] = ShuffleKey(seed, source[starts[i]].Folder, NameOf(i));
            // What came since stands behind all of it, sorted.
            int[] late = query.Arrived is { Count: > 0 } arrived ? Array.FindAll(families, f => arrived.Contains(source[starts[f]].Path)) : [];
            if (late.Length > 0) families = Array.FindAll(families, f => !query.Arrived!.Contains(source[starts[f]].Path));
            Array.Sort(families, (a, b) => keys[a].CompareTo(keys[b]) is not 0 and var byKey ? byKey : a.CompareTo(b));
            if (query.EvenGroups is { Count: > 1 } groups) families = InTurns(families, groups, f => source[starts[f]].Folder, seed);
            if (late.Length > 0) {
                Sort(late);
                families = [.. families, .. late];
            }
        } else if (!query.AsGiven) Sort(families);

        void Sort(int[] families) {
            int calls = 0;
            // "The order thumbnails were set in": an original counts by its newest one, newest first, and by its first one, oldest
            // first (the old app's SortCoverFamilies). One without any comes after every other whichever way round; the names
            // among those go A to Z.
            long[]? made = null;
            bool newestFirst = query.Sort is SortKind.CoverOrder or SortKind.SubtitleOrder or SortKind.RecentlyViewed && query.Descending;
            // Recently viewed: the newest view of an original or its copies counts; files never viewed come after, A to Z.
            if (query.Sort == SortKind.RecentlyViewed) {
                made = new long[starts.Count];
                for (int i = 0; i < made.Length; i++) {
                    long seen = 0;
                    if (query.Viewed is { Count: > 0 } viewed)
                        for (int k = starts[i], end = i + 1 < starts.Count ? starts[i + 1] : source.Count; k < end; k++)
                            if (viewed.TryGetValue(source[k].Path, out var at) && at > seen) seen = at;
                    made[i] = seen == 0 ? long.MaxValue : newestFirst ? -seen : seen;
                }
            }
            if (query.Sort == SortKind.SubtitleOrder) {
                made = new long[starts.Count];
                for (int i = 0; i < made.Length; i++) {
                    var tile = source[starts[i]];
                    if (!tile.IsVideo || query.Subtitles?.TryGetValue(tile.Path, out var dates) != true) made[i] = long.MaxValue;
                    else if (dates.First == 0) made[i] = long.MaxValue - 1;
                    else made[i] = newestFirst ? -dates.Last : dates.First;
                }
            }
            if (query.Sort == SortKind.CoverOrder) {
                made = new long[starts.Count];
                // (What was made since the page was loaded moves nothing on it: see KeptSinceUtc.)
                long until = query is { Filter: CoverFilter.Uncovered, KeptSinceUtc: > 0 and var kept } ? kept : long.MaxValue;
                for (int i = 0; i < made.Length; i++) {
                    long counts = long.MinValue;
                    for (int k = starts[i], end = i + 1 < starts.Count ? starts[i + 1] : source.Count; k < end; k++)
                        if (source[k].Cover is { } cover && cover.CreatedUtc < until)
                            counts = counts == long.MinValue ? cover.CreatedUtc : newestFirst ? Math.Max(counts, cover.CreatedUtc) : Math.Min(counts, cover.CreatedUtc);
                    made[i] = counts == long.MinValue ? long.MaxValue : newestFirst ? -counts : counts;
                }
            }
            Comparison<int> compare = query.Sort switch {
                SortKind.Modified => (a, b) => source[starts[a]].File.ModifiedFt.CompareTo(source[starts[b]].File.ModifiedFt),
                SortKind.Size => (a, b) => source[starts[a]].File.Size.CompareTo(source[starts[b]].File.Size),
                SortKind.Type => (a, b) => {
                    int byType = string.CompareOrdinal(FileKinds.FormatOf(source[starts[a]].Name), FileKinds.FormatOf(source[starts[b]].Name));
                    return byType;
                },
                SortKind.CoverOrder or SortKind.SubtitleOrder or SortKind.RecentlyViewed => (a, b) => made![a].CompareTo(made[b]),
                _ => (a, b) => 0,
            };
            // Equal by the criterion: by name, then by where it was, so the order is the same every time.
            Comparison<int> whole = (a, b) => {
                if ((++calls & 0x3FFF) == 0) stop.ThrowIfCancellationRequested();
                int first = compare(a, b);
                if (first != 0) return first;
                int byName = NaturalNameComparer.Compare(NameOf(a), NameOf(b));
                return byName != 0 ? byName : a.CompareTo(b);
            };
            try { Array.Sort(families, whole); }
            catch (InvalidOperationException problem) when (problem.InnerException is OperationCanceledException cancelled) { throw cancelled; }
            if (query.Descending && !newestFirst) Array.Reverse(families);
        }

        var result = new Tile[source.Count];
        int at = 0;
        foreach (int family in families) {
            int end = family + 1 < starts.Count ? starts[family + 1] : source.Count;
            for (int i = starts[family]; i < end; i++) result[at++] = source[i];
        }
        return result;
    }
}
