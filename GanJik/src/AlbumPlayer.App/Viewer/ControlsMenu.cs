using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The right-click menu of the large view: one thin column, made from <see cref="ControlsList.Menu"/>. A line with "›" opens
/// its own lines beside it when the pointer rests on it or with the right arrow key; keys are written at the right end, lines
/// that are on or off have ✓ in front, and a submenu that holds a number says it on its line. Lines that change a value keep the
/// menu open, so they can be pressed again; a number can also be typed. It is the toolkit's menu (the one every other
/// right-click menu of the program is), so it opens to the other side where the screen ends, and the arrow keys, Enter and
/// Esc move through it. Nothing of it stays on the video once it is closed.
/// </summary>
public sealed class ControlsMenu {
    readonly ViewerWindow viewer;
    readonly ContextMenu menu = new();
    readonly List<Action<ViewerStatus>> refreshers = new();
    readonly List<(MenuNode Node, MenuItem Item)> lines = new();

    /// <summary>For the checks: how long the last menu took from being asked for to being up (made, laid out and shown).</summary>
    internal static string LastOpenPartsForChecks { get; private set; } = "";
    internal static double LastOpenMsForChecks { get; private set; }
    internal static int MadeForChecks { get; private set; }
    internal ContextMenu MenuForChecks => menu;
    /// <summary>For the checks: every line made, submenus included, with what it is.</summary>
    internal IReadOnlyList<(MenuNode Node, MenuItem Item)> LinesForChecks => lines;

    /// <summary>For the checks: the menu's own window, while it is up.</summary>
    internal TopLevel? WindowForChecks => TopLevel.GetTopLevel(menu);
    /// <summary>For the checks: the line of a command.</summary>
    internal MenuItem? LineForChecks(string command) => lines.FirstOrDefault(l => l.Node.Button?.Command == command).Item;
    /// <summary>For the checks: what a command's line says now.</summary>
    internal string WordsForChecks(string command) => words.TryGetValue(command, out var text) ? text.Text ?? "" : "";
    /// <summary>For the checks: the key a command's line says at its right end now.</summary>
    internal string KeyForChecks(string command) => keysSaid.TryGetValue(command, out var key) ? key : "";
    readonly Dictionary<string, string> keysSaid = new();
    /// <summary>For the checks: a command's line pressed.</summary>
    internal void PressForChecks(string command) => LineForChecks(command)?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    readonly Dictionary<string, TextBlock> words = new();
    /// <summary>For the checks: the lines as they are for what a player would be saying.</summary>
    internal void ShowStatusForChecks(ViewerStatus status) => Refresh(status);

    public bool IsOpen => menu.IsOpen && !ahead;
    public event Action? Closed;

    public ControlsMenu(ViewerWindow viewer) {
        MadeForChecks++;
        this.viewer = viewer;
        var nodes = ControlsList.Menu(AppState.Settings);
        // (Its own look: close lines, keys in small key boxes. App.axaml, "ContextMenu.controls".)
        menu.Classes.Add("controls");
        foreach (var node in nodes) menu.Items.Add(Make(node));
        // No line of the first column is ever ticked: it has no room kept for ✓, and its words start near the edge. A
        // submenu keeps that room on each of its lines, so its ✓s stand one under another.
        if (!nodes.Any(n => n.Checked != null || n.Special == "exportNext"))
            foreach (var line in menu.Items.OfType<MenuItem>()) line.Icon = null;
        Avalonia.Automation.AutomationProperties.SetName(menu, ViewerTexts.Controls.Now);
        // (Made once and put up again and again: it follows the player only while it is up.)
        menu.Opened += (_, _) => viewer.StatusChanged += Refresh;
        menu.Closed += (_, _) => {
            viewer.StatusChanged -= Refresh;
            foreach (var item in lines) if (item.Item.IsSubMenuOpen) item.Item.IsSubMenuOpen = false;
            if (ahead) return;
            Closed?.Invoke();
        };
    }

