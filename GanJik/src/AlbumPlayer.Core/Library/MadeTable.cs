namespace AlbumPlayer.Core;

/// <summary>
/// What was made from which original, in memory, at one moment (the "made" rows of the records). It never changes; a
/// change makes a new one. Everything here is asked by the numbers of records, never by a path: a tie holds whatever
/// the two files are called and wherever they are.
/// </summary>
public sealed class MadeTable {
    public static readonly MadeTable Empty = new([]);

    static readonly MadeRecord[] None = [];
    readonly Dictionary<long, MadeRecord> byId = new();
    readonly Dictionary<long, MadeRecord> byItem = new();
    readonly Dictionary<long, MadeRecord[]> bySource = new();

    public MadeTable(IEnumerable<MadeRecord> rows) {
        var lists = new Dictionary<long, List<MadeRecord>>();
        foreach (var row in rows) {
            byId[row.Id] = row;
            if (row.ItemId != 0) byItem[row.ItemId] = row;
            if (row.How == MadeHow.OldApp) HasOld = true;
            if (!row.Tied) continue;
            if (!lists.TryGetValue(row.SourceItemId, out var list)) lists[row.SourceItemId] = list = new List<MadeRecord>(2);
            list.Add(row);
        }
        foreach (var (source, list) in lists) {
            list.Sort(InOrder);
            bySource[source] = list.ToArray();
        }
    }

    // By where in the original they were made (those without a scene first), then by when.
    static int InOrder(MadeRecord a, MadeRecord b) {
        int scene = (a.SceneMs ?? -1).CompareTo(b.SceneMs ?? -1);
        if (scene != 0) return scene;
        int made = a.CreatedUtc.CompareTo(b.CreatedUtc);
        return made != 0 ? made : a.Id.CompareTo(b.Id);
    }

    public int Count => byId.Count;
    public bool IsEmpty => byId.Count == 0;
    /// <summary>There are cover files of the old app (LoveMyShelf) among them.</summary>
    public bool HasOld { get; }
    public IEnumerable<MadeRecord> All => byId.Values;

    /// <summary>What was made from this original and is still tied to it, in the order of its scenes.</summary>
    public IReadOnlyList<MadeRecord> Of(long sourceItemId) => sourceItemId != 0 && bySource.TryGetValue(sourceItemId, out var rows) ? rows : None;

    /// <summary>The row of a made file by the file's own record (also one that was taken off its original), or null.</summary>
    public MadeRecord? ByItem(long itemId) => itemId != 0 ? byItem.GetValueOrDefault(itemId) : null;

    /// <summary>The original's record of a file that is tied to one; 0 otherwise.</summary>
    public long SourceOf(long itemId) => ByItem(itemId) is { Tied: true } row ? row.SourceItemId : 0;

    public MadeRecord? Find(long id) => byId.GetValueOrDefault(id);

    public MadeTable With(MadeRecord row) => new(byId.Values.Where(r => r.Id != row.Id).Append(row));
    public MadeTable With(IReadOnlyCollection<MadeRecord> rows) {
        if (rows.Count == 0) return this;
        var ids = rows.Select(r => r.Id).ToHashSet();
        return new(byId.Values.Where(r => !ids.Contains(r.Id)).Concat(rows));
    }
    public MadeTable Without(long id) => byId.ContainsKey(id) ? new(byId.Values.Where(r => r.Id != id)) : this;
    /// <summary>The table without anything about these records (they are gone): a row whose made file is gone goes, one
    /// whose original is gone is no longer tied.</summary>
    public MadeTable WithoutItems(IReadOnlyCollection<long> itemIds) => new(byId.Values.Where(r => r.ItemId == 0 || !itemIds.Contains(r.ItemId))
        .Select(r => itemIds.Contains(r.SourceItemId) ? r with { SourceItemId = 0 } : r));
}

