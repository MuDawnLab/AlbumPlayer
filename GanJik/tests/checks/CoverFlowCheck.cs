using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// End-to-end cover workflow check using local sample test media: a cover from a photo
/// and from a video in the cover window (shape, scene, keep this shape, one more, change), the scene picker, a new
/// file, a cover from a picture made outside, hiding, ordering, the cover bin and taking back, the / key of the
/// large view with the column of covers beside it, tags (put on, gathered, searched, renamed, deleted), a tile
/// moving, and everything still there after the program is opened again.
/// Windows stay hidden and no sound is made. Nothing is written into that folder: records, covers and new files
/// go to folders of the check's own, and the folder is compared with how it was at the end.
/// </summary>
public static partial class CoverFlowCheck {
    static Task<bool> Until(Func<bool> done, int ms = 10000) => MadeUp.Until(done, ms);

    // Every file under a folder with its size and time: to see afterwards that nothing was touched.
    static string Fingerprint(string folder) => string.Join("\n", Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
        .OrderBy(p => p, StringComparer.Ordinal)
        .Select(p => p + "|" + (File.Exists(p) ? new FileInfo(p).Length + "|" + File.GetLastWriteTimeUtc(p).Ticks : "folder")));

    static Tile? TileOf(FolderWindow window, string name, long coverId = -1) {
        foreach (var tile in window.Tiles.Tiles)
            if (string.Equals(tile.Name, name, StringComparison.OrdinalIgnoreCase) && (coverId < 0 || (tile.Cover?.Id ?? 0) == coverId)) return tile;
        return null;
    }

    static int IndexOf(FolderWindow window, long coverId) {
        for (int i = 0; i < window.Tiles.Tiles.Count; i++) if (window.Tiles.Tiles[i].Cover?.Id == coverId) return i;
        return -1;
    }

    static MenuEntry? Entry(IEnumerable<MenuEntry> entries, string label) {
        foreach (var entry in entries) {
            if (entry.Label == label) return entry;
            if (entry.Under != null && Entry(entry.Under, label) is { } inside) return inside;
        }
        return null;
    }

    // The large view the folder window opens for a tile through a line of its right-click menu.
    static async Task<CoverView?> OpenFromMenu(FolderWindow window, Tile tile, string label) {
        var entry = Entry(window.CoverEntriesForChecks(tile), label);
        if (!Check(entry?.Run != null, $"the menu of {tile.Name} has the line \"{label}\"")) return null;
        int before = ViewerWindows.Open_.Count;
        entry!.Run!();
        if (!await Until(() => ViewerWindows.Open_.Count > before, 5000)) { Fail("the large view did not open"); return null; }
        var cover = new CoverView(ViewerWindows.Open_[^1]);
        Place(cover.Window, 1138, 663);
        if (!await Until(() => cover.ReadyForChecks, 30000)) { Fail("the large view never got its picture: " + tile.Name); cover.Close(); return null; }
        await Settle(cover.Window, 300);
        return cover;
    }

    static async Task<CoverOutcome?> Save(CoverView cover, bool asNew = false) {
        var before = cover.LastOutcomeForChecks;
        cover.SaveForChecks(asNew);
        if (!await Until(() => !ReferenceEquals(cover.LastOutcomeForChecks, before), 60000)) { Fail("saving the cover never finished"); return null; }
        await Until(() => asNew ? cover.ReadyForChecks : !cover.IsVisible, 5000);
        return cover.LastOutcomeForChecks;
    }

    // A thumbnail being made in a large view of its own, as this check speaks of it.
    sealed class CoverView(ViewerWindow window) {
        public ViewerWindow Window => window;
        ViewerEngine Engine => window.Engine!;
        public bool IsVisible => ViewerWindows.Open_.Contains(window);
        public bool ReadyForChecks => window.Status.Cover != null && window.PaneForChecks is { IsOn: true, Working: false };
        public bool MotionForChecks => window.Status.Motion && !window.PaneForChecks.Request!.Outside;
        public double SceneMsForChecks => window.Status.PositionMs;
        public CropFraction Crop => window.Status.Cover!.Crop;
        public double Aspect => window.Status.Cover!.Aspect;
        public bool Locked => window.Status.Cover!.Locked;
        public CoverOutcome? LastOutcomeForChecks => window.PaneForChecks.LastOutcomeForChecks;
        public string? LastFileForChecks => window.PaneForChecks.LastFileForChecks;
        public ScenePickerWindow? PickerForChecks => window.PaneForChecks.PickerForChecks;
        public async Task Fill(int cells) { Engine.FrameFill(cells); await Task.Delay(250); }
        public async Task Shape(double aspect) { Engine.FrameAspect(aspect); await Task.Delay(250); }
        public async Task Whole() { Engine.FrameWhole(); await Task.Delay(250); }
        public void GoToForChecks(double ms) => Engine.Seek(ms);
        public void StepForChecks(int way) => Engine.Command(way > 0 ? "sceneForward" : "sceneBack");
        public void SaveForChecks(bool asNew) => window.PaneForChecks.Save(asNew);
        public void SaveAsFileForChecks() => window.PaneForChecks.SaveAsFile();
        public void OpenPickerForChecks() => window.PaneForChecks.OpenPickerForChecks();
        public void Close() => Engine.Command("escape");
    }

