using System.Runtime.CompilerServices;

namespace AlbumPlayer.Core;

/// <summary>
/// The screen thread only draws and takes input. It never touches the disk, SQLite, the player or another
/// process, and it never waits for another thread. Every function that does one of those calls
/// <see cref="AssertOffUi"/> first, so a slip is caught the first time it runs: it stops at once in
/// development builds and in the tests, and is written to errors.txt in a release build.
/// </summary>
public static class IoGuard {
    static int uiThread;

    /// <summary>True: a call from the screen thread throws. On in development builds and in every test.</summary>
    public static bool Strict { get; set; } =
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>Called once by the thread that runs the windows.</summary>
    public static void MarkUiThread() => uiThread = Environment.CurrentManagedThreadId;

    /// <summary>For the tests: no thread is the screen thread any more.</summary>
    public static void ForgetUiThread() => uiThread = 0;

    public static bool OnUi => uiThread != 0 && Environment.CurrentManagedThreadId == uiThread;

    public static void AssertOffUi([CallerMemberName] string member = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) {
        if (!OnUi) return;
        string where = Path.GetFileName(file) + ":" + line + " " + member;
        if (Strict) throw new UiThreadIoException(where);
        ErrorLog.Note("Screen thread did slow work", where);
    }

    /// <summary>The opposite check, for code that must run on the screen thread (it touches controls).</summary>
    public static void AssertOnUi([CallerMemberName] string member = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) {
        if (uiThread == 0 || OnUi) return;
        string where = Path.GetFileName(file) + ":" + line + " " + member;
        if (Strict) throw new InvalidOperationException("Not on the screen thread: " + where);
        ErrorLog.Note("Controls touched off the screen thread", where);
    }
}

public sealed class UiThreadIoException(string where)
    : InvalidOperationException("The screen thread must not do disk, database, player or process work: " + where);
