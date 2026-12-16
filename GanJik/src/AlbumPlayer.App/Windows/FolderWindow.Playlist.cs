using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using T = AlbumPlayer.Core.SlideTexts;

namespace AlbumPlayer.App.Windows;

public sealed partial class FolderWindow {
    readonly Button playlistButton = new() { Classes = { "flat", "edge" } };
    readonly PlaylistWindow? playlistTarget;
    Button? acceptPlaylist, addCurrentFolder;
    CheckBox? recursive;
    TextBlock? destinationName;

    void OpenPlaylist() {
        if (playlistTarget == null) PlaylistWindow.Open(catalog);
        else AlbumPlayerApp.ComeUp(playlistTarget);
    }

    PlaylistBatch PlaylistSelection(Tile? asked = null) {
        var folders = pane.Chosen;
        var available = folders.Where(path => pane.FoundOf(path) is not { Offline: true }).ToArray();
        return new(TargetsOf(asked).Select(t => t.Path).ToArray(), available, recursive?.IsChecked == true,
            AppState.Settings.Get(AppSettings.FoldersBelow), folders.Count - available.Length);
    }

    IEnumerable<MenuEntry> PlaylistEntries(PlaylistBatch batch) {
        var explanation = batch.Folders.Count == 0 ? T.PickHint.Now : T.Direct.Now;
        yield return new MenuEntry(T.Append.Now, () => {
            if (playlistTarget != null) AddToTarget(batch);
            else PlaylistWindow.FromAlbum(catalog, this, batch, create: false);
        }) { About = batch.Recursive ? T.Recursive.Now : explanation };
        yield return new MenuEntry(T.Create.Now, () => PlaylistWindow.FromAlbum(catalog, this, batch, create: true)) {
            About = batch.Recursive ? T.Recursive.Now : explanation
        };
    }

    void PreparePlaylistPicker(DockPanel whole, PlaylistWindow target, bool folders) {
        grid.PickMode = true;
        acceptPlaylist = new Button { Classes = { "plain", "chosen" }, Content = T.Picked.Now };
        acceptPlaylist.Click += (_, _) => AcceptPlaylistSelection();
        recursive = new CheckBox { Content = T.Recursive.Now, IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        addCurrentFolder = new Button { Classes = { "plain" }, Content = T.ThisFolder.Now };
        ToolTip.SetTip(addCurrentFolder, L.P("검색과 필터에 가려진 사진과 영상도 포함합니다.", "Includes photos and videos hidden by search and filters."));
        addCurrentFolder.Click += (_, _) => {
            if (FolderOnScreen is { } path) AddToTarget(new([], [path], recursive.IsChecked == true));
        };
        var cancel = new Button { Classes = { "plain" }, Content = WorkTexts.Cancel.Now };
        cancel.Click += (_, _) => Close();
        destinationName = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 220, FontWeight = FontWeight.SemiBold };
        var bar = new WrapPanel { Margin = new Thickness(8, 4), ItemSpacing = 8, LineSpacing = 4 };
        bar.Children.Add(destinationName);
        bar.Children.Add(acceptPlaylist);
        bar.Children.Add(cancel);
        if (folders) bar.Children.Add(addCurrentFolder);
        bar.Children.Add(recursive);
        if (!folders) bar.Children.Add(addCurrentFolder);
        DockPanel.SetDock(bar, Dock.Bottom);
        whole.Children.Insert(whole.Children.IndexOf(body), bar);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var place in FolderWindows.Open_.Select(w => w.View.Place).Append(Place.ThisPc).DistinctBy(p => p.ToStored())) {
            var tab = new Button { Classes = { "flat" }, Content = new TextBlock {
                Text = place.Title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190
            }};
            ToolTip.SetTip(tab, place.HasPath ? place.Path : place.Title);
            tab.Click += (_, _) => Go(place);
            view.PlaceChanged += () => tab.Classes.Set("on", view.Place.Equals(place));
            tabs.Children.Add(tab);
        }
        if (tabs.Children.Count > 1) {
            var strip = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(6, 0) };
            DockPanel.SetDock(strip, Dock.Top);
            whole.Children.Insert(whole.Children.IndexOf(body), strip);
        }
        Activated += (_, _) => UpdatePlaylistPicker(grid.SelectedCount + pane.ChosenCount);
    }

    void UpdatePlaylistPicker(int count) {
        if (playlistTarget == null || acceptPlaylist == null || addCurrentFolder == null || destinationName == null) return;
        destinationName.Text = T.Title.Now + " · " + playlistTarget.DisplayName;
        ToolTip.SetTip(destinationName, destinationName.Text);
        acceptPlaylist.Content = T.Picked.Now + $" ({count})";
        acceptPlaylist.IsEnabled = count != 0;
        addCurrentFolder.IsEnabled = FolderOnScreen != null;
    }

    void AcceptPlaylistSelection(Tile? tile = null) => AddToTarget(PlaylistSelection(tile));

    void AddToTarget(PlaylistBatch batch) {
        if (batch.Empty) { Warn(T.NoFiles.Now, T.PickHint.Now); return; }
        if (playlistTarget?.Append(batch) == true) Close();
    }
}
