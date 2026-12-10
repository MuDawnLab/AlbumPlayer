using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>One file (or subtitle, or subfolder) in the remembered list of a folder.</summary>
public sealed record ListingRow {
    public required string Name { get; init; }
    public long Size { get; init; }
    public long ModifiedFt { get; init; }
    public long CreatedFt { get; init; }
    public ulong FileId { get; init; }
    /// <summary>0 unknown, 1 photo, 2 video, 3 animation, 4 subtitle, 5 folder.</summary>
    public int Kind { get; init; }
    /// <summary>The picture's size; for a folder, its marks (1 hidden, 2 system, 4 link) are in Width.</summary>
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>The key of the tile picture saved for this file; null while there is none.</summary>
    public byte[]? TileKey { get; init; }
}

/// <summary>One remembered folder as it comes out of the cache.</summary>
public sealed record RememberedFolder(StoredPath Place, long ShelfFolderId, bool CaseSensitive, long ListedUtc, List<ListingRow> Rows);

/// <summary>
/// cache.sqlite: the file lists of added folders, the index of tile pictures and similar-photo fingerprints.
/// All of it can be made again, so a file that is damaged or of another format is simply thrown away and started
/// afresh. It has its own connection: writing a whole folder tree here never holds up the file-work journal in
/// library.sqlite. Nothing about a folder that was not added to GanJik is ever written here.
/// </summary>
public sealed class CacheStore {
    public const int Version = 3;

    static readonly string[] Create = [
        "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID",
        // Added folders and the folders inside them. volume_id is library.sqlite's (0: a network place, whole path).
        """
        CREATE TABLE folder(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            volume_id INTEGER NOT NULL DEFAULT 0,
            path TEXT NOT NULL COLLATE WINNAME,
            shelf_folder_id INTEGER NOT NULL,
            generation INTEGER NOT NULL DEFAULT 1,
            modified_ft INTEGER NOT NULL DEFAULT 0,
            listed_utc INTEGER NOT NULL DEFAULT 0,
            case_sensitive INTEGER NOT NULL DEFAULT 0)
        """,
        "CREATE UNIQUE INDEX folder_place ON folder(volume_id, path)",
        "CREATE INDEX folder_shelf ON folder(shelf_folder_id)",
        // File names, sizes and times (subfolders and subtitle files of the same folder too). Names are kept and
        // told apart exactly as the disk gave them: a folder Windows was told to treat as case sensitive may hold
        // both A.jpg and a.jpg, and its list must still be remembered whole.
        """
        CREATE TABLE listing(
            folder_id INTEGER NOT NULL REFERENCES folder(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            size INTEGER NOT NULL DEFAULT 0,
            modified_ft INTEGER NOT NULL DEFAULT 0,
            created_ft INTEGER NOT NULL DEFAULT 0,
            file_id INTEGER NOT NULL DEFAULT 0,
            kind INTEGER NOT NULL DEFAULT 0,
            width INTEGER NOT NULL DEFAULT 0,
            height INTEGER NOT NULL DEFAULT 0,
            tile_key BLOB,
            PRIMARY KEY(folder_id, name)) WITHOUT ROWID
        """,
        "CREATE INDEX listing_tile ON listing(tile_key) WHERE tile_key IS NOT NULL",
        // Tile pictures kept in tiles\ab\<key>.jpg, evicted by GDSF priority when the limit is reached.
        "CREATE TABLE tile(key BLOB PRIMARY KEY, bytes INTEGER NOT NULL, width INTEGER NOT NULL, height INTEGER NOT NULL, last_used_utc INTEGER NOT NULL, hits INTEGER NOT NULL DEFAULT 1, priority REAL NOT NULL DEFAULT 0.0) WITHOUT ROWID",
        "CREATE INDEX tile_lru ON tile(last_used_utc)",
        "CREATE INDEX tile_priority ON tile(priority)",
        """
        CREATE TABLE fingerprint(
            volume_id INTEGER NOT NULL DEFAULT 0,
            path TEXT NOT NULL COLLATE WINNAME,
            size INTEGER NOT NULL,
            modified_ft INTEGER NOT NULL,
            model INTEGER NOT NULL,
            hash BLOB NOT NULL,
            PRIMARY KEY(volume_id, path)) WITHOUT ROWID
        """,
    ];

