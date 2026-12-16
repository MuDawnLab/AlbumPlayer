using System.Diagnostics;
using System.Globalization;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// The large view's player and everything that is decided about it, on its own worker thread (design 6 and 7.2):
/// it sends mpv its orders without waiting, keeps what mpv reports, judges the mouse, and draws the bar, the box
/// and the notes inside the video. The window around it only hands over input (keys as command names, mouse
/// messages as numbers) and is told what it must do itself ("open the controls window here", "close").
/// The screen thread never waits for any of this.
/// </summary>
public sealed partial class ViewerEngine : IMpvListener {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static double Now => Clock.Elapsed.TotalMilliseconds;
    // The speed is shared by every large view and kept for the next one (the old app's lastRate).
    static double lastSpeed = 1;

    readonly ViewerHost host;
    readonly MpvSession session;
    readonly AreaModel area = new();
    readonly PartMarks part = new();
    OsdRenderer renderer = new();
    SkiaTextMeasure? measure;
    volatile ViewerStatus status = ViewerStatus.Empty;
    bool started, ended, closing;

    // the files being looked through
    IReadOnlyList<ViewerItem> items = [];
    int index;

    // the file that is on
    long serial, wantEntry = -1, lastStarted = -1;
    bool awaitingStart = true, loaded, failed, firstScene, pictureFirst, soundAsked;
    long preferredAudioId;
    double audioRecoverAt;
    bool audioRecoverTried;
    double positionMs, durationMs;
    bool paused, eof, isImage, hasSound, hasOwnSubtitle, aoOpen;
    long pixelWidth, pixelHeight;
    int metaRotate;
    double uprightAspect;
    string videoCodec = "", audioCodec = "";

    // how it is shown
    ViewPose pose = ViewPose.Plain;
    int turn;
    bool turning;
    double turnQuietAt, turnRestsUntil;
    AdjustValues adjust;
    LightStyle style = LightStyle.Soft;
    int level;   // the brightness level (-100..100); the style is kept apart so it survives level 0
    string shaderList = "", shaderOptions = "";
    // The player fits the picture into the room by itself; not while it is turned (see ViewLayout.ForPlayer).
    bool keepAspect = true;
    // The file that is on is HDR (PQ or HLG): its brightness and colors are worked on as the screen shows them (see Shaders).
    bool hdr;
    (string Curve, string Peak, string Measure) hdrApplied = ("auto", "auto", "auto");

