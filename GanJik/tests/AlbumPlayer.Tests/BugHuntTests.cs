using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

/// <summary>What the step 2 bug hunt found in the parts without a window, each kept from coming back.</summary>
[Collection("shared state")]
public class Step2BugHuntTests {
    static async Task<bool> Until(Func<bool> done, int ms = 15000) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done()) {
            if (clock.ElapsedMilliseconds > ms) return false;
            await Task.Delay(10);
        }
        return true;
    }

    static string Jpeg(TempFolder temp, string name, int width, int height, int seed = 1) {
        using var bitmap = Pictures.MadeUp(width, height, seed);
        Pictures.SaveJpeg(bitmap, temp.File(name));
        return temp.File(name);
    }

    [Fact]
    public async Task Work_still_waiting_when_the_lines_are_closed_is_told_it_will_not_run() {
        var queues = new VolumeQueues(1);
        using var hold = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        var first = queues.Run(@"E:\a", WorkRank.OnScreen, () => { started.Set(); hold.Wait(5000); });
        Assert.True(started.Wait(5000));
        bool ran = false;
        var second = queues.Run(@"E:\b", WorkRank.Behind, () => { ran = true; return 1; });
        queues.Dispose();
        // Whoever waits for it hears at once that it was dropped, instead of waiting for good.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(5)));
        hold.Set();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(ran);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queues.Run(@"E:\c", WorkRank.OnScreen, () => 1));
    }

    static FolderListing List(params (string Name, int Width, bool Saved)[] files) => new() {
        Path = @"E:\p",
        Files = files.Select(f => new FileEntry { Name = f.Name, Size = 1, ModifiedFt = 1, Kind = MediaKind.Photo, Width = f.Width, Height = f.Width > 0 ? 100 : 0, TileSaved = f.Saved }).ToArray(),
    };

    [Fact]
    public void A_fresh_reading_and_what_tile_making_learned_never_undo_each_other() {
        var book = new ListingBook();
        var told = new List<string>();
        book.Changed += told.Add;
        // Nothing there, and the change says "leave it": nothing is put in.
        var none = book.Change(@"E:\p", old => null);
        Assert.True(none.Now == null && !none.Changed && book.Find(@"E:\p") == null);

        Assert.True(book.Change(@"E:\p\", old => List(("a.jpg", 0, false))).Changed);
        Assert.Single(told);
        // Tile making learned a.jpg's shape and saved its picture; then a reading made before that arrives, with a new file.
        book.Change(@"E:\p", old => ListingBook.WithTiles(old!, [new ListingBook.TileNote("a.jpg", 1, 1, 160, 100, true)]));
        var after = book.Change(@"E:\p", old => ListingBook.KeepKnown(List(("a.jpg", 0, false), ("b.jpg", 0, false)), old));
        Assert.Equal(["a.jpg", "b.jpg"], after.Now!.Files.Select(f => f.Name));
        Assert.True(after.Now.Files[0].TileSaved && after.Now.Files[0].Width == 160);   // what was learned is still there
        // The other way round: a note made from the list before the new file came is laid over the list of now.
        var noted = book.Change(@"E:\p", old => ListingBook.WithTiles(old!, [new ListingBook.TileNote("b.jpg", 1, 1, 50, 100, false)]));
        Assert.Equal(2, noted.Now!.Files.Count);
        Assert.Equal(50, noted.Now.Files[1].Width);
        Assert.True(noted.Now.Files[0].TileSaved);
        // A note for a file that is gone changes nothing, and the screen is not told.
        int before = told.Count;
        var gone = book.Change(@"E:\p", old => ListingBook.WithTiles(old!, [new ListingBook.TileNote("zzz.jpg", 1, 1, 50, 100, true)]));
        Assert.False(gone.Changed);
        Assert.Same(noted.Now, gone.Now);
        Assert.Equal(before, told.Count);
    }

    [Fact]
    public void Two_names_that_differ_only_in_case_have_pictures_of_their_own_where_case_counts() {
        var lower = new StoredPath(3, @"\Photos\a.jpg");
        var upper = new StoredPath(3, @"\Photos\A.jpg");
        // An ordinary folder: one file, however it is written.
        Assert.Equal(TileKeys.For(lower, 1, 2), TileKeys.For(upper, 1, 2));
        Assert.Equal(TileKeys.Memory(@"E:\P\a.jpg", 1, 2), TileKeys.Memory(@"e:\p\A.JPG", 1, 2));
        // A folder that tells names apart by case: two files, two pictures.
        Assert.NotEqual(TileKeys.For(lower, 1, 2, nameExact: true), TileKeys.For(upper, 1, 2, nameExact: true));
        Assert.NotEqual(TileKeys.Memory(@"E:\P\a.jpg", 1, 2, true), TileKeys.Memory(@"E:\P\A.jpg", 1, 2, true));
        // The folders above are the same folders however the path was typed.
        Assert.Equal(TileKeys.For(new StoredPath(3, @"\photos\a.jpg"), 1, 2, true), TileKeys.For(lower, 1, 2, true));
        Assert.Equal(TileKeys.Memory(@"E:\P\a.jpg", 1, 2, true), TileKeys.Memory(@"e:\p\a.jpg", 1, 2, true));
        // And a file's key in such a folder is never the key the same name has in an ordinary one.
        Assert.NotEqual(TileKeys.For(lower, 1, 2, true), TileKeys.For(lower, 1, 2, false));

        var tiles = TileComposer.Compose([new FolderListing {
            Path = @"E:\p", CaseSensitive = true,
            Files = [new FileEntry { Name = "A.jpg", Size = 1, ModifiedFt = 2, Kind = MediaKind.Photo }, new FileEntry { Name = "a.jpg", Size = 1, ModifiedFt = 2, Kind = MediaKind.Photo }],
        }], LibraryModel.Empty);
        Assert.All(tiles, tile => Assert.True(tile.CaseExact));
        Assert.All(TileComposer.Compose([List(("a.jpg", 0, false))], LibraryModel.Empty), tile => Assert.False(tile.CaseExact));
    }

    [Fact]
    public void A_look_that_is_stopped_keeps_what_it_had_found_until_then() {
        using var temp = new TempFolder();
        File.WriteAllBytes(temp.File("here.jpg"), [1, 2, 3]);
        for (int i = 0; i < 5; i++) {
            Directory.CreateDirectory(temp.File("folder " + i));
            File.WriteAllBytes(Path.Combine(temp.File("folder " + i), "a.jpg"), [1, 2, 3]);
        }
        var stop = new CancellationTokenSource();
        // Stopped while the first folder is being read: that folder was found, the five inside it are not gone into.
        var request = new ScanRequest { Roots = [temp.Path], AskEverything = false, WorkersPerRoot = 1, Excluded = _ => { stop.Cancel(); return false; } };
        var found = ComputerScan.Run(request, new ScanProgress(), stop.Token);
        Assert.Equal(temp.Path, Assert.Single(found).Path);
        // Not stopped, the same look finds all six.
        Assert.Equal(6, ComputerScan.Run(new ScanRequest { Roots = [temp.Path], AskEverything = false }, new ScanProgress(), CancellationToken.None).Count);
    }

    [Fact]
    public async Task A_picture_that_only_C_may_give_is_never_taken_from_the_original() {
        using var temp = new TempFolder();
        string original = Jpeg(temp, "fine.jpg", 800, 600);
        File.WriteAllText(temp.File("cover-broken.jpg"), "this is not a picture");
        using var supply = new TileSupply<FakeImage>(bitmap => new FakeImage(bitmap.Width, bitmap.Height), _ => { });
        int made = 0, unreadable = 0;
        supply.Made += _ => Interlocked.Increment(ref made);
        supply.SavedUnreadable += _ => Interlocked.Increment(ref unreadable);
        // A cover (or a folder's little picture): what is on C: is all there is.
        supply.Want(this, [new TileWant { Key = "cover", Path = original, SavedFile = temp.File("cover-broken.jpg"), Side = 100, SavedIsFinal = true }]);
        Assert.True(await Until(() => supply.IsFailed("cover")), "the broken picture was never given up");
        await Task.Delay(400);
        Assert.Null(supply.Get("cover"));     // the original's picture did not take the cover's place
        Assert.Equal(0, made);                // and the original was not read at all
        Assert.Equal(1, unreadable);
    }

    [Fact]
    public async Task The_same_picture_wanted_at_two_sizes_is_fetched_at_the_bigger_and_reading_it_is_told() {
        using var temp = new TempFolder();
        string saved = Jpeg(temp, "saved.jpg", 448, 336);
        foreach (bool smallFirst in new[] { true, false }) {
            using var supply = new TileSupply<FakeImage>(bitmap => new FakeImage(bitmap.Width, bitmap.Height), _ => { });
            int read = 0;
            supply.SavedRead += _ => Interlocked.Increment(ref read);
            var want = new TileWant { Key = "k", Path = @"Z:\none\k.jpg", SavedFile = saved, Side = 100, SavedIsFinal = true };
            object small = new(), big = new();
            // Two windows show the same file, one with small tiles and one with big ones.
            if (smallFirst) { supply.Want(small, [want]); supply.Want(big, [want with { Side = 440 }]); }
            else { supply.Want(big, [want with { Side = 440 }]); supply.Want(small, [want]); }
            Assert.True(await Until(() => supply.Get("k") is { Width: > 300 }, 5000), "the big window never got its bigger picture (small first: " + smallFirst + ")");
            Assert.True(read >= 1);
        }
    }
}
