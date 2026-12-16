using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AlbumPlayer.UiTests;

[Collection("headless")]
public class StorePreviewTests(HeadlessFixture app) {
    [Fact]
    public void Only_the_store_preview_has_a_trial_page_and_no_product_means_no_checkout() {
        app.Run(() => {
            AppState.UseForChecks(SettingsSnapshot.Empty
                .With(AppSettings.Theme, AppSettings.ThemeLight)
                .With(AppSettings.Language, AppSettings.LanguageKorean));
            var window = new OptionsWindow { Width = 960, Height = 660 };
            window.Show();
            try {
                Dispatcher.UIThread.RunJobs();
#if STORE_PREVIEW
                Assert.Contains("store", window.SectionIds);
                window.Go("store", null);
                var content = window.PageForChecks().GetVisualDescendants().ToArray();
                Assert.Contains(content.OfType<TextBlock>(), line => line.Text?.Contains("미리보기") == true);
                Assert.Empty(content.OfType<Button>());
#else
                Assert.DoesNotContain("store", window.SectionIds);
#endif
            } finally {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        });
    }
}