    public static readonly IReadOnlyList<string> Tables = ["meta", "folder", "listing", "tile", "fingerprint"];

    readonly DbWorker db;
    double? gdsfClock;

    public CacheStore(string path) {
        // A cache file that can't be read is deleted on the worker thread and made again.
        db = new DbWorker(path, "GanJik cache", Prepare, remakeIfDamaged: true);
    }

    public Task<DbOpenState> Opened => db.Opened;
    public Task Closed => db.Closed;
    public void Close() => db.Close();
    public DbWorker Worker => db;

    /// <summary>Our mark in the file's header (SQLite's application_id, "GanC").</summary>
    public const int ApplicationId = 0x47616E43;

    static DbOpenState Prepare(SqliteConnection conn) {
        // Looked at first, changing nothing: a file with tables that does not carry our mark is someone else's
        // database under our name. It is set aside, not emptied.
        int have = (int)conn.Long("PRAGMA user_version");
        long mark = conn.Long("PRAGMA application_id");
        bool empty = conn.OwnTables() == 0;
        if (!empty && mark != ApplicationId) return DbOpenState.NotOurs;

        DbWorker.UseWal(conn);
        if (!empty && have == Version) return DbOpenState.Ready;
        if (!empty && have == 2) {
            try {
                using var mtx = conn.BeginTransaction(deferred: false);
                conn.Exec("ALTER TABLE tile ADD COLUMN hits INTEGER NOT NULL DEFAULT 1");
                conn.Exec("ALTER TABLE tile ADD COLUMN priority REAL NOT NULL DEFAULT 0.0");
                conn.Exec("CREATE INDEX IF NOT EXISTS tile_priority ON tile(priority)");
                conn.Exec("UPDATE tile SET priority = 1.0 / MAX(bytes / 1024.0, 1.0)");
                conn.Exec("INSERT OR IGNORE INTO meta(key, value) VALUES('gdsf_l', '0')");
                conn.Exec("PRAGMA user_version=" + Version);
                mtx.Commit();
                return DbOpenState.Ready;
            } catch {
                // Migration failed: wipe and recreate cache cleanly below.
            }
        }
        if (!empty) Wipe(conn);   // ours, of another format (older or newer): it is only a cache
        using var tx = conn.BeginTransaction(deferred: false);
        foreach (string sql in Create) conn.Exec(sql);
        conn.Exec("INSERT OR IGNORE INTO meta(key, value) VALUES('gdsf_l', '0')");
        conn.Exec("PRAGMA application_id=" + ApplicationId);
        conn.Exec("PRAGMA user_version=" + Version);
        tx.Commit();
        return DbOpenState.Ready;
    }

    // Our own cache of another format: everything goes.
    static void Wipe(SqliteConnection conn) {
        var names = conn.Rows("SELECT type, name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' AND type IN ('table', 'view')",
            r => (Type: r.GetString(0), Name: r.GetString(1)));
        conn.Exec("PRAGMA foreign_keys=OFF");
        foreach (var (type, name) in names) conn.Exec("DROP " + (type == "view" ? "VIEW" : "TABLE") + " IF EXISTS \"" + name.Replace("\"", "\"\"") + "\"");
        conn.Exec("PRAGMA user_version=0");
        conn.Exec("PRAGMA foreign_keys=ON");
    }

