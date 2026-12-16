using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Shell;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class AiMenuCheck {
    static async Task Queue(Catalog catalog, string[] pair) {
        var history = catalog.AiHistory;
        var jobs = catalog.Jobs;
        var example = AiEstimate.For(3600, "deepgram", "", "deepseek", "deepseek-chat");
        Check(example.Speech == .258 && example.Translation == .033, "one hour of Nova-3 and Flash, including migrated names");
        var fresh = SubtitleMaking.Remaining(3600, [(0, 1200), (600, 1800)]);
        var resumed = AiEstimate.For(3600, "deepgram", "", "deepseek", "deepseek-chat", fresh);
        Check(fresh == 1800 && resumed.Speech == .129 && resumed.Translation == .033 &&
            AiEstimate.For(10, null, "", "deepseek", "deepseek-chat", 0, 51).Describe().Contains("51"),
            "count reused audio once and separate translation volume");
        Check(AiEstimate.For(1800, "groq", "", null, "").Speech == .02 &&
            AiEstimate.Hourly("openai", "whisper-1") == .36, "paid Groq and Whisper rates");
        Check(AiEstimate.For(null, "deepgram", "", null, "").Speech == null &&
            AiEstimate.For(60, "custom", "nova-3", "custom", "deepseek-flash") is { Speech: null, Translation: null },
            "no estimate for missing lengths or custom services");
        var playing = history.Begin(pair[0], AiOperation.Edit, "영상 편집 · left.mp4", "준비 중")!;
        var waiting = history.Begin(pair[1], AiOperation.Edit, "영상 편집 · right.mp4", "준비 중")!;
        Check(history.Begin(pair[0].ToUpperInvariant(), AiOperation.Edit, "duplicate", "") == null, "reject duplicate edits");
        history.Estimate(playing.Id, example);
        playing.Report(.25, "장면을 확인하고 있습니다.");
        waiting.Waiting("앞의 작업이 끝나기를 기다립니다.");
        var screen = new QueueWindow(catalog);
        screen.Show();
        await Settle(screen);
        await Snap(screen, "ai-queue");
        jobs.Cancel(waiting.Id);
        Check(waiting.Stop.IsCancellationRequested && !playing.Stop.IsCancellationRequested, "cancel waiting only");
        waiting.Cancelled();
        playing.Report(.5, "sensitive transient text");
        screen.Close();
        Check(!playing.Stop.IsCancellationRequested, "closing progress keeps work");
        await history.Saved;
        var recovered = new AiHistory(catalog.Paths.Root, new JobRegistry());
        await recovered.Saved;
        var old = recovered.Snapshot();
        Check(old.Any(x => x.Source == pair[0] && !x.Active && x.Phase == JobPhase.Running) &&
            old.Any(x => x.Source == pair[1] && x.Phase == JobPhase.Cancelled), "restore status without running");
        Check(old.Any(x => x.Estimate == example), "numeric cost estimate survives restart");
        Check(old.All(x => x.Lines.Length == 0), "no transient logs restored");
        jobs.Cancel(playing.Id);
        playing.Cancelled();
        var retry = history.Begin(pair[1], AiOperation.Edit, "영상 편집 · right.mp4", "준비 중")!;
        retry.Failed("파일을 찾지 못했습니다.");
        screen = new QueueWindow(catalog);
        Place(screen, 440, 450);
        screen.Show();
        await Settle(screen);
        await Snap(screen, "ai-queue-small");
        screen.Close();
        history.ClearFinished();
        await history.Saved;
        Check(history.Snapshot().Length == 0 && !history.StorageError, "history cleared");
    }

    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        using var server = new AiCheckServer(room.Ffmpeg);
        var catalog = room.Catalog;
        AiWorkWindow? window = null;
        try {
            var home = Directory.CreateDirectory(Path.Combine(room.Media, "selection")).FullName;
            var sub = Directory.CreateDirectory(Path.Combine(home, "nested")).FullName;
            string first = Path.Combine(home, "one.mp4"), second = Path.Combine(home, "two.mp4"), third = Path.Combine(sub, "three.mp4");
            const string header = "1\n00:00:01,000 --> 00:00:02,000\n";
            var ledger = catalog.SubtitlesMade;
            await Task.Run(() => {
                string sample = Environment.GetEnvironmentVariable("ALBUM_AI_SAMPLE") ?? TestMedia.Videos()[0];
                foreach (string path in new[] { first, second, third }) File.Copy(sample, path);
                File.WriteAllText(Path.ChangeExtension(first, ".srt"), header + "Hello");
                File.WriteAllText(Path.ChangeExtension(second, ".srt"), header + "안녕하세요");
                string part = Path.ChangeExtension(third, ".srt");
                File.WriteAllText(part, header + "일부만 번역");
                ledger.Put(SubtitleLedger.HashOfFile(part), new SubtitleMark(false, false, "ko", 20, [(0, 5)]));
                var targets = AiBatch.Scan([home, sub], true, true, ledger, default);
                Check(targets.Videos.Length == 3 && targets.Videos.Single(v => v.Partial).Needed(BatchTask.Both), "nested folders, duplicates and incomplete translations");
                Check(targets.Videos.Count(v => v.Needed(BatchTask.Translate)) == 1 && targets.Videos.Count(v => v.Needed(BatchTask.Recognise)) == 1, "original, Korean and missing originals");
                Check(AiBatch.Scan([second, first, first], false, false, ledger, default).Videos.Length == 2, "deduplicate the selection");
            });
            AppState.Change(AppSettings.SttProvider, AppSettings.SttDeepgram);
            AppState.Change(AppSettings.SubAiProvider, AppSettings.AiDeepSeek);
            window = new AiWorkWindow(catalog, [third], false);
            window.Show();
            Check(await MadeUp.Until(() => window.Measured == 1, 10000), "video length measured locally");
            await Settle(window);
            await Snap(window, "ai-prices");
            window.Help.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            var guide = AiHelp.OpenGuide!;
            try {
                Place(guide, 960, 620);
                await Settle(guide);
                Check(guide.Active == AiHelp.Topic.Both && guide.Owner == null, "task opens independent subtitle guide");
                await Snap(guide, "ai-help");
                foreach (var task in Enum.GetValues<BatchTask>().Where(t => t.Supported())) {
                    guide.Select(AiHelp.For(task));
                    Check(guide.Active == AiHelp.For(task), $"guide for {task}");
                }
                guide.Select(AiHelp.Topic.Speech);
                await Settle(guide);
                await Snap(guide, "ai-help-speech");
                var provider = guide.GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                    .First(b => b.Content is Avalonia.Controls.TextBlock txt && txt.Text!.Contains("Nova-3"));
                provider.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Settle(guide);
                Check(guide.GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                    .Any(b => b.IsEffectivelyVisible && b.Content is string s && s.Contains("공식 요금표")), "expanded official rates");
                await Snap(guide, "ai-help-provider");
                Place(guide, 465, 615);
                guide.Select(AiHelp.Topic.Edit);
                await Settle(guide);
                await Snap(guide, "ai-help-narrow");
                Check(guide.GetVisualDescendants().OfType<Avalonia.Controls.ComboBox>().Any(c => c.IsVisible), "compact guide selector");
                var chooser = guide.GetVisualDescendants().OfType<Avalonia.Controls.ComboBox>().Single();
                chooser.SelectedIndex = (int)AiHelp.Topic.Chat;
                Check(guide.Active == AiHelp.Topic.Chat, "compact navigation");
                guide.Select(AiHelp.Topic.Setup);
                await Settle(guide);
                foreach (var (service, step) in new[] { ("Deepgram", "Create Key"), ("DeepSeek", "Top up") }) {
                    var toggle = guide.GetVisualDescendants().OfType<Button>()
                        .Single(b => b.Content is TextBlock text && text.Text!.Contains(service));
                    toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    await Settle(guide);
                    Check(guide.GetVisualDescendants().OfType<TextBlock>()
                        .Any(t => t.IsEffectivelyVisible && t.Text?.Contains(step) == true), $"setup steps for {service}");
                    await Snap(guide, "ai-setup-" + service);
                    toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                }
            } finally { guide.Close(); }
            var privateSettings = SettingsSnapshot.Empty
                .With(AppSettings.NewFilesFolder, @"C:\not-for-export")
                .With(AppSettings.GiveWayPrograms, "not-for-export.exe")
                .With(AppSettings.AiEndpoint, "https://example.invalid/not-for-export")
                .With(AppSettings.ImgEditEraseModel, "not-for-export-model")
                .With(AppSettings.SttFirstPieceMinutes, 17);
            string catalogText = AiAssistant.BuildSettingsCatalog(privateSettings);
            Check(!catalogText.Contains("not-for-export") && catalogText.Contains("now=17") &&
                !catalogText.Contains("aiEndpoint"), "direct questions omit free text, paths and service data");
            AppState.Change(AppSettings.SubChunkLines, "80");
            AppState.Change(AppSettings.SubReview, "1");
            var language = L.Current;
            try {
                foreach (var locale in Enum.GetValues<AppLanguage>()) {
                    L.Use(locale);
                    var help = new AiHelp(AiHelp.Topic.Translate);
                    try {
                        Place(help, 960, 620);
                        help.Show();
                        await Settle(help);
                        Check(help.Title == (locale switch {
                            AppLanguage.Korean => "AI 사용 안내",
                            AppLanguage.English => "AI guide",
                            AppLanguage.Japanese => "AI利用ガイド",
                            _ => "AI 使用指南"
                        }), $"AI guide title in {locale}: {help.Title}");
                        var range = L.PF("{0}초부터 {1}초", "{1}s from {0}s", 5, 7);
                        Check(range.Contains("5") && range.Contains("7") &&
                            (locale == AppLanguage.English || !range.Contains("from")), $"AI range in {locale}: {range}");
                        bool Has(string text) => help.GetVisualDescendants().OfType<TextBlock>()
                            .Any(t => t.IsEffectivelyVisible && t.Text?.Replace("\u2009", "").Replace("\u2060", "").Contains(text) == true);
                        await Snap(help, "ai-help-" + L.Code);
                        Check(Has("$0.0375–$0.075") && Has("$0.1386–$0.2772"), $"one hour translation estimates {locale}");
                        var minutes = help.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "EstimateMinutes");
                        minutes.Text = "30";
                        await Settle(help);
                        Check(Has("–$0.0375") && Has("$0.0693–$0.1386"), $"new duration changes both translation estimates {locale}");
                        help.Select(AiHelp.Topic.Both);
                        await Settle(help);
                        Check(Has("–$0.1665"), $"duration carried to speech plus translation {locale}");
                        help.Select(AiHelp.Topic.Speech);
                        Place(help, 430, 550);
                        await Settle(help);
                        Check(Has("$0.02") && Has("$0.129") && Has("$0.18"), $"three speech providers {locale}");
                        await Snap(help, "ai-comparison-" + L.Code);
                        minutes = help.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "EstimateMinutes");
                        minutes.Text = "0";
                        await Settle(help);
                        Check(!Has("$0.129") && Has("1.5"), $"invalid duration clears estimate {locale}");
                        minutes.Text = "1.5";
                        await Settle(help);
                        Check(Has("$0.009"), $"fractional minutes accepted {locale}");
                    } finally { help.Close(); }
                }
            } finally { L.Use(language); }
            window.Close();
            AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
            AppState.Change(AppSettings.SttEndpoint, server.Url);
            AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.SubAiEndpoint, server.Url);
            AppState.Change(AppSettings.SubAiModel, "fake-model");
            AppState.Change(AppSettings.AiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.AiEndpoint, server.Url);
            AppState.Change(AppSettings.AiModel, "chat-test");
            window = new AiWorkWindow(catalog, [second], false, initial: BatchTask.Summary);
            window.Show();
            Check(await MadeUp.Until(() => window.CanStart, 10000), "Korean subtitles eligible for summary");
            foreach (bool send in new[] { false, true }) {
                var submission = window.Start();
                Check(await MadeUp.Until(() => window.OwnedWindows.OfType<AskWindow>().Any(), 10000), "review summary destination");
                var dialog = window.OwnedWindows.OfType<AskWindow>().Single();
                if (send) dialog.ActionsForChecks.Children.OfType<Avalonia.Controls.Button>().Last()
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                else dialog.Close();
                await submission;
                if (!send) Check(!catalog.AiHistory.Snapshot().Any(x => x.Operation == AiOperation.Summary), "cancel before sending transcript");
            }
            Check(await MadeUp.Until(() => File.Exists(second + ".summary.txt"), 10000) &&
                File.ReadAllText(second + ".summary.txt") == "인사", "summary saved beside original");
            window.Close();
            window = new AiWorkWindow(catalog, [home], true);
            window.Show();
            Check(await MadeUp.Until(() => window.Batch?.Videos.Length == 2, 10000) && window.Owner == null, "independent window, subfolders off");
            await Settle(window);
            await Snap(window, "ai-menu");
            Check(server.LastPlan == null && AiWorkWindow.Sensitive(@"C:\demo\one.mp4") && AiWorkWindow.Sensitive("sk-demo"), "private chat inputs rejected locally");
            window.SelectMedia(BatchTask.Translate);
            await Settle(window);
            await Snap(window, "ai-translation");
            Check(!window.CostText.Contains("음성") && !window.CostText.Contains("Nova-3"), "translation-only estimate omits speech charges");
            var cancelled = window.Start();
            var review = window.OwnedWindows.OfType<AskWindow>().Single();
            await Settle(review);
            await Snap(review, "ai-translation-confirm");
            review.Close();
            await cancelled;
            Check(server.Asked == 0 && server.Batches == 0 && catalog.Line.Count == 0, "cancel without queuing");
            var confirmed = window.Start();
            review = window.OwnedWindows.OfType<AskWindow>().Single();
            review.ActionsForChecks.Children.OfType<Avalonia.Controls.Button>().Last()
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await confirmed;
            await window.Start();
            Check(await MadeUp.Until(() => catalog.Line.Count == 0, 30000), "queue finished");
            Check(server.Asked == 0 && server.Batches == 1, $"translate once, no recognition: {server.Asked}, {server.Batches}");
            Check(File.ReadAllText(Path.ChangeExtension(first, ".srt")) == header + "Hello" &&
                File.ReadAllText(Path.ChangeExtension(second, ".srt")) == header + "안녕하세요" && Directory.GetFiles(home, "*.srt").Length == 3, "existing subtitles retained and separate output");
            window.Close();
            window = new AiWorkWindow(catalog, [first, third], false);
            window.Show();
            Check(await MadeUp.Until(() => window.Batch?.Videos.Length == 2, 10000), "two chosen videos inspected");
            await Settle(window);
            await Snap(window, "ai-menu-both");
            window.Close();
            string still = Path.Combine(home, "photo.jpg");
            await Task.Run(() => File.Copy(Environment.GetEnvironmentVariable("ALBUM_AI_PHOTO") ?? TestMedia.Photo("photo-a.jpg", 600, 400, 1), still));
            window = new AiWorkWindow(catalog, [still], false);
            window.Show();
            Check(await MadeUp.Until(() => window.Batch?.Files.SingleOrDefault() == still, 10000), "single photo ready to edit");
            Place(window, 440, 460);
            await Settle(window);
            await Snap(window, "ai-menu-photo");
            window.SelectMedia(BatchTask.Restore);
            await window.Start();
            Check(await MadeUp.Until(() => File.Exists(still + ".restored.png"), 20000), "queue and restore colors locally");
            await window.Start();
            Check(catalog.AiHistory.Snapshot().Count(x => x.Operation == AiOperation.Restore) == 1, "skip completed restoration");
            window.SelectMedia(BatchTask.Edit);
            Check(window.Selected == BatchTask.Edit && window.CanStart, "prepare editor without uploading");
            await Task.Run(() => {
                var other = Path.ChangeExtension(third, ".mkv");
                File.Copy(third, other);
                var ambiguous = AiBatch.Scan([third, other], false, false, ledger, default);
                Check(ambiguous.Videos.Length == 0 && ambiguous.Failed == 2, "videos sharing one subtitle name are held back");
            });
            window.Close();
            var pair = new[] { Path.Combine(home, "left.mp4"), Path.Combine(home, "right.mp4") };
            await Task.Run(() => {
                var result = Ffmpeg.Run(room.Ffmpeg, "-v error -f lavfi -i color=black:s=160x90:d=4 -f lavfi -i sine=frequency=440:duration=4 -c:v mpeg4 -ac 2 -c:a aac " + Ffmpeg.Quote(pair[0]));
                Check(result.ExitCode == 0, "made a short tone with a picture");
                File.Copy(pair[0], pair[1]);
            });
            await Task.Run(async () => {
                foreach (var kind in new[] { AiOperation.Voice, AiOperation.Smooth }) {
                    var work = new MediaWork(pair[0], kind);
                    await work.Save(catalog.Paths, room.Ffmpeg, catalog.FfprobePath, 50, null, default);
                    Check(File.Exists(work.Target), "local audio/video output " + kind);
                }
            });
            await Queue(catalog, pair);
            server.Reset();
            window = new AiWorkWindow(catalog, pair, false);
            window.Show();
            Check(await MadeUp.Until(() => window.Batch?.Videos.Length == 2 && window.Measured == 2, 10000), "two videos without subtitles");
            var submitBoth = window.Start();
            window.OwnedWindows.OfType<AskWindow>().Single().ActionsForChecks.Children.OfType<Avalonia.Controls.Button>().Last()
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await submitBoth;
            Check(await MadeUp.Until(() => catalog.Line.Count == 0, 30000), "both jobs finished");
            Check(server.Asked == 2 && server.Batches == 2 && pair.All(path =>
                Directory.GetFiles(home, Path.GetFileNameWithoutExtension(path) + "*.srt").Length == 1 && File.Exists(Path.ChangeExtension(path, ".srt"))),
                $"only the translation remains per video by default: {server.Asked} recognitions and {server.Batches} translations");
        } finally { window?.Close(); await NightCheck.Close(room); }
    }
}

