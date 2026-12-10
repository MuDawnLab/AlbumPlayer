using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The brightness rule with its numbers to change, one part for two places: the options' chapter "Large view" and the
/// column at the right of the large view. From the top: in the large view the current brightness
/// as a small pill, the five types in the 4-key cycle order (including Milky;
/// three on the first row, two on the second) with a short description underneath, the
/// graph (the curve of the brightness now, ±100, unchanged, the defaults) with the name of each line and the grays
/// before and after, then for brighter and for darker the formula written once with its letters and under it one line
/// for each letter: its plain name, its box and a short line to drag; [Back to default] (again: the numbers from
/// before), in the large view [Hold to see the default], and one small line of what x, y and k are. In the large view
/// a type pressed here is the screen's type at once, as in the list of the 4 key, and the column always shows the
/// screen's type, whatever changed it. In the options, where there is no screen, a type pressed changes the graph
/// only. The numbers are one set for the program (<see cref="RuleNumbersNow"/>): a change here shows everywhere at
/// once. The curve and the strips are drawn again once a frame at most, and nothing here reads the picture. Nothing
/// above the lines that are dragged changes its height while they are: what may come and go there keeps a place of its
/// own.
/// </summary>
public sealed class LightFormula : StackPanel {
    // The short lines go this far; a box takes any number the rule allows. (Where the line is, not a limit: a number past it puts
    // the knob at the end.) The last is in tenths of powers of ten: 0.001 to 0.1.
    static readonly (double From, double To, double Step, int Places)[] Lines =
        [(1, 8, 0.1, 2), (0, 0.3, 0.005, 3), (0, 1, 0.05, 2), (1, 8, 0.1, 2), (-3, -1, 0.05, 4), (0.51, 0.99, 0.01, 2), (0, 1, 0.05, 2), (0, 50, 1, 1), (0.1, 0.9, 0.05, 2)];
    static readonly LocalText[] Says = [LightTexts.BaseSays, LightTexts.VeilSays, LightTexts.DownSays, LightTexts.DarkSays, LightTexts.ToeSays,
        LightTexts.MidSays, LightTexts.StrengthSays, LightTexts.StepSays, LightTexts.SheetCapSays];
    static readonly LocalText[] Names = [LightTexts.BaseName, LightTexts.VeilName, LightTexts.DownName, LightTexts.DarkName, LightTexts.ToeName,
        LightTexts.MidName, LightTexts.StrengthName, LightTexts.StepName, LightTexts.SheetCapName];
    // The letter each number has in the formula: a = Base, v = Veil, d = Down, g = Dark, t = Toe; A = Mid (Clean, as
    // named it), s = Strength and e = Step (Even), c = SheetCap (Milky).
    static readonly string[] Letters = ["a", "v", "d", "g", "t", "A", "s", "e", "c"];
    // The five types, in the order of the 4 key (Milky too).
    static readonly LightStyle[] Kinds = Light.Order;

