namespace AlbumPlayer.Core;

/// <summary>One photo or video in a folder, as the disk listed it. Nothing here was read from inside the file
/// except <see cref="Width"/> and <see cref="Height"/>, which arrive later with its first tile picture. They may
/// be the size of that tile picture rather than of the file: what is relied on is their shape (width over
/// height), which decides how many cells the tile takes.</summary>
public sealed record FileEntry {
    public required string Name { get; init; }
    public long Size { get; init; }
    /// <summary>File times exactly as Windows gives them (FILETIME).</summary>
    public long ModifiedFt { get; init; }
    public long CreatedFt { get; init; }
    /// <summary>The NTFS file index; 0 when the drive's numbers can't be trusted.</summary>
    public ulong FileId { get; init; }
    public MediaKind Kind { get; init; }
    /// <summary>The picture's size as it is shown (upright); 0 until known.</summary>
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>A tile picture of this file is saved on C: (files of added folders only).</summary>
    public bool TileSaved { get; init; }

    public double Aspect => Width > 0 && Height > 0 ? (double)Width / Height : 0;
}

/// <summary>A subfolder entry. Only its name and metadata are stored; nested files are not counted or read.</summary>
public sealed record SubfolderEntry {
    public required string Name { get; init; }
    public long ModifiedFt { get; init; }
    public bool Hidden { get; init; }
    public bool System { get; init; }
    /// <summary>A junction or symbolic link: shown, never followed when gathering.</summary>
    public bool Link { get; init; }
}

/// <summary>
/// What is right inside one folder at one moment: its photos and videos, its subfolders and the names of its
/// subtitle files. It never changes; a new reading makes a new one. The screen lays tiles out from this, in
/// memory, and never asks the disk.
/// </summary>
public sealed class FolderListing {
    public static readonly IReadOnlyList<FileEntry> NoFiles = [];
    public static readonly IReadOnlyList<SubfolderEntry> NoFolders = [];

    /// <summary>The folder as Windows names it now ("E:\Photos", "E:\", "\\server\share\a").</summary>
    public required string Path { get; init; }
    public IReadOnlyList<FileEntry> Files { get; init; } = NoFiles;
    public IReadOnlyList<SubfolderEntry> Folders { get; init; } = NoFolders;
    /// <summary>Subtitle files of this folder, so a video's subtitle is found without asking the disk again.</summary>
    public IReadOnlyList<string> Subtitles { get; init; } = [];
    public IReadOnlyDictionary<string, long>? SubtitleCreated { get; init; }
    /// <summary>True when Windows was told to tell A.jpg and a.jpg apart in this folder.</summary>
    public bool CaseSensitive { get; init; }
    /// <summary>True while this is what was remembered and the disk has not been compared yet.</summary>
    public bool Remembered { get; init; }
    public long ReadUtc { get; init; }

    public StringComparison NameComparison => CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    static readonly string[] KoreanTags = ["ko", "kor", "kr", "korean", "한글", "한국어"];

    /// <summary>
    /// The subtitle file that goes with a video, or null. One of the video's own name first ("clip.mp4" → "clip.smi" before
    /// "clip.srt": the kinds in the order of <see cref="FileKinds.SubtitleExtensions"/>). Else one with a word between
    /// ("clip.ko.srt"): a Korean one before any other, then by kind, then by name (the old app's SubtitleFile.FindFor). Last, one the
    /// program named for its language ("clip (kor).srt").
    /// </summary>
    public string? SubtitleFor(string videoName) => PickSubtitle(videoName, MatchingSubtitles(videoName), NameComparison);

    Dictionary<string, List<string>>? byVideo;

    /// <summary>Assign a sidecar to the longest matching video stem. A.2.en.srt belongs to A.2.mp4 when A.mp4 is also present.</summary>
    public IReadOnlyList<string> MatchingSubtitles(string videoName) {
        if (Subtitles.Count == 0) return Subtitles;
        if (Files.Count == 0) return Subtitles.Where(name => PickSubtitle(videoName, [name], NameComparison) != null).ToList();
        var index = LazyInitializer.EnsureInitialized(ref byVideo, IndexSubtitles);
        return index.GetValueOrDefault(System.IO.Path.GetFileNameWithoutExtension(videoName)) ?? [];
    }

    Dictionary<string, List<string>> IndexSubtitles() {
        var comparer = CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var videos = Files.Where(f => f.Kind == MediaKind.Video).Select(f => System.IO.Path.GetFileNameWithoutExtension(f.Name)).ToHashSet(comparer);
        var index = new Dictionary<string, List<string>>(comparer);
        foreach (var subtitle in Subtitles) {
            string stem = System.IO.Path.GetFileNameWithoutExtension(subtitle);
            while (stem.Length > 0) {
                if (videos.Contains(stem)) {
                    if (!index.TryGetValue(stem, out var group)) index.Add(stem, group = []);
                    group.Add(subtitle);
                    break;
                }
                int at = stem.LastIndexOf(" (", StringComparison.Ordinal);
                if (at < 0 || MadeTag(stem.AsSpan(at)) < 0) at = stem.LastIndexOf('.');
                if (at <= 0) break;
                stem = stem[..at];
            }
        }
        return index;
    }

