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
using Avalonia.VisualTree;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Background;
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
    readonly Button extract;
    CancellationTokenSource? extracting;
    string? extractingVideo;
    internal Button ExtractButton => extract;
    internal Button SaveButton => save;
    readonly ListBox list = new() { Classes = { "tree" } };
    readonly TextBox search = new() { Classes = { "plain" }, Width = 190 };
    readonly TextBlock info = new() { FontSize = 12, Classes = { "subtle" }, Margin = new Thickness(10, 4, 10, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock aiSubInfo = new() { FontSize = 11.5, Classes = { "subtle" }, Margin = new Thickness(10, 2, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
    readonly TextBlock empty = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 420, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 21, Classes = { "subtle" } };
    readonly StackPanel emptyPanel = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), IsVisible = false };
    readonly WrapPanel emptyActions = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Button emptyOpenBtn, emptyAiGenBtn, emptyChooseBtn;
    readonly Button jumpNow, sync, syncMore, undo, save, edit, visible, open, language, aiGenSub, aiGenChoose, aiSub, fontSmaller, fontLarger;
    readonly StackPanel fontRow;
    readonly TextBox fontSizeBox = new() { Classes = { "number" }, Width = 42, MinWidth = 0, MinHeight = 26, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 2, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    int fontSize;
    bool aiSubBusy;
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
    SubtitleFile? editingFile;
    bool applying;
    internal bool PendingLine => applying || editing != null && editBox.Text != editing.Text;

    internal void FocusLine() {
        Activate();
        editBox.Focus();
        Ask(L.P("수정한 줄을 저장할까요?", "Save the edited line?"),
            (ViewerTexts.Save.Now, () => { HideConfirm(); Save(false, null); }),
            (L.P("수정 취소", "Discard line edit"), () => { HideConfirm(); EndEdit(false); }),
            (ViewerTexts.KeepEditing.Now, HideConfirm));
    }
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
        aiGenSub = Tool(AiConnectTexts.SttExplorerButton, () => StartMakeSubtitles(), AiConnectTexts.SttMenuTip);
        aiGenChoose = Tool("▾", () => StartMakeSubtitles(choose: true));
        aiGenChoose.Padding = new Thickness(6, 3, 6, 4);
        ToolTip.SetTip(aiGenChoose, TextRules.KeepWords(AiConnectTexts.SttChooseButton.Now + "\n" + AiConnectTexts.SttChooseTip.Now));
        Avalonia.Automation.AutomationProperties.SetName(aiGenChoose, AiConnectTexts.SttChooseButton.Now);
        aiSub = Tool(AiConnectTexts.SubButton, OpenAiSubtitleMenu, AiConnectTexts.SubTip);
        extract = Tool(L.P("영상 안의 자막 꺼내기", "Extract embedded subtitles"), () => _ = ReadEmbedded());
        ToolTip.SetTip(extract, TextRules.KeepWords(L.P("영상 파일은 바뀌지 않습니다. [저장]을 누르면 영상 옆에 SRT 파일이 생깁니다.", "Leaves the video intact. Save to create an SRT beside it.")));
        foreach (var button in new[] { jumpNow, sync, syncMore, undo, save, edit, visible, open, extract, language, aiGenSub, aiGenChoose, aiSub }) bar.Children.Add(button);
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
        // The person moving the list themself (wheel, scroll bar, dragging) stops the following for a while; the mouse only
        // resting on the list does not.
        list.AddHandler(PointerWheelChangedEvent, (_, e) => { if ((e.KeyModifiers & KeyModifiers.Control) == 0) HandMoved(); },
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(PointerPressedEvent, (_, e) => {
            if (OnScrollBar(e.Source as Visual)) { handHolding = true; HandMoved(); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(PointerReleasedEvent, (_, _) => { if (handHolding) { handHolding = false; HandMoved(); } },
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(PointerCaptureLostEvent, (_, _) => { if (handHolding) { handHolding = false; HandMoved(); } },
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.ScrollGestureEvent, (_, _) => HandMoved(), Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // One click only selects; a double click goes to that scene.
        list.DoubleTapped += (_, _) => { if (list.SelectedItem is Row row) GoTo(row); };
        list.SelectionChanged += (_, _) => Buttons(viewer.Status);

        var applyEdit = new Button { Classes = { "plain" }, Content = ViewerTexts.Apply.Now };
        var cancelEdit = new Button { Classes = { "plain" }, Content = ViewerTexts.Cancel.Now };
        applyEdit.Click += (_, _) => EndEdit(true);
        cancelEdit.Click += (_, _) => EndEdit(false);
        editBox.TextChanged += (_, _) => {
            if (!applying && Editing) viewer.Engine?.HoldSubtitleDraft(PendingLine ? editingFile : null);
        };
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
        emptyAiGenBtn.Click += (_, _) => StartMakeSubtitles();
        ToolTip.SetTip(emptyAiGenBtn, TextRules.KeepWords(AiConnectTexts.SttMenuTip.Now));
        emptyChooseBtn = new Button { Classes = { "plain" }, Content = AiConnectTexts.SttChooseButton.Now, MinHeight = 30, Padding = new Thickness(12, 3) };
        emptyChooseBtn.Click += (_, _) => StartMakeSubtitles(choose: true);
        ToolTip.SetTip(emptyChooseBtn, TextRules.KeepWords(AiConnectTexts.SttChooseTip.Now));
        emptyActions.Children.Add(emptyOpenBtn);
        emptyActions.Children.Add(emptyAiGenBtn);
        emptyActions.Children.Add(emptyChooseBtn);
        emptyPanel.Children.Add(empty);
        emptyPanel.Children.Add(emptyActions);

        var middle = new Panel();
        middle.Children.Add(list);
        middle.Children.Add(emptyPanel);
        whole.Children.Add(middle);
        Body = whole;

        viewer.StatusChanged += Refresh;
        AppState.SettingsChanged += RefreshSettingsFromAnyThread;
        viewer.Catalog.SubtitleMakingChanged += RefreshMakingFromAnyThread;
        AiConnectionNotice.Changed += RefreshAiLabelFromAnyThread;
        Closing += (_, e) => {
            if (PendingLine && viewer.Engine != null) { e.Cancel = true; FocusLine(); return; }
            RememberPlace();
        };
        Closed += (_, _) => {
            gone = true;
            viewer.Engine?.HoldSubtitleDraft(null);
            extracting?.Cancel();
            viewer.StatusChanged -= Refresh;
            AppState.SettingsChanged -= RefreshSettingsFromAnyThread;
            viewer.Catalog.SubtitleMakingChanged -= RefreshMakingFromAnyThread;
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
        if (extractingVideo is { } video && (viewer.SubtitleVideo is not { } on || !PathText.Same(video, on))) extracting?.Cancel();
        Fill(status);
        Buttons(status);
        if (confirm.IsVisible && confirmFile != null && !ReferenceEquals(status.Subtitle, confirmFile)) HideConfirm();
        // The line being said is marked, and while the video plays it is kept in sight. Which line is chosen stays
        // the person's: [Sync to the chosen line] has to act on the line they picked, not on the one being said.
        // A line that is over is no longer "being said"; paused, the list stays where the person left it.
        Row? now = null;
        if (status.Motion && rows.Count > 0) {
            double at = status.PositionMs - status.SubtitleDelay * 1000;
            now = rows.FindLast(r => r.Cue.StartMs <= at && r.Cue.EndMs > at);
        }
        if (!ReferenceEquals(now, nowRow)) {
            if (nowRow != null) ShowNow(nowRow, false);
            nowRow = now;
            if (now != null) ShowNow(now, true);
        }
        if (now != null && !status.Paused && editing == null && (search.Text ?? "").Length == 0 && !HandResting()) KeepInMiddle(now);
    }

    // When the person last moved the list themself, and whether the scroll bar is held now.
    long handMovedAt = long.MinValue / 2;
    bool handHolding;

    void HandMoved() => handMovedAt = Environment.TickCount64;

    bool HandResting() => handHolding
        || Environment.TickCount64 - handMovedAt < AppState.Settings.Get(AppSettings.SubtitleExplorerFollowPause) * 1000L;

    static bool OnScrollBar(Visual? from) {
        for (var at = from; at != null; at = at.GetVisualParent()) {
            if (at is ScrollBar) return true;
            if (at is ListBoxItem) return false;
        }
        return false;
    }

    // The line is brought near the middle of the list (not left at its very edge). Nothing moves when it is there already.
    void KeepInMiddle(Row row) {
        list.ScrollIntoView(row);
        if (!Center(row)) Dispatcher.UIThread.Post(() => { if (!gone) Center(row); }, DispatcherPriority.Loaded);
    }

    bool Center(Row row) {
        if (list.Scroll is not ScrollViewer scroll || list.ContainerFromItem(row) is not Control box || box.Bounds.Height <= 0) return false;
        if (box.TranslatePoint(new Point(0, 0), scroll) is not { } top) return false;
        double viewport = scroll.Viewport.Height;
        if (viewport <= 0) return false;
        double delta = top.Y + box.Bounds.Height / 2 - viewport / 2;
        double to = Math.Clamp(scroll.Offset.Y + delta, 0, Math.Max(0, scroll.Extent.Height - viewport));
        if (Math.Abs(to - scroll.Offset.Y) > 2) scroll.Offset = new Vector(scroll.Offset.X, to);
        return true;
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
        if (scrolled != null) {
            var positions = new Dictionary<SubtitleCue, int>(ReferenceEqualityComparer.Instance);
            if (list.ItemsSource is List<Row> before)
                for (int i = 0; i < before.Count; i++) positions.TryAdd(before[i].Cue, i);
            rows = rows.OrderBy(r => positions.GetValueOrDefault(r.Cue, int.MaxValue)).ToList();
        }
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
        info.Text = PathText.NameOf(file.Path) + " · " + ViewerTexts.SubtitleLines.Format(rows.Count.ToString("N0", L.Culture)) + moved + (file.Dirty || file.Extracted ? " · " + ViewerTexts.NotSavedYet.Now : "");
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
        sync.IsEnabled = syncMore.IsEnabled = edit.IsEnabled = chosen && !Editing;
        undo.IsEnabled = !Editing && file?.CanUndo == true;
        save.IsEnabled = !applying && (Editing || file is { Dirty: true } or { Extracted: true });
        extract.IsVisible = status.HasOwnSubtitle && viewer.SubtitleVideo is { } path && System.IO.Path.IsPathFullyQualified(path);
        extract.IsEnabled = extracting == null && file is not { Dirty: true } && !Editing;
        visible.Content = (status.SubtitlesVisible ? ViewerTexts.HideSubtitles : ViewerTexts.ShowSubtitles).Now;
        visible.IsEnabled = has || status.HasOwnSubtitle;
        open.IsEnabled = emptyOpenBtn.IsEnabled = status.Motion && !Editing;
        bool making = status.Motion && viewer.Catalog.IsMakingSubtitles(viewer.SubtitleVideo);
        aiGenSub.IsEnabled = aiGenChoose.IsEnabled = emptyAiGenBtn.IsEnabled = emptyChooseBtn.IsEnabled = status.Motion && !making;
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
        // (Asked for: the following starts again at once.)
        handMovedAt = long.MinValue / 2;
        KeepInMiddle(target);
        if (clearedSearch) {
            var targetRef = target;
            Dispatcher.UIThread.Post(() => {
                if (!gone && ReferenceEquals(list.SelectedItem, targetRef)) {
                    KeepInMiddle(targetRef);
                    if (ReferenceEquals(nowRow, targetRef)) ShowNow(targetRef, true);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    // The chosen line starts at the scene on screen: the whole subtitle moves with it, or only this line and after.
    void Sync(bool onlyFromHere) {
        if (Editing || shown == null || list.SelectedItem is not Row row) return;
        var target = shown;
        var cue = row.Cue;
        viewer.Engine?.EditSubtitle((file, now) => {
            if (ReferenceEquals(file, target)) file.SyncTo(cue, now, onlyFromHere);
        });
    }

    void OpenSyncMenu() {
        var rowsHere = new StackPanel { MinWidth = 200 };
        var flyout = new Flyout { Content = rowsHere, Placement = PlacementMode.BottomEdgeAlignedLeft };
        rowsHere.Children.Add(Folder.Icons.Row(ViewerTexts.MoveAll.Now, () => { flyout.Hide(); Sync(false); }, withMarkColumn: false));
        rowsHere.Children.Add(Folder.Icons.Row(ViewerTexts.MoveAfter.Now, () => { flyout.Hide(); Sync(true); }, withMarkColumn: false));
        flyout.ShowAt(syncMore);
    }

    async Task ReadEmbedded(EmbeddedTrack? chosen = null) {
        if (extracting != null || viewer.SubtitleVideo is not { } video || Editing || viewer.Status.SubtitleDirty) return;
        var previous = viewer.Status.Subtitle;
        using var stop = new CancellationTokenSource();
        extracting = stop;
        extractingVideo = video;
        extract.IsEnabled = false;
        Ask(L.P("영상 안의 자막을 읽고 있습니다.", "Reading embedded subtitles."), (ViewerTexts.Cancel.Now, stop.Cancel));
        try {
            if (chosen == null) {
                var tracks = await viewer.Catalog.Tracks(video, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                if (tracks.Length == 0) throw new System.IO.IOException();
                if (tracks.Length > 1) {
                    HideConfirm();
                    var rowsHere = new StackPanel { MinWidth = 180 };
                    var flyout = new Flyout { Content = new ScrollViewer { Content = rowsHere, MaxHeight = 360 } };
                    foreach (var track in tracks)
                        rowsHere.Children.Add(Folder.Icons.Row(track.Label, () => { flyout.Hide(); _ = ReadEmbedded(track); }, withMarkColumn: false));
                    flyout.ShowAt(extract);
                    return;
                }
                chosen = tracks[0];
            }
            if (!PathText.Same(video, chosen.Video.Path)) { HideConfirm(); return; }
            if (chosen.Picture) {
                Ask(L.P("그림으로 된 자막이라 꺼낼 수 없어요", "Picture subtitles cannot be extracted as text."), (ViewerTexts.Close.Now, HideConfirm));
                return;
            }
            var file = await viewer.Catalog.ExtractTrack(chosen, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            HideConfirm();
            if (!gone && !Editing) viewer.Engine?.ShowExtractedSubtitle(video, file, previous);
        } catch (OperationCanceledException) { HideConfirm(); }
        catch (Exception problem) {
            ErrorLog.Quiet(problem);
            if (!gone) Ask(ViewerTexts.SubtitleFailed.Now, (ViewerTexts.Close.Now, HideConfirm));
        } finally {
            extracting = null;
            extractingVideo = null;
            if (!gone) Buttons(viewer.Status);
        }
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
        if (Editing || shown == null || list.SelectedItem is not Row row) return;
        editingFile = shown;
        editing = row.Cue;
        editBox.Text = row.Cue.Text;
        editor.IsVisible = true;
        Buttons(viewer.Status);
        Layouts.Renew(editor);
        Dispatcher.UIThread.Post(() => { editBox.Focus(); editBox.SelectAll(); }, DispatcherPriority.Input);
    }

    void EndEdit(bool apply, Action? then = null) {
        if (applying) return;
        void Finish() {
            editing = null;
            editingFile = null;
            viewer.Engine?.HoldSubtitleDraft(null);
            editor.IsVisible = false;
            HideConfirm();
            Buttons(viewer.Status);
            list.Focus();
            then?.Invoke();
        }
        if (!apply || !PendingLine) { Finish(); return; }
        string text = editBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(text)) {
            Ask(L.P("자막 내용을 입력하거나 수정을 취소하세요.", "Enter subtitle text or cancel the edit."), (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        if (viewer.Engine is not { } player || editing is not { } cue || editingFile is not { } file) return;
        applying = true;
        editBox.IsReadOnly = true;
        player.ApplySubtitleLine(file, cue, text, ok => Dispatcher.UIThread.Post(() => {
            applying = false;
            editBox.IsReadOnly = false;
            if (gone) return;
            if (ok) Finish();
            else Ask(L.P("자막이 바뀌어 적용하지 못했습니다. 입력한 글은 복사할 수 있습니다.", "The subtitle changed. You can still copy your text."), (ViewerTexts.Close.Now, HideConfirm));
        }));
    }

    /// <summary>Writes the subtitle over its file (behind); <paramref name="then"/> runs once it is saved.</summary>
    void Save(bool evenIfChanged, Action? then, SubtitleFile? only = null, bool evenEarly = false) {
        if (Editing) {
            var target = editingFile;
            EndEdit(true, () => Save(evenIfChanged, then, target, evenEarly));
            return;
        }
        var engine = viewer.Engine;
        var file = only ?? viewer.Status.Subtitle;
        // An answer given for one file is not used on another opened meanwhile; with no subtitle there is nothing to save.
        if (engine == null || file == null || !ReferenceEquals(file, viewer.Status.Subtitle)) { HideConfirm(); return; }
        // Nothing changed (Ctrl+S once more): nothing is written, and nothing is said to have been.
        if (!file.Dirty && !file.Extracted) { HideConfirm(); then?.Invoke(); return; }
        engine.SaveSubtitle(evenIfChanged, evenEarly, file, problem => Dispatcher.UIThread.Post(() => {
            if (gone) return;
            if (problem == null) { viewer.Say(ViewerTexts.SubtitleSaved.Now); HideConfirm(); then?.Invoke(); return; }
            if (problem == "gone") { HideConfirm(); return; }
            if (problem == "early") {
                Ask(ViewerTexts.SubtitleEarly.Format(file.LinesBeforeZero), (ViewerTexts.SaveAnyway.Now, () => Save(evenIfChanged, then, file, true)), (ViewerTexts.Cancel.Now, HideConfirm));
                confirmFile = file;
                return;
            }
            if (problem == "taken") {
                Ask(L.P("같은 이름의 파일이 생겨 저장하지 않았습니다. 그 파일을 옮긴 뒤 다시 저장할 수 있습니다.", "A file with this name now exists. Move it before saving."), (ViewerTexts.Close.Now, HideConfirm));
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

    /// <summary>A line is being written: the list must not be read again under it.</summary>
    internal bool Editing => editing != null;

    void StartMakeSubtitles(bool choose = false) {
        if (viewer.SubtitleVideo is not { } video || viewer.Catalog.IsMakingSubtitles(video)) return;
        // (How it goes is said here while this video is the one on; the line closed by the person stays closed.)
        bool opened = false, ended = false;
        viewer.StartMakeSubtitles(choose, this,
            said: words => {
                if (gone || ended || viewer.SubtitleVideo is not { } on || !PathText.Same(on, video)) return;
                if (!opened) {
                    opened = true;
                    Ask(words,
                        (WorkTexts.OpenQueue.Now, () => Windows.QueueWindow.Show(viewer.Catalog, this, true)),
                        (ViewerTexts.Close.Now, HideConfirm));
                    makingWords = confirmText.Text;
                } else if (confirm.IsVisible && confirmText.Text == makingWords) {
                    confirmText.Text = TextRules.KeepWords(words);
                    makingWords = confirmText.Text;
                }
            },
            ended: outcome => {
                ended = true;
                if (gone) return;
                Buttons(viewer.Status);
                if (viewer.SubtitleVideo is not { } on || !PathText.Same(on, video)) return;
                if (confirm.IsVisible && confirmText.Text == makingWords) HideConfirm();
            });
    }
    // What the line at the foot last said about the making: another question there meanwhile is left alone.
    string? makingWords;

    void RefreshMakingFromAnyThread() => Dispatcher.UIThread.Post(() => { if (!gone) Buttons(viewer.Status); });

    void RefreshSettingsFromAnyThread() => Dispatcher.UIThread.Post(() => {
        if (gone) return;
        RefreshAiLabel();
        int next = AppState.Settings.Get(AppSettings.SubtitleExplorerFontSize);
        if (next != fontSize) ApplyFontSize(next, save: false);
    });

    void RefreshAiLabelFromAnyThread() => Dispatcher.UIThread.Post(RefreshAiLabel);

    void RefreshAiLabel() {
        if (gone) return;
        // (No translation AI chosen: the line says the general AI translates instead.)
        string line = AlbumPlayer.Windows.AiClient.SubtitleAiLine(AppState.Settings, AppState.Paths);
        aiSubInfo.Text = line;
        aiSubInfo.IsVisible = line.Length > 0;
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
                (AiConnectTexts.OpenSettings.Now, () => { HideConfirm(); Windows.OptionsWindow.Open(this, "ai.subtitle", AppSettings.SubAiProvider.Key); }),
                (ViewerTexts.Close.Now, HideConfirm));
            return;
        }
        var menu = new StackPanel { MinWidth = 230 };
        string aiLine = AlbumPlayer.Windows.AiClient.SubtitleAiLine(AppState.Settings, AppState.Paths);
        if (aiLine.Length > 0) {
            menu.Children.Add(new TextBlock {
                Text = aiLine,
                FontSize = 11.5,
                Classes = { "subtle" },
                Margin = new Thickness(10, 6, 10, 4),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 320,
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
                if (ReferenceEquals(confirmFile, file)) HideConfirm();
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
        if (control && e.Key == Key.S && (!typing || Editing)) { Save(false, null); e.Handled = true; return; }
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
