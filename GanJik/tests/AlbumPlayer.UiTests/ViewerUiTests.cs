using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.UiTests;

/// <summary>
/// The large view's small windows laid out without a screen (and without a player): the controls window, the
/// adjust panel and the "where to cut" panel at the work areas the person has, at every text size, in both
/// languages. Nothing may be cut, lie on something else or be bigger than the monitor.
/// </summary>
[Collection("headless")]
public class ViewerUiTests(HeadlessFixture app) {
    // The work area at 150% (1280x672) and at 225% (1138x663), and half of a screen.
    static readonly (int W, int H)[] WorkAreas = [(1280, 672), (1138, 663), (640, 672)];
    static readonly int[] Percents = [70, 100, 125, 150, 200];

    static readonly ViewerStatus Photo = ViewerStatus.Empty with { Count = 3, Loaded = true, Showing = true };
    static readonly ViewerStatus Video = Photo with {
        Motion = true, HasSound = true, DurationMs = 60000, PositionMs = 1000, Paused = true, AreaAvailable = true,
        PartStartMs = 1000, PartEndMs = 4000, Area = new DrawnArea(new RectD(0.1, 0.1, 0.5, 0.5), 0), UprightAspect = 16 / 9.0,
        Speakers = [("wasapi/{a}", "스피커 (Realtek(R) Audio)"), ("wasapi/{b}", "LG ULTRAGEAR (NVIDIA High Definition Audio)")],
    };

