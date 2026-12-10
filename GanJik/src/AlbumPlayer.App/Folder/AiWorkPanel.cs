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

/// <summary>The small writing box under the folder tree. Only what is in the box is sent, and only by [보내기]. What was
/// not sent yet is kept; every folder window's box shows the same text.</summary>
public sealed class AiWorkPanel : Border {
    static readonly string First = PlaceTexts.AppName + " " + AppInfo.Version + "\n";
    static readonly List<AiWorkPanel> panels = new();
    static bool sending;

    readonly TextBox box = new() { AcceptsReturn = true, MaxLength = 4000, FontSize = 13, Height = 74, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6, 5) };
    readonly TextBox email = new() { MaxLength = 254, FontSize = 12.5, Padding = new Thickness(6, 4), Margin = new Thickness(0, 3, 0, 0), IsVisible = false };
    readonly TextBlock emailToggleText = new() { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap };
    readonly Button emailToggle = new() {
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

    public AiWorkPanel() {
        Padding = new Thickness(10, 6, 10, 8);
        var draft = AppState.Settings.Ui("aiDraft");
        string initialText = panels.Count > 0 ? panels[0].box.Text ?? "" : (Says(draft) ? draft : "");
        box.Text = initialText;
        box.TextChanged += (_, _) => {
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
        emailOpen = !string.IsNullOrWhiteSpace(email.Text);
        email.IsVisible = emailOpen;
        email.TextChanged += (_, _) => {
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
        void RefreshEmailToggle() => emailToggleText.Text = (emailOpen ? "▾ " : "▸ ") + GuideTexts.AiEmailHint.Now;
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
        send.Label(GuideTexts.AiSend).Hint(GuideTexts.AiSend, GuideTexts.AiSendTip);
        send.Click += (_, _) => Send();
        result.Click += (_, _) => _ = Feedback.Open(Feedback.Address(Payload(box.Text ?? ""), email.Text));
        result.Content = resultWords;
        // (The words of a button that can't be pressed are not faint here: they only say something.)
        result.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Class(Avalonia.Styling.Selectors.Is<Button>(x), ":disabled")) { Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } });
        errors.Label(GuideTexts.AiErrors).Hint(GuideTexts.AiErrors, GuideTexts.AiErrorsTip);
        errors.Click += (_, _) => WriteErrors();
        errors.Margin = new Thickness(0, 0, 6, 0);
        // "아래 텍스트만 MuDawn에 전달됩니다." + clickable [전송 원리] link right above the input box, wrapped so it never clips at 220px.
        var howWords = new TextBlock { FontSize = 11.5, Classes = { "subtle" }, TextDecorations = TextDecorations.Underline, VerticalAlignment = VerticalAlignment.Center }.Text(GuideTexts.AiHowLink);
        var how = new Button {
            Classes = { "flat" }, Padding = new Thickness(2, 0), MinHeight = 20, MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand), Content = howWords,
        }.Hint(GuideTexts.AiHowTitle, GuideTexts.AiHowBody);
        var howPop = new Flyout {
            Placement = PlacementMode.TopEdgeAlignedLeft,
            Content = new StackPanel {
                MaxWidth = 320, Spacing = 5,
                Children = {
                    new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }.Text(GuideTexts.AiHowTitle, keepWords: true),
                    new TextBlock { FontSize = 12, LineHeight = 18, TextWrapping = TextWrapping.Wrap }.Text(GuideTexts.AiHowBody, keepWords: true),
                },
            },
        };
        how.Click += (_, _) => howPop.ShowAt(how);
        var onlyTextRow = new WrapPanel {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4),
            Children = {
                new TextBlock { FontSize = 11.5, LineHeight = 16, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }.Text(GuideTexts.AiOnlyText, keepWords: true),
                how,
            },
        };
        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 0), Children = { errors, send } };
        var introStack = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 6) };
        Tx.Follow(introStack, sp => {
            sp.Children.Clear();
            foreach (string para in GuideTexts.AiWords.Now.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)) {
                sp.Children.Add(new TextBlock {
                    FontSize = 12, LineHeight = 17.5, TextWrapping = TextWrapping.Wrap,
                    Text = TextRules.KeepWords(para),
                });
            }
        });
        // F11 stays the box's while it is being written in: the window does not go to full screen.
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.F11 || e.PhysicalKey == PhysicalKey.F11) e.Handled = true; });
        Child = new StackPanel { Children = {
            introStack,
            onlyTextRow,
            box,
            emailToggle,
            email,
            buttonRow,
            result,
            // (Never tied to the Store's ratings: it is said so.)
            new TextBlock { FontSize = 11.5, LineHeight = 16, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }.Text(GuideTexts.AiStraight, keepWords: true),
        } };
        AttachedToVisualTree += (_, _) => { if (!panels.Contains(this)) panels.Add(this); };
        DetachedFromVisualTree += (_, _) => { Keep(); panels.Remove(this); };
    }

    static bool Says(string? text) => (text ?? "").Trim() is { Length: > 0 } t && t != First.Trim();

    static string Payload(string text) => text.TrimStart().StartsWith(PlaceTexts.AppName + " ", StringComparison.Ordinal) ? text : First + text;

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
    // stays (an end line rubbed out: to the end). Only what is in the box is sent, as the words above it say.
    void WriteErrors() {
        string state = TopLevel.GetTopLevel(this) is AlbumPlayer.App.Windows.FolderWindow window ? window.StateWords() : "";
        string details = Report.ForWriting(state).Trim();
        string text = box.Text ?? "";
        string before = text, after = "";
        int start = LastLine(text, GuideTexts.AiErrorsStart);
        if (start >= 0) {
            before = text[..start];
            int end = LastLine(text[start..], GuideTexts.AiErrorsEnd);
            if (end >= 0) {
                int cut = start + end + GuideTexts.AiErrorsEnd.Now.Length;
                // (Both languages' end line is the same.)
                after = text[cut..];
            }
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
    static int LastLine(string text, LocalText line) => Math.Max(text.LastIndexOf(line.Ko, StringComparison.Ordinal), text.LastIndexOf(line.En, StringComparison.Ordinal));

    void Send() {
        string text = box.Text ?? "", reply = email.Text ?? "";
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
            bool sameText = (box.Text ?? "") == text, sameEmail = (email.Text ?? "") == reply;
            if (sameText) { foreach (var p in panels) p.Set(""); AppState.Remember("aiDraft", null); }
            if (sameEmail) { foreach (var p in panels) p.SetEmail(""); AppState.Remember("aiEmailDraft", null); }
            if (sameText && sameEmail) keep.Stop();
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
