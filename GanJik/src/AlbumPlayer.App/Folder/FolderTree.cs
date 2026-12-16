using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Folder;

/// <summary>One row of the folder tree.</summary>
public sealed class TreeRow {
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string Icon { get; init; } = Icons.Folder;
    public int Depth { get; init; }
    public Place? Place { get; init; }
    /// <summary>A heading of the tree ("GanJik", "This PC"): it folds and unfolds what is under it.</summary>
    public bool Heading { get; init; }
    public bool CanUnfold { get; init; }
    public bool Unfolded { get; init; }
    /// <summary>The added folder this row is, when it is one.</summary>
    public ShelfFolderRecord? Shelf { get; init; }
    public string? Path { get; init; }
    /// <summary>The part of the tree it is in (the same folder may show in several, and each is folded and unfolded on its own).</summary>
    public string Section { get; init; } = "";
    /// <summary>Its drive is not plugged in.</summary>
    public bool Away { get; init; }
    /// <summary>The drive this row is the heading of, among the added folders (0: a folder row, or the network's heading).</summary>
    public long VolumeId { get; init; }
    /// <summary>A heading over the added folders of one drive.</summary>
    public bool DriveHeading { get; init; }
    /// <summary>The drive an added folder's row is under, and the added folder it is inside of (0: none): among these it can be moved.</summary>
    public long Group { get; init; }
    public long Inside { get; init; }
    /// <summary>The folder is one of those shown together on screen now: its row carries a mark.</summary>
    public bool InTogether { get; init; }
    /// <summary>The named set of folders this row opens.</summary>
    public TogetherSets.Set? Set { get; init; }
}

/// <summary>
/// The folder tree on the left of a folder window, made like File Explorer's navigation pane: GanJik first (the
/// collections and the folders added to it), then OneDrive, the pinned folders, This PC and the network. Folders
/// are read only when they are unfolded, behind; added folders unfold from memory. Only the rows in view are made.
/// An added folder, and the heading of a drive, can be dragged to another place among its own; a line shows where it
/// would go. Unfolding a drive reads nothing: its folders are from memory.
/// </summary>
public sealed class FolderTree : Border {
    // The tree's keys are its own (HandleKey): the list's would also take Alt+Up, which goes to the folder above.
    sealed class TreeList : ListBox {
        protected override Type StyleKeyOverride => typeof(ListBox);
        protected override void OnKeyDown(KeyEventArgs e) { }
        // (The keyboard is in the list itself: its rows may be made anew at any moment.)
        protected override void PrepareContainerForItemOverride(Control container, object? item, int index) {
            base.PrepareContainerForItemOverride(container, item, index);
            container.Focusable = false;
        }
    }

    readonly ListBox list = new TreeList { Classes = { "tree" }, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(4) };
    // The headings by their keys, the folders by the part of the tree they are in and their path (see FoldKey).
    readonly HashSet<string> unfolded = new(StringComparer.OrdinalIgnoreCase) { "app", "pc" };
    readonly Dictionary<string, List<string>> children = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> asked = new(StringComparer.OrdinalIgnoreCase);
    List<ShellPlace>? pinned, network;
    List<TreeRow> rows = new();
    Place place = Place.ThisPc;
    bool syncing, showHidden, shown;
    readonly HashSet<string> foldedDrives = new(StringComparer.Ordinal), foldedHeads = new(StringComparer.Ordinal);
    // The row that was pressed or that the arrow keys came to: the mark stays on it while it stands for the place on screen
    // (the same folder may show at several places of the tree), and while the keys are still walking.
    string chosenKey = "";
    bool walking;
    readonly DispatcherTimer openSoon = new() { Interval = TimeSpan.FromMilliseconds(140) };
    string pressedKey = "";
    Catalog? catalog;
    // Dragging an added folder to another place among them.
    TreeRow? pressed;
    Point pressedAt;
    bool reordering;
    long? dropBefore;
    bool dropHere;
    readonly TreeBody body;

    public event Action<Place>? Chosen;
    /// <summary>A row was right-clicked.</summary>
    public event Action<TreeRow, Control>? MenuAsked;
    /// <summary>A folder among the app's own was clicked with Ctrl held: it is to be shown together with what is on screen, or to leave it.</summary>
    public event Action<string>? TogetherAsked;
    /// <summary>The row of a named set of folders was chosen.</summary>
    public event Action<TogetherSets.Set>? SetChosen;

