using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

public static partial class MovingFeelCheck {
    // The crop frame with large text (150%) in the window sizes of the work area at 150% and 225%: the scene shows above
    // the bar, and nothing in the bar runs into anything else in it or into the line under it.
    public static async Task CropLarge() {
        Say("== the crop frame with large text ==");
        foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
            await Open(language, s => s.With(AppSettings.UiScale, 150));
            string tag = language == AppSettings.LanguageKorean ? "ko" : "en";
            foreach (var (name, short_) in new[] { ("wide.mp4", "wide"), ("tall.mp4", "tall") })
                foreach (var (w, h) in new[] { (1280, 672), (1138, 663) }) {
                    var window = await Window(name, 3000, w, h);
                    // (Folded, the settings and their [Crop] are behind [Settings], as a person would open them.)
                    if (!window.CropButton.IsEffectivelyVisible) {
                        await new Hand(window).Click(window.ButtonsForChecks.Fold);
                        await Settle(window, 250);
                    }
                    window.CropButton.BringIntoView();
                    await Settle(window, 150);
                    await Press(new Hand(window), window.CropButton);
                    Check(await Until(() => window.CropReadyForChecks, 8000), $"{tag} {short_} {w}x{h}: the crop frame opens with its scene");
                    await Settle(window, 300);
                    await Snap(window, $"moving-crop-150-{tag}-{short_}-{w}");
                    var surface = window.CropSurfaceForChecks!;
                    var bar = window.CropBar!;
                    var top = window.Shell!;
                    Rect At(Visual v) => new(v.TranslatePoint(new Point(0, 0), top) ?? default, v.Bounds.Size);
                    var scene = At(surface);
                    var parts = bar.Children.Where(c => c.IsVisible).Select(c => (Name: Describe(c), Where: At(c))).ToList();
                    Say($"      {tag} {short_} {w}x{h}: scene {scene.Width:F0}x{scene.Height:F0}, bar {At(bar).Height:F0} high in {bar.Children.Count} parts");
                    Check(scene.Height >= 1 && scene.Width >= 1, $"{tag} {short_} {w}x{h}: the scene has room ({scene.Width:F0}x{scene.Height:F0})");
                    for (int i = 0; i < parts.Count; i++)
                        for (int j = i + 1; j < parts.Count; j++)
                            if (parts[i].Where.Deflate(0.5).Intersects(parts[j].Where.Deflate(0.5)))
                                Fail($"{tag} {short_} {w}x{h}: {parts[i].Name} runs into {parts[j].Name}");
                    foreach (var part in parts)
                        if (part.Where.Deflate(0.5).Intersects(scene.Deflate(0.5))) Fail($"{tag} {short_} {w}x{h}: {part.Name} is over the scene");
                    // The words under the bar.
                    var note = bar.GetVisualParent()?.GetVisualChildren().OfType<TextBlock>().FirstOrDefault();
                    if (note != null) {
                        var line = At(note);
                        foreach (var part in parts)
                            if (part.Where.Deflate(0.5).Intersects(line.Deflate(0.5))) Fail($"{tag} {short_} {w}x{h}: {part.Name} runs into the line under the bar");
                        if (line.Deflate(0.5).Intersects(scene.Deflate(0.5))) Fail($"{tag} {short_} {w}x{h}: the line under the bar is over the scene");
                    }
                    // (The choices that stepped aside for the frame come back when it closes.)
                    await Press(new Hand(window), window.CropCancelForChecks!);
                    await Settle(window, 250);
                    Check(window.CropFrameForChecks == null && !window.ArrangedForChecks.Folded, $"{tag} {short_} {w}x{h}: [Cancel] closes the frame and the settings are back beside the scene");
                    await Close(window);
                }
            await End();
        }
    }

    static string Describe(Control c) => c switch {
        Button b => "[" + (b.Content as string ?? b.GetType().Name) + "]",
        TextBlock t => "\"" + t.Text + "\"",
        _ => c.GetType().Name,
    };
}
