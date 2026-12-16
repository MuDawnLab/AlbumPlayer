using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>Compare the shared controls in real windows with isolated records and local sample copies.</summary>
static class AppearanceCheck {
    static async Task Picture(Window window, string name) {
        await Settle(window, 250);
        Check(await Snap(window, "appearance-" + name) != null, $"{name} {window.ClientSize} at {window.RenderScaling}");
    }

    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        var basic = AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight);
        try {
            var video = Path.Combine(room.Media, "눈 오는 날.mp4");
            await Task.Run(() => {
                string? sample = Environment.GetEnvironmentVariable("GANJIK_SAMPLE_PAIR");
                string photo = sample == null ? TestMedia.Photo("appearance.jpg", 960, 640, 2) : Path.Combine(sample, "photo.jpg");
                string movie = sample == null ? TestMedia.Video("appearance.mp4", 640, 360, 24, 6, sound: false)! : Path.Combine(sample, "video.mp4");
                File.Copy(photo, Path.Combine(room.Media, "여행.jpg"));
                File.Copy(movie, video);
            });
            AppState.UseForChecks(basic);
            await room.Catalog.AddFolder(room.Media);
            var folder = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Folder(room.Media));
            Place(folder, 960, 660);
            folder.Show();
            await MadeUp.Until(() => folder.Tiles.Tiles.Count == 2 && folder.Tiles.IsSettled);
            await Picture(folder, "album");
            Say($"album grid {folder.Tiles.Bounds}");
            folder.Width = 630;
            folder.Height = 530;
            await Picture(folder, "narrow");
            var options = new OptionsWindow();
            Place(options, 960, 660);
            options.Show(folder);
            await Settle(options);
            options.Go("share", null);
            await Settle(options);
            await Picture(options, "settings");
            var rename = new RenameWindow("눈 내린 날에 동네 산책로를 따라 걷다가 만난 강아지.mp4", false);
            rename.Show(folder);
            await Picture(rename, "input");
            rename.BoxForChecks.Text = "가을:여행";
            await Settle(rename);
            rename.ActionsForChecks.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(rename.IsVisible && rename.NewName == null, "invalid input keeps the window open");
            await Picture(rename, "error");
            rename.BoxForChecks.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Check(!rename.IsVisible && rename.NewName == null, "Escape cancels the edit");
            AppState.UseForChecks(basic.With(AppSettings.Theme, AppSettings.ThemeDark));
            await Picture(options, "dark");
            options.Close();
            AppState.UseForChecks(basic);
            var viewer = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, Path.GetFileName(video), FileKinds.Of(video))], 0, null)!;
            Place(viewer, 960, 660);
            Check(await MadeUp.Until(() => viewer.Status is { Showing: true, Motion: true }), "video is playing");
            viewer.Engine!.SetPaused(true);
            await Picture(viewer, "viewer");
            Say($"video area {viewer.VideoRect()}");
            viewer.Run("openAdjust");
            await MadeUp.Until(() => viewer.AdjustForChecks is { IsVisible: true });
            var adjust = viewer.AdjustForChecks!;
            await Picture(adjust, "adjust");
            Check(adjust.Owner == null && adjust.ShowInTaskbar, "independent adjustment window");
            adjust.Close();
            var audio = new AudioSyncPanel(viewer);
            audio.ShowAt(viewer.Position, ToolWindow.Anchor.Pointer);
            await Picture(audio, "sync");
            audio.Close();
            viewer.Close();
            folder.Close();
        } finally {
            await NightCheck.Close(room);
        }
    }
}
