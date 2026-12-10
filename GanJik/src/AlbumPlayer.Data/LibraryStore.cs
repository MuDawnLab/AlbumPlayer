using System.Globalization;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>
/// library.sqlite. Every call is queued on the one writer thread and returns a Task; nothing here may be waited
/// for on the screen thread. The screen reads snapshots held in memory, never this.
/// </summary>
public sealed partial class LibraryStore {
    readonly DbWorker db;

    public LibraryStore(string path) {
        db = new DbWorker(path, "GanJik library", LibrarySchema.Prepare);
    }

    public Task<DbOpenState> Opened => db.Opened;
    public Task Closed => db.Closed;
    /// <summary>Why it could not be opened (state Failed).</summary>
    public Exception? Problem => db.Problem;
    public void Close() => db.Close();
    /// <summary>For work that needs several tables at once (later steps); the store's own methods are preferred.</summary>
    public DbWorker Worker => db;

    /// <summary>What tells this library from another one: the moment it was made.</summary>
    public Task<string> Birth() => db.Read(conn => conn.Text("SELECT value FROM meta WHERE key='created_utc'") ?? "");

    // ----- settings: only what the person changed -----

    public Task<SettingsSnapshot> LoadSettings() => db.Read(conn =>
        SettingsSnapshot.From(conn.Rows("SELECT key, value FROM setting",
            r => new KeyValuePair<string, string>(r.GetString(0), r.GetString(1)))));

