using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.App.Making;

/// <summary>
/// The scene strip (the old app's, part by part): the scenes side by side, always the scene of their own place; over
/// them a range slider with a round knob at each end of the chosen part, under them the dot of what plays now. The
/// pictures come quickly first (the nearest key scenes) and are replaced by the exact ones. What the mouse does is
/// decided by <see cref="StripModel"/>; this draws it and reads the pictures, never on the screen thread.
/// </summary>
public sealed class SceneStrip : Panel {
    static readonly IBrush LoadingCell = new SolidColorBrush(Color.FromRgb(0x2B, 0x2E, 0x33));
    static readonly Cursor Hand = new(StandardCursorType.Hand), Arrows = new(StandardCursorType.SizeWestEast);

    public StripModel Model { get; }

    readonly Layer pictureLayer, markLayer;
    readonly Border card = new() { CornerRadius = new CornerRadius(2.5), BorderThickness = new Thickness(1), Width = 8, Height = 11 };
    readonly DispatcherTimer edge = new() { Interval = TimeSpan.FromMilliseconds(40) }, settle = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<int, Bitmap> thumbs = new();
    readonly Dictionary<double, Bitmap> earlier = new();
    readonly HashSet<int> exact = new(), loading = new(), loadingExact = new(), failed = new(), taking = new();
    int generation, readers, exactReaders, pictureGrid;
    double pictureHeight = StripModel.Usual, aspect = 16.0 / 9, playAt = double.NaN;
    bool gone;

    /// <summary>The players the pictures are read with: one for the quick ones, one for the exact ones.</summary>
    public ScenePeek? Rough { get; set; }
    public ScenePeek? Exact { get; set; }
    /// <summary>A scene the preview has read already (the strip doesn't read the same video a second time).</summary>
    public Func<double, ScenePicture?>? Near { get; set; }
    /// <summary>Exact pictures wait while the file is made or the preview's scenes are read (those become the strip's
    /// pictures anyway); the quick pictures still fill the strip at once.</summary>
    public Func<bool>? ExactWaits { get; set; }
    /// <summary>The cut and the adjustments every picture is shown with.</summary>
    public int SourceWidth { get; set; } = 16;
    public int SourceHeight { get; set; } = 9;
    public CropFraction Crop { get; set; } = CropFraction.Whole;
    public double Turn { get; set; }
    public AdjustValues Look { get; set; }

    /// <summary>A handle or the strip was taken hold of.</summary>
    public event Action? Pressed;
    /// <summary>A handle moved while it is held.</summary>
    public event Action? Dragged;
    /// <summary>Let go: what had been held.</summary>
    public event Action<int>? Released;
    public event Action? DoubleClicked;
    /// <summary>The wheel rested for a moment.</summary>
    public event Action? Settled;
    /// <summary>Ctrl and a click: that scene is wanted.</summary>
    public event Action<double>? Asked;
    /// <summary>Which hint fits where the pointer is (-1: none).</summary>
    public event Action<int>? Pointed;
    /// <summary>A picture came into a cell.</summary>
    public event Action? Pictured;

    /// <summary>Some cell shows a picture (or the one before it stands in).</summary>
    public bool HasPictures => thumbs.Count > 0 || earlier.Count > 0;

    public SceneStrip(StripModel model) {
        Model = model;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Cursor = Hand;
        pictureLayer = new Layer(DrawPictures);
        markLayer = new Layer(DrawMarks) { IsHitTestVisible = false };
        MakingParts.Paint(card, Border.BackgroundProperty, "Text");
        MakingParts.Paint(card, Border.BorderBrushProperty, "Paper");
        ToolTip.SetTip(card, MovingTexts.MomentHere.Now);
        Tx.Follow(card, c => { ToolTip.SetTip(c, TextRules.KeepWords(MovingTexts.MomentHere.Now)); AutomationProperties.SetName(this, MovingTexts.Strip.Now); });
        Children.Add(pictureLayer);
        Children.Add(markLayer);
        Children.Add(card);
        ClipToBounds = true;
        edge.Tick += (_, _) => {
            if (Model.Dragging is not (StripModel.StartHandle or StripModel.EndHandle) || Model.EdgeDirection == 0) { edge.Stop(); return; }
            Model.EdgeStep();
            Update();
            Dragged?.Invoke();
        };
        settle.Tick += (_, _) => { settle.Stop(); if (!gone && Model.Dragging == StripModel.None) Settled?.Invoke(); };
    }

