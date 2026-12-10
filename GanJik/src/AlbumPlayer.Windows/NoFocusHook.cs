using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static AlbumPlayer.Windows.Native;

namespace AlbumPlayer.Windows;

/// <summary>
/// Keeps check windows out of the person's way (the old app's gallery-checks\NoFocus.cs, for this toolkit).
/// 1. A hook on the calling thread refuses every activation there, so keyboard focus never moves.
/// 2. Every top-level window made on that thread becomes fully see-through and click-through, with no taskbar
///    button. It still exists, has its size and place, lays out and draws, but nothing shows or flashes.
///    A second hook puts the style back whenever the toolkit rewrites it.
/// Both hooks work only on top-level windows made by the thread that installed them. A child window (the video
/// area) is not touched: it is inside a hidden parent, so it does not show either. If another thread ever makes
/// a top-level window, that thread must call <see cref="Install"/> as well.
/// </summary>
public static unsafe class NoFocusHook {
    [ThreadStatic] static nint cbtHook;
    [ThreadStatic] static nint procHook;
    [ThreadStatic] static int depth;
    [ThreadStatic] static bool appWindows;

    /// <summary>True on a thread whose windows are being hidden (both hooks are in place).</summary>
    public static bool Installed => cbtHook != 0 && procHook != 0;

    /// <summary>Windows made on this thread from now on stay ordinary app windows (see <see cref="Install"/>).
    /// Give such a window an owner, or it gets a taskbar button.</summary>
    public static bool KeepAppWindows { get => appWindows; set => appWindows = value; }

    /// <param name="keepAppWindows">True: windows stay ordinary app windows (no tool-window style, still see-through
    /// and never activated). Windows places tool windows differently (a maximized tool window may cover the
    /// taskbar's place, an ordinary one may not), so checks of window placement turn this on.</param>
    /// <returns>True when both hooks are in place. False means windows made on this thread WOULD SHOW: the caller
    /// must not open any (a check that can't hide its windows does not run).</returns>
    public static bool Install(bool keepAppWindows = false) {
        if (Installed) return true;
        Remove();
        appWindows = keepAppWindows;
        uint thread = GetCurrentThreadId();
        cbtHook = SetWindowsHookEx(WH_CBT, &CbtProc, 0, thread);
        procHook = SetWindowsHookEx(WH_CALLWNDPROC, &CallWndProc, 0, thread);
        if (Installed) return true;
        Remove();   // half a pair hides nothing reliably
        return false;
    }

    public static void Remove() {
        if (cbtHook != 0) { UnhookWindowsHookEx(cbtHook); cbtHook = 0; }
        if (procHook != 0) { UnhookWindowsHookEx(procHook); procHook = 0; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint CbtProc(int code, nint wParam, nint lParam) {
        if (code == HCBT_ACTIVATE) return 1;            // refused: the window is never activated
        if (code == HCBT_CREATEWND) Hide(wParam);
        return CallNextHookEx(cbtHook, code, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint CallWndProc(int code, nint wParam, nint lParam) {
        if (code >= 0 && lParam != 0) {
            var m = (CWPSTRUCT*)lParam;
            if (m->Message == WM_SHOWWINDOW || (m->Message == WM_STYLECHANGED && (int)m->WParam == GWL_EXSTYLE)) Hide(m->Hwnd);
        }
        return CallNextHookEx(procHook, code, wParam, lParam);
    }

    // Never throws: an exception inside a hook would take the whole program down.
    static void Hide(nint window) {
        // The toolkit may put its own style back while ours is being set, and this answers again, nested.
        // The limit only guards against a runaway loop.
        if (window == 0 || depth > 100) return;
        depth++;
        try {
            if (((long)GetWindowLongPtr(window, GWL_STYLE) & WS_CHILD) != 0) return;
            long ex = (long)GetWindowLongPtr(window, GWL_EXSTYLE);
            long want = appWindows
                ? (ex | WS_EX_LAYERED | WS_EX_TRANSPARENT) & ~(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)
                : (ex | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
            if (want != ex) SetWindowLongPtr(window, GWL_EXSTYLE, (nint)want);
            SetLayeredWindowAttributes(window, 0, 0, LWA_ALPHA);
        } finally { depth--; }
    }

    /// <summary>For the checks: is this window see-through, click-through and unable to take the keyboard?</summary>
    public static bool IsHidden(nint window) {
        long ex = (long)GetWindowLongPtr(window, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYERED) == 0 || (ex & WS_EX_TRANSPARENT) == 0) return false;
        return GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags) && (flags & LWA_ALPHA) != 0 && alpha == 0;
    }

    /// <summary>No error boxes from Windows either (a missing DLL or a crash in a check must not open a window).</summary>
    public static void QuietErrors() => SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
}