    /// <summary>Replaces the remembered list of one folder (made if it is new) and returns its id; 0 when
    /// <paramref name="stillWanted"/> says no. That is asked on this store's own thread right before writing, so a
    /// list read for a folder that was meanwhile taken out of GanJik is dropped instead of bringing it back.</summary>
    public Task<long> SaveListing(StoredPath folder, long shelfFolderId, long generation, long folderModifiedFt, IReadOnlyList<ListingRow> rows,
        bool caseSensitive = false, Func<bool>? stillWanted = null) =>
        db.Write(conn => {
            if (stillWanted != null && !stillWanted()) return 0L;
            long id = conn.Long("SELECT id FROM folder WHERE volume_id=$v AND path=$p", ("$v", folder.VolumeId), ("$p", folder.Path));
            long now = Clock.NowUtc();
            if (id == 0) {
                id = conn.Insert("INSERT INTO folder(volume_id, path, shelf_folder_id, generation, modified_ft, listed_utc, case_sensitive) VALUES($v, $p, $s, $g, $m, $t, $c)",
                    ("$v", folder.VolumeId), ("$p", folder.Path), ("$s", shelfFolderId), ("$g", generation), ("$m", folderModifiedFt), ("$t", now),
                    ("$c", caseSensitive ? 1 : 0));
            } else {
                conn.Exec("UPDATE folder SET shelf_folder_id=$s, generation=$g, modified_ft=$m, listed_utc=$t, case_sensitive=$c WHERE id=$id",
                    ("$s", shelfFolderId), ("$g", generation), ("$m", folderModifiedFt), ("$t", now), ("$c", caseSensitive ? 1 : 0), ("$id", id));
                conn.Exec("DELETE FROM listing WHERE folder_id=$id", ("$id", id));
            }
            using var insert = conn.CreateCommand();
            insert.CommandText =
                "INSERT INTO listing(folder_id, name, size, modified_ft, created_ft, file_id, kind, width, height, tile_key) VALUES($f, $n, $s, $m, $c, $i, $k, $w, $h, $t)";
            var pf = insert.Parameters.Add("$f", SqliteType.Integer);
            var pn = insert.Parameters.Add("$n", SqliteType.Text);
            var ps = insert.Parameters.Add("$s", SqliteType.Integer);
            var pm = insert.Parameters.Add("$m", SqliteType.Integer);
            var pc = insert.Parameters.Add("$c", SqliteType.Integer);
            var pi = insert.Parameters.Add("$i", SqliteType.Integer);
            var pk = insert.Parameters.Add("$k", SqliteType.Integer);
            var pw = insert.Parameters.Add("$w", SqliteType.Integer);
            var ph = insert.Parameters.Add("$h", SqliteType.Integer);
            var pt = insert.Parameters.Add("$t", SqliteType.Blob);
            pf.Value = id;
            foreach (var row in rows) {
                pn.Value = row.Name; ps.Value = row.Size; pm.Value = row.ModifiedFt; pc.Value = row.CreatedFt;
                pi.Value = unchecked((long)row.FileId); pk.Value = row.Kind; pw.Value = row.Width; ph.Value = row.Height;
                pt.Value = row.TileKey == null ? DBNull.Value : row.TileKey;
                insert.ExecuteNonQuery();
            }
            return id;
        });

    /// <summary>The remembered list of a folder, or null when it was never listed.</summary>
    public Task<List<ListingRow>?> LoadListing(StoredPath folder) => db.Read(conn => {
        long id = conn.Long("SELECT id FROM folder WHERE volume_id=$v AND path=$p", ("$v", folder.VolumeId), ("$p", folder.Path));
        if (id == 0) return null;
        return (List<ListingRow>?)ReadRows(conn, id);
    });

    static List<ListingRow> ReadRows(SqliteConnection conn, long folderId) => conn.Rows(
        "SELECT name, size, modified_ft, created_ft, file_id, kind, width, height, tile_key FROM listing WHERE folder_id=$f ORDER BY name",
        ReadRow, ("$f", folderId));

    static ListingRow ReadRow(SqliteDataReader r) => new() {
        Name = r.GetString(0), Size = r.GetInt64(1), ModifiedFt = r.GetInt64(2), CreatedFt = r.GetInt64(3),
        FileId = unchecked((ulong)r.GetInt64(4)), Kind = r.GetInt32(5), Width = r.GetInt32(6), Height = r.GetInt32(7), TileKey = r.NullBytes(8),
    };

