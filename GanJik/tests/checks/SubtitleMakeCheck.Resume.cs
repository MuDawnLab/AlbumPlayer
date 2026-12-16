using System.Collections.Concurrent;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class SubtitleMakeCheck {
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    public static async Task ResumeChecks() {
        if (await NightCheck.Open() is not { } room) return;
        MadeUp.NoDrives(room.Catalog);
        using var server = new Server(room.Ffmpeg);
        var catalog = room.Catalog;
        AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        AppState.Change(AppSettings.SttEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        string? sample = await Task.Run(() => ToneVideo("subresume-tone.mp4", 0, 20));
        if (sample == null) { Fail("no sample"); await NightCheck.Close(room); return; }
        try {
            RateLimits.Scale = 0.2;
            string video = NewVideo(room, sample);
            string source = Path.ChangeExtension(video, ".ja.srt");
            var lines = Enumerable.Range(0, 50).Select(i => new SrtEntry(1000 + i * 300, 1280 + i * 300, $"台詞です{i}")).ToList();
            string original = SubtitleSplitter.BuildSrt(lines);
            File.WriteAllText(source, original);
            var reports = new ConcurrentQueue<string>();
            server.Translate = text => text == lines[17].Text ? "" : "번역한 대사";
            server.MemoResponse = "";
            var plan = Plan(video) with { PreScan = true, FromOriginal = source, OnProgress = reports.Enqueue, PreserveExisting = true, NextMinutes = 1 };
            var part = await catalog.MakeSubtitles(plan);
            Check(!part.Ok && part.LinesLeft == 1 && part.Path != null && part.Original == source && File.ReadAllText(source) == original, "one untranslated line out of fifty keeps the source, not complete");
            Check(reports.Contains(AiConnectTexts.SubPreScanSkipped.Now) && reports.Any(r => r.Contains("전체 원문") && r.Contains("50/50")) &&
                server.MemoLines == 50 && server.WithMemo == 0, "empty style response skipped after full scan");
            Check(await Task.Run(() => catalog.SubtitlesMade.Of(part.Path!) is { Whole: false, Original: false }), "whole time span with untranslated text stays partial");
            var queue = new QueueWindow(catalog);
            Place(queue, 475, 555);
            queue.Show();
            await Settle(queue);
            await Snap(queue, "subresume-queue");
            queue.Close();

            var entered = File.ReadAllText(part.Path!);
            int first = entered.IndexOf("번역한 대사", StringComparison.Ordinal);
            entered = entered.Remove(first, "번역한 대사".Length).Insert(first, "직접 고친 내용");
            File.WriteAllText(part.Path!, entered);
            var found = await Task.Run(() => AiBatch.Scan([video], false, false, new SubtitleLedger(room.Paths.SubtitlesMadeFile), default).Videos.Single());
            Check(found.Partial && found.Original == source && found.OriginalCharacters == lines[17].Text.Length && found.Resumed == 49 &&
                found.Needed(BatchTask.Translate), "rescan an edited partial SRT from a new ledger, count only pending characters");
            var choose = new AiWorkWindow(catalog, [video], false, initial: BatchTask.Translate);
            Place(choose, 470, 610);
            choose.Show();
            await Until(() => choose.Measured == 1);
            await Settle(choose);
            await Snap(choose, "subresume-translate");
            Check(choose.ReadyCount == 1 && !choose.CostText.Contains("음성") && !choose.CostText.Contains("Nova-3"), "translation-only quote has no speech rate");
            choose.Close();
            server.Reset();
            var resume = await catalog.MakeSubtitles(plan with { ExpectedBatch = found });
            Check(resume.Ok && server.Asked == 0 && server.Requested.SequenceEqual([lines[17].Text]) && server.Memos == 0 && server.Reviewed.Count == 49 &&
                server.LastSource?.Contains("번역한 대사") == true && server.LastSource.Contains("following"), $"only the missing line was sent ({server.Requested.Count}) {resume.Error}");
            Check(File.ReadAllText(part.Path!) == entered && File.ReadAllText(resume.Path!).Contains("직접 고친 내용"), "kept the hand-edited partial file and the correction in the result");
            await catalog.AiHistory.Saved;
            var history = new AiHistory(room.Paths.Root, new JobRegistry());
            await history.Saved;
            Check(history.Snapshot().Any(r => r.Subtitles is { OriginalComplete: true, Lines: 50, Translated: 49 } && r.Phase == JobPhase.Failed)
                && history.Snapshot().Any(r => r.Subtitles is { Translated: 50, Resumed: 49, SpeechRequests: 0 } && r.Estimate is { Listen: false } && r.Output != null),
                "separate original/translation progress, output and no speech requests after restart");
            Check(!File.ReadAllText(Path.Combine(room.Paths.Root, "ai-history.json")).Contains("台詞"), "no transcript in history");
            Check(AiRequest.Parse("자막 만들고 영어로 번역").SubtitleTarget == "en" && AiRequest.Parse("한국어로 번역만").SubtitleTarget == "ko", "explicit language in chat");

            server.Reset();
            var changed = NewVideo(room, sample);
            var before = await Task.Run(() => AiBatch.Scan([changed], false, false, catalog.SubtitlesMade, default).Videos.Single());
            File.WriteAllText(Path.ChangeExtension(changed, ".srt"), original);
            var replaced = await catalog.MakeSubtitles(Plan(changed) with { ExpectedBatch = before });
            Check(!replaced.Ok && replaced.Error == AiWorkWindow.Changed && server.Asked == 0, "recheck a plain SRT that appeared in the queue");
            string manual = Path.Combine(Path.GetDirectoryName(video)!, "manual.srt");
            File.WriteAllText(manual, original);
            var parsed = SubtitleFile.Parse(manual, File.ReadAllBytes(manual))!;
            server.Reset();
            server.Translate = t => t == lines[22].Text ? "" : "번역한 말";
            var manualPart = await catalog.TranslateSubtitles(parsed, SubtitleAiMode.ToKorean);
            Check(!manualPart.Ok && manualPart.NewPath != null, "partial translation of an opened file is not marked complete");
            server.Reset();
            var manualEnd = await catalog.TranslateSubtitles(parsed, SubtitleAiMode.ToKorean);
            Check(manualEnd.Ok && manualEnd.NewPath == manualPart.NewPath && server.Requested.SequenceEqual([lines[22].Text]) &&
                File.ReadAllText(manual) == original, $"restarted the opened subtitle, one pending line only {manualEnd.Error}");
            Check(AiEstimate.For(3600, null, "", "deepseek", "deepseek-flash", null, 1, 50).Translation is { } remaining &&
                Math.Abs(remaining - .033 / 50) < .000001, "translation example is proportional to the remaining text");
            await SeekAndResume(room, server, sample);
            await NearEnd(room, server);
            await MultiVideo(room, server);
            await Embedded(room, sample);
        } finally {
            RateLimits.Scale = 1;
            await NightCheck.Close(room);
        }
    }

    static async Task SeekAndResume(NightCheck.Room room, Server server, string sample) {
        var catalog = room.Catalog;
        server.Reset();
        string video = NewVideo(room, sample), source = Path.ChangeExtension(video, ".ja.srt");
        var rows = Enumerable.Range(0, 80).Select(i => new SrtEntry(i * 1000 + (i >= 60 ? 300000 : 0),
            i * 1000 + (i >= 60 ? 300800 : 800), $"台詞です{i}")).ToList();
        File.WriteAllText(source, SubtitleSplitter.BuildSrt(rows));
        int position = 0, drag = 0;
        var plan = Plan(video) with { FromOriginal = source, PreScan = false, Batch = 20, NextMinutes = 10,
            Position = () => Volatile.Read(ref position), Dragging = () => Volatile.Read(ref drag) != 0 };
        var hold = server.PauseTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var previews = new ConcurrentQueue<SubtitleFile>();
        var task = catalog.MakeSubtitles(plan with { Preview = previews.Enqueue });
        try {
            Check(await Until(() => server.Batches == 2), "second translation is still in flight");
            Check(!(await catalog.MakeSubtitles(plan)).Ok, "same video has only one job");
            Volatile.Write(ref drag, 1);
            Volatile.Write(ref position, 42);
            await Task.Delay(250);
            Check(server.Batches == 2, "no requests at the intermediate drag position");
            Volatile.Write(ref position, 360);
            Volatile.Write(ref drag, 0);
            Check(await Until(() => previews.Any(p => p.Cues.Any(c => c.StartMs == 360000))) &&
                server.LastSource?.Contains("context") == false && !server.Requested.Contains(rows[42].Text),
                "jumped scene appears before blocked translation without unrelated dialogue");
            Volatile.Write(ref position, 0);
            await Task.Delay(150);
            Volatile.Write(ref position, 360);
        } finally { hold.TrySetResult(); }
        var done = await task;
        Check(done.Ok && server.Requested.Count == rows.Count && server.Requested.Distinct().Count() == rows.Count &&
            server.Reviewed.Count == rows.Count, "both requests retained, every line translated once");
        Check((await catalog.MakeSubtitles(plan)).Ok && server.Reviewed.Count == rows.Count, "finished review is reused");

        server.Reset();
        video = NewVideo(room, sample);
        source = Path.ChangeExtension(video, ".ja.srt");
        File.WriteAllText(source, SubtitleSplitter.BuildSrt(rows.Take(40).ToList()));
        plan = Plan(video) with { FromOriginal = source, PreScan = false, Batch = 20 };
        server.Translate = _ => "";
        var empty = await catalog.MakeSubtitles(plan);
        Check(!empty.Ok && empty.LinesLeft == 40 && server.Batches == 6, "empty answers stop after two retries per batch");
        server.Reset();
        server.Translate = t => t == rows[2].Text || t == rows[7].Text ? "" : "번역";
        var partial = await catalog.MakeSubtitles(plan);
        Check(!partial.Ok && partial.LinesLeft == 2 && server.Batches == 4 && server.Requested.Skip(20).Take(4)
            .SequenceEqual(new[] { rows[2].Text, rows[7].Text, rows[2].Text, rows[7].Text }), "only sparse gaps retried together");

        server.Reset();
        video = NewVideo(room, sample);
        source = Path.ChangeExtension(video, ".ja.srt");
        File.WriteAllText(source, SubtitleSplitter.BuildSrt(rows.Take(40).ToList()));
        server.RejectLine = rows[5].Text;
        var blocked = await catalog.MakeSubtitles(Plan(video) with { FromOriginal = source, PreScan = false, Batch = 20 });
        Check(!blocked.Ok && blocked.LinesLeft == 1 && server.Requested.Distinct().Count() == 39 &&
            !server.Requested.Contains(rows[5].Text), "a rejected line does not block the rest");
        server.Reset();
        video = NewVideo(room, sample);
        source = Path.ChangeExtension(video, ".ja.srt");
        File.WriteAllText(source, SubtitleSplitter.BuildSrt(rows.Take(40).ToList()));
        using var cancel = new CancellationTokenSource();
        hold = server.PauseTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previews.Clear();
        plan = Plan(video) with { FromOriginal = source, PreScan = false, Batch = 20 };
        var working = catalog.MakeSubtitles(plan with { Preview = previews.Enqueue }, cancel.Token);
        await Until(() => server.Batches == 2);
        cancel.Cancel();
        int shown = previews.Count;
        hold.TrySetResult();
        var stopped = await working;
        Check(stopped.Cancelled && previews.Count == shown && stopped.Path != null &&
            SubtitleFile.Parse(stopped.Path, File.ReadAllBytes(stopped.Path))?.Cues.Count == 20, "cancel saves accepted lines without late previews");
        server.Reset();
        var resumed = await catalog.MakeSubtitles(plan);
        Check(resumed.Ok && server.Requested.SequenceEqual(rows.Skip(20).Take(20).Select(l => l.Text)) &&
            server.WithContext == 1 && server.Reviewed.Count == 40, "resume uses prior translations and reviews once");

        string? tone = await Task.Run(() => ToneVideo("subresume-jump.mp4", 0, 240));
        if (tone == null) { Fail("no jump sample"); return; }
        video = NewVideo(room, tone);
        position = 0;
        int calls = 0;
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SttResult Heard(int n) => SttResult.Success(new([], [new($"台詞です{n}", 1, 2, 0)], "") { Language = "ja" });
        var hear = Plan(video) with { Translate = null, Adaptive = false, FirstMinutes = 1, NextMinutes = 1,
            StartAtCurrent = true, Position = () => Volatile.Read(ref position), Dragging = () => Volatile.Read(ref drag) != 0,
            Transcribe = async (_, _, token) => {
                int n = Interlocked.Increment(ref calls);
                if (n == 1) await waiting.Task.WaitAsync(token);
                if (n == 2) Volatile.Write(ref position, 0);
                return n == 3 ? SttResult.Fail("temporary", HttpStatusCode.ServiceUnavailable) : Heard(n);
            } };
        var listening = catalog.MakeSubtitles(hear);
        await Until(() => calls == 1);
        Volatile.Write(ref drag, 1);
        Volatile.Write(ref position, 130);
        waiting.TrySetResult();
        await Task.Delay(250);
        Check(calls == 1, "dragging holds speech requests");
        Volatile.Write(ref position, 160);
        Volatile.Write(ref drag, 0);
        var result = await listening;
        var heard = result.Path == null ? [] : SubtitleFile.Parse(result.Path, File.ReadAllBytes(result.Path))!.Cues;
        Check(result.Ok && calls == 4 && heard.Select(c => c.Text).SequenceEqual(new[] { "台詞です1", "台詞です4", "台詞です2" }) &&
            heard.Last().StartMs == 157000, "jump heard next, failed gap retried at the end");

        calls = 0;
        var outage = await catalog.MakeSubtitles(hear with { VideoPath = NewVideo(room, tone), StartAtCurrent = false,
            Transcribe = (_, _, _) => Task.FromResult(++calls == 2 ? SttResult.Fail("temporary", HttpStatusCode.ServiceUnavailable) : Heard(calls)) });
        Check(outage.Ok && calls == 5 && SubtitleFile.Parse(outage.Path!, File.ReadAllBytes(outage.Path!))!.Cues
            .Select(c => c.Text).SequenceEqual(new[] { "台詞です1", "台詞です5", "台詞です3", "台詞です4" }),
            "later speech survives a temporary failure and precedes the final retry");

        AppState.Change(AppSettings.SubAtOnce, "1");
        var order = new ConcurrentQueue<string>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string first = NewVideo(room, tone), current = NewVideo(room, sample);
        var background = catalog.MakeSubtitles(hear with { VideoPath = first, Transcribe = async (_, _, token) => {
            order.Enqueue("background");
            if (order.Count == 1) await release.Task.WaitAsync(token);
            return Heard(order.Count);
        } });
        await Until(() => order.Count == 1);
        catalog.Line.Watch(new(room, current, () => 0, () => false));
        try {
            var foreground = catalog.MakeSubtitles(hear with { VideoPath = current, Transcribe = (_, _, _) => {
                order.Enqueue("current");
                return Task.FromResult(Heard(0));
            } });
            await Until(() => catalog.Line.Snapshot().Any(e => e.Held));
            release.TrySetResult();
            Check((await foreground).Ok && (await background).Ok && order.Take(3).SequenceEqual(new[] { "background", "current", "background" }),
                "foreground takes the next turn, background resumes at the next piece");
        } finally {
            release.TrySetResult();
            catalog.Line.Watch(null);
            AppState.Change(AppSettings.SubAtOnce, "3");
        }
    }

    static async Task NearEnd(NightCheck.Room room, Server server) {
        var beeps = await Task.Run(Beeps);
        if (beeps == null) { Fail("no test video"); return; }
        string video = NewVideo(room, beeps);
        AppState.Change(AppSettings.SubStart, AppSettings.SubBeginning);
        var languageOnly = new SubtitleGenDialog(Plan(video));
        languageOnly.Show();
        await Settle(languageOnly);
        var buttons = languageOnly.GetVisualDescendants().OfType<Button>().ToList();
        Click(buttons.Single(b => b.Content as string == AppSettings.SttLanguage.Choices.Single(c => c.Value == AppSettings.SttLangJa).Label.Now));
        Click(buttons.Single(b => b.Content as string == AiConnectTexts.SttDialogStart.Now));
        Check(languageOnly.Result is { Adaptive: true, Stt.Language: "ja" }, "changing language alone keeps automatic timing");
        var dialog = new SubtitleGenDialog(Plan(video));
        dialog.Show();
        await Settle(dialog);
        var options = dialog.GetVisualDescendants().OfType<Expander>().First(e => e.Header is string s && s.Contains("세부 조정"));
        options.IsExpanded = true;
        await Settle(dialog);
        var minutes = options.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
        minutes[0].Value = 17;
        minutes[1].Value = 20;
        dialog.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content as string == AppSettings.SubStart.Choices.First(c => c.Value == AppSettings.SubCurrent).Label.Now).IsChecked = true;
        options.BringIntoView();
        await Settle(dialog);
        await Snap(dialog, "subresume-minutes");
        var start = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == AiConnectTexts.SttDialogStart.Now);
        Check(start.TranslatePoint(default, dialog) is { } p && p.Y >= 0 && p.Y + start.Bounds.Height <= dialog.ClientSize.Height,
            "start button remains visible with the audio length expanded");
        Click(start);
        Check(dialog.Result is { Adaptive: false, FirstMinutes: 17, NextMinutes: 20, StartAtCurrent: true, ReuseFinished: false } && Plan(video) is { FirstMinutes: 10, NextMinutes: 15, StartAtCurrent: false },
            "one-time position and minutes leave settings untouched");
        server.Reset();
        var calls = new ConcurrentQueue<string>();
        var reports = new ConcurrentQueue<string>();
        var fake = Plan(video).Stt;
        var plan = dialog.Result! with {
            Translate = null, Ai = null, Position = () => Seconds - 12, OnProgress = reports.Enqueue,
            Stt = new SttConfig(AppSettings.SttGroq, "mock", "whisper-large-v3-turbo", "", ""),
            Transcribe = (cfg, file, stop) => {
                calls.Enqueue(cfg.EffectiveModel);
                return calls.Count == 1 ? Task.FromResult(new SttResult(false, null, "limit", HttpStatusCode.TooManyRequests) {
                    RateLimited = true, RetryAfterSec = 1 }) : SttClient.TranscribeAsync(fake, file, stop);
            }
        };
        var made = await room.Catalog.MakeSubtitles(plan);
        Check(made.Ok && server.Heard.FirstOrDefault() is > 0 and < 30 && server.Heard.Count >= 3, "current position near end is honored, then the rest");
        Check(calls.Count == server.Heard.Count + 1 && calls.All(m => m == "whisper-large-v3-turbo") && reports.Any(t => t.Contains("한도")),
            "first 429 waits and retries the same model for all pieces");
        var row = room.Catalog.AiHistory.Snapshot().Single(r => r.Source == video);
        Check(row.Subtitles?.SpeechRequests == calls.Count && row.Subtitles.SpeechModel == "whisper-large-v3-turbo" &&
            row.Estimate?.Speech is { } cost && Math.Abs(cost - Seconds / 3600d * .04) < .0001, "model, attempts and speech estimate match the requested plan");
        Whole(Path.ChangeExtension(video, ".srt"), false, "near the end");
        using var quit = new CancellationTokenSource();
        int attempts = 0;
        string waiting = NewVideo(room, beeps);
        var cancelPlan = plan with {
            VideoPath = waiting, OnProgress = message => { if (message.Contains("한도")) quit.Cancel(); },
            Transcribe = (cfg, file, stop) => {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(new SttResult(false, null, "limit", HttpStatusCode.TooManyRequests) {
                    RateLimited = true, RetryAfterSec = 2 });
            }
        };
        var cancelled = await room.Catalog.MakeSubtitles(cancelPlan, quit.Token);
        Check(cancelled.Cancelled && attempts == 1 && !File.Exists(Path.ChangeExtension(waiting, ".srt")),
            "cancelling during the limit wait makes no second request");
    }

    static async Task MultiVideo(NightCheck.Room room, Server server) {
        var beeps = await Task.Run(Beeps);
        if (beeps == null) { Fail("no test video"); return; }
        server.Reset(sttDelay: 250);
        server.Translate = _ => "English line";
        AppState.Change(AppSettings.SubAfterMake, AppSettings.SubAfterEn);
        AppState.Change(AppSettings.SubKeepOriginal, "1");
        AppState.Change(AppSettings.SubStart, AppSettings.SubCurrent);
        var first = NewVideo(room, beeps, "첫 영상");
        var directory = Path.GetDirectoryName(first)!;
        var second = Path.Combine(directory, "둘째 영상.mp4");
        File.Copy(beeps, second);
        string[] pair = [first, second];
        var viewers = pair.Select(p => ViewerWindows.Open(room.Catalog, [new ViewerItem(p, Path.GetFileName(p), MediaKind.Video, new FileInfo(p).Length)], 0, null)!).ToArray();
        var chosen = new AiWorkWindow(room.Catalog, pair, false);
        var folder = new AiWorkWindow(room.Catalog, [directory], true);
        try {
            for (int i = 0; i < viewers.Length; i++) {
                var view = viewers[i];
                Place(view, 700, 460);
                await Until(() => view.Status is { Showing: true, Motion: true, DurationMs: > 0 }, 15000);
                view.Engine!.SetPaused(true);
                view.Engine.Seek((i + 1) * 600000);
                Check(await Until(() => view.Status.Paused && Math.Abs(view.Status.PositionMs - (i + 1) * 600000) < 1000, 5000), "open video at its own position");
            }
            chosen.Show();
            folder.Show();
            await Until(() => folder.Measured == 2 && chosen.Measured == 2, 10000);
            Check(chosen.ReadyCount == 2 && folder.ReadyCount == 2 && chosen.CostText == folder.CostText && folder.CostText.Contains("지금 보는 곳") &&
                folder.DescriptionForChat!.Contains("영어"), "selection and folder agree on current position, English and original retention");
            folder.Translation.Apply("", "fake-model-mini");
            Place(folder, 580, 600);
            await Settle(folder);
            await Snap(folder, "subresume-folder");
            var start = folder.Start();
            var confirmation = folder.OwnedWindows.OfType<AskWindow>().Single();
            Click(confirmation.ActionsForChecks.Children.OfType<Button>().Last());
            await start;
            bool shown = await Until(() => viewers.All(v => v.Status.Subtitle?.Cues.Count > 0), 60000);
            Check(shown && viewers.Select((v, i) => Math.Abs(v.Status.Subtitle!.Cues[0].StartMs - (i + 1) * 600000) < 6000).All(x => x), "two viewers receive the first lines at their own positions");
            Check(await Until(() => room.Catalog.Line.Count == 0, 120000), "both folder jobs finish");
            Check(server.LastModel == "fake-model-mini" && Plan(first).Ai?.EffectiveModel == "fake-model" &&
                pair.All(p => File.Exists(Path.ChangeExtension(p, ".srt")) && File.ReadAllText(Path.ChangeExtension(p, ".srt")).Contains("English line") &&
                File.Exists(Path.Combine(directory, Path.GetFileNameWithoutExtension(p) + " (jap).srt"))), "one-time translation model, output and retained original agree");
        } finally {
            folder.Close();
            chosen.Close();
            foreach (var view in viewers) view.Close();
            await Until(() => ViewerWindows.Open_.Count == 0, 5000);
            AppState.Change(AppSettings.SubAfterMake, AppSettings.SubAfterAuto);
            AppState.Change(AppSettings.SubKeepOriginal, "0");
            AppState.Change(AppSettings.SubStart, AppSettings.SubBeginning);
        }
    }

    static async Task Embedded(NightCheck.Room room, string sample) {
        string clip = NewVideo(room, sample);
        string file = Path.Combine(Path.GetDirectoryName(clip)!, "내장.mkv");
        string source = Path.ChangeExtension(clip, ".srt");
        var cues = Enumerable.Range(0, 100).Select(i => new SrtEntry(i * 200, (i + 1) * 200, $"테스트 {i}")).ToList();
        File.WriteAllText(source, SubtitleSplitter.BuildSrt(cues));
        var result = await Task.Run(() => Ffmpeg.Run(room.Ffmpeg, $"-nostdin -v error -i {Ffmpeg.Quote(clip)} -i {Ffmpeg.Quote(source)} -map 0:v:0 -map 1:s:0 -c copy -metadata:s:s:0 language=kor -metadata:s:s:0 title=한국어 {Ffmpeg.Quote(file)}"));
        if (!Check(result.ExitCode == 0, "mux a Korean text subtitle in a temporary video " + result.Errors)) return;
        var hash = await Task.Run(() => SubtitleLedger.HashOfFile(file));
        var tracks = await room.Catalog.Tracks(file, default);
        Check(tracks is [{ Picture: false }] && tracks[0].Label.Contains("kor"), "stream number and language");
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(file, Path.GetFileName(file), MediaKind.Video, new FileInfo(file).Length)], 0, null)!;
        Place(view, 960, 620);
        try {
            if (!Check(await Until(() => view.Status is { Showing: true, Motion: true, HasOwnSubtitle: true }, 10000), "embedded track detected")) return;
            view.Engine!.SetPaused(true);
            view.Run("openSubtitles", button: true);
            await Until(() => view.ExplorerForChecks is { IsVisible: true }, 5000);
            var explorer = view.ExplorerForChecks!;
            Place(explorer, 475, 545);
            await Settle(explorer);
            await Snap(explorer, "subresume-embedded");
            Click(explorer.ExtractButton);
            if (!Check(await Until(() => explorer.RowCountForChecks == 100, 10000) && view.Status.Subtitle is { Extracted: true } &&
                !File.Exists(Path.ChangeExtension(file, ".srt")), "extracted text listed without writing a sidecar")) return;
            await Settle(explorer);
            await Snap(explorer, "subresume-embedded-read");
            Click(explorer.SaveButton);
            Check(await Until(() => view.Status.Subtitle is { Extracted: false }, 5000) &&
                File.ReadAllText(Path.ChangeExtension(file, ".srt")).Contains("테스트 99") &&
                await Task.Run(() => SubtitleLedger.HashOfFile(file) == hash), "explicit save creates a sidecar without changing the video");
            var delayed = view.BatchSubtitleDisplay(file);
            using var data = new DataTransfer();
            data.Add(DataTransferItem.CreateFile((await view.StorageProvider.TryGetFileFromPathAsync(source))!));
            var drop = new DragEventArgs(DragDrop.DropEvent, data, view, new(3, 3), KeyModifiers.None) { DragEffects = DragDropEffects.Copy };
            view.RaiseEvent(drop);
            Check(drop.Handled && drop.DragEffects == DragDropEffects.Copy, "drop opens a subtitle as a copy");
            Check(await Until(() => view.Status.Subtitle?.Path == source, 5000), "opened another subtitle");
            delayed(Path.ChangeExtension(file, ".srt"), null);
            await Settle(explorer);
            Check(view.Status.Subtitle?.Path == source, "a late result leaves the newly opened subtitles in place");
            var list = explorer.ListForChecks;
            var pointer = new Pointer(1, PointerType.Mouse, true);
            list.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, list, pointer, explorer, new(5, 5), 1, new PointerPointProperties(), KeyModifiers.None));
            AppState.Change(AppSettings.SubtitleExplorerFollowPause, 1);
            view.Engine.Seek(9000);
            view.Engine.SetPaused(false);
            Check(await Until(() => explorer.ScrolledForChecks > 0, 5000), "hover leaves current line following active");
            list.RaiseEvent(new PointerWheelEventArgs(list, pointer, explorer, new(5, 5), 2, new PointerPointProperties(), KeyModifiers.None, new(0, 1)));
            explorer.ScrolledForChecks = 0;
            await Settle(explorer, 100);
            Check(explorer.ScrolledForChecks == 0, "wheel pauses following");
            Check(await Until(() => explorer.ScrolledForChecks > 0, 5000), "following returns after the configured pause");
            var bar = list.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
                .First(b => b.Orientation == Avalonia.Layout.Orientation.Vertical);
            bar.RaiseEvent(new PointerPressedEventArgs(bar, pointer, explorer, new(5, 5), 3, new PointerPointProperties(), KeyModifiers.None, 1));
            explorer.ScrolledForChecks = 0;
            await Settle(explorer, 1300);
            Check(explorer.ScrolledForChecks == 0, "holding the scrollbar stops following past the pause");
            bar.RaiseEvent(new PointerReleasedEventArgs(bar, pointer, explorer, new(5, 5), 4, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left));
            Check(await Until(() => explorer.ScrolledForChecks > 0, 5000), "following returns after releasing the scrollbar");
            var search = explorer.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == ViewerTexts.SubtitleSearch.Now);
            search.Text = "테스트";
            await Settle(explorer);
            explorer.ScrolledForChecks = 0;
            await Settle(explorer);
            Check(explorer.ScrolledForChecks == 0, "search keeps its position during playback");
            search.Text = "";
            view.Engine.SetPaused(true);
            await Settle(explorer);
            explorer.ListForChecks.SelectedIndex = 1;
            explorer.ListForChecks.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = explorer.ListForChecks, Key = Key.F2 });
            await Settle(explorer);
            var editor = explorer.GetVisualDescendants().OfType<TextBox>().First(t => t.AcceptsReturn && t.IsVisible);
            editor.Focus();
            editor.SelectAll();
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, PhysicalKey = PhysicalKey.Delete, Source = editor });
            Check(editor.Text == "" && File.Exists(file) && view.Status.Subtitle?.Path == source, "Delete edits only the selected text");
            explorer.Close();
        } finally { view.Close(); await Until(() => ViewerWindows.Open_.Count == 0, 5000); }
    }
}
