using System.Globalization;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

public enum OldCoverState {
    /// <summary>Its picture was made from the cover's own file (or there is no such file any more).</summary>
    Whole = 1,
    /// <summary>Its picture was made from the small one in the record for now: the cover's own file is on a drive that was
    /// not there (or was asleep).</summary>
    Small = 2,
}

/// <summary>Its few seconds: <see cref="Again"/>, to be made once more, from the part its GIF moved in there (a build
/// before that one leaves such a row alone).</summary>
public enum OldClip { None = 0, Wanted = 1, Done = 2, GivenUp = 3, Again = 4 }

/// <summary>A cover of the old app that was brought over: which one it was there, and which thumbnail it became here.</summary>
public sealed record OldCoverRow {
    public long Id { get; init; }
    /// <summary>The folder of its record in the old app, and the name of its small picture there ("grid-….jpg"; the old
    /// app's faces.txt names the same).</summary>
    public required string Folder { get; init; }
    public required string Revision { get; init; }
    public long MadeTicks { get; init; }
    public long ItemId { get; init; }
    /// <summary>0: the person took the thumbnail away for good.</summary>
    public long CoverId { get; init; }
    public OldCoverState State { get; init; } = OldCoverState.Whole;
    public OldClip Clip { get; init; }
    public bool Tied { get; init; }
    public string CoverFile { get; init; } = "";
    public string MotionFile { get; init; } = "";
    public string Xml { get; init; } = "";
}

/// <summary>One cover about to come in. Its picture is in place already, in the folder of the number it gets.</summary>
/// <param name="Item">The original, as it would be recorded when it has no record yet.</param>
/// <param name="Cover">The thumbnail, with the number reserved for it.</param>
public sealed record OldCoverToAdd(ItemRecord Item, CoverRecord Cover, OldCoverRow Row);

/// <summary>Tags about to come in.</summary>
/// <param name="Item">The original, as it would be recorded when it has no record yet (its number, when it is known already).</param>
/// <param name="Source">Which file that was in the old app.</param>
public sealed record OldTagsToAdd(ItemRecord Item, string Source, IReadOnlyList<string> Tags);

/// <summary>What is remembered of earlier times things were brought over.</summary>
/// <param name="TagItems">A file of the old app that had tags → the record its tags were put on here.</param>
public sealed record OldAppKnown(List<OldCoverRow> Covers, HashSet<string> Folders, string State, string Waiting, Dictionary<string, long> TagItems) {
    /// <summary>Was the button ever pressed in this library?</summary>
    public bool Ran => State.Length > 0;
}

// What was brought over from the old app (format 5). Only added to: no row of a thumbnail, a tag, a folder or an original
// that was here is changed by any of it, except a thumbnail that came in with a small picture and gets its whole one.
public sealed partial class LibraryStore {
    const string OldState = "old_app", OldWaiting = "old_app_waiting", OldReserved = "old_app_reserved";

    /// <summary>"" (never), "running" (it was cut short: it goes on by itself), "stopped" (by the person), "done".</summary>
    public Task SetOldAppState(string state, string? waiting = null) => db.Write(conn => {
        SetMeta(conn, OldState, state);
        if (waiting != null) SetMeta(conn, OldWaiting, waiting);
    }, durable: true);

    static void SetMeta(SqliteConnection conn, string key, string value) =>
        conn.Exec("INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    static string Meta(SqliteConnection conn, string key) => conn.Text("SELECT value FROM meta WHERE key=$k", ("$k", key)) ?? "";

    const string OldColumns = "SELECT id, folder, revision, made_ticks, item_id, cover_id, state, clip, tied, cover_file, motion_file FROM old_cover";
    static OldCoverRow ReadOld(SqliteDataReader r) => new() {
        Id = r.GetInt64(0), Folder = r.GetString(1), Revision = r.GetString(2), MadeTicks = r.GetInt64(3), ItemId = r.NullLong(4) ?? 0, CoverId = r.NullLong(5) ?? 0,
        State = (OldCoverState)r.GetInt32(6), Clip = (OldClip)r.GetInt32(7), Tied = r.GetInt64(8) != 0, CoverFile = r.GetString(9), MotionFile = r.GetString(10),
    };

    public Task<OldAppKnown> LoadOldApp() => db.Read(conn => new OldAppKnown(conn.Rows(OldColumns + " ORDER BY id", ReadOld),
        new HashSet<string>(conn.Rows("SELECT source FROM old_folder", r => r.GetString(0)), StringComparer.OrdinalIgnoreCase), Meta(conn, OldState), Meta(conn, OldWaiting),
        OldTagItems(conn)));

    static Dictionary<string, long> OldTagItems(SqliteConnection conn) {
        var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (source, item) in conn.Rows("SELECT source, item_id FROM old_tag WHERE source<>''", r => (r.GetString(0), r.GetInt64(1)))) found[source] = item;
        return found;
    }

