namespace AlbumPlayer.Core;

/// <summary>Which edges of the frame the pointer holds: -1 left or top, 1 right or bottom, 0 neither.</summary>
public readonly record struct FrameEdges(int X, int Y) {
    public bool Any => X != 0 || Y != 0;
    public bool Corner => X != 0 && Y != 0;
}

/// <summary>
/// The frame of a thumbnail being made: which part of a picture becomes the cover, and where that frame and the picture
/// sit in the window. The rules without any screen toolkit (the old app's CropSurface, behavior unchanged): a new
/// cover starts as the whole picture; the frame's edges and corners can be pulled into any shape from 1:5 to 5:1;
/// "keep this shape" changes only the size; the picture stays still under the frame unless "zoom the picture with
/// the frame" is on; the frame sticks to the picture's edges when it comes near them; the wheel changes the size
/// with the frame's top line staying on the same spot of the picture.
/// Places are in the picture's own pixels (upright, before the person's turn); the frame itself is upright on
/// screen and the picture turns under it.
/// </summary>
public sealed class CropFrame {
    public const double MaxZoom = 64, RotationStep = 0.1;
    /// <summary>Room around the frame for its handles, and how near an edge the pointer grabs it (window units).</summary>
    public const double Room = 40, Grab = 9;

    double imageW, imageH;
    double aspect, zoom = 1, centerX, centerY;
    double dragX, dragY;
    double? snappedX, snappedY;
    double viewW, viewH, viewScale, viewMidX, viewMidY;
    bool viewSet, still = true;

    /// <summary>The frame moved, changed size or shape, or the picture under it changed.</summary>
    public event Action? Changed;

    public CropFrame(double pictureWidth, double pictureHeight) {
        imageW = Math.Max(1, pictureWidth);
        imageH = Math.Max(1, pictureHeight);
        Reset();
    }

    // ----- settings of the frame -----

    /// <summary>On: pulling edges and corners keeps the shape and changes only the size.</summary>
    public bool LockShape { get; set; }
    /// <summary>How many window units from an edge of the picture the frame starts to stick (0: never). It lets go 1.5 times as far.</summary>
    public double SnapPixels { get; set; } = 20;
    /// <summary>The wheel keeps the frame's top line on the same spot of the picture.</summary>
    public bool PinTopOnWheel { get; set; } = true;
    /// <summary>One notch of the wheel changes the size by this factor.</summary>
    public double WheelFactor { get; set; } = 1.07;
    /// <summary>The grid's cell shape: a shape pulled very near it settles on it.</summary>
    public double GridCell { get; set; } = 0.75;

    /// <summary>The picture stays still and the frame moves over it (the usual way). Off: the frame always fills
    /// the middle of the view and the picture zooms with it.</summary>
    public bool StillPicture {
        get => still;
        set { if (still == value) return; still = value; viewSet = false; Changed?.Invoke(); }
    }

    // ----- what it is -----

    public double PictureWidth => imageW;
    public double PictureHeight => imageH;
    public double PictureAspect => imageW / imageH;
    /// <summary>Width over height of the cover being cut.</summary>
    public double Aspect => aspect;
    public double Zoom => zoom;
    /// <summary>The person's turn, -180..180 in tenths of a degree.</summary>
    public double Rotation { get; private set; }
    public double MiddleX => centerX;
    public double MiddleY => centerY;

    double BaseWidth => Math.Min(imageW, imageH * aspect);
    bool Sideways => Math.Abs(Rotation) == 90;
    public double MinZoom => BaseWidth / (2 * Math.Max(imageW, imageH * aspect));
    /// <summary>The cover's size in the picture's pixels.</summary>
    public double CutWidth => BaseWidth / zoom;
    public double CutHeight => CutWidth / aspect;

    /// <summary>The cut as parts of the picture (what a cover's record keeps, together with the turn).</summary>
    public CropFraction Fraction => new((centerX - CutWidth / 2) / imageW, (centerY - CutHeight / 2) / imageH, CutWidth / imageW, CutHeight / imageH);

