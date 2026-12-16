using System.Diagnostics;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

/// <summary>The file work with nothing around it: a library in a temporary folder, the real drive that folder is
/// on, a folder that plays the Recycle Bin, and made-up files.</summary>
sealed class Rig : IAsyncDisposable {
    readonly bool ownsTemp;
    public TempFolder Temp { get; }
    public string Data => Path.Combine(Temp.Path, "data");
    // (Named like the real one: a file in it is not found by its number.)
    public string Bin => Path.Combine(Data, "$Recycle.Bin");
    public LibraryStore Library { get; private set; } = null!;
    public StandaloneHost Host { get; private set; } = null!;
    public EditGuard Guard { get; } = new();
    public TransferEngine Engine { get; private set; } = null!;
    public MountedVolume Drive { get; private set; } = null!;
    /// <summary>Called at the named points of the work (on the queue's own thread).</summary>
    public Action<string, long>? AtPoint { get; set; }

    Rig(TempFolder temp, bool ownsTemp) { Temp = temp; this.ownsTemp = ownsTemp; }

    /// <summary>Plays "this folder is really on another disk" (a disk mounted in a folder): null asks the real disk.</summary>
    public Func<string, uint?>? SerialOf { get; set; }

    /// <summary>Plays "this letter only stands for a folder": null asks Windows.</summary>
    public Func<string, string?>? RealPath { get; set; }

