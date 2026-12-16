using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>What to do with the records of one file once it is at its new place. It is done in the same
/// transaction as the journal step that says so: there is no moment in which the file has moved and its covers
/// still point at the old place with nothing written down about it.</summary>
public sealed record RecordsFix {
    public enum What {
        /// <summary>Only the journal step is written (a copy: copies take no covers or tags along).</summary>
        Nothing,
        /// <summary>The record of the file at <see cref="From"/> now belongs to <see cref="To"/>.</summary>
        Follow,
        /// <summary>The file at <see cref="From"/> was sent to the Recycle Bin: its record is kept, with its covers and
        /// tags, and waits for it to come back (<see cref="LibraryStore.BringBack"/>).</summary>
        Recycled,
    }
    public required long JobId { get; init; }
    public What Do { get; init; }
    public StoredPath From { get; init; }
    public StoredPath To { get; init; }
    /// <summary>What the file looks like at its new place (what it looked like when it went to the Recycle Bin); null
    /// keeps what was known.</summary>
    public FileFacts? Facts { get; init; }
    /// <summary>A file that was at <see cref="To"/> went to the Recycle Bin: its record is kept the same way.</summary>
    public bool Replaced { get; init; }
    public required JobStepRecord Step { get; init; }
    public JobState? NewState { get; init; }
}

public sealed record RecordsFixed {
    public required long JobId { get; init; }
    /// <summary>The record as it is now, when one followed the file.</summary>
    public ItemRecord? Moved { get; init; }
    /// <summary>The records of files that went to the Recycle Bin (sent there, or replaced), as they are now: kept, and
    /// waiting. No record and no cover is ever deleted here.</summary>
    public IReadOnlyList<ItemRecord> Recycled { get; init; } = [];
    /// <summary>The file that went, when it is at another place now (whether it has a record or not).</summary>
    public FileWent? Went { get; init; }
    /// <summary>The record of another file, with a thumbnail or a tag, is at the new place and may not be thrown away.
    /// Nothing was written, not even the step.</summary>
    public bool Busy { get; init; }
}

/// <param name="Aside">Records that were at the new place, held neither a thumbnail nor a tag, and gave way.</param>
public sealed record FolderRecordsMoved(int Items, int ShelfFolders, bool Busy, IReadOnlyList<ItemRecord>? Aside = null);

/// <summary>What a restore added. <see cref="NewCoverIds"/>: the number each added cover had in the backup and the
/// number it has here (its files are the caller's to copy from the backup's folder to this one).</summary>
public sealed record RestoreReport(int Volumes, int ShelfFolders, int Items, int Covers, int Tags, IReadOnlyDictionary<long, long> NewCoverIds) {
    public IReadOnlyDictionary<long, long> VolumeIds { get; init; } = new Dictionary<long, long>();
    public IReadOnlyDictionary<long, long> ItemIds { get; init; } = new Dictionary<long, long>();
    /// <summary>Covers of the backup that were here already, at the same revision: their number in the backup and here.</summary>
    public IReadOnlyDictionary<long, long> KnownCoverIds { get; init; } = new Dictionary<long, long>();
    public int Made { get; init; }
    public int NotSame { get; init; }
    public int Viewed { get; init; }
    public int Resume { get; init; }
    public int AudioSync { get; init; }
    public int TogetherSets { get; init; }
    public bool SettingsOverwritten { get; init; }
}

public sealed partial class LibraryStore {
    // ----- the file-work journal: more than one row at a time, and records fixed together with a step -----

    const string JobSelect =
        """
        SELECT j.id, j.kind, j.state, j.source_volume_id, j.source_path, j.target_volume_id, j.target_path, j.item_id, j.total_bytes,
            j.source_size, j.source_modified_ft, j.source_file_id, j.source_serial, j.queue_rank, j.batch_id, j.options, j.error,
            j.created_utc, j.updated_utc,
            s.seq, s.step, s.bytes_done, s.temp_name, s.placed_name, s.copy_volume_serial, s.copy_file_id, s.copy_size, s.copy_modified_ft, s.note, s.at_utc
        FROM job j JOIN job_step s ON s.job_id = j.id AND s.seq = (SELECT MAX(seq) FROM job_step WHERE job_id = j.id)
        """;

