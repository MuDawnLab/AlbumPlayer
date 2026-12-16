using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

/// <summary>What a thumbnail is begun with in the large view. What is not said is taken from what shows.</summary>
public sealed record CoverStart {
    /// <summary>A thumbnail that is there already is being changed: its cut, turn and adjustments, and where its scene is.</summary>
    public bool Existing { get; init; }
    public CropFraction Crop { get; init; }
    public double Turn { get; init; }
    public AdjustValues Adjust { get; init; }
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public double? SceneMs { get; init; }
    /// <summary>The view was opened for this: with no scene said, the usual one of a video, and nothing is played.</summary>
    public bool Alone { get; init; }
}

/// <summary>The thumbnail being made in the large view, as the column beside the picture shows it.</summary>
public sealed record CoverNow(CropFraction Crop, double Turn, double Aspect, bool Locked, bool Still, bool CanUndo, bool Dragging, bool Unsaved, int Width, int Height) {
    public CoverPlan Plan => CoverPlan.From(Width, Height, Crop, Turn);
    /// <summary>The person has said what is in the frame: a box was drawn, the view was turned or zoomed, or the frame was
    /// moved. (False: it is the frame everything begins with.)</summary>
    public bool Framed { get; init; }
    /// <summary>The scene that stood still when the video was last played on; null: not since the thumbnail was begun.</summary>
    public double? LeftMs { get; init; }
}

// Making a thumbnail in the large view, in the same player. The frame's rules are the old cover window's (CropFrame):
// the player is only told to draw the picture where the frame says.
public sealed partial class ViewerEngine {
    sealed class Making(CoverStart start, CropFrame frame) {
        public readonly CoverStart Start = start;
        public readonly CropFrame Frame = frame;
        public required ViewPose Pose;
        public required Look Look;
        public required DrawnArea? Area;
        public required bool Drawing, Playing;
        public required double PositionMs, Turn;
        // It began as a box that was drawn, or as the view was turned and zoomed; and what it began as.
        public bool Framed;
        public (CropFraction Crop, double Turn) First;
        // The video was stopped by the person, or a scene was chosen from the list, and nothing has moved since: as many moves
        // had been made then as now. (Steps and skips move; what they come to is not kept by itself.)
        public int StopMoves = -1;
        public double? LeftMs;
        // What was saved last (or what a thumbnail being changed was); null for a new one never saved.
        public (CropFraction, double, AdjustValues, AdjustSpots)? Kept;
        public bool SceneMoved;
        public CropFrame.State? BeforeReset;
        // The frame as a line drawn to level the picture, or a pull of the turn's bar, left it (Ctrl+Z goes back to BeforeReset while
        // it is so). Slid: it was the bar. SlideFrom: where the bar's pull (or roll) that is going on began.
        public CropFrame.State? LevelAfter, SlideFrom;
        public bool Slid;
        public bool Resizing;
        public FrameEdges Held;
        public PointD Last;
    }

    // The picture a thumbnail is made from, as the thumbnail stood with it: what is gone back to.
    sealed record PictureStep(ViewerItem Item, CropFrame.State Frame, bool LockShape, Look Look, (CropFraction, double, AdjustValues, AdjustSpots)? Kept, bool Unsaved);
    // Another picture is on its way. To: the one before comes back, as it was; null: a new one, that takes the place of From.
    // Unread: the one that was to come could not be shown, and From is back.
    sealed record PictureSwap(PictureStep From, PictureStep? To, bool Unread = false);

    Making? cover;
    CoverStart? coverWanted;
    // The pictures before the one that is on, the last one last (Ctrl+Z), and the change that is on its way.
    readonly List<PictureStep> pictures = new();
    PictureSwap? swapping;
    double coverWaitUntil;
    // A move to another scene is on its way; and the moment that was asked for, with the one that came of it.
    bool refreshAgain;
    double seekSince;
    double askedMs = -1, cameMs = -1;
    Action? afterSeek, pictureAfterSeek;
    int moves;

    bool Seeking => seekSince > 0 && Now - seekSince < 4000;

    void SeekBegun(double? exactMs) {
        moves++;
        seekSince = Now;
        askedMs = exactMs ?? -1;
        cameMs = -1;
        if (cover != null) cover.SceneMoved = true;
    }

