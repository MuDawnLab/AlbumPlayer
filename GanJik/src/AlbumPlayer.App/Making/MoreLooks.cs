using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Making;

/// <summary>
/// [More ▾] under the adjust lines: the bright areas, the dark areas and vibrance. Open by default so they are ready
/// right away; opened or folded, it stays so the next time. They are the whole picture's only: while parts are
/// adjusted on their own the fold is not shown. Each holder makes the three lines its own way (fields 5, 6 and 7 of
/// <see cref="SpotModel.Field(AdjustValues, int)"/>) and shows their values as it does the others.
/// </summary>
public sealed class MoreLooks : StackPanel {
    const string Kept = "adjustMore";
    readonly Button opener;
    readonly StackPanel inside = new() { Spacing = 0 };
    bool open, changed;

    /// <param name="line">Makes the line of a field (5 bright areas, 6 dark areas, 7 vibrance) with its name and least value.</param>
    public MoreLooks(Func<int, LocalText, int, Control> line) {
        opener = new Button {
            Classes = { "plain" }, Focusable = false, MinHeight = 26, MinWidth = 0, Padding = new Thickness(9, 1, 9, 2), FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 2),
        };
        opener.Click += (_, _) => SetOpen(!open);
        opener.Tip(ViewerTexts.MoreLooksTip, ViewerTexts.MoreLooks);
        Children.Add(opener);
        inside.Children.Add(line(5, ViewerTexts.Highlights, -100));
        inside.Children.Add(line(6, ViewerTexts.Shadows, -100));
        inside.Children.Add(line(7, ViewerTexts.Vibrance, -100));
        var about = MakingParts.Say(ViewerTexts.MoreLooksAbout, 12, subtle: true, wrap: true);
        about.Margin = new Thickness(4, 2, 4, 0);
        inside.Children.Add(about);
        // One more pass on every scene while one of them is on: subtle gray with a small amber dot and tooltip, as the options say it.
        var dot = new Border {
            Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.Parse("#FFB7791F")),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 5, 6, 0),
        };
        var lagText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } };
        var lag = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Background = Brushes.Transparent,
            Margin = new Thickness(4, 2, 4, 2),
        };
        Avalonia.Controls.Grid.SetColumn(lagText, 1);
        lag.Children.Add(dot);
        lag.Children.Add(lagText);
        Tx.Follow(lag, row => {
            lagText.Text = TextRules.KeepWords(Lags.MoreLooks.Words);
            string? tip = Lags.MoreLooks.Tip(Heavier.Neither);
            ToolTip.SetTip(row, tip == null ? null : new TextBlock {
                Text = TextRules.KeepWords(tip), MaxWidth = 420, TextWrapping = TextWrapping.Wrap,
            });
        });
        inside.Children.Add(lag);
        Children.Add(inside);
        open = AppState.Settings.Ui(Kept, "1") != "0";
        inside.IsVisible = open;
        Tx.Follow(this, _ => Words());
    }

    public bool IsOpen => open;

    void SetOpen(bool on) {
        if (open == on) return;
        open = on;
        inside.IsVisible = on;
        if (on) Layouts.Renew(inside);
        AppState.Remember(Kept, on ? "1" : "0");
        Words();
    }

    /// <summary>What the whole picture has now; <paramref name="spots"/>: parts are being adjusted on their own (the fold is not shown).</summary>
    public void Show(AdjustValues whole, bool spots) {
        if (IsVisible == spots) IsVisible = !spots;
        if (changed == whole.HasMore) return;
        changed = whole.HasMore;
        Words();
    }

    // Folded, it says whether something in it is changed.
    void Words() {
        string words = (changed && !open ? ViewerTexts.MoreLooksSet : ViewerTexts.MoreLooks).Now + (open ? "  ▴" : "  ▾");
        if (!Equals(opener.Content, words)) opener.Content = words;
    }

    internal Button OpenerForChecks => opener;
}
