using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Data;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.UiTests;

/// <summary>
/// A computer that exists nowhere: one drive Q: with made-up folders and files (names, sizes, shapes only), and
/// records of its own in a folder that is removed afterwards. Nothing of the person's is read.
/// </summary>
public sealed class MadeUpWorld {
    public const string Root = @"Q:\made up";
    public const string Dogs = Root + @"\강아지 사진";
    public const string Spring = Dogs + @"\2024 봄";
    public const string OnlyFolders = Root + @"\폴더만";
    public const string Nothing = Root + @"\빈 폴더";
    public const string Gone = Root + @"\없는 폴더";

    public required Catalog Catalog { get; init; }
    public required LibraryStore Library { get; init; }
    public required CacheStore Cache { get; init; }
    public required string Data { get; init; }
    public ConcurrentDictionary<string, FolderListing> Disk { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every window a test opened, so one that failed halfway does not leave its windows up.</summary>
    public List<Window> Windows { get; } = new();
    public int Reads;
    /// <summary>The disk that sits on Q: right now. Another one can be put there.</summary>
    public volatile MountedVolume Drive = new() { Letter = "Q", Serial = 0x51515151, TotalBytes = 500_000_000_000, FileSystem = "NTFS", Label = "made up", Kind = DriveKind.Fixed };
    /// <summary>Set to make every reading of the made-up disk wait (a slow drive) until it is set again.</summary>
    public ManualResetEventSlim? Hold;

    static readonly (int W, int H)[] Shapes = [(900, 1600), (1200, 1600), (1600, 1200), (1500, 1000), (1920, 1080), (1000, 1000), (2400, 800), (1080, 1350)];
    static readonly string[] Words = ["여행", "고양이", "강아지", "산책", "바다", "meme", "IMG", "screenshot"];
    static readonly string[] Extensions = [".jpg", ".jpg", ".png", ".gif", ".mp4", ".webp"];

    public static FolderListing Listing(string path, int files, params string[] folders) {
        var list = new List<FileEntry>();
        long time = new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();
        for (int i = 0; i < files; i++) {
            string name = $"{Words[i % Words.Length]} {i + 1:000}{Extensions[i % Extensions.Length]}";
            var (w, h) = Shapes[i % Shapes.Length];
            list.Add(new FileEntry { Name = name, Size = 100_000 + i * 1000, ModifiedFt = time + i * 600_000_000L, CreatedFt = time, Kind = FileKinds.Of(name), Width = w, Height = h });
        }
        list.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        return new FolderListing { Path = path, Files = list, Folders = folders.Select(n => new SubfolderEntry { Name = n }).ToArray(), ReadUtc = Clock.NowUtc() };
    }

    public void Put(FolderListing listing) => Disk[listing.Path] = listing;

    public static async Task<MadeUpWorld> Make() {
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(data);
        var library = new LibraryStore(paths.LibraryDb);
        var cache = new CacheStore(paths.CacheDb);
        var state = await library.Opened;
        var catalog = new Catalog(paths, library, cache, state);
        var world = new MadeUpWorld { Catalog = catalog, Library = library, Cache = cache, Data = data };
        world.Put(Listing(Root, 0, "강아지 사진", "폴더만", "빈 폴더"));
        world.Put(Listing(Dogs, 48, "2024 봄", "2024 여름", "움짤 모음"));
        world.Put(Listing(Spring, 6));
        world.Put(Listing(Dogs + @"\2024 여름", 6));
        world.Put(Listing(Dogs + @"\움짤 모음", 6));
        world.Put(Listing(OnlyFolders, 0, "하나", "둘", "셋", "넷", "다섯"));
        world.Put(Listing(Nothing, 0));
        world.Put(Listing(@"Q:\", 0, "made up"));
        catalog.ReadFolder = (path, _, _) => {
            Interlocked.Increment(ref world.Reads);
            bool there = world.Disk.TryGetValue(PathText.TrimEnd(path).Length == 2 ? path + "\\" : PathText.TrimEnd(path), out var listing);
            world.Hold?.Wait(10000);
            return there ? listing! : throw new DirectoryNotFoundException(path);
        };
        catalog.DriveLetters = () => ["Q"];
        catalog.DriveSignature = () => "Q=" + world.Drive.Serial;
        catalog.ReadDrive = letter => letter == "Q" ? world.Drive : null;
        catalog.ReadDrives = answered => {
            answered(world.Drive);
            return Task.CompletedTask;
        };
        catalog.ShellPlacesForChecks = what => what == "pinned" ? [new ShellPlace("강아지 사진", Dogs, true)] : [];
        catalog.ScanRootsForChecks = () => new List<string>();
        await Task.Run(() => catalog.LoadFirst(null));
        return world;
    }

    public async Task Close(HeadlessFixture app) {
        app.Run(() => {
            foreach (var window in Windows.Where(w => w.IsVisible).ToList()) {
                foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
                window.Close();
            }
            Dispatcher.UIThread.RunJobs();
            AppState.UseForChecks((Catalog?)null);
            FolderWindows.ResetForChecks();
        });
        await Startup.Close(null, Library, Cache, Catalog);
        try { Directory.Delete(Data, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

[Collection("headless")]
public partial class FolderWindowTests(HeadlessFixture app) {
    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();

    static Rect InWindow(Visual visual, TopLevel window) {
        var a = visual.TranslatePoint(new Point(0, 0), window) ?? default;
        var b = visual.TranslatePoint(new Point(visual.Bounds.Width, visual.Bounds.Height), window) ?? default;
        return new Rect(a, b);
    }

    /// <summary>Lets the screen thread take what the workers hand over, until something is true.</summary>
    static bool Pump(Func<bool> done, int ms = 8000) {
        var clock = Stopwatch.StartNew();
        while (true) {
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
            if (clock.ElapsedMilliseconds > ms) return false;
            Thread.Sleep(3);
        }
    }

    static void Rest(int ms = 40) {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(3); }
        Dispatcher.UIThread.RunJobs();
    }

    static FolderWindow Open(MadeUpWorld world, Shape shape, Place place, SettingsSnapshot? more = null) {
        AppState.UseForChecks((more ?? SettingsSnapshot.Empty)
            .With(AppSettings.Theme, shape.Light ? AppSettings.ThemeLight : AppSettings.ThemeDark)
            .With(AppSettings.Language, shape.Korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.UiScale, shape.Percent));
        AppState.UseForChecks(world.Catalog);
        var window = new FolderWindow(world.Catalog, place);
        world.Windows.Add(window);
        window.Closed += (_, _) => world.Windows.Remove(window);   // only windows still up are held
        window.Show();
        window.Width = Math.Max(shape.Width, window.MinWidth);
        window.Height = Math.Max(shape.Height, window.MinHeight);
        if (shape.MonitorScale != 1) window.SetRenderScaling(shape.MonitorScale);
        Pump(() => !window.View.Busy && window.View.State != PageState.Loading);
        return window;
    }

    static readonly Shape Usual = new(1138, 663, 100, true, true);

    static void Click(Button button) {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static void Key(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None) {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    // Where a tile is on screen, in the window's units.
    static Point TilePoint(FolderWindow window, int tile) {
        var box = window.Tiles.Layout.BoxOf(tile);
        var inSurface = new Point(box.Left + box.Width / 2, box.Top - window.Tiles.Offset + Math.Min(20, box.Height / 2));
        return window.Tiles.DrawingSurface.TranslatePoint(inSurface, window)!.Value;
    }

    static void ClickTile(FolderWindow window, int tile, RawInputModifiers modifiers = RawInputModifiers.None, MouseButton button = MouseButton.Left) {
        // A tile below the window is scrolled to first, as a person would (scrolling leaves the choice as it is).
        window.Tiles.BringIntoView(tile);
        Dispatcher.UIThread.RunJobs();
        var at = TilePoint(window, tile);
        window.MouseMove(at, modifiers);
        window.MouseDown(at, button, modifiers);
        window.MouseUp(at, button, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    // ----- nothing cut, nothing overlapping -----

    [Fact]
    public async Task Nothing_in_the_folder_window_is_cut_or_overlaps_at_any_size_text_size_language_or_color() {
        var world = await MadeUpWorld.Make();
        try {
            var problems = app.Run(() => {
                var found = new List<string>();
                int shapes = 0;
                foreach (var shape in LayoutTests.AllShapes()) {
                    shapes++;
                    var window = Open(world, shape, Place.Folder(MadeUpWorld.Dogs));
                    try { Walk(world, window, shape, found); }
                    finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
                }
                found.Insert(0, shapes.ToString());
                return found;
            });
            Assert.Equal(5 * 6 * 2 * 2 + 2 * 4, int.Parse(problems[0]));
            problems.RemoveAt(0);
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Distinct().Take(60)));
        } finally { await world.Close(app); }
    }

    // One window taken through the pages and states it can be in.
    static void Walk(MadeUpWorld world, FolderWindow window, Shape shape, List<string> found) {
        void Bad(string what) => found.Add(shape + ": " + what);
        if (!Pump(() => window.Tiles.Tiles.Count == 48)) { Bad("the folder never showed its 48 files (" + window.View.State + ")"); return; }
        Inspect(window, shape, found, "a folder");

        // The rows at their fullest: a search typed, two formats chosen, [Select] on, work going on behind.
        window.SearchForChecks("고양이 사진 검색어");
        window.View.SetQuery(window.View.Query with { Formats = new HashSet<string> { "JPG", "PNG" }, Search = "" });
        Click(window.SelectButton);
        var job = world.Catalog.Jobs.Start(JobKind2.Remember, "만든 일");
        job.Report(0.34, "");
        if (!Pump(() => window.JobsButton.IsVisible && window.SearchBox.IsVisible && !window.View.Busy)) Bad("the busy rows never came up");
        Inspect(window, shape, found, "searching, two formats, selecting, work behind");
        job.Done("");
        world.Catalog.Jobs.ClearFinished();
        Click(window.SelectButton);

        window.Go(Place.Uncovered);
        Pump(() => !window.View.Busy && window.RangeButton.IsVisible && !world.Catalog.Computer.Running);
        Inspect(window, shape, found, "no cover yet");

        window.Go(Place.Everything);
        if (!Pump(() => window.View.State == PageState.NoFoldersAdded && window.Message.IsVisible)) Bad("the everything page did not say that nothing is added (" + window.View.State + ")");
        Inspect(window, shape, found, "everything, nothing added");

        window.Go(Place.ThisPc);
        Pump(() => window.View.State == PageState.Drives);
        Inspect(window, shape, found, "this PC");

        window.Go(Place.Folder(MadeUpWorld.OnlyFolders));
        Pump(() => window.Pane.Shown.Count == 5);
        Inspect(window, shape, found, "a folder of folders");

        window.Go(Place.Folder(MadeUpWorld.Gone));
        if (!Pump(() => window.View.State == PageState.Missing && window.Message.IsVisible)) Bad("a folder that is not there was not said to be missing (" + window.View.State + ")");
        Inspect(window, shape, found, "a missing folder");
    }

    static void Inspect(FolderWindow window, Shape shape, List<string> found, string page) {
        void Bad(string what) => found.Add($"{shape} [{page}]: {what}");
        Dispatcher.UIThread.RunJobs();
        double s = shape.Percent / 100.0;
        var whole = new Rect(0, 0, window.ClientSize.Width, window.ClientSize.Height);
        var bar = InWindow(window.TitleBar, window);
        bool Fits(Button button) {
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
            return presenter == null || presenter.DesiredSize.Width <= button.Bounds.Width + 0.5;
        }

        // ----- the top row: one row, everything whole and side by side, the address bar with room -----
        var top = InWindow(window.TopRow, window);
        if (top.Height > 46 * s) Bad($"the top row is {top.Height / s:F0} tall: a second row has appeared");
        var buttons = window.TopButtons;
        foreach (int always in new[] { 0, 1, 2, 5, 8 })
            if (!buttons[always].IsVisible) Bad("a button that is always there is gone from the top row: #" + always);
        if (window.SearchBox.IsVisible == buttons[6].IsVisible) Bad("the search box and its button show together, or neither does");
        var parts = buttons.Where(b => b.IsVisible).Cast<Control>().Append(window.Address).ToList();
        if (window.SearchBox.IsVisible) parts.Add(window.SearchBox);
        var placed = parts.Select(c => (Control: c, Box: InWindow(c, window))).OrderBy(p => p.Box.Left).ToList();
        for (int i = 0; i < placed.Count; i++) {
            var (control, box) = placed[i];
            if (box.Width < 1) Bad($"top row: {Name(control)} has no width");
            if (box.Left < top.Left - 0.5 || box.Right > top.Right + 0.5) Bad($"top row: {Name(control)} is outside the row ({box.Left:F0}..{box.Right:F0} in {top.Left:F0}..{top.Right:F0})");
            if (box.Top < top.Top - 0.5 || box.Bottom > top.Bottom + 0.5) Bad($"top row: {Name(control)} is taller than the row");
            if (i > 0 && box.Left < placed[i - 1].Box.Right - 0.5) Bad($"top row: {Name(control)} lies over {Name(placed[i - 1].Control)}");
            if (control is Button button && !Fits(button)) Bad($"top row: {Name(control)} is too narrow for what it shows");
        }
        double address = InWindow(window.Address, window).Width;
        // (The least is kept while anything else in the row can still give way: Up, Refresh, New window, the drives, and
        // the words of where the search looks.)
        bool allGaveWay = !buttons[3].IsVisible && !buttons[4].IsVisible && !buttons[7].IsVisible && !window.EjectButtonForChecks.IsVisible
            && (!window.SearchBox.IsVisible || Equals(window.SearchScopeButton.Content, "▾"));
        if (address < FolderWindow.AddressLeast * s - 1 && !allGaveWay) Bad($"the address bar has only {address / s:F0} of room");
        if (window.SearchBox.IsVisible && InWindow(window.SearchBox, window).Width < 119 * s) Bad("the search box is too narrow to type in");
        // What the address bar says is whole and inside it, and it always ends with where the window is.
        if (!window.Address.Editing) {
            var barBox = InWindow(window.Address, window);
            var crumbs = window.Address.ShownCrumbs;
            double before = barBox.Left;
            foreach (var crumb in crumbs) {
                var box = InWindow(crumb, window);
                if (box.Right > barBox.Right + 0.5 || box.Left < before - 0.5)
                    Bad($"address bar: \"{crumb.Tag}\" sticks out of it or lies over its neighbor ({box.Left:F0}..{box.Right:F0} in {barBox.Left:F0}..{barBox.Right:F0})");
                before = box.Right;
            }
            string last = window.Address.PartLabels[^1];
            var lastShown = crumbs.Count >= 2 ? crumbs[^2] : null;
            if (lastShown?.Tag as string != last) Bad($"address bar: it does not end with where the window is (\"{last}\")");
            else if (InWindow(lastShown, window).Width < 24 * s) Bad($"address bar: only {InWindow(lastShown, window).Width / s:F0} of room for \"{last}\"");
        }

        // ----- the bottom row: one row, its three parts beside each other -----
        var bottom = InWindow(window.BottomRow, window);
        if (bottom.Height > 46 * s) Bad($"the bottom row is {bottom.Height / s:F0} tall: a second row has appeared");
        var edges = new List<(double Left, double Right)>();
        foreach (var part in window.BottomParts) {
            var shown = part.Children.Where(c => c.IsVisible).Select(c => (Control: c, Box: InWindow(c, window))).ToList();
            foreach (var (control, box) in shown) {
                if (box.Left < bottom.Left - 0.5 || box.Right > bottom.Right + 0.5) Bad($"bottom row: {Name(control)} is outside the row ({box.Left:F0}..{box.Right:F0} in {bottom.Left:F0}..{bottom.Right:F0})");
                if (box.Top < bottom.Top - 0.5 || box.Bottom > bottom.Bottom + 0.5) Bad($"bottom row: {Name(control)} is taller than the row");
                if (control is Button button && !Fits(button)) Bad($"bottom row: {Name(control)} is too narrow for what it shows");
            }
            if (shown.Count > 0) edges.Add((shown.Min(p => p.Box.Left), shown.Max(p => p.Box.Right)));
        }
        for (int i = 1; i < edges.Count; i++)
            if (edges[i].Left < edges[i - 1].Right - 0.5) Bad($"bottom row: its parts lie over each other ({edges[i - 1].Right:F0} > {edges[i].Left:F0}, level {window.RowsLevel})");
        foreach (var button in window.CollectionButtons) if (!button.IsVisible) Bad("a collection button is gone");
        // What was measured for the level in use is what is on screen (measured wrong, the level would be chosen wrong).
        {
            var (l, m, r) = window.LevelWidths(window.RowsLevel);
            var real = window.BottomParts.Select(p => p.DesiredSize.Width).ToArray();
            if (Math.Abs(l - real[0]) > 0.6 || Math.Abs(m - real[1]) > 0.6 || Math.Abs(r - real[2]) > 0.6)
                Bad($"bottom row: measured {l:F0}, {m:F0}, {r:F0} for level {window.RowsLevel}, but its parts are {real[0]:F0}, {real[1]:F0}, {real[2]:F0} wide");
        }
        // The words give way only as far as the window needs: one step fuller would not have fitted.
        if (window.RowsLevel > 0) {
            var (l, m, r) = window.LevelWidths(window.RowsLevel - 1);
            double side = (window.BottomRow.Bounds.Width - m) / 2;
            if (l <= side && r <= side) Bad($"bottom row: its words are shorter than they need to be (level {window.RowsLevel}; one fuller needs {l:F0} and {r:F0} beside {m:F0}, and each side has {side:F0})");
        }
        if (!window.SortButton.IsVisible || !window.SizeButton.IsVisible || !window.SelectButton.IsVisible) Bad("sort, cover size or select is gone");

        // ----- the middle: the photos keep the room -----
        var center = InWindow(window.Center, window);
        if (center.Bottom > bottom.Top + 0.5 || center.Top < top.Bottom - 0.5) Bad("the middle lies over a row");
        // Only the similar-photo collection adds an extra bar above the tiles.
        double similarBar = window.SimilarBar.IsVisible ? window.SimilarBar.Bounds.Height + window.SimilarBar.Margin.Top + window.SimilarBar.Margin.Bottom : 0;
        if (center.Height < whole.Height - bar.Height - 92 * s - similarBar) Bad($"the photos' room is only {center.Height:F0} of {whole.Height:F0}");
        if (window.Tree.IsVisible) {
            var tree = InWindow(window.Tree, window);
            if (tree.Width > whole.Width * 0.37 + 1) Bad($"the folder tree takes {tree.Width:F0} of {whole.Width:F0}");
            if (tree.Right > center.Left + 0.5) Bad("the folder tree lies over the photos");
        }
        if (window.Tiles.IsVisible) {
            var tiles = InWindow(window.Tiles, window);
            if (tiles.Left < center.Left - 0.5 || tiles.Right > center.Right + 0.5 || tiles.Bottom > center.Bottom + 0.5) Bad("the tiles stick out of the middle");
            if (window.Tiles.Tiles.Count > 0 && window.Tiles.Columns < 1) Bad("the tiles have no column");
        }
        if (window.Pane.IsVisible) {
            var pane = InWindow(window.Pane, window);
            if (pane.Left < center.Left - 0.5 || pane.Right > center.Right + 0.5 || pane.Top < center.Top - 0.5 || pane.Bottom > center.Bottom + 0.5) Bad("the folders area sticks out of the middle");
            if (window.Tiles.IsVisible && window.Tiles.Tiles.Count > 0 && pane.Height > center.Height / 2 + 1) Bad($"the folders area takes {pane.Height:F0} of {center.Height:F0} from the photos");
            foreach (var button in All<Button>(window.Pane).Where(b => b.IsEffectivelyVisible)) {
                var box = InWindow(button, window);
                if (box.Left < pane.Left - 0.5 || box.Right > pane.Right + 0.5) Bad("a button of the folders area sticks out of it");
                if (!Fits(button)) Bad("a button of the folders area is too narrow for what it shows");
            }
        }
        if (window.Message.IsVisible) {
            var message = InWindow(window.Message, window);
            if (message.Left < center.Left - 0.5 || message.Right > center.Right + 0.5 || message.Top < center.Top - 0.5 || message.Bottom > center.Bottom + 0.5)
                Bad($"the page's message sticks out of the middle ({message} in {center})");
            foreach (var button in All<Button>(window.Message).Where(b => b.IsEffectivelyVisible)) if (!Fits(button)) Bad("the message's button is too narrow for its words");
        }

        // ----- words are never squeezed -----
        foreach (var text in All<TextBlock>((Visual)window.Body!)) {
            if (string.IsNullOrEmpty(text.Text) || !text.IsEffectivelyVisible) continue;
            if (text.TextLayout.TextLines.Count > 0 && text.Bounds.Height + 0.5 < text.TextLayout.Height) Bad($"text cut in height: \"{Short(text.Text)}\"");
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 1)
                Bad($"text cut in width: \"{Short(text.Text)}\" needs {text.TextLayout.WidthIncludingTrailingWhitespace:F0}, has {text.Bounds.Width:F0}");
        }
    }

    static string Name(Control control) => control switch {
        AddressBar => "the address bar", TextBox => "the search box", TextBlock t => "the text \"" + Short(t.Text) + "\"",
        Button b => "the button " + (b.Content as string ?? ToolTip.GetTip(b) as string ?? Avalonia.Automation.AutomationProperties.GetName(b) ?? "?"),
        _ => control.GetType().Name,
    };
    static string Short(string? text) => text == null ? "" : text.Length > 24 ? text[..24] + "…" : text;

    // ----- what the window does -----

    [Fact]
    public async Task A_folder_shows_its_files_and_folders_and_a_search_narrows_them() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                Assert.Equal(PageState.Tiles, window.View.State);
                Assert.Equal("강아지 사진", window.Title);
                Assert.Equal("강아지 사진", window.Address.PartLabels[^1]);
                Assert.Equal(3, window.Pane.Shown.Count);
                Assert.Equal(FolderTexts.Count.Format(48), window.CountText.Text);
                Assert.False(window.Message.IsVisible);
                // The page can be drawn (and drawing asks no disk: a disk asked on this thread would throw here).
                Assert.NotNull(window.CaptureRenderedFrame());
                Assert.True(window.Tiles.Drawn > 0);

                // A search, as it is typed.
                window.SearchForChecks("고양이");
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6));
                Assert.All(window.Tiles.Tiles, t => Assert.Contains("고양이", t.Name));
                Assert.True(window.SearchBox.IsVisible);
                window.SearchForChecks("zebra");
                Assert.True(Pump(() => window.View.State == PageState.NothingFound && window.Message.IsVisible));
                Assert.Contains(All<TextBlock>(window.Message), t => t.Text!.Contains("zebra"));
                // Esc in the box takes the search away and folds the box back into its button.
                window.SearchBox.Focus();
                Key(window, Avalonia.Input.Key.Escape);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                Assert.False(window.SearchBox.IsVisible);

                // Formats: only the videos, and the count says how many of how many.
                window.View.SetQuery(window.View.Query with { Formats = new HashSet<string> { "MP4" } });
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 8));
                Assert.Equal(FolderTexts.CountOf.Format(8, 48), window.CountText.Text);
                Assert.Equal(8, window.View.Result.Formats["MP4"]);
                Assert.Equal(16, window.View.Result.Formats["JPG"]);
                // A search that only other formats would answer says so, with a button that shows them.
                window.SearchForChecks("고양이 002");
                Assert.True(Pump(() => window.View.State == PageState.OnlyOtherFormats && window.Message.IsVisible));
                Click(All<Button>(window.Message).Single(b => b.IsVisible));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 1 && window.View.Query.Formats == null));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Back_forward_and_up_go_where_File_Explorer_would_and_a_page_comes_back_as_it_was_left() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                var (tree, back, forward, up) = (window.TopButtons[0], window.TopButtons[1], window.TopButtons[2], window.TopButtons[3]);
                Assert.False(back.IsEnabled);
                Assert.False(forward.IsEnabled);
                Assert.True(up.IsEnabled);

                window.SearchForChecks("강아지");
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6));
                window.Go(Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Spring && window.Tiles.Tiles.Count == 6 && window.View.Query.Search == ""));
                Assert.False(window.SearchBox.IsVisible);   // a new page starts without the search
                Assert.True(back.IsEnabled);

                Key(window, Avalonia.Input.Key.Left, RawInputModifiers.Alt);
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Dogs && window.Tiles.Tiles.Count == 6));
                Assert.Equal("강아지", window.View.Query.Search);   // as it was left
                Assert.True(window.SearchBox.IsVisible);
                Assert.Equal("강아지", window.SearchBox.Text);
                Assert.True(forward.IsEnabled);

                Key(window, Avalonia.Input.Key.Right, RawInputModifiers.Alt);
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Spring));
                Key(window, Avalonia.Input.Key.Up, RawInputModifiers.Alt);
                Assert.True(Pump(() => window.View.Place.Path == MadeUpWorld.Dogs && window.Tiles.Tiles.Count == 48));
                Assert.False(forward.IsEnabled);   // going somewhere new forgets what was ahead

                // Up from a drive is This PC, and there is nothing above that.
                window.Go(Place.Folder(@"Q:\"));
                Assert.True(Pump(() => window.Pane.Shown.Count == 1));
                Click(up);
                Assert.True(Pump(() => window.View.Place.Kind == PlaceKind.ThisPc));
                Assert.False(up.IsEnabled);
                Assert.Equal([@"Q:\"], window.Pane.Shown);
                // A drive is written as File Explorer writes it, once its name is known.
                Assert.Equal("Q:", window.Pane.NameOf(@"Q:\"));
                world.Catalog.AfterFirstScreen().GetAwaiter().GetResult();
                Assert.True(Pump(() => window.Pane.NameOf(@"Q:\") == "made up (Q:)"));
                Assert.Equal("", window.CountText.Text);   // drives are not counted as files

                // Ctrl+T folds the folder tree away and brings it back.
                Assert.True(window.Tree.IsVisible);
                Key(window, Avalonia.Input.Key.T, RawInputModifiers.Control);
                Assert.False(window.Tree.IsVisible);
                Assert.Equal("0", AppState.Settings.Ui("treeOpen"));
                Click(tree);
                Assert.True(window.Tree.IsVisible);

                // The page that was on screen is where the program starts next time.
                Assert.Equal(Place.ThisPc.ToStored(), AppState.Settings.Ui("lastPlace"));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_folder_not_in_GanJik_is_offered_once_and_adding_it_remembers_everything_under_it() {
        var world = await MadeUpWorld.Make();
        try {
            long shelfId = 0;
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                Assert.False(window.View.IsKept);
                // The corner card offers it; nothing is added without the click.
                Assert.True(Pump(() => window.Notices.Showing != null));
                Assert.Equal(FolderTexts.AddHint.Now, window.Notices.Showing!.Title);
                Assert.Empty(world.Catalog.Model.Shelf);
                Click((Button)window.Notices.Buttons.Children[0]);
                Assert.True(Pump(() => world.Catalog.Model.Shelf.Length == 1 && window.View.IsKept && world.Catalog.Jobs.Summary().Open == 0));
                shelfId = world.Catalog.Model.Shelf[0].Id;
                Assert.True(Pump(() => window.Notices.Showing?.Title == FolderTexts.Added.Format("강아지 사진")));
                // Everything under it was read once, behind.
                Assert.True(Pump(() => world.Catalog.Listings.Find(MadeUpWorld.Spring) != null && world.Catalog.Listings.Find(MadeUpWorld.Dogs + @"\움짤 모음") != null));

                // The tree has it under GanJik's own heading.
                Assert.Contains(window.Tree.Rows, r => r.Shelf?.Id == shelfId && r.Label == "강아지 사진");

                // The collections gather it: everything is the folder with all that is under it.
                window.Go(Place.Everything);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48 + 18));
                Assert.Equal(PlaceTexts.Everything.Now, window.Title);
                Assert.Contains("on", window.CollectionButtons[0].Classes);
                window.Go(Place.Uncovered);
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66 && window.RangeButton.IsVisible));
                Assert.All(window.FilterButtons, b => Assert.False(b.IsVisible));   // the collection is its own filter
                Assert.StartsWith(FolderTexts.RangeAdded.Now, (string)window.RangeButton.Content!);
                window.Go(Place.Covered);
                Assert.True(Pump(() => window.View.State == PageState.Empty && window.Message.IsVisible));   // covers come in step 4
                // Leaving a cover collection brings back the person's own All / Cover O / Cover X.
                window.Go(Place.Scope(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 66));
                Assert.Equal(CoverFilter.All, window.View.Query.Filter);
                Click(window.FilterButtons[2]);
                Assert.Equal(CoverFilter.Uncovered, window.View.Query.Filter);
                window.Go(Place.Covered);
                Assert.True(Pump(() => window.View.Query.Filter == CoverFilter.Covered));
                window.Go(Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                Assert.Equal(CoverFilter.Uncovered, window.View.Query.Filter);   // as the person left it
                Click(window.FilterButtons[0]);

                // Coming back to the folder does not offer it again, and neither does a second window.
                window.Notices.Close(0);
                window.Go(Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6 && window.View.IsKept));
                Rest(80);
                Assert.NotEqual(FolderTexts.AddHint.Now, window.Notices.Showing?.Title);
                window.Close();
            });
            // What was written down: the folder, its three folders, and their files.
            var remembered = await world.Cache.LoadFolders();
            Assert.Equal(4, remembered.Count);
            Assert.Equal(48 + 18, remembered.Sum(f => f.Rows.Count(r => r.Kind is (int)MediaKind.Photo or (int)MediaKind.Video or (int)MediaKind.Animation)));
            Assert.All(remembered, f => Assert.Equal(shelfId, f.ShelfFolderId));

            app.Run(() => {
                // A folder that was not added is offered; one that was offered before is not offered again.
                var other = Open(world, Usual, Place.Folder(MadeUpWorld.OnlyFolders));
                Assert.True(Pump(() => other.Pane.Shown.Count == 5));
                Rest(80);
                Assert.Null(other.Notices.Showing);   // a folder with no photos of its own is not offered
                // Taken out again: the collections are empty and say what to do.
                world.Catalog.RemoveFolder(shelfId);
                Assert.True(Pump(() => world.Catalog.Model.Shelf.IsEmpty));
                other.Go(Place.Everything);
                Assert.True(Pump(() => other.View.State == PageState.NoFoldersAdded));
                other.Close();
            });
            Assert.Empty(await world.Cache.LoadFolders());
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Clicks_and_keys_choose_tiles_the_way_File_Explorer_does() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48 && window.Tiles.LayoutIsCurrent));
                window.CaptureRenderedFrame();
                var grid = window.Tiles;
                var layout = grid.Layout;
                int first = layout.Placements[0].Tile, third = layout.Placements[2].Tile, fifth = layout.Placements[4].Tile;

                ClickTile(window, first);
                Assert.Equal([grid.Tiles[first]], grid.Selected);
                ClickTile(window, third, RawInputModifiers.Control);
                Assert.Equal(2, grid.SelectedCount);
                Assert.Equal(FolderTexts.SelectedCount.Format(2), window.CountText.Text);
                ClickTile(window, fifth, RawInputModifiers.Shift);
                // (from the last one clicked to this one, in the order on screen)
                Assert.True(grid.SelectedCount == 3, $"{grid.SelectedCount} chosen: {string.Join(", ", grid.Selected.Select(t => t.Name))}; on screen first: {string.Join(", ", Enumerable.Range(0, Math.Min(6, grid.Layout.Count)).Select(i => grid.Tiles[grid.Layout.Placements[i].Tile].Name))}; the same layout {ReferenceEquals(layout, grid.Layout)}");
                ClickTile(window, first);
                Assert.Equal(1, grid.SelectedCount);
                ClickTile(window, fifth, RawInputModifiers.Shift);
                Assert.Equal(5, grid.SelectedCount);

                Key(window, Avalonia.Input.Key.A, RawInputModifiers.Control);
                Assert.Equal(48, grid.SelectedCount);
                Key(window, Avalonia.Input.Key.Escape);
                Assert.Equal(0, grid.SelectedCount);
                Assert.Equal(FolderTexts.Count.Format(48), window.CountText.Text);

                // The arrow keys move through the tiles; End goes to the last and brings it into view.
                Key(window, Avalonia.Input.Key.Home);
                Assert.Equal(grid.Tiles[layout.FirstTile], grid.Focused);
                Key(window, Avalonia.Input.Key.Right);
                Assert.Equal(grid.Tiles[layout.Beside(layout.FirstTile, 1)], grid.Focused);
                Key(window, Avalonia.Input.Key.End);
                Assert.Equal(grid.Tiles[layout.LastTile], grid.Focused);
                Assert.True(grid.Offset > 0);
                Key(window, Avalonia.Input.Key.Home);
                Assert.Equal(0, grid.Offset);

                // [Select]: a click chooses or lets go, and Esc leaves it.
                grid.ClearSelection();
                Click(window.SelectButton);
                Assert.True(grid.PickMode);
                ClickTile(window, first);
                ClickTile(window, third);
                Assert.Equal(2, grid.SelectedCount);
                ClickTile(window, first);
                Assert.Equal(1, grid.SelectedCount);
                Key(window, Avalonia.Input.Key.Escape);
                Assert.False(grid.PickMode);

                // A double click opens the file in the large view: it is handed the folder's files, each original
                // once, and which of them was clicked.
                IReadOnlyList<AlbumPlayer.Media.Mpv.ViewerItem>? handed = null;
                int handedAt = -1;
                var opener = FolderWindow.Opener;
                FolderWindow.Opener = (_, items, index, _) => { handed = items; handedAt = index; };
                try {
                    var at = TilePoint(window, third);
                    window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
                    window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                } finally { FolderWindow.Opener = opener; }
                Assert.NotNull(handed);
                Assert.Equal(grid.Tiles[third].Path, handed![handedAt].Path);
                Assert.Equal(handed.Count, handed.Select(i => i.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.Equal(grid.Tiles.Select(t => t.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), handed.Count);

                // The right button on a tile that is not chosen chooses it alone and asks for its menu.
                Tile? menuFor = null;
                int menus = 0;
                grid.MenuAsked += (tile, _) => { menuFor = tile; menus++; };
                ClickTile(window, fifth, button: MouseButton.Right);
                Assert.True(menus == 1 && ReferenceEquals(menuFor, grid.Tiles[fifth]), $"menus asked: {menus}, for {menuFor?.Name ?? "nothing"}; chosen: {string.Join(", ", grid.Selected.Select(t => t.Name))}");
                Assert.Equal([grid.Tiles[fifth]], grid.Selected);
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_no_cover_page_opened_first_keeps_its_words_as_full_as_the_window_allows() {
        var world = await MadeUpWorld.Make();
        try {
            await world.Catalog.AddFolder(MadeUpWorld.Dogs);
            app.Run(() => {
                Pump(() => world.Catalog.Jobs.Summary().Open == 0);
                world.Catalog.Jobs.ClearFinished();
                var found = new List<string>();
                foreach (var shape in new[] { new Shape(560, 663, 125, true, true), new Shape(560, 663, 100, true, true), new Shape(1138, 663, 200, false, true), Usual }) {
                    var window = Open(world, shape, Place.Uncovered, SettingsSnapshot.Empty.With(AppSettings.UncoveredRange, AppSettings.UncoveredAdded));
                    Assert.True(Pump(() => window.Tiles.Tiles.Count == 66 && window.RangeButton.IsVisible));
                    Rest(60);
                    Inspect(window, shape, found, "no cover yet, opened first");
                    if (found.Count > 0) found.Add($"   level {window.RowsLevel}, row {window.BottomRow.Bounds.Width:F0}, says \"{window.RangeButton.Content}\"; " +
                        string.Join("  ", Enumerable.Range(0, 6).Select(l => l + ": " + window.LevelWidths(l))));
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
                Assert.True(found.Count == 0, string.Join("\n", found));
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task What_changed_while_it_was_hidden_is_whole_when_it_shows_again() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                var found = new List<string>();

                // The folders area: hidden on a page without folders, where its count changes; then a page with many.
                var many = MadeUpWorld.Listing(MadeUpWorld.Root + @"\많은 폴더", 0, Enumerable.Range(1, 1234).Select(i => "폴더 " + i).ToArray());
                world.Put(many);
                window.Go(Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 6 && !window.Pane.IsVisible));
                Rest(40);
                window.Go(Place.Folder(many.Path));
                Assert.True(Pump(() => window.Pane.Shown.Count == 1234));
                Inspect(window, Usual, found, "many folders after a page without any");

                // The notice card: the same notice again after it went away has its drawing and its words.
                long id = window.Notices.Show(new Notice("다 됐어요", "설명 한 줄", NoticeKind.Done));
                Dispatcher.UIThread.RunJobs();
                var first = InWindow(window.Notices.Card, window);
                window.Notices.Close(id);
                window.Notices.FinishHidingForChecks();   // no clock runs here: the fade is over at once
                Assert.False(window.Notices.Card.IsVisible);
                Rest(40);
                window.Notices.Show(new Notice("다 됐어요", "설명 한 줄", NoticeKind.Done));
                Dispatcher.UIThread.RunJobs();
                var again = InWindow(window.Notices.Card, window);
                Assert.Equal(first.Width, again.Width, 0.5);
                Assert.Equal(first.Height, again.Height, 0.5);
                foreach (var part in window.Notices.Card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Avalonia.Controls.Shapes.Path))
                    if (part.Bounds.Width < 1 || part.Bounds.Height < 1) found.Add("notice card: a part has no size the second time: " + part.GetType().Name);

                // The search box: a search put back by Back while the box was folded away.
                window.Go(Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                window.SearchForChecks("강아지 사진 가운데 아주 긴 검색어를 넣어 봤어요");
                Assert.True(Pump(() => !window.View.Busy));
                window.Go(Place.Folder(MadeUpWorld.Spring));
                Assert.True(Pump(() => !window.SearchBox.IsVisible && window.Tiles.Tiles.Count == 6));
                Rest(40);
                Key(window, Avalonia.Input.Key.Left, RawInputModifiers.Alt);
                Assert.True(Pump(() => window.SearchBox.IsVisible && window.SearchBox.Text!.StartsWith("강아지 사진")));
                Inspect(window, Usual, found, "a search that came back");
                var presenter = window.SearchBox.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().First();
                if (presenter.Bounds.Width < 150) found.Add($"search box: its words have only {presenter.Bounds.Width:F0} of room after coming back");

                // The folder tree: folded away while the window goes elsewhere, then shown.
                Key(window, Avalonia.Input.Key.T, RawInputModifiers.Control);
                window.Go(Place.Everything);
                Assert.True(Pump(() => window.View.Place.Kind == PlaceKind.Everything));
                Rest(40);
                Key(window, Avalonia.Input.Key.T, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                var chosen = window.Tree.List.SelectedItem as TreeRow;
                Assert.Equal(Place.Everything, chosen?.Place);
                var rowsShown = window.Tree.List.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible).ToList();
                Assert.True(rowsShown.Count >= 5, rowsShown.Count + " rows in the tree");
                foreach (var row in rowsShown) if (row.Bounds.Height < 10 || row.Bounds.Width < 60) found.Add("folder tree: a row has no size after the tree came back");

                Assert.True(found.Count == 0, string.Join("\n", found));
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Cover_size_shape_and_names_change_the_grid_at_once() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                Assert.True(Pump(() => window.Tiles.Tiles.Count == 48 && window.Tiles.LayoutIsCurrent));
                var grid = window.Tiles;
                Assert.Equal(GridRules.DefaultTile, grid.TileSize);
                int usual = grid.Columns;
                grid.TileSize = GridRules.NamedSizes[0];
                Assert.True(grid.Columns > usual);
                grid.TileSize = GridRules.NamedSizes[3];
                Assert.True(grid.Columns < usual);
                grid.TileSize = 9999;
                Assert.Equal(GridRules.LargestTile, grid.TileSize);
                grid.TileSize = GridRules.DefaultTile;

                // Wide pictures take two or three cells; with that turned off every tile is one cell.
                Assert.Contains(grid.Layout.Placements.ToArray(), p => p.Span > 1);
                AppState.Change(AppSettings.WideTiles, "0");
                Dispatcher.UIThread.RunJobs();
                Assert.All(grid.Layout.Placements.ToArray(), p => Assert.Equal(1, p.Span));
                AppState.Change(AppSettings.WideTiles, "1");

                // Names under the tiles make the rows taller by their lines.
                double bare = grid.Layout.RowHeight(0);
                AppState.Change(AppSettings.TileNames, AppSettings.NamesOne);
                Dispatcher.UIThread.RunJobs();
                double one = grid.Layout.RowHeight(0);
                AppState.Change(AppSettings.TileNames, AppSettings.NamesTwo);
                Dispatcher.UIThread.RunJobs();
                double two = grid.Layout.RowHeight(0);
                Assert.True(one > bare && two > one, $"{bare} {one} {two}");
                Assert.NotNull(window.CaptureRenderedFrame());

                // The cell's shape.
                double tall = grid.Layout.PictureHeight;
                AppState.Change(AppSettings.TileShape, AppSettings.Shape11);
                Dispatcher.UIThread.RunJobs();
                Assert.True(grid.Layout.PictureHeight < tall);

                // The folders area goes below the tiles when asked.
                Assert.True(InWindow(window.Pane, window).Bottom <= InWindow(grid, window).Top + 0.5);
                AppState.Change(AppSettings.FoldersBelow, "1");
                Dispatcher.UIThread.RunJobs();
                Assert.True(InWindow(window.Pane, window).Top >= InWindow(grid, window).Bottom - 0.5);
                window.Close();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_details_window_and_the_folder_picker_fit_and_work() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var problems = new List<string>();
                foreach (var shape in new[] { Usual, new Shape(1138, 663, 200, true, true), new Shape(560, 663, 70, false, false), new Shape(1280, 672, 150, false, true) }) {
                    var window = Open(world, shape, Place.Folder(MadeUpWorld.Dogs));
                    Assert.True(Pump(() => window.Tiles.Tiles.Count == 48));
                    var tile = window.Tiles.Tiles.First(t => t.IsVideo);
                    var details = DetailsWindow.Open(window, world.Catalog, tile);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(MadeUpWorld.Dogs, details.ValueOf(FolderTexts.Location));
                    // The window is as tall as its rows, no taller.
                    var lastButton = InWindow(All<Button>((Visual)details.Body!).Last(), details);
                    if (details.ClientSize.Height - lastButton.Bottom > 40 * shape.Percent / 100.0)
                        problems.Add($"{shape} [details]: {details.ClientSize.Height - lastButton.Bottom:F0} of empty room under its last button");
                    Assert.Equal("MP4", details.ValueOf(FolderTexts.FileType));
                    // The file itself is asked behind; it is not there, and the window says so instead of waiting.
                    Assert.True(Pump(() => details.ValueOf(FolderTexts.Resolution) == FolderTexts.OriginalGone.Now));
                    Words(details, shape, problems, "details");
                    details.Close();

                    string? chosen = null;
                    FolderPickerWindow.Choose(window, MadeUpWorld.Root, path => chosen = path);
                    Dispatcher.UIThread.RunJobs();
                    var picker = window.OwnedWindows.OfType<FolderPickerWindow>().Single();
                    Assert.True(Pump(() => picker.Pane.Shown.Count == 3));
                    Words(picker, shape, problems, "picker");
                    var choose = InWindow(picker.ChooseButton, picker);
                    if (choose.Right > picker.ClientSize.Width + 0.5 || choose.Bottom > picker.ClientSize.Height + 0.5) problems.Add(shape + ": the picker's button is outside its window");
                    Click(picker.ChooseButton);
                    Assert.Equal(MadeUpWorld.Root, chosen);
                    Assert.Empty(window.OwnedWindows.OfType<FolderPickerWindow>());
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
                Assert.True(problems.Count == 0, string.Join("\n", problems));
            });
        } finally { await world.Close(app); }
    }

    static void Words(AppWindow window, Shape shape, List<string> found, string which) {
        Dispatcher.UIThread.RunJobs();
        // (The address bar keeps the parts it leaves out off to the side with no width: those are not on screen.)
        bool Away(Control control) => control.GetVisualAncestors().OfType<Button>().FirstOrDefault() is { } button && button.Bounds.Width < 1 && button.GetVisualAncestors().OfType<AddressBar>().Any();
        foreach (var text in All<TextBlock>((Visual)window.Body!)) {
            if (string.IsNullOrEmpty(text.Text) || !text.IsEffectivelyVisible || Away(text)) continue;
            if (text.TextLayout.TextLines.Count > 0 && text.Bounds.Height + 0.5 < text.TextLayout.Height) found.Add($"{shape} [{which}]: text cut in height: \"{Short(text.Text)}\"");
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 1)
                found.Add($"{shape} [{which}]: text cut in width: \"{Short(text.Text)}\"");
            var box = InWindow(text, window);
            if (box.Right > window.ClientSize.Width + 0.5 || box.Left < -0.5) found.Add($"{shape} [{which}]: text outside the window: \"{Short(text.Text)}\"");
        }
        foreach (var button in All<Button>((Visual)window.Body!).Where(b => b.IsEffectivelyVisible)) {
            // The address bar's own parts are the address bar's business: the last one is shortened with "…" when it must be.
            if (button.GetVisualAncestors().OfType<AddressBar>().Any()) continue;
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
            if (presenter != null && presenter.DesiredSize.Width > button.Bounds.Width + 0.5) found.Add($"{shape} [{which}]: button too narrow: {button.Content}");
        }
    }

    [Fact]
    public async Task A_new_window_opens_on_the_same_page_and_closing_the_last_one_is_told() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                FolderWindows.ResetForChecks();
                int allClosed = 0;
                void Count() => allClosed++;
                FolderWindows.AllClosed += Count;
                try {
                    var first = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                    FolderWindows.Track(first);
                    Assert.True(Pump(() => first.Tiles.Tiles.Count == 48));
                    first.Tiles.TileSize = 200;
                    Key(first, Avalonia.Input.Key.N, RawInputModifiers.Control);
                    Assert.Equal(2, FolderWindows.Open_.Count);
                    var second = FolderWindows.Open_[1];
                    Assert.Equal(first.View.Place, second.View.Place);
                    Assert.Equal(200, second.Tiles.TileSize);   // the new window starts with this one's cover size
                    Assert.True(Pump(() => second.Tiles.Tiles.Count == 48));
                    // Each window goes its own way from there.
                    second.Go(Place.Folder(MadeUpWorld.Spring));
                    Assert.True(Pump(() => second.Tiles.Tiles.Count == 6));
                    Assert.Equal(48, first.Tiles.Tiles.Count);
                    first.Close();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(0, allClosed);
                    second.Close();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(1, allClosed);
                } finally { FolderWindows.AllClosed -= Count; }
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task Closed_folder_windows_are_let_go() {
        var world = await MadeUpWorld.Make();
        try {
            var held = new List<WeakReference>();
            void OpenAndClose(int times) => app.Run(() => {
                for (int i = 0; i < times; i++) {
                    var window = Open(world, Usual, Place.Folder(MadeUpWorld.Dogs));
                    Pump(() => window.Tiles.Tiles.Count == 48);
                    window.CaptureRenderedFrame();
                    held.Add(new WeakReference(window.View));
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            });
            void Clean() {
                for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); app.Run(() => Dispatcher.UIThread.RunJobs()); }
            }
            OpenAndClose(3);
            Clean();
            int afterThree = app.Run(() => Tx.Followed);
            OpenAndClose(6);
            Clean();
            int afterNine = app.Run(() => Tx.Followed);
            Assert.True(afterNine <= afterThree + 120, $"followed texts grew from {afterThree} to {afterNine}");
            // The catalog outlives every window: a closed window's page must not stay hooked to it. (The toolkit
            // may keep the very last window around.)
            int alive = held.Count(w => w.IsAlive);
            Assert.True(alive <= 2, alive + " of 9 closed windows' pages are still held");
        } finally { await world.Close(app); }
    }
}
