using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The notice cards of a window: rounded, softly shadowed, with an icon, a bold line, an optional explanation and optional
/// buttons, in the bottom right corner. A new card comes over the ones that are up, in the same corner, and each goes by its own
/// clock, as in the old app (UpscaleToast): 2 s without a button, up to 6 s with one; the clock waits while the mouse is on the
/// card. A card with a button does not go while a passing card without one is over it: its clock waits until it can be seen.
/// A "working on it" card goes out of sight like the others and its work goes on. A card opens something only through its buttons.
/// Every card has a ✕ in its top right corner, as in the old app: it closes the card and touches nothing else (the
/// work a "working on it" card speaks of goes on).
/// While a large view is up, notices are said there as one see-through line instead (<see cref="Redirect"/>). The cards are part
/// of their window: they cover no large view and take no keys.
/// </summary>
public sealed class NoticeHost : Panel {
    static readonly Color Blue = Color.FromRgb(0x4C, 0x9A, 0xFF), Amber = Color.FromRgb(0xFF, 0xB5, 0x3D), Green = Color.FromRgb(0x3D, 0xD6, 0x8C);

    // Those that are up, the newest last (it is in front). One that is fading out is among the children only.
    readonly List<NoticeCard> cards = new();
    NoticeCard? last;
    long lastId;

    /// <summary>Set by a large view: the notice is said there instead, and no card shows. Return true when taken.</summary>
    public Func<Notice, bool>? Redirect { get; set; }

    /// <summary>The notice in front now, or null.</summary>
    public Notice? Showing { get; private set { if (ReferenceEquals(field, value)) return; field = value; ShowingChanged?.Invoke(); } }
    public event Action? ShowingChanged;

    public NoticeHost() {
        // Only the cards themselves take the mouse; the rest of the window stays clickable through this panel.
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(20, 28, 20, 28);
        // Another window came in front with the mouse still on a card: nobody is reading it any more. (A question of this
        // window may be what came in front, or what went: see Clocks.)
        EventHandler left = (_, _) => { foreach (var card in cards) card.Pointed = false; Clocks(); Dispatcher.UIThread.Post(Clocks, DispatcherPriority.Background); };
        EventHandler back = (_, _) => Clocks();
        AttachedToVisualTree += (_, _) => { window = TopLevel.GetTopLevel(this) as Window; if (window != null) { window.Deactivated += left; window.Activated += back; } };
        // A window closed with cards still up: their clocks stop with it.
        DetachedFromVisualTree += (_, _) => {
            if (window != null) { window.Deactivated -= left; window.Activated -= back; }
            foreach (var card in Children.OfType<NoticeCard>()) card.StopAll();
        };
    }

    /// <summary>Shows a notice and returns its number, for closing just that one later.</summary>
    public long Show(Notice notice) {
        IoGuard.AssertOnUi();
        long id = ++lastId;
        // Said elsewhere (in the large view's corner). The cards that are up have clocks of their own.
        if (Redirect != null && !notice.Stays && Redirect(notice)) return id;
        // Something failed: [Report it] at its end opens the box for telling the makers.
        if (notice.Report is { } report) notice = notice with { Actions = [.. notice.Actions, new NoticeAction(ReportTexts.Tell.Now, () => AlbumPlayer.App.Windows.ProblemBox.Open(window, report))] };
        // The same words again, with nothing to press: the card in front says them already, and its time begins anew.
        var front = cards.Count > 0 ? cards[^1] : null;
        if (front != null && notice.Actions.Count == 0 && front.Notice.Actions.Count == 0 && front.Notice.Title == notice.Title && front.Notice.Body == notice.Body
            && front.Notice.Kind == notice.Kind && !notice.Stays && !front.Notice.Stays) {
            front.Id = id;
            front.Stop();
            front.SecondsLeft = front.SecondsWhole;
            Clocks();
            return id;
        }
        var card = last = new NoticeCard(this, notice, id);
        // No wider card of before shows beside it.
        foreach (var under in cards) card.MinWidth = Math.Max(card.MinWidth, Math.Min(card.MaxWidth, under.Bounds.Width));
        cards.Add(card);
        Children.Add(card);
        Layouts.Renew(card);
        card.Appear();
        Showing = notice;
        Clocks();
        return id;
    }

    Window? window;
    bool asking;