    internal Task<(string? Curve, string? Peak, string? Measure)> HdrForChecks() {
        var done = new TaskCompletionSource<(string?, string?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Post(() => session.Get("tone-mapping", curve =>
            session.Get("target-peak", peak => session.Get("hdr-compute-peak", measure =>
                done.TrySetResult((curve?.ToString(), peak?.ToString(), measure?.ToString()))))));
        return done.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    void ApplyHdr() {
        var settings = host.Settings();
        string curve = hdr ? settings.Get(AppSettings.HdrCurve) : "auto";
        string peak = hdr && settings.Get(AppSettings.HdrTarget) == "manual"
            ? settings.Get(AppSettings.HdrPeak).ToString(CultureInfo.InvariantCulture) : "auto";
        string measure = hdr ? settings.Get(AppSettings.HdrMeasure) : "auto";
        if (hdrApplied.Curve != curve) session.Set("tone-mapping", curve);
        if (hdrApplied.Peak != peak) session.Set("target-peak", peak);
        if (hdrApplied.Measure != measure) session.Set("hdr-compute-peak", measure);
        hdrApplied = (curve, peak, measure);
    }

    string placement = "";
    DrawnArea? enlargedArea;
    ViewPose poseBeforeEnlarge;

    // the window
    SizeD size;
    double scale = 1;
    bool active = true, fullScreen, onTop, lightBar;
    double volume = 100;
    bool muted, clearVoice;
    int clearVoiceLevel = 50;
    double speed = lastSpeed;
    string speaker = "";
    IReadOnlyList<(string Device, string Name)> speakers = [];

    /// <summary>What the window shows of the player; any thread may read it.</summary>
    public ViewerStatus Status => status;
    /// <summary>Raised on the worker when <see cref="Status"/> was swapped. The window posts itself one update.</summary>
    public event Action? StatusChanged;
    /// <summary>Raised on the worker when the window must do something itself.</summary>
    public event Action<ViewerRequest>? Asked;
    /// <summary>Completes when the player is gone and its window may be destroyed.</summary>
    public Task Ended => session.Ended;

    public ViewerEngine(ViewerHost host) {
        this.host = host;
        var options = new List<KeyValuePair<string, string>> {
            // One sound format for every file, so the speaker is not opened again between files (measured at step 3:
            // 500 ms a file on this PC otherwise). What is lost: on a 5.1 system the sound is stereo too.
            new("audio-channels", "stereo"), new("audio-samplerate", "48000"), new("audio-format", "floatp"),
            new("osd-font", Ass.Font), new("sub-font", Ass.Font), new("sub-bold", "yes"),
            new("screenshot-format", "png"), new("screenshot-high-bit-depth", "no"),
        };
        // A sound file with nothing in it goes with every file, so there is always a sound track and the speaker,
        // once open, stays open. Without it the speaker is closed at every photo and moving picture and opened
        // again at the next video, and that video waits for it (measured at step 3: 570-730 ms instead of
        // 40-110 ms for each video that follows a file without sound). (The option is a list of paths with ;
        // between them; a folder with a ; in its name goes without.)
        string quiet = Path.Combine(host.WorkFolder, SilentSound.FileName);
        if (!quiet.Contains(';')) options.Add(new("audio-files", quiet));
        if (host.FontsFolder.Length > 0) { options.Add(new("osd-fonts-dir", host.FontsFolder)); options.Add(new("sub-fonts-dir", host.FontsFolder)); }
        if (host.ShaderCacheFolder.Length > 0) options.Add(new("gpu-shader-cache-dir", host.ShaderCacheFolder));
        session = new MpvSession(new MpvSetup { Window = host.Video.Handle, Name = "large view", Options = options, Before = host.MakeReady }, this);
        area.Changed += () => { dirty = true; };
        // A box starts in the shape of one cell of the grid, kept, or in the one chosen before drawing.
        area.KeptShape = () => chosenShape > 0 ? chosenShape : host.Settings().CellShape;
        area.SetLocked(true, null);
    }

    public void Start() {
        if (started) return;
        started = true;
        session.Start();
    }

    // ----- what the window hands over (any thread; returns at once) -----

    /// <summary>The files to look through and the one to show first.</summary>
    public void Open(IReadOnlyList<ViewerItem> list, int at) => session.Post(() => {
        items = list;
        Load(Math.Clamp(at, 0, Math.Max(0, list.Count - 1)), first: true);
    });

    /// <summary>Another list and its first file, once a changed subtitle has been asked about.</summary>
    /// <param name="goes">It goes there (said on the worker; never when the person stays).</param>
    public void OpenOther(IReadOnlyList<ViewerItem> list, Action? goes = null, double photoSeconds = 0, int startIndex = 0) => session.Post(() => {
        void Go() { slideAt = 0; slideMs = photoSeconds * 1000; items = list; goes?.Invoke(); Load(Math.Clamp(startIndex, 0, list.Count - 1), first: true); }
        if (list.Count > 0 && !AskBeforeLeaving(Go)) Go();
    });

    /// <summary>The list to look through is another one now (the folder has been read): the file on stays on.</summary>
    public void Relist(IReadOnlyList<ViewerItem> list) => session.Post(() => RelistNow(list));

    void RelistNow(IReadOnlyList<ViewerItem> list) {
        if (index >= items.Count) return;
        string path = items[index].Path;
        int at = -1;
        for (int i = 0; i < list.Count; i++) if (PathText.Same(list[i].Path, path)) { at = i; break; }
        if (at < 0) return;
        items = list;
        index = at;
        dirty = true;
        Publish();
    }

    /// <summary>The window is in front or not, full screen or not, above all others or not, the scale of what is drawn
    /// inside the video, and whether the large view's colors are light (the bar under the picture is light
    /// then).</summary>
    public void WindowChanged(bool isActive, bool isFullScreen, bool isOnTop, double drawScale, bool lightColors = false) => session.Post(() => {
        if (!isActive && active) CancelDrags();
        active = isActive;
        lightBar = lightColors;
        // (A window and full screen have the strip under the picture or not, and its height goes with the scale.)
        bool place = fullScreen != isFullScreen;
        if (place || !active) pointerAt = Now;
        fullScreen = isFullScreen;
        onTop = isOnTop;
        if (drawScale > 0 && Math.Abs(drawScale - scale) > 0.0001) { scale = drawScale; area.Scale = spots.Scale = drawScale; place = true; }
        if (place) { ApplyPose(); PlaceSubtitles(); }
        dirty = true;
    });

    /// <summary>The video area changed size: mpv's own window is made to fit (it sometimes misses the last of several changes).</summary>
    public void Resized() => session.Post(() => { host.Video.FitChildren(); fitCheckAt = Now + 120; if (movingLive is { } live) UpdateMovingTextOverlay(live); });

    /// <summary>Pixels at the video's left and right edges covered now by a column floating over it (full screen): the small
    /// picture above the seek bar stays out from under them.</summary>
    public void PreviewCovered(double left, double right) => session.Post(() => {
        if (previewCoverLeft == left && previewCoverRight == right) return;
        previewCoverLeft = left;
        previewCoverRight = right;
        dirty = true;
    });

    /// <summary>A line for the corner (a notice from the folder window while the large view is in front).</summary>
    public void Say(string text, bool stays = false, double seconds = 0) => session.Post(() => { if (stays) SetStatus(text); else Note(text, seconds); });

    /// <summary>A line in the corner with words to click at its end, for as long as a notice with buttons stays (any thread).
    /// <paramref name="run"/> runs on this view's worker.</summary>
    public void Offer(string words, string action, Action run) => session.Post(() => { if (offerOn) Note(words); else ActionLine(words, action, run); });

    /// <summary>Stops the player. <see cref="Ended"/> completes when it is gone; nothing waits for it.</summary>
    public void Close() {
        closing = true;
        session.Shutdown();
    }

    void IMpvListener.Closing() {
        FourKClosing();
        AheadForget();
        HoldForget();
        preview?.Close();
        preview = null;
        moving?.Dispose();
        moving = null;
        heldGif?.Dispose();
        heldGif = null;
    }

    /// <summary>The scene on screen, handed on (design P11). Read on any thread: it is put together from the last status.</summary>
    public SceneNow? Scene() {
        var s = status;
        if (s.Item == null) return null;
        var layout = new ViewLayout(lastRoom, s.UprightAspect, lastPose);
        return new SceneNow(s.Item.Path, s.Motion ? s.PositionMs : null, s.PartStartMs.HasValue && s.PartEndMs.HasValue ? new Part(s.PartStartMs.Value, s.PartEndMs.Value) : null,
            lastPose, s.Adjust,
            s.Cover is { } making ? new DrawnArea(new RectD(making.Crop.X, making.Crop.Y, making.Crop.Width, making.Crop.Height), making.Turn) : s.Area, layout.VisibleCrop(), s.UprightAspect);
    }
    SizeD lastRoom;
    ViewPose lastPose = ViewPose.Plain;

    // ----- mpv's side (worker) -----

    void IMpvListener.Started(bool ok, string problem) {
        if (!ok) {
            ErrorLog.Note("Large view", problem);
            Asked?.Invoke(new ViewerRequest(ViewerAsk.Ended));
            return;
        }
        session.Observe("time-pos", "duration", "pause", "eof-reached", "video-params", "osd-dimensions", "track-list",
            "audio-device-list", "current-ao", "vo-configured", "container-fps", "frame-drop-count", "decoder-frame-drop-count");
        AheadStarted();
        try { WriteShaders(); } catch (Exception problem2) { ErrorLog.Quiet(problem2); }
        // Reading the fonts to measure text with takes a moment the first time: not on this worker, which has a file to open.
        if (host.FontsFolder.Length > 0) Task.Run(() => {
            try {
                var made = new SkiaTextMeasure(host.FontsFolder);
                session.Post(() => { measure = made; renderer = new OsdRenderer(made); dirty = true; });
            } catch (Exception problem3) { ErrorLog.Quiet(problem3); }
        });
        var settings = host.Settings();
        subtitleSizeNow = settings.Get(AppSettings.SubtitleScale);
        session.Set("sub-scale", subtitleSizeNow / 100.0);
        session.Set("volume", volume);
        session.Set("mute", muted);
        session.Set("speed", speed);
        if (speaker.Length > 0) session.Set("audio-device", speaker);
        if (clearVoice) session.Set("af", ClearVoice.Filter(true, clearVoiceLevel));
    }

    void IMpvListener.Ended() {
        ended = true;
        EndMeasure(null, ViewerTexts.MeasureClosed.Now);
        measure?.Dispose();
        foreach (nint block in overlayBlocks.Values) unsafe { System.Runtime.InteropServices.NativeMemory.Free((void*)block); }
        overlayBlocks.Clear();
        Asked?.Invoke(new ViewerRequest(ViewerAsk.Ended));
    }

    // The shader files are made right once a run, by the first player that starts: none of this run's players has read them yet
    // (each gives the player its shaders only after this, on its own worker, and a second one waits here for the first). A file
    // whose text is not this build's (an earlier build's text, or one cut off while it was written) is written again: all of it
    // to a file beside it first, which then takes its name, so the player never finds half a file. One whose text is the same
    // is left alone, as before. (One copy of the app runs at a time, so no player of another run reads them meanwhile.)
    static readonly HashSet<string> shadersChecked = new(StringComparer.OrdinalIgnoreCase);
    static readonly Lock shaderWriting = new();

    void WriteShaders() {
        string folder = Path.Combine(host.WorkFolder, "shaders");
        Directory.CreateDirectory(folder);
        lock (shaderWriting) {
            if (shadersChecked.Contains(folder)) return;
            foreach (string left in Directory.EnumerateFiles(folder, "*.tmp")) {
                try { File.Delete(left); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            EnsurePlayerFile(Path.Combine(host.WorkFolder, SilentSound.FileName), SilentSound.Wav(0.2), folder);
            bool ready = true;
            foreach (var (name, text) in Shaders.Texts) {
                try {
                    EnsurePlayerFile(Path.Combine(folder, name), System.Text.Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")), folder);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                    ready = false;
                    ErrorLog.Quiet(problem);
                }
            }
            if (ready) shadersChecked.Add(folder);
        }
    }

    // Generated files must be complete before a player can use them. Keep a valid file untouched.
    internal static void EnsurePlayerFile(string path, byte[] body, string stagingFolder) {
        lock (shaderWriting) {
            if (File.Exists(path) && new FileInfo(path).Length == body.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(body)) return;
            string temp = Path.Combine(stagingFolder, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(body);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite: true);
            } finally {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    // A cover's own picture shown in place of the original it belongs to ("show the cover"); null while the
    // original itself is on. Going to another file always shows that file's original.
    string? coverShown;
    // A file that was made from the original, shown in its place the same way (the column at the left): unlike a cover's
    // picture it may move and have sound, so it is opened as the kind of file it is. Null while a cover's picture or the
    // original is on. madeNext: the one the load that is about to begin is for.
    ViewerItem? madeShown, madeNext;
    Task<FileFacts?>? openedFile;
    // Where the original was when something else was put in its place: it is there again when it comes back. And how it
    // was turned, zoomed and moved: restored when returning from a made file (preserving frame, adjustments, rotation, and crop; coming back
    // from a cover's picture it is upright and whole, as it always was).
    double keptAtMs;
    ViewPose keptPose = ViewPose.Plain;
    // Where the file about to be opened starts (a cover's scene); used once.
    double? startAt;

    // What the person set on an original, while one of its covers' own pictures is on: it is there again when the original is
    // (the old app's LoadCurrent: the look, the part, the box and the shifts of the sound belong to the file).
    sealed record SetOnFile(string Path, Look Look, Look? LookBefore, Look? LookAfter, Look? AutoBefore, Look? AutoAfter,
        double? PartStart, double? PartEnd, bool PartRepeat, IReadOnlyList<Part> Picked, DrawnArea? Box, DrawnArea? DeletedBox, double SubtitleDelay, double AudioDelay,
        CoverLook? PutOn, (Look Look, double Turn) Put, bool ByHand);
    SetOnFile? keptForOriginal;

    // ----- letting go of the file (its drive is being taken out) -----

    bool letGo;
    double letGoAt;
    TaskCompletionSource? letGoDone;

    /// <summary>The file that is on is let go of: nothing of it stays open. False: a changed subtitle is not saved, and
    /// nothing was done. Until <see cref="TakeFileBack"/> no other file is opened either.</summary>
    /// <param name="saying">What the view says meanwhile (null: that the drive is being taken out).</param>
    public Task<bool> LetGoOfFile(string? saying = null) {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Post(() => {
            if (subtitle is { Dirty: true }) { done.TrySetResult(false); return; }
            if (letGo) { done.TrySetResult(true); return; }
            letGo = true;
            letGoAt = Motion ? positionMs : 0;
            StillOff();
            // (Whatever is still on its way for this file is no longer wanted.)
            serial++;
            wantEntry = -1;
            awaitingStart = true;
            ClearPreview();
            Task second = preview?.Ended ?? Task.CompletedTask;
            preview?.Close();
            preview = null;
            SetStatus(saying ?? DriveTexts.Ejecting.Now);
            // Done when the player says the file has ended (it is closed then) and the second player is gone; the
            // answer to the command alone comes before the file is closed.
            letGoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = Task.WhenAll(letGoDone.Task, second);
            bool isOn = loaded;
            session.Command((_, _) => { if (!isOn) letGoDone.TrySetResult(); }, "stop");
            _ = Task.WhenAny(closed, Task.Delay(3000)).ContinueWith(_ => done.TrySetResult(true), TaskScheduler.Default);
            dirty = true;
            Publish();
        });
        return done.Task;
    }

    /// <summary>The drive stays: the file comes back where it was.</summary>
    public void TakeFileBack() => session.Post(() => {
        if (!letGo) return;
        letGo = false;
        Load(Math.Clamp(index, 0, Math.Max(0, items.Count - 1)), coverShown, letGoAt > 0 ? letGoAt : coverShown == null ? 0 : null, told: putOn ?? CoverLook.Plain);
    });

    // A video that is come to from another one starts a second before the scene of its thumbnail, so "watch, make one, watch on"
    // can go round (the old app's LoadCurrent). The one that was opened starts where it was opened.
    double? Resumes(ViewerItem item) => item.Kind == MediaKind.Video && host.SceneOf(item.Path) is { } scene && scene > 1000 ? scene - 1000 : null;

    /// <param name="told">What a thumbnail puts on it, when whoever asks says so; null: what the records say of it.</param>
    void Load(int to, string? asCover = null, double? from = null, bool first = false, CoverLook? told = null, bool explicitOriginal = false) {
        if (letGo || to < 0 || to >= items.Count) return;
        // (The list of brightness types in the bar closes with what shows: what comes may bring its own look.)
        CloseStyleBar(back: false);
        // (What the 4K video before needed is kept for it, and undone.)
        FourKLoad();
        index = to;
        var item = items[to];
        if (slideMs == 0 && asCover == null && !explicitOriginal && host.CoverToOpen?.Invoke(item) is { Length: > 0 } initialCover)
            asCover = initialCover;
        SetOnFile? again = null;
        bool fromMade = asCover == null && madeShown != null;
        if (asCover == null) {
            if (coverShown != null && keptForOriginal is { } kept && PathText.Same(kept.Path, item.Path)) again = kept;
            keptForOriginal = null;
        } else if (coverShown == null) {
            keptForOriginal = new SetOnFile(item.Path, LookNow, lookBefore, lookAfter, autoBefore, autoAfter, part.Start, part.End, part.Repeat, pickedParts.ToArray(), area.Area, deletedArea, subtitleDelay, audioDelay,
                putOn, put, LookByHand);
            keptAtMs = Motion ? positionMs : 0;
            keptPose = pose;
        }
        coverShown = asCover;
        madeShown = asCover != null && madeNext is { } made && PathText.Same(made.Path, asCover) ? made : null;
        var shown = madeShown ?? item;
        // Keep the snapshot from opening, including while a later directory listing replaces the row.
        openedFile = shown.PlaylistOriginal != null ? Task.FromResult(shown.PlaylistOriginal)
            : shown.Seen != null ? Task.FromResult(shown.Seen)
            : Path.IsPathFullyQualified(shown.Path) ? Task.Run(() => FileIdentity.Of(shown.Path)?.Facts) : null;
        madeNext = null;
        // (A thumbnail being made of the file before: asked about before it came to this.)
        cover = null;
        afterSeek?.Invoke();
        afterSeek = null;
        PictureNow();
        seekSince = 0;
        askedMs = cameMs = -1;
        coverWaitUntil = 0;
        refreshAgain = false;
        slideAt = 0;
        startAt = from ?? (asCover != null || slideMs > 0 ? null : item.StartMs ?? (first ? null : Resumes(item)));
        serial++;
        AheadLoad();
        AroundLoad();
        wantEntry = -1;
        awaitingStart = true;
        loaded = failed = firstScene = false;
        positionMs = durationMs = 0;
        pixelWidth = pixelHeight = 0;
        metaRotate = 0;
        uprightAspect = 0;
        paused = eof = hasSound = hasOwnSubtitle = false;
        preferredAudioId = 0;
        audioRecoverAt = 0;
        audioRecoverTried = false;
        // (The options it is loaded with say it goes round: ViewerEngine.End.)
        endHolds = endTold = cameByEnd = silentLoop = false;
        silentLoopAt = 0;
        isImage = madeShown != null ? madeShown.Kind == MediaKind.Photo : item.Kind == MediaKind.Photo || item.OnePicture || coverShown != null;
        videoCodec = audioCodec = "";
        pose = ViewPose.Plain;
        turn = 0;
        turning = false;
        adjust = AdjustValues.None with { Numbers = OptionsNumbers };
        level = 0;
        style = LightStyle.Soft;
        lookBefore = lookAfter = autoBefore = autoAfter = null;
        spots.SetEditing(false);
        spots.Put(AdjustSpots.None);
        spotAuto = null;
        storedSize = shownSize = default;
        saidFor = "";
        part.Clear();
        gaps = [];
        savedAudio = savedSubtitle = 0;
        pickedParts.Clear();
        area.Clear();
        area.SetAvailable(false);
        area.SetEnlarged(false, null);   // (else no box could be drawn in this file)
        enlargedArea = null;
        subtitle = null;
        subtitleListed = null;
        subtitleTrack = -1;
        subtitleDelay = audioDelay = 0;
        audioSyncSays = false;
        if (again == null && coverShown == null && madeShown == null && item.Kind == MediaKind.Video) {
            double remembered = host.AudioSyncOf(item.Path);
            if (double.IsFinite(remembered) && Math.Abs(remembered) >= 0.0005) {
                audioDelay = Math.Round(remembered, 3);
                audioSyncSays = true;
            }
        }
        frameMs = 0;
        refreshAt = 0;
        shaderLate = hdr = false;
        ApplyHdr();
        drawPlan = basePlan = DrawPlan.Fine;
        BusyLoad();
        LeadLoad();
        shadersShow = false;
        // (The player puts the subtitles back to their own height with each file; so is what is remembered of it.)
        subtitlePosition = 100;
        subtitleAsk++;
        // A box cleared in the last file is not brought back into this one, and a drag begun there ends there.
        deletedArea = null;
        chosenShape = 0;
        if (drag == Drag.Area) area.Cancel();
        // (The mouse a drag held is let go of with it: the video area must not keep it into the next file.)
        if (drag != Drag.None) host.Video.DropCapture();
        drag = Drag.None;
        // (The way to level with a line ends with the file, and what it did there is not undone here.)
        leveling = false;
        levelUndo = null;
        pendingLeave = null;
        if (stepping) session.Set("framedrop", "vo");
        Hurry(false);
        stepping = false;
        stepCheckAt = 0;
        pictureStep = pictureNext = 0;
        pictureStepUntil = 0;
        info = [];
        infoAt = 0;
        // What a thumbnail puts on it: the one it was opened from, its first one when it is come to, or the one that was chosen in the
        // column (unless the person has set this file themself). Nothing of the file before is in it.
        var look = asCover != null || again is { ByHand: true } || again != null && told == null ? null : told ?? host.LookOf(item, first);
        if (again != null) {
            if (look == null) {
                level = again.Look.Level;
                style = again.Look.Style;
                adjust = again.Look.Rest;
                spots.Put(again.Look.Spots);
                (lookBefore, lookAfter, autoBefore, autoAfter) = (again.LookBefore, again.LookAfter, again.AutoBefore, again.AutoAfter);
            }
            part.Restore(again.PartStart, again.PartEnd, again.PartRepeat);
            pickedParts.AddRange(again.Picked);
            area.Restore(again.Box);
            deletedArea = again.DeletedBox;
            (subtitleDelay, audioDelay) = (again.SubtitleDelay, again.AudioDelay);
            if (fromMade && look == null) {
                pose = keptPose;
                turn = (((int)Math.Round(pose.Rotation) % 360) + 360) % 360;
            }
        }
        fitTurned = putSays = false;
        fitCrop = null;
        fitCropPose = null;
        if (look != null) TakeLook(look);
        else if (again == null) coverNumbersOn = false;
        putOn = look ?? again?.PutOn;
        put = (look == null && again != null ? again.Put.Look : LookNow, pose.Rotation);
        ClearPreview();
        preview?.Forget();
        placement = "";
        if (!keepAspect) { keepAspect = true; session.Set("keepaspect", true); }
        // (With what a thumbnail puts on it the very first scene has it. Without, everything here is as it always was.)
        bool ahead = look is { IsPlain: false } && LookAhead(look);
        if (look is { IsPlain: false } && !ahead) HidePicture(); else ShowPicture();
        if (!ahead && shaderList.Length > 0) { session.Set("glsl-shaders", ""); shaderList = ""; shaderOptions = ""; }
        // Picture first: opening the speaker takes about a second in some drivers. The first file of a large view
        // starts without sound, and sound is turned on the moment its first scene is up. From then on the speaker
        // stays open (every file has a sound track: its own, or the silent one), so later files start with theirs.
        pictureFirst = !soundAsked;
        SpeakerAtLoadForChecks = aoOpen;
        bool loops = part.Whole && part.Repeat;
        string options = "pause=no,video-zoom=0,video-pan-x=0,video-pan-y=0,video-aspect-override=no,sub-delay=" + subtitleDelay.ToString("0.###", Inv) + ",audio-delay=" + audioDelay.ToString("0.###", Inv) + "," +
            "audio-stream-silence=no,ab-loop-a=" + (loops ? (part.Start!.Value / 1000).ToString("0.######", Inv) : "no") + ",ab-loop-b=" + (loops ? (part.End!.Value / 1000).ToString("0.######", Inv) : "no") + ",loop-file=inf,keep-open=no,keep-open-pause=yes,sub-pos=100,sub-visibility=" + (subtitlesVisible ? "yes" : "no") + (pictureFirst ? ",aid=no" : ",aid=1");
        long mine = serial;
        moving?.Dispose();
        moving = null;
        heldGif?.Dispose();
        heldGif = null;
        endsMs = lastMs = 0;
        silenceKept = false;
        playAddress = coverShown ?? item.Path;
        playOptions = "";
        // A video opened from one of its covers starts at that cover's scene (and shows that cover's picture in its place meanwhile,
        // when nothing can move at the switch: ViewerEngine.Still).
        StillBegin(item, startAt);
        if (startAt is { } start && start > 0) options += ",start=" + (start / 1000).ToString("0.###", Inv);
        startAt = null;
        // A WebP may be a moving one, which mpv can't read by itself: the file is looked at first (on its drive's
        // worker), and a moving one is read by Skia and handed to mpv picture by picture.
        if (madeShown is { } own) {
            if (own.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) OpenWebp(own, options, mine);
            else if (own.Name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) OpenGif(own, options, mine);
            else Begin(own.Path, options, mine);
        } else if (coverShown != null) Begin(coverShown, options, mine);
        else if (item.PlaylistOriginal is { } expected) {
            // The original may have moved since the previous slide. Check just before
            // opening each row, including manual navigation after the slideshow ends.
            host.OnDisk(item.Path, () => {
                bool matches = FileIdentity.Of(item.Path) is { } stamp && stamp.Matches(expected);
                session.Post(() => {
                    if (mine != serial || letGo) return;
                    if (matches) OpenOriginal();
                    else {
                        session.Command("stop");
                        openedFile = null;
                        Fail(-1);
                        SetStatus(SlideTexts.Changed.Format(item.Name));
                    }
                });
            });
        } else OpenOriginal();
        void OpenOriginal() {
            if (!item.OnePicture && item.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) OpenWebp(item, options, mine);
            else if (!item.OnePicture && item.Name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) OpenGif(item, options, mine);
            else BeginVideo(item, options, mine);
        }
        loadingNoteAt = Now + 350;
        statusLine = "";
        dirty = true;
        Publish();
    }

    /// <summary>For the checks: whether the speaker was open when the file on now was asked for.</summary>
    public bool SpeakerAtLoadForChecks { get; private set; }

    MovingPicture? moving;
    HeldGif? heldGif;
    // From the one moment on there is only the last picture once more (it keeps the player from leaving that one out); the
    // file's last picture comes at the other. 0: the file is played as it is.
    double endsMs, lastMs;
    // What the player was told to open for the file on now, and the options that went with it (the second player,
    // which makes the seek bar's small pictures, opens the same).
    string playAddress = "", playOptions = "";

    void Begin(string address, string options, long mine) {
        session.Command((error, result) => {
            if (mine != serial) return;
            if (error < 0) { Fail(error); return; }
            if (result is Dictionary<string, object?> map && map.GetValueOrDefault("playlist_entry_id") is long id) {
                wantEntry = id;
                if (lastStarted == id) awaitingStart = false;
            }
        }, "loadfile", address, "replace", "-1", options);
    }

    void OpenWebp(ViewerItem item, string options, long mine) {
        host.OnDisk(item.Path, () => {
            MovingPicture? picture = null;
            try {
                using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                byte[] head = new byte[32];
                int got = stream.ReadAtLeast(head, head.Length, false);
                // (A moving picture of more than 512 MB is left to mpv: its first picture shows.)
                if (MovingPicture.LooksMoving(head.AsSpan(0, got)) && stream.Length <= 512L << 20) {
                    byte[] whole = GC.AllocateUninitializedArray<byte>((int)stream.Length);
                    stream.Position = 0;
                    stream.ReadExactly(whole);
                    picture = MovingPicture.Open(whole);
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { }
            session.Post(() => {
                if (mine != serial) { picture?.Dispose(); return; }
                if (picture != null) {
                    moving = picture;
                    playAddress = picture.AddressHeld;
                    (endsMs, lastMs) = (picture.DurationMs, picture.LastMs);
                    playOptions = picture.LoadOptions;
                    options += "," + picture.LoadOptions;
                }
                Begin(playAddress, options, mine);
            });
        });
    }

    void OpenGif(ViewerItem item, string options, long mine) {
        host.OnDisk(item.Path, () => {
            HeldGif? gif = null;
            try { gif = HeldGif.Open(item.Path); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            session.Post(() => {
                if (mine != serial) { gif?.Dispose(); return; }
                if (gif != null) {
                    heldGif = gif;
                    playAddress = gif.Address;
                    (endsMs, lastMs) = (gif.DurationMs, gif.LastMs);
                }
                Begin(playAddress, options, mine);
            });
        });
    }

    // The player's error when a file could not be opened (0: none said): only the two that say why are told.
    int failedError;

    void Fail(int error) {
        failed = true;
        failedError = error;
        StillOff();
        ShowPicture();
        loadingNoteAt = 0;
        // A cover's own picture that the player can't open: the window shows the original instead and says so (it has looked
        // at the file before handing it over, so this is rare).
        if (coverShown != null) { SetStatus(""); Publish(); Asked?.Invoke(new ViewerRequest(ViewerAsk.CoverUnreadable)); return; }
        if (SwapFailed()) return;
        SetStatus(ViewerTexts.CouldNotOpen.Now);
        Publish();
    }

    void IMpvListener.StartFile(long entryId) {
        AheadBack();
        lastStarted = entryId;
        if (wantEntry >= 0 && entryId == wantEntry) awaitingStart = false;
    }

    void IMpvListener.FileLoaded() {
        if (awaitingStart) return;
        loaded = true;
        AheadFileLoaded();
        KeepSilence();
        if (items.Count > index && coverShown == null && setAside is { } kept && PathText.Same(kept.Video, items[index].Path)) BringBack(kept.File);
        else if (items.Count > index && items[index].Kind == MediaKind.Video && coverShown == null) LoadSubtitle();
        Publish();
    }

    void IMpvListener.EndFile(long entryId, int reason, int error) {
        if (letGo) letGoDone?.TrySetResult();
        // Only an error of the file that is wanted now counts; the files skipped past on the way end "stopped".
        if (entryId == wantEntry && reason == 4) Fail(error);
    }

    void IMpvListener.VideoReconfig() { host.Video.DisableChildren(); }

    // Any jump, whoever asked for it (the read-ahead goes back to one second at once).
    void IMpvListener.Seek() { silentLoopAt = 0; AheadBack(); AroundBack(); }

    void IMpvListener.PlaybackRestart() {
        if (awaitingStart) return;
        // (Scenes missed in the moment after this are the start's, not a lag: ViewerEngine.Busy.)
        restartedAt = Now;
        if (!firstScene) {
            firstScene = true;
            AheadOpened();
            StillOff();
            loadingNoteAt = 0;
            if (statusLine == ViewerTexts.Loading.Now) SetStatus("");
            if (movingLive is { } live) ApplyMovingState(live.State, first: true, seekToStart: true);
            // Sound track 1 is the file's own first one; in a file without sound it is the silent one.
            if (pictureFirst) {
                pictureFirst = false;
                soundAsked = true;
                // The speaker opens now and keeps its buffer from file to file: it is given the sound buffer that fits what the
                // drawing was last seen to jump (DrawJitter). Off: mpv's own 0.2 seconds, never set.
                if (!aoOpen && host.Settings().Get(AppSettings.SoundAhead))
                    session.Set("audio-buffer", DrawJitter.SoundSecs(host.Settings().Get(AppSettings.SoundAheadMost)));
                long aid = preferredAudioId > 0 ? preferredAudioId : 1;
                session.Set("aid", aid.ToString(Inv));
                audioRecoverAt = Now + 500;
                audioRecoverTried = false;
            }
            // The file's information stays on from file to file (a photo has no playing numbers to wait for).
            if (infoOn) { infoAt = 0; BuildInfo(); }
            host.Video.FitChildren();
            hiddenSince = Now;
            if (hidden && uprightAspect > 0) ApplyPose();
            if (putSays && putOn is { } told) {
                putSays = false;
                string words = PutWords(told);
                if (audioSyncSays) { audioSyncSays = false; words += " · " + ViewerTexts.SoundSyncRemembered.Format(audioDelay); }
                Note(words);
            } else if (audioSyncSays) {
                audioSyncSays = false;
                Note(ViewerTexts.SoundSyncRemembered.Format(audioDelay));
            }
            EndFirstScene();
            dirty = true;
            Publish();
        }
        // (A move that was asked for by its place has ended: what the player said of its place meanwhile was not taken, so it
        // is asked once. D and F do not hold the place, and are not asked about.)
        if (holdPositionUntil > 0) { holdPositionUntil = 0; ReadPosition(); }
        if (stepPending) { stepPending = false; stepCheckAt = Now + 45; }
        // (The picture before was moved to; the picture after comes without a move, and is seen by its time.)
        if (pictureStep != 0 && pictureMoved) PictureStepOver(); else SeekEnded();
    }

    void IMpvListener.Property(string name, object? value) {
        switch (name) {
            case "osd-dimensions":
                if (value is not Dictionary<string, object?> osd) return;
                if (osd.GetValueOrDefault("w") is long w && osd.GetValueOrDefault("h") is long h && (w != (long)size.Width || h != (long)size.Height)) {
                    size = new SizeD(w, h);
                    saidFor = "";
                    ApplyPose();
                    PlaceStill();
                    // (The bar is as tall as it was while the picture is not: where the subtitles clear it is another place.
                    // The old app placed them again with every change of size or zoom: ApplyZoom.)
                    PlaceSubtitles();
                    dirty = true;
                }
                MarginsSaid(osd);
                return;
            case "vo-configured":
                if (value is true) { host.Video.DisableChildren(); host.Video.FitChildren(); }
                return;
            case "current-ao": aoOpen = value is string ao && ao.Length > 0; return;
            case "audio-device-list": {
                var list = SpeakerList.From(value);
                speakers = list;
                // A chosen speaker that was unplugged: the Windows default takes over.
                if (speaker.Length > 0 && !list.Any(s => s.Item1 == speaker)) {
                    speaker = "";
                    session.Set("audio-device", "auto");
                    if (volumeBeforeSpeaker is { } before) { volume = before; session.Set("volume", volume); }
                }
                // A speaker asked for before Windows had listed it (or plugged in again): now that it is there, it is used.
                else if (speakerWanted.Length > 0 && speakerWanted != speaker && list.Any(s => s.Item1 == speakerWanted)) UseSpeaker(speakerWanted, speakerWantedVolume);
                volumeBeforeSpeaker = null;
                Publish();
                return;
            }
        }
        // What belongs to a file is taken only once the file that is wanted has started: between two files the
        // old one's time must not show as the new one's.
        if (awaitingStart) return;
        switch (name) {
            case "time-pos":
                if (value is double seconds) {
                    double ms = seconds * 1000;
                    if (endsMs > 0 && ms > endsMs - 0.5) ms = lastMs;
                    // Right after a move mpv still reports the place it left for a moment.
                    if (holdPositionUntil > 0 && Now < holdPositionUntil) break;
                    if (Math.Abs(ms - positionMs) > 0.01) {
                        positionMs = ms;
                        if (barVisible || info.Count > 0) dirty = true;
                        // Paused, the place changes one step at a time: said at once. Playing, a few times a second is plenty.
                        if (paused) Publish(); else statusStale = true;
                    }
                    if (pictureStep > 0 && !pictureMoved && Math.Abs(positionMs - stepFrom) > 0.01) PictureStepOver();
                }
                break;
            case "duration": {
                double ms = value is double d ? d * 1000 : 0;
                if (endsMs > 0) ms = Math.Min(ms, endsMs);
                if (ms != durationMs) { durationMs = ms; MotionChanged(); }
                break;
            }
            case "pause":
                // (For the one picture after this one the player plays and stops again by itself: that is not said.)
                if (pictureStep > 0 && !pictureMoved) break;
                if (value is bool p && p != paused) { paused = p; KeepSilence(); dirty = true; Publish(); }
                break;
            case "eof-reached":
                eof = value is true;
                if (eof && pictureStep > 0 && !pictureMoved) PictureStepOver();
                else if (eof) CameToEnd();
                else { endTold = false; silentLoopAt = 0; }
                break;
            case "paused-for-cache": AheadStalled(value is true); break;
            case "demuxer-cache-idle": demuxIdle = value is true; break;
            case "container-fps":
                if (value is double perSecond && perSecond > 0.5) {
                    frameMs = heldGif != null ? heldGif.DurationMs / heldGif.Pictures : 1000 / perSecond;
                    if (BusyStart() && loaded && !failed) ApplyShaders(lookChanged: false);
                    FourKStart();
                }
                break;
            case "frame-drop-count": Dropped(value as long? ?? -1); break;
            case "decoder-frame-drop-count": DecoderDropped(value as long? ?? -1); break;
            case "video-params":
                if (value is Dictionary<string, object?> v) {
                    long dw = v.GetValueOrDefault("dw") as long? ?? 0, dh = v.GetValueOrDefault("dh") as long? ?? 0;
                    bool light = v.GetValueOrDefault("gamma") is "pq" or "hlg";
                    bool other = light != hdr;
                    hdr = light;
                    ApplyHdr();
                    int rotate = (int)(v.GetValueOrDefault("rotate") as long? ?? 0);
                    if (dw > 0 && dh > 0) {
                        bool side = rotate % 180 != 0;
                        metaRotate = rotate;
                        int N(string of) => (int)(v.GetValueOrDefault(of) as long? ?? 0);
                        storedSize = N("crop-w") > 0 && N("crop-h") > 0 ? (N("crop-w"), N("crop-h")) : N("w") > 0 && N("h") > 0 ? (N("w"), N("h")) : ((int)dw, (int)dh);
                        shownSize = side ? ((int)dh, (int)dw) : ((int)dw, (int)dh);
                        texWidth = side ? dh : dw;
                        texHeight = side ? dw : dh;
                        // (A copy plays in the original's place: what is cut, turned or made of it is of the original's size.)
                        pixelWidth = copyNow != null ? copyNow.Width : texWidth;
                        pixelHeight = copyNow != null ? copyNow.Height : texHeight;
                        double aspect = (double)pixelWidth / pixelHeight;
                        if (Math.Abs(aspect - uprightAspect) > 0.0001) { uprightAspect = aspect; AreaAvailability(); ApplyPose(); dirty = true; Publish(); }
                        else if (other) ApplyShaders();
                        PlaceStill();
                        // (Heavier than this computer was measured to draw: drawn lighter from the first scene.)
                        if (BusyStart() && loaded && !failed) ApplyShaders(lookChanged: false);
                        FourKStart();
                    }
                }
                break;
            case "track-list": {
                bool sound = false, image = isImage, own = false, one = index < items.Count && items[index].OnePicture;
                long ownShown = 0;
                string ownCodec = "";
                string video = "", audio = "";
                long firstOwnAudioId = 0, silentAudioId = 0;
                bool selectedAudioExternal = false;
                if (value is List<object?> tracks)
                    foreach (var track in tracks.OfType<Dictionary<string, object?>>()) {
                        string type = track.GetValueOrDefault("type") as string ?? "";
                        bool selected = track.GetValueOrDefault("selected") is true;
                        // (The silent sound file that goes with every file is not the file's sound.)
                        if (type == "audio") {
                            long tid = track.GetValueOrDefault("id") is long idVal ? idVal : 0;
                            bool isExt = track.GetValueOrDefault("external") is true;
                            if (isExt) {
                                if (silentAudioId == 0 && tid > 0) silentAudioId = tid;
                                if (selected) selectedAudioExternal = true;
                                continue;
                            }
                            sound = true;
                            if (firstOwnAudioId == 0 && tid > 0) firstOwnAudioId = tid;
                            if (selected || audio.Length == 0) audio = track.GetValueOrDefault("codec") as string ?? "";
                        }
                        else if (type == "video") {
                            if (selected || video.Length == 0) { video = track.GetValueOrDefault("codec") as string ?? ""; image = one || track.GetValueOrDefault("image") is true; }
                        } else if (type == "sub" && track.GetValueOrDefault("external") is not true) {
                            own = true;
                            // (Which of the video's own subtitles shows: its number among them, as mpv counts them in the file's order.)
                            if (selected && track.GetValueOrDefault("id") is long sid) { ownShown = sid; ownCodec = track.GetValueOrDefault("codec") as string ?? ""; }
                        }
                    }
                preferredAudioId = firstOwnAudioId > 0 ? firstOwnAudioId : silentAudioId;
                // Guard against track-id inversion (e.g., SilentSound getting aid=1 while the video's real audio is aid=2).
                if (!pictureFirst && soundAsked && firstOwnAudioId > 0 && selectedAudioExternal) {
                    session.Set("aid", firstOwnAudioId.ToString(Inv));
                    if (!audioRecoverTried) audioRecoverAt = Now + 500;
                }
                videoCodec = moving != null ? "webp" : video;
                audioCodec = audio;
                bool changed = sound != hasSound || image != isImage || own != hasOwnSubtitle;
                hasSound = sound;
                hasOwnSubtitle = own;
                (ownSubtitleShown, ownSubtitleCodec) = (ownShown, ownCodec);
                if (image != isImage) { isImage = image; MotionChanged(); if (loaded && !failed) ApplyShaders(); }
                KeepSilence();
                if (changed) { ApplyEndWay(); dirty = true; Publish(); }
                FourKStart();
                break;
            }
        }
    }

    bool Motion => !awaitingStart && durationMs > 0 && !isImage;

    // A video without sound of its own has only the short silence that goes beside every file (SilentSound). Keep
    // the speaker clock running past that track. The loop boundary itself is handled in CameToEnd. Not while paused
    // (a speaker that is sent silence all night keeps the computer awake), and not for a GIF or a moving WebP, which get
    // their last picture another way (HeldGif).
    bool silenceKept;

    void KeepSilence() {
        bool keep = loaded && !failed && !paused && Motion && !hasSound && heldGif == null && moving == null && coverShown == null;
        if (keep == silenceKept) return;
        silenceKept = keep;
        session.Set("audio-stream-silence", keep ? "yes" : "no");
    }

    // A box can be drawn on anything that is on: a video, a moving picture, a photo (not on a cover's own picture).
    void AreaAvailability() => area.SetAvailable(!awaitingStart && uprightAspect > 0 && coverShown == null);

    void MotionChanged() {
        AreaAvailability();
        KeepSilence();
        ApplyEndWay();
        dirty = true;
        Publish();
    }

    // ----- the corner: a short note, and a line that stays -----

    string note = "", statusLine = "";
    double noteUntil, loadingNoteAt;

    void Note(string text, double seconds = 0) {
        if (string.IsNullOrEmpty(text)) return;
        note = text;
        noteUntil = Now + (seconds > 0 ? seconds : NoticeRules.CornerLine) * 1000;
        // (What W and E said with the way to the formula is a note too: the next one takes its place.)
        lightLine = false;
        dirty = true;
    }

    void SetStatus(string text) {
        if (statusLine == text) return;
        statusLine = text;
        dirty = true;
    }

    // ----- the status the window reads -----

    bool statusStale;
    double statusAt;

    void Publish() {
        statusStale = false;
        statusAt = Now;
        // (Where the picture is: the room above the bar in a window, the whole area in full screen.)
        lastRoom = Room;
        lastPose = pose;
        ForgetUndos();
        status = new ViewerStatus {
            Index = index, Count = items.Count, Item = index < items.Count ? items[index] : null, OpenedFile = openedFile, Loaded = loaded, Showing = firstScene, Failed = failed,
            Motion = Motion, Paused = paused, PositionMs = positionMs, DurationMs = durationMs, HasSound = hasSound,
            Volume = volume, Muted = muted, Speed = speed, Adjust = FullAdjust, Spots = Spots, Spot = SpotNow, Style = style, StyleBarOpen = styleOpen, CoverNumbers = CoverNumbersShown,
            CanUndoLook = CanUndoLook, CanUndoAuto = CanUndoAuto, Turn = turn, Zoom = pose.Zoom,
            CanUndoSpeed = speedUndo != null, CanUndoTurn = turnUndo != null && cover == null, CanUndoZoom = zoomUndo != null && cover == null, CanUndoSubSize = subSizeUndo != null,
            PartStartMs = part.Start, PartEndMs = part.End, PartRepeat = part.Repeat, PartAll = PartIsAll, VideoOn = VideoOnScreen, PickedParts = VideoOnScreen ? pickedParts.ToArray() : [],
            AreaAvailable = cover == null && area.Available, AreaEditing = area.Editing, DrawingThumbnail = thumbnailBox && area.Editing, AreaEnlarged = enlargedArea != null, AreaLocked = area.Locked, AreaShape = area.Shape, Area = cover == null ? area.Area : null, Cover = CoverStatus, CoverComing = swapping != null,
            UprightAspect = uprightAspect, PictureWidth = (int)pixelWidth, PictureHeight = (int)pixelHeight,
            VideoCodec = videoCodec, VideoFps = frameMs > 0 ? Math.Round(1000.0 / frameMs, 2) : 0, VideoHdr = hdr,
            DroppedFrames = Math.Max(0, missedTotal), HwDec = infoValues.GetValueOrDefault("hwdec-current") as string ?? "",
            ClearVoice = clearVoice, ClearVoiceLevel = clearVoiceLevel,
            Subtitle = subtitle, SubtitleVersion = subtitleVersion, SubtitleDirty = subtitle?.Dirty == true, HasOwnSubtitle = hasOwnSubtitle, SubtitlesVisible = subtitlesVisible,
            SubtitlePercent = subtitleSizeNow, SubtitleDelay = subtitleDelay, AudioDelay = audioDelay, InfoOn = infoOn, Stutter = StutterWords(), StutterHelp = StutterHelp(), FourK = RestFor4K, CoverView = coverShown != null, MadeView = madeShown?.Path, HasSource = sourceLine, FullScreen = fullScreen, OnTop = onTop, Speaker = speaker, Speakers = speakers,
        };
        StatusChanged?.Invoke();
    }

    // ----- the turn of the worker: timers, then drawing -----

    bool dirty = true;
    double fitCheckAt;

    int IMpvListener.Idle() {
        if (ended || closing) return -1;
        double now = Now, next = double.MaxValue;
        void Due(double at) { if (at > 0 && at < next) next = at; }
        int idleSeconds = fullScreen && active && pointerInside && drag == Drag.None && hot == OsdHit.None &&
            !styleOpen && !leveling && !spots.Editing && !area.Editing && cover == null && movingLive == null
            ? host.Settings().Get(AppSettings.IdlePointer) : 0;
        if (idleSeconds > 0) {
            double hide = pointerAt + idleSeconds * 1000;
            if (now >= hide) host.Video.Cursor = HostCursor.None;
            else Due(hide);
        } else if (host.Video.Cursor == HostCursor.None) host.Video.Cursor = HostCursor.Arrow;
        Due(SlideTick(now));
        Due(SilentLoopTick(now));
        Due(AheadTick(now));
        Due(AroundTick(now));
        Due(MeasureTick(now));
        Due(BusyTick(now));
        Due(LeadTick(now));
        Due(FourKTick(now));
        Due(StyleFadeTick(now));
        HoldTick();

        if (loadingNoteAt > 0) {
            // (A line that was put there to stay, such as why the file could not go to the Recycle Bin, is not written over.)
            if (now >= loadingNoteAt) { loadingNoteAt = 0; if (!firstScene && !failed && statusLine.Length == 0) SetStatus(ViewerTexts.Loading.Now); } else Due(loadingNoteAt);
        }
        if (note.Length > 0) {
            // The note fades over its last quarter second, then it is gone.
            if (now >= noteUntil + 250) { note = ""; dirty = true; }
            else if (now >= noteUntil) { dirty = true; Due(now + 40); }
            else Due(noteUntil);
        }
        if (offerOn && hot != OsdHit.Offer && pressed != OsdHit.Offer) {
            if (now >= offerUntil + 250) { offerOn = false; dirty = true; }
            else if (now >= offerUntil) { dirty = true; Due(now + 40); }
            else Due(offerUntil);
        }
        if (lightLine && hot != OsdHit.Offer && pressed != OsdHit.Offer) {
            if (now >= lightLineUntil + 250) { lightLine = false; dirty = true; }
            else if (now >= lightLineUntil) { dirty = true; Due(now + 40); }
            else Due(lightLineUntil);
        }
        if (sourceLine && sourceLineUntil > 0 && !offerOn && !barVisible && hot != OsdHit.Offer && pressed != OsdHit.Offer) {
            if (now >= sourceLineUntil + 250) { sourceLineUntil = 0; dirty = true; }
            else if (now >= sourceLineUntil) { dirty = true; Due(now + 40); }
            else Due(sourceLineUntil);
        }
        // What the player said of its place while the bar held the place a move was going to was not taken. When the half
        // second is over the player is asked once where it stands: paused meanwhile, it would say nothing more by itself,
        // and the bar would keep the place that was asked for.
        if (holdPositionUntil > 0) { if (now >= holdPositionUntil) { holdPositionUntil = 0; ReadPosition(); } else Due(holdPositionUntil); }
        if (tipAt > 0) { if (now >= tipAt) { tipAt = 0; tipShown = true; tipUntil = hot == OsdHit.Seek ? now + 5000 : 0; dirty = true; } else Due(tipAt); }
        if (tipUntil > 0) { if (now >= tipUntil) { tipUntil = 0; tipShown = false; dirty = true; } else Due(tipUntil); }
        if (turning) { if (now >= turnQuietAt) turning = false; else Due(turnQuietAt); }
        if (stepCheckAt > 0) { if (now >= stepCheckAt) { stepCheckAt = 0; CheckStep(); } else Due(stepCheckAt); }
        if (pictureStepUntil > 0) { if (now >= pictureStepUntil) PictureLate(); else Due(pictureStepUntil); }
        if (refreshAt > 0) {
            if (now >= refreshAt) {
                refreshAt = 0;
                if (refreshAgain) { refreshAgain = false; if (cover != null) { refreshAt = now + 600; Due(refreshAt); } }
                // Paused on a picture that was read with the shape of a moment ago: it is shown again, read anew.
                if (paused && Motion && !stepPending && pictureStep == 0) { if (cover != null) seekSince = Now; session.Command("seek", "0", "relative+exact"); }
            } else Due(refreshAt);
        }
        // (A file whose size never came: it is not kept out of sight for that.)
        if (hidden && firstScene) { if (now >= hiddenSince + 1500) ShowPicture(); else Due(hiddenSince + 1500); }
        if (fitCheckAt > 0) {
            if (now >= fitCheckAt) {
                fitCheckAt = 0;
                var (w, h) = host.Video.Size();
                if (w > 0 && h > 0 && (w != (int)size.Width || h != (int)size.Height)) { host.Video.FitChildren(); fitCheckAt = now + 200; }
            } else Due(fitCheckAt);
        }
        // (Turned on in another large view: this one's lines are put together when it next has anything to do.)
        if (infoOn != infoSeen) { infoSeen = infoOn; infoAt = 0; BuildInfo(); dirty = true; Publish(); }
        if (infoOn && Motion) { if (now >= infoAt) { infoAt = now + 1000; AskInfo(); } Due(infoAt); }
        if (statusStale && now - statusAt >= 250) Publish(); else if (statusStale) Due(statusAt + 250);
        TickPreview(now, Due);
        // (A move that never said it was over.)
        if (pictureAfterSeek != null) { if (Seeking) Due(seekSince + 4000); else PictureNow(); }
        if (audioRecoverAt > 0) {
            if (aoOpen || awaitingStart || failed || isImage || !loaded) {
                audioRecoverAt = 0;
            } else if (now >= audioRecoverAt) {
                audioRecoverAt = 0;
                if (!audioRecoverTried && hasSound && !muted && !paused) {
                    audioRecoverTried = true;
                    long aid = preferredAudioId > 0 ? preferredAudioId : 1;
                    session.Set("aid", "no");
                    session.Set("aid", aid.ToString(Inv));
                }
            } else {
                Due(audioRecoverAt);
            }
        }
        TryWantedCover(Due);

        if (dirty) { dirty = false; Draw(); }
        return next == double.MaxValue ? -1 : Math.Max(1, (int)Math.Ceiling(next - Now));
    }
}