    void SeekEnded() {
        seekSince = 0;
        if (askedMs >= 0) {
            long mine = serial;
            session.Get("time-pos", value => { if (mine == serial && value is double seconds) cameMs = seconds * 1000; });
        }
        var then = afterSeek;
        afterSeek = null;
        then?.Invoke();
        PictureNow();
    }

    void PictureNow() {
        var picture = pictureAfterSeek;
        pictureAfterSeek = null;
        picture?.Invoke();
    }

    /// <summary>Goes to exactly this scene of the video and stands still on it. <paramref name="keeps"/>: the person chose it
    /// from the list of scenes (it is one of those that are kept; see <see cref="CoverPicture"/>).</summary>
    public void GoToScene(double ms, bool keeps = false, string? forVideo = null, Action<bool>? jumped = null) => session.Post(() => {
        if (!Motion || forVideo != null && (!loaded || coverShown != null || (uint)index >= (uint)items.Count ||
            !string.Equals(forVideo, madeShown?.Path ?? items[index].Path, StringComparison.Ordinal))) {
            jumped?.Invoke(false);
            return;
        }
        bool played = !paused;
        if (played) TogglePause();
        if (played || Math.Abs(positionMs - ms) > 0.01) SeekTo(ms);
        if (cover is { } made && keeps) made.StopMoves = moves;
        jumped?.Invoke(true);
    });

    /// <summary>The view is opened to make a thumbnail: it begins with the first scene (called before the file is opened).</summary>
    public void CoverWanted(CoverStart start) => session.Post(() => coverWanted = start);

    /// <summary>Begins a thumbnail of what shows. The answer (false: nothing to make one from) comes on the worker.</summary>
    public void BeginCover(CoverStart start, Action<bool> begun) => session.Post(() => begun(StartCover(start)));

    // The first scene of a view opened for a thumbnail is up, and its size (and a video's length) is known.
    void TryWantedCover(Action<double> due) {
        if (coverWanted is not { } start || !firstScene || failed || uprightAspect <= 0 || size.Width <= 0) return;
        if (!isImage && durationMs <= 0) {
            if (coverWaitUntil == 0) coverWaitUntil = Now + 800;
            if (Now < coverWaitUntil) { due(coverWaitUntil); return; }
        }
        coverWanted = null;
        StartCover(start);
    }

    bool StartCover(CoverStart start) {
        if (cover != null) return true;
        if (index >= items.Count || !firstScene || failed || uprightAspect <= 0 || size.Width <= 0 || pixelWidth <= 0 || coverShown != null) {
            Note(CoverTexts.NothingToCover.Now);
            return false;
        }
        if (drag != Drag.None) CancelDrags();
        if (enlargedArea != null) ToggleAreaView();
        SpotMode(false);
        // (Esc or a turn in the middle of being held: what was set by it stays.)
        turning = false;
        bool moved = turn != 0 || Math.Abs(pose.Rotation) > 0.01 || pose.Zoom > 1.001;
        var box = area.Area;
        var frame = new CropFrame(pixelWidth, pixelHeight) { LockShape = true };
        var made = new Making(start, frame) {
            Pose = pose, Look = LookNow, Area = box, Drawing = area.Editing, Playing = Motion && !paused && !start.Alone, PositionMs = positionMs, Turn = 0,
        };
        FrameSettings(frame);
        area.StopEditing(AreaViewNow);
        if (Motion && !paused) TogglePause();
        frame.Reset();
        var swap = swapping;
        swapping = null;
        if (swap is { To: { } back }) { frame.Set(back.Frame); frame.LockShape = back.LockShape; }
        // (Another picture: as much of it as the same shape takes in. Where the cut was in the one before says nothing about it.)
        else if (swap != null) { frame.FillShape(swap.From.Frame.Aspect); frame.LockShape = swap.From.LockShape; }
        else if (start.Existing) frame.Set(start.Crop, start.Turn);
        else if (box != null) frame.Set(box.Crop, box.Turn);
        else if (moved) frame.Set(View.VisibleCrop(), pose.Rotation);
        else frame.FillShape(9.0 / 16);   // a new thumbnail starts at 9:16
        made.Turn = frame.Rotation;
        made.Framed = !start.Existing && (box != null || moved);
        made.First = (frame.Fraction, frame.Rotation);
        // (The adjustments stay with another picture; the spots were drawn on the one before.)
        if (swap != null) SetLook(swap.To?.Look ?? swap.From.Look with { Spots = AdjustSpots.None });
        else if (start.Existing) SetLook(new Look(Light.Level(start.Adjust.Brightness), Light.Style(start.Adjust.Brightness), start.Adjust, start.Spots));
        if (Motion) {
            double? to = start.SceneMs ?? (start.Alone ? (durationMs > 3000 ? Math.Min(durationMs * 0.1, 60000) : 0) : null);
            if (to is { } ms && (start.Alone || Math.Abs(ms - positionMs) > 0.5)) SeekTo(ms);
            else if (to is { } same) { askedMs = same; cameMs = positionMs; }
        }
        cover = made;
        made.StopMoves = moves;
        // (Opened for this, it is stopped right after its first picture, and goes to its scene. A file opened paused
        // would go on showing that picture as it first drew it. It is drawn anew a moment later, and once more when
        // the sound is there too.)
        if (start.Alone && Motion) { refreshAt = Now + 250; refreshAgain = true; }
        if (swap != null) {
            made.Kept = (swap.To ?? swap.From).Kept;
            made.SceneMoved = swap.To?.Unsaved ?? true;
            if (swap.To == null) pictures.Add(swap.From);
            else if (!swap.Unread && pictures.Count > 0) pictures.RemoveAt(pictures.Count - 1);
            Note((swap.Unread ? CoverTexts.OtherUnread : swap.To == null ? CoverTexts.OtherCame : CoverTexts.OtherBack).Now);
        } else if (start.Existing) made.Kept = Token(made);
        SetHot(OsdHit.None);
        ApplyPose();
        Publish();
        return true;
    }

