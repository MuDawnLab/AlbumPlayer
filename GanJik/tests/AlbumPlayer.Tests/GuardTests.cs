using System.Text.RegularExpressions;

namespace AlbumPlayer.Tests;

/// <summary>A folder under the temp folder that is removed when the test ends.</summary>
public sealed class TempFolder : IDisposable {
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AlbumPlayer.Tests", Guid.NewGuid().ToString("N"));
    public TempFolder() { Directory.CreateDirectory(Path); }
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() {
        try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

// Tests that name a screen thread or redirect errors.txt share static state, so they run one at a time.
[CollectionDefinition("shared state", DisableParallelization = true)]
public class SharedState;

[Collection("shared state")]
public class IoGuardTests {
    [Fact]
    public void Slow_work_on_the_screen_thread_is_stopped_at_once() {
        bool strictBefore = IoGuard.Strict;
        Exception? failed = null;
        // A thread of its own plays the screen thread, so no test thread is ever marked.
        var thread = new Thread(() => {
            IoGuard.Strict = true;
            IoGuard.MarkUiThread();
            try {
                Assert.True(IoGuard.OnUi);
                var problem = Assert.Throws<UiThreadIoException>(() => IoGuard.AssertOffUi());
                Assert.Contains("GuardTests.cs", problem.Message);
                // The same call from another thread is fine.
                Exception? other = null;
                var worker = new Thread(() => { try { IoGuard.AssertOffUi(); } catch (Exception e) { other = e; } });
                worker.Start();
                worker.Join();
                Assert.Null(other);
                // Opening the records on the screen thread is caught too.
                using var temp = new TempFolder();
                Assert.Throws<UiThreadIoException>(() => AlbumPlayer.Data.DbWorker.Open(temp.File("x.sqlite")));
            } catch (Exception problem) {
                failed = problem;
            } finally {
                IoGuard.ForgetUiThread();
                IoGuard.Strict = strictBefore;
            }
        });
        thread.Start();
        thread.Join();
        Assert.Null(failed);
        Assert.False(IoGuard.OnUi);
    }

    [Fact]
    public void Before_a_screen_thread_is_named_nothing_is_stopped() {
        IoGuard.ForgetUiThread();
        IoGuard.AssertOffUi();
        IoGuard.AssertOnUi();
    }
}

[Collection("shared state")]
public class ErrorLogTests {
    [Fact]
    public void Problems_are_written_with_their_place_and_the_same_place_only_five_times() {
        using var temp = new TempFolder();
        ErrorLog.ResetForTests(temp.Path);
        try {
            for (int i = 0; i < 9; i++) ErrorLog.Quiet(new InvalidOperationException("boom " + i));
            ErrorLog.Note("A note", "said once");
            ErrorLog.Flush();
            string text = File.ReadAllText(temp.File("errors.txt"));
            Assert.Equal(5, Regex.Matches(text, "InvalidOperationException: boom").Count);
            Assert.Contains("GuardTests.Problems_are_written_with_their_place", text);
            Assert.Contains("(the same problem is not written again until GanJik is restarted)", text);
            Assert.Contains("A note", text);
            Assert.Contains(AppInfo.Version, text);
        } finally { ErrorLog.ResetForTests(null); }
    }

    [Fact]
    public void What_ends_the_program_is_written_before_the_call_returns() {
        using var temp = new TempFolder();
        ErrorLog.ResetForTests(temp.Path);
        try {
            ErrorLog.Serious("Crash", new InvalidOperationException("the end"));
            // No Flush: it must already be in the file.
            Assert.Contains("the end", File.ReadAllText(temp.File("errors.txt")));
        } finally { ErrorLog.ResetForTests(null); }
    }

    [Fact]
    public void Writing_never_throws_even_with_nowhere_to_write() {
        ErrorLog.ResetForTests(null);
        ErrorLog.Quiet(new InvalidOperationException("nowhere"));
        ErrorLog.Serious("nowhere", null);
        ErrorLog.Flush(200);
    }
}

public class LagWatchTests {
    [Fact]
    public void A_stall_that_began_before_the_span_and_ran_into_it_is_counted() {
        // The old measuring tool counted only samples that began inside the span, so a 534 ms stall that began just
        // before it showed up as "(no samples)".
        LagWatch.Sample[] samples = [new(990, 534), new(1600, 2), new(1700, 20), new(1750, 120)];
        var report = LagWatch.Summarize(samples, 1000, 1800);
        Assert.Equal(4, report.Samples);
        Assert.Equal(534, report.LongestMs);
        Assert.Equal(3, report.Over16);
        Assert.Equal(2, report.Over50);
        Assert.Equal(2, report.Over100);
        Assert.Equal(654, report.FrozenMs);
    }

    [Fact]
    public void Samples_wholly_outside_the_span_are_left_out_and_none_means_measure_again() {
        LagWatch.Sample[] samples = [new(100, 50), new(5000, 400)];
        var report = LagWatch.Summarize(samples, 1000, 1800);
        Assert.False(report.HasSamples);
        Assert.Contains("measure again", report.ToString());
    }

    [Fact]
    public void A_blocked_screen_thread_shows_up_as_a_stall() {
        // A stand-in screen thread that runs posted work in order.
        var work = new System.Collections.Concurrent.BlockingCollection<Action>();
        var screen = new Thread(() => { foreach (var job in work.GetConsumingEnumerable()) job(); }) { IsBackground = true };
        screen.Start();
        using var watch = new LagWatch(work.Add);
        Thread.Sleep(60);
        double from = LagWatch.Now;
        work.Add(() => Thread.Sleep(180));   // the screen thread is busy for 180 ms
        Thread.Sleep(320);
        var report = watch.Between(from, LagWatch.Now);
        work.CompleteAdding();
        Assert.True(report.HasSamples);
        Assert.True(report.LongestMs >= 120, report.ToString());
        Assert.True(report.Over100 >= 1, report.ToString());
    }

    [Fact]
    public void What_is_going_on_is_named_and_handed_back() {
        Assert.Equal("", LagWatch.Activity);
        using (LagWatch.Doing("opening a folder")) {
            Assert.Equal("opening a folder", LagWatch.Activity);
            using (LagWatch.Doing("drawing")) Assert.Equal("drawing", LagWatch.Activity);
            Assert.Equal("opening a folder", LagWatch.Activity);
        }
        Assert.Equal("", LagWatch.Activity);
    }
}

/// <summary>
/// The screen project may not touch the disk, the database, another process or wait for another thread. The
/// guard in the code catches it when it runs; this catches it when it is written.
/// </summary>
public class ScreenCodeRulesTests {
    static string Root() {
        string? folder = AppContext.BaseDirectory;
        while (folder != null && !File.Exists(Path.Combine(folder, "Directory.Packages.props"))) folder = Path.GetDirectoryName(folder);
        return folder ?? throw new InvalidOperationException("The App folder was not found above " + AppContext.BaseDirectory);
    }

    // What the screen project must not call, and why.
    static readonly (string Pattern, string Why)[] Banned = [
        (@"\bFile\.(Exists|Read\w*|Write\w*|Open\w*|Delete|Move|Copy|Create\w*|Append\w*|Get\w*|Set\w*)\(", "disk"),
        (@"\bDirectory\.(Exists|Get\w*|Enumerate\w*|Create\w*|Delete|Move)\(", "disk"),
        (@"\bnew\s+(FileStream|StreamReader|StreamWriter|FileInfo|DirectoryInfo)\(", "disk"),
        (@"\bSqliteConnection\b", "database"),
        (@"\bProcess\.Start\(", "process"),
        (@"\.Wait\(", "waits for another thread"),
        (@"\.GetAwaiter\(\)\.GetResult\(\)", "waits for another thread"),
        (@"\)\.Result\b|\bTask\w*\.Result\b|\w+Task\.Result\b", "waits for another thread"),
        // A thread's Join; joining text or path parts (string.Join, PathText.Join) is something else.
        (@"(?<!\bstring)(?<!\bString)(?<!\bPathText)\.Join\(", "waits for another thread"),
        (@"\bThread\.Sleep\(", "holds the screen thread"),
        (@"\bWaitOne\(", "waits for another thread"),
    ];

    // Work handed to a worker inside a screen file: a lambda given to Task.Run or to a disk queue (Disk.Run), and a
    // block that starts with IoGuard.AssertOffUi() (the function checks again, each time it runs, that it is off the
    // screen thread).
    static readonly Regex HandsOver = new(@"\bTask\.Run\(|\.Disk\.Run\(");
    const string OffUiCheck = "IoGuard.AssertOffUi()";

    // The text with comments and the insides of strings and characters made blank (same length, same lines), so
    // brackets and banned calls are looked for in code only.
    static string CodeOnly(string text) {
        char[] code = text.ToCharArray();
        int n = text.Length;
        void Blank(int from, int to) {
            for (int k = from; k < to; k++) if (code[k] != '\n' && code[k] != '\r') code[k] = ' ';
        }
        int i = 0;
        while (i < n) {
            char c = text[i];
            int end;
            if (c == '/' && i + 1 < n && text[i + 1] == '/') {
                end = text.IndexOf('\n', i);
                if (end < 0) end = n;
            } else if (c == '/' && i + 1 < n && text[i + 1] == '*') {
                end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
            } else if (c == '"' && i + 2 < n && text[i + 1] == '"' && text[i + 2] == '"') {
                end = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
            } else if (c == '"') {
                bool verbatim = i > 0 && (text[i - 1] == '@' || (text[i - 1] == '$' && i > 1 && text[i - 2] == '@'));
                int k = i + 1;
                while (k < n) {
                    if (verbatim) {
                        if (text[k] == '"') {
                            if (k + 1 < n && text[k + 1] == '"') { k += 2; continue; }
                            break;
                        }
                    } else {
                        if (text[k] == '\\') { k += 2; continue; }
                        if (text[k] == '"' || text[k] == '\n') break;
                    }
                    k++;
                }
                end = Math.Min(k + 1, n);
            } else if (c == '\'' && i + 2 < n && text[i + 1] == '\\') {
                end = text.IndexOf('\'', i + 3);
                end = end < 0 ? n : end + 1;
            } else if (c == '\'' && i + 2 < n && text[i + 2] == '\'') {
                end = i + 3;
            } else {
                i++;
                continue;
            }
            Blank(i, end);
            i = end;
        }
        return new string(code);
    }

    // For each character of the code: true where it runs on a worker (see HandsOver).
    static bool[] OnWorker(string code) {
        var worker = new bool[code.Length];
        var open = new List<(char Kind, bool Worker)>();
        var handOver = new HashSet<int>(HandsOver.Matches(code).Select(m => m.Index + m.Length - 1));
        var checks = new HashSet<int>(Regex.Matches(code, Regex.Escape(OffUiCheck)).Select(m => m.Index));
        int workerOpen = 0;
        for (int i = 0; i < code.Length; i++) {
            char c = code[i];
            if (checks.Contains(i)) {
                int block = open.FindLastIndex(o => o.Kind == '{');
                if (block >= 0 && !open[block].Worker) { open[block] = ('{', true); workerOpen++; }
            }
            worker[i] = workerOpen > 0;
            if (c is '(' or '{' or '[') {
                bool handed = c == '(' && handOver.Contains(i);
                open.Add((c, handed));
                if (handed) workerOpen++;
            } else if (c is ')' or '}' or ']' && open.Count > 0) {
                if (open[^1].Worker) workerOpen--;
                open.RemoveAt(open.Count - 1);
            }
        }
        return worker;
    }

    [Fact]
    public void Work_handed_to_a_worker_is_told_apart() {
        string text = """
            void Screen() {
                File.Exists(a); // File.Delete(b) in a comment
                var s = "File.Exists(";
                _ = Task.Run(() => File.Exists(c));
                _ = catalog.Disk.Run(d, WorkRank.OnScreen, () => {
                    File.Exists(d);
                });
                File.Exists(e);
            }
            static void Behind() {
                IoGuard.AssertOffUi();
                File.Exists(f);
            }
            void After() { File.Exists(g); }
            """;
        string code = CodeOnly(text);
        bool[] worker = OnWorker(code);
        string[] screen = Regex.Matches(code, @"File\.\w+\((\w)").Where(m => !worker[m.Index]).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "a", "e", "g" }, screen);
    }

