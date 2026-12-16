using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

public enum HostMouse { Move, Leave, LeftDown, LeftUp, LeftDouble, RightDown, RightUp, MiddleDown, Wheel, Back, Forward, CaptureLost }

/// <summary>One thing the mouse did over the video area, in pixels of that area.</summary>
public readonly record struct HostMouseEvent(HostMouse Kind, int X, int Y, int Wheel = 0, bool Shift = false, bool Ctrl = false);

/// <summary>The mouse pointer's shape over the video area.</summary>
public enum HostCursor { Arrow = 32512, Cross = 32515, SizeAll = 32646, SizeWE = 32644, SizeNS = 32645, SizeNWSE = 32642, SizeNESW = 32643, Hand = 32649, None = 0 }

/// <summary>
/// The video area: a child window of our own that mpv draws in (design 5 and 7.1). It is made and destroyed by
/// the screen thread, whose window procedure does two things only: it turns each mouse message into numbers and
/// hands them on (the player's worker decides what they mean), and it answers "what pointer shape" from a value
/// the worker left for it. It never takes the keyboard: keys stay with the window around it.
///
/// mpv puts a child window of its own inside this one and that child swallows the mouse. <see cref="DisableChildren"/>
/// turns it off, and Windows then gives the mouse to this window instead ("if a child window is disabled, the
/// system passes the child's mouse input messages to the parent window").
/// </summary>
public sealed unsafe partial class VideoHost : IDisposable {
    const string ClassName = "GanJikVideoArea";
    const uint CS_DBLCLKS = 8, CS_OWNDC = 0x20;
    const uint WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000;
    const uint WM_DESTROY = 2, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202,
        WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_RBUTTONDBLCLK = 0x206, WM_MBUTTONDOWN = 0x207, WM_MOUSEWHEEL = 0x20A,
        WM_XBUTTONDOWN = 0x20B, WM_CAPTURECHANGED = 0x215, WM_MOUSELEAVE = 0x2A3, WM_ERASEBKGND = 0x14, WM_NCHITTEST = 0x84;
    const int HTCLIENT = 1, MA_NOACTIVATE = 3, MA_ACTIVATE = 1;
    const int MK_SHIFT = 4, MK_CONTROL = 8;

    static readonly Lock Gate = new();
    static bool registered;
    static readonly Dictionary<nint, VideoHost> Hosts = new();   // screen thread only

    readonly Action<HostMouseEvent> mouse;
    volatile int cursor = (int)HostCursor.Arrow;
    bool tracking, captured;

    public nint Handle { get; private set; }

    /// <summary>Counts every mouse message that arrived, for the checks.</summary>
    public int MouseMessages;
    /// <summary>How many times Windows asked for the pointer's shape here, for the checks.</summary>
    public int CursorAsked;

