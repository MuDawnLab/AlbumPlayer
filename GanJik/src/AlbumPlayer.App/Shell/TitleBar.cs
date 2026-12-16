using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The title bar every window shares: the window's title on the left; minimize, maximize, full screen and close
/// on the right. The same drawings and order as the old app.
/// The buttons never take the keyboard (like Windows' own), so shortcuts keep working after a click on them.
/// </summary>
public sealed class TitleBar : DockPanel {
    readonly Window window;
    readonly Button minimize, maximize, close;
    readonly Button? fullScreen;
    readonly TextBlock title;

    public const double BarHeight = 30;

    public TitleBar(AppWindow window, bool canFullScreen) : this((Window)window, canFullScreen) { }

    internal TitleBar(Window window, bool canFullScreen = false) {
        this.window = window;
        Height = BarHeight;
        this[!BackgroundProperty] = this.GetResourceObservable("Paper").ToBinding();
        // The empty part of the bar is the window's caption: drag to move, double-click to maximize, right-click for the system menu.
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);

        close = Add(window.Close);
        close.Classes.Add("close");
        var app = window as AppWindow;
        if (app != null && canFullScreen) fullScreen = Add(app.ToggleFullScreen);
        maximize = Add(() => app?.ToggleMaximize());
        maximize.IsVisible = app != null;
        minimize = Add(() => window.WindowState = WindowState.Minimized);

