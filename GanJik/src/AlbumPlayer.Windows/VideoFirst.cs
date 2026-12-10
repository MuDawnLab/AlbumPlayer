using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// While a large view plays a video that is seen or heard, the program goes one class above other programs, and
/// Windows is told not to slow it down to save power. Paused, closed, or minimized and silent: back as it was at once.
///
/// Reference (learn.microsoft.com):
/// - SetPriorityClass: one class up, ABOVE_NORMAL, never HIGH or REALTIME ("Use extreme care when using the high-priority
///   class"; a real-time one "can cause disk caches not to flush or cause the mouse to be unresponsive").
/// - CreateProcess: a program started without a class "defaults to NORMAL_PRIORITY_CLASS unless the priority class of the
///   creating process is IDLE_PRIORITY_CLASS or BELOW_NORMAL_PRIORITY_CLASS". So FFmpeg and the helpers started meanwhile are
///   NORMAL as they are now, and the ones given a class of their own (below normal, idle) keep it.
/// - SetProcessInformation, ProcessPowerThrottling: ControlMask EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION with StateMask 0
///   turns both off ("StateMask is set to zero as mechanisms should be turned off"); ControlMask 0 and StateMask 0 is "Let
///   system manage all power throttling", which is how every program starts.
/// The class and the throttling belong to the running program only: Windows keeps them nowhere else, so whatever way the
/// program ends (closed, or a crash), nothing of it stays.
/// </summary>
public static partial class VideoFirst {
    const uint NormalClass = 0x20, AboveNormalClass = 0x8000;
    const int ProcessPowerThrottling = 4;
    const uint ThrottlingVersion = 1, ExecutionSpeed = 0x1, IgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    struct ThrottlingState { public uint Version, ControlMask, StateMask; }

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static partial uint GetPriorityClass(nint process);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetPriorityClass(nint process, uint priorityClass);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool SetProcessInformation(nint process, int informationClass, void* information, uint size);

    static readonly Lock gate = new();
    static bool on, raised;

    /// <summary>Whether the video goes first now.</summary>
    public static bool On { get { lock (gate) return on; } }

    /// <summary>Goes first, or back as it was. Any thread; the same again changes nothing.</summary>
    public static void Set(bool want) {
        lock (gate) {
            if (want == on) return;
            on = want;
            nint self = GetCurrentProcess();
            if (want) {
                // Only from the usual class: a program the person put in another one (in Task Manager) is left as they put it.
                raised = GetPriorityClass(self) == NormalClass && SetPriorityClass(self, AboveNormalClass);
                Throttle(self, ExecutionSpeed | IgnoreTimerResolution);
            } else {
                if (raised && GetPriorityClass(self) == AboveNormalClass) SetPriorityClass(self, NormalClass);
                raised = false;
                Throttle(self, 0);
            }
            // (In the same lock: two quick changes can't land the other way round.)
            BehindThreads.Shift(want);
        }
    }

    // mask: the ways of slowing down that are turned off (0: Windows decides all of them again, as at the start).
    static unsafe void Throttle(nint self, uint mask) {
        var state = new ThrottlingState { Version = ThrottlingVersion, ControlMask = mask, StateMask = 0 };
        try { SetProcessInformation(self, ProcessPowerThrottling, &state, (uint)sizeof(ThrottlingState)); }
        catch (EntryPointNotFoundException) { }
    }
}

/// <summary>How much of the computer's memory is free now.</summary>
public static partial class FreeMemory {
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GlobalMemoryStatusEx(MemoryStatus* status);

    /// <summary>Bytes of memory free now; 0 when Windows does not say.</summary>
    public static unsafe long Bytes() {
        var status = new MemoryStatus { Length = (uint)sizeof(MemoryStatus) };
        return GlobalMemoryStatusEx(&status) ? (long)Math.Min(status.AvailPhys, long.MaxValue) : 0;
    }
}
