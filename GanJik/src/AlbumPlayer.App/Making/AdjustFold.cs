using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Making;

/// <summary>
/// One adjustment line: name | slider | number box. Click the line once, then hold ← / → and the value runs, faster
/// the longer the key is held. The mouse does the same: drag the slider, or roll the wheel over the chosen line.
/// Double-click the name for 0. ↑ / ↓ go to the line above or below; Esc ends.
/// </summary>
public sealed class AdjustRow : Border {
    readonly int least, most;
    readonly Action<int> change;
    readonly TextBox box = new() { Classes = { "number" }, Width = 52, MinWidth = 0, MinHeight = 26, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 5, Margin = new Thickness(6, 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Slider slider;
    readonly TextBlock name;
    readonly DispatcherTimer apply = new() { Interval = TimeSpan.FromMilliseconds(60) }, hold = new() { Interval = TimeSpan.FromMilliseconds(40) };
    int current, applied;
    bool syncing;
    string shown = "";
    bool dragging;
    Key heldKey = Key.None;
    int heldWay;
    long heldSince, lastWheel;

    /// <summary>The value is taken when the person lets go of the line and not on the way (what it changes would be interrupted every time).</summary>
    public bool WhenLetGo { get; init; }
    /// <summary>How wide the line is at least, its name aside, for its slider to show.</summary>
    public double SliderFrom { get; init; } = 220;
    /// <summary>The person is done with the line (Esc). Null: the moving picture it is in has the keys again.</summary>
    public Action? Done { get; init; }

    public AdjustRow(NamesWithKeys names, LocalText name, int least, int most, Action<int> change, params string[] commands) {
        this.least = least; this.most = most; this.change = change;
        Focusable = true;
        FocusAdorner = null;
        Padding = new Thickness(4, 2);
        Margin = new Thickness(0, 1);
        CornerRadius = new CornerRadius(5);
        BorderThickness = new Thickness(1);
        BorderBrush = Brushes.Transparent;
        Background = Brushes.Transparent;
        this.Tip(MovingTexts.RowTip, name);
        var line = new DockPanel { LastChildFill = true };
        this.name = MakingParts.Say(name, 12, wrap: true);
        this.name.Background = Brushes.Transparent;
        var label = names.Add(this.name, commands);
        label.PointerPressed += (_, e) => { if (e.ClickCount == 2) { SetNow(0); e.Handled = true; } };
        DockPanel.SetDock(label, Dock.Left);
        line.Children.Add(label);
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Typed(); Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Number(); Focus(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => { if (box.Text != shown) Typed(); };
        Tx.Follow(box, b => AutomationProperties.SetName(b, name.Now));
        DockPanel.SetDock(box, Dock.Right);
        line.Children.Add(box);
        slider = new Slider { Classes = { "quiet" }, Minimum = least, Maximum = most, Focusable = false, MinWidth = 20, SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -8, 0, -8) };
        slider.ValueChanged += (_, e) => { if (!syncing) Set((int)Math.Round(e.NewValue)); };
        slider.AddHandler(PointerPressedEvent, (_, _) => dragging = true, RoutingStrategies.Tunnel, true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => { dragging = false; Flush(); }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        line.Children.Add(slider);
        Child = line;
        // A very narrow column drops the slider first, so nothing gets cut.
        SizeChanged += (_, _) => slider.IsVisible = Bounds.Width >= SliderFrom + names.Extra;
        // A click anywhere on the line but the number box chooses it (the slider still moves as usual).
        AddHandler(PointerPressedEvent, (_, e) => { if (!box.IsPointerOver && !IsFocused) Focus(); }, RoutingStrategies.Tunnel);
        PropertyChanged += (_, e) => { if (e.Property == IsKeyboardFocusWithinProperty) Highlight(); };
        LostFocus += (_, _) => StopHold();
        apply.Tick += (_, _) => { apply.Stop(); Flush(); };
        hold.Tick += (_, _) => Held();
        Number();
    }

    public int Value => current;
    internal Slider SliderForChecks => slider;
    internal TextBox BoxForChecks => box;
    internal TextBlock NameForChecks => name;

    /// <summary>Shows a value set from elsewhere (a key, auto adjust, reset). It wins over anything still waiting; while the
    /// person is changing this line, one that only repeats the value last applied is an echo: the line keeps going.</summary>
    public void Show(int value) {
        value = Math.Clamp(value, least, most);
        if ((heldKey != Key.None || apply.IsEnabled) && value == applied) return;
        apply.Stop();
        current = applied = value;
        if (!box.IsFocused || box.Text == shown) Number();
        Sync();
    }

    void Set(int value) {
        value = Math.Clamp(value, least, most);
        if (value == current) return;
        current = value;
        Number();
        Sync();
        if (WhenLetGo) {
            apply.Stop();
            if (dragging || heldKey != Key.None) return;
            apply.Interval = TimeSpan.FromMilliseconds(250);   // (the wheel: once it rests)
        }
        if (!apply.IsEnabled) apply.Start();
    }

    void SetNow(int value) { Set(value); Flush(); }

    void Flush() {
        apply.Stop();
        if (current == applied) return;
        applied = current;
        change(current);
    }

    void Number() { shown = current.ToString(L.Culture); box.Text = shown; }

    void Sync() {
        if (Math.Abs(slider.Value - current) < 0.5) return;
        syncing = true;
        slider.Value = current;
        syncing = false;
    }

    void Typed() { if (MakingParts.Number(box.Text) is { } v) SetNow((int)Math.Round(Math.Clamp(v, -100000, 100000))); Number(); }

    void Highlight() {
        if (IsKeyboardFocusWithin) { MakingParts.Paint(this, BackgroundProperty, "Raised"); MakingParts.Paint(this, BorderBrushProperty, "Accent"); }
        else { Background = Brushes.Transparent; BorderBrush = Brushes.Transparent; }
        this.FindAncestorOfType<AdjustRows>()?.ShowHint();
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (!IsFocused) { base.OnKeyDown(e); return; }
        switch (e.Key) {
            case Key.Left: case Key.Right:
                // (A key that repeats by itself is the same press: the running is ours.)
                if (heldKey != e.Key) {
                    heldKey = e.Key;
                    heldWay = e.Key == Key.Left ? -1 : 1;
                    heldSince = Environment.TickCount64;
                    Set(current + heldWay);
                    hold.Start();
                }
                e.Handled = true;
                return;
            case Key.Up: case Key.Down: MoveTo(e.Key == Key.Up ? -1 : 1); e.Handled = true; return;
            case Key.Escape: Leave(); e.Handled = true; return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        if (e.Key == heldKey) { StopHold(); e.Handled = true; return; }
        base.OnKeyUp(e);
    }

    // The longer the key is held, the bigger each step: after a short wait 1, then 2, then 5 (about 25 steps a second).
    void Held() {
        if (heldKey == Key.None || !IsFocused) { StopHold(); return; }
        double held = Environment.TickCount64 - heldSince;
        if (held < 350) return;
        Set(current + heldWay * (held < 1000 ? 1 : held < 1800 ? 2 : 5));
    }

    void StopHold() { hold.Stop(); heldKey = Key.None; Flush(); }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        if (!IsKeyboardFocusWithin) { base.OnPointerWheelChanged(e); return; }
        long now = Environment.TickCount64;
        int step = now - lastWheel < 45 ? 5 : 1;
        lastWheel = now;
        Set(current + Math.Sign(e.Delta.Y) * step * Math.Max(1, (int)Math.Abs(e.Delta.Y)));
        e.Handled = true;
    }

    void MoveTo(int way) {
        if (Parent is not Panel panel) return;
        for (int i = panel.Children.IndexOf(this) + way; i >= 0 && i < panel.Children.Count; i += way)
            if (panel.Children[i] is AdjustRow { IsVisible: true } next) { next.Focus(); return; }
    }

    void Leave() {
        StopHold();
        if (Done != null) Done(); else this.FindAncestorOfType<MovingPane>()?.TakeKeys();
    }

    /// <summary>The arrow keys are a chosen line's own (they otherwise move the ends of the part).</summary>
    public static bool OwnsKey(IInputElement? focused, Key key) => focused is AdjustRow && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Escape;
}

/// <summary>The five lines, the three folded under [More], and one short hint under them.</summary>
public sealed class AdjustRows : StackPanel {
    readonly AdjustRow[] rows;
    readonly List<AdjustRow> moreRows = new();
    readonly TextBlock hint = MakingParts.Say(null, 12, subtle: true, wrap: true);
    readonly NamesWithKeys names = new(62);

    /// <summary>How much wider than before the column is to be for the names with their keys.</summary>
    public double Wider { get; private set; }

    // The keys work everywhere in this window, so they are written here too; where the column has no room for them and
    // the sliders both, they are left out.
    void Names() {
        names.Write();
        Wider = names.Extra;
        if (Bounds.Width > 0 && Bounds.Width < names.Width + 190) names.Write(keys: false);
    }

    /// <param name="change">(field, value): 0 brightness level, 1 contrast, 2 saturation, 3 color temperature, 4 sharpness, and the
    /// whole picture's only 5 bright areas, 6 dark areas, 7 vibrance.</param>
    public AdjustRows(Action<int, int> change) {
        rows = [
            new AdjustRow(names, ViewerTexts.Brightness, -100, 100, v => change(0, v), "darker", "brighter"),
            new AdjustRow(names, ViewerTexts.Contrast, -100, 100, v => change(1, v), "contrastDown", "contrastUp"),
            new AdjustRow(names, ViewerTexts.Saturation, -100, 100, v => change(2, v), "saturationDown", "saturationUp"),
            new AdjustRow(names, ViewerTexts.Temperature, -100, 100, v => change(3, v), "cooler", "warmer"),
            new AdjustRow(names, ViewerTexts.Sharpness, 0, 100, v => change(4, v), "sharpen"),
        ];
        foreach (var row in rows) Children.Add(row);
        More = new MoreLooks((field, name, least) => {
            var row = new AdjustRow(names, name, least, 100, v => change(field, v));
            moreRows.Add(row);
            return row;
        });
        Children.Add(More);
        hint.Margin = new Thickness(4, 2, 0, 2);
        Children.Add(hint);
        Tx.Follow(hint, _ => { ShowHint(); Names(); });
        AttachedToVisualTree += (_, _) => Names();
        SizeChanged += (_, e) => { if (e.WidthChanged) Names(); };
        AppState.Follow(this, Names);
    }

    /// <summary>[More ▾] and its three lines.</summary>
    public MoreLooks More { get; }

    /// <param name="values">What the five lines show (a spot's while spots are drawn).</param>
    /// <param name="whole">The whole picture's, for the three under [More]; <paramref name="spots"/>: spots are drawn (they are not shown).</param>
    public void Show(AdjustValues values, AdjustValues whole, bool spots) {
        rows[0].Show(Light.Level(values.Brightness));
        rows[1].Show(values.Contrast);
        rows[2].Show(values.Saturation);
        rows[3].Show(values.Temperature);
        rows[4].Show(values.Sharpness);
        moreRows[0].Show(whole.Highlights);
        moreRows[1].Show(whole.Shadows);
        moreRows[2].Show(whole.Vibrance);
        More.Show(whole, spots);
    }

    public void ShowHint() => hint.Text = TextRules.KeepWords((rows.Concat(moreRows).Any(r => r.IsKeyboardFocusWithin) ? MovingTexts.RowHintChosen : MovingTexts.RowHint).Now);
    internal AdjustRow[] RowsForChecks => rows;
    internal string HintForChecks => (hint.Text ?? "").Replace("⁠", "");
}

/// <summary>The folded [Adjust ▾] of making a moving picture (the old app's AdjustPanel).</summary>
public sealed class AdjustFold : StackPanel {
    readonly Button opener, auto, reset, style;
    readonly TextBlock styleWords = new() { TextWrapping = TextWrapping.Wrap }, autoWords = KeyWords.Make();
    readonly StackPanel body = new() { Margin = new Thickness(0, 6, 0, 4) };
    readonly ScrollViewer scroller;
    readonly TextBlock note = MakingParts.Say(null, 12, subtle: true, wrap: true);
    readonly AdjustRows rows;
    readonly Func<Task<(byte[] Bgra, int Width, int Height, SpotMap Map)?>> sample;
    readonly SpotBar bar;
    // The list of the five brightness types under [밝기 종류].
    readonly StyleList styleList;
    AdjustValues current;
    LightStyle light = LightStyle.Soft;
    (AdjustValues Values, LightStyle Style, AdjustSpots Spots)? beforeReset, afterReset;
    (AdjustValues Values, LightStyle Style)? beforeAuto;
    AdjustValues? afterAuto;
    (int Index, AdjustValues Before, AdjustValues After)? spotAuto;
    int lastSharpness = 40;
    KeyCode stepKey;
    long stepSince;
    bool looking;

    public event Action? Changed;
    public event Action? OpenChanged;
    /// <summary>The spots are other ones now.</summary>
    public event Action? SpotsChanged;
    /// <summary>The spots are drawn or not any more, or another one is chosen: their lines are others.</summary>
    public event Action? SpotsSeen;

    /// <summary>The spots adjusted on their own, and how they are drawn.</summary>
    public SpotModel Spots { get; } = new();

    public AdjustValues Values => current;
    public bool IsOpen => scroller.IsVisible;
    /// <summary>How tall the lines may get before they scroll.</summary>
    public double ControlsHeight { set => scroller.MaxHeight = Math.Max(0, value); }

    /// <param name="sample">The scene on screen with nothing put on it (for the automatic one), and where its dots are on the upright
    /// picture; asked for and looked at on a worker.</param>
    public AdjustFold(AdjustValues first, AdjustSpots spots, Func<Task<(byte[] Bgra, int Width, int Height, SpotMap Map)?>> sample) {
        this.sample = sample;
        Spots.Put(spots);
        opener = MakingParts.Btn(null, () => SetOpen(!IsOpen)).Tip(MovingTexts.AdjustTip, MovingTexts.Adjust);
        opener.HorizontalAlignment = HorizontalAlignment.Left;
        opener.Margin = new Thickness(0, 2);
        auto = MakingParts.Btn(null, () => _ = RunAuto(), primary: true).Tip(MovingTexts.AutoTip);
        auto.Content = autoWords;
        reset = MakingParts.Btn(null, PressReset);
        style = MakingParts.Btn(null, PressStyle).Tip(MovingTexts.LightStyleTip);
        style.Content = styleWords;
        styleList = new StyleList(ShowStyle) { Owner = style, Margin = new Thickness(0, 0, 0, 6) };
        var top = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 2, Margin = new Thickness(0, 0, 0, 4), Children = { auto, reset, style } };
        note.IsVisible = false;
        note.Margin = new Thickness(2, 0, 0, 2);
        rows = new AdjustRows((field, v) => Set(field, v));
        bar = new SpotBar(SetSpotMode, shape => Spot(Spots.SetShape(shape)), feather => Spot(Spots.SetValues(Spots.Values, feather)),
            () => Spot(Spots.DeleteChosen()), () => Spot(Spots.Undo())) { Margin = new Thickness(0, 0, 0, 4) };
        rows.Children.Insert(5, bar.Feather);
        body.Margin = new Thickness(0, 0, 14, 0);   // (room for the scroll bar)
        body.Children.Add(bar);
        body.Children.Add(top);
        body.Children.Add(styleList);
        body.Children.Add(note);
        body.Children.Add(rows);
        scroller = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, IsVisible = true };
        Children.Add(opener);
        Children.Add(scroller);
        current = first.Clamped();
        light = current.Brightness != 0 ? Light.Style(current.Brightness) : LightStyle.Soft;
        Tx.Follow(this, _ => Sync());
        AppState.Follow(this, Sync);
    }

    /// <summary>How much wider than before the column is to be for the names with their keys.</summary>
    public double Wider => rows.Wider;

    public void SetOpen(bool open) {
        if (IsOpen == open) return;
        if (!open) { SetSpotMode(false); styleList.Close(); }
        scroller.IsVisible = open;
        if (open) Layouts.Renew(scroller);
        Sync();
        OpenChanged?.Invoke();
    }

    void Say(LocalText? text) { note.IsVisible = text != null; note.Text = text == null ? "" : TextRules.KeepWords(text.Now); }

    void Use(AdjustValues next) {
        // (The brightness rule's numbers are the ones the moving picture was opened with, whatever is put on.)
        next = (next with { Numbers = current.Numbers }).Clamped();
        Say(null);
        bool differs = next != current;
        current = next;
        Sync();
        if (differs) Changed?.Invoke();
    }

    // ----- the spots -----

    // What was done to them: told when they are other ones now.
    void Spot(bool changed) {
        Sync();
        if (changed) SpotsChanged?.Invoke(); else SpotsSeen?.Invoke();
    }

    public void SetSpotMode(bool on) {
        if (Spots.Editing == on) return;
        // (What the list puts back with Esc was the other one's.)
        styleList.Close();
        Spots.SetEditing(on);
        Say(null);
        Spot(false);
    }

    /// <summary>Something was done to them on the picture.</summary>
    public void SpotsMoved(bool changed) => Spot(changed);

    /// <summary>The keys that are theirs while they are drawn. True when the key was used.</summary>
    public bool SpotKey(Key key, KeyModifiers mods) {
        if (!Spots.Editing) return false;
        if (key == Key.Z && mods == KeyModifiers.Control) { Spot(Spots.Undo()); return true; }
        if (key == Key.Y && mods == KeyModifiers.Control) { Spot(Spots.Redo()); return true; }
        if (key == Key.Delete && mods == KeyModifiers.None) { Spot(Spots.DeleteChosen()); return true; }
        return false;
    }

    // A line of the five: the chosen spot's while they are drawn (or the next one's), else the whole picture's.
    // (The bright areas, the dark areas and vibrance, 5 to 7, are always the whole picture's.)
    void Set(int field, int v) { if (Spots.Editing && field < 5) Spot(Spots.SetField(field, v)); else SetWhole(field, v); }

    void SetWhole(int field, int v) => Use(field switch {
        0 => current with { Brightness = Light.Encode(Light.Clamp(v), light) }, 1 => current with { Contrast = v }, 2 => current with { Saturation = v }, 3 => current with { Temperature = v },
        5 => current with { Highlights = v }, 6 => current with { Shadows = v }, 7 => current with { Vibrance = v }, _ => current with { Sharpness = v },
    });

    public void SwitchStyle() {
        if (Spots.Editing) Spot(Spots.SetStyle(Light.NextStyle(Spots.Style, AppState.Settings.KeyCycle))); else SwitchWholeStyle();
    }

    // ----- the list of brightness types -----

    // [밝기 종류]: with the list chosen, it opens under the button (pressed again, it closes); else the next type, as before.
    void PressStyle() {
        if (!AppState.Settings.LightList) { SwitchStyle(); return; }
        if (styleList.IsOpen) styleList.Close(); else OpenStyleList();
    }

    // The 4 key with the list chosen: the adjustments open (they are in the column, beside the picture, never over it) and the list
    // under [밝기 종류]; open already, the next row.
    void OpenStyleList() {
        SetOpen(true);
        styleList.Open(Spots.Editing ? Spots.Style : light);
    }

    // A type from the list: the chosen spot's (or the next one's) while spots are drawn, as the button says, else the whole picture's.
    void ShowStyle(LightStyle to) {
        if (Spots.Editing) { Spot(Spots.SetStyle(to)); return; }
        if (light == to) return;
        int level = Light.Level(current.Brightness);
        light = to;
        Use(current with { Brightness = Light.Encode(level, light) });
    }

    /// <summary>A key while the list of types is open: true when it was the list's (another key closes it).</summary>
    public bool StyleListKey(KeyCode key, KeyMods mods, bool repeat) => styleList.Key(key, mods, repeat);

    void SwitchWholeStyle() {
        int level = Light.Level(current.Brightness);
        light = Light.NextStyle(light, AppState.Settings.KeyCycle);
        Use(current with { Brightness = Light.Encode(level, light) });
    }

    // [Reset] puts all numbers back to 0; pressed again right away it brings back the ones from before.
    public void PressReset() {
        if (beforeReset is { } back && afterReset is { } left && left == (current, light, Spots.Kept)) { beforeReset = null; light = back.Style; PutSpots(back.Spots); Use(back.Values); Sync(); return; }
        var now = (current, light, Spots.Kept);
        if (current.IsIdentity && light == LightStyle.Soft && Spots.Kept.IsEmpty) return;
        light = LightStyle.Soft;
        PutSpots(AdjustSpots.None);
        Use(AdjustValues.None);
        beforeReset = now;
        afterReset = (current, light, Spots.Kept);
        Sync();
    }

    void PutSpots(AdjustSpots to) {
        if (to.Equals(Spots.Kept)) return;
        Spots.Put(to);
        SpotsChanged?.Invoke();
    }

    bool CanUndoSpotAuto => spotAuto is { } auto && auto.Index == Spots.Chosen && Spots.ChosenSpot?.Values == auto.After;

    // The chosen spot's: from the scene as it is under it.
    async Task RunSpotAuto() {
        if (Spots.ChosenSpot is not { } spot) return;
        if (CanUndoSpotAuto) {
            var back = spotAuto!.Value;
            spotAuto = null;
            Spot(Spots.SetValues(back.Before, spot.Feather));
            Say(MovingTexts.AutoBack);
            return;
        }
        if (looking) return;
        looking = true;
        try {
            int which = Spots.Chosen;
            var whole = current;
            var under = AdjustSpots.Of(Spots.Kept.All.Take(which));
            var found = await Task.Run(async () => await sample() is { } scene ? ColorAdjust.EstimateSpot(scene.Bgra, scene.Width, scene.Height, scene.Map, whole, under, spot) : null);
            if (Spots.Chosen != which || Spots.ChosenSpot is not { } now) return;
            if (found is not { IsIdentity: false } values) { Say(MovingTexts.AutoSame); return; }
            spotAuto = (which, now.Values, values);
            Spot(Spots.SetValues(values, now.Feather));
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { looking = false; }
    }

    // A second press right after brings back what was there before.
    async Task RunAuto() {
        if (Spots.Editing && Spots.HasChosen) { await RunSpotAuto(); return; }
        if (beforeAuto is { } back && afterAuto == current) {
            beforeAuto = null;
            light = back.Style;
            Use(back.Values);
            Say(MovingTexts.AutoBack);
            return;
        }
        if (looking) return;
        looking = true;
        try {
            var found = await Task.Run(async () => await sample() is { } scene ? ColorAdjust.EstimateAuto(scene.Bgra, scene.Width, scene.Height, current.Numbers) : (AdjustValues?)null);
            if (found is not { } estimated) return;
            beforeAuto = (current, light);
            light = LightStyle.Soft;
            Use(estimated);
            afterAuto = current;
            if (estimated.IsIdentity) Say(MovingTexts.AutoSame);
            Sync();
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { looking = false; }
    }

    void Sync() {
        rows.Show(Spots.Editing ? Spots.Values : current, current, Spots.Editing);
        bar.Show(SpotStatus.Of(Spots, true, CanUndoSpotAuto));
        var keys = AppState.Settings.ViewerKeys();
        KeyWords.Write(styleWords, ViewerTexts.StyleButtonWords(Spots.Editing ? Spots.Style : light), KeyNames.Of(keys, "brightnessStyle"));
        auto.IsEnabled = !Spots.Editing || Spots.HasChosen;
        KeyWords.Write(autoWords, ((Spots.Editing ? CanUndoSpotAuto : beforeAuto != null && afterAuto == current) ? MovingTexts.AutoUndo : MovingTexts.Auto).Now, KeyNames.Of(keys, "autoAdjust"));
        bool undo = beforeReset != null && afterReset == (current, light, Spots.Kept);
        if (!undo) beforeReset = null;
        reset.Content = (undo ? MovingTexts.UndoReset : MovingTexts.Reset).Now;
        ToolTip.SetTip(reset, TextRules.KeepWords((undo ? MovingTexts.UndoResetTip : MovingTexts.AdjustResetTip).Now));
        reset.IsEnabled = undo || !current.IsIdentity || light != LightStyle.Soft || !Spots.Kept.IsEmpty;
        // Folded, the button says what is changed.
        string label = MovingTexts.Adjust.Now;
        if (!IsOpen && (!current.IsIdentity || !Spots.Kept.IsEmpty)) {
            var parts = new List<string>();
            void Add(LocalText name, int v, bool sign = true) { if (v != 0) parts.Add(name.Now + " " + v.ToString(sign ? "+0;-0;0" : "0", CultureInfo.InvariantCulture)); }
            Add(ViewerTexts.Brightness, Light.Level(current.Brightness));
            Add(ViewerTexts.Contrast, current.Contrast);
            Add(ViewerTexts.Saturation, current.Saturation);
            Add(ViewerTexts.Temperature, current.Temperature);
            Add(ViewerTexts.Sharpness, current.Sharpness, false);
            Add(ViewerTexts.Highlights, current.Highlights);
            Add(ViewerTexts.Shadows, current.Shadows);
            Add(ViewerTexts.Vibrance, current.Vibrance);
            Add(ViewerTexts.SpotOnly, Spots.Kept.All.Count, false);
            if (parts.Count > 2) label += " (" + parts[0] + " · " + parts[1] + MovingTexts.AndMore.Format(parts.Count - 2) + ")";
            else if (parts.Count > 0) label += " (" + string.Join(" · ", parts) + ")";
        }
        opener.Content = label + (IsOpen ? "  ▴" : "  ▾");
    }

    /// <summary>The large view's adjust keys, as the person set them, work the same here. True when the key was used.</summary>
    public bool HandleKey(KeyCode key, KeyMods mods, bool repeat) {
        if (AppState.Settings.ViewerKeys().CommandFor(key, mods) is not { Group: CommandGroup.Adjust } command) return false;
        long now = Environment.TickCount64;
        // (Held down it speeds up; a press of its own starts small again.)
        if (!repeat || key != stepKey) { stepKey = key; stepSince = now; }
        if (command.OncePerPress && repeat) return true;
        long held = now - stepSince;
        int step = Math.Max(1, AppState.Settings.Get(AppSettings.BrightnessStep)) * (held < 600 ? 1 : held < 1500 ? 2 : 4);
        // (The chosen spot's; with none chosen the whole picture's.)
        if (Spots.Editing && Spots.HasChosen) return SpotAdjustKey(command.Id, step);
        switch (command.Id) {
            case "brighter": SetWhole(0, Light.Level(current.Brightness) + step); break;
            case "darker": SetWhole(0, Light.Level(current.Brightness) - step); break;
            case "contrastUp": SetWhole(1, current.Contrast + step); break;
            case "contrastDown": SetWhole(1, current.Contrast - step); break;
            case "saturationUp": SetWhole(2, current.Saturation + step); break;
            case "saturationDown": SetWhole(2, current.Saturation - step); break;
            case "warmer": SetWhole(3, current.Temperature + step); break;
            case "cooler": SetWhole(3, current.Temperature - step); break;
            case "sharpen":
                if (current.Sharpness > 0) { lastSharpness = current.Sharpness; SetWhole(4, 0); } else SetWhole(4, lastSharpness);
                break;
            case "brightnessReset": PressReset(); break;
            case "brightnessStyle": if (AppState.Settings.LightList) OpenStyleList(); else SwitchWholeStyle(); break;
            case "autoAdjust": _ = RunAuto(); break;
            default: return false;
        }
        return true;
    }

    bool SpotAdjustKey(string id, int step) {
        void Step(int field, int by) => Spot(Spots.SetField(field, Spots.Field(field) + by));
        switch (id) {
            case "brighter": Step(0, step); break;
            case "darker": Step(0, -step); break;
            case "contrastUp": Step(1, step); break;
            case "contrastDown": Step(1, -step); break;
            case "saturationUp": Step(2, step); break;
            case "saturationDown": Step(2, -step); break;
            case "warmer": Step(3, step); break;
            case "cooler": Step(3, -step); break;
            case "sharpen":
                int sharp = Spots.Field(4);
                if (sharp > 0) lastSharpness = sharp;
                Spot(Spots.SetField(4, sharp > 0 ? 0 : lastSharpness));
                break;
            case "brightnessReset": PressReset(); break;
            case "brightnessStyle": if (AppState.Settings.LightList) OpenStyleList(); else SwitchStyle(); break;
            case "autoAdjust": _ = RunAuto(); break;
            default: return false;
        }
        return true;
    }

    internal SpotBar BarForChecks => bar;
    internal Button OpenerForChecks => opener;
    internal Button AutoForChecks => auto;
    internal Button ResetForChecks => reset;
    internal Button StyleForChecks => style;
    internal string StyleWordsForChecks => KeyWords.Of(styleWords);
    internal AdjustRows RowsForChecks => rows;
    internal string NoteForChecks => note.IsVisible ? (note.Text ?? "").Replace("⁠", "") : "";
}
