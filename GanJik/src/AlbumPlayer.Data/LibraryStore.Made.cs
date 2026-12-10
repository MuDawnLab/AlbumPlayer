using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

// What was made from which original (format 4). Only rows of "made" are written here: no record of an original, no
// cover and no tag is changed by any of it, and no file is ever touched.
public sealed partial class LibraryStore {
    const string MadeColumns = "SELECT id, item_id, source_item_id, kind, how, scene_ms, end_ms, recipe, detached_utc, created_utc FROM made";

    static MadeRecord ReadMade(SqliteDataReader r) => new() {
        Id = r.GetInt64(0), ItemId = r.NullLong(1) ?? 0, SourceItemId = r.NullLong(2) ?? 0, Kind = (MadeKind)r.GetInt32(3), How = (MadeHow)r.GetInt32(4),
        SceneMs = r.NullDouble(5), EndMs = r.NullDouble(6), Recipe = r.GetString(7), DetachedUtc = r.GetInt64(8), CreatedUtc = r.GetInt64(9),
    };

    public Task<List<MadeRecord>> LoadMade() => db.Read(conn => conn.Rows(MadeColumns + " ORDER BY id", ReadMade));

    static MadeRecord InsertMade(SqliteConnection conn, MadeRecord made) {
        long now = made.CreatedUtc != 0 ? made.CreatedUtc : Clock.NowUtc();
        long id = conn.Insert(
            "INSERT INTO made(item_id, source_item_id, kind, how, scene_ms, end_ms, recipe, detached_utc, created_utc) VALUES($i, $s, $k, $h, $scene, $end, $r, $d, $t)",
            ("$i", made.ItemId != 0 ? made.ItemId : null), ("$s", made.SourceItemId != 0 ? made.SourceItemId : null), ("$k", (int)made.Kind), ("$h", (int)made.How),
            ("$scene", made.SceneMs), ("$end", made.EndMs), ("$r", made.Recipe), ("$d", made.DetachedUtc), ("$t", now));
        return made with { Id = id, CreatedUtc = now };
    }

    /// <summary>
    /// Notes that a file was made from an original. A file that has a row already keeps it as it is (it comes back, with
    /// Added false): what was written when it was made, or that the person took it off its original, is not written over
    /// by a later guess. A file is never tied to itself.
    /// </summary>
    /// <param name="justMade">The file was written this very moment: a row an older file of its name left (that file is
    /// gone) says what this one is from now on.</param>
    public Task<(MadeRecord Made, bool Added)> AddMade(MadeRecord made, bool justMade = false) => db.Write(conn => AddMade(conn, made, justMade), durable: true);

    static (MadeRecord Made, bool Added) AddMade(SqliteConnection conn, MadeRecord made, bool justMade) {
        if (made.ItemId != 0) {
            if (made.ItemId == made.SourceItemId) throw new ArgumentException("A file is not made from itself.");
            var have = conn.Rows(MadeColumns + " WHERE item_id=$i", ReadMade, ("$i", made.ItemId));
            if (have.Count > 0 && !justMade) return (have[0], false);
            if (have.Count > 0) {
                long now = made.CreatedUtc != 0 ? made.CreatedUtc : Clock.NowUtc();
                conn.Exec("UPDATE made SET source_item_id=$s, kind=$k, how=$h, scene_ms=$scene, end_ms=$end, recipe=$r, detached_utc=0, created_utc=$t WHERE id=$id",
                    ("$s", made.SourceItemId != 0 ? made.SourceItemId : null), ("$k", (int)made.Kind), ("$h", (int)made.How), ("$scene", made.SceneMs), ("$end", made.EndMs),
                    ("$r", made.Recipe), ("$t", now), ("$id", have[0].Id));
                return (made with { Id = have[0].Id, DetachedUtc = 0, CreatedUtc = now }, false);
            }
        }
        return (InsertMade(conn, made), true);
    }

    /// <summary>One file found to have been made from another, by its name and place: the two as the folder lists know them.</summary>
    public sealed record FoundMade(ItemRecord File, ItemRecord Original, MadeRecord Made);

