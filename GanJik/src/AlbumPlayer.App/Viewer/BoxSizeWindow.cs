using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// Aspect ratio and pixel-dimension popup above [Shape and size] in the row under the crop box.
/// Supports aspect presets (free, original, 1:1, 4:5, 4:3, 16:9, 9:16, current cell) and width×height inputs. A shape is kept as soon as it is
/// clicked, a number when Enter is pressed or the keyboard leaves its box. It goes like a menu when something else
/// comes forward, when the box is no longer being drawn, and with Esc.
/// </summary>
public sealed class BoxSizeWindow : ToolWindow {
    // Each shape button, and the shape it keeps for the photo on screen (0: any shape).
    readonly List<(Button Button, Func<ViewerStatus, double> Shape)> shapes = new();
    readonly TextBox wide, tall;
    readonly TextBlock range;
    bool leaving;

    public BoxSizeWindow(ViewerWindow viewer) : base(viewer) {
        Title = PhotoCutTexts.SizeTitle.Now;
        var shapeRow = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6, MaxWidth = 340 };
        void Shape(string name, Func<ViewerStatus, double> of) {
            var button = Small(name, () => Viewer.Engine?.AreaRatio(of(Viewer.Status)));
            shapes.Add((button, of));
            shapeRow.Children.Add(button);
        }
        Shape(ViewerTexts.AreaFree.Now, _ => 0);
        Shape(PhotoCutTexts.SizeOriginal.Now, s => s.UprightAspect);
        foreach (var (w, h) in new[] { (1, 1), (4, 5), (4, 3), (16, 9), (9, 16) }) Shape(w + ":" + h, _ => w / (double)h);
        double cell = AppState.Settings.CellShape;
        Shape(PhotoCutTexts.SizeCell.Now + " " + CoverShapes.Name(cell), _ => cell);
        // (The grid's two and three cells, as the row of a thumbnail's box has them, for those who show wide thumbnails.)
        if (AppState.Settings.Get(AppSettings.WideTiles))
            for (int n = 2; n <= 3; n++) {
                double cells = CoverShapes.Cells(cell, n);
                Shape(PhotoCutTexts.SizeCells.Format(n) + " " + CoverShapes.Name(cells), _ => cells);
            }

        wide = NumberBox(66, text => Apply(text, 'w'), PhotoCutTexts.SizeWidth.Now);
        tall = NumberBox(66, text => Apply(text, 'h'), PhotoCutTexts.SizeHeight.Now);
        var sizeRow = new StackPanel {
            Orientation = Orientation.Horizontal,
            Children = { Label(PhotoCutTexts.SizeWidth.Now), wide, Label("×", 6), Label(PhotoCutTexts.SizeHeight.Now), tall, Label("px", 6) },
        };
        range = new TextBlock { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock Heading(LocalText text, double top) =>
            new() { Text = text.Now, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, top, 0, 6) };
        Inside = new StackPanel { Children = { Heading(PhotoCutTexts.SizeRatio, 0), shapeRow, Heading(PhotoCutTexts.SizePixels, 12), sizeRow, range } };

        // Like a menu: it goes when something else comes forward (a number being typed is taken first).
        Deactivated += (_, _) => {
            if (leaving) return;
            Dispatcher.UIThread.Post(() => { if (leaving || IsActive) return; LetGoOfKeys(); Close(); }, DispatcherPriority.Background);
        };
        Closed += (_, _) => leaving = true;
    }

    // The smallest box the large view keeps is half a percent of the photo each way.
    static int Least(int side) => Math.Max(1, (int)Math.Ceiling(side * 0.005));

    void Apply(string text, char which) {
        var s = Viewer.Status;
        if (leaving || s.PictureWidth <= 0 || s.PictureHeight <= 0) return;
        if (Number(text) is not { } value || !(value > 0)) { Refresh(s); return; }
        int most = which == 'w' ? s.PictureWidth : s.PictureHeight;
        value = Math.Clamp(Math.Round(value), Least(most), most);
        Viewer.Engine?.AreaPixels(which == 'w' ? value : null, which == 'h' ? value : null, which);
    }

    protected override void Refresh(ViewerStatus s) {
        if (leaving) return;
        // (The box is done, or the photo went: nothing here applies any more.)
        if (!s.AreaAvailable || !s.AreaEditing || s.Item is not { Kind: MediaKind.Photo } && !s.VideoOn) {
            Dispatcher.UIThread.Post(() => { if (!leaving) Close(); });
            return;
        }
        // The shape kept is lit: the first one that is it ([As the photo] before 4:3 on a 4:3 photo).
        bool lit = false;
        foreach (var (button, of) in shapes) {
            double shape = of(s);
            bool on = !lit && (shape <= 0 ? !s.AreaLocked : s.AreaLocked && s.AreaShape > 0 && Math.Abs(s.AreaShape / shape - 1) < 0.005);
            lit |= on;
            button.Classes.Set("chosen", on);
        }
        int w = s.PictureWidth, h = s.PictureHeight;
        if (s.Area is { } box && w > 0 && h > 0) {
            if (!wide.IsFocused) wide.Text = ((int)Math.Round(box.Fraction.Width * w)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!tall.IsFocused) tall.Text = ((int)Math.Round(box.Fraction.Height * h)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        range.Text = w <= 0 || h <= 0 ? ""
            : PhotoCutTexts.SizeRange.Format(Least(w).ToString("N0", L.Culture), w.ToString("N0", L.Culture), Least(h).ToString("N0", L.Culture), h.ToString("N0", L.Culture))
              + (s.AreaLocked ? "\n" + PhotoCutTexts.SizeKept.Now : "");
    }
}