    /// <summary>One remembered folder with its list, or null. The first thing read at start: the folder that was
    /// on screen last, so its tiles are laid out before anything else is looked at.</summary>
    public Task<RememberedFolder?> LoadFolder(StoredPath folder) => db.Read(conn => {
        var found = conn.Rows("SELECT id, shelf_folder_id, case_sensitive, listed_utc FROM folder WHERE volume_id=$v AND path=$p",
            r => (Id: r.GetInt64(0), Shelf: r.GetInt64(1), Case: r.GetInt64(2) != 0, Listed: r.GetInt64(3)), ("$v", folder.VolumeId), ("$p", folder.Path));
        if (found.Count == 0) return null;
        return (RememberedFolder?)new RememberedFolder(folder, found[0].Shelf, found[0].Case, found[0].Listed, ReadRows(conn, found[0].Id));
    });

    /// <summary>Every remembered folder with its list (of one added folder, or of all of them): read once behind,
    /// after the first screen is up, so searching and the collections never ask the disk.</summary>
    public Task<List<RememberedFolder>> LoadFolders(long? shelfFolderId = null) => db.Read(conn => {
        var folders = conn.Rows(
            "SELECT id, volume_id, path, shelf_folder_id, case_sensitive, listed_utc FROM folder" + (shelfFolderId != null ? " WHERE shelf_folder_id=$s" : "") + " ORDER BY id",
            r => (Id: r.GetInt64(0), Place: new StoredPath(r.GetInt64(1), r.GetString(2)), Shelf: r.GetInt64(3), Case: r.GetInt64(4) != 0, Listed: r.GetInt64(5)),
            shelfFolderId != null ? [("$s", shelfFolderId.Value)] : []);
        var byId = new Dictionary<long, RememberedFolder>(folders.Count);
        var result = new List<RememberedFolder>(folders.Count);
        foreach (var f in folders) {
            var one = new RememberedFolder(f.Place, f.Shelf, f.Case, f.Listed, new List<ListingRow>());
            byId[f.Id] = one;
            result.Add(one);
        }
        // One pass over the lists, in the order of the table (folder, then name).
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name, size, modified_ft, created_ft, file_id, kind, width, height, tile_key, folder_id FROM listing" +
            (shelfFolderId != null ? " WHERE folder_id IN (SELECT id FROM folder WHERE shelf_folder_id=$s)" : "") + " ORDER BY folder_id, name";
        if (shelfFolderId != null) cmd.Parameters.AddWithValue("$s", shelfFolderId.Value);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            if (byId.TryGetValue(reader.GetInt64(9), out var folder)) folder.Rows.Add(ReadRow(reader));
        return result;
    });