    /// <summary>Puts the menu up with its top left corner at a place of the screen (pixels): where the right-click was. Where the
    /// screen ends it opens up or to the left instead.</summary>
    public void ShowAt(PixelPoint at) {
        long start = Stopwatch.GetTimestamp();
        Refresh(viewer.Status);
        double refreshed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var here = viewer.PointToClient(at);
        if (ahead) EndAhead();
        menu.HorizontalOffset = menu.VerticalOffset = 0;
        menu.Placement = PlacementMode.AnchorAndGravity;
        menu.PlacementRect = new Rect(here, new Size(1, 1));
        menu.PlacementAnchor = PopupAnchor.TopLeft;
        menu.PlacementGravity = PopupGravity.BottomRight;
        menu.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.FlipX | PopupPositionerConstraintAdjustment.FlipY
            | PopupPositionerConstraintAdjustment.SlideX | PopupPositionerConstraintAdjustment.SlideY;
        menu.Open(viewer);
        LastOpenMsForChecks = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        LastOpenPartsForChecks = $"lines {refreshed:F0} ms, putting up {LastOpenMsForChecks - refreshed:F0} ms";
        // (The first line is the chosen one, so the arrow keys work at once.)
        Dispatcher.UIThread.Post(() => {
            if (menu.IsOpen && menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsVisible && i.IsEnabled) is { } first) first.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Loaded);
    }

    public void Close() { if (menu.IsOpen) menu.Close(); }

    // The first time a menu of a hundred lines is put up, its lines are laid out and drawn for the first time, and that held
    // the screen for a few hundred milliseconds. So it is put up once ahead, unseen and far off the screens, while nothing
    // waits, and closed again after two pictures.
    bool ahead;

    public void OpenAhead() {
        if (menu.IsOpen || TopLevel.GetTopLevel(viewer) is not { } top) return;
        try {
            using var doing = LagWatch.Doing("the right-click menu, put up ahead");
            ahead = true;
            var here = viewer.PointToScreen(default);
            double scale = top.RenderScaling > 0 ? top.RenderScaling : 1;
            menu.Placement = PlacementMode.AnchorAndGravity;
            menu.PlacementRect = new Rect(0, 0, 1, 1);
            menu.PlacementAnchor = PopupAnchor.TopLeft;
            menu.PlacementGravity = PopupGravity.BottomRight;
            menu.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None;
            menu.HorizontalOffset = (FarAway - here.X) / scale;
            menu.VerticalOffset = (FarAway - here.Y) / scale;
            Refresh(viewer.Status);
            menu.Open(viewer);
            var popup = TopLevel.GetTopLevel(menu);
            WindowTools.SetUnseen(popup?.TryGetPlatformHandle()?.Handle ?? 0, true);
            int left = 2;
            void Drawn(TimeSpan _) {
                if (!ahead) return;
                if (--left > 0 && popup != null) popup.RequestAnimationFrame(Drawn); else EndAhead();
            }
            if (popup != null) popup.RequestAnimationFrame(Drawn); else EndAhead();
            // (A window that is not being drawn just now would never say "drawn".)
            DispatcherTimer.RunOnce(() => { if (ahead) EndAhead(); }, TimeSpan.FromSeconds(2));
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            if (ahead) EndAhead();
        }
    }

    const int FarAway = -30000;