    static double Limit(double value, double lo, double hi) => Math.Max(lo, Math.Min(hi, value));

    static double LimitCenter(double center, double cropSize, double imageSize) {
        double overlap = Math.Min(cropSize, imageSize) * 0.05;
        return Limit(center, overlap - cropSize / 2, imageSize - overlap + cropSize / 2);
    }

    // Keeps the cut overlapping the picture even when their edges are at an angle. Upright or a quarter turn: the
    // cut's own width and height (swapped when turned). Any other angle: the square in the middle of the cut,
    // turned, whose upright box always lies inside the cut, so that part keeps touching the picture.
    void Clamp(bool tell = true) {
        double across = CutWidth, down = CutHeight;
        double turn = Math.Abs(Rotation);
        if (Math.Abs(turn - 90) < 1e-9) { across = CutHeight; down = CutWidth; }
        else if (turn > 1e-9 && Math.Abs(turn - 180) > 1e-9) {
            double a = turn * Math.PI / 180, core = Math.Min(CutWidth, CutHeight) / (Math.Abs(Math.Cos(a)) + Math.Abs(Math.Sin(a)));
            across = down = core;
        }
        centerX = LimitCenter(centerX, across, imageW);
        centerY = LimitCenter(centerY, down, imageH);
        if (tell) Changed?.Invoke();
    }

    // ----- setting it -----

    /// <summary>[Reset]: the whole picture, upright, as a new cover starts.</summary>
    public void Reset() {
        viewSet = false;
        aspect = PictureAspect;
        zoom = 1;
        Rotation = 0;
        centerX = imageW / 2;
        centerY = imageH / 2;
        Clamp();
    }

    /// <summary>Everything [Reset] changes, to bring it back with [Undo].</summary>
    public readonly record struct State(double MiddleX, double MiddleY, double Zoom, double Aspect, double Rotation);
    public State Now => new(centerX, centerY, zoom, aspect, Rotation);
    public void Set(State state) {
        centerX = state.MiddleX; centerY = state.MiddleY; zoom = state.Zoom; aspect = CoverShapes.Limit(state.Aspect); Rotation = state.Rotation;
        zoom = Limit(zoom, MinZoom, MaxZoom);
        viewSet = false;
        Clamp();
    }

    /// <summary>A saved cut: the frame as a cover's record keeps it.</summary>
    public void Set(CropFraction saved, double rotation) {
        if (saved.IsEmpty) { Reset(); return; }
        Rotation = CoverPlan.NormalTurn(rotation);
        double shape = saved.AspectOn(imageW, imageH);
        aspect = shape > 0 && !double.IsInfinity(shape) ? shape : PictureAspect;
        ApplyFraction(saved);
        viewSet = false;
    }

    void ApplyFraction(CropFraction r) {
        zoom = Limit(BaseWidth / Math.Max(1e-9, r.Width * imageW), MinZoom, MaxZoom);
        centerX = (r.X + r.Width / 2) * imageW;
        centerY = (r.Y + r.Height / 2) * imageH;
        Clamp();
    }

    /// <summary>Another picture under the same frame (the next scene of the video): the cut keeps its place in it.</summary>
    public void NewPicture(double width, double height) {
        var current = Fraction;
        if (Math.Abs(width - imageW) > 0.5 || Math.Abs(height - imageH) > 0.5) viewSet = false;
        imageW = Math.Max(1, width);
        imageH = Math.Max(1, height);
        ApplyFraction(current);
    }

    /// <summary>The whole picture in its own shape, keeping the turn.</summary>
    public void WholePicture() {
        // The frame stays upright. Its dimensions follow the turned image,
        // but the saved center and zoom are in the original coordinate system.
        aspect = Sideways ? imageH / imageW : PictureAspect;
        zoom = Sideways ? BaseWidth / imageH : 1;
        centerX = imageW / 2;
        centerY = imageH / 2;
        Clamp();
    }

