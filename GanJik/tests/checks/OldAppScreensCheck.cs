using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>What is shown about bringing things over from the old app: the line, the cards, the window that comes once, the keys,
/// and that somebody without the old app sees none of it. (Made-up records in a folder of the check's own.)</summary>
public static class OldAppScreensCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);
    static IEnumerable<T> All<T>(Avalonia.Visual root) where T : Avalonia.Visual => root.GetVisualDescendants().OfType<T>();
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static Button? Named(Avalonia.Visual root, LocalText label) => All<Button>(root).FirstOrDefault(b => b.IsEffectivelyVisible && b.Content is string s && s == label.Now);
    static string Text(Avalonia.Visual root) => string.Join(" / ", All<TextBlock>(root).Where(t => t.IsEffectivelyVisible).Select(t => (t.Text ?? "").Replace("\u2060", "")));
    static Task Press(Window w, Key key, PhysicalKey at) {
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = at, Source = w });
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, PhysicalKey = at, Source = w });
        return Settle(w, 250);
    }

    static async Task Pictures(Window window, string name, (double W, double H)[] sizes, Action? before = null) {
        foreach (bool dark in new[] { false, true })
            foreach (bool korean in new[] { true, false }) {
                AppState.Change(AppSettings.Theme, dark ? AppSettings.ThemeDark : AppSettings.ThemeLight);
                AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
                foreach (var (w, h) in sizes) {
                    Place(window, w, h);
                    await Settle(window, 250);
                    before?.Invoke();
                    await Settle(window, 150);
                    await Snap(window, $"old-{name}-{w:0}-{(korean ? "ko" : "en")}-{(dark ? "dark" : "light")}");
                }
            }
        AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
    }

    public static async Task Run() {
        Say("== what is shown about bringing things over ==");
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        string old = Path.Combine(room.Data, "LoveMyShelf"), media = Path.Combine(room.Data, "파일");
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "together");
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        try {
            Directory.CreateDirectory(media);
            await Task.Run(() => OldAppCheck.Media(media, room.Ffmpeg));
            if (!await Task.Run(() => OldAppCheck.RunMaker("make", old, media))) return;
            // ----- where it is looked for: the real place only by the program in its own place -----
            string real = AppPaths.DefaultRoot();
            Func<IReadOnlyList<string>>? Where(string root, params string[] args) => Startup.WhereOldAppIs(StartArgs.Parse(args), new AppPaths(root));
            Check(Where(room.Data, "--data", room.Data) == null && Where(real, "--data", real) == null && Where(real, "--nofocus") == null && Where(real, "--check", "startup") == null && Where(room.Data) == null,
                "a program with --data, and a check, looks nowhere");
            Check(Where(room.Data, "--data", room.Data, "--oldapp", old)!().SequenceEqual([old]) && Where(room.Data, "--data", room.Data, "--oldapp", room.Media)!().Count == 0 && Where(real, "--oldapp", old)!.Method.Name == "RealRoots",
                "with --data it looks where it is told; and only the program itself knows the real place");
            // ----- somebody without the old app -----
            var window = FolderWindows.Open(AlbumPlayer.Core.Place.Everything)!;
            Place(window, 1280, 672);
            await Task.Run(catalog.StartOldApp);
            await Settle(window, 400);
            Check(!catalog.OldAppThere && window.OldOfferForChecks == null, "without the old app the folder window has no line");
            var options = OptionsWindow.Open(window, "backup");
            string Cards(string chapter) { options.Go(chapter, null); return string.Join(" ", All<Border>(options.PageForChecks()).Select(b => b.Tag as string).OfType<string>()) + "|" + Text(options.PageForChecks()); }
            Check(!Cards("backup").Contains("LoveMyShelf") && !Cards("advanced").Contains("LoveMyShelf") && !Cards("advanced").Contains("oldKeys"), "and nothing of it is in Settings & Guide");
            options.Close();

            // ----- with it -----
            catalog.FindOldApp = () => [old];
            await Task.Run(catalog.StartOldApp);
            Check(await Until(() => window.OldOfferForChecks is { IsVisible: true }), "with it, the line is there");
            await Pictures(window, "line", [(1280, 672), (1138, 663), (960, 672)]);
            Place(window, 1280, 672);
            await Settle(window, 200);
            Check(catalog.Model.Covers.Count() == 0 && !catalog.OldAppRan, "nothing happens before it is pressed");
            Click(Named(window.OldOfferForChecks!, OldAppTexts.Bring)!);
            Check(window.Notices.Showing?.Title == OldAppTexts.Started.Now, "pressed: \"" + window.Notices.Showing?.Title + "\"");
            await Settle(window, 60);
            Check(window.OldOfferForChecks is { IsVisible: false }, "the line is gone");
            Check(await Until(() => OldAppWindow.OpenForChecks != null, 120000) && !catalog.OldAppRunning, "when all of it is in, the window about it comes by itself");
            if (OldAppWindow.OpenForChecks is not { } guide) return;
            Check(guide.ShowActivated == AlbumPlayer.App.Shell.AppWindow.Up.Any(w => w.IsActive) || !guide.ShowActivated, "it takes no keyboard while the program is not in front");
            Place(guide, 660, 672);
            await Until(() => Text(guide).Contains("24"), 5000);
            Say("      " + Text(guide));
            await Pictures(guide, "guide", [(660, 672), (420, 663)], () => guide.ScrollerForChecks.Offset = default);
            Click(All<Button>(guide).First(b => b.Content is string s && s.StartsWith("못 가져온 것")));
            await Settle(guide, 200);
            Check(Text(guide).Contains(OldAppTexts.LeftDrive.Ko) && Text(guide).Contains("other.jpg"), "what did not come says why, with the names");
            await Pictures(guide, "guide2", [(660, 672)], () => guide.ScrollerForChecks.Offset = new Avalonia.Vector(0, 560));
            await Pictures(guide, "guide3", [(660, 672)], () => guide.ScrollerForChecks.ScrollToEnd());

            // ----- the keys -----
            AppState.ChangeKeys(KeyMap.Defaults.With(Commands.Find("mute")!, new KeyChord(KeyCode.D1)));
            var before = AppState.Settings.ViewerKeys();
            await Settle(guide, 150);
            Click(Named(guide, OldAppTexts.KeysUse)!);
            await Settle(guide, 150);
            var now = AppState.Settings.ViewerKeys();
            Check(OldAppKeys.InForce(now) && KeyNames.Label(now.ChordOf(Commands.Find("mute")!)) == "1" && Named(guide, OldAppTexts.KeysUse) == null, "the keys are the old app's, and mine is mine; made room: " +
                string.Join(", ", OldAppKeys.Changes(before, now).Skip(OldAppKeys.Meant.Count).Select(c => c.Command.Name.Now + " " + KeyNames.Label(c.After))));
            await Snap(guide, "old-keys-used");
            guide.Close();
            string video = Path.Combine(media, "둘째", "film.mp4");
            var viewer = ViewerWindows.Open(catalog, [new ViewerItem(video, "film.mp4", FileKinds.Of(video), new FileInfo(video).Length)], 0, null)!;
            Place(viewer, 1138, 663);
            await Until(() => viewer.Status is { Showing: true, Motion: true });
            bool whole = viewer.IsFullScreen;
            await Press(viewer, Key.Enter, PhysicalKey.Enter);
            Check(viewer.IsFullScreen == whole, "Enter is not the full screen now");
            await Press(viewer, Key.F11, PhysicalKey.F11);
            Check(viewer.IsFullScreen != whole, "F11 is");
            await Press(viewer, Key.F11, PhysicalKey.F11);
            Check(viewer.IsFullScreen == whole, "and back");
            // Enter, / \ [ ] Backspace , . ; are the old app's: those who had them take the free number keys in turn, and full
            // screen comes last of them (9).
            await Press(viewer, Key.D9, PhysicalKey.Digit9);
            Check(KeyNames.Of(now, "fullScreen") == "9" && viewer.IsFullScreen != whole, $"and so is the key it has instead ({KeyNames.Of(now, "fullScreen")}; full screen {viewer.IsFullScreen})");
            await Press(viewer, Key.D9, PhysicalKey.Digit9);
            await Press(viewer, Key.OemOpenBrackets, PhysicalKey.BracketLeft);
            viewer.Engine!.Seek(4000);
            await Task.Delay(400);
            await Press(viewer, Key.OemCloseBrackets, PhysicalKey.BracketRight);
            Check(viewer.Engine!.Scene()?.Part != null, $"[ and ] are the part's start and end ({viewer.Status.PartStartMs} to {viewer.Status.PartEndMs}; [ is {KeyNames.Of(AppState.Settings.ViewerKeys(), "partStart")})");
            await Press(viewer, Key.Back, PhysicalKey.Backspace);
            Check(await Until(() => viewer.Engine!.Scene()?.Part == null, 3000), "Backspace clears it");
            // It ends while a video is up: no window comes over it. The notice goes by itself after a few seconds, so it is
            // said as a line in the video's corner, as the folder window's other short notices are while a video is in front.
            AppState.Remember("oldGuide", "wait");
            viewer.Engine!.SetPaused(true);
            await Until(() => !catalog.Playing.Busy, 5000);
            await catalog.BringOldApp();
            Check(await Until(() => viewer.Engine!.NoteForChecks == OldAppTexts.AllCame.Now, 4000) && OldAppWindow.OpenForChecks == null,
                $"while a video is up it is said in the video's corner, and nothing opens (corner: \"{viewer.Engine!.NoteForChecks}\"; a window opened: {OldAppWindow.OpenForChecks != null})");
            await Settle(window, 500);
            await Snap(window, "old-card-waits");
            var ending = viewer.Engine!.Ended;
            viewer.Close();
            await Task.WhenAny(ending, Task.Delay(4000));
            options = OptionsWindow.Open(window, "advanced", "oldKeys");
            Place(options, 1138, 663);
            await Settle(options, 300);
            var keysCard = All<Border>(options.PageForChecks()).First(b => Equals(b.Tag, "oldKeys"));
            Click(Named(keysCard, OldAppTexts.KeysBack)!);
            await Settle(options, 200);
            Check(OldAppKeys.Write(AppState.Settings.ViewerKeys()) == OldAppKeys.Write(before), "[되돌리기] gives back the keys from before");
            AppState.ChangeKeys(KeyMap.Defaults);
            await Pictures(options, "keys", [(1280, 672), (1138, 663), (960, 672)], () => options.Go("advanced", "oldKeys"));

            // ----- the card, pressed again, stopped, and gone on with -----
            options.Go("backup", "oldApp");
            await Settle(options, 300);
            await Pictures(options, "card", [(1280, 672), (1138, 663), (960, 672)], () => options.Go("backup", "oldApp"));
            Border Card() => All<Border>(options.PageForChecks()).First(b => Equals(b.Tag, "oldApp"));
            options.Go("backup", "oldApp");
            await Settle(options, 200);
            Say("      " + Text(Card()));
            Click(Named(Card(), OldAppTexts.Again)!);
            Check(await Until(() => !catalog.OldAppRunning && window.Notices.Showing?.Title == OldAppTexts.NothingNew.Now, 20000), "pressed again: \"" + window.Notices.Showing?.Title + "\"");
            var playing = new object();
            catalog.Playing.Set(playing, true);
            await Until(() => Named(Card(), OldAppTexts.Again) != null, 3000);
            Click(Named(Card(), OldAppTexts.Again)!);
            await Until(() => catalog.OldAppRunning);
            await Settle(options, 400);
            Check(Named(Card(), OldAppTexts.Stop) != null && Named(Card(), OldAppTexts.Again) == null, "while it goes on the card has [멈추기]: " + Text(Card()));
            await Snap(options, "old-card-runs");
            Click(Named(Card(), OldAppTexts.Stop)!);
            catalog.Playing.Set(playing, false);
            Check(await Until(() => catalog.OldAppStopped && window.Notices.Showing?.Title == OldAppTexts.StoppedNotice.Now, 10000), "stopped: \"" + window.Notices.Showing?.Title + "\"");
            await Settle(options, 200);
            Check(Named(Card(), OldAppTexts.GoOn) != null, "the card has [이어서 가져오기]");
            options.Close();
            Check(window.OldOfferForChecks is { IsVisible: false }, "and the line stays away");
            await Snap(window, "old-stopped");
            window.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            OptionsWindow.OpenForChecks?.Close();
            OldAppWindow.OpenForChecks?.Close();
            foreach (var v in ViewerWindows.Open_.ToArray()) v.Close();
            foreach (var w in FolderWindows.Open_.ToArray()) w.Close();
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await NightCheck.Close(room);
        }
    }
}
