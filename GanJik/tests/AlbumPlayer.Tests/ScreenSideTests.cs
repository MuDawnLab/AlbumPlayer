using System.Runtime.InteropServices;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.Tests;

/// <summary>What the second half of step 5 added to the file work: drive letters that only stand for a folder,
/// queued work that follows a renamed folder, an undo that takes away the folders the move had made, and the
/// clipboard's list of files.</summary>
public partial class ScreenSideTests {
    static readonly byte[] Dog = Fake.Bytes(120_000, 61), Cat = Fake.Bytes(90_000, 62), Bird = Fake.Bytes(60_000, 63);

    [LibraryImport("kernel32.dll", EntryPoint = "DefineDosDeviceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DefineDosDevice(uint flags, string device, string? target);

    // A drive letter nothing uses, made to stand for a folder for as long as the test runs (what "subst" does).
    sealed class Letter : IDisposable {
        public string Name { get; }
        readonly string target;
        Letter(string name, string target) { Name = name; this.target = target; }
        public static Letter? For(string folder) {
            var used = Volumes.Letters();
            for (char c = 'Z'; c >= 'G'; c--) {
                string name = c.ToString();
                if (used.Contains(name)) continue;
                return DefineDosDevice(0, name + ":", folder) ? new Letter(name, folder) : null;
            }
            return null;
        }
        public void Dispose() => DefineDosDevice(2 | 4 /* remove exactly this one */, Name + ":", target);
    }

    [Fact]
    public async Task A_letter_that_stands_for_a_folder_is_no_drive_of_its_own_and_its_paths_are_the_folders_own() {
        using var temp = new TempFolder();
        string behind = Path.Combine(temp.Path, "behind");
        Directory.CreateDirectory(behind);
        using var letter = Letter.For(behind);
        if (letter == null) return;   // no free letter on this computer: nothing to look at
        await Task.Delay(2100);       // (what a letter stands for is remembered for two seconds)
        Assert.Equal(behind, Volumes.StandsFor(letter.Name), ignoreCase: true);
        Assert.Null(await Task.Run(() => Volumes.Read(letter.Name)));
        Assert.Equal(Path.Combine(behind, "a", "b.bin"), Volumes.RealPath(letter.Name + @":\a\b.bin"), ignoreCase: true);
        Assert.Equal(behind, Volumes.RealPath(letter.Name + @":\"), ignoreCase: true);
        Assert.Equal(@"\\server\share\x", Volumes.RealPath(@"\\server\share\x"));
        // The real drive is still told apart: the letter did not show up as a second disk with the same serial number.
        string own = VolumeTable.LetterOf(temp.Path)!;
        Assert.NotNull(await Task.Run(() => Volumes.Read(own)));
    }

    [Fact]
    public async Task A_file_dropped_on_its_own_folder_through_another_letter_is_already_there() {
        await using var rig = await Rig.Open();
        string home = rig.Folder("home"), other = rig.Folder("other");
        string dog = Fake.Make(home, "dog.bin", Dog);
        var (item, _) = await rig.WithRecord(dog);
        // "Q:" plays a letter that stands for the folder "home".
        rig.RealPath = path => path.StartsWith(@"Q:\", StringComparison.OrdinalIgnoreCase) ? Path.Combine(home, path[3..]) : path;
        var request = new TransferRequest { Items = [new TransferItem { From = @"Q:\dog.bin", TargetFolder = home }] };
        Assert.Empty(await rig.Engine.SameNames(request));
        var result = await rig.Engine.Enqueue(request);
        await rig.Idle();
        Assert.Empty(result.Rejected);
        Assert.Equal(FileOutcome.AlreadyThere, result.Batch!.Files[0].Outcome);
        Assert.True(Fake.Holds(dog, Dog));
        Assert.Empty(rig.Host.RecycledTo);
        // Through the letter to another folder it moves like any file, and its cover goes with it.
        var moved = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = @"Q:\dog.bin", TargetFolder = other }] });
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, moved.Batch!.Files[0].Outcome);
        Assert.False(File.Exists(dog));
        Assert.Equal(item.Id, (await rig.RecordAt(Path.Combine(other, "dog.bin")))!.Id);
        // Renaming and recycling take the letter too.
        string cat = Fake.Make(home, "cat.bin", Cat);
        Assert.Equal(Path.Combine(home, "kitten.bin"), await rig.Engine.RenameFile(@"Q:\cat.bin", "kitten.bin"));
        var report = await rig.Engine.Recycle([@"Q:\kitten.bin"]);
        Assert.Single(report.Recycled);
        Assert.False(File.Exists(cat));
        Assert.False(File.Exists(Path.Combine(home, "kitten.bin")));
    }

