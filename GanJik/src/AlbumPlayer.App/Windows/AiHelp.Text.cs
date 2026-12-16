using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiHelp {
    static string Keys => P("가입·키 관리", "Account and keys");
    static string Rates => P("공식 요금표", "Rates");
    static string Result => P("저장 결과", "Result");
    static string Cost => P("요금 예시", "Example");
    static string Sent => P("보내는 것", "Sent");
    static string Try => P("처음이라면", "First try");
    static string TextRate => "https://api-docs.deepseek.com/quick_start/pricing/";
    const string SpeechRate = "https://deepgram.com/pricing";

    void TextGuide(Topic t) {
        switch (t) {
            case Topic.Both:
                Header(P("소리 → 원문 자막 → 번역 자막", "Audio → transcript → translated subtitles"),
                    P("외국어 영상에 번역 자막을 붙이려면", "Watch a video with translated subtitles"),
                    P("기본값은 영상 처음부터 시간순입니다. 설정에서 지금 보는 곳부터 만들 수도 있습니다. 앞부분을 번역하는 동안 다음 구간을 듣기 때문에 번역이 끝난 부분부터 볼 수 있습니다. 원문 자막이 있으면 번역만 합니다.",
                      "Starts from the beginning, in order, by default, or choose the current position. Translation runs while the next part is transcribed. Watch as lines arrive. An existing transcript skips the audio step."));
                Row(Try, P("영상에 쓰인 언어를 지원한다면 Deepgram Nova-3로 대사를 받아쓰고 DeepSeek Flash로 번역해 보세요. 두 단계를 따로 맡기므로 번역만 다시 할 때 음성을 또 보낼 필요가 없습니다. 아래에서 영상 길이에 따른 비용을 비교할 수 있습니다.",
                    "If Nova-3 supports the spoken language, try Deepgram Nova-3 for speech and DeepSeek Flash for translation. Keeping a transcript lets you retry translation without sending the audio again. Compare costs by duration below."));
                Row(P("보면서 기다리기", "Watch as subtitles arrive"), P("뷰어에서는 먼저 번역한 부분부터 볼 수 있습니다. 기본 설정에서는 번역을 끝낸 뒤 전체 대화를 다시 검토합니다. 교정에도 요금이 들 수 있습니다. 이어 만들 때도 전체를 한 번 교정합니다.",
                    "In the viewer, watch the first translated lines while the rest are processed. A final review is enabled by default and may cost extra. Resumed translations also get one full review."));
                Row(Sent, P("Deepgram에는 소리만, DeepSeek에는 자막과 번역 지시를 보냅니다. 두 회사의 가입과 요금은 따로입니다.",
                    "Deepgram receives audio. DeepSeek receives subtitles and translation instructions. Each has its own account and billing."));
                Row(Result, P("번역을 마치면 영상과 같은 이름의 .srt를 남깁니다. 설정에서 원문도 남길 수 있습니다. 번역이 덜 됐으면 원문을 보관하고 다음에 남은 줄만 번역합니다.",
                    "Keeps the translated .srt beside the video. You can keep the original too. Incomplete translations retain the original so only missing lines need translation next time."));
                PriceComparison(t);
                Head(P("두 곳에 한 번씩 연결합니다", "Connect each service once"));
                SpeechSetup();
                TextSetup(Topic.Translate);
                Jump(P("1   음성 인식 회사 비교와 키 만들기", "1   Compare speech providers and get a key"), Topic.Speech);
                Jump(P("2   번역 모델 비교와 요금 계산", "2   Compare translation models and costs"), Topic.Translate);
                return;
            case Topic.Speech:
                Header(P("음성 인식   /   AI 회사 또는 직접 연결한 서버", "Speech   /   Provider or custom server"),
                    P("영상 속 대화를 원래 언어로 받아쓰기", "Transcribe speech in its original language"),
                    P("예를 들어 영어 대화를 영어 자막으로 만듭니다. 음성 인식에서 회사를 고르고 키를 저장하세요. 영상의 언어를 안다면 지정해 두세요.",
                      "English dialogue becomes English subtitles. Choose a speech service, save its key and specify the spoken language if known."));
                Row(Sent, P("영상에서 소리만 나눠 보냅니다. 결과는 영상 옆 .srt 파일입니다.", "Only audio segments leave this PC. An .srt file appears beside the video."));
                Row(Try, P("Deepgram에서 모델 칸을 비우면 nova-3를 씁니다. 녹음 파일은 요금표의 Pre-recorded를 보세요. 실시간 음성과 단가가 다릅니다.",
                           "Leave the Deepgram model blank for nova-3. Check Pre-recorded pricing for files. Live audio has a different rate."));
                Row(Cost, P("녹음 파일 1시간 기준입니다. 한 언어는 분당 $0.0043 × 60 = $0.258, 여러 언어 요금은 $0.312입니다. 번역비는 별도입니다.",
                    "One recorded hour at $0.0043/min × 60 = $0.258 for one language, or $0.312 at the multilingual rate. Translation is separate."));
                Row(P("비교하기", "Compare"), P("비용을 줄이려면 Groq의 whisper-large-v3-turbo도 살펴보세요. 같은 녹음에서 사람 이름과 숫자를 정확히 받아썼는지, 대사가 나올 때 자막이 뜨는지 비교하세요.",
                    "For lower cost consider Groq’s whisper-large-v3-turbo. Compare names, numbers and subtitle timing on the same recording."));
                SpeechSetup();
                Settings(P("음성 인식 설정", "Speech settings"), "ai.stt");
                PriceComparison(t);
                Head(P("가입과 모델별 차이", "Accounts and model options"));
                More("Deepgram   ·   Nova-3, Nova-2, Whisper Large",
                    P("프로젝트의 API Keys에서 키를 만듭니다. 2026-12-13 공식 요금표의 Pay as you go 녹음 파일 기준입니다. Whisper Large는 분당 $0.0048로 한 시간에 $0.288입니다. 가입 혜택과 남은 무료분은 계정에서 확인하세요. 무료분을 다 쓰면 결제 설정에 따라 요금이 생기거나 요청이 중단될 수 있습니다.",
                      "Create a project key under API Keys. Pay as you go, Pre-recorded, checked 13 Dec 2026. Whisper Large costs $0.0048/min or $0.288/hour. Check credits in your account. After credits run out, requests can be billed or blocked depending on billing settings."),
                    (Keys, "https://console.deepgram.com"), (Rates, SpeechRate), (P("지원 언어", "Languages"), "https://developers.deepgram.com/docs/models-languages-overview"));
                More("Groq   ·   $0.04 / $0.111",
                    P("Console에서 키를 만듭니다. 다국어 녹음 파일 1시간을 유료로 처리할 때 whisper-large-v3-turbo는 $0.04, whisper-large-v3는 $0.111입니다. 잘못 받아쓴 구간은 두 모델을 비교해 보세요. 무료 한도는 계정에서 확인하세요. 분량이나 요청 횟수 한도에 닿으면 다음 요청이 거절될 수 있습니다.",
                      "Create a Console key. For an hour of multilingual audio, paid transcription costs $0.04 for whisper-large-v3-turbo or $0.111 for whisper-large-v3. Compare difficult lines. Check your account limits for audio duration and request counts. Requests above those limits can be rejected."),
                    (Keys, "https://console.groq.com/keys"), (Rates, "https://console.groq.com/docs/speech-to-text"), (P("무료 한도", "Free limits"), "https://console.groq.com/docs/rate-limits"));
                More("OpenAI   ·   whisper-1   ·   $0.36",
                    P("이미 API 결제를 쓰고 있다면 같은 프로젝트에서 키를 만들 수 있습니다. 분당 $0.006입니다. 공식 문서에 사용 중단 예정으로 표시되어 있어 새로 연결한다면 사용 가능 여부부터 확인하세요. ChatGPT 구독과 별개입니다.",
                      "Use an existing API project if available. $0.006/min. The model is marked deprecated, so check access before setting it up. ChatGPT plans are separate."),
                    (Keys,"https://platform.openai.com/api-keys"), (Rates,"https://developers.openai.com/api/docs/models/whisper-1"));
                More(P("직접 입력   ·   Whisper 호환 서버", "Custom   ·   Whisper server"),
                    P("이미 운영 중인 서버가 있다면 음성 인식 주소 전체와 설치한 모델 이름을 적습니다. 예를 들어 주소 끝이 /v1/audio/transcriptions인지 확인하세요. 대화용 주소로는 소리를 받아쓸 수 없습니다. 요금과 외부 전송 여부는 서버마다 다릅니다.",
                       "Enter the speech endpoint and installed model, for example a URL ending in /v1/audio/transcriptions. A chat endpoint cannot transcribe audio. Billing and forwarding depend on your server."));
                return;
            case Topic.Translate:
                Header(P("번역   /   자막만 있을 때", "Translation   /   Existing subtitles"), P("이미 있는 자막을 한국어로 바꾸기", "Translate existing subtitles into Korean"),
                    P("예를 들어 영어 .srt가 있으면 한국어로 번역만 하기를 고르세요. 원문이 없다면 먼저 소리를 받아써야 합니다.",
                      "For an English .srt, choose Translate to Korean only. If no subtitles exist, transcribe the audio first."));
                Row(Sent,P("원문 자막과 번역 지시를 보냅니다. 소리와 영상은 보내지 않습니다.", "Subtitle text and instructions, without video or audio."));
                Row(Result,P("원문을 남기고 영상 옆에 한국어 .srt를 만듭니다.", "A Korean .srt next to the video. The original stays intact."));
                Row(Try, P("먼저 단가가 낮은 deepseek-flash로 번역해 보세요. 인물의 호칭이나 존댓말이 자주 바뀐다면 같은 대목을 deepseek-v4-pro와 비교하세요. 두 번 요청하면 각각 요금이 듭니다.",
                    "Start with lower-priced deepseek-flash. If names or formality keep changing, compare the same passage with deepseek-v4-pro. Each request is billed separately."));
                Row(P("번역이 빠지면", "Missing lines"), P("[AI 대기열]에서 해당 영상을 고르세요. [번역만 이어 하기…]가 보이면 새로 녹음을 보낼 필요가 없습니다. 원문과 기존 번역이 일치하면 남은 줄만 번역합니다. 별도 자막 파일을 다시 보낼 때는 요금을 확인하세요.",
                    "Select the video in the AI queue. Resume translation skips the audio step. Matching files let you translate only missing lines. Check the cost before resending a separate subtitle file."));
                PriceComparison(t);
                break;
            case Topic.Summary:
                Header(P("기본 AI   /   자막 요약", "General AI   /   Summary"), P("영상을 보기 전에 대화 내용 훑어보기", "Read a summary before watching"),
                    P("보낼 자막 확인을 눌러 대상을 살펴보세요. 한국어 자막이 있으면 우선 사용하고, 없으면 원문을 씁니다. 대사에 없는 장면은 알 수 없습니다.",
                    "Review the subtitles first. Korean takes priority over the original. Actions outside the dialogue may be missing."));
                Row(Sent,P("자막 전체의 대사와 요약 지시만 보냅니다. 긴 자막은 모델의 입력 한도를 넘을 수 있습니다.", "All dialogue plus instructions. Long transcripts may exceed the model’s input limit."));
                Row(Result,P("영상 옆 .summary.txt에 한국어로 저장합니다.", "A Korean .summary.txt beside the video."));
                Row(Try, P("짧은 자막이라면 deepseek-flash로 시작해 보세요. 긴 대화라면 전체 자막이 들어가는지 먼저 확인하고, 요약에서 누가 한 말인지 뒤바뀐 곳은 원문과 대조하세요.",
                    "Try deepseek-flash for short transcripts. For long conversations, check that all the text fits. Compare speaker attributions with the original."));
                break;
            case Topic.Chat:
                Header(P("기본 AI   /   질문과 대화", "General AI   /   Questions"), P("원하는 작업을 말로 설명하기", "Describe what you want to do"),
                    P("앨범이나 뷰어에서 Ctrl+I를 누르고 ‘바다 여행 원문 자막만 만들어 줘’처럼 적으세요. 제목만 적으면 먼저 파일을 찾습니다. 제목에 작업 이름이 들어 있으면 따옴표로 묶으세요.",
                      "Press Ctrl+I in the album or viewer and enter a request like “Summer trip transcribe”. A title alone searches. Put quotes around titles containing task words."));
                Row(Sent,P("AI 채팅은 이 PC에서 제목과 작업을 찾습니다. 외부에 음성이나 자막, 영상을 보낼 때는 먼저 확인합니다.",
                    "AI chat identifies titles and tasks locally. Uploads require confirmation."));
                Row(P("질문할 때", "Questions"), P("설정의 [내 AI에게 물어보기]에서 직접 질문하면 질문과 사용법, 단축키, 관련 설정값을 연결한 AI로 보냅니다. 주소나 비밀 키는 질문에 적지 마세요.",
                    "A direct question in [Ask my AI] sends the question, instructions, shortcuts and relevant settings to your connected AI. Omit addresses and secret keys."));
                Row(Result,P("번역만 요청하면 기존 원문 자막이 있는 영상만 처리합니다.", "Translation alone requires existing subtitles."));
                break;
        }
        if (t == Topic.Chat) Row(Try, P("파일을 찾을 때는 가입 없이 제목부터 입력하세요. 사용법을 물어볼 때는 이미 연결한 대화 모델이나 deepseek-flash를 쓸 수 있습니다.",
            "Search by title without signing up. For help questions, use your connected chat model or try deepseek-flash."));
        TextSetup(t);
        if (t != Topic.Translate) Jump(P("번역 비용과 모델 비교", "Compare translation costs"), Topic.Translate);
        Settings(t == Topic.Translate ? P("자막 번역 설정", "Translation settings") : P("기본 AI 설정", "General AI settings"), t == Topic.Translate ? "ai.subtitle" : "ai.chat");
        Providers();
    }

    void Providers() {
        Head(P("어느 회사의 모델을 쓸까요?", "Which provider fits?"));
        Say(P("모델은 회사가 제공하는 AI의 종류입니다. 목록은 계정에 따라 바뀝니다. 대화용 모델인지, 긴 자막이 한 번에 들어가는지, 글을 보내고 받을 때 각각 얼마인지 확인하세요.",
            "A model is a type of AI offered by a provider. Your account determines the list. Check chat support, how much text fits and the separate costs of sending and receiving text."));
        More(P("모델 이름이 낯설 때", "Reading model names"),
            P("자막을 번역하거나 요약하려면 글을 받고 글로 답하는 모델을 고르세요. 음성 인식용 Whisper나 사진용 모델은 여기에 쓰지 않습니다. 자동으로 고른 이름도 실행 전에 확인하세요. 같은 장면의 이름과 말투를 비교할 때는 언어와 자막 줄 수를 같게 두세요. 다시 요청하면 요금이 더 들 수 있습니다.",
              "Choose a model that accepts and returns text for translation or summaries. Whisper is for speech. Image models are for editing. Check the selected name before starting. Keep the same language and lines when comparing names or tone. Repeating requests may cost extra."));
        More(P("DeepSeek   ·   같은 자막으로 Flash와 Pro 비교", "DeepSeek   ·   Flash vs Pro on the same subtitles"),
            P("DeepSeek V4.1 Flash와 V4 Pro는 처음에 생각하기를 끄고 바로 번역합니다. 켜면 첫 자막이 늦어지고 요금이 늘 수 있습니다. 100만 토큰당 한가한 때–붐비는 때 요금은 Flash 입력 $0.15–0.30, 캐시 입력 $0.003–0.006, 출력 $0.60–1.20입니다. Pro는 입력 $0.66–1.32, 캐시 입력 $0.022–0.044, 출력 $1.98–3.96입니다.",
              "DeepSeek V4.1 Flash and V4 Pro start translating with thinking off. Enabling it may delay the first subtitle and increase costs. Off-peak to peak per million tokens for Flash: input $0.15–0.30, cached $0.003–0.006, output $0.60–1.20. Pro: input $0.66–1.32, cached $0.022–0.044, output $1.98–3.96."),
            (Keys,"https://platform.deepseek.com/api_keys"), (Rates,TextRate));
        More(P("ChatGPT 구독   ·   API 키 없이 로그인", "ChatGPT plan   ·   Sign in without an API key"),
            P("이미 구독 중이라면 기본 AI 설정에서 ChatGPT 구독 로그인을 선택하고 브라우저에서 연결한 뒤 계정에 표시된 모델을 고르세요. 구독 한도에 닿으면 기다려야 합니다. 이 연결로 음성 인식과 사진 편집을 결제할 수는 없습니다.",
                "With a subscription, choose Sign in with ChatGPT in general AI settings. Connect in your browser and choose an available model. Plan limits may require waiting. This connection does not cover speech recognition or photo editing."));
        More(P("OpenAI API   ·   GPT로 대화와 번역", "OpenAI API   ·   GPT for chat and translation"),
            P("프로젝트의 API 키와 대화용 모델을 고릅니다. 음성 인식과 번역에 같은 키를 쓰려면 작업창에서 저장된 OpenAI 키 사용을 선택합니다. 기능별 권한은 별개입니다. 사진 편집은 기본 AI 키로 지우기를 지원합니다. 구독 로그인으로는 음성·사진 API를 쓸 수 없습니다.",
                "Choose a project API key and a chat model. Choose the saved OpenAI key in the task window to share it between speech and text. Permissions vary by task. Photo removal can use the text API key. Signing in with a subscription does not cover speech or image APIs."),
            (Keys,"https://platform.openai.com/api-keys"),(Rates,"https://openai.com/api/pricing/"));
        More(P("Anthropic   ·   Claude로 긴 자막 요약", "Anthropic   ·   Summarize long subtitles with Claude"),
            P("Claude로 긴 대화의 흐름을 요약하려면 Console에서 키를 만들고 대화 모델을 고르세요. 전체 자막을 보내기 전에 입력 한도를 확인하세요. 한 번에 읽을 수 있는 양과 답변 길이는 다릅니다.",
                "For a Claude summary, create a Console key and choose a chat model. Check the input limit before sending a transcript. The reply has a separate length limit."),
            (Keys,"https://console.anthropic.com/settings/keys"), (Rates,"https://platform.claude.com/docs/en/about-claude/pricing"));
        More(P("Google   ·   Gemini 대화용과 사진용 구분", "Google   ·   Gemini for text and images"),
            P("이미 AI Studio를 쓴다면 결제할 프로젝트에서 키를 만드세요. 질문에는 글로 답하는 Gemini를 고르세요. gemini-2.5-flash-image는 사진 편집용입니다. 한도에 걸리면 키가 속한 프로젝트의 사용량을 확인하세요.",
              "If you use AI Studio, create a key in your billing project. Pick a text-response Gemini model for questions. gemini-2.5-flash-image is for photos. Check usage in the project owning the key."),
            (Keys,"https://aistudio.google.com/apikey"), (Rates,"https://ai.google.dev/gemini-api/docs/pricing"));
        More(P("xAI   ·   Grok에 쓸 팀과 권한 확인", "xAI   ·   Check team access for Grok"),
            P("팀에서 쓰는 Grok을 연결하려면 xAI Console에서 해당 팀의 키를 만들고 대화용 모델을 고르세요. 이름이 보여도 실행되지 않으면 팀의 모델 권한과 잔액을 확인하세요.",
              "To use your team’s Grok access, make a team key in xAI Console and choose a chat model. If a listed model fails, check team permissions and balance."),
            (Keys,"https://console.x.ai"), (P("모델 목록", "Models"),"https://docs.x.ai/docs/models"));
        More(P("OpenRouter   ·   한 키로 여러 회사 비교", "OpenRouter   ·   One key for multiple providers"),
            P("서로 다른 회사의 번역을 비교할 때 편합니다. 키를 만든 뒤 회사 이름까지 포함한 모델 이름을 고르세요. 글이 OpenRouter를 거쳐 다른 회사에도 전달될 수 있으므로 요금과 보관 조건을 함께 확인하세요.",
                "To compare translations, create a key and choose the full provider/model ID. Text may pass through OpenRouter to another provider. Check rates and retention for both."),
            (Keys,"https://openrouter.ai/keys"), (P("모델 목록", "Models"),"https://openrouter.ai/models"));
        More(P("직접 입력   ·   내 PC의 Ollama 등", "Custom   ·   Ollama on this PC"),
            P("이미 Ollama가 실행 중이라면 설치한 대화 모델 이름과 http://localhost:11434/v1/chat/completions 를 적습니다. 내 PC에서만 처리하려면 서버가 글을 다른 곳에 보내지 않는지 확인하세요. 긴 자막은 메모리가 부족할 수 있습니다.",
                "With Ollama running, enter the installed chat model and http://localhost:11434/v1/chat/completions. For local use check that the server does not forward text. Long transcripts can exhaust memory."));
    }

    void Setup() {
        Header(P("연결 도움말", "Connections"), P("가입부터 첫 요청까지", "From signup to your first request"),
            P("API 키는 앱이 내 계정으로 요청할 때 쓰는 비밀 코드입니다. 키를 가진 사람이 내 잔액을 쓸 수 있으니 채팅이나 문의에 적지 마세요.",
                "An API key lets the app use your account. Anyone holding it may spend your balance. Never paste it into chat or support messages."));
        Say(P("앱 구입비와 외부 서비스 요금은 별도입니다. 이미 원문 자막이 있다면 번역만 연결하세요. 사진을 내 PC에서 편집할 때는 아래 회사에 가입할 필요가 없습니다.",
            "External services charge separately from the app. Existing subtitles only need translation. Local photo editing needs none of these accounts."));
        SpeechSetup();
        TextSetup(Topic.Translate);
        Head(P("다른 회사에 연결하려면", "Connecting another provider"));
        Row("01", P("해당 기능의 회사 이름을 펼치고 가입·키 관리에서 로그인하세요. 프로젝트나 팀이 여러 개면 결제할 곳을 고르세요.",
            "Expand the provider under your task. Sign in via Account and keys. Select the project or team that will pay."));
        Row("02", P("API Keys에서 새 키를 만들어 복사하세요. 앱에서 같은 회사와 기능을 선택하고 키 칸에 붙여 넣은 뒤 키 저장을 누르세요. 이 Windows 계정에 암호화해 보관합니다.",
            "Create and copy a key under API Keys. Select the same service and task in the app, paste the key and press Save key. It is encrypted for this Windows account."));
        Row("03", P("결제 화면에서 무료 잔액과 사용 한도를 확인하세요. 선불이면 충전액과 자동 충전 여부, 후불이면 결제 수단과 지출 한도를 확인하세요. 승인 내역이 남아 있다면 다시 결제하기 전에 잔액부터 확인하세요.",
            "Check credits and limits under billing. For prepaid accounts, verify the amount and auto-recharge. For postpaid, check the payment method and spending limits. Check pending charges before retrying payment."));
        Row("04", P("모델과 보낼 자료, 예상 요금을 확인한 뒤 시작하세요. 금액이 미확인이면 공식 요금표를 보세요. 취소 전 처리분과 재시도도 비용이 들 수 있습니다.",
            "Review the model, data and estimate. If unknown, check official rates. Retries and work before cancellation may be billed."));
        Head(P("연결이 안 될 때", "Troubleshooting"));
        More(P("모델 조회와 실제 작업의 차이", "Listing models and running a task"),
            P("모델 조회는 파일을 보내지 않습니다. 주소만 입력해도 목록을 보여 주는 서버가 있고 키가 필요한 서버도 있습니다. 모델 이름이 보여도 실제 실행 권한과 잔액은 따로 확인해야 합니다. 언어 지원은 회사별로 모델과 음성 인식 언어를 함께 확인하세요.",
              "Listing models sends no files. Some servers require a key, others only an address. A listed model does not guarantee access or balance. Check language support for your speech model."));
        Row("401 / 403",P("회사와 키가 맞는지, 프로젝트에서 그 모델을 허용하는지 확인하세요. 키가 노출됐다면 회사 사이트에서 폐기하고 다시 만드세요.",
            "Check provider, key and project access. Revoke and replace exposed keys on the provider site."));
        Row("402", P("키를 만든 계정의 잔액과 결제 상태를 확인하세요.", "Check billing and credit on the account that owns the key."));
        Row("429", P("동시에 처리하는 편수를 줄이고 한도가 회복된 뒤 다시 시작하세요.", "Reduce parallel jobs and retry after the limit resets."));
        Row(P("모델 오류","Model"),P("모델 목록을 다시 불러오세요. 직접 입력했다면 모델 이름과 주소 끝까지 확인하세요.", "Refresh the list. Check custom model names and the entire endpoint."));
        Jump(P("음성 인식 회사 찾기", "Speech providers"), Topic.Speech);
        Jump(P("대화·번역 회사 찾기", "Chat and translation providers"), Topic.Translate);
        Jump(P("사진·영상 편집 회사 찾기", "Editing providers"), Topic.Edit);
    }
}