    /// <summary>Another picture in place of the one the thumbnail is made from (a picture made outside): the adjustments and
    /// the shape stay, where it is cut is set anew, and the spots, which were drawn on the one before, go. Ctrl+Z brings the one
    /// before back as it was. A picture that can't be shown changes nothing.</summary>
    public void OtherPicture(ViewerItem to) => session.Post(() => {
        if (cover is { } made && made.Start.Alone && isImage) Swap(made, to, new PictureSwap(StepOf(made), null));
    });

    void UndoPicture() {
        if (cover is { } made && pictures.Count > 0) Swap(made, pictures[^1].Item, new PictureSwap(StepOf(made), pictures[^1]));
    }

    PictureStep StepOf(Making made) => new(items[index], made.Frame.Now, made.Frame.LockShape, LookNow, made.Kept, made.SceneMoved);

    void Swap(Making made, ViewerItem to, PictureSwap how) {
        if (letGo || covering > 0 || index >= items.Count || swapping != null) return;
        if (drag != Drag.None) CancelDrags();
        swapping = how;
        coverWanted = made.Start;
        items = [to];
        Load(0, first: true);
    }

    // The picture that was to come can't be shown: the one that was on is back.
    bool SwapFailed() {
        if (swapping is not { Unread: false } swap) { swapping = null; return false; }
        swapping = new PictureSwap(swap.From, swap.From, Unread: true);
        items = [swap.From.Item];
        Load(0, first: true);
        return true;
    }

    (CropFraction, double, AdjustValues, AdjustSpots) Token(Making made) => (made.Frame.Fraction, made.Frame.Rotation, FullAdjust, Spots);

    void FrameSettings(CropFrame frame) {
        var s = host.Settings();
        frame.StillPicture = !s.UiFlag("cropZoom");
        frame.SnapPixels = s.Get(AppSettings.SnapPixels);
        frame.PinTopOnWheel = s.Get(AppSettings.PinTopOnWheel);
        frame.WheelFactor = 1 + s.Get(AppSettings.FrameWheel) / 100.0;
        frame.GridCell = s.CellShape;
    }

    bool CoverUnsaved => cover is { } c && (c.Kept is not { } kept || c.SceneMoved || kept != Token(c));

    CoverNow? CoverStatus => cover is not { } c ? null : new CoverNow(c.Frame.Fraction, c.Frame.Rotation, c.Frame.Aspect, c.Frame.LockShape, c.Frame.StillPicture,
        c.BeforeReset != null, drag == Drag.Frame, CoverUnsaved, (int)pixelWidth, (int)pixelHeight) { Framed = c.Framed || Moved(c), LeftMs = c.LeftMs };

