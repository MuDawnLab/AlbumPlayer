using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Making;

/// <summary>
/// [Whole picture] [Only a part], and what a spot has besides the five lines: its shape, [Delete], [Undo] and its soft edge. The
/// same in the adjust panel of a large view, in the thumbnail column and in making a moving picture; whoever holds it puts
/// <see cref="Feather"/> under its own lines, which are the spot's while [Only a part] is on.
/// </summary>
public sealed class SpotBar : StackPanel {
    readonly Button[] modes, shapes;
    readonly Button delete, undo;
    readonly StackPanel own = new() { Spacing = 4, IsVisible = false };
    readonly TextBlock says = MakingParts.Say(ViewerTexts.SpotSays, 12, subtle: true, wrap: true);
    readonly NamesWithKeys names = new(66);
    bool showing;

    /// <summary>What to do is written under the buttons. (Where there is little room it is not: the tip and the corner of the video say it.)</summary>
    public bool Says { get => says.IsVisible; set { if (says.IsVisible != value) says.IsVisible = value; } }

    /// <summary>The line of the soft edge.</summary>
    public AdjustRow Feather { get; }

    /// <param name="done">The person is done with the line (Esc); null: the moving picture it is in has the keys again.</param>
    /// <param name="deleteKey">The key that deletes the chosen part now (in the large view the one the original's Recycle Bin has); null:
    /// Delete, which is not changed.</param>
    public SpotBar(Action<bool> mode, Action<SpotShape> shape, Action<int> feather, Action delete, Action undo, Action? done = null, double sliderFrom = 160, Func<string>? deleteKey = null) {
        Spacing = 4;
        (var modeBox, modes) = MakingParts.Segment([ViewerTexts.SpotWhole, ViewerTexts.SpotOnly], ViewerTexts.SpotOnly, i => mode(i == 1));
        modes[0].Tip(ViewerTexts.SpotWholeTip, ViewerTexts.SpotWhole);
        modes[1].Tip(ViewerTexts.SpotOnlyTip, ViewerTexts.SpotOnly);
        (var shapeBox, shapes) = MakingParts.Segment([ViewerTexts.SpotBox, ViewerTexts.SpotEllipse], ViewerTexts.SpotBox, i => shape(i == 1 ? SpotShape.Ellipse : SpotShape.Box));
        this.delete = MakingParts.Btn(ViewerTexts.SpotDelete, delete);
        Avalonia.Automation.AutomationProperties.SetName(this.delete, ViewerTexts.SpotDelete.Now);
        this.undo = MakingParts.Btn(ViewerTexts.Undo, undo).Tip(ViewerTexts.SpotUndoTip, ViewerTexts.Undo);
        // (No button takes the keyboard: every key goes on working.)
        foreach (var button in modes.Concat(shapes).Append(this.delete).Append(this.undo)) button.Focusable = false;
        own.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 5, LineSpacing = 4, Children = { shapeBox, this.delete, this.undo } });
        own.Children.Add(says);
        Feather = new AdjustRow(names, ViewerTexts.SpotFeather, 0, 100, v => { if (!showing) feather(v); }) { SliderFrom = sliderFrom, Done = done, IsVisible = false };
        Children.Add(modeBox);
        Children.Add(own);
        // (The tip says the key it has now:, 13.)
        void Write() {
            names.Write();
            string key = deleteKey?.Invoke() ?? "Delete";
            ToolTip.SetTip(this.delete, TextRules.KeepWords(key.Length > 0 ? ViewerTexts.SpotDeleteTip.Format(key) : ViewerTexts.SpotDeleteTipNoKey.Now));
            Avalonia.Automation.AutomationProperties.SetName(this.delete, ViewerTexts.SpotDelete.Now);
        }
        Tx.Follow(this, _ => Write());
        AttachedToVisualTree += (_, _) => Write();
        Show(SpotStatus.None);
    }

    internal StackPanel OwnForChecks => own;
    internal (Button Whole, Button Only, Button Box, Button Ellipse, Button Delete, Button Undo) ButtonsForChecks => (modes[0], modes[1], shapes[0], shapes[1], delete, undo);

    public void Show(SpotStatus now) {
        showing = true;
        MakingParts.Show(modes, now.Editing ? 1 : 0);
        modes[1].IsEnabled = now.Available;
        if (own.IsVisible != now.Editing) {
            own.IsVisible = Feather.IsVisible = now.Editing;
            if (now.Editing) { Layouts.Renew(own); Layouts.Renew(Feather); }
        }
        MakingParts.Show(shapes, now.Shape == SpotShape.Ellipse ? 1 : 0);
        delete.IsEnabled = now.Chosen;
        undo.IsEnabled = now.CanUndo;
        Feather.Show(now.Feather);
        showing = false;
    }
}