    /// <param name="mouse">Called on the screen thread for every mouse message: it must only queue and return.</param>
    public VideoHost(nint parent, Action<HostMouseEvent> mouse) {
        this.mouse = mouse;
        Register();
        Handle = CreateWindowEx(0, ClassName, "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS, 0, 0, 16, 16, parent, 0, GetModuleHandle(null), 0);
        if (Handle == 0) throw new InvalidOperationException("The video area could not be made (" + Marshal.GetLastPInvokeError() + ")");
        Hosts[Handle] = this;
    }

    static void Register() {
        lock (Gate) {
            if (registered) return;
            fixed (char* name = ClassName) {
                var c = new WNDCLASSEX {
                    Size = (uint)sizeof(WNDCLASSEX), Style = CS_DBLCLKS, WndProc = &Proc, Instance = GetModuleHandle(null),
                    Cursor = 0, Background = GetStockObject(4 /* BLACK_BRUSH */), ClassName = name,
                };
                if (RegisterClassEx(&c) == 0 && Marshal.GetLastPInvokeError() != 1410 /* already there */)
                    throw new InvalidOperationException("The video area's window class could not be registered");
            }
            registered = true;
        }
    }

    /// <summary>The pointer shape Windows is given the next time it asks. Any thread may set it.</summary>
    public HostCursor Cursor {
        get => (HostCursor)cursor;
        set {
            if (cursor == (int)value) return;
            cursor = (int)value;
            if (Handle != 0) PostMessage(Handle, RefreshCursor, 0, 0);
        }
    }

    /// <summary>
    /// Turns off every child window inside the video area (mpv's own), so the mouse reaches this window. Waits
    /// for the thread that owns each child to take note: call it from the player's worker, never the screen thread.
    /// Returns how many children there were.
    /// </summary>
    public int DisableChildren() {
        nint host = Handle;
        if (host == 0) return 0;
        int count = 0;
        for (nint child = GetWindow(host, 5 /* GW_CHILD */); child != 0; child = GetWindow(child, 2 /* GW_HWNDNEXT */)) {
            count++;
            if (IsWindowEnabled(child)) EnableWindow(child, false);
        }
        return count;
    }

    /// <summary>
    /// Makes every child window (mpv's) exactly as big as the video area, without waiting for its thread. mpv
    /// follows the area by itself, but now and then it misses the last of several quick changes (measured at step
    /// 3: after eight changes in a row it was once left one step behind); the worker calls this after each change
    /// and whenever mpv's own idea of its size differs from the area's.
    /// </summary>
    public void FitChildren() {
        nint host = Handle;
        if (host == 0 || !GetClientRect(host, out var area)) return;
        const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_ASYNCWINDOWPOS = 0x4000, SWP_NOOWNERZORDER = 0x200;
        for (nint child = GetWindow(host, 5); child != 0; child = GetWindow(child, 2)) {
            if (GetClientRect(child, out var now) && now.Right == area.Right && now.Bottom == area.Bottom) continue;
            SetWindowPos(child, 0, 0, 0, area.Right, area.Bottom, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
        }
    }

    /// <summary>The child windows inside the video area (mpv's), for the checks.</summary>
    public IReadOnlyList<(nint Window, bool Enabled, uint Thread)> Children() {
        var list = new List<(nint, bool, uint)>();
        for (nint child = GetWindow(Handle, 5); child != 0; child = GetWindow(child, 2))
            list.Add((child, IsWindowEnabled(child), GetWindowThreadProcessId(child, out _)));
        return list;
    }

    /// <summary>The size of the area in pixels. Asks Windows only; any thread.</summary>
    public (int Width, int Height) Size() {
        return Handle != 0 && GetClientRect(Handle, out var r) ? (r.Right, r.Bottom) : (0, 0);
    }

    /// <summary>The area's top left corner on the screen, in pixels.</summary>
    public (int X, int Y) ScreenOrigin() {
        var p = new POINT();
        if (Handle != 0) ClientToScreen(Handle, ref p);
        return (p.X, p.Y);
    }

    /// <summary>Lets go of the mouse if a drag holds it (the worker asks for this when a drag must end: Esc, another file).
    /// Windows lets only the thread a window belongs to let go of its mouse, and the worker is another one: the window is
    /// asked to do it itself. (Called there, ReleaseCapture did nothing and the area kept the mouse until the next click.)</summary>
    public void DropCapture() {
        if (captured && Handle != 0) PostMessage(Handle, WM_DROPCAPTURE, 0, 0);
    }

    const uint RefreshCursor = 0x8000 + 42;
    [LibraryImport("user32.dll")] private static partial int GetCursorPos(out long point);
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(long point);
    const uint WM_DROPCAPTURE = 0x8000 + 41;   // WM_APP + 41

    /// <summary>For the checks: the left button goes down at a place of the area, as Windows would say it (screen thread).</summary>
    public void PressForChecks(int x, int y) => Message(WM_LBUTTONDOWN, 1, (nint)((y << 16) | (x & 0xFFFF)));
    /// <summary>For the checks: the area holds the mouse right now (asked on the screen thread).</summary>
    public bool HoldsMouseForChecks => Handle != 0 && GetCapture() == Handle;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint Proc(nint window, uint message, nint wParam, nint lParam) {
        try {
            if (Hosts.TryGetValue(window, out var host)) {
                nint? answer = host.Message(message, wParam, lParam);
                if (answer.HasValue) return answer.Value;
            }
        } catch (Exception) { }   // nothing may leave a window procedure
        return DefWindowProc(window, message, wParam, lParam);
    }

    nint? Message(uint message, nint wParam, nint lParam) {
        switch (message) {
            case WM_MOUSEMOVE:
                if (!tracking) {
                    var track = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = 2 /* TME_LEAVE */, Window = Handle };
                    tracking = TrackMouseEvent(&track);
                }
                Send(HostMouse.Move, wParam, lParam);
                return 0;
            case WM_MOUSELEAVE:
                tracking = false;
                Send(HostMouse.Leave, 0, 0);
                return 0;
            case WM_LBUTTONDOWN:
                // The area holds the mouse while the button is down, so a drag that leaves the window still ends here.
                SetCapture(Handle);
                captured = true;
                Send(HostMouse.LeftDown, wParam, lParam);
                return 0;
            case WM_LBUTTONDBLCLK:
                SetCapture(Handle);
                captured = true;
                Send(HostMouse.LeftDouble, wParam, lParam);
                return 0;
            case WM_LBUTTONUP:
                if (captured) { captured = false; ReleaseCapture(); }
                Send(HostMouse.LeftUp, wParam, lParam);
                return 0;
            case WM_RBUTTONDOWN: case WM_RBUTTONDBLCLK: Send(HostMouse.RightDown, wParam, lParam); return 0;
            case WM_RBUTTONUP: Send(HostMouse.RightUp, wParam, lParam); return 0;
            case WM_MBUTTONDOWN: Send(HostMouse.MiddleDown, wParam, lParam); return 0;
            case WM_XBUTTONDOWN: Send(((wParam >> 16) & 0xFFFF) == 1 ? HostMouse.Back : HostMouse.Forward, wParam, lParam); return 1;
            case WM_MOUSEWHEEL: {
                // The wheel's place comes in screen pixels.
                var p = new POINT { X = (short)(lParam & 0xFFFF), Y = (short)((lParam >> 16) & 0xFFFF) };
                ScreenToClient(Handle, ref p);
                int keys = (int)(wParam & 0xFFFF);
                MouseMessages++;
                mouse(new HostMouseEvent(HostMouse.Wheel, p.X, p.Y, (short)((wParam >> 16) & 0xFFFF), (keys & MK_SHIFT) != 0, (keys & MK_CONTROL) != 0));
                return 0;
            }
            case WM_DROPCAPTURE:
                if (captured) { captured = false; ReleaseCapture(); }
                return 0;
            case WM_CAPTURECHANGED:
                if (captured && lParam != Handle) { captured = false; Send(HostMouse.CaptureLost, 0, 0); }
                return 0;
            case RefreshCursor:
                if (GetCursorPos(out long point) != 0 && WindowFromPoint(point) == Handle)
                    SetCursor(cursor == 0 ? 0 : LoadCursor(0, cursor));
                return 0;
            case WM_SETCURSOR:
                if ((lParam & 0xFFFF) != HTCLIENT) return null;
                CursorAsked++;
                int shape = cursor;
                SetCursor(shape == 0 ? 0 : LoadCursor(0, shape));
                return 1;
            case WM_MOUSEACTIVATE:
                // A click brings the window around the area forward as usual; this window itself never takes the keys.
                return null;
            case WM_DESTROY:
                Hosts.Remove(Handle);
                Handle = 0;
                return null;
        }
        return null;
    }

    void Send(HostMouse kind, nint wParam, nint lParam) {
        MouseMessages++;
        int keys = (int)(wParam & 0xFFFF);
        mouse(new HostMouseEvent(kind, (short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF), 0, (keys & MK_SHIFT) != 0, (keys & MK_CONTROL) != 0));
    }

    /// <summary>Destroys the window (screen thread). Does nothing if Windows already destroyed it with its parent.</summary>
    public void Dispose() {
        nint window = Handle;
        if (window == 0) return;
        Handle = 0;
        Hosts.Remove(window);
        DestroyWindow(window);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEX {
        public uint Size, Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> WndProc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TRACKMOUSEEVENT { public uint Size, Flags; public nint Window; public uint HoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] private static partial ushort RegisterClassEx(WNDCLASSEX* c);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint window);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] private static partial nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandle(string? name);
    [LibraryImport("gdi32.dll")] private static partial nint GetStockObject(int item);
    [LibraryImport("user32.dll")] private static partial nint SetCapture(nint window);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] private static partial nint GetCapture();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReleaseCapture();
    [LibraryImport("user32.dll")] private static partial nint SetCursor(nint cursor);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] private static partial nint LoadCursor(nint instance, nint name);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TrackMouseEvent(TRACKMOUSEEVENT* track);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint window, uint command);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enable);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowEnabled(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClientRect(nint window, out RECT rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClientToScreen(nint window, ref POINT point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ScreenToClient(nint window, ref POINT point);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
