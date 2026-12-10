using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// Holding what a playing video needs before memory runs out: each large view says whether it plays a video now and
// what it holds read ahead and of its scenes; MemoryHold follows the free memory with Holt's trend and, when it is
// going to run short sooner than what was read ahead lasts, keeps that much of the program's memory from being taken
// by Windows until no view plays.
public sealed partial class ViewerEngine {
    // The scenes the player holds decoded at a time, counted for the hold: what the decoder hands on and what the drawing keeps. (A scene
    // decoded on the graphics card is in its memory, not the program's; then this part of the hold is more than is needed.)
    const int HeldScenes = 4;

    MemoryHold.Want holdSaid;
    bool holdOn;
    long holdSafety = -1;

    /// <summary>Called from Idle: says what this view wants held when that changed (cheap otherwise).</summary>
    void HoldTick() {
        var settings = host.Settings();
        bool on = settings.Get(AppSettings.MemoryHoldOn);
        long safety = settings.Get(AppSettings.MemorySafety) * (1L << 20);
        bool playing = !awaitingStart && loaded && firstScene && !failed && !paused && !eof && Motion && coverShown == null
            && items.Count > index && items[index].Kind == MediaKind.Video;
        long bytes = 0;
        if (playing) {
            // What is read ahead: the seconds asked for × the file's bytes a second, with the half again of room the read-ahead gives
            // (never more than mpv was allowed); and the scenes, 1.5 bytes a dot (the usual 4:2:0 picture).
            double perSecond = BytesPerSecond;
            long ahead = perSecond > 0 ? Math.Min(aheadBytes, (long)(aheadSecs * perSecond * 1.5)) : 0;
            bytes = ahead + (long)(pixelWidth * pixelHeight * 1.5 * HeldScenes);
        }
        var want = new MemoryHold.Want(playing, bytes, playing ? aheadSecs : 0);
        if (want == holdSaid && on == holdOn && safety == holdSafety) return;
        (holdSaid, holdOn, holdSafety) = (want, on, safety);
        MemoryHold.Report(this, want, on, safety);
    }

    /// <summary>The view closes: it holds nothing any more.</summary>
    void HoldForget() => MemoryHold.Forget(this);
}
