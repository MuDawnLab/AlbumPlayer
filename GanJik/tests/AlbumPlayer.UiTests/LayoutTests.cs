using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;

namespace AlbumPlayer.UiTests;

/// <summary>The screen toolkit without a screen: real layout and real text measuring, no window anywhere.</summary>
public static class HeadlessApp {
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<AlbumPlayerApp>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class HeadlessFixture : IDisposable {
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    public HeadlessFixture() {
        Run(() => { IoGuard.Strict = true; IoGuard.MarkUiThread(); });
    }

    public void Run(Action work) => Session.Dispatch(work, CancellationToken.None).GetAwaiter().GetResult();
    public T Run<T>(Func<T> work) => Session.Dispatch(work, CancellationToken.None).GetAwaiter().GetResult();
    public void Dispose() => Session.Dispose();
}

[CollectionDefinition("headless", DisableParallelization = true)]
public class HeadlessCollection : ICollectionFixture<HeadlessFixture>;

/// <summary>One way the person may have the window: its size, the text size, the language, the colors, the monitor's scale.</summary>
public sealed record Shape(int Width, int Height, int Percent, bool Korean, bool Light, double MonitorScale = 1) {
    public override string ToString() => $"{Width}x{Height} text {Percent}% {(Korean ? "ko" : "en")} {(Light ? "light" : "dark")} monitor {MonitorScale * 100:F0}%";
}

[Collection("headless")]
public class LayoutTests(HeadlessFixture app) {
    // Window sizes: the work area at 150% (1280x672) and 225% (1138x663), half a screen (960), and narrower still.
    static readonly (int W, int H)[] Sizes = [(1280, 672), (1138, 663), (960, 672), (700, 663), (560, 663)];
    static readonly int[] Percents = [70, 85, 100, 125, 150, 200];

    public static IEnumerable<Shape> AllShapes() {
        foreach (var (w, h) in Sizes)
            foreach (int percent in Percents)
                foreach (bool korean in new[] { true, false })
                    foreach (bool light in new[] { true, false })
                        yield return new Shape(w, h, percent, korean, light);
        // The real monitors' scales round sizes to whole pixels differently.
        foreach (double monitor in new[] { 1.5, 2.25 })
            foreach (int percent in new[] { 70, 100, 150, 200 })
                yield return new Shape(1138, 663, percent, true, true, monitor);
    }

