using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>
/// File Explorer's address bar: the way to the page on screen as parts that can be clicked ("This PC › E: › A ›
/// Memes"), a › after each part that lists the folders inside it, « for the front parts when it is too long, and
/// a click on the empty end turns it into a box to type or paste a path (with folder suggestions, Enter to go,
/// Esc to stop). The lists are filled by a worker and shown when they arrive: the bar never asks the disk itself.
/// </summary>
public sealed class AddressBar : Border {
    sealed record Part(string Label, Place? Place, string Kind);

    readonly CrumbPanel crumbs = new() { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
    // A page of chosen folders: their names joined by "+", each with a ✕, and [Save this set] at the end.
    readonly DockPanel togetherRow = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
    bool together;
    // [＋ View together] at the end of the bar of a folder of the app's own (choosing folders together was found only by
    // Ctrl+click or a right-click). In a bar this narrow (a window half a screen wide) it and the buttons beside the
    // names of folders shown together are their signs or short words, and their tips say the rest.
    readonly Button join;
    const double NarrowBar = 480;
    bool narrow;
    readonly TextBox edit = new() {
        IsVisible = false, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 12.5,
        Padding = new Thickness(6, 0), VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 24,
    };
    readonly StackPanel suggestionRows = new();
    readonly Flyout suggestions;
    readonly List<Part> parts = new();
    readonly List<string> suggested = new();
    int suggestedAt = -1, suggestAsked;
    bool filling;
    Place place = Place.ThisPc;

    /// <summary>The person chose a place (a part, a folder from a list).</summary>
    public event Action<Place>? Chosen;
    /// <summary>The person typed something and pressed Enter.</summary>
    public event Action<string>? Typed;
    /// <summary>Typing ended (Enter or Esc): the keyboard goes back to the tiles.</summary>
    public event Action? Left;
    /// <summary>The ✕ of one of the folders shown together was pressed: it is to leave the page.</summary>
    public event Action<string>? TogetherLeft;
    /// <summary>[Save this set] was pressed (on this button).</summary>
    public event Action<Control>? SaveAsked;
    /// <summary>A folder was chosen in the list of [＋ View together]: it joins the page, or leaves it if it is on it.</summary>
    public event Action<string>? TogetherAsked;
    /// <summary>[With subfolders] beside the names of folders shown together was pressed: what is under them shows, or no longer.</summary>
    public event Action? DeepAsked;

    public AddressBar() {
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        MinHeight = 28;
        Padding = new Thickness(2, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        this[!BackgroundProperty] = this.GetResourceObservable("Panel").ToBinding();
        SetLine("Line");
        join = Flat(TogetherTexts.Join.Now, false);
        join.IsVisible = false;
        join.Click += (_, _) => JoinList(join);
        DockPanel.SetDock(join, Dock.Right);
        Child = new DockPanel { LastChildFill = true, Children = { join, new Panel { Children = { crumbs, togetherRow, edit } } } };
        SizeChanged += (_, e) => {
            bool now = e.NewSize.Width < NarrowBar;
            if (now == narrow) return;
            narrow = now;
            JoinWords();
            if (together && !Editing) LayTogether();
        };
        AttachedToVisualTree += (_, _) => TogetherSets.Changed += SetsChanged;
        DetachedFromVisualTree += (_, _) => TogetherSets.Changed -= SetsChanged;
        suggestions = new Flyout { Content = suggestionRows, Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Transient };
        // The empty end of the bar starts typing, like File Explorer.
        PointerPressed += (_, e) => {
            if (e.Source is Visual visual && Within<Button>(visual)) return;
            if (!Editing) { BeginEdit(); e.Handled = true; }
        };
        edit.KeyDown += EditKeys;
        edit.LostFocus += (_, _) => { if (!suggestions.IsOpen) EndEdit(); };
        edit.TextChanged += (_, _) => { if (edit.IsFocused && !filling) Suggest(); };
        Tx.Follow(this, _ => { ToolTip.SetTip(this, FolderTexts.AddressTip.Now); JoinWords(); Show(place); });
    }

    void SetLine(string brush) => this[!BorderBrushProperty] = this.GetResourceObservable(brush).ToBinding();

    static bool Within<T>(Visual visual) where T : Visual {
        for (Visual? at = visual; at != null; at = at.GetVisualParent()) if (at is T) return true;
        return false;
    }

    public bool Editing => edit.IsVisible;

    /// <summary>Shows where the window is.</summary>
    public void Show(Place now) {
        place = now;
        together = now.Kind == PlaceKind.Together;
        ShowRow();
        if (together) { if (!Editing) LayTogether(); return; }
        parts.Clear();
        if (now.IsCollection) {
            parts.Add(new Part(PlaceTexts.Own.Now, null, "app"));
            parts.Add(new Part(now.Title, now, ""));
        } else {
            parts.Add(new Part(PlaceTexts.ThisPc.Now, Place.ThisPc, "pc"));
            if (now.HasPath) {
                var chain = new List<string>();
                for (string? at = now.Path; at != null; at = PathText.Parent(at)) chain.Insert(0, at);
                foreach (string at in chain) parts.Add(new Part(PathText.NameOf(at), Place.Folder(at), "folder"));
            }
        }
        if (!Editing) Lay();
    }

    // A part's name gives way with "…" when even it alone does not fit; the whole name is in its tooltip then.
    static Button Flat(string text, bool strong) {
        var button = new Button {
            Classes = { "flat" }, Padding = new Thickness(5, 1), MinHeight = 22, MinWidth = 0, FontSize = 12.5, Tag = text, Focusable = false,
            Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 }, Cursor = new Cursor(StandardCursorType.Arrow),
        };
        if (!strong) button.Classes.Add("subtle");
        return button;
    }

    string laidWords = "\u0002";

    // The parts are made when the place (or the language) changes. Which of them show is the panel's business: it
    // leaves parts out from the front (behind «) as far as its width needs, on every layout, from the sizes the
    // parts really have on screen. A width that changes on every frame (an edge being dragged) makes nothing new.
    void Lay() {
        using var doing = LagWatch.Doing("address bar: parts");
        string words = string.Join("\u0001", parts.Select(p => p.Label));
        if (words == laidWords) return;
        laidWords = words;
        crumbs.Children.Clear();
        if (parts.Count == 0) return;
        var fold = Flat("«", false);
        fold.Click += (_, _) => {
            var rows = new StackPanel();
            var list = new Flyout { Content = rows, Placement = PlacementMode.BottomEdgeAlignedLeft };
            for (int i = Math.Min(crumbs.Hidden, parts.Count) - 1; i >= 0; i--) {
                var part = parts[i];
                var row = Icons.Row(part.Label, () => { list.Hide(); if (part.Place != null) Chosen?.Invoke(part.Place); }, withMarkColumn: false);
                row.IsEnabled = part.Place != null;
                rows.Children.Add(row);
            }
            list.ShowAt(fold);
        };
        ToolTip.SetTip(fold, FolderTexts.ShowAbove.Now);
        crumbs.Children.Add(fold);
        for (int i = 0; i < parts.Count; i++) {
            var part = parts[i];
            Part? next = i + 1 < parts.Count ? parts[i + 1] : null;
            bool last = i == parts.Count - 1;
            var label = Flat(part.Label, true);
            if (last) label.Click += (_, _) => BeginEdit();
            else if (part.Place != null) label.Click += (_, _) => Chosen?.Invoke(part.Place);
            var more = Flat("›", false);
            more.Padding = new Thickness(3, 1);
            more.Click += (_, _) => Inside(part, next, more);
            crumbs.Children.Add(label);
            crumbs.Children.Add(more);
        }
    }

    /// <summary>The folders added to the app may have changed: [＋ View together] is shown or not as they are now.</summary>
    public void KeptChanged() => ShowRow();

    void ShowRow() {
        crumbs.IsVisible = !Editing && !together;
        togetherRow.IsVisible = !Editing && together;
        join.IsVisible = !Editing && !together && place.HasPath && AppState.Catalog?.Model.IsKept(place.Path) == true;
    }

    void JoinWords() {
        if (join.Content is TextBlock words) words.Text = (narrow ? TogetherTexts.JoinShort : TogetherTexts.Join).Now;
        ToolTip.SetTip(join, TogetherTexts.JoinTip.Now);
        Avalonia.Automation.AutomationProperties.SetName(join, TogetherTexts.Join.Now);
    }

    // The list of [＋ View together] and of the ＋ beside the names: the folders added to the app, the ones on the page marked. One of
    // them clicked joins the page, or leaves it, as Ctrl+click on it in the tree does; the folders deeper down are chosen there.
    void JoinList(Button at) {
        var catalog = AppState.Catalog;
        if (catalog == null) return;
        var rows = new StackPanel { MinWidth = 200 };
        var list = new Flyout { Content = new ScrollViewer { Content = rows, MaxHeight = 420 }, Placement = PlacementMode.BottomEdgeAlignedRight };
        rows.Children.Add(new TextBlock { Text = TogetherTexts.ListTitle.Now, FontWeight = FontWeight.SemiBold, FontSize = 12.5, Margin = new Thickness(10, 6, 10, 4) });
        var model = catalog.Model;
        int count = 0;
        foreach (var folder in model.Shelf) {
            if (folder.Hidden || model.PathOf(folder) is not { } path) continue;
            bool on = together ? place.Members.Any(f => PathText.Same(f, path)) : place.HasPath && PathText.Same(place.Path, path);
            // (The folder on screen by itself is not one to add to it.)
            if (on && !together) continue;
            var row = Icons.Row(PathText.NameOf(path), () => { list.Hide(); TogetherAsked?.Invoke(path); }, on);
            ToolTip.SetTip(row, path);
            rows.Children.Add(row);
            count++;
        }
        if (count == 0) rows.Children.Add(new TextBlock { Text = TogetherTexts.ListNone.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(10, 6) });
        rows.Children.Add(new TextBlock { Text = TogetherTexts.ListNote.Now, FontSize = 11.5, Classes = { "subtle" }, Margin = new Thickness(10, 6, 10, 6) });
        list.ShowAt(at);
        Dispatcher.UIThread.Post(() => FirstTipWindow.TryShow(TopLevel.GetTopLevel(this) as Window, at, FirstTipTexts.AlbumTogether, FirstTipWindow.Side.Right), DispatcherPriority.Background);
    }

    // A set was saved or deleted: [Save this set] shows only while the folders on screen are not one already.
    void SetsChanged() { if (together && !Editing) LayTogether(); }

    // "간직하기 › 여행 ✕ + 짤 ✕ + 일상 ✕ … [Save this set]". A name opens that folder by itself; its whole path is its tooltip.
    void LayTogether() {
        using var doing = LagWatch.Doing("address bar: chosen folders");
        togetherRow.Children.Clear();
        var catalog = AppState.Catalog;
        var save = Flat(TogetherTexts.Save.Now, false);
        ToolTip.SetTip(save, TogetherTexts.SaveTip.Now);
        save.Click += (_, _) => SaveAsked?.Invoke(save);
        save.IsVisible = catalog == null || TogetherSets.Of(place, catalog.Model) == null;
        // (Narrow, its short word; the tip has the rest.)
        if (narrow && save.Content is TextBlock saveWords) saveWords.Text = TogetherTexts.SaveButton.Now;
        DockPanel.SetDock(save, Dock.Right);
        togetherRow.Children.Add(save);
        // [With subfolders], always there while folders are shown together (second: before, only an empty spot's right-click
        // had it). It changes this page; a new page starts as the setting says, a saved set as it was saved.
        var deepBox = new CheckBox {
            Classes = { "quiet" }, IsChecked = place.Deep, FontSize = 12.5, MinHeight = 22, MinWidth = 0, Padding = new Thickness(4, 0, 0, 0),
            Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false, Cursor = new Cursor(StandardCursorType.Arrow),
            Content = (narrow ? TogetherTexts.DeepShort : TogetherTexts.Deep).Now,
        };
        ToolTip.SetTip(deepBox, TogetherTexts.DeepTip.Now);
        Avalonia.Automation.AutomationProperties.SetName(deepBox, TogetherTexts.Deep.Now);
        deepBox.Click += (_, _) => DeepAsked?.Invoke();
        DockPanel.SetDock(deepBox, Dock.Right);
        togetherRow.Children.Add(deepBox);
        var add = Flat(TogetherTexts.JoinShort.Now, false);
        add.Padding = new Thickness(5, 1);
        ToolTip.SetTip(add, TogetherTexts.MoreTip.Now);
        Avalonia.Automation.AutomationProperties.SetName(add, TogetherTexts.MoreTip.Now);
        add.Click += (_, _) => JoinList(add);
        DockPanel.SetDock(add, Dock.Right);
        togetherRow.Children.Add(add);
        var names = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var own = Flat(PlaceTexts.Own.Now, true);
        var more = Flat("›", false);
        more.Padding = new Thickness(3, 1);
        more.Click += (_, _) => Inside(new Part(PlaceTexts.Own.Now, null, "app"), null, more);
        names.Children.Add(own);
        names.Children.Add(more);
        var folders = place.Members;
        var shown = Place.NamesOf(folders);
        bool deep = place.Deep;
        for (int i = 0; i < folders.Count; i++) {
            string folder = folders[i], name = shown[i];
            if (i > 0) names.Children.Add(new TextBlock { Text = "+", FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0) });
            var label = Flat(name, true);
            if (label.Content is TextBlock words) words.MaxWidth = 160;
            ToolTip.SetTip(label, folder);
            label.Click += (_, _) => Chosen?.Invoke(deep ? Place.Scope(folder) : Place.Folder(folder));
            var off = Flat("✕", false);
            off.Padding = new Thickness(3, 1);
            if (off.Content is TextBlock mark) mark.FontSize = 10;
            string tip = TogetherTexts.TakeOutOne.Format(name);
            ToolTip.SetTip(off, tip);
            Avalonia.Automation.AutomationProperties.SetName(off, tip);
            off.Click += (_, _) => TogetherLeft?.Invoke(folder);
            names.Children.Add(label);
            names.Children.Add(off);
        }
        togetherRow.Children.Add(names);
    }

