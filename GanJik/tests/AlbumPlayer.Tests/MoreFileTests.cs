using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

public class FolderSendingTests {
    static readonly byte[] Dog = Fake.Bytes(70_000, 61), Cat = Fake.Bytes(60_000, 62), Bird = Fake.Bytes(50_000, 63);

    // trip\dog.bin, trip\day 1\cat.bin, trip\day 1\night\bird.bin, trip\empty\ (nothing in it)
    static (string Trip, string Dog, string Cat, string Bird) MakeTrip(Rig rig) {
        string trip = rig.Folder("trip");
        string dog = Fake.Make(trip, "dog.bin", Dog);
        string cat = Fake.Make(Path.Combine(trip, "day 1"), "cat.bin", Cat);
        string bird = Fake.Make(Path.Combine(trip, "day 1", "night"), "bird.bin", Bird);
        Directory.CreateDirectory(Path.Combine(trip, "empty"));
        return (trip, dog, cat, bird);
    }

    [Fact]
    public async Task A_folder_sent_to_another_drive_goes_file_by_file_and_ends_up_whole_there_and_gone_here() {
        await using var rig = await Rig.Open(across: true);
        var (trip, dog, cat, bird) = MakeTrip(rig);
        string to = rig.Folder("album");
        var (dogItem, _) = await rig.WithRecord(dog);
        var (birdItem, _) = await rig.WithRecord(bird, "새");
        var shelf = await rig.Library.AddShelfFolder((await rig.Host.StoreFor(Path.Combine(trip, "day 1")))!.Value);
        var batch = await rig.Send(false, new TransferItem { From = trip, TargetFolder = to });
        await rig.Idle();
        Assert.Equal(BatchState.Done, batch.State);
        Assert.Equal(3, batch.Count(FileOutcome.Moved));
        string there = Path.Combine(to, "trip");
        Assert.True(Fake.Holds(Path.Combine(there, "dog.bin"), Dog));
        Assert.True(Fake.Holds(Path.Combine(there, "day 1", "cat.bin"), Cat));
        Assert.True(Fake.Holds(Path.Combine(there, "day 1", "night", "bird.bin"), Bird));
        Assert.True(Directory.Exists(Path.Combine(there, "empty")));
        Assert.False(Directory.Exists(trip));
        Assert.Equal(dogItem.Id, (await rig.RecordAt(Path.Combine(there, "dog.bin")))!.Id);
        Assert.Equal(birdItem.Id, (await rig.RecordAt(Path.Combine(there, "day 1", "night", "bird.bin")))!.Id);
        // The folder that was added to GanJik is an added folder at its new place.
        var now = Assert.Single(await rig.Library.LoadShelf());
        Assert.Equal(shelf.Id, now.Id);
        Assert.Equal(Path.Combine(there, "day 1"), rig.Host.Volumes.FullPath(now.Place));
    }

    [Fact]
    public async Task A_folder_that_keeps_a_file_stays_with_just_that_file() {
        await using var rig = await Rig.Open(across: true);
        var (trip, dog, cat, _) = MakeTrip(rig);
        string to = rig.Folder("album");
        // One file can't go: a file with its name is already at the new place and nobody was asked.
        Fake.Make(Path.Combine(to, "trip", "day 1"), "cat.bin", Dog);
        var batch = await rig.Send(false, new TransferItem { From = trip, TargetFolder = to });
        await rig.Idle();
        Assert.Equal(2, batch.Count(FileOutcome.Moved));
        Assert.Equal(1, batch.Count(FileOutcome.Failed));
        Assert.False(File.Exists(dog));
        Assert.True(Fake.Holds(cat, Cat));
        // Only what the batch emptied is gone: "night" and "empty"; "day 1" and "trip" still hold the file.
        Assert.False(Directory.Exists(Path.Combine(trip, "day 1", "night")));
        Assert.False(Directory.Exists(Path.Combine(trip, "empty")));
        Assert.Equal(new[] { Path.Combine(trip, "day 1") }, Directory.GetFileSystemEntries(trip));
    }

