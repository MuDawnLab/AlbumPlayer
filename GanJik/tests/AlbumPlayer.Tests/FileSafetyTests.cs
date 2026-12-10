using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

// The old app's safety checks (gallery-checks\safety\Safety.cs), without its update group: the size rule for a
// file edited where it is, deleting an original only when it is still the file that was copied, and copying
// whole, paused and gone on with, and from the start when the file was swapped meanwhile. Made-up files only.

static class Fake {
    public static byte[] Bytes(int length, int seed) {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    public static string Make(string folder, string name, byte[] bytes) {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static bool Same(string a, string b) => File.Exists(a) && File.Exists(b) && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    public static bool Holds(string path, byte[] bytes) => File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
}

public class SizeRuleTests {
    const double MB = 1024.0 * 1024;

    [Theory]
    [InlineData("a.jpg", 1.0, 60.0, false)]         // a 1 MB photo that became a 60 MB file
    [InlineData("a.jpg", 1.0, 1.05, true)]          // only a photo's details edited
    [InlineData("a.jpg", 8.0, 5.0, true)]           // a photo turned and saved again
    [InlineData("a.jpg", 8.0, 3.0, false)]          // a photo shrunk to less than half
    [InlineData("a.jpg", 1.0, 0.0, false)]          // a photo that became an empty file
    [InlineData("a.mp4", 2.0, 8.0, true)]           // a big cover picture put into a 2 MB video
    [InlineData("a.mp4", 2.0, 11.0, false)]         // a 2 MB video that became 11 MB
    [InlineData("a.mp4", 60.0, 0.0, false)]         // a 60 MB video that became an empty file
    [InlineData("a.mp4", 60.0, 0.001, false)]       // a 60 MB video that became 1 KB
    [InlineData("a.mkv", 700.0, 705.0, true)]       // the tags of a 700 MB video edited
    [InlineData("a.mkv", 700.0, 780.0, false)]      // a 700 MB video that grew by 80 MB
    [InlineData("a.mkv", 20480.0, 22000.0, true)]   // a 20 GB video that grew by 1.5 GB (as before)
    [InlineData("a.MP4", 100.0, 40.0, false)]       // a 100 MB video shrunk to less than half
    public void A_file_edited_where_it_is_counts_as_the_same_original_only_within_the_size_rule(string name, double beforeMb, double nowMb, bool same) {
        Assert.Equal(same, OriginalRules.SizeNear(name, (long)(beforeMb * MB), (long)(nowMb * MB)));
    }
}

public class DeleteIfSameTests {
    static (FileStamp Stamp, ulong Id) FactsOf(string path) {
        var stamp = FileIdentity.Of(path)!.Value;
        return (stamp, FileIdentity.IdsTrusted(path) ? stamp.FileId : 0);
    }

    static Gone Delete(string path, (FileStamp Stamp, ulong Id) facts) =>
        FileIdentity.DeleteIfSame(path, facts.Stamp.Size, facts.Stamp.ModifiedFt, facts.Stamp.VolumeSerial, facts.Id);

    static bool OnNtfs(string folder) {
        try { return string.Equals(new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    [Fact]
    public void On_an_NTFS_drive_the_file_number_is_read() {
        using var temp = new TempFolder();
        if (!OnNtfs(temp.Path)) return;
        string path = Fake.Make(temp.Path, "same.bin", Fake.Bytes(5000, 1));
        Assert.NotEqual(0UL, FactsOf(path).Id);
    }

    [Fact]
    public void A_file_that_is_as_it_was_is_deleted() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "same.bin", Fake.Bytes(5000, 1));
        var facts = FactsOf(path);
        Assert.Equal(Gone.Deleted, Delete(path, facts));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_file_whose_size_changed_stays() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "size.bin", Fake.Bytes(5000, 2));
        var facts = FactsOf(path);
        File.AppendAllText(path, "x");
        Assert.Equal(Gone.Changed, Delete(path, facts));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void A_file_whose_time_changed_stays() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "time.bin", Fake.Bytes(5000, 3));
        var facts = FactsOf(path);
        File.SetLastWriteTimeUtc(path, DateTime.FromFileTimeUtc(facts.Stamp.ModifiedFt).AddSeconds(2));
        Assert.Equal(Gone.Changed, Delete(path, facts));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Another_file_of_the_same_size_and_time_stays() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "swap.bin", Fake.Bytes(5000, 4));
        var facts = FactsOf(path);
        if (facts.Id == 0) return;   // no lasting file numbers on this drive: this can't be told
        File.Delete(path);
        string other = Fake.Make(temp.Path, "other.bin", Fake.Bytes(5000, 5));
        File.Move(other, path);
        File.SetLastWriteTimeUtc(path, DateTime.FromFileTimeUtc(facts.Stamp.ModifiedFt));
        Assert.Equal(Gone.Changed, Delete(path, facts));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void A_read_only_file_is_deleted_too() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "readonly.bin", Fake.Bytes(5000, 6));
        var facts = FactsOf(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Equal(Gone.Deleted, Delete(path, facts));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_file_another_program_has_open_is_not_touched() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "busy.bin", Fake.Bytes(5000, 7));
        var facts = FactsOf(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            Assert.Equal(Gone.Unsure, Delete(path, facts));
            Assert.True(File.Exists(path));
        }
    }

    [Fact]
    public void A_read_only_file_that_could_not_be_deleted_is_still_read_only() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "busy-ro.bin", Fake.Bytes(5000, 8));
        var facts = FactsOf(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) Delete(path, facts);
        Assert.True(File.Exists(path));
        Assert.True((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
        File.SetAttributes(path, FileAttributes.Normal);
    }

    [Fact]
    public void A_name_with_Korean_letters_and_spaces_is_deleted_too() {
        using var temp = new TempFolder();
        string path = Fake.Make(temp.Path, "한글 이름 (1).bin", Fake.Bytes(123, 9));
        var facts = FactsOf(path);
        Assert.Equal(Gone.Deleted, Delete(path, facts));
        Assert.False(File.Exists(path));
    }
}