    // A drive as File Explorer writes it: "Name (E:)".
    static string NameOf(Catalog catalog, string letter) =>
        catalog.Drives.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase)) is { Label.Length: > 0 } drive ? drive.Label + " (" + letter + ":)" : letter + ":";

    // The list under a ›: what is inside that part. Folder names are read behind and the list opens when they are in.
    void Inside(Part part, Part? next, Button at) {
        var catalog = AppState.Catalog;
        if (catalog == null) return;
        var rows = new StackPanel { MinWidth = 180 };
        var list = new Flyout { Content = new ScrollViewer { Content = rows, MaxHeight = 420 }, Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Add(string label, Place to, bool marked = false) =>
            rows.Children.Add(Icons.Row(label, () => { list.Hide(); Chosen?.Invoke(to); }, marked));
        void Open() {
            if (rows.Children.Count == 0) rows.Children.Add(new TextBlock { Text = FolderTexts.NoFoldersInside.Now, Classes = { "subtle" }, Margin = new Thickness(10, 6) });
            list.ShowAt(at);
        }
        if (part.Kind == "app") {
            foreach (var one in new[] { Place.Everything, Place.Covered, Place.Uncovered }) Add(one.Title, one, one.Equals(place));
            var model = catalog.Model;
            foreach (var folder in model.Shelf)
                if (!folder.Hidden && model.PathOf(folder) is { } path) Add(PathText.NameOf(path), Place.Folder(path));
            Open();
        } else if (part.Kind == "pc") {
            foreach (string letter in catalog.DriveLetters()) Add(NameOf(catalog, letter), Place.Folder(letter + @":\"), next?.Place != null && PathText.Same(next.Place.Path, letter + @":\"));
            Open();
        } else if (part.Place is { HasPath: true } folder) {
            string root = folder.Path;
            catalog.Subfolders(root, names => {
                foreach (string name in names) {
                    string path = PathText.Join(root, name);
                    Add(name, Place.Folder(path), next?.Place != null && PathText.Same(next.Place.Path, path));
                }
                Open();
            });
        }
    }

    // ----- typing a path -----

    public void BeginEdit() {
        edit.Text = place.AddressText;
        edit.IsVisible = true;
        ShowRow();
        SetLine("Accent");
        Dispatcher.UIThread.Post(() => { edit.Focus(); edit.SelectAll(); }, DispatcherPriority.Input);
    }

    void EndEdit() {
        suggestions.Hide();
        if (!Editing) return;
        bool hadKeys = edit.IsFocused;
        edit.IsVisible = false;
        ShowRow();
        SetLine("Line");
        if (together) LayTogether(); else Lay();
        // A hidden box would keep the keyboard, and every key would go nowhere. (When another box was pressed the keyboard is
        // there already, and stays there.)
        if (hadKeys) Left?.Invoke();
    }

    void EditKeys(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) { EndEdit(); e.Handled = true; }
        else if (e.Key == Key.Enter) {
            string text = edit.Text ?? "";
            EndEdit();
            Typed?.Invoke(text);
            e.Handled = true;
        } else if ((e.Key == Key.Down || e.Key == Key.Up) && suggested.Count > 0) {
            suggestedAt = Math.Clamp(suggestedAt + (e.Key == Key.Down ? 1 : -1), 0, suggested.Count - 1);
            Fill(suggested[suggestedAt]);
            MarkSuggestion();
            e.Handled = true;
        } else if (e.Key == Key.Tab && suggested.Count > 0) {
            Fill(suggested[Math.Max(0, suggestedAt)] + "\\");
            Suggest();
            e.Handled = true;
        }
    }

    void Fill(string text) {
        filling = true;
        edit.Text = text;
        edit.CaretIndex = text.Length;
        filling = false;
    }

    void MarkSuggestion() {
        for (int i = 0; i < suggestionRows.Children.Count; i++)
            if (suggestionRows.Children[i] is Button row) row.Classes.Set("on", i == suggestedAt);
    }

    // Folder names that start with what is typed after the last "\", like File Explorer's suggestions.
    void Suggest() {
        var catalog = AppState.Catalog;
        string text = Environment.ExpandEnvironmentVariables((edit.Text ?? "").Trim('"')).Replace('/', '\\');
        int cut = text.LastIndexOf('\\');
        int asked = ++suggestAsked;
        if (catalog == null || cut < 2) { suggested.Clear(); suggestions.Hide(); return; }
        string parent = text[..(cut + 1)], start = text[(cut + 1)..];
        catalog.Subfolders(PathText.Clean(parent), names => {
            if (asked != suggestAsked || !Editing) return;
            suggested.Clear();
            suggestionRows.Children.Clear();
            suggestedAt = -1;
            foreach (string name in names.Where(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase)).Take(12)) {
                string path = parent + name;
                suggested.Add(path);
                suggestionRows.Children.Add(Icons.Row(path, () => { EndEdit(); Left?.Invoke(); Typed?.Invoke(path); }, withMarkColumn: false));
            }
            if (suggested.Count == 0) { suggestions.Hide(); return; }
            suggestionRows.MinWidth = Math.Max(260, Bounds.Width);
            if (!suggestions.IsOpen) suggestions.ShowAt(this);
            // The list must not take the keyboard from the box.
            edit.Focus();
        });
    }

    // For the checks.
    internal IReadOnlyList<string> PartLabels => parts.Select(p => p.Label).ToList();
    /// <summary>The parts on screen now, left to right (« first when parts are left out), by their words.</summary>
    internal IReadOnlyList<Control> ShownCrumbs => crumbs.Shown;
    internal TextBox EditBox => edit;
}

