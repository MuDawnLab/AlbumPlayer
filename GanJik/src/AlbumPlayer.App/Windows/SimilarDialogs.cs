using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// A question with two or three big answers, each with a line that says what it does, and an optional "don't ask
/// again" box (how to tidy up, what happens to the covers of a photo that goes, keeping both photos).
/// </summary>
public sealed class ChoiceWindow : AskingWindow {
    readonly CheckBox remember = new() { Margin = new Thickness(0, 12, 0, 0) };

    /// <summary>The answer chosen (its number); 0 when the window was closed without one.</summary>
    public int Chosen { get; private set; }
    public bool Remember { get; private set; }

    public ChoiceWindow(LocalText title, string lead, string? body, IReadOnlyList<(int Value, string Title, string Detail, bool Main)> answers, string? rememberText, string cancel, string? rememberTip = null)
        : base(title, 500) {
        Line(lead, 15, top: 0).FontWeight = FontWeight.SemiBold;
        if (!string.IsNullOrEmpty(body)) Line(body, 13, subtle: true);
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var (value, head, detail, main) in answers) {
            var face = new StackPanel { Spacing = 2 };
            face.Children.Add(new TextBlock { Text = TextRules.KeepWords(head), FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            face.Children.Add(new TextBlock { Text = TextRules.KeepWords(detail), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, LineHeight = 18 });
            var button = new Button { Classes = { "plain" }, Content = face, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8), MinHeight = 48, IsDefault = main };
            if (main) button.Classes.Add("chosen");
            int chosen = value;
            button.Click += (_, _) => { Chosen = chosen; Remember = remember.IsChecked == true; Close(); };
            list.Children.Add(button);
        }
        Page.Children.Add(list);
        if (rememberText != null) {
            remember.Content = new TextBlock { Text = TextRules.KeepWords(rememberText), TextWrapping = TextWrapping.Wrap };
            if (rememberTip != null) ToolTip.SetTip(remember, TextRules.KeepWords(rememberTip));
            Page.Children.Add(remember);
        }
        Action(cancel, Close);
        Finish();
    }

    public static async Task<(int Chosen, bool Remember)> Ask(Window owner, LocalText title, string lead, string? body,
        IReadOnlyList<(int Value, string Title, string Detail, bool Main)> answers, string? rememberText, string cancel, string? rememberTip = null) {
        var window = new ChoiceWindow(title, lead, body, answers, rememberText, cancel, rememberTip);
        await window.ShowDialog(owner);
        return (window.Chosen, window.Remember);
    }
}