    /// <summary>A new shape for the frame around the same middle, about as big as before. A frame that was inside
    /// the picture stays inside it, so trying shapes one after another never adds black bands or keeps shrinking the cover.</summary>
    public void SetAspect(double value) {
        value = CoverShapes.Limit(value);
        if (Math.Abs(value - aspect) < 1e-9) return;
        double area = CutWidth * CutHeight;
        var r = Fraction;
        bool inside = Rotation == 0 && r.X >= -0.002 && r.Y >= -0.002 && r.X + r.Width <= 1.002 && r.Y + r.Height <= 1.002;
        double w = Math.Sqrt(area * value), h = w / value;
        if (inside) {
            double shrink = Math.Min(1, Math.Min(imageW / w, imageH / h));
            w *= shrink;
        }
        aspect = value;
        zoom = Limit(BaseWidth / w, MinZoom, MaxZoom);
        if (inside) {
            // Back inside the picture around the same middle, where it fits.
            centerX = Limit(centerX, CutWidth / 2, Math.Max(CutWidth / 2, imageW - CutWidth / 2));
            centerY = Limit(centerY, CutHeight / 2, Math.Max(CutHeight / 2, imageH - CutHeight / 2));
        }
        Clamp();
    }

    /// <summary>The biggest cut of this shape that lies inside the picture, in its middle ([Fill the grid's cell] and its sisters).</summary>
    public void FillShape(double value) {
        aspect = CoverShapes.Limit(value);
        zoom = Sideways ? BaseWidth / Math.Min(imageH, imageW * aspect) : 1;
        // Around where the frame is now, as far as it fits.
        double x = (Sideways ? CutHeight : CutWidth) / 2, y = (Sideways ? CutWidth : CutHeight) / 2;
        centerX = Limit(centerX, x, Math.Max(x, imageW - x));
        centerY = Limit(centerY, y, Math.Max(y, imageH - y));
        Clamp();
    }

    public void SetRotation(double angle) {
        angle = CoverPlan.NormalTurn(angle);
        if (angle == Rotation) return;
        Rotation = angle;
        viewSet = false;
        Clamp();
    }

    public void SetZoom(double value) {
        if (double.IsNaN(value)) return;
        zoom = Limit(value, MinZoom, MaxZoom);
        Clamp();
        BeginDrag();
    }

    /// <summary>Number pad + and −, like the large view.</summary>
    public void ZoomBy(int direction) => SetZoom(direction > 0 ? zoom * 1.14 : zoom / 1.14);

    // ----- where it is in the window -----

    /// <summary>The size of the part of the window the picture is shown in.</summary>
    public void SetView(double width, double height) {
        if (Math.Abs(width - viewW) < 0.01 && Math.Abs(height - viewH) < 0.01) return;
        viewW = width;
        viewH = height;
        viewSet = false;
    }

    public SizeD View => new(viewW, viewH);

    /// <summary>The frame, in window units.</summary>
    public RectD Frame => still ? StillFrame : FittedFrame;

    // Zooming with the frame: the frame always fills the middle of the view.
    RectD FittedFrame {
        get {
            double w = Math.Max(1, Math.Min(viewW - Room, (viewH - Room) * aspect));
            return new RectD((viewW - w) / 2, (viewH - w / aspect) / 2, w, w / aspect);
        }
    }

