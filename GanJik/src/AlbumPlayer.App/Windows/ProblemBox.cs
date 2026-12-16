using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The box for telling the makers that something went wrong: a line to write, and what goes with it, shown as it will
/// go. It opens only when the person asks for it ([Report it] on a notice, the menus, B), and once at the start after
/// the app closed suddenly. Nothing goes without [Send]; it does not hold the window under it (the video plays on).
/// </summary>
public sealed class ProblemBox : AskingWindow {
    static ProblemBox? open;

    readonly ProblemCase problem;
    readonly string details;
    readonly TextBox box = new() {
        Classes = { "plain" }, AcceptsReturn = true, MaxLength = 2000, FontSize = 13.5, Height = 66, TextWrapping = TextWrapping.Wrap,
        Padding = new Thickness(7, 5), Margin = new Thickness(0, 10, 0, 0),
    };
    readonly TextBox email = new() {
        Classes = { "plain" }, MaxLength = 254, FontSize = 13, Padding = new Thickness(7, 5), Margin = new Thickness(0, 4, 0, 0),
    };
    readonly CheckBox with = new() { IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
    readonly TextBlock resultWords = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
    readonly Button result = new() {
        Classes = { "flat" }, Padding = new Thickness(0), Margin = new Thickness(0, 8, 0, 0), IsEnabled = false, IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
    };
    readonly Button send;

    bool sending;

    ProblemBox(ProblemCase problem) : base(problem.Title, 500) {
        this.problem = problem;
        ShowInTaskbar = true;
        MaxHeight = Screens.Primary is { } screen ? screen.WorkingArea.Height / screen.Scaling : 660;
        Body = new ScrollViewer { Content = Page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        // What goes, worked out once, as the box opens: what is shown is what is sent.
        details = problem.Details();
        Line(problem.Title.Now, 15, top: 0).FontWeight = FontWeight.SemiBold;
        Line(problem.Ask.Now, 13, top: 6);
        box.PlaceholderText = L.P(
            "예: 4K 영상을 넘길 때 잠깐 멈춰요 (비워 두고 아래 정보만 보내도 돼요)",
            "e.g., 4K videos briefly freeze when switching (you can leave this blank and send only the info below)");
        Avalonia.Automation.AutomationProperties.SetName(box, problem.Ask.Now);
        // F11 and the other keys stay the box's while it is being written in.
        box.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.F11) e.Handled = true; });
        Page.Children.Add(box);

        Line(GuideTexts.AiEmailNote.Now, 12, subtle: true, top: 8);
        email.PlaceholderText = GuideTexts.AiEmailHint.Now;
        Avalonia.Automation.AutomationProperties.SetName(email, GuideTexts.AiEmailHint.Now);
        email.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.F11) e.Handled = true; });
        Page.Children.Add(email);

        with.Content = new TextBlock { Text = TextRules.KeepWords(problem.With.Now), FontSize = 13, TextWrapping = TextWrapping.Wrap };
        Page.Children.Add(with);
        var shown = new TextBlock { Text = details, FontSize = 12, LineHeight = 17, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } };
        var frame = new Border {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7), Margin = new Thickness(26, 6, 0, 0),
            Child = new ScrollViewer { MaxHeight = 118, Content = shown, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
        frame[!Border.BorderBrushProperty] = frame.GetResourceObservable("Line").ToBinding();
        // Unticked, none of it goes: it fades.
        with.IsCheckedChanged += (_, _) => frame.Opacity = with.IsChecked == true ? 1 : 0.4;
        Page.Children.Add(frame);
        var safe = Line(ReportTexts.NoNames.Now, 12, subtle: true, top: 6);
        safe.Margin = new Thickness(26, 6, 0, 0);
        // (Never tied to the Store's ratings, and how direct submission works.)
        Line(GuideTexts.AiStraight.Now, 12, subtle: true, top: 10);
        Line(GuideTexts.AiHowBody.Now, 11.5, subtle: true, top: 4);

        result.Content = resultWords;
        result.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Class(Avalonia.Styling.Selectors.Is<Button>(x), ":disabled")) { Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } });
        result.Click += (_, _) => {
            if (Message() is { } current) _ = Feedback.Open(Feedback.Address(current, email.Text));
        };
        Page.Children.Add(result);

        Action(ReportTexts.DontSend.Now, Close);
        send = Action(GuideTexts.AiSend.Now, Send, main: true).Hint(GuideTexts.AiSend, GuideTexts.AiSendTip);
        Finish();
        Opened += (_, _) => Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Opens the box over a window (one at a time: a second ask brings the open one forward).</summary>
    public static void Open(Window? owner, ProblemCase problem) {
        if (open != null) {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var window = open = new ProblemBox(problem);
        window.Closed += (_, _) => { if (open == window) open = null; };
        if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized) window.Show(owner);
        else { window.WindowStartupLocation = WindowStartupLocation.CenterScreen; window.Show(); }
    }

    /// <summary>A notice where the person is: a card in the folder window, or the corner line of the large view in front.</summary>
    public static void Say(Notice notice) {
        if (FolderWindows.Front is { } folder) folder.Notices.Show(notice);
        else AlbumPlayer.App.Viewer.ViewerWindows.SayInFront(notice);
    }

    string? Message() {
        string typed = (box.Text ?? "").Trim();
        bool withDetails = with.IsChecked == true;
        if (typed.Length == 0 && !withDetails) return null;
        // Only what the person wrote and, when ticked, what the box shows (plus optional reply email).
        return "[" + problem.Title.Now + "]\n" + typed + (withDetails ? "\n---\n" + details : "");
    }

    void Send() {
        if (sending) return;
        if (Message() is not { } text) { SayBelow(ReportTexts.NothingWritten.Now, failed: false); box.Focus(); return; }
        string reply = (email.Text ?? "").Trim();
        sending = true;
        send.IsEnabled = false;
        SayBelow(null, false);
        Task.Run(() => Feedback.Send(text, reply)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            bool ok = task.IsCompletedSuccessfully && task.Result;
            sending = false;
            if (ok) {
                if (text == Message() && reply == (email.Text ?? "").Trim()) Close();
                else send.IsEnabled = true;
                Say(new Notice(GuideTexts.AiSent.Now, null, NoticeKind.Done));
                return;
            }
            send.IsEnabled = true;
            SayBelow(GuideTexts.AiFailed.Now, failed: true);
        }), TaskScheduler.Default);
    }

    // Under everything: nothing to send, or it could not be sent (the words open the same form in the browser).
    void SayBelow(string? words, bool failed) {
        resultWords.Text = TextRules.KeepWords(words);
        resultWords.TextDecorations = failed ? TextDecorations.Underline : null;
        result.IsVisible = !string.IsNullOrEmpty(words);
        result.IsEnabled = failed;
        result.Cursor = failed ? new Cursor(StandardCursorType.Hand) : null;
    }
}