    sealed class Layer(Action<DrawingContext> draw) : Control {
        public override void Render(DrawingContext context) => draw(context);
    }

    // ----- sizes -----

    public double PictureHeight {
        get => pictureHeight;
        set {
            if (pictureHeight == value) return;
            pictureHeight = value;
            InvalidateMeasure();
            Update();
        }
    }

    /// <summary>The cut's shape, width over height: every picture is cut like the result.</summary>
    public double Aspect { get => aspect; set { aspect = Math.Clamp(value, 0.05, 20); Update(); } }

    protected override Size MeasureOverride(Size available) {
        double height = pictureHeight + StripModel.TopRail + StripModel.BottomRail;
        foreach (var child in Children) child.Measure(new Size(available.Width, height));
        return new Size(double.IsInfinity(available.Width) ? 400 : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final) {
        pictureLayer.Arrange(new Rect(final));
        markLayer.Arrange(new Rect(final));
        Model.Width = final.Width;
        PlaceCard(final);
        Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
        return final;
    }

    void PlaceCard(Size size) {
        double x = Model.X(Model.Moment);
        bool shown = !momentAsLine && x > -10 && x < size.Width + 10;
        card.Opacity = shown ? 1 : 0;
        card.IsHitTestVisible = shown;
        card.Arrange(new Rect(x - card.Width / 2, (StripModel.TopRail - card.Height) / 2, card.Width, card.Height));
    }

    // ----- drawing -----

    /// <summary>Everything is drawn from what the model says now, and pictures that are missing are asked for.</summary>
    public void Update() {
        if (gone || Bounds.Width <= 0) return;
        Model.Width = Bounds.Width;
        Model.Regrid(pictureHeight * aspect, pictureHeight);
        if (Model.Grid != pictureGrid) NewGrid();
        TakeNear();
        PlaceCard(Bounds.Size);
        pictureLayer.InvalidateVisual();
        markLayer.InvalidateVisual();
        Pump();
    }

    // The old pictures stay as stand-ins for the nearest new cells until the new ones arrive, so resizing never
    // flashes empty boxes.
    void NewGrid() {
        pictureGrid = Model.Grid;
        StandIns();
        failed.Clear();
        loading.Clear();
        loadingExact.Clear();
        taking.Clear();
        generation++;
    }

    double standInStep = 100;
    void StandIns() {
        if (earlier.Count > 240) { foreach (var old in earlier.Values) old.Dispose(); earlier.Clear(); }
        foreach (var (k, picture) in thumbs) {
            double at = keptStep * k + keptStep / 2;
            if (earlier.Remove(at, out var old)) old.Dispose();
            earlier[at] = picture;
        }
        thumbs.Clear();
        exact.Clear();
        standInStep = Math.Max(keptStep, Model.CellMs);
        keptStep = Model.CellMs;
    }
    double keptStep = 100;

    Bitmap? Earlier(double at) {
        Bitmap? best = null;
        double bestGap = standInStep;
        foreach (var (time, picture) in earlier) { double gap = Math.Abs(time - at); if (gap <= bestGap) { bestGap = gap; best = picture; } }
        return best;
    }

    /// <summary>The cut or the look changed: every picture is made anew. <paramref name="keep"/>: the old ones stand in meanwhile.</summary>
    public void Renew(bool keep) {
        StandIns();
        if (!keep) { foreach (var old in earlier.Values) old.Dispose(); earlier.Clear(); }
        failed.Clear(); loading.Clear(); loadingExact.Clear(); taking.Clear();
        generation++;
        Update();
    }

    /// <summary>The moment the preview shows now (NaN: none).</summary>
    public void PlayAt(double ms) {
        if (playAt == ms || double.IsNaN(playAt) && double.IsNaN(ms)) return;
        playAt = ms;
        markLayer.InvalidateVisual();
    }

    /// <summary>The mark shows outside the part too (a scene that is only looked at).</summary>
    public bool MarkAnywhere { get; set; }

    /// <summary>
    /// The moment is a thin dotted line through the pictures and not the card over them (the part a thumbnail moves in, 153: there
    /// the moment is the thumbnail's own scene, which the part may start before; it is only shown, never dragged).
    /// </summary>
    public bool MomentAsLine {
        get => momentAsLine;
        set { momentAsLine = value; PlaceCard(Bounds.Size); markLayer.InvalidateVisual(); }
    }
    bool momentAsLine;

    internal bool ArrowsForChecks => ReferenceEquals(Cursor, Arrows);
    internal double PlayAtForChecks => PlayMarkShows ? playAt : double.NaN;
    bool PlayMarkShows => !double.IsNaN(playAt) && Model.Dragging == StripModel.None && (MarkAnywhere || playAt >= Model.Start - 1 && playAt <= Model.End + 1);

    IBrush Brush(string key, IBrush otherwise) => this.TryFindResource(key, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : otherwise;
    double ScreenScale => (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * UiScale.Current;

    void DrawPictures(DrawingContext context) {
        double width = Bounds.Width, cell = Model.CellMs * Model.PixelsPerMs;
        context.FillRectangle(Brush("Paper", Brushes.White), new Rect(Bounds.Size));
        if (width < 4 || cell <= 0) return;
        for (int k = Model.VisibleFirst; k <= Model.VisibleLast; k++) {
            if (!Model.Exists(k)) break;
            double x = Model.X(k * Model.CellMs), w = cell - StripModel.ThumbGap;
            // The last picture is cut where the clip ends, so the empty strip after it shows the end.
            if (Model.Known) w = Math.Min(w, Model.X(Model.Duration) - x);
            var box = new Rect(x, StripModel.TopRail, Math.Max(1, w), pictureHeight);
            // A dark gray box stands in while a picture loads, so it never looks like the video ended.
            context.FillRectangle(LoadingCell, box);
            var picture = thumbs.GetValueOrDefault(k) ?? Earlier(Model.MiddleOf(k));
            if (picture == null) continue;
            double full = Math.Max(1, cell - StripModel.ThumbGap), scale = Math.Min(full / picture.PixelSize.Width, pictureHeight / picture.PixelSize.Height);
            double pw = picture.PixelSize.Width * scale, ph = picture.PixelSize.Height * scale;
            var to = new Rect(x + (full - pw) / 2, StripModel.TopRail + (pictureHeight - ph) / 2, pw, ph);
            using (context.PushClip(box)) context.DrawImage(picture, new Rect(0, 0, picture.PixelSize.Width, picture.PixelSize.Height), to);
        }
    }

    // Over the pictures only a fine line just outside the start and the end, so it never hides a scene that goes into
    // the file; everything else is in the rows over and under them.
    void DrawMarks(DrawingContext context) {
        const double Track = 3, Knob = 10, Dot = 7;
        double width = Bounds.Width, pixel = 1 / ScreenScale, line = Math.Max(1, Math.Round(1.5 / pixel)) * pixel, middle = StripModel.TopRail / 2;
        if (width < 4) return;
        double left = Model.X(Model.Start), right = Model.X(Model.End);
        IBrush accent = Brush("Accent", Brushes.DodgerBlue), text = Brush("Text", Brushes.Black), paper = Brush("Paper", Brushes.White), panel = Brush("Panel", Brushes.White);
        // The track is as long as the clip (as much of it as the strip shows).
        double from = Math.Max(0, Model.X(0)), to = Model.Known ? Math.Min(width, Model.X(Model.Duration)) : width;
        void Bar(IBrush brush, double x, double w) { if (w > 0) context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, middle - Track / 2, w, Track), Track / 2)); }
        Bar(Brush("StrongLine", Brushes.Gray), from, to - from);
        Bar(accent, left - line / 2, Math.Max(0, right - left) + line);
        foreach (bool start in new[] { true, false }) {
            double x = start ? left - line : right;
            context.FillRectangle(paper, new Rect(start ? x - pixel : x + line, StripModel.TopRail, pixel, pictureHeight));
            using (context.PushOpacity(0.85)) context.FillRectangle(text, new Rect(x, middle, line, pictureHeight + StripModel.TopRail - middle));
        }
        // The knob in use goes in last, so in a very short part the other one never covers it.
        foreach (int which in Model.Active == StripModel.StartHandle ? new[] { StripModel.EndHandle, StripModel.StartHandle } : new[] { StripModel.StartHandle, StripModel.EndHandle }) {
            double x = which == StripModel.StartHandle ? left - line / 2 : right + line / 2;
            context.DrawEllipse(Model.Active == which ? accent : panel, new Pen(accent, 1.5), new Point(x, middle), Knob / 2 - 0.75, Knob / 2 - 0.75);
        }
        if (PlayMarkShows) context.DrawEllipse(accent, null, new Point(Model.X(playAt), StripModel.TopRail + pictureHeight + StripModel.BottomRail / 2), Dot / 2, Dot / 2);
        if (momentAsLine) {
            // Light under dark dashes, so it shows on any picture; thinner than an end's line and with no knob.
            double x = Math.Round(Model.X(Model.Moment) / pixel) * pixel + pixel / 2;
            if (x > -1 && x < width + 1) {
                var p1 = new Point(x, StripModel.TopRail - 3);
                var p2 = new Point(x, StripModel.TopRail + pictureHeight + 3);
                context.DrawLine(new Pen(paper, pixel), p1, p2);
                context.DrawLine(new Pen(text, pixel, new DashStyle(new double[] { 3, 3 }, 0)), p1, p2);
            }
        }
    }