    static bool About(double a, double b, double within) => Math.Abs(a - b) <= within;

    public static async Task Run() {
        if (TestMedia.RealFolder() is not { } real) { Say("      (no sample media folder: skipped)"); return; }
        string folder = Path.Combine(real, "download");
        Say("== step 4 from end to end with the test files of " + real + " (hidden windows, no sound) ==");
        string? ffmpeg = TestMedia.Ffmpeg(), ffprobe = TestMedia.Ffprobe();
        if (ffmpeg == null || ffprobe == null) { Fail("no FFmpeg in .ffmpeg\\bin"); return; }
        if (!await Task.Run(() => Directory.Exists(folder))) { Fail("there is no such folder: " + folder); return; }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string saves = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "cover-saves-" + Guid.NewGuid().ToString("N")[..8]);
        string before = await Task.Run(() => Fingerprint(real));
        // New files never go beside the originals here: all in one folder of the check's own.
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(basic);
        ErrorLog.Use(data);
        var opened = await MadeUp.Open(data, AlbumPlayer.Core.Place.Folder(folder), c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerSetup.NewFilesFolderForChecks = saves;
        ViewerWindow.StartMutedForChecks = true;
        ViewerWindow.TreatAsActive = true;
        var inv = CultureInfo.InvariantCulture;
        const string Video = "Puppy in the Garden.mp4", Photo = "Cat on the Couch.png", Outside = "By the Window.jpg";
        try {
            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(folder));
            Place(window, 1138, 663);
            window.Show();
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count > 10, 20000);
            await Settle(window, 300);
            int files = window.Tiles.Tiles.Count;
            Check(files > 10, $"the folder shows {files} files");

            // ----- 1. a cover from a photo -----
            Say("-- a cover from a photo --");
            var photoTile = TileOf(window, Photo);
            if (photoTile == null) { Fail("no " + Photo); return; }
            var cover = await OpenFromMenu(window, photoTile, CoverTexts.MenuMake.Now);
            if (cover == null) return;
            Check(!cover.MotionForChecks, "a photo has no scene to choose");
            Check(About(cover.Aspect, 9.0 / 16, 1e-6), "a new cover starts at 9:16");
            Check(catalog.Guard.Holds(photoTile.Path), "the original is held while its cover window is open");
            await Snap(cover.Window, "cover-window-photo");
            await cover.Fill(1);
            double cell = AppState.Settings.CellShape;
            Check(About(cover.Aspect, cell, 1e-9), $"[fill one cell] cuts the grid's own shape ({CoverShapes.Name(cell)})");
            var outcome = await Save(cover);
            if (!Check(outcome?.Made == true, "the photo's cover was made (" + outcome?.Problem + ")")) return;
            var photoCover = outcome!.Cover!;
            Check(About(photoCover.Aspect, cell, 0.01), $"it has the shape that was cut: {photoCover.Width} by {photoCover.Height}");
            Check(!photoCover.HasClip && photoCover.SceneMs == null, "a photo's cover has no scene and nothing that moves");
            Check(await Task.Run(() => File.Exists(opened.Paths.CoverFile(photoCover.Id, photoCover.Revision))), "its picture is on C:");
            await Until(() => TileOf(window, Photo, photoCover.Id) != null, 5000);
            Check(TileOf(window, Photo, photoCover.Id) != null, "the folder shows the cover in place of the file");
            Check(!catalog.Guard.Holds(photoTile.Path), "the original is let go when the window closes");
            // The same cover changed twice at the very same moment: one after the other, each from what the one before left.
            var twice = await Task.WhenAll(
                catalog.SaveCover(new CoverDraft { Path = photoTile.Path, File = photoTile.File, CaseExact = photoTile.CaseExact, CoverId = photoCover.Id, Crop = new CropFraction(0, 0, 0.5, 1) }),
                catalog.SaveCover(new CoverDraft { Path = photoTile.Path, File = photoTile.File, CaseExact = photoTile.CaseExact, CoverId = photoCover.Id, Crop = new CropFraction(0, 0, 1, 0.5) }));
            var nowPhoto = catalog.Model.Cover(photoCover.Id)!;
            var lastMade = twice.OrderBy(o => o.Cover?.Revision ?? 0).Last().Cover;
            Check(twice.All(o => o.Made) && twice.Select(o => o.Cover!.Revision).OrderBy(r => r).SequenceEqual([2, 3]) && nowPhoto.Revision == 3,
                $"two changes of one cover asked for at once are made one after the other (revisions {string.Join(", ", twice.Select(o => o.Cover?.Revision))})");
            Check(lastMade != null && nowPhoto.Width == lastMade.Width && nowPhoto.Height == lastMade.Height && nowPhoto.Crop == lastMade.Crop, "the record is the later one's, whole");
            using (var onDisk = await Task.Run(() => CoverRender.ReadPicture(opened.Paths.CoverFile(nowPhoto.Id, nowPhoto.Revision), ffmpeg)))
                Check(onDisk != null && onDisk.Width == nowPhoto.Width && onDisk.Height == nowPhoto.Height, "and so is the picture on C:");
            Check(!catalog.Guard.Any, "nothing is held any more");

