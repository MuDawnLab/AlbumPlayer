using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using Page = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

internal static class AlbumRecordsCheck {
    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "album-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(root, "scan"), album = Path.Combine(media, "모음");
        string first = Path.Combine(album, "여름 휴가"), second = Path.Combine(album, "겨울"), old = Path.Combine(root, "old");
        string source = Path.Combine(first, "산책-01.jpg");
        const string fixture = "black-and-white-portrait-mens-fashion.jpg";
        catalog.ScanRootsForChecks = () => [media];
        catalog.FindOldApp = () => [old];
        FolderWindow? window = null;
        try {
            await Task.Run(() => {
                string records = Path.Combine(old, "Folders", "folder-1");
                Directory.CreateDirectory(first);
                Directory.CreateDirectory(second);
                Directory.CreateDirectory(records);
                File.Copy(TestMedia.RealFile(fixture)!, source);
                File.Copy(TestMedia.RealFile("정장.jpg")!, Path.Combine(second, "산책_02.jpg"));
                File.Copy(source, Path.Combine(media, "폴더 밖.jpg"));
                File.WriteAllText(Path.Combine(records, "album.txt"), "여름");
                File.WriteAllText(Path.Combine(records, "source.txt"), first);
                File.WriteAllText(Path.Combine(records, "tags.xml"), "<tags><file name='산책-01.jpg'><tag>가족</tag></file></tags>");
                foreach (string kind in new[] { "a", "bad" }) {
                    string row = Path.Combine(records, "p-" + kind);
                    Directory.CreateDirectory(row);
                    File.WriteAllText(Path.Combine(row, "photo.xml"), $"<photo name='산책-01.jpg' x='0' y='0' w='1' h='1' thumb='grid-{kind}.jpg'/>");
                    if (kind == "a") File.Copy(source, Path.Combine(row, "grid-a.jpg"));
                    else File.WriteAllText(Path.Combine(row, "grid-bad.jpg"), "damaged");
                }
            });
            AppState.Arrive(new Startup.Result(room.Paths, room.Library, room.Cache, DbOpenState.Ready, AppState.Settings, 0) { Catalog = catalog });
            await catalog.AfterFirstScreen();
            Check(catalog.OldAppThere && !catalog.OldAppRan && catalog.Model.Shelf.IsEmpty && !catalog.UncoveredUsesComputer,
                "empty library, optional import, uncovered limited to added folders");
            window = new FolderWindow(catalog, Page.Everything);
            Place(window, 960, 663);
            window.Show();
            await Settle(window);
            await Snap(window, "albums-01-empty");
            var added = await catalog.AddFolder(album);
            await MadeUp.Until(() => catalog.Listings.Find(second) != null && catalog.Listings.Find(first) != null, 8000);
            window.View.Go(Page.Folder(album));
            await Settle(window, 400);
            Check(added != null && window.View.Subfolders.Count == 2, "a folder with only subfolders can be opened");
            window.Tree.ToggleForChecks(window.Tree.Rows.First(r => r.DriveHeading && r.Unfolded));
            await Settle(window);
            Check(window.View.Place == Page.Folder(album), "folding the tree leaves the current folder in view");
            await Snap(window, "albums-02-folded");
            var result = await catalog.BringOldApp();
            Check(result is { Covers: 1, Tags: 1 } && result.Left.Count > 0 && catalog.Model.Tags.CountOf("가족") == 1,
                $"one thumbnail and tag, damaged picture left out ({result?.Covers}, {result?.Tags}, {result?.Left.Count})");
            Check(await catalog.BringOldApp() is { Covers: 0, Tags: 0 } && (await room.Library.LoadCovers()).Count == 1,
                "repeating the import adds nothing");
            await catalog.RemoveFolder(added!.Id);
            await catalog.AddFolder(album);
            await MadeUp.Until(() => catalog.Listings.Find(second) != null, 8000);
            var together = Page.Together([first, second], true);
            Check(TogetherSets.Save("나들이", together, catalog.Model) == "나들이" &&
                TogetherSets.Open(TogetherSets.All.Single(), catalog).Place == together, "the chosen folders reopen together including their descendants");
            window.View.Go(together);
            await Settle(window, 500);
            Check(window.View.Result.Tiles.Count == 2, "both photos after removing and adding the folder");
            await Snap(window, "albums-03-together");
            window.View.SetQuery(window.View.Query with { Scope = SearchScope.WholePc });
            window.SearchForChecks("산책");
            await MadeUp.Until(() => !window.View.Busy && window.View.WholePcFallback, 5000);
            await Settle(window, 400);
            Check(window.View.WholePcFallback && window.View.Result.Tiles.Count == 2, "name search falls back to remembered folders");
            Check(window.SearchScopeButton.Content?.ToString()?.Contains(FolderTexts.SearchRemembered.Now) == true, "actual search scope visible beside the search box");
            await Snap(window, "albums-04-search");
            window.SearchForChecks("#가족");
            await MadeUp.Until(() => !window.View.Busy && window.View.Result.Tiles.Count == 1, 5000);
            Check(window.View.Result.Tiles.Single().Name == "산책-01.jpg", "tag search finds the imported photo");
            window.SearchForChecks("");
            await Settle(window, 300);
            AppState.Change(AppSettings.UncoveredRange, AppSettings.UncoveredComputer);
            catalog.ScanComputer();
            await MadeUp.Until(() => catalog.Computer.HasList && !catalog.Computer.Running, 8000);
            Check(!catalog.Computer.FromEverything && catalog.ComputerListings().Any(l => l.Path == media),
                "uncovered scan walks only the supplied root and finds the photo outside the added folders");
            Check(await Task.Run(() => File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(TestMedia.RealFile(fixture)!))), "original unchanged");
            BackupRestoreWindow.Open(window);
            var backup = BackupRestoreWindow.OpenForChecks!;
            Place(backup, 640, 620);
            await Settle(backup, 500);
            await Snap(backup, "albums-05-backup");
            backup.Close();
            await Task.Run(() => { ViewerSetup.PutFonts(room.Paths); MpvLibrary.EnsureLoaded(); });
            var viewer = ViewerWindows.Open(catalog, [new ViewerItem(source, Path.GetFileName(source), FileKinds.Of(source))], 0, null)!;
            try {
                await MadeUp.Until(() => viewer.Status.Showing, 8000);
                var list = new SavedPlaylist("나들이", 2.5m, [source, Path.Combine(second, "산책_02.jpg")]);
                Check(await room.Library.SavePlaylist(list, mounted: catalog.PlaybackVolumes), "save the playlist with drive identities");
                var editor = viewer.OpenPlaylists();
                try {
                    await Settle(editor, 400);
                    var missing = (await room.Library.Playlists(VolumeTable.Empty)).Single();
                    editor.LoadList(missing);
                    editor.Play();
                    await Settle(editor);
                    Check(missing.Offline && editor.IsVisible && viewer.Status.Showing, "disconnected playlist cannot start on a different drive");
                    await Snap(editor, "albums-07-offline");
                } finally { editor.Close(); }
            } finally { viewer.Close(); }
        } finally {
            BackupRestoreWindow.OpenForChecks?.Close();
            window?.Close();
            await NightCheck.Close(room);
            await Task.Run(() => MadeUp.Remove(root));
        }
    }
}
