using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The switch for reading all subtitles before translating: shown in Settings › Make & translate subtitles › Subtitle translation (step 3 unfolded) and,
/// in the personal build, in the one-click window's translation line. Pictures in Korean and English, light theme.
/// </summary>
public static class PreScanCheck {
    static SettingsSnapshot Start(bool korean) => SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight)
        .With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
        .With(AppSettings.SubAiProvider, AppSettings.AiCustom).With(AppSettings.SubAiEndpoint, "http://localhost:1/v1");

    public static async Task Run() {
        Say("== read all subtitles before translating ==");
        foreach (bool korean in new[] { true, false }) {
            AppState.UseForChecks(Start(korean));
            var window = new OptionsWindow();
            Place(window, 960, 672);
            window.Show();
            await Settle(window, 400);
            window.Go("ai.subtitle", null);
            await Settle(window, 200);
            var fold = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == AiConnectTexts.SubStep3FoldOpen.Now && b.IsEffectivelyVisible);
            if (fold == null) { Fail("no visible step 3 fold in the subtitle translation settings"); window.Close(); continue; }
            fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(window, 200);
            string title = AiConnectTexts.SubPreScanTitle.Now;
            var titleText = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => (t.Text ?? "").Replace("⁠", "").Contains(title) && t.IsEffectivelyVisible);
            if (titleText == null) Fail($"switch title not shown: {title}");
            else {
                titleText.BringIntoView(new Avalonia.Rect(0, 0, Math.Max(1, titleText.Bounds.Width), 420));
                await Settle(window, 200);
                Say($"      {(korean ? "ko" : "en")}: shown \"{title}\"");
            }
            bool tipShown = window.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Replace("⁠", "").Contains(AiConnectTexts.SubPreScanTip.Now) && t.IsEffectivelyVisible);
            if (!tipShown) Fail("the line about refusals is not shown");
            await Snap(window, $"prescan-options-{(korean ? "ko" : "en")}");
            window.Close();
        }
        await NoneChosen();
    }

    // No translation AI chosen (the first value) and a general AI connected: the translation page says in one line that the
    // general AI translates instead, and no provider is picked. With no general AI either, it says nothing can translate yet.
    static async Task NoneChosen() {
        Say("== subtitle translation AI not chosen ==");
        foreach (bool general in new[] { true, false }) {
            var start = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
            if (general) start = start.With(AppSettings.AiProvider, AppSettings.AiCustom).With(AppSettings.AiEndpoint, "http://localhost:1/v1");
            AppState.UseForChecks(start);
            var window = new OptionsWindow();
            Place(window, 960, 672);
            window.Show();
            await Settle(window, 400);
            window.Go("ai.subtitle", null);
            await Settle(window, 200);
            string want = general ? AlbumPlayer.Windows.AiClient.SubtitleAiLine(AppState.Settings, AppState.Paths) : AiConnectTexts.SubNoneYet.Now;
            bool fallback = general && want.Length > 0 && AppState.Settings.Get(AppSettings.SubAiProvider) == AppSettings.SubAiNone;
            if (general && !fallback) Fail("with a general AI and no translation AI chosen, the general AI does not stand in");
            var line = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => want.Length > 0 && (t.Text ?? "").Replace("\u2060", "") == want && t.IsEffectivelyVisible);
            if (line == null) Fail($"the one line is not shown: {want}");
            else Say($"      {(general ? "general AI connected" : "nothing connected")}: \"{want}\"");
            await Snap(window, general ? "subtitle-ai-none-general-ko" : "subtitle-ai-none-ko");
            window.Close();
        }
    }
}
