using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// [내 컴퓨터에서 재 보기]: a button in the large view's chapter. Only when it is pressed, the video that is open in a large
// view plays a few seconds, and what this computer's graphics card manages is shown in plain words and kept on C:
// (DrawPower), where "draw lighter when it stutters" reads it. Nothing is sent anywhere. With no video open, the
// album window is where one is chosen: a right click on a video there, [이 영상으로 렉 재 보기], opens this card and
// measures with it.
public sealed partial class OptionsWindow {
    static readonly LocalText MeasureTitle = new("내 컴퓨터에서 재 보기", "Measure on my computer");
    static readonly LocalText MeasureButton = new("재 보기", "Measure");
    static readonly LocalText MeasureAgain = new("다시 재 보기", "Measure again");
    static readonly LocalText MeasureRunning = new("재는 중이에요. 7초쯤 걸려요.", "Measuring. It takes about 7 seconds.");
    static readonly LocalText MeasureFromAlbum = new("열린 영상이 없어요. 앨범창에서 영상을 오른쪽 클릭해 고르세요. 메뉴의 [이 영상으로 렉 재 보기]를 누르면 그 영상으로 바로 재요.",
        "No video is open. Right-click a video in the album window and choose [Measure lag with this video]: it is measured with that one at once.");
    const string MeasureId = "measure";
    static readonly LocalText MeasureNoWindow = new("뷰어창을 열지 못했어요.", "The viewer could not be opened.");
    static readonly LocalText MeasureAbout = new("영상을 7초쯤 틀어서, 이 컴퓨터의 그래픽 카드가 1초에 얼마나 그릴 수 있는지와 그동안 놓친 장면이 몇 개인지 재요. 열려 있는 영상으로 재요. 앨범창에서 영상을 오른쪽 클릭해 [이 영상으로 렉 재 보기]를 누르면 그 영상으로 재요. 재는 동안 소리가 나고, 화질을 낮추지 않고 원래 화질로 재생해요.",
                "A video plays for about 7 seconds to measure how much this computer's graphics card draws in a second, and how many scenes were missed meanwhile. It uses the video that is open; right-click a video in the album window and choose [Measure lag with this video] to measure with that one. Its sound plays, and it is drawn as finely as it can be, not the light way.");
    static readonly LocalText MeasureKept = new("잰 값은 이 컴퓨터에만 저장되고 어디로도 보내지 않아요. 위의 ‘영상이 버벅이면 화질을 잠시 낮춰 부드럽게 재생할까요?’를 켜 두면, 이 컴퓨터에 무거운 영상은 처음부터 화질을 낮춰 재생해요. 재지 않았으면 영상이 버벅이기 시작할 때 화질을 낮춰요.",
                "The result stays on this computer and is sent nowhere. With ‘Lower the quality for a while when a video stutters?’ above on, a video too heavy for this computer is drawn lighter from the start. Without a measurement, a video is drawn lighter once it begins to stutter.");