    // Imported originals can be renamed, and the imported thumbnail or tag can be removed here.
    // Keep the source identities, including tombstones, without scheduling another import or reopening old paths.
    static void RestoreImportHistory(SqliteConnection conn, SqliteConnection from, Dictionary<long, long> volumes,
        Dictionary<long, long> items, Dictionary<long, long> covers) {
        var seen = conn.Rows(OldColumns, ReadOld).Select(c => (c.Folder, c.Revision, c.MadeTicks)).ToHashSet();
        foreach (var row in from.Rows(OldColumns + " ORDER BY id", ReadOld)) {
            if (!seen.Add((row.Folder, row.Revision, row.MadeTicks))) continue;
            long item = items.GetValueOrDefault(row.ItemId);
            long cover = covers.GetValueOrDefault(row.CoverId);
            if (row.ItemId != 0 && item == 0 || row.CoverId != 0 && cover == 0) continue;
            conn.Exec("INSERT INTO old_cover(folder,revision,made_ticks,item_id,cover_id,tied,brought_utc) VALUES($f,$r,$t,NULLIF($i,0),NULLIF($c,0),1,$u)",
                ("$f", row.Folder), ("$r", row.Revision), ("$t", row.MadeTicks), ("$i", item), ("$c", cover), ("$u", Clock.NowUtc()));
        }
        foreach (var (id, name, source) in from.Rows("SELECT item_id,tag,source FROM old_tag", r => (r.GetInt64(0), r.GetString(1), r.GetString(2))))
            if (items.TryGetValue(id, out long item))
                conn.Exec("INSERT OR IGNORE INTO old_tag(item_id,tag,source) VALUES($i,$t,$s)", ("$i", item), ("$t", name), ("$s", source));
        foreach (var row in from.Rows("SELECT source,volume_id,path,brought_utc FROM old_folder",
                r => (Source: r.GetString(0), Volume: r.NullLong(1), Path: r.GetString(2), Time: r.GetInt64(3)))) {
            long volume = volumes.GetValueOrDefault(row.Volume ?? 0);
            if (row.Volume != null && volume == 0) continue;
            conn.Exec("INSERT OR IGNORE INTO old_folder(source,volume_id,path,brought_utc) VALUES($s,NULLIF($v,0),$p,$u)",
                ("$s", row.Source), ("$v", volume), ("$p", row.Path), ("$u", row.Time));
        }
    }

    /// <summary>Just whether it ran before and how it ended, and the folders the old app had in its list (asked at every start:
    /// nothing else is read for somebody who never brought anything over).</summary>
    public Task<(string State, string Waiting, int Covers, List<(StoredPath Place, long Utc)> Folders)> LoadOldAppState() => db.Read(conn => {
        string state = Meta(conn, OldState);
        if (state.Length == 0) return ("", "", 0, new List<(StoredPath, long)>());
        return (state, Meta(conn, OldWaiting), (int)conn.Long("SELECT COUNT(*) FROM old_cover"),
            conn.Rows("SELECT volume_id, path, brought_utc FROM old_folder WHERE path<>''", r => (new StoredPath(r.NullLong(0) ?? StoredPath.NoVolume, r.GetString(1)), r.GetInt64(2))));
    });

    /// <summary>How much is here of what came over, in all the times it did (a thumbnail that was deleted here since is not counted).</summary>
    public Task<(int Covers, int Files, int Tags, int Folders)> CountOldApp() => db.Read(conn => (
        (int)conn.Long("SELECT COUNT(*) FROM old_cover WHERE cover_id IS NOT NULL"),
        (int)conn.Long("SELECT COUNT(*) FROM made WHERE how=$h AND detached_utc=0", ("$h", (int)MadeHow.OldApp)),
        (int)conn.Long("SELECT COUNT(DISTINCT tag) FROM old_tag"),
        (int)conn.Long("SELECT COUNT(*) FROM old_folder WHERE path<>''")));

