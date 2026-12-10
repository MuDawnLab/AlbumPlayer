using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Making;

using Grid = Avalonia.Controls.Grid;

// Changing where it is cut, right here. [Crop] shows the scene now on screen whole, with the same frame as when a
// cover is made (drag corners and edges, wheel, keep the shape, width: height numbers). [Crop here] cuts it there
// from then on.
public sealed partial class MovingPane {
    Panel? cropHost;
    CropSurface? cropSurface;
    CropFrame? cropFrame;
    GridPeek? cropPeek;
    bool heldBeforeCrop, columnBeforeCrop;

    void EditCrop() {
        if (cropHost != null || !ready) return;
        adjust.SetSpotMode(false);
        heldBeforeCrop = held;
        // In a narrow view the choices opened there step aside while the frame is up, so the scene has the width (and
        // the buttons under it fewer rows); they come back when it closes.
        columnBeforeCrop = NarrowNow && openedHere;
        if (columnBeforeCrop) { openedHere = false; hintsMeasured = false; Fit(); }
        held = true;
        stage.Hold = true;
        liveEngine?.MovingSetPaused(true);
        SetStatus();
        // The scene now on screen, whole: no cut, no turn (the frame below turns it).
        var frame = cropFrame = new CropFrame(width, height) { GridCell = AppState.Settings.CellShape, SnapPixels = AppState.Settings.Get(AppSettings.SnapPixels), PinTopOnWheel = AppState.Settings.Get(AppSettings.PinTopOnWheel), WheelFactor = 1 + AppState.Settings.Get(AppSettings.FrameWheel) / 100.0, LockShape = false };
        frame.Set(crop, turn);
        var surface = cropSurface = new CropSurface(frame);
        double at = Here;
        var look = adjust.Values;
        var spotsNow = spots;
        scenes?.Exact(Math.Min(at, Math.Max(0, model.Duration - 1)), got => {
            Bitmap? picture = null;
            try { if (got != null) { using var small = CoverRender.NoLongerThan(CoverRender.FromFrame(got), 1600); CoverRender.Adjust(small, look, spotsNow, SpotMap.Whole(small.Width, small.Height)); picture = ScreenBitmaps.From(small); } }
            catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            Dispatcher.UIThread.Post(() => { if (gone || cropSurface != surface || picture == null) picture?.Dispose(); else { surface.Show(picture); cropPeek?.InvalidateVisual(); CropReadyForChecks = true; } });
        });

        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        // How it shows in the grid, very small, and the grid's own shapes.
        var peek = new GridPeek { Width = 96, Height = 42, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) }.Tip(CoverTexts.Peek);
        peek.Paint = surface.DrawInto;
        cropPeek = peek;
        var filled = MakingParts.Say(null, 12, subtle: true);
        filled.Margin = new Thickness(0, 0, 12, 0);
        bar.Children.Add(peek);
        bar.Children.Add(filled);
        Button Add(LocalText? words, LocalText tip, Action act, double right = 4) {
            var b = MakingParts.Btn(words, act).Tip(tip, words);
            b.Margin = new Thickness(0, 2, right, 2);
            b.Padding = new Thickness(8, 0, 8, 1);
            bar.Children.Add(b);
            return b;
        }
        double cell = AppState.Settings.CellShape;
        bool wideTiles = AppState.Settings.Get(AppSettings.WideTiles);
        void Cells(int count, LocalText words) {
            var b = Add(words, words, () => frame.FillShape(CoverShapes.Cells(cell, count)));
            Tx.Follow(b, x => ToolTip.SetTip(x, TextRules.KeepWords(CoverTexts.CellsTip(count, cell))));
        }
        Cells(1, CoverTexts.OneCell);
        if (wideTiles) Cells(2, CoverTexts.TwoCells);
        foreach (var (w, h) in new[] { (9, 16), (1, 1), (16, 9) }) {
            var b = MakingParts.Btn(null, () => frame.FillShape((double)w / h));
            b.Content = w + ":" + h;
            b.Margin = new Thickness(0, 2, w == 16 ? 12 : 4, 2);
            b.Padding = new Thickness(8, 0, 8, 1);
            AutomationProperties.SetName(b, w + ":" + h);
            bar.Children.Add(b);
        }
        var keep = MakingParts.Check(CoverTexts.KeepShape, false, on => frame.LockShape = on).Tip(CoverTexts.KeepShapeTip, CoverTexts.KeepShape);
        bar.Children.Add(keep);

