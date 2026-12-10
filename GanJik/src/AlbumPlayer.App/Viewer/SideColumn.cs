using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The column at the right of a large view's picture, and the button at the end of the row under it that folds the column:
/// the settings of a thumbnail (Covers.CoverPane) and of a moving picture (Making.MovingPane) stand in the same place, as
/// wide, and fold the same way. What is in it scrolls inside it.
/// </summary>
static class SideColumn {
    /// <summary>How wide what is in the column is; it grows by what the names of its lines need with their keys behind them.</summary>
    public const double Inside = 276;
    /// <summary>The room around it (at the right: for the scroll bar, so it lies on nothing).</summary>
    public static readonly Thickness Around = new(12, 10, 14, 12);
    /// <summary>The whole column with nothing to grow by.</summary>
    public static double Whole => Inside + Around.Left + Around.Right;

    public static ScrollViewer Make(Control inside) {
        var side = new ScrollViewer { Content = inside, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        side[!TemplatedControl.BackgroundProperty] = side.GetResourceObservable("Panel").ToBinding();
        return side;
    }

    public static Button FoldButton(Action click) {
        var button = new Button { Classes = { "flat" }, MinWidth = 30, Padding = new Thickness(6, 2), Focusable = false };
        button.Click += (_, _) => click();
        return button;
    }

    /// <param name="words">What stands beside the arrow while the column is folded (null: the arrow alone).</param>
    /// <returns>What the button says is something else now (it may be wider or narrower).</returns>
    public static bool Show(Button foldButton, bool folded, LocalText show, LocalText fold, LocalText? words = null) {
        string text = !folded ? "▸" : words == null ? "◂" : "◂  " + words.Now;
        bool other = !Equals(foldButton.Content, text);
        if (other) foldButton.Content = text;
        ToolTip.SetTip(foldButton, TextRules.KeepWords((folded ? show : fold).Now));
        Avalonia.Automation.AutomationProperties.SetName(foldButton, (folded ? show : fold).Now);
        return other;
    }
}
