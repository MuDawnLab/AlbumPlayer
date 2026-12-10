namespace AlbumPlayer.Core;

/// <summary>
/// The "where to cut" box as it is kept: a part of the upright picture, in the picture turned by <see cref="Turn"/>
/// degrees (the view's turn when the box was drawn). So the box sits still on the picture while it is zoomed and moved.
/// </summary>
public sealed record DrawnArea(RectD Fraction, double Turn) {
    /// <summary>Width over height in pixels, for a picture of this upright shape.</summary>
    public double Aspect(double upright) => Fraction.Height <= 0 ? 0 : Fraction.Width / Fraction.Height * upright;
    public CropFraction Crop => new(Fraction.X, Fraction.Y, Fraction.Width, Fraction.Height);
}

/// <summary>How the large view shows the picture right now, as the box needs it.</summary>
public readonly record struct AreaView(PointD Middle, SizeD Picture, double Turn, RectD Room) {
    public double Upright => Picture.Height <= 0 ? 0 : Picture.Width / Picture.Height;
    public bool Usable => Picture.Width > 0 && Picture.Height > 0;

    public static AreaView From(ViewLayout layout) => new(layout.Middle, layout.Picture, layout.Pose.Rotation, new RectD(0, 0, layout.Room.Width, layout.Room.Height));
}

public enum AreaGrip { None, New, Move, Corner, Edge }

/// <summary>What the pointer would do at a place: which grip, and which way it pulls on screen.</summary>
public enum AreaPointer { Cross, Move, Horizontal, Vertical, DiagonalDown, DiagonalUp }

/// <summary>
/// The "where to cut" box: its rules without any screen toolkit (the old app's CoverArea.cs, behavior unchanged:
/// eight grips, a side moves only that side, the reach of a grip is 11 px outward and at most half way inward, [✓ Done drawing]
/// sits beside the box, the outside is dimmed; what its line and its handles look like is <see cref="FrameLook"/>'s).
/// Whoever draws it (mpv's ASS here) and whoever handles the mouse use these same numbers.
/// All places are in pixels of the video area; <paramref name="scale"/> makes the grips' reach follow the screen
/// scale and "text and button size".
/// </summary>
public sealed class AreaModel {
    public const double GripReach = 11, Smallest = 12, TooSmall = 8;

    DrawnArea? area, before;
    AreaGrip grip;
    PointD pressAt, startMiddle, fixedCorner;
    SizeD startSize;
    int edgeX, edgeY;
    bool editing, available, enlarged, locked;
    double shape;

    /// <summary>Screen scale × "text and button size": grips reach this much further on a denser screen.</summary>
    public double Scale { get; set; } = 1;

    public DrawnArea? Area => area;
    public bool Editing => editing;
    public bool Dragging => grip != AreaGrip.None;
    public bool Available => available;
    public bool Enlarged => enlarged;
    public bool Locked => locked;
    /// <summary>The shape kept while "keep this shape" is on (width over height in pixels); 0 for none yet.</summary>
    public double Shape => shape;

    /// <summary>Raised when the box itself changed (drawn, moved, cleared).</summary>
    public event Action? Changed;
    /// <summary>The shape to start from when the lock is on and no shape was picked yet (the grid's cell, or the one kept last).</summary>
    public Func<double> KeptShape { get; set; } = () => 3.0 / 4;
    /// <summary>Called when a shape becomes the kept one, for whoever keeps it.</summary>
    public Action<double>? RememberShape { get; set; }

    double Reach => GripReach * Scale;
    double Least => Smallest * Scale;

    /// <summary>The large view says whether a box can be drawn now (a video, GIF or moving WebP is on).</summary>
    public void SetAvailable(bool value) {
        if (available == value) return;
        available = value;
        if (!value) {
            if (grip != AreaGrip.None) { area = before; grip = AreaGrip.None; }
            editing = false;
        }
    }

    public void StartEditing() { if (available && !enlarged) editing = true; }
    public void StopEditing(AreaView? view) { if (grip != AreaGrip.None) Release(view); editing = false; }
    public void SetEnlarged(bool on, AreaView? view) { if (on) StopEditing(view); enlarged = on; }
    public void Restore(DrawnArea? saved) { area = saved; Changed?.Invoke(); }

    public void Clear() {
        grip = AreaGrip.None;
        if (area == null) return;
        area = null;
        Changed?.Invoke();
    }

    // ----- screen places to the picture's parts and back -----

    static PointD Turned(PointD v, double degrees) => ViewLayout.Turn(v, degrees);

