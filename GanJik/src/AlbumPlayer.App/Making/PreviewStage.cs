using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering;
using Avalonia.Threading;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Making;

/// <summary>What plays in the preview: the pictures in the order they show, how long each stays (ms), and which moment of
/// the original each one is.</summary>
public sealed class PlayFrames : IDisposable {
    readonly List<ScenePicture> pictures;
    bool gone;
    public double[] Delays { get; }
    public double[] Times { get; }
    /// <summary>Takes over what it is given: they are dropped with it.</summary>
    public PlayFrames(List<ScenePicture> pictures, double[] delays, double[] times) { this.pictures = pictures; Delays = delays; Times = times; }
    public int Count => pictures.Count;
    public ScenePicture this[int index] => pictures[index];
    public double Total => Delays.Sum();
    public void Dispose() {
        if (gone) return;
        gone = true;
        foreach (var p in pictures) p.Drop();
        pictures.Clear();
    }

    /// <summary>The picture whose moment is nearest.</summary>
    public int Nearest(double ms) {
        int best = 0;
        for (int i = 1; i < Times.Length; i++) if (Math.Abs(Times[i] - ms) < Math.Abs(Times[best] - ms)) best = i;
        return best;
    }
}

/// <summary>
/// The preview: the cut as it will be, playing. The pictures are played from memory by the clock, so the pace is right
/// however late a tick comes. Flips are put on as they are shown; the text lies over it and can be dragged.
/// </summary>
public sealed class PreviewStage : Panel {
    readonly Image image = new() { Stretch = Stretch.Uniform };
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Stopwatch clock = new();
    PlayFrames? frames;
    double from;
    int shown = -1;
    bool held, gone;

    public TextMark Text { get; } = new();
    /// <summary>The spots adjusted on their own, while they are drawn (over the text: it is not dragged meanwhile).</summary>
    public SpotLayer Spots { get; } = new();
    /// <summary>The picture that shows now (its place in what plays).</summary>
    public event Action<int>? Shown;

    public PreviewStage() {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        image.RenderTransformOrigin = RelativePoint.Center;
        Children.Add(image);
        Children.Add(Text);
        Children.Add(Spots);
        timer.Tick += (_, _) => Tick();
    }

    public bool Playing => frames != null;
    public PlayFrames? Frames => frames;
    public int Index => shown;

    public bool Hold {
        get => held;
        set {
            if (held == value) return;
            held = value;
            if (held) { from += clock.Elapsed.TotalMilliseconds; clock.Reset(); }
            else if (frames != null) clock.Restart();
        }
    }

    /// <summary>Puts something on that plays from now on. (What played before is whoever made it's to let go, afterwards.)</summary>
    public void Start(PlayFrames value, int index = 0) {
        if (value.Count == 0 || gone) return;
        frames = value;
        shown = -1;
        Seek(index);
        if (!timer.IsEnabled) timer.Start();
    }

    public void Seek(int index) {
        if (frames is not { } now) return;
        index = Math.Clamp(index, 0, now.Count - 1);
        from = 0;
        for (int i = 0; i < index; i++) from += now.Delays[i];
        if (held) clock.Reset(); else clock.Restart();
        Put(index);
    }

    /// <summary>One picture that is not part of what plays (a scene outside the part).</summary>
    public void ShowOnly(Bitmap picture) { Show(picture); shown = -1; }

    void Tick() {
        if (frames is not { } now || held) return;
        if (TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized }) { from += clock.Elapsed.TotalMilliseconds; clock.Restart(); from = At(now); return; }
        double at = At(now);
        int i = 0;
        while (i < now.Count - 1 && at >= now.Delays[i]) at -= now.Delays[i++];
        if (i != shown) Put(i);
    }

    double At(PlayFrames now) {
        double total = now.Total, at = from + clock.Elapsed.TotalMilliseconds;
        return total <= 0 ? 0 : at % total;
    }

    void Put(int index) {
        if (frames is not { } now) return;
        shown = index;
        Show(ScreenBitmaps.From(now[index].Bitmap));
        Shown?.Invoke(index);
    }

    void Show(Bitmap picture) {
        var old = image.Source as Bitmap;
        image.Source = picture;
        old?.Dispose();
        HasPicture = true;
    }

    public bool HasPicture { get; private set; }

    /// <summary>The scene on screen is shown mirrored (the pictures themselves are not: the file's own already are).</summary>
    public void Flip(bool x, bool y) => image.RenderTransform = x || y ? new ScaleTransform(x ? -1 : 1, y ? -1 : 1) : null;

    public void Stop() {
        gone = true;
        timer.Stop();
        clock.Reset();
        frames = null;
        var old = image.Source as Bitmap;
        image.Source = null;
        old?.Dispose();
        Text.Forget();
    }

    internal bool GoneForChecks => gone;
    internal (bool X, bool Y) FlippedForChecks => image.RenderTransform is ScaleTransform t ? (t.ScaleX < 0, t.ScaleY < 0) : (false, false);
}

/// <summary>
/// The text over the preview, drawn the way the file will have it (its font, colors, edge and band). It can be dragged to
/// any place; while the made file's own pictures play (they have the text already), only a dashed box shows where it is,
/// and it can still be dragged.
/// </summary>
public sealed class TextMark : Control, ICustomHitTest {
    static readonly IPen Dark = new Pen(Brushes.Black, 3), Dashes = new Pen(Brushes.White, 1.5, DashStyle.Dash);
    MovingOptions options = new();
    string fonts = "";
    Bitmap? picture;
    TextPlace place;
    double over, pictureScale = 1, pictureHeight;
    double across = 0.5, down = 0.88;
    Point grabbed;
    bool onlyBox, dragging, moved, drawing, again, gone;