// Some Windows environments allow loopback sockets but cannot register an HTTP listener.
internal sealed class AiCheckServer : IDisposable {
    readonly SubtitleMakeCheck.Server? server;
    readonly TcpListener? listener;
    int asked, batches;
    string? plan;
    volatile bool reject;
    public string Url { get; }
    public int Asked => server?.Asked ?? asked;
    public int Batches => server?.Batches ?? batches;
    public string? LastPlan => server?.LastPlan ?? plan;
    public bool RejectModelList { set { if (server != null) server.RejectModelList = value; else reject = value; } }
    public void Reset() { server?.Reset(); asked = batches = 0; }

    public AiCheckServer(string ffmpeg) {
        try {
            server = new SubtitleMakeCheck.Server(ffmpeg) { PlanReply = "{}" };
            Url = server.Url;
        } catch (HttpListenerException e) when (e.ErrorCode == 6) {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Url = $"http://{listener.LocalEndpoint}/v1";
            _ = Task.Run(Serve);
        }
    }

    async Task Serve() {
        while (true) {
            TcpClient client;
            try { client = await listener!.AcceptTcpClientAsync(); }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
            using (client) try {
                using var stream = client.GetStream();
                using var header = new MemoryStream();
                int end = 0;
                while (end != 0x0d0a0d0a && header.Length < 16384) {
                    int b = stream.ReadByte();
                    if (b < 0) break;
                    header.WriteByte((byte)b);
                    end = (end << 8) | b;
                }
                if (end != 0x0d0a0d0a) continue;
                var lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n");
                var length = lines.FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                int size = length == null ? 0 : int.Parse(length[15..]);
                if (size < 0 || size > 16 * 1024 * 1024) continue;
                var body = new byte[size];
                await stream.ReadExactlyAsync(body);
                var path = lines[0].Split(' ')[1];
                var denied = reject && path.EndsWith("/models");
                var response = Encoding.UTF8.GetBytes(denied ? """{"error":{"message":"test-denied"}}""" : Answer(path, body));
                var status = denied ? "401 Unauthorized" : "200 OK";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {response.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(response);
            } catch (IOException) { }
            catch (Exception e) { Fail(e.ToString()); }
        }
    }

    string Answer(string path, byte[] body) {
        if (path.EndsWith("/models")) return """{"data":[{"id":"fake-model"},{"id":"chat-test"}]}""";
        if (path.EndsWith("/audio/transcriptions")) {
            asked++;
            return """{"language":"japanese","text":"日本語","segments":[{"start":0,"end":1,"text":"日本語"}]}""";
        }
        using var doc = JsonDocument.Parse(body);
        var messages = doc.RootElement.GetProperty("messages");
        var system = messages[0].GetProperty("content").GetString()!;
        var user = messages[messages.GetArrayLength()-1].GetProperty("content").GetString()!;
        string answer;
        if (system.Contains("AlbumPlayer task planner")) { plan = user; answer = "{}"; }
        else if (system.StartsWith("Summarize the video dialogue")) answer = user == "안녕하세요" ? "인사" : "";
        else if (system.StartsWith("Subtitle continuity notes.")) answer = """{"notes":"존댓말"}""";
        else if (system.StartsWith("Subtitle continuity review.")) {
            using var review = JsonDocument.Parse(user);
            int first = review.RootElement.GetProperty("first").GetInt32(), last = review.RootElement.GetProperty("last").GetInt32();
            answer = $$$"""{"first":{{{first}}},"last":{{{last}}},"edits":[]}""";
        }
        else if (system.Contains("style guide", StringComparison.OrdinalIgnoreCase)) answer = "존댓말";
        else {
            batches++;
            using var request = JsonDocument.Parse(user);
            answer = """{"lines":[""" + string.Join(",", request.RootElement.GetProperty("lines").EnumerateArray()
                .Select(l => $$$"""{"i":{{{l.GetProperty("i").GetInt32()}}},"t":"한국어 대사"}""")) + "]}";
        }
        return "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + JsonEncodedText.Encode(answer) + "\"}}]}";
    }

    public void Dispose() { server?.Dispose(); listener?.Stop(); }
}
