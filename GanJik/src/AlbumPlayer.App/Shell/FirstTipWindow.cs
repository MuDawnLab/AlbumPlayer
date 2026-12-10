using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// A lightweight contextual first-use tip popup anchored near a clicked button or bar.
/// Uses an owned borderless window with <c>ShowActivated = false</c> so it never steals keyboard focus
/// and always renders cleanly above mpv's <c>NativeControlHost</c> in the viewer window.
/// </summary>
public sealed class FirstTipWindow : Window {
    public enum Side { Below, Above, Right, Left }

    static FirstTipWindow? current;

    readonly Window owner;
    readonly FirstTip tip;
    readonly LayoutTransformControl scaleRoot = new();
    readonly ScaleTransform scale = new(1, 1);
    readonly Border card;
    readonly PixelRect anchor;
    readonly Side preferred;
    readonly long shownAt;
    readonly DispatcherTimer autoClose = new() { Interval = TimeSpan.FromSeconds(10) };
    bool leaving;

    FirstTipWindow(Window owner, FirstTip tip, PixelRect anchor, Side preferred) {
        this.owner = owner;
        this.tip = tip;
        this.anchor = anchor;
        this.preferred = preferred;
        shownAt = Environment.TickCount64;

        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = owner.Topmost;
        RequestedThemeVariant = owner.RequestedThemeVariant;
        Title = tip.Title.Now;

        var dot = new Border {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.Parse("#FF3182F6")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 6, 0),
        };
        var titleBlock = new TextBlock {
            Text = tip.Title.Now,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var closeButton = new Button {
            Classes = { "flat" },
            Content = "✕",
            FontSize = 11.5,
            MinWidth = 22, MinHeight = 22,
            Padding = new Thickness(4, 1),
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, -2, -4, 0),
        };
        ToolTip.SetTip(closeButton, FirstTipTexts.CloseTip.Now);
        Avalonia.Automation.AutomationProperties.SetName(closeButton, FirstTipTexts.CloseTip.Now);
        closeButton.Click += (_, _) => {
            AppState.Remember(FirstTipTexts.HiddenUiKey, FirstTipTexts.AddHidden(AppState.Settings, tip.Id));
            Dismiss();
        };

        var header = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Avalonia.Controls.Grid.SetColumn(dot, 0);
        Avalonia.Controls.Grid.SetColumn(titleBlock, 1);
        Avalonia.Controls.Grid.SetColumn(closeButton, 2);
        header.Children.Add(dot);
        header.Children.Add(titleBlock);
        header.Children.Add(closeButton);

        var body = new TextBlock {
            Text = TextRules.KeepWords(tip.Body.Now),
            FontSize = 12.5,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        };

        var dontShow = new Button {
            Classes = { "plain", "chosen" },
            Content = FirstTipTexts.DontShowAgain.Now,
            FontSize = 12,
            MinHeight = 26, MinWidth = 0,
            Padding = new Thickness(9, 2, 9, 3),
            Focusable = false,
        };
        dontShow.Click += (_, _) => {
            AppState.Remember(FirstTipTexts.HiddenUiKey, FirstTipTexts.AddHidden(AppState.Settings, tip.Id));
            Dismiss();
        };

        var turnOffAll = new Button {
            Classes = { "plain" },
            Content = FirstTipTexts.TurnOffAll.Now,
            FontSize = 12,
            MinHeight = 26, MinWidth = 0,
            Padding = new Thickness(9, 2, 9, 3),
            Focusable = false,
        };
        turnOffAll.Click += (_, _) => {
            AppState.Change(AppSettings.FirstTips, "0");
            Dismiss();
        };

        var actions = new WrapPanel {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 6,
            LineSpacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { dontShow, turnOffAll },
        };

        card = new Border {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            MaxWidth = 340,
            Child = new StackPanel { Children = { header, body, actions } },
        };
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Paper").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("StrongLine").ToBinding();
        autoClose.Tick += (_, _) => { autoClose.Stop(); Dismiss(); };
        card.PointerEntered += (_, _) => autoClose.Stop();
        card.PointerExited += (_, _) => { if (!leaving) { autoClose.Stop(); autoClose.Start(); } };

