using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>
/// The window that makes moving pictures under a real mouse and keyboard (as Windows' own messages): every press, double
/// press, drag, wheel turn and key of the old app's window, one by one. The letters before each line are the table's.
/// </summary>
public static partial class MovingFeelCheck {
    static Task<bool> Until(Func<bool> done, int ms = 30000) => MadeUp.Until(done, ms);
    static string media = "", data = "", ffmpeg = "", ffprobe = "";
    static Catalog catalog = null!;

    static async Task Open(string language, Func<SettingsSnapshot, SettingsSnapshot>? more = null) {
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "movingfiles");
        media = Path.Combine(root, "media");
        data = Path.Combine(root, "data-" + Guid.NewGuid().ToString("N"));
        ffmpeg = TestMedia.Ffmpeg()!;
        ffprobe = TestMedia.Ffprobe()!;
        await Task.Run(() => MadeUp.MovingMedia(ffmpeg, media));
        var settings = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, language).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(more?.Invoke(settings) ?? settings);
        var opened = await MadeUp.Open(data, before: MadeUp.NoDrives);
        catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(catalog);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(data, "saves");
        MovingPane.ForgetForChecks();
    }

    static string Video(string name) => Path.Combine(media, name);

    static async Task<MovingPane> Window(string name, double position = 3000, double width = 1280, double height = 672, Func<MovingStart, MovingStart>? more = null) {
        var start = new MovingStart { Path = Video(name), PositionMs = position };
        var w = MovingHere.Open(null, catalog, more?.Invoke(start) ?? start);
        Place(w, width, height);
        Check(await Until(() => w.ReadyForChecks), name + " opens and its preview plays");
        await Settle(w, 150);
        return w;
    }

    static async Task Close(MovingPane w) { w.Close(); await Task.Delay(60); }

    static async Task End() {
        await Task.Delay(800);
        ErrorLog.Flush(500);
        string errors = Path.Combine(data, "errors.txt");
        if (File.Exists(errors)) Fail("errors: " + await Task.Run(() => File.ReadAllText(errors)));
        string[] left = await Task.Run(() => Directory.Exists(Path.Combine(data, "work")) ? Directory.GetFiles(Path.Combine(data, "work"), "moving-*") : []);
        Check(left.Length == 0, "E14 nothing is left in the work folder" + (left.Length > 0 ? ": " + string.Join(", ", left) : ""));
        catalog.Close();
        ViewerSetup.NewFilesFolderForChecks = null;
        await Task.Delay(300);
        try { await Task.Run(() => Directory.Delete(data, true)); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }

    // ----- pictures of the window, to lay beside the old app's -----

    public static async Task Pictures() {
        Say("== pictures of the window ==");
        foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
            await Open(language);
            string tag = language == AppSettings.LanguageKorean ? "ko" : "en";
            foreach (var (name, short_) in new[] { ("wide.mp4", "wide"), ("tall.mp4", "tall") })
                foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 672), (640, 663) }) {
                    var window = await Window(name, 3000, w, h);
                    await Until(() => window.StripForChecks.MissingExactForChecks == 0 && !double.IsNaN(window.StateForChecks.At), 15000);
                    await Settle(window, 500);
                    await Snap(window, $"moving-{tag}-{short_}-{w}");
                    var a = window.ArrangedForChecks;
                    Say($"      {tag} {short_} {w}x{h}: folded {a.Folded}, the card beside the preview {a.CardAside}, hints in the last row {a.HintsInRow}, preview {window.FrameBoxForChecks.Width}x{window.FrameBoxForChecks.Height}");
                    if (w == 1280) {
                        // The column scrolled to its end, and with the folds and the crop frame open.
                        string name_ = $"moving-{tag}-{short_}-1280";
                        var side = window.SideForChecks;
                        async Task Shot(string what) { side.ScrollToEnd(); await Settle(window, 250); await Snap(window, name_ + what); }
                        await Shot("-end");
                        window.AdjustForChecks.SetOpen(true);
                        await Shot("-adjust");
                        window.AdjustForChecks.SetOpen(false);
                        await Press(new Hand(window), window.StyleForChecks.OpenerForChecks);
                        await Shot("-style");
                        await Press(new Hand(window), window.StyleForChecks.OpenerForChecks);
                        await Press(new Hand(window), window.CropButton);
                        await Until(() => window.CropReadyForChecks, 8000);
                        await Settle(window, 250);
                        await Snap(window, name_ + "-crop");
                    }
                    if (w == 640) {
                        await new Hand(window).Click(window.ButtonsForChecks.Fold);
                        await Settle(window, 250);
                        await Snap(window, $"moving-{tag}-{short_}-640-more");
                    }
                    await Close(window);
                }
            // In the large view itself: the video, the moving picture in its place, and the video again.
            if (tag == "ko") {
                ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
                var viewer = ViewerWindows.Open(catalog, [new ViewerItem(Video("wide.mp4"), "wide.mp4", MediaKind.Video, new FileInfo(Video("wide.mp4")).Length)], 0, null)!;
                Place(viewer, 1280, 672);
                await Until(() => viewer.Status is { Showing: true } s && s.PositionMs > 1500, 20000);
                viewer.Engine!.Command("turnRight");
                viewer.Engine!.SetPaused(true);
                await Settle(viewer, 600);
                await Snap(viewer, "moving-view-1-video");
                viewer.Run("movingWindow");
                await Until(() => viewer.Moving is { ReadyForChecks: true }, 20000);
                await Settle(viewer, 800);
                await Snap(viewer, "moving-view-2-making");
                viewer.Moving?.Close();
                await Settle(viewer, 800);
                await Snap(viewer, "moving-view-3-video");
                var ended = viewer.Engine!.Ended;
                viewer.Close();
                await Task.WhenAny(ended, Task.Delay(4000));
                ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = false;
            }
            await End();
        }
    }
}
