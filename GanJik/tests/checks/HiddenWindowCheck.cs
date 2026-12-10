using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first, step 1, number 3: does the hidden-window way of the old app (see-through, click-through, no
/// taskbar button, never active) work on this toolkit's windows? A hidden window must still lay out, draw, take
/// keys sent to it and give a true picture of itself, and the window the person is working in must stay in front.
/// </summary>
public static class HiddenWindowCheck {
    public static async Task Run() {
        Say("== hidden real window ==");
        nint before = WindowTools.Foreground();
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));

        var window = new ProbeWindow();
        // (Small enough for every screen it runs on: a 2560x1600 screen at 225% has a work area of 1138x663.)
        Place(window, 1100, 600);
        window.Show();
        await Settle(window, 400);
        nint handle = Handle(window);
        Check(handle != 0, "the window has a real handle");

        // 1. Nobody sees it and it takes nothing from the person.
        long ex = WindowTools.ExStyle(handle);
        Check(NoFocusHook.IsHidden(handle), $"see-through and click-through (ex style 0x{ex:X})");
        Check((ex & 0x80) != 0 && (ex & 0x40000) == 0, "no taskbar button (tool window, not app window)");
        Check((ex & 0x8000000) != 0, "can't be activated by a click");
        Check(WindowTools.Foreground() == before, "the window in front before is still in front");
        Check(!window.IsActive, "the toolkit does not think the window is active");
        Check(WindowTools.IsShownToWindows(handle), "to Windows it is a shown window (so it lays out and draws)");

        // 2. It is a real window at a real scale.
        double scale = WindowTools.ScaleOf(handle);
        var rect = WindowTools.WindowRect(handle);
        var client = WindowTools.ClientRect(handle);
        var (monitor, work) = WindowTools.Screen(handle);
        Say($"      monitor {monitor}, work area {work}, scale {scale * 100:F0}%, window {rect}, client {client}");
        Check(Math.Abs(window.RenderScaling - scale) < 0.001, $"the toolkit draws at the monitor's scale ({window.RenderScaling:F2})");
        Check(Math.Abs(client.Width - 1100 * scale) <= 2 && Math.Abs(client.Height - 600 * scale) <= 2,
            $"client area is 1100x600 at that scale ({client.Width}x{client.Height} px)");
        // 30 units is 67.5 pixels at 225%: the layout rounds it to whole pixels, so it may be a fraction of a unit off.
        Check(Math.Abs(window.TitleBar.Bounds.Height - TitleBar.BarHeight) < 0.5 && window.TitleBar.Bounds.Width >= 1099, $"laid out: title bar {window.TitleBar.Bounds}");

        // 3. It keeps drawing.
        int frames = 0;
        bool counting = true;
        void Count(TimeSpan _) { frames++; if (counting) window.RequestAnimationFrame(Count); }
        window.RequestAnimationFrame(Count);
        window.Notices.Show(new Notice("그리는 중인지 보는 알림", Kind: NoticeKind.Busy));   // the spinner keeps frames coming
        await Task.Delay(600);
        counting = false;
        Check(frames >= 15, $"frames keep coming while something moves ({frames} in 0.6 s)");

        // 4. Its picture is true: the colors Windows composes are the ones the theme says.
        var picture = await Snap(window, "hidden-light");
        if (Check(picture != null, "Windows gives a picture of the hidden window")) {
            uint bar = picture!.ClientPixel((int)(200 * scale), (int)(15 * scale));
            uint page = picture.ClientPixel((int)(900 * scale), (int)(120 * scale));
            Check(Near(bar, 0xECEEF1), $"title bar is the light theme's Paper #ECEEF1 (got {Hex(bar)})");
            Check(Near(page, 0xECEEF1), $"page background is Paper (got {Hex(page)})");
            int painted = 0;
            for (int y = 40; y < 600; y += 7) for (int x = 20; x < 760; x += 7) if (!Near(picture.ClientPixel((int)(x * scale), (int)(y * scale)), 0xECEEF1, 6)) painted++;
            Check(painted > 300, $"text and cards are in the picture ({painted} sampled points differ from the background)");
        }

        // 5. A dark theme repaints the same hidden window.
        AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeDark));
        await Settle(window, 250);
        var dark = await Snap(window, "hidden-dark");
        if (dark != null) {
            uint bar = dark.ClientPixel((int)(200 * scale), (int)(15 * scale));
            Check(Near(bar, 0x17191C), $"after switching, title bar is the dark theme's Paper #17191C (got {Hex(bar)})");
        }
        // "Follow Windows": the colors are the ones Windows is set to right now.
        AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeSystem));
        await Settle(window, 250);
        var windowsSays = Application.Current!.PlatformSettings!.GetColorValues().ThemeVariant;
        var followed = await Snap(window, "hidden-follow-windows");
        if (followed != null) {
            uint bar = followed.ClientPixel((int)(200 * scale), (int)(15 * scale));
            bool windowsIsDark = windowsSays == Avalonia.Platform.PlatformThemeVariant.Dark;
            Check(Near(bar, windowsIsDark ? 0x17191Cu : 0xECEEF1u), $"following Windows ({windowsSays}): title bar is {Hex(bar)}");
        }
        AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeLight));

        // 6. Pop-ups are top-level windows of the same thread: they are hidden too.
        var tipTarget = window.TitleBar.CloseButton;
        ToolTip.SetIsOpen(tipTarget, true);
        await Settle(window, 250);
        var all = WindowTools.ThreadWindows().Where(WindowTools.IsShownToWindows).ToList();
        Check(all.Count >= 2, $"the tooltip is a window of its own ({all.Count} shown top-level windows on this thread)");
        Check(all.All(NoFocusHook.IsHidden), "every shown top-level window of this thread is hidden, the pop-up included");
        ToolTip.SetIsOpen(tipTarget, false);

        // 7. Keys reach it the way the keyboard sends them, without it having the keyboard.
        const int VK_F11 = 0x7A;
        WindowTools.PressKey(handle, VK_F11);
        await Settle(window, 500);
        Check(window.IsFullScreen, "F11 sent to the hidden window puts it in full screen");
        var full = WindowTools.WindowRect(handle);
        Check(full.Left == monitor.Left && full.Top == monitor.Top && full.Right == monitor.Right && full.Bottom == monitor.Bottom,
            $"full screen covers the whole monitor ({full} on {monitor})");
        Check(NoFocusHook.IsHidden(handle), "still hidden in full screen (the toolkit rewrote the window style, the hook put it back)");
        WindowTools.PressKey(handle, VK_F11);
        await Settle(window, 500);
        Check(!window.IsFullScreen && window.WindowState == WindowState.Normal, "F11 again brings it back to a window");
        Check(NoFocusHook.IsHidden(handle), "still hidden back in a window");

        Check(WindowTools.Foreground() == before, "after all of it the person's window is still in front");
        window.Close();
        await Task.Delay(100);
    }
}
