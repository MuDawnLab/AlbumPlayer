using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Styling;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class WorkspaceCheck {
    static T Open<T>() where T : AppWindow => AppWindow.Up.OfType<T>().Single();
    static IEnumerable<T> In<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static string Label(Button button) => button.Content is TextBlock text ? text.Text ?? "" : button.Content?.ToString() ?? "";
    static Button Find(Visual root, string part) => In<Button>(root).First(b => b.IsEffectivelyVisible && Label(b).Contains(part));
    static Task<bool> Until(Func<bool> condition) => MadeUp.Until(condition, 8000);
    static async Task Independent(AppWindow window) {
        var at = window.Position;
        window.Position = new PixelPoint(at.X + 9, at.Y + 6);
        await Settle(window);
        bool moved = window.Position != at;
        Click(window.TitleBar.MinimizeButton);
        await Task.Delay(130);
        Check(window.Owner == null && !window.IsDialog && window.ShowInTaskbar && moved && window.WindowState == WindowState.Minimized,
            window.GetType().Name + " independent, movable and minimized");
        window.WindowState = WindowState.Normal;
        await Settle(window);
    }

    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        try {
            var c = room.Catalog;
            var video = Path.Combine(room.Media, "test.mp4");
            var photo = Path.Combine(room.Media, "test-photo.jpg");
            File.Copy(TestMedia.RealFile("15030955_1080_1920_30fps.mp4")!, video);
            File.Copy(TestMedia.RealFile("1940532_5472_3648.jpg")!, photo);
            AppState.Change(AppSettings.ViewerTheme, AppSettings.ThemeLight);
            async Task<FolderWindow> Album() {
                var window = new FolderWindow(c, AlbumPlayer.Core.Place.Folder(room.Media));
                Place(window, 960, 600);
                window.Show();
                if (!await Until(() => window.Tiles.Tiles.Count == 2 && !window.View.Busy))
                    throw new InvalidOperationException("test folder did not open");
                return window;
            }
            var album = await Album();
            await Independent(album);
            var viewer = ViewerWindows.Open(c, [new ViewerItem(video, "test.mp4", MediaKind.Video)], 0, album)!;
            Check(await Until(() => viewer.Status.Showing), "viewer shows the sample");
            viewer.Engine!.SetPaused(true);
            viewer.Engine.Seek(3000);
            Check(await Until(() => viewer.Status.Paused && Math.Abs(viewer.Status.PositionMs - 3000) <= 1000.0 / 30), "paused on a known frame");
            foreach (bool lightAlbum in new[] { true, false }) {
                AppState.Change(AppSettings.Theme, lightAlbum ? AppSettings.ThemeLight : AppSettings.ThemeDark);
                AppState.Change(AppSettings.ViewerTheme, lightAlbum ? AppSettings.ThemeDark : AppSettings.ThemeLight);
                await Settle(viewer);
                await Settle(album);
                Check(album.ActualThemeVariant == (lightAlbum ? ThemeVariant.Light : ThemeVariant.Dark) &&
                    viewer.ActualThemeVariant == (lightAlbum ? ThemeVariant.Dark : ThemeVariant.Light) &&
                    album.TitleBar.ActualThemeVariant == album.ActualThemeVariant && viewer.TitleBar.ActualThemeVariant == viewer.ActualThemeVariant,
                    $"separate album and viewer themes, including title bars: {album.ActualThemeVariant} / {viewer.ActualThemeVariant}");
                await Snap(album, lightAlbum ? "album-light" : "album-dark");
                await Snap(viewer, lightAlbum ? "viewer-dark" : "viewer-light");
            }
            AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
            var previousKeys = AppState.Settings.ViewerKeys();
            double previousTime = AppState.Settings.Get(AppSettings.SkipSeconds);
            AppState.Change(AppSettings.SkipSeconds, 1.0);
            AppState.ChangeKeys(previousKeys.With(Commands.Back, new KeyChord(KeyCode.F6))
                .WithSecond(Commands.Back, new KeyChord(KeyCode.F7))
                .With(Commands.Forward, new KeyChord(KeyCode.F8)));
            viewer.Run("coverWindow");
            Check(await Until(() => viewer.Status.Cover != null && viewer.PaneForChecks.IsOn), "thumbnail editor opens");
            await Settle(viewer);
            var back = In<Button>(viewer).FirstOrDefault(b => Label(b).Contains("←") && Label(b).Contains("F6"));
            Check(back != null && Label(back).Contains("F7") && ToolTip.GetTip(back)?.ToString() is { } tip &&
                tip.Contains("F6") && tip.Contains("F7"), "both reassigned keys on the arrow and its tooltip");
            await Snap(viewer, "thumbnail-keys");
            var hand = new Hand(viewer);
            foreach (var (key, to) in new[] { (0x75, 2000), (0x76, 1000), (0x77, 2000) }) {
                await hand.Key(key);
                Check(await Until(() => Math.Abs(viewer.Status.PositionMs - to) <= 1000.0 / 30),
                    $"thumbnail F{key - 0x6f} reaches {to} ms (at {viewer.Status.PositionMs:F0})");
            }
            if (viewer.PaneForChecks.IsOn) await hand.Key(0x1B);
            Check(await Until(() => !viewer.PaneForChecks.IsOn), "thumbnail editor closes");
            AppState.ChangeKeys(previousKeys);
            AppState.Change(AppSettings.SkipSeconds, previousTime);
            var details = DetailsWindow.Open(album, c, album.Tiles.Tiles[0]);
            var face = FaceWindow.Open(c, album);
            BackupRestoreWindow.Open(album);
            var backup = Open<BackupRestoreWindow>();
            var subtitle = SubtitleGenDialog.Ask(album, SubtitleMakePlan.FromSettings(video, AppState.Settings, room.Paths));
            var chat = new AiTaskChatWindow(c, [video]);
            chat.Show(album);
            var guide = OptionsWindow.Open(album, "shortcuts");
            var length = ClipLengthWindow.Ask(album, 4, 1);
            var clip = Open<ClipLengthWindow>();
            clip.BoxForChecks.Text = "13";
            album.Tiles.SelectOnly([0]);
            Check(album.FileKeyForChecks(Key.F2, false), "F2 for one selection");
            var single = Open<RenameWindow>();
            single.BoxForChecks.Text = "renamed";
            var former = album.Tiles.Selected.Single().Path;
            var renamed = Path.Combine(room.Media, "renamed" + Path.GetExtension(former));
            album.Close();
            var editing = new AppWindow[] { viewer, details, face, backup, Open<SubtitleGenDialog>(), chat, guide, clip, single };
            Check(editing.All(w => w.IsVisible) && single.BoxForChecks.Text == "renamed" && clip.BoxForChecks.Text == "13",
                "closing the album preserves independent windows and inputs");
            foreach (var window in editing) await Independent(window);
            await Snap(single, "input-single");
            await Snap(clip, "input-length");
            Click(clip.ActionsForChecks.Children.OfType<Button>().Last());
            Check(await length == 13, "confirm length after closing the album");
            foreach (var window in editing.Take(6)) window.Close();
            await subtitle;
            Click(single.ActionsForChecks.Children.OfType<Button>().Last());
            Check(await Until(() => File.Exists(renamed) && !File.Exists(former) && AppWindow.PendingInput == null),
                "confirm F2 after the album closes");
            var next = await Album();
            next.Tiles.SelectOnly([0, 1]);
            Check(next.FileKeyForChecks(Key.F2, false), "F2 for both files");
            var many = Open<BatchNamesWindow>();
            In<TextBox>(many).First().Text = "batch-";
            next.Close();
            await Independent(many);
            await Snap(many, "input-batch");
            Click(many.ActionsForChecks.Children.OfType<Button>().Last());
            Check(await Until(() => Directory.GetFiles(room.Media, "batch-*").Length == 2 && AppWindow.PendingInput == null),
                "confirm batch F2 after the album closes");
            guide.Width = 640;
            guide.Height = 580;
            guide.Go("keys", "sceneBack");
            await Settle(guide);
            await Snap(guide, "shortcut-list");
            var map = AppState.Settings.ViewerKeys();
            AppState.ChangeKeys(map.With(Commands.SceneBack, new KeyChord(KeyCode.F7)).WithSecond(Commands.SceneBack, new KeyChord(KeyCode.F8)));
            await Settle(guide);
            var row = In<StackPanel>(guide.PageForChecks()).First(p => Equals(p.Tag, "sceneBack"));
            Check(In<TextBlock>(row).Any(b => b.Text == "F7") && In<TextBlock>(row).Any(b => b.Text == "F8"),
                "both current keys on the shortcuts page");
            await Snap(guide, "shortcut-changed");
            guide.Go("large", AppSettings.ViewWheel.Key);
            var card = In<Border>(guide.PageForChecks()).First(b => Equals(b.Tag, AppSettings.ViewWheel.Key));
            var number = In<TextBox>(card).First();
            number.Focus();
            await Settle(guide);
            string? before = number.Text;
            var offset = guide.ScrollerForChecks.Offset.Y;
            await new Hand(guide).Wheel(number, new Point(4, 4), 1);
            await Settle(guide);
            Check(number.Text == before && guide.ScrollerForChecks.Offset.Y < offset, "wheel scrolls a focused number without changing it");
            guide.Close();
            await FeedbackDraft();
            await Locales(room);
        } finally {
            Feedback.SenderWithReply = null;
            foreach (var window in AppWindow.Up.ToList()) window.Close();
            await NightCheck.Close(room);
        }
    }

    static async Task FeedbackDraft() {
        var a = new AiWorkPanel();
        var b = new AiWorkPanel();
        var left = new AppWindow { Body = a, Width = 480, Height = 560 };
        var right = new AppWindow { Body = b, Width = 480, Height = 560 };
        left.Show();
        right.Show();
        await Settle(left);
        var box = In<TextBox>(a).Single(t => t.AcceptsReturn);
        var other = In<TextBox>(b).Single(t => t.AcceptsReturn);
        var reply = In<TextBox>(a).Single(t => !t.AcceptsReturn);
        var version = In<CheckBox>(a).Single();
        const string address = "reply@example.invalid";
        box.Text = "테스트 의견";
        for (int i = 0; i < 3; ++i) {
            Click(Find(a, "의견 처리"));
            var info = a.ExplanationForChecks!;
            await Settle(info);
            if (i == 0) {
                await Snap(info, "feedback-info");
                await new Hand(info).Key(0x1B);
            } else if (i == 1) Click(Find(info, Texts.Close.Now));
            else Click(info.TitleBar.CloseButton);
            Check(await Until(() => a.ExplanationForChecks == null) && box.Text == other.Text && box.Text == "테스트 의견",
                "feedback draft survives closing explanation " + i);
        }
        string? message = null, email = null;
        var finish = new TaskCompletionSource<bool>();
        bool wait = false;
        Feedback.SenderWithReply = (text, value) => {
            message = text;
            email = value;
            return wait ? finish.Task : Task.FromResult(false);
        };
        async Task Press(Visual panel) {
            var send = In<Button>(panel).Single(button => button.Classes.Contains("chosen") && Label(button) == GuideTexts.AiSend.Now);
            message = null;
            Click(send);
            if (!await Until(() => message != null && (wait || send.IsEnabled))) throw new Exception("no mock submission");
        }
        await Press(a);
        Check(message == PlaceTexts.AppName + " " + AppInfo.Version + "\n테스트 의견" && email == "", "feedback with version and no email");
        Click(Find(a, "이메일"));
        reply.Text = address;
        version.IsChecked = false;
        await Press(a);
        Check(message == "테스트 의견" && email == address, "include a typed address and omit version");
        await Press(b);
        Check(email == "", "a second window never includes the other window's hidden address");
        Click(Find(a, "이메일"));
        Click(Find(a, GuideTexts.AiErrors.Now));
        await Settle(left);
        await Snap(left, "feedback-log");
        await Press(a);
        Check(message == box.Text && message!.Contains(GuideTexts.AiErrorsStart.Now) && email == "", "collapsed address omitted, only visible log in body");
        box.Text += "\n계속 작성";
        Click(Find(a, "오류기록 빼기"));
        Check(!box.Text.Contains(GuideTexts.AiErrorsStart.Now) && box.Text.EndsWith("계속 작성"), "remove log without deleting text below it");
        wait = true;
        await Press(a);
        left.Close();
        other.Text = "전송 중에도 남아야 할 새 초안";
        finish.SetResult(true);
        Check(await Until(() => In<Button>(b).Single(button => button.Classes.Contains("chosen")).IsEnabled) && other.Text == "전송 중에도 남아야 할 새 초안",
            "another window's changed draft survives a successful send");
        wait = false;
        ProblemBox.Open(right, ProblemCase.Any("test state"));
        var problem = Open<ProblemBox>();
        await Independent(problem);
        In<TextBox>(problem).Single(t => t.AcceptsReturn).Text = "모의 신고";
        In<TextBox>(problem).Single(t => !t.AcceptsReturn).Text = address;
        await Press(problem);
        Check(message!.Contains("모의 신고\n---\n") && email == address, "problem with details");
        In<CheckBox>(problem).Single().IsChecked = false;
        await Press(problem);
        Check(message!.EndsWith("모의 신고") && !message.Contains("---") && email == address, "problem without details");
        await Snap(problem, "feedback-problem");
        problem.Close();
        right.Close();
    }

    static async Task Locales(NightCheck.Room room) {
        foreach (var code in new[] { "ko", "en", "ja", "zh-Hans", "zh-Hant" }) {
            AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, code).With(AppSettings.Theme, AppSettings.ThemeLight));
            var chat = new AiTaskChatWindow(room.Catalog, []);
            Place(chat, 430, 540);
            chat.Show();
            await Settle(chat);
            await Snap(chat, "chat-" + code);
            Check(In<TextBox>(chat).Any(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && t.Bounds.Height > 0),
                "input reachable at " + chat.RenderScaling + "x " + code);
            chat.Close();
        }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, "ko").With(AppSettings.Theme, AppSettings.ThemeDark).With(AppSettings.UiScale, 150));
        var dark = new AiTaskChatWindow(room.Catalog, []);
        Place(dark, 550, 615);
        dark.Show();
        await Settle(dark);
        await Snap(dark, "chat-dark");
        dark.Close();
    }
}
