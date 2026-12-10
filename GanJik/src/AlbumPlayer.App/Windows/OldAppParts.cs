using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// What is shown about bringing things over from the old app (LoveMyShelf), in the window that comes once when it is done and in
/// Settings &amp; Guide alike: what is different now with its drawing, how much came, what did not, and the keys. Each part
/// keeps itself as things are while it is on screen. Somebody who never used the old app sees none of it.
/// </summary>
internal static class OldAppParts {
    internal static TextBlock Words(double size = 14, bool subtle = false, bool bold = false) {
        var block = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, LineHeight = Math.Round(size * 1.6) };
        if (subtle) block.Classes.Add("subtle");
        if (bold) block.FontWeight = FontWeight.SemiBold;
        return block;
    }

    internal static Border Card(Control child) => new() { Classes = { "card", "guide" }, Child = child };

    /// <summary>What is different now, with the drawing in the middle of it.</summary>
    public static Border Story() {
        var stack = new StackPanel { Spacing = 9 };
        stack.Children.Add(Words(17, bold: true).Text(OldAppTexts.GuideTitle, keepWords: true));
        for (int i = 0; i < OldAppTexts.Story.Count; i++) {
            if (i == 1) stack.Children.Add(Drawing());
            stack.Children.Add(Words().Text(OldAppTexts.Story[i], keepWords: true));
        }
        return Card(stack);
    }

    /// <summary>Guidance for people who liked viewing covers large in LoveMyShelf, with one-click actions.</summary>
    public static Border LargeCoverTip(Window? owner, bool showSettingsButton = true) {
        var stack = new StackPanel { Spacing = 9 };
        stack.Children.Add(Words(17, bold: true).Text(OldAppTexts.LargeCoverTitle, keepWords: true));
        stack.Children.Add(Words().Text(OldAppTexts.LargeCoverIntro, keepWords: true));
        stack.Children.Add(Words().Text(OldAppTexts.LargeCoverWay1, keepWords: true));
        stack.Children.Add(Words().Text(OldAppTexts.LargeCoverWay2, keepWords: true));

        var apply = new Button { Classes = { "plain", "primary" } };
        apply.Click += (_, _) => {
            if (!AppState.Settings.Get(AppSettings.LookOnOpen)) AppState.Change(AppSettings.LookOnOpen, "1");
            if (!AppState.Settings.Get(AppSettings.LookTurn)) AppState.Change(AppSettings.LookTurn, "1");
            if (!AppState.Settings.Get(AppSettings.LookZoom)) AppState.Change(AppSettings.LookZoom, "1");
        };
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(apply);
        if (showSettingsButton) {
            var goSettings = new Button { Classes = { "plain" } };
            Tx.Follow(goSettings, b => b.Content = OldAppTexts.OpenViewerSettings.Now);
            goSettings.Click += (_, _) => OptionsWindow.Open(owner, "large", AppSettings.LookZoom.Key);
            buttons.Children.Add(goSettings);
        }
        stack.Children.Add(buttons);

        void UpdateApply() {
            var s = AppState.Settings;
            bool on = s.Get(AppSettings.LookOnOpen) && s.Get(AppSettings.LookTurn) && s.Get(AppSettings.LookZoom);
            apply.Content = (on ? OldAppTexts.TurnOnZoomTurnDone : OldAppTexts.TurnOnZoomTurn).Now;
            apply.IsEnabled = !on;
        }
        UpdateApply();
        AppState.Follow(stack, UpdateApply);
        Tx.Follow(stack, _ => UpdateApply());
        return Card(stack);
    }

    /// <summary>How much came over, and what did not: pressed, it says why.</summary>
    public static StackPanel Came(Catalog catalog, bool title = true) {
        var stack = new StackPanel { Spacing = 8 };
        var head = Words(17, bold: true).Text(OldAppTexts.Came);
        var counts = Words();
        var clips = Words(13, subtle: true);
        var leftButton = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left };
        var left = new StackPanel { Spacing = 10, IsVisible = false };
        if (title) stack.Children.Add(head);
        stack.Children.AddRange([counts, clips, leftButton, left]);
        (int Covers, int Files, int Tags, int Folders)? have = null;
        OldAppReport? told = null;
        AppLanguage lang = L.Current;
        bool gone = false;

        void Say() {
            var parts = new List<string>();
            if (have is { } n) {
                if (n.Covers > 0) parts.Add(OldAppTexts.CameCovers.Format(n.Covers));
                if (n.Files > 0) parts.Add(OldAppTexts.CameFiles.Format(n.Files));
                if (n.Tags > 0) parts.Add(OldAppTexts.CameTags.Format(n.Tags));
                if (n.Folders > 0) parts.Add(OldAppTexts.CameFolders.Format(n.Folders));
            }
            counts.Text = TextRules.KeepWords(string.Join(", ", parts));
            head.IsVisible = counts.IsVisible = parts.Count > 0;
            clips.Text = TextRules.KeepWords(OldAppTexts.ClipsBehind.Now);
            clips.IsVisible = parts.Count > 0 && catalog.OldClipsRunning;
            var report = catalog.OldAppLast;
            int missing = report?.Left.Sum(l => l.Count) ?? 0;
            leftButton.IsVisible = missing > 0;
            leftButton.Content = OldAppTexts.LeftOut.Format(missing) + (left.IsVisible ? "  ▴" : "  ▾");
            if (missing == 0) left.IsVisible = false;
            if (ReferenceEquals(report, told) && lang == L.Current) return;
            (told, lang) = (report, L.Current);
            left.Children.Clear();
            foreach (var (why, count, names) in report?.Left ?? []) {
                var one = new StackPanel { Spacing = 2 };
                var reason = Words(13.5, bold: true);
                reason.Text = TextRules.KeepWords(OldAppTexts.LeftOf(why).Now);
                one.Children.Add(reason);
                // Each by its name, and where it is (the beginning of a long place is what is left off).
                const int shown = 40;
                foreach (string path in names.Take(shown)) {
                    var name = new TextBlock { Text = PathText.NameOf(path), FontSize = 12.5, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) };
                    var place = new TextBlock { Text = PathText.Parent(path) ?? "", FontSize = 12.5, Classes = { "subtle" }, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
                    DockPanel.SetDock(name, Dock.Left);
                    var line = new DockPanel { Background = Brushes.Transparent, Children = { name, place } };
                    ToolTip.SetTip(line, path);
                    one.Children.Add(line);
                }
                if (count > Math.Min(shown, names.Count)) one.Children.Add(new TextBlock { Text = OldAppTexts.MoreNames.Format(count - Math.Min(shown, names.Count)), FontSize = 12.5, Classes = { "subtle" } });
                left.Children.Add(new Border { Classes = { "inset" }, Child = one });
            }
        }
        async void Count() {
            try { have = await catalog.CountOldApp(); } catch (Exception problem) { ErrorLog.Quiet(problem); return; }
            if (!gone) Say();
        }
        leftButton.Click += (_, _) => { left.IsVisible = !left.IsVisible; Say(); };
        Follow(stack, catalog, () => { gone = false; Count(); Say(); }, () => gone = true);
        Tx.Follow(stack, _ => Say());
        return stack;
    }

    // Runs something now and whenever the bringing over begins, stops or ends, while the part is on screen.
    internal static void Follow(Control part, Catalog catalog, Action update, Action? left = null) {
        Action<OldAppReport> ended = _ => update();
        part.AttachedToVisualTree += (_, _) => { catalog.OldAppChanged += update; catalog.OldAppEnded += ended; update(); };
        part.DetachedFromVisualTree += (_, _) => { catalog.OldAppChanged -= update; catalog.OldAppEnded -= ended; left?.Invoke(); };
    }

    // ----- the drawing: before, the original and cover files beside it; now, thumbnails in the cells and the new files in the player -----

    public static Control Drawing() {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 22, LineSpacing = 10, Margin = new Thickness(0, 6, 0, 6) };
        row.Children.Add(Panel(OldAppTexts.Before, BeforeDrawing));
        row.Children.Add(Panel(OldAppTexts.Now, NowDrawing));
        return row;
    }

    const double Wide = 244, High = 142;

    static Control Panel(LocalText title, Action<Canvas> draw) {
        var canvas = new Canvas { Width = Wide, Height = High, IsHitTestVisible = false };
        draw(canvas);
        return new StackPanel { Width = Wide, Spacing = 5, Children = { Words(12.5, bold: true).Text(title), new Border { Classes = { "inset" }, Padding = default, Child = canvas } } };
    }

    static void Shape(Canvas on, string data, string? line = "Subtle", string? face = null, double opacity = 1, double thick = 1.3, bool dashed = false) {
        var path = new Path { Data = Geometry.Parse(data), StrokeThickness = thick, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, Opacity = opacity };
        if (line != null) path[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = path.GetResourceObservable(line).ToBinding();
        if (face != null) path[!Avalonia.Controls.Shapes.Shape.FillProperty] = path.GetResourceObservable(face).ToBinding();
        if (dashed) path.StrokeDashArray = [2.5, 2.5];
        on.Children.Add(path);
    }

    static string Box(double x, double y, double w, double h, double r = 4) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"M {x + r},{y} L {x + w - r},{y} A {r},{r} 0 0 1 {x + w},{y + r} L {x + w},{y + h - r} A {r},{r} 0 0 1 {x + w - r},{y + h} L {x + r},{y + h} A {r},{r} 0 0 1 {x},{y + h - r} L {x},{y + r} A {r},{r} 0 0 1 {x + r},{y} Z");

    // A picture: a frame, a sun and two hills.
    static void Picture(Canvas on, double x, double y, double w, double h, bool bright = false, bool moves = false) {
        string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        Shape(on, Box(x, y, w, h), line: null, face: "Panel");
        Shape(on, Box(x, y, w, h), line: null, face: "Accent", opacity: bright ? 0.24 : 0.1);
        double r = Math.Min(w, h) * 0.1;
        Shape(on, $"M {N(x + w * 0.28 - r)},{N(y + h * 0.28)} A {N(r)},{N(r)} 0 1 1 {N(x + w * 0.28 + r)},{N(y + h * 0.28)} A {N(r)},{N(r)} 0 1 1 {N(x + w * 0.28 - r)},{N(y + h * 0.28)} Z", line: null, face: "Accent", opacity: 0.55);
        double under = y + h - 1;
        Shape(on, $"M {N(x + 1)},{N(under)} L {N(x + w * 0.38)},{N(y + h * 0.5)} L {N(x + w * 0.6)},{N(y + h * 0.74)} L {N(x + w * 0.74)},{N(y + h * 0.6)} L {N(x + w - 1)},{N(y + h * 0.86)} L {N(x + w - 1)},{N(under)} Z", line: null, face: "Accent", opacity: 0.4);
        Shape(on, Box(x, y, w, h));
        if (!moves) return;
        double s = Math.Min(w, h) * 0.17, cx = x + w / 2, cy = y + h / 2;
        Shape(on, $"M {N(cx - s * 0.8)},{N(cy - s)} L {N(cx + s)},{N(cy)} L {N(cx - s * 0.8)},{N(cy + s)} Z", line: "Panel", face: "Text", opacity: 0.9, thick: 1);
    }

    static void Note(Canvas on, LocalText text, double x, double y, double w, TextAlignment at = TextAlignment.Center) {
        var words = new TextBlock { FontSize = 11, Width = w, TextAlignment = at, Classes = { "subtle" } }.Text(text);
        Canvas.SetLeft(words, x);
        Canvas.SetTop(words, y);
        on.Children.Add(words);
    }

    static void BeforeDrawing(Canvas on) {
        // The original, and three files made from it somewhere else, each tied to it.
        foreach (double y in new[] { 28.0, 66.0, 104.0 }) Shape(on, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"M 104,66 L 136,66 L 136,{y} L 160,{y}"), dashed: true, opacity: 0.8);
        Picture(on, 18, 34, 86, 64, bright: true);
        Note(on, OldAppTexts.Original, 18, 103, 86);
        Picture(on, 160, 12, 52, 32);
        Picture(on, 160, 50, 52, 32, moves: true);
        Picture(on, 160, 88, 52, 32);
        Note(on, OldAppTexts.CoverFiles, 140, 123, 92);
    }

    static void NowDrawing(Canvas on) {
        // Cells with their thumbnails.
        for (int i = 0; i < 4; i++) Picture(on, 12 + i % 2 * 38, 14 + i / 2 * 54, 33, 49, bright: true, moves: i == 1);
        Note(on, OldAppTexts.CellsHave, 0, 123, 98);
        // The player, with the new files at its left.
        Shape(on, Box(104, 14, 130, 103, 5), line: null, face: "Panel");
        Shape(on, "M 109,14 L 136,14 L 136,117 L 109,117 A 5,5 0 0 1 104,112 L 104,19 A 5,5 0 0 1 109,14 Z", line: null, face: "Accent", opacity: 0.18);
        Picture(on, 142, 34, 86, 62, bright: true);
        Picture(on, 108, 24, 24, 24);
        Picture(on, 108, 53, 24, 24, moves: true);
        Picture(on, 108, 82, 24, 24);
        Shape(on, "M 136,14 L 136,117");
        Shape(on, Box(104, 14, 130, 103, 5));
        Note(on, OldAppTexts.ColumnHas, 98, 123, 142);
    }
}

