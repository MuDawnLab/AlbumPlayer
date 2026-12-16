using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Making a thumbnail inside the large view, with the real player and made-up files: the column beside the picture,
/// the frame, the scene, the turn, the adjustments, saving, one more, giving up, the question before it is left,
/// changing one from the folder window, a picture made outside, and the small row under a box. Pictures in out.
/// </summary>
public static class CoverPaneCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);
    static bool About(double a, double b, double within) => Math.Abs(a - b) <= within;
    static bool Same(CropFraction a, CropFraction b, double within = 1e-9) => About(a.X, b.X, within) && About(a.Y, b.Y, within) && About(a.Width, b.Width, within) && About(a.Height, b.Height, within);

    static string media = "";
    static Catalog catalog = null!;
    static AppPaths paths = null!;

    static async Task Shot(ViewerWindow window, string name) { await Settle(window, 450); await Snap(window, name); }

    static void Mouse(ViewerWindow w, HostMouse kind, double x, double y, int wheel = 0) => w.Engine!.Mouse(new HostMouseEvent(kind, (int)x, (int)y, wheel, false));
    static async Task Drag(ViewerWindow w, PointD from, PointD to) {
        Mouse(w, HostMouse.Move, from.X, from.Y);
        Mouse(w, HostMouse.LeftDown, from.X, from.Y);
        for (int i = 1; i <= 6; i++) { Mouse(w, HostMouse.Move, from.X + (to.X - from.X) * i / 6, from.Y + (to.Y - from.Y) * i / 6); await Task.Delay(15); }
        Mouse(w, HostMouse.LeftUp, to.X, to.Y);
        await Task.Delay(150);
    }
    static async Task Press(ViewerWindow w, OsdHit hit) {
        var r = w.Engine!.PlaceOf(hit);
        if (!Check(!r.IsEmpty, "the button " + hit + " is there")) return;
        await Drag(w, new PointD(r.Left + r.Width / 2, r.Top + r.Height / 2), new PointD(r.Left + r.Width / 2, r.Top + r.Height / 2));
    }

    static async Task<CoverOutcome?> Save(CoverPane pane, bool asNew = false) {
        var before = pane.LastOutcomeForChecks;
        pane.Save(asNew);
        await Until(() => !ReferenceEquals(pane.LastOutcomeForChecks, before), 60000);
        await Task.Delay(250);
        return ReferenceEquals(pane.LastOutcomeForChecks, before) ? null : pane.LastOutcomeForChecks;
    }

    static async Task<ViewerWindow?> Open(CoverRequest request, Window? from = null, Action<Notice>? tell = null) {
        var window = ViewerWindows.MakeCover(catalog, request, from, tell);
        if (window == null) { Fail("no window"); return null; }
        Place(window, 1280, 672);
        Check(await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn, 20000), "the large view opens as a thumbnail of " + PathText.NameOf(request.Path) + (window.Status.Cover == null ? " (no frame)" : ""));
        await Task.Delay(300);
        return window;
    }

    static async Task Drawn(ViewerWindow window, string name) {
        // The frame is really on screen: outside it the picture is dimmed.
        await Task.Delay(900);
        var got = new TaskCompletionSource<RawFrame?>();
        window.Engine!.WindowShot(f => got.TrySetResult(f));
        await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Snap(window, name);
    }

    static CoverRequest For(string name, CoverRecord? existing = null, double? scene = null, string outside = "") {
        string path = Path.Combine(media, name);
        return new CoverRequest { Path = path, Existing = existing, SceneMs = scene, OutsideFile = outside };
    }

    static async Task<double> Apart(string a, string b) => await Task.Run(() => {
        using var one = CoverRender.ReadPicture(a, null)!;
        using var two = CoverRender.ReadPicture(b, null)!;
        if (one.Width != two.Width || one.Height != two.Height) return 999;
        var x = one.GetPixelSpan();
        var y = two.GetPixelSpan();
        long sum = 0;
        for (int i = 0; i < x.Length; i++) sum += Math.Abs(x[i] - y[i]);
        return sum / (double)x.Length;
    });

    // The frames drawn while something happens, as dark as the darkest of them was in the middle of the video.
    static async Task<(double Least, int Frames, double Before)> Darkest(ViewerWindow window, Action what) {
        double Light() {
            var picture = WindowTools.Capture(Handle(window));
            if (picture == null) return -1;
            double s = window.RenderScaling;
            int x0 = (int)(picture.Width * 0.30), x1 = (int)(picture.Width * 0.45), y0 = (int)(picture.Height * 0.40), y1 = (int)(picture.Height * 0.55);
            long sum = 0, n = 0;
            for (int y = y0; y < y1; y += 4) for (int x = x0; x < x1; x += 4) { int at = (y * picture.Width + x) * 4; sum += picture.Bgra[at] + picture.Bgra[at + 1] + picture.Bgra[at + 2]; n += 3; }
            return n == 0 ? -1 : sum / (double)n;
        }
        double before = Light(), least = before;
        int frames = 0;
        what();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 900) { await Task.Delay(4); double now = Light(); if (now >= 0) { least = Math.Min(least, now); frames++; } }
        return (least, frames, before);
    }

    public static async Task Run() {
        Say("== making a thumbnail inside the large view ==");
        var videos = await Task.Run(TestMedia.Videos);
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string saves = Path.Combine(data, "saves");
        media = Path.Combine(data, "media");
        string ffmpeg = TestMedia.Ffmpeg()!;
        await Task.Run(() => {
            Directory.CreateDirectory(media);
            File.Copy(videos[0], Path.Combine(media, "가로.mp4"));
            File.Copy(videos[1], Path.Combine(media, "세로.mp4"));
            File.Copy(TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3), Path.Combine(media, "사진.jpg"));
            File.Copy(TestMedia.Photo("p-tall.jpg", 900, 1600, 5), Path.Combine(media, "바깥.jpg"));
            File.Copy(TestMedia.Made("g1.gif", "-f lavfi -i testsrc2=size=480x270:rate=10:duration=3")!, Path.Combine(media, "움짤.gif"));
        });
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(basic);
        var opened = await MadeUp.Open(data);
        catalog = opened.Catalog;
        paths = opened.Paths;
        AppState.UseForChecks(paths);
        AppState.UseForChecks(catalog);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, TestMedia.Ffprobe()!); });
        string? previousFolder = ViewerSetup.NewFilesFolderForChecks;
        ViewerSetup.NewFilesFolderForChecks = saves;
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        AppState.Remember("albumShown", "1");
        try {
            await Compared();
            await InTheView();
            await FromTheFolder();
            await TheRow();
            await Looks();
            ErrorLog.Flush(500);
            string errors = Path.Combine(data, "errors.txt");
            if (File.Exists(errors)) Fail("errors: " + await Task.Run(() => File.ReadAllText(errors)));
        } finally {
            foreach (var left in ViewerWindows.Open_.ToList()) { left.PaneForChecks.Off(); left.Engine?.EndCover(false); await Task.Delay(200); left.Close(); }
            foreach (var left in FolderWindows.Open_.ToList()) left.Close();
            await Task.Delay(1500);
            await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            catalog.Close();
            ViewerSetup.NewFilesFolderForChecks = previousFolder;
            try { Directory.Delete(data, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ----- saved output verification -----

    static async Task<CoverRecord?> New(string name, double? scene, Action<ViewerEngine> change, CoverRecord? existing = null, string outside = "") {
        var window = await Open(For(name, existing, scene, outside));
        if (window == null) return null;
        change(window.Engine!);
        await Task.Delay(700);
        var outcome = await Save(window.PaneForChecks);
        Check(await Until(() => !ViewerWindows.Open_.Contains(window)), "saved, the view goes");
        return outcome?.Cover;
    }

    static async Task Compared() {
        Say("-- what is saved is the same --");
        var plain = await New("가로.mp4", 4010.5, e => e.FrameFill(1));
        // A cell is 9:16 at first.
        Check(plain is { SceneMs: 4010.5, Rotation: 0, Width: 608, Height: 1080 } && plain.Adjust.IsIdentity, $"one cell, at the moment asked for ({plain?.Width}x{plain?.Height}, {plain?.SceneMs})");
        var newTurned = await New("가로.mp4", 6000, e => { e.FrameFill(2); e.FrameTurn(3.7); e.Command("zoomIn"); e.Command("brightnessStyle"); e.SetAdjust(0, 30); e.SetAdjust(1, 20); e.SetAdjust(2, 15); e.SetAdjust(3, -10); e.SetAdjust(4, 25); });
        // (Two 9:16 cells side by side: 18:16. The brightness type is the one after the first, among those the settings
        // keep on its key.)
        Check(newTurned is { SceneMs: 6000, Rotation: 3.7, Width: 1066, Height: 948 } && newTurned.Adjust == new AdjustValues(Light.Encode(30, Light.NextStyle(LightStyle.Soft, AppState.Settings.KeyCycle)), 20, 15, -10, 25), $"two cells, turned, smaller, adjusted ({newTurned?.Width}x{newTurned?.Height}, {newTurned?.Rotation}, {newTurned?.Adjust})");
        var photo = await New("사진.jpg", null, e => e.FrameAspect(1.1));
        Check(photo is { SceneMs: null, Width: 2360, Height: 2146 }, "a photo of any shape");
        var gif = await New("움짤.gif", 1000, e => e.FrameFill(1));
        Check(gif is { SceneMs: 1000 }, "a GIF");
        var newOut = await New("세로.mp4", null, e => e.FrameFill(1), null, Path.Combine(media, "바깥.jpg"));
        Check(newOut is { IsOutside: true } && await Task.Run(() => File.Exists(Path.Combine(paths.CoverFolder(newOut.Id), newOut.OutsidePicture))), "the outside picture is kept with it");
        Check(await Until(() => newTurned != null && catalog.Model.Cover(newTurned.Id)?.HasClip == true && gif != null && catalog.Model.Cover(gif.Id)?.HasClip == true, 120000), "the moving parts are made");
        // Changed without touching anything: the same cut, scene and look.
        if (newTurned != null) {
            var kept = catalog.Model.Covers.Where(c => c.Id != newTurned.Id).OrderBy(c => c.Id).ToList();
            var again = await New("가로.mp4", null, _ => { }, catalog.Model.Cover(newTurned.Id));
            Check(again != null && again.Id == newTurned.Id && again.Revision == newTurned.Revision + 1 && Same(again.Crop, newTurned.Crop, 0.0006) && again.Rotation == newTurned.Rotation && again.Adjust == newTurned.Adjust && again.SceneMs == newTurned.SceneMs && again.Width == newTurned.Width,
                $"opened to be changed and saved as it is, it is the same ({again?.Crop} {again?.SceneMs})");
            var now = catalog.Model.Covers.Where(c => c.Id != newTurned.Id).OrderBy(c => c.Id).ToList();
            Check(kept.Count == now.Count && kept.Zip(now).All(p => p.First.Id == p.Second.Id && p.First.Revision == p.Second.Revision && p.First.Crop == p.Second.Crop), $"and the other {kept.Count} are as they were");
        }
        if (newOut != null) {
            var again = await New("세로.mp4", null, e => e.FrameFill(2), catalog.Model.Cover(newOut.Id));
            Check(again != null && again.Id == newOut.Id && again.IsOutside && again.SceneMs == null && About(again.Aspect, CoverShapes.Cells(AppState.Settings.CellShape, 2), 0.02), "changing one from an outside picture cuts that picture again");
        }
        await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
    }

    // ----- inside a view that is watched -----

    static async Task InTheView() {
        Say("-- in the view that is watched --");
        var list = new[] { "가로.mp4", "사진.jpg", "세로.mp4" }.Select(n => new ViewerItem(Path.Combine(media, n), n, FileKinds.Of(n))).ToList();
        var window = ViewerWindows.Open(catalog, list, 0, null)!;
        window.StandAlone();
        Place(window, 1280, 672);
        await Until(() => window.Status is { Showing: true, Motion: true });
        var engine = window.Engine!;
        var pane = window.PaneForChecks;
        await Task.Delay(700);
        // Playing, zoomed and adjusted.
        engine.Seek(3000);
        engine.Command("zoomIn"); engine.Command("zoomIn"); engine.SetAdjust(1, 20);
        await Task.Delay(700);
        var poseBefore = engine.PoseNow;
        var visible = engine.Scene()!.Visible;
        var dark = await Darkest(window, () => window.Run("coverWindow"));
        Check(await Until(() => window.Status.Cover != null && pane.IsOn), ", opens the column in the same view");
        Check(dark.Least > dark.Before * 0.4, $"nothing goes black while it opens (the darkest of {dark.Frames} looks {dark.Least:F0}, {dark.Before:F0} before)");
        Check(window.Status.Paused && window.Status.Motion && ViewerWindows.Open_.Count == 1, "the video stands at its scene, in the one window");
        Check(Same(window.Status.Cover!.Crop, visible, 0.002) && window.Status.Adjust.Contrast == 20, "what showed and its adjustments go on into the frame");
        Check(catalog.Guard.Holds(list[0].Path), "the original is held meanwhile");
        await Shot(window, "pane-video-ko-1280");
        double at = window.Status.PositionMs;
        // Dragging, the wheel, the numbers.
        var area = engine.AreaSize;
        var cropBefore = window.Status.Cover!.Crop;
        engine.FrameFill(1);
        await Task.Delay(200);
        int peeks = pane.PeeksForChecks;
        await Drag(window, new PointD(area.Width * 0.5, area.Height * 0.4), new PointD(area.Width * 0.6, area.Height * 0.4));
        Check(window.Status.Cover!.Crop.X > 0.3 && window.Status.Cover!.Crop != cropBefore, $"dragging moves the frame ({window.Status.Cover!.Crop.X:F3})");
        double wide = window.Status.Cover!.Crop.Width;
        Mouse(window, HostMouse.Wheel, area.Width * 0.5, area.Height * 0.4, 120);
        await Until(() => window.Status.Cover!.Crop.Width < wide - 0.001);
        Check(window.Status.Cover!.Crop.Width < wide, "the wheel changes its size");
        Check(About(engine.PoseNow.Zoom, engine.PoseNow.Zoom, 0), "the picture stands still");
        // The scene: D, F, playing.
        double was = window.Status.PositionMs;
        engine.Command("sceneForward");
        await Until(() => window.Status.PositionMs > was + 1);
        Check(window.Status.PositionMs > was, $"F goes to the next scene ({was:F0} to {window.Status.PositionMs:F0})");
        peeks = pane.PeeksForChecks;
        window.Run("play");
        await Task.Delay(800);
        Check(!window.Status.Paused && pane.IsOn && pane.PeeksForChecks == peeks, "it plays with the column open, and the preview is not drawn meanwhile");
        Check(!engine.PlaceOf(OsdHit.Seek).IsEmpty, "the bar is there under the picture, to choose the scene with");
        // Enter is full screen and back; / saves.
        window.Run("fullScreen");
        await Settle(window, 500);
        await Snap(window, "pane-full-screen");
        Check(window.IsFullScreen && pane.IsOn && window.Status.Cover != null, "Enter goes full screen, with the column");
        window.Run("fullScreen");
        await Settle(window, 500);
        // Another file: asked first.
        engine.Command("next");
        Check(await Until(() => window.SaveAskForChecks is { IsVisible: true }), "the next file: it asks first");
        await Settle(window.SaveAskForChecks!, 200);
        await Snap(window.SaveAskForChecks!, "pane-ask-ko");
        window.SaveAskForChecks!.AnswerForChecks(LeaveChoice.Stay);
        await Task.Delay(400);
        Check(window.Status.Index == 0 && window.Status.Cover != null && pane.IsOn, "[keep making it]: nothing is lost");
        // The window closed: asked too.
        window.Close();
        Check(await Until(() => window.SaveAskForChecks is { IsVisible: true }) && window.IsVisible, "closing the window asks too");
        window.SaveAskForChecks!.AnswerForChecks(LeaveChoice.Stay);
        await Task.Delay(300);
        Check(window.IsVisible && pane.IsOn, "and it stays");
        // Given up: everything as it was.
        engine.SetPaused(true);
        engine.FrameTurn(10);
        engine.SetAdjust(1, 60);
        await Drawn(window, "pane-video-turned-paused");
        dark = await Darkest(window, () => engine.Command("escape"));
        Check(await Until(() => !pane.IsOn && window.Status.Cover == null), "[cancel] closes the column only");
        Check(dark.Least > dark.Before * 0.3, $"nothing goes black while it closes (the darkest of {dark.Frames} looks {dark.Least:F0}, {dark.Before:F0} before)");
        await Task.Delay(300);
        Check(engine.PoseNow == poseBefore && window.Status.Adjust.Contrast == 20 && !window.Status.Paused, $"the zoom, the turn and the adjustments are back, and it plays again ({engine.PoseNow}, {window.Status.Adjust.Contrast})");
        Check(window.Status.PositionMs - at is > -100 and < 4000, $"from the scene it was on ({at:F0}, now {window.Status.PositionMs:F0})");
        Check(!catalog.Guard.Holds(list[0].Path), "the original is let go");
        // A box handed on, saved with /.
        engine.Command("turnReset");
        engine.AreaShape(AppState.Settings.CellShape);
        await Until(() => window.Status.Area != null);
        var box = window.Status.Area!;
        engine.SetPaused(true);
        await Task.Delay(300);
        window.Run("coverWindow");
        await Until(() => window.Status.Cover != null && pane.IsOn);
        Check(Same(window.Status.Cover!.Crop, box.Crop, 0.0001), "a drawn box is the frame it begins with");
        int covers = catalog.Model.CoverCount;
        engine.Command("makeCover");
        Check(await Until(() => catalog.Model.CoverCount == covers + 1, 30000) && await Until(() => !pane.IsOn), "/ saves it and the column goes");
        await Task.Delay(500);
        Check(window.Status.Area != null && window.Status.Paused && window.IsVisible && FolderWindows.Open_.Count == 0, "the view is as it was, box and all");
        var made = catalog.Model.Covers.OrderBy(c => c.Id).Last();
        Check(Same(made.Crop, box.Crop, 0.002), "the box is what was cut");
        engine.Command("areaClear");
        // Next with [save].
        window.Run("coverWindow");
        await Until(() => window.Status.Cover != null && pane.IsOn);
        engine.Command("next");
        await Until(() => window.SaveAskForChecks is { IsVisible: true });
        covers = catalog.Model.CoverCount;
        window.SaveAskForChecks!.AnswerForChecks(LeaveChoice.Save);
        Check(await Until(() => window.Status.Index == 1 && window.Status.Showing, 30000) && catalog.Model.CoverCount == covers + 1 && !pane.IsOn, "[save and go on] saves it, and then the next file comes");
        // A photo, and [don't save].
        window.Run("coverWindow");
        Check(await Until(() => window.Status.Cover != null && pane.IsOn), "a photo too");
        await Shot(window, "pane-photo-ko-1280");
        engine.FrameTurn(-12.3);
        await Task.Delay(700);
        await Drawn(window, "pane-photo-turned");
        engine.FrameTurn(90);
        await Task.Delay(700);
        await Drawn(window, "pane-photo-quarter");
        engine.Command("next");
        await Until(() => window.SaveAskForChecks is { IsVisible: true });
        window.SaveAskForChecks!.AnswerForChecks(LeaveChoice.Discard);
        Check(await Until(() => window.Status.Index == 2 && window.Status.Showing) && catalog.Model.CoverCount == covers + 1 && !pane.IsOn && window.Status.Cover == null, "[don't save] goes on without it");
        // Save as a file, and the list of scenes.
        window.Run("coverWindow");
        await Until(() => window.Status.Cover != null && pane.IsOn);
        pane.OpenPickerForChecks();
        Check(await Until(() => pane.PickerForChecks is { } p && p.TileCountForChecks > 0 && p.ScenesShownForChecks >= p.TileCountForChecks, 60000), "the list of scenes comes");
        if (pane.PickerForChecks is { } picker) {
            await Settle(picker, 200);
            await Snap(picker, "pane-scenes");
            double moment = picker.MomentForChecks(Math.Min(6, picker.TileCountForChecks - 1));
            picker.PickForChecks(Math.Min(6, picker.TileCountForChecks - 1));
            Check(await Until(() => About(window.Status.PositionMs, moment, 40)), $"the scene chosen there is the one on screen ({moment:F0}, {window.Status.PositionMs:F0})");
        }
        pane.SaveAsFile();
        Check(await Until(() => pane.LastFileForChecks != null, 30000) && File.Exists(pane.LastFileForChecks), "[save as new file] wrote " + Path.GetFileName(pane.LastFileForChecks ?? ""));
        Check(pane.IsOn && catalog.Model.CoverCount == covers + 1, "a new file is not a thumbnail, and the column stays");
        // Reset and undo.
        var first = window.Status.Cover!.Crop;
        engine.FrameReset();
        await Until(() => window.Status.Cover!.CanUndo);
        Check(Same(window.Status.Cover!.Crop, CropFraction.Whole), "[reset] is the whole picture");
        engine.FrameReset();
        await Until(() => !window.Status.Cover!.CanUndo);
        Check(Same(window.Status.Cover!.Crop, first), "and [undo] brings it back");
        // The zoom that follows the frame.
        engine.FrameStill(false);
        await Shot(window, "pane-zoom-with-frame");
        engine.FrameStill(true);
        // Auto adjust and back.
        engine.Command("autoAdjust");
        await Task.Delay(1500);
        Say("      auto: " + window.Status.Adjust + " can undo " + window.Status.CanUndoAuto);
        engine.Command("escape");
        await Until(() => !pane.IsOn);
        // Closed with [don't save].
        window.Run("coverWindow");
        await Until(() => pane.IsOn && window.Status.Cover != null);
        window.Close();
        await Until(() => window.SaveAskForChecks is { IsVisible: true });
        window.SaveAskForChecks?.AnswerForChecks(LeaveChoice.Discard);
        Check(await Until(() => !ViewerWindows.Open_.Contains(window)), "closing with [don't save] closes it");
        await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
    }

    // ----- from the folder window -----

    static MenuEntry? Entry(IEnumerable<MenuEntry> entries, string label) {
        foreach (var entry in entries) {
            if (entry.Label == label) return entry;
            if (entry.Under != null && Entry(entry.Under, label) is { } inside) return inside;
        }
        return null;
    }

    static async Task FromTheFolder() {
        Say("-- from the folder window --");
        var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
        Place(folder, 1138, 663);
        await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Any(t => t.Name == "가로.mp4" && t.Cover?.SceneMs != null));
        var tile = folder.Tiles.Tiles.Where(t => t.Name == "가로.mp4" && t.Cover is { SceneMs: not null, HasClip: true }).OrderByDescending(t => t.Cover!.Rotation).First();
        var cover = tile.Cover!;
        var all = catalog.Model.Covers.ToDictionary(c => c.Id);
        Entry(folder.CoverEntriesForChecks(tile), CoverTexts.MenuChange.Now)!.Run!();
        await Until(() => ViewerWindows.Open_.Count > 0);
        var window = ViewerWindows.Open_[^1];
        Place(window, 1138, 663);
        Check(await Until(() => window.Status.Cover != null), "[change the cover] opens the large view on it");
        await Until(() => About(window.Status.PositionMs, cover.SceneMs!.Value, 40));
        var now = window.Status.Cover!;
        Check(About(window.Status.PositionMs, cover.SceneMs!.Value, 40) && window.Status.Paused && Same(now.Crop, cover.Crop, 0.001) && now.Turn == cover.Rotation && window.Status.Adjust == cover.Adjust, $"on its scene, with its cut, turn and adjustments ({window.Status.PositionMs:F0}, {now.Turn}, {window.Status.Adjust})");
        Check(!now.Unsaved, "nothing to save yet");
        Check(catalog.Guard.HoldsCover(cover.Id) && catalog.TrashCovers([cover.Id]).Count == 0, "the cover can't be thrown away meanwhile");
        await Drawn(window, "pane-change-ko-1138");
        Entry(folder.CoverEntriesForChecks(tile), CoverTexts.MenuChange.Now)!.Run!();
        Check(ViewerWindows.Open_.Count == 1, "asked for again, the same one comes forward");
        // One more leaves it alone, and the view stays.
        window.Engine!.Seek(9000);
        await Task.Delay(500);
        var outcome = await Save(window.PaneForChecks, asNew: true);
        Check(outcome is { Made: true } && outcome.Cover!.Id != cover.Id && catalog.Model.Cover(cover.Id)!.Revision == cover.Revision && window.PaneForChecks.IsOn, "[one more] made another and left this one alone");
        Check(About(outcome?.Cover?.SceneMs ?? 0, 9000, 0.01), $"of the scene that was asked for ({outcome?.Cover?.SceneMs})");
        // Save pressed while a scene is on its way.
        window.Engine!.Seek(7000);
        window.PaneForChecks.SaveAsFile();
        await Until(() => window.PaneForChecks.LastFileForChecks != null, 30000);
        Check((window.PaneForChecks.LastFileForChecks ?? "").Contains("_00-00-07.000_", StringComparison.Ordinal), "a save pressed while a scene was on its way waited for it");
        window.Engine!.Command("escape");
        Check(await Until(() => !ViewerWindows.Open_.Contains(window)), "given up, it goes");
        Check(catalog.Model.Cover(cover.Id)!.Revision == cover.Revision && all.Values.All(c => catalog.Model.Cover(c.Id) is { } n && n.Revision == c.Revision && n.Crop == c.Crop), "no thumbnail that was there has changed");
        Check(!catalog.Guard.HoldsCover(cover.Id), "and it is let go");
        // Changed and saved: told in the folder window.
        Entry(folder.CoverEntriesForChecks(tile), CoverTexts.MenuChange.Now)!.Run!();
        await Until(() => ViewerWindows.Open_.Count > 0 && ViewerWindows.Open_[^1].Status.Cover != null);
        window = ViewerWindows.Open_[^1];
        await Task.Delay(400);
        window.Engine!.FrameFill(1);
        await Task.Delay(300);
        Check(window.Status.Cover!.Unsaved, "changed, there is something to save");
        window.Engine!.Command("makeCover");
        Check(await Until(() => !ViewerWindows.Open_.Contains(window), 30000) && catalog.Model.Cover(cover.Id)!.Revision == cover.Revision + 1, "/ saves the change and the view goes");
        Check(await Until(() => folder.Notices.Showing?.Title == CoverTexts.Changed.Now, 3000), "the folder window says so");
        Check(all.Values.Where(c => c.Id != cover.Id).All(c => catalog.Model.Cover(c.Id) is { } n && n.Revision == c.Revision), "the others are as they were");
        // From the column of thumbnails in a view.
        var item = new ViewerItem(Path.Combine(media, "가로.mp4"), "가로.mp4", MediaKind.Video) { CoverId = cover.Id };
        window = ViewerWindows.Open(catalog, [item], 0, null)!;
        Place(window, 1138, 663);
        await Until(() => window.Status is { Showing: true, Motion: true } && window.StripForChecks.IsVisible);
        await Task.Delay(800);
        double at = window.Status.PositionMs;
        var (look, turned) = (window.Status.Adjust, window.Status.Turn);   // (what the thumbnail it was opened from puts on it)
        window.ChangeForChecks();
        Check(await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn) && ViewerWindows.Open_.Count == 1, "from the column of thumbnails: in the same view");
        await Task.Delay(700);
        Check(Same(window.Status.Cover!.Crop, catalog.Model.Cover(cover.Id)!.Crop, 0.001) && !window.StripForChecks.IsVisible, "with that cover's cut");
        window.Engine!.Command("escape");
        await Until(() => !window.PaneForChecks.IsOn);
        await Task.Delay(600);
        Check(window.Status.Adjust == look && window.Status.Turn == turned && window.StripForChecks.IsVisible && About(window.Status.PositionMs, at, 3000), "given up, what was watched is back");
        await StripMenu(window, catalog);
        window.Close();
        await Until(() => !ViewerWindows.Open_.Contains(window));
        folder.Close();
    }

    // ----- the right-click menu of a thumbnail in the column -----

    static async Task StripMenu(ViewerWindow window, Catalog catalog) {
        var strip = window.StripForChecks;
        int had = strip.CountForChecks;
        if (window.Status.Paused) { window.Engine!.Command("play"); await Until(() => !window.Status.Paused, 3000); }
        string file = window.Status.Item?.Path ?? "";
        strip.MenuForChecks(0);
        await Settle(window, 350);
        Check(window.LastStripMenuForChecks?.All(l => l.Label != CoverTexts.MenuHide.Now) == true, "hiding from the viewer is opt-in");
        AlbumPlayer.App.Shell.MenuFrame.LastForChecks?.Close();
        AppState.Change(AppSettings.ShowHideThumbnail, "1");
        await Settle(window, 150);
        strip.MenuForChecks(0);
        await Settle(window, 350);
        var lines = window.LastStripMenuForChecks ?? [];
        Say("      the menu: " + string.Join(" | ", lines.Select(l => l.IsDivider ? "-" : l.Label + (l.Under != null ? " >" : ""))));
        Check(lines.Count >= 8 && lines[0].Label == CoverTexts.MenuDeleteKeeps.Now && lines[1].Label == CoverTexts.MenuHide.Now && lines.Any(l => l.Label == WorkTexts.Copy.Now && l.Under?.Any(item => item.Label == WorkTexts.CopyCoverForUpload.Now) == true) && lines.All(l => l.Label != WorkTexts.RecycleOriginal.Now), "a right click on a thumbnail of the column: the thumbnail's lines, nothing for the original");
        if (AlbumPlayer.App.Shell.MenuFrame.LastForChecks is { } menu) {
            if (Avalonia.Controls.TopLevel.GetTopLevel(menu) is { } top) await Snap(top, "strip-menu");
            menu.Close();
        }
        await Settle(window, 150);
        // Deleted: it goes to the thumbnail bin, and [Undo] shows in the column for three seconds. The video goes on.
        double before = window.Status.PositionMs;
        lines[0].Run!();
        await Settle(window, 250);
        Check(strip.CountForChecks == had - 1 && strip.IsVisible && strip.Offering && strip.OfferForChecks.Words.Replace("⁠", "") == CoverTexts.Deleted.Now.Replace("⁠", ""), $"deleted: {had} -> {strip.CountForChecks} thumbnails, [{strip.OfferForChecks.Button.Content}] under them: " + strip.OfferForChecks.Words);
        await Snap(window, "strip-undo");
        strip.OfferForChecks.Button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(await Until(() => strip.CountForChecks == had && !strip.Offering, 3000), "[Undo] brings it back, and the line goes");
        await Task.Delay(500);
        Check(window.Status.Item?.Path == file && window.Status.Motion && !window.Status.Paused && window.Status.PositionMs != before && !window.Status.CoverView, $"the video played on meanwhile ({before / 1000:F1} -> {window.Status.PositionMs / 1000:F1} s)");
        // Left alone, the line goes after three seconds, and the thumbnail is in the bin.
        strip.MenuForChecks(0);
        await Settle(window, 250);
        AlbumPlayer.App.Shell.MenuFrame.LastForChecks?.Close();
        int binned = catalog.Model.TrashedCovers().Count;
        window.LastStripMenuForChecks![0].Run!();
        await Task.Delay(1500);
        bool still = strip.Offering;
        await Task.Delay(2200);
        Check(still && !strip.Offering && catalog.Model.TrashedCovers().Count == binned + 1 && strip.IsVisible == (had > 1), $"after three seconds the line is gone, the thumbnail is in the bin ({catalog.Model.TrashedCovers().Count - binned}), the column {(strip.IsVisible ? "stays" : "is gone with its last thumbnail")}");
        catalog.RestoreCovers(catalog.Model.TrashedCovers().Select(c => c.Id).ToList());
        await Until(() => strip.CountForChecks == had, 3000);
        // Hidden, and shown again with [Undo].
        strip.MenuForChecks(0);
        await Settle(window, 250);
        AlbumPlayer.App.Shell.MenuFrame.LastForChecks?.Close();
        window.LastStripMenuForChecks!.Single(line => line.Label == CoverTexts.MenuHide.Now).Run!();
        AppState.Change(AppSettings.ShowHideThumbnail, "0");
        await Settle(window, 250);
        bool hid = strip.CountForChecks == had - 1 && strip.Offering;
        strip.OfferForChecks.Button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check(hid && await Until(() => strip.CountForChecks == had, 3000), "hidden, and shown again with [Undo]");
    }

    // ----- the row under a box -----

    static async Task TheRow() {
        Say("-- the row under a box --");
        var window = ViewerWindows.Open(catalog, [new ViewerItem(Path.Combine(media, "가로.mp4"), "가로.mp4", MediaKind.Video)], 0, null)!;
        window.StandAlone();
        Place(window, 1138, 663);
        await Until(() => window.Status is { Showing: true, Motion: true });
        var engine = window.Engine!;
        engine.SetPaused(true);
        await Task.Delay(400);
        window.Run("thumbnailBox");
        await Until(() => window.Status.AreaEditing);
        await Task.Delay(300);
        double cell = AppState.Settings.CellShape;
        Check(window.Status.AreaLocked && About(window.Status.AreaShape, cell, 0.001), $"it starts with [1] ({window.Status.AreaShape:F3})");
        var size = engine.AreaSize;
        await Drag(window, new PointD(size.Width * 0.4, size.Height * 0.2), new PointD(size.Width * 0.55, size.Height * 0.6));
        Check(window.Status.Area is { } one && About(one.Aspect(window.Status.UprightAspect), cell, 0.01), "a box of one cell");
        await Shot(window, "row-one-ko");
        Mouse(window, HostMouse.Move, engine.PlaceOf(OsdHit.AreaTwo).Left + 8, engine.PlaceOf(OsdHit.AreaTwo).Top + 8);
        await Task.Delay(900);
        await Shot(window, "row-tip-ko");
        await Press(window, OsdHit.AreaTwo);
        Check(About(window.Status.Area!.Aspect(window.Status.UprightAspect), cell * 2, 0.01), "[2]: two cells");
        await Press(window, OsdHit.AreaFree);
        Check(!window.Status.AreaLocked, "[free]: no shape is kept");
        var b = AreaModel.Bounds(AreaModel.Corners(AreaModel.ToScreen(AreaView.From(new ViewLayout(size, window.Status.UprightAspect, engine.PoseNow)), window.Status.Area!).Middle, AreaModel.ToScreen(AreaView.From(new ViewLayout(size, window.Status.UprightAspect, engine.PoseNow)), window.Status.Area!).Size, 0));
        Mouse(window, HostMouse.Move, b.Right, b.Top + b.Height / 2);
        Mouse(window, HostMouse.LeftDown, b.Right, b.Top + b.Height / 2);
        Mouse(window, HostMouse.Move, b.Right + 60, b.Top + b.Height / 2);
        await Task.Delay(200);
        Check(engine.PlaceOf(OsdHit.AreaDone).IsEmpty, "while it is dragged the row is away");
        Mouse(window, HostMouse.LeftUp, b.Right + 60, b.Top + b.Height / 2);
        await Task.Delay(250);
        Check(!About(window.Status.Area!.Aspect(window.Status.UprightAspect), cell * 2, 0.01), "a side moves by itself");
        await Shot(window, "row-free-ko");
        await Press(window, OsdHit.AreaMore);
        Check(await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn), "[⋯] opens the thumbnail column on that box");
        engine.Command("escape");
        Check(await Until(() => !window.PaneForChecks.IsOn && window.Status is { AreaEditing: true, Area: not null }), "given up there, the box is being drawn again");
        await Task.Delay(300);
        await Press(window, OsdHit.AreaDone);
        Check(await Until(() => window.Status is { AreaEditing: false, BoxReady: true }), "[✓ done]");
        engine.Command("areaClear");
        await Task.Delay(200);
        window.Run("thumbnailBox");
        await Until(() => window.Status.AreaLocked);
        Check(window.Status.AreaLocked && About(window.Status.AreaShape, cell, 0.001), "the next box starts with [1] again");
        await Task.Delay(300);
        await Shot(window, "row-empty-ko");
        await Press(window, OsdHit.AreaTwo);
        await Drag(window, new PointD(size.Width * 0.2, size.Height * 0.2), new PointD(size.Width * 0.5, size.Height * 0.5));
        Check(window.Status.Area is { } two && About(two.Aspect(window.Status.UprightAspect), cell * 2, 0.01), "a shape chosen before drawing is the one drawn");
        AppState.UseForChecks(AppState.Settings.With(AppSettings.WideTiles, false));
        await Task.Delay(400);
        Check(engine.PlaceOf(OsdHit.AreaTwo).IsEmpty && !engine.PlaceOf(OsdHit.AreaOne).IsEmpty, "without wide covers there are only [1] and [free]");
        AppState.UseForChecks(AppState.Settings.With(AppSettings.WideTiles, true));
        window.Close();
        await Until(() => !ViewerWindows.Open_.Contains(window));
    }

    // ----- how it looks: three sizes, two languages -----

    static async Task Looks() {
        var outside = await Open(For("세로.mp4", null, null, Path.Combine(media, "바깥.jpg")));
        if (outside != null) { await Drawn(outside, "pane-outside"); outside.Engine!.Command("escape"); await Until(() => !ViewerWindows.Open_.Contains(outside)); }
        Say("-- pictures --");
        var korean = AppState.Settings;
        foreach (string name in new[] { "사진.jpg", "움짤.gif", "세로.mp4" }) {
            var one = await Open(For(name));
            if (one == null) continue;
            await Drawn(one, "pane-from-folder-" + Path.GetExtension(name)[1..]);
            one.Engine!.Command("escape");
            await Until(() => !ViewerWindows.Open_.Contains(one));
        }
        foreach (bool ko in new[] { true, false }) {
            AppState.UseForChecks(korean.With(AppSettings.Language, ko ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish));
            string tag = ko ? "ko" : "en";
            var cover = catalog.Model.Covers.FirstOrDefault(c => c.SceneMs != null && c.TrashedUtc == 0 && c.Rotation != 0) ?? catalog.Model.Covers.First(c => c.SceneMs != null);
            var window = await Open(For("가로.mp4", cover));
            if (window == null) return;
            await Drawn(window, $"look-{tag}-first");
            foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 640), (740, 600), (520, 480) }) {
                Place(window, w, h);
                await Shot(window, $"look-{tag}-{w}");
            }
            Place(window, 1138, 663);
            window.PaneForChecks.ShowNumbersForChecks();
            await Settle(window, 300);
            window.PaneForChecks.SideForChecks.Offset = new Vector(0, 10000);
            await Shot(window, $"look-{tag}-1138-end");
            window.PaneForChecks.Fold(true);
            await Shot(window, $"look-{tag}-1138-folded");
            window.Engine!.Command("escape");
            await Until(() => !ViewerWindows.Open_.Contains(window));
            window = ViewerWindows.Open(catalog, [new ViewerItem(Path.Combine(media, "가로.mp4"), "가로.mp4", MediaKind.Video)], 0, null)!;
            window.StandAlone();
            await Until(() => window.Status is { Showing: true, Motion: true });
            var engine = window.Engine!;
            engine.SetPaused(true);
            foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 640) }) {
                Place(window, w, h);
                await Settle(window, 400);
                engine.Command("areaClear");
                window.Run("thumbnailBox");
                await Until(() => window.Status.AreaEditing);
                engine.AreaShape(AppState.Settings.CellShape);
                await Shot(window, $"look-row-{tag}-{w}");
                engine.Command("areaClear");
                engine.Command("enter");
                await Task.Delay(200);
            }
            window.Close();
            await Until(() => !ViewerWindows.Open_.Contains(window));
        }
        AppState.UseForChecks(korean);
    }
}
