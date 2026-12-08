using Avalonia;
using Avalonia.Controls;
using GanJik.App;
using GanJik.App.Background;
using GanJik.App.Viewer;
using GanJik.App.Windows;
using GanJik.Core;
using GanJik.Media;
using GanJik.Media.Mpv;
using GanJik.Windows;
using static GanJik.Checks.Harness;

namespace GanJik.Checks;

/// <summary>
/// Visual regression checks for viewer and cover fixes: real hidden windows,
/// sees, made-up files in a folder of their own, pictures in out.
/// </summary>
public static class NightCheck {
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    internal sealed record Room(string Data, string Media, Catalog Catalog, GanJik.Data.LibraryStore Library, GanJik.Data.CacheStore Cache, AppPaths Paths, string Ffmpeg, string Ffprobe);

    internal static async Task<Room?> Open(GanJik.Core.Place? last = null, string language = AppSettings.LanguageKorean) {
        string? ffmpeg = TestMedia.Ffmpeg(), ffprobe = TestMedia.Ffprobe();
        if (ffmpeg == null || ffprobe == null) { Fail("no FFmpeg in .ffmpeg\\bin"); return null; }
        string data = Path.Combine(Path.GetTempPath(), "GanJik.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(data, "media");
        Directory.CreateDirectory(media);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, language));
        var opened = await MadeUp.Open(data, last);
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(opened.Catalog);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); opened.Catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        return new Room(data, media, opened.Catalog, opened.Library, opened.Cache, opened.Paths, ffmpeg, ffprobe);
    }

    internal static async Task Close(Room room) {
        await MpvSessions.ShutdownAll(4000);
        await MadeUp.Close(room.Catalog, room.Library, room.Cache);
        AppState.UseForChecks(SettingsSnapshot.Empty);
        await Task.Run(() => MadeUp.Remove(room.Data));
    }

    // ---------------------------------------------------------------- 159: a cover whose file is damaged

    public static async Task Broken() {
        Say("== a thumbnail whose file is damaged (159) ==");
        var made = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (made.Video == null) { Fail("no test video"); return; }
        if (await Open(GanJik.Core.Place.Covered) is not { } room) return;
        var catalog = room.Catalog;
        try {
            string photo = Path.Combine(room.Media, "사진.jpg"), video = Path.Combine(room.Media, "영상.mp4"), bare = Path.Combine(room.Media, "영상 둘.mp4");
            await Task.Run(() => { File.Copy(made.Photo, photo); File.Copy(made.Video, video); File.Copy(made.Video, bare); });
            async Task<CoverRecord?> OfVideo(string path) {
                var peek = await Task.Run(() => ScenePeek.Open(path, room.Ffprobe));
                if (peek == null) return null;
                var frame = await CoverChecks.Scene(peek, 2000);
                peek.Dispose();
                var outcome = await catalog.SaveCover(new CoverDraft { Path = path, SceneMs = 2000, Frame = frame, DurationMs = 20000, Crop = new CropFraction(0.2, 0.1, 0.45, 0.8) });
                if (!outcome.Made) return null;
                await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
                return catalog.Model.Cover(outcome.Cover!.Id);
            }
            var ofPhoto = (await catalog.SaveCover(new CoverDraft { Path = photo, Crop = new CropFraction(0.3, 0.1, 0.4, 0.8), Adjust = new AdjustValues(20, 0, 0, 0, 0) })).Cover;
            var ofVideo = await OfVideo(video);
            var ofBare = await OfVideo(bare);
            if (!Check(ofPhoto != null && ofVideo is { HasClip: true } && ofBare is { HasClip: true }, "three thumbnails were made (a photo's, two videos')")) return;
            // A look at them whole first.
            var before = new FolderWindow(catalog, GanJik.Core.Place.Covered);
            Place(before, 1138, 663);
            before.Show();
            await Until(() => before.Tiles.IsSettled && before.Tiles.Tiles.Count >= 3 && before.Tiles.PicturesInViewReady(), 20000);
            await Settle(before, 300);
            await Snap(before, "159-1-whole");
            before.Close();
            // Their files are damaged: the photo's and the first video's are no pictures any more, the second video's is empty
            // and its few seconds are gone too.
            byte[] rubbish = new byte[3000];
            new Random(5).NextBytes(rubbish);
            string stillPhoto = room.Paths.CoverFile(ofPhoto!.Id, ofPhoto.Revision), stillVideo = room.Paths.CoverFile(ofVideo!.Id, ofVideo.Revision), stillBare = room.Paths.CoverFile(ofBare!.Id, ofBare.Revision);
            await Task.Run(() => {
                File.WriteAllBytes(stillPhoto, rubbish);
                File.WriteAllBytes(stillVideo, rubbish);
                File.WriteAllBytes(stillBare, []);
                File.Delete(room.Paths.ClipFile(ofBare.Id, ofBare.Revision));
            });
            catalog.Tiles.DropAll();
            var window = new FolderWindow(catalog, GanJik.Core.Place.Covered);
            Place(window, 1138, 663);
            window.Show();
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count >= 3, 20000);
            string Key(long cover) => Catalog.MemoryKeyOf(window.Tiles.Tiles.First(t => t.Cover?.Id == cover));
            bool photoCame = await Until(() => catalog.Tiles.Get(Key(ofPhoto.Id)) != null, 15000), videoCame = await Until(() => catalog.Tiles.Get(Key(ofVideo.Id)) != null, 15000);
            await Settle(window, 600);
            await Snap(window, "159-2-damaged");
            var photoTile = catalog.Tiles.Get(Key(ofPhoto.Id));
            var videoTile = catalog.Tiles.Get(Key(ofVideo.Id));
            Check(photoCame && photoTile != null, $"the photo's thumbnail shows a picture cut again from the photo ({photoTile?.PixelSize.Width}x{photoTile?.PixelSize.Height}, the thumbnail was {ofPhoto.Width}x{ofPhoto.Height})");
            Check(videoCame && videoTile != null, $"the video's thumbnail shows the first scene of its few seconds ({videoTile?.PixelSize.Width}x{videoTile?.PixelSize.Height}, the thumbnail was {ofVideo.Width}x{ofVideo.Height})");
            Check(catalog.Tiles.Get(Key(ofBare.Id)) == null && catalog.Tiles.IsFailed(Key(ofBare.Id)), "the one with nothing to stand in shows the file's name, as before");
            bool Same(string file, byte[] bytes) => File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes);
            Check(await Task.Run(() => Same(stillPhoto, rubbish) && Same(stillVideo, rubbish) && Same(stillBare, [])), "the damaged files are as they were: none was written or deleted");
            window.Close();

            // ----- the large view: "show the thumbnail" -----
            async Task<ViewerWindow> View(string path) {
                var items = new List<ViewerItem> { new(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length) };
                var view = ViewerWindows.Open(catalog, items, 0, null)!;
                Place(view, 1138, 663);
                await Until(() => view.Status is { Showing: true }, 10000);
                await Settle(view, 300);
                return view;
            }
            var large = await View(photo);
            large.ToggleCoverForChecks();
            Check(await Until(() => large.Status is { CoverView: true, Showing: true, Failed: false }, 10000), "the photo: the thumbnail's picture, made again, is shown large");
            await Settle(large, 400);
            await Snap(large, "159-3-large-photo");
            large.Close();
            large = await View(video);
            large.ToggleCoverForChecks();
            Check(await Until(() => large.Status is { CoverView: true, Showing: true, Failed: false }, 10000), "the video: the first scene of its few seconds is shown large");
            await Settle(large, 400);
            await Snap(large, "159-4-large-video");
            large.Close();
            large = await View(bare);
            await Task.Delay(1500);
            double was = large.Status.PositionMs;
            large.ToggleCoverForChecks();
            await Task.Delay(1200);
            Check(await Until(() => large.Status is { CoverView: false, Showing: true, Motion: true, Failed: false }, 10000) && Math.Abs(large.Status.PositionMs - 3200) < 1000,
                $"nothing to stand in: the original goes to the thumbnail's scene and says why (it was at {was / 1000:F1} s, now {large.Status.PositionMs / 1000:F1} s; the scene is at 2.0 s)");
            await Snap(large, "159-5-large-original");
            large.Close();
            Check(await Task.Run(() => Same(stillPhoto, rubbish) && Same(stillVideo, rubbish) && Same(stillBare, [])), "and the damaged files are still as they were");
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 218: [save as new file] into the folder on screen

    public static async Task Reveal() {
        Say("== [save as new file] into the folder a window shows: the file is chosen there and in view (218) ==");
        if (await Open() is not { } room) return;
        var catalog = room.Catalog;
        try {
            // Sixty photos, by name; the one that is saved from sorts last, and so does the new file.
            await Task.Run(() => {
                for (int i = 0; i < 60; i++) File.Copy(TestMedia.Photo($"night-{i % 6}.jpg", 900, 1600, 20 + i % 6), Path.Combine(room.Media, $"사진 {i + 1:00}.jpg"));
                File.Copy(TestMedia.Photo("night-photo.jpg", 1600, 1200, 7), Path.Combine(room.Media, "하늘.jpg"));
            });
            AppState.Change(AppSettings.NewFilePlace, AppSettings.NewFileBeside);
            AppState.Remember("sort", SortKind.Name.ToString());
            AppState.Remember("sortDown", "0");
            var folder = new FolderWindow(catalog, GanJik.Core.Place.Folder(room.Media));
            FolderWindows.Track(folder);
            Place(folder, 1138, 663);
            folder.Show();
            await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Count >= 61, 20000);
            folder.SearchForChecks("사진 0");
            await Until(() => folder.Tiles.Tiles.Count is > 0 and < 20, 5000);
            await Settle(folder, 300);
            int searched = folder.Tiles.Tiles.Count;
            string source = Path.Combine(room.Media, "하늘.jpg");
            var view = ViewerWindows.Open(catalog, [new ViewerItem(source, "하늘.jpg", FileKinds.Of(source), new FileInfo(source).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true }, 10000);
            view.Run("coverWindow");
            var pane = view.PaneForChecks;
            Check(await Until(() => view.Status.Cover != null && pane.IsOn, 20000), "the thumbnail column is open in the large view");
            pane.SaveAsFile();
            Check(await Until(() => pane.LastFileForChecks != null, 30000) && File.Exists(pane.LastFileForChecks), "[save as new file] wrote " + Path.GetFileName(pane.LastFileForChecks ?? "") + " beside the photo");
            string made = pane.LastFileForChecks ?? "";
            bool chosen = await Until(() => folder.Tiles.Selected is { Count: 1 } one && PathText.Same(one[0].Path, made), 10000);
            await Settle(folder, 400);
            int at = -1;
            for (int i = 0; i < folder.Tiles.Tiles.Count; i++) if (PathText.Same(folder.Tiles.Tiles[i].Path, made)) at = i;
            Check(chosen, $"the folder window behind has it chosen, alone (tile {at + 1} of {folder.Tiles.Tiles.Count}; the search that showed {searched} is off)");
            Check(at >= 0 && folder.Tiles.WholeInViewForChecks(at), "and it is whole in view");
            Check(view.IsVisible && pane.IsOn, "the large view and its column stay as they were");
            await Snap(folder, "218-folder");
            view.PaneForChecks.Off(); view.Engine?.EndCover(false);
            await Task.Delay(200);
            view.Close();
            folder.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 37, 24, 311: the list of scenes

    public static async Task Picker() {
        Say("== the list of scenes: the marked scene stays in view, nothing is read behind, the brightness is said (37, 24, 311) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        var catalog = room.Catalog;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            engine.Seek(9000);
            for (int i = 0; i < 4; i++) engine.Command("brighter");
            await Task.Delay(600);
            view.Run("coverWindow");
            var pane = view.PaneForChecks;
            await Until(() => view.Status.Cover != null && pane.IsOn, 20000);
            pane.OpenPickerForChecks();
            Check(await Until(() => pane.PickerForChecks is { } p && p.TileCountForChecks > 0 && p.ScenesShownForChecks >= 3, 60000), "the list of scenes comes");
            if (pane.PickerForChecks is not { } picker) return;
            await Settle(picker, 300);
            Check(picker.BrightnessNoteForChecks is { IsVisible: true } note && (note.Text ?? "").Contains('+'), $"the brightness is said: \"{picker.BrightnessNoteForChecks?.Text}\"");
            double at = picker.PickedPlaceForChecks();
            Check(at > 0.05 && at < 0.95, $"the scene it was opened at is in view from the start ({at:F2} of the way down)");
            await Snap(picker, "37-picker-200");
            // The scenes are made as big as they go, and small again: the marked scene stays where it was.
            var places = new List<double>();
            foreach (double size in new[] { 420.0, 300, 120, 380 }) {
                picker.SizeForChecks.Value = size;
                await Settle(picker, 250);
                places.Add(picker.PickedPlaceForChecks());
            }
            Check(places.All(p => p > 0.02 && p < 0.98), $"with the scenes at 420, 300, 120 and 380 the marked scene is still in view ({string.Join(", ", places.Select(p => p.ToString("F2")))} of the way down)");
            await Snap(picker, "37-picker-380");
            picker.Height = 420;
            await Settle(picker, 300);
            double small = picker.PickedPlaceForChecks();
            Check(small > 0.02 && small < 0.98, $"and with the window made lower ({small:F2})");
            // Another window in front: what is being read is finished and no more is begun; back in front, it goes on.
            picker.BehindForChecks(true);
            await Until(() => !picker.ReadingForChecks, 5000);
            int read = picker.ScenesShownForChecks;
            await Task.Delay(1500);
            Check(picker.ScenesShownForChecks == read && read < 72, $"behind another window nothing more is read ({read} scenes so far, the same 1.5 s later)");
            picker.BehindForChecks(false);
            Check(await Until(() => picker.ScenesShownForChecks > read, 8000), $"in front again it reads on ({picker.ScenesShownForChecks})");
            picker.Close();
            pane.Off(); view.Engine?.EndCover(false);
            await Task.Delay(200);
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 235: [Reset] in the controls window works both ways

    public static async Task BothWays() {
        Say("== the controls window's [Reset] pressed again brings back what was there (235) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            async Task Wait() { await Task.Delay(250); }
            // Speed 1.5, turned a little, zoomed and moved.
            for (int i = 0; i < 5; i++) engine.Command("faster");
            engine.Command("turnRight"); engine.Command("turnRight");
            engine.Command("zoomIn"); engine.Command("zoomIn"); engine.Command("panLeft");
            await Wait();
            var before = view.Status;
            var poseBefore = engine.PoseNow;
            view.OpenControlsForChecks(new PixelPoint(300, 200));
            await Until(() => view.ControlsForChecks is { IsVisible: true }, 5000);
            var controls = view.ControlsForChecks!;
            await Settle(controls, 200);
            string Label(string command) => GanJik.App.Shell.KeyWords.Of(controls.ButtonsForChecks.First(b => b.Button.Command == command).Text);

            view.Run("speedReset", button: true);
            await Wait();
            Check(Math.Abs(view.Status.Speed - 1) < 0.001 && view.Status.CanUndoSpeed, $"speed: [Reset] makes it 1.0 and the button says \"{Label("speedReset")}\"");
            await Snap(controls, "235-controls-undo");
            view.Run("speedReset", button: true);
            await Wait();
            Check(Math.Abs(view.Status.Speed - before.Speed) < 0.001 && !view.Status.CanUndoSpeed, $"pressed again it is {view.Status.Speed:0.0} as before, and the button says \"{Label("speedReset")}\"");
            view.Run("speedReset", button: true);
            await Wait();
            engine.Command("slower");
            await Wait();
            Check(!view.Status.CanUndoSpeed && Math.Abs(view.Status.Speed - 0.9) < 0.001, "changed after a reset: nothing is brought back any more");
            engine.Command("speedReset");
            engine.Command("speedReset");
            await Wait();
            Check(Math.Abs(view.Status.Speed - 1) < 0.001 && !view.Status.CanUndoSpeed, "the key only resets, as in the old app");

            view.Run("zoomReset", button: true);
            await Wait();
            Check(Math.Abs(view.Status.Zoom - 1) < 0.001 && view.Status.CanUndoZoom && view.Status.Turn == before.Turn, "zoom: [Reset] makes it 1 and leaves the turn");
            view.Run("zoomReset", button: true);
            await Wait();
            Check(engine.PoseNow == poseBefore && !view.Status.CanUndoZoom, $"pressed again the zoom and the place are back ({engine.PoseNow.Zoom:0.00}×, {engine.PoseNow.PanX:0.#}, {engine.PoseNow.PanY:0.#})");

            view.Run("turnReset", button: true);
            await Wait();
            Check(view.Status.Turn == 0 && Math.Abs(view.Status.Zoom - 1) < 0.001 && view.Status.CanUndoTurn, "turn: [Reset] puts turn, zoom and place back");
            view.Run("turnReset", button: true);
            await Wait();
            Check(engine.PoseNow == poseBefore && view.Status.Turn == before.Turn && !view.Status.CanUndoTurn, $"pressed again all three are as before (turn {view.Status.Turn}°, {engine.PoseNow.Zoom:0.00}×)");

            int sizeBefore = AppState.Settings.Get(AppSettings.SubtitleScale);
            view.Run("subBigger", button: true); view.Run("subBigger", button: true);
            await Wait();
            view.Run("subSizeReset", button: true);
            await Wait();
            bool reset = AppState.Settings.Get(AppSettings.SubtitleScale) == 100 && view.Status.CanUndoSubSize;
            view.Run("subSizeReset", button: true);
            await Wait();
            Check(reset && AppState.Settings.Get(AppSettings.SubtitleScale) == sizeBefore + 20 && !view.Status.CanUndoSubSize, $"the subtitles' size: 100, and again {AppState.Settings.Get(AppSettings.SubtitleScale)} as before");
            controls.Close();
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 233, 232: the adjust panel of the large view

    public static async Task AdjustLines() {
        Say("== the adjust panel: a line is chosen and ← → change it; it goes with the large view (233, 232) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            view.Engine!.SetPaused(true);
            view.Engine.Seek(5000);
            await Task.Delay(500);
            view.Run("openAdjust");
            await Until(() => view.AdjustForChecks is { IsVisible: true }, 5000);
            var panel = view.AdjustForChecks!;
            await Settle(panel, 300);
            void Key(Avalonia.Interactivity.Interactive to, Avalonia.Input.Key key, bool down = true) =>
                to.RaiseEvent(new Avalonia.Input.KeyEventArgs {
                    RoutedEvent = down ? Avalonia.Input.InputElement.KeyDownEvent : Avalonia.Input.InputElement.KeyUpEvent, Key = key, Source = to,
                    PhysicalKey = key switch { Avalonia.Input.Key.Left => Avalonia.Input.PhysicalKey.ArrowLeft, Avalonia.Input.Key.Right => Avalonia.Input.PhysicalKey.ArrowRight, Avalonia.Input.Key.Down => Avalonia.Input.PhysicalKey.ArrowDown, Avalonia.Input.Key.Escape => Avalonia.Input.PhysicalKey.Escape, _ => Avalonia.Input.PhysicalKey.None },
                });
            var contrast = panel.LinesForChecks[1];
            // Nothing chosen: → skips in the video, as ever.
            double at = view.Status.PositionMs;
            Key(panel, Avalonia.Input.Key.Right);
            Key(panel, Avalonia.Input.Key.Right, down: false);
            await Task.Delay(500);
            Check(view.Status.PositionMs > at + 1000 && view.Status.Adjust.Contrast == 0, $"no line chosen: → skips ({(view.Status.PositionMs - at) / 1000:F1} s on)");
            // The line is chosen (a click on it): → changes it, and the video stays where it is.
            contrast.Focus();
            await Task.Delay(100);
            at = view.Status.PositionMs;
            for (int i = 0; i < 3; i++) { Key(contrast, Avalonia.Input.Key.Right); Key(contrast, Avalonia.Input.Key.Right, down: false); await Task.Delay(120); }
            await Task.Delay(300);
            Check(view.Status.Adjust.Contrast == 3 && Math.Abs(view.Status.PositionMs - at) < 50, $"the contrast line chosen: → three times makes it +{view.Status.Adjust.Contrast}, and the video stays ({view.Status.PositionMs - at:F0} ms)");
            Check(panel.HintForChecks.Contains("Esc") && !panel.ScrollsForChecks, $"the hint says how to go on, and nothing of the panel is out of sight (the hint shows: {panel.HintShownForChecks})");
            await Snap(panel, "233-adjust-chosen");
            // Held: it runs, and the panel lets the picture through meanwhile; let go, it is solid again.
            Key(contrast, Avalonia.Input.Key.Left);
            await Task.Delay(900);
            bool faded = panel.FadedForChecks;
            int running = view.Status.Adjust.Contrast;
            Key(contrast, Avalonia.Input.Key.Left, down: false);
            await Task.Delay(300);
            int rested = view.Status.Adjust.Contrast;
            await Task.Delay(700);
            Check(running < 0 && faded && !panel.FadedForChecks && view.Status.Adjust.Contrast == rested, $"← held runs down to {rested} and stops when let go; the panel is see-through meanwhile and solid 0.5 s after");
            // ↓ the next line, Esc ends: the arrows are the video's again.
            Key(contrast, Avalonia.Input.Key.Down);
            await Task.Delay(100);
            bool next = panel.LinesForChecks[2].IsFocused;
            Key(panel.LinesForChecks[2], Avalonia.Input.Key.Escape);
            await Task.Delay(100);
            at = view.Status.PositionMs;
            Key(panel, Avalonia.Input.Key.Left);
            Key(panel, Avalonia.Input.Key.Left, down: false);
            await Task.Delay(500);
            Check(next && panel.IsVisible && !panel.LinesForChecks.Any(l => l.IsFocused) && view.Status.PositionMs < at - 1000, "↓ goes to the next line; Esc ends (the panel stays) and ← skips back again");
            // The large view is moved and made smaller: the panel keeps its distance from the video's corner.
            (int X, int Y) Apart() { var rect = view.VideoRect(); return (rect.Right - panel.Position.X, panel.Position.Y - rect.Y); }
            var apart = Apart();
            view.Position = new PixelPoint(view.Position.X - 180, view.Position.Y + 60);
            await Settle(view, 300);
            var moved = Apart();
            view.Width = 900;
            await Settle(view, 400);
            var smaller = Apart();
            Check(Math.Abs(moved.X - apart.X) <= 2 && Math.Abs(moved.Y - apart.Y) <= 2 && Math.Abs(smaller.X - apart.X) <= 2 && Math.Abs(smaller.Y - apart.Y) <= 2,
                $"it goes with the large view: {apart.X},{apart.Y} from the video's corner, {moved.X},{moved.Y} after a move, {smaller.X},{smaller.Y} after a narrower window");
            panel.Close();
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 263 (33): "minimize the folder window" in the corner of a video

    public static async Task Offer() {
        Say("== a video opened while a folder window is up: a line in the corner that can be clicked minimizes it (263, 33) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var folder = new FolderWindow(room.Catalog, GanJik.Core.Place.Folder(room.Media));
            FolderWindows.Track(folder);
            Place(folder, 960, 600);
            folder.Show();
            await Settle(folder, 300);
            ViewerWindows.OfferAgainForChecks();
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            Check(await Until(() => engine.OfferForChecks, 5000), "the line is there a moment after the video is up");
            await Task.Delay(300);
            await Snap(view, "263-offer");
            var at = engine.PlaceOf(OsdHit.Offer);
            Check(at.Width > 100 && at.Top < 40 * view.RenderScaling, $"it is in the top left corner, {at.Width / view.RenderScaling:F0} wide");
            // The pointer on it: it is fully drawn and stays; a click minimizes the folder window and the line goes.
            engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)(at.Left + at.Width * 0.8), (int)(at.Top + at.Height / 2)));
            await Task.Delay(300);
            await Snap(view, "263-offer-hot");
            engine.Mouse(new HostMouseEvent(HostMouse.LeftDown, (int)(at.Left + at.Width * 0.8), (int)(at.Top + at.Height / 2)));
            engine.Mouse(new HostMouseEvent(HostMouse.LeftUp, (int)(at.Left + at.Width * 0.8), (int)(at.Top + at.Height / 2)));
            Check(await Until(() => folder.WindowState == WindowState.Minimized, 3000) && !engine.OfferForChecks, "a click on it minimizes the folder window, and the line goes");
            // Another video in the same run: it is not said again.
            folder.WindowState = WindowState.Normal;
            await Settle(folder, 200);
            view.Close();
            await Task.Delay(300);
            view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            await Task.Delay(1800);
            Check(!view.Engine!.OfferForChecks, "the next video of the same run does not say it again");
            view.Close();
            folder.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 47, 48: the subtitle explorer

    public static async Task Explorer() {
        Say("== the subtitle explorer keeps its place in the list when a line changes, and its place on the screen (47, 48) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => {
                File.Copy(video, file);
                var lines = new System.Text.StringBuilder();
                for (int i = 0; i < 300; i++) lines.Append(i + 1).Append('\n').Append(TimeSpan.FromMilliseconds(i * 60).ToString(@"hh\:mm\:ss\,fff")).Append(" --> ").Append(TimeSpan.FromMilliseconds(i * 60 + 50).ToString(@"hh\:mm\:ss\,fff")).Append('\n').Append("자막 줄 ").Append(i + 1).Append("\n\n");
                File.WriteAllText(Path.Combine(room.Media, "영상.srt"), lines.ToString());
            });
            room.Catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            await Until(() => room.Catalog.Listings.Find(room.Media) is { Subtitles.Count: > 0 }, 5000);
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true, Subtitle: not null }, 10000);
            view.Engine!.SetPaused(true);
            view.Run("openSubtitles");
            await Until(() => view.ExplorerForChecks is { IsVisible: true } e && e.RowCountForChecks == 300, 5000);
            var explorer = view.ExplorerForChecks!;
            await Settle(explorer, 300);
            var first = explorer.Position;
            // Scrolled down, a line chosen, and the whole subtitle moved to the scene on screen: the list stays where it was.
            explorer.ScrolledForChecks = 3000;
            await Settle(explorer, 200);
            double before = explorer.ScrolledForChecks;
            explorer.ListForChecks.SelectedIndex = 120;
            int version = view.Status.SubtitleVersion;
            view.Engine.EditSubtitle((subtitle, now) => subtitle.SyncTo(subtitle.Cues[120], now, false));
            await Until(() => view.Status.SubtitleVersion != version, 3000);
            await Settle(explorer, 300);
            Check(before > 2000 && Math.Abs(explorer.ScrolledForChecks - before) < 30 && explorer.ListForChecks.SelectedIndex == 120,
                $"the subtitle is moved to the scene: the list is still at {explorer.ScrolledForChecks:F0} (it was at {before:F0}), with line 121 chosen");
            await Snap(explorer, "47-explorer");
            // Moved and made smaller, closed and opened again: it is where it was left.
            explorer.Position = new PixelPoint(first.X - 150, first.Y + 70);
            explorer.Width = 430; explorer.Height = 480;
            await Settle(explorer, 300);
            var left = (explorer.Position, Size: PixelSize.FromSize(explorer.ClientSize, explorer.RenderScaling));
            explorer.Close();
            await Task.Delay(300);
            view.Run("openSubtitles");
            await Until(() => view.ExplorerForChecks is { IsVisible: true }, 5000);
            explorer = view.ExplorerForChecks!;
            await Settle(explorer, 300);
            var again = (explorer.Position, Size: PixelSize.FromSize(explorer.ClientSize, explorer.RenderScaling));
            Check(again.Position == left.Position && Math.Abs(again.Size.Width - left.Size.Width) <= 2 && Math.Abs(again.Size.Height - left.Size.Height) <= 2,
                $"closed and opened again it is where it was left ({again.Position.X},{again.Position.Y} {again.Size.Width}x{again.Size.Height}; left at {left.Position.X},{left.Position.Y} {left.Size.Width}x{left.Size.Height}; the first time at {first.X},{first.Y})");
            var video0 = view.VideoRect();
            Check(first.X + 520 * view.RenderScaling <= video0.Right + 40 && first.X > video0.X + video0.Width / 3, $"the first time it is at the right of the large view ({first.X} in {video0.X}..{video0.Right})");
            explorer.Close();
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 56: the file's information (Tab)

    public static async Task Info() {
        Say("== the file's information stays on for the next large view too, and a long line goes on below (56) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string deep = room.Media;
            foreach (string name in new[] { "여행 사진과 영상 모음", "2024년 봄 제주도", "첫째 날 오전", "성산 일출봉에서 찍은 것", "고른 것만" }) deep = Path.Combine(deep, name);
            string file = Path.Combine(deep, "영상.mp4"), other = Path.Combine(room.Media, "둘째.mp4");
            await Task.Run(() => { Directory.CreateDirectory(deep); File.Copy(video, file); File.Copy(video, other); });
            ViewerItem Item(string path) => new(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length);
            var view = ViewerWindows.Open(room.Catalog, [Item(file)], 0, null)!;
            Place(view, 700, 520);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            bool was = view.Status.InfoOn;
            if (!was) view.Engine!.Command("info");
            Check(await Until(() => view.Status.InfoOn, 2000), "Tab turns the information on");
            await Task.Delay(1500);
            await Snap(view, "56-info-narrow");
            // Another large view, opened while it is on: it is on there too.
            var second = ViewerWindows.Open(room.Catalog, [Item(other)], 0, null)!;
            Place(second, 1138, 663);
            await Until(() => second.Status is { Showing: true, Motion: true }, 10000);
            Check(!ReferenceEquals(second, view) && second.Status.InfoOn, "a second large view has it on from the start");
            second.Engine!.Command("info");
            await Until(() => !second.Status.InfoOn, 2000);
            view.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, 300, 300));
            Check(await Until(() => !view.Status.InfoOn, 3000), "turned off in one, it is off in the other as soon as that one has anything to do");
            second.Close();
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 51: the subtitles clear the bar at every size of the window

    public static async Task SubtitlePlace() {
        Say("== the subtitles are placed above the bar again when the window changes size (51) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => { File.Copy(video, file); File.WriteAllText(Path.Combine(room.Media, "영상.srt"), "1\n00:00:00,000 --> 00:00:19,000\n자막 한 줄\n\n"); });
            room.Catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            await Until(() => room.Catalog.Listings.Find(room.Media) is { Subtitles.Count: > 0 }, 5000);
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true, Subtitle: not null }, 10000);
            // Paused in a window: the bar shows, and stays.
            view.Engine!.SetPaused(true);
            async Task<double> Position() {
                var done = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
                view.Engine!.AskForChecks("sub-pos", value => done.TrySetResult(value is double d ? d : -1));
                return await done.Task;
            }
            // What the rule gives for a video area this tall (plain subtitles; the old app's numbers).
            double Wanted() {
                double tall = view.Engine!.AreaSize.Height, scale = view.RenderScaling * GanJik.App.Shell.UiScale.Current, limit = tall - OsdRenderer.BarHeightFor(scale) - 8 * scale, bottom = tall * 0.948;
                return bottom > limit ? Math.Clamp(Math.Floor(100 - (bottom - limit) / (tall * 0.00954)), 0, 100) : 100;
            }
            await Task.Delay(700);
            double big = await Position(), bigWanted = Wanted();
            view.Height = 380;
            await Settle(view, 500);
            double small = await Position(), smallWanted = Wanted();
            view.Height = 560;
            await Settle(view, 500);
            double middle = await Position(), middleWanted = Wanted();
            Check(big == bigWanted && small == smallWanted && middle == middleWanted && small < middle && middle < big,
                $"with the bar up, the subtitles' place follows the window: {big} at 663 tall, {small} at 380, {middle} at 560 (the rule gives {bigWanted}, {smallWanted}, {middleWanted})");
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 31: the fonts of a large view opened at once

    public static async Task Fonts() {
        Say("== a video opened before the fonts were got ready is in the program's font all the same (31) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        // (As the program starts: nothing has put the fonts anywhere yet.)
        string data = Path.Combine(Path.GetTempPath(), "GanJik.Checks", "data-" + Guid.NewGuid().ToString("N")), media = Path.Combine(data, "media");
        Directory.CreateDirectory(media);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data);
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(opened.Catalog);
        ErrorLog.Use(data);
        await Task.Run(() => MpvLibrary.EnsureLoaded());
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        try {
            string file = Path.Combine(media, "영상.mp4");
            await Task.Run(() => { File.Copy(video, file); File.WriteAllText(Path.Combine(media, "영상.srt"), "1\n00:00:00,000 --> 00:00:19,000\n자막은 이 글꼴로 나와요 가나다라\n\n"); });
            opened.Catalog.Open(media, WorkRank.OnScreen, fresh: true);
            await Until(() => opened.Catalog.Listings.Find(media) is { Subtitles.Count: > 0 }, 5000);
            string fonts = ViewerSetup.FontsFolder(opened.Paths);
            Check(!ViewerSetup.FontsReady && !Directory.Exists(fonts), "nothing has put the fonts there yet (as in the first moments of the very first run)");
            // (To measure against: NIGHT_OLD_FONTS=1 opens the large view the way it was, without the fonts.)
            ViewerWindow.LateFontsForChecks = Environment.GetEnvironmentVariable("NIGHT_OLD_FONTS") == "1";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var view = ViewerWindows.Open(opened.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            double first = clock.Elapsed.TotalMilliseconds;
            if (ViewerWindow.LateFontsForChecks) { Say($"      the way it was: the first scene was up {first:F0} ms after the window was asked for"); view.Close(); ViewerWindow.LateFontsForChecks = false; return; }
            Check(Directory.Exists(fonts) && Directory.GetFiles(fonts, "Pretendard-*.otf").Length == 4, $"the player's four font files were put there before the player was made; the first scene was up {first:F0} ms after the window was asked for");
            view.Engine!.SetPaused(true);
            view.Engine.Mouse(new HostMouseEvent(HostMouse.Move, 400, 300));
            await Task.Delay(900);
            view.Engine.SetPaused(false);
            await Task.Delay(500);
            await Snap(view, "31-fonts-early");
            view.Close();
            await Task.Delay(500);
            // What putting them there costs: the very first time (the files are written), and every time after (they are looked at).
            await MpvSessions.ShutdownAll(4000);
            var times = await Task.Run(() => {
                foreach (string old in Directory.GetFiles(fonts, "Pretendard-*.otf")) File.Delete(old);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                ViewerSetup.PutPlayerFontsForChecks(opened.Paths);
                double cold = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                ViewerSetup.PutPlayerFontsForChecks(opened.Paths);
                return (cold, watch.Elapsed.TotalMilliseconds);
            });
            Say($"      putting the four files there: {times.Item1:F1} ms when they have to be written (the very first run only), {times.Item2:F2} ms when they are there already");
        } finally {
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }

    // ---------------------------------------------------------------- 192: a drag that is ended lets go of the mouse

    public static async Task Capture() {
        Say("== a box being dragged when Esc is pressed, or another file comes: the video area lets go of the mouse (192) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string one = Path.Combine(room.Media, "하나.mp4"), two = Path.Combine(room.Media, "둘.mp4");
            await Task.Run(() => { File.Copy(video, one); File.Copy(video, two); });
            ViewerItem Item(string path) => new(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length);
            var view = ViewerWindows.Open(room.Catalog, [Item(one), Item(two)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            var host = view.Video.Host!;
            engine.SetPaused(true);
            engine.Command("areaEdit");
            await Until(() => view.Status.AreaEditing, 3000);
            var size = host.Size();
            // The button goes down on the picture and the pointer moves: a box is being drawn, and the area holds the mouse.
            async Task Drag() {
                host.PressForChecks(size.Width / 3, size.Height / 3);
                await Task.Delay(120);
                engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2, size.Height / 2));
                await Task.Delay(200);
            }
            await Drag();
            bool held = host.HoldsMouseForChecks;
            engine.Command("escape");
            await Task.Delay(300);
            await Settle(view, 100);
            Check(held && !host.HoldsMouseForChecks, "Esc in the middle of drawing a box: the area held the mouse, and has let go of it");
            if (!view.Status.AreaEditing) { engine.Command("areaEdit"); await Until(() => view.Status.AreaEditing, 3000); }
            await Drag();
            held = host.HoldsMouseForChecks;
            engine.Command("next");
            await Until(() => view.Status.Index == 1 && view.Status.Showing, 10000);
            await Settle(view, 200);
            Check(held && !host.HoldsMouseForChecks, "the next file in the middle of drawing a box: it has let go of it too");
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 238: a notice while a large view is up

    public static async Task NoticeWhere() {
        Say("== a notice while a large view is up is said in its corner, also when that view is not the window in front (238) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var folder = new FolderWindow(room.Catalog, GanJik.Core.Place.Folder(room.Media));
            FolderWindows.Track(folder);
            Place(folder, 960, 600);
            folder.Show();
            await Settle(folder, 300);
            // (No window of a check is ever the one in front: this is "a large view is up, and the person is in neither".)
            ViewerWindow.TreatAsActive = false;
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            folder.Notices.Show(new Notice("시험 알림 하나", null, NoticeKind.Done));
            Check(await Until(() => view.Engine!.NoteForChecks == "시험 알림 하나", 2000) && folder.Notices.CountForChecks == 0, "it is the line in the corner of the large view, and no card in the folder window");
            view.WindowState = WindowState.Minimized;
            await Settle(folder, 300);
            folder.Notices.Show(new Notice("시험 알림 둘", null, NoticeKind.Done));
            await Task.Delay(200);
            Check(folder.Notices.CountForChecks == 1, "with the large view minimized it is a card in the folder window");
            view.Close();
            folder.Close();
        } finally { ViewerWindow.TreatAsActive = true; await Close(room); }
    }

    // ---------------------------------------------------------------- paused right after a move: the time in the bar

    public static async Task PausedAfterMove() {
        Say("== paused within half a second of a move: the bar says where the video really stands ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            await Task.Delay(1500);
            async Task<double> Real() {
                var done = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
                engine.AskForChecks("time-pos", value => done.TrySetResult(value is double d ? d * 1000 : -1));
                return await done.Task;
            }
            var lines = new List<string>();
            // (Looked into: a move and a pause in the same moment, in the first seconds of the first video.)
            for (int i = 0; i < 6; i++) {
                engine.SetPaused(false);
                await Task.Delay(300);
                double from = await Real();
                engine.Seek(8000);
                engine.SetPaused(true);
                await Task.Delay(900);
                double barSays = view.Status.PositionMs, stoodAt = await Real();
                engine.SetPaused(false);
                await Task.Delay(300);
                Say($"      . from {from / 1000:F3}: move to 8.000 and pause at once -> the bar {barSays / 1000:F3}, the video {stoodAt / 1000:F3}; playing again 0.3 s -> {await Real() / 1000:F3}");
            }
            int wrong = 0, tried = 0;
            foreach (bool skip in new[] { false, true })
                foreach (int wait in new[] { 0, 20, 40, 60, 100, 160, 250, 400, 700 }) {
                    engine.SetPaused(false);
                    await Task.Delay(400);
                    // A move to a moment (the subtitle explorer, a click on the bar), or a skip (the arrow keys).
                    if (skip) engine.Command(SkipSlots.Ids[0].Forward); else engine.Seek(8000);
                    await Task.Delay(wait);
                    engine.SetPaused(true);
                    await Task.Delay(900);
                    double said = view.Status.PositionMs, real = await Real();
                    tried++;
                    if (Math.Abs(said - real) > 1) { wrong++; lines.Add($"{(skip ? "skip" : "move")}, paused {wait} ms after: the bar says {said / 1000:F3} s, the video stands at {real / 1000:F3} s"); }
                }
            Check(wrong == 0, $"a move or a skip, then a pause 0 to 700 ms after it, {tried} times: the bar and the video are {wrong} times apart" + (lines.Count > 0 ? " (" + string.Join("; ", lines) + ")" : ""));
            // The case that leaves the bar wrong: the player's last word of its place came while the bar held the place asked
            // for, and it says nothing more (it is paused). Played here by holding a place the video is not at.
            double stands = await Real();
            engine.HoldPlaceForChecks(stands + 3000);
            await Task.Delay(150);
            double held = view.Status.PositionMs;
            await Task.Delay(700);
            Check(Math.Abs(held - stands - 3000) < 1 && Math.Abs(view.Status.PositionMs - stands) < 1, $"paused, with the bar holding {held / 1000:F3} s while the video stands at {stands / 1000:F3} s: half a second later the bar says {view.Status.PositionMs / 1000:F3} s");
            view.Close();
        } finally { await Close(room); }
    }

    // ---------------------------------------------------------------- 189 and the words that were written and never shown

    public static async Task Tips() {
        Say("== the seek line's tip, the full-screen title bar's tips, and what the mouse does while a box is drawn (189) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            await Task.Delay(1200);
            var size = view.Video.Host!.Size();
            // The pointer comes to the bottom (the bar shows), then rests on the seek line.
            engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2, size.Height - 30));
            await Task.Delay(300);
            var line = engine.SeekLine;
            engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)(line.Left + line.Width * 0.6), (int)(line.Top + line.Height / 2)));
            await Task.Delay(1300);
            await Snap(view, "189-seek-tip");
            Check(line.Width > 100, "the pointer rests on the seek line (picture 189-seek-tip)");
            // Drawing a box begins: the corner says what the mouse does.
            engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2, size.Height / 2));
            engine.Command("areaEdit");
            Check(await Until(() => engine.NoteForChecks == ViewerTexts.AreaHint.Now, 2000), $"drawing begins: \"{engine.NoteForChecks}\"");
            engine.Command("escape");
            // Full screen: the pointer at the top brings the title bar down; resting on its buttons names them.
            view.ToggleFullScreen();
            await Settle(view, 800);
            size = view.Video.Host!.Size();
            engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2, 4));
            await Task.Delay(300);
            var minimize = engine.PlaceOf(OsdHit.TitleMinimize);
            engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)(minimize.Left + minimize.Width / 2), (int)(minimize.Top + minimize.Height / 2)));
            await Task.Delay(1000);
            await Snap(view, "189-title-tip");
            Check(minimize.Width > 10, "full screen: the pointer rests on the title bar's minimize button (picture 189-title-tip)");
            view.ToggleFullScreen();
            await Settle(view, 400);
            view.Close();
        } finally { await Close(room); }
    }
}
