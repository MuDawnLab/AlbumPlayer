using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// [Move the original to the Recycle Bin], the first button of the controls window: wherever the window is asked
/// for it does not come up under the pointer, and pressed again and again in a shuffled folder it goes through the
/// files in the shuffled order. Copies of made-up files in a temporary folder; the bin is a folder too.
/// </summary>
public static class RecycleTopCheck {
    static Task<bool> Until(Func<bool> done, int ms = 10000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== the Recycle Bin button on top of the controls window ==");
        var videos = await Task.Run(TestMedia.Videos);
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "recycletop-" + Guid.NewGuid().ToString("N")[..10]);
        string data = Path.Combine(root, "data"), media = Path.Combine(root, "섞을 것"), bin = Path.Combine(root, "휴지통 흉내");
        await Task.Run(() => {
            Directory.CreateDirectory(media);
            Directory.CreateDirectory(bin);
            string photo = TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3);
            for (int i = 1; i <= 4; i++) {
                File.Copy(videos[i % 2], Path.Combine(media, $"영상 {i}.mp4"));
                File.Copy(photo, Path.Combine(media, $"사진 {i}.jpg"));
            }
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        FolderWindow? folder = null;
        try {
            catalog.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)));
            folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(media));
            folder.Show();
            await Settle(folder, 400);
            await Until(() => folder.View.Result.Tiles.Count == 8);
            folder.View.SetQuery(folder.View.Query with { ShuffleSeed = 7 });
            await Until(() => !folder.View.Busy && folder.View.Result.Tiles.Count == 8);
            await Task.Delay(300);
            var order = folder.View.Result.Tiles.Select(t => t.Path).ToList();
            var items = folder.View.Result.Tiles.Select(t => new ViewerItem(t.Path, t.Name, t.File.Kind, t.File.Size)).ToList();
            bool shuffled = !order.SequenceEqual(order.Order(StringComparer.OrdinalIgnoreCase));
            var viewer = ViewerWindows.Open(catalog, items, 0, folder)!;
            Harness.Place(viewer, 1138, 663);
            await Until(() => viewer.Status is { Showing: true, Index: 0 });
            await Task.Delay(500);

            // ----- where it comes up: corners, edges and a grid of places of every monitor -----
            // (Above it is only the top line: [Make a GIF], [Throw this part away] and [This part only, as a new file].)
            string[] topRow = ["movingWindow", "removePart", "cutPart"];
            int places = 0, under = 0, wrongTop = 0;
            string firstBad = "";
            foreach (var screen in viewer.Screens.All) {
                var work = screen.WorkingArea;
                foreach (double fx in new[] { 0, 0.02, 0.5, 0.8, 0.9, 0.97, 1 })
                    foreach (double fy in new[] { 0, 0.01, 0.02, 0.03, 0.05, 0.5, 1 }) {
                        var at = new PixelPoint(work.X + (int)((work.Width - 1) * fx), work.Y + (int)((work.Height - 1) * fy));
                        viewer.OpenControlsForChecks(at);
                        var controls = viewer.ControlsForChecks!;
                        await Settle(controls, 90);
                        var button = controls.ButtonsForChecks.First(b => b.Button.Command == "recycle").Control;
                        var a = button.PointToScreen(new Point(0, 0));
                        var b = button.PointToScreen(new Point(button.Bounds.Width, button.Bounds.Height));
                        places++;
                        if (at.X >= a.X - 6 && at.X <= b.X + 6 && at.Y >= a.Y - 6 && at.Y <= b.Y + 6) { under++; firstBad = $"{at} in {a}..{b}"; }
                        double top = button.TranslatePoint(new Point(0, 0), controls)!.Value.Y;
                        if (controls.ButtonsForChecks.Any(o => o.Control != button && !topRow.Contains(o.Button.Command) && o.Control.IsEffectivelyVisible && o.Control.TranslatePoint(new Point(0, 0), controls)!.Value.Y < top + button.Bounds.Height)) wrongTop++;
                        controls.Close();
                        await Task.Delay(20);
                    }
            }
            Check(places > 0 && under == 0, $"at {places} places of {viewer.Screens.All.Count} monitor(s) the button was under the pointer {under} times {firstBad}");
            Check(wrongTop == 0, "it is above every other button but the top line's ([Make a GIF] and the two of the part), alone in its line");

            // ----- pressed again and again in the shuffled folder, videos and photos -----
            for (int i = 0; i < 4; i++) {
                string now = order[i], next = order[i + 1];
                bool here = await Until(() => viewer.Status is { Showing: true } s && s.Item?.Path == now);
                viewer.OpenControlsForChecks(new PixelPoint(viewer.Position.X + 200, viewer.Position.Y + 150));
                var controls = viewer.ControlsForChecks!;
                await Settle(controls, 300);
                var first = controls.ButtonsForChecks.First(b => b.Button.Command == "recycle");   // (the top line is above it)
                if (i == 0 || Path.GetExtension(now) != Path.GetExtension(order[0])) await Snap(controls, "recycletop-" + (viewer.Status.Motion ? "video" : "photo"));
                first.Control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool gone = await Until(() => !File.Exists(now) && File.Exists(Path.Combine(bin, Path.GetFileName(now))));
                bool moved = await Until(() => viewer.Status is { Showing: true } s && s.Item?.Path == next && s.Count == order.Count - i - 1);
                await Task.Delay(600);
                Check(shuffled && here && gone && moved && first.Button.Command == "recycle" && viewer.Status.Item?.Path == next,
                    $"shuffled, {i + 1}: \"{Path.GetFileName(now)}\" went to the bin ({gone}) and \"{viewer.Status.Item?.Name}\" is on (next in order: \"{Path.GetFileName(next)}\", {viewer.Status.Index + 1} of {viewer.Status.Count})");
            }
            // The order behind is the same one still.
            viewer.Run("next");
            Check(await Until(() => viewer.Status.Item?.Path == order[5]), "and the next one after that is the shuffled order's");
            Check(await Until(() => folder.View.Result.Tiles.Select(t => t.Path).SequenceEqual(order.Skip(4))), "the folder window keeps the same shuffled order");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            catalog.RecycleForChecks = null;
            foreach (var open in ViewerWindows.Open_.ToArray()) {
                var ending = open.Engine?.Ended;
                open.Close();
                if (ending != null) await Task.WhenAny(ending, Task.Delay(4000));
            }
            folder?.Close();
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }
}
