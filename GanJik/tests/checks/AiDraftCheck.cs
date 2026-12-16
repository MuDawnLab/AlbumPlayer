using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class AiDraftCheck {
    static Task<bool> Until(Func<bool> done) => MadeUp.Until(done, 15000);
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static Button Find(Control control, string name) => control.GetVisualDescendants().OfType<Button>()
        .First(b => b.IsEffectivelyVisible && b.Content is string label && label.Contains(name));

    internal static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        string root = room.Data;
        var catalog = room.Catalog;
        var list = catalog.AiDrafts;
        var media = room.Media;
        var album = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(media));
        string folder = Directory.CreateDirectory(Path.Combine(media, "여행")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(folder, "여름")).FullName;
        var files = new[] { Path.Combine(media, "아침.jpg"), Path.Combine(folder, "숲.jpg"), Path.Combine(nested, "해변.jpg"),
            Path.Combine(media, "오후 산책.mp4"), Path.Combine(folder, "비 온 날.mp4"), Path.Combine(media, "오후 산책 2.mp4") };
        string Hash(string file) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        QueueWindow Open() {
            var queue = QueueWindow.Show(catalog, null, true)!;
            queue.ShowDrafts();
            Place(queue, 710, 560);
            return queue;
        }
        try {
            await Task.Run(() => {
                foreach (var file in files)
                    File.Copy(TestMedia.RealFile(FileKinds.IsVideo(file) ? "15030955_1080_1920_30fps.mp4" : "1940532_5472_3648.jpg")!, file);
            });
            var hashes = await Task.Run(() => files.Select(Hash).ToArray());
            Check(await catalog.AddFolder(media) != null, "temporary album registered");
            await catalog.LoadRest();
            Check(await Until(() => catalog.Listings.Find(media)?.Files.Count >= 3 && catalog.RestLoaded), "titles loaded");
            album.Show();
            var photoMenu = album.PrepareAiEntry([files[0]], false).Under!;
            photoMenu.Last().Run!();
            Check(await Until(() => list.Snapshot.Length == 1), "album menu stages the selected file");
            var queue = Open();
            var page = queue.Drafts;
            album.PrepareAiEntry([folder], true).Under!.Last().Run!();
            await Settle(queue);
            Check(QueueWindow.Current == queue && list.Snapshot.Length == 1, "same queue asks folder scope first");
            await Snap(queue, "ready-folder");
            Click(Find(queue, "폴더에서 담기"));
            Check(await Until(() => list.Snapshot.Length == 3) && list.Snapshot.All(x => x.Source.Path != files[2]), "direct folder contents only");
            await page.Add([folder, files[1], Path.Combine(media, "없음.mp4")], true);
            Check(list.Snapshot.Length == 4 && list.Snapshot.Last().Source.Path == files[2], "include children, ignore missing and duplicate entries");
            page.ShowSearch();
            await Settle(queue);
            var names = page.GetVisualDescendants().OfType<TextBox>().Single();
            names.Text = "오후 산책\n오후 산책\n없는 이름\n아침.jpg";
            await Settle(queue);
            await page.FindNames();
            await Settle(queue);
            var options = page.GetVisualDescendants().OfType<CheckBox>().Where(x => x.IsEffectivelyVisible).ToArray();
            Check(options.Length == 3 && options.Count(c => c.IsChecked == true) == 1, "ambiguous names need explicit selection");
            Check(page.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("없는 이름") == true), "names without a match are listed");
            options.Single(c => Equals(ToolTip.GetTip(c), files[3])).IsChecked = true;
            await Settle(queue);
            await Snap(queue, "ready-search");
            await page.AddMatches();
            Check(list.Snapshot.Length == 5 && list.Snapshot.Last().Source.Path == files[3], "only selected matches added once");
            var picked = list.Snapshot.Single(x => x.Source.Path == files[3]);
            list.Move(picked.Id, -1);
            list.Move(picked.Id, -1);
            list.Assign([picked.Id], BatchTask.Translate);
            list.Select(list.Snapshot.Where(x => FileKinds.IsVideo(x.Source.Path)).Select(x => x.Id).ToHashSet(), false);
            await list.Saved;
            await Settle(queue);
            var before = list.Snapshot;
            Check(before[2].Id == picked.Id && before.Count(x => x.Selected) == 3 && !list.Error, "selection and order updated");
            await Snap(queue, "ready-before");
            Place(queue, 410, 470);
            await Settle(queue);
            await Snap(queue, "ready-narrow");
            queue.Close();
            album.Close();
            catalog.Leave();
            await Task.WhenAll(catalog.LeaveWork, catalog.MovingWork, catalog.FullWork, list.Saved);
            await MadeUp.Close(catalog, room.Library, room.Cache);
            var opened = await MadeUp.Open(root, null, c => MadeCheck.OnlyOwnDrive(c, root));
            catalog = opened.Catalog;
            room = room with { Catalog = catalog, Library = opened.Library, Cache = opened.Cache, Paths = opened.Paths };
            AppState.UseForChecks(room.Paths);
            AppState.UseForChecks(catalog);
            await Task.Run(() => catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
            await catalog.CheckDrivesForChecks();
            catalog.ResumeMakings();
            catalog.Line.StartAll();
            list = catalog.AiDrafts;
            await list.Ready;
            queue = Open();
            page = queue.Drafts;
            await Settle(queue);
            await Snap(queue, "ready-after");
            Check(!list.Error && list.Snapshot.SequenceEqual(before), "after restart every file, identity, position and check mark match");
            Check(catalog.AiHistory.Snapshot().Length == 0, "restore and start all leave drafts pending");
            Check(list.Snapshot[2].Work == BatchTask.Translate, "the preferred task survives a restart");
            var photos = list.Snapshot.Where(x => x.Selected).Select(x => x.Id).ToHashSet();
            list.Assign(photos, BatchTask.Restore);
            await page.Review();
            var work = page.InlineReview!;
            Check(work.Selected == BatchTask.Restore && !AppWindow.Up.OfType<AiWorkWindow>().Any(), "review in queue with selected task");
            await Settle(queue);
            await Snap(queue, "ready-inline");
            await work.Ready;
            Check(work.Batch?.Files.SequenceEqual(before.Where(x => x.Selected).Select(x => x.Source.Path)) == true, "review contains checked files in queue order");
            var removed = before.First();
            list.Remove([removed.Id]);
            await work.Start();
            Check(catalog.AiHistory.Snapshot().Length == 0 && work.Notice.Contains("목록이 바뀌"), "changed selection invalidates review");
            Click(Find(queue, "목록으로"));
            await page.Review();
            work = page.InlineReview!;
            await work.Ready;
            work.SelectMedia(BatchTask.Restore);
            await work.Start();
            Check(await Until(() => catalog.AiHistory.Snapshot() is { Length: 2 } rows && rows.All(x => x.Phase == JobPhase.Done)), "two checked photos processed locally");
            Check(list.Snapshot.All(x => !x.Selected) && list.Snapshot.Length == 4 && !File.Exists(files[0] + ".restored.png") &&
                File.Exists(files[1] + ".restored.png") && File.Exists(files[2] + ".restored.png"), "submitted files unchecked, omitted original untouched");
            Check(page.InlineReview == null, "submitted work returns to the saved list");
            var live = catalog.AiHistory.Begin(files[3], AiOperation.Listen, "소리 확인", "진행 중")!;
            var waiting = catalog.AiHistory.Begin(files[4], AiOperation.Listen, "자막 만들기", "대기")!;
            waiting.Waiting("앞 파일 대기");
            AiQueueWindow.Open(catalog, catalog.AiHistory.Snapshot().Single(x => x.Job == waiting.Id).Id);
            await Settle(queue);
            Click(Find(queue, "선택한 작업 취소"));
            Check(waiting.Stop.IsCancellationRequested && !live.Stop.IsCancellationRequested && queue == QueueWindow.Current, "the queue cancels only the selected job");
            waiting.Cancelled();
            live.Failed("연결 확인");
            AiQueueWindow.Open(catalog, catalog.AiHistory.Snapshot().Single(x => x.Job == live.Id).Id);
            await Settle(queue);
            await Snap(queue, "ready-history");
            Click(Find(queue, "다시 시작"));
            if (!Check(await Until(() => AppWindow.Up.OfType<AiWorkWindow>().Any()), "retry opens review")) return;
            var retry = AppWindow.Up.OfType<AiWorkWindow>().Single();
            await retry.Ready;
            Check(retry.Batch?.Files.SequenceEqual([files[3]]) == true && retry.Selected == BatchTask.Recognise, "retry reviews the failed item only");
            retry.Close();
            queue.ShowDrafts();
            list.Select([picked.Id], true);
            File.Move(files[3], files[3] + ".old");
            await page.Review();
            Check(page.InlineReview == null && !AppWindow.Up.OfType<AiWorkWindow>().Any(), "disconnected or moved source held for review");
            File.Move(files[3] + ".old", files[3]);
            Check(await Task.Run(() => hashes.SequenceEqual(files.Select(Hash))), "all original media unchanged");
        } finally {
            foreach (var w in AppWindow.Up.Where(x => x is QueueWindow or AiWorkWindow).ToArray()) w.Close();
            if (album.IsVisible) album.Close();
            await list.Saved;
            await catalog.AiHistory.Saved;
            await NightCheck.Close(room);
        }
    }
}
