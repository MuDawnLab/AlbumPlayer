using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// At the end the window chooses whether to advance, play again or close. Default playback loops in the player,
// except when the audio clock ends before a silent video's last frame.
// A part that repeats goes on repeating; a GIF and a moving WebP are GIFs
// whatever their length; the next file is the next one that may move (photos are skipped; a WebP that turns out to be still is
// gone past too); at the last file it stops; nothing unsaved is asked about by itself (a subtitle with changes, a thumbnail
// being made: it stops on the last scene instead); while a thumbnail or a moving picture is made it goes round as before.
public sealed partial class ViewerEngine {
    double slideMs, slideAt;
    public double SlideSeconds => System.Threading.Volatile.Read(ref slideMs) / 1000;
    public void ChangeSlideInterval(double seconds) => session.Post(() => {
        if (slideMs <= 0 || seconds <= 0) return;
        slideMs = seconds * 1000;
        slideAt = 0;
    });
    public void StopSlideshow() => session.Post(() => {
        slideAt = slideMs = 0;
        ApplyEndWay();
    });

    double SlideTick(double now) {
        if (slideMs <= 0 || (!firstScene && !failed) || (Motion && !failed) || coverShown != null ||
            madeShown != null || movingLive != null || cover != null || subtitle is { Dirty: true }) {
            slideAt = 0;
            return double.MaxValue;
        }
        if (slideAt == 0) slideAt = now + slideMs;
        if (now < slideAt) return slideAt;
        AdvanceSlide();
        return double.MaxValue;
    }

    void AdvanceSlide() {
        if (index + 1 < items.Count) Load(index + 1);
        else {
            slideAt = slideMs = 0;
            Note(ViewerTexts.LastFile.Now);
        }
    }

    enum EndWay { Loop, Stop, Next, Close }

    // The player was told not to go round (the options every file is loaded with say it does: false again at each Load).
    bool endHolds;
    bool silentLoop;
    double silentLoopAt;
    // The end was told of, for this time it was come to.
    bool endTold;
    // This file was come to by going on from the end of the one before: a still picture is gone past.
    bool cameByEnd;

    EndWay EndWayNow() {
        // (A thumbnail's own picture or moving picture shown in the original's place, and a part that repeats, go round as ever.)
        if (!Motion || coverShown != null || madeShown != null || part.Whole && part.Repeat || movingLive != null || index >= items.Count || items[index].OnePicture) return EndWay.Loop;
        if (slideMs > 0) return EndWay.Next;
        var settings = host.Settings();
        var item = items[index];
        bool gif = heldGif != null || moving != null || item.Kind == MediaKind.Animation || item.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || durationMs < settings.Get(AppSettings.GifUnder) * 60_000;
        return settings.Get(gif ? AppSettings.GifEnd : AppSettings.VideoEnd) switch {
            AppSettings.EndStop => EndWay.Stop,
            AppSettings.EndNext => EndWay.Next,
            AppSettings.EndClose => EndWay.Close,
            _ => EndWay.Loop,
        };
    }

    // Tells the player whether it goes round, when that is another answer than the one it was given last (force: told again
    // whatever it was given, after D and F).
    void ApplyEndWay(bool force = false) {
        // (D and F hold the end their own way while they step: EndStepping comes back here.)
        if (stepping || awaitingStart) return;
        var way = EndWayNow();
        bool wait = way == EndWay.Loop && Motion && !hasSound && heldGif == null && moving == null &&
            coverShown == null && madeShown == null && movingLive == null && cover == null && !(part.Whole && part.Repeat) &&
            index < items.Count && !items[index].OnePicture && items[index].Kind == MediaKind.Video;
        bool hold = way != EndWay.Loop || wait;
        if (hold == endHolds && wait == silentLoop && !force) return;
        endHolds = hold;
        silentLoop = wait;
        silentLoopAt = 0;
        session.Set("loop-file", hold ? "no" : "inf");
        session.Set("keep-open", hold ? "always" : "no");
        session.Set("keep-open-pause", wait ? "no" : "yes");
    }

    /// <summary>The settings changed: whether the file that is on goes round is looked at again.</summary>
    public void EndsChanged() => session.Post(() => ApplyEndWay());

    // eof-reached came true.
    void CameToEnd() {
        if (!endHolds || endTold || stepping || pictureStep != 0 || !firstScene || failed || measuring != null || drag == Drag.Seek) return;
        endTold = true;
        // (While a thumbnail is made here it goes round, as it always did.)
        if (cover != null) { PlayFromStart(); return; }
        var way = EndWayNow();
        // The short external silence is already over. In this case mpv can signal EOF as soon as the last
        // picture is due, even with audio-stream-silence enabled. Leave that picture up for its own interval.
        if (way == EndWay.Loop && silentLoop && !paused) silentLoopAt = Now + frameMs / speed;
        if (way is EndWay.Next or EndWay.Close) Asked?.Invoke(new ViewerRequest(way == EndWay.Next ? ViewerAsk.EndNext : ViewerAsk.EndClose));
        // (Stop: the player stands on the last scene by itself.)
    }

    double SilentLoopTick(double now) {
        if (silentLoopAt == 0) return 0;
        if (!eof || paused || stepping || failed || measuring != null || drag == Drag.Seek) { silentLoopAt = 0; return 0; }
        if (now < silentLoopAt) return silentLoopAt;
        silentLoopAt = 0;
        PlayFromStart();
        return 0;
    }

    void PlayFromStart() {
        session.Command("seek", "0", "absolute+exact");
        positionMs = 0;
        if (paused) { paused = false; session.Set("pause", false); KeepSilence(); }
        dirty = true;
        Publish();
    }

    /// <summary>The window's answer when the end was told of and something is being made in it: it goes round.</summary>
    public void PlayAgain() => session.Post(() => { if (eof && endHolds) PlayFromStart(); });

    /// <summary>The window's answer when the end was told of: the next file that may move, in the album's order (as L).</summary>
    public void NextAfterEnd() => session.Post(() => { if (eof && endHolds) GoOnFromEnd(); });

    void GoOnFromEnd() {
        if (cover != null || subtitle is { Dirty: true }) return;
        if (slideMs > 0) { AdvanceSlide(); return; }
        for (int to = index + 1; to < items.Count; to++) {
            var item = items[to];
            if (item.OnePicture || item.Kind is not (MediaKind.Video or MediaKind.Animation) && !item.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) continue;
            Load(to);
            cameByEnd = true;
            return;
        }
        Note(ViewerTexts.LastFile.Now);
    }

    // The first scene of a file is up (PlaybackRestart).
    void EndFirstScene() {
        bool came = cameByEnd;
        cameByEnd = false;
        ApplyEndWay();
        // (A WebP that was gone on to may be a still one.)
        if (came && isImage && moving == null && heldGif == null && !failed) GoOnFromEnd();
    }
}