public class FileCopierTests {
    // Ten of the copier's 4 MB steps, so a pause lands in the middle.
    const int Big = 40 << 20;

    // A copier that pauses once the first piece is written.
    static FileCopier PausingAfterFirstPiece(long length) {
        bool pause = false;
        var copier = new FileCopier();
        copier.PauseAsked = () => pause;
        copier.Progress = done => { if (done > 0 && done < length) pause = true; };
        return copier;
    }

    [Fact]
    public void The_copy_is_the_original_byte_for_byte_and_then_the_original_is_deleted() {
        using var temp = new TempFolder();
        string from = Path.Combine(temp.Path, "from"), to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        string source = Fake.Make(from, "movie.bin", Fake.Bytes(Big, 11));
        var copied = new FileCopier().Copy(source, to, FileCopier.LandingName("movie.bin"));
        Assert.True(Fake.Same(source, copied.Landing));
        Assert.True((File.GetAttributes(copied.Landing) & FileAttributes.Hidden) != 0);
        Assert.Equal(File.GetLastWriteTimeUtc(source), File.GetLastWriteTimeUtc(copied.Landing));
        Assert.Equal(Gone.Deleted, FileIdentity.DeleteIfSame(source, copied.SourceSize, copied.SourceModifiedFt, copied.SourceSerial, copied.SourceFileId));
        Assert.False(File.Exists(source));
        Assert.True(FileCopier.DeleteTemp(copied.Landing));
    }

    [Fact]
    public void With_the_check_after_copying_on_the_copy_still_runs_to_its_end() {
        using var temp = new TempFolder();
        string to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        string source = Fake.Make(Path.Combine(temp.Path, "from"), "verify.bin", Fake.Bytes(Big, 12));
        long compared = 0;
        var copier = new FileCopier { Comparing = done => compared = done };
        var copied = copier.Copy(source, to, FileCopier.LandingName("verify.bin"), verify: true);
        Assert.True(Fake.Same(source, copied.Landing));
        Assert.Equal(Big, compared);
    }