    // A question of this window is up (to rename, to delete, about tags): the window under it can't be clicked, a card's
    // ✕ and button neither. The cards wait for it, and have their whole time once it is gone: nothing passes unread or
    // unpressed behind a question. (The old app's notice was a window of its own and could be pressed meanwhile:
    // UpscaleToast, owned by the window in front.)
    bool Asking() {
        if (window == null) return false;
        bool any = false;
        foreach (var owned in window.OwnedWindows) {
            if (owned is not { IsDialog: true, IsVisible: true }) continue;
            any = true;
            // (Told when it goes, whichever window is in front then.)
            if (watched.Add(owned)) owned.Closed += (_, _) => { watched.Remove(owned); Dispatcher.UIThread.Post(Clocks, DispatcherPriority.Background); };
        }
        return any;
    }
    readonly HashSet<Window> watched = new();
    // (A card's time is up: not while a question is over the window, whether or not the window told of it yet.)
    bool HeldByQuestion() {
        if (!Asking()) return false;
        Clocks();
        return true;
    }
    /// <summary>For the checks: the cards that are up.</summary>
    internal IReadOnlyList<Control> CardsForChecks => cards;

    // Each clock goes on or waits: for the mouse to leave its card, for a question of the window to go, and, when the card has a
    // button, for the passing card over it to go.
    void Clocks() {
        bool now = Asking();
        if (asking && !now) foreach (var card in cards) { card.Stop(); card.SecondsLeft = card.SecondsWhole; }
        asking = now;
        for (int i = 0; i < cards.Count; i++) {
            bool passing = false;
            for (int over = i + 1; over < cards.Count; over++) passing |= cards[over].Notice.Actions.Count == 0;
            bool waits = asking || cards[i].SecondsWhole <= 0 || cards[i].Pointed || cards[i].Notice.Actions.Count > 0 && passing;
            if (waits) cards[i].Stop(); else cards[i].GoOn();
        }
    }

    /// <summary>Closes the notice with this number if it is still up (the others are left alone).</summary>
    public void Close(long id) {
        if (cards.Find(c => c.Id == id) is not { } card) return;
        cards.Remove(card);
        card.Leave();
        Showing = cards.Count > 0 ? cards[^1].Notice : null;
        Clocks();
    }

    /// <summary>True while the notice with this number is up.</summary>
    public bool IsShowing(long id) => cards.Exists(c => c.Id == id);

    /// <summary>One card.</summary>
    sealed class NoticeCard : Border {
        readonly NoticeHost host;
        readonly DispatcherTimer closeTimer = new(), hideTimer = new() { Interval = TimeSpan.FromMilliseconds(170) };
        readonly DispatcherTimer? spinTimer;
        readonly RotateTransform spin = new();
        DateTime started;

