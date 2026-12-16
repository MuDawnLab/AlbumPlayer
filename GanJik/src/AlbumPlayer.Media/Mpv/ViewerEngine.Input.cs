using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// Drawing inside the video, the mouse, and the commands (keys and buttons).
public sealed partial class ViewerEngine {
    OsdLayout layout = new();
    readonly string[] sent = ["", "", "", ""];
    double pointerAt;
    bool barVisible, titleVisible, pointerInside;
    string resultTitle = "";
    Action? resultSeen, resultOpen;
    public void ResultTitle(string title, Action? seen, Action? open) => session.Post(() => {
        resultTitle = title;
        resultSeen = seen;
        resultOpen = open;
        dirty = true;
    });
    PointD pointer = new(-1, -1);
    OsdHit hot, pressed;
    enum Drag { None, StartHandle, EndHandle, Seek, Volume, Pan, Area, Frame, Spot, Level }
    Drag drag;
    PointD dragFrom;
    ViewPose poseAtDrag;
    // (The seek line's tip goes again after five seconds, as a tip of Windows does: the pointer may stay on the line long.)
    double tipAt, tipUntil;
    bool tipShown, barHeld;

    ViewLayout View => new(Room, uprightAspect, pose);

    // In a window (not full screen) the bar always shows and has the strip under the picture to itself: the picture is
    // fitted to the room above it, its bottom on the bar's top, and the player boxes the video there
    // (video-margin-ratio-bottom) so the bottom controls never overlap the picture in windowed mode. In full screen
    // the bar floats over the picture as before (no strip). The bar, the corner, the title and every press are still in
    // the whole video area (size); only where the picture is uses the room.
    double Band => movingLive == null && !fullScreen && size.Height > OsdRenderer.BarHeightFor(scale) * 2 ? OsdRenderer.BarHeightFor(scale) : 0;
    // The strip in the player's own whole dots (it is told a part of the height and makes dots of it as here).
    int BandDots => size.Height > 0 ? (int)(Band / size.Height * (int)size.Height) : 0;
    SizeD Room => new(size.Width, Math.Max(0, size.Height - BandDots));
    double bandSet = -1;

    // The player is told the strip when it changes (a window and full screen, its size, the scale): once, never per scene.
    void ApplyBand() {
        double ratio = size.Height > 0 ? Band / size.Height : 0;
        if (Math.Abs(ratio - bandSet) < 1e-9) return;
        bandSet = ratio;
        saidFor = "";
        session.Set("video-margin-ratio-bottom", ratio);
    }

    // What the player is told of the picture's place. A turned picture is drawn by the turn's shader in the whole video area (the
    // player keeps out of it, keepaspect=no, and of the strip with it): its middle, in parts of the room above the bar, goes over to
    // that area.
    PlayerPlacement Placement() {
        var place = View.ForPlayer();
        if (!place.Turned || BandDots <= 0 || size.Height <= 0) return place;
        double middle = Room.Height * (0.5 + pose.PanY);
        return place with { ShiftY = (middle - size.Height / 2) / size.Height };
    }
    AreaView? AreaViewNow => uprightAspect > 0 && size.Width > 0 ? AreaView.From(View) : null;

    // The keys written on the bar's buttons, worked out again only when the settings are others.
    SettingsSnapshot? keysOf;
    string coverWindowKey = "", setCoverKey = "", previousKey = "", nextKey = "", partCycleKey = "", discardKey = "", keepPartKey = "";

    void ReadKeys() {
        var now = host.Settings();
        if (ReferenceEquals(now, keysOf)) return;
        keysOf = now;
        var keys = now.ViewerKeys();
        coverWindowKey = KeyNames.Of(keys, "coverWindow");
        setCoverKey = KeyNames.Of(keys, "makeCover");
        previousKey = KeyNames.Of(keys, "previous");
        nextKey = KeyNames.Of(keys, "next");
        partCycleKey = KeyNames.Of(keys, "partCycle");
        discardKey = KeyNames.Of(keys, "removePart");
        keepPartKey = KeyNames.Of(keys, "cutPart");
    }

