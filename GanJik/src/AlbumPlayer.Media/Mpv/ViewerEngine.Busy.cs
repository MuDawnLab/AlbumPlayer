using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// [내 컴퓨터에서 재 보기]: only when the person presses the button in the settings, the video that is open plays for a few
// seconds drawn the fine way, and what the graphics card took for one scene (mpv's vo-passes: the timings of each of
// its passes, read from the card itself) and how many scenes were not shown in time (frame-drop-count) are handed
// back. Nothing else is measured, nothing is sent anywhere; the settings keep it on C: (DrawPower).
public sealed partial class ViewerEngine {
    sealed class Measuring {
        public required Action<DrawMeasure?, string> Done;
        public double AskedAt, StartAt, CountFrom;
        public bool Started, Asked, WasPaused;
        public long Serial, Drops0 = -1, Drops1 = -1;
    }

    // From pressing the button to counting (the first scenes after playing on, and the shader of the fine way, are not counted), and how
    // long it counts. Under 8 seconds a video is too short for it; nearer its end than that, it goes back to 8 seconds before the end.
    const double MeasureSettleMs = 1500, MeasureMs = 5000, MeasureWaitMs = 20000, MeasureLeastMs = 8000;

    Measuring? measuring;

    /// <summary>Plays the video that is open for a few seconds drawn the fine way and hands back what was measured (on the worker), or
    /// null and why not. A video that is still opening is waited for.</summary>
    public void Measure(Action<DrawMeasure?, string> done) => session.Post(() => {
        if (measuring != null) { done(null, ViewerTexts.MeasureAlready.Now); return; }
        measuring = new Measuring { Done = done, AskedAt = Now };
    });

    /// <summary>The plan the player is given: the fine way while measuring; otherwise, while it draws lighter because the card is busy,
    /// no bigger than that.</summary>
    DrawPlan Effective(DrawPlan plan) {
        if (measuring is { Started: true }) return DrawPlan.Fine;
        if (busyPart < plan.Part && !isImage && cover == null && BusyOn) return new DrawPlan(plan.Plain, busyPart);
        return plan;
    }

    /// <summary>Called from Idle. Returns when to look again (0: not before something happens).</summary>
    double MeasureTick(double now) {
        if (measuring is not { } m) return 0;
        if (!m.Started) {
            if (failed) { EndMeasure(null, ViewerTexts.MeasureNotOpen.Now); return 0; }
            if (!loaded || !firstScene) {
                if (now - m.AskedAt > MeasureWaitMs) { EndMeasure(null, ViewerTexts.MeasureNotOpen.Now); return 0; }
                return now + 100;
            }
            if (isImage || !Motion || cover != null) { EndMeasure(null, ViewerTexts.MeasureNotVideo.Now); return 0; }
            if (durationMs > 0 && durationMs < MeasureLeastMs) { EndMeasure(null, ViewerTexts.MeasureTooShort.Now); return 0; }
            m.Started = true;
            m.Serial = serial;
            m.WasPaused = paused;
            m.StartAt = now;
            if (durationMs > 0 && (eof || durationMs - positionMs < MeasureLeastMs))
                session.Command("seek", ((durationMs - MeasureLeastMs) / 1000).ToString("0.###", Inv), "absolute+keyframes");
            if (paused) session.Set("pause", false);
            if (loaded && !failed) ApplyShaders(lookChanged: false);
            return now + MeasureSettleMs;
        }
        if (m.Serial != serial) { EndMeasure(null, ViewerTexts.MeasureOtherFile.Now); return 0; }
        if (m.CountFrom > 0 && paused) { EndMeasure(null, ViewerTexts.MeasurePaused.Now); return 0; }
        if (m.CountFrom <= 0) {
            if (now < m.StartAt + MeasureSettleMs) return m.StartAt + MeasureSettleMs;
            m.CountFrom = now;
            session.Get("frame-drop-count", value => { if (measuring == m) m.Drops0 = value as long? ?? -1; });
            return now + MeasureMs;
        }
        if (now < m.CountFrom + MeasureMs) return m.CountFrom + MeasureMs;
        if (m.Asked) return 0;
        m.Asked = true;
        session.Get("frame-drop-count", value => { if (measuring == m) m.Drops1 = value as long? ?? -1; });
        // (Every scene of the counted seconds, as far as the player keeps them: 256 a pass.)
        AskDrawing(MeasureMs / 1000 * 0.9, drawMs => { if (measuring == m) FinishMeasure(m, drawMs, (Now - m.CountFrom) / 1000); });
        return 0;
    }