    // The whole picture in view; with the frame too when it reaches past the picture.
    void FitView(bool withFrame) {
        viewSet = false;
        if (viewW <= Room + 10 || viewH <= Room + 10) return;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Take(PointD v) { minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X); minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y); }
        foreach (var corner in new[] { new PointD(-imageW / 2, -imageH / 2), new PointD(imageW / 2, -imageH / 2), new PointD(imageW / 2, imageH / 2), new PointD(-imageW / 2, imageH / 2) })
            Take(ViewLayout.Turn(corner, Rotation));
        if (withFrame) {
            var mid = ViewLayout.Turn(new PointD(centerX - imageW / 2, centerY - imageH / 2), Rotation);
            Take(new PointD(mid.X - CutWidth / 2, mid.Y - CutHeight / 2));
            Take(new PointD(mid.X + CutWidth / 2, mid.Y + CutHeight / 2));
        }
        viewScale = Math.Min((viewW - Room) / Math.Max(1, maxX - minX), (viewH - Room) / Math.Max(1, maxY - minY));
        viewMidX = (minX + maxX) / 2;
        viewMidY = (minY + maxY) / 2;
        viewSet = viewScale > 0 && !double.IsInfinity(viewScale);
    }

    /// <summary>[Fit to the window]: the picture and the frame both in view.</summary>
    public void FitToWindow() {
        if (!still) return;
        FitView(true);
        Changed?.Invoke();
    }

    RectD StillFrame {
        get {
            if (!viewSet) FitView(false);
            if (!viewSet) return FittedFrame;
            var mid = ViewLayout.Turn(new PointD(centerX - imageW / 2, centerY - imageH / 2), Rotation);
            double x = viewW / 2 + (mid.X - viewMidX) * viewScale, y = viewH / 2 + (mid.Y - viewMidY) * viewScale;
            double fw = Math.Max(1, CutWidth * viewScale), fh = Math.Max(1, CutHeight * viewScale);
            return new RectD(x - fw / 2, y - fh / 2, fw, fh);
        }
    }

    /// <summary>
    /// Where the picture is drawn: how many window units one of its pixels takes, and where its own middle lands
    /// in the window. Whoever draws it turns it by <see cref="Rotation"/> around that middle.
    /// </summary>
    public (double Scale, PointD Middle) PicturePlace() {
        var frame = Frame;
        double scale = frame.Width / CutWidth;
        // The frame's middle is the cut's middle; the picture's own middle is that far from it, turned.
        var toMiddle = ViewLayout.Turn(new PointD(imageW / 2 - centerX, imageH / 2 - centerY), Rotation);
        return (scale, new PointD(frame.X + frame.Width / 2 + toMiddle.X * scale, frame.Y + frame.Height / 2 + toMiddle.Y * scale));
    }

    // ----- moving it -----

    // A move on screen, in the picture's own pixels.
    PointD SourceDelta(double dx, double dy) {
        double scale = Frame.Width / CutWidth;
        return ViewLayout.Turn(new PointD(dx / scale, dy / scale), -Rotation);
    }

    public void BeginDrag() {
        dragX = centerX;
        dragY = centerY;
        snappedX = snappedY = null;
    }

    /// <summary>The pointer moved this far since the last call, with the button held inside the frame.</summary>
    public void Drag(double dx, double dy) {
        var delta = SourceDelta(dx, dy);
        // Still picture: the frame follows the pointer over the picture. Otherwise the picture moves under the frame.
        if (still) { centerX = dragX + delta.X; centerY = dragY + delta.Y; }
        else { centerX = dragX - delta.X; centerY = dragY - delta.Y; }
        Clamp(tell: false);
        // The pointer's own place is kept, so the stronger hold still lets go predictably.
        dragX = centerX;
        dragY = centerY;
        if (SnapPixels > 0 && Rotation % 90 == 0) {
            double unitsPerPixel = CutWidth / Frame.Width;
            bool quarter = Math.Abs(Rotation) == 90;
            centerX = SnapCenter(dragX, quarter ? CutHeight : CutWidth, imageW, unitsPerPixel, ref snappedX);
            centerY = SnapCenter(dragY, quarter ? CutWidth : CutHeight, imageH, unitsPerPixel, ref snappedY);
        }
        Changed?.Invoke();
    }

    double SnapCenter(double center, double cropSize, double imageSize, double unitsPerPixel, ref double? snapped) {
        double engage = SnapPixels, release = SnapPixels * 1.5;
        if (snapped.HasValue && Math.Abs(center - snapped.Value) <= release * unitsPerPixel) return snapped.Value;
        double near = cropSize / 2, far = imageSize - near;
        double edge = Math.Abs(center - near) <= Math.Abs(center - far) ? near : far;
        snapped = Math.Abs(center - edge) <= engage * unitsPerPixel ? edge : null;
        return snapped ?? center;
    }

    // ----- pulling an edge or a corner -----

    FrameEdges held;
    double startW, startH, startX, startY, startUnits;
    PointD startPoint;

    /// <summary>Which edges are within reach of a point of the window.</summary>
    public FrameEdges EdgesAt(PointD p) {
        var r = Frame;
        int x = 0, y = 0;
        bool across = p.Y >= r.Top - Grab && p.Y <= r.Bottom + Grab, down = p.X >= r.Left - Grab && p.X <= r.Right + Grab;
        if (across) { if (Math.Abs(p.X - r.Left) <= Grab) x = -1; else if (Math.Abs(p.X - r.Right) <= Grab) x = 1; }
        if (down) { if (Math.Abs(p.Y - r.Top) <= Grab) y = -1; else if (Math.Abs(p.Y - r.Bottom) <= Grab) y = 1; }
        return new FrameEdges(x, y);
    }

    public void BeginResize(FrameEdges edges, PointD at) {
        held = edges;
        startW = CutWidth; startH = CutHeight; startX = centerX; startY = centerY; startPoint = at;
        startUnits = CutWidth / Math.Max(1, Frame.Width);
    }

    /// <summary>The pointer is here now, still holding the edges it took.</summary>
    public void Resize(PointD p) {
        if (!held.Any) return;
        // Worked out from where the pull began each time, so the frame changing size on screen never feeds back.
        // A still picture: the edge moves exactly with the pointer. Otherwise the frame stays in the middle of the
        // view, so an edge moves half as far on screen as it does on the picture.
        double w = startW, h = startH, reach = still ? 1 : 2;
        if (held.X != 0) w = Math.Max(16, startW + held.X * (p.X - startPoint.X) * startUnits * reach);
        if (held.Y != 0) h = Math.Max(16, startH + held.Y * (p.Y - startPoint.Y) * startUnits * reach);
        double shape = CoverShapes.Limit(w / h);
        // A shape very near the grid's cells, or the whole picture's, settles on it.
        foreach (double near in new[] { GridCell, PictureAspect })
            if (Math.Abs(shape / near - 1) < 0.015) { shape = near; break; }
        if (LockShape) {
            // Shape locked: only the size changes. An edge sets its own side; a corner follows the side pulled more.
            shape = aspect;
            if (held.Corner && Math.Abs(h / startH - 1) > Math.Abs(w / startW - 1)) w = h * shape;
            else if (held.Y != 0 && held.X == 0) w = h * shape;
        }
        if (held.X != 0 && held.Y == 0 && !LockShape) w = h * shape; else h = w / shape;
        aspect = shape;
        zoom = Limit(BaseWidth / w, MinZoom, MaxZoom);
        // The edge held moves; the opposite one stays put on the picture.
        double moveX = held.X == 0 ? 0 : held.X * (CutWidth - startW) / 2, moveY = held.Y == 0 ? 0 : held.Y * (CutHeight - startH) / 2;
        var shift = ViewLayout.Turn(new PointD(moveX, moveY), -Rotation);
        centerX = startX + shift.X;
        centerY = startY + shift.Y;
        Clamp();
    }

    public void EndResize() { held = default; }

    /// <summary>One notch of the wheel is 120.</summary>
    public void Wheel(double delta) {
        double target = Limit(zoom * Math.Pow(WheelFactor, delta / 120.0), MinZoom, MaxZoom);
        if (!PinTopOnWheel || target == zoom) { SetZoom(target); return; }
        // The top line of the frame stays on the same spot of the picture, so a head that touches it keeps touching it.
        var toTop = ViewLayout.Turn(new PointD(0, -CutHeight / 2), -Rotation);
        double pinX = centerX + toTop.X, pinY = centerY + toTop.Y;
        zoom = target;
        var newTop = ViewLayout.Turn(new PointD(0, -CutHeight / 2), -Rotation);
        centerX = pinX - newTop.X;
        centerY = pinY - newTop.Y;
        Clamp();
        BeginDrag();
    }

    /// <summary>The numbers every maker uses for this cut (see <see cref="CoverPlan"/>), for a source of this size.</summary>
    public CoverPlan Plan(int sourceWidth, int sourceHeight) => CoverPlan.From(sourceWidth, sourceHeight, Fraction, Rotation);
}