        title = new TextBlock {
            FontSize = 12.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
        };
        title[!TextBlock.TextProperty] = window[!Window.TitleProperty];
        if (AppEdition.IsPersonal) {
            var badgeText = new TextBlock { FontSize = 10.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Tx.Follow(badgeText, t => t.Text = AppEdition.PersonalBadge.Now);
            var badge = new Border {
                CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 1), Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = badgeText,
            };
            badge[!Border.BorderBrushProperty] = badge.GetResourceObservable("Accent").ToBinding();
            badgeText[!TextBlock.ForegroundProperty] = badgeText.GetResourceObservable("Accent").ToBinding();
            SetDock(badge, Dock.Left);
            Children.Add(badge);
        }
        Children.Add(title);
        DoubleTapped += (_, e) => {
            if (app?.CoversMonitor != true || e.Source is Button) return;
            app.ToggleMaximize();
            e.Handled = true;
        };
        Tx.Follow(this, _ => Update());
        if (app != null) app.SizeChanged += (_, _) => InvalidateArrange();
    }

    protected override Size ArrangeOverride(Size finalSize) {
        // An outer scale transform may round its child up before zooming the controls.
        // Dock the close button at the last whole pixel available before the transform.
        if (window is AppWindow app && app.ClientSize.Width > 0 && app.ScaleNow > 0) {
            var margin = app.ScaleRoot.Margin;
            double available = (app.ClientSize.Width - margin.Left - margin.Right) / app.ScaleNow;
            if (available > 0 && available < finalSize.Width) {
                double width = Math.Floor(available * app.RenderScaling) / app.RenderScaling;
                base.ArrangeOverride(new Size(width, finalSize.Height));
                return finalSize;
            }
        }
        return base.ArrangeOverride(finalSize);
    }

    internal void AddCommand(Button command) {
        WindowDecorationProperties.SetElementRole(command, WindowDecorationsElementRole.User);
        SetDock(command, Dock.Right);
        Children.Insert(Children.Count - 1, command);
    }

    internal Button? ResultButton { get; private set; }
    internal void ShowResult(string summary, string action, string tip, Action open) {
        ClearResult();
        var label = new TextBlock { Text = summary, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
        var link = new TextBlock { Text = "  › " + action, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        SetDock(link, Dock.Right);
        var button = new Button { Content = new DockPanel { Children = { link, label } },
            Focusable = false, MinWidth = 0, MinHeight = 0, Height = 26, Padding = new Thickness(9,0),
            VerticalAlignment = VerticalAlignment.Center, Classes = { "plain", "chosen" } };
        button.Click += (_, _) => open();
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, summary + " " + action);
        ResultButton = button;
        AddCommand(button);
        SizeChanged += FitResult;
        FitResult();
    }

    void FitResult(object? sender = null, SizeChangedEventArgs? args = null) {
        if (ResultButton != null) ResultButton.MaxWidth = Math.Max(0, Bounds.Width - 220);
    }

    internal void ClearResult() {
        if (ResultButton == null) return;
        SizeChanged -= FitResult;
        Children.Remove(ResultButton);
        ResultButton = null;
    }

    Button Add(Action action) {
        var button = new Button { Classes = { "titlebar" }, Content = new Path() };
        button.Click += (_, _) => action();
        // An element the person presses inside the caption: the click goes to it, not to "drag the window".
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        SetDock(button, Dock.Right);
        Children.Add(button);
        return button;
    }

    static void Draw(Button? button, LocalText name, string drawing, LocalText? tip = null) {
        if (button == null) return;
        // (A drawing it has already is not put in again: nothing is measured anew for it on every change of the window's state.)
        if (button.Tag as string != drawing) {
            button.Tag = drawing;
            ((Path)button.Content!).Data = Geometry.Parse(drawing);
        }
        Avalonia.Automation.AutomationProperties.SetName(button, name.Now);
        ToolTip.SetTip(button, (tip ?? name).Now);
    }

    /// <summary>
    /// The large view's bar: dark, as the bar that comes down over a video in full screen (it was the theme's own color
    /// until then). Its words and drawings are light, a button under the pointer is lighter, ✕ red (App.axaml,.darkbar);
    /// the title is a little dimmer while another window is in front. With the large view's colors light it is the bar of
    /// every other window again, in the window's own colors. Only the large view calls it.
    /// </summary>
    public void UseDark(bool dark) {
        if (!shading) {
            shading = true;
            window.Activated += (_, _) => Shade();
            window.Deactivated += (_, _) => Shade();
        }
        if (dark == this.dark) return;
        this.dark = dark;
        if (dark) {
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x15));
            Classes.Add("darkbar");
        } else {
            this[!BackgroundProperty] = this.GetResourceObservable("Paper").ToBinding();
            Classes.Remove("darkbar");
        }
        Shade();
    }

    bool dark, shading;

    void Shade() {
        if (dark) title.Foreground = new SolidColorBrush(window.IsActive ? Color.FromRgb(0xEC, 0xEE, 0xF1) : Color.FromRgb(0xA4, 0xA9, 0xB0));
        else title.ClearValue(TextBlock.ForegroundProperty);
    }

    /// <summary>The buttons' drawings and names for the window's state now.</summary>
    public void Update() {
        var app = window as AppWindow;
        bool full = app?.IsFullScreen == true, max = app?.IsMaximized == true;
        maximize.IsVisible = app?.CanMaximize == true;
        // A maximized window that covers the whole monitor (see AppWindow) is placed as full screen underneath:
        // dragging its bar would drag that whole sheet about. The bar is no caption then; a double click on it
        // still restores the window, as on any maximized window.
        WindowDecorationProperties.SetElementRole(this, app?.CoversMonitor == true ? WindowDecorationsElementRole.User : WindowDecorationsElementRole.TitleBar);
        Draw(close, Texts.Close, "M 2,2 L 11,11 M 11,2 L 2,11");
        Draw(minimize, Texts.Minimize, "M 1,8 L 12,8");
        Draw(maximize, max ? Texts.RestoreWindow : Texts.Maximize, max
            ? "M 4,4 V 1.5 H 11.5 V 9 H 9 M 1.5,4 H 9 V 11.5 H 1.5 Z"
            : "M 2,2 H 11 V 11 H 2 Z");
        Draw(fullScreen, full ? Texts.Windowed : Texts.FullScreen, full
            ? "M 1,4 H 4 V 1 M 9,1 V 4 H 12 M 1,9 H 4 V 12 M 9,12 V 9 H 12"
            : "M 1,5 V 1 H 5 M 8,1 H 12 V 5 M 12,8 V 12 H 8 M 5,12 H 1 V 8",
            Texts.ToggleFullScreen);
    }

    // For the checks.
    internal Button CloseButton => close;
    internal Button MaximizeButton => maximize;
    internal Button MinimizeButton => minimize;
    internal Button? FullScreenButton => fullScreen;
    internal TextBlock TitleText => title;
}
