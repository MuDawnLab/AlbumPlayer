using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Layer 5: how long the screen thread keeps input waiting (what a person feels as a freeze), and how evenly
/// frames come while something moves. Another thread hands the screen thread an empty piece of work at input
/// priority every 3 ms and times it. Step 1 has only the frame, so this measures the frame: opening the window,
/// scrolling, resizing, notices, and changing colors, language and text size.
/// The times are only reported: no time makes this fail.
/// </summary>
public static class LagCheck {
    public static async Task Run() {
        Say("== lag: the frame ==");
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
        await Task.Delay(300);

        // Opening the window: making it, showing it, the first frame.
        double from = LagWatch.Now;
        var clock = Stopwatch.StartNew();
        var window = new ProbeWindow();
        double made = clock.Elapsed.TotalMilliseconds;
        Place(window, 1138, 663);
        window.Show();
        double shown = clock.Elapsed.TotalMilliseconds;
        await Frames(window, 1);
        double firstFrame = clock.Elapsed.TotalMilliseconds;
        await Settle(window, 400);
        Say($"      open: made in {made:F0} ms, Show() returned at {shown:F0} ms, first frame at {firstFrame:F0} ms; {watch.Between(from, LagWatch.Now)}");

        var scroll = (ScrollViewer)window.Body!;

        // Scrolling the page at 3000 px/s for two seconds, driven per frame like a smooth wheel.
        foreach (double speed in new[] { 800.0, 3000.0 }) {
            scroll.Offset = default;
            await Settle(window, 200);
            var gaps = new List<double>();
            double last = LagWatch.Now, start = last;
            bool going = true;
            void Step(TimeSpan _) {
                double now = LagWatch.Now;
                gaps.Add(now - last);
                double max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
                double y = scroll.Offset.Y + speed * (now - last) / 1000;
                if (y >= max) y = 0;   // round again from the top
                scroll.Offset = new Vector(0, y);
                last = now;
                if (going) window.RequestAnimationFrame(Step);
            }
            window.RequestAnimationFrame(Step);
            await Task.Delay(2000);
            going = false;
            await Frames(window, 2);
            var report = watch.Between(start, LagWatch.Now);
            gaps.Sort();
            double p99 = gaps.Count == 0 ? 0 : gaps[(int)(gaps.Count * 0.99)];
            Check(report.HasSamples, $"scroll {speed:F0} px/s: {report}");
            Say($"      frames {gaps.Count}, median gap {(gaps.Count == 0 ? 0 : gaps[gaps.Count / 2]):F1} ms, 99% {p99:F1} ms, longest {(gaps.Count == 0 ? 0 : gaps[^1]):F1} ms");
        }

        // Dragging the window's edge: four changes of width.
        from = LagWatch.Now;
        for (int i = 0; i < 4; i++) {
            window.Width += i % 2 == 0 ? -60 : 60;
            await Settle(window, 150);
        }
        var resize = watch.Between(from, LagWatch.Now);
        Check(resize.HasSamples, $"resize x4: {resize}");

        // A notice coming and going.
        from = LagWatch.Now;
        long id = window.Notices.Show(new Notice("알림은 이렇게 떠요", "버튼이 없으면 2초 뒤에 저절로 닫혀요."));
        await Settle(window, 400);
        window.Notices.Close(id);
        await Settle(window, 300);
        var notice = watch.Between(from, LagWatch.Now);
        Check(notice.HasSamples, $"notice shown and closed: {notice}");

        // Things done once in a while that redraw everything: reported, not judged.
        async Task Report(string what, Action change) {
            double t0 = LagWatch.Now;
            change();
            await Settle(window, 400);
            Say($"      {what}: {watch.Between(t0, LagWatch.Now)}");
        }
        await Report("text and button size 100 -> 150", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.UiScale, 150)));
        await Report("text and button size 150 -> 100", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.UiScale, 100)));
        await Report("colors light -> dark", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeDark)));
        await Report("colors dark -> light", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeLight)));
        await Report("language Korean -> English", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.Language, AppSettings.LanguageEnglish)));
        await Report("language English -> Korean", () => AppState.UseForChecks(AppState.Settings.With(AppSettings.Language, AppSettings.LanguageKorean)));

        from = LagWatch.Now;
        window.Close();
        await Task.Delay(300);
        Say($"      close: {watch.Between(from, LagWatch.Now)}");
        var process = Process.GetCurrentProcess();
        process.Refresh();
        Say($"      memory: working set {process.WorkingSet64 / 1048576} MB, private {process.PrivateMemorySize64 / 1048576} MB");
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