    /// <param name="after">Comes after the tree (the box for writing to the makers).</param>
    public FolderTree(Control? after = null) {
        body = new TreeBody(list, after);
        if (after is AiWorkPanel feedback) {
            var jump = new Button {
                Focusable = true, Classes = { "flat" }, Padding = new Thickness(4, 2), MinHeight = 24, MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap }.Text(new LocalText("의견 쓰기 ↓", "Write feedback ↓")),
            };
            jump.Click += (_, _) => { body.Reveal(); feedback.FocusBox(); };
            DockPanel.SetDock(jump, Dock.Bottom);
            Child = new DockPanel { Children = { jump, body } };
            void UpdateJump() => jump.IsVisible = list.ItemCount * body.RowHeight + 2 * TreeBody.Edge + feedback.DesiredSize.Height > Bounds.Height;
            SizeChanged += (_, _) => UpdateJump();
            feedback.SizeChanged += (_, _) => UpdateJump();
            list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) => { if (e.ExtentDelta.Y != 0) UpdateJump(); });
        } else Child = body;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        list.ItemTemplate = new FuncDataTemplate<TreeRow>((row, _) => row == null ? null : RowControl(row), supportsRecycling: false);
        // (The mouse and the keys choose by themselves, see Released: what is left is a program that reads the screen aloud.)
        list.SelectionChanged += (_, _) => {
            if (syncing || list.SelectedItem is not TreeRow row) return;
            if (row.Set != null) SetChosen?.Invoke(row.Set);
            else if (row.Place != null) Chosen?.Invoke(row.Place);
        };
        list.Focusable = true;
        list.FocusAdorner = null;
        list.AddHandler(KeyDownEvent, (_, e) => {
            if (Keys && e.KeyModifiers == KeyModifiers.None && HandleKey(e.Key)) e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // (Rows made anew do not move the tree: it goes to a row when the place changes or the keys come to one.)
        list.AutoScrollToSelectedItem = false;
        overTimer.Tick += (_, _) => OverTick();
        openSoon.Tick += (_, _) => {
            openSoon.Stop();
            if (walking && rows.FirstOrDefault(r => r.Key == chosenKey) is { Place: not null } row) Choose(row);
        };
        list.PointerCaptureLost += (_, _) => { if (reordering) EndDrag(); };
        list.AddHandler(PointerReleasedEvent, Released, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        list.AddHandler(PointerPressedEvent, Pressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        list.AddHandler(PointerMovedEvent, Moved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        list.AddHandler(PointerWheelChangedEvent, (_, _) => toMark = false, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        string folded = AppState.Settings.Ui("treeFolded");
        foreach (string key in folded.Split('|', StringSplitOptions.RemoveEmptyEntries)) { unfolded.Remove(key); foldedHeads.Add(key); }
        foreach (string key in AppState.Settings.Ui("treeDrivesFolded").Split('|', StringSplitOptions.RemoveEmptyEntries)) foldedDrives.Add(key);
        AttachedToVisualTree += (_, _) => Connect();
        DetachedFromVisualTree += (_, _) => { openSoon.Stop(); overTimer.Stop(); Disconnect(); };
        Tx.Follow(this, _ => Rebuild());
    }

    void Connect() {
        if (ReferenceEquals(catalog, AppState.Catalog)) return;
        Disconnect();
        catalog = AppState.Catalog;
        if (catalog == null) return;
        catalog.ModelChanged += Rebuild;
        catalog.ListingsChanged += ListingsChanged;
        DriveOrdering.Changed += Rebuild;
        TogetherSets.Changed += Rebuild;
        catalog.ShellPlacesOf("pinned", found => { pinned = found; Rebuild(); });
        // (The first place was told before the tree was there.)
        if (shown) { WayTo(place); toMark = true; }
        Rebuild();
    }

    void Disconnect() {
        if (catalog != null) { catalog.ModelChanged -= Rebuild; catalog.ListingsChanged -= ListingsChanged; DriveOrdering.Changed -= Rebuild; TogetherSets.Changed -= Rebuild; }
        catalog = null;
    }

    /// <summary>The row that is marked (the one that was chosen last).</summary>
    public TreeRow? Current => list.SelectedItem as TreeRow;

    /// <summary>Marks the row of the place on screen, unfolding the way to it, as File Explorer does. What is not known yet
    /// of that way is read behind, one folder after another, and the mark moves down it as it comes.</summary>
    public void Show(Place now) {
        // Still the same place (it was read again): whatever the person folded stays folded (the old app's ShowCurrent).
        bool same = shown && place.Equals(now);
        shown = true;
        place = now;
        if (same) { Rebuild(); return; }
        openSoon.Stop();
        walking = false;
        // Chosen here: its row is in sight already.
        bool here = rows.Any(r => r.Key == chosenKey && now.Equals(r.Place));
        if (!here) { chosenKey = ""; WayTo(now); }
        Rebuild();
        if (!here) toMark = true;
        GoToMark();
    }

    // The folders above a place are unfolded, so its row can be seen: from the added folder it is in, else from its drive.
    // (Folding one of them again is the person's choice, and the headings of the added folders' drives are theirs alone.)
    const string Own = "s", Computer = "c";
    static string FoldKey(string section, string path) => section + ">" + path;
    static string FoldKey(TreeRow row) => row.Heading || row.Path == null ? row.Key : FoldKey(row.Section, row.Path);

    void WayTo(Place now) {
        if (!now.HasPath || catalog == null) return;
        var model = catalog.Model;
        string? top = model.ShelfFor(now.Path) is { } shelf && (!shelf.Hidden || showHidden) ? model.PathOf(shelf) : null;
        if (top == null && now.Path.Length > 1 && now.Path[1] == ':') unfolded.Add("pc");
        for (string? at = PathText.Parent(now.Path); at != null && (top == null || PathText.IsUnder(at, top)); at = PathText.Parent(at))
            if (top != null || at.Length > 1 && at[1] == ':' || children.ContainsKey(at) || catalog.Listings.Find(at) != null) unfolded.Add(FoldKey(top != null ? Own : Computer, at));
    }

    // The mark was moved by going somewhere: the tree is scrolled to it, now and as the way to it comes in.
    bool toMark;

    void GoToMark() {
        if (!toMark || list.SelectedItem is not TreeRow row) return;
        if (place.Equals(row.Place) || !place.HasPath) toMark = false;
        int at = rows.IndexOf(row);
        Dispatcher.UIThread.Post(() => { if (at >= 0 && at < rows.Count && ReferenceEquals(rows[at], row)) ScrollTo(at); }, DispatcherPriority.Loaded);
    }

    void ScrollTo(int row) {
        if (list.Scroll is not { } scroll) return;
        double top = row * body.RowHeight + TreeBody.Edge, high = list.Bounds.Height;
        if (high <= 0) return;
        double most = Math.Max(0, rows.Count * body.RowHeight + TreeBody.Edge + list.Padding.Bottom - high);
        double at = scroll.Offset.Y;
        if (top < at) at = top - TreeBody.Edge;
        else if (top + body.RowHeight > at + high) at = top + body.RowHeight - high;
        else return;
        scroll.Offset = new Vector(0, Math.Clamp(at, 0, most));
    }

    // ----- the rows -----

    void Rebuild() {
        if (catalog == null) { list.ItemsSource = null; return; }
        using var doing = LagWatch.Doing("folder tree: rows");
        var model = catalog.Model;
        var next = new List<TreeRow>();
        together = place.Kind == PlaceKind.Together ? place.Members.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        void Heading(string key, string label, string icon, Place? to = null) =>
            next.Add(new TreeRow { Key = key, Label = label, Icon = icon, Heading = true, CanUnfold = true, Unfolded = unfolded.Contains(key), Place = to });

        Heading("app", PlaceTexts.Own.Now, Icons.Grid4);
        bool appOpen = unfolded.Contains("app");
        if (appOpen) {
            next.Add(new TreeRow { Key = "everything", Label = PlaceTexts.Everything.Now, Icon = Icons.Grid4, Depth = 1, Place = Place.Everything });
            next.Add(new TreeRow { Key = "covered", Label = PlaceTexts.Covered.Now, Icon = Icons.CoverYes, Depth = 1, Place = Place.Covered });
            next.Add(new TreeRow { Key = "uncovered", Label = PlaceTexts.Uncovered.Now, Icon = Icons.CoverNo, Depth = 1, Place = Place.Uncovered });
            next.Add(new TreeRow { Key = "similar", Label = PlaceTexts.Similar.Now, Icon = Icons.Similar, Depth = 1, Place = Place.Similar });
            // The sets of folders the person named, each opening its folders together.
            foreach (var set in TogetherSets.All)
                next.Add(new TreeRow { Key = "set:" + set.Name, Label = set.Name, Icon = Icons.Together, Depth = 1, Set = set, Place = TogetherSets.Open(set, catalog).Place ?? TogetherSets.PlaceOf(set, model) });
        }
        // (The drives fold and unfold each on its own, whatever the heading above them does.)
        var shown1 = model.Shelf.Where(f => !f.Hidden || showHidden).ToList();
        // The added folders by the drive they are on, each drive with the room it has left.
        foreach (var group in DriveOrdering.Sort(DriveGroup.Of(shown1))) {
            string groupKey = "drive:" + group.VolumeId;
            bool network = group.VolumeId == StoredPath.NoVolume, open = !foldedDrives.Contains(groupKey);
            var mounted = model.Volumes.Mounted(group.VolumeId);
            var record = model.Volumes.Find(group.VolumeId);
            next.Add(new TreeRow {
                Key = groupKey, DriveHeading = true, Group = group.VolumeId, VolumeId = network ? 0 : group.VolumeId, Icon = network ? Icons.Network : Icons.Drive, Depth = 1, CanUnfold = true, Unfolded = open,
                Away = !network && mounted == null, Path = mounted != null ? mounted.Letter + @":\" : null,
                Label = network ? DriveTexts.NetworkFolders.Now : mounted != null ? DriveTexts.Name(mounted.Label, mounted.Letter)
                    : record is { Label.Length: > 0 } ? record.Label : DriveTexts.AwayDrive.Now,
            });
            if (!open) continue;
            var added = group.Folders.Select(folder => {
                string? path = model.PathOf(folder);
                return (Folder: folder, Path: PathText.TrimEnd(path ?? ((model.Volumes.Find(folder.Place.VolumeId)?.LastLetter is { Length: > 0 } letter ? letter : "?") + ":" + folder.Place.Path)), Away: path == null);
            }).ToList();
            // An added folder inside another added one comes under it.
            long InsideOf((ShelfFolderRecord Folder, string Path, bool Away) f) =>
                added.Where(o => o.Folder.Id != f.Folder.Id && PathText.IsUnder(f.Path, o.Path)).OrderByDescending(o => o.Path.Length).FirstOrDefault().Folder?.Id ?? 0;
            var under = added.ToLookup(InsideOf);
            var paths = added.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            void Put(long inside, int depth) {
                foreach (var f in under[inside]) {
                    int row = next.Count;
                    AddFolder(next, f.Path, depth, f.Folder, Own, away: f.Away, group: group.VolumeId, inside: inside, skip: paths);
                    // (Right after its own row, before what else is inside it.)
                    var rest = next.GetRange(row + 1, next.Count - row - 1);
                    next.RemoveRange(row + 1, rest.Count);
                    Put(f.Folder.Id, depth + 1);
                    next.AddRange(rest);
                }
            }
            Put(0, 2);
        }
        int hidden = model.Shelf.Length - shown1.Count;
        if (hidden > 0) next.Add(new TreeRow { Key = "showHidden", Label = FolderTexts.ShowHidden.Format(hidden), Icon = Icons.Folder, Depth = 1 });
        if (ShellPlaces.OneDrive() is { } oneDrive) AddFolder(next, oneDrive, 0, null, "o", icon: Icons.Cloud, label: FolderTexts.OneDrive.Now);
        if (pinned is { Count: > 0 })
            foreach (var pin in pinned) AddFolder(next, pin.Path!, 0, null, "p" + PathText.TrimEnd(pin.Path!), icon: Icons.Pin, label: pin.Name);
        Heading("pc", PlaceTexts.ThisPc.Now, Icons.Pc, Place.ThisPc);
        if (unfolded.Contains("pc"))
            foreach (string letter in catalog.DriveLetters()) {
                var drive = catalog.Drives.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
                AddFolder(next, letter + @":\", 1, null, Computer, icon: Icons.Drive, label: drive is { Label.Length: > 0 } ? drive.Label + " (" + letter + ":)" : letter + ":");
            }
        Heading("network", PlaceTexts.Network.Now, Icons.Network);
        if (unfolded.Contains("network")) {
            if (network == null) { if (asked.Add("network")) catalog.ShellPlacesOf("network", found => { network = found; Rebuild(); }); }
            else foreach (var computer in network) AddFolder(next, computer.Path!, 1, null, "n", icon: Icons.Pc, label: computer.Name);
        }

        // The same rows as before (only the place on screen changed): the list keeps its rows and only the mark moves.
        bool same = rows.Count == next.Count;
        for (int i = 0; same && i < next.Count; i++)
            same = rows[i].Key == next[i].Key && rows[i].Label == next[i].Label && rows[i].Unfolded == next[i].Unfolded &&
                rows[i].CanUnfold == next[i].CanUnfold && rows[i].Away == next[i].Away && Equals(rows[i].Shelf, next[i].Shelf) && rows[i].InTogether == next[i].InTogether &&
                (rows[i].Set == null || Equals(rows[i].Place, next[i].Place));
        syncing = true;
        if (!same) {
            rows = next;
            list.ItemsSource = rows;
            if (dropKey.Length > 0) body.Drop = rows.FindIndex(r => r.Key == dropKey);
            body.InvalidateArrange();
        }
        // The row of the place on screen: an added folder's own row first, else the same folder wherever it shows.
        TreeRow? mark = rows.FirstOrDefault(r => r.Key == chosenKey && (walking || r.Place != null && r.Place.Equals(place)))
            ?? rows.FirstOrDefault(r => r.Place != null && r.Place.Equals(place) && r.Shelf != null)
            ?? rows.FirstOrDefault(r => r.Place != null && r.Place.Equals(place) && !r.Heading)
            ?? rows.FirstOrDefault(r => r.Place != null && r.Place.Equals(place))
            ?? (place.Kind == PlaceKind.Scope ? rows.FirstOrDefault(r => r.Path != null && PathText.Same(r.Path, place.Path)) : null);
        // Its row is folded away (or not read yet): the mark is on the nearest one above it, among the added folders for a
        // place inside one of them, else among what comes after them.
        if (mark == null && place.HasPath) {
            int rest = rows.FindIndex(r => r.Key == "pc" || r.Depth == 0 && r.Path != null);
            bool added = model.ShelfFor(place.Path) != null;
            for (int i = 0; i < rows.Count; i++)
                if (i < rest == added && rows[i].Path is { } at && PathText.IsUnder(place.Path, at) && at.Length > (mark?.Path!.Length ?? 0)) mark = rows[i];
        }
        list.SelectedItem = mark;
        syncing = false;
        GoToMark();
    }

    // The folders shown together on screen now (null: the page is not one of chosen folders).
    HashSet<string>? together;

    void AddFolder(List<TreeRow> next, string path, int depth, ShelfFolderRecord? shelf, string section, string icon = Icons.Folder, string? label = null, bool away = false, long group = 0, long inside = 0, HashSet<string>? skip = null) {
        string key = PathText.TrimEnd(path);
        bool open = unfolded.Contains(FoldKey(section, key));
        var kids = away ? null : ChildrenOf(key, askIfUnknown: open);
        next.Add(new TreeRow {
            Key = section + ">" + key + "|" + depth + (shelf != null ? "|s" : ""), Section = section, Label = label ?? PathText.NameOf(key), Icon = icon, Depth = depth, Place = Place.Folder(key), Path = key, Shelf = shelf,
            CanUnfold = !away && (kids == null || kids.Count > 0), Unfolded = open && kids != null, Away = away, Group = group, Inside = inside,
            InTogether = together != null && together.Contains(key),
        });
        if (!open || kids == null) return;
        foreach (string name in kids) {
            string path2 = PathText.Join(key, name);
            if (skip == null || !skip.Contains(path2)) AddFolder(next, path2, depth + 1, null, section, skip: skip);
        }
    }

    // What is inside a folder: from the list in memory when there is one (always so for added folders), otherwise
    // asked for behind and filled in when it comes. Null means "not known yet".
    List<string>? ChildrenOf(string folder, bool askIfUnknown) {
        var listing = catalog?.Listings.Find(folder);
        if (listing != null) return listing.Folders.Where(f => !f.Hidden && !f.System).Select(f => f.Name).ToList();
        if (children.TryGetValue(folder, out var known)) return known;
        if (!askIfUnknown || catalog == null) return null;
        // (What is remembered of the added folders is still being read in: no disk is asked for what comes in a moment.)
        if (!catalog.RestLoaded && catalog.Model.IsKept(folder) || !asked.Add(folder)) return null;
        if (folder.StartsWith(@"\\", StringComparison.Ordinal) && folder.IndexOf('\\', 2) < 0) {
            // A network computer: its shares come from the shell.
            catalog.ShellPlacesOf("shares:" + folder, found => { children[folder] = found.Select(p => PathText.NameOf(p.Path!)).ToList(); Rebuild(); });
            return null;
        }
        catalog.Subfolders(folder, names => { children[folder] = names; Rebuild(); });
        return null;
    }

    void Toggle(TreeRow row) {
        if (row.DriveHeading) {
            if (!foldedDrives.Remove(row.Key)) foldedDrives.Add(row.Key);
            AppState.Remember("treeDrivesFolded", string.Join("|", foldedDrives));
            Rebuild();
            return;
        }
        string key = FoldKey(row);
        if (!unfolded.Remove(key)) {
            // Unfolded again: what is inside is read again, so new folders show. (Not while another part of the tree shows it.)
            if (!row.Heading && row.Path is { } path && !OpenPaths().Contains(path)) { children.Remove(path); asked.Remove(path); }
            unfolded.Add(key);
        }
        // (Only what the person folds is remembered: going to a place unfolds the way to it for now.)
        if (row.Heading && row.Key != "network") {
            if (unfolded.Contains(key)) foldedHeads.Remove(key); else foldedHeads.Add(key);
            AppState.Remember("treeFolded", string.Join("|", foldedHeads));
        }
        Rebuild();
    }

    /// <summary>What is inside this folder is not what was read of it: it is read again if it is unfolded.</summary>
    public void Forget(string folder) {
        string key = PathText.TrimEnd(folder);
        children.Remove(key);
        asked.Remove(key);
        Rebuild();
    }

    /// <summary>A folder is at another path now: what was unfolded in it stays unfolded there.</summary>
    public void Moved(string from, string to) {
        string was = PathText.TrimEnd(from), now = PathText.TrimEnd(to);
        foreach (string key in unfolded.Where(k => k.Contains('>')).ToList()) {
            int cut = key.IndexOf('>') + 1;
            if (!PathText.IsUnder(key[cut..], was)) continue;
            unfolded.Remove(key);
            unfolded.Add(key[..cut] + now + key[(cut + was.Length)..]);
        }
        foreach (string path in children.Keys.Where(p => PathText.IsUnder(p, was)).ToList()) { children.Remove(path); asked.Remove(path); }
        foreach (string? above in new[] { PathText.Parent(was), PathText.Parent(now) })
            if (above != null) { children.Remove(PathText.TrimEnd(above)); asked.Remove(PathText.TrimEnd(above)); }
        Rebuild();
    }

    // Folders that came or went in a folder that is unfolded here.
    void ListingsChanged(IReadOnlyList<string> paths) {
        var open = OpenPaths();
        foreach (string path in paths) if (open.Contains(PathText.TrimEnd(path))) { Rebuild(); return; }
    }

    // The folders that are unfolded in any part of the tree.
    HashSet<string> OpenPaths() => unfolded.Where(k => k.Contains('>')).Select(k => k[(k.IndexOf('>') + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A folder that was just added shows the folders inside it right away (the old app's UnfoldShelfFolder).</summary>
    public void UnfoldAdded(ShelfFolderRecord folder) {
        if (catalog?.Model.PathOf(folder) is not { } path) return;
        unfolded.Add(FoldKey(Own, PathText.TrimEnd(path)));
        if (foldedDrives.Remove("drive:" + folder.Place.VolumeId)) AppState.Remember("treeDrivesFolded", string.Join("|", foldedDrives));
        Rebuild();
    }

    // ----- the keyboard -----

    /// <summary>The keyboard is in the tree: the arrow keys walk its rows. Only Tab brings it here. A press of the mouse on a
    /// row does not: after it the arrow keys are the photos', as in the old app (GalleryWindow's ExplorerKeys).</summary>
    public bool Keys { get; private set; }

    public void TakeKeys() {
        Keys = true;
        list.Classes.Set("keys", true);
        list.Focus();
    }

    /// <summary>The keyboard leaves the tree. A row it has just come to still opens (not when the window went somewhere else
    /// meanwhile); a heading it stood on is left.</summary>
    public void LetKeysGo(bool open = true) {
        if (!Keys) return;
        Keys = false;
        list.Classes.Set("keys", false);
        if (!walking) return;
        if (open && openSoon.IsEnabled && rows.FirstOrDefault(r => r.Key == chosenKey) is { Place: not null } row) { Choose(row); return; }
        openSoon.Stop();
        walking = false;
        Rebuild();
    }

    /// <summary>The keys of the tree: up and down go from row to row (the row's place opens after a moment, so walking stays
    /// smooth), right unfolds or goes in, left folds or goes out. True when the key was one of them.</summary>
    public bool HandleKey(Key key) {
        int at = list.SelectedItem is TreeRow now ? rows.IndexOf(now) : -1;
        var row = at >= 0 ? rows[at] : null;
        int page = Math.Max(1, (int)(list.Bounds.Height / body.RowHeight) - 1);
        switch (key) {
            case Key.Up: Walk(at < 0 ? 0 : at - 1); return true;
            case Key.Down: Walk(at + 1); return true;
            case Key.Home: Walk(0); return true;
            case Key.End: Walk(rows.Count - 1); return true;
            case Key.PageUp: Walk(Math.Max(0, at - page)); return true;
            case Key.PageDown: Walk(Math.Min(rows.Count - 1, at + page)); return true;
            case Key.Right:
                if (row == null) return true;
                if (row.CanUnfold && !IsUnfolded(row)) Toggle(row);
                else if (at + 1 < rows.Count && rows[at + 1].Depth > row.Depth) Walk(at + 1);
                return true;
            case Key.Left:
                if (row == null) return true;
                if (row.CanUnfold && IsUnfolded(row)) { Toggle(row); return true; }
                for (int up = at - 1; up >= 0; up--) if (rows[up].Depth < row.Depth) { Walk(up); break; }
                return true;
            case Key.Enter or Key.Space:
                if (row == null || key == Key.Space && !Folds(row)) return false;
                if (Folds(row)) Toggle(row);
                else if (row.Key == "showHidden") { showHidden = true; Rebuild(); }
                else if (row.Place != null) Choose(row);
                return true;
            default: return false;
        }
    }

    bool IsUnfolded(TreeRow row) => row.DriveHeading ? !foldedDrives.Contains(row.Key) : unfolded.Contains(FoldKey(row));

    void Walk(int to) {
        if (to < 0 || to >= rows.Count) return;
        chosenKey = rows[to].Key;
        walking = true;
        toMark = false;
        syncing = true;
        list.SelectedItem = rows[to];
        syncing = false;
        ScrollTo(to);
        openSoon.Stop();
        if (rows[to].Place != null) openSoon.Start();
    }

    double Indent(int depth) => Math.Min(depth * 14, Math.Max(0, list.Bounds.Width - 150));

    Control RowControl(TreeRow row) {
        var line = new DockPanel { Height = 26, Background = Brushes.Transparent, Tag = row };
        void Align() => line.Margin = new Thickness(Indent(row.Depth), 0, 0, 0);
        Align();
        line.AttachedToVisualTree += (_, _) => { Align(); list.SizeChanged += Resized; };
        line.DetachedFromVisualTree += (_, _) => list.SizeChanged -= Resized;
        void Resized(object? sender, SizeChangedEventArgs e) { if (e.WidthChanged) Align(); }
        var arrow = new Border { Width = 16, Height = 26, Background = Brushes.Transparent };
        if (row.CanUnfold) {
            arrow.Child = Icons.Draw(Icons.Chevron, 8, "Subtle");
            arrow.Child.Width = 4;   // (as wide as it is drawn, so it turns around its own middle)
            arrow.Child.RenderTransform = new RotateTransform(row.Unfolded ? 90 : 0);
            arrow.Classes.Add(ArrowClass);
        }
        DockPanel.SetDock(arrow, Dock.Left);
        line.Children.Add(arrow);
        var icon = Middle(Icons.Draw(row.Icon, 15, row.Away ? "Subtle" : "Text"));
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);
        var label = new TextBlock {
            Text = row.Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = row.Heading || row.DriveHeading ? FontWeight.SemiBold : FontWeight.Normal,
        };
        if (row.Away) label.Classes.Add("subtle");
        var room = row.DriveHeading && row.VolumeId != 0 ? new DriveRoom(row.VolumeId, row.Away) : null;
        // One of the folders shown together: a check in the accent color at the end of its row.
        if (row.InTogether) {
            var check = new Border { Width = 14, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Check, 11, "Accent") };
            DockPanel.SetDock(check, Dock.Right);
            line.Children.Add(check);
            label.FontWeight = FontWeight.SemiBold;
        }
        line.Children.Add(room != null ? new NameThenRoom(label, room) : label);
        if (row is { DriveHeading: true, Away: true }) line.Opacity = 0.6;
        ToolTip.SetTip(line, row.Path ?? row.Label);
        if (row.DriveHeading) line.AddHandler(ToolTip.ToolTipOpeningEvent, (_, _) => {
            bool cutShort = label.TextLayout.TextLines.Any(l => l.HasCollapsed);
            string words = room?.Tip ?? "";
            ToolTip.SetTip(line, words.Length == 0 ? row.Label : cutShort ? row.Label + "\n" + words : words);
        });
        return line;
    }

    // A drawing is as high as its lines, not as its box: in the middle of the box it is in the middle of the row.
    static Border Middle(Avalonia.Controls.Shapes.Path drawing) {
        var lines = drawing.Data!.Bounds;
        double scale = drawing.Width / Math.Max(1, Math.Max(lines.Width, lines.Height)), size = drawing.Width;
        drawing.Width = Math.Max(1, lines.Width * scale);
        drawing.Height = Math.Max(1, lines.Height * scale);
        return new Border { Width = size, Height = size, Margin = new Thickness(2, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Child = drawing };
    }

    static bool Folds(TreeRow row) => row.Place == null && (row.Heading || row.DriveHeading);

    internal static TreeRow? RowAt(object? source) {
        for (Visual? at = source as Visual; at != null; at = at.GetVisualParent())
            if (at is DockPanel { Tag: TreeRow row }) return row;
            else if (at is ListBoxItem { DataContext: TreeRow item }) return item;
        return null;
    }

    const string ArrowClass = "fold";

    static bool OnArrow(object? source) {
        for (Visual? at = source as Visual; at != null && at is not ListBoxItem; at = at.GetVisualParent())
            if (at is Border border && border.Classes.Contains(ArrowClass)) return true;
        return false;
    }

    // A row opens when the button is let go on it, so that pressing it to drag it does not open it (the old app's way, and
    // File Explorer's). The right button only opens the row's menu. The list itself therefore sees no press.
    void Pressed(object? sender, PointerPressedEventArgs e) {
        var row = RowAt(e.Source);
        pressed = null;
        toMark = false;
        if (row == null) return;
        var buttons = e.GetCurrentPoint(list).Properties;
        if (buttons.IsRightButtonPressed) { e.Handled = true; return; }
        if (!buttons.IsLeftButtonPressed) return;
        e.Handled = true;
        // (The arrow only folds and unfolds. A heading's is like the rest of it: see Released.)
        if (OnArrow(e.Source) && !Folds(row)) { Toggle(row); return; }
        // Pressed twice: unfolds and folds, as in File Explorer. (The first press opened it. With Ctrl on one of the app's own folders each
        // press chooses it or lets it go: see Released.)
        bool twice = e.ClickCount % 2 == 0 && pressedKey == row.Key && !(e.KeyModifiers.HasFlag(KeyModifiers.Control) && Joins(row));
        pressedKey = row.Key;
        if (twice && !Folds(row) && row.CanUnfold) { Toggle(row); return; }
        pressed = row;
        pressedAt = e.GetPosition(list);
    }

    // The row a press began on, if the button was let go on it.
    bool LetGoOn(TreeRow row, Point at) => list.Bounds.Contains(at) && RowIndexAt(at.Y) == rows.FindIndex(r => r.Key == row.Key);

    // Which row is at a height in the list (as if the rows went on above and below).
    int RowIndexAt(double y) => (int)Math.Floor((y + (list.Scroll?.Offset.Y ?? 0) - TreeBody.Edge) / body.RowHeight);
    double TopOf(int index) => index * body.RowHeight + TreeBody.Edge - (list.Scroll?.Offset.Y ?? 0);

    void Moved(object? sender, PointerEventArgs e) {
        if (pressed == null) return;
        var now = e.GetPosition(list);
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        if (!reordering) {
            if (Math.Abs(now.Y - pressedAt.Y) < 6 || pressed.Shelf == null && !pressed.DriveHeading) return;
            reordering = true;
            // (From here on the list itself has the pointer, so a row made anew meanwhile does not end it.)
            e.Pointer.Capture(list);
            list.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        }
        // At the list's edges it goes on.
        if (list.Scroll is { } scroll) {
            double step = now.Y < 16 ? -body.RowHeight : now.Y > list.Bounds.Height - 16 ? body.RowHeight : 0;
            double to = Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
            if (to != scroll.Offset.Y) scroll.Offset = new Vector(0, to);
        }
        Aim(now.Y);
    }

    // Where what is dragged would go if it was let go here: before which of its own, and the line that shows it.
    void Aim(double y) {
        dropHere = false;
        body.Line = null;
        var moving = pressed!;
        bool mine(TreeRow r) => moving.DriveHeading ? r.DriveHeading : r.Shelf != null && r.Group == moving.Group && r.Inside == moving.Inside;
        var own = new List<(int Index, int End)>();
        for (int i = 0; i < rows.Count; i++) {
            if (!mine(rows[i])) continue;
            int end = i + 1;
            while (end < rows.Count && rows[end].Depth > rows[i].Depth) end++;
            own.Add((i, end));
        }
        if (own.Count < 2) return;
        // (Well away from its own kind, nothing happens.)
        if (y < TopOf(own[0].Index) - body.RowHeight || y > TopOf(own[^1].End) + body.RowHeight) return;
        int at = 0;
        while (at < own.Count && y > (TopOf(own[at].Index) + TopOf(own[at].End)) / 2) at++;
        dropBefore = at < own.Count ? moving.DriveHeading ? rows[own[at].Index].Group : rows[own[at].Index].Shelf!.Id : null;
        dropHere = true;
        body.Line = (TopOf(at < own.Count ? own[at].Index : own[^1].End), Indent(moving.Depth) + 6);
    }

    void EndDrag() {
        pressed = null;
        reordering = false;
        dropHere = false;
        body.Line = null;
        list.Cursor = null;
    }

    void Drop() {
        if (!dropHere || catalog == null) return;
        if (pressed!.DriveHeading) { DriveOrdering.Move(catalog, showHidden, pressed.Group, dropBefore); return; }
        Put(pressed, dropBefore);
    }

    // An added folder goes before another of its own (null: behind the last of them).
    void Put(TreeRow row, long? ahead) {
        if (catalog == null) return;
        long id = row.Shelf!.Id;
        if (ahead == id) return;
        if (ahead is { } before) { catalog.MoveFolder(id, before); return; }
        // Behind the last of its own: before whatever comes after that one in the whole order.
        var shelf = catalog.Model.Shelf;
        var last = rows.Last(r => r.Shelf != null && r.Group == row.Group && r.Inside == row.Inside).Shelf!;
        if (last.Id == id) return;
        int at = shelf.ToList().FindIndex(f => f.Id == last.Id) + 1;
        while (at < shelf.Length && shelf[at].Id == id) at++;
        catalog.MoveFolder(id, at < shelf.Length ? shelf[at].Id : null);
    }

    // ----- files being dragged over the tree -----

    // As in File Explorer: files held over a folded row for a moment unfold it, and held near the top or bottom edge they
    // scroll the tree (the old app's HoverUnfold and ScrollTreeNearEdge), so every folder can be reached.
    const int HoverUnfoldMs = 800;
    const double EdgeZone = 28, EdgeStep = 8;
    readonly DispatcherTimer overTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    string overKey = "";
    long overSince, overSeen;
    Point overAt;

    /// <summary>Dragged files are over the tree: on this row (null: on none), at this point of the list.</summary>
    public void FilesOver(TreeRow? row, Point at) {
        if ((row?.Key ?? "") != overKey) { overKey = row?.Key ?? ""; overSince = Environment.TickCount64; }
        overAt = at;
        overSeen = Environment.TickCount64;
        if (!overTimer.IsEnabled) overTimer.Start();
    }

    /// <summary>They left it, or were let go.</summary>
    public void FilesGone() {
        overTimer.Stop();
        overKey = "";
        MarkDrop(null);
    }

    string dropKey = "";

    /// <summary>The folder the files would go into is marked (null: none).</summary>
    public void MarkDrop(TreeRow? row) {
        dropKey = row?.Key ?? "";
        body.Drop = row == null ? -1 : rows.FindIndex(r => r.Key == row.Key);
    }

    void OverTick() {
        // (The drag says that it is here again and again; when it stops saying so it is over.)
        if (Environment.TickCount64 - overSeen > 350) { FilesGone(); return; }
        if (list.Scroll is { } scroll) {
            double step = overAt.Y >= 0 && overAt.Y < EdgeZone ? -EdgeStep : overAt.Y > list.Bounds.Height - EdgeZone && overAt.Y <= list.Bounds.Height ? EdgeStep : 0;
            double to = Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
            if (to != scroll.Offset.Y) { scroll.Offset = new Vector(0, to); return; }
        }
        if (overKey.Length == 0 || Environment.TickCount64 - overSince <= HoverUnfoldMs) return;
        if (rows.FirstOrDefault(r => r.Key == overKey) is { CanUnfold: true } row && !IsUnfolded(row)) {
            overSince = Environment.TickCount64;
            Toggle(row);
        }
    }

    // ----- a folder dropped from File Explorer -----

    /// <summary>Is this row in the program's own part of the tree, where a dropped folder is added (the old app's IsShelfRow)?</summary>
    public bool InOwnPart(TreeRow row) {
        for (int i = rows.FindIndex(r => r.Key == row.Key); i >= 0; i--)
            if (rows[i].Depth == 0) return rows[i].Key == "app";
        return false;
    }

    TreeRow? OwnRow(long shelfId, TreeRow over) =>
        over.Shelf == null || over.Shelf.Id == shelfId ? null : rows.FirstOrDefault(r => r.Shelf?.Id == shelfId && r.Group == over.Group && r.Inside == over.Inside);

    /// <summary>Can this added folder take the place of that row in the list? (Only among its own: of one drive.)</summary>
    public bool CanTakePlace(long shelfId, TreeRow over) => OwnRow(shelfId, over) != null;

    /// <summary>It takes that row's place: going down it comes after it, going up before it (the old app's MoveTab).</summary>
    public void TakePlace(long shelfId, TreeRow over) {
        if (OwnRow(shelfId, over) is not { } row) return;
        var own = rows.Where(r => r.Shelf != null && r.Group == over.Group && r.Inside == over.Inside).Select(r => r.Shelf!.Id).ToList();
        int from = own.IndexOf(shelfId), to = own.IndexOf(over.Shelf!.Id);
        if (from < 0 || to < 0) return;
        Put(row, from > to ? own[to] : to + 1 < own.Count ? own[to + 1] : null);
    }

    void Released(object? sender, PointerReleasedEventArgs e) {
        var row = RowAt(e.Source);
        if (reordering) {
            Drop();
            e.Handled = true;
        } else if (e.InitialPressMouseButton == MouseButton.Right && row != null && e.Source is Control at) {
            MenuAsked?.Invoke(row, at);
            e.Handled = true;
        } else if (e.InitialPressMouseButton == MouseButton.Left && pressed is { } let && LetGoOn(let, e.GetPosition(list))) {
            e.Handled = true;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && Joins(let)) TogetherAsked?.Invoke(let.Path!);
            else if (Folds(let)) Toggle(let);
            else if (let.Key == "showHidden") { showHidden = true; Rebuild(); }
            else if (let.Place != null) Choose(let);
        }
        EndDrag();
    }

    // A folder of the app's own (added to it, or inside one that is): Ctrl+click shows it together with what is on screen.
    bool Joins(TreeRow row) => row is { Path: { } path, Away: false, DriveHeading: false, Heading: false, Set: null } && catalog?.Model.IsKept(path) == true;

    // The row's place opens, and the keyboard stays where it is.
    void Choose(TreeRow row) {
        openSoon.Stop();
        walking = false;
        chosenKey = row.Key;
        syncing = true;
        list.SelectedItem = rows.FirstOrDefault(r => r.Key == row.Key);
        syncing = false;
        if (row.Set != null) SetChosen?.Invoke(row.Set);
        else Chosen?.Invoke(row.Place!);
        if (Keys) list.Focus();
    }

    /// <summary>The drives whose headings show, in their order.</summary>
    internal IReadOnlyList<long> DrivesShown => rows.Where(r => r.DriveHeading).Select(r => r.Group).ToList();
    /// <summary>For the tests: a drive goes one place up or down, as when its line is dragged there.</summary>
    internal void MoveDrive(TreeRow row, int by) {
        var shown = DrivesShown.ToList();
        int at = shown.IndexOf(row.Group) + by;
        if (catalog == null || at < 0 || at >= shown.Count) return;
        DriveOrdering.Move(catalog, showHidden, row.Group, by < 0 ? shown[at] : at + 1 < shown.Count ? shown[at + 1] : null);
    }

    /// <summary>Hidden added folders show again until the tree is next rebuilt from scratch.</summary>
    public void ShowHiddenFolders() { showHidden = true; Rebuild(); }

    /// <summary>What comes after the tree is brought into sight.</summary>
    public void ShowAfter() => body.Reveal();

    // For the checks.
    internal TreeBody BodyForChecks => body;
    internal IReadOnlyList<TreeRow> Rows => rows;
    internal ListBox List => list;
    internal void AimForChecks(TreeRow row, int to) { pressed = row; Aim(TopOf(to)); pressed = null; }
    internal void ToggleForChecks(TreeRow row) => Toggle(row);
}