        // The shape as short numbers (9 : 16). It is used once both are typed: Enter, or when the keyboard leaves both boxes.
        TextBox Box(LocalText tip) => new TextBox { Classes = { "number" }, Width = 54, MinWidth = 0, MinHeight = 27, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 8, HorizontalContentAlignment = HorizontalAlignment.Center }.Tip(tip);
        var across = Box(CoverTexts.WidthBox);
        var tall = Box(CoverTexts.HeightBox);
        string shownAcross = "", shownTall = "";
        void ShowShape(bool force = false) {
            if (!force && (across.IsFocused || tall.IsFocused)) return;
            var (w, h) = CoverShapes.Numbers(frame.Aspect);
            across.Text = shownAcross = w;
            tall.Text = shownTall = h;
        }
        void ApplyShape() {
            if (across.Text == shownAcross && tall.Text == shownTall) return;
            double typed = CoverShapes.FromNumbers(across.Text, tall.Text);
            if (typed > 0) { frame.SetAspect(typed); shownAcross = across.Text ?? ""; shownTall = tall.Text ?? ""; } else ShowShape(true);
        }
        var boxes = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { across, new TextBlock { Text = ":", Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center }, tall } };
        foreach (var box in new[] { across, tall }) {
            box.KeyDown += (_, e) => {
                if (e.Key == Key.Enter) { ApplyShape(); surface.Focus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { ShowShape(true); surface.Focus(); e.Handled = true; }
            };
            // (Only when the keyboard has left both.)
            box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => { if (cropSurface == surface && !across.IsFocused && !tall.IsFocused) { ApplyShape(); ShowShape(); } });
        }
        bar.Children.Add(boxes);
        var none = MakingParts.Btn(MovingTexts.NoCrop, () => frame.WholePicture());
        none.Margin = new Thickness(12, 2, 0, 2);
        var cancel = MakingParts.Btn(MovingTexts.Cancel, CloseCrop);
        cancel.Margin = new Thickness(12, 2, 0, 2);
        var use = MakingParts.Btn(MovingTexts.CropHere, UseCrop, primary: true);
        use.Margin = new Thickness(6, 2, 0, 2);
        foreach (var b in new[] { none, cancel, use }) bar.Children.Add(b);
        void Show() {
            peek.InvalidateVisual();
            var (span, fill) = GridPeek.Fit(frame.Aspect, cell, wideTiles);
            peek.Show(frame.Aspect, cell, wideTiles);
            filled.Text = span > 1 ? MovingTexts.CellMany.Format((int)Math.Round(fill * 100), span) : MovingTexts.CellOne.Format((int)Math.Round(fill * 100));
            ShowShape();
        }
        surface.FrameChanged += Show;
        Show();

        var note = MakingParts.Say(MovingTexts.CropNote, 12, subtle: true);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Margin = new Thickness(0, 6, 0, 0);
        var dock = new DockPanel();
        DockPanel.SetDock(note, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        dock.Children.Add(note);
        dock.Children.Add(bar);
        dock.Children.Add(surface);
        // (Where even so there is less room than the bar needs, the bar stays inside the place of the scene and is not
        // drawn over the strip under it.)
        cropHost = new Panel { Children = { dock }, ClipToBounds = true };
        MakingParts.Paint(cropHost, Panel.BackgroundProperty, "Paper");
        if (liveMounted && liveCenter != null) {
            if (liveVideo != null) liveVideo.IsVisible = false;
            stageCell.IsVisible = false;
            liveCenter.Children.Add(cropHost);
        } else {
            Grid.SetColumnSpan(cropHost, 2);
            middle.Children.Add(cropHost);
        }
        (CropBar, CropNoneForChecks, CropCancelForChecks, CropUseForChecks, CropBoxesForChecks, CropKeepForChecks) = (bar, none, cancel, use, (across, tall), keep);
        Dispatcher.UIThread.Post(() => surface.Focus());
    }

    internal WrapPanel? CropBar { get; private set; }
    internal Button? CropNoneForChecks { get; private set; }
    internal Button? CropCancelForChecks { get; private set; }
    internal Button? CropUseForChecks { get; private set; }
    internal CheckBox? CropKeepForChecks { get; private set; }
    internal (TextBox Across, TextBox Tall) CropBoxesForChecks { get; private set; }
    internal CropSurface? CropSurfaceForChecks => cropSurface;
    internal CropFrame? CropFrameForChecks => cropFrame;
    internal bool CropReadyForChecks { get; private set; }

    void CloseCrop() {
        if (cropHost == null) return;
        if (liveMounted && liveCenter != null) {
            liveCenter.Children.Remove(cropHost);
            if (liveShowingReal) stageCell.IsVisible = true;
            else if (liveVideo != null) liveVideo.IsVisible = true;
        } else {
            middle.Children.Remove(cropHost);
        }
        cropHost = null;
        cropSurface?.Show(null);
        cropSurface = null;
        cropFrame = null;
        cropPeek = null;
        CropReadyForChecks = false;
        // Back to the window as it was: playing again if it was playing.
        if (!heldBeforeCrop && held) {
            held = false;
            stage.Hold = false;
            if (LiveVideoOn) liveEngine?.MovingSetPaused(false);
        }
        if (columnBeforeCrop) {
            columnBeforeCrop = false;
            if (NarrowNow && !openedHere) { openedHere = true; hintsMeasured = false; Fit(); }
        }
        SetStatus();
        TakeKeys();
    }

    void UseCrop() {
        if (cropFrame is not { } frame) return;
        var cut = frame.Fraction;
        double angle = frame.Rotation;
        CloseCrop();
        if (cut == crop && angle == turn) return;
        UseCut(cut, angle);
        // Everything read with the old cut is read again: the preview's scenes, the strip, the made file.
        strip.Renew(keep: false);
        Fit();
        SyncLive();
        NewDraft();
        ShowAll();
        UpdateSummary();
    }
}