    void FinishMeasure(Measuring m, double drawMs, double seconds) {
        double fps = frameMs > 0 ? 1000 / frameMs : 0;
        bool looked = !FullAdjust.IsIdentity || Spots.Shows, turned = Placement().Turned;
        // The renderer resets its counter on a seek. A backwards or missing count is not a zero-drop sample.
        if (drawMs <= 0 || texWidth <= 0 || fps <= 0 || m.Drops0 < 0 || m.Drops1 < m.Drops0) {
            EndMeasure(null, ViewerTexts.MeasureNoTimes.Now); return;
        }
        int dropped = (int)(m.Drops1 - m.Drops0);
        double work = DrawPower.Work(looked, turned);
        // (What the card drew: a copy playing in the original's place is smaller than the original.)
        EndMeasure(new DrawMeasure((int)texWidth, (int)texHeight, fps, drawMs, dropped, seconds, work,
            DrawPower.PixelsPerSecond(texWidth, texHeight, work, drawMs), DateTime.Now), "");
    }

    /// <summary>Done or given up: paused again if it was, drawn as before, and told.</summary>
    void EndMeasure(DrawMeasure? found, string why) {
        if (measuring is not { } m) return;
        measuring = null;
        if (m.Started && m.Serial == serial) {
            if (m.WasPaused && !paused) session.Set("pause", true);
            if (loaded && !failed) ApplyShaders(lookChanged: false);
        }
        try { m.Done(found, why); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // ----- drawing lighter when the card is busy (3, 4; the formulas are in DrawPower) -----
    // "Draw lighter when a video stutters" on: a video heavier than what was measured starts smaller (rule 3); scenes missed while the
    // card took most of a scene's time cut the size at once (rule 5); and while it is smaller, once a second what the card took says how
    // big it may be again (rule 4), a step at a time after three quiet seconds. Off: none of it, the picture is drawn as before.

    // The part of its size the picture is drawn at (1: as "draw big videos the light way" says).
    double busyPart = 1;
    double busyQuietSince, busyNextAt;
    bool busyPredicted;
    // Scenes the player missed (frame-drop-count), and a run of them being looked at a moment after it began.
    long dropsSeen = -1, dropRun;
    // The scenes missed since the file was opened, for Tab. The player's own counts start again from 0 at every
    // jump to another place (its drawing forgets the scenes it held), which made Tab's number go back to 0 at a click on
    // the bar; so what it says is added up here. The decoder's count is the scenes it left out because it was late
    // (framedrop's decoder part).
    long missedTotal, decoderSeen = -1;
    double dropRunAt, dropRunPosition, lastLagAt;
    // When the player last began to show scenes after opening the file or going to a place (playback-restart). Scenes missed
    // in the SettleAfterMs after it are the start's, not a lag.
    double restartedAt;
    // The small window that says the video stuttered was closed (its X) or used: not shown again for this file.
    bool lagHintClosed;
    // Missed scenes in that moment that make it smaller; a scene that took this much of its time counts as the card's doing.
    const int MissedForCut = 2;
    const double SlowShare = 0.5, JudgeAfterMs = 1000, SettleAfterMs = 1500, LagFixHoldMs = 45_000;

    bool LagFixActive => lastLagAt > 0 && Now - lastLagAt < LagFixHoldMs;

    /// <summary>The small window in the corner that says the video stuttered, with [Reduce lag] and X: only after a lag was judged
    /// (<see cref="Stuttered"/>), for <see cref="LagFixHoldMs"/> after the last one, not after its X for this file, and not while a
    /// thumbnail or a box is being drawn.</summary>
    bool LagHintShown => VideoOnScreen && !isImage && LagFixActive && !lagHintClosed && cover == null && !area.Editing
        && host.Settings().Get(AppSettings.LagAutoHint);

    bool BusyOn => host.Settings().Get(AppSettings.EaseWhenBusy);
    // What the card takes for one scene while it plays, and how much that jumps (DrawJitter,·2): asked once a second
    // while a video plays and either of the settings that use it is on.
    readonly DrawJitter.Estimate sceneTimes = new();
    bool AskDrawOn => BusyOn || host.Settings().Get(AppSettings.SoundAhead);
    double BusyFloor => Math.Clamp(host.Settings().Get(AppSettings.EaseFloor), 25, 100) / 100.0;

    /// <summary>A new file: drawn at its size until it is known to be heavy, and nothing said of stutters.</summary>
    void BusyLoad() {
        busyPart = 1;
        busyPredicted = false;
        busyQuietSince = busyNextAt = dropRunAt = stallEndedAt = 0;
        dropRun = 0;
        sceneTimes.Clear();
        stutters.Clear();
        stutterCount = 0;
        missedTotal = 0;
        lastLagAt = restartedAt = 0;
        lagHintClosed = false;
    }

    /// <summary>Rule 3, once the video's size and its scenes a second are known: heavier than what this computer was measured to draw,
    /// it starts lighter. Nothing measured: nothing changes. True when the size changed.</summary>
    bool BusyStart() {
        if (busyPredicted || isImage || texWidth <= 0 || frameMs <= 0 || cover != null || measuring != null) return false;
        busyPredicted = true;
        double power = DrawPower.Capacity;
        if (power <= 0 || !BusyOn) return false;
        double burden = DrawPower.Burden(texWidth, texHeight, 1000 / SceneMs, DrawPower.Work(!FullAdjust.IsIdentity || Spots.Shows, Placement().Turned));
        double part;
        int playingCount;
        lock (fourKGate) {
            gpuBurden = burden;
            gpuMuted = muted;
            gpuHidden = hiddenNow;
            gpuFourK = fourK;
            if (!paused && Motion && !activePlaying.Contains(this)) activePlaying.Add(this);
            playingCount = activePlaying.Count;
        }
        if (TwoOn && playingCount >= 2) {
            double alloc = AllocatedGpuCapacity();
            part = DrawPower.TargetPart(alloc, burden, BusyFloor);
        } else {
            part = DrawPower.StartPart(burden, power, BusyFloor);
        }
        if (part >= busyPart) return false;
        busyPart = part;
        busyQuietSince = Now;
        busyNextAt = Now + SettleAfterMs;
        return true;
    }

    /// <summary>The player says how many scenes it has missed so far (worker). Counted for Tab; whether it was a lag is judged
    /// only by <see cref="Missed"/> and <see cref="Judge"/>, so the scenes missed while a file opens or goes to a place are not one.</summary>
    void Dropped(long count) {
        if (count < 0) return;
        long before = dropsSeen;
        dropsSeen = count;
        // (Fewer than before: it began again from 0, and all it says now is new.)
        missedTotal += before < 0 ? 0 : count >= before ? count - before : count;
        if (before < 0 || count <= before) return;
        Missed(count - before);
    }

    /// <summary>The decoder says how many scenes it has left out so far because it was late (worker).</summary>
    void DecoderDropped(long count) {
        if (count < 0) return;
        long before = decoderSeen;
        decoderSeen = count;
        missedTotal += before < 0 ? 0 : count >= before ? count - before : count;
        if (before < 0 || count <= before) return;
        Missed(count - before);
    }

    static long lastDropNotifyTick;
    /// <summary>Raised (throttled to 500 ms) whenever an actively playing video drops frames, so background encoding can AIMD-cut immediately.</summary>
    public static event Action? AnyFrameDropped;

    void Missed(long more) {
        // Only while it plays on by itself: not while it starts, goes to a place, waits for its drive, or is measured.
        if (paused || isImage || !firstScene || Seeking || stallSince > 0 || measuring != null) return;
        dropRun += more;
        if (dropRunAt <= 0) { dropRunAt = Now; dropRunPosition = positionMs; }
        long tick = Environment.TickCount64;
        long prev = Volatile.Read(ref lastDropNotifyTick);
        if (tick - prev >= 500 && Interlocked.CompareExchange(ref lastDropNotifyTick, tick, prev) == prev)
            AnyFrameDropped?.Invoke();
    }

    /// <summary>Called from Idle. Returns when to look again (0: not before something happens).</summary>
    double BusyTick(double now) {
        double lagDue = 0;
        if (lastLagAt > 0) {
            if (now >= lastLagAt + LagFixHoldMs) { lastLagAt = 0; dirty = true; }
            else lagDue = lastLagAt + LagFixHoldMs;
        }
        double Earliest(double a, double b) => a <= 0 ? b : b <= 0 ? a : Math.Min(a, b);
        if (measuring != null || !loaded || failed || isImage || cover != null) { dropRunAt = 0; dropRun = 0; return lagDue; }
        if (dropRunAt > 0) {
            if (now < dropRunAt + JudgeAfterMs) return Earliest(lagDue, dropRunAt + JudgeAfterMs);
            long missed = dropRun;
            double began = dropRunAt;
            dropRunAt = 0;
            dropRun = 0;
            Judge(missed, began);
        }
        // Once a second while it plays (also at its full size): what the card took for each scene goes into the estimate;
        // while it is smaller, rule 4 as before; and a scene expected to take most of its time makes it lighter before scenes
        // are missed.
        if (paused || Seeking || !firstScene || !Motion || !AskDrawOn) return lagDue;
        // (A file or a size just begun: its first scenes are not counted.)
        if (busyNextAt <= 0) busyNextAt = now + SettleAfterMs;
        if (now < busyNextAt) return Earliest(lagDue, busyNextAt);
        busyNextAt = now + 1000;
        double part = drawPlan.Part;
        AskScenes(scenes => Drawn(scenes, part));
        return Earliest(lagDue, busyNextAt);
    }

    /// <summary>What the card took for each scene of about the last second, drawn at <paramref name="part"/> (worker).</summary>
    void Drawn(double[] scenes, double part) {
        // (Drawn at another size meanwhile: what was measured is not of this one.)
        if (scenes.Length == 0 || part != drawPlan.Part || measuring != null) return;
        foreach (double ms in scenes) sceneTimes.Add(ms);
        DrawJitter.Keep(sceneTimes);
        if (!BusyOn || isImage || cover != null) return;
        // Rule 4 with the mean of the last 0.8 seconds, as before.
        int recent = Math.Max(4, (int)(SceneMs > 0 ? 800 / SceneMs : 24));
        double mean = scenes.Skip(Math.Max(0, scenes.Length - recent)).Average();
        if (busyPart < 1 && Ease(mean, part, missed: false)) return;
        EaseEarly(sceneTimes.JumpMs, part);
    }

    // The part of a scene's time a scene may be expected to take before it is drawn lighter (0.8 at first).
    double AheadShare => Math.Clamp(host.Settings().Get(AppSettings.EaseAhead), 50, 100) / 100.0;

    /// <summary>: the waiting line's formula (M/M/1) says a scene waits about ρ ÷ (1 − ρ) times its drawing when the card
    /// is busy ρ of the time: 1 at 0.5, 4 at 0.8, 9 at 0.9. So once a scene is expected to take more than that part of its
    /// time (SRTT + 4·RTTVAR of each scene's time, as RFC 6298 puts a round trip), it is drawn a step lighter before
    /// scenes are missed: to where the expected time is ¾ of a scene's (rule 4 with it), at least a step and at most one
    /// cut (×0.71) smaller. The cut after scenes were missed (rule 5) stays as it is, after this.</summary>
    void EaseEarly(double expectMs, double part) {
        if (expectMs <= 0 || SceneMs <= 0 || part != drawPlan.Part || expectMs <= SceneMs * AheadShare) return;
        busyQuietSince = Now;
        // (Snapped, anything over 0.96 is 1 again, and a change under a step is not made.)
        double step = part >= 1 ? 0.96 : part - DrawPower.Step - 0.01;
        double next = Math.Max(part * DrawPower.Cut, Math.Min(step, DrawPower.Fits(part, expectMs, SceneMs)));
        SetBusyPart(DrawPower.Snap(Math.Max(BusyFloor, next)));
    }

    /// <summary>Would a scene drawn at <paramref name="bigger"/> be expected to take more than the part of its time that makes it lighter
    /// (the work goes as the square of the size)? Then rule 4 does not raise it there, so it does not go up and come down again.</summary>
    bool TooSlowAt(double bigger, double part) {
        double expect = sceneTimes.JumpMs;
        return expect > 0 && SceneMs > 0 && part > 0 && expect * (bigger / part) * (bigger / part) > SceneMs * AheadShare;
    }

    /// <summary>A moment after scenes began to be missed: what the card took then says whether it was the drawing (then it is drawn
    /// lighter) or the decoding, and that is kept as why it stuttered. One scene missed now and then is not counted. A run that
    /// <paramref name="began"/> within SettleAfterMs of the player's restart (the file opening, a move to a place) is kept as a
    /// reason but is not a lag: the small window does not come up for it.</summary>
    void Judge(long missed, double began) {
        if (missed < MissedForCut) return;
        double part = drawPlan.Part, at = dropRunPosition, seconds = SceneMs > 0 ? missed * SceneMs / 1000 : 0, now = Now;
        // (Right after the player waited for the drive: that wait is the reason, said already.)
        bool afterWait = stallSince > 0 || stallEndedAt > 0 && now - stallEndedAt < 2000;
        bool settled = began - restartedAt >= SettleAfterMs;
        long mine = serial;
        bool soft = false;
        session.Get("hwdec-current", value => { if (mine == serial) soft = value is "no" or ""; });
        AskDrawing(1, drawMs => {
            bool slow = drawMs > 0 && SceneMs > 0 && drawMs >= SceneMs * SlowShare;
            var why = drawMs <= 0 || SceneMs <= 0 ? StutterWhy.Either : slow ? StutterWhy.Draw : soft ? StutterWhy.DecodeSoft : StutterWhy.Decode;
            if (!afterWait) Stuttered(new Stutter(at, seconds, why, slow ? HeavyNow() : ""), lag: settled);
            // (A 4K video lowers one step of what shows least. The size is lowered here as before when that is the step.)
            if (!afterWait && FourKStutter(why)) return;
            if (slow && BusyOn) Ease(drawMs, part, missed: true);
        });
    }

    // ----- why it stuttered -----
    // ① Nothing is measured while the video plays well: only when the player missed scenes (above, a second after) or waited for the
    // drive (paused-for-cache, ViewerEngine.ReadAhead). ② The reason is one of three: reading (the drive was late), decoding (the video
    // is heavy), drawing (adjustments, the turn, a big screen); a decoding or drawing the card's times can't tell apart is said as both.
    // ③ Never said for sure ("~인 것 같아요"), and no other program is named. ④ Never put up by itself: only in Tab's file information
    // and in the controls window. ⑤ Beside it, one thing that may help, chosen from what is set now (StutterHelp). ⑥ It has no file's
    // name or place in it; it goes to the makers only in [잘 안 되는 것 알리기] from the large view, with the window's state, which the
    // box shows before anything is sent and which the person can leave out.

    enum StutterWhy { Read, Decode, DecodeSoft, Draw, Either }
    readonly record struct Stutter(double AtMs, double Seconds, StutterWhy Why, string Heavy);

    readonly List<Stutter> stutters = new();
    int stutterCount;
    double stallEndedAt;

    /// <summary>The player played on after waiting <paramref name="seconds"/> for the drive (worker).</summary>
    void StallEnded(double seconds, double atMs) {
        double now = Now;
        stallEndedAt = now;
        // (Not the first wait of a file opening, nor a wait too short to be seen.)
        if (!firstScene || isImage || seconds < 0.1 || measuring != null) return;
        // A wait that began while going to a place, or within SettleAfterMs of the player's restart there, is the move's: kept as
        // a reason, not a lag.
        bool lag = !Seeking && now - seconds * 1000 - restartedAt >= SettleAfterMs;
        Stuttered(new Stutter(atMs, seconds, StutterWhy.Read, ""), lag);
    }

    /// <summary>A stutter, kept as a reason for Tab and the controls window; <paramref name="lag"/>: also one the small window
    /// comes up for (<see cref="LagHintShown"/>).</summary>
    void Stuttered(Stutter stutter, bool lag) {
        stutters.Add(stutter);
        if (stutters.Count > 20) stutters.RemoveAt(0);
        stutterCount++;
        if (lag) lastLagAt = Now;
        if (infoOn) BuildInfo();
        dirty = true;
        Publish();
    }

    /// <summary>What makes the drawing heavy now, in words ("보정, 큰 영상"; empty: nothing in particular).</summary>
    string HeavyNow() {
        var heavy = new List<string>();
        if (!FullAdjust.IsIdentity || Spots.Shows) heavy.Add(ViewerTexts.HeavyLook.Now);
        if (Placement().Turned) heavy.Add(ViewerTexts.HeavyTurn.Now);
        if ((double)texWidth * texHeight >= 3840.0 * 2160 * 0.9) heavy.Add(ViewerTexts.HeavyVideo.Now);
        var shown = View.Picture;
        if (shown.Width * shown.Height >= 2560.0 * 1440) heavy.Add(ViewerTexts.HeavyScreen.Now);
        return string.Join(", ", heavy);
    }

    /// <summary>The last stutter in plain words: where and how long, why it seems to have been, and how many there were.</summary>
    string StutterWords() {
        if (stutters.Count == 0) return "";
        var last = stutters[^1];
        string at = TimeText.Length(last.AtMs);
        string when = last.Seconds >= 0.05 ? ViewerTexts.StutterAt.Format(at, last.Seconds.ToString("0.0", Inv)) : ViewerTexts.StutterAtOnly.Format(at);
        string why = last.Why switch {
            StutterWhy.Read => ViewerTexts.StutterRead.Now,
            StutterWhy.Decode => ViewerTexts.StutterDecode.Now,
            StutterWhy.DecodeSoft => ViewerTexts.StutterDecodeSoft.Now,
            StutterWhy.Draw => last.Heavy.Length > 0 ? ViewerTexts.StutterDrawWith.Format(last.Heavy) : ViewerTexts.StutterDraw.Now,
            _ => ViewerTexts.StutterEither.Now,
        };
        return when + (stutterCount > 1 ? " · " + ViewerTexts.StutterTimes.Format(stutterCount) : "") + " · " + why;
    }

    /// <summary>⑤ One thing that may help with the last stutter, chosen from what is set now: a setting that would help and is off
    /// comes first, never one that is on already; then what the person can do. Empty: nothing to say.</summary>
    string StutterHelp() {
        if (stutters.Count == 0) return "";
        var settings = host.Settings();
        bool first = settings.Get(AppSettings.VideoFirst);
        var shown = View.Picture;
        double drawn = shown.Width * shown.Height;
        // ("Draw big videos the light way" does something only for a video shown smaller than it is stored.)
        bool light = !settings.Get(AppSettings.LightDrawing) && drawn > 0 && drawn < (double)texWidth * texHeight * 0.95;
        var why = stutters[^1].Why;
        if (why == StutterWhy.Read) return (first ? ViewerTexts.HelpOtherWork : ViewerTexts.HelpVideoFirst).Now;
        if (why is StutterWhy.Decode or StutterWhy.DecodeSoft) {
            // (A 4K video: "Reduce lag for 4K videos" and what it does past the drawing come first,.)
            if (Drawing.FourKClass(texWidth, texHeight) && coverShown == null) {
                if (!settings.Get(AppSettings.LightDrawing)) return ViewerTexts.HelpLight.Now;
                if (settings.Get(AppSettings.PlayFps) == AppSettings.FourKNone) return ViewerTexts.HelpFps.Now;
                if (settings.Get(AppSettings.PlayFps) == AppSettings.FourKAuto && fpsCap > 0 && fpsCap <= FpsLeast + 0.5 && FpsLeast > AppSettings.PlayFpsLeast.Min)
                    return ViewerTexts.HelpFpsLeast.Now;
                if (settings.Get(AppSettings.PlayCopy) == AppSettings.FourKNone) return ViewerTexts.HelpCopy.Now;
            }
            return (first ? ViewerTexts.HelpClose : ViewerTexts.HelpVideoFirst).Now;
        }
        if (!BusyOn) return ViewerTexts.StutterDrawEase.Now;
        if (light) return ViewerTexts.HelpLight.Now;
        if (why == StutterWhy.Either) return (first ? ViewerTexts.HelpClose : ViewerTexts.HelpVideoFirst).Now;
        // (Drawn as small as it may be already: only a smaller "smallest" makes it lighter still.)
        if (busyPart <= BusyFloor + 0.005 && settings.Get(AppSettings.EaseFloor) > AppSettings.EaseFloor.Min) return ViewerTexts.HelpFloor.Now;
        if (DrawPower.Last == null) return ViewerTexts.HelpMeasure.Now;
        if (!FullAdjust.IsIdentity || Spots.Shows) return ViewerTexts.HelpLook.Now;
        if (Placement().Turned) return ViewerTexts.HelpTurn.Now;
        if (drawn >= 2560.0 * 1440) return ViewerTexts.HelpWindow.Now;
        return "";
    }

    /// <summary>Rules 4 and 5 with what the card took for a scene drawn at <paramref name="part"/>. True when it set a size.</summary>
    bool Ease(double drawMs, double part, bool missed) {
        // (Drawn at another size meanwhile: what was measured is not of this one.)
        if (!BusyOn || measuring != null || isImage || cover != null || part != drawPlan.Part || drawMs <= 0 || SceneMs <= 0) return false;
        double now = Now, fits = DrawPower.Fits(part, drawMs, SceneMs), next;
        if (missed) { next = Math.Min(part * DrawPower.Cut, fits); busyQuietSince = now; }
        else if (fits < part - DrawPower.Step) { next = fits; busyQuietSince = now; }
        else if (now - busyQuietSince >= DrawPower.QuietSecs * 1000 && fits >= busyPart + DrawPower.Rise && !TooSlowAt(busyPart + DrawPower.Rise, part)) next = busyPart + DrawPower.Rise;
        else return false;
        SetBusyPart(DrawPower.Snap(Math.Max(BusyFloor, next)));
        return true;
    }

    void SetBusyPart(double part) {
        if (part == busyPart || (part < 1 && Math.Abs(part - busyPart) < DrawPower.Step)) return;
        busyPart = part;
        // (The new size is drawn a moment before what it takes is asked; what was learned of the old size is not of this one.)
        busyNextAt = Now + SettleAfterMs;
        sceneTimes.Clear();
        if (loaded && !failed) ApplyShaders(lookChanged: false);
        if (infoOn) { BuildInfo(); dirty = true; }
    }

    // ----- what the graphics card took -----

    double displayFps;

    /// <summary>The time one scene of the video has on the screen: the scene's own, or the screen's when the screen is slower.</summary>
    double SceneMs => SceneBudgetMs(frameMs, speed, displayFps, vfNow.Length > 0 ? vfCap * speed : 0);

    // The FPS filter uses the source clock. The display refreshes on the wall clock.
    internal static double SceneBudgetMs(double sourceMs, double rate, double hz, double limitFps) =>
        sourceMs <= 0 ? 0 : Math.Max(sourceMs / rate, Math.Max(limitFps > 0 ? 1000 / limitFps : 0, hz > 1 ? 1000 / hz : 0));

    /// <summary>Asks the player what its graphics work took for one new scene over the last <paramref name="seconds"/> (milliseconds;
    /// -1: the player cannot tell). Asking makes the player's own thread wait for its drawing thread once, so it is asked only when it is
    /// needed: while measuring, once a second while drawing lighter, and once after scenes were missed.</summary>
    void AskDrawing(double seconds, Action<double> then) {
        long mine = serial;
        session.Get("display-fps", value => { if (value is double hz && hz > 1) displayFps = hz; });
        session.Get("vo-passes", value => {
            if (mine != serial) return;
            double perSecond = SceneMs > 0 ? 1000 / SceneMs : 30;
            then(DrawMsOf(value, Math.Max(4, (int)(perSecond * seconds))));
        });
    }

    /// <summary>What the card took for each of the last scenes, oldest first (worker): the passes of one scene added.</summary>
    void AskScenes(Action<double[]> then) {
        long mine = serial;
        session.Get("display-fps", value => { if (value is double hz && hz > 1) displayFps = hz; });
        session.Get("vo-passes", value => {
            if (mine != serial) return;
            double perSecond = SceneMs > 0 ? 1000 / SceneMs : 30;
            then(SceneTimesOf(value, Math.Max(4, (int)Math.Ceiling(perSecond))));
        });
    }

    /// <summary>mpv's vo-passes, scene by scene: the last <paramref name="recent"/> samples of each pass (nanoseconds, oldest first) added
    /// up, in milliseconds.</summary>
    static double[] SceneTimesOf(object? value, int recent) {
        if (value is not Dictionary<string, object?> all || all.GetValueOrDefault("fresh") is not List<object?> passes) return [];
        var lists = new List<List<object?>>();
        foreach (var pass in passes.OfType<Dictionary<string, object?>>())
            if (pass.GetValueOrDefault("samples") is List<object?> samples && samples.Count > 0) lists.Add(samples);
        if (lists.Count == 0) return [];
        int n = Math.Min(recent, lists.Min(l => l.Count));
        var times = new double[n];
        foreach (var list in lists)
            for (int i = 0; i < n; i++) if (list[list.Count - n + i] is long ns) times[i] += ns / 1e6;
        return times.Where(t => t > 0).ToArray();
    }

    /// <summary>mpv's vo-passes: for each pass of a new scene, the times it took (nanoseconds, oldest first). The last
    /// <paramref name="recent"/> of each are averaged and the passes added.</summary>
    static double DrawMsOf(object? value, int recent) {
        if (value is not Dictionary<string, object?> all || all.GetValueOrDefault("fresh") is not List<object?> passes) return -1;
        double sum = 0;
        bool any = false;
        foreach (var pass in passes.OfType<Dictionary<string, object?>>()) {
            if (pass.GetValueOrDefault("samples") is List<object?> samples && samples.Count > 0) {
                double total = 0;
                int n = 0;
                for (int i = Math.Max(0, samples.Count - recent); i < samples.Count; i++)
                    if (samples[i] is long ns) { total += ns; n++; }
                if (n > 0) { sum += total / n; any = true; continue; }
            }
            if (pass.GetValueOrDefault("avg") is long avg) { sum += avg; any = true; }
        }
        return any && sum > 0 ? sum / 1e6 : -1;
    }
}