    static (JobRecord Job, JobStepRecord Last) ReadJob(SqliteDataReader r) => (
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
        });

    /// <summary>Every job that has not ended (waiting, running, paused, waiting for the person), in queue order.</summary>
    public Task<List<(JobRecord Job, JobStepRecord Last)>> LoadUnfinishedJobs() => db.Read(conn => conn.Rows(
        JobSelect + " WHERE j.state NOT IN ($done, $failed) ORDER BY j.queue_rank, j.batch_id, j.id", ReadJob,
        ("$done", (int)JobState.Done), ("$failed", (int)JobState.Failed)));

    /// <summary>Every job of one batch, ended or not, each with its last step.</summary>
    public Task<List<(JobRecord Job, JobStepRecord Last)>> LoadBatch(long batchId) => db.Read(conn => conn.Rows(
        JobSelect + " WHERE j.batch_id = $b ORDER BY j.id", ReadJob, ("$b", batchId)));

    /// <summary>Every step one job has written, in order (for the tests and for looking into a problem).</summary>
    public Task<List<JobStepRecord>> LoadSteps(long jobId) => db.Read(conn => conn.Rows(
        "SELECT seq, step, bytes_done, temp_name, placed_name, copy_volume_serial, copy_file_id, copy_size, copy_modified_ft, note, at_utc FROM job_step WHERE job_id=$j ORDER BY seq",
        r => new JobStepRecord {
            JobId = jobId, Seq = r.GetInt32(0), Step = (JobStep)r.GetInt32(1), BytesDone = r.GetInt64(2), TempName = r.GetString(3),
            PlacedName = r.GetString(4), CopyVolumeSerial = unchecked((uint)r.GetInt64(5)), CopyFileId = unchecked((ulong)r.GetInt64(6)),
            CopySize = r.GetInt64(7), CopyModifiedFt = r.GetInt64(8), Note = r.GetString(9), AtUtc = r.GetInt64(10),
        }, ("$j", jobId)));

    /// <summary>
    /// Puts jobs into the queue as one batch, in one transaction flushed to the disk: all of them are there after a
    /// restart, or none. They get one batch number (never used before, also not by batches already forgotten) and,
    /// unless they bring one, a place at the end of the queue.
    /// </summary>
    public Task<List<JobRecord>> AddJobs(IReadOnlyList<JobRecord> jobs) => db.Write(conn => {
        var added = new List<JobRecord>(jobs.Count);
        if (jobs.Count == 0) return added;
        long now = Clock.NowUtc();
        long last = long.TryParse(conn.Text("SELECT value FROM meta WHERE key='batch_seq'"), out long seq) ? seq : 0;
        long batch = Math.Max(last, conn.Long("SELECT IFNULL(MAX(batch_id), 0) FROM job")) + 1;
        conn.Exec("INSERT INTO meta(key, value) VALUES('batch_seq', $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$v", batch.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        double rank = conn.Rows("SELECT IFNULL(MAX(queue_rank), 0) + 1 FROM job", r => r.GetDouble(0))[0];
        foreach (var job in jobs) {
            double place = job.QueueRank != 0 ? job.QueueRank : rank;
            long id = conn.Insert(
                """
                INSERT INTO job(kind, state, source_volume_id, source_path, target_volume_id, target_path, item_id, total_bytes,
                    source_size, source_modified_ft, source_file_id, source_serial, queue_rank, batch_id, options, error, created_utc, updated_utc)
                VALUES($k, $st, $sv, $sp, $tv, $tp, $item, $total, $size, $mod, $fid, $serial, $rank, $batch, $opt, $err, $t, $t)
                """,
                ("$k", (int)job.Kind), ("$st", (int)job.State), ("$sv", VolumeOrNull(job.Source)), ("$sp", job.Source.Path),
                ("$tv", VolumeOrNull(job.Target)), ("$tp", job.Target.Path ?? ""), ("$item", job.ItemId), ("$total", job.TotalBytes),
                ("$size", job.SourceSize), ("$mod", job.SourceModifiedFt), ("$fid", unchecked((long)job.SourceFileId)),
                ("$serial", (long)job.SourceSerial), ("$rank", place), ("$batch", batch), ("$opt", job.Options),
                ("$err", job.Error), ("$t", now));
            conn.Exec("INSERT INTO job_step(job_id, seq, step, at_utc) VALUES($j, 1, $s, $t)", ("$j", id), ("$s", (int)JobStep.Queued), ("$t", now));
            added.Add(job with { Id = id, BatchId = batch, QueueRank = place, CreatedUtc = now, UpdatedUtc = now });
        }
        return added;
    }, durable: true);

    static JobStepRecord InsertStep(SqliteConnection conn, JobStepRecord step, JobState? newState, string? error, long now) {
        int seq = (int)conn.Long("SELECT IFNULL(MAX(seq), 0) + 1 FROM job_step WHERE job_id=$j", ("$j", step.JobId));
        conn.Exec(
            """
            INSERT INTO job_step(job_id, seq, step, bytes_done, temp_name, placed_name, copy_volume_serial, copy_file_id, copy_size, copy_modified_ft, note, at_utc)
            VALUES($j, $q, $s, $b, $tn, $pn, $cs, $cf, $cz, $cm, $n, $t)
            """,
            ("$j", step.JobId), ("$q", seq), ("$s", (int)step.Step), ("$b", step.BytesDone), ("$tn", step.TempName), ("$pn", step.PlacedName),
            ("$cs", (long)step.CopyVolumeSerial), ("$cf", unchecked((long)step.CopyFileId)), ("$cz", step.CopySize),
            ("$cm", step.CopyModifiedFt), ("$n", step.Note), ("$t", now));
        if (newState != null && error != null)
            conn.Exec("UPDATE job SET state=$s, error=$e, updated_utc=$t WHERE id=$j", ("$s", (int)newState.Value), ("$e", error), ("$t", now), ("$j", step.JobId));
        else if (newState != null)
            conn.Exec("UPDATE job SET state=$s, updated_utc=$t WHERE id=$j", ("$s", (int)newState.Value), ("$t", now), ("$j", step.JobId));
        else if (error != null)
            conn.Exec("UPDATE job SET error=$e, updated_utc=$t WHERE id=$j", ("$e", error), ("$t", now), ("$j", step.JobId));
        else conn.Exec("UPDATE job SET updated_utc=$t WHERE id=$j", ("$t", now), ("$j", step.JobId));
        return step with { Seq = seq, AtUtc = now };
    }

    /// <summary>
    /// Writes the next step of each of these jobs in one transaction. A step that the one after it relies on
    /// ("the copy is about to be put in place") is flushed to the disk before this returns; a step that can be
    /// worked out again from the files themselves after a power cut need not be.
    /// </summary>
    public Task<List<JobStepRecord>> StepJobs(IReadOnlyList<(JobStepRecord Step, JobState? State, string? Error)> steps, bool durable) => db.Write(conn => {
        long now = Clock.NowUtc();
        var written = new List<JobStepRecord>(steps.Count);
        foreach (var (step, state, error) in steps) written.Add(InsertStep(conn, step, state, error, now));
        return written;
    }, durable);

    public Task<JobStepRecord> StepJob(JobStepRecord step, JobState? state = null, string? error = null, bool durable = true) => db.Write(
        conn => InsertStep(conn, step, state, error, Clock.NowUtc()), durable);

    // The record at a place. In an ordinary folder that is the one record whatever the case of its name; a
    // record written for a case-sensitive folder belongs only to the file named exactly like it.
    static ItemRecord? ItemAt(SqliteConnection conn, StoredPath place) {
        if (place.IsEmpty) return null;
        var have = conn.Rows(ItemColumns + " WHERE IFNULL(volume_id, 0)=$v AND path=$p AND recycled_utc=0", ReadItem, ("$v", place.VolumeId), ("$p", place.Path));
        foreach (var one in have) if (string.Equals(one.Place.Path, place.Path, StringComparison.Ordinal)) return one;
        foreach (var one in have) if (!one.CaseExact) return one;
        return null;
    }

    // The file of a record went to the Recycle Bin. The record stays as it is, with its covers and tags; from here on it
    // waits for that file and keeps the place from no other. Written down with it: what the file looked like when it went,
    // which is how it is recognized when it comes back.
    static ItemRecord SetRecycled(SqliteConnection conn, ItemRecord item, FileFacts? facts, bool gaveWay = false) {
        long now = Clock.NowUtc();
        var went = item with { RecycledUtc = gaveWay ? -now : now, MissingSinceUtc = item.MissingSinceUtc != 0 ? item.MissingSinceUtc : now };
        if (facts is { } f) went = went with { Size = f.Size, ModifiedFt = f.ModifiedFt, CreatedFt = f.CreatedFt, FileId = f.FileId };
        conn.Exec("UPDATE item SET size=$s, modified_ft=$m, created_ft=$c, file_id=$f, missing_since_utc=$x, recycled_utc=$r WHERE id=$id",
            ("$s", went.Size), ("$m", went.ModifiedFt), ("$c", went.CreatedFt), ("$f", unchecked((long)went.FileId)), ("$x", went.MissingSinceUtc),
            ("$r", went.RecycledUtc), ("$id", item.Id));
        return went;
    }

    /// <summary>
    /// The program just made a file under the name of this record, whose own file is not there any more (the caller has made
    /// sure): the record gives its place up. It keeps its number, its time and what is known of its content, with its covers,
    /// its tags and what it is tied to, and waits for its own file. Null, and nothing changed, when it is not at that place.
    /// </summary>
    public Task<ItemRecord?> GiveWay(long itemId, StoredPath place) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id AND recycled_utc=0", ReadItem, ("$id", itemId)).FirstOrDefault();
        return item == null || !item.Place.Equals(place) ? null : SetRecycled(conn, item, null, gaveWay: true);
    }, durable: true);

    /// <summary>
    /// A folder went to the Recycle Bin whole: the records of every file inside it wait for their files, like the record of
    /// a file sent there by itself. The records as they are now come back.
    /// </summary>
    public Task<List<ItemRecord>> NoteFolderRecycled(StoredPath folder) => db.Write(conn => {
        var went = new List<ItemRecord>();
        // (A record nothing is known about could never be told to be back: it stays at its place, as it was.)
        foreach (var (id, _) in Under(conn, "item", folder, " AND recycled_utc=0 AND (size<>0 OR modified_ft<>0 OR file_id<>0)"))
            foreach (var item in conn.Rows(ItemColumns + " WHERE id=$id", ReadItem, ("$id", id))) went.Add(SetRecycled(conn, item, null));
        return went;
    }, durable: true);

    /// <summary>
    /// A file that had gone to the Recycle Bin is back (the caller has made sure it is that very file): its record is an
    /// ordinary one again, at the place the file is at now, with its covers and tags. Null, and nothing changed, when the
    /// record is not waiting any more, or another file's record is at that place.
    /// </summary>
    /// <param name="aside">The record at that place the caller has made sure is not this file's (its own file is gone from
    /// there): it waits for that one from now on, and comes back too.</param>
    public Task<(ItemRecord? Back, ItemRecord? Aside)> BringBack(long itemId, StoredPath at, FileFacts facts, long aside = 0) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id AND recycled_utc<>0", ReadItem, ("$id", itemId)).FirstOrDefault();
        var there = ItemAt(conn, at);
        if (item == null || there != null && there.Id != aside) return ((ItemRecord?)null, (ItemRecord?)null);
        var set = there == null ? null : SetRecycled(conn, there, null);
        return (MoveItem(conn, item, at, facts), set);
    }, durable: true);

    /// <summary>The record of the original at this place, or null.</summary>
    public Task<ItemRecord?> ItemAt(StoredPath place) => db.Read(conn => ItemAt(conn, place));

    // Does a record hold anything of the person's: a thumbnail (also a hidden one and one in the thumbnail bin) or a tag?
    // One that holds neither (it is there only because something was made from its file, or it was made itself, or its
    // last tag was taken off) keeps its place from no other file: it gives way, and waits for its own file like the record
    // of a file in the Recycle Bin. Neither it nor what it is tied to is ever deleted for that.
    const string HoldsSomething = "(EXISTS(SELECT 1 FROM cover WHERE cover.item_id=item.id) OR EXISTS(SELECT 1 FROM item_tag WHERE item_tag.item_id=item.id))";
    static bool Holds(SqliteConnection conn, ItemRecord item) => conn.Long("SELECT COUNT(*) FROM item WHERE id=$i AND " + HoldsSomething, ("$i", item.Id)) > 0;

    /// <summary>The record at this place that keeps it from another file (it holds a thumbnail or a tag), or null.</summary>
    public Task<ItemRecord?> KeeperAt(StoredPath place) => db.Read(conn => ItemAt(conn, place) is { } there && Holds(conn, there) ? there : null);

    /// <summary>The same for several places at once (null where there is none).</summary>
    public Task<List<ItemRecord?>> KeepersAt(IReadOnlyList<StoredPath> places) => db.Read(conn => {
        var found = new List<ItemRecord?>(places.Count);
        foreach (var place in places) found.Add(ItemAt(conn, place) is { } there && Holds(conn, there) ? there : null);
        return found;
    });

    /// <summary>The same for several places at once (null where there is none).</summary>
    public Task<List<ItemRecord?>> ItemsAt(IReadOnlyList<StoredPath> places) => db.Read(conn => {
        var found = new List<ItemRecord?>(places.Count);
        foreach (var place in places) found.Add(ItemAt(conn, place));
        return found;
    });

    /// <summary>
    /// Fixes the records of files that have arrived, and writes each one's journal step, all in one transaction
    /// flushed to the disk. The answers come back in the order asked. A file whose new place holds the record of
    /// another file that may not be thrown away comes back "busy" with nothing written for it; a record there that holds
    /// neither a thumbnail nor a tag gives way.
    /// </summary>
    public Task<List<RecordsFixed>> FixRecords(IReadOnlyList<RecordsFix> fixes, VolumeTable? volumes = null, bool rename = false) => db.Write(conn => {
        long now = Clock.NowUtc();
        var done = new List<RecordsFixed>(fixes.Count);
        // Reserve the old rows in this transaction before assigning any of the new names.
        // A swap must not treat the second source as a previous owner of the first destination.
        var sources = new Dictionary<long, ItemRecord?>();
        var queued = new List<(long Job, StoredPath To)>();
        if (rename) foreach (var fix in fixes) {
            var item = ItemAt(conn, fix.From);
            if (item != null) {
                if (fix.Facts is { } facts && !OriginalRules.MayBeSame(item, facts.Size, facts.ModifiedFt, facts.CreatedFt, facts.FileId))
                    throw new IOException(FileTexts.DifferentFile.Now);
                conn.Exec("UPDATE item SET path=$temp WHERE id=$id", ("$temp", ":rename:" + item.Id), ("$id", item.Id));
            }
            sources.Add(fix.JobId, item);
            foreach (long id in conn.Rows("""
                SELECT j.id FROM job j WHERE IFNULL(j.source_volume_id,0)=$v AND j.source_path=$p
                  AND j.kind IN ($move,$copy) AND j.state NOT IN ($done,$failed)
                  AND (SELECT step FROM job_step WHERE job_id=j.id ORDER BY seq DESC LIMIT 1)=$queued
                """, r => r.GetInt64(0), ("$v", fix.From.VolumeId), ("$p", fix.From.Path),
                ("$move", (int)JobKind.Move), ("$copy", (int)JobKind.Copy), ("$done", (int)JobState.Done),
                ("$failed", (int)JobState.Failed), ("$queued", (int)JobStep.Queued))) queued.Add((id, fix.To));
        }
        foreach (var fix in fixes) {
            var recycled = new List<ItemRecord>();
            ItemRecord? moved = null;
            var source = rename ? sources[fix.JobId] : fix.Do == RecordsFix.What.Nothing ? null : ItemAt(conn, fix.From);
            var there = fix.To.IsEmpty ? null : ItemAt(conn, fix.To);
            if (there != null && source != null && there.Id == source.Id) there = null;
            if (there != null && !fix.Replaced && Holds(conn, there)) {
                if (rename) throw new IOException(FileTexts.OldRecordsLeft.Now);
                done.Add(new RecordsFixed { JobId = fix.JobId, Busy = true });
                continue;
            }
            // The cut original of a photo took the place of the old one: the record there is the same photo's, and stays with the
            // new file, its thumbnails moved onto it. (Whichever way the file got there, also after a restart: it is told by the
            // job.) A video made from the original that took its place: the same, its thumbnails' times moved onto it (and their
            // boxes, when only a box of it was kept).
            if (there != null && fix.Replaced && OptionsOf(conn, fix.JobId) is { } asked && (asked.Cropped != null || asked.Trimmed != null)) {
                moved = there;
                if (asked.Cropped is { } cut) moved = KeepCut(conn, moved, cut, fix.Facts, back: false);
                if (asked.Trimmed is { } trim) moved = KeepTrim(conn, moved, trim, fix.Facts);
                there = null;
                // (A new file that was already known at its own place, made where new files go and then put here, waits for its own
                // file from now on: it is this one now.)
                if (source != null) { recycled.Add(SetRecycled(conn, source, null)); source = null; }
            }
            if (there != null) recycled.Add(SetRecycled(conn, there, null));
            if (source != null && fix.Do == RecordsFix.What.Recycled) {
                // A stale row at this path must keep its own identity for a later restore.
                bool different = fix.Facts is { } seen && !OriginalRules.MayBeSame(source, seen.Size, seen.ModifiedFt, seen.CreatedFt, seen.FileId);
                recycled.Add(SetRecycled(conn, source, different ? null : fix.Facts, gaveWay: different));
            }
            else if (source != null) {
                moved = MoveItem(conn, source, fix.To, fix.Facts);
            }
            InsertStep(conn, fix.Step, fix.NewState, null, now);
            done.Add(new RecordsFixed { JobId = fix.JobId, Moved = moved, Recycled = recycled, Went = fix.Do == RecordsFix.What.Follow ? new FileWent(fix.From, fix.To, fix.Facts) : null });
        }
        foreach (var (id, to) in queued)
            conn.Exec("UPDATE job SET source_path=$p, updated_utc=$t WHERE id=$id", ("$p", to.Path), ("$t", now), ("$id", id));
        if (volumes != null) MovePlaylistEntries(conn, done, volumes);
        return done;
    }, durable: true);

    static JobOptions OptionsOf(SqliteConnection conn, long jobId) =>
        JobOptions.Parse(conn.Rows("SELECT options FROM job WHERE id=$id", r => r.GetString(0), ("$id", jobId)).FirstOrDefault());

    /// <summary>A thumbnail's times as they were before a video was replaced by a new file made from it, and as they are after: an undo
    /// puts back the first where the second is still there.</summary>
    public readonly record struct CoverTimes(long CoverId, double? SceneMs, double? ClipFromMs, double? NewSceneMs, double? NewClipFromMs);

    // The record of a video whose original was replaced by a new file made from it: what the file is now, its length, no content
    // signature until it is worked out again, and its thumbnails' scenes and moving parts moved to where they are in the new video
    // (VideoTrim.Map). Thumbnails made from a picture from outside are moved too: their time is still a moment of this video.
    static ItemRecord KeepTrim(SqliteConnection conn, ItemRecord item, VideoTrim trim, FileFacts? facts) {
        var now = item with { Signature = null, MissingSinceUtc = 0, DurationMs = item.DurationMs > 0 ? (long)Math.Round(trim.NewMs) : item.DurationMs };
        if (facts is { } f) now = now with { Size = f.Size, ModifiedFt = f.ModifiedFt, CreatedFt = f.CreatedFt, FileId = f.FileId };
        conn.Exec("UPDATE item SET size=$s, modified_ft=$m, created_ft=$c, file_id=$f, signature=NULL, duration_ms=$d, missing_since_utc=0 WHERE id=$id",
            ("$s", now.Size), ("$m", now.ModifiedFt), ("$c", now.CreatedFt), ("$f", unchecked((long)now.FileId)), ("$d", now.DurationMs), ("$id", item.Id));
        foreach (var c in TimesOf(conn, item.Id)) {
            double? scene = c.SceneMs is { } s ? trim.Map(s) : null, from = c.ClipFromMs is { } a ? trim.Map(a) : null;
            conn.Exec("UPDATE cover SET scene_ms=$s, clip_from_ms=$a WHERE id=$id", ("$s", (object?)scene ?? DBNull.Value), ("$a", (object?)from ?? DBNull.Value), ("$id", c.CoverId));
        }
        return now;
    }

    static List<CoverTimes> TimesOf(SqliteConnection conn, long itemId) =>
        conn.Rows("SELECT id, scene_ms, clip_from_ms FROM cover WHERE item_id=$i",
            r => new CoverTimes(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetDouble(1), r.IsDBNull(2) ? null : r.GetDouble(2), null, null), ("$i", itemId));

    /// <summary>The times of the thumbnails of one record as they are now (before a video is replaced, for its undo).</summary>
    public Task<List<CoverTimes>> CoverTimesOf(long itemId) => db.Read(conn => TimesOf(conn, itemId));

    /// <summary>
    /// A video that was replaced by a new file made from it is put back as it was (the old file is back from the Recycle Bin, at
    /// <paramref name="place"/>): its record, at <paramref name="from"/> (the new file's place, which is the same place unless the new
    /// file had another ending), takes the old file again with its length, and each thumbnail whose times are still those the new file
    /// gave it has its old times back. Null, and nothing changed, when the record is not there any more or another file's record that
    /// holds something is at the place.
    /// </summary>
    public Task<ItemRecord?> UntrimRecords(long itemId, StoredPath from, StoredPath place, FileFacts facts, long durationMs, IReadOnlyList<CoverTimes> before) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id AND recycled_utc=0", ReadItem, ("$id", itemId)).FirstOrDefault();
        if (item == null || !item.Place.Equals(from)) return null;
        if (!from.Equals(place) && ItemAt(conn, place) is { } there && there.Id != item.Id) {
            if (Holds(conn, there)) return null;
            SetRecycled(conn, there, null, gaveWay: true);
        }
        var now = MoveItem(conn, item, place, facts) with { Signature = null, DurationMs = item.DurationMs > 0 ? durationMs : item.DurationMs };
        conn.Exec("UPDATE item SET signature=NULL, duration_ms=$d WHERE id=$id", ("$d", now.DurationMs), ("$id", item.Id));
        var current = TimesOf(conn, item.Id).ToDictionary(c => c.CoverId);
        foreach (var b in before)
            if (current.TryGetValue(b.CoverId, out var c) && c.SceneMs == b.NewSceneMs && c.ClipFromMs == b.NewClipFromMs)
                conn.Exec("UPDATE cover SET scene_ms=$s, clip_from_ms=$a WHERE id=$id", ("$s", (object?)b.SceneMs ?? DBNull.Value), ("$a", (object?)b.ClipFromMs ?? DBNull.Value), ("$id", b.CoverId));
        return (ItemRecord?)now;
    }, durable: true);

    /// <summary>
    /// A video's original was replaced by a new file made from it whose ending is another (an MP4 made from an MKV): the new file is at
    /// <paramref name="to"/> beside it, the old one is in the Recycle Bin. The record of the old one goes to the new one, with its
    /// thumbnails' times moved (as <see cref="KeepTrim"/>) and their boxes (as <see cref="KeepCut"/>); a record at the new place that holds
    /// nothing gives way. Null, and nothing changed, when the record is not at <paramref name="from"/> or another file's record that holds
    /// something is at the new place.
    /// </summary>
    public Task<ItemRecord?> ReplaceMoveRecords(long itemId, StoredPath from, StoredPath to, PhotoCrop? crop, VideoTrim? trim, FileFacts facts) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id AND recycled_utc=0", ReadItem, ("$id", itemId)).FirstOrDefault();
        if (item == null || !item.Place.Equals(from)) return null;
        if (ItemAt(conn, to) is { } there && there.Id != item.Id) {
            if (Holds(conn, there)) return null;
            SetRecycled(conn, there, null, gaveWay: true);
        }
        var now = MoveItem(conn, item, to, facts);
        if (crop != null) now = KeepCut(conn, now, crop, facts, back: false);
        if (trim != null) now = KeepTrim(conn, now, trim, facts);
        return (ItemRecord?)now;
    }, durable: true);

    // The record of a photo whose original was cut in place (or put back as it was: back): what the file is now, its size in pixels,
    // no content signature until it is worked out again, and the cuts and spots of its thumbnails moved onto the new picture.
    // Thumbnails made from a picture from outside keep theirs: those cuts are of that picture. The thumbnails' own pictures are
    // not made again: they show what they showed.
    static ItemRecord KeepCut(SqliteConnection conn, ItemRecord item, PhotoCrop cut, FileFacts? facts, bool back) {
        (int fromW, int fromH, int toW, int toH) = back ? (cut.Width, cut.Height, cut.OldWidth, cut.OldHeight) : (cut.OldWidth, cut.OldHeight, cut.Width, cut.Height);
        // (Kept as the file lies, or upright: whichever the record has.)
        bool lying = item.Width == fromH && item.Height == fromW && fromW != fromH;
        int width = item.Width <= 0 ? 0 : lying ? toH : toW, height = item.Height <= 0 ? 0 : lying ? toW : toH;
        var now = item with { Width = width, Height = height, Signature = null, MissingSinceUtc = 0 };
        if (facts is { } f) now = now with { Size = f.Size, ModifiedFt = f.ModifiedFt, CreatedFt = f.CreatedFt, FileId = f.FileId };
        conn.Exec("UPDATE item SET size=$s, modified_ft=$m, created_ft=$c, file_id=$f, signature=NULL, width=$w, height=$h, missing_since_utc=0 WHERE id=$id",
            ("$s", now.Size), ("$m", now.ModifiedFt), ("$c", now.CreatedFt), ("$f", unchecked((long)now.FileId)), ("$w", width), ("$h", height), ("$id", item.Id));
        var covers = conn.Rows("SELECT id, crop_x, crop_y, crop_w, crop_h, spots FROM cover WHERE item_id=$i AND outside_picture=''",
            r => (Id: r.GetInt64(0), Crop: new CropFraction(r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4)), Spots: r.GetString(5)), ("$i", item.Id));
        foreach (var cover in covers) {
            var crop = cut.Move(cover.Crop, back);
            string spots = cover.Spots.Length == 0 ? "" : cut.Move(AdjustSpots.Parse(cover.Spots), back).Text;
            conn.Exec("UPDATE cover SET crop_x=$x, crop_y=$y, crop_w=$w, crop_h=$h, spots=$s WHERE id=$id",
                ("$x", crop.X), ("$y", crop.Y), ("$w", crop.Width), ("$h", crop.Height), ("$s", spots), ("$id", cover.Id));
        }
        return now;
    }

    /// <summary>
    /// A photo whose original was cut in place is put back as it was (the old file is back from the Recycle Bin, the cut one is in
    /// it): its record takes the old file again, and its thumbnails' cuts and spots go back onto the old picture. Null, and nothing
    /// changed, when the record is not at that place any more.
    /// </summary>
    public Task<ItemRecord?> UncutRecords(long itemId, StoredPath place, PhotoCrop cut, FileFacts facts) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id AND recycled_utc=0", ReadItem, ("$id", itemId)).FirstOrDefault();
        return item == null || !item.Place.Equals(place) ? null : (ItemRecord?)KeepCut(conn, item, cut, facts, back: true);
    }, durable: true);

    static ItemRecord MoveItem(SqliteConnection conn, ItemRecord item, StoredPath to, FileFacts? facts) {
        // "Named exactly like this" belongs to the folder the file was in (one Windows was told to treat as case
        // sensitive). In another folder the record is an ordinary one again.
        bool caseExact = item.CaseExact && item.Place.Parent.Equals(to.Parent);
        if (facts is { } now) {
            conn.Exec("UPDATE item SET volume_id=$v, path=$p, size=$s, modified_ft=$m, created_ft=$c, file_id=$f, missing_since_utc=0, case_exact=$e, recycled_utc=0 WHERE id=$id",
                ("$v", VolumeOrNull(to)), ("$p", to.Path), ("$s", now.Size), ("$m", now.ModifiedFt), ("$c", now.CreatedFt),
                ("$f", unchecked((long)now.FileId)), ("$e", caseExact ? 1 : 0), ("$id", item.Id));
            return item with { Place = to, Size = now.Size, ModifiedFt = now.ModifiedFt, CreatedFt = now.CreatedFt, FileId = now.FileId, MissingSinceUtc = 0, CaseExact = caseExact, RecycledUtc = 0 };
        }
        // Nothing new is known about the file. Its number is a number on its drive: on another drive it means nothing.
        ulong fileId = to.VolumeId == item.Place.VolumeId ? item.FileId : 0;
        conn.Exec("UPDATE item SET volume_id=$v, path=$p, file_id=$f, missing_since_utc=0, case_exact=$e, recycled_utc=0 WHERE id=$id",
            ("$v", VolumeOrNull(to)), ("$p", to.Path), ("$f", unchecked((long)fileId)), ("$e", caseExact ? 1 : 0), ("$id", item.Id));
        return item with { Place = to, FileId = fileId, MissingSinceUtc = 0, CaseExact = caseExact, RecycledUtc = 0 };
    }

    /// <summary>
    /// An original was found again at another place (it was renamed or moved outside the program): its record
    /// follows it there. Null, and nothing changed, when the record is gone or another file's record is at that place.
    /// </summary>
    public Task<ItemRecord?> FollowItem(long itemId, StoredPath to, FileFacts? facts) => db.Write(conn => {
        var item = conn.Rows(ItemColumns + " WHERE id=$id", ReadItem, ("$id", itemId)).FirstOrDefault();
        if (item == null) return null;
        var there = ItemAt(conn, to);
        if (there != null && there.Id != item.Id) return null;
        return (ItemRecord?)MoveItem(conn, item, to, facts);
    }, durable: true);

    /// <summary>What was learned about an original that is where its record says (it was edited where it is, or
    /// is simply still there): its size, times and number are brought up to date and it no longer counts as missing.</summary>
    public Task<bool> NoteItemSeen(long itemId, FileFacts facts) => db.Write(conn =>
        conn.Exec("UPDATE item SET size=$s, modified_ft=$m, created_ft=$c, file_id=$f, missing_since_utc=0 WHERE id=$id AND recycled_utc=0",
            ("$s", facts.Size), ("$m", facts.ModifiedFt), ("$c", facts.CreatedFt), ("$f", unchecked((long)facts.FileId)), ("$id", itemId)) > 0);

    /// <summary>Notes since when these originals have not been found (0: found again). A time already noted stays.</summary>
    public Task<int> NoteItemsMissing(IReadOnlyCollection<long> itemIds, long sinceUtc) => db.Write(conn => {
        int changed = 0;
        foreach (long id in itemIds)
            changed += sinceUtc == 0
                ? conn.Exec("UPDATE item SET missing_since_utc=0 WHERE id=$id AND missing_since_utc<>0 AND recycled_utc=0", ("$id", id))
                : conn.Exec("UPDATE item SET missing_since_utc=$t WHERE id=$id AND missing_since_utc=0", ("$t", sinceUtc), ("$id", id));
        return changed;
    });

    /// <summary>The content signature of an original (worked out the first time it is needed).</summary>
    public Task<bool> NoteItemSignature(long itemId, byte[] signature) => db.Write(conn =>
        conn.Exec("UPDATE item SET signature=$g WHERE id=$id", ("$g", signature), ("$id", itemId)) > 0);

    /// <summary>Is there a record of any file inside this folder that keeps its place (or of the folder as an added
    /// folder)? Records of files that are in the Recycle Bin keep no place, nor do those that hold neither a thumbnail nor a tag.</summary>
    public Task<bool> AnyRecordUnder(StoredPath folder) => db.Read(conn =>
        Under(conn, "item", folder, " AND recycled_utc=0 AND " + HoldsSomething).Count > 0 || Under(conn, "shelf_folder", folder).Count > 0);

    // The rows of a table whose place is this folder or inside it. Compared in the program, not in SQL: SQL's own
    // text functions count characters another way than Windows does for names with emoji in them.
    static List<(long Id, string Path)> Under(SqliteConnection conn, string table, StoredPath folder, string and = "") {
        var rows = conn.Rows("SELECT id, path FROM " + table + " WHERE IFNULL(volume_id, 0)=$v" + and, r => (r.GetInt64(0), r.GetString(1)), ("$v", folder.VolumeId));
        rows.RemoveAll(row => !new StoredPath(folder.VolumeId, row.Item2).IsUnder(folder));
        return rows;
    }

    /// <summary>
    /// A folder got another name or another place on its own drive: the records of every file inside it, and of
    /// every added folder at or inside it, learn the new path, and the journal step is written, in one transaction.
    /// "Busy", with nothing changed, when records of other files are already at the new place (those that hold neither a
    /// thumbnail nor a tag give way).
    /// The record of a file that went to the Recycle Bin from inside the folder keeps the old path: Windows puts the
    /// file back where it was taken from, under the folder's old name, and that is where its record waits for it
    /// (where file numbers can't be trusted, exFAT and network folders, the place is all it is found by).
    /// </summary>
    public Task<FolderRecordsMoved> MoveFolderRecords(StoredPath from, StoredPath to, JobStepRecord? step = null, JobState? newState = null) => db.Write(conn => {
        if (from.VolumeId != to.VolumeId || from.Path.TrimEnd('\\').Length == 0 || to.Path.TrimEnd('\\').Length == 0)
            throw new ArgumentException("A folder's records follow it only inside its own drive.");
        bool caseOnly = from.Equals(to);
        var aside = new List<ItemRecord>();
        if (!caseOnly) {
            if (Under(conn, "item", to, " AND recycled_utc=0 AND " + HoldsSomething).Count > 0 || Under(conn, "shelf_folder", to).Count > 0) return new FolderRecordsMoved(0, 0, true);
            foreach (var (id, _) in Under(conn, "item", to, " AND recycled_utc=0"))
                foreach (var item in conn.Rows(ItemColumns + " WHERE id=$id", ReadItem, ("$id", id))) aside.Add(SetRecycled(conn, item, null));
        }
        string oldRoot = from.Path.TrimEnd('\\'), newRoot = to.Path.TrimEnd('\\');
        var items = Under(conn, "item", from, " AND recycled_utc=0");
        foreach (var (id, path) in items)
            conn.Exec("UPDATE item SET path=$p WHERE id=$id", ("$p", newRoot + path[oldRoot.Length..]), ("$id", id));
        var shelf = Under(conn, "shelf_folder", from);
        foreach (var (id, path) in shelf)
            conn.Exec("UPDATE shelf_folder SET path=$p, generation=generation+1 WHERE id=$id", ("$p", newRoot + path[oldRoot.Length..]), ("$id", id));
        // What waits in the queue from inside the folder, or to go into it, is sent from and to the new path.
        var open = conn.Rows(
            "SELECT id, IFNULL(source_volume_id, 0), source_path, IFNULL(target_volume_id, 0), target_path FROM job WHERE state IN ($w, $r, $p, $n)",
            r => (Id: r.GetInt64(0), SourceVolume: r.GetInt64(1), Source: r.GetString(2), TargetVolume: r.GetInt64(3), Target: r.GetString(4)),
            ("$w", (int)JobState.Waiting), ("$r", (int)JobState.Running), ("$p", (int)JobState.Paused), ("$n", (int)JobState.NeedsPerson));
        foreach (var job in open) {
            if (step != null && job.Id == step.JobId) continue;   // the job of this very rename
            bool source = new StoredPath(job.SourceVolume, job.Source).IsUnder(from), target = job.Target.Length > 0 && new StoredPath(job.TargetVolume, job.Target).IsUnder(from);
            if (source) conn.Exec("UPDATE job SET source_path=$p WHERE id=$id", ("$p", newRoot + job.Source[oldRoot.Length..]), ("$id", job.Id));
            if (target) conn.Exec("UPDATE job SET target_path=$p WHERE id=$id", ("$p", newRoot + job.Target[oldRoot.Length..]), ("$id", job.Id));
        }
        if (step != null) InsertStep(conn, step, newState, null, Clock.NowUtc());
        return new FolderRecordsMoved(items.Count, shelf.Count, false, aside);
    }, durable: true);

    /// <summary>An added folder was sent, file by file, to another place: it is an added folder there now. False when
    /// it was not an added folder, or one is already at the new place.</summary>
    public Task<bool> FollowShelfFolder(StoredPath from, StoredPath to) => db.Write(conn => {
        if (conn.Long("SELECT COUNT(*) FROM shelf_folder WHERE IFNULL(volume_id, 0)=$v AND path=$p", ("$v", to.VolumeId), ("$p", to.Path)) > 0) return false;
        return conn.Exec("UPDATE shelf_folder SET volume_id=$tv, path=$tp, generation=generation+1 WHERE IFNULL(volume_id, 0)=$fv AND path=$fp",
            ("$tv", VolumeOrNull(to)), ("$tp", to.Path), ("$fv", from.VolumeId), ("$fp", from.Path)) > 0;
    }, durable: true);

    /// <summary>
    /// Takes what a backup holds into these records, beside what is here: drives, added folders, originals with
    /// their covers and tags, made-file ties, similar-photo judgements, recently viewed, resume positions, audio
    /// sync offsets, and saved folder sets. What is here already is left as it is, so reading the same backup twice
    /// adds nothing the second time. Older backup schemas are upgraded on an isolated temporary copy before reading.
    /// The file-work journal is never taken over.
    /// </summary>
    public Task<RestoreReport> RestoreFromBackup(string backupFile, bool overwriteSettings = false) => db.Write(conn => {
        string? upgradedTemp = null;
        try {
            string sourcePath = PrepareBackupForRead(backupFile, out upgradedTemp);
            using var from = DbWorker.Open(sourcePath, readOnly: true);
            int addedVolumes = 0, addedShelf = 0, addedItems = 0, addedCovers = 0, addedTags = 0;
            var volumeIds = new Dictionary<long, long>();
            var here = ReadVolumes(conn);
            foreach (var volume in ReadVolumes(from)) {
                var same = here.FirstOrDefault(v => v.Serial == volume.Serial && v.TotalBytes == volume.TotalBytes &&
                    string.Equals(v.FileSystem, volume.FileSystem, StringComparison.OrdinalIgnoreCase));
                if (same != null) { volumeIds[volume.Id] = same.Id; continue; }
                long id = conn.Insert(
                    "INSERT INTO volume(serial, total_bytes, file_system, label, drive_kind, last_letter, last_seen_utc) VALUES($s, $b, $f, $l, $k, $d, $t)",
                    ("$s", (long)volume.Serial), ("$b", volume.TotalBytes), ("$f", volume.FileSystem), ("$l", volume.Label),
                    ("$k", (int)volume.Kind), ("$d", volume.LastLetter), ("$t", volume.LastSeenUtc));
                volumeIds[volume.Id] = id;
                here.Add(volume with { Id = id });
                addedVolumes++;
            }
            bool TryHere(StoredPath place, out StoredPath mapped) {
                if (place.IsNetwork) { mapped = place; return true; }
                if (volumeIds.TryGetValue(place.VolumeId, out long mappedId)) { mapped = new StoredPath(mappedId, place.Path); return true; }
                mapped = default;
                return false;
            }

            foreach (var folder in ReadShelf(from)) {
                if (!TryHere(folder.Place, out var place)) continue;
                if (conn.Long("SELECT COUNT(*) FROM shelf_folder WHERE IFNULL(volume_id, 0)=$v AND path=$p", ("$v", place.VolumeId), ("$p", place.Path)) > 0) continue;
                double rank = conn.Rows("SELECT IFNULL(MAX(rank), 0) + 1 FROM shelf_folder", r => r.GetDouble(0))[0];
                conn.Exec("INSERT INTO shelf_folder(volume_id, path, rank, hidden, off_uncovered, added_utc) VALUES($v, $p, $r, $h, $o, $t)",
                    ("$v", VolumeOrNull(place)), ("$p", place.Path), ("$r", rank), ("$h", folder.Hidden ? 1 : 0), ("$o", folder.OffUncovered ? 1 : 0), ("$t", folder.AddedUtc));
                addedShelf++;
            }

            var itemIds = new Dictionary<long, long>();
            foreach (var item in from.Rows(ItemColumns, ReadItem)) {
                if (!TryHere(item.Place, out var place)) continue;
                long before = conn.Long("SELECT IFNULL(MAX(id), 0) FROM item");
                // The record of a file in the Recycle Bin matches only that recycled record, never an active file at the same place.
                var now = item.RecycledUtc == 0 ? EnsureItem(conn, item with { Id = 0, Place = place })
                    : conn.Rows(ItemColumns + " WHERE IFNULL(volume_id, 0)=$v AND path=$p AND recycled_utc<>0 AND size=$s AND modified_ft=$m", ReadItem,
                        ("$v", place.VolumeId), ("$p", place.Path), ("$s", item.Size), ("$m", item.ModifiedFt)).FirstOrDefault()
                    ?? InsertItem(conn, item with { Id = 0, Place = place });
                itemIds[item.Id] = now.Id;
                if (now.Id > before) addedItems++;
            }

            var coverIds = new Dictionary<long, long>();
            var knownCoverIds = new Dictionary<long, long>();
            var allCoverIds = new Dictionary<long, long>();
            // Two covers of one original made in the same instant with the same size look alike: the Nth backup
            // cover is considered already present only if at least N matching covers already exist.
            var alike = new Dictionary<(long Item, long Created, int Width, int Height), int>();
            foreach (var cover in ReadCovers(from)) {
                if (!itemIds.TryGetValue(cover.ItemId, out long itemId)) continue;
                var key = (itemId, cover.CreatedUtc, cover.Width, cover.Height);
                int nth = alike[key] = alike.GetValueOrDefault(key) + 1;
                if (conn.Long("SELECT COUNT(*) FROM cover WHERE item_id=$i AND created_utc=$c AND width=$w AND height=$h",
                        ("$i", itemId), ("$c", cover.CreatedUtc), ("$w", cover.Width), ("$h", cover.Height)) >= nth) {
                    // Already here (an earlier merge of this backup): when it is still the same revision, its picture files may
                    // be filled in from the backup where they are missing.
                    var already = conn.Rows("SELECT id, revision FROM cover WHERE item_id=$i AND created_utc=$c AND width=$w AND height=$h ORDER BY id LIMIT 1 OFFSET $n",
                        r => (Id: r.GetInt64(0), Revision: r.GetInt32(1)),
                        ("$i", itemId), ("$c", cover.CreatedUtc), ("$w", cover.Width), ("$h", cover.Height), ("$n", nth - 1)).FirstOrDefault();
                    if (already.Id != 0) {
                        allCoverIds[cover.Id] = already.Id;
                        if (already.Revision == cover.Revision) knownCoverIds[cover.Id] = already.Id;
                    }
                    continue;
                }
                long id = conn.Insert(
                    """
                    INSERT INTO cover(item_id, rank, scene_ms, width, height, crop_x, crop_y, crop_w, crop_h, rotation,
                        brightness, contrast, saturation, temperature, sharpness, drawings, hidden, trashed_utc, outside_picture,
                        has_clip, clip_ms, revision, upscale_choice, created_utc, updated_utc, spots, light, tones, clip_from_ms)
                    VALUES($item, $rank, $scene, $w, $h, $cx, $cy, $cw, $ch, $rot, $b, $c, $s, $t, $sh, $draw, $hidden, $trash, $outside,
                        $clip, $clipms, $rev, $up, $created, $updated, $spots, $light, $tones, $clipfrom)
                    """,
                    ("$item", itemId), ("$rank", cover.Rank), ("$scene", cover.SceneMs), ("$w", cover.Width), ("$h", cover.Height),
                    ("$cx", cover.Crop.X), ("$cy", cover.Crop.Y), ("$cw", cover.Crop.Width), ("$ch", cover.Crop.Height), ("$rot", cover.Rotation),
                    ("$b", cover.Adjust.Brightness), ("$c", cover.Adjust.Contrast), ("$s", cover.Adjust.Saturation),
                    ("$t", cover.Adjust.Temperature), ("$sh", cover.Adjust.Sharpness), ("$draw", cover.Drawings.Text ?? ""),
                    ("$hidden", cover.Hidden ? 1 : 0), ("$trash", cover.TrashedUtc), ("$outside", cover.OutsidePicture),
                    ("$clip", cover.HasClip ? 1 : 0), ("$clipms", cover.ClipMs), ("$rev", cover.Revision), ("$up", (int)cover.Upscale),
                    ("$created", cover.CreatedUtc), ("$updated", cover.UpdatedUtc), ("$spots", cover.Spots.Text), ("$light", LightNumbers.Stored(cover.Adjust.Numbers)), ("$tones", cover.Adjust.MoreText()), ("$clipfrom", cover.ClipFromMs));
                allCoverIds[cover.Id] = coverIds[cover.Id] = id;
                addedCovers++;
            }

            foreach (string name in from.Rows("SELECT name FROM tag ORDER BY id", r => r.GetString(0))) {
                if (TagId(conn, name, make: false) != 0) continue;
                TagId(conn, name, make: true);
                addedTags++;
            }
            foreach (var (itemId, tag) in from.Rows("SELECT it.item_id, t.name FROM item_tag it JOIN tag t ON t.id = it.tag_id", r => (r.GetInt64(0), r.GetString(1)))) {
                if (!itemIds.TryGetValue(itemId, out long item)) continue;
                conn.Exec("INSERT OR IGNORE INTO item_tag(item_id, tag_id) VALUES($i, $t)", ("$i", item), ("$t", TagId(conn, tag, make: false)));
            }

            RestoreImportHistory(conn, from, volumeIds, itemIds, allCoverIds);
            int addedMade = RestoreMade(conn, from, itemIds);
            int addedNotSame = RestoreNotSame(conn, from, itemIds);
            var playback = new PlaybackPaths(from, imported: volumeIds);
            int addedViewed = RestoreViewed(conn, from, playback);
            int addedResume = RestoreResume(conn, from, playback);
            int addedAudioSync = RestoreAudioSync(conn, from, playback);
            int addedTogether = MergeTogetherSets(conn, from, volumeIds);
            MergePlaylists(conn, from, playback);
            if (overwriteSettings) ApplyBackupSettings(conn, from);

            return new RestoreReport(addedVolumes, addedShelf, addedItems, addedCovers, addedTags, coverIds) {
                VolumeIds = volumeIds,
                ItemIds = itemIds,
                KnownCoverIds = knownCoverIds,
                Made = addedMade,
                NotSame = addedNotSame,
                Viewed = addedViewed,
                Resume = addedResume,
                AudioSync = addedAudioSync,
                TogetherSets = addedTogether,
                SettingsOverwritten = overwriteSettings,
            };
        } finally {
            if (upgradedTemp != null) DeleteTempDbFiles(upgradedTemp);
        }
    }, durable: true);

    static string PrepareBackupForRead(string backupFile, out string? tempCopy) {
        tempCopy = null;
        int version;
        using (var probe = DbWorker.Open(backupFile, readOnly: true)) {
            if (probe.Long("PRAGMA application_id") != LibrarySchema.ApplicationId)
                throw new InvalidDataException("Not an Album Player backup.");
            version = (int)probe.Long("PRAGMA user_version");
            if (version > LibrarySchema.Version)
                throw new InvalidDataException("The backup was made by a newer version of Album Player.");
            if (version == LibrarySchema.Version) return backupFile;
        }
        // Upgrade older schema versions on an isolated temporary copy so the caller's backup file is never mutated.
        string temp = Path.Combine(Path.GetTempPath(), "ap-upgrade-" + Guid.NewGuid().ToString("N") + ".sqlite");
        File.Copy(backupFile, temp, overwrite: true);
        try {
            using (var conn = DbWorker.Open(temp, readOnly: false)) {
                var state = LibrarySchema.Prepare(conn);
                if (state != DbOpenState.Ready) throw new InvalidDataException("Could not upgrade older backup schema.");
                conn.Exec("PRAGMA journal_mode=DELETE;");
            }
            string formatCopy = LibrarySchema.CopyName(temp, version);
            if (File.Exists(formatCopy)) DeleteTempDbFiles(formatCopy);
            tempCopy = temp;
            return temp;
        } catch {
            DeleteTempDbFiles(temp);
            string formatCopy = LibrarySchema.CopyName(temp, version);
            if (File.Exists(formatCopy)) DeleteTempDbFiles(formatCopy);
            throw;
        }
    }

    static void DeleteTempDbFiles(string path) {
        foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" }) {
            try { if (File.Exists(path + suffix)) File.Delete(path + suffix); }
            catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); }
        }
    }

    static int RestoreNotSame(SqliteConnection conn, SqliteConnection from, IReadOnlyDictionary<long, long> itemIds) {
        int added = 0;
        foreach (var (a, b, utc) in from.Rows("SELECT item_a, item_b, decided_utc FROM not_same", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)))) {
            if (!itemIds.TryGetValue(a, out long ma) || !itemIds.TryGetValue(b, out long mb) || ma == mb) continue;
            added += conn.Exec("INSERT OR IGNORE INTO not_same(item_a, item_b, decided_utc) VALUES($a, $b, $t)",
                ("$a", Math.Min(ma, mb)), ("$b", Math.Max(ma, mb)), ("$t", utc));
        }
        return added;
    }

    static int RestoreViewed(SqliteConnection conn, SqliteConnection from, PlaybackPaths paths) {
        int added = 0;
        foreach (var row in from.Rows("SELECT path, kind, size, modified_ft, viewed_utc FROM viewed",
                r => (Path: r.GetString(0), Kind: r.GetInt32(1), Size: r.GetInt64(2), Mod: r.GetInt64(3), Utc: r.GetInt64(4)))) {
            added += conn.Exec("INSERT OR IGNORE INTO viewed(path, kind, size, modified_ft, viewed_utc) VALUES($p, $k, $s, $m, $t)",
                ("$p", paths.Import(row.Path)), ("$k", row.Kind), ("$s", row.Size), ("$m", row.Mod), ("$t", row.Utc));
        }
        return added;
    }

    static int RestoreResume(SqliteConnection conn, SqliteConnection from, PlaybackPaths paths) {
        int added = 0;
        foreach (var row in from.Rows("SELECT place, seed, file, used_utc FROM resume",
                r => (Place: r.GetString(0), Seed: r.GetInt32(1), File: r.GetString(2), Utc: r.GetInt64(3)))) {
            added += conn.Exec("INSERT OR IGNORE INTO resume(place, seed, file, used_utc) VALUES($p, $s, $f, $t)",
                ("$p", PlaybackPaths.Page(row.Place, paths.Import)), ("$s", row.Seed), ("$f", paths.Import(row.File)), ("$t", row.Utc));
        }
        return added;
    }

    static int RestoreAudioSync(SqliteConnection conn, SqliteConnection from, PlaybackPaths paths) {
        int added = 0;
        foreach (var row in from.Rows("SELECT path, delay_sec, updated_utc FROM audio_sync",
                r => (Path: r.GetString(0), Delay: r.GetDouble(1), Utc: r.GetInt64(2)))) {
            added += conn.Exec("INSERT OR IGNORE INTO audio_sync(path, delay_sec, updated_utc) VALUES($p, $d, $t)",
                ("$p", paths.Import(row.Path)), ("$d", row.Delay), ("$t", row.Utc));
        }
        return added;
    }

    const string TogetherSetsSettingKey = AppSettings.UiPrefix + "togetherSets";

    static int MergeTogetherSets(SqliteConnection conn, SqliteConnection from, IReadOnlyDictionary<long, long> volumeIds) {
        string backupRaw = from.Text("SELECT value FROM setting WHERE key=$k", ("$k", TogetherSetsSettingKey)) ?? "";
        if (backupRaw.Length == 0) return 0;
        string currentRaw = conn.Text("SELECT value FROM setting WHERE key=$k", ("$k", TogetherSetsSettingKey)) ?? "";

        static List<(string Name, bool Deep, List<StoredPath> Folders)> ParseSets(string raw) {
            var list = new List<(string, bool, List<StoredPath>)>();
            foreach (string line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
                string[] parts = line.Split('\t');
                if (parts.Length < 3 || parts[0].Length == 0) continue;
                var folders = new List<StoredPath>();
                foreach (string part in parts.Skip(2)) {
                    int cut = part.IndexOf('|');
                    if (cut > 0 && long.TryParse(part[..cut], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long vol) && cut + 1 < part.Length)
                        folders.Add(new StoredPath(vol, part[(cut + 1)..]));
                }
                if (folders.Count > 0) list.Add((parts[0], parts[1] == "1", folders));
            }
            return list;
        }

        static bool SameFolders(List<StoredPath> a, List<StoredPath> b) =>
            a.Count == b.Count && a.All(b.Contains);

        var current = ParseSets(currentRaw);
        var backup = ParseSets(backupRaw);
        int added = 0;
        foreach (var (name, deep, folders) in backup) {
            var mapped = new List<StoredPath>(folders.Count);
            bool ok = true;
            foreach (var f in folders) {
                if (f.IsNetwork) mapped.Add(f);
                else if (volumeIds.TryGetValue(f.VolumeId, out long newVol)) mapped.Add(new StoredPath(newVol, f.Path));
                else { ok = false; break; }
            }
            if (!ok || mapped.Count == 0) continue;
            if (current.Any(e => e.Deep == deep && SameFolders(e.Folders, mapped))) continue;
            string chosen = name;
            if (current.Any(e => string.Equals(e.Name, chosen, StringComparison.OrdinalIgnoreCase))) {
                for (int n = 2; ; n++) {
                    string candidate = name + " (" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
                    if (!current.Any(e => string.Equals(e.Name, candidate, StringComparison.OrdinalIgnoreCase))) { chosen = candidate; break; }
                }
            }
            current.Add((chosen, deep, mapped));
            added++;
        }
        if (added > 0) {
            string encoded = string.Join("\n", current.Select(s => s.Name + "\t" + (s.Deep ? "1" : "0") + "\t" + string.Join("\t", s.Folders.Select(f => f.ToString()))));
            conn.Exec("INSERT INTO setting(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                ("$k", TogetherSetsSettingKey), ("$v", encoded));
        }
        return added;
    }

    static void ApplyBackupSettings(SqliteConnection conn, SqliteConnection from) {
        // Preserve already-merged togetherSets (with remapped volume IDs) while taking all other settings from the backup.
        string? mergedTogether = conn.Text("SELECT value FROM setting WHERE key=$k", ("$k", TogetherSetsSettingKey));
        conn.Exec("DELETE FROM setting");
        foreach (var (key, value) in from.Rows("SELECT key, value FROM setting", r => (r.GetString(0), r.GetString(1)))) {
            if (string.Equals(key, TogetherSetsSettingKey, StringComparison.Ordinal)) continue;
            conn.Exec("INSERT INTO setting(key, value) VALUES($k, $v)", ("$k", key), ("$v", value));
        }
        if (!string.IsNullOrEmpty(mergedTogether)) {
            conn.Exec("INSERT INTO setting(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                ("$k", TogetherSetsSettingKey), ("$v", mergedTogether));
        }
    }

    /// <summary>Changes the state of every job of a batch that is in one of the given states (pausing a batch,
    /// letting it go on, cancelling what is left of it).</summary>
    public Task<int> SetBatchState(long batchId, JobState to, string? error, params JobState[] from) => db.Write(conn => {
        if (from.Length == 0) return 0;
        string states = string.Join(",", from.Select(s => ((int)s).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return error == null
            ? conn.Exec("UPDATE job SET state=$s, updated_utc=$t WHERE batch_id=$b AND state IN (" + states + ")", ("$s", (int)to), ("$t", Clock.NowUtc()), ("$b", batchId))
            : conn.Exec("UPDATE job SET state=$s, error=$e, updated_utc=$t WHERE batch_id=$b AND state IN (" + states + ")",
                ("$s", (int)to), ("$e", error), ("$t", Clock.NowUtc()), ("$b", batchId));
    });

    /// <summary>A waiting batch is turned from a move into a copy or back. Only jobs that have not started change.</summary>
    public Task<int> SetBatchKind(long batchId, JobKind kind) => db.Write(conn =>
        conn.Exec(
            """
            UPDATE job SET kind=$k, updated_utc=$t WHERE batch_id=$b AND kind IN ($move, $copy) AND state IN ($waiting, $paused)
                AND (SELECT MAX(seq) FROM job_step WHERE job_id = job.id) = 1
            """,
            ("$k", (int)kind), ("$t", Clock.NowUtc()), ("$b", batchId), ("$move", (int)JobKind.Move), ("$copy", (int)JobKind.Copy),
            ("$waiting", (int)JobState.Waiting), ("$paused", (int)JobState.Paused)), durable: true);

    /// <summary>Puts a batch at another place in the queue.</summary>
    public Task<int> SetBatchRank(long batchId, double rank) => db.Write(conn =>
        conn.Exec("UPDATE job SET queue_rank=$r WHERE batch_id=$b", ("$r", rank), ("$b", batchId)));

    /// <summary>Where a job's file is now, when it had to be given another name before it could be sent.</summary>
    public Task<int> SetJobSource(long jobId, StoredPath source, string options) => db.Write(conn =>
        conn.Exec("UPDATE job SET source_volume_id=$v, source_path=$p, options=$o, updated_utc=$t WHERE id=$j",
            ("$v", VolumeOrNull(source)), ("$p", source.Path), ("$o", options), ("$t", Clock.NowUtc()), ("$j", jobId)), durable: true);

    /// <summary>Jobs that have ended are forgotten (the queue window's [Clear finished], and every start of the
    /// program). Returns how many.</summary>
    public Task<int> ForgetEndedJobs() => db.Write(conn =>
        conn.Exec("DELETE FROM job WHERE state IN ($done, $failed)", ("$done", (int)JobState.Done), ("$failed", (int)JobState.Failed)));

    /// <summary>Summary counts of active records for backup display and manifest metadata.</summary>
    public Task<(int Folders, int Items, int Covers, int Tags)> SummaryCounts() => db.Read(conn => (
        (int)conn.Long("SELECT COUNT(*) FROM shelf_folder"),
        (int)conn.Long("SELECT COUNT(*) FROM item WHERE recycled_utc=0"),
        (int)conn.Long("SELECT COUNT(*) FROM cover WHERE trashed_utc=0"),
        (int)conn.Long("SELECT COUNT(*) FROM tag")));

    /// <summary>
    /// Creates a consistent standalone snapshot of the open WAL database using VACUUM INTO on the serialized
    /// worker thread (falling back to SQLite Online Backup API if the connection is read-only).
    /// </summary>
    public Task SnapshotTo(string toFile) => db.Read(conn => {
        IoGuard.AssertOffUi();
        WriteCleanSnapshot(conn, toFile);
        return true;
    });

    /// <summary>
    /// A copy of the records for a backup, written to another file via VACUUM INTO on the serialized worker thread:
    /// everything that cannot be made again, without the file-work journal. A journal carried to another computer
    /// (or back onto this one later) would make unfinished moves and deletes go on against whatever drives are plugged in then.
    /// </summary>
    public Task ExportForBackup(string toFile) => db.Read(conn => {
        IoGuard.AssertOffUi();
        WriteCleanSnapshot(conn, toFile);
        using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = toFile, Pooling = false }.ToString())) {
            copy.Open();
            copy.CreateCollation(DbWorker.NamesCollation, (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            copy.Exec("PRAGMA journal_mode=DELETE; PRAGMA foreign_keys=ON;");
            int removed = copy.Exec("DELETE FROM job_step") + copy.Exec("DELETE FROM job") + copy.Exec("DELETE FROM meta WHERE key='batch_seq'");
            removed += copy.Exec("DELETE FROM setting WHERE key IN ('ui.aiDraft','ui.aiEmailDraft')");
            if (removed > 0) copy.Exec("VACUUM;");
            if (copy.Text("PRAGMA quick_check") != "ok")
                throw new InvalidDataException("Backup database integrity check failed.");
        }
        return true;
    });

    internal static void WriteCleanSnapshot(SqliteConnection conn, string toFile) {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(toFile));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        DeleteTempDbFiles(toFile);
        try {
            // VACUUM INTO writes a defragmented, standalone, transactionally consistent snapshot in DELETE journal mode.
            conn.Exec("VACUUM INTO $to", ("$to", toFile));
        } catch (SqliteException) {
            DeleteTempDbFiles(toFile);
            using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = toFile, Pooling = false }.ToString());
            copy.Open();
            conn.BackupDatabase(copy);
            copy.CreateCollation(DbWorker.NamesCollation, (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            copy.Exec("PRAGMA journal_mode=DELETE;");
        }
    }
}