            // ----- 2. a cover from a video: a scene, a shape, the few seconds -----
            Say("-- a cover from a video --");
            var videoTile = TileOf(window, Video);
            if (videoTile == null) { Fail("no " + Video); return; }
            cover = await OpenFromMenu(window, videoTile, CoverTexts.MenuMake.Now);
            if (cover == null) return;
            Check(cover.MotionForChecks, "a video has scenes to choose from");
            cover.GoToForChecks(2000);
            await Until(() => About(cover.SceneMsForChecks, 2000, 60) && cover.ReadyForChecks, 15000);
            Check(About(cover.SceneMsForChecks, 2000, 60), $"the scene at 2 s is on ({cover.SceneMsForChecks:F0} ms)");
            await Task.Delay(700);
            double at = cover.SceneMsForChecks;
            // D and F have a setting of their own; at first they go one picture of the video at a time.
            double step = AppState.Settings.Get(AppSettings.PictureStep);
            // The sample has a constant frame rate and starts at zero. A seek may report the
            // requested time, while a frame step reports the decoded frame's presentation time.
            double fps = cover.Window.Status.VideoFps;
            double FrameAt(double ms) => Math.Round(ms * fps / 1000);
            double expected = step == 0 ? FrameAt(at) + 1 : FrameAt(at + step);
            cover.StepForChecks(1);
            // The decoded timestamp of the starting frame may differ by several
            // milliseconds. Wait for the frame, then verify where playback settled.
            await Until(() => FrameAt(cover.SceneMsForChecks) == expected && cover.ReadyForChecks, 15000);
            await Task.Delay(400);
            double stepped = cover.SceneMsForChecks;
            Check(fps > 0 && FrameAt(stepped) == expected, $"F moves from frame {FrameAt(at)} to {FrameAt(stepped)} at {fps} fps");
            cover.StepForChecks(-1);
            await Until(() => FrameAt(cover.SceneMsForChecks) == FrameAt(at) && cover.ReadyForChecks, 15000);
            await Task.Delay(400);
            Check(fps > 0 && FrameAt(cover.SceneMsForChecks) == FrameAt(at), $"D returns to frame {FrameAt(at)} ({at:F3} → {cover.SceneMsForChecks:F3} ms)");
            await cover.Fill(2);
            Check(About(cover.Aspect, CoverShapes.Cells(cell, 2), 1e-9), "[fill two cells] cuts twice the cell's width");
                        Check(cover.Locked, "[keep this shape] is on");
            await Settle(cover.Window, 200);
            await Snap(cover.Window, "cover-window-video");
            double sceneWanted = cover.SceneMsForChecks;
            outcome = await Save(cover);
            if (!Check(outcome?.Made == true, "the video's cover was made (" + outcome?.Problem + ")")) return;
            var first = outcome!.Cover!;
            Check(first.SceneMs is { } kept && About(kept, sceneWanted, 1), $"it remembers its scene ({first.SceneMs:F0} ms)");
            Check(About(first.Aspect, CoverShapes.Cells(cell, 2), 0.01), $"two cells wide: {first.Width} by {first.Height}");
            await Until(() => catalog.Jobs.Summary().Open == 0 && catalog.Model.Cover(first.Id)?.HasClip == true, 120000);
            first = catalog.Model.Cover(first.Id)!;
            Check(first.HasClip && first.ClipMs > 1500, $"the few seconds that move were made behind ({first.ClipMs} ms long)");
            Check(await Task.Run(() => File.Exists(opened.Paths.ClipFile(first.Id, first.Revision))), "they are on C: beside the picture");

