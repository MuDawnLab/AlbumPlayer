using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Faces;

/// <summary>
/// Faces side by side, as many to a row as fit, and one more place that shows more of them. One control however many faces it
/// has: only the rows that are on screen are drawn and have pictures asked for. A click chooses a face (or lets it go), two
/// open its file; with the keyboard the arrow keys go from face to face and Space or Enter chooses.
/// </summary>
internal sealed class FaceGrid : Control {
    /// <summary>One face with its edge, and the room to the next (the old app's 72 + 4 and 4).</summary>
    public const double Cell = FacePictures.Side + 4, Gap = 4, Pitch = Cell + Gap;

    /// <summary>What the window has to do with it.</summary>
    internal interface IOwner {
        FacePictures Pictures { get; }
        bool IsChosen(FaceInfo face);
        bool IsExcluded(FaceInfo face);
        void Toggle(FaceInfo face);
        void Open(FaceInfo face);
        /// <summary>The mouse is on a face (its place in the window's list); null: on none.</summary>
        void Hover(FaceGrid grid, FaceInfo? face, Rect place);
    }

    readonly IOwner owner;
    readonly IReadOnlyList<FaceInfo> faces;
    readonly Action<int> shownChanged;
    int shown, hover = -1, pressed = -1, current = -1;
    Rect view;

    /// <param name="shown">How many show to begin with.</param>
    /// <param name="shownChanged">Told when more of them show.</param>
    public FaceGrid(IOwner owner, IReadOnlyList<FaceInfo> faces, int shown, Action<int> shownChanged) {
        this.owner = owner;
        this.faces = faces;
        this.shown = Math.Min(shown, faces.Count);
        this.shownChanged = shownChanged;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        FocusAdorner = null;
        EffectiveViewportChanged += (_, e) => {
            if (view == e.EffectiveViewport) return;
            view = e.EffectiveViewport;
            InvalidateVisual();
        };
        Tx.Follow(this, g => { g.NameFaces(); g.InvalidateVisual(); });
    }

    bool More => faces.Count > shown;
    int Places => shown + (More ? 1 : 0);

    public static int PerRow(double width) => Math.Max(1, (int)Math.Floor((width + Gap + 0.01) / Pitch));

    /// <summary>How high this many faces are in so much room (with the place for more, where there are more).</summary>
    public static double HeightFor(int faces, int shown, double width) {
        int places = Math.Min(shown, faces) + (faces > shown ? 1 : 0);
        return places == 0 ? 0 : (places + PerRow(width) - 1) / PerRow(width) * Pitch - Gap;
    }

    protected override Size MeasureOverride(Size available) {
        double width = double.IsInfinity(available.Width) ? 10 * Pitch : available.Width;
        return new Size(Math.Min(width, Math.Max(0, Places * Pitch - Gap)), HeightFor(faces.Count, shown, width));
    }

    Rect PlaceOf(int index) {
        int per = PerRow(Bounds.Width);
        return new Rect(index % per * Pitch, index / per * Pitch, Cell, Cell);
    }

    int At(Point at) {
        if (at.X < 0 || at.Y < 0) return -1;
        int per = PerRow(Bounds.Width), column = (int)(at.X / Pitch), row = (int)(at.Y / Pitch);
        if (column >= per || at.X - column * Pitch > Cell || at.Y - row * Pitch > Cell) return -1;
        int index = row * per + column;
        return Available(index) ? index : -1;
    }

    IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : Brushes.Gray;

    bool Available(int i) => i >= 0 && i < Places && (i == shown || !owner.IsExcluded(faces[i]));
    int SkipEmpty(int i, int step) {
        while (i >= 0 && i < Places && !Available(i)) i += step;
        return i;
    }

    void NameFaces() => AutomationProperties.SetName(this, FaceTexts.Faces.Format(faces.Count(f => !owner.IsExcluded(f))));

