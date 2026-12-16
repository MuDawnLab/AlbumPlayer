using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class CoverFlowCheck {
    static async Task ScrolledGrid(string folder) {
        // No catalog is connected. A row can move above the viewport without
        // changing the file or the exact part of its row being looked at.
        var grid = new TileGrid();
        var window = new Window { Content = grid };
        Place(window, 960, 663);
        window.Show();
        try {
            await Settle(window);
            Tile Item(int index, CoverRecord? cover = null) => new() {
                Family = index, Folder = folder, File = new FileEntry { Name = index + ".jpg" }, Cover = cover,
            };
            var list = Enumerable.Range(0, 200).Select(i => Item(i)).ToArray();
            grid.SetTiles(list, true, place: 1);
            await Settle(window);
            int columns = grid.Columns;
            int top = columns * 5, edge = columns - 1;
            var wide = new CoverRecord { ItemId = 1, Id = 1, Width = 1620, Height = 960, Rotation = 90 };
            grid.SelectOnly([top]);
            grid.ScrollForChecks(grid.Layout.BoxOf(top).Y + 17);
            var changed = list.ToArray();
            changed[edge] = Item(edge, wide);
            grid.SetTiles(changed, false, place: 1);
            Check(grid.Layout.PlacementOf(edge) == new Placement(edge, 0, 3) && grid.Layout.RowOfTile(edge) == 1,
                "a three-cell thumbnail at the last column wraps whole");
            Check(grid.Selected.Single() == changed[top] && grid.Focused == changed[top] &&
                About(grid.Offset - grid.Layout.BoxOf(top).Y, 17, 0.001), "selection, focus and viewport inset are preserved");
            var added = changed.Append(Item(changed.Length, wide with { Id = 2 })).ToArray();
            grid.SetTiles(added, false, place: 1);
            Check(grid.Layout.PlacementOf(changed.Length).Span == 3, "an additional cover uses its own width");
            var earlier = grid.Layout.BoxOf(top);
            var removed = added.Where((_, i) => i != top).ToArray();
            grid.SetTiles(removed, false, place: 1);
            Check(grid.SlidingForChecks && grid.Layout.BoxOf(top) == earlier, "the following tile slides into the vacated place");
        } finally { window.Close(); }
    }

    // Exercise the actual pane buttons. A cover can have the right dimensions on disk
    // and still occupy a stale place until the folder is opened again.
    public static async Task Turned() {
        if (TestMedia.RealFile("15030955_1080_1920_30fps.mp4") is not { } portrait ||
            TestMedia.RealFile("17711111_1920_1080_25fps.mp4") is not { } landscape ||
            TestMedia.RealFile("1940532_5472_3648.jpg") is not { } photo ||
            TestMedia.Ffmpeg() is not { } ffmpeg || TestMedia.Ffprobe() is not { } ffprobe) {
            Fail("coverturn needs the portrait, landscape and photo samples and FFmpeg");
            return;
        }
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "media"), data = Path.Combine(root, "records");
        const string Tall = "1.mp4", Tagged = "2.mp4", Photo = "3.jpg";
        string original = await Task.Run(() => {
            Directory.CreateDirectory(folder);
            File.Copy(portrait, Path.Combine(folder, Tall));
            File.Copy(photo, Path.Combine(folder, Photo));
            var (exit, _, error) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -display_rotation 90 -i " +
                Ffmpeg.Quote(landscape) + " -c copy " + Ffmpeg.Quote(Path.Combine(folder, Tagged)), 60000);
            if (exit != 0) throw new IOException(error);
            return Fingerprint(folder);
        });
        ErrorLog.Use(data);
        var settings = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight)
            .With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(settings);
        await ScrolledGrid(folder);
        var place = AlbumPlayer.Core.Place.Folder(folder);
        var opened = await MadeUp.Open(data, place, c => MadeCheck.OnlyOwnDrive(c, data));
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); opened.Catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(root, "files");
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        FolderWindow? album = null;
        async Task<FolderWindow> Show() {
            var window = new FolderWindow(opened.Catalog, place);
            Place(window, 960, 663);
            window.Show();
            if (!await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count >= 3, 20000))
                throw new InvalidOperationException("no sample tiles");
            await Settle(window);
            return window;
        }
        async Task Click(CoverView view, string text) {
            var side = view.Window.PaneForChecks.SideForChecks;
            var button = side.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, text));
            button.BringIntoView();
            await Settle(view.Window);
            if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled) throw new InvalidOperationException(text);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(view.Window, 200);
            var plan = view.Window.Status.Cover!.Plan;
            Say($"      {text} → {plan.CutWidth}x{plan.CutHeight} at ({plan.MiddleX}, {plan.MiddleY}), turn {plan.Turn}");
        }
        async Task Inspect(CoverRecord record, int cells, string stage) {
            var grid = album!.Tiles;
            if (!await Until(() => grid.LayoutIsCurrent && grid.Tiles.Any(t =>
                t.Cover?.Id == record.Id && t.Cover.Revision == record.Revision), 15000))
                throw new InvalidOperationException("missing tile for " + stage);
            var item = grid.Layout.PlacementOf(IndexOf(album, record.Id));
            Check(item.Span == cells, $"{stage} id={record.Id} revision={record.Revision} {record.Width}x{record.Height} turn={record.Rotation} " +
                $"at {item.Column}/{grid.Layout.Columns} spans {item.Span}, expected {cells}");
            await Settle(album, 300);
            await Snap(album, "turn-" + stage);
        }
        async Task<CoverRecord> Store(CoverView view, string stage, int cells, bool add = false) {
            var frame = view.Window.Status.Cover!;
            await Snap(view.Window, "turn-frame-" + stage);
            var buttons = view.Window.PaneForChecks.Column.GetVisualDescendants().OfType<Button>();
            var button = add ? buttons.First(b => Equals(b.Content, CoverTexts.OneMore.Now)) :
                buttons.First(b => b.Classes.Contains("chosen") && b.Content is TextBlock);
            var previous = view.LastOutcomeForChecks;
            if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled) throw new InvalidOperationException(stage);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!await Until(() => view.LastOutcomeForChecks != previous && (add ? view.ReadyForChecks : !view.IsVisible), 60000))
                throw new InvalidOperationException("saving did not finish: " + stage);
            var result = view.LastOutcomeForChecks;
            if (result?.Cover is not { } record) throw new InvalidOperationException("no cover: " + result?.Problem);
            Check(record.Rotation == frame.Turn && About(record.Aspect, frame.Aspect, 0.01), stage + " kept the turn and frame");
            await Inspect(record, cells, stage);
            await Task.Run(() => {
                var file = opened.Paths.CoverFile(record.Id, record.Revision);
                using var image = CoverRender.ReadPicture(file, ffmpeg);
                Check(image != null && About(image.Width / (double)image.Height, record.PictureAspect, 0.01),
                    $"{stage} picture {image?.Width}x{image?.Height} matches the record");
                File.Copy(file, Path.Combine(OutFolder, "turn-picture-" + stage + ".jpg"), true);
            });
            return record;
        }
        async Task<CoverView> Edit(string name, long id = -1) =>
            await OpenFromMenu(album!, TileOf(album!, name, id)!, id < 0 ? CoverTexts.MenuMake.Now : CoverTexts.MenuChange.Now)
            ?? throw new InvalidOperationException("no editor: " + name);
        try {
            album = await Show();
            var grid = album.Tiles;
            Check(grid.Layout.Columns >= 3 && AppState.Settings.Get(AppSettings.WideTiles), "multi-cell grid");
            await Snap(album, "turn-before");
            grid.SelectOnly([grid.Tiles.ToList().FindIndex(t => t.Name == Tall)]);
            var editor = await Edit(Tall);
            await Click(editor, "+90°");
            await Click(editor, CoverTexts.ThreeCells.Now);
            var first = await Store(editor, "portrait", 3);
            Check(grid.Selected.Any(t => t.Cover?.Id == first.Id), "selection followed the first thumbnail");
            editor = await Edit(Tagged);
            Check(editor.Window.Status.Cover is { Width: 1080, Height: 1920 }, "display rotation was applied once");
            await Click(editor, CoverTexts.ThreeCells.Now);
            await Click(editor, "+90°");
            var tagged = await Store(editor, "tagged", 3);
            editor = await Edit(Tall, first.Id);
            await Click(editor, CoverTexts.OneCell.Now);
            first = await Store(editor, "narrow", 1);
            editor = await Edit(Tall, first.Id);
            await Click(editor, CoverTexts.ThreeCells.Now);
            editor.GoToForChecks(1500);
            await Until(() => About(editor.SceneMsForChecks, 1500, 60));
            var second = await Store(editor, "additional", 3, true);
            editor.GoToForChecks(500);
            await Until(() => About(editor.SceneMsForChecks, 500, 60));
            editor.SaveAsFileForChecks();
            if (!await Until(() => editor.LastFileForChecks != null, 30000)) Fail("no separate file");
            first = await Store(editor, "edited", 3);
            Check(first.Id != second.Id && About(first.Aspect, 27.0 / 16, 0.01), "separate scenes in three cells");
            var share = new ShareItem(Path.Combine(folder, Tall), MediaKind.Video, first);
            var model = opened.Catalog.Model;
            string? exported = editor.LastFileForChecks;
            await Task.Run(() => {
                var files = Sharing.Prepare(opened.Catalog, model, [share], AppSettings.DragCover, CancellationToken.None);
                Check(files.Count == 1, "prepared a local copy for sharing");
                foreach (var file in files.Append(exported).OfType<string>()) {
                    string name = file == exported ? "export" : "share";
                    using var image = CoverRender.ReadPicture(file, ffmpeg);
                    Check(image != null && About(image.Width / (double)image.Height, first.Aspect, 0.01),
                        $"{name} {image?.Width}x{image?.Height} kept the frame");
                    File.Copy(file, Path.Combine(OutFolder, "turn-" + name + Path.GetExtension(file)), true);
                }
            });
            editor = await Edit(Photo);
            await Click(editor, "+90°");
            var picture = await Store(editor, "photo-turned", 1);
            editor = await Edit(Photo, picture.Id);
            await Click(editor, CoverTexts.Whole.Now);
            picture = await Store(editor, "photo-whole", 1);
            Check(picture.Rotation == 90 && About(picture.Aspect, 2.0 / 3, 0.01) &&
                About(picture.PictureAspect, picture.Aspect, 0.01), "the turned photo has all four corners");
            grid.SetTiles(album.View.Result.Tiles, true, place: album.View.Visits);
            await Inspect(first, 3, "sorted");
            int size = grid.TileSize;
            grid.TileSize = GridRules.LargestTile;
            await Settle(album);
            if (grid.Layout.Columns < 3) await Inspect(first, 1, "two-columns");
            grid.TileSize = size;
            AppState.UseForChecks(settings.With(AppSettings.WideTiles, false));
            await Inspect(first, 1, "one-cell");
            AppState.UseForChecks(settings);
            await Inspect(first, 3, "wide");
            album.Close();
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            opened = await MadeUp.Open(data, place, c => MadeCheck.OnlyOwnDrive(c, data));
            await Task.Run(() => opened.Catalog.UseToolsForChecks(ffmpeg, ffprobe));
            album = await Show();
            foreach (var record in new[] { first, second, tagged, picture }) {
                await Inspect(record, record == picture ? 1 : 3, "reopened-" + record.Id);
                var kept = opened.Catalog.Model.Cover(record.Id);
                Check(kept?.Rotation == record.Rotation && kept.Crop == record.Crop, "the saved cut and turn survive reopening");
            }
            Check(await Task.Run(() => Fingerprint(folder)) == original, "source files unchanged");
        } finally {
            album?.Close();
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            ViewerSetup.NewFilesFolderForChecks = null;
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(root));
        }
    }
}
