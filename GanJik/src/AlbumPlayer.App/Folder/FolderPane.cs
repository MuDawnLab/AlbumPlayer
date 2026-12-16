using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Folder;

/// <summary>File Explorer's views, in its own order.</summary>
public enum FolderViewKind { ExtraLarge, Large, Medium, Small, List, Details, Tiles, Content }

/// <summary>
/// The folders inside the folder on screen, in their own area apart from the photo tiles, like File Explorer: a
/// header ("Folders (7)", a fold arrow, a line across and the View list) that also divides them from the photos,
/// then the folders in the chosen view. The area sits above or below the photos (a setting) and never takes more
/// than about half the height; the rest scrolls inside it. When the page has no photos or videos at all, the
/// folders are all there is to see: they unfold by themselves and take the whole area.
/// One control draws only the folders in view, so a folder with thousands of folders opens like any other.
/// Nothing inside a folder is counted. An added folder's cards show up to three of its remembered pictures.
/// </summary>
public sealed class FolderPane : DockPanel {
    readonly Surface surface;
    readonly ScrollBar bar = new() { Orientation = Orientation.Vertical, AllowAutoHide = true, Focusable = false };
    readonly TextBlock title = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "subtle" } };
    readonly Avalonia.Controls.Shapes.Path arrow = Icons.Draw(Icons.Chevron, 8, "Subtle");
    readonly Button gatherButton = new() { Classes = { "plain" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 6, 0), IsVisible = false };
    readonly Button viewButton = new() { Classes = { "flat" }, FontSize = 12, MinHeight = 24 };
    readonly Panel body = new();
    IReadOnlyList<string> folders = [];
    IReadOnlyList<FoundFolder> found = [];
    readonly Dictionary<string, FoundFolder> foundByPath = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> modified = new(StringComparer.OrdinalIgnoreCase);
    bool isSearch, anyOffline;
    int driveCount;
    // The chosen folders by their paths, as they are written in the list: the list may change under them at any moment
    // (another program makes or deletes a folder), and a place in it then belongs to another folder.
    readonly HashSet<string> chosen = new(StringComparer.Ordinal);
    // Until something is chosen again: the folders that were chosen and left the list, and the new names of chosen folders
    // that are not in the list yet. (A folder renamed here is said to be so a moment before or after the list has it.)
    readonly HashSet<string> left = new(StringComparer.Ordinal), coming = new(StringComparer.Ordinal);
    bool folded, onlyFolders, foldedHere;
    string where = "";
    double offset;
    int hover = -1;
    Catalog? catalog;

    public event Action<string>? Opened;
    public event Action<string?, Control>? MenuAsked;
    /// <summary>True when tiles selected in the other pane should stay selected.</summary>
    internal event Action<bool>? Taken;
    internal bool PickMode { get; set; }
    internal int ChosenCount => chosen.Count;
    /// <summary>Its height or fold changed: the window places it again.</summary>
    public event Action? Resized;
    /// <summary>A folder was pressed and pulled away: the chosen folders are being dragged.</summary>
    public event Action<PointerPressedEventArgs, IReadOnlyList<string>>? DragAsked;
    /// <summary>[View all found together] in the search header was clicked.</summary>
    public event Action<IReadOnlyList<FoundFolder>>? GatherAsked;

    /// <summary>Search metadata for a shown folder path, or null when not in folder-search mode.</summary>
    public FoundFolder? FoundOf(string path) => isSearch && foundByPath.TryGetValue(path, out var hit) ? hit : null;

    PointerPressedEventArgs? pressArgs;
    Point pressAt;
    int pressFolder = -1;
    string? dropMark;

    /// <summary>The folder at a point of the area (in its own units), or null.</summary>
    public string? FolderAtPoint(Point inPane) {
        if (!body.IsVisible) return null;
        var at = this.TranslatePoint(inPane, surface);
        if (at == null || at.Value.Y < 0) return null;
        int folder = FolderAt(at.Value);
        return folder >= 0 ? folders[folder] : null;
    }

    /// <summary>The pictures were let go while the windows were minimized: those in view are asked for again (drawing asks).</summary>
    public void AskAgain() => surface.InvalidateVisual();

    /// <summary>The folder dragged files would go into is marked (null: none).</summary>
    public void MarkDrop(string? folder) {
        if (string.Equals(dropMark, folder, StringComparison.OrdinalIgnoreCase)) return;
        dropMark = folder;
        surface.InvalidateVisual();
    }

    public void ClearChosen() {
        left.Clear();
        coming.Clear();
        if (chosen.Count == 0) return;
        chosen.Clear();
        surface.InvalidateVisual();
    }

    /// <summary>A folder was given another name: when it was chosen, it stays chosen under its new one.</summary>
    public void Renamed(string from, string to) {
        if (!PathText.Same(PathText.Parent(from) ?? "", PathText.Parent(to) ?? "")) return;   // (moved away, not renamed)
        if (InList(chosen, from) is { } was) chosen.Remove(was);
        else if (InList(left, from) is { } gone) left.Remove(gone);
        else return;
        coming.Add(to);
        Arrive();
        surface.InvalidateVisual();
    }

    // A path as it is written here: exactly so, or else the only one that differs by capital letters alone.
    static string? InList(IEnumerable<string> list, string path) {
        string? alike = null;
        int count = 0;
        foreach (string one in list) {
            if (string.Equals(one, path, StringComparison.Ordinal)) return one;
            if (string.Equals(one, path, StringComparison.OrdinalIgnoreCase)) { alike = one; count++; }
        }
        return count == 1 ? alike : null;
    }

    void Arrive() {
        foreach (string path in coming.ToList())
            if (InList(folders, path) is { } here) { coming.Remove(path); chosen.Add(here); }
    }

    // The list is another one now: what is chosen is the same folders, and one that is no longer there is not chosen.
    void Keep() {
        if (chosen.Count == 0 && coming.Count == 0) return;
        var now = new HashSet<string>(folders, StringComparer.Ordinal);
        foreach (string path in chosen.ToList()) {
            if (now.Contains(path)) continue;
            chosen.Remove(path);
            if (InList(folders, path) is { } here) chosen.Add(here); else left.Add(path);
        }
        Arrive();
    }

    public FolderPane() {
        LastChildFill = true;
        Focusable = true;
        folded = AppState.Settings.UiFlag("foldersFolded");
        var header = new DockPanel { Margin = new Thickness(8, 3, 8, 3), LastChildFill = true };
        var fold = new Button { Classes = { "flat" }, Padding = new Thickness(4, 2, 8, 2), MinHeight = 24 };
        fold.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Border { Width = 14, Child = arrow }, title } };
        title.Margin = new Thickness(4, 0, 0, 0);
        fold.Click += (_, _) => SetFolded(!IsFolded);
        SetDock(fold, Dock.Left);
        header.Children.Add(fold);
        viewButton.Click += (_, _) => OpenViewList();
        SetDock(viewButton, Dock.Right);
        header.Children.Add(viewButton);
        gatherButton.Click += (_, _) => { if (found.Count > 0) GatherAsked?.Invoke(found); };
        SetDock(gatherButton, Dock.Right);
        header.Children.Add(gatherButton);
        header.SizeChanged += (_, e) => { if (e.WidthChanged && isSearch) UpdateGatherLabel(); };
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) };
        line[!Border.BackgroundProperty] = line.GetResourceObservable("Line").ToBinding();
        header.Children.Add(line);
        SetDock(header, Dock.Top);
        Children.Add(header);
        surface = new Surface(this);
        body.Children.Add(surface);
        bar.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(bar);
        Children.Add(body);
        bar.ValueChanged += (_, e) => { offset = e.NewValue; surface.InvalidateVisual(); };
        IsVisible = false;
        Tx.Follow(this, _ => Texts());
        AppState.Follow(this, () => surface.InvalidateVisual());
        AttachedToVisualTree += (_, _) => {
            catalog = AppState.Catalog;
            if (catalog == null) return;
            catalog.TilesArrived += surface.InvalidateVisual;
            // The drives' names come in a moment after the first screen (each drive is asked on its own).
            catalog.ModelChanged += surface.InvalidateVisual;
        };
        DetachedFromVisualTree += (_, _) => {
            if (catalog != null) { catalog.TilesArrived -= surface.InvalidateVisual; catalog.ModelChanged -= surface.InvalidateVisual; catalog.Tiles.Want(this, []); }
            catalog = null;
        };
    }

    public FolderViewKind View => (FolderViewKind)Math.Clamp(AppState.Settings.UiNumber("folderView", 1, 0, 7), 0, 7);
    public bool IsFolded => onlyFolders ? foldedHere : folded;
    /// <summary>True when the folders are all the page has: they then take the whole area.</summary>
    public bool FillsArea => onlyFolders && !foldedHere && folders.Count > 0;
    public IReadOnlyList<string> Chosen => folders.Where(chosen.Contains).ToList();
    public int Count => folders.Count;

    public void Unfold() => SetFolded(false);

    void SetFolded(bool value) {
        // Folding here, where the folders are all there is, lasts only while this folder is open: the remembered
        // choice is for folders that also have photos.
        if (onlyFolders) foldedHere = value;
        else { folded = value; AppState.Remember("foldersFolded", value ? "1" : null); }
        Texts();
        Layouts.Renew(this);
        Resized?.Invoke();
    }

    /// <summary>Shows these folders (none: the area hides).</summary>
    public void Show(IReadOnlyList<string> list, bool noFiles, string place, FolderListing? listing, IReadOnlyList<FoundFolder>? foundList = null) {
        if (armed && !list.SequenceEqual(folders, StringComparer.OrdinalIgnoreCase)) EndRange();   // (a range being drawn counts the folders of before)
        folders = list;
        found = foundList ?? [];
        isSearch = found.Count > 0;
        foundByPath.Clear();
        anyOffline = false;
        modified.Clear();
        if (isSearch) {
            var driveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in found) {
                foundByPath.TryAdd(item.Path, item);
                driveKeys.Add(item.DriveKey);
                if (item.Offline) anyOffline = true;
                if (item.ModifiedFt > 0) modified[item.Path] = item.ModifiedFt;
            }
            driveCount = Math.Max(1, driveKeys.Count);
        } else {
            driveCount = 0;
            if (listing != null) foreach (var folder in listing.Folders) modified[PathText.Join(listing.Path, folder.Name)] = folder.ModifiedFt;
        }
        if (!string.Equals(where, place, StringComparison.OrdinalIgnoreCase)) { where = place; foldedHere = false; offset = 0; ClearChosen(); }
        Keep();
        onlyFolders = noFiles;
        bool comesBack = !IsVisible && folders.Count > 0;
        IsVisible = folders.Count > 0;
        Texts();
        // Its words may have changed while it was hidden (a page without folders): measured anew now that it shows.
        if (comesBack) Layouts.Renew(this);
        surface.InvalidateMeasure();
        surface.InvalidateVisual();
        Resized?.Invoke();
    }

    void Texts() {
        if (isSearch) {
            title.Text = found.Count == 1 && driveCount == 1 ? FolderTexts.FoundFolderOne.Now
                : driveCount == 1 ? FolderTexts.FoundFoldersOneDrive.Format(found.Count)
                : FolderTexts.FoundFolders.Format(found.Count, driveCount);
            gatherButton.IsVisible = true;
            UpdateGatherLabel();
            ToolTip.SetTip(gatherButton, FolderTexts.GatherFoundTip.Now);
        } else {
            bool drives = folders.Count > 0 && folders.All(IsDrive);
            title.Text = (drives ? FolderTexts.Drives : FolderTexts.Folders).Format(folders.Count);
            gatherButton.IsVisible = false;
        }
        viewButton.Content = FolderTexts.View.Now + "  ▾";
        ToolTip.SetTip(viewButton, FolderTexts.ViewTip.Now);
        arrow.RenderTransform = new RotateTransform(IsFolded ? 0 : 90);
        body.IsVisible = !IsFolded;
    }

    void UpdateGatherLabel() {
        double width = Bounds.Width;
        bool narrow = width > 0 && width < 560;
        gatherButton.Content = (narrow ? FolderTexts.GatherFoundShort : FolderTexts.GatherFound).Now;
    }

    static readonly (FolderViewKind Kind, LocalText Name)[] Views = [
        (FolderViewKind.ExtraLarge, FolderTexts.ViewExtraLarge), (FolderViewKind.Large, FolderTexts.ViewLarge), (FolderViewKind.Medium, FolderTexts.ViewMedium),
        (FolderViewKind.Small, FolderTexts.ViewSmall), (FolderViewKind.List, FolderTexts.ViewList), (FolderViewKind.Details, FolderTexts.ViewDetails),
        (FolderViewKind.Tiles, FolderTexts.ViewTiles), (FolderViewKind.Content, FolderTexts.ViewContent),
    ];

    /// <summary>The views as lines of a menu. One chosen there is every window's.</summary>
    internal static List<MenuEntry> ViewEntries() {
        int now = AppState.Settings.UiNumber("folderView", 1, 0, 7);
        return Views.Select(v => new MenuEntry(v.Name.Now, () => {
            AppState.Remember("folderView", ((int)v.Kind).ToString(CultureInfo.InvariantCulture));
            foreach (var window in AlbumPlayer.App.Windows.FolderWindows.Open_) window.Pane.ViewChanged();
        }) { Marked = (int)v.Kind == now }).ToList();
    }

    void OpenViewList() {
        var rows = new StackPanel { MinWidth = 170 };
        var list = new Flyout { Content = rows, Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var (kind, name) in Views)
            rows.Children.Add(Icons.Row(name.Now, () => {
                list.Hide();
                AppState.Remember("folderView", ((int)kind).ToString(CultureInfo.InvariantCulture));
                ViewChanged();
            }, marked: kind == View));
        list.ShowAt(viewButton);
    }

    /// <summary>Another way of showing the folders was chosen, here or in the options.</summary>
    internal void ViewChanged() {
        offset = 0;
        surface.InvalidateMeasure();
        surface.InvalidateVisual();
        Resized?.Invoke();
    }

    // ----- sizes of each view -----

    (double Width, double Height, double Icon, bool Rows) Cell(double available) {
        if (isSearch) {
            return View switch {
                FolderViewKind.ExtraLarge => (164, anyOffline ? 186 : 170, 84, false),
                FolderViewKind.Large => (148, anyOffline ? 148 : 132, 54, false),
                FolderViewKind.Medium => (132, anyOffline ? 122 : 106, 36, false),
                FolderViewKind.Small => (270, anyOffline ? 54 : 40, 16, false),
                FolderViewKind.List => (270, anyOffline ? 54 : 40, 16, false),
                FolderViewKind.Tiles => (270, anyOffline ? 66 : 54, 34, false),
                FolderViewKind.Details => (Math.Max(120, available), anyOffline ? 48 : 38, 16, true),
                _ => (Math.Max(120, available), anyOffline ? 60 : 48, 28, true),
            };
        }
        return View switch {
            FolderViewKind.ExtraLarge => (150, 146, 96, false),
            FolderViewKind.Large => (112, 106, 62, false),
            FolderViewKind.Medium => (86, 82, 40, false),
            FolderViewKind.Small => (210, 26, 16, false),
            FolderViewKind.List => (250, 24, 16, false),
            FolderViewKind.Tiles => (250, 54, 34, false),
            FolderViewKind.Details => (Math.Max(120, available), 26, 16, true),
            _ => (Math.Max(120, available), 44, 28, true),
        };
    }

    int Columns(double available, out double cellWidth, out double cellHeight) {
        var cell = Cell(available);
        cellHeight = cell.Height;
        if (cell.Rows) { cellWidth = available; return 1; }
        int columns = Math.Max(1, (int)Math.Floor(available / cell.Width));
        // Cells share the row's width, so the folders line up with both edges.
        cellWidth = View is FolderViewKind.ExtraLarge or FolderViewKind.Large or FolderViewKind.Medium ? cell.Width : available / columns;
        return columns;
    }

    double HeaderRow => View == FolderViewKind.Details ? 24 : 0;

    /// <summary>The height the folders want in this width (the header line and all rows).</summary>
    public double ContentHeight(double available) {
        if (folders.Count == 0 || IsFolded) return 0;
        int columns = Columns(Math.Max(60, available - 14), out _, out double cellHeight);
        return HeaderRow + Math.Ceiling(folders.Count / (double)columns) * cellHeight + 6;
    }

    /// <summary>The whole area's height for a room this big: its header, and the folders up to about half the room
    /// (all of it when the folders are all there is).</summary>
    public double WantedHeight(double availableWidth, double roomHeight) {
        if (folders.Count == 0) return 0;
        const double header = 30;
        if (IsFolded) return header;
        if (FillsArea) return roomHeight;
        return header + Math.Min(ContentHeight(availableWidth), Math.Max(80, roomHeight * 0.5 - header));
    }

    // "E:\" or "E:": a drive by its letter (a shared folder of another computer is not one).
    static bool IsDrive(string path) => path.Length is 2 or 3 && path[1] == ':';

    /// <summary>What a folder is called here: its name; for a drive, as File Explorer writes it, "Name (E:)".</summary>
    internal string NameOf(string path) {
        if (!IsDrive(path)) return PathText.NameOf(path);
        string letter = path[..1];
        var drive = catalog?.Drives.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
        return drive is { Label.Length: > 0 } ? drive.Label + " (" + letter.ToUpperInvariant() + ":)" : letter.ToUpperInvariant() + ":";
    }

    int FolderAt(Point point) {
        double available = surface.Bounds.Width - 6;
        int columns = Columns(available, out double cellWidth, out double cellHeight);
        double y = point.Y + offset - HeaderRow, x = point.X - 6;
        if (y < 0 || x < 0) return -1;
        int column = (int)(x / cellWidth), row = (int)(y / cellHeight);
        if (column >= columns) return -1;
        int at = row * columns + column;
        return at >= 0 && at < folders.Count ? at : -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(surface);
        if (point.Position.Y < 0 || !body.IsVisible) return;
        // The scroll bar and the line of column names keep their own clicks: nothing is let go, no range begins, no menu opens.
        if (OnBar(e.Source) || point.Position.Y + offset < HeaderRow) return;
        int at = FolderAt(point.Position);
        bool control = PickMode || (e.KeyModifiers & KeyModifiers.Control) != 0;
        if (point.Properties.IsLeftButtonPressed) {
            bool doubleOpen = AppState.Settings.Get(AppSettings.OpenBy) != AppSettings.OpenSingle;
            if (at >= 0 && e.ClickCount == 2) {
                if (doubleOpen || PickMode) Opened?.Invoke(folders[at]);
                e.Handled = true;
                return;
            }
            string? path = at >= 0 ? folders[at] : null;
            bool keep = !control && path != null && chosen.Contains(path);
            if (!control && !keep) ClearChosen();
            if (path != null && !keep && !chosen.Remove(path)) chosen.Add(path);
            if (at >= 0 && !control) { pressArgs = e; pressAt = point.Position; pressFolder = at; } else pressFolder = -1;
            if (at < 0) Arm(e, point.Position, right: false, control);
            Taken?.Invoke(control);
            Focus();
            surface.InvalidateVisual();
            e.Handled = true;
        } else if (point.Properties.IsRightButtonPressed) {
            // Drawn with from anywhere; let go without drawing, it opens the menu.
            Arm(e, point.Position, right: true, control);
            e.Handled = true;
        }
    }

    bool OnBar(object? source) => source is Visual visual && (ReferenceEquals(visual, bar) || bar.IsVisualAncestorOf(visual));

    // ----- a range, as over the tiles: the right button anywhere, the left one from empty space -----

    bool armed, drawing, drawRight, drawAdds;
    Point drawFrom, drawTo;   // (on the whole list, however far it is scrolled)
    HashSet<string> drawBase = new();

    void Arm(PointerPressedEventArgs e, Point at, bool right, bool control) {
        armed = true;
        drawRight = right;
        drawAdds = control;
        drawFrom = drawTo = new Point(at.X, at.Y + offset);
        drawBase = control ? new HashSet<string>(chosen, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        e.Pointer.Capture(this);
    }

    void Draw(Point at) {
        drawTo = new Point(at.X, at.Y + offset);
        if (!drawing) {
            if (Math.Abs(drawTo.X - drawFrom.X) < 4 && Math.Abs(drawTo.Y - drawFrom.Y) < 4) return;
            drawing = true;
            hover = -1;
            ToolTip.SetTip(surface, null);
        }
        var area = new Rect(drawFrom, drawTo).Normalize();   // (drawn upward or to the left as well)
        ClearChosen();
        foreach (string folder in drawBase) chosen.Add(folder);
        int columns = Columns(surface.Bounds.Width - 6, out double cellWidth, out double cellHeight);
        int first = Math.Max(0, (int)Math.Floor((area.Top - HeaderRow) / cellHeight)), last = (int)Math.Floor((area.Bottom - HeaderRow) / cellHeight);
        for (int row = first; row <= last && row * columns < folders.Count; row++)
            for (int column = 0; column < columns; column++) {
                int folder = row * columns + column;
                if (folder >= folders.Count) break;
                // What was chosen before and is touched is let go again (Ctrl), as in File Explorer.
                if (new Rect(6 + column * cellWidth, HeaderRow + row * cellHeight, cellWidth, cellHeight).Deflate(1).Intersects(area) && !chosen.Add(folders[folder])) chosen.Remove(folders[folder]);
            }
        Taken?.Invoke(drawAdds);
        surface.InvalidateVisual();
    }

    void EndRange() {
        if (drawing) surface.InvalidateVisual();
        armed = drawing = false;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (pressFolder >= 0) {
            int clicked = pressFolder;
            pressFolder = -1;
            pressArgs = null;
            if (AppState.Settings.Get(AppSettings.OpenBy) == AppSettings.OpenSingle && clicked < folders.Count && FolderAt(e.GetPosition(surface)) == clicked)
                Opened?.Invoke(folders[clicked]);
        }
        if (!armed) return;
        // (Read before the mouse is let go: that ends the range.)
        bool menu = drawRight && !drawing;
        EndRange();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!menu) return;   // no menu after drawing
        int at = FolderAt(e.GetPosition(surface));
        if (at >= 0 && !chosen.Contains(folders[at])) {
            ClearChosen();
            chosen.Add(folders[at]);
            Taken?.Invoke(false);
            surface.InvalidateVisual();
        }
        MenuAsked?.Invoke(at >= 0 ? folders[at] : null, surface);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) {
        base.OnPointerCaptureLost(e);
        EndRange();
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        if (armed) {
            var held = e.GetCurrentPoint(surface);
            if (!(drawRight ? held.Properties.IsRightButtonPressed : held.Properties.IsLeftButtonPressed)) EndRange();
            else Draw(held.Position);
            return;
        }
        if (pressArgs != null) {
            var now = e.GetPosition(surface);
            if (!e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) { pressArgs = null; pressFolder = -1; }
            else if (Math.Abs(now.X - pressAt.X) > 6 || Math.Abs(now.Y - pressAt.Y) > 6) {
                var began = pressArgs;
                pressArgs = null;
                pressFolder = -1;
                if (Chosen is { Count: > 0 } pulled) {
                    var online = isSearch ? pulled.Where(p => FoundOf(p)?.Offline != true).ToList() : pulled;
                    if (online.Count > 0) DragAsked?.Invoke(began, online);
                }
                return;
            }
        }
        int at = body.IsVisible ? FolderAt(e.GetPosition(surface)) : -1;
        if (at == hover) return;
        hover = at;
        if (at >= 0 && isSearch && at < found.Count) {
            var item = found[at];
            ToolTip.SetTip(surface, item.Offline
                ? item.Name + "\n" + item.LocationLine + "\n" + FolderTexts.OfflineFolder.Now + "\n" + item.Path
                : item.Name + "\n" + item.LocationLine + "\n" + item.Path);
        } else {
            ToolTip.SetTip(surface, at >= 0 ? folders[at] : null);
        }
        surface.InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) {
        base.OnPointerExited(e);
        if (hover < 0) return;
        hover = -1;
        surface.InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        if (!body.IsVisible || bar.Maximum <= 0) return;
        bar.Value = Math.Clamp(offset - e.Delta.Y * 60, 0, bar.Maximum);
        e.Handled = true;
    }

    // For the checks.
    internal Control DrawingSurface => surface;
    /// <summary>For the checks: these folders are the chosen ones, as after clicks on them.</summary>
    internal void ChooseForChecks(params string[] paths) { chosen.Clear(); foreach (string path in paths) chosen.Add(path); surface.InvalidateVisual(); }
    internal IReadOnlyList<string> Shown => folders;

    sealed class Surface : Control, ICustomHitTest {
        readonly FolderPane pane;
        public Surface(FolderPane pane) { this.pane = pane; ClipToBounds = true; }

        /// <summary>All of it takes the mouse, also where nothing is drawn (the end of a row, below the last folder).</summary>
        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        IBrush Brush(string key) =>
            Application.Current != null && Application.Current.TryGetResource(key, ActualThemeVariant, out object? value) && value is IBrush brush ? brush : Brushes.Gray;

        protected override Size ArrangeOverride(Size final) {
            var size = base.ArrangeOverride(final);
            double content = pane.ContentHeight(final.Width);
            pane.bar.Maximum = Math.Max(0, content - final.Height);
            pane.bar.ViewportSize = final.Height;
            pane.bar.LargeChange = Math.Max(1, final.Height * 0.9);
            bool wanted = pane.bar.Maximum > 0.5;
            if (wanted != pane.bar.IsVisible) {
                pane.bar.IsVisible = wanted;
                if (wanted) Layouts.Renew(pane.bar);   // its sizes changed while it was out of sight
            }
            if (pane.offset > pane.bar.Maximum) { pane.offset = pane.bar.Maximum; pane.bar.Value = pane.offset; }
            return size;
        }

        public override void Render(DrawingContext context) {
            var folders = pane.folders;
            if (folders.Count == 0) return;
            IBrush text = Brush("Text"), subtle = Brush("Subtle"), raised = Brush("Raised"), accent = Brush("Accent"), lineBrush = Brush("Line");
            var family = Application.Current != null && Application.Current.TryGetResource("AppFont", ActualThemeVariant, out object? font) && font is FontFamily f ? f : FontFamily.Default;
            var typeface = new Typeface(family);
            var pen = new Pen(subtle, 1.3);
            var view = pane.View;
            double available = Bounds.Width - 6;
            int columns = pane.Columns(available, out double cellWidth, out double cellHeight);
            var cell = pane.Cell(available);
            double header = pane.HeaderRow;
            FormattedText Words(string words, double size, IBrush brush, double width, int lines, TextAlignment align) =>
                new(words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush) {
                    MaxTextWidth = Math.Max(10, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = align,
                };
            if (header > 0) {
                context.DrawText(Words(FolderTexts.ColumnName.Now, 11.5, subtle, available * 0.6, 1, TextAlignment.Left), new Point(6 + 30, 4 - Math.Min(pane.offset, header)));
                context.DrawText(Words(FolderTexts.ColumnModified.Now, 11.5, subtle, 200, 1, TextAlignment.Left), new Point(6 + available * 0.62, 4 - Math.Min(pane.offset, header)));
            }
            int firstRow = Math.Max(0, (int)Math.Floor((pane.offset - header) / cellHeight)), lastRow = (int)Math.Ceiling((pane.offset + Bounds.Height - header) / cellHeight);
            var catalog = pane.catalog;
            var wants = new List<TileWant>();
            var folderDrawing = Geometry.Parse(Icons.Folder);
            var driveDrawing = Geometry.Parse(Icons.Drive);
            for (int row = firstRow; row <= lastRow; row++) {
                for (int column = 0; column < columns; column++) {
                    int at = row * columns + column;
                    if (at >= folders.Count) break;
                    string path = folders[at];
                    var box = new Rect(6 + column * cellWidth, header + row * cellHeight - pane.offset, cellWidth, cellHeight);
                    if (pane.dropMark != null && string.Equals(pane.dropMark, path, StringComparison.OrdinalIgnoreCase)) context.DrawRectangle(raised, new Pen(accent, 1.5), box.Deflate(1.5), 6, 6);
                    else if (pane.chosen.Contains(path)) context.FillRectangle(new SolidColorBrush(((accent as ISolidColorBrush)?.Color ?? Colors.DodgerBlue), 0.22), box.Deflate(1), 6);
                    else if (at == pane.hover) context.FillRectangle(raised, box.Deflate(1), 6);
                    string name = pane.NameOf(path);
                    FoundFolder? hit = pane.isSearch && at < pane.found.Count ? pane.found[at] : null;
                    bool offline = hit?.Offline == true;
                    var geometry = IsDrive(path) ? driveDrawing : folderDrawing;
                    bool iconAbove = view is FolderViewKind.ExtraLarge or FolderViewKind.Large or FolderViewKind.Medium;
                    Rect iconBox = iconAbove ? new Rect(box.X + (box.Width - cell.Icon) / 2, box.Y + 6, cell.Icon, cell.Icon)
                        : new Rect(box.X + 6, box.Y + (box.Height - cell.Icon) / 2, cell.Icon, cell.Icon);
                    using var dim = offline ? context.PushOpacity(0.55) : default;
                    // The folder drawing, scaled to its box (drawn in an 18 by 18 space).
                    using (context.PushTransform(Matrix.CreateScale(iconBox.Width / 18, iconBox.Width / 18) * Matrix.CreateTranslation(iconBox.X, iconBox.Y + iconBox.Height * 0.04)))
                        context.DrawGeometry(null, new Pen(subtle, Math.Max(1.3, cell.Icon / 26) * 18 / iconBox.Width) { LineJoin = PenLineJoin.Round }, geometry);
                    if (iconAbove && catalog != null && !offline) DrawPictures(context, catalog, path, iconBox, wants);
                    if (hit != null) {
                        if (iconAbove) {
                            double w = box.Width - 8;
                            var titleText = Words(name, 12, text, w, 1, TextAlignment.Center);
                            double y = iconBox.Bottom + 4;
                            context.DrawText(titleText, new Point(box.X + 4, y));
                            y += titleText.Height + 2;
                            var locText = Words(hit.LocationLine, 10.5, subtle, w, 1, TextAlignment.Center);
                            context.DrawText(locText, new Point(box.X + 4, y));
                            if (offline) {
                                y += locText.Height + 1;
                                var offText = Words(FolderTexts.OfflineFolder.Now, 10, subtle, w, 1, TextAlignment.Center);
                                context.DrawText(offText, new Point(box.X + 4, y));
                            }
                        } else if (view is FolderViewKind.Details or FolderViewKind.Content) {
                            double nameWidth = available * 0.6 - 30;
                            double titleSize = view == FolderViewKind.Content ? 13 : 12.5;
                            var titleText = Words(name, titleSize, text, nameWidth, 1, TextAlignment.Left);
                            var locText = Words(hit.LocationLine, 11, subtle, nameWidth, 1, TextAlignment.Left);
                            FormattedText? offText = offline ? Words(FolderTexts.OfflineFolder.Now, 10, subtle, nameWidth, 1, TextAlignment.Left) : null;
                            double totalH = titleText.Height + 1 + locText.Height + (offText != null ? 1 + offText.Height : 0);
                            double y = box.Y + Math.Max(2, (box.Height - totalH) / 2);
                            context.DrawText(titleText, new Point(iconBox.Right + 8, y));
                            context.DrawText(locText, new Point(iconBox.Right + 8, y + titleText.Height + 1));
                            if (offText != null) context.DrawText(offText, new Point(iconBox.Right + 8, y + titleText.Height + 1 + locText.Height + 1));
                            if (pane.modified.TryGetValue(path, out long when) && when > 0) {
                                var date = Words(DateTime.FromFileTime(when).ToString("g", L.Culture), 12, subtle, 200, 1, TextAlignment.Left);
                                context.DrawText(date, new Point(6 + available * 0.62, box.Y + (box.Height - date.Height) / 2));
                            }
                            if (view == FolderViewKind.Content) context.DrawLine(new Pen(lineBrush, 1), new Point(box.X + 6, box.Bottom - 0.5), new Point(box.Right - 6, box.Bottom - 0.5));
                        } else {
                            double w = box.Width - cell.Icon - (view == FolderViewKind.Tiles ? 22 : 18);
                            double x = iconBox.Right + (view == FolderViewKind.Tiles ? 9 : 7);
                            double titleSize = view == FolderViewKind.Tiles ? 13 : 12.5;
                            var titleText = Words(name, titleSize, text, w, 1, TextAlignment.Left);
                            var locText = Words(hit.LocationLine, view == FolderViewKind.Tiles ? 11.5 : 10.5, subtle, w, 1, TextAlignment.Left);
                            FormattedText? offText = offline ? Words(FolderTexts.OfflineFolder.Now, 10, subtle, w, 1, TextAlignment.Left) : null;
                            double totalH = titleText.Height + 1 + locText.Height + (offText != null ? 1 + offText.Height : 0);
                            double y = box.Y + Math.Max(2, (box.Height - totalH) / 2);
                            context.DrawText(titleText, new Point(x, y));
                            context.DrawText(locText, new Point(x, y + titleText.Height + 1));
                            if (offText != null) context.DrawText(offText, new Point(x, y + titleText.Height + 1 + locText.Height + 1));
                        }
                    } else if (iconAbove) {
                        NameUnder(name, 12, text, typeface, box.Width - 8).Draw(context, new Point(box.X + 4, iconBox.Bottom + 5));
                    } else if (view is FolderViewKind.Details or FolderViewKind.Content) {
                        double nameWidth = available * 0.6 - 30;
                        var words = Words(name, view == FolderViewKind.Content ? 13 : 12.5, text, nameWidth, 1, TextAlignment.Left);
                        context.DrawText(words, new Point(iconBox.Right + 8, box.Y + (box.Height - words.Height) / 2));
                        if (pane.modified.TryGetValue(path, out long when) && when > 0) {
                            var date = Words(DateTime.FromFileTime(when).ToString("g", L.Culture), 12, subtle, 200, 1, TextAlignment.Left);
                            context.DrawText(date, new Point(6 + available * 0.62, box.Y + (box.Height - date.Height) / 2));
                        }
                        if (view == FolderViewKind.Content) context.DrawLine(new Pen(lineBrush, 1), new Point(box.X + 6, box.Bottom - 0.5), new Point(box.Right - 6, box.Bottom - 0.5));
                    } else if (view == FolderViewKind.Tiles) {
                        var words = Words(name, 13, text, box.Width - cell.Icon - 22, 1, TextAlignment.Left);
                        context.DrawText(words, new Point(iconBox.Right + 9, box.Y + 9));
                        var kind = Words(PathText.IsRoot(path) ? FolderTexts.Drive.Now : FolderTexts.FileFolder.Now, 11.5, subtle, box.Width - cell.Icon - 22, 1, TextAlignment.Left);
                        context.DrawText(kind, new Point(iconBox.Right + 9, box.Y + 9 + words.Height + 2));
                    } else {
                        var words = Words(name, 12.5, text, box.Width - cell.Icon - 18, 1, TextAlignment.Left);
                        context.DrawText(words, new Point(iconBox.Right + 7, box.Y + (box.Height - words.Height) / 2));
                    }
                }
            }
            if (pane.drawing) {
                var area = new Rect(pane.drawFrom.WithY(pane.drawFrom.Y - pane.offset), pane.drawTo.WithY(pane.drawTo.Y - pane.offset)).Normalize();
                context.DrawRectangle(new SolidColorBrush((accent as ISolidColorBrush)?.Color ?? Colors.DodgerBlue, 0.16), new Pen(accent, 1), area);
            }
            catalog?.Tiles.Want(pane, wants);
        }

        // A name under its drawing: two lines, then "…", broken between words only (the old app's WrapWithOverflow). Korean written
        // in one long word is broken where it has to be.
        static TextLayout NameUnder(string name, double size, IBrush brush, Typeface typeface, double width) {
            TextLayout Lay(string words) => new(words, typeface, size, brush, TextAlignment.Center, TextWrapping.WrapWithOverflow, TextTrimming.CharacterEllipsis, maxWidth: Math.Max(10, width), maxLines: 2);
            string kept = TextRules.KeepWords(name);
            var laid = Lay(kept);
            return kept.Length != name.Length && laid.TextLines is [{ HasCollapsed: true }] ? Lay(name) : laid;
        }

        // Up to three pictures of what is remembered inside an added folder, fanned over its drawing. Only pictures
        // already kept on C: are used: showing folders never reads an original.
        void DrawPictures(DrawingContext context, Catalog catalog, string folder, Rect iconBox, List<TileWant> wants) {
            var listing = catalog.Listings.Find(folder);
            if (listing == null || listing.Files.Count == 0) return;
            double size = iconBox.Width * 0.46;
            int drawn = 0;
            foreach (var file in listing.Files) {
                if (!file.TileSaved) continue;
                var want = catalog.WantFor(new Tile { Folder = listing.Path, File = file, CaseExact = listing.CaseSensitive }, (int)Math.Ceiling(size * 2.5));
                if (want.SavedFile == null) continue;
                // Never the original: only what is kept on C:.
                want = want with { SaveTo = null, SavedIsFinal = true };
                wants.Add(want);
                Bitmap? image = catalog.Tiles.Get(want.Key);
                var room = new RectD(iconBox.X + iconBox.Width * (0.14 + 0.2 * drawn), iconBox.Y + iconBox.Height * 0.34, size, size);
                if (image != null) {
                    var fit = GridRules.FitWhole((double)image.PixelSize.Width / Math.Max(1, image.PixelSize.Height), room);
                    context.DrawImage(image, new Rect(fit.X, fit.Y, fit.Width, fit.Height));
                }
                if (++drawn == 3) break;
            }
        }
    }
}