/// <summary>The keys that mean something else than in the old app, what they would become, and the button for it. It keeps
/// itself as the keys are.</summary>
internal sealed class OldKeysPart : StackPanel {
    readonly Action? pressing;
    string shown = "\0";

    /// <param name="pressing">Done before the keys change (the list of keys lets go of what it was waiting for).</param>
    public OldKeysPart(Action? pressing = null) {
        this.pressing = pressing;
        Spacing = 9;
        Fill();
        AppState.Follow(this, Fill);
        Tx.Follow(this, p => p.Fill());
    }

    internal static bool CanUndo => OldAppKeys.InForce(AppState.Settings.ViewerKeys()) && OldAppKeys.Read(AppState.Settings.Ui(OldAppKeys.BeforeUi)) != null;

    internal static void Use() {
        var now = AppState.Settings.ViewerKeys();
        AppState.Remember(OldAppKeys.BeforeUi, OldAppKeys.Write(now));
        AppState.ChangeKeys(OldAppKeys.Over(now));
    }

    internal static void GiveBack() {
        if (OldAppKeys.Read(AppState.Settings.Ui(OldAppKeys.BeforeUi)) is not { } before) return;
        AppState.ChangeKeys(before);
        AppState.Remember(OldAppKeys.BeforeUi, null);
    }

