using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

/// <summary>One monitor: a name of its own that stays the same when Windows renumbers the displays, where it is,
/// and the part of it that is free of the taskbar (all in screen pixels).</summary>
public sealed record MonitorSpot(string Key, WindowTools.Edges Monitor, WindowTools.Edges Work);

/// <summary>
/// The monitors that are connected, for placing large views and for "which speaker belongs to this monitor".
/// Asks Windows only (no drive, no device is woken); cheap enough for the screen thread.
/// </summary>
public static unsafe partial class Monitors {
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX {
        public int Size;
        public RECT Monitor, Work;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE {
        public int Size;
        public fixed char Name[32];
        public fixed char Text[128];
        public int State;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged[Stdcall]<nint, nint, RECT*, nint, int> callback, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, MONITORINFOEX* info);
    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(char* device, uint index, DISPLAY_DEVICE* info, uint flags);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window, uint flags);

    [ThreadStatic] static List<nint>? found;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Collect(nint monitor, nint dc, RECT* area, nint data) { found?.Add(monitor); return 1; }

    /// <summary>Every monitor, from left to right (then top to bottom).</summary>
    public static List<MonitorSpot> All() {
        found = new List<nint>();
        EnumDisplayMonitors(0, 0, &Collect, 0);
        var handles = found;
        found = null;
        var spots = new List<MonitorSpot>();
        foreach (nint handle in handles) if (Spot(handle) is { } spot) spots.Add(spot);
        spots.Sort((a, b) => a.Monitor.Left != b.Monitor.Left ? a.Monitor.Left.CompareTo(b.Monitor.Left) : a.Monitor.Top.CompareTo(b.Monitor.Top));
        return spots;
    }

    /// <summary>The monitor a window is on (the nearest one for a window that is off every monitor).</summary>
    public static MonitorSpot? Of(nint window) => window == 0 ? null : Spot(MonitorFromWindow(window, 2));

    static MonitorSpot? Spot(nint monitor) {
        if (monitor == 0) return null;
        var info = new MONITORINFOEX { Size = sizeof(MONITORINFOEX) };
        if (!GetMonitorInfo(monitor, &info)) return null;
        string key = new string(info.Device);
        // The monitor's own ID (its device interface name) stays the same when Windows renumbers the displays.
        var device = new DISPLAY_DEVICE { Size = sizeof(DISPLAY_DEVICE) };
        for (uint i = 0; EnumDisplayDevices(info.Device, i, &device, 1 /* device interface name */); i++) {
            string id = new string(device.Id);
            if ((device.State & 1 /* active */) != 0 && id.Length > 0) { key = id; break; }
            device = new DISPLAY_DEVICE { Size = sizeof(DISPLAY_DEVICE) };
        }
        return new MonitorSpot(key,
            new WindowTools.Edges(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
            new WindowTools.Edges(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom));
    }
}
