using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// The places of the video's thumbnails read ahead ('썸네일 장면 둘레를 미리 읽어 두기'), in the large view only: a jump to one of
// them (a thumbnail clicked beside the video, or the original shown at a thumbnail's scene) finds what it reads in
// Windows' memory of the file, and does not wait for the drive.
//
// What is read: for each scene of a thumbnail of this video, from where the player starts for a jump there (a second before it, back to
// the picture it can start from) to six seconds past it (ScenePlaces: exact in an MP4 or MOV, guessed in other files). The sixteen
// nearest to where the video is, none within ten seconds of it (that is read ahead or kept anyway); at most 48 MiB for a scene and
// 512 MiB for a file. Read into Windows' memory of the file, not the program's: Windows lets it go by itself when memory is wanted.
//
// When: never before the video has played on (or stood still) for 3 seconds after it was opened or jumped in, and only while the player
// has all it wants to read (mpv's demuxer-cache-idle), one piece of 2 MiB at a time on the drive's own line, after everything else that
// drive reads (WorkRank.Behind): what the video needs to play is always read first. Not once it has stood still for 20 seconds (the drive
// may be going to sleep, and is not kept awake or woken for this), not on an SSD (it reads any place at once), and not again for the
// same file while it stays on.
public sealed partial class ViewerEngine {
    const double AroundBeforeSecs = 1, AroundAfterSecs = 6, AroundNearSecs = 10, AroundStillMs = 20000;
    const int AroundMostScenes = 16, AroundPiece = 2 << 20;
    const long AroundMostEach = 48L << 20, AroundMostFile = 512L << 20;

    // The file whose places were asked for (its serial; -1: none yet), what is left to read of them, how much was read, whether a
    // piece (or the places) is being read now, and not before when.
    long aroundFor = -1;
    List<ScenePlaces.Part>? aroundLeft;
    long aroundRead;
    bool aroundBusy;
    double aroundCalmAt;
    // The player has all it wants to read now (demuxer-cache-idle).
    bool demuxIdle;

    /// <summary>A jump or another file: nothing is read around for a moment (worker).</summary>
    void AroundBack() => aroundCalmAt = Now + CalmAheadMs;

    /// <summary>A file is asked for: what was planned for the one before is dropped (worker).</summary>
    void AroundLoad() {
        aroundFor = -1;
        aroundLeft = null;
        aroundRead = 0;
        aroundBusy = false;
        aroundCalmAt = Now + CalmAheadMs;
    }

    /// <summary>Called from Idle: reads the next piece when the time is right. Returns when to look again (0: not before something
    /// happens).</summary>
    double AroundTick(double now) {
        if (aroundBusy || host.Behind is not { } behind) return 0;
        if (awaitingStart || !loaded || !firstScene || failed || letGo || !Motion || durationMs <= 0 || AheadPath() is not { } path) return 0;
        if (aroundFor == serial && aroundLeft is not { Count: > 0 }) return 0;
        if (!host.Settings().Get(AppSettings.ReadAroundScenes) || RestFor4K) return 0;
        if (now < aroundCalmAt) return aroundCalmAt;
        if (restSince > 0 && now - restSince >= AroundStillMs) return 0;
        if (!demuxIdle) return 0;
        long mine = serial;
        if (aroundFor != serial) {
            aroundFor = serial;
            aroundLeft = null;
            double at = positionMs / 1000, length = durationMs / 1000;
            var scenes = host.ScenesOf(path).Select(ms => ms / 1000).Where(s => s >= 0 && s < length && Math.Abs(s - at) > AroundNearSecs)
                .Distinct().OrderBy(s => Math.Abs(s - at)).Take(AroundMostScenes).ToList();
            if (scenes.Count == 0) { aroundLeft = []; return 0; }
            aroundBusy = true;
            behind(path, () => {
                List<ScenePlaces.Part> parts = FileIdentity.NoSeekPenalty(path) == true ? [] : ScenePlaces.Of(path, scenes, length, AroundBeforeSecs, AroundAfterSecs, AroundMostEach);
                session.Post(() => {
                    if (mine != serial) return;
                    aroundLeft = parts;
                    aroundBusy = false;
                });
            });
            return 0;
        }
        var part = aroundLeft![0];
        int piece = (int)Math.Min(AroundPiece, part.Length);
        if (part.Length - piece > 0) aroundLeft[0] = new ScenePlaces.Part(part.Start + piece, part.End);
        else aroundLeft.RemoveAt(0);
        aroundRead += piece;
        if (aroundRead >= AroundMostFile) aroundLeft.Clear();
        aroundBusy = true;
        behind(path, () => {
            bool ok = true;
            try { ScenePlaces.ReadInto(path, part.Start, piece); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { ok = false; }
            session.Post(() => {
                if (mine != serial) return;
                aroundBusy = false;
                // (The file can't be read now: nothing more is read of it.)
                if (!ok) aroundLeft?.Clear();
            });
        });
        return 0;
    }
}