    OsdState State() {
        ReadKeys();
        var view = AreaViewNow;
        PointD[]? corners = null;
        bool handles = false;
        FrameEdges hotEdges = default;
        PointD? doneAt = null;
        var shown = enlargedArea ?? area.Area;
        var row = cover == null && area.Editing ? AreaRow() : [];
        // (Too wide for the window, as with two windows side by side: the shorter names.)
        if (row.Count > 0 && renderer.AreaRowSize(row, scale).Width > size.Width - 8) row = AreaRow(narrow: true);
        bool bright = false;
        if (movingLive is { } live) {
            shown = null;
            var c = live.State.Crop;
            if (!c.IsEmpty && c != CropFraction.Whole && view is { } mv) {
                var box = new DrawnArea(new RectD(c.X, c.Y, c.Width, c.Height), live.State.Turn);
                var (middle, boxSize, tilt) = AreaModel.ToScreen(mv, box);
                corners = AreaModel.Corners(middle, boxSize, tilt);
            }
        } else if (cover is { } making) {
            shown = null;
            var r = FrameOnScreen(making);
            corners = [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom)];
            handles = !spots.Editing;
            if (handles) hotEdges = FrameHot(making);
            bright = !making.Frame.StillPicture;
        } else if (shown != null && view is { } v && area.Available) {
            var (middle, boxSize, tilt) = AreaModel.ToScreen(v, shown);
            corners = AreaModel.Corners(middle, boxSize, tilt);
            if (enlargedArea == null) {
                handles = area.Editing;
                if (drag == Drag.Area || drag == Drag.None && pointerInside && hot == OsdHit.None) hotEdges = area.HotAt(v, pointer);
                doneAt = area.PlaceDone(v.Room, AreaModel.Bounds(corners), renderer.AreaRowSize(row, scale));
            }
        } else if (area.Editing && view is { } room && area.Area == null && !area.Dragging) {
            // Drawing is on and nothing is drawn yet: the row is at the bottom, in the middle.
            var button = renderer.AreaRowSize(row, scale);
            // (Above the bar when it floats over the picture; in a window the room ends where the bar begins.)
            doneAt = new PointD(Math.Max(0, Math.Round((room.Room.Width - button.Width) / 2)), room.Room.Bottom - button.Height - 16 * scale - (barVisible && Band <= 0 ? OsdRenderer.BarHeightFor(scale) : 0));
        }
        var item = index < items.Count ? items[index] : null;
        return new OsdState {
            Size = size, Scale = scale, CoverWindowKey = coverWindowKey, SetCoverKey = setCoverKey, PreviousKey = previousKey, NextKey = nextKey,
            FileName = item?.Name ?? "", ResultTitle = resultTitle, Count = items.Count > 1 ? (index + 1).ToString("N0", L.Culture) + " / " + items.Count.ToString("N0", L.Culture) : "",
            HasPrevious = index > 0, HasNext = index < items.Count - 1,
            Motion = Motion, Still = !Motion && (isImage || item?.Kind == MediaKind.Photo || firstScene), PositionMs = drag == Drag.Seek ? dragSeekMs : positionMs, DurationMs = durationMs, Paused = paused,
            HasSound = hasSound, Volume = volume, Muted = muted, AudioDelay = audioDelay, PartStartMs = part.Start, PartEndMs = part.End, CutStartMs = CutStartNow(),
            BarVisible = barVisible, LightBar = lightBar && Band > 0, TitleVisible = titleVisible, Hot = hot, Pressed = pressed,
            Tip = tipShown && drag == Drag.None && pressed == OsdHit.None ? TipOf(hot) : "", Work = workLine, SubtitleWork = subtitleWork, SubtitleShort = subtitleShort,
            Info = infoOn ? info : [], Note = note, NoteOpacity = note.Length == 0 ? 0 : Math.Clamp(1 - (Now - noteUntil) / 250, 0, 1), Status = Unopened ? "" : statusLine,
            Unopened = Unopened ? statusLine : "", UnopenedNote = Unopened ? UnopenedNote() : "",
            Offer = offerOn ? ViewerTexts.MinimizeOffer.Now : LightLineShown ? lightWords : "",
            OfferAction = offerOn ? ViewerTexts.MinimizeOfferAction.Now : LightLineShown ? lineAction : SourceLineShown ? MadeTexts.MenuSource.Now : "", OfferUnderTitle = fullScreen,
            OfferOpacity = offerOn ? hot == OsdHit.Offer || pressed == OsdHit.Offer ? 1 : 0.78 * Math.Clamp(1 - (Now - offerUntil) / 250, 0, 1)
                : LightLineShown ? hot == OsdHit.Offer || pressed == OsdHit.Offer ? 1 : 0.78 * Math.Clamp(1 - (Now - lightLineUntil) / 250, 0, 1)
                : !SourceLineShown ? 0 : hot == OsdHit.Offer || pressed == OsdHit.Offer ? 1 : barVisible ? 0.78 : 0.78 * Math.Clamp(1 - (Now - sourceLineUntil) / 250, 0, 1),
            AreaAvailable = area.Available, AreaEditing = area.Editing, AreaEnlarged = enlargedArea != null, BoxReady = BoxReady, CutCan = CutCanNow,
            AreaCorners = corners, AreaShapeName = shown != null && area.Dragging ? CoverShapes.Name(shown.Aspect(uprightAspect)) : "", AreaHandles = handles, AreaHot = hotEdges, AreaThirds = drag == Drag.Frame || area.Dragging, AreaDoneAt = doneAt, AreaRow = row,
            CutLabel = CutLabel(), CutPhoto = IsPhotoCut, CutKey = CutKeyNow(), PartButtons = PartButtonsShown, PartReady = PartReady, Marks = gaps, DiscardKey = discardKey, KeepPartKey = keepPartKey,
            Picked = VideoOnScreen ? pickedParts.ToArray() : [],
            Styles = StyleRowNow(), HotStyle = hot == OsdHit.StyleChoice ? hotStyle : -1,
            Spots = spots.Editing && view is { } over ? SpotLook.Of(spots, over) : [],
            LevelLine = drag == Drag.Level ? (levelFrom, levelTo) : null, LevelHint = leveling ? ViewerTexts.LevelHint.Now : "",
            AreaBright = bright, CoverSaves = cover is { Start.Existing: true }, CoverOpen = cover != null,
            PreviewMs = previewMs, PreviewX = pointer.X, PreviewPicture = previewShown,
            PreviewRoom = Motion && hot is OsdHit.Seek or OsdHit.Removed ? PreviewSize().Size : default,
            PreviewCoverLeft = previewCoverLeft, PreviewCoverRight = previewCoverRight,
            ShowLagFix = LagHintShown,
        };
    }

    bool BoxReady => cover != null || area.Available && (enlargedArea != null || area.Area != null && !area.Editing);

    // A file that could not be opened is said in the middle, not in the corner; every other line stays where it is.
    bool Unopened => failed && statusLine == ViewerTexts.CouldNotOpen.Now;

    // Under it: why, where the player said it in a way that means something to a person, and the key that goes on to the next file
    // (to the one before at the last file). Nothing made up.
    string UnopenedNote() {
        var parts = new List<string>();
        if (failedError == -17) parts.Add(ViewerTexts.UnopenedFormat.Now);        // MPV_ERROR_UNKNOWN_FORMAT
        else if (failedError == -16) parts.Add(ViewerTexts.UnopenedNothing.Now);  // MPV_ERROR_NOTHING_TO_PLAY
        string KeyRo(string key) => L.IsKorean ? key + (char.IsLetterOrDigit(key[^1]) ? "" : " ") + Ro(key) : key;
        if (index < items.Count - 1 && nextKey.Length > 0) parts.Add(ViewerTexts.UnopenedNext.Format(KeyRo(nextKey)));
        else if (index > 0 && previousKey.Length > 0) parts.Add(ViewerTexts.UnopenedPrevious.Format(KeyRo(previousKey)));
        return string.Join(" · ", parts);
    }

    string KeyNote(string id) => KeyNames.InTip(host.Settings().ViewerKeys(), id);

    // What is on for the new video a button makes (sound, noise, subtitles drawn in), after its tip ("" when nothing is).
    string MakingOn() {
        var s = host.Settings();
        var on = new List<string>();
        if (s.Get(AppSettings.NewSoundEven)) on.Add(CutTexts.OnEven.Now);
        if (s.Get(AppSettings.NewSoundQuiet)) on.Add(CutTexts.OnQuiet.Now);
        if (BurnNow() != null) on.Add(CutTexts.OnBurn.Now);
        return on.Count == 0 ? "" : " · " + CutTexts.OnNow.Format(string.Join(", ", on));
    }

    // A photo's box buttons, while the box is the whole photo: first what makes them work.
    string WholeFirst(string tip) => BoxIsWholePhoto ? PhotoCutTexts.WholeFirst.Now + " · " + tip : tip;

    string TipOf(OsdHit hit) => hit switch {
        OsdHit.Play => ViewerTexts.TipPlay.Now + KeyNote("play"), OsdHit.Mute => ViewerTexts.TipMute.Now + KeyNote("mute"), OsdHit.Volume => ViewerTexts.TipVolume.Now,
        OsdHit.Previous => ViewerTexts.TipPrevious.Now + KeyNote("previous"), OsdHit.Next => ViewerTexts.TipNext.Now + KeyNote("next"), OsdHit.CoverWindow => CoverTexts.OpenWindowTip.Now, OsdHit.AreaOne => ViewerTexts.OneCell.Format(CoverShapes.Name(host.Settings().CellShape)), OsdHit.AreaTwo => ViewerTexts.TwoCells.Format(CoverShapes.Name(CoverShapes.Cells(host.Settings().CellShape, 2))),
        OsdHit.AreaThree => ViewerTexts.ThreeCells.Format(CoverShapes.Name(CoverShapes.Cells(host.Settings().CellShape, 3))), OsdHit.AreaFree => ViewerTexts.AreaFreeTip.Now, OsdHit.AreaMore => ViewerTexts.AreaMoreTip.Now + KeyNote("coverWindow"),
        OsdHit.TrimBlack => L.P("검은 띠 맞추기", "Trim black bars"),
        OsdHit.LocalCrop => L.P("앱에서만 · 다시 열어도 이대로 보여요. 원본은 그대로입니다.", "In app only · Remember the crop without changing the original."),
        OsdHit.CropEdges => ViewerTexts.RowArea.Now,
        OsdHit.AreaCut => L.P("원본 자르기 · 예전 파일은 휴지통으로", "Crop original · Previous file goes to the Recycle Bin") + RebuildTip,
        OsdHit.AreaNew => PhotoCutTexts.NewFile.Now + RebuildTip,
        OsdHit.AreaSize => PhotoCutTexts.SizeTip.Now, OsdHit.Cut => CutTipNow(),
        OsdHit.RemovePart => PartButtonTip(CutTexts.DiscardTip(host.Settings().Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin)) + KeyNote("removePart") + MakingOn(),
        OsdHit.RemoveSave => PartButtonTip(CutTexts.KeepPartTip(host.Settings().Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin)) + KeyNote("cutPart") + MakingOn(),
        OsdHit.PickPart => PartButtonTip(EditTexts.PickTip),
        OsdHit.PickedList => EditTexts.PickedListTip.Now,
        OsdHit.LagFix => ViewerTexts.LagFixTip.Now, OsdHit.LagHintClose => ViewerTexts.LagHintCloseTip.Now,
        OsdHit.JoinPicked => EditTexts.JoinPickedTip(pickedParts.Count, PartReady, host.Settings().Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin).Now + MakingOn(),
        OsdHit.SetCover => (BoxReady ? CoverTexts.SetBoxNowTip : CoverTexts.SetNowTip).Now,
        OsdHit.SubtitleWork => subtitleTip,
        OsdHit.Album => ViewerTexts.TipAlbum.Now, OsdHit.Controls => ViewerTexts.TipControls.Now, OsdHit.Close => ViewerTexts.TipClose.Now + KeyNote("close"),
        // The full-screen title bar's buttons: the old app's tips. Over the seek line only the picture and its time show (how a
        // part is marked on it is in the settings' words and the guide).
        OsdHit.TitleMinimize => ViewerTexts.TipMinimize.Now, OsdHit.TitleWindowed => ViewerTexts.TipWindowed.Now, OsdHit.TitleClose => ViewerTexts.TipClose.Now + KeyNote("close"),
        OsdHit.StyleChoice => StyleTip(),
        _ => "",
    };

    // Whether the bar and the title bar show, from the one table; then where everything is.
    void Arrange() {
        if (movingLive != null) {
            if (barVisible) { barVisible = false; PlaceSubtitles(); HidePreview(); }
            if (styleOpen) CloseStyleBar(back: false);
            titleVisible = false;
            layout = renderer.Layout(State());
            return;
        }
        double barHeight = OsdRenderer.BarHeightFor(scale);
        var inputs = new BarInputs(
            PointerInside: pointerInside && active, PointerY: pointer.Y, ViewHeight: size.Height, BarHeight: barHeight,
            FullScreen: fullScreen, Playing: Motion, Paused: paused,
            // (The list of brightness types in the bar's row keeps the bar up while it is open,.)
            AreaEditing: area.Editing || spots.Editing && cover == null, AreaDragging: area.Dragging || spots.Dragging && cover == null, CoverOpen: cover != null || barHeld || styleOpen,
            PointerOverBar: barVisible && pointer.Y >= size.Height - barHeight, BarShown: barVisible,
            BarDragging: drag is Drag.Seek or Drag.Volume, TitleHeld: false, Scale: scale);
        bool bar = BarVisibility.Bar(inputs) && size.Height > barHeight * 2, title = BarVisibility.Title(inputs);
        if (bar != barVisible) { barVisible = bar; PlaceSubtitles(); if (!bar) HidePreview(); }
        if (!barVisible && styleOpen) CloseStyleBar(back: false);
        titleVisible = title || fullScreen && barVisible && resultTitle.Length > 0;
        layout = renderer.Layout(State());
    }

    void Draw() {
        if (size.Width <= 0 || size.Height <= 0) return;
        TakeReadyPreview();
        Arrange();
        var state = State();
        var frame = renderer.Draw(state, layout);
        seekTipTopForChecks = layout.SeekTipTop;
        // (A thumbnail's picture shown while the file opens is made clear before what comes is drawn under it.)
        bool narrow = StillBefore(frame);
        Send(0, frame.Area);
        Send(1, frame.Bar);
        Send(2, frame.Corner);
        Send(3, frame.Title);
        if (state.TitleVisible && resultSeen is { } seen) { resultSeen = null; seen(); }
        if (narrow) StillAfter();
        PlacePreview();
    }

    void Send(int layer, string ass) {
        if (sent[layer] == ass) return;
        sent[layer] = ass;
        string w = ((int)size.Width).ToString(Inv), h = ((int)size.Height).ToString(Inv);
        if (ass.Length == 0) session.Command("osd-overlay", (layer + 1).ToString(Inv), "none", "");
        else session.Command("osd-overlay", (layer + 1).ToString(Inv), "ass-events", ass, w, h, layer.ToString(Inv));
    }

    /// <summary>Where a control inside the video is right now (pixels of the video area); empty when it is not shown.</summary>
    public bool HiddenForChecks => host.Video.Cursor == HostCursor.None;
    public RectD PlaceOf(OsdHit hit) => layout.Of(hit);
    /// <summary>The seek line's place (pixels of the video area); empty when the bar is not shown.</summary>
    public RectD SeekLine => layout.Track;
    internal Task<(RectD Area, RectD Text)> HandlesForChecks() {
        var done = new TaskCompletionSource<(RectD, RectD)>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Post(() => {
            var box = RectD.Empty;
            if (AreaViewNow is { } v && area.Area is { } current) {
                var (middle, sides, tilt) = AreaModel.ToScreen(v, current);
                box = AreaModel.Bounds(AreaModel.Corners(middle, sides, tilt));
            }
            done.SetResult((box, movingLive?.TextBox ?? RectD.Empty));
        });
        return done.Task;
    }
    /// <summary>The size of the video area as the player knows it.</summary>
    public SizeD AreaSize => lastRoom;
    /// <summary>For the checks: the whole of what the player draws on, the strip under the picture included.</summary>
    public SizeD DrawnSizeForChecks => size;

    /// <summary>What the player draws in the video area right now, bar and notes included (for the checks, and
    /// for looking at): asked without waiting, answered on the worker.</summary>
    /// <summary>For the checks: asks the player for one of its properties (answered on the worker).</summary>
    public void AskForChecks(string property, Action<object?> answer) => session.Post(() => session.Get(property, answer));

    /// <summary>For the checks: the line in the corner of the video right now.</summary>
    public string NoteForChecks => note;

    string subtitleWork = "", subtitleShort = "", subtitleTip = "";
    public event Action? SubtitleWorkClicked;
    public void SubtitleWork(string label, string compact, string tip) => session.Post(() => {
        if (subtitleWork == label && subtitleShort == compact && subtitleTip == tip) return;
        subtitleWork = label;
        subtitleShort = compact;
        subtitleTip = tip;
        if (barVisible && workLine.Length == 0) dirty = true;
    });

    /// <summary>For the checks: what the bar says is being made.</summary>
    public string WorkForChecks => workLine;

    /// <summary>For the checks: the line that stays in the corner (why a file could not be opened, or sent away).</summary>
    public string StatusLineForChecks => statusLine;

    /// <summary>For the checks: the seek bar's small picture for the place under the pointer has come.</summary>
    public bool PreviewReadyForChecks => previewFrame != null;

    // A mouse move can replace the layout before the next draw.
    double? seekTipTopForChecks;

    // Read the overlay, pointer and drop counter together between mouse events.
    public Task<(bool Shown, double? Stamp, double? Target, long Drops, double? TipTop, bool Precise)> SeekHoverForChecks() {
        var done = new TaskCompletionSource<(bool, double?, double?, long, double?, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Post(() => {
            bool shown = previewOn && previewFrame != null;
            done.SetResult((shown, shown ? shownAt : null, previewMs, missedTotal, seekTipTopForChecks, shown && shownPrecise));
        });
        return done.Task;
    }

    public void WindowShot(Action<RawFrame?> done) => session.Post(() =>
        session.Command((error, result) => done(error < 0 ? null : RawFrame.From(result, positionMs)), "screenshot-raw", "window", "bgra"));

    // ----- the mouse -----

    /// <summary>A mouse message from the video area (any thread; only queued here).</summary>
    public void Mouse(HostMouseEvent e) => session.Post(() => OnMouse(e));

    void OnMouse(HostMouseEvent e) {
        if (e.Kind != HostMouse.Move || !pointerInside || pointer.X != e.X || pointer.Y != e.Y) {
            pointerAt = Now;
            if (host.Video.Cursor == HostCursor.None) host.Video.Cursor = HostCursor.Arrow;
        }
        if (MovingOnMouse(e)) return;
        var p = new PointD(e.X, e.Y);
        if (e.Kind is not (HostMouse.CaptureLost or HostMouse.Leave)) shiftDown = e.Shift;
        switch (e.Kind) {
            case HostMouse.Move: Moved(p); break;
            case HostMouse.Leave:
                if (drag == Drag.None) { pointerInside = false; StylePointed(-1); SetHot(OsdHit.None); HidePreview(); dirty = true; }
                break;
            // (While the list of brightness types is open, a press anywhere but on a type closes it first: StylePressed.)
            case HostMouse.LeftDown: case HostMouse.LeftDouble: Moved(p); if (!StylePressed(e.Kind, p)) Pressed(p, e.Kind == HostMouse.LeftDouble); break;
            case HostMouse.LeftUp: Released(p); break;
            case HostMouse.RightUp: Moved(p); if (!StylePressed(e.Kind, p)) RightClicked(p, e.Shift); break;
            case HostMouse.Wheel: Wheel(p, e.Wheel); break;
            case HostMouse.Back: Navigate(-1); break;
            case HostMouse.Forward: Navigate(1); break;
            case HostMouse.CaptureLost: CancelDrags(); break;
        }
    }

    // ----- the line in the corner that can be clicked -----

    // "Minimize the folder window now": it stays ten seconds; with the pointer on it it stays, fully drawn, and the ten seconds
    // begin again when the pointer leaves; a click does it (the old app's OfferMinimize).
    const double OfferMs = 10000;
    bool offerOn;
    double offerUntil;

    /// <summary>Offers to minimize the folder windows, as a line in the corner that can be clicked (any thread).</summary>
    public void OfferMinimize() => session.Post(() => { offerOn = true; offerUntil = Now + OfferMs; dirty = true; });

    /// <summary>For the checks: the line is there.</summary>
    public bool OfferForChecks => offerOn;

    // "Go to that scene of the original": while a file is on that was made from another one. Small, in the same corner: for
    // six seconds when the file comes on, and after that whenever the bar is up (never over a video that is being watched).
    bool sourceLine;
    double sourceLineUntil;

    /// <summary>The file on screen was made from another one (or is not): the corner offers the way back to it (any thread).</summary>
    public void OfferSource(bool on) => session.Post(() => {
        if (sourceLine == on) return;
        sourceLine = on;
        sourceLineUntil = on ? Now + 6000 : 0;
        dirty = true;
        Publish();
    });

    bool SourceLineShown => sourceLine && !offerOn && !LightLineShown && cover == null && (barVisible || Now < sourceLineUntil + 250 || hot == OsdHit.Offer || pressed == OsdHit.Offer);

    /// <summary>For the checks: the way back to the original is offered.</summary>
    public bool SourceOfferForChecks => sourceLine;

    // "Brightness +10 · Soft See the formula": what W and E say, with the underlined way to the formula column at its end
    // while that column is not open. It stays as long as a notice with buttons, longer than the plain note, so the
    // pointer can get there; with the pointer on it it stays, and the time begins again when the pointer leaves. The next
    // note in the corner takes its place, as it would take the plain note's.
    bool lightLine, formulaShown;
    double lightLineUntil;
    string lightWords = "";
    // The same line serves whatever else offers one thing to do (the cut that can be done exactly): its underlined words,
    // what they do (run on this worker), and whether it is the formula's.
    string lineAction = "";
    Action? lineRun;
    bool lineIsFormula;

    bool LightLineShown => lightLine && !offerOn;

    static double LightLineMs => NoticeRules.WithButtons * 1000;

    void LightNote(string words) {
        if (formulaShown || offerOn) { Note(words); return; }
        ActionLine(words, LightTexts.SeeFormula.Now, () => Asked?.Invoke(new ViewerRequest(ViewerAsk.LightFormula)));
        lineIsFormula = true;
    }

    // A line in the corner with words to click at its end, for as long as a notice with buttons stays.
    void ActionLine(string words, string action, Action run) {
        note = "";
        lightWords = words;
        lineAction = action;
        lineRun = run;
        lineIsFormula = false;
        lightLine = true;
        lightLineUntil = Now + LightLineMs;
        dirty = true;
    }

    /// <summary>The brightness formula's column of this window is open, or not (any thread): W and E offer it only while it is not.</summary>
    public void FormulaShown(bool on) => session.Post(() => {
        if (formulaShown == on) return;
        formulaShown = on;
        if (on && lightLine && lineIsFormula) { lightLine = false; dirty = true; }
    });

    /// <summary>Has the bar, with the video this wide, everything it has with the video that wide? Answered on the worker.
    /// (A column beside the video is open only where it takes nothing out of the bar.)</summary>
    /// <remarks>Null: that can't be told yet (the video area has no size).</remarks>
    public void BarKeeps(double wideWidth, double narrowWidth, Action<bool?> answer) => session.Post(() => {
        // (As the bar is with its buttons, not with the list of brightness types in their place.)
        var now = State() with { BarVisible = true, Styles = null };
        if (now.Size.Height <= 0 || now.Size.Width <= 0) { answer(null); return; }
        if (narrowWidth <= 0) { answer(false); return; }
        var wide = renderer.Layout(now with { Size = new SizeD(wideWidth, now.Size.Height) });
        var narrow = renderer.Layout(now with { Size = new SizeD(narrowWidth, now.Size.Height) });
        answer(OsdRenderer.SameThings(wide, narrow));
    });

    void SetHot(OsdHit hit) {
        if (hit == hot) return;
        if (offerOn && hot == OsdHit.Offer) offerUntil = Now + OfferMs;
        if (lightLine && hot == OsdHit.Offer) lightLineUntil = Now + LightLineMs;
        hot = hit;
        tipShown = false;
        tipUntil = 0;
        tipAt = TipOf(hit).Length > 0 ? Now + 650 : 0;
        dirty = true;
    }

    void Moved(PointD p) {
        pointer = p;
        pointerInside = true;
        AheadMouse();
        switch (drag) {
            case Drag.StartHandle: case Drag.EndHandle:
                ChangeEdge(drag == Drag.StartHandle, layout.TimeAt(p.X, durationMs), preview: true);
                return;
            case Drag.Seek:
                HidePreview();
                dragSeekMs = layout.TimeAt(p.X, durationMs);
                if (LeadOn) barLead.Note(Now, dragSeekMs);
                // Quick scrubbing lands on key scenes; the exact scene comes when the button is let go.
                SeekBegun(null);
                session.Command("seek", (dragSeekMs / 1000).ToString("0.###", Inv), "absolute+keyframes");
                dirty = true;
                return;
            case Drag.Volume: SetVolume(layout.VolumeAt(p.X), note: false); return;
            case Drag.Pan:
                LeaveAreaView();
                pose = (View with { Pose = poseAtDrag }).Moved(p.X - dragFrom.X, p.Y - dragFrom.Y);
                ApplyPose();
                return;
            case Drag.Area:
                area.Drag(AreaViewNow, p);
                dirty = true;
                return;
            case Drag.Frame: FrameDragged(p); return;
            case Drag.Spot: SpotDragged(p); return;
            case Drag.Level: levelTo = p; dirty = true; return;
        }
        Arrange();
        var hit = layout.HitAt(p);
        // (Before the hot place: its tip is worked out with the type pointed at.)
        StylePointed(hit == OsdHit.StyleChoice ? layout.StyleAt(p) : -1);
        SetHot(hit);
        UpdateCursor(p, hit);
        var seek = layout.Of(OsdHit.Seek);
        double nearTop = seek.Top - BarVisibility.BottomDistance * scale;
        bool near = barVisible && Motion && !seek.IsEmpty && hit == OsdHit.None && p.Y < seek.Bottom;
        bool keep = near && previewMs.HasValue && p.Y >= (layout.Preview.IsEmpty ? nearTop : layout.Preview.Top);
        if (Motion && (hit is OsdHit.Seek or OsdHit.Removed || keep)) {
            double at = layout.TimeAt(p.X, durationMs);
            if (LeadOn) barLead.Note(Now, at);
            ShowPreview(at);
        } else {
            HidePreview();
            barLead.Clear();
            if (near && p.Y >= nearTop && p.Y < seek.Top && LeadOn && !RestFor4K)
                PreparePreview(layout.TimeAt(p.X, durationMs));
        }
        dirty = true;
    }

    void UpdateCursor(PointD p, OsdHit hit) {
        var cursor = HostCursor.Arrow;
        if (hit == OsdHit.None && leveling) cursor = HostCursor.Cross;
        else if (hit == OsdHit.None && spots.Editing) cursor = SpotCursor(p);
        else if (hit == OsdHit.None && cover != null) cursor = FrameCursor(p);
        else if (hit == OsdHit.None && area.Editing) {
            cursor = area.PointerAt(AreaViewNow, p) switch {
                AreaPointer.Move => HostCursor.SizeAll, AreaPointer.Horizontal => HostCursor.SizeWE, AreaPointer.Vertical => HostCursor.SizeNS,
                AreaPointer.DiagonalDown => HostCursor.SizeNWSE, AreaPointer.DiagonalUp => HostCursor.SizeNESW, _ => HostCursor.Cross,
            };
        }
        host.Video.Cursor = cursor;
    }

    void Pressed(PointD p, bool doubled) {
        var hit = layout.HitAt(p);
        // For a report to the makers: which of the picture's buttons was pressed, by its name.
        if (hit != OsdHit.None) Report.Did(ReportTexts.BarPressed.Now + " → " + hit);
        switch (hit) {
            case OsdHit.Seek:
                if (!Motion) return;
                if (CatchMarker(p)) return;
                drag = Drag.Seek;
                pressed = hit;
                EndStepping();
                // From the press on, the place is the bar's own: what was pointed at goes (the old app's PointerDragStarted).
                HidePreview();
                dragSeekMs = layout.TimeAt(p.X, durationMs);
                SeekBegun(null);
                session.Command("seek", (dragSeekMs / 1000).ToString("0.###", Inv), "absolute+keyframes");
                dirty = true;
                return;
            case OsdHit.Volume:
                drag = Drag.Volume;
                pressed = hit;
                SetVolume(layout.VolumeAt(p.X), note: false);
                return;
            case OsdHit.None:
                // On the picture. While a box is being drawn the left button draws, moves or resizes it; otherwise it
                // moves a picture that sticks out of the room. A double click plays or pauses. While the way to level with a line
                // is on, the press begins the line, whatever else is being drawn.
                if (LevelPressed(p)) return;
                if (doubled) { if (Motion) TogglePause(); return; }
                if (SpotPressed(p)) return;
                if (cover != null) { FramePressed(p); return; }
                if (area.Editing && area.Press(AreaViewNow, p)) { drag = Drag.Area; dirty = true; return; }
                if (!area.Editing && View.Overflows) { drag = Drag.Pan; dragFrom = p; poseAtDrag = pose; }
                return;
            case OsdHit.TitleBar:
                if (resultOpen != null) resultOpen();
                else if (doubled) Asked?.Invoke(new ViewerRequest(ViewerAsk.LeaveFullScreen));
                return;
            case OsdHit.Bar: return;
            // The second press of a double-click on the scissors is not one more click (it marked or cut once more).
            case OsdHit.Cut when doubled: return;
            default:
                pressed = hit;
                dirty = true;
                return;
        }
    }

    void Released(PointD p) {
        pointer = p;
        var was = drag;
        drag = Drag.None;
        var button = pressed;
        pressed = OsdHit.None;
        dirty = true;
        switch (was) {
            case Drag.StartHandle: case Drag.EndHandle:
                HidePreview();
                ChangeEdge(was == Drag.StartHandle, layout.TimeAt(p.X, durationMs), preview: false);
                return;
            case Drag.Seek: barLead.Clear(); SeekTo(layout.TimeAt(p.X, durationMs)); return;
            case Drag.Volume: return;
            case Drag.Area: area.Release(AreaViewNow); Publish(); return;
            case Drag.Pan: return;
            case Drag.Frame: FrameReleased(); return;
            case Drag.Spot: SpotReleased(p); return;
            case Drag.Level: LevelReleased(p); return;
        }
        if (button == OsdHit.None || layout.HitAt(p) != button) return;
        switch (button) {
            case OsdHit.Play: TogglePause(); break;
            case OsdHit.Mute: Run("mute"); break;
            case OsdHit.Previous: Navigate(-1); break;
            case OsdHit.Next: Navigate(1); break;
            case OsdHit.Close: case OsdHit.TitleClose: Asked?.Invoke(new ViewerRequest(ViewerAsk.Close)); break;
            case OsdHit.TitleMinimize: Asked?.Invoke(new ViewerRequest(ViewerAsk.Minimize)); break;
            case OsdHit.Offer:
                if (offerOn) { offerOn = false; Asked?.Invoke(new ViewerRequest(ViewerAsk.MinimizeFolderWindows)); }
                else if (LightLineShown) { lightLine = false; dirty = true; lineRun?.Invoke(); }
                else Asked?.Invoke(new ViewerRequest(ViewerAsk.SourceScene));
                break;
            case OsdHit.TitleWindowed: Asked?.Invoke(new ViewerRequest(ViewerAsk.LeaveFullScreen)); break;
            case OsdHit.AreaDone: AreaEditing(false); break;
            case OsdHit.AreaOne: ChooseCells(1); break;
            case OsdHit.AreaTwo: ChooseCells(2); break;
            case OsdHit.AreaThree: ChooseCells(3); break;
            case OsdHit.AreaFree: FreeShape(); break;
            case OsdHit.AreaMore: Asked?.Invoke(new ViewerRequest(ViewerAsk.CoverWindow)); break;
            case OsdHit.LocalCrop: RememberCrop(); break;
            case OsdHit.TrimBlack: DetectBars(); break;
            case OsdHit.CropEdges: BeginEdges(); break;
            case OsdHit.AreaCut: if (!BoxIsWholePhoto && VideoOnScreen) CutBox(true); else if (!VideoOnScreen) CutOriginal(); break;
            case OsdHit.AreaNew: if (!BoxIsWholePhoto && VideoOnScreen) CutBox(false); else if (!VideoOnScreen) PhotoBoxToNewFile(); break;
            case OsdHit.AreaSize: AskAt(ViewerAsk.AreaSize, layout.Of(OsdHit.AreaSize)); break;
            case OsdHit.Cut: CutEntry(); break;
            case OsdHit.RemovePart: DiscardPart(); break;
            case OsdHit.RemoveSave: CutPart(); break;
            case OsdHit.PickPart: PickPart(); break;
            case OsdHit.PickedList: AskAt(ViewerAsk.PickedParts, layout.Of(OsdHit.PickedList)); break;
            // (Used, the small window has done its part for this file; the controls window still has [Reduce lag].)
            case OsdHit.LagFix: AskAt(ViewerAsk.LagFix, layout.Of(OsdHit.LagFix)); lagHintClosed = true; break;
            case OsdHit.LagHintClose: lagHintClosed = true; break;
            case OsdHit.JoinPicked: JoinPickedNow(); break;
            case OsdHit.StyleChoice: StyleClicked(p); break;
            case OsdHit.CoverWindow: Asked?.Invoke(new ViewerRequest(ViewerAsk.CoverWindow)); break;
            case OsdHit.SetCover: Run("makeCover"); break;
            case OsdHit.SubtitleWork: SubtitleWorkClicked?.Invoke(); break;
            case OsdHit.Album: Asked?.Invoke(new ViewerRequest(ViewerAsk.OpenAlbum)); break;
            case OsdHit.Controls: AskAt(ViewerAsk.ShowControls, layout.Of(OsdHit.Controls)); break;
        }
    }

    // A request that opens something at a place: the place is given in screen pixels.
    void AskAt(ViewerAsk ask, RectD over) {
        var origin = host.Video.ScreenOrigin();
        Asked?.Invoke(new ViewerRequest(ask, origin.X + (int)(over.Left + over.Width / 2), origin.Y + (int)over.Top));
    }

    void RightClicked(PointD p, bool shift) {
        var hit = layout.HitAt(p);
        if (hit is OsdHit.Seek or OsdHit.Removed && Motion) {
            // Right-click the bar twice: the part between the two places repeats. Shift + right-click clears it.
            if (shift) ClearPart(); else PointPart(layout.TimeAt(p.X, durationMs));
            return;
        }
        // On a spot, while they are drawn: it goes.
        if (hit == OsdHit.None && spots.Editing && AreaViewNow is { } view && spots.DeleteAt(view, p)) { SpotsChanged(); return; }
        var origin = host.Video.ScreenOrigin();
        Asked?.Invoke(new ViewerRequest(ViewerAsk.ShowControls, origin.X + (int)p.X, origin.Y + (int)p.Y));
    }

    /// <summary>The wheel over the window around the video (some settings of Windows send it there).</summary>
    public void WheelAtWindow(int delta) => session.Post(() => { if (pointerInside) Wheel(pointer, delta); });

    void Wheel(PointD p, int delta) {
        if (delta == 0 || uprightAspect <= 0) return;
        var hit = layout.HitAt(p);
        if (hit is OsdHit.Volume or OsdHit.Mute) { SetVolume(Math.Round(volume / 5) * 5 + (delta > 0 ? 5 : -5)); return; }
        if (hit != OsdHit.None) return;   // the bar and the title bar take no zoom
        // (While spots are drawn on a thumbnail the wheel leaves its frame alone, as in the old app.)
        if (cover != null && spots.Editing) return;
        if (cover is { } making) { making.Frame.Wheel(delta); making.BeforeReset = null; FrameChanged(); return; }
        LeaveAreaView();
        pose = View.Zoomed(pose.Zoom * Math.Pow(1 + host.Settings().Get(AppSettings.ViewWheel) / 100.0, delta / 120.0), p);
        ApplyPose();
        Note(Math.Abs(pose.Zoom - 1) < 0.0001 ? ViewerTexts.ZoomNormal.Now : ViewerTexts.ZoomNote.Format(pose.Zoom));
        Publish();
    }

    void CancelDrags() {
        if (drag == Drag.Area) area.Cancel();
        if (drag == Drag.Frame) cover?.Frame.EndResize();
        if (drag == Drag.Spot) { spots.Cancel(); ApplyShaders(); }
        if (drag == Drag.Seek) {
            barLead.Clear();
            HidePreview();
            SeekTo(positionMs);
        }
        drag = Drag.None;
        pressed = OsdHit.None;
        host.Video.DropCapture();
        dirty = true;
    }

    // ----- commands: what a key, a button of the controls window or a place inside the video asks for -----

    string stepCommand = "";
    double stepSince;

    /// <summary>Runs a command of the list by its name (any thread). <paramref name="repeat"/>: the key is being held.</summary>
    public void Command(string id, bool repeat = false) => session.Post(() => Run(id, repeat));

    void Run(string id, bool repeat = false) {
        if (id == "escape" && drag == Drag.Seek) { CancelDrags(); return; }
        var settings = host.Settings();
        bool motion = Motion;
        // (Esc ends the way to level with a line before it does anything else: it would close the window or the thumbnail.)
        if (leveling && id == "escape") { if (!repeat) EndLevel(); return; }
        if (SpotCommand(id, repeat, settings) || CoverCommand(id, repeat, settings)) return;
        if (SkipSlots.Of(id) is { } skip) {
            // (A key pressed anew: where an earlier one was held going is not where this one goes.)
            if (!repeat) keyLead.Clear();
            if (motion && skip.Slot < settings.Get(AppSettings.SkipCount)) Skip(skip.Direction, settings.Get(AppSettings.SkipTimes[skip.Slot]));
            return;
        }
        switch (id) {
            case "previous": Navigate(-1); break;
            case "next": Navigate(1); break;
            case "play": if (motion && !repeat) TogglePause(); break;
            case "sceneBack": case "sceneForward": if (motion) StepScene(id == "sceneBack" ? -1 : 1, settings.Get(AppSettings.PictureStep), repeat); break;
            case "brighter": case "darker": ChangeBrightness(id == "brighter" ? 1 : -1, HeldStep(id, repeat, settings)); break;
            case "brightnessReset": if (!repeat) ToggleResetLook(); break;
            case "contrastDown": case "contrastUp": StepLook(1, id == "contrastUp" ? 1 : -1, id, repeat, settings); break;
            case "saturationDown": case "saturationUp": StepLook(2, id == "saturationUp" ? 1 : -1, id, repeat, settings); break;
            case "cooler": case "warmer": StepLook(3, id == "warmer" ? 1 : -1, id, repeat, settings); break;
            case "sharpen": if (!repeat) ToggleSharpen(); break;
            case "autoAdjust": if (!repeat) ToggleAutoLook(); break;
            case "brightnessStyle": if (!repeat) SwitchStyle(); break;
            case "speedReset": if (motion) SetSpeed(1); break;
            case "slower": case "faster": if (motion) SetSpeed(Math.Round(speed + (id == "faster" ? 0.1 : -0.1), 1)); break;
            case "double": if (motion && !repeat) SetSpeed(Math.Abs(speed - 2) < 0.001 ? 1 : 2); break;
            case "turnLeft": case "turnRight": Turn(id == "turnLeft" ? -1 : 1, repeat, settings.Get(AppSettings.RotateStep)); break;
            case "turn90": case "turn90left": if (!repeat) TurnQuarter(id == "turn90" ? 1 : -1); break;
            case "turnReset": ResetTurn(); break;
            case "zoomIn": case "zoomOut": SetZoom(id == "zoomIn" ? pose.Zoom * 1.2 : pose.Zoom / 1.2); break;
            case "zoomReset": if (!repeat) SetZoom(1); break;
            case "panLeft": PanBy(-1, 0); break;
            case "panRight": PanBy(1, 0); break;
            case "panUp": PanBy(0, -1); break;
            case "panDown": PanBy(0, 1); break;
            case "panReset": if (!repeat) PanBy(0, 0); break;
            case "volumeUp": case "volumeDown": if (motion && hasSound) SetVolume(Math.Round(volume / 5) * 5 + (id == "volumeUp" ? 5 : -5)); break;
            case "mute":
                if (!motion || !hasSound || repeat) break;
                muted = !muted;
                session.Set("mute", muted);
                Note(muted ? ViewerTexts.SoundOff.Now : ViewerTexts.VolumeNote.Format((int)volume));
                Publish();
                break;
            case "clearVoice": if (motion && !repeat) ToggleClearVoice(); break;
            case "subEarlier": case "subLater": case "subReset": if (motion) ShiftSubtitles(id == "subReset" ? 0 : id == "subEarlier" ? -0.5 : 0.5); break;
            case "audioEarlier": case "audioLater": case "audioReset": if (motion) ShiftSound(id == "audioReset" ? 0 : id == "audioEarlier" ? -0.1 : 0.1); break;
            case "makeCover": if (!repeat) MakeCover(); break;
            case "saveJpg": if (!repeat) SaveJpg(); break;
            case "partStart": case "partEnd": if (motion && !repeat) MarkPart(id == "partStart"); break;
            case "partCycle": if (motion && !repeat) CyclePart(); break;
            case "partClear": if (motion && !repeat) ClearPart(); break;
            case "partRepeat": if (motion && !repeat) TogglePartRepeat(); break;
            case "saveGif": if (motion && !repeat) SaveGif(); break;
            case "cutPart": if (motion && !repeat) CutPart(); break;
            case "removePart": if (motion && !repeat) DiscardPart(); break;
            case "cutOriginal": if (!repeat) { if (VideoOnScreen && area.Area != null && !BoxIsWholePhoto) CutBox(true); else if (!VideoOnScreen) CutOriginal(); } break;
            case "info": if (!repeat) ToggleInfo(); break;
            case "onTop": if (!repeat) Asked?.Invoke(new ViewerRequest(ViewerAsk.ToggleOnTop)); break;
            case "close": if (!repeat) Asked?.Invoke(new ViewerRequest(ViewerAsk.Close)); break;
            case "recycle": if (!repeat) AskToRecycle(); break;
            // Keys that keep their own job in every large view, and what only the controls window has.
            case "escape": Escape(repeat); break;
            case "enter": if (area.Editing) AreaEditing(false); break;
            case "selectRange": CutEntry(); break;
            case "edgeNumbers":
                if (!area.Editing) BeginEdges();
                AskAt(ViewerAsk.AreaSize, layout.Of(OsdHit.CropEdges));
                break;
            case "thumbnailBox":
                if (cover == null && area.Available) {
                    thumbnailBox = true;
                    AreaEditing(true);
                }
                break;
            case "areaEdit": BeginEdges(); break;
            case "areaLarge": ToggleAreaView(); break;
            case "areaClear": DeleteDrawnArea(); break;
            case "areaRestore": if (!UndoCutInstead(repeat) && !UndoLevelInstead(repeat)) RestoreArea(); break;
            case "levelLine": if (!repeat) ToggleLevel(); break;
            case "subtitlesShow": SetSubtitlesVisible(!subtitlesVisible); break;
            case "subBigger": case "subSmaller": ChangeSubtitleSize(id == "subBigger" ? 1 : -1); break;
            case "subSizeReset": ChangeSubtitleSize(0); break;
        }
    }

    void Navigate(int delta) {
        if (items.Count == 0) return;
        int to = index + delta;
        if (to < 0) { Note(ViewerTexts.FirstFile.Now); return; }
        if (to >= items.Count) { Note(ViewerTexts.LastFile.Now); return; }
        if (AskBeforeLeaving(() => Load(to))) return;
        Load(to);
    }

    /// <summary>Shows another file of the list (the window asks when the list itself changed).</summary>
    public void Show(int at) => session.Post(() => {
        if (at < 0 || at >= items.Count || at == index) return;
        if (AskBeforeLeaving(() => Load(at))) return;
        Load(at);
    });

    // Esc: one thing at a time, the old app's order: the large box view, then a drawn box (Ctrl+Z puts it back),
    // then drawing mode, and with nothing of that the large view closes (also from full screen).
    DrawnArea? deletedArea;

    void Escape(bool repeat) {
        if (repeat) return;
        if (area.Dragging) { CancelDrags(); return; }
        if (enlargedArea != null) { ToggleAreaView(); return; }
        if (area.Area != null) { DeleteDrawnArea(); return; }
        if (area.Editing) { AreaEditing(false); return; }
        // (A part being set on a video goes first: Esc stops [Set a part].)
        if (VideoOnScreen && part.Any) { ClearPart(); return; }
        Asked?.Invoke(new ViewerRequest(ViewerAsk.Close));
    }

    void RestoreArea() {
        if (deletedArea == null || area.Area != null || !area.Available) return;
        area.Restore(deletedArea);
        deletedArea = null;
        Note(ViewerTexts.AreaBack.Now);
        Publish();
    }
}
