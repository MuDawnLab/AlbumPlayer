using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Layer 4: what only a real window at the monitor's real scale can show. A maximized window must sit exactly on
/// the screen's work area with nothing cut (the old app's own-title-bar windows hung past the edges and lost
/// bottom row clipped), and full screen must cover the whole monitor.
/// The window under test is an ordinary window (not a tool window, which Windows places by other rules); it is
/// owned by a hidden one, so it has no taskbar button either.
/// </summary>
public static class FrameCheck {
    public static async Task Run() {
        Say("== shared window frame at the real scale ==");
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var owner = new Window { Width = 10, Height = 10, ShowInTaskbar = false, WindowDecorations = WindowDecorations.None };
        owner.Show();
        await Settle(owner, 100);

        foreach (int percent in new[] { 100, 150 }) {
            AppState.UseForChecks(AppState.Settings.With(AppSettings.UiScale, percent));
            NoFocusHook.KeepAppWindows = true;   // from here on: ordinary windows, still see-through and never active
            var window = new ProbeWindow { ShowInTaskbar = false };
            Place(window, 900, 600);
            window.Show(owner);
            await Settle(window, 300);
            nint handle = Handle(window);
            long ex = WindowTools.ExStyle(handle);
            Say($"-- text and button size {percent}% (ex style 0x{ex:X}) --");
            Check(NoFocusHook.IsHidden(handle) && (ex & 0x80) == 0, "hidden, and an ordinary window (not a tool window)");
            var (monitor, work) = WindowTools.Screen(handle);
            double render = window.RenderScaling;

            // Maximized: what the window shows covers the work area exactly.
            window.WindowState = WindowState.Maximized;
            await Settle(window, 500);
            var rect = WindowTools.WindowRect(handle);
            var client = WindowTools.ClientRect(handle);
            var off = window.OffScreenMargin;
            var shown = Shown(window, window.ScaleRoot);
            Say($"      monitor {monitor}, work area {work}; window {rect}, client {client}; off-screen margin {off}; content {shown}");
            Check(Math.Abs(shown.Left - work.Left) <= 1 && Math.Abs(shown.Top - work.Top) <= 1 && Math.Abs(shown.Right - work.Right) <= 1 && Math.Abs(shown.Bottom - work.Bottom) <= 1,
                $"maximized: what it shows is the work area ({shown} on {work})");
            var close = Shown(window, window.TitleBar.CloseButton);
            Check(close.Top >= work.Top && close.Right <= work.Right && close.Height >= 20 * render * percent / 100 - 2,
                $"maximized: the close button is whole and inside the screen ({close})");
            var body = Shown(window, window.Body!);
            Check(body.Bottom <= work.Bottom + 1 && body.Bottom >= work.Bottom - 1, $"maximized: the bottom row ends at the work area's bottom ({body.Bottom} / {work.Bottom})");
            var picture = await Snap(window, $"frame-max-{percent}");
            if (picture != null) {
                // The very last pixel row inside the work area is drawn with the page's colors (the old app left it
                // black): the page background, or a card that reaches the bottom.
                // (A few places along the row: a line of a card's words may cross it at one of them.)
                uint[] bottom = [.. new[] { 300, 500, 700 }.Select(x => picture.ClientPixel((int)((shown.Left - client.Left) + x * render), (int)(shown.Bottom - client.Top - 2)))];
                Check(bottom.Any(p => Near(p, 0xECEEF1, 6) || Near(p, 0xF4F5F7, 6)), $"maximized: the last row of pixels is painted ({string.Join(" ", bottom.Select(Hex))})");
            }

            // The title bar's maximize button brings it back, and its drawing follows.
            window.ToggleMaximize();
            await Settle(window, 400);
            Check(window.WindowState == WindowState.Normal && window.ScaleRoot.Margin == default, "restore: back to a window with no extra margin");

            // Full screen, and from full screen straight to maximized (one click on the maximize button).
            window.ToggleFullScreen();
            await Settle(window, 500);
            var full = WindowTools.WindowRect(handle);
            Check(window.IsFullScreen && full.Left == monitor.Left && full.Top == monitor.Top && full.Right == monitor.Right && full.Bottom == monitor.Bottom,
                $"full screen covers the whole monitor ({full})");
            var fullShown = Shown(window, window.ScaleRoot);
            Check(fullShown.Bottom == monitor.Bottom && fullShown.Top == monitor.Top, $"full screen: content reaches top and bottom ({fullShown})");
            window.ToggleMaximize();
            await Settle(window, 500);
            Check(window.WindowState == WindowState.Maximized, "from full screen, the maximize button lands on a maximized window");
            var again = Shown(window, window.ScaleRoot);
            Check(Math.Abs(again.Bottom - work.Bottom) <= 1 && Math.Abs(again.Right - work.Right) <= 1, $"and it is on the work area again ({again})");
            window.ToggleFullScreen();
            await Settle(window, 400);
            window.ToggleFullScreen();
            await Settle(window, 400);
            Check(window.WindowState == WindowState.Maximized, "leaving full screen goes back to what it was before (maximized)");

            // Minimum size follows the text size but never passes the screen.
            window.WindowState = WindowState.Normal;
            await Settle(window, 300);
            double areaWidth = work.Width / render, areaHeight = work.Height / render;
            Check(Math.Abs(window.MinWidth - Math.Min(480 * percent / 100.0, areaWidth)) < 0.5 && window.MinHeight <= areaHeight + 0.5,
                $"smallest size is 480x360 at this text size, inside the screen ({window.MinWidth:F0}x{window.MinHeight:F0})");
            window.Close();
            NoFocusHook.KeepAppWindows = false;
            await Task.Delay(100);
        }
        await OverFullScreen(owner);
        owner.Close();
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }

