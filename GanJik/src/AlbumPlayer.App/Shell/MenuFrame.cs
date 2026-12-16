using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>One line of a right-click menu. A line with no action and no lines under it is a divider.</summary>
public sealed record MenuEntry(string Label, Action? Run = null) {
    public bool Marked { get; init; }
    public bool Enabled { get; init; } = true;
    public bool Bold { get; init; }
    public IReadOnlyList<MenuEntry>? Under { get; init; }
    /// <summary>A line most people do not need: it goes into the [더 보기] submenu at the end of our own lines.</summary>
    public bool Advanced { get; init; }
    /// <summary>What the line does, in a sentence or two. It is said beside the menu while the line is the chosen one.</summary>
    public string? About { get; init; }
    /// <summary>The same words, asked for at the moment the line is chosen, where they depend on something that is found out
    /// behind while the menu is already up (null: <see cref="About"/> as it is).</summary>
    public Func<string>? AboutNow { get; init; }
    /// <summary>What the line says and whether it can be chosen, found out behind once the menu is up (the numbers of a drive's Recycle
    /// Bin): the line shows at once as it is, and changes when the answer comes, if it comes while the menu is open and within
    /// <see cref="MenuFrame.MostWaitSeconds"/>. Null from it: the line stays as it is.</summary>
    public Func<Task<(string Label, bool Enabled)?>>? Later { get; init; }
    public static readonly MenuEntry Divider = new("");
    public bool IsDivider => Label.Length == 0;
}

/// <summary>
/// The frame of every right-click menu. Our own lines are made from what is in memory and show at once. Lines
/// that take time to get ready (File Explorer's menu, which other programs hook into and which took one to two
/// seconds when measured) are tucked into a fixed "Windows Explorer menu" submenu by default so the open menu
/// never resizes or jumps (only the submenu's own children are replaced when they arrive). When the user chooses
/// to wait first in settings, the menu waits up to three seconds and opens once with everything in place.
/// </summary>
public static class MenuFrame {
    public const double MostWaitSeconds = 3;
    static int showTicket;

    /// <summary>For the checks: the menu shown last.</summary>
    internal static ContextMenu? LastForChecks { get; private set; }
    /// <summary>For the checks: how long opening the menu shown last took (its window made and shown).</summary>
    internal static double LastOpenMsForChecks { get; private set; }
    /// <summary>For the checks: menus that are still being given lines that came late.</summary>
    internal static int FillingForChecks { get; private set; }
    /// <summary>For the checks: when the lines that came late began to go in (on the clock of the lag watch).</summary>
    internal static double LastArrivedAtForChecks { get; private set; }

    /// <summary>The lines marked <see cref="MenuEntry.Advanced"/> go, in their order, into one [더 보기] submenu at the end; with none,
    /// there is no such line.</summary>
    internal static IReadOnlyList<MenuEntry> Folded(IReadOnlyList<MenuEntry> entries) {
        if (!entries.Any(e => e.Advanced)) return entries;
        var kept = entries.Where(e => !e.Advanced).ToList();
        // (A divider left at the end, or two in a row, by what went.)
        for (int i = kept.Count - 1; i >= 0; i--)
            if (kept[i].IsDivider && kept[i].Under == null && (i == kept.Count - 1 || i == 0 || kept[i - 1].IsDivider)) kept.RemoveAt(i);
        kept.Add(new MenuEntry(MoreText.Now) { Under = entries.Where(e => e.Advanced).ToList() });
        return kept;
    }

    public static readonly LocalText MoreText = new("더 보기", "More");

