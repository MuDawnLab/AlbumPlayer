using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Grid;

/// <summary>
/// The whole name of the tile the mouse is on: a card just below the tile (above it where there is no room below),
/// over the tile next to it and never over the one it names, and never past the grid's edges. It waits a moment, so
/// sweeping the mouse across the grid shows no names; once one shows, the next tile's comes at once (the old app's
/// ShowNameSoon and PlaceName). The mouse goes through it.
/// </summary>
sealed class NameCard : Panel {
    readonly Border card = new() { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 7), IsVisible = false, Opacity = 0 };
    readonly TextBlock text = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
    readonly DispatcherTimer wait = new() { Interval = TimeSpan.FromMilliseconds(250) };
    Rect over;
    string words = "";

    public NameCard() {
        IsHitTestVisible = false;
        ClipToBounds = true;
        card[!Border.BackgroundProperty] = card.GetResourceObservable("CardBack").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("CardLine").ToBinding();
        card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 14, Color = Color.FromArgb(0x47, 0, 0, 0) });
        card.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        card.Child = text;
        Children.Add(card);
        wait.Tick += (_, _) => { wait.Stop(); Show(); };
        DetachedFromVisualTree += (_, _) => Hide();
    }

    /// <summary>What shows now, or null.</summary>
    internal string? Shown => card.IsVisible ? words : null;
    /// <summary>Where it is, in the grid's own units.</summary>
    internal Rect ShownBounds => card.Bounds;

    /// <summary>The mouse came onto the tile that is here.</summary>
    public void Soon(string name, Rect tile) {
        words = name;
        over = tile;
        wait.Stop();
        if (card.IsVisible) Show(); else wait.Start();
    }

    /// <summary>The same tile is here now (the page was laid out anew).</summary>
    public void Move(Rect tile) {
        over = tile;
        if (card.IsVisible) InvalidateArrange();
    }

    public void Hide() {
        wait.Stop();
        if (!card.IsVisible) return;
        card.IsVisible = false;
        card.Opacity = 0;
    }

    void Show() {
        // Korean words stay whole when the name wraps onto a second line; a card of several lines lists facts.
        text.Text = TextRules.KeepWords(words);
        text.TextAlignment = words.Contains('\n') ? TextAlignment.Left : TextAlignment.Center;
        bool appears = !card.IsVisible;
        if (appears) { card.Opacity = 0; card.IsVisible = true; }
        card.InvalidateMeasure();
        InvalidateMeasure();
        InvalidateArrange();
        if (appears) card.Opacity = 1;
    }

    protected override Size MeasureOverride(Size available) => default;

    protected override Size ArrangeOverride(Size room) {
        if (!card.IsVisible || room.Width < 20) return room;
        double widest = Math.Max(80, Math.Min(room.Width - 8, Math.Max(over.Width * 2, 300)));
        card.MaxWidth = widest;
        card.MinWidth = Math.Min(over.Width, widest);
        card.Measure(new Size(widest, double.PositiveInfinity));
        var size = card.DesiredSize;
        double left = Math.Max(4, Math.Min(over.X + over.Width / 2 - size.Width / 2, room.Width - size.Width - 4));
        double below = over.Bottom + 3, above = over.Y - size.Height - 3;
        double top = below + size.Height <= room.Height - 2 ? below
            : above >= 2 ? above
            : room.Height - over.Bottom > over.Y ? Math.Min(below, room.Height - size.Height - 2) : Math.Max(2, above);
        card.Arrange(new Rect(new Point(left, top), size));
        return room;
    }
}
