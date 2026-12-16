using System.Text.RegularExpressions;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using Avalonia.Controls;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow {
    readonly CancellationTokenSource lifetime = new();
    internal bool CanStart => start.IsEnabled;
    PhotoAiMode photoMode = PhotoAiMode.Upscale;
    void OpenSettings(string section) {
        switch (section) {
            case "speech": OptionsWindow.Open(this, "ai.stt", AppSettings.SttProvider.Key); break;
            case "translation": OptionsWindow.Open(this, "ai.subtitle", AppSettings.SubAiProvider.Key); break;
            default: OptionsWindow.Open(this, "ai.chat", AppSettings.AiProvider.Key); break;
        }
    }

    static string Target(string provider, string endpoint) {
        if (provider != AppSettings.AiCustom) return provider;
        return Uri.TryCreate(endpoint, UriKind.Absolute, out var u) && u.UserInfo == ""
            && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback) ? u.GetLeftPart(UriPartial.Authority) : "";
    }

    void LockChoices(bool locked) {
        picker.IsEnabled = searchBar.IsEnabled = fps.IsEnabled = speech.IsEnabled = translation.IsEnabled = editor.IsEnabled =
            nested.IsEnabled = !locked;
    }

    async Task<bool> ConfirmPlan(int count, SttConfig stt, AiConfig? ai) {
        var lines = new List<string>();
        if (speech.IsVisible) {
            var host = Target(stt.Provider, stt.Endpoint);
            if (host == "") { notice.Text = L.P("음성 인식 주소를 확인하세요.", "Check speech endpoint."); return false; }
            lines.Add(L.P("음성", "Audio") + $" → {host} · {stt.EffectiveModel}");
        }
        if (ai != null) {
            var host = Target(ai.Provider, ai.Endpoint);
            if (host == "") { notice.Text = L.P("번역 주소를 확인하세요.", "Check translation endpoint."); return false; }
            lines.Add(L.P("자막", "Subtitles") + $" → {host} · {ai.EffectiveModel}");
        }
        string scope = nested.IsVisible && nested.IsChecked == true ? L.P("하위 폴더 포함", "Including subfolders") : L.P("선택한 범위", "Selected scope");
        lines.Add(price.Text ?? "");
        return count > 0 && await AskWindow.Ask(Host, AiConnectTexts.Work,
            $"{DescriptionForChat} · {scope} ({count})", string.Join("\n", lines), L.P("확인하고 시작", "Confirm and start"));
    }
    internal static bool Sensitive(string value) => Regex.IsMatch(value,
        @"[\\/@]|[a-z]:|(?:sk-|AIza|ghp_|shpat_|Bearer\s|api[_ -]?key\s*[:=]|비밀번호|키\s*[:=])|[a-z0-9_-]{28,}|\.(?:srt|ass|vtt|mp4|mkv|avi|mov|jpg|jpeg|png)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
