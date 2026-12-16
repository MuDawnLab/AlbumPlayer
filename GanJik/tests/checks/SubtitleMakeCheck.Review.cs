using AlbumPlayer.App.Viewer;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class SubtitleMakeCheck {
    static string? ToneVideo(string name, int start, int seconds) => TestMedia.Made(name,
        $"-f lavfi -i testsrc2=size=320x180:rate=5:duration={seconds} -f lavfi -i \"aevalsrc='if(lt(t,{start})+gt(mod(t,5),4),0,0.6*sin(2*PI*440*t))':s=16000:d={seconds}\" -c:v h264_mf -hw_encoding 0 -b:v 200k -pix_fmt nv12 -c:a aac");

    static async Task FirstLines(NightCheck.Room room, Server server, string sample) {
        foreach (bool drop in new[] { false, true }) {
            server.Reset();
            string video = NewVideo(room, sample);
            string source = Path.ChangeExtension(video, ".ja.srt");
            var lines = Enumerable.Range(0, 63).Select(i => new SrtEntry(i * 5000, i * 5000 + 3000, $"日本語{i}")).ToList();
            File.WriteAllText(source, SubtitleSplitter.BuildSrt(lines));
            server.DropStream = drop;
            server.OmitMiddle = !drop;
            var hold = server.HoldStream = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var previews = new System.Collections.Concurrent.ConcurrentQueue<SubtitleFile>();
            var task = room.Catalog.MakeSubtitles(Plan(video) with {
                FromOriginal = source, Position = () => 301, Preview = previews.Enqueue, Review = false
            });
            try {
                if (drop) Check(await Until(() => previews.Any(f => f.Cues.Count == 2), 5000),
                    "a second line in the same stream appears without another event or a completed request");
            } finally { hold.TrySetResult(); }
            var result = await task;
            var first = previews.FirstOrDefault()?.Cues.FirstOrDefault();
            Check(result.Ok && first?.StartMs == 310000 && first.Text == "셋" &&
                previews.Any(f => f.Cues.Any(q => q.StartMs == 300000 && q.Text == "하나")) &&
                server.Requested.Take(4).SequenceEqual(["日本語60", "日本語61", "日本語62", "日本語61"]) &&
                server.Requested.Count == 64 && server.Plain, $"current line first, only missing index retried, stable out-of-order cues (disconnect={drop})");
        }
    }

    public static async Task ReviewChecks() {
        if (await NightCheck.Open() is not { } room) return;
        MadeUp.NoDrives(room.Catalog);
        using var server = new Server(room.Ffmpeg);
        AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        AppState.Change(AppSettings.SttEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.ViewerTheme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.SubChunkLines, "20");
        string? sample = await Task.Run(() => ToneVideo("subreview-phrases.mp4", 0, 13));
        if (sample == null) { Fail("no sample"); await NightCheck.Close(room); return; }
        try {
            var estimate = AiEstimate.For(3600, "deepgram", "nova-3", "deepseek", "deepseek-flash", 1, 1, 2) with { Review = true };
            Check(Math.Abs(estimate.Speech!.Value - .0043 / 60) < 1e-10 &&
                Math.Abs(estimate.TextCost()!.Value - (.033 / 2 + .009 / 4 + .015 * 1.5 + .024)) < 1e-10,
                "one second of audio, half translation, full review and context on both passes");
            string demo = NewVideo(room, sample);
            foreach (var (width, height) in new[] { (1280, 672), (1138, 663), (960, 660) }) {
                // Fit the logical viewport on displays narrower than the requested layout.
                AppState.Change(AppSettings.UiScale, width == 1280 ? "85" : "100");
                double scale = UiScale.Current;
                var settings = new OptionsWindow();
                Place(settings, width * scale, height * scale);
                settings.Show();
                settings.Go("ai.make", AppSettings.SttLanguage.Key);
                await Settle(settings, 400);
                await Snap(settings, $"subtitle-settings-{width}");
                AppState.Change(AppSettings.SubAiProvider, AppSettings.AiDeepSeek);
                AppState.Change(AppSettings.SubAiModel, "deepseek-flash");
                AppState.Change(AppSettings.SubAiEffort, "medium");
                settings.Go("ai.subtitle", AppSettings.SubAiModel.Key);
                await Settle(settings, 400);
                var hint = settings.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(b => b.IsEffectivelyVisible && b.Text?.Contains("V4.1 Flash") == true);
                var max = settings.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.Content as string == "가장 높게");
                max?.BringIntoView();
                Check(max != null && !settings.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == "보통"), "DeepSeek only offers supported levels");
                await Settle(settings);
                Check(hint != null && AppState.Settings.Get(AppSettings.SubAiEffort) == "medium", "DeepSeek version and preserved medium");
                await Snap(settings, $"subtitle-model-{width}");
                settings.Close();
                AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
                AppState.Change(AppSettings.SubAiModel, "fake-model");
                AppState.Change(AppSettings.SubAiEffort, AppSettings.EffortAuto);
                var choose = new SubtitleGenDialog(Plan(demo));
                Place(choose, 520 * scale, 620 * scale);
                choose.Show();
                await Settle(choose);
                await Snap(choose, $"subtitle-choose-{width}");
                choose.Close();
                var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(demo, "Sample.mp4", MediaKind.Video, new FileInfo(demo).Length)], 0, null)!;
                Place(view, width * scale, height * scale);
                if (await Until(() => view.Status is { Showing: true, Motion: true }, 10000)) {
                    var engine = view.Engine!;
                    engine.SetPaused(true);
                    engine.HoldBarForChecks(true);
                    engine.SubtitleWork("현재 장면 번역 중 · 00:00:01", "번역 중 · 00:00:01", "현재 장면 번역 중 · 00:00:01");
                    Check(await Until(() => !engine.PlaceOf(OsdHit.SubtitleWork).IsEmpty, 3000), $"subtitle progress hit area {width}");
                    await Settle(view);
                    await ViewerChecks.Save(view, $"subtitle-bar-{width}");
                    if (width == 960) {
                        engine.SubtitleWork("", "", "");
                        Check(await Until(() => engine.PlaceOf(OsdHit.SubtitleWork).IsEmpty), "cleared simulated label");
                        var finished = await room.Catalog.MakeSubtitles(Plan(demo) with { Review = false });
                        Check(finished.Ok && await Until(() => !engine.PlaceOf(OsdHit.SubtitleWork).IsEmpty), "finished subtitles stay on bar");
                        await ViewerChecks.Save(view, "subtitle-bar-done");
                        var point = engine.PlaceOf(OsdHit.SubtitleWork).Middle;
                        foreach (var action in new[] { HostMouse.Move, HostMouse.LeftDown, HostMouse.LeftUp })
                            engine.Mouse(new HostMouseEvent(action, (int)point.X, (int)point.Y));
                        Check(await Until(() => QueueWindow.Current != null && engine.PlaceOf(OsdHit.SubtitleWork).IsEmpty),
                            "click opens progress and clears completion");
                        QueueWindow.CloseIfOpen();
                    }
                } else Fail("no video for subtitle progress");
                view.Close();
                await Until(() => ViewerWindows.Open_.Count == 0, 5000);
            }
            var options = new OptionsWindow();
            Place(options, 960, 660);
            options.Show();
            options.Go("ai.make", AppSettings.SubReview.Key);
            await Settle(options, 400);
            await Snap(options, "subreview-options");
            options.Go("ai.make", AppSettings.SubOpeningSeconds.Key);
            await Settle(options, 400);
            await Snap(options, "subreview-opening");
            options.Close();
            foreach (var kind in new[] { "complete", "disabled", "invalid", "cancel", "balance", "edited" }) {
                server.Reset();
                string video = NewVideo(room, sample);
                string path = Path.ChangeExtension(video, ".srt");
                string original = Path.ChangeExtension(video, ".ja.srt");
                var rows = Enumerable.Range(0, 53).Select(i => new SrtEntry(500 * i, 500 * i + 450, $"字幕の確認です{i}")).ToList();
                var source = SubtitleSplitter.BuildSrt(rows, preserveTimes: true);
                var draft = SubtitleSplitter.BuildSrt(rows.Select(r => r with { Text = "한국어 대사" }).ToList(), preserveTimes: true);
                File.WriteAllText(original, source);
                using var stop = new CancellationTokenSource();
                bool tooEarly = false;
                server.RejectReview = kind == "balance";
                server.Revise = (start, end) => {
                    if (server.Requested.Count != rows.Count || File.ReadAllText(path) != draft && kind != "edited") tooEarly = true;
                    if (kind == "cancel" && start > 0) stop.Cancel();
                    if (kind == "invalid" && start > 0) return """{"first":20,"last":39,"edits":[{"i":1,"was":"한국어 대사","t":"잘못된 줄"}]}""";
                    if (kind == "edited") File.WriteAllText(path, draft.Replace("한국어 대사", "직접 고친 대사"));
                    return $$$"""{"first":{{{start}}},"last":{{{end}}},"edits":[{"i":{{{end}}},"was":"한국어 대사","t":"고친 대사"}]}""";
                };
                var result = await room.Catalog.MakeSubtitles(Plan(video) with {
                    FromOriginal = original, PreScan = false, Review = kind != "disabled", PreserveExisting = true,
                }, stop.Token);
                Check(result.Ok && !tooEarly && File.ReadAllText(original) == source && result.Path == path,
                    $"{kind}: original unchanged, full draft on disk before review, {result.Note} {result.Error}");
                if (!File.Exists(path)) continue;
                if (kind == "complete") {
                    var expected = rows.Select((r, i) => r with { Text = i is 19 or 39 or 52 ? "고친 대사" : "한국어 대사" }).ToList();
                    Check(server.Reviewed.SequenceEqual(Enumerable.Range(0, rows.Count)) &&
                        File.ReadAllText(path) == SubtitleSplitter.BuildSrt(expected, preserveTimes: true), "entire range reviewed, only requested edits, exact timings");
                } else if (kind == "edited") {
                    Check(File.ReadAllText(path) == draft.Replace("한국어 대사", "직접 고친 대사") && result.Note.Length > 0, "edits during review are kept");
                } else {
                    Check(File.ReadAllText(path) == draft && (kind == "disabled" ? server.Reviewed.IsEmpty : result.Note.Length > 0),
                        $"{kind}: draft retained without partial corrections");
                }
            }
            server.Reset();
            await FirstLines(room, server, sample);
            server.Reset();
            var intro = NewVideo(room, sample);
            server.Hear = n => n == 1 ? """{"language":"ja","segments":[],"text":""}"""
                : """{"language":"ja","segments":[{"start":0.1,"end":1.6,"text":"こんにちは。"}]}""";
            var after = await room.Catalog.MakeSubtitles(Plan(intro));
            Check(after.Ok && server.Heard.Count == 2 && server.Requested.SequenceEqual(["こんにちは。"]) &&
                SubtitleFile.Parse(after.Path!, File.ReadAllBytes(after.Path!))?.Cues.SingleOrDefault()?.StartMs == Math.Round(server.Heard[0] * 1000) + 100,
                "a reply without speech extends the search from the actual cut");
            server.Reset();
            var quiet = await Task.Run(() => ToneVideo("subreview-quiet.mp4", 32, 35));
            server.Hear = _ => """{"language":"ja","segments":[{"start":32,"end":34,"text":"こんにちは。"}]}""";
            var late = await room.Catalog.MakeSubtitles(Plan(NewVideo(room, quiet!)));
            Check(late.Ok && server.Asked == 1 && server.Heard.Single() > 34 && !server.Wav &&
                SubtitleFile.Parse(late.Path!, File.ReadAllBytes(late.Path!))?.Cues.Single().StartMs == 32000,
                "long quiet lead-in retained in a single MP3 request");
            server.Reset();
            string? silent = await Task.Run(() => TestMedia.Video("subreview-silent.mp4", 320, 180, 5, 3));
            string? mute = await Task.Run(() => TestMedia.Made("subreview-no-track.mp4",
                "-f lavfi -i testsrc2=size=320x180:rate=5:duration=3 -an -c:v h264_mf -hw_encoding 0 -b:v 200k -pix_fmt nv12"));
            if (silent == null || mute == null) { Fail("no silent sample"); return; }
            var empty = await room.Catalog.MakeSubtitles(Plan(NewVideo(room, silent)));
            Check(!empty.Ok && server.Asked == 0 && empty.Error == AiConnectTexts.SttEmptyResult.Now, "digital silence sends no request");
            var missing = await room.Catalog.MakeSubtitles(Plan(NewVideo(room, mute)));
            Check(!missing.Ok && server.Asked == 0 && missing.Error.Contains(AiConnectTexts.SttNoAudio.Now), "missing track sends no request");
        } finally { await NightCheck.Close(room); }
    }
}
