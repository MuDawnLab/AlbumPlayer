using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class CoverFlowCheck {
    static async Task NearEnd(string folder) {
        var grid = new TileGrid();
        var window = new Window { Content = grid };
        Place(window, 960, 663);
        window.Show();
        try {
            await Settle(window);
            Tile Item(int i, string? name = null) => new() {
                Folder = folder, File = new FileEntry { Name = name ?? i + ".jpg" }, Family = i,
            };
            var list = Enumerable.Range(0, TileGrid.SyncLimit + 200).Select(i => Item(i)).ToList();
            grid.SetTiles(list, true, place: 1);
            if (!await Until(() => grid.LayoutIsCurrent)) throw new InvalidOperationException("large grid");
            int at = list.Count - grid.Columns - 3;
            grid.Reveal(list.Count - 1);
            grid.Reveal(at);
            var start = grid.Offset;
            var changed = list.ToList();
            var renamed = changed[at] = Item(at, "A.jpg");
            grid.Renaming(list[at].Path, renamed.Path);
            grid.SetTiles(changed, false, place: 1);
            Check(grid.Focused == renamed && grid.Selected.SingleOrDefault() == renamed &&
                grid.Offset == start && grid.Layout.IndexOf(at) == at, "renaming keeps selection, focus and place near the last row");
            grid.Reveal(at);
            grid.HandleKey(Key.Right, KeyModifiers.Shift);
            var gone = grid.Selected.ToHashSet();
            grid.ChooseNextAfter(gone.Contains);
            grid.SetTiles(changed.Where(t => !gone.Contains(t)).ToList(), false, place: 1);
            Check(grid.SlidingForChecks && grid.Focused == changed[at + 2] && grid.WholeInViewForChecks(at),
                "a range slides shut in a large list and the following tile is chosen");
            grid.HandleKey(Key.Right, KeyModifiers.None);
            Check(grid.Focused == changed[at + 3], "right arrow follows visual order after removal");
            grid.ScrollForChecks(grid.Layout.RowTop(grid.Layout.Rows / 2));
            var top = grid.TopTile;
            grid.SetTiles(grid.Tiles.Skip(grid.Columns).ToList(), false, place: 1);
            Check(grid.TopTile == top, "removing a row above the viewport keeps the same row at the top");
            var one = new CoverRecord { Id = 71, ItemId = 7, Width = 540, Height = 960, SceneMs = 5000 };
            Tile Scene(long id, int number, int count) => new() { Folder = folder, File = new FileEntry { Name = "a.mp4" }, Family = 7,
                Cover = one with { Id = id, Width = id == 72 ? 1620 : 540 }, CoverNumber = number, CoverCount = count };
            Tile[] pair = [Item(1), Scene(71, 1, 2), Scene(73, 2, 2), Item(2), Item(3)];
            Tile[] trio = [pair[0], Scene(71, 1, 3), Scene(72, 2, 3), Scene(73, 3, 3), pair[3], pair[4]];
            grid.SetTiles(pair, true, place: 2);
            await Settle(window);
            grid.SetTiles(trio, false, place: 2);
            Check(grid.Layout.IndexOf(2) == 2 && grid.Layout.PlacementOf(2).Span == 3 &&
                grid.Layout.IndexOf(3) == 3, "a new scene joins its video, including its own width");
            grid.Reveal(2);
            grid.ChooseNextAfter(t => t.Cover?.Id == 72);
            grid.SetTiles(pair, false, place: 2);
            Check(grid.SlidingForChecks && grid.Focused == pair[2], "removing the wide middle scene selects the third scene");
            grid.SetTiles(trio, false, place: 2);
            Check(grid.Layout.IndexOf(2) == 2 && grid.Focused == trio[3], "restoring the middle scene preserves its location and the selected neighbor");
        } finally { window.Close(); }
    }

    static async Task FacePositions(FolderWindow album, Catalog catalog, string photo) {
        var window = FaceWindow.Open(catalog, album);
        Place(window, 960, 663);
        try {
            await Until(() => !window.SearchForChecks.Loading && !window.GroupingForChecks);
            var (rows, faces) = FaceCheck.Made(80, 2, 11, 0.3);
            var pictures = faces.Select((face, i) => {
                var p = new FacePicture { Kind = FacePictureKind.Tile, Current = true, Id = i + 1, File = photo, Name = i + ".jpg" };
                p.Faces.Add(new FaceInfo { Picture = p, Row = face.Row, X = i % 5 * 0.15f, Y = i % 4 * 0.2f,
                    W = 0.2f, H = 0.2f, Score = 0.9f, Name = i < 24 ? "A" : "B" });
                return p;
            }).ToList();
            window.SearchForChecks.UseForChecks(pictures, rows);
            if (!await Until(() => window.GroupsForChecks.Count >= 2)) throw new InvalidOperationException("no groups");
            await Settle(window);
            window.ScrollerForChecks.Offset = window.ScrollerForChecks.Offset.WithY(27);
            await Settle(window);
            var grid = window.GetVisualDescendants().OfType<FaceGrid>().First(g => g.FacesForChecks.Count > 2);
            var slots = grid.FacesForChecks.ToArray();
            var before = window.ScrollerForChecks.Offset;
            string label = FaceTexts.No.Format(slots[0].Name!);
            grid.ClickForChecks(1);
            await Settle(window);
            await Snap(window, "scene-faces-chosen");
            window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(window, 300);
            Check(slots[1].IsNot(slots[0].Name!) && grid.FacesForChecks.SequenceEqual(slots) &&
                before == window.ScrollerForChecks.Offset, "an excluded face keeps all other slots and the scroll position");
            grid.ClickForChecks(1);
            Check(window.ChosenForChecks.Count == 0, "the empty face slot is inert");
            grid.ClickForChecks(2);
            Check(window.ChosenForChecks.Contains(slots[2]), "the next slot selects the same face");
            await Snap(window, "scene-faces-after");
            Check(FaceSearch.ChildrenForChecks == 0, "only synthetic face records, no detector");
        } finally { window.Close(); }
    }

    public static async Task Scenes() {
        if (TestMedia.RealFile("17711111_1920_1080_25fps.mp4") is not { } video ||
            TestMedia.RealFile("1940532_5472_3648.jpg") is not { } photo ||
            TestMedia.Ffmpeg() is not { } ffmpeg || TestMedia.Ffprobe() is not { } ffprobe) {
            Fail("coverscenes needs the video, photo and FFmpeg");
            return;
        }
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "media"), data = Path.Combine(root, "data");
        string path = Path.Combine(folder, "1.mp4"), still = Path.Combine(folder, "2.jpg");
        ErrorLog.Use(data);
        string before = await Task.Run(() => {
            Directory.CreateDirectory(folder);
            File.Copy(photo, still);
            void Make(string name, string args) {
                var (exit, _, error) = Ffmpeg.Run(ffmpeg, "-v error -nostdin " + args + " " + Ffmpeg.Quote(Path.Combine(folder, name)), 60000);
                if (exit != 0) throw new IOException(error);
            }
            Make("1.mp4", "-stream_loop 3 -i " + Ffmpeg.Quote(video) + " -an -c copy");
            const string pattern = "-f lavfi -i testsrc2=size=240x160:rate=10:duration=2";
            Make("3.gif", pattern);
            Make("4.webp", pattern + " -c:v libwebp_anim -loop 0");
            Make("5.mp4", pattern + " -c:v mpeg4");
            return Fingerprint(folder);
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight)
            .With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        await NearEnd(folder);
        var place = AlbumPlayer.Core.Place.Folder(folder);
        var opened = await MadeUp.Open(data, place, c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeWhenClosed);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        try {
            var list = new List<ViewerItem> { new(path, "1.mp4", MediaKind.Video), new(still, "2.jpg", MediaKind.Photo) };
            ViewerWindow Direct() {
                var made = ViewerWindows.Open(catalog, list, 0, null)!;
                made.StandAlone();
                Place(made, 960, 663);
                return made;
            }
            var viewer = Direct();
            if (!await Until(() => viewer.Status is { Showing: true, Motion: true })) throw new InvalidOperationException("video");
            var engine = viewer.Engine!;
            var strip = viewer.StripForChecks;
            await Settle(viewer);
            await Snap(viewer, "scene-alone-empty");
            async Task<CoverRecord> Keep(int moment, int light) {
                var prior = viewer.LastCoverForChecks;
                engine.Seek(moment);
                engine.SetAdjust(0, light);
                if (!await Until(() => viewer.Status.PositionMs >= moment - 40 && !viewer.Status.Paused &&
                    viewer.Status.Adjust.Brightness == light)) throw new InvalidOperationException("playback adjustment " + viewer.Status.Adjust);
                engine.Command("makeCover");
                if (!await Until(() => viewer.LastCoverForChecks != prior, 30000) || viewer.LastCoverForChecks?.Cover is not { } saved)
                    throw new InvalidOperationException("save " + viewer.LastCoverForChecks?.Problem);
                Check(!viewer.Status.Paused && saved.Adjust == viewer.Status.Adjust, $"saved scene {saved.SceneMs} without pausing");
                return saved;
            }
            var first = await Keep(2000, 12);
            if (!await Until(() => FolderWindows.Open_.Count == 1)) throw new InvalidOperationException("first album");
            var album = FolderWindows.Open_.Single();
            Place(album, 960, 663);
            Check(AppState.Settings.UiFlag("albumShown"), "the album is offered on the first save");
            await Settle(viewer);
            Check(strip.IsVisible && strip.CountForChecks == 1, "the first scene appears in the standalone viewer");
            await Snap(viewer, "scene-alone-first");
            album.Close();
            engine.SetSpotMode(true);
            if (!await Until(() => viewer.Status.Spot.Editing)) throw new InvalidOperationException("spot editing");
            var area = engine.AreaSize;
            void Mouse(HostMouse kind, double x, double y) => engine.Mouse(new HostMouseEvent(kind,
                (int)(area.Width * x), (int)(area.Height * y), 0, false));
            Mouse(HostMouse.Move, 0.4, 0.4);
            Mouse(HostMouse.LeftDown, 0.4, 0.4);
            Mouse(HostMouse.Move, 0.6, 0.6);
            Mouse(HostMouse.LeftUp, 0.6, 0.6);
            engine.SetAdjust(1, 22);
            engine.SetSpotMode(false);
            Check(await Until(() => viewer.Status.Spots.Shows && !viewer.Status.Spot.Editing), "a local adjustment was applied");
            var second = await Keep(27000, 35);
            Check(!first.Spots.Shows && second.Spots.Shows, "only the second scene has the local adjustment");
            await Settle(viewer, 400);
            Check(FolderWindows.Open_.Count == 0 && strip.IsVisible && strip.CountForChecks == 2,
                "the second scene appears without reopening the album");
            Check(await Until(() => catalog.Line.Snapshot().Count(e => catalog.Line.WhyOf(e) == MakeTexts.WhileOpen.Now) == 2)
                && !first.HasClip && !second.HasClip, "both stills are ready and both previews are waiting for the viewer to close");
            await Snap(viewer, "scene-alone-two");
            viewer.ToggleFullScreen();
            await Settle(viewer);
            viewer.ToggleFullScreen();
            await Settle(viewer);
            Check(strip.IsVisible && strip.CountForChecks == 2, "the saved strip returns after full screen");
            engine.SetPaused(true);
            await Until(() => viewer.Status.Paused);
            if (strip.CountForChecks == 2) {
                foreach (var scene in new[] { second, first }) {
                    var order = catalog.Model.ShownCoversOf(first.ItemId).Select(c => c.Id).ToList();
                    var button = strip.GetVisualDescendants().OfType<Button>().Where(b => b.Content is StackPanel).ElementAt(order.IndexOf(scene.Id));
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(await Until(() => strip.MarkedForChecks == scene.Id && viewer.Status.Adjust == scene.Adjust && viewer.Status.Spots.Equals(scene.Spots) &&
                        About(viewer.Status.PositionMs, scene.SceneMs!.Value, 40), 3000),
                        $"click restores scene {scene.Id}: {viewer.Status.PositionMs}/{scene.SceneMs}, light {viewer.Status.Adjust.Brightness}/{scene.Adjust.Brightness}");
                }
                engine.SetAdjust(0, 16);
                await Until(() => viewer.Status.Adjust.Brightness == 16);
                strip.ChooseForChecks(1);
                Check(await Until(() => viewer.Status.Adjust.Brightness == 16 && About(viewer.Status.PositionMs, second.SceneMs!.Value, 40)),
                    "an unsaved manual adjustment survives a scene change");
                engine.Command("next");
                Check(await Until(() => viewer.Status is { Index: 1, Showing: true } && !strip.IsVisible), "next photo has no saved scenes");
                engine.Command("previous");
                Check(await Until(() => viewer.Status is { Index: 0, Showing: true } && viewer.Status.Adjust ==
                    catalog.Model.ShownCoversOf(first.ItemId)[0].Adjust), "returning applies the first thumbnail's adjustment");
            }
            viewer.Close();
            await Until(() => ViewerWindows.Open_.Count == 0);
            viewer = Direct();
            await Until(() => viewer.Status.Showing);
            await Settle(viewer);
            Check(viewer.StripForChecks.CountForChecks == 2, "reopening the file directly finds both thumbnails");
            viewer.Close();
            await Until(() => ViewerWindows.Open_.Count == 0);
            album = FolderWindows.Open(place)!;
            Place(album, 960, 663);
            var grid = album.Tiles;
            if (!await Until(() => grid.LayoutIsCurrent && IndexOf(album, second.Id) >= 0)) throw new InvalidOperationException("album");
            await Settle(album);
            await Snap(album, "scene-album-two");
            string Order() => string.Join(",", grid.InOrder.Select(t => t.Name + "/" + t.Cover?.Id));
            Say("order before removal: " + Order());
            int index = IndexOf(album, first.Id);
            grid.Reveal(index);
            album.DeleteCoversForChecks([first.Id]);
            Check(await Until(() => IndexOf(album, first.Id) < 0 && grid.LayoutIsCurrent && IndexOf(album, second.Id) >= 0)
                && grid.Focused?.Cover?.Id == second.Id && grid.SelectedCount == 1,
                $"menu removal selected {grid.Focused?.Name}/{grid.Focused?.Cover?.Id}, count {grid.SelectedCount}, order: " + Order());
            catalog.RestoreCovers([first.Id]);
            await Until(() => IndexOf(album, first.Id) >= 0);
            Check(grid.Layout.IndexOf(IndexOf(album, first.Id)) + 1 == grid.Layout.IndexOf(IndexOf(album, second.Id)),
                "undo restores the scene beside the same video's other thumbnail: " + Order());
            Check(await Until(() => catalog.Model.Cover(second.Id)?.HasClip == true, 60000), "the waiting preview finished after playback ended");
            await Settle(album);
            int secondAt = IndexOf(album, second.Id);
            grid.HoverForChecks(secondAt);
            Check(await Until(() => grid.MovingTileForChecks == secondAt), "the second scene has its own hover preview");
            grid.HoverForChecks(-1);
            await Snap(album, "scene-album-restored");
            var edit = await OpenFromMenu(album, TileOf(album, "1.mp4", first.Id)!, CoverTexts.MenuChange.Now);
            if (edit == null) return;
            Check(catalog.TrashCovers([first.Id]).Count == 0, "the open editor still protects its thumbnail");
            edit.Window.Engine!.FrameTurn(90);
            await edit.Fill(1);
            edit.Window.Engine.Command("zoomIn");
            await Settle(edit.Window, 300);
            var pane = edit.Window.PaneForChecks;
            var part = pane.Column.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content is TextBlock t && t.Text == CoverTexts.Part.Now);
            part.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var band = (ClipPartBand)pane.Band;
            if (!await Until(() => band.IsVisible && band.Part.To > band.Part.From)) throw new InvalidOperationException("clip band");
            var times = band.GetVisualDescendants().OfType<TextBox>().ToArray();
            void TypeTime(int i, string value) {
                times[i].Text = value;
                times[i].RaiseEvent(new KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Key.Enter });
            }
            TypeTime(1, "6");
            TypeTime(0, "4");
            await Settle(edit.Window);
            await Snap(edit.Window, "scene-part");
            Check(About(band.Part.From, 4000, 1) && About(band.Part.To, 6000, 1), "the preview spans 4 to 6 seconds");
            var saved = (await Save(edit))?.Cover;
            Check(saved != null && saved.Id == first.Id && saved.SceneMs == first.SceneMs && saved.ClipFromMs == 4000
                && catalog.Model.Cover(second.Id)?.Spots.Equals(second.Spots) == true, "still time, preview start and other scene stay independent");
            Check(await Until(() => catalog.Model.Cover(first.Id)?.HasClip == true, 60000), "the changed preview completed");
            AppState.Change(AppSettings.LookTurn, "1");
            AppState.Change(AppSettings.LookZoom, "1");
            viewer = Direct();
            await Until(() => viewer.Status.Showing && viewer.StripForChecks.CountForChecks == 2);
            viewer.Engine!.SetPaused(true);
            await Until(() => viewer.Status.Paused);
            viewer.StripForChecks.ChooseForChecks(0);
            Check(await Until(() => viewer.Status.Turn == 90 && viewer.Status.Adjust == first.Adjust),
                $"the turned thumbnail applies its angle ({viewer.Status.Turn})");
            var zoom = viewer.Status.Zoom;
            AppState.Change(AppSettings.LookZoom, "0");
            viewer.StripForChecks.ChooseForChecks(1);
            await Until(() => viewer.Status.Adjust == second.Adjust);
            viewer.StripForChecks.ChooseForChecks(0);
            Check(await Until(() => viewer.Status.Turn == 90 && viewer.Status.Adjust == first.Adjust && viewer.Status.Zoom < zoom),
                $"zoom can be disabled independently of rotation ({zoom} to {viewer.Status.Zoom})");
            AppState.Change(AppSettings.LookTurn, "0");
            viewer.Engine.Command("next");
            await Until(() => viewer.Status is { Index: 1, Showing: true });
            viewer.Engine.Command("previous");
            Check(await Until(() => viewer.Status is { Index: 0, Showing: true, Turn: 0, Zoom: 1 } && viewer.Status.Adjust == first.Adjust),
                "after returning, the disabled turn and zoom stay off while the adjustment is applied");
            viewer.Close();
            await Until(() => ViewerWindows.Open_.Count == 0);
            await catalog.SetTag([TileOf(album, "1.mp4", first.Id)!], "장면", true);
            album.SearchForChecks("#장면");
            Check(await Until(() => grid.Tiles.Count == 2 && grid.Tiles.All(t => t.Cover != null)), "tag search shows both scenes");
            grid.SelectOnly([0, 1]);
            album.DeleteCoversForChecks([first.Id, second.Id]);
            Check(await Until(() => grid.Tiles is [{ Cover: null, Name: "1.mp4" }]), "removing both scenes shows the tagged original");
            catalog.RestoreCovers([first.Id, second.Id]);
            Check(await Until(() => grid.Tiles.Count == 2 && grid.Tiles.All(t => t.Cover != null)), "the two scenes return with their tag");
            album.SearchForChecks("");
            await Until(() => grid.Tiles.Count == 6);
            foreach (string name in new[] { "3.gif", "4.webp", "5.mp4" }) {
                int at = grid.Tiles.ToList().FindIndex(t => t.Name == name);
                grid.Reveal(at);
                await Settle(album);
                grid.HoverForChecks(at);
                Check(await Until(() => grid.MovingTileForChecks == at), "hover moves the original " + name);
                grid.HoverForChecks(-1);
            }
            await FacePositions(album, catalog, still);
            album.View.SetQuery(album.View.Query with { Filter = CoverFilter.Uncovered, Sort = SortKind.Name, Descending = false });
            await Until(() => grid.Tiles.Count == 4);
            var shortPath = Path.Combine(folder, "5.mp4");
            int priorSlot = grid.Layout.IndexOf(grid.Tiles.ToList().FindIndex(t => t.Path == shortPath));
            var run = catalog.QueueAutoCovers([shortPath], 1, true, straight: true);
            Check((await run.Ended).Made == 1 && await Until(() => grid.Tiles.Any(t => t.Path == shortPath && t.Cover != null))
                && grid.InOrder[priorSlot].Path == shortPath, "a new automatic thumbnail stays in place on the uncovered page");
            album.View.SetQuery(album.View.Query with { Filter = CoverFilter.All });
            await Until(() => grid.Tiles.Count == 6);
            string oldPath = Path.Combine(folder, "3.gif"), newPath = Path.Combine(folder, "0.gif");
            var atGif = grid.Tiles.ToList().FindIndex(t => t.Path == oldPath);
            int indexGif = grid.Layout.IndexOf(atGif);
            grid.Reveal(atGif);
            album.View.Renaming(oldPath, newPath);
            grid.Renaming(oldPath, newPath);
            await catalog.Files!.RenameFile(oldPath, "0.gif");
            Check(await Until(() => grid.Focused?.Path == newPath && grid.InOrder[indexGif].Path == newPath), "a renamed file stays selected in its old position");
            album.View.SortAgain();
            Check(await Until(() => grid.InOrder[0].Path == newPath), "sort again uses the new filename");
            await catalog.Files!.RenameFile(newPath, "3.gif");
            Check(before == await Task.Run(() => Fingerprint(folder)), "original files unchanged");
        } finally {
            foreach (var w in ViewerWindows.Open_.ToArray()) w.Close();
            foreach (var w in FolderWindows.Open_.ToArray()) w.Close();
            await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            await Task.Run(() => MadeUp.Remove(root));
        }
    }
}
