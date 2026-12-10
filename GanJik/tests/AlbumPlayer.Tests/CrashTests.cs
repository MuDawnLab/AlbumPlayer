using System.Diagnostics;
using AlbumPlayer.Data;
using AlbumPlayer.Files;

namespace AlbumPlayer.Tests;

// The program is stopped dead at every step of the file work (a child process that ends itself on the spot), and
// started again. What must hold, wherever it stopped:
//   - there is no moment in which neither the original nor the whole copy exists
//   - the original is never deleted before the copy is in place and the records know it
//   - after the restart the records point at where the file really is
//   - going on ends with exactly what was asked for, and nothing half-copied left behind
public partial class CrashTests {
    static string Runner => Path.Combine(AppContext.BaseDirectory, "AlbumPlayer.CrashRunner.exe");

    static (int Code, string Errors) Run(string data, params string[] args) {
        var info = new ProcessStartInfo(Runner) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        info.ArgumentList.Add(data);
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        string errors = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(180000)) { process.Kill(); throw new TimeoutException("The child process did not end."); }
        return (process.ExitCode, errors);
    }

    // Stopped at the point: a process that ends itself on the spot leaves -1 (done is 0, never got there 3, a problem 1).
    static void AssertKilled((int Code, string Errors) run, string point) =>
        Assert.True(run.Code == -1, "Not stopped at '" + point + "': exit code " + run.Code + " " + run.Errors);

    static string[] Switches(bool across, bool trust, params string[] more) {
        var list = new List<string>(more);
        if (across) list.Add("--across");
        if (!trust) list.Add("--notrust");
        return list.ToArray();
    }

    sealed class Scene {
        public required TempFolder Temp;
        public required string Data, From, To, Path, Arrived;
        public required byte[] Bytes;
        public required long ItemId, CoverId;
    }

    // A file with a cover and a tag in "from", an empty "to", and the records closed again so the child can open them.
    static async Task<Scene> Make(int size = 300_000, string name = "dog.bin") {
        var temp = new TempFolder();
        await using var rig = await Rig.Open(temp: temp);
        byte[] bytes = Fake.Bytes(size, 51);
        string from = rig.Folder("from"), to = rig.Folder("to");
        string path = Fake.Make(from, name, bytes);
        var (item, cover) = await rig.WithRecord(path);
        return new Scene { Temp = temp, Data = rig.Data, From = from, To = to, Path = path, Arrived = System.IO.Path.Combine(to, name), Bytes = bytes, ItemId = item.Id, CoverId = cover.Id };
    }

    static async Task AssertRecordIsWhereTheFileIs(Rig rig, Scene scene) {
        var item = Assert.Single(await rig.Library.LoadItems());
        Assert.Equal(scene.ItemId, item.Id);
        string? where = rig.Host.Volumes.FullPath(item.Place);
        Assert.True(where != null && Fake.Holds(where, scene.Bytes), "The record points at " + where + ", and the file is not there.");
        Assert.Equal(scene.CoverId, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Equal("강아지", Assert.Single(await rig.Library.LoadItemTags()).Tag);
    }

    public static TheoryData<string, bool, bool> MovePoints() {
        var data = new TheoryData<string, bool, bool>();
        foreach (string point in new[] { "placing", "placed", "fixed" }) { data.Add(point, false, true); data.Add(point, false, false); }
        foreach (string point in new[] { "copying", "midcopy", "copied", "placing", "placed", "fixed", "removed" }) { data.Add(point, true, true); data.Add(point, true, false); }
        return data;
    }

    [Theory]
    [MemberData(nameof(MovePoints))]
    public async Task A_move_stopped_dead_at_any_step_loses_nothing_and_ends_right_after_the_restart(string point, bool across, bool trust) {
        var scene = await Make(across ? 9 << 20 : 300_000);
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, Switches(across, trust, "move", scene.Path, scene.To, "--kill-at", point)), point);

        // Right after the stop: the file is whole somewhere, and the original was not deleted too early.
        Assert.True(Fake.Holds(scene.Path, scene.Bytes) || Fake.Holds(scene.Arrived, scene.Bytes), "Neither the original nor the copy is whole.");
        if (across && point != "removed") Assert.True(Fake.Holds(scene.Path, scene.Bytes), "The original went before the records were fixed.");

        await using var rig = await Rig.Open(across, trust, temp);
        await rig.Engine.Recover();
        // Before anything goes on: the records point at where the file really is.
        await AssertRecordIsWhereTheFileIs(rig, scene);
        Assert.True(Fake.Holds(scene.Path, scene.Bytes) || Fake.Holds(scene.Arrived, scene.Bytes));

        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.False(File.Exists(scene.Path));
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        await AssertRecordIsWhereTheFileIs(rig, scene);
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Arrived))!.Id);
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Empty(Rig.Temps(scene.From));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Theory]
    [InlineData("copying", true)]
    [InlineData("midcopy", true)]
    [InlineData("copied", true)]
    [InlineData("placing", true)]
    [InlineData("placed", true)]
    [InlineData("placed", false)]
    public async Task A_copy_stopped_dead_at_any_step_leaves_the_original_alone_and_ends_right_after_the_restart(string point, bool trust) {
        var scene = await Make(9 << 20);
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, Switches(false, trust, "copy", scene.Path, scene.To, "--kill-at", point)), point);
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));

        await using var rig = await Rig.Open(false, trust, temp);
        await rig.Engine.Recover();
        await AssertRecordIsWhereTheFileIs(rig, scene);
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Path))!.Id);
        Assert.Null(await rig.RecordAt(scene.Arrived));
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    public static TheoryData<string, bool, bool> ReplacePoints() {
        var data = new TheoryData<string, bool, bool>();
        foreach (string point in new[] { "placing", "landed", "oldgone", "placed", "fixed" }) data.Add(point, false, true);
        data.Add("landed", false, false);
        data.Add("oldgone", false, false);
        foreach (string point in new[] { "placing", "oldgone", "placed", "fixed" }) { data.Add(point, true, true); data.Add(point, true, false); }
        return data;
    }

    [Theory]
    [MemberData(nameof(ReplacePoints))]
    public async Task A_move_that_replaces_a_file_stopped_dead_at_any_step_loses_neither_file(string point, bool across, bool trust) {
        var scene = await Make();
        using var temp = scene.Temp;
        byte[] old = Fake.Bytes(250_000, 52);
        long oldItem;
        await using (var before = await Rig.Open(temp: temp)) {
            Fake.Make(scene.To, "dog.bin", old);
            oldItem = (await before.WithRecord(scene.Arrived, "고양이")).Item.Id;
        }
        AssertKilled(Run(scene.Data, Switches(across, trust, "move", scene.Path, scene.To, "--replace", "--kill-at", point)), point);

        string bin = Path.Combine(scene.Data, "$Recycle.Bin");
        bool OldIsSomewhere() => Fake.Holds(scene.Arrived, old) || (Directory.Exists(bin) && Directory.GetFiles(bin).Any(f => Fake.Holds(f, old)));
        bool NewIsSomewhere() => Fake.Holds(scene.Path, scene.Bytes) || Fake.Holds(scene.Arrived, scene.Bytes)
            || Rig.Temps(scene.To).Any(f => Fake.Holds(f, scene.Bytes));
        Assert.True(OldIsSomewhere(), "The file that was there is neither in its place nor in the bin.");
        Assert.True(NewIsSomewhere(), "The file being moved is nowhere.");

        await using var rig = await Rig.Open(across, trust, temp);
        await rig.Engine.Recover();
        Assert.True(OldIsSomewhere());
        Assert.True(Fake.Holds(scene.Path, scene.Bytes) || Fake.Holds(scene.Arrived, scene.Bytes), "After the restart the moved file is at neither place under its own name.");
        // The record of the file being moved points at where it is.
        var mine = (await rig.Library.LoadItems()).Single(i => i.Id == scene.ItemId);
        Assert.True(Fake.Holds(rig.Host.Volumes.FullPath(mine.Place)!, scene.Bytes));

        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.False(File.Exists(scene.Path));
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        Assert.True(Directory.GetFiles(bin).Any(f => Fake.Holds(f, old)), "The replaced file is not in the bin.");
        var items = await rig.Library.LoadItems();
        // The replaced file's record waits for it, with its cover and tag.
        Assert.Equal(2, items.Count);
        Assert.NotEqual(0, items.Single(i => i.Id == oldItem).RecycledUtc);
        Assert.Contains(await rig.Library.LoadCovers(), c => c.ItemId == oldItem);
        Assert.Contains(await rig.Library.LoadItemTags(), t => t.ItemId == oldItem && t.Tag == "고양이");
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Arrived))!.Id);
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    // The design's own case: stopped right after the copy took its name; then the file at the new place is swapped
    // for another one of exactly the same size and time. Taking that for the copy would delete the only original.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_of_the_same_size_put_in_the_copys_place_is_not_taken_for_the_copy(bool trust) {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, Switches(true, trust, "move", scene.Path, scene.To, "--kill-at", "placed")), "placed");
        var time = File.GetLastWriteTimeUtc(scene.Arrived);
        byte[] impostor = Fake.Bytes(scene.Bytes.Length, 53);
        File.Delete(scene.Arrived);
        File.WriteAllBytes(scene.Arrived, impostor);
        File.SetLastWriteTimeUtc(scene.Arrived, time);

        await using var rig = await Rig.Open(true, trust, temp);
        await rig.Engine.Recover();
        Assert.True(Fake.Holds(scene.Path, scene.Bytes), "The original was deleted on the word of a file of the same size.");
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Path))!.Id);
        var batch = Assert.Single(rig.Engine.Batches);
        rig.Engine.ResumeAll();
        await rig.Idle();
        // Nobody was asked about the file that is there now: it is left alone, and so is the original.
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.AppearedLater.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        Assert.True(Fake.Holds(scene.Arrived, impostor));
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Path))!.Id);
        Assert.Empty(Rig.Temps(scene.To));
    }

    [Theory]
    [InlineData("copied", false)]
    [InlineData("placing", false)]
    [InlineData("placing", true)]
    public async Task The_whole_copy_is_not_thrown_away_when_the_original_is_gone(string point, bool nameTaken) {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", point), point);
        // The copy is whole under its hidden name. Before the program is started again, something else takes the
        // original away, and (in one case) another file gets the name the copy was going to have.
        File.Delete(scene.Path);
        byte[] other = Fake.Bytes(1234, 56);
        if (nameTaken) File.WriteAllBytes(scene.Arrived, other);
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        string kept = nameTaken ? Path.Combine(scene.To, "dog (2).bin") : scene.Arrived;
        Assert.True(Fake.Holds(kept, scene.Bytes), "The only copy left was thrown away.");
        Assert.True((File.GetAttributes(kept) & FileAttributes.Hidden) == 0);
        if (nameTaken) Assert.True(Fake.Holds(scene.Arrived, other));
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Equal(scene.ItemId, (await rig.RecordAt(kept))!.Id);
        Assert.Equal(scene.CoverId, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    // Stopped with the whole copy under its hidden name. Before the program is started again the original is taken
    // away and another file gets its name: "something is there" does not mean that the original is.
    [Theory]
    [InlineData("copied", true, false)]
    [InlineData("placing", true, false)]
    [InlineData("placing", true, true)]
    [InlineData("copied", false, true)]
    [InlineData("placing", false, false)]
    [InlineData("placing", false, true)]
    public async Task The_whole_copy_is_not_thrown_away_when_another_file_has_the_originals_name(string point, bool trust, bool looksAlike) {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, Switches(true, trust, "move", scene.Path, scene.To, "--kill-at", point)), point);
        var time = File.GetLastWriteTimeUtc(scene.Path);
        byte[] impostor = Fake.Bytes(looksAlike ? scene.Bytes.Length : 4321, 59);
        File.Delete(scene.Path);
        File.WriteAllBytes(scene.Path, impostor);
        if (looksAlike) File.SetLastWriteTimeUtc(scene.Path, time);
        await using var rig = await Rig.Open(true, trust, temp);
        await rig.Engine.Recover();
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes), "The last copy was thrown away.");
        Assert.True((File.GetAttributes(scene.Arrived) & FileAttributes.Hidden) == 0);
        // The file that has the old name now is not the one that was sent: it is left alone, and takes no covers over.
        Assert.True(Fake.Holds(scene.Path, impostor), "A file that was never sent was deleted.");
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Arrived))!.Id);
        Assert.Null(await rig.RecordAt(scene.Path));
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    // The same inside one drive: the file waits under its hidden name while the one it replaces is still there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_under_its_hidden_name_is_not_left_there_when_another_file_has_its_old_name(bool trust) {
        var scene = await Make();
        using var temp = scene.Temp;
        byte[] old = Fake.Bytes(250_000, 52);
        Fake.Make(scene.To, "dog.bin", old);
        AssertKilled(Run(scene.Data, Switches(false, trust, "move", scene.Path, scene.To, "--replace", "--kill-at", "landed")), "landed");
        byte[] impostor = Fake.Bytes(4321, 59);
        File.WriteAllBytes(scene.Path, impostor);
        await using var rig = await Rig.Open(false, trust, temp);
        await rig.Engine.Recover();
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Path, impostor));
        Assert.True(Fake.Holds(scene.Arrived, old));
        string spare = Path.Combine(scene.To, "dog (2).bin");
        Assert.True(Fake.Holds(spare, scene.Bytes), "The file was left under its hidden name.");
        Assert.True((File.GetAttributes(spare) & FileAttributes.Hidden) == 0);
        Assert.Equal(scene.ItemId, (await rig.RecordAt(spare))!.Id);
        Assert.Empty(Rig.Temps(scene.To));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    // An original that was only saved again (the same file, with something else in it) is still the original: the
    // older copy goes, and nothing of it turns up at the new place.
    [Fact]
    public async Task An_original_that_was_edited_meanwhile_stays_and_the_older_copy_goes() {
        var scene = await Make();
        using var temp = scene.Temp;
        if (!AlbumPlayer.Windows.FileIdentity.IdsTrusted(scene.Path)) return;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", "placing"), "placing");
        byte[] changed = Fake.Bytes(scene.Bytes.Length + 10, 54);
        File.WriteAllBytes(scene.Path, changed);
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Path, changed));
        Assert.False(File.Exists(scene.Arrived));
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Path))!.Id);
        Assert.Empty(Rig.Temps(scene.To));
    }

    // The drive comes loose in the instant between "is it there?" and the look at the file: nothing may be concluded
    // from a file that can't be seen. (A letter that stands for the real drive plays the drive that comes loose.)
    [Fact]
    public async Task A_drive_that_comes_loose_while_the_recycle_bin_work_is_looked_at_takes_no_records_with_it() {
        await using var rig = await Rig.Open();
        string path = Fake.Make(rig.Folder("from"), "dog.bin", Fake.Bytes(300_000, 51));
        var (item, cover) = await rig.WithRecord(path);
        var place = (await rig.Host.StoreFor(path))!.Value;
        var stamp = AlbumPlayer.Windows.FileIdentity.Of(path)!.Value;
        await rig.Library.AddJobs([new JobRecord {
            Kind = JobKind.Recycle, State = JobState.Running, Source = place, TotalBytes = stamp.Size, SourceSize = stamp.Size, SourceModifiedFt = stamp.ModifiedFt,
        }]);
        string root = Path.GetPathRoot(path)!;
        string? letter = Loose.Plug(root);
        if (letter == null) return;   // no free letter on this computer
        bool pulled = false;
        try {
            await rig.Host.Use([rig.Drive with { Letter = letter }]);
            rig.AtPoint = (point, _) => {
                if (point != "looking" || pulled) return;
                pulled = true;
                Loose.Unplug(letter, root);
            };
            await rig.Engine.Recover();
        } finally { if (!pulled) Loose.Unplug(letter, root); }
        Assert.True(pulled, "The work never came to the point where the drive comes loose.");
        Assert.True(File.Exists(path));
        Assert.Equal(item.Id, Assert.Single(await rig.Library.LoadItems()).Id);
        Assert.Equal(cover.Id, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Equal("강아지", Assert.Single(await rig.Library.LoadItemTags()).Tag);
        Assert.Empty(rig.Host.Changes);
        // Looked at again at another start, with the drive there: the file was never sent to the bin.
        Assert.Equal(1, await rig.UnfinishedJobs());
    }

    static partial class Loose {
        [System.Runtime.InteropServices.LibraryImport("kernel32.dll", EntryPoint = "DefineDosDeviceW", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16, SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static partial bool DefineDosDevice(uint flags, string device, string? target);

        // (8: no other program is told about the letter.)
        public static string? Plug(string root) {
            var used = AlbumPlayer.Windows.Volumes.Letters();
            for (char c = 'Z'; c >= 'G'; c--)
                if (!used.Contains(c.ToString())) return DefineDosDevice(8, c + ":", root) ? c.ToString() : null;
            return null;
        }

        public static void Unplug(string letter, string root) => DefineDosDevice(2 | 4 | 8, letter + ":", root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_original_is_not_deleted_after_a_restart_when_the_copy_is_no_longer_where_it_was_put(bool swapped) {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", "fixed"), "fixed");
        // The records already point at the copy and only the original is still to go. Meanwhile the copy is deleted,
        // or another file of the same size and time takes its name.
        var time = File.GetLastWriteTimeUtc(scene.Arrived);
        File.Delete(scene.Arrived);
        byte[] impostor = Fake.Bytes(scene.Bytes.Length, 57);
        if (swapped) { File.WriteAllBytes(scene.Arrived, impostor); File.SetLastWriteTimeUtc(scene.Arrived, time); }
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        Assert.True(Fake.Holds(scene.Path, scene.Bytes), "The original went although its copy was gone.");
        // The record is back with the original, and the person is asked to look.
        Assert.Equal(scene.ItemId, (await rig.RecordAt(scene.Path))!.Id);
        Assert.Equal(FileTexts.CantTellCopy.Now, Assert.Single(rig.Engine.NeedsPerson).Why);
        rig.Engine.ResumeAll();
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        if (swapped) Assert.True(Fake.Holds(scene.Arrived, impostor));
    }

    [Fact]
    public async Task Another_file_of_the_same_size_and_time_under_the_queued_name_is_not_sent_after_a_restart() {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", "copying"), "copying");
        if (!AlbumPlayer.Windows.FileIdentity.IdsTrusted(scene.Path)) return;   // no lasting file numbers on this drive: this can't be told
        var time = File.GetLastWriteTimeUtc(scene.Path);
        byte[] other = Fake.Bytes(scene.Bytes.Length, 58);
        File.Delete(scene.Path);
        File.WriteAllBytes(scene.Path, other);
        File.SetLastWriteTimeUtc(scene.Path, time);
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        var batch = Assert.Single(rig.Engine.Batches);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.ChangedSinceQueued.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(scene.Path, other));
        Assert.False(File.Exists(scene.Arrived));
    }

    [Fact]
    public async Task When_it_can_not_be_told_whether_the_file_at_the_new_place_is_the_copy_nothing_is_deleted_and_the_person_is_asked() {
        var scene = await Make();
        using var temp = scene.Temp;
        // File numbers don't last on this drive, and the original is gone (taken away by something else): there is
        // nothing left to compare the file at the new place with.
        AssertKilled(Run(scene.Data, Switches(true, false, "move", scene.Path, scene.To, "--kill-at", "placed")), "placed");
        File.Delete(scene.Path);
        await using var rig = await Rig.Open(true, false, temp);
        await rig.Engine.Recover();
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        var waiting = Assert.Single(await rig.Library.LoadUnfinishedJobs());
        Assert.Equal(JobState.NeedsPerson, waiting.Job.State);
        Assert.Equal(FileTexts.CantTellCopy.Now, waiting.Job.Error);
        Assert.Equal(FileTexts.CantTellCopy.Now, Assert.Single(rig.Engine.NeedsPerson).Why);
        Assert.Empty(rig.Engine.Batches);
        await rig.Close();

        // The note is still there after another restart, and nothing is tried again behind the person's back.
        await using var later = await Rig.Open(true, false, temp);
        await later.Engine.Recover();
        Assert.Empty(later.Engine.Batches);
        var note = Assert.Single(later.Engine.NeedsPerson);
        Assert.Equal("dog.bin", note.Name);
        Assert.Equal(FileTexts.CantTellCopy.Now, note.Why);
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        // Dismissed: gone for good.
        await later.Engine.Dismiss(note);
        Assert.Empty(later.Engine.NeedsPerson);
        Assert.Equal(0, await later.UnfinishedJobs());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_paused_when_the_program_was_closed_goes_on_from_the_same_byte_after_the_restart(bool trust) {
        var scene = await Make(20 << 20);
        using var temp = scene.Temp;
        var run = Run(scene.Data, Switches(true, trust, "move", scene.Path, scene.To, "--pause-at", "midcopy"));
        Assert.True(run.Code == 0, run.Errors);
        string half = Assert.Single(Rig.Temps(scene.To));
        long offset = new FileInfo(half).Length;
        Assert.InRange(offset, 1, scene.Bytes.Length - 1);

        await using var rig = await Rig.Open(true, trust, temp);
        await rig.Engine.Recover();
        var batch = Assert.Single(rig.Engine.Batches);
        Assert.Equal(BatchState.Paused, batch.State);
        Assert.True(batch.Loaded);
        Assert.Equal(FileTexts.LeftUnfinished.Now, batch.Note);
        Assert.Equal(offset, batch.DoneBytes);
        Assert.True(File.Exists(half));   // nothing is sent, and nothing thrown away, until the person says go on
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        Assert.False(File.Exists(scene.Path));
        Assert.Empty(Rig.Temps(scene.To));
        await AssertRecordIsWhereTheFileIs(rig, scene);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_changed_since_it_was_queued_is_not_sent_after_a_restart(bool across) {
        var scene = await Make();
        using var temp = scene.Temp;
        // Stopped before anything of the file was sent. Meanwhile the file is saved again as something else.
        AssertKilled(Run(scene.Data, Switches(across, true, "move", scene.Path, scene.To, "--kill-at", across ? "copying" : "placing")), "the first point");
        byte[] changed = Fake.Bytes(scene.Bytes.Length + 10, 54);
        File.WriteAllBytes(scene.Path, changed);
        await using var rig = await Rig.Open(across, true, temp);
        await rig.Engine.Recover();
        var batch = Assert.Single(rig.Engine.Batches);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(FileOutcome.Failed, batch.Files[0].Outcome);
        Assert.Equal(FileTexts.ChangedSinceQueued.Now, batch.Files[0].Why);
        Assert.True(Fake.Holds(scene.Path, changed));
        Assert.False(File.Exists(scene.Arrived));
        Assert.Empty(Rig.Temps(scene.To));
    }

    [Fact]
    public async Task A_half_copied_file_is_not_gone_on_with_when_its_original_changed_the_copy_starts_over() {
        var scene = await Make(20 << 20);
        using var temp = scene.Temp;
        Assert.Equal(0, Run(scene.Data, "move", scene.Path, scene.To, "--across", "--pause-at", "midcopy").Code);
        string half = Assert.Single(Rig.Temps(scene.To));
        byte[] changed = Fake.Bytes(scene.Bytes.Length, 55);
        File.WriteAllBytes(scene.Path, changed);
        await using var rig = await Rig.Open(true, true, temp);
        await rig.Engine.Recover();
        var batch = Assert.Single(rig.Engine.Batches);
        rig.Engine.Resume(batch);
        await rig.Idle();
        // Not half the old file and half the new one: the whole file as it is now.
        Assert.Equal(FileOutcome.Moved, batch.Files[0].Outcome);
        Assert.True(Fake.Holds(scene.Arrived, changed));
        Assert.False(File.Exists(scene.Path));
        Assert.False(File.Exists(half));
        Assert.Empty(Rig.Temps(scene.To));
    }

    [Theory]
    [InlineData("placing", true)]
    [InlineData("placed", true)]
    [InlineData("placed", false)]
    [InlineData("fixed", true)]
    public async Task A_rename_stopped_dead_leaves_the_file_under_one_of_its_two_names_with_its_record(string point, bool trust) {
        var scene = await Make();
        using var temp = scene.Temp;
        string renamed = Path.Combine(scene.From, "멍멍이.bin");
        AssertKilled(Run(scene.Data, Switches(false, trust, "rename", scene.Path, "멍멍이.bin", "--kill-at", point)), point);
        Assert.True(Fake.Holds(scene.Path, scene.Bytes) ^ Fake.Holds(renamed, scene.Bytes));
        await using var rig = await Rig.Open(false, trust, temp);
        await rig.Engine.Recover();
        await AssertRecordIsWhereTheFileIs(rig, scene);
        // A rename that had not happened yet is not done behind the person's back.
        Assert.Equal(point == "placing", File.Exists(scene.Path));
        Assert.Empty(rig.Engine.Batches);
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Theory]
    [InlineData("placing")]
    [InlineData("placed")]
    [InlineData("fixed")]
    public async Task A_folder_rename_stopped_dead_leaves_the_records_of_its_files_in_line(string point) {
        var scene = await Make();
        using var temp = scene.Temp;
        string renamed = Path.Combine(scene.Temp.Path, "새 이름");
        AssertKilled(Run(scene.Data, "renamefolder", scene.From, "새 이름", "--kill-at", point), point);
        Assert.True(Directory.Exists(scene.From) ^ Directory.Exists(renamed));
        await using var rig = await Rig.Open(temp: temp);
        await rig.Engine.Recover();
        await AssertRecordIsWhereTheFileIs(rig, scene);
        Assert.Equal(point == "placing", Directory.Exists(scene.From));
        Assert.Equal(0, await rig.UnfinishedJobs());
    }

    [Fact]
    public async Task A_trip_to_the_recycle_bin_stopped_dead_takes_no_covers_out_of_the_records_and_they_wait_for_the_file() {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "recycle", scene.Path, "--kill-at", "recycled"), "recycled");
        Assert.False(File.Exists(scene.Path));
        Assert.True(Fake.Holds(Assert.Single(Directory.GetFiles(Path.Combine(scene.Data, "$Recycle.Bin"))), scene.Bytes));
        await using var rig = await Rig.Open(temp: temp);
        // Stopped between the bin and the records: the record of a file that is gone is still there.
        Assert.Single(await rig.Library.LoadItems());
        await rig.Engine.Recover();
        var went = Assert.Single(await rig.Library.LoadItems());
        Assert.NotEqual(0, went.RecycledUtc);
        Assert.Equal(scene.CoverId, Assert.Single(await rig.Library.LoadCovers()).Id);
        Assert.Contains(rig.Host.Changes, c => c.Moved.Any(i => i.Id == went.Id && i.RecycledUtc != 0));
        Assert.Equal(0, await rig.UnfinishedJobs());
        // Put back where it was: the record is the file's again.
        File.Move(Assert.Single(Directory.GetFiles(Path.Combine(scene.Data, "$Recycle.Bin"))), scene.Path);
        await OriginalFinder.Sweep(rig.Library, rig.Host, [went]);
        Assert.Equal(went.Id, (await rig.RecordAt(scene.Path))!.Id);
    }

    [Fact]
    public async Task While_two_drives_look_like_the_same_one_nothing_left_by_an_earlier_run_is_gone_on_with() {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", "fixed"), "fixed");
        await using var rig = await Rig.Open(true, true, temp);
        // The drive and a clone of it are both plugged in when the program starts.
        var twin = rig.Drive with { Letter = rig.Drive.Letter == "Q" ? "R" : "Q" };
        await rig.Host.Use([rig.Drive, twin]);
        await rig.Engine.Recover();
        var batch = Assert.Single(rig.Engine.Batches);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Paused, batch.State);
        Assert.Equal(FileTexts.DriveUnclear.Now, batch.Note);
        // Copied and recorded, but the original was not deleted on a drive that can't be told from its twin.
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
        // Only the one drive again: the original goes, through the usual check.
        await rig.Host.Use([rig.Drive]);
        rig.Engine.Resume(batch);
        await rig.Idle();
        Assert.Equal(BatchState.Done, batch.State);
        Assert.False(File.Exists(scene.Path));
        Assert.True(Fake.Holds(scene.Arrived, scene.Bytes));
    }

    [Fact]
    public async Task A_backup_of_the_records_carries_no_unfinished_work_that_could_come_alive_elsewhere() {
        var scene = await Make();
        using var temp = scene.Temp;
        AssertKilled(Run(scene.Data, "move", scene.Path, scene.To, "--across", "--kill-at", "fixed"), "fixed");
        string backup = Path.Combine(scene.Temp.Path, "backup", "library.sqlite");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        await using (var rig = await Rig.Open(true, true, temp)) {
            Assert.Equal(1, await rig.UnfinishedJobs());
            await rig.Library.ExportForBackup(backup);
            Assert.Equal(1, await rig.UnfinishedJobs());   // the records themselves keep their journal
        }
        // Restored (opened as the records of a fresh start) right when the drive is plugged in: the old move must
        // not go on, and above all the original must not be deleted by it.
        string restoredData = Path.Combine(scene.Temp.Path, "restored");
        Directory.CreateDirectory(restoredData);
        File.Copy(backup, Path.Combine(restoredData, "library.sqlite"));
        await using var restored = await Rig.Open(true, true, temp, libraryFile: Path.Combine(restoredData, "library.sqlite"));
        Assert.Equal(0, await restored.UnfinishedJobs());
        await restored.Engine.Recover();
        Assert.Empty(restored.Engine.Batches);
        restored.Engine.ResumeAll();
        await restored.Idle();
        Assert.True(Fake.Holds(scene.Path, scene.Bytes));
        // What can't be made again came along.
        Assert.Equal(scene.ItemId, Assert.Single(await restored.Library.LoadItems()).Id);
        Assert.Equal(scene.CoverId, Assert.Single(await restored.Library.LoadCovers()).Id);
        Assert.Equal("강아지", Assert.Single(await restored.Library.LoadItemTags()).Tag);
    }
}