    OptionsWindow Open(Shape shape) {
        AppState.UseForChecks(SettingsSnapshot.Empty
            .With(AppSettings.Theme, shape.Light ? AppSettings.ThemeLight : AppSettings.ThemeDark)
            .With(AppSettings.Language, shape.Korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.UiScale, shape.Percent));
        var window = new OptionsWindow();
        window.Show();
        // A real window can't be made smaller than its smallest size; neither is this one.
        window.Width = Math.Max(shape.Width, window.MinWidth);
        window.Height = Math.Max(shape.Height, window.MinHeight);
        if (shape.MonitorScale != 1) window.SetRenderScaling(shape.MonitorScale);
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();

    // Where a control is, in the window's own units.
    static Rect InWindow(Visual visual, TopLevel window) {
        var a = visual.TranslatePoint(new Point(0, 0), window) ?? default;
        var b = visual.TranslatePoint(new Point(visual.Bounds.Width, visual.Bounds.Height), window) ?? default;
        return new Rect(a, b);
    }

    [Fact]
    public void Nothing_is_cut_or_overlaps_at_any_size_text_size_language_or_color() {
        var output = TestContext.Current.TestOutputHelper;
        var problems = new List<string>();
        int count = 0;
        foreach (var shape in AllShapes()) {
            // Let the headless dispatcher finish one window's lifetime before opening the next.
            app.Run(() => {
                var window = Open(shape);
                try {
                    foreach (string id in window.SectionIds) {
                        window.Go(id, null);
                        window.PageForChecks();
                        Dispatcher.UIThread.RunJobs();
                        Inspect(window, shape, problems);
                    }
                } finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
            });
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var memory = GC.GetTotalMemory(forceFullCollection: true);
            var followed = app.Run(() => (Tx.Followed, AppState.Followed));
            count++;
            output?.WriteLine($"Layout {count}: {shape} ({problems.Count} problems so far; managed {memory / 1048576} MB, followers {followed})");
        }
        // 5 window sizes x 6 text sizes x 2 languages x 2 colors, and 2 monitor scales x 4 text sizes.
        Assert.Equal(5 * 6 * 2 * 2 + 2 * 4, count);
        Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
    }

    static void Inspect(OptionsWindow window, Shape shape, List<string> found) {
        void Bad(string what) => found.Add(shape + ": " + what);
        double s = shape.Percent / 100.0;
        var whole = new Rect(0, 0, window.ClientSize.Width, window.ClientSize.Height);

        // The title bar: every button whole and inside the window, none over another, the title not under them.
        var bar = window.TitleBar;
        var buttons = new[] { bar.MinimizeButton, bar.MaximizeButton, bar.FullScreenButton, bar.CloseButton }.Where(b => b != null).Select(b => b!).ToArray();
        Rect? previous = null;
        foreach (var button in buttons) {
            var r = InWindow(button, window);
            if (r.Left < -0.5 || r.Right > whole.Right + 0.5 || r.Top < -0.5 || r.Bottom > InWindow(bar, window).Bottom + 0.5) Bad($"title bar button outside the bar: {r}");
            if (r.Width < 30 * s || r.Height < 18 * s) Bad($"title bar button too small: {r}");
            if (previous is { } p && r.Left < p.Right - 0.5) Bad("title bar buttons overlap");
            previous = r;
        }
        var title = InWindow(bar.TitleText, window);
        if (title.Right > InWindow(bar.MinimizeButton, window).Left + 0.5) Bad("the title runs under the buttons");

        // The page: no sideways scrolling, and nothing inside a card sticks out of its card.
        var scroll = window.ScrollerForChecks;
        if (scroll.Extent.Width > scroll.Viewport.Width + 0.5) Bad($"the page is wider than the window ({scroll.Extent.Width:F0} > {scroll.Viewport.Width:F0})");
        // (The chapters seen before stay in the window, hidden: only the one on screen is looked at, and only what shows.)
        var page = window.PageForChecks();
        foreach (var card in All<Border>(page).Where(b => b.Classes.Contains("card") && b.IsEffectivelyVisible)) {
            var outer = InWindow(card, window);
            foreach (var child in card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && (c is TextBlock or Button or TextBox || (c is Border chip && chip.Classes.Contains("key"))))) {
                var r = InWindow(child, window);
                if (r.Left < outer.Left - 0.5 || r.Right > outer.Right + 0.5) Bad($"{Describe(child)} sticks out of its card sideways ({r.Left:F0}..{r.Right:F0} in {outer.Left:F0}..{outer.Right:F0})");
            }
        }

        // Text is never squeezed: a block is as tall as its lines need, and a button as wide as its label.
        foreach (var text in All<TextBlock>(page)) {
            // Empty or hidden blocks (the hint inside a number box that has a number) have nothing that could be cut.
            if (string.IsNullOrEmpty(text.Text) || !text.IsEffectivelyVisible) continue;
            if (text.TextLayout.TextLines.Count > 0 && text.Bounds.Height + 0.5 < text.TextLayout.Height) Bad($"text cut in height: \"{Short(text.Text)}\"");
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 1 && text.TextTrimming == TextTrimming.None)
                Bad($"text cut in width: \"{Short(text.Text)}\" needs {text.TextLayout.WidthIncludingTrailingWhitespace:F0}, has {text.Bounds.Width:F0}");
        }
        foreach (var button in All<Button>(page).Where(b => b.IsEffectivelyVisible)) {
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
            if (presenter != null && presenter.DesiredSize.Width > button.Bounds.Width + 0.5) Bad($"button too narrow for its label: {button.Content}");
        }

        // A key chip is never taller than the row it sits in, and its text fits inside it.
        foreach (var chip in All<Border>(page).Where(b => b.Classes.Contains("key") && b.IsEffectivelyVisible)) {
            if (chip.Child is TextBlock label && label.TextLayout.WidthIncludingTrailingWhitespace > chip.Bounds.Width - 2) Bad($"key chip too narrow: {label.Text}");
        }