    static bool Moved(Making c) {
        var (was, now) = (c.First.Crop, c.Frame.Fraction);
        return Math.Abs(c.Frame.Rotation - c.First.Turn) > 0.01 || Math.Abs(was.X - now.X) + Math.Abs(was.Y - now.Y) + Math.Abs(was.Width - now.Width) + Math.Abs(was.Height - now.Height) > 1e-6;
    }

    DrawnArea? CoverBox => cover is not { } c ? null : new DrawnArea(new RectD(c.Frame.Fraction.X, c.Frame.Fraction.Y, c.Frame.Fraction.Width, c.Frame.Fraction.Height), c.Frame.Rotation);

    // The bar has a strip of its own under the picture, so the frame's bottom edge can be reached and the scene chosen
    // while the frame is on. (In a window the room above the bar has it already.)
    double CoverBar { get { double bar = OsdRenderer.BarHeightFor(scale); return Band > 0 ? 0 : size.Height > bar * 2 ? bar : 0; } }

    void PoseFromFrame(Making made) {
        var frame = made.Frame;
        var room = Room;
        frame.SetView(room.Width / scale, (room.Height - CoverBar) / scale);
        var (big, middle) = frame.PicturePlace();
        var fit = View.UprightFit;
        if (fit.Width <= 0) return;
        pose = new ViewPose(frame.Rotation, frame.PictureWidth * big * scale / fit.Width,
            (middle.X * scale - room.Width / 2) / room.Width, (middle.Y * scale - room.Height / 2) / room.Height);
        turn = (((int)Math.Round(frame.Rotation) % 360) + 360) % 360;
    }

    RectD FrameOnScreen(Making made) {
        var r = made.Frame.Frame;
        return new RectD(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale);
    }

    PointD Units(PointD p) => new(p.X / scale, p.Y / scale);

    /// <summary>The frame of the thumbnail moved, or what is put on it changed, with each step of a drag too (the status is
    /// said only now and then meanwhile). Raised on the worker: whoever takes it must be quick.</summary>
    public event Action<CoverNow, AdjustValues, AdjustSpots>? CoverMoved;

    void SayCoverMoved() { if (CoverMoved is { } told && CoverStatus is { } now) told(now, FullAdjust, SpotsNow); }

    void FrameChanged() {
        if (cover == null) return;
        ApplyPose();
        dirty = true;
        SayCoverMoved();
        if (drag != Drag.Frame) Publish();
    }

    // ----- the mouse on the frame -----

    void FramePressed(PointD p) {
        var made = cover!;
        var at = Units(p);
        var edges = made.Frame.EdgesAt(at);
        made.Resizing = edges.Any;
        made.Held = edges;
        made.Last = at;
        if (edges.Any) made.Frame.BeginResize(edges, at); else made.Frame.BeginDrag();
        drag = Drag.Frame;
        dirty = true;
        Publish();
    }

    void FrameDragged(PointD p) {
        var made = cover!;
        var at = Units(p);
        if (made.Resizing) made.Frame.Resize(at); else made.Frame.Drag(at.X - made.Last.X, at.Y - made.Last.Y);
        made.Last = at;
        FrameChanged();
    }

    void FrameReleased() {
        cover?.Frame.EndResize();
        dirty = true;
        Publish();
    }

    // The frame's handle that is drawn thicker: the one held, or the one the pointer is on.
    FrameEdges FrameHot(Making made) =>
        drag == Drag.Frame ? made.Held : drag == Drag.None && pointerInside && hot == OsdHit.None && !leveling ? made.Frame.EdgesAt(Units(pointer)) : default;

    HostCursor FrameCursor(PointD p) {
        var e = cover!.Frame.EdgesAt(Units(p));
        return e.Corner ? (e.X == e.Y ? HostCursor.SizeNWSE : HostCursor.SizeNESW) : e.X != 0 ? HostCursor.SizeWE : e.Y != 0 ? HostCursor.SizeNS : HostCursor.SizeAll;
    }

    // ----- what the column and the keys do to the frame -----

    void OnFrame(Action<Making> change, bool byHand = true) => session.Post(() => {
        if (cover is not { } made) return;
        // (What the column does to the frame ends the drawing of spots: the old app's buttons folded it away first.)
        SpotMode(false);
        change(made);
        if (byHand) made.BeforeReset = null;
        FrameChanged();
    });

