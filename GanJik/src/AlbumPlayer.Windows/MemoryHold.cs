using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// Holding on to what a playing video needs before memory runs out. While a large view plays a video and '메모리가 모자라기 전에
/// 재생 중인 영상 붙잡기' is on, once a second the memory free now (M) is smoothed with Holt's linear trend (the forecasting of
/// shops and of the α-β filter's family), which gives how fast it is going down (b, bytes a second): level: L = α·M +
/// (1 − α)·(L′ + b′) α = 0.5 (what Windows says of free memory is exact; it is only bumpy) trend: b = β·(L − L′) + (1
/// − β)·b′ β = 0.3 (a few seconds of going down are needed before it counts as a trend) seconds to the floor = (L −
/// safety line) ÷ (−b) while b is below 0 (0 once L is under the line) Example: 3 GB free, going down 200 MB a second
/// (a build), safety line 1 GB: 10 seconds. When those seconds are fewer than what the views read ahead, or Windows
/// says memory is low (CreateMemoryResourceNotification's low notification), the program's minimum working set (what
/// Windows may not take back from it) is raised to what the playing views hold read ahead and their scenes, with
/// QUOTA_LIMITS_HARDWS_MIN_ENABLE ("The working set will not fall below the minimum working set limit"), and the
/// maximum left soft (QUOTA_LIMITS_HARDWS_MAX_DISABLE). The minimum is the size only: which pages stay is Windows'
/// choice (it takes the ones not touched for longest first). It stays until no view plays (paused, closed, at its end)
/// or the setting is turned off, then the minimum and maximum the program had are put back.
///
/// Reference (learn.microsoft.com): SetProcessWorkingSetSizeEx needs PROCESS_SET_QUOTA (the program's own
/// handle has it) and, to raise a size above the present one, SE_INC_WORKING_SET_NAME: "All users generally have this privilege"; the
/// policy page: "By default, standard users have this right." Tried on this computer as a standard user (medium integrity, the privilege
/// in the token but not enabled): a minimum of 300 MB was taken with the hard flag. The sizes are the process's own (asked and set with its
/// handle): nothing is kept by Windows anywhere else, so when the program ends, however it ends, nothing of it stays. Nothing of any other
/// program is touched.
/// </summary>
public static partial class MemoryHold {
    const uint SetQuota = 0x0100;
    const uint MinEnable = 0x1, MinDisable = 0x2, MaxDisable = 0x8;
    static double Alpha => MathParams.Current.HoltAlpha;
    static double Beta => MathParams.Current.HoltBeta;
    static long Most => (long)MathParams.Current.HoltMaxMb << 20;
    const long Slack = 64L << 20, ChangeBy = 16L << 20;

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessWorkingSetSizeEx(nint process, out nuint min, out nuint max, out uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessWorkingSetSizeEx(nint process, nuint min, nuint max, uint flags);
    [LibraryImport("kernel32.dll")] private static partial nint CreateMemoryResourceNotification(int type);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryMemoryResourceNotification(nint handle, [MarshalAs(UnmanagedType.Bool)] out bool state);

    /// <summary>What one view asks: whether it plays a video now, the bytes it holds read ahead and of its scenes, and the seconds it reads
    /// ahead.</summary>
    public readonly record struct Want(bool Playing, long Bytes, double AheadSecs);

    static readonly Lock gate = new();
    static readonly Dictionary<object, Want> views = new(ReferenceEqualityComparer.Instance);
    static bool on;
    static long safety = 1L << 30;
    static Timer? timer;
    static double level = -1, trend;
    static bool held, failedOnce;
    static long heldBytes;
    static nuint oldMin, oldMax;
    static uint oldFlags;
    static nint lowNote;

    /// <summary>Whether a minimum is held now (for the guide and the checks).</summary>
    public static bool Held { get { lock (gate) return held; } }

    /// <summary>A view says what it wants now, with the setting and the safety line as they are. Any thread; cheap when nothing changed.</summary>
    public static void Report(object view, Want want, bool settingOn, long safetyBytes) {
        lock (gate) {
            on = settingOn;
            safety = Math.Max(0, safetyBytes);
            if (want.Playing) views[view] = want; else views.Remove(view);
            Steer();
        }
    }

    /// <summary>The view is gone.</summary>
    public static void Forget(object view) {
        lock (gate) { views.Remove(view); Steer(); }
    }

    // Under the gate: the second's look runs while a view plays and the setting is on; otherwise it stops and the minimum goes back.
    static void Steer() {
        if (on && views.Count > 0) {
            timer ??= new Timer(_ => Look(), null, 0, 1000);
            return;
        }
        timer?.Dispose();
        timer = null;
        level = -1;
        trend = 0;
        Release();
    }

    static void Look() {
        try {
            lock (gate) {
                if (timer == null || views.Count == 0) return;
                long free = FreeMemory.Bytes();
                if (free <= 0) return;
                if (level < 0) { level = free; trend = 0; }
                else {
                    double before = level;
                    level = Alpha * free + (1 - Alpha) * (level + trend);
                    trend = Beta * (level - before) + (1 - Beta) * trend;
                }
                double seconds = level <= safety ? 0 : trend < 0 ? (level - safety) / -trend : double.PositiveInfinity;
                double ahead = 0;
                long bytes = 0;
                foreach (var want in views.Values) { ahead = Math.Max(ahead, want.AheadSecs); bytes += Math.Max(0, want.Bytes); }
                bytes = Math.Min(bytes, Most);
                bool hold = seconds < ahead || Low();
                // (Once held, it stays while a view plays: what it holds may grow, never drop to nothing in between.)
                if ((hold || held) && bytes > 0 && (!held || Math.Abs(bytes - heldBytes) >= ChangeBy)) Hold(bytes);
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Windows' own word that physical memory is running low (the threshold is Windows'; the page does not say it).
    static bool Low() {
        if (lowNote == 0) lowNote = CreateMemoryResourceNotification(0);
        return lowNote != 0 && QueryMemoryResourceNotification(lowNote, out bool low) && low;
    }

    static void Hold(long bytes) {
        nint self = GetCurrentProcess();
        if (!held) {
            if (!GetProcessWorkingSetSizeEx(self, out oldMin, out oldMax, out oldFlags)) return;
        }
        nuint max = (nuint)Math.Max((long)oldMax, bytes + Slack);
        if (!SetProcessWorkingSetSizeEx(self, (nuint)bytes, max, MinEnable | MaxDisable)) {
            if (!failedOnce) { failedOnce = true; ErrorLog.Note("memory hold", "the working set minimum was not taken: error " + Marshal.GetLastPInvokeError()); }
            return;
        }
        held = true;
        heldBytes = bytes;
    }

    static void Release() {
        if (!held) return;
        held = false;
        heldBytes = 0;
        uint flags = (oldFlags & (MinEnable | MinDisable)) == 0 ? MinDisable | MaxDisable : oldFlags;
        if (!SetProcessWorkingSetSizeEx(GetCurrentProcess(), oldMin, oldMax, flags))
            ErrorLog.Note("memory hold", "the working set minimum could not be put back: error " + Marshal.GetLastPInvokeError());
    }
}
