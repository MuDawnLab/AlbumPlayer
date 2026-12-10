using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>
/// The options while other windows are open: a number back to its first value and back again, the speaker cards, the
/// folders' view and the sort in an open folder window, and which chapter F1 opens. Only made-up files on C:; no drive
/// of this PC is looked at.
/// </summary>
public static class OptionsLiveCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);
    static IEnumerable<T> All<T>(Avalonia.Visual root) where T : Avalonia.Visual => root.GetVisualDescendants().OfType<T>();
    static string Says(TextBlock t) => (t.Text ?? "").Replace("⁠", "");
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void F1(Window w) => w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F1, PhysicalKey = PhysicalKey.F1, Source = w });
    static Border Card(OptionsWindow w, string section, string id) {
        w.Go(section, id);
        return All<Border>(w.PageForChecks()).First(b => Equals(b.Tag, id));
    }
    static List<Button> Choices(Border card) => All<Button>(card).Where(b => b.Classes.Contains("choice")).ToList();
    static Button Reset(Border card) => All<Button>(card).First(b => b.Content is string s && (s == Texts.Reset.Now || s == Texts.Undo.Now));
    static ViewerItem Item(string path) => new(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length);

    public static async Task Run() {
        Say("== the options, with other windows open ==");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "optlive-" + Guid.NewGuid().ToString("N")[..8]);
        string photos = await Task.Run(() => MadeUp.PhotoFolder("강아지 사진", 240));
        var videos = await Task.Run(TestMedia.Videos);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(root, before: MadeUp.NoDrives);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        try {
            await Numbers();
            await Speakers(catalog, videos);
            // ----- an open folder window follows -----
            var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(photos), null)!;
            Place(folder, 1138, 663);
            await Until(() => folder.View.Result.Tiles.Count == 240);
            var options = OptionsWindow.Open(folder);
            double before = folder.Pane.ContentHeight(600);
            Click(Choices(Card(options, "browse", "folderView"))[5]);
            Check(folder.Pane.View == FolderViewKind.Details && folder.Pane.ContentHeight(600) != before, "the folders' view chosen in the options is the open window's");
            Click(Choices(Card(options, "browse", "sort"))[0]);
            Click(Choices(Card(options, "browse", "direction"))[0]);
            await Settle(folder, 300);
            string first = folder.View.Result.Tiles[0].Name;
            Click(Choices(Card(options, "browse", "direction"))[1]);
            await Settle(folder, 300);
            Check(folder.View.Query is { Sort: SortKind.Name, Descending: true } && folder.View.Result.Tiles[^1].Name == first, "and so are the sort and its direction: " + first + " is last now");
            Check(Choices(Card(options, "browse", "sort"))[0].Classes.Contains("chosen"), "the options say so");
            options.Close();
            // ----- F1 -----
            string Chapter() => OptionsWindow.OpenForChecks is { } w ? w.ChapterForChecks : "(none)";
            async Task Opens(Window w, string want, string what) {
                F1(w);
                await Task.Delay(60);
                // (A chapter that has parts in the contents opens at its first part.)
                Check(Chapter() == want || Chapter().StartsWith(want + ".", StringComparison.Ordinal), "F1 in " + what + ": " + Chapter());
                OptionsWindow.OpenForChecks?.Close();
            }
            await Opens(folder, "browse", "a folder window");
            folder.Go(AlbumPlayer.Core.Place.Uncovered);
            await Opens(folder, "uncovered", "the thumbnail X collection");
            folder.Go(AlbumPlayer.Core.Place.Similar);
            await Opens(folder, "tidy", "the similar photos");
            folder.Close();
            var viewer = ViewerWindows.Open(catalog, [Item(videos[0])], 0, null)!;
            Place(viewer, 1138, 663);
            await Until(() => viewer.Status.Showing);
            await Opens(viewer, "large", "the large view");
            viewer.Close();
            await Task.Delay(500);
            var making = ViewerWindows.MakeCover(catalog, new AlbumPlayer.App.Covers.CoverRequest { Path = videos[0] }, null, null)!;
            Place(making, 1138, 663);
            Check(await Until(() => making.Status.Cover != null && making.PaneForChecks.IsOn), "the thumbnail column is open");
            await Opens(making, "editor", "the thumbnail column");
            making.Close();
            await Task.Delay(500);
            var moving = MovingHere.Open(null, catalog, new MovingStart { Path = videos[0] });
            Place(moving, 1138, 663);
            await Task.Delay(600);
            await Opens(moving.Shell!, "gif", "the GIF window");
            moving.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            foreach (var open in ViewerWindows.Open_.ToArray()) { var ending = open.Engine?.Ended; open.Close(); if (ending != null) await Task.WhenAny(ending, Task.Delay(4000)); }
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            OptionsWindow.ReadSpeakers = SpeakerList.Read;
            OptionsWindow.ReadMonitors = Monitors.All;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }

    public static async Task OnlyNumbers() {
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        await Numbers();
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }

    // Every number: back to the first value, back again; another value in between forgets the old one.
    static async Task Numbers() {
        AppState.Change(AppSettings.UncoveredRange, AppSettings.UncoveredComputer);
        var w = new OptionsWindow();
        Place(w, 1280, 672);
        w.Show();
        await Settle(w, 200);
        int ok = 0, all = 0;
        var numbers = w.SettingsForChecks.OfType<NumberSetting>().Distinct().Where(d => d != AppSettings.SkipCount).ToList();
        // (A setting can stand on more than one page, a chapter's and the one above it: each card is tried, each setting counted once.)
        var seen = new HashSet<string>();
        foreach (string section in w.SectionIds) {
            w.Go(section, null);
            var page = w.PageForChecks();
            foreach (var def in numbers) {
                if (All<Border>(page).FirstOrDefault(b => Equals(b.Tag, def.Key)) is not { } card) continue;
                all++;
                seen.Add(def.Key);
                int odd = def.Default + def.Step <= def.Max ? def.Default + def.Step : def.Default - def.Step;
                int Now() => AppState.Settings.Get(def);
                AppState.Change(def, odd);
                Click(Reset(card));
                bool good = Now() == def.Default && Reset(card).Content as string == Texts.Undo.Now;
                Click(Reset(card));
                good &= Now() == odd && Reset(card).Content as string == Texts.Reset.Now;
                if (Choices(card).FirstOrDefault(b => All<TextBlock>(b).Any(t => Says(t) == "기본값")) is { } badge) {
                    Click(badge);
                    good &= Now() == def.Default;
                    Click(badge);
                    good &= Now() == odd;
                    Click(badge);
                    AppState.Change(def, def.Min == def.Default ? def.Max : def.Min);
                    AppState.Change(def, def.Default);
                    Click(badge);
                    good &= Now() == def.Default;
                }
                AppState.Change(def, def.Default);
                if (good) ok++; else Fail("the number " + def.Key + " does not go back and forth");
            }
        }
        Check(ok == all && seen.Count == numbers.Count, $"{ok} of {all} cards ({seen.Count} of {numbers.Count} numbers): back to the first value and back again, by the button and by the Default card"
            + (seen.Count < numbers.Count ? "; not found: " + string.Join(", ", numbers.Select(d => d.Key).Where(k => !seen.Contains(k))) : ""));
        // The biggest size of a GIF: a number with a point; 0 is no limit.
        var limit = Card(w, "gif", "movingLimit");
        double Mb() => AppState.Settings.Get(AppSettings.MovingLimit);
        var box = All<TextBox>(limit).Single();
        void Type(string t) { box.Focus(); box.Text = t; box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, PhysicalKey = PhysicalKey.Enter, Source = box }); }
        Check(Mb() == 0 && Choices(limit)[0].Classes.Contains("chosen"), "a GIF's size: no limit at first");
        Type("7.5");
        bool typed = Mb() == 7.5;
        await Settle(w, 100);
        await Snap(w, "limit-ko");
        Click(Reset(limit));
        bool first = Mb() == 0;
        Click(Reset(limit));
        bool back = Mb() == 7.5;
        Click(Choices(limit)[0]);
        Click(Choices(limit)[0]);
        Check(typed && first && back && Mb() == 7.5, "7.5 is kept, back to no limit and back again, by the button and by the Default card");
        Type("0.001");
        Check(Mb() == 0.01, "a very small number does not become 'no limit': " + Mb());
        Type("0");
        Check(Mb() == 0, "0 is no limit");
        foreach (bool korean in new[] { true, false })
            foreach (int width in new[] { 1280, 1138, 960 }) {
                AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
                w.Width = width;
                Card(w, "gif", "movingLimit");
                await Settle(w, 120);
                await Snap(w, $"limit-{(korean ? "ko" : "en")}-{width}");
            }
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.Change(AppSettings.SceneStep, 350);
        var scene = Card(w, "video", "sceneStep");
        Click(Reset(scene));
        await Settle(w, 100);
        await Snap(w, "number-undo-ko");
        AppState.Change(AppSettings.UiScale, 150);
        w.Width = 960;
        Card(w, "video", "sceneStep");
        await Settle(w, 150);
        await Snap(w, "number-undo-ko-150");
        AppState.Change(AppSettings.UiScale, 100);
        w.Close();
    }

    static MonitorSpot Monitor(string key, int left, int width) => new(key, new WindowTools.Edges(left, 0, left + width, 1080), new WindowTools.Edges(left, 0, left + width, 1040));

    static async Task Speakers(Catalog catalog, IReadOnlyList<string> videos) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var real = await Task.Run(SpeakerList.Read);
        Say($"      this PC's speakers: {real.Count}, read behind in {clock.ElapsedMilliseconds} ms");
        // Made-up ones, for the pictures and for what is unplugged.
        OptionsWindow.ForgetSpeakersForChecks();
        OptionsWindow.ReadMonitors = () => [Monitor("one", 0, 1920), Monitor("two", 1920, 2560)];
        using var gate = new ManualResetEventSlim();
        OptionsWindow.ReadSpeakers = () => { gate.Wait(5000); return [("wasapi/a", "스피커(Realtek Audio)"), ("wasapi/b", "헤드셋(USB Audio)")]; };
        AppState.Remember("speaker.two", "wasapi/gone\n거실 스피커(BT)");
        // (The speakers stand in the viewer's chapter on subtitles, sound and speakers.)
        var w = OptionsWindow.Open(null, "large.sub");
        Place(w, 1280, 672);
        await Settle(w, 100);
        w.PageForChecks();
        Check(w.SpeakerCardsForChecks.Count == 0, "the page is up while the speakers are still being read");
        gate.Set();
        Check(await Until(() => w.SpeakerCardsForChecks.Count == 2), "then a card for each monitor");
        foreach (bool korean in new[] { true, false }) {
            AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
            foreach (var (width, height) in new[] { (1280, 672), (1138, 663), (960, 672) }) {
                w.Width = width;
                w.Height = height;
                await Settle(w, 150);
                for (int n = 0; n < 2; n++) {
                    w.Go("large.sub", "speaker" + n);
                    await Settle(w, 120);
                    await Snap(w, $"speakers{n}-{(korean ? "ko" : "en")}-{width}");
                }
            }
        }
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
        w.Go("large.sub", "speaker1");
        w.PageForChecks();
        var two = (Border)w.SpeakerCardsForChecks[1];
        Check(All<TextBlock>(two).Any(t => t.IsEffectivelyVisible && Says(t).Contains("거실 스피커(BT) (지금은 연결되어 있지 않아서")) && AppState.Settings.Ui("speaker.two").StartsWith("wasapi/gone"), "one that is unplugged is named and kept");
        w.Go("all", null);
        w.PageForChecks();
        await Settle(w, 100);
        Check(All<TextBlock>(w.PageForChecks()).Any(t => Says(t).Contains("왼쪽 모니터 (1920×1080)의 소리")), "the overview has them");
        Card(w, "large.sub", "speaker0");
        Click(Choices((Border)w.SpeakerCardsForChecks[0])[2]);
        Check(SpeakerChoices.DeviceFor(AppState.Settings, "one") == "wasapi/b" && SpeakerChoices.NameFor(AppState.Settings, "one") == "헤드셋(USB Audio)", "what is chosen is kept as the controls window keeps it");
        SpeakerChoices.Choose("one", "wasapi/a", "스피커(Realtek Audio)");
        Check(Choices((Border)w.SpeakerCardsForChecks[0])[1].Classes.Contains("chosen"), "and what the controls window chooses shows here at once");
        w.Close();
        // The real ones, with a video on (no sound).
        if (real.Count == 0) { Say("      (no speaker here: not tried with a video)"); return; }
        // (The real ones from here on; a reading of the made-up list still under way for the window just closed lands first,
        // and then what was read is forgotten.)
        OptionsWindow.ReadSpeakers = SpeakerList.Read;
        OptionsWindow.ReadMonitors = Monitors.All;
        await Task.Delay(500);
        OptionsWindow.ForgetSpeakersForChecks();
        var viewer = ViewerWindows.Open(catalog, [Item(videos[0])], 0, null)!;
        Place(viewer, 1000, 600);
        await Until(() => viewer.Status.Showing && viewer.Status.Speakers.Count > 0);
        await Task.Delay(900);
        Check(viewer.Status.Speakers.SequenceEqual(real), "the list is the player's own");
        clock.Restart();
        w = OptionsWindow.Open(viewer, "large.sub");
        Say($"      opened in {clock.ElapsedMilliseconds} ms");
        Place(w, 1138, 663);
        await Until(() => { w.PageForChecks(); return w.SpeakerCardsForChecks.Count > 0; });
        int at = Monitors.All().FindIndex(m => m.Key == viewer.MonitorKey);
        string SpeakerWords() => $"monitor \"{viewer.MonitorKey}\" kept \"{SpeakerChoices.DeviceFor(AppState.Settings, viewer.MonitorKey)}\", window {viewer.WindowState}; card {at} of {w.SpeakerCardsForChecks.Count}: " + string.Join(" | ", Choices((Border)w.SpeakerCardsForChecks[at]).Select(c => (c.Classes.Contains("chosen") ? "*" : "") + string.Join(" ", c.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).Take(1))));
        Card(w, "large.sub", "speaker" + at);
        Click(Choices((Border)w.SpeakerCardsForChecks[at])[1]);
        Check(await Until(() => viewer.Status.Speaker == real[0].Device), $"chosen in the options, the video's sound goes there at once (\"{viewer.Status.Speaker}\", wanted \"{real[0].Device}\"; {SpeakerWords()})");
        Click(Choices((Border)w.SpeakerCardsForChecks[at])[0]);
        Check(await Until(() => viewer.Status.Speaker == ""), "and back to the Windows default");
        viewer.ChooseSpeaker(real[^1].Device, real[^1].Name);
        Check(Choices((Border)w.SpeakerCardsForChecks[at])[real.Count].Classes.Contains("chosen"), $"chosen in the controls window, the options show it ({SpeakerWords()})");
        viewer.ChooseSpeaker("", "");
        w.Close();
        viewer.Close();
        await Task.Delay(500);
    }
}
