using Avalonia;
using Avalonia.Controls;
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
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>What is used every day, once through: one file opened alone, its folder's list following, the turn keeping
/// the zoom, a box on a video and on a photo, the saving keys, the cover window's adjustments. Pictures in out.</summary>
public static class BasicsCheck {
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== every-day things ==");
        var videos = await Task.Run(TestMedia.Videos);
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(data, "media"), saves = Path.Combine(data, "saves");
        await Task.Run(() => {
            Directory.CreateDirectory(media);
            File.Copy(videos[0], Path.Combine(media, "b 영상.mp4"));
            File.Copy(TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3), Path.Combine(media, "c 사진.jpg"));
            File.Copy(videos[1], Path.Combine(media, "a 세로.mp4"));
        });
        var settings = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(settings);
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(catalog);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(TestMedia.Ffmpeg()!, TestMedia.Ffprobe()!); });
        ViewerSetup.NewFilesFolderForChecks = saves;
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        string file = Path.Combine(media, "b 영상.mp4");
        int Saved(string pattern) { try { return Directory.Exists(saves) ? Directory.EnumerateFiles(saves, pattern).Count(f => new FileInfo(f).Length > 500) : 0; } catch (IOException) { return 0; } }
        var window = ViewerWindows.Open(catalog, [new ViewerItem(file, "b 영상.mp4", MediaKind.Video)], 0, null)!;
        Place(window, 1138, 663);
        window.FollowFolder(media);
        Check(await Until(() => window.Status is { Showing: true, Motion: true }), "one file opens alone");
        Check(await Until(() => window.Status.Count >= 3 && window.Status.Index == 1), $"its folder follows: {window.Status.Index + 1} / {window.Status.Count}");
        var engine = window.Engine!;
        engine.Command("zoomIn"); engine.Command("zoomIn");
        await Until(() => window.Status.Zoom > 1.3);
        double zoom = window.Status.Zoom;
        engine.Command("turnRight");
        await Until(() => window.Status.Turn != 0);
        Check(Math.Abs(window.Status.Zoom - zoom) < 0.001, $"a turn keeps the zoom ({zoom:F2}, {window.Status.Zoom:F2})");
        await Shot(engine, "basics-turned");
        engine.Command("turnReset"); engine.Command("zoomIn"); engine.Command("zoomIn");
        await Task.Delay(300);
        double zoomNow = engine.PoseNow.Zoom;
        engine.Command("turn90left");
        await Task.Delay(500);
        Check(engine.PoseNow.Rotation == 270 && engine.PoseNow.Zoom == zoomNow, $"a quarter to the left at once, the zoom kept: {engine.PoseNow.Rotation}, {engine.PoseNow.Zoom:F2}");
        engine.Command("turn90");
        await Task.Delay(500);
        Check(engine.PoseNow.Rotation == 0 && engine.PoseNow.Zoom == zoomNow, "and a quarter to the right brings it back");
        engine.Command("turnReset"); engine.Command("zoomReset");
        engine.AreaShape(9.0 / 16);
        engine.Command("areaEdit");
        engine.HoldBarForChecks(true);
        await Task.Delay(300);
        // (In a window the bar has the strip under the picture to itself and covers nothing: it stays while a box is drawn.
        // Over the full screen it goes, as the bar's own rules say.)
        Check(!engine.PlaceOf(OsdHit.Bar).IsEmpty, "in a window the bar stays under the picture while a box is drawn");
        engine.HoldBarForChecks(false);
        Check(await Until(() => window.Status is { AreaEditing: true, Area: not null }), $"a box on the video, shape {window.Status.Area?.Aspect(window.Status.UprightAspect):F3}");
        await Shot(engine, "basics-box");
        engine.Command("enter");
        engine.Command("saveJpg");
        Check(await Until(() => engine.LastSaved != null), "jpg: " + engine.LastSaved);
        engine.SetPaused(true);
        // Every skip by its own time, on the real player (a paused video: it stays where the skip put it).
        await Task.Delay(800);
        bool ran = !window.Status.Paused;
        if (ran) { engine.Command("play"); await Until(() => window.Status.Paused); }
        async Task Skipped(string id, double from, double to) {
            engine.Seek(from); await Task.Delay(900);
            double was = window.Status.PositionMs;
            engine.Command(id); await Task.Delay(900);
            Check(Math.Abs(window.Status.PositionMs - was - (to - from)) < 60, $"{id}: {was:F0} to {window.Status.PositionMs:F0}");
        }
        await Skipped("skip5forward", 1000, 1500);
        await Skipped("skip6back", 2000, 1000);
        await Skipped("skip7forward", 1000, 1000);   // not added: does nothing
        var settingsBefore = AppState.Settings;
        AppState.UseForChecks(AppState.Settings.With(AppSettings.SkipTimes[1], 0.8));
        await Skipped("forward30", 1000, 1800);
        AppState.UseForChecks(settingsBefore);
        if (ran) { engine.Command("play"); await Until(() => !window.Status.Paused); }
        engine.Seek(1000); await Task.Delay(500); engine.Command("partCycle");
        await Until(() => window.Status.PartStartMs != null);
        engine.Seek(2500); await Task.Delay(500); engine.Command("partCycle");
        Check(await Until(() => window.Status.PartEndMs != null), $"part {window.Status.PartStartMs} to {window.Status.PartEndMs}");
        foreach (string format in new[] { "gif", "webp", "mp4" }) {
            // (What is made waits at first until no video is open in a large view: here it goes once the video is paused.)
            AppState.UseForChecks(settings.With(AppSettings.MovingFormat, format).With(AppSettings.MakeWhen, AppSettings.MakeAfterPlay));
            engine.Command("saveGif");
            await Task.Delay(300);
            engine.SetPaused(true);
            Check(await Until(() => Saved("*." + format) > 0, 60000), format + " of the part");
            await Task.Delay(400);
        }
        AppState.UseForChecks(settings.With(AppSettings.MovingFormat, "gif").With(AppSettings.MakeWhen, AppSettings.MakeAfterPlay));
        engine.Command("double"); await Task.Delay(200); engine.Command("saveGif");
        Check(await Until(() => Saved("*.gif") > 1, 60000), "a gif at double speed: " + string.Join(", ", Directory.EnumerateFiles(saves).Select(f => Path.GetFileName(f) + " " + new FileInfo(f).Length)));
        engine.Command("speedReset");
        engine.Command("makeCover");
        Check(await Until(() => window.LastCoverForChecks?.Made == true, 60000), $"a thumbnail was made, {window.LastCoverForChecks?.Cover?.Width} by {window.LastCoverForChecks?.Cover?.Height}");
        await Settle(window, 800);
        await Snap(window, "basics-viewer-strip");
        Check(await Until(() => FolderWindows.Open_.Count > 0, 5000), "the first time the album comes up");
        var firstAlbum = FolderWindows.Open_[0];
        Check(await Until(() => firstAlbum.Notices.Showing is { Stays: true }), "with a card that stays");
        Place(firstAlbum, 1138, 663);
        await Settle(firstAlbum, 900);
        await Snap(firstAlbum, "first-album");
        Check(firstAlbum.Notices.Showing is { Stays: true } && !firstAlbum.Notices.ClockRunning, "no clock closes it");
        firstAlbum.Notices.Buttons.Children.OfType<Button>().First(x => Equals(x.Content, AppSettings.Shape34)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Check(firstAlbum.Notices.Showing != null && AppState.Settings.Get(AppSettings.TileShape) == AppSettings.Shape34, "a shape can be tried with the card up");
        firstAlbum.Notices.Buttons.Children.OfType<Button>().First(x => Equals(x.Content, CoverTexts.FirstBack.Now)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Check(firstAlbum.Notices.Showing == null, "[back] closes it");
        foreach (var up in FolderWindows.Open_.ToList()) up.Close();
        foreach (var shelf in catalog.Model.Shelf.ToList()) await catalog.RemoveFolder(shelf.Id);
        engine.Command("next");
        Check(await Until(() => window.Status.Item?.Name == "c 사진.jpg" && window.Status.Showing && window.Status.AreaAvailable), "a box can be drawn on a photo");
        engine.AreaShape(9.0 / 16); engine.Command("areaEdit");
        await Until(() => window.Status.Area != null);
        await Shot(engine, "basics-photo-box");
        engine.Command("enter");
        engine.HoldBarForChecks(true);
        await Shot(engine, "same-photo");
        engine.HoldBarForChecks(false);
        window.OpenControlsForChecks(new PixelPoint(window.Position.X + 60, window.Position.Y + 40));
        await Task.Delay(600);
        if (window.ControlsForChecks?.WindowForChecks is { } menu) { await Snap(menu, "same-photo-controls"); window.ControlsForChecks!.Close(); }
        var options = OptionsWindow.Open(null);
        Place(options, 1138, 663);
        await Settle(options, 400);
        options.Go("skip", AppSettings.SkipCount.Key);
        await Task.Delay(300);
        await Snap(options, "basics-skips");
        options.Go("advanced", "keys");
        await Settle(options, 300);
        await Snap(options, "basics-shortcuts");
        options.Close();
        var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
        Place(folder, 1138, 663);
        await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Count > 2);
        await Settle(folder, 800);
        await Snap(folder, "basics-folder");
        ErrorLog.Flush(500);
        string errors = Path.Combine(data, "errors.txt");
        if (File.Exists(errors)) Fail("errors: " + await Task.Run(() => File.ReadAllText(errors)));
        // Another file opened in Windows: the same window takes it, and no folder window comes.
        folder.Close();
        await Task.Delay(300);
        string other = Path.Combine(media, "a 세로.mp4");
        AlbumPlayerApp.OpenAlone(catalog, other);
        Check(await Until(() => window.Status.Item?.Path == other && window.Status is { Showing: true, Motion: true }) && ViewerWindows.Open_.Count == 1 && FolderWindows.Open_.Count == 0, "another video opens in the one window that is up");
        Check(await Until(() => window.Status.Count >= 3 && window.Status.Index == 0), $"its folder follows there too: {window.Status.Index + 1} / {window.Status.Count}");
        // [앱 내 썸네일 설정]: draw, done, and the album shows with this file first.
        Check(!window.StripForChecks.IsVisible, "opened from Windows there is no column of thumbnails");
        await Snap(window, "inapp-player");
        engine.HoldBarForChecks(true);
        await Shot(engine, "same-video");
        engine.HoldBarForChecks(false);
        window.OpenControlsForChecks(new PixelPoint(window.Position.X + 60, window.Position.Y + 40));
        await Task.Delay(600);
        if (window.ControlsForChecks?.WindowForChecks is { } menu2) { await Snap(menu2, "same-video-controls"); window.ControlsForChecks!.Close(); }
        window.Run("coverWindow");
        Check(await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn), "[썸네일 만들기(,)] opens the column");
        Check(window.Status.Paused, "and the video waits");
        Check(FolderWindows.Open_.Count == 0, "no folder window yet");
        engine.Command("makeCover");
        Check(await Until(() => catalog.Model.IsKept(media), 60000), "saved there: the folder is added");
        await Task.Delay(1200);
        Check(FolderWindows.Open_.Count == 0 && window.IsVisible && !window.PaneForChecks.IsOn, "and no album comes up any more");
        await Shot(engine, "second-window-saved");
        // An album that is open on another page stays there, with its search.
        var album = FolderWindows.Open(AlbumPlayer.Core.Place.ThisPc)!;
        Place(album, 1138, 663);
        await Settle(album, 500);
        bool fullBefore = window.IsFullScreen;
        foreach (string name in new[] { "b 영상.mp4", "c 사진.jpg" }) {
            engine.Command("next");
            await Until(() => window.Status.Item?.Name == name && window.Status.Showing);
            int had = catalog.Model.CoverCount;
            int activated = 0;
            void Count(object? s, EventArgs e) => activated++;
            album.Activated += Count;
            engine.Command("makeCover");
            Check(await Until(() => catalog.Model.CoverCount == had + 1, 60000), "/ makes a thumbnail of " + name);
            await Task.Delay(1200);
            album.Activated -= Count;
            Check(activated == 0 && FolderWindows.Open_.Count == 1 && album.View.Place.Kind == PlaceKind.ThisPc && album.Notices.Showing == null && window.IsFullScreen == fullBefore, "the album stays behind, where it was");
            if (name.EndsWith("mp4", StringComparison.Ordinal)) Check(!window.Status.Paused, "and the video plays on");
            await Shot(engine, "second-" + (name.EndsWith("mp4", StringComparison.Ordinal) ? "video" : "photo"));
        }
        // Opened by hand, the folder has them first.
        album.Go(AlbumPlayer.Core.Place.Folder(media));
        Check(await Until(() => album.Tiles.Tiles.Count >= 3 && album.Tiles.Tiles[0] is { Name: "c 사진.jpg", Cover: not null }), "in the folder the last one is first: " + string.Join(", ", album.Tiles.Tiles.Select(t => t.Name)));
        album.Close();
        window.Close();
        await Task.Delay(1500);
        catalog.Close();
    }

    static async Task Shot(ViewerEngine engine, string name) {
        await Task.Delay(500);
        var got = new TaskCompletionSource<RawFrame?>();
        engine.WindowShot(f => got.TrySetResult(f));
        var frame = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (frame == null) { Fail("no picture of " + name); return; }
        await Task.Run(() => { Directory.CreateDirectory(OutFolder); FrameWork.SaveJpeg(FrameWork.Tight(frame), Path.Combine(OutFolder, name + ".jpg")); });
    }
}