    [Fact]
    public async Task A_copied_folder_leaves_everything_here_as_it_is() {
        await using var rig = await Rig.Open();
        var (trip, dog, _, bird) = MakeTrip(rig);
        string to = rig.Folder("album");
        var batch = await rig.Send(true, new TransferItem { From = trip, TargetFolder = to });
        await rig.Idle();
        Assert.Equal(3, batch.Count(FileOutcome.Copied));
        Assert.True(Fake.Holds(dog, Dog));
        Assert.True(Fake.Holds(bird, Bird));
        Assert.True(Directory.Exists(Path.Combine(trip, "empty")));
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "day 1", "night", "bird.bin"), Bird));
        Assert.True(Directory.Exists(Path.Combine(to, "trip", "empty")));
    }

    [Fact]
    public async Task Same_name_files_are_found_before_anything_is_queued_and_each_answer_is_kept_for_its_file() {
        await using var rig = await Rig.Open(across: true);
        var (trip, dog, cat, bird) = MakeTrip(rig);
        string to = rig.Folder("album");
        string loose = Fake.Make(rig.Folder("loose"), "note.bin", Dog);
        // At the new place already: a file with the loose file's name, and two with the names of files inside the folder.
        Fake.Make(to, "note.bin", Bird);
        Fake.Make(Path.Combine(to, "trip"), "dog.bin", Cat);
        Fake.Make(Path.Combine(to, "trip", "day 1"), "cat.bin", Bird);
        var request = new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = to }, new TransferItem { From = loose, TargetFolder = to }] };
        var same = await rig.Engine.SameNames(request);
        Assert.Equal(new[] { loose, cat, dog }, same.Select(s => s.From).OrderBy(s => s, StringComparer.Ordinal));
        Assert.All(same, s => Assert.True(s.SeenSize > 0 && s.SeenModifiedFt != 0));
        var answers = new Dictionary<string, SameNameAnswer>();
        foreach (var one in same) {
            var choice = one.From == dog ? ConflictChoice.Replace : one.From == cat ? ConflictChoice.KeepBoth : ConflictChoice.Skip;
            answers[one.From.ToUpperInvariant()] = new SameNameAnswer(choice, one.SeenSize, one.SeenModifiedFt);   // the case of a path does not matter
        }
        var result = await rig.Engine.Enqueue(request with { Answers = answers });
        await rig.Idle();
        var batch = result.Batch!;
        Assert.Equal(3, batch.Count(FileOutcome.Moved));
        Assert.Equal(1, batch.Count(FileOutcome.Skipped));
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "dog.bin"), Dog));                 // replaced
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(rig.Bin)), Cat));          // the old one is in the bin
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "day 1", "cat.bin"), Bird));       // kept
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "day 1", "cat (2).bin"), Cat));    // both
        Assert.True(Fake.Holds(Path.Combine(to, "note.bin"), Bird));                       // the one that was there stays
        Assert.True(Fake.Holds(loose, Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "trip", "day 1", "night", "bird.bin"), Bird));
        Assert.False(Directory.Exists(trip));
        // Asked again now, nothing collides with a folder that is gone.
        Assert.Single(await rig.Engine.SameNames(request));
    }

    [Fact]
    public async Task A_folder_is_not_sent_into_itself_onto_a_file_or_where_it_already_is() {
        await using var rig = await Rig.Open(across: true);
        var (trip, dog, _, _) = MakeTrip(rig);
        string to = rig.Folder("album");
        File.WriteAllText(Path.Combine(to, "trip"), "a file that has the folder's name");
        var onto = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = to }] });
        Assert.Null(onto.Batch);
        Assert.Contains(FileTexts.FileWithThatName.Now, Assert.Single(onto.Rejected));
        var into = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = Path.Combine(trip, "day 1") }] });
        Assert.Null(into.Batch);
        Assert.Contains(FileTexts.IntoItself.Now, Assert.Single(into.Rejected));
        var same = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = rig.Temp.Path }] });
        Assert.Null(same.Batch);
        Assert.Empty(same.Rejected);
        var own = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = rig.Temp.Path, TargetFolder = to }] });
        Assert.Null(own.Batch);   // the folder that holds GanJik's own records
        Assert.True(Fake.Holds(dog, Dog));
    }
}

