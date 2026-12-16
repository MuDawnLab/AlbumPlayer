using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;
using Avalonia.Controls;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static class AiPrepareCheck {
    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        using var server = new AiCheckServer(room.Ffmpeg);
        var open = new List<Window>();
        T Show<T>(T screen) where T : Window {
            open.Add(screen);
            Place(screen, 480, 590);
            screen.Show();
            return screen;
        }
        async Task<AiWorkWindow> Open(string[] paths, BatchTask kind) {
            var draft = new AiWorkWindow(room.Catalog, paths, false, initial: kind);
            var work = Show(draft);
            await work.Ready;
            await work.Measurements;
            await Settle(work);
            return work;
        }
        try {
            var still = Path.Combine(room.Media, "산책.jpg");
            var clip = Path.Combine(room.Media, "바다 여행.mp4");
            var tone = Path.Combine(room.Media, "두 채널.mp4");
            var mono = Path.Combine(room.Media, "한 채널.mp4");
            var subtitle = Path.ChangeExtension(clip, ".srt");
            await Task.Run(() => {
                File.Copy(Environment.GetEnvironmentVariable("ALBUM_AI_PHOTO") ?? TestMedia.Photo("demo.jpg", 480, 360, 1), still);
                var source = Environment.GetEnvironmentVariable("ALBUM_AI_SAMPLE") ?? TestMedia.Videos()[0];
                var silent = Ffmpeg.Run(room.Ffmpeg, $"-v error -i {Ffmpeg.Quote(source)} -an -map 0:v:0 -c:v copy {Ffmpeg.Quote(clip)}");
                Check(silent.ExitCode == 0, "video without sound");
                foreach (var (path, n) in new[] { (tone, 2), (mono, 1) }) {
                    var result = Ffmpeg.Run(room.Ffmpeg, $"-v error -f lavfi -i color=black:s=160x90:d=2 -f lavfi -i sine=duration=2 -c:v mpeg4 -ac {n} -c:a aac {Ffmpeg.Quote(path)}");
                    Check(result.ExitCode == 0, $"audio fixture {n}");
                }
            });
            foreach (var (input, kind) in new[] {
                ("산책 사진 2배 확대", BatchTask.Enlarge),
                ("산책 사진 색 보정", BatchTask.Restore), ("산책 영상 보간", BatchTask.Smooth)
            }) {
                var plan = AiRequest.Parse(input);
                Check(plan.Work == kind && plan.Title == "산책", $"task {input} → {plan.Title}, {plan.Work}");
            }
            var local = await Open([still], BatchTask.Restore);
            Check(local.CanStart && !AiClient.IsReady(AppState.Settings, room.Paths), "local color correction without chat key");
            local.SelectMedia(BatchTask.Enlarge);
            Check(await MadeUp.Until(() => local.Preparation.Contains("다운로드 필요"), 10000) && !local.CanStart, "missing model not queued");
            await Settle(local);
            await Snap(local, "ai-ready-model");
            await Task.Run(() => {
                var paths = room.Paths;
                var models = Directory.CreateDirectory(Path.Combine(paths.RealEsrganDir, "models")).FullName;
                File.WriteAllBytes(LocalAiModels.RealEsrganExePath(paths), [0]);
                File.WriteAllBytes(Path.Combine(models, "realesrgan-x4plus.bin"), [0]);
                File.WriteAllBytes(Path.Combine(models, "realesrgan-x4plus.param"), [0]);
            });
            local.Close();
            var installed = await Open([still], BatchTask.Enlarge);
            Check(await MadeUp.Until(() => installed.Preparation.Contains("설치됨"), 10000), "installed files detected without inference");
            await Snap(installed, "ai-ready-installed");
            installed.Close();
            var mixed = await Open([clip, still, mono, tone], BatchTask.Voice);
            mixed.FileReview.IsExpanded = true;
            Check(mixed.CanStart && mixed.FileStatus(clip).Contains("소리 없음") && mixed.FileStatus(still).Contains("영상만") &&
                mixed.FileStatus(mono).Contains("1채널") && mixed.FileStatus(tone) == "대상", "stereo eligibility per file");
            await Settle(mixed);
            await Snap(mixed, "ai-ready-sound");
            await mixed.Start();
            Check(await MadeUp.Until(() => File.Exists(tone + ".dialogue.flac"), 20000) &&
                !File.Exists(mono + ".dialogue.flac") && !File.Exists(clip + ".dialogue.flac"), "only stereo audio queued and saved");
            mixed.SelectMedia(BatchTask.Recognise);
            Check(mixed.ReadyCount == 2 && mixed.FileStatus(clip).Contains("소리 없음"), "silent source skipped before speech recognition");
            mixed.Close();
            await Task.Run(() => File.WriteAllText(subtitle, "1\n00:00:00,100 --> 00:00:01,200\nHello\n"));
            AppState.Change(AppSettings.AiProvider, AppSettings.AiCustom);
            AppState.Change(AppSettings.AiModel, "chat-test");
            AppState.Change(AppSettings.AiEndpoint, server.Url);
            AppState.Change(AppSettings.SubAiEndpoint, "http://localhost:1/v1");
            AppState.Change(AppSettings.SubAiProvider, AppSettings.SubAiNone);
            AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
            AppState.Change(AppSettings.SttEndpoint, server.Url);
            var work = await Open([tone, clip], BatchTask.Both);
            Check(work.Translation.Endpoint == server.Url && work.Translation.Model == "chat-test" && work.Translation.Status.Contains("주소만"), "inherits general AI rather than stale custom endpoint");
            await work.Translation.Verify();
            Check(work.Translation.Status.Contains("모델 조회 확인"), "keyless model listing confirmed");
            server.RejectModelList = true;
            await work.Speech.Verify();
            Check(work.Speech.Status.Contains("거절") && !work.Speech.Status.Contains("test-denied"), "authorization error, no server response echoed");
            server.RejectModelList = false;
            Check(server.Asked == 0 && server.Batches == 0 && server.LastPlan == null, "no media for connection checks");
            Place(work, 960, 620);
            await Settle(work);
            await Snap(work, "ai-ready-auth");
            work.SelectMedia(BatchTask.Summary);
            Check(work.CanStart && work.Preparation.Contains("chat-test"), "summary uses the general model");
            work.SelectMedia(BatchTask.Translate);
            Check(work.ReadyCount == 1 && work.CanStart, "silent video with transcript can be translated");
            var stored = AiSecretStore.SaveKey(room.Paths.AiKeyFileFor(AppSettings.AiOpenAi), "mock-text");
            work.Speech.Apply(AppSettings.SttOpenAi, "");
            Check(!work.Speech.Configured, "text key not implicitly used for speech");
            work.Speech.Reuse();
            Check(stored && work.Speech.Configured && ImageEditApiClient.LoadKey(room.Paths, AppSettings.AiOpenAi) == "mock-text",
                stored ? "explicit OpenAI key reuse · " + work.Speech.Status : "could not protect the temporary test key");
            work.Translation.Apply(AppSettings.AiChatGpt, "");
            Check(!work.Translation.Configured && work.Translation.Status.Contains("로그인"), "subscription distinct from saved API key");
            work.Close();
        } finally {
            foreach (var item in open.AsEnumerable().Reverse()) if (item.IsVisible) item.Close();
            await NightCheck.Close(room);
        }
    }
}
