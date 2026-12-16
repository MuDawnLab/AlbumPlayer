using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;
using Avalonia.Threading;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow {
    IEnumerable<MediaWork> MediaFiles() {
        if (Batch == null) yield break;
        if (Selected == BatchTask.Summary) {
            foreach (var item in Batch.Videos)
                if ((item.TargetFile ?? item.Original) is { } subtitle)
                    yield return new(item.Path, AiOperation.Summary, subtitle, item.SubtitleHash);
            yield break;
        }
        foreach (var path in Batch.Files) {
            if (Selected is BatchTask.Restore or BatchTask.Enlarge) {
                if (Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" &&
                    !path.EndsWith(".restored.png", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".enlarged.png", StringComparison.OrdinalIgnoreCase))
                    yield return new(path, Selected == BatchTask.Restore ? AiOperation.Restore : AiOperation.Enlarge);
            } else if (FileKinds.IsVideo(path) && !path.EndsWith(".smooth.mp4", StringComparison.OrdinalIgnoreCase)
                && (Selected != BatchTask.Voice || channels.GetValueOrDefault(path) == 2))
                yield return new(path, Selected == BatchTask.Smooth ? AiOperation.Smooth : AiOperation.Voice);
        }
    }

    void UpdateMedia() {
        speech.IsVisible = translation.IsVisible = breakdown.IsVisible = false;
        bool scale = Selected == BatchTask.VideoScale;
        editor.IsVisible = scale;
        int count = scale ? Batch?.Files.Count(FileKinds.IsVideo) ?? 0 : MediaFiles().Count();
        if (scale && Batch != null && (editor.SelectedIndex < 0 || editor.SelectedIndex >= Batch.Files.Length || !FileKinds.IsVideo(Batch.Files[editor.SelectedIndex])))
            editor.SelectedIndex = Array.FindIndex(Batch.Files, FileKinds.IsVideo);
        start.IsEnabled = !submitting && count > 0;
        start.Content = scale ? L.P("영상 확대 창 열기", "Open video upscaler") :
            Selected == BatchTask.Summary ? L.P("보낼 자막 확인", "Review subtitles") : L.P("내 PC에서 시작", "Start on this PC");
        summary.Text = Selected switch {
            BatchTask.Restore => L.P("JPG·PNG의 색과 명암을 자동으로 보정합니다. 흠집을 지우려면 사진·영상 AI 편집에서 LaMa를 선택하세요. (.restored.png)", "Adjust faded JPEG/PNG colors and contrast. Use LaMa in the editor for scratches. (.restored.png)"),
            BatchTask.Enlarge => L.P("JPG·PNG를 Real-ESRGAN x4plus로 처리한 뒤 가로와 세로를 원본의 2배로 저장합니다. Vulkan을 지원하는 그래픽 카드가 필요합니다. (.enlarged.png)", "Real-ESRGAN x4plus resampled to 2× for JPEG/PNG. Requires Vulkan. (.enlarged.png)"),
            BatchTask.Smooth => L.P("움직임을 계산해 중간 장면을 만듭니다. 빠르게 움직이면 잔상이 생길 수 있습니다. (.smooth.mp4)\n결과 영상의 초당 프레임 수 (1–240)", "Motion interpolation can leave artifacts in fast scenes. (.smooth.mp4)\nOutput frames per second (1–240)"),
            BatchTask.Voice => L.P("스테레오 영상에서 중앙의 대화 소리를 추출합니다. 음악이나 효과음이 남을 수 있습니다. (.dialogue.flac)", "Extracts center dialogue from stereo video. Music or effects may remain. (.dialogue.flac)"),
            BatchTask.VideoScale => L.P("영상 하나를 고르세요. 확대 창에서 구간, 모델과 비용을 확인합니다.", "Select one video. Review range, model and cost in the upscaler."),
            _ => L.P("완성된 자막이 있는 영상만 요약합니다. 한국어 자막이 있으면 먼저 씁니다. 영상과 음성은 보내지 않습니다. (.summary.txt)", "Summarizes complete subtitles, preferring Korean. No video or audio sent. (.summary.txt)")
        };
        price.IsVisible = true;
        price.Text = scale ? "" : (Selected == BatchTask.Summary
            ? L.P("연결한 AI로 자막 내용을 보냅니다. 서비스 요금은 미확인입니다.", "Sends subtitle text to your connected AI. Cost unknown.")
            : L.P("내 PC에서 처리합니다. 외부 전송이나 API 요금이 없습니다.", "Local processing. No uploads or API charges.")) +
            L.P(" 원본 옆에 저장하며 기존 결과는 건너뜁니다.", " Saved beside originals. Existing results skipped.");
    }

    async Task StartMedia() {
        var token = lifetime.Token;
        if (Selected == BatchTask.VideoScale) {
            if (editor.SelectedIndex < 0) return;
            string path = Batch!.Files[editor.SelectedIndex];
            if (!FileKinds.IsVideo(path)) { notice.Text = L.P("영상을 선택하세요.", "Select a video."); return; }
            var facts = await Task.Run(() => catalog.FfprobePath is { } probe ? Ffmpeg.Probe(probe, path, token) : null);
            token.ThrowIfCancellationRequested();
            if (facts is not { DurationMs: > 0 }) { notice.Text = L.P("영상 길이를 확인할 수 없습니다.", "Unknown duration."); return; }
            if (!await Task.Run(Batch.Sources[path].Current)) { notice.Text = Changed; return; }
            token.ThrowIfCancellationRequested();
            var part = viewer?.SubtitleVideo is { } shown && PathText.Same(shown, path) ? viewer.Status : null;
            var saved = retryVideo?.ScaleMethod == null ? null : retryVideo;
            var dialog = new VideoUpscaleWindow(catalog, path, facts.DurationMs, saved?.StartSec * 1000 ?? part?.PartStartMs,
                saved?.EndSec * 1000 ?? part?.PartEndMs, request => _ = catalog.UpscaleVideo(request));
            if (saved != null) dialog.Resume(saved);
            dialog.Show(this);
            return;
        }
        int rate = 60;
        if (Selected == BatchTask.Smooth && (!int.TryParse(fps.Text, out rate) || rate is < 1 or > 240)) {
            notice.Text = L.P("초당 프레임 수를 1–240 사이 정수로 입력하세요.", "Enter an integer from 1 to 240 fps."); return;
        }
        var files = MediaFiles().ToArray();
        var work = await Task.Run(() => files.Where(x => !File.Exists(x.Target)).ToArray(), token);
        token.ThrowIfCancellationRequested();
        if (work.Length == 0) { notice.Text = L.P("새로 저장할 결과가 없습니다.", "No new results needed."); return; }
        if (Selected == BatchTask.Enlarge && !await Task.Run(() =>
            LocalAiModels.GetStatus(catalog.Paths, LocalModelKind.RealEsrgan).Installed, token)) {
            notice.Text = L.P("Real-ESRGAN을 먼저 설치하세요.", "Install Real-ESRGAN first.");
            if (!token.IsCancellationRequested) OptionsWindow.Open(Host, "ai.media", AppSettings.ImgEditProvider.Key);
            return;
        }
        AiConfig? ai = null;
        if (Selected == BatchTask.Summary) {
            ai = AiClient.CurrentConfig(AppState.Settings, AppState.Paths);
            var host = Target(ai.Provider, ai.Endpoint);
            if (!ai.IsReady || host == "") { notice.Text = L.P("AI 연결을 확인하세요.", "Check your AI connection."); return; }
            if (!await AskWindow.Ask(this, AiConnectTexts.Work, L.PF("자막 {0}개 전송", "Send {0} subtitles", work.Length),
                $"{host} · {ai.EffectiveModel}\n{price.Text}\n" + string.Join("\n", work.Take(4).Select(x => Path.GetFileName(x.Subtitle))) +
                (work.Length > 4 ? " …" : ""), L.P("자막 보내고 요약하기", "Send and summarize"))) return;
        }
        if (!await Task.Run(() => Batch!.Current(work.Select(w => w.Source)), token)) { notice.Text = Changed; return; }
        if (!CheckSelection()) return;
        var queued = new List<string>();
        using var results = new AiHistory.ResultGroup(catalog.AiHistory);
        foreach (var item in work) {
            token.ThrowIfCancellationRequested();
            if (!item.Queue(catalog, DescriptionForChat, rate, ai, Batch!.Sources[item.Source], results)) continue;
            queued.Add(item.Source);
            if (queued.Count % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
        }
        MarkQueued(queued);
        notice.Text = L.PF("{0}개 등록 · 기존 결과 또는 중복 {1}개", "Queued {0} · existing or duplicate {1}", queued.Count, files.Length - queued.Count);
    }
}