    /// <summary>
    /// Of these subtitle files' names in a video's folder, the one that goes with it, by the rule of <see cref="SubtitleFor"/>:
    /// the one place that rule is written, for the list in memory and for the disk (<see cref="SubtitleOnDisk"/>).
    /// </summary>
    public static string? PickSubtitle(string videoName, IEnumerable<string> subtitleNames, StringComparison comparison) {
        string stem = System.IO.Path.GetFileNameWithoutExtension(videoName);
        static int Kind(string file) {
            string extension = System.IO.Path.GetExtension(file);
            for (int i = 0; i < FileKinds.SubtitleExtensions.Count; i++) if (string.Equals(FileKinds.SubtitleExtensions[i], extension, StringComparison.OrdinalIgnoreCase)) return i;
            return FileKinds.SubtitleExtensions.Count;
        }
        string? same = null, loose = null;
        (int Priority, int Kind) looseRank = default;
        static bool IsAiTag(string tag) {
            if (tag.Equals("ai", StringComparison.OrdinalIgnoreCase)) return true;
            if (tag.Length > 2 && tag.StartsWith("ai", StringComparison.OrdinalIgnoreCase)) {
                for (int i = 2; i < tag.Length; i++) if (!char.IsAsciiDigit(tag[i])) return false;
                return true;
            }
            return false;
        }
        foreach (string subtitle in subtitleNames) {
            if (Kind(subtitle) == FileKinds.SubtitleExtensions.Count) continue;
            string name = System.IO.Path.GetFileNameWithoutExtension(subtitle);
            if (string.Equals(name, stem, comparison)) {
                if (same == null || Kind(subtitle) < Kind(same)) same = subtitle;
                continue;
            }
            if (name.Length <= stem.Length || !name.StartsWith(stem, comparison)) continue;
            // "clip (kor).srt", "clip (jap 2).srt": the names the program gives beside a file of the person's. Not "clip (2).srt", which
            // may well be another video's.
            int made = MadeTag(name.AsSpan(stem.Length));
            if (made < 0 && name[stem.Length] != '.') continue;
            string tag = System.IO.Path.GetExtension(name).TrimStart('.');
            int priority = made >= 0 ? 3 + made : Array.Exists(KoreanTags, k => string.Equals(k, tag, StringComparison.OrdinalIgnoreCase)) ? 0
                : IsAiTag(tag) ? 1 : 2;
            var rank = (priority, Kind(subtitle));
            if (loose == null || rank.CompareTo(looseRank) < 0 || rank == looseRank && string.Compare(subtitle, loose, StringComparison.OrdinalIgnoreCase) < 0) { loose = subtitle; looseRank = rank; }
        }
        return same ?? loose;
    }

