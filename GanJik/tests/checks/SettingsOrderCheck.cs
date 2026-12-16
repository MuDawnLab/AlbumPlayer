using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The settings in order of what they change: the overview's core settings first, the settings the album window's own buttons
/// change too in a closed fold at the very end (of the overview and of their chapter), the grid-look chapter in the order of
/// how much each setting changes what is seen, its [세부 조정] fold, and a search that finds what is folded. In pictures at
/// 1280 and 960 wide. No records behind it: nothing is saved anywhere.
/// </summary>
static class SettingsOrderCheck {
    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    // The setting cards of a page, top to bottom, the ones in folds too; with whether each shows now.
    static List<(string Id, bool Shown)> Cards(StackPanel page) =>
        All<Border>(page).Where(b => b.Tag is string id && id.Length > 0 && b.Classes.Contains("setting"))
            .Select(b => ((string)b.Tag!, b.IsEffectivelyVisible)).ToList();

    static Button? FoldButton(StackPanel page, string title) =>
        All<Button>(page).FirstOrDefault(b => AutomationProperties.GetName(b) == title);

    public static async Task Run() {
        Say("== settings in order of what they change ==");
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        const string mainTitle = "메인 화면에서도 바꿀 수 있는 설정";
        foreach (int width in new[] { 1280, 960 }) {
            const int height = 672;
            var window = OptionsWindow.Open(null, "all");
            Place(window, width, height);
            await Settle(window, 500);

            // The overview: the core settings open at the top.
            var page = window.PageForChecks();
            await Settle(window, 300);
            var firstBox = page.Children.OfType<Border>().FirstOrDefault(b => b.Classes.Contains("card"));
            string firstHeading = firstBox?.Child is StackPanel s && s.Children.FirstOrDefault() is TextBlock t ? (t.Text ?? "").Replace("\u2060", "") : "";
            Check(firstHeading.Contains("핵심"), $"{width}: the overview begins with the core settings ({firstHeading})");
            window.ScrollerForChecks.Offset = default;
            await Settle(window, 300);
            await Snap(window, $"order-{width}-overview-top");

            // The overview's last box: the fold of what the album window changes too, closed.
            var fold = FoldButton(page, mainTitle);
            Check(fold != null, $"{width}: the overview ends with [{mainTitle}]");
            if (fold != null) {
                var body = ((StackPanel)fold.Parent!).Children[^1];
                Check(!body.IsVisible, $"{width}: it is closed at first");
                window.ScrollerForChecks.Offset = new Vector(0, double.MaxValue);
                await Settle(window, 300);
                await Snap(window, $"order-{width}-overview-bottom-closed");
                Click(fold);
                await Settle(window, 300);
                Check(body.IsVisible, $"{width}: it opens");
                window.ScrollerForChecks.Offset = new Vector(0, double.MaxValue);
                await Settle(window, 300);
                await Snap(window, $"order-{width}-overview-bottom-open");
                Click(fold);
            }

            // The grid-look chapter.
            window.Go("browse.layout", null);
            await Settle(window, 300);
            page = window.PageForChecks();
            var cards = Cards(page);
            string[] expected = [AppSettings.TileShape.Key, AppSettings.FillTiles.Key, AppSettings.WideTiles.Key, AppSettings.FillGaps.Key,
                AppSettings.GapLook.Key, AppSettings.GapDateUnit.Key, AppSettings.TileNames.Key, AppSettings.TileMark.Key];
            Check(cards.Select(c => c.Id).Take(expected.Length).SequenceEqual(expected), $"{width}: the chapter begins with what changes most of what is seen: " + string.Join(", ", cards.Select(c => c.Id).Take(10)));
            string[] folded = [AppSettings.ResumePlaces.Key, AppSettings.RecentCount.Key, "folderView", "sort", "direction"];
            Check(folded.All(id => cards.Any(c => c.Id == id && !c.Shown)), $"{width}: the numbers remembered and the sort are folded at first");
            Check(cards.Select(c => c.Id).TakeLast(4).SequenceEqual(["folderView", "sort", "direction", AppSettings.ShuffleTogether.Key]), $"{width}: the main-window settings are last");
            Check(window.ChapterForChecks == "browse.layout", $"{width}: the tree shows the chapter chosen");
            window.ScrollerForChecks.Offset = default;
            await Settle(window, 300);
            await Snap(window, $"order-{width}-layout-top");
            window.ScrollerForChecks.Offset = new Vector(0, double.MaxValue);
            await Settle(window, 300);
            await Snap(window, $"order-{width}-layout-bottom");

            // Going to a number in [세부 조정] opens it.
            window.Go("browse.layout", AppSettings.ResumePlaces.Key);
            await Settle(window, 400);
            cards = Cards(window.PageForChecks());
            Check(cards.Any(c => c.Id == AppSettings.ResumePlaces.Key && c.Shown), $"{width}: going to it opens [세부 조정]");
            await Snap(window, $"order-{width}-layout-finetune-open");

            // A search finds a folded setting, and its chapter link opens the fold.
            var box = All<TextBox>(window).First();
            box.Text = "어떤 순서로 정렬";
            await Task.Delay(400);
            await Settle(window, 400);
            var found = Cards(window.PageForChecks());
            Check(found.Any(c => c.Id == "sort" && c.Shown), $"{width}: a search shows the sort setting");
            window.ScrollerForChecks.Offset = default;
            await Settle(window, 300);
            await Snap(window, $"order-{width}-search");
            box.Text = "";
            await Settle(window, 300);
            window.Go("browse.layout", "sort");
            await Settle(window, 400);
            cards = Cards(window.PageForChecks());
            Check(cards.Any(c => c.Id == "sort" && c.Shown), $"{width}: going to the sort setting opens the fold at the end");
            await Snap(window, $"order-{width}-layout-main-open");
            window.Close();
            await Task.Delay(300);
        }
        AppState.UseForChecks(SettingsSnapshot.Empty);
        Say("pictures in " + OutFolder);
    }
}
