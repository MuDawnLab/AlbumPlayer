using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// The picture and the frame of "Make a GIF". All the rules are <see cref="CropFrame"/>'s; this draws what it
/// says and hands the mouse over: the picture (turned the person's way), dimmed outside the frame, the frame's line
/// and its eight handles (<see cref="FrameLook"/>, as in the large view). Dragging inside moves the frame, dragging an edge or a corner changes its shape or size,
/// and the wheel changes its size.
/// </summary>
public sealed class CropSurface : Control {
    static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));

    CropFrame frame;
    Bitmap? picture;
    Point last;
    bool dragging, resizing;
    FrameEdges hot;

    /// <summary>The frame moved or changed (the shape boxes and the grid preview follow).</summary>
    public event Action? FrameChanged;

    public CropSurface(CropFrame frame) {
        this.frame = frame;
        frame.Changed += OnFrameChanged;
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        Avalonia.Automation.AutomationProperties.SetName(this, CoverTexts.MakeTitle.Now);
    }

    public CropFrame Frame => frame;

    void OnFrameChanged() {
        InvalidateVisual();
        FrameChanged?.Invoke();
    }

    /// <summary>The picture shown under the frame (it may be smaller than the source the frame counts in: it is
    /// drawn as big as the source). The one shown before is let go.</summary>
    public void Show(Bitmap? next) {
        var old = picture;
        picture = next;
        if (old != null && !ReferenceEquals(old, next)) old.Dispose();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 600 : available.Width, double.IsInfinity(available.Height) ? 400 : available.Height);

    protected override void OnSizeChanged(SizeChangedEventArgs e) {
        base.OnSizeChanged(e);
        frame.SetView(Bounds.Width, Bounds.Height);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        if (bounds.Width < 2 || bounds.Height < 2) return;
        frame.SetView(bounds.Width, bounds.Height);
        var box = frame.Frame;
        var r = new Rect(box.X, box.Y, box.Width, box.Height);
        if (picture != null) {
            var (scale, middle) = frame.PicturePlace();
            // The picture's own middle is put at its place, as big as the frame's numbers say, turned around that middle.
            var matrix = Matrix.CreateTranslation(-frame.PictureWidth / 2, -frame.PictureHeight / 2) * Matrix.CreateScale(scale, scale) *
                Matrix.CreateRotation(frame.Rotation * Math.PI / 180) * Matrix.CreateTranslation(middle.X, middle.Y);
            using (context.PushTransform(matrix))
                context.DrawImage(picture, new Rect(0, 0, picture.PixelSize.Width, picture.PixelSize.Height), new Rect(0, 0, frame.PictureWidth, frame.PictureHeight));
        }
        // The frame's line and handles, worked out on the screen's own pixels so that every line is sharp.
        var (pixels, shift) = Pixels();
        PointD OnScreen(double x, double y) => new(x * pixels + shift.X, y * pixels + shift.Y);
        Point Here(PointD p) => new((p.X - shift.X) / pixels, (p.Y - shift.Y) / pixels);
        var (from, to) = (OnScreen(0, 0), OnScreen(bounds.Width, bounds.Height));
        var look = new FrameLook([OnScreen(r.Left, r.Top), OnScreen(r.Right, r.Top), OnScreen(r.Right, r.Bottom), OnScreen(r.Left, r.Bottom)], pixels, handles: true, hot,
            thirds: dragging || resizing, new RectD(from.X, from.Y, to.X - from.X, to.Y - from.Y));
        // What is outside the frame is dimmed, so what goes into the cover stands out.
        if (frame.StillPicture) {
            var inside = new RectangleGeometry(new Rect(Here(look.Corners[0]), Here(look.Corners[2])));
            context.DrawGeometry(Dim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds), inside));
        }
        void Draw(List<FrameLook.Piece> pieces, Color color) {
            foreach (var piece in pieces) {
                var shape = new StreamGeometry();
                using (var path = shape.Open()) {
                    path.SetFillRule(FillRule.NonZero);
                    foreach (var outline in piece.Shape) {
                        path.BeginFigure(Here(outline[0]), isFilled: true);
                        for (int i = 1; i < outline.Length; i++) path.LineTo(Here(outline[i]));
                        path.EndFigure(isClosed: true);
                    }
                }
                context.DrawGeometry(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color, piece.Opacity), null, shape);
            }
        }
        Draw(look.Rims, Colors.Black);
        Draw(look.Whites, Colors.White);
    }

    // How many of the screen's pixels one unit is here ("text and button size" included), and where the control begins.
    (double Pixels, PointD Shift) Pixels() {
        if (TopLevel.GetTopLevel(this) is not { } top) return (1, default);
        var matrix = this.TransformToVisual(top) ?? Matrix.Identity;
        double scaling = top.RenderScaling;
        return (Math.Max(0.1, matrix.M11) * scaling, new PointD(matrix.M31 * scaling, matrix.M32 * scaling));
    }

    void SetHot(FrameEdges edges) {
        if (edges == hot) return;
        hot = edges;
        InvalidateVisual();
    }

    /// <summary>What the frame holds, drawn into a small room (how it shows in the grid).</summary>
    public void DrawInto(DrawingContext context, Rect room) {
        var box = frame.Frame;
        if (picture == null || box.Width <= 0 || box.Height <= 0) return;
        var (scale, middle) = frame.PicturePlace();
        var matrix = Matrix.CreateTranslation(-frame.PictureWidth / 2, -frame.PictureHeight / 2) * Matrix.CreateScale(scale, scale) *
            Matrix.CreateRotation(frame.Rotation * Math.PI / 180) * Matrix.CreateTranslation(middle.X - box.X, middle.Y - box.Y) *
            Matrix.CreateScale(room.Width / box.Width, room.Height / box.Height) * Matrix.CreateTranslation(room.X, room.Y);
        context.FillRectangle(Brushes.Black, room);
        using (context.PushClip(room))
        using (context.PushTransform(matrix))
            context.DrawImage(picture, new Rect(0, 0, picture.PixelSize.Width, picture.PixelSize.Height), new Rect(0, 0, frame.PictureWidth, frame.PictureHeight));
    }

    static StandardCursorType CursorFor(FrameEdges edges) =>
        edges.Corner ? (edges.X == edges.Y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner)
        : edges.X != 0 ? StandardCursorType.SizeWestEast : edges.Y != 0 ? StandardCursorType.SizeNorthSouth : StandardCursorType.SizeAll;

    StandardCursorType cursorNow = StandardCursorType.SizeAll;

    void SetCursor(StandardCursorType type) {
        if (type == cursorNow) return;
        cursorNow = type;
        Cursor = new Cursor(type);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus();
        last = point.Position;
        var edges = frame.EdgesAt(new PointD(last.X, last.Y));
        resizing = edges.Any;
        dragging = !resizing;
        if (resizing) frame.BeginResize(edges, new PointD(last.X, last.Y)); else frame.BeginDrag();
        hot = edges;
        InvalidateVisual();
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (resizing) frame.Resize(new PointD(p.X, p.Y));
        else if (dragging) frame.Drag(p.X - last.X, p.Y - last.Y);
        else {
            var edges = frame.EdgesAt(new PointD(p.X, p.Y));
            SetCursor(CursorFor(edges));
            SetHot(edges);
        }
        last = p;
    }

    protected override void OnPointerExited(PointerEventArgs e) {
        base.OnPointerExited(e);
        if (!resizing && !dragging) SetHot(default);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        End();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) {
        base.OnPointerCaptureLost(e);
        End();
    }

    void End() {
        if (resizing) frame.EndResize();
        if (resizing || dragging) InvalidateVisual();
        resizing = dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        if (e.Handled) return;
        frame.Wheel(e.Delta.Y * 120);
        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnDetachedFromVisualTree(e);
        frame.Changed -= OnFrameChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        frame.Changed -= OnFrameChanged;
        frame.Changed += OnFrameChanged;
    }
}

