using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>The folder tree with five made-up drives (one unplugged) and a long list of folders, to look at. No drive of
/// this PC is looked at.</summary>
public static class TreeCheck {
    const long GB = 1L << 30;
    static MountedVolume Drive(string letter, uint serial, string label, double total, double free) => new() {
        Letter = letter, Serial = serial, TotalBytes = (long)(total * GB), FreeBytes = (long)(free * GB), FileSystem = "NTFS", Label = label, Kind = DriveKind.Fixed };

    public static async Task Run() {
        Say("== the folder tree with made-up drives ==");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "tree-" + Guid.NewGuid().ToString("N")[..8]);
        SettingsSnapshot Start(bool korean, int percent = 100) => SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.UiScale, percent)
            .With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
        AppState.UseForChecks(Start(true));
        var plugged = new List<MountedVolume> {
            Drive("Q", 1, "ADATA SLIM", 931.5, 51.85), Drive("R", 2, "WD 5TB 백업 영상 모음 하드", 4657, 163), Drive("S", 3, "T7", 1863, 812), Drive("T", 4, "여행", 465.7, 60.2), Drive("U", 5, "", 931.5, 400) };
        string Sign() => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        var opened = await MadeUp.Open(root, before: c => {
            MadeUp.NoDrives(c);
            c.ReadSpace = _ => null;
            c.ScanRootsForChecks = () => [];
            c.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
            c.DriveSignature = Sign;
            c.ReadDrives = answered => { foreach (var d in plugged) answered(d); return Task.CompletedTask; };
            c.ReadDrive = l => plugged.FirstOrDefault(d => d.Letter == l);
            c.ReadFolder = (path, _, _) => MadeUp.BigListing(path, 0);
        });
        var catalog = opened.Catalog;
        try {
            foreach (string f in new[] { @"Q:\강아지 사진", @"Q:\강아지 사진\2024 봄", @"Q:\여행", @"R:\영상", @"S:\고양이", @"S:\움짤 모음", @"T:\2023", @"T:\2024", @"U:\산책" }) await catalog.AddFolder(f);
            await catalog.AddFolder(@"R:\여행");
            await catalog.AddFolder(@"T:\여행");
            string was = Sign();
            plugged.RemoveAll(d => d.Letter == "T");
            await catalog.CheckChangedForChecks(was, Sign());
            async Task<FolderWindow> Show(int w, int h) {
                var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Everything);
                Place(window, w, h);
                window.Show();
                await Settle(window, 400);
                return window;
            }
            TreeRow Row(FolderWindow w, string key) => w.Tree.Rows.First(r => r.Key == key);
            var search = await Show(960, 663);
            search.View.SetQuery(search.View.Query with { Scope = SearchScope.AddedAll });
            // Replace the pending search before it can publish its page.
            search.SearchForChecks("no-such-folder");
            search.SearchForChecks("여행");
            await MadeUp.Until(() => !search.View.Busy && search.View.FoundFolders.Count >= 3, 5000);
            await Settle(search);
            var matches = search.View.FoundFolders.Where(f => f.Name == "여행").ToArray();
            Check(matches.Length == 3 && matches.Select(f => f.DriveKey).Distinct().Count() == 3 && matches.Count(f => f.Offline) == 1,
                "three namesakes on separate drives, one unplugged");
            await Snap(search, "albums-06-drives");
            search.Close();
            foreach (bool korean in new[] { true, false })
                foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 672) }) {
                    AppState.UseForChecks(Start(korean));
                    var window = await Show(w, h);
                    string name = $"{(korean ? "ko" : "en")}-{w}";
                    Icon(window);
                    Box(window, name + " open");
                    await Snap(window, "tree-" + name + "-open");
                    window.Tree.ToggleForChecks(Row(window, "app"));
                    foreach (var d in window.Tree.Rows.Where(r => r.DriveHeading).ToList()) window.Tree.ToggleForChecks(Row(window, d.Key));
                    window.Tree.ToggleForChecks(Row(window, window.Tree.Rows.First(r => r.DriveHeading).Key));
                    window.Tree.ToggleForChecks(Row(window, "pc"));
                    await Settle(window, 200);
                    Check(Row(window, "app").Unfolded == false && window.Tree.Rows.Any(r => r.Shelf != null), name + ": the heading folded, a drive open");
                    Box(window, name + " short");
                    await Snap(window, "tree-" + name + "-folded");
                    window.Tree.AimForChecks(window.Tree.Rows.Last(r => r.DriveHeading), window.Tree.Rows.ToList().FindIndex(r => r.DriveHeading) + 5);
                    await Settle(window, 100);
                    if (w == 960) await Snap(window, "tree-" + name + "-drag");
                    window.Close();
                }
            AppState.UseForChecks(Start(true, 150));
            var big = await Show(960, 672);
            Box(big, "150%");
            await Snap(big, "tree-ko-960-150");
            big.Close();
            // ----- a long tree -----
            AppState.UseForChecks(Start(true));
            for (int i = 1; i <= 300; i++) await catalog.AddFolder($@"R:\모음\폴더 {i:000}");
            var tall = await Show(1280, 672);
            int made = tall.Tree.List.GetVisualDescendants().OfType<ListBoxItem>().Count();
            Check(tall.Tree.Rows.Count > 300 && made < 60, $"a long tree: {tall.Tree.Rows.Count} rows, {made} made");
            await Snap(tall, "tree-long-top");
            var scroll = tall.Tree.List.Scroll!;
            scroll.Offset = new Avalonia.Vector(0, scroll.Extent.Height);
            await Settle(tall, 200);
            Box(tall, "long, at the end");
            await Snap(tall, "tree-long-end");
            var body = tall.Tree.BodyForChecks;
            Check(Math.Abs(tall.AiBoxForChecks.Bounds.Bottom - body.Bounds.Height) < 1, "long: at the end the whole box is in sight");
            // Typing in it while the rows change.
            var text = tall.AiBoxForChecks.GetVisualDescendants().OfType<TextBox>().First();
            tall.ShowAiBox();
            await Settle(tall, 150);
            text.Text = "쓰던 글";
            text.CaretIndex = 2;
            double at = tall.AiBoxForChecks.Bounds.Y;
            string seen = "";
            body.LayoutUpdated += (_, _) => { if (Math.Abs(tall.AiBoxForChecks.Bounds.Y - at) > 1) seen += $" {tall.AiBoxForChecks.Bounds.Y:F0}"; };
            await catalog.AddFolder(@"Q:\바다");
            await Settle(tall, 400);
            Box(tall, "long, a row more");
            Check(text.Text == "쓰던 글" && text.CaretIndex == 2 && text.IsEffectivelyVisible && tall.IsVisible, "what is typed and the cursor stay (box moved to:" + seen + ")");
            scroll.Offset = default;
            await Settle(tall, 150);
            Box(tall, "long, at the top");
            for (double y = scroll.Extent.Height; y > 0; y -= 777) { scroll.Offset = new Avalonia.Vector(0, y); tall.UpdateLayout(); Box(tall, "scrolled"); }
            text.Text = "더";
            foreach (var d in tall.Tree.Rows.Where(r => r.DriveHeading).ToList()) tall.Tree.ToggleForChecks(Row(tall, d.Key));
            await Settle(tall, 200);
            Box(tall, "folded again");
            Check(text.Text == "더", "and after folding, too");
            foreach (int h in new[] { 663, 420, 900 }) { tall.Height = h; await Settle(tall, 150); Box(tall, "height " + h); if (h == 420) await Snap(tall, "tree-low"); }
            tall.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }

    // The drive's drawing and its name have their middles at the same height (as far as whole pixels allow); all rows are equally high.
    static void Icon(FolderWindow window) {
        foreach (var head in window.Tree.List.GetVisualDescendants().OfType<DockPanel>().Where(d => d.Tag is TreeRow { DriveHeading: true })) {
            var drawing = head.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Last();
            var label = head.GetVisualDescendants().OfType<TextBlock>().Last(t => t is not DriveRoom);
            double a = drawing.TranslatePoint(new Avalonia.Point(0, drawing.Bounds.Height / 2), head)!.Value.Y, b = label.TranslatePoint(new Avalonia.Point(0, label.Bounds.Height / 2), head)!.Value.Y;
            if (Math.Abs(a - b) > 1) Fail($"the drawing's middle is at {a:F1}, the name's at {b:F1}");
            // The name is whole first; the room left is whole, or not drawn when it does not fit beside the name.
            var room = head.GetVisualDescendants().OfType<DriveRoom>().FirstOrDefault();
            bool roomShows = room is { Bounds.Width: > 0 };
            if (room == null || roomShows && room.Bounds.Width + room.Margin.Left + room.Margin.Right + 0.5 < room.DesiredSize.Width) Fail("the room left is cut: " + room?.Text);
            if (roomShows && label.TextLayout.TextLines.Any(l => l.HasCollapsed)) Fail("the name is cut beside the room: " + label.Text);
        }
        foreach (var item in window.Tree.List.GetVisualDescendants().OfType<ListBoxItem>()) if (Math.Abs(item.Bounds.Height - 26) > 0.51 / window.RenderScaling) Fail("a row is " + item.Bounds.Height + " high");
        Say("      " + string.Join(" | ", window.Tree.List.GetVisualDescendants().OfType<DriveRoom>().Select(r => r.Text + " = " + r.Tip.Replace("\n", " / "))));
    }

    // The box for writing to the makers: at the bottom while there is room, else right behind the last row; never cut.
    static void Box(FolderWindow window, string where) {
        window.UpdateLayout();
        var (tree, box, list) = (window.Tree, window.AiBoxForChecks, window.Tree.List);
        var body = tree.BodyForChecks;
        double row = body.RowHeight, high = box.Bounds.Height, rows = tree.Rows.Count * row + 8, top = box.Bounds.Y, offset = list.Scroll!.Offset.Y;
        double want = rows + high <= body.Bounds.Height ? body.Bounds.Height - high : rows - offset;
        Check(Math.Abs(top - want) < 1.01 && high > 100, $"{where}: the box is at {top:F0} (rows {rows:F0}, box {high:F0}, room {body.Bounds.Height:F0}, scrolled {offset:F0})");
        if (Math.Abs(list.Scroll.Extent.Height - Math.Max(rows + high, list.Scroll.Viewport.Height)) > 1.5) Fail($"{where}: the tree scrolls {list.Scroll.Extent.Height:F1}, its rows and the box are {rows + high:F1}");
        // The last row in view really ends where the box begins (or above it).
        if (list.GetVisualDescendants().OfType<ListBoxItem>().Where(i => list.IndexFromContainer(i) == tree.Rows.Count - 1).FirstOrDefault() is { } last) {
            double end = last.TranslatePoint(new Avalonia.Point(0, last.Bounds.Height), body)!.Value.Y;
            if (end > top + 0.6) Fail($"{where}: the last row ends at {end:F1}, the box begins at {top:F1}");
        }
    }
}
