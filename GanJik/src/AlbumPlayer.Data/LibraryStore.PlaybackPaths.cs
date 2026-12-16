using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;
using System.Globalization;

namespace AlbumPlayer.Data;

public sealed partial class LibraryStore {
    // A drive letter by itself can point at a different disk after a restore. Stored local paths
    // use a volume key plus the relative path. Older records have only the letter.
    sealed class PlaybackPaths {
        readonly Dictionary<string, long> ids = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<long, string> letters = [];
        readonly IReadOnlyDictionary<long, long>? imported;
        readonly bool includeUnknown;

        public PlaybackPaths(SqliteConnection conn, VolumeTable? mounted = null, IReadOnlyDictionary<long, long>? imported = null) {
            this.imported = imported;
            includeUnknown = mounted == null;
            var known = ReadVolumes(conn);
            foreach (var group in known.Where(v => v.LastLetter.Length == 1).GroupBy(v => v.LastLetter, StringComparer.OrdinalIgnoreCase)) {
                if (group.Count() == 1) ids[group.Key] = group.First().Id;
            }
            foreach (var record in known) {
                string? letter = mounted == null ? record.LastLetter : mounted.Mounted(record.Id)?.Letter;
                if (letter is { Length: 1 } && char.IsAsciiLetter(letter[0])) letters[record.Id] = letter;
            }
        }

        public static bool Split(string path, out long id, out string relative) {
            id = 0;
            relative = "";
            int cut = path.IndexOf('|');
            if (cut < 1 || cut + 1 >= path.Length ||
                !long.TryParse(path.AsSpan(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out id)) return false;
            relative = path[(cut + 1)..];
            return id == 0 ? VolumeTable.LetterOf(relative) != null : relative[0] == '\\';
        }

        public static string Bind(string path, VolumeTable? mounted) =>
            mounted != null && mounted.TryStore(path, out var place, throughDoors: false) && !place.IsNetwork ? place.ToString() : path;

        public string Import(string path) {
            if (!Split(path, out long id, out string relative)) {
                if (VolumeTable.LetterOf(path) is not { } letter) return path;
                id = ids.GetValueOrDefault(letter);
                if (id == 0) return "0|" + path;
                relative = path[2..];
            }
            if (id == 0) return path;
            if (imported != null && !imported.TryGetValue(id, out id)) throw new InvalidDataException("Unknown playback volume.");
            // Zero is explicitly unresolved, never the disk currently using the old letter.
            return new StoredPath(id, relative).ToString();
        }

        public string? Resolve(string path) {
            if (!Split(path, out long id, out string relative)) return path;
            if (id == 0 && includeUnknown) return relative;
            return letters.TryGetValue(id, out string? letter) ? letter + ":" + relative : null;
        }

        public static string? Page(string page, Func<string, string?> map) {
            int start = page.StartsWith("folder|", StringComparison.Ordinal) ? 7 :
                page.StartsWith("scope|", StringComparison.Ordinal) ? 6 :
                page.StartsWith("together|", StringComparison.Ordinal) && page.Length >= 11 ? 11 : 0;
            if (start == 0) return page;
            var folders = page[start..].Split('\t');
            for (int i = 0; i < folders.Length; i++) {
                if (map(folders[i]) is not { } path) return null;
                folders[i] = path;
            }
            return page[..start] + string.Join('\t', folders);
        }
    }

    // Bind old absolute paths before the destination's drive letters can change their meaning.
    // This runs only on the extracted copy, never on the user's archive.
    internal static void BindRestoredPlayback(SqliteConnection conn) {
        var paths = new PlaybackPaths(conn);
        foreach (var table in new[] { "viewed", "audio_sync" }) {
            foreach (string path in conn.Rows("SELECT path FROM " + table, r => r.GetString(0))) {
                string mapped = paths.Import(path);
                if (mapped == path) continue;
                conn.Exec("UPDATE OR IGNORE " + table + " SET path=$to WHERE path=$from", ("$to", mapped), ("$from", path));
                conn.Exec("DELETE FROM " + table + " WHERE path=$from", ("$from", path));
            }
        }
        foreach (var (page, file) in conn.Rows("SELECT place,file FROM resume", r => (r.GetString(0), r.GetString(1)))) {
            string mapped = PlaybackPaths.Page(page, paths.Import)!;
            conn.Exec("UPDATE OR IGNORE resume SET place=$to,file=$file WHERE place=$from", ("$to", mapped), ("$file", paths.Import(file)), ("$from", page));
            if (mapped != page) conn.Exec("DELETE FROM resume WHERE place=$from", ("$from", page));
        }
        foreach (var list in Lists(conn))
            conn.Exec("UPDATE meta SET value=$v WHERE key=$k", ("$v", EncodeList(list with { Files = list.Files.Select(paths.Import).ToArray() })), ("$k", PlaylistPrefix + list.Name));
    }
}