    // ----- the mouse -----

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        double x = e.GetPosition(this).X;
        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { if (e.ClickCount == 1) Asked?.Invoke(Math.Clamp(Model.Ms(x), 0, Model.Known ? Model.Duration : double.MaxValue)); return; }
        if (e.ClickCount == 2) { Model.DoubleClick(x); Update(); DoubleClicked?.Invoke(); return; }
        Model.Press(x);
        if (Model.Dragging == StripModel.Panning) Cursor = Arrows; else Pointed?.Invoke(0);
        e.Pointer.Capture(this);
        Update();
        Pressed?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        double x = e.GetPosition(this).X;
        if (Model.Dragging == StripModel.None) {
            Cursor = Model.ArrowsAt(x) ? Arrows : Hand;
            Pointed?.Invoke(Model.HintAt(x));
            return;
        }
        Model.Move(x);
        Update();
        if (Model.Dragging == StripModel.Panning) return;
        if (Model.EdgeDirection != 0) edge.Start(); else edge.Stop();
        Dragged?.Invoke();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (Model.Dragging == StripModel.None) return;
        LetGo();
        e.Pointer.Capture(null);
        if (!new Rect(Bounds.Size).Contains(e.GetPosition(this))) Pointed?.Invoke(-1);   // let go outside the strip: no hint stays lit
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); LetGo(); }

    void LetGo() {
        if (Model.Dragging == StripModel.None) return;
        int held = Model.Release();
        edge.Stop();
        Cursor = Hand;
        Update();
        Released?.Invoke(held);
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (Model.Dragging == StripModel.None) Pointed?.Invoke(-1); }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        e.Handled = true;
        bool moved = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? Model.Zoom(e.Delta.Y, e.GetPosition(this).X) : Model.Wheel(e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X);
        if (!moved) return;
        Update();
        settle.Stop();
        settle.Start();
    }

    // ----- the pictures -----

    int CellPixels => Math.Max(100, (int)(Math.Ceiling(pictureHeight * ScreenScale / 50) * 50));

    // The preview's scenes are already the cut, so the strip uses them instead of reading the same video a second time.
    void TakeNear() {
        if (Near is not { } near) return;
        for (int k = Model.VisibleFirst; k <= Model.VisibleLast; k++) {
            if (!Model.Exists(k) || exact.Contains(k) || taking.Contains(k)) continue;
            if (near(Model.MiddleOf(k)) is not { } scene) continue;
            int mine = k, started = generation, tall = CellPixels;
            var look = Look;
            taking.Add(k);
            Task.Run(() => {
                try {
                    var from = scene.Bitmap;
                    double scale = Math.Min(1, (double)tall / from.Height);
                    using var small = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Round(from.Width * scale)), Math.Max(1, (int)Math.Round(from.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Opaque));
                    from.ScalePixels(small, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    CoverRender.Adjust(small, look);
                    return ScreenBitmaps.From(small);
                } finally { scene.Drop(); }
            }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                var picture = task.IsCompletedSuccessfully ? task.Result : null;
                if (task.IsFaulted) ErrorLog.Quiet(task.Exception!);
                if (gone || started != generation) { picture?.Dispose(); return; }
                taking.Remove(mine);
                if (picture != null) { Put(mine, picture, true); pictureLayer.InvalidateVisual(); }
            }), TaskScheduler.Default);
        }
    }

    void Put(int k, Bitmap picture, bool precise) {
        // A key scene never replaces an exact one.
        if (!precise && exact.Contains(k)) { picture.Dispose(); return; }
        if (thumbs.Remove(k, out var old)) old.Dispose();
        thumbs[k] = picture;
        if (precise) exact.Add(k);
        Pictured?.Invoke();
        // Not more than a few strips' worth are kept: the farthest goes.
        if (thumbs.Count > 200) {
            int far = thumbs.Keys.MaxBy(x => Math.Abs(Model.MiddleOf(x) - Model.ViewStart - Model.Span / 2));
            if (far != k && thumbs.Remove(far, out var gone_)) { gone_.Dispose(); exact.Remove(far); }
        }
    }

    void Pump() {
        if (gone) return;
        if (Rough != null && readers == 0) {
            int k = Model.Pick(x => !thumbs.ContainsKey(x) && !loading.Contains(x) && !taking.Contains(x) && !failed.Contains(x));
            if (k >= 0) { loading.Add(k); readers++; Load(Rough, k, false); }
        }
        if (Exact != null && exactReaders == 0 && ExactWaits?.Invoke() != true) {
            int k = Model.Pick(x => !exact.Contains(x) && !loadingExact.Contains(x) && !taking.Contains(x) && !failed.Contains(x));
            if (k >= 0) { loadingExact.Add(k); exactReaders++; Load(Exact, k, true); }
        }
    }

    /// <summary>Exact pictures that waited are read now.</summary>
    public void Wake() => Pump();

    // How big each scene has to be read so the cut is still sharp on the strip.
    void Load(ScenePeek peek, int k, bool precise) {
        int started = generation, tall = CellPixels, wide = Math.Max(2, (int)Math.Round(tall * aspect));
        var crop = Crop;
        double turn = Turn, shape = aspect;
        var look = Look;
        int w = SourceWidth, h = SourceHeight;
        int side = crop.Width > 0 && crop.Height > 0 ? (int)Math.Clamp(Math.Ceiling(tall * Math.Max(1 / crop.Height, shape / crop.Width)), 48, 2400) : tall;
        peek.Small(Model.MiddleOf(k), side, got => Task.Run(() => {
            if (got == null) return null;
            using var scene = CoverRender.FromFrame(got);
            using var cut = CoverRender.Render(scene, CoverPlan.From(w, h, crop, turn), look, wide, tall);
            return ScreenBitmaps.From(cut);
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var picture = task.IsCompletedSuccessfully ? task.Result : null;
            if (task.IsFaulted) ErrorLog.Quiet(task.Exception!);
            if (precise) exactReaders--; else readers--;
            if (gone) { picture?.Dispose(); return; }
            if (started != generation) { picture?.Dispose(); Pump(); return; }
            (precise ? loadingExact : loading).Remove(k);
            if (picture != null) { Put(k, picture, precise); pictureLayer.InvalidateVisual(); }
            else if (precise) failed.Add(k);
            else loading.Add(k);   // (not asked for again quickly; the exact one still comes)
            Pump();
        }), TaskScheduler.Default), precise);
    }

    /// <summary>The window is gone: every picture is let go.</summary>
    public void Forget() {
        gone = true;
        edge.Stop();
        settle.Stop();
        foreach (var p in thumbs.Values) p.Dispose();
        foreach (var p in earlier.Values) p.Dispose();
        thumbs.Clear();
        earlier.Clear();
        Rough = Exact = null;
        Near = null;
    }

    // ----- for the checks -----

    internal int MissingForChecks => Range().Count(k => !thumbs.ContainsKey(k) && !failed.Contains(k));
    internal int MissingExactForChecks => Range().Count(k => !exact.Contains(k) && !failed.Contains(k));
    internal IReadOnlyDictionary<int, Bitmap> ThumbsForChecks => thumbs;
    internal int KeptForChecks => thumbs.Count + earlier.Count;
    IEnumerable<int> Range() => Enumerable.Range(Model.VisibleFirst, Math.Max(0, Model.VisibleLast - Model.VisibleFirst + 1)).Where(Model.Exists);
    internal Point CardForChecks => new(card.Bounds.Center.X, card.Bounds.Center.Y);
}