    public void FrameLock(bool on) => OnFrame(c => c.Frame.LockShape = on, byHand: false);
    /// <summary>The picture stays still and the frame moves over it, or the picture zooms with the frame.</summary>
    public void FrameStill(bool on) => OnFrame(c => c.Frame.StillPicture = on, byHand: false);
    public void FrameFit() => OnFrame(c => c.Frame.FitToWindow(), byHand: false);
    public void FrameWhole() => OnFrame(c => c.Frame.WholePicture());
    public void FrameFill(int cells) => OnFrame(c => c.Frame.FillShape(CoverShapes.Cells(host.Settings().CellShape, cells)));
    public void FrameAspect(double aspect) => OnFrame(c => c.Frame.SetAspect(aspect));
    public void FrameTurn(double degrees) => OnFrame(c => c.Frame.SetRotation(degrees));
    public void FrameTurnBy(double degrees) => OnFrame(c => c.Frame.SetRotation(c.Frame.Rotation + degrees));
    public void FrameQuarter(int direction) => OnFrame(c => Quarter(c, direction));

    static void Quarter(Making c, int direction) => c.Frame.SetRotation(direction > 0
        ? Math.Floor((c.Frame.Rotation + 0.05) / 90) * 90 + 90 : Math.Ceiling((c.Frame.Rotation - 0.05) / 90) * 90 - 90);

    /// <summary>[Reset]: the whole picture, upright; pressed again, back as it was.</summary>
    public void FrameReset() => OnFrame(c => {
        if (c.BeforeReset is { } back) { c.BeforeReset = null; c.Frame.Set(back); return; }
        var before = c.Frame.Now;
        c.Frame.Reset();
        if (before != c.Frame.Now) c.BeforeReset = before;
    }, byHand: false);

    /// <summary>The frame by numbers: left, top, width and height in % of the picture. With the shape kept, the side
    /// that was not typed follows.</summary>
    public void FrameNumbers(double? left, double? top, double? wide, double? tall, char changed) => OnFrame(c => {
        var now = c.Frame.Fraction;
        double x = left ?? now.X * 100, y = top ?? now.Y * 100, w = Math.Max(0.5, wide ?? now.Width * 100), h = Math.Max(0.5, tall ?? now.Height * 100);
        if (!double.IsFinite(x + y + w + h)) return;
        double want = c.Frame.Aspect / c.Frame.PictureAspect;
        if (changed == 'w' && c.Frame.LockShape) h = w / want;
        else if (changed == 'h' && c.Frame.LockShape) w = h * want;
        if (Math.Abs(c.Frame.Rotation) < 0.05) {
            double over = Math.Max(1, Math.Max(w, h) / 100);
            w /= over;
            h /= over;
            x = Math.Clamp(x, 0, 100 - w);
            y = Math.Clamp(y, 0, 100 - h);
        }
        // (A shape no thumbnail can have is not taken.)
        double shape = w / h * c.Frame.PictureAspect;
        if (Math.Abs(CoverShapes.Limit(shape) - shape) > 1e-6) return;
        c.Frame.Set(new CropFraction(x / 100, y / 100, w / 100, h / 100), c.Frame.Rotation);
    });

