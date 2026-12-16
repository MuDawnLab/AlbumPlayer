using System.Globalization;
using System.IO;
using System.Text;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;
using Avalonia.Controls;
using Avalonia.Layout;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow {
    readonly StackPanel preparation = new() { Spacing = 4 };
    readonly TextBlock requirements = Words();
    readonly Expander fileReview = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ListBox fileRows = new() { MaxHeight = 156 };
    readonly Dictionary<string, int?> channels = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, BatchVideo> byPath = new(StringComparer.OrdinalIgnoreCase);
    Task deviceCheck = Task.CompletedTask;
    Button mediaSettings = null!, chatSettings = null!;
    static readonly Lazy<bool?> Vulkan = new(ComputeDevice.Vulkan);
    int deviceVersion;
    bool? installed, lama, anime, gpu;
    internal string Preparation => requirements.Text ?? "";
    internal Task Measurements { get; private set; } = Task.CompletedTask;
    internal Task PrepareForChat() => Selected == BatchTask.Enlarge ? deviceCheck :
        Selected == BatchTask.Voice || speech.IsVisible ? Measurements : Task.CompletedTask;
    internal Expander FileReview => fileReview;

    static (double?, int?) ProbeVideo(string probe, string path, CancellationToken token) {
        try {
            var result = Ffmpeg.Run(probe, "-v error -protocol_whitelist file -select_streams a:0 -show_entries stream=channels:format=duration -of default=nw=1 "
                + Ffmpeg.Quote(path), 30000, token, quiet: true);
            if (result.ExitCode != 0) return (null, null);
            double? seconds = null;
            int? sound = 0;
            foreach (var line in Encoding.UTF8.GetString(result.Output).Split('\n', StringSplitOptions.TrimEntries)) {
                if (line.StartsWith("channels=")) sound = int.TryParse(line[9..], out int n) && n > 0 ? n : null;
                if (line.StartsWith("duration=") && double.TryParse(line[9..], NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var duration) && double.IsFinite(duration) && duration > 0) seconds = duration;
            }
            return (seconds, sound);
        } catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            return (null, null);
        }
    }

    void PreparePanel() {
        fileReview.Content = fileRows;
        fileReview.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty && fileReview.IsExpanded) ShowPreparation(); };
        mediaSettings = Press(P("모델 받기 · 편집 설정", "Models and editing"), () => OptionsWindow.Open(Host, "ai.media", AppSettings.ImgEditProvider.Key));
        chatSettings = Press(P("기본 AI 연결", "General AI"), () => OpenSettings("chat"));
        preparation.Children.Add(requirements);
        preparation.Children.Add(mediaSettings);
        preparation.Children.Add(chatSettings);
    }

    void CheckDevice() {
        if (deviceCheck.IsCompleted && Selected is BatchTask.Edit or BatchTask.Enlarge or BatchTask.VideoScale)
            deviceCheck = ReadDevice();
    }
    async Task ReadDevice() {
        int version = ++deviceVersion;
        var paths = catalog.Paths;
        var result = await Task.Run(() => {
            var scale = LocalAiModels.GetStatus(paths, LocalModelKind.RealEsrgan).Installed;
            var erase = LocalAiModels.GetStatus(paths, LocalModelKind.LaMa).Installed;
            var animation = Path.Combine(paths.RealEsrganDir, "models", "realesr-animevideov3");
            return (scale, erase, scale && File.Exists(animation + ".param") && File.Exists(animation + ".bin"), Vulkan.Value);
        });
        if (version != deviceVersion || lifetime.IsCancellationRequested) return;
        (installed, lama, anime, gpu) = result;
        Update();
    }

    static string Installed(bool? state) => state == true ? P("설치됨", "installed") :
        state == false ? P("다운로드 필요", "download required") : P("확인 중", "checking");

    string DeviceText(string? path) {
        bool video = path != null && FileKinds.IsVideo(path);
        var text = new List<string>();
        if (Selected != BatchTask.Edit || !video) {
            text.Add($"Real-ESRGAN x4plus {Installed(installed)}");
            if (Selected != BatchTask.Enlarge) text.Add(P("애니메이션용", "Anime") + " " + Installed(anime));
            text.Add(gpu == true ? P("Vulkan 장치 감지", "Vulkan device found")
                : gpu == false ? P("Vulkan 장치 없음 · 이 PC에서 확대 불가", "No Vulkan device · local upscaling unavailable")
                : P("Vulkan 지원 미확인", "Vulkan support unknown"));
        }
        if (Selected == BatchTask.Edit) {
            text.Add($"LaMa {Installed(lama)}");
            if (video) text.Add(P("앞뒤 장면이나 가장자리 색으로 채우면 모델이 필요 없습니다.", "Temporal and edge fills need no model."));
        }
        if (Selected != BatchTask.Enlarge) {
            var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, catalog.Paths);
            text.Add((video ? cfg.CanVideoErase : cfg.CanErase)
                ? PF("{0} 키 저장됨 · {1} · 권한과 요금 미확인", "{0} key saved · {1} · Access and cost unknown", cfg.ProviderDisplayName,
                    !video && !cfg.CanUpscale ? P("사진 지우기만", "photo removal only") : P("확대·지우기", "enlarge and erase"))
                : P("외부 편집은 별도 연결이 필요합니다.", "External editing needs a separate connection."));
        }
        return string.Join(" · ", text);
    }

    internal string FileStatus(string path) => Exclusion(path) ?? P("대상", "Eligible");
    string? Exclusion(string path) {
        if (Batch == null) return "";
        string done = P("결과 있음", "Result exists");
        bool video = FileKinds.IsVideo(path);
        if (Selected == BatchTask.Edit) return video ? P("영상 지우기 · 편집창", "Video eraser · editor") : P("확대·지우기 · 편집창", "Enlarge or erase · editor");
        if (Selected is BatchTask.Restore or BatchTask.Enlarge) {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) return P("JPG·PNG만 가능", "JPEG/PNG required");
            if (path.EndsWith(".restored.png", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".enlarged.png", StringComparison.OrdinalIgnoreCase)) return P("이미 만든 사진", "Output photo");
            var target = new MediaWork(path, Selected == BatchTask.Restore ? AiOperation.Restore : AiOperation.Enlarge).Target;
            return Batch.Neighbors.Contains(target) ? done : null;
        }
        if (!video) return P("영상만 가능", "Video required");
        if (Selected == BatchTask.VideoScale) return P("영상 확대 · 편집창", "Upscale video · editor");
        if (Selected is BatchTask.Smooth or BatchTask.Voice) {
            if (path.EndsWith(".smooth.mp4", StringComparison.OrdinalIgnoreCase)) return done;
            var work = new MediaWork(path, Selected == BatchTask.Smooth ? AiOperation.Smooth : AiOperation.Voice);
            if (Batch.Neighbors.Contains(work.Target)) return done;
            if (Selected == BatchTask.Smooth) return null;
            if (!channels.TryGetValue(path, out int? sound)) return P("소리 확인 중", "Checking audio");
            return sound switch {
                null => P("소리 확인 불가", "Unknown audio"),
                0 => P("소리 없음", "No audio"),
                2 => null,
                _ => PF("첫 소리가 {0}채널 · 스테레오 필요", "First track has {0} channels · stereo required", sound)
            };
        }
        if (!byPath.TryGetValue(path, out var v)) return P("파일 이름 중복 또는 읽기 실패", "Ambiguous name or unreadable");
        if (Selected == BatchTask.Summary) return (v.TargetFile ?? v.Original) == null ? P("완성된 자막 필요", "Complete subtitles required") :
            Batch.Neighbors.Contains(new MediaWork(path, AiOperation.Summary).Target) ? done : null;
        if (v.Unreadable) return P("자막 읽기 실패", "Unreadable subtitles");
        if (v.TargetFound) return English ? P("영어 자막 있음", "English subtitles exist") : P("한국어 자막 있음", "Korean subtitles exist");
        if (Selected == BatchTask.Translate && v.Original == null) return P("원문 자막 필요", "Original subtitles required");
        if (Selected == BatchTask.Recognise && v.Original != null) return P("원문 자막 있음", "Original subtitles exist");
        if (v.Original == null && channels.GetValueOrDefault(path) == 0) return P("소리 없음", "No audio");
        return !Eligible(v) ? P("진행 중", "In progress") : v.Original != null ? P("자막만 전송", "Subtitles only") :
            Selected == BatchTask.Recognise ? P("음성만 전송", "Audio only") : P("음성과 자막 전송", "Audio and subtitles");
    }

    void ShowPreparation() {
        preparation.IsVisible = fileReview.IsVisible = Batch != null;
        if (Batch == null) return;
        var files = Batch.Files;
        int photos = files.Count(p => !FileKinds.IsVideo(p));
        bool one = Selected is BatchTask.Edit or BatchTask.VideoScale;
        string? selected = editor.SelectedIndex >= 0 && editor.SelectedIndex < files.Length ? files[editor.SelectedIndex] : null;
        int count = one ? (selected == null ? 0 : 1) : Selected <= BatchTask.Translate ? ReadyCount : files.Count(p => Exclusion(p) == null);
        string kinds = string.Join(" · ", files.Select(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant()).Distinct().Take(5));
        fileReview.IsVisible = files.Length > 1;
        fileReview.Header = PF("파일별 확인 · 사진 {0}장, 영상 {1}개", "Review files · {0} photos, {1} videos", photos, files.Length - photos);
        if (fileReview.IsExpanded)
            fileRows.ItemsSource = files.Select(path => $"{Path.GetFileName(path)}   ·   {FileStatus(path)}").ToArray();
        mediaSettings.IsVisible = Selected is BatchTask.Edit or BatchTask.VideoScale or BatchTask.Enlarge;
        chatSettings.IsVisible = Selected == BatchTask.Summary;
        string detail = one ? P("한 파일씩 편집", "Edit one file") : PF("대상 {0}/{1}", "Eligible {0}/{1}", count, files.Length);
        if (files.Length == 1) detail = FileStatus(files[0]);
        var info = new List<string> { string.Join(" · ", new[] { kinds, detail }.Where(s => s.Length > 0)) };
        if (mediaSettings.IsVisible) {
            if (deviceVersion == 0) CheckDevice();
            info.Add(DeviceText(selected));
            if (Selected == BatchTask.Enlarge && (installed != true || gpu == false)) start.IsEnabled = false;
        }
        if (Selected == BatchTask.Summary) {
            var cfg = AiClient.CurrentConfig(AppState.Settings, catalog.Paths);
            var host = Target(cfg.Provider, cfg.Endpoint);
            info.Add(cfg.IsReady && host.Length > 0
                ? PF("기본 AI · {0} {1} · {2}", "General AI · {0} {1} · {2}", host, cfg.EffectiveModel, Connection.Describe(cfg))
                : P("요약에는 기본 AI 연결이 필요합니다.", "Connect the general AI for summaries."));
            if (!cfg.IsReady || host.Length == 0) start.IsEnabled = false;
        }
        if (count == 0) start.IsEnabled = false;
        if ((Selected == BatchTask.Restore || Selected == BatchTask.Voice || Selected == BatchTask.Smooth ||
             Selected == BatchTask.VideoScale || speech.IsVisible || Selected == BatchTask.Edit && selected != null && FileKinds.IsVideo(selected)) &&
            (catalog.FfmpegPath == null || catalog.FfprobePath == null)) {
            info.Add(P("영상 도구가 없습니다. 앱 설치를 확인하세요.", "Media tools missing. Check app installation."));
            start.IsEnabled = false;
        }
        if (speech.IsVisible && !speech.Configured || translation.IsVisible && !translation.Configured) start.IsEnabled = false;
        requirements.Text = string.Join("\n", info);
    }
}