    void Fill() {
        var now = AppState.Settings.ViewerKeys();
        bool inForce = OldAppKeys.InForce(now), undo = inForce && OldAppKeys.Read(AppState.Settings.Ui(OldAppKeys.BeforeUi)) != null;
        string state = OldAppKeys.Write(now) + "|" + undo + "|" + L.Code;
        // Made again only when something is different: a button must not go away under the mouse that presses it.
        if (state == shown) return;
        shown = state;
        Children.Clear();
        Children.Add(OldAppParts.Words(17, bold: true).Text(OldAppTexts.KeysTitle));
        var then = OldAppKeys.Over(now);
        if (!inForce) {
            var body = OldAppParts.Words();
            body.Text = TextRules.KeepWords(OldAppTexts.KeysBody.Now);
            Children.Add(body);
            var rows = new StackPanel { Spacing = 5 };
            var head = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var how = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("78,22,86") };
            TextBlock first = Note(OldAppTexts.KeysNow.Now), then2 = Note(OldAppTexts.KeysThen.Now);
            first.HorizontalAlignment = HorizontalAlignment.Right;
            Avalonia.Controls.Grid.SetColumn(then2, 2);
            how.Children.AddRange([first, then2]);
            DockPanel.SetDock(how, Dock.Right);
            head.Children.Add(how);
            head.Children.Add(Note(OldAppTexts.KeysWhat.Now));
            rows.Children.Add(head);
            foreach (var (command, before, after) in OldAppKeys.Changes(now, then)) {
                var chips = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("78,22,86"), VerticalAlignment = VerticalAlignment.Center };
                var arrow = new TextBlock { Text = "→", FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                Border from = Chip(before), to = Chip(after);
                (from.HorizontalAlignment, to.HorizontalAlignment) = (HorizontalAlignment.Right, HorizontalAlignment.Left);
                Avalonia.Controls.Grid.SetColumn(arrow, 1);
                Avalonia.Controls.Grid.SetColumn(to, 2);
                chips.Children.AddRange([from, arrow, to]);
                DockPanel.SetDock(chips, Dock.Right);
                var name = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                    Text = TextRules.KeepWords(SkipSlots.NameOf(command, AppState.Settings)) };
                rows.Children.Add(new DockPanel { Children = { chips, name } });
            }
            Children.Add(new Border { Classes = { "inset" }, Child = rows });
        } else {
            var used = OldAppParts.Words();
            used.Text = TextRules.KeepWords(OldAppTexts.KeysUsed.Now);
            Children.Add(used);
        }
        var line = new WrapPanel { ItemSpacing = 12, LineSpacing = 6 };
        if (!inForce || undo) {
            var press = new Button { Classes = { "plain", "primary" }, Content = (undo ? OldAppTexts.KeysBack : OldAppTexts.KeysUse).Now };
            if (undo) ToolTip.SetTip(press, OldAppTexts.KeysBackTip.Now);
            press.Click += (_, _) => { pressing?.Invoke(); if (undo) GiveBack(); else Use(); };
            line.Children.Add(press);
        }
        var full = OldAppParts.Words(13, subtle: true);
        full.VerticalAlignment = VerticalAlignment.Center;
        full.Text = TextRules.KeepWords(OldAppTexts.KeysFull.Now);
        line.Children.Add(full);
        Children.Add(line);

        static TextBlock Note(string text) => new() { Text = text, FontSize = 12, Classes = { "subtle" } };
        static Border Chip(KeyChord key) {
            var chip = OptionsWindow.KeyChip(key.IsNone ? SkipTexts.NoKey.Now : KeyNames.Label(key));
            chip.MinWidth = 34;
            chip.VerticalAlignment = VerticalAlignment.Center;
            return chip;
        }
    }
}

