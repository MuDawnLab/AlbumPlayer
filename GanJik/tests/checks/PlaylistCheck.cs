using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using static AlbumPlayer.Checks.Harness;
using Page = AlbumPlayer.Core.Place;
using T = AlbumPlayer.Core.SlideTexts;

namespace AlbumPlayer.Checks;

internal static class PlaylistCheck {
    static void Click(Window window, LocalText label) {
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString()?.StartsWith(label.Now) == true);
        if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled) throw new InvalidOperationException(label.Now);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static string[] Rows(PlaylistWindow window) => window.GetVisualDescendants().OfType<ListBox>().Single().Items.Cast<string>().ToArray();

    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        string media = room.Media, a = Path.Combine(media, "가을"), b = Path.Combine(media, "겨울"), nested = Path.Combine(b, "저녁");
        string[] paths = [Path.Combine(a, "01.jpg"), Path.Combine(b, "02.jpg"), Path.Combine(media, "03.jpg"),
            Path.Combine(media, "04.mp4"), Path.Combine(nested, "05.jpg")];
        FolderWindow? album = null;
        try {
            await Task.Run(() => {
                Directory.CreateDirectory(a);
                Directory.CreateDirectory(nested);
                string source = Environment.GetEnvironmentVariable("ALBUM_SLIDE_CHECK")!;
                var photo = source == null ? TestMedia.Photo("playlist.jpg", 900, 600, 1) : Path.Combine(source, "1.jpg");
                var second = source == null ? photo : Path.Combine(source, "3.jpg");
                var video = source == null ? TestMedia.Videos()[0] : Path.Combine(source, "2.mp4");
                for (int i = 0; i < paths.Length; ++i) File.Copy(i == 3 ? video : i == 1 ? second : photo, paths[i]);
                File.WriteAllText(Path.Combine(b, "notes.txt"), "skip");
            });
            var hashes = await Task.Run(() => paths.Select(EditCheck.Hash).ToArray());
            var batch = await Task.Run(() => new PlaylistBatch([paths[1]], [a, b, nested], true).Read(default));
            Check(batch.Files.SequenceEqual(new[] { paths[0], paths[1], paths[4] }), "overlapping folders and files appear once in natural order");
            var prior = new SavedPlaylist("원래 목록", 2.5m, [paths[4]]);
            Check(await room.Library.SavePlaylist(prior), "seed saved list");
            FolderWindow.ExplorerMenuForChecks = (_, _) => Task.FromResult<IReadOnlyList<MenuEntry>>([]);
            album = new FolderWindow(room.Catalog, Page.Folder(media));
            FolderWindows.Track(album);
            Place(album, 960, 640);
            album.Show();
            await MadeUp.Until(() => album.Tiles.Tiles.Count == 2 && album.Pane.Count == 2);
            await Settle(album);
            void Press(Control control, Point point, bool right = false) {
                var at = control.TranslatePoint(point, album)!.Value;
                var pointer = new Pointer(1, PointerType.Mouse, true);
                var state = new PointerPointProperties(right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton,
                    right ? PointerUpdateKind.RightButtonPressed : PointerUpdateKind.LeftButtonPressed);
                var modifier = right ? KeyModifiers.None : KeyModifiers.Control;
                control.RaiseEvent(new PointerPressedEventArgs(control, pointer, album, at, 1, state, modifier, 1));
                control.RaiseEvent(new PointerReleasedEventArgs(control, pointer, album, at, 2, new PointerPointProperties(), modifier, right ? MouseButton.Right : MouseButton.Left));
            }
            Point Folder(string path) {
                var pane = album.Pane;
                for (int y = 10; y < pane.Bounds.Height; y += 8)
                    for (int x = 12; x < pane.Bounds.Width; x += 12)
                        if (pane.FolderAtPoint(new Point(x, y)) == path) return new Point(x, y);
                throw new Exception("Missing folder " + path);
            }
            Point FileAt(int i) {
                var box = album.Tiles.Layout.BoxOf(i);
                return new Point(box.X + box.Width / 2, box.Y + 16);
            }
            Press(album.Pane, Folder(a));
            Press(album.Tiles, FileAt(0));
            Press(album.Pane, Folder(b));
            Press(album.Tiles, FileAt(1));
            bool Both() => album.Tiles.SelectedCount == 2 && album.Pane.Chosen.Count == 2;
            Check(Both(), "Ctrl selects two folders and two media files in either order");
            var offset = album.Tiles.Offset;
            var expected = album.Pane.Chosen.Select(f => f == a ? paths[0] : paths[1]).Concat(album.Tiles.Selected.Select(t => t.Path)).ToArray();
            await Settle(album);
            await Snap(album, "playlist-album");
            async Task Menu(bool create) {
                if (create) Press(album.Pane, Folder(a), true);
                else Press(album.Tiles, FileAt(1), true);
                var menu = MenuFrame.LastForChecks!;
                Check(Both() && album.Tiles.Offset == offset && menu.IsOpen, "right-click retains mixed selection and scroll position");
                var top = TopLevel.GetTopLevel(menu)!;
                await Settle(top);
                await Snap(top, create ? "playlist-folder-menu" : "playlist-file-menu");
                var item = menu.Items.OfType<MenuItem>().Single(m => m.Header?.ToString() == (create ? T.Create.Now : T.Append.Now));
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Close();
            }
            await Menu(true);
            var fresh = PlaylistWindow.Editors.Single();
            await MadeUp.Until(() => !fresh.Busy);
            Place(fresh, 475, 500);
            await Settle(fresh);
            Check(Rows(fresh).SequenceEqual(expected) && ViewerWindows.Open_.Count == 0, "new list contains only the selection without opening a viewer");
            await Snap(fresh, "playlist-new");
            await Menu(false);
            await MadeUp.Until(() => AppWindow.Up.OfType<PlaylistWindow.Destination>().Any());
            var choice = AppWindow.Up.OfType<PlaylistWindow.Destination>().Single();
            await Settle(choice);
            await Snap(choice, "playlist-destination");
            choice.GetVisualDescendants().OfType<Button>().Single(button => button.Content is TextBlock text && text.Text!.StartsWith(prior.Name))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var appended = PlaylistWindow.Editors.Last();
            await MadeUp.Until(() => !appended.Busy);
            await Settle(appended);
            Check(Rows(appended).SequenceEqual(prior.Files.Concat(expected)) && Rows(fresh).SequenceEqual(expected), "append preserves the other draft");
            Check((await room.Library.Playlists()).Single().Files.SequenceEqual(prior.Files), "no implicit overwrite");
            Click(appended, T.Add);
            var picker = FolderWindows.Open_.Last();
            await Settle(picker);
            Check(picker != album && picker.View.Place == album.View.Place && Both(), "photo button opens a separate album at the same place");
            Click(picker, WorkTexts.Cancel);
            Check(Rows(appended).Length == 5, "cancel does not change the draft");
            Click(appended, T.Folder);
            picker = FolderWindows.Open_.Last();
            Place(picker, 960, 640);
            await MadeUp.Until(() => picker.Pane.Count == 2);
            await Settle(picker);
            picker.Pane.ChooseForChecks(b);
            picker.Tiles.SelectOnly([0]);
            picker.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content?.ToString() == T.Recursive.Now).IsChecked = true;
            await Settle(picker);
            await Snap(picker, "playlist-picker");
            Click(picker, T.Picked);
            await MadeUp.Until(() => !appended.Busy);
            Check(Rows(appended).Length == 8 && Rows(appended)[6] == paths[4] && Both(), "picker adds nested photos and keeps the source selection");
            fresh.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == T.Name.Now).Text = "나들이";
            Click(fresh, T.Save);
            await MadeUp.Until(() => !fresh.Busy);
            var stored = await room.Library.Playlists(room.Catalog.PlaybackVolumes);
            Check(stored.Count == 2 && stored.Single(l => l.Name == "나들이").Files.SequenceEqual(expected), "explicit save preserves original list");
            Click(fresh, T.Play);
            Check(await MadeUp.Until(() => ViewerWindows.Open_.Any(w => w.Status.Showing && w.Status.Item?.Path == expected[0])), "starting from album opens the viewer on the first item");
            var viewer = ViewerWindows.Open_.Single();
            var show = viewer.OpenSlideshow();
            await Settle(show);
            await Snap(show, "playlist-slideshow");
            Click(show, T.Stop);
            Check(await Task.Run(() => paths.Select(EditCheck.Hash).SequenceEqual(hashes)), "all original media unchanged");
        } finally {
            FolderWindow.ExplorerMenuForChecks = null;
            MenuFrame.LastForChecks?.Close();
            foreach (var window in AppWindow.Up.OfType<PlaylistWindow.Destination>().ToArray()) window.Close();
            foreach (var editor in PlaylistWindow.Editors.ToArray()) { editor.LoadList(null); editor.Close(); }
            foreach (var viewer in ViewerWindows.Open_.ToArray()) viewer.Close();
            album?.Close();
            await NightCheck.Close(room);
        }
    }
}