public class MoveDetailsTests {
    static readonly byte[] Dog = Fake.Bytes(200_000, 71);

    [Fact]
    public async Task With_the_check_after_copying_on_a_move_still_arrives_whole() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        byte[] big = Fake.Bytes(9 << 20, 72);
        string path = Fake.Make(rig.Folder("from"), "movie.bin", big);
        var result = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = path, TargetFolder = to }], Verify = true });
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, result.Batch!.Files[0].Outcome);
        Assert.True(result.Batch.Verify);
        Assert.True(Fake.Holds(Path.Combine(to, "movie.bin"), big));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_read_only_original_arrives_read_only_and_is_still_deleted_from_its_old_place() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        var created = File.GetCreationTimeUtc(path);
        var written = File.GetLastWriteTimeUtc(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, batch.Files[0].Outcome);
        string arrived = Path.Combine(to, "dog.bin");
        Assert.False(File.Exists(path));
        Assert.True((File.GetAttributes(arrived) & FileAttributes.ReadOnly) != 0);
        Assert.True((File.GetAttributes(arrived) & FileAttributes.Hidden) == 0);
        // The file keeps the times it had.
        Assert.Equal(created, File.GetCreationTimeUtc(arrived));
        Assert.Equal(written, File.GetLastWriteTimeUtc(arrived));
        File.SetAttributes(arrived, FileAttributes.Normal);
    }

    [Fact]
    public async Task An_original_that_changed_after_it_was_copied_is_not_deleted() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(path);
        rig.AtPoint = (point, _) => { if (point == "fixed") File.AppendAllText(path, "saved again by another program"); };
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.CopiedOriginalKept, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.OriginalChanged.Now, batch.Files[0].Why);
        Assert.True(File.Exists(path));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Dog));
        // The covers went with the copy that was made; nothing is put back by an undo (both files are whole).
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(to, "dog.bin")))!.Id);
        Assert.False(rig.Engine.CanUndo);
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task An_original_another_program_holds_open_stays_and_the_person_is_told() {
        await using var rig = await Rig.Open(across: true);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        FileStream? held = null;
        rig.AtPoint = (point, _) => {
            if (point == "fixed") held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (point == "removed") held?.Dispose();
        };
        var batch = await rig.Send(false, to, path);
        await rig.Idle();
        Assert.Equal(FileOutcome.CopiedOriginalKept, batch.Files[0].Outcome);
        Assert.StartsWith(FileTexts.OriginalNotDeleted.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(Path.Combine(to, "dog.bin"), Dog));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_file_to_be_replaced_is_looked_at_once_more_right_before_it_goes(bool across) {
        await using var rig = await Rig.Open(across);
        string to = rig.Folder("to");
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        string old = Fake.Make(to, "dog.bin", Fake.Bytes(150_000, 76));
        var seen = FileIdentity.Of(old)!.Value;
        byte[] other = Fake.Bytes(123_000, 75);
        // After the answer was checked (and, to another drive, after the long copy), another file takes the place
        // of the one the person said to replace.
        rig.AtPoint = (point, _) => { if (point == (across ? "copied" : "landed")) File.WriteAllBytes(old, other); };
        var batch = await rig.Send(false, new TransferItem {
            From = path, TargetFolder = to, Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt,
        });
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.ChangedAfterAnswer.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(path, Dog));
        Assert.True(Fake.Holds(old, other));
        Assert.False(Directory.Exists(rig.Bin));
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task A_target_folder_that_is_not_there_is_made_only_when_asked_for() {
        await using var rig = await Rig.Open();
        string from = rig.Folder("from");
        string dog = Fake.Make(from, "dog.bin", Dog), cat = Fake.Make(from, "cat.bin", Dog), same = Fake.Make(from, "same.bin", Dog);
        string missing = Path.Combine(rig.Temp.Path, "not there"), made = Path.Combine(rig.Temp.Path, "made", "deeper");
        var batch = await rig.Send(false,
            new TransferItem { From = dog, TargetFolder = missing },
            new TransferItem { From = cat, TargetFolder = made, MakeFolder = true },
            new TransferItem { From = same, TargetFolder = from });
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.TargetFolderGone.Now, batch.Files[0].Why);
        Assert.True(File.Exists(dog));
        Assert.False(Directory.Exists(missing));
        Assert.Equal(FileOutcome.Moved, batch.Files[1].Outcome);
        Assert.True(Fake.Holds(Path.Combine(made, "cat.bin"), Dog));
        Assert.Equal(FileOutcome.AlreadyThere, batch.Files[2].Outcome);
        Assert.True(File.Exists(same));
    }

    [Fact]
    public async Task The_register_of_work_behind_sees_the_batch_and_can_cancel_it() {
        await using var rig = await Rig.Open(across: true);
        var registry = new JobRegistry();
        bool cancelNow = false, cancelled = false;
        var engine = new TransferEngine(rig.Library, rig.Host, rig.Guard, registry, new FileWorkOptions {
            AlwaysCopyAcross = true,
            // In the middle of the second batch's file, the person clicks its [Cancel] in the list of work behind.
            Checkpoint = (point, _) => {
                if (point != "midcopy" || !cancelNow || cancelled) return;
                cancelled = true;
                registry.Cancel(registry.Snapshot().Single(j => j.IsOpen).Id);
            },
        });
        string to = rig.Folder("to");
        string small = Fake.Make(rig.Folder("from"), "dog.bin", Dog);
        var first = await engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = small, TargetFolder = to }], Title = "dog → to" });
        await Rig.Until(() => !engine.Busy);
        var info = Assert.Single(registry.Snapshot());
        Assert.Equal("dog → to", info.Title);
        Assert.Equal(JobKind2.Transfer, info.Kind);
        Assert.Equal(JobPhase.Done, info.Phase);
        Assert.Equal(FileOutcome.Moved, first.Batch!.Files[0].Outcome);

        // Cancelled from the progress button's list: the batch stops and takes its half-copied file away.
        byte[] big = Fake.Bytes(40 << 20, 73);
        string movie = Fake.Make(rig.Folder("from"), "movie.bin", big);
        cancelNow = true;
        var second = await engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = movie, TargetFolder = to }] });
        await Rig.Until(() => second.Batch!.State == BatchState.Cancelled);
        await Rig.Until(() => !engine.Busy);
        Assert.True(Fake.Holds(movie, big));
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(JobPhase.Cancelled, registry.Snapshot().Last().Phase);
        await engine.Shutdown();
    }

    [Fact]
    public async Task Closing_the_program_in_the_middle_of_a_file_pauses_it_and_the_next_start_goes_on() {
        using var temp = new TempFolder();
        byte[] big = Fake.Bytes(40 << 20, 74);
        string path, to;
        long itemId;
        await using (var rig = await Rig.Open(across: true, temp: temp)) {
            to = rig.Folder("to");
            path = Fake.Make(rig.Folder("from"), "movie.bin", big);
            itemId = (await rig.WithRecord(path)).Item.Id;
            Task? closing = null;
            rig.AtPoint = (point, _) => { if (point == "midcopy" && closing == null) closing = rig.Engine.Shutdown(); };
            var batch = await rig.Send(false, to, path);
            await Rig.Until(() => closing != null);
            await closing!;
            Assert.Equal(BatchState.Paused, batch.State);
            Assert.Single(Rig.Temps(to));
            Assert.True(Fake.Holds(path, big));
            // Nothing new starts while the program is on its way out.
            Assert.Null((await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = path, TargetFolder = to }] })).Batch);
        }
        await using var again = await Rig.Open(across: true, temp: temp);
        await again.Engine.Recover();
        var left = Assert.Single(again.Engine.Batches);
        Assert.Equal(FileTexts.LeftUnfinished.Now, left.Note);
        again.Engine.Resume(left);
        await again.Idle();
        Assert.True(Fake.Holds(Path.Combine(to, "movie.bin"), big));
        Assert.False(File.Exists(path));
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(itemId, (await again.RecordAt(Path.Combine(to, "movie.bin")))!.Id);
    }

    [Fact]
    public async Task A_crash_in_the_middle_of_a_file_stops_the_queue_at_once_and_the_next_start_goes_on() {
        using var temp = new TempFolder();
        byte[] big = Fake.Bytes(40 << 20, 75);
        string path, to;
        long itemId;
        await using (var rig = await Rig.Open(across: true, temp: temp)) {
            to = rig.Folder("to");
            path = Fake.Make(rig.Folder("from"), "movie.bin", big);
            itemId = (await rig.WithRecord(path)).Item.Id;
            Task? stopped = null;
            var clock = new System.Diagnostics.Stopwatch();
            // (From another thread than the queue's own, as when the screen's thread is the one that failed.)
            rig.AtPoint = (point, _) => { if (point == "midcopy" && stopped == null) stopped = Task.Run(() => { clock.Start(); rig.Engine.StopForCrash(); clock.Stop(); }); };
            var batch = await rig.Send(false, to, path);
            await Rig.Until(() => stopped != null);
            await stopped!;
            Assert.True(clock.ElapsedMilliseconds < 6000, "stopped in " + clock.ElapsedMilliseconds + " ms");
            Assert.Equal(BatchState.Paused, batch.State);
            // The original is whole, the half-sent file is kept for the next start, and nothing new begins.
            Assert.True(Fake.Holds(path, big));
            Assert.Single(Rig.Temps(to));
            Assert.Null((await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = path, TargetFolder = to }] })).Batch);
        }
        await using var again = await Rig.Open(across: true, temp: temp);
        await again.Engine.Recover();
        var left = Assert.Single(again.Engine.Batches);
        again.Engine.Resume(left);
        await again.Idle();
        Assert.True(Fake.Holds(Path.Combine(to, "movie.bin"), big));
        Assert.False(File.Exists(path));
        Assert.Empty(Rig.Temps(to));
        Assert.Equal(itemId, (await again.RecordAt(Path.Combine(to, "movie.bin")))!.Id);
    }

    [Fact]
    public void Covers_follow_a_file_found_by_its_number_only_under_every_condition() {
        var record = new ItemRecord { Place = new StoredPath(1, @"\Photos\dog.jpg"), Size = 5000, CreatedFt = 111, FileId = 77 };
        Assert.True(OriginalRules.MayFollow(record, oldPlaceHasFile: false, newSize: 5000, newCreatedFt: 111, newFileId: 77, newLinks: 1));
        Assert.False(OriginalRules.MayFollow(record, oldPlaceHasFile: true, 5000, 111, 77, 1));    // something is still at the old place
        Assert.False(OriginalRules.MayFollow(record, false, 5001, 111, 77, 1));                    // another size
        Assert.False(OriginalRules.MayFollow(record, false, 5000, 112, 77, 1));                    // made at another moment (the number was used again)
        Assert.False(OriginalRules.MayFollow(record, false, 5000, 111, 78, 1));                    // another file
        Assert.False(OriginalRules.MayFollow(record, false, 5000, 111, 77, 2));                    // a second name leads to the same file
        Assert.False(OriginalRules.MayFollow(record with { FileId = 0 }, false, 5000, 111, 0, 1)); // numbers don't last on that drive
    }

    [Fact]
    public void A_free_name_is_one_that_is_free_in_both_folders() {
        using var temp = new TempFolder();
        string a = Path.Combine(temp.Path, "a"), b = Path.Combine(temp.Path, "b");
        Fake.Make(a, "dog (2).jpg", [1]);
        Fake.Make(b, "dog (3).jpg", [1]);
        Directory.CreateDirectory(Path.Combine(a, "dog (4).jpg"));
        Assert.Equal("dog (5).jpg", TransferEngine.UniqueName(a, "dog.jpg", b));
        Assert.Equal("dog (3).jpg", TransferEngine.UniqueName(a, "dog.jpg", null));
        Assert.Equal("no ending (2)", TransferEngine.UniqueName(a, "no ending", b));
    }
}