    // A window maximized while another of ours is full screen on the same monitor covers the whole monitor (the
    // strip where the taskbar was would otherwise show the full-screen window behind it), and sits on the work
    // area again when full screen ends. Hidden windows show where each window is placed; that the taskbar really
    // steps back and comes forward again needs windows the person can see ("overfull", run by hand).
    static async Task OverFullScreen(Window owner) {
        Say("-- maximized while another window of ours is full screen --");
        AppState.UseForChecks(AppState.Settings.With(AppSettings.UiScale, 100));
        NoFocusHook.KeepAppWindows = true;
        var below = new ProbeWindow { ShowInTaskbar = false };
        var above = new ProbeWindow { ShowInTaskbar = false };
        Place(below, 900, 600);
        Place(above, 700, 500);
        below.Show(owner);
        above.Show(owner);
        await Settle(above, 300);
        var (monitor, work) = WindowTools.Screen(Handle(above));
        bool Covers(Window w, WindowTools.Edges area) {
            var shown = Shown(w, ((AppWindow)w).ScaleRoot);
            return Math.Abs(shown.Left - area.Left) <= 1 && Math.Abs(shown.Top - area.Top) <= 1 && Math.Abs(shown.Right - area.Right) <= 1 && Math.Abs(shown.Bottom - area.Bottom) <= 1;
        }

        below.ToggleFullScreen();
        await Settle(below, 500);
        above.ToggleMaximize();
        await Settle(above, 600);
        Check(Covers(above, monitor) && above.IsMaximized && !above.IsFullScreen && above.CoversMonitor,
            $"maximized over a full-screen window: it covers the whole monitor and is still a maximized window ({Shown(above, above.ScaleRoot)})");
        Check(below.IsFullScreen && !below.CoversMonitor, "the window below is the one in full screen");

        below.ToggleFullScreen();
        await Settle(above, 600);
        Check(Covers(above, work) && above.WindowState == WindowState.Maximized && !above.CoversMonitor,
            $"full screen ended: it is on the work area again ({Shown(above, above.ScaleRoot)})");

        below.ToggleFullScreen();
        await Settle(above, 600);
        Check(Covers(above, monitor) && above.IsMaximized, $"full screen begun under a maximized window: it covers the monitor ({Shown(above, above.ScaleRoot)})");

        // F11 on the covering window is full screen proper; leaving it comes back to maximized (covering, as the other is still full).
        above.ToggleFullScreen();
        await Settle(above, 500);
        Check(above.IsFullScreen && !above.IsMaximized, "F11 on it: full screen proper");
        above.ToggleFullScreen();
        await Settle(above, 600);
        Check(above.IsMaximized && !above.IsFullScreen, "and back to maximized");

        above.ToggleMaximize();
        await Settle(above, 500);
        Check(above.WindowState == WindowState.Normal && !above.IsMaximized, "restore: an ordinary window again");

        // The full-screen window is closed while the other is maximized over it.
        above.ToggleMaximize();
        await Settle(above, 500);
        below.Close();
        await Settle(above, 600);
        Check(Covers(above, work) && above.WindowState == WindowState.Maximized, $"the full-screen window was closed: the maximized one is on the work area ({Shown(above, above.ScaleRoot)})");
        above.Close();
        NoFocusHook.KeepAppWindows = false;
        await Task.Delay(100);
    }

    // The part of the screen a control covers, in real pixels.
    static WindowTools.Edges Shown(TopLevel top, Visual visual) {
        var a = visual.PointToScreen(new Point(0, 0));
        var b = visual.PointToScreen(new Point(visual.Bounds.Width, visual.Bounds.Height));
        return new WindowTools.Edges(a.X, a.Y, b.X, b.Y);
    }
}
