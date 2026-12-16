using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The [더 보기] folds, in pictures at 1280 and 960 wide: the album's right-click menu with [더 보기] open, the viewer's
/// controls window folded and unfolded, a settings chapter with its fold closed and opened, the GIF window's text fold,
/// the close-while-working setting and question.
/// </summary>
static class FoldShotsCheck {
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== [더 보기] folds, in pictures ==");
        var made = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (made.Video == null || made.Photo == null) { Fail("no test media"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string video = Path.Combine(room.Media, "영상.mp4"), photo = Path.Combine(room.Media, "사진.jpg");
            await Task.Run(() => { File.Copy(made.Video, video); File.Copy(made.Photo, photo); });
            AppState.UseForChecks(AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight));
            foreach (int width in new[] { 1280, 960 }) {
                const int height = 672;
                // The album's right-click menu, [더 보기] opened.
                var album = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(room.Media))!;
                Place(album, width, height);
                Check(await Until(() => album.Tiles.IsSettled && album.Tiles.Tiles.Count >= 2), $"{width}: the album shows the two files");
                await Settle(album, 600);
                var tile = album.Tiles.Tiles.First(t => t.IsVideo);
                album.MenuForChecks(tile);
                await Task.Delay(500);
                if (MenuFrame.LastForChecks is { } menu) {
                    var more = menu.Items.OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, MenuFrame.MoreText.Now));
                    Check(more != null, $"{width}: the menu ends with [더 보기]");
                    if (more != null) {
                        more.IsSubMenuOpen = true;
                        await Task.Delay(500);
                        if (TopLevel.GetTopLevel(menu) is { } top) await Snap(top, $"fold-{width}-album-menu");
                        if (more.Items.OfType<MenuItem>().FirstOrDefault() is { } inside && TopLevel.GetTopLevel(inside) is { } sub) await Snap(sub, $"fold-{width}-album-menu-more");
                        Check(more.Items.OfType<MenuItem>().Any(i => Equals(i.Header, FolderTexts.MeasureLag.Now)), $"{width}: [이 영상으로 렉 재 보기] is inside");
                    }
                    menu.Close();
                }
                // The close-while-working question, over the album.
                var ask = new CloseWorkWindow(MakeTexts.RunningNow.Format("움짤 2개와 AI 작업 1개"));
                ask.Show(album);
                await Settle(ask, 300);
                await Snap(ask, $"fold-{width}-close-question");
                ask.Close();
                album.Close();

                // The viewer's controls window, folded and unfolded.
                var viewer = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, "영상.mp4", FileKinds.Of(video), new FileInfo(video).Length)], 0, null)!;
                Place(viewer, width, height);
                await Until(() => viewer.Status is { Showing: true, Motion: true }, 10000);
                viewer.OpenControlsForChecks(new PixelPoint(viewer.Position.X + 40, viewer.Position.Y + 30));
                await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                if (viewer.ControlsForChecks is { } controls) {
                    await Settle(viewer, 300);
                    await Snap(controls.WindowForChecks!, $"fold-{width}-controls-closed");
                    // [더 보기 ›] is the right-click menu's last submenu.
                    var moreLine = controls.MenuForChecks.Items.OfType<MenuItem>().LastOrDefault(i => i.IsVisible && i.ItemCount > 0);
                    Check(moreLine != null && controls.LineForChecks("findGaps") is { } gaps && moreLine.Items.Contains(gaps), $"{width}: [구간 분석] is under the menu's [더 보기 ›]");
                    if (moreLine != null) {
                        moreLine.IsSubMenuOpen = true;
                        await Settle(viewer, 300);
                        if (moreLine.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsVisible) is { } inside && TopLevel.GetTopLevel(inside) is { } sub) await Snap(sub, $"fold-{width}-controls-open");
                    }
                    controls.Close();
                }
                // The GIF window: the text fold closed, then opened.
                viewer.Engine!.SetPaused(true);
                TextStyleFold.ForgetForChecks();
                var gif = MovingHere.Open(viewer, room.Catalog, new MovingStart { Path = video, PositionMs = 2300, Part = new AlbumPlayer.Core.Part(1500, 3100) });
                if (await Until(() => gif.ReadyForChecks, 18000)) {
                    await Settle(viewer, 400);
                    Check(!gif.StyleForChecks.IsOpen, $"{width}: [글자 넣기] starts closed");
                    await Snap(viewer, $"fold-{width}-gif-text-closed");
                    gif.StyleForChecks.SetOpen(true);
                    await Settle(viewer, 400);
                    await Snap(viewer, $"fold-{width}-gif-text-open");
                    gif.StyleForChecks.SetOpen(false);
                } else Fail($"{width}: the GIF window did not get ready");
                viewer.Close();
                await Task.Delay(400);

                // Settings: a chapter whose fold is closed, one opened by going to a setting in it, and the new closing setting.
                var options = OptionsWindow.Open(null, "tidy");
                Place(options, width, height);
                await Settle(options, 500);
                await Snap(options, $"fold-{width}-settings-closed");
                options.Go("save.cut", AppSettings.NewSoundEven.Key);
                await Settle(options, 500);
                await Snap(options, $"fold-{width}-settings-open");
                options.Go("queue.make", AppSettings.CloseWhileWorking.Key);
                await Settle(options, 500);
                await Snap(options, $"fold-{width}-settings-close-while-working");
                options.Close();
                await Task.Delay(300);
            }
            Say("pictures in " + OutFolder);
        } finally {
            foreach (var up in FolderWindows.Open_.ToList()) up.Close();
            await NightCheck.Close(room);
        }
    }
}
