using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>A file that is at another place now, and what it looks like there (null: as it did).</summary>
public sealed record FileWent(StoredPath From, StoredPath To, FileFacts? Facts);

/// <summary>
/// faces.sqlite: what was found about faces, on this computer only and in a file of its own, so that [delete all face
/// information] takes all of it away with that one file. Nothing of it is in library.sqlite (there are only the tags the
/// person gave), and nothing that is backed up or sent holds any of it. It is made the first time the person looks for
/// faces; who never does has no such file.
/// </summary>
public sealed class FaceStore {
    public const int Version = 1;
    /// <summary>Our mark in the file's header (SQLite's application_id, "GanF").</summary>
    public const int ApplicationId = 0x47616E46;

    static readonly string[] Create = [
        "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID",
        // A picture that was looked at: a thumbnail's (kind 1: cover_id and revision say which) or the one in the tile of a file
        // without one (kind 2: where the file is and how big and how old it was; tile_key: the picture on C: that was looked at).
        // item_id: the file's record in library.sqlite, once it has one.
        """
        CREATE TABLE picture(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            kind INTEGER NOT NULL,
            cover_id INTEGER NOT NULL DEFAULT 0,
            revision INTEGER NOT NULL DEFAULT 0,
            volume_id INTEGER NOT NULL DEFAULT 0,
            path TEXT NOT NULL DEFAULT '' COLLATE WINNAME,
            case_exact INTEGER NOT NULL DEFAULT 0,
            size INTEGER NOT NULL DEFAULT 0,
            modified_ft INTEGER NOT NULL DEFAULT 0,
            tile_key BLOB,
            item_id INTEGER NOT NULL DEFAULT 0,
            found_utc INTEGER NOT NULL)
        """,
        "CREATE INDEX picture_cover ON picture(cover_id) WHERE kind=1",
        "CREATE INDEX picture_place ON picture(volume_id, path) WHERE kind=2",
        // One face: its box (parts of the picture), the 128 numbers, who the person said it is (the name of the tag), who it is
        // not (tabs between; "*": it is kept on its own), and whether that went on to the same face in a thumbnail made later.
        """
        CREATE TABLE face(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            picture_id INTEGER NOT NULL REFERENCES picture(id) ON DELETE CASCADE,
            x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
            score REAL NOT NULL,
            numbers BLOB NOT NULL,
            name TEXT NOT NULL DEFAULT '' COLLATE WINNAME,
            nots TEXT NOT NULL DEFAULT '',
            handed INTEGER NOT NULL DEFAULT 0)
        """,
        "CREATE INDEX face_picture ON face(picture_id)",
    ];

    readonly DbWorker db;

    /// <param name="library">What tells this library from another (the moment it was made): pictures are known by its numbers,
    /// so what was found beside another library is not this one's, and is thrown away.</param>
    public FaceStore(string path, string library) {
        db = new DbWorker(path, "GanJik faces", conn => Prepare(conn, library));
    }

    public Task<DbOpenState> Opened => db.Opened;
    public Task Closed => db.Closed;
    public void Close() => db.Close();

    static DbOpenState Prepare(SqliteConnection conn, string library) {
        int have = (int)conn.Long("PRAGMA user_version");
        bool empty = conn.OwnTables() == 0;
        if (!empty && conn.Long("PRAGMA application_id") != ApplicationId) return DbOpenState.NotOurs;
        if (!empty && have > Version) return DbOpenState.ReadOnlyNewer;
        DbWorker.UseWal(conn);
        // (What is taken away is written over, not only left out.)
        conn.Exec("PRAGMA secure_delete=ON");
        if (empty) {
            using var tx = conn.BeginTransaction(deferred: false);
            foreach (string sql in Create) conn.Exec(sql);
            conn.Exec("INSERT INTO meta(key, value) VALUES('library', $l)", ("$l", library));
            conn.Exec("PRAGMA application_id=" + ApplicationId);
            conn.Exec("PRAGMA user_version=" + Version);
            tx.Commit();
        } else if (conn.Text("SELECT value FROM meta WHERE key='library'") != library) {
            using var tx = conn.BeginTransaction(deferred: false);
            conn.Exec("DELETE FROM face");
            conn.Exec("DELETE FROM picture");
            conn.Exec("UPDATE meta SET value=$l WHERE key='library'", ("$l", library));
            tx.Commit();
        }
        return DbOpenState.Ready;
    }

