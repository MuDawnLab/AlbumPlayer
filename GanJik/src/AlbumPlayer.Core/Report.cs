using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AlbumPlayer.Core;

/// <summary>
/// What a report to the makers is about: what its box says, and what goes with it, worked out when the box opens (so
/// "how many seconds ago" is true then).
/// </summary>
public sealed record ProblemCase(LocalText Title, LocalText Ask, LocalText With, Func<string> Details) {
    /// <summary>① The app closed suddenly the last time (what was noted then).</summary>
    public static ProblemCase Crash(string details) => new(ReportTexts.CrashTitle, ReportTexts.CrashAsk, ReportTexts.WithError, () => details);
    /// <summary>① with no error noted: the last run did not close (ended in Task Manager, or taken down from outside our code).</summary>
    public static ProblemCase NotClosed(string details) => new(ReportTexts.NotClosedTitle, ReportTexts.NotClosedAsk, ReportTexts.WithError, () => details);
    /// <summary>② A notice said that this failed (its words with no name in them).</summary>
    public static ProblemCase Failed(LocalText what) => new(ReportTexts.FailedTitle, ReportTexts.FailedAsk, ReportTexts.WithError, () => Report.FailedDetails(what));
    /// <summary>③ The screen thread was held this long, doing this.</summary>
    public static ProblemCase Froze(double heldMs, string doing) {
        long at = Environment.TickCount64;
        return new(ReportTexts.Froze, ReportTexts.FrozeAsk, ReportTexts.WithError, () => Report.FrozeDetails(heldMs, doing, at));
    }
    /// <summary>④ Asked for: the state of the window it was asked in, as it was then.</summary>
    public static ProblemCase Any(string state) => new(ReportTexts.Menu, ReportTexts.AnyAsk, ReportTexts.WithState, () => Report.AnyDetails(state));
}

/// <summary>
/// What goes with a report to the makers: the app's version, the kind of an error and the places in this program's
/// code it went through, and its text with every path and name taken out; the last keys and buttons pressed, by their
/// command's name; the state of the window. Never a file's or a folder's name, a path, a drive's name, a tag, or the
/// computer's or user's name, file/folder paths, drive names, tags, or device info. The user sees all of it
/// in the box before it goes, and it goes only with [Send]. Everything here is small and kept in memory; nothing
/// waits.
/// </summary>
public static class Report {
    const int DoneKept = 10, ProblemsKept = 4;
    static readonly Lock gate = new();
    static readonly LinkedList<(long At, string What, int Times)> done = new();
    static readonly Queue<(long At, string Where, string Kind, string Places, string Says)> problems = new();

    // ----- what was just pressed -----

    /// <summary>A key pressed or a button clicked, said by the name of what it did (a command's name, never a file's). Any thread.
    /// The same again right after counts up (a key held down does not push out the rest).</summary>
    public static void Did(string what) {
        long now = Environment.TickCount64;
        lock (gate) {
            if (done.Last is { } last && last.Value.What == what) { last.Value = (now, what, last.Value.Times + 1); return; }
            if (done.Count >= DoneKept) done.RemoveFirst();
            done.AddLast((now, what, 1));
        }
    }

    /// <summary>A key in a large view or a folder window: which one, and the command it ran ("" for none).</summary>
    public static void Key(KeyChord chord, string command) =>
        Did(ReportTexts.KeyPressed.Format(KeyNames.Label(chord)) + " → " + (command.Length > 0 ? command : ReportTexts.NoCommand.Now));

    // ----- the errors of this run -----

    /// <summary>An error that was written to errors.txt (ErrorLog): kept, without its paths, for a report made soon after.</summary>
    internal static void Problem(string where, Exception problem) {
        try {
            var kept = (Environment.TickCount64, Scrub(where), problem.GetType().Name, PlacesOf(problem), Scrub(problem.Message));
            lock (gate) {
                if (problems.Count >= ProblemsKept) problems.Dequeue();
                problems.Enqueue(kept);
            }
        } catch (Exception) { }
    }

    // The places in this program's code an error went through, nearest first: "Catalog.PrepareCut ← Catalog.CutOriginal" (the last
    // two parts of each name; the rest of the stack is the libraries'). Three at most.
    static string PlacesOf(Exception? problem) {
        if (problem?.StackTrace is not { } stack) return "";
        var places = new List<string>();
        foreach (string raw in stack.Split('\n')) {
            string line = raw.Trim();
            if (!line.StartsWith("at AlbumPlayer.", StringComparison.Ordinal)) continue;
            string name = line[3..];
            int open = name.IndexOfAny(['(', ' ']);
            if (open > 0) name = name[..open];
            var parts = name.Split('.');
            places.Add(parts.Length >= 2 ? parts[^2] + "." + parts[^1] : name);
            if (places.Count == 3) break;
        }
        return string.Join(" ← ", places);
    }