/// <summary>
/// "How it shows in your grid": a row of the grid's cells with the cover fitted whole into as many of them as it
/// takes (one, two or three), so the person sees before saving how much of its cells it fills.
/// </summary>
public sealed class GridPeek : Control {
    double aspect = 1, cell = 0.75, picture;
    bool wide = true;

    /// <summary>The picture was pressed with the left button. Only while it <see cref="CanPress"/> (the pointer is a hand over it).</summary>
    public event Action? Pressed;
    public bool CanPress { get; set { if (field == value) return; field = value; if (!value) Cursor = null; } }
    static readonly Cursor Hand = new(StandardCursorType.Hand);
    Rect pictureBox;

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        Cursor = CanPress && pictureBox.Contains(e.GetPosition(this)) ? Hand : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!CanPress || !point.Properties.IsLeftButtonPressed || !pictureBox.Contains(point.Position)) return;
        e.Handled = true;
        Pressed?.Invoke();
    }

    /// <summary>Draws the picture itself into its room (none: a plain box stands for it).</summary>
    public Action<DrawingContext, Rect>? Paint { get; set; }

    /// <param name="pictureAspect">The shape of the picture in the frame, where the frame reaches past it; 0: the frame's own.</param>
    public void Show(double coverAspect, double cellShape, bool wideTiles, double pictureAspect = 0) {
        if (Math.Abs(coverAspect - aspect) < 1e-9 && cellShape == cell && wideTiles == wide && pictureAspect == picture) return;
        aspect = coverAspect; cell = cellShape; wide = wideTiles; picture = pictureAspect;
        InvalidateVisual();
    }

    /// <summary>How many cells the cover takes, and how much of them it fills (0..1).</summary>
    public static (int Span, double Fill) Fit(double coverAspect, double cellShape, bool wideTiles) {
        int span = GridRules.SpanOf(coverAspect, cellShape, 3, wideTiles);
        return (span, GridRules.Shown(coverAspect, cellShape * span));
    }

    protected override Size MeasureOverride(Size available) {
        double width = double.IsInfinity(available.Width) ? 260 : available.Width;
        // Three cells in a row, as tall as their shape makes them; never taller than 150.
        double cellWidth = (width - 2 * 3) / 3;
        return new Size(width, Math.Min(150, cellWidth / cell));
    }

    public override void Render(DrawingContext context) {
        if (Bounds.Width < 30 || Bounds.Height < 20) return;
        IBrush Brush(string key, IBrush fallback) => this.TryFindResource(key, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : fallback;
        var band = Brush("TileBand", Brushes.Gray);
        var accent = Brush("Accent", Brushes.DodgerBlue);
        var line = Brush("Line", Brushes.Gray);
        double height = Bounds.Height, cellWidth = Math.Min((Bounds.Width - 6) / 3, height * cell), gap = 3;
        double total = cellWidth * 3 + gap * 2, left = (Bounds.Width - total) / 2;
        var (span, _) = Fit(aspect, cell, wide);
        for (int i = 0; i < 3; i++) {
            // The cells the cover takes are one box; the others stand for the neighbors.
            if (i > 0 && i < span) continue;
            double w = i == 0 ? cellWidth * span + gap * (span - 1) : cellWidth;
            var box = new Rect(left + i * (cellWidth + gap), 0, w, cellWidth / cell);
            context.FillRectangle(band, box);
            if (i == 0) pictureBox = box;
            // (The other cells: empty stand-ins for the files around it.)
            if (i != 0) { context.DrawRectangle(new Pen(line, 1), box.Deflate(0.5)); continue; }
            double shape = picture > 0 ? picture : aspect;
            var room = new RectD(box.X, box.Y, box.Width, box.Height);
            // (As in the grid: what would leave only a thin line of its cells empty fills them.)
            bool fills = GridRules.Fills(shape, cell * span);
            var fit = fills ? GridRules.FillWhole(shape, room) : GridRules.FitWhole(shape, room);
            var inside = new Rect(fit.X, fit.Y, fit.Width, fit.Height);
            using var clip = fills ? context.PushClip(box) : default(DrawingContext.PushedState?);
            if (fills && Paint == null) inside = box;
            if (Paint is { } paint) {
                paint(context, inside);
                context.DrawRectangle(new Pen(accent, 2), box.Deflate(1));
                continue;
            }
            context.FillRectangle(accent, inside);
            context.DrawRectangle(new Pen(Brushes.White, 1), inside.Deflate(0.5));
        }
    }
}
