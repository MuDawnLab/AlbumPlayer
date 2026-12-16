using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static AlbumPlayer.Windows.Native;

namespace AlbumPlayer.Windows;

/// <summary>A picture of a window as Windows composes it: straight BGRA, top row first.</summary>
public sealed record WindowPicture(int Width, int Height, byte[] Bgra, int ClientLeft, int ClientTop) {
    /// <summary>The color at a point of the client area (device pixels): 0xAARRGGBB.</summary>
    public uint ClientPixel(int x, int y) {
        int px = x + ClientLeft, py = y + ClientTop;
        if (px < 0 || py < 0 || px >= Width || py >= Height) return 0;
        int i = (py * Width + px) * 4;
        return (uint)(Bgra[i + 3] << 24 | Bgra[i + 2] << 16 | Bgra[i + 1] << 8 | Bgra[i]);
    }
}

/// <summary>Reading a window's real place, size and pixels, for the checks (and later for window placement).</summary>
public static unsafe partial class WindowTools {
    // Windows opens its own device picker. Only the person can select a display.
    public static void ConnectDisplay() {
        const uint KEYEVENTF_KEYUP = 2;
        keybd_event(0x5B, 0, 0, 0);
        keybd_event(0x4B, 0, 0, 0);
        keybd_event(0x4B, 0, KEYEVENTF_KEYUP, 0);
        keybd_event(0x5B, 0, KEYEVENTF_KEYUP, 0);
    }

    public readonly record struct Edges(int Left, int Top, int Right, int Bottom) {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public override string ToString() => $"{Left},{Top}-{Right},{Bottom}";
    }

    public static Edges WindowRect(nint window) => GetWindowRect(window, out var r) ? new Edges(r.Left, r.Top, r.Right, r.Bottom) : default;

    /// <summary>The client area in screen pixels.</summary>
    public static Edges ClientRect(nint window) {
        if (!GetClientRect(window, out var r)) return default;
        var origin = new POINT();
        ClientToScreen(window, ref origin);
        return new Edges(origin.X, origin.Y, origin.X + r.Right, origin.Y + r.Bottom);
    }

    /// <summary>The whole monitor a window is on, and the part of it that is free of the taskbar.</summary>
    public static (Edges Monitor, Edges Work) Screen(nint window) {
        var info = new MONITORINFO { Size = sizeof(MONITORINFO) };
        if (!GetMonitorInfo(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), ref info)) return default;
        return (new Edges(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
            new Edges(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom));
    }

    public static double ScaleOf(nint window) => GetDpiForWindow(window) / 96.0;
    public static nint Foreground() => GetForegroundWindow();
    /// <summary>The window at the top of this window's chain of owners (a pop-up's or a tool window's main window; itself when it has none).</summary>
    public static nint RootOwner(nint window) => window == 0 ? 0 : GetAncestor(window, 3);   // GA_ROOTOWNER
    public static bool IsShownToWindows(nint window) => IsWindowVisible(window);
    public static long ExStyle(nint window) => (long)GetWindowLongPtr(window, GWL_EXSTYLE);
    public static long Style(nint window) => (long)GetWindowLongPtr(window, GWL_STYLE);