/// <summary>Says once, when everything came over from the old app, what is different now.</summary>
public sealed class OldAppWindow : AppWindow {
    static OldAppWindow? open;
    internal static OldAppWindow? OpenForChecks => open;

    readonly ScrollViewer scroller;
    internal ScrollViewer ScrollerForChecks => scroller;

    /// <param name="activate">False: the program is not in front, and nothing of it may take the keyboard.</param>
    public static void Open(Catalog catalog, Window? owner, bool activate = true) {
        if (open != null) { if (activate) open.Activate(); return; }
        open = new OldAppWindow(catalog) { ShowActivated = activate };
        open.Closed += (_, _) => open = null;
        if (owner != null) { open.WindowStartupLocation = WindowStartupLocation.CenterOwner; open.Show(owner); } else open.Show();
    }

    OldAppWindow(Catalog catalog) : base(false) {
        Tx.Follow(this, w => w.Title = OldAppTexts.CardTitle.Now);
        SetBaseSize(660, 720, 380, 300);
        var page = new StackPanel { Spacing = 14, Margin = new Thickness(26, 18, 26, 20), MaxWidth = 680 };
        page.Children.Add(OldAppParts.Story());
        page.Children.Add(OldAppParts.LargeCoverTip(this));
        var came = OldAppParts.Card(OldAppParts.Came(catalog));
        page.Children.Add(came);
        page.Children.Add(OldAppParts.Card(new OldKeysPart()));
        scroller = new ScrollViewer { Classes = { "paper" }, Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var ok = new Button { Classes = { "plain", "primary" }, MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right };
        Tx.Follow(ok, b => b.Content = OldAppTexts.Ok.Now);
        ok.Click += (_, _) => Close();
        var footer = new Border {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 10, 20, 12),
            Child = ok,
        };
        footer[!Border.BorderBrushProperty] = footer.GetResourceObservable("Line").ToBinding();
        footer[!Border.BackgroundProperty] = footer.GetResourceObservable("Panel").ToBinding();
        DockPanel.SetDock(footer, Dock.Bottom);
        Body = new DockPanel { Children = { footer, scroller } };
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
    }
}

