using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The picture over the seek line: with the pointer resting on the bar, only the picture and its time show (no words over
/// it), at 1280 and 960 wide. A picture of each is left in the out folder.
/// </summary>
public static class SeekShotCheck {
    public static async Task Run() {
        Say("== the picture over the seek line ==");
        string? made = await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (made == null) { Fail("no test media"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            AppState.UseForChecks(AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight));
            var item = new ViewerItem(made, Path.GetFileName(made), FileKinds.Of(made), new FileInfo(made).Length);
            foreach (int width in new[] { 1280, 960 }) {
                var window = ViewerWindows.Open(room.Catalog, [item], 0, null)!;
                try {
                    Place(window, width, 672);
                    if (!await MadeUp.Until(() => window.Status is { Showing: true, Motion: true } && window.Engine is { SeekLine.IsEmpty: false }, 15000)) {
                        Fail($"{width}: could not open the video");
                        continue;
                    }
                    var engine = window.Engine!;
                    engine.SetPaused(true);
                    await Settle(window, 500);
                    var bar = engine.SeekLine;
                    int x = (int)Math.Round(bar.Left + bar.Width * 0.4), y = (int)Math.Round(bar.Top + bar.Height / 2);
                    engine.Mouse(new HostMouseEvent(HostMouse.Move, x, y - 80));
                    await Task.Delay(100);
                    engine.Mouse(new HostMouseEvent(HostMouse.Move, x, y));
                    await MadeUp.Until(() => engine.SeekHoverForChecks().Result.Shown, 5000);
                    // (Past the moment the words used to come up over it.)
                    await Task.Delay(1500);
                    engine.Mouse(new HostMouseEvent(HostMouse.Move, x, y));
                    await Settle(window, 400);
                    var hover = await engine.SeekHoverForChecks();
                    Check(hover.Shown, $"{width}: the picture shows over the seek line");
                    Check(hover.TipTop == null, $"{width}: no words over the picture");
                    await Snap(window, $"seek-preview-{width}");
                } finally {
                    var ended = window.Engine?.Ended;
                    window.Close();
                    if (ended != null) await ended;
                }
            }
            Say("pictures in " + OutFolder);
        } finally {
            await NightCheck.Close(room);
        }
    }
}
