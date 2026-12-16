using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiHelp {
    static string CheckedGuide => P("공식 안내 · 2026-12-14 확인", "Official guide · 14 Dec 2026");

    void SpeechSetup() => Expand(P("Deepgram으로 소리를 자막으로 만들기", "Deepgram · Speech to subtitles"),
        Label(P("1   Deepgram 콘솔에서 가입하거나 로그인하세요. 왼쪽 위 Projects에서 사용할 프로젝트를 고르세요. 처음 가입하면 하나가 생깁니다. 결제 전에 이 프로젝트의 잔액과 무료분 만료일을 확인하세요.",
            "1   Sign up or sign in to the Deepgram Console. Choose a project under Projects at the top left. You get one at signup. Check its balance and credit expiry before paying.")),
        Links((P("Deepgram 콘솔", "Deepgram Console"), "https://console.deepgram.com"), (Rates, SpeechRate)),
        Label(P("2   Settings → API Keys → Create a New API Key를 누르세요. 이름을 AlbumPlayer로 적고 권한과 만료일을 확인하세요. Create Key를 누른 뒤 창을 닫기 전에 키를 복사하세요.",
            "2   Go to Settings → API Keys → Create a New API Key. Name it AlbumPlayer, check permissions and expiry, then choose Create Key. Copy the key before closing.")),
        Label(P("3   아래 설정에서 Deepgram을 고르세요. [자막 API 키]에 붙여 넣고 [키 저장]을 누르세요. 모델은 nova-3로 두고 영상에서 들리는 언어를 고르세요.",
            "3   Open settings below and select Deepgram. Paste into [Subtitle API key] and choose [Save key]. Keep nova-3 and choose the spoken language.")),
        SettingsButton(P("음성 인식 설정", "Speech settings"), "ai.stt"),
        Label(P("4   AI 작업창으로 돌아가 짧은 영상 하나의 원문 자막을 만들어 보세요. 소리를 보내면 요금이 들 수 있습니다. 엉뚱한 언어로 나오면 모델의 지원 언어부터 확인하세요.",
            "4   Return to the task window and transcribe one short video. Audio processing may cost money. If the language is wrong, check the model’s supported languages.")),
        Links((CheckedGuide, "https://developers.deepgram.com/docs/create-additional-api-keys"),
            (P("지원 언어", "Languages"), "https://developers.deepgram.com/docs/models-languages-overview")));

    void TextSetup(Topic topic) {
        bool translate = topic == Topic.Translate;
        Expand(translate ? P("DeepSeek로 자막 번역하기", "DeepSeek · Translate subtitles")
                         : P("DeepSeek를 기본 AI로 연결하기", "DeepSeek · Connect for chat and summaries"),
            Label(P("1   DeepSeek 플랫폼에서 가입하거나 로그인하세요. API 사용 잔액이 부족할 때만 Top up에서 충전할 금액과 통화를 확인하고 결제하세요. 결제 후에도 402가 뜨면 다시 결제하기 전에 키를 만든 계정과 충전한 계정이 같은지 확인하세요.",
                "1   Sign up or sign in to the DeepSeek Platform. If API credit is low, check the amount and currency under Top up before paying. If error 402 persists, check that the account you funded owns the key before paying again.")),
            Links((P("DeepSeek 가입·키 관리", "DeepSeek account and keys"), "https://platform.deepseek.com/api_keys"),
                (P("충전 화면", "Top up"), "https://platform.deepseek.com/top_up"), (Rates, TextRate)),
            Label(P("2   API keys에서 새 키를 만들고 복사하세요. 아래 설정에서 DeepSeek를 고른 뒤 [API 키]에 붙여 넣고 [키 저장]을 누르세요. 이미 이 회사의 키가 저장돼 있다면 그대로 쓸 수 있습니다.",
                "2   Create and copy a key under API keys. In settings below choose DeepSeek, paste into [API key] and choose [Save key]. You can reuse a saved DeepSeek key.")),
            SettingsButton(translate ? P("자막 번역 설정", "Translation settings") : P("기본 AI 설정", "General AI settings"),
                translate ? "ai.subtitle" : "ai.chat"),
            Label(P("3   deepseek-flash를 선택하세요. [연결 시험]은 짧은 글을 실제로 보내므로 요금이 들 수 있습니다. 401이 뜨면 키를 다시 확인하세요.",
                "3   Select deepseek-flash. [Test connection] sends a short message and may incur a charge. Check your key if you see 401.")),
            Label(translate ? P("4   AI 작업창에서 원문 자막이 있는 영상을 고르고 번역만 시작하세요. 음성 인식 비용이 함께 표시되면 시작 전에 작업 종류를 다시 확인하세요.",
                "4   In the task window choose a video with subtitles and select translation only. If the estimate includes speech recognition, check the task before starting.")
                : P("4   설정을 닫고 하던 질문이나 요약으로 돌아가세요. 보내기 전에 질문 내용이나 요약할 자막을 확인하세요.",
                    "4   Close settings and return to your question or summary. Review the question or transcript before sending.")),
            Links((CheckedGuide, "https://api-docs.deepseek.com/quick_start/error_codes/")));
    }

}
