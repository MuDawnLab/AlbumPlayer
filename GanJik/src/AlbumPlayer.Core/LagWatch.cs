using System.Diagnostics;

namespace AlbumPlayer.Core;

/// <summary>
/// Measures how long the screen thread keeps input waiting, which is what a person feels as a freeze.
/// Another thread hands the screen thread an empty piece of work every 3 ms (at input priority) and times it.
/// Development builds write every stall over 50 ms to errors.txt with the name of what was going on.
/// (Counts stalls that started before the measurement window and overlap into it:
/// a stall that began before the measured span and ran into it is counted too.)
/// </summary>
public sealed class LagWatch : IDisposable {
    public readonly record struct Sample(double StartMs, double WaitMs);
    public readonly record struct Report(int Samples, double LongestMs, int Over16, int Over50, int Over100, double FrozenMs) {
        public bool HasSamples => Samples > 0;
        public override string ToString() => HasSamples
            ? FormattableString.Invariant($"longest {LongestMs:F0} ms, >16ms {Over16}x, >50ms {Over50}x, >100ms {Over100}x, frozen {FrozenMs:F0} ms ({Samples} samples)")
            : "(no samples: measure again)";
    }

    static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static double Now => Clock.Elapsed.TotalMilliseconds;

    /// <summary>What the program is doing right now, for the line in errors.txt. Set with <see cref="Doing"/>.</summary>
    public static string Activity { get; private set; } = "";
    public static IDisposable Doing(string name) {
        string before = Activity;
        Activity = name;
        return new Back(before);
    }
    sealed class Back(string before) : IDisposable { public void Dispose() => Activity = before; }

    public const int MostSamples = 200_000;

    readonly Action<Action> postAtInputPriority;
    readonly List<Sample> samples = new();
    readonly Thread thread;
    readonly double logOverMs;
    volatile bool running = true;

    /// <param name="postAtInputPriority">Queues work on the screen thread at input priority and returns at once.</param>
    /// <param name="logOverMs">Stalls longer than this go to errors.txt; 0 writes none.</param>
    public LagWatch(Action<Action> postAtInputPriority, double logOverMs = 0) {
        this.postAtInputPriority = postAtInputPriority;
        this.logOverMs = logOverMs;
        thread = new Thread(Loop) { IsBackground = true, Name = "GanJik lag watch", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    void Loop() {
        using var answered = new ManualResetEventSlim(false);
        while (running) {
            double start = Now;
            answered.Reset();
            try { postAtInputPriority(answered.Set); } catch (Exception) { Thread.Sleep(50); continue; }
            // What the screen thread is doing is read while it is still doing it, every few milliseconds: by the time
            // it answers, the work that held it up is over and its name is gone. A long stall may be several pieces
            // of work in a row; each is named with the share of the looks it was seen in.
            string during = "";
            int slice = logOverMs > 0 ? (int)Math.Max(4, logOverMs * 0.25) : 30;
            if (!answered.Wait(slice)) {
                Dictionary<string, int>? seen = logOverMs > 0 ? new Dictionary<string, int>() : null;
                // 20 s at most, so a screen thread that is gone can't hold this one for ever.
                for (int waited = slice; waited < 20000; waited += slice) {
                    if (seen != null) { string name = Activity; seen[name] = seen.GetValueOrDefault(name) + 1; }
                    if (answered.Wait(slice)) break;
                }
                if (seen != null) {
                    int looks = seen.Values.Sum();
                    during = string.Join(", ", seen.OrderByDescending(p => p.Value).Select(p => (p.Key.Length == 0 ? "(nothing named)" : p.Key) + " " + p.Value * 100 / Math.Max(1, looks) + "%"));
                }
            }
            double wait = Now - start;
            lock (samples) {
                // Only the last stretch is kept (about ten minutes of samples): a watch left on for hours in a
                // development build must not grow without end.
                if (samples.Count >= MostSamples) samples.RemoveRange(0, MostSamples / 4);
                samples.Add(new Sample(start, wait));
            }
            if (logOverMs > 0 && wait > logOverMs)
                ErrorLog.Note("Screen stalled", FormattableString.Invariant($"{wait:F0} ms while: {(during.Length == 0 ? "(nothing named)" : during)}"));
            Thread.Sleep(3);
        }
    }

    /// <summary>The stalls that overlap the span [fromMs, toMs), on the clock of <see cref="Now"/>.</summary>
    public Report Between(double fromMs, double toMs) {
        lock (samples) return Summarize(samples, fromMs, toMs);
    }

    /// <summary>The stalls longer than <paramref name="overMs"/> that overlap the span: when each began and how long it was.</summary>
    public IReadOnlyList<Sample> Stalls(double fromMs, double toMs, double overMs) {
        lock (samples) return samples.Where(s => s.WaitMs > overMs && s.StartMs < toMs && s.StartMs + s.WaitMs > fromMs).ToList();
    }

    public static Report Summarize(IReadOnlyList<Sample> all, double fromMs, double toMs) {
        int count = 0, over16 = 0, over50 = 0, over100 = 0;
        double longest = 0, frozen = 0;
        foreach (var s in all) {
            // Overlap, not "started inside": a 500 ms stall that began just before the span is the one that matters.
            if (s.StartMs >= toMs || s.StartMs + s.WaitMs <= fromMs) continue;
            count++;
            if (s.WaitMs > longest) longest = s.WaitMs;
            if (s.WaitMs > 16) over16++;
            if (s.WaitMs > 50) { over50++; frozen += s.WaitMs; }
            if (s.WaitMs > 100) over100++;
        }
        return new Report(count, longest, over16, over50, over100, frozen);
    }

    public void Dispose() {
        running = false;
    }
}
