namespace AlbumPlayer.Core;

/// <summary>
/// A list of files read by several readers at once, each on a thread of its own, below normal priority so the
/// screen always goes first. The readers start a moment apart: at step 6d, eight starting together held the screen
/// 47 to 58 ms at the beginning of the first search of a run (three together 20 to 27 ms; nothing once the threads
/// were there); started 15 ms apart, 19 ms.
/// </summary>
public static class Readers {
    public const int ApartMs = 15;

    /// <summary>Calls <paramref name="read"/> once for every item, on up to <paramref name="count"/> threads. Returns
    /// when all are done. Stopped by <paramref name="token"/> (then it throws <see cref="OperationCanceledException"/>);
    /// a reader's own exception comes out here once the others have stopped.</summary>
    public static void Run<T>(IReadOnlyList<T> items, int count, Action<T> read, CancellationToken token, string name = "GanJik reader") {
        if (items.Count == 0) return;
        int next = -1;
        var readers = new List<Thread>();
        Exception? failed = null;
        for (int k = 0; k < Math.Max(1, Math.Min(count, items.Count)); k++) {
            if (k > 0) Thread.Sleep(ApartMs);
            if (token.IsCancellationRequested || Volatile.Read(ref failed) != null || Volatile.Read(ref next) >= items.Count) break;
            var reader = new Thread(() => {
                try {
                    int i;
                    while (!token.IsCancellationRequested && Volatile.Read(ref failed) == null && (i = Interlocked.Increment(ref next)) < items.Count) read(items[i]);
                } catch (Exception problem) { Interlocked.CompareExchange(ref failed, problem, null); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = name };
            BehindThreads.Add(reader);
            reader.Start();
            readers.Add(reader);
        }
        foreach (var reader in readers) reader.Join();
        token.ThrowIfCancellationRequested();
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    /// <summary>Adaptive concurrency variant: dynamically adjusts active readers between 1 and <paramref name="maxThreads"/>
    /// according to <paramref name="targetConcurrency"/> and reports per-item (elapsedSeconds, inFlight) samples to <paramref name="onSample"/>.</summary>
    public static void RunAdaptive<T>(IReadOnlyList<T> items, int maxThreads, Func<int> targetConcurrency, Action<T> read, Action<double, int>? onSample, CancellationToken token, string name = "GanJik reader") {
        if (items.Count == 0) return;
        int cap = Math.Max(1, Math.Min(maxThreads, items.Count));
        int next = -1;
        int active = 0;
        var gate = new object();
        var readers = new List<Thread>();
        Exception? failed = null;
        for (int k = 0; k < cap; k++) {
            if (k > 0) Thread.Sleep(ApartMs);
            if (token.IsCancellationRequested || Volatile.Read(ref failed) != null || Volatile.Read(ref next) >= items.Count) break;
            var reader = new Thread(() => {
                try {
                    while (!token.IsCancellationRequested && Volatile.Read(ref failed) == null) {
                        int inFlight;
                        lock (gate) {
                            while (!token.IsCancellationRequested && Volatile.Read(ref failed) == null && active >= Math.Max(1, targetConcurrency()))
                                Monitor.Wait(gate, 50);
                            if (token.IsCancellationRequested || Volatile.Read(ref failed) != null) return;
                            inFlight = ++active;
                        }
                        int i = Interlocked.Increment(ref next);
                        if (i >= items.Count) {
                            lock (gate) { active--; Monitor.PulseAll(gate); }
                            return;
                        }
                        long started = System.Diagnostics.Stopwatch.GetTimestamp();
                        try {
                            read(items[i]);
                        } finally {
                            double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
                            lock (gate) { active--; Monitor.PulseAll(gate); }
                            onSample?.Invoke(elapsed, inFlight);
                        }
                    }
                } catch (Exception problem) {
                    Interlocked.CompareExchange(ref failed, problem, null);
                    lock (gate) Monitor.PulseAll(gate);
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = name };
            BehindThreads.Add(reader);
            reader.Start();
            readers.Add(reader);
        }
        foreach (var reader in readers) reader.Join();
        token.ThrowIfCancellationRequested();
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }
}