/// <summary>Rules about made files that need no screen.</summary>
public static class MadeRules {
    /// <summary>The kind of a made file, told by its name.</summary>
    public static MadeKind KindOf(string name) {
        string ext = System.IO.Path.GetExtension(name);
        if (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)) return MadeKind.Moving;
        return FileKinds.Of(name) switch { MediaKind.Video => MadeKind.Moving, MediaKind.Animation => MadeKind.Moving, MediaKind.Photo => MadeKind.Picture, _ => MadeKind.Unknown };
    }

    /// <summary>The short word shown for a made file: JPG, GIF, WebP, MP4 (its ending, as the tiles write formats).</summary>
    public static string Mark(string name) {
        string ext = System.IO.Path.GetExtension(name).TrimStart('.');
        return ext.Equals("webp", StringComparison.OrdinalIgnoreCase) ? "WebP" : ext.Equals("jpeg", StringComparison.OrdinalIgnoreCase) ? "JPG" : ext.ToUpperInvariant();
    }

    /// <summary>
    /// Which of an original's moving pictures go with one of its thumbnails when that thumbnail's tile is dragged out:
    /// with a single thumbnail, all of them; with several, each moving picture goes with the thumbnail whose scene is
    /// nearest to where it begins (so the tiles of one original together hand out each of them once). One whose scene is
    /// not known, or thumbnails without scenes, go with every thumbnail.
    /// </summary>
    public static IReadOnlyList<MadeRecord> MovingFor(IReadOnlyList<MadeRecord> made, IReadOnlyList<CoverRecord> shownCovers, long coverId) {
        var all = ForCover(made, shownCovers, coverId);
        if (all.Count == 0) return all;
        var moving = new List<MadeRecord>(all.Count);
        foreach (var row in all) if (row.Kind == MadeKind.Moving) moving.Add(row);
        return moving;
    }

    /// <summary>The same rule for everything made from an original, pictures too: what one of its thumbnails' tiles marks
    /// as "made from this".</summary>
    public static IReadOnlyList<MadeRecord> ForCover(IReadOnlyList<MadeRecord> made, IReadOnlyList<CoverRecord> shownCovers, long coverId) {
        if (made.Count == 0) return made;
        var moving = new List<MadeRecord>();
        foreach (var row in made) {
            if (shownCovers.Count <= 1 || row.SceneMs is not { } at) { moving.Add(row); continue; }
            long nearest = 0;
            double best = double.MaxValue;
            bool allKnown = true;
            foreach (var cover in shownCovers) {
                if (cover.SceneMs is not { } scene) { allKnown = false; break; }
                // (Inside the part counts as right at it.)
                double far = row.EndMs is { } end && scene >= at && scene <= end ? 0 : Math.Min(Math.Abs(scene - at), Math.Abs(scene - (row.EndMs ?? at)));
                if (far < best) { best = far; nearest = cover.Id; }
            }
            if (!allKnown || nearest == coverId) moving.Add(row);
        }
        return moving;
    }
}

/// <summary>
/// The names GanJik gives the files it makes (<see cref="NewFiles.StemFor"/>, the scene key of the large view, the
/// shrunk copy of a moving picture), read back: a file made before the records knew of such files is tied to its
/// original by its name and its place. Only names are looked at here; no disk is asked.
/// </summary>
public static class MadeNames {
    /// <param name="Stem">The original's name without its ending.</param>
    /// <param name="SceneMs">The scene's time, when the name carries one.</param>
    /// <param name="Shrunk">The smaller copy of a moving picture: the "original" is the moving picture beside it.</param>
    public readonly record struct Parsed(string Stem, double? SceneMs, bool Shrunk) {
        /// <summary>Nothing but "_편집" or "_edited" says that it was made from another file. Other programs give such names
        /// too, so beside an original it says nothing; only inside the folder GanJik itself makes for new files does it.</summary>
        public bool OnlyEdited => SceneMs == null && !Shrunk;
    }

    static readonly string[] EditedSuffixes = ["_편집", "_edited"];
    static readonly string[] ShrunkSuffixes = [" (작게)", " (smaller)"];
    /// <summary>The names of the folder made inside an original's folder, in both languages.</summary>
    public static readonly IReadOnlyList<string> SubfolderNames = ["앨범 플레이어 편집", "Album Player edits"];