            // ----- 3. one more cover of the same video, and changing one -----
            Say("-- one more cover, and changing a cover --");
            await Until(() => TileOf(window, Video, first.Id) != null, 5000);
            var firstTile = TileOf(window, Video, first.Id);
            if (firstTile == null) { Fail("the video's cover is not in the folder"); return; }
            cover = await OpenFromMenu(window, firstTile, CoverTexts.MenuChange.Now);
            if (cover == null) return;
            var back = cover.Crop;
            Check(About(back.X, first.Crop.X, 0.002) && About(back.Width, first.Crop.Width, 0.002) && About(back.Height, first.Crop.Height, 0.002), "the window opens with the cover's own cut");
            Check(About(cover.SceneMsForChecks, first.SceneMs ?? -1, 2), "and on the cover's own scene");
            Check(catalog.Guard.HoldsCover(first.Id), "the cover is held while it is being changed");
            Check(catalog.TrashCovers([first.Id]).Count == 0, "a cover that is being changed can't be thrown away meanwhile");
            cover.GoToForChecks(5000);
            await Until(() => About(cover.SceneMsForChecks, 5000, 60) && cover.ReadyForChecks, 15000);
            outcome = await Save(cover, asNew: true);
            if (!Check(outcome?.Made == true && outcome.Cover!.Id != first.Id, "[one more cover] made another cover and left the first alone")) return;
            var second = outcome!.Cover!;
            Check(cover.IsVisible, "the window stays open for the next one");
            await cover.Whole();
            cover.GoToForChecks(3000);
            await Until(() => About(cover.SceneMsForChecks, 3000, 60) && cover.ReadyForChecks, 15000);
            outcome = await Save(cover);
            if (!Check(outcome?.Made == true && outcome.Cover!.Id == first.Id, "[change] changed the cover it was opened for")) return;
            var changed = outcome!.Cover!;
            Check(changed.Revision == first.Revision + 1 && About(changed.SceneMs ?? 0, 3000, 60), $"the changed cover is a new picture of the same cover (revision {changed.Revision}, scene {changed.SceneMs:F0} ms)");
            Check(!changed.HasClip, "the old few seconds are not shown for the changed cover");
            await Until(() => catalog.Jobs.Summary().Open == 0 && catalog.Model.Cover(first.Id)?.HasClip == true && catalog.Model.Cover(second.Id)?.HasClip == true, 180000);
            Check(catalog.Model.Cover(first.Id)!.HasClip && catalog.Model.Cover(second.Id)!.HasClip, "both covers got their few seconds");
            // (They go twenty seconds later: something may still be showing them.)
            string oldPicture = opened.Paths.CoverFile(first.Id, first.Revision), oldClip = opened.Paths.ClipFile(first.Id, first.Revision);
            await Until(() => !File.Exists(oldPicture) && !File.Exists(oldClip), 40000);
            Check(await Task.Run(() => !File.Exists(oldPicture) && !File.Exists(oldClip)), "the picture and the video of the cover as it was before are gone");
            Check(await Task.Run(() => File.Exists(opened.Paths.CoverFile(first.Id, changed.Revision)) && File.Exists(opened.Paths.ClipFile(first.Id, changed.Revision))), "the new ones are there");
            first = catalog.Model.Cover(first.Id)!;

            // ----- 4. the scene picker and a new file -----
            Say("-- the scene picker and [save as a new file] --");
            var secondTile = TileOf(window, Video, second.Id);
            if (secondTile == null) { Fail("the second cover is not in the folder"); return; }
            cover = await OpenFromMenu(window, secondTile, CoverTexts.MenuOneMore.Now);
            if (cover == null) return;
            Check(About(cover.SceneMsForChecks, second.SceneMs ?? -1, 2), "[one more cover] starts on the scene of the cover it was asked from");
            cover.OpenPickerForChecks();
            await Until(() => cover.PickerForChecks != null, 10000);
            var picker = cover.PickerForChecks;
            if (Check(picker != null, "the scene picker opens")) {
                await Until(() => picker!.TileCountForChecks > 0 && picker.ScenesShownForChecks >= picker.TileCountForChecks, 60000);
                Check(picker!.TileCountForChecks >= 12 && picker.ScenesShownForChecks >= picker.TileCountForChecks, $"it shows {picker.ScenesShownForChecks} of {picker.TileCountForChecks} scenes around the one that is on");
                await Settle(picker, 200);
                await Snap(picker, "scene-picker");
                double moment = picker.MomentForChecks(3);
                picker.PickForChecks(3);
                // The chosen time can fall between two frames. Compare the frame
                // index just as for stepping through this constant-rate sample.
                await Until(() => FrameAt(cover.SceneMsForChecks) == FrameAt(moment) && cover.ReadyForChecks, 15000);
                Check(fps > 0 && FrameAt(cover.SceneMsForChecks) == FrameAt(moment),
                    $"scene picked at {moment:F0} ms shows frame {FrameAt(cover.SceneMsForChecks)} at {cover.SceneMsForChecks:F3} ms, expected frame {FrameAt(moment)}");
                Check(!picker.IsVisible, "the picker closes when a scene is used");
            }
            // Another scene is asked for and the save pressed at once, before that scene has come.
            await cover.Shape(1);
            cover.GoToForChecks(6000);
            cover.SaveAsFileForChecks();
            await Until(() => cover.LastFileForChecks != null && cover.ReadyForChecks, 30000);
            string? newFile = cover.LastFileForChecks;
            if (Check(newFile != null && await Task.Run(() => File.Exists(newFile)), "[save as a new file] wrote a JPG: " + (newFile == null ? "" : Path.GetFileName(newFile)))) {
                Check(PathText.Same(Path.GetDirectoryName(newFile!)!, saves), "it went to the folder the setting names");
                var size = await Task.Run(() => CoverRender.SizeOf(newFile!, ffmpeg, ffprobe));
                Check(size is { } s && s.Width == s.Height && s.Width >= 700, $"it is the cut at the video's own size, not a 2,400 cover's ({size?.Width} by {size?.Height})");
                Check(Path.GetFileName(newFile!).StartsWith(Path.GetFileNameWithoutExtension(Video) + "_00-00-", StringComparison.Ordinal), "its name tells the video and the scene's time");
                Check(Path.GetFileName(newFile!).Contains("_00-00-06.000_", StringComparison.Ordinal), "a save pressed while a scene was on its way waited for it and saved that scene");
            }
            int coversBefore = catalog.Model.CoverCount;
            cover.Close();
            await Settle(window, 200);
            Check(catalog.Model.CoverCount == coversBefore, "a new file is not a cover");

