using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The frame every GanJik window is built in: our own title bar, maximize and full screen, the size scale around
/// everything, and a place for notices. A window puts what it shows into <see cref="Body"/>.
///
///   Window
///    └ LayoutTransformControl  ("text and button size")
///       └ DockPanel
///          ├ TitleBar
///          └ Panel: Body, with the notice card over its corner
/// </summary>
public class AppWindow : Window {
    readonly LayoutTransformControl scaleRoot = new();
    readonly ScaleTransform scale = new(1, 1);
    readonly DockPanel frame = new();
    readonly Panel bodyHost = new();
    readonly Decorator bodySlot = new();
    WindowState beforeFullScreen = WindowState.Normal;
    bool fullWhenMinimized, coveredWhenMinimized;
    double baseMinWidth = 480, baseMinHeight = 360, baseWidth = 1000, baseHeight = 640;

    public TitleBar TitleBar { get; }
    public NoticeHost Notices { get; }

    public AppWindow() : this(true) { }

    // Nonmodal utility windows are independent of the window that opened them.
    public new void Show(Window near) {
        ShowInTaskbar = true;
        if (WindowStartupLocation == WindowStartupLocation.CenterOwner)
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        base.Show();
    }

    public new void Show() => base.Show();

    // Keep the catalog alive until the command accepted in the last input window has reached the file engine.
    static int inputs;
    static TaskCompletionSource? pendingInput;
    sealed class InputLifetime : IDisposable {
        public void Dispose() {
            if (--inputs > 0) return;
            pendingInput?.TrySetResult();
            pendingInput = null;
        }
    }
    internal static Task? PendingInput => pendingInput?.Task;
    internal static IDisposable KeepInputAlive() {
        ++inputs;
        pendingInput ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        return new InputLifetime();
    }

    internal Task ShowUntilClosed(Window near) {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Closed += (_, _) => completion.TrySetResult();
        Show(near);
        return completion.Task;
    }

    protected AppWindow(bool canFullScreen) {
        // Our own title bar: the window's client area reaches to the top edge, and Windows keeps giving the frame
        // its shadow, resize edges and snap behavior.
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = TitleBar.BarHeight;
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);

        TitleBar = new TitleBar(this, canFullScreen);
        Notices = new NoticeHost();
        DockPanel.SetDock(TitleBar, Dock.Top);
        frame.Children.Add(TitleBar);
        bodyHost.Children.Add(bodySlot);
        bodyHost.Children.Add(Notices);
        frame.Children.Add(bodyHost);
        scaleRoot.LayoutTransform = scale;
        scaleRoot.Child = frame;
        Content = scaleRoot;

