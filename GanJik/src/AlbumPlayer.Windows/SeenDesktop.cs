using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

/// <summary>
/// Windows can run a program on a desktop nobody looks at (some tools start programs that way, to keep their windows out of
/// sight). Everything the program shows there stays unseen, and as only one copy runs per records folder, every later start
/// would hand its file or folder to that copy: the person would hear a video and see nothing. A copy started there starts
/// itself again on the desktop the person sees ("WinSta0\Default") and leaves.
/// </summary>
public static unsafe partial class SeenDesktop {
    const string Seen = "Default";

    /// <summary>The name of the desktop this thread's windows go to ("Default" for the one the person sees); "" when unknown.</summary>
    public static string Current() {
        nint desk = GetThreadDesktop(GetCurrentThreadId());
        return desk == 0 ? "" : NameOf(desk);
    }

    /// <summary>The window station of this process ("WinSta0" is the one with a screen); "" when unknown.</summary>
    public static string Station() {
        nint station = GetProcessWindowStation();
        return station == 0 ? "" : NameOf(station);
    }

    /// <summary>True when this process's windows would go to a desktop the person does not see, and moving there is possible.</summary>
    public static bool IsOffScreen() {
        string station = Station(), desk = Current();
        return station.Equals("WinSta0", StringComparison.OrdinalIgnoreCase) && desk.Length > 0 && !desk.Equals(Seen, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Starts this same program with the same command line on the desktop the person sees. True when it started (this copy
    /// then leaves); false when Windows did not allow it, and this copy goes on where it is.
    /// </summary>
    public static bool StartAgainOnSeen(bool small) {
        string? exe = Environment.ProcessPath;
        if (exe == null) return false;
        string line = Environment.CommandLine;
        // (The command line Windows gives may be changed by CreateProcess: it gets a copy of its own.)
        char[] command = new char[line.Length + 1];
        line.CopyTo(0, command, 0, line.Length);
        string desktop = "WinSta0\\" + Seen;
        var info = new STARTUPINFOW { cb = sizeof(STARTUPINFOW) };
        const int STARTF_USESHOWWINDOW = 1, SW_SHOWNORMAL = 1, SW_SHOWMINNOACTIVE = 7;
        info.dwFlags = STARTF_USESHOWWINDOW;
        info.wShowWindow = (short)(small ? SW_SHOWMINNOACTIVE : SW_SHOWNORMAL);
        fixed (char* deskName = desktop)
        fixed (char* exeName = exe)
        fixed (char* cmd = command)
        fixed (char* dir = Environment.CurrentDirectory) {
            info.lpDesktop = deskName;
            if (!CreateProcessW(exeName, cmd, 0, 0, 0, 0, 0, dir, &info, out var started)) return false;
            CloseHandle(started.hThread);
            CloseHandle(started.hProcess);
            return true;
        }
    }

    static string NameOf(nint handle) {
        const int UOI_NAME = 2;
        char* name = stackalloc char[256];
        if (!GetUserObjectInformationW(handle, UOI_NAME, name, 512, out _)) return "";
        return new string(name);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFOW {
        public int cb;
        public char* lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }

    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll")] private static partial nint GetThreadDesktop(uint thread);
    [LibraryImport("user32.dll")] private static partial nint GetProcessWindowStation();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetUserObjectInformationW(nint handle, int index, char* info, int length, out int needed);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(char* application, char* commandLine, nint processAttributes, nint threadAttributes,
        int inheritHandles, int flags, nint environment, char* directory, STARTUPINFOW* startup, out PROCESS_INFORMATION started);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
}
