using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Chrome;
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
    readonly Border card = new() { Padding = new Thickness(12, 9, 12, 10) };
    readonly TitleBar? caption;
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    /// <summary>How much of the monitor's work area the window may be tall (1: all of it; the adjust panel: half).</summary>
    protected double MostOfWorkArea { get; set; } = 1;
    const double BarRoom = 16;
    // Takes the keyboard from a number box, so the keys are the large view's again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    PixelPoint askedAt;
    Anchor askedAnchor;
    bool placed;
    Size windowFrame;

    protected ToolWindow(ViewerWindow viewer) {
        Viewer = viewer;
        bool popup = this is SaveAskWindow;
        if (popup) {
            WindowDecorations = WindowDecorations.None;
            card.BorderThickness = new Thickness(1);
        } else {
            CanMaximize = false;
            ExtendClientAreaToDecorationsHint = true;
            WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);
            caption = new TitleBar(this);
            DockPanel.SetDock(caption, Dock.Top);
        }
        CanResize = false;
        ShowInTaskbar = !popup;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = popup && viewer.Topmost;
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Panel").ToBinding();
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
        scaleRoot.Child = caption == null ? card : new DockPanel { Children = { caption, card } };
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

    void ApplyScale() {
        scale.ScaleX = scale.ScaleY = UiScale.Current;
        if (caption != null) ExtendClientAreaTitleBarHeightHint = TitleBar.BarHeight * UiScale.Current;
        if (placed && IsVisible && Screens.ScreenFromWindow(this) is { } screen)
            Limit(new Size(screen.WorkingArea.Width / RenderScaling, screen.WorkingArea.Height / RenderScaling));
    }

    // These tools can be dragged by the native caption. Save a user move only after it ends,
    // never during initial placement, minimization, or when following the viewer.
    protected void AddBackCommand(Action rememberPlace) {
        var back = new Button { Classes = { "flat" }, Focusable = true, FontSize = 12 };
        Tx.Follow(back, b => b.Content = ViewerTexts.BackToMenu.Now);
        back.Click += (_, _) => {
            var place = Position;
            var pointer = back.PointToScreen(new Point(back.Bounds.Width / 2, back.Bounds.Height / 2));
            Close();
            Viewer.ShowControlsAt(place, pointer);
        };
        caption!.AddCommand(back);
        nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled) {
            const uint WM_EXITSIZEMOVE = 0x0232;
            if (message == WM_EXITSIZEMOVE && IsVisible && WindowState == WindowState.Normal) rememberPlace();
            return 0;
        }
        Win32Properties.AddWndProcHookCallback(this, OnMessage);
        Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(this, OnMessage);
    }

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
        if (this is SaveAskWindow) Show(Viewer); else Show();
    }

    // The window is as big as what it shows. If Windows has it at another size (it changed monitors while it
    // was being made), it is laid out once more, which sets its size again.
    void FitAgain() {
        if (!IsVisible || TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return;
        var real = WindowTools.ClientRect(handle);
        // A separate window has its own native title bar and borders. Their physical size
        // depends on the monitor and is not part of the content measured by Avalonia.
        if (WindowDecorations != WindowDecorations.None && Screens.ScreenFromWindow(this) is { } screen) {
            var outer = WindowTools.WindowRect(handle);
            var frame = new Size(Math.Max(0, outer.Width - real.Width) / RenderScaling, Math.Max(0, outer.Height - real.Height) / RenderScaling);
            if (frame != windowFrame) {
                windowFrame = frame;
                Limit(new Size(screen.WorkingArea.Width / RenderScaling, screen.WorkingArea.Height / RenderScaling));
            }
        }
        var wants = scaleRoot.DesiredSize;
        if (Math.Abs(real.Width - wants.Width * RenderScaling) <= 2 && Math.Abs(real.Height - wants.Height * RenderScaling) <= 2) return;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>The window is never bigger than the monitor's work area (in the toolkit's units): rows that are
    /// too long wrap, and what is too tall scrolls inside.</summary>
    internal void Limit(Size work) {
        double title = caption == null ? 0 : TitleBar.BarHeight;
        scroll.MaxHeight = Math.Max(TitleBar.BarHeight, (work.Height * MostOfWorkArea - windowFrame.Height) / UiScale.Current - 24 - title);
        card.MaxWidth = Math.Max(200, (work.Width - Math.Max(16, windowFrame.Width)) / UiScale.Current);
        if (caption != null) caption.MaxWidth = card.MaxWidth;
        WidthLimited(card.MaxWidth - card.Padding.Left - card.Padding.Right - 2 - BarRoom);
    }

    /// <summary>Told how wide what the window holds may be at most (a window that gives itself a width keeps to it).</summary>
    protected virtual void WidthLimited(double most) { }

    /// <summary>True once the window was asked to show (one made ahead and dropped never was).</summary>
    internal bool WasShown { get; private set; }

    /// <summary>Called just before the window shows: what was left for later is made now.</summary>
    protected virtual void BeforeShow() { }

    protected void PlaceAt(PixelPoint at, Anchor anchor) {
        var screen = Viewer.Screens.ScreenFromPoint(at) ?? Viewer.Screens.Primary;
        var where = Fitted(at, anchor, FrameSize ?? ClientSize, screen?.Scaling ?? 1, screen?.WorkingArea);
        if (where != Position) Position = where;
    }

    PixelPoint Fitted(PixelPoint at, Anchor anchor, Size size, double scaling, PixelRect? work) {
        int w = (int)Math.Ceiling(size.Width * scaling), h = (int)Math.Ceiling(size.Height * scaling);
        int x = anchor == Anchor.Pointer ? at.X : at.X - w / 2, y = anchor == Anchor.Pointer ? at.Y : at.Y - h - (int)(8 * scaling);
        if (work is { } area) {
            x = Math.Clamp(x, area.X + 4, Math.Max(area.X + 4, area.Right - w - 4));
            y = Math.Clamp(y, area.Y + 4, Math.Max(area.Y + 4, area.Bottom - h - 4));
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
