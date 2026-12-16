using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

// The pictures of the README beyond the Store's set: the player with its thumbnails, a part of a video marked, tags,
// similar photos, faces, the queue and two chapters of the settings.
public static partial class StorePictures {
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static async Task<FolderWindow> Album(Catalog catalog, CorePlace place, int tile) {
        catalog.Jobs.ClearFinished();
        var window = new FolderWindow(catalog, place);
        Harness.Place(window, Wide, High);
        window.Tiles.TileSize = tile;
        window.Show();
        await Settle(window, 400);
        await Until(() => window.Tiles.IsSettled);
        await Settle(window, 400);
        return window;
    }

    // 15. Two topic folders on one page, as Ctrl+click in the tree puts them together: both in the address bar, the files of both in the grid.
    static async Task TogetherPicture(Catalog catalog, string first, string second, string name) {
        var window = await Album(catalog, CorePlace.Folder(first), GridRules.DefaultTile);
        window.ToggleTogetherForChecks(second);
        await Settle(window, 600);
        await Until(() => window.Tiles.IsSettled);
        await Settle(window, 600);
        await Take(window, name);
        window.Close();
    }

    // Which files show in each picture, written to "shown.txt" beside the pictures ("3 album | file name"): the list of the
    // Pexels authors is made from it, so that it names only what is seen.
    static void Shown(string name, IEnumerable<string?> paths) {
        var names = paths.Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.GetFileName(p!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return;
        string file = Path.Combine(OutFolder, Path.GetDirectoryName(name) ?? "", "shown.txt");
        File.AppendAllLines(file, names.Select(n => Path.GetFileName(name) + " | " + n));
    }

    // The tiles of an album window whose pictures are at least a tenth inside the grid's room on the screen.
    static List<string?> TilesShown(FolderWindow window) {
        var grid = window.Tiles;
        var found = new List<string?>();
        var boxOf = typeof(TileGrid).GetMethod("PictureBoxOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (boxOf == null || grid.DrawingSurface.TransformToVisual(window) is not { } toWindow || grid.TransformToVisual(window) is not { } gridToWindow) return found;
        var room = new Avalonia.Rect(grid.Bounds.Size).TransformToAABB(gridToWindow);
        for (int i = 0; i < grid.Tiles.Count; i++) {
            RectD box;
            try { box = (RectD)boxOf.Invoke(grid, [i])!; } catch (System.Reflection.TargetInvocationException) { continue; }
            if (box.Width <= 0 || box.Height <= 0) continue;
            var drawn = new Avalonia.Rect(box.X, box.Y, box.Width, box.Height).TransformToAABB(toWindow);
            var both = drawn.Intersect(room);
            if (both.Width * both.Height > 0.1 * drawn.Width * drawn.Height) found.Add(grid.Tiles[i].Path);
        }
        return found;
    }

    static ViewerItem ItemOf(Media m) => new(m.Path, Path.GetFileName(m.Path), FileKinds.Of(m.Path), new FileInfo(m.Path).Length);

    // The controls of the player shown, as the mouse at the bottom of the picture shows them.
    static async Task ShowControls(ViewerWindow viewer) {
        viewer.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, 900, (int)(High * viewer.RenderScaling - 90), 0, false));
        await Settle(viewer, 700);
        viewer.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, 902, (int)(High * viewer.RenderScaling - 92), 0, false));
        await Settle(viewer, 400);
    }

    static async Task CloseViewer(ViewerWindow viewer) {
        var ended = viewer.Engine!.Ended;
        viewer.Close();
        await Task.WhenAny(ended, Task.Delay(4000));
    }

    // 2. The player: the file has others before and after it, and thumbnails of its own in the right column.
    static async Task PlayerPicture(Catalog catalog, Media player, List<Media> videos, string name) {
        var others = videos.Where(v => v != player).ToList();
        var items = others.Take(1).Append(player).Concat(others.Skip(1).Take(3)).Select(ItemOf).ToList();
        var viewer = ViewerWindows.Open(catalog, items, items.FindIndex(i => i.Path == player.Path), null)!;
        Harness.Place(viewer, Wide, High);
        await Until(() => viewer.Status is { Showing: true } s && s.PositionMs > Math.Min(4200, player.LengthMs * 0.7));
        viewer.Engine!.Command("play");
        await Task.Delay(400);
        await ShowControls(viewer);
        Shown(name, [player.Path]);
        await Take(viewer, name);
        await CloseViewer(viewer);
    }

    // 7. A part of the video set with [Set a part] twice, the controls shown: the part on the playback bar and the note
    // in the corner that says what can be done with it.
    static async Task EditPicture(Catalog catalog, Media video, string name) {
        var viewer = ViewerWindows.Open(catalog, [ItemOf(video)], 0, null)!;
        Harness.Place(viewer, Wide, High);
        await Until(() => viewer.Status is { Showing: true } s && s.PositionMs > 300);
        var engine = viewer.Engine!;
        engine.SetPaused(true);
        await Until(() => viewer.Status.Paused);
        double from = Math.Min(EditFrom, video.LengthMs * 0.3), to = Math.Min(EditTo, video.LengthMs * 0.7), at = Math.Min(EditAt, video.LengthMs * 0.9);
        engine.Seek(from); await Task.Delay(700); engine.Command("partCycle");
        engine.Seek(to); await Task.Delay(700); engine.Command("partCycle");
        engine.Seek(at); await Task.Delay(900);
        await ShowControls(viewer);
        Shown(name, [video.Path]);
        await Take(viewer, name);
        engine.Command("partCycle");
        await CloseViewer(viewer);
    }

    // 4. Making a thumbnail, three cells wide.
    static async Task ThumbnailPicture(Catalog catalog, Media video, string name) {
        var make = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = video.Path, SceneMs = Math.Min(3000, video.LengthMs * 0.7) }, null, null)!;
        Harness.Place(make, Wide, High);
        await Until(() => make.Status.Cover != null && make.PaneForChecks.IsOn);
        make.Engine!.FrameFill(3);
        // (Until the video's first scene the viewer says '여는 중…', and the grid's preview is still empty.)
        if (!await Until(() => make.Engine!.StatusLineForChecks != ViewerTexts.Loading.Now && make.PaneForChecks.PeekPictureForChecks, 30000))
            Say($"      the thumbnail panel: still '{make.Engine!.StatusLineForChecks}', preview {(make.PaneForChecks.PeekPictureForChecks ? "there" : "empty")}");
        await Settle(make, 1500);
        await NoHalfRows(make.PaneForChecks.SideForChecks, make);
        await Settle(make, 400);
        Shown(name, [video.Path]);
        await Take(make, name);
        make.PaneForChecks.Off();
        make.Engine!.EndCover(false);
        await Task.Delay(300);
        await CloseViewer(make);
    }

    // 11. Tags: a few tiles chosen in a topic's folder, some tags already on them, and the window that puts tags on.
    static async Task TagsPicture(Catalog catalog, string folder, bool korean, string name) {
        var window = await Album(catalog, CorePlace.Folder(folder), GridRules.DefaultTile);
        var tiles = window.Tiles.Tiles;
        if (tiles.Count < 3) { Say("      too few tiles for the tags"); window.Close(); return; }
        string Word((string Ko, string En) t) => korean ? t.Ko : t.En;
        // Every tag is known; the first two are on the chosen tiles, the others on one other tile each.
        var chosen = new[] { tiles[0], tiles[1], tiles[2] };
        await catalog.SetTag(chosen, Word(Tags[0]), true);
        await catalog.SetTag(chosen, Word(Tags[1]), true);
        for (int i = 2; i < Tags.Length; i++) await catalog.SetTag([tiles[Math.Min(tiles.Count - 1, 2 + i)]], Word(Tags[i]), true);
        await catalog.RecordsLineForChecks;
        window.Tiles.SelectForChecks(0, 1, 2);
        await Settle(window, 400);
        var tagWindow = TagWindow.Open(window, catalog, window.Tiles.Selected);
        await Settle(tagWindow, 600);
        await Settle(window, 300);
        await Take(window, name);
        tagWindow.Close();
        window.Close();
    }

    // 9. Similar photos: the folder of photo shoots looked through, and two nearly-the-same photos side by side.
    static async Task SimilarPicture(Catalog catalog, string folder, string name) {
        var window = new FolderWindow(catalog, CorePlace.Similar);
        Harness.Place(window, Wide, High);
        FolderWindows.Track(window);
        window.Show();
        await Settle(window, 400);
        var search = catalog.Similar;
        search.Folders.Clear();
        search.AddFolder(folder);
        search.Start(quick: false);
        await Until(() => !search.Busy && !search.Grouping, 180000);
        search.ShowNear = true;
        search.ViewChanged();
        await Settle(window, 600);
        Say($"      similar: {search.Exact.Count} exact and {search.Near.Count} nearly-the-same groups");
        if (search.Near.Count == 0) { Fail("no nearly-the-same photos"); window.Close(); return; }
        var group = search.Near.OrderByDescending(g => g.Files.Count).First();
        var compare = SimilarCompareWindow.Open(window, catalog, group, null, null);
        Harness.Place(compare, Wide, High);
        await Until(() => compare.ReadyForChecks, 15000);
        await Settle(compare, 600);
        Shown(name, group.Files.Select(f => f.Path));
        await Take(compare, name);
        compare.Close();
        window.Close();
    }

    // 10. Faces: the window that finds the faces in the tile pictures, after it has looked at them all.
    static async Task FacesPicture(Catalog catalog, string folder, string name) {
        FaceSearch.ModelFolder = FaceCheck.Models;
        await FaceCheck.Tiles(catalog, folder);
        var album = await Album(catalog, CorePlace.Folder(folder), GridRules.DefaultTile);
        var w = FaceWindow.Open(catalog, album);
        Harness.Place(w, Wide, High);
        await Until(() => !w.SearchForChecks.Loading && !w.SearchForChecks.Busy && !w.GroupingForChecks, 120000);
        Say($"      faces: {w.SearchForChecks.Pictures} pictures to look at, problem: {w.SearchForChecks.Problem ?? "none"}, models: {w.SearchForChecks.Available}; {w.StatusForChecks}");
        Click(w.StartForChecks);
        await Until(() => w.SearchForChecks.Busy || w.SearchForChecks.Loading || w.SearchForChecks.Done > 0, 10000);
        await Until(() => !w.SearchForChecks.Loading && !w.SearchForChecks.Busy && !w.GroupingForChecks, 900000);
        await Until(() => w.GroupsForChecks.Count > 0, 30000);
        await Until(() => w.PicturesForChecks.CountForChecks >= 8, 15000);
        w.ScrollerForChecks.Offset = default;
        await Settle(w, 800);
        Say($"      faces: {w.GroupsForChecks.Count} groups, {w.SinglesForChecks.Count} alone; {w.StatusForChecks}");
        // (The album that opened it is moved off the screen: the picture puts the app's other windows that overlap it on top, as
        // it does for lists, and the album was drawn over the face window.)
        album.Position = new PixelPoint(w.Position.X + 20000, w.Position.Y);
        w.Activate();
        await Settle(w, 400);
        // Only the groups that show in the picture (card i is group i): the list also makes the cards just below the window.
        var cards = w.ListForChecks.Cards;
        var groups = w.GroupsForChecks;
        var seen = new List<string?>();
        double room = w.ScrollerForChecks.Bounds.Height;
        for (int i = 0; i < Math.Min(cards.Count, groups.Count); i++)
            if (cards[i].Made is { } card && card.TranslatePoint(default, w.ScrollerForChecks) is { } at && at.Y + 60 < room && at.Y + card.Bounds.Height > 0)
                seen.AddRange(groups[i].Faces.Select(f => (string?)f.Picture.Place.Path));
        Say($"      faces in the picture: {seen.Count}");
        Shown(name, seen);
        await Take(w, name);
        w.Close();
        album.Close();
    }

    // 12. The queue: a few big videos being copied to a backup folder, paused part of the way.
    static async Task QueuePicture(Catalog catalog, List<Media> files, string backup, string name) {
        var engine = catalog.Files;
        if (engine == null || files.Count == 0) { Say("      no queue picture"); return; }
        Directory.CreateDirectory(backup);
        var sent = await engine.Enqueue(new TransferRequest { Items = files.Select(f => new TransferItem { From = f.Path, TargetFolder = backup }).ToList(), Copy = true });
        await Task.Delay(1500);
        if (sent.Batch is { } batch) engine.Pause(batch);
        // (Only the copy: a finished face search from before was listed above it. The window as high as what it shows.)
        catalog.Jobs.ClearFinished();
        var window = QueueWindow.Show(catalog, null, true);
        if (window == null) { Fail("no queue window"); return; }
        Harness.Place(window, 900, 390);
        await Settle(window, 1200);
        await Take(window, name);
        window.Close();
        if (sent.Batch is { } b) engine.Resume(b);
        await Until(() => !engine.Busy, 300000);
    }

    // 13, 14. A chapter of the settings.
    static async Task OptionsPicture(string chapter, string? setting, string name) {
        var window = OptionsWindow.Open(null, chapter, setting);
        Harness.Place(window, Wide, High);
        await Settle(window, 900);
        await Take(window, name);
        window.Close();
        await Task.Delay(300);
    }
}
