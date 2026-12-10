using System.Diagnostics;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// The FFmpeg programs that make files behind (GIFs, a thumbnail's few seconds, cut parts) are put in one Windows job.
/// The job's share of the whole computer's processor can be held under a number while a video plays, or made so small
/// that what runs in it stands still where it is (and goes on from there when it is let go), and given back.
///
/// Reference (learn.microsoft.com):
/// - JOBOBJECT_CPU_RATE_CONTROL_INFORMATION: CpuRate is "the number of cycles per 10,000 cycles" ("to let the job use 20% of the
///   CPU, set CpuRate to 20 times 100, or 2,000"); "Do not set CpuRate to 0". With HARD_CAP, "After the job reaches its CPU cycle
///   limit for the current scheduling interval, no threads associated with the job will run until the next interval", and ENABLE must
///   be set with it. Nested jobs may have it; with no job above that has one, the rate is "the portion of the CPU for the entire
///   system". The page says nothing of how to take it off: it is set to 10,000 (all of it) instead.
/// - AssignProcessToJobObject: a program already in a job can be put in another only when that one "must be empty or it must be in
///   the hierarchy of nested jobs to which the process already belongs" (Windows 8 and later). When it can't, the program runs as
///   before, outside: at its lower priority and on one thread, as it always did.
/// The job is told to end what is in it when the program ends however it ends (KILL_ON_JOB_CLOSE): a sudden end leaves no FFmpeg
/// running on its own.
/// </summary>
public sealed partial class MakingGroup : IDisposable {
    const int ExtendedLimitInformation = 9, CpuRateControlInformation = 15;
    const uint KillOnJobClose = 0x2000;
    const uint RateEnable = 0x1, RateHardCap = 0x4;
    // (1: the smallest share there is, a hundredth of a percent: what is in the job stands still.)
    const uint Whole = 10000, Still = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes; }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CpuRate { public uint ControlFlags, Rate; }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static partial nint CreateJobObject(nint attributes, nint name);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool SetInformationJobObject(nint job, int infoClass, void* info, uint length);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(nint job, nint process);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);

    readonly Lock gate = new();
    nint job;
    uint rate = Whole;
    bool rateWorks = true;

    MakingGroup(nint job) { this.job = job; }

    /// <summary>A new group; null when Windows would not make one (the makings then run as they always did).</summary>
    public static unsafe MakingGroup? Create() {
        nint made = CreateJobObject(0, 0);
        if (made == 0) { ErrorLog.Note("Making behind", "no job object: " + Marshal.GetLastPInvokeError()); return null; }
        var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = KillOnJobClose } };
        if (!SetInformationJobObject(made, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits)))
            ErrorLog.Note("Making behind", "the job could not be told to end its programs with this one: " + Marshal.GetLastPInvokeError());
        return new MakingGroup(made);
    }

    /// <summary>Puts a program that was just started in the group. False when it could not be (it runs outside, as before).</summary>
    public bool Add(Process process) {
        lock (gate) {
            if (job == 0) return false;
            try {
                if (AssignProcessToJobObject(job, process.Handle)) return true;
                ErrorLog.Note("Making behind", "a program could not join the group: " + Marshal.GetLastPInvokeError());
            } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { ErrorLog.Quiet(problem); }
            return false;
        }
    }

    /// <summary>Whether the share can be set at all (false once Windows said no: then nothing can be held in place here).</summary>
    public bool CanLimit { get { lock (gate) return job != 0 && rateWorks; } }

    /// <summary>All of the processor again.</summary>
    public void Free() => SetRate(Whole);

    /// <summary>At most this share of the whole computer's processor, 1 to 100 percent.</summary>
    public void Limit(int percent) => SetRate((uint)Math.Clamp(percent, 1, 100) * 100);

    /// <summary>What is in the group stands still where it is (until <see cref="Free"/> or <see cref="Limit"/>).</summary>
    public void Hold() => SetRate(Still);

    unsafe void SetRate(uint wanted) {
        lock (gate) {
            if (job == 0 || !rateWorks || wanted == rate) return;
            var info = new CpuRate { ControlFlags = RateEnable | RateHardCap, Rate = wanted };
            if (SetInformationJobObject(job, CpuRateControlInformation, &info, (uint)sizeof(CpuRate))) { rate = wanted; return; }
            rateWorks = false;
            ErrorLog.Note("Making behind", "the group's share of the processor could not be set: " + Marshal.GetLastPInvokeError());
        }
    }

    public void Dispose() {
        lock (gate) {
            if (job != 0) CloseHandle(job);
            job = 0;
        }
    }
}

/// <summary>How busy the whole computer's processor is (every program's work together), from what Windows has counted since the last
/// time it was asked.</summary>
public sealed partial class ProcessorUse {
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    long idleBefore, allBefore;

    /// <summary>Percent busy since the last call (0 to 100); -1 the first time, and when Windows does not say.</summary>
    public int Percent() {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return -1;
        // (The kernel's time has the idle time in it.)
        long all = kernel + user;
        long idleSpan = idle - idleBefore, allSpan = all - allBefore;
        bool first = allBefore == 0;
        idleBefore = idle;
        allBefore = all;
        if (first || allSpan <= 0) return -1;
        return (int)Math.Clamp(Math.Round(100.0 * (allSpan - idleSpan) / allSpan), 0, 100);
    }
}
