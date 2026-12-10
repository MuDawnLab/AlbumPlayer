using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The adjust panel: brightness, contrast, saturation, color temperature and sharpness in a small window at the top
/// right of the video, so the picture shows while the lines change. Each line is the old app's AdjustRow: click it
/// once and hold ← / →, or roll the wheel over it; ↑ / ↓ go to the next line and Esc ends, and then the arrows skip in
/// the video again. While a value keeps changing the whole small window turns nearly see-through; it is never a
/// see-through sheet over the video. It stays where the person dragged it (kept between runs as a distance from the
/// video's corner) and goes with the large view when that moves, changes size or goes full screen.
/// </summary>
public sealed class AdjustPanel : ToolWindow {
    public const double PanelWidth = 318;

    readonly List<Making.AdjustRow> lines = new();
    readonly TextBlock hint = new() { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2, 0, 2) };
    readonly Button style, auto, reset;
    readonly TextBlock autoWords = KeyWords.Make(), resetWords = KeyWords.Make(), formulaWords = KeyWords.Make();
    readonly Making.SpotBar spotBar;
    readonly Making.MoreLooks more;
    readonly TextBlock styleWords = new() { TextWrapping = TextWrapping.Wrap };
    readonly StackPanel rows;
    // The names with their keys: the panel is wider by what they need, so the sliders stay as they were.
    readonly NamesWithKeys names = new(66);
    double most = double.PositiveInfinity;
    KeyMap keys = KeyMap.Defaults;

    // On a narrow work area the panel is narrower, and the sliders give up the room.
    protected override void WidthLimited(double most) {
        this.most = most;
        rows.Width = Math.Max(160, Math.Min(PanelWidth - 26 + names.Extra, most));
    }

    void Keys() {
        keys = AppState.Settings.ViewerKeys();
        names.Write();
        WidthLimited(most);
    }
    // As in the old app: it fades once a value has kept changing for 0.15 s, and is solid again 0.5 s after the last change.
    readonly DispatcherTimer solid = new() { Interval = TimeSpan.FromMilliseconds(500) };
    long changingSince, changedLast;
    bool faded, moved, following, hintFits = true;

    public AdjustPanel(ViewerWindow viewer) : base(viewer) {
        Title = ViewerTexts.AdjustTitle.Now;
        // The panel is never taller than half of the monitor's work area; what is over that scrolls inside.
        MostOfWorkArea = 0.5;
        rows = new StackPanel { Width = PanelWidth - 26, Spacing = 2 };

        // The head: drag it to move the panel; then back to the controls window, and close.
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
        var close = Small("✕", Close);
        Button? backButton = null;
        var back = Small(ViewerTexts.BackToMenu.Now, () => {
            var place = Position;
            var pointer = backButton is { } b ? b.PointToScreen(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2)) : place;
            Close();
            Viewer.ShowControlsAt(place, pointer);
        });
        backButton = back;
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(back, Dock.Right);
        back.Margin = new Thickness(0, 0, 4, 0);
        head.Children.Add(close);
        head.Children.Add(back);
        var grip = new Border {
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new TextBlock { Text = "⠿  " + ViewerTexts.AdjustTitle.Now, FontWeight = FontWeight.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
        };
        grip.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { moved = true; BeginMoveDrag(e); } };
        head.Children.Add(grip);
        rows.Children.Add(head);

        spotBar = new Making.SpotBar(on => Viewer.Engine?.SetSpotMode(on), shape => Viewer.Engine?.SetSpotShape(shape), feather => { Viewer.Engine?.SetSpotFeather(feather); Changing(); },
            () => Viewer.Engine?.DeleteSpot(), () => Viewer.Engine?.UndoSpots(), LetGoOfKeys, deleteKey: () => KeyNames.Of(AppState.Settings.ViewerKeys(), "recycle")) { Margin = new Thickness(0, 0, 0, 2) };
        rows.Children.Add(spotBar);
        rows.Children.Add(MakeLine(0, ViewerTexts.Brightness, -100, 100, "darker", "brighter"));
        style = Small("", () => { if (Viewer.Status.Spot.Editing) Viewer.Engine?.NextSpotStyle(); else Viewer.Run("brightnessStyle"); });
        style.Content = styleWords;
        // [Brightness formula] beside it: the column at the right of the video with the rule's numbers.
        var formula = Small("", () => Viewer.Run("lightFormula"));
        formula.Content = formulaWords;
        Tx.Follow(formula, b => ToolTip.SetTip(b, TextRules.KeepWords(LightTexts.OpenTip.Now)));
        rows.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 4, LineSpacing = 4, Margin = new Thickness(0, 0, 0, 2), Children = { style, formula } });
        rows.Children.Add(MakeLine(1, ViewerTexts.Contrast, -100, 100, "contrastDown", "contrastUp"));
        rows.Children.Add(MakeLine(2, ViewerTexts.Saturation, -100, 100, "saturationDown", "saturationUp"));
        rows.Children.Add(MakeLine(3, ViewerTexts.Temperature, -100, 100, "cooler", "warmer"));
        rows.Children.Add(MakeLine(4, ViewerTexts.Sharpness, 0, 100, "sharpen"));
        // The bright areas, the dark areas and vibrance, folded: lines 5, 6 and 7, after the five.
        more = new Making.MoreLooks((field, name, least) => MakeLine(field, name, least, 100));
        rows.Children.Add(more);
        rows.Children.Add(spotBar.Feather);
        rows.Children.Add(hint);
        Tx.Follow(hint, _ => ShowHint());

        auto = Small("", () => Viewer.Run("autoAdjust"));
        auto.Content = autoWords;
        ToolTip.SetTip(auto, TextRules.KeepWords(ViewerTexts.AutoTip.Now));
        reset = Small("", () => Viewer.Run("brightnessReset"));
        reset.Content = resetWords;
        rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 6, 0, 0), Children = { auto, reset } });
        Inside = rows;
        Keys();
        AppState.Follow(this, () => { if (IsVisible) { Keys(); Refresh(Viewer.Status); } });

        solid.Tick += (_, _) => { solid.Stop(); Fade(false); };
        PositionChanged += (_, _) => { if (following) return; NoteApart(); if (moved) RememberPlace(); };
        // The panel goes with the large view (the old app's PlaceAdjustPanel on LocationChanged, SizeChanged and StateChanged).
        void Moved(object? sender, EventArgs e) => FollowSoon();
        void Changed(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == ClientSizeProperty) FollowSoon(); }
        // (Its title bar comes and goes with full screen also where neither the size nor the toolkit's WindowState changes.)
        void Shown() => FollowSoon();
        viewer.PositionChanged += Moved;
        viewer.PropertyChanged += Changed;
        viewer.ShownStateChanged += Shown;
        // (Closed, the spots' lines go; what they adjust stays.)
        Closed += (_, _) => { viewer.Engine?.SetSpotMode(false); solid.Stop(); viewer.PositionChanged -= Moved; viewer.PropertyChanged -= Changed; viewer.ShownStateChanged -= Shown; };
    }

    bool followAsked;

    void FollowSoon() {
        if (followAsked || !IsVisible) return;
        followAsked = true;
        Dispatcher.UIThread.Post(() => {
            followAsked = false;
            if (!IsVisible || Viewer.WindowState == WindowState.Minimized) return;
            if (apart is not { } kept) return;
            var video = Viewer.VideoRect();
            following = true;
            try { PlaceAt(new PixelPoint(video.Right - kept.Right, video.Y + kept.Down), Anchor.Pointer); } finally { following = false; }
        }, DispatcherPriority.Loaded);
    }

    // From the video's top right corner to the panel's top left, in pixels of the screen: kept as the large view moves.
    (int Right, int Down)? apart;

    void NoteApart() {
        if (!IsVisible) return;
        var video = Viewer.VideoRect();
        apart = (video.Right - Position.X, Position.Y - video.Y);
    }

    internal IReadOnlyList<Making.AdjustRow> LinesForChecks => lines;
    internal bool FadedForChecks => faded;
    internal string HintForChecks => hint.Text ?? "";
    internal bool HintShownForChecks => hint.IsVisible;

    void ShowHint() => hint.Text = TextRules.KeepWords((lines.Any(l => l.IsKeyboardFocusWithin) ? MovingTexts.RowHintChosen : MovingTexts.RowHint).Now);

    Control MakeLine(int field, LocalText name, int min, int max, params string[] commands) {
        var line = new Making.AdjustRow(names, name, min, max, value => { Viewer.Engine?.SetAdjust(field, value); Changing(); }, commands) { Done = LetGoOfKeys };
        line.PropertyChanged += (_, e) => { if (e.Property == IsKeyboardFocusWithinProperty) ShowHint(); };
        lines.Add(line);
        return line;
    }

    // While a value is changing the panel lets the picture show through; a moment after the last change it is solid again.
    void Changing() {
        long now = Environment.TickCount64;
        if (now - changedLast > 500) changingSince = now;
        changedLast = now;
        if (now - changingSince >= 150) Fade(true);
        solid.Stop();
        solid.Start();
    }

    void Fade(bool on) {
        if (faded == on) return;
        faded = on;
        if (TryGetPlatformHandle()?.Handle is { } handle and not 0) WindowTools.SetOpacity(handle, on ? 0.12 : 1);
    }

    protected override void Refresh(ViewerStatus status) {
        // (While spots are drawn the lines are the chosen spot's, or what the next one begins with.)
        var spot = status.Spot;
        spotBar.Show(spot);
        // (What the drawing of spots has to say stands in the hint's place.)
        if (hint.IsVisible != (hintFits && !spot.Editing)) hint.IsVisible = hintFits && !spot.Editing;
        // (The bright areas, the dark areas and vibrance are always the whole picture's.)
        for (int i = 0; i < lines.Count; i++) lines[i].Show(SpotModel.Field(spot.Editing && i < 5 ? spot.Values : status.Adjust, i));
        more.Show(status.Adjust, spot.Editing);
        KeyWords.Write(styleWords, ViewerTexts.StyleButtonWords(spot.Editing ? spot.Style : status.Style), KeyNames.Of(keys, "brightnessStyle"));
        auto.IsEnabled = !spot.Editing || spot.Chosen;
        KeyWords.Write(autoWords, ((spot.Editing ? spot.CanUndoAuto : status.CanUndoAuto) ? ViewerTexts.Undo : ViewerTexts.Auto).Now, KeyNames.Of(keys, "autoAdjust"));
        KeyWords.Write(resetWords, (status.CanUndoLook ? ViewerTexts.Undo : ViewerTexts.AllNormal).Now, KeyNames.Of(keys, "brightnessReset"));
        KeyWords.Write(formulaWords, LightTexts.Title.Now, KeyNames.Of(keys, "lightFormula"));
    }

    /// <summary>Shows the panel at the top right of the video, where it was left the last time.</summary>
    public void ShowInCorner() {
        ShowAt(Corner(), Anchor.Pointer);
        Refresh(Viewer.Status);
        ShowHint();
        // (Once the window has been put where it fits. On a small screen the hint under the lines would push the buttons
        // below it out of sight: it is left out there, and each line's tip says the same.)
        Dispatcher.UIThread.Post(() => {
            if (Scrolls && hint.IsVisible) { hintFits = false; hint.IsVisible = spotBar.Says = false; }
            Dispatcher.UIThread.Post(NoteApart, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
    }

    // Its top right corner at the distance kept from the video's top right corner (pixels of the screen).
    PixelPoint Corner() {
        var video = Viewer.VideoRect();
        var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        var inv = CultureInfo.InvariantCulture;
        string[] kept = AppState.Settings.Ui("adjustPlace", "12,12").Split(',');
        double dx = kept.Length == 2 && double.TryParse(kept[0], NumberStyles.Float, inv, out double x) ? x : 12, dy = kept.Length == 2 && double.TryParse(kept[1], NumberStyles.Float, inv, out double y) ? y : 12;
        int width = (int)Math.Ceiling((PanelWidth + names.Extra) * UiScale.Current * scaling);
        return new PixelPoint(video.Right - width - (int)Math.Round(dx * scaling), video.Y + (int)Math.Round(dy * scaling));
    }

    void RememberPlace() {
        var video = Viewer.VideoRect();
        var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        int width = (int)Math.Ceiling(ClientSize.Width * scaling);
        double dx = (video.Right - width - Position.X) / scaling, dy = (Position.Y - video.Y) / scaling;
        if (double.IsNaN(dx) || double.IsNaN(dy)) return;
        AppState.Remember("adjustPlace", dx.ToString("0", CultureInfo.InvariantCulture) + "," + dy.ToString("0", CultureInfo.InvariantCulture));
    }
}