    /// <summary>Stores one value; null takes the row away (the setting is back at its first value).</summary>
    public Task SaveSetting(string key, string? value) => db.Write(conn => {
        if (value == null) conn.Exec("DELETE FROM setting WHERE key=$k", ("$k", key));
        else conn.Exec("INSERT INTO setting(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));
    });

    /// <summary>Makes the stored settings equal to this snapshot (used after changing several at once).</summary>
    public Task SaveSettings(SettingsSnapshot settings) => db.Write(conn => {
        conn.Exec("DELETE FROM setting");
        foreach (var pair in settings.Changed)
            conn.Exec("INSERT INTO setting(key, value) VALUES($k, $v)", ("$k", pair.Key), ("$v", pair.Value));
    });

    // ----- volumes -----

    public Task<List<VolumeRecord>> LoadVolumes() => db.Read(ReadVolumes);

    static List<VolumeRecord> ReadVolumes(SqliteConnection conn) => conn.Rows(
        "SELECT id, serial, total_bytes, file_system, label, drive_kind, last_letter, last_seen_utc FROM volume", r => new VolumeRecord {
            Id = r.GetInt64(0), Serial = unchecked((uint)r.GetInt64(1)), TotalBytes = r.GetInt64(2), FileSystem = r.GetString(3),
            Label = r.GetString(4), Kind = (DriveKind)r.GetInt32(5), LastLetter = r.GetString(6), LastSeenUtc = r.GetInt64(7),
        });

    /// <summary>
    /// The record of a plugged-in drive: the one that fits it (its letter, label and "last seen" brought up to
    /// date), or a new one. Null comes back, and nothing is touched, when the drive can't be told apart: more than
    /// one record fits it, or another drive plugged in right now has the same serial number, size and file system
    /// (a disk cloned whole). The caller must not link anything to such a drive.
    /// </summary>
    /// <param name="pluggedInNow">Every drive plugged in at this moment (the drive itself may be among them).</param>
    public Task<VolumeRecord?> EnsureVolume(MountedVolume drive, IReadOnlyCollection<MountedVolume> pluggedInNow) => db.Write(conn => {
        bool Same(uint serial, long bytes, string fileSystem) => serial == drive.Serial && bytes == drive.TotalBytes &&
            string.Equals(fileSystem, drive.FileSystem, StringComparison.OrdinalIgnoreCase);
        if (pluggedInNow.Any(other => !string.Equals(other.Letter, drive.Letter, StringComparison.OrdinalIgnoreCase) &&
                Same(other.Serial, other.TotalBytes, other.FileSystem))) return null;
        var fits = ReadVolumes(conn).Where(v => Same(v.Serial, v.TotalBytes, v.FileSystem)).ToList();
        if (fits.Count > 1) return null;
        long now = Clock.NowUtc();
        if (fits.Count == 1) {
            conn.Exec("UPDATE volume SET label=$l, drive_kind=$k, last_letter=$d, last_seen_utc=$t WHERE id=$id",
                ("$l", drive.Label), ("$k", (int)drive.Kind), ("$d", drive.Letter), ("$t", now), ("$id", fits[0].Id));
            return fits[0] with { Label = drive.Label, Kind = drive.Kind, LastLetter = drive.Letter, LastSeenUtc = now };
        }
        long id = conn.Insert(
            "INSERT INTO volume(serial, total_bytes, file_system, label, drive_kind, last_letter, last_seen_utc) VALUES($s, $b, $f, $l, $k, $d, $t)",
            ("$s", (long)drive.Serial), ("$b", drive.TotalBytes), ("$f", drive.FileSystem), ("$l", drive.Label),
            ("$k", (int)drive.Kind), ("$d", drive.Letter), ("$t", now));
        return (VolumeRecord?)new VolumeRecord {
            Id = id, Serial = drive.Serial, TotalBytes = drive.TotalBytes, FileSystem = drive.FileSystem, Label = drive.Label,
            Kind = drive.Kind, LastLetter = drive.Letter, LastSeenUtc = now,
        };
    }, durable: true);

    // ----- folders added to GanJik -----

    public Task<List<ShelfFolderRecord>> LoadShelf() => db.Read(ReadShelf);

    static List<ShelfFolderRecord> ReadShelf(SqliteConnection conn) => conn.Rows(
        "SELECT id, volume_id, path, rank, hidden, off_uncovered, generation, added_utc FROM shelf_folder ORDER BY rank, id", r => new ShelfFolderRecord {
            Id = r.GetInt64(0), Place = new StoredPath(r.NullLong(1) ?? StoredPath.NoVolume, r.GetString(2)), Rank = r.GetDouble(3),
            Hidden = r.GetInt64(4) != 0, OffUncovered = r.GetInt64(5) != 0, Generation = r.GetInt64(6), AddedUtc = r.GetInt64(7),
        });

    /// <summary>Everything the screen reads from memory, in one visit to the records: the known drives, the added
    /// folders, the originals that have a record and their covers.</summary>
    public Task<(List<VolumeRecord> Volumes, List<ShelfFolderRecord> Shelf, List<ItemRecord> Items, List<CoverRecord> Covers)> LoadModelParts() =>
        db.Read(conn => (ReadVolumes(conn), ReadShelf(conn), conn.Rows(ItemColumns, ReadItem), ReadCovers(conn)));

    /// <summary>Changes one added folder: its place in the tree, whether it is hidden, whether the "no cover yet"
    /// collection leaves it out. Null leaves a value as it is.</summary>
    public Task<bool> ChangeShelfFolder(long id, double? rank = null, bool? hidden = null, bool? offUncovered = null) => db.Write(conn => {
        int changed = 0;
        if (rank != null) changed += conn.Exec("UPDATE shelf_folder SET rank=$r WHERE id=$id", ("$r", rank.Value), ("$id", id));
        if (hidden != null) changed += conn.Exec("UPDATE shelf_folder SET hidden=$h WHERE id=$id", ("$h", hidden.Value ? 1 : 0), ("$id", id));
        if (offUncovered != null) changed += conn.Exec("UPDATE shelf_folder SET off_uncovered=$o WHERE id=$id", ("$o", offUncovered.Value ? 1 : 0), ("$id", id));
        return changed > 0;
    }, durable: true);

    // ----- hints shown once per folder -----

    /// <summary>The "add this folder to GanJik" corner hint.</summary>
    public const int HintAddFolder = 1;

    /// <summary>Has this hint been shown for this folder? If not, it is noted as shown now, and false comes back
    /// once. Only a hash of the folder's path is kept: the name of a folder that was not added is never written down.</summary>
    public Task<bool> HintSeenBefore(int kind, byte[] pathHash) => db.Write(conn => {
        if (conn.Long("SELECT COUNT(*) FROM seen_hint WHERE kind=$k AND hash=$h", ("$k", kind), ("$h", pathHash)) > 0) return true;
        conn.Exec("INSERT INTO seen_hint(kind, hash, at_utc) VALUES($k, $h, $t)", ("$k", kind), ("$h", pathHash), ("$t", Clock.NowUtc()));
        return false;
    });

    /// <summary>Adds a folder at the end of the list. Adding one that is already there returns the one there.</summary>
    public Task<ShelfFolderRecord> AddShelfFolder(StoredPath place) => db.Write(conn => {
        var have = conn.Rows("SELECT id, rank, hidden, off_uncovered, generation, added_utc FROM shelf_folder WHERE IFNULL(volume_id, 0)=$v AND path=$p",
            r => new ShelfFolderRecord {
                Id = r.GetInt64(0), Place = place, Rank = r.GetDouble(1), Hidden = r.GetInt64(2) != 0,
                OffUncovered = r.GetInt64(3) != 0, Generation = r.GetInt64(4), AddedUtc = r.GetInt64(5),
            }, ("$v", place.VolumeId), ("$p", place.Path));
        if (have.Count > 0) return have[0];
        long now = Clock.NowUtc();
        double rank = conn.Rows("SELECT IFNULL(MAX(rank), 0) + 1 FROM shelf_folder", r => r.GetDouble(0))[0];
        long id = conn.Insert("INSERT INTO shelf_folder(volume_id, path, rank, added_utc) VALUES($v, $p, $r, $t)",
            ("$v", VolumeOrNull(place)), ("$p", place.Path), ("$r", rank), ("$t", now));
        return new ShelfFolderRecord { Id = id, Place = place, Rank = rank, AddedUtc = now };
    }, durable: true);

    /// <summary>Takes a folder out of GanJik. Covers and tags of its files stay, as in the old app.</summary>
    public Task<bool> RemoveShelfFolder(long id) => db.Write(conn =>
        conn.Exec("DELETE FROM shelf_folder WHERE id=$id", ("$id", id)) > 0, durable: true);

    // ----- originals with a record, covers, tags -----

    /// <summary>The record of an original, made if there is none yet (a cover or tag is about to be put on it).</summary>
    public Task<ItemRecord> EnsureItem(ItemRecord item) => db.Write(conn => EnsureItem(conn, item), durable: true);

    /// <summary>The same for many at once, in one go.</summary>
    public Task<List<ItemRecord>> EnsureItems(IReadOnlyList<ItemRecord> items) => db.Write(conn => items.Select(item => EnsureItem(conn, item)).ToList(), durable: true);

    // In an ordinary folder a place has one record whatever the case of its name. In a folder Windows was told to
    // treat as case sensitive (CaseExact) the record is the one written under exactly this name: "A.jpg" and
    // "a.jpg" there are two files, and each gets its own.
    static ItemRecord EnsureItem(SqliteConnection conn, ItemRecord item) {
        // (The record of a file that went to the Recycle Bin from this place is not this file's.)
        var have = conn.Rows(ItemColumns + " WHERE IFNULL(volume_id, 0)=$v AND path=$p AND recycled_utc=0", ReadItem, ("$v", item.Place.VolumeId), ("$p", item.Place.Path));
        if (item.CaseExact) {
            foreach (var one in have) if (string.Equals(one.Place.Path, item.Place.Path, StringComparison.Ordinal)) return one;
        } else if (have.Count > 0) return have[0];
        return InsertItem(conn, item);
    }

    static ItemRecord InsertItem(SqliteConnection conn, ItemRecord item) {
        long now = item.AddedUtc != 0 ? item.AddedUtc : Clock.NowUtc();
        long id = conn.Insert(
            """
            INSERT INTO item(volume_id, path, size, modified_ft, created_ft, file_id, signature, kind, width, height, duration_ms, missing_since_utc, added_utc, case_exact, recycled_utc)
            VALUES($v, $p, $s, $m, $c, $f, $g, $k, $w, $h, $d, $x, $t, $e, $r)
            """,
            ("$v", VolumeOrNull(item.Place)), ("$p", item.Place.Path), ("$s", item.Size), ("$m", item.ModifiedFt), ("$c", item.CreatedFt),
            ("$f", unchecked((long)item.FileId)), ("$g", item.Signature), ("$k", (int)item.Kind), ("$w", item.Width), ("$h", item.Height),
            ("$d", item.DurationMs), ("$x", item.MissingSinceUtc), ("$t", now), ("$e", item.CaseExact ? 1 : 0), ("$r", item.RecycledUtc));
        return item with { Id = id, AddedUtc = now };
    }

    const string ItemColumns =
        "SELECT id, volume_id, path, size, modified_ft, created_ft, file_id, signature, kind, width, height, duration_ms, missing_since_utc, added_utc, case_exact, recycled_utc FROM item";

    static ItemRecord ReadItem(SqliteDataReader r) => new() {
        Id = r.GetInt64(0), Place = new StoredPath(r.NullLong(1) ?? StoredPath.NoVolume, r.GetString(2)), Size = r.GetInt64(3),
        ModifiedFt = r.GetInt64(4), CreatedFt = r.GetInt64(5), FileId = unchecked((ulong)r.GetInt64(6)), Signature = r.NullBytes(7),
        Kind = (ItemKind)r.GetInt32(8), Width = r.GetInt32(9), Height = r.GetInt32(10), DurationMs = r.GetInt64(11),
        MissingSinceUtc = r.GetInt64(12), AddedUtc = r.GetInt64(13), CaseExact = r.GetInt64(14) != 0, RecycledUtc = r.GetInt64(15),
    };

    public Task<List<ItemRecord>> LoadItems() => db.Read(conn => conn.Rows(ItemColumns, ReadItem));

    /// <summary>Saves a new cover (the person made it: flushed to disk before this returns).</summary>
    public Task<CoverRecord> AddCover(CoverRecord cover) => db.Write(conn => {
        long now = cover.CreatedUtc != 0 ? cover.CreatedUtc : Clock.NowUtc();
        long id = conn.Insert(
            """
            INSERT INTO cover(item_id, rank, scene_ms, width, height, crop_x, crop_y, crop_w, crop_h, rotation,
                brightness, contrast, saturation, temperature, sharpness, drawings, hidden, trashed_utc, outside_picture,
                has_clip, clip_ms, revision, upscale_choice, created_utc, updated_utc, spots, light, tones, clip_from_ms)
            VALUES($item, $rank, $scene, $w, $h, $cx, $cy, $cw, $ch, $rot, $b, $c, $s, $t, $sh, $draw, $hidden, $trash, $outside,
                $clip, $clipms, $rev, $up, $created, $updated, $spots, $light, $tones, $clipfrom)
            """,
            ("$item", cover.ItemId), ("$rank", cover.Rank), ("$scene", cover.SceneMs), ("$w", cover.Width), ("$h", cover.Height),
            ("$cx", cover.Crop.X), ("$cy", cover.Crop.Y), ("$cw", cover.Crop.Width), ("$ch", cover.Crop.Height), ("$rot", cover.Rotation),
            ("$b", cover.Adjust.Brightness), ("$c", cover.Adjust.Contrast), ("$s", cover.Adjust.Saturation),
            ("$t", cover.Adjust.Temperature), ("$sh", cover.Adjust.Sharpness), ("$draw", cover.Drawings.Text ?? ""),
            ("$hidden", cover.Hidden ? 1 : 0), ("$trash", cover.TrashedUtc), ("$outside", cover.OutsidePicture),
            ("$clip", cover.HasClip ? 1 : 0), ("$clipms", cover.ClipMs), ("$rev", cover.Revision), ("$up", (int)cover.Upscale),
            ("$created", now), ("$updated", now), ("$spots", cover.Spots.Text), ("$light", LightNumbers.Stored(cover.Adjust.Numbers)), ("$tones", cover.Adjust.MoreText()), ("$clipfrom", cover.ClipFromMs));
        return cover with { Id = id, CreatedUtc = now, UpdatedUtc = now };
    }, durable: true);

    public Task<List<CoverRecord>> LoadCovers() => db.Read(ReadCovers);

    /// <summary>The covers of one original, as they are kept now.</summary>
    public Task<List<CoverRecord>> CoversOf(long itemId) => db.Read(conn => ReadCovers(conn, " WHERE item_id=$i", ("$i", itemId)));

    static List<CoverRecord> ReadCovers(SqliteConnection conn) => ReadCovers(conn, "");

    static List<CoverRecord> ReadCovers(SqliteConnection conn, string where, params (string Name, object? Value)[] args) => conn.Rows(
        """
        SELECT id, item_id, rank, scene_ms, width, height, crop_x, crop_y, crop_w, crop_h, rotation,
            brightness, contrast, saturation, temperature, sharpness, drawings, hidden, trashed_utc, outside_picture,
            has_clip, clip_ms, revision, upscale_choice, created_utc, updated_utc, spots, light, tones, clip_from_ms
        FROM cover
        """ + where + " ORDER BY item_id, id", r => new CoverRecord {
            Id = r.GetInt64(0), ItemId = r.GetInt64(1), Rank = r.NullDouble(2), SceneMs = r.NullDouble(3),
            Width = r.GetInt32(4), Height = r.GetInt32(5),
            Crop = new CropFraction(r.GetDouble(6), r.GetDouble(7), r.GetDouble(8), r.GetDouble(9)), Rotation = r.GetDouble(10),
            // (The brightness rule's numbers it was made with: empty, or what can't be read, is the first ones.)
            Adjust = new AdjustValues(r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15)) { Numbers = LightNumbers.Parse(r.GetString(27)) }.WithMore(r.GetString(28)),
            Drawings = new Drawings(r.GetString(16)), Hidden = r.GetInt64(17) != 0, TrashedUtc = r.GetInt64(18),
            OutsidePicture = r.GetString(19), HasClip = r.GetInt64(20) != 0, ClipMs = r.GetInt32(21), Revision = r.GetInt32(22),
            Upscale = (UpscaleChoice)r.GetInt32(23), CreatedUtc = r.GetInt64(24), UpdatedUtc = r.GetInt64(25),
            Spots = AdjustSpots.Parse(r.GetString(26)), ClipFromMs = r.NullDouble(29),
        }, args);

