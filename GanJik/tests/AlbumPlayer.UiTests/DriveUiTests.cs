using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;

namespace AlbumPlayer.UiTests;

/// <summary>The drives among the added folders: grouped, with the room each has left. Made-up drives only.</summary>
[Collection("headless")]
public class DriveUiTests(HeadlessFixture app) {
    const long GB = 1L << 30;

    static bool Pump(Func<bool> done, int ms = 8000) {
        var clock = Stopwatch.StartNew();
        while (true) {
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
            if (clock.ElapsedMilliseconds > ms) return false;
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }
    }

    static DriveRoom? LinesOf(FolderWindow window, long volumeId) {
        foreach (var head in window.Tree.GetVisualDescendants().OfType<DockPanel>().Where(d => d.Tag is TreeRow { DriveHeading: true } row && row.VolumeId == volumeId))
            if (head.GetVisualDescendants().OfType<DriveRoom>().FirstOrDefault() is { } lines) return lines;   // (beside the name, inside the part that lays the two out)
        return null;
    }

    [Fact]
    public async Task Added_folders_come_by_drive_with_the_room_left_and_a_sleeping_drive_is_not_asked() {
        var world = await MadeUpWorld.Make();
        var one = world.Drive with { Label = "하나", FreeBytes = 120 * GB, TotalBytes = 500 * GB };
        var two = new MountedVolume { Letter = "R", Serial = 0x77, TotalBytes = 4096 * GB, FileSystem = "NTFS", Label = "둘", Kind = DriveKind.Fixed, FreeBytes = 3000 * GB };
        var plugged = new List<MountedVolume> { one, two };
        int asked = 0, driveReads = 0;
        long freeNow = 120 * GB;
        world.Put(MadeUpWorld.Listing(@"R:\여행", 6));
        world.Catalog.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
        world.Catalog.DriveSignature = () => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        world.Catalog.ReadDrive = letter => { Interlocked.Increment(ref driveReads); return plugged.FirstOrDefault(d => d.Letter == letter); };
        world.Catalog.ReadDrives = answered => { foreach (var drive in plugged) answered(drive); return Task.CompletedTask; };
        world.Catalog.ReadSpace = letter => { Interlocked.Increment(ref asked); return letter == "Q" ? (freeNow, 500 * GB) : (2900 * GB, 4096 * GB); };
        try {
            app.Run(() => {
                AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean));
                AppState.UseForChecks(world.Catalog);
                ShelfFolderRecord Add(string folder) { var task = world.Catalog.AddFolder(folder); Assert.True(Pump(() => task.IsCompleted)); return task.Result!; }
                var a = Add(MadeUpWorld.Dogs);
                var b = Add(@"R:\여행");
                var c = Add(MadeUpWorld.OnlyFolders);
                long q = a.Place.VolumeId, r = b.Place.VolumeId;
                Assert.True(Pump(() => world.Catalog.Jobs.Summary().Open == 0));
                var window = new FolderWindow(world.Catalog, Place.Everything);
                world.Windows.Add(window);
                window.Width = 1138;
                window.Height = 900;
                window.Show();
                Assert.True(Pump(() => LinesOf(window, q) != null && LinesOf(window, r) != null));
                var rows = window.Tree.Rows;
                int headQ = rows.ToList().FindIndex(x => x.DriveHeading && x.VolumeId == q), headR = rows.ToList().FindIndex(x => x.DriveHeading && x.VolumeId == r);
                Assert.Equal("하나 (Q:)", rows[headQ].Label);
                // Both folders of Q: are under it, also the one added last; R:'s is under R:.
                Assert.Equal([a.Id, c.Id], rows.Skip(headQ + 1).TakeWhile(x => !x.DriveHeading && x.Depth > 1).Where(x => x.Shelf != null).Select(x => x.Shelf!.Id));
                Assert.Equal([b.Id], rows.Skip(headR + 1).TakeWhile(x => !x.DriveHeading && x.Depth > 1).Where(x => x.Shelf != null).Select(x => x.Shelf!.Id));
                Assert.Equal("120GB / 500GB", LinesOf(window, q)!.Text);
                Assert.Equal("2.93TB / 4TB", LinesOf(window, r)!.Text);

                // Folded, the folders go and the room stays; the whole heading folded, too.
                window.Tree.ToggleForChecks(rows[headQ]);
                Assert.True(Pump(() => window.Tree.Rows.All(x => x.Shelf?.Id != a.Id) && LinesOf(window, q)?.Text == "120GB / 500GB"));
                window.Tree.ToggleForChecks(window.Tree.Rows.First(x => x.Key == "drive:" + q));
                window.Tree.ToggleForChecks(window.Tree.Rows.First(x => x.Key == "app"));
                Assert.True(Pump(() => window.Tree.Rows.All(x => x.Key != "everything") && window.Tree.Rows.Any(x => x.Shelf != null) && LinesOf(window, q)?.Text == "120GB / 500GB"));
                window.Tree.ToggleForChecks(window.Tree.Rows.First(x => x.Key == "app"));

                // Whatever the tree's width and the text size, the number is never cut: it is whole, or, where the row has
                // no room for it beside the whole name, not drawn at all (the row's tip says it).
                foreach (int percent in new[] { 70, 100, 150, 200 })
                    foreach (int width in new[] { 1280, 1138, 960, 560 }) {
                        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.UiScale, percent));
                        window.Width = width;
                        Assert.True(Pump(() => LinesOf(window, r) != null));
                        for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                        foreach (long id in new[] { q, r }) {
                            var text = LinesOf(window, id)!;
                            var head = (Control)text.Parent!;
                            double right = text.TranslatePoint(new Point(text.Bounds.Width, 0), head)!.Value.X;
                            bool whole = text.Bounds.Width + text.Margin.Left + text.Margin.Right + 0.5 >= text.DesiredSize.Width && right <= head.Bounds.Width + 0.5;
                            Assert.True(whole || text.Bounds.Width < 0.5, $"{text.Text} is cut at {width}, {percent}% ({right:F0} of {head.Bounds.Width:F0})");
                        }
                    }
                AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean));
                void Wait(int ms) { var clock = Stopwatch.StartNew(); Pump(() => clock.ElapsedMilliseconds >= ms, ms + 1000); }
                void Change(string was) { var task = world.Catalog.CheckChangedForChecks(was, world.Catalog.DriveSignature()); Assert.True(Pump(() => task.IsCompleted)); }

                // Nothing uses a drive: it is not asked, however often the timer looks.
                Wait(5200);
                int before = asked;
                for (int i = 0; i < 5; i++) world.Catalog.SpaceTickForChecks();
                Wait(100);
                Assert.Equal(before, asked);
                // One is used: it alone is asked, and the number on screen follows. (Asking does not count as using it.)
                freeNow = 80 * GB;
                world.Catalog.Open(MadeUpWorld.Dogs, fresh: true);
                Wait(300);
                world.Catalog.SpaceTickForChecks();
                Assert.True(Pump(() => LinesOf(window, q)?.Text == "80GB / 500GB"));
                world.Catalog.SpaceTickForChecks();
                Wait(100);
                Assert.Equal(before + 1, asked);

                // R: is unplugged: nothing is asked, it goes pale and keeps what was seen last, with the day.
                int reads = driveReads;
                string was = world.Catalog.DriveSignature();
                plugged.Remove(two);
                Change(was);
                Assert.Equal(reads, driveReads);
                Assert.True(Pump(() => window.Tree.Rows.Any(x => x.DriveHeading && x.VolumeId == r && x.Away) && LinesOf(window, r) is { } gone && gone.Tip.Contains("에 본 용량")));
                Assert.Equal("2.93TB / 4TB", LinesOf(window, r)!.Text);
                Assert.Contains(window.Tree.Rows, x => x.Shelf?.Id == b.Id && x.Away);
                Assert.Contains(window.Tree.Rows, x => x.DriveHeading && x.VolumeId == q && !x.Away);
                // Kept for the next run.
                var kept = world.Library.LoadSettings();
                Assert.True(Pump(() => kept.IsCompleted));
                Assert.Equal(3000 * GB, DriveSpace.Parse(kept.Result.Ui("driveSpace." + r))!.Free);
                // Back again: only it is asked.
                was = world.Catalog.DriveSignature();
                plugged.Add(two with { FreeBytes = 1000 * GB });
                Change(was);
                Assert.Equal(reads + 1, driveReads);
                Assert.True(Pump(() => LinesOf(window, r) is { Text: "1000GB / 4TB" } back && !back.Tip.Contains("에 본 용량")));
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_drive_unfolds_wherever_its_row_is_pressed_and_is_dragged_to_another_place() {
        var world = await MadeUpWorld.Make();
        var plugged = new List<MountedVolume>();
        for (int i = 0; i < 4; i++) plugged.Add(new MountedVolume { Letter = "QRST"[i].ToString(), Serial = (uint)(100 + i), TotalBytes = 900 * GB, FreeBytes = (50 + i) * GB, FileSystem = "NTFS", Label = "하드 " + i, Kind = DriveKind.Fixed });
        string[] folders = [@"Q:\가", @"Q:\나", @"Q:\가\속", @"R:\다", @"S:\라", @"T:\마"];
        foreach (string f in folders) world.Put(MadeUpWorld.Listing(f, 2));
        int reads = 0;
        world.Catalog.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
        world.Catalog.DriveSignature = () => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        world.Catalog.ReadDrive = letter => { Interlocked.Increment(ref reads); return plugged.FirstOrDefault(d => d.Letter == letter); };
        world.Catalog.ReadDrives = answered => { Interlocked.Increment(ref reads); foreach (var drive in plugged) answered(drive); return Task.CompletedTask; };
        world.Catalog.ReadDevices = () => plugged.Select(d => new DriveDevice { Id = d.Letter, Letters = [d.Letter] }).ToList();
        var readFolder = world.Catalog.ReadFolder;
        world.Catalog.ReadFolder = (path, a, b) => { Interlocked.Increment(ref reads); return readFolder(path, a, b); };
        try {
            app.Run(() => {
                AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean));
                AppState.UseForChecks(world.Catalog);
                foreach (string f in folders) { var task = world.Catalog.AddFolder(f); Assert.True(Pump(() => task.IsCompleted)); Assert.NotNull(task.Result); }
                Assert.True(Pump(() => world.Catalog.Jobs.Summary().Open == 0));
                var window = new FolderWindow(world.Catalog, Place.Everything);
                world.Windows.Add(window);
                window.Width = 1138;
                window.Height = 900;
                window.Show();
                var tree = window.Tree;
                void Frames() { for (int i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
                Assert.True(Pump(() => tree.Rows.Count(x => x.DriveHeading) == 4), string.Join(" | ", tree.Rows.Select(x => x.Key + " " + x.Label)));
                Frames();
                string Drives() => string.Concat(tree.Rows.Where(x => x.DriveHeading).Select(x => x.Path![0]));
                int IndexOf(string letter) => tree.Rows.ToList().FindIndex(x => x.DriveHeading && x.Path == letter + @":\");
                int Under(string letter) => tree.Rows.Skip(IndexOf(letter) + 1).TakeWhile(x => x.Depth > 1).Count();
                Point At(int index, double x, double part = 0.5) {
                    var row = tree.List.ContainerFromIndex(index)!;
                    return row.TranslatePoint(new Point(x, row.Bounds.Height * part), window)!.Value;
                }
                void Press(Point p) { window.MouseMove(p); window.MouseDown(p, MouseButton.Left); Frames(); window.MouseUp(p, MouseButton.Left); Frames(); }
                void Drag(Point from, Point to) {
                    window.MouseMove(from); window.MouseDown(from, MouseButton.Left); Frames();
                    for (int i = 1; i <= 8; i++) { window.MouseMove(from + (to - from) * (i / 8.0), RawInputModifiers.LeftMouseButton); Frames(); }
                    window.MouseUp(to, MouseButton.Left); Frames();
                }
                // The inner added folder is under the one it is in.
                Assert.Equal(@"Q:\가,Q:\가\속,Q:\나", string.Join(",", tree.Rows.Where(x => x.Shelf != null && x.Path!.StartsWith('Q')).Select(x => x.Path)));
                // The heading above folds only the collections.
                int app1 = tree.Rows.ToList().FindIndex(x => x.Key == "app");
                Press(At(app1, 60));
                Assert.DoesNotContain(tree.Rows, x => x.Key == "everything");
                Assert.Equal(3, Under("Q"));
                // Name, arrow, room: each press folds or unfolds, also on the same row again and again. Nothing is read.
                int before = reads;
                foreach (double x in new[] { 60.0, 26.0, 190.0 })
                    for (int n = 0; n < 4; n++) { Press(At(IndexOf("Q"), x)); Assert.Equal(n % 2 == 0 ? 0 : 3, Under("Q")); Assert.Equal(n % 2 == 1, tree.Rows[IndexOf("Q")].Unfolded); }
                Press(At(IndexOf("S"), 60));
                Assert.Equal(0, Under("S"));
                Assert.Equal(3, Under("Q"));
                Assert.Equal(before, reads);
                Press(At(app1, 60));
                Assert.Contains(tree.Rows, x => x.Key == "everything");
                // Dragged: T before Q, then Q to the end. A little movement is still a press.
                Assert.Equal("QRST", Drives());
                Drag(At(IndexOf("T"), 60), At(IndexOf("Q"), 60, 0.1));
                Assert.Equal("TQRS", Drives());
                Drag(At(IndexOf("Q"), 60), At(IndexOf("S"), 60, 1.2));
                Assert.Equal("TRSQ", Drives());
                Drag(At(IndexOf("R"), 60), At(IndexOf("R"), 60) + new Point(0, 3));
                Assert.Equal("TRSQ", Drives());
                Assert.Equal(0, Under("R"));
                // The folders in a drive are dragged as before, and the drives stay.
                int first = tree.Rows.ToList().FindIndex(x => x.Shelf != null && x.Path == @"Q:\나");
                Drag(At(first, 90), At(IndexOf("Q") + 1, 90, 0.1));
                Assert.True(Pump(() => string.Join(",", tree.Rows.Where(x => x.Shelf != null && x.Path!.StartsWith('Q')).Select(x => x.Path)) == @"Q:\나,Q:\가,Q:\가\속"));
                Drag(At(first, 90), At(IndexOf("Q") + 3, 90, 1.1));
                Assert.Equal("TRSQ", Drives());
                // By the menu's lines, and unplugged and back under another letter: the same place.
                tree.MoveDrive(tree.Rows[IndexOf("Q")], -1);
                Assert.Equal("TRQS", Drives());
                tree.MoveDrive(tree.Rows[IndexOf("T")], 1);
                Assert.Equal("RTQS", Drives());
                tree.MoveDrive(tree.Rows[IndexOf("R")], -1);
                Assert.Equal("RTQS", Drives());
                void Change(Action what) { string was = world.Catalog.DriveSignature(); what(); var task = world.Catalog.CheckChangedForChecks(was, world.Catalog.DriveSignature()); Assert.True(Pump(() => task.IsCompleted)); Frames(); }
                var t = plugged.First(d => d.Letter == "T");
                Change(() => plugged.Remove(t));
                Assert.True(Pump(() => tree.Rows.Where(x => x.DriveHeading).ToList() is { Count: 4 } heads && heads[1].Away));
                var gone = tree.Rows.ToList().FindIndex(x => x.DriveHeading && x.Away);
                if (!tree.Rows[gone].Unfolded) Press(At(gone, 60));
                Assert.True(tree.Rows[gone + 1].Shelf != null && tree.Rows[gone + 1].Away);
                Change(() => plugged.Add(t with { Letter = "X" }));
                Assert.True(Pump(() => Drives() == "RXQS"));
                // The list of drives to take out has the same order, and a window opened later too.
                world.Catalog.RefreshDevices();
                var list = new EjectList(world.Catalog);
                var host = new Window { Content = list, Width = 400, Height = 500 };
                host.Show();
                Assert.True(Pump(() => list.RowsForChecks.Count == 4 && string.Concat(list.RowsForChecks.Select(r => r.Name[^3])) == "RXQS"), string.Join("|", list.RowsForChecks.Select(r => r.Name)));
                tree.MoveDrive(tree.Rows[IndexOf("S")], -1);
                Assert.True(Pump(() => string.Concat(list.RowsForChecks.Select(r => r.Name[^3])) == "RXSQ"));
                host.Close();
                var second = new FolderWindow(world.Catalog, Place.Everything);
                world.Windows.Add(second);
                second.Show();
                Assert.True(Pump(() => string.Concat(second.Tree.Rows.Where(x => x.DriveHeading).Select(x => x.Path![0])) == "RXSQ"));
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Drives_are_taken_out_each_on_its_own_and_the_list_stays() {
        var world = await MadeUpWorld.Make();
        Assert.False(AlbumPlayer.Windows.DriveDevices.RealEjectAllowed);
        var slow = new ManualResetEventSlim();
        DriveDevice Device(string id, params string[] letters) => new() { Id = id, Letters = letters };
        var all = new List<DriveDevice> { Device("a", "Q"), Device("b", "R", "S"), Device("c", "T") };
        var asked = new ConcurrentBag<string>();
        world.Catalog.DriveLetters = () => [];
        world.Catalog.ReadDevices = () => all.ToList();
        world.Catalog.EjectDevice = device => {
            asked.Add(device.Id);
            if (device.Id == "a") slow.Wait(10000);
            return device.Id == "c" ? EjectAnswer.Refused : EjectAnswer.Done;
        };
        try {
            app.Run(() => {
                AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean));
                AppState.UseForChecks(world.Catalog);
                world.Catalog.RefreshDevices();
                var window = new FolderWindow(world.Catalog, Place.Everything);
                world.Windows.Add(window);
                window.Width = 1138; window.Height = 663;
                window.Show();
                Assert.True(Pump(() => world.Catalog.Devices.Count == 3));
                Assert.Null(world.Catalog.DeviceOf("C"));
                window.EjectButtonForChecks.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.True(Pump(() => window.EjectListForChecks?.RowsForChecks.Count == 3));
                var list = window.EjectListForChecks!;
                // Two drives on one device: that they go together is said before.
                Assert.Equal(DriveTexts.Together.Format("R:, S:"), list.RowsForChecks[1].Note);
                list.AllForChecks.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                // The slow one holds nothing up.
                Assert.True(Pump(() => list.RowsForChecks[1].Note == DriveTexts.Ejected.Now && list.RowsForChecks[2].Note == DriveTexts.EjectRefused.Now));
                Assert.Equal(DriveTexts.Ejecting.Now, list.RowsForChecks[0].Note);
                Assert.Same(list, window.EjectListForChecks);
                Assert.False(list.RowsForChecks[0].Eject.IsEnabled);
                Assert.True(list.RowsForChecks[2].Eject.IsEnabled);
                // Away from Windows' list, the line stays and still says it.
                all.RemoveAt(1);
                world.Catalog.RefreshDevices();
                Assert.True(Pump(() => world.Catalog.Devices.Count == 2));
                Assert.Equal(3, list.RowsForChecks.Count);
                Assert.Equal(DriveTexts.Ejected.Now, list.RowsForChecks[1].Note);
                slow.Set();
                Assert.True(Pump(() => list.RowsForChecks[0].Note == DriveTexts.Ejected.Now));
                // Plugged in again, it can be taken out again.
                world.Catalog.RefreshDevices();
                Pump(() => false, 200);
                all.Add(Device("b", "R", "S"));
                world.Catalog.RefreshDevices();
                Assert.True(Pump(() => list.RowsForChecks[1].Eject.IsEnabled && list.RowsForChecks[1].Note == DriveTexts.Together.Format("R:, S:")));
                // Work on the drive speaks against it, and Windows is not asked.
                int before = asked.Count;
                using (world.Catalog.Guard.Take(@"T:\x.jpg")) {
                    var task = world.Catalog.Eject(all.First(d => d.Id == "c"));
                    Assert.True(Pump(() => task.IsCompleted));
                    Assert.Equal((EjectPhase.Failed, DriveTexts.EjectMaking.Now), (task.Result.Phase, task.Result.Why));
                }
                Assert.Equal(before, asked.Count);
            });
        } finally { slow.Set(); await world.Close(app); }
    }

    [Fact]
    public async Task How_a_drive_is_connected_is_said_and_what_to_try_comes_one_at_a_time() {
        var world = await MadeUpWorld.Make();
        var here = new DriveDevice { Id = "one", Letters = ["Q"], Speed = ConnectionSpeed.Slow };
        var devices = new List<DriveDevice> { here, new() { Id = "fast", Letters = ["R"], Speed = ConnectionSpeed.Fast }, new() { Id = "old", Letters = ["S"] } };
        world.Catalog.ReadDevices = () => devices.ToList();
        world.Catalog.EjectDevice = _ => EjectAnswer.Refused;
        try {
            app.Run(() => {
                AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean));
                AppState.UseForChecks(world.Catalog);
                var window = new FolderWindow(world.Catalog, Place.Everything);
                world.Windows.Add(window);
                window.Width = 1138; window.Height = 663;
                window.Show();
                var add = world.Catalog.AddFolder(MadeUpWorld.Dogs);
                Assert.True(Pump(() => add.IsCompleted));
                window.EjectButtonForChecks.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.True(Pump(() => window.EjectListForChecks?.RowsForChecks.Count == 3));
                var list = window.EjectListForChecks!;
                // Slow, fast, and a device with only one speed: nothing is said of that one, and nothing comes up by itself.
                Assert.Equal([(false, true), (true, false), (false, false)], list.SpeedsForChecks.Select(s => (s.Fast, s.Slow.IsVisible)));
                Assert.Equal("", list.GuideForChecks);
                void Press(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                void Now(params DriveDevice[] there) { devices.RemoveRange(0, devices.Count); devices.AddRange(there); Pump(() => false, 60); world.Catalog.RefreshDevices(); Pump(() => false, 150); }
                Press(list.SpeedsForChecks[0].Slow);
                Assert.True(Pump(() => list.GuideForChecks == DriveTexts.TryPort.Now));
                // Plugged in elsewhere and still slow: the next thing by itself. Looking again changes nothing.
                Now();
                Assert.Equal(DriveTexts.TryPort.Now, list.GuideForChecks);
                Now(here);
                Assert.Equal(DriveTexts.TryCable.Now, list.GuideForChecks);
                Now(here);
                Assert.Equal(DriveTexts.TryCable.Now, list.GuideForChecks);
                // A value that can't be trusted says nothing either way.
                Now();
                Now(here with { Speed = ConnectionSpeed.Unknown });
                Assert.Equal(DriveTexts.TryCable.Now, list.GuideForChecks);
                // Another port gives it another name: it is told by its disk. Fast now: it was the cable.
                Now(here with { Id = "another name", Speed = ConnectionSpeed.Fast });
                Assert.Equal(DriveTexts.WasCable.Now, list.GuideForChecks);
                Assert.Contains(list.SpeedsForChecks, s => s.Fast);
                Press(list.GuideCloseForChecks);
                Assert.True(Pump(() => list.GuideForChecks == ""));
                // By hand, to the end.
                Now(here);
                Press(list.SpeedsForChecks.First(s => s.Slow.IsVisible).Slow);
                foreach (var words in new[] { DriveTexts.TryPort, DriveTexts.TryCable, DriveTexts.TryNoHub }) {
                    Assert.True(Pump(() => list.GuideForChecks == words.Now));
                    Press(list.GuideNextForChecks);
                }
                Assert.True(Pump(() => list.GuideForChecks == DriveTexts.TriedAll.Now && !list.GuideNextForChecks.IsVisible));
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_held_line_begins_nothing_until_it_is_released_and_closing_frees_it() {
        using var queues = new VolumeQueues();
        await queues.Run(@"Q:\a", WorkRank.OnScreen, () => { });
        queues.Hold(@"Q:\");
        var waits = queues.Run(@"Q:\a", WorkRank.OnScreen, () => 5);
        Assert.Equal(7, await queues.Run(@"R:\a", WorkRank.OnScreen, () => 7));
        await Task.Delay(80);
        Assert.False(waits.IsCompleted);
        Assert.False(queues.Running(@"Q:\"));
        queues.Release(@"Q:\");
        Assert.Equal(5, await waits.WaitAsync(TimeSpan.FromSeconds(5)));
        queues.Hold(@"Q:\");
        var never = queues.Run(@"Q:\a", WorkRank.OnScreen, () => 5);
        queues.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never);
    }

    [Fact]
    public void What_is_kept_of_a_drives_room_is_read_back_and_nonsense_is_not() {
        var space = new DriveSpace(5, 10, 100);
        Assert.Equal(space, DriveSpace.Parse(space.ToStored()));
        Assert.Equal(0.5, space.Used);
        foreach (string bad in new[] { "", "1|2", "a|b|c", "11|10|5", "-1|10|5", "1|0|5", "1|10|99999999999999999999" }) Assert.Null(DriveSpace.Parse(bad));
        Assert.Equal("3.64TB", DriveTexts.Size((long)(3.64 * 1024 * GB) + 1));
        Assert.Equal("812GB", DriveTexts.Size(812 * GB + 5));
        Assert.Equal("4.5GB", DriveTexts.Size((long)(4.59 * GB)));
        Assert.Equal("320MB", DriveTexts.Size(320L << 20));
    }
}
