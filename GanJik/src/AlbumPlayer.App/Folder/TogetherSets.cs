using System.Globalization;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>
/// The sets of chosen folders the person gave a name ("특정폴더만 모아 보기"): each shows in the folder tree under the app's
/// own places and opens those folders together. Kept with the settings, so the records of the library stay as they
/// are. A folder is kept by its drive and its path on it, so a drive that comes back under another letter still finds
/// it. Deleting a set leaves its folders and their files as they are.
/// </summary>
public static class TogetherSets {
    public sealed record Set(string Name, IReadOnlyList<StoredPath> Folders, bool Deep);

    const string Key = "togetherSets";
    /// <summary>A name is at most this long.</summary>
    public const int NameMost = 60;

    /// <summary>A set was saved, renamed or deleted (on the screen thread).</summary>
    public static event Action? Changed;

    /// <summary>Clears the cached parsed list and notifies listeners after settings are reloaded from a backup.</summary>
    public static void NotifyChanged() {
        readFrom = null;
        Changed?.Invoke();
    }

    static string? readFrom;
    static IReadOnlyList<Set> read = [];

    /// <summary>Every set, in the order they were saved.</summary>
    public static IReadOnlyList<Set> All {
        get {
            string text = AppState.Settings.Ui(Key);
            if (!string.Equals(text, readFrom, StringComparison.Ordinal)) { read = Read(text); readFrom = text; }
            return read;
        }
    }

    // One line a set: its name, 1 or 0 (with what is under the folders, or not), then its folders, a tab between each.
    static List<Set> Read(string text) {
        var sets = new List<Set>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            string[] parts = line.Split('\t');
            if (parts.Length < 3 || parts[0].Length == 0) continue;
            var folders = new List<StoredPath>();
            foreach (string part in parts.Skip(2)) {
                int cut = part.IndexOf('|');
                if (cut > 0 && long.TryParse(part[..cut], NumberStyles.Integer, CultureInfo.InvariantCulture, out long volume) && cut + 1 < part.Length)
                    folders.Add(new StoredPath(volume, part[(cut + 1)..]));
            }
            if (folders.Count > 0) sets.Add(new Set(parts[0], folders, parts[1] == "1"));
        }
        return sets;
    }

    static void Write(IEnumerable<Set> sets) {
        string text = string.Join("\n", sets.Select(s => s.Name + "\t" + (s.Deep ? "1" : "0") + "\t" + string.Join("\t", s.Folders.Select(f => f.ToString()))));
        AppState.Remember(Key, text.Length == 0 ? null : text);
        Changed?.Invoke();
    }

    /// <summary>A name as it can be kept: one line, without what would break the list, not too long.</summary>
    public static string Clean(string? typed) {
        string name = new string((typed ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return name.Length > NameMost ? name[..NameMost].TrimEnd() : name;
    }

    /// <summary>The set saved with this place's folders, if there is one.</summary>
    public static Set? Of(Place place, LibraryModel model) {
        if (place.Kind != PlaceKind.Together) return null;
        var mine = Stored(place, model);
        return mine == null ? null : All.FirstOrDefault(s => s.Deep == place.Deep && s.Folders.Count == mine.Count && s.Folders.All(mine.Contains));
    }

    static List<StoredPath>? Stored(Place place, LibraryModel model) {
        var folders = new List<StoredPath>();
        foreach (string folder in place.Members) {
            if (!model.Volumes.TryStore(folder, out var stored, throughDoors: false)) return null;
            folders.Add(stored);
        }
        return folders;
    }

    /// <summary>A name not taken yet: the one asked for, or it with a number after it.</summary>
    static string Free(string name, string? except = null) {
        bool Taken(string n) => All.Any(s => !string.Equals(s.Name, except, StringComparison.Ordinal) && string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        for (int i = 2; ; i++) {
            string next = name + " (" + i.ToString(CultureInfo.InvariantCulture) + ")";
            if (!Taken(next)) return next;
        }
    }

    /// <summary>Saves the folders of this page under a name. The name it got (a number is added to one that is taken), or null when
    /// the folders cannot be kept (one of them is on a drive the records do not know).</summary>
    public static string? Save(string name, Place place, LibraryModel model) {
        string clean = Clean(name);
        var folders = Stored(place, model);
        if (clean.Length == 0 || folders == null || folders.Count < 2) return null;
        string free = Free(clean);
        Write([.. All, new Set(free, folders, place.Deep)]);
        return free;
    }

    /// <summary>Gives a set another name; the name it got.</summary>
    public static string Rename(Set set, string name) {
        string clean = Clean(name);
        if (clean.Length == 0 || clean == set.Name) return set.Name;
        string free = Free(clean, except: set.Name);
        Write(All.Select(s => s.Name == set.Name ? s with { Name = free } : s));
        return free;
    }

    /// <summary>Takes a set out of the list (its folders and files stay as they are). Where it was, to put it back.</summary>
    public static int Delete(Set set) {
        var all = All.ToList();
        int at = all.FindIndex(s => s.Name == set.Name);
        if (at < 0) return -1;
        all.RemoveAt(at);
        Write(all);
        return at;
    }

    /// <summary>Puts a deleted set back where it was.</summary>
    public static void Restore(Set set, int at) {
        var all = All.ToList();
        if (all.Any(s => string.Equals(s.Name, set.Name, StringComparison.OrdinalIgnoreCase))) set = set with { Name = Free(set.Name) };
        all.Insert(Math.Clamp(at, 0, all.Count), set);
        Write(all);
    }

    /// <summary>The page a set opens now, from memory only: its folders whose drive is plugged in and that were not found gone. Also the
    /// names of those left out (a drive that is not plugged in, a folder that is not there any more). The page is null when none is left.</summary>
    public static (Place? Place, IReadOnlyList<string> Left) Open(Set set, Catalog catalog) {
        var model = catalog.Model;
        var here = new List<string>();
        var left = new List<string>();
        foreach (var folder in set.Folders) {
            string? path = model.Volumes.FullPath(folder);
            if (path != null && catalog.Listings.Find(path) == null && catalog.ProblemOf(path) is FolderProblem.Missing or FolderProblem.DriveGone) path = null;
            if (path != null) here.Add(path);
            else left.Add(folder.Name.Length > 0 ? folder.Name : folder.Path);
        }
        return (Place.Of(here, set.Deep), left);
    }

    /// <summary>The page a set stands for in the tree (its row is marked while that page is on screen): the folders that are here, and
    /// the others under the letter they had last.</summary>
    public static Place PlaceOf(Set set, LibraryModel model) {
        var paths = set.Folders.Select(f => model.Volumes.FullPath(f) ?? ((model.Volumes.Find(f.VolumeId)?.LastLetter is { Length: > 0 } letter ? letter : "?") + ":" + f.Path)).ToList();
        return Place.Of(paths, set.Deep) ?? Place.Everything;
    }
}