/// <summary>When something about bringing things over is said, and where: the line of the folder windows, the cards while it
/// goes on, and the window when it is done. Nothing opens over a video, or over another window somebody is at work in.</summary>
internal static class OldAppScreens {
    // "" (never pressed), "wait" (pressed, and what is different now not shown yet), "done".
    const string GuideUi = "oldGuide", OfferOffUi = "oldOfferOff";
    static Catalog? followed;
    static bool looked, waits;

    /// <summary>Does the folder window have the line?</summary>
    public static bool Offers(Catalog catalog) => catalog.OldAppCan && !catalog.OldAppRan && !AppState.Settings.UiFlag(OfferOffUi);
    /// <summary>Is there anything to show about it at all?</summary>
    public static bool Any(Catalog? catalog) => catalog != null && (catalog.OldAppThere || catalog.OldAppRan);
    public static void OfferOff() => AppState.Remember(OfferOffUi, "1");

    public static void Follow(Catalog catalog) {
        if (ReferenceEquals(followed, catalog)) return;
        if (followed != null) { followed.OldAppEnded -= Ended; followed.OldAppChanged -= Looked; }
        (followed, looked, waits) = (catalog, false, false);
        catalog.OldAppEnded += Ended;
        catalog.OldAppChanged += Looked;
    }