    public static DrawnArea FromScreen(AreaView v, PointD middle, SizeD size, double turn) {
        var inPicture = Turned(new PointD(middle.X - v.Middle.X, middle.Y - v.Middle.Y), -v.Turn);
        double w = size.Width / v.Picture.Width, h = size.Height / v.Picture.Height;
        double x = 0.5 + inPicture.X / v.Picture.Width, y = 0.5 + inPicture.Y / v.Picture.Height;
        return new DrawnArea(new RectD(x - w / 2, y - h / 2, w, h), turn);
    }

    /// <summary>The box on screen: its middle, its size, and how far it is tilted against the screen.</summary>
    public static (PointD Middle, SizeD Size, double Tilt) ToScreen(AreaView v, DrawnArea a) {
        var f = a.Fraction;
        var inPicture = new PointD((f.X + f.Width / 2 - 0.5) * v.Picture.Width, (f.Y + f.Height / 2 - 0.5) * v.Picture.Height);
        var turned = Turned(inPicture, v.Turn);
        return (new PointD(v.Middle.X + turned.X, v.Middle.Y + turned.Y), new SizeD(f.Width * v.Picture.Width, f.Height * v.Picture.Height), v.Turn - a.Turn);
    }

    static PointD Inside(RectD room, PointD p) => new(Math.Clamp(p.X, room.Left, room.Right), Math.Clamp(p.Y, room.Top, room.Bottom));

    // A box of this shape (width over height) as near as possible to the size asked for.
    static SizeD Shaped(double width, double height, double aspect) {
        if (aspect <= 0) return new SizeD(width, height);
        if (width >= height * aspect) height = width / aspect; else width = height * aspect;
        return new SizeD(width, height);
    }

    /// <summary>
    /// Which part of the box a point is on (local: from the box's middle, in its own turned frame): a corner, a
    /// side (anywhere along it), the inside, or nothing. x and y say which corner or side: -1, 0 or 1.
    /// </summary>
    public static AreaGrip GripAt(PointD local, SizeD size, double reach, out int x, out int y) {
        x = local.X < 0 ? -1 : 1;
        y = local.Y < 0 ? -1 : 1;
        double ax = Math.Abs(local.X), ay = Math.Abs(local.Y), hw = size.Width / 2, hh = size.Height / 2;
        bool side = ax <= hw + reach && ax >= hw - Math.Min(reach, hw / 2);
        bool end = ay <= hh + reach && ay >= hh - Math.Min(reach, hh / 2);
        if (side && end) return AreaGrip.Corner;
        if (side && ay <= hh) { y = 0; return AreaGrip.Edge; }
        if (end && ax <= hw) { x = 0; return AreaGrip.Edge; }
        x = y = 0;
        return ax <= hw && ay <= hh ? AreaGrip.Move : AreaGrip.None;
    }

    /// <summary>The pointer's shape at a place while drawing is on.</summary>
    public AreaPointer PointerAt(AreaView? view, PointD p) {
        if (!editing || view is not { Usable: true } v || area == null) return AreaPointer.Cross;
        var (middle, size, tilt) = ToScreen(v, area);
        var at = GripAt(Turned(new PointD(p.X - middle.X, p.Y - middle.Y), -tilt), size, Reach, out int x, out int y);
        if (at == AreaGrip.Move) return AreaPointer.Move;
        if (at == AreaGrip.None) return AreaPointer.Cross;
        var pull = Turned(new PointD(x, y), tilt);
        if (at == AreaGrip.Corner) return (pull.X < 0) == (pull.Y < 0) ? AreaPointer.DiagonalDown : AreaPointer.DiagonalUp;
        return Math.Abs(pull.X) >= Math.Abs(pull.Y) ? AreaPointer.Horizontal : AreaPointer.Vertical;
    }

    /// <summary>True when the press starts drawing, moving or resizing (the large view then holds the mouse).</summary>
    public bool Press(AreaView? view, PointD p) {
        if (!editing || view is not { Usable: true } v) return false;
        if (p.X < v.Room.Left || p.X > v.Room.Right || p.Y < v.Room.Top || p.Y > v.Room.Bottom) return false;
        before = area;
        pressAt = p;
        if (area != null) {
            var (middle, size, tilt) = ToScreen(v, area);
            startMiddle = middle;
            startSize = size;
            var at = GripAt(Turned(new PointD(p.X - middle.X, p.Y - middle.Y), -tilt), size, Reach, out int x, out int y);
            if (at == AreaGrip.Corner) fixedCorner = new PointD(-x * size.Width / 2, -y * size.Height / 2);
            else if (at == AreaGrip.Edge) { edgeX = x; edgeY = y; }
            if (at != AreaGrip.None) { grip = at; return true; }
        }
        if (area == null && locked) shape = KeptShape();   // a first box takes the latest kept shape
        grip = AreaGrip.New;
        return true;
    }