    /// <summary>Every top-level window the calling thread has made (the main window and its pop-ups).</summary>
    public static IReadOnlyList<nint> ThreadWindows() {
        found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), &Collect, 0);
        var result = found;
        found = null;
        return result;
    }
    [ThreadStatic] static List<nint>? found;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Collect(nint window, nint param) { found?.Add(window); return 1; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER {
        public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    /// <summary>
    /// What Windows draws for this window, whether or not it can be seen (a see-through check window gives the
    /// same picture as a visible one). Null when Windows can't provide it.
    /// </summary>
    public static WindowPicture? Capture(nint window) {
        if (!GetWindowRect(window, out var rect) || rect.Width <= 0 || rect.Height <= 0) return null;
        var client = ClientRect(window);
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER { Size = sizeof(BITMAPINFOHEADER), Width = rect.Width, Height = -rect.Height, Planes = 1, BitCount = 32 };
        nint bitmap = CreateDIBSection(dc, &header, 0, out nint bits, 0, 0);
        try {
            if (bitmap == 0 || bits == 0) return null;
            nint before = SelectObject(dc, bitmap);
            const uint PW_RENDERFULLCONTENT = 2;
            bool ok = PrintWindow(window, dc, PW_RENDERFULLCONTENT);
            SelectObject(dc, before);
            if (!ok) return null;
            var pixels = new byte[rect.Width * rect.Height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new WindowPicture(rect.Width, rect.Height, pixels, client.Left - rect.Left, client.Top - rect.Top);
        } finally {
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>How close together two presses must be to make a double click (Windows' own setting, in milliseconds).</summary>
    public static long DoubleClickMs => GetDoubleClickTime();
    [LibraryImport("user32.dll")] private static partial uint GetDoubleClickTime();
    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("psapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyWorkingSet(nint process);

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, uint attribute, int* value, uint size);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtrW(nint window, int index, nint value);

    /// <summary>Asks Windows 11 to round the corners of a window without a frame (and give it its shadow). Older
    /// Windows leaves the corners square.</summary>
    public static void RoundCorners(nint window) {
        int round = 2;   // DWMWCP_ROUND
        DwmSetWindowAttribute(window, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, &round, sizeof(int));
    }

    /// <summary>Gives a window that is not on screen yet its place and its size in one step (real pixels). Moved
    /// with the size it was born with, most of it can lie on the monitor next door, and Windows then counts it
    /// as that monitor's and gives it that monitor's scale.</summary>
    public static void PlaceUnseen(nint window, int x, int y, int width, int height) {
        const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        if (window != 0 && width > 0 && height > 0) Native.SetWindowPos(window, 0, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint window, uint attribute, int* value, uint size);

    /// <summary>The part of a window's own rectangle, at each of its edges, that is there for the mouse only and is not seen
    /// (a few pixels left, right and below on Windows 10 and 11).</summary>
    public static Edges UnseenFrame(nint window) {
        int* seen = stackalloc int[4];
        if (!GetWindowRect(window, out var r) || DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, seen, 16) != 0) return default;
        static int Part(int pixels) => pixels is > 0 and < 40 ? pixels : 0;
        return new Edges(Part(seen[0] - r.Left), Part(seen[1] - r.Top), Part(r.Right - seen[2]), Part(r.Bottom - seen[3]));
    }

    /// <summary>Puts what is seen of a window exactly here (real pixels).</summary>
    public static void PlaceSeen(nint window, Edges where, Edges frame) =>
        PlaceUnseen(window, where.Left - frame.Left, where.Top - frame.Top, where.Width + frame.Left + frame.Right, where.Height + frame.Top + frame.Bottom);

    /// <summary>Makes a window one that nobody sees and nothing touches (fully see-through, the mouse goes through
    /// it, it never comes in front), or puts it back to an ordinary window.</summary>
    public static void SetUnseen(nint window, bool on) {
        // (A check window is kept that way by its hook already.)
        if (window == 0 || NoFocusHook.Installed && NoFocusHook.IsHidden(window)) return;
        const long WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
        long ex = (long)GetWindowLongPtr(window, GWL_EXSTYLE);
        long to = on ? ex | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE : ex & ~(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
        if (to != ex) SetWindowLongPtrW(window, GWL_EXSTYLE, (nint)to);
        if (on) SetLayeredWindowAttributes(window, 0, 0, LWA_ALPHA);
    }

    /// <summary>Moves a window without changing its size, its order or which window is in front (real pixels).</summary>
    public static void MoveTo(nint window, int x, int y) {
        const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        if (window != 0) Native.SetWindowPos(window, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>True for a window that is fully see-through, lets the mouse through and never comes in front.</summary>
    public static bool IsUnseen(nint window) {
        const long WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
        long ex = (long)GetWindowLongPtr(window, GWL_EXSTYLE), all = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
        return (ex & all) == all && GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags) && (flags & LWA_ALPHA) != 0 && alpha == 0;
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);

    /// <summary>Makes a whole window this see-through (1 = solid). Used for the adjust panel while a value is
    /// being changed, so the picture shows through the small panel.</summary>
    public static void SetOpacity(nint window, double opacity) {
        // (A check window is kept fully see-through by its hook; it stays that way.)
        if (NoFocusHook.Installed && NoFocusHook.IsHidden(window)) return;
        long ex = (long)GetWindowLongPtr(window, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0) SetWindowLongPtrW(window, GWL_EXSTYLE, (nint)(ex | WS_EX_LAYERED));
        SetLayeredWindowAttributes(window, 0, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), LWA_ALPHA);
    }

    /// <summary>Hands memory the program is not using right now back to Windows (after the folder windows were
    /// minimized and their pictures let go). What is needed again is simply read back in.</summary>
    public static void TrimMemory() => EmptyWorkingSet(GetCurrentProcess());

    /// <summary>The top-level window that is in front at this point of the screen (real pixels); 0 for none.</summary>
    public static nint WindowAt(int x, int y) {
        nint window = WindowFromPoint(new POINT { X = x, Y = y });
        return window == 0 ? 0 : GetAncestor(window, 2);   // GA_ROOT
    }

    /// <summary>The window class Windows knows a window by ("Shell_TrayWnd" is the taskbar).</summary>
    public static string ClassOf(nint window) {
        char* name = stackalloc char[128];
        int length = GetClassName(window, name, 128);
        return length > 0 ? new string(name, 0, length) : "";
    }

    /// <summary>
    /// For the one check that needs a window in front of everything: brings a window of ours forward. Windows
    /// lets a program do that only right after input, so an Alt key is pressed and let go first (it does nothing
    /// by itself).
    /// </summary>
    public static bool BringForward(nint window) {
        const byte VK_MENU = 0x12;
        const uint KEYEVENTF_KEYUP = 2;
        keybd_event(VK_MENU, 0, 0, 0);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, 0);
        return SetForegroundWindow(window);
    }

    /// <summary>A second start lets the copy already running come to the front (Windows gave the start that right, not the copy).</summary>
    public static void LetOthersComeForward() => AllowSetForegroundWindow(-1);

    /// <summary>
    /// A window the program thinks is up but Windows keeps hidden (a start with "hidden" asked of it can take the first
    /// showing): shown for real, small in the taskbar when <paramref name="small"/>. Nothing for a window already shown.
    /// </summary>
    public static void ShowForReal(nint window, bool small) {
        const int SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9;
        if (window == 0) return;
        if (!IsWindowVisible(window)) Native.ShowWindow(window, small ? SW_SHOWMINNOACTIVE : SW_RESTORE);
        else if (!small && IsIconic(window)) Native.ShowWindow(window, SW_RESTORE);
    }

    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int key);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    /// <summary>Is the button of the mouse that drags held down right now? (The right one for a person who swapped them.)</summary>
    public static bool DragButtonDown() => (GetAsyncKeyState(GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0 ? 2 : 1) & 0x8000) != 0;

    /// <summary>Is any key of the keyboard held down right now? (The mouse's buttons are not counted.)</summary>
    public static bool AnyKeyDown() {
        for (int key = 8; key < 255; key++) if ((GetAsyncKeyState(key) & 0x8000) != 0) return true;
        return false;
    }

    /// <summary>Sends a key press to a window the way the keyboard does, without the window having the keyboard.</summary>
    public static void PressKey(nint window, int virtualKey) {
        const uint WM_KEYDOWN = 0x100, WM_KEYUP = 0x101;
        PostMessage(window, WM_KEYDOWN, virtualKey, 1);
        PostMessage(window, WM_KEYUP, virtualKey, unchecked((nint)0xC0000001));
    }
}
