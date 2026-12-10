using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// A small window that belongs to a large view (design 7.4): an ordinary window of the same toolkit, so text size,
/// colors, language and the large view's shortcuts all work in it. It never covers the whole video, and a key
/// pressed while it is in front still does its job in the large view (unless a number is being typed).
/// </summary>
public class ToolWindow : Window {
    public enum Anchor { Pointer, Above }

    protected readonly ViewerWindow Viewer;
    readonly LayoutTransformControl scaleRoot = new();
    readonly ScaleTransform scale = new(1, 1);
    readonly Border card = new() { BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 10, 10) };
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    /// <summary>How much of the monitor's work area the window may be tall (1: all of it; the adjust panel: half).</summary>
    protected double MostOfWorkArea { get; set; } = 1;
    const double BarRoom = 16;
    // Takes the keyboard from a number box, so the keys are the large view's again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    PixelPoint askedAt;
    Anchor askedAnchor;
    bool placed;

    protected ToolWindow(ViewerWindow viewer) {
        Viewer = viewer;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = viewer.Topmost;
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Paper").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("StrongLine").ToBinding();
        card.Child = new Panel { Children = { sink, scroll } };
        AddHandler(PointerPressedEvent, (_, e) => {
            if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) == null) LetGoOfKeys();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        // The scroll bar lies over the right edge of what it scrolls: while there is one, the content keeps clear of it.
        scroll.PropertyChanged += (_, e) => {
            if (e.Property != ScrollViewer.ExtentProperty && e.Property != ScrollViewer.ViewportProperty) return;
            var room = new Thickness(0, 0, scroll.Extent.Height > scroll.Viewport.Height + 0.5 ? BarRoom : 0, 0);
            if (scroll.Padding != room) scroll.Padding = room;
        };
        scaleRoot.LayoutTransform = scale;
        scaleRoot.Child = card;
        Content = scaleRoot;
        ApplyScale();
        UiScale.Changed += ApplyScale;
        viewer.StatusChanged += Refresh;
        viewer.Register(this);
        Opened += (_, _) => {
            if (TryGetPlatformHandle()?.Handle is { } handle and not 0) WindowTools.RoundCorners(handle);
            if (placed) Dispatcher.UIThread.Post(() => { FitAgain(); PlaceAt(askedAt, askedAnchor); }, DispatcherPriority.Loaded);
        };
        // On another monitor's scale the same content is another number of pixels.
        ScalingChanged += (_, _) => Dispatcher.UIThread.Post(FitAgain, DispatcherPriority.Loaded);
        Closed += (_, _) => { UiScale.Changed -= ApplyScale; viewer.StatusChanged -= Refresh; };
    }

    void ApplyScale() { scale.ScaleX = scale.ScaleY = UiScale.Current; }

    /// <summary>For the checks: the size the content asks for.</summary>
    internal Size WantsForChecks => scaleRoot.DesiredSize;
    /// <summary>For the checks: shows the window what a player would be saying.</summary>
    internal void ShowStatusForChecks(ViewerStatus status) => Refresh(status);
    /// <summary>For the checks: some of the content is out of sight and has to be scrolled to.</summary>
    internal bool ScrollsForChecks => Scrolls;
    /// <summary>Some of the content is out of sight and has to be scrolled to.</summary>
    protected bool Scrolls => scroll.Extent.Height > scroll.Viewport.Height + 1;

    /// <summary>What the window shows.</summary>
    protected Control? Inside { get => scroll.Content as Control; set => scroll.Content = value; }

    /// <summary>Called on the screen thread whenever the player's state changed.</summary>
    protected virtual void Refresh(ViewerStatus status) { }

    /// <summary>Shows the window at a place of the screen (pixels), moved as needed so all of it is on the monitor.
    /// It is never taller than the monitor's work area: its rows scroll inside.</summary>
    public void ShowAt(PixelPoint at, Anchor anchor) {
        askedAt = at;
        askedAnchor = anchor;
        placed = true;
        var screen = Viewer.Screens.ScreenFromPoint(at) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        if (screen != null) Limit(new Size(screen.WorkingArea.Width / scaling, screen.WorkingArea.Height / scaling));
        if (unseen) EndUnseen();
        WasShown = true;
        BeforeShow();
        Refresh(Viewer.Status);
        // A first guess from what the content wants; set right once the window has laid itself out.
        scaleRoot.Measure(Size.Infinity);
        var wants = scaleRoot.DesiredSize;
        var where = Fitted(at, anchor, wants, scaling, screen?.WorkingArea);
        // Its size goes with its place: moved at the size it was born with, the window can lie mostly on the
        // monitor next door and take that monitor's scale.
        if (TryGetPlatformHandle()?.Handle is { } handle and not 0)
            WindowTools.PlaceUnseen(handle, where.X, where.Y, (int)Math.Ceiling(wants.Width * scaling), (int)Math.Ceiling(wants.Height * scaling));
        Position = where;
        Show(Viewer);
    }

    // The window is as big as what it shows. If Windows has it at another size (it changed monitors while it
    // was being made), it is laid out once more, which sets its size again.
    void FitAgain() {
        if (!IsVisible || TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return;
        var real = WindowTools.ClientRect(handle);
        var wants = scaleRoot.DesiredSize;
        if (Math.Abs(real.Width - wants.Width * RenderScaling) <= 2 && Math.Abs(real.Height - wants.Height * RenderScaling) <= 2) return;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>The window is never bigger than the monitor's work area (in the toolkit's units): rows that are
    /// too long wrap, and what is too tall scrolls inside.</summary>
    internal void Limit(Size work) {
        scroll.MaxHeight = Math.Max(120, (work.Height * MostOfWorkArea - 24) / UiScale.Current - 24);
        card.MaxWidth = Math.Max(200, (work.Width - 16) / UiScale.Current);
        WidthLimited(card.MaxWidth - card.Padding.Left - card.Padding.Right - 2 - BarRoom);
    }

    /// <summary>Told how wide what the window holds may be at most (a window that gives itself a width keeps to it).</summary>
    protected virtual void WidthLimited(double most) { }

    /// <summary>True once the window was asked to show (one made ahead and dropped never was).</summary>
    internal bool WasShown { get; private set; }

    // ----- made ready ahead -----

    bool unseen;

    /// <summary>
    /// Shows the window where nobody sees it and nothing can touch it: far outside every monitor, and see-through
    /// with the mouse going through it besides; it never comes in front. What a window holds is only really made
    /// the first time it shows, and the very first time in a run of the program that takes long; shown like this,
    /// rows can be put in a few at a time ahead of the moment the window is asked for.
    /// </summary>
    internal void ShowUnseen() {
        if (unseen || IsVisible) return;
        unseen = true;
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        ShowActivated = false;
        Show(Viewer);
        // The toolkit writes the window's styles and its place when it shows it (measured at step 3), so both are
        // set here, right after: this is still before the window's first picture is drawn.
        WindowTools.SetUnseen(handle, true);
        WindowTools.MoveTo(handle, FarAway.X, FarAway.Y);
        UnseenShownForChecks?.Invoke(this);
    }

    // No monitor is here (Windows itself parks minimized windows at -32000).
    static readonly PixelPoint FarAway = new(-30000, -30000);

    /// <summary>For the checks: called right after a window was shown unseen.</summary>
    internal static Action<ToolWindow>? UnseenShownForChecks { get; set; }

    /// <summary>Takes the unseen window off the screen again; it then shows like any other.</summary>
    internal void EndUnseen() {
        if (!unseen) return;
        unseen = false;
        Hide();
        ShowActivated = true;
        if (TryGetPlatformHandle()?.Handle is { } handle and not 0) WindowTools.SetUnseen(handle, false);
    }

    /// <summary>Called just before the window shows: what was left for later is made now.</summary>
    protected virtual void BeforeShow() { }

    protected void PlaceAt(PixelPoint at, Anchor anchor) {
        var screen = Viewer.Screens.ScreenFromPoint(at) ?? Viewer.Screens.Primary;
        var where = Fitted(at, anchor, ClientSize, screen?.Scaling ?? 1, screen?.WorkingArea);
        if (where != Position) Position = where;
    }

    /// <summary>Where in the window (in the toolkit's units) the pointer must not be when the window comes up; null: anywhere.</summary>
    protected virtual Rect? NotUnderPointer() => null;

    /// <summary>Where the pointer is, when that is not the place the window was asked to show at.</summary>
    internal PixelPoint? PointerElsewhere { get; set; }

    PixelPoint Fitted(PixelPoint at, Anchor anchor, Size size, double scaling, PixelRect? work) {
        int w = (int)Math.Ceiling(size.Width * scaling), h = (int)Math.Ceiling(size.Height * scaling);
        int x = anchor == Anchor.Pointer ? at.X : at.X - w / 2, y = anchor == Anchor.Pointer ? at.Y : at.Y - h - (int)(8 * scaling);
        if (work is { } area) {
            x = Math.Clamp(x, area.X + 4, Math.Max(area.X + 4, area.Right - w - 4));
            y = Math.Clamp(y, area.Y + 4, Math.Max(area.Y + 4, area.Bottom - h - 4));
            // Pushed in from an edge of the monitor, the window can have that place right under the pointer: it goes
            // sideways then, as little as it takes.
            if (NotUnderPointer() is { } keep) {
                var pointer = PointerElsewhere ?? at;
                int left = (int)Math.Floor(keep.Left * scaling), right = (int)Math.Ceiling(keep.Right * scaling);
                if (pointer.X >= x + left && pointer.X <= x + right && pointer.Y >= y + keep.Top * scaling && pointer.Y <= y + keep.Bottom * scaling) {
                    int before = pointer.X - right - 1, after = pointer.X - left + 1;
                    bool beforeFits = before >= area.X + 4, afterFits = after + w <= area.Right - 4;
                    if (beforeFits && (!afterFits || x - before <= after - x)) x = before;
                    else if (afterFits) x = after;
                }
            }
        }
        return new PixelPoint(x, y);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (!e.Handled) {
            bool typing = e.Source is TextBox;
            if (e.Key == Key.Escape && !typing) { Close(); e.Handled = true; }
            else if (!typing && Viewer.HandleKey(e)) e.Handled = true;
        }
        if (!e.Handled) base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        Viewer.KeyReleased(e.PhysicalKey);
        base.OnKeyUp(e);
    }

    // ----- small parts the tool windows share -----

    protected static Button Small(string text, Action? click = null) {
        var button = new Button { Classes = { "plain" }, Content = text, MinHeight = 27, MinWidth = 0, Padding = new Thickness(9, 2, 9, 3), FontSize = 12.5, Focusable = false };
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    protected static TextBlock Label(string text, double left = 0) =>
        new() { Text = text, FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 6, 0) };

    /// <summary>A number box no longer holds the keyboard (what was typed in it is taken), nor does a line that was chosen.</summary>
    protected void LetGoOfKeys() { if (FocusManager?.GetFocusedElement() is TextBox or AdjustRow) sink.Focus(); }

    /// <summary>A number box that commits on Enter or when the keyboard leaves it, and puts its number back on Esc. After
    /// either the keys are the large view's again.</summary>
    protected TextBox NumberBox(double width, Action<string> commit, string name) {
        var box = new TextBox { Classes = { "number" }, Width = width, MinWidth = 0, MinHeight = 26, Padding = new Thickness(7, 2, 7, 2), MaxLength = 7, FontSize = 12.5 };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        string before = "";
        box.GotFocus += (_, _) => before = box.Text ?? "";
        box.LostFocus += (_, _) => { if ((box.Text ?? "") != before) commit(box.Text ?? ""); };
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { before = box.Text ?? ""; commit(before); LetGoOfKeys(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = before; LetGoOfKeys(); e.Handled = true; }
        };
        return box;
    }

    protected static double? Number(string text) {
        text = text.Trim().TrimEnd('%').Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : null;
    }
}