        // Scrolled to the very end, the last card is whole and above the window's bottom edge.
        scroll.Offset = new Vector(0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        Dispatcher.UIThread.RunJobs();
        var lastCard = All<Border>(page).Last(b => b.Classes.Contains("card") && b.IsEffectivelyVisible);
        var last = InWindow(lastCard, window);
        if (last.Bottom > whole.Bottom + 0.5) Bad($"the last card can't be scrolled into view ({last.Bottom:F0} > {whole.Bottom:F0})");
        scroll.Offset = default;
        Dispatcher.UIThread.RunJobs();

        // A notice with a button stays inside the window and is not wider than it.
        window.Notices.Show(new Notice(L.P("버튼이 있는 알림이에요", "This notice has a button"), L.P("6초 뒤에 저절로 닫혀요. 마우스를 올려 두면 기다려요.", "It closes by itself after 6 seconds, and waits while the mouse is on it.")) { Actions = [new NoticeAction(Texts.Ok.Now, () => { })] });
        Dispatcher.UIThread.RunJobs();
        var notice = InWindow(window.Notices.Card, window);
        if (notice.Left < -0.5 || notice.Right > whole.Right + 0.5 || notice.Bottom > whole.Bottom + 0.5 || notice.Top < InWindow(bar, window).Bottom - 0.5)
            Bad($"the notice card is not inside the window: {notice}");
        if (window.Notices.Buttons.Children.Count != 1) Bad("the notice has no button");
    }

    static string Describe(Control c) => c switch { TextBlock t => "text \"" + Short(t.Text) + "\"", Button b => "button " + b.Content, _ => c.GetType().Name };
    static string Short(string? text) => text == null ? "" : text.Length > 24 ? text[..24] + "…" : text;

    [Fact]
    public void Text_and_button_size_scales_everything_by_the_same_ratio() {
        app.Run(() => {
            // A window narrow enough that the page fills its column at both sizes (wider, the page stands in the middle).
            var small = Open(new Shape(900, 663, 100, true, true));
            var close100 = InWindow(small.TitleBar.CloseButton, small);
            double bar100 = InWindow(small.TitleBar, small).Height;
            var card100 = InWindow(All<Border>(small).First(b => b.Classes.Contains("card")), small);
            small.Close();
            var big = Open(new Shape(900, 663, 150, true, true));
            var close150 = InWindow(big.TitleBar.CloseButton, big);
            var card150 = InWindow(All<Border>(big).First(b => b.Classes.Contains("card")), big);
            Assert.Equal(1.5, big.ScaleNow);
            Assert.Equal(close100.Width * 1.5, close150.Width, 0.5);
            Assert.Equal(close100.Height * 1.5, close150.Height, 0.5);
            Assert.Equal(bar100 * 1.5, InWindow(big.TitleBar, big).Height, 0.5);
            Assert.Equal(card100.Left * 1.5, card150.Left, 0.5);
            Assert.Equal(card100.Top * 1.5, card150.Top, 1.0);
            big.Close();
        });
    }

    [Fact]
    public void Choosing_a_setting_on_its_card_changes_it_at_once() {
        app.Run(() => {
            var window = Open(new Shape(1138, 663, 100, true, true));
            window.Go("screen", null);
            window.PageForChecks();
            var themeCard = All<Border>(window).First(b => b.Classes.Contains("card") && (string?)b.Tag == "theme");
            var choices = themeCard.GetVisualDescendants().OfType<Button>().ToList();
            Assert.Equal(3, choices.Count);
            Assert.Contains("chosen", choices[1].Classes);
            choices[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(AppState.Settings.LightTheme);
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
            Assert.Contains("chosen", choices[2].Classes);
            Assert.DoesNotContain("chosen", choices[1].Classes);

            // The language card changes every text on screen without reopening the window.
            var languageCard = All<Border>(window).First(b => b.Classes.Contains("card") && (string?)b.Tag == "language");
            var english = languageCard.GetVisualDescendants().OfType<Button>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("English") == true));
            english.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(L.Korean);
            Assert.Equal(FolderTexts.Options.En, window.Title);
            Assert.Contains(All<TextBlock>(window), t => t.Text == "Screen, language");
            Assert.DoesNotContain(All<TextBlock>(window), t => t.Text == "화면·언어");
            window.Close();
        });
    }

