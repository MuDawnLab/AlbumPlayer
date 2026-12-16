using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.UiTests;

/// <summary>
/// Closing the last window while work runs: nothing running closes at once; running work asks; [취소] keeps the window;
/// a remembered choice closes without asking the next time.
/// </summary>
[Collection("headless")]
public class CloseWhileWorkingTests(HeadlessFixture app) {
    static FolderWindow Open(MadeUpWorld world) {
        var window = new FolderWindow(world.Catalog, Place.ThisPc);
        world.Windows.Add(window);
        window.Closed += (_, _) => world.Windows.Remove(window);
        FolderWindows.Track(window);
        window.Show();
        CoverUiTests.Pump(() => !window.View.Busy && window.View.State != PageState.Loading);
        return window;
    }

    [Fact]
    public async Task Closing_the_last_window_asks_only_while_work_runs_and_remembers() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                CoverUiTests.Use(100, true, world);
                int asked = 0;
                (string? Choice, bool Remember) answer = (null, false);
                LastWindowGuard.OnForChecks = true;
                LastWindowGuard.AnswerForChecks = (_, going) => {
                    asked++;
                    Assert.Contains("AI", going);
                    return Task.FromResult(answer);
                };
                try {
                    // Nothing running: closes as before, nothing asked.
                    var first = Open(world);
                    first.Close();
                    CoverUiTests.Pump(() => !first.IsVisible, 3000);
                    Assert.False(first.IsVisible);
                    Assert.Equal(0, asked);

                    var job = world.Catalog.AiHistory.Begin(@"Q:\made up\a.mp4", AiOperation.Translate, "a.mp4", "번역");
                    Assert.NotNull(job);
                    Assert.Equal(AppSettings.CloseAsk, AppState.Settings.Get(AppSettings.CloseWhileWorking));

                    // [취소]: the window stays.
                    var second = Open(world);
                    second.Close();
                    CoverUiTests.Pump(() => asked == 1, 3000);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(1, asked);
                    Assert.True(second.IsVisible);

                    // [트레이에서 계속 진행] with [이 선택을 기억합니다]: it closes, and the choice is kept.
                    answer = (AppSettings.CloseToTray, true);
                    second.Close();
                    CoverUiTests.Pump(() => !second.IsVisible, 3000);
                    Assert.Equal(2, asked);
                    Assert.False(second.IsVisible);
                    Assert.Equal(AppSettings.CloseToTray, AppState.Settings.Get(AppSettings.CloseWhileWorking));

                    // Remembered: closes without asking.
                    var third = Open(world);
                    third.Close();
                    CoverUiTests.Pump(() => !third.IsVisible, 3000);
                    Assert.Equal(2, asked);
                    Assert.False(third.IsVisible);
                } finally {
                    LastWindowGuard.OnForChecks = false;
                    LastWindowGuard.AnswerForChecks = null;
                    world.Catalog.AiHistory.StopAll();
                    AppState.Change(AppSettings.CloseWhileWorking, AppSettings.CloseAsk);
                }
            });
        } finally { await world.Close(app); }
    }
}