    public static bool IsSubfolder(string folderName) {
        foreach (string name in SubfolderNames) if (string.Equals(folderName, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>What a file's name says, or null when it is not a name GanJik gives.</summary>
    public static Parsed? Parse(string fileName) {
        int dot = fileName.LastIndexOf('.');
        if (dot <= 0) return null;
        var stem = fileName.AsSpan(0, dot);
        stem = WithoutNumber(stem);
        foreach (string suffix in ShrunkSuffixes)
            if (stem.Length > suffix.Length && stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return new Parsed(stem[..^suffix.Length].ToString(), null, true);
        bool edited = false;
        foreach (string suffix in EditedSuffixes)
            if (stem.Length > suffix.Length && stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { stem = stem[..^suffix.Length]; edited = true; break; }
        // "_00-12-34.567" (the hours may have more digits).
        double? scene = null;
        if (stem.Length > 13 && stem[^4] == '.' && stem[^7] == '-' && stem[^10] == '-') {
            int under = stem.LastIndexOf('_');
            if (under > 0 && stem.Length - under >= 13 && AllDigits(stem[(under + 1)..^10]) && AllDigits(stem[^9..^7]) && AllDigits(stem[^6..^4]) && AllDigits(stem[^3..])) {
                long hours = long.Parse(stem[(under + 1)..^10], System.Globalization.CultureInfo.InvariantCulture);
                int minutes = int.Parse(stem[^9..^7], System.Globalization.CultureInfo.InvariantCulture), seconds = int.Parse(stem[^6..^4], System.Globalization.CultureInfo.InvariantCulture);
                int ms = int.Parse(stem[^3..], System.Globalization.CultureInfo.InvariantCulture);
                if (minutes < 60 && seconds < 60) { scene = ((hours * 60 + minutes) * 60 + seconds) * 1000.0 + ms; stem = stem[..under]; }
            }
        }
        if (scene == null && !edited) return null;
        return stem.Length == 0 ? null : new Parsed(stem.ToString(), scene, false);
    }

    static bool AllDigits(ReadOnlySpan<char> text) {
        if (text.IsEmpty) return false;
        foreach (char c in text) if (!char.IsAsciiDigit(c)) return false;
        return true;
    }

    // "name (2)" → "name": the number a second file of the same name gets.
    static ReadOnlySpan<char> WithoutNumber(ReadOnlySpan<char> stem) {
        if (stem.Length < 5 || stem[^1] != ')') return stem;
        int open = stem.LastIndexOf(" (");
        return open > 0 && AllDigits(stem[(open + 2)..^1]) ? stem[..open] : stem;
    }

    /// <summary>
    /// The one file among these that a made file of this name was made from, or null when there is none or more than
    /// one (then nothing is tied: a tie is only made when it is certain). A scene needs something that has scenes.
    /// </summary>
    public static FileEntry? OriginalAmong(Parsed made, string madeName, IReadOnlyList<FileEntry> files, StringComparison names) {
        FileEntry? found = null;
        foreach (var file in files) {
            if (!FileKinds.IsMedia(file.Kind) || string.Equals(file.Name, madeName, names)) continue;
            int dot = file.Name.LastIndexOf('.');
            if (dot != made.Stem.Length || !file.Name.AsSpan(0, dot).Equals(made.Stem, names)) continue;
            if (made.Shrunk) { if (MadeRules.KindOf(file.Name) != MadeKind.Moving) continue; }
            else if (made.SceneMs != null && file.Kind == MediaKind.Photo && !file.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) continue;
            if (found != null) return null;
            found = file;
        }
        return found;
    }
}

/// <summary>
/// Whether the new files made from an original show as tiles of their own in the album, place by place (the settings
/// say). Only what shows: the files stay where and as they are. A made file whose original is gone (not found, or in
/// the Recycle Bin) always shows, so nothing can be lost sight of.
/// </summary>
public static class MadeShow {
    /// <summary>Added to a rule: the cover files of the old app that are tied to their original show nowhere as tiles, whatever
    /// the rest of it says (the old app did not show them either: SharedCoverFiles.IsBesideCover, and no folder of covers).</summary>
    const string NoOld = "+noOld";

    /// <summary>What the settings say for one kind of page: all, GIFs only, pictures only, or none; and whether the old app's
    /// cover files show (the setting begins with "no", and matters only for who brought something over).</summary>
    public static string RuleAt(SettingsSnapshot settings, PlaceKind place) =>
        OwnRuleAt(settings, place) + (place != PlaceKind.CoverBin && !settings.Get(AppSettings.OldCoverTiles) ? NoOld : "");

    static string OwnRuleAt(SettingsSnapshot settings, PlaceKind place) {
        ChoiceSetting? own = place switch {
            PlaceKind.Everything => AppSettings.MadeInEverything, PlaceKind.Covered => AppSettings.MadeInCovered, PlaceKind.Uncovered => AppSettings.MadeInUncovered,
            PlaceKind.Scope => AppSettings.MadeInScope, PlaceKind.Folder => AppSettings.MadeInFolder, PlaceKind.Similar => AppSettings.MadeInSimilar, _ => null,
        };
        if (own == null) return AppSettings.MadeAll;
        return settings.Get(AppSettings.MadeShown) switch {
            AppSettings.MadeShownEverywhere => AppSettings.MadeAll,
            AppSettings.MadeShownFolders => place == PlaceKind.Folder ? AppSettings.MadeAll : AppSettings.MadeNone,
            AppSettings.MadeShownCustom => settings.Get(own),
            // The first value: out of the no-thumbnail collection only (and never matched with their own original as "similar").
            _ => place is PlaceKind.Uncovered or PlaceKind.Similar ? AppSettings.MadeNone : AppSettings.MadeAll,
        };
    }

    static string Own(string rule) => rule.EndsWith(NoOld, StringComparison.Ordinal) ? rule[..^NoOld.Length] : rule;

    public static bool Hides(string rule, MadeKind kind) => Own(rule) switch {
        AppSettings.MadeNone => true, AppSettings.MadeMoving => kind != MadeKind.Moving, AppSettings.MadePictures => kind != MadeKind.Picture, _ => false,
    };

    /// <summary>Nothing is left out by this rule in this library.</summary>
    public static bool ShowsAll(string rule, LibraryModel model) =>
        model.Made.IsEmpty || Own(rule) == AppSettings.MadeAll && (!model.Made.HasOld || !rule.EndsWith(NoOld, StringComparison.Ordinal));

    /// <summary>The record is a made file this rule leaves out: tied to an original that is there.</summary>
    public static bool Hidden(LibraryModel model, long itemId, string rule) =>
        itemId != 0 && model.Made.ByItem(itemId) is { Tied: true } row && (row.How == MadeHow.OldApp && rule.EndsWith(NoOld, StringComparison.Ordinal) || Hides(rule, row.Kind))
        && model.Item(row.SourceItemId) is { RecycledUtc: 0, MissingSinceUtc: 0 };

    /// <summary>Takes the tiles of made files the rule leaves out out of a list. Returns how many files that were.</summary>
    public static int Filter(List<Tile> tiles, LibraryModel model, string rule) {
        if (tiles.Count == 0 || ShowsAll(rule, model)) return 0;
        int hidden = 0, family = int.MinValue;
        tiles.RemoveAll(tile => {
            if (!Hidden(model, tile.ItemId, rule)) return false;
            if (tile.Family != family) { family = tile.Family; hidden++; }
            return true;
        });
        return hidden;
    }

    /// <summary>The pairs (smaller record first) the similar-photo search keeps apart by this rule: an original and a file
    /// made from it are the same picture, and would be offered as "the same photo, delete one".</summary>
    public static void AddApart(HashSet<(long, long)> apart, LibraryModel model, string rule) {
        if (Own(rule) == AppSettings.MadeAll) return;
        foreach (var row in model.Made.All)
            if (row.Tied && row.ItemId != 0 && Hides(rule, row.Kind)) apart.Add(row.ItemId < row.SourceItemId ? (row.ItemId, row.SourceItemId) : (row.SourceItemId, row.ItemId));
    }
}
