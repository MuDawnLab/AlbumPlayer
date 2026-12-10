using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>What is new in each version, all of it open (nothing to unfold).</summary>
public sealed class NewsWindow : AppWindow {
    static NewsWindow? open;

    public static void Open(Window? owner) {
        if (open != null) { open.Activate(); return; }
        open = new NewsWindow();
        open.Closed += (_, _) => open = null;
        if (owner != null) { open.WindowStartupLocation = WindowStartupLocation.CenterOwner; open.Show(owner); } else open.Show();
    }

    public NewsWindow() : base(false) {
        Tx.Follow(this, w => w.Title = GuideTexts.NewsOpen.Now);
        SetBaseSize(640, 600, 380, 300);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };
        var page = new StackPanel { Spacing = 12, Margin = new Thickness(26, 18, 26, 28) };
        foreach (var news in GuideTexts.AllNews) {
            page.Children.Add(new TextBlock { Text = news.Version + " · " + news.Date, FontSize = 18, FontWeight = FontWeight.SemiBold });
            var inside = new StackPanel { Spacing = 8 };
            inside.Children.Add(new TextBlock { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }.Text(news.Highlight, keepWords: true));
            inside.Children.Add(new TextBlock { FontSize = 14.5, LineHeight = 24, TextWrapping = TextWrapping.Wrap }.Text(news.Body, keepWords: true));
            page.Children.Add(new Border { Classes = { "card" }, Child = inside });
        }
        Body = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
}
