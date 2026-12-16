using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// What "Reduce lag for 4K videos" does past the drawing, for a 4K video (Drawing.FourKClass, of what the player
// decodes) while it is on.
//
// When it stutters (Judge: a moment after scenes were missed, with the reason), it lowers what shows least first, a step at a time,
// and never past the person's numbers:
//   drawing late: the fine making-smaller becomes the plain one (DrawScaler 알아서), then the size (EaseWhenBusy, as before, down to
//     EaseFloor), then the scenes a second;
//   decoding late: the decoder leaves out the scenes it is late for (mpv's framedrop=decoder+vo), then the scenes a second.
// The scenes a second go down evenly (PlaySteps: 40 of 60, 30, 20 …, never below PlayFpsLeast) through the player's own filter
// (lavfi's fps, labelled @gjfps), and up again a step after FpsQuietMs without a stutter; up and stuttering again within FpsTryMs, it
// stays under that for the rest of the file. With the graphics card decoding, the filter must take its pictures as they are: if the
// player had to bring them back to the processor for it (or dropped the filter), it is taken off and not used again while the program
// runs.
// A video the graphics card can't decode (the processor does, hwdec-current "no") is also remembered to have its decoder leave out the
// scenes no other scene is made from (vd-lavc-skipframe=nonref): that is given to the decoder when the file opens, so from its next time.
// ② What helped is kept for the file and for its kind (PlayKinds), and the next one starts with it. ① A file that stuttered is told to
// the window (host.Struggled), which has a copy made behind; a copy that is there plays instead of the original (host.CopyOf), as long
// as the original has not changed. ③ Minimized, it is drawn once a second (the sound goes on). ④ With two playing, the one clicked
// last asks the other to go lower first.
public sealed partial class ViewerEngine {
    // 30 seconds without a stutter before a step up; a stutter within 10 seconds of a step up keeps it below that. The filter is looked
    // at 3 seconds after it is put on, while it plays. (Chosen for the program, not measured.)
    const double FpsQuietMs = 30000, FpsTryMs = 10000, HiddenFps = 1, FilterCheckMs = 3000;
    const string FpsLabel = "gjfps";

    string FpsWay => host.Settings().Get(AppSettings.PlayFps);
    double FpsLeast => host.Settings().Get(AppSettings.PlayFpsLeast);
    bool RestOn => host.Settings().Get(AppSettings.RestOthers) == AppSettings.FourKAuto;
    bool KindsOn => host.Settings().Get(AppSettings.PlayKinds) == AppSettings.FourKAuto;
    bool CopiesOn => host.Settings().Get(AppSettings.PlayCopy) == AppSettings.FourKAuto;
    bool TwoOn => host.Settings().Get(AppSettings.TwoVideos) == AppSettings.FourKAuto;

    // The size of what the player decodes, upright (pixelWidth and pixelHeight are the original's, also while a copy plays).
    long texWidth, texHeight;
    // A 4K video, with "Reduce lag for 4K videos" on: known once its size, its scenes a second and its format are.
    bool fourK, fourKKnown;
    // The scenes a second it is held to (0: all), what it may not be raised past in this file (0: nothing), and when.
    double fpsCap, fpsCeiling, fpsQuietSince, fpsRaisedAt;
    bool lateDrop, skipNonref, scalerEased, stutteredHere, stutteredSoft, struggledTold;
    string vfNow = "", fourKPath = "";
    double vfCheckAt, vfCap;
    static volatile bool fpsFilterBad;
    // The copy playing in the original's place (null: the original plays).
    PlayCopy? copyNow;
    bool hiddenNow;

    // ④ Active playing video windows (expanded from 4K-only to all playing windows) and click order.
    const long GpuClickDebounceMs = 500;
    const double GpuHiddenWeight = 0.05;
    static readonly Lock fourKGate = new();
    static readonly List<ViewerEngine> activePlaying = new();
    static long clicks;
    static long lastClickSwitchTick;
    long clickedAt;
    volatile bool canLower;
    double gpuBurden;
    bool gpuMuted, gpuHidden, gpuFourK;
    long lastGpuAllocClick;

