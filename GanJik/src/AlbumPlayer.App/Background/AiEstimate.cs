using AlbumPlayer.Core;
using AlbumPlayer.App.Shell;

namespace AlbumPlayer.App.Background;

// Pre-recorded audio, pay-as-you-go, before credits. Text volume is a scenario, never a usage measurement.
internal sealed record AiEstimate(double? Speech, double? Translation, bool Listen, bool Translate) {
    public static double? Hourly(string provider, string model) =>
        (provider, (string.IsNullOrWhiteSpace(model) ? AppSettings.DefaultSttModelFor(provider) : model.Trim()).ToLowerInvariant()) switch {
            ("deepgram", "nova-3") => 60 * .0043,
            ("deepgram", "whisper-large") => 60 * .0048,
            ("groq", "whisper-large-v3-turbo") => .04,
            ("groq", "whisper-large-v3") => .111,
            ("openai", "whisper-1") => 60 * .006,
            _ => null
        };

    public double? SpeechSeconds { get; init; }
    public int? Characters { get; init; }
    public bool Review { get; init; }
    public static AiEstimate For(double? seconds, string? speech, string model, string? translator, string textModel,
        double? speechSeconds = null, int? characters = null, int? allCharacters = null) {
        double? hours = seconds > 0 && double.IsFinite(seconds.Value) ? seconds / 3600 : null;
        string name = string.IsNullOrWhiteSpace(textModel) ? AppSettings.DefaultAiModelFor(translator ?? "")
            : AppSettings.CurrentAiModelName(translator ?? "", textModel);
        (double input, double output)? rates = (translator, name.ToLowerInvariant()) switch {
            ("deepseek", "deepseek-flash") => (.30, 1.20),
            ("deepseek", "deepseek-v4-pro") => (1.32, 3.96),
            _ => null
        };
        double? text = rates is { } r ? .03 * r.input + .02 * r.output : null;
        int batch = AppState.Settings.Get(AppSettings.SubChunkLines);
        double extra = 2.0 * AiAssistant.SubtitleContextLines / batch;
        var audio = speechSeconds is >= 0 && double.IsFinite(speechSeconds.Value) ? speechSeconds / 3600 : hours;
        double fraction = allCharacters is > 0 && characters is >= 0 ? Math.Min(1, (double)characters.Value / allCharacters.Value) : 1;
        return new(audio * Hourly(speech ?? "", model), hours * text * fraction, speech != null, translator != null) {
            SpeechSeconds = speech != null ? audio * 3600 : null,
            Characters = translator != null ? characters : null,
            Batch = batch,
            Context = hours * .03 * rates?.input * fraction * extra,
            FullReview = hours * (.05 * rates?.input * (1 + extra) + .02 * rates?.output)
        };
    }

    public int Batch { get; init; }
    public double? Context { get; init; }
    public double? FullReview { get; init; }
    public double? TextCost() => Translation + (Context ?? 0) + (Review ? FullReview : 0);
    public string Range(double? audio = 0) => TextCost() is { } cost && audio != null
        ? Usd(audio + cost / 2) + "–" + Usd(audio + cost) : Usd(null);

    static string Usd(double? value) => value is null ? L.P("미확인", "unknown")
        : value == 0 ? "$0" : value < .0001 ? "< $0.0001" : FormattableString.Invariant($"$ {value:0.00##}");
    public string Describe() => string.Join(" · ", new[] {
        Listen ? (SpeechSeconds is { } length ? L.PF("새로 들을 소리 {0:0.##}분 예상 ", "New audio {0:0.##} min est. ", length / 60) :
            L.P("음성 예상 ", "Speech est. ")) + Usd(Speech) : null,
        Translate ? (Characters is { } count ? L.PF("원문 {0:N0}자 · ", "{0:N0} characters · ", count) : "") +
            (Review ? L.P("번역·전체 교정 ", "Translation + review ") : L.P("번역 ", "Translation ")) + Range() : null,
        Translate && Listen ? L.P("합계 ", "Total ") + Range(Speech) : null
    }.OfType<string>());
    public string Basis() => string.Join(" ", new[] {
        Listen ? L.P("이미 들은 구간은 음성 요금에서 뺐습니다. Nova-3는 한 언어 기준입니다.", "Audio excludes recognized portions. Nova-3 assumes one language.") : null,
        Translate ? L.P("영상 1시간에 입력 3만·출력 2만 토큰을 가정합니다. 원문이 있으면 남은 글자 비율을 곱합니다.",
            "Assumes 30k input and 20k output tokens per hour, scaled to the remaining text when known.") : null,
        Review ? L.P("이어 만들 때도 전체 교정 1회(시간당 원문과 초벌 입력 5만·출력 2만 토큰)를 더합니다.",
            "Includes one full review even on resume (50k input for source and draft, 20k output per hour).") : null,
        Translate ? L.PF("번역과 교정은 문맥 입력을 각각 {0}줄당 앞뒤 {1}줄씩 더한 예시입니다. DeepSeek는 캐시 없이 한가한 때–붐비는 때 순입니다. 한국 시각 월–금 10:00–13:00, 15:00–19:00에 붐비며 중국 공휴일은 제외합니다.",
            "Both passes assume {1} context lines on each side per {0} lines. DeepSeek ranges are uncached off-peak to peak. Peak hours are Mon–Fri 10:00–13:00 and 15:00–19:00 KST except Chinese holidays.", Batch, AiAssistant.SubtitleContextLines) : null,
        L.P("실제 비용은 무료분과 대사량, 재시도에 따라 달라집니다.", "Credits, dialogue and retries affect charges.")
    }.OfType<string>());
}
