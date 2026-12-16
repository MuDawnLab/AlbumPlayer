using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Folder;

/// <summary>The small writing box under the folder tree. The draft is shared across windows. What was
/// not sent yet is kept; every folder window's box shows the same text.</summary>
public sealed class AiWorkPanel : Border {
    static string First => PlaceTexts.AppName + " " + AppInfo.Version + "\n";
    readonly CheckBox version = new() { IsChecked = true, FontSize = 12, MinHeight = 22, MinWidth = 0 };
    readonly Button removeErrors = new() { Classes = { "flat" }, MinWidth = 0, Padding = new Thickness(3, 1), IsVisible = false };
    string Reply => emailOpen ? email.Text?.Trim() ?? "" : "";
    static readonly List<AiWorkPanel> panels = new();
    static bool sending;

    readonly TextBox box = new() { AcceptsReturn = true, MaxLength = 4000, FontSize = 13, Height = 74, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6, 5) };
    readonly TextBox email = new() { MaxLength = 254, FontSize = 12.5, Padding = new Thickness(6, 4), Margin = new Thickness(0, 3, 0, 0), IsVisible = false };
    readonly TextBlock emailToggleText = new() { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap };
    readonly Button emailToggle = new() { Focusable = true,
        Classes = { "flat" }, Padding = new Thickness(0, 2), MinHeight = 22, MinWidth = 0, Margin = new Thickness(0, 4, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Left, Cursor = new Cursor(StandardCursorType.Hand),
    };
    readonly Button send = new() { Classes = { "plain", "chosen" }, MinHeight = 28, Padding = new Thickness(12, 2) };
    readonly Button errors = new() { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(10, 2) };
    // Under [Send], wrapped: hidden while empty so it takes no space; shown only when a send succeeds or fails.
    readonly TextBlock resultWords = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
    readonly Button result = new() {
        Classes = { "flat" }, Padding = new Thickness(0), Margin = new Thickness(0, 4, 0, 0), IsEnabled = false, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
    };
    readonly DispatcherTimer keep = new() { Interval = TimeSpan.FromMilliseconds(700) };
    bool setting;
    bool emailOpen;

    static readonly LocalText FeedbackIntro = new("무엇이 불편하셨나요? 남겨 주신 의견은 MuDawn이 직접 읽습니다.", "What could work better? MuDawn reads your feedback directly.");

    public AiWorkPanel() {
        Padding = new Thickness(10, 6, 10, 8);
        var draft = AppState.Settings.Ui("aiDraft");
        string initialText = panels.Count > 0 ? panels[0].box.Text ?? "" : (Says(draft) ? draft : "");
        box.Text = initialText;
        box.PropertyChanged += (_, e) => {
            if (e.Property != TextBox.TextProperty) return;
            RefreshErrors();
            if (setting) return;
            keep.Stop();
            keep.Start();
            foreach (var other in panels) if (other != this) other.Set(box.Text ?? "");
        };
        Tx.Follow(box, b => {
            b.PlaceholderText = GuideTexts.AiBoxHint.Now;
            Avalonia.Automation.AutomationProperties.SetName(b, GuideTexts.AiBoxHint.Now);
        });
        var emailDraft = AppState.Settings.Ui("aiEmailDraft");
        email.Text = panels.Count > 0 ? panels[0].email.Text : emailDraft;
        emailOpen = false;
        email.IsVisible = emailOpen;
        email.PropertyChanged += (_, e) => {
            if (e.Property != TextBox.TextProperty) return;
            RefreshEmailToggle();
            if (setting) return;
            keep.Stop();
            keep.Start();
            foreach (var other in panels) if (other != this) other.SetEmail(email.Text ?? "");
        };
        Tx.Follow(email, b => {
            b.PlaceholderText = GuideTexts.AiEmailHint.Now;
            Avalonia.Automation.AutomationProperties.SetName(b, GuideTexts.AiEmailHint.Now);
        });
        emailToggle.Content = emailToggleText;
        void RefreshEmailToggle() => emailToggleText.Text = (emailOpen ? "▾ " : "▸ ") +
            (!emailOpen && !string.IsNullOrWhiteSpace(email.Text)
                ? L.P("이메일 제외 · 펼치면 포함", "Email excluded · expand to include") : GuideTexts.AiEmailHint.Now);
        Tx.Follow(emailToggle, _ => RefreshEmailToggle());
        emailToggle.Click += (_, _) => {
            emailOpen = !emailOpen;
            email.IsVisible = emailOpen;
            RefreshEmailToggle();
            if (emailOpen) email.Focus();
        };
        keep.Tick += (_, _) => Keep();
        box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null); e.Handled = true; } };
        email.KeyDown += (_, e) => { if (e.Key == Key.Escape) { TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null); e.Handled = true; } };
        var versionLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        Tx.Follow(versionLabel, l => l.Text = First.Trim() + L.P(" 함께 보내기", " · include version"));
        version.Content = versionLabel;
        var clearLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        Tx.Follow(clearLabel, l => l.Text = L.P("오류기록 빼기", "Remove error log"));
        removeErrors.Content = clearLabel;
        removeErrors.Click += (_, _) => {
            if (!LogRange(box.Text ?? "", out int start, out int end)) return;
            box.Text = box.Text!.Remove(start, end - start);
            FocusBox();
        };
        RefreshErrors();
        send.IsEnabled = !sending;
        send.Content = new TextBlock { TextWrapping = TextWrapping.Wrap }.Text(GuideTexts.AiSend);
        send.Hint(GuideTexts.AiSend, GuideTexts.AiSendTip);
        send.Click += (_, _) => Send();
        result.Click += (_, _) => _ = Feedback.Open(Feedback.Address(Payload(box.Text ?? ""), Reply));
        result.Content = resultWords;
        // (The words of a button that can't be pressed are not faint here: they only say something.)
        result.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Class(Avalonia.Styling.Selectors.Is<Button>(x), ":disabled")) { Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } });
        errors.Content = new TextBlock { TextWrapping = TextWrapping.Wrap }.Text(GuideTexts.AiErrors);
        errors.Hint(GuideTexts.AiErrors, GuideTexts.AiErrorsTip);
        errors.Click += (_, _) => WriteErrors();
        errors.Margin = new Thickness(0, 0, 4, 3);
        send.MinWidth = errors.MinWidth = 0;
        send.Padding = errors.Padding = new Thickness(4, 2);
        var buttonRow = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 0), Children = { errors, send } };
        var how = new Button { Focusable = true,
            Classes = { "flat" }, Padding = new Thickness(0, 3), MinWidth = 0,
            HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline }.Text(Handling),
        };
        how.Click += (_, _) => ShowHandling();
        // F11 stays the box's while it is being written in: the window does not go to full screen.
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.F11 || e.PhysicalKey == PhysicalKey.F11) e.Handled = true; });
        Child = new StackPanel { Children = {
            new TextBlock { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap }.Text(FeedbackIntro, keepWords: true),
            how,
            box,
            emailToggle,
            email,
            version,
            removeErrors,
            buttonRow,
            result,
        } };
        AttachedToVisualTree += (_, _) => {
            if (panels.Contains(this)) return;
            if (panels.FirstOrDefault() is { } other) {
                Set(other.box.Text ?? "");
                SetEmail(other.email.Text ?? "");
            }
            send.IsEnabled = !sending;
            panels.Add(this);
        };
        DetachedFromVisualTree += (_, _) => { Keep(); panels.Remove(this); };
    }

    static readonly LocalText Handling = new("의견을 보내면 어떻게 되나요?", "What happens after I send feedback?");
    AppWindow? explanation;
    internal AppWindow? ExplanationForChecks => explanation;

    void ShowHandling() {
        if (explanation != null) {
            if (explanation.WindowState == WindowState.Minimized) explanation.WindowState = WindowState.Normal;
            explanation.Activate();
            return;
        }
        var words = new TextBlock { FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20) };
        Tx.Follow(words, text => text.Text = TextRules.KeepWords(string.Join("\n\n",
            GuideTexts.AiStraight.Now, GuideTexts.AiHowBody.Now,
            L.P("이메일 칸을 접으면 주소는 보내지 않습니다. 앱 이름과 버전은 체크를 해제하면 뺄 수 있습니다. 오류기록은 본문에서 직접 읽고 지울 수 있습니다.",
                "Collapse the email field to leave the address out. Clear the version checkbox to omit the app name and version. Review or remove any error log in the message."),
            GuideTexts.MuDawnAboutBody.Now)));
        var close = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 3, 16, 12) };
        Tx.Follow(close, b => b.Content = Texts.Close.Now);
        DockPanel.SetDock(close, Dock.Bottom);
        var window = explanation = new AppWindow {
            Width = 540, Height = 460, MinWidth = 260, MinHeight = 180,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Body = new DockPanel { Children = { close, new ScrollViewer { Content = words, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } } },
        };
        Tx.Follow(window, w => w.Title = Handling.Now);
        close.Click += (_, _) => window.Close();
        window.Closed += (_, _) => {
            explanation = null;
            if (TopLevel.GetTopLevel(this) is Window { IsVisible: true } host && host.WindowState != WindowState.Minimized) {
                host.Activate();
                box.Focus();
            }
        };
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        window.Show();
    }

    static bool Says(string? text) => (text ?? "").Trim() is { Length: > 0 } t && t != First.Trim();

    string Payload(string text) => version.IsChecked == true && !text.StartsWith(First, StringComparison.Ordinal) ? First + text : text;

    static bool LogRange(string text, out int start, out int end) {
        start = LastLine(text, GuideTexts.AiErrorsStart);
        end = start < 0 ? -1 : text.IndexOf(GuideTexts.AiErrorsEnd.Now, start, StringComparison.Ordinal);
        if (end < 0) return false;
        end += GuideTexts.AiErrorsEnd.Now.Length;
        return true;
    }
    void RefreshErrors() => removeErrors.IsVisible = LogRange(box.Text ?? "", out _, out _);

    void Set(string text) { setting = true; box.Text = text; setting = false; }

    void SetEmail(string text) { setting = true; email.Text = text; setting = false; }

    void Keep() {
        if (!keep.IsEnabled) return;
        keep.Stop();
        AppState.Remember("aiDraft", Says(box.Text) ? box.Text : null);
        AppState.Remember("aiEmailDraft", (email.Text ?? "").Trim() is { Length: > 0 } reply ? reply : null);
    }

    public void FocusBox() { box.Focus(); box.CaretIndex = (box.Text ?? "").Length; }

    // [오류기록도 적기]: what '잘 안 되는 것 알리기' sends (Report.ForWriting: no names or paths) goes at the end of the box between two
    // lines. Pressed again, what it wrote before is put back new, where it is: what the person wrote before or after it
    // stays. An incomplete marker pair is treated as ordinary text. Only what is in the box is sent, as the words above it say.
    void WriteErrors() {
        string state = TopLevel.GetTopLevel(this) is AlbumPlayer.App.Windows.FolderWindow window ? window.StateWords() : "";
        string details = Report.ForWriting(state).Trim();
        string text = box.Text ?? "";
        string before = text, after = "";
        if (LogRange(text, out int start, out int end)) {
            before = text[..start];
            after = text[end..];
        }
        before = before.TrimEnd();
        string head = (before.Length > 0 ? before + "\n\n" : "") + GuideTexts.AiErrorsStart.Now + "\n";
        string tail = "\n" + GuideTexts.AiErrorsEnd.Now + after;
        // Within what the box takes: what comes last of the record is left out.
        int room = box.MaxLength - head.Length - tail.Length;
        if (room <= 0) return;
        if (details.Length > room) details = details[..room];
        string next = head + details + tail;
        box.Text = next;
        box.CaretIndex = head.Length + details.Length + tail.Length - after.Length;
    }

    // Where the last line saying this begins (in either language: the app's language may have changed since), or -1.
    static int LastLine(string text, LocalText line) => new[] { line.Ko, line.En, line.Now }.Max(label => text.LastIndexOf(label, StringComparison.Ordinal));

    void Send() {
        string text = box.Text ?? "", reply = Reply;
        if (sending) return;
        if (!Says(text)) { FocusBox(); return; }
        sending = true;
        Say(null, false);
        foreach (var p in panels) p.send.IsEnabled = false;
        string payload = Payload(text);
        Task.Run(() => Feedback.Send(payload, reply)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            bool ok = task.IsCompletedSuccessfully && task.Result;
            sending = false;
            foreach (var p in panels) p.send.IsEnabled = true;
            Say((ok ? GuideTexts.AiSent : GuideTexts.AiFailed).Now, failed: !ok);
            if (!ok) return;
            // What was typed while it was being sent stays.
            // The sender may have closed while another album continued editing the shared draft.
            var current = panels.FirstOrDefault() ?? this;
            bool sameText = (current.box.Text ?? "") == text;
            bool sameEmail = sameText && reply.Length > 0 && (current.email.Text ?? "").Trim() == reply;
            if (sameText) { foreach (var p in panels) p.Set(""); AppState.Remember("aiDraft", null); }
            if (sameEmail) { foreach (var p in panels) p.SetEmail(""); AppState.Remember("aiEmailDraft", null); }
            if (sameText && sameEmail) foreach (var p in panels) p.keep.Stop();
            DispatcherTimer.RunOnce(() => { if (!result.IsEnabled) Say(null, false); }, TimeSpan.FromSeconds(5));
        }), TaskScheduler.Default);
    }

    void Say(string? words, bool failed) {
        bool hasWords = !string.IsNullOrEmpty(words);
        result.IsVisible = hasWords;
        resultWords.Text = TextRules.KeepWords(words);
        resultWords.TextDecorations = failed ? TextDecorations.Underline : null;
        result.IsEnabled = failed;
        ToolTip.SetTip(result, failed ? words : null);
        result.Cursor = failed ? new Cursor(StandardCursorType.Hand) : null;
    }
}