    /// <summary>
    /// Writes a changed cover: its cut, turn, adjustments, scene, size and which file is the current one. (The
    /// person changed it: flushed to disk before this returns.) Null when the cover is gone.
    /// </summary>
    public Task<CoverRecord?> UpdateCover(CoverRecord cover) => db.Write(conn => {
        long now = Clock.NowUtc();
        return WriteCover(conn, cover, now) ? cover with { UpdatedUtc = now } : null;
    }, durable: true);

    /// <summary>
    /// Writes several changed covers in one transaction: all of them are written, or none (a program that ends halfway
    /// leaves every one as it was). The ones that are gone meanwhile are left out of what comes back. (Pasting adjustments
    /// on many thumbnails at once, and taking that back.)
    /// </summary>
    public Task<List<CoverRecord>> UpdateCovers(IReadOnlyList<CoverRecord> covers) => db.Write(conn => {
        long now = Clock.NowUtc();
        var written = new List<CoverRecord>(covers.Count);
        foreach (var cover in covers) if (WriteCover(conn, cover, now)) written.Add(cover with { UpdatedUtc = now });
        return written;
    }, durable: true);

    /// <summary>
    /// The same, each one only while its row is still as <c>Was</c> has it: the same revision and cut. Cutting the
    /// original of a photo moves its thumbnails' cuts (and spots) onto the cut picture and keeps their revision (<see
    /// cref="KeepCut"/>; a cut that keeps the whole picture is never made, so every thumbnail's cut moves); a picture made
    /// from the photo before that must not bring the old cut back. The ones left out are not in what comes back.
    /// </summary>
    public Task<List<CoverRecord>> UpdateCoversWhileSame(IReadOnlyList<(CoverRecord To, CoverRecord Was)> covers) => db.Write(conn => {
        long now = Clock.NowUtc();
        var written = new List<CoverRecord>(covers.Count);
        foreach (var (to, was) in covers) {
            if (ReadCovers(conn, " WHERE id=$i", ("$i", was.Id)) is not [var row] || row.Revision != was.Revision || row.Crop != was.Crop) continue;
            if (WriteCover(conn, to, now)) written.Add(to with { UpdatedUtc = now });
        }
        return written;
    }, durable: true);