    public static ContextMenu Show(Control at, IReadOnlyList<MenuEntry> entries, Func<Task<IReadOnlyList<MenuEntry>>>? more = null, Action? closed = null, MenuEntry? footer = null) {
        IoGuard.AssertOnUi();
        entries = Folded(entries);
        // A menu of the person's own: the one opened ahead is not needed any more (and must not be in its way).
        opened = true;
        EndAhead();
        int ticket = ++showTicket;
        var menu = new ContextMenu();
        Unshare(menu);
        PaleWords(menu);
        bool waitFirst = more != null && AppState.Settings.Get(AppSettings.ExplorerMenuStyle) == AppSettings.ExplorerMenuWait;
        if (waitFirst) {
            if (closed != null) menu.Closed += (_, _) => closed();
            bool settled = false;
            void Settle(IReadOnlyList<MenuEntry>? arrived) {
                if (settled) return;
                settled = true;
                if (ticket != showTicket || TopLevel.GetTopLevel(at) == null || !at.IsVisible) {
                    closed?.Invoke();
                    return;
                }
                bool marks = entries.Any(e => e.Marked) || (arrived?.Any(e => e.Marked) ?? false) || (footer?.Marked ?? false);
                foreach (var entry in entries) menu.Items.Add(Item(entry, marks));
                if (arrived is { Count: > 0 }) {
                    LastArrivedAtForChecks = LagWatch.Now;
                    menu.Items.Add(new Separator());
                    foreach (var line in arrived) menu.Items.Add(Item(line, marks));
                }
                if (footer != null) {
                    menu.Items.Add(new Separator());
                    menu.Items.Add(Item(footer, marks));
                }
                LastForChecks = menu;
                long start = Stopwatch.GetTimestamp();
                menu.Open(at);
                LastOpenMsForChecks = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Task<IReadOnlyList<MenuEntry>> asked;
            try { asked = more!(); } catch (Exception problem) { ErrorLog.Quiet(problem); asked = Task.FromResult<IReadOnlyList<MenuEntry>>([]); }
            asked.ContinueWith(task => Dispatcher.UIThread.Post(() => Settle(task.IsCompletedSuccessfully ? task.Result : null)), TaskScheduler.Default);
            DispatcherTimer.RunOnce(() => Settle(null), TimeSpan.FromSeconds(MostWaitSeconds));
            return menu;
        }
        // (When a line has a mark, every line keeps room for one, so the words of all lines begin at the same place.)
        bool mainMarks = entries.Any(e => e.Marked) || (footer?.Marked ?? false);
        foreach (var entry in entries) menu.Items.Add(Item(entry, mainMarks));
        Action? ask = null;
        if (more != null) {
            var divider = new Separator();
            var waiting = Item(new MenuEntry(FolderTexts.MoreLoading.Now) { Enabled = false });
            var submenu = new MenuItem { Header = FolderTexts.ExplorerMenuSubmenu.Now.Replace("_", "__") };
            if (mainMarks) submenu.Icon = MarkRoom();
            submenu.Items.Add(waiting);
            menu.Items.Add(divider);
            menu.Items.Add(submenu);
            bool settled = false;
            void Settle(IReadOnlyList<MenuEntry>? arrived) {
                if (settled) return;
                settled = true;
                if (!menu.IsOpen) return;
                submenu.Items.Clear();
                if (arrived == null || arrived.Count == 0) {
                    submenu.Items.Add(Item(new MenuEntry(FolderTexts.MoreEmpty.Now) { Enabled = false }));
                    return;
                }
                LastArrivedAtForChecks = LagWatch.Now;
                bool subMarks = arrived.Any(e => e.Marked);
                foreach (var line in arrived) submenu.Items.Add(Item(line, subMarks));
            }
            ask = () => {
                // (Closed already: nobody is waiting for the lines.)
                if (!menu.IsOpen) { Settle(null); return; }
                Task<IReadOnlyList<MenuEntry>> asked;
                try { asked = more(); } catch (Exception problem) { ErrorLog.Quiet(problem); asked = Task.FromResult<IReadOnlyList<MenuEntry>>([]); }
                asked.ContinueWith(task => Dispatcher.UIThread.Post(() => Settle(task.IsCompletedSuccessfully ? task.Result : null)), TaskScheduler.Default);
                DispatcherTimer.RunOnce(() => Settle(null), TimeSpan.FromSeconds(MostWaitSeconds));
            };
        }
        if (footer != null) {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(footer, mainMarks));
        }
        if (closed != null) menu.Closed += (_, _) => closed();
        LastForChecks = menu;
        long openStart = Stopwatch.GetTimestamp();
        menu.Open(at);
        LastOpenMsForChecks = Stopwatch.GetElapsedTime(openStart).TotalMilliseconds;
        // The slow lines are asked for once the menu is up and its first picture is drawn, not before: the thread
        // that builds File Explorer's menu loads other programs' add-ons into this program, and the menu's own
        // window is not made while it does. The lines come a frame later for it.
        if (ask != null) {
            bool begun = false;
            void Once() { if (begun) return; begun = true; ask(); }
            if (TopLevel.GetTopLevel(menu) is { } popup) popup.RequestAnimationFrame(_ => Dispatcher.UIThread.Post(Once, DispatcherPriority.Background));
            // (A screen that is not drawing just now must not keep the lines from being asked for.)
            DispatcherTimer.RunOnce(Once, TimeSpan.FromMilliseconds(120));
        }
        return menu;
    }

