using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Checks;

/// <summary>"Make a GIF" opened for a check, and what the checks do with the window it stands in.</summary>
static class MovingHere {
    /// <summary>From a large view: in it. From anywhere else: in a large view that is there only for it.</summary>
    public static MovingPane Open(Window? owner, Catalog catalog, MovingStart start) {
        if (owner is not ViewerWindow viewer) return ViewerWindows.MakeMoving(catalog, start, owner).Moving!;
        viewer.BeginMovingForChecks(start);
        return viewer.Moving!;
    }

    public static void Close(this MovingPane pane) => pane.CloseForChecks();

    /// <summary>Why what is on the line of work waits (said when a check's file is not made in time).</summary>
    public static string LineSays(Catalog catalog) =>
        $"playing {catalog.Playing.Busy}, open {catalog.Playing.Open}, made when {AlbumPlayer.App.AppState.Settings.Get(AlbumPlayer.Core.AppSettings.MakeWhen)}; "
        + string.Join(" | ", catalog.Line.Snapshot().Select(e => catalog.Line.WhyOf(e)));

    /// <summary>A check makes one file after another while the window stays (at [Make] it closes otherwise). At first what is
    /// made waits until no video is open in a large view, and this window is one: here it goes once nothing plays, with the
    /// preview held and the large view it stands in paused.</summary>
    public static async Task HoldForMaking(this MovingPane pane) {
        AlbumPlayer.App.AppState.Change(AlbumPlayer.Core.AppSettings.MakeWhen, AlbumPlayer.Core.AppSettings.MakeAfterPlay);
        if (!pane.StateForChecks.Held) pane.ButtonsForChecks.Play.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200);
        if (pane.Shell is ViewerWindow view) view.Engine?.SetPaused(true);
        await Task.Delay(300);
    }
    public static Task Settle(MovingPane pane, int ms = 120) => pane.Shell is { } window ? Harness.Settle(window, ms) : Task.Delay(ms);
    public static Task<WindowPicture?> Snap(MovingPane pane, string name) => Harness.Snap(pane.Shell!, name);
    public static void Place(MovingPane pane, double width, double height) => Harness.Place(pane.Shell!, width, height);
    public static Task Frames(MovingPane pane, int count = 2) => Harness.Frames(pane.Shell!, count);
}
