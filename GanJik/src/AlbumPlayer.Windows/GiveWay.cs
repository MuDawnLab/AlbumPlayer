using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// The programs the person chose give way to the video: while a large view plays a video that is seen or heard, every
/// running copy of them goes one priority class lower, and back the moment no video plays, the setting is turned off,
/// the program is taken off the list, or this program ends. Nothing else of them is touched: not their windows, not
/// their files, not their threads. One that runs as administrator or as another user can't be opened for this without
/// being administrator, and is left as it is: nothing here asks for more rights.
///
/// One step lower: high to above normal, above normal to normal, normal to below normal. One already below normal (put there by the
/// person, or by the program itself) is left as it is: idle would let it run only when nothing else wants the processor.
///
/// From the official pages (learn.microsoft.com):
/// - SetPriorityClass needs a handle with PROCESS_SET_INFORMATION; GetPriorityClass and GetProcessTimes need
///   PROCESS_QUERY_LIMITED_INFORMATION.
/// - CreateProcess: a program started without a class "defaults to NORMAL_PRIORITY_CLASS unless the priority class of the creating
///   process is IDLE_PRIORITY_CLASS or BELOW_NORMAL_PRIORITY_CLASS". So what a chosen program starts while it is below normal starts
///   below normal too, and keeps that (it is not on the list, so it is not touched here).
/// A class belongs to the running program only. If this program ends without putting them back (a crash, the power going off), the
/// ones it lowered are in a small file, written before each change, and are put back at the next start when they still run, are still
/// the same program (its start time is kept beside its number) and are still in the class this program gave them.
/// </summary>
public static partial class GiveWay {
    const uint QueryLimited = 0x1000, SetInformation = 0x200;
    const uint BelowNormal = 0x4000, Normal = 0x20, AboveNormal = 0x8000, High = 0x80;
    // How often programs started meanwhile are looked for while a video plays.
    const int LookAgainMs = 5000;

    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")] private static partial uint GetPriorityClass(nint process);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetPriorityClass(nint process, uint priorityClass);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool QueryFullProcessImageName(nint process, uint flags, char* name, ref int size);

    sealed record Lowered(int Id, long Started, uint Was, uint Now, string Name);

    // What is wanted (any thread), and what was done (only under work, one at a time).
    static readonly Lock gate = new(), work = new();
    static string[] names = [];
    static bool on;
    static Timer? again;
    static string file = "";
    static readonly Dictionary<int, Lowered> lowered = new();
    static string written = "";

    /// <summary>
    /// At the start, before anything plays, off the screen thread: the programs a run that ended without putting them back left lower
    /// are put back, and the file it kept them in is where this run keeps its own.
    /// </summary>
    public static void Start(string recordFile) {
        lock (work) {
            file = recordFile;
            string[] lines;
            try { lines = File.Exists(file) ? File.ReadAllLines(file) : []; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return; }
            foreach (string line in lines) if (Parse(line) is { } left) PutBack(left);
            lowered.Clear();
            Write();
        }
    }

    /// <summary>
    /// Whether the chosen programs give way now (a video is seen or heard and the setting is on), and which they are (names as Task
    /// Manager's Details shows them, with or without ".exe"). Any thread; never waits for the work.
    /// </summary>
    public static void Set(bool want, IReadOnlyList<string> programs) {
        string[] clean = want ? programs.Select(Clean).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : [];
        lock (gate) {
            bool now = clean.Length > 0;
            if (now == on && clean.SequenceEqual(names, StringComparer.OrdinalIgnoreCase)) return;
            on = now;
            names = clean;
            if (on) again ??= new Timer(_ => Look(), null, LookAgainMs, LookAgainMs);
            else { again?.Dispose(); again = null; }
        }
        ThreadPool.UnsafeQueueUserWorkItem(_ => Look(), null);
    }

    /// <summary>The program ends: all of them back now, on this thread (a few calls to Windows).</summary>
    public static void End() {
        lock (gate) { on = false; names = []; again?.Dispose(); again = null; }
        lock (work) {
            foreach (var one in lowered.Values) PutBack(one);
            lowered.Clear();
            Write();
        }
    }

    /// <summary>"claude.exe", "C:\…\Claude.exe" or "claude": "claude".</summary>
    public static string Clean(string name) {
        string bare = Path.GetFileName(name.Trim());
        return bare.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? bare[..^4] : bare;
    }