    static bool WriteCover(SqliteConnection conn, CoverRecord cover, long now) {
        int changed = conn.Exec(
            """
            UPDATE cover SET scene_ms=$scene, width=$w, height=$h, crop_x=$cx, crop_y=$cy, crop_w=$cw, crop_h=$ch, rotation=$rot,
                brightness=$b, contrast=$c, saturation=$s, temperature=$t, sharpness=$sh, drawings=$draw, outside_picture=$outside,
                has_clip=$clip, clip_ms=$clipms, revision=$rev, upscale_choice=$up, updated_utc=$updated, spots=$spots, light=$light, tones=$tones, clip_from_ms=$clipfrom
            WHERE id=$id
            """,
            ("$scene", cover.SceneMs), ("$w", cover.Width), ("$h", cover.Height),
            ("$cx", cover.Crop.X), ("$cy", cover.Crop.Y), ("$cw", cover.Crop.Width), ("$ch", cover.Crop.Height), ("$rot", cover.Rotation),
            ("$b", cover.Adjust.Brightness), ("$c", cover.Adjust.Contrast), ("$s", cover.Adjust.Saturation),
            ("$t", cover.Adjust.Temperature), ("$sh", cover.Adjust.Sharpness), ("$draw", cover.Drawings.Text ?? ""),
            ("$outside", cover.OutsidePicture), ("$clip", cover.HasClip ? 1 : 0), ("$clipms", cover.ClipMs), ("$rev", cover.Revision),
            ("$up", (int)cover.Upscale), ("$updated", now), ("$spots", cover.Spots.Text), ("$light", LightNumbers.Stored(cover.Adjust.Numbers)), ("$tones", cover.Adjust.MoreText()), ("$clipfrom", cover.ClipFromMs), ("$id", cover.Id));
        return changed > 0;
    }

