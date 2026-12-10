using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Making;

/// <summary>
/// The list of the five brightness types under the [밝기 종류] button. It opens in the column, under the button, so
/// nothing of the picture is covered. The row the pointer is on, or that ↑ ↓ move to, shows at once; a click, Enter,
/// or 1 to 5 chooses and closes; Esc puts back the type from before it opened; the 4 key pressed again goes to the
/// next row. A key it does not take, or a press anywhere else, closes it with what shows.
/// </summary>
public sealed class StyleList : Border {
    readonly Action<LightStyle> show;
    readonly List<(Panel Row, Border Mark, TextBlock Key, TextBlock Name, TextBlock Lag, TextBlock Check)> lines = new();
    TopLevel? watched;
    LightStyle before;
    int at;

    /// <summary>The button it opens under: a press on it is the button's own (it closes the list), not a press elsewhere.</summary>
    public Control? Owner { get; set; }

    /// <param name="show">A type to show now (chosen, gone through, or the one from before put back).</param>
    public StyleList(Action<LightStyle> show) {
        this.show = show;
        IsVisible = false;
        Padding = new Thickness(3);
        Margin = new Thickness(0, 4, 0, 4);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        MakingParts.Paint(this, BorderBrushProperty, "Line");
        var rows = new StackPanel { Spacing = 1 };
        for (int i = 0; i < Light.Order.Length; i++) {
            int index = i;
            var mark = new Border { CornerRadius = new CornerRadius(4), IsVisible = false };
            MakingParts.Paint(mark, BackgroundProperty, "Raised");
            var key = new TextBlock { FontSize = 12, Width = 16, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
            MakingParts.Paint(key, TextBlock.ForegroundProperty, "Subtle");
            var name = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var lag = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            MakingParts.Paint(lag, TextBlock.ForegroundProperty, "Subtle");
            var check = new TextBlock { FontSize = 13, Width = 18, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
            var grid = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(4, 3) };
            Avalonia.Controls.Grid.SetColumn(name, 1);
            Avalonia.Controls.Grid.SetColumn(lag, 2);
            Avalonia.Controls.Grid.SetColumn(check, 3);
            grid.Children.Add(key);
            grid.Children.Add(name);
            grid.Children.Add(lag);
            grid.Children.Add(check);
            var row = new Panel { Background = Brushes.Transparent, MinHeight = 26, Cursor = new Cursor(StandardCursorType.Hand), Children = { mark, grid } };
            row.PointerEntered += (_, _) => Go(index);
            row.PointerPressed += (_, e) => {
                if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                Choose(index);
            };
            rows.Children.Add(row);
            lines.Add((row, mark, key, name, lag, check));
        }
        Child = rows;
        Tx.Follow(this, _ => Write());
        DetachedFromVisualTree += (_, _) => Close();
    }

    /// <summary>Open, and seen (a list in a column that is folded away takes no keys).</summary>
    public bool IsOpen => IsVisible && IsEffectivelyVisible;

    /// <summary>Opens with the type in force now ✓; pressed while open, the next row (as the 4 key).</summary>
    public void Open(LightStyle now) {
        if (IsOpen) { Go((at + 1) % lines.Count); return; }
        before = now;
        at = Math.Max(0, Array.IndexOf(Light.Order, now));
        IsVisible = true;
        Write();
        Watch(true);
        // (Seen whole when the column has scrolled it away.)
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsOpen) this.BringIntoView(new Rect(Bounds.Size)); }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Closes with what shows.</summary>
    public void Close() {
        if (!IsVisible) return;
        IsVisible = false;
        Watch(false);
    }

    /// <summary>The keys that are the list's while it is open: true when the key was used. Another key closes it (with what shows)
    /// and goes on to do its own work.</summary>
    public bool Key(KeyCode key, KeyMods mods, bool repeat) {
        if (!IsVisible) return false;
        if (!IsOpen) { Close(); return false; }
        if (AppState.Settings.ViewerKeys().CommandFor(key, mods)?.Id == "brightnessStyle") { if (!repeat) Go((at + 1) % lines.Count); return true; }
        if (mods == KeyMods.None) {
            switch (key) {
                case KeyCode.Up: Go((at + lines.Count - 1) % lines.Count); return true;
                case KeyCode.Down: Go((at + 1) % lines.Count); return true;
                case KeyCode.Enter: if (!repeat) Choose(at); return true;
                case KeyCode.Escape: if (!repeat) { show(before); Close(); } return true;
            }
            int digit = key is >= KeyCode.D1 and <= KeyCode.D5 ? key - KeyCode.D1 : key is >= KeyCode.NumPad1 and <= KeyCode.NumPad5 ? key - KeyCode.NumPad1 : -1;
            if (digit >= 0) { if (!repeat) Choose(digit); return true; }
        }
        Close();
        return false;
    }

    // A row shown: the one the pointer is on or the keys went to.
    void Go(int index) {
        if (!IsOpen) return;
        at = index;
        Write();
        show(Light.Order[index]);
    }

    void Choose(int index) {
        at = index;
        show(Light.Order[index]);
        Close();
    }

    void Write() {
        for (int i = 0; i < lines.Count; i++) {
            var style = Light.Order[i];
            var line = lines[i];
            line.Key.Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            line.Name.Text = ViewerTexts.StyleName(style).Now;
            // No lag mark for this brightness style.
            line.Lag.Text = "";
            ToolTip.SetTip(line.Row, null);
            line.Check.Text = style == before ? "✓" : "";
            line.Mark.IsVisible = i == at;
        }
    }

    // While it is open, a press anywhere else in the window closes it, with what shows.
    void Watch(bool on) {
        watched?.RemoveHandler(PointerPressedEvent, Elsewhere);
        watched = on ? TopLevel.GetTopLevel(this) : null;
        watched?.AddHandler(PointerPressedEvent, Elsewhere, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    void Elsewhere(object? sender, PointerPressedEventArgs e) {
        if (e.Source is Visual v && (this.IsVisualAncestorOf(v) || ReferenceEquals(v, this) || Owner is { } owner && (ReferenceEquals(v, owner) || owner.IsVisualAncestorOf(v)))) return;
        Close();
    }
}
