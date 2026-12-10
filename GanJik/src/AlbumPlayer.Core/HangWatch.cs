namespace AlbumPlayer.Core;

/// <summary>
/// Tells once in a run when the screen thread did not answer for as long as Windows waits before it calls a window
/// "not responding", once it recovers, along with what it was doing meanwhile (the names of <see
/// cref="LagWatch.Doing"/>). Another thread hands the screen thread an empty piece of work at input priority twice a
/// second and waits for it (what a person feels as a freeze, as <see cref="LagWatch"/> measures it); nothing is done
/// for each picture, and the screen thread never waits for this one.
/// </summary>
public sealed class HangWatch : IDisposable {
    /// <summary>
    /// Microsoft, "IsHungAppWindow function (winuser.h)", https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-ishungappwindow
    /// Microsoft Win32 docs: "An application is considered to be not responding if it is not waiting for input,
    /// is not in startup processing, and has not called PeekMessage within the internal timeout period of 5 seconds." Its Remarks:
    /// "The Windows timeout criteria of 5 seconds is subject to change."
    /// </summary>
    public const int NotRespondingMs = 5000;
    const int Between = 500;

    readonly Action<Action> postAtInputPriority;
    readonly Action<double, string> froze;
    readonly Thread thread;
    volatile bool running = true;

    /// <param name="postAtInputPriority">Queues work on the screen thread at input priority and returns at once.</param>
    /// <param name="froze">Told once, on this watch's thread, when the screen thread answers again after it: how long it was held
    /// (ms), and what it was doing meanwhile.</param>
    public HangWatch(Action<Action> postAtInputPriority, Action<double, string> froze) {
        this.postAtInputPriority = postAtInputPriority;
        this.froze = froze;
        thread = new Thread(Loop) { IsBackground = true, Name = "GanJik hang watch", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    void Loop() {
        using var answered = new ManualResetEventSlim(false);
        while (running) {
            double start = LagWatch.Now;
            answered.Reset();
            try { postAtInputPriority(answered.Set); } catch (Exception) { Thread.Sleep(1000); continue; }
            long asked = Environment.TickCount64;
            if (answered.Wait(NotRespondingMs)) { Thread.Sleep(Between); continue; }
            if (Slept(asked, NotRespondingMs)) continue;
            // Held as long as Windows waits: what it is doing is looked at until it answers (the work that held it has no name
            // any more by then).
            var seen = new Dictionary<string, int>();
            bool slept = false;
            while (running) {
                long step = Environment.TickCount64;
                if (answered.Wait(Between)) break;
                slept |= Slept(step, Between);
                string name = LagWatch.Activity;
                seen[name] = seen.GetValueOrDefault(name) + 1;
            }
            if (!running) return;
            if (slept) continue;
            double held = LagWatch.Now - start;
            string doing = string.Join(", ", seen.Where(p => p.Key.Length > 0).OrderByDescending(p => p.Value).Select(p => p.Key));
            try { froze(held, doing); } catch (Exception problem) { ErrorLog.Quiet(problem); }
            return;
        }
    }

    // The computer was asleep during a wait: this clock counts the time asleep, and the wait did not end when it should have by it
    // (by more than Windows' own time for "not responding"). Nothing of ours froze then.
    static bool Slept(long since, int waited) => Environment.TickCount64 - since > waited + NotRespondingMs;

    public void Dispose() => running = false;
}