    /// <summary>True while any viewer window is actively playing a video (used by adaptive thumbnail RAM limit).</summary>
    public static bool IsAnyVideoPlaying { get { lock (fourKGate) return activePlaying.Count > 0; } }

    /// <summary>The window was clicked (or came to the front): with multiple videos, this one gets priority (any thread).</summary>
    public void Clicked() {
        clickedAt = Interlocked.Increment(ref clicks);
        Interlocked.Exchange(ref lastClickSwitchTick, Environment.TickCount64);
    }

    /// <summary>The window was minimized, or shown again: a 4K video is drawn once a second meanwhile (③; any thread).</summary>
    public void Hidden(bool hidden) => session.Post(() => {
        if (hiddenNow == hidden) return;
        hiddenNow = hidden;
        if (loaded && !failed) ApplyFps();
    });

    /// <summary>③ The program's other work rests while a 4K video plays (the scenes around it are not read ahead, nor the bar's
    /// pictures where the pointer goes).</summary>
    bool RestFor4K => fourK && RestOn;

    /// <summary>How a 4K video is drawn (Drawing.For), from the settings and what was lowered; null for any other video.</summary>
    DrawWay? FourKWay() {
        if (!Drawing.FourKClass(texWidth, texHeight)) return null;
        var settings = host.Settings();
        string scaler = settings.Get(AppSettings.DrawScaler);
        bool plain = scaler == AppSettings.ScalerPlain || scaler == AppSettings.FourKAuto && scalerEased;
        return new DrawWay(settings.Get(AppSettings.DrawSize), settings.Get(AppSettings.DrawSizePercent) / 100.0, plain);
    }

    /// <summary>The player is closing: what the file needed is kept, and it plays no more (worker).</summary>
    void FourKClosing() {
        FourKLeave();
        lock (fourKGate) activePlaying.Remove(this);
    }

    /// <summary>A new file is about to be opened: what was done for the last one is kept (②) and undone.</summary>
    void FourKLoad() {
        FourKLeave();
        fourKPath = "";
        vfCheckAt = 0;
        if (lateDrop) { lateDrop = false; session.Set("framedrop", "vo"); }
        if (vfNow.Length > 0) { vfNow = ""; session.Command("vf", "remove", "@" + FpsLabel); }
        if (skipNonref) { skipNonref = false; session.Set("vd-lavc-skipframe", "default"); }
        fourK = fourKKnown = false;
        fpsCap = fpsCeiling = fpsQuietSince = fpsRaisedAt = 0;
        scalerEased = stutteredHere = stutteredSoft = struggledTold = false;
        copyNow = null;
        texWidth = texHeight = 0;
        canLower = false;
        gpuBurden = 0;
        gpuFourK = false;
        lock (fourKGate) activePlaying.Remove(this);
    }

    /// <summary>Opens a video: from its copy when there is one that still matches the original (read on the original's drive line,
    /// as opening it would), else the original, with what the file needed last time given to its decoder.</summary>
    void BeginVideo(ViewerItem item, string options, long mine) {
        var copy = item.Kind == MediaKind.Video && host.Settings().Get(AppSettings.LightDrawing) && CopiesOn ? host.CopyOf(item.Path) : null;
        if (copy == null) { BeginOriginal(item, options, mine); return; }
        host.OnDisk(item.Path, () => {
            bool same = copy.Matches();
            session.Post(() => {
                if (mine != serial) return;
                if (!same) { host.CopyUsed(item.Path, false); BeginOriginal(item, options, mine); return; }
                copyNow = copy;
                host.CopyUsed(item.Path, true);
                Begin(host.CopyFile(copy), options, mine);
            });
        });
    }

    void BeginOriginal(ViewerItem item, string options, long mine) {
        if (item.Kind == MediaKind.Video && host.Settings().Get(AppSettings.LightDrawing) && KindsOn && FpsWay == AppSettings.FourKAuto && PlayKinds.OfFile(item.Path) is { Skip: true }) {
            skipNonref = true;
            session.Set("vd-lavc-skipframe", "nonref");
        }
        Begin(item.Path, options, mine);
    }

