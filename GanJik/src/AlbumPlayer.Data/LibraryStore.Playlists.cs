using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

public sealed record SavedPlaylist(string Name, decimal Seconds, string[] Files) {
    internal string? StoredValue { get; init; }
    public FileFacts[]? Originals { get; init; }
    public bool Offline => Files.Any(path => !LibraryStore.PlaylistFile(path));

    public bool Available(VolumeTable mounted) {
        if (Offline) return false;
        if (StoredValue == null) return true;
        var stored = StoredValue.Split('\n');
        for (int i = 0; i < Files.Length; i++) {
            string source = stored[i + 1];
            if (LibraryStore.PlaylistFile(source)) continue;
            if (!mounted.TryStore(Files[i], out var place, throughDoors: false) || place.ToString() != source) return false;
        }
        return true;
    }
}

public sealed partial class LibraryStore {
    const string PlaylistPrefix = "playlist/";
    // Paths are absolute local files. Reject URLs and device paths, including those supplied by a backup.
    public static bool PlaylistFile(string path) => path.Length > 3 && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && path[2] == '\\' && !path.AsSpan(2).ContainsAny(":\r\n|") && FileKinds.IsMedia(FileKinds.Of(path));

    static bool StoredFile(string path) => PlaylistFile(path) || PlaybackPaths.Split(path, out long id, out string relative) &&
        PlaylistFile(id == 0 ? relative : "C:" + relative);

    // Keep the paths separate from file identities so drive-letter changes and imports
    // can still map every row, including several occurrences of the same file.
    static string EncodeList(SavedPlaylist list) {
        var header = list.Seconds.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
        if (list.Originals != null)
            header += "\t" + string.Join('\t', list.Originals.Select(f => FormattableString.Invariant($"{f.Size},{f.ModifiedFt},{f.CreatedFt},{f.FileId}")));
        return header + "\n" + string.Join('\n', list.Files);
    }

    static FileFacts[]? DecodeFacts(string[] header, int count) {
        if (header.Length != count + 1) return null;
        var facts = new FileFacts[count];
        for (int i = 0; i < count; i++) {
            var fields = header[i + 1].Split(',');
            if (fields.Length != 4 || !long.TryParse(fields[0], out long size) || size < 0 ||
                !long.TryParse(fields[1], out long modified) || !long.TryParse(fields[2], out long created) ||
                !ulong.TryParse(fields[3], out ulong id)) return null;
            facts[i] = new(size, modified, created, id);
        }
        return facts;
    }
    static List<SavedPlaylist> Lists(SqliteConnection conn) {
        var result = new List<SavedPlaylist>();
        foreach (var (key, value) in conn.Rows("SELECT key,value FROM meta WHERE key GLOB 'playlist/*' ORDER BY key", r => (r.GetString(0), r.GetString(1)))) {
            var lines = value.Split('\n');
            var header = lines[0].Split('\t');
            if (key.Length <= PlaylistPrefix.Length || lines.Length < 2 || !decimal.TryParse(header[0], System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var seconds) || seconds is < 0.1m or > 86400 || !lines.Skip(1).All(StoredFile)) continue;
            var facts = DecodeFacts(header, lines.Length - 1);
            if (header.Length > 1 && facts == null) continue;
            result.Add(new SavedPlaylist(key[PlaylistPrefix.Length..], seconds, lines[1..]) { Originals = facts });
        }
        return result;
    }

    public Task<List<SavedPlaylist>> Playlists(VolumeTable? mounted = null) => db.Read(conn => {
        var paths = new PlaybackPaths(conn, mounted);
        return Lists(conn).Select(list => list with {
            StoredValue = EncodeList(list),
            Files = list.Files.Select(file => paths.Resolve(file) ?? "?:" + file[(file.IndexOf('\\'))..]).ToArray(),
        }).ToList();
    });
    static void MovePlaylistEntries(SqliteConnection conn, IReadOnlyList<RecordsFixed> results, VolumeTable table) {
        var moves = new Dictionary<string, (string Path, FileFacts? Facts)>(StringComparer.OrdinalIgnoreCase);
        foreach (var result in results)
            if (!result.Busy && result.Went is { } went && table.FullPath(went.From) is { } from &&
                table.FullPath(went.To) is { } to && PlaylistFile(to)) {
                moves[from] = (to, went.Facts);
                moves[went.From.ToString()] = (went.To.ToString(), went.Facts);
            }
        if (moves.Count == 0) return;
        foreach (var list in Lists(conn)) {
            bool changed = false;
            for (int i = 0; i < list.Files.Length; i++) {
                if (!moves.TryGetValue(list.Files[i], out var to)) continue;
                list.Files[i] = to.Path;
                if (list.Originals != null && to.Facts is { } facts) list.Originals[i] = facts;
                changed = true;
            }
            if (changed) conn.Exec("UPDATE meta SET value=$v WHERE key=$k", ("$v", EncodeList(list)), ("$k", PlaylistPrefix + list.Name));
        }
    }
    public Task<bool> SavePlaylist(SavedPlaylist list, SavedPlaylist? previous = null, VolumeTable? mounted = null) => db.Write(conn => {
        if (string.IsNullOrWhiteSpace(list.Name) || list.Seconds is < 0.1m or > 86400 || list.Files.Length == 0 || !list.Files.All(PlaylistFile)) return false;
        if (list.Originals != null && list.Originals.Length != list.Files.Length) return false;
        string key = PlaylistPrefix + list.Name;
        var old = conn.Text("SELECT value FROM meta WHERE key=$k", ("$k", key));
        if (old != null && (previous?.Name != list.Name || old != (previous.StoredValue ?? EncodeList(previous)))) return false;
        if (mounted != null) {
            var bound = list.Files.Select(file => PlaybackPaths.Bind(file, mounted)).ToArray();
            if (bound.Any(PlaylistFile)) return false;
            list = list with { Files = bound };
        }
        conn.Exec("INSERT OR REPLACE INTO meta(key,value) VALUES($k,$v)", ("$k", key), ("$v", EncodeList(list)));
        return true;
    });

    static void MergePlaylists(SqliteConnection conn, SqliteConnection from, PlaybackPaths paths) {
        foreach (var list in Lists(from)) {
            string key = PlaylistPrefix + list.Name, value = EncodeList(list with { Files = list.Files.Select(paths.Import).ToArray() });
            for (int i = 2; ; i++) {
                string? old = conn.Text("SELECT value FROM meta WHERE key=$k", ("$k", key));
                if (old == value) break;
                if (old == null) {
                    conn.Exec("INSERT INTO meta(key,value) VALUES($k,$v)", ("$k", key), ("$v", value));
                    break;
                }
                key = PlaylistPrefix + list.Name + " (" + i + ")";
            }
        }
    }
}