    void EndAhead() {
        if (!ahead) return;
        try { if (menu.IsOpen) menu.Close(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        ahead = false;
        menu.HorizontalOffset = menu.VerticalOffset = 0;
    }

    /// <summary>For the checks: whether it is up ahead, unseen, now.</summary>
    internal bool AheadForChecks => ahead;

    void Refresh(ViewerStatus status) {
        foreach (var refresh in refreshers) refresh(status);
    }

    // ----- the lines -----

    static readonly Thickness KeyMargin = new(28, 0, 0, 0);

    // The words on the left, and a key or a number quietly at the right end.
    static (DockPanel Row, TextBlock Words, TextBlock Right) Row() {
        var right = new TextBlock { FontSize = 12, Margin = KeyMargin, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
        DockPanel.SetDock(right, Dock.Right);
        var words = new TextBlock { MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        return (new DockPanel { LastChildFill = true, Children = { right, words } }, words, right);
    }

    // The words on the left, and the keys at the right end, each in a small key box (a "." or "[" alone looked like a speck).
    static (DockPanel Row, TextBlock Words, StackPanel Keys) KeyRow() {
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = KeyMargin, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(keys, Dock.Right);
        var words = new TextBlock { MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        return (new DockPanel { LastChildFill = true, Children = { keys, words } }, words, keys);
    }

    // The key boxes are the ones the settings' words draw keys with ("guidekey"), a little smaller.
    static void ShowKeys(StackPanel panel, string keys) {
        panel.Children.Clear();
        if (keys.Length == 0) return;
        foreach (string key in keys.Split(", ", StringSplitOptions.RemoveEmptyEntries))
            panel.Children.Add(new Border {
                Classes = { "guidekey", "menukey" }, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = key, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
    }

    static TextBlock Mark() => new() { Text = "", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    Control Make(MenuNode node) {
        switch (node.Kind) {
            case MenuNodeKind.Divider: return new Separator();
            case MenuNodeKind.Command: return Command(node);
            case MenuNodeKind.Number: return Number(node);
            case MenuNodeKind.Special: return Special(node);
        }
        // A submenu: its name, and its number at the right end while it has one.
        var item = new MenuItem();
        var (row, words, right) = Row();
        words.Text = node.Name?.Now ?? "";
        item.Header = row;
        item.Icon = Mark();
        foreach (var under in node.Under) item.Items.Add(Make(under));
        Keep(item, node);
        refreshers.Add(s => {
            bool shown = (node.Shown?.Invoke(s) ?? true) && item.Items.OfType<MenuItem>().Any(i => i.IsVisible);
            if (item.IsVisible != shown) item.IsVisible = shown;
            string value = node.Value?.Invoke(s) ?? "";
            if (right.Text != value) right.Text = value;
        });
        return item;
    }

    void Keep(MenuItem item, MenuNode node) {
        lines.Add((node, item));
        // A right-click on a line does nothing: the press that opened the menu may come again where its lines now are.
        item.AddHandler(InputElement.PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton != MouseButton.Left) e.Handled = true; }, RoutingStrategies.Tunnel);
    }

    MenuItem Command(MenuNode node) {
        var button = node.Button!;
        var keys = AppState.Settings.ViewerKeys();
        string own = ControlsList.KeyOf(button, keys), worn = ControlsList.WornKeyOf(button, keys);
        var item = new MenuItem();
        var (row, words, keyBoxes) = KeyRow();
        this.words.TryAdd(button.Command, words);
        keysSaid.TryAdd(button.Command, "");
        var mark = Mark();
        item.Header = row;
        item.Icon = mark;
        // A line that changes a value stays: it can be pressed again, like holding its key. The others close the menu.
        bool stays = button.Stays && !button.Once;
        item.StaysOpenOnClick = stays;
        string tip = button.Tip?.Now ?? "";
        if (tip.Length > 0) ToolTip.SetTip(item, TextRules.KeepWords(tip));
        if (button.TipWhenOff) ToolTip.SetShowOnDisabled(item, true);
        item.Click += (_, _) => {
            if (stays) { viewer.Run(button.Command, button: true); return; }
            Close();
            viewer.Run(button.Command);
        };
        Keep(item, node);
        string said = "";
        refreshers.Add(s => {
            bool shown = node.Shown?.Invoke(s) ?? true;
            if (item.IsVisible != shown) item.IsVisible = shown;
            if (!shown) return;
            string label = (node.Label?.Invoke(s) ?? button.Label(s)).Replace(" ✓", "");
            if (words.Text != label) words.Text = label;
            string key = ControlsList.KeysNow(own, worn, button.WearsNow?.Invoke(s) ?? false);
            if (keysSaid[button.Command] != key || keyBoxes.Children.Count == 0 && key.Length > 0) { keysSaid[button.Command] = key; ShowKeys(keyBoxes, key); }
            string check = node.Checked?.Invoke(s) == true ? "✓" : "";
            if (mark.Text != check) mark.Text = check;
            bool enabled = button.Enabled?.Invoke(s) ?? true;
            if (item.IsEnabled != enabled) item.IsEnabled = enabled;
            string name = label + (key.Length > 0 ? " (" + key + ")" : "");
            if (said != name) { said = name; Avalonia.Automation.AutomationProperties.SetName(item, name); }
            if (button.TipNow is { } tipNow) {
                string now = tipNow(s).Now;
                if (now.Length == 0) { if (ToolTip.GetTip(item) != null && tip.Length == 0) ToolTip.SetTip(item, null); }
                else ToolTip.SetTip(item, TextRules.KeepWords(now));
            }
        });
        return item;
    }

    // "Type a number [ 1.25 ] ×": Enter puts it on. The box takes the keyboard while its line is the chosen one, so the
    // number can be typed right away; the up and down arrows still go to the next line.
    MenuItem Number(MenuNode node) {
        var number = node.Number!;
        var item = new MenuItem { StaysOpenOnClick = true, Icon = Mark() };
        var box = new TextBox { Width = 72, MinHeight = 24, Padding = new Thickness(6, 2), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
        var unit = new TextBlock { Text = number.Unit, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 0, 0), Children = { box, unit } };
        DockPanel.SetDock(right, Dock.Right);
        var words = new TextBlock { Text = node.Name?.Now ?? "", VerticalAlignment = VerticalAlignment.Center };
        string range = number.Min.ToString(CultureInfo.CurrentCulture) + " – " + number.Max.ToString(CultureInfo.CurrentCulture) + (number.Unit == "s" ? " s" : number.Unit);
        ToolTip.SetTip(item, TextRules.KeepWords(L.P("넣을 수 있는 범위: {0}. 숫자를 넣고 Enter를 누르세요.", "Range: {0}. Type a number and press Enter.").Replace("{0}", range)));
        item.Header = new DockPanel { LastChildFill = true, Children = { right, words } };
        Avalonia.Automation.AutomationProperties.SetName(box, (node.Name?.Now ?? "") + " " + range);
        bool typing = false;
        void Put() {
            string text = (box.Text ?? "").Trim().TrimEnd('×', '%', '°', 's', ' ').Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return;
            value = Math.Clamp(value, number.Min, number.Max);
            switch (number.Id) {
                case "brightness": viewer.Engine?.SetAdjust(0, (int)Math.Round(value)); break;
                case "voice": viewer.Engine?.SetClearVoice((int)Math.Round(value)); break;
                default: viewer.Engine?.SetNumber(number.Id, value); break;
            }
            typing = false;
            if (box.IsFocused) box.SelectAll();
        }
        box.AddHandler(InputElement.KeyDownEvent, (_, e) => {
            if (e.Key is Key.Enter) { Put(); e.Handled = true; }
            else if (e.Key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9 or Key.OemMinus or Key.Subtract or Key.OemPeriod or Key.Decimal or Key.Back or Key.Delete)
                typing = true;
        }, RoutingStrategies.Tunnel);
        // The menu keeps the keyboard on its chosen line, so while this line is chosen its keys and letters are put in the
        // box from here (a click into the box gives it the keyboard itself, and then the box takes them as usual).
        item.AddHandler(InputElement.KeyDownEvent, (_, e) => {
            if (e.Source is TextBox || !item.IsSelected) return;
            if (e.Key is Key.Enter) { Put(); e.Handled = true; }
            else if (e.Key is Key.Back) {
                string now = typing ? box.Text ?? "" : "";
                box.Text = now.Length > 0 ? now[..^1] : "";
                typing = true;
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        item.AddHandler(InputElement.TextInputEvent, (_, e) => {
            if (e.Source is TextBox || !item.IsSelected || string.IsNullOrEmpty(e.Text)) return;
            string typed = new(e.Text.Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray());
            if (typed.Length == 0) return;
            box.Text = (typing ? box.Text ?? "" : "") + typed;
            typing = true;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        item.PropertyChanged += (_, e) => {
            if (e.Property == MenuItem.IsSelectedProperty && !item.IsSelected && !box.IsFocused) typing = false;
        };
        box.LostFocus += (_, _) => typing = false;
        Keep(item, node);
        refreshers.Add(s => {
            bool enabled = node.Enabled?.Invoke(s) ?? true;
            if (item.IsEnabled != enabled) item.IsEnabled = enabled;
            // (Not while a number is being typed: what is there now would take it away.)
            if (typing) return;
            string now = number.Now(s).ToString(number.Format, CultureInfo.InvariantCulture);
            if (box.Text != now) { box.Text = now; if (box.IsFocused) box.SelectAll(); }
        });
        return item;
    }

    MenuItem Special(MenuNode node) {
        var item = new MenuItem { Icon = Mark() };
        var (row, words, right) = Row();
        words.Text = node.Name?.Now ?? "";
        item.Header = row;
        Keep(item, node);
        switch (node.Special) {
            case "speakers": {
                // The speakers Windows has now; the choice is kept for the monitor the window is on.
                var status = viewer.Status;
                ToolTip.SetTip(item, TextRules.KeepWords(ViewerTexts.SpeakerTip.Now));
                void Choice(string device, string name) {
                    var line = new MenuItem { Header = name.Replace("_", "__"), Icon = new TextBlock { Text = status.Speaker == device ? "✓" : "", FontSize = 12 } };
                    line.Click += (_, _) => { Close(); viewer.ChooseSpeaker(device, name); };
                    item.Items.Add(line);
                }
                Choice("", ViewerTexts.InfoDefaultSpeaker.Now);
                foreach (var (device, name) in status.Speakers) Choice(device, name);
                refreshers.Add(s => {
                    bool shown = node.Shown?.Invoke(s) ?? true;
                    if (item.IsVisible != shown) item.IsVisible = shown;
                    string speaker = s.Speaker.Length == 0 ? ViewerTexts.InfoDefaultSpeaker.Now : s.Speakers.FirstOrDefault(p => p.Device == s.Speaker).Name ?? s.Speaker;
                    if (right.Text != speaker) right.Text = speaker;
                });
                right.MaxWidth = 170;
                right.TextTrimming = TextTrimming.CharacterEllipsis;
                break;
            }
            case "exportNext": {
                var mark = (TextBlock)item.Icon!;
                item.StaysOpenOnClick = true;
                item.Click += (_, _) => viewer.ExportNext = !viewer.ExportNext;
                words.MaxWidth = 320;
                refreshers.Add(s => {
                    string check = viewer.ExportNext ? "✓" : "";
                    if (mark.Text != check) mark.Text = check;
                    bool enabled = s.AreaAvailable || s.Item != null;
                    if (item.IsEnabled != enabled) item.IsEnabled = enabled;
                });
                break;
            }
            case "stutter": {
                // Why the video stuttered last, while there is something to say; the line opens the settings for it.
                var why = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 340, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 2) };
                var open = new TextBlock { Text = ViewerTexts.LagFixControlsBtn.Now, FontSize = 12, Classes = { "subtle" } };
                item.Header = new StackPanel { Spacing = 2, Children = { new TextBlock { Text = node.Name?.Now ?? "", FontWeight = FontWeight.SemiBold }, why, open } };
                item.Click += (_, _) => {
                    Close();
                    Windows.OptionsWindow.Open(viewer, "large.fourk", AppSettings.LightDrawing.Key);
                };
                refreshers.Add(s => {
                    bool shown = node.Shown?.Invoke(s) ?? true;
                    if (item.IsVisible != shown) item.IsVisible = shown;
                    string said = s.Stutter + (s.StutterHelp.Length > 0 ? "\n" + s.StutterHelp : "");
                    if (why.Text != said) why.Text = TextRules.KeepWords(said);
                });
                break;
            }
        }
        return item;
    }
}
