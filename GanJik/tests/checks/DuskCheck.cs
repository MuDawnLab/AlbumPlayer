using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Visual regression checks for UI layout and theme fixes: real hidden windows,
/// sees, made-up files in a folder of their own, pictures in out.
/// </summary>
public static partial class DuskCheck {
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    static PixelRect OnScreen(TopLevel top) {
        var at = top.PointToScreen(default);
        return new PixelRect(at.X, at.Y, (int)Math.Ceiling(top.ClientSize.Width * top.RenderScaling), (int)Math.Ceiling(top.ClientSize.Height * top.RenderScaling));
    }

    /// <summary>Several windows in one picture, each where it stands on the screen (a menu over its window, words beside the menu).</summary>
    static async Task Together(string name, params TopLevel?[] tops) {
        var parts = new List<(WindowPicture Picture, PixelRect Place)>();
        foreach (var top in tops) {
            if (top == null || WindowTools.Capture(Handle(top)) is not { } picture) continue;
            var client = OnScreen(top);
            parts.Add((picture, new PixelRect(client.X - picture.ClientLeft, client.Y - picture.ClientTop, picture.Width, picture.Height)));
        }
        if (parts.Count == 0) return;
        int left = parts.Min(p => p.Place.X), top_ = parts.Min(p => p.Place.Y), right = parts.Max(p => p.Place.Right), bottom = parts.Max(p => p.Place.Bottom);
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => {
            Directory.CreateDirectory(OutFolder);
            using var whole = new SKBitmap(new SKImageInfo(right - left, bottom - top_, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(whole)) {
                canvas.Clear(new SKColor(0xFF, 0xD0, 0xE8));   // (where no window is)
                foreach (var (picture, place) in parts) {
                    using var one = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                    System.Runtime.InteropServices.Marshal.Copy(picture.Bgra, 0, one.GetPixels(), picture.Bgra.Length);
                    canvas.DrawBitmap(one, place.X - left, place.Y - top_);
                }
            }
            using var image = SKImage.FromBitmap(whole);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
    }

    // ---------------------------------------------------------------- what a menu line does, beside the menu

    public static async Task About() {
        Say("== what a thumbnail's menu lines do, said beside the menu (102) ==");
        var made = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (made == null) { Fail("no test video"); return; }
        foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
            if (await NightCheck.Open(AlbumPlayer.Core.Place.Covered, language) is not { } room) return;
            var catalog = room.Catalog;
            try {
                string video = Path.Combine(room.Media, "영상.mp4");
                await Task.Run(() => File.Copy(made, video));
                var peek = await Task.Run(() => ScenePeek.Open(video, room.Ffprobe));
                if (peek == null) { Fail("the video could not be read"); return; }
                foreach (double scene in new[] { 2000.0, 9000.0 }) {
                    var frame = await CoverChecks.Scene(peek, scene);
                    await catalog.SaveCover(new CoverDraft { Path = video, SceneMs = scene, Frame = frame, DurationMs = 20000, Crop = new CropFraction(0.2, 0.1, 0.45, 0.8) });
                }
                peek.Dispose();
                await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
                foreach (var (width, height) in new[] { (1280, 672), (1138, 663) }) {
                    string tag = $"102-{language}-{width}";
                    // The column of thumbnails at the right of the large view.
                    var view = ViewerWindows.Open(catalog, [new ViewerItem(video, "영상.mp4", MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
                    Place(view, width, height);
                    await Until(() => view.Status is { Showing: true } && view.StripForChecks.IsVisible && view.StripForChecks.CountForChecks >= 2, 15000);
                    await Settle(view, 300);
                    new Hand(view).MoveNow(view.StripForChecks, new Point(view.StripForChecks.Bounds.Width / 2, 60));
                    view.StripForChecks.MenuForChecks(0);
                    await Settle(view, 300);
                    await Lines(view, tag + "-view");
                    view.Close();
                    await Until(() => !ViewerWindows.Open_.Contains(view), 5000);
                    // A tile of the album, in the middle of the window.
                    var folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Covered);
                    Place(folder, width, height);
                    folder.Show();
                    await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Count >= 2, 20000);
                    await Settle(folder, 300);
                    new Hand(folder).MoveNow(folder.Tiles, new Point(folder.Tiles.Bounds.Width * 0.45, folder.Tiles.Bounds.Height * 0.3));
                    folder.Tiles.SelectForChecks(0);
                    folder.MenuForChecks(folder.Tiles.Tiles[0]);
                    await Settle(folder, 300);
                    await Lines(folder, tag + "-album");
                    // Two chosen: the lines for several.
                    folder.Tiles.SelectForChecks(0, 1);
                    folder.MenuForChecks(folder.Tiles.Tiles[0]);
                    await Settle(folder, 300);
                    await Lines(folder, tag + "-album-two", onlyFirst: true);
                    folder.Close();
                }
            } finally { await NightCheck.Close(room); }
        }
    }

    // Every line of the menu that is up, with the mouse and then with the arrow keys: the words of a line that has words
    // are beside the menu, cover nothing of it and are whole on the screen; the menu stays as it is.
    static async Task Lines(Window window, string tag, bool onlyFirst = false) {
        if (MenuFrame.LastForChecks is not { IsOpen: true } menu || TopLevel.GetTopLevel(menu) is not { } root) { Fail(tag + ": no menu is up"); return; }
        // (File Explorer's lines come late and make the menu taller: that is not what is looked at here.)
        await Until(() => MenuFrame.FillingForChecks == 0 && menu.Items.OfType<MenuItem>().All(item => item.Header as string != FolderTexts.MoreLoading.Now), 6000);
        await Settle(root, 200);
        var hand = new Hand(root);
        var before = OnScreen(root);
        var area = (root.Screens?.ScreenFromPoint(before.Center) ?? root.Screens!.Primary!).WorkingArea;
        var lines = menu.Items.OfType<MenuItem>().ToList();
        int said = 0, wrong = 0, shots = 0, byMouse = 0;
        var took = new List<double>();
        var heard = new List<string>();
        foreach (var line in lines) {
            // The mouse comes onto the line: its words are up before the mouse message returns. (Windows then says at once
            // that the real pointer is elsewhere, and they go again: so the line is chosen as the keys choose it, to look.)
            var clock = System.Diagnostics.Stopwatch.StartNew();
            hand.MoveNow(line, new Point(line.Bounds.Width / 2, line.Bounds.Height / 2));
            double ms = clock.Elapsed.TotalMilliseconds;
            bool atOnce = MenuFrame.AboutForChecks is { } first && ReferenceEquals(first.Line, line);
            await Until(() => menu.SelectedItem == null, line.HasSubMenu ? 250 : 600);
            await Task.Delay(40);
            menu.SelectedItem = line;
            if (MenuFrame.AboutForChecks is not { } about || !ReferenceEquals(about.Line, line)) continue;
            said++;
            if (atOnce) { byMouse++; took.Add(ms); } else Say($"      {tag}: the words of '{line.Header}' were not up when the mouse came onto it");
            if (line.HasSubMenu) {
                // Its own lines open (as they do under the mouse after a moment, or with the right arrow).
                await Frames(root, 2);
                if (shots < 99 && !onlyFirst) await Together($"{tag}-{said}-before", window, root, TopLevel.GetTopLevel(about.Words));
                line.Open();
                await Task.Delay(300);
            } else await Task.Delay(60);
            await Frames(root, 2);
            if (MenuFrame.AboutForChecks is not { } now || TopLevel.GetTopLevel(now.Words) is not { } words) { wrong++; Say($"      {tag}: the words of '{line.Header}' went away"); continue; }
            var place = OnScreen(words);
            var theirs = line.HasSubMenu ? line.Items.OfType<Control>().Select(TopLevel.GetTopLevel).FirstOrDefault(t => t != null && !ReferenceEquals(t, root)) : null;
            bool clear = !place.Intersects(OnScreen(root)) && (theirs == null || !place.Intersects(OnScreen(theirs)));
            bool whole = place.X >= area.X && place.Y >= area.Y && place.Right <= area.Right && place.Bottom <= area.Bottom;
            bool still = OnScreen(root) == before;
            int lineTop = line.PointToScreen(default).Y;
            bool level = line.HasSubMenu && theirs != null ? true : Math.Abs(place.Y - lineTop) <= 2 || place.Bottom >= area.Bottom - 2;
            if (!clear || !whole || !still || !level) { wrong++; Say($"      {tag}: '{now.Words.Content}' at {place} (line top {lineTop}, menu {OnScreen(root)}, screen {area}): clear of the menu {clear}, whole on the screen {whole}, the menu as it was {still}, level with its line {level}"); }
            heard.Add((now.Words.Content as string ?? "").Replace("\u2060", ""));
            if (shots < (onlyFirst ? 1 : 99) && (said == 1 || line.HasSubMenu || ReferenceEquals(line, lines[^1]) || said == 4)) { shots++; await Together($"{tag}-{said}", window, root, words, theirs); }
        }
        Say($"      {tag}: {lines.Count} lines, {said} with words ({byMouse} of them up at once under the mouse); the mouse coming onto such a line took {(took.Count > 0 ? took.Max() : 0):F1} ms at most, {(took.Count > 1 ? took.Skip(1).Average() : 0):F1} on average after the first");
        foreach (string words in heard.Distinct()) Say("        · " + words);
        Check(said > 0 && wrong == 0 && byMouse == said, $"{tag}: the words of each of {said} lines stand beside the menu level with their line, clear of it and of the line's own lines, whole on the screen, and the menu stays as it is");
        if (onlyFirst) { menu.Close(); await Settle(window, 150); return; }
        // A line without words: nothing is said.
        var plain = lines.FirstOrDefault(l => l.Header is string text && (text == FolderTexts.Open.Now || text == FolderTexts.Details.Now));
        if (plain != null) {
            hand.MoveNow(plain, new Point(plain.Bounds.Width / 2, plain.Bounds.Height / 2));
            await Frames(root, 2);
            Check(MenuFrame.AboutForChecks == null, $"{tag}: on a line without words ('{plain.Header}') nothing is said");
        }
        // The arrow keys: the words follow the chosen line.
        hand.MoveNow(root, new Point(-40, -40));
        menu.SelectedIndex = -1;
        int followed = 0, steps = 0;
        for (int i = 0; i < lines.Count + 2; i++) {
            var source = menu.SelectedItem as Control ?? menu;
            source.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down, Source = source });
            await Frames(root, 1);
            if (menu.SelectedItem is not MenuItem chosen) continue;
            steps++;
            bool has = lines.Contains(chosen) && MenuFrame.AboutForChecks is { } a && ReferenceEquals(a.Line, chosen);
            if (has) followed++;
            else if (MenuFrame.AboutForChecks != null) { Say($"      {tag}: the arrow keys are on '{chosen.Header}' and the words of another line are up"); followed = -999; }
        }
        Check(followed >= said, $"{tag}: with the arrow keys the words follow the chosen line ({followed} times in {steps} steps, {said} lines have words)");
        menu.Close();
        await Settle(window, 200);
        Check(MenuFrame.AboutForChecks == null, $"{tag}: the menu closed, the words are gone");
    }