    [Fact]
    public void The_screen_project_does_no_slow_work() {
        string app = Path.Combine(Root(), "src", "AlbumPlayer.App");
        if (!Directory.Exists(app)) return;
        var found = new List<string>();
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)) {
            string relative = Path.GetRelativePath(app, file);
            if (relative.StartsWith("bin", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("obj", StringComparison.OrdinalIgnoreCase)) continue;
            // Work handed to a worker lives in files named *Worker.cs or under Background\, or is handed over in place
            // (OnWorker); the check programs (Checks\) run on their own. Everything else is screen code.
            if (relative.EndsWith("Worker.cs", StringComparison.Ordinal) || relative.StartsWith("Background" + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relative.StartsWith("Checks" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            string code = CodeOnly(text);
            bool[] worker = OnWorker(code);
            string[] lines = text.Split('\n');
            int start = 0;
            for (int i = 0; i < lines.Length; i++) {
                string line = code.Substring(start, lines[i].Length);
                foreach (var (pattern, why) in Banned)
                    if (Regex.Matches(line, pattern).Any(m => !worker[start + m.Index])) found.Add(relative + ":" + (i + 1) + " (" + why + "): " + lines[i].Trim());
                start += lines[i].Length + 1;
            }
        }
        Assert.True(found.Count == 0, "Screen code must hand this to a worker:\n" + string.Join("\n", found));
    }

    [Fact]
    public void Core_knows_no_screen_toolkit_and_no_windows() {
        string core = Path.Combine(Root(), "src", "AlbumPlayer.Core");
        foreach (string file in Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)) {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("using Avalonia", text);
            Assert.DoesNotContain("DllImport", text);
            Assert.DoesNotContain("LibraryImport", text);
            Assert.DoesNotContain("Microsoft.Data.Sqlite", text);
        }
    }
}
