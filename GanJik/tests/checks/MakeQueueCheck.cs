using AlbumPlayer.App.Shell;
using AlbumPlayer.Windows;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class SubtitleMakeCheck {
    public static async Task AutoRestart() {
        if (await NightCheck.Open() is not { } room) return;
        string video = NewVideo(room, TestMedia.RealFile("15030955_1080_1920_30fps.mp4")!, "자동 선택");
        string root = room.Data;
        string record = Path.Combine(root, "makings-waiting.txt");
        string Hash() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(video)));
        string initial = Hash();
        var settings = AppState.Settings.With(AppSettings.MakeWhen, AppSettings.MakeOnPress).With(AppSettings.ClipSeconds, 1);
        AppState.UseForChecks(settings);
        async Task Reopen() {
            room.Catalog.Leave();
            await Task.WhenAll(room.Catalog.LeaveWork, room.Catalog.MovingWork, room.Catalog.FullWork);
            await MadeUp.Close(room.Catalog, room.Library, room.Cache);
            var opened = await MadeUp.Open(root, null, c => MadeCheck.OnlyOwnDrive(c, root));
            room = room with { Catalog = opened.Catalog, Library = opened.Library, Cache = opened.Cache, Paths = opened.Paths };
            AppState.UseForChecks(room.Paths);
            AppState.UseForChecks(room.Catalog);
            await Task.Run(() => room.Catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
            await room.Catalog.CheckDrivesForChecks();
            room.Catalog.ResumeMakings();
            room.Catalog.ResumeClips();
        }
        try {
            var catalog = room.Catalog;
            var line = catalog.Line;
            var run = catalog.QueueAutoCovers([video], 2, false);
            var entry = line.Snapshot().Single();
            int paused = 0;
            string? plan = null;
            catalog.Jobs.Updated += id => {
                if (id != entry.Id || catalog.Jobs.Find(id) is not { Phase: JobPhase.Running, Progress: > 0 and < 1 } info) return;
                if (info.Progress <= .85 && Interlocked.CompareExchange(ref paused, 1, 0) == 0)
                    line.HoldAll();
                else if (info.Progress > .85 && Interlocked.CompareExchange(ref paused, 2, 1) == 1) {
                    plan = entry.Stored;
                    line.HoldAll();
                }
            };
            line.StartAll();
            if (!Check(await Until(() => entry.Held && paused == 1 || run.Ended.IsCompleted, 150000) && entry.Held, "pause during automatic analysis")) return;
            Check(line.GoingOnWhenClosed().Count == 0, "manual pause does not hold exit open");
            line.StartAll();
            if (!Check(await Until(() => entry.Held && paused == 2 || run.Ended.IsCompleted, 150000) && entry.Held && plan != null, "pause after saving the first of two thumbnails")) return;
            var first = catalog.Model.Covers.Single();
            Check(await Until(() => line.Snapshot().Any(e => !e.Asked)), "moving part also waits");
            await Reopen();
            var again = room.Catalog;
            Check(again.Line.HeldAll, "manual pause survives reopening");
            Check(again.Model.Covers.Single().Id == first.Id, "the first thumbnail is still there");
            // The original becomes a known library item after the first thumbnail is saved.
            // Compare its scene plan separately from its newly assigned item number.
            string[] fields = plan!.Split('\t');
            var restored = again.Line.Snapshot().Single(e => e.Stored?.StartsWith("autocover\t") == true).Stored!.Split('\t');
            Check(restored.Length == 7 && restored[6] == fields[6] && restored[1] == first.ItemId.ToString(),
                $"restored the scene plan and followed the original (item {fields[1]} to {restored[1]})");
            again.Line.StartAll();
            if (!Check(await Until(() => again.Line.Empty && again.Jobs.Summary().Open == 0, 180000), "resumed queue drained")) return;
            var covers = again.Model.Covers.ToList();
            Check(covers.Count == 2 && covers.Select(c => c.SceneMs).Distinct().Count() == 2 && covers.Any(c => c.Id == first.Id), "one thumbnail per chosen scene");
            Check(covers.All(c => c.HasClip && File.Exists(room.Paths.ClipFile(c.Id, c.Revision))), "the moving files exist");
            await Reopen();
            Check(!File.Exists(record) && room.Catalog.Line.Empty && room.Catalog.Model.Covers.Count() == 2, "completed work stays completed on a second restart");
            var cancel = room.Catalog.QueueAutoCovers([video], 1, false);
            room.Catalog.Jobs.Cancel(room.Catalog.Line.Snapshot().Single().Id);
            await cancel.Ended;
            await Reopen();
            Check(room.Catalog.Line.Empty && !File.Exists(record) && room.Catalog.Model.Covers.Count() == 2, "an explicit cancellation stays cancelled");
            Check(Hash() == initial, "the input video is unchanged");
        } finally {
            room.Catalog.Jobs.CancelAll();
            await NightCheck.Close(room);
        }
    }

    public static async Task MakeQueue() {
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        var line = catalog.Line;
        var jobs = catalog.Jobs;
        string video = NewVideo(room, TestMedia.RealFile("15030955_1080_1920_30fps.mp4")!, "세로 영상");
        string photo = Path.Combine(room.Media, "사진.jpg");
        File.Copy(TestMedia.RealFile("1940532_5472_3648.jpg")!, photo);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "saved");
        AppState.Change(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.Change(AppSettings.ViewerTheme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.MakeRestAbove, 100);
        var queue = new QueueWindow(catalog, catalog.Files!);
        Place(queue, 960, 660);
        queue.Show();
        async Task Picture(string name) {
            queue.RefreshForChecks();
            await Settle(queue, 180);
            await Snap(queue, "makequeue-" + name);
        }
        void ClickButton(string label) {
            queue.RefreshForChecks();
            var button = queue.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content, label) && b.IsEffectivelyVisible && b.IsEffectivelyEnabled);
            if (Check(button != null, "button available: " + label)) button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        bool Shows(string value) => queue.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains(TextRules.KeepWords(value)) == true);
        try {
            await Picture("empty");
            Check(Shows(WorkTexts.QueueEmpty.Now), "initial empty notice");
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeOnPress);
            var gate = new object();
            catalog.Playing.SetOpen(gate, true);
            catalog.Playing.Set(gate, true, video);
            var job = jobs.Start(JobKind2.Make, "영상 저장");
            var entry = line.Add(job, true, "영상 저장", () => video, straight: true);
            entry.CooperativePause = true;
            using (var turn = await line.Take(entry, job.Stop).WaitAsync(TimeSpan.FromSeconds(5))) {
                job.Report(.36);
                await Picture("slow");
                Check(Shows(MakeTexts.Slowly.Now), "a directly started file shows reduced speed");
                ClickButton(MakeTexts.PauseQueue.Now);
                job.Report(.37);
                await Picture("held");
                Check(entry.Held && jobs.Find(job.Id) is { Phase: JobPhase.Waiting, Progress: .37 }, "manual pause holds a direct job, even after a late progress callback");
                ClickButton(MakeTexts.ResumeQueue.Now);
                catalog.Playing.Set(gate, false);
                Check(entry.ActivelyRunning && jobs.Find(job.Id) is { Phase: JobPhase.Running, Detail: "", Progress: .37 }, "no stale reason after resuming");
                AppState.Change(AppSettings.MakeWhen, AppSettings.MakeWhenClosed);
                Check(entry.Held && line.WhyOf(entry) == MakeTexts.WhileOpen.Now, "a paused viewer counts as open");
                AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
                Check(entry.ActivelyRunning, "a paused viewer is not playing");
                catalog.Playing.Set(gate, true, video);
                AppState.Change(AppSettings.MakeWhen, AppSettings.MakeSlowly);
                Check(entry.Held && line.WhyOf(entry) == MakeTexts.SameDrive.Now, "same drive protection");
                catalog.Playing.Set(gate, false);
                catalog.Playing.SetOpen(gate, false);
                job.Done();
            }
            line.Leave(entry);
            Check(jobs.Find(job.Id) is { Phase: JobPhase.Done, Detail: "" }, "no wait reason in the result");
            jobs.ClearFinished();

            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeWhenClosed);
            var viewer = ViewerWindows.Open(catalog, [new ViewerItem(video, Path.GetFileName(video), MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
            Place(viewer, 960, 660);
            Check(await Until(() => viewer.Status.PositionMs > 0 && catalog.Playing.Busy, 10000), "test video is playing");
            await Snap(viewer, "makequeue-video");
            var cover = await catalog.SaveCover(new CoverDraft { Path = photo, Export = true });
            var clip = catalog.CutPart(video, new Part(0, 1000), CutHow.Copy);
            var auto = catalog.QueueAutoCovers([video], 1, false);
            Check(await Until(() => line.Count == 3 && line.Snapshot().All(e => line.WhyOf(e) == MakeTexts.WhileOpen.Now), 5000), "photo, video and automatic thumbnail wait for close");
            await Picture("default");
            AppState.Change(AppSettings.MakeWhen, AppSettings.MakeOnPress);
            using var server = new Server(room.Ffmpeg);
            AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
            AppState.Change(AppSettings.SttEndpoint, server.Url);
            AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.SubAiEndpoint, server.Url);
            AppState.Change(AppSettings.SubAiModel, "fake-model");
            server.Reset(sttDelay: 1000, chatDelay: 100);
            string sample = (await Task.Run(() => TestMedia.Made("short-queue-beeps.mp4",
                "-f lavfi -i testsrc2=size=320x180:rate=5:duration=15 -f lavfi -i \"aevalsrc='if(between(mod(t,5),1,2),0.6*sin(2*PI*440*t),0)':s=16000:d=15\" -c:v h264_mf -hw_encoding 0 -b:v 200k -pix_fmt nv12 -c:a aac -b:a 48k")))!;
            var sub = catalog.MakeSubtitles(Plan(NewVideo(room, sample, "자막")));
            Check(await Until(() => line.Snapshot().Any(e => e.Beside && e.ActivelyRunning), 5000), "subtitles start beside the three waiting files");
            await Picture("mixed");
            var pending = line.Snapshot().Single(e => e.Stored?.StartsWith("jpg\t") == true);
            var cancelled = line.Snapshot().Single(e => e.Stored?.StartsWith("autocover\t") == true);
            jobs.Cancel(cancelled.Id);
            await auto.Ended;
            Check(jobs.Find(cancelled.Id) is { Phase: JobPhase.Cancelled, Detail: "" } && !pending.Job.Stop.IsCancellationRequested, "cancel only the chosen item, leaving no wait reason");
            Check(!line.GoingOnWhenClosed().Any(), "unstarted and subtitle jobs do not block exit");
            ClickButton(MakeTexts.StartAll.Now);
            viewer.Close();
            Check(await Until(() => jobs.Find(pending.Id)?.Phase == JobPhase.Done), "JPG made");
            var jpg = jobs.Find(pending.Id)!;
            Check(File.Exists(jpg.Detail) && jpg.Detail.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase), "JPG completion contains the file name");
            var result = await clip;
            Check(File.Exists(result.File), "video file made " + result.Trouble);
            var subtitles = await sub;
            Check(subtitles.Ok, "subtitle request finished on the test server " + subtitles.Error);
            Check(await Until(() => line.Empty) && jobs.Snapshot().All(j => !j.IsOpen && j.Detail != MakeTexts.Kept.Now && j.Detail != MakeTexts.Slowly.Now && j.Detail != MakeTexts.Behind.Now), "no waiting records after the queue drains");
            await Picture("finished");
            ClickButton(MakeTexts.ClearRecent.Now);
            await Picture("cleared");
            Check(Shows(WorkTexts.QueueEmpty.Now), "empty notice after clearing");
        } finally {
            queue.Close();
            ViewerSetup.NewFilesFolderForChecks = null;
            jobs.CancelAll();
            await NightCheck.Close(room);
        }
    }
}