    [Fact]
    public void A_notice_closes_by_itself_and_a_working_one_too() {
        app.Run(() => {
            var window = Open(new Shape(1138, 663, 100, true, true));
            long id = window.Notices.Show(new Notice("제목", "설명"));
            Assert.NotNull(window.Notices.Showing);
            Assert.True(window.Notices.ClockRunning);
            Assert.True(window.Notices.Card.IsVisible);
            window.Notices.Close(id);
            Assert.Null(window.Notices.Showing);

            long busy = window.Notices.Show(new Notice("만드는 중이에요…", Kind: NoticeKind.Busy));
            Assert.True(window.Notices.ClockRunning);    // it goes out of sight after two seconds; its work goes on
            long newer = window.Notices.Show(new Notice("다 됐어요", Kind: NoticeKind.Done));
            window.Notices.Close(busy);                  // closing the older one leaves the newer one up
            Assert.Equal("다 됐어요", window.Notices.Showing?.Title);
            window.Notices.Close(newer);

            // A card opens something only through its button.
            int pressed = 0;
            window.Notices.Show(new Notice("버튼") { Actions = [new NoticeAction("확인", () => pressed++)] });
            Dispatcher.UIThread.RunJobs();
            ((Button)window.Notices.Buttons.Children[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, pressed);
            Assert.Null(window.Notices.Showing);

            // While a large view is up the notice is said there instead, and no card shows.
            Notice? said = null;
            window.Notices.Redirect = n => { said = n; return true; };
            window.Notices.Show(new Notice("모서리 글자"));
            Assert.Equal("모서리 글자", said?.Title);
            Assert.Null(window.Notices.Showing);
            window.Close();
        });
    }

    [Fact]
    public void A_notice_sent_to_the_large_view_leaves_the_card_that_was_up_to_its_own_clock() {
        app.Run(() => {
            var window = Open(new Shape(1138, 663, 100, true, true));
            long busy = window.Notices.Show(new Notice("만드는 중이에요…", Kind: NoticeKind.Busy));
            Assert.True(window.Notices.Card.IsVisible);
            Assert.True(window.Notices.IsShowing(busy));
            Assert.False(window.Notices.GoingAway);
            // A large view comes up and takes over the notices. The working card must not stay stuck on screen.
            window.Notices.Redirect = _ => true;
            window.Notices.Show(new Notice("모서리 글자"));
            Assert.True(window.Notices.IsShowing(busy));
            Assert.True(window.Notices.ClockRunning);   // it goes by itself
            window.Close();
        });
    }

    [Fact]
    public void A_number_box_that_was_only_clicked_never_writes_its_old_number_back() {
        app.Run(() => {
            var window = Open(new Shape(1138, 663, 100, true, true));
            window.Go("screen", null);
            window.PageForChecks();
            var card = All<Border>(window).First(b => b.Classes.Contains("card") && (string?)b.Tag == "uiScale");
            var box = card.GetVisualDescendants().OfType<TextBox>().Single();
            var reset = card.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("choice"));
            box.Focus();
            Assert.True(box.IsFocused);
            // The window was shown a moment before the saved settings arrived: 150 comes in while the cursor is in the box.
            AppState.UseForChecks(AppState.Settings.With(AppSettings.UiScale, 150));
            Assert.Equal("150", box.Text);
            reset.Focus();   // the person clicks somewhere else without having typed
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(150, AppState.Settings.Get(AppSettings.UiScale));

            // What the person is typing is left alone when a setting changes under it, and is theirs to commit.
            box.Focus();
            box.Text = "13";
            AppState.UseForChecks(AppState.Settings.With(AppSettings.Theme, AppSettings.ThemeDark));
            Assert.Equal("13", box.Text);
            box.Text = "130";
            reset.Focus();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(130, AppState.Settings.Get(AppSettings.UiScale));
            window.Close();
        });
    }

