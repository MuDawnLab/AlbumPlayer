using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>
/// The tables of library.sqlite: everything that cannot be made again.
/// The format number is SQLite's user_version. A newer program upgrades an older file step by step; an older
/// program that meets a newer file only reads it.
/// Places are (volume, path without the drive letter); a network place has volume NULL and its whole path.
/// Times: *_utc are milliseconds since 1970 that we wrote; *_ft are file times exactly as Windows gave them.
/// </summary>
public static class LibrarySchema {
    public const int Version = 11;

    // One entry per format number; entry n takes a file from format n-1 to n.
    static readonly string[][] Steps = [
        [
            "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID",

            // A disk volume, known by serial number + size + file system (a drive letter is only "where it was last").
            """
            CREATE TABLE volume(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                serial INTEGER NOT NULL,
                total_bytes INTEGER NOT NULL,
                file_system TEXT NOT NULL,
                label TEXT NOT NULL DEFAULT '',
                drive_kind INTEGER NOT NULL DEFAULT 0,
                last_letter TEXT NOT NULL DEFAULT '',
                last_seen_utc INTEGER NOT NULL DEFAULT 0)
            """,
            "CREATE INDEX volume_identity ON volume(serial, total_bytes, file_system)",

            // Folders added to GanJik, in the order of the folder tree.
            """
            CREATE TABLE shelf_folder(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                volume_id INTEGER REFERENCES volume(id),
                path TEXT NOT NULL COLLATE WINNAME,
                rank REAL NOT NULL,
                hidden INTEGER NOT NULL DEFAULT 0,
                off_uncovered INTEGER NOT NULL DEFAULT 0,
                generation INTEGER NOT NULL DEFAULT 1,
                added_utc INTEGER NOT NULL)
            """,
            "CREATE UNIQUE INDEX shelf_folder_place ON shelf_folder(IFNULL(volume_id, 0), path)",

            // An original that has a record (a cover, a tag, a face, a judgement).
            """
            CREATE TABLE item(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                volume_id INTEGER REFERENCES volume(id),
                path TEXT NOT NULL COLLATE WINNAME,
                size INTEGER NOT NULL DEFAULT 0,
                modified_ft INTEGER NOT NULL DEFAULT 0,
                created_ft INTEGER NOT NULL DEFAULT 0,
                file_id INTEGER NOT NULL DEFAULT 0,
                signature BLOB,
                kind INTEGER NOT NULL DEFAULT 0,
                width INTEGER NOT NULL DEFAULT 0,
                height INTEGER NOT NULL DEFAULT 0,
                duration_ms INTEGER NOT NULL DEFAULT 0,
                missing_since_utc INTEGER NOT NULL DEFAULT 0,
                added_utc INTEGER NOT NULL)
            """,
            "CREATE UNIQUE INDEX item_place ON item(IFNULL(volume_id, 0), path)",
            "CREATE INDEX item_file_id ON item(volume_id, file_id) WHERE file_id <> 0",

            // Covers: several per original. The picture itself is covers\ab\<id>\cover-<revision>.jpg.
            """
            CREATE TABLE cover(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                rank REAL,
                scene_ms REAL,
                width INTEGER NOT NULL,
                height INTEGER NOT NULL,
                crop_x REAL NOT NULL DEFAULT 0,
                crop_y REAL NOT NULL DEFAULT 0,
                crop_w REAL NOT NULL DEFAULT 1,
                crop_h REAL NOT NULL DEFAULT 1,
                rotation REAL NOT NULL DEFAULT 0,
                brightness INTEGER NOT NULL DEFAULT 0,
                contrast INTEGER NOT NULL DEFAULT 0,
                saturation INTEGER NOT NULL DEFAULT 0,
                temperature INTEGER NOT NULL DEFAULT 0,
                sharpness INTEGER NOT NULL DEFAULT 0,
                drawings TEXT NOT NULL DEFAULT '',
                hidden INTEGER NOT NULL DEFAULT 0,
                trashed_utc INTEGER NOT NULL DEFAULT 0,
                outside_picture TEXT NOT NULL DEFAULT '',
                has_clip INTEGER NOT NULL DEFAULT 0,
                clip_ms INTEGER NOT NULL DEFAULT 0,
                revision INTEGER NOT NULL DEFAULT 1,
                upscale_choice INTEGER NOT NULL DEFAULT 0,
                created_utc INTEGER NOT NULL,
                updated_utc INTEGER NOT NULL)
            """,
            "CREATE INDEX cover_item ON cover(item_id)",

            "CREATE TABLE tag(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL COLLATE WINNAME UNIQUE, rank REAL NOT NULL DEFAULT 0, created_utc INTEGER NOT NULL)",
            """
            CREATE TABLE item_tag(
                item_id INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                tag_id INTEGER NOT NULL REFERENCES tag(id) ON DELETE CASCADE,
                PRIMARY KEY(item_id, tag_id)) WITHOUT ROWID
            """,
            "CREATE INDEX item_tag_tag ON item_tag(tag_id)",

            // People found by face. A person may be tied to a tag.
            "CREATE TABLE person(id INTEGER PRIMARY KEY AUTOINCREMENT, tag_id INTEGER REFERENCES tag(id) ON DELETE SET NULL, name TEXT NOT NULL DEFAULT '', created_utc INTEGER NOT NULL)",
            """
            CREATE TABLE face(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                cover_id INTEGER REFERENCES cover(id) ON DELETE CASCADE,
                person_id INTEGER REFERENCES person(id) ON DELETE SET NULL,
                x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
                score REAL NOT NULL DEFAULT 0,
                embedding BLOB,
                model TEXT NOT NULL DEFAULT '',
                created_utc INTEGER NOT NULL)
            """,
            "CREATE INDEX face_item ON face(item_id)",
            "CREATE INDEX face_person ON face(person_id)",

            // Only values the person changed.
            "CREATE TABLE setting(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID",

            // "These two are different photos": the person's judgement in the similar-photo collection.
            """
            CREATE TABLE not_same(
                item_a INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                item_b INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                decided_utc INTEGER NOT NULL,
                PRIMARY KEY(item_a, item_b),
                CHECK(item_a < item_b)) WITHOUT ROWID
            """,

            // Hints shown once per folder. Only a hash of the folder's path is kept, so the name of a folder that
            // was not added to GanJik is never written down.
            "CREATE TABLE seen_hint(kind INTEGER NOT NULL, hash BLOB NOT NULL, at_utc INTEGER NOT NULL, PRIMARY KEY(kind, hash)) WITHOUT ROWID",

            // The file-work journal: every step of a move is written before the next one starts.
            """
            CREATE TABLE job(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind INTEGER NOT NULL,
                state INTEGER NOT NULL DEFAULT 0,
                source_volume_id INTEGER,
                source_path TEXT NOT NULL,
                target_volume_id INTEGER,
                target_path TEXT NOT NULL DEFAULT '',
                item_id INTEGER NOT NULL DEFAULT 0,
                total_bytes INTEGER NOT NULL DEFAULT 0,
                source_size INTEGER NOT NULL DEFAULT 0,
                source_modified_ft INTEGER NOT NULL DEFAULT 0,
                source_file_id INTEGER NOT NULL DEFAULT 0,
                source_serial INTEGER NOT NULL DEFAULT 0,
                queue_rank REAL NOT NULL DEFAULT 0,
                batch_id INTEGER NOT NULL DEFAULT 0,
                options TEXT NOT NULL DEFAULT '',
                error TEXT NOT NULL DEFAULT '',
                created_utc INTEGER NOT NULL,
                updated_utc INTEGER NOT NULL)
            """,
            "CREATE INDEX job_open ON job(state, queue_rank)",
            """
            CREATE TABLE job_step(
                job_id INTEGER NOT NULL REFERENCES job(id) ON DELETE CASCADE,
                seq INTEGER NOT NULL,
                step INTEGER NOT NULL,
                bytes_done INTEGER NOT NULL DEFAULT 0,
                temp_name TEXT NOT NULL DEFAULT '',
                placed_name TEXT NOT NULL DEFAULT '',
                copy_volume_serial INTEGER NOT NULL DEFAULT 0,
                copy_file_id INTEGER NOT NULL DEFAULT 0,
                copy_size INTEGER NOT NULL DEFAULT 0,
                copy_modified_ft INTEGER NOT NULL DEFAULT 0,
                note TEXT NOT NULL DEFAULT '',
                at_utc INTEGER NOT NULL,
                PRIMARY KEY(job_id, seq)) WITHOUT ROWID
            """,
        ],
        // Format 2 (step 2): an original in a folder Windows was told to treat as case sensitive has a record of its
        // own under exactly its name, so "A.jpg" and "a.jpg" there keep their covers and tags apart. Everywhere else
        // one place is still one record whatever the case. (The third part of the index is empty for ordinary
        // records and the exact bytes of the path for the others.)
        [
            "ALTER TABLE item ADD COLUMN case_exact INTEGER NOT NULL DEFAULT 0",
            "DROP INDEX item_place",
            "CREATE UNIQUE INDEX item_place ON item(IFNULL(volume_id, 0), path, (CASE WHEN case_exact = 1 THEN CAST(path AS BLOB) ELSE x'' END))",
        ],
        // Format 3: the record of an original that was sent to the Recycle Bin is kept (with its covers and tags) and
        // waits for the file to come back. It does not keep its place meanwhile: another file there gets a record of
        // its own.
        [
            "ALTER TABLE item ADD COLUMN recycled_utc INTEGER NOT NULL DEFAULT 0",
            "DROP INDEX item_place",
            "CREATE UNIQUE INDEX item_place ON item(IFNULL(volume_id, 0), path, (CASE WHEN case_exact = 1 THEN CAST(path AS BLOB) ELSE x'' END)) WHERE recycled_utc = 0",
            "CREATE INDEX item_recycled ON item(recycled_utc) WHERE recycled_utc <> 0",
        ],
        // Format 4: what was made from an original stays tied to it (a scene saved as a JPG, [Save as new file], a moving
        // picture). Only a new table: no row that was there is touched. The made file has a record of its own in "item",
        // so it is followed when it is renamed, moved or sent to the Recycle Bin exactly as an original is; the tie is
        // between two records and holds whatever happens to either file. item_id is NULL for something made that is not
        // a file (kept for later: only how to make it is remembered, in "recipe"). source_item_id is the original.
        // detached_utc: the person took it off its original (the row stays, so it is not tied again by its name).
        [
            """
            CREATE TABLE made(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER REFERENCES item(id) ON DELETE CASCADE,
                source_item_id INTEGER REFERENCES item(id) ON DELETE SET NULL,
                kind INTEGER NOT NULL DEFAULT 0,
                how INTEGER NOT NULL DEFAULT 0,
                scene_ms REAL,
                end_ms REAL,
                recipe TEXT NOT NULL DEFAULT '',
                detached_utc INTEGER NOT NULL DEFAULT 0,
                created_utc INTEGER NOT NULL)
            """,
            "CREATE UNIQUE INDEX made_item ON made(item_id) WHERE item_id IS NOT NULL",
            "CREATE INDEX made_source ON made(source_item_id)",
        ],
        // Format 5: what was brought over from the old app (LoveMyShelf), for those who asked for it. Only new tables: no row
        // that was there is touched. They remember what came in already, so that bringing over again adds only what is new,
        // and what the person took away here since does not come back.
        // old_cover: one row per cover of the old app, with the folder of its record there and the name of its small
        // picture there ("grid-….jpg", which the old app's faces.txt names too), what the record said in full, and which
        // thumbnail it became (NULL once that is gone for good). state 1: its picture is whole; 2: it was made from the small
        // picture for now, and waits for the cover's own file. clip 1: its few seconds are still to be made. tied 0: the files
        // it had there (the JPG and the GIF cover) are still to be tied to the original, when their drive is there.
        // old_tag: the tags an original came with, and which file that was there. old_folder: the folders the old app had in its list.
        [
            """
            CREATE TABLE old_cover(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                folder TEXT NOT NULL,
                revision TEXT NOT NULL,
                made_ticks INTEGER NOT NULL DEFAULT 0,
                item_id INTEGER REFERENCES item(id) ON DELETE SET NULL,
                cover_id INTEGER REFERENCES cover(id) ON DELETE SET NULL,
                state INTEGER NOT NULL DEFAULT 1,
                clip INTEGER NOT NULL DEFAULT 0,
                tied INTEGER NOT NULL DEFAULT 0,
                cover_file TEXT NOT NULL DEFAULT '',
                motion_file TEXT NOT NULL DEFAULT '',
                xml TEXT NOT NULL DEFAULT '',
                brought_utc INTEGER NOT NULL)
            """,
            "CREATE INDEX old_cover_cover ON old_cover(cover_id)",
            "CREATE INDEX old_cover_item ON old_cover(item_id)",
            """
            CREATE TABLE old_tag(
                item_id INTEGER NOT NULL REFERENCES item(id) ON DELETE CASCADE,
                tag TEXT NOT NULL COLLATE WINNAME,
                source TEXT NOT NULL DEFAULT '' COLLATE WINNAME,
                PRIMARY KEY(item_id, tag)) WITHOUT ROWID
            """,
            """
            CREATE TABLE old_folder(
                source TEXT NOT NULL COLLATE WINNAME PRIMARY KEY,
                volume_id INTEGER REFERENCES volume(id),
                path TEXT NOT NULL DEFAULT '' COLLATE WINNAME,
                brought_utc INTEGER NOT NULL) WITHOUT ROWID
            """,
        ],
        // Format 6: the spots of a thumbnail that are adjusted on their own, as one text (AdjustSpots; '' for none). One more
        // value at the end of a thumbnail's row: every row that was there has it empty, and nothing else of it is touched.
        [
            "ALTER TABLE cover ADD COLUMN spots TEXT NOT NULL DEFAULT ''",
        ],
        // Format 7: the numbers of the brightness rule a thumbnail was made with, as one text (LightNumbers; '' for the first
        // ones). One more value at the end of a thumbnail's row: every row that was there has it empty, and nothing else of
        // it is touched.
        [
            "ALTER TABLE cover ADD COLUMN light TEXT NOT NULL DEFAULT ''",
        ],
        // Format 8: the light parts, the dark parts and vibrance of a thumbnail, as one text (AdjustValues.MoreText:
        // "highlights:shadows:vibrance"; '' while all three are 0). One more value at the end of a thumbnail's row: every row
        // that was there has it empty, and nothing else of it is touched. (An older program meets this file as a newer one
        // and only reads it: it can't write a thumbnail again without these three.)
        [
            "ALTER TABLE cover ADD COLUMN tones TEXT NOT NULL DEFAULT ''",
        ],
        // Format 9: where a video thumbnail's few seconds start, when the person chose the part they move in, in milliseconds
        // of the video; NULL for the scene itself, as before. One more value at the end of a thumbnail's row: every row that
        // was there has it empty (its few seconds start at its scene as they always did), and nothing else of it is touched.
        // (An older program meets this file as a newer one and only reads it.)
        [
            "ALTER TABLE cover ADD COLUMN clip_from_ms REAL",
        ],
        // Format 10: the files looked at in a large view, the newest first (최근 본 것), with what was known of each then; and
        // for each page of the album the shuffle it had (0: sorted) and the file looked at last (이어 보기). Two new tables and
        // nothing else: every row that was there stays as it was. Kept on this computer only. (An older program meets this
        // file as a newer one and only reads it.)
        [
            """
            CREATE TABLE viewed(
                path TEXT NOT NULL COLLATE WINNAME PRIMARY KEY,
                kind INTEGER NOT NULL DEFAULT 0,
                size INTEGER NOT NULL DEFAULT 0,
                modified_ft INTEGER NOT NULL DEFAULT 0,
                viewed_utc INTEGER NOT NULL) WITHOUT ROWID
            """,
            "CREATE INDEX viewed_by_time ON viewed(viewed_utc)",
            """
            CREATE TABLE resume(
                place TEXT NOT NULL COLLATE WINNAME PRIMARY KEY,
                seed INTEGER NOT NULL DEFAULT 0,
                file TEXT NOT NULL DEFAULT '' COLLATE WINNAME,
                used_utc INTEGER NOT NULL) WITHOUT ROWID
            """,
        ],
        // Format 11: per-video audio sync offset remembered on this computer (audio-delay in seconds). One new table and
        // nothing else: every row that was there stays as it was.
        [
            """
            CREATE TABLE audio_sync(
                path TEXT NOT NULL COLLATE WINNAME PRIMARY KEY,
                delay_sec REAL NOT NULL,
                updated_utc INTEGER NOT NULL) WITHOUT ROWID
            """,
        ],
    ];