    /// <summary>Forgets everything remembered for a folder taken out of GanJik: its lists, and the tile pictures only
    /// its files used. Returns how many folders were forgotten and the keys of those pictures, for the caller to
    /// delete the files.</summary>
    public Task<(int Folders, List<byte[]> TileKeys)> ForgetShelfFolderWithTiles(long shelfFolderId) => db.Write(conn => {
        var keys = conn.Rows(
            "SELECT DISTINCT tile_key FROM listing WHERE tile_key IS NOT NULL AND folder_id IN (SELECT id FROM folder WHERE shelf_folder_id=$s)",
            r => (byte[])r.GetValue(0), ("$s", shelfFolderId));
        // The similar-photo fingerprints of its files go too (they carry the files' names).
        // Only files right inside those folders (a folder inside that was added on its own keeps its own), compared
        // here and not by SQLite's substr, which counts letters differently from .NET for names with emoji.
        var forgotten = conn.Rows("SELECT volume_id, path FROM folder WHERE shelf_folder_id=$s", r => (Volume: r.GetInt64(0), Path: r.GetString(1)), ("$s", shelfFolderId));
        foreach (long volume in forgotten.Select(f => f.Volume).Distinct()) {
            var inThem = forgotten.Where(f => f.Volume == volume).Select(f => PathText.TrimEnd(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string path in conn.Rows("SELECT path FROM fingerprint WHERE volume_id=$v", r => r.GetString(0), ("$v", volume))) {
                int cut = path.LastIndexOf('\\');
                string parent = cut <= 0 ? "\\" : path[..cut];
                if (inThem.Contains(parent)) conn.Exec("DELETE FROM fingerprint WHERE volume_id=$v AND path=$p", ("$v", volume), ("$p", path));
            }
        }
        int folders = conn.Exec("DELETE FROM folder WHERE shelf_folder_id=$s", ("$s", shelfFolderId));
        var gone = new List<byte[]>();
        foreach (byte[] key in keys) {
            // A picture another remembered folder still points at stays (the same file seen through a nested added folder).
            if (conn.Long("SELECT COUNT(*) FROM listing WHERE tile_key=$k", ("$k", key)) > 0) continue;
            conn.Exec("DELETE FROM tile WHERE key=$k", ("$k", key));
            gone.Add(key);
        }
        return (folders, gone);
    });

    public async Task<int> ForgetShelfFolder(long shelfFolderId) => (await ForgetShelfFolderWithTiles(shelfFolderId).ConfigureAwait(false)).Folders;

    /// <summary>Forgets one folder's list (it is gone from the disk).</summary>
    public Task<int> ForgetFolder(StoredPath folder) => db.Write(conn =>
        conn.Exec("DELETE FROM folder WHERE volume_id=$v AND path=$p", ("$v", folder.VolumeId), ("$p", folder.Path)));

    // ----- tile pictures (GDSF: H(i) = L + f_i^α / max(s_KB, 1)^β) -----

    static double GdsfPriority(double clockL, long hits, long bytes) {
        var mp = MathParams.Current;
        double f = Math.Max(1L, hits);
        double sizeKb = Math.Max(bytes / 1024.0, 1.0);
        double p = clockL + Math.Pow(f, mp.GdsfAlpha) / Math.Pow(sizeKb, mp.GdsfBeta);
        return double.IsFinite(p) ? p : clockL;
    }

    double GetGdsfClock(SqliteConnection conn) {
        if (gdsfClock is { } cached) return cached;
        var rows = conn.Rows("SELECT value FROM meta WHERE key='gdsf_l'", r => r.GetString(0));
        double v = rows.Count > 0 && double.TryParse(rows[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed) && parsed >= 0
            ? parsed : 0.0;
        gdsfClock = v;
        return v;
    }

    void SetGdsfClock(SqliteConnection conn, double value) {
        if (!double.IsFinite(value) || value < 0) value = 0;
        gdsfClock = value;
        conn.Exec("INSERT INTO meta(key, value) VALUES('gdsf_l', $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$v", value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Notes what making a tile learned about a file of a remembered folder: its picture's size and, when a tile
    /// picture was saved, that picture's key and size on disk. The file must still be the one the tile was made
    /// from (same size and changed time), or nothing is written.
    /// </summary>
    public Task<bool> NoteTile(StoredPath folder, string name, long size, long modifiedFt, int width, int height, byte[]? tileKey, long tileBytes,
        int tileWidth, int tileHeight) => db.Write(conn => {
        long now = Clock.NowUtc();
        if (tileKey != null) {
            double clockL = GetGdsfClock(conn);
            long existingHits = conn.Long("SELECT IFNULL((SELECT hits FROM tile WHERE key=$k), 0)", ("$k", tileKey));
            long hits = existingHits + 1;
            double priority = GdsfPriority(clockL, hits, tileBytes);
            conn.Exec("INSERT INTO tile(key, bytes, width, height, last_used_utc, hits, priority) VALUES($k, $b, $w, $h, $t, $hits, $p) " +
                "ON CONFLICT(key) DO UPDATE SET bytes=excluded.bytes, width=excluded.width, height=excluded.height, last_used_utc=excluded.last_used_utc, hits=excluded.hits, priority=excluded.priority",
                ("$k", tileKey), ("$b", tileBytes), ("$w", tileWidth), ("$h", tileHeight), ("$t", now), ("$hits", hits), ("$p", priority));
        }
        long id = conn.Long("SELECT id FROM folder WHERE volume_id=$v AND path=$p", ("$v", folder.VolumeId), ("$p", folder.Path));
        if (id == 0) return false;
        return conn.Exec(
            "UPDATE listing SET width=CASE WHEN $w > 0 THEN $w ELSE width END, height=CASE WHEN $h > 0 THEN $h ELSE height END, " +
            "tile_key=IFNULL($k, tile_key) WHERE folder_id=$f AND name=$n AND size=$s AND modified_ft=$m",
            ("$w", width), ("$h", height), ("$k", tileKey), ("$f", id), ("$n", name), ("$s", size), ("$m", modifiedFt)) > 0;
    });

    /// <summary>Tile pictures that were shown: increment hit count and recompute GDSF priority so frequently viewed small tiles stay longest.</summary>
    public Task TouchTiles(IReadOnlyCollection<byte[]> keys) => db.Write(conn => {
        if (keys.Count == 0) return;
        long now = Clock.NowUtc();
        double clockL = GetGdsfClock(conn);
        foreach (byte[] key in keys) {
            var rows = conn.Rows("SELECT bytes, hits FROM tile WHERE key=$k", r => (Bytes: r.GetInt64(0), Hits: r.GetInt64(1)), ("$k", key));
            if (rows.Count == 0) continue;
            long hits = rows[0].Hits + 1;
            double priority = GdsfPriority(clockL, hits, rows[0].Bytes);
            conn.Exec("UPDATE tile SET last_used_utc=$t, hits=$hits, priority=$p WHERE key=$k",
                ("$t", now), ("$hits", hits), ("$p", priority), ("$k", key));
        }
    });

    public Task<long> TileBytes() => db.Read(conn => conn.Long("SELECT IFNULL(SUM(bytes), 0) FROM tile"));

    /// <summary>
    /// When the saved tile pictures take more room than the limit, the lowest GDSF-priority ones are struck from
    /// the index (down to nine tenths of the limit), the aging clock L advances to the last evicted priority, and
    /// their keys are returned so the caller deletes those files.
    /// </summary>
    public Task<List<byte[]>> TrimTiles(long limitBytes) => db.Write(conn => {
        var gone = new List<byte[]>();
        long total = conn.Long("SELECT IFNULL(SUM(bytes), 0) FROM tile");
        if (total <= limitBytes) return gone;
        long target = limitBytes / 10 * 9;
        double lastPriority = -1;
        using (var cmd = conn.CreateCommand()) {
            cmd.CommandText = "SELECT key, bytes, priority FROM tile ORDER BY priority ASC, last_used_utc ASC";
            using var reader = cmd.ExecuteReader();
            while (total > target && reader.Read()) {
                gone.Add((byte[])reader.GetValue(0));
                total -= reader.GetInt64(1);
                lastPriority = reader.GetDouble(2);
            }
        }
        foreach (byte[] key in gone) {
            conn.Exec("DELETE FROM tile WHERE key=$k", ("$k", key));
            conn.Exec("UPDATE listing SET tile_key=NULL WHERE tile_key=$k", ("$k", key));
        }
        if (gone.Count > 0 && lastPriority >= 0 && double.IsFinite(lastPriority))
            SetGdsfClock(conn, Math.Max(GetGdsfClock(conn), lastPriority));
        return gone;
    });

    /// <summary>A tile picture whose file turned out to be missing or unreadable: struck from the index.</summary>
    public Task ForgetTile(byte[] key) => db.Write(conn => {
        conn.Exec("DELETE FROM tile WHERE key=$k", ("$k", key));
        conn.Exec("UPDATE listing SET tile_key=NULL WHERE tile_key=$k", ("$k", key));
    });

    public Task<long> FormatNumber() => db.Read(conn => conn.Long("PRAGMA user_version"));

    // ----- similar-photo fingerprints (files of added folders only) -----

    /// <summary>What was worked out about one file, as the cache keeps it.</summary>
    public sealed record FingerprintRow(long VolumeId, string Path, long Size, long ModifiedFt, byte[] Data);

    public Task<List<FingerprintRow>> LoadFingerprints(int model) => db.Read(conn => conn.Rows(
        "SELECT volume_id, path, size, modified_ft, hash FROM fingerprint WHERE model=$m",
        r => new FingerprintRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), (byte[])r.GetValue(4)), ("$m", model)));

    public Task SaveFingerprints(IReadOnlyList<FingerprintRow> rows, int model) => db.Write(conn => {
        using var insert = conn.CreateCommand();
        insert.CommandText = "INSERT OR REPLACE INTO fingerprint(volume_id, path, size, modified_ft, model, hash) VALUES($v, $p, $s, $m, $model, $h)";
        var pv = insert.Parameters.Add("$v", SqliteType.Integer);
        var pp = insert.Parameters.Add("$p", SqliteType.Text);
        var ps = insert.Parameters.Add("$s", SqliteType.Integer);
        var pm = insert.Parameters.Add("$m", SqliteType.Integer);
        insert.Parameters.AddWithValue("$model", model);
        var ph = insert.Parameters.Add("$h", SqliteType.Blob);
        foreach (var row in rows) {
            pv.Value = row.VolumeId; pp.Value = row.Path; ps.Value = row.Size; pm.Value = row.ModifiedFt; ph.Value = row.Data;
            insert.ExecuteNonQuery();
        }
    });

    // ----- between the rows and the lists the program works with -----

    const int FolderHidden = 1, FolderSystem = 2, FolderLink = 4;

    /// <summary>A folder's list as rows: its photos and videos, its subtitle files and its subfolders.</summary>
    public static List<ListingRow> RowsOf(FolderListing listing, Func<FileEntry, byte[]?> tileKeyOf) {
        var rows = new List<ListingRow>(listing.Files.Count + listing.Folders.Count + listing.Subtitles.Count);
        foreach (var file in listing.Files)
            rows.Add(new ListingRow {
                Name = file.Name, Size = file.Size, ModifiedFt = file.ModifiedFt, CreatedFt = file.CreatedFt, FileId = file.FileId,
                Kind = (int)file.Kind, Width = file.Width, Height = file.Height, TileKey = file.TileSaved ? tileKeyOf(file) : null,
            });
        foreach (string subtitle in listing.Subtitles) rows.Add(new ListingRow { Name = subtitle, Kind = (int)MediaKind.Subtitle });
        foreach (var folder in listing.Folders)
            rows.Add(new ListingRow {
                Name = folder.Name, Kind = (int)MediaKind.Folder, ModifiedFt = folder.ModifiedFt,
                Width = (folder.Hidden ? FolderHidden : 0) | (folder.System ? FolderSystem : 0) | (folder.Link ? FolderLink : 0),
            });
        return rows;
    }

    /// <summary>Rows back into a list, marked as remembered (not yet compared with the disk).</summary>
    public static FolderListing ListingOf(string fullPath, RememberedFolder remembered) {
        var files = new List<FileEntry>();
        var folders = new List<SubfolderEntry>();
        var subtitles = new List<string>();
        foreach (var row in remembered.Rows) {
            switch ((MediaKind)row.Kind) {
                case MediaKind.Folder:
                    folders.Add(new SubfolderEntry {
                        Name = row.Name, ModifiedFt = row.ModifiedFt, Hidden = (row.Width & FolderHidden) != 0,
                        System = (row.Width & FolderSystem) != 0, Link = (row.Width & FolderLink) != 0,
                    });
                    break;
                case MediaKind.Subtitle: subtitles.Add(row.Name); break;
                case MediaKind.Photo or MediaKind.Video or MediaKind.Animation:
                    files.Add(new FileEntry {
                        Name = row.Name, Size = row.Size, ModifiedFt = row.ModifiedFt, CreatedFt = row.CreatedFt, FileId = row.FileId,
                        Kind = (MediaKind)row.Kind, Width = row.Width, Height = row.Height, TileSaved = row.TileKey != null,
                    });
                    break;
            }
        }
        // The table hands names back in plain byte order; the program keeps them in File Explorer's.
        files.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        folders.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        subtitles.Sort(NaturalNameComparer.Instance);
        return new FolderListing {
            Path = PathText.TrimEnd(fullPath), Files = files, Folders = folders, Subtitles = subtitles,
            CaseSensitive = remembered.CaseSensitive, Remembered = true, ReadUtc = remembered.ListedUtc,
        };
    }
}