    // A command while a thumbnail is being made; false: it does what it always does.
    bool CoverCommand(string id, bool repeat, SettingsSnapshot settings) {
        if (cover is not { } made) return false;
        var frame = made.Frame;
        double step = settings.Get(AppSettings.RotateStep);
        switch (id) {
            case "makeCover": if (!repeat) Asked?.Invoke(new ViewerRequest(ViewerAsk.SaveCover)); return true;
            case "escape":
                if (repeat) return true;
                if (drag != Drag.None) CancelDrags(); else Asked?.Invoke(new ViewerRequest(ViewerAsk.CancelCover));
                return true;
            case "recycle": if (!repeat) Note(FileTexts.CoverBeingMade.Now); return true;
            case "areaRestore": if (!repeat && !UndoFrameLevel(made)) UndoPicture(); return true;
            case "enter": case "areaEdit": case "areaLarge": case "areaClear": return true;
            case "turnLeft": case "turnRight": {
                double now = Now;
                if (repeat && now < turnRestsUntil) return true;   // a held key rests at a quarter turn
                int way = id == "turnRight" ? 1 : -1;
                double quarter = way > 0 ? Math.Floor((frame.Rotation + 0.05) / 90) * 90 + 90 : Math.Ceiling((frame.Rotation - 0.05) / 90) * 90 - 90, to = frame.Rotation + way * step;
                if (way > 0 ? to >= quarter : to <= quarter) { to = quarter; turnRestsUntil = now + 450; }
                frame.SetRotation(to);
                break;
            }
            case "turn90": case "turn90left": if (repeat) return true; Quarter(made, id == "turn90" ? 1 : -1); break;
            case "turnReset": frame.SetRotation(0); break;
            case "zoomIn": frame.ZoomBy(1); break;
            case "zoomOut": frame.ZoomBy(-1); break;
            case "zoomReset": frame.FitToWindow(); FrameChanged(); return true;
            case "panLeft": Shift(-1, 0); break;
            case "panRight": Shift(1, 0); break;
            case "panUp": Shift(0, -1); break;
            case "panDown": Shift(0, 1); break;
            case "panReset": frame.Set(frame.Now with { MiddleX = frame.PictureWidth / 2, MiddleY = frame.PictureHeight / 2 }); break;
            default: return false;
        }
        if (id.StartsWith("turn", StringComparison.Ordinal)) Note(frame.Rotation == 0 ? ViewerTexts.RotationNormal.Now : ViewerTexts.RotationNote.Format(frame.Rotation.ToString("0.#", L.Culture)));
        made.BeforeReset = null;
        FrameChanged();
        return true;

        void Shift(int x, int y) {
            frame.BeginDrag();
            frame.Drag(x * frame.View.Width / 10, y * frame.View.Height / 10);
        }
    }

    // ----- the scene it is made from -----

    /// <summary>
    /// What the thumbnail is made of right now: the scene on screen (upright, nothing put on it; none for a photo),
    /// the cut, the turn, the adjustments. A scene on its way is waited for; a video that plays is held for the
    /// moment it takes. Null when it could not be had. Answered on a worker.
    /// </summary>
    public void CoverScene(bool stillOnly, Action<CoverShot?> done) => session.Post(() => TakeCover(stillOnly, done));

    void TakeCover(bool stillOnly, Action<CoverShot?> done) {
        if (cover is not { } made || index >= items.Count || !loaded || failed) { done(null); return; }
        if (Motion && Seeking) {
            // (One save waits at most; the column's buttons are off meanwhile.)
            afterSeek?.Invoke();
            afterSeek = () => TakeCover(stillOnly, done);
            return;
        }
        var token = Token(made);
        string path = items[index].Path;
        var (crop, turned, look, spotsNow) = token;
        coverToken = token;
        coverMoved = made.SceneMoved;
        covering++;
        ShowWork();
        if (!Motion || stillOnly) { made.SceneMoved = false; done(new CoverShot(path, null, crop, turned, look, spotsNow, null, 0)); return; }
        bool playing = !paused;
        if (playing) TogglePause(byPerson: false);
        made.SceneMoved = false;
        long mine = serial;
        double aspect = uprightAspect, length = durationMs;
        int stored = metaRotate;
        session.Get("time-pos", value => {
            if (mine != serial) { done(null); return; }
            if (value is double seconds) positionMs = seconds * 1000;
            double at = positionMs;
            // The moment that was asked for stays the moment that is kept, when this is the scene that came of it.
            double kept = askedMs >= 0 && cameMs >= 0 && Math.Abs(cameMs - at) < 0.5 && Math.Abs(cameMs - askedMs) < Math.Max(60, frameMs * 1.5) ? askedMs : at;
            // The scene itself comes from the second player, read plainly, whatever the one on screen draws with: the
            // same dots as a thumbnail has always been made of (hardware decoding gives them a shade different).
            Source.Exact(playAddress, playOptions, kept, exact => { if (exact != null) Take(exact); else session.Post(() => OwnScene(Take)); });

            void Take(RawFrame? frame) {
                session.Post(() => { if (playing && mine == serial && cover == made && paused) { bool m = made.SceneMoved; TogglePause(byPerson: false); made.SceneMoved = m; } });
                if (frame == null) { done(null); return; }
                Task.Run(() => {
                    CoverShot? shot = null;
                    try { shot = new CoverShot(path, kept, crop, turned, look, spotsNow, FrameWork.Upright(frame, aspect, stored), length); }
                    catch (Exception problem) { ErrorLog.Quiet(problem); }
                    done(shot);
                });
            }
        });
    }