    /// <summary>Once the size, the scenes a second and the format are known: a 4K video starts with what helped its file or its kind
    /// last time (②), and with the person's fixed numbers.</summary>
    void FourKStart() {
        if (fourKKnown || isImage || texWidth <= 0 || frameMs <= 0 || videoCodec.Length == 0 || cover != null || measuring != null || moving != null || heldGif != null) return;
        fourKKnown = true;
        fourK = host.Settings().Get(AppSettings.LightDrawing) && Drawing.FourKClass(texWidth, texHeight) && coverShown == null && madeShown == null;
        if (!fourK || index >= items.Count) return;
        fourKPath = items[index].Path;
        double fps = speed * 1000 / frameMs;
        var help = KindsOn ? PlayKinds.OfFile(fourKPath) ?? PlayKinds.Of(KindNow) : null;
        bool changed = false;
        if (FpsWay == AppSettings.FourKFixed) { if (fps > FpsLeast) { fpsCap = FpsLeast; changed = true; } }
        else if (FpsWay == AppSettings.FourKAuto && help is { Fps: > 0 } && Math.Max(help.Fps, FpsLeast) < fps - 0.5) { fpsCap = Math.Max(help.Fps, FpsLeast); changed = true; }
        if (FpsWay == AppSettings.FourKAuto && help is { Late: true }) SetLate(true);
        if (help is { Stuttered: true }) {
            if (host.Settings().Get(AppSettings.DrawScaler) == AppSettings.FourKAuto) { scalerEased = true; changed = true; }
            TellStruggled();
        }
        if (help is { Part: < 1 } && BusyOn && help.Part < busyPart) { busyPart = DrawPower.Snap(Math.Max(BusyFloor, help.Part)); busyQuietSince = Now; changed = true; }
        fpsQuietSince = Now;
        // (The filter may be put on before the file has opened: the player uses it once the video starts.)
        if (changed) { ApplyFps(); if (loaded && !failed) ApplyShaders(lookChanged: false); }
    }

    PlayKind KindNow => new((int)texWidth, (int)texHeight, frameMs > 0 ? (int)Math.Round(1000 / frameMs) : 0, videoCodec);

    /// <summary>The file is left: what it needed is kept for it and for its kind (②). Played well at full: forgotten.</summary>
    void FourKLeave() {
        if (!fourK || !KindsOn || fourKPath.Length == 0 || texWidth <= 0 || frameMs <= 0) return;
        double fps = frameMs > 0 ? 1000 / frameMs : 0;
        bool auto = FpsWay == AppSettings.FourKAuto;
        bool skip = auto && (skipNonref || stutteredSoft) && FpsLeast <= fps / 2 + 0.5;
        var help = new PlayHelp(auto && fpsCap > 0 ? fpsCap : 0, skip, auto && lateDrop, busyPart < 1 ? busyPart : 1, stutteredHere);
        // (Leaving out scenes at the decoder can only be done as a file opens: kept for the file, which is opened again as it is.)
        PlayKinds.Learned(KindNow, help with { Skip = false });
        PlayKinds.LearnedFile(fourKPath, help);
    }

    /// <summary>Called from Idle: who plays 4K now (④), and the scenes a second raised again after a while without a stutter.</summary>
    double FourKTick(double now) {
        double check = 0;
        if (vfCheckAt > 0 && now >= vfCheckAt) CheckFilter();
        if (vfCheckAt > 0) check = vfCheckAt;
        double raise = FourKRaise(now);
        return check > 0 && (raise <= 0 || check < raise) ? check : raise;
    }