/// <summary>
/// The spots over the preview of a moving picture: their lines, and the mouse on them while they are drawn (<see cref="SpotModel"/>;
/// the same shapes the player draws, <see cref="SpotLook"/>). While they are not, nothing of it is there and nothing under it is
/// covered. The preview shows the cut, turned and perhaps mirrored; the spots lie on the original's upright picture.
/// </summary>
public sealed class SpotLayer : Control, ICustomHitTest {
    SpotModel? model;
    Func<double, double, AreaView>? place;
    bool flipX, flipY, held;
    StandardCursorType? shown;

    /// <summary>The spots are other ones now.</summary>
    public event Action? Changed;
    /// <summary>Another one is chosen.</summary>
    public event Action? Chose;
    /// <summary>One more than there can be was begun.</summary>
    public event Action? Full;

    /// <param name="place">How a preview this big shows the original's upright picture (before it is mirrored).</param>
    public void Use(SpotModel model, Func<double, double, AreaView> place) { this.model = model; this.place = place; InvalidateVisual(); }

    public void Flip(bool x, bool y) { if ((flipX, flipY) == (x, y)) return; (flipX, flipY) = (x, y); InvalidateVisual(); }

    bool On => model is { Editing: true };
    public bool HitTest(Point point) => On;

    AreaView View => place != null && Bounds.Width > 0 && Bounds.Height > 0 ? place(Bounds.Width, Bounds.Height) : default;
    // Mirrored, both ways: from the screen to the preview's own places and back.
    PointD Seen(double x, double y) => new(flipX ? Bounds.Width - x : x, flipY ? Bounds.Height - y : y);

    public override void Render(DrawingContext context) {
        if (!On || model is not { } now) return;
        foreach (var piece in SpotLook.Of(now, View)) {
            var shape = new StreamGeometry();
            using (var to = shape.Open()) {
                to.SetFillRule(FillRule.NonZero);
                foreach (var line in piece.Shape) {
                    to.BeginFigure(At(line[0]), true);
                    for (int i = 1; i < line.Length; i++) to.LineTo(At(line[i]));
                    to.EndFigure(true);
                }
            }
            context.DrawGeometry(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(piece.White ? Colors.White : Colors.Black, piece.Opacity), null, shape);
        }
        Point At(PointD p) { var q = Seen(p.X, p.Y); return new Point(q.X, q.Y); }
    }

    void ShowCursor(PointD p) {
        var at = model!.PointerAt(View, p);
        // (Mirrored one way, a corner pulls along the other diagonal.)
        if (flipX != flipY) at = at == AreaPointer.DiagonalDown ? AreaPointer.DiagonalUp : at == AreaPointer.DiagonalUp ? AreaPointer.DiagonalDown : at;
        var kind = at switch {
            AreaPointer.Move => StandardCursorType.SizeAll, AreaPointer.Horizontal => StandardCursorType.SizeWestEast, AreaPointer.Vertical => StandardCursorType.SizeNorthSouth,
            AreaPointer.DiagonalDown => StandardCursorType.TopLeftCorner, AreaPointer.DiagonalUp => StandardCursorType.TopRightCorner, _ => StandardCursorType.Cross,
        };
        if (kind == shown) return;
        shown = kind;
        Cursor = new Cursor(kind);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        if (!On || model is not { } now) return;
        e.Handled = true;
        var at = e.GetPosition(this);
        var p = Seen(at.X, at.Y);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed) { if (!held && now.DeleteAt(View, p)) { InvalidateVisual(); Changed?.Invoke(); } return; }
        if (!buttons.IsLeftButtonPressed || !now.Press(View, p, out bool full)) return;
        held = true;
        e.Pointer.Capture(this);
        InvalidateVisual();
        Chose?.Invoke();
        if (full) Full?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        if (!On || model is not { } now) return;
        var at = e.GetPosition(this);
        var p = Seen(at.X, at.Y);
        if (held) { now.Drag(View, p, e.KeyModifiers.HasFlag(KeyModifiers.Shift)); InvalidateVisual(); } else ShowCursor(p);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (!On) return;
        e.Handled = true;   // (a click here doesn't pause the preview)
        if (!held || model is not { } now) return;
        held = false;
        var at = e.GetPosition(this);
        bool changed = now.Release(View, Seen(at.X, at.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (changed) Changed?.Invoke(); else Chose?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); Cancel(); }

    /// <summary>A drag that is on ends without changing anything. True: there was one.</summary>
    public bool Cancel() {
        if (!held) return false;
        held = false;
        model?.Cancel();
        InvalidateVisual();
        return true;
    }
}
