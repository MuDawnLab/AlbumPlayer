using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class AiActionCheck {
    static Button Button(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
        .First(b => b.IsEffectivelyVisible && b.Content is string label && label.Contains(text));
    static void Click(Window window, string text) => Button(window, text).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    static Task<bool> Until(Func<bool> test) => MadeUp.Until(test, 12000);
    internal static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        var windows = new List<Window>();
        var lang = L.Current;
        async Task<T> Show<T>(T window) where T : Window {
            windows.Add(window);
            Place(window, 402, 505);
            window.Show();
            if (window is AiWorkWindow work) { await work.Ready; await work.Measurements; }
            await Settle(window);
            return window;
        }
        try {
            var video = Path.Combine(room.Media, "여름 여행.mp4");
            var other = Path.Combine(room.Media, "눈 내리는 날.mp4");
            var photo = Path.Combine(room.Media, "아침 풍경.jpg");
            await Task.Run(() => {
                foreach (var path in new[] { video, other }) File.Copy(TestMedia.RealFile("15030955_1080_1920_30fps.mp4")!, path);
                File.Copy(TestMedia.RealFile("1940532_5472_3648.jpg")!, photo);
            });
            await catalog.AddFolder(room.Media);
            await catalog.LoadRest();
            Check(await Until(() => catalog.Listings.Find(room.Media)?.Files.Count >= 3 && catalog.RestLoaded), "searchable test album");
            var work = await Show(new AiWorkWindow(catalog, [video, other], false, initial: BatchTask.Both));
            Check(work.Title!.Contains("AI 작업하기") && Button(work, "대화 소리").IsEnabled, "video tasks in narrow picker");
            await Snap(work, "actions-video");
            Click(work, "영어");
            await work.Ready;
            Check(work.DescriptionForChat.Contains("영어") && work.Selected == BatchTask.Both, "switch language without changing subtitle mode");
            Click(work, "파일 이름 찾기");
            var input = work.GetVisualDescendants().OfType<TextBox>().Single(x => x.IsEffectivelyVisible);
            input.Text = "여름 여행.mp4";
            await Settle(work);
            await work.FindFiles(false);
            await Settle(work);
            await Snap(work, "actions-find");
            Click(work, "선택한 1개로");
            await work.Ready;
            await work.Measurements;
            Check(work.Batch?.Files.Single() == video && work.DescriptionForChat.Contains("영어"), "filter selection, preserving language");
            Click(work, "미리 담기");
            Check(await Until(() => catalog.AiDrafts.Snapshot.Length == 1) && catalog.AiDrafts.Snapshot.Single().Source.Path == video, "only filtered selection staged");
            var chat = await Show(new AiTaskChatWindow(catalog, [other]));
            await chat.Ask("미리 담아 줘");
            Check(await Until(() => catalog.AiDrafts.Snapshot.Length == 2), "chat adds to same queue");
            await Settle(chat);
            await Snap(chat, "actions-chat");
            Check(Button(work, "담은 목록 2").IsEnabled && Button(chat, "담은 목록 2").IsEnabled, "both windows reflect list additions");
            await chat.Ask("담은 목록");
            var queue = QueueWindow.Current!;
            await queue.Drafts.Review();
            var prepared = AlbumPlayer.App.Shell.AppWindow.Up.OfType<AiWorkWindow>().Single(x => x != work && x.DraftSelection != null);
            await prepared.Ready;
            Check(prepared.DraftSelection?.SequenceEqual(catalog.AiDrafts.Snapshot) == true, "manual review carries the selected drafts");
            windows.Add(prepared);
            catalog.AiDrafts.Select([catalog.AiDrafts.Snapshot[0].Id], false);
            await prepared.Start();
            Check(prepared.Notice.Contains("목록이 바뀌") && catalog.AiHistory.Snapshot().Length == 0, "changed queue blocks stale submission");
            Click(work, "파일 이름 찾기");
            input.Text = "아침";
            await Settle(work);
            await work.FindFiles(true);
            Click(work, "선택한 1개로");
            await work.Ready;
            Check(work.Batch?.Files.Single() == photo && work.Selected == BatchTask.Edit, "explicit library search switches to photo tasks");
            L.Use(AppLanguage.English);
            var english = await Show(new AiWorkWindow(catalog, [photo], false));
            Check(Button(english, "Restore colors").IsEnabled && !english.GetVisualDescendants().OfType<Button>().Any(x => x.IsEffectivelyVisible && Equals(x.Content, "Translate only")), "photo-only task list");
            await Snap(english, "actions-photo-en");
            var movie = await Show(new AiWorkWindow(catalog, [video], false, initial: BatchTask.Translate));
            Check(Button(movie, "English").IsEnabled && movie.Summary.Contains("original") && !movie.CanStart, "missing transcript does not start speech");
            await Snap(movie, "actions-video-en");
        } finally {
            L.Use(lang);
            foreach (var window in windows.AsEnumerable().Reverse()) if (window.IsVisible) window.Close();
            QueueWindow.CloseIfOpen();
            await catalog.AiDrafts.Saved;
            await NightCheck.Close(room);
        }
    }

}
