using System.Collections.Concurrent;

namespace AlbumPlayer.Core;

/// <summary>How soon disk work is wanted. Within one drive's line, work on screen goes before work that is about
/// to be on screen, which goes before work done ahead of time.</summary>
public enum WorkRank { OnScreen = 0, Soon = 1, Behind = 2 }

/// <summary>
/// Disk work stands in a line of its own for each drive. A sleeping external drive takes seconds to wake; during
/// those seconds the other drives and the C: cache carry on, because only that drive's line is waiting.
/// The screen thread only ever adds to a line and gets a Task back; it never waits for one.
/// </summary>
public sealed class VolumeQueues : IDisposable {
    sealed class Line {
        public readonly Lock Gate = new();
        public readonly LinkedList<(Action Run, Action Cancel)>[] Waiting = [new(), new(), new()];
        public readonly SemaphoreSlim Signal = new(0);
        public long LastDoneTick;      // when work on this drive last finished (the drive is awake around then)
        public int Running, Holds;
        public readonly ManualResetEventSlim Open = new(true);   // shut while the drive is being taken out
    }

    readonly ConcurrentDictionary<string, Line> lines = new(StringComparer.OrdinalIgnoreCase);
    readonly int workersPerLine;
    volatile bool closed;
    // The work running on this thread got no answer from its drive (Unanswered).
    [ThreadStatic] static bool unanswered;

    /// <summary>Said by work while it runs on a drive's line: it got no answer from the drive (the drive is gone or was not reached, or
    /// the work did not ask it anything), so the drive is not counted as read by it (<see cref="AwakeLately"/>).</summary>
    public static void Unanswered() => unanswered = true;

    public VolumeQueues(int workersPerLine = 1) { this.workersPerLine = Math.Max(1, workersPerLine); }

