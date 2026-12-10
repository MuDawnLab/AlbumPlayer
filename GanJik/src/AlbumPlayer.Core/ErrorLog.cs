using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// What went wrong, written to a small text file on this computer so a problem can be found afterwards.
/// Nothing is sent anywhere. Writing never throws. Ordinary lines are handed to a writer thread, so the screen
/// thread never waits for the disk; only a problem that ends the program is written on the spot.
/// </summary>
public static class ErrorLog {
    const long Limit = 512 * 1024;   // then the file becomes errors-old.txt and a new one starts
    const int PerPlace = 5;          // the same place is written this many times per run, no more
    const int PerRun = 400;          // and this many lines per run in all
    const int Longest = 4000;        // characters of one problem

    static readonly Lock Gate = new();
    static readonly Dictionary<string, int> Seen = new(StringComparer.Ordinal);
    static readonly BlockingCollection<string> Waiting = new(new ConcurrentQueue<string>());
    static readonly Lock FileGate = new();
    static int written;
    static int pending;   // lines handed over and not yet in the file
    static string? folder;
    static Thread? writer;

    public static string? Folder => folder;
    public static string? FilePath => folder == null ? null : Path.Combine(folder, "errors.txt");

    /// <summary>Where the file goes. Lines written before this are kept and written once it is known.</summary>
    public static void Use(string dataFolder) {
        folder = dataFolder;
        lock (Gate) {
            if (writer != null) return;
            writer = new Thread(WriteLoop) { IsBackground = true, Name = "GanJik errors" };
            writer.Start();
        }
    }

    /// <summary>A problem the program carried on from without telling anyone. The place is filled in by the compiler.</summary>
    public static void Quiet(Exception problem, [CallerMemberName] string member = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) {
        Write(Path.GetFileNameWithoutExtension(file) + "." + member + ":" + line.ToString(CultureInfo.InvariantCulture), problem, false);
    }

    /// <summary>A problem that ends the program, or one worth its whole story. Written before this returns.</summary>
    public static void Serious(string where, Exception? problem) => Write(where, problem, true);

    public static void Note(string where, string message) => Append(where, where, message ?? "", false);

    /// <summary>The program is about to end on its own: called once, from whichever thread it happened on.</summary>
    public static Action? BeforeCrash { get; set; }
    static int watching, crashed;

    public static void WatchCrashes() {
        if (Interlocked.Exchange(ref watching, 1) != 0) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => {
            Serious("Crash (background)", e.ExceptionObject as Exception);
            // (The next start asks once what was being done.)
            Report.NoteCrash("Crash (background)", e.ExceptionObject as Exception);
            RunBeforeCrash();
        };
        // A background task whose failure nobody looked at. The program carries on; the reason is kept.
        TaskScheduler.UnobservedTaskException += (_, e) => { Write("Background task", e.Exception, false); e.SetObserved(); };
    }

    public static void RunBeforeCrash() {
        if (Interlocked.Exchange(ref crashed, 1) != 0) return;
        var todo = BeforeCrash;
        if (todo == null) return;
        try { todo(); } catch (Exception problem) { Serious("While closing after a crash", problem); }
    }

    /// <summary>
    /// Waits, for this long at most, until everything handed over so far is in the file. For the end of the program
    /// and the tests; never called on the screen thread. A line counts as waiting from the moment it is handed over
    /// until it has been written, so "nothing waiting" really means "all of it is in the file"; and a disk that
    /// does not answer can't hold the caller past the time given.
    /// </summary>
    public static bool Flush(int milliseconds = 2000) {
        var until = Environment.TickCount64 + milliseconds;
        while (Volatile.Read(ref pending) > 0 && Environment.TickCount64 < until) Thread.Sleep(5);
        return Volatile.Read(ref pending) == 0;
    }

    static void Write(string where, Exception? problem, bool whole) {
        try {
            if (problem == null) { Append(where, where, "(no details)", whole); return; }
            if (problem is AggregateException { InnerExceptions.Count: 1 } many) problem = many.InnerExceptions[0];
            // The same place failing in a different way is a different problem.
            string key = where + "|" + problem.GetType().Name;
            if (!whole) {
                lock (Gate) {
                    Seen.TryGetValue(key, out int count);
                    if (count >= PerPlace || written >= PerRun) return;
                }
            }
            string text = problem.ToString();
            if (!whole && text.Length > Longest) text = text[..Longest] + " …";
            // (Kept in memory too, without its paths, for a report to the makers made soon after.)
            Report.Problem(where, problem);
            Append(key, where, text, whole);
        } catch (Exception) { }
    }

    // What ends the program (always) is written whatever was written before it, and without the writer thread.
    static void Append(string key, string where, string text, bool always) {
        try {
            string entry;
            lock (Gate) {
                Seen.TryGetValue(key, out int count);
                if (!always && (count >= PerPlace || written >= PerRun)) return;
                Seen[key] = count + 1;
                written++;
                var line = new StringBuilder();
                line.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append("  ")
                    .Append(AppInfo.Version).Append("  ").Append(where).Append(Environment.NewLine).Append("    ")
                    .Append(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine + "    ")).Append(Environment.NewLine);
                if (!always && count + 1 == PerPlace)
                    line.Append("    (the same problem is not written again until GanJik is restarted)").Append(Environment.NewLine);
                if (written == PerRun)
                    line.Append("    (too many problems: nothing more is written until GanJik is restarted)").Append(Environment.NewLine);
                entry = line.ToString();
            }
            // A problem that ends the program is written here and now, by this thread: it may land in the file before
            // an earlier line that is still waiting for the writer, which is the price of being sure it is written.
            if (always) ToFile(entry);
            else {
                Interlocked.Increment(ref pending);
                Waiting.Add(entry);
            }
        } catch (Exception) { }
    }

    static void WriteLoop() {
        foreach (string entry in Waiting.GetConsumingEnumerable()) {
            try { ToFile(entry); } finally { Interlocked.Decrement(ref pending); }
        }
    }

    static void ToFile(string entry) {
        string? where = folder;
        if (where == null) return;
        try {
            lock (FileGate) {
                Directory.CreateDirectory(where);
                string path = Path.Combine(where, "errors.txt");
                // The helpers (upscaling, faces) are copies of this program and may write at the same moment: one at a
                // time. A copy that died while writing must not stop the others, so the wait is short.
                Mutex? turn = null;
                bool mine = false;
                try {
                    turn = new Mutex(false, @"Local\AlbumPlayerErrorLog");
                    try { mine = turn.WaitOne(300); } catch (AbandonedMutexException) { mine = true; }
                } catch (Exception) { }
                try {
                    try {
                        var info = new FileInfo(path);
                        if (info.Exists && info.Length > Limit) {
                            string old = Path.Combine(where, "errors-old.txt");
                            File.Delete(old);
                            File.Move(path, old);
                        }
                    } catch (Exception) { } // another copy may be writing: the file just grows a little more
                    byte[] bytes = new UTF8Encoding(false).GetBytes(entry);
                    using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    file.Write(bytes, 0, bytes.Length);
                } finally {
                    if (turn != null) {
                        if (mine) { try { turn.ReleaseMutex(); } catch (Exception) { } }
                        turn.Dispose();
                    }
                }
            }
        } catch (Exception) { }
    }

    /// <summary>For the tests: forgets what was counted, so each test starts clean.</summary>
    internal static void ResetForTests(string? dataFolder) {
        Flush();
        lock (Gate) { Seen.Clear(); written = 0; }
        folder = dataFolder;
        if (dataFolder != null) Use(dataFolder);
    }
}
