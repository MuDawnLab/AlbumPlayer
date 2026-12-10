using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// A thumbnail's picture at the original's own size, kept beside it when the settings ask for it, and [Copy the moving
/// cover]: where it is made and where not, that it is the same cut with the same adjustments, what reads it, and that
/// making, changing, deleting, bringing back, emptying the bin and [Delete all saved original-size pictures] leave
/// exactly the files they should. Made-up files in a folder of the check's own; pictures in out.
/// </summary>
public static class FullCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);

    static async Task<CoverOutcome?> Save(CoverPane pane, bool asNew = false) {
        var before = pane.LastOutcomeForChecks;
        pane.Save(asNew);
        await Until(() => !ReferenceEquals(pane.LastOutcomeForChecks, before), 60000);
        await Task.Delay(250);
        return ReferenceEquals(pane.LastOutcomeForChecks, before) ? null : pane.LastOutcomeForChecks;
    }

    static (int Width, int Height) SizeOf(string file) { var size = SKBitmap.DecodeBounds(file); return (size.Width, size.Height); }

    // How far two pictures of the same thing are apart, the bigger one made as small as the other first (0: the same).
    static double Apart(string big, string small) {
        using var one = CoverRender.ReadPicture(big, null)!;
        using var two = CoverRender.ReadPicture(small, null)!;
        using var made = one.Width == two.Width && one.Height == two.Height ? one.Copy() : one.Resize(two.Info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var x = made.GetPixelSpan();
        var y = two.GetPixelSpan();
        long sum = 0;
        for (int i = 0; i < x.Length; i++) sum += Math.Abs(x[i] - y[i]);
        return sum / (double)x.Length;
    }

    static bool SameBytes(string a, string b) => File.Exists(a) && File.Exists(b) && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    static string[] FilesOf(string folder) => Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    public static async Task Run() {
        Say("== a thumbnail's picture at the original's size, and [Copy the moving cover] ==");
        var made = await Task.Run(() => (Video: TestMedia.Video("clip-big-6.mp4", 2880, 1620, 30, 6), Photo: TestMedia.Photo("full-photo.jpg", 4000, 3000, 11)));
        if (made.Video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            var catalog = room.Catalog;
            var paths = room.Paths;
            string video = Path.Combine(room.Media, "큰 영상.mp4"), photo = Path.Combine(room.Media, "큰 사진.jpg");
            await Task.Run(() => { File.Copy(made.Video, video); File.Copy(made.Photo, photo); });
            Names(paths);
            async Task Quiet() { await Until(() => catalog.FullWaitingForChecks == 0, 60000); await Task.Delay(150); }
            CoverRecord Now(CoverRecord cover) => catalog.Model.Cover(cover.Id)!;

            // ----- the setting off (as it starts): the thumbnail alone
            var view = ViewerWindows.Open(catalog, [new ViewerItem(video, "큰 영상.mp4", MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
            Place(view, 1280, 672);
            await Until(() => view.Status is { Showing: true, Motion: true }, 15000);
            await Until(() => view.Status.PositionMs > 300, 6000);
            var engine = view.Engine!;
            engine.Seek(1500);
            await Task.Delay(700);
            engine.Command("makeCover");
            if (!Check(await Until(() => view.StripForChecks.CountForChecks == 1, 30000), "/ makes a thumbnail")) return;
            var plain = view.LastCoverForChecks!.Cover!;
            await Quiet();
            Check(!AppState.Settings.Get(AppSettings.CoverFull) && FilesOf(paths.CoverFolder(plain.Id)).All(f => !f.StartsWith("full")), "as the program starts: the thumbnail alone (" + string.Join(", ", FilesOf(paths.CoverFolder(plain.Id))) + ")");

            // ----- on: a video's scene with adjustments, by the / key while it plays
            AppState.Change(AppSettings.CoverFull, "1");
            engine.Command("brighter");
            engine.Command("brighter");
            engine.Command("saturationUp");
            await Task.Delay(300);
            engine.Seek(3200);
            await Task.Delay(700);
            double position = view.Status.PositionMs;
            engine.Command("makeCover");
            if (!Check(await Until(() => view.StripForChecks.CountForChecks == 2, 30000), "with the setting on, / makes a thumbnail as before")) return;
            bool playedOn = view.Status is { Motion: true, Paused: false };
            var moved = view.LastCoverForChecks!.Cover!;
            await Quiet();
            string movedFull = paths.FullFile(moved.Id, moved.Revision), movedCover = paths.CoverFile(moved.Id, moved.Revision);
            if (Check(File.Exists(movedFull), "and its picture at the original's size is beside it: " + string.Join(", ", FilesOf(paths.CoverFolder(moved.Id))) + (catalog.LastFullForChecks.Length > 0 ? " (" + catalog.LastFullForChecks + ")" : ""))) {
                var (fw, fh) = SizeOf(movedFull);
                var (cw, ch) = SizeOf(movedCover);
                Check((fw, fh) == (2880, 1620) && (cw, ch) == (2400, 1350), $"the video's own size: {fw}x{fh} (the thumbnail {cw}x{ch}), {new FileInfo(movedFull).Length / 1024} KB and {new FileInfo(movedCover).Length / 1024} KB");
                double apart = await Task.Run(() => Apart(movedFull, movedCover));
                Check(apart < 4, $"the same scene with the same adjustments: {apart:F2} apart when made as small as the thumbnail");
                double other = await Task.Run(() => Apart(movedFull, paths.CoverFile(plain.Id, plain.Revision)));
                Say($"      (against the thumbnail of the other scene, made without adjustments: {other:F1} apart)");
            }
            Check(playedOn && view.Status is { Motion: true, Paused: false }, $"the video played on meanwhile (it was at {position / 1000:F1} s, and is at {view.Status.PositionMs / 1000:F1} s of 6)");

            // ----- what reads it: copying, and the large view's [show the thumbnail]
            string? copy = await catalog.NamedCoverCopy(Now(moved), "큰 영상.mp4");
            Check(copy != null && Path.GetFileName(copy) == "큰 영상.jpg" && SameBytes(copy, movedFull), "[Copy the cover] copies the picture at the original's size, under the original's name: " + Path.GetFileName(copy));
            string? small = await catalog.NamedCoverCopy(Now(plain), "큰 영상.mp4");
            Check(small != null && SameBytes(small, paths.CoverFile(plain.Id, plain.Revision)) && small != copy, "a thumbnail without one is copied as it always was: " + Path.GetFileName(small));
            string? shown = await Task.Run(() => catalog.CoverPictureToShow(Now(moved), video)), shownPlain = await Task.Run(() => catalog.CoverPictureToShow(Now(plain), video));
            Check(shown == movedFull && shownPlain == paths.CoverFile(plain.Id, plain.Revision), "the large view shows the picture at the original's size for the one, the thumbnail for the other");
            // The few seconds that move are made once nothing plays. (At first they wait until the video is closed; that way
            // they would not come while this one stays open, paused.)
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
            engine.Command("play");
            await Until(() => view.Status.Paused, 3000);
            if (Check(await Until(() => Now(moved).HasClip && Now(plain).HasClip, 90000), "the few seconds that move are made")) {
                string? clip = await catalog.NamedClipCopy(Now(moved), "큰 영상.mp4");
                Check(clip != null && Path.GetFileName(clip) == "큰 영상.mp4" && SameBytes(clip, paths.ClipFile(moved.Id, moved.Revision)), "[Copy the moving cover] copies them as an MP4 under the original's name: " + Path.GetFileName(clip));
            }
            // The lines of the menu, in the column of the large view.
            // (What [Copy the cover] says of each of the two: one has its picture at the original's size, the other has not.)
            var saidOf = new List<string>();
            for (int i = 1; i >= 0; i--) {
                MenuFrame.LastForChecks?.Close();
                view.StripForChecks.MenuForChecks(i);
                await Settle(view, 350);
                await Task.Delay(400);   // (whether there is a picture at the original's size was looked up behind)
                saidOf.Add((view.LastStripMenuForChecks ?? []).Where(l => l.Label == WorkTexts.CopyCover.Now).Select(l => l.AboutNow?.Invoke() ?? l.About ?? "").FirstOrDefault() ?? "");
            }
            Check(saidOf.Contains(WorkTexts.AboutCopyCoverFull.Now) && saidOf.Contains(WorkTexts.AboutCopyCover.Now), "[Copy the cover] says what will be copied: \"" + string.Join("\" and \"", saidOf.Select(w => w.Length > 34 ? "…" + w[^34..] : w)) + "\"");
            var lines = (view.LastStripMenuForChecks ?? []).Where(l => !l.IsDivider).Select(l => l.Label).ToList();
            int at = lines.IndexOf(WorkTexts.CopyCover.Now);
            Check(at >= 0 && at + 2 < lines.Count && lines[at + 1] == WorkTexts.CopyClip.Now && lines[at + 2] == WorkTexts.CopyCoverForUpload.Now, "the column's menu: " + string.Join(" | ", lines.Skip(Math.Max(0, at))));
            if (MenuFrame.LastForChecks is { } menu) {
                var copyLine = menu.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header as string) == WorkTexts.CopyClip.Now);
                if (copyLine != null) { copyLine.IsSelected = true; await Settle(view, 300); }
                if (TopLevel.GetTopLevel(menu) is { } top) await Snap(top, "107-strip-menu");
                menu.Close();
            }
            view.Close();
            await Until(() => !ViewerWindows.Open_.Contains(view), 5000);

            // ----- a photo, cut and turned a quarter, through the column
            var still = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = photo }, null, null)!;
            Place(still, 1280, 672);
            await Until(() => still.Status.Cover != null && still.PaneForChecks.IsOn, 20000);
            await Task.Delay(400);
            still.Engine!.FrameQuarter(1);
            await Task.Delay(300);
            still.Engine!.FrameFill(1);
            await Task.Delay(300);
            still.Engine!.Command("contrastUp");
            still.Engine!.Command("contrastUp");
            await Task.Delay(300);
            var outcome = await Save(still.PaneForChecks);
            if (!Check(outcome is { Made: true }, "a thumbnail of a photo, turned a quarter and cut to one cell")) return;
            var pictured = outcome!.Cover!;
            await Until(() => !ViewerWindows.Open_.Contains(still), 5000);
            await Quiet();
            string picturedFull = paths.FullFile(pictured.Id, 1);
            var want = CoverPlan.From(4000, 3000, pictured.Crop, pictured.Rotation, Catalog.FullLongest).Inside();
            if (Check(File.Exists(picturedFull), "has its picture at the original's size: " + string.Join(", ", FilesOf(paths.CoverFolder(pictured.Id))) + (catalog.LastFullForChecks.Length > 0 ? " (" + catalog.LastFullForChecks + ")" : ""))) {
                var (fw, fh) = SizeOf(picturedFull);
                var (cw, ch) = SizeOf(paths.CoverFile(pictured.Id, 1));
                double apart = await Task.Run(() => Apart(picturedFull, paths.CoverFile(pictured.Id, 1)));
                Check((fw, fh) == (want.Width, want.Height) && fw > cw && apart < 4, $"the cut's own dots, {fw}x{fh} (the thumbnail {cw}x{ch}), the same picture: {apart:F2} apart");
            }

            // ----- changed: the new one has its own, and the old one's goes when the old thumbnail's files go
            var change = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = photo, Existing = Now(pictured) }, null, null)!;
            Place(change, 1280, 672);
            await Until(() => change.Status.Cover != null && change.PaneForChecks.IsOn, 20000);
            await Task.Delay(400);
            change.Engine!.FrameWhole();
            await Task.Delay(300);
            var changed = await Save(change.PaneForChecks);
            await Until(() => !ViewerWindows.Open_.Contains(change), 5000);
            await Quiet();
            if (Check(changed is { Made: true } && Now(pictured).Revision == 2 && File.Exists(paths.FullFile(pictured.Id, 2)), "changed: the second picture at the original's size is there: " + string.Join(", ", FilesOf(paths.CoverFolder(pictured.Id))))) {
                var (fw, fh) = SizeOf(paths.FullFile(pictured.Id, 2));
                var (cw, ch) = SizeOf(paths.CoverFile(pictured.Id, 2));
                var second2 = CoverPlan.From(4000, 3000, Now(pictured).Crop, Now(pictured).Rotation, Catalog.FullLongest).Inside();
                double apart = await Task.Run(() => Apart(paths.FullFile(pictured.Id, 2), paths.CoverFile(pictured.Id, 2)));
                Check((fw, fh) == (second2.Width, second2.Height) && fw > cw && apart < 4, $"the new cut's own dots: {fw}x{fh} (the thumbnail {cw}x{ch}), {apart:F2} apart");
                Check(await Until(() => !File.Exists(picturedFull) && !File.Exists(paths.CoverFile(pictured.Id, 1)), 30000) && File.Exists(paths.FullFile(pictured.Id, 2)) && File.Exists(paths.CoverFile(pictured.Id, 2)),
                    "twenty seconds on, the old thumbnail's picture and its picture at the original's size are gone together: " + string.Join(", ", FilesOf(paths.CoverFolder(pictured.Id))));
            }
            // Changed with the setting off: no new one, and none of the old thumbnail's is left over (seen below, after the sweep).
            AppState.Change(AppSettings.CoverFull, "0");
            change = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = photo, Existing = Now(pictured) }, null, null)!;
            Place(change, 1280, 672);
            await Until(() => change.Status.Cover != null && change.PaneForChecks.IsOn, 20000);
            await Task.Delay(400);
            change.Engine!.FrameFill(1);
            await Task.Delay(300);
            await Save(change.PaneForChecks);
            await Until(() => !ViewerWindows.Open_.Contains(change), 5000);
            await Quiet();
            Check(Now(pictured).Revision == 3 && !File.Exists(paths.FullFile(pictured.Id, 3)), "changed with the setting off: no picture at the original's size for the new one");
            AppState.Change(AppSettings.CoverFull, "1");

            // ----- the old ones tidied when the program starts (it was closed within those twenty seconds)
            string home = paths.CoverFolder(pictured.Id);
            string[] decoys = ["full-1.png", "fullx-1.jpg", "full-1.jpg.tmp", "full-.jpg", "full-9.jpg", "notes.txt"];
            await Task.Run(() => {
                File.WriteAllText(Path.Combine(home, "full-1.jpg"), "old");
                foreach (string decoy in decoys) File.WriteAllText(Path.Combine(home, decoy), "kept");
            });
            catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe);   // (what the start does: the old revisions' files are looked for)
            bool swept = await Until(() => !File.Exists(Path.Combine(home, "full-1.jpg")) && !File.Exists(paths.FullFile(pictured.Id, 2)), 30000);
            var left = FilesOf(home);
            Check(swept && decoys.All(left.Contains) && left.Contains("cover-3.jpg") && !left.Contains("cover-2.jpg"), "at the start the old revisions' pictures go, by their whole name: left are " + string.Join(", ", left));
            await Task.Run(() => { foreach (string decoy in decoys) File.Delete(Path.Combine(home, decoy)); });

            // ----- hidden, deleted (the thumbnail bin), brought back: the picture stays with its thumbnail
            string keep = movedFull;
            catalog.HideCovers([moved.Id], true);
            var binned = catalog.TrashCovers([moved.Id]);
            await catalog.RecordsLineForChecks;
            Check(binned.Count == 1 && Now(moved).TrashedUtc != 0 && File.Exists(keep), "hidden and in the thumbnail bin: its files are as they were (" + string.Join(", ", FilesOf(paths.CoverFolder(moved.Id))) + ")");
            catalog.RestoreCovers([moved.Id]);
            catalog.HideCovers([moved.Id], false);
            await catalog.RecordsLineForChecks;
            Check(Now(moved).TrashedUtc == 0 && File.Exists(keep) && await Task.Run(() => catalog.FullOf(Now(moved))) == keep, "brought back: it has its picture at the original's size still");

            // ----- [Delete all saved original-size pictures]: those files and no others
            // One more with a picture at the original's size, to have two.
            var again = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = photo }, null, null)!;
            Place(again, 1280, 672);
            await Until(() => again.Status.Cover != null && again.PaneForChecks.IsOn, 20000);
            await Task.Delay(400);
            var second = (await Save(again.PaneForChecks))!.Cover!;
            await Until(() => !ViewerWindows.Open_.Contains(again), 5000);
            await Quiet();
            string covers = paths.CoversDir, wrongHome = Path.Combine(covers, "zz", "notanumber"), wrongByte = Path.Combine(covers, ((moved.Id + 1) & 0xFF).ToString("x2"), moved.Id.ToString());
            string[] strays = [Path.Combine(covers, "full-7.jpg"), Path.Combine(Path.GetDirectoryName(paths.CoverFolder(moved.Id))!, "full-7.jpg"), Path.Combine(wrongHome, "full-1.jpg"), Path.Combine(wrongByte, "full-1.jpg"),
                Path.Combine(paths.CoverFolder(moved.Id), "full-1.jpg.bak"), Path.Combine(paths.CoverFolder(moved.Id), "full-a.jpg"), Path.Combine(paths.WorkDir, "full-1.jpg")];
            await Task.Run(() => { foreach (string stray in strays) { Directory.CreateDirectory(Path.GetDirectoryName(stray)!); File.WriteAllText(stray, "not one of them"); } });
            string[] Everything() => [.. Directory.EnumerateFiles(paths.Root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".sqlite") && !f.Contains(".sqlite-") && !f.EndsWith("errors.txt")).Order(StringComparer.Ordinal)];
            var before = await Task.Run(Everything);
            var real = before.Where(paths.IsFullFile).ToList();
            var usage = await Task.Run(catalog.CoverUsage);
            Say($"      counted: {usage.FullCount} pictures at the original's size, {usage.FullBytes / 1024} KB; the thumbnails {usage.CoverBytes / 1024} KB; {usage.FreeBytes / 1073741824.0:F1} GB left on {usage.Drive}");
            Check(real.Count == 2 && usage.FullCount == 2 && usage.FullBytes == real.Sum(f => new FileInfo(f).Length), "two are there, and are counted as two: " + string.Join(", ", real.Select(f => Path.GetRelativePath(covers, f))));

            // The card of the settings, with the real numbers, and its button.
            await Pictures(room);
            var options = OptionsWindow.Open(null, "editor", AppSettings.CoverFull.Key);
            Place(options, 980, 760);
            await Until(() => options.FullUsageForChecks != null, 10000);
            await Settle(options, 200);
            var button = options.FullDeleteForChecks;
            if (Check(button is { IsVisible: true }, "the card has the button: " + button?.Content)) {
                OptionsWindow.FullAnswerForChecks = true;
                button!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Until(() => !Everything().Any(paths.IsFullFile), 10000);
                await Until(() => options.FullUsageForChecks is { FullCount: 0 }, 10000);
                await Settle(options, 200);
                OptionsWindow.FullAnswerForChecks = null;
                var after = await Task.Run(Everything);
                var went = before.Except(after).ToList();
                Check(went.Count == 2 && went.All(real.Contains) && after.Except(before).All(f => f.Contains(Path.Combine("work", "")) || f.EndsWith(".txt")), $"it deletes those two and nothing else: {before.Length} files before, {after.Length} after; gone: " + string.Join(", ", went.Select(f => Path.GetRelativePath(covers, f))));
                Check(strays.All(File.Exists) && File.Exists(movedCover) && File.Exists(paths.ClipFile(moved.Id, moved.Revision)) && File.Exists(video) && File.Exists(photo), "the thumbnails, the few seconds that move, the originals and files with names like theirs elsewhere are all there");
                Check(button.IsVisible == false, "and the button is gone with them");
                await Snap(options, "107-card-after-delete");
            }
            options.Close();
            await Task.Run(() => { foreach (string stray in strays) File.Delete(stray); });

            // ----- emptying the thumbnail bin takes the folder, the picture in it too
            // (The first one made again, to have one in the bin.)
            var bin = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = photo }, null, null)!;
            Place(bin, 1280, 672);
            await Until(() => bin.Status.Cover != null && bin.PaneForChecks.IsOn, 20000);
            await Task.Delay(400);
            var third = (await Save(bin.PaneForChecks))!.Cover!;
            await Until(() => !ViewerWindows.Open_.Contains(bin), 5000);
            await Quiet();
            bool had = File.Exists(paths.FullFile(third.Id, 1));
            catalog.TrashCovers([third.Id]);
            await catalog.RecordsLineForChecks;
            catalog.PurgeCovers([third.Id]);
            await catalog.RecordsLineForChecks;
            Check(had && !Directory.Exists(paths.CoverFolder(third.Id)) && Directory.Exists(paths.CoverFolder(second.Id)) && File.Exists(photo), "the bin emptied: that thumbnail's folder is gone with its picture at the original's size; the others and the original are there");

            // ----- the album's menu
            var folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 1138, 663);
            folder.Show();
            await Until(() => folder.Tiles.IsSettled && folder.Tiles.Tiles.Count >= 3, 20000);
            var tile = folder.Tiles.Tiles.FirstOrDefault(t => t.Cover?.Id == moved.Id);
            if (Check(tile != null, "the album shows the video's thumbnails")) {
                var entries = folder.FileEntriesForChecks(tile!).Where(l => !l.IsDivider).Select(l => l.Label).ToList();
                int from = entries.IndexOf(WorkTexts.CopyCover.Now);
                Check(from >= 0 && entries[from + 1] == WorkTexts.CopyClip.Now && entries[from + 2] == WorkTexts.CopyCoverForUpload.Now, "the album's menu: " + string.Join(" | ", entries.Skip(Math.Max(0, from)).Take(4)));
                var photoTile = folder.Tiles.Tiles.First(t => t.Cover?.Id == second.Id);
                var none = folder.FileEntriesForChecks(photoTile).Select(l => l.Label).ToList();
                Check(!none.Contains(WorkTexts.CopyClip.Now) && none.Contains(WorkTexts.CopyCover.Now), "a photo's thumbnail has no such line");
            }
            folder.Close();
            await Task.Delay(300);
        } finally {
            AppState.Change(AppSettings.CoverFull, "0");
            await NightCheck.Close(room);
        }
        await Sizes();
    }

    // What counts as one of those pictures, by its name and its place alone.
    static void Names(AppPaths paths) {
        string home = paths.CoverFolder(300);
        Check(paths.FullFile(300, 7) == Path.Combine(home, "full-7.jpg") && paths.IsFullFile(paths.FullFile(300, 7)) && AppPaths.FullRevision("full-12.jpg") == 12, "its name: " + Path.GetRelativePath(paths.Root, paths.FullFile(300, 7)));
        string[] not = [paths.CoverFile(300, 7), paths.ClipFile(300, 7), Path.Combine(home, "full-7.png"), Path.Combine(home, "full-.jpg"), Path.Combine(home, "full-7.jpg.tmp"), Path.Combine(home, "fullness-7.jpg"),
            Path.Combine(home, "full-7a.jpg"), Path.Combine(home, "FULL-7.JPG"), Path.Combine(paths.CoversDir, "full-7.jpg"), Path.Combine(paths.WorkDir, "full-7.jpg"), Path.Combine(paths.TilesDir, "2c", "300", "full-7.jpg"),
            Path.Combine(paths.CoversDir, "2d", "300", "full-7.jpg"), Path.Combine(paths.CoversDir, "2c", "x300", "full-7.jpg"), Path.Combine(paths.Root, "..", "covers", "2c", "300", "full-7.jpg"), Path.Combine(home, "more", "full-7.jpg")];
        var taken = not.Where(paths.IsFullFile).ToList();
        Check(taken.Count == 0, "and nothing else is taken for one: the thumbnail's own picture, its few seconds, other endings and names, other folders" + (taken.Count > 0 ? ": WRONGLY " + string.Join(", ", taken) : ""));
    }

    // The card of the settings at the sizes the person uses, Korean and English, light and dark.
    static async Task Pictures(NightCheck.Room room) {
        foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
            AppState.Change(AppSettings.Language, language);
            string tag = language == AppSettings.LanguageKorean ? "ko" : "en";
            foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 672) }) {
                var o = OptionsWindow.Open(null, "editor", AppSettings.CoverFull.Key);
                Place(o, w, h);
                await Until(() => o.FullUsageForChecks != null, 10000);
                await Settle(o, 300);
                o.Go("editor", AppSettings.CoverFull.Key);
                await Settle(o, 250);
                var card = o.PageForChecks().Children.First(c => Equals(c.Tag, AppSettings.CoverFull.Key));
                // Nothing of the card reaches past it, and no two of its lines lie on each other.
                var blocks = card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) || t.Inlines is { Count: > 0 } && t.IsEffectivelyVisible).ToList();
                var cardBox = new Avalonia.Rect(card.Bounds.Size);
                int outside = 0;
                foreach (var block in blocks) {
                    if (block.TranslatePoint(default, card) is not { } at) continue;
                    var box = new Avalonia.Rect(at, block.Bounds.Size);
                    if (box.Left < -0.5 || box.Right > cardBox.Width + 0.5 || box.Bottom > cardBox.Height + 0.5) outside++;
                }
                Check(outside == 0 && card.Bounds.Width > 200, $"{tag} {w}x{h}: the card is {card.Bounds.Width:F0} wide and {card.Bounds.Height:F0} tall, {blocks.Count} pieces of text, {outside} reaching past it");
                await Snap(o, $"107-card-{tag}-{w}");
                if (w == 1280 && language == AppSettings.LanguageKorean) {
                    AppState.Change(AppSettings.Theme, AppSettings.ThemeDark);
                    await Settle(o, 400);
                    await Snap(o, "107-card-ko-1280-dark");
                    AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
                    await Settle(o, 300);
                    // The other choice chosen, and back.
                    var tiles = card.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("choice")).ToList();
                    if (Check(tiles.Count == 2 && tiles[1].Classes.Contains("chosen") && !tiles[0].Classes.Contains("chosen"), "the second choice is the chosen one while the setting is on, the first carries [Default]")) {
                        tiles[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        await Settle(o, 200);
                        Check(!AppState.Settings.Get(AppSettings.CoverFull) && tiles[0].Classes.Contains("chosen"), "a press on the first: the setting is off again");
                        tiles[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        await Settle(o, 200);
                        Check(AppState.Settings.Get(AppSettings.CoverFull), "and on with a press on the second");
                    }
                }
                o.Close();
                await Task.Delay(150);
            }
            // "All settings at a glance" has it.
            var all = OptionsWindow.Open(null, "all");
            Place(all, 980, 760);
            await Settle(all, 300);
            string words = string.Join(" / ", all.PageForChecks().GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? [])));
            Check(words.Contains(AppSettings.CoverFull.Title.Now.Replace("⁠", "")) || words.Replace("⁠", "").Contains(AppSettings.CoverFull.Title.Now), $"{tag}: the overview lists it");
            all.Close();
            await Task.Delay(150);
        }
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
    }

    // Measure thumbnail output sizes on local sample test media (read-only, top-level files in the test
    // folder): what the card's "about 0.4GB / 2.3GB for 1,000" is said from.
    static async Task Sizes() {
        string? folder = TestMedia.RealFolder();
        string? ffmpeg = TestMedia.Ffmpeg();
        if (folder == null || ffmpeg == null) { Say("      (no test files folder: the sizes were not measured)"); return; }
        string temp = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "full-sizes-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try {
            var (count, smallBytes, fullBytes) = await Task.Run(() => {
                int n = 0;
                long small = 0, full = 0;
                foreach (string file in Directory.GetFiles(folder).Order(StringComparer.Ordinal)) {
                    var kind = FileKinds.Of(file);
                    SKBitmap? picture = null;
                    if (kind == MediaKind.Photo) picture = CoverRender.ReadPicture(file, ffmpeg);
                    else if (kind == MediaKind.Video) {
                        var (exit, output, _) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -ss 3 -i \"" + file + "\" -an -sn -dn -frames:v 1 -c:v bmp -pix_fmt bgr24 -f image2pipe pipe:1", 60000);
                        if (exit == 0 && output.Length > 54) picture = SKBitmap.Decode(output);
                    }
                    if (picture == null) continue;
                    using (picture) {
                        using var opaque = picture.ColorType == SKColorType.Bgra8888 ? picture.Copy() : picture.Copy(SKColorType.Bgra8888);
                        var plan = CoverPlan.From(opaque.Width, opaque.Height, CropFraction.Whole, 0);
                        var whole = CoverPlan.From(opaque.Width, opaque.Height, CropFraction.Whole, 0, Catalog.FullLongest);
                        using var cover = CoverRender.Render(opaque, plan, AdjustValues.None);
                        using var big = CoverRender.Render(opaque, whole, AdjustValues.None);
                        long a = CoverRender.SaveJpeg(cover, Path.Combine(temp, n + "-cover.jpg")), b = CoverRender.SaveJpeg(big, Path.Combine(temp, n + "-full.jpg"), Catalog.FullQuality);
                        Say($"      {opaque.Width}x{opaque.Height}: the thumbnail {a / 1048576.0:F2} MB, the original's size {b / 1048576.0:F2} MB");
                        small += a; full += b; n++;
                    }
                }
                return (n, small, full);
            });
            if (count > 0) Say($"      {count} files: a thumbnail {smallBytes / 1048576.0 / count:F2} MB on average, its picture at the original's size {fullBytes / 1048576.0 / count:F2} MB more; for 1,000: {smallBytes / 1073741824.0 / count * 1000:F2} GB and {(smallBytes + fullBytes) / 1073741824.0 / count * 1000:F2} GB");
        } finally {
            try { Directory.Delete(temp, true); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
    }
}