    /// <summary>The scene that stands still on screen, upright and with nothing put on it, no longer than this on its long
    /// side (the small grid of the thumbnail column), with its own moment: going there shows that very scene again. It comes
    /// from the second player, so what shows is not disturbed. With it: is it one that is to be kept (the one the thumbnail was
    /// begun with, one the video was stopped on, one chosen from the list)? Null for a photo, while the video plays, or when it
    /// could not be had. Answered on a worker.</summary>
    public void CoverPicture(int longest, Action<RawFrame?, bool> done) => session.Post(() => TakePicture(longest, done));

    void TakePicture(int longest, Action<RawFrame?, bool> done) {
        if (cover is not { } made || index >= items.Count || !loaded || failed || !Motion || !paused) { done(null, false); return; }
        // (A scene on its way is waited for: the moment that is told is the one of the scene that shows.)
        if (Seeking) {
            PictureNow();
            pictureAfterSeek = () => TakePicture(longest, done);
            return;
        }
        bool keep = made.StopMoves == moves;
        long mine = serial;
        double aspect = uprightAspect;
        int stored = metaRotate;
        session.Get("time-pos", value => {
            if (mine != serial) { done(null, false); return; }
            double at = value is double seconds ? seconds * 1000 : positionMs;
            Source.Sized(playAddress, playOptions, at, longest, frame => Task.Run(() => {
                RawFrame? upright = null;
                try { if (frame != null) upright = FrameWork.Upright(frame, aspect, stored); }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
                done(upright, keep);
            }));
        });
    }

    (CropFraction, double, AdjustValues, AdjustSpots) coverToken;
    bool coverMoved;

    /// <summary>How the save went (any thread): what the corner says, and whether a thumbnail was written.</summary>
    public void CoverTaken(string? says, bool written) => session.Post(() => {
        if (--covering <= 0) covering = 0;
        ShowWork();
        if (cover is { } made) {
            if (written) made.Kept = coverToken;
            else made.SceneMoved |= coverMoved;
            Publish();
        }
        if (says != null) Note(says);
    });

    // ----- the end of it -----

    /// <summary>The thumbnail is saved, or given up: the view is what it was. Given up (or another thumbnail was
    /// changed), everything the column changed goes back; saved, what was watched goes on from where it is.</summary>
    public void EndCover(bool saved) => session.Post(() => FinishCover(saved));

    void FinishCover(bool saved) {
        if (cover is not { } made) return;
        SpotMode(false);
        if (drag is Drag.Frame or Drag.Level) { drag = Drag.None; host.Video.DropCapture(); }
        leveling = false;
        cover = null;
        afterSeek?.Invoke();
        afterSeek = null;
        PictureNow();
        bool back = !saved || made.Start.Existing;
        pose = made.Pose;
        var frame = made.Frame;
        if (!back && Math.Abs(frame.Rotation - made.Turn) > 0.05) pose = pose with { Rotation = frame.Rotation };
        turn = (((int)Math.Round(pose.Rotation) % 360) + 360) % 360;
        if (back) {
            SetLook(made.Look);
            lookBefore = lookAfter = autoBefore = autoAfter = null;
            if (made.Drawing) area.StartEditing();
            if (Motion && (made.SceneMoved || Math.Abs(positionMs - made.PositionMs) > 0.5)) SeekTo(made.PositionMs);
        } else if (made.Area != null) area.Restore(new DrawnArea(new RectD(frame.Fraction.X, frame.Fraction.Y, frame.Fraction.Width, frame.Fraction.Height), frame.Rotation));
        if (Motion && paused == made.Playing) TogglePause();
        ApplyPose();
        dirty = true;
        Publish();
    }

    /// <summary>The answer to "the thumbnail is not saved" (the window has saved it already when it was to be saved):
    /// go on to what was about to happen, or stay.</summary>
    public void AnswerCover(bool leave, bool saved) => session.Post(() => {
        var then = pendingLeave;
        pendingLeave = null;
        if (!leave || then == null) return;
        FinishCover(saved);
        if (!AskBeforeLeaving(then)) then();
    });
}