    /// <summary>
    /// Ties files that were made before the records knew of such files, many at once in one transaction. Each of the two
    /// files gets a record if it has none (a record that is there is left exactly as it is). A file that has a row
    /// already, or whose place holds a record waiting for a file in the Recycle Bin or that of another file (OriginalRules.MayBeSame),
    /// is skipped. Comes back: the records of the files involved and the rows added.
    /// </summary>
    public Task<(List<ItemRecord> Items, List<MadeRecord> Rows)> AddFoundMade(IReadOnlyList<FoundMade> found) => db.Write(conn => {
        var items = new Dictionary<long, ItemRecord>();
        var rows = new List<MadeRecord>();
        foreach (var one in found) {
            if (Waiting(conn, one.File.Place) || Waiting(conn, one.Original.Place)) continue;
            // (An older file's record at one of the two places: nothing is tied to it for the name alone.)
            if (Others(conn, one.File) || Others(conn, one.Original)) continue;
            var original = EnsureItem(conn, one.Original);
            var file = EnsureItem(conn, one.File);
            if (file.Id == original.Id) continue;
            // (The smaller copy of a moving picture goes with what the moving picture was made from.)
            long source = original.Id;
            double? scene = one.Made.SceneMs, end = one.Made.EndMs;
            if (one.Made.How == MadeHow.Shrunk || one.Made.Kind == MadeKind.Moving && scene == null) {
                var parent = conn.Rows(MadeColumns + " WHERE item_id=$i AND detached_utc=0 AND source_item_id IS NOT NULL", ReadMade, ("$i", original.Id)).FirstOrDefault();
                if (parent != null && parent.SourceItemId != file.Id) { source = parent.SourceItemId; scene = parent.SceneMs; end = parent.EndMs; }
            }
            var (row, added) = AddMade(conn, one.Made with { ItemId = file.Id, SourceItemId = source, SceneMs = scene, EndMs = end }, justMade: false);
            items[original.Id] = original;
            items[file.Id] = file;
            if (added) rows.Add(row);
        }
        return (items.Values.ToList(), rows);
    }, durable: true);

    static bool Others(SqliteConnection conn, ItemRecord file) =>
        ItemAt(conn, file.Place) is { } there && (!file.CaseExact || string.Equals(there.Place.Path, file.Place.Path, StringComparison.Ordinal))
        && !OriginalRules.MayBeSame(there, file.Size, file.ModifiedFt, file.CreatedFt, file.FileId);

    static bool Waiting(SqliteConnection conn, StoredPath place) =>
        conn.Long("SELECT COUNT(*) FROM item WHERE IFNULL(volume_id, 0)=$v AND path=$p AND recycled_utc<>0", ("$v", place.VolumeId), ("$p", place.Path)) > 0;

    /// <summary>Takes a made file off its original (a time), or ties it again (0). Only the tie: both files stay as they are.</summary>
    public Task<MadeRecord?> SetMadeDetached(long id, long detachedUtc) => db.Write(conn => {
        if (conn.Exec("UPDATE made SET detached_utc=$d WHERE id=$id", ("$d", detachedUtc), ("$id", id)) == 0) return null;
        return conn.Rows(MadeColumns + " WHERE id=$id", ReadMade, ("$id", id)).FirstOrDefault();
    }, durable: true);

    // A restore takes the ties of the backup along, between the records the two originals have here. One that is here
    // already (the made file has a row) is left as it is.
    static int RestoreMade(SqliteConnection conn, SqliteConnection from, IReadOnlyDictionary<long, long> itemIds) {
        int added = 0;
        foreach (var made in from.Rows(MadeColumns + " ORDER BY id", ReadMade)) {
            if (made.ItemId == 0 || !itemIds.TryGetValue(made.ItemId, out long item)) continue;
            long source = made.SourceItemId != 0 && itemIds.TryGetValue(made.SourceItemId, out long s) ? s : 0;
            if (item == source || conn.Long("SELECT COUNT(*) FROM made WHERE item_id=$i", ("$i", item)) > 0) continue;
            InsertMade(conn, made with { Id = 0, ItemId = item, SourceItemId = source });
            added++;
        }
        return added;
    }
}