    // The toolkit's menu makes its lines share the widths of their side columns (mark, key, arrow): with that,
    // every line that goes in makes every other line measure itself again, and File Explorer's thirty lines going
    // into an open menu cost twice as much (measured at step 5, the same runs in turn: the longest stall 56 to
    // 137 ms shared, 33 to 72 ms not shared, on a busy PC; 34 against 28 to 32 ms on a quiet one). Our lines
    // need none of it: the key is written inside the line, an arrow sits at the right edge by itself, and room
    // for a mark is kept in every line when one line has a mark. What changes to the eye: a menu with an arrow
    // in it is narrower by the arrow's width.
    static void Unshare(ContextMenu menu) => menu.TemplateApplied += (_, e) => {
        if (e.NameScope.Find<Avalonia.Controls.Presenters.ItemsPresenter>("PART_ItemsPresenter") is { } lines) Avalonia.Controls.Grid.SetIsSharedSizeScope(lines, false);
    };

    static TextBlock MarkRoom() => new() { Text = "", FontSize = 12 };

    static Control Item(MenuEntry entry, bool marks = false) {
        if (entry.IsDivider) return new Separator();
        // (An underscore in a menu line marks the letter after it as its key: a file name's own underscores are doubled.)
        var item = new MenuItem { Header = entry.Label.Replace("_", "__"), IsEnabled = entry.Enabled };
        // "Cut<tab>Ctrl+X": the key is written at the right end of the line, quietly.
        int tab = entry.Label.IndexOf('\t');
        if (tab > 0) {
            var row = new DockPanel { LastChildFill = true };
            var key = new TextBlock { Text = entry.Label[(tab + 1)..], FontSize = 12, Margin = new Avalonia.Thickness(28, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Classes = { "subtle" } };
            DockPanel.SetDock(key, Dock.Right);
            row.Children.Add(key);
            row.Children.Add(new TextBlock { Text = entry.Label[..tab], MaxWidth = 260, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            item.Header = row;
        }
        else if (entry.Label.Length > 24) item.Header = new TextBlock {
            Text = entry.Label, MaxWidth = 320, TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        if (entry.Bold) item.FontWeight = Avalonia.Media.FontWeight.Bold;
        if (entry.Marked) item.Icon = new TextBlock { Text = "✓", FontSize = 12 };
        else if (marks) item.Icon = MarkRoom();
        if (entry.Under != null) foreach (var under in entry.Under) item.Items.Add(Item(under));
        else if (entry.Run != null) item.Click += (_, _) => entry.Run();
        if (!string.IsNullOrEmpty(entry.About)) Describe(item, entry.About, entry.AboutNow);
        if (entry.Later != null) Follow(item, entry.Later);
        return item;
    }

    // A line whose words come behind: asked for as the menu opens, put in when they come (one change to the open menu).
    static void Follow(MenuItem item, Func<Task<(string Label, bool Enabled)?>> later) {
        long asked = Stopwatch.GetTimestamp();
        Task<(string Label, bool Enabled)?> answer;
        try { answer = later(); } catch (Exception problem) { ErrorLog.Quiet(problem); return; }
        answer.ContinueWith(task => {
            if (!task.IsCompletedSuccessfully || task.Result is not { } now) return;
            Dispatcher.UIThread.Post(() => {
                if (item.Parent is not ContextMenu { IsOpen: true } || Stopwatch.GetElapsedTime(asked).TotalSeconds > MostWaitSeconds) return;
                item.Header = now.Label.Replace("_", "__");
                item.IsEnabled = now.Enabled;
            });
        }, TaskScheduler.Default);
    }

    // ----- what a line does, said beside the menu -----
    //
    // The words show the moment their line becomes the chosen one: under the mouse, or reached with the arrow keys (the
    // old app had them as the line's tooltip, which waits, and never comes for the keys). They stand beside the menu,
    // level with their line, on the side of the screen that has room, and as wide as that room at most: no line of the
    // menu is covered, nothing is cut at the edge of the screen, and the menu keeps its size and its place. A line that
    // opens lines of its own lets them have the place: its words go up to end where those lines begin, or to the other
    // side.
    //
    // A menu has one small window for the words, and it goes from line to line (measured: a tooltip window made anew for
    // every line kept the screen thread 14 to 56 ms a line; the one window is made once).

    const double AboutWidth = 320;    // the widest the words get, in the menu's own units (a tooltip's)
    const double AboutLeast = 150;    // with less room than this on both sides nothing is said
    const double AboutGap = 4;

    /// <summary>For the checks: the line whose words are showing, and the words.</summary>
    internal static (MenuItem Line, ToolTip Words)? AboutForChecks { get; private set; }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenu, AboutBox> Abouts = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MenuItem, Func<string>> Words = new();

    static void Describe(MenuItem item, string words, Func<string>? now = null) {
        AboutBox? box = null;
        Words.AddOrUpdate(item, () => now?.Invoke() ?? words);
        item.PropertyChanged += (_, e) => {
            try {
                if (e.Property == SelectingItemsControl.IsSelectedProperty) {
                    if (!item.IsSelected) { box?.Leave(item); return; }
                    if (item.Parent is not ContextMenu menu || !menu.IsOpen) return;
                    box = Abouts.GetValue(menu, m => new AboutBox(m));
                    box.Say(item, now?.Invoke() ?? words);
                } else if (e.Property == MenuItem.IsSubMenuOpenProperty) box?.MakeRoomSoon(item);
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        };
    }

    // A pale line (one that cannot be pressed just now) is never the chosen one under the mouse, and its words say why it
    // is pale: they show while the mouse is on it. (The mouse over a pale line is the menu's own: the line takes none of it.)
    static void PaleWords(ContextMenu menu) {
        MenuItem? on = null;
        void Over(MenuItem? item) {
            if (ReferenceEquals(item, on)) return;
            if (on != null && Abouts.TryGetValue(menu, out var was)) was.Leave(on);
            on = item;
            if (item != null && Words.TryGetValue(item, out var words) && menu.IsOpen) Abouts.GetValue(menu, m => new AboutBox(m)).Say(item, words());
        }
        menu.PointerMoved += (_, e) => {
            try {
                Over(menu.Items.OfType<MenuItem>().FirstOrDefault(item => !item.IsEnabled && item.IsVisible && Words.TryGetValue(item, out Func<string>? _)
                    && new Rect(item.Bounds.Size).Contains(e.GetPosition(item))));
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        };
        menu.PointerExited += (_, _) => Over(null);
        menu.Closed += (_, _) => on = null;
    }

    static PixelRect OnScreen(TopLevel top) {
        var at = top.PointToScreen(default);
        return new PixelRect(at.X, at.Y, (int)Math.Ceiling(top.ClientSize.Width * top.RenderScaling), (int)Math.Ceiling(top.ClientSize.Height * top.RenderScaling));
    }

    sealed class AboutBox {
        readonly ContextMenu menu;
        readonly Popup window;
        // (A tooltip's look, and nothing else of a tooltip: it is ours to show, move and hide.)
        readonly ToolTip words = new() { Opacity = 1, Transitions = null, IsHitTestVisible = false };
        MenuItem? line;

        public AboutBox(ContextMenu menu) {
            this.menu = menu;
            window = new Popup {
                Child = words, PlacementTarget = menu, Placement = PlacementMode.AnchorAndGravity, IsLightDismissEnabled = false,
                WindowManagerAddShadowHint = false, TakesFocusFromNativeControl = false,
                // (Near the bottom of the screen the words slide up; they never jump over the menu.)
                PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.SlideY,
            };
            // (So the program's look and "text and button size" reach it, as they reach the menu.)
            ((ISetLogicalParent)window).SetParent(menu);
            menu.Closed += (_, _) => Close();
        }

        public void Say(MenuItem item, string text) {
            line = item;
            moved = false;
            words.Content = TextRules.KeepWords(text);
            if (!Place(above: false, other: false)) { Close(); return; }
            if (!window.IsOpen) window.Open();
            AboutForChecks = (item, words);
        }

        // (Another line with words may be chosen in the same turn: then the window stays up and only moves.)
        public void Leave(MenuItem item) {
            if (!ReferenceEquals(line, item)) return;
            line = null;
            AboutForChecks = null;
            Dispatcher.UIThread.Post(() => { if (line == null) Close(); }, DispatcherPriority.Input);
        }

        // (An open pop-up does not follow every change of where it should stand: it is put up again. Only when a line's
        // own lines open over the words, never from line to line.)
        bool moved;
        void Again() { window.Close(); window.Open(); }

        void Close() {
            line = null;
            moved = false;
            if (AboutForChecks is { } shown && ReferenceEquals(shown.Words, words)) AboutForChecks = null;
            if (window.IsOpen) window.Close();
        }

        // Where the words go: beside the menu's own edge, level with their line; on the right when the screen has room
        // there for all their width, else on the side with more room. False: no room on that side.
        bool Place(bool above, bool other) {
            if (line is not { } item || TopLevel.GetTopLevel(menu) is not { } top || item.Bounds.Width <= 0 || item.TranslatePoint(default, menu) is not { } at) return false;
            PixelPoint from = item.PointToScreen(default), to = item.PointToScreen(new Point(item.Bounds.Width, item.Bounds.Height));
            // Screen pixels to one unit of the line: the monitor's scale and "text and button size" together.
            double pixels = (to.X - from.X) / item.Bounds.Width;
            if (pixels <= 0) return false;
            var whole = OnScreen(top);
            if ((top.Screens?.ScreenFromPoint(new PixelPoint((from.X + to.X) / 2, (from.Y + to.Y) / 2)) ?? top.Screens?.Primary)?.WorkingArea is not { } screen) return false;
            double rightRoom = (screen.Right - whole.Right) / pixels - AboutGap * 2, leftRoom = (whole.X - screen.X) / pixels - AboutGap * 2;
            bool right = rightRoom >= AboutWidth || rightRoom >= leftRoom;
            if (other) right = !right;
            double room = right ? rightRoom : leftRoom;
            if (room < AboutLeast) return false;
            words.MaxWidth = Math.Min(AboutWidth, Math.Floor(room));
            window.PlacementRect = new Rect(0, at.Y, menu.Bounds.Width, item.Bounds.Height);
            window.PlacementAnchor = right ? PopupAnchor.TopRight : PopupAnchor.TopLeft;
            window.PlacementGravity = above ? (right ? PopupGravity.TopRight : PopupGravity.TopLeft) : (right ? PopupGravity.BottomRight : PopupGravity.BottomLeft);
            window.HorizontalOffset = right ? AboutGap : -AboutGap;
            return true;
        }

        // The line's own lines have opened or closed: the words make room, or come back beside their line.
        public void MakeRoomSoon(MenuItem item) => Dispatcher.UIThread.Post(() => {
            try {
                if (!ReferenceEquals(line, item) || !window.IsOpen) return;
                if (!item.IsSubMenuOpen) { if (moved && Place(above: false, other: false)) Again(); moved = false; return; }
                var top = TopLevel.GetTopLevel(menu);
                var theirs = item.Items.OfType<Control>().Select(TopLevel.GetTopLevel).FirstOrDefault(t => t != null && !ReferenceEquals(t, top));
                if (TopLevel.GetTopLevel(words) is not { } mine || theirs == null) return;
                PixelRect said = OnScreen(mine), lines = OnScreen(theirs);
                if (!said.Intersects(lines)) return;
                int lineTop = item.PointToScreen(default).Y;
                var area = (top?.Screens?.ScreenFromPoint(said.Center) ?? top?.Screens?.Primary)?.WorkingArea;
                // Above the line, on the same side: the words end where the line's own lines begin.
                var up = new PixelRect(said.X, lineTop - said.Height, said.Width, said.Height);
                moved = true;
                if (area is { } screen && up.Y >= screen.Y && !up.Intersects(lines) && Place(above: true, other: false)) { Again(); return; }
                if (Place(above: false, other: true)) Again(); else Close();
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }, DispatcherPriority.Background);
    }

    // ----- the first menu of a run, opened ahead -----

    static bool opened;          // a menu has been opened in this run: by the person, or ahead of them
    static ContextMenu? ahead;   // the one opened ahead, while it is up

    // No monitor is here (Windows itself parks minimized windows at -32000).
    const int FarAway = -30000;

    /// <summary>For the checks: called with the window of the menu opened ahead, right after it was shown.</summary>
    internal static Action<nint>? AheadShownForChecks { get; set; }
    /// <summary>For the checks: the menu opened ahead has been drawn and closed again (or was never needed).</summary>
    internal static bool AheadDoneForChecks => opened && ahead == null;
    /// <summary>For the checks: as if no menu had been opened in this run yet (what was made stays made).</summary>
    internal static void ResetForChecks() { EndAhead(); opened = false; }

    /// <summary>
    /// The first menu a run of the program opens costs more than every one after it (measured at step 5: 41 to
    /// 57 ms to make instead of 9 to 20, a stall of 64 to 90 ms): what each kind of line looks like and the
    /// letters of its words are worked out for the first time. (The menu's own window is not it: an empty first
    /// menu took 8 ms.) So one menu is opened ahead, once, when the first screen is up and nothing is waiting,
    /// with <paramref name="lines"/> in it: the lines a right click would show. Measured: with those lines the
    /// first right click takes 9 ms like the later ones; with only a line of each kind (what is used when none
    /// are given) 26 to 35 ms. Nobody sees the menu and nothing touches it: it is placed far outside every
    /// monitor from the start and is fully see-through besides, it does not take the keyboard, and it is closed
    /// as soon as it has been drawn. It gets its lines two a frame, so making it holds nothing up either.
    /// </summary>
    public static void OpenOneAhead(Control at, IReadOnlyList<MenuEntry>? lines = null) {
        IoGuard.AssertOnUi();
        if (lines != null) lines = Folded(lines);
        if (opened || TopLevel.GetTopLevel(at) is not { } top) return;
        opened = true;
        ContextMenu? menu = null;
        try {
            using var doing = LagWatch.Doing("menu: the first one, opened ahead");
            var here = at.PointToScreen(default);
            double scale = top.RenderScaling > 0 ? top.RenderScaling : 1;
            menu = new ContextMenu {
                Focusable = false,
                Placement = PlacementMode.AnchorAndGravity, PlacementRect = new Rect(0, 0, 1, 1),
                PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight,
                // (Nothing may pull it back onto a monitor.)
                PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
                HorizontalOffset = (FarAway - here.X) / scale, VerticalOffset = (FarAway - here.Y) / scale,
                WindowManagerAddShadowHint = false,
            };
            Unshare(menu);
            menu.Items.Add(Item(new MenuEntry(FolderTexts.Open.Now)));
            var made = menu;
            ahead = made;
            made.Closed += (_, _) => { if (ReferenceEquals(ahead, made)) ahead = null; };
            made.Open(at);
            var popup = TopLevel.GetTopLevel(made);
            nint handle = popup?.TryGetPlatformHandle()?.Handle ?? 0;
            WindowTools.SetUnseen(handle, true);
            AheadShownForChecks?.Invoke(handle);
            lines ??= [
                new MenuEntry(WorkTexts.Copy.Now + "\tCtrl+C"), MenuEntry.Divider,
                new MenuEntry(FolderTexts.ExplorerMenuSubmenu.Now) { Under = [new MenuEntry(FolderTexts.MoreLoading.Now) { Enabled = false }] },
                new MenuEntry(FolderTexts.Details.Now) { Marked = true },
            ];
            // (The lines do nothing here: nobody can press them, and what they would do belongs to a real menu.)
            var plain = lines.Select(Still).ToList();
            bool marks = plain.Any(e => e.Marked);
            // Its lines, two a frame; then two pictures drawn, and it is closed.
            void Some(int from) {
                if (!ReferenceEquals(ahead, made)) return;
                int to = Math.Min(plain.Count, from + 2);
                for (int i = from; i < to; i++) made.Items.Add(Item(plain[i], marks));
                int left = to < plain.Count ? 1 : 2;
                void Drawn(TimeSpan _) {
                    if (!ReferenceEquals(ahead, made)) return;
                    if (--left > 0 && popup != null) popup.RequestAnimationFrame(Drawn);
                    else if (to < plain.Count) Some(to);
                    else EndAhead();
                }
                if (popup != null) popup.RequestAnimationFrame(Drawn); else EndAhead();
            }
            Dispatcher.UIThread.Post(() => Some(0), DispatcherPriority.Background);
            // (A window that is not being drawn just now would never say "drawn".)
            DispatcherTimer.RunOnce(() => { if (ReferenceEquals(ahead, made)) EndAhead(); }, TimeSpan.FromSeconds(2));
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            if (menu != null && ReferenceEquals(ahead, menu)) EndAhead();
        }
    }

    // (Without the words beside a line too: nothing chooses a line of this menu.)
    static MenuEntry Still(MenuEntry entry) => new(entry.Label) { Marked = entry.Marked, Enabled = entry.Enabled, Under = entry.Under?.Select(Still).ToList() };

    static void EndAhead() {
        if (ahead is not { } menu) return;
        ahead = null;
        try { menu.Close(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }
}