    double FourKRaise(double now) {
        bool playing = loaded && !failed && !paused && Motion && !isImage && cover == null;
        double burden = playing && texWidth > 0 && SceneMs > 0
            ? DrawPower.Burden(texWidth, texHeight, 1000 / SceneMs, DrawPower.Work(!FullAdjust.IsIdentity || Spots.Shows, Placement().Turned))
            : 0;
        int playingCount;
        lock (fourKGate) {
            gpuBurden = burden;
            gpuMuted = muted;
            gpuHidden = hiddenNow;
            gpuFourK = fourK;
            if (playing) { if (!activePlaying.Contains(this)) activePlaying.Add(this); }
            else activePlaying.Remove(this);
            playingCount = activePlaying.Count;
        }
        bool on = fourK && playing;
        canLower = on && (FpsWay == AppSettings.FourKAuto && !fpsFilterBad && NextFps(lower: true) is not null || BusyOn && busyPart > BusyFloor + 0.005);

        // Multi-window GPU weighted fair water-filling allocation when Capacity is measured.
        double gpuNext = 0;
        if (playing && playingCount >= 2 && TwoOn && BusyOn && measuring == null && DrawPower.Capacity > 0 && burden > 0) {
            long nowTick = Environment.TickCount64;
            long sinceClick = nowTick - Interlocked.Read(ref lastClickSwitchTick);
            if (sinceClick < GpuClickDebounceMs) {
                gpuNext = now + (GpuClickDebounceMs - sinceClick) + 20;
            } else {
                double alloc = AllocatedGpuCapacity();
                double target = DrawPower.TargetPart(alloc, burden, BusyFloor);
                long curClick = Interlocked.Read(ref clicks);
                bool focusChanged = curClick != lastGpuAllocClick;
                if (target < busyPart - DrawPower.Step + 1e-6) {
                    lastGpuAllocClick = curClick;
                    SetBusyPart(target);
                } else if (target > busyPart + DrawPower.Step - 1e-6 && (focusChanged || now - busyQuietSince >= DrawPower.QuietSecs * 1000)) {
                    lastGpuAllocClick = curClick;
                    SetBusyPart(target);
                }
            }
        }

        if (!on) { if (paused) fpsQuietSince = now; return gpuNext; }
        if (fpsCap <= 0 || FpsWay != AppSettings.FourKAuto) return gpuNext;
        if (now < fpsQuietSince + FpsQuietMs) return gpuNext > 0 ? Math.Min(gpuNext, fpsQuietSince + FpsQuietMs) : fpsQuietSince + FpsQuietMs;
        fpsQuietSince = now;
        if (NextFps(lower: false) is { } up && (fpsCeiling <= 0 || up <= fpsCeiling + 0.5)) {
            fpsRaisedAt = now;
            SetFps(up >= speed * 1000 / frameMs - 0.5 ? 0 : up);
        }
        double nextFps = now + FpsQuietMs;
        return gpuNext > 0 ? Math.Min(gpuNext, nextFps) : nextFps;
    }

    /// <summary>Water-filling GPU capacity allocated to this window across all active playing windows.</summary>
    double AllocatedGpuCapacity() {
        double totalCap = DrawPower.Capacity * DrawPower.Room;
        if (totalCap <= 0) return 0;
        var mp = MathParams.Current;
        (double Burden, double Weight)[] demands;
        int myIndex = -1;
        lock (fourKGate) {
            int n = activePlaying.Count;
            if (n == 0) return totalCap;
            long maxClick = long.MinValue;
            for (int i = 0; i < n; i++) if (activePlaying[i].clickedAt > maxClick) maxClick = activePlaying[i].clickedAt;
            demands = new (double, double)[n];
            for (int i = 0; i < n; i++) {
                var e = activePlaying[i];
                if (ReferenceEquals(e, this)) myIndex = i;
                double w = e.gpuHidden
                    ? GpuHiddenWeight
                    : (e.clickedAt == maxClick ? mp.GpuFocusWeight : 1.0) * (!e.gpuMuted ? mp.GpuAudioBoost : 1.0);
                demands[i] = (e.gpuBurden, w);
            }
        }
        if (myIndex < 0) return totalCap;
        var alloc = DrawPower.AllocateWaterFill(totalCap, demands);
        return alloc[myIndex];
    }