        scaleRoot.LayoutTransform = scale;
        scaleRoot.Child = card;
        Content = scaleRoot;
        ApplyScale();

        UiScale.Changed += ApplyScale;
        owner.AddHandler(InputElement.PointerPressedEvent, OnOwnerPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.AddHandler(InputElement.KeyDownEvent, OnOwnerKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        owner.Deactivated += OnOwnerDeactivated;
        owner.PositionChanged += OnOwnerMoved;
        owner.Closed += OnOwnerClosed;

        Deactivated += (_, _) => {
            if (leaving) return;
            Dispatcher.UIThread.Post(() => { if (!leaving && !IsActive && !owner.IsActive) Dismiss(); }, DispatcherPriority.Background);
        };
        Opened += (_, _) => {
            if (TryGetPlatformHandle()?.Handle is { } handle and not 0) WindowTools.RoundCorners(handle);
            Dispatcher.UIThread.Post(PlaceOnScreen, DispatcherPriority.Loaded);
            if (!leaving) autoClose.Start();
        };
        Closed += (_, _) => {
            leaving = true;
            autoClose.Stop();
            if (ReferenceEquals(current, this)) current = null;
            UiScale.Changed -= ApplyScale;
            owner.RemoveHandler(InputElement.PointerPressedEvent, OnOwnerPointerPressed);
            owner.RemoveHandler(InputElement.KeyDownEvent, OnOwnerKeyDown);
            owner.Deactivated -= OnOwnerDeactivated;
            owner.PositionChanged -= OnOwnerMoved;
            owner.Closed -= OnOwnerClosed;
        };
    }

    void ApplyScale() { scale.ScaleX = scale.ScaleY = UiScale.Current; }

    void OnOwnerPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (leaving) return;
        // Let the triggering click finish before treating clicks in the owner as outside-dismiss.
        if (Environment.TickCount64 - shownAt < 350) return;
        Dismiss();
    }

    void OnOwnerKeyDown(object? sender, KeyEventArgs e) {
        if (leaving) return;
        if (e.Key == Key.Escape) { Dismiss(); return; }
        if (Environment.TickCount64 - shownAt < 350) return;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        Dismiss();
    }

    void OnOwnerDeactivated(object? sender, EventArgs e) {
        if (leaving) return;
        Dispatcher.UIThread.Post(() => {
            if (leaving || IsActive || owner.IsActive) return;
            Dismiss();
        }, DispatcherPriority.Background);
    }

    void OnOwnerMoved(object? sender, PixelPointEventArgs e) => Dismiss();
    void OnOwnerClosed(object? sender, EventArgs e) => Dismiss();

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    void Dismiss() {
        if (leaving) return;
        leaving = true;
        Close();
    }

    void PlaceOnScreen() {
        if (leaving) return;
        var center = new PixelPoint(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2);
        var screen = owner.Screens.ScreenFromPoint(center) ?? owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        double scaling = screen?.Scaling ?? owner.RenderScaling;
        if (scaling <= 0) scaling = 1;
        if (screen != null) {
            double maxDipW = Math.Max(220, (screen.WorkingArea.Width / scaling - 24) / UiScale.Current);
            card.MaxWidth = Math.Min(340, maxDipW);
        }
        scaleRoot.Measure(Size.Infinity);
        var wants = scaleRoot.DesiredSize;
        var where = ComputePosition(anchor, preferred, wants, scaling, screen?.WorkingArea);
        if (TryGetPlatformHandle()?.Handle is { } handle and not 0)
            WindowTools.PlaceUnseen(handle, where.X, where.Y, (int)Math.Ceiling(wants.Width * scaling), (int)Math.Ceiling(wants.Height * scaling));
        if (Position != where) Position = where;
    }