public class BackupAndSweepTests {
    [Fact]
    public async Task Playlists_round_trip_in_order_and_merge_without_replacing_a_namesake() {
        using var temp = new TempFolder();
        string backup = temp.File("playlists.sqlite");
        var list = new SavedPlaylist("여행", 1.25m, [@"C:\A\one.jpg", @"C:\B\two.mp4"]);
        await using (var rig = await Rig.Open(temp: temp)) {
            Assert.True(await rig.Library.SavePlaylist(list));
            Assert.False(await rig.Library.SavePlaylist(list with { Files = ["https://example.invalid/video.mp4"] }));
            Assert.False(await rig.Library.SavePlaylist(list with { Seconds = 2 }));
            await rig.Library.ExportForBackup(backup);
        }
        await using var fresh = await Rig.Open(temp: temp, libraryFile: temp.File(@"fresh\library.sqlite"));
        Assert.True(await fresh.Library.SavePlaylist(list with { Seconds = 3 }));
        await fresh.Library.RestoreFromBackup(backup);
        await fresh.Library.RestoreFromBackup(backup, true);
        var saved = await fresh.Library.Playlists();
        Assert.Equal(2, saved.Count);
        Assert.Equal(3m, saved[0].Seconds);
        Assert.Equal(list.Seconds, saved[1].Seconds);
        Assert.Equal(list.Files, saved[1].Files);
        Assert.True(await fresh.Library.SavePlaylist(list with { Seconds = 4 }, saved[0]));
        Assert.False(await fresh.Library.SavePlaylist(list, saved[0]));
    }

