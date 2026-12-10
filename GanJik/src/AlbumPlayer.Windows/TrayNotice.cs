using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// The program's system tray icon and Windows balloon notification shown while finishing background tasks after all windows close.
///
/// Reference (learn.microsoft.com): Windows' own notifications with buttons ("app
/// notifications") are sent with the Windows App SDK, and a packaged (MSIX) program must also be registered for them in its manifest;
/// neither copy of this program has those. Shell_NotifyIcon with NIF_INFO "Display[s] a balloon notification" (a title, the text and an
/// icon) and needs nothing of that; NIIF_RESPECT_QUIET_TIME: not shown during "quiet time". How Windows 10 and 11 draw such a balloon the
/// pages do not say, and it was not seen here: whoever uses this shows a small window of its own instead when notifications are not
/// welcome now (SHQueryUserNotificationState), or when Windows did not say within a few seconds that it was shown (NIN_BALLOONSHOW).
/// A balloon has no buttons: what it would offer is done when it or the icon is clicked.
///
/// Made and used on the screen thread (its messages come there). Windows shutting down or signing out is never held up by it.
/// </summary>
public sealed unsafe partial class TrayNotice : IDisposable {
    const uint Callback = 0x400 + 77;
    const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4, Version4 = 4;
    const uint NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifInfo = 0x10, NifShowTip = 0x80;
    const uint NiifUser = 0x4, NiifLargeIcon = 0x20, NiifRespectQuietTime = 0x80;
    const uint NinSelect = 0x400, NinKeySelect = 0x401, NinBalloonShow = 0x402, NinBalloonHide = 0x403, NinBalloonTimeout = 0x404, NinBalloonUserClick = 0x405;
    const uint WmContextMenu = 0x7B;
    const int AcceptsNotifications = 5;
    const string ClassName = "GanJik.TrayNotice";

    [StructLayout(LayoutKind.Sequential)]
    struct NotifyIconData {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint TimeoutOrVersion;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WndClass {
        public uint Style; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> Proc; public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background; public char* MenuName; public char* ClassName;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShellNotifyIcon(uint message, NotifyIconData* data);
    [LibraryImport("shell32.dll")] private static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint ExtractIconEx(string file, int index, nint* large, nint* small, uint count);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")] private static partial nint LoadIcon(nint instance, nint name);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial ushort RegisterClassW(WndClass* c);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterWindowMessage(string name);
    [LibraryImport("kernel32.dll")] private static partial nint GetModuleHandleW(nint name);

    static readonly Dictionary<nint, TrayNotice> Open = new();
    static readonly Lock ClassGate = new();
    static bool registered;
    static uint taskbarCreated;

    readonly nint window, small, large;
    string tip;
    bool added, disposed;

    /// <summary>The notification was shown on screen.</summary>
    public event Action? Shown;
    /// <summary>The notification or the icon was clicked.</summary>
    public event Action? Clicked;
    /// <summary>The notification went away by itself or was closed.</summary>
    public event Action? Gone;

    TrayNotice(nint window, nint small, nint large, string tip) { this.window = window; this.small = small; this.large = large; this.tip = tip; }

    /// <summary>Whether notifications are welcome now (not in quiet time, a presentation or a full-screen game).</summary>
    public static bool Welcome => SHQueryUserNotificationState(out int state) == 0 && state == AcceptsNotifications;

    /// <summary>The icon, in the notification area with this tip. Null when Windows would not put it there.</summary>
    public static TrayNotice? Create(string tip) {
        if (!EnsureClass()) return null;
        nint hwnd = CreateWindowExW(0, ClassName, "", 0, 0, 0, 0, 0, 0, 0, GetModuleHandleW(0), 0);
        if (hwnd == 0) { ErrorLog.Note("Tray", "no window: " + Marshal.GetLastPInvokeError()); return null; }
        nint small = 0, large = 0;
        if (Environment.ProcessPath is { } exe) ExtractIconEx(exe, 0, &large, &small, 1);
        var made = new TrayNotice(hwnd, small, large, tip);
        lock (Open) Open[hwnd] = made;
        if (!made.Add()) { made.Dispose(); return null; }
        return made;
    }

    NotifyIconData Data(uint flags) {
        var data = new NotifyIconData { Size = (uint)sizeof(NotifyIconData), Window = window, Id = 1, Flags = flags, CallbackMessage = Callback };
        data.Icon = small != 0 ? small : large != 0 ? large : LoadIcon(0, 32512);
        Put(data.Tip, 128, tip);
        return data;
    }

    static void Put(char* into, int room, string text) {
        int n = Math.Min(text.Length, room - 1);
        for (int i = 0; i < n; i++) into[i] = text[i];
        into[n] = '\0';
    }

    bool Add() {
        var data = Data(NifMessage | NifIcon | NifTip | NifShowTip);
        if (!ShellNotifyIcon(NimAdd, &data)) { ErrorLog.Note("Tray", "the icon could not be added"); return false; }
        data.TimeoutOrVersion = Version4;
        ShellNotifyIcon(NimSetVersion, &data);
        added = true;
        return true;
    }

    /// <summary>A new tip for the icon.</summary>
    public void Tip(string text) {
        if (disposed) return;
        tip = text;
        var data = Data(NifTip | NifShowTip);
        ShellNotifyIcon(NimModify, &data);
    }

    /// <summary>Shows a notification (it replaces one that is up). False when Windows would not take it.</summary>
    public bool Say(string title, string text) {
        if (disposed) return false;
        var data = Data(NifInfo | NifShowTip);
        Put(data.InfoTitle, 64, title);
        Put(data.Info, 256, text.Length == 0 ? " " : text);
        data.InfoFlags = NiifUser | NiifRespectQuietTime | (large != 0 ? NiifLargeIcon : 0);
        data.BalloonIcon = large != 0 ? large : data.Icon;
        return ShellNotifyIcon(NimModify, &data);
    }

    void Raise(Action? what) {
        try { what?.Invoke(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        if (added) {
            var data = Data(0);
            ShellNotifyIcon(NimDelete, &data);
        }
        lock (Open) Open.Remove(window);
        DestroyWindow(window);
        if (small != 0) DestroyIcon(small);
        if (large != 0) DestroyIcon(large);
    }

    static bool EnsureClass() {
        lock (ClassGate) {
            if (registered) return true;
            fixed (char* name = ClassName) {
                var c = new WndClass { Proc = &Receive, Instance = GetModuleHandleW(0), ClassName = name };
                if (RegisterClassW(&c) == 0 && Marshal.GetLastPInvokeError() != 1410) return false;
            }
            taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            registered = true;
            return true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint Receive(nint hwnd, uint msg, nint wParam, nint lParam) {
        // Never throws: an exception here would take the whole program down.
        try {
            TrayNotice? notice;
            lock (Open) Open.TryGetValue(hwnd, out notice);
            if (notice != null && !notice.disposed) {
                if (msg == Callback) {
                    uint what = (uint)(lParam & 0xFFFF);
                    switch (what) {
                        case NinBalloonShow: notice.Raise(notice.Shown); break;
                        case NinBalloonUserClick: case NinSelect: case NinKeySelect: case WmContextMenu: notice.Raise(notice.Clicked); break;
                        case NinBalloonTimeout: case NinBalloonHide: notice.Raise(notice.Gone); break;
                    }
                    return 0;
                }
                // Explorer started again: the icon is put back.
                if (taskbarCreated != 0 && msg == taskbarCreated) { notice.added = false; notice.Add(); return 0; }
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }
}
