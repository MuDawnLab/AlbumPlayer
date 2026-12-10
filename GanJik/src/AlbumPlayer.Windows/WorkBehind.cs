using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

/// <summary>
/// While this is held, the thread that made it works behind everything: Windows gives its work, its reading and writing and
/// its memory the last place. For long work of the program's own nobody waits for. Made and disposed of on the same thread,
/// which must be a thread of its own (never one of the pool's, never the screen's).
/// </summary>
public sealed partial class WorkBehind : IDisposable {
    const int THREAD_MODE_BACKGROUND_BEGIN = 0x00010000, THREAD_MODE_BACKGROUND_END = 0x00020000;
    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentThread();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetThreadPriority(nint thread, int priority);

    readonly bool on = SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_BEGIN);

    public void Dispose() { if (on) SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_END); }
}