    public static async Task<Rig> Open(bool across = false, bool trust = true, TempFolder? temp = null, int chunk = 64, string? libraryFile = null) {
        var rig = new Rig(temp ?? new TempFolder(), temp == null);
        Directory.CreateDirectory(rig.Data);
        rig.Library = new LibraryStore(libraryFile ?? Path.Combine(rig.Data, "library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await rig.Library.Opened);
        rig.Host = new StandaloneHost(rig.Library, rig.Data) {
            RecycleWith = path => {
                Directory.CreateDirectory(rig.Bin);
                File.Move(path, Path.Combine(rig.Bin, Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(path)));
            },
        };
        rig.Drive = await Task.Run(() => Volumes.Read(VolumeTable.LetterOf(rig.Temp.Path)!))
            ?? throw new InvalidOperationException("The drive of the temporary folder could not be read.");
        await rig.Host.Use([rig.Drive]);
        rig.Engine = new TransferEngine(rig.Library, rig.Host, rig.Guard, null, new FileWorkOptions {
            AlwaysCopyAcross = across, TrustIds = trust ? FileIdentity.IdsTrusted : _ => false, ChunkSize = chunk,
            Checkpoint = (point, job) => rig.AtPoint?.Invoke(point, job),
            SerialOf = folder => rig.SerialOf?.Invoke(folder) ?? FileIdentity.VolumeSerialOf(folder),
            RealPath = path => rig.RealPath?.Invoke(path) ?? Volumes.RealPath(path),
        });
        return rig;
    }

    public string Folder(string name) {
        string path = Path.Combine(Temp.Path, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Gives a file a record with one cover and one tag, as if the person had made a cover of it.</summary>
    public async Task<(ItemRecord Item, CoverRecord Cover)> WithRecord(string path, string tag = "강아지") {
        var place = (await Host.StoreFor(path))!.Value;
        var stamp = FileIdentity.Of(path)!.Value;
        var item = await Library.EnsureItem(new ItemRecord {
            Place = place, Size = stamp.Size, ModifiedFt = stamp.ModifiedFt, CreatedFt = stamp.CreatedFt,
            FileId = FileIdentity.IdsTrusted(path) ? stamp.FileId : 0, Kind = ItemKind.Photo,
        });
        var cover = await Library.AddCover(new CoverRecord { ItemId = item.Id, Width = 300, Height = 400 });
        await Library.AddTag(item.Id, tag);
        return (item, cover);
    }

    public async Task<ItemRecord?> RecordAt(string path) => await Host.StoreFor(path) is { } place ? await Library.ItemAt(place) : null;

    public async Task<Batch> Send(bool copy, params TransferItem[] items) {
        var result = await Engine.Enqueue(new TransferRequest { Items = items, Copy = copy });
        Assert.Empty(result.Rejected);
        return result.Batch!;
    }

    public Task<Batch> Send(bool copy, string folder, params string[] files) =>
        Send(copy, files.Select(f => new TransferItem { From = f, TargetFolder = folder }).ToArray());

    public async Task Idle(int seconds = 90) {
        var watch = Stopwatch.StartNew();
        while (Engine.Busy) {
            if (watch.Elapsed.TotalSeconds > seconds) throw new TimeoutException("The file work did not end.");
            await Task.Delay(5);
        }
    }

    public static async Task Until(Func<bool> met, int seconds = 60) {
        var watch = Stopwatch.StartNew();
        while (!met()) {
            if (watch.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Waited too long.");
            await Task.Delay(5);
        }
    }

    public async Task<int> UnfinishedJobs() => (await Library.LoadUnfinishedJobs()).Count;

    /// <summary>Half-copied files left in a folder.</summary>
    public static string[] Temps(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, FileCopier.TempPrefix + "*") : [];

    bool closed;

    public async Task Close() {
        if (closed) return;
        closed = true;
        await Engine.Shutdown();
        Library.Close();
        await Library.Closed;
    }

    public async ValueTask DisposeAsync() {
        await Close();
        if (ownsTemp) Temp.Dispose();
    }
}

public class TransferTests {
    static readonly byte[] Dog = Fake.Bytes(200_000, 21), Cat = Fake.Bytes(150_000, 22);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_moved_file_arrives_whole_leaves_its_old_place_and_takes_its_cover_and_tag_along(bool across) {
        await using var rig = await Rig.Open(across);
        string from = rig.Folder("from"), to = rig.Folder("to");
        string path = Fake.Make(from, "dog.bin", Dog);
        var (item, cover) = await rig.WithRecord(path);
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(BatchState.Done, batch.State);
        Assert.Equal(FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.False(File.Exists(path));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Dog));
        var now = await rig.RecordAt(Path.Combine(to, "dog.bin"));
        Assert.Equal(item.Id, now!.Id);
        Assert.Null(await rig.RecordAt(path));
        Assert.Equal(cover.Id, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Equal("강아지", Assert.Single(await rig.Library.LoadItemTags()).Tag);
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(0, await rig.UnfinishedJobs());
        // Whoever keeps the records in memory was told, and the windows showing both folders too.
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(m => m.Id == item.Id));
        Assert.Contains(to, rig.Host.ChangedFolders);
        Assert.Contains(from, rig.Host.ChangedFolders);
    }

    [Fact]
    public async Task A_move_to_another_drive_writes_every_step_down_in_order_before_the_original_goes() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        await rig.WithRecord(path);
        var seen = new List<(string Point, bool OriginalThere, JobStep Step)>();
        var batch = (Batch?)null;
        rig.AtPoint = (point, _) => { if (batch != null) lock (seen) seen.Add((point, File.Exists(path), batch.Files[0].LastStep)); };
        batch = await rig.Send(false, to, path);
        await rig.Idle();
        var steps = (await rig.Library.LoadSteps(batch.Files[0].JobId)).Select(s => s.Step).ToList();
        Assert.Equal(new[] { JobStep.Queued, JobStep.Copying, JobStep.CopyFlushed, JobStep.Placing, JobStep.RecordsFixed, JobStep.Done }, steps);
        // The original was there at every point up to and including "records fixed", and gone only after.
        foreach (var (point, there, _) in seen.Where(s => s.Point != "removed")) Assert.True(there, point);
        Assert.False(seen.Single(s => s.Point == "removed").OriginalThere);
        Assert.Equal(JobStep.RecordsFixed, seen.Single(s => s.Point == "removed").Step);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_copy_leaves_the_original_and_its_records_where_they_are(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(path);
        var batch = await rig.Send(true, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.Copied, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(path))!.Id);
        Assert.Null(await rig.RecordAt(Path.Combine(to, "dog.bin")));
        Assert.Empty(Rig.Temps(to));
        // The copy shows (it was hidden only while it landed).
        Assert.True((File.GetAttributes(Path.Combine(to, "dog.bin")) & FileAttributes.Hidden) == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_same_name_file_nobody_was_asked_about_is_left_alone(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        Fake.Make(to, "dog.bin", Cat);
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.AppearedLater.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Cat));
        Assert.Empty(Rig.Temps(to));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Keep_the_one_that_is_there_and_keep_both_do_what_they_say(bool across) {
        await using var rig = await Rig.Open(across);
        string from = rig.Folder("from"), to = rig.Folder("to");
        string dog = Fake.Make(from, "dog.bin", Dog), cat = Fake.Make(from, "cat.bin", Cat);
        Fake.Make(to, "dog.bin", Cat);
        Fake.Make(to, "cat.bin", Dog);
        var (item, _) = await rig.WithRecord(cat);
        var batch = await rig.Send(false,
            new TransferItem { From = dog, TargetFolder = to, Decided = ConflictChoice.Skip },
            new TransferItem { From = cat, TargetFolder = to, Decided = ConflictChoice.KeepBoth });
        await rig.Idle();
        Assert.Equal(FileOutcome.Skipped, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(dog, Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Cat));
        Assert.Equal(FileOutcome.Moved, batch.Files[1].Outcome);
        Assert.False(File.Exists(cat));
        Assert.True(Fake.Holds(Path.Combine(to, "cat.bin"), Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "cat (2).bin"), Cat));
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(to, "cat (2).bin")))!.Id);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Replace_sends_the_old_file_to_the_recycle_bin_first_and_its_covers_wait_for_it(bool across, bool copy) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Cat);
        var (item, _) = await rig.WithRecord(path);
        var (oldItem, oldCover) = await rig.WithRecord(old, "고양이");
        var seen = FileIdentity.Of(old)!.Value;
        var batch = await rig.Send(copy, new TransferItem {
            From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
        });
        await rig.Idle();
        Assert.Equal(copy ? FileOutcome.Copied : FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(old, Dog));
        Assert.Equal(copy, File.Exists(path));
        // The file that was there is in the bin, not gone.
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(rig.Bin)), Cat));
        // Its record waits for it with its cover and tag, and has nothing to do with the file that is there now.
        var items = await rig.Library.LoadItems();
        Assert.NotEqual(0, items.Single(i => i.Id == oldItem.Id).RecycledUtc);
        Assert.Contains(await rig.Library.LoadCovers(), c => c.Id == oldCover.Id);
        Assert.Contains(await rig.Library.LoadItemTags(), t => t.ItemId == oldItem.Id && t.Tag == "고양이");
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(i => i.Id == oldItem.Id && i.RecycledUtc != 0));
        var there = await rig.RecordAt(old);
        if (copy) Assert.Null(there); else Assert.Equal(item.Id, there!.Id);
        Assert.Empty(Rig.Temps(to));
    }

    // The old file is in the bin already, and then the new one can't get its name (another file took it in that
    // instant, or a virus scanner holds the new one for a moment): the place is not left with nothing in it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_replace_whose_name_is_taken_after_the_old_file_went_still_brings_the_file_there(bool across, bool copy) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Cat);
        var (item, _) = await rig.WithRecord(path);
        var seen = FileIdentity.Of(old)!.Value;
        byte[] other = Fake.Bytes(5000, 27);
        rig.AtPoint = (point, _) => { if (point == "oldgone") File.WriteAllBytes(old, other); };
        var batch = await rig.Send(copy, new TransferItem {
            From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
        });
        await rig.Idle();
        string spare = Path.Combine(to, "dog (2).bin");
        Assert.True(Fake.Holds(spare, Dog), "Nothing of the file is at the new place: " + batch.Files[0].Why);
        Assert.Equal(copy ? FileOutcome.Copied : FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.Equal(spare, batch.Files[0].Arrived);
        var delivered = Assert.IsType<FileStamp>(batch.Files[0].ArrivalStamp);
        Assert.True(delivered.Matches(FileIdentity.Of(spare)!.Value));
        Assert.False(delivered.Matches(FileIdentity.Of(old)!.Value));
        Assert.True(Fake.Holds(old, other));
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(rig.Bin)), Cat));
        Assert.Equal(copy, File.Exists(path));
        Assert.Equal(item.Id, (await rig.RecordAt(copy ? path : spare))!.Id);
        Assert.Equal(FileAttributes.None, File.GetAttributes(spare) & FileAttributes.Hidden);
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_replace_waits_for_a_program_that_holds_the_new_file_for_a_moment(bool across, bool copy) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Cat);
        var seen = FileIdentity.Of(old)!.Value;
        rig.AtPoint = (point, _) => {
            if (point != "oldgone") return;
            var held = new FileStream(Assert.Single(Rig.Temps(to)), FileMode.Open, FileAccess.Read, FileShare.Read);
            var letGo = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
        };
        var batch = await rig.Send(copy, new TransferItem {
            From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
        });
        await rig.Idle();
        Assert.True(Fake.Holds(old, Dog), "Nothing of the file is at the new place: " + batch.Files[0].Why);
        Assert.Equal(copy ? FileOutcome.Copied : FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(rig.Bin)), Cat));
        Assert.Equal(copy, File.Exists(path));
        Assert.Empty(Rig.Temps(to));
    }

    // No name at all can be had in that folder: the finished copy is not deleted, and the person is told its name.
    [Fact]
    public async Task A_replace_that_can_get_no_name_at_all_keeps_the_finished_copy() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Cat);
        var seen = FileIdentity.Of(old)!.Value;
        FileStream? held = null;
        rig.AtPoint = (point, _) => {
            if (point == "oldgone") held = new FileStream(Assert.Single(Rig.Temps(to)), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        };
        Batch batch;
        try {
            batch = await rig.Send(false, new TransferItem {
                From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
            });
            await rig.Idle();
        } finally { held?.Dispose(); }
        string left = Assert.Single(Rig.Temps(to));
        Assert.True(Fake.Holds(left, Dog));
        Assert.Equal(FileAttributes.None, File.GetAttributes(left) & FileAttributes.Hidden);
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(rig.Bin)), Cat));
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Contains(Path.GetFileName(left), batch.Files[0].Why);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replace_was_the_answer_for_the_file_that_was_there_then_not_for_another(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Cat);
        var seen = FileIdentity.Of(old)!.Value;
        File.WriteAllBytes(old, Fake.Bytes(170_000, 23));   // another file took its place after the answer
        var batch = await rig.Send(false, new TransferItem {
            From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
        });
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.ChangedAfterAnswer.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(path, Dog));
        Assert.Equal(170_000, new FileInfo(old).Length);
        Assert.False(Directory.Exists(rig.Bin));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_a_cover_is_being_made_from_is_not_moved_but_may_be_copied(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to"), also = rig.Folder("also");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        using (rig.Guard.Take(path, 0, "cover")) {
            var moved = await rig.Send(false, to, path);
            var copied = await rig.Send(true, also, path);
            await rig.Idle();
            Assert.Equal(FileOutcome.Failed, moved.Files[0].Outcome);
            Assert.Equal(FileTexts.CoverBeingMade.Now, moved.Files[0].Why);
            Assert.Equal(FileOutcome.Copied, copied.Files[0].Outcome);
        }
        Assert.True(Fake.Holds(path, Dog));
        Assert.False(File.Exists(Path.Combine(to, "dog.bin")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_covers_of_a_file_that_is_gone_do_not_pass_to_a_file_that_takes_its_name(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string gone = Fake.Make(to, "dog.bin", Cat);
        var (old, _) = await rig.WithRecord(gone, "고양이");
        File.Delete(gone);   // deleted outside the program: its covers are still kept
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.OldRecordsLeft.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(path, Dog));
        Assert.False(File.Exists(gone));
        Assert.Equal(old.Id, (await rig.RecordAt(gone))!.Id);
        Assert.Empty(Rig.Temps(to));
    }

    // A record that is there only because something was made from its file (or it was made itself): no thumbnail, no tag.
    static async Task<(ItemRecord Made, ItemRecord Source, MadeRecord Tie)> MadeFrom(Rig rig, string made, string source) {
        async Task<ItemRecord> Bare(string path) {
            var stamp = FileIdentity.Of(path)!.Value;
            return await rig.Library.EnsureItem(new ItemRecord { Place = (await rig.Host.StoreFor(path))!.Value, Size = stamp.Size, ModifiedFt = stamp.ModifiedFt, CreatedFt = stamp.CreatedFt, FileId = stamp.FileId, Kind = ItemKind.Photo });
        }
        var (file, original) = (await Bare(made), await Bare(source));
        var (tie, _) = await rig.Library.AddMade(new MadeRecord { ItemId = file.Id, SourceItemId = original.Id, Kind = MadeKind.Picture, How = MadeHow.SceneKey, SceneMs = 1000 });
        return (file, original, tie);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_record_without_a_thumbnail_or_a_tag_gives_way_to_a_file_that_takes_its_name_and_is_kept(bool across, bool copy) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.jpg", Dog), made = Fake.Make(to, "dog.jpg", Cat), source = Fake.Make(to, "video.mp4", Cat);
        var (file, original, tie) = await MadeFrom(rig, made, source);
        var (item, cover) = await rig.WithRecord(path);
        File.Delete(made);   // deleted outside the program
        var batch = await rig.Send(copy, to, path);
        await rig.Idle();
        Assert.Equal(copy ? FileOutcome.Copied : FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(made, Dog));
        Assert.Equal(copy ? null : item.Id, (await rig.RecordAt(made))?.Id);   // (a copy has no record)
        // The record that gave way is there, waiting, with everything it had; so is its tie.
        var all = await rig.Library.LoadItems();
        var aside = all.Single(i => i.Id == file.Id);
        Assert.NotEqual(0, aside.RecycledUtc);
        Assert.Equal((file.Place, file.Size, file.ModifiedFt, file.FileId), (aside.Place, aside.Size, aside.ModifiedFt, aside.FileId));
        Assert.Equal(tie, Assert.Single(await rig.Library.LoadMade()));
        Assert.Equal(original, all.Single(i => i.Id == original.Id));
        Assert.Equal(cover.Id, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(m => m.Id == file.Id && m.RecycledUtc != 0));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task Renaming_a_file_or_a_folder_is_kept_from_a_name_only_by_a_record_with_a_thumbnail_or_a_tag() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("photos");
        string path = Fake.Make(folder, "dog.jpg", Dog), made = Fake.Make(folder, "cat.jpg", Cat), source = Fake.Make(folder, "video.mp4", Cat);
        var (file, _, tie) = await MadeFrom(rig, made, source);
        var (item, _) = await rig.WithRecord(path);
        File.Delete(made);
        Assert.Equal(made, await rig.Engine.RenameFile(path, "cat.jpg"));
        Assert.Equal(item.Id, (await rig.RecordAt(made))!.Id);
        Assert.NotEqual(0, (await rig.Library.LoadItems()).Single(i => i.Id == file.Id).RecycledUtc);

        // A folder: what is recorded under its new name holds nothing.
        string gone = rig.Folder("old name"), inside = Fake.Make(gone, "a.jpg", Cat), from = Fake.Make(gone, "b.mp4", Cat);
        var (file2, source2, tie2) = await MadeFrom(rig, inside, from);
        File.Delete(inside);
        File.Delete(from);
        Directory.Delete(gone);
        Assert.Equal(gone, await rig.Engine.RenameFolder(folder, "old name"));
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(gone, "cat.jpg")))!.Id);
        var all = await rig.Library.LoadItems();
        Assert.All([file2.Id, source2.Id], id => Assert.NotEqual(0, all.Single(i => i.Id == id).RecycledUtc));
        Assert.Equal([tie, tie2], (await rig.Library.LoadMade()).OrderBy(m => m.Id));
        // (The video the other file was made from went along with its folder.)
        Assert.Equal(Path.Combine(gone, "video.mp4"), rig.Host.Volumes.FullPath(all.Single(i => i.Id == tie.SourceItemId).Place));
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(m => m.Id == file2.Id && m.RecycledUtc != 0));

        // A thumbnail in the thumbnail bin, or a tag alone, keeps the name as before.
        foreach (bool tagOnly in new[] { false, true }) {
            string kept = Fake.Make(gone, tagOnly ? "tagged.jpg" : "binned.jpg", Cat);
            var stamp = FileIdentity.Of(kept)!.Value;
            var keeper = await rig.Library.EnsureItem(new ItemRecord { Place = (await rig.Host.StoreFor(kept))!.Value, Size = stamp.Size, ModifiedFt = stamp.ModifiedFt, CreatedFt = stamp.CreatedFt, FileId = stamp.FileId });
            if (tagOnly) await rig.Library.AddTag(keeper.Id, "고양이");
            else await rig.Library.AddCover(new CoverRecord { ItemId = keeper.Id, Width = 300, Height = 400, TrashedUtc = 5 });
            File.Delete(kept);
            var problem = await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(Path.Combine(gone, "cat.jpg"), Path.GetFileName(kept)));
            Assert.Equal(FileTexts.OldRecordsLeft.Now, problem.Message);
            Assert.True(File.Exists(Path.Combine(gone, "cat.jpg")));
            Assert.Equal(keeper, await rig.RecordAt(kept));
        }
        string blocked = rig.Folder("blocked"), one = Fake.Make(blocked, "c.jpg", Cat);
        await rig.WithRecord(one, "새");
        File.Delete(one);
        Directory.Delete(blocked);
        Assert.Equal(FileTexts.OldRecordsLeft.Now, (await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFolder(gone, "blocked"))).Message);
        Assert.True(Directory.Exists(gone));
    }

    [Fact]
    public async Task A_batch_paused_in_the_middle_of_a_file_lets_go_of_it_and_goes_on_from_the_same_byte() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        byte[] big = Fake.Bytes(40 << 20, 24);
        string path = Fake.Make(rig.Folder("from"), "movie.bin", big);
        var (item, _) = await rig.WithRecord(path);
        Batch? batch = null;
        bool asked = false;
        rig.AtPoint = (point, _) => { if (point == "midcopy" && !asked) { asked = true; rig.Engine.Pause(batch!); } };
        batch = await rig.Send(false, to, path);
        await Rig.Until(() => batch.State == BatchState.Paused);
        string half = Assert.Single(Rig.Temps(to));
        long offset = new FileInfo(half).Length;
        Assert.InRange(offset, 1, big.Length - 1);
        Assert.Equal(offset, batch.DoneBytes);
        Assert.True(Fake.Holds(path, big));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // nobody holds the original
        Assert.Equal(1, await rig.UnfinishedJobs());
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Done, batch.State);
        Assert.True(Fake.Holds(Path.Combine(to, "movie.bin"), big));
        Assert.False(File.Exists(path));
        Assert.Empty(Rig.Temps(to));
        // It went on into the same half-copied file.
        var steps = await rig.Library.LoadSteps(batch.Files[0].JobId);
        Assert.Equal(Path.GetFileName(half), steps.Single(s => s.Step == JobStep.Placing).TempName);
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(to, "movie.bin")))!.Id);
    }

    [Fact]
    public async Task A_cancelled_batch_takes_its_half_copied_file_away_and_leaves_the_originals_whole() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to"), from = rig.Folder("from");
        byte[] big = Fake.Bytes(20 << 20, 25);
        string first = Fake.Make(from, "movie.bin", big), second = Fake.Make(from, "dog.bin", Dog);
        Batch? batch = null;
        bool asked = false;
        rig.AtPoint = (point, _) => { if (point == "midcopy" && !asked) { asked = true; rig.Engine.Cancel(batch!); } };
        batch = await rig.Send(false, to, first, second);
        await rig.Idle();
        await Rig.Until(() => batch.State == BatchState.Cancelled);
        Assert.True(Fake.Holds(first, big));
        Assert.True(Fake.Holds(second, Dog));
        Assert.Empty(Directory.GetFiles(to));
        await Rig.Until(() => rig.UnfinishedJobs().GetAwaiter().GetResult() == 0);
    }

    [Fact]
    public async Task A_paused_batch_that_is_cancelled_takes_its_half_copied_file_away_too() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        byte[] big = Fake.Bytes(20 << 20, 26);
        string path = Fake.Make(rig.Folder("from"), "movie.bin", big);
        Batch? batch = null;
        bool asked = false;
        rig.AtPoint = (point, _) => { if (point == "midcopy" && !asked) { asked = true; rig.Engine.Pause(batch!); } };
        batch = await rig.Send(false, to, path);
        await Rig.Until(() => batch.State == BatchState.Paused);
        Assert.Single(Rig.Temps(to));
        rig.Engine.Cancel(batch);
        await Rig.Until(() => Rig.Temps(to).Length == 0);
        await rig.Idle();
        Assert.Equal(BatchState.Cancelled, batch.State);
        Assert.True(Fake.Holds(path, big));
        await Rig.Until(() => rig.UnfinishedJobs().GetAwaiter().GetResult() == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_puts_moved_files_back_and_gives_a_renamed_one_its_old_name(bool across) {
        await using var rig = await Rig.Open(across);
        string from = rig.Folder("from"), to = rig.Folder("to");
        string dog = Fake.Make(from, "dog.bin", Dog), cat = Fake.Make(from, "cat.bin", Cat);
        Fake.Make(to, "cat.bin", Dog);
        var (item, _) = await rig.WithRecord(cat);
        await rig.Send(false,
            new TransferItem { From = dog, TargetFolder = to },
            new TransferItem { From = cat, TargetFolder = to, Decided = ConflictChoice.KeepBoth });
        await rig.Idle();
        Assert.True(File.Exists(Path.Combine(to, "cat (2).bin")));
        Assert.True(rig.Engine.CanUndo);
        var undone = await rig.Engine.UndoLast();
        await rig.Idle();
        Assert.Empty(undone!.Rejected);
        Assert.True(Fake.Holds(dog, Dog));
        Assert.True(Fake.Holds(cat, Cat));
        Assert.False(File.Exists(Path.Combine(to, "dog.bin")));
        Assert.False(File.Exists(Path.Combine(to, "cat (2).bin")));
        Assert.True(Fake.Holds(Path.Combine(to, "cat.bin"), Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(cat))!.Id);
        // An undo is not itself undone by the next Ctrl+Z.
        Assert.False(rig.Engine.CanUndo);
    }

    [Fact]
    public async Task Many_small_moves_inside_a_drive_are_written_down_together_and_all_arrive() {
        await using var rig = await Rig.Open(chunk: 64);
        string from = rig.Folder("from"), to = rig.Folder("to");
        var files = new List<string>();
        for (int i = 0; i < 150; i++) files.Add(Fake.Make(from, "meme " + i + ".bin", Fake.Bytes(300 + i, 100 + i)));
        var (item, _) = await rig.WithRecord(files[77]);
        var (last, _) = await rig.WithRecord(files[149], "밈");
        // One of them can't go: a file with its name is already there.
        Fake.Make(to, "meme 5.bin", Cat);
        var batch = await rig.Send(false, to, files.ToArray());
        await rig.Idle();
        Assert.Equal(149, batch.Count(FileOutcome.Moved));
        Assert.Equal(1, batch.Count(FileOutcome.Failed));
        Assert.Equal("meme 5.bin", batch.Files.Single(f => f.Outcome == FileOutcome.Failed).Name);
        Assert.Single(Directory.GetFiles(from));
        Assert.Equal(150, Directory.GetFiles(to).Length);
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(to, "meme 77.bin")))!.Id);
        Assert.Equal(last.Id, (await rig.RecordAt(Path.Combine(to, "meme 149.bin")))!.Id);
        Assert.Equal(0, await rig.UnfinishedJobs());
        Assert.Equal(149, batch.MovedPairs.Count);
    }

    [Fact]
    public async Task A_folder_that_is_a_doorway_to_another_disk_is_not_crossed_by_a_rename() {
        await using var rig = await Rig.Open();
        string from = rig.Folder("from"), here = rig.Folder("here"), mounted = rig.Folder("mounted");
        string dog = Fake.Make(from, "dog.bin", Dog), cat = Fake.Make(from, "cat.bin", Cat), third = Fake.Make(from, "third.bin", Dog);
        var (item, _) = await rig.WithRecord(cat);
        // "mounted" has the drive's letter but is another disk.
        rig.SerialOf = folder => PathText.Same(folder, mounted) ? 0xABCD1234u : null;
        var batch = await rig.Send(false,
            new TransferItem { From = dog, TargetFolder = here },
            new TransferItem { From = cat, TargetFolder = mounted },
            new TransferItem { From = third, TargetFolder = here });
        await rig.Idle();
        Assert.Equal(3, batch.Count(FileOutcome.Moved));
        Assert.True(Fake.Holds(Path.Combine(mounted, "cat.bin"), Cat));
        Assert.False(File.Exists(cat));
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(mounted, "cat.bin")))!.Id);
        // The two that stayed on the disk were renames; the one that crossed was copied, with every step written down.
        JobStep[] Steps(int i) => rig.Library.LoadSteps(batch.Files[i].JobId).GetAwaiter().GetResult().Select(s => s.Step).ToArray();
        Assert.Equal(new[] { JobStep.Queued, JobStep.Placing, JobStep.RecordsFixed }, Steps(0));
        Assert.Equal(new[] { JobStep.Queued, JobStep.Copying, JobStep.CopyFlushed, JobStep.Placing, JobStep.RecordsFixed, JobStep.Done }, Steps(1));
        Assert.Equal(new[] { JobStep.Queued, JobStep.Placing, JobStep.RecordsFixed }, Steps(2));
    }

    [Fact]
    public async Task While_two_drives_look_like_the_same_one_nothing_is_sent() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        byte[] big = Fake.Bytes(12 << 20, 27);
        string path = Fake.Make(rig.Folder("from"), "movie.bin", big);
        Batch? batch = null;
        bool asked = false;
        rig.AtPoint = (point, _) => { if (point == "midcopy" && !asked) { asked = true; rig.Engine.Pause(batch!); } };
        batch = await rig.Send(false, to, path);
        await Rig.Until(() => batch.State == BatchState.Paused);
        // A second disk with the same serial number, size and file system is plugged in (a disk cloned whole).
        var twin = rig.Drive with { Letter = rig.Drive.Letter == "Q" ? "R" : "Q" };
        await rig.Host.Use([rig.Drive, twin]);
        Assert.Null(rig.Host.Volumes.FullPath(batch.Files[0].Source));
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Paused, batch.State);
        Assert.Equal(FileTexts.DriveUnclear.Now, batch.Note);
        Assert.True(Fake.Holds(path, big));
        Assert.False(File.Exists(Path.Combine(to, "movie.bin")));
        // The drive unplugged altogether: the batch waits as it is.
        await rig.Host.Use([]);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Paused, batch.State);
        Assert.Equal(FileTexts.DriveNotConnected.Now, batch.Note);
        // Only the one drive again: it goes on.
        await rig.Host.Use([rig.Drive]);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Done, batch.State);
        Assert.True(Fake.Holds(Path.Combine(to, "movie.bin"), big));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_waiting_batch_can_be_turned_into_a_copy_and_put_first() {
        await using var rig = await Rig.Open();
        string from = rig.Folder("from"), to = rig.Folder("to"), other = rig.Folder("other");
        string dog = Fake.Make(from, "dog.bin", Dog), cat = Fake.Make(from, "cat.bin", Cat);
        // Held back while the first batch is looked at: the queue's thread is kept busy at its first point.
        using var hold = new ManualResetEventSlim(false);
        rig.AtPoint = (point, _) => { if (point == "placing") hold.Wait(TimeSpan.FromSeconds(30)); };
        var first = await rig.Send(false, to, dog);
        var second = await rig.Send(false, other, cat);
        rig.Engine.Pause(second);
        Assert.True(rig.Engine.CanSwitch(second));
        var switched = rig.Engine.Switch(second);
        rig.Engine.Reorder(second, 0);
        Assert.Equal(second.Id, rig.Engine.Batches[0].Id);
        hold.Set();
        Assert.True(await switched);
        rig.Engine.Resume(second);
        await rig.Idle();
        Assert.True(second.Copy);
        Assert.Equal(FileOutcome.Copied, second.Files[0].Outcome);
        Assert.True(Fake.Holds(cat, Cat));
        Assert.True(Fake.Holds(Path.Combine(other, "cat.bin"), Cat));
        Assert.Equal(FileOutcome.Moved, first.Files[0].Outcome);
        rig.Engine.ClearEnded();
        Assert.Empty(rig.Engine.Batches);
    }

    [Fact]
    public void What_a_journal_row_carries_survives_being_written_as_text() {
        var options = new JobOptions {
            Decided = ConflictChoice.KeepBoth, SeenSize = 12345, SeenModifiedFt = 133_000_000_000_000_000, RestoreName = "개 = 고양이; (2).jpg",
            Undo = true, Verify = true, MakeFolder = true, WholeFolder = true, Title = "여행 2024 → 외장 하드",
        };
        Assert.Equal(options, JobOptions.Parse(options.ToText()));
        Assert.Equal(new JobOptions(), JobOptions.Parse(""));
        Assert.Equal(new JobOptions(), JobOptions.Parse(new JobOptions().ToText()));
    }
}

