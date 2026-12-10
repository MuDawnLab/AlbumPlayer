using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.Tests;

public class SingleInstanceTests {
    [Fact]
    public void A_second_start_hands_its_path_to_the_first_and_is_not_first_itself() {
        using var temp = new TempFolder();
        using var first = new SingleInstance(temp.Path);
        Assert.True(first.IsFirst);
        var got = new System.Collections.Concurrent.BlockingCollection<string>();
        first.Listen(got.Add);

        // The second copy runs on another thread here; in real life it is another process.
        string? secondResult = null;
        var second = new Thread(() => {
            using var again = new SingleInstance(temp.Path);
            secondResult = again.IsFirst + "|" + again.Send(@"E:\사진\고양이 영상.mp4") + "|" + again.Send(SingleInstance.ComeForward);
        });
        second.Start();
        second.Join();
        Assert.Equal("False|True|True", secondResult);
        Assert.True(got.TryTake(out string? path, 3000));
        Assert.Equal(@"E:\사진\고양이 영상.mp4", path);
        Assert.True(got.TryTake(out string? forward, 3000));
        Assert.Equal(SingleInstance.ComeForward, forward);
    }

    [Fact]
    public void Another_records_folder_is_another_program_as_far_as_this_goes() {
        using var a = new TempFolder();
        using var b = new TempFolder();
        using var first = new SingleInstance(a.Path);
        bool otherIsFirst = false;
        var thread = new Thread(() => { using var other = new SingleInstance(b.Path); otherIsFirst = other.IsFirst; });
        thread.Start();
        thread.Join();
        Assert.True(first.IsFirst);
        Assert.True(otherIsFirst);   // a check on its own records never meets the person's GanJik
    }

    [Fact]
    public void When_the_first_copy_is_gone_the_next_one_is_first() {
        using var temp = new TempFolder();
        var thread = new Thread(() => { using var gone = new SingleInstance(temp.Path); Assert.True(gone.IsFirst); });
        thread.Start();
        thread.Join();
        using var next = new SingleInstance(temp.Path);
        Assert.True(next.IsFirst);
    }

    [Fact]
    public void A_caller_that_connects_and_says_nothing_does_not_block_the_next_one() {
        using var temp = new TempFolder();
        using var first = new SingleInstance(temp.Path);
        var got = new System.Collections.Concurrent.BlockingCollection<string>();
        first.Listen(got.Add);
        // Something connects to the pipe and then stalls without sending its line.
        using var silent = new System.IO.Pipes.NamedPipeClientStream(".", first.PipeName, System.IO.Pipes.PipeDirection.Out);
        silent.Connect(3000);
        // A real second start a moment later is still heard (the silent one is given two seconds, no more).
        bool sent = false;
        var second = new Thread(() => { using var again = new SingleInstance(temp.Path); sent = again.Send(@"C:\after the silent one.mp4", timeoutMs: 8000); });
        second.Start();
        second.Join();
        Assert.True(sent);
        Assert.True(got.TryTake(out string? path, 5000));
        Assert.Equal(@"C:\after the silent one.mp4", path);
    }

    [Fact]
    public void With_nobody_listening_sending_gives_up_instead_of_hanging() {
        using var temp = new TempFolder();
        using var alone = new SingleInstance(temp.Path);
        Assert.False(alone.Send("x", timeoutMs: 300));
    }
}

public class WindowsPartsTests {
    [Fact]
    public void The_system_drive_is_read_with_its_serial_size_and_file_system() {
        string letter = Path.GetPathRoot(Environment.SystemDirectory)![..1];
        Assert.Contains(letter, Volumes.Letters());
        var volume = Volumes.Read(letter);
        Assert.NotNull(volume);
        Assert.Equal(letter.ToUpperInvariant(), volume!.Letter);
        Assert.True(volume.TotalBytes > 1_000_000_000);
        Assert.False(string.IsNullOrEmpty(volume.FileSystem));
        Assert.Equal(DriveKind.Fixed, volume.Kind);
        // The same drive asked twice is the same volume: that is what covers and tags hang on.
        var again = Volumes.Read(letter)!;
        Assert.Equal((volume.Serial, volume.TotalBytes, volume.FileSystem), (again.Serial, again.TotalBytes, again.FileSystem));
    }

    [Fact]
    public async Task Every_drive_is_asked_on_its_own_so_one_slow_drive_holds_up_nobody() {
        var found = new System.Collections.Concurrent.ConcurrentBag<MountedVolume>();
        await Volumes.ReadAll(found.Add).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains(found, v => v.Letter == Path.GetPathRoot(Environment.SystemDirectory)![..1].ToUpperInvariant());
        Assert.Equal(found.Count, found.Select(v => v.Letter).Distinct().Count());
    }

    [Fact]
    public void A_drive_that_is_not_there_gives_nothing() {
        string? free = "ZYXWVUTSRQPONMLKJIHGFED".Select(c => c.ToString()).FirstOrDefault(l => !Volumes.Letters().Contains(l));
        if (free != null) Assert.Null(Volumes.Read(free));
    }

    [Fact]
    public void Without_a_package_the_records_go_to_local_app_data_and_the_tests_folder_wins() {
        Assert.False(Packaging.IsPackaged);   // the tests never run from a Store package
        Assert.Null(Packaging.FamilyName());
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local, AppInfo.DataName), Packaging.DataRoot(null));
        Assert.Equal(Path.Combine(local, AppInfo.DataName), Packaging.DataRoot("  "));
        Assert.Equal(Path.GetFullPath(@"C:\somewhere\else"), Packaging.DataRoot(@"C:\somewhere\else"));
        Assert.DoesNotContain("LoveMyShelf", Packaging.DataRoot(null));
    }

    [Fact]
    public async Task Shell_work_runs_on_a_thread_of_the_kind_the_shell_asks_for() {
        var (state, name, id) = await StaWorker.Run(() => (Thread.CurrentThread.GetApartmentState(), Thread.CurrentThread.Name, Environment.CurrentManagedThreadId));
        Assert.Equal(ApartmentState.STA, state);
        Assert.Equal("GanJik shell", name);
        Assert.NotEqual(Environment.CurrentManagedThreadId, id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => StaWorker.Run<int>(() => throw new InvalidOperationException("carried back")));
    }
}