        UiScale.Changed += ApplyScale;
        Opened += (_, _) => { if (!open.Contains(this)) open.Add(this); QueueRefit(); };
        Closed += (_, _) => { UiScale.Changed -= ApplyScale; open.Remove(this); QueueRefit(); };
        // Moved to another monitor: what "under a full-screen window" means is asked again.
        PositionChanged += (_, _) => { if (WindowState is WindowState.Maximized or WindowState.FullScreen) QueueRefit(); };
        ApplyScale();
    }

    /// <summary>What this window shows under the title bar.</summary>
    public Control? Body {
        get => bodySlot.Child;
        set => bodySlot.Child = value;
    }

    /// <summary>The sizes at 100%. They grow with "text and button size" but never past the screen's work area.</summary>
    protected void SetBaseSize(double width, double height, double minWidth, double minHeight) {
        baseWidth = width; baseHeight = height; baseMinWidth = minWidth; baseMinHeight = minHeight;
        ApplyScale();
        Width = Math.Max(MinWidth, Math.Min(baseWidth * UiScale.Current, WorkAreaSize().Width));
        Height = Math.Max(MinHeight, Math.Min(baseHeight * UiScale.Current, WorkAreaSize().Height));
    }

    Size WorkAreaSize() {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return new Size(1280, 672);
        return new Size(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling);
    }

    void ApplyScale() {
        double s = UiScale.Current;
        scale.ScaleX = s;
        scale.ScaleY = s;
        var area = WorkAreaSize();
        MinWidth = Math.Min(baseMinWidth * s, area.Width);
        MinHeight = Math.Min(baseMinHeight * s, area.Height);
        // The caption Windows knows about is as tall as the title bar looks.
        ExtendClientAreaTitleBarHeightHint = TitleBar.BarHeight * s;
    }

    // ----- maximize and full screen -----

    // While one of our windows is full screen, Windows keeps the taskbar out of the way. A window maximized then would
    // sit on the work area only, and the strip where the taskbar was would show the bottom row of the full-screen window
    // behind it, making the maximized window look cut off. So while a full-screen window of ours is on a monitor, our
    // maximized windows on that monitor cover the whole monitor, and when full screen ends they sit on the work area
    // again and the taskbar is back. Windows keeps a maximized window on the work area whatever it is told (tried:
    // placing it by hand changes nothing), so "covering" is done with the toolkit's own full-screen placement while the
    // window goes on looking and behaving maximized: its title bar stays, its button says "restore", F11 still means full
    // screen proper.
    bool covering;
    static readonly List<AppWindow> open = new();   // screen thread only
    /// <summary>The program's windows that are up now.</summary>
    internal static IReadOnlyList<AppWindow> Up => open;
    static bool refitQueued;

    /// <summary>Full screen proper (F11 or the button): not the stand-in a maximized window uses to cover a monitor.</summary>
    public bool IsFullScreen => WindowState == WindowState.FullScreen && !covering;

    /// <summary>Maximized, as the person sees it: on the work area, or over the whole monitor while a full-screen
    /// window of ours is on it.</summary>
    public bool IsMaximized => WindowState == WindowState.Maximized || CoversMonitor;

    /// <summary>Maximized, or in full screen and maximized before that: how it is when it comes back as a window.</summary>
    public bool IsMaximizedAsWindow => IsFullScreen ? beforeFullScreen == WindowState.Maximized : IsMaximized;

    /// <summary>True while this maximized window covers the whole monitor (see above).</summary>
    public bool CoversMonitor => covering && WindowState == WindowState.FullScreen;

    public void ToggleFullScreen() {
        if (IsFullScreen) {
            if (beforeFullScreen == WindowState.Maximized) Maximize(); else WindowState = WindowState.Normal;
            return;
        }
        beforeFullScreen = IsMaximized ? WindowState.Maximized : WindowState.Normal;
        covering = false;
        // Already placed as full screen (it was covering): only what it is changes.
        if (WindowState == WindowState.FullScreen) StateChanged(); else WindowState = WindowState.FullScreen;
    }

    /// <summary>Maximize or restore. From full screen it lands on a maximized window in one click.</summary>
    public void ToggleMaximize() {
        if (IsFullScreen) { beforeFullScreen = WindowState.Maximized; Maximize(); return; }
        if (IsMaximized) { covering = false; WindowState = WindowState.Normal; }
        else Maximize();
    }

    /// <summary>Neither maximized nor full screen any more.</summary>
    internal void BeOrdinary() {
        covering = false;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
    }

    void Maximize() {
        if (UnderFullScreen()) {
            covering = true;
            if (WindowState == WindowState.FullScreen) StateChanged(); else WindowState = WindowState.FullScreen;
        } else {
            covering = false;
            WindowState = WindowState.Maximized;
        }
    }

    // Is a full-screen window of ours (another one) on the monitor this window is on?
    bool UnderFullScreen() {
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) return false;
        var monitor = WindowTools.Screen(handle).Monitor;
        if (monitor.Right <= monitor.Left) return false;
        foreach (var other in open) {
            if (ReferenceEquals(other, this) || !other.IsFullScreen || !other.IsVisible) continue;
            nint theirs = other.TryGetPlatformHandle()?.Handle ?? 0;
            if (theirs != 0 && WindowTools.Screen(theirs).Monitor == monitor) return true;
        }
        return false;
    }

    // Looked at a moment after anything that can change it (a window maximized by Windows itself, full screen
    // begun or ended, a window opened, closed, minimized or moved to another monitor).
    static void QueueRefit() {
        if (refitQueued) return;
        refitQueued = true;
        Dispatcher.UIThread.Post(() => {
            refitQueued = false;
            foreach (var window in open.ToArray()) window.Refit();
            Rearranged?.Invoke();
        }, DispatcherPriority.Background);
    }

    // ----- which window is in front -----

    static long fronts;   // screen thread only
    static bool rearrangedQueued;

    /// <summary>When this window, or one it owns, last came to the front: of two windows that are not always on top, the one
    /// with the bigger number is in front.</summary>
    public long FrontNumber { get; private set; }

    /// <summary>Raised a moment after any of the program's windows came to the front, was shown or hidden, opened, closed,
    /// changed how it is shown or moved to another monitor while maximized or full screen: whoever asks what of a window
    /// can be seen asks again (a folder window under a full-screen video).</summary>
    public static event Action? Rearranged;

    static AppWindow() {
        // Any window, a small one owned by one of ours too: Windows brings its owners forward with it.
        IsActiveProperty.Changed.AddClassHandler<Window>((window, _) => {
            if (!window.IsActive) return;
            long now = ++fronts;
            for (var w = window; w != null; w = w.Owner as Window) if (w is AppWindow ours) ours.FrontNumber = now;
            QueueRearranged();
        });
    }

    static void QueueRearranged() {
        if (rearrangedQueued) return;
        rearrangedQueued = true;
        Dispatcher.UIThread.Post(() => { rearrangedQueued = false; Rearranged?.Invoke(); }, DispatcherPriority.Background);
    }

    void Refit() {
        if (!IsVisible) return;
        bool under = UnderFullScreen();
        if (CoversMonitor && !under) { covering = false; WindowState = WindowState.Maximized; }
        else if (WindowState == WindowState.Maximized && under) { covering = true; WindowState = WindowState.FullScreen; }
    }

    /// <summary>
    /// What the window is to the eye has changed: ordinary, maximized, covering the monitor as a maximized window, full
    /// screen proper, or minimized. The toolkit's own WindowState does not tell all of them apart: a maximized window that
    /// covers the monitor under a full-screen one is "full screen" to it, and going from that to full screen proper (or
    /// back) changes no WindowState at all. Whoever shows something by <see cref="IsFullScreen"/>, <see
    /// cref="IsMaximized"/> or <see cref="CoversMonitor"/> listens here, not to WindowState. (the large view, maximized
    /// over a full-screen folder window, went into full screen with its title bar still up and its player not told.)
    /// </summary>
    public event Action? ShownStateChanged;

    /// <summary>The same for the window itself, before anyone else hears of it.</summary>
    protected virtual void OnShownStateChanged() { }

    (WindowState State, bool Covering) shownAs = (WindowState.Normal, false);

    void StateChanged() {
        TitleBar.Update();
        FitInsideScreen();
        QueueRefit();
        var now = (WindowState, covering);
        if (now == shownAs) return;
        shownAs = now;
        OnShownStateChanged();
        ShownStateChanged?.Invoke();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) {
            // Minimized out of full screen (or while it covered the monitor under a full-screen window), it comes back as it
            // left (the old app's FullScreen: "minimize goes down at once, and brought up again it is full screen as it
            // was"). The toolkit takes such a window out of full screen on its way down (full screen, minimized, ordinary and
            // minimized again, in one go) and brings it up as an ordinary one. So it is looked at once Windows is done: up and
            // not full screen, it is put back. (A state set from inside those changes is only half taken.)
            var before = change.GetOldValue<WindowState>();
            if (WindowState == WindowState.Minimized) {
                if (before == WindowState.FullScreen) { fullWhenMinimized = true; coveredWhenMinimized = covering; }
            } else if (fullWhenMinimized) {
                Dispatcher.UIThread.Post(() => {
                    if (!fullWhenMinimized || !IsVisible || WindowState == WindowState.Minimized) return;
                    fullWhenMinimized = false;
                    if (WindowState == WindowState.FullScreen) return;
                    covering = coveredWhenMinimized;
                    WindowState = WindowState.FullScreen;
                }, DispatcherPriority.Send);
            }
            // Put into another state by Windows or by the person (restored, snapped): it covers nothing any more.
            // (Minimized keeps what it was: it comes back as it left.)
            if (WindowState is not (WindowState.FullScreen or WindowState.Minimized)) covering = false;
            StateChanged();
        } else if (change.Property == OffScreenMarginProperty) {
            FitInsideScreen();
        } else if (change.Property == IsVisibleProperty) {
            QueueRearranged();
        }
    }

    // A maximized window hangs a few pixels past each edge of the screen; what it shows keeps clear of that part,
    // so the title bar buttons and the bottom row are never cut.
    void FitInsideScreen() {
        scaleRoot.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.Handled) return;
        // F11 and Esc keep their job in every window.
        if (e.Key == Key.F11 || (e.Key == Key.Escape && IsFullScreen)) {
            ToggleFullScreen();
            e.Handled = true;
        }
    }

    // For the checks.
    internal double ScaleNow => scale.ScaleX;
    internal LayoutTransformControl ScaleRoot => scaleRoot;
}
