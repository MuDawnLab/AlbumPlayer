using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class SelectionCheck {
    static Task<bool> Until(Func<bool> done, int ms = 10000) => MadeUp.Until(done, ms);
    public static async Task Compact() {
        var dir = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        var opened = await MadeUp.Open(Path.Combine(dir, "data"), before: MadeUp.NoDrives);
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        foreach (var scale in new[] { 1.0, 1.5, 2.0 }) {
            Say($"opening at {scale}");
            UiScale.Set(scale);
            var panel = new AiWorkPanel();
            var tree = new TreeBody(new ListBox { ItemsSource = Enumerable.Range(0, 40).ToArray() }, panel);
            var host = new AppWindow { Width = 480, Height = 600, Body = tree };
            host.Show();
            tree.Width = 290 / host.RenderScaling / scale;
            await Settle(host);
            Say("revealing");
            tree.Reveal();
            await Settle(host);
            var help = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Content is TextBlock { Text: "의견 처리와 전송 방법" });
            var box = panel.GetVisualDescendants().OfType<TextBox>().Single(b => b.AcceptsReturn);
            box.Text = "작성 중";
            await Settle(host);
            var before = panel.Bounds;
            for (int i = 0; i < 4; i++) {
                help.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var info = panel.ExplanationForChecks!;
                await Settle(info);
                Check(info.IsVisible && info.Owner == null && info.ShowInTaskbar && panel.Bounds == before && box.Text == "작성 중", $"independent explanation at {scale}, {tree.Bounds.Width * scale * host.RenderScaling} px, pass {i}");
                if (i == 0) {
                    await Snap(host, $"compact-tree-{scale}");
                    await Snap(info, $"compact-info-{scale}");
                }
                info.Close();
                await Frames(host);
            }
            host.Close();
        }
        UiScale.Set(1);
        await Task.Run(() => {
            var samples = TestMedia.RealFolder() is { } folder ? Directory.GetFiles(folder, "*.jpg").Take(5).ToArray() : [];
            if (samples.Length == 0) samples = [TestMedia.Photo("compact.jpg", 320, 320, 3)];
            for (int i = 0; i < 90; i++) File.Copy(samples[i % samples.Length], Path.Combine(dir, $"{i}.jpg"));
        });
        var grid = new TileGrid { TileSize = 110 };
        var window = new AppWindow { Width = 760, Height = 520, Body = grid };
        window.Show();
        await Settle(window);
        var tiles = Enumerable.Range(0, 90).Select(i => new Tile { Folder = dir, File = new FileEntry { Name = $"{i}.jpg", Width = 100, Height = 100, Kind = MediaKind.Photo }, Family = i }).ToList();
        grid.SetTiles(tiles, true, place: 1);
        await Settle(window);
        grid.ScrollForChecks(grid.Layout.RowTop(2));
        Check(await Until(() => grid.MissingInViewForChecks() is { Missing: 0, Failed: 0, InView: > 0 }), "test pictures are visible");
        await Snap(window, "compact-before");
        var offset = grid.Offset;
        int index = grid.Layout.RowStart(3) + 1;
        for (int i = 0; i < 4; i++) {
            var removed = tiles[index];
            var earlier = grid.Layout.BoxOf(index - 1);
            var target = grid.Layout.BoxOf(index);
            grid.ChooseNextAfter(t => t == removed);
            tiles = tiles.Where(t => t != removed).ToList();
            grid.SetTiles(tiles, false, place: 1);
            grid.SetTiles(tiles, false, place: 1);
            Check(grid.SlidingForChecks && grid.Offset == offset && earlier == grid.Layout.BoxOf(index - 1) && target == grid.Layout.BoxOf(index), $"gap closed with animation, same scroll and earlier tiles, pass {i}");
            await Frames(window);
            if (i == 0) await Snap(window, "compact-during");
        }
        await Settle(window, 300);
        Check(!grid.SlidingForChecks && grid.Offset == offset, "slide finished without scrolling");
        await Snap(window, "compact-grid");
        window.Close();
        await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
        AppState.UseForChecks((AppPaths?)null);
        AppState.UseForChecks(SettingsSnapshot.Empty);
        MadeUp.Remove(dir);
    }

    public static async Task Run() {
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "selection-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(root, "media"), data = Path.Combine(root, "data");
        string sample = Path.Combine(media, "sample.mp4"), still = Path.Combine(media, "photo.jpg");
        await Task.Run(() => {
            Directory.CreateDirectory(media);
            var files = Environment.GetEnvironmentVariable("ALBUM_SELECTION_EXAMPLES");
            File.Copy(files == null ? TestMedia.Videos()[0] : Directory.GetFiles(files, "*.mp4").First(), sample);
            File.Copy(files == null ? TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3) : Directory.GetFiles(files, "*.jpg").First(), still);
            string scan = Path.Combine(root, "scan.mp4");
            string tool = TestMedia.Ffmpeg()!;
            var test = AlbumPlayer.Media.Ffmpeg.Run(tool, "-v error -f lavfi -i color=black:s=240x120:d=1 -f lavfi -i color=white:s=240x120:d=1 -f lavfi -i anullsrc=d=2 -filter_complex [0:v][1:v]concat=n=2:v=1:a=0[v] -map [v] -map 2:a -c:v mpeg4 " + AlbumPlayer.Media.Ffmpeg.Quote(scan));
            Check(test.ExitCode == 0, "created a silent clip with one second of black");
            var marks = AlbumPlayer.Media.VideoAnalysis.Scan(scan, true, 2000, SettingsSnapshot.Empty, default, Path.GetDirectoryName(tool));
            Check(marks.Any(x => x.Kind == VideoMarkKind.Black) && marks.Any(x => x.Kind == VideoMarkKind.Scene) &&
                marks.Any(x => x.Kind == VideoMarkKind.Quiet), "black, scene and silence markers: " + string.Join(", ", marks));
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        catalog.BinForChecks = EditCheck.SimulatedBin(root);
        AppState.UseForChecks(opened.Paths);
        ErrorLog.Use(data);
        catalog.SaveLocalCrop(still, null);
        await Task.Run(() => catalog.UseToolsForChecks(TestMedia.Ffmpeg(), TestMedia.Ffprobe()));
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        FolderWindow? folder = null;
        try {
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeOnPress);
            AppState.Change(AppSettings.MakeRestAbove, 100);
            var playing = new object();
            catalog.Playing.Set(playing, true, sample, true);
            foreach (bool straight in new[] { false, true }) {
                var job = catalog.Jobs.Start(JobKind2.Make, "selection", doing: "test");
                var entry = catalog.Line.Add(job, true, "selection", () => sample, straight: straight);
                var asked = catalog.Line.Take(entry, job.Stop);
                if (!straight) {
                    Check(!asked.IsCompleted, "press mode waits for Start all");
                    catalog.Line.StartAll();
                }
                using (await asked.WaitAsync(TimeSpan.FromSeconds(5))) {
                    Check(MakeLine.LastPiCap > 0 && MakeLine.LastPiCap <= AppState.Settings.Get(AppSettings.PressCpu),
                        "limited CPU during playback, direct request = " + straight);
                    catalog.Playing.Set(playing, false);
                    Check(MakeLine.LastPiCap == 0, "no limit after pausing");
                }
                catalog.Line.Leave(entry);
                job.Done();
                catalog.Playing.Set(playing, true, sample, true);
            }
            catalog.Playing.Set(playing, false);
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeWhenClosed);
            var originals = await Task.Run(() => {
                var paths = new[] { Path.Combine(root, "one.bin"), Path.Combine(root, "two.bin") };
                foreach (var path in paths) File.WriteAllText(path, Path.GetFileName(path));
                return paths;
            });
            var report = await catalog.RecycleOriginals(originals, undoable: true);
            Check(report?.Recycled.Count == 2 && catalog.Files!.LastUndo?.Bin.Count == 2, "two temporary originals, one Recycle Bin undo");
            if (catalog.Files!.LastUndo?.Bin.Count == 2) {
                await catalog.Files.UndoLast();
                Check(await Task.Run(() => originals.All(p => File.ReadAllText(p) == Path.GetFileName(p))), "both originals restored");
            }
            string clip = Path.Combine(root, "scan.mp4");
            var scan = await catalog.FindGaps(clip, true, 2000).WaitAsync(TimeSpan.FromSeconds(20));
            var savedMarks = await catalog.ReadSelection(clip);
            Check(scan?.Count == 3 && savedMarks.Marks.SequenceEqual(scan), "queue scan and persisted ranges");
            var edit = new VideoEdit { Crop = new CropFraction(0.1, 0, 0.8, 1), Removed = [] };
            var crop = await catalog.CropOriginal(clip, edit, _ => { }, _ => { });
            Check(crop.Replaced, "temporary original replaced after encoding: " + crop.Made.Trouble + " " + crop.Why);
            if (crop.Replaced && crop.Made.File is { } now) {
                var undo = await catalog.UndoSwap(now);
                Check(undo.Item1, "cropped original restored");
            }
            var items = new List<ViewerItem> {
                new(sample, "sample.mp4", MediaKind.Video), new(still, "photo.jpg", MediaKind.Photo),
            };
            folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(media));
            folder.Show();
            await Settle(folder, 400);
            var batch = new BatchNamesWindow([sample, still]);
            batch.Show();
            await Settle(batch, 300);
            await Snap(batch, "selection-batch");
            batch.Close();
            var feedback = new Window { Width = 480, Height = 440, Content = new AlbumPlayer.App.Folder.AiWorkPanel() };
            feedback.Show();
            await Settle(feedback, 240);
            await Snap(feedback, "selection-feedback");
            feedback.Close();
            var viewer = ViewerWindows.Open(catalog, items, 0, folder)!;
            Harness.Place(viewer, 1138, 663);
            Check(await Until(() => viewer.Status is { Showing: true, Index: 0, AreaAvailable: true }), "video can be cropped");
            viewer.Engine!.SetPaused(true);
            await Task.Delay(400);
            AppState.Change(AppSettings.IdlePointer, 1);
            viewer.Run("fullScreen");
            await Task.Delay(300);
            viewer.Engine.Mouse(new HostMouseEvent(HostMouse.Move, 250, 210));
            Check(await Until(() => viewer.Engine.HiddenForChecks, 3500), "still pointer hidden in full screen");
            viewer.Engine.Mouse(new HostMouseEvent(HostMouse.Move, 255, 215));
            Check(await Until(() => !viewer.Engine.HiddenForChecks), "pointer restored on movement");
            AppState.Change(AppSettings.IdlePointer, 0);
            await Task.Delay(1100);
            Check(!viewer.Engine.HiddenForChecks, "zero idle delay keeps pointer visible");
            viewer.Run("fullScreen");
            await Task.Delay(300);
            viewer.OpenControlsForChecks(new PixelPoint(viewer.Position.X + 200, viewer.Position.Y + 150));
            var controls = viewer.ControlsForChecks!;
            await Settle(viewer, 320);
            await Snap(controls.WindowForChecks!, "selection-menu");
            controls.Close();
            viewer.Run("selectRange");
            Check(await Until(() => viewer.Status.PartEndMs != null && viewer.TimesForChecks != null), "both handles on first click");
            if (viewer.TimesForChecks is { } range) {
                await Settle(range, 300);
                await Snap(range, "selection-times");
                viewer.Engine.SetEdge(true, 100);
                Check(await Until(() => viewer.Status.PartStartMs == 100), "entered 0.1 seconds");
                range.Close();
            }
            await ViewerChecks.Save(viewer, "selection-handles");
            viewer.Run("partClear");
            viewer.Run("areaEdit");
            Check(await Until(() => viewer.Status.AreaEditing && viewer.Status.Area != null), "whole video selected");
            await ViewerChecks.Save(viewer, "selection-video");
            viewer.Run("areaEdit");
            viewer.Run("next");
            Check(await Until(() => viewer.Status is { Index: 1, Showing: true, AreaAvailable: true }), "photo loaded");
            viewer.Run("areaEdit");
            Check(await Until(() => viewer.Status.AreaEditing && viewer.Status.Area != null), "whole photo selected");
            await ViewerChecks.Save(viewer, "selection-photo");
            viewer.Engine.AreaRatio(1);
            await Task.Delay(200);
            var hit = viewer.Engine.PlaceOf(OsdHit.LocalCrop);
            void Click(HostMouse kind) => viewer.Engine.Mouse(new HostMouseEvent(kind, (int)(hit.Left + hit.Width / 2), (int)(hit.Top + hit.Height / 2)));
            Click(HostMouse.Move); Click(HostMouse.LeftDown); Click(HostMouse.LeftUp);
            Check(await Until(() => viewer.Status.AreaEnlarged), "in-app crop shown");
            await Task.Delay(300);
            var saved = await catalog.ReadSelection(still);
            Check(saved.Crop != null, "in-app crop persisted");
            viewer.Run("previous");
            Check(await Until(() => viewer.Status is { Showing: true, Index: 0 }), "return to video");
            viewer.Run("next");
            Check(await Until(() => viewer.Status is { Showing: true, Index: 1, AreaEnlarged: true }), "crop reapplied on reopening");
            ErrorLog.Flush(500);
            var errors = Path.Combine(data, "errors.txt");
            Check(!File.Exists(errors) || !File.ReadAllText(errors).Contains("Catalog.WriteSelection", StringComparison.Ordinal),
                "clearing a crop before any selection is saved leaves no file error");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            catalog.RecycleForChecks = null;
            foreach (var open in ViewerWindows.Open_.ToArray()) {
                var ending = open.Engine?.Ended;
                open.Close();
                if (ending != null) await Task.WhenAny(ending, Task.Delay(4000));
            }
            folder?.Close();
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }
}