            // ----- 5. a cover from a picture made outside -----
            Say("-- a cover from a picture made outside --");
            cover = new CoverView(ViewerWindows.MakeCover(catalog, new CoverRequest { Path = videoTile.Path, File = videoTile.File, CaseExact = videoTile.CaseExact, OutsideFile = Path.Combine(folder, Outside) }, window, null)!);
            await Until(() => cover.ReadyForChecks, 20000);
            Check(!cover.MotionForChecks, "a picture made outside has no scenes");
            outcome = await Save(cover);
            if (!Check(outcome?.Made == true && outcome.Cover!.IsOutside, "the video got a cover cut from the outside picture")) return;
            var outside = outcome!.Cover!;
            Check(await Task.Run(() => File.Exists(Path.Combine(opened.Paths.CoverFolder(outside.Id), outside.OutsidePicture))), "the outside picture is kept with the cover, so it can be cut again");
            await Until(() => TileOf(window, Video, outside.Id) != null, 5000);
            var shown = catalog.Model.ShownCoversOf(outside.ItemId);
            Check(shown.Count == 3 && shown[0].Id == outside.Id, "the video has three covers, the outside picture first");
            Check(shown[1].Id == first.Id && shown[2].Id == second.Id, "then its scenes in the order of their time");
            var again = new CoverView(ViewerWindows.MakeCover(catalog, new CoverRequest { Path = videoTile.Path, File = videoTile.File, CaseExact = videoTile.CaseExact, Existing = outside }, window, null)!);
            await Until(() => again.ReadyForChecks, 20000);
            await again.Shape(1);
            outcome = await Save(again);
            Check(outcome?.Made == true && outcome.Cover!.Id == outside.Id && outcome.Cover.Revision == 2 && About(outcome.Cover.Aspect, 1, 0.01), "changing it cuts the kept outside picture again");
            outside = catalog.Model.Cover(outside.Id)!;