    // Quoted words (a file's name is said that way), paths (to the end of the line), anything with a slash, names of photos, videos
    // and subtitles, and the computer's and the person's names.
    static readonly Regex Quoted = new("'[^'\\r\\n]*'|\"[^\"\\r\\n]*\"|‘[^’\\r\\n]*’|“[^”\\r\\n]*”");
    static readonly Regex PathLike = new(@"(?:[A-Za-z]:[\\/]|\\\\|file:/)[^\r\n]*", RegexOptions.IgnoreCase);
    static readonly Regex Slashed = new(@"\S*[\\/]\S*");
    static readonly Regex FileName = new(@"\S+\.(?:jpe?g|jfif|png|gif|webp|bmp|tiff?|heic|heif|avif|mp4|m4v|mkv|mov|avi|wmv|webm|ts|mts|m2ts|flv|3gp|srt|ass|ssa|smi|vtt|sub|txt|md|json|db)\b", RegexOptions.IgnoreCase);

    /// <summary>Text with every path and name taken out ("…" where one was), on one line, 300 characters at most.</summary>
    public static string Scrub(string? text) {
        if (string.IsNullOrEmpty(text)) return "";
        string s = Quoted.Replace(text, "'…'");
        s = PathLike.Replace(s, "…");
        s = Slashed.Replace(s, "…");
        s = FileName.Replace(s, "…");
        foreach (string name in Personal()) if (name.Length >= 2) s = s.Replace(name, "…", StringComparison.OrdinalIgnoreCase);
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > 300 ? s[..300] + "…" : s;
    }

    static string[] Personal() {
        try { return [Environment.UserName, Environment.MachineName, Environment.UserDomainName]; } catch (Exception) { return []; }
    }

    // ----- the app closed suddenly -----

    const string CrashFile = "last-crash.txt";
    // Written when the program starts and taken away when it closes as it should, or when Windows ends the session: left
    // behind, it says the last run ended some other way (ended in Task Manager after it froze, or the player's side took
    // it down, when no error of ours was there to note: 꺼짐). Only the first copy writes it; a second start hands over and
    // ends first.
    const string RunningFile = "running.txt";
    static Task<string?>? lastRun;

    /// <summary>Only the program itself notes a crash for its next start (not a helper, which is this same exe, nor a check).</summary>
    public static bool KeepCrashes { get; set; }

    /// <summary>The program itself has started (the first copy): what the last run left is looked at, and this run's mark is
    /// written, on a worker. Returns at once.</summary>
    public static void MarkRunning() {
        if (!KeepCrashes || ErrorLog.Folder is not { } folder || lastRun != null) return;
        lastRun = Task.Run(() => {
            string path = Path.Combine(folder, RunningFile);
            string? was = null;
            try { if (File.Exists(path)) was = File.ReadAllText(path); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, AppInfo.Version, new UTF8Encoding(false));
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            return was;
        });
    }