/// <summary>
/// The address bar's parts side by side: «, then for each part its name and its ›. When they do not all fit, parts
/// are left out from the front; the last part (where the window is) always shows, shortened with "…" if it must.
/// An empty end is kept free while that is possible, to click for typing.
/// </summary>
sealed class CrumbPanel : Panel {
    /// <summary>Room kept free after the last part while parts can still be left out for it.</summary>
    public const double EmptyEnd = 40;

    /// <summary>How many parts are left out from the front right now.</summary>
    public int Hidden { get; private set; }

    int Parts => Math.Max(0, (Children.Count - 1) / 2);
    Control Fold => Children[0];
    Control Label(int part) => Children[1 + part * 2];
    Control More(int part) => Children[2 + part * 2];

    public IReadOnlyList<Control> Shown {
        get {
            var shown = new List<Control>();
            if (Children.Count == 0) return shown;
            if (Hidden > 0) shown.Add(Fold);
            for (int i = Hidden; i < Parts; i++) { shown.Add(Label(i)); shown.Add(More(i)); }
            return shown;
        }
    }

    // How many parts from the front do not fit in this room. The last one is never left out.
    int HiddenFor(double room) {
        int hidden = 0;
        for (; hidden < Parts - 1; hidden++) {
            double width = hidden > 0 ? Fold.DesiredSize.Width : 0;
            for (int i = hidden; i < Parts; i++) width += Label(i).DesiredSize.Width + More(i).DesiredSize.Width;
            if (width <= room) break;
        }
        return hidden;
    }