    readonly bool inViewer;
    readonly Button[] kinds;
    readonly Button resetButton;
    // [Hold to see the default]: the large view only.
    readonly Button? hold;
    readonly StackPanel softRows = new() { Spacing = 6 }, darkRows = new() { Spacing = 6 }, sheetRows = new() { Spacing = 6 }, cleanRows = new() { Spacing = 6 },
        evenRows = new() { Spacing = 6 };
    // Even: midpoint-weighted CIE L* curve, or linear L* shift (ends move too), each with its preview and parameter.
    readonly StackPanel evenOwn = new() { Spacing = 4 }, evenEnds = new() { Spacing = 4 };
    readonly CheckBox endsBox;
    readonly FormulaPicture picture;
    readonly TextBlock why = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    // What the type chosen changes and when it helps, right under the types.
    readonly TextBlock about = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, -2, 0, 0) };
    readonly TextBlock levelWords = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly Border pill, coverMark;
    readonly List<(int Field, TextBox Box)> boxes = new();
    readonly Slider[] sliders = new Slider[LightNumbers.Count];
    LightStyle kind = LightStyle.Soft;
    LightStyle? styleSeen;
    bool syncing, dragging, wheeling;
    // [Reset] works both ways: right after it, [Undo] brings back the numbers from before.
    LightNumbers? beforeReset;
    bool justReset;

    /// <summary>The large view: the screen shows the first numbers while on (null outside the large view).</summary>
    public Action<bool>? Peek { get; init; }
    /// <summary>The large view: a type pressed here goes on the screen (as in the list of the 4 key: a spot's while spots are drawn).</summary>
    public Action<LightStyle>? Pick { get; init; }
    /// <summary>The person is done with a line (Esc): the keys are the large view's again.</summary>
    public Action? Done { get; init; }

    public LightFormula(bool inViewer) {
        this.inViewer = inViewer;
        Spacing = 8;
        picture = new FormulaPicture(inViewer);

        // The brightness now, and beside it (in the same line, so nothing moves) whether the screen has a thumbnail's own numbers.
        pill = new Border { Classes = { "round" }, Padding = new Thickness(9, 2, 9, 3), Child = levelWords, VerticalAlignment = VerticalAlignment.Center };
        var markWords = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "accent" } }.Text(LightTexts.CoverMark);
        coverMark = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(6, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = markWords, IsVisible = false };
        MakingParts.Paint(coverMark, Border.BorderBrushProperty, "Accent");
        if (inViewer) {
            var top = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            Avalonia.Controls.Grid.SetColumn(coverMark, 1);
            top.Children.Add(pill);
            top.Children.Add(coverMark);
            Children.Add(top);
        }

        var (kindBox, kindButtons) = KindChooser();
        kinds = kindButtons;
        Children.Add(kindBox);
        Children.Add(about);

        Children.Add(picture);

        // Soft: y = vk + (1 − vk)(1 − (1 − x)^(a^k)) and y = x − d·|k|·x(1 − x).
        softRows.Children.Add(Group(LightTexts.Brighter,
            [new MathLine(MathLine.V("y"), MathLine.P(" = "), MathLine.S("v"), MathLine.V("k"), MathLine.P(" + (1 − "), MathLine.S("v"), MathLine.V("k"), MathLine.P(")(1 − (1 − "),
                MathLine.V("x"), MathLine.P(")"), MathLine.S("a", 1), MathLine.V("k", 2), MathLine.P(")"))],
            Row(0), Row(1)));
        softRows.Children.Add(Rule());
        softRows.Children.Add(Group(LightTexts.Darker,
            [new MathLine(MathLine.V("y"), MathLine.P(" = "), MathLine.V("x"), MathLine.P(" − "), MathLine.S("d"), MathLine.P("·|"), MathLine.V("k"), MathLine.P("|·"),
                MathLine.V("x"), MathLine.P("(1 − "), MathLine.V("x"), MathLine.P(")"))],
            Row(2)));
        // See in the dark: f(x) = ((x + t) / (1 + t))^p with p = g^−k, made to start at black: y = (f(x) − f(0)) / (1 − f(0)); darker x^(2^|k|).
        darkRows.Children.Add(Group(LightTexts.Brighter,
            [new MathLine(MathLine.V("y"), MathLine.P(" = (f("), MathLine.V("x"), MathLine.P(") − f(0)) / (1 − f(0))")),
             new MathLine(MathLine.P("f("), MathLine.V("x"), MathLine.P(") = (("), MathLine.V("x"), MathLine.P(" + "), MathLine.S("t"), MathLine.P(") / (1 + "), MathLine.S("t"), MathLine.P("))"),
                MathLine.V("p", 1)),
             new MathLine(MathLine.V("p"), MathLine.P(" = "), MathLine.S("g"), MathLine.P("−", 1), MathLine.V("k", 1))],
            Row(3), Row(4)));
        darkRows.Children.Add(Rule());
        darkRows.Children.Add(Group(LightTexts.Darker,
            [new MathLine(MathLine.V("y"), MathLine.P(" = "), MathLine.V("x"), MathLine.P("2", 1), MathLine.P("|", 2), MathLine.V("k", 2), MathLine.P("|", 2)),
             new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap }.Text(LightTexts.DarkDarker, keepWords: true)]));
        // Milky: a capped veil, y = c·k + (1 − c·k)x brighter and y = (1 − c·|k|)x darker, so +100 never turns all white.
        sheetRows.Children.Add(Group(LightTexts.BothWays,
            [new MathLine(MathLine.P("(+):  "), MathLine.V("y"), MathLine.P(" = "), MathLine.S("c"), MathLine.V("k"), MathLine.P(" + (1 − "), MathLine.S("c"), MathLine.V("k"), MathLine.P(")"), MathLine.V("x")),
             new MathLine(MathLine.P("(−):  "), MathLine.V("y"), MathLine.P(" = (1 − "), MathLine.S("c"), MathLine.P("|"), MathLine.V("k"), MathLine.P("|)"), MathLine.V("x"))],
            Row(8)));
        // Clean (Sol's curve): y = x / (1 + q(1 − x)), q = 1/m − 2, m = 0.5 + (A − 0.5)·k.
        cleanRows.Children.Add(Group(LightTexts.BothWays,
            [new MathLine(MathLine.V("y"), MathLine.P(" = "), MathLine.V("x"), MathLine.P(" / (1 + "), MathLine.V("q"), MathLine.P("(1 − "), MathLine.V("x"), MathLine.P("))")),
             new MathLine(MathLine.V("q"), MathLine.P(" = 1/"), MathLine.V("m"), MathLine.P(" − 2,  "), MathLine.V("m"), MathLine.P(" = 0.5 + ("), MathLine.S("A"), MathLine.P(" − 0.5)·"), MathLine.V("k")),
             Note(LightTexts.CleanWhat)],
            Row(5)));
        // Even (CIE L*): L′ = L + s·k·L(100 − L)/100 preserving black/white; or linear shift L′ = L + e·k.
        // Description comes first, followed by the L* definition.
        evenOwn.Children.Add(Note(LightTexts.EvenWhat));
        evenOwn.Children.Add(new MathLine(MathLine.V("L"), MathLine.P("′ = "), MathLine.V("L"), MathLine.P(" + "), MathLine.S("s"), MathLine.P("·"), MathLine.V("k"), MathLine.P("·"),
            MathLine.V("L"), MathLine.P("(100 − "), MathLine.V("L"), MathLine.P(") / 100")));
        evenOwn.Children.Add(Row(6));
        evenEnds.Children.Add(Note(LightTexts.EndsWhat));
        evenEnds.Children.Add(new MathLine(MathLine.V("L"), MathLine.P("′ = "), MathLine.V("L"), MathLine.P(" + "), MathLine.S("e"), MathLine.P("·"), MathLine.V("k")));
        evenEnds.Children.Add(Row(7));
        endsBox = MakingParts.Check(LightTexts.Ends, false, Ends);
        endsBox.Focusable = false;
        Tx.Follow(endsBox, b => ToolTip.SetTip(b, TextRules.KeepWords(LightTexts.EndsTip.Now)));
        evenRows.Children.Add(Group(LightTexts.BothWays, [], evenOwn, evenEnds, endsBox, Note(LightTexts.EvenL)));
        evenEnds.Margin = evenOwn.Margin;
        Children.Add(softRows);
        Children.Add(darkRows);
        Children.Add(sheetRows);
        Children.Add(cleanRows);
        Children.Add(evenRows);
        Children.Add(why);

        resetButton = Small(PressReset);
        // (Its tip says why while it is dim, as [Hold to see the default] does: 192.)
        ToolTip.SetShowOnDisabled(resetButton, true);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 4, Children = { resetButton } };
        if (inViewer) {
            // Held, not clicked: the defaults for as long as it is down.
            var hold = this.hold = Small(null).Label(LightTexts.Hold);
            ToolTip.SetShowOnDisabled(hold, true);
            hold.AddHandler(PointerPressedEvent, (_, e) => { if (hold.IsEnabled && e.GetCurrentPoint(hold).Properties.IsLeftButtonPressed) Peek?.Invoke(true); }, RoutingStrategies.Tunnel, true);
            hold.AddHandler(PointerReleasedEvent, (_, _) => Peek?.Invoke(false), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            hold.PointerCaptureLost += (_, _) => Peek?.Invoke(false);
            buttons.Children.Add(hold);
        }
        Children.Add(buttons);
        Children.Add(new TextBlock { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap }.Text(LightTexts.Letters, keepWords: true));

        AttachedToVisualTree += (_, _) => { RuleNumbersNow.Changed += Show; L.Changed += Language; Show(); };
        DetachedFromVisualTree += (_, _) => { RuleNumbersNow.Changed -= Show; L.Changed -= Language; if (inViewer) Peek?.Invoke(false); };
        Show();
    }

    // (The names in the graph are drawn: another language draws them again.)
    void Language() { picture.InvalidateVisual(); Show(); }

    static LightNumbers Now => RuleNumbersNow.Current ?? LightNumbers.First;

    // ----- the parts -----

    static Button Small(Action? click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 27, MinWidth = 0, Padding = new Thickness(10, 2, 10, 3), FontSize = 12.5, Focusable = false };
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    // The five types as one control (MakingParts.Segment's look): two on the first row (환하게, 어두운 곳은 그대로) and three on the
    // second (어두운 곳 자세히 보기, 날림 없이, 뽀얗게), so both long names have room in the viewer's column.
    (Border Box, Button[] Buttons) KindChooser() {
        var made = new Button[Kinds.Length];
        var top = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*") };
        var bottom = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("4*,2*,2*"), Margin = new Thickness(0, 2, 0, 0) };
        for (int i = 0; i < Kinds.Length; i++) {
            var style = Kinds[i];
            var button = new Button { Classes = { "segment" }, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center }
                .Label(ViewerTexts.StyleName(style));
            button.Click += (_, _) => Choose(style);
            Avalonia.Controls.Grid.SetColumn(button, i < 2 ? i : i - 2);
            (i < 2 ? top : bottom).Children.Add(button);
            made[i] = button;
        }
        var box = new Border { Child = new StackPanel { Children = { top, bottom } }, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(2) };
        MakingParts.Paint(box, Border.BackgroundProperty, "Panel");
        MakingParts.Paint(box, Border.BorderBrushProperty, "Line");
        Tx.Follow(box, b => Avalonia.Automation.AutomationProperties.SetName(b, LightTexts.Kind.Now));
        return (box, made);
    }

    // "Brighter" or "darker": its name, the formula, and a line for each of its numbers.
    static StackPanel Group(LocalText name, Control[] formula, params Control[] rows) {
        var group = new StackPanel { Spacing = 4 };
        group.Children.Add(new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold }.Text(name));
        foreach (var line in formula) group.Children.Add(line);
        if (rows.Length > 0) rows[0].Margin = new Thickness(0, 4, 0, 0);
        foreach (var row in rows) group.Children.Add(row);
        return group;
    }

    static Border Rule() => new() { Classes = { "line" }, Height = 1, Margin = new Thickness(0, 2) };

    static TextBlock Note(LocalText words) => new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap }.Text(words, keepWords: true);

    TextBox Box(int field) {
        var box = new TextBox { Classes = { "number" }, Width = 64, MinWidth = 0, MinHeight = 24, Padding = new Thickness(4, 1), FontSize = 12.5, MaxLength = 10,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Tx.Follow(box, b => { ToolTip.SetTip(b, TextRules.KeepWords(Says[field].Now)); Avalonia.Automation.AutomationProperties.SetName(b, Names[field].Now); });
        string before = "";
        box.GotFocus += (_, _) => before = box.Text ?? "";
        box.LostFocus += (_, _) => { if ((box.Text ?? "") != before) Typed(field, box); };
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Typed(field, box); before = box.Text ?? ""; Done?.Invoke(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = before; Done?.Invoke(); e.Handled = true; }
        };
        boxes.Add((field, box));
        return box;
    }

    // One number's line: its letter, its plain name and its box, and right under them the short line to drag.
    Control Row(int field) {
        var letter = new TextBlock { Text = Letters[field], FontSize = 15, FontStyle = FontStyle.Italic, FontWeight = FontWeight.SemiBold, Classes = { "accent" },
            MinWidth = 14, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }.Text(Names[field], keepWords: true);
        Tx.Follow(name, n => ToolTip.SetTip(n, TextRules.KeepWords(Says[field].Now)));
        var box = Box(field);
        var head = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Avalonia.Controls.Grid.SetColumn(name, 1);
        Avalonia.Controls.Grid.SetColumn(box, 2);
        head.Children.Add(letter);
        head.Children.Add(name);
        head.Children.Add(box);

        var (from, to, step, _) = Lines[field];
        var slider = new Slider { Classes = { "quiet" }, Minimum = from, Maximum = to, SmallChange = step, LargeChange = step * 5, Focusable = true,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, -8, 0, -6) };
        Tx.Follow(slider, s => ToolTip.SetTip(s, TextRules.KeepWords(Says[field].Now + " " + LightTexts.NumberTip.Now)));
        slider.ValueChanged += (_, e) => { if (!syncing) Slid(field, e.NewValue); };
        // (Clicked, the line has the arrow keys until Esc or a click on the picture. While it is dragged no tip comes up over it.)
        slider.AddHandler(PointerPressedEvent, (_, _) => { dragging = true; Tips(slider, false); slider.Focus(); }, RoutingStrategies.Tunnel, true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => { dragging = false; Tips(slider, true); RuleNumbersNow.Set(RuleNumbersNow.Current); }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        slider.PointerCaptureLost += (_, _) => Tips(slider, true);
        slider.AddHandler(PointerWheelChangedEvent, (_, e) => {
            if (!slider.IsKeyboardFocusWithin) return;
            wheeling = true;
            slider.Value = Math.Clamp(slider.Value + Math.Sign(e.Delta.Y) * step, from, to);
            wheeling = false;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        slider.AddHandler(KeyDownEvent, (_, e) => {
            if (e.Key == Key.Escape) { Done?.Invoke(); e.Handled = true; }
            else if (e.Key is Key.Left or Key.Right) { slider.Value = Math.Clamp(slider.Value + (e.Key == Key.Left ? -step : step), from, to); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        sliders[field] = slider;
        return new StackPanel { Spacing = 0, Children = { head, slider } };
    }

    static void Tips(Control control, bool on) {
        if (!on) ToolTip.SetIsOpen(control, false);
        ToolTip.SetServiceEnabled(control, on);
    }

    // ----- what the person does -----

    // In the large view the screen takes it (and its status comes back with it); in the options the graph only.
    void Choose(LightStyle to) {
        kind = to;
        Show();
        if (inViewer) Pick?.Invoke(to);
    }

    // '검은색·흰색도 같이 바꾸기' (once '끝도 함께 옮기기'): Even's other formula, saved at once.
    void Ends(bool on) {
        if (syncing || Now.Ends == on) return;
        var next = Now with { Ends = on };
        if (next.Breaks()) { Tell(LightTexts.TooBig); Show(); return; }
        Tell(null);
        justReset = false;
        RuleNumbersNow.Set(next);
    }

    void Typed(int field, TextBox box) {
        if (MakingParts.Number(box.Text) is not { } value) { Tell(LightTexts.NotANumber); Show(); return; }
        Put(field, value, resting: true);
    }

    void Slid(int field, double at) {
        var (_, _, _, places) = Lines[field];
        double value = field == 4 ? Math.Round(Math.Pow(10, at), places) : Math.Round(at, places);
        Put(field, value, resting: !dragging);
    }

    void Put(int field, double value, bool resting) {
        if (Now.WhyNot(field, value) is { } reason) { Tell(reason); Show(); return; }
        Tell(null);
        justReset = false;
        // (A line that is let go of saves; one rolled with the wheel or moved with keys saves when it rests.)
        RuleNumbersNow.Set(Now.With(field, value), resting && !IsSliding(field));
    }

    bool IsSliding(int field) => sliders[field] is { IsKeyboardFocusWithin: true } || dragging || wheeling;

    void PressReset() {
        Tell(null);
        if (justReset && beforeReset != null && RuleNumbersNow.Current == null) {
            var back = beforeReset;
            beforeReset = null;
            justReset = false;
            RuleNumbersNow.Set(back);
            return;
        }
        if (RuleNumbersNow.Current == null) return;
        beforeReset = RuleNumbersNow.Current;
        justReset = true;
        RuleNumbersNow.Set(null);
    }

    void Tell(LocalText? reason) {
        why.IsVisible = reason != null;
        why.Text = reason == null ? "" : TextRules.KeepWords(reason.Now);
    }

    // ----- what it shows -----

    int level;
    LightNumbers? onScreen;
    LightStyle screenStyle;
    bool hasScreen, coverOn, spotNow;
    LocalText? holdOff = LightTexts.HoldZero;

    /// <summary>The large view's state: the brightness now, its type, the numbers the screen uses, and whether those are a
    /// thumbnail's own (the player says so when it puts them on: they are not worked out here from comparing numbers). While spots
    /// are drawn the brightness and the type are the chosen spot's (or the next one's), as the [밝기 종류] button says.</summary>
    /// <param name="fresh">The column has just opened: it takes the screen's type whatever it showed before.</param>
    public void Show(ViewerStatus status, bool fresh = false) {
        bool spot = status.Spot.Editing;
        int now = Light.Level(spot ? status.Spot.Values.Brightness : status.Adjust.Brightness);
        var style = spot ? status.Spot.Style : status.Style;
        var numbers = status.Adjust.Numbers;
        // The screen's type is the column's whenever it changes there (4, its list, another file or spot) and when the column opens.
        // (A type pressed here shows at once; a state still on its way with the type from before has nothing new and leaves it.)
        if (fresh || style != styleSeen) kind = style;
        styleSeen = style;
        var off = HoldOff(status);
        if (off != holdOff) { holdOff = off; ShowHold(); }
        if (!fresh && hasScreen && now == level && numbers == onScreen && status.CoverNumbers == coverOn && style == screenStyle && spot == spotNow) return;
        hasScreen = true;
        level = now;
        onScreen = numbers;
        coverOn = status.CoverNumbers;
        screenStyle = style;
        spotNow = spot;
        Show();
    }

    void Show() {
        var now = Now;
        int shown = Math.Max(0, Array.IndexOf(Kinds, kind));
        MakingParts.Show(kinds, shown);
        softRows.IsVisible = kind == LightStyle.Soft;
        darkRows.IsVisible = kind == LightStyle.Dark;
        sheetRows.IsVisible = kind == LightStyle.Sheet;
        cleanRows.IsVisible = kind == LightStyle.Clean;
        evenRows.IsVisible = kind == LightStyle.Even;
        about.Text = TextRules.KeepWords(LightTexts.About(kind).Now);
        evenOwn.IsVisible = !now.Ends;
        evenEnds.IsVisible = now.Ends;
        foreach (var (field, box) in boxes) {
            string text = LightNumbers.Write(now[field]);
            if (!box.IsFocused && box.Text != text) box.Text = text;
        }
        syncing = true;
        if (endsBox.IsChecked != now.Ends) endsBox.IsChecked = now.Ends;
        for (int i = 0; i < sliders.Length; i++) {
            double at = i == 4 ? Math.Log10(now[i]) : now[i];
            if (!sliders[i].IsKeyboardFocusWithin && !dragging || Math.Abs(sliders[i].Value - at) > Lines[i].Step) sliders[i].Value = Math.Clamp(at, Lines[i].From, Lines[i].To);
        }
        syncing = false;
        bool undo = justReset && beforeReset != null && RuleNumbersNow.Current == null;
        if (!undo) justReset = false;
        resetButton.Content = (undo ? LightTexts.Undo : LightTexts.Reset).Now;
        resetButton.IsEnabled = undo || RuleNumbersNow.Current != null;
        ToolTip.SetTip(resetButton, TextRules.KeepWords((resetButton.IsEnabled ? LightTexts.ResetTip : LightTexts.ResetNone).Now));
        ShowHold();
        // The curve marked is the brightness on the screen, drawn with this type (none while the screen has the other type); in the
        // options, where there is no screen, +100.
        int? marked = !inViewer ? 100 : screenStyle == kind || level == 0 ? level : null;
        picture.Show(now, kind, marked);
        if (inViewer) {
            levelWords.Text = (spotNow ? LightTexts.LevelSpot : LightTexts.LevelNow).Format(level, ViewerTexts.StyleName(screenStyle).Now);
            ToolTip.SetTip(pill, level == 0 ? TextRules.KeepWords(LightTexts.LevelZero.Now) : null);
            coverMark.IsVisible = coverOn;
            ToolTip.SetTip(coverMark, coverOn
                ? TextRules.KeepWords(LightTexts.CoverNumbers.Format(Listed(onScreen ?? LightNumbers.First)))
                : null);
        }
    }

    // Why [Hold to see the default] would change nothing on the screen; null: it would. (the numbers the screen uses were
    // the defaults, or the column showed another type.) Worked out from the curves on the screen, the whole picture's and
    // each spot's (the spots take the whole picture's numbers), with the numbers there against the defaults: every
    // brightness 0, or all of them Milky's (no numbers), or the same curves.
    static LocalText? HoldOff(ViewerStatus status) {
        var numbers = status.Adjust.Numbers;
        var values = new List<int>(status.Spots.All.Count + 2) { status.Adjust.Brightness };
        foreach (var spot in status.Spots.All) values.Add(spot.Values.Brightness);
        if (status.Spot.Editing && status.Spot.Chosen) values.Add(status.Spot.Values.Brightness);
        bool lit = false;
        foreach (int value in values) {
            if (Light.Level(value) == 0) continue;
            lit = true;
            if (Light.CurveOf(value, numbers) != Light.CurveOf(value)) return null;
        }
        return !lit ? LightTexts.HoldZero : LightTexts.HoldSame;
    }

    // Dim, with the reason as its tip, while holding it would change nothing; let go of the screen's defaults if it was held.
    void ShowHold() {
        if (hold == null) return;
        bool can = holdOff == null;
        if (hold.IsEnabled && !can) Peek?.Invoke(false);
        hold.IsEnabled = can;
        ToolTip.SetTip(hold, TextRules.KeepWords((holdOff ?? LightTexts.HoldTip).Now));
    }

    // A thumbnail's numbers in a line: the five of before, and the later ones only when one of them is not its first.
    static string Listed(LightNumbers numbers) {
        string line = string.Join(" · ", Enumerable.Range(0, numbers.NewAreFirst ? LightNumbers.OldCount : LightNumbers.Count).Select(i => LightNumbers.Write(numbers[i])));
        return numbers.Ends ? line + " · " + LightTexts.Ends.Now : line;
    }

    // For the checks.
    internal IReadOnlyList<(int Field, TextBox Box)> BoxesForChecks => boxes;
}

/// <summary>
/// One line of a formula, drawn piece by piece: plain signs, letters the rule works with (italic) and the letters of the numbers that
/// can be changed (italic, in the accent color), each on the line, raised once or raised twice (a power of a power). It is one line
/// always; where the room is narrower than it, it is drawn smaller to fit.
/// </summary>
sealed class MathLine : Control {
    public enum Kind { Plain, Letter, Number }
    public readonly record struct Piece(string Text, int Up, Kind Kind);

    public static Piece P(string text, int up = 0) => new(text, up, Kind.Plain);
    public static Piece V(string text, int up = 0) => new(text, up, Kind.Letter);
    public static Piece S(string text, int up = 0) => new(text, up, Kind.Number);

    const double Size = 14;
    readonly Piece[] pieces;
    double scale = 1;

    public MathLine(params Piece[] pieces) {
        this.pieces = pieces;
        HorizontalAlignment = HorizontalAlignment.Left;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    static double SizeOf(int up) => up == 0 ? Size : up == 1 ? Size * 0.72 : Size * 0.6;
    // How far the bottom of a raised piece is above the line it stands on.
    static double Rise(int up) => up == 0 ? 0 : up == 1 ? Size * 0.42 : Size * 0.42 + Size * 0.72 * 0.38;

    FontFamily Font => this.TryFindResource("AppFont", ActualThemeVariant, out object? found) && found is FontFamily family ? family : FontFamily.Default;
    IBrush Brush(string name, IBrush fallback) => this.TryFindResource(name, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : fallback;

    FormattedText Text(Piece piece, double s, IBrush brush) {
        var face = new Typeface(Font, piece.Kind == Kind.Plain ? FontStyle.Normal : FontStyle.Italic, piece.Kind == Kind.Number ? FontWeight.SemiBold : FontWeight.Normal);
        return new FormattedText(piece.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, SizeOf(piece.Up) * s, brush);
    }

    // The width of the whole line, and how far its top is above the line the plain pieces stand on (at a scale).
    (double Width, double Top, double Base, double Height) Measure(double s) {
        double width = 0, top = 0, below = 0;
        foreach (var piece in pieces) {
            var text = Text(piece, s, Brushes.Black);
            width += text.WidthIncludingTrailingWhitespace + (piece.Kind == Kind.Plain ? 0 : 0.8 * s);
            top = Math.Max(top, Rise(piece.Up) * s + text.Baseline);
            below = Math.Max(below, text.Height - text.Baseline - Rise(piece.Up) * s);
        }
        return (width, top, top, top + below);
    }

    protected override Size MeasureOverride(Size available) {
        var natural = Measure(1);
        scale = double.IsFinite(available.Width) && natural.Width > available.Width && available.Width > 0 ? Math.Max(0.6, available.Width / natural.Width) : 1;
        var drawn = scale == 1 ? natural : Measure(scale);
        return new Size(Math.Ceiling(drawn.Width), Math.Ceiling(drawn.Height));
    }

    public override void Render(DrawingContext context) {
        var (_, _, baseline, _) = Measure(scale);
        var text = Brush("Text", Brushes.Black);
        var accent = Brush("Accent", Brushes.SteelBlue);
        double x = 0;
        foreach (var piece in pieces) {
            var words = Text(piece, scale, piece.Kind == Kind.Number ? accent : text);
            context.DrawText(words, new Point(x, baseline - Rise(piece.Up) * scale - words.Baseline));
            x += words.WidthIncludingTrailingWhitespace + (piece.Kind == Kind.Plain ? 0 : 0.8 * scale);
        }
    }
}

/// <summary>
/// The graph of the brightness rule, the names of its lines, and two gray strips (before, after) as wide as it. Drawn when something
/// it shows is another thing now; the toolkit draws at most once a frame, whatever is asked in between. Its height depends on its
/// width only: the names of the lines have their places whether each line is drawn or not.
/// </summary>
sealed class FormulaPicture : Control {
    // (Inset: how far the graph is inside its frame, so a line along black or white, Milky's ±100, is not lost in the frame: 192.)
    const double Strip = 14, Gap = 3, Most = 380, NameRow = 17, Inset = 4;
    readonly bool inViewer;
    LightNumbers numbers = LightNumbers.First;
    LightStyle kind;
    int? marked;

    public FormulaPicture(bool inViewer) {
        this.inViewer = inViewer;
        HorizontalAlignment = HorizontalAlignment.Left;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <param name="marked">The level whose curve is drawn bold with its number (null: none).</param>
    public void Show(LightNumbers now, LightStyle style, int? marked) {
        if (now == numbers && style == kind && marked == this.marked) return;
        numbers = now;
        kind = style;
        this.marked = marked;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) {
        double width = Math.Min(Most, double.IsInfinity(available.Width) ? Most : available.Width);
        return new Size(width, Tall(width));
    }

    static double Graph(double width) => Math.Round(Math.Clamp(width * 0.62, 120, 210));
    static double Tall(double width) => Graph(width) + 6 + NameRow * 2 + 6 + Strip * 2 + Gap;

    IBrush Brush(string name, IBrush fallback) => this.TryFindResource(name, ActualThemeVariant, out object? found) && found is IBrush brush ? brush : fallback;
    FontFamily Font => this.TryFindResource("AppFont", ActualThemeVariant, out object? found) && found is FontFamily family ? family : FontFamily.Default;

    public override void Render(DrawingContext context) {
        double width = Math.Min(Most, Bounds.Width), graph = Graph(width);
        var line = Brush("Line", Brushes.Gray);
        var subtle = Brush("Subtle", Brushes.Gray);
        var accent = Brush("Accent", Brushes.SteelBlue);
        var text = Brush("Text", Brushes.Black);
        var frame = new Rect(0.5, 0.5, Math.Max(40, width - 1), graph);
        context.DrawRectangle(null, new Pen(line, 1), frame);
        var box = frame.Deflate(Inset);

        // The lines, from the quietest up: unchanged, ±100 with these numbers, the first numbers where these are others, the one now.
        var same = new Pen(subtle, 1) { DashStyle = new DashStyle([3, 3], 0) };
        var ends = new Pen(new SolidColorBrush(subtle is ISolidColorBrush plain ? plain.Color : Colors.Gray, 0.45), 1.3);
        var first = new Pen(subtle, 1) { DashStyle = new DashStyle([1.5, 2.5], 0) };
        var bold = new Pen(accent, 2.6) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        context.DrawLine(same, box.BottomLeft, box.TopRight);
        foreach (int end in new[] { 100, -100 }) Curve(context, box, Light.CurveOf(Light.Encode(end, kind), numbers), ends);
        int at = marked is { } m && m != 0 ? m : 100;
        // (Only where these numbers draw another line there: not for Milky, nor where only numbers of another type are changed.)
        bool others = Light.CurveOf(Light.Encode(at, kind), numbers) != Light.CurveOf(Light.Encode(at, kind));
        if (others) Curve(context, box, Light.CurveOf(Light.Encode(at, kind)), first);
        if (marked is { } level) {
            var curve = Light.CurveOf(Light.Encode(level, kind), numbers);
            if (level != 0) Curve(context, box, curve, bold);
            // A dot on it in the middle, with its number.
            double y = Math.Clamp(curve.Bend(0.5), 0, 1);
            var dot = new Point(box.X + 0.5 * box.Width, box.Bottom - y * box.Height);
            context.DrawEllipse(accent, null, dot, 3.6, 3.6);
            var words = Words(level.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture), 11.5, accent, bold: true);
            var place = y >= 0.5 ? new Point(dot.X - words.Width - 7, dot.Y - words.Height - 2) : new Point(dot.X + 7, dot.Y + 1);
            context.DrawText(words, new Point(Math.Clamp(place.X, frame.X + 3, frame.Right - words.Width - 3), Math.Clamp(place.Y, frame.Y + 2, frame.Bottom - words.Height - 2)));
        }

        // The names of the lines, two rows; each has its place whether its line is drawn or not.
        double names = graph + 6, half = Math.Round(width / 2);
        LineName(context, 0, names, bold, inViewer ? LightTexts.LineNow.Now : "+100", text, marked is { } shown && shown != 0);
        LineName(context, half, names, ends, LightTexts.LineEnds.Now, text, true);
        LineName(context, 0, names + NameRow, same, LightTexts.LineSame.Now, text, true);
        LineName(context, half, names + NameRow, first, LightTexts.LineFirst.Now, text, others);

        // The grays before and after, at the level marked (or +100), as wide as the graph.
        var bend = Light.CurveOf(Light.Encode(at, kind), numbers);
        double top = names + NameRow * 2 + 6;
        const int steps = 64;
        double cell = box.Width / steps;
        for (int i = 0; i < steps; i++) {
            double x = (i + 0.5) / steps;
            byte before = (byte)Math.Round(x * 255), after = (byte)Math.Clamp(Math.Round(bend.Bend(x) * 255), 0, 255);
            double left = box.X + i * cell;
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(before, before, before)), null, new Rect(left, top, cell + 0.6, Strip));
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(after, after, after)), null, new Rect(left, top + Strip + Gap, cell + 0.6, Strip));
        }
        context.DrawRectangle(null, new Pen(line, 1), new Rect(box.X, top, box.Width, Strip));
        context.DrawRectangle(null, new Pen(line, 1), new Rect(box.X, top + Strip + Gap, box.Width, Strip));
        // (Their names on their dark ends.)
        var white = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        foreach (var (name, y) in new[] { (LightTexts.BandBefore.Now, top), (LightTexts.BandAfter.Now, top + Strip + Gap) }) {
            var words = Words(name, 10, white);
            context.DrawText(words, new Point(box.X + 5, y + (Strip - words.Height) / 2));
        }
    }

    void LineName(DrawingContext context, double x, double y, Pen pen, string name, IBrush brush, bool drawn) {
        if (!drawn) return;
        double middle = y + NameRow / 2;
        context.DrawLine(pen, new Point(x + 1, middle), new Point(x + 19, middle));
        var words = Words(name, 11, brush);
        context.DrawText(words, new Point(x + 24, middle - words.Height / 2));
    }

    FormattedText Words(string text, double size, IBrush brush, bool bold = false) =>
        new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Font, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, brush);

    static void Curve(DrawingContext context, Rect box, Light.Curve curve, Pen pen) {
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open()) {
            const int points = 96;
            for (int i = 0; i <= points; i++) {
                double x = (double)i / points, y = Math.Clamp(curve.Bend(x), 0, 1);
                var p = new Point(box.X + x * box.Width, box.Bottom - y * box.Height);
                if (i == 0) draw.BeginFigure(p, false); else draw.LineTo(p);
            }
            draw.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }
}
