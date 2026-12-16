using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Tags. Opened for some tiles, it shows every tag as a button: pressed, the tag is on all of them; a click puts
/// it on or takes it off, and a new tag is typed in a box. Opened by itself, it lists the tags to rename or delete.
/// A tag belongs to the original (every cover of it carries the tag) and the original's file is never touched.
/// What it shows is read from the records in memory, and a change is on screen at once and written behind.
/// </summary>
public sealed class TagWindow : AppWindow {
    readonly Catalog catalog;
    readonly IReadOnlyList<Tile> tiles;
    readonly WrapPanel chips = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
    readonly StackPanel rows = new() { Spacing = 6 };
    readonly TextBox box = new() { Classes = { "plain" }, MinWidth = 180, MaxLength = 60 };
    readonly TextBlock empty = new() { FontSize = 13, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
    string armed = "", deleting = "";
    // What was last asked for each tag, until the records show it: a second click right after the first does the
    // opposite of the first, not the same again.
    readonly Dictionary<string, bool> asked = new(StringComparer.OrdinalIgnoreCase);
    bool gone;

    /// <summary>Tags for these tiles.</summary>
    public static TagWindow Open(Window owner, Catalog catalog, IReadOnlyList<Tile> tiles) {
        var window = new TagWindow(catalog, tiles) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Show(owner);
        return window;
    }

    /// <summary>Every tag, to rename or delete.</summary>
    public static TagWindow Manage(Window owner, Catalog catalog) => Open(owner, catalog, []);

    bool Managing => tiles.Count == 0;

    TagWindow(Catalog catalog, IReadOnlyList<Tile> tiles) : base(false) {
        this.catalog = catalog;
        // One entry for each original (its covers share its tags).
        // (In a folder where Windows tells names apart by case, "A.jpg" and "a.jpg" are two.)
        this.tiles = tiles.GroupBy(t => t.CaseExact ? t.Path : t.Path.ToUpperInvariant(), StringComparer.Ordinal).Select(g => g.First()).ToList();
        SetBaseSize(520, 420, 320, 240);
        SizeToContent = SizeToContent.Height;
        Height = double.NaN;
        MaxHeight = 640;
        CanResize = false;
        ShowInTaskbar = false;
        Tx.Follow(this, w => w.Title = (Managing ? CoverTexts.TagManageTitle : CoverTexts.TagWindowTitle).Now);

        var page = new StackPanel { Margin = new Thickness(20, 14, 20, 16), Spacing = 10 };
        if (Managing) {
            page.Children.Add(new TextBlock { FontSize = 16, FontWeight = FontWeight.SemiBold }.Text(CoverTexts.TagManageTitle));
            page.Children.Add(rows);
        } else {
            string title = this.tiles.Count == 1 ? CoverTexts.TagForOne.Format(this.tiles[0].Name) : CoverTexts.TagFor.Format(this.tiles.Count);
            page.Children.Add(new TextBlock { Text = TextRules.KeepWords(title), FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            page.Children.Add(chips);
            box.PlaceholderText = CoverTexts.TagNew.Now;
            Avalonia.Automation.AutomationProperties.SetName(box, CoverTexts.TagNew.Now);
            var add = new Button { Classes = { "plain" } }.Label(CoverTexts.TagAdd);
            add.Click += (_, _) => AddTyped();
            // Enter with a word typed adds it; Enter on the empty box is [Close] (the old app's way).
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (!AddTyped()) Close(); e.Handled = true; } };
            // The tags the chosen files have come first, then every other in the usual order. (Where each is does not change
            // while the window is open.)
            var ids = ItemIds(catalog.Model);
            order.AddRange(catalog.Model.Tags.All.Select(t => t.Name).Where(n => ids.Any(id => id != 0 && catalog.Model.Tags.Carries(id, n))));
            page.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6, Children = { box, add } });
            page.Children.Add(new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 18 }.Text(CoverTexts.TagHint, keepWords: true));
        }
        page.Children.Add(empty);
        var close = new Button { Classes = { "plain" }, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right }.Label(Texts.Close);
        // A word still in the box counts: nobody expects it to be thrown away. (Esc leaves it, as Cancel did.)
        close.Click += (_, _) => { AddTyped(); Close(); };
        page.Children.Add(close);
        Body = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        catalog.ModelChanged += Fill;
        Closed += (_, _) => { gone = true; catalog.ModelChanged -= Fill; };
        Fill();
        Opened += (_, _) => { if (!Managing) box.Focus(); };
    }

    // The records of the originals in question, as they are now (one that has no record yet carries no tag).
    List<long> ItemIds(LibraryModel model) {
        var ids = new List<long>(tiles.Count);
        foreach (var tile in tiles) {
            long id = tile.ItemId;
            if (id == 0 && model.Volumes.TryStore(tile.Path, out var place)) id = model.ItemAt(place, tile.CaseExact)?.Id ?? 0;
            ids.Add(id);
        }
        return ids;
    }

    void Fill() {
        if (gone) return;
        var model = catalog.Model;
        var all = model.Tags.All;
        foreach (var tag in all)
            if (!order.Contains(tag.Name, StringComparer.OrdinalIgnoreCase)) order.Add(tag.Name);
        empty.IsVisible = all.Count == 0;
        empty.Text = TextRules.KeepWords(CoverTexts.TagNone.Now + (Managing ? "\n" + CoverTexts.TagNoneBody.Now : ""));
        if (Managing) {
            // Said only once the tag is really gone from the records.
            if (deleting.Length > 0 && !model.Tags.Has(deleting)) {
                Notices.Show(new Notice(CoverTexts.TagDeleted.Format(deleting), null, NoticeKind.Done));
                deleting = "";
            }
            FillRows(all);
            return;
        }
        var ids = ItemIds(model);
        chips.Children.Clear();
        foreach (string name in order) {
            int on = ids.Count(id => id != 0 && model.Tags.Carries(id, name));
            bool every = on == ids.Count, some = on > 0 && !every;
            if (asked.TryGetValue(name, out bool wanted) && (wanted ? every : on == 0)) asked.Remove(name);
            var chip = new Button { Classes = { "plain" }, Content = (every ? "✓ " : some ? "– " : "　") + name, MinWidth = 0, IsEnabled = model.Tags.Has(name) };
            chip.Classes.Set("chosen", every);
            if (some) ToolTip.SetTip(chip, CoverTexts.TagSome.Now);
            string tag = name;
            // On all of them: taken off. On some or none: put on all.
            chip.Click += (_, _) => {
                bool next = !(asked.TryGetValue(tag, out bool last) ? last : every);
                asked[tag] = next;
                catalog.SetTag(tiles, tag, next);
            };
            chips.Children.Add(chip);
        }
        chips.IsVisible = all.Count > 0;
    }

    // New tags are appended so existing rows keep their places.
    readonly List<string> order = [];

    bool AddTyped() {
        string name = TagTable.Clean(box.Text);
        if (Managing || name.Length == 0) return false;
        box.Text = "";
        if (!order.Contains(name, StringComparer.OrdinalIgnoreCase)) order.Add(name);
        catalog.SetTag(tiles, name, true);
        return true;
    }

    void FillRows(IReadOnlyList<(string Name, int Count)> all) {
        rows.Children.Clear();
        var counts = all.ToDictionary(t => t.Name, t => t.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var name in order) {
            bool exists = counts.TryGetValue(name, out int count);
            string tag = name;
            var edit = new TextBox {
                Classes = { "plain" }, Text = name, Width = 200, MaxLength = 60,
                PlaceholderText = L.P("새 태그 이름 (Enter 저장 · Esc 취소)", "New tag name (Enter to save · Esc to cancel)"),
            };
            ToolTip.SetTip(edit, L.P("Enter로 저장 · Esc로 취소", "Enter to save · Esc to cancel"));
            Avalonia.Automation.AutomationProperties.SetName(edit, CoverTexts.TagRename.Now);
            void Rename() { string to = TagTable.Clean(edit.Text); if (to.Length > 0 && to != tag) { if (!order.Contains(to, StringComparer.OrdinalIgnoreCase)) order[order.IndexOf(tag)] = to; catalog.RenameTag(tag, to); } else edit.Text = tag; }
            edit.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Rename(); e.Handled = true; } else if (e.Key == Key.Escape) { edit.Text = tag; e.Handled = true; } };
            var rename = new Button { Classes = { "plain" } }.Label(CoverTexts.TagRename);
            rename.Click += (_, _) => Rename();
            // Deleting asks by being pressed twice: the first press only changes what the button says.
            var delete = new Button { Classes = { "plain" }, Content = (armed == tag ? CoverTexts.TagDeleteSure : CoverTexts.TagDelete).Now };
            delete.Click += (_, _) => {
                if (armed != tag) { armed = tag; Fill(); return; }
                armed = "";
                deleting = tag;
                catalog.DeleteTag(tag);
            };
            var number = new TextBlock { Text = CoverTexts.TagCount.Format(count), FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, MinWidth = 44 };
            rows.Children.Add(new WrapPanel { IsEnabled = exists, Opacity = exists ? 1 : 0.35, Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 4, Children = { edit, number, rename, delete } });
        }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (!e.Handled && e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    // For the checks.
    internal WrapPanel ChipsForChecks => chips;
    internal StackPanel RowsForChecks => rows;
    internal void AddForChecks(string name) { box.Text = name; AddTyped(); }
}
