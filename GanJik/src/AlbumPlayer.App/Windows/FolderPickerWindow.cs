using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Choosing a folder. Windows' own window for it opens, the one that looks like File Explorer (its tree, the pinned folders, an
/// address to type into), at the folder on screen (the old app's FolderDialog). Where Windows can't show it, a small window of
/// our own stands in, in the look of the folder window: the address bar on top, the folders inside as a list, and [Choose this
/// folder]. Double-click goes into a folder; the folder on screen is the one that is chosen. Reading folders happens behind.
/// </summary>
public sealed class FolderPickerWindow : AppWindow {
    readonly Catalog catalog;
    readonly AddressBar address = new();
    readonly FolderPane pane = new();
    readonly Button choose = new() { Classes = { "plain", "chosen" }, MinWidth = 120 };
    Place place;

    // Windows' window is up (or coming): a second press of Ctrl+O opens no other.
    static bool choosing;

    /// <summary>For the checks: no window of Windows comes up on the person's screen.</summary>
    internal static bool OwnForChecks { get; set; }

    public static async void Choose(Window owner, string? startAt, Action<string> chosen) {
        if (choosing) return;
        string? path = null;
        bool answered = false;   // Windows' own window was up, and a folder was chosen in it or it was closed
        choosing = true;
        try {
            var windows = owner.StorageProvider;
            if (windows.CanPickFolder && !OwnForChecks) {
                // Where it starts is asked of the disk behind; a drive that has to wake first is not waited for.
                IStorageFolder? start = null;
                if (startAt != null) {
                    var asked = Task.Run(() => windows.TryGetFolderFromPathAsync(startAt.EndsWith(':') ? startAt + "\\" : startAt));
                    if (await Task.WhenAny(asked, Task.Delay(600)) == asked && asked.IsCompletedSuccessfully) start = asked.Result;
                }
                var picked = await windows.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = FolderTexts.PickerTitle.Now, AllowMultiple = false, SuggestedStartLocation = start });
                answered = true;
                path = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { choosing = false; }
        // What follows runs outside the lines above on purpose: an error of what is done with the folder is not an error of
        // Windows' window, and must not bring our own window up after a folder was chosen. And nothing is done for a window
        // that was closed meanwhile: a window can't be opened on a closed one (that ended the program).
        try {
            if (!IsUp(owner)) return;
            if (answered) { if (!string.IsNullOrEmpty(path)) chosen(PathText.TrimEnd(path)); }
            else OwnWindow(owner, startAt, chosen);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    static bool IsUp(Window window) => window.IsVisible && window.TryGetPlatformHandle() != null;

    static void OwnWindow(Window owner, string? startAt, Action<string> chosen) {
        var catalog = AppState.Catalog;
        if (catalog == null || !IsUp(owner)) return;
        var window = new FolderPickerWindow(catalog, startAt != null ? Place.Folder(startAt) : Place.ThisPc, chosen);
        window.ShowDialog(owner);
    }

    FolderPickerWindow(Catalog catalog, Place start, Action<string> chosen) : base(false) {
        this.catalog = catalog;
        place = start;
        Tx.Follow(this, w => w.Title = FolderTexts.PickerTitle.Now);
        SetBaseSize(640, 480, 380, 300);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var top = new DockPanel { Margin = new Thickness(8, 6, 8, 4) };
        var up = Icons.Button(Icons.Up, FolderTexts.Up, () => {
            if (place.IsFolder) Go(PathText.Parent(place.Path) is { } parent ? Place.Folder(parent) : Place.ThisPc);
        });
        DockPanel.SetDock(up, Dock.Left);
        top.Children.Add(up);
        address.Margin = new Thickness(4, 0, 0, 0);
        top.Children.Add(address);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 8, 10, 10) };
        var cancel = new Button { Classes = { "plain" }, MinWidth = 80, IsCancel = true }.Label(FolderTexts.Cancel);
        cancel.Click += (_, _) => Close();
        choose.Label(FolderTexts.PickThis);
        choose.Click += (_, _) => {
            // A folder marked in the list is the one meant; otherwise the folder on screen.
            string? path = pane.Chosen.Count == 1 ? pane.Chosen[0] : place.IsFolder ? place.Path : null;
            if (path == null) return;
            Close();
            try { chosen(path); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        };
        bottom.Children.Add(choose);
        bottom.Children.Add(cancel);

        var whole = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        whole.Children.Add(top);
        whole.Children.Add(bottom);
        whole.Children.Add(pane);
        Body = whole;

        address.Chosen += Go;
        address.Typed += typed => { if (Place.FromTyped(typed) is { } to && (to.IsFolder || to.Kind == PlaceKind.ThisPc)) Go(to); };
        pane.Opened += path => Go(Place.Folder(path));
        catalog.ListingsChanged += ListingsChanged;
        Closed += (_, _) => catalog.ListingsChanged -= ListingsChanged;
        Go(start);
    }

    void ListingsChanged(IReadOnlyList<string> paths) {
        if (place.IsFolder && paths.Any(p => PathText.Same(p, place.Path))) Fill();
    }

    void Go(Place to) {
        if (!to.IsFolder && to.Kind != PlaceKind.ThisPc) return;
        place = to;
        address.Show(place);
        if (place.IsFolder) catalog.Open(place.Path);
        Fill();
    }

    void Fill() {
        IReadOnlyList<string> folders;
        FolderListing? listing = null;
        if (place.IsFolder) {
            listing = catalog.Listings.Find(place.Path);
            folders = listing == null ? [] : listing.Folders.Where(f => !f.Hidden && !f.System).Select(f => PathText.Join(listing.Path, f.Name)).ToList();
        } else folders = catalog.DriveLetters().Select(letter => letter + @":\").ToList();
        // The folders are all this window shows: they take the whole area.
        pane.Show(folders, noFiles: true, place.ToStored(), listing);
        pane.Height = double.NaN;
        choose.IsEnabled = place.IsFolder;
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Key == Key.Escape && e.Source is not TextBox) { Close(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    // For the checks.
    internal FolderPane Pane => pane;
    internal Button ChooseButton => choose;
    internal Place Place => place;
}