            // ----- 6. order, hiding, the cover bin -----
            Say("-- order, hiding, the cover bin --");
            await Settle(window, 300);
            var lastTile = TileOf(window, Video, second.Id)!;
            Check(lastTile.CoverNumber == 3 && lastTile.CoverCount == 3, "the folder numbers the covers 1 to 3");
            Entry(window.CoverEntriesForChecks(lastTile), CoverTexts.OrderFirst.Now)?.Run?.Invoke();
            await Until(() => catalog.Model.ShownCoversOf(second.ItemId)[0].Id == second.Id, 3000);
            Check(catalog.Model.ShownCoversOf(second.ItemId).Select(c => c.Id).SequenceEqual([second.Id, outside.Id, first.Id]), "[to the front] puts a cover first");
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id)?.CoverNumber == 1, 5000);
            Check(TileOf(window, Video, second.Id)?.CoverNumber == 1, "and the folder shows it first");
            Entry(window.CoverEntriesForChecks(TileOf(window, Video, second.Id)!), CoverTexts.OrderAuto.Now)?.Run?.Invoke();
            await Until(() => catalog.Model.ShownCoversOf(second.ItemId)[0].Id == outside.Id, 3000);
            Check(catalog.Model.ShownCoversOf(second.ItemId).Select(c => c.Id).SequenceEqual([outside.Id, first.Id, second.Id]), "[automatic order] gives the order back");

            Check(Entry(window.CoverEntriesForChecks(TileOf(window, Video, second.Id)!), CoverTexts.MenuHide.Now) == null, "hiding a thumbnail is opt-in");
            AppState.Change(AppSettings.ShowHideThumbnail, "1");
            Entry(window.CoverEntriesForChecks(TileOf(window, Video, second.Id)!), CoverTexts.MenuHide.Now)?.Run?.Invoke();
            AppState.Change(AppSettings.ShowHideThumbnail, "0");
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id) == null, 5000);
            Check(TileOf(window, Video, second.Id) == null && catalog.Model.HiddenCoversOf(second.ItemId) == 1, "a hidden cover leaves the folder");
            var showLine = Entry(window.CoverEntriesForChecks(TileOf(window, Video, first.Id)!), CoverTexts.MenuShowHidden.Format(1));
            Check(showLine != null, "its sisters' menu offers to show it again");
            showLine?.Run?.Invoke();
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id) != null, 5000);
            Check(TileOf(window, Video, second.Id) != null, "and brings it back");
            // Hidden and shown again at once: done in the order asked, on the screen and in the records.
            catalog.HideCovers([second.Id], true);
            catalog.HideCovers([second.Id], false);
            catalog.MoveCover(second.Id, -1);
            catalog.MoveCover(second.Id, -1);
            await catalog.RecordsLineForChecks;
            Check(catalog.Model.Cover(second.Id) is { Hidden: false }, "hiding a cover and showing it again right away leaves it shown");
            Check(catalog.Model.ShownCoversOf(second.ItemId)[0].Id == second.Id, "two moves asked for one right after the other each start from the one before");
            var written = (await opened.Library.LoadCovers()).First(c => c.Id == second.Id);
            Check(!written.Hidden && written.Rank == 1, "and the records say the same");
            catalog.AutoOrderCovers(second.ItemId);
            await catalog.RecordsLineForChecks;
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id)?.CoverNumber == 3, 5000);

            window.DeleteCoversForChecks([second.Id]);
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id) == null, 5000);
            Check(TileOf(window, Video, second.Id) == null && catalog.Model.TrashedCovers().Count == 1, "a deleted cover goes to the cover bin");
            Check(await Task.Run(() => File.Exists(opened.Paths.CoverFile(second.Id, second.Revision))), "nothing of it is deleted yet");
            await Settle(window, 200);
            await Snap(window, "cover-deleted-notice");
            catalog.RestoreCovers([second.Id]);
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, second.Id) != null, 5000);
            Check(TileOf(window, Video, second.Id) != null, "[undo] puts it back where it was");
            window.DeleteCoversForChecks([second.Id, photoCover.Id]);
            await Until(() => catalog.Model.TrashedCovers().Count == 2, 3000);
            window.Go(AlbumPlayer.Core.Place.CoverBin);
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 2, 8000);
            Check(window.Tiles.Tiles.Count == 2, $"the cover bin shows the {window.Tiles.Tiles.Count} deleted covers");
            await Settle(window, 300);
            await Snap(window, "cover-bin");
            catalog.RestoreCovers([photoCover.Id]);
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 1, 5000);
            catalog.PurgeCovers([second.Id]);
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 0, 5000);
            Check(catalog.Model.Cover(second.Id) == null && window.Tiles.Tiles.Count == 0, "[delete for good] takes a cover out of the records");
            await Until(() => !Directory.Exists(opened.Paths.CoverFolder(second.Id)), 5000);
            Check(await Task.Run(() => !Directory.Exists(opened.Paths.CoverFolder(second.Id))), "and its files off C:");
            Check(await Task.Run(() => File.Exists(videoTile.Path)), "the original is still where it was");
            window.Go(AlbumPlayer.Core.Place.Folder(folder));
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count >= files, 10000);

            // ----- 7. the large view: opened on the cover's scene, the column of covers, the / key -----
            Say("-- the large view --");
            var sceneTile = TileOf(window, Video, first.Id)!;
            int viewersBefore = ViewerWindows.Open_.Count;
            window.OpenTileForChecks(sceneTile);
            await Until(() => ViewerWindows.Open_.Count > viewersBefore, 8000);
            var viewer = ViewerWindows.Open_.Count > viewersBefore ? ViewerWindows.Open_[^1] : null;
            if (viewer == null) { Fail("the large view did not open"); return; }
            Place(viewer, 1138, 663);
            await Until(() => viewer.Status.Showing || viewer.Status.Failed, 15000);
            var engine = viewer.Engine!;
            await Until(() => About(viewer.Status.PositionMs, first.SceneMs ?? -1, 400), 5000);
            Check(About(viewer.Status.PositionMs, first.SceneMs ?? -1, 400), $"a video opened from a cover starts at the cover's scene ({viewer.Status.PositionMs:F0} ms for {first.SceneMs:F0})");
            var strip = viewer.StripForChecks;
            await Until(() => strip.CountForChecks == 2, 5000);
            Check(strip.IsVisible && strip.CountForChecks == 2, $"the column at the right shows the video's {strip.CountForChecks} covers");
            Check(strip.MarkedForChecks == first.Id, "the cover it was opened from is the marked one");
            engine.SetPaused(true);
            engine.Seek(7000);
            await Until(() => About(viewer.Status.PositionMs, 7000, 80), 5000);
            await Task.Delay(300);
            engine.Command("makeCover");
            await Until(() => viewer.LastCoverForChecks != null, 60000);
            var slash = viewer.LastCoverForChecks;
            if (Check(slash?.Made == true, "the / key made a cover of the scene that is on (" + slash?.Problem + ")")) {
                Check(About(slash!.Cover!.SceneMs ?? -1, viewer.Status.PositionMs, 60), $"at the scene's own time ({slash.Cover.SceneMs:F0} ms; on screen {viewer.Status.PositionMs:F0}, paused {viewer.Status.Paused})");
                await Until(() => strip.CountForChecks == 3, 5000);
                Check(strip.CountForChecks == 3, "it appears in the column at once");
            }
            await Settle(viewer, 400);
            await Snap(viewer, "viewer-cover-strip");
            // A click in the column: to that cover's scene in the video; with [show the cover], the cover's own picture.
            strip.ChooseForChecks(1);
            await Until(() => About(viewer.Status.PositionMs, first.SceneMs ?? -1, 80), 5000);
            Check(About(viewer.Status.PositionMs, first.SceneMs ?? -1, 80) && !viewer.Status.CoverView, $"a click on a cover goes to its scene ({viewer.Status.PositionMs:F0} ms)");
            strip.ToggleForChecks();
            await Until(() => viewer.Status.CoverView && viewer.Status.Showing, 8000);
            Check(viewer.Status.CoverView, "[show the cover] shows the cover's own picture");
            strip.ChooseForChecks(0);
            await Until(() => strip.MarkedForChecks == outside.Id && viewer.Status.Showing, 5000);
            Check(viewer.Status.CoverView && strip.MarkedForChecks == outside.Id, "another cover's picture with a click");
            await Settle(viewer, 300);
            strip.ToggleForChecks();
            await Until(() => !viewer.Status.CoverView && viewer.Status.Showing, 8000);
            Check(!viewer.Status.CoverView, "[show the original] goes back to the video");
            viewer.Close();
            await Settle(window, 300);
            await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
            // A photo opened from its cover: that cover is the marked one (a photo's cover has no scene to go by).
            viewersBefore = ViewerWindows.Open_.Count;
            window.OpenTileForChecks(TileOf(window, Photo, photoCover.Id)!);
            await Until(() => ViewerWindows.Open_.Count > viewersBefore, 8000);
            if (ViewerWindows.Open_.Count > viewersBefore) {
                var photoViewer = ViewerWindows.Open_[^1];
                await Until(() => photoViewer.Status.Showing && photoViewer.StripForChecks.CountForChecks == 1, 15000);
                Check(photoViewer.StripForChecks.CountForChecks == 1 && photoViewer.StripForChecks.MarkedForChecks == photoCover.Id, "a photo opened from its cover has that cover marked");
                photoViewer.Close();
                await Settle(window, 300);
            } else Fail("the large view did not open for the photo");

            // ----- 8. tags -----
            Say("-- tags --");
            var tagged = new List<Tile> { TileOf(window, Video, first.Id)!, TileOf(window, "sleepy-cat.png") ?? window.Tiles.Tiles[0] };
            var tagWindow = TagWindow.Open(window, catalog, tagged);
            await Settle(tagWindow, 200);
            tagWindow.AddForChecks("강아지");
            tagWindow.AddForChecks("  #자는 중 ");
            await Until(() => catalog.Model.Tags.All.Count == 2 && tagWindow.ChipsForChecks.Children.Count == 2, 5000);
            Check(catalog.Model.Tags.All.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "강아지", "자는 중" }.OrderBy(n => n, StringComparer.Ordinal)), "two tags were made, cleaned as typed");
            Check(catalog.Model.Tags.CountOf("강아지") == 2, "each is on both originals (one of them had no record before)");
            await Snap(tagWindow, "tag-window");
            await catalog.SetTag([tagged[1]], "자는 중", false);
            Check(await Until(() => catalog.Model.Tags.CountOf("자는 중") == 1, 3000), "a tag is taken off an original that got its record only when the tag was put on");
            await Settle(tagWindow, 150);
            Check(tagWindow.ChipsForChecks.Children.OfType<Button>().Any(b => (b.Content as string ?? "").StartsWith("– ", StringComparison.Ordinal)), "a tag only some of them carry is marked so");
            tagWindow.Close();
            await Until(() => window.Tiles.IsSettled && TileOf(window, Video, first.Id)?.Tags.Count == 2, 5000);
            Check(TileOf(window, Video, outside.Id)?.Tags.Count == 2, "every cover of an original carries its tags");
            window.SearchForChecks("#강아지");
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 4, 5000);
            Check(window.Tiles.Tiles.Count == 4, $"searching #강아지 leaves the two originals' tiles ({window.Tiles.Tiles.Count}: three covers and a file)");
            window.SearchForChecks("");
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count > 10, 5000);
            window.OpenTagsForChecks();
            await Settle(window, 200);
            await Snap(window, "tags-list");
            window.ToggleTagForChecks("자는 중");
            await Until(() => window.View.Place.Kind == PlaceKind.Tagged && window.Tiles.IsSettled && window.Tiles.Tiles.Count == 3, 8000);
            Check(window.View.Place.Kind == PlaceKind.Tagged && window.Tiles.Tiles.Count == 3, $"choosing a tag gathers everything that carries it ({window.Tiles.Tiles.Count} tiles)");
            window.ToggleTagForChecks("강아지");
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 4, 8000);
            Check(window.View.Place.Tags.Count == 2 && window.Tiles.Tiles.Count == 4, "a second tag adds what carries either");
            await Settle(window, 300);
            await Snap(window, "tag-page");
            window.ToggleTagForChecks("강아지");
            window.ToggleTagForChecks("자는 중");
            await Until(() => window.View.Place.Kind == PlaceKind.Folder && window.Tiles.IsSettled, 8000);
            Check(window.View.Place.Kind == PlaceKind.Folder, "taking the last tag off goes back to where one was");
            var manage = TagWindow.Manage(window, catalog);
            await Settle(manage, 200);
            Check(manage.RowsForChecks.Children.Count == 2, "the tags can be renamed and deleted in their own window");
            await Snap(manage, "tag-manage");
            manage.Close();
            catalog.RenameTag("자는 중", "강아지");
            await Until(() => catalog.Model.Tags.All.Count == 1, 3000);
            Check(catalog.Model.Tags.All.Count == 1 && catalog.Model.Tags.CountOf("강아지") == 2, "a tag renamed to another tag's name becomes one with it");

            // ----- 9. a tile moving -----
            Say("-- a tile moving --");
            await Until(() => window.Tiles.IsSettled && IndexOf(window, first.Id) >= 0, 8000);
            int index = IndexOf(window, first.Id);
            window.Tiles.BringIntoView(index);
            await Settle(window, 300);
            // (A second folder window is open beside it: it must not take the moving pictures away.)
            var beside = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(folder));
            Place(beside, 700, 500);
            beside.Show();
            await Until(() => beside.Tiles.IsSettled && beside.Tiles.Tiles.Count > 10, 20000);
            int movedBefore = window.Tiles.MovingPicturesShown;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            window.Tiles.HoverForChecks(index);
            bool moving = await Until(() => window.Tiles.MovingTileForChecks == index && window.Tiles.MovingPicturesShown > movedBefore + 10, 8000);
            await Task.Delay(1500);
            double rate = (window.Tiles.MovingPicturesShown - movedBefore) / clock.Elapsed.TotalSeconds;
            Check(moving && rate > 20, $"the cover's few seconds play in its tile, with another folder window open ({rate:F0} pictures a second)");
            Check(beside.Tiles.MovingPicturesShown == 0, "nothing moves in the other window");
            beside.Close();
            await Snap(window, "tile-moving");
            window.Tiles.HoverForChecks(-1);
            await Settle(window, 200);
            Check(window.Tiles.MovingTileForChecks < 0, "and stop when the mouse leaves");
            int photoIndex = IndexOf(window, photoCover.Id);
            Check(photoIndex >= 0, "the photo's cover is in the folder");
            window.Tiles.HoverForChecks(photoIndex);
            await Task.Delay(600);
            Check(window.Tiles.MovingTileForChecks < 0, "a photo's cover does not move");
            window.Tiles.HoverForChecks(-1);

            // ----- 10. opened again -----
            Say("-- the program opened again --");
            long coverCount = catalog.Model.CoverCount;
            window.Close();
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            var reopened = await MadeUp.Open(data, AlbumPlayer.Core.Place.Folder(folder), c => MadeCheck.OnlyOwnDrive(c, data));
            catalog = reopened.Catalog;
            await Task.Run(() => catalog.UseToolsForChecks(ffmpeg, ffprobe));
            Check(catalog.Model.CoverCount == coverCount && coverCount == 4, $"the {coverCount} covers are in the records");
            Check(catalog.Model.Tags.CountOf("강아지") == 2, "and the tags");
            var after = catalog.Model.Cover(first.Id);
            Check(after is { HasClip: true } && after.Revision == 2, "a cover knows its picture and its few seconds");
            // The old pictures of the photo's cover (changed twice, the program closed within twenty seconds) are taken away at the next start.
            string oldOne = reopened.Paths.CoverFile(photoCover.Id, 1), oldTwo = reopened.Paths.CoverFile(photoCover.Id, 2);
            await Until(() => !File.Exists(oldOne) && !File.Exists(oldTwo), 8000);
            Check(await Task.Run(() => !File.Exists(oldOne) && !File.Exists(oldTwo) && File.Exists(reopened.Paths.CoverFile(photoCover.Id, 3))), "a changed cover's old pictures do not stay on C:");
            window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Covered);
            Place(window, 1138, 663);
            window.Show();
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count == 4 && window.Tiles.PicturesInViewReady(), 20000);
            Check(window.Tiles.Tiles.Count == 4 && window.Tiles.PicturesInViewReady(), "the Covers page shows them with their pictures");
            await Settle(window, 300);
            await Snap(window, "covers-page");
            window.Close();
            await MadeUp.Close(catalog, reopened.Library, reopened.Cache);

            string afterAll = await Task.Run(() => Fingerprint(real));
            Check(afterAll == before, "nothing in the test folder was added, changed or removed");
            if (ErrorLog.FilePath is { } errors && await Task.Run(() => File.Exists(errors))) {
                var lines = await Task.Run(() => File.ReadAllLines(errors));
                foreach (string line in lines.Take(12)) Say("      errors.txt: " + line);
                Check(lines.Length == 0, "nothing was written to errors.txt");
            }
        } finally {
            ViewerSetup.NewFilesFolderForChecks = null;
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => { MadeUp.Remove(data); MadeUp.Remove(saves); });
        }
    }
}