    // ---------------------------------------------------------------- choosing a folder for a window that is gone

    public static async Task PickerClosed() {
        Say("== choosing a folder: the window that asked was closed, or what is done with the folder fails (101) ==");
        if (await NightCheck.Open() is not { } room) return;
        try {
            // (In the checks Windows' own window is never opened: the program's own stands in, which is the path that ended the program.)
            var owner = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(owner, 1138, 663);
            owner.Show();
            await Settle(owner, 200);
            owner.Close();
            await Task.Delay(200);
            int failedBefore = FailuresForChecks;
            FolderPickerWindow.Choose(owner, room.Media, _ => Fail("a folder was chosen for a closed window"));
            await Task.Delay(500);
            Check(FailuresForChecks == failedBefore, "asked by a window that is closed: nothing opens and nothing fails");
            // A live window, and what is done with the folder throws: the program goes on, and no second window comes.
            var live = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(live, 1138, 663);
            live.Show();
            await Settle(live, 200);
            FolderPickerWindow.Choose(live, room.Media, _ => throw new InvalidOperationException("made up"));
            await Until(() => live.OwnedWindows.OfType<FolderPickerWindow>().Any(), 3000);
            var picker = live.OwnedWindows.OfType<FolderPickerWindow>().FirstOrDefault();
            if (Check(picker != null, "asked by a window that is up: the window to choose in opens")) {
                await Settle(picker!, 300);
                picker!.ChooseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(500);
                Check(FailuresForChecks == failedBefore && !live.OwnedWindows.OfType<FolderPickerWindow>().Any() && live.IsVisible, "what is done with the folder throws: it is written down, the program goes on, no other window comes");
            }
            live.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- the subtitles' size pressed quickly

    public static async Task QuickSub() {
        Say("== the subtitles' size: quick presses, and [Reset] can still be taken back (101) ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            int before = AppState.Settings.Get(AppSettings.SubtitleScale);
            for (int round = 0; round < 5; round++) {
                // Bigger twice and [Reset], with nothing in between: the settings answer each of them a moment later.
                view.Run("subBigger", button: true); view.Run("subBigger", button: true); view.Run("subSizeReset", button: true);
                await Task.Delay(500);
                bool kept = view.Status.CanUndoSubSize && AppState.Settings.Get(AppSettings.SubtitleScale) == 100;
                view.Run("subSizeReset", button: true);
                await Task.Delay(400);
                int back = AppState.Settings.Get(AppSettings.SubtitleScale);
                Check(kept && back == before + 20 && !view.Status.CanUndoSubSize, $"round {round + 1}: after two quick presses and [Reset] the way back is kept ({kept}), and pressed again the size is {back} (it was {before}, two steps make {before + 20})");
                view.Run("subSmaller", button: true); view.Run("subSmaller", button: true);
                await Task.Delay(400);
                Check(AppState.Settings.Get(AppSettings.SubtitleScale) == before, $"         two quick presses smaller: {AppState.Settings.Get(AppSettings.SubtitleScale)}");
            }
            // Changed elsewhere (the settings window): the player follows.
            AppState.Change(AppSettings.SubtitleScale, 150);
            await Task.Delay(400);
            view.Run("subBigger", button: true);
            await Task.Delay(400);
            Check(AppState.Settings.Get(AppSettings.SubtitleScale) == 160, $"changed in the settings to 150, then one step bigger here: {AppState.Settings.Get(AppSettings.SubtitleScale)}");
            view.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- Ctrl+Z given up, and a name that could not be given back

    public static async Task UndoAgain() {
        Say("== Ctrl+Z: its question closed with Esc gives it all up, and a rename that can't be undone leaves the tile where its file is (101) ==");
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        await catalog.CheckDrivesForChecks();
        string bin = Path.Combine(room.Data, "bin");
        catalog.BinForChecks = path => {
            Directory.CreateDirectory(bin);
            string to = Path.Combine(bin, Path.GetFileName(path));
            File.Move(path, to);
            return to;
        };
        try {
            string to = Path.Combine(room.Media, "옮길 곳"), cat = Path.Combine(room.Media, "고양이.jpg"), dog = Path.Combine(room.Media, "강아지.jpg");
            await Task.Run(() => {
                Directory.CreateDirectory(to);
                File.Copy(TestMedia.Photo("dusk-cat.jpg", 900, 1200, 31), cat);
                File.Copy(TestMedia.Photo("dusk-dog.jpg", 900, 1200, 32), dog);
            });
            // (The tip a first run gives a few seconds after the window comes up would stand over what is said here.)
            AppState.Remember("marqueeTip", "1");
            var folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            FolderWindows.Track(folder);
            Place(folder, 1138, 663);
            folder.Show();
            await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Count >= 2, 20000);
            var engine = catalog.Files!;
            // The cat is sent away, and another file takes its name where it was.
            folder.SendForChecks([cat], to, copy: false);
            string sent = Path.Combine(to, "고양이.jpg");
            await Until(() => File.Exists(sent) && !File.Exists(cat) && !engine.Busy, 15000);
            await Task.Run(() => File.Copy(TestMedia.Photo("dusk-other.jpg", 700, 700, 33), cat));
            await Task.Delay(300);
            async Task<SameNameWindow?> Asked() {
                folder.FileKeyForChecks(Key.Z, control: true);
                await Until(() => folder.OwnedWindows.OfType<SameNameWindow>().Any(), 8000);
                var window = folder.OwnedWindows.OfType<SameNameWindow>().FirstOrDefault();
                if (window != null) await Settle(window, 200);
                return window;
            }
            var question = await Asked();
            if (!Check(question != null, "Ctrl+Z asks about the file that has the name now")) return;
            question!.Close();   // (Esc and ✕ close it the same way)
            await Task.Delay(500);
            Check(File.Exists(sent) && engine.CanUndo && !engine.Busy && folder.Notices.Showing?.Title == WorkTexts.UndoGivenUp.Now,
                $"closed without an answer: nothing was put back, Ctrl+Z can do it again ({engine.CanUndo}), and it says \"{folder.Notices.Showing?.Title}\"");
            await Snap(folder, "101-undo-given-up");
            question = await Asked();
            if (!Check(question != null, "Ctrl+Z again asks again")) return;
            question!.ActionsForChecks.Children.OfType<Button>().Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Check(await Until(() => !File.Exists(sent) && !engine.Busy, 15000) && Directory.GetFiles(room.Media, "고양이*.jpg").Length == 2, "answered with [keep both]: the file is back beside the other one");

            // A rename, and its old name taken by another file: Ctrl+Z can't give the name back.
            string named = Path.Combine(room.Media, "멍멍이.jpg");
            await engine.RenameFile(dog, "멍멍이.jpg");
            await Task.Run(() => File.Copy(TestMedia.Photo("dusk-other.jpg", 700, 700, 33), dog));
            catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Any(t => PathText.Same(t.Path, named)) && folder.Tiles.Tiles.Any(t => PathText.Same(t.Path, dog)), 10000);
            int at = -1;
            for (int i = 0; i < folder.Tiles.Tiles.Count; i++) if (PathText.Same(folder.Tiles.Tiles[i].Path, named)) at = i;
            folder.Tiles.SelectForChecks(at);
            folder.FileKeyForChecks(Key.Z, control: true);
            Check(await Until(() => folder.Notices.Showing?.Title == WorkTexts.CouldNotRename.Now, 8000) && File.Exists(named), "the old name is taken: it says so, and the file keeps its name");
            await Task.Run(() => File.Copy(TestMedia.Photo("dusk-cat.jpg", 900, 1200, 31), Path.Combine(room.Media, "하나 더.jpg")));
            catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Any(t => t.Name == "하나 더.jpg"), 10000);
            await Settle(folder, 300);
            Check(folder.Tiles.Selected is { Count: 1 } one && PathText.Same(one[0].Path, named), $"the list read again: the chosen tile is still that file ({(folder.Tiles.Selected.Count == 1 ? folder.Tiles.Selected[0].Name : folder.Tiles.Selected.Count + " chosen")})");
            Place(folder, 960, 660);
            await Settle(folder, 300);
            await Snap(folder, "undo-rename-conflict");
            await Task.Run(() => File.Move(dog, dog + ".other"));
            folder.FileKeyForChecks(Key.Z, control: true);
            Check(await Until(() => File.Exists(dog) && !File.Exists(named) && folder.Tiles.Tiles.Any(t => t.Path == dog), 8000), "the rename can be retried");
            var old = folder.Tiles.Tiles.First(t => t.Path == dog);
            await Task.Run(() => {
                File.Move(dog, dog + ".old");
                File.Copy(dog + ".old", dog);
                File.SetLastWriteTimeUtc(dog, DateTime.FromFileTimeUtc(old.File.ModifiedFt));
            });
            folder.DeleteForChecks(old);
            Check(await Until(() => folder.Notices.Showing?.Title == WorkTexts.NotRecycled.Now, 8000) && File.Exists(dog),
                "a different file with the same name, size and modification time stays");
            await Settle(folder, 250);
            await Snap(folder, "undo-namesake");
            await Task.Run(() => { File.Move(dog, dog + ".second"); File.Move(dog + ".old", dog); });
            catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            await Until(() => folder.Tiles.Tiles.Any(t => t.Path == dog && t.File.FileId == old.File.FileId), 8000);
            folder.DeleteForChecks(old);
            if (Check(await Until(() => !File.Exists(dog) && folder.Notices.Showing?.Actions.Any(a => a.Label == ViewerTexts.Undo.Now) == true, 8000),
                "the album offers Undo for an original in the simulated Recycle Bin")) {
                await Settle(folder, 250);
                await Snap(folder, "undo-bin-offer");
                await Task.Run(() => File.Move(dog + ".second", dog));
                folder.Notices.Showing!.Actions.First(a => a.Label == ViewerTexts.Undo.Now).Run();
                Check(await Until(() => folder.Notices.Showing?.Title == FileTexts.RestoreFailed.Now, 8000) && File.Exists(dog) && engine.CanUndo,
                    "the button refused to overwrite a new file and kept the undo");
                await Settle(folder, 250);
                await Snap(folder, "undo-bin-conflict");
                await Task.Run(() => File.Move(dog, dog + ".second"));
                folder.FileKeyForChecks(Key.Z, control: true);
                Check(await Until(() => File.Exists(dog) && !engine.CanUndo, 8000), "Ctrl+Z restored the original");
            }
            if (TestMedia.RealFile("11227827_2376_2970.jpg") is { } sample)
                await Task.Run(() => File.Copy(sample, Path.Combine(room.Media, "보기.jpg")));
            catalog.Open(room.Media, WorkRank.OnScreen, fresh: true);
            var other = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            FolderWindows.Track(other);
            Place(other, 960, 660);
            other.Show();
            var windows = new[] { folder, other };
            string third = Path.Combine(room.Media, "하나 더.jpg");
            bool Selected(string path) => windows.All(w => w.Tiles.Selected is { Count: 1 } chosen &&
                chosen[0].Path == path && chosen[0].File.FileId == old.File.FileId);
            try {
                if (!Check(await Until(() => windows.All(w => w.Tiles.IsSettled && w.Tiles.Tiles.Any(t => t.Path == dog && t.File.FileId == old.File.FileId)), 10000),
                    "both windows show the restored file")) return;
                foreach (var window in windows) window.Tiles.SelectForChecks(window.Tiles.Tiles.ToList().FindIndex(t => t.Path == dog));
                await engine.RenameFiles([(dog, Path.GetFileName(third)), (third, Path.GetFileName(dog))]);
                Check(await Until(() => Selected(third), 8000), "both windows keep the same file selected across a name swap");
                await Settle(other, 250);
                await Snap(other, "undo-swap");
                other.FileKeyForChecks(Key.Z, control: true);
                Check(await Until(() => Selected(dog) && !engine.CanUndo, 8000), "undo in the second window restores both selections");
            } finally { other.Close(); }
            folder.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- Delete with folders chosen in the folders' area

    public static async Task FolderDelete() {
        Say("== Delete with folders chosen in the folders' area (105): Windows is played by the check, made-up folders ==");
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        string bin = Path.Combine(room.Data, "played-bin");
        var asked = new List<List<string>>();
        var answer = new TaskCompletionSource();
        // Windows, played: it "asks" until the check answers, then the folders go to a folder that plays the Recycle Bin.
        // (Nothing outside the check's own folder is ever touched, whatever is handed over.)
        FolderWindow.DeleteFoldersForChecks = async folders => {
            asked.Add(folders.ToList());
            await answer.Task;
            await Task.Run(() => {
                Directory.CreateDirectory(bin);
                foreach (string one in folders)
                    if (one.StartsWith(room.Media + "\\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(one)) Directory.Move(one, Path.Combine(bin, Path.GetFileName(one)));
            });
        };
        try {
            string[] names = ["가", "나", "다", "라", "마"];
            await Task.Run(() => {
                foreach (string name in names) { Directory.CreateDirectory(Path.Combine(room.Media, name)); File.Copy(TestMedia.Photo("dusk-cat.jpg", 900, 1200, 31), Path.Combine(room.Media, name, "사진.jpg")); }
                File.Copy(TestMedia.Photo("dusk-dog.jpg", 900, 1200, 32), Path.Combine(room.Media, "강아지.jpg"));
            });
            string At(string name) => Path.Combine(room.Media, name);
            var folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            FolderWindows.Track(folder);
            Place(folder, 1138, 663);
            folder.Show();
            await Until(() => folder.Tiles.IsSettled && folder.Pane.Shown.Count >= names.Length, 20000);
            await Settle(folder, 200);
            // The key as the window gets it: pressed, held (it comes again and again), let go.
            void Down() => folder.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, PhysicalKey = PhysicalKey.Delete, Source = folder });
            void Up() => folder.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Delete, PhysicalKey = PhysicalKey.Delete, Source = folder });
            async Task Press(int held = 0) { Down(); for (int i = 0; i < held; i++) Down(); Up(); await Task.Delay(120); }

            await Press();
            Check(asked.Count == 0, "nothing chosen: Delete does nothing");

            folder.Pane.ChooseForChecks(At("가"));
            await Press(held: 6);
            Check(asked.Count == 1 && asked[0].SequenceEqual([At("가")]), $"one folder chosen, the key held down: asked once, for that folder ({asked.Count} times)");
            // Windows is still asking: another folder is chosen and Delete pressed again.
            folder.Pane.ChooseForChecks(At("나"));
            await Press();
            await Press();
            Check(asked.Count == 1 && Directory.Exists(At("나")), "pressed again while the first is still being asked about: nothing more is deleted");
            answer.SetResult();
            Check(await Until(() => !Directory.Exists(At("가")) && !folder.Pane.Shown.Contains(At("가")), 8000), "answered: the folder is gone from the disk and from the folders' area");
            await Task.Delay(700);
            await Snap(folder, "105-after-one");

            // Alone, and what is chosen afterwards.
            folder.Pane.ChooseForChecks(At("다"));
            await Press();
            Check(await Until(() => asked.Count == 2 && !folder.Pane.Shown.Contains(At("다")), 8000), "the next one, chosen alone: gone");
            await Task.Delay(700);
            int before = asked.Count;
            bool none = folder.Pane.Chosen.Count == 0;
            await Press();
            await Press();
            Check(none && asked.Count == before && Directory.Exists(At("나")) && Directory.Exists(At("라")) && Directory.Exists(At("마")), $"afterwards nothing is chosen ({folder.Pane.Chosen.Count}), and pressing Delete again deletes nothing");

            // Several at once.
            folder.Pane.ChooseForChecks(At("나"), At("라"));
            await Press();
            Check(await Until(() => asked.Count == before + 1 && !Directory.Exists(At("나")) && !Directory.Exists(At("라")), 8000) && asked[^1].Count == 2 && Directory.Exists(At("마")), "two chosen: both, in one go, and the third stays");
            await Until(() => folder.Pane.Shown.Count == 1, 5000);
            await Task.Delay(500);
            Check(File.Exists(Path.Combine(room.Media, "강아지.jpg")) && Directory.GetDirectories(bin).Length == 4, $"the photo beside them is untouched, and four folders are in the played bin ({Directory.GetDirectories(bin).Length})");
            folder.Close();

            // A drive itself among the chosen: nothing at all (their menu has no [Delete] either).
            var pc = new FolderWindow(catalog, AlbumPlayer.Core.Place.ThisPc);
            Place(pc, 1138, 663);
            pc.Show();
            await Until(() => pc.Pane.Shown.Count > 0, 8000);
            if (pc.Pane.Shown.Count > 0) {
                int was = asked.Count;
                pc.Pane.ChooseForChecks(pc.Pane.Shown[0]);
                pc.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, PhysicalKey = PhysicalKey.Delete, Source = pc });
                await Task.Delay(300);
                Check(asked.Count == was, $"a drive chosen ({pc.Pane.Chosen.Count} chosen): Delete does nothing");
            } else Say("      (this page shows no drives as folders here: the rule for a drive was read in the code only)");
            pc.Close();
        } finally {
            FolderWindow.DeleteFoldersForChecks = null;
            await NightCheck.Close(room);
        }
    }

    // ---------------------------------------------------------------- a notice's clock

    public static async Task NoticeClock() {
        Say("== a notice's clock: its whole time again after the mouse, and it waits behind a question (69, 278) ==");
        if (await NightCheck.Open() is not { } room) return;
        try {
            var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 1138, 663);
            folder.Show();
            await Settle(folder, 300);
            Notice Made() => new("다 됐어요", "확인용", NoticeKind.Done) { Seconds = 3, Actions = [new NoticeAction("보기", () => { })] };
            bool Up() => folder.Notices.Showing != null;
            // The mouse comes onto the card at 2 s and leaves at once (Windows says the real pointer is elsewhere).
            var clock = System.Diagnostics.Stopwatch.StartNew();
            folder.Notices.Show(Made());
            await Task.Delay(2000);
            var card = folder.Notices.CardsForChecks[^1];
            new Hand(folder).MoveNow(card, new Point(card.Bounds.Width / 2, card.Bounds.Height / 2));
            await Task.Delay(2300);
            bool there = Up();
            await Until(() => !Up(), 4000);
            Check(there && !Up() && clock.Elapsed.TotalSeconds is > 4.6 and < 6.5, $"3 seconds, the mouse on it at 2 s and off again: still up at 4.3 s ({there}), gone at {clock.Elapsed.TotalSeconds:F1} s (its 3 seconds began anew)");

            // A question of the window is up: the card waits behind it.
            clock.Restart();
            folder.Notices.Show(Made());
            await Task.Delay(500);
            var asked = AskWindow.Ask(folder, WorkTexts.RecycleOriginal, "물어보는 창", null, "예");
            await Until(() => folder.OwnedWindows.Any(w => w.IsDialog), 3000);
            await Task.Delay(4500);
            bool waited = Up();
            foreach (var question in folder.OwnedWindows.ToList()) question.Close();
            await asked;
            double closedAt = clock.Elapsed.TotalSeconds;
            await Task.Delay(2000);
            bool after = Up();
            await Until(() => !Up(), 4000);
            Check(waited && after && !Up() && clock.Elapsed.TotalSeconds - closedAt is > 2.5 and < 4.5,
                $"a question up for 4.5 s: the card waits ({waited}), is still there 2 s after the question went ({after}), and goes {clock.Elapsed.TotalSeconds - closedAt:F1} s after it");
            folder.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- full screen, minimized, and up again

    public static async Task FullMin() {
        Say("== full screen, minimized and brought up again: still full screen? ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            async Task Look(AlbumPlayer.App.Shell.AppWindow window, string what, Func<Task<bool>>? keys = null) {
                var since = System.Diagnostics.Stopwatch.StartNew();
                window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) Say($"      {what}: {since.ElapsedMilliseconds} ms  {e.OldValue} -> {e.NewValue}"); };
                window.ToggleFullScreen();
                await Task.Delay(900);
                bool was = window.IsFullScreen;
                var size = window.ClientSize;
                // (The title bar's button does exactly this.)
                window.WindowState = WindowState.Minimized;
                await Task.Delay(700);
                bool down = window.WindowState == WindowState.Minimized;
                // Brought up again the way a click on the taskbar does it (without taking the keyboard from the person).
                ShowWindow(Handle(window), 4 /* SW_SHOWNOACTIVATE */);
                for (int i = 0; i < 4; i++) {
                    await Task.Delay(i == 0 ? 300 : 600);
                    var shot = WindowTools.Capture(Handle(window));
                    string onScreen = shot == null ? "?" : shot.Width + "x" + shot.Height;
                    Say($"      {what}: {0.3 + i * 0.6:F1} s after: {window.WindowState} {window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}, on the screen {onScreen}");
                }
                Check(was && down && window.IsFullScreen && window.ClientSize == size, $"{what}: full screen ({was}), minimized ({down}), up again it is {window.WindowState} at {window.ClientSize.Width:F0}x{window.ClientSize.Height:F0} (it was {size.Width:F0}x{size.Height:F0})");
                if (keys != null) Check(await keys(), what + ": and its keys work");
                window.ToggleFullScreen();
                await Task.Delay(600);
                Check(!window.IsFullScreen, what + ": and out of full screen again");
            }
            var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 1138, 663);
            folder.Show();
            await Settle(folder, 300);
            await Look(folder, "a folder window");
            folder.Close();
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            await Look(view, "the large view", async () => {
                bool paused = view.Status.Paused;
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space, PhysicalKey = PhysicalKey.Space, Source = view });
                return await Until(() => view.Status.Paused != paused, 3000);
            });
            view.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- the controls window's [End] and the repeat

    public static async Task PartEnd() {
        Say("== the part's end marked from the controls window: it repeats from then on ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            Place(view, 1138, 663);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            double At() => view.Status.PositionMs;
            // Playing: start at about 1.5 s, end at about 3.5 s.
            await Until(() => At() >= 1500, 8000);
            view.Run("partStart", button: true);
            await Until(() => view.Status.PartStartMs != null, 3000);
            double from = view.Status.PartStartMs ?? -1;
            await Until(() => At() >= from + 2000, 8000);
            view.Run("partEnd", button: true);
            await Until(() => view.Status.PartEndMs != null, 3000);
            double to = view.Status.PartEndMs ?? -1;
            var seen = new List<double>();
            for (int i = 0; i < 45; i++) { await Task.Delay(100); seen.Add(At()); }
            Check(to > from && seen.Skip(8).All(ms => ms >= from - 150 && ms <= to + 250) && seen.Skip(8).Min() < from + 700,
                $"playing: the part {from / 1000:F1}–{to / 1000:F1} s is repeated at once (for 4.5 s after, the video was between {seen.Skip(8).Min() / 1000:F1} and {seen.Skip(8).Max() / 1000:F1} s)");
            // Standing still: the end is marked on the picture that shows, and playing on begins at the part's start.
            view.Run("partClear", button: true);
            await Task.Delay(300);
            view.Run("partStart", button: true);
            await Until(() => view.Status.PartStartMs != null && view.Status.PartEndMs == null, 3000);
            from = view.Status.PartStartMs ?? -1;
            await Until(() => At() >= from + 1500, 8000);
            view.Engine!.SetPaused(true);
            await Until(() => view.Status.Paused, 3000);
            await Task.Delay(300);
            double stood = At();
            view.Run("partEnd", button: true);
            await Until(() => view.Status.PartEndMs != null, 3000);
            await Task.Delay(500);
            bool stays = Math.Abs(At() - stood) < 80 && view.Status.Paused;
            to = view.Status.PartEndMs ?? -1;
            view.Engine!.SetPaused(false);
            seen.Clear();
            for (int i = 0; i < 30; i++) { await Task.Delay(100); seen.Add(At()); }
            Check(stays && seen.Skip(6).All(ms => ms >= from - 150 && ms <= to + 250) && seen.Skip(6).Min() < from + 900,
                $"standing still: it stays on the marked picture ({stays}), and playing on it is in the part {from / 1000:F1}–{to / 1000:F1} s (between {seen.Skip(6).Min() / 1000:F1} and {seen.Skip(6).Max() / 1000:F1} s)");
            view.Close();
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- how Korean letters are drawn at each monitor's scale

    public static async Task TextLook() {
        Say("== the letters at each monitor's scale, to be looked at ==");
        if (await NightCheck.Open() is not { } room) return;
        try {
            await Task.Run(() => { foreach (string name in new[] { "가족 여행 사진", "강아지 산책 영상", "졸업식 동영상 모음" }) Directory.CreateDirectory(Path.Combine(room.Media, name)); });
            var probe = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            probe.Show();
            var screens = probe.Screens.All.ToList();
            probe.Close();
            foreach (var screen in screens) {
                Say($"      a monitor at {screen.Scaling * 100:F0}%: {screen.Bounds.Width}x{screen.Bounds.Height}");
                var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
                folder.WindowStartupLocation = WindowStartupLocation.Manual;
                folder.Position = new PixelPoint(screen.WorkingArea.X + 8, screen.WorkingArea.Y + 8);
                folder.Width = 1000; folder.Height = 600;
                folder.Show();
                await Until(() => folder.Tiles.IsSettled && folder.Pane.Shown.Count >= 3, 10000);
                await Settle(folder, 500);
                Say($"      the window there draws at {folder.RenderScaling * 100:F0}%");
                await Snap(folder, $"315-letters-{folder.RenderScaling * 100:F0}");
                folder.Close();
            }
        } finally { await NightCheck.Close(room); }
    }

    // ---------------------------------------------------------------- the large view over a full-screen folder window

    public static async Task CoverFull() {
        Say("== the large view over a full-screen folder window: maximized, full screen and back ==");
        var video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4");
            await Task.Run(() => File.Copy(video, file));
            var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 1138, 663);
            folder.Show();
            await Settle(folder, 300);
            folder.ToggleFullScreen();
            await Task.Delay(900);
            if (!Check(folder.IsFullScreen, "the folder window is in full screen")) return;
            ViewerWindow Open() => ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "영상.mp4", FileKinds.Of(file), new FileInfo(file).Length)], 0, null)!;
            var view = Open();
            Place(view, 1000, 600);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            var engine = view.Engine!;
            string Says(ViewerWindow v) => $"{v.WindowState}, full screen {v.IsFullScreen}, maximized {v.IsMaximized}, covers {v.CoversMonitor}, title bar {(v.TitleBar.IsVisible ? "up" : "gone")}, the player was told {(v.Status.FullScreen ? "full screen" : "a window")}";
            async Task<bool> Is(ViewerWindow v, bool full, bool covers, bool maximized) {
                await Task.Delay(800);
                return v.IsFullScreen == full && v.CoversMonitor == covers && v.IsMaximized == maximized && v.TitleBar.IsVisible == !full && v.Status.FullScreen == full;
            }
            // The pointer at the top of the video: in full screen the dark title line comes down inside the video.
            async Task<bool> TitleInVideo() {
                var area = engine.AreaSize;
                engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)(area.Width / 2), (int)(area.Height / 2), 0, false));
                await Task.Delay(150);
                engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)(area.Width / 2), 10, 0, false));
                await Until(() => !engine.PlaceOf(OsdHit.TitleClose).IsEmpty, 1500);
                return !engine.PlaceOf(OsdHit.TitleClose).IsEmpty;
            }

            view.ToggleMaximize();
            Check(await Is(view, false, true, true), "1 maximized over it: it covers the monitor as a maximized window. " + Says(view));
            Check(!await TitleInVideo(), "1 and no title line inside the video (its own title bar is up)");
            view.Run("fullScreen");
            Check(await Is(view, true, false, false), "2 Enter: full screen, its title bar gone, the player told. " + Says(view));
            bool comes = await TitleInVideo();
            await Task.Delay(300);
            await Snap(view, "111-full-title-in-video");
            Check(comes, "2 and the pointer at the top brings the dark title line down inside the video");
            view.Run("fullScreen");
            Check(await Is(view, false, true, true), "3 Enter again: maximized over it as before, its title bar up again. " + Says(view));
            await Snap(view, "111-maximized-again");
            view.Run("fullScreen");
            await Is(view, true, false, false);
            view.ToggleMaximize();
            Check(await Is(view, false, true, true), "4 the maximize button in full screen: maximized over it. " + Says(view));
            // The folder window leaves full screen: the view is an ordinary maximized window. And back.
            folder.ToggleFullScreen();
            await Task.Delay(1200);
            Check(view.WindowState == WindowState.Maximized && !view.CoversMonitor && view.IsMaximized && view.TitleBar.IsVisible && !view.Status.FullScreen, "5 the folder window leaves full screen: " + Says(view));
            folder.ToggleFullScreen();
            await Task.Delay(1200);
            Check(await Is(view, false, true, true), "5 and into it again: the view covers the monitor again. " + Says(view));
            // Minimized and brought up, covering and in full screen.
            async Task DownAndUp() { view.WindowState = WindowState.Minimized; await Task.Delay(700); ShowWindow(Handle(view), 4 /* SW_SHOWNOACTIVATE */); await Task.Delay(900); }
            await DownAndUp();
            Check(await Is(view, false, true, true), "6 minimized and up while it covered: " + Says(view));
            view.Run("fullScreen");
            await Is(view, true, false, false);
            await DownAndUp();
            Check(await Is(view, true, false, false) && await TitleInVideo(), "6 minimized and up in full screen: " + Says(view));
            view.Close();
            await Until(() => !ViewerWindows.Open_.Contains(view), 5000);
            // A view that goes into full screen as it opens.
            var opened = Open();
            opened.ToggleFullScreen();
            await Until(() => opened.Status is { Showing: true }, 10000);
            Check(await Is(opened, true, false, false), "7 opened into full screen: " + Says(opened));
            opened.Close();
            await Until(() => !ViewerWindows.Open_.Contains(opened), 5000);
            folder.ToggleFullScreen();
            await Task.Delay(500);
            folder.Close();
        } finally { await NightCheck.Close(room); }
    }
}