public class RenameAndRecycleTests {
    static readonly byte[] Dog = Fake.Bytes(90_000, 31), Cat = Fake.Bytes(80_000, 32);

    [Fact]
    public async Task Batch_rename_swaps_records_undoes_and_refuses_overwrite() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("group");
        string a = Fake.Make(folder, "a.bin", Dog), b = Fake.Make(folder, "b.bin", Cat);
        var (item, cover) = await rig.WithRecord(a);
        await rig.Engine.RenameFiles([(a, "b.bin"), (b, "a.bin")]);
        Assert.True(Fake.Holds(a, Cat) && Fake.Holds(b, Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(b))!.Id);
        await rig.Engine.UndoLast();
        Assert.True(Fake.Holds(a, Dog) && Fake.Holds(b, Cat));
        Assert.Equal(item.Id, (await rig.RecordAt(a))!.Id);
        Assert.Equal(cover.Id, Assert.Single(await rig.Library.LoadCovers()).Id);
        await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFiles([(a, "b.bin")]));
        Assert.True(Fake.Holds(a, Dog) && Fake.Holds(b, Cat));
    }

    [Fact]
    public async Task A_renamed_file_keeps_its_cover_and_tag_and_can_be_put_back() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string path = Fake.Make(folder, "dog.bin", Dog);
        var (item, cover) = await rig.WithRecord(path);
        string renamed = await rig.Engine.RenameFile(path, "멍멍이 (1).bin");
        Assert.Equal(Path.Combine(folder, "멍멍이 (1).bin"), renamed);
        Assert.False(File.Exists(path));
        Assert.True(Fake.Holds(renamed, Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(renamed))!.Id);
        Assert.Equal(cover.Id, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Equal(0, await rig.UnfinishedJobs());
        await rig.Engine.UndoLast();
        Assert.True(Fake.Holds(path, Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(path))!.Id);
    }

    [Fact]
    public async Task Only_the_case_of_a_name_can_be_changed_too() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string path = Fake.Make(folder, "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(path);
        await rig.Engine.RenameFile(path, "DOG.bin");
        Assert.Equal("DOG.bin", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
        var now = await rig.RecordAt(path);
        Assert.Equal(item.Id, now!.Id);
        Assert.Equal("DOG.bin", now.Place.Name);
    }

    [Fact]
    public async Task A_rename_does_not_wait_for_a_long_batch_to_end() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to"), pets = rig.Folder("pets");
        string movie = Fake.Make(rig.Folder("from"), "movie.bin", Fake.Bytes(12 << 20, 33));
        string dog = Fake.Make(pets, "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(dog);
        // The queue's thread is held in the middle of a big file.
        using var hold = new ManualResetEventSlim(false);
        using var reached = new ManualResetEventSlim(false);
        rig.AtPoint = (point, _) => { if (point == "midcopy") { reached.Set(); hold.Wait(TimeSpan.FromSeconds(30)); } };
        var batch = await rig.Send(false, to, movie);
        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)));
        string renamed = await rig.Engine.RenameFile(dog, "멍멍이.bin").WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(Fake.Holds(renamed, Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(renamed))!.Id);
        Assert.Equal(BatchState.Running, batch.State);
        // The file the queue is copying right now is in use: it can't be renamed or recycled from under it.
        await Assert.ThrowsAnyAsync<IOException>(() => rig.Engine.RenameFile(movie, "other.bin"));
        Assert.Single((await rig.Engine.Recycle([movie])).Failed);
        hold.Set();
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.True(File.Exists(Path.Combine(to, "movie.bin")));
    }

    [Fact]
    public async Task A_name_that_is_taken_or_can_not_be_a_name_changes_nothing() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string path = Fake.Make(folder, "dog.bin", Dog);
        Fake.Make(folder, "cat.bin", Cat);
        await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(path, "cat.bin"));
        await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(path, "a:b.bin"));
        await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(path, "ends with dot."));
        await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(path, "  "));
        using (rig.Guard.Take(path, 0, "cover"))
            await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFile(path, "held.bin"));
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(Path.Combine(folder, "cat.bin"), Cat));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task A_renamed_folder_takes_the_records_of_everything_inside_it_along() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("trip 🐶");
        string inner = Path.Combine(folder, "day 1");
        string dog = Fake.Make(folder, "dog.bin", Dog), cat = Fake.Make(inner, "cat.bin", Cat);
        string beside = Fake.Make(rig.Folder("trip 🐶 2"), "dog.bin", Dog);   // a folder whose name only begins the same
        var (dogItem, _) = await rig.WithRecord(dog);
        var (catItem, _) = await rig.WithRecord(cat);
        var (besideItem, _) = await rig.WithRecord(beside);
        var shelf = await rig.Library.AddShelfFolder((await rig.Host.StoreFor(inner))!.Value);
        // One file of the folder is in the Recycle Bin by then.
        string binned = Fake.Make(folder, "binned.bin", Cat);
        var (binnedItem, _) = await rig.WithRecord(binned, "휴지통");
        Assert.Single((await rig.Engine.Recycle([binned])).Recycled);
        string renamed = await rig.Engine.RenameFolder(folder, "여행");
        Assert.False(Directory.Exists(folder));
        Assert.Equal(dogItem.Id, (await rig.RecordAt(Path.Combine(renamed, "dog.bin")))!.Id);
        // Its record waits where Windows will put the file back: under the folder's old name, in the records on disk and in
        // those in memory.
        var waits = (await rig.Library.LoadItems()).Single(i => i.Id == binnedItem.Id);
        Assert.NotEqual(0, waits.RecycledUtc);
        Assert.Equal(binned, rig.Host.Volumes.FullPath(waits.Place));
        var inMemory = new LibraryModel(rig.Host.Volumes, [], [waits, dogItem], []).After([], [], [], [((await rig.Host.StoreFor(folder))!.Value, (await rig.Host.StoreFor(renamed))!.Value)], null);
        Assert.Equal(binned, rig.Host.Volumes.FullPath(inMemory.Item(binnedItem.Id)!.Place));
        Assert.Equal(Path.Combine(renamed, "dog.bin"), rig.Host.Volumes.FullPath(inMemory.Item(dogItem.Id)!.Place));
        Assert.Equal(catItem.Id, (await rig.RecordAt(Path.Combine(renamed, "day 1", "cat.bin")))!.Id);
        Assert.Equal(besideItem.Id, (await rig.RecordAt(beside))!.Id);
        var shelfNow = Assert.Single(await rig.Library.LoadShelf());
        Assert.Equal(shelf.Id, shelfNow.Id);
        Assert.Equal(Path.Combine(renamed, "day 1"), rig.Host.Volumes.FullPath(shelfNow.Place));
        Assert.Contains(rig.Host.Changes, c => c.Folder == (folder, renamed));
        // A cover is being made from a file inside: the folder stays as it is.
        using (rig.Guard.Take(Path.Combine(renamed, "dog.bin"), 0, "cover"))
            await Assert.ThrowsAsync<IOException>(() => rig.Engine.RenameFolder(renamed, "다른 이름"));
        // And back.
        await rig.Engine.UndoLast();
        Assert.True(Fake.Holds(dog, Dog));
        Assert.Equal(dogItem.Id, (await rig.RecordAt(dog))!.Id);
        Assert.Equal(catItem.Id, (await rig.RecordAt(cat))!.Id);
        // The file comes out of the Recycle Bin, to where it was: it has its record, cover and tag again.
        File.Move(Directory.GetFiles(rig.Bin).Single(f => f.EndsWith("binned.bin", StringComparison.Ordinal)), binned);
        await OriginalFinder.Sweep(rig.Library, rig.Host, [waits]);
        Assert.Equal(binnedItem.Id, (await rig.RecordAt(binned))!.Id);
        Assert.Equal("휴지통", Assert.Single(await rig.Library.LoadItemTags(), t => t.ItemId == binnedItem.Id).Tag);
    }

    [Fact]
    public async Task A_whole_folder_sent_inside_its_drive_moves_in_one_step_with_its_records() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("trip"), to = rig.Folder("album");
        string dog = Fake.Make(folder, "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(dog);
        var batch = await rig.Send(false, new TransferItem { From = folder, TargetFolder = to, WholeFolder = true });
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.False(Directory.Exists(folder));
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "dog.bin"), Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(to, "trip", "dog.bin")))!.Id);
        // A folder can't go into itself, and not onto a name that is taken.
        var into = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = to, TargetFolder = Path.Combine(to, "trip"), WholeFolder = true }] });
        Assert.Null(into.Batch);
        Assert.Contains(FileTexts.IntoItself.Now, Assert.Single(into.Rejected));
        // Undo brings it back.
        await rig.Engine.UndoLast();
        await rig.Idle();
        Assert.True(Fake.Holds(dog, Dog));
        Assert.Equal(item.Id, (await rig.RecordAt(dog))!.Id);
    }

    [Fact]
    public async Task A_recycled_original_has_its_covers_and_tags_again_when_it_is_restored_and_another_file_there_has_not() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string dog = Fake.Make(folder, "dog.bin", Dog), cat = Fake.Make(folder, "cat.bin", Cat), plain = Fake.Make(folder, "plain.bin", Cat);
        var (dogItem, dogCover) = await rig.WithRecord(dog);
        var (catItem, _) = await rig.WithRecord(cat, "고양이");
        RecycleReport report;
        using (rig.Guard.Take(cat, 0, "cover")) report = await rig.Engine.Recycle([dog, cat, plain, Path.Combine(folder, "nothing.bin")]);
        Assert.Equal(new[] { dog, plain }, report.Recycled);
        Assert.Equal(1, report.Held);
        Assert.Single(report.Failed);
        Assert.False(File.Exists(dog));
        Assert.True(Fake.Holds(cat, Cat));
        Assert.Equal(2, Directory.GetFiles(rig.Bin).Length);
        // The record is kept with its cover and tag, and waits: nothing at that place has it meanwhile.
        var went = (await rig.Library.LoadItems()).Single(i => i.Id == dogItem.Id);
        Assert.NotEqual(0, went.RecycledUtc);
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(i => i.Id == dogItem.Id && i.RecycledUtc != 0));
        Assert.Null(await rig.RecordAt(dog));
        Assert.Equal(0, (await rig.Library.LoadItems()).Single(i => i.Id == catItem.Id).RecycledUtc);
        Assert.Equal(0, await rig.UnfinishedJobs());
        // Another file of about the same size takes its name: it gets nothing, and may have a record of its own.
        Fake.Make(folder, "dog.bin", Fake.Bytes(Dog.Length + 100, 77));
        await OriginalFinder.Sweep(rig.Library, rig.Host, [went]);
        Assert.Null(await rig.RecordAt(dog));
        var (other, otherCover) = await rig.WithRecord(dog, "다른 강아지");
        Assert.NotEqual(dogItem.Id, other.Id);
        Assert.Equal(otherCover.Id, Assert.Single(await rig.Library.LoadCovers(), c => c.ItemId == other.Id).Id);
        // The other one leaves with its record, and the one from the bin comes back: it has its own again.
        await rig.Engine.RenameFile(dog, "away.bin");
        File.Move(Directory.GetFiles(rig.Bin).Single(f => f.EndsWith("dog.bin", StringComparison.Ordinal)), dog);
        await OriginalFinder.Sweep(rig.Library, rig.Host, [went]);
        Assert.Equal(dogItem.Id, (await rig.RecordAt(dog))!.Id);
        Assert.Equal(0, (await rig.RecordAt(dog))!.MissingSinceUtc);
        Assert.Contains(await rig.Library.LoadCovers(), c => c.Id == dogCover.Id && c.ItemId == dogItem.Id);
        Assert.Equal("강아지", Assert.Single(await rig.Library.LoadItemTags(), t => t.ItemId == dogItem.Id).Tag);
        Assert.Equal(other.Id, (await rig.RecordAt(Path.Combine(folder, "away.bin")))!.Id);
    }

    [Fact]
    public async Task The_real_recycle_bin_takes_a_file_and_never_deletes_it_for_good() {
        await using var rig = await Rig.Open();
        rig.Host.RecycleWith = null;   // the real one, with one made-up file that is taken out of the bin again below
        string name = "GanJik test " + Guid.NewGuid().ToString("N")[..10] + ".bin";
        string path = Fake.Make(rig.Folder("pets"), name, Dog);
        await rig.WithRecord(path);
        try {
            var report = await rig.Engine.Recycle([path]);
            Assert.Equal(new[] { path }, report.Recycled);
            Assert.False(File.Exists(path));
            var went = Assert.Single(await rig.Library.LoadItems());
            Assert.NotEqual(0, went.RecycledUtc);
            // (A file that is in the bin is not found by its number and taken for the original.)
            Assert.Equal(OriginalState.Missing, OriginalFinder.Check(went, rig.Host.Volumes).State);
            // It is in the bin, whole.
            string inBin = Assert.Single(rig.Host.RecycledTo);
            if (inBin.Length > 0) Assert.True(Fake.Holds(inBin, Dog));
        } finally {
            Assert.True(RecycleBinTidy.Remove(path) >= 1, "The made-up file was not found in the Recycle Bin to take it out again: " + name);
        }
    }
}