    /// <summary>Notes that the few seconds of video of a cover are there (or not), but only while the cover still
    /// has the revision they were made for: a cover changed meanwhile keeps waiting for its own.</summary>
    public Task<bool> SetClip(long coverId, int revision, bool hasClip, int clipMs) => db.Write(conn =>
        conn.Exec("UPDATE cover SET has_clip=$c, clip_ms=$ms WHERE id=$id AND revision=$rev",
            ("$c", hasClip ? 1 : 0), ("$ms", clipMs), ("$id", coverId), ("$rev", revision)) > 0);

    /// <summary>Hides covers or shows them again, or puts them into the cover bin (a time) or takes them out (0).
    /// Null leaves a value as it is.</summary>
    public Task<int> MarkCovers(IReadOnlyCollection<long> coverIds, bool? hidden = null, long? trashedUtc = null) => db.Write(conn => {
        int changed = 0;
        foreach (long id in coverIds) {
            if (hidden != null) changed += conn.Exec("UPDATE cover SET hidden=$h WHERE id=$id", ("$h", hidden.Value ? 1 : 0), ("$id", id));
            if (trashedUtc != null) changed += conn.Exec("UPDATE cover SET trashed_utc=$t WHERE id=$id", ("$t", trashedUtc.Value), ("$id", id));
        }
        return changed;
    }, durable: true);

    /// <summary>The place each cover has among its original's covers; null gives a cover back to the automatic order.</summary>
    public Task SetCoverRanks(IReadOnlyCollection<(long CoverId, double? Rank)> ranks) => db.Write(conn => {
        foreach (var (id, rank) in ranks) conn.Exec("UPDATE cover SET rank=$r WHERE id=$id", ("$r", rank), ("$id", id));
    }, durable: true);

    /// <summary>Takes covers out of the records for good (emptying the cover bin). Their files are the caller's to delete.</summary>
    public Task<int> DeleteCovers(IReadOnlyCollection<long> coverIds) => db.Write(conn => {
        int gone = 0;
        foreach (long id in coverIds) gone += conn.Exec("DELETE FROM cover WHERE id=$id", ("$id", id));
        return gone;
    }, durable: true);

    /// <summary>What was learned about an original while a cover was made from it (its real size, a video's length).</summary>
    public Task<bool> NoteItemFacts(long itemId, int width, int height, long durationMs) => db.Write(conn =>
        conn.Exec("UPDATE item SET width=$w, height=$h, duration_ms=CASE WHEN $d > 0 THEN $d ELSE duration_ms END WHERE id=$id",
            ("$w", width), ("$h", height), ("$d", durationMs), ("$id", itemId)) > 0);

    // ----- tags -----

