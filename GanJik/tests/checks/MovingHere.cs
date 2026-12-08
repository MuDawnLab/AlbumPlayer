using Avalonia;
using Avalonia.Controls;
using GanJik.App.Background;
using GanJik.App.Making;
using GanJik.App.Viewer;
using GanJik.Windows;

namespace GanJik.Checks;

/// <summary>"Make a GIF" opened for a check, and what the checks do with the window it stands in.</summary>
static class MovingHere {
    /// <summary>From a large view: in it. From anywhere else: in a large view that is there only for it.</summary>
    public static MovingPane Open(Window? owner, Catalog catalog, MovingStart start) {
        if (owner is not ViewerWindow viewer) return ViewerWindows.MakeMoving(catalog, start, owner).Moving!;
        viewer.BeginMovingForChecks(start);
        return viewer.Moving!;
    }

    public static void Close(this MovingPane pane) => pane.CloseForChecks();
    public static Task Settle(MovingPane pane, int ms = 120) => pane.Shell is { } window ? Harness.Settle(window, ms) : Task.Delay(ms);
    public static Task<WindowPicture?> Snap(MovingPane pane, string name) => Harness.Snap(pane.Shell!, name);
    public static void Place(MovingPane pane, double width, double height) => Harness.Place(pane.Shell!, width, height);
    public static Task Frames(MovingPane pane, int count = 2) => Harness.Frames(pane.Shell!, count);
}
