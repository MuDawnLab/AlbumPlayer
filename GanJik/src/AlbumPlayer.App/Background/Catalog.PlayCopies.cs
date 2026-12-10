using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Background;

// A 4K video that stuttered on this computer gets a copy to play from, made behind at the screen's size in
// H.264 (which a weak graphics card decodes by itself): only while nothing plays (never while a video plays, whatever
// the making settings say), on one thread at the lowest priority, through the same line as every other making
// (MakeLine) and with the encoder this computer was found to make H.264 with (encoder.txt). The original is never
// touched; the copy is kept with the original's size and the time it was changed, and the large view plays it only
// while those are the same. Past the room the person allows (PlayCopyRoom), the copies not played for longest are
// deleted.
public sealed partial class Catalog {
    static readonly LocalText CopyJob = new("‘{0}’ 재생용 사본 만들기", "Making a copy to play ‘{0}’ from");
    static readonly LocalText DoingCopy = new("재생용 사본 만드는 중", "Making a copy to play from");

    PlayCopies? copies;
    readonly HashSet<string> copyAsked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The copies to play 4K videos from (their list is read behind once the tools were looked for).</summary>
    public PlayCopies Copies => LazyInitializer.EnsureInitialized(ref copies, () => new PlayCopies(paths.PlayCopiesDir));

    static long CopyRoomBytes => (long)AppState.Settings.Get(AppSettings.PlayCopyRoom) * 1024 * 1024;

    // At the start, behind: the list is read; with copies set to "never", the ones there are deleted, and past the room the oldest.
    void StartCopies() => _ = Task.Run(() => {
        try {
            Copies.Load();
            Copies.Trim(AppState.Settings.Get(AppSettings.PlayCopy) == AppSettings.FourKAuto ? CopyRoomBytes : 0);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    });

    /// <summary>A large view played a copy (it is the last to be deleted for room), or found it no longer matches its original (it
    /// is deleted). Any thread.</summary>
    public void CopyUsed(string original, bool played) => _ = Task.Run(() => {
        try { if (played) Copies.Played(original); else Copies.Remove(original); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    });

    /// <summary>The size a copy of a <paramref name="width"/>×<paramref name="height"/> video is made at: as big as it can show on a
    /// screen of <paramref name="screenLong"/>×<paramref name="screenShort"/> turned its way (a vertical 4K video on an FHD monitor:
    /// 1080×1920), times <paramref name="percent"/>. (0, 0): hardly smaller than the original, nothing to gain.</summary>
    public static (int Width, int Height) CopySize(int width, int height, int screenLong, int screenShort, double percent) {
        if (width <= 0 || height <= 0 || screenLong <= 0 || screenShort <= 0 || percent <= 0) return (0, 0);
        bool upright = height > width;
        double boxW = upright ? screenShort : screenLong, boxH = upright ? screenLong : screenShort;
        double scale = Math.Min(boxW / width, boxH / height) * percent / 100;
        if (scale >= 0.9) return (0, 0);
        static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);
        return (Even(width * scale), Even(height * scale));
    }

    /// <summary>A 4K video stuttered in a large view on a screen of this size: a copy of it is made behind, once nothing plays (once a
    /// run for each video; never with copies set to "never").</summary>
    public void QueuePlayCopy(StruggledVideo video, int screenLong, int screenShort) {
        if (!canWrite || clips == null || closed || AppState.Settings.Get(AppSettings.PlayCopy) != AppSettings.FourKAuto) return;
        var (width, height) = CopySize(video.Width, video.Height, screenLong, screenShort, AppState.Settings.Get(AppSettings.PlayCopySize));
        if (width <= 0) return;
        lock (copyAsked) if (!copyAsked.Add(video.Path)) return;
        var job = Jobs.Start(JobKind2.Make, CopyJob.Format(PathText.NameOf(video.Path)), doing: DoingCopy.Now);
        _ = Task.Run(async () => {
            try {
                string? problem = await MakePlayCopy(video, width, height, job).ConfigureAwait(false);
                if (problem == null) job.Done();
                else if (problem.Length == 0) job.Cancelled();
                else job.Failed(problem);
            } catch (OperationCanceledException) { job.Cancelled(); }
            catch (Exception problem) { ErrorLog.Quiet(problem); job.Failed(problem.Message); }
        });
    }

    // Null: made. "": stopped (or no longer wanted). Else why it could not be made. (One that failed is asked for again when the video
    // stutters the next time it is opened.)
    async Task<string?> MakePlayCopy(StruggledVideo video, int width, int height, JobRegistry.Handle job) {
        var entry = Line.Add(job, asked: false, Jobs.Find(job.Id)?.Title ?? "", () => video.Path);
        entry.NeverWhilePlaying = true;
        try {
            while (true) {
                // One at a time, behind what the person asked for, and only while nothing plays (MakeLine).
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                if (closed || clips is not { } maker || AppState.Settings.Get(AppSettings.PlayCopy) != AppSettings.FourKAuto) return "";
                // The original as it is now: its size and the time it was changed go with the copy (on its drive's line).
                var before = await Disk.Run(video.Path, WorkRank.Behind, () => FactsOf(video.Path), job.Stop).ConfigureAwait(false);
                if (before is not { } facts) return "the original is not there";
                string name = PlayCopies.NameFor(video.Path), target = Path.Combine(Copies.Folder, name);
                ClipResult result;
                using (var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again)) {
                    try {
                        using (turn.Tools()) result = maker.MakePlayCopy(video.Path, width, height, video.Fps, target, either.Token);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { continue; }
                }
                if (!result.Made) {
                    if (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) continue;
                    return result.Problem.Length > 0 ? result.Problem : "could not be made";
                }
                // Changed while it was made: a copy of what it was is not kept.
                var after = await Disk.Run(video.Path, WorkRank.Behind, () => FactsOf(video.Path), job.Stop).ConfigureAwait(false);
                if (after != before) { DeleteQuietly(target); return ""; }
                Copies.Add(new PlayCopy(video.Path, facts.Size, facts.Changed, video.Width, video.Height, video.Codec, name, DateTime.UtcNow.Ticks, result.Bytes), CopyRoomBytes);
                return null;
            }
        } finally {
            Line.Leave(entry);
            lock (copyAsked) copyAsked.Remove(video.Path);
        }
    }

    static (long Size, long Changed)? FactsOf(string path) {
        try {
            var file = new FileInfo(path);
            return file.Exists ? (file.Length, file.LastWriteTimeUtc.ToFileTimeUtc()) : null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