    /// <summary>Numbers for this many thumbnails, never used before and never given out again: their pictures are put in
    /// place under them before their records are written. What is left over of an earlier reservation (the program ended in
    /// between) comes back too: folders of those numbers hold pictures no record knows.</summary>
    public Task<(long First, List<long> Leftover)> ReserveCoverNumbers(int count) => db.Write(conn => {
        var left = new List<long>();
        var before = Meta(conn, OldReserved).Split('+');
        if (before.Length == 2 && long.TryParse(before[0], NumberStyles.None, CultureInfo.InvariantCulture, out long from) && long.TryParse(before[1], NumberStyles.None, CultureInfo.InvariantCulture, out long many))
            for (long id = from; id < from + many && many <= 100000; id++)
                if (conn.Long("SELECT COUNT(*) FROM cover WHERE id=$i", ("$i", id)) == 0) left.Add(id);
        long last = Math.Max(conn.Long("SELECT IFNULL(MAX(id), 0) FROM cover"), conn.Long("SELECT IFNULL((SELECT seq FROM sqlite_sequence WHERE name='cover'), 0)"));
        if (conn.Exec("UPDATE sqlite_sequence SET seq=$s WHERE name='cover'", ("$s", last + count)) == 0)
            conn.Exec("INSERT INTO sqlite_sequence(name, seq) VALUES('cover', $s)", ("$s", last + count));
        SetMeta(conn, OldReserved, string.Create(CultureInfo.InvariantCulture, $"{last + 1}+{count}"));
        return (last + 1, left);
    }, durable: true);

    /// <summary>
    /// Covers of the old app come in, in one transaction: each original's record if it has none, the thumbnail under the
    /// number reserved for it, and the row that remembers it. Where the original has thumbnails made here, the new ones come
    /// after them (<see cref="CoverOrder.After"/>); the rows of those are not touched.
    /// </summary>
    public Task<(List<ItemRecord> Items, List<CoverRecord> Covers)> AddOldCovers(IReadOnlyList<OldCoverToAdd> covers) => db.Write(conn => {
        var items = new Dictionary<long, ItemRecord>();
        var added = new List<CoverRecord>(covers.Count);
        foreach (var one in covers) {
            var item = ItemForOld(conn, one.Item);
            items[item.Id] = item;
            bool madeHere = conn.Long("SELECT COUNT(*) FROM cover WHERE item_id=$i AND id NOT IN (SELECT cover_id FROM old_cover WHERE item_id=$i AND cover_id IS NOT NULL)", ("$i", item.Id)) > 0;
            var cover = one.Cover with { ItemId = item.Id };
            if (madeHere) cover = cover with { Rank = CoverOrder.After + 1 + conn.Long("SELECT COUNT(*) FROM old_cover WHERE item_id=$i", ("$i", item.Id)) };
            InsertCover(conn, cover);
            added.Add(cover);
            conn.Exec("INSERT INTO old_cover(folder, revision, made_ticks, item_id, cover_id, state, clip, tied, cover_file, motion_file, xml, brought_utc) VALUES($f, $r, $m, $i, $c, $s, $l, $t, $cf, $mf, $x, $u)",
                ("$f", one.Row.Folder), ("$r", one.Row.Revision), ("$m", one.Row.MadeTicks), ("$i", item.Id), ("$c", cover.Id), ("$s", (int)one.Row.State), ("$l", (int)one.Row.Clip),
                ("$t", one.Row.Tied ? 1 : 0), ("$cf", one.Row.CoverFile), ("$mf", one.Row.MotionFile), ("$x", one.Row.Xml), ("$u", Clock.NowUtc()));
        }
        conn.Exec("DELETE FROM meta WHERE key=$k", ("$k", OldReserved));
        return (items.Values.ToList(), added);
    }, durable: true);

    // The record of an original something of the old app belongs to. One whose file was sent to the Recycle Bin here, and
    // that is certainly that very file, is the one; a record that is there is left exactly as it is.
    static ItemRecord ItemForOld(SqliteConnection conn, ItemRecord item) {
        // (Known from before: wherever its file is by now.)
        if (item.Id != 0 && conn.Rows(ItemColumns + " WHERE id=$i", ReadItem, ("$i", item.Id)).FirstOrDefault() is { } had) return had;
        item = item with { Id = 0 };
        if (ItemAt(conn, item.Place) is { } there) return there;
        foreach (var waits in conn.Rows(ItemColumns + " WHERE IFNULL(volume_id, 0)=$v AND path=$p AND recycled_utc<>0 ORDER BY recycled_utc DESC", ReadItem, ("$v", item.Place.VolumeId), ("$p", item.Place.Path)))
            if (item.Size != 0 && waits.Size == item.Size && item.CreatedFt != 0 && waits.CreatedFt == item.CreatedFt) return waits;
        return EnsureItem(conn, item);
    }