/// <summary>
/// The question asked before a subtitle with changes that are not saved is left (another file, or closing):
/// save and go on, drop the changes and go on, or keep editing. Enter saves, Esc stays; no other key does anything
/// while it is up. Closed any other way, it means "keep editing".
/// </summary>
public sealed class SaveAskWindow : ToolWindow {
    /// <summary>What is asked, and what its three buttons say. Without <see cref="Drop"/> it is a plain "go on or not",
    /// and Enter does not go on (it was only just pressed for the question before).</summary>
    public sealed record Words(LocalText Question, LocalText Save, LocalText? Drop, LocalText Stay) {
        /// <summary>The number the question tells.</summary>
        public int? Count { get; init; }
    }

    Action<LeaveChoice>? answer;
    public Words Asks { get; }

    public SaveAskWindow(ViewerWindow viewer, Words words, Action<LeaveChoice> answer) : base(viewer) {
        this.answer = answer;
        Asks = words;
        Title = ViewerTexts.SubtitleExplorer.Now;
        var text = new TextBlock { Text = TextRules.KeepWords(words.Count is { } count ? words.Question.Format(count) : words.Question.Now), TextWrapping = TextWrapping.Wrap, MaxWidth = 340, FontSize = 13.5, Margin = new Thickness(2, 2, 2, 10) };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
        Button Keyed(string said, string key, Action click) { var button = Small("", click); button.Content = KeyWords.Make(said, key); return button; }
        buttons.Children.Add(Keyed(words.Save.Now, words.Drop != null ? "Enter" : "", () => Give(LeaveChoice.Save)));
        if (words.Drop != null) buttons.Children.Add(Small(words.Drop.Now, () => Give(LeaveChoice.Discard)));
        buttons.Children.Add(Keyed(words.Stay.Now, words.Drop != null ? "Esc" : "Enter, Esc", () => Give(LeaveChoice.Stay)));
        Inside = new StackPanel { Children = { text, buttons } };
        Closed += (_, _) => Give(LeaveChoice.Stay);
    }

