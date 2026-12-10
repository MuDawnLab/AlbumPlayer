using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.UiTests;

/// <summary>
/// Step 4's windows laid out without a screen: the cover window (new cover, changing one), the tags window (for
/// some files, and the list to rename and delete), and the column of covers of the large view; at the window
/// sizes the person has, at every text size, in both languages. Nothing may be cut or lie on something else.
/// </summary>
[Collection("headless")]
public class CoverUiTests(HeadlessFixture app) {
    static readonly (int W, int H)[] Sizes = [(1280, 672), (1138, 663), (960, 672), (700, 663), (560, 663)];
    internal static readonly int[] Percents = [70, 100, 125, 150, 200];

    internal static void Use(int percent, bool korean, MadeUpWorld world) {
        AppState.UseForChecks(SettingsSnapshot.Empty
            .With(AppSettings.Theme, AppSettings.ThemeLight)
            .With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.UiScale, percent));
        AppState.UseForChecks(world.Catalog);
    }

    internal static bool Pump(Func<bool> done, int ms = 8000) {
        var clock = Stopwatch.StartNew();
        while (true) {
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
            if (clock.ElapsedMilliseconds > ms) return false;
            Thread.Sleep(3);
        }
    }

    static Rect In(Visual visual, Visual window) =>
        new(visual.TranslatePoint(new Point(0, 0), window) ?? default, visual.TranslatePoint(new Point(visual.Bounds.Width, visual.Bounds.Height), window) ?? default);

    // The part of something that shows: what is scrolled out of the list it is in does not count.
    static Rect? Shown(Visual visual, Visual window) {
        var rect = In(visual, window);
        for (Visual? at = visual.GetVisualParent(); at != null && !ReferenceEquals(at, window); at = at.GetVisualParent())
            if (at is ScrollViewer scroll) {
                rect = rect.Intersect(In(scroll, window));
                if (rect.Width < 1 || rect.Height < 1) return null;
            }
        return rect;
    }

    // Every button shows all of its words inside what holds it, no two lie on each other, and no scroll bar lies on one.
    internal static void NothingCut(Visual root, Size inside, string where, List<string> found) {
        void Bad(string what) => found.Add(where + ": " + what);
        var buttons = root.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && (b.Classes.Contains("plain") || b.Classes.Contains("flat"))).ToList();
        if (buttons.Count == 0) Bad("no buttons at all");
        var bars = root.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .Where(s => s.IsEffectivelyVisible && s.Orientation == Avalonia.Layout.Orientation.Vertical && s.Bounds.Height > 0).Select(s => In(s, root)).ToList();
        var places = new List<(string Name, Rect Rect)>();
        foreach (var button in buttons) {
            if (Shown(button, root) is not { } rect) continue;
            string name = (button.Tag as string) ?? button.Content?.ToString() ?? "?";
            if (button.Bounds.Width + 0.5 < button.DesiredSize.Width - button.Margin.Left - button.Margin.Right) Bad($"\"{name}\" is narrower than its words ({button.Bounds.Width:F1} of {button.DesiredSize.Width:F1})");
            if (rect.Left < -0.5 || rect.Right > inside.Width + 0.5) Bad($"\"{name}\" reaches out sideways ({rect.Left:F0}..{rect.Right:F0} in {inside.Width:F0})");
            foreach (var block in button.GetVisualDescendants().OfType<TextBlock>())
                if (block.Bounds.Width + 0.5 < block.DesiredSize.Width) Bad($"the words of \"{name}\" are cut ({block.Text})");
            foreach (var bar in bars) if (rect.Intersect(bar) is { Width: > 0.5, Height: > 0.5 }) Bad($"a scroll bar lies on \"{name}\"");
            places.Add((name, rect));
        }
        foreach (var box in root.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible)) {
            if (Shown(box, root) is not { } rect) continue;
            if (rect.Left < -0.5 || rect.Right > inside.Width + 0.5) Bad($"a box to type in reaches out sideways ({rect.Left:F0}..{rect.Right:F0} in {inside.Width:F0})");
            foreach (var bar in bars) if (rect.Intersect(bar) is { Width: > 0.5, Height: > 0.5 }) Bad("a scroll bar lies on a box to type in");
            places.Add(("a box", rect));
        }
        for (int i = 0; i < places.Count; i++)
            for (int j = i + 1; j < places.Count; j++)
                if (places[i].Rect.Intersect(places[j].Rect) is { Width: > 0.5, Height: > 0.5 }) Bad($"\"{places[i].Name}\" and \"{places[j].Name}\" lie on each other");
    }

    [Fact]
    public async Task The_tags_window_shows_every_tag_and_button_whole() {
        var world = await MadeUpWorld.Make();
        try {
            var tiles = TileComposer.Compose([world.Disk[MadeUpWorld.Dogs]], world.Catalog.Model).Take(3).ToList();
            string[] names = ["강아지", "자는 중", "a very long tag name that someone typed in all at once", "2024 여름 휴가 제주도", "meme", "😀 웃긴 것", "x"];
            foreach (string name in names) await world.Catalog.SetTag(name.Length % 2 == 0 ? tiles : tiles.Take(1).ToList(), name, true);
            Assert.Equal(names.Length, world.Catalog.Model.Tags.All.Count);
            var problems = app.Run(() => {
                var found = new List<string>();
                foreach (int percent in Percents)
                    foreach (bool korean in new[] { true, false }) {
                        Use(percent, korean, world);
                        var owner = new Window { Width = 800, Height = 600 };
                        owner.Show();
                        world.Windows.Add(owner);
                        foreach (bool manage in new[] { false, true }) {
                            var window = manage ? TagWindow.Manage(owner, world.Catalog) : TagWindow.Open(owner, world.Catalog, tiles);
                            Dispatcher.UIThread.RunJobs();
                            string where = $"tags window {(manage ? "(every tag)" : "(for three files)")} text {percent}% {(korean ? "ko" : "en")}";
                            NothingCut(window, window.ClientSize, where, found);
                            if (window.ClientSize.Height > 640 * percent / 100.0 + 1) found.Add(where + $": the window is {window.ClientSize.Height:F0} tall");
                            if (!manage) {
                                if (window.ChipsForChecks.Children.Count != names.Length) found.Add(where + $": {window.ChipsForChecks.Children.Count} tags shown");
                                // A tag all of them carry is filled in; one only some carry says so.
                                int all = window.ChipsForChecks.Children.OfType<Button>().Count(b => b.Classes.Contains("chosen"));
                                int some = window.ChipsForChecks.Children.OfType<Button>().Count(b => (b.Content as string ?? "").StartsWith("– ", StringComparison.Ordinal));
                                if (all == 0 || some == 0 || all + some != names.Length) found.Add(where + $": {all} tags on all and {some} on some of {names.Length}");
                            } else if (window.RowsForChecks.Children.Count != names.Length) found.Add(where + $": {window.RowsForChecks.Children.Count} rows");
                            window.Close();
                            Dispatcher.UIThread.RunJobs();
                        }
                        owner.Close();
                        world.Windows.Remove(owner);
                        Dispatcher.UIThread.RunJobs();
                    }
                return found;
            });
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_tagged_original_on_a_drive_that_is_away_is_never_shown_under_another_drives_letter() {
        var world = await MadeUpWorld.Make();
        try {
            var here = new VolumeRecord { Id = 1, Serial = 0x51515151, TotalBytes = 500_000_000_000, FileSystem = "NTFS", LastLetter = "Q" };
            var away = new VolumeRecord { Id = 2, Serial = 77, TotalBytes = 64_000_000_000, FileSystem = "exFAT", LastLetter = "Q" };       // was Q: once; another disk is Q: now
            var free = new VolumeRecord { Id = 3, Serial = 88, TotalBytes = 32_000_000_000, FileSystem = "exFAT", LastLetter = "Z" };       // was Z:; nothing is Z: now
            var table = new VolumeTable([here, away, free], [world.Drive]);
            ItemRecord[] items = [
                new() { Id = 1, Place = new StoredPath(1, @"\made up\a.jpg") },
                new() { Id = 2, Place = new StoredPath(2, @"\made up\a.jpg") },
                new() { Id = 3, Place = new StoredPath(3, @"\trip\b.jpg") },
            ];
            var model = new LibraryModel(table, [], items, [new CoverRecord { Id = 9, ItemId = 2, Width = 10, Height = 10, TrashedUtc = 5 }], new TagTable(["x"], [(1, "x"), (2, "x"), (3, "x")]));
            var paths = world.Catalog.TaggedTiles(model, ["x"]).Select(t => t.Path).ToList();
            Assert.Equal([@"Q:\made up\a.jpg", @"?:\made up\a.jpg", @"Z:\trip\b.jpg"], paths);
            Assert.Equal(@"?:\made up\a.jpg", world.Catalog.BinTiles(model).Single().Path);
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_column_of_covers_beside_the_large_view_is_whole_and_goes_away_without_covers() {
        var world = await MadeUpWorld.Make();
        try {
            var problems = app.Run(() => {
                var found = new List<string>();
                var covers = new[] {
                    new CoverRecord { Id = 1, ItemId = 1, Width = 1600, Height = 900, SceneMs = 61000 },
                    new CoverRecord { Id = 2, ItemId = 1, Width = 900, Height = 1600, SceneMs = 3723000 },
                    new CoverRecord { Id = 3, ItemId = 1, Width = 1200, Height = 1200, OutsidePicture = "outside.png" },
                };
                foreach (int percent in Percents)
                    foreach (bool korean in new[] { true, false }) {
                        Use(percent, korean, world);
                        ViewerItem[] items = [new(MadeUpWorld.Dogs + @"\산책 005.mp4", "산책 005.mp4", MediaKind.Video, 12_000_000)];
                        var window = new ViewerWindow(world.Catalog, items, 0);
                        world.Windows.Add(window);
                        window.Show();
                        Dispatcher.UIThread.RunJobs();
                        var strip = window.StripForChecks;
                        string where = $"cover column text {percent}% {(korean ? "ko" : "en")}";
                        if (strip.IsVisible) found.Add(where + ": shown for a file without covers");
                        foreach (bool coverView in new[] { false, true }) {
                            strip.Show(covers, 2, coverView, _ => "");
                            Dispatcher.UIThread.RunJobs();
                            if (!strip.IsVisible || strip.CountForChecks != 3) found.Add(where + ": not shown with three covers");
                            if (Math.Abs(strip.Bounds.Width - CoverStrip.StripWidth) > 0.5) found.Add(where + $": {strip.Bounds.Width:F0} wide");
                            NothingCut(strip, strip.Bounds.Size, where + (coverView ? " (showing a cover)" : " (showing the original)"), found);
                        }
                        strip.Show([], 0, false, _ => "");
                        Dispatcher.UIThread.RunJobs();
                        if (strip.IsVisible) found.Add(where + ": still shown when the covers are gone");
                        window.Close();
                        world.Windows.Remove(window);
                        Dispatcher.UIThread.RunJobs();
                    }
                return found;
            });
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
        } finally { await world.Close(app); }
    }
}