    static ViewerWindow Open(MadeUpWorld world, int percent, bool korean) {
        AppState.UseForChecks(SettingsSnapshot.Empty
            .With(AppSettings.Theme, AppSettings.ThemeLight)
            .With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.UiScale, percent));
        AppState.UseForChecks(world.Catalog);
        ViewerItem[] items = [
            new(MadeUpWorld.Dogs + @"\산책 001.mp4", "산책 001.mp4", MediaKind.Video, 12_000_000),
            new(MadeUpWorld.Dogs + @"\강아지 002.jpg", "강아지 002.jpg", MediaKind.Photo, 2_000_000),
            new(MadeUpWorld.Dogs + @"\움짤 003.gif", "움짤 003.gif", MediaKind.Animation, 900_000),
        ];
        var window = new ViewerWindow(world.Catalog, items, 0);
        world.Windows.Add(window);
        window.Closed += (_, _) => world.Windows.Remove(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    static void Lay(ToolWindow tool, ViewerWindow owner, (int W, int H) work, ViewerStatus status) {
        tool.Limit(new Size(work.W, work.H));
        tool.ShowStatusForChecks(status);
        tool.Show(owner);
        Dispatcher.UIThread.RunJobs();
        tool.ShowStatusForChecks(status);
        Dispatcher.UIThread.RunJobs();
    }

    static string Where(int percent, bool korean, (int W, int H) work) => $"text {percent}% {(korean ? "ko" : "en")} work area {work.W}x{work.H}";

    // Every button shows all of its words, inside the window, and no two lie on each other.
    static void NothingCut(ToolWindow tool, string where) {
        // (The window's own buttons; a scroll bar is made of buttons too.)
        var buttons = tool.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("plain")).ToList();
        Assert.NotEmpty(buttons);
        Rect? bar = null;
        foreach (var scrollBar in tool.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().Where(s => s.IsEffectivelyVisible && s.Orientation == Avalonia.Layout.Orientation.Vertical && s.Bounds.Height > 0)) {
            bar = new Rect(scrollBar.TranslatePoint(new Point(0, 0), tool) ?? default, scrollBar.TranslatePoint(new Point(scrollBar.Bounds.Width, scrollBar.Bounds.Height), tool) ?? default);
        }
        var places = new List<(Button Button, Rect Rect)>();
        foreach (var button in buttons) {
            var a = button.TranslatePoint(new Point(0, 0), tool) ?? default;
            var b = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), tool) ?? default;
            var rect = new Rect(a, b);
            string name = (button.Tag as string) ?? button.Content?.ToString() ?? "?";
            Assert.True(button.Bounds.Width + 0.5 >= button.DesiredSize.Width - button.Margin.Left - button.Margin.Right, $"\"{name}\" is narrower than its words ({button.Bounds.Width:F1} of {button.DesiredSize.Width:F1}); {where}");
            Assert.True(rect.Left >= -0.5 && rect.Right <= tool.ClientSize.Width + 0.5, $"\"{name}\" reaches out of the window sideways ({rect}); {where}");
            foreach (var block in button.GetVisualDescendants().OfType<TextBlock>())
                Assert.True(block.Bounds.Width + 0.5 >= block.DesiredSize.Width, $"the words of \"{name}\" are cut ({block.Text}); {where}");
            if (bar is { } over) Assert.False(rect.Intersect(over) is { Width: > 0.5, Height: > 0.5 }, $"the scroll bar lies on \"{name}\" ({rect} under {over}); {where}");
            places.Add((button, rect));
        }
        foreach (var box in tool.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible)) {
            var rect = new Rect(box.TranslatePoint(new Point(0, 0), tool) ?? default, box.TranslatePoint(new Point(box.Bounds.Width, box.Bounds.Height), tool) ?? default);
            Assert.True(rect.Left >= -0.5 && rect.Right <= tool.ClientSize.Width + 0.5, $"a number box reaches out of the window ({rect}); {where}");
            if (bar is { } over) Assert.False(rect.Intersect(over) is { Width: > 0.5, Height: > 0.5 }, $"the scroll bar lies on a number box ({rect} under {over}); {where}");
        }
        for (int i = 0; i < places.Count; i++)
            for (int j = i + 1; j < places.Count; j++)
                Assert.False(places[i].Rect.Intersect(places[j].Rect) is { Width: > 0.5, Height: > 0.5 }, $"two buttons lie on each other ({places[i].Rect} and {places[j].Rect}); {where}");
    }

    [Fact]
    public async Task The_controls_window_fits_the_work_area_with_every_button_whole() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                foreach (int percent in Percents)
                    foreach (bool korean in new[] { true, false }) {
                        var viewer = Open(world, percent, korean);
                        foreach (var work in WorkAreas)
                            foreach (var status in new[] { Video, Photo }) {
                                string where = Where(percent, korean, work) + (status.Motion ? ", a video" : ", a photo");
                                var controls = new ControlsWindow(viewer);
                                Lay(controls, viewer, work, status);
                                Assert.True(controls.ClientSize.Width <= work.W + 0.5 && controls.ClientSize.Height <= work.H + 0.5, $"the controls window is {controls.ClientSize}; {where}");
                                NothingCut(controls, where);
                                // A button for every command, whatever is playing (the rows that do not apply are only hidden).
                                var missing = Commands.Viewer.Where(c => SkipSlots.Exists(c, AppState.Settings) && !controls.ButtonsForChecks.Any(b => b.Button.Command == c.Id || b.Button.Wears == c.Id)).Select(c => c.Id).ToList();
                                Assert.True(missing.Count == 0, "no button for " + string.Join(", ", missing) + "; " + where);
                                Assert.All(controls.ButtonsForChecks.Where(b => b.Control.IsEffectivelyVisible), b => Assert.False(string.IsNullOrWhiteSpace(KeyWords.Of(b.Text)), b.Button.Command));
                                Assert.True(controls.ButtonsForChecks.First(b => b.Button.Command == "play").Control.IsEffectivelyVisible);
                                Assert.Equal(status.Motion, controls.ButtonsForChecks.First(b => b.Button.Command == "play").Control.IsEnabled);
                                controls.Close();
                                Dispatcher.UIThread.RunJobs();
                            }
                        viewer.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_controls_window_made_a_few_rows_at_a_time_is_the_same_window() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var viewer = Open(world, 100, true);
                var whole = new ControlsWindow(viewer);
                var slow = new ControlsWindow(viewer, all: false);
                Assert.Empty(slow.ButtonsForChecks);
                int steps = 0;
                while (slow.BuildSome(2)) steps++;
                Assert.True(steps > 3);
                Assert.False(slow.BuildSome(2));
                Assert.Equal(whole.ButtonsForChecks.Select(b => b.Button.Command), slow.ButtonsForChecks.Select(b => b.Button.Command));
                // One asked for before it was ready is finished on the spot.
                var early = new ControlsWindow(viewer, all: false);
                early.BuildSome(1);
                early.ShowAt(new PixelPoint(40, 40), ToolWindow.Anchor.Pointer);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(whole.ButtonsForChecks.Count, early.ButtonsForChecks.Count);
                foreach (var window in new[] { whole, slow, early }) window.Close();
                viewer.Close();
                Dispatcher.UIThread.RunJobs();
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task The_adjust_panel_stays_in_half_the_work_area_and_scrolls_to_its_last_row() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                foreach (int percent in Percents)
                    foreach (bool korean in new[] { true, false }) {
                        var viewer = Open(world, percent, korean);
                        foreach (var work in WorkAreas) {
                            string where = Where(percent, korean, work);
                            // (The three lines under [More], open at first, are folded here: with them open the panel scrolls
                            // inside its half of the work area, as it does above the usual size.)
                            AppState.Remember("adjustMore", "0");
                            var panel = new AdjustPanel(viewer);
                            Lay(panel, viewer, work, Video with { Adjust = new AdjustValues(Light.Encode(-100, LightStyle.Dark), -100, -100, -100, 100), Style = LightStyle.Dark, CanUndoAuto = true, CanUndoLook = true });
                            Assert.True(panel.ClientSize.Height <= work.H / 2.0 + 0.5 && panel.ClientSize.Width <= work.W + 0.5, $"the adjust panel is {panel.ClientSize}; {where}");
                            // What is over half the work area scrolls inside rather than cover more of the video (at the usual
                            // size too, with all the lines the panel has now): scrolled to its end, its last row shows whole.
                            if (panel.ScrollsForChecks) {
                                var sv = panel.GetVisualDescendants().OfType<ScrollViewer>().First();
                                sv.Offset = new Vector(0, sv.Extent.Height - sv.Viewport.Height);
                                Dispatcher.UIThread.RunJobs();
                                var last = panel.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Classes.Contains("plain"));
                                var end = last.TranslatePoint(new Point(0, last.Bounds.Height), panel) ?? default;
                                Assert.True(end.Y <= panel.ClientSize.Height + 0.5, $"scrolled to its end, the adjust panel's last row is not whole ({end.Y:F0} of {panel.ClientSize.Height:F0}); " + where);
                                sv.Offset = default;
                                Dispatcher.UIThread.RunJobs();
                            }
                            NothingCut(panel, where);
                            // (The three lines folded under [More] are there, hidden: only the lines on show are looked at.)
                            var boxes = panel.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).ToList();
                            Assert.Equal(5, boxes.Count);
                            Assert.Equal(["-100", "-100", "-100", "-100", "100"], boxes.Select(b => b.Text));
                            // (The size a box asks for holds its margin too; the box itself is drawn without it.)
                            Assert.All(boxes, box => Assert.True(box.Bounds.Width + box.Margin.Left + box.Margin.Right + 0.5 >= box.DesiredSize.Width, $"a number box is cut ({box.Bounds.Width:F0} of {box.DesiredSize.Width:F0}); " + where));
                            Assert.Equal(5, panel.GetVisualDescendants().OfType<Slider>().Count(b => b.IsEffectivelyVisible));
                            panel.Close();
                            Dispatcher.UIThread.RunJobs();
                        }
                        viewer.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
            });
        } finally { await world.Close(app); }
    }

    [Fact]
    public async Task A_large_view_without_a_player_still_opens_names_itself_and_closes() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var viewer = Open(world, 100, true);
                Assert.Equal("산책 001.mp4", viewer.Title);
                Assert.Null(viewer.Engine);
                Assert.Same(ViewerStatus.Empty, viewer.Status);
                // The small windows it owns go with it.
                var panel = new AdjustPanel(viewer);
                Lay(panel, viewer, WorkAreas[0], Photo);
                viewer.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.False(viewer.IsVisible);
                Assert.False(panel.IsVisible);
            });
        } finally { await world.Close(app); }
    }
}
