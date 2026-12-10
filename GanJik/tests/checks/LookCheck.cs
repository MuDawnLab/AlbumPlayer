using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

/// <summary>
/// Pictures of the folder window, to be looked at: the sizes, scales, languages and colors the person uses, with
/// made-up photos only. The folder tree shows fixed made-up places, never the person's own.
/// </summary>
public static class LookCheck {
    public static async Task Run() {
        Say("== pictures to look at ==");
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string photos = await Task.Run(() => MadeUp.PhotoFolder("강아지 사진", 240));
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.UseForChecks(basic);
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        catalog.DriveLetters = () => ["C", "E"];
        try {
            await catalog.AddFolder(photos);
            await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0);
            catalog.Jobs.ClearFinished();

            async Task<FolderWindow> Open(CorePlace place, int width, int height, SettingsSnapshot settings, int tile = 0) {
                AppState.UseForChecks(settings);
                var window = new FolderWindow(catalog, place);
                Place(window, width, height);
                if (tile > 0) window.Tiles.TileSize = tile;
                window.Show();
                await Settle(window, 200);
                window.Width = width;
                window.Height = height;
                await MadeUp.Until(() => window.Tiles.IsSettled || window.Tiles.Tiles.Count == 0, 20000);
                await Settle(window, 250);
                return window;
            }
            async Task Shot(string name, FolderWindow window, bool close = true) {
                var picture = await Snap(window, name);
                Check(picture != null, name + $" ({picture?.Width}x{picture?.Height} px)");
                if (close) { window.Close(); await Task.Delay(80); }
            }

            var folder = CorePlace.Folder(photos);
            // The sizes and text sizes the person uses.
            await Shot("folder-1138x663-100", await Open(folder, 1138, 663, basic));
            await Shot("folder-1280x672-100", await Open(folder, 1280, 672, basic));
            await Shot("folder-960x672-100", await Open(folder, 960, 672, basic));
            await Shot("folder-1138x663-150", await Open(folder, 1138, 663, basic.With(AppSettings.UiScale, 150)));
            await Shot("folder-1138x663-200", await Open(folder, 1138, 663, basic.With(AppSettings.UiScale, 200)));
            await Shot("folder-1138x663-70", await Open(folder, 1138, 663, basic.With(AppSettings.UiScale, 70)));
            await Shot("folder-560x663-100", await Open(folder, 560, 663, basic));
            await Shot("folder-700x663-125", await Open(folder, 700, 663, basic.With(AppSettings.UiScale, 125)));
            await Shot("folder-960x672-100-en", await Open(folder, 960, 672, basic.With(AppSettings.Language, AppSettings.LanguageEnglish)));
            await Shot("folder-960x672-100-dark", await Open(folder, 960, 672, basic.With(AppSettings.Theme, AppSettings.ThemeDark)));
            // The shapes of the cells, names under the tiles, bigger tiles.
            await Shot("cells-9x16-names2", await Open(folder, 1138, 663, basic.With(AppSettings.TileShape, AppSettings.Shape916).With(AppSettings.TileNames, AppSettings.NamesTwo)));
            await Shot("cells-1x1-big", await Open(folder, 1138, 663, basic.With(AppSettings.TileShape, AppSettings.Shape11), tile: 220));
            await Shot("cells-3x4-whole-names", await Open(folder, 1138, 663, basic.With(AppSettings.TileNames, AppSettings.NamesWhole), tile: 164));
            await Shot("cells-no-wide", await Open(folder, 1138, 663, basic.With(AppSettings.WideTiles, false)));
            // Other pages.
            await Shot("page-everything", await Open(CorePlace.Everything, 1138, 663, basic));
            await Shot("page-this-pc", await Open(CorePlace.ThisPc, 1138, 663, basic));
            await Shot("page-covers-empty", await Open(CorePlace.Covered, 1138, 663, basic));
            await Shot("page-scope", await Open(CorePlace.Scope(photos), 1138, 663, basic));
            await Shot("page-missing", await Open(CorePlace.Folder(Path.Combine(MadeUp.Root, "없는 폴더")), 1138, 663, basic));
            await Shot("folders-below", await Open(folder, 1138, 663, basic.With(AppSettings.FoldersBelow, true)));
            // A search, a selection, and the lists that open from the rows.
            var searching = await Open(folder, 1138, 663, basic);
            searching.SearchForChecks("고양이");
            await MadeUp.Until(() => !searching.View.Busy && searching.Tiles.IsSettled);
            await Settle(searching, 200);
            await Shot("search", searching);
            var nothing = await Open(folder, 1138, 663, basic);
            nothing.SearchForChecks("없는 이름");
            await Settle(nothing, 300);
            await Shot("search-nothing", nothing);
            var selecting = await Open(folder, 1138, 663, basic);
            selecting.Tiles.HandleKey(Avalonia.Input.Key.Right, Avalonia.Input.KeyModifiers.None);
            selecting.Tiles.HandleKey(Avalonia.Input.Key.Right, Avalonia.Input.KeyModifiers.Shift);
            selecting.Tiles.HandleKey(Avalonia.Input.Key.Down, Avalonia.Input.KeyModifiers.Shift);
            await Settle(selecting, 200);
            await Shot("selection", selecting);
            // The narrowest the window gets, with the rows at their fullest: the search box open, two formats chosen.
            foreach (var (name, width, percent) in new[] { ("narrow-search-560-100", 560, 100), ("narrow-search-700-150", 700, 150), ("narrow-search-1138-200", 1138, 200) }) {
                var narrow = await Open(folder, width, 663, basic.With(AppSettings.UiScale, percent));
                narrow.View.SetQuery(narrow.View.Query with { Formats = new HashSet<string> { "JPG" } });
                narrow.SearchForChecks("고양이");
                await MadeUp.Until(() => !narrow.View.Busy && narrow.Tiles.IsSettled);
                await Settle(narrow, 250);
                await Shot(name, narrow);
            }
            var uncovered = await Open(CorePlace.Uncovered, 1138, 663, basic.With(AppSettings.UncoveredRange, AppSettings.UncoveredAdded));
            await Shot("page-uncovered", uncovered);
            var narrowUncovered = await Open(CorePlace.Uncovered, 560, 663, basic.With(AppSettings.UncoveredRange, AppSettings.UncoveredAdded).With(AppSettings.UiScale, 125));
            // The words of the bottom row give way only as far as the window needs.
            {
                int level = narrowUncovered.RowsLevel;
                double row = narrowUncovered.BottomRow.Bounds.Width;
                string widths = string.Join("  ", Enumerable.Range(0, 6).Select(l => l + ": " + narrowUncovered.LevelWidths(l)));
                bool fullerFits = level > 0 && narrowUncovered.LevelWidths(level - 1) is var w && w.Left <= (row - w.Middle) / 2 && w.Right <= (row - w.Middle) / 2;
                Check(!fullerFits, $"the narrow page's bottom row is at level {level} of a row {row:F0} wide, says \"{narrowUncovered.RangeButton.Content}\"; {widths}");
            }
            await Shot("page-uncovered-560-125", narrowUncovered);

            // The lists that open from the rows, and the right-click menus. Each is a window of its own: taken as
            // its own picture too.
            async Task Popups(FolderWindow window, string name) {
                int i = 0;
                foreach (nint handle in AlbumPlayer.Windows.WindowTools.ThreadWindows()) {
                    if (handle == Handle(window) || !AlbumPlayer.Windows.WindowTools.IsShownToWindows(handle)) continue;
                    var popup = AlbumPlayer.Windows.WindowTools.Capture(handle);
                    if (popup != null && popup.Width > 40 && popup.Height > 40) await SaveAsync(popup, name + "-popup" + (i++ == 0 ? "" : i.ToString()));
                }
            }
            foreach (var (name, press) in new (string, Func<FolderWindow, Button>)[] {
                         ("list-sizes", w => w.SizeButton), ("list-sort", w => w.SortButton), ("list-formats", w => w.FormatButton) }) {
                var window = await Open(folder, 1138, 663, basic);
                press(window).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Settle(window, 350);
                await Shot(name, window, close: false);
                await Popups(window, name);
                window.Close();
                await Task.Delay(80);
            }
            var ranged = await Open(CorePlace.Uncovered, 1138, 663, basic.With(AppSettings.UncoveredRange, AppSettings.UncoveredAdded));
            ranged.RangeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(ranged, 350);
            await Popups(ranged, "list-range");
            ranged.Close();
            await Task.Delay(80);
            foreach (bool onTile in new[] { true, false }) {
                var window = await Open(folder, 1138, 663, basic);
                window.MenuForChecks(onTile ? window.Tiles.Tiles[2] : null);
                await Settle(window, 400);
                await Popups(window, onTile ? "menu-tile" : "menu-page");
                window.Close();
                await Task.Delay(80);
            }
            // The two small windows.
            var owner = await Open(folder, 1138, 663, basic);
            var details = DetailsWindow.Open(owner, catalog, owner.Tiles.Tiles[3]);
            await Settle(details, 500);
            Check(await Snap(details, "details") != null, "details");
            details.Close();
            FolderPickerWindow.Choose(owner, MadeUp.Root, _ => { });
            await Settle(owner, 300);
            var picker = owner.OwnedWindows.OfType<FolderPickerWindow>().FirstOrDefault();
            if (picker != null) {
                await Settle(picker, 500);
                Check(await Snap(picker, "picker") != null, "picker");
                picker.Close();
            } else Fail("the folder picker did not open");
            owner.Close();
            await Task.Delay(80);
            var options = new OptionsWindow();
            Place(options, 820, 640);
            options.Show();
            await Settle(options, 400);
            var optionsPicture = await Snap(options, "options");
            Check(optionsPicture != null, "options");
            options.Close();
            Say("      in " + OutFolder);
        } finally {
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }

    static Task SaveAsync(AlbumPlayer.Windows.WindowPicture picture, string name) => Task.Run(() => {
        Directory.CreateDirectory(OutFolder);
        var info = new SkiaSharp.SKImageInfo(picture.Width, picture.Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque);
        using var bitmap = new SkiaSharp.SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(picture.Bgra, 0, bitmap.GetPixels(), picture.Bgra.Length);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(Path.Combine(OutFolder, name + ".png"));
        data.SaveTo(stream);
    });
}
