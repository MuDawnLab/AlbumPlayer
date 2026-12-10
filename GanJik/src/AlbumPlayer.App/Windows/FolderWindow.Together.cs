using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// "특정폴더만 모아 보기": folders of the app's own chosen in the tree, their files on one page in every order the window has.
// Who never chooses one sees nothing of it but two lines in a folder's menu.
public sealed partial class FolderWindow {
    void SetUpTogether() {
        tree.TogetherAsked += folder => ToggleTogether(folder, fromTree: true);
        tree.SetChosen += set => OpenSet(set, fromTree: true);
        address.TogetherLeft += folder => ToggleTogether(folder, fromTree: false);
        address.SaveAsked += AskSaveSet;
        address.TogetherAsked += folder => ToggleTogether(folder, fromTree: false);
        address.DeepAsked += ToggleDeep;
    }

    // Is this folder shown together on screen now?
    bool InTogether(string folder) => view.Place.Members.Any(f => PathText.Same(f, folder));

    // Can it join the page on screen: a folder of the app's own, on a page of chosen folders or beside another folder of the app's own.
    bool CanJoin(string folder) {
        var model = catalog.Model;
        if (!model.IsKept(folder)) return false;
        var here = view.Place;
        return here.Kind == PlaceKind.Together || here.HasPath && model.IsKept(here.Path) && !PathText.Same(here.Path, folder);
    }

    // Ctrl+click on a folder of the app's own in the tree, the two lines of its menu, or a ✕ in the address bar. Choosing one beside the
    // folder on screen starts a page of the two (with what is under them, where the folder was shown so); there one more joins it and one
    // chosen again leaves it, without a step in [Back]. With one left it is that folder by itself again. Anywhere else Ctrl+click opens
    // the folder, as a click does (it did nothing else before).
    void ToggleTogether(string folder, bool fromTree) {
        var here = view.Place;
        if (here.Kind == PlaceKind.Together) {
            var folders = here.Members.ToList();
            int at = folders.FindIndex(f => PathText.Same(f, folder));
            if (at >= 0) folders.RemoveAt(at); else folders.Add(folder);
            if (Left(folders, here.Deep) is not { } next) return;
            // (Back to the folder it began from, where that is the step before: as it was left, scrolled where it was, with what is under
            // it or not as it was then.)
            if (next.Kind != PlaceKind.Together && view.History.Behind is [var before, ..] && before.HasPath && PathText.Same(before.Path, next.Path)) { GoBack(); return; }
            wentCount++;
            view.GoInstead(next);
            return;
        }
        if (CanJoin(folder)) {
            // What is under them shows from the start as the setting says (first: it does), and always where the folder was shown so.
            var together = Place.Together([here.Path, folder], AppState.Settings.Get(AppSettings.TogetherDeep) || here.Kind == PlaceKind.Scope);
            if (fromTree) GoFromTree(together); else Go(together);
            return;
        }
        if (here.HasPath && PathText.Same(here.Path, folder)) return;
        if (fromTree) GoFromTree(Place.Folder(folder)); else Go(Place.Folder(folder));
    }

    // The page of the folders still there: together, or with one left that folder by itself. ('하위 폴더도 함께 보기', on at
    // first, makes a page of two show what is under them; one left used to become that folder with everything under it on
    // one page:, 4.)
    static Place? Left(IReadOnlyList<string> folders, bool deep) => folders.Count == 1 ? Place.Folder(folders[0]) : Place.Of(folders, deep);

    // The lines of a folder's menu in the tree: the same as Ctrl+click, which is written lightly beside them.
    void AddTogetherEntries(List<MenuEntry> entries, string path) {
        if (view.Place.Kind == PlaceKind.Together && InTogether(path))
            entries.Add(new MenuEntry(TogetherTexts.TakeOut.Now + "\t" + TogetherTexts.CtrlClick.Now, () => ToggleTogether(path, fromTree: false)));
        else if (CanJoin(path))
            entries.Add(new MenuEntry(TogetherTexts.Add.Now + "\t" + TogetherTexts.CtrlClick.Now, () => ToggleTogether(path, fromTree: false)));
    }