    /// <summary>The next step of the scenes a second, down or up (null: none). Up from the last step is all of them.</summary>
    double? NextFps(bool lower) {
        if (frameMs <= 0) return null;
        double fps = speed * 1000 / frameMs, now = fpsCap > 0 ? fpsCap : fps;
        var steps = PlaySteps.For(fps, FpsLeast);
        if (lower) { foreach (double s in steps) if (s < now - 0.5) return s; return null; }
        for (int i = steps.Count - 1; i >= 0; i--) if (steps[i] > now + 0.5) return steps[i];
        return null;
    }

    /// <summary>A 4K video stuttered (Judge, worker): one step of what shows least is lowered. False: nothing here was lowered (the
    /// size is lowered the usual way, by Ease, if it may be).</summary>
    bool FourKStutter(StutterWhy why) {
        if (!fourK || why == StutterWhy.Read || measuring != null) return false;
        stutteredHere = true;
        if (why == StutterWhy.DecodeSoft) stutteredSoft = true;
        fpsQuietSince = Now;
        TellStruggled();
        if (TwoOn && LowerAnother()) return true;
        bool decode = why is StutterWhy.Decode or StutterWhy.DecodeSoft;
        // (Why it was isn't known: the making-smaller first, then the scenes a second.)
        if (!decode && host.Settings().Get(AppSettings.DrawScaler) == AppSettings.FourKAuto && !scalerEased) {
            scalerEased = true;
            if (loaded && !failed) ApplyShaders(lookChanged: false);
            return true;
        }
        if (FpsWay != AppSettings.FourKAuto) return false;
        if (decode && !lateDrop) { SetLate(true); return true; }
        // (Drawing late and the size may still go down: that first, as before.)
        if (why == StutterWhy.Draw && BusyOn && busyPart > BusyFloor + 0.005) return false;
        return FpsDown();
    }

    bool FpsDown() {
        if (FpsWay != AppSettings.FourKAuto || fpsFilterBad || NextFps(lower: true) is not { } down) return false;
        // (Raised a moment ago and stuttered again: it stays under that.)
        if (fpsRaisedAt > 0 && Now - fpsRaisedAt < FpsTryMs) fpsCeiling = down;
        SetFps(down);
        return true;
    }

    // ④ Reactive fallback (used when DrawPower.Capacity == 0 / unmeasured, or when water-filling isn't active):
    // the one clicked last asks another 4K video that can still go lower, clicked before it, to go lower first.
    bool LowerAnother() {
        ViewerEngine? other;
        lock (fourKGate) other = activePlaying.Where(e => e != this && e.gpuFourK && e.canLower && e.clickedAt < clickedAt).OrderBy(e => e.clickedAt).FirstOrDefault();
        if (other == null) return false;
        other.session.Post(other.LowerForOther);
        return true;
    }

    void LowerForOther() {
        if (!fourK || !loaded || failed) return;
        fpsQuietSince = Now;
        if (FpsDown()) return;
        if (BusyOn && busyPart > BusyFloor + 0.005) SetBusyPart(DrawPower.Snap(Math.Max(BusyFloor, busyPart * DrawPower.Cut)));
    }

    void SetLate(bool on) {
        if (lateDrop == on) return;
        lateDrop = on;
        session.Set("framedrop", on ? "decoder+vo" : "vo");
    }

    /// <summary>What the player's framedrop is when nothing else asks for another.</summary>
    string FramedropNow => lateDrop ? "decoder+vo" : "vo";

    void SetFps(double cap) {
        fpsCap = cap;
        // (A scene has another time now: what was learned of the drawing is not of this.)
        sceneTimes.Clear();
        busyNextAt = Now + SettleAfterMs;
        if (loaded && !failed) ApplyFps();
        if (infoOn) { BuildInfo(); dirty = true; }
    }

    void RateChanged() {
        sceneTimes.Clear();
        busyNextAt = Now + SettleAfterMs;
        if (!fourK || frameMs <= 0) return;
        fpsCeiling = fpsRaisedAt = 0;
        fpsQuietSince = Now;
        double actual = speed * 1000 / frameMs;
        if (FpsWay == AppSettings.FourKFixed) fpsCap = actual > FpsLeast ? FpsLeast : 0;
        else if (fpsCap >= actual) fpsCap = 0;
        if (loaded && !failed) ApplyFps();
    }

