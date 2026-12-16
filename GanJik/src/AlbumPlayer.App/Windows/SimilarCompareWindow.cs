using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The compare window. "Nearly the same": two pictures fill the window side by side (they zoom and move together;
/// hold Space to swap them); press 1 or 2 for the one to keep, the other goes to the Recycle Bin and the next photo
/// of the group comes into its place, until one is left; then the next group. "Exactly the same": one picture and
/// the list of its copies with their folders, to choose the folder it stays in. The last choice can be taken back
/// (Ctrl+Z): the file goes to the Recycle Bin only with the next choice, the next group, or when the window closes.
/// </summary>
public sealed class SimilarCompareWindow : AppWindow {
    static readonly IBrush PillBack = new SolidColorBrush(Color.FromArgb(0xB8, 0x0B, 0x0C, 0x0E)), OverlayBack = new SolidColorBrush(Color.FromArgb(0xD9, 0x12, 0x14, 0x17)),
        White = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1)), Dim = new SolidColorBrush(Color.FromRgb(0xB6, 0xBB, 0xC2)),
        Blue = new SolidColorBrush(Color.FromRgb(0x31, 0x82, 0xF6)), Orange = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
    /// <summary>Time between the steps the window comes in (about a frame).</summary>
    const int StepMs = 20;
    /// <summary>Pictures are read no longer than this on their long side (two 48 MP photos whole would take 400 MB).</summary>
    public const int Longest = 6000;

    readonly FolderWindow owner;
    readonly Catalog catalog;
    readonly bool exact;
    SimilarGroup group;
    // Nearly the same: what is shown, who is waiting, and the one kept so far (its side).
    readonly SimilarFile?[] slots = new SimilarFile?[2];
    readonly bool[] arrived = new bool[2], ready = new bool[2];
    readonly List<SimilarFile> waiting = new(), trashed = new(), keptToo = new();
    int champion, picks, total, videos, groupsSeen, coverAnswer, bothAnswer;
    // Exactly the same: the files and the one chosen.
    List<SimilarFile> copies = new();
    SimilarFile? chosen;
    readonly HashSet<SimilarFile> seen = new();

    sealed class Pending {
        public required SimilarFile Stays;
        public SimilarFile? File, Arrived;
        public int Side, Champion;
        public bool MoveCovers, TrashCovers, Exact;
        public SimilarGroup? Group;
        public List<SimilarFile> Copies = new();
    }
    Pending? pending;
    // One after the other in the whole program (several compare windows share it), and the files on their way, so
    // another group doesn't show them meanwhile. Screen thread only.
    static Task chain = Task.CompletedTask;
    static readonly HashSet<SimilarFile> going = new(), gettingCovers = new();
    bool finished, swapped, closed, showInfo, allInfo, compact, closing, dragging;
    DateTime calmUntil;
    Point dragFrom;

    readonly Image[] images = [new() { Stretch = Stretch.Uniform }, new() { Stretch = Stretch.Uniform }];
    readonly Panel[] stages = [new Panel(), new Panel()];
    readonly Border[] panes = new Border[2];
    readonly Border[] pills = [new(), new()];
    readonly TextBlock[] pillText = [new(), new()];
    readonly Border[] coverBoxes = [new(), new()];
    readonly Matrix[] view = [Matrix.Identity];
    readonly Avalonia.Controls.Grid middle = new(), root = new(), infoGrid = new();
    readonly Border info = new(), card = new();
    readonly TextBlock title = new(), message = new();
    readonly TextBlock exactHead = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
    readonly TextBlock exactNote = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 40, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
    readonly Button[] keepButtons = new Button[2], nameButtons = new Button[2];
    readonly TextBlock[] keepText = [new(), new()], nameText = [new(), new()];
    readonly Button fitButton = Tool(), actualButton = Tool(), swapButton = Tool(), infoButton = Tool(), undoButton = Tool(), bothButton = Tool(), moreButton = Tool(), skipButton = Tool();
    readonly Button tidyButton = new() { Classes = { "plain", "chosen" }, MinHeight = 38, Padding = new Thickness(14, 4), Margin = new Thickness(8, 0, 0, 0) };
    readonly CheckBox pixels = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
    readonly StackPanel list = new() { Spacing = 8 };
    readonly ColumnDefinition listColumn = new(new GridLength(420));
    readonly Border topBand = new(), bottomBand = new();
    readonly Bitmap?[] pictures = new Bitmap?[2];
    readonly CancellationTokenSource?[] loadCts = new CancellationTokenSource?[2];

    static readonly List<SimilarCompareWindow> open = new();
    internal static IReadOnlyList<SimilarCompareWindow> OpenForChecks => open;
    internal static bool AnyOpen => open.Count > 0;

    static Button Tool() => new() { Classes = { "plain" }, MinHeight = 30, Padding = new Thickness(10, 2), Margin = new Thickness(6, 0, 0, 0), Focusable = false };

    public static SimilarCompareWindow Open(FolderWindow owner, Catalog catalog, SimilarGroup group, SimilarFile? first, SimilarFile? second) {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var window = new SimilarCompareWindow(owner, catalog, group, first, second);
        long made = System.Diagnostics.Stopwatch.GetTimestamp();
        window.Show(owner);
        Dispatcher.UIThread.Post(() => FirstTipWindow.TryShow(window, window.bottomBand, FirstTipTexts.SimilarCompare, FirstTipWindow.Side.Below), DispatcherPriority.Background);
        MadeMsForChecks = System.Diagnostics.Stopwatch.GetElapsedTime(start, made).TotalMilliseconds;
        ShowMsForChecks = System.Diagnostics.Stopwatch.GetElapsedTime(made).TotalMilliseconds;
        return window;
    }

    /// <summary>For the checks: how long the window opened last took to make, and to show (both on the screen thread).</summary>
    internal static double MadeMsForChecks, ShowMsForChecks, OpenedMsForChecks;

    internal SimilarCompareWindow(FolderWindow owner, Catalog catalog, SimilarGroup group, SimilarFile? first, SimilarFile? second) {
        using var doing = LagWatch.Doing("compare window: made");
        this.owner = owner;
        this.catalog = catalog;
        this.group = group;
        exact = group.Exact;
        Tx.Follow(this, w => w.Title = (exact ? CompareTexts.TitleExact : CompareTexts.TitleNear).Now);
        SetBaseSize(1500, 1000, 640, 440);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (owner.IsMaximized) WindowState = WindowState.Maximized;

        root.RowDefinitions = new RowDefinitions("Auto,*,Auto");
        topBand.Child = TopBar();
        bottomBand.Child = exact ? ExactBottom() : NearBottom();
        topBand[!Border.BackgroundProperty] = topBand.GetResourceObservable("Paper").ToBinding();
        bottomBand[!Border.BackgroundProperty] = bottomBand.GetResourceObservable("Paper").ToBinding();
        BuildMiddle();
        Avalonia.Controls.Grid.SetRow(middle, 1);
        Avalonia.Controls.Grid.SetRow(bottomBand, 2);
        root.Children.Add(middle);
        root.Children.Add(topBand);
        root.Children.Add(bottomBand);
        Body = root;

        // Full screen (like the large view): the pictures fill the screen and the bars float over them while the
        // mouse is near the top or the bottom edge (shown for a moment first, so it's clear where they are).
        peek.Tick += (_, _) => { peek.Stop(); peeking = false; Bars(lastPointer); };
        // (Not the toolkit's WindowState: maximized over a full-screen folder window, this window is "full screen" to it already.)
        ShownStateChanged += () => SetFull(IsFullScreen);
        AddHandler(PointerMovedEvent, (_, e) => { lastPointer = e.GetPosition(root); Bars(lastPointer); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        PointerExited += (_, _) => { lastPointer = new Point(-1, -1); Bars(lastPointer); };
        pixels.IsCheckedChanged += (_, _) => Smoothing();
        Smoothing();
        SizeChanged += (_, _) => Arrange();
        Deactivated += (_, _) => { down.Clear(); Swap(false); };
        AddHandler(KeyUpEvent, (_, e) => down.Remove(e.PhysicalKey), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        // The window comes in steps, a frame or so apart: its title bar, then the picture panes, then the buttons, then
        // the group's pictures and words. The first window of a run lays out and draws much that is new; in one go
        // that held the screen for 110 to 130 ms, in steps each part is short.
        middle.IsVisible = false;
        bottomBand.IsVisible = false;
        Opened += async (_, _) => {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            open.Add(this);
            if (owner.IsFullScreen) ToggleFullScreen();
            using (LagWatch.Doing("compare window: opened")) Arrange();
            OpenedMsForChecks = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            foreach (var part in new Control[] { middle, bottomBand }) {
                await Task.Delay(StepMs);
                if (closed) return;
                part.IsVisible = true;
            }
            await Task.Delay(StepMs);
            if (closed) return;
            using var opening = LagWatch.Doing("compare window: first group");
            Arrange();
            Start(group, first, second);
        };
        // The last choice goes to the Recycle Bin before the window really closes.
        Closing += async (_, e) => {
            if (closing || (pending == null && chain.IsCompleted)) return;
            e.Cancel = true;
            closing = true;
            IsEnabled = false;
            Hide();
            Commit();
            try { await chain; } catch (Exception problem) { ErrorLog.Quiet(problem); }
            Close();
        };
        Closed += (_, _) => {
            closed = true;
            open.Remove(this);
            Commit();   // closed with the folder window (Closing may not come then)
            for (int i = 0; i < 2; i++) {
                loadCts[i]?.Cancel(); loadCts[i]?.Dispose(); loadCts[i] = null;
                images[i].Source = null; pictures[i]?.Dispose(); pictures[i] = null;
            }
        };
        Tx.Follow(this, _ => { if (!closed) { Arrange(); Refresh(); Say(null); } });
    }

    // ----- full screen: the bars float over the pictures -----

    readonly DispatcherTimer peek = new() { Interval = TimeSpan.FromSeconds(2.5) };
    bool full, peeking;
    Point lastPointer = new(-1, -1);

    void SetFull(bool on) {
        if (full == on) return;
        full = on;
        Avalonia.Controls.Grid.SetRow(middle, on ? 0 : 1);
        Avalonia.Controls.Grid.SetRowSpan(middle, on ? 3 : 1);
        // The window's own title bar floats too, over the top band (the old app's top band had the title bar in it): it
        // takes no room, so the pictures reach the top of the screen, and it shows and hides with the band.
        TitleBar.Margin = on ? new Thickness(0, 0, 0, -TitleBar.BarHeight) : default;
        TitleBar.ZIndex = on ? 1 : 0;
        topBand.Margin = on ? new Thickness(0, TitleBar.BarHeight, 0, 0) : default;
        if (!on) TitleBar.IsVisible = true;
        peeking = on;
        peek.Stop();
        if (on) peek.Start();
        Bars(lastPointer);
    }

    void Bars(Point pointer) {
        if (group == null || !middle.IsVisible) return;   // (still coming in)
        if (!full || peeking) { topBand.IsVisible = bottomBand.IsVisible = TitleBar.IsVisible = true; return; }
        double height = root.Bounds.Height;
        bool inside = pointer.X >= 0 && pointer.Y >= 0 && pointer.Y <= height;
        double topZone = Math.Max(70, (topBand.IsVisible ? topBand.Bounds.Height : 0) + TitleBar.BarHeight), bottomZone = Math.Max(70, bottomBand.IsVisible ? bottomBand.Bounds.Height : 0);
        TitleBar.IsVisible = topBand.IsVisible = inside && pointer.Y <= topZone;
        bottomBand.IsVisible = menuOpen || inside && height - pointer.Y <= bottomZone;
    }

    // In full screen the bottom bar stays while a menu from it is open.
    bool menuOpen;
    void MenuClosed() {
        menuOpen = false;
        Bars(lastPointer);
    }

    // ----- building the window -----

    Control TopBar() {
        var bar = new DockPanel { Height = 40, Margin = new Thickness(12, 0, 12, 0), LastChildFill = true };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tools, Dock.Right);
        fitButton.Click += (_, _) => Fit();
        actualButton.Click += (_, _) => ActualSize();
        ToolTip.SetTip(fitButton, CompareTexts.FitTip.Now);
        ToolTip.SetTip(actualButton, CompareTexts.ActualTip.Now);
        tools.Children.Add(fitButton);
        tools.Children.Add(actualButton);
        if (!exact) {
            ToolTip.SetTip(swapButton, CompareTexts.SwapTip.Now);
            swapButton.AddHandler(PointerPressedEvent, (_, _) => Swap(true), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            swapButton.AddHandler(PointerReleasedEvent, (_, _) => Swap(false), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            swapButton.PointerExited += (_, _) => Swap(false);
            tools.Children.Add(swapButton);
            ToolTip.SetTip(pixels, CompareTexts.PixelsTip.Now);
            pixels.Focusable = false;
            tools.Children.Add(pixels);
            infoButton.Click += (_, _) => ToggleInfo();
            ToolTip.SetTip(infoButton, CompareTexts.InfoTip.Now);
            tools.Children.Add(infoButton);
        }
        bar.Children.Add(tools);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.FontSize = 14;
        title.FontWeight = FontWeight.SemiBold;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        message.FontSize = 12;
        message.TextTrimming = TextTrimming.CharacterEllipsis;
        message.Classes.Add("subtle");
        words.Children.Add(title);
        words.Children.Add(message);
        bar.Children.Add(words);
        return bar;
    }

    // A key cap ("1") inside a button.
    static Control Cap(string key) {
        var cap = new Border { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(6, 0, 6, 1), VerticalAlignment = VerticalAlignment.Center };
        cap[!Border.BorderBrushProperty] = cap.GetResourceObservable("StrongLine").ToBinding();
        cap.Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeight.SemiBold };
        return cap;
    }

    Control NearBottom() {
        var bar = new Avalonia.Controls.Grid { Height = 54, Margin = new Thickness(12, 6, 12, 8), ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto") };
        for (int side = 0; side < 2; side++) {
            int at = side;
            var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            keepText[side].VerticalAlignment = VerticalAlignment.Center;
            keepText[side].FontSize = 14;
            keepText[side].FontWeight = FontWeight.SemiBold;
            if (side == 0) { face.Children.Add(Cap("1")); face.Children.Add(keepText[side]); } else { face.Children.Add(keepText[side]); face.Children.Add(Cap("2")); }
            keepButtons[side] = new Button { Classes = { "plain", "chosen" }, Content = face, MinHeight = 40, Padding = new Thickness(14, 4), Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            keepButtons[side].Click += (_, _) => Choose(at);
            Avalonia.Controls.Grid.SetColumn(keepButtons[side], side == 0 ? 0 : 4);
            bar.Children.Add(keepButtons[side]);
            nameText[side].TextTrimming = TextTrimming.CharacterEllipsis;
            nameText[side].FontSize = 12.5;
            nameText[side].VerticalAlignment = VerticalAlignment.Center;
            var nameFace = new DockPanel();
            var arrow = new TextBlock { Text = " ▾", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(arrow, Dock.Right);
            nameFace.Children.Add(arrow);
            nameFace.Children.Add(nameText[side]);
            nameButtons[side] = new Button { Classes = { "flat" }, Content = nameFace, MinHeight = 32, Padding = new Thickness(8, 2), Focusable = false, Margin = new Thickness(8, 0),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = side == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            ToolTip.SetTip(nameButtons[side], CompareTexts.NameTip.Now);
            nameButtons[side].Click += (_, _) => NameMenu(at);
            Avalonia.Controls.Grid.SetColumn(nameButtons[side], side == 0 ? 1 : 3);
            bar.Children.Add(nameButtons[side]);
        }
        var center = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        undoButton.Click += (_, _) => Undo();
        bothButton.Click += (_, _) => _ = KeepBoth();
        moreButton.Click += (_, _) => MoreMenu();
        moreButton.Content = "⋯";
        moreButton.MinWidth = 34;
        ToolTip.SetTip(undoButton, CompareTexts.UndoTip.Now);
        ToolTip.SetTip(bothButton, CompareTexts.BothTip.Now);
        ToolTip.SetTip(moreButton, CompareTexts.More.Now);
        center.Children.Add(undoButton);
        center.Children.Add(bothButton);
        center.Children.Add(moreButton);
        Avalonia.Controls.Grid.SetColumn(center, 2);
        bar.Children.Add(center);
        return bar;
    }

    Control ExactBottom() {
        var bar = new DockPanel { Height = 54, Margin = new Thickness(12, 6, 12, 8), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        undoButton.Click += (_, _) => Undo();
        ToolTip.SetTip(undoButton, CompareTexts.UndoExactTip.Now);
        skipButton.Click += (_, _) => { if (pending is { Exact: true } p && p.Group == group) pending = null; NextGroup(); };
        ToolTip.SetTip(skipButton, CompareTexts.SkipTip.Now);
        tidyButton.Click += (_, _) => TidyChosen();
        right.Children.Add(undoButton);
        right.Children.Add(skipButton);
        right.Children.Add(tidyButton);
        bar.Children.Add(right);
        exactNote.Text = TextRules.KeepWords(ExactNoteText());
        bar.Children.Add(exactNote);
        return bar;
    }

    void BuildMiddle() {
        middle.ColumnDefinitions = new ColumnDefinitions { new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(new GridLength(exact ? 0 : 4)), exact ? listColumn : new ColumnDefinition(1, GridUnitType.Star) };
        for (int side = 0; side < (exact ? 1 : 2); side++) {
            int at = side;
            stages[side].Children.Add(images[side]);
            stages[side].RenderTransformOrigin = RelativePoint.TopLeft;
            var holder = new Panel();
            panes[side] = new Border { Child = stages[side], ClipToBounds = true, Cursor = new Cursor(StandardCursorType.SizeAll) };
            panes[side][!Border.BackgroundProperty] = panes[side].GetResourceObservable("TileBand").ToBinding();
            ToolTip.SetTip(panes[side], CompareTexts.PaneTip.Now);
            ToolTip.SetShowDelay(panes[side], 1500);
            holder.Children.Add(panes[side]);
            // A small label on the picture: what it is, at a glance.
            pills[side].Background = PillBack;
            pills[side].CornerRadius = new CornerRadius(6);
            pills[side].Padding = new Thickness(9, 4, 9, 5);
            pills[side].Margin = new Thickness(10);
            pills[side].HorizontalAlignment = HorizontalAlignment.Left;
            pills[side].VerticalAlignment = VerticalAlignment.Top;
            pills[side].IsHitTestVisible = false;
            pillText[side].Foreground = White;
            pillText[side].FontSize = 12.5;
            pillText[side].TextTrimming = TextTrimming.CharacterEllipsis;
            pills[side].Child = pillText[side];
            holder.Children.Add(pills[side]);
            coverBoxes[side].HorizontalAlignment = HorizontalAlignment.Left;
            coverBoxes[side].VerticalAlignment = VerticalAlignment.Top;
            coverBoxes[side].Margin = new Thickness(10, 46, 10, 10);
            holder.Children.Add(coverBoxes[side]);
            Avalonia.Controls.Grid.SetColumn(holder, side * 2);
            panes[side].PointerWheelChanged += (_, e) => Zoom(e.Delta.Y > 0 ? 1.25 : 0.8, e.GetPosition(panes[at]));
            panes[side].PointerPressed += (_, e) => {
                if (!e.GetCurrentPoint(panes[at]).Properties.IsLeftButtonPressed) return;
                if (e.ClickCount == 2) { dragging = false; Large(at); e.Handled = true; return; }
                dragging = true;
                dragFrom = e.GetPosition(panes[at]);
                e.Pointer.Capture(panes[at]);
            };
            panes[side].PointerMoved += (_, e) => {
                if (!dragging) return;
                var now = e.GetPosition(panes[at]);
                SetView(view[0] * Matrix.CreateTranslation(now.X - dragFrom.X, now.Y - dragFrom.Y));
                dragFrom = now;
            };
            panes[side].PointerReleased += (_, e) => { dragging = false; e.Pointer.Capture(null); };
            panes[side].PointerCaptureLost += (_, _) => dragging = false;
            middle.Children.Add(holder);
        }
        if (exact) {
            var side = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
            exactHead.Text = ExactQuestion();
            DockPanel.SetDock(exactHead, Dock.Top);
            side.Children.Add(exactHead);
            side.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            Avalonia.Controls.Grid.SetColumn(side, 2);
            middle.Children.Add(side);
        } else {
            // The details over the bottom of both pictures (Tab), so the pictures don't move.
            info.Background = OverlayBack;
            info.Padding = new Thickness(16, 10, 16, 12);
            info.VerticalAlignment = VerticalAlignment.Bottom;
            info.IsVisible = false;
            Avalonia.Controls.Grid.SetColumnSpan(info, 3);
            var inner = new DockPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(top, Dock.Top);
            var more = new Button { Classes = { "plain" }, Focusable = false, MinHeight = 24, Padding = new Thickness(10, 0), FontSize = 12 };
            DockPanel.SetDock(more, Dock.Right);
            more.Click += (_, _) => { allInfo = !allInfo; ShowInfo(); };
            info.Tag = more;
            top.Children.Add(more);
            top.Children.Add(new TextBlock { Text = CompareTexts.Details.Now, Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            inner.Children.Add(top);
            infoGrid.ColumnDefinitions = new ColumnDefinitions("*,24,*");
            inner.Children.Add(new ScrollViewer { Content = infoGrid, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            info.Child = inner;
            middle.Children.Add(info);
        }
        // The card in the middle when a group is done.
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.MaxWidth = 480;
        card.Margin = new Thickness(16);
        card.CornerRadius = new CornerRadius(12);
        card.Padding = new Thickness(26, 22, 26, 20);
        card.BorderThickness = new Thickness(1);
        card.IsVisible = false;
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Panel").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("StrongLine").ToBinding();
        card.BoxShadow = BoxShadows.Parse("0 4 24 0 #73000000");
        Avalonia.Controls.Grid.SetColumnSpan(card, 3);
        middle.Children.Add(card);
    }

    // Labels that fit the window: shorter when it is narrow (two windows side by side).
    void Arrange() {
        // (The room the words have: the window shrunk by "text and button size".)
        double width = (Bounds.Width > 0 ? Bounds.Width : Width) / UiScale.Current;
        compact = width > 0 && width < 1100;
        fitButton.Content = CompareTexts.Fit.Now;
        actualButton.Content = compact ? "100%" : CompareTexts.Actual.Now;
        undoButton.Content = compact ? "↩" : CompareTexts.Undo.Now;
        if (!exact) {
            swapButton.Content = compact ? "⇄" : CompareTexts.Swap.Now;
            pixels.Content = (compact ? CompareTexts.PixelsShort : CompareTexts.Pixels).Now;
            infoButton.Content = (showInfo ? compact ? CompareTexts.InfoHideShort : CompareTexts.InfoHide : compact ? CompareTexts.InfoShowShort : CompareTexts.InfoShow).Now;
            keepText[0].Text = (compact ? CompareTexts.KeepShort : CompareTexts.KeepLeft).Now;
            keepText[1].Text = (compact ? CompareTexts.KeepShort : CompareTexts.KeepRight).Now;
            bothButton.Content = (compact ? CompareTexts.BothShort : CompareTexts.Both).Now;
            info.MaxHeight = Math.Max(120, middle.Bounds.Height * 0.5);
        } else {
            skipButton.Content = (compact ? CompareTexts.SkipShort : CompareTexts.Skip).Now;
            listColumn.Width = new GridLength(Math.Max(260, Math.Min(460, width * 0.4)));
        }
        UpdateTidyButton();
        Refresh();
    }

    // ----- a group -----

    void Start(SimilarGroup next, SimilarFile? first, SimilarFile? second) {
        group = next;
        groupsSeen++;
        Swap(false);
        Fit();
        foreach (var f in group.Files) seen.Add(f);
        finished = false;
        card.IsVisible = false;
        if (exact) {
            copies = group.Files.Where(f => !going.Contains(f) && !catalog.IsGoing(f.Path)).ToList();
            chosen = null;   // nothing chosen beforehand: for each photo the person picks the folder it stays in
            slots[0] = copies.FirstOrDefault(f => f.IsPicture) ?? copies.FirstOrDefault();
            Load(0);
            FillList();
        } else {
            var photos = group.Files.Where(f => f.IsPicture && !going.Contains(f) && !catalog.IsGoing(f.Path)).ToList();
            videos = group.Files.Count(f => !f.IsPicture);
            total = photos.Count;
            picks = 0;
            champion = 0;
            trashed.Clear(); keptToo.Clear(); waiting.Clear();
            var left = group.Keep is { } keep && photos.Contains(keep) ? keep : photos.FirstOrDefault();
            SimilarFile? right;
            if (first != null && second != null && photos.Contains(first) && photos.Contains(second)) {
                left = second == group.Keep ? second : first;
                right = left == first ? second : first;
            } else right = first != null && first != left && photos.Contains(first) ? first : photos.FirstOrDefault(f => f != left);
            slots[0] = left; slots[1] = right;
            arrived[0] = arrived[1] = false;
            waiting.AddRange(photos.Where(f => f != left && f != right));
            Load(0);
            Load(1);
            if (right == null) {
                Say(null);
                ShowCard(CompareTexts.NothingToCompare.Now, CompareTexts.OnlyOne.Now, false, true);
                Refresh();
                return;
            }
        }
        Say(null);
        Refresh();
    }

    // The next group of the same kind with a file not shown yet in this window.
    SimilarGroup? NextCandidate() {
        foreach (var g in exact ? owner.VisibleExactGroups() : catalog.Similar.Near.ToList()) {
            var here = g.Files.Where(f => !going.Contains(f) && !catalog.IsGoing(f.Path) && (exact || f.IsPicture)).ToList();
            if (here.Count < 2 || here.All(seen.Contains)) continue;
            return g;
        }
        return null;
    }

    void NextGroup() {
        Commit();
        var next = NextCandidate();
        if (next == null) { ShowCard(CompareTexts.AllSeen.Now, CompareTexts.AllSeenBody.Now, false, false); return; }
        Start(next, null, null);
    }

    // ----- nearly the same: choosing -----

    async void Choose(int side) {
        try { await ChooseNow(side); } catch (Exception problem) { ErrorLog.Quiet(problem); Say(problem.Message); }
    }

    async Task ChooseNow(int side) {
        // Not while the pictures are swapped (what is seen on a side isn't that side's file) or not shown yet.
        if (exact || finished || swapped || DateTime.Now < calmUntil || !ready[0] || !ready[1]) return;
        var winner = slots[side];
        var loser = slots[1 - side];
        if (winner == null || loser == null) return;
        // Its covers move to the one that stays: their frame is kept as fractions of the picture, so it fits when the
        // shape is the same. A cut copy (another shape) or a moving one would frame differently: asked first.
        bool move = false, drop = false;
        bool covered = loser.HasCover || gettingCovers.Contains(loser) || (pending is { MoveCovers: true } p && p.Stays == loser);
        if (covered) {
            bool moving = loser.Kind == MediaKind.Animation || winner.Kind == MediaKind.Animation;
            bool fits = SimilarFiles.SameShape(loser, winner) && !moving;
            int answer = coverAnswer == 2 || (coverAnswer == 1 && fits) ? coverAnswer : await AskCovers(loser, winner, fits, moving);
            if (answer == 0) return;
            // Something may have changed while the question was open.
            if (closed || finished || swapped || slots[side] != winner || slots[1 - side] != loser) return;
            move = answer == 1;
            drop = answer == 2;
        }
        Commit();
        Swap(false);
        pending = new Pending { File = loser, Stays = winner, Side = 1 - side, Champion = champion, Group = group, MoveCovers = move, TrashCovers = drop };
        trashed.Add(loser);
        champion = side;
        picks++;
        var next = TakeNext();
        pending.Arrived = next;
        slots[1 - side] = next;
        arrived[1 - side] = next != null;
        arrived[side] = false;
        calmUntil = DateTime.Now.AddMilliseconds(250);   // a second press right away doesn't hit the new photo
        Load(1 - side);
        Say(CompareTexts.Going.Format(loser.Name, move ? CompareTexts.GoingMove.Now : drop ? CompareTexts.GoingWithCovers.Now : ""));
        if (next == null) Finish();
        Refresh();
    }

    async Task<int> AskCovers(SimilarFile loser, SimilarFile winner, bool fits, bool moving) {
        int count = Math.Max(1, catalog.RecordsOf(loser).Covers);
        var (answer, remember) = await ChoiceWindow.Ask(this, CompareTexts.TitleNear, CompareTexts.CoversQuestion.Format(loser.Name, count), CompareTexts.CoversQuestionBody.Now, [
            (1, CompareTexts.MoveCovers.Now, fits ? CompareTexts.MoveFits.Format(winner.Name) : (moving ? CompareTexts.MoveMoving : CompareTexts.MoveShape).Now, fits),
            (2, CompareTexts.CoversToBin.Now, CompareTexts.CoversToBinBody.Now, !fits),
        ], CompareTexts.SameAnswer.Now, CompareTexts.CancelAgain.Now, CompareTexts.SameAnswerTip.Now);
        if (answer != 0 && remember) coverAnswer = answer;
        return answer;
    }

    SimilarFile? TakeNext() {
        while (waiting.Count > 0) {
            var f = waiting[0];
            waiting.RemoveAt(0);
            if (!going.Contains(f) && !catalog.IsGoing(f.Path)) return f;
        }
        return null;
    }

    async Task KeepBoth() {
        if (exact || finished || swapped) return;
        int other = 1 - champion;
        if (slots[other] is not { } file || slots[champion] is not { } mine) return;
        // Whether these two show up together again (asked; can be answered once for the window).
        int answer = bothAnswer;
        if (answer == 0) {
            bool remember;
            (answer, remember) = await ChoiceWindow.Ask(this, CompareTexts.Both, CompareTexts.BothTitle.Now, CompareTexts.BothQuestion.Now, [
                (2, CompareTexts.BothNeverTitle.Now, CompareTexts.BothNeverBody.Now, true),
                (1, CompareTexts.BothOnceTitle.Now, CompareTexts.BothOnceBody.Now, false),
            ], CompareTexts.SameAnswer.Now, CompareTexts.Cancel.Now);
            if (answer != 0 && remember) bothAnswer = answer;
        }
        if (answer == 0 || closed || finished || slots[other] != file || slots[champion] != mine) return;
        Commit();
        keptToo.Add(file);
        if (answer == 2) _ = catalog.Similar.NotSame(new SimilarGroup { Files = [mine, file] }, null);
        Bring(other, (answer == 2 ? CompareTexts.BothNever : CompareTexts.BothOnce).Now);
    }

    void NotSame() {
        if (exact || finished || swapped) return;
        int other = 1 - champion;
        if (slots[other] is not { } file) return;
        Commit();
        _ = catalog.Similar.NotSame(group, file);
        keptToo.Add(file);
        Bring(other, CompareTexts.NotGrouped.Format(file.Name));
    }

    // The next waiting photo comes to this side (or the group is done).
    void Bring(int side, string said) {
        Swap(false);
        var next = TakeNext();
        calmUntil = DateTime.Now.AddMilliseconds(250);
        // When nothing is waiting, the photo kept too stays in sight (it isn't gone; an empty side looked like it was).
        if (next != null) { slots[side] = next; arrived[side] = true; Load(side); } else arrived[side] = false;
        Say(said);
        if (next == null) Finish();
        Refresh();
    }

    void Finish() {
        finished = true;
        var kept = new List<SimilarFile>();
        if (slots[champion] is { } champ) kept.Add(champ);
        foreach (var f in keptToo) if (!kept.Contains(f)) kept.Add(f);
        string names = string.Join("\n", kept.Take(4).Select(f => "  · " + f.Name));
        if (kept.Count > 4) names += "\n  · " + CompareTexts.AndMore.Format(kept.Count - 4);
        string body = CompareTexts.Kept.Format(kept.Count) + "\n" + names + "\n" + (trashed.Count == 0 ? CompareTexts.NoneTrashed.Now : CompareTexts.Trashed.Format(trashed.Count));
        if (videos > 0) body += "\n" + CompareTexts.VideosLeft.Format(videos);
        ShowCard(CompareTexts.GroupDone.Now, body, pending != null, true);
    }

    void Undo() {
        if (pending == null) { Say(CompareTexts.NothingToUndo.Now); return; }
        var p = pending;
        pending = null;
        card.IsVisible = false;
        finished = false;
        if (p.Exact) { Say(CompareTexts.UndoneExact.Now); Refresh(); return; }
        Swap(false);
        if (slots[p.Side] is { } came && came != p.File) waiting.Insert(0, came);   // the one that came in its place waits again
        slots[p.Side] = p.File;
        arrived[p.Side] = false;
        trashed.Remove(p.File!);
        champion = p.Champion;
        picks = Math.Max(0, picks - 1);
        Load(p.Side);
        Say(CompareTexts.IsBack.Format(p.File!.Name));
        Refresh();
    }

    // The file not chosen last goes to the Recycle Bin now; one after the other, never two at once.
    void Commit() {
        if (pending == null) return;
        var p = pending;
        pending = null;
        if (p.Exact) foreach (var f in p.Copies) going.Add(f); else going.Add(p.File!);
        if (!p.Exact && p.MoveCovers) gettingCovers.Add(p.Stays);
        chain = Run(chain, p);
        Refresh();
    }

    async Task Run(Task before, Pending p) {
        try { await before; } catch (Exception problem) { ErrorLog.Quiet(problem); }
        string? problemText;
        try { problemText = p.Exact ? await owner.SimilarTidyNow(p.Stays, p.Copies) : await owner.SimilarTrashNow(p.File!, p.Stays, p.MoveCovers, p.TrashCovers); }
        catch (Exception problem) { problemText = problem.Message; }
        if (p.Exact) foreach (var f in p.Copies) going.Remove(f); else going.Remove(p.File!);
        if (!p.Exact && p.MoveCovers) gettingCovers.Remove(p.Stays);
        if (problemText == null) return;
        if (!p.Exact && p.Group == group) trashed.Remove(p.File!);
        string text = p.Exact ? CompareTexts.GroupNotTidied.Format(problemText) : CompareTexts.NotSent.Format(p.File!.Name, problemText);
        owner.SimilarTell(text, NoticeKind.Warning);   // a notice that stays, not a line the next choice replaces
        if (!closed) Say(text);
    }

    // ----- exactly the same: choosing a folder -----

    // The rows of the folder list, made once for a group; choosing another only changes how they look.
    readonly List<(SimilarFile File, Border Box, Border Number, TextBlock Digit)> rows = new();

    void FillList() {
        using var doing = LagWatch.Doing("compare window: the folder list");
        list.Children.Clear();
        rows.Clear();
        for (int i = 0; i < copies.Count; i++) {
            var file = copies[i];
            var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Cursor = new Cursor(StandardCursorType.Hand) };
            var lines = new StackPanel { Spacing = 2 };
            var head = new DockPanel();
            // Its number: pressing it keeps the photo in this folder.
            var number = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top, MinWidth = 24 };
            var digit = new TextBlock { Text = i < 9 ? (i + 1).ToString(L.Culture) : "·", FontSize = 13, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            number.Child = digit;
            DockPanel.SetDock(number, Dock.Left);
            head.Children.Add(number);
            if (file == group.Keep) {
                var star = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Background = Blue, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                star.Child = new TextBlock { Text = CompareTexts.Suggested.Now, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
                ToolTip.SetTip(star, CompareTexts.SuggestedTip.Now);
                DockPanel.SetDock(star, Dock.Right);
                head.Children.Add(star);
            }
            head.Children.Add(new TextBlock { Text = file.Folder, FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            lines.Children.Add(head);
            // Which drive: a drive letter alone changes from one plugging in to the next.
            if (DriveOf(file) is { Length: > 0 } drive)
                lines.Children.Add(new TextBlock { Text = SimilarTexts.CardDrive.Format(drive), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(34, 1, 0, 0) });
            lines.Children.Add(new TextBlock { Text = file.Name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(34, 1, 0, 0) });
            string dates = FileTexts.Bytes(file.Size) + " · " + SimilarTexts.ModifiedOn.Format(SimilarInfo.Minute(file.Modified));
            if (file.Created > DateTime.MinValue) dates += " · " + CompareTexts.CameHere.Format(SimilarInfo.Day(file.Created));
            lines.Children.Add(new TextBlock { Text = dates, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(34, 0, 0, 0), Classes = { "subtle" } });
            if (file.HasCover) lines.Children.Add(new TextBlock { Text = CompareTexts.HasCover.Now, FontSize = 12, Foreground = Orange, FontWeight = FontWeight.SemiBold, Margin = new Thickness(34, 1, 0, 0) });
            box.Child = lines;
            box.PointerPressed += (_, e) => {
                if (finished) return;
                Pick(file);
                if (e.ClickCount == 2) TidyChosen();   // double-click: keep it here at once
            };
            list.Children.Add(box);
            rows.Add((file, box, number, digit));
        }
        ShowChosen();
    }

    void Pick(SimilarFile? file) {
        if (chosen == file) return;
        chosen = file;
        ShowChosen();
    }

    // The chosen row stands out (blue edge and number); the others are plain. Only the rows that change are touched:
    // making the whole list again for each choice held the screen 34 to 51 ms.
    void ShowChosen() {
        using var doing = LagWatch.Doing("compare window: the folder chosen");
        foreach (var (file, box, number, digit) in rows) {
            bool on = file == chosen;
            if (box.Tag is bool was && was == on) continue;
            box.Tag = on;
            box.BorderThickness = new Thickness(on ? 2 : 1);
            box[!Border.BackgroundProperty] = box.GetResourceObservable(on ? "Raised" : "Panel").ToBinding();
            if (on) { box.ClearValue(Border.BorderBrushProperty); box.BorderBrush = Blue; }
            else box[!Border.BorderBrushProperty] = box.GetResourceObservable("Line").ToBinding();
            if (on) { number.Background = Blue; number.ClearValue(Border.BorderBrushProperty); number.BorderBrush = Blue; }
            else { number.ClearValue(Border.BackgroundProperty); number[!Border.BorderBrushProperty] = number.GetResourceObservable("StrongLine").ToBinding(); }
            if (on) digit.Foreground = Brushes.White; else digit.ClearValue(TextBlock.ForegroundProperty);
        }
        UpdateTidyButton();
    }

    void UpdateTidyButton() {
        if (!exact) return;
        int rest = Math.Max(0, copies.Count - 1);
        bool sameFolder = ExactSameFolder();
        var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        face.Children.Add(new TextBlock {
            Text = chosen == null ? (sameFolder ? CompareTexts.ChooseFileFirst : CompareTexts.ChooseFolderFirst).Now
                : (compact ? (sameFolder ? CompareTexts.KeepFileShort : CompareTexts.KeepHereShort) : (sameFolder ? CompareTexts.KeepFile : CompareTexts.KeepHere)).Format(rest),
            FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
        });
        face.Children.Add(Cap("Enter"));
        tidyButton.Content = face;
        tidyButton.IsEnabled = chosen != null && rest > 0 && !finished;
    }

    void TidyChosen() {
        if (!exact || finished || chosen == null || DateTime.Now < calmUntil) return;
        var rest = copies.Where(f => f != chosen).ToList();
        if (rest.Count == 0) return;
        Commit();
        pending = new Pending { Exact = true, Group = group, Stays = chosen, Copies = rest };
        int covers = rest.Count(f => f.HasCover);
        string body = CompareTexts.Stays.Format(chosen.Name, chosen.Folder, DriveOf(chosen)) + "\n\n" + CompareTexts.CopiesLater.Format(rest.Count);
        if (covers > 0) body += "\n" + CompareTexts.CopiesCovers.Format(covers);
        calmUntil = DateTime.Now.AddMilliseconds(250);
        ShowCard(CompareTexts.Ready.Now, body, true, true);
        Refresh();
    }

    // ----- the card when a group is done -----

    void ShowCard(string heading, string body, bool canUndo, bool canGoOn) {
        finished = true;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = TextRules.KeepWords(body), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
        var buttons = new WrapPanel { Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        if (canUndo) { var u = Tool(); u.Content = CompareTexts.UndoCard.Now; u.Click += (_, _) => Undo(); buttons.Children.Add(u); }
        var close = Tool();
        close.Content = CompareTexts.Close.Now;
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        if (canGoOn) {
            bool any = NextCandidate() != null;
            var go = new Button { Classes = { "plain", "chosen" }, Content = (any ? CompareTexts.Next : CompareTexts.Finish).Now, MinHeight = 34, Margin = new Thickness(6, 0, 0, 0), FontWeight = FontWeight.SemiBold, Focusable = false };
            go.Click += (_, _) => { if (any) NextGroup(); else Close(); };
            buttons.Children.Add(go);
        }
        panel.Children.Add(buttons);
        card.Child = panel;
        card.IsVisible = true;
    }

    // ----- keys -----

    // The keys that are down now. A key that is held comes again and again, and one press chooses one photo.
    readonly HashSet<PhysicalKey> down = new();

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Handled) { base.OnKeyDown(e); return; }
        bool control = (e.KeyModifiers & KeyModifiers.Control) != 0;
        bool plain = e.KeyModifiers == KeyModifiers.None;
        bool handled = true;
        int number = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        bool repeat = e.PhysicalKey != PhysicalKey.None && !down.Add(e.PhysicalKey);
        if (repeat && (control && e.Key == Key.Z || plain && (number >= 0 || e.Key is Key.Tab or Key.Space or Key.Enter))) { e.Handled = true; return; }
        if (control && e.Key == Key.Z) Undo();
        else if (e.Key == Key.Escape) Close();
        else if (!plain) handled = false;
        else if (e.Key == Key.Tab) { if (!exact) ToggleInfo(); }
        else if (e.Key == Key.Space) {
            // On the card at the end of a group, Space goes on like Enter; otherwise it swaps while held.
            if (finished && card.IsVisible) { if (DateTime.Now >= calmUntil) GoOn(); }
            else if (!exact && !finished) Swap(true);
        } else if (number >= 0) {
            if (exact) { if (!finished && number < copies.Count && DateTime.Now >= calmUntil) { Pick(copies[number]); TidyChosen(); } }
            else if (number < 2) Choose(number);
        } else if (e.Key == Key.Enter) {
            if (DateTime.Now >= calmUntil) { if (finished && card.IsVisible) GoOn(); else if (exact) TidyChosen(); }
        } else if (e.Key is Key.Up or Key.Down && exact && !finished && copies.Count > 0) {
            int i = chosen == null ? (e.Key == Key.Down ? 0 : copies.Count - 1) : copies.IndexOf(chosen) + (e.Key == Key.Down ? 1 : -1);
            Pick(copies[Math.Clamp(i, 0, copies.Count - 1)]);
        } else handled = false;
        if (handled) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        if (e.Key == Key.Space) { Swap(false); e.Handled = true; }
        base.OnKeyUp(e);
    }

    void GoOn() { if (NextCandidate() != null) NextGroup(); else Close(); }

    // ----- what is shown -----

    bool ExactIsVideo() {
        var source = copies.Count > 0 ? copies : group.Files;
        return source.Count > 0 && source.All(f => !f.IsPicture);
    }

    bool ExactSameFolder() {
        var source = copies.Count > 0 ? copies : group.Files;
        return source.Count > 1 && source.All(f => PathText.Same(f.Folder, source[0].Folder));
    }

    string ExactQuestion() => (ExactIsVideo(), ExactSameFolder()) switch {
        (true, true) => CompareTexts.WhichFileVideo.Now,
        (true, false) => CompareTexts.WhichFolderVideo.Now,
        (false, true) => CompareTexts.WhichFile.Now,
        (false, false) => CompareTexts.WhichFolder.Now,
    };

    string ExactNoteText() => (ExactIsVideo(), ExactSameFolder()) switch {
        (true, true) => CompareTexts.ExactNoteVideoSameFolder.Now,
        (true, false) => CompareTexts.ExactNoteVideo.Now,
        (false, true) => CompareTexts.ExactNoteSameFolder.Now,
        (false, false) => CompareTexts.ExactNote.Now,
    };

    void Say(string? text) {
        message.Text = text ?? (exact ? ExactQuestion() + " " + CompareTexts.SayExactTail.Now : CompareTexts.SayNear.Now);
        ToolTip.SetTip(message, message.Text);
    }

    void Refresh() {
        if (closed) return;
        if (exact) {
            title.Text = CompareTexts.ExactTitle.Format(groupsSeen, copies.Count);
            exactHead.Text = ExactQuestion();
            exactNote.Text = TextRules.KeepWords(ExactNoteText());
            undoButton.IsEnabled = pending != null;
            UpdateTidyButton();
            ShowPills();
            return;
        }
        int rounds = Math.Max(1, total - 1);
        int round = Math.Min(rounds, picks + keptToo.Count + (finished ? 0 : 1));
        title.Text = compact
            ? finished ? CompareTexts.ShortTitleDone.Format(groupsSeen) : CompareTexts.ShortTitle.Format(groupsSeen, round, rounds)
            : finished ? CompareTexts.NearTitleDone.Format(groupsSeen) : CompareTexts.NearTitle.Format(groupsSeen, total, round, rounds);
        undoButton.IsEnabled = pending != null;
        bool pair = slots[0] != null && slots[1] != null && !finished;
        keepButtons[0].IsEnabled = keepButtons[1].IsEnabled = bothButton.IsEnabled = pair;
        double width = (Bounds.Width > 0 ? Bounds.Width : 1200) / UiScale.Current;
        for (int side = 0; side < 2; side++) {
            var f = slots[side];
            nameText[side].Text = f == null ? "" : f.Name + "  ·  " + SimilarInfo.Where(DriveOf(f), f.Folder);
            nameButtons[side].IsVisible = f != null;
            nameButtons[side].MaxWidth = Math.Max(120, (width - (compact ? 300 : 520)) / 2);
        }
        ShowPills();
        InfoSoon();
    }

    string? Pill(int side) {
        if (slots[side] is not { } f) return null;
        var parts = new List<string>();
        if (!f.IsPicture) parts.Add(CompareTexts.PillVideo.Now);
        else if (exact) parts.Add(CompareTexts.PillSame.Now);
        else if (keptToo.Contains(f)) parts.Add(CompareTexts.PillKeptToo.Now);
        else if (picks > 0 && side == champion) parts.Add(CompareTexts.PillKept.Now);
        else if (arrived[side]) parts.Add(CompareTexts.PillNew.Now);
        if (!exact && f == group.Keep) parts.Add(CompareTexts.PillSuggested.Now);
        if (f.Width > 0) parts.Add(SimilarInfo.Resolution(f));
        if (!exact) parts.Add(FileTexts.Bytes(f.Size));
        if (!exact && f.HasCover) parts.Add(CompareTexts.PillCover.Now);
        if (ready[side] && pictures[side] == null && f.IsPicture) parts.Add(CompareTexts.PillCantOpen.Now);
        return string.Join(" · ", parts);
    }

    void ShowPills() {
        for (int side = 0; side < (exact ? 1 : 2); side++) {
            int from = swapped ? 1 - side : side;
            string? text = Pill(from);
            if (text != null && swapped) text = (side == 0 ? CompareTexts.SwappedRight : CompareTexts.SwappedLeft).Now + text;
            pillText[side].Text = text ?? "";
            pills[side].IsVisible = text != null;
            pills[side].BorderThickness = new Thickness(swapped ? 1.5 : 0);
            pills[side].BorderBrush = Blue;
        }
    }

    // A photo's covers, small and whole under its label, so whether a cover is worth keeping can be seen. A click
    // opens it big.
    async void ShowCovers(int side) {
        try { await ShowCoversNow(side); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    async Task ShowCoversNow(int side) {
        var file = slots[side];
        coverBoxes[swapped ? 1 - side : side].Child = null;
        if (file == null) return;
        var model = catalog.Model;
        var entries = new List<(CoverRecord Cover, SimilarFile Owner, int CopyIndex)>();
        if (exact) {
            for (int i = 0; i < copies.Count; i++) {
                var cfile = copies[i];
                var item = model.Volumes.TryStore(cfile.Path, out var place) ? model.ItemAt(place, cfile.CaseExact) : null;
                if (item == null) continue;
                foreach (var c in model.ShownCoversOf(item.Id)) entries.Add((c, cfile, i + 1));
            }
        } else {
            var item = model.Volumes.TryStore(file.Path, out var place) ? model.ItemAt(place, file.CaseExact) : null;
            if (item != null) foreach (var c in model.ShownCoversOf(item.Id)) entries.Add((c, file, 0));
        }
        if (entries.Count == 0) return;
        var paths = AppState.Paths;
        if (paths == null) return;
        var panel = new StackPanel();
        var head = new Border { Background = PillBack, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
        head.Child = new TextBlock { Text = (exact ? CompareTexts.CoversExact : CompareTexts.Covers).Format(entries.Count), Foreground = White, FontSize = 12 };
        panel.Children.Add(head);
        var row = new WrapPanel { MaxWidth = 6 * 70 };
        panel.Children.Add(row);
        coverBoxes[swapped ? 1 - side : side].Child = panel;
        var first = entries.Take(6).ToList();
        var files = first.Select(e => paths.CoverFile(e.Cover.Id, e.Cover.Revision)).ToArray();
        var shown = new List<Image>();
        foreach (var (entry, at) in first.Select((e, i) => (e, i))) {
            var image = new Image { Stretch = Stretch.Uniform };
            Control inner = image;
            if (exact) {
                var overlay = new Panel();
                overlay.Children.Add(image);
                var badge = new Border { Background = PillBack, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(3),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                    Child = new TextBlock { Text = entry.CopyIndex.ToString(L.Culture), Foreground = White, FontSize = 11, FontWeight = FontWeight.SemiBold } };
                overlay.Children.Add(badge);
                inner = overlay;
            }
            var frame = new Border { Width = 63, Height = 112, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1.5), BorderBrush = White, Margin = new Thickness(0, 0, 7, 7),
                Background = PillBack, Cursor = new Cursor(StandardCursorType.Hand), ClipToBounds = true, Child = inner };
            if (exact) ToolTip.SetTip(frame, entry.CopyIndex.ToString(L.Culture) + " · " + entry.Owner.Name + "\n" + entry.Owner.Folder);
            int index = at;
            frame.PointerPressed += (_, e) => {
                e.Handled = true;
                var items = files.Select((f, i) => new AlbumPlayer.Media.Mpv.ViewerItem(f, first[i].Owner.Name + " · " + (i + 1).ToString(L.Culture), MediaKind.Photo, 0)).ToList();
                FolderWindow.Opener(catalog, items, index, this);
            };
            row.Children.Add(frame);
            shown.Add(image);
        }
        if (entries.Count > 6) row.Children.Add(new Border { Background = PillBack, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "+" + (entries.Count - 6).ToString(L.Culture), Foreground = White, FontSize = 13 } });
        var read = await Task.Run(() => first.Select((e, i) => ToScreen(CoverRender.ReadPicture(files[i] = catalog.CoverPicture(e.Cover), null, 240))).ToList());
        if (closed || slots[side] != file) { foreach (var b in read) b?.Dispose(); return; }
        for (int i = 0; i < shown.Count; i++) shown[i].Source = read[i];
    }

    static Bitmap? ToScreen(SKBitmap? bitmap) {
        if (bitmap == null) return null;
        using (bitmap) return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, bitmap.GetPixels(), new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), bitmap.RowBytes);
    }

    async void Load(int side) {
        try { await LoadNow(side); } catch (Exception problem) { ErrorLog.Quiet(problem); ready[side] = true; ShowPills(); }
    }

    async Task LoadNow(int side) {
        loadCts[side]?.Cancel();
        loadCts[side]?.Dispose();
        var cts = new CancellationTokenSource();
        loadCts[side] = cts;
        var token = cts.Token;

        ShowCovers(side);
        var file = slots[side];
        int shownAt = swapped ? 1 - side : side;
        images[shownAt].Source = null;
        pictures[side]?.Dispose();
        pictures[side] = null;
        ready[side] = false;
        if (file == null) { ready[side] = true; ShowPills(); return; }
        if (!file.IsPicture) {
            if (!exact) { ready[side] = true; ShowPills(); return; }
            Bitmap? videoPicture = null;
            try { videoPicture = await LoadExactVideoAsync(file, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            if (closed || token.IsCancellationRequested || slots[side] != file) { videoPicture?.Dispose(); return; }
            ready[side] = true;
            pictures[side] = videoPicture;
            images[swapped ? 1 - side : side].Source = videoPicture;
            ShowPills();
            return;
        }
        string? ffmpeg = catalog.FfmpegPath;
        Bitmap? picture = null;
        try { picture = await Task.Run(() => ToScreen(CoverRender.ReadPicture(file.Path, ffmpeg, Longest)), token); }
        catch (OperationCanceledException) { return; }
        catch (Exception problem) { ErrorLog.Quiet(problem); }
        if (closed || token.IsCancellationRequested || slots[side] != file) { picture?.Dispose(); return; }   // closed, or another file came meanwhile
        ready[side] = true;
        pictures[side] = picture;
        images[swapped ? 1 - side : side].Source = picture;
        ShowPills();
    }

    // 198: a video in "exactly the same files" shows what the album window shows (a user-set thumbnail first, else
    // an automatic thumbnail on C:), and if neither is there, a scene near the middle read behind.
    async Task<Bitmap?> LoadExactVideoAsync(SimilarFile file, CancellationToken token) {
        var model = catalog.Model;
        var coverCandidates = new List<CoverRecord>();
        var tileCandidates = new List<string>();
        foreach (var copy in copies) {
            if (!model.Volumes.TryStore(copy.Path, out var place)) continue;
            if (model.ItemAt(place, copy.CaseExact) is { } item) {
                foreach (var cover in model.ShownCoversOf(item.Id)) coverCandidates.Add(cover);
            }
            var disk = TileKeys.For(place, copy.Size, copy.ModifiedFt, copy.CaseExact);
            tileCandidates.Add(catalog.Paths.TileFile(TileKeys.Hex(disk)));
        }
        var fromCache = await Task.Run(() => {
            foreach (var cover in coverCandidates) {
                token.ThrowIfCancellationRequested();
                if (ToScreen(CoverRender.ReadPicture(catalog.CoverPicture(cover), null, Longest)) is { } bmp) return bmp;
            }
            foreach (string tilePath in tileCandidates) {
                token.ThrowIfCancellationRequested();
                if (System.IO.File.Exists(tilePath) && ToScreen(CoverRender.ReadPicture(tilePath, null, Longest)) is { } bmp) return bmp;
            }
            return (Bitmap?)null;
        }, token);
        if (fromCache != null || token.IsCancellationRequested) return fromCache;
        if (catalog.FfmpegPath is not { } ffmpeg) return null;
        string? ffprobe = catalog.FfprobePath;
        return await catalog.Disk.Run(file.Path, WorkRank.OnScreen, () => ReadMiddleScene(ffmpeg, ffprobe, file.Path, token), token);
    }

    static Bitmap? ReadMiddleScene(string ffmpeg, string? ffprobe, string path, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        double midMs = 0;
        if (ffprobe != null && Ffmpeg.Probe(ffprobe, path, token) is { DurationMs: > 0 } facts) midMs = facts.DurationMs * 0.5;
        token.ThrowIfCancellationRequested();
        SKBitmap? scene = Ffmpeg.SceneAt(ffmpeg, path, midMs, token);
        if (scene == null && midMs > 0 && !token.IsCancellationRequested) scene = Ffmpeg.SceneAt(ffmpeg, path, 0, token);
        if (scene == null && !token.IsCancellationRequested) scene = Ffmpeg.FirstScene(ffmpeg, path, Longest, token);
        return ToScreen(scene);
    }

    void Swap(bool on) {
        if (exact || on == swapped) return;
        swapped = on;
        (images[0].Source, images[1].Source) = (images[1].Source, images[0].Source);
        var c0 = coverBoxes[0].Child;
        var c1 = coverBoxes[1].Child;
        coverBoxes[0].Child = null;
        coverBoxes[1].Child = null;
        coverBoxes[0].Child = c1;
        coverBoxes[1].Child = c0;
        ShowPills();
    }

    void Smoothing() {
        var mode = pixels.IsChecked == true ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
        foreach (var image in images) RenderOptions.SetBitmapInterpolationMode(image, mode);
    }

    void SetView(Matrix m) {
        view[0] = m;
        foreach (var stage in stages) stage.RenderTransform = new MatrixTransform(m);
    }

    void Zoom(double factor, Point at) {
        double next = view[0].M11 * factor;
        // Past the limits only the way back works (100% of a tiny picture can be beyond them).
        if ((next < 0.2 && factor < 1) || (next > 64 && factor > 1)) return;
        SetView(view[0] * Matrix.CreateTranslation(-at.X, -at.Y) * Matrix.CreateScale(factor, factor) * Matrix.CreateTranslation(at.X, at.Y));
    }

    void Fit() => SetView(Matrix.Identity);

    // One picture pixel per screen pixel for the bigger picture, around the middle of the panes.
    void ActualSize() {
        int count = exact ? 1 : 2;
        int biggest = -1;
        for (int i = 0; i < count; i++)
            if (images[i].Source is Bitmap b && (biggest < 0 || b.PixelSize.Width > ((Bitmap)images[biggest].Source!).PixelSize.Width)) biggest = i;
        if (biggest < 0 || images[biggest].Bounds.Width <= 0) return;
        var source = (Bitmap)images[biggest].Source!;
        var file = slots[swapped ? 1 - biggest : biggest];
        // (A picture read smaller than it is counts at its real size.)
        double pixelsWide = file is { Width: > 0 } f ? Math.Max(source.PixelSize.Width, f.Width) : source.PixelSize.Width;
        double factor = pixelsWide / (RenderScaling * UiScale.Current) / images[biggest].Bounds.Width;
        var pane = panes[biggest];
        double x = pane.Bounds.Width / 2, y = pane.Bounds.Height / 2;
        SetView(Matrix.CreateTranslation(-x, -y) * Matrix.CreateScale(factor, factor) * Matrix.CreateTranslation(x, y));
    }

    void Large(int side) {
        int from = swapped ? 1 - side : side;
        var f = exact ? chosen ?? slots[0] : slots[from];
        if (f != null) owner.OpenSimilarLarge(f);
    }

    void ToggleInfo() {
        showInfo = !showInfo;
        info.IsVisible = showInfo;
        Arrange();
        ShowInfo();
    }

    // ----- menus -----

    void NameMenu(int side) {
        var entries = new List<MenuEntry>();
        if (slots[side] is { } here) {
            entries.Add(new MenuEntry(CompareTexts.OpenLarge.Now, () => owner.OpenSimilarLarge(here)));
            entries.Add(MenuEntry.Divider);
        }
        entries.Add(new MenuEntry(CompareTexts.BringHere.Now) { Enabled = false });
        var others = waiting.Where(f => !going.Contains(f)).ToList();
        if (others.Count == 0) entries.Add(new MenuEntry(CompareTexts.NoneWaiting.Now) { Enabled = false });
        foreach (var f in others) {
            var file = f;
            string res = f.Width > 0 ? " · " + SimilarInfo.Resolution(f) : "";
            entries.Add(new MenuEntry(f.Name + "  ·  " + SimilarInfo.Where(DriveOf(f), f.Folder) + res + (f == group.Keep ? "  ★" : ""), () => {
                if (finished || slots[side] is not { } before || !waiting.Contains(file)) return;
                waiting.Remove(file);
                waiting.Insert(0, before);
                if (side == champion && picks > 0) champion = 1 - side;   // the kept one waits again: the other side is the one to beat now
                slots[side] = file;
                arrived[side] = true;
                Swap(false);
                Load(side);
                Refresh();
            }));
        }
        menuOpen = true;
        MenuFrame.Show(nameButtons[side], entries, null, MenuClosed);
    }

    void MoreMenu() {
        int other = 1 - champion;
        // (What the old app said as these lines' tooltips: SimilarCompare.cs, the [...] menu.)
        var entries = new List<MenuEntry> { new(CompareTexts.Skip.Now, NextGroup) { About = CompareTexts.SkipNearTip.Now } };
        if (compact) entries.Add(new MenuEntry(CompareTexts.Both.Now, () => _ = KeepBoth()) { Enabled = !finished && slots[0] != null && slots[1] != null });
        entries.Add(new MenuEntry((other == 0 ? CompareTexts.LeftDiffers : CompareTexts.RightDiffers).Now, NotSame) { Enabled = !finished && slots[other] != null, About = CompareTexts.DiffersTip.Now });
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(CompareTexts.LargeLeft.Now, () => Large(0)) { Enabled = slots[0] != null });
        entries.Add(new MenuEntry(CompareTexts.LargeRight.Now, () => Large(1)) { Enabled = slots[1] != null });
        menuOpen = true;
        MenuFrame.Show(moreButton, entries, null, MenuClosed);
    }

    // ----- the details (Tab) -----

    // After a choice the details are made again on the next turn, so the choice itself stays a short frame.
    bool infoQueued;
    void InfoSoon() {
        if (!showInfo || infoQueued) return;
        infoQueued = true;
        Dispatcher.UIThread.Post(() => { infoQueued = false; if (!closed) ShowInfo(); }, DispatcherPriority.Background);
    }

    void ShowInfo() {
        if (exact || !showInfo) return;
        if (info.Tag is Button more) more.Content = (allInfo ? CompareTexts.FewerDetails : CompareTexts.AllDetails).Now;
        string When(SimilarFile f) => f.Taken > DateTime.MinValue ? CompareTexts.TakenShort.Format(SimilarInfo.Minute(f.Taken)) : CompareTexts.ModifiedShort.Format(SimilarInfo.Minute(f.Modified));
        var rows = new List<(string Name, Func<SimilarFile, string> Value)>();
        if (allInfo) rows.Add((CompareTexts.RowName.Now, f => f.Name));
        rows.Add((CompareTexts.RowDrive.Now, DriveOf));
        rows.Add((CompareTexts.RowFolder.Now, f => f.Folder));
        rows.Add((CompareTexts.RowResolution.Now, f => f.Width > 0 ? SimilarInfo.Resolution(f) + " (" + (f.Pixels / 1e6).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MP)" : CompareTexts.Unknown.Now));
        rows.Add((CompareTexts.RowType.Now, f => SimilarInfo.Kind(f) + " · " + FileTexts.Bytes(f.Size)));
        if (allInfo) {
            rows.Add((CompareTexts.RowTaken.Now, f => f.Taken > DateTime.MinValue ? SimilarInfo.Minute(f.Taken) : CompareTexts.NotRecorded.Now));
            rows.Add((CompareTexts.RowModified.Now, f => SimilarInfo.Minute(f.Modified)));
            rows.Add((CompareTexts.RowCame.Now, f => f.Created > DateTime.MinValue ? SimilarInfo.Minute(f.Created) : ""));
        } else rows.Add((CompareTexts.RowDate.Now, When));
        rows.Add((CompareTexts.RowCover.Now, f => (f.HasCover ? CompareTexts.Yes : CompareTexts.No).Now));
        infoGrid.Children.Clear();
        for (int side = 0; side < 2; side++) {
            var column = new StackPanel();
            Avalonia.Controls.Grid.SetColumn(column, side * 2);
            if (slots[side] is { } file) {
                var other = slots[1 - side];
                foreach (var (name, value) in rows) {
                    string mine = value(file), theirs = other == null ? mine : value(other);
                    var line = new DockPanel { Margin = new Thickness(0, 1, 0, 2) };
                    var label = new TextBlock { Text = name, FontSize = 12.5, Foreground = Dim, Width = compact ? 70 : 96, VerticalAlignment = VerticalAlignment.Top };
                    DockPanel.SetDock(label, Dock.Left);
                    line.Children.Add(label);
                    var shown = new TextBlock { Text = mine, FontSize = 12.5, Foreground = White, TextWrapping = TextWrapping.Wrap };
                    if (mine != theirs) {
                        shown.FontWeight = FontWeight.SemiBold;
                        var chip = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Top, Background = Blue,
                            Child = new TextBlock { Text = CompareTexts.Differs.Now, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White } };
                        DockPanel.SetDock(chip, Dock.Left);
                        line.Children.Add(chip);
                    }
                    line.Children.Add(shown);
                    column.Children.Add(line);
                }
                if (other != null)
                    column.Children.Add(new TextBlock { Text = CompareTexts.NextToOther.Format(SimilarInfo.Versus(file, other, false)), FontSize = 12.5, Foreground = White, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 5, 0, 0), FontWeight = FontWeight.SemiBold });
            }
            infoGrid.Children.Add(column);
        }
    }

    // The drive a file is on, named as the folder tree names it (from the drives the app knows: none is asked).
    string DriveOf(SimilarFile file) => DriveTexts.OfPath(file.Folder, catalog.Drives, catalog.Model.Volumes);

    // For the checks.
    internal SimilarFile?[] SlotsForChecks => slots;
    internal bool ReadyForChecks => ready[0] && (exact || ready[1]);
    internal void ChooseForChecks(int side) => Choose(side);
    internal Task KeepBothForChecks() { bothAnswer = 1; return KeepBoth(); }
    internal void PointerForChecks(Point at) { lastPointer = at; Bars(at); }
    internal void ToggleInfoForChecks() => ToggleInfo();
    internal void PickForChecks(int number) { if (number < copies.Count) { Pick(copies[number]); calmUntil = DateTime.MinValue; TidyChosen(); } }
    internal void NextForChecks() => GoOn();
    internal static Task ChainForChecks => chain;
    /// <summary>What is still on its way to the Recycle Bin from compare windows (the program waits for it when it ends).</summary>
    public static Task PendingWork => chain;
    internal Border CardForChecks => card;
    internal Control RootForChecks => root;
    internal Button[] KeepButtonsForChecks => keepButtons;
    internal Button TidyButtonForChecks => tidyButton;
    internal IReadOnlyList<(int Width, int Height)> PicturesForChecks => pictures.Take(exact ? 1 : 2).Select(p => p == null ? (0, 0) : (p.PixelSize.Width, p.PixelSize.Height)).ToList();
}
