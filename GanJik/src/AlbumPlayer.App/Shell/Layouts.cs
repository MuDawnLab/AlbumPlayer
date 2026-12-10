using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace AlbumPlayer.App.Shell;

/// <summary>Help with the screen toolkit's layout.</summary>
public static class Layouts {
    /// <summary>
    /// Makes this and everything inside it measure itself again at the next layout.
    /// What changes inside something hidden is taken off the layout's list without being measured, and showing it
    /// again later does not put it back: a name would keep the width of the name before, a list its old rows.
    /// Call this when something whose inside may have changed while it was hidden is shown again, and before
    /// asking how wide something wants to be right after its words were changed.
    /// </summary>
    public static void Renew(Control root) {
        root.InvalidateMeasure();
        foreach (var inside in root.GetVisualDescendants())
            if (inside is Layoutable one) one.InvalidateMeasure();
        // Whoever holds it measures it again, which reaches everything inside that is waiting.
        (root.GetVisualParent() as Layoutable)?.InvalidateMeasure();
    }

    /// <summary>How wide something wants to be with what it shows right now.</summary>
    public static double NaturalWidth(Control part) {
        Renew(part);
        part.Measure(new Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
        return part.DesiredSize.Width;
    }
}