    public void Drag(AreaView? view, PointD p) {
        if (grip == AreaGrip.None || view is not { Usable: true } v) return;
        double kept = locked ? shape : 0;
        if (grip == AreaGrip.New) {
            p = Inside(v.Room, p);
            double w = Math.Abs(p.X - pressAt.X), h = Math.Abs(p.Y - pressAt.Y);
            if (w < 2 && h < 2) return;
            var size = Shaped(w, h, kept);
            var corner = new PointD(pressAt.X + (p.X < pressAt.X ? -size.Width : size.Width), pressAt.Y + (p.Y < pressAt.Y ? -size.Height : size.Height));
            area = FromScreen(v, new PointD((pressAt.X + corner.X) / 2, (pressAt.Y + corner.Y) / 2), size, v.Turn);
        } else if (grip == AreaGrip.Move) {
            var middle = Inside(v.Room, new PointD(startMiddle.X + p.X - pressAt.X, startMiddle.Y + p.Y - pressAt.Y));
            area = FromScreen(v, middle, startSize, area!.Turn);
        } else if (grip == AreaGrip.Corner) {
            double tilt = v.Turn - area!.Turn;
            var local = Turned(new PointD(p.X - startMiddle.X, p.Y - startMiddle.Y), -tilt);
            double w = Math.Max(Least, Math.Abs(local.X - fixedCorner.X)), h = Math.Max(Least, Math.Abs(local.Y - fixedCorner.Y));
            var size = Shaped(w, h, kept > 0 ? kept : 0);
            var far = new PointD(fixedCorner.X + (local.X < fixedCorner.X ? -size.Width : size.Width), fixedCorner.Y + (local.Y < fixedCorner.Y ? -size.Height : size.Height));
            var mid = Turned(new PointD((fixedCorner.X + far.X) / 2, (fixedCorner.Y + far.Y) / 2), tilt);
            area = FromScreen(v, new PointD(startMiddle.X + mid.X, startMiddle.Y + mid.Y), size, area.Turn);
        } else {
            // A side: the opposite side stays, so only the width (or only the height) changes. With the shape kept,
            // the other way follows around the middle, as in the cover editor.
            double tilt = v.Turn - area!.Turn;
            var local = Turned(new PointD(p.X - startMiddle.X, p.Y - startMiddle.Y), -tilt);
            double w = startSize.Width, h = startSize.Height, midX = 0, midY = 0;
            if (edgeX != 0) {
                double stay = -edgeX * w / 2;
                w = Math.Max(Least, Math.Abs(local.X - stay));
                if (kept > 0) h = w / kept;
                midX = stay + (local.X < stay ? -w / 2 : w / 2);
            } else {
                double stay = -edgeY * h / 2;
                h = Math.Max(Least, Math.Abs(local.Y - stay));
                if (kept > 0) w = h * kept;
                midY = stay + (local.Y < stay ? -h / 2 : h / 2);
            }
            var mid = Turned(new PointD(midX, midY), tilt);
            area = FromScreen(v, new PointD(startMiddle.X + mid.X, startMiddle.Y + mid.Y), new SizeD(w, h), area.Turn);
        }
    }

    public void Release(AreaView? view) {
        if (grip == AreaGrip.None) return;
        var was = grip;
        grip = AreaGrip.None;
        double upright = view?.Upright ?? 0;
        if (was == AreaGrip.New) {
            // A click (or the first click of a double-click) draws nothing: the box that was there stays.
            if (area == null || view is not { Usable: true } v) area = before;
            else {
                var (_, size, _) = ToScreen(v, area);
                if (size.Width < TooSmall * Scale || size.Height < TooSmall * Scale) area = before;
            }
        }
        if (area != null && upright > 0) area = KeepOnPicture(area, upright, locked ? shape : 0) ?? before;
        if (was == AreaGrip.New && area != null && locked && shape <= 0 && upright > 0) Keep(area.Aspect(upright));
        if (!Equals(before, area)) Changed?.Invoke();
    }