    /// <summary>Every tag there is, and which originals carry which.</summary>
    public Task<(List<string> Names, List<(long ItemId, string Tag)> Pairs)> LoadTags() => db.Read(conn => (
        conn.Rows("SELECT name FROM tag ORDER BY id", r => r.GetString(0)),
        conn.Rows("SELECT it.item_id, t.name FROM item_tag it JOIN tag t ON t.id = it.tag_id", r => (r.GetInt64(0), r.GetString(1)))));

    static long TagId(SqliteConnection conn, string name, bool make) {
        var have = conn.Rows("SELECT id FROM tag WHERE name=$n", r => r.GetInt64(0), ("$n", name));
        if (have.Count > 0) return have[0];
        return make ? conn.Insert("INSERT INTO tag(name, created_utc) VALUES($n, $t)", ("$n", name), ("$t", Clock.NowUtc())) : 0;
    }

    /// <summary>Puts a tag on these originals (making the tag if it is new).</summary>
    public Task TagItems(IReadOnlyCollection<long> itemIds, string name) => db.Write(conn => {
        long tag = TagId(conn, name.Trim(), make: true);
        foreach (long item in itemIds) conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) VALUES($i, $t)", ("$i", item), ("$t", tag));
    }, durable: true);

    /// <summary>Takes a tag off these originals. The tag itself stays, also when nothing carries it any more.</summary>
    public Task UntagItems(IReadOnlyCollection<long> itemIds, string name) => db.Write(conn => {
        long tag = TagId(conn, name.Trim(), make: false);
        if (tag == 0) return;
        foreach (long item in itemIds) conn.Exec("DELETE FROM item_tag WHERE item_id=$i AND tag_id=$t", ("$i", item), ("$t", tag));
    }, durable: true);

    /// <summary>Gives a tag another name. When a tag of that name is there already, the two become one.</summary>
    public Task RenameTag(string from, string to) => db.Write(conn => {
        long old = TagId(conn, from.Trim(), make: false);
        string name = to.Trim();
        if (old == 0 || name.Length == 0) return;
        long there = TagId(conn, name, make: false);
        if (there == 0 || there == old) { conn.Exec("UPDATE tag SET name=$n WHERE id=$id", ("$n", name), ("$id", old)); return; }
        conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) SELECT item_id, $to FROM item_tag WHERE tag_id=$from", ("$to", there), ("$from", old));
        conn.Exec("DELETE FROM tag WHERE id=$id", ("$id", old));
    }, durable: true);

    /// <summary>Takes a tag away from everything and forgets it.</summary>
    public Task DeleteTag(string name) => db.Write(conn => {
        conn.Exec("DELETE FROM tag WHERE name=$n", ("$n", name.Trim()));
    }, durable: true);

    /// <summary>Puts a tag on an original (making the tag if it is new).</summary>
    public Task<TagRecord> AddTag(long itemId, string name) => db.Write(conn => {
        string clean = name.Trim();
        var have = conn.Rows("SELECT id, name, rank, created_utc FROM tag WHERE name=$n",
            r => new TagRecord { Id = r.GetInt64(0), Name = r.GetString(1), Rank = r.GetDouble(2), CreatedUtc = r.GetInt64(3) }, ("$n", clean));
        TagRecord tag;
        if (have.Count > 0) tag = have[0];
        else {
            long now = Clock.NowUtc();
            long id = conn.Insert("INSERT INTO tag(name, created_utc) VALUES($n, $t)", ("$n", clean), ("$t", now));
            tag = new TagRecord { Id = id, Name = clean, CreatedUtc = now };
        }
        conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) VALUES($i, $t)", ("$i", itemId), ("$t", tag.Id));
        return tag;
    }, durable: true);

    public Task<List<(long ItemId, string Tag)>> LoadItemTags() => db.Read(conn => conn.Rows(
        "SELECT it.item_id, t.name FROM item_tag it JOIN tag t ON t.id = it.tag_id ORDER BY it.item_id, t.name",
        r => (r.GetInt64(0), r.GetString(1))));

    // ----- the file-work journal -----

    public Task<JobRecord> AddJob(JobRecord job) => db.Write(conn => {
        long now = Clock.NowUtc();
        long id = conn.Insert(
            """
            INSERT INTO job(kind, state, source_volume_id, source_path, target_volume_id, target_path, item_id, total_bytes,
                source_size, source_modified_ft, source_file_id, source_serial, queue_rank, batch_id, options, error, created_utc, updated_utc)
            VALUES($k, $st, $sv, $sp, $tv, $tp, $item, $total, $size, $mod, $fid, $serial, $rank, $batch, $opt, $err, $t, $t)
            """,
            ("$k", (int)job.Kind), ("$st", (int)job.State), ("$sv", VolumeOrNull(job.Source)), ("$sp", job.Source.Path),
            ("$tv", VolumeOrNull(job.Target)), ("$tp", job.Target.Path ?? ""), ("$item", job.ItemId), ("$total", job.TotalBytes),
            ("$size", job.SourceSize), ("$mod", job.SourceModifiedFt), ("$fid", unchecked((long)job.SourceFileId)),
            ("$serial", (long)job.SourceSerial), ("$rank", job.QueueRank), ("$batch", job.BatchId), ("$opt", job.Options),
            ("$err", job.Error), ("$t", now));
        conn.Exec("INSERT INTO job_step(job_id, seq, step, at_utc) VALUES($j, 1, $s, $t)", ("$j", id), ("$s", (int)JobStep.Queued), ("$t", now));
        return job with { Id = id, CreatedUtc = now, UpdatedUtc = now };
    }, durable: true);

    /// <summary>Writes the next step of a job. Flushed to disk before this returns: the step after it may only
    /// start once this one is known to be on the disk.</summary>
    public Task<JobStepRecord> AddJobStep(JobStepRecord step, JobState? newState = null) => db.Write(conn => {
        long now = Clock.NowUtc();
        int seq = (int)conn.Long("SELECT IFNULL(MAX(seq), 0) + 1 FROM job_step WHERE job_id=$j", ("$j", step.JobId));
        conn.Exec(
            """
            INSERT INTO job_step(job_id, seq, step, bytes_done, temp_name, placed_name, copy_volume_serial, copy_file_id, copy_size, copy_modified_ft, note, at_utc)
            VALUES($j, $q, $s, $b, $tn, $pn, $cs, $cf, $cz, $cm, $n, $t)
            """,
            ("$j", step.JobId), ("$q", seq), ("$s", (int)step.Step), ("$b", step.BytesDone), ("$tn", step.TempName), ("$pn", step.PlacedName),
            ("$cs", (long)step.CopyVolumeSerial), ("$cf", unchecked((long)step.CopyFileId)), ("$cz", step.CopySize),
            ("$cm", step.CopyModifiedFt), ("$n", step.Note), ("$t", now));
        if (newState != null)
            conn.Exec("UPDATE job SET state=$s, updated_utc=$t WHERE id=$j", ("$s", (int)newState.Value), ("$t", now), ("$j", step.JobId));
        else conn.Exec("UPDATE job SET updated_utc=$t WHERE id=$j", ("$t", now), ("$j", step.JobId));
        return step with { Seq = seq, AtUtc = now };
    }, durable: true);

    /// <summary>Jobs that are not finished, in queue order, each with its last step.</summary>
    public Task<List<(JobRecord Job, JobStepRecord Last)>> LoadOpenJobs() => db.Read(conn => conn.Rows(
        """
        SELECT j.id, j.kind, j.state, j.source_volume_id, j.source_path, j.target_volume_id, j.target_path, j.item_id, j.total_bytes,
            j.source_size, j.source_modified_ft, j.source_file_id, j.source_serial, j.queue_rank, j.batch_id, j.options, j.error,
            j.created_utc, j.updated_utc,
            s.seq, s.step, s.bytes_done, s.temp_name, s.placed_name, s.copy_volume_serial, s.copy_file_id, s.copy_size, s.copy_modified_ft, s.note, s.at_utc
        FROM job j JOIN job_step s ON s.job_id = j.id AND s.seq = (SELECT MAX(seq) FROM job_step WHERE job_id = j.id)
        WHERE j.state NOT IN ($done, $failed) ORDER BY j.queue_rank, j.id
        """, r => (
            new JobRecord {
                Id = r.GetInt64(0), Kind = (JobKind)r.GetInt32(1), State = (JobState)r.GetInt32(2),
                Source = new StoredPath(r.NullLong(3) ?? StoredPath.NoVolume, r.GetString(4)),
                Target = new StoredPath(r.NullLong(5) ?? StoredPath.NoVolume, r.GetString(6)),
                ItemId = r.GetInt64(7), TotalBytes = r.GetInt64(8), SourceSize = r.GetInt64(9), SourceModifiedFt = r.GetInt64(10),
                SourceFileId = unchecked((ulong)r.GetInt64(11)), SourceSerial = unchecked((uint)r.GetInt64(12)), QueueRank = r.GetDouble(13),
                BatchId = r.GetInt64(14), Options = r.GetString(15), Error = r.GetString(16), CreatedUtc = r.GetInt64(17), UpdatedUtc = r.GetInt64(18),
            },
            new JobStepRecord {
                JobId = r.GetInt64(0), Seq = r.GetInt32(19), Step = (JobStep)r.GetInt32(20), BytesDone = r.GetInt64(21),
                TempName = r.GetString(22), PlacedName = r.GetString(23), CopyVolumeSerial = unchecked((uint)r.GetInt64(24)),
                CopyFileId = unchecked((ulong)r.GetInt64(25)), CopySize = r.GetInt64(26), CopyModifiedFt = r.GetInt64(27),
                Note = r.GetString(28), AtUtc = r.GetInt64(29),
            }),
        ("$done", (int)JobState.Done), ("$failed", (int)JobState.Failed)));

    static object? VolumeOrNull(StoredPath place) => place.IsNetwork ? null : place.VolumeId;

    /// <summary>The format number of the file, for the tests.</summary>
    public Task<long> FormatNumber() => db.Read(conn => conn.Long("PRAGMA user_version"));

    // ----- the similar-photo collection -----

    /// <summary>Pairs of originals the person said are different photos (smaller record first).</summary>
    public Task<List<(long, long)>> LoadNotSame() => db.Read(conn => conn.Rows("SELECT item_a, item_b FROM not_same", r => (r.GetInt64(0), r.GetInt64(1))));

    public Task AddNotSame(IReadOnlyCollection<(long A, long B)> pairs) => db.Write(conn => {
        long now = Clock.NowUtc();
        foreach (var (a, b) in pairs) {
            if (a == b || a == 0 || b == 0) continue;
            conn.Exec("INSERT OR IGNORE INTO not_same(item_a, item_b, decided_utc) VALUES($a, $b, $t)", ("$a", Math.Min(a, b)), ("$b", Math.Max(a, b)), ("$t", now));
        }
    }, durable: true);

    /// <summary>What <see cref="HandOver"/> moved, so that it can be put back exactly: the covers, the tags the other one did not
    /// have yet, the rows of what was made from the original, and the rows of what came over from the old app.</summary>
    public sealed record Handed(List<long> Covers, List<string> NewTags, List<long> Made, List<long> Old);

    /// <summary>Was anything made from this original, or did anything of the old app come over for it?</summary>
    public Task<bool> HasMadeOrOld(long itemId) => db.Read(conn =>
        conn.Long("SELECT EXISTS(SELECT 1 FROM made WHERE source_item_id=$i) OR EXISTS(SELECT 1 FROM old_cover WHERE item_id=$i)", ("$i", itemId)) > 0);

    /// <summary>
    /// The covers and tags of one original become another's, with what was made from it (an exact copy is about to go to the
    /// Recycle Bin and the one that stays takes them). Returns what was moved, so it can be put back if the copy can't go after
    /// all. The one that stays may itself have been made from the one that goes: that row stays as it is (no file is made from itself).
    /// </summary>
    /// <param name="withCovers">False: its covers stay with its record (it has none to show, or they go to the cover bin).</param>
    public Task<Handed> HandOver(long fromItem, long toItem, bool withCovers = true) => db.Write(conn => {
        var covers = withCovers ? conn.Rows("SELECT id FROM cover WHERE item_id=$f", r => r.GetInt64(0), ("$f", fromItem)) : [];
        var tags = conn.Rows("SELECT t.name FROM item_tag x JOIN tag t ON t.id=x.tag_id WHERE x.item_id=$f AND x.tag_id NOT IN (SELECT tag_id FROM item_tag WHERE item_id=$t)",
            r => r.GetString(0), ("$f", fromItem), ("$t", toItem));
        var made = conn.Rows("SELECT id FROM made WHERE source_item_id=$f AND (item_id IS NULL OR item_id<>$t)", r => r.GetInt64(0), ("$f", fromItem), ("$t", toItem));
        // (A row of the old app stays with the cover it is of, where that stays.)
        var old = conn.Rows("SELECT id FROM old_cover WHERE item_id=$f" + (withCovers ? "" : " AND (cover_id IS NULL OR cover_id NOT IN (SELECT id FROM cover WHERE item_id=$f))"),
            r => r.GetInt64(0), ("$f", fromItem));
        if (withCovers) conn.Exec("UPDATE cover SET item_id=$t WHERE item_id=$f", ("$t", toItem), ("$f", fromItem));
        conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) SELECT $t, tag_id FROM item_tag WHERE item_id=$f", ("$t", toItem), ("$f", fromItem));
        foreach (long id in made) conn.Exec("UPDATE made SET source_item_id=$t WHERE id=$i", ("$t", toItem), ("$i", id));
        foreach (long id in old) conn.Exec("UPDATE old_cover SET item_id=$t WHERE id=$i", ("$t", toItem), ("$i", id));
        return new Handed(covers, tags, made, old);
    }, durable: true);

    /// <summary>Undoes <see cref="HandOver"/>: the covers, what was made from it and what came over go back, and the tags the
    /// other one got are taken off it.</summary>
    public Task HandBack(long fromItem, long toItem, Handed handed) => db.Write(conn => {
        foreach (long cover in handed.Covers) conn.Exec("UPDATE cover SET item_id=$f WHERE id=$c AND item_id=$t", ("$f", fromItem), ("$c", cover), ("$t", toItem));
        foreach (string tag in handed.NewTags)
            conn.Exec("DELETE FROM item_tag WHERE item_id=$t AND tag_id=(SELECT id FROM tag WHERE name=$n)", ("$t", toItem), ("$n", tag));
        foreach (long id in handed.Made) conn.Exec("UPDATE made SET source_item_id=$f WHERE id=$i AND source_item_id=$t", ("$f", fromItem), ("$i", id), ("$t", toItem));
        foreach (long id in handed.Old) conn.Exec("UPDATE old_cover SET item_id=$f WHERE id=$i AND item_id=$t", ("$f", fromItem), ("$i", id), ("$t", toItem));
    }, durable: true);

    public static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
