using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.App.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiHelp {
    // These examples share the task review calculation. Editing minutes is local to the guide.
    string minutes = "60";

    void PriceComparison(Topic topic) {
        var input = new TextBox { Name = "EstimateMinutes", Text = minutes, Width = 96, VerticalContentAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(input, P("영상 길이(분)", "Video duration in minutes"));
        var box = new StackPanel { Spacing = 6 };
        var label = Label(P("영상 길이로 요금 비교", "Compare by duration"), 16, true);
        var unit = Label(P("분 · 0보다 크게", "min · above 0"), 13);
        label.VerticalAlignment = unit.VerticalAlignment = VerticalAlignment.Center;
        box.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { label, input, unit } });
        var rows = new StackPanel { Spacing = 4 };
        box.Children.Add(rows);
        void Refresh() {
            rows.Children.Clear();
            minutes = input.Text?.Trim() ?? "";
            if (!decimal.TryParse(minutes, System.Globalization.NumberStyles.AllowDecimalPoint, Culture, out var length) || length <= 0) {
                rows.Children.Add(Label(P("영상 길이를 분 단위로 입력하세요. 예를 들어 1분 30초는 1.5입니다.", "Enter minutes. Use 1.5 for one minute and 30 seconds.")));
                return;
            }
            double seconds = (double)length * 60;
            void Quote(string name, double? amount, bool total = false, string? range = null) {
                string price = amount is null ? P("미확인", "Unknown") : amount < .0001 ? "< $0.0001" : FormattableString.Invariant($"${amount.Value:0.00##}");
                var value = Label(range ?? price, 14, true, true);
                value.Margin = new Thickness(10, 0, 0, 0);
                value.MaxWidth = 190;
                DockPanel.SetDock(value, Dock.Right);
                rows.Children.Add(new DockPanel { Children = { value, Label(name, 14, total) } });
            }
            double? Audio(string provider, string model) => AiEstimate.For(seconds, provider, model, null, "").Speech;
            AiEstimate Text(string model) => AiEstimate.For(seconds, null, "", AppSettings.AiDeepSeek, model) with { Review = AppState.Settings.Get(AppSettings.SubReview) };
            if (topic != Topic.Translate)
                Quote("Deepgram  ·  Nova-3", Audio(AppSettings.SttDeepgram, "nova-3"));
            if (topic == Topic.Speech) {
                Quote("Deepgram  ·  Whisper Large", Audio(AppSettings.SttDeepgram, "whisper-large"));
                Quote("Groq  ·  whisper-large-v3-turbo", Audio(AppSettings.SttGroq, "whisper-large-v3-turbo"));
                Quote("Groq  ·  whisper-large-v3", Audio(AppSettings.SttGroq, "whisper-large-v3"));
                Quote("OpenAI  ·  whisper-1", Audio(AppSettings.SttOpenAi, "whisper-1"));
            } else {
                Quote("DeepSeek  ·  deepseek-flash", null, range: Text("deepseek-flash").Range());
                if (topic == Topic.Translate) Quote("DeepSeek  ·  deepseek-v4-pro", null, range: Text("deepseek-v4-pro").Range());
                else Quote(P("음성과 번역 합계 예시", "Speech + translation example"),
                    null, true, Text("deepseek-flash").Range(Audio(AppSettings.SttDeepgram, "nova-3")));
                var basis = Label(Text("deepseek-flash").Basis(), 12);
                ToolTip.SetTip(rows, new TextBlock { Text = basis.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 });
                rows.Children.Add(basis);
            }
        }
        input.TextChanged += (_, _) => Refresh();
        Refresh();
        if (topic != Topic.Translate) box.Children.Add(Label(P("Nova-3는 한 언어로 된 녹음 파일 기준입니다.",
            "Nova-3 assumes a single-language recording."), 12));
        box.Children.Add(Label(P("앱에 등록된 단가로 계산한 예시입니다. 무료분은 빼지 않았습니다. 실제 요금은 회사별 요금표에서 확인하세요.",
            "Examples use the app’s rates in USD before credits. Check your provider’s rates for current charges."), 12));
        page.Children.Add(Card(box));
    }
}