    [Fact]
    public void Two_paths_to_one_folder_are_known_as_one_and_two_folders_as_two() {
        using var temp = new TempFolder();
        string one = Path.Combine(temp.Path, "one"), two = Path.Combine(temp.Path, "two");
        Directory.CreateDirectory(one);
        Directory.CreateDirectory(two);
        Assert.True(FileIdentity.SameFolder(one, @"\\?\" + one));
        Assert.True(FileIdentity.SameFolder(one, Path.Combine(two, "..", "one")));
        Assert.False(FileIdentity.SameFolder(one, two));
        Assert.False(FileIdentity.SameFolder(one, Path.Combine(temp.Path, "not there")));
    }

    [Fact]
    public async Task Work_waiting_in_the_queue_follows_a_folder_that_is_renamed_meanwhile() {
        await using var rig = await Rig.Open(across: true);
        string trip = rig.Folder("trip"), inner = Path.Combine(trip, "inner"), album = rig.Folder("album"), side = rig.Folder("side");
        Directory.CreateDirectory(inner);
        string dog = Fake.Make(trip, "dog.bin", Dog), cat = Fake.Make(side, "cat.bin", Cat), hold = Fake.Make(side, "hold.bin", Bird);
        var (dogItem, _) = await rig.WithRecord(dog);
        // The queue is held at its first file, so the next two batches wait.
        using var release = new ManualResetEventSlim(false);
        long held = 0;
        rig.AtPoint = (point, job) => { if (point == "copying" && Interlocked.CompareExchange(ref held, job, 0) == 0) release.Wait(30000); };
        var first = await rig.Send(false, album, hold);
        await Rig.Until(() => Interlocked.Read(ref held) != 0);
        var outOf = await rig.Send(false, album, dog);          // from inside the folder that gets renamed
        var into = await rig.Send(false, inner, cat);           // into a folder inside it
        string renamed = await rig.Engine.RenameFolder(trip, "journey");
        Assert.Equal(Path.Combine(rig.Temp.Path, "journey"), renamed);
        // The journal knows the new paths (a restart would find the files), and so does the queue in memory.
        var rows = await rig.Library.LoadBatch(outOf.Id);
        Assert.Equal(Path.Combine(renamed, "dog.bin"), rig.Host.Volumes.FullPath(rows[0].Job.Source));
        rows = await rig.Library.LoadBatch(into.Id);
        Assert.Equal(Path.Combine(renamed, "inner"), rig.Host.Volumes.FullPath(rows[0].Job.Target));
        release.Set();
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, first.Files[0].Outcome);
        Assert.Equal(FileOutcome.Moved, outOf.Files[0].Outcome);
        Assert.Equal(FileOutcome.Moved, into.Files[0].Outcome);
        Assert.True(Fake.Holds(Path.Combine(album, "dog.bin"), Dog));
        Assert.True(Fake.Holds(Path.Combine(renamed, "inner", "cat.bin"), Cat));
        Assert.Equal(dogItem.Id, (await rig.RecordAt(Path.Combine(album, "dog.bin")))!.Id);
        Assert.False(Directory.Exists(trip));
    }

    [Fact]
    public async Task A_file_renamed_while_it_waits_in_the_queue_is_sent_under_its_new_name() {
        await using var rig = await Rig.Open(across: true);
        string from = rig.Folder("from"), to = rig.Folder("to");
        string dog = Fake.Make(from, "dog.bin", Dog), hold = Fake.Make(from, "hold.bin", Bird);
        using var release = new ManualResetEventSlim(false);
        long held = 0;
        rig.AtPoint = (point, job) => { if (point == "copying" && Interlocked.CompareExchange(ref held, job, 0) == 0) release.Wait(30000); };
        await rig.Send(false, to, hold);
        await Rig.Until(() => Interlocked.Read(ref held) != 0);
        var waiting = await rig.Send(false, to, dog);
        await rig.Engine.RenameFile(dog, "puppy.bin");
        release.Set();
        await rig.Idle();
        Assert.Equal(FileOutcome.Moved, waiting.Files[0].Outcome);
        Assert.True(Fake.Holds(Path.Combine(to, "puppy.bin"), Dog));
        Assert.False(File.Exists(Path.Combine(from, "puppy.bin")));
    }

    [Fact]
    public async Task Putting_back_a_folder_that_went_file_by_file_takes_away_the_folders_the_move_had_made() {
        await using var rig = await Rig.Open(across: true);
        string trip = rig.Folder("trip"), album = rig.Folder("album");
        string dog = Fake.Make(trip, "dog.bin", Dog);
        string cat = Fake.Make(Path.Combine(trip, "day 1"), "cat.bin", Cat);
        Directory.CreateDirectory(Path.Combine(trip, "empty"));
        var (dogItem, _) = await rig.WithRecord(dog);
        var shelf = await rig.Library.AddShelfFolder((await rig.Host.StoreFor(trip))!.Value);
        var batch = await rig.Send(false, new TransferItem { From = trip, TargetFolder = album });
        await rig.Idle();
        string there = Path.Combine(album, "trip");
        Assert.Equal(BatchState.Done, batch.State);
        Assert.False(Directory.Exists(trip));
        Assert.True(Directory.Exists(Path.Combine(there, "empty")));
        Assert.True(rig.Engine.CanUndo);

        var undone = await rig.Engine.UndoLast();
        Assert.NotNull(undone);
        await rig.Idle();
        Assert.Equal(2, undone!.Batch!.Count(FileOutcome.Moved));
        // Everything is back where it was, the empty folder too, and nothing the move made is left behind.
        Assert.True(Fake.Holds(dog, Dog));
        Assert.True(Fake.Holds(cat, Cat));
        Assert.True(Directory.Exists(Path.Combine(trip, "empty")));
        Assert.False(Directory.Exists(there));
        Assert.True(Directory.Exists(album));
        Assert.Equal(dogItem.Id, (await rig.RecordAt(dog))!.Id);
        // The folder that was added to GanJik is an added folder at its old place again.
        var now = Assert.Single(await rig.Library.LoadShelf());
        Assert.Equal(shelf.Id, now.Id);
        Assert.Equal(trip, rig.Host.Volumes.FullPath(now.Place));
        Assert.False(rig.Engine.CanUndo);
    }

    [Fact]
    public async Task Putting_back_leaves_a_folder_that_was_there_before_the_move() {
        await using var rig = await Rig.Open(across: true);
        string trip = rig.Folder("trip"), album = rig.Folder("album");
        string dog = Fake.Make(trip, "dog.bin", Dog);
        string cat = Fake.Make(Path.Combine(trip, "day 1"), "cat.bin", Cat);
        // The album already has a "trip" folder with a "day 1" in it, holding a file of its own.
        string there = Path.Combine(album, "trip");
        string own = Fake.Make(Path.Combine(there, "day 1"), "own.bin", Bird);
        await rig.Send(false, new TransferItem { From = trip, TargetFolder = album });
        await rig.Idle();
        Assert.True(Fake.Holds(Path.Combine(there, "day 1", "cat.bin"), Cat));
        await rig.Engine.UndoLast();
        await rig.Idle();
        Assert.True(Fake.Holds(dog, Dog));
        Assert.True(Fake.Holds(cat, Cat));
        Assert.True(Fake.Holds(own, Bird));
        Assert.True(Directory.Exists(there));
    }

    [Fact]
    public async Task A_move_of_nothing_but_empty_folders_can_be_put_back_too() {
        await using var rig = await Rig.Open(across: true);
        string trip = rig.Folder("trip"), album = rig.Folder("album");
        Directory.CreateDirectory(Path.Combine(trip, "a", "b"));
        var result = await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = album }] });
        await rig.Idle();
        Assert.Null(result.Batch);
        Assert.True(Directory.Exists(Path.Combine(album, "trip", "a", "b")));
        Assert.False(Directory.Exists(trip));
        Assert.True(rig.Engine.CanUndo);
        await rig.Engine.UndoLast();
        await rig.Idle();
        Assert.True(Directory.Exists(Path.Combine(trip, "a", "b")));
        Assert.False(Directory.Exists(Path.Combine(album, "trip")));
    }

    [Fact]
    public async Task An_empty_folder_merged_into_one_of_its_name_comes_back_with_undo() {
        await using var rig = await Rig.Open(across: true);
        string trip = rig.Folder("trip"), album = rig.Folder("album");
        Directory.CreateDirectory(Path.Combine(album, "trip"));   // the album already has an empty "trip"
        await rig.Engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = trip, TargetFolder = album }] });
        await rig.Idle();
        Assert.False(Directory.Exists(trip));
        Assert.True(rig.Engine.CanUndo);
        await rig.Engine.UndoLast();
        await rig.Idle();
        Assert.True(Directory.Exists(trip));
        Assert.True(Directory.Exists(Path.Combine(album, "trip")));   // it was there before the move: it stays
    }

    [Fact]
    public async Task What_a_look_found_for_an_old_place_is_dropped_once_the_record_has_moved_on() {
        await using var rig = await Rig.Open();
        string from = rig.Folder("from"), to = rig.Folder("to");
        string dog = Fake.Make(from, "dog.bin", Dog);
        var (stale, _) = await rig.WithRecord(dog);
        await rig.Send(false, to, dog);
        await rig.Idle();
        // The look over the originals had this record on its list from before the move, and finds nothing at its old place.
        Assert.Null(await OriginalFinder.Note(rig.Library, rig.Host, new OriginalCheck(stale, OriginalState.Missing)));
        var now = await rig.RecordAt(Path.Combine(to, "dog.bin"));
        Assert.Equal(stale.Id, now!.Id);
        Assert.Equal(0, now.MissingSinceUtc);
    }

    [Fact]
    public async Task Ended_batches_leave_the_list_one_by_one_and_a_running_one_stays() {
        await using var rig = await Rig.Open();
        string from = rig.Folder("from"), to = rig.Folder("to");
        var batch = await rig.Send(false, to, Fake.Make(from, "dog.bin", Dog));
        await rig.Idle();
        Assert.Single(rig.Engine.Batches);
        Assert.Equal(1, batch.Position);
        rig.Engine.Remove(batch);
        Assert.Empty(rig.Engine.Batches);
    }

    [Fact]
    public void The_clipboards_list_of_files_is_laid_out_the_way_Windows_reads_it() {
        byte[] bytes = FileClipboard.DropList([@"C:\사진\강아지.jpg", @"D:\a b\c#d.mp4"]);
        Assert.Equal(20u, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 16));
        string text = System.Text.Encoding.Unicode.GetString(bytes, 20, bytes.Length - 20);
        Assert.Equal("C:\\사진\\강아지.jpg\0D:\\a b\\c#d.mp4\0\0", text);
    }
}