    /// <summary>The player's filter for the scenes a second: what is set, once a second while the window is minimized (③), or none.</summary>
    void ApplyFps() {
        double limit = fourK && hiddenNow && RestOn ? HiddenFps : fpsFilterBad ? 0 : fpsCap;
        // The filter drops source frames before speed is applied.
        double cap = limit / speed;
        string want = cap > 0 ? "@" + FpsLabel + ":lavfi-fps=fps=" + cap.ToString("0.###", Inv) : "";
        if (want == vfNow) return;
        if (vfNow.Length > 0) session.Command("vf", "remove", "@" + FpsLabel);
        vfNow = want;
        vfCap = cap;
        if (want.Length == 0) return;
        long mine = serial;
        session.Command((error, _) => { if (error < 0 && mine == serial && vfNow == want) FilterFailed(); }, "vf", "add", want);
        vfCheckAt = Now + FilterCheckMs;
    }

    /// <summary>A moment after the filter was put on, while the video plays (FourKTick): the scenes that come out of the filters must
    /// be about as many as it lets through (a filter the player could not use is left out by it, and all of them come), and the graphics
    /// card's pictures must still reach the screen as they are, not brought back to the processor for it.</summary>
    void CheckFilter() {
        string want = vfNow;
        // (Minimized, at a scene a second, there is too little to count; shown again, the filter is put on anew and looked at then.)
        if (want.Length == 0 || hiddenNow) { vfCheckAt = 0; return; }
        // (Paused or not opened yet: looked at once it plays.)
        if (paused || !loaded || failed || !firstScene) { vfCheckAt = Now + FilterCheckMs; return; }
        vfCheckAt = 0;
        long mine = serial;
        double cap = vfCap;
        session.Get("estimated-vf-fps", rate => {
            if (mine != serial || vfNow != want) return;
            if (rate is double perSecond && perSecond > cap * 1.3 + 1) { FilterFailed(); return; }
            session.Get("video-dec-params", decoded => session.Get("video-params", shown => {
                if (mine != serial || vfNow != want) return;
                static string Hw(object? p) => p is Dictionary<string, object?> map ? map.GetValueOrDefault("hw-pixelformat") as string ?? "" : "";
                if (Hw(decoded).Length > 0 && Hw(shown).Length == 0) FilterFailed();
            }));
        });
    }

    void FilterFailed() {
        if (fpsFilterBad) return;
        fpsFilterBad = true;
        ErrorLog.Note("Large view", "the scenes-a-second filter could not be used: " + vfNow);
        if (vfNow.Length > 0) { session.Command("vf", "remove", "@" + FpsLabel); vfNow = ""; }
    }

    // ① Once a file: a 4K video that stuttered (or whose kind did) is told to the window, which may have a copy made behind.
    void TellStruggled() {
        // (A video stored on its side is not copied: the copy would be stored upright, and what is cut of it is of the original as stored.)
        if (struggledTold || copyNow != null || !CopiesOn || hdr || metaRotate != 0 || coverShown != null || madeShown != null || moving != null || heldGif != null || index >= items.Count) return;
        struggledTold = true;
        var item = items[index];
        host.Struggled?.Invoke(new StruggledVideo(item.Path, (int)pixelWidth, (int)pixelHeight, frameMs > 0 ? 1000 / frameMs : 0, videoCodec, durationMs));
    }

    /// <summary>What Tab says of what is done for this video now (empty: nothing).</summary>
    IEnumerable<string> FourKWords() {
        if (copyNow != null) yield return ViewerTexts.InfoCopy.Format(texWidth + "×" + texHeight);
        if (fpsCap > 0) yield return ViewerTexts.InfoFps.Format(Math.Round(fpsCap).ToString("0", Inv));
        if (fourK && hiddenNow && RestOn) yield return ViewerTexts.InfoHiddenRest.Now;
    }
}

/// <summary>A 4K video stuttered on this computer (①): the original, its upright size, its scenes a second, its format and length.</summary>
public sealed record StruggledVideo(string Path, int Width, int Height, double Fps, string Codec, double DurationMs);