    protected override Size MeasureOverride(Size available) {
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double height = 0, width = 0;
        foreach (var child in Children) {
            child.Measure(infinite);
            height = Math.Max(height, child.DesiredSize.Height);
            width += child.DesiredSize.Width;
        }
        // It asks for no more than it is given: the row it sits in decides its width.
        return new Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final) {
        if (Children.Count == 0) return final;
        Hidden = HiddenFor(final.Width - EmptyEnd);
        var away = new Rect(-100000, 0, 0, 0);
        double x = 0;
        if (Hidden > 0) { Fold.Arrange(new Rect(x, 0, Fold.DesiredSize.Width, final.Height)); x += Fold.DesiredSize.Width; }
        else Fold.Arrange(away);
        for (int i = 0; i < Parts; i++) {
            var label = Label(i);
            var more = More(i);
            if (i < Hidden) { label.Arrange(away); more.Arrange(away); continue; }
            double wide = label.DesiredSize.Width;
            // The last part takes what is left when it does not fit whole (its name ends in "…").
            if (i == Parts - 1) wide = Math.Max(0, Math.Min(wide, final.Width - x - more.DesiredSize.Width));
            label.Arrange(new Rect(x, 0, wide, final.Height));
            if (label is Button { Tag: string name } button) ToolTip.SetTip(button, wide < label.DesiredSize.Width - 0.5 ? name : null);
            x += wide;
            more.Arrange(new Rect(x, 0, more.DesiredSize.Width, final.Height));
            x += more.DesiredSize.Width;
        }
        return final;
    }
}
