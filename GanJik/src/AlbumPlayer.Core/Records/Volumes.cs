namespace AlbumPlayer.Core;

/// <summary>A drive as it is plugged in right now, read by the Windows part off the screen thread.</summary>
public sealed record MountedVolume {
    /// <summary>"E" (no colon).</summary>
    public required string Letter { get; init; }
    public required uint Serial { get; init; }
    public required long TotalBytes { get; init; }
    public required string FileSystem { get; init; }
    public string Label { get; init; } = "";
    public DriveKind Kind { get; init; }
    /// <summary>The room it had when it answered; -1 when it was not asked.</summary>
    public long FreeBytes { get; init; } = -1;

    /// <summary>File numbers (the NTFS file index) are trusted only on local NTFS drives.</summary>
    public bool FileIdsTrusted => (Kind == DriveKind.Fixed || Kind == DriveKind.Removable) &&
        string.Equals(FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Known volumes matched against the drives plugged in now. It never changes once made; when a drive comes or
/// goes a new table is made.
///
/// A volume is recognized by its serial number, size and file system together. A disk cloned whole has the same
/// three, so when two plugged-in drives fit one record, or one drive fits two records, nothing is linked
/// automatically: that volume counts as "can't tell" until only one is left.
/// </summary>
public sealed class VolumeTable {
    public static readonly VolumeTable Empty = new([], []);

    readonly Dictionary<long, VolumeRecord> byId = new();
    readonly Dictionary<long, MountedVolume> mountedById = new();
    readonly Dictionary<string, long> idByLetter = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<long> unclear = new();
    readonly List<MountedVolume> unknown = new();

    public VolumeTable(IEnumerable<VolumeRecord> known, IEnumerable<MountedVolume> mounted) {
        foreach (var volume in known) byId[volume.Id] = volume;
        var drives = mounted.ToList();
        foreach (var drive in drives) {
            var fits = byId.Values.Where(v => Same(v, drive)).ToList();
            int twins = drives.Count(d => Same(d, drive));
            if (fits.Count == 0) { if (twins == 1) unknown.Add(drive); continue; }
            if (fits.Count > 1 || twins > 1) { foreach (var fit in fits) unclear.Add(fit.Id); continue; }
            mountedById[fits[0].Id] = drive;
            idByLetter[drive.Letter] = fits[0].Id;
        }
        foreach (long id in unclear) {
            if (mountedById.Remove(id, out var drive)) idByLetter.Remove(drive.Letter);
        }
    }

    /// <summary>
    /// The table before any drive has been asked: each known volume is taken to be where it was last seen, if a
    /// drive with that letter exists right now. Asking which letters exist touches no drive; asking a drive for its
    /// serial number may have to wake it, and that waits until the first screen is up. The real answers then take
    /// this table's place.
    /// </summary>
    public static VolumeTable Provisional(IEnumerable<VolumeRecord> known, IEnumerable<string> lettersNow) {
        var letters = new HashSet<string>(lettersNow, StringComparer.OrdinalIgnoreCase);
        var records = known.ToList();
        var assumed = new List<MountedVolume>();
        // Two records that were last seen on the same letter: the one seen most recently is the likelier.
        foreach (var group in records.Where(v => v.LastLetter.Length > 0 && letters.Contains(v.LastLetter))
                     .GroupBy(v => v.LastLetter, StringComparer.OrdinalIgnoreCase)) {
            var latest = group.OrderByDescending(v => v.LastSeenUtc).First();
            assumed.Add(new MountedVolume {
                Letter = latest.LastLetter.ToUpperInvariant(), Serial = latest.Serial, TotalBytes = latest.TotalBytes,
                FileSystem = latest.FileSystem, Label = latest.Label, Kind = latest.Kind,
            });
        }
        return new VolumeTable(records, assumed);
    }

    /// <summary>The drives this table takes to be plugged in, with the record each one fits.</summary>
    public IEnumerable<(VolumeRecord Record, MountedVolume Drive)> PluggedIn =>
        mountedById.Select(pair => (byId[pair.Key], pair.Value));

    static bool Same(VolumeRecord v, MountedVolume d) =>
        v.Serial == d.Serial && v.TotalBytes == d.TotalBytes && string.Equals(v.FileSystem, d.FileSystem, StringComparison.OrdinalIgnoreCase);
    static bool Same(MountedVolume a, MountedVolume b) =>
        a.Serial == b.Serial && a.TotalBytes == b.TotalBytes && string.Equals(a.FileSystem, b.FileSystem, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyCollection<VolumeRecord> Known => byId.Values;
    /// <summary>Plugged-in drives no record fits yet (and that have no twin): they get a record when first used.</summary>
    public IReadOnlyList<MountedVolume> Unknown => unknown;

    public VolumeRecord? Find(long volumeId) => byId.GetValueOrDefault(volumeId);
    public bool IsPluggedIn(long volumeId) => mountedById.ContainsKey(volumeId);
    /// <summary>Two disks fit this record (or this disk fits two records): nothing is linked or carried on.</summary>
    public bool IsUnclear(long volumeId) => unclear.Contains(volumeId);
    public MountedVolume? Mounted(long volumeId) => mountedById.GetValueOrDefault(volumeId);

    /// <summary>The path as Windows wants it now ("E:\Photos\a.jpg"), or null while the volume is not plugged in
    /// (or can't be told apart). A network path is returned as it is.</summary>
    public string? FullPath(StoredPath place) {
        if (place.IsEmpty) return null;
        if (place.IsNetwork) return place.Path;
        return mountedById.TryGetValue(place.VolumeId, out var drive) ? drive.Letter + ":" + place.Path : null;
    }

    /// <summary>
    /// What a path really is when its drive letter only stands for a folder or a share ("Z:\a.jpg" → "\\nas\photos\a.jpg"
    /// while Z: is connected to that share; "S:\a.jpg" → "D:\Work\a.jpg" for a substituted letter). Set by the Windows part
    /// (Volumes.RealPath); by itself it gives the path as it is.
    /// </summary>
    public static Func<string, string> RealPathOf { get; set; } = path => path;

    /// <summary>The stored form of a path on a volume that has a record. False for a drive not known yet, for a
    /// relative path, and for anything that is not a drive or network path. A letter that only stands for a folder or a
    /// share is taken for what it stands for (the records of the files there are those of the files at that place), unless
    /// <paramref name="throughDoors"/> is false.</summary>
    public bool TryStore(string fullPath, out StoredPath place, bool throughDoors = true) {
        if (Store(fullPath, out place)) return true;
        if (!throughDoors || string.IsNullOrEmpty(fullPath) || LetterOf(fullPath) == null) return false;
        // (Only for a letter no drive of the records is on. That such a letter stands for nothing is remembered for a second:
        // the tiles of a drive the records have not met yet ask it one by one. That it does stand for a place is asked anew.)
        int at = char.ToUpperInvariant(fullPath[0]) - 'A';
        long now = Environment.TickCount64;
        if (Volatile.Read(ref plainUntil[at]) > now) return false;
        string real = RealPathOf(fullPath);
        if (string.Equals(real, fullPath, StringComparison.OrdinalIgnoreCase)) { Volatile.Write(ref plainUntil[at], now + 1000); return false; }
        return Store(real, out place);
    }

    static readonly long[] plainUntil = new long[26];

    bool Store(string fullPath, out StoredPath place) {
        place = default;
        if (string.IsNullOrEmpty(fullPath)) return false;
        string path = fullPath.Replace('/', '\\');
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) {
            place = new StoredPath(StoredPath.NoVolume, Trim(path));
            return path.Length > 2;
        }
        if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || !char.IsAsciiLetter(path[0])) return false;
        if (!idByLetter.TryGetValue(path[..1], out long id)) return false;
        place = new StoredPath(id, Trim(path[2..]));
        return true;
    }

    /// <summary>The drive letter of a full path ("E"), or null for a network or malformed path.</summary>
    public static string? LetterOf(string fullPath) =>
        fullPath.Length >= 3 && fullPath[1] == ':' && (fullPath[2] == '\\' || fullPath[2] == '/') && char.IsAsciiLetter(fullPath[0])
            ? fullPath[..1].ToUpperInvariant() : null;

    // "\Photos\" → "\Photos"; the root stays "\".
    static string Trim(string path) {
        if (path.Length <= 1) return path;
        string cut = path.TrimEnd('\\');
        return cut.Length > 0 ? cut : "\\";
    }
}