    /// <summary>Every table this format has, for the tests.</summary>
    public static readonly IReadOnlyList<string> Tables = [
        "meta", "volume", "shelf_folder", "item", "cover", "tag", "item_tag", "person", "face", "setting",
        "not_same", "seen_hint", "job", "job_step", "made", "old_cover", "old_tag", "old_folder", "viewed", "resume", "audio_sync",
    ];

    /// <summary>
    /// Our mark in the file's header (SQLite's application_id, "GanJ"). The format number alone could match another
    /// program's file by chance; a file is ours only when it carries this.
    /// </summary>
    public const int ApplicationId = 0x47616E4A;

    /// <summary>For the tests: makes a file as an older GanJik made it (format <paramref name="version"/>), so the
    /// step-by-step upgrade can be tried on it.</summary>
    internal static void MakeFormat(SqliteConnection conn, int version) {
        using var tx = conn.BeginTransaction(deferred: false);
        for (int step = 0; step < version; step++)
            foreach (string sql in Steps[step]) conn.Exec(sql);
        conn.Exec("PRAGMA application_id=" + ApplicationId);
        conn.Exec("PRAGMA user_version=" + version);
        tx.Commit();
    }

    /// <summary>For the tests: takes a file of an older format one format further, the way an older GanJik did.</summary>
    internal static void MakeNextFormat(SqliteConnection conn) {
        int have = (int)conn.Long("PRAGMA user_version");
        using var tx = conn.BeginTransaction(deferred: false);
        foreach (string sql in Steps[have]) conn.Exec(sql);
        conn.Exec("PRAGMA user_version=" + (have + 1));
        tx.Commit();
    }

