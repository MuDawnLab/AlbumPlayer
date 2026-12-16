using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>The order the person put the drives in: in the folder trees and in the list of drives to take out.</summary>
public static class DriveOrdering {
    /// <summary>Raised on the screen thread when the person moved a drive.</summary>
    public static event Action? Changed;

    public static IReadOnlyList<long> Now => DriveOrder.Parse(AppState.Settings.Ui(DriveOrder.Key));

    public static IReadOnlyList<DriveGroup> Sort(IReadOnlyList<DriveGroup> groups) => DriveOrder.Sort(groups, Now, g => g.VolumeId);

    /// <summary>Puts a drive before another (null: behind all that show). The folders' own order is not touched.</summary>
    public static void Move(Catalog catalog, bool hiddenToo, long id, long? before) {
        var shelf = catalog.Model.Shelf;
        var all = Sort(DriveGroup.Of(shelf)).Select(g => g.VolumeId).ToList();
        var shown = Sort(DriveGroup.Of(shelf.Where(f => !f.Hidden || hiddenToo))).Select(g => g.VolumeId).ToList();
        if (before == id) return;
        var order = Now.Concat(all.Where(a => !Now.Contains(a))).ToList();
        AppState.Remember(DriveOrder.Key, DriveOrder.ToStored(DriveOrder.Move(order, shown, id, before)));
        Changed?.Invoke();
    }
}

/// <summary>
/// The list of the folder tree, over it the line that shows where what is dragged would go, and what comes after the
/// tree: at the bottom while there is room left, else right behind the last row, scrolling with the rows. It is never
/// a row of the list (which makes only the rows in view), so what is typed in it and its cursor stay whatever happens
/// to the rows; the list only keeps as much room free behind its last row.
/// </summary>
sealed class TreeBody : Panel {
    public const double Edge = 4;
    /// <summary>Every row is as high as every other (26, to the screen's whole pixels), so where a row is needs no row to be made.</summary>
    public double RowHeight => list.GetRealizedContainers().FirstOrDefault(c => c.IsArrangeValid && c.Bounds.Height > 0)?.Bounds.Height ?? height;
    double height = 26;
    readonly ListBox list;
    readonly Control? after;
    readonly Border mark = new() { Height = 2, CornerRadius = new CornerRadius(1), IsVisible = false, IsHitTestVisible = false };
    (double Y, double Left)? line;
    readonly Border dropMark = new() { BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), IsVisible = false, IsHitTestVisible = false };
    int drop = -1;

    public TreeBody(ListBox list, Control? after) {
        this.list = list;
        this.after = after;
        ClipToBounds = true;
        mark[!Border.BackgroundProperty] = mark.GetResourceObservable("Accent").ToBinding();
        Children.Add(list);
        if (after != null) {
            Children.Add(after);
            list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) => {
                // (While it is being written in, rows coming and going leave it where it is.)
                if (e.ExtentDelta.Y != 0 && after.IsKeyboardFocusWithin) Reveal();
                InvalidateArrange();
            });
            // (The wheel over it moves the tree, as over a row.)
            after.PointerWheelChanged += (_, e) => {
                if (e.Handled || list.Scroll is not { } scroll) return;
                scroll.Offset = new Vector(0, Math.Clamp(scroll.Offset.Y - e.Delta.Y * 50, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
                e.Handled = true;
            };
            after.GotFocus += (_, _) => Reveal();
            after.AddHandler(TextBox.TextChangedEvent, (_, _) => { if (after.IsKeyboardFocusWithin) Reveal(); });
        }
        dropMark[!Border.BorderBrushProperty] = dropMark.GetResourceObservable("Accent").ToBinding();
        var wash = new Border { Opacity = 0.22 };
        wash[!Border.BackgroundProperty] = wash.GetResourceObservable("Accent").ToBinding();
        dropMark.Child = wash;
        Children.Add(dropMark);
        Children.Add(mark);
        list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => { if (drop >= 0) InvalidateArrange(); });
    }

    // Rows that come where the list had none before (a folder unfolded, the way to a folder) are not made by the toolkit until
    // the list is scrolled: it took its part in sight for as high as its rows were. Scrolled a hair and back, it makes them.
    bool filling;
    (Vector Offset, Size Viewport, Size Extent, int Count)? lastFill;
    bool Short => list.ItemsPanelRoot is VirtualizingStackPanel panel && list.Scroll is { } scroll && list.ItemCount > 0 &&
        panel.LastRealizedIndex < Math.Min(list.ItemCount - 1, (int)((scroll.Offset.Y + list.Bounds.Height - Edge - 1) / Math.Max(1, height)));

    void Fill() {
        try {
            if (!Short || list.Scroll is not { } scroll) return;
            var at = scroll.Offset;
            // The footer alone may fill the viewport. Repeating the same nudge cannot realize any more rows.
            if (at.Y >= list.ItemCount * height + Edge || lastFill == (at, scroll.Viewport, scroll.Extent, list.ItemCount)) return;
            lastFill = (at, scroll.Viewport, scroll.Extent, list.ItemCount);
            scroll.Offset = at.WithY(at.Y + 1 <= scroll.Extent.Height - scroll.Viewport.Height ? at.Y + 1 : Math.Max(0, at.Y - 1));
            list.UpdateLayout();
            scroll.Offset = at;
            InvalidateArrange();
        } finally { filling = false; }
    }

    /// <summary>The row dragged files would go into, by its number (-1: none). It is marked over the list, so it stays marked
    /// when the rows are made anew.</summary>
    public int Drop {
        get => drop;
        set { if (drop == value) return; drop = value; dropMark.IsVisible = value >= 0; InvalidateArrange(); }
    }

    public (double Y, double Left)? Line {
        get => line;
        set { if (line == value) return; line = value; mark.IsVisible = value != null; InvalidateArrange(); }
    }

    /// <summary>Scrolls to the end, where what comes after the tree is wholly in sight.</summary>
    public void Reveal() {
        if (list.Scroll is not { } scroll) return;
        double end = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        if (scroll.Offset.Y < end) scroll.Offset = new Vector(0, end);
    }

    protected override Size MeasureOverride(Size space) {
        if (after != null) {
            after.Measure(space.WithHeight(double.PositiveInfinity));
            var room = new Thickness(Edge, Edge, Edge, Edge + after.DesiredSize.Height);
            if (list.Padding != room) list.Padding = room;
        }
        list.Measure(space);
        mark.Measure(space);
        dropMark.Measure(space);
        return list.DesiredSize;
    }

    protected override Size ArrangeOverride(Size size) {
        list.Arrange(new Rect(size));
        height = RowHeight;
        if (!Short && !filling) lastFill = null;
        if (Short && !filling) { filling = true; Dispatcher.UIThread.Post(Fill, DispatcherPriority.Loaded); }
        if (after != null) {
            double high = after.DesiredSize.Height, rows = list.ItemCount * height + 2 * Edge;
            after.Arrange(new Rect(0, Math.Max(size.Height - high, rows - (list.Scroll?.Offset.Y ?? 0)), size.Width, high));
        }
        // (Not over what comes after the tree.)
        if (drop >= 0) dropMark.Arrange(new Rect(Edge, drop * height + Edge - (list.Scroll?.Offset.Y ?? 0), Math.Max(0, size.Width - 2 * Edge), height));
        if (line is { } l) mark.Arrange(new Rect(l.Left, Math.Clamp(l.Y - 1, 0, Math.Max(0, size.Height - 2)), Math.Max(0, size.Width - l.Left - 8), 2));
        return size;
    }
}