    /// <summary>A drag that ended without the button coming up here (another window came forward): as if let go.</summary>
    public void Cancel() {
        if (grip == AreaGrip.None) return;
        grip = AreaGrip.None;
        area = before;
    }

    /// <summary>
    /// Upright, a box reaching past the picture is cut to the picture (the black bands beside it are not part of
    /// it), keeping its shape when the shape is kept. A turned box is left as it is. Null when nothing of it is on
    /// the picture.
    /// </summary>
    public static DrawnArea? KeepOnPicture(DrawnArea a, double upright, double keepShape) {
        if (Math.Abs(a.Turn) > 0.01) return a;
        double left = Math.Max(0, a.Fraction.Left), top = Math.Max(0, a.Fraction.Top), right = Math.Min(1, a.Fraction.Right), bottom = Math.Min(1, a.Fraction.Bottom);
        double w = right - left, h = bottom - top;
        if (w < 0.002 || h < 0.002) return null;
        if (keepShape > 0 && upright > 0) {
            double want = keepShape / upright;   // width over height in parts of the picture
            if (w / h > want) { double fitted = h * want; left += (w - fitted) / 2; w = fitted; }
            else { double fitted = w / want; top += (h - fitted) / 2; h = fitted; }
        }
        return new DrawnArea(new RectD(left, top, w, h), a.Turn);
    }

    // ----- shape and exact numbers -----

    void Keep(double aspect) {
        if (aspect > 0 && !double.IsInfinity(aspect)) { shape = aspect; RememberShape?.Invoke(aspect); }
    }

    public void SetLocked(bool on, AreaView? view) {
        locked = on;
        if (!on) return;
        if (area != null && view is { } v && v.Upright > 0) Keep(area.Aspect(v.Upright));
        else shape = KeptShape();
    }

    /// <summary>Gives the box this shape (width over height in pixels) around its middle; with no box, one in the middle of what shows.</summary>
    public void SetShape(double aspect, AreaView? view) {
        if (!(aspect > 0) || double.IsInfinity(aspect)) return;
        Keep(aspect);
        if (view is not { Usable: true } v) return;
        PointD middle;
        SizeD size;
        double turn = v.Turn;
        if (area != null) { (middle, size, _) = ToScreen(v, area); turn = area.Turn; }
        else {
            // The part of the picture that shows: the picture's turned box, cut to the room.
            var box = ViewLayout.TurnedBox(v.Picture, v.Turn);
            double left = Math.Max(v.Room.Left, v.Middle.X - box.Width / 2), right = Math.Min(v.Room.Right, v.Middle.X + box.Width / 2);
            double top = Math.Max(v.Room.Top, v.Middle.Y - box.Height / 2), bottom = Math.Min(v.Room.Bottom, v.Middle.Y + box.Height / 2);
            if (right <= left || bottom <= top) { left = v.Room.Left; right = v.Room.Right; top = v.Room.Top; bottom = v.Room.Bottom; }
            middle = new PointD((left + right) / 2, (top + bottom) / 2);
            size = new SizeD((right - left) * 0.8, (bottom - top) * 0.8);
        }
        double h = size.Height, w = h * aspect;
        double fit = Math.Min(1, Math.Min(v.Room.Width * 0.96 / Math.Max(1, w), v.Room.Height * 0.96 / Math.Max(1, h)));
        var made = FromScreen(v, middle, new SizeD(w * fit, h * fit), turn);
        area = KeepOnPicture(made, v.Upright, aspect) ?? made;
        Changed?.Invoke();
    }

    /// <summary>Places the box by numbers: left, top, width and height in % of the picture.</summary>
    public void Place(double x, double y, double w, double h, AreaView? view) {
        if (double.IsNaN(x + y + w + h) || double.IsInfinity(x + y + w + h)) return;
        double turn = area?.Turn ?? view?.Turn ?? 0;
        w = Math.Max(0.5, w);
        h = Math.Max(0.5, h);
        if (Math.Abs(turn) <= 0.01) {
            w = Math.Min(100, w);
            h = Math.Min(100, h);
            x = Math.Clamp(x, 0, 100 - w);
            y = Math.Clamp(y, 0, 100 - h);
        }
        area = new DrawnArea(new RectD(x / 100, y / 100, w / 100, h / 100), turn);
        Changed?.Invoke();
    }