    /// <summary>The name of the copy kept of a file of an older format before it is upgraded: "library.sqlite.format-4".</summary>
    public static string CopyName(string file, int format) => file + ".format-" + format.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // The whole file as it is now (with what its write-ahead file holds), written under another name first and given its
    // name once it is complete and reads back as the same format. A copy left by an earlier try is replaced. When it can't be
    // made, what was written of it goes again (it would keep the very room that was missing), and RecordsCopyException says why.
    static void KeepCopy(SqliteConnection conn, int have) {
        string file = conn.DataSource;
        if (string.IsNullOrEmpty(file) || file == ":memory:") return;
        string copy = CopyName(file, have), part = copy + ".part";
        string[] parts = [part, part + "-wal", part + "-shm", part + "-journal"];
        long size = 0;
        try {
            size = conn.Long("PRAGMA page_count") * conn.Long("PRAGMA page_size");
            foreach (string old in parts) File.Delete(old);
            using (var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = part, Pooling = false }.ToString())) {
                to.Open();
                conn.BackupDatabase(to);
                to.Exec("PRAGMA journal_mode=DELETE;");
                if (to.Long("PRAGMA user_version") != have || to.Long("PRAGMA application_id") != ApplicationId)
                    throw new IOException("The copy of the records before the upgrade is not what was copied.");
            }
            File.Move(part, copy, overwrite: true);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or SqliteException) {
            foreach (string mine in parts) try { File.Delete(mine); } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); }
            string drive = Path.GetPathRoot(Path.GetFullPath(file)) ?? "";
            long free = -1;
            try { free = new DriveInfo(drive).AvailableFreeSpace; } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException or ArgumentException) { }
            bool full = problem is SqliteException { SqliteErrorCode: 13 } || problem is IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) };
            throw new RecordsCopyException(drive.TrimEnd('\\'), size, free, full || free >= 0 && free < size, problem);
        }
    }

    public static DbOpenState Prepare(SqliteConnection conn) {
        // Looked at first, changing nothing: is this file ours?
        int have = (int)conn.Long("PRAGMA user_version");
        long mark = conn.Long("PRAGMA application_id");
        bool empty = conn.OwnTables() == 0;
        // A file that already has tables but not our mark was made by something else under our file name (the lab
        // prototype did): it is not mixed with, but set aside.
        if (!empty && mark != ApplicationId) return DbOpenState.NotOurs;
        if (!empty && have > Version) return DbOpenState.ReadOnlyNewer;

        DbWorker.UseWal(conn);
        if (!empty && have == Version) return DbOpenState.Ready;
        // A file that holds records is about to be changed to a newer format: first a copy of it, as it is, is put beside
        // it. When the copy can't be made, nothing is changed (this throws, and the file stays as the older program left it).
        if (!empty) KeepCopy(conn, have);
        // All the steps happen in one transaction, or none of them: a program that ends halfway leaves the older format whole.
        using (var tx = conn.BeginTransaction(deferred: false)) {
            int from = empty ? 0 : have;
            for (int step = from; step < Version; step++)
                foreach (string sql in Steps[step]) conn.Exec(sql);
            if (from == 0) {
                conn.Exec("INSERT INTO meta(key, value) VALUES('created_utc', $t), ('created_by', $v)",
                    ("$t", Clock.NowUtc().ToString(System.Globalization.CultureInfo.InvariantCulture)), ("$v", AppInfo.Version));
            }
            conn.Exec("PRAGMA application_id=" + ApplicationId);
            conn.Exec("PRAGMA user_version=" + Version);
            tx.Commit();
        }
        return DbOpenState.Ready;
    }
}
