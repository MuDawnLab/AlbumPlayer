using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows.Shell;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

// Scenes 11–25: editing, GIFs, sharing, the thumbnail bin, folders together, similar photos, faces, tags,
// playlists, subtitles, the queue and the formulas. Each one is driven through the real windows with the pointer and keys.
static partial class DemoReel {
    // ----- menus walked with the pointer -----

    /// <summary>Goes down a menu by the words of its lines: each line but the last is hovered (its submenu opens), the last is clicked.</summary>
    static async Task<bool> WalkMenu(ItemsControl menu, params string[] path) {
        ItemsControl level = menu;
        for (int i = 0; i < path.Length; i++) {
            MenuItem? line = null;
            string want = path[i];
            await Until(() => {
                var shown = LinesOf(level).Where(m => m.IsEffectivelyVisible && m.Bounds.Width > 1).ToList();
                line = shown.FirstOrDefault(m => string.Equals(HeaderWords(m).Trim().TrimEnd('…', '.').Trim(), want, StringComparison.OrdinalIgnoreCase))
                    ?? shown.FirstOrDefault(m => HeaderWords(m).StartsWith(want, StringComparison.OrdinalIgnoreCase));
                return line != null;
            }, 4000);
            if (line == null) { Say("      no menu line: " + path[i] + " (has: " + string.Join(" | ", LinesOf(level).Select(HeaderWords)) + ")"); return false; }
            var at = new Point(Math.Min(line.Bounds.Width * 0.35, 160), line.Bounds.Height / 2);
            if (i < path.Length - 1) {
                await Glide(line, at, 450);
                if (!await Until(() => line.IsSubMenuOpen, 1500)) line.IsSubMenuOpen = true;
                await Task.Delay(500);
                // Across into the submenu along the line, so the pointer does not pass over the lines below it.
                level = line;
            } else {
                await Glide(line, at, 450);
                await Task.Delay(350);
                Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
                await Task.Delay(200);
                if (line.IsEffectivelyVisible && line.FindAncestorOfType<ContextMenu>() is { IsOpen: true } && line.Items.Count == 0 && !line.StaysOpenOnClick)
                    line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
        }
        return true;
    }

    static IEnumerable<MenuItem> LinesOf(ItemsControl level) {
        for (int i = 0; i < level.ItemCount; i++)
            if ((level.Items[i] as MenuItem ?? level.ContainerFromIndex(i) as MenuItem) is { } line) yield return line;
    }

    /// <summary>The player's right-click menu at a point of the picture, then down its lines.</summary>
    static async Task<bool> ViewerMenu(ViewerWindow viewer, Point openAt, params string[] path) {
        await Until(() => viewer.ControlsReadyForChecks, 6000);
        await Glide(viewer, openAt, 550);
        await Task.Delay(150);
        Mouse(RIGHTDOWN); await Task.Delay(60); Mouse(RIGHTUP);
        if (!await Until(() => viewer.ControlsForChecks?.MenuForChecks.IsOpen == true, 1500)) viewer.OpenControlsForChecks(Spot(viewer, openAt));
        if (!await Until(() => viewer.ControlsForChecks?.MenuForChecks.IsOpen == true, 4000)) { Say("      the player's menu did not open"); return false; }
        await Task.Delay(600);
        return await WalkMenu(viewer.ControlsForChecks!.MenuForChecks, path);
    }

    /// <summary>The album's right-click menu over a tile (or the empty part of the page), then down its lines.</summary>
    static async Task<bool> AlbumMenu(FolderWindow album, int tile, Point? emptyAt, params string[] path) {
        if (tile >= 0) {
            await ShowTile(album, tile);
            if (TileSpot(album, tile) is not { } spot) { Say("      no spot for tile " + tile); return false; }
            await Glide(spot.Surface, spot.At, 550);
            await Task.Delay(250);
            Mouse(RIGHTDOWN); await Task.Delay(60); Mouse(RIGHTUP);
        } else {
            await Glide(album, emptyAt ?? new Point(Wide * 0.8, High * 0.85), 550);
            await Task.Delay(250);
            Mouse(RIGHTDOWN); await Task.Delay(60); Mouse(RIGHTUP);
        }
        if (!await Until(() => MenuFrame.LastForChecks is { IsOpen: true }, 2000)) {
            album.MenuForChecks(tile >= 0 ? album.Tiles.Tiles[tile] : null);
            if (!await Until(() => MenuFrame.LastForChecks is { IsOpen: true }, 3000)) { Say("      the album's menu did not open"); return false; }
        }
        await Until(() => MenuFrame.FillingForChecks == 0, 5000);
        await Task.Delay(500);
        return await WalkMenu(MenuFrame.LastForChecks!, path);
    }

    static async Task CloseMenus() {
        if (MenuFrame.LastForChecks is { IsOpen: true } m) m.Close();
        foreach (var v in ViewerWindows.Open_) if (v.ControlsForChecks?.MenuForChecks is { IsOpen: true } c) c.Close();
        await Task.Delay(200);
    }

    /// <summary>A new file appears in a folder (made by the app): its path, or null after the wait.</summary>
    static async Task<string?> NewFileIn(string folder, HashSet<string> before, string pattern, int ms) {
        string? found = null;
        await Until(() => Directory.Exists(folder) && (found = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).FirstOrDefault(f => Wanted(f, pattern) && !Path.GetFileName(f).StartsWith('~') && !before.Contains(f) && !IsBusy(f))) != null, ms);
        return found;
        static bool IsBusy(string f) {
            try { using var s = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read); return s.Length == 0; } catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; }
        }
    }

    static bool Wanted(string f, string pattern) => pattern.Split(';').Any(p => f.EndsWith(p.TrimStart('*'), StringComparison.OrdinalIgnoreCase));

    static HashSet<string> FilesNow(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => Wanted(f, pattern)).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];

    // ----- 11: the adjust panel, then only a part of the picture -----
    // Files[0]: a video or photo. At: [scene ms, whole-picture brightness, part brightness].
    static async Task AdjustPartial(Variant v, string file) {
        string media = Full(v.Files[0]);
        AppState.Remember("adjustMore", "0");
        var viewer = await OpenViewer(media, v.At.ElementAtOrDefault(0), paused: true);
        await Glide(viewer, new Point(Wide * 0.3, High * 0.5), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1000);
            if (!await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.3), "Picture", "Open the adjust panel")) viewer.Run("openAdjust", button: true);
            await Until(() => viewer.AdjustForChecks is { IsVisible: true }, 5000);
            var panel = viewer.AdjustForChecks!;
            await Settle(panel, 600);
            await Task.Delay(500);
            int whole = (int)v.At.ElementAtOrDefault(1);
            if (whole != 0) await SetBox(panel.LinesForChecks[0].BoxForChecks, whole);
            await Task.Delay(1300);
            var only = await FindSoon(() => panel, "Only a part");
            if (only != null) await Click(only, null, 500); else viewer.Engine!.SetSpotMode(true);
            await Until(() => viewer.Status.Spot.Editing, 3000);
            await Task.Delay(700);
            // A box over the middle of the picture.
            await Drag(viewer, new Point(Wide * 0.30, High * 0.30), new Point(Wide * 0.58, High * 0.66), 900);
            await Task.Delay(700);
            // Brighter inside the box only (E, one step at a time).
            int steps = v.At.Length > 2 ? (int)v.At[2] / 3 : 12;
            await Glide(viewer, new Point(Wide * 0.78, High * 0.5), 500);
            for (int i = 0; i < steps; i++) { await Key(viewer, VK_E, 40); await Task.Delay(110); }
            await Task.Delay(800);
            await Glide(viewer, new Point(Wide * 0.75, High * 0.85), 600);
            await Task.Delay(2200);
        }
    }

    /// <summary>A number typed into a box the way a hand does it: click, select all, type, Enter.</summary>
    static async Task SetBox(TextBox box, int value) {
        string text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Click(box, null, 500);
        await Task.Delay(150);
        box.Focus();
        box.SelectAll();
        await Task.Delay(150);
        var top = TopLevel.GetTopLevel(box)!;
        if (box.IsFocused) {
            await Type(top, text);
            await Task.Delay(200);
        }
        if (box.IsFocused && box.Text == text) await Key(top, VK_RETURN);
        else {
            // The keys did not reach the box: the number put in as typing would, then taken as Enter takes it.
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, Source = box });
        }
    }

    // ----- 12: a part chosen with ' and kept as a new file -----
    // Files[0]: a video. At: [start ms, end ms].
    static async Task EditTrim(Variant v, string file) {
        string video = Full(v.Files[0]);
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
        double from = v.At.ElementAtOrDefault(0), to = v.At.Length > 1 ? v.At[1] : from + 4000;
        var viewer = await OpenViewer(video, Math.Max(0, from - 1500), paused: false);
        await Glide(viewer, new Point(Wide * 0.4, High * 0.45), 200);
        var before = FilesNow(Library, "*.mp4");
        await using (var rec = await Recording.Start(viewer, file)) {
            await Until(() => viewer.Status.PositionMs >= from - 100, 6000);
            await Key(viewer, VK_OEM7);
            await Until(() => viewer.Status.PositionMs >= to - 100, (int)(to - from) + 4000);
            await Key(viewer, VK_OEM7);
            await Task.Delay(1200);
            await Key(viewer, VK_SPACE);
            await Task.Delay(500);
            if (!await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.28), "Playback", "Selection", "Keep only this part"))
                viewer.Run("cutPart", button: true);
            await Glide(viewer, new Point(Wide * 0.55, High * 0.2), 600);
            string? made = await NewFileIn(Library, before, "*.mp4", 40000);
            await Task.Delay(1800);
            if (made != null) {
                // The new file, opened: only the chosen part.
                await CloseMenus();
                var result = await OpenViewer(made, 0, paused: false);
                await Task.Delay(Math.Min(5000, (int)(to - from) + 800));
            } else Say("      no new file");
        }
    }

    static string MadeFolder => Path.Combine(Library, "Made");

    // ----- 13: a GIF from a part, with words on it, seen before it is made -----
    // Files[0]: a video. Files[1]: the words. At: [start ms, end ms].
    static async Task GifMake(Variant v, string file) {
        string video = Full(v.Files[0]);
        string words = v.Files.ElementAtOrDefault(1) ?? "";
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
        double from = v.At.ElementAtOrDefault(0), to = v.At.Length > 1 ? v.At[1] : from + 3000;
        var viewer = await OpenViewer(video, from, paused: true);
        await Glide(viewer, new Point(Wide * 0.4, High * 0.45), 200);
        var before = FilesNow(Library, "*.gif;*.webp;*.mp4");
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1000);
            if (!await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.28), "Make a GIF")) viewer.Run("movingWindow", button: true);
            await Until(() => viewer.Moving is { ReadyForChecks: true }, 15000);
            var pane = viewer.Moving!;
            pane.SetPartForChecks(from, to);
            // Options kept from an earlier GIF (a flip, a scrolled side) are put back to plain.
            pane.ChangeForChecks(o => o with { FlipX = false, FlipY = false });
            pane.SideForChecks.Offset = default;
            await Task.Delay(1200);
            if (words.Length > 0) {
                if (!pane.StyleForChecks.IsOpen) await Click(pane.StyleForChecks.OpenerForChecks, null, 500);
                await Task.Delay(500);
                pane.TextForChecks.BringIntoView();
                await Task.Delay(900);
                if (OnItsWindow(pane.TextForChecks)) {
                    await Click(pane.TextForChecks, null, 500);
                    await Type(viewer, words);
                } else { Say("      words put in by letters"); await Letters(pane.TextForChecks, words); }
                // No Esc here: without the text box in focus it closes the GIF window.
                await Task.Delay(1000);
            }
            await Click(pane.ButtonsForChecks.See, null, 550);
            await Task.Delay(3500);
            await pane.HoldForMaking();
            // (What the last [Make] made is kept across GIFs: a new one shows as a change.)
            string? madeBefore = pane.LastMadeForChecks;
            await Click(pane.ButtonsForChecks.Make, null, 550);
            // A first click may only close the note over the picture.
            if (!await Until(() => viewer.Moving != pane || pane.LastMadeForChecks != madeBefore, 1500)) {
                Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
                if (!await Until(() => viewer.Moving != pane || pane.LastMadeForChecks != madeBefore, 1500)) { Say("      Make pressed in code"); pane.MakeForChecks(); }
            }
            await Glide(viewer, new Point(Wide * 0.15, High * 0.3), 600);
            string? made = await NewFileIn(Library, before, "*.gif;*.webp;*.mp4", 60000);
            await Task.Delay(1800);
            if (made == null) Say("      no GIF made");
        }
    }

    // ----- 14: a made GIF playing, then in the album -----
    // Files[0]: the GIF (made before, under Made). Files[1]: the album folder to show it in (optional).
    static async Task GifMade(Variant v, string file) {
        string gif = Full(v.Files[0]);
        // A folder: the newest GIF or WebP made in it (scene 13 makes one).
        if (Directory.Exists(gif))
            gif = Directory.EnumerateFiles(gif, "*.*", SearchOption.AllDirectories)
                .Where(f => Wanted(f, "*.gif;*.webp") && !Path.GetFileName(f).StartsWith('~'))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? gif;
        if (!File.Exists(gif)) { Say("      no GIF: " + gif); return; }
        var viewer = await OpenViewer(gif, 0, paused: false);
        await Glide(viewer, new Point(Wide * 0.93, High * 0.4), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(5000);
            if (v.Files.Length > 1) {
                var album = await OpenAlbum(CorePlace.Folder(Path.GetDirectoryName(gif)!), 0, shuffle: false);
                viewer.Close();
                int tile = TileOf(album, gif);
                if (tile >= 0) { album.Tiles.Reveal(tile); await GlideToTile(album, tile, 700); }
                await Task.Delay(3500);
            }
        }
    }

    // ----- 15: a thumbnail's moving part copied without the original -----
    // Files[0]: the folder. Files[1]: a video with a moving thumbnail. At: [scene ms, moving part from ms].
    static async Task ShareMotionThumb(Variant v, string file) {
        string video = Full(v.Files[1]);
        if (!made.ContainsKey(video)) await MakeCoverNow(video, v.At.ElementAtOrDefault(0), 2, part: (v.At.ElementAtOrDefault(1), 3));
        await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
        var clipboard = new FileClipboard.Pretend();
        FileClipboard.ForChecks = clipboard;
        try {
            var album = await OpenAlbum(CorePlace.Folder(Full(v.Files[0])), 0, shuffle: false);
            int tile = TileOf(album, video);
            await Glide(album, new Point(Wide * 0.6, High * 0.15), 200);
            await using (var rec = await Recording.Start(album, file)) {
                await Task.Delay(1000);
                if (tile >= 0) { album.Tiles.Reveal(tile); await GlideToTile(album, tile, 600); }
                await Task.Delay(1800);
                await AlbumMenu(album, tile, null, "Copy", "Moving thumbnail");
                await Task.Delay(2600);
                Say("      copied: " + string.Join(", ", (clipboard.Paths ?? []).Select(p => Path.GetFileName(p))));
            }
        } finally { FileClipboard.ForChecks = null; }
    }

    // ----- 16: one thumbnail deleted, found in the thumbnail bin and restored -----
    // Files[0]: the folder. Files[1]: a video given two thumbnails. At: [first ms, second ms].
    static async Task ThumbTrashRestore(Variant v, string file) {
        string video = Full(v.Files[1]);
        if (!made.ContainsKey(video)) {
            await MakeCoverNow(video, v.At.ElementAtOrDefault(0), 1);
            await MakeCoverNow(video, v.At.ElementAtOrDefault(1), 1);
        }
        await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
        var album = await OpenAlbum(CorePlace.Folder(Full(v.Files[0])), 0, shuffle: false);
        await Glide(album, new Point(Wide * 0.6, High * 0.15), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1000);
            int second = TileOf(album, video, 2);
            if (second < 0) second = TileOf(album, video);
            if (second >= 0) { await GlideToTile(album, second, 600); await Task.Delay(900); }
            await AlbumMenu(album, second, null, "Delete the thumbnail");
            await Task.Delay(1800);
            // The bin, from the empty part of the page.
            await AlbumMenu(album, -1, EmptyAt(album), "Thumbnail bin");
            await Until(() => album.View.Place.Kind == PlaceKind.CoverBin, 4000);
            await Settle(album, 600);
            await Until(() => album.Tiles.Tiles.Count > 0, 4000);
            await Task.Delay(1200);
            await AlbumMenu(album, 0, null, "Restore");
            await Task.Delay(1400);
            // Back to the folder: the thumbnail is where it was.
            album.Go(CorePlace.Folder(Full(v.Files[0])));
            await Settle(album, 600);
            await Until(() => album.Tiles.IsSettled, 6000);
            int back = TileOf(album, video, 2);
            if (back >= 0) await GlideToTile(album, back, 600);
            await Task.Delay(2400);
        }
    }

    /// <summary>A point of the album page below its last tile (the page is short), or its bottom right corner.</summary>
    static Point EmptyAt(FolderWindow album) {
        int last = album.Tiles.Tiles.Count - 1;
        if (last >= 0 && TileSpot(album, last, 0.5, 1.0) is { } s) {
            var p = s.Surface.TranslatePoint(s.At, album);
            if (p is { } q && q.Y + 60 < album.Bounds.Height - 40) return new Point(Math.Min(album.Bounds.Width - 60, Wide * 0.6), q.Y + 60);
        }
        return new Point(album.Bounds.Width - 80, album.Bounds.Height - 60);
    }

    // ----- 17: another folder viewed together with this one -----
    // Files[0]: the folder shown. Files[1..]: folders to add to it. At[0]: tile size.
    static async Task TogetherFolders(Variant v, string file) {
        foreach (var f in v.Files) await catalog.AddFolder(Full(f));
        await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
        var album = await OpenAlbum(CorePlace.Folder(Full(v.Files[0])), (int)v.At.ElementAtOrDefault(0), shuffle: true);
        await Glide(album, new Point(Wide * 0.6, High * 0.4), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1400);
            foreach (string other in v.Files.Skip(1)) {
                var button = await FindSoon(() => album, "＋ View together", start: true, ms: 3000) ?? await FindSoon(() => album, "View together", start: true, ms: 1000);
                if (button != null) {
                    await Click(button, null, 550);
                    await Task.Delay(900);
                    string name = Path.GetFileName(Full(other));
                    var row = await FindSoonAnywhere(name, 3000);
                    if (row != null) await Click(row, null, 500); else album.ToggleTogetherForChecks(Full(other));
                } else album.ToggleTogetherForChecks(Full(other));
                await Task.Delay(600);
                await Key(album, VK_ESCAPE);
                await Settle(album, 500);
                await Until(() => album.Tiles.IsSettled, 8000);
                await Task.Delay(1400);
            }
            await Glide(album, new Point(Wide * 0.55, High * 0.55), 800);
            await Task.Delay(2200);
        }
    }

    /// <summary>A control with these words in any of the app's open windows and popups.</summary>
    static async Task<Control?> FindSoonAnywhere(string words, int ms) {
        Control? found = null;
        await Until(() => {
            foreach (var top in AllTops()) if ((found = Find(top, words)) != null) return true;
            return false;
        }, ms);
        return found;
    }

    static IEnumerable<Visual> FlyoutRoots() {
        if (MenuFrame.LastForChecks is { IsOpen: true } m) yield return m;
    }

    static IEnumerable<Visual> AllTops() {
        var app = Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
        var windows = (app?.Windows ?? []).Concat(AppWindow.Up.Cast<Window>()).Distinct().ToList();
        foreach (var w in windows) {
            if (!w.IsVisible) continue;
            yield return w;
        }
        foreach (var w in windows) {
            if (!w.IsVisible) continue;
            foreach (var popup in w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>())
                if (popup.IsOpen && popup.Child is Visual child) yield return child;
        }
        foreach (var f in FlyoutRoots()) yield return f;
    }

    // ----- 18: similar photos found, exact copies apart from nearly the same ones, two compared -----
    // Files[0]: the folder searched. At[0]: 1 to open the comparison of the first nearly-same pair.
    static async Task SimilarPhotos(Variant v, string file) {
        string folder = Full(v.Files[0]);
        var s = catalog.Similar;
        s.Folders.Clear();
        s.AddFolder(folder);
        var album = await OpenAlbum(CorePlace.Folder(folder), 0, shuffle: false);
        await Glide(album, new Point(Wide * 0.6, High * 0.4), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1200);
            var similar = await FindSoon(() => album, "Similar photos", ms: 3000);
            if (similar != null) await Glide(similar, null, 550);
            // The search of the folder starts as the page opens (what [Find] does).
            s.Start(quick: false);
            if (similar != null) { Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP); } else album.Go(CorePlace.Similar);
            await Until(() => album.View.Place.Kind == PlaceKind.Similar, 4000);
            await Settle(album, 600);
            await Task.Delay(500);
            await Until(() => !s.Busy && !s.Grouping, 90000);
            await Until(() => album.Tiles.Tiles.Count > 0, 3000);
            Say($"      similar: near {s.Near.Count}, tiles {album.Tiles.Tiles.Count}, folders {string.Join(";", s.Folders)}");
            await Settle(album, 600);
            await Glide(album, new Point(Wide * 0.55, High * 0.45), 700);
            await Task.Delay(2000);
            if (s.Near.Count > 0) {
                var near = await FindSoon(() => album, "Nearly the same photos", start: true, ms: 2000);
                if (near != null) await Click(near, null, 550); else { s.ShowNear = true; s.ViewChanged(); }
                await Settle(album, 600);
                await Task.Delay(1800);
                if (v.At.ElementAtOrDefault(0) >= 1) {
                    var compare = SimilarCompareWindow.Open(album, catalog, s.Near[0], null, null);
                    await Until(() => compare.ReadyForChecks, 10000);
                    await Front(compare);
                    await Glide(compare, new Point(Wide * 0.5, High * 0.5), 700);
                    await Task.Delay(3000);
                    compare.Close();
                    await Glide(album, new Point(Wide * 0.8, High * 0.8), 600);
                }
            }
            await Task.Delay(800);
        }
    }

    // ----- 19: faces found and grouped, one group given a tag -----
    // Files[0]: the folder with the photos. Files[1]: the tag given to the first group.
    static async Task FacesGrouping(Variant v, string file) {
        string folder = Full(v.Files[0]);
        FaceSearch.ModelFolder = Path.Combine(TestMedia.Root(), ".ai");
        var album = await OpenAlbum(CorePlace.Folder(folder), 0, shuffle: true);
        // The face window reads the thumbnails' notes first: done once before the recording, so the recorded window is ready sooner.
        FaceWindow.Open(catalog, album);
        if (await Until(() => FaceWindow.OpenForChecks != null, 5000)) {
            var warm = FaceWindow.OpenForChecks!;
            await Until(() => !warm.SearchForChecks.Loading, 90000);
            warm.Close();
            await Until(() => FaceWindow.OpenForChecks == null, 3000);
        }
        await Front(album);
        await Glide(album, new Point(Wide * 0.6, High * 0.4), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1500);
            album.OpenTagsForChecks();
            await Task.Delay(900);
            var row = await FindSoonAnywhere("Find people by face…", 2500);
            if (row != null) await Click(row, null, 550); else FaceWindow.Open(catalog, album);
            await Until(() => FaceWindow.OpenForChecks != null, 5000);
            var faces = FaceWindow.OpenForChecks!;
            await Front(faces);
            await Task.Delay(900);
            await Until(() => faces.StartForChecks.IsEnabled, 60000);
            await Click(faces.StartForChecks, null, 550);
            await Until(() => faces.SearchForChecks.Busy || faces.GroupingForChecks, 4000);
            await Until(() => !faces.SearchForChecks.Loading && !faces.SearchForChecks.Busy && !faces.GroupingForChecks, 120000);
            Say($"      faces: {faces.SearchForChecks.FaceCount} faces; {faces.StatusForChecks}");
            await Settle(faces, 800);
            await Glide(faces, new Point(Wide * 0.5, High * 0.5), 700);
            await Task.Delay(2200);
            string tag = v.Files.ElementAtOrDefault(1) ?? "";
            if (tag.Length > 0 && faces.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible && t.PlaceholderText?.StartsWith("Name of this person") == true) is { } box) {
                await Click(box, null, 500);
                box.Focus();
                await Type(faces, tag);
                if (box.Text != tag) await Letters(box, tag);
                await Task.Delay(900);
                var name = await FindSoon(() => faces, "Name them and tag", start: true, ms: 2000);
                if (name != null) await Click(name, null, 500);
                await Task.Delay(1800);
                // The result: the person's pictures found again in the album by the new tag.
                faces.Close();
                await Front(album);
                album.SearchForChecks("#" + tag);
                await Settle(album, 800);
                await Until(() => album.Tiles.IsSettled, 6000);
                await Glide(album, new Point(Wide * 0.7, High * 0.7), 700);
                await Task.Delay(2600);
            }
        }
    }

    // ----- 20: a tag put on a few files, then found again by it -----
    // Files[0]: the folder. Files[1]: the tag. Files[2..]: the files tagged.
    static async Task TagsSearch(Variant v, string file) {
        string folder = Full(v.Files[0]);
        string tag = v.Files[1];
        var files = v.Files.Skip(2).Select(Full).ToList();
        var album = await OpenAlbum(CorePlace.Folder(folder), 0, shuffle: true);
        await Glide(album, new Point(Wide * 0.6, High * 0.4), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1200);
            var tiles = files.Select(f => TileOf(album, f)).Where(t => t >= 0).ToList();
            // Picked one after another with Ctrl held.
            bool first = true;
            foreach (int t in tiles) {
                await ShowTile(album, t);
                if (TileSpot(album, t) is not { } spot || !OnItsWindow(spot.Surface, spot.At)) { Say("      tile not on screen: " + t); continue; }
                await Glide(spot.Surface, spot.At, 450);
                if (!first) KeyInput(0x11, false);
                Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
                if (!first) KeyInput(0x11, true);
                first = false;
                await Task.Delay(350);
            }
            if (album.Tiles.SelectedCount < tiles.Count) { Say($"      picked {album.Tiles.SelectedCount} of {tiles.Count}: picked by the app"); album.Tiles.SelectOnly(tiles); await Settle(album, 300); }
            await Task.Delay(500);
            await AlbumMenu(album, tiles.LastOrDefault(-1), null, "Tags");
            if (await UntilWindow<TagWindow>(4000) is { } tags) {
                await Raise(tags);
                await Task.Delay(600);
                Say($"      tag window: {tags.IsVisible}, box {typeof(TagWindow).GetField("box", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(tags)?.GetType().Name ?? "none"}");
                if (typeof(TagWindow).GetField("box", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(tags) is TextBox box) {
                    await Click(box, null, 450);
                    box.Focus();
                    await Type(tags, tag);
                    if (box.Text != tag) await Letters(box, tag);
                    await Task.Delay(300);
                    var add = await FindSoon(() => tags, "Add", ms: 1500);
                    if (add != null) await Click(add, null, 400); else tags.AddForChecks(tag);
                }
                await Task.Delay(1300);
                tags.Close();
            }
            await Task.Delay(600);
            album.Activate();
            await Key(album, VK_ESCAPE);
            // Found again by the tag, in the search box.
            await Key(album, 0x11, 0); // nothing: Ctrl alone does not search
            album.SearchForChecks("#" + tag);
            await Settle(album, 800);
            await Until(() => album.Tiles.IsSettled, 6000);
            await Glide(album, new Point(Wide * 0.45, High * 0.45), 800);
            await Task.Delay(2600);
        }
    }

    // ----- 21: a playlist from chosen files, saved and played as a slideshow -----
    // Files[0]: the folder. Files[1]: the list's name. Files[2..]: the files.
    static async Task PlaylistSlideshow(Variant v, string file) {
        string folder = Full(v.Files[0]);
        var files = v.Files.Skip(2).Select(Full).ToList();
        var album = await OpenAlbum(CorePlace.Folder(folder), 0, shuffle: false);
        await Glide(album, new Point(Wide * 0.6, High * 0.4), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1000);
            var tiles = files.Select(f => TileOf(album, f)).Where(t => t >= 0).ToList();
            bool first = true;
            foreach (int t in tiles) {
                await ShowTile(album, t);
                if (TileSpot(album, t) is not { } spot || !OnItsWindow(spot.Surface, spot.At)) { Say("      tile not on screen: " + t); continue; }
                await Glide(spot.Surface, spot.At, 400);
                if (!first) KeyInput(0x11, false);
                Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
                if (!first) KeyInput(0x11, true);
                first = false;
                await Task.Delay(300);
            }
            if (album.Tiles.SelectedCount < tiles.Count) { Say($"      picked {album.Tiles.SelectedCount} of {tiles.Count}: picked by the app"); album.Tiles.SelectOnly(tiles); await Settle(album, 300); }
            await AlbumMenu(album, tiles.LastOrDefault(-1), null, "Create a playlist");
            await Until(() => PlaylistWindow.Editors.Count > 0, 5000);
            var list = PlaylistWindow.Editors.LastOrDefault();
            if (list == null) { Say("      no playlist window"); return; }
            await Raise(list);
            await Task.Delay(1200);
            if (list.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.PlaceholderText == SlideTexts.Name.Now) is { } name) {
                await Click(name, null, 450);
                name.Focus();
                await Type(list, v.Files[1]);
                if (name.Text != v.Files[1]) await Letters(name, v.Files[1]);
            }
            await Task.Delay(500);
            await ClickWords(list, SlideTexts.Save.Now, start: true);
            await Task.Delay(900);
            await ClickWords(list, SlideTexts.Play.Now, start: true);
            await Until(() => ViewerWindows.Open_.Count > 0, 6000);
            if (ViewerWindows.Open_.LastOrDefault() is { } show) {
                await Front(show);
                await Glide(show, new Point(Wide * 0.95, High * 0.95), 400);
                await Task.Delay(7000);
            }
        }
    }

    // ----- 22: subtitle settings, the choices for one video, and a subtitle file in the explorer -----
    // Files[0]: a video with an .srt beside it.
    static async Task SubtitleOptions(Variant v, string file) {
        string video = Full(v.Files[0]);
        var viewer = await OpenViewer(video, v.At.ElementAtOrDefault(0), paused: true);
        await Glide(viewer, new Point(Wide * 0.4, High * 0.45), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1000);
            await Key(viewer, VK_F1);
            await Until(() => OptionsWindow.OpenForChecks != null, 5000);
            if (OptionsWindow.OpenForChecks is { } options) {
                await Front(options);
                await GoToPage(options, "Make & translate subtitles");
                await Task.Delay(800);
                options.Go("ai.make", null);
                await Settle(options, 600);
                await Glide(options, new Point(Wide * 0.6, High * 0.45), 700);
                await Task.Delay(2400);
                options.Close();
                await Task.Delay(500);
            }
            viewer.Activate();
            await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.28), "Subtitles", "Subtitle options");
            var dialog = await UntilWindow<SubtitleGenDialog>(5000);
            if (dialog != null) {
                await Raise(dialog);
                await Glide(dialog, new Point(dialog.Bounds.Width * 0.5, dialog.Bounds.Height * 0.4), 700);
                await Task.Delay(2600);
                dialog.Close();
                await Task.Delay(500);
            }
            viewer.Activate();
            await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.28), "Subtitles", "Open the subtitle explorer");
            await Until(() => viewer.ExplorerForChecks is { IsVisible: true, RowCountForChecks: > 0 }, 6000);
            if (viewer.ExplorerForChecks is { } explorer) {
                await Raise(explorer);
                await Glide(explorer, new Point(explorer.Bounds.Width * 0.5, explorer.Bounds.Height * 0.4), 700);
                await Task.Delay(1000);
                viewer.Engine?.Command("play");
                await Task.Delay(3000);
            }
        }
    }

    /// <summary>A tile scrolled into view only when it is not (scrolling to it chooses it alone and drops the others).</summary>
    static async Task ShowTile(FolderWindow album, int tile) {
        if (TileSpot(album, tile) is { } spot && OnItsWindow(spot.Surface, spot.At)
            && spot.At.Y > 30 && spot.At.Y < spot.Surface.Bounds.Height - 50) return;
        var all = album.Tiles.Tiles; var keep = album.Tiles.Selected.Select(t => { for (int i = 0; i < all.Count; i++) if (ReferenceEquals(all[i], t)) return i; return -1; }).Where(i => i >= 0).ToList();
        album.Tiles.Reveal(tile);
        await Settle(album, 300);
        if (keep.Count > 1) { album.Tiles.SelectOnly(keep.Contains(tile) ? keep : [.. keep, tile]); await Settle(album, 150); }
    }

    /// <summary>Words put into a box one letter at a time (when the keys did not reach it).</summary>
    static async Task Letters(TextBox box, string words) {
        box.Text = "";
        foreach (char c in words) { box.Text += c; box.CaretIndex = box.Text.Length; await Task.Delay(70); }
    }

    /// <summary>A small window brought in front at its own size, inside the recorded part of the screen.</summary>
    static async Task Raise(Window window) {
        if (!window.IsVisible) window.Show();
        await Settle(window, 200);
        var scale = window.RenderScaling;
        int w = (int)(window.Bounds.Width * scale), h = (int)(window.Bounds.Height * scale);
        int right = (int)(Wide * scale), bottom = (int)(High * scale);
        var p = window.Position;
        if (p.X < 0 || p.Y < 0 || p.X + w > right || p.Y + h > bottom)
            window.Position = new PixelPoint(Math.Max(0, (right - w) / 2), Math.Max(0, (bottom - h) / 2));
        window.Topmost = true;
        await Settle(window, 150);
        window.Activate();
        SetForegroundWindow(Handle(window));
        await Settle(window, 150);
        window.Topmost = false;
    }

    static async Task<T?> UntilWindow<T>(int ms) where T : Window {
        T? found = null;
        await Until(() => (found = AllTops().OfType<T>().LastOrDefault()) != null, ms);
        return found;
    }

    /// <summary>A page of the settings chosen by its name in the list on the left, with the pointer.</summary>
    static async Task GoToPage(OptionsWindow options, string name) {
        var list = options.ContentsForChecks;
        object? item = list.Items.Cast<object>().FirstOrDefault(i => i.ToString()?.StartsWith(name, StringComparison.OrdinalIgnoreCase) == true);
        if (item == null) { Say("      no page: " + name); return; }
        list.ScrollIntoView(item);
        await Settle(options, 400);
        if (list.ContainerFromItem(item) is Control row && row.IsEffectivelyVisible) await Click(row, new Point(Math.Min(60, row.Bounds.Width / 2), row.Bounds.Height / 2), 600);
        else list.SelectedItem = item;
        await Settle(options, 600);
    }

    // ----- 23: work waiting in the queue, started, paused and resumed -----
    // Files: videos to make a part of (each gives one job). At: [part length ms].
    static async Task QueueProgress(Variant v, string file) {
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeOnPress);
        double length = v.At.ElementAtOrDefault(0) > 0 ? v.At[0] : 6000;
        foreach (string f in v.Files) _ = catalog.CutPart(Full(f), new Part(1000, 1000 + length), CutHow.Exact);
        await Task.Delay(1500);
        var queue = QueueWindow.Show(catalog, backdrop, true);
        if (queue == null) { Say("      no queue window"); AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay); return; }
        await Front(queue);
        await Glide(queue, new Point(queue.Bounds.Width * 0.5, queue.Bounds.Height * 0.3), 200);
        await using (var rec = await Recording.Start(queue, file)) {
            await Task.Delay(1800);
            await ClickWords(queue, "Start all", start: true);
            await Task.Delay(2600);
            if (await ClickWords(queue, "Pause")) {
                await Task.Delay(1800);
                await ClickWords(queue, "Resume", start: true);
            }
            await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            await Task.Delay(2000);
        }
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
    }

    // ----- 24: the formulas at the end of the settings, one tuned and set back -----
    // Files[0]: the formulas page (default "Brightness & color"). At: [the number typed].
    static async Task SettingsFormulas(Variant v, string file) {
        var options = new OptionsWindow();
        Harness.Place(options, Wide, High);
        options.Show();
        await Front(options);
        await Glide(options, new Point(Wide * 0.5, High * 0.5), 200);
        await using (var rec = await Recording.Start(options, file)) {
            await Task.Delay(1000);
            await GoToPage(options, "Formulas");
            await Task.Delay(1500);
            await GoToPage(options, v.Files.ElementAtOrDefault(0) ?? "Brightness & color");
            await Task.Delay(1200);
            var tune = await FindSoon(() => options, "Tune numbers", start: true, ms: 3000);
            if (tune != null) {
                tune.BringIntoView();
                await Settle(options, 400);
                await Click(tune, null, 600);
                await Task.Delay(900);
                var box = tune.Parent is Visual parent
                    ? parent.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible) ?? options.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible && b.FindAncestorOfType<StackPanel>()?.Tag is string)
                    : null;
                if (box != null) {
                    string old = box.Text ?? "";
                    // A number from the plan, or half again the one there (at least one more).
                    int target = v.At.Length > 0 && v.At[0] > 0 ? (int)v.At[0]
                        : double.TryParse(old, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double now)
                            ? (int)Math.Max(now + 1, Math.Round(now * 1.5)) : 10;
                    await SetBox(box, target);
                    await Task.Delay(1800);
                    if (await FindSoon(() => options, "Reset", start: true, ms: 1000) is { } reset) await Click(reset, null, 500);
                    else { await Click(box, null, 400); box.SelectAll(); await Type(options, old); await Key(options, VK_RETURN); }
                }
            }
            await Glide(options, new Point(Wide * 0.65, High * 0.5), 700);
            await Task.Delay(2200);
        }
    }

    // ----- 25: subtitles made and translated while the video plays (a local stand-in service, nothing leaves the PC) -----
    // Files[0]: a video. Files[1..]: the English lines the stand-in gives back, in turn.
    static async Task FastTranslation(Variant v, string file) {
        // A video with a Spanish subtitle beside it (written for the demo). The translation is answered by a server on this
        // computer (no paid service is asked): the lines given in the plan come back as the English lines.
        string video = Full(v.Files[0]);
        string ffmpeg = TestMedia.Ffmpeg()!;
        var lines = v.Files.Skip(1).ToArray();
        using var server = new SubtitleMakeCheck.Server(ffmpeg);
        int said = 0;
        server.Reset(sttDelay: 300, chatDelay: 900);
        // (Reset clears the answer: given after it.) Each Spanish line is answered by its English line, in order.
        server.Translate = t => lines.Length == 0 ? "…" : lines[(Interlocked.Increment(ref said) - 1) % lines.Length];
        AlbumPlayer.Windows.RateLimits.Scale = 0.2;
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "local");
        try {
            var viewer = await OpenViewer(video, 0, paused: false);
            await Glide(viewer, new Point(Wide * 0.4, High * 0.45), 200);
            await using (var rec = await Recording.Start(viewer, file)) {
                await Task.Delay(2600);
                await ViewerMenu(viewer, new Point(Wide * 0.35, High * 0.28), "Subtitles", "Open the subtitle explorer");
                // (A pointer that slid off the submenu leaves it shut: the menu is opened once more.)
                if (!await Until(() => viewer.ExplorerForChecks is { IsVisible: true }, 3000)) {
                    await CloseMenus();
                    await ViewerMenu(viewer, new Point(Wide * 0.3, High * 0.22), "Subtitles", "Open the subtitle explorer");
                }
                if (!await Until(() => viewer.ExplorerForChecks is { IsVisible: true }, 5000)) { Say("      no subtitle explorer"); return; }
                var explorer = viewer.ExplorerForChecks!;
                await Raise(explorer);
                await Task.Delay(1200);
                if (typeof(SubtitleExplorerWindow).GetField("aiSub", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(explorer) is Button ai) {
                    await Click(ai, null, 600);
                    await Task.Delay(900);
                    // The second line of the small menu under the button: "Translate to English".
                    await Glide(ai, new Point(70, ai.Bounds.Height + 71), 600);
                    await Task.Delay(400);
                    Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
                    if (!await Until(() => server.Batches > 0 || viewer.Catalog.IsTranslatingSubtitle(viewer.Status.Subtitle?.Path ?? ""), 2500)) {
                        Say("      the menu line was not hit: run by the app");
                        typeof(SubtitleExplorerWindow).GetMethod("RunAiSubtitle", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(explorer, [SubtitleAiMode.ToEnglish]);
                    }
                }
                await Until(() => server.Batches > 0, 8000);
                if (explorer.IsVisible) await Glide(explorer, new Point(explorer.Bounds.Width * 0.6, explorer.Bounds.Height * 0.55), 700);
                await Until(() => viewer.Status.Subtitle?.Cues.FirstOrDefault()?.Text is { } t && lines.Contains(t), 20000);
                await Task.Delay(2500);
                if (explorer.IsVisible) explorer.Close();
                await Glide(viewer, new Point(Wide * 0.85, High * 0.2), 600);
                await Task.Delay(3500);
            }
            Say($"      mock: chat batches {server.Batches}, shown {viewer.Status.Subtitle?.Path}");
        } finally {
            AlbumPlayer.Windows.RateLimits.Scale = 1;
            AppState.Change(AppSettings.SubAiProvider, AppSettings.SubAiProvider.Default);
        }
    }
}
