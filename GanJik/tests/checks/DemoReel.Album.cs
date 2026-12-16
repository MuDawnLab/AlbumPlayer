using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

public static partial class DemoReel {
    const BindingFlags Own = BindingFlags.NonPublic | BindingFlags.Instance;
    // How many thumbnails this run made for each file.
    static readonly Dictionary<string, int> made = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A thumbnail made off the recording, the way [Make a thumbnail] makes one: that scene, this many cells, this
    /// brightness, and the part of the video it moves in.</summary>
    static async Task MakeCoverNow(string path, double? sceneMs, int cells, int lift = 0, (double FromMs, double Seconds)? part = null) {
        await Listed(path);
        var window = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = path, SceneMs = sceneMs }, null, null);
        if (window == null) { Say("      no thumbnail window for " + path); return; }
        Harness.Place(window, Wide, High);
        if (!await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn, 30000)) { Say("      no frame for " + path); window.Close(); return; }
        window.Engine!.FrameFill(cells);
        if (lift != 0) { window.Engine!.SetAdjust(0, lift); await Task.Delay(400); }
        if (part is { } p) {
            var pane = window.PaneForChecks;
            pane.GetType().GetField("partFrom", Own)!.SetValue(pane, (double?)p.FromMs);
            pane.GetType().GetField("partSeconds", Own)!.SetValue(pane, p.Seconds);
            pane.GetType().GetField("partTouched", Own)!.SetValue(pane, true);
        }
        await Task.Delay(500);
        window.PaneForChecks.Save(false);
        made[path] = made.GetValueOrDefault(path) + 1;
        await Until(() => !ViewerWindows.Open_.Contains(window), 30000);
        await Until(() => catalog.Jobs.Summary().Open == 0, 180000);
    }

    /// <summary>The album on a place, shuffled (or in the order asked), at the recording's size and on top.</summary>
    static async Task<FolderWindow> OpenAlbum(CorePlace place, int tile = 0, bool shuffle = true) {
        catalog.Jobs.ClearFinished();
        var window = new FolderWindow(catalog, place);
        Harness.Place(window, Wide, High);
        if (tile > 0) window.Tiles.TileSize = tile;
        window.Show();
        await Front(window);
        await Until(() => window.Tiles.IsSettled, 30000);
        if (shuffle) {
            typeof(FolderWindow).GetMethod("Shuffle", Own)!.Invoke(window, []);
            await Settle(window, 500);
            await Until(() => window.Tiles.IsSettled, 30000);
        }
        await Settle(window, 800);
        Say($"      album {place}: {window.Tiles.Tiles.Count} tiles, scale {window.RenderScaling}, client {window.ClientSize}, listing {(catalog.Listings.Find(place.Path)?.Files.Count.ToString() ?? "none")}");
        return window;
    }

    static int TileOf(FolderWindow album, string path, int number = 1) {
        var tiles = album.Tiles.Tiles;
        int seen = 0;
        for (int i = 0; i < tiles.Count; i++)
            if (PathText.Same(tiles[i].Path, path) && ++seen == number) return i;
        return -1;
    }

    /// <summary>The middle of a tile's picture, as a point of the grid's drawing surface.</summary>
    static (Visual Surface, Point At)? TileSpot(FolderWindow album, int tile, double fx = 0.5, double fy = 0.5) {
        var grid = album.Tiles;
        var box = (RectD)typeof(TileGrid).GetMethod("PictureBoxOf", Own)!.Invoke(grid, [tile])!;
        if (box.IsEmpty) return null;
        return (grid.DrawingSurface, new Point(box.X + box.Width * fx, box.Y + box.Height * fy));
    }

    static async Task GlideToTile(FolderWindow album, int tile, int ms = 550, double fx = 0.5, double fy = 0.5) {
        if (TileSpot(album, tile, fx, fy) is { } s) await Glide(s.Surface, s.At, ms);
    }

    static Button? StripTile(ViewerWindow viewer, int index) {
        var strip = (CoverStrip)typeof(ViewerWindow).GetField("strip", Own)!.GetValue(viewer)!;
        var list = (List<(CoverRecord Cover, Button Tile)>)typeof(CoverStrip).GetField("tiles", Own)!.GetValue(strip)!;
        return index < list.Count ? list[index].Tile : null;
    }

    // 01: the album full of pictures, shuffled; the pointer rests on a few videos and their thumbnails move.
    // Files: the folder (relative to the library) and then the videos whose tiles the pointer rests on. At[0]: tile size.
    static async Task AlbumOverview(Variant v, string file) {
        string folder = Full(v.Files[0]);
        var hovers = v.Files.Skip(1).Select(Full).ToList();
        // (Every video has its thumbnail by now: made before recording, or by the scenes before this one.)
        var album = await OpenAlbum(CorePlace.Folder(folder), (int)v.At.ElementAtOrDefault(0));
        await Glide(album, new Point(Wide * 0.5, High * 0.12), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1500);
            foreach (string video in hovers) {
                int tile = TileOf(album, video);
                if (tile < 0) continue;
                await GlideToTile(album, tile, 650);
                await Until(() => album.Tiles.MovingTileForChecks == tile, 4000);
                await Task.Delay(2600);
            }
            await Glide(album, new Point(Wide * 0.5, High * 0.08), 500);
            await Task.Delay(1500);
        }
        album.Close();
    }

    // 03: a video with two thumbnails, each at its own time and brightness. Opened from the album by a double click on the
    // second; at the right of the player, a click on the other one moves the time and the brightness together.
    // Files[0]: the video. At: time 1, brightness 1, time 2, brightness 2 (ms, steps of the brightness).
    static async Task SceneReturn(Variant v, string file) {
        string video = Full(v.Files[0]);
        await TwoCovers(video, v);
        var album = await OpenAlbum(CorePlace.Folder(Path.GetDirectoryName(video)!), 0, shuffle: false);
        int tile = TileOf(album, video, 2);
        if (tile < 0) tile = TileOf(album, video, 1);
        if (tile >= 0) await ShowTile(album, tile);
        await Glide(album, new Point(Wide * 0.5, High * 0.1), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1200);
            await GlideToTile(album, tile, 700);
            await Task.Delay(900);
            if (TileSpot(album, tile) is { } s) await DoubleClick(s.Surface, s.At);
            var viewer = await UntilViewer();
            if (viewer == null) { Fail("the player did not open"); return; }
            await Front(viewer);
            await Until(() => StripTile(viewer, 1) != null, 8000);
            await Task.Delay(2500);
            for (int round = 0; round < 2; round++) {
                foreach (int i in new[] { 0, 1 }) {
                    if (StripTile(viewer, i) is not { } b) continue;
                    await Click(b, null, 600);
                    await Task.Delay(2200);
                }
            }
            await Task.Delay(800);
        }
    }

    // 04: the same video's 1/2 and 2/2 in the album: the pointer rests on each and each moves its own scene.
    static async Task SceneHover(Variant v, string file) {
        string video = Full(v.Files[0]);
        await TwoCovers(video, v);
        var album = await OpenAlbum(CorePlace.Folder(Path.GetDirectoryName(video)!), (int)v.At.ElementAtOrDefault(4), shuffle: false);
        int one = TileOf(album, video, 1), two = TileOf(album, video, 2);
        await Glide(album, new Point(Wide * 0.5, High * 0.1), 200);
        await using (var rec = await Recording.Start(album, file)) {
            await Task.Delay(1200);
            foreach (int tile in new[] { one, two, one }) {
                if (tile < 0) continue;
                await GlideToTile(album, tile, 650);
                await Until(() => album.Tiles.MovingTileForChecks == tile, 4000);
                await Task.Delay(3000);
            }
            await Glide(album, new Point(Wide * 0.5, High * 0.1), 500);
            await Task.Delay(1300);
        }
    }

    static async Task TwoCovers(string video, Variant v) {
        if (made.GetValueOrDefault(video) >= 2) return;
        double t1 = v.At.ElementAtOrDefault(0), t2 = v.At.ElementAtOrDefault(2);
        int l1 = (int)v.At.ElementAtOrDefault(1), l2 = (int)v.At.ElementAtOrDefault(3);
        await MakeCoverNow(video, t1, 2, l1, (t1, 3));
        await MakeCoverNow(video, t2, 2, l2, (t2, 3));
    }

    static async Task<ViewerWindow?> UntilViewer() {
        await Until(() => ViewerWindows.Open_.Count > 0, 10000);
        var viewer = ViewerWindows.Open_.LastOrDefault();
        if (viewer != null) await Until(() => viewer.Status is { Showing: true }, 20000);
        return viewer;
    }
}