    static void InsertCover(SqliteConnection conn, CoverRecord cover) => conn.Exec(
        """
        INSERT INTO cover(id, item_id, rank, scene_ms, width, height, crop_x, crop_y, crop_w, crop_h, rotation,
            brightness, contrast, saturation, temperature, sharpness, drawings, hidden, trashed_utc, outside_picture,
            has_clip, clip_ms, revision, upscale_choice, created_utc, updated_utc, spots, light, tones, clip_from_ms)
        VALUES($id, $item, $rank, $scene, $w, $h, $cx, $cy, $cw, $ch, $rot, $b, $c, $s, $t, $sh, $draw, $hidden, $trash, $outside,
            $clip, $clipms, $rev, $up, $created, $updated, $spots, $light, $tones, $clipfrom)
        """,
        ("$id", cover.Id), ("$item", cover.ItemId), ("$rank", cover.Rank), ("$scene", cover.SceneMs), ("$w", cover.Width), ("$h", cover.Height),
        ("$cx", cover.Crop.X), ("$cy", cover.Crop.Y), ("$cw", cover.Crop.Width), ("$ch", cover.Crop.Height), ("$rot", cover.Rotation),
        ("$b", cover.Adjust.Brightness), ("$c", cover.Adjust.Contrast), ("$s", cover.Adjust.Saturation),
        ("$t", cover.Adjust.Temperature), ("$sh", cover.Adjust.Sharpness), ("$draw", cover.Drawings.Text),
        ("$hidden", cover.Hidden ? 1 : 0), ("$trash", cover.TrashedUtc), ("$outside", cover.OutsidePicture),
        ("$clip", cover.HasClip ? 1 : 0), ("$clipms", cover.ClipMs), ("$rev", cover.Revision), ("$up", (int)cover.Upscale),
        ("$created", cover.CreatedUtc), ("$updated", cover.UpdatedUtc), ("$spots", cover.Spots.Text), ("$light", LightNumbers.Stored(cover.Adjust.Numbers)), ("$tones", cover.Adjust.MoreText()), ("$clipfrom", cover.ClipFromMs));

    /// <summary>
    /// Tags come in: each original's record if it has none, and the tags it does not have yet. A tag an original came with
    /// before is not put on again: the person may have taken it off here. Comes back: the originals, and what was added.
    /// </summary>
    public Task<(List<ItemRecord> Items, List<(long ItemId, string Tag)> Added)> AddOldTags(IReadOnlyList<OldTagsToAdd> tagged) => db.Write(conn => {
        var items = new Dictionary<long, ItemRecord>();
        var added = new List<(long, string)>();
        foreach (var (wanted, source, tags) in tagged) {
            var item = ItemForOld(conn, wanted);
            items[item.Id] = item;
            foreach (string tag in tags) {
                if (conn.Exec("INSERT OR IGNORE INTO old_tag(item_id, tag, source) VALUES($i, $t, $s)", ("$i", item.Id), ("$t", tag), ("$s", source)) == 0) continue;
                if (conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) VALUES($i, $t)", ("$i", item.Id), ("$t", TagId(conn, tag, make: true))) > 0) added.Add((item.Id, tag));
            }
        }
        return (items.Values.ToList(), added);
    }, durable: true);

    /// <summary>A folder the old app had in its list came in (or was here already): it does not come in a second time.</summary>
    public Task NoteOldFolder(string source, StoredPath place) => db.Write(conn =>
        conn.Exec("INSERT OR IGNORE INTO old_folder(source, volume_id, path, brought_utc) VALUES($s, $v, $p, $t)",
            ("$s", source), ("$v", VolumeOrNull(place)), ("$p", place.Path), ("$t", Clock.NowUtc())), durable: true);

