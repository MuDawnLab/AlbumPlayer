using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Core;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class AiChatCheck {
    static void Accept(AskWindow screen) => screen.ActionsForChecks.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static async Task<bool> Until(Func<bool> test) => await MadeUp.Until(test, 20000);

    internal static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        using var provider = new AiCheckServer(room.Ffmpeg);
        var windows = new List<Window>();
        T Keep<T>(T window) where T : Window { windows.Add(window); return window; }
        try {
            Check(AiRequest.Parse("기존 자막만 번역해 줘") is { Work: BatchTask.Translate, Title.Length: 0 } &&
                AiRequest.Parse("원문 자막만 만들어 줘").Work == BatchTask.Recognise &&
                AiRequest.Parse("자막 만들고 번역해 줘").Work == BatchTask.Both, "distinct subtitle requests");
            Check(AiRequest.Parse("123-456").Intent == AiIntent.Search && AiRequest.Parse("‘번역’").Intent == AiIntent.Search,
                "titles retain wording, digits and task words");
            var sea = Path.Combine(room.Media, "바다 여행.mp4");
            var second = Path.Combine(room.Media, "바다-여행 2.mp4");
            var code = Path.Combine(room.Media, "DEMO-037A.mp4");
            var other = Path.Combine(room.Media, "도시 산책.mp4");
            var nested = Path.Combine(room.Media, "여름");
            string original = Path.ChangeExtension(other, ".srt");
            await Task.Run(() => {
                string sample = Environment.GetEnvironmentVariable("ALBUM_AI_SAMPLE") ?? TestMedia.Videos()[0];
                foreach (var path in new[] { sea, second, code, other }) File.Copy(sample, path);
                Directory.CreateDirectory(nested);
                File.Copy(sample, Path.Combine(nested, "DEMO-045.mp4"));
                File.WriteAllText(original, "1\n00:00:00,100 --> 00:00:01,200\nHello\n");
            });
            Check(await catalog.AddFolder(room.Media) != null, "registered temporary folder");
            await catalog.LoadRest();
            Check(await Until(() => catalog.Listings.Find(room.Media)?.Files.Count >= 4 && catalog.RestLoaded), "local library ready");
            AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
            AppState.Change(AppSettings.SttEndpoint, provider.Url);
            AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.SubAiEndpoint, provider.Url);
            AppState.Change(AppSettings.SubAiModel, "fake-model");
            AppState.Change(AppSettings.AiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.AiEndpoint, provider.Url);
            AppState.Change(AppSettings.AiModel, "chat-test");
            var album = Keep(new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(room.Media)));
            FolderWindows.Track(album);
            Place(album, 960, 610);
            album.Show();
            Check(await Until(() => album.Tiles.IsSettled && album.Tiles.Tiles.Count >= 4), "album shows the temporary selection");
            await Settle(album);
            await Snap(album, "ai-title-album");
            album.Tiles.SelectForChecks();
            album.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = album,
                Key = Key.I, PhysicalKey = PhysicalKey.I, KeyModifiers = KeyModifiers.Control });
            var chat = Keep(AppWindow.Up.OfType<AiTaskChatWindow>().Single());
            Place(chat, 470, 530);
            await Settle(chat);
            Check(chat.Owner == null && chat.Paths.Length == 0, "Ctrl+I opens separate chat without selection");
            await chat.Ask("바다 여행 번역만 해 줘");
            Check(chat.Matches == 2 && chat.Work == null, "distinguish titles, exclude previous restoration");
            await Settle(chat);
            await Snap(chat, "ai-title-choices");
            var match = await Task.Run(() => AiMatches.Find(catalog, "바다 여행", [], null, false, default));
            var index = Array.FindIndex(match.Rows, row => row.Path == sea);
            await chat.Ask((index + 1) + "번");
            if (chat.Work == null) throw new Exception(chat.Reply);
            var direct = Keep(chat.Work);
            Check(direct.Selected == BatchTask.Translate && direct.Batch?.Files.Single() == sea, "review chosen title");
            direct.Close();

            int pos = album.Tiles.Tiles.ToList().FindIndex(t => t.Path == sea);
            album.Tiles.SelectForChecks(pos);
            var fromAlbum = Keep(album.OpenTaskChat());
            await fromAlbum.Ask("이 영상 번역만 해 줘");
            Check(fromAlbum.Work?.Batch?.Files.Single() == sea, "album selection");
            fromAlbum.Work?.Close();
            fromAlbum.Close();
            var view = Keep(ViewerWindows.Open(catalog, [new ViewerItem(sea, Path.GetFileName(sea), FileKinds.Of(sea))], 0, null)!);
            Place(view, 960, 610);
            Check(await Until(() => view.Status is { Motion: true, Showing: true }), "viewer playing selection");
            view.Engine!.SetPaused(true);
            view.Engine.Seek(500);
            await Until(() => Math.Abs(view.Status.PositionMs - 500) < 50);
            view.Run("partStart", button: true);
            await Until(() => view.Status.PartStartMs.HasValue);
            view.Engine.Seek(1500);
            await Until(() => Math.Abs(view.Status.PositionMs - 1500) < 50);
            view.Run("partEnd", button: true);
            Check(await Until(() => view.Status.PartEndMs.HasValue), "viewer marked range");
            var fromViewer = Keep(view.OpenTaskChat(sea));
            await fromViewer.Ask("이 영상 번역만 해 줘");
            Check(fromViewer.Work?.Batch?.Files.Single() == sea, "viewer selection");
            fromViewer.Work?.Close();
            fromViewer.Close();
            view.Close();

            chat.Close();

            var find = Keep(new AiTaskChatWindow(catalog, []));
            find.Show();
            await find.Ask("DEMO 037-A");
            Check(find.Paths.SequenceEqual([code]) && find.Work == null, "normalized code alone is a search");
            await find.Ask("다른 제목 번역만");
            Check(find.Work == null && find.Paths.SequenceEqual([code]), "a different title does not redirect a selection");
            await find.Ask("이 영상 번역만 해 줘");
            Check(find.Work is { CanStart: false, Selected: BatchTask.Translate } && find.Work.Summary.Contains("원문 자막") &&
                provider.Asked == 0 && provider.Batches == 0, "missing originals cannot trigger speech");
            find.Work?.Close();
            await Task.Run(() => {
                var old = new FileInfo(code);
                var time = old.LastWriteTimeUtc;
                File.Move(code, code + ".old");
                File.Copy(code + ".old", code);
                File.SetLastWriteTimeUtc(code, time);
            });
            await find.Ask("번역만 해 줘");
            Check(find.Work is { CanStart: false } && find.Work.Notice == AiWorkWindow.Changed, "replacement with same length and timestamp held");
            find.Work?.Close();
            find.Close();

            var translate = Keep(new AiTaskChatWindow(catalog, []));
            translate.Show();
            await translate.Ask(@"C:\test\demo.mp4");
            await translate.Ask("sk-example");
            await translate.Ask("번역은 어떻게 해?");
            Check(translate.Work == null && provider.LastPlan == null, "no chat transmission, no jobs for help, rejection or private input");
            var order = translate.Ask("도시 산책 번역만 해 줘");
            if (!await Until(() => order.IsCompleted || translate.Work?.OwnedWindows.OfType<AskWindow>().Any() == true) || order.IsCompleted)
                throw new Exception(translate.Reply);
            Accept(translate.Work!.OwnedWindows.OfType<AskWindow>().Single());
            await order;
            Check(await Until(() => catalog.Line.Count == 0) && provider.Batches == 1 && provider.Asked == 0 &&
                provider.LastPlan == null && File.ReadAllText(original).Contains("Hello"), "chat starts translation only, original preserved");
            Keep(translate.Work!);
            var location = await Task.Run(() => AiMatches.Find(catalog, "DEMO-045", [], room.Media, false, default));
            var descend = await Task.Run(() => AiMatches.Find(catalog, "DEMO-045", [], room.Media, true, default));
            Check(location.Rows.Length == 0 && descend.Rows.Length == 1, "explicit folder scope and recursive option");
        } finally {
            foreach (var window in windows.AsEnumerable().Reverse()) if (window.IsVisible) window.Close();
            await NightCheck.Close(room);
        }
    }
}