    /// <summary>The program is closing as it should, or Windows is ending the session: this run's mark is taken away. Disk: never on
    /// the screen thread.</summary>
    public static void MarkClosed() {
        if (lastRun is not { } marking || ErrorLog.Folder is not { } folder) return;
        try { marking.Wait(2000); } catch (Exception) { }
        try { File.Delete(Path.Combine(folder, RunningFile)); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    /// <summary>
    /// The program is ending on a problem nothing was ready for: noted beside errors.txt, on the spot, for the next start to ask about
    /// it once. Only this way of ending leaves the note: a clean close and Windows shutting down leave none.
    /// </summary>
    public static void NoteCrash(string where, Exception? problem) {
        if (!KeepCrashes || ErrorLog.Folder is not { } folder) return;
        try {
            string text = string.Join("\n", AppInfo.Version, Scrub(where), problem?.GetType().Name ?? "", PlacesOf(problem), Scrub(problem?.Message));
            File.WriteAllText(Path.Combine(folder, CrashFile), text, new UTF8Encoding(false));
        } catch (Exception) { }
    }

    /// <summary>How the last run ended, when not as it should, taken (it is asked about once): what it noted when it ended on an error,
    /// or, with no error noted, that it did not close (its version only); null when it closed as it should. Disk: never on the screen
    /// thread.</summary>
    public static ProblemCase? TakeLastEnd(string folder) {
        string? leftRunning = null;
        try { if (lastRun is { } marking && marking.Wait(5000)) leftRunning = marking.Result; } catch (Exception) { }
        if (TakeCrash(folder) is { } details) { lock (gate) lastEnd = details; return ProblemCase.Crash(details); }
        if (leftRunning == null) return null;
        string version = leftRunning.Split('\n')[0].Trim();
        string text = ReportTexts.Version.Format(version.Length > 0 ? version : AppInfo.Version) + "\n" + ReportTexts.NoDetails.Now;
        lock (gate) lastEnd = text;
        return ProblemCase.NotClosed(text);
    }

    // How the last run ended when not as it should (what TakeLastEnd found), kept for this run: the note itself is taken
    // when it is asked about, and [오류기록도 적기] under the folder tree may add it later.
    static string? lastEnd;

    /// <summary>What [오류기록도 적기] writes into the box under the folder tree: what the box of '잘 안 되는 것 알리기' sends (the
    /// version, this run's recent errors, the keys just pressed, the window's state), and how the last run ended when it
    /// ended suddenly. No names or paths, as there.</summary>
    public static string ForWriting(string state) {
        string text = AnyDetails(state);
        string? end;
        lock (gate) end = lastEnd;
        return end == null ? text : text + "\n" + ReportTexts.LastEndHead.Now + "\n" + end;
    }

    static string? TakeCrash(string folder) {
        try {
            string path = Path.Combine(folder, CrashFile);
            if (!File.Exists(path)) return null;
            string[] f = File.ReadAllText(path).Split('\n');
            File.Delete(path);
            string Field(int i) => i < f.Length ? f[i].Trim() : "";
            var text = new StringBuilder(ReportTexts.Version.Format(Field(0)));
            if (Field(1).Length > 0) text.Append('\n').Append(ReportTexts.Ended.Format(Field(1)));
            if (Field(2).Length > 0) text.Append('\n').Append(ReportTexts.Kind.Format(Field(2)));
            if (Field(3).Length > 0) text.Append('\n').Append(ReportTexts.Places.Format(Field(3)));
            if (Field(4).Length > 0) text.Append('\n').Append(ReportTexts.Says.Format(Field(4)));
            return text.ToString();
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
    }

    // ----- what goes, for each kind of report -----

    static string Head() => ReportTexts.Version.Format(AppInfo.Version);

    static string Ago(long at, long now) => ReportTexts.Ago.Format(Math.Max(0, (now - at) / 1000).ToString(CultureInfo.InvariantCulture));

    static void RecentProblems(StringBuilder text, long now) {
        List<(long At, string Where, string Kind, string Places, string Says)> list;
        lock (gate) list = problems.Reverse().ToList();
        if (list.Count == 0) { text.Append('\n').Append(ReportTexts.NoProblems.Now); return; }
        text.Append('\n').Append(ReportTexts.Problems.Now);
        foreach (var p in list) {
            text.Append("\n· ").Append(Ago(p.At, now)).Append(" · ").Append(p.Where).Append(" · ").Append(p.Kind);
            if (p.Places.Length > 0) text.Append(" · ").Append(p.Places);
            if (p.Says.Length > 0) text.Append(" · ").Append(p.Says);
        }
    }

    static void JustDone(StringBuilder text, long now) {
        List<(long At, string What, int Times)> list;
        lock (gate) list = done.Reverse().ToList();
        if (list.Count == 0) { text.Append('\n').Append(ReportTexts.NothingDone.Now); return; }
        text.Append('\n').Append(ReportTexts.JustDone.Now);
        foreach (var d in list) {
            text.Append("\n· ").Append(Ago(d.At, now)).Append(" · ").Append(d.What);
            if (d.Times > 1) text.Append(ReportTexts.Times.Format(d.Times));
        }
    }

    internal static string FailedDetails(LocalText what) {
        long now = Environment.TickCount64;
        var text = new StringBuilder(Head()).Append('\n').Append(ReportTexts.FailedNotice.Format(Scrub(what.Now)));
        RecentProblems(text, now);
        return text.ToString();
    }

    internal static string FrozeDetails(double heldMs, string doing, long at) {
        long now = Environment.TickCount64;
        var text = new StringBuilder(Head()).Append('\n')
            .Append(ReportTexts.HeldFor.Format((heldMs / 1000).ToString("0.0", CultureInfo.InvariantCulture), Ago(at, now))).Append('\n')
            .Append(ReportTexts.Doing.Format(doing.Length > 0 ? Scrub(doing) : ReportTexts.NothingNamed.Now));
        RecentProblems(text, now);
        return text.ToString();
    }

    internal static string AnyDetails(string state) {
        long now = Environment.TickCount64;
        var text = new StringBuilder(Head()).Append('\n').Append(ReportTexts.State.Format(state));
        JustDone(text, now);
        RecentProblems(text, now);
        return text.ToString();
    }
}
