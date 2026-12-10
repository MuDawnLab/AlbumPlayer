using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The names in front of a column of lines, each with the keys that do the same written small behind it ("밝기 W E").
/// The keys are the ones the commands have now, the first of each only; a command without a key has nothing written.
/// All names are as wide as the widest.
/// </summary>
public sealed class NamesWithKeys {
    /// <summary>A name with longer keys than this has room for puts them under it.</summary>
    public const double Most = 150;

    const double KeySize = 11, Gap = 6;
    readonly List<(WrapPanel Line, TextBlock Name, TextBlock Keys, string[] Ids)> lines = new();
    readonly double least;

    /// <param name="least">How wide the names are at least.</param>
    public NamesWithKeys(double least) { this.least = least; Width = least; }

    /// <summary>How wide every name is now.</summary>
    public double Width { get; private set; }
    /// <summary>How much wider than the least that is: what holds the lines grows by it, so nothing else in them gets narrower.</summary>
    public double Extra => Width - least;

    /// <summary>The name with room for its keys; it goes where the name alone would go.</summary>
    public Control Add(TextBlock name, params string[] ids) {
        var keys = Keys();
        var line = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = { name, keys } };
        lines.Add((line, name, keys, ids));
        return line;
    }

    /// <summary>The small, pale text the keys are written in, behind a name or a heading.</summary>
    public static TextBlock Keys() => new() { Classes = { "subtle" }, FontSize = KeySize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Gap, 1, 0, 0) };

    /// <summary>Writes the keys as they are now and makes the names as wide as they need; called again when the keys or the
    /// language are others. <paramref name="keys"/>: false leaves them out (no room).</summary>
    public void Write(bool keys = true) {
        var map = AppState.Settings.ViewerKeys();
        double widest = 0;
        foreach (var (_, name, text, ids) in lines) {
            string now = keys ? KeyNames.Pair(map, ids) : "";
            text.Text = now;
            text.IsVisible = now.Length > 0;
            // (Reckoned in the program's own font: the lines may not be in a window yet.)
            widest = Math.Max(widest, Wide(name.Text ?? "", name.FontSize) + (now.Length > 0 ? Gap + Wide(now, KeySize) : 0));
        }
        Width = Math.Clamp(Math.Ceiling(widest) + 9, least, Math.Max(least, Most));
        foreach (var (line, _, _, _) in lines) line.Width = Width;
    }

    static double Wide(string text, double size) {
        var font = Application.Current is { } app && app.TryFindResource("AppFont", app.ActualThemeVariant, out object? found) && found is FontFamily family ? family : FontFamily.Default;
        return new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font), size, null).WidthIncludingTrailingWhitespace;
    }
}
