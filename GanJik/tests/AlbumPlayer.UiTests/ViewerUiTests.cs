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
    public async Task The_right_click_menu_has_a_line_for_every_command_in_each_size_and_language() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                foreach (int percent in Percents)
                    foreach (bool korean in new[] { true, false }) {
                        var viewer = Open(world, percent, korean);
                        var defaults = AppState.Settings;
                        foreach (bool expanded in new[] { false, true })
                        foreach (var work in WorkAreas)
                            foreach (var status in new[] { Video, Photo }) {
                                AppState.UseForChecks(expanded ? defaults.With(AppSettings.MenuRows, "skip,move") : defaults);
                                string where = Where(percent, korean, work) + (status.Motion ? ", a video" : ", a photo");
                                var controls = new ControlsMenu(viewer);
                                controls.ShowStatusForChecks(status);
                                // Check both the default rows and the optional skip and pan rows: every command is a line of the menu.
                                // Fine adjustments and GIF export open their own tools.
                                var expected = ControlsList.Rows(AppState.Settings).SelectMany(r => r.Buttons).Select(b => b.Command).ToHashSet();
                                var lines = controls.LinesForChecks.Where(l => l.Node.Kind == MenuNodeKind.Command).ToList();
                                var shown = lines.Select(l => l.Node.Button!.Command).ToHashSet();
                                Assert.True(expected.SetEquals(shown), where);
                                Assert.Contains("openAdjust", shown);
                                Assert.Contains("movingWindow", shown);
                                Assert.Equal(expanded, shown.Contains("back"));
                                Assert.Equal(expanded, shown.Contains("panLeft"));
                                Assert.All(lines.Where(l => l.Item.IsVisible), l => Assert.False(string.IsNullOrWhiteSpace(controls.WordsForChecks(l.Node.Button!.Command)), l.Node.Button!.Command));
                                Assert.Equal(status.Motion, controls.LineForChecks("play")!.IsVisible);
                                Dispatcher.UIThread.RunJobs();
                            }
                        viewer.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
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
