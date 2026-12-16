using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.UiTests;

/// <summary>
/// Step 5's screens without a screen: the small windows that ask (rename, copy or move, the same-name question,
/// yes or no) and the file queue window, laid out at every text size in both languages; and the folder window's
/// file work (keys, menu lines, dragging, the Recycle Bin, moving and putting back) on made-up files, with a
/// clipboard of the tests' own so the person's is never touched.
/// </summary>
[Collection("headless")]
public class FileWorkUiTests(HeadlessFixture app) {
    static bool Pump(Func<bool> done, int ms = 8000) => CoverUiTests.Pump(done, ms);

    static FolderWindow Open(MadeUpWorld world, Place place) {
        CoverUiTests.Use(100, true, world);
        var window = new FolderWindow(world.Catalog, place);
        world.Windows.Add(window);
        window.Closed += (_, _) => world.Windows.Remove(window);
        FolderWindows.Track(window);
        window.Show();
        window.Width = 1138;
        window.Height = 663;
        Pump(() => !window.View.Busy && window.View.State != PageState.Loading);
        return window;
    }

    [Fact]
    public async Task The_windows_that_ask_show_every_word_and_button_whole() {
        var world = await MadeUpWorld.Make();
        try {
            var problems = app.Run(() => {
                var found = new List<string>();
                string longName = "2024 여름 휴가 제주도에서 찍은 아주 긴 이름의 영상 파일 final (2) really-final.mp4";
                foreach (int percent in CoverUiTests.Percents)
                    foreach (bool korean in new[] { true, false }) {
                        CoverUiTests.Use(percent, korean, world);
                        var owner = new Window { Width = 900, Height = 700 };
                        owner.Show();
                        world.Windows.Add(owner);
                        var windows = new (string Name, Func<AskingWindow> Make)[] {
                            ("yes or no", () => new AskWindow(WorkTexts.RecycleOriginal, WorkTexts.RecycleAsk.Format(1234), WorkTexts.RecycleAskBody.Now, WorkTexts.RecycleYes.Now)),
                            ("link anyway", () => new AskWindow(WorkTexts.FindOriginal, WorkTexts.LinkAnyway.Format(longName), null, WorkTexts.LinkYes.Now)),
                            ("rename a file", () => new RenameWindow(longName, false)),
                            ("rename a folder", () => new RenameWindow("강아지 사진", true)),
                            ("how long it moves", () => new ClipLengthWindow(5, 1)),
                            ("how long many move", () => new ClipLengthWindow(10, 1234)),
                            ("copy or move", () => new CopyOrMoveWindow(12345, "아주 긴 이름을 가진 폴더 for the summer trip 2024")),
                            ("close while working", () => new CloseWorkWindow(MakeTexts.RunningNow.Format("움짤 12개, 파일 1,234개 옮기기와 AI 작업 3개"))),
                            ("same name, moving", () => new SameNameWindow(null, new SameNameInfo(@"Q:\made up\from\" + longName, @"Q:\made up\a very long folder name\to\" + longName, "to", 2, 5, false))),
                            ("same name, copying, last", () => new SameNameWindow(null, new SameNameInfo(@"Q:\a\x.jpg", @"Q:\b\x.jpg", "b", 1, 1, true))),
                        };
                        foreach (var (name, make) in windows) {
                            var window = make();
                            window.Show(owner);
                            Dispatcher.UIThread.RunJobs();
                            string where = $"{name} text {percent}% {(korean ? "ko" : "en")}";
                            CoverUiTests.NothingCut(window, window.ClientSize, where, found);
                            foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))) {
                                if (text.Bounds.Height + 0.5 < text.TextLayout.Height) found.Add(where + $": text cut in height: \"{text.Text}\"");
                                var a = text.TranslatePoint(new Point(text.Bounds.Width, 0), window) ?? default;
                                if (a.X > window.ClientSize.Width + 0.5) found.Add(where + $": text reaches out of the window: \"{text.Text}\"");
                            }
                            // As tall as what it says, and never taller than the screen the person has (663 at 225%).
                            if (percent <= 100 && window.ClientSize.Height > 663) found.Add(where + $": the window is {window.ClientSize.Height:F0} tall");
                            if (window is RenameWindow rename) {
                                // A name that can't be used says why, under the box, and the window stays whole.
                                rename.BoxForChecks.Text = "a/b";
                                var ok = rename.ActionsForChecks.Children.OfType<Button>().Last();
                                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                Dispatcher.UIThread.RunJobs();
                                if (rename.NewName != null || !rename.IsVisible) found.Add(where + ": a name with / was taken");
                                CoverUiTests.NothingCut(window, window.ClientSize, where + " (bad name)", found);
                                rename.BoxForChecks.Text = "새 이름";
                                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                Dispatcher.UIThread.RunJobs();
                                if (rename.NewName == null || rename.IsVisible) found.Add(where + ": a good name was not taken");
                            }
                            if (window.IsVisible) window.Close();
                            Dispatcher.UIThread.RunJobs();
                        }
                        owner.Close();
                        world.Windows.Remove(owner);
                        Dispatcher.UIThread.RunJobs();
                    }
                return found;
            });
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_file_queue_window_shows_batches_in_every_state_whole() {
        var world = await MadeUpWorld.Make();
        string files = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", Guid.NewGuid().ToString("N") + "-queue");
        Directory.CreateDirectory(files);
        var library = new LibraryStore(Path.Combine(files, "q.sqlite"));
        Assert.Equal(DbOpenState.Ready, await library.Opened);
        using var release = new ManualResetEventSlim(false);
        int holding = 0;
        var host = new StandaloneHost(library, Path.Combine(files, "data"));
        await host.Use([(await Task.Run(() => Volumes.Read(VolumeTable.LetterOf(files)!)))!]);
        var engine = new TransferEngine(library, host, new EditGuard(), null, new FileWorkOptions {
            AlwaysCopyAcross = true,
            Checkpoint = (point, _) => { if (point == "copying" && Volatile.Read(ref holding) == 1) release.Wait(60000); },
        });
        try {
            string Make(string folder, string name, int bytes) {
                Directory.CreateDirectory(Path.Combine(files, folder));
                string path = Path.Combine(files, folder, name);
                File.WriteAllBytes(path, new byte[bytes]);
                return path;
            }
            string to = Path.Combine(files, "아주 긴 이름을 가진 보낼 폴더 2024 summer");
            Directory.CreateDirectory(to);
            async Task<Batch> Send(bool copy, params string[] paths) {
                var result = await engine.Enqueue(new TransferRequest {
                    Items = paths.Select(p => new TransferItem { From = p, TargetFolder = to }).ToList(), Copy = copy,
                    Title = Path.GetDirectoryName(paths[0]) + "  →  " + to,
                });
                return result.Batch!;
            }
            async Task Idle() { for (int i = 0; i < 2000 && engine.Busy; i++) await Task.Delay(5); }
            // Opened while nothing is in the queue: once batches come, their cards come after the parts on top.
            QueueWindow? early = null;
            app.Run(() => {
                CoverUiTests.Use(100, true, world);
                early = new QueueWindow(world.Catalog, engine);
                world.Windows.Add(early);
                early.Show();
            });
            // Done; done with a file that could not go (a same-name file nobody was asked about).
            await Send(false, Make("a", "강아지 001.jpg", 4000), Make("a", "강아지 002.jpg", 5000));
            Make(Path.GetFileName(to), "고양이.jpg", 10);
            await Send(true, Make("b", "고양이.jpg", 3000), Make("b", "a very long file name that goes on and on and on for the queue window to cut in its middle.mp4", 6000));
            await Idle();
            app.Run(() => {
                early!.RefreshForChecks();
                Assert.Equal("attention,making,card,card", early.ListOrderForChecks);
                early.Close();
                world.Windows.Remove(early);
                Dispatcher.UIThread.RunJobs();
            });
            // Being sent (held at its first file), waiting, paused, cancelled.
            Volatile.Write(ref holding, 1);
            var running = await Send(false, Make("c", "산책 001.mp4", 300_000), Make("c", "산책 002.mp4", 200_000), Make("c", "산책 003.mp4", 100_000));
            for (int i = 0; i < 2000 && running.State != BatchState.Running; i++) await Task.Delay(5);
            await Send(true, Make("d", "바다.png", 2000));
            var paused = await Send(false, Make("e", "여행.jpg", 2000));
            engine.Pause(paused);
            var cancelled = await Send(false, Make("f", "meme.gif", 2000));
            engine.Cancel(cancelled);
            Assert.Equal(6, engine.Batches.Count);

            var problems = app.Run(() => {
                var found = new List<string>();
                foreach (int percent in CoverUiTests.Percents)
                    foreach (bool korean in new[] { true, false }) {
                        CoverUiTests.Use(percent, korean, world);
                        var window = new QueueWindow(world.Catalog, engine);
                        world.Windows.Add(window);
                        window.Show();
                        foreach (var (w, h) in new[] { (720, 560), (560, 500), (380, 400) }) {
                            window.Width = Math.Max(w, window.MinWidth);
                            window.Height = Math.Max(h, window.MinHeight);
                            window.RefreshForChecks();
                            Dispatcher.UIThread.RunJobs();
                            Assert.Equal(Math.Round(window.Width), Math.Round(window.ClientSize.Width));
                            Assert.Equal(Math.Round(window.Height), Math.Round(window.ClientSize.Height));
                            string where = $"queue window {window.Width:F0}x{window.Height:F0} text {percent}% {(korean ? "ko" : "en")}";
                            CoverUiTests.NothingCut(window, window.ClientSize, where, found);
                            if (window.CardCountForChecks != 6) found.Add(where + $": {window.CardCountForChecks} batches shown");
                            // Every batch has its buttons; the one being sent can be paused and cancelled.
                            if (window.CardActionsForChecks.Any(actions => actions.Children.Count == 0)) found.Add(where + ": a batch has no buttons");
                            var summary = window.SummaryForChecks;
                            if (string.IsNullOrEmpty(summary.Text)) found.Add(where + ": nothing said at the top");
                        }
                        window.Close();
                        world.Windows.Remove(window);
                        Dispatcher.UIThread.RunJobs();
                    }
                return found;
            });
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));

            // Opened while batches are there, and then the list of batches changes: each batch has one card, after the
            // parts on top.
            app.Run(() => {
                CoverUiTests.Use(100, true, world);
                var window = new QueueWindow(world.Catalog, engine);
                world.Windows.Add(window);
                window.Show();
                Assert.Equal("attention,making," + string.Join(",", Enumerable.Repeat("card", 6)), window.ListOrderForChecks);
                engine.Remove(engine.Batches.First(b => !b.Active));
                window.RefreshForChecks();
                Assert.Equal("attention,making," + string.Join(",", Enumerable.Repeat("card", 5)), window.ListOrderForChecks);
                Assert.Equal(5, window.CardCountForChecks);
                window.Close();
                world.Windows.Remove(window);
                Dispatcher.UIThread.RunJobs();
            });
        } finally {
            Volatile.Write(ref holding, 0);
            release.Set();
            await engine.Shutdown();
            library.Close();
            await library.Closed;
            await world.Close(app);
            try { Directory.Delete(files, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task Keys_menu_lines_and_dragging_act_on_the_chosen_originals_without_asking_the_disk() {
        var world = await MadeUpWorld.Make();
        var clipboard = new FileClipboard.Pretend();
        FileClipboard.ForChecks = clipboard;
        IReadOnlyList<string>? dragged = null;
        FolderWindow.DragForChecks = paths => dragged = paths;
        try {
            var problems = app.Run(() => {
                var found = new List<string>();
                var window = Open(world, Place.Folder(MadeUpWorld.Dogs));
                Pump(() => window.Tiles.Tiles.Count == 48);
                var tiles = window.Tiles.Tiles;
                window.Tiles.SelectForChecks(0, 2);
                string[] chosen = [tiles[0].Path, tiles[2].Path];

                // Ctrl+C and Ctrl+X: the originals of the chosen tiles go on the clipboard; cut ones are drawn faded.
                if (!window.FileKeyForChecks(Key.C, control: true)) found.Add("Ctrl+C was not taken");
                if (!Pump(() => clipboard.Paths != null)) found.Add("Ctrl+C put nothing on the clipboard");
                else if (!clipboard.Paths!.SequenceEqual(chosen) || clipboard.Cut) found.Add("Ctrl+C put this on the clipboard: " + string.Join(", ", clipboard.Paths!));
                if (FileMarks.IsCut(chosen[0])) found.Add("a copied file is drawn faded");
                window.FileKeyForChecks(Key.X, control: true);
                if (!Pump(() => clipboard.Cut && FileMarks.IsCut(chosen[0]) && FileMarks.IsCut(chosen[1]))) found.Add("Ctrl+X did not cut the chosen files");
                if (FileMarks.IsCut(tiles[1].Path)) found.Add("a file that was not cut is drawn faded");
                if (window.Notices.Showing?.Title != WorkTexts.CutDone.Now) found.Add("no notice after cutting: " + window.Notices.Showing?.Title);
                // Something else on the clipboard ends the faded look.
                clipboard.Sequence++;
                FileMarks.ClipboardMayHaveChanged();
                if (FileMarks.IsCut(chosen[0])) found.Add("still faded after the clipboard changed");

                // Multiple originals use the batch rename window from the same menu entry.
                var two = window.FileEntriesForChecks(tiles[0]).Select(e => e.Label).ToList();
                foreach (var word in new[] { WorkTexts.Cut.Now, WorkTexts.Copy.Now, WorkTexts.Paste.Now, WorkTexts.Rename.Now + "\tF2", WorkTexts.RecycleOriginals.Format(2) })
                    if (!two.Any(l => l.StartsWith(word, StringComparison.Ordinal))) found.Add("the menu for two files lacks: " + word);
                window.Tiles.SelectForChecks(1);
                var one = window.FileEntriesForChecks(tiles[1]).Select(e => e.Label).ToList();
                foreach (var word in new[] { WorkTexts.Rename.Now, WorkTexts.RecycleOriginal.Now })
                    if (!one.Any(l => l.StartsWith(word, StringComparison.Ordinal))) found.Add("the menu for one file lacks: " + word);

                // Dragging a chosen tile takes every chosen tile along; a tile that is not chosen goes alone.
                // (The paths are the ones in memory: the made-up drive has no disk that could be asked.)
                window.Tiles.SelectForChecks(0, 2);
                window.Tiles.DragForChecks(tiles[2]);
                if (dragged == null || !dragged.SequenceEqual(chosen)) found.Add("dragging a chosen tile carried: " + (dragged == null ? "nothing" : string.Join(", ", dragged)));
                dragged = null;
                window.Tiles.DragForChecks(tiles[5]);
                if (dragged == null || dragged.Count != 1 || dragged[0] != tiles[5].Path) found.Add("dragging another tile did not carry that tile alone");

                // Where files may be dropped, and whether they are copied or moved (worked out from the paths alone).
                string[] files = [@"Q:\made up\a\x.jpg", @"Q:\made up\a\y.jpg"];
                if (FolderWindow.CanDropForChecks(files, @"Q:\made up\a")) found.Add("files can be dropped on their own folder");
                if (!FolderWindow.CanDropForChecks(files, @"Q:\made up\b")) found.Add("files can't be dropped on another folder");
                if (FolderWindow.CanDropForChecks([@"Q:\made up\a"], @"Q:\made up\a\inner")) found.Add("a folder can be dropped into itself");
                if (FolderWindow.CanDropForChecks(files, null)) found.Add("files can be dropped where there is no folder");
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.None, files, @"Q:\other") != false) found.Add("inside one drive files are not moved");
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.None, files, @"R:\other") != null) found.Add("to another drive nobody is asked");
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.Control, files, @"Q:\other") != true) found.Add("Ctrl does not copy");
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.Shift, files, @"R:\other") != false) found.Add("Shift does not move");
                AppState.Change(AppSettings.DropAcross, AppSettings.DropCopy);
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.None, files, @"R:\other") != true) found.Add("the chosen 'copy' is not used between drives");
                if (FolderWindow.CopiesOnDropForChecks(KeyModifiers.None, files, @"\\server\share\x") != true) found.Add("a share does not count as another drive");

                // Delete on a file that can't be sent (the made-up drive has no such file): it leaves the page at
                // once and comes back with the reason.
                window.Tiles.SelectForChecks(3);
                string going = tiles[3].Path;
                window.DeleteForChecks(tiles[3]);
                Dispatcher.UIThread.RunJobs();
                bool left = window.Tiles.Tiles.All(t => t.Path != going) || !world.Catalog.IsGoing(going);
                if (!left) found.Add("the tile did not leave the page at once");
                if (!Pump(() => !world.Catalog.AnyGoing && window.Tiles.Tiles.Any(t => t.Path == going))) found.Add("the tile that could not be sent did not come back");
                if (!Pump(() => window.Notices.Showing?.Title == WorkTexts.NotRecycled.Now)) found.Add("no reason was given: " + window.Notices.Showing?.Title);
                window.Close();
                return found;
            });
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        } finally {
            FileClipboard.ForChecks = null;
            FolderWindow.DragForChecks = null;
            await world.Close(app);
        }
    }

    [Fact]
    public async Task Originals_go_to_the_bin_at_once_files_move_with_their_covers_and_Ctrl_Z_puts_them_back() {
        var world = await MadeUpWorld.Make();
        var clipboard = new FileClipboard.Pretend();
        FileClipboard.ForChecks = clipboard;
        string real = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", Guid.NewGuid().ToString("N") + "-files");
        string from = Path.Combine(real, "from"), to = Path.Combine(real, "to"), bin = Path.Combine(real, "bin");
        foreach (string folder in new[] { from, to, bin }) Directory.CreateDirectory(folder);
        string[] names = ["강아지 1.jpg", "강아지 2.jpg", "산책.mp4", "고양이.png"];
        for (int i = 0; i < names.Length; i++) File.WriteAllBytes(Path.Combine(from, names[i]), new byte[2000 + i * 500]);
        // (The one that gets a cover is a real picture.)
        using (var picture = new SkiaSharp.SKBitmap(96, 64)) {
            picture.Erase(SkiaSharp.SKColors.Teal);
            using var data = picture.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(Path.Combine(from, names[3]), data.ToArray());
        }
        var drive = (await Task.Run(() => Volumes.Read(VolumeTable.LetterOf(real)!)))!;
        var catalog = world.Catalog;
        var made = catalog.ReadFolder;
        catalog.ReadFolder = (path, trusted, stop) => PathText.IsUnder(path, real) ? FolderReader.Read(path, trusted, stop) : made(path, trusted, stop);
        catalog.ReadDrives = answered => { answered(world.Drive); answered(drive); return Task.CompletedTask; };
        catalog.DriveLetters = () => ["Q", drive.Letter];
        catalog.ReadDrive = letter => letter == "Q" ? world.Drive : letter == drive.Letter ? drive : null;
        catalog.SweepPauseMs = 0;
        var recycled = new List<string>();
        catalog.RecycleForChecks = path => { lock (recycled) recycled.Add(path); File.Move(path, Path.Combine(bin, Path.GetFileName(path))); };
        try {
            // (Everything that tells the screen something is begun on the screen thread here: what is sent to it
            // between two visits of this test would be thrown away by the test's own screen.)
            AlbumPlayer.App.Background.CoverOutcome? cover = null;
            app.Run(() => {
                // The corner card that offers to add a folder to GanJik has been shown for both folders already.
                int asked = 0;
                foreach (string folder in new[] { from, to }) catalog.AskHint(folder, _ => asked++);
                Pump(() => asked == 2);
                // One of the files has a cover.
                var saving = catalog.SaveCover(new AlbumPlayer.App.Background.CoverDraft { Path = Path.Combine(from, names[3]) });
                Pump(() => saving.IsCompleted, 20000);
                cover = saving.IsCompletedSuccessfully ? saving.Result : null;
            });
            Assert.True(cover is { Made: true }, "the made-up picture got no cover: " + cover?.Problem);
            var problems = app.Run(() => {
                var found = new List<string>();
                var window = Open(world, Place.Folder(from));
                if (!Pump(() => window.Tiles.Tiles.Count == names.Length)) { found.Add("the folder shows " + window.Tiles.Tiles.Count + " tiles"); return found; }
                var tiles = window.Tiles.Tiles;

                // Delete: the original leaves the page in the same moment, the work runs behind, and the notice says so.
                var first = tiles.First(t => t.Name == names[0]);
                window.Tiles.SelectForChecks(tiles.ToList().IndexOf(first));
                window.DeleteForChecks(null);
                Dispatcher.UIThread.RunJobs();
                if (window.Tiles.Tiles.Any(t => t.Name == names[0])) found.Add("the tile is still on the page right after Delete");
                if (!Pump(() => recycled.Count == 1 && !catalog.AnyGoing)) found.Add("the file was not sent to the bin");
                if (!Pump(() => window.Notices.Showing?.Title == WorkTexts.Recycled.Format(names[0]))) found.Add("no notice after the bin: " + window.Notices.Showing?.Title);
                if (!Pump(() => window.Tiles.Tiles.Count == names.Length - 1)) found.Add("after the bin the page shows " + window.Tiles.Tiles.Count);

                // Cut two files (one of them has a cover) and paste them into another folder: they move, and the
                // record of the one with the cover follows it.
                tiles = window.Tiles.Tiles;
                int a = tiles.ToList().FindIndex(t => t.Name == names[1]), b = tiles.ToList().FindIndex(t => t.Name == names[3]);
                window.Tiles.SelectForChecks(a, b);
                window.FileKeyForChecks(Key.X, control: true);
                if (!Pump(() => clipboard.Cut && clipboard.Paths?.Count == 2)) found.Add("the two files were not cut");
                window.Go(Place.Folder(to));
                Pump(() => !window.View.Busy && window.View.Place.Path == to);
                window.FileKeyForChecks(Key.V, control: true);
                if (!Pump(() => File.Exists(Path.Combine(to, names[1])) && File.Exists(Path.Combine(to, names[3])) && !File.Exists(Path.Combine(from, names[1])), 15000))
                    found.Add("the cut files did not arrive in the other folder");
                if (!Pump(() => window.Tiles.Tiles.Count == 2)) found.Add("the other folder shows " + window.Tiles.Tiles.Count + " tiles after pasting");
                if (!Pump(() => clipboard.Paths == null)) found.Add("what was cut is still on the clipboard after pasting");
                if (!Pump(() => window.Notices.Showing?.Title == WorkTexts.Moved.Now)) found.Add("no notice after moving: " + window.Notices.Showing?.Title);
                {
                    if (!Pump(() => catalog.Model.Volumes.TryStore(Path.Combine(to, names[3]), out var place) && catalog.Model.ItemAt(place) != null))
                        found.Add("the cover's record did not follow its file");
                    if (!Pump(() => window.Tiles.Tiles.Any(t => t.Name == names[3] && t.Cover != null))) found.Add("the moved file shows without its cover");
                }

                // Ctrl+Z puts both back where they came from.
                window.FileKeyForChecks(Key.Z, control: true);
                if (!Pump(() => File.Exists(Path.Combine(from, names[1])) && File.Exists(Path.Combine(from, names[3])) && !File.Exists(Path.Combine(to, names[1])), 15000))
                    found.Add("Ctrl+Z did not put the files back");
                if (!Pump(() => window.Notices.Showing?.Title == WorkTexts.PutBack.Now)) found.Add("no notice after putting back: " + window.Notices.Showing?.Title);
                if (!Pump(() => window.Tiles.Tiles.Count == 0)) found.Add("the folder they left again still shows " + window.Tiles.Tiles.Count);
                // Nothing left to undo: said, not silently ignored.
                window.FileKeyForChecks(Key.Z, control: true);
                if (!Pump(() => window.Notices.Showing?.Title == WorkTexts.NothingToUndo.Now)) found.Add("a second Ctrl+Z said: " + window.Notices.Showing?.Title);
                window.Close();
                return found;
            });
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        } finally {
            FileClipboard.ForChecks = null;
            await world.Close(app);
            try { Directory.Delete(real, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