    public Task MarkOldCovers(IReadOnlyCollection<long> coverIds, OldClip? clip = null, bool? tied = null, OldCoverState? state = null) => db.Write(conn => {
        foreach (long id in coverIds) {
            if (clip != null) conn.Exec("UPDATE old_cover SET clip=$c WHERE cover_id=$i", ("$c", (int)clip.Value), ("$i", id));
            if (tied != null) conn.Exec("UPDATE old_cover SET tied=$t WHERE cover_id=$i", ("$t", tied.Value ? 1 : 0), ("$i", id));
            if (state != null) conn.Exec("UPDATE old_cover SET state=$s WHERE cover_id=$i", ("$s", (int)state.Value), ("$i", id));
        }
    });

    /// <summary>The same for rows whose thumbnail is gone by now (their files are tied, or not to be asked about again).</summary>
    public Task MarkOldRowsTied(IReadOnlyCollection<long> rowIds) => db.Write(conn => {
        foreach (long id in rowIds) conn.Exec("UPDATE old_cover SET tied=1 WHERE id=$i", ("$i", id));
    });

    /// <summary>
    /// A thumbnail that came in with a small picture has its whole one now (its file is in place under the new revision):
    /// written only while the thumbnail is still the one that came in, untouched by the person.
    /// </summary>
    public Task<CoverRecord?> WholeOldCover(CoverRecord cover, int fromRevision) => db.Write(conn => {
        if (conn.Exec("UPDATE cover SET width=$w, height=$h, revision=$r, updated_utc=$t WHERE id=$i AND revision=$from",
                ("$w", cover.Width), ("$h", cover.Height), ("$r", cover.Revision), ("$t", Clock.NowUtc()), ("$i", cover.Id), ("$from", fromRevision)) == 0) return null;
        conn.Exec("UPDATE old_cover SET state=$s WHERE cover_id=$i", ("$s", (int)OldCoverState.Whole), ("$i", cover.Id));
        return (CoverRecord?)cover;
    }, durable: true);

    // ----- the part a GIF cover moved in -----

    const string OldGifParts = "old_gif_parts";

    /// <summary>The thumbnails that came in before the part a GIF cover moved in was taken over were looked at once.</summary>
    public Task<bool> OldGifPartsLooked() => db.Read(conn => Meta(conn, OldGifParts) == "1");

    public Task NoteOldGifPartsLooked() => db.Write(conn => SetMeta(conn, OldGifParts, "1"), durable: true);

    /// <summary>The rows of GIF covers that are still thumbnails here and whose record says something of the GIF's part, with that
    /// record's text and what their few seconds are.</summary>
    public Task<List<(long CoverId, OldClip Clip, string Xml)>> LoadOldGifRows() => db.Read(conn => conn.Rows(
        "SELECT cover_id, clip, xml FROM old_cover WHERE cover_id IS NOT NULL AND motion_file<>'' AND instr(xml, 'motionSettings')>0 ORDER BY id",
        r => (r.GetInt64(0), (OldClip)r.GetInt32(1), r.GetString(2))));

    /// <summary>
    /// A thumbnail that came in before gets the part its GIF moved in, as a chosen part: written only while the thumbnail
    /// is exactly as it was looked at (the same revision, no part chosen, its few seconds as they were, not in the recycle
    /// bin), and its few seconds are to be made once more. Nothing else of it changes, not even when it was changed. True
    /// when it was written.
    /// </summary>
    public Task<bool> GiveOldGifPart(long coverId, int revision, bool hadClip, int hadClipMs, double fromMs, int lengthMs) => db.Write(conn => {
        if (conn.Exec("UPDATE cover SET clip_from_ms=$f, clip_ms=$ms WHERE id=$i AND revision=$r AND clip_from_ms IS NULL AND has_clip=$h AND clip_ms=$had AND trashed_utc=0",
                ("$f", fromMs), ("$ms", lengthMs), ("$i", coverId), ("$r", revision), ("$h", hadClip ? 1 : 0), ("$had", hadClipMs)) == 0) return false;
        conn.Exec("UPDATE old_cover SET clip=$c WHERE cover_id=$i", ("$c", (int)OldClip.Again), ("$i", coverId));
        return true;
    }, durable: true);

    /// <summary>The thumbnail of which cover of the old app this is (its record's folder there and its picture's name), or null.</summary>
    public Task<OldCoverRow?> OldCoverOf(long coverId) => db.Read(conn => conn.Rows(OldColumns + " WHERE cover_id=$c", ReadOld, ("$c", coverId)).FirstOrDefault());
}
