namespace AlbumPlayer.Core;

/// <summary>
/// The program's own threads that work behind (tile pictures, the drives' lines, moving files, faces, making a GIF).
/// While a video goes first, the whole program is one class above other programs, and these step down so that they
/// stay where they were and only the video goes up.
///
/// What the steps are (Windows, "Scheduling Priorities"): a thread's place is its program's class plus its own step. In the
/// usual class, Lowest, Below normal and Normal are 6, 7 and 8; one class up they are 8, 9 and 10. So Normal becomes Lowest
/// (8 → 8) and Above normal becomes Below normal (9 → 9): the very same place. Below normal and Lowest have no step under
/// Lowest but Idle (1): they go to Lowest, one and two places above where they were, still two under the video's 10. Idle is
/// not used: a thread so low that holds a lock the screen waits for could make the screen wait (the screen comes first).
/// </summary>
public static class BehindThreads {
    static readonly Lock gate = new();
    // Each thread, with the step it has when nothing goes first.
    static readonly List<(Thread Thread, ThreadPriority Usual)> threads = [];
    static bool ahead;

    /// <summary>A thread that works behind for as long as it lives (one made for that). Before or after it is started.</summary>
    public static void Add(Thread thread) {
        lock (gate) {
            threads.RemoveAll(one => Ended(one.Thread));
            var usual = thread.Priority;
            threads.Add((thread, usual));
            if (ahead) Put(thread, Under(usual));
        }
    }

    /// <summary>The thread this is called on works behind until the end of the using (work on a shared thread). Only around work
    /// that does not await: it must end on the same thread.</summary>
    public static Scope Enter() {
        var thread = Thread.CurrentThread;
        lock (gate) {
            // (A thread that is on the list for its whole life already stays as it is.)
            if (threads.Exists(one => ReferenceEquals(one.Thread, thread))) return default;
            var usual = thread.Priority;
            threads.Add((thread, usual));
            if (ahead) Put(thread, Under(usual));
            return new Scope(thread, usual);
        }
    }

    public readonly struct Scope(Thread thread, ThreadPriority usual) : IDisposable {
        readonly Thread? mine = thread;
        readonly ThreadPriority back = usual;

        public void Dispose() {
            if (mine is not { } thread) return;
            var usual = back;
            lock (gate) {
                int at = threads.FindIndex(one => ReferenceEquals(one.Thread, thread));
                if (at >= 0) threads.RemoveAt(at);
                Put(thread, usual);
            }
        }
    }

    /// <summary>Told when the program goes up a class (true) and back (false).</summary>
    public static void Shift(bool up) {
        lock (gate) {
            if (up == ahead) return;
            ahead = up;
            threads.RemoveAll(one => Ended(one.Thread));
            foreach (var (thread, usual) in threads) Put(thread, up ? Under(usual) : usual);
        }
    }

    /// <summary>The step that keeps a thread where it was when the program is one class up (two places higher).</summary>
    public static ThreadPriority Under(ThreadPriority usual) => usual switch {
        ThreadPriority.Highest => ThreadPriority.Normal,
        ThreadPriority.AboveNormal => ThreadPriority.BelowNormal,
        _ => ThreadPriority.Lowest,
    };

    static bool Ended(Thread thread) => (thread.ThreadState & (ThreadState.Stopped | ThreadState.Aborted)) != 0;

    static void Put(Thread thread, ThreadPriority priority) {
        try { if (!Ended(thread) && thread.Priority != priority) thread.Priority = priority; }
        catch (ThreadStateException) { }
    }
}
