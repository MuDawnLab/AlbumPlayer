using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// Step 3, measure first: the mouse path over the video (design 7.1) and pop-ups above the video (7.4).
// A hidden window can't show either, so this one runs only with visible windows (GANJIK_CHECK_SHOW=1). It moves
// the real pointer for a few seconds and puts it back where it was.
public static partial class MpvProbe {
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MOUSEINPUT Mouse;
        [FieldOffset(8)] public KEYBDINPUT Key;
    }
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public uint Size, Flags; public nint Cursor; public POINT Pos; }

    [LibraryImport("user32.dll")] private static unsafe partial uint SendInput(uint count, INPUT* inputs, int size);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(POINT point);
    [LibraryImport("user32.dll")] private static partial nint GetFocus();
    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint FindWindow(string? className, string? title);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint window, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GetCursorInfo(CURSORINFO* info);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] private static partial nint LoadCursor(nint instance, nint name);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")] private static partial uint GetPixel(nint dc, int x, int y);

    const uint MouseMove = 1, LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 0x10, Wheel = 0x800, Absolute = 0x8000, VirtualDesk = 0x4000;

    static unsafe void MouseTo(int x, int y, uint extra = 0, int data = 0) {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        var input = new INPUT { Type = 0 };
        input.Mouse.Dx = (int)Math.Round((x - left) * 65535.0 / Math.Max(1, width - 1));
        input.Mouse.Dy = (int)Math.Round((y - top) * 65535.0 / Math.Max(1, height - 1));
        input.Mouse.Flags = MouseMove | Absolute | VirtualDesk | extra;
        input.Mouse.Data = unchecked((uint)data);
        SendInput(1, &input, sizeof(INPUT));
    }

    static unsafe void MouseButton(uint flags, int data = 0) {
        var input = new INPUT { Type = 0 };
        input.Mouse.Flags = flags;
        input.Mouse.Data = unchecked((uint)data);
        SendInput(1, &input, sizeof(INPUT));
    }

    static unsafe void Key(ushort vk) {
        var inputs = stackalloc INPUT[2];
        inputs[0] = new INPUT { Type = 1 }; inputs[0].Key.Vk = vk;
        inputs[1] = new INPUT { Type = 1 }; inputs[1].Key.Vk = vk; inputs[1].Key.Flags = 2;
        SendInput(2, inputs, sizeof(INPUT));
    }

    static unsafe nint CursorNow() {
        var info = new CURSORINFO { Size = (uint)sizeof(CURSORINFO) };
        return GetCursorInfo(&info) ? info.Cursor : 0;
    }

    static uint ScreenPixel(int x, int y) {
        nint dc = GetDC(0);
        uint color = GetPixel(dc, x, y);   // 0x00BBGGRR
        ReleaseDC(0, dc);
        return 0xFF000000 | (color & 0xFF) << 16 | (color & 0xFF00) | (color >> 16 & 0xFF);
    }

    public static async Task Mouse() {
        Say("== mpv probe: the mouse over the video, and pop-ups above it (visible windows) ==");
        if (Environment.GetEnvironmentVariable("GANJIK_CHECK_SHOW") != "1") {
            Say("      skipped: this needs windows that show and the real pointer. Set GANJIK_CHECK_SHOW=1 to run it.");
            return;
        }
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count == 0) { Fail("the lab's made-up videos were not found"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        GetCursorPos(out var pointerBefore);

        var events = new ConcurrentQueue<HostMouseEvent>();
        var player = new Player();
        player.Area.Mouse = e => events.Enqueue(e);
        int wheelAtWindow = 0, keysAtWindow = 0;
        player.Window.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => wheelAtWindow++, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        player.Window.AddHandler(InputElement.KeyDownEvent, (_, _) => keysAtWindow++, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        await player.Open(900, 560, false);
        var ready = await player.Events.Ready.Task;
        if (!Check(ready.Ok, "mpv started: " + ready.Problem)) return;
        await player.Load(videos[0]);
        await Settle(player.Window, 200);
        WindowTools.BringForward(Handle(player.Window));
        await Task.Delay(300);

        var host = player.Host;
        var origin = host.ScreenOrigin();
        var size = host.Size();
        int cx = origin.X + size.Width / 2, cy = origin.Y + size.Height / 2;
        nint top = Handle(player.Window);
        Say($"      video area {size.Width}x{size.Height} at {origin.X},{origin.Y}; scale {WindowTools.ScaleOf(top):F2}");

        // Before: mpv's own child window is what the mouse finds.
        nint under = WindowFromPoint(new POINT { X = cx, Y = cy });
        var children = host.Children();
        Say($"      before: the window under the pointer is {(under == host.Handle ? "our video area" : children.Any(c => c.Window == under) ? "mpv's child window (" + WindowTools.ClassOf(under) + ")" : WindowTools.ClassOf(under))}");
        events.Clear();
        MouseTo(cx, cy); await Task.Delay(60); MouseTo(cx + 12, cy + 6); await Task.Delay(120);
        int movesBefore = events.Count;
        Say($"      before: moving over the video gave our area {movesBefore} mouse messages");

        // Way A: turn mpv's child off, from a worker (it waits for mpv's window thread).
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int count = 0;
        await player.Do(_ => count = host.DisableChildren());
        double disableMs = clock.Elapsed.TotalMilliseconds;
        under = WindowFromPoint(new POINT { X = cx, Y = cy });
        Check(count > 0 && under == host.Handle, $"way A: with mpv's child turned off ({count} child, {disableMs:F1} ms on the worker) the window under the pointer is our video area");

        // Moving.
        events.Clear();
        for (int i = 0; i < 10; i++) { MouseTo(cx - 100 + i * 20, cy + i * 3); await Task.Delay(16); }
        await Task.Delay(120);
        var moves = events.Where(e => e.Kind == HostMouse.Move).ToList();
        Check(moves.Count >= 5, $"moving over the video reaches our area: {moves.Count} moves, the last at {(moves.Count > 0 ? moves[^1].X + "," + moves[^1].Y : "-")} (pointer at {cx + 80 - origin.X},{cy + 27 - origin.Y})");

        // The pointer's shape follows what the worker left for it.
        host.Cursor = HostCursor.SizeWE;
        MouseTo(cx + 81, cy + 27); await Task.Delay(120);
        nint shape = CursorNow();
        Check(shape == LoadCursor(0, (int)HostCursor.SizeWE) && host.CursorAsked > 0, $"the pointer's shape over the video is ours (asked {host.CursorAsked} times; a left-right arrow now: {shape == LoadCursor(0, (int)HostCursor.SizeWE)})");
        host.Cursor = HostCursor.Arrow;

        // A drag that leaves the window and ends outside it.
        events.Clear();
        int barY = origin.Y + size.Height - 30;
        MouseTo(origin.X + 200, barY); await Task.Delay(40);
        MouseButton(LeftDown); await Task.Delay(60);
        for (int i = 1; i <= 8; i++) { MouseTo(origin.X + 200 + i * 60, barY + i * 2); await Task.Delay(16); }
        int outsideX = origin.X + size.Width + 160, outsideY = origin.Y + size.Height + 120;
        MouseTo(outsideX, outsideY); await Task.Delay(60);
        MouseButton(LeftUp); await Task.Delay(150);
        var drag = events.ToList();
        bool down = drag.Any(e => e.Kind == HostMouse.LeftDown), up = drag.Any(e => e.Kind == HostMouse.LeftUp);
        var lastMove = drag.LastOrDefault(e => e.Kind == HostMouse.Move);
        bool wentOutside = lastMove.X > size.Width || lastMove.Y > size.Height;
        Check(down && up && wentOutside, $"a drag that leaves the window still ends at our area: down {down}, last move at {lastMove.X},{lastMove.Y} (outside: {wentOutside}), up {up}");

        // A drag cut off by another program coming forward (what Alt+Tab does): the taskbar is brought forward.
        int deactivated = 0;
        player.Window.Deactivated += (_, _) => deactivated++;
        events.Clear();
        MouseTo(origin.X + 300, barY); await Task.Delay(40);
        MouseButton(LeftDown); await Task.Delay(60);
        MouseTo(origin.X + 360, barY); await Task.Delay(40);
        nint tray = FindWindow("Shell_TrayWnd", null);
        bool switched = tray != 0 && WindowTools.BringForward(tray);
        await Task.Delay(300);
        bool lost = events.Any(e => e.Kind == HostMouse.CaptureLost);
        MouseButton(LeftUp); await Task.Delay(120);
        Check(lost || deactivated > 0, $"another program coming forward in the middle of a drag is noticed (taskbar brought forward: {switched}; capture lost: {lost}; the window was told it is no longer in front: {deactivated > 0})");
        WindowTools.BringForward(top);
        await Task.Delay(300);

        // Double click, right click.
        events.Clear();
        MouseTo(cx, cy); await Task.Delay(40);
        MouseButton(LeftDown); MouseButton(LeftUp); await Task.Delay(40);
        MouseButton(LeftDown); MouseButton(LeftUp); await Task.Delay(150);
        bool doubled = events.Any(e => e.Kind == HostMouse.LeftDouble);
        MouseButton(RightDown); MouseButton(RightUp); await Task.Delay(150);
        bool right = events.Any(e => e.Kind == HostMouse.RightDown) && events.Any(e => e.Kind == HostMouse.RightUp);
        Check(doubled && right, $"double click {doubled}, right click {right}");

        // The wheel: where does it go?
        events.Clear();
        wheelAtWindow = 0;
        MouseButton(Wheel, 120); await Task.Delay(60);
        MouseButton(Wheel, -120); await Task.Delay(200);
        int wheelAtArea = events.Count(e => e.Kind == HostMouse.Wheel);
        Check(wheelAtArea + wheelAtWindow >= 2, $"the wheel over the video: {wheelAtArea} at our area, {wheelAtWindow} at the window around it (both are listened to)");

        // Keys stay with the window around the video after clicking on the video.
        nint focus = GetFocus();
        keysAtWindow = 0;
        Key(0x41); await Task.Delay(200);   // A
        Check(keysAtWindow > 0 && focus != host.Handle && !children.Any(c => c.Window == focus),
            $"after clicking on the video the keys still go to the window ({keysAtWindow} key press seen; focus is {(focus == top ? "the window itself" : focus == 0 ? "nothing" : WindowTools.ClassOf(focus))})");

        // After a new file the child must still be off (force-window keeps it).
        await player.Load(videos[Math.Min(1, videos.Count - 1)]);
        await Task.Delay(200);
        var after = host.Children();
        Check(after.Count == children.Count && after.All(c => !c.Enabled), $"after the next file mpv's child is the same window and still off ({after.Count} child, enabled: {string.Join(",", after.Select(c => c.Enabled))})");

        // ----- pop-ups above the video (design 7.4) -----
        Say("-- pop-ups above the video --");
        var card = new Border { Width = 260, Height = 150, Background = new SolidColorBrush(Color.FromRgb(0x20, 0xC0, 0x40)), Child = new TextBlock { Text = "popup", Margin = new Thickness(12) } };
        var flyout = new Flyout { Content = card, Placement = PlacementMode.Center, ShowMode = FlyoutShowMode.Standard };
        flyout.ShowAt(player.Area);
        await Task.Delay(500);
        nint overVideo = WindowFromPoint(new POINT { X = cx, Y = cy });
        nint overRoot = GetAncestor(overVideo, 2);
        uint pixel = ScreenPixel(cx + 60, cy + 40);
        bool popupOnTop = overRoot != top && Near(pixel, 0xFF20C040, 12);
        Check(popupOnTop, $"a pop-up opened over the video is a window of its own in front of it (under the pointer: {(overRoot == top ? "the video window" : "the pop-up")}, the pixel there is {Hex(pixel)}, the pop-up is #20C040)");
        flyout.Hide();
        await Task.Delay(200);
        uint videoPixel = ScreenPixel(cx + 60, cy + 40);
        Check(!Near(videoPixel, 0xFF20C040, 12), $"with the pop-up closed the video shows there again ({Hex(videoPixel)})");

        var menu = new ContextMenu { Items = { new MenuItem { Header = "하나" }, new MenuItem { Header = "둘" }, new MenuItem { Header = "셋" } } };
        menu.Open(player.Area);
        await Task.Delay(400);
        var menuWindows = WindowTools.ThreadWindows().Where(w => w != top && WindowTools.IsShownToWindows(w)).ToList();
        bool menuOver = false;
        foreach (nint w in menuWindows) {
            var r = WindowTools.WindowRect(w);
            if (r.Width < 20 || r.Height < 20) continue;
            nint at = GetAncestor(WindowFromPoint(new POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height / 2 }), 2);
            if (at == w && r.Left < origin.X + size.Width && r.Right > origin.X && r.Top < origin.Y + size.Height && r.Bottom > origin.Y) menuOver = true;
        }
        Check(menuOver, $"a right-click menu opened on the video shows in front of it ({menuWindows.Count} pop-up window)");
        menu.Close();

        ToolTip.SetTip(player.Area, "풍선말");
        ToolTip.SetIsOpen(player.Area, true);
        await Task.Delay(400);
        var tipWindows = WindowTools.ThreadWindows().Where(w => w != top && WindowTools.IsShownToWindows(w)).ToList();
        Check(tipWindows.Count > 0, $"a tooltip of the video area is a window of its own too ({tipWindows.Count})");
        ToolTip.SetIsOpen(player.Area, false);

        await Task.Delay(100);
        await player.Close();
        SetCursorPos(pointerBefore.X, pointerBefore.Y);
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