    static readonly byte[] Dog = Fake.Bytes(40_000, 81), Cat = Fake.Bytes(30_000, 82);

    [Fact]
    public async Task Restoring_the_same_backup_twice_adds_nothing_the_second_time() {
        using var temp = new TempFolder();
        string backup = temp.File("backup.sqlite");
        int covers, items;
        await using (var rig = await Rig.Open(temp: temp)) {
            string folder = rig.Folder("pets");
            var (dog, dogCover) = await rig.WithRecord(Fake.Make(folder, "dog.bin", Dog));
            await rig.Library.AddCover(new CoverRecord { ItemId = dog.Id, Width = 640, Height = 360, SceneMs = 1500, Spots = AdjustSpots.Of([new AdjustSpot(SpotShape.Box, new RectD(0.1, 0.2, 0.3, 0.4), 0, AdjustSpot.FirstValues, 30)]),
                Adjust = new AdjustValues(Light.Encode(50, LightStyle.Soft)) { Numbers = LightNumbers.First with { Base = 4 } } });
            await rig.WithRecord(Fake.Make(folder, "cat.bin", Cat), "고양이");
            await rig.Library.AddTag(dog.Id, "산책");
            await rig.Library.AddShelfFolder((await rig.Host.StoreFor(folder))!.Value);
            await rig.Library.ExportForBackup(backup);
            covers = (await rig.Library.LoadCovers()).Count;
            items = (await rig.Library.LoadItems()).Count;
            // Into the very records it was made from: everything is here already.
            var onto = await rig.Library.RestoreFromBackup(backup);
            Assert.Equal((0, 0, 0, 0, 0), (onto.Volumes, onto.ShelfFolders, onto.Items, onto.Covers, onto.Tags));
            Assert.Equal(covers, (await rig.Library.LoadCovers()).Count);
        }
        // Into fresh records: once it all arrives, twice it stays the same.
        await using var fresh = await Rig.Open(temp: temp, libraryFile: temp.File(@"fresh\library.sqlite"));
        var first = await fresh.Library.RestoreFromBackup(backup);
        Assert.Equal((items, covers, 3, 1), (first.Items, first.Covers, first.Tags, first.ShelfFolders));
        Assert.Equal(covers, first.NewCoverIds.Count);
        var second = await fresh.Library.RestoreFromBackup(backup);
        Assert.Equal((0, 0, 0, 0, 0), (second.Volumes, second.ShelfFolders, second.Items, second.Covers, second.Tags));
        Assert.Empty(second.NewCoverIds);
        Assert.Equal(items, (await fresh.Library.LoadItems()).Count);
        Assert.Equal(covers, (await fresh.Library.LoadCovers()).Count);
        Assert.Equal(3, (await fresh.Library.LoadItemTags()).Count);
        Assert.Single(await fresh.Library.LoadShelf());
        Assert.Single(await fresh.Library.LoadVolumes());
        // The covers hang on the right originals, and the scene of the second cover came along.
        var restoredItems = await fresh.Library.LoadItems();
        var dogNow = restoredItems.Single(i => i.Place.Name == "dog.bin");
        var dogCovers = (await fresh.Library.LoadCovers()).Where(c => c.ItemId == dogNow.Id).ToList();
        Assert.Equal(2, dogCovers.Count);
        Assert.Contains(dogCovers, c => c.SceneMs == 1500 && c.Width == 640 && c.Spots.All.Count == 1 && c.Spots.All[0].Place.Height == 0.4 && c.Adjust.Numbers?.Base == 4);
        Assert.Equal(new[] { "강아지", "산책" }, (await fresh.Library.LoadItemTags()).Where(t => t.ItemId == dogNow.Id).Select(t => t.Tag).OrderBy(t => t));
    }

