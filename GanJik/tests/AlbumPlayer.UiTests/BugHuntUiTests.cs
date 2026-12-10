using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Windows;

namespace AlbumPlayer.UiTests;

/// <summary>What the step 2 bug hunt found in the folder window and what stands behind it, each kept from coming back.</summary>
[Collection("headless")]
public class Step2BugHuntUiTests(HeadlessFixture app) {
    static readonly Shape Usual = new(1138, 663, 100, true, true);

    static bool Pump(Func<bool> done, int ms = 8000) {
        var clock = Stopwatch.StartNew();
        while (true) {
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
            if (clock.ElapsedMilliseconds > ms) return false;
            Thread.Sleep(3);
        }
    }

    static void Rest(int ms) {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(3); }
        Dispatcher.UIThread.RunJobs();
    }

    static async Task<bool> Until(Func<bool> done, int ms = 8000) {
        var clock = Stopwatch.StartNew();
        while (!done()) {
            if (clock.ElapsedMilliseconds > ms) return false;
            await Task.Delay(10);
        }
        return true;
    }

    static FolderWindow Open(MadeUpWorld world, Place place, SettingsSnapshot? more = null) {
        AppState.UseForChecks((more ?? SettingsSnapshot.Empty).With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        AppState.UseForChecks(world.Catalog);
        var window = new FolderWindow(world.Catalog, place);
        world.Windows.Add(window);
        window.Closed += (_, _) => world.Windows.Remove(window);
        window.Show();
        window.Width = 1138;
        window.Height = 663;
        Pump(() => !window.View.Busy && window.View.State != PageState.Loading);
        return window;
    }

    static int Media(IEnumerable<AlbumPlayer.Data.ListingRow> rows) =>
        rows.Count(r => r.Kind is (int)MediaKind.Photo or (int)MediaKind.Video or (int)MediaKind.Animation);

    static async Task<ShelfFolderRecord> Add(MadeUpWorld world, string folder) {
        var added = await world.Catalog.AddFolder(folder);
        Assert.NotNull(added);
        Assert.True(await Until(() => world.Catalog.Jobs.Summary().Open == 0));
        return added!;
    }

    [Fact]
    public async Task Another_disk_on_the_same_letter_never_changes_what_is_remembered_of_the_first() {
        var world = await MadeUpWorld.Make();
        try {
            await Add(world, MadeUpWorld.Dogs);
            Assert.Equal(4, (await world.Cache.LoadFolders()).Count);

            // Another disk is plugged into Q: (the table of drives still takes it for the first). It has no such folder.
            world.Drive = world.Drive with { Serial = 0x77777777, Label = "another" };
            world.Disk.TryRemove(MadeUpWorld.Dogs, out _);
            // (A disk can't be pulled and another be up within a second: for that long the last look at the drive stands.)
            await Task.Delay(1100);
            world.Catalog.Open(MadeUpWorld.Dogs, WorkRank.OnScreen, fresh: true);
            Assert.True(await Until(() => world.Catalog.ProblemOf(MadeUpWorld.Dogs) == FolderProblem.Missing));
            await Task.Delay(250);
            var kept = await world.Cache.LoadFolders();
            Assert.Equal(4, kept.Count);                      // nothing of the first disk was forgotten

            // The other disk has a folder of that name with other files: they are not written down as the first disk's.
            world.Put(MadeUpWorld.Listing(MadeUpWorld.Dogs, 3));
            world.Catalog.Open(MadeUpWorld.Dogs, WorkRank.OnScreen, fresh: true);
            Assert.True(await Until(() => world.Catalog.Listings.Find(MadeUpWorld.Dogs)?.Files.Count == 3));
            await Task.Delay(250);
            var after = await world.Cache.LoadFolders();
            Assert.Equal(48, Media(after.Single(f => f.Place.Path.EndsWith("강아지 사진")).Rows));
            // And the table of drives was asked again: the first disk's folder is known to be away now.
            Assert.True(await Until(() => world.Catalog.Model.PathOf(world.Catalog.Model.Shelf[0]) == null));

            // The first disk comes back: its folder is there again with all that was remembered.
            world.Drive = world.Drive with { Serial = 0x51515151, Label = "made up" };
            world.Put(MadeUpWorld.Listing(MadeUpWorld.Dogs, 48, "2024 봄", "2024 여름", "움짤 모음"));
            await world.Catalog.AfterFirstScreen();
            Assert.True(await Until(() => world.Catalog.Listings.Find(MadeUpWorld.Dogs)?.Files.Count == 48 && world.Catalog.Listings.Find(MadeUpWorld.Spring) != null));
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_folder_left_out_of_no_cover_yet_stays_out_though_the_folder_around_it_is_added_too() {
        var world = await MadeUpWorld.Make();
        try {
            await Add(world, MadeUpWorld.Dogs);
            var spring = await Add(world, MadeUpWorld.Spring);
            world.Catalog.ChangeFolder(spring.Id, offUncovered: true);
            app.Run(() => {
                var window = Open(world, Place.Uncovered, SettingsSnapshot.Empty.With(AppSettings.UncoveredRange, AppSettings.UncoveredAdded));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 60), "no cover yet shows " + window.Tiles.Tiles.Count + " (66 with the folder that was left out)");
                Assert.DoesNotContain(window.Tiles.Tiles, t => PathText.Same(t.Folder, MadeUpWorld.Spring));
                window.Go(Place.Everything);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66));     // "everything" still has it
                // Put back, it is in again.
                world.Catalog.ChangeFolder(spring.Id, offUncovered: false);
                window.Go(Place.Uncovered);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_change_seen_while_a_folder_is_being_read_makes_it_read_once_more() {
        var world = await MadeUpWorld.Make();
        try {
            using var hold = new ManualResetEventSlim(false);
            world.Hold = hold;
            int before = world.Reads;
            world.Catalog.Open(MadeUpWorld.Nothing, WorkRank.OnScreen, fresh: true);          // the reading begins and takes its time
            Assert.True(await Until(() => world.Reads == before + 1));
            world.Put(MadeUpWorld.Listing(MadeUpWorld.Nothing, 2));                           // two files arrive after it passed
            world.Catalog.Open(MadeUpWorld.Nothing, WorkRank.Soon, fresh: true);              // the watcher says so
            world.Hold = null;
            hold.Set();
            Assert.True(await Until(() => world.Catalog.Listings.Find(MadeUpWorld.Nothing)?.Files.Count == 2), "the two new files never showed");
            Assert.Equal(before + 2, world.Reads);
        } finally { world.Hold = null; await world.Close(app); }
    }

    [Fact]
    public async Task A_folder_moved_into_an_added_folder_is_read_and_remembered_with_what_is_in_it() {
        var world = await MadeUpWorld.Make();
        try {
            await Add(world, MadeUpWorld.Dogs);
            await world.Catalog.AfterFirstScreen();
            string trip = MadeUpWorld.Dogs + @"\여행";
            world.Put(MadeUpWorld.Listing(trip, 5, "첫째 날"));
            world.Put(MadeUpWorld.Listing(trip + @"\첫째 날", 2));
            world.Put(MadeUpWorld.Listing(MadeUpWorld.Dogs, 48, "2024 봄", "2024 여름", "움짤 모음", "여행"));
            world.Catalog.Open(MadeUpWorld.Dogs, WorkRank.OnScreen, fresh: true);             // the watcher saw the folder arrive
            Assert.True(await Until(() => world.Catalog.Listings.Find(trip + @"\첫째 날") != null), "the new folder was not read");
            Assert.True(await Until(() => world.Cache.LoadFolders().GetAwaiter().GetResult().Count == 6));
            app.Run(() => {
                var window = Open(world, Place.Everything);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66 + 7));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_collection_watches_the_folders_that_are_added_now_and_lets_go_of_what_it_asked_for() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                // (Added here, on the screen thread's own turn: what the catalog tells the screen from outside a
                // turn is lost in these tests, where the screen's line of work is made anew for every turn.)
                var adding = world.Catalog.AddFolder(MadeUpWorld.Dogs);
                Assert.True(Pump(() => adding.IsCompleted && world.Catalog.Jobs.Summary().Open == 0));
                var dogs = world.Catalog.Model.Shelf.Single();
                var window = Open(world, Place.Everything);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66));
                Assert.Equal([MadeUpWorld.Dogs + "|*"], world.Catalog.WatchedForChecks);
                // Another folder is added while the page is up: it is watched from now on.
                world.Catalog.AddFolder(MadeUpWorld.OnlyFolders);
                Assert.True(Pump(() => world.Catalog.WatchedForChecks.Count == 2), string.Join(", ", world.Catalog.WatchedForChecks) + " / added: " + string.Join(", ", world.Catalog.Model.Shelf.Select(f => world.Catalog.Model.PathOf(f))) + " / page asked: " + string.Join(", ", window.View.WatchedForChecks.Select(w => w.Path)));
                // The first is taken out: it is watched no more, though the page never left.
                world.Catalog.RemoveFolder(dogs.Id);
                Assert.True(Pump(() => world.Catalog.WatchedForChecks.SequenceEqual([MadeUpWorld.OnlyFolders + "|*"])), string.Join(", ", world.Catalog.WatchedForChecks));
                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(world.Catalog.WatchedForChecks);
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Looking_through_the_computer_again_shows_the_files_of_now_even_in_the_same_folders() {
        string temp = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", "scan-" + Guid.NewGuid().ToString("N"));
        string photos = Path.Combine(temp, "사진");
        Directory.CreateDirectory(photos);
        File.WriteAllBytes(Path.Combine(photos, "옛.jpg"), [1, 2, 3]);
        var world = await MadeUpWorld.Make();
        try {
            world.Catalog.ScanRootsForChecks = () => [temp];
            FolderWindow? window = null;
            app.Run(() => {
                window = Open(world, Place.Uncovered, SettingsSnapshot.Empty.With(AppSettings.UncoveredRange, AppSettings.UncoveredComputer));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 1 && window.Tiles.Tiles[0].Name == "옛.jpg"), "the first look found " + window.Tiles.Tiles.Count);
            });
            // The same folder, another file: the look finds one folder with photos, as before.
            File.Delete(Path.Combine(photos, "옛.jpg"));
            File.WriteAllBytes(Path.Combine(photos, "새.jpg"), [1, 2, 3]);
            app.Run(() => {
                world.Catalog.ScanComputer(again: true);
                Assert.True(Pump(() => window!.Tiles.Tiles.Count == 1 && window.Tiles.Tiles[0].Name == "새.jpg"), "the page still shows " + string.Join(", ", window!.Tiles.Tiles.Select(t => t.Name)));
                window!.Close();
            });
        } finally {
            await world.Close(app);
            try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task An_answer_about_a_path_typed_earlier_does_not_take_the_window_from_where_it_went_since() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6));
                window.Go(Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                // The drive is slow to answer from here on.
                using var gate = new ManualResetEventSlim(false);
                world.Catalog.Disk.Run(@"Q:\slow", WorkRank.OnScreen, () => { gate.Wait(10000); });
                window.OpenFromOutside(MadeUpWorld.Nothing);        // a path is typed: "is it a file or a folder?" waits for the drive
                window.Go(Place.Folder(MadeUpWorld.Spring));        // the person clicks somewhere else meanwhile
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Spring && window.Tiles.Tiles.Count == 6));
                gate.Set();
                Rest(300);
                Assert.Equal(MadeUpWorld.Spring, window.View.Place.Path);   // the late answer did not move the window
                // Typed and left alone, the path is gone to.
                window.OpenFromOutside(MadeUpWorld.Nothing);
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Nothing));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_folder_deleted_while_it_is_on_screen_stops_showing_its_files() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                // On a drive the records know nothing of yet.
                var window = Open(world, Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6));
                world.Disk.TryRemove(MadeUpWorld.Spring, out _);
                world.Catalog.Open(MadeUpWorld.Spring, WorkRank.OnScreen, fresh: true);       // the watcher saw it go
                Assert.True(Pump(() => window.View.State == PageState.Missing && window.Tiles.Tiles.Count == 0), "still " + window.Tiles.Tiles.Count + " tiles, " + window.View.State);
                // And on a drive that has a record by now (a folder of it is added), in a folder that is not added.
                var adding = world.Catalog.AddFolder(MadeUpWorld.OnlyFolders);
                Assert.True(Pump(() => adding.IsCompleted && world.Catalog.Jobs.Summary().Open == 0));
                world.Put(MadeUpWorld.Listing(MadeUpWorld.Nothing, 2));
                window.Go(Place.Folder(MadeUpWorld.Nothing));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 2));
                world.Disk.TryRemove(MadeUpWorld.Nothing, out _);
                world.Catalog.Open(MadeUpWorld.Nothing, WorkRank.OnScreen, fresh: true);
                Assert.True(Pump(() => window.View.State == PageState.Missing && window.Tiles.Tiles.Count == 0), "still " + window.Tiles.Tiles.Count + " tiles, " + window.View.State);
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_big_list_that_shrinks_never_reads_a_tile_number_of_the_list_before() {
        var world = await MadeUpWorld.Make();
        try {
            string big = MadeUpWorld.Root + @"\큰 폴더";
            world.Put(MadeUpWorld.Listing(big, 50000));
            app.Run(() => {
                var window = Open(world, Place.Folder(big));
                var grid = window.Tiles;
                Assert.True(Pump(() => grid.Tiles.Count == 50000 && grid.LayoutIsCurrent, 20000));
                grid.ScrollForChecks(grid.Layout.Height);
                Dispatcher.UIThread.RunJobs();
                Assert.True(grid.Offset > 0);
                // Most of the files go away. For a frame or two the tiles are the new ones and the layout the old one.
                world.Put(MadeUpWorld.Listing(big, 20001));
                world.Catalog.Open(big, WorkRank.OnScreen, fresh: true);
                bool sawBehind = false;
                Assert.True(Pump(() => {
                    if (grid.Tiles.Count != 20001) return false;
                    if (!grid.LayoutIsCurrent) sawBehind = true;
                    // Everything the window may ask the grid in that moment.
                    _ = grid.TopTile;
                    _ = grid.Selected;
                    grid.HandleKey(Key.End, KeyModifiers.Shift);
                    grid.HandleKey(Key.Left, KeyModifiers.None);
                    window.MouseDown(new Point(700, 300), MouseButton.Left, RawInputModifiers.Shift);
                    window.MouseUp(new Point(700, 300), MouseButton.Left, RawInputModifiers.Shift);
                    return true;
                }, 20000));
                Assert.True(Pump(() => grid.LayoutIsCurrent));
                Assert.All(grid.Selected, tile => Assert.Contains(tile, grid.Tiles));
                Assert.True(sawBehind || grid.LayoutIsCurrent);
                // Back from there, the window asks for the tile at the top: it is one of the list of now, or none.
                window.Go(Place.ThisPc);
                Assert.True(Pump(() => window.View.Place.Kind == PlaceKind.ThisPc));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_range_being_drawn_does_not_outlive_the_list_it_was_drawn_on() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Place.Folder(MadeUpWorld.Spring));
                var grid = window.Tiles;
                Assert.True(Pump(() => grid.Tiles.Count == 6 && grid.LayoutIsCurrent));
                window.CaptureRenderedFrame();
                // The last file is chosen; with Ctrl held a range is drawn from the empty space under the tiles.
                var last = grid.Layout.BoxOf(grid.Layout.LastTile);
                var onLast = grid.DrawingSurface.TranslatePoint(new Point(last.Left + last.Width / 2, last.Top + 20), window)!.Value;
                window.MouseDown(onLast, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(onLast, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(1, grid.SelectedCount);
                var from = grid.DrawingSurface.TranslatePoint(new Point(grid.DrawingSurface.Bounds.Width - 30, grid.Layout.Height + 60), window)!.Value;
                window.MouseDown(from, MouseButton.Left, RawInputModifiers.Control);
                window.MouseMove(from + new Point(-40, 40), RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, grid.SelectedCount);                 // what was chosen stays while the range is drawn
                // Three of the six files are deleted by another program meanwhile.
                world.Put(MadeUpWorld.Listing(MadeUpWorld.Spring, 3));
                world.Catalog.Open(MadeUpWorld.Spring, WorkRank.OnScreen, fresh: true);
                Assert.True(Pump(() => grid.Tiles.Count == 3 && grid.LayoutIsCurrent));
                window.MouseMove(from + new Point(-80, 80), RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.All(grid.Selected, tile => Assert.Contains(tile, grid.Tiles));
                Assert.True(grid.SelectedCount <= 3);
                window.MouseUp(from + new Point(-80, 80), MouseButton.Left, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                // The page's own menu works on what is chosen now.
                window.MenuForChecks(null);
                window.Close();
            });
        } finally { await world.Close(app); }
    }
}