    /// <summary>For the checks: answers as a click on one of the three buttons would.</summary>
    internal void AnswerForChecks(LeaveChoice choice) => Give(choice);

    /// <summary>Another thing was about to happen while the question is up: the one answer now goes to it.</summary>
    internal void Replace(Action<LeaveChoice> next) {
        var before = answer;
        answer = next;
        before?.Invoke(LeaveChoice.Stay);
    }

    void Give(LeaveChoice choice) {
        var to = answer;
        answer = null;
        if (to == null) return;
        to(choice);
        if (IsVisible) Close();
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Key == Key.Enter) Give(Asks.Drop != null ? LeaveChoice.Save : LeaveChoice.Stay);
        else if (e.Key == Key.Escape) Give(LeaveChoice.Stay);
        e.Handled = true;
    }
}

/// <summary>
/// The controls window (right-click on the video): every control with its key, to learn the keys or to use the
/// mouse alone. Made from <see cref="ControlsList"/>. A button that changes a value keeps the window open and
/// repeats while it is held, like a held key; the others close the window and do their job. It closes when it
/// is no longer in front, and with Esc.
/// </summary>
public sealed class ControlsWindow : ToolWindow {
    readonly List<(ControlRow Row, Control Name, Control Line)> rows = new();
    readonly List<(ControlButton Button, Button Control, TextBlock Text)> buttons = new();
    // Each button's own key and the one it wears now and then, as they were when it was made (a window made with other keys
    // is made again: ViewerWindow.DropSpare).
    readonly Dictionary<Button, (string Own, string Worn)> keysOf = new();
    readonly Dictionary<Button, string> labels = new();
    readonly DispatcherTimer hold = new();
    readonly Button speakerButton;
    readonly AdjustRow strength;
    readonly WrapPanel speakerRow;
    int levelShown;
    readonly TextBlock speakerName = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 230, VerticalAlignment = VerticalAlignment.Center };
    Button? held;
    Action? heldRun;
    bool leaving;
    readonly Avalonia.Controls.Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
    readonly IReadOnlyList<ControlRow> list;
    int made, at;
    // Why the video stuttered last: a line of its own at the end, only while there is something to say.
    readonly TextBlock stutterName = new() { FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 12, 0), IsVisible = false };
    readonly TextBlock stutterLine = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 2) };
    readonly StackPanel stutterBox = new() { Spacing = 4, IsVisible = false };
    bool stutterAdded;
    string stutterShown = "";

    void Add(Control? name, Control line) {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if (name != null) { Avalonia.Controls.Grid.SetRow(name, at); grid.Children.Add(name); }
        Avalonia.Controls.Grid.SetRow(line, at);
        Avalonia.Controls.Grid.SetColumn(line, 1);
        grid.Children.Add(line);
        at++;
    }

    WrapPanel? openLine;   // the row being filled
    int inRow;

    /// <summary>Puts in up to this many more buttons (row by row); true while something is still missing. (A
    /// window made ahead is filled a button at a time, so making it never holds the screen.)</summary>
    internal bool BuildSome(int count) {
        while (made < list.Count && count > 0) {
            var row = list[made];
            if (openLine == null) {
                var name = new TextBlock { Text = row.Name?.Now ?? "", FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                openLine = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), ItemSpacing = 4, LineSpacing = 4 };
                rows.Add((row, name, openLine));
                Add(name, openLine);
                inRow = 0;
            }
            for (; inRow < row.Buttons.Count && count > 0; inRow++, count--) openLine.Children.Add(Make(row.Buttons[inRow]));
            if (inRow < row.Buttons.Count) break;
            // (230 wide, or as wide as the row where the whole row is narrower: large text in half a screen.)
            if (ReferenceEquals(row.Name, ViewerTexts.RowClearVoice)) openLine.Children.Add(new AtMost { Most = 230, Child = strength });
            if (ReferenceEquals(row.Name, ViewerTexts.RowSound)) Add(null, speakerRow);
            openLine = null;
            made++;
        }
        if (made >= list.Count && !stutterAdded) {
            stutterAdded = true;
            stutterName.Text = ViewerTexts.RowStutter.Now;
            var openLagSettings = Small(ViewerTexts.LagFixControlsBtn.Now, () => {
                Close();
                Windows.OptionsWindow.Open(Viewer, "large.fourk", AppSettings.LightDrawing.Key);
            });
            openLagSettings.HorizontalAlignment = HorizontalAlignment.Left;
            stutterBox.Children.Add(stutterLine);
            stutterBox.Children.Add(openLagSettings);
            Add(stutterName, stutterBox);
        }
        if (!WasShown) Refresh(Viewer.Status);
        return made < list.Count;
    }

    protected override void BeforeShow() => BuildSome(int.MaxValue);

    // A second press where the right-click was must not send the file away: the button that does, with some room
    // around it, is never put under the pointer. Reckoned from what the parts ask for, so it is known before the
    // window has been laid out.
    protected override Rect? NotUnderPointer() {
        var button = buttons.FirstOrDefault(b => b.Button.Command == "recycle").Control;
        if (button == null || rows.Count == 0) return null;
        const double room = 24;
        double names = rows.Where(r => r.Name.IsVisible).Select(r => r.Name.DesiredSize.Width).DefaultIfEmpty(0).Max();
        // (The lines above its own.)
        double above = 0;
        foreach (var (row, name, line) in rows) {
            if (row.Buttons.Any(b => b.Command == "recycle")) break;
            if (line.IsVisible) above += Math.Max(name.DesiredSize.Height, line.DesiredSize.Height);
        }
        var size = button.DesiredSize;
        return new Rect((13 + names) * UiScale.Current - room, 0, size.Width * UiScale.Current + room * 2, (12 + above + size.Height) * UiScale.Current + room);
    }

    /// <summary>For the checks: how many controls windows this run of the program has made.</summary>
    internal static int MadeForChecks { get; private set; }

    public ControlsWindow(ViewerWindow viewer, bool all = true) : base(viewer) {
        MadeForChecks++;
        Title = ViewerTexts.Controls.Now;
        // In one line with the switch. Another strength is another sound filter, and the sound stops for a moment: it is
        // taken once the person lets go.
        var names = new NamesWithKeys(0);
        strength = new AdjustRow(names, ViewerTexts.Strength, 1, 100, v => Viewer.Engine?.SetClearVoice(v)) {
            WhenLetGo = true, SliderFrom = 110, Done = LetGoOfKeys, VerticalAlignment = VerticalAlignment.Center,
        };
        strength.Tip(ViewerTexts.StrengthTip, ViewerTexts.Strength);
        names.Write();
        speakerButton = Small("", OpenSpeakers);
        ToolTip.SetTip(speakerButton, TextRules.KeepWords(ViewerTexts.SpeakerTip.Now));
        speakerButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { speakerName, new TextBlock { Text = "▾", VerticalAlignment = VerticalAlignment.Center } } };
        speakerRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { Label(ViewerTexts.SpeakerHere.Now), speakerButton } };

        list = ControlsList.Rows(AppState.Settings);
        Inside = grid;
        if (all) BuildSome(int.MaxValue);
        hold.Tick += (_, _) => {
            hold.Interval = TimeSpan.FromMilliseconds(90);
            if (held is { IsPressed: true } && IsVisible && heldRun != null) heldRun(); else hold.Stop();
        };
        // Like a menu: it goes when something else comes forward.
        Deactivated += (_, _) => { if (!leaving && !speakersOpen) Dispatcher.UIThread.Post(() => { if (!IsActive && !speakersOpen) Close(); }, DispatcherPriority.Background); };
        Closed += (_, _) => { leaving = true; hold.Stop(); };
    }

    Button Make(ControlButton button) {
        var text = KeyWords.Make();
        var keys = AppState.Settings.ViewerKeys();
        string key = ControlsList.KeyOf(button, keys), worn = ControlsList.WornKeyOf(button, keys);
        Control content = text;
        // Room for the widest of what it can say, with each key it can have behind it: nothing moves when that changes.
        var says = button.AlsoSays.Select(w => w.Now).ToList();
        var keysCan = worn.Length > 0 ? new[] { key, ControlsList.KeysNow(key, worn, true) } : [key];
        if (says.Count > 0 || keysCan.Length > 1) {
            if (says.Count == 0) says.Add(button.Label(ViewerStatus.Empty));
            var room = new Panel();
            foreach (string words in says)
                foreach (string can in keysCan) {
                    var shadow = KeyWords.Make(words, can);
                    shadow.Opacity = 0;
                    shadow.IsHitTestVisible = false;
                    room.Children.Add(shadow);
                }
            room.Children.Add(text);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            content = room;
        }
        var control = Small("");
        control.Content = content;
        control.Tag = button.Command;
        // A button that shows no key says it in its tip (the far skips' Ctrl / Shift keys).
        string keyTip = key.Length == 0 && worn.Length == 0 && Commands.Find(button.Command) is { } command ? KeyNames.Label(keys.ChordOf(command)) : "";
        SetTip(control, button.Tip?.Now ?? "", keyTip);
        if (button.TipWhenOff) ToolTip.SetShowOnDisabled(control, true);
        if (button.Stays) {
            control.ClickMode = ClickMode.Press;
            control.Click += (_, _) => {
                Viewer.Run(button.Command, button: true);
                held = control;
                heldRun = button.Once ? null : () => Viewer.Run(button.Command, repeat: true);
                hold.Stop();
                hold.Interval = TimeSpan.FromMilliseconds(420);
                hold.Start();
            };
        } else control.Click += (_, _) => { leaving = true; Close(); Viewer.Run(button.Command); };
        buttons.Add((button, control, text));
        keysOf[control] = (key, worn);
        return control;
    }

    static void SetTip(Button control, string tip, string keyTip = "") {
        if (tip.Length > 0 || keyTip.Length > 0) ToolTip.SetTip(control, TextRules.KeepWords(tip.Length > 0 && keyTip.Length > 0 ? tip + " (" + keyTip + ")" : tip + keyTip));
        // (A tip that is there only for a while, like [Undo]'s, goes again.)
        else if (ToolTip.GetTip(control) != null) ToolTip.SetTip(control, null);
    }

    protected override void Refresh(ViewerStatus status) {
        foreach (var (row, name, line) in rows) {
            bool shown = row.Shown?.Invoke(status) ?? true;
            if (name.IsVisible != shown) { name.IsVisible = shown; line.IsVisible = shown; }
        }
        foreach (var (button, control, text) in buttons) {
            string label = button.Label(status);
            var (own, worn) = keysOf[control];
            bool newWords = !labels.TryGetValue(control, out string? was) || was != label;
            KeyWords.Write(text, label, ControlsList.KeysNow(own, worn, button.WearsNow?.Invoke(status) ?? false));
            if (newWords) {
                labels[control] = label;
                if (button.TipNow is { } tipNow) SetTip(control, tipNow(status).Now, button.KeyInTip ? own : "");
            }
            bool enabled = button.Enabled?.Invoke(status) ?? true;
            if (control.IsEnabled != enabled) control.IsEnabled = enabled;
        }
        bool sound = status.Motion && status.HasSound;
        strength.IsEnabled = sound;
        // (Only another strength than the last one told: what was just set here is not told yet.)
        if (status.ClearVoiceLevel != levelShown) strength.Show(levelShown = status.ClearVoiceLevel);
        string speaker = status.Speaker.Length == 0 ? ViewerTexts.InfoDefaultSpeaker.Now : status.Speakers.FirstOrDefault(s => s.Device == status.Speaker).Name ?? status.Speaker;
        if (speakerName.Text != speaker) speakerName.Text = speaker;
        bool stutter = status.Stutter.Length > 0;
        if (stutterBox.IsVisible != stutter) stutterName.IsVisible = stutterBox.IsVisible = stutter;
        string said = stutter ? status.Stutter + (status.StutterHelp.Length > 0 ? "\n" + status.StutterHelp : "") : "";
        if (stutter && stutterShown != said) stutterLine.Text = TextRules.KeepWords(stutterShown = said);
    }

    bool speakersOpen;

    // The speakers Windows has now (the player knows them); the choice is kept for the monitor the window is on.
    void OpenSpeakers() {
        var status = Viewer.Status;
        var list = new StackPanel { MinWidth = 220 };
        var flyout = new Flyout { Content = list, Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Choice(string device, string name) =>
            list.Children.Add(Folder.Icons.Row(name, () => { flyout.Hide(); Viewer.ChooseSpeaker(device, name); }, marked: status.Speaker == device));
        Choice("", ViewerTexts.InfoDefaultSpeaker.Now);
        foreach (var (device, name) in status.Speakers) Choice(device, name);
        speakersOpen = true;
        flyout.Closed += (_, _) => speakersOpen = false;
        flyout.ShowAt(speakerButton);
    }

    // For the checks.
    internal IReadOnlyList<(ControlButton Button, Button Control, TextBlock Text)> ButtonsForChecks => buttons;

    // What it holds is this wide, or as wide as the room where there is less.
    sealed class AtMost : Decorator {
        public double Most { get; init; }

        protected override Size MeasureOverride(Size space) {
            double width = Math.Min(Most, space.Width);
            Child?.Measure(new Size(width, space.Height));
            return new Size(width, Child?.DesiredSize.Height ?? 0);
        }

        protected override Size ArrangeOverride(Size space) {
            Child?.Arrange(new Rect(space));
            return space;
        }
    }
}