    /// <summary>Everything that was found, in the order of the pictures' numbers. The numbers of the faces go into one piece of memory.</summary>
    public Task<(List<FacePicture> Pictures, FaceNumbers Numbers)> Load() => db.Read(conn => {
        var pictures = new List<FacePicture>();
        var byId = new Dictionary<long, FacePicture>();
        foreach (var picture in conn.Rows("SELECT id, kind, cover_id, revision, volume_id, path, case_exact, size, modified_ft, tile_key, item_id FROM picture ORDER BY id", r => new FacePicture {
            Id = r.GetInt64(0), Kind = (FacePictureKind)r.GetInt32(1), CoverId = r.GetInt64(2), Revision = r.GetInt32(3), Place = new StoredPath(r.GetInt64(4), r.GetString(5)),
            CaseExact = r.GetInt64(6) != 0, Size = r.GetInt64(7), ModifiedFt = r.GetInt64(8), TileKey = r.NullBytes(9), ItemId = r.GetInt64(10),
        })) {
            pictures.Add(picture);
            byId[picture.Id] = picture;
        }
        var numbers = new FaceNumbers();
        var row = new float[FaceNumbers.PerFace];
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, picture_id, x, y, w, h, score, numbers, name, nots, handed FROM face ORDER BY picture_id, id";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) {
            if (!byId.TryGetValue(reader.GetInt64(1), out var picture)) continue;
            var bytes = MemoryMarshal.AsBytes(row.AsSpan());
            using (var blob = reader.GetStream(7)) {
                if (blob.Length != bytes.Length) continue;
                blob.ReadExactly(bytes);
            }
            string name = reader.GetString(8), nots = reader.GetString(9);
            picture.Faces.Add(new FaceInfo {
                Id = reader.GetInt64(0), Picture = picture, X = reader.GetFloat(2), Y = reader.GetFloat(3), W = reader.GetFloat(4), H = reader.GetFloat(5),
                Score = reader.GetFloat(6), Row = numbers.Add(row), Name = name.Length == 0 ? "" : name, Not = FaceText.Split(nots), Handed = reader.GetInt64(10) != 0,
            });
        }
        return (pictures, numbers);
    });

    /// <summary>Each name the person gave to faces, with the average of those faces' numbers made length 1 again: the people
    /// an automatic thumbnail looks for first. Only the named faces are read.</summary>
    public Task<List<(string Name, float[] Numbers)>> NamedPeople() => db.Read(conn => {
        var sums = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
        var row = new float[FaceNumbers.PerFace];
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name, numbers FROM face WHERE name <> ''";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) {
            var bytes = MemoryMarshal.AsBytes(row.AsSpan());
            using (var blob = reader.GetStream(1)) {
                if (blob.Length != bytes.Length) continue;
                blob.ReadExactly(bytes);
            }
            string name = reader.GetString(0);
            if (!sums.TryGetValue(name, out var sum)) sums[name] = sum = new double[FaceNumbers.PerFace];
            for (int i = 0; i < row.Length; i++) sum[i] += row[i];
        }
        var people = new List<(string Name, float[] Numbers)>(sums.Count);
        foreach (var (name, sum) in sums) {
            double length = 0;
            foreach (double v in sum) length += v * v;
            length = Math.Sqrt(length);
            if (!(length > 0) || double.IsInfinity(length)) continue;
            var mean = new float[FaceNumbers.PerFace];
            for (int i = 0; i < mean.Length; i++) mean[i] = (float)(sum[i] / length);
            people.Add((name, mean));
        }
        return people;
    });

    /// <summary>
    /// Writes down pictures that were looked at, with their faces; they and their faces get their numbers. In one go with it,
    /// the pictures these take the place of go away.
    /// </summary>
    public Task Add(IReadOnlyList<FacePicture> pictures, FaceNumbers numbers, IReadOnlyCollection<long> gone) => db.Write(conn => {
        long now = Clock.NowUtc();
        foreach (long id in gone) conn.Exec("DELETE FROM picture WHERE id=$i", ("$i", id));
        foreach (var p in pictures) {
            p.Id = conn.Insert("INSERT INTO picture(kind, cover_id, revision, volume_id, path, case_exact, size, modified_ft, tile_key, item_id, found_utc) VALUES($k, $c, $r, $v, $p, $e, $s, $m, $t, $i, $u)",
                ("$k", (int)p.Kind), ("$c", p.CoverId), ("$r", p.Revision), ("$v", p.Place.VolumeId), ("$p", p.Place.Path ?? ""), ("$e", p.CaseExact ? 1 : 0), ("$s", p.Size), ("$m", p.ModifiedFt),
                ("$t", p.TileKey), ("$i", p.ItemId), ("$u", now));
            foreach (var f in p.Faces)
                f.Id = conn.Insert("INSERT INTO face(picture_id, x, y, w, h, score, numbers, name, nots, handed) VALUES($p, $x, $y, $w, $h, $s, $n, $name, $nots, $hd)",
                    ("$p", p.Id), ("$x", f.X), ("$y", f.Y), ("$w", f.W), ("$h", f.H), ("$s", f.Score), ("$n", MemoryMarshal.AsBytes(numbers.At(f.Row)).ToArray()), ("$name", f.Name),
                    ("$nots", FaceText.Join(f.Not)), ("$hd", f.Handed ? 1 : 0));
        }
    });

    /// <summary>What the person said of these faces. (Flushed to the disk before it returns: it can't be found again.)</summary>
    public Task SaveJudged(IReadOnlyList<(long Face, string Name, string Nots, bool Handed)> faces) => db.Write(conn => {
        foreach (var (id, name, nots, handed) in faces)
            conn.Exec("UPDATE face SET name=$n, nots=$t, handed=$h WHERE id=$i", ("$n", name), ("$t", nots), ("$h", handed ? 1 : 0), ("$i", id));
    }, durable: true);

    /// <summary>Pictures that are gone for good go, with their faces.</summary>
    public Task Delete(IReadOnlyCollection<long> pictures) => db.Write(conn => {
        foreach (long id in pictures) conn.Exec("DELETE FROM picture WHERE id=$i", ("$i", id));
    });

    /// <summary>Where files are by now, what their records are and what their tile pictures are called.</summary>
    public Task SavePlaces(IReadOnlyList<FacePicture> pictures) => db.Write(conn => {
        foreach (var p in pictures)
            conn.Exec("UPDATE picture SET volume_id=$v, path=$p, case_exact=$e, size=$s, modified_ft=$m, tile_key=$t, item_id=$i WHERE id=$id AND kind=2",
                ("$v", p.Place.VolumeId), ("$p", p.Place.Path ?? ""), ("$e", p.CaseExact ? 1 : 0), ("$s", p.Size), ("$m", p.ModifiedFt), ("$t", p.TileKey), ("$i", p.ItemId), ("$id", p.Id));
    });

    /// <summary>The tag has another name (null: it is gone): so has the person.</summary>
    public Task Rename(string name, string? newName) => db.Write(conn => {
        conn.Exec("UPDATE face SET name=$to WHERE name=$from", ("$to", newName ?? ""), ("$from", name));
        foreach (var (id, nots) in conn.Rows("SELECT id, nots FROM face WHERE nots<>''", r => (r.GetInt64(0), r.GetString(1)))) {
            string now = FaceText.Join(FaceText.Renamed(FaceText.Split(nots), name, newName));
            if (now != nots) conn.Exec("UPDATE face SET nots=$n WHERE id=$i", ("$n", now), ("$i", id));
        }
    }, durable: true);

    /// <summary>
    /// Files the program moved or renamed: what was found about them goes along. What was known of another file that had the
    /// new place (it was replaced) is not this file's, and goes.
    /// </summary>
    public Task FilesWent(IReadOnlyList<FileWent> files) => db.Write(conn => {
        foreach (var (from, to, facts) in files) {
            var moved = conn.Rows("SELECT id FROM picture WHERE kind=2 AND volume_id=$v AND path=$p", r => r.GetInt64(0), ("$v", from.VolumeId), ("$p", from.Path));
            if (!from.Equals(to)) conn.Exec("DELETE FROM picture WHERE kind=2 AND volume_id=$v AND path=$p", ("$v", to.VolumeId), ("$p", to.Path));
            foreach (long id in moved) {
                if (facts is { } f) conn.Exec("UPDATE picture SET volume_id=$v, path=$p, size=$s, modified_ft=$m WHERE id=$i", ("$v", to.VolumeId), ("$p", to.Path), ("$s", f.Size), ("$m", f.ModifiedFt), ("$i", id));
                else conn.Exec("UPDATE picture SET volume_id=$v, path=$p WHERE id=$i", ("$v", to.VolumeId), ("$p", to.Path), ("$i", id));
            }
        }
    });

    /// <summary>A folder was taken out of the program: what was found in the tiles of its files goes, except of pictures where
    /// the person said something of a face, and of files in another folder that is still in.</summary>
    public Task DeleteUnjudgedUnder(StoredPath folder, IReadOnlyList<StoredPath> still) => db.Write(conn => {
        foreach (var (id, path) in conn.Rows("SELECT id, path FROM picture WHERE kind=2 AND volume_id=$v AND NOT EXISTS(SELECT 1 FROM face WHERE face.picture_id=picture.id AND (name<>'' OR nots<>''))",
                r => (r.GetInt64(0), r.GetString(1)), ("$v", folder.VolumeId))) {
            var place = new StoredPath(folder.VolumeId, path);
            if (place.IsUnder(folder) && !still.Any(place.IsUnder)) conn.Exec("DELETE FROM picture WHERE id=$i", ("$i", id));
        }
    });

    /// <summary>A whole folder has another path: so have the files in it.</summary>
    public Task FolderWent(StoredPath from, StoredPath to) => db.Write(conn => {
        string was = from.Path.TrimEnd('\\'), now = to.Path.TrimEnd('\\');
        foreach (var (id, path) in conn.Rows("SELECT id, path FROM picture WHERE kind=2 AND volume_id=$v", r => (r.GetInt64(0), r.GetString(1)), ("$v", from.VolumeId)))
            if (new StoredPath(from.VolumeId, path).IsUnder(from)) conn.Exec("UPDATE picture SET volume_id=$v, path=$p WHERE id=$i", ("$v", to.VolumeId), ("$p", now + path[was.Length..]), ("$i", id));
    });

    public Task<(long Pictures, long Faces)> Count() => db.Read(conn => (conn.Long("SELECT COUNT(*) FROM picture"), conn.Long("SELECT COUNT(*) FROM face")));

    /// <summary>Summary counts for backup metadata: pictures scanned, faces detected, and distinct named people.</summary>
    public Task<(long Pictures, long Faces, long People)> Stats() => db.Read(conn => (
        conn.Long("SELECT COUNT(*) FROM picture"),
        conn.Long("SELECT COUNT(*) FROM face"),
        conn.Long("SELECT COUNT(DISTINCT name) FROM face WHERE name<>''")));

    /// <summary>Creates a clean standalone snapshot of faces.sqlite via VACUUM INTO on the serialized worker thread.</summary>
    public Task ExportForBackup(string toFile) => db.Read(conn => {
        IoGuard.AssertOffUi();
        LibraryStore.WriteCleanSnapshot(conn, toFile);
        using (var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = toFile, Pooling = false }.ToString())) {
            check.Open();
            check.CreateCollation(DbWorker.NamesCollation, (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            check.Exec("PRAGMA journal_mode=DELETE;");
            if (check.Text("PRAGMA quick_check") != "ok")
                throw new InvalidDataException("Face backup database integrity check failed.");
        }
        return true;
    });

    /// <summary>
    /// Adopts a backed-up faces.sqlite into an empty target PC during merge restore by rebinding the library
    /// birth token and remapping cover, volume, and item IDs to the target library's IDs.
    /// </summary>
    public static void AdoptForMerge(string sourceFacesDb, string targetFacesDb, string targetLibraryBirth,
        IReadOnlyDictionary<long, long> volumeIds, IReadOnlyDictionary<long, long> itemIds, IReadOnlyDictionary<long, long> coverIds) {
        IoGuard.AssertOffUi();
        string? dir = Path.GetDirectoryName(Path.GetFullPath(targetFacesDb));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string part = targetFacesDb + ".adopt-part";
        foreach (string f in FilesOf(part)) { if (File.Exists(f)) File.Delete(f); }
        File.Copy(sourceFacesDb, part, overwrite: true);
        try {
            using (var conn = DbWorker.Open(part, readOnly: false)) {
                if (conn.Long("PRAGMA application_id") != ApplicationId || conn.Long("PRAGMA user_version") > Version)
                    throw new InvalidDataException("Not a compatible faces database.");
                if (conn.Text("PRAGMA quick_check") != "ok")
                    throw new InvalidDataException("Face database integrity check failed.");
                using var tx = conn.BeginTransaction(deferred: false);
                conn.Exec("INSERT INTO meta(key, value) VALUES('library', $l) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$l", targetLibraryBirth));
                var rows = conn.Rows("SELECT id, kind, cover_id, volume_id, item_id FROM picture",
                    r => (Id: r.GetInt64(0), Kind: r.GetInt32(1), CoverId: r.GetInt64(2), VolumeId: r.GetInt64(3), ItemId: r.GetInt64(4)));
                foreach (var row in rows) {
                    long newItem = row.ItemId != 0 && itemIds.TryGetValue(row.ItemId, out long mi) ? mi : 0;
                    if (row.Kind == (int)FacePictureKind.Cover) {
                        if (row.CoverId == 0 || !coverIds.TryGetValue(row.CoverId, out long newCover)) {
                            conn.Exec("DELETE FROM picture WHERE id=$id", ("$id", row.Id));
                            continue;
                        }
                        conn.Exec("UPDATE picture SET cover_id=$c, item_id=$i WHERE id=$id",
                            ("$c", newCover), ("$i", newItem), ("$id", row.Id));
                    } else {
                        long newVol = row.VolumeId == 0 ? 0 : (volumeIds.TryGetValue(row.VolumeId, out long mv) ? mv : -1);
                        if (newVol < 0) {
                            conn.Exec("DELETE FROM picture WHERE id=$id", ("$id", row.Id));
                            continue;
                        }
                        conn.Exec("UPDATE picture SET volume_id=$v, item_id=$i WHERE id=$id",
                            ("$v", newVol), ("$i", newItem), ("$id", row.Id));
                    }
                }
                tx.Commit();
                conn.Exec("PRAGMA journal_mode=DELETE;");
            }
            foreach (string side in new[] { "-wal", "-shm", "-journal" }) {
                if (File.Exists(targetFacesDb + side)) File.Delete(targetFacesDb + side);
            }
            File.Move(part, targetFacesDb, overwrite: true);
        } finally {
            foreach (string f in FilesOf(part)) {
                try { if (File.Exists(f)) File.Delete(f); }
                catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); }
            }
        }
    }

    /// <summary>The files there are of it, for deleting them all (once it is closed) and for the checks.</summary>
    public static IReadOnlyList<string> FilesOf(string path) => [path, path + "-wal", path + "-shm", path + "-journal"];
}