    public void AfterRemoval() {
        if (current >= 0 && !Available(current)) {
            int next = SkipEmpty(current, 1);
            current = next < Places ? next : SkipEmpty(current, -1);
        }
        pressed = -1;
        Hover(-1);
        NameFaces();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) {
        // (Something to be under the mouse everywhere, between the faces too.)
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        int per = PerRow(Bounds.Width);
        int firstRow = Math.Max(0, (int)Math.Floor(view.Top / Pitch)), lastRow = (int)Math.Floor(Math.Min(view.Bottom, Bounds.Height) / Pitch);
        var missing = new List<FaceInfo>();
        IBrush line = Brush("Line"), focus = Brush("FocusLine"), strong = Brush("StrongLine"), panel = Brush("Raised"), text = Brush("Text");
        for (int row = firstRow; row <= lastRow; row++)
            for (int i = row * per; i < Math.Min(Places, (row + 1) * per); i++) {
                if (!Available(i)) continue;
                var place = PlaceOf(i);
                if (i == shown) {
                    context.DrawRectangle(panel, new Pen(i == hover ? strong : line), place.Deflate(0.5), 6, 6);
                    var words = Words("+" + (faces.Count - shown).ToString("N0", L.Culture), 14, text, place.Width - 6, 1);
                    context.DrawText(words, new Point(place.X + (place.Width - words.Width) / 2, place.Y + (place.Height - words.Height) / 2));
                } else {
                    var face = faces[i];
                    var inside = place.Deflate(2);
                    var picture = owner.Pictures.Get(face);
                    // (Square: its corners are under the round edge that is drawn over them.)
                    if (picture != null) context.DrawImage(picture, new Rect(picture.Size), inside);
                    else {
                        context.FillRectangle(Brushes.Black, inside);
                        if (!owner.Pictures.IsMissing(face)) missing.Add(face);
                        else {
                            var words = Words(face.Picture.Name, 10.5, Brushes.White, inside.Width - 8, 4);
                            context.DrawText(words, new Point(inside.X + 4, inside.Y + Math.Max(2, (inside.Height - words.Height) / 2)));
                        }
                    }
                    bool chosen = owner.IsChosen(face);
                    context.DrawRectangle(null, new Pen(chosen ? focus : i == hover ? strong : line, chosen ? 3 : 2), place.Deflate(chosen ? 1.5 : 1), 6, 6);
                }
                if (i == current && IsFocused) context.DrawRectangle(null, new Pen(text, 1, new DashStyle([2, 2], 0)), place.Deflate(4.5), 4, 4);
            }
        owner.Pictures.Want(this, missing);
    }

    FormattedText Words(string words, double size, IBrush brush, double width, int lines) => new(words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(TextElementFont()), size, brush) {
        MaxTextWidth = Math.Max(1, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis,
    };
    FontFamily TextElementFont() => this.TryFindResource("AppFont", ActualThemeVariant, out object? font) && font is FontFamily family ? family : FontFamily.Default;

    /// <summary>The choice or a picture changed.</summary>
    public void Redraw() => InvalidateVisual();

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        Hover(At(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e) {
        base.OnPointerExited(e);
        Hover(-1);
    }

    void Hover(int index) {
        if (index == hover) return;
        hover = index;
        owner.Hover(this, index >= 0 && index < shown ? faces[index] : null, index < 0 ? default : PlaceOf(index));
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        pressed = At(e.GetPosition(this));
        if (pressed < 0) return;
        e.Handled = true;
        current = pressed;
        Focus(NavigationMethod.Pointer);
        // (Two clicks choose and let go again: what was chosen is as before, and the file opens.)
        if (e.ClickCount == 2 && pressed < shown) owner.Open(faces[pressed]);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        int was = pressed;
        pressed = -1;
        if (was < 0 || e.InitialPressMouseButton != MouseButton.Left || At(e.GetPosition(this)) != was) return;
        e.Handled = true;
        Do(was);
    }

    void Do(int index) {
        if (!Available(index)) return;
        if (index == shown && More) ShowMore();
        else if (index >= 0 && index < shown) { owner.Toggle(faces[index]); InvalidateVisual(); }
    }

    /// <summary>How many more show with one click (the old app's MoreFaces).</summary>
    public const int MoreFaces = 120;

    void ShowMore() {
        shown = Math.Min(faces.Count, shown + MoreFaces);
        shownChanged(shown);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || Places == 0) return;
        int per = PerRow(Bounds.Width), to = current;
        switch (e.Key) {
            case Key.Left: to = SkipEmpty(current - 1, -1); break;
            case Key.Right: to = SkipEmpty(current + 1, 1); break;
            case Key.Up: to = SkipEmpty(current - per, -per); break;
            case Key.Down: to = SkipEmpty(current + per, per); break;
            case Key.Home: to = SkipEmpty(0, 1); break;
            case Key.End: to = SkipEmpty(Places - 1, -1); break;
            case Key.Space or Key.Enter: e.Handled = true; Do(current); return;
            default: return;
        }
        // (Past the ends the keys are the window's: it scrolls.)
        if (to < 0 || to >= Places) return;
        e.Handled = true;
        current = to;
        this.BringIntoView(PlaceOf(to));
        InvalidateVisual();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); if (current < 0) current = SkipEmpty(0, 1); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnDetachedFromVisualTree(e);
        owner.Pictures.Want(this, []);
        Hover(-1);
    }

    // For the checks.
    internal IReadOnlyList<FaceInfo> FacesForChecks => faces;
    internal int ShownForChecks => shown;
    internal Rect PlaceForChecks(int index) => PlaceOf(index);
    internal void ClickForChecks(int index) => Do(index);
}
