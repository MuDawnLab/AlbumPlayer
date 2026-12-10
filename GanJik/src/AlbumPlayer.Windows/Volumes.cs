using AlbumPlayer.Core;
using static AlbumPlayer.Windows.Native;

namespace AlbumPlayer.Windows;

/// <summary>
/// Reads the drives that are plugged in. Each drive is asked on its own task: a sleeping external drive takes
/// seconds to answer, and it must not hold up the answers of the others.
/// </summary>
public static class Volumes {
    const uint DRIVE_REMOVABLE = 2, DRIVE_FIXED = 3;

    /// <summary>The letters Windows has now ("C", "E"…), without asking any drive anything.</summary>
    public static IReadOnlyList<string> Letters() {
        uint mask = GetLogicalDrives();
        var letters = new List<string>();
        for (int i = 0; i < 26; i++) if ((mask & (1u << i)) != 0) letters.Add(((char)('A' + i)).ToString());
        return letters;
    }

    /// <summary>
    /// The letters Windows has now, each with the name Windows itself knows the volume on it by ("E=\\?\Volume{…}\").
    /// Another disk plugged into the same letter is another volume name, so a swapped drive shows as a change even
    /// though the letters are the same. The names come from Windows' own table of mounted volumes: no drive is
    /// asked anything, and a sleeping one stays asleep. A letter without such a name (a network drive) is listed bare.
    /// </summary>
    public static unsafe string Signature() {
        var text = new System.Text.StringBuilder();
        char* name = stackalloc char[64];
        foreach (string letter in Letters()) {
            text.Append(letter);
            if (GetVolumeNameForVolumeMountPoint(letter + @":\", name, 64)) text.Append('=').Append(new string(name));
            text.Append(';');
        }
        return text.ToString();
    }

    /// <summary>
    /// One drive: its serial number, size, file system and name. Null for a drive that is not a local disk (network,
    /// CD, RAM) or did not answer (an empty card reader). May take seconds on a sleeping drive: never on the screen thread.
    /// </summary>
    public static unsafe MountedVolume? Read(string letter) {
        IoGuard.AssertOffUi();
        string root = letter + @":\";
        uint type = GetDriveType(root);
        if (type != DRIVE_FIXED && type != DRIVE_REMOVABLE) return null;
        // A letter that only stands for a folder of another drive (subst) is no drive of its own: counted as one,
        // it would look like a second disk with the first one's serial number, and neither could be told apart.
        if (StandsFor(letter) != null) return null;
        char* name = stackalloc char[261];
        char* fileSystem = stackalloc char[261];
        if (!GetVolumeInformation(root, name, 261, out uint serial, out _, out _, fileSystem, 261)) return null;
        // The size is "the bytes on the disk available to this user": the whole volume, unless Windows disk quotas
        // are set for the user, in which case it is the quota. A drive whose quota is changed would then look like
        // another drive until its record is matched again. Known and left as it is: quotas are not something media
        // drives have, and this is the call every kind of mounted drive answers (virtual vault drives included).
        if (!GetDiskFreeSpaceEx(root, out ulong free, out ulong total, out _)) return null;
        return new MountedVolume {
            Letter = letter.ToUpperInvariant(), Serial = serial, TotalBytes = (long)total, FileSystem = new string(fileSystem),
            Label = new string(name), Kind = type == DRIVE_FIXED ? DriveKind.Fixed : DriveKind.Removable,
            FreeBytes = (long)Math.Min(free, total),
        };
    }

    /// <summary>The room on a drive: what is left for this user, and the whole. Null when it can't be asked.</summary>
    public static (long Free, long Total)? Space(string letter) {
        IoGuard.AssertOffUi();
        return GetDiskFreeSpaceEx(letter + @":\", out ulong free, out ulong total, out _) ? ((long)Math.Min(free, total), (long)total) : null;
    }

    public enum LetterKind { Other, Fixed, Removable, Network }

    /// <summary>What kind of drive a letter is. Asks Windows, not the drive.</summary>
    public static LetterKind KindOf(string letter) => GetDriveType(letter + @":\") switch {
        DRIVE_FIXED => LetterKind.Fixed, DRIVE_REMOVABLE => LetterKind.Removable, 4 => LetterKind.Network, _ => LetterKind.Other,
    };

    /// <summary>Asks every drive at once and calls back as each one answers (on a worker thread, in any order).</summary>
    public static Task ReadAll(Action<MountedVolume> answered) {
        var tasks = new List<Task>();
        foreach (string letter in Letters()) {
            tasks.Add(Task.Run(() => {
                try {
                    var volume = Read(letter);
                    if (volume != null) answered(volume);
                } catch (Exception problem) { ErrorLog.Quiet(problem); }
            }));
        }
        return Task.WhenAll(tasks);
    }

    // ----- letters that are another door to a place -----

    static readonly Dictionary<string, (long Tick, string? Target)> doors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a drive letter stands for when it is not a disk of its own: the folder a substituted letter leads to
    /// ("C:\Work"), or the share a network letter is connected to ("\\server\photos"). Null for an ordinary drive.
    /// Asks Windows' own tables, not the drive; remembered for two seconds.
    /// </summary>
    public static unsafe string? StandsFor(string letter) {
        if (letter.Length == 0) return null;
        string key = letter[..1].ToUpperInvariant();
        try {
            // A substituted letter: asked of Windows' own table every time (it costs nothing, and a letter that was
            // just pointed at another folder must never be taken for the old one).
            char* text = stackalloc char[1024];
            uint length = QueryDosDevice(key + ":", text, 1024);
            string device = length > 0 ? new string(text) : "";
            if (device.StartsWith(@"\??\", StringComparison.Ordinal) && device.Length > 6 && device[5] == ':') return device[4..];
            if (GetDriveType(key + @":\") != 4) return null;
            // A network letter: which share it is connected to is remembered for two seconds.
            long now = Environment.TickCount64;
            lock (doors) if (doors.TryGetValue(key, out var memo) && now - memo.Tick < 2000) return memo.Target;
            string? target = null;
            uint size = 1024;
            if (WNetGetConnection(key + ":", text, ref size) == 0) {
                string share = new string(text);
                if (share.StartsWith(@"\\", StringComparison.Ordinal)) target = share;
            }
            lock (doors) doors[key] = (now, target);
            return target;
        } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
    }

    /// <summary>
    /// The path a path really is: one under a substituted letter becomes the path on the drive behind it, one under
    /// a network letter the path of the share. Any other path comes back as it is. Two paths that lead to the same
    /// file through two letters become the same text this way.
    /// </summary>
    public static string RealPath(string path) {
        for (int hop = 0; hop < 4; hop++) {
            if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0])) return path;
            string? target = StandsFor(path[..1]);
            if (target == null) return path;
            string rest = path.Length > 2 ? path[2..].TrimStart('\\') : "";
            path = rest.Length == 0 ? (target.Length == 2 ? target + @"\" : target) : target.TrimEnd('\\') + @"\" + rest;
        }
        return path;
    }

    /// <summary>
    /// The other paths that lead to the same place: through each drive letter that stands for a folder or a share it is
    /// in ("\\nas\photos\Dogs" is also "Z:\Dogs" while Z: is connected to \\nas\photos), and the real path itself when the
    /// path asked about goes through such a letter. Empty for a path no such letter leads to. Asks Windows' own tables,
    /// not a drive. (The file work and the records use the real path; a window may show a folder by the letter.)
    /// </summary>
    public static List<string> OtherDoors(string path) {
        var found = new List<string>();
        if (path.Length < 2) return found;
        string real = RealPath(path);
        if (!PathText.Same(real, path)) found.Add(real);
        foreach (var (letter, root) in DoorRoots()) {
            if (!PathText.IsUnder(real, root)) continue;
            string rest = real.Length > root.Length ? real[root.Length..].TrimStart('\\') : "";
            string through = rest.Length == 0 ? letter + @":\" : letter + @":\" + rest;
            if (!PathText.Same(through, path) && !found.Any(f => PathText.Same(f, through))) found.Add(through);
        }
        return found;
    }

    static (long Tick, List<(string Letter, string Root)> Roots) doorRoots = (long.MinValue, []);

    // The letters that stand for a folder or a share, with the real place each leads to. Remembered for a second: the file work
    // asks for every file it sends, and a letter pointed elsewhere a moment ago only means a list is read again a second late.
    static List<(string Letter, string Root)> DoorRoots() {
        long now = Environment.TickCount64;
        var memo = doorRoots;
        if (now - memo.Tick < 1000) return memo.Roots;
        var roots = new List<(string, string)>();
        foreach (string letter in Letters())
            if (StandsFor(letter) != null) roots.Add((letter, PathText.TrimEnd(RealPath(letter + @":\"))));
        doorRoots = (now, roots);
        return roots;
    }
}
