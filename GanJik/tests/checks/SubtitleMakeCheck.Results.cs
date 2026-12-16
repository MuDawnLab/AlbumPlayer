using Avalonia.Automation;
using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class SubtitleMakeCheck {
    public static async Task ResultChecks() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeUp.NoDrives(catalog);
        using var server = new Server(room.Ffmpeg);
        AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        AppState.Change(AppSettings.SttEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
        var sample = await Task.Run(() => ToneVideo("subtitle-results-tone.mp4", 0, 13));
        if (sample == null) { Fail("no sample"); await NightCheck.Close(room); return; }
        string video = NewVideo(room, sample, "봄날");
        string second = Path.Combine(Path.GetDirectoryName(video)!, "바다.mp4");
        File.Copy(sample, second);
        var hash = await Task.Run(() => SubtitleLedger.HashOfFile(video));
        var album = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(Path.GetDirectoryName(video)!));
        FolderWindows.Track(album);
        Place(album, 960, 620);
        album.Show();
        ViewerItem Item(string file) => new(file, Path.GetFileName(file), MediaKind.Video, new FileInfo(file).Length);
        string Label(AppWindow w) => w.TitleBar.ResultButton is { } b ? AutomationProperties.GetName(b) ?? "" : "";
        var groups = new System.Collections.Concurrent.ConcurrentQueue<AiRecord[]>();
        catalog.AiHistory.Finished += groups.Enqueue;
        ViewerWindow? view = null;
        try {
            const string speech = """{"language":"ja","segments":[{"start":0.1,"end":1.6,"text":"こんにちは。"}]}""";
            server.Reset(sttDelay: 500);
            server.Hear = _ => speech;
            server.NoMoneyAfter = 0;
            view = ViewerWindows.Open(catalog, [Item(video), Item(second)], 0, album)!;
            Place(view, 960, 620);
            if (!Check(await Until(() => view.Status is { Showing: true, Motion: true, DurationMs: > 0 }, 15000), "first video open")) return;
            view.Engine!.SetPaused(true);
            view.Run("aiGenerateSubtitles", button: true);
            if (!Check(await Until(() => catalog.IsMakingSubtitles(video), 5000), "subtitle job started")) return;
            Check(Label(album) == "" && Label(view) == "", "no persistent progress notice");
            view.Close();
            if (!Check(await Until(() => Label(album).Contains("번역만 이어 하기"), 20000), "closed viewer sends the translation action to the album · " + Label(album))) return;
            Check(Label(album).Contains("원문 완료") && Label(album).Contains("잔액 부족") && groups.Count == 1, "one notification names the completed transcript and the credit failure");
            var row = groups.Single().Single();
            var original = File.ReadAllText(row.Original!);
            Check(row.Issue == AiServiceIssue.Credit && row.RetryTask() == BatchTask.Translate && row.Subtitles is { OriginalComplete: true, Translated: 0 }, "translation failure retains an original-only retry plan");
            await Settle(album);
            await Snap(album, "results-album");
            Check(!album.JobsButton.IsVisible && Label(album).Contains("봄날.mp4"), "the file is named once without a second job error");
            Place(album, 520, 595);
            await Settle(album);
            await Snap(album, "results-narrow");
            Place(album, 960, 620);
            Click(album.TitleBar.ResultButton!);
            var work = AppWindow.Up.OfType<AiWorkWindow>().Single();
            Place(work, 620, 635);
            await work.Ready;
            await Settle(work);
            Check(work.Selected == BatchTask.Translate && work.ReadyCount == 1 && !work.CostText.Contains("음성") && server.Batches == 0, "result opens a translation-only quote without sending");
            await Snap(work, "results-resume");
            server.Reset();
            var start = work.Start();
            var question = work.OwnedWindows.OfType<AskWindow>().Single();
            Check(server.Asked == 0 && server.Batches == 0, "nothing sent before confirmation");
            Click(question.ActionsForChecks.Children.OfType<Button>().Last());
            await start;
            work.Close();
            if (!Check(await Until(() => groups.Count == 2 && Label(album).Contains("완료"), 15000), "translation succeeded from the result")) return;
            Check(server.Asked == 0 && server.Requested.Count == row.Subtitles!.Lines && File.ReadAllText(row.Original!) == original &&
                groups.Last().Single() is { Phase: JobPhase.Done, Subtitles.SpeechRequests: 0 }, "no audio retransmission and original unchanged");
            Click(album.TitleBar.ResultButton!);
            AppWindow.Up.OfType<QueueWindow>().Single().Close();

            view = ViewerWindows.Open(catalog, [Item(second), Item(video)], 0, album)!;
            Place(view, 960, 620);
            await Until(() => view.SubtitleVideo == second && view.Status.Showing, 10000);
            view.Engine!.SetPaused(true);
            server.Reset(sttDelay: 500);
            server.Hear = _ => speech;
            server.RejectReview = true;
            view.Run("aiGenerateSubtitles", button: true);
            await Until(() => catalog.IsMakingSubtitles(second), 5000);
            view.Run("next", button: true);
            if (!Check(await Until(() => view.SubtitleVideo == video && Label(view).Contains("교정 실패"), 20000), "next video still reports review failure · " + Label(view))) return;
            Check(Label(view).Contains("번역 완료") && Label(view).Contains("잔액 부족") && Label(view).Contains("바다.mp4") && Label(album) == "" &&
                groups.Last().Single() is { Review: ReviewResult.Failed, CanRetry: false } && File.Exists(groups.Last().Single().Output!.Path),
                "review failure keeps the draft without a second translation offer");
            await Settle(view);
            await Snap(view, "results-viewer");
            Click(view.TitleBar.ResultButton!);
            var queue = AppWindow.Up.OfType<QueueWindow>().Single();
            await Settle(queue);
            await Snap(queue, "results-queue");
            queue.Close();
            view.Close();

            server.Reset();
            server.DeafAfter = 0;
            var bad = NewVideo(room, sample, "오후");
            var good = NewVideo(room, sample, "해변");
            var sub = Path.ChangeExtension(good, ".ja.srt");
            File.WriteAllText(sub, "1\n00:00:01,000 --> 00:00:02,000\nこんにちは。\n");
            using (var batch = new AiHistory.ResultGroup(catalog.AiHistory)) {
                var first = catalog.MakeSubtitles(Plan(bad) with { Results = batch });
                var other = catalog.MakeSubtitles(Plan(good) with { Results = batch, FromOriginal = sub, PreScan = false });
                await Task.WhenAll(first, other);
                Check(groups.Count == 3, "the final batch summary waits for enrollment to close");
                Check(await Until(() => Label(album).Contains("키·권한 확인"), 5000),
                    "a failed job is visible before the batch closes");
                await catalog.AiHistory.Saved;
                var pending = new AiHistory(room.Paths.Root, new JobRegistry());
                await pending.Saved;
                Check(pending.Snapshot().Any(r => r.Source == bad && r.UnreadProblem),
                    "an unseen failure survives restart");
            }
            Check(await Until(() => Label(album).Contains("2개 중 1개 완료"), 5000) && groups.Count == 4 &&
                groups.Last().Length == 2 && Label(album).Contains("키·권한 확인"), "two files in a single result with a key or permission error · " + Label(album));
            await Settle(album);
            await Snap(album, "results-group");
            Click(album.TitleBar.ResultButton!);
            AppWindow.Up.OfType<QueueWindow>().Single().Close();
            server.Reset();
            AiQueueWindow.Resume(catalog, row);
            var alreadyDone = AppWindow.Up.OfType<AiWorkWindow>().Single();
            await alreadyDone.Ready;
            await Settle(alreadyDone);
            await alreadyDone.Start();
            Check(alreadyDone.ReadyCount == 0 && server.Asked == 0 && server.Batches == 0, "old failed record cannot send an already completed translation");
            alreadyDone.Close();
            await catalog.AiHistory.Saved;
            var reloaded = new AiHistory(room.Paths.Root, new JobRegistry());
            await reloaded.Saved;
            Check(reloaded.Snapshot().Any(r => r.Id == row.Id && r.Issue == AiServiceIssue.Credit && !r.UnreadProblem) &&
                reloaded.Snapshot().Any(r => r.Review == ReviewResult.Failed && !r.CanRetry) &&
                !File.ReadAllText(Path.Combine(room.Paths.Root, "ai-history.json")).Contains("Insufficient Balance"),
                "reloaded typed result excludes raw service errors");
            Check(await Task.Run(() => SubtitleLedger.HashOfFile(video) == hash && SubtitleLedger.HashOfFile(second) == hash), "original videos unchanged");
        } finally {
            foreach (var w in AppWindow.Up.Where(x => x is QueueWindow or AiWorkWindow).ToArray()) w.Close();
            if (view?.IsVisible == true) view.Close();
            album.Close();
            await NightCheck.Close(room);
        }
    }
}
