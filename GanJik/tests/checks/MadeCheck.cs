using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// New files that stay tied to their original, in the large view: a scene saved, [Save as new file] and a moving
/// picture are tied where they are made; the column at the left shows them, shows one in the view and comes back to
/// the original where it was; one is dragged out as a copy of itself; the menu; a made file that is renamed, sent away
/// and brought back; files of an earlier build tied by their names; and the column at the sizes the person uses.
/// Made-up files in a folder of its own; pictures in out.
/// </summary>
public static class MadeCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== new files tied to their original: the column at the left of the large view ==");
        var media = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (media.Video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        OnlyOwnDrive(catalog, room.Data);
        string bin = Path.Combine(room.Data, "bin");
        Directory.CreateDirectory(bin);
        // (Nothing of a check goes to the person's own Recycle Bin: "sent there" is a folder of the check.)
        catalog.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)), true);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "together");
        var dragged = new List<(IReadOnlyList<string> Paths, uint Allowed)>();
        ViewerWindow.MadeDragForChecks = (paths, allowed) => dragged.Add((paths, allowed));
        try {
            string video = Path.Combine(room.Media, "강아지 산책.mp4"), photo = Path.Combine(room.Media, "사진.jpg"), edits = Path.Combine(room.Media, NewFiles.SubfolderName);
            await Task.Run(() => { File.Copy(media.Video, video); File.Copy(media.Photo, photo); });
            await catalog.AddFolder(room.Media);
            await Until(() => catalog.Listings.Find(room.Media) is { Files.Count: 2 });
            ViewerWindow Open(string path, int w = 1280, int h = 672) {
                var v = ViewerWindows.Open(catalog, [new ViewerItem(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length)], 0, null)!;
                Place(v, w, h);
                return v;
            }
            async Task CloseView(ViewerWindow v) { v.Close(); await Until(() => !ViewerWindows.Open_.Contains(v), 5000); }
            int Tied() => catalog.Model.Made.All.Count(m => m.Tied);

            // ----- nothing made yet: no column, and the video area is as wide as before
            var view = Open(video);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            await Until(() => view.Status.PositionMs > 600, 6000);
            Check(!view.MadeForChecks.IsVisible, "with nothing made from the file, there is no column at the left");
            double plain = view.Video.Bounds.Width;

            // ----- the three ways a file is made, each tied where it is made
            view.Engine!.SetPaused(true);
            await Task.Delay(200);
            double sceneAt = view.Status.PositionMs;
            view.Run("saveJpg");
            Check(await Until(() => Tied() == 1), "a scene saved with its key is tied to the video");
            var newFile = await catalog.SaveNewFile(new CoverDraft { Path = photo });
            Check(newFile.File != null && await Until(() => Tied() == 2), "[Save as new file] of the photo is tied to the photo");
            view.Run("partCycle");
            view.Engine.SetPaused(false);
            await Until(() => view.Status.PositionMs > sceneAt + 1200, 6000);
            view.Run("partCycle");
            await Until(() => view.Status is { PartStartMs: not null, PartEndMs: not null }, 3000);
            // (At first what is made waits until the video is closed: here it goes once the video is paused.)
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
            view.Run("saveGif");
            await Task.Delay(300);
            view.Engine.SetPaused(true);
            Check(await Until(() => Tied() == 3, 60000), "a part saved as a moving picture with its key is tied too");
            // (The part's mark is cleared: a part that repeats would bring the video back to its start further down.)
            view.Run("partCycle");
            await Until(() => view.Status is { PartStartMs: null, PartEndMs: null }, 3000);
            var rows = catalog.Model.Made.All.OrderBy(m => m.Id).ToList();
            Check(rows.Select(m => m.How).SequenceEqual([MadeHow.SceneKey, MadeHow.NewFile, MadeHow.MovingKey]) && rows.Select(m => m.Kind).SequenceEqual([MadeKind.Picture, MadeKind.Picture, MadeKind.Moving]),
                "each row says where it was made and what kind it is: " + string.Join(", ", rows.Select(m => m.How + "/" + m.Kind)));
            Check(Math.Abs(rows[0].SceneMs!.Value - sceneAt) < 60 && rows[1].SceneMs == null && rows[2].EndMs > rows[2].SceneMs, "and the scene it was made at");
            Check(catalog.MadeOf(video).Count == 2 && catalog.MadeOf(photo).Count == 1, "two are the video's, one is the photo's");
            Check(catalog.Model.Covers.Count() == 0 && catalog.Model.Shelf.Length == 1, "no thumbnail was made by any of it, and no folder was added");
            view.Engine.SetPaused(true);

            // ----- the column
            var column = view.MadeForChecks;
            Check(await Until(() => column.IsVisible && column.CountForChecks == 2, 5000), "the column at the left shows the video's two files");
            await Settle(view, 300);
            double expectedWidth = view.MadeRoomForChecks ? MadeStrip.StripWidth : MadeStrip.FoldedWidth;
            Check(Math.Abs(column.Bounds.Width - expectedWidth) < 0.5 && column.FoldedForChecks == !view.MadeRoomForChecks,
                $"the column starts at the width available beside the controls ({column.Bounds.Width:0})");
            if (column.FoldedForChecks) { column.FoldForChecks(false); await Settle(view, 300); }
            Check(view.Video.Bounds.Width < plain, "the video gave it its room");
            Check(await Until(() => column.CountForChecks == 2 && Enumerable.Range(0, 2).All(column.HasPictureForChecks), 15000), "each has its small picture (the tile's own)");
            await Settle(view, 300);
            await Snap(view, "65-column-ko-1280");
            var files = column.FilesForChecks;
            Say("      " + string.Join("  |  ", files.Select(f => f.Mark + " " + (f.Row.SceneMs is { } ms ? TimeText.Length(ms) : "") + " " + f.Name)));

            // ----- a click shows the file in the view; back, the original is where it was, with what was set on it
            view.Run("brightnessUp");
            view.Run("turnRight");
            await Task.Delay(300);
            int turnBefore = view.Status.Turn;
            var lookBefore = view.Status.Adjust;
            double before = view.Status.PositionMs;
            int jpg = files.ToList().FindIndex(f => f.Row.How == MadeHow.SceneKey), moving = files.ToList().FindIndex(f => f.Row.Kind == MadeKind.Moving);
            column.ChooseForChecks(jpg);
            Check(await Until(() => view.Status is { Showing: true, MadeView: not null, Motion: false } && PathText.Same(view.Status.MadeView, files[jpg].Path!), 8000), "a click on the JPG shows it in the view");
            Check(view.Status.Item?.Path == video && column.MarkedForChecks == files[jpg].Row.Id && column.CountForChecks == 2, "the column stays, with that file marked");
            Check(await Until(() => view.Engine.SourceOfferForChecks, 3000), "the corner offers the way back to that scene of the original");
            await Settle(view, 400);
            await Snap(view, "65-made-jpg-on");
            column.ChooseForChecks(moving);
            Check(await Until(() => view.Status is { Showing: true, MadeView: not null, Motion: true } && PathText.Same(view.Status.MadeView, files[moving].Path!), 10000), "a click on the moving picture plays it in the view");
            await Until(() => view.Status.PositionMs > 300, 4000);
            await Settle(view, 300);
            await Snap(view, "65-made-moving-on");
            view.ToggleCoverForChecks();   // [Show the original] of the column of thumbnails does the same as this column's own
            Check(await Until(() => view.Status is { Showing: true, MadeView: null, Motion: true }, 8000), "[Show the original]: the video is back");
            await Task.Delay(300);
            Check(Math.Abs(view.Status.PositionMs - before) < 400, $"where it was ({before:0} → {view.Status.PositionMs:0} ms)");
            Check(view.Status.Adjust.Equals(lookBefore), "with the brightness that was set on it");
            Check(turnBefore != 0 && view.Status.Turn == turnBefore, $"and turned as it was ({turnBefore}° → {view.Status.Turn}°)");
            // The way back at the made file's own scene.
            column.ChooseForChecks(jpg);
            await Until(() => view.Status is { Showing: true, MadeView: not null }, 8000);
            view.GoToSourceForChecks();
            Check(await Until(() => view.Status is { Showing: true, MadeView: null } && Math.Abs(view.Status.PositionMs - files[jpg].Row.SceneMs!.Value) < 400, 8000), "[Go to that scene of the original]: the video, at the scene the JPG was saved at");
            Check(!view.Engine.SourceOfferForChecks || await Until(() => !view.Engine.SourceOfferForChecks, 2000), "with the original on, the corner offers nothing");

            // ----- dragging one out: the file itself, as a copy only
            column.DragForChecks(moving);
            Check(dragged.Count == 1 && dragged[0].Paths.SequenceEqual([files[moving].Path!]) && dragged[0].Allowed == OleDrag.Copy, "dragged out, the moving picture itself goes, to be copied only");
            var handed = OleDrag.FilesOf(new OleDrag.FileData([files[moving].Path!]));
            Check(handed != null && System.Text.Encoding.Unicode.GetString(handed).Contains(files[moving].Path!, StringComparison.Ordinal), "what another program reads is that path");

            // ----- the menu
            column.MenuForChecks(jpg);
            var menu = view.LastMadeMenuForChecks!;
            Check(menu.Where(e => e.Label.Length > 0).Select(e => e.Label).SequenceEqual([MadeTexts.MenuCopy.Now, MadeTexts.MenuShow.Now, WorkTexts.ShareWindows.Now, MadeTexts.MenuSource.Now, MadeTexts.MenuRecycle.Now, MadeTexts.MenuDetach.Now]),
                "the menu: " + string.Join(" / ", menu.Where(e => e.Label.Length > 0).Select(e => e.Label)));
            Check(menu.Where(e => e.Label.Length > 0).All(e => e.About is { Length: > 0 }), "every line says what it does");
            await Settle(view, 300);
            if (AlbumPlayer.App.Shell.MenuFrame.LastForChecks is { } popup) { await SnapMenu(popup, "65-menu-ko"); popup.Close(); }
            // Taken off, and put back with [Undo].
            menu.First(e => e.Label == MadeTexts.MenuDetach.Now).Run!();
            Check(await Until(() => column.CountForChecks == 1 && Tied() == 2, 4000) && File.Exists(files[jpg].Path!), "[Take it off this original]: out of the column, and the file is where it was");
            Check(column.OfferForChecks.Words.Length > 0, "an [Undo] is offered under the files: " + column.OfferForChecks.Words);
            await Settle(view, 200);
            await Snap(view, "65-detached-undo");
            column.OfferForChecks.Button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Check(await Until(() => column.CountForChecks == 2 && Tied() == 3, 4000), "[Undo]: it is tied again");

            // ----- a made file renamed by another program is followed; sent to the bin it leaves the column; brought back it is there again
            string renamed = Path.Combine(edits, "이름 바꾼 움짤" + Path.GetExtension(files[moving].Path!));
            await Task.Run(() => File.Move(files[moving].Path!, renamed));
            catalog.Open(edits, fresh: true);
            Check(await Until(() => column.FilesForChecks.Any(f => f.Path != null && PathText.Same(f.Path, renamed)), 8000), "renamed in File Explorer, the moving picture is still in the column, under its new name");
            column.MenuForChecks(jpg);
            AlbumPlayer.App.Shell.MenuFrame.LastForChecks?.Close();
            var send = view.LastMadeMenuForChecks!.First(e => e.Label == MadeTexts.MenuRecycle.Now).Run!;
            string saved = files[jpg].Path!;
            await Task.Run(() => { File.Move(saved, saved + ".old"); File.Copy(saved + ".old", saved); });
            send();
            Check(await Until(() => view.Engine!.NoteForChecks?.Contains(FileTexts.DifferentFile.Now) == true, 8000) &&
                File.Exists(saved) && !File.Exists(Path.Combine(bin, Path.GetFileName(saved))), "a replacement of the same name stays out of the bin");
            await Task.Run(() => { File.Move(saved, saved + ".other"); File.Move(saved + ".old", saved); });
            send();
            // (A file in the Recycle Bin leaves the column rather than stand in it as a gray tile; brought back it comes back.)
            Check(await Until(() => column.CountForChecks == 1 && column.FilesForChecks.All(f => f.Usable), 8000) && !File.Exists(files[jpg].Path!) && File.Exists(video),
                $"[Send to the Recycle Bin]: only that file went, and it leaves the column (pale {column.FilesForChecks.Count(f => !f.Usable)}; {string.Join(" | ", column.FilesForChecks.Select(f => f.Name + (f.Usable ? "" : f.Away ? " away" : " gone")))}, the file is there {File.Exists(files[jpg].Path!)}, the corner \"{view.Engine!.NoteForChecks}\")");
            await Settle(view, 300);
            await Snap(view, "65-one-in-the-bin");
            await Task.Run(() => File.Move(Path.Combine(bin, Path.GetFileName(files[jpg].Path!)), files[jpg].Path!));
            catalog.Open(edits, fresh: true);
            Check(await Until(() => column.CountForChecks == 2 && column.FilesForChecks.All(f => f.Usable), 8000), "restored, it is whole in the column again (the same tie)");

            // ----- a moving picture moves while the mouse is on it, not while the video plays
            int at = column.FilesForChecks.ToList().FindIndex(f => f.Row.Kind == MadeKind.Moving);
            view.Engine.SetPaused(false);
            await Until(() => catalog.Playing.Busy, 3000);
            column.HoverForChecks(at);
            await Task.Delay(900);
            Check(column.MovingShownForChecks == 0, "while the video plays, the moving picture in the column does not move");
            column.HoverForChecks(-1);
            view.Engine.SetPaused(true);
            await Until(() => !catalog.Playing.Busy, 3000);
            column.HoverForChecks(at);
            Check(await Until(() => column.MovingShownForChecks > 2, 8000), $"paused, it moves under the mouse ({column.MovingShownForChecks} pictures)");
            column.HoverForChecks(-1);

            // ----- folding is remembered; where room is short the column starts folded
            column.FoldForChecks(true);
            await Settle(view, 300);
            Check(column.FoldedForChecks && Math.Abs(column.Bounds.Width - MadeStrip.FoldedWidth) < 0.5 && AppState.Settings.UiFlag("madeFolded"), $"folded: a narrow column ({column.Bounds.Width:0}), and it is remembered");
            await Snap(view, "65-folded-ko-1280");
            column.FoldForChecks(false);
            await Settle(view, 300);
            Check(!column.FoldedForChecks && !AppState.Settings.UiFlag("madeFolded"), "opened again");
            // A thumbnail, so the column at the right is there too.
            view.Run("makeCover");
            Check(await Until(() => catalog.Model.Covers.Any(), 15000), "a thumbnail of the same video (the column at the right)");
            await Until(() => view.StripForChecks.IsVisible, 5000);
            await CloseView(view);
            foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
                AppState.Change(AppSettings.Language, language);
                string tag = language == AppSettings.LanguageKorean ? "ko" : "en";
                foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 672) }) {
                    var v = Open(video, w, h);
                    await Until(() => v.Status is { Showing: true, Motion: true }, 10000);
                    await Until(() => v.MadeForChecks.IsVisible, 5000);
                    v.Engine!.SetPaused(true);
                    await Settle(v, 500);
                    var size = v.Video.Host!.Size();
                    v.Engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 3, size.Height - 12));
                    await Until(() => !v.Engine.PlaceOf(OsdHit.Close).IsEmpty, 2000);
                    await Task.Delay(300);
                    var e = v.Engine;
                    string bar = string.Join(" ", new[] { OsdHit.Play, OsdHit.Mute, OsdHit.Volume, OsdHit.Album, OsdHit.CoverWindow, OsdHit.SetCover, OsdHit.Controls, OsdHit.Close }.Where(hit => !e.PlaceOf(hit).IsEmpty));
                    Say($"      {tag} {w}x{h}: the left column {(v.MadeForChecks.FoldedForChecks ? "folded" : "open")} (room for it: {v.MadeRoomForChecks}), the video {size.Width} px wide; in the bar: {bar}");
                    Check(v.MadeForChecks.FoldedForChecks == !v.MadeRoomForChecks, $"{tag} {w}: it is open exactly where the bar keeps everything with it open");
                    await Snap(v, $"65-both-{tag}-{w}");
                    await CloseView(v);
                }
            }
            AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
            AppState.Change(AppSettings.Theme, AppSettings.ThemeDark);
            {
                var v = Open(video);
                await Until(() => v.Status is { Showing: true, Motion: true }, 10000);
                await Until(() => v.MadeForChecks.IsVisible && v.MadeForChecks.CountForChecks == 2 && Enumerable.Range(0, 2).All(v.MadeForChecks.HasPictureForChecks), 8000);
                v.Engine!.SetPaused(true);
                await Settle(v, 500);
                await Snap(v, "65-both-ko-1280-dark");
                await CloseView(v);
            }
            {
                // Full screen: both columns lie in the black beside the picture, while the mouse moves (an upright video has the room).
                string upright = Path.Combine(room.Media, "세로 영상.mp4");
                var tall = await Task.Run(() => TestMedia.Video("clip-upright-8.mp4", 720, 1280, 30, 8));
                if (tall == null) { Fail("no upright test video"); return; }
                await Task.Run(() => File.Copy(tall, upright));
                var v = Open(upright);
                await Until(() => v.Status is { Showing: true, Motion: true }, 10000);
                await Until(() => v.Status.PositionMs > 500, 6000);
                v.Engine!.SetPaused(true);
                await Task.Delay(200);
                int tiedBefore = Tied();
                v.Run("saveJpg");
                v.Run("makeCover");
                await Until(() => Tied() == tiedBefore + 1 && catalog.Model.Covers.Count() == 2, 15000);
                await Until(() => v.MadeForChecks.IsVisible && v.StripForChecks.IsVisible, 5000);
                await Settle(v, 400);
                await Snap(v, "65-upright-ko-1280-dark");
                v.ToggleFullScreen();
                await Until(() => v.IsFullScreen, 3000);
                await Settle(v, 600);
                var size = v.Video.Host!.Size();
                v.Engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2, size.Height / 2));
                v.Engine.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 2 + 9, size.Height / 2 + 9));
                v.WakeFloatForChecks(size.Width / 2 + 9, size.Height / 2 + 9);
                await Task.Delay(600);
                await Until(() => v.FloatingMadeForChecks is { IsVisible: true }, 3000);
                Check(v.FloatingMadeForChecks is { IsVisible: true, CountForChecks: 1 }, $"full screen: the column lies in the black at the left of the picture (the video area is {size.Width}x{size.Height})");
                if (TopLevel.GetTopLevel(v.FloatingMadeForChecks!) is { } floating) await Snap(floating, "65-full-screen-left-column");
                await Snap(v, "65-full-screen");
                v.ToggleFullScreen();
                await CloseView(v);
            }
            AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
            {
                string original = Path.Combine(room.Media, "휴지통 시험.jpg");
                await Task.Run(() => File.Copy(media.Photo, original));
                var v = Open(original);
                try {
                    if (Check(await Until(() => v.Status is { Showing: true, OpenedFile: { IsCompletedSuccessfully: true, Result: not null } }, 10000),
                        "the viewer identified the open photo")) {
                        await Task.Run(() => { File.Move(original, original + ".old"); File.Copy(original + ".old", original); });
                        v.Run("recycle");
                        Check(await Until(() => v.Engine!.NoteForChecks?.Contains(FileTexts.DifferentFile.Now) == true, 8000)
                            && File.Exists(original) && !File.Exists(Path.Combine(bin, Path.GetFileName(original))),
                            "Delete in the viewer refuses a namesake of the photo on screen");
                        await Task.Run(() => { File.Move(original, original + ".other"); File.Move(original + ".old", original); });
                        v.Run("recycle");
                        Check(await Until(() => !File.Exists(original) && File.Exists(Path.Combine(bin, Path.GetFileName(original))), 8000),
                            "Delete in the viewer sends the original to the simulated bin");
                    }
                } finally { if (ViewerWindows.Open_.Contains(v)) await CloseView(v); }
            }

            // ----- a made file opened by itself: the way to its original, at its scene
            {
                var jpgNow = catalog.MadeOf(video).First(f => f.Row.How == MadeHow.SceneKey);
                var v = Open(jpgNow.Path!);
                await Until(() => v.Status is { Showing: true }, 8000);
                Check(await Until(() => v.Engine!.SourceOfferForChecks, 3000) && v.Status.HasSource, "a made file opened by itself: the corner and the controls window offer the way to its original");
                await Settle(v, 300);
                var size = v.Video.Host!.Size();
                v.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, size.Width / 3, size.Height - 12));
                await Task.Delay(500);
                await Snap(v, "65-made-opened-by-itself");
                v.GoToSourceForChecks();
                Check(await Until(() => v.Status is { Showing: true, Motion: true } && PathText.Same(v.Status.Item?.Path ?? "", video) && Math.Abs(v.Status.PositionMs - jpgNow.Row.SceneMs!.Value) < 600, 10000), "it opens the video here, at that scene");
                await CloseView(v);
            }

            // ----- files of an earlier build are tied by their names, only when it is certain
            string old = Path.Combine(room.Media, "옛 영상.mp4"), one = Path.Combine(room.Media, "둘.mp4"), two = Path.Combine(room.Media, "둘.mkv");
            await Task.Run(() => {
                File.Copy(media.Video, old);
                File.Copy(media.Video, one);
                File.Copy(media.Video, two);
                File.Copy(media.Photo, Path.Combine(edits, "옛 영상_00-00-03.000.jpg"));
                File.Copy(media.Photo, Path.Combine(edits, "둘_00-00-01.000.jpg"));
                File.Copy(media.Photo, Path.Combine(edits, "사진_편집 (7).jpg"));
                // Beside the original it may be any program's.
                File.Copy(media.Photo, Path.Combine(room.Media, "사진_편집.jpg"));
            });
            int beforeTies = catalog.Model.Made.Count;
            catalog.Open(room.Media, fresh: true);
            await Until(() => catalog.Listings.Find(room.Media) is { Files.Count: 6 }, 8000);
            catalog.Open(edits, fresh: true);
            Check(await Until(() => catalog.Model.Made.Count == beforeTies + 2, 10000), "two files of an earlier build were tied by their names");
            await Task.Delay(1500);
            var found = catalog.Model.Made.All.Where(m => m.How == MadeHow.FoundByName).ToList();
            Check(found.Count == 2 && catalog.MadeOf(old).Count == 1 && catalog.MadeOf(old)[0].Row.SceneMs == 3000 && catalog.MadeOf(photo).Count == 2, "the scene's JPG to the video of its name in the folder above, the photo's new file to the photo of its name there");
            Check(!catalog.Model.Made.All.Any(m => catalog.Model.Item(m.ItemId) is { } i && PathText.Same(catalog.Model.PathOf(i) ?? "", Path.Combine(room.Media, "사진_편집.jpg"))), "the one beside the photo, whose name any program gives, was tied to nothing");
            Check(catalog.MadeOf(one).Count == 0 && catalog.MadeOf(two).Count == 0 && catalog.Model.Made.Count == beforeTies + 2, "with two videos of the name, nothing was tied");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            ViewerWindow.MadeDragForChecks = null;
            ViewerSetup.NewFilesFolderForChecks = null;
            foreach (var v in ViewerWindows.Open_.ToArray()) v.Close();
            await Until(() => ViewerWindows.Open_.Count == 0, 5000);
            await NightCheck.Close(room);
        }
    }

    /// <summary>
    /// A tile dragged out of the album: another program is handed the thumbnail's picture under the
    /// original's name and the moving pictures made from that original; a folder of the program still takes the original;
    /// the four choices of the setting; a tile without a thumbnail; the marks on a tile, and one of them pulled away.
    /// </summary>
    public static async Task Tiles() {
        Say("== a tile dragged out hands over its thumbnail and its moving pictures ==");
        var media = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (media.Video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        OnlyOwnDrive(catalog, room.Data);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "together");
        IReadOnlyList<string>? inApp = null;
        AlbumPlayer.App.Windows.FolderWindow.DragForChecks = paths => inApp = paths;
        try {
            string video = Path.Combine(room.Media, "강아지 산책.mp4"), photo = Path.Combine(room.Media, "사진.jpg");
            await Task.Run(() => { File.Copy(media.Video, video); File.Copy(media.Photo, photo); });
            await catalog.AddFolder(room.Media);
            await Until(() => catalog.Listings.Find(room.Media) is { Files.Count: 2 });
            int Tied() => catalog.Model.Made.All.Count(m => m.Tied);
            // (At first what is made waits until the video is closed: here it goes once the video is paused.)
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
            // A thumbnail, a saved scene and a moving picture near the beginning; later a second thumbnail and moving picture far from it.
            var view = ViewerWindows.Open(catalog, [new ViewerItem(video, Path.GetFileName(video), FileKinds.Of(video), new FileInfo(video).Length)], 0, null)!;
            Place(view, 1280, 672);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            async Task MakeAt(double ms, bool jpg) {
                view.Engine!.SetPaused(false);
                await Until(() => view.Status.PositionMs > ms, 20000);
                view.Engine.SetPaused(true);
                await Task.Delay(200);
                int covers = catalog.Model.Covers.Count(), tied = Tied();
                view.Run("makeCover");
                await Until(() => catalog.Model.Covers.Count() == covers + 1, 15000);
                if (jpg) { view.Run("saveJpg"); await Until(() => Tied() == tied + 1, 8000); tied++; }
                view.Run("partCycle");
                view.Engine.SetPaused(false);
                await Until(() => view.Status.PositionMs > ms + 1200, 8000);
                view.Run("partCycle");
                await Until(() => view.Status is { PartStartMs: not null, PartEndMs: not null }, 3000);
                view.Run("saveGif");
                await Task.Delay(300);
                view.Engine.SetPaused(true);
                await Until(() => Tied() == tied + 1, 60000);
                view.Run("partCycle");
            }
            await MakeAt(600, jpg: true);
            Check(catalog.Model.Covers.Count() == 1 && Tied() == 2, "a thumbnail, a saved scene and a moving picture of one video");
            var folder = AlbumPlayer.App.Windows.FolderWindows.Open(AlbumPlayer.Core.Place.Folder(room.Media))!;
            Place(folder, 1280, 672);
            await Until(() => folder.Tiles.Tiles.Count == 2 && folder.Tiles.Tiles.Any(t => t.Cover != null), 8000);
            await Settle(folder, 600);
            Tile Covered(int nth = 0) => folder.Tiles.Tiles.Where(t => t.Cover != null).ElementAt(nth);
            Tile plain = folder.Tiles.Tiles.First(t => t.Cover == null);
            var made = catalog.MadeOf(video);
            string webp = made.First(f => f.Row.Kind == MadeKind.Moving).Path!, jpgFile = made.First(f => f.Row.Kind == MadeKind.Picture).Path!;

            async Task<IReadOnlyList<string>> Drag(Tile tile) {
                inApp = null;
                folder.Tiles.DragForChecks(tile);
                // (The drag begins in that very call; what another program is handed is made once the pointer is outside.)
                Check(inApp != null && folder.LastComingForChecks is not { Begun: true }, "the drag begins at once, and nothing is copied yet");
                if (folder.LastComingForChecks is not { } coming) return inApp ?? [];
                coming.Begin();
                await Until(() => coming.Ready, 5000);
                return coming.Files ?? [];
            }
            string Names(IEnumerable<string> paths) => string.Join(", ", paths.Select(Path.GetFileName));

            // The first value sends just the thumbnail to other programs.
            var handed = await Drag(Covered());
            Check(inApp != null && inApp.SequenceEqual([video]), "a folder of the program is still handed the original: " + Names(inApp ?? []));
            Check(handed.Count == 1 && Path.GetFileName(handed[0]) == "강아지 산책.jpg", "another program: just the thumbnail under the original name: " + Names(handed));
            // (The picture handed over is made from the original at full size, not the thumbnail's own small file.)
            Check(File.Exists(handed[0]) && PathText.IsUnder(handed[0], room.Paths.WorkDir) && !PathText.Same(handed[0], room.Paths.CoverFile(Covered().Cover!.Id, Covered().Cover!.Revision)),
                "the thumbnail is a copy in the program's own working folder; its own file is not handed out");
            Check(!handed.Any(p => PathText.Same(p, video)) && !handed.Any(p => PathText.Same(p, jpgFile)), "the original is not among them, nor the saved scene");
            var bytes = OleDrag.FilesOf(new OleDrag.FileData(handed));
            Check(bytes != null && System.Text.Encoding.Unicode.GetString(bytes).Contains("강아지 산책.jpg", StringComparison.Ordinal), "what Windows hands over holds those paths");
            // An automatic tile cannot leak an original in thumbnail-only mode.
            var plainHanded = await Drag(plain);
            Check(plainHanded.Count == 0 && inApp!.SequenceEqual([photo]), "a tile without a thumbnail only hands the original to an album");
            // The other choices.
            AppState.Change(AppSettings.DragOut, AppSettings.DragCover);
            handed = await Drag(Covered());
            Check(handed.Count == 1 && Path.GetFileName(handed[0]) == "강아지 산책.jpg" && inApp!.SequenceEqual([video]), "[The thumbnail only]: " + Names(handed));
            AppState.Change(AppSettings.DragOut, AppSettings.DragAll);
            handed = await Drag(Covered());
            Check(handed.Count == 3 && PathText.Same(handed[2], video) && PathText.Same(handed[1], webp), "[All of them]: " + Names(handed));
            AppState.Change(AppSettings.DragOut, AppSettings.DragOriginal);
            handed = await Drag(Covered());
            Check(handed.SequenceEqual([video]) && inApp!.SequenceEqual([video]), "[The original]: " + Names(handed));
            AppState.Change(AppSettings.DragOut, AppSettings.DragCoverAndMoving);

            // ----- the marks on the tile, and one of them pulled away
            var marks = folder.Tiles.MadeMarksForChecks(Covered());
            Check(marks.SequenceEqual(["jpg", "webp"]), "the tile's marks for what was made from its file: " + string.Join(" ", marks));
            int index = folder.Tiles.Tiles.ToList().IndexOf(Covered());
            var box = folder.Tiles.MarkBoxForChecks(index, 1);
            Check(box.Width > 0 && folder.Tiles.MarkAtForChecks(index, box.Center) == "webp" && folder.Tiles.MarkAtForChecks(index, new Avalonia.Point(box.Right + 40, box.Y - 40)) == null,
                $"the mouse finds the mark where it is drawn ({box.X:0},{box.Y:0} {box.Width:0}x{box.Height:0})");
            folder.Tiles.MarkDragForChecks(Covered(), "webp");
            Check(folder.LastMarkDragForChecks is { Count: 1 } one && PathText.Same(one[0], webp), "the mark pulled away: only that file goes");
            folder.Tiles.MarkDragForChecks(Covered(), "jpg");
            Check(folder.LastMarkDragForChecks is { Count: 1 } other && PathText.Same(other[0], jpgFile), "and the saved scene by its own mark");
            await Settle(folder, 400);
            await Snap(folder, "306-marks-ko-1280");
            AppState.Change(AppSettings.MadeMarks, "0");
            await Settle(folder, 200);
            Check(folder.Tiles.MadeMarksForChecks(Covered()).Length == 0, "turned off in the settings, no marks");
            await Snap(folder, "306-marks-off");
            AppState.Change(AppSettings.MadeMarks, "1");

            // ----- where the new files show in the album (the setting), and the words beside the count
            string editsFolder = Path.GetDirectoryName(webp)!;
            folder.Go(AlbumPlayer.Core.Place.Folder(editsFolder));
            Check(await Until(() => folder.View.Place.Path == editsFolder && folder.Tiles.Tiles.Count == 2 && folder.View.HiddenMade == 0, 8000), "their own folder opened: both new files show, as any file");
            folder.Go(AlbumPlayer.Core.Place.Uncovered);
            Check(await Until(() => folder.View.Place.Kind == PlaceKind.Uncovered && !folder.View.Busy && folder.View.HiddenMade == 2, 8000) && folder.Tiles.Tiles.All(t => PathText.Same(t.Path, photo)),
                $"the no-thumbnail collection leaves the two out (first value): {folder.Tiles.Tiles.Count} tile, {folder.View.HiddenMade} left out");
            await Settle(folder, 500);
            Check((folder.CountText.Text ?? "").Contains(MadeTexts.HiddenCount.Format(2), StringComparison.Ordinal), "the bar says so beside the count: " + folder.CountText.Text);
            await Snap(folder, "65-not-shown-count");
            AppState.Change(AppSettings.MadeShown, AppSettings.MadeShownEverywhere);
            Check(await Until(() => folder.View.HiddenMade == 0 && folder.Tiles.Tiles.Count == 3, 8000), "[Show them everywhere]: they are in that collection too");
            AppState.Change(AppSettings.MadeShown, AppSettings.MadeShownFolders);
            folder.Go(AlbumPlayer.Core.Place.Everything);
            Check(await Until(() => folder.View.Place.Kind == PlaceKind.Everything && !folder.View.Busy && folder.View.HiddenMade == 2, 8000) && folder.Tiles.Tiles.Select(t => t.Path).Distinct().Count() == 2,
                "[Leave them out where folders are gathered]: Everything has the two originals only");
            AppState.Change(AppSettings.MadeShown, AppSettings.MadeShownCustom);
            AppState.Change(AppSettings.MadeInEverything, AppSettings.MadeMoving);
            Check(await Until(() => folder.View.HiddenMade == 1 && folder.Tiles.Tiles.Any(t => PathText.Same(t.Path, webp)) && !folder.Tiles.Tiles.Any(t => PathText.Same(t.Path, jpgFile)), 8000),
                "[I choose place by place], Everything: GIFs only");
            AppState.Change(AppSettings.MadeShown, AppSettings.MadeShownNotUncovered);
            folder.Go(AlbumPlayer.Core.Place.Folder(room.Media));
            await Until(() => folder.View.Place.Path == room.Media && folder.Tiles.Tiles.Count == 2 && folder.Tiles.Tiles.Any(t => t.Cover != null), 8000);
            await Settle(folder, 400);

            // ----- two thumbnails of one video: each moving picture goes with the nearer one
            await MakeAt(9000, jpg: false);
            view.Close();
            await Until(() => !ViewerWindows.Open_.Contains(view), 5000);
            await Until(() => folder.Tiles.Tiles.Count(t => t.Cover != null) == 2, 8000);
            await Settle(folder, 600);
            var first = await Drag(Covered(0));
            var second = await Drag(Covered(1));
            Check(first.Count == 2 && second.Count == 2 && !PathText.Same(first[1], second[1]) && PathText.Same(first[1], webp), "with two thumbnails, each tile hands over its own and the moving picture nearer to it: " + Names(first) + " | " + Names(second));
            folder.Tiles.SelectForChecks(folder.Tiles.Tiles.ToList().IndexOf(Covered(0)), folder.Tiles.Tiles.ToList().IndexOf(Covered(1)));
            var both = await Drag(Covered(0));
            Check(both.Count == 4 && inApp!.SequenceEqual([video]), "both tiles chosen: both thumbnails and both moving pictures, and for a folder of the program the one original: " + Names(both));
            Check(folder.Tiles.MadeMarksForChecks(Covered(0)).SequenceEqual(["jpg", "webp"]) && folder.Tiles.MadeMarksForChecks(Covered(1)).SequenceEqual(["webp"]), "and each tile marks what goes with it");
            await Settle(folder, 400);
            await Snap(folder, "306-two-thumbnails");
            folder.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            AlbumPlayer.App.Windows.FolderWindow.DragForChecks = null;
            ViewerSetup.NewFilesFolderForChecks = null;
            foreach (var v in ViewerWindows.Open_.ToArray()) v.Close();
            await Until(() => ViewerWindows.Open_.Count == 0, 5000);
            foreach (var w in AlbumPlayer.App.Windows.FolderWindows.Open_.ToArray()) w.Close();
            await NightCheck.Close(room);
        }
    }

    // Only the drive the check's own folder is on is ever asked for anything: no other drive of this PC is named in a
    // picture or woken (the folder tree would ask every drive for its name).
    internal static void OnlyOwnDrive(Catalog catalog, string folder) {
        string letter = folder[..1].ToUpperInvariant();
        catalog.DriveLetters = () => [letter];
        catalog.DriveSignature = () => letter;
        catalog.ReadDrive = asked => string.Equals(asked, letter, StringComparison.OrdinalIgnoreCase) ? Volumes.Read(letter) : null;
        catalog.ReadDrives = answered => Task.Run(() => { if (Volumes.Read(letter) is { } drive) answered(drive); });
        catalog.ReadDevices = () => [];
    }

    // A menu is a window of its own: what Windows draws for it.
    static async Task SnapMenu(ContextMenu menu, string name) {
        if (TopLevel.GetTopLevel(menu) is { } top) await Snap(top, name);
    }
}