    /// <summary>The line a path stands in: its drive letter, or its server and share for a network path.</summary>
    public static string LineOf(string path) {
        if (path.Length >= 2 && path[1] == ':') return path[..1].ToUpperInvariant();
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) {
            int server = path.IndexOf('\\', 2);
            if (server < 0) return path;
            int share = path.IndexOf('\\', server + 1);
            return share < 0 ? path : path[..share];
        }
        return "";
    }

    Line LineFor(string path) => lines.GetOrAdd(LineOf(path), key => {
        var line = new Line();
        for (int i = 0; i < workersPerLine; i++) {
            var thread = new Thread(() => Run(line)) { IsBackground = true, Name = "GanJik disk " + key };
            BehindThreads.Add(thread);
            // Started without the caller's execution context: a line made while a making ran would otherwise keep that making's
            // marks (Ffmpeg.Making) for good, and a tool run on it later would wait as long as that ended making had been slowed.
            thread.UnsafeStart();
        }
        return line;
    });

    /// <summary>Queues work for the drive this path is on. The newest work of a rank goes first: what the person
    /// is looking at now matters more than what they scrolled past.</summary>
    public Task<T> Run<T>(string path, WorkRank rank, Func<T> work, CancellationToken stop = default) {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (closed) { done.TrySetCanceled(); return done.Task; }
        var line = LineFor(path);
        lock (line.Gate) {
            // Closed in between: nothing takes work from the line any more, so it is refused here.
            if (closed) { done.TrySetCanceled(); return done.Task; }
            line.Waiting[(int)rank].AddFirst((() => {
                if (stop.IsCancellationRequested) { done.TrySetCanceled(stop); return; }
                try { done.TrySetResult(work()); }
                catch (OperationCanceledException) { done.TrySetCanceled(); }
                catch (Exception problem) { done.TrySetException(problem); }
            }, () => done.TrySetCanceled()));
        }
        line.Signal.Release();
        return done.Task;
    }

    public Task Run(string path, WorkRank rank, Action work, CancellationToken stop = default) =>
        Run(path, rank, () => { work(); return true; }, stop);

    void Run(Line line) {
        while (!closed) {
            try { line.Signal.Wait(); } catch (ObjectDisposedException) { return; }
            if (closed) return;
            Action? work = null;
            while (true) {
                line.Open.Wait();
                if (closed) return;
                lock (line.Gate) {
                    // (Shut again in between.)
                    if (line.Holds > 0) continue;
                    foreach (var waiting in line.Waiting) {
                        if (waiting.First == null) continue;
                        work = waiting.First.Value.Run;
                        waiting.RemoveFirst();
                        break;
                    }
                    if (work != null) line.Running++;
                    break;
                }
            }
            if (work == null) continue;
            unanswered = false;
            try { work(); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            finally {
                if (!unanswered) Volatile.Write(ref line.LastDoneTick, Environment.TickCount64);
                unanswered = false;
                lock (line.Gate) line.Running--;
            }
        }
    }

    /// <summary>
    /// Was this drive read within the last minute? Asked instead of asking the drive itself, because asking a
    /// sleeping drive whether it is spinning is what wakes it.
    /// </summary>
    public bool AwakeLately(string path, int withinMs = 60000) {
        if (!lines.TryGetValue(LineOf(path), out var line)) return false;
        long last = Volatile.Read(ref line.LastDoneTick);
        return last != 0 && Environment.TickCount64 - last <= withinMs;
    }

    /// <summary>When work on this drive last finished (Environment.TickCount64); 0 when none has yet.</summary>
    public long LastDone(string path) => lines.TryGetValue(LineOf(path), out var line) ? Volatile.Read(ref line.LastDoneTick) : 0;

    /// <summary>No more work of this drive's line is begun until <see cref="Release"/> (what waits stays waiting).</summary>
    public void Hold(string path) {
        var line = LineFor(path);
        lock (line.Gate) { line.Holds++; line.Open.Reset(); }
    }

    public void Release(string path) {
        var line = LineFor(path);
        lock (line.Gate) if (line.Holds > 0 && --line.Holds == 0) line.Open.Set();
    }

    /// <summary>True when something waits for this drive, or it is being taken out: work that can wait gives way.</summary>
    public bool IsWanted(string path) {
        if (!lines.TryGetValue(LineOf(path), out var line)) return false;
        lock (line.Gate) return line.Holds > 0 || line.Waiting[(int)WorkRank.OnScreen].Count > 0 || line.Waiting[(int)WorkRank.Soon].Count > 0;
    }

    /// <summary>True while a piece of work of this drive's line is being done.</summary>
    public bool Running(string path) {
        if (!lines.TryGetValue(LineOf(path), out var line)) return false;
        lock (line.Gate) return line.Running > 0;
    }

    /// <summary>True while work for this drive is running or waiting.</summary>
    public bool Busy(string path) {
        if (!lines.TryGetValue(LineOf(path), out var line)) return false;
        lock (line.Gate) return line.Running > 0 || line.Waiting.Any(w => w.Count > 0);
    }

    public void Dispose() {
        closed = true;
        foreach (var line in lines.Values) {
            // Work that was still waiting will never run: whoever waits for it is told so, instead of waiting for good.
            var left = new List<Action>();
            lock (line.Gate) {
                foreach (var waiting in line.Waiting) {
                    foreach (var one in waiting) left.Add(one.Cancel);
                    waiting.Clear();
                }
            }
            foreach (var cancel in left) cancel();
            line.Open.Set();
            try { line.Signal.Release(workersPerLine); } catch (ObjectDisposedException) { }
        }
    }
}

/// <summary>
/// A sleeping drive, played by a delay: every read of an original under <see cref="Root"/> waits this long first.
/// Only the checks set it. Reads of GanJik's own files on C: never pass through here, so "a remembered folder
/// opens at once while its drive is asleep" can be measured.
/// </summary>
public static class SlowDiskSim {
    static volatile string? root;
    static volatile int delayMs;
    static int touched;

    public static string? Root => root;
    public static int Touched => Volatile.Read(ref touched);

    public static void Set(string? sleepingRoot, int milliseconds) {
        delayMs = milliseconds;
        root = sleepingRoot;
        Interlocked.Exchange(ref touched, 0);
    }

    /// <summary>Called at the start of every read of an original (a folder list, a thumbnail, a file's header).</summary>
    public static void Touch(string path) {
        string? sleeping = root;
        if (sleeping == null || !PathText.IsUnder(path, sleeping)) return;
        Interlocked.Increment(ref touched);
        IoGuard.AssertOffUi();
        if (delayMs > 0) Thread.Sleep(delayMs);
    }
}