    [Fact]
    public async Task A_cover_changed_while_a_backup_is_made_does_not_change_what_the_backup_holds() {
        using var temp = new TempFolder();
        string backup = temp.File("backup.sqlite");
        await using var rig = await Rig.Open(temp: temp);
        var (_, cover) = await rig.WithRecord(Fake.Make(rig.Folder("pets"), "dog.bin", Dog));
        // The records are copied for the backup; the cover files are copied after that. Meanwhile the cover is
        // changed: a new file is written beside the old one and the record points at the new one.
        await rig.Library.ExportForBackup(backup);
        var changed = await rig.Library.UpdateCover(cover with { Revision = 2, Width = 800, Height = 600 });
        Assert.Equal(2, changed!.Revision);
        // The backup still names the file it was made with (revision 1), which is why a changed cover's old file
        // is not deleted until the program starts the next time.
        using var conn = DbWorker.Open(backup, readOnly: true);
        Assert.Equal(1, conn.Long("SELECT revision FROM cover WHERE id=$id", ("$id", cover.Id)));
        Assert.Equal(300, conn.Long("SELECT width FROM cover WHERE id=$id", ("$id", cover.Id)));
        Assert.Equal(0, conn.Long("SELECT COUNT(*) FROM job"));
    }

    [Fact]
    public async Task A_record_that_follows_its_file_keeps_only_what_still_holds_at_the_new_place() {
        await using var rig = await Rig.Open();
        var volume = (await rig.Host.StoreFor(rig.Folder("a")))!.Value.VolumeId;
        // A file in a folder Windows was told to treat as case sensitive: its record is "named exactly like this".
        var exact = await rig.Library.EnsureItem(new ItemRecord { Place = new StoredPath(volume, @"\cs\Dog.jpg"), FileId = 77, Size = 10, CaseExact = true });
        // Renamed in its folder: still exact. Moved to another folder: an ordinary record, found whatever the case.
        var renamed = await rig.Library.FollowItem(exact.Id, new StoredPath(volume, @"\cs\Cat.jpg"), null);
        Assert.True(renamed!.CaseExact);
        Assert.Equal(77UL, renamed.FileId);
        var moved = await rig.Library.FollowItem(exact.Id, new StoredPath(volume, @"\plain\Cat.jpg"), null);
        Assert.False(moved!.CaseExact);
        Assert.Equal(exact.Id, (await rig.Library.ItemAt(new StoredPath(volume, @"\plain\CAT.JPG")))!.Id);
        // To another drive with nothing new known about the file: its old number means nothing there.
        var other = await rig.Library.EnsureVolume(new MountedVolume { Letter = "Q", Serial = 4242, TotalBytes = 1000, FileSystem = "NTFS", Kind = DriveKind.Removable }, []);
        var across = await rig.Library.FollowItem(exact.Id, new StoredPath(other!.Id, @"\plain\Cat.jpg"), null);
        Assert.Equal(0UL, across!.FileId);
        Assert.Equal(0UL, (await rig.Library.LoadItems()).Single(i => i.Id == exact.Id).FileId);
    }