    /// <summary>While it is dragged: the middle of the text, as parts of the picture.</summary>
    public event Action<double, double>? Moving;
    /// <summary>Let go after having been moved.</summary>
    public event Action? Moved;

    public TextMark() {
        Cursor = new Cursor(StandardCursorType.SizeAll);
        this.Tip(MovingTexts.TextDragTip);
    }

    public void Set(MovingOptions now, bool boxOnly, string fontsFolder) {
        bool same = now.Text == options.Text && now.TextSize == options.TextSize && now.TextColor == options.TextColor && now.EdgeColor == options.EdgeColor && now.Edge == options.Edge &&
            now.Font == options.Font && now.Band == options.Band && now.BandColor == options.BandColor && now.BandStrength == options.BandStrength && fontsFolder == fonts;
        options = now;
        fonts = fontsFolder;
        onlyBox = boxOnly;
        if (!dragging) { across = now.TextX; down = now.TextY; }
        if (!same || picture == null) Draw();
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); Draw(); }

    // Drawn on a worker at the screen's own dots, one at a time; the last wish wins.
    void Draw() {
        if (gone) return;
        if (drawing) { again = true; return; }
        double height = Bounds.Height, width = Bounds.Width;
        if (options.Text.Trim().Length == 0 || height < 2) { Keep(null, default, 0, 1, 0); return; }
        double scale = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * UiScale.Current;
        var o = options;
        string folder = fonts;
        drawing = true;
        Task.Run(() => {
            if (MovingText.Alone(o, width * scale, height * scale, folder) is not { } made) return ((Bitmap?)null, default(TextPlace), 0.0);
            using var bitmap = made.Picture;
            return (ScreenBitmaps.FromSeeThrough(bitmap), MovingText.Place(o, width, height, folder), made.OverX);
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            drawing = false;
            if (task.IsFaulted) ErrorLog.Quiet(task.Exception!);
            var (bitmap, where, room) = task.IsCompletedSuccessfully ? task.Result : (null, default, 0);
            if (gone) { bitmap?.Dispose(); return; }
            Keep(bitmap, where, room, scale, height);
            if (again) { again = false; Draw(); }
        }), TaskScheduler.Default);
    }

    void Keep(Bitmap? made, TextPlace where, double room, double scale, double height) {
        var old = picture;
        picture = made;
        place = where;
        over = room;
        pictureScale = scale;
        pictureHeight = height;
        old?.Dispose();
        InvalidateVisual();
    }

    // The letters' box where it is now: the middle at the place picked, all of it inside the picture where it can be.
    Rect Box() {
        if (place.IsEmpty || Bounds.Height < 2) return default;
        double grow = pictureHeight > 0 ? Bounds.Height / pictureHeight : 1, w = place.Width * grow, h = place.Height * grow, keep = place.Keep * grow;
        double Within(double middle, double half, double whole) => half * 2 >= whole ? whole / 2 : Math.Clamp(middle, half, whole - half);
        double x = Within(across * Bounds.Width, w / 2 + keep, Bounds.Width), y = Within(down * Bounds.Height, h / 2 + keep, Bounds.Height);
        return new Rect(x - w / 2, y - h / 2, w, h);
    }

    public bool HitTest(Point point) => Box() is { Width: > 0 } box && box.Inflate(new Thickness(8, 6)).Contains(point);

    public override void Render(DrawingContext context) {
        var box = Box();
        if (box.Width <= 0) return;
        if (!onlyBox && picture != null) {
            double grow = pictureHeight > 0 ? Bounds.Height / pictureHeight / pictureScale : 1;
            context.DrawImage(picture, new Rect(0, 0, picture.PixelSize.Width, picture.PixelSize.Height), new Rect(box.X - over * grow, box.Y - over * grow, picture.PixelSize.Width * grow, picture.PixelSize.Height * grow));
        }
        // A dashed box: while the pointer is on the text, while dragging, or where the made file has its text.
        if (onlyBox || dragging || IsPointerOver) {
            var line = box.Inflate(new Thickness(4 + place.Pad, 3 + place.Pad * 0.4));
            context.DrawRectangle(null, Dark, line);
            context.DrawRectangle(null, Dashes, line);
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); InvalidateVisual(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var box = Box();
        if (box.Width <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        grabbed = e.GetPosition(this) - box.Center;
        moved = false;
        dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        if (!dragging || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var at = e.GetPosition(this) - grabbed;
        moved = true;
        across = Math.Round(Math.Clamp(at.X / Bounds.Width, 0, 1) * 1000) / 1000;
        down = Math.Round(Math.Clamp(at.Y / Bounds.Height, 0, 1) * 1000) / 1000;
        // What was dragged past the picture's edge is told as where it really is.
        var box = Box();
        if (box.Width < Bounds.Width) across = Math.Round(box.Center.X / Bounds.Width * 1000) / 1000;
        if (box.Height < Bounds.Height) down = Math.Round(box.Center.Y / Bounds.Height * 1000) / 1000;
        InvalidateVisual();
        Moving?.Invoke(across, down);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (!dragging) return;
        e.Handled = true;   // the click doesn't pause the preview
        End();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); End(); }

    void End() {
        if (!dragging) return;
        dragging = false;
        InvalidateVisual();
        if (moved) Moved?.Invoke();   // a click without moving changes nothing
    }

    public void Forget() { gone = true; var old = picture; picture = null; place = default; old?.Dispose(); }

    internal Rect BoxForChecks => Box();
}