/// <summary>Takes a made-up file the tests sent to the real Recycle Bin out of it again: only that one file.</summary>
static class RecycleBinTidy {
    public static int Remove(string originalPath) {
        string? letter = VolumeTable.LetterOf(originalPath);
        string? sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (letter == null || sid == null) return 0;
        string bin = letter + @":\$Recycle.Bin\" + sid;
        if (!Directory.Exists(bin)) return 0;
        // Windows keeps "$I…" (where the file came from) beside "$R…" (the file itself).
        byte[] wanted = System.Text.Encoding.Unicode.GetBytes(originalPath);
        int removed = 0;
        foreach (string info in Directory.GetFiles(bin, "$I*")) {
            try {
                if (new FileInfo(info).Length > 4096) continue;
                if (File.ReadAllBytes(info).AsSpan().IndexOf(wanted) < 0) continue;
                string file = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
                if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
                File.SetAttributes(info, FileAttributes.Normal);
                File.Delete(info);
                removed++;
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return removed;
    }
}

public class OriginalFinderTests {
    static readonly byte[] Dog = Fake.Bytes(120_000, 41);

    [Fact]
    public async Task An_original_is_found_where_it_is_after_a_rename_after_an_edit_and_not_when_it_is_gone() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string path = Fake.Make(folder, "dog.jpg", Dog);
        var (item, _) = await rig.WithRecord(path);
        var table = rig.Host.Volumes;
        Assert.Equal(OriginalState.There, OriginalFinder.Check(item, table).State);

        // Renamed outside the program: known by its file number, and the record follows it.
        string renamed = Path.Combine(rig.Folder("other"), "멍멍이.jpg");
        File.Move(path, renamed);
        var check = OriginalFinder.Check(item, table);
        if (item.FileId != 0) {
            Assert.Equal(OriginalState.Followed, check.State);
            Assert.Equal(renamed, check.Path);
            item = (await OriginalFinder.Note(rig.Library, rig.Host, check))!;
            Assert.Equal(item.Id, (await rig.RecordAt(renamed))!.Id);
        } else {
            Assert.Equal(OriginalState.Missing, check.State);
            item = (await OriginalFinder.Link(rig.Library, rig.Host, item, renamed))!;
        }

        // An edit of the same file keeps its record.
        File.WriteAllBytes(renamed, Fake.Bytes(Dog.Length + 5000, 42));
        check = OriginalFinder.Check(item, table);
        Assert.Equal(item.FileId == 0 ? OriginalState.Edited : OriginalState.There, check.State);
        item = (await OriginalFinder.Note(rig.Library, rig.Host, check))!;
        Assert.Equal(Dog.Length + 5000, item.Size);
        Assert.Equal(OriginalState.There, OriginalFinder.Check(item, table).State);

        // A new file of nearly the same size cannot claim a record with another file number.
        File.Delete(renamed);
        File.WriteAllBytes(renamed, Fake.Bytes(Dog.Length + 6000, 45));
        Assert.Equal(item.FileId == 0 ? OriginalState.Edited : OriginalState.Missing, OriginalFinder.Check(item, table).State);
        // Another file took its name (far bigger): not this original.
        File.Delete(renamed);
        File.WriteAllBytes(renamed, Fake.Bytes(4_000_000, 43));
        check = OriginalFinder.Check(item, table);
        Assert.Equal(OriginalState.Missing, check.State);
        item = (await OriginalFinder.Note(rig.Library, rig.Host, check))!;
        Assert.NotEqual(0, item.MissingSinceUtc);
        Assert.NotEqual(0, (await rig.RecordAt(renamed))!.MissingSinceUtc);

        // Its drive unplugged: nothing is concluded, and nothing is written.
        await rig.Host.Use([]);
        Assert.Equal(OriginalState.DriveAway, OriginalFinder.Check(item, rig.Host.Volumes).State);
    }

    [Fact]
    public async Task The_person_can_point_at_the_original_and_a_copy_is_known_by_its_content() {
        await using var rig = await Rig.Open(trust: false);
        string folder = rig.Folder("pets");
        string path = Fake.Make(folder, "dog.jpg", Dog);
        var (item, _) = await rig.WithRecord(path);
        item = (await OriginalFinder.Link(rig.Library, rig.Host, item, path, _ => false))!;
        Assert.NotNull(item.Signature);
        Assert.Equal(item.Signature, (await rig.RecordAt(path))!.Signature);
        // Copied elsewhere under another name of the same kind; other files of the same size are not it.
        string copy = Path.Combine(rig.Folder("usb"), "copy of dog.jpeg");
        File.Copy(path, copy);
        string lookAlike = Fake.Make(rig.Folder("usb"), "same size.jpg", Fake.Bytes(Dog.Length, 44));
        string otherKind = Path.Combine(rig.Folder("usb"), "dog.png");
        File.Copy(path, otherKind);
        Assert.Equal(copy, OriginalFinder.FindAmong(item, [otherKind, lookAlike, copy]));
        Assert.Null(OriginalFinder.FindAmong(item, [otherKind, lookAlike]));
        Assert.True(OriginalFinder.Matches(item, copy, rig.Host.Volumes, _ => false));
        Assert.False(OriginalFinder.Matches(item, lookAlike, rig.Host.Volumes, _ => false));
        // The person's choice is taken even for a file that looks different.
        var linked = await OriginalFinder.Link(rig.Library, rig.Host, item, lookAlike, _ => false);
        Assert.Equal(item.Id, (await rig.RecordAt(lookAlike))!.Id);
        Assert.NotEqual(item.Signature, linked!.Signature);
    }

    [Fact]
    public void A_big_files_signature_reads_only_pieces_of_it_and_still_tells_files_apart() {
        using var temp = new TempFolder();
        byte[] big = Fake.Bytes(9 << 20, 45);
        string a = Fake.Make(temp.Path, "a.bin", big);
        byte[] other = (byte[])big.Clone();
        other[0] ^= 1;
        string b = Fake.Make(temp.Path, "b.bin", other);
        string same = Fake.Make(temp.Path, "c.bin", big);
        Assert.Equal(OriginalFinder.Signature(a), OriginalFinder.Signature(same));
        Assert.NotEqual(OriginalFinder.Signature(a), OriginalFinder.Signature(b));
    }
}