        public Notice Notice { get; }
        public long Id { get; set; }
        public bool Pointed { get; set; }
        // How long it shows by itself (0: it waits for a button), and what is left of it.
        public double SecondsWhole { get; }
        public double SecondsLeft { get; set; }
        public WrapPanel Buttons { get; } = new() { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        public Button CloseButton { get; }
        public bool ClockRunning => closeTimer.IsEnabled;
        public bool GoingAway => hideTimer.IsEnabled;

        public NoticeCard(NoticeHost host, Notice notice, long id) {
            this.host = host;
            Notice = notice;
            Id = id;
            SecondsWhole = SecondsLeft = NoticeRules.SecondsOnScreen(notice);
            var title = new TextBlock { Text = TextRules.KeepWords(notice.Title), FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
            var body = new TextBlock {
                Text = TextRules.KeepWords(notice.Body), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), LineHeight = 20, Classes = { "subtle" },
                IsVisible = !string.IsNullOrEmpty(notice.Body),
            };
            foreach (var action in notice.Actions) {
                var button = new Button { Classes = { "plain" }, Content = action.Label };
                button.Click += (_, _) => { if (!action.Keeps) host.Close(Id); action.Run(); };
                Buttons.Children.Add(button);
            }
            Buttons.IsVisible = notice.Actions.Count > 0;
            var icon = new Decorator { Width = 22, Height = 22, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = Icon(notice.Kind) };
            var row = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, body, Buttons } });
            // (The words keep clear of the ✕.)
            row.Margin = new Thickness(18, 14, 42, 15);
            CloseButton = new Button {
                Classes = { "flat" }, Content = "✕", Width = 26, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0, 8, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.7,
            };
            Avalonia.Automation.AutomationProperties.SetName(CloseButton, Texts.Close.Now);
            CloseButton.Click += (_, _) => host.Close(Id);

            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(16);
            MaxWidth = 460;
            MinWidth = 220;
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Bottom;
            Child = new Panel { Children = { row, CloseButton } };
            Opacity = 0;
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 28, Color = Color.FromArgb(0x73, 0, 0, 0) });
            RenderTransform = TransformOperations.Parse("translateY(10px)");
            Transitions = new Transitions {
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new CubicEaseOut() },
            };
            this[!BackgroundProperty] = this.GetResourceObservable("CardBack").ToBinding();
            this[!BorderBrushProperty] = this.GetResourceObservable("CardLine").ToBinding();

            closeTimer.Tick += (_, _) => { if (!host.HeldByQuestion()) host.Close(Id); };
            hideTimer.Tick += (_, _) => Gone();
            if (notice.Kind == NoticeKind.Busy) {
                spinTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
                spinTimer.Tick += (_, _) => spin.Angle = (spin.Angle + 6.4) % 360;   // one turn in 0.9 s
            }
            // The clock waits while the mouse is on the card.
            PointerEntered += (_, _) => { Pointed = true; host.Clocks(); };
            // (The mouse leaves: its whole time begins anew, as in the old app, whose clock was started again. It went on
            // with what was left, and a card read under the mouse was gone a second after.)
            PointerExited += (_, _) => { Pointed = false; SecondsLeft = SecondsWhole; host.Clocks(); };
        }

        public void Appear() {
            spinTimer?.Start();
            Opacity = 1;
            RenderTransform = TransformOperations.Parse("translateY(0px)");
        }

        // (A clock that rang late, or that waited, has at least a moment left.)
        public void GoOn() {
            if (closeTimer.IsEnabled || SecondsWhole <= 0) return;
            SecondsLeft = Math.Max(1, SecondsLeft);
            started = DateTime.UtcNow;
            closeTimer.Interval = TimeSpan.FromSeconds(SecondsLeft);
            closeTimer.Start();
        }

        public void Stop() {
            if (!closeTimer.IsEnabled) return;
            closeTimer.Stop();
            SecondsLeft -= (DateTime.UtcNow - started).TotalSeconds;
        }

        // It fades, and then it leaves the layout, and its spinner stops turning out of sight.
        public void Leave() {
            closeTimer.Stop();
            IsHitTestVisible = false;
            Opacity = 0;
            RenderTransform = TransformOperations.Parse("translateY(10px)");
            hideTimer.Start();
        }

        public void Gone() {
            StopAll();
            IsVisible = false;
            host.Children.Remove(this);
        }

        public void StopAll() { closeTimer.Stop(); hideTimer.Stop(); spinTimer?.Stop(); }

        Control Icon(NoticeKind kind) {
            if (kind == NoticeKind.Busy) {
                var arc = new Path {
                    Data = Geometry.Parse("M 10,1.2 A 8.8,8.8 0 0 1 18.8,10"), Stroke = new SolidColorBrush(Blue), StrokeThickness = 2.4,
                    StrokeLineCap = PenLineCap.Round, RenderTransform = spin, RenderTransformOrigin = RelativePoint.Center,
                };
                return new Panel {
                    Width = 20, Height = 20, Margin = new Thickness(1),
                    Children = { new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(0x40, Blue.R, Blue.G, Blue.B)), StrokeThickness = 2.4 }, arc },
                };
            }
            Color color = kind == NoticeKind.Warning ? Amber : kind == NoticeKind.Done ? Green : Blue;
            string glyph = kind == NoticeKind.Warning ? "!" : kind == NoticeKind.Done ? "✓" : "i";
            return new Panel {
                Width = 22, Height = 22,
                Children = {
                    new Ellipse { Fill = new SolidColorBrush(color) },
                    new TextBlock {
                        Text = glyph, FontSize = kind == NoticeKind.Done ? 12 : 13, FontWeight = FontWeight.Bold, FontFamily = new FontFamily("Segoe UI"),
                        Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x19)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0),
                    },
                },
            };
        }
    }

    // For the checks: the newest card (it may have gone already).
    internal Border Card => last!;
    internal WrapPanel Buttons => last!.Buttons;
    internal Button CloseButton => last!.CloseButton;
    internal bool ClockRunning => last is { ClockRunning: true };
    /// <summary>True from the moment a card starts fading out until it is gone from the layout.</summary>
    internal bool GoingAway => last is { GoingAway: true };
    /// <summary>For the checks, where no clock runs: the fading cards are gone at once.</summary>
    internal void FinishHidingForChecks() { foreach (var card in Children.OfType<NoticeCard>().Where(c => c.GoingAway).ToList()) card.Gone(); }
    internal int CountForChecks => cards.Count;
}
