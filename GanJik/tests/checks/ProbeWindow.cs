using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.Checks;

/// <summary>
/// A plain window of the shared frame (title bar, maximize, full screen, size scale, notices) with a page of
/// setting cards to scroll: what the checks of the frame itself are run on. The folder window has checks of its own.
/// </summary>
public sealed class ProbeWindow : AppWindow {
    public ProbeWindow() {
        Title = "GanJik";
        SetBaseSize(1000, 640, 480, 360);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var page = new StackPanel { Spacing = 10, Margin = new Thickness(28, 18, 28, 32), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        // Twice over, so there is plenty to scroll.
        for (int round = 0; round < 2; round++)
            foreach (var (heading, settings) in AppSettings.Sections) {
                page.Children.Add(new TextBlock { FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 14, 0, 0), Text = heading.Now });
                foreach (var setting in settings) page.Children.Add(new Border { Classes = { "card" }, Child = new StackPanel { Children = {
                    new TextBlock { Text = setting.Title.Now }, new TextBlock { Text = setting.Description?.Now, TextWrapping = TextWrapping.Wrap }, new Button { Classes = { "plain" }, Content = setting.Title.Now } } } });
            }
        Body = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
}
