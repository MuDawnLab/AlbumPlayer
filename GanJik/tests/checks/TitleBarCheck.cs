using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The title bar after full screen: its words and its four buttons are drawn, and what is pressed is the button. What
/// is drawn is compared with what is drawn once everything in the bar has been measured anew: they must be the same.
/// </summary>
public static partial class TitleBarCheck {
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    static uint[] Pixels(WindowPicture picture, AppWindow w, Visual part) {
        double s = w.RenderScaling;
        var at = part.TranslatePoint(default, w) ?? default;
        double scale = UiScale.Current;
        int x0 = (int)Math.Ceiling(at.X * s), y0 = (int)Math.Ceiling(at.Y * s), wide = (int)(part.Bounds.Width * scale * s), high = (int)(part.Bounds.Height * scale * s);
        var found = new uint[Math.Max(0, wide * high)];
        for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++) found[y * wide + x] = picture.ClientPixel(x0 + x, y0 + y) & 0xFFFFFF;
        return found;
    }

    static int Ink(uint[] pixels) => pixels.Length == 0 ? 0 : pixels.Count(p => !Near(p, pixels[0], 40));

    /// <summary>The bar as it is drawn now; the same once measured anew.</summary>
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, uint message, nint w, nint l);

    /// <summary>The mouse, as Windows tells the window of it (the person's own is not touched).</summary>
    static async Task Mouse(Window w, double x, double y) {
        SendMessage(Handle(w), 0x200, 0, (nint)(uint)(((int)(y * w.RenderScaling) & 0xFFFF) << 16 | (int)(x * w.RenderScaling) & 0xFFFF));
        await Task.Delay(250);
    }

    /// <summary>Everything the window shows, and the same once all of it is measured anew.</summary>
    static async Task Same(AppWindow w, string what, string name) {
        await Settle(w, 300);
        var now = await Snap(w, name);
        Layouts.Renew(w);
        await Settle(w, 300);
        var anew = WindowTools.Capture(Handle(w));
        int other = now == null || anew == null || now.Bgra.Length != anew.Bgra.Length ? -1 : Enumerable.Range(0, now.Bgra.Length / 4).Count(i => Math.Abs(now.Bgra[i * 4] - anew.Bgra[i * 4]) + Math.Abs(now.Bgra[i * 4 + 1] - anew.Bgra[i * 4 + 1]) + Math.Abs(now.Bgra[i * 4 + 2] - anew.Bgra[i * 4 + 2]) > 48);
        Check(other == 0, $"{what}: the whole window, other than measured anew: {other}");
    }

    static async Task<bool> Whole(AppWindow w, string what, string? name = null) {
        await Settle(w, 250);
        var bar = w.TitleBar;
        if (!bar.IsVisible) { Fail(what + ": the title bar is hidden"); return false; }
        var picture = await Snap(w, name ?? "titlebar");
        if (picture == null) { Fail("no picture"); return false; }
        var buttons = new[] { ("minimize", bar.MinimizeButton), ("maximize", bar.MaximizeButton), ("full screen", bar.FullScreenButton), ("close", bar.CloseButton) }.Where(b => b.Item2 != null).ToList();
        var said = new List<string>();
        bool good = true;
        foreach (var (title, found) in buttons) {
            var button = found!;
            int ink = Ink(Pixels(picture, w, button));
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), w) ?? default;
            bool hit = w.InputHitTest(center) is Visual v && v.GetSelfAndVisualAncestors().Contains(button);
            said.Add($"{title} {ink}{(hit ? "" : " (not pressed there)")}");
            good &= ink > 10 && hit;
        }
        int words = Ink(Pixels(picture, w, bar.TitleText));
        said.Add($"title \"{bar.TitleText.Text}\" {words}");
        good &= string.IsNullOrEmpty(bar.TitleText.Text) || words > 10;
        var now = Pixels(picture, w, bar);
        Layouts.Renew(bar);
        await Settle(w, 150);
        var again = WindowTools.Capture(Handle(w));
        var anew = again == null ? [] : Pixels(again, w, bar);
        int other = anew.Length != now.Length ? -1 : now.Zip(anew).Count(p => !Near(p.First, p.Second, 16));
        said.Add($"other than measured anew: {other}");
        return Check(good && other == 0, $"{what}: {string.Join(", ", said)}");
    }

    public static async Task Run() {
        Say("== the title bar after full screen ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string one = Path.Combine(room.Media, "영상.mp4"), two = Path.Combine(room.Media, "이름이 훨씬 더 길어서 제목 줄에서 자리를 많이 차지하는 영상.mp4");
            await Task.Run(() => { File.Copy(video, one); File.Copy(video, two); });
            ViewerItem Item(string f) => new(f, Path.GetFileName(f), FileKinds.Of(f), new FileInfo(f).Length);
            async Task<ViewerWindow> Open() {
                var made = ViewerWindows.Open(room.Catalog, [Item(one), Item(two)], 0, null)!;
                Place(made, 1000, 600);
                await Until(() => made.Status is { Showing: true, Motion: true }, 10000);
                await Settle(made, 600);
                return made;
            }
            async Task Full(ViewerWindow v, bool on) {
                v.Run("fullScreen");
                if (!await Until(() => v.IsFullScreen == on && v.TitleBar.IsVisible == !on, 4000)) Fail("Enter did not " + (on ? "go into" : "leave") + " full screen");
                await Task.Delay(500);
            }
            async Task DownAndUp(Window v) { v.WindowState = WindowState.Minimized; await Task.Delay(700); ShowWindow(Handle(v), 4 /* SW_SHOWNOACTIVATE */); await Task.Delay(900); }

            var view = await Open();
            await Whole(view, "as it opens", "120-a-opened");
            await Full(view, true);
            await Full(view, false);
            await Whole(view, "an ordinary window, Enter, Enter", "120-b-ordinary");
            view.ToggleMaximize();
            await Whole(view, "maximized", "120-c-maximized");
            await Full(view, true);
            await Full(view, false);
            await Whole(view, "maximized, Enter, Enter", "120-d-maximized-again");
            await Full(view, true);
            await Full(view, false);
            await Whole(view, "and once more", "120-d2-maximized-again");
            await Full(view, true);
            view.Run("next");
            await Until(() => view.TitleBar.TitleText.Text?.Contains("이름이") == true, 5000);
            await Task.Delay(500);
            await Full(view, false);
            await Whole(view, "the next file meanwhile, then Enter", "120-e-next-file");
            view.ToggleMaximize();
            await Whole(view, "an ordinary window again", "120-f-restored");
            await Full(view, true);
            view.Run("previous");
            await Until(() => view.TitleBar.TitleText.Text?.Contains("이름이") == false, 5000);
            view.ToggleMaximize();
            await Until(() => view.IsMaximized, 4000);
            await Whole(view, "the maximize button in full screen", "120-g-maximize-button");
            await DownAndUp(view);
            await Whole(view, "minimized and up", "120-h-minimized");
            await Full(view, true);
            await DownAndUp(view);
            await Full(view, false);
            await Whole(view, "minimized and up in full screen, then Enter", "120-i-minimized-full");
            await Full(view, true);
            AppState.Change(AppSettings.Language, AppSettings.LanguageEnglish);
            await Task.Delay(300);
            await Full(view, false);
            await Whole(view, "another language meanwhile", "120-j-language");
            await Full(view, true);
            AppState.Change(AppSettings.UiScale, "150");
            AppState.Change(AppSettings.Theme, AppSettings.ThemeDark);
            await Task.Delay(400);
            await Full(view, false);
            await Whole(view, "another size and theme meanwhile", "120-k-size-theme");
            AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
            AppState.Change(AppSettings.UiScale, "100");
            AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
            await Settle(view, 400);

            // How long it takes to come back, and how often it is drawn meanwhile.
            foreach (bool maximized in new[] { true, false }) {
                if (view.IsMaximized != maximized) { view.ToggleMaximize(); await Settle(view, 500); }
                var took = new List<double>();
                var held = new List<double>();
                using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
                for (int i = 0; i < 16; i++) {
                    await Full(view, true);
                    await Task.Delay(300);
                    double from = LagWatch.Now;
                    view.Run("fullScreen");
                    await Frames(view, 2);
                    took.Add(LagWatch.Now - from);
                    await Task.Delay(700);
                    held.Add(watch.Between(from, LagWatch.Now).LongestMs);
                }
                Say($"      {(maximized ? "maximized" : "ordinary")}: from Enter to the second frame {took.Order().ElementAt(took.Count / 2):F0} ms in the middle ({took.Min():F0} to {took.Max():F0}); the screen thread was held {held.Order().ElementAt(held.Count / 2):F0} ms in the middle ({held.Min():F0} to {held.Max():F0})");
            }
            view.Close();
            await Until(() => !ViewerWindows.Open_.Contains(view), 5000);

            // Over a folder window in full screen.
            var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 1138, 663);
            folder.Show();
            await Settle(folder, 400);
            folder.ToggleFullScreen();
            await Task.Delay(900);
            await Whole(folder, "the folder window in full screen", "120-l-folder-full");
            await Mouse(folder, 400, 0);
            await Whole(folder, "the folder window in full screen, the mouse at the top line", "120-l2-folder-full-mouse");
            await Mouse(folder, 400, 300);
            var over = await Open();
            over.ToggleMaximize();
            await Task.Delay(600);
            await Whole(over, "maximized over it", "120-m-covering");
            await Full(over, true);
            await Full(over, false);
            await Whole(over, "maximized over it, Enter, Enter", "120-n-covering-again");
            // The person's own words: the title bar only white, with no buttons (the toolkit's strip over it).
            foreach (double y in new[] { 0.0, 1, 20 }) {
                await Mouse(over, 400, y);
                await Whole(over, $"maximized over it, the mouse {y:F0} from the top", $"120-n2-covering-mouse-{y:F0}");
            }
            await Mouse(over, 400, 300);
            await Full(over, true);
            await Mouse(over, 400, 0);
            await Snap(over, "120-n3-full-mouse");
            await Full(over, false);
            await Whole(over, "the mouse at the top line in full screen, then Enter", "120-n4-covering-after-mouse");
            await Full(over, true);
            over.Run("next");
            await Until(() => over.TitleBar.TitleText.Text?.Contains("이름이") == true, 5000);
            await Full(over, false);
            await Whole(over, "with the next file", "120-o-covering-next");
            over.Close();
            await Until(() => !ViewerWindows.Open_.Contains(over), 5000);
            folder.ToggleFullScreen();
            await Task.Delay(900);
            await Whole(folder, "the folder window out of full screen", "120-p-folder");
            folder.Close();
            await Compare(room);
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally { await NightCheck.Close(room); }
    }

    // The compare window: its bars and its title bar come and go in full screen, and their words change meanwhile.
    static async Task Compare(NightCheck.Room room) {
        string photos = Path.Combine(room.Data, "닮은 사진"), source = await Task.Run(() => SimilarChecks.Folder(1000));
        await Task.Run(() => {
            Directory.CreateDirectory(photos);
            foreach (string file in Directory.GetFiles(source, "*.jpg", SearchOption.AllDirectories).Order().Take(42)) File.Copy(file, Path.Combine(photos, Path.GetFileName(file)));
        });
        var catalog = room.Catalog;
        catalog.RecycleForChecks = _ => throw new InvalidOperationException("nothing is to be deleted here");
        var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
        Place(window, 1280, 672);
        FolderWindows.Track(window);
        window.Show();
        await Settle(window, 300);
        var search = catalog.Similar;
        search.Folders.Clear();
        search.AddFolder(photos);
        search.Start(quick: false);
        await Until(() => !search.Busy && !search.Grouping && search.Near.Count > 0, 60000);
        var compare = SimilarCompareWindow.Open(window, catalog, search.Near[0], null, null);
        Place(compare, 1280, 672);
        await Until(() => compare.ReadyForChecks, 8000);
        await Settle(compare, 400);
        compare.ToggleFullScreen();
        await Task.Delay(3200);
        Check(compare.IsFullScreen && !compare.TitleBar.IsVisible, "the compare window in full screen: its bars are gone");
        AppState.Change(AppSettings.Language, AppSettings.LanguageEnglish);
        await Task.Delay(400);
        await Mouse(compare, 400, 0);
        // (Windows says at once that the mouse left: the person's own is elsewhere. So the window is told here that it is still there.)
        compare.PointerForChecks(new Point(400, 0));
        await Whole(compare, "the compare window in full screen, another language meanwhile, the mouse at the top line", "120-q-compare-full");
        await Same(compare, "the same", "120-q2-compare-full");
        compare.PointerForChecks(new Point(400, 350));
        Check(!compare.TitleBar.IsVisible, "its bars are gone again");
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
        await Task.Delay(400);
        compare.ToggleFullScreen();
        await Task.Delay(700);
        await Whole(compare, "the compare window out of full screen", "120-r-compare");
        await Same(compare, "the same", "120-r2-compare");
        compare.Close();
        await Until(() => SimilarCompareWindow.ChainForChecks.IsCompleted, 10000);
        window.Close();
    }
}