    Control MeasureCard(Page on) {
        var box = Box(false);
        box.Tag = MeasureId;
        var stack = new StackPanel();
        box.Child = stack;
        stack.Children.Add(Heading(MeasureTitle.Now));
        AddLines(stack, [MeasureAbout.Now, MeasureKept.Now], 7);
        var result = new StackPanel { Spacing = 3, Margin = new Thickness(0, 10, 0, 0) };
        var button = new Button { Classes = { "plain", "primary" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        void ShowLast(string? problem = null) {
            result.Children.Clear();
            if (problem != null) result.Children.Add(Words(problem, 14, bold: true));
            if (DrawPower.Last is { } last) foreach (string line in MeasureLines(last)) result.Children.Add(Rich(line, 14, false));
            result.IsVisible = result.Children.Count > 0;
            button.Content = (DrawPower.Last != null ? MeasureAgain : MeasureButton).Now;
            button.IsEnabled = true;
        }
        ShowLast();
        button.Click += (_, _) => StartMeasure(button, result, ShowLast);
        measureWith = path => { if (button.IsEnabled) StartMeasure(button, result, ShowLast, path); };
        stack.Children.Add(result);
        stack.Children.Add(button);
        void SyncVisible() => box.IsVisible = measureForced || AppState.Settings.Get(AppSettings.EaseWhenBusy);
        SyncVisible();
        on.Updates.Add(SyncVisible);
        return box;
    }

    // What was measured, in plain words: the video, what one scene took against what it may take, the scenes missed, and how many scenes
    // of an FHD and of a 4K video the card draws in a second.
    static IEnumerable<string> MeasureLines(DrawMeasure m) {
        string fps = m.Fps.ToString("0.##", CultureInfo.InvariantCulture);
        string ms = m.DrawMs.ToString("0.0", CultureInfo.InvariantCulture), may = (1000 / m.Fps).ToString("0.0", CultureInfo.InvariantCulture);
        string secs = Math.Round(m.Seconds).ToString(CultureInfo.InvariantCulture);
        yield return L.PF("{0}×{1} · {2}fps 영상을 {3}초 틀었어요. 그래픽 카드가 장면 하나를 그리는 데 {4}ms 걸렸어요(장면 하나에 쓸 수 있는 시간은 {5}ms).",
            "A {0}×{1} · {2}fps video played for {3} seconds. The graphics card took {4} ms to draw one scene ({5} ms is all one scene has).",
            m.Width, m.Height, fps, secs, ms, may);
        yield return L.PF("놓친 장면: {0:N0}개", "Scenes missed: {0:N0}", m.Dropped);
        string fhd = Math.Floor(m.PixelsPerSecond / (1920.0 * 1080)).ToString("N0", L.Culture), uhd = Math.Floor(m.PixelsPerSecond / (3840.0 * 2160)).ToString("N0", L.Culture);
        yield return L.PF("1초에 그릴 수 있는 양: FHD 장면 {0}장, 4K 장면 {1}장 (보정과 회전 없이)", "What it draws in a second: {0} FHD scenes, or {1} 4K scenes (without adjustments or turning)", fhd, uhd);
        if (m.When > DateTime.MinValue) yield return L.PF("잰 때: {0}", "Measured: {0}", m.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
    }

    // Longer than a measuring can take: a video still opening is waited for 20 seconds, then 1.5 seconds pass before 5 are counted.
    static readonly TimeSpan MeasureGiveUp = TimeSpan.FromSeconds(45);

    // What the card does with a video chosen in the album window (set while the card is on the page).
    Action<string>? measureWith;
    bool measureForced;

    /// <summary>[이 영상으로 렉 재 보기] in the album window: the settings open at this card, which measures with that video.</summary>
    internal static void MeasureWith(Window owner, string path) {
        var window = Open(owner, "large.fourk", MeasureId);
        window.measureForced = true;
        window.Update();
        window.measureWith?.Invoke(path);
    }

    async void StartMeasure(Button button, StackPanel result, Action<string?> showLast, string? asked = null) {
        try {
            button.IsEnabled = false;
            // The video chosen in the album window, opened in a large view of its own; else the large view that is up with a
            // video, the one in front first; none: the album window is where one is chosen.
            var window = asked != null ? null : ViewerWindows.Open_.LastOrDefault(w => w.Engine != null && w.Status.Item?.Kind == MediaKind.Video && !w.Status.Failed);
            if (window == null) {
                if (asked == null) { showLast(MeasureFromAlbum.Now); return; }
                if (AppState.Catalog is not { } catalog || !FileKinds.IsVideo(asked)) { showLast(MeasureNoWindow.Now); return; }
                window = ViewerWindows.Open(catalog, [new AlbumPlayer.Media.Mpv.ViewerItem(asked, PathText.NameOf(asked), MediaKind.Video)], 0, this);
                if (window == null) { showLast(MeasureNoWindow.Now); return; }
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            result.Children.Clear();
            result.Children.Add(Words(MeasureRunning.Now, 14, bold: true));
            result.IsVisible = true;
            // (A large view just opened has its player a moment later.)
            for (int i = 0; i < 100 && window.Engine == null && ViewerWindows.Open_.Contains(window); i++) await Task.Delay(100);
            if (window.Engine is not { } engine) { showLast(MeasureNoWindow.Now); return; }
            // (Said once: by the player's answer, or, from a player that could not start or closed before it answered, after the
            // longest a measuring takes. It stayed at "measuring" with the button pale:, 5.)
            var told = new int[1];
            void Tell(string? why) { if (Interlocked.Exchange(ref told[0], 1) == 0) Dispatcher.UIThread.Post(() => showLast(why)); }
            engine.Measure((found, why) => {
                if (found != null) {
                    string? file = AppState.Paths?.DrawPowerFile;
                    _ = Task.Run(() => DrawPower.Keep(file ?? "", found))
                        .ContinueWith(_ => Tell(null), TaskScheduler.Default);
                } else Tell(why);
            });
            _ = Task.Delay(MeasureGiveUp).ContinueWith(_ => Tell(MeasureNoWindow.Now), TaskScheduler.Default);
        } catch (Exception problem) { ErrorLog.Quiet(problem); showLast(MeasureNoWindow.Now); }
    }
}
