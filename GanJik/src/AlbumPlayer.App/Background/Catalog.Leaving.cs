using AlbumPlayer.Core;

namespace AlbumPlayer.App.Background;

// The program's windows are closed while what the person asked for is still being done: the program finishes that
// with no window, and what it does by itself stops and lets go of its memory. Then the program ends, and what was not
// made stays in the lists of what waits for the next start.
public sealed partial class Catalog {
    // Finishing with the windows closed: nothing is done by itself.
    volatile bool quiet;
    // The program is ending: the lists of what waits keep what is on them now.
    volatile bool leaving;
    bool facesWere, similarWere;

    /// <summary>A GIF or a cut part was made and put where new files go. Any thread.</summary>
    public event Action<string>? FileMade;

    void Made(string file) {
        try { FileMade?.Invoke(file); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    /// <summary>
    /// The windows are closed and the program finishes what the person asked for (on): what is done by itself stops (the search for
    /// faces and for similar photos, reading folders and the whole computer, checking the originals of covers, a thumbnail's few seconds,
    /// reading ahead) and the pictures in memory are let go. A thumbnail's few seconds stay on their list for the next start. Off: a
    /// window was opened again meanwhile; the searches that were stopped go on. On the screen thread.
    /// </summary>
    public void Quiet(bool on) {
        IoGuard.AssertOnUi();
        if (quiet == on) return;
        quiet = on;
        if (!on) {
            if (facesWere) faceSearch?.Start();
            if (similarWere) similar?.StartFull();
            facesWere = similarWere = false;
            return;
        }
        facesWere = faceSearch?.Busy == true;
        similarWere = similar?.Busy == true;
        faceSearch?.Stop();
        similar?.Stop();
        StopScan();
        foreach (var job in Jobs.Snapshot())
            if (job.IsOpen && job.Kind is JobKind2.Remember or JobKind2.Crawl or JobKind2.Originals or JobKind2.Tiles) Jobs.Cancel(job.Id);
        foreach (var entry in Line.Snapshot())
            if (!entry.Asked) Jobs.Cancel(entry.Id);
        LetGoOfPictures();
    }

    /// <summary>The program ends: whatever is still on the line of makings stops, and stays in the list of what waits (made at the next
    /// start).</summary>
    public void Leave() {
        string? last = null;
        // (Under the list's lock: a writing of it that began before has ended, and none begins after.)
        lock (waitingGate) {
            // What ended a moment ago, whose writing was handed behind and had not come yet, goes out of the list now: it is
            // written once more as it is, before what stays on the line is stopped (it was made again at the next start:, 가). Put
            // together here from memory, written behind (LeaveWork, waited for with the records' closing).
            if (!closed && waitingRead && canWrite) last = WaitingText();
            leaving = true;
        }
        if (last != null) LeaveWork = Task.Run(() => { lock (waitingGate) PutWaiting(last); });
        AiHistory.StopAll();
        foreach (var entry in Line.Snapshot()) Jobs.Cancel(entry.Id);
    }

    /// <summary>The list of what waits, written one last time when the program ends (<see cref="Leave"/>).</summary>
    public Task LeaveWork { get; private set; } = Task.CompletedTask;
}