    [Fact]
    public async Task What_the_person_chose_before_the_records_were_read_is_kept_and_saved() {
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", Guid.NewGuid().ToString("N"));
        try {
            // On the disk from an earlier run: light colors and 150%.
            var paths = new AppPaths(folder);
            var earlier = await AlbumPlayer.App.Background.Startup.Begin(paths);
            await earlier.Library.SaveSettings(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.UiScale, 150));
            await AlbumPlayer.App.Background.Startup.Close(null, earlier.Library, earlier.Cache);

            // This run: the window is up with first values, the person picks dark, and only then the records arrive.
            var reading = AlbumPlayer.App.Background.Startup.Begin(paths);
            app.Run(() => {
                AppState.ResetForChecks();
                AppState.Change(AppSettings.Theme, AppSettings.ThemeDark);
            });
            var result = await reading;
            app.Run(() => {
                AppState.Arrive(result);
                Assert.False(AppState.Settings.LightTheme);                       // the choice just made stands
                Assert.Equal(150, AppState.Settings.Get(AppSettings.UiScale));    // the rest comes from the disk
            });
            await AlbumPlayer.App.Background.Startup.Close(null, result.Library, result.Cache);

            var again = await AlbumPlayer.App.Background.Startup.Begin(paths);
            Assert.False(again.Settings.LightTheme);                              // and it was saved
            Assert.Equal(150, again.Settings.Get(AppSettings.UiScale));
            await AlbumPlayer.App.Background.Startup.Close(null, again.Library, again.Cache);
        } finally {
            app.Run(AppState.ResetForChecks);
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task Closing_before_the_records_arrived_still_closes_them() {
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.UiTests", Guid.NewGuid().ToString("N"));
        try {
            var reading = AlbumPlayer.App.Background.Startup.Begin(new AppPaths(folder));
            // The window is closed at once: the program knows of no stores yet, only of the reading under way.
            await AlbumPlayer.App.Background.Startup.Close(reading, null, null);
            var result = await reading;
            Assert.True(result.Library.Closed.IsCompleted);
            Assert.True(result.Cache.Closed.IsCompleted);
            var wal = new FileInfo(Path.Combine(folder, "library.sqlite-wal"));
            Assert.False(wal.Exists && wal.Length > 0);
        } finally {
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Every command with two of the longest keys, and all ten skips.
    static SettingsSnapshot WithLongKeys(SettingsSnapshot settings) {
        var chords = new[] { KeyMods.Ctrl | KeyMods.Alt | KeyMods.Shift, KeyMods.Ctrl | KeyMods.Alt,
                KeyMods.Ctrl | KeyMods.Shift, KeyMods.Alt | KeyMods.Shift }
            .SelectMany(m => Enum.GetValues<KeyCode>().Where(k => !Commands.Fixed.Contains(k) && k != KeyCode.None && k != KeyCode.IntlBackslash).OrderByDescending(k => KeyNames.Label(k).Length).Select(k => new KeyChord(k, m))).ToArray();
        var map = KeyMap.Defaults;
        int next = 0;
        foreach (var command in Commands.Viewer) map = map.With(command, chords[next++]).WithSecond(command, chords[next++]);
        return settings.WithViewerKeys(map).With(AppSettings.SkipCount, AppSettings.SkipCount.Max);
    }

    [Fact]
    public void Two_long_keys_on_every_line_are_not_cut() {
        var problems = app.Run(() => {
            var found = new List<string>();
            foreach (var shape in AllShapes()) {
                var window = Open(shape);
                try {
                    AppState.UseForChecks(WithLongKeys(AppState.Settings));
                    window.Go("advanced", null);
                    window.PageForChecks();
                    Dispatcher.UIThread.RunJobs();
                    Inspect(window, shape, found);
                } finally { window.Close(); AppState.UseForChecks(SettingsSnapshot.Empty); Dispatcher.UIThread.RunJobs(); }
            }
            return found;
        });
        Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
    }

    [Fact]
    public void Closed_windows_are_let_go() {
        app.Run(() => {
            for (int i = 0; i < 3; i++) { Open(new Shape(960, 672, 100, true, true)).Close(); Dispatcher.UIThread.RunJobs(); }
        });
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int afterThree = app.Run(() => Tx.Followed);
        app.Run(() => { for (int i = 0; i < 6; i++) { Open(new Shape(960, 672, 100, true, true)).Close(); Dispatcher.UIThread.RunJobs(); } });
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int afterNine = app.Run(() => Tx.Followed);
        // Controls that follow the language or a setting are held weakly: opening and closing more windows must
        // not pile them up. (One window's worth may still be around: the toolkit keeps hold of the last one.)
        Assert.True(afterNine <= afterThree + 200, $"followed texts grew from {afterThree} to {afterNine}");
        Assert.True(afterNine <= 400, $"closed windows are still held: {afterNine} texts followed after nine windows were closed");
        // (One window's worth is one card per setting and a few more; nine windows' worth would be nine times that.)
        int cards = app.Run(() => AppState.Followed);
        Assert.True(cards <= AppSettings.All.Count + 12, $"closed windows' setting cards are still held: {cards} for {AppSettings.All.Count} settings");
    }
}
