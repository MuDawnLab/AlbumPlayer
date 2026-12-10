using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The subtitle explorer: the lines of the subtitle file that goes with the video, to find a scene by what is
/// said, to move the whole subtitle so it fits the picture, and to fix a line. Its rules are the old app's: one
/// click only selects (the video stays where it is), a double click goes to that scene, the list does not scroll
/// by itself while the video is paused, and Space, D, F and the arrow keys still belong to the video.
/// Nothing is written to the subtitle file until [Save]; the very first version of the file is kept aside.
/// </summary>
public sealed class SubtitleExplorerWindow : AppWindow {
    sealed class Row(SubtitleCue cue, string time, string text) {
        public SubtitleCue Cue { get; } = cue;
        public string Time { get; } = time;
        public string Text { get; } = text;
        /// <summary>The time written for this row on screen right now (a row out of sight has none).</summary>
        public TextBlock? Mark;
        /// <summary>The text written for this row on screen right now (a row out of sight has none).</summary>
        public TextBlock? Body;
    }

    // The line being said right now (marked in the list); which line is chosen is another matter.
    Row? nowRow;

    void ShowNow(Row row, bool on) {
        if (row.Mark is not { } mark) return;
        mark.Text = (on ? "▶ " : "") + row.Time;
        mark.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        if (on) mark.Classes.Remove("subtle"); else if (!mark.Classes.Contains("subtle")) mark.Classes.Add("subtle");
    }

    // A line starts when its time and the shift the subtitles are shown with have both passed.
    void GoTo(Row row) => viewer.Engine?.Seek(Math.Max(0, row.Cue.StartMs + viewer.Status.SubtitleDelay * 1000));

    readonly ViewerWindow viewer;
    readonly ListBox list = new() { Classes = { "tree" } };
    readonly TextBox search = new() { Classes = { "plain" }, Width = 190 };
    readonly TextBlock info = new() { FontSize = 12, Classes = { "subtle" }, Margin = new Thickness(10, 4, 10, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock aiSubInfo = new() { FontSize = 11.5, Classes = { "subtle" }, Margin = new Thickness(10, 2, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
    readonly TextBlock empty = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 420, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 21, Classes = { "subtle" } };
    readonly StackPanel emptyPanel = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), IsVisible = false };
    readonly WrapPanel emptyActions = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Button emptyOpenBtn, emptyAiGenBtn;
    readonly Button jumpNow, sync, syncMore, undo, save, edit, visible, open, language, aiGenSub, aiSub, fontSmaller, fontLarger;
    readonly StackPanel fontRow;
    readonly TextBox fontSizeBox = new() { Classes = { "number" }, Width = 42, MinWidth = 0, MinHeight = 26, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 2, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    int fontSize;
    bool sttBusy, aiSubBusy;
    readonly StackPanel editor = new() { IsVisible = false, Margin = new Thickness(8, 4, 8, 4), Spacing = 4 };
    readonly TextBox editBox = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 54, MaxHeight = 120 };
    readonly DockPanel confirm = new() { IsVisible = false, Margin = new Thickness(8, 4, 8, 4) };
    readonly TextBlock confirmText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    readonly StackPanel confirmButtons = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    SubtitleFile? shown;
    int shownVersion = -1;
    string shownSearch = "", shownGroup = "";
    List<Row> rows = new();
    SubtitleCue? editing;
    bool gone;

    public SubtitleExplorerWindow(ViewerWindow viewer) : base(false) {
        this.viewer = viewer;
        Title = ViewerTexts.SubtitleExplorer.Now;
        SetBaseSize(520, 620, 360, 300);
        Place();

        fontSize = AppState.Settings.Get(AppSettings.SubtitleExplorerFontSize);
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2), ItemSpacing = 4, LineSpacing = 4 };
        jumpNow = Tool(ViewerTexts.SubtitleNow, JumpToCurrent, ViewerTexts.SubtitleNowTip);
        sync = Tool(ViewerTexts.SyncToLine, () => Sync(false), ViewerTexts.SyncTip);
        syncMore = Tool("▾", OpenSyncMenu);
        ToolTip.SetTip(syncMore, TextRules.KeepWords(L.P("싱크를 세부적으로 조절하거나 되돌리는 메뉴를 열어요", "Open more subtitle sync options")));
        undo = Tool(ViewerTexts.Undo, () => viewer.Engine?.EditSubtitle((file, _) => file.Undo()));
        ToolTip.SetTip(undo, TextRules.KeepWords(L.P("방금 바꾼 자막 내용이나 시간 이동을 되돌려요", "Undo the last subtitle edit or timing shift")));
        save = Tool(ViewerTexts.Save, () => Save(false, null), ViewerTexts.SaveTip);
        edit = Tool(ViewerTexts.EditLine, BeginEdit);
        ToolTip.SetTip(edit, TextRules.KeepWords(L.P("선택한 자막 줄의 글자를 수정해요", "Edit the text of the selected subtitle line")));
        visible = Tool("", () => viewer.Run("subtitlesShow"));
        ToolTip.SetTip(visible, TextRules.KeepWords(L.P("영상 화면에 자막을 보이거나 숨겨요", "Show or hide subtitles on the video")));
        open = Tool(ViewerTexts.OpenSubtitleFile, ChooseFile);
        ToolTip.SetTip(open, TextRules.KeepWords(L.P("다른 .srt·.ass·.vtt 자막 파일을 열어요", "Open another .srt, .ass, or .vtt subtitle file")));
        language = Tool("", OpenLanguages);
        ToolTip.SetTip(language, TextRules.KeepWords(L.P("자막 파일에 들어 있는 다른 언어 트랙을 골라요", "Switch to another language track in this subtitle file")));
        aiGenSub = Tool(AiConnectTexts.SttExplorerButton, StartGenerateSubtitles, AiConnectTexts.SttMenuTip);
        aiSub = Tool(AiConnectTexts.SubButton, OpenAiSubtitleMenu, AiConnectTexts.SubTip);
        foreach (var button in new[] { jumpNow, sync, syncMore, undo, save, edit, visible, open, language, aiGenSub, aiSub }) bar.Children.Add(button);
        search.PlaceholderText = ViewerTexts.SubtitleSearch.Now;
        search.TextChanged += (_, _) => Fill(viewer.Status);
        search.KeyDown += (_, e) => { if (e.Key == Key.Escape) { search.Text = ""; list.Focus(); e.Handled = true; } else if (e.Key is Key.Enter or Key.Down) { list.Focus(); e.Handled = true; } };
        bar.Children.Add(search);

