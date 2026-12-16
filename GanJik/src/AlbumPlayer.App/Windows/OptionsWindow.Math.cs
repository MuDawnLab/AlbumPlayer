using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// 210-: every mathematical formula actually used in Album Player, verified against the source code, grouped by topic
// with plain explanations, live current values, direct numeric tuning, and buttons to jump to the original settings.
public sealed partial class OptionsWindow {
    sealed class FormulaSpec {
        public required string Title;
        public required string[] About;
        public required string[] Formulas;
        public Func<string[]>? LiveFormulas;
        public required string[] Vars;
        public Func<string>? Current;
        public SettingDef[] Tune = [];
        public (string Label, string SectionId, string? SettingId)[] Links = [];
        public Func<Page, Control>? Extra;
        public string[] SearchTags = [];
    }

    readonly List<(string Id, Section Group, FormulaSpec Spec)> formulas = [];

    void AddMath(Section mathGroup) {
        formulas.Clear();
        var color = mathGroup.Child("math.color", T("밝기·색 보정", "Brightness & color"));
        var video = mathGroup.Child("math.video", T("4K·재생 렉 조절", "4K & playback lag"));
        var drive = mathGroup.Child("math.drive", T("미리 읽기·메모리·하드 식히기", "Read-ahead, memory & cooling"));
        var search = mathGroup.Child("math.search", T("비슷한 사진·얼굴 찾기", "Similar photos & faces"));
        var auto = mathGroup.Child("math.auto", T("자동 썸네일 고르기·자르기", "Choosing & cutting automatic thumbnails"));
        var cutting = mathGroup.Child("math.cut", T("빠르고 정확한 자르기·새 동영상 소리", "Quick exact cuts & new video sound"));

        // Intro note on the first sub-item
        color.Add(new Card {
            Title = T("앱 안의 계산식을 한곳에 모아 뒀어요", "All formulas used in the app, in one place"),
            Lines = [
                T("각 기능에 붙어 있는 설명과 설정은 원래 자리에 그대로 두고, 앱 코드에서 실제로 쓰는 계산식만 따로 모아 정리했어요.",
                  "Each setting stays in its own chapter as before; this section gathers every formula the app actually computes."),
                T("숫자는 [수치 조정]에서 바꾸고 기본값으로 되돌릴 수 있어요. 밝기는 밝기 식을 펼치고, 칸 수는 아래 연결된 설정에서 바꿔요.",
                  "Use [Tune numbers] to edit or reset values. For brightness, open the brightness formula. For cell counts, follow the settings links."),
            ],
        });

        // ----- 1. Brightness & color -----
        AddFormula(color, new FormulaSpec {
            Title = T("밝기 5종 곡선과 색 유지 식", "Five brightness curves & hue-preserving rule"),
            About = [
                T("W·E 키와 보정 패널에서 밝기를 바꿀 때 쓰는 다섯 가지 곡선이에요. 입력 x와 출력 y는 0(검정)~1(흰색), k = 밝기 값 ÷ 100 (−1~+1)이에요.",
                  "The five curves used when changing brightness with W/E or the adjust panel. Input x and output y are in 0 (black) to 1 (white), with k = brightness ÷ 100 (−1 to +1)."),
                T("곡선을 빨강·초록·파랑 중 가장 큰 값(hi)과 가장 작은 값(lo)에만 적용하고 중간 색은 그 사이 비율을 유지해, 밝게 해도 색이 누렇게 틀어지지 않아요.",
                  "The curve is applied to the largest (hi) and smallest (lo) of R, G, B while the middle channel keeps its relative position, so brightening does not shift colors toward yellow."),
            ],
            Formulas = [
                T("환하게 (밝게):  y = v·k + (1 − v·k)(1 − (1 − x)^(a^k))   [기본 a = 3, v = 0.04]",
                  "Bright (brighter):  y = v·k + (1 − v·k)(1 − (1 − x)^(a^k))   [default a = 3, v = 0.04]"),
                T("환하게 (어둡게):  y = x − d·|k|·x(1 − x)   [기본 d = 1]",
                  "Bright (darker):  y = x − d·|k|·x(1 − x)   [default d = 1]"),
                T("어두운 곳은 그대로 (CIE L*):  L′ = L + s·k·L(100 − L) ÷ 100   [기본 s = 1]  /  끝도 함께: L′ = L + e·k   [기본 e = 10]",
                  "Keep shadows (CIE L*):  L′ = L + s·k·L(100 − L) ÷ 100   [default s = 1]  /  with ends: L′ = L + e·k   [default e = 10]"),
                T("어두운 곳 자세히 보기 (밝게):  f(x) = ((x + t) ÷ (1 + t))^p,  p = g^(−k),  y = (f(x) − f(0)) ÷ (1 − f(0))   [기본 g = 3.5, t = 0.01]",
                  "See in the dark (brighter):  f(x) = ((x + t) ÷ (1 + t))^p,  p = g^(−k),  y = (f(x) − f(0)) ÷ (1 − f(0))   [default g = 3.5, t = 0.01]"),
                T("어두운 곳 자세히 보기 (어둡게):  y = x^(2^|k|)",
                  "See in the dark (darker):  y = x^(2^|k|)"),
                T("날림 없이 (Schlick bias):  y = x ÷ (1 + q(1 − x)),  q = 1/m − 2,  m = 0.5 + (A − 0.5)·k   [기본 A = 0.85]",
                  "Keep highlights (Schlick bias):  y = x ÷ (1 + q(1 − x)),  q = 1/m − 2,  m = 0.5 + (A − 0.5)·k   [default A = 0.85]"),
                T("뽀얗게:  (+) y = c·k + (1 − c·k)x,   (−) y = (1 − c·|k|)x   [기본 c = 0.5]",
                  "Milky:  (+) y = c·k + (1 − c·k)x,   (−) y = (1 − c·|k|)x   [default c = 0.5]"),
                T("색 유지:  c′ = f(lo) + (f(hi) − f(lo)) · (c − lo) ÷ (hi − lo)",
                  "Hue preservation:  c′ = f(lo) + (f(hi) − f(lo)) · (c − lo) ÷ (hi − lo)"),
            ],
            Vars = [
                T("CIE L* 변환: sRGB를 선형 밝기 Y로 바꾼 뒤 Y > 216/24389이면 L* = 116·∛Y − 16, 아니면 (24389/27)·Y로 계산하고 다시 sRGB로 되돌려요.",
                  "CIE L*: converts sRGB to linear Y, then L* = 116·∛Y − 16 for Y > 216/24389 else (24389/27)·Y, then converts back to sRGB."),
            ],
            Current = () => {
                var n = RuleNumbersNow.Current ?? LightNumbers.First;
                return L.PF("지금 숫자: a={0}, v={1}, d={2}, g={3}, t={4}, A={5}, s={6}, e={7}, c={8}",
                    "Current numbers: a={0}, v={1}, d={2}, g={3}, t={4}, A={5}, s={6}, e={7}, c={8}",
                    Plain(n.Base), Plain(n.Veil), Plain(n.Down), Plain(n.Dark), Plain(n.Toe), Plain(n.Mid), Plain(n.Strength), Plain(n.Step), Plain(n.SheetCap));
            },
            Extra = _ => {
                var formula = new LightFormula(inViewer: false) { IsVisible = false, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left };
                var open = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) }.Label(LightTexts.Open);
                TextBlock.SetTextWrapping(open, TextWrapping.Wrap);
                open.Click += (_, _) => open.Classes.Set("chosen", formula.IsVisible = !formula.IsVisible);
                return new StackPanel { Children = { open, formula } };
            },
            Links = [(T("원래 설정으로 이동 (밝기·보정)", "Go to original setting (Brightness)"), "large.color", AppSettings.BrightnessStep.Key)],
            SearchTags = ["계산식", "수학", "공식", "밝기", "환하게", "어두운 곳", "날림 없이", "뽀얗게", "Schlick", "CIE L*", "math", "formula", "brightness"],
        });

        AddFormula(color, new FormulaSpec {
            Title = T("밝은 곳 · 어두운 곳 보정 (하이라이트 · 그림자)", "Bright areas & dark areas (Highlights & Shadows)"),
            About = [
                T("밝기 곡선 뒤에 적용하는 3차 다항식이에요. 어두운 곳(그림자)은 밝기 1/3 지점에서, 밝은 곳(하이라이트)은 2/3 지점에서 가장 크게 움직이고, 0(검정)과 1(흰색)은 그대로 둬요.",
                  "Cubic polynomials applied after the brightness curve. Dark areas move most at 1/3 brightness and bright areas at 2/3, while 0 (black) and 1 (white) stay fixed."),
            ],
            Formulas = [
                T("어두운 곳:  f₁ = f + a · f · (1 − f)²", "Dark areas:  f₁ = f + a · f · (1 − f)²"),
                T("밝은 곳:    f₂ = f₁ + c · f₁² · (1 − f₁)", "Bright areas:  f₂ = f₁ + c · f₁² · (1 − f₁)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("어두운 곳:  f₁ = f + a · f · (1 − f)²   [올리기 ×{0}/100, 내리기 ×{1}/100]",
                         "Dark areas:  f₁ = f + a · f · (1 − f)²   [lift ×{0}/100, deepen ×{1}/100]",
                         Plain(m.ShadowsPos), Plain(m.ShadowsNeg)),
                    L.PF("밝은 곳:    f₂ = f₁ + c · f₁² · (1 − f₁)   [내리기 ×{0}/100, 올리기 ×{1}/100]",
                         "Bright areas:  f₂ = f₁ + c · f₁² · (1 − f₁)   [recover ×{0}/100, lift ×{1}/100]",
                         Plain(m.HighlightsNeg), Plain(m.HighlightsPos)),
                ];
            },
            Vars = [
                T("기본값은 어두운 곳 올리기 2(÷50)·내리기 1(÷100), 밝은 곳 내리기 2(÷50)·올리기 1(÷100)이에요. 어두운 곳의 계수는 −1–3, 밝은 곳은 −3–1로 제한해 밝기 순서가 뒤집히지 않아요.",
                  "Defaults are shadows lift 2 (÷50) / deepen 1 (÷100), highlights recover 2 (÷50) / lift 1 (÷100). Shadows are limited to −1 through 3 and highlights to −3 through 1 to prevent tone reversal."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 어두운 곳 올리기 {0} · 내리기 {1} · 밝은 곳 내리기 {2} · 올리기 {3}",
                    "Current: shadows lift {0} · deepen {1} · highlights recover {2} · lift {3}",
                    Plain(m.ShadowsPos), Plain(m.ShadowsNeg), Plain(m.HighlightsNeg), Plain(m.HighlightsPos));
            },
            Tune = [AppSettings.MathShadowsPos, AppSettings.MathShadowsNeg, AppSettings.MathHighlightsNeg, AppSettings.MathHighlightsPos],
            Links = [(T("원래 설명으로 이동 (색·밝기 보정)", "Go to guide (Color & brightness)"), "editor.color", null)],
            SearchTags = ["계산식", "수학", "공식", "밝은 곳", "어두운 곳", "하이라이트", "그림자", "math", "formula", "highlights", "shadows"],
        });

        AddFormula(color, new FormulaSpec {
            Title = T("생동감 · 대비 · 채도 · 선명하게", "Vibrance, contrast, saturation & sharpness"),
            About = [
                T("생동감은 BT.601 색 평면(Cb, Cr)에서 이미 진한 색과 살색은 덜 키우고 옅은 색을 더 선명하게 해요. 대비·채도·선명하게는 슬라이더 값을 배수로 바꿔 적용해요.",
                  "Vibrance works on the BT.601 chroma plane (Cb, Cr), boosting pale colors more than deep ones and holding back skin tones. Contrast, saturation and sharpness scale linearly."),
            ],
            Formulas = [
                T("색 진하기:  chroma = √(u² + v²),   pale = 1 − min(chroma ÷ 96, 1)",
                  "Chroma:  chroma = √(u² + v²),   pale = 1 − min(chroma ÷ 96, 1)"),
                T("살색 정도:  skin = clamp(((0.722·v − 0.692·u) ÷ max(chroma, 1) − 0.8) × 5, 0, 1)",
                  "Skin factor:  skin = clamp(((0.722·v − 0.692·u) ÷ max(chroma, 1) − 0.8) × 5, 0, 1)"),
                T("생동감 배수:  k = 1 + a · pale² · (1 − s · skin²),   (u′, v′) = (u·k, v·k)",
                  "Vibrance multiplier:  k = 1 + a · pale² · (1 − s · skin²),   (u′, v′) = (u·k, v·k)"),
                T("대비 = 1 + 값 × 0.008 (0.2~1.8)  ·  채도 = 1 + 값 × 0.01 (0~2.0)  ·  선명하게 = 값 × 0.02 (0~2.0)",
                  "Contrast = 1 + val × 0.008 (0.2–1.8)  ·  Saturation = 1 + val × 0.01 (0–2.0)  ·  Sharpness = val × 0.02 (0–2.0)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("색 진하기:  chroma = √(u² + v²),   pale = 1 − min(chroma ÷ 96, 1)",
                      "Chroma:  chroma = √(u² + v²),   pale = 1 − min(chroma ÷ 96, 1)"),
                    T("살색 정도:  skin = clamp(((0.722·v − 0.692·u) ÷ max(chroma, 1) − 0.8) × 5, 0, 1)",
                      "Skin factor:  skin = clamp(((0.722·v − 0.692·u) ÷ max(chroma, 1) − 0.8) × 5, 0, 1)"),
                    L.PF("생동감 배수:  k = 1 + a · pale² · (1 − {0} · skin²),   (u′, v′) = (u·k, v·k)",
                         "Vibrance multiplier:  k = 1 + a · pale² · (1 − {0} · skin²),   (u′, v′) = (u·k, v·k)",
                         Plain(m.VibranceSkin)),
                    L.PF("대비 = 1 + 값 × {0} (0.2–1.8)  ·  채도 = 1 + 값 × {1} (0–2)  ·  선명하게 = 값 × {2} (0–2)",
                         "Contrast = 1 + val × {0} (0.2–1.8)  ·  Saturation = 1 + val × {1} (0–2)  ·  Sharpness = val × {2} (0–2)",
                         Plain(m.ContrastCoeff), Plain(m.SaturationCoeff), Plain(m.SharpnessCoeff)),
                ];
            },
            Vars = [
                T("u = Cb − 128, v = Cr − 128 (−128~127), a = 생동감 ÷ 100. 생동감을 올릴 때만 s로 살색을 보호하고, 내릴 때는 s = 0이에요.",
                  "u = Cb − 128, v = Cr − 128 (−128..127), a = vibrance ÷ 100. When raising vibrance, s protects skin tones; when lowering, s = 0."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 살색 보호 s={0} · 대비 {1} · 채도 {2} · 선명하게 {3}",
                    "Current: skin s={0} · contrast {1} · saturation {2} · sharpness {3}",
                    Plain(m.VibranceSkin), Plain(m.ContrastCoeff), Plain(m.SaturationCoeff), Plain(m.SharpnessCoeff))
                    + L.PF(" · +100일 때 적용 배수는 각각 {0}, {1}, {2}예요.", " · At +100 the multipliers are {0}, {1} and {2}.",
                        Plain(ColorAdjust.ContrastFactor(100)), Plain(ColorAdjust.SaturationFactor(100)), Plain(ColorAdjust.SharpnessAmount(100)));
            },
            Tune = [AppSettings.MathVibranceSkin, AppSettings.MathContrastCoeff, AppSettings.MathSaturationCoeff, AppSettings.MathSharpnessCoeff],
            Links = [(T("원래 설명으로 이동 (색·밝기 보정)", "Go to guide (Color & brightness)"), "editor.color", null)],
            SearchTags = ["계산식", "수학", "공식", "생동감", "대비", "채도", "선명", "살색", "BT.601", "math", "formula", "vibrance", "contrast", "saturation"],
        });

        // ----- 2. 4K & playback lag -----
        AddFormula(color, new FormulaSpec {
            Title = T("HDR 영상 밝기", "HDR video brightness"),
            About = [T("HDR 영상에만 적용합니다. 밝은 곳의 무늬가 사라지면 자르기 대신 다른 방법을 골라 보세요.", "Only HDR videos change. If highlights lose detail, try another curve instead of clipping.")],
            Formulas = [T("자르기에서 표시할 밝기 = min(영상 밝기, 화면 최대 밝기)", "Clipped brightness = min(video brightness, display peak)")],
            Vars = [T("다른 방법은 밝기를 곡선에 따라 줄입니다. 직접 지정하려면 ‘아래 값 사용’을 선택하세요.", "Other curves compress brightness gradually. Select “Use the value below” to specify the peak.")],
            Current = () => {
                var s = AppState.Settings;
                var curve = AppSettings.HdrCurve.Choices.First(c => c.Value == s.Get(AppSettings.HdrCurve)).Label.Now;
                return curve + " · " + (s.Get(AppSettings.HdrTarget) == "manual"
                    ? L.PF("최대 {0}니트", "Peak {0} nits", s.Get(AppSettings.HdrPeak))
                    : T("화면에 맞춰요. 아래 숫자는 ‘아래 값 사용’을 골라야 적용돼요.", "Display settings apply. Select “Use the value below” to apply this number."));
            },
            Tune = [AppSettings.HdrPeak],
            Links = [(T("HDR 영상 밝기", "HDR video brightness"), "large.hdr", AppSettings.HdrCurve.Key)],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("번역할 자막의 음성 길이", "Audio length for subtitle translation"),
            About = [T("첫 대사 뒤의 쉼에서 나눕니다. 소리가 이어지면 소리가 시작된 뒤 설정한 길이까지만 듣습니다.",
                "Split at the first pause or the opening limit measured from sound onset.")],
            Formulas = [
                T("시청 여유 = 재생 위치부터 끊기지 않고 번역된 구간(초) ÷ 재생 배속", "Viewing time = continuous translated seconds from playback ÷ playback speed"),
                T("남은 번역 시간 = 이어서 인식한 구간 중 번역이 남은 길이(초) × 음성 1초당 번역 시간", "Translation backlog = pending recognized seconds × translation time per audio second"),
                T("다음 길이(초) = 두 값 중 큰 값(시청 여유 ÷ (인식 시간 + 번역 시간), 남은 번역 시간 ÷ 인식 시간)",
                    "Next seconds = max(viewing time ÷ (recognition + translation), translation backlog ÷ recognition)")
            ],
            Vars = [T("인식 시간과 번역 시간은 음성 1초 기준입니다. 다음 길이는 소수점을 버리고 최소 10초로 잡되 직전 길이의 두 배(직전이 5초보다 짧으면 10초)와 자동 모드의 최대 길이를 넘지 않습니다. 첫 자막이 나온 뒤 일시정지하면 길이를 늘립니다. 첫 대사가 없으면 처음 설정한 길이의 네 배까지 늘려 찾습니다. 재생 위치가 처음 길이보다 많이 앞서면 뒤처진 초에서 소수점을 버리고 상한까지만 듣습니다.",
                "Both rates are per second of audio. Round down with a 10-second minimum, capped at twice the previous length (10 s after a clip under 5 s) and the automatic limit. Pausing after the first translation increases the length. When no speech is found, search up to four times the opening limit. When playback leads by more than the opening limit, use the gap rounded down, capped as above.")],
            Current = () => !AppState.Settings.AdaptiveSubtitles
                ? L.PF("직접 지정 · 처음 {0}분, 이후 {1}분", "Fixed · first {0} min, then {1} min", AppState.Settings.Get(AppSettings.SttFirstPieceMinutes), AppState.Settings.Get(AppSettings.SttPieceMinutes))
                : L.PF("말이 이어질 때 처음 최대 {0}초 · 이후 최대 {1}분", "Continuous sound up to {0} s initially · then up to {1} min", AppState.Settings.Get(AppSettings.SubOpeningSeconds), AppSettings.SttPieceMinutes.Default),
            Links = [(T("자막 만들기 설정", "Subtitle generation settings"), "ai.make", AppSettings.SubOpeningSeconds.Key)],
            Tune = [AppSettings.SubOpeningSeconds, AppSettings.SttFirstPieceMinutes, AppSettings.SttPieceMinutes],
        });
        AddFormula(video, new FormulaSpec {
            Title = T("자막 번역과 교정 예상 요금", "Estimated subtitle cost"),
            About = [T("분 단위 길이는 직접 지정할 때만 번역에 씁니다. 자동일 때는 초 단위 처음 길이를 씁니다.", "Only fixed translation uses minutes. Automatic timing uses the opening limit in seconds.")],
            Formulas = [T("Nova-3 인식 요금(달러) = 새로 들을 초 ÷ 60 × 0.0043", "Nova-3 USD = new audio seconds ÷ 60 × 0.0043"),
                T("예상 요금 = 인식 + 남은 번역 + 전체 교정(켰을 때)", "Estimate = speech + remaining translation + optional full review")],
            Vars = [T("문맥 입력 = 각 단계 입력 × 앞뒤 문맥 줄 수 합계 ÷ 한 번에 번역할 최대 줄 수", "Context input = input per pass × total surrounding lines ÷ maximum batch lines")],
            Current = () => {
                var cost = AlbumPlayer.App.Background.AiEstimate.For(3600, "deepgram", "nova-3", "deepseek", "deepseek-flash") with { Review = AppState.Settings.Get(AppSettings.SubReview) };
                return "Nova-3 + Flash · " + cost.Describe() + " " + cost.Basis();
            },
            Tune = [AppSettings.SubChunkLines],
        });
        AddFormula(video, new FormulaSpec {
            Title = T("구간 분석", "Analyze scenes"),
            About = [T("무음과 검은 화면은 구간으로, 장면이 바뀌는 곳은 점으로 표시합니다.", "Silence and black frames are ranges. Scene changes are points.")],
            Formulas = [T("무음은 진폭 ≤ 10^(dB/20), 검은 화면은 기준 밝기 이하인 픽셀이 98% 이상인 구간입니다.", "Silence uses amplitude ≤ 10^(dB/20). A black frame has at least 98% dark pixels."),
                T("장면 전환은 이웃한 화면의 평균 밝기 차이와 그 변화량 중 작은 값이 기준 이상인 곳입니다.", "Scene changes use the smaller of the mean absolute frame difference and its change.")],
            Vars = [T("1,000ms가 1초예요. 소리 트랙이 없으면 영상 전체를 무음으로 봐요. 설정한 최소 길이보다 짧은 구간은 제외해요.",
                "1,000 ms equals one second. A video with no audio track counts as silent. Ranges shorter than the chosen minimum are excluded.")],
            Current = () => {
                var s = AppState.Settings;
                return L.PF("무음 {0}dB 이하로 {1}초 · 검은 화면 {2}% 기준으로 {3}초 · 장면 전환 {4}%",
                    "Silence at {0} dB for {1} s · black threshold {2}% for {3} s · scene change {4}%",
                    s.Get(AppSettings.GapDb), Plain(s.Get(AppSettings.GapQuiet) / 1000d), s.Get(AppSettings.GapBlack),
                    Plain(s.Get(AppSettings.GapDark) / 1000d), s.Get(AppSettings.GapChange));
            },
            Links = [(T("구간 분석 설정으로 이동", "Open scene analysis settings"), "large.analysis", AppSettings.GapDb.Key)],
            Tune = [AppSettings.GapDb, AppSettings.GapQuiet, AppSettings.GapBlack, AppSettings.GapDark, AppSettings.GapChange],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("그래픽 카드 힘(C)과 영상 부담(L)", "Graphics card capacity (C) & video load (L)"),
            About = [
                T("[내 컴퓨터에서 재 보기]로 이 컴퓨터의 초당 처리 픽셀 수(C)를 구하고, 영상의 부담(L)이 여유분(Room)을 넘으면 시작부터 맞는 화질 비율(s)로 낮춰 열어요.",
                  "[Measure on this computer] measures pixels per second (C). If a video's load (L) exceeds the headroom (Room), playback starts at the fitting scale (s)."),
            ],
            Formulas = [
                T("영상 부담:  L = 가로 × 세로 × 초당 장 수 × 배수",
                  "Video load:  L = width × height × fps × work"),
                T("카드 힘:    C = 가로 × 세로 × 배수 × 1000 ÷ 한 장면 그리는 시간(ms)",
                  "Capacity:   C = width × height × work × 1000 ÷ drawMs"),
                T("시작 비율:  s = √(C × 0.75 ÷ L)   (면적이 s²에 비례하므로 제곱근 사용)",
                  "Start scale:  s = √(C × 0.75 ÷ L)   (area scales as s², so square root)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("영상 부담:  L = 가로 × 세로 × 초당 장 수 × 배수   [보정 ×{0}, 회전 ×{1}]",
                         "Video load:  L = width × height × fps × work   [adjust ×{0}, rotate ×{1}]",
                         Plain(m.DrawLookWork), Plain(m.DrawTurnWork)),
                    T("카드 힘:    C = 가로 × 세로 × 배수 × 1000 ÷ 한 장면 그리는 시간(ms)",
                      "Capacity:   C = width × height × work × 1000 ÷ drawMs"),
                    L.PF("시작 비율:  s = √(C × {0} ÷ L)   (면적이 s²에 비례하므로 제곱근 사용)",
                         "Start scale:  s = √(C × {0} ÷ L)   (area scales as s², so square root)",
                         Plain(m.DrawRoom)),
                ];
            },
            Vars = [
                T("배수(work): 그냥 보기 1, 보정 켜짐·회전 켜짐 배수를 곱해요. 하한은 ‘화질을 낮출 때 최소 %’ 설정을 지켜요.",
                  "work: 1 plain, multiplied by adjustment and rotation multipliers when active. Clamped at your minimum quality floor."),
            ],
            Current = () => {
                bool on = AppState.Settings.Get(AppSettings.EaseWhenBusy);
                int floor = AppState.Settings.Get(AppSettings.EaseFloor);
                double cap = DrawPower.Capacity;
                var m = MathParams.Current;
                string capWords = cap > 0 ? Plain(Math.Round(cap / 1_000_000, 1)) + "M px/s" : T("아직 안 잼", "not measured yet");
                string onWord = on ? T("켬", "on") : T("끔", "off");
                return L.PF("지금 설정: 낮추기 {0} · 최소 {1}% · Room {2} · 보정 ×{3} · 회전 ×{4} · 카드 힘 {5}",
                    "Now: lower {0} · floor {1}% · Room {2} · adjust ×{3} · rotate ×{4} · capacity {5}",
                    onWord, floor, Plain(m.DrawRoom), Plain(m.DrawLookWork), Plain(m.DrawTurnWork), capWords);
            },
            Tune = [AppSettings.MathDrawRoom, AppSettings.MathDrawLookWork, AppSettings.MathDrawTurnWork],
            Links = [
                (T("원래 설정으로 이동 (버벅임 화질 낮추기)", "Go to setting (Lower quality on stutter)"), "large.fourk", AppSettings.EaseWhenBusy.Key),
                (T("최소 해상도 % 설정", "Minimum % setting"), "large.fourk", AppSettings.EaseFloor.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "4K", "렉", "그래픽", "재 보기", "부담", "math", "formula", "GPU", "capacity", "load"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("재생 중 동적 해상도와 AIMD 회복", "Dynamic resolution & AIMD recovery"),
            About = [
                T("재생하는 동안 실제로 한 장면을 그리는 데 걸린 시간을 보고 맞는 크기(s′)를 계산해요. 장면이 실제로 끊기면 즉시 줄이고, 일정 시간 동안 끊김이 없으면 조금씩 원래 선명도로 올려요.",
                  "During playback, the fitting scale (s′) is computed from real frame draw time. When frames drop, load is cut at once (AIMD), then raised slowly after quiet seconds."),
            ],
            Formulas = [
                T("맞는 비율:  s′ = s × √(¾ × 장면시간 ÷ 걸린시간)   [장면시간 = 1000 ÷ min(원본 fps × 배속, 화면 주사율, 장 수 제한)]",
                  "Fitting scale:  s′ = s × √(¾ × sceneMs ÷ drawMs)   [sceneMs = 1000 ÷ min(source fps × speed, refresh rate, fps limit)]"),
                T("끊김 시 즉시 축소 (AIMD):  s ← s × 0.71   (0.71² ≈ 0.5 → 그래픽 카드 일 절반)",
                  "On frame drop (AIMD):  s ← s × 0.71   (0.71² ≈ 0.5 → half the GPU work)"),
                T("회복:  3초 동안 끊김 없고 여유가 맞으면 초당 +0.05씩 올림",
                  "Recovery:  +0.05/s after 3 quiet seconds, only while the bigger step fits"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                string areaPct = Plain(Math.Round(m.AimdCut * m.AimdCut * 100, 1));
                return [
                    L.PF("맞는 비율:  s′ = s × √({0} × 장면시간 ÷ 걸린시간)   [장면시간 = 1000 ÷ min(원본 fps × 배속, 화면 주사율, 장 수 제한)]",
                         "Fitting scale:  s′ = s × √({0} × sceneMs ÷ drawMs)   [sceneMs = 1000 ÷ min(source fps × speed, refresh rate, fps limit)]",
                         Plain(m.DrawRoom)),
                    L.PF("끊김 시 즉시 축소 (AIMD):  s ← s × {0}   (면적 {1}%)",
                         "On frame drop (AIMD):  s ← s × {0}   (area {1}%)",
                         Plain(m.AimdCut), areaPct),
                    L.PF("회복:  {0}초 동안 끊김 없고 여유가 맞으면 초당 +{1}씩 올림",
                         "Recovery:  +{1}/s after {0} quiet seconds, only while the bigger step fits",
                         Plain(m.AimdQuietSecs), Plain(m.AimdRise)),
                ];
            },
            Vars = [
                T("TCP 혼잡 제어의 AIMD(곱으로 줄이고 합으로 늘림) 원리를 써서, 화질이 위아래로 출렁이지 않고 맞는 자리에서 안정돼요.",
                  "Uses TCP-style AIMD (multiplicative decrease, additive increase) so quality settles steadily instead of oscillating."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 축소 비율 ×{0} · 회복 대기 {1}초 · 초당 회복 +{2}",
                    "Current: cut ×{0} · quiet wait {1} s · recovery +{2}/s",
                    Plain(m.AimdCut), Plain(m.AimdQuietSecs), Plain(m.AimdRise));
            },
            Tune = [AppSettings.MathAimdCut, AppSettings.MathAimdQuietSecs, AppSettings.MathAimdRise],
            Links = [(T("원래 설정으로 이동 (버벅임 화질 낮추기)", "Go to setting (Lower quality on stutter)"), "large.fourk", AppSettings.EaseWhenBusy.Key)],
            SearchTags = ["계산식", "수학", "공식", "AIMD", "동적 해상도", "0.71", "0.05", "4K", "렉", "math", "formula", "dynamic resolution"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("놓치기 전에 미리 낮추기 — M/M/1 대기열과 그리는 시간 변동", "Easing before drops — M/M/1 queue & draw-time jitter"),
            About = [
                T("그래픽 카드가 바빠지면(점유율 ρ) 장면이 줄 서서 기다리는 시간이 급격히 늘어나요. 매 장면 그리는 시간(R)의 평균과 들쭉날쭉함을 RFC 6298 식으로 추적해, 기준선을 넘을 것 같으면 끊기기 전에 한 단계 먼저 낮춰요.",
                  "As GPU busy ratio ρ rises, queueing delay spikes sharply. Each frame's draw time (R) is tracked with RFC 6298; if expected time crosses your threshold, resolution eases before a frame is missed."),
            ],
            Formulas = [
                T("대기 배수 (M/M/1):  기다리는 시간 ÷ 그리는 시간 ≈ ρ ÷ (1 − ρ)   [ρ = 0.8 → 4배, 0.9 → 9배]",
                  "Queueing ratio (M/M/1):  wait ÷ draw ≈ ρ ÷ (1 − ρ)   [ρ = 0.8 → 4×, 0.9 → 9×]"),
                T("변동 추적 (RFC 6298):  RTTVAR = (1−β)·RTTVAR + β·|SRTT − R|,   SRTT = (1−α)·SRTT + α·R",
                  "Jitter tracking (RFC 6298):  RTTVAR = (1−β)·RTTVAR + β·|SRTT − R|,   SRTT = (1−α)·SRTT + α·R"),
                T("미리 낮추는 조건:  SRTT + 4·RTTVAR > 장면시간 × 기준 비율",
                  "Early-ease trigger:  SRTT + 4·RTTVAR > sceneMs × threshold"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("대기 배수 (M/M/1):  기다리는 시간 ÷ 그리는 시간 ≈ ρ ÷ (1 − ρ)   [ρ = 0.8 → 4배, 0.9 → 9배]",
                      "Queueing ratio (M/M/1):  wait ÷ draw ≈ ρ ÷ (1 − ρ)   [ρ = 0.8 → 4×, 0.9 → 9×]"),
                    L.PF("변동 추적 (RFC 6298):  RTTVAR = {0}·RTTVAR + {1}·|SRTT − R|,   SRTT = {2}·SRTT + {3}·R",
                         "Jitter tracking (RFC 6298):  RTTVAR = {0}·RTTVAR + {1}·|SRTT − R|,   SRTT = {2}·SRTT + {3}·R",
                         Plain(Math.Round(1 - m.JitterBeta, 3)), Plain(m.JitterBeta),
                         Plain(Math.Round(1 - m.JitterAlpha, 3)), Plain(m.JitterAlpha)),
                    L.PF("미리 낮추는 조건:  SRTT + {0}·RTTVAR > 장면시간 × 기준 비율",
                         "Early-ease trigger:  SRTT + {0}·RTTVAR > sceneMs × threshold",
                         Plain(m.JitterK)),
                ];
            },
            Vars = [
                T("첫 장면은 SRTT = R, RTTVAR = R ÷ 2로 시작해요. 1초에 한 번 그리는 시간을 확인해요.",
                  "Starts with SRTT = R, RTTVAR = R ÷ 2, sampled once per second while playing."),
            ],
            Current = () => {
                int ahead = AppState.Settings.Get(AppSettings.EaseAhead);
                var m = MathParams.Current;
                double jump = DrawJitter.JumpMs;
                string j = jump > 0 ? Plain(Math.Round(jump, 1)) + " ms" : T("아직 기록 없음", "no sample yet");
                return L.PF("지금 설정: 기준 {0}% · α={1} · β={2} · K={3} · 최근 예상 최대 {4}",
                    "Now: threshold {0}% · α={1} · β={2} · K={3} · latest expected peak {4}",
                    ahead, Plain(m.JitterAlpha), Plain(m.JitterBeta), Plain(m.JitterK), j);
            },
            Tune = [AppSettings.MathJitterAlpha, AppSettings.MathJitterBeta, AppSettings.MathJitterK],
            Links = [(T("원래 설정으로 이동 (미리 화질 낮추기 %)", "Go to setting (Early-ease threshold)"), "large.fourk", AppSettings.EaseAhead.Key)],
            SearchTags = ["계산식", "수학", "공식", "M/M/1", "대기열", "RFC 6298", "SRTT", "RTTVAR", "미리 낮추기", "math", "formula", "queue"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("소리 버퍼 크기 계산", "Audio buffer size"),
            About = [
                T("그리는 시간이 가끔 튀는 컴퓨터에서는 소리 버퍼를 그 튐(SRTT + K·RTTVAR)에 배수를 곱해 넉넉히 잡아 소리가 끊기지 않게 해요.",
                  "On a PC where draw time occasionally spikes, the audio buffer is sized to a multiple of that peak (SRTT + K·RTTVAR) so audio does not crackle."),
            ],
            Formulas = [
                T("소리 버퍼(초) = clamp(2 × (SRTT + 4·RTTVAR) ÷ 1000,  0.2,  최대 초)",
                  "Audio buffer (s) = clamp(2 × (SRTT + 4·RTTVAR) ÷ 1000,  0.2,  max seconds)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("소리 버퍼(초) = clamp({0} × (SRTT + {1}·RTTVAR) ÷ 1000,  {2},  최대 초)",
                         "Audio buffer (s) = clamp({0} × (SRTT + {1}·RTTVAR) ÷ 1000,  {2},  max seconds)",
                         Plain(m.SoundJumpMult), Plain(m.JitterK), Plain(Math.Min(m.SoundMinSecs, AppState.Settings.Get(AppSettings.SoundAheadMost)))),
                ];
            },
            Vars = [
                T("최소값은 최소 소리 버퍼(기본 0.2초)이고, 최대값은 ‘소리를 최대 몇 초까지 미리 불러 둘까요?’ 설정을 따라요.",
                  "Clamped between the minimum audio buffer (default 0.2 s) and your maximum audio buffer setting."),
            ],
            Current = () => {
                bool on = AppState.Settings.Get(AppSettings.SoundAhead);
                double most = AppState.Settings.Get(AppSettings.SoundAheadMost);
                var m = MathParams.Current;
                double now = on ? DrawJitter.SoundSecs(most) : 0.2;
                string onWord = on ? T("켬", "on") : T("끔", "off");
                return (on && m.SoundMinSecs > most ? T("최소값이 더 커서 최대값을 적용해요. ", "The maximum overrides the higher minimum. ") : "") + L.PF("지금 설정: {0} · 튐 ×{1} · 최소 {2} · 최대 {3} · 다음 뷰어창 예상 {4}",
                    "Now: {0} · mult ×{1} · min {2} · max {3} · next viewer {4}",
                    onWord, Plain(m.SoundJumpMult), Seconds(m.SoundMinSecs), Seconds(most), Seconds(Math.Round(now, 2)));
            },
            Tune = [AppSettings.MathSoundJumpMult, AppSettings.MathSoundMinSecs],
            Links = [
                (T("원래 설정으로 이동 (소리 미리 불러 두기)", "Go to setting (Audio buffer)"), "large.sub", AppSettings.SoundAhead.Key),
                (T("최대 초 설정", "Max seconds setting"), "large.sub", AppSettings.SoundAheadMost.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "소리", "버퍼", "튐", "SRTT", "math", "formula", "audio", "buffer"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("다중 창 GPU 가중 공정 배분 (워터필링)", "Multi-window GPU weighted fair allocation (water-filling)"),
            About = [
                T("뷰어창 여러 개에서 영상을 동시에 틀 때, 마지막으로 누른 창과 소리가 켜진 창에 그래픽 카드 여유를 우선 배분하고 남는 여유는 다른 창에 다시 나눠 줘요.",
                  "When multiple viewer windows play videos at once, GPU capacity is distributed proportionally by focus and audio weights, with surplus redistributed (water-filling) to other windows."),
            ],
            Formulas = [
                T("창 가중치:  wᵢ = (W_focus if 최근 클릭 else 1) × (W_audio if 소리 켬 else 1)   [최소화 창 0.05]",
                  "Window weight:  wᵢ = (W_focus if last clicked else 1) × (W_audio if unmuted else 1)   [minimized 0.05]"),
                T("워터필링 배분:  C_total = C × Room을 wᵢ 비례 배분 후 본인 부담 Lᵢ 초과 잉여분을 나머지 창에 재분배",
                  "Water-filling:  split C_total = C × Room by wᵢ, cap each at its load Lᵢ, and redistribute surplus"),
                T("목표 비율:  sᵢ = √(Cᵢ ÷ Lᵢ)   [클릭 전환 500ms 디바운스 · 변화량 0.03 미만 무시]",
                  "Target scale:  sᵢ = √(Cᵢ ÷ Lᵢ)   [500 ms click debounce · ignores delta < 0.03]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("창 가중치:  wᵢ = ({0} if 최근 클릭 else 1) × ({1} if 소리 켬 else 1)   [최소화 창 0.05]",
                         "Window weight:  wᵢ = ({0} if last clicked else 1) × ({1} if unmuted else 1)   [minimized 0.05]",
                         Plain(m.GpuFocusWeight), Plain(m.GpuAudioBoost)),
                    L.PF("워터필링 배분:  C_total = C × {0}을 wᵢ 비례 배분 후 부담 Lᵢ 초과 잉여분을 재분배",
                         "Water-filling:  split C_total = C × {0} by wᵢ, cap each at load Lᵢ, redistribute surplus",
                         Plain(m.DrawRoom)),
                    T("목표 비율:  sᵢ = √(Cᵢ ÷ Lᵢ)   [클릭 전환 500ms 디바운스 · 미측정 시 사후 낮추기]",
                      "Target scale:  sᵢ = √(Cᵢ ÷ Lᵢ)   [500 ms click debounce · falls back to reactive lowering if unmeasured]"),
                ];
            },
            Vars = [
                T("카드 힘(C)을 아직 재지 않은 컴퓨터에서는 기존처럼 버벅임이 생겼을 때 덜 중요한 창부터 낮추는 방식으로 안전하게 동작해요.",
                  "If GPU capacity (C) has not been measured yet, safely falls back to lowering less-focused windows reactively on stutter."),
            ],
            Current = () => {
                var m = MathParams.Current;
                double cap = DrawPower.Capacity;
                string capWords = cap > 0 ? Plain(Math.Round(cap / 1_000_000, 1)) + "M px/s" : T("아직 안 잼", "not measured yet");
                return L.PF("지금 수치: 최근 클릭 ×{0} · 소리 켬 ×{1} · 카드 힘 {2}",
                    "Current: focus ×{0} · audio ×{1} · capacity {2}",
                    Plain(m.GpuFocusWeight), Plain(m.GpuAudioBoost), capWords);
            },
            Tune = [AppSettings.MathGpuFocusWeight, AppSettings.MathGpuAudioBoost],
            Links = [(T("원래 설정으로 이동 (영상 두 개 우선순위)", "Go to setting (Two videos priority)"), "large.fourk", AppSettings.TwoVideos.Key)],
            SearchTags = ["계산식", "수학", "공식", "다중 창", "워터필링", "GPU", "가중치", "4K", "렉", "math", "formula", "water-filling", "multi-window"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("영상 재생 중 백그라운드 인코딩 PI(비례-적분) CPU 상한 제어", "Background encoding PI closed-loop CPU cap during playback"),
            About = [
                T("영상을 보며 뒤에서 움짤·구간 자르기를 천천히 만들 때, 전체 CPU 사용량에 맞춰 1초마다 상한을 조절해요. 쉬기 기준을 넘으면 잠시 멈추고 여유가 생기면 1%부터 다시 시작해요.",
                  "When encoding slowly beside a playing video, adjusts the cap every second. Above the busy threshold, work pauses and resumes at 1% once there is room."),
            ],
            Formulas = [
                T("모두 시작 시 상한 = min(설정한 상한, 직전 상한 + 1%p). 장면을 놓치면 절반으로 줄입니다.", "After Start all, limit = min(configured limit, previous limit + 1 percentage point). A dropped frame halves it."),
                T("CPU 평활:  Û_t = 0.35·U_t + 0.65·Û_{t−1},   여유 오차:  e_t = max(0, U_limit − U_margin) − Û_t",
                  "Smoothed CPU:  Û_t = 0.35·U_t + 0.65·Û_{t−1},   headroom error:  e_t = max(0, U_limit − U_margin) − Û_t"),
                T("PI 갱신:  C_{t+1} = clamp(C_max + K_p·e_t + I_t,  1%,  C_max)   [적분항 I_t anti-windup 클램핑]",
                  "PI update:  C_{t+1} = clamp(C_max + K_p·e_t + I_t,  1%,  C_max)   [anti-windup clamped I_t]"),
                T("프레임 드롭 즉각 반응 (AIMD):  C_t ← max(1%, C_t × 0.5)",
                  "On video frame drop (AIMD):  C_t ← max(1%, C_t × 0.5)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                int limit = AppState.Settings.Get(AppSettings.MakeRestAbove);
                int cMax = AppState.Settings.Get(AppState.Settings.Get(AppSettings.MakeWhen) == AppSettings.MakeOnPress ? AppSettings.PressCpu : AppSettings.MakeCpu);
                return [
                    L.PF("CPU 평활 · 오차:  Û_t = 0.35·U_t + 0.65·Û_{{t−1}},   e_t = max(0, {0}% − {1}%) − Û_t",
                         "Smoothed CPU & error:  Û_t = 0.35·U_t + 0.65·Û_{{t−1}},   e_t = max(0, {0}% − {1}%) − Û_t",
                         limit, m.MakeCpuTargetMargin),
                    L.PF("PI 갱신:  C_{{t+1}} = clamp({2}% + {0}·e_t + I_t,  1%,  {2}%)   I_t = I_{{t−1}} + {1}·e_t",
                         "PI update:  C_{{t+1}} = clamp({2}% + {0}·e_t + I_t,  1%,  {2}%)   I_t = I_{{t−1}} + {1}·e_t",
                         Plain(m.MakePiKp), Plain(m.MakePiKi), cMax),
                    T("프레임 드롭 즉각 반응 (AIMD):  C_t ← max(1%, C_t × 0.5)",
                      "On video frame drop (AIMD):  C_t ← max(1%, C_t × 0.5)"),
                ];
            },
            Vars = [
                T("U_limit은 'CPU 사용량이 이만큼 넘으면 만들기를 잠시 멈추기' 설정, C_max는 '최대 CPU 사용률' 설정이에요. 영상이 끊기면 상한을 즉시 절반으로 낮춰요.",
                  "U_limit is your busy-CPU limit and C_max is your max encoding CPU %. Any video frame drop halves the cap immediately."),
            ],
            Current = () => {
                var m = MathParams.Current;
                var settings = AppState.Settings;
                var mode = settings.Get(AppSettings.MakeWhen);
                if (mode is not (AppSettings.MakeSlowly or AppSettings.MakeOnPress))
                    return T("지금은 재생 중에 만들기를 기다려요. [지금 만들기]는 바로 시작해요.", "Making waits during playback. [Make now] starts immediately.");
                int live = AlbumPlayer.App.Background.MakeLine.LastPiCap;
                string liveText = live > 0 ? live + "%" : T("대기 중", "idle");
                int initial = settings.Get(AppSettings.MakeCpu), ceiling = settings.Get(AppSettings.PressCpu);
                string limits = mode == AppSettings.MakeOnPress
                    ? L.PF("모두 시작 시 {0}%에서 최대 {1}%까지. ", "Start all begins at {0}% and allows up to {1}%. ", Math.Min(initial, ceiling), ceiling)
                    : L.PF("천천히 만들기 상한 {0}%. ", "Slow mode limit {0}%. ", initial);
                if (settings.Get(AppSettings.MakeRestAbove) == 100)
                    return limits + T("CPU 사용량으로는 쉬지 않아요. ", "No rest based on CPU load. ") + liveText;
                return limits + L.PF("지금 수치: 여유 {0}% · K_p={1} · K_i={2} · 현재 인코딩 상한 {3}",
                    "Current: margin {0}% · K_p={1} · K_i={2} · live cap {3}",
                    m.MakeCpuTargetMargin, Plain(m.MakePiKp), Plain(m.MakePiKi), liveText);
            },
            Tune = [AppSettings.PressCpu, AppSettings.MathMakeCpuTargetMargin, AppSettings.MathMakePiKp, AppSettings.MathMakePiKi],
            Links = [(T("파일을 만드는 때와 CPU 설정", "When to make files and CPU settings"), "queue.make", AppSettings.MakeWhen.Key)],
            SearchTags = ["계산식", "수학", "공식", "PI", "비례", "적분", "폐루프", "인코딩", "CPU", "상한", "Job Object", "AIMD", "math", "formula", "encoding"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("동영상 글자 지우기 — 앞뒤 장면 배경 복원 (시간축 중앙값)", "Video text erasing — temporal median background restoration"),
            About = [
                T("동영상에서 글자·워터마크 위치는 고정되어 있고 뒤 배경이나 카메라가 움직일 때, 표시한 영역 영역의 앞뒤 N장면 픽셀에서 시간축 중앙값을 구해 가려졌던 실제 배경을 복원하고 경계를 코사인 곡선으로 부드럽게 합성해요.",
                  "When text or a watermark stays fixed while the background or camera moves, samples pixels across N frames before and after each frame to take the temporal median background, then blends edges smoothly with a cosine feather."),
            ],
            Formulas = [
                T("배경 복원:  B(x, y, t) = median_{k = −R}^{R} I(x, y, t + k)   [기본 R = 15 프레임, 총 2R + 1장면]",
                  "Background:  B(x, y, t) = median_{k = −R}^{R} I(x, y, t + k)   [default R = 15 frames, 2R + 1 total]"),
                T("경계 합성:  α(d) = ½(1 − cos(π · d ÷ F))   (0 ≤ d < F),   O = α·B + (1 − α)·I   [기본 F = 6 px]",
                  "Edge feather:  α(d) = ½(1 − cos(π · d ÷ F))   (0 ≤ d < F),   O = α·B + (1 − α)·I   [default F = 6 px]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                int total = m.VideoEraseWindow * 2 + 1;
                return [
                    L.PF("배경 복원:  B(x, y, t) = median_{{k = −{0}}}^{{{0}}} I(x, y, t + k)   [최대 {1}장면]",
                         "Background:  B(x, y, t) = median_{{k = −{0}}}^{{{0}}} I(x, y, t + k)   [up to {1} frames]",
                         m.VideoEraseWindow, total),
                    m.VideoEraseFeather == 0 ? T("경계를 섞지 않고 복원한 색을 써요.", "Use the restored color without blending the edge.") :
                    L.PF("경계 합성:  α(d) = ½(1 − cos(π · d ÷ {0}))   (0 ≤ d < {0} px),   O = α·B + (1 − α)·I",
                         "Edge feather:  α(d) = ½(1 − cos(π · d ÷ {0}))   (0 ≤ d < {0} px),   O = α·B + (1 − α)·I",
                         m.VideoEraseFeather),
                ];
            },
            Vars = [
                T("R은 현재 장면 앞뒤로 살피는 프레임 반경(3–60), F는 영역 테두리에서 안쪽으로 부드럽게 섞이는 폭(0–24 px), d는 영역 가장자리까지의 거리예요. 구간 양 끝에서는 구간 안의 장면만 써요. 지울 영역이 크면 미리보기와 저장 모두 같은 수만큼 장면을 줄여요.",
                  "R is the look-back/look-ahead radius in frames (3–60), F is the inward feather width in pixels (0–24 px), and d is the distance from the box edge. Only frames inside the range are used. Large areas reduce the radius equally for preview and saving."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 탐색 반경 R={0}장면 (최대 {1}장면) · 경계 부드러움 F={2} px",
                    "Current: search radius R={0} frames (at most {1}) · edge feather F={2} px",
                    m.VideoEraseWindow, m.VideoEraseWindow * 2 + 1, m.VideoEraseFeather);
            },
            Tune = [AppSettings.MathVideoEraseWindow, AppSettings.MathVideoEraseFeather],
            Links = [(T("사진·영상 편집 설정으로 이동", "Go to photo and video editing settings"), "ai.media", null)],
            SearchTags = ["계산식", "수학", "공식", "동영상", "글자", "워터마크", "지우기", "시간축", "중앙값", "배경 복원", "페더링", "delogo", "math", "formula", "video", "erase", "median"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("가장 선명한 장면 찾기 (라플라시안 분산 · 앞뒤 탐색 범위)", "Sharpest frame finder (Laplacian variance & search window)"),
            About = [
                T("현재 시점 앞뒤 ±r초 안에서 최대 N장의 장면을 뽑아, 각 장면의 밝기(Y)에 3×3 라플라시안 필터를 적용한 분산으로 윤곽의 또렷함을 재고 너무 어둡거나 하얗게 날아간 장면에는 노출 가중치를 낮춰 가장 선명한 시점을 골라요.",
                  "Samples up to N frames within ±r seconds around the current timestamp, measures edge crispness via 3×3 discrete Laplacian variance on luminance Y, and applies a gentle exposure weight so overly dark or blown-out frames are penalized."),
            ],
            Formulas = [
                T("라플라시안:  L(x, y) = 4·Y(x, y) − Y(x−1, y) − Y(x+1, y) − Y(x, y−1) − Y(x, y+1)",
                  "Laplacian:  L(x, y) = 4·Y(x, y) − Y(x−1, y) − Y(x+1, y) − Y(x, y−1) − Y(x, y+1)"),
                T("선명도 점수:  S = Var(L) × w_exp(Ȳ),   w_exp = 0.25 + 0.75 × BrightnessScore(Ȳ)",
                  "Sharpness score:  S = Var(L) × w_exp(Ȳ),   w_exp = 0.25 + 0.75 × BrightnessScore(Ȳ)"),
                T("탐색 구간:  [t − r,  t + r] 에서 균등 간격 최대 N장   [기본 r = 0.5초, N = 15장]",
                  "Search window:  up to N evenly spaced frames in [t − r,  t + r]   [default r = 0.5 s, N = 15]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("라플라시안:  L(x, y) = 4·Y(x, y) − Y(x−1, y) − Y(x+1, y) − Y(x, y−1) − Y(x, y+1)",
                      "Laplacian:  L(x, y) = 4·Y(x, y) − Y(x−1, y) − Y(x+1, y) − Y(x, y−1) − Y(x, y+1)"),
                    T("선명도 점수:  S = Var(L) × w_exp(Ȳ),   w_exp = 0.25 + 0.75 × BrightnessScore(Ȳ)",
                      "Sharpness score:  S = Var(L) × w_exp(Ȳ),   w_exp = 0.25 + 0.75 × BrightnessScore(Ȳ)"),
                    L.PF("탐색 구간:  [t − {0}초,  t + {0}초] 에서 최대 {1}장 비교",
                         "Search window:  up to {1} frames in [t − {0} s,  t + {0} s]",
                         Plain(m.SharpSearchRadius), m.SharpMaxSamples),
                ];
            },
            Vars = [
                T("뷰어창 [썸네일 만들기]의 [가장 선명한 장면] 버튼과 [선명한 장면 뽑기 · 겹쳐 저장] 창이 모두 이 수치를 기본값으로 써요.",
                  "Used as defaults by both the [Sharpest scene] button in Thumbnail Making and the [Sharp frame & multi-frame stack] window."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 앞뒤 ±{0}초 · 최대 {1}장 비교",
                    "Current: ±{0} s · up to {1} frames",
                    Plain(m.SharpSearchRadius), m.SharpMaxSamples);
            },
            Links = [(T("영상에서 장면 고르기", "Scenes from videos"), "video", null)],
            Tune = [AppSettings.MathSharpSearchRadius, AppSettings.MathSharpMaxSamples],
            SearchTags = ["계산식", "수학", "공식", "선명", "라플라시안", "분산", "장면 찾기", "흔들림", "math", "formula", "sharp", "laplacian", "variance"],
        });

        AddFormula(video, new FormulaSpec {
            Title = T("여러 장면 겹쳐 깨끗한 한 장 (미세 흔들림 정렬 · 잔상 방지 가중 합성)", "Multi-frame stacking (shake alignment & ghost-resistant fusion)"),
            About = [
                T("기준 시점 앞뒤 K장의 연속 장면을 뽑아 2단계 축소·원본 피라미드 SAD 블록 매칭으로 ±R_align 픽셀 안의 손떨림을 맞춘 뒤, 기준 장면과 색 차이가 τ 미만인 픽셀만 코사인 가중치로 겹쳐 움직이는 피사체의 잔상 없이 노이즈만 줄여요.",
                  "Extracts K neighboring frames, aligns minor camera shake within ±R_align pixels via two-level grayscale SAD block matching, and fuses only pixels whose color difference from the reference is below τ using smooth cosine weights—reducing noise without motion ghosting."),
            ],
            Formulas = [
                T("흔들림 정렬:  (dx_k, dy_k) = argmin_{|dx|,|dy| ≤ R_align} Σ |Y_ref(x, y) − Y_k(x + dx, y + dy)|",
                  "Shake alignment:  (dx_k, dy_k) = argmin_{|dx|,|dy| ≤ R_align} Σ |Y_ref(x, y) − Y_k(x + dx, y + dy)|"),
                T("잔상 방지 가중치:  d = (|ΔR| + |ΔG| + |ΔB|) ÷ 3,   w(d) = ½(1 + cos(π · d ÷ τ))  (d < τ),   0  (d ≥ τ)",
                  "Ghost weight:  d = (|ΔR| + |ΔG| + |ΔB|) ÷ 3,   w(d) = ½(1 + cos(π · d ÷ τ))  (d < τ),   0  (d ≥ τ)"),
                T("합성 픽셀:  O(x, y) = (I_ref(x, y) + Σ w_k · I_k(x + dx_k, y + dy_k)) ÷ (1 + Σ w_k)",
                  "Fused pixel:  O(x, y) = (I_ref(x, y) + Σ w_k · I_k(x + dx_k, y + dy_k)) ÷ (1 + Σ w_k)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("흔들림 정렬:  최대 ±{0} px 안에서 2단계 피라미드 SAD 매칭   [기본 {1}장 겹치기]",
                         "Shake alignment:  2-level pyramid SAD within ±{0} px   [default {1} frames]",
                         m.SharpAlignRadius, m.SharpStackCount),
                    L.PF("잔상 방지 가중치:  w(d) = ½(1 + cos(π · d ÷ {0}))  (d < {0}),   0  (d ≥ {0})",
                         "Ghost weight:  w(d) = ½(1 + cos(π · d ÷ {0}))  (d < {0}),   0  (d ≥ {0})",
                         m.SharpGhostThreshold),
                    T("합성 픽셀:  O(x, y) = (I_ref + Σ w_k · I_k) ÷ (1 + Σ w_k)",
                      "Fused pixel:  O(x, y) = (I_ref + Σ w_k · I_k) ÷ (1 + Σ w_k)"),
                ];
            },
            Vars = [
                T("τ가 작을수록 움직이는 피사체의 잔상을 엄격하게 막고, 클수록 어두운 장면의 노이즈를 더 강하게 줄여요. 100% 오프라인으로 동작하며 원본은 덮어쓰지 않아요.",
                  "Smaller τ guards more strictly against moving-subject ghosting; larger τ smooths heavy low-light noise more strongly. Runs 100% offline without overwriting the original."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 기본 {0}장 · 잔상 기준 τ={1} · 최대 정렬 ±{2} px",
                    "Current: default {0} frames · ghost τ={1} · max align ±{2} px",
                    m.SharpStackCount, m.SharpGhostThreshold, m.SharpAlignRadius);
            },
            Links = [(T("영상에서 장면 고르기", "Scenes from videos"), "video", null)],
            Tune = [AppSettings.MathSharpStackCount, AppSettings.MathSharpGhostThreshold, AppSettings.MathSharpAlignRadius],
            SearchTags = ["계산식", "수학", "공식", "겹치기", "스태킹", "노이즈", "잔상", "고스트", "흔들림", "정렬", "SAD", "math", "formula", "stack", "denoise", "ghost", "align"],
        });

        // ----- 3. Read-ahead, memory & drive cooling -----
        AddFormula(drive, new FormulaSpec {
            Title = T("재생바 · 앨범 스크롤 방향 예측 — α-β 필터", "Seek bar & album scroll prediction — α-β filter"),
            About = [
                T("재생바를 끌거나 앨범을 빠르게 스크롤할 때, 현재 위치(x)와 속도(v)를 추적해 잠시 뒤(h)에 닿을 자리를 미리 읽어 둬요.",
                  "Tracks position (x) and velocity (v) while dragging the seek bar or scrolling the album so upcoming scenes or thumbnails are read ahead."),
            ],
            Formulas = [
                T("예측과 오차:  예측 = x + v·dt,   r = z − 예측",
                  "Predict & residual:  guess = x + v·dt,   r = z − guess"),
                T("위치·속도 갱신:  x ← 예측 + α·r,   v ← v + (β ÷ dt)·r",
                  "Update:  x ← guess + α·r,   v ← v + (β ÷ dt)·r"),
                T("h ms 뒤 위치:  x + v · (마지막 입력 뒤 지난 시간 + h)",
                  "Position h ms ahead:  x + v · (elapsed + h)"),
            ],
            LiveFormulas = () => {
                double a = Lead.Alpha, b = Math.Round(Lead.Beta, 3);
                int still = MathParams.Current.LeadStillMs;
                return [
                    T("예측과 오차:  예측 = x + v·dt,   r = z − 예측",
                      "Predict & residual:  guess = x + v·dt,   r = z − guess"),
                    L.PF("위치·속도 갱신:  x ← 예측 + {0}·r,   v ← v + ({1} ÷ dt)·r   [β = α² ÷ (2 − α)]",
                         "Update:  x ← guess + {0}·r,   v ← v + ({1} ÷ dt)·r   [β = α² ÷ (2 − α)]",
                         Plain(a), Plain(b)),
                    L.PF("h ms 뒤 위치:  x + v · (지난 시간 + h)   [멈춤 판정 {0} ms]",
                         "Position h ms ahead:  x + v · (elapsed + h)   [still timeout {0} ms]",
                         still),
                ];
            },
            Vars = [
                T("α를 바꾸면 Benedict-Bordner 최적 쌍 β = α² ÷ (2 − α)가 자동으로 맞춰져요. 멈춤 판정 시간을 넘기거나 방향을 반대로 돌리면 즉시 예측을 멈춰요.",
                  "Changing α updates the Benedict-Bordner optimal pair β = α² ÷ (2 − α) automatically. Stops immediately after the still timeout or on direction reversal."),
            ],
            Current = () => {
                bool seek = AppState.Settings.Get(AppSettings.LeadSeek);
                bool scroll = AppState.Settings.Get(AppSettings.LeadScroll);
                string seekWord = seek ? T("켬", "on") : T("끔", "off");
                string scrollWord = scroll ? T("켬", "on") : T("끔", "off");
                return L.PF("지금 설정: 재생바 {0} · 스크롤 {1} · α={2} · β≈{3} · 멈춤 {4} ms",
                    "Now: seek {0} · scroll {1} · α={2} · β≈{3} · still {4} ms",
                    seekWord, scrollWord, Plain(Lead.Alpha), Plain(Math.Round(Lead.Beta, 3)), MathParams.Current.LeadStillMs);
            },
            Tune = [AppSettings.MathLeadAlpha, AppSettings.MathLeadStillMs],
            Links = [
                (T("재생바 미리 읽기 설정", "Seek-bar read-ahead setting"), "large.cache", AppSettings.LeadSeek.Key),
                (T("앨범 스크롤 미리 읽기 설정", "Scroll read-ahead setting"), "browse.speed", AppSettings.LeadScroll.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "알파 베타", "α-β", "칼만", "예측", "스크롤", "재생바", "math", "formula", "alpha-beta", "Kalman"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("남은 메모리 추세 예측 — 홀트(Holt) 평활", "Free memory trend forecast — Holt's linear smoothing"),
            About = [
                T("영상을 재생하는 동안 1초마다 남은 메모리(M)의 수준(L)과 줄어드는 속도(b)를 매끄럽게 추적해, 안전선까지 남은 시간이 미리 불러 둔 시간보다 짧아지면 재생 중인 영상 메모리를 보호해요.",
                  "Smooths free memory level (L) and rate of change (b) every second while playing; if time to the safety line is shorter than the read-ahead buffer, video memory is held."),
            ],
            Formulas = [
                T("수준:  L = α·M + (1 − α)·(L′ + b′)   [α = 0.5]",
                  "Level:  L = α·M + (1 − α)·(L′ + b′)   [α = 0.5]"),
                T("추세:  b = β·(L − L′) + (1 − β)·b′   [β = 0.3]",
                  "Trend:  b = β·(L − L′) + (1 − β)·b′   [β = 0.3]"),
                T("안전선까지 남은 시간:  t = (L − 안전선) ÷ (−b)   (b < 0일 때)",
                  "Seconds to safety line:  t = (L − safety) ÷ (−b)   (when b < 0)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("수준:  L = {0}·M + {1}·(L′ + b′)",
                         "Level:  L = {0}·M + {1}·(L′ + b′)",
                         Plain(m.HoltAlpha), Plain(Math.Round(1 - m.HoltAlpha, 3))),
                    L.PF("추세:  b = {0}·(L − L′) + {1}·b′",
                         "Trend:  b = {0}·(L − L′) + {1}·b′",
                         Plain(m.HoltBeta), Plain(Math.Round(1 - m.HoltBeta, 3))),
                    L.PF("안전선까지 남은 시간:  t = (L − 안전선) ÷ (−b)   [최대 보호 {0}]",
                         "Seconds to safety line:  t = (L − safety) ÷ (−b)   [max hold {0}]",
                         MbAndGb(m.HoltMaxMb)),
                ];
            },
            Vars = [
                T("영상을 멈추거나 창을 닫으면 즉시 보호를 풀어요.",
                  "Released immediately when playback pauses or closes."),
            ],
            Current = () => {
                bool on = AppState.Settings.Get(AppSettings.MemoryHoldOn);
                int mb = AppState.Settings.Get(AppSettings.MemorySafety);
                var m = MathParams.Current;
                string onWord = on ? T("켬", "on") : T("끔", "off");
                return L.PF("지금 설정: 보호 {0} · 안전선 {1} · α={2} · β={3} · 최대 {4}",
                    "Now: hold {0} · safety {1} · α={2} · β={3} · max {4}",
                    onWord, MbAndGb(mb), Plain(m.HoltAlpha), Plain(m.HoltBeta), MbAndGb(m.HoltMaxMb));
            },
            Tune = [AppSettings.MathHoltAlpha, AppSettings.MathHoltBeta, AppSettings.MathHoltMaxMb],
            Links = [
                (T("원래 설정으로 이동 (메모리 보호)", "Go to setting (Memory hold)"), "large.cache", AppSettings.MemoryHoldOn.Key),
                (T("안전선 MB 설정", "Safety line setting"), "large.cache", AppSettings.MemorySafety.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "홀트", "Holt", "평활", "메모리", "추세", "예측", "math", "formula", "memory"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("하드 기다림 · 깨우기 학습 — RFC 6298", "Drive wait & wake-up learning — RFC 6298"),
            About = [
                T("외장하드나 네트워크 드라이브마다 영상을 기다리게 한 시간(R)을 기억해 두고, 느리거나 들쭉날쭉한 하드일수록 더 넉넉히 미리 불러 둬요.",
                  "Learns how long each drive keeps playback waiting (R), reading further ahead on slower or more variable drives."),
            ],
            Formulas = [
                T("변동·평균 갱신:  RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|,   SRTT = ⅞·SRTT + ⅛·R",
                  "Update:  RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|,   SRTT = ⅞·SRTT + ⅛·R"),
                T("미리 읽을 시간:  SRTT + 4·RTTVAR",
                  "Read-ahead seconds:  SRTT + 4·RTTVAR"),
                T("일시정지 중 미리 읽기:  max(설정 초, 2 × 하드 깨우기 시간)",
                  "Read-ahead while paused:  max(setting seconds, 2 × drive wake time)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("변동·평균 갱신:  RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|,   SRTT = ⅞·SRTT + ⅛·R",
                      "Update:  RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|,   SRTT = ⅞·SRTT + ⅛·R"),
                    L.PF("미리 읽을 시간:  SRTT + {0}·RTTVAR",
                         "Read-ahead seconds:  SRTT + {0}·RTTVAR",
                         Plain(m.DriveK)),
                    L.PF("일시정지 중 미리 읽기:  max(설정 초, {0} × 하드 깨우기 시간)   [깨우기 감소 {1}]",
                         "Read-ahead while paused:  max(setting seconds, {0} × drive wake time)   [wake decay {1}]",
                         Plain(m.DriveWakeMult), Plain(m.DriveWakeDecay)),
                ];
            },
            Vars = [
                T("깨우기 시간(Wake)은 쉰 뒤 더 오래 걸리면 즉시 올리고, 1분 이상 쉰 뒤 짧으면 감소 비율만큼 줄여 학습해요. 드라이브별 볼륨 일련번호로 구분해 C:에 기록해요.",
                  "Wake time rises immediately on a longer wait after rest and decays by the wake decay ratio after rests of 1+ minute, tracked per drive volume serial."),
            ],
            Current = () => {
                bool on = AppState.Settings.Get(AppSettings.AheadWhilePaused);
                int sec = AppState.Settings.Get(AppSettings.PausedAheadSeconds);
                var m = MathParams.Current;
                string onWord = on ? T("켬", "on") : T("끔", "off");
                return L.PF("지금 설정: 일시정지 미리 읽기 {0} · 최소 {1} · K={2} · 깨우기 ×{3} · 감소 {4}",
                    "Now: paused read-ahead {0} · min {1} · K={2} · wake ×{3} · decay {4}",
                    onWord, Seconds(sec), Plain(m.DriveK), Plain(m.DriveWakeMult), Plain(m.DriveWakeDecay));
            },
            Tune = [AppSettings.MathDriveK, AppSettings.MathDriveWakeMult, AppSettings.MathDriveWakeDecay],
            Links = [
                (T("원래 설정으로 이동 (일시정지 미리 읽기)", "Go to setting (Read-ahead while paused)"), "large.cache", AppSettings.AheadWhilePaused.Key),
                (T("최소 초 설정", "Minimum seconds setting"), "large.cache", AppSettings.PausedAheadSeconds.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "RFC 6298", "하드", "깨우기", "절전", "미리 읽기", "SRTT", "math", "formula", "drive", "wake"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("큰 옮기기 하드 식히기 — 뉴턴 냉각 식과 가열 어림", "Drive cooling during transfers — Newton's law of cooling"),
            About = [
                T("다른 드라이브로 대용량 파일을 옮길 때, 파일과 파일 사이에서만 하드가 목표 온도까지 식는 데 필요한 시간을 뉴턴 냉각 식으로 계산해 쉬어요.",
                  "During large cross-drive transfers, rests only between files for the duration computed by Newton's law of cooling."),
                T("Windows에서 실제 온도를 못 읽는 USB 외장하드는 전송 시간과 전송량으로 온도를 어림해요.",
                  "For USB external drives that do not expose a temperature sensor, temperature is estimated from active time and transferred bytes."),
            ],
            Formulas = [
                T("쉴 시간 (뉴턴 냉각 식):  t = τ × ln((T_지금 − 25) ÷ (T_목표 − 25))   [1~60분 범위]",
                  "Rest time (Newton's law):  t = τ × ln((T_now − 25) ÷ (T_target − 25))   [clamped 1–60 min]"),
                T("쉬는 동안 냉각 어림:  T ← 25 + (T − 25) × e^(−Δt ÷ τ)",
                  "Idle cooling estimate:  T ← 25 + (T − 25) × e^(−Δt ÷ τ)"),
                T("전송 중 가열 어림:  Δt_유효 = 0.5 × 실제시간 + 0.5 × (전송량 ÷ 6 GB/분)",
                  "Active heating time:  Δt_eff = 0.5 × active_min + 0.5 × (bytes ÷ 6 GB/min)"),
                T("T ← 60 + (T − 60) × e^(−Δt_유효 ÷ (0.75·τ))   [방 온도 25°C, 연속 부하 평형 60°C]",
                  "T ← 60 + (T − 60) × e^(−Δt_eff ÷ (0.75·τ))   [room 25°C, sustained equilibrium 60°C]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("쉴 시간 (뉴턴 냉각 식):  t = τ × ln((T_지금 − {0}) ÷ (T_목표 − {0}))   [1~60분 범위]",
                         "Rest time (Newton's law):  t = τ × ln((T_now − {0}) ÷ (T_target − {0}))   [clamped 1–60 min]",
                         m.CoolRoomTemp),
                    L.PF("쉬는 동안 냉각 어림:  T ← {0} + (T − {0}) × e^(−Δt ÷ τ)",
                         "Idle cooling estimate:  T ← {0} + (T − {0}) × e^(−Δt ÷ τ)",
                         m.CoolRoomTemp),
                    L.PF("전송 중 가열 어림:  Δt_유효 = 0.5 × 실제시간 + 0.5 × (전송량 ÷ {0} GB/분)",
                         "Active heating time:  Δt_eff = 0.5 × active_min + 0.5 × (bytes ÷ {0} GB/min)",
                         Plain(m.CoolBaseGbMin)),
                    L.PF("T ← {0} + (T − {0}) × e^(−Δt_유효 ÷ (0.75·τ))   [방 온도 {1}°C, 평형 {0}°C]",
                         "T ← {0} + (T − {0}) × e^(−Δt_eff ÷ (0.75·τ))   [room {1}°C, equilibrium {0}°C]",
                         m.CoolEqTemp, m.CoolRoomTemp),
                ];
            },
            Vars = [
                T("τ는 하드가 식는 시간 상수(분)예요. 실제 온도 센서가 있고 하드 자체 경고 온도가 더 낮으면 (경고 온도 − 3°C)도 함께 지켜요.",
                  "τ is the cooling time constant (minutes). When a real sensor reports a lower warning temperature, (warning − 3°C) is also respected."),
            ],
            Current = () => {
                bool on = AppState.Settings.Get(AppSettings.CoolDrive);
                int start = AppState.Settings.Get(AppSettings.CoolStartTemp);
                int target = AppState.Settings.Get(AppSettings.CoolTargetTemp);
                int tau = AppState.Settings.Get(AppSettings.CoolTauMinutes);
                var m = MathParams.Current;
                double applied = AlbumPlayer.Files.DriveCooler.CoolingTarget(target, m.CoolRoomTemp, start);
                double restMin = Math.Clamp(AlbumPlayer.Files.DriveCooler.NewtonRestMinutes(start, applied, m.CoolRoomTemp, tau), 1, 60);
                string onWord = on ? T("켬", "on") : T("끔", "off");
                return L.PF("지금 설정: {0} · {1}°C→{2}°C · τ={3}분 · 방 {4}°C · 평형 {5}°C · 기준 {6} GB/분 (예상 휴식 약 {7}분)",
                    "Now: {0} · {1}°C→{2}°C · τ={3} min · room {4}°C · eq {5}°C · base {6} GB/min (~{7} min rest)",
                    onWord, start, applied, tau, m.CoolRoomTemp, Math.Max(m.CoolRoomTemp + 5, m.CoolEqTemp), Plain(m.CoolBaseGbMin), Plain(Math.Round(restMin, 1)))
                    + (target != applied ? L.PF(" · 입력한 {0}°C를 방 온도와 쉬기 시작할 온도 사이로 조정했어요.", " · The entered {0}°C is adjusted to stay between room and trigger temperatures.", target) : "");
            },
            Tune = [AppSettings.MathCoolRoomTemp, AppSettings.MathCoolEqTemp, AppSettings.MathCoolBaseGbMin],
            Links = [
                (T("원래 설정으로 이동 (하드 식히기)", "Go to setting (Drive cooling)"), "queue.cool", AppSettings.CoolDrive.Key),
                (T("시간 상수 τ 설정", "Time constant τ setting"), "queue.cool", AppSettings.CoolTauMinutes.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "뉴턴", "냉각", "식히기", "온도", "외장하드", "가열", "ln", "exp", "math", "formula", "Newton", "cooling"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("썸네일 캐시 교체 — GDSF (빈도·크기·노화)", "Thumbnail cache eviction — GDSF (frequency, size & aging)"),
            About = [
                T("C: 디스크 썸네일 캐시와 메모리(RAM) 썸네일 캐시가 한도에 닿으면, 단순 오래된 순 대신 자주 본 정도(fᵢ)와 파일 크기(s_KB), 노화 시계(L)를 함께 계산해 우선순위가 가장 낮은 썸네일부터 비워요.",
                  "When disk or RAM thumbnail caches reach their limit, evicts the lowest-priority item using access frequency (fᵢ), size in KB (s_KB), and an aging clock (L) instead of plain LRU."),
            ],
            Formulas = [
                T("우선순위:  H(i) = L + fᵢ^α ÷ max(s_KB, 1)^β",
                  "Priority:  H(i) = L + fᵢ^α ÷ max(s_KB, 1)^β"),
                T("노화 시계:  항목을 비울 때마다 L ← 방출된 항목의 H(i)   [메모리 조회는 2초 간격으로만 fᵢ 증가]",
                  "Aging clock:  on eviction, L ← evicted item's H(i)   [RAM hits throttled to once per 2 s]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("우선순위:  H(i) = L + fᵢ^{0} ÷ max(s_KB, 1)^{1}",
                         "Priority:  H(i) = L + fᵢ^{0} ÷ max(s_KB, 1)^{1}",
                         Plain(m.GdsfAlpha), Plain(m.GdsfBeta)),
                    T("노화 시계:  항목을 비울 때마다 L ← 방출된 항목의 H(i)   [현재 화면에 보이는 썸네일은 보호]",
                      "Aging clock:  on eviction, L ← evicted item's H(i)   [on-screen thumbnails are protected]"),
                ];
            },
            Vars = [
                T("α가 클수록 자주 열어 보는 폴더의 썸네일이 오래 남고, β가 클수록 용량이 작은 썸네일을 더 많이 남겨 캐시 적중률을 높여요.",
                  "Higher α favors frequently viewed folders; higher β keeps more small thumbnails to maximize hit rate."),
            ],
            Current = () => {
                var m = MathParams.Current;
                int diskMb = AppState.Settings.Get(AppSettings.TileCacheMb);
                return L.PF("지금 수치: α={0} · β={1} · 디스크 캐시 한도 {2}",
                    "Current: α={0} · β={1} · disk cache limit {2}",
                    Plain(m.GdsfAlpha), Plain(m.GdsfBeta), MbAndGb(diskMb));
            },
            Tune = [AppSettings.MathGdsfAlpha, AppSettings.MathGdsfBeta],
            Links = [(T("원래 설정으로 이동 (썸네일 보관 용량)", "Go to setting (Thumbnail cache size)"), "browse.speed", AppSettings.TileCacheMb.Key)],
            SearchTags = ["계산식", "수학", "공식", "GDSF", "썸네일", "캐시", "방출", "노화", "math", "formula", "thumbnail", "cache", "eviction"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("적응형 썸네일 RAM 캐시 한도", "Adaptive thumbnail RAM cache limit"),
            About = [
                T("썸네일 메모리 한도를 고정값 대신 컴퓨터의 여유 메모리 지수이동평균(F̂)에 맞춰 자동으로 조절해요. 뷰어창에서 영상을 트는 동안에는 양보 비율(k_play)을 곱해 영상 쪽에 메모리를 양보해요.",
                  "Dynamically scales the in-memory thumbnail cache limit based on smoothed free RAM (F̂), and yields memory by k_play while a video is playing."),
            ],
            Formulas = [
                T("한도:  M_limit = (M_min + (M_max − M_min) · clamp((F̂ − 1GB) ÷ (4GB − 1GB), 0, 1)) × k_play",
                  "Limit:  M_limit = (M_min + (M_max − M_min) · clamp((F̂ − 1GB) ÷ (4GB − 1GB), 0, 1)) × k_play"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                int lo = Math.Min(m.TileRamMinMb, m.TileRamMaxMb);
                int hi = Math.Max(m.TileRamMinMb, m.TileRamMaxMb);
                return [
                    L.PF("한도:  M_limit = ({0} MB + ({1} − {0}) · clamp((F̂ − 1GB) ÷ 3GB, 0, 1)) × (재생 중 {2}, 평상시 1.0)",
                         "Limit:  M_limit = ({0} MB + ({1} − {0}) · clamp((F̂ − 1GB) ÷ 3GB, 0, 1)) × (playing {2}, idle 1.0)",
                         lo, hi, Plain(m.TileRamPlayYield)),
                ];
            },
            Vars = [
                T("여유 메모리가 1GB 이하면 최소 한도(M_min), 4GB 이상이면 최대 한도(M_max)를 쓰고, 그 사이는 선형으로 늘려요.",
                  "Uses M_min at ≤1 GB free RAM, M_max at ≥4 GB free RAM, and interpolates linearly in between."),
            ],
            Current = () => {
                var m = MathParams.Current;
                long curMb = (long)Math.Round(AlbumPlayer.Media.TileRamLimit.CurrentBytes() / (1024.0 * 1024.0));
                double freeGb = Math.Round(AlbumPlayer.Media.TileRamLimit.FreeEmaBytes / (1024.0 * 1024.0 * 1024.0), 1);
                return L.PF("지금 수치: 최소 {0} MB · 최대 {1} MB · 재생 양보 ×{2} · 현재 한도 {3} MB (여유 약 {4} GB)",
                    "Current: min {0} MB · max {1} MB · play yield ×{2} · active limit {3} MB (~{4} GB free)",
                    Math.Min(m.TileRamMinMb, m.TileRamMaxMb), Math.Max(m.TileRamMinMb, m.TileRamMaxMb), Plain(m.TileRamPlayYield), curMb, Plain(freeGb))
                    + (m.TileRamMinMb > m.TileRamMaxMb ? T(" · 작은 값을 최소로 적용했어요.", " · The lower number is used as the minimum.") : "");
            },
            Tune = [AppSettings.MathTileRamMinMb, AppSettings.MathTileRamMaxMb, AppSettings.MathTileRamPlayYield],
            Links = [(T("원래 설정으로 이동 (썸네일 보관 용량)", "Go to setting (Thumbnail cache size)"), "browse.speed", AppSettings.TileCacheMb.Key)],
            SearchTags = ["계산식", "수학", "공식", "적응형", "메모리", "RAM", "썸네일", "한도", "양보", "math", "formula", "adaptive", "thumbnail"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("다중 창 리드어헤드 메모리 워터필링 배분", "Multi-window read-ahead memory water-filling"),
            About = [
                T("뷰어창이 여러 개 열렸을 때 미리 읽기 메모리를 똑같이 1/N으로 나누지 않고, 비트레이트가 높거나 느린 외장하드에 있는 영상과 현재 보고 있는 창에 우선 배분하고 남는 몫을 다른 창에 나눠 줘요.",
                  "Instead of splitting read-ahead memory equally (1/N) across viewer windows, allocates the pool by each video's bitrate demand, drive wait risk, and active-window boost using water-filling."),
            ],
            Formulas = [
                T("가용 풀:  M_pool = min(1 GB, 여유 메모리 ÷ FreeShare)",
                  "Pool:  M_pool = min(1 GB, free RAM ÷ FreeShare)"),
                T("창 필요량 · 위험 가중치:  Dᵢ = Bᵢ · Tᵢ · 1.5,   pᵢ = (1 + DriveWaits(kᵢ)) × (W_focus if 활성 else 1)",
                  "Demand & risk weight:  Dᵢ = Bᵢ · Tᵢ · 1.5,   pᵢ = (1 + DriveWaits(kᵢ)) × (W_focus if active else 1)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("가용 풀:  M_pool = min(1 GB, 여유 메모리 ÷ {0})",
                         "Pool:  M_pool = min(1 GB, free RAM ÷ {0})",
                         m.ReadAheadFreeShare),
                    T("앞으로 읽을 양 = max(150 MiB, 초당 바이트 × 초 × 1.5). 뒤로 읽기를 켜면 max(50 MiB, 초당 바이트 × 초 × 1.25)도 더해요.",
                      "Forward demand = max(150 MiB, bytes/s × seconds × 1.5). If enabled, add max(50 MiB, bytes/s × seconds × 1.25) for backward reading."),
                    L.PF("가중치 pᵢ = (1 + 드라이브 대기초) × (활성 창이면 {0}, 나머지는 1)",
                         "Weight pᵢ = (1 + drive wait s) × ({0} if active else 1)",
                         Plain(m.ReadAheadFocusBoost)),
                ];
            },
            Vars = [
                T("저용량 영상이 자기 필요량(Dᵢ)을 채우고 남긴 메모리는 고비트레이트·느린 하드 창으로 자동 재분배돼요.",
                  "Any memory left unused by a low-bitrate window is automatically redistributed to high-bitrate or slow-drive windows."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 여유 메모리 1/{0} 한도 · 활성 창 우선 ×{1}",
                    "Current: free RAM 1/{0} cap · active window ×{1}",
                    m.ReadAheadFreeShare, Plain(m.ReadAheadFocusBoost));
            },
            Tune = [AppSettings.MathReadAheadFreeShare, AppSettings.MathReadAheadFocusBoost],
            Links = [(T("원래 설정으로 이동 (미리 읽기·메모리)", "Go to setting (Read-ahead & memory)"), "large.cache", AppSettings.AheadWhilePaused.Key)],
            SearchTags = ["계산식", "수학", "공식", "리드어헤드", "미리 읽기", "워터필링", "다중 창", "메모리", "math", "formula", "read-ahead", "water-filling"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("재생바 미리보기 메모리 · 근접도·최신성 캐시 교체", "Seek-bar preview memory & proximity-recency eviction"),
            About = [
                T("재생바 위에 마우스를 올렸을 때 띄우는 미리보기 그림의 최대 메모리를 계산하고, 보관 한도를 넘으면 현재 커서 위치와의 거리·최근 확인 시각 점수가 가장 낮은 장면부터 비워요.",
                  "Estimates max memory for seek-bar preview thumbnails and, when full, evicts the cached frame with the lowest cursor-proximity and recency score."),
            ],
            Formulas = [
                T("메모리(바이트) = 48장 × (가로 × 화면배율) × (세로 × 화면배율) × 4바이트",
                  "Memory (bytes) = 48 pictures × (width × scale) × (height × scale) × 4 bytes"),
                T("보관 가치:  V(tᵢ) = 1 ÷ (1 + |tᵢ − t_cursor| ÷ (r · D)) + w_r · e^(−Δτᵢ ÷ 30)",
                  "Retention score:  V(tᵢ) = 1 ÷ (1 + |tᵢ − t_cursor| ÷ (r · D)) + w_r · e^(−Δτᵢ ÷ 30)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("메모리(바이트) = {0}장 × (가로 × 화면배율) × (세로 × 화면배율) × 4바이트",
                         "Memory (bytes) = {0} pictures × (width × scale) × (height × scale) × 4 bytes",
                         m.SeekPreviewsKept),
                    L.PF("보관 가치:  V(tᵢ) = 1 ÷ (1 + |tᵢ − t_cursor| ÷ ({0} · D)) + {1} · e^(−Δτᵢ ÷ 30)",
                         "Retention score:  V(tᵢ) = 1 ÷ (1 + |tᵢ − t_cursor| ÷ ({0} · D)) + {1} · e^(−Δτᵢ ÷ 30)",
                         Plain(m.PreviewDistRatio), Plain(m.PreviewRecencyWeight)),
                ];
            },
            Vars = [
                T("D는 영상 전체 길이, Δτᵢ는 그 장면을 마지막으로 본 뒤 지난 시간(초)이에요. 커서 주변 장면을 오래 남겨 재생바를 앞뒤로 훑을 때 즉시 떠요.",
                  "D is video duration and Δτᵢ is seconds since last viewed. Keeps frames near the cursor so scrubbing back and forth shows instantly."),
            ],
            Current = () => {
                int w = AppState.Settings.Get(AppSettings.SeekPreviewWidth);
                var m = MathParams.Current;
                string mbEst = Plain(Math.Round(m.SeekPreviewsKept * (double)w * Math.Round(w * 9 / 16.0) * 4 / (1024 * 1024)));
                return L.PF("지금 설정: 가로 {0}px · 최대 {1}장 (약 {2} MB) · 거리 비율 r={3} · 최신성 w_r={4}",
                    "Now: {0} px wide · max {1} frames (~{2} MB) · dist ratio r={3} · recency w_r={4}",
                    w, m.SeekPreviewsKept, mbEst, Plain(m.PreviewDistRatio), Plain(m.PreviewRecencyWeight));
            },
            Tune = [AppSettings.MathSeekPreviewsKept, AppSettings.MathPreviewDistRatio, AppSettings.MathPreviewRecencyWeight],
            Links = [(T("원래 설정으로 이동 (재생바 미리보기 크기)", "Go to setting (Seek-bar preview size)"), "large.cache", AppSettings.SeekPreviewWidth.Key)],
            SearchTags = ["계산식", "수학", "공식", "미리보기", "메모리", "재생바", "근접도", "최신성", "캐시", "math", "formula", "preview", "memory", "proximity"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("드라이브별 동시 읽기 개수 자동 학습 (처리량 기울기 · 리틀의 법칙)", "Per-drive read concurrency learning (throughput slope & Little's law)"),
            About = [
                T("드라이브 일련번호마다 실제 읽기 처리량 T(N)과 평균 응답 시간 W를 학습해, SSD는 병렬도를 높이고 HDD·외장하드는 헤드 탐색이 밀리지 않는 지점에 자동으로 맞춰요.",
                  "Learns per-drive throughput T(N) and mean latency W by volume serial, raising concurrency on SSDs while keeping HDDs/external drives below seek-contention saturation."),
            ],
            Formulas = [
                T("리틀의 법칙 처리량:  T(N) = L̄ ÷ W̄   [최소 12건 누적 후 판정]",
                  "Little's law throughput:  T(N) = L̄ ÷ W̄   [evaluated after ≥ 12 samples]"),
                T("증가 조건:  (T(N) − T(N−1)) ÷ T(N−1) ≥ MinGain  AND  W̄ ≤ 1.45·W_min  ⇒  N ← min(N + 1, N_max)",
                  "Step up:  (T(N) − T(N−1)) ÷ T(N−1) ≥ MinGain  AND  W̄ ≤ 1.45·W_min  ⇒  N ← min(N + 1, N_max)"),
                T("감소 조건:  처리량 정체 또는 지연 증가  ⇒  N ← max(1, N − 1)   [영상 재생 중 해당 드라이브 즉시 N = 1 양보]",
                  "Step down:  flat throughput or rising latency  ⇒  N ← max(1, N − 1)   [yields to N = 1 while video plays on that drive]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("리틀의 법칙 처리량:  T(N) = L̄ ÷ W̄   [최소 12건 누적 · 깨우기 지연 샘플 제외]",
                      "Little's law throughput:  T(N) = L̄ ÷ W̄   [≥ 12 samples · wake spikes excluded]"),
                    L.PF("증가:  처리량 +{0}% 이상 & 지연 안정  ⇒  N+1   [HDD 최대 {1}, SSD 최대 {2}]",
                         "Step up:  throughput +{0}% & stable latency  ⇒  N+1   [HDD max {1}, SSD max {2}]",
                         Plain(Math.Round(m.DiskConcMinGain * 100, 1)), m.DiskConcMaxHdd, m.DiskConcMaxSsd),
                    T("안전장치:  해당 드라이브에서 영상 재생 중이면 즉시 N = 1 양보",
                      "Safety:  immediately yields to N = 1 whenever a video plays on that drive"),
                ];
            },
            Vars = [
                T("썸네일 원본 읽기(SlowLane)와 비슷한 사진 해시 읽기(Readers)에 적용되며, 학습된 N은 드라이브 일련번호별로 저장돼 다음 실행에도 이어져요.",
                  "Applies to original thumbnail reads (SlowLane) and similar-photo hashing (Readers); learned N is persisted per volume serial across runs."),
            ],
            Current = () => {
                var m = MathParams.Current;
                var (concDrives, _, _) = DriveWaits.LearnedSummary();
                return L.PF("지금 수치: HDD 최대 {0} · SSD 최대 {1} · 최소 개선 {2}% · 학습된 드라이브 {3}개",
                    "Current: HDD max {0} · SSD max {1} · min gain {2}% · learned drives {3}",
                    m.DiskConcMaxHdd, m.DiskConcMaxSsd, Plain(Math.Round(m.DiskConcMinGain * 100, 1)), concDrives);
            },
            Tune = [AppSettings.MathDiskConcMaxHdd, AppSettings.MathDiskConcMaxSsd, AppSettings.MathDiskConcMinGain],
            Links = [(T("원래 설정으로 이동 (하드 대기·미리 읽기)", "Go to setting (Drive read-ahead)"), "large.cache", AppSettings.AheadWhilePaused.Key)],
            SearchTags = ["계산식", "수학", "공식", "동시 읽기", "병렬", "리틀의 법칙", "처리량", "SSD", "HDD", "외장하드", "math", "formula", "concurrency", "Little"],
        });

        AddFormula(drive, new FormulaSpec {
            Title = T("외장하드 절전 직전 다음 영상 선제 읽기 (절전 시점 학습)", "Pre-sleep next-video preload & drive sleep-time learning"),
            About = [
                T("드라이브가 유휴 시간 Δt 뒤에 깨어나는지(R ≥ max(2초, 0.6·Wake)) 관찰해 절전 시점(SleepEst)을 학습하고, HDD·외장하드가 잠들기 직전이나 현재 영상 종료 15초 전에 다음 영상 앞부분을 OS 캐시에 파일당 딱 한 번만 미리 읽어요.",
                  "Learns each drive's idle-to-sleep time (SleepEst) from post-idle read waits, then preloads the next same-drive video's head into the OS cache strictly once per file right before sleep or 15 s before end."),
            ],
            Formulas = [
                T("절전 시점 학습:  R ≥ max(2.0초, 0.6·Wake) ⇒ SleepEst 하향 보정,   R < 0.5초 ⇒ 하한 상향",
                  "Sleep-time learning:  R ≥ max(2.0 s, 0.6·Wake) ⇒ lower SleepEst,   R < 0.5 s ⇒ raise lower bound"),
                T("선제 읽기 시점:  ① 종료 15초 전  또는  ② 유휴 경과 ≥ SleepEst × r_sleep   [HDD·외장 한정, 파일당 1회]",
                  "Preload trigger:  (1) 15 s before end  or  (2) idle ≥ SleepEst × r_sleep   [HDD/external only, once per file]"),
                T("읽는 범위:  앞부분 NextVideoPreload MB  (+ MP4·MOV·M4V는 끝부분 2 MB 메타데이터)",
                  "Bytes read:  first NextVideoPreload MB  (+ final 2 MB moov metadata for MP4/MOV/M4V)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("절전 시점 학습:  R ≥ max(2.0초, 0.6·Wake) ⇒ SleepEst 하향,   R < 0.5초 ⇒ 하한 상향",
                      "Sleep-time learning:  R ≥ max(2.0 s, 0.6·Wake) ⇒ lower SleepEst,   R < 0.5 s ⇒ raise lower bound"),
                    L.PF("선제 읽기 시점:  종료 15초 전  또는  유휴 ≥ SleepEst × {0}   [파일당 1회, 절전 방해 없음]",
                         "Preload trigger:  15 s before end  or  idle ≥ SleepEst × {0}   [once per file, never blocks sleep]",
                         Plain(m.SleepPreloadRatio)),
                    L.PF("읽는 크기:  앞부분 {0} MB  (+ MP4·MOV·M4V 끝부분 2 MB)",
                         "Preload size:  head {0} MB  (+ 2 MB tail for MP4/MOV/M4V)",
                         m.NextVideoPreloadMb),
                ];
            },
            Vars = [
                T("초기 절전 예상 시간은 180초예요. 파일당 딱 1회만 읽고 멈추므로 외장하드의 자연스러운 절전을 방해하지 않아요. 크기를 0 MB로 두면 기능을 꺼요.",
                  "Starts at 180 s default sleep estimate. Reads strictly once per file so the drive can sleep normally afterwards. Set size to 0 MB to disable."),
            ],
            Current = () => {
                var m = MathParams.Current;
                var (_, sleepDrives, minSleep) = DriveWaits.LearnedSummary();
                string sizeText = m.NextVideoPreloadMb > 0 ? m.NextVideoPreloadMb + " MB" : T("끔", "off");
                return L.PF("지금 수치: 시점 비율 {0} · 크기 {1} · 학습된 드라이브 {2}개 (최단 절전 추정 {3}초)",
                    "Current: ratio {0} · size {1} · learned drives {2} (shortest est. {3} s)",
                    Plain(m.SleepPreloadRatio), sizeText, sleepDrives, Plain(Math.Round(minSleep)));
            },
            Tune = [AppSettings.MathSleepPreloadRatio, AppSettings.MathNextVideoPreloadMb],
            Links = [(T("원래 설정으로 이동 (하드 깨우기·미리 읽기)", "Go to setting (Wake drive & read-ahead)"), "large.cache", AppSettings.WakeOnMouse.Key)],
            SearchTags = ["계산식", "수학", "공식", "절전", "외장하드", "선제 읽기", "다음 영상", "스핀다운", "moov", "math", "formula", "sleep", "preload"],
        });

        // ----- 4. Similar photos & faces -----
        AddFormula(search, new FormulaSpec {
            Title = T("비슷한 사진 지문(pHash · 2D DCT)과 해밍 거리", "Similar photos fingerprint (pHash · 2D DCT) & Hamming distance"),
            About = [
                T("사진을 32×32 흑백 격자로 줄인 뒤 2차원 코사인 변환(DCT)의 저주파 8×8 성분으로 64비트 지문을 만들고, 두 지문이 몇 비트 다른지(해밍 거리)로 비슷한 사진을 찾아요.",
                  "Shrinks each photo to a 32×32 grayscale grid, computes low-frequency 8×8 2D DCT into a 64-bit fingerprint, and compares bit differences (Hamming distance)."),
            ],
            Formulas = [
                T("밝기:  Y = 0.299·R + 0.587·G + 0.114·B   (32×32 평균)",
                  "Luminance:  Y = 0.299·R + 0.587·G + 0.114·B   (32×32 grid)"),
                T("2D DCT 기저:  c[u, x] = cos((2x + 1) · u · π ÷ 64)   (u = 0..7, x = 0..31)",
                  "2D DCT basis:  c[u, x] = cos((2x + 1) · u · π ÷ 64)   (u = 0..7, x = 0..31)"),
                T("해밍 거리:  d = popcount(hash_A XOR hash_B)   [엄격 ≤ 2, 보통 ≤ 4, 느슨 ≤ 6]",
                  "Hamming distance:  d = popcount(hash_A XOR hash_B)   [strict ≤ 2, normal ≤ 4, loose ≤ 6]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("밝기:  Y = 0.299·R + 0.587·G + 0.114·B   (32×32 평균)",
                      "Luminance:  Y = 0.299·R + 0.587·G + 0.114·B   (32×32 grid)"),
                    T("2D DCT 기저:  c[u, x] = cos((2x + 1) · u · π ÷ 64)   (u = 0..7, x = 0..31)",
                      "2D DCT basis:  c[u, x] = cos((2x + 1) · u · π ÷ 64)   (u = 0..7, x = 0..31)"),
                    L.PF("해밍 거리:  d = popcount(hash_A XOR hash_B)   [엄격 ≤ {0}, 보통 ≤ {1}, 느슨 ≤ {2}, 단색 표준편차 < {3}]",
                         "Hamming distance:  d = popcount(hash_A XOR hash_B)   [strict ≤ {0}, normal ≤ {1}, loose ≤ {2}, flat std < {3}]",
                         m.SimilarStrict, m.SimilarNormal, m.SimilarLoose, Plain(m.SimilarFlatStd)),
                ];
            },
            Vars = [
                T("표준편차가 기준보다 작으면 비슷한 사진에서 빼요. 이전 판에서 저장한 값은 다시 찾을 때 갱신해요. 평균 밝기를 뺀 63개 값을 작은 순서로 놓고, 32번째와 33번째 값의 평균으로 각 비트를 정해요.",
                  "Images below the standard deviation threshold are excluded. Older records update on the next full scan. Each bit compares against the mean of the 32nd and 33rd of 63 sorted AC coefficients."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 엄격 ≤ {0} · 보통 ≤ {1} · 느슨 ≤ {2} · 단색 표준편차 < {3}",
                    "Current: strict ≤ {0} · normal ≤ {1} · loose ≤ {2} · flat std < {3}",
                    m.SimilarStrict, m.SimilarNormal, m.SimilarLoose, Plain(m.SimilarFlatStd))
                    + (m.SimilarStrict > m.SimilarNormal || m.SimilarNormal > m.SimilarLoose
                        ? T(" · 입력한 값을 그대로 써요. 숫자가 클수록 차이를 더 많이 허용해요.", " · Your limits apply as entered. Larger values allow more differences.") : "");
            },
            Tune = [AppSettings.MathSimilarStrict, AppSettings.MathSimilarNormal, AppSettings.MathSimilarLoose, AppSettings.MathSimilarFlatStd],
            Links = [(T("원래 설명으로 이동 (정리하기)", "Go to guide (Tidying up)"), "tidy", null)],
            SearchTags = ["계산식", "수학", "공식", "비슷한 사진", "pHash", "DCT", "해밍", "코사인", "지문", "math", "formula", "Hamming", "similar"],
        });

        AddFormula(search, new FormulaSpec {
            Title = T("얼굴 닮은 정도 — 128차원 코사인 유사도", "Face similarity — 128-D cosine similarity"),
            About = [
                T("SFace 모델이 얼굴마다 뽑은 길이 1의 숫자 128개를 내적(코사인 유사도)해 같은 사람인지 묶어요.",
                  "Computes the dot product (cosine similarity) of two unit-length 128-number SFace vectors to group matching faces."),
            ],
            Formulas = [
                T("유사도 = Σ(i = 1..128) aᵢ · bᵢ   (‖a‖ = ‖b‖ = 1,  1에 가까울수록 같은 사람)",
                  "Similarity = Σ(i = 1..128) aᵢ · bᵢ   (‖a‖ = ‖b‖ = 1, closer to 1 means more alike)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("유사도 = Σ(i = 1..128) aᵢ · bᵢ ≥ {0}   (‖a‖ = ‖b‖ = 1,  1에 가까울수록 같은 사람)",
                         "Similarity = Σ(i = 1..128) aᵢ · bᵢ ≥ {0}   (‖a‖ = ‖b‖ = 1, closer to 1 means more alike)",
                         Plain(m.FaceLikeness)),
                    L.PF("YuNet 검출:  점수 ≥ {0} · 겹침(IoU) > {1} 중복 제거 · 최소 크기 {2}px",
                         "YuNet detection:  score ≥ {0} · NMS IoU > {1} · min face {2} px",
                         Plain(m.FaceMinScore), Plain(m.FaceOverlap), m.FaceMinPx),
                ];
            },
            Vars = [
                T("얼굴 검출(YuNet)은 640×640 입력에서 점수·겹침·최소 크기 기준을 적용해요. 검출 기준 변경은 다음 얼굴 찾기 실행부터 반영되고, 코사인 유사도 기준은 열려 있는 얼굴 창에도 바로 반영돼요.",
                  "Face detection (YuNet) applies score, NMS IoU, and minimum size on 640×640 input. Detection settings apply on the next face scan; cosine similarity updates open Face windows immediately."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 최소 신뢰도 {0} · 겹침(IoU) {1} · 최소 크기 {2}px · 코사인 유사도 {3}",
                    "Current: min score {0} · IoU {1} · min size {2} px · cosine similarity {3}",
                    Plain(m.FaceMinScore), Plain(m.FaceOverlap), m.FaceMinPx, Plain(m.FaceLikeness));
            },
            Tune = [AppSettings.MathFaceMinScore, AppSettings.MathFaceOverlap, AppSettings.MathFaceMinPx, AppSettings.MathFaceLikeness],
            Links = [(T("원래 설명으로 이동 (정리하기)", "Go to guide (Tidying up)"), "tidy", null)],
            SearchTags = ["계산식", "수학", "공식", "얼굴", "코사인", "유사도", "내적", "SFace", "YuNet", "math", "formula", "face", "cosine"],
        });

        AddFormula(search, new FormulaSpec {
            Title = T("검색 결과 관련도 + 지수 반감기 최신성 가중", "Search relevance + exponential half-life recency weight"),
            About = [
                T("앨범창 검색 중 정렬을 [관련도순]으로 고르면, 검색어를 통과한 결과에만 이름·태그 일치 점수와 수정일 기준 지수 반감기 최신성 보너스를 계산해 정렬해요.",
                  "When [Relevance] sort is chosen during an album search, scores only matched items by name/tag match quality and an exponential half-life recency bonus."),
            ],
            Formulas = [
                T("관련도 점수:  Score = (S_match + S_tag) × (1 + w_recency · 2^(−Δt ÷ H))",
                  "Relevance score:  Score = (S_match + S_tag) × (1 + w_recency · 2^(−Δt ÷ H))"),
                T("이름 일치 S_match:  정확 일치 100 > 접두사 70 > 단어 경계 50 > 부분 일치 30",
                  "Name match S_match:  exact 100 > prefix 70 > word boundary 50 > substring 30"),
                T("태그 일치 S_tag:  정확 +40 · 접두사/경계 +25 · 부분 +15   [오프라인·날짜 없음은 감쇠항 0]",
                  "Tag bonus S_tag:  exact +40 · prefix/boundary +25 · substring +15   [offline/no date uses 0 decay]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("관련도 점수:  Score = (S_match + S_tag) × (1 + {0} · 2^(−Δt ÷ {1}일))",
                         "Relevance score:  Score = (S_match + S_tag) × (1 + {0} · 2^(−Δt ÷ {1} d))",
                         Plain(m.SearchRecencyWeight), m.SearchHalfLifeDays),
                    T("이름 일치:  정확 100 > 접두사 70 > 단어 경계 50 > 부분 30   (+ 태그 보너스 최대 +40)",
                      "Name match:  exact 100 > prefix 70 > word boundary 50 > substring 30   (+ tag bonus up to +40)"),
                ];
            },
            Vars = [
                T("Δt는 수정일로부터 지난 일수, H는 최신성 보너스가 절반으로 줄어드는 반감기(일)예요. 전체 목록이 아닌 검색을 통과한 항목에만 계산해 렉이 없어요.",
                  "Δt is days since last modified and H is the half-life in days. Computed strictly on items that passed search matching so typing stays instant."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 반감기 H = {0}일 · 최신성 가중치 w_recency = {1}",
                    "Current: half-life H = {0} days · recency weight w_recency = {1}",
                    m.SearchHalfLifeDays, Plain(m.SearchRecencyWeight));
            },
            Tune = [AppSettings.MathSearchHalfLifeDays, AppSettings.MathSearchRecencyWeight],
            Links = [(T("원래 설명으로 이동 (파일 둘러보기)", "Go to guide (Browsing files)"), "browse.basic", null)],
            SearchTags = ["계산식", "수학", "공식", "검색", "관련도", "반감기", "최신성", "정렬", "math", "formula", "search", "relevance", "half-life"],
        });

        // ----- Automatic thumbnails: choosing scenes and where to cut -----
        AddFormula(auto, new FormulaSpec {
            Title = T("자동 썸네일 장면 점수", "Automatic thumbnail scene score"),
            About = [
                T("후보 장면마다 얼굴, 선명도, 밝기로 점수를 매겨요. conf는 얼굴 찾기(YuNet)가 그 얼굴이 맞다고 보는 정도(0–1), r은 얼굴 높이가 화면 높이에서 차지하는 몫, f는 얼굴이 정면을 보는 정도(1 정면 – 0 옆모습), bright는 밝기 점수예요.",
                  "Each candidate scene is scored for faces, sharpness and brightness. conf is how sure face finding (YuNet) is that it is a face (0–1), r is the share of the screen's height the face takes, f is how much the face looks straight ahead (1 straight – 0 from the side), and bright is the brightness score."),
                T("f는 두 눈과 코의 자리로 재요. 코가 두 눈 가운데에 있으면 1이고, 한쪽 눈 쪽으로 갈수록 작아져요.",
                  "f is measured from where the eyes and the nose are: 1 when the nose is midway between the eyes, smaller as it moves toward one eye."),
            ],
            Formulas = [
                T("얼굴 크기 적합도:  r = faceH ÷ imgH,   sizeFit = 1.0 (0.10 ≤ r ≤ 0.35),  작으면 r ÷ 0.10,  크면 1 − (r − 0.35) ÷ 0.45",
                  "Face size fit:  r = faceH ÷ imgH,   sizeFit = 1.0 (0.10 ≤ r ≤ 0.35),  r ÷ 0.10 if smaller,  1 − (r − 0.35) ÷ 0.45 if larger"),
                T("정면도:  f = 1 − |코 x − 두 눈 가운데 x| ÷ 두 눈 거리   (0보다 작으면 0)",
                  "Facing:  f = 1 − |nose x − middle of the eyes x| ÷ distance between the eyes   (0 at least)"),
                T("얼굴 점수:  faceScore = conf × (0.40 + 0.60 × sizeFit) × (0.40 + 0.60 × f)",
                  "Face score:  faceScore = conf × (0.40 + 0.60 × sizeFit) × (0.40 + 0.60 × f)"),
                T("선명도 점수:  sharp = Var(∇²Y) ÷ (Var(∇²Y) + 250)   [∇²Y = 4Y − 상·하·좌·우]",
                  "Sharpness score:  sharp = Var(∇²Y) ÷ (Var(∇²Y) + 250)   [∇²Y = 4Y − 4-neighbors]"),
                T("최종 점수 (얼굴 있음):  (0.55·faceScore + 0.30·sharp + 0.15·bright) × (0.30 + 0.70·bright)",
                  "Total score (with face):  (0.55·faceScore + 0.30·sharp + 0.15·bright) × (0.30 + 0.70·bright)"),
                T("최종 점수 (얼굴 없음):  (0.65·sharp + 0.35·bright) × (0.30 + 0.70·bright)",
                  "Total score (no face):  (0.65·sharp + 0.35·bright) × (0.30 + 0.70·bright)"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("얼굴 크기 적합도:  r = faceH ÷ imgH,   sizeFit = 1.0 (0.10 ≤ r ≤ 0.35),  작으면 r ÷ 0.10,  크면 1 − (r − 0.35) ÷ 0.45",
                      "Face size fit:  r = faceH ÷ imgH,   sizeFit = 1.0 (0.10 ≤ r ≤ 0.35),  r ÷ 0.10 if smaller,  1 − (r − 0.35) ÷ 0.45 if larger"),
                    T("정면도:  f = 1 − |코 x − 두 눈 가운데 x| ÷ 두 눈 거리   (0보다 작으면 0)",
                      "Facing:  f = 1 − |nose x − middle of the eyes x| ÷ distance between the eyes   (0 at least)"),
                    T("얼굴 점수:  faceScore = conf × (0.40 + 0.60 × sizeFit) × (0.40 + 0.60 × f)",
                      "Face score:  faceScore = conf × (0.40 + 0.60 × sizeFit) × (0.40 + 0.60 × f)"),
                    T("선명도 점수:  sharp = Var(∇²Y) ÷ (Var(∇²Y) + 250)   [∇²Y = 4Y − 상·하·좌·우]",
                      "Sharpness score:  sharp = Var(∇²Y) ÷ (Var(∇²Y) + 250)   [∇²Y = 4Y − 4-neighbors]"),
                    m.AutoWeightFace + m.AutoWeightSharp + m.AutoWeightBright <= 1e-6
                        ? T("최종 점수 (얼굴 있음):  (0.55·faceScore + 0.30·sharp + 0.15·bright) × (0.30 + 0.70·bright)",
                            "Total score (with face):  (0.55·faceScore + 0.30·sharp + 0.15·bright) × (0.30 + 0.70·bright)")
                        : L.PF("최종 점수 (얼굴 있음):  ({0}·faceScore + {1}·sharp + {2}·bright) ÷ 합 × (0.30 + 0.70·bright)",
                         "Total score (with face):  ({0}·faceScore + {1}·sharp + {2}·bright) ÷ sum × (0.30 + 0.70·bright)",
                         Plain(m.AutoWeightFace), Plain(m.AutoWeightSharp), Plain(m.AutoWeightBright)),
                    L.PF("찾는 구간:  영상 길이의 {0}%–{1}% (앞뒤의 제목·자막 화면을 빼요)",
                         "Range searched:  {0}%–{1}% of the video's length (leaving out titles and credits)",
                         m.AutoRangeStart, m.AutoRangeEnd),
                ];
            },
            Vars = [
                T("밝기 점수(bright)는 평균 밝기 40~215에서 1.0이며, 25 미만(너무 어두움)이나 235 초과(하얗게 날아감)는 0.2 이하로 크게 감점해요. 얼굴이 없는 풍경 영상도 선명도와 밝기로 자연스럽게 골라요.",
                  "Brightness score is 1.0 in [40, 215] and drops below 0.2 when mean luminance < 25 or > 235. Videos without faces fall back cleanly to sharpness and brightness."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 가중치 {0}/{1}/{2} · 구간 {3}%–{4}%",
                    "Now: weights {0}/{1}/{2} · range {3}%–{4}%",
                    Plain(m.AutoWeightFace), Plain(m.AutoWeightSharp), Plain(m.AutoWeightBright), m.AutoRangeStart, m.AutoRangeEnd)
                    + (m.AutoWeightFace + m.AutoWeightSharp + m.AutoWeightBright <= 1e-6
                        ? T(" · 모두 0이면 얼굴이 있을 때 0.55/0.30/0.15로 계산해요.", " · All zero uses 0.55/0.30/0.15 for faces.") : "")
                    + (m.AutoWeightSharp + m.AutoWeightBright <= 1e-6 || Math.Abs(m.AutoWeightSharp - 0.30) < 1e-6 && Math.Abs(m.AutoWeightBright - 0.15) < 1e-6
                        ? T(" · 얼굴이 없으면 선명도 0.65와 밝기 0.35를 써요.", " · Without faces, sharpness and brightness use 0.65 and 0.35.") : "");
            },
            Tune = [
                AppSettings.MathAutoWeightFace, AppSettings.MathAutoWeightSharp, AppSettings.MathAutoWeightBright,
                AppSettings.MathAutoRangeStart, AppSettings.MathAutoRangeEnd,
            ],
            Links = [
                (T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key),
                (T("움직이는 시간 설정", "Moving clip length setting"), "editor.motion", AppSettings.ClipSeconds.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "내용 파악", "정면", "라플라시안", "선명도", "밝기", "YuNet", "math", "formula", "auto thumbnail", "Laplacian", "frontal"],
        });

        AddFormula(auto, new FormulaSpec {
            Title = T("자르기 칸 수 (영상 모양에 맞추기)", "Cells to cut in (fitting the video's shape)"),
            About = [
                T("a는 바둑판 칸 하나의 가로÷세로예요(9:16 칸이면 0.5625). r은 영상의 가로÷세로예요(16:9 영상이면 1.78). n은 자동 썸네일이 차지할 칸 수(1–3)예요.",
                  "a is one grid cell's width ÷ height (0.5625 for 9:16 cells). r is the video's width ÷ height (1.78 for a 16:9 video). n is the number of cells (1–3) the automatic thumbnail takes."),
                T("칸 n개를 나란히 붙인 모양(n·a)이 영상 모양과 가장 가까운 n을 골라요. 칸 사이에는 틈이 없어서 n칸은 칸 하나의 정확히 n배예요. 로그로 견주므로 두 배 넓은 것과 두 배 좁은 것을 똑같이 멀다고 봐요.",
                  "The n whose n cells side by side (n·a) come closest to the video's shape is chosen. There is no gap between cells, so n cells are exactly n times one. Compared as logarithms, twice too wide is as far as twice too narrow."),
            ],
            Formulas = [
                T("칸 수:  n = 1, 2, 3 가운데 |log(n·a ÷ r)|가 가장 작은 것",
                  "Cells:  n = whichever of 1, 2, 3 makes |log(n·a ÷ r)| smallest"),
                T("자를 모양:  가로 ÷ 세로 = n·a   (‘칸 하나로 자르기’를 고르면 n = 1)",
                  "Shape cut:  width ÷ height = n·a   (n = 1 with ‘Cut to one cell’)"),
            ],
            Vars = [
                T("‘가로로 긴 것은 칸 여러 개로 보기’를 끄면 바둑판이 늘 한 칸씩 보여 주므로 n = 1이에요.",
                  "With ‘Wide pictures take more cells’ off, the grid shows every file in one cell, so n = 1."),
            ],
            Current = () => {
                double a = AppState.Settings.CellShape;
                if (!AppState.Settings.Get(AppSettings.WideTiles))
                    return T("여러 칸 보기를 꺼서 자동 썸네일은 영상 모양에 관계없이 한 칸이에요.", "With wide tiles off, automatic thumbnails always use one cell.");
                if (AppState.Settings.Get(AppSettings.AutoCoverShape) == AppSettings.AutoShapeOne)
                    return T("자동 썸네일은 한 칸으로 잘라요. 직접 고른 칸 수는 바뀌지 않아요.", "Automatic thumbnails use one cell. Your manual selections stay as chosen.");
                return L.PF("지금 칸 {0}:  16:9 영상 → {1}칸,  4:3 영상 → {2}칸,  세로 9:16 영상 → {3}칸",
                    "Cells now {0}:  16:9 video → {1},  4:3 video → {2},  tall 9:16 video → {3}",
                    CoverShapes.Name(a), CoverShapes.NearestCells(a, 16.0 / 9), CoverShapes.NearestCells(a, 4.0 / 3), CoverShapes.NearestCells(a, 9.0 / 16));
            },
            Links = [
                (T("칸 모양 설정으로 이동", "Go to cell shape setting"), "browse.layout", AppSettings.TileShape.Key),
                (T("자동 썸네일 모양 설정으로 이동", "Go to automatic thumbnail shape setting"), "editor.frame", AppSettings.AutoCoverShape.Key),
            ],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "칸 수", "로그", "비율", "math", "formula", "auto thumbnail", "cells", "log"],
        });

        AddFormula(auto, new FormulaSpec {
            Links = [(T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key)],
            Title = T("작은 그림으로 장면 나누기", "Splitting into scenes with small pictures"),
            About = [
                T("영상을 한 번만 읽으면서 키프레임(영상 안에 통째로 들어 있는 그림)만 작게 받아요. 너무 많으면 고르게 솎고, 너무 적으면 고르게 뽑은 장면으로 채워요.",
                  "The video is read once, and only its keyframes (pictures stored whole in the video) are taken, small. Too many are thinned evenly; too few are filled up with evenly spread scenes."),
                T("h는 작은 그림 한 장의 색 분포예요. 빨강·초록·파랑을 4단계씩 나눈 64칸에 픽셀이 몇 %씩 드는지예요. d는 앞뒤 두 그림의 색 분포가 다른 정도(0 같음 – 1 완전히 다름), w는 한 장면이 영상에서 차지하는 길이의 몫이에요.",
                  "h is one small picture's color distribution: what share of its pixels falls in each of 64 bins (red, green and blue in 4 steps each). d is how different two pictures in a row are (0 the same – 1 nothing alike), and w is the share of the video's length a scene lasts."),
                T("오래 나오는 장면부터 몇 개만 영상 크기로 다시 받아 얼굴·선명도·밝기 점수를 매기고, 그 점수에 w^α를 곱해요.",
                  "Only a few scenes, the longest first, are read again at the video's size and scored for faces, sharpness and brightness, and that score is multiplied by w^α."),
            ],
            Formulas = [
                T("색 차이:  d = ½ Σₖ |h₁[k] − h₀[k]|   (k = 64칸)",
                  "Color difference:  d = ½ Σₖ |h₁[k] − h₀[k]|   (k = 64 bins)"),
                T("장면 나누기:  d > 0.35이면 새 장면",
                  "Scene split:  a new scene where d > 0.35"),
                T("장면 몫:  w = 장면 길이 ÷ 영상 길이",
                  "Scene share:  w = scene length ÷ video length"),
                T("최종 점수:  장면 점수 × w^α,   α = 0.5",
                  "Final score:  scene score × w^α,   α = 0.5"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("색 차이:  d = ½ Σₖ |h₁[k] − h₀[k]|   (k = 64칸)",
                      "Color difference:  d = ½ Σₖ |h₁[k] − h₀[k]|   (k = 64 bins)"),
                    L.PF("장면 나누기:  d > {0}이면 새 장면", "Scene split:  a new scene where d > {0}", Plain(m.AutoSceneCut)),
                    T("장면 몫:  w = 장면 길이 ÷ 영상 길이",
                      "Scene share:  w = scene length ÷ video length"),
                    L.PF("최종 점수:  장면 점수 × w^{0}", "Final score:  scene score × w^{0}", Plain(m.AutoSceneAlpha)),
                    L.PF("작은 그림:  가로 {0}px,  {1}–{2}장", "Small pictures:  {0} px wide,  {1}–{2} of them", m.AutoKeyWidth, m.AutoKeyMin, m.AutoKeyMax),
                ];
            },
            Vars = [
                T("장면 경계는 두 그림 사이 한가운데로 잡아요. 한 장면 안의 그림들은 색 분포를 평균해서 그 장면의 h로 써요.",
                  "A scene's border is put halfway between the two pictures. The pictures of one scene are averaged into that scene's h."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 설정: 가로 {0}px · {1}–{2}장 · d > {3} · α = {4} · 장면 {5}개 × {6}장",
                    "Now: {0} px · {1}–{2} pictures · d > {3} · α = {4} · {5} scenes × {6}",
                    m.AutoKeyWidth, m.AutoKeyMin, m.AutoKeyMax, Plain(m.AutoSceneCut), Plain(m.AutoSceneAlpha), m.AutoScenesScored, m.AutoFramesPerScene);
            },
            Tune = [
                AppSettings.MathAutoKeyWidth, AppSettings.MathAutoKeyMin, AppSettings.MathAutoKeyMax,
                AppSettings.MathAutoSceneCut, AppSettings.MathAutoSceneAlpha,
                AppSettings.MathAutoScenesScored, AppSettings.MathAutoFramesPerScene,
            ],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "장면", "키프레임", "색 분포", "히스토그램", "math", "formula", "scene", "keyframe", "histogram"],
        });

        AddFormula(auto, new FormulaSpec {
            Links = [(T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key)],
            Title = T("빈 장면 빼기", "Leaving out blank scenes"),
            About = [
                T("H는 장면의 색이 얼마나 고르게 퍼져 있는지예요. 검은 화면처럼 한 가지 색뿐이면 0, 64칸에 똑같이 퍼져 있으면 6이에요. pₖ는 색 칸 k에 드는 픽셀의 몫이에요.",
                  "H is how evenly a scene's colors are spread: 0 for one color only, such as a black screen, 6 when they are spread evenly over all 64 bins. pₖ is the share of pixels in color bin k."),
                T("H가 기준보다 작은 장면은 후보에서 빼요. 장면이 다 빠지면 예전처럼 영상을 고르게 나눈 장면에서 골라요.",
                  "A scene with H below the limit is left out. When every scene is left out, scenes are chosen from the video split evenly, as before."),
            ],
            Formulas = [
                T("색 고르기:  H = −Σₖ pₖ · log₂ pₖ   (0 – 6)",
                  "Color spread:  H = −Σₖ pₖ · log₂ pₖ   (0 – 6)"),
                T("빈 장면:  H < 2이면 뺌",
                  "Blank scene:  left out where H < 2"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("색 고르기:  H = −Σₖ pₖ · log₂ pₖ   (0 – 6)",
                      "Color spread:  H = −Σₖ pₖ · log₂ pₖ   (0 – 6)"),
                    L.PF("빈 장면:  H < {0}이면 뺌", "Blank scene:  left out where H < {0}", Plain(m.AutoBlankEntropy)),
                ];
            },
            Vars = [],
            Current = () => L.PF("지금 설정: H < {0}", "Now: H < {0}", Plain(MathParams.Current.AutoBlankEntropy)),
            Tune = [AppSettings.MathAutoBlankEntropy],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "빈 장면", "검은 화면", "엔트로피", "math", "formula", "blank", "entropy"],
        });

        AddFormula(auto, new FormulaSpec {
            Links = [(T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key)],
            Title = T("서로 다른 장면 고르기 (2–4장)", "Choosing different scenes (2–4)"),
            About = [
                T("점수는 위 카드들의 최종 점수를 가장 높은 것이 1이 되게 맞춘 값이에요. d는 두 장면이 다른 정도(0 같음 – 1 완전히 다름)라서 1 − d는 두 장면이 닮은 정도예요. h는 두 그림의 색 분포, t는 두 그림의 영상 속 시간이에요.",
                  "The score is the final score of the cards above, made so the highest is 1. d is how different two scenes are (0 the same – 1 nothing alike), so 1 − d is how alike they are. h is the color distribution of each picture, t its time in the video."),
                T("d는 색 차이와 떨어진 시간 가운데 큰 쪽이에요. 그래서 한 번에 이어 찍어 장면이 하나뿐인 영상에서도 서로 멀리 떨어진 때를 골라요.",
                  "d is the larger of the color difference and the time apart, so even a video that is one continuous shot gets moments far apart."),
                T("첫 장은 점수가 가장 높은 장면이고, 다음 장부터는 이미 고른 장면과 닮은 만큼 점수를 깎아서 골라요. 만든 썸네일은 영상 시간 순서로 저장해요.",
                  "The first is the scene with the highest score; each next one has its score lowered by how much it looks like those chosen. The thumbnails are saved in the order of the video."),
            ],
            Formulas = [
                T("다른 정도:  d = max(½ Σₖ |h₁[k] − h₂[k]|,  |t₁ − t₂| ÷ 찾는 구간 길이)",
                  "Difference:  d = max(½ Σₖ |h₁[k] − h₂[k]|,  |t₁ − t₂| ÷ length of the searched range)"),
                T("다음 장:  점수 − λ × max(1 − d(이 장면, 고른 장면)),   λ = 0.5",
                  "Next:  score − λ × max(1 − d(this scene, a chosen scene)),   λ = 0.5"),
            ],
            LiveFormulas = () => [
                T("다른 정도:  d = max(½ Σₖ |h₁[k] − h₂[k]|,  |t₁ − t₂| ÷ 찾는 구간 길이)",
                  "Difference:  d = max(½ Σₖ |h₁[k] − h₂[k]|,  |t₁ − t₂| ÷ length of the searched range)"),
                L.PF("다음 장:  점수 − {0} × max(1 − d(이 장면, 고른 장면))", "Next:  score − {0} × max(1 − d(this scene, a chosen scene))", Plain(MathParams.Current.AutoMmrLambda)),
            ],
            Vars = [],
            Current = () => L.PF("지금 설정: λ = {0}", "Now: λ = {0}", Plain(MathParams.Current.AutoMmrLambda)),
            Tune = [AppSettings.MathAutoMmrLambda],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "서로 다른 장면", "MMR", "math", "formula", "different scenes"],
        });

        AddFormula(auto, new FormulaSpec {
            Links = [(T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key)],
            Title = T("주인공 찾기", "Finding the main person"),
            About = [
                T("v는 후보 장면에서 찾은 얼굴마다 SFace가 만드는 128개의 숫자예요. 두 얼굴의 숫자를 곱해 더한 값(코사인 유사도)이 ‘같은 사람 묶기’ 기준 이상이면 같은 사람으로 봐요.",
                  "v is the 128 numbers SFace makes for each face found in the candidate scenes. When two faces' numbers multiplied and added (cosine similarity) reach the ‘same person’ limit, they are taken as one person."),
                T("얼굴 기록에서 이름을 붙인 사람이 후보 장면에 있으면 그 사람이 주인공이에요. 없으면 가장 많은 장면에 나오는 사람(두 장면 이상)이 주인공이에요.",
                  "A person you named in the face records who is in the candidate scenes is the main person. When there is none, it is the person in the most scenes (two at least)."),
                T("주인공이 든 장면은 점수를 더하고, 자를 때도 주인공 얼굴이 다 들어가게 해요. 얼굴 숫자는 고르는 동안에만 쓰고 저장하지 않아요.",
                  "Scenes with the main person score more, and the main person's face is kept whole when cutting. The face numbers are used only while choosing and are not saved."),
            ],
            Formulas = [
                T("같은 사람:  cos(v₁, v₂) = Σᵢ v₁[i]·v₂[i] ≥ 0.36",
                  "Same person:  cos(v₁, v₂) = Σᵢ v₁[i]·v₂[i] ≥ 0.36"),
                T("주인공 점수:  (장면 점수 + 0.15) × w^α",
                  "Main person:  (scene score + 0.15) × w^α"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("같은 사람:  cos(v₁, v₂) = Σᵢ v₁[i]·v₂[i] ≥ {0}", "Same person:  cos(v₁, v₂) = Σᵢ v₁[i]·v₂[i] ≥ {0}", Plain(m.FaceLikeness)),
                    L.PF("주인공 점수:  (장면 점수 + {0}) × w^α", "Main person:  (scene score + {0}) × w^α", Plain(m.AutoLeadBonus)),
                ];
            },
            Vars = [
                T("같은 사람 기준은 ‘비슷한 사진·얼굴 찾기’의 얼굴 카드에서 바꿔요.",
                  "The same-person limit is changed on the face card under ‘Similar photos & faces’."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 설정: 주인공 +{0} · 같은 사람 {1}", "Now: main person +{0} · same person {1}", Plain(m.AutoLeadBonus), Plain(m.FaceLikeness));
            },
            Tune = [AppSettings.MathAutoLeadBonus],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "주인공", "얼굴", "SFace", "코사인", "math", "formula", "main person", "face", "cosine"],
        });

        AddFormula(auto, new FormulaSpec {
            Links = [(T("자동 썸네일 설정으로 이동", "Go to automatic thumbnail settings"), "editor.frame", AppSettings.AutoCoverCount.Key)],
            Title = T("중요한 곳 따라 자르기", "Cutting where it matters"),
            About = [
                T("s(x, y)는 그림의 한 곳이 얼마나 중요한지예요. F는 얼굴 안이면 1, M은 고른 장면과 조금 뒤 장면의 밝기 차이(움직이는 곳), E는 윤곽(밝기가 크게 바뀌는 정도)이에요. M과 E는 그림 안에서 가장 큰 값을 1로 맞춰요. Y는 밝기, Yx·Yy는 가로·세로로 옆 칸과의 밝기 차이예요.",
                  "s(x, y) is how important one place of the picture is. F is 1 inside a face, M is the brightness change between the chosen scene and one a little later (what moves), and E is the outlines (how sharply the brightness changes). M and E are made so their highest in the picture is 1. Y is brightness; Yx and Yy are its change across and down."),
                T("자를 영역은 위 ‘자르기 칸 수’ 카드의 모양으로, 그림 안에 들어가는 가장 큰 크기예요. 영역 안 s의 합이 가장 큰 자리에 놓고, 그 합은 누적합 표로 한 번에 구해요. 작은 그림과 같은 가로 크기에서 계산해요.",
                  "The rectangle has the shape from the ‘Cells to cut in’ card and is as large as fits the picture. It goes where the sum of s inside it is largest, found at once with a summed-area table, at the width of the small pictures."),
                T("얼굴이 있으면 그 얼굴(주인공이 있으면 주인공 얼굴)과 머리 위 여백이 영역 안에 다 들어가는 자리 가운데서만 골라요. 다 들어갈 수 없으면 얼굴 가운데에 맞춰요.",
                  "With a face, only places holding that face (the main person's, when there is one) and the room above the head whole are looked at. When it can't fit, the rectangle is centered on the face."),
            ],
            Formulas = [
                T("중요도:  s(x, y) = 0.5·F + 0.3·M + 0.2·E",
                  "Importance:  s(x, y) = 0.5·F + 0.3·M + 0.2·E"),
                T("움직임:  M = |Y(t) − Y(t + 0.2초)| ÷ 가장 큰 값",
                  "Motion:  M = |Y(t) − Y(t + 0.2 s)| ÷ the largest"),
                T("윤곽:  E = √(Yx² + Yy²) ÷ 가장 큰 값",
                  "Outline:  E = √(Yx² + Yy²) ÷ the largest"),
                T("자리:  영역 안 Σ s가 가장 큰 곳   (누적합 표 S(x, y) = 왼쪽 위부터 (x, y)까지 s의 합)",
                  "Place:  where Σ s inside the rectangle is largest   (summed-area table S(x, y) = sum of s from the top left to (x, y))"),
                T("얼굴 조건:  (얼굴 위 − 0.60 × 얼굴 높이)부터 얼굴 아래까지가 영역 안",
                  "Face rule:  from (face top − 0.60 × face height) to the face bottom inside the rectangle"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    L.PF("중요도:  s(x, y) = {0}·F + {1}·M + {2}·E", "Importance:  s(x, y) = {0}·F + {1}·M + {2}·E", Plain(m.AutoSalFace), Plain(m.AutoSalMotion), Plain(m.AutoSalEdge)),
                    L.PF("움직임:  M = |Y(t) − Y(t + {0}초)| ÷ 가장 큰 값", "Motion:  M = |Y(t) − Y(t + {0} s)| ÷ the largest", Plain(m.AutoMotionGapMs / 1000.0)),
                    T("윤곽:  E = √(Yx² + Yy²) ÷ 가장 큰 값",
                      "Outline:  E = √(Yx² + Yy²) ÷ the largest"),
                    T("자리:  영역 안 Σ s가 가장 큰 곳   (누적합 표 S(x, y) = 왼쪽 위부터 (x, y)까지 s의 합)",
                      "Place:  where Σ s inside the rectangle is largest   (summed-area table S(x, y) = sum of s from the top left to (x, y))"),
                    L.PF("얼굴 조건:  (얼굴 위 − {0} × 얼굴 높이)부터 얼굴 아래까지가 영역 안", "Face rule:  from (face top − {0} × face height) to the face bottom inside the rectangle", Plain(m.AutoHeadMargin)),
                ];
            },
            Vars = [],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 설정: 얼굴 {0} · 움직임 {1} · 윤곽 {2} · {3}ms 뒤 · 머리 위 {4}",
                    "Now: face {0} · motion {1} · outline {2} · {3} ms later · above the head {4}",
                    Plain(m.AutoSalFace), Plain(m.AutoSalMotion), Plain(m.AutoSalEdge), m.AutoMotionGapMs, Plain(m.AutoHeadMargin));
            },
            Tune = [
                AppSettings.MathAutoSalFace, AppSettings.MathAutoSalMotion, AppSettings.MathAutoSalEdge,
                AppSettings.MathAutoMotionGapMs, AppSettings.MathAutoHeadMargin,
            ],
            SearchTags = ["계산식", "수학", "공식", "자동 썸네일", "자르기", "중요도", "움직임", "윤곽", "누적합", "math", "formula", "crop", "saliency", "summed-area"],
        });

        // ----- Quick and exact cuts, and the sound of new videos -----
        AddFormula(cutting, new FormulaSpec {
            Title = T("빠르고 정확하게 자르기 (자른 자리 근처만 다시 만들기)", "Quick and exact cuts (making again only near the cuts)"),
            About = [
                T("동영상은 몇 초마다 한 번씩 그림을 통째로 저장하고(기준 장면, 키프레임), 그 사이 장면은 앞 장면과 달라진 것만 저장해요. 그래서 그대로 옮겨서 자르면 기준 장면에서만 시작할 수 있어요.",
                  "A video stores a picture whole every few seconds (a key frame) and, between them, only what changed from the picture before. So a copy can only begin on a key frame."),
                T("‘빠르고 정확하게’는 고른 시작부터 그다음 기준 장면까지, 마지막 기준 장면부터 고른 끝까지만 원본과 같은 종류·크기·색 정보로 다시 만들고, 그 사이는 그대로 옮겨 이어 붙여요. 다시 만드는 것은 보통 양쪽 몇 초씩이에요.",
                  "‘Quick and exact’ makes again only from the chosen start to the next key frame and from the last key frame to the chosen end, with the original's kind, size and colour information, and copies and joins what lies between. Usually only a few seconds at each end are made again."),
                T("기준 장면 가운데서도 그 앞에 저장된 장면이 그 뒤에 보이거나, 뒤에 저장된 장면이 그 앞에 보이는 것은 이음매가 깨질 수 있어서 쓰지 않아요(깨끗한 기준 장면만 씀).",
                  "A key frame that a picture stored before it is shown after (or one stored after it is shown before) could break the join, so only clean key frames are used."),
            ],
            Formulas = [
                T("자리:  a′ = a 이후 첫 장면,   b′ = b 이후 첫 장면 (b′는 넣지 않음)",
                  "Places:  a′ = first picture at or after a,   b′ = first picture at or after b (b′ not included)"),
                T("기준 장면:  K₁ = [a′, a′ + R] 안의 첫 깨끗한 기준 장면,   K₂ = [b′ − R, b′] 안의 마지막 깨끗한 기준 장면   [R = 30초]",
                  "Key frames:  K₁ = first clean key frame in [a′, a′ + R],   K₂ = last clean key frame in [b′ − R, b′]   [R = 30 s]"),
                T("새 파일:  다시 만듦 [a′, K₁) + 그대로 옮김 [K₁, K₂) + 다시 만듦 [K₂, b′)",
                  "New file:  made again [a′, K₁) + copied [K₁, K₂) + made again [K₂, b′)"),
                T("깨끗한 기준 장면 K:  앞에 저장된 32개 장면 모두 pts < K,   뒤에 저장된 32개 장면 모두 pts ≥ K",
                  "Clean key frame K:  every one of the 32 pictures stored before has pts < K,   every one of the 32 stored after has pts ≥ K"),
                T("이음매 시계:  다시 만든 조각은 dts = pts − L   (L = 옮긴 조각 첫 장면의 pts − dts 가운데 가장 큰 값),   옮긴 조각 끝의 틈 g = K₂ − dts(K₂ 앞 장면) > 다음 조각의 L",
                  "Join clock:  made stretches get dts = pts − L   (L = the largest pts − dts of a copied stretch's first picture),   a copied stretch's end gap g = K₂ − dts(picture before K₂) > the next stretch's L"),
                T("다시 만드는 화질:  Windows 인코더 품질 = q,   인텔 HEVC 품질값 = 17 + (90 − q) ÷ 2.5   [q = 90]",
                  "Remade quality:  Windows encoder quality = q,   Intel HEVC quality value = 17 + (90 − q) ÷ 2.5   [q = 90]"),
            ],
            LiveFormulas = () => {
                var m = MathParams.Current;
                return [
                    T("자리:  a′ = a 이후 첫 장면,   b′ = b 이후 첫 장면 (b′는 넣지 않음)",
                      "Places:  a′ = first picture at or after a,   b′ = first picture at or after b (b′ not included)"),
                    L.PF("기준 장면:  K₁ = [a′, a′ + {0}초] 안의 첫 깨끗한 기준 장면,   K₂ = [b′ − {0}초, b′] 안의 마지막 깨끗한 기준 장면",
                         "Key frames:  K₁ = first clean key frame in [a′, a′ + {0} s],   K₂ = last clean key frame in [b′ − {0} s, b′]", m.QuickCutReach),
                    T("새 파일:  다시 만듦 [a′, K₁) + 그대로 옮김 [K₁, K₂) + 다시 만듦 [K₂, b′)",
                      "New file:  made again [a′, K₁) + copied [K₁, K₂) + made again [K₂, b′)"),
                    T("깨끗한 기준 장면 K:  앞에 저장된 32개 장면 모두 pts < K,   뒤에 저장된 32개 장면 모두 pts ≥ K",
                      "Clean key frame K:  every one of the 32 pictures stored before has pts < K,   every one of the 32 stored after has pts ≥ K"),
                    T("이음매 시계:  다시 만든 조각은 dts = pts − L   (L = 옮긴 조각 첫 장면의 pts − dts 가운데 가장 큰 값),   옮긴 조각 끝의 틈 g = K₂ − dts(K₂ 앞 장면) > 다음 조각의 L",
                      "Join clock:  made stretches get dts = pts − L   (L = the largest pts − dts of a copied stretch's first picture),   a copied stretch's end gap g = K₂ − dts(picture before K₂) > the next stretch's L"),
                    L.PF("다시 만드는 화질:  Windows 인코더 품질 = {0},   인텔 HEVC 품질값 = 17 + (90 − {0}) ÷ 2.5 = {1}",
                         "Remade quality:  Windows encoder quality = {0},   Intel HEVC quality value = 17 + (90 − {0}) ÷ 2.5 = {1}", m.QuickCutQuality, SmartCut.CrfFor(m.QuickCutQuality)),
                ];
            },
            Vars = [
                T("a, b는 고른 시작과 끝, pts는 장면이 보이는 시각, dts는 장면을 풀어 읽는 시각이에요. K₁이나 K₂를 찾지 못했을 때 구간이 R보다 짧으면 구간 전체를 같은 종류로 다시 만들고, 길면 ‘정확히’로 만들어요. 이음매 시계 규칙이 맞지 않거나, 다시 만든 조각이 원본과 장면 수·종류·색 정보가 다르면 ‘정확히’로 만들어요.",
                  "a and b are the chosen start and end, pts is when a picture is shown and dts when it is decoded. Without K₁ or K₂, a part shorter than R is made again whole with the same kind of video, and a longer one is made ‘Exactly’. When the join clock rule can't be met, or a remade stretch differs from the original in its number of pictures, kind or colour information, it is made ‘Exactly’."),
            ],
            Current = () => {
                var m = MathParams.Current;
                return L.PF("지금 수치: 기준 장면 찾는 범위 R={0}초 · 다시 만드는 조각의 화질 q={1}",
                    "Current: key frame search range R={0} s · remade stretch quality q={1}", m.QuickCutReach, m.QuickCutQuality);
            },
            Tune = [AppSettings.MathQuickCutReach, AppSettings.MathQuickCutQuality],
            Links = [(T("구간 자르기 설정으로 이동", "Go to the cutting settings"), "save.cut", AppSettings.CutWay.Key)],
            SearchTags = ["계산식", "수학", "공식", "빠르고 정확하게", "자르기", "키프레임", "기준 장면", "스마트 컷", "math", "formula", "smart cut", "keyframe", "cut"],
        });

        AddFormula(cutting, new FormulaSpec {
            Title = T("새 동영상 소리 고르게·잡음 줄이기", "Even sound & noise reduction in new videos"),
            About = [
                T("두 스위치는 처음엔 꺼져 있어요. 켜면 화면은 고른 방법대로 두고 소리만 다시 만들어요. 잡음을 먼저 줄이고, 남은 소리로 크기를 재서 맞춰요.",
                  "Both switches start off. Turned on, the picture is made as the cut way says and only the sound is made again. Noise is lowered first, and the loudness is measured on what is left."),
                T("잡음 줄이기는 소리를 짧은 조각으로 나눠 주파수마다 깔린 잡음의 크기를 계속 따라가며 그만큼 빼요(FFmpeg afftdn). 소리 고르게는 사람 귀가 느끼는 크기(LUFS, EBU R128)를 재며 목표 크기에 맞춰요(FFmpeg loudnorm).",
                  "Noise reduction splits the sound into short pieces and, for each frequency, keeps following the noise floor and takes that much out (FFmpeg afftdn). Even sound measures loudness as the ear hears it (LUFS, EBU R128) and brings it to the target (FFmpeg loudnorm)."),
            ],
            Formulas = [
                T("잡음 줄이기:  |Y(f)| = max(|X(f)| − N(f), 0),   잡음 바닥 N(f)를 따라가며 최대 12 dB까지 줄임",
                  "Noise reduction:  |Y(f)| = max(|X(f)| − N(f), 0),   following the noise floor N(f), lowering it by up to 12 dB"),
                T("소리 고르게:  목표 I = −16 LUFS,   최고점 ≤ −1.5 dBTP,   크기 폭 ≤ 11 LU,   48,000 Hz로 저장",
                  "Even sound:  target I = −16 LUFS,   peaks ≤ −1.5 dBTP,   loudness range ≤ 11 LU,   saved at 48,000 Hz"),
            ],
            LiveFormulas = () => {
                var s2 = AppState.Settings;
                return [
                    L.PF("잡음 줄이기:  |Y(f)| = max(|X(f)| − N(f), 0),   잡음 바닥 N(f)를 따라가며 최대 {0} dB까지 줄임   [{1}]",
                         "Noise reduction:  |Y(f)| = max(|X(f)| − N(f), 0),   following the noise floor N(f), lowering it by up to {0} dB   [{1}]",
                         s2.Get(AppSettings.NewSoundQuietStrength), s2.Get(AppSettings.NewSoundQuiet) ? Texts.On.Now : Texts.Off.Now),
                    L.PF("소리 고르게:  목표 I = {0} LUFS,   최고점 ≤ {1} dBTP,   크기 폭 ≤ {2} LU,   {3} Hz로 저장   [{4}]",
                         "Even sound:  target I = {0} LUFS,   peaks ≤ {1} dBTP,   loudness range ≤ {2} LU,   saved at {3} Hz   [{4}]",
                         s2.Get(AppSettings.NewSoundEvenTarget), Plain(SoundRules.PeakAtMost), Plain(SoundRules.RangeAtMost), SoundRules.SampleRate.ToString("N0", System.Globalization.CultureInfo.InvariantCulture),
                         s2.Get(AppSettings.NewSoundEven) ? Texts.On.Now : Texts.Off.Now),
                ];
            },
            Vars = [
                T("X(f)는 원래 소리의 주파수 f 성분, Y(f)는 잡음을 뺀 소리예요. I는 전체 평균 크기, dBTP는 실제 최고점, LU는 크기가 오르내리는 폭이에요. 어디에 쓰이는지: [[이 구간만 새 파일로]], [[이 구간 버리기]], [[이어서 새 파일로]], [[하나씩 따로 저장]], 움짤을 MP4로 만들 때.",
                  "X(f) is the original sound's part at frequency f and Y(f) the sound with the noise taken out. I is the overall loudness, dBTP the true peak, and LU how far the loudness swings. Used by [[Keep only this part as a new file]], [[Throw this part away]], [[Join into a new file]], [[Save one by one]], and GIFs made as MP4."),
            ],
            Current = () => {
                var s2 = AppState.Settings;
                return L.PF("지금: 잡음 줄이기 {0} ({1} dB) · 소리 고르게 {2} ({3} LUFS)", "Now: noise reduction {0} ({1} dB) · even sound {2} ({3} LUFS)",
                    s2.Get(AppSettings.NewSoundQuiet) ? Texts.On.Now : Texts.Off.Now, s2.Get(AppSettings.NewSoundQuietStrength),
                    s2.Get(AppSettings.NewSoundEven) ? Texts.On.Now : Texts.Off.Now, s2.Get(AppSettings.NewSoundEvenTarget));
            },
            Tune = [AppSettings.NewSoundQuietStrength, AppSettings.NewSoundEvenTarget],
            Links = [(T("새 동영상 소리 설정으로 이동", "Go to the new video sound settings"), "save.cut", AppSettings.NewSoundEven.Key)],
            SearchTags = ["계산식", "수학", "공식", "소리", "음량", "잡음", "노이즈", "loudnorm", "afftdn", "LUFS", "math", "formula", "loudness", "noise"],
        });
    }

    void AddFormula(Section section, FormulaSpec spec) {
        string id = "formula." + (spec.Tune.FirstOrDefault()?.Key ?? spec.Links[0].SettingId);
        formulas.Add((id, section, spec));
        section.Add(new Part(on => DrawFormula(id, spec, on), () => [
            spec.Title,
            .. spec.About,
            .. spec.LiveFormulas?.Invoke() ?? spec.Formulas,
            .. spec.Vars,
            .. spec.Tune.SelectMany(d => new[] { d.Title.Now, d.Description?.Now ?? "" }),
            .. spec.SearchTags,
        ]));
    }

    // Derive return routes from the same links as the formula cards. Some chapters consist entirely of guide text.
    Control? FormulaLinks(string sectionId, string? settingId) {
        var links = formulas.Where(f => f.Spec.Links.Any(l => settingId != null ? l.SettingId == settingId : l.SectionId == sectionId && l.SettingId == null)).ToArray();
        if (links.Length == 0) return null;
        var buttons = new StackPanel { Spacing = 4 };
        foreach (var (id, group, spec) in links) {
            var button = Press(spec.Title + "  ›", () => Go(group.Id, id));
            button.Tag = "open." + id;
            button.HorizontalAlignment = HorizontalAlignment.Left;
            buttons.Children.Add(button);
        }
        string title = T("관련 계산식", "Related formulas");
        var toggle = Press(title + "  ▾", () => buttons.IsVisible = !buttons.IsVisible);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Click += (_, _) => toggle.Content = title + (buttons.IsVisible ? "  ▴" : "  ▾");
        toggle.Tag = "formulas." + (settingId ?? sectionId);
        buttons.IsVisible = false;
        return new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { toggle, buttons } };
    }

    Border DrawFormula(string id, FormulaSpec spec, Page on) {
        var box = Box(false);
        box.Tag = id;
        var stack = new StackPanel();
        box.Child = stack;
        stack.Children.Add(Heading(spec.Title));
        AddLines(stack, spec.About, 7);

        var eqList = new StackPanel { Spacing = 4 };
        if (spec.LiveFormulas is { } liveFormulas) {
            string[] initial = liveFormulas();
            var eqBlocks = new TextBlock[initial.Length];
            for (int i = 0; i < initial.Length; i++) {
                var eq = Marked(Words(initial[i], 13.5, bold: true), initial[i]);
                eq.LineHeight = 22;
                eqBlocks[i] = eq;
                eqList.Children.Add(eq);
            }
            on.Updates.Add(() => {
                string[] next = liveFormulas();
                for (int i = 0; i < eqBlocks.Length && i < next.Length; i++) {
                    string text = TextRules.KeepWords(next[i]);
                    if (eqBlocks[i].Text != text) eqBlocks[i].Text = text;
                }
            });
        } else {
            foreach (string line in spec.Formulas) {
                var eq = Marked(Words(line, 13.5, bold: true), line);
                eq.LineHeight = 22;
                eqList.Children.Add(eq);
            }
        }
        foreach (string v in spec.Vars) {
            var note = Rich(v, 12.5, subtle: true);
            note.Margin = new Thickness(0, 3, 0, 0);
            eqList.Children.Add(note);
        }
        stack.Children.Add(new Border { Classes = { "inset" }, Margin = new Thickness(0, 10, 0, 0), Child = eqList });

        if (spec.Current is { } current) {
            var nowLine = Words("", 13, bold: true);
            nowLine.Classes.Add("accent");
            nowLine.Margin = new Thickness(0, 10, 0, 0);
            void Refresh() {
                string text = TextRules.KeepWords(current());
                if (nowLine.Text != text) nowLine.Text = text;
            }
            Refresh();
            on.Updates.Add(Refresh);
            stack.Children.Add(nowLine);
        }

        if (spec.Tune.Length != 0) stack.Children.Add(BuildTunePanel(spec.Tune, on));

        if (spec.Extra is { } extra) stack.Children.Add(extra(on));

        if (spec.Links.Length > 0) {
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (label, sectionId, settingId) in spec.Links) {
                var link = Press(label + "  ›", () => Go(sectionId, settingId));
                link.Tag = "source." + (settingId ?? sectionId);
                row.Children.Add(link);
            }
            stack.Children.Add(row);
        }
        return box;
    }

    Control BuildTunePanel(SettingDef[] defs, Page on) {
        var rows = new StackPanel { Spacing = 8 };
        foreach (var def in defs) {
            if (def is DecimalSetting dec) rows.Children.Add(BuildDecimalRow(dec, on));
            else if (def is NumberSetting num) rows.Children.Add(BuildNumberRow(num, on));
        }

        var resetBtn = new Button {
            Classes = { "plain" },
            Content = T("이 식 기본값으로 되돌리기", "Reset this formula to defaults"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0),
        };
        resetBtn.Click += (_, _) => {
            foreach (var def in defs) AppState.Change(def, def.DefaultText);
        };
        void RefreshReset() => resetBtn.IsEnabled = defs.Any(d => AppState.Settings.IsChanged(d));
        RefreshReset();
        on.Updates.Add(RefreshReset);
        rows.Children.Add(resetBtn);

        var panel = new Border {
            Classes = { "inset" },
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false,
            Child = rows,
        };

        string closedLabel = T("수치 조정 ▾", "Tune numbers ▾");
        string openLabel = T("수치 조정 ▴", "Tune numbers ▴");
        var toggle = new Button {
            Classes = { "plain" },
            Content = closedLabel,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
        };
        void Reveal(bool open) {
            panel.IsVisible = open;
            toggle.Content = open ? openLabel : closedLabel;
        }
        toggle.Click += (_, _) => Reveal(!panel.IsVisible);
        panel.Tag = (Action)(() => Reveal(true));
        if (marking is { } query && defs.Any(d => query.In(d.Title.Now) || query.In(d.Description?.Now))) Reveal(true);
        return new StackPanel { Children = { toggle, panel } };
    }

    Control BuildDecimalRow(DecimalSetting def, Page on) {
        string unit = def.Unit?.Now ?? "";
        string unitPart = unit.Length > 0 ? " " + unit : "";
        string rangeHint = L.PF("기본 {0}{2} · 범위 {1}–{3}", "default {0}{2} · range {1}–{3}",
            def.WriteValue(def.Default), def.WriteValue(def.Min), unitPart, def.WriteValue(def.Max));

        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        left.Tag = def.Key;
        left.Children.Add(Marked(Words(def.Title.Now, 13, bold: true), def.Title.Now));
        if (def.Description is { } desc) left.Children.Add(Words(desc.Now, 12, subtle: true));
        left.Children.Add(Words(rangeHint, 11.5, subtle: true));

        var box = new TextBox {
            Classes = { "number" },
            MinWidth = 86, Width = 86, MinHeight = 28,
            Padding = new Thickness(7, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Text = def.WriteValue(AppState.Settings.Get(def)),
        };
        void Commit() {
            string raw = (box.Text ?? "").Trim().Replace(',', '.');
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                AppState.Change(def, v);
            box.Text = def.WriteValue(AppState.Settings.Get(def));
        }
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = def.WriteValue(AppState.Settings.Get(def)); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();

        var minus = new Button { Classes = { "plain" }, Content = "−", MinWidth = 28, MinHeight = 28, Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
        var plus = new Button { Classes = { "plain" }, Content = "+", MinWidth = 28, MinHeight = 28, Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
        minus.Click += (_, _) => AppState.Change(def, AppState.Settings.Get(def) - def.Step);
        plus.Click += (_, _) => AppState.Change(def, AppState.Settings.Get(def) + def.Step);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(minus);
        right.Children.Add(box);
        right.Children.Add(plus);
        if (unit.Length > 0) {
            var u = Words(unit, 12.5, subtle: true);
            u.VerticalAlignment = VerticalAlignment.Center;
            u.Margin = new Thickness(2, 0, 0, 0);
            right.Children.Add(u);
        }

        on.Updates.Add(() => {
            if (!box.IsFocused) {
                string text = def.WriteValue(AppState.Settings.Get(def));
                if (box.Text != text) box.Text = text;
            }
        });

        var grid = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Avalonia.Controls.Grid.SetColumn(left, 0);
        Avalonia.Controls.Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    Control BuildNumberRow(NumberSetting def, Page on) {
        string unit = def.Unit?.Now ?? "";
        string unitPart = unit.Length > 0 ? " " + unit : "";
        string rangeHint = L.PF("기본 {0}{2} · 범위 {1}–{3}", "default {0}{2} · range {1}–{3}",
            def.Default, def.Min, unitPart, def.Max);

        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        left.Tag = def.Key;
        left.Children.Add(Marked(Words(def.Title.Now, 13, bold: true), def.Title.Now));
        if (def.Description is { } desc) left.Children.Add(Words(desc.Now, 12, subtle: true));
        left.Children.Add(Words(rangeHint, 11.5, subtle: true));

        var box = new TextBox {
            Classes = { "number" },
            MinWidth = 86, Width = 86, MinHeight = 28,
            Padding = new Thickness(7, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Text = AppState.Settings.Get(def).ToString(CultureInfo.InvariantCulture),
        };
        void Commit() {
            string raw = (box.Text ?? "").Trim();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                AppState.Change(def, v);
            box.Text = AppState.Settings.Get(def).ToString(CultureInfo.InvariantCulture);
        }
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = AppState.Settings.Get(def).ToString(CultureInfo.InvariantCulture); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();

        var minus = new Button { Classes = { "plain" }, Content = "−", MinWidth = 28, MinHeight = 28, Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
        var plus = new Button { Classes = { "plain" }, Content = "+", MinWidth = 28, MinHeight = 28, Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
        minus.Click += (_, _) => AppState.Change(def, AppState.Settings.Get(def) - def.Step);
        plus.Click += (_, _) => AppState.Change(def, AppState.Settings.Get(def) + def.Step);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(minus);
        right.Children.Add(box);
        right.Children.Add(plus);
        if (unit.Length > 0) {
            var u = Words(unit, 12.5, subtle: true);
            u.VerticalAlignment = VerticalAlignment.Center;
            u.Margin = new Thickness(2, 0, 0, 0);
            right.Children.Add(u);
        }

        on.Updates.Add(() => {
            if (!box.IsFocused) {
                string text = AppState.Settings.Get(def).ToString(CultureInfo.InvariantCulture);
                if (box.Text != text) box.Text = text;
            }
        });

        var grid = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Avalonia.Controls.Grid.SetColumn(left, 0);
        Avalonia.Controls.Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
}