    static PixelPoint ComputePosition(PixelRect anchor, Side preferred, Size wantsDip, double scaling, PixelRect? work) {
        int w = Math.Max(1, (int)Math.Ceiling(wantsDip.Width * scaling));
        int h = Math.Max(1, (int)Math.Ceiling(wantsDip.Height * scaling));
        int gap = Math.Max(4, (int)Math.Round(8 * scaling));
        int margin = Math.Max(4, (int)Math.Round(8 * scaling));

        (int X, int Y) ForSide(Side s) => s switch {
            Side.Above => (anchor.X + (anchor.Width - w) / 2, anchor.Y - h - gap),
            Side.Below => (anchor.X + (anchor.Width - w) / 2, anchor.Bottom + gap),
            Side.Right => (anchor.Right + gap, anchor.Y + (anchor.Height - h) / 2),
            Side.Left => (anchor.X - w - gap, anchor.Y + (anchor.Height - h) / 2),
            _ => (anchor.X, anchor.Bottom + gap),
        };

        var (x, y) = ForSide(preferred);
        if (work is { } area) {
            bool Fits(int px, int py) => px >= area.X + margin && py >= area.Y + margin && px + w <= area.Right - margin && py + h <= area.Bottom - margin;
            if (!Fits(x, y)) {
                Side flip = preferred switch {
                    Side.Above => Side.Below,
                    Side.Below => Side.Above,
                    Side.Right => Side.Left,
                    Side.Left => Side.Right,
                    _ => Side.Above,
                };
                var (fx, fy) = ForSide(flip);
                if (Fits(fx, fy)) { x = fx; y = fy; }
            }
            x = Math.Clamp(x, area.X + margin, Math.Max(area.X + margin, area.Right - w - margin));
            y = Math.Clamp(y, area.Y + margin, Math.Max(area.Y + margin, area.Bottom - h - margin));
        }
        return new PixelPoint(x, y);
    }

    /// <summary>True when first-use tips are enabled and this tip has not been dismissed.</summary>
    public static bool ShouldShow(FirstTip tip) =>
        AppState.Settings.Get(AppSettings.FirstTips) && !FirstTipTexts.IsHidden(AppState.Settings, tip.Id);

    /// <summary>Shows a first-use tip anchored to a control in <paramref name="owner"/>, if not yet dismissed.</summary>
    public static void TryShow(Window? owner, Control? anchorControl, FirstTip tip, Side preferred = Side.Below) {
        if (owner == null || anchorControl == null || !ShouldShow(tip)) return;
        if (!owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
        if (anchorControl.Bounds.Width <= 0 || anchorControl.Bounds.Height <= 0) return;
        try {
            var topLeft = anchorControl.PointToScreen(new Point(0, 0));
            var bottomRight = anchorControl.PointToScreen(new Point(anchorControl.Bounds.Width, anchorControl.Bounds.Height));
            var rect = new PixelRect(topLeft, new PixelSize(Math.Max(1, bottomRight.X - topLeft.X), Math.Max(1, bottomRight.Y - topLeft.Y)));
            TryShowAt(owner, rect, tip, preferred);
        } catch {
            // Control may not be attached to visual tree yet.
        }
    }

    /// <summary>Shows a first-use tip anchored to a screen-pixel rectangle (e.g. viewer playback bar or panel edge).</summary>
    public static void TryShowAt(Window? owner, PixelRect anchorRect, FirstTip tip, Side preferred = Side.Above) {
        if (owner == null || !ShouldShow(tip)) return;
        if (!owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
        CloseAny();
        var window = new FirstTipWindow(owner, tip, anchorRect, preferred);
        current = window;
        window.PlaceOnScreen();
        window.Show(owner);
    }

    /// <summary>Closes any currently visible first-use tip.</summary>
    public static void CloseAny() {
        var open = current;
        current = null;
        open?.Dismiss();
    }

    /// <summary>Closes the current tip if an outside click happens after the initial trigger grace period (e.g. inside mpv HWND).</summary>
    public static void CloseOnOutsideClick() {
        if (current is { leaving: false } open && Environment.TickCount64 - open.shownAt >= 350)
            open.Dismiss();
    }
}