        fontSmaller = Tool(ViewerTexts.SubtitleFontSmaller, () => ApplyFontSize(fontSize - 1, save: true), ViewerTexts.SubtitleFontSmallerTip);
        fontLarger = Tool(ViewerTexts.SubtitleFontLarger, () => ApplyFontSize(fontSize + 1, save: true), ViewerTexts.SubtitleFontLargerTip);
        fontSmaller.Padding = fontLarger.Padding = new Thickness(7, 3, 7, 4);
        fontSizeBox.Text = fontSize.ToString(CultureInfo.InvariantCulture);
        ToolTip.SetTip(fontSizeBox, TextRules.KeepWords(ViewerTexts.SubtitleFontSizeTip.Now));
        fontSizeBox.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { CommitFontSizeBox(); list.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { fontSizeBox.Text = fontSize.ToString(CultureInfo.InvariantCulture); list.Focus(); e.Handled = true; }
        };
        fontSizeBox.LostFocus += (_, _) => CommitFontSizeBox();
        fontSizeBox.AddHandler(PointerWheelChangedEvent, (_, e) => {
            if (Math.Abs(e.Delta.Y) < 0.01) return;
            ApplyFontSize(fontSize + (e.Delta.Y > 0 ? 1 : -1), save: true);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        fontRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { fontSmaller, fontSizeBox, fontLarger } };
        bar.Children.Add(fontRow);
        editBox.FontSize = Math.Clamp(fontSize, 12, 22);
        fontSmaller.IsEnabled = fontSize > AppSettings.SubtitleExplorerFontSize.Min;
        fontLarger.IsEnabled = fontSize < AppSettings.SubtitleExplorerFontSize.Max;

        list.ItemTemplate = new FuncDataTemplate<Row>((row, _) => {
            var line = new DockPanel { Margin = new Thickness(2, 3, 6, 3) };
            var time = new TextBlock { Text = row?.Time ?? "", Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            DockPanel.SetDock(time, Dock.Left);
            line.Children.Add(time);
            var body = new TextBlock { Text = row?.Text ?? "", TextWrapping = TextWrapping.Wrap };
            StyleRow(time, body);
            if (row != null) { row.Mark = time; row.Body = body; ShowNow(row, ReferenceEquals(row, nowRow)); }
            line.Children.Add(body);
            return line;
        });
        list.AddHandler(PointerWheelChangedEvent, (_, e) => {
            if ((e.KeyModifiers & KeyModifiers.Control) == 0 || Math.Abs(e.Delta.Y) < 0.01) return;
            ApplyFontSize(fontSize + (e.Delta.Y > 0 ? 1 : -1), save: true);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // One click only selects; a double click goes to that scene.
        list.DoubleTapped += (_, _) => { if (list.SelectedItem is Row row) GoTo(row); };
        list.SelectionChanged += (_, _) => Buttons(viewer.Status);

        var applyEdit = new Button { Classes = { "plain" }, Content = ViewerTexts.Apply.Now };
        var cancelEdit = new Button { Classes = { "plain" }, Content = ViewerTexts.Cancel.Now };
        applyEdit.Click += (_, _) => EndEdit(true);
        cancelEdit.Click += (_, _) => EndEdit(false);
        editBox.KeyDown += (_, e) => {
            if (e.Key == Key.Escape) { EndEdit(false); e.Handled = true; }
            else if (e.Key == Key.Enter && (e.KeyModifiers & KeyModifiers.Control) != 0) { EndEdit(true); e.Handled = true; }
        };
        editor.Children.Add(editBox);
        var editBar = new DockPanel { LastChildFill = true };
        var editBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { cancelEdit, applyEdit } };
        DockPanel.SetDock(editBtns, Dock.Right);
        editBar.Children.Add(editBtns);
        editBar.Children.Add(new TextBlock {
            Text = L.P("Ctrl+Enter로 적용 · Esc로 취소", "Ctrl+Enter to apply · Esc to cancel"),
            FontSize = 11.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 8, 0),
        });
        editor.Children.Add(editBar);

        DockPanel.SetDock(confirmButtons, Dock.Right);
        confirm.Children.Add(confirmButtons);
        confirm.Children.Add(confirmText);

        var whole = new DockPanel();
        var line1 = new Border { Height = 1 };
        line1[!Border.BackgroundProperty] = line1.GetResourceObservable("Line").ToBinding();
        foreach (var (control, dock) in new (Control, Dock)[] { (bar, Dock.Top), (line1, Dock.Top), (info, Dock.Bottom), (aiSubInfo, Dock.Bottom), (confirm, Dock.Bottom), (editor, Dock.Bottom) }) {
            DockPanel.SetDock(control, dock);
            whole.Children.Add(control);
        }
        emptyOpenBtn = new Button { Classes = { "plain" }, Content = ViewerTexts.OpenSubtitleFile.Now, MinHeight = 30, Padding = new Thickness(12, 3) };
        emptyOpenBtn.Click += (_, _) => ChooseFile();
        emptyAiGenBtn = new Button { Classes = { "plain", "chosen" }, Content = L.P("AI로 자막 만들기", "Generate subtitles with AI"), MinHeight = 30, Padding = new Thickness(12, 3) };
        emptyAiGenBtn.Click += (_, _) => StartGenerateSubtitles();
        emptyActions.Children.Add(emptyOpenBtn);
        emptyActions.Children.Add(emptyAiGenBtn);
        emptyPanel.Children.Add(empty);
        emptyPanel.Children.Add(emptyActions);

        var middle = new Panel();
        middle.Children.Add(list);
        middle.Children.Add(emptyPanel);
        whole.Children.Add(middle);
        Body = whole;

        viewer.StatusChanged += Refresh;
        AppState.SettingsChanged += RefreshSettingsFromAnyThread;
        AiConnectionNotice.Changed += RefreshAiLabelFromAnyThread;
        Closing += (_, _) => RememberPlace();
        Closed += (_, _) => {
            gone = true;
            viewer.StatusChanged -= Refresh;
            AppState.SettingsChanged -= RefreshSettingsFromAnyThread;
            AiConnectionNotice.Changed -= RefreshAiLabelFromAnyThread;
        };
        RefreshAiLabel();
        Refresh(viewer.Status);
    }

    // ----- where the window is -----

    // Where it was left and how big, for every large view (the old app's SubtitleBounds): "x,y,width,height" in pixels of the
    // screen. Left on a monitor that is no longer there, or never opened before: at the right of the large view, a little
    // below its top, so the middle of the video stays free (the old app's Place).
    void Place() {
        WindowStartupLocation = WindowStartupLocation.Manual;
        var inv = CultureInfo.InvariantCulture;
        string[] parts = AppState.Settings.Ui("subtitlePlace", "").Split(',');
        if (parts.Length == 4 && int.TryParse(parts[0], NumberStyles.Integer, inv, out int x) && int.TryParse(parts[1], NumberStyles.Integer, inv, out int y) &&
            int.TryParse(parts[2], NumberStyles.Integer, inv, out int wide) && int.TryParse(parts[3], NumberStyles.Integer, inv, out int tall) && wide >= 100 && tall >= 100) {
            // (Its title bar has to be on a monitor, or nobody could take hold of it.)
            var top = new PixelRect(x, y, wide, 40);
            if (viewer.Screens.All.FirstOrDefault(s => s.WorkingArea.Intersects(top)) is { } kept) {
                Position = new PixelPoint(x, y);
                Width = Math.Max(MinWidth, wide / kept.Scaling);
                Height = Math.Max(MinHeight, tall / kept.Scaling);
                return;
            }
        }
        var screen = viewer.Screens.ScreenFromWindow(viewer) ?? viewer.Screens.Primary;
        if (screen == null) { WindowStartupLocation = WindowStartupLocation.CenterOwner; return; }
        var area = screen.WorkingArea;
        int w = (int)Math.Ceiling(Width * screen.Scaling), h = (int)Math.Ceiling(Height * screen.Scaling), edge = (int)Math.Round(16 * screen.Scaling), down = (int)Math.Round(48 * screen.Scaling);
        bool room = viewer.WindowState == WindowState.Normal;
        int right = room ? viewer.Position.X + (int)Math.Ceiling(viewer.ClientSize.Width * screen.Scaling) : area.Right;
        Position = new PixelPoint(Math.Max(area.X, Math.Min(right - w - edge, area.Right - w)), Math.Max(area.Y, Math.Min((room ? viewer.Position.Y : area.Y) + down, area.Bottom - h)));
    }

    void RememberPlace() {
        if (WindowState != WindowState.Normal || !IsVisible) return;
        var size = PixelSize.FromSize(ClientSize, RenderScaling);
        AppState.Remember("subtitlePlace", string.Create(CultureInfo.InvariantCulture, $"{Position.X},{Position.Y},{size.Width},{size.Height}"));
    }

    static Button Tool(LocalText text, Action click, LocalText? tip = null) {
        var button = Tool(text.Now, click);
        if (tip != null) ToolTip.SetTip(button, TextRules.KeepWords(tip.Now));
        return button;
    }

    static Button Tool(string text, Action click) {
        var button = new Button { Classes = { "plain" }, Content = text, Focusable = false, MinWidth = 0, Padding = new Thickness(9, 3, 9, 4), FontSize = 12.5 };
        button.Click += (_, _) => click();
        return button;
    }

    static string Stamp(int ms) => TimeText.Stamp(Math.Max(0, ms))[..8] + (ms < 0 ? "  −" : "");

    void Refresh(ViewerStatus status) {
        if (gone) return;
        Fill(status);
        Buttons(status);
        if (confirm.IsVisible && confirmFile != null && !ReferenceEquals(status.Subtitle, confirmFile)) HideConfirm();
        // The line being said is marked, and while the video plays it is kept in sight. Which line is chosen stays
        // the person's: [Sync to the chosen line] has to act on the line they picked, not on the one being said.
        // A line that is over is no longer "being said"; paused, the list stays where the person left it.
        Row? now = null;
        if (status.Motion && rows.Count > 0) {
            double at = status.PositionMs - status.SubtitleDelay * 1000;
            int last = rows.FindLastIndex(r => r.Cue.StartMs <= at);
            for (int i = last; i >= 0 && i >= last - 3; i--) if (rows[i].Cue.EndMs > at) { now = rows[i]; break; }
        }
        if (!ReferenceEquals(now, nowRow)) {
            if (nowRow != null) ShowNow(nowRow, false);
            nowRow = now;
            if (now != null) ShowNow(now, true);
        }
        if (now != null && !status.Paused && !list.IsPointerOver && editing == null && (search.Text ?? "").Length == 0) list.ScrollIntoView(now);
    }

    void Fill(ViewerStatus status) {
        var file = status.Subtitle;
        string wanted = (search.Text ?? "").Trim(), group = file?.ActiveGroup ?? "";
        if (ReferenceEquals(file, shown) && status.SubtitleVersion == shownVersion && wanted == shownSearch && group == shownGroup) return;
        var keep = (list.SelectedItem as Row)?.Cue;
        // The same subtitle with a line changed or its times moved: the list stays where it was scrolled to (the old app's
        // Fill(keepChoice)). Another file, another language or another search starts at the top.
        Vector? scrolled = ReferenceEquals(file, shown) && wanted == shownSearch && group == shownGroup ? list.Scroll?.Offset : null;
        shown = file;
        shownVersion = status.SubtitleVersion;
        shownSearch = wanted;
        shownGroup = group;
        nowRow = null;
        rows = file == null ? new List<Row>() : file.Cues.OrderBy(c => c.StartMs)
            .Where(c => wanted.Length == 0 || c.Text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase))
            .Select(c => new Row(c, Stamp(c.StartMs), c.Text.Replace("\n", "  ⏎  "))).ToList();
        list.ItemsSource = rows;
        if (keep != null) { int at = rows.FindIndex(r => ReferenceEquals(r.Cue, keep)); if (at >= 0) list.SelectedIndex = at; }
        if (scrolled is { } offset && offset.Y > 0) {
            var filled = rows;
            void Back() { if (!gone && ReferenceEquals(rows, filled) && list.Scroll is { } scroll) scroll.Offset = new Vector(scroll.Offset.X, Math.Min(offset.Y, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height))); }
            // (At once, so the top of the list is never seen in between; and once more when the new rows are laid out.)
            list.UpdateLayout();
            Back();
            Dispatcher.UIThread.Post(Back, DispatcherPriority.Loaded);
        }
        emptyPanel.IsVisible = rows.Count == 0;
        emptyActions.IsVisible = file == null && status.Motion;
        empty.Text = TextRules.KeepWords((file == null ? status.HasOwnSubtitle ? ViewerTexts.SubtitleOwn : ViewerTexts.SubtitleNoFile : ViewerTexts.SubtitleNoMatch).Now);
        if (file == null) { info.Text = ""; Title = ViewerTexts.SubtitleExplorer.Now; return; }
        string moved = file.MovedMs != 0 ? " · " + ViewerTexts.SubtitleMoved.Format(file.MovedMs / 1000.0) : "";
        info.Text = PathText.NameOf(file.Path) + " · " + ViewerTexts.SubtitleLines.Format(rows.Count.ToString("N0", L.Culture)) + moved + (file.Dirty ? " · " + ViewerTexts.NotSavedYet.Now : "");
        Title = (file.Dirty ? "• " : "") + ViewerTexts.SubtitleExplorer.Now;
    }

    void Buttons(ViewerStatus status) {
        var file = status.Subtitle;
        bool has = file != null, chosen = has && list.SelectedItem is Row;
        // Stage 1 (no subtitle file loaded): show only [Open subtitle file] and [Generate with AI] (plus toggle visibility if embedded subtitle exists).
        // Stage 2 (subtitle file loaded): reveal navigation, sync, edit, save, translate, search, and font size tools.
        jumpNow.IsVisible = sync.IsVisible = syncMore.IsVisible = undo.IsVisible = save.IsVisible = edit.IsVisible = aiSub.IsVisible = search.IsVisible = fontRow.IsVisible = has;
        visible.IsVisible = has || status.HasOwnSubtitle;
        jumpNow.IsEnabled = status.Motion && has;
        sync.IsEnabled = syncMore.IsEnabled = edit.IsEnabled = chosen;
        undo.IsEnabled = file?.CanUndo == true;
        save.IsEnabled = file?.Dirty == true;
        visible.Content = (status.SubtitlesVisible ? ViewerTexts.HideSubtitles : ViewerTexts.ShowSubtitles).Now;
        visible.IsEnabled = has || status.HasOwnSubtitle;
        open.IsEnabled = emptyOpenBtn.IsEnabled = status.Motion;
        aiGenSub.IsEnabled = emptyAiGenBtn.IsEnabled = status.Motion && !sttBusy;
        aiSub.IsEnabled = has && !aiSubBusy;
        language.IsVisible = file is { Groups.Count: > 1 };
        if (file != null && language.IsVisible) language.Content = file.GroupLabel(file.ActiveGroup) + "  ▾";
    }

    void StyleRow(TextBlock time, TextBlock body) {
        double bodySize = fontSize;
        body.FontSize = bodySize;
        body.LineHeight = Math.Round(bodySize * 1.48);
        time.FontSize = Math.Max(10, Math.Round(bodySize * 0.86));
        time.Width = Math.Max(78, Math.Round(bodySize * 6.6));
    }

    void ApplyFontSize(int size, bool save) {
        int clamped = AppSettings.SubtitleExplorerFontSize.Clamp(size);
        fontSizeBox.Text = clamped.ToString(CultureInfo.InvariantCulture);
        fontSmaller.IsEnabled = clamped > AppSettings.SubtitleExplorerFontSize.Min;
        fontLarger.IsEnabled = clamped < AppSettings.SubtitleExplorerFontSize.Max;
        editBox.FontSize = Math.Clamp(clamped, 12, 22);
        if (clamped == fontSize) return;
        fontSize = clamped;
        if (save) AppState.Change(AppSettings.SubtitleExplorerFontSize, clamped);
        foreach (var r in rows) {
            if (r.Mark != null && r.Body != null) StyleRow(r.Mark, r.Body);
        }
        list.InvalidateMeasure();
    }

    void CommitFontSizeBox() {
        if (int.TryParse((fontSizeBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            ApplyFontSize(parsed, save: true);
        else
            fontSizeBox.Text = fontSize.ToString(CultureInfo.InvariantCulture);
    }

    void JumpToCurrent() {
        var status = viewer.Status;
        if (!status.Motion || status.Subtitle is not { } file) return;
        var ordered = file.Cues.OrderBy(c => c.StartMs).ToList();
        if (ordered.Count == 0) return;

        double at = status.PositionMs - status.SubtitleDelay * 1000;
        SubtitleCue? activeCue = null;
        int last = ordered.FindLastIndex(c => c.StartMs <= at);
        for (int i = last; i >= 0 && i >= last - 3; i--) {
            if (ordered[i].EndMs > at) { activeCue = ordered[i]; break; }
        }
        SubtitleCue targetCue = activeCue ?? (last >= 0 ? ordered[last] : ordered[0]);

        bool clearedSearch = false;
        Row? target = rows.FirstOrDefault(r => ReferenceEquals(r.Cue, targetCue));
        if (target == null && !string.IsNullOrEmpty(search.Text)) {
            search.Text = "";
            Fill(status);
            clearedSearch = true;
            target = rows.FirstOrDefault(r => ReferenceEquals(r.Cue, targetCue));
        }
        if (target == null) return;

        if (!ReferenceEquals(target, nowRow)) {
            if (nowRow != null) ShowNow(nowRow, false);
            nowRow = target;
            ShowNow(target, true);
        }
        list.SelectedItem = target;
        list.ScrollIntoView(target);
        if (clearedSearch) {
            var targetRef = target;
            Dispatcher.UIThread.Post(() => {
                if (!gone && ReferenceEquals(list.SelectedItem, targetRef)) {
                    list.ScrollIntoView(targetRef);
                    if (ReferenceEquals(nowRow, targetRef)) ShowNow(targetRef, true);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    // The chosen line starts at the scene on screen: the whole subtitle moves with it, or only this line and after.
    void Sync(bool onlyFromHere) {
        if (list.SelectedItem is not Row row) return;
        var cue = row.Cue;
        viewer.Engine?.EditSubtitle((file, now) => file.SyncTo(cue, now, onlyFromHere));
    }

    void OpenSyncMenu() {
        var rowsHere = new StackPanel { MinWidth = 200 };
        var flyout = new Flyout { Content = rowsHere, Placement = PlacementMode.BottomEdgeAlignedLeft };
        rowsHere.Children.Add(Folder.Icons.Row(ViewerTexts.MoveAll.Now, () => { flyout.Hide(); Sync(false); }, withMarkColumn: false));
        rowsHere.Children.Add(Folder.Icons.Row(ViewerTexts.MoveAfter.Now, () => { flyout.Hide(); Sync(true); }, withMarkColumn: false));
        flyout.ShowAt(syncMore);
    }

    void OpenLanguages() {
        if (viewer.Status.Subtitle is not { } file) return;
        var rowsHere = new StackPanel { MinWidth = 160 };
        var flyout = new Flyout { Content = rowsHere, Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (string group in file.Groups) {
            string chosen = group;
            rowsHere.Children.Add(Folder.Icons.Row(file.GroupLabel(group), () => { flyout.Hide(); viewer.Engine?.EditSubtitle((f, _) => f.ActiveGroup = chosen); }, marked: group == file.ActiveGroup));
        }
        flyout.ShowAt(language);
    }

    void BeginEdit() {
        if (list.SelectedItem is not Row row) return;
        editing = row.Cue;
        editBox.Text = row.Cue.Text;
        editor.IsVisible = true;
        Layouts.Renew(editor);
        Dispatcher.UIThread.Post(() => { editBox.Focus(); editBox.SelectAll(); }, DispatcherPriority.Input);
    }

    void EndEdit(bool apply) {
        var cue = editing;
        editing = null;
        editor.IsVisible = false;
        string text = editBox.Text ?? "";
        if (apply && cue != null) viewer.Engine?.EditSubtitle((file, _) => file.SetText(cue, text));
        list.Focus();
    }

    /// <summary>Writes the subtitle over its file (behind); <paramref name="then"/> runs once it is saved.</summary>
    void Save(bool evenIfChanged, Action? then, SubtitleFile? only = null, bool evenEarly = false) {
        var engine = viewer.Engine;
        var file = only ?? viewer.Status.Subtitle;
        // An answer given for one file is not used on another opened meanwhile; with no subtitle there is nothing to save.
        if (engine == null || file == null || !ReferenceEquals(file, viewer.Status.Subtitle)) { HideConfirm(); return; }
        // Nothing changed (Ctrl+S once more): nothing is written, and nothing is said to have been.
        if (!viewer.Status.SubtitleDirty) { HideConfirm(); then?.Invoke(); return; }
        engine.SaveSubtitle(evenIfChanged, evenEarly, file, problem => Dispatcher.UIThread.Post(() => {
            if (gone) return;
            if (problem == null) { viewer.Say(ViewerTexts.SubtitleSaved.Now); HideConfirm(); then?.Invoke(); return; }
            if (problem == "gone") { HideConfirm(); return; }
            if (problem == "early") {
                Ask(ViewerTexts.SubtitleEarly.Format(file.LinesBeforeZero), (ViewerTexts.SaveAnyway.Now, () => Save(evenIfChanged, then, file, true)), (ViewerTexts.Cancel.Now, HideConfirm));
                confirmFile = file;
                return;
            }
            if (problem == "changed") {
                Ask(ViewerTexts.SubtitleChangedOutside.Now, (ViewerTexts.Overwrite.Now, () => Save(true, then, file, evenEarly)), (ViewerTexts.Cancel.Now, HideConfirm));
                confirmFile = file;
                return;
            }
            Ask(problem == "characters" ? ViewerTexts.SubtitleBadCharacters.Now : ViewerTexts.SubtitleSaveFailed.Now + " · " + problem, (ViewerTexts.Close.Now, HideConfirm));
        }));
    }

    // A question asked inside this window, in a strip above the bottom line (no box pops up over the video).
    // The subtitle a question in the strip is about: when another one is opened, the question goes.
    SubtitleFile? confirmFile;

    void Ask(string text, params (string Label, Action Run)[] answers) {
        confirmFile = null;
        confirmText.Text = TextRules.KeepWords(text);
        confirmButtons.Children.Clear();
        foreach (var (label, run) in answers) {
            var button = new Button { Classes = { "plain" }, Content = label };
            button.Click += (_, _) => run();
            confirmButtons.Children.Add(button);
        }
        confirm.IsVisible = true;
        Layouts.Renew(confirm);
    }

    void HideConfirm() { confirm.IsVisible = false; confirmFile = null; }

    internal void OpenAiMenuFromViewer() => Dispatcher.UIThread.Post(OpenAiSubtitleMenu, DispatcherPriority.Loaded);

    void StartGenerateSubtitles() {
        if (!viewer.Status.Motion || sttBusy) return;
        if (!AlbumPlayer.Windows.SttClient.IsAnyReady(AppState.Settings, AppState.Paths)) {
            Ask(AiConnectTexts.SttNeedKey.Now,
                (AiConnectTexts.OpenSettings.Now, () => { HideConfirm(); Windows.OptionsWindow.Open(this, "ai.stt", AppSettings.SttProvider.Key); }),
                (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        viewer.StartGenerateSubtitles(
            onExplorerProgress: msg => {
                if (!gone && sttBusy) confirmText.Text = TextRules.KeepWords(msg);
            },
            onExplorerDone: outcome => {
                if (gone) return;
                sttBusy = false;
                Buttons(viewer.Status);
                if (outcome.Ok && outcome.SrtPath != null) {
                    Ask(AiConnectTexts.SttDone.Format(PathText.NameOf(outcome.SrtPath)), (ViewerTexts.Close.Now, HideConfirm));
                } else if (outcome.SrtPath != null && !string.IsNullOrWhiteSpace(outcome.Error)) {
                    Ask(outcome.Error, (ViewerTexts.Close.Now, HideConfirm));
                } else if (outcome.Cancelled) {
                    Ask(AiConnectTexts.SttCancelled.Now, (ViewerTexts.Close.Now, HideConfirm));
                } else if (!string.IsNullOrWhiteSpace(outcome.Error)) {
                    Ask(outcome.Error, (ViewerTexts.Close.Now, HideConfirm));
                }
            },
            dialogOwner: this,
            onStarted: () => {
                if (gone) return;
                sttBusy = true;
                Buttons(viewer.Status);
                Ask(AiConnectTexts.SttExtracting.Now, (ViewerTexts.Close.Now, HideConfirm));
            });
    }

    void RefreshSettingsFromAnyThread() => Dispatcher.UIThread.Post(() => {
        if (gone) return;
        RefreshAiLabel();
        int next = AppState.Settings.Get(AppSettings.SubtitleExplorerFontSize);
        if (next != fontSize) ApplyFontSize(next, save: false);
    });

    void RefreshAiLabelFromAnyThread() => Dispatcher.UIThread.Post(RefreshAiLabel);

    void RefreshAiLabel() {
        if (gone) return;
        if (AlbumPlayer.Windows.AiClient.IsSubtitleReady(AppState.Settings, AppState.Paths)) {
            string summary = AlbumPlayer.Windows.AiClient.SubtitleDisplaySummary(AppState.Settings, AppState.Paths);
            if (!string.IsNullOrWhiteSpace(summary)) {
                aiSubInfo.Text = AiConnectTexts.SubAiCurrentLabel.Format(summary);
                aiSubInfo.IsVisible = true;
                return;
            }
        }
        aiSubInfo.Text = "";
        aiSubInfo.IsVisible = false;
    }

    void OpenAiSubtitleMenu() {
        if (viewer.Status.Subtitle is not { } subFile || aiSubBusy) return;
        if (viewer.Catalog.IsTranslatingSubtitle(subFile.Path)) {
            Ask(AiConnectTexts.SubAlreadyTranslating.Now,
                (WorkTexts.OpenQueue.Now, () => Windows.QueueWindow.Show(viewer.Catalog, this, true)),
                (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        if (!AlbumPlayer.Windows.AiClient.IsSubtitleReady(AppState.Settings, AppState.Paths)) {
            Ask(AiConnectTexts.SubNeedAi.Now,
                (AiConnectTexts.OpenSettings.Now, () => { HideConfirm(); Windows.OptionsWindow.Open(this, "ai.chat", AppSettings.SubAiProvider.Key); }),
                (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        var menu = new StackPanel { MinWidth = 230 };
        string summary = AlbumPlayer.Windows.AiClient.SubtitleDisplaySummary(AppState.Settings, AppState.Paths);
        if (!string.IsNullOrWhiteSpace(summary)) {
            menu.Children.Add(new TextBlock {
                Text = AiConnectTexts.SubAiCurrentLabel.Format(summary),
                FontSize = 11.5,
                Classes = { "subtle" },
                Margin = new Thickness(10, 6, 10, 4),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var sep = new Border { Height = 1, Margin = new Thickness(6, 2, 6, 4) };
            sep[!Border.BackgroundProperty] = sep.GetResourceObservable("Line").ToBinding();
            menu.Children.Add(sep);
        }
        var flyout = new Flyout { Content = menu, Placement = PlacementMode.BottomEdgeAlignedLeft };
        menu.Children.Add(Folder.Icons.Row(AiConnectTexts.SubToKo.Now, () => { flyout.Hide(); RunAiSubtitle(SubtitleAiMode.ToKorean); }, withMarkColumn: false));
        menu.Children.Add(Folder.Icons.Row(AiConnectTexts.SubToEn.Now, () => { flyout.Hide(); RunAiSubtitle(SubtitleAiMode.ToEnglish); }, withMarkColumn: false));
        menu.Children.Add(Folder.Icons.Row(AiConnectTexts.SubPolish.Now, () => { flyout.Hide(); RunAiSubtitle(SubtitleAiMode.Polish); }, withMarkColumn: false));
        flyout.ShowAt(aiSub);
    }

    void RunAiSubtitle(SubtitleAiMode mode) {
        if (viewer.Status.Subtitle is not { } file || aiSubBusy) return;
        if (viewer.Catalog.IsTranslatingSubtitle(file.Path)) {
            Ask(AiConnectTexts.SubAlreadyTranslating.Now,
                (WorkTexts.OpenQueue.Now, () => Windows.QueueWindow.Show(viewer.Catalog, this, true)),
                (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        aiSubBusy = true;
        Buttons(viewer.Status);
        Ask(AiConnectTexts.SubQueued.Now,
            (WorkTexts.OpenQueue.Now, () => Windows.QueueWindow.Show(viewer.Catalog, this, true)),
            (ViewerTexts.Close.Now, HideConfirm));
        confirmFile = file;

        bool started = viewer.StartTranslateSubtitles(file, mode,
            onExplorerProgress: msg => {
                if (!gone && aiSubBusy) confirmText.Text = TextRules.KeepWords(msg);
            },
            onExplorerDone: outcome => {
                if (gone) return;
                aiSubBusy = false;
                Buttons(viewer.Status);
                if (outcome.Cancelled) {
                    string cancelMsg = !string.IsNullOrEmpty(outcome.NewPath) && !string.IsNullOrWhiteSpace(outcome.Error)
                        ? outcome.Error
                        : AiConnectTexts.SubCancelled.Now;
                    Ask(cancelMsg, (ViewerTexts.Close.Now, HideConfirm));
                    return;
                }
                if (!outcome.Ok || string.IsNullOrEmpty(outcome.NewPath)) {
                    Ask(string.IsNullOrWhiteSpace(outcome.Error) ? L.P("자막 처리 중 오류가 났어요.", "Subtitle processing failed.") : outcome.Error,
                        (ViewerTexts.Close.Now, HideConfirm));
                    return;
                }
                string fileName = PathText.NameOf(outcome.NewPath);
                string doneMsg = outcome.KeptOriginalChunks > 0
                    ? AiConnectTexts.SubDonePartial.Format(fileName, outcome.KeptOriginalChunks)
                    : AiConnectTexts.SubDone.Format(fileName);
                Ask(doneMsg, (ViewerTexts.Close.Now, HideConfirm));
            });
        if (!started) {
            aiSubBusy = false;
            Buttons(viewer.Status);
            Ask(AiConnectTexts.SubAlreadyTranslating.Now,
                (WorkTexts.OpenQueue.Now, () => Windows.QueueWindow.Show(viewer.Catalog, this, true)),
                (ViewerTexts.Close.Now, HideConfirm));
        }
    }

    async void ChooseFile() {
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = ViewerTexts.OpenSubtitleFile.Now, AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(ViewerTexts.RowSubtitles.Now) { Patterns = FileKinds.SubtitleExtensions.Select(e => "*" + e).ToList() }],
            });
            if (gone || files.Count == 0) return;
            if (files[0].TryGetLocalPath() is { } path) viewer.Engine?.OpenSubtitle(path);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Handled) return;
        bool typing = e.Source is TextBox;
        bool control = (e.KeyModifiers & KeyModifiers.Control) != 0;
        if (control && e.Key == Key.F) { search.Focus(); search.SelectAll(); e.Handled = true; return; }
        if (control && e.Key == Key.S && !typing) { Save(false, null); e.Handled = true; return; }
        if (!typing) {
            if (e.Key == Key.Enter && list.SelectedItem is Row row) { GoTo(row); e.Handled = true; return; }
            if (e.Key == Key.F2) { BeginEdit(); e.Handled = true; return; }
            if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
            // The list keeps ↑ ↓ and the page keys; every other key of the large view still works from here, except
            // the one that sends the original to the Recycle Bin (here Delete looks like "delete this line").
            if (e.Key is not (Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Tab) && viewer.HandleKey(e, except: "recycle")) { e.Handled = true; return; }
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        viewer.KeyReleased(e.PhysicalKey);
        base.OnKeyUp(e);
    }

    // For the checks.
    internal ListBox ListForChecks => list;
    internal int RowCountForChecks => rows.Count;
    internal double ScrolledForChecks { get => list.Scroll?.Offset.Y ?? 0; set { if (list.Scroll is { } scroll) scroll.Offset = new Vector(0, value); } }
}
