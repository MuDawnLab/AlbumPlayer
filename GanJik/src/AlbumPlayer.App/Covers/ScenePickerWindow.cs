using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// "Choose a scene": the scenes before and after a moment of a video, side by side, to pick the one a cover is
/// made from. The list is made only when this window is opened (opening a video never walks through the file),
/// one scene at a time from the nearest outwards, so the first ones are there at once and the window is usable
/// while the rest arrive. The size of the scenes and the time between them can be changed.
/// The scenes show what is in the frame, turned as it is, when the person has said what that is. Those that were read are
/// kept while the window is up, and the ones a page further on and back are read once all of this page are there (the old
/// app's FramePicker): going to and fro never shows an empty place twice.
/// </summary>
public sealed class ScenePickerWindow : AppWindow {
    const int Before = 8, Count = 24;
    // As much as the old app kept; past it, the ones furthest from what is shown go.
    const long MostKept = 200L << 20;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly ScenePeek scenes;
    readonly double durationMs;
    readonly AdjustValues adjust;
    readonly (CropFraction Crop, double Turn)? frame;
    readonly CoverPlan? plan;
    readonly Action<double> chosen;
    readonly WrapPanel list = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(10) };
    readonly Slider sizeSlider = new() { Minimum = 120, Maximum = 420, Width = 150, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
    readonly TextBox stepBox = new() { Classes = { "number" }, Width = 62, MinWidth = 0, MinHeight = 28, Padding = new Thickness(7, 3), FontSize = 12.5, MaxLength = 7, VerticalAlignment = VerticalAlignment.Center };
    readonly Button use;
    readonly ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly List<(double Ms, Button Tile, Image Picture)> tiles = new();
    double centerMs, stepMs, picked = -1;
    // The scene that stays where it is on screen when the scenes change size or the window does, and how far down what is
    // seen its middle is (0 the top, 1 the bottom).
    (Button Tile, double Place)? anchor;
    // Another window is in front: nothing is read until this one is (the old app's PauseReading).
    bool behind;
    // What has been read, by its moment (in whole microseconds), and what could not be.
    readonly Dictionary<long, Bitmap> kept = new();
    readonly HashSet<long> failed = new();
    long keptBytes;
    bool reading, gone;

    /// <summary>Opens the list around a moment; <paramref name="chosen"/> is told the moment that was picked.</summary>
    /// <param name="frame">What is cut out of the scenes and how it is turned; null: the scenes are shown whole.</param>
    public static ScenePickerWindow Choose(Window owner, ScenePeek scenes, double aroundMs, double durationMs, double stepMs, AdjustValues adjust, (CropFraction Crop, double Turn)? frame, Action<double> chosen) {
        var window = new ScenePickerWindow(scenes, aroundMs, durationMs, stepMs, adjust, frame, chosen) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Show(owner);
        return window;
    }

    ScenePickerWindow(ScenePeek scenes, double aroundMs, double durationMs, double stepMs, AdjustValues adjust, (CropFraction Crop, double Turn)? frame, Action<double> chosen) : base(false) {
        this.scenes = scenes;
        this.durationMs = durationMs;
        this.adjust = adjust;
        this.frame = frame;
        plan = frame is { } cut && scenes.Width > 0 && scenes.Height > 0 ? CoverPlan.From(scenes.Width, scenes.Height, cut.Crop, cut.Turn).Inside() : null;
        this.chosen = chosen;
        centerMs = aroundMs;
        this.stepMs = Math.Max(1, stepMs);
        SetBaseSize(940, 620, 420, 320);
        Tx.Follow(this, w => w.Title = CoverTexts.PickerTitle.Now);
        ShowInTaskbar = false;

        var earlier = Plain(CoverTexts.PickerEarlier, () => Move(-1));
        var later = Plain(CoverTexts.PickerLater, () => Move(1));
        sizeSlider.Value = Math.Clamp(AppState.Settings.UiNumber("sceneSize", 200, 120, 420), 120, 420);
        sizeSlider.ValueChanged += (_, _) => { Resize(); AppState.Remember("sceneSize", ((int)sizeSlider.Value).ToString(Inv)); };
        stepBox.Text = (this.stepMs / 1000).ToString("0.###", L.Culture);
        stepBox.Hint(CoverTexts.PickerStep);
        stepBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { StepTyped(); e.Handled = true; } };
        stepBox.LostFocus += (_, _) => StepTyped();
        var top = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(10, 8, 10, 4) };
        top.Children.Add(earlier);
        top.Children.Add(later);
        top.Children.Add(Label(CoverTexts.PickerSize, 10));
        top.Children.Add(sizeSlider);
        top.Children.Add(Label(CoverTexts.PickerStep, 10));
        top.Children.Add(stepBox);
        top.Children.Add(Label(CoverTexts.Seconds, 0));

        use = Plain(CoverTexts.PickerUse, UsePicked);
        use.Classes.Add("chosen");
        use.IsEnabled = false;
        var close = Plain(CoverTexts.Close, Close);
        var hint = new TextBlock { FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 12, 0) }.Text(CoverTexts.PickerHint);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        // The scenes show with the brightness the video is watched with: that is said beside the buttons (the old app's brightnessNote).
        if (Light.Level(adjust.Brightness) != 0) {
            var light = new TextBlock { FontSize = 11.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Tx.Follow(light, t => t.Text = ViewerTexts.BrightnessNote.Format(Light.Level(adjust.Brightness), ViewerTexts.StyleName(Light.Style(adjust.Brightness)).Now));
            buttons.Children.Add(light);
            BrightnessNoteForChecks = light;
        }
        buttons.Children.Add(use);
        buttons.Children.Add(close);
        var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 10), LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(hint);

        var whole = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        whole.Children.Add(top);
        whole.Children.Add(bottom);
        scroller.Content = list;
        scroller.ScrollChanged += (_, e) => {
            // The scenes were laid out anew (their size, or the window's): the scene that was kept in view is again where it was.
            // Scrolled by the person: the scene to keep is found anew.
            if (e.ExtentDelta.Length > 0.01 || e.ViewportDelta.Length > 0.01) PutAnchor(); else anchor = Anchor();
        };
        whole.Children.Add(scroller);
        Body = whole;
        Deactivated += (_, _) => behind = true;
        Activated += (_, _) => { behind = false; Read(); };
        Closed += (_, _) => {
            gone = true;
            Clear();
            foreach (var picture in kept.Values) picture.Dispose();
            kept.Clear();
        };
        Fill();
    }

    static Button Plain(LocalText label, Action click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 28, MinWidth = 0, Padding = new Thickness(10, 3, 10, 4), FontSize = 12.5 }.Label(label);
        button.Click += (_, _) => click();
        return button;
    }

    static TextBlock Label(LocalText text, double left) =>
        new TextBlock { FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 0, 0) }.Text(text);

    void StepTyped() {
        string text = (stepBox.Text ?? "").Trim();
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double seconds) && !double.TryParse(text, NumberStyles.Float, Inv, out seconds)) return;
        if (!double.IsFinite(seconds) || seconds <= 0) return;
        double ms = Math.Clamp(seconds * 1000, 1, 600000);
        if (Math.Abs(ms - stepMs) < 0.5) return;
        stepMs = ms;
        Fill();
    }

    double Page(int direction) => Math.Clamp(centerMs + direction * (Count - 4) * stepMs, 0, Math.Max(0, durationMs - 1));

    void Move(int direction) {
        centerMs = Page(direction);
        Fill();
    }

    void Clear() {
        foreach (var (_, _, picture) in tiles) picture.Source = null;
        tiles.Clear();
        list.Children.Clear();
    }

    // The moments of a page, the one it is around in the ninth place.
    List<double> Moments(double center) {
        var moments = new List<double>();
        for (int i = 0; i < Count; i++) {
            double ms = center + (i - Before) * stepMs;
            if (ms < 0 || durationMs > 0 && ms > durationMs - 1) continue;
            moments.Add(ms);
        }
        if (moments.Count == 0) moments.Add(Math.Clamp(center, 0, Math.Max(0, durationMs - 1)));
        return moments;
    }

    static long KeyOf(double ms) => (long)Math.Round(ms * 1000);

    // Each moment a tile: with its scene when that has been read, else in the color of an empty place until it comes.
    void Fill() {
        Clear();
        picked = -1;
        use.IsEnabled = false;
        double aspect = plan is { } cut ? (double)cut.CutWidth / cut.CutHeight : scenes.Height > 0 ? (double)scenes.Width / scenes.Height : 16.0 / 9;
        foreach (double ms in Moments(centerMs)) {
            var picture = new Image { Stretch = Stretch.Uniform, Source = kept.GetValueOrDefault(KeyOf(ms)) };
            var time = new TextBlock { Text = TimeText.Stamp(ms), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 1) };
            var back = new Border { Child = picture };
            back[!Border.BackgroundProperty] = back.GetResourceObservable("TileBand").ToBinding();
            var content = new StackPanel { Children = { back, time } };
            var tile = new Button { Classes = { "plain" }, Padding = new Thickness(3), MinWidth = 0, MinHeight = 0, Content = content, Tag = aspect };
            double at = ms;
            tile.Click += (_, _) => Pick(at);
            tile.DoubleTapped += (_, _) => { Pick(at); UsePicked(); };
            tiles.Add((ms, tile, picture));
            list.Children.Add(tile);
        }
        Resize();
        // The scene the list was opened at is marked from the start, and in the middle of what is seen once the scenes are laid out.
        var first = tiles.MinBy(t => Math.Abs(t.Ms - centerMs));
        Pick(first.Ms);
        anchor = (first.Tile, 0.5);
        Read();
    }

    // The marked scene while any of it shows, else the scene in the middle of what is seen (the old app's LayoutCells: anchored
    // on the top row, the marked scene was pushed off the screen whenever the scenes grew).
    (Button Tile, double Place)? Anchor() {
        double seen = scroller.Viewport.Height, offset = scroller.Offset.Y, inset = list.Margin.Top;
        if (seen <= 0 || tiles.Count == 0) return anchor;
        Button? keep = null;
        foreach (var (ms, tile, _) in tiles)
            if (ms == picked && tile.Bounds.Height > 0 && tile.Bounds.Bottom + inset > offset && tile.Bounds.Top + inset < offset + seen) keep = tile;
        if (keep == null) {
            double middle = offset + seen / 2 - inset, across = list.Bounds.Width / 2, best = double.MaxValue;
            foreach (var (_, tile, _) in tiles) {
                if (tile.Bounds.Height <= 0) continue;
                double far = Math.Abs(tile.Bounds.Center.Y - middle) * 4 + Math.Abs(tile.Bounds.Center.X - across);
                if (far < best) { best = far; keep = tile; }
            }
        }
        return keep == null ? anchor : (keep, Math.Clamp((keep.Bounds.Center.Y + inset - offset) / seen, 0, 1));
    }

    void PutAnchor() {
        if (gone || anchor is not { } kept || kept.Tile.Bounds.Height <= 0 || !list.Children.Contains(kept.Tile)) return;
        double seen = scroller.Viewport.Height;
        double top = Math.Clamp(kept.Tile.Bounds.Center.Y + list.Margin.Top - kept.Place * seen, 0, Math.Max(0, scroller.Extent.Height - seen));
        if (Math.Abs(top - scroller.Offset.Y) > 0.5) scroller.Offset = new Vector(scroller.Offset.X, top);
    }

    // What is still to be read: this page from its middle outwards, then the page further on, then the one further back.
    double? Wanted() {
        bool Missing(double ms) => !kept.ContainsKey(KeyOf(ms)) && !failed.Contains(KeyOf(ms));
        foreach (var (ms, _, _) in tiles.OrderBy(t => Math.Abs(t.Ms - centerMs))) if (Missing(ms)) return ms;
        foreach (double ms in Moments(Page(1))) if (Missing(ms)) return ms;
        foreach (double ms in Moments(Page(-1)).AsEnumerable().Reverse()) if (Missing(ms)) return ms;
        return null;
    }

    // One scene at a time.
    void Read() {
        if (gone || reading || behind || Wanted() is not { } ms) return;
        reading = true;
        var wanted = adjust;
        scenes.Exact(ms, scene => {
            Bitmap? small = null;
            long bytes = 0;
            try {
                if (scene != null) {
                    var whole = CoverRender.FromFrame(scene);
                    SkiaSharp.SKBitmap shown;
                    if (plan is { } cut) {
                        double fit = Math.Min(1, 480.0 / Math.Max(cut.CutWidth, cut.CutHeight));
                        shown = CoverRender.Render(whole, cut, default, Math.Max(1, (int)Math.Round(cut.CutWidth * fit)), Math.Max(1, (int)Math.Round(cut.CutHeight * fit)));
                        whole.Dispose();
                    } else shown = CoverRender.NoLongerThan(whole, 480);
                    using (shown) {
                        CoverRender.Adjust(shown, wanted);
                        small = ScreenBitmaps.From(shown);
                        bytes = shown.Width * 4L * shown.Height;
                    }
                }
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            Dispatcher.UIThread.Post(() => {
                reading = false;
                if (gone) { small?.Dispose(); return; }
                long key = KeyOf(ms);
                if (small == null) failed.Add(key);
                else {
                    kept[key] = small;
                    keptBytes += bytes;
                    foreach (var (at, _, picture) in tiles) if (KeyOf(at) == key) picture.Source = small;
                    Trim();
                }
                ScenesShownForChecks++;
                Read();
            });
        });
    }

    void Trim() {
        if (keptBytes <= MostKept) return;
        var shown = tiles.Select(t => KeyOf(t.Ms)).ToHashSet();
        foreach (long key in kept.Keys.OrderByDescending(k => Math.Abs(k - KeyOf(centerMs))).ToList()) {
            if (keptBytes <= MostKept * 3 / 4) break;
            if (shown.Contains(key) || !kept.Remove(key, out var old)) continue;
            keptBytes -= (long)old.PixelSize.Width * old.PixelSize.Height * 4;
            old.Dispose();
        }
    }

    void Resize() {
        double width = sizeSlider.Value;
        foreach (var (_, tile, picture) in tiles) {
            double aspect = tile.Tag is double a && a > 0 ? a : 16.0 / 9;
            // Tall videos get the same room as wide ones: the longer side is what the slider sets.
            picture.Width = aspect >= 1 ? width : width * aspect;
            picture.Height = aspect >= 1 ? width / aspect : width;
        }
    }

    void Pick(double ms) {
        picked = ms;
        use.IsEnabled = true;
        foreach (var (at, tile, _) in tiles) tile.Classes.Set("chosen", at == ms);
        if (tiles.Count > 0 && tiles[0].Tile.Bounds.Height > 0) anchor = Anchor();
    }

    void UsePicked() {
        if (picked < 0) return;
        double ms = picked;
        Close();
        chosen(ms);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (!e.Handled && e.Source is not TextBox) {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
            if (e.Key == Key.Enter) { UsePicked(); e.Handled = true; return; }
        }
        base.OnKeyDown(e);
    }

    // For the checks.
    internal int ScenesShownForChecks { get; private set; }
    internal int TileCountForChecks => tiles.Count;
    internal void PickForChecks(int index) { Pick(tiles[index].Ms); UsePicked(); }
    internal double MomentForChecks(int index) => tiles[index].Ms;
    internal TextBlock? BrightnessNoteForChecks { get; private set; }
    internal Slider SizeForChecks => sizeSlider;
    /// <summary>Where the marked scene's middle is in what is seen (0 the top, 1 the bottom); -1: it is not laid out.</summary>
    internal double PickedPlaceForChecks() {
        foreach (var (ms, tile, _) in tiles)
            if (ms == picked && tile.Bounds.Height > 0 && scroller.Viewport.Height > 0) return (tile.Bounds.Center.Y + list.Margin.Top - scroller.Offset.Y) / scroller.Viewport.Height;
        return -1;
    }
    internal void BehindForChecks(bool on) { behind = on; if (!on) Read(); }
    internal bool ReadingForChecks => reading;
}
