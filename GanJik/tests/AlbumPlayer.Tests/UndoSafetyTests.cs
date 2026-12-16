using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

public class UndoSafetyTests {
    static void Replace(string path) {
        var time = File.GetLastWriteTimeUtc(path);
        File.Move(path, path + ".old");
        File.WriteAllBytes(path, [9, 9, 9]);
        File.SetLastWriteTimeUtc(path, time);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_refuses_a_namesake_before_the_request_and_after_queueing(bool before) {
        await using var rig = await Rig.Open();
        string path = Fake.Make(rig.Folder("pets"), "original.jpg", [1, 2, 3]);
        var (item, _) = await rig.WithRecord(path);
        var seen = new Dictionary<string, FileFacts> { [path] = FileFacts.Of(item) };
        if (before) Replace(path);
        else rig.AtPoint = (point, _) => { if (point == "recycling") Replace(path); };
        var report = await rig.Engine.Recycle([path], seen, true);
        Assert.Single(report.Failed);
        Assert.Empty(report.Recycled);
        Assert.True(Fake.Holds(path, [9, 9, 9]) && Fake.Holds(path + ".old", [1, 2, 3]));
        Assert.Equal(item.Id, (await rig.RecordAt(path))!.Id);
        Assert.False(rig.Engine.CanUndo);
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task A_namesake_in_the_bin_or_at_home_cannot_receive_a_restored_record() {
        await using var rig = await Rig.Open();
        string path = Fake.Make(rig.Folder("pets"), "original.jpg", [1, 2, 3]);
        var (item, _) = await rig.WithRecord(path);
        string bin = Path.Combine(rig.Folder("bin"), "bin.jpg");
        rig.Host.RecycleTo = p => { File.Move(p, bin); return bin; };
        Assert.Single((await rig.Engine.Recycle([path], undoable: true)).Recycled);
        Replace(bin);
        await Assert.ThrowsAnyAsync<IOException>(() => rig.Engine.UndoLast());
        Assert.False(File.Exists(path));
        Assert.True(Fake.Holds(bin, [9, 9, 9]));
        File.Move(bin, path);
        var waiting = Assert.Single(await rig.Library.LoadItems());
        Assert.NotEqual(0, waiting.RecycledUtc);
        Assert.NotEqual(OriginalState.There, OriginalFinder.Check(waiting, rig.Host.Volumes).State);
        File.Move(path, path + ".other");
        File.Move(bin + ".old", bin);
        await rig.Engine.UndoLast();
        await OriginalFinder.Sweep(rig.Library, rig.Host, [waiting]);
        Assert.Equal(item.Id, (await rig.RecordAt(path))!.Id);
        Assert.True(Fake.Holds(path, [1, 2, 3]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_similar_group_does_not_accept_a_replacement_for_either_photo(bool leaving) {
        using var temp = new TempFolder();
        SimilarFile MakePhoto(string name) {
            string path = Fake.Make(temp.Path, name, [1, 2, 3]);
            var stamp = FileIdentity.Of(path)!.Value;
            return new SimilarFile { Path = path, Folder = temp.Path, Name = name, Kind = MediaKind.Photo, Size = stamp.Size,
                ModifiedFt = stamp.ModifiedFt, CreatedFt = stamp.CreatedFt, FileId = stamp.FileId };
        }
        var a = MakePhoto("a.jpg");
        var b = MakePhoto("b.jpg");
        var group = new SimilarGroup { Files = [a, b] };
        Replace(leaving ? b.Path : a.Path);
        Assert.Null(SimilarHold.Lock(b, [group], [b]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_copy_cannot_delete_a_file_that_occupies_its_landing_name(bool paused) {
        using var temp = new TempFolder();
        string source = Fake.Make(temp.Path, "image.jpg", [1, 2, 3]);
        string name = FileCopier.LandingName("image.jpg"), path = temp.File(name);
        PartialCopy? half = null;
        if (paused) {
            var copier = new FileCopier { PauseAsked = () => true };
            Assert.Throws<CopyPausedException>(() => copier.Copy(source, temp.Path, name));
            half = copier.Paused!;
            File.Move(path, path + ".old");
            File.Copy(path + ".old", path);
        } else File.WriteAllBytes(path, [9, 9, 9]);
        var occupant = FileIdentity.Of(path)!.Value;
        Assert.ThrowsAny<IOException>(() => new FileCopier().Copy(source, temp.Path, name, half));
        Assert.Equal(occupant, FileIdentity.Of(path));
        Assert.True(Fake.Holds(source, [1, 2, 3]));
    }

    [Fact]
    public async Task A_missing_bin_keeps_the_original_and_its_tag() {
        await using var rig = await Rig.Open();
        string path = Fake.Make(rig.Folder("pets"), "original.jpg", [1, 2, 3]);
        var (item, _) = await rig.WithRecord(path);
        rig.Host.RecycleWith = _ => throw new IOException(FileTexts.NoRecycleBinHere.Now);
        var report = await rig.Engine.Recycle([path], undoable: true);
        Assert.Contains(FileTexts.NoRecycleBinHere.Now, Assert.Single(report.Failed));
        Assert.True(Fake.Holds(path, [1, 2, 3]));
        Assert.Equal(item.Id, (await rig.RecordAt(path))!.Id);
        Assert.False(rig.Engine.CanUndo);
    }

    [Fact]
    public async Task A_namesake_does_not_take_the_record_or_the_undo_of_a_rename() {
        await using var rig = await Rig.Open();
        string path = Fake.Make(rig.Folder("pets"), "one.jpg", [1, 2, 3]);
        await rig.WithRecord(path);
        string to = await rig.Engine.RenameFile(path, "new.jpg");
        var current = (await rig.RecordAt(to))!;
        Replace(to);
        var seen = FileIdentity.Of(to)!.Value;
        Assert.False(OriginalRules.LooksSame(current, seen.Size, seen.ModifiedFt, seen.CreatedFt, seen.FileId));
        Assert.NotEqual(OriginalState.There, OriginalFinder.Check(current, rig.Host.Volumes).State);
        await Assert.ThrowsAnyAsync<IOException>(() => rig.Engine.UndoLast());
        Assert.False(File.Exists(path));
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(to));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_blocked_undo_keeps_only_the_remainder_and_does_not_block_the_earlier_move(bool rename) {
        await using var rig = await Rig.Open();
        string dir = rig.Folder("pets"), other = rig.Folder("other");
        string first = Fake.Make(dir, "before.jpg", [7]);
        await rig.Send(false, other, first);
        await rig.Idle();
        string a = Fake.Make(dir, "a.jpg", [1, 2, 3]), b = Fake.Make(dir, "b.jpg", [4, 5, 6]);
        string held = Path.Combine(other, "a.jpg");
        if (rename) {
            await rig.Engine.RenameFiles([(a, "aa.jpg"), (b, "bb.jpg")]);
            File.Move(Path.Combine(dir, "aa.jpg"), held);
        } else {
            File.Move(a, held);
            string bb = Path.Combine(other, "b.jpg");
            File.Move(b, bb);
            TransferEngine.BinFile InBin(string path, string bin) => new(path, bin, 3, File.GetLastWriteTimeUtc(bin).ToFileTimeUtc()) { Expected = FileIdentity.Of(bin)!.Value };
            rig.Engine.ReturnUndo(new TransferEngine.UndoEntry([], false) { Bin = [InBin(a, held), InBin(b, bb)] });
            File.WriteAllBytes(a, [9, 9, 9]);
        }
        for (int i = 0; i < 4 && !File.Exists(first); i++) {
            try { await rig.Engine.UndoLast(); }
            catch (IOException) { }
            await rig.Idle();
        }
        Assert.True(File.Exists(first));
        Assert.Equal(new byte[] { 4, 5, 6 }, File.ReadAllBytes(b));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(held));
        var rest = rig.Engine.LastUndo!;
        Assert.Equal(1, rest.Pairs.Count + rest.Bin.Count);
        if (rename) File.Move(held, Path.Combine(dir, "aa.jpg"));
        else File.Move(a, a + ".other");
        File.WriteAllBytes(b, [7]);
        await rig.Engine.UndoLast();
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(a));
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(b));
        Assert.False(rig.Engine.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_move_and_replace_refuse_a_substituted_destination(bool replace) {
        await using var rig = await Rig.Open();
        string dir = rig.Folder("pets"), other = rig.Folder("other");
        string path = Fake.Make(dir, "a.jpg", [1, 2, 3]);
        string to = Path.Combine(other, "a.jpg");
        if (replace) {
            File.WriteAllBytes(to, [4, 5, 6]);
            var seen = FileIdentity.Of(to)!.Value;
            Replace(to);
            var batch = await rig.Send(false, new TransferItem {
                From = path, TargetFolder = other, Decided = ConflictChoice.Replace,
                SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt, SeenFileId = seen.FileId,
            });
            await rig.Idle();
            Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
            Assert.True(Fake.Holds(path, [1, 2, 3]));
        } else {
            await rig.Send(false, other, path);
            await rig.Idle();
            Replace(to);
            await rig.Engine.UndoLast();
            await rig.Idle();
            Assert.False(File.Exists(path));
            Assert.True(rig.Engine.CanUndo);
        }
        Assert.True(Fake.Holds(to, [9, 9, 9]));
        Assert.False(Directory.Exists(rig.Bin));
    }

    [Fact]
    public async Task A_swap_takes_the_saved_playlist_with_the_files_in_both_directions() {
        await using var rig = await Rig.Open();
        string dir = rig.Folder("pets");
        string a = Fake.Make(dir, "a.jpg", [1]), b = Fake.Make(dir, "b.jpg", [2]);
        var (source, cover) = await rig.WithRecord(a, "a");
        var (made, _) = await rig.WithRecord(b, "b");
        await rig.Library.AddMade(new MadeRecord { ItemId = made.Id, SourceItemId = source.Id, Kind = MadeKind.Picture, How = MadeHow.NewFile });
        await rig.Library.AddJobs([new JobRecord { Kind = JobKind.Copy, State = JobState.Waiting,
            Source = source.Place, Target = (await rig.Host.StoreFor(rig.Folder("copies")))!.Value }]);
        async Task CheckLinks(string current, string other) {
            var original = (await rig.RecordAt(current))!;
            Assert.Equal(source.Id, original.Id);
            Assert.Equal(made.Id, (await rig.RecordAt(other))!.Id);
            Assert.Equal(original.Place, Assert.Single(await rig.Library.LoadUnfinishedJobs()).Job.Source);
            Assert.Contains(await rig.Library.LoadCovers(), c => c.Id == cover.Id && c.ItemId == original.Id);
            Assert.Contains(await rig.Library.LoadItemTags(), t => t.ItemId == original.Id && t.Tag == "a");
            Assert.Contains(await rig.Library.LoadMade(), m => m.ItemId == made.Id && m.SourceItemId == original.Id);
        }
        Assert.True(await rig.Library.SavePlaylist(new SavedPlaylist("pets", 3m, [a, b, a])));
        await rig.Engine.RenameFiles([(a, "b.jpg"), (b, "a.jpg")]);
        await CheckLinks(b, a);
        Assert.Equal(new[] { b, a, b }, Assert.Single(await rig.Library.Playlists()).Files);
        await rig.Engine.UndoLast();
        await CheckLinks(a, b);
        Assert.Equal(new[] { a, b, a }, Assert.Single(await rig.Library.Playlists()).Files);
    }
}

public partial class CrashTests {
    [Theory]
    [InlineData("copied")]
    [InlineData("placing")]
    public async Task A_replacement_at_the_temporary_name_survives_recovery(string point) {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", point), point);
        string hidden = Assert.Single(Rig.Temps(scene.To));
        File.Move(hidden, hidden + ".original");
        File.Copy(hidden + ".original", hidden);
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(hidden, scene.Bytes));
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        Assert.False(File.Exists(scene.Arrived));
    }

    [Theory]
    [InlineData("placing")]
    [InlineData("rename-temp")]
    [InlineData("placed")]
    [InlineData("fixed")]
    public async Task Swap_interrupted_before_or_after_commit_recovers_the_entire_set(string point) {
        var scene = await Make(name: "dog.jpg");
        using var temp = scene.Temp;
        string cat = Fake.Make(scene.From, "cat.jpg", [4, 5, 6]);
        await using (var setup = await Rig.Open(temp: temp)) {
            await setup.WithRecord(cat, "cat");
            await setup.Library.SavePlaylist(new SavedPlaylist("pets", 3m, [scene.Path, cat]));
        }
        AssertKilled(Run(scene.Data, "swap", scene.Path, cat, "--kill-at", point), point);
        await using var rig = await Rig.Open(temp: temp);
        await rig.Engine.Recover();
        string dogNow = point == "fixed" ? cat : scene.Path, catNow = point == "fixed" ? scene.Path : cat;
        Assert.True(Fake.Holds(dogNow, scene.Bytes) && Fake.Holds(catNow, [4, 5, 6]));
        Assert.Equal(scene.ItemId, (await rig.RecordAt(dogNow))!.Id);
        Assert.Equal(new[] { dogNow, catNow }, Assert.Single(await rig.Library.Playlists()).Files);
        Assert.Empty(Rig.Temps(scene.From));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }
}