    // On the page of chosen folders, its menu shows or hides what is under them ([Show subfolders too, in one page], marked while it does).
    void AddTogetherPageEntries(List<MenuEntry> entries) {
        if (view.Place.Kind != PlaceKind.Together) return;
        var here = view.Place;
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(FolderTexts.ScopeHere.Now, ToggleDeep) { Marked = here.Deep });
    }

    // [With subfolders] in the address bar and the line of the page's menu: the page of chosen folders with what is under them, or without.
    void ToggleDeep() {
        var here = view.Place;
        if (here.Kind != PlaceKind.Together) return;
        wentCount++;
        view.GoInstead(Place.Together(here.Members, !here.Deep));
    }

    // A folder shown together is not there any more: the page goes on without it and says so. False when none of them is left (the window
    // then goes where it would from that folder).
    bool LeftTogether(string folder) {
        var here = view.Place;
        var lost = here.Members.Where(f => PathText.IsUnder(f, folder)).ToList();
        if (lost.Count == 0) return true;
        var rest = here.Members.Where(f => !PathText.IsUnder(f, folder)).ToList();
        if (Left(rest, here.Deep) is not { } next) return false;
        Notices.Show(new Notice(TogetherTexts.Gone.Format(string.Join(", ", lost.Select(PathText.NameOf)))));
        wentCount++;
        view.GoInstead(next);
        return true;
    }

    // ----- named sets -----

    // A set opens with its folders that are here; those left out (a drive not plugged in, a folder gone) are said briefly.
    void OpenSet(TogetherSets.Set set, bool fromTree) {
        var (place, left) = TogetherSets.Open(set, catalog);
        string names = string.Join(", ", left);
        if (place == null) { Warn(TogetherTexts.NoneLeft.Now, TogetherTexts.LeftBody.Format(names)); return; }
        if (fromTree) GoFromTree(place); else Go(place);
        if (left.Count > 0) Notices.Show(new Notice(TogetherTexts.SomeLeft.Format(left.Count), TogetherTexts.LeftBody.Format(names)));
    }

    // The menu of a set's row: open it, give it another name, delete it (its folders and files stay as they are).
    void SetMenu(TogetherSets.Set set, Control at) {
        var entries = new List<MenuEntry> {
            new(FolderTexts.Open.Now, () => OpenSet(set, fromTree: false)),
            new(FolderTexts.OpenInNewWindow.Now, () => {
                if (TogetherSets.Open(set, catalog).Place is { } place) FolderWindows.Open(place, this);
                else OpenSet(set, fromTree: false);
            }),
            MenuEntry.Divider,
            new(TogetherTexts.Rename.Now, () => AskName(at, TogetherTexts.RenameTitle.Now, set.Name, name => TogetherSets.Rename(set, name))),
            new(TogetherTexts.Delete.Now, () => DeleteSet(set)),
        };
        MenuFrame.Show(at, entries);
    }

    void DeleteSet(TogetherSets.Set set) {
        int at = TogetherSets.Delete(set);
        if (at < 0) return;
        Notices.Show(new Notice(TogetherTexts.Deleted.Format(set.Name), TogetherTexts.DeletedBody.Now, NoticeKind.Done) {
            Actions = [new NoticeAction(TogetherTexts.Undo.Now, () => TogetherSets.Restore(set, at))], Seconds = 6,
        });
    }

    // [Save this set] in the address bar: the folders on screen get a name and a row in the tree.
    void AskSaveSet(Control at) {
        if (view.Place.Kind != PlaceKind.Together) return;
        var place = view.Place;
        AskName(at, TogetherTexts.NameTitle.Now, TogetherSets.Clean(place.Title), name => {
            if (TogetherSets.Save(name, place, catalog.Model) is { } saved) Notices.Show(new Notice(TogetherTexts.Saved.Format(saved), null, NoticeKind.Done));
            else Warn(TogetherTexts.NotSaved.Now, TogetherTexts.NotSavedBody.Now);
        });
    }

    // A small box under a button for a name: Enter or [Save] keeps it, Esc or [Cancel] leaves it.
    void AskName(Control at, string title, string start, Action<string> done) {
        var box = new TextBox {
            Text = start, MaxLength = TogetherSets.NameMost, MinWidth = 240,
            PlaceholderText = L.P("예: 여행 사진 모음, 2026년 영상", "e.g., Travel photos, 2026 videos"),
        };
        Avalonia.Automation.AutomationProperties.SetName(box, title);
        var save = new Button { Classes = { "plain", "primary" }, Content = TogetherTexts.SaveButton.Now };
        var cancel = new Button { Classes = { "plain" }, Content = TogetherTexts.Cancel.Now };
        var panel = new StackPanel {
            Spacing = 8, Margin = new Thickness(4), Width = 280, Children = {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
                box,
                new TextBlock { Text = TextRules.KeepWords(TogetherTexts.NameNote.Now), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, LineHeight = 17, Classes = { "subtle" } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } },
            },
        };
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedRight };
        bool kept = false;
        void Keep() {
            string name = TogetherSets.Clean(box.Text);
            if (kept || name.Length == 0) return;
            kept = true;
            flyout.Hide();
            done(name);
        }
        save.Click += (_, _) => Keep();
        cancel.Click += (_, _) => flyout.Hide();
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Keep(); e.Handled = true; }
            else if (e.Key == Key.Escape) { flyout.Hide(); e.Handled = true; }
        };
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        // (A row of the tree may have been made anew while its menu was open.)
        flyout.ShowAt(at.IsAttachedToVisualTree() ? at : tree);
    }

    // For the checks.
    internal void ToggleTogetherForChecks(string folder) => ToggleTogether(folder, fromTree: true);
}