    [Fact]
    public async Task Looking_over_the_originals_writes_down_which_are_there_which_moved_and_which_are_gone() {
        await using var rig = await Rig.Open();
        string folder = rig.Folder("pets");
        string stays = Fake.Make(folder, "stays.jpg", Dog), moves = Fake.Make(folder, "moves.jpg", Cat), goes = Fake.Make(folder, "goes.jpg", Dog);
        var (a, _) = await rig.WithRecord(stays);
        var (b, _) = await rig.WithRecord(moves);
        var (c, _) = await rig.WithRecord(goes);
        string movedTo = Path.Combine(rig.Folder("elsewhere"), "renamed.jpg");
        File.Move(moves, movedTo);
        Directory.CreateDirectory(rig.Bin);
        string away = Path.Combine(rig.Bin, "goes.jpg");
        File.Move(goes, away);
        var report = await OriginalFinder.Sweep(rig.Library, rig.Host, [a, b, c]);
        Assert.Equal(3, report.Looked);
        Assert.Equal(1, report.There);
        if (b.FileId != 0) {
            Assert.Equal((1, 1), (report.Followed, report.Missing));
            Assert.Equal(b.Id, (await rig.RecordAt(movedTo))!.Id);
        } else Assert.Equal(2, report.Missing);
        var gone = (await rig.Library.LoadItems()).Single(i => i.Id == c.Id);
        Assert.NotEqual(0, gone.MissingSinceUtc);
        Assert.Equal(0, (await rig.Library.LoadItems()).Single(i => i.Id == a.Id).MissingSinceUtc);
        // A new file with the same bytes is not a restore of the original NTFS file.
        if (gone.FileId != 0) {
            Fake.Make(folder, "goes.jpg", Dog);
            Assert.Equal(1, (await OriginalFinder.Sweep(rig.Library, rig.Host, [gone])).Missing);
            File.Delete(goes);
        }
        File.Move(away, goes);
        var again = await OriginalFinder.Sweep(rig.Library, rig.Host, [gone]);
        Assert.Equal(0, again.Missing);
        Assert.Equal(0, (await rig.Library.LoadItems()).Single(i => i.Id == c.Id).MissingSinceUtc);
    }
}