    // Puts back the ones no longer wanted, forgets the ones that ended, and lowers the chosen ones that are not lowered yet.
    static void Look() {
        var thread = Thread.CurrentThread;
        var priority = thread.Priority;
        try {
            // (Below the video: this only looks.)
            thread.Priority = ThreadPriority.BelowNormal;
            lock (work) {
                string[] want;
                bool now;
                lock (gate) { want = names; now = on; }
                foreach (var one in lowered.Values.ToArray()) {
                    if (!now || !want.Contains(one.Name, StringComparer.OrdinalIgnoreCase)) { PutBack(one); lowered.Remove(one.Id); }
                    else if (!StillThere(one)) lowered.Remove(one.Id);
                }
                if (now) Find(want);
                Write();
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { thread.Priority = priority; }
    }

    static void Find(string[] want) {
        int self = Environment.ProcessId, session;
        using (var me = Process.GetCurrentProcess()) session = me.SessionId;
        var found = new List<(int Id, string Name)>();
        foreach (var process in Process.GetProcesses()) {
            using (process) {
                try {
                    int id = process.Id;
                    if (id == self || lowered.ContainsKey(id) || process.SessionId != session) continue;
                    string name = process.ProcessName;
                    if (want.Contains(name, StringComparer.OrdinalIgnoreCase)) found.Add((id, name));
                } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        if (found.Count == 0) return;
        var handles = new List<(nint Handle, Lowered One)>();
        try {
            foreach (var (id, name) in found) {
                nint handle = OpenProcess(QueryLimited | SetInformation, false, id);
                if (handle == 0) continue;
                uint was = GetPriorityClass(handle);
                uint next = was switch { High => AboveNormal, AboveNormal => Normal, Normal => BelowNormal, _ => 0 };
                if (next == 0 || !GetProcessTimes(handle, out long started, out _, out _, out _)) { CloseHandle(handle); continue; }
                var one = new Lowered(id, started, was, next, name);
                lowered[id] = one;
                handles.Add((handle, one));
            }
            // (Written down before it is done: a crash right after still finds them at the next start.)
            Write();
            foreach (var (handle, one) in handles)
                if (!SetPriorityClass(handle, one.Now)) lowered.Remove(one.Id);
        } finally {
            foreach (var (handle, _) in handles) CloseHandle(handle);
        }
    }

    // Back to its class, only if it is still that program and still in the class it was given here.
    static void PutBack(Lowered one) {
        nint handle = OpenProcess(QueryLimited | SetInformation, false, one.Id);
        if (handle == 0) return;
        try {
            if (GetProcessTimes(handle, out long started, out _, out _, out _) && started == one.Started && GetPriorityClass(handle) == one.Now)
                SetPriorityClass(handle, one.Was);
        } finally { CloseHandle(handle); }
    }

    static bool StillThere(Lowered one) {
        nint handle = OpenProcess(QueryLimited, false, one.Id);
        if (handle == 0) return false;
        try { return GetProcessTimes(handle, out long started, out long exited, out _, out _) && started == one.Started && exited == 0; }
        finally { CloseHandle(handle); }
    }

    // ----- the small file: one line for each program lowered, "number, start, class it had, class it was given, name" -----

    static void Write() {
        if (file.Length == 0) return;
        string text = string.Concat(lowered.Values.Select(one => string.Join('\t',
            one.Id.ToString(CultureInfo.InvariantCulture), one.Started.ToString(CultureInfo.InvariantCulture),
            one.Was.ToString(CultureInfo.InvariantCulture), one.Now.ToString(CultureInfo.InvariantCulture), one.Name) + "\n"));
        if (text == written) return;
        try {
            if (text.Length == 0) File.Delete(file);
            else {
                File.WriteAllText(file + ".new", text);
                File.Move(file + ".new", file, overwrite: true);
            }
            written = text;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static Lowered? Parse(string line) {
        string[] parts = line.Split('\t');
        if (parts.Length != 5) return null;
        var number = CultureInfo.InvariantCulture;
        return int.TryParse(parts[0], NumberStyles.None, number, out int id) && long.TryParse(parts[1], NumberStyles.None, number, out long started)
            && uint.TryParse(parts[2], NumberStyles.None, number, out uint was) && uint.TryParse(parts[3], NumberStyles.None, number, out uint now)
            ? new Lowered(id, started, was, now, parts[4]) : null;
    }

    // ----- the programs running now, for the person to choose from -----

    /// <summary>One program running now: its name (as Task Manager's Details shows it, without ".exe"), what it calls itself, how many
    /// copies run, and the memory they use together.</summary>
    public readonly record struct Running(string Name, string Title, int Copies, long Bytes);

    /// <summary>
    /// The programs running now under this person's sign-in (not Windows' own services, not this program), the ones using the most
    /// memory first. It reads the programs' files for their names: never on the screen thread.
    /// </summary>
    public static IReadOnlyList<Running> Now() {
        IoGuard.AssertOffUi();
        int self = Environment.ProcessId;
        int session;
        using (var me = Process.GetCurrentProcess()) session = me.SessionId;
        var found = new Dictionary<string, (int Copies, long Bytes, string Path)>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses()) {
            using (process) {
                try {
                    if (process.Id == self || process.SessionId != session) continue;
                    string name = process.ProcessName;
                    long bytes = process.WorkingSet64;
                    var had = found.GetValueOrDefault(name);
                    found[name] = (had.Copies + 1, had.Bytes + bytes, had.Path.Length > 0 ? had.Path : PathOf(process.Id));
                } catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        return found.Where(p => p.Value.Path.Length > 0)
            .Select(p => new Running(p.Key, TitleOf(p.Value.Path, p.Key), p.Value.Copies, p.Value.Bytes))
            .OrderByDescending(r => r.Bytes).ToArray();
    }

    // The program's file ("" when Windows does not say: Windows' own, or one run as administrator).
    static unsafe string PathOf(int id) {
        nint handle = OpenProcess(QueryLimited, false, id);
        if (handle == 0) return "";
        try {
            char* buffer = stackalloc char[1024];
            int size = 1024;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : "";
        } finally { CloseHandle(handle); }
    }

    // What the program's file calls it ("Claude"), else its name.
    static string TitleOf(string path, string name) {
        try {
            string? title = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(title) ? name : title;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return name; }
    }
}
