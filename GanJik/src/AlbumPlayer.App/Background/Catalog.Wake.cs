using System.Collections.Concurrent;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// A drive that has gone to sleep is woken a moment before it is wanted, so that what is opened from it does not wait
// for it to wake: when the mouse rests on a tile (AppSettings.WakeOnHover), and when it moves over a large view whose
// video has stood still a long while (AppSettings.WakeOnMouse). One small block of the file is read past Windows'
// memory of it (FileIdentity.WakeRead), so that only the disk itself can answer; nothing is written, and the file is
// let go of at once, so taking the drive out ([꺼내기]) is not held up by it.
//
// It is read on the drive's own line (Disk), after what that drive reads for the screen: taking a drive out holds the
// line and waits for what runs on it, and a drive that does not answer keeps only its own line waiting, never the
// screen. Only an answer counts as the drive having been read (VolumeQueues.AwakeLately); a drive that gave none
// (taken out, a network drive not reached) is not tried again for a minute, so its line is not kept waiting over and
// over. A file of it that could not be opened (gone since the folder was read, held by another program) is no answer
// of the drive: the drive is tried again with the next file.
public sealed partial class Catalog {
    /// <summary>The same drive is woken here at most once in this many milliseconds (10 seconds).</summary>
    public const int WakeAgainMs = 10000;
    /// <summary>A drive that gave no answer is not woken again for this many milliseconds (a minute).</summary>
    public const int WakeAfterNoAnswerMs = 60000;

    // When each drive was last woken here, and when one last gave no answer (Environment.TickCount64), by its line.
    readonly ConcurrentDictionary<string, long> wokenAt = new(StringComparer.OrdinalIgnoreCase), noAnswerAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Wakes the drive this file is on, behind (any thread; asks only what is in memory, and never waits). Not done for the drive the
    /// program keeps its records on, a drive that was read a moment ago or is being read, one woken a moment ago, one being taken out,
    /// one that files are being moved or copied to or from or sent to the Recycle Bin from, and one that reads without turning (an SSD).
    /// </summary>
    public void WakeDrive(string path) {
        if (closed || path.Length < 3) return;
        string line = VolumeQueues.LineOf(path);
        if (line.Length == 0 || string.Equals(line, VolumeQueues.LineOf(paths.Root), StringComparison.OrdinalIgnoreCase)) return;
        if (VolumeTable.LetterOf(path) is { } letter && ejectingLetters.ContainsKey(letter)) return;
        // (Read a moment ago, or being read: it is awake.)
        if (Disk.AwakeLately(path, WakeAgainMs) || Disk.Busy(path) || Tiles.Running(path)) return;
        long now = Environment.TickCount64;
        if (noAnswerAt.TryGetValue(line, out long failed) && now - failed < WakeAfterNoAnswerMs) return;
        while (true) {
            if (wokenAt.TryGetValue(line, out long last)) {
                if (now - last < WakeAgainMs) return;
                if (wokenAt.TryUpdate(line, now, last)) break;
            } else if (wokenAt.TryAdd(line, now)) break;
        }
        _ = Task.Run(() => {
            if (closed || SendingOn(path)) return;
            _ = Disk.Run(path, WorkRank.Soon, () => {
                // (Not read, or no answer: the drive is not counted as read.)
                bool answered = false;
                try {
                    if (closed || FileIdentity.NoSeekPenalty(path) == true || SendingOn(path)) return;
                    if (VolumeTable.LetterOf(path) is { } letter && ejectingLetters.ContainsKey(letter)) return;
                    SlowDiskSim.Touch(path);
                    answered = FileIdentity.WakeRead(path, out bool fileOnly);
                    if (!answered && !fileOnly) noAnswerAt[line] = Environment.TickCount64;
                } finally { if (!answered) VolumeQueues.Unanswered(); }
            });
        });
    }

    // Files are being moved or copied to or from this drive (waiting or going), or sent to the Recycle Bin from it: it is not
    // read in between (and it is awake anyway).
    bool SendingOn(string path) {
        string line = VolumeQueues.LineOf(path);
        foreach (string sent in going.Keys)
            if (string.Equals(VolumeQueues.LineOf(sent), line, StringComparison.OrdinalIgnoreCase)) return true;
        if (files is not { } engine) return false;
        long volume = model.Volumes.TryStore(path, out var place) ? place.VolumeId : StoredPath.NoVolume;
        bool Same(StoredPath p) => volume != StoredPath.NoVolume ? p.VolumeId == volume
            : p.IsNetwork && string.Equals(VolumeQueues.LineOf(p.Path), line, StringComparison.OrdinalIgnoreCase);
        foreach (var batch in engine.Batches) {
            if (batch.State is not (BatchState.Waiting or BatchState.Running)) continue;
            foreach (var file in batch.Files) if (!file.Ended && (Same(file.Source) || Same(file.TargetFolder))) return true;
        }
        return false;
    }
}