    /// <summary>
    /// Numbers typed into the place and size boxes; null for a box that was left empty or can't be read. Which
    /// box was typed in last decides which side follows when the shape is kept ('w' or 'h').
    /// </summary>
    public void ApplyNumbers(double? left, double? top, double? wide, double? tall, char changed, AreaView? view) {
        if (left == null && top == null && wide == null && tall == null) return;
        var now = area?.Fraction ?? new RectD(0.25, 0.25, 0.5, 0.5);
        double x = left ?? now.X * 100, y = top ?? now.Y * 100, w = wide ?? now.Width * 100, h = tall ?? now.Height * 100;
        if (locked && shape > 0 && view is { } v && v.Upright > 0) {
            double want = shape / v.Upright;
            if (changed == 'h') w = h * want; else if (changed == 'w') h = w / want;
            double over = Math.Max(w / 100, h / 100);
            if (over > 1) { w /= over; h /= over; }
        }
        Place(x, y, w, h, view);
    }

    // ----- what is drawn -----

    /// <summary>The corners of the box on screen, clockwise from its top left (in its own frame).</summary>
    public static PointD[] Corners(PointD middle, SizeD size, double tilt) {
        var corners = new PointD[4];
        int i = 0;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) {
            var at = Turned(new PointD(sx * size.Width / 2, sy * size.Height / 2), tilt);
            corners[i++] = new PointD(middle.X + at.X, middle.Y + at.Y);
        }
        return corners;
    }

    /// <summary>The corner or the side the pointer is on, or the one that is being pulled (drawn a little thicker).</summary>
    public FrameEdges HotAt(AreaView? view, PointD p) {
        if (!editing || area == null || view is not { Usable: true } v) return default;
        var (middle, size, tilt) = ToScreen(v, area);
        var local = Turned(new PointD(p.X - middle.X, p.Y - middle.Y), -tilt);
        int wayX = local.X < 0 ? -1 : 1, wayY = local.Y < 0 ? -1 : 1;
        if (grip == AreaGrip.Corner) return new FrameEdges(wayX, wayY);
        if (grip == AreaGrip.Edge) return edgeX != 0 ? new FrameEdges(wayX, 0) : new FrameEdges(0, wayY);
        if (grip != AreaGrip.None) return default;
        GripAt(local, size, Reach, out int x, out int y);
        return new FrameEdges(x, y);
    }

    /// <summary>The box's outer bounds on screen.</summary>
    public static RectD Bounds(PointD[] corners) {
        double left = corners.Min(c => c.X), right = corners.Max(c => c.X), top = corners.Min(c => c.Y), bottom = corners.Max(c => c.Y);
        return new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Where the row with [✓ Done drawing] goes: under the box in its middle, else above it, else inside its bottom right
    /// corner; out of the corner grip's reach. Null while it is not shown (not drawing, or the box is being dragged).
    /// </summary>
    public PointD? PlaceDone(RectD room, RectD bounds, SizeD button) {
        if (!editing || grip != AreaGrip.None) return null;
        double gap = Reach + 1 * Scale, edge = 4 * Scale;
        double x = Math.Max(room.Left + edge, Math.Min(room.Right - button.Width - edge, Math.Round(bounds.Left + (bounds.Width - button.Width) / 2)));
        double y = bounds.Bottom + gap;
        if (y + button.Height > room.Bottom - edge) {
            y = bounds.Top - gap - button.Height;
            if (y < room.Top + edge) y = Math.Max(room.Top + edge, Math.Min(room.Bottom - button.Height - edge, bounds.Bottom - gap - button.Height));
        }
        return new PointD(x, y);
    }

    /// <summary>
    /// The pose that shows the box as large as the room allows ("view the cut area large"): the box's middle in
    /// the middle of the room, turned the way the box was drawn.
    /// </summary>
    public static ViewPose PoseShowing(DrawnArea a, SizeD room, double uprightAspect) {
        var fit = ViewLayout.Fit(uprightAspect, room);
        if (fit.Width <= 0 || fit.Height <= 0) return ViewPose.Plain;
        double shownW = a.Fraction.Width * fit.Width, shownH = a.Fraction.Height * fit.Height;
        double zoom = Math.Min(ViewLayout.MaxZoom, Math.Min(room.Width / Math.Max(1, shownW), room.Height / Math.Max(1, shownH)));
        var center = Turned(new PointD((a.Fraction.X + a.Fraction.Width / 2 - 0.5) * fit.Width, (a.Fraction.Y + a.Fraction.Height / 2 - 0.5) * fit.Height), a.Turn);
        return new ViewPose(a.Turn, zoom, -center.X * zoom / room.Width, -center.Y * zoom / room.Height);
    }
}
