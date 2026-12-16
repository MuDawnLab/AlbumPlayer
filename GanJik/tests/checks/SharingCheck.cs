using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows.Shell;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Security.Cryptography;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class SharingCheck {
    static string Hash(string path) {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    // The child returns without the application's Leave or Close callbacks. Only records on disk can
    // survive this process boundary. Its data directory is new, under the check runner's temporary path.
    public static async Task Seed(string root) {
        if (!PathText.Same(Path.GetDirectoryName(root), Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks")) ||
            !Guid.TryParseExact(Path.GetFileName(root), "N", out _) || Directory.Exists(root))
            throw new InvalidOperationException("expected a new temporary directory");
        Directory.CreateDirectory(root);
        ErrorLog.Use(root);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.MakeWhen, AppSettings.MakeOnPress)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether));
        var opened = await MadeUp.Open(root, null, c => MadeCheck.OnlyOwnDrive(c, root));
        AppState.UseForChecks(opened.Paths);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(root, "saved");
        await Task.Run(() => opened.Catalog.UseToolsForChecks(TestMedia.Ffmpeg(), TestMedia.Ffprobe()));
        string photo = Path.Combine(root, "photo.jpg");
        File.Copy(TestMedia.RealFile("1940532_5472_3648.jpg")!, photo);
        var saved = await opened.Catalog.SaveCover(new CoverDraft { Path = photo, Export = true });
        Check(saved.Made && opened.Catalog.Line.Count == 1, "the child saved a thumbnail and left its JPG pending");
    }

    public static async Task ProcessRestart() {
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {
            ArgumentList = { "--seed-export", "--data", root }, CreateNoWindow = true, UseShellExecute = false,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        await process.WaitForExitAsync();
        if (!Check(process.ExitCode == 0 && File.Exists(Path.Combine(root, "makings-waiting.txt")), "JPG request persisted before the first process exited")) return;
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.MakeWhen, AppSettings.MakeOnPress));
        ErrorLog.Use(root);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(root, "other");
        var opened = await MadeUp.Open(root, null, c => MadeCheck.OnlyOwnDrive(c, root));
        try {
            AppState.UseForChecks(opened.Paths);
            var catalog = opened.Catalog;
            await Task.Run(() => catalog.UseToolsForChecks(TestMedia.Ffmpeg(), TestMedia.Ffprobe()));
            await catalog.CheckDrivesForChecks();
            catalog.ResumeMakings();
            Check(catalog.Line.Count == 1 && !Directory.Exists(Path.Combine(root, "saved")), "the next process waits until asked to start");
            catalog.Line.StartAll();
            Check(await MadeUp.Until(() => catalog.Line.Empty) && Directory.GetFiles(Path.Combine(root, "saved"), "*.jpg").Length == 1 &&
                !Directory.Exists(ViewerSetup.NewFilesFolderForChecks), "one full picture in the original destination after the process restart");
        } finally {
            ViewerSetup.NewFilesFolderForChecks = null;
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            await Task.Run(() => MadeUp.Remove(root));
        }
    }

    public static async Task Waiting() {
        if (TestMedia.RealFile("1940532_5472_3648.jpg") is not { } photo) { Fail("no photo sample"); return; }
        if (await NightCheck.Open() is not { } room) return;
        string root = room.Data, source = Path.Combine(room.Media, "사진.jpg");
        string folder = Path.Combine(root, "선택한 곳"), other = Path.Combine(root, "나중에 바꾼 곳");
        string record = Path.Combine(root, "makings-waiting.txt");
        string[] Files() => Directory.Exists(folder) ? Directory.GetFiles(folder, "*.jpg") : [];
        var settings = AppState.Settings.With(AppSettings.MakeWhen, AppSettings.MakeOnPress)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether).With(AppSettings.CoverFull, false);
        AppState.UseForChecks(settings);
        ViewerSetup.NewFilesFolderForChecks = folder;
        async Task Reopen() {
            room.Catalog.Leave();
            await Task.WhenAll(room.Catalog.LeaveWork, room.Catalog.MovingWork, room.Catalog.FullWork);
            await MadeUp.Close(room.Catalog, room.Library, room.Cache);
            var opened = await MadeUp.Open(root, null, c => MadeCheck.OnlyOwnDrive(c, root));
            room = room with { Catalog = opened.Catalog, Library = opened.Library, Cache = opened.Cache, Paths = opened.Paths };
            AppState.UseForChecks(room.Paths);
            await Task.Run(() => room.Catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
            await room.Catalog.CheckDrivesForChecks();
            room.Catalog.ResumeMakings();
        }
        async Task Queue(string label, bool start) {
            var window = new QueueWindow(room.Catalog, room.Catalog.Files!);
            Place(window, 960, 660);
            window.Show();
            try {
                await Settle(window, 250);
                await Snap(window, label);
                if (!start) return;
                var button = window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, MakeTexts.StartAll.Now));
                Check(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, "start is available in the reopened queue");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(await MadeUp.Until(() => room.Catalog.Line.Empty), "the queue drained after the button click");
                await Settle(window, 300);
                await Snap(window, label + "-done");
            } finally { window.Close(); }
        }
        try {
            File.Copy(photo, source);
            string before = Hash(source);
            var frame = new CropFrame(5472, 3648);
            frame.SetRotation(90);
            frame.WholePicture();
            var draft = new CoverDraft { Path = source, Export = true, Rotation = 90, Crop = frame.Fraction };
            var cover = (await room.Catalog.SaveCover(draft)).Cover!;
            Check(!AppState.Settings.Get(AppSettings.CoverExport) && Files().Length == 0 && room.Catalog.Line.Snapshot().Count == 1,
                "one-time export waits alone without changing the default");
            await Queue("export-wait", false);
            ViewerSetup.NewFilesFolderForChecks = other;
            await Reopen();
            Check(room.Catalog.Model.Cover(cover.Id)?.Revision == cover.Revision, "the thumbnail itself survived closing");
            await Queue("export-reopened", false);
            if (!Check(File.Exists(record) && room.Catalog.Line.Snapshot().Count == 1 && Files().Length == 0,
                "the separate JPG is still waiting after closing and reopening")) return;
            string replay = File.ReadAllText(record);
            await Queue("export-resume", true);
            if (!Check(Files().Length == 1 && !Directory.Exists(other), "exactly one JPG in the originally chosen folder")) return;
            string target = Files()[0];
            File.Copy(target, Path.Combine(OutFolder, "export-turned.jpg"), true);
            await Task.Run(() => {
                using var picture = CoverRender.ReadPicture(target, room.Ffmpeg, 0);
                Check(picture is { Width: 3648, Height: 5472 }, $"export is rotated at full size {picture?.Width}x{picture?.Height}");
                Check(room.Catalog.CoverUsage().FullCount == 0, "the separate file did not turn on full-size storage");
            });
            await Reopen();
            Check(!File.Exists(record) && room.Catalog.Line.Empty, "completed exports stay off the queue");
            string receipt = Path.Combine(room.Paths.CoverFolder(cover.Id), "export.txt");
            File.Move(receipt, receipt + ".pending");
            File.WriteAllText(record, replay);
            await Reopen();
            Check(room.Catalog.Line.Count == 1, "recovered a queue interrupted immediately after JPG publication");
            room.Catalog.Line.StartAll();
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && File.Exists(receipt) && Files().Length == 1 && Hash(source) == before,
                "replaying an old queue after a completed write leaves one file and preserves the original");
            ViewerSetup.NewFilesFolderForChecks = folder;
            var edit = draft with { CoverId = cover.Id, Rotation = 0, Crop = new CropFraction(0, 0, 0.5, 0.5) };
            AppState.UseForChecks(settings.With(AppSettings.CoverExport, true).With(AppSettings.CoverReplace, true));
            var changed = (await room.Catalog.SaveCover(edit)).Cover!;
            var previousJob = room.Catalog.Line.Snapshot().Single();
            var pasted = await room.Catalog.PasteLook([cover.Id], new AdjustValues(10, 0, 0, 0, 0));
            Check(pasted.Changed == 1 && await MadeUp.Until(() => room.Catalog.Line.Count == 1) &&
                room.Catalog.Jobs.Find(previousJob.Id)?.Phase == JobPhase.Cancelled, "pasting replaces the older pending request");
            AppState.UseForChecks(settings.With(AppSettings.NewFilePlace, AppSettings.NewFileBeside));
            await Reopen();
            room.Catalog.Line.StartAll();
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && Files().Length == 1 && Directory.GetFiles(room.Media).Length == 1 &&
                SkiaSharp.SKBitmap.DecodeBounds(target) is { Width: 2736, Height: 1824 }, "the queued edit kept its replace choice and folder");
            var after = room.Catalog.Model.Cover(cover.Id)!;
            var copy = await Task.Run(() => Sharing.Prepare(room.Catalog, room.Catalog.Model,
                [new ShareItem(source, MediaKind.Photo, after)], AppSettings.DragCover, CancellationToken.None));
            Check(after.Revision == changed.Revision + 1 && copy.Count == 1 && Hash(copy[0]) == Hash(target),
                "export and share have the identical crop and pasted look");
            ViewerSetup.NewFilesFolderForChecks = other;
            AppState.UseForChecks(settings);
            var direct = await room.Catalog.SaveCoverAsFile(after);
            var again = await room.Catalog.SaveCoverAsFile(after);
            Check(direct.File != null && again.File != null && direct.File != again.File &&
                Hash(direct.File) == Hash(target) && Hash(again.File) == Hash(target) && Directory.GetFiles(other).Length == 2,
                "without a full picture, direct saves keep the identical quality and never overwrite");
            ViewerSetup.NewFilesFolderForChecks = folder;
            var automatic = settings.With(AppSettings.CoverExport, true).With(AppSettings.CoverReplace, true);
            AppState.UseForChecks(automatic);
            await room.Catalog.SaveCover(edit);
            File.WriteAllText(target, "changed outside");
            room.Catalog.Line.StartAll();
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && Files().Length == 2 && File.ReadAllText(target) == "changed outside",
                "an outside edit to the companion survives, the new JPG gets another name");
            AppState.UseForChecks(settings);
            await room.Catalog.SaveCover(edit);
            room.Catalog.Line.StartAll();
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && Files().Length == 3, "replace off keeps both revisions");
            await room.Catalog.SaveCover(edit);
            room.Catalog.Jobs.Cancel(room.Catalog.Line.Snapshot().Single().Id);
            await Reopen();
            Check(room.Catalog.Line.Empty && Files().Length == 3, "cancel just before closing is final");
            AppState.UseForChecks(automatic);
            await room.Catalog.SaveCover(edit);
            await room.Catalog.SaveCover(edit with { Export = false });
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && AppState.Settings.Get(AppSettings.CoverExport),
                "turning export off once drops stale work without changing the default");
            AppState.UseForChecks(settings.With(AppSettings.NewFilePlace, AppSettings.NewFileSubfolder));
            await room.Catalog.SaveCover(edit);
            string moved = await room.Catalog.Files!.RenameFile(source, "새 이름.jpg");
            if (!Check(await MadeUp.Until(() => room.Catalog.Model.PathOf(room.Catalog.Model.Item(cover.ItemId)!) == moved),
                "renaming the waiting original keeps the thumbnail attached")) return;
            await Reopen();
            room.Catalog.Line.StartAll();
            string sub = Path.Combine(room.Media, NewFiles.SubfolderName);
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && Directory.Exists(sub) &&
                Directory.GetFiles(sub, "새 이름*.jpg").Length == 1 && Hash(moved) == before, "subfolder export follows the renamed original across a restart");
            var stale = (await room.Catalog.SaveCover(edit with { Path = moved })).Cover!;
            var time = File.GetLastWriteTimeUtc(moved);
            string actual = moved + ".old";
            File.Move(moved, actual);
            File.Copy(actual, moved);
            File.SetLastWriteTimeUtc(moved, time);
            room.Catalog.Line.StartAll();
            Check(await MadeUp.Until(() => room.Catalog.Line.Empty) && Directory.GetFiles(sub).Length == 1 &&
                Hash(actual) == before && Hash(moved) == before, "another file with the same name, size and time cannot supply the waiting export");
            var staleItem = new ShareItem(moved, MediaKind.Photo, stale);
            var blocked = await Task.Run(() => Sharing.Prepare(room.Catalog, room.Catalog.Model, [staleItem], AppSettings.DragBoth, CancellationToken.None));
            Check(blocked.Count == 0 && (await room.Catalog.SaveCoverAsFile(stale)).File == null,
                "sharing and direct save cannot substitute another original");
        } finally {
            ViewerSetup.NewFilesFolderForChecks = null;
            await NightCheck.Close(room);
        }
    }

    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        try {
            var settings = AppState.Settings.With(AppSettings.NewFilePlace, AppSettings.NewFileBeside);
            AppState.UseForChecks(settings);
            var source = await Task.Run(() => TestMedia.Photo("share-source.jpg", 4000, 2000, 3));
            string a = Path.Combine(room.Media, "a.jpg"), b = Path.Combine(room.Media, "b.jpg");
            await Task.Run(() => { File.Copy(source, a); File.Copy(source, b); });
            var first = new CoverDraft { Path = a, Crop = new CropFraction(0, 0, 0.8, 1) };
            var ca = (await catalog.SaveCover(first)).Cover!;
            Check(!settings.Get(AppSettings.CoverExport) && Directory.GetFiles(room.Media).Length == 2, "export is off by default");
            var cb = (await catalog.SaveCover(first with { Path = b, Export = true })).Cover!;
            await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0, 120000);
            string export = Directory.GetFiles(room.Media).Single(file => file != a && file != b);
            Check(await catalog.QueueExport(cb) == export && Directory.GetFiles(room.Media).Length == 3, "retry does not duplicate a saved picture");
            var items = new ShareItem[] { new(a, MediaKind.Photo, ca), new(b, MediaKind.Photo, cb), new("missing.mp4", MediaKind.Video, null) };
            Task<List<string>> Files(string mode) => Task.Run(() => Sharing.Prepare(catalog, catalog.Model, items, mode, CancellationToken.None));
            var pictures = await Files(AppSettings.DragCover);
            Check(pictures.Count == 2 && !pictures.Intersect(items.Select(i => i.Path)).Any(), "only selected thumbnail pictures, never an original");
            var stamp = File.GetLastWriteTimeUtc(pictures[0]);
            var clean = Hash(pictures[0]);
            using (var edit = File.OpenWrite(pictures[0])) edit.WriteByte(0);
            File.SetLastWriteTimeUtc(pictures[0], stamp);
            var fresh = await Files(AppSettings.DragCover);
            Check(fresh[0] != pictures[0] && Hash(fresh[0]) == clean && Hash(pictures[0]) != clean,
                "an edited share copy with unchanged size and time cannot be sent or overwritten");
            Check((await Files(AppSettings.DragBoth)).Count == 4 && (await Files(AppSettings.DragOriginal)).SequenceEqual([a, b]),
                "both and originals only exclude missing files");
            await Task.Run(() => {
                using var pic = CoverRender.ReadPicture(fresh[0], room.Ffmpeg, 0);
                Check(pic?.Width == 3200, "original resolution crop even without the cached full picture");
            });
            AppState.UseForChecks(settings.With(AppSettings.CoverReplace, true));
            var changed = (await catalog.SaveCover(first with { Path = b, CoverId = cb.Id, Crop = new CropFraction(0, 0, 0.5, 1), Export = true })).Cover!;
            await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0, 120000);
            Check(await catalog.QueueExport(changed) == export && Directory.GetFiles(room.Media).Length == 3, "replace the companion only");
            string? video = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
            if (video != null) {
                var part = await Task.Run(() => catalog.ShortShare(video, 10000, 2));
                Check(part != null && part != video && new FileInfo(part).Length < new FileInfo(video).Length, "send a short clip without changing the original");
                Check(await Task.Run(() => catalog.ShortShare(Path.Combine(room.Media, "missing.mp4"), 10000, 2)) == null, "failed cutting never returns the original");
            } else Fail("no test clip");
            var folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            folder.Show();
            var options = new OptionsWindow();
            Place(options, 960, 660);
            options.Show(folder);
            options.Go("share", null);
            folder.Close();
            await Settle(options, 400);
            Check(options.IsVisible && options.Owner == null && options.ShowInTaskbar, "the independent sharing window survives the album");
            await Snap(options, "sharing-settings");
            options.Close();
        } finally { await NightCheck.Close(room); }
    }

    public static async Task Menus() {
        if (TestMedia.RealFile("15030955_1080_1920_30fps.mp4") is not { } portrait) { Fail("no portrait sample"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var clipboard = new FileClipboard.Pretend();
        FileClipboard.ForChecks = clipboard;
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "export");
        FolderWindow? album = null, destination = null;
        ViewerWindow? viewer = null;
        try {
            var catalog = room.Catalog;
            string film = Path.Combine(room.Media, "세로 영상.mp4");
            File.Copy(portrait, film);
            string before = Hash(film);
            AppState.UseForChecks(AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight)
                .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether).With(AppSettings.CoverFull, true));
            var crop = new CropFrame(1080, 1920);
            crop.SetRotation(90);
            crop.WholePicture();
            crop.FillShape(27d / 16);
            using var peek = await Task.Run(() => ScenePeek.Open(film, room.Ffprobe));
            if (peek == null) { Fail("cannot read the portrait clip"); return; }
            async Task<CoverRecord> Add(int at, bool export) {
                var frame = await CoverChecks.Scene(peek, at) ?? throw new InvalidOperationException("no scene");
                var result = await catalog.SaveCover(new CoverDraft {
                    Frame = frame, Path = film, SceneMs = at, Rotation = 90, Crop = crop.Fraction, ClipSeconds = 1,
                    Adjust = new AdjustValues(export ? 5 : 20, 0, 0, 0, 0), Export = export,
                });
                return result.Cover ?? throw new InvalidOperationException(result.Problem);
            }
            var first = await Add(1500, true);
            var second = await Add(3000, false);
            await catalog.FullWork;
            if (!Check(await MadeUp.Until(() => catalog.Line.Empty && catalog.Model.Cover(first.Id)?.HasClip == true &&
                catalog.Model.Cover(second.Id)?.HasClip == true, 90000), "both rotated scenes have moving thumbnails")) return;
            first = catalog.Model.Cover(first.Id)!;
            second = catalog.Model.Cover(second.Id)!;
            var usage = await Task.Run(catalog.CoverUsage);
            Check(usage.FullCount == 2 && usage.FullBytes > 0, $"two full pictures occupy {usage.FullBytes} bytes, covers and clips {usage.CoverBytes} bytes");
            string exportFile = Directory.GetFiles(ViewerSetup.NewFilesFolderForChecks!, "*.jpg").Single();
            var saved = await catalog.SaveCoverAsFile(first);
            var items = new ShareItem[] { new(film, MediaKind.Video, first), new(film, MediaKind.Video, second) };
            var files = await Task.Run(() => Sharing.Prepare(catalog, catalog.Model, items, AppSettings.DragBoth, CancellationToken.None));
            var bounds = SkiaSharp.SKBitmap.DecodeBounds(exportFile);
            Check(files.Count == 3 && files[2] == film && Hash(files[0]) != Hash(files[1]), "two distinct JPGs and one original");
            Check(saved.File != null && Hash(files[0]) == Hash(saved.File), "direct save and sharing prepare identical JPGs");
            Check(Hash(files[0]) == Hash(exportFile), "the separate JPG matches the prepared thumbnail");
            Check(bounds.Width == first.Width && bounds.Height == first.Height &&
                CoverShapes.NearestCells(9d / 16, bounds.Width / (double)bounds.Height) == 3,
                $"three-cell thumbnail is {first.Width}x{first.Height}, separate JPG {bounds.Width}x{bounds.Height}");
            File.Copy(exportFile, Path.Combine(OutFolder, "export-wide.jpg"), true);
            var clips = await Task.Run(() => Sharing.Prepare(catalog, catalog.Model, items, AppSettings.DragClip, CancellationToken.None));
            Check(clips.Count == 2 && clips.All(p => p != film && Path.GetExtension(p) == ".mp4") &&
                Hash(clips[0]) == Hash(room.Paths.ClipFile(first.Id, first.Revision)) && Hash(clips[1]) == Hash(room.Paths.ClipFile(second.Id, second.Revision)),
                "moving thumbnails only prepare both separate clips");
            var missing = await Task.Run(() => Sharing.Prepare(catalog, catalog.Model, items, AppSettings.DragOriginal, CancellationToken.None,
                new Dictionary<string, string> { [film] = Path.Combine(room.Media, "missing.mp4") }));
            Check(missing.Count == 0, "a missing short video does not quietly send the original");
            var options = new OptionsWindow();
            Place(options, 960, 660);
            options.Show();
            async Task Type(NumberSetting setting, string value) {
                options.Go("share", setting.Key);
                await Settle(options);
                var card = options.PageForChecks().GetVisualDescendants().OfType<Border>().First(b => Equals(b.Tag, setting.Key));
                var box = card.GetVisualDescendants().OfType<TextBox>().Single();
                box.Focus();
                box.Text = value;
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, PhysicalKey = PhysicalKey.Enter, Source = box });
                Check(box.IsEffectivelyVisible && AppState.Settings.Get(setting) == int.Parse(value), $"typed {setting.Key} = {value}");
            }
            await Type(AppSettings.ShareLimit, "1");
            await Type(AppSettings.ShareSeconds, "1");
            await Snap(options, "share-numbers");
            options.Close();
            album = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(album, 960, 660);
            album.Show();
            if (!Check(await MadeUp.Until(() => album.Tiles.IsSettled && album.Tiles.Tiles.Count(t => t.Cover != null) == 2),
                "the album shows both scenes")) return;
            var tiles = album.Tiles.Tiles;
            album.Tiles.SelectForChecks(Enumerable.Range(0, tiles.Count).Where(i => tiles[i].Cover != null).ToArray());
            var entries = album.FileEntriesForChecks(tiles.First(t => t.Cover?.Id == first.Id));
            var copy = entries.Single(e => e.Label == WorkTexts.Copy.Now).Under!;
            var share = entries.Single(e => e.Label == "공유").Under!;
            Check(copy.Count(e => e.Bold) == 1 && share.Count(e => e.Bold) == 1 && share.All(s => copy.Any(c => c.Label == s.Label)),
                "copy and share mark the same default and offer the same file choices");
            copy.Single(e => e.Label == "썸네일만").Run!();
            Check(await MadeUp.Until(() => clipboard.Paths?.Count == 2) && clipboard.Paths!.All(p => Path.GetExtension(p) == ".jpg"),
                "album menu copies thumbnails only");
            clipboard.Paths = null;
            copy.Single(e => e.Label == "원본만").Run!();
            if (!Check(await MadeUp.Until(() => album.OwnedWindows.OfType<AskingWindow>().Any()), "the large video question opens once")) return;
            var dialog = album.OwnedWindows.OfType<AskingWindow>().Single();
            await Settle(dialog);
            await Snap(dialog, "share-question");
            dialog.ActionsForChecks.Children.OfType<Button>().Single(b => b.Content?.ToString()?.Contains("1초") == true)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!Check(await MadeUp.Until(() => clipboard.Paths?.Count == 1), "a single clip was prepared for the two scenes")) return;
            string part = clipboard.Paths![0];
            var info = await Task.Run(() => Ffmpeg.Probe(room.Ffprobe, part));
            Check(part != film && info is { DurationMs: > 0 and < 5300 } && AppState.Settings.Get(AppSettings.DragOut) == AppSettings.DragCover,
                $"the short copy lasts {info?.DurationMs} ms and does not change the default");
            viewer = ViewerWindows.Open(catalog, [new ViewerItem(film, Path.GetFileName(film), MediaKind.Video, new FileInfo(film).Length)], 0, null)!;
            Place(viewer, 960, 660);
            if (!Check(await MadeUp.Until(() => viewer.StripForChecks.CountForChecks == 2), "viewer strip shows the two scenes")) return;
            viewer.StripForChecks.MenuForChecks(1);
            await Settle(viewer);
            var viewerCopy = viewer.LastStripMenuForChecks!.Single(l => l.Label == WorkTexts.Copy.Now).Under!;
            Check(viewerCopy.Select(c => c.Label).SequenceEqual(copy.Select(c => c.Label)) &&
                viewer.LastStripMenuForChecks!.Single(l => l.Label == "공유").Under!.Select(s => s.Label).SequenceEqual(share.Select(s => s.Label)),
                "the viewer offers the album's copy and share menus");
            MenuFrame.LastForChecks?.Close();
            clipboard.Paths = null;
            viewerCopy.Single(e => e.Label == "움직이는 썸네일").Run!();
            Check(await MadeUp.Until(() => clipboard.Paths?.Count == 1) && clips.Contains(clipboard.Paths![0]), "the viewer copies the selected moving thumbnail");
            viewer.Close();
            viewer = null;
            clipboard.Paths = null;
            album.FileKeyForChecks(Key.C, true);
            Check(await MadeUp.Until(() => clipboard.Paths?.Count == 1) && clipboard.Paths![0] == film && !clipboard.Cut, "Ctrl+C takes the original once");
            var to = Directory.CreateDirectory(Path.Combine(room.Data, "복사")).FullName;
            destination = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(to));
            Place(destination, 960, 660);
            destination.Show();
            await Settle(destination);
            destination.FileKeyForChecks(Key.V, true);
            string pasted = Path.Combine(to, Path.GetFileName(film));
            Check(await MadeUp.Until(() => File.Exists(pasted) && !catalog.Files!.Busy) && Hash(pasted) == before, "Ctrl+V pastes the whole video");
            album.FileKeyForChecks(Key.X, true);
            Check(await MadeUp.Until(() => clipboard.Cut) && clipboard.Paths!.SequenceEqual([film]) && Hash(film) == before, "Ctrl+X selects the original without modifying it");
        } finally {
            MenuFrame.LastForChecks?.Close();
            viewer?.Close();
            album?.Close();
            destination?.Close();
            FileMarks.Clear();
            FileClipboard.ForChecks = null;
            ViewerSetup.NewFilesFolderForChecks = null;
            await NightCheck.Close(room);
        }
    }
}