    // " (kor)", " (jap 2)" → the language's place among those the program names (Korean first), -1 for anything else.
    static int MadeTag(ReadOnlySpan<char> rest) {
        if (rest.Length < 6 || !rest.StartsWith(" (") || rest[^1] != ')') return -1;
        var inside = rest[2..^1];
        int space = inside.IndexOf(' ');
        if (space >= 0) {
            foreach (char c in inside[(space + 1)..]) if (!char.IsAsciiDigit(c)) return -1;
            inside = inside[..space];
        }
        for (int i = 0; i < SpokenLanguage.Tags.Count; i++) if (inside.Equals(SpokenLanguage.Tags[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// The subtitle file that goes with this video, asked of the disk as the old app always did (its
    /// SubtitleFile.FindFor): the files of the folder whose names begin with the video's own and a dot, by <see
    /// cref="PickSubtitle"/>. For a video whose folder's list is not in memory, or has none. Reads the disk: on that
    /// drive's worker only.
    /// </summary>
    public static string? SubtitleOnDisk(string videoPath) {
        IoGuard.AssertOffUi();
        if (PathText.Parent(videoPath) is not { } folder) return null;
        string videoName = PathText.NameOf(videoPath), stem = System.IO.Path.GetFileNameWithoutExtension(videoName);
        if (stem.Length == 0) return null;
        try {
            var names = System.IO.Directory.EnumerateFiles(folder, stem + ".*").Concat(System.IO.Directory.EnumerateFiles(folder, stem + " (*).srt")).Select(System.IO.Path.GetFileName).OfType<string>().ToList();
            if (!names.Any(n => FileKinds.Of(n) == MediaKind.Subtitle)) return null;
            var listing = new FolderListing {
                Path = folder,
                Files = names.Where(FileKinds.IsVideo).Select(n => new FileEntry { Name = n, Kind = MediaKind.Video }).ToArray(),
                Subtitles = names.Where(n => FileKinds.Of(n) == MediaKind.Subtitle).ToArray(),
            };
            return listing.SubtitleFor(videoName) is { } name ? PathText.Join(folder, name) : null;
        } catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) {
            return null;
        }
    }
}

/// <summary>Paths, joined and taken apart as text only. No disk is asked.</summary>
public static class PathText {
    /// <summary>"E:\Photos" + "a.jpg" → "E:\Photos\a.jpg"; a root ("E:\") is joined without a doubled backslash.</summary>
    public static string Join(string folder, string name) =>
        folder.Length > 0 && folder[^1] == '\\' ? folder + name : folder + "\\" + name;

    /// <summary>The folder a path is in: "E:\a\b" → "E:\a", "E:\a" → "E:\", "E:\" → null, "\\s\share" → null.</summary>
    public static string? Parent(string path) {
        string trimmed = TrimEnd(path);
        if (IsRoot(trimmed)) return null;
        int cut = trimmed.LastIndexOf('\\');
        if (cut < 0) return null;
        string parent = trimmed[..cut];
        if (parent.Length == 2 && parent[1] == ':') return parent + "\\";
        return parent;
    }

    /// <summary>The last part of a path, or the drive ("E:") for a root.</summary>
    public static string NameOf(string path) {
        string trimmed = TrimEnd(path);
        if (trimmed.Length == 3 && trimmed[1] == ':') return trimmed[..2];
        int cut = trimmed.LastIndexOf('\\');
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }

    /// <summary>Without a backslash at the end, except a drive root, which keeps its one.</summary>
    public static string TrimEnd(string path) {
        if (path.Length == 3 && path[1] == ':' && path[2] == '\\') return path;
        string trimmed = path.TrimEnd('\\');
        if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed + "\\";
        return trimmed.Length == 0 ? path : trimmed;
    }

    /// <summary>A drive root ("E:\") or a network share ("\\server\share").</summary>
    public static bool IsRoot(string path) {
        string p = TrimEnd(path);
        if (p.Length == 3 && p[1] == ':' && p[2] == '\\') return true;
        if (!p.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        int server = p.IndexOf('\\', 2);
        return server < 0 || p.IndexOf('\\', server + 1) < 0;
    }

    public static bool Same(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(TrimEnd(a), TrimEnd(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the path is the folder itself or something inside it.</summary>
    public static bool IsUnder(string path, string folder) {
        string root = TrimEnd(folder);
        if (root.Length == 0) return false;
        if (root[^1] == '\\') return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        return path.Length == root.Length ? string.Equals(path, root, StringComparison.OrdinalIgnoreCase)
            : path.Length > root.Length && path[root.Length] == '\\' && path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Does this look like a path a person could type or paste: a drive path or a network path.</summary>
    public static bool LooksLikePath(string text) =>
        (text.Length >= 3 && text[1] == ':' && (text[2] == '\\' || text[2] == '/') && char.IsAsciiLetter(text[0])) ||
        (text.Length == 2 && text[1] == ':' && char.IsAsciiLetter(text[0])) || text.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>What was typed, made into a path: quotes and spaces around it gone, / turned into \, "E:" into "E:\".</summary>
    public static string Clean(string typed) {
        string text = typed.Trim().Trim('"').Trim().Replace('/', '\\');
        if (text.Length == 2 && text[1] == ':') text += "\\";
        return text.Length > 3 ? TrimEnd(text) : text;
    }
}

/// <summary>
/// One tile of the grid: a cover of an original, or the original itself while it has no cover. An original with
/// several covers gives several tiles, kept side by side in every order (one "family").
/// </summary>
public sealed class Tile {
    string? path;

    /// <summary>The folder the original is in, as Windows names it now.</summary>
    public required string Folder { get; init; }
    public required FileEntry File { get; init; }
    /// <summary>The cover this tile shows; null for an original without a cover.</summary>
    public CoverRecord? Cover { get; init; }
    /// <summary>"2 of 5" among its original's covers; both 0 without a cover.</summary>
    public int CoverNumber { get; init; }
    public int CoverCount { get; init; }
    /// <summary>The original's record; 0 while it has none (no cover, tag or judgement yet).</summary>
    public long ItemId { get; init; }
    /// <summary>The same number for every tile of one original.</summary>
    public int Family { get; set; }
    /// <summary>The file is in a folder where Windows tells names apart by case.</summary>
    public bool CaseExact { get; init; }
    /// <summary>For whoever shows the tile, to hang what it worked out on it (the keys of its picture).</summary>
    public object? Tag { get; set; }
    /// <summary>The tags its original carries (the search looks in them too); empty for none.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>In the similar-photo collection: the group the file is in and what the tile tells about it; null elsewhere.</summary>
    public SimilarMark? Similar { get; init; }

    public string Name => File.Name;
    public string Path => path ??= PathText.Join(Folder, File.Name);
    public bool HasCover => Cover != null;
    /// <summary>Width over height of what the tile shows; 0 while not known yet.</summary>
    public double Aspect => Cover != null ? Cover.Aspect : File.Aspect;
    public bool IsVideo => File.Kind == MediaKind.Video;

    /// <summary>The same original and the same cover: what a place in the grid is remembered by across a new
    /// listing (the objects are new each time, the files are not).</summary>
    public bool SameAs(Tile? other) =>
        other != null && (Cover?.Id ?? 0) == (other.Cover?.Id ?? 0) && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
}