    [Fact]
    public void A_copy_paused_in_the_middle_goes_on_into_the_same_file_and_comes_out_the_same() {
        using var temp = new TempFolder();
        string to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        string source = Fake.Make(Path.Combine(temp.Path, "from"), "pause.bin", Fake.Bytes(Big, 13));
        var copier = PausingAfterFirstPiece(Big);
        Assert.Throws<CopyPausedException>(() => copier.Copy(source, to, FileCopier.LandingName("pause.bin")));
        var partial = copier.Paused!;
        Assert.InRange(partial.Offset, 1, Big - 1);
        Assert.Equal(partial.Offset, new FileInfo(partial.Landing).Length);
        // Both files are let go of while paused: the drive could be taken out.
        using (new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        using (new FileStream(partial.Landing, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        var copied = new FileCopier().Copy(source, to, FileCopier.LandingName("pause.bin"), partial);
        Assert.Equal(partial.Landing, copied.Landing);
        Assert.True(Fake.Same(source, copied.Landing));
    }

    [Fact]
    public void A_paused_copy_starts_again_from_nothing_when_another_file_took_the_originals_place() {
        using var temp = new TempFolder();
        string from = Path.Combine(temp.Path, "from"), to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        byte[] big = Fake.Bytes(Big, 14);
        string source = Fake.Make(from, "swapped.bin", big);
        var stamp = File.GetLastWriteTimeUtc(source);
        var copier = PausingAfterFirstPiece(Big);
        Assert.Throws<CopyPausedException>(() => copier.Copy(source, to, FileCopier.LandingName("swapped.bin")));
        var partial = copier.Paused!;
        if (partial.SourceFileId == 0) return;   // no lasting file numbers on this drive: this can't be told
        // Same size, same time, same bytes around where the copy stopped; only the beginning differs. Going on
        // would leave a copy that is half one file and half the other.
        byte[] changed = (byte[])big.Clone();
        changed[0] ^= 0xFF;
        changed[1] ^= 0xFF;
        File.Delete(source);
        File.Move(Fake.Make(from, "twin.bin", changed), source);
        File.SetLastWriteTimeUtc(source, stamp);
        var copied = new FileCopier().Copy(source, to, FileCopier.LandingName("swapped.bin"), partial);
        Assert.True(Fake.Same(source, copied.Landing));
        Assert.False(File.Exists(partial.Landing) && partial.Landing != copied.Landing);
    }

    [Fact]
    public void A_copy_gone_on_with_after_a_pause_is_compared_with_the_original_and_thrown_away_when_it_differs() {
        using var temp = new TempFolder();
        string to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        byte[] big = Fake.Bytes(Big, 17);
        string source = Fake.Make(Path.Combine(temp.Path, "from"), "edited.bin", big);
        var stamp = File.GetLastWriteTimeUtc(source);
        var copier = PausingAfterFirstPiece(Big);
        Assert.Throws<CopyPausedException>(() => copier.Copy(source, to, FileCopier.LandingName("edited.bin")));
        var partial = copier.Paused!;
        // Saved again where it is by a program that keeps the size and puts the old time back (a tag editor set up
        // that way): the same file, the same size, time and ending; only a byte near the start differs.
        using (var file = new FileStream(source, FileMode.Open, FileAccess.Write, FileShare.Read)) {
            file.Position = 10;
            file.WriteByte((byte)(big[10] ^ 0xFF));
        }
        File.SetLastWriteTimeUtc(source, stamp);
        var problem = Assert.Throws<IOException>(() => new FileCopier().Copy(source, to, FileCopier.LandingName("edited.bin"), partial));
        Assert.Equal(FileTexts.CopyDiffers.Now, problem.Message);
        // Half the old file and half the new one is not a copy: it is thrown away, and the original is as it is.
        Assert.Empty(Directory.GetFiles(to));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void A_cancelled_copy_leaves_nothing_behind() {
        using var temp = new TempFolder();
        string to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        string source = Fake.Make(Path.Combine(temp.Path, "from"), "cancel.bin", Fake.Bytes(Big, 15));
        bool cancel = false;
        var copier = new FileCopier();
        copier.CancelAsked = () => cancel;
        copier.Progress = done => { if (done > 0) cancel = true; };
        Assert.Throws<OperationCanceledException>(() => copier.Copy(source, to, FileCopier.LandingName("cancel.bin")));
        Assert.Empty(Directory.GetFiles(to));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void A_file_that_changes_while_it_is_copied_is_not_taken_for_copied() {
        using var temp = new TempFolder();
        string to = Path.Combine(temp.Path, "to");
        Directory.CreateDirectory(to);
        string source = Fake.Make(Path.Combine(temp.Path, "from"), "changing.bin", Fake.Bytes(9 << 20, 16));
        // Paused after the first piece; the original is given another time; going on finds it changed.
        var copier = PausingAfterFirstPiece(9 << 20);
        Assert.Throws<CopyPausedException>(() => copier.Copy(source, to, FileCopier.LandingName("changing.bin")));
        var partial = copier.Paused!;
        File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(source).AddMinutes(1));
        // The half-copied file belongs to the file as it was: it is thrown away and the copy starts over.
        var copied = new FileCopier().Copy(source, to, FileCopier.LandingName("changing.bin"), partial);
        Assert.NotEqual(partial.Landing, copied.Landing);
        Assert.False(File.Exists(partial.Landing));
        Assert.True(Fake.Same(source, copied.Landing));
    }
}
