using Avalonia.Controls;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The small window that says what the program finishes with its windows closed, or that it is done, where a Windows
/// notification can't be shown or its icon was clicked. It does not take the keyboard from what the person does next.
/// </summary>
public sealed class FinishingWindow : AskingWindow {
    readonly TextBlock lead, body;

    public FinishingWindow() : base(new LocalText(AppInfo.NameKo, AppInfo.Name), 420) {
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // (No window of the program is up: it can be found in the taskbar.)
        ShowInTaskbar = true;
        ShowActivated = false;
        lead = Line("", 15, top: 0);
        lead.FontWeight = FontWeight.SemiBold;
        body = Line("", 13, subtle: true);
        Finish();
    }

    /// <summary>What it says, and its buttons (the first is the main one).</summary>
    public void Say(string leadText, string? bodyText, params (string Label, Action Click)[] buttons) {
        lead.Text = TextRules.KeepWords(leadText);
        body.Text = TextRules.KeepWords(bodyText ?? "");
        body.IsVisible = !string.IsNullOrEmpty(bodyText);
        Actions.Children.Clear();
        for (int i = buttons.Length - 1; i >= 0; i--) Action(buttons[i].Label, buttons[i].Click, main: i == 0);
    }
}
