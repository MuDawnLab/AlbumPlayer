using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Media.Mpv;
using Avalonia;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using Avalonia.Controls;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class NewsCheck {
    static async Task Picture(Window window, string name, int width, int height) {
        Place(window, width, height);
        if (!window.IsVisible) window.Show();
        await Settle(window, 480);
        Check(await Snap(window, name) != null, name);
    }
    static bool Has(Window window, string words) => window.GetVisualDescendants().OfType<TextBlock>()
        .Any(t => t.IsEffectivelyVisible && t.Text?.Replace("\u2060", "").Contains(words) == true);
    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        try {
            var first = new FolderWindow(room.Catalog, AlbumPlayer.Core.Place.Everything);
            await Picture(first, "news-first", 960, 560);
            Check(Has(first, GuideTexts.NewsSee.Now), "first screen links to news");
            var news = new NewsWindow();
            await Picture(news, "news-latest", 640, 600);
            Check(GuideTexts.AllNews.All(item => Has(news, item.Version)), "all releases");
            Check(Has(news, GuideTexts.UpdateGroupFixed.Now), "fixes");
            await Picture(news, "news-small", 395, 470);
            void Click(string caption) {
                var link = news.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Content is string name && name.StartsWith(caption, StringComparison.Ordinal));
                link.BringIntoView();
                link.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            foreach (var (caption, section) in new[] {
                ("공유할 파일 설정", "share"), ("자막 시작 위치 설정", "ai.make"), ("단축키 모아보기", "keys") }) {
                Click(caption);
                await Settle(news);
                var linked = OptionsWindow.OpenForChecks!;
                await Settle(linked);
                Check(linked.ChapterForChecks == section, "news opens " + section + " · " + linked.ChapterForChecks);
                linked.Close();
            }
            Click("자막 모델과 요금 비교");
            var help = AiHelp.OpenGuide!;
            await Settle(help);
            Check(help.Active == AiHelp.Topic.Both, "news opens subtitle model and cost guide");
            help.Close();
            news.Close();
            var originalLanguage = L.Current;
            try {
                foreach (var locale in Enum.GetValues<AppLanguage>().Where(lang => lang != AppLanguage.Korean)) {
                    L.Use(locale);
                    var localized = new NewsWindow();
                    await Picture(localized, "news-" + L.Code, 490, 545);
                    Check(Has(localized, AiQueueWindow.Label), $"news describes the AI queue in {locale}");
                    localized.Close();
                }
            } finally { L.Use(originalLanguage); }
            var options = OptionsWindow.Open(first, "news");
            await Picture(options, "news-settings", 960, 580);
            Check(Has(options, GuideTexts.NewsSee.Now), "settings links to news");
            options.Close();
            var plan = new UpdatePlan { Version = AppInfo.Version, Signature = [], Manifest = [] };
            var note = new UpdateReleaseNote { Version = AppInfo.Version, SummaryKo = "변경 사항" };
            note.Items.Add(new UpdateNoteItem { Group = "fixed", TitleKo = "수정 내역" });
            note.Items.Add(new UpdateNoteItem { Star = true, TitleKo = "썸네일", TryKo = "장면 고르기", Keys = ["Space"] });
            plan.Notes.Add(note);
            var update = new UpdateNewsWindow(plan, room.Data, false);
            await Picture(update, "news-update", 410, 510);
            Check(Has(update, "장면") && Has(update, "수정"), "featured instructions and remaining fixes");
            update.Close();
            if (QueueWindow.Show(room.Catalog, first, false) is { } queue) {
                await Picture(queue, "news-queue", 435, 400);
                queue.Close();
            }
            if (Environment.GetEnvironmentVariable("ALBUM_AI_SAMPLE") is { } sample) {
                var file = Path.Combine(room.Media, "sample.mp4");
                await Task.Run(() => File.Copy(sample, file));
                AppState.UseForChecks(AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight));
                var viewer = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, "sample.mp4", MediaKind.Video)], 0, null)!;
                Place(viewer, 960, 560);
                Check(await MadeUp.Until(() => viewer.Status is { Showing: true, Motion: true }, 10000), "sample video playing");
                viewer.Engine!.SetPaused(true);
                viewer.OpenControlsForChecks(new PixelPoint(160, 100));
                Check(await MadeUp.Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000), "controls opened");
                var controls = viewer.ControlsForChecks!;
                await Settle(viewer, 300);
                await Snap(controls.WindowForChecks!, "news-controls");
                var draw = controls.LineForChecks("thumbnailBox")!;
                Check(draw.IsVisible && draw.IsEnabled, "thumbnail box line available");
                controls.PressForChecks("thumbnailBox");
                Check(await MadeUp.Until(() => viewer.Status.DrawingThumbnail, 3000), "draw command starts editing");
                await Settle(viewer, 450);
                await ViewerChecks.Save(viewer, "news-thumbnail");
                viewer.Close();
            }
            first.Close();
        } finally { await NightCheck.Close(room); }
    }
}