    public static void Begin(Catalog catalog) {
        if (!catalog.OldAppCan || catalog.OldAppRunning) return;
        if (AppState.Settings.Ui(GuideUi) != "done") AppState.Remember(GuideUi, "wait");
        _ = catalog.BringOldApp();
        Say(new Notice(OldAppTexts.Started.Now, OldAppTexts.StartedBody.Now, NoticeKind.Busy) { Seconds = 6 });
    }

    public static void Stop(Catalog catalog) {
        if (JobOf(catalog) is { } job) catalog.Jobs.Cancel(job.Id);
    }

    /// <summary>The bringing over in the list of work (whatever language it was begun in).</summary>
    public static JobInfo? JobOf(Catalog catalog) =>
        catalog.Jobs.Snapshot().FirstOrDefault(j => j.IsOpen && (j.Title == OldAppTexts.Job.Ko || j.Title == OldAppTexts.Job.En));

    static void Say(Notice notice) => FolderWindows.Front?.Notices.Show(notice);

    static void ShowGuide(bool done = true) {
        if (followed is not { } catalog || FolderWindows.Front is not { } window) return;
        if (done) AppState.Remember(GuideUi, "done");
        OldAppWindow.Open(catalog, window, AppWindow.Up.Any(w => w.IsActive));
    }

    static NoticeAction SeeGuide => new(OldAppTexts.See.Now, () => ShowGuide());

    static async void Ended(OldAppReport report) {
        if (followed is not { } catalog) return;
        try {
            if (report.Stopped) {
                Say(new Notice(OldAppTexts.StoppedNotice.Now, OldAppTexts.StoppedBody.Now) { Seconds = 6, Actions = [new NoticeAction(OldAppTexts.GoOn.Now, () => Begin(catalog))] });
                return;
            }
            // (A card that says it waits already: it is said once.)
            if (AppState.Settings.Ui(GuideUi) == "wait" && !report.ByItself && !waits) {
                var (covers, files, tags, folders) = await catalog.CountOldApp();
                if (covers + files + tags + folders + report.Left.Count == 0) Say(new Notice(OldAppTexts.NothingNew.Now));
                // Only folder windows are up: it opens. Else a card waits in the folder window, and nothing is covered.
                else if (AppWindow.Up.All(w => w is FolderWindow)) ShowGuide();
                else Waits();
                return;
            }
            if (report.Any) {
                var parts = new List<string>();
                if (report.Covers > 0) parts.Add(OldAppTexts.CameCovers.Format(report.Covers));
                if (report.Files > 0) parts.Add(OldAppTexts.CameFiles.Format(report.Files));
                if (report.Tags > 0) parts.Add(OldAppTexts.CameTags.Format(report.Tags));
                if (report.Folders > 0) parts.Add(OldAppTexts.CameFolders.Format(report.Folders));
                Say(new Notice(OldAppTexts.MoreCame.Now, string.Join(", ", parts), NoticeKind.Done) { Seconds = 6, Actions = [SeeGuide] });
            } else if (!report.ByItself) Say(new Notice(OldAppTexts.NothingNew.Now));
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    static void Waits() {
        waits = true;
        Say(new Notice(OldAppTexts.AllCame.Now, OldAppTexts.GuideTitle.Now + ".", NoticeKind.Done) { Seconds = 6, Stays = false, Actions = [SeeGuide] });
    }

    // At a start: it was done the last time, and what is different now was not shown any more (the program was closed).
    static void Looked() {
        if (looked || followed is not { } catalog) return;
        looked = true;
        if (catalog.OldAppRan && !catalog.OldAppRunning && !catalog.OldAppStopped && AppState.Settings.Ui(GuideUi) == "wait") {
            AppState.Remember(GuideUi, "done");
            Waits();
        }
    }
}
