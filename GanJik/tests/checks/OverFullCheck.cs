using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

/// <summary>
/// Carried from step 1: a window maximized while a full-screen window of ours is on the same monitor. While a
/// full-screen window is in front Windows moves the taskbar out of the way; a window maximized over it then sits on
/// the work area only, exposing a strip of the full-screen window underneath. What must hold: nothing of the full-screen window shows around a maximized window, and when
/// full screen ends the maximized window is on the work area again. This is the one check that needs windows the
/// person can see and that come to the front: a hidden window is never the front window, so the taskbar never steps
/// back for it. It runs only with GANJIK_CHECK_SHOW=1, shows made-up photos, and takes about ten seconds.
/// </summary>
public static class OverFullCheck {
    public static async Task Run() {
        Say("== a window maximized over a full-screen window (windows the person can see) ==");
        if (Environment.GetEnvironmentVariable("GANJIK_CHECK_SHOW") != "1") {
            Say("      needs visible windows: run with GANJIK_CHECK_SHOW=1. Skipped.");
            return;
        }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string photos = await Task.Run(() => MadeUp.PhotoFolder("강아지 사진", 240));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data);
        var place = CorePlace.Folder(photos);
        FolderWindow? folder = null;
        try {
            folder = new FolderWindow(opened.Catalog, place) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
            FolderWindows.Track(folder);
            folder.Show();
            await Settle(folder, 400);
            nint a = Handle(folder);
            WindowTools.BringForward(a);
            await Settle(folder, 300);
            Check(WindowTools.Foreground() == a, "the folder window is the front window");
            var (monitor, work) = WindowTools.Screen(a);
            int strip = monitor.Bottom - work.Bottom;
            Say($"      monitor {monitor}, work area {work}; the taskbar takes {strip} px at the bottom");
            if (strip <= 0) { Say("      the taskbar is not at the bottom of this monitor (or hides itself): nothing to see here. Skipped."); return; }
            int x = (monitor.Left + monitor.Right) / 2, y = monitor.Bottom - Math.Max(2, strip / 2);
            nint o = 0, b = 0;
            string Who(nint window) => window == a ? "the full-screen folder window" : window == o && o != 0 ? "the maximized window" : window == b && b != 0 ? "the second folder window"
                : WindowTools.ClassOf(window) == "Shell_TrayWnd" ? "the taskbar" : "another window (" + WindowTools.ClassOf(window) + ")";
            nint At() => WindowTools.WindowAt(x, y);

            folder.ToggleFullScreen();
            await Settle(folder, 800);
            var full = WindowTools.WindowRect(a);
            Check(folder.IsFullScreen && full.Left == monitor.Left && full.Bottom == monitor.Bottom && full.Right == monitor.Right, $"the folder window is full screen ({full})");
            Say("      full screen: where the taskbar was, there is now " + Who(At()));

            // 1. A window that belongs to it (Guide & Options), maximized over it.
            var options = OptionsWindow.Open(folder);
            await Settle(options, 500);
            o = Handle(options);
            options.ToggleMaximize();
            await Settle(options, 900);
            var shown = Shown(options.ScaleRoot);
            Say($"      options maximized over it: it shows {shown}; where the taskbar was: {Who(At())}");
            Check(At() != a, "maximized over full screen: nothing of the full-screen window shows under it");
            Check(shown.Left == monitor.Left && shown.Top == monitor.Top && shown.Right == monitor.Right && shown.Bottom == monitor.Bottom, $"it covers the whole monitor ({shown})");
            Check(options.IsMaximized && !options.IsFullScreen && options.TitleBar.IsVisible, "and it is a maximized window to the person: title bar, restore button, not full screen proper");
            var close = Shown(options.TitleBar.CloseButton);
            Check(close.Top >= monitor.Top && close.Right <= monitor.Right && close.Bottom > close.Top, $"its close button is whole and on the screen ({close})");

            // 2. Full screen ends while it is maximized: it sits on the work area, and the taskbar is back in front.
            folder.ToggleFullScreen();
            await Settle(folder, 900);
            shown = Shown(options.ScaleRoot);
            Say($"      full screen ended: it shows {shown}; where the taskbar is: {Who(At())}");
            Check(Math.Abs(shown.Bottom - work.Bottom) <= 1 && Math.Abs(shown.Top - work.Top) <= 1 && Math.Abs(shown.Right - work.Right) <= 1, $"after full screen ended it is on the work area ({shown} on {work})");
            Check(options.WindowState == WindowState.Maximized && options.IsMaximized && options.TitleBar.IsVisible, "and it is still a maximized window with its title bar");
            Check(WindowTools.ClassOf(At()) == "Shell_TrayWnd", "the taskbar is back in front (" + Who(At()) + ")");

            // 3. Full screen begins while it is already maximized.
            folder.ToggleFullScreen();
            await Settle(folder, 900);
            WindowTools.BringForward(o);
            await Settle(options, 500);
            shown = Shown(options.ScaleRoot);
            Say($"      full screen began under it: it shows {shown}; where the taskbar was: {Who(At())}");
            Check(At() != a, "full screen begun under a maximized window: nothing of the full-screen window shows under it");

            // 4. Restored, it is an ordinary window again; maximized once more it covers as before.
            options.ToggleMaximize();
            await Settle(options, 600);
            Check(options.WindowState == WindowState.Normal && !options.IsMaximized, "restore: an ordinary window again (" + options.WindowState + ")");
            var normal = WindowTools.WindowRect(o);
            Check(normal.Right - normal.Left < monitor.Right - monitor.Left && normal.Bottom - normal.Top < monitor.Bottom - monitor.Top, $"and smaller than the screen ({normal})");
            options.Close();
            await Settle(folder, 300);

            // 5. A second folder window (it belongs to no other window), maximized over the full-screen one.
            var second = FolderWindows.Open(place, folder);
            if (Check(second != null, "a second folder window opened")) {
                await Settle(second!, 500);
                b = Handle(second!);
                WindowTools.BringForward(b);
                second!.ToggleMaximize();
                await Settle(second, 900);
                shown = Shown(second.ScaleRoot);
                Say($"      second folder window maximized over it: it shows {shown}; where the taskbar is: {Who(At())}");
                Check(At() != a, "a second folder window maximized over full screen: nothing of the full-screen window shows under it");
                second.Close();
                await Settle(folder, 300);
            }
            folder.ToggleFullScreen();
            await Settle(folder, 500);
        } finally {
            folder?.Close();
            await Task.Delay(200);
            FolderWindows.ResetForChecks();
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }

    // The part of the screen a control covers, in real pixels.
    static WindowTools.Edges Shown(Visual visual) {
        var a = visual.PointToScreen(new Point(0, 0));
        var b = visual.PointToScreen(new Point(visual.Bounds.Width, visual.Bounds.Height));
        return new WindowTools.Edges(a.X, a.Y, b.X, b.Y);
    }
}
