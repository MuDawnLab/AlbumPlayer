namespace AlbumPlayer.Core;

/// <summary>Texts for the optional external AI connection and the 3 first-stage AI helpers.</summary>
public static class AiConnectTexts {
    public static readonly LocalText Work = new("AI 작업하기", "AI tasks");
    public static readonly LocalText Chapter = new("AI 연결 (선택)", "AI connection (optional)");
    /// <summary>The settings chapter for making subtitles from speech and translating them (apart from the general AI).</summary>
    public static readonly LocalText SubChapter = new("자막 만들기·번역", "Make & translate subtitles");
    public static readonly LocalText IntroTitle = new("API 키 없이 쓰는 것이 기본이에요", "Using Album Player without an API key is the default");
    public static readonly LocalText IntroLine1 = new(
        "처음에는 AI를 연결하지 않습니다. 사진과 영상을 보는 데는 API 키가 필요 없습니다.",
        "AI starts disconnected. Viewing photos and videos requires no API key.");
    public static readonly LocalText IntroLine2 = new(
        "이미 Gemini·ChatGPT·Claude 등을 쓰면서 남는 API 키나 사용량이 있는데 쓸 데가 없다면, 여기에 연결해서 말로 설정 바꾸기·자막 번역 같은 편의 기능을 바로 써 보세요.",
        "If you already use Gemini, ChatGPT or Claude and have spare API keys or credits sitting unused, connect them here to change settings in plain words or translate subtitles.");
    public static readonly LocalText IntroLine3 = new(
        "질문과 번역은 글을 보냅니다. 음성 인식은 소리를, 외부 편집은 사진이나 영상 구간을 보냅니다. 키는 이 Windows 계정에 암호화해 저장합니다.",
        "Questions and translation send text. Speech sends audio, and external editing sends photos or clips. Keys are encrypted for this Windows account.");

    public static readonly LocalText CreditsTitle = new(
        "구독과 API 요금은 어디에서 확인하나요?",
        "Where can I check my plan and API charges?");
    public static readonly LocalText CreditsGemini = new(
        "Gemini는 AI Studio에서 키를 만든 프로젝트와 결제 계정을 확인하세요. 구독에 포함된 혜택이 해당 API에 적용되는지 먼저 확인합니다.",
        "For Gemini, check the project linked to your key in AI Studio and verify that any subscription benefits apply to this API.");
    public static readonly LocalText CreditsClaude = new(
        "Claude는 Console에서 키를 만든 조직의 결제 내역을 확인하세요. 구독 혜택에 API 크레딧이 있으면 사용 기간과 남은 금액도 확인합니다.",
        "For Claude, check billing for the organization that issued your Console key. If your plan includes API credits, check their expiry and balance.");
    public static readonly LocalText CreditsPolicyNote = new(
        "각 회사의 프로모션 정책과 제공 금액은 바뀔 수 있으니, 본인 콘솔에서 실제 잔액과 만료일을 먼저 확인해 주세요.",
        "Promotional policies and credit amounts can change, so check your own console for your current balance and expiration date.");

    public static readonly LocalText OpenSettings = new("AI 연결 설정", "AI connection settings");
    public static readonly LocalText ApiKeyLabel = new("API 키 (이 컴퓨터에만 암호화 저장)", "API key (encrypted on this PC only)");
    public static readonly LocalText ApiKeyHint = new("여기에 API 키를 붙여 넣으세요", "Paste your API key here");
    public static readonly LocalText ApiKeyOptionalHint = new("비워도 돼요 (로컬 Ollama 등 키가 필요 없는 서버)", "Optional (leave blank for local Ollama or servers without a key)");
    public static readonly LocalText SaveKey = new("키 저장", "Save key");
    public static readonly LocalText ClearKey = new("키 지우기", "Clear key");
    public static readonly LocalText KeySaved = new("Windows 계정 전용 암호화로 안전하게 저장했어요 (그대로 저장 안 함)", "Saved securely with Windows account encryption (never stored as plain text)");
    public static readonly LocalText KeySaveFailed = new("API 키를 암호화해 저장하지 못했어요. 폴더 권한이나 Windows 계정 암호화 상태를 확인해 주세요.", "Could not encrypt and save the API key. Please check folder permissions or your Windows account encryption status.");
    public static readonly LocalText KeyCleared = new("저장된 API 키를 지웠어요", "Saved API key cleared");
    public static readonly LocalText KeyMissing = new("아직 저장된 API 키가 없어요", "No API key saved yet");
    public static readonly LocalText KeyPresent = new("암호화된 API 키가 저장되어 있어요", "An encrypted API key is saved");
    public static readonly LocalText ModelLabel = new("사용할 모델 이름", "Model name to use");
    public static readonly LocalText DefaultModel = new("기본값: {0}", "Default: {0}");
    public static readonly LocalText ModelTypeHint = new("사용할 모델 이름을 입력하거나 아래 [내 키로 모델 불러오기]로 고르세요", "Type a model name or pick one via [Load models with my key] below");
    public static readonly LocalText CustomNeedModel = new("모델 이름이 비어 있어요. [내 키로 모델 불러오기]를 누르거나 사용할 모델 이름을 직접 입력해 주세요.", "Model name is empty. Click [Load models with my key] or type the model name to use.");
    public static readonly LocalText ModelsAutoLoadHint = new("API 키를 저장하면 이 키로 쓸 수 있는 최신 모델 목록을 자동으로 불러와요.", "Save your API key to automatically load the latest models available for your key.");
    public static readonly LocalText UseDefault = new("기본값 쓰기", "Use default");
    public static readonly LocalText RecommendedBadge = new("{0} (추천)", "{0} (Recommended)");
    public static readonly LocalText LoadModels = new("내 키로 모델 불러오기", "Load models with my key");
    public static readonly LocalText RefreshModels = new("새로고침", "Refresh");
    public static readonly LocalText ManualModelInput = new("직접 입력", "Type manually");
    public static readonly LocalText HideManualInput = new("입력 칸 숨기기", "Hide manual input");
    public static readonly LocalText LoadingModels = new("사용 가능한 모델 목록을 불러오는 중…", "Loading available models…");
    public static readonly LocalText ModelsLoaded = new("모델 {0}개를 불러왔어요. 아래에서 고르거나 직접 입력하세요.", "Loaded {0} models. Pick one below or type any model name.");
    public static readonly LocalText ModelsLoadedCompact = new("모델 {0}개를 불러왔어요.", "Loaded {0} models.");
    /// <summary>The kept model is not in the list just read: the provider's default (or the list's first) is chosen instead.</summary>
    public static readonly LocalText ModelReplaced = new("{0} 모델은 이 제공자의 목록에 없어서 {1} 모델로 바꿨어요.", "{0} isn't in this provider's list, so it was changed to {1}.");
    public static readonly LocalText SttDeepgramListFallback = new("Deepgram에서 모델 목록을 받지 못해 기본 모델 {0}개를 보여 줘요. {1}", "Couldn't get the model list from Deepgram, so the {0} usual models are shown. {1}");
    public static readonly LocalText ModelPickHint = new("불러온 모델에서 고르기…", "Pick from loaded models…");
    public static readonly LocalText ModelPickNeedKey = new("API 키를 저장하면 모델 목록이 자동으로 채워져요", "Save your API key to load models automatically");
    public static readonly LocalText ModelPickChatGptHint = new("로그인하면 사용 가능한 모델이 자동으로 채워져요", "Sign in to load available models automatically");
    public static readonly LocalText ModelsNeedKey = new("API 키(또는 서버 주소)를 먼저 저장해 주세요.", "Please save an API key (or endpoint URL) first.");
    public static readonly LocalText ModelsEmpty = new("불러올 수 있는 모델이 없어요. 모델 이름을 직접 입력해 주세요.", "No available models were returned. Please type a model name directly.");
    public static readonly LocalText ModelsTimeout = new("모델 목록을 불러오는 데 시간이 너무 오래 걸렸어요(30초). 잠시 뒤 다시 시도하거나 모델 이름을 직접 입력해 주세요.", "Loading the model list timed out (30 s). Please try again in a moment or type a model name directly.");
    public static readonly LocalText ModelsInvalidUrl = new("서버 주소 형식이 올바르지 않아요. 주소를 다시 확인해 주세요.", "The endpoint URL format is invalid. Please check the address.");
    public static readonly LocalText ModelsError = new("모델 목록을 불러오지 못했어요: {0}", "Could not load models: {0}");
    public static readonly LocalText ModelsCancelled = new("모델 목록 불러오기를 취소했어요.", "Cancelled loading models.");
    public static readonly LocalText EndpointLabel = new("OpenAI 호환 서버 주소", "OpenAI-compatible endpoint URL");
    public static readonly LocalText EndpointHint = new("예: http://localhost:11434/v1/chat/completions", "e.g. http://localhost:11434/v1/chat/completions");
    public static readonly LocalText TestConnection = new("연결 시험", "Test connection");
    public static readonly LocalText Testing = new("연결을 확인하는 중…", "Testing connection…");
    public static readonly LocalText TestOk = new("연결됐어요. 이제 AI 편의 기능을 바로 쓸 수 있어요.", "Connected. You can use the AI helpers right away.");
    public static readonly LocalText TestCancelled = new("연결 시험을 취소했어요.", "Cancelled connection test.");
    public static readonly LocalText TestError = new("연결 시험 중 오류가 났어요: {0}", "Connection test error: {0}");

    // Staged 1->2->3->4 AI connection UI & ChatGPT subscription OAuth
    public static readonly LocalText OfflineShortLine = new(
        "기본 AI는 처음에 꺼져 있습니다. 연결하지 않아도 사진과 영상을 볼 수 있습니다.",
        "General AI starts off. You can view photos and videos without connecting.");
    public static readonly LocalText Step1GeneralTitle = new("1단계. AI 연결 방식 고르기", "Step 1. Choose how to connect AI");
    public static readonly LocalText ModeOff = new("끄기 (기본 · 오프라인)", "Off (default · offline)");
    public static readonly LocalText ModeChatGpt = new("ChatGPT 구독 로그인", "Sign in with ChatGPT");
    public static readonly LocalText ModeApiKey = new("API 키 사용", "Use API key");

    public static readonly LocalText Step2CompanyTitle = new("2단계. 사용할 AI 회사 고르기", "Step 2. Choose an AI provider");
    public static readonly LocalText ChipClaude = new("클로드", "Claude");
    public static readonly LocalText ChipOpenAi = new("OpenAI", "OpenAI");
    public static readonly LocalText ChipGemini = new("제미나이", "Gemini");
    public static readonly LocalText ChipDeepSeek = new("딥시크", "DeepSeek");
    public static readonly LocalText ChipGrok = new("Grok", "Grok");
    public static readonly LocalText ChipOpenRouter = new("OpenRouter", "OpenRouter");
    public static readonly LocalText ChipCustom = new("+ 다른 AI 추가", "+ Add custom AI");
    public static readonly LocalText ChipChatGpt = new("ChatGPT 구독", "ChatGPT plan");

    public static readonly LocalText Step3ConnectTitle = new("3단계. 연결 및 모델 설정", "Step 3. Connection & model");
    public static string ModelVersion(string provider, string model) {
        if (provider != AppSettings.AiDeepSeek) return "";
        return AppSettings.CurrentAiModelName(provider, model).ToLowerInvariant() switch {
            "" or "deepseek-flash" => L.P("지금 버전: DeepSeek V4.1 Flash", "Current version: DeepSeek V4.1 Flash"),
            "deepseek-v4-pro" => L.P("지금 버전: DeepSeek V4 Pro", "Current version: DeepSeek V4 Pro"),
            _ => ""
        };
    }
    public static readonly LocalText EffortLabel = new("생각하기", "Reasoning effort");
    public static readonly LocalText EffortHint = new("추론 모델의 생각 깊이를 정해요 (미지원 모델에서는 자동 제외).", "Controls thinking depth on reasoning models (safely ignored if unsupported).");
    public static readonly LocalText EffortAutoLabel = new("자동 (기본)", "Auto (default)");
    public static readonly LocalText EffortLowLabel = new("낮음", "Low");
    public static readonly LocalText EffortMediumLabel = new("보통", "Medium");
    public static readonly LocalText EffortHighLabel = new("높음", "High");

    public static readonly LocalText ChatGptStepTitle = new("2단계. ChatGPT 구독 계정 연결", "Step 2. Connect your ChatGPT subscription");
    public static readonly LocalText ChatGptNotSignedIn = new("로그인 안 됨", "Not signed in");
    public static readonly LocalText ChatGptSignedInAs = new("ChatGPT 요금제 사용 중 ({0})", "Using ChatGPT plan ({0})");
    public static readonly LocalText ChatGptSignedInNoEmail = new("ChatGPT 요금제 사용 중", "Using ChatGPT plan");
    public static readonly LocalText ChatGptNoPlanScope = new("로그인됨 ({0}) · 요금제 사용 권한이 필요해요", "Signed in ({0}) · plan usage permission needed");
    public static readonly LocalText ChatGptSignInBtn = new("ChatGPT로 로그인", "Sign in with ChatGPT");
    public static readonly LocalText ChatGptSigningIn = new("브라우저에서 ChatGPT 로그인을 기다리는 중…", "Waiting for ChatGPT sign-in in your browser…");
    public static readonly LocalText ChatGptCancelSignIn = new("로그인 취소", "Cancel sign-in");
    public static readonly LocalText ChatGptSignOutBtn = new("로그아웃", "Sign out");
    public static readonly LocalText ChatGptSigningOut = new("로그아웃 중…", "Signing out…");
    public static readonly LocalText ChatGptSignedOut = new("ChatGPT 계정에서 로그아웃했어요.", "Signed out of ChatGPT.");
    public static readonly LocalText ChatGptOtherAccount = new("다른 계정으로", "Switch account");
    public static readonly LocalText ChatGptGrantPlan = new("요금제 권한 다시 받기", "Grant plan permission");
    public static readonly LocalText ChatGptManageUsage = new("사용량 관리", "Manage usage");
    public static readonly LocalText ChatGptLoadModels = new("내 계정 모델 불러오기", "Load my account models");
    public static readonly LocalText ChatGptAutoLoadHint = new("로그인하면 이 계정으로 쓸 수 있는 최신 모델 목록을 자동으로 불러와요.", "Once signed in, available models for your account load automatically.");
    public static readonly LocalText ChatGptUsageNote = new(
        "토큰은 이 컴퓨터의 Windows 계정 전용 암호화로만 저장해요. 요금제 사용량이 다 차면 다른 결제로 몰래 전환하지 않고 알려 드려요.",
        "Tokens are encrypted locally for your Windows account only. If your plan limit is reached, Album Player never silently switches billing.");

    public static readonly LocalText FoldKeyGuideOpen = new("API 키 발급 안내 ▾", "API key setup guide ▾");
    public static readonly LocalText FoldKeyGuideClose = new("API 키 발급 안내 ▴", "API key setup guide ▴");
    public static readonly LocalText FoldCreditsOpen = new("구독 크레딧 안내 ▾", "Subscription API credits ▾");
    public static readonly LocalText FoldCreditsClose = new("구독 크레딧 안내 ▴", "Subscription API credits ▴");

    public static readonly LocalText SubStep1Title = new("1단계. 자막 번역 AI 고르기", "Step 1. Choose subtitle translation AI");
    public static readonly LocalText SubNotChosen = new("고르지 않음", "Not chosen");
    public static readonly LocalText SubNoneYet = new("아직 고르지 않았어요. 번역 AI를 고르거나 ‘AI 연결 (선택)’에서 기본 AI를 연결하면 번역할 수 있어요.",
        "Not chosen yet. Choose a translation AI, or connect a general AI in ‘AI connection (optional)’, to translate.");
    public static readonly LocalText SubStep2Title = new("2단계. 자막 번역 AI 연결하기", "Step 2. Connect the translation AI");
    public static readonly LocalText SubStep3FoldOpen = new("3단계. 번역 세부 정하기 ▾", "Step 3. Translation details ▾");
    public static readonly LocalText SubStep3FoldClose = new("3단계. 번역 세부 정하기 ▴", "Step 3. Translation details ▴");

    public static readonly LocalText SttStep1Title = new("1단계. 자막 만들기 음성 인식", "Step 1. Subtitle speech-to-text");
    public static readonly LocalText SttModeOff = new("사용 안 함 (기본 · 오프라인)", "Off (default · offline)");
    public static readonly LocalText SttStep2Title = new("2단계. 음성 인식 연결 및 모델 설정", "Step 2. Speech-to-text connection & model");
    public static readonly LocalText SttStep3Title = new("3단계. 영상 음성 언어 힌트", "Step 3. Spoken language hint");
    public static readonly LocalText SttStep4FoldOpen = new("4단계. 자막 줄 끊기 세부 정하기 ▾", "Step 4. Line splitting details ▾");
    public static readonly LocalText SttStep4FoldClose = new("4단계. 자막 줄 끊기 세부 정하기 ▴", "Step 4. Line splitting details ▴");
    public static readonly LocalText FoldSttGuideOpen = new("음성 인식 API 키 발급 안내 ▾", "Speech-to-text API key guide ▾");
    public static readonly LocalText FoldSttGuideClose = new("음성 인식 API 키 발급 안내 ▴", "Speech-to-text API key guide ▴");

    // Direct ask (Feature 1)
    public static readonly LocalText DirectTitle = new("AI에게 바로 물어보기 · 말로 설정 바꾸기", "Ask AI directly · change settings or search");
    public static readonly LocalText DirectHint = new("예: 어두운 테마로 바꾸고 4K 렉 줄이기 켜 줘 / 여행 사진 찾아 줘", "e.g. Switch to dark theme and turn on 4K lag reduction / Search for travel");
    public static readonly LocalText DirectAsk = new("AI에게 바로 물어보기", "Ask AI directly");
    public static readonly LocalText DirectAsking = new("AI에게 물어보는 중…", "Asking AI…");
    public static readonly LocalText DirectSafeNote = new("질문과 앱 사용법 안내, 설정 목록·현재 값만 보내요. 사진·영상·파일 이름은 보내지 않아요.", "Sends only your question, the app's how-to guide and setting names/values. No photos, videos or file names are sent.");
    public static readonly LocalText DirectApply = new("제안 적용하기", "Apply suggestions");
    public static readonly LocalText DirectApplied = new("제안을 적용했어요.", "Applied the suggestions.");
    public static readonly LocalText DirectSearchPreview = new("앨범창 검색어: \"{0}\"", "Album search: \"{0}\"");
    public static readonly LocalText DirectNoChanges = new("바꿀 설정 제안은 없어요.", "No setting changes proposed.");
    public static readonly LocalText CopyGuide = new("사용법 복사하기", "Copy guide");

    // Subtitle AI (Feature 2)
    public static readonly LocalText SubButton = new("AI 번역·다듬기", "AI translate · polish");
    public static readonly LocalText SubTip = new("영상 파일은 보내지 않고 자막 글자만 보내 번역·정리한 뒤, 원본을 덮어쓰지 않고 옆에 새 .srt 파일로 저장해요.", "Sends only the subtitle text (never the video), saves a new .srt file beside the original without overwriting it, and opens it.");
    public static readonly LocalText SubToKo = new("한국어로 번역 (새 .srt 저장)", "Translate to Korean (save new .srt)");
    public static readonly LocalText SubToEn = new("영어로 번역 (새 .srt 저장)", "Translate to English (save new .srt)");
    public static readonly LocalText SubPolish = new("오타·줄바꿈 다듬기 (새 .srt 저장)", "Polish typos & line breaks (save new .srt)");
    public static readonly LocalText SubProgress = new("AI로 자막 처리 중… ({0}/{1} 묶음)", "Processing subtitles with AI… (chunk {0}/{1})");
    public static readonly LocalText SubProgressPercent = new("자막 번역 중 ({0}/{1} 묶음, {2}%)", "Translating subtitles (chunk {0}/{1}, {2}%)");
    public static readonly LocalText SubPolishPercent = new("자막 다듬는 중 ({0}/{1} 묶음, {2}%)", "Polishing subtitles (chunk {0}/{1}, {2}%)");
    public static readonly LocalText SubSaving = new("자막 파일 저장 중…", "Saving subtitle file…");
    public static readonly LocalText SubJobTitleKo = new("자막 번역 (한국어): {0}", "Translate subtitles (Korean): {0}");
    public static readonly LocalText SubJobTitleEn = new("자막 번역 (영어): {0}", "Translate subtitles (English): {0}");
    public static readonly LocalText SubJobTitlePolish = new("자막 다듬기 (AI): {0}", "Polish subtitles (AI): {0}");
    public static readonly LocalText SubDoingTranslate = new("자막 번역 중", "Translating subtitles");
    public static readonly LocalText SubDoingPolish = new("자막 다듬는 중", "Polishing subtitles");
    public static readonly LocalText SubQueued = new("자막 번역 작업을 대기열에 올렸어요.", "Added subtitle translation to the queue.");
    public static readonly LocalText SubAlreadyTranslating = new("이 자막 파일은 이미 번역·다듬는 중이에요. 작업 대기열에서 진행 상황을 볼 수 있어요.", "This subtitle file is already being translated or polished. Check progress in the queue.");
    public static readonly LocalText SubDone = new("새 자막 파일로 저장하고 불러왔어요: {0}", "Saved as a new subtitle file and loaded: {0}");
    public static readonly LocalText SubDonePartial = new("새 자막 파일로 저장하고 불러왔어요: {0} (일부 {1}개 구간은 오류·거절로 원문을 유지했어요)", "Saved as a new subtitle file and loaded: {0} ({1} chunk(s) kept original text due to error or refusal)");
    public static readonly LocalText SubPartialSaved = new("{0}개 묶음 중 {1}개까지 저장했어요 ({2}) — 사유: {3}", "Saved {1} of {0} chunks ({2}) — reason: {3}");
    public static readonly LocalText SubNeedAi = new("설정 › 자막 만들기·번역 › 자막 번역에서 번역 AI를 연결하면 자막을 번역하거나 다듬을 수 있어요.", "Connect a translation AI in Settings › Make & translate subtitles › Subtitle translation to translate or polish subtitles.");
    /// <summary>No translation AI chosen: the general AI does it, and this one line says so.</summary>
    public static readonly LocalText SubFallbackGeneral = new("자막 번역 AI를 고르지 않아서 기본 AI({0})로 번역해요. 설정 › 자막 만들기·번역 › 자막 번역에서 따로 고를 수 있어요.",
        "No subtitle translation AI is chosen, so the general AI ({0}) translates. You can choose one in Settings › Make & translate subtitles › Subtitle translation.");
    public static readonly LocalText SubCancelled = new("자막 처리를 취소했어요.", "Cancelled subtitle processing.");
    public static readonly LocalText SubAiKeyReused = new("이 제공자의 저장된 API 키를 그대로 써요 (새 키를 입력해 바꿀 수도 있어요)", "Using the saved API key for this provider (you can also enter a new key to replace it)");
    public static readonly LocalText SubAiCurrentLabel = new("번역 AI: {0}", "Translation AI: {0}");
    public static readonly LocalText SubPreScanning = new("호칭과 말투를 살펴보고 있습니다 · {0}초", "Checking names and tone · {0}s");
    public static readonly LocalText SubPreScanSkipped = new("호칭과 말투에 대한 답을 받지 못해 바로 번역합니다.", "No style notes were available. Continuing with translation.");
    public static readonly LocalText SubPreScanTitle = new("번역 전에 호칭과 말투 살펴보기", "Check names and tone before translating");
    public static readonly LocalText SubPreScanTip = new("기존 원문을 미리 살펴보면 첫 자막이 늦게 나오고 요금이 더 들 수 있습니다. 영상에서 자막을 만들 때는 첫 대사부터 바로 번역합니다. 긴 자막은 일부 줄을 골라 보냅니다. 답이 없으면 바로 번역합니다.", "Scanning existing subtitles may delay the first line and cost extra. New subtitles from video start translating immediately. Long transcripts are sampled. Translation continues without a reply.");
    public static readonly LocalText SubThinking = new("{0} · 생각하는 중… ({1}초)", "{0} · Thinking… ({1}s)");
    public static readonly LocalText SubWritingLines = new("{0} · 번역문 쓰는 중… ({1}초 · {2}/{3}줄)", "{0} · Writing lines… ({1}s · {2}/{3} lines)");
    public static readonly LocalText SubSplittingRetry = new("일부 구간({0}줄)을 절반으로 나눠 다시 시도하는 중…", "Splitting a batch ({0} lines) in half and retrying…");
    public static readonly LocalText QueueShowLog = new("과정 보기", "Show progress");
    public static readonly LocalText QueueHideLog = new("과정 접기", "Hide progress");
    public static readonly LocalText QueueOpenPartial = new("중간 파일 열기", "Open partial file");
    public static readonly LocalText QueueOpenPartialTip = new("지금까지 저장된 .srt 자막 파일을 기본 프로그램으로 열어요.", "Opens the .srt subtitle file saved so far in your default app.");
    public static readonly LocalText QueueLogMemoTitle = new("전체 훑기 메모 (인물·호칭·말투)", "Pre-scan memo (characters & tone)");
    public static readonly LocalText QueueLogEmpty = new("아직 생성된 줄이 없어요. AI가 응답을 보내면 여기에 한 줄씩 나타나요.", "No lines generated yet. Lines will appear here as the AI responds.");
    public static readonly LocalText QueueLogCount = new("지금까지 {0:N0}줄", "{0:N0} lines so far");

    // Speech-to-text auto subtitle generation (Deepgram / Groq Whisper / OpenAI-compatible)
    public static readonly LocalText SttDeepgramGuideTitle = new(
        "Deepgram으로 원문 자막 만들기",
        "Transcribe with Deepgram");
    public static readonly LocalText SttDeepgramGuideLine1 = new(
        "가입 혜택과 남은 무료분은 계정마다 다를 수 있습니다. 사용 전에 결제 화면에서 잔액과 만료일을 확인하세요.",
        "Check your billing page for your balance and expiry before starting. Credits vary by account.");
    public static readonly LocalText SttDeepgramGuideLine2 = new(
        "모델을 비워 두면 nova-3를 사용합니다. nova-2나 Whisper Large를 고를 때도 녹음 언어를 지원하는지 확인하세요.",
        "The app uses nova-3 if you leave the model blank. Check language support if you choose nova-2 or Whisper Large.");
    public static readonly LocalText SttDeepgramStep1 = new("[[Deepgram 콘솔 열기]]에서 키를 만들 프로젝트를 고릅니다.", "Choose a project via [[Open Deepgram Console]].");
    public static readonly LocalText SttDeepgramStep2 = new("Settings → API Keys → Create a New API Key에서 이름과 만료일을 확인하고 Create Key를 누르세요.", "Go to Settings → API Keys → Create a New API Key. Check the name and expiry, then choose Create Key.");
    public static readonly LocalText SttDeepgramStep3 = new("창을 닫기 전에 키를 복사하세요. 앱으로 돌아와 Deepgram의 ‘자막 API 키’ 칸에 붙여 넣고 [[키 저장]]을 누르세요.", "Copy the key before closing. Return to the app, paste it into Deepgram’s ‘Subtitle API key’ field and click [[Save key]].");
    public static readonly LocalText SttOpenDeepgram = new("Deepgram 콘솔 열기", "Open Deepgram Console");
    public static readonly LocalText SttDeepgramKeyHint = new("여기에 Deepgram API 키를 붙여 넣으세요", "Paste your Deepgram API key here");

    public static readonly LocalText SttGuideTitle = new("영상에서 자막 자동 생성 (Groq Whisper · 선택)", "Auto-generate subtitles from video (Groq Whisper · optional)");
    public static readonly LocalText SttGuideLine1 = new("말소리를 듣고 단어별 시간에 맞춰 자막을 나눕니다. 필요한 시간은 영상 길이와 서비스 상태에 따라 다릅니다.", "Speech is split into cues using word times. Processing time varies with duration and service conditions.");
    public static readonly LocalText SttGuideLine2 = new("기본 모델은 whisper-large-v3-turbo입니다. whisper-large-v3와 요금이 다릅니다. 무료 한도와 남은 사용량은 Groq 계정에서 확인하세요.", "The default is whisper-large-v3-turbo. The rate differs for whisper-large-v3. Check limits and remaining usage in your Groq account.");
    public static readonly LocalText SttGuideLine3 = new(
        "음성 인식에는 영상에서 추출한 소리만 보냅니다. 번역까지 선택하면 자막과 번역 지시를 번역 서비스에 따로 보냅니다. 키는 이 Windows 계정으로 암호화해 저장합니다.",
        "Speech recognition sends extracted audio only. Translation separately sends subtitles and instructions to the translation service. Keys are encrypted for this Windows account.");
    public static readonly LocalText SttStep1 = new("아래 [[Groq 콘솔 열기]]를 눌러 Google 계정으로 로그인해요.", "Click [[Open Groq Console]] below and sign in with your Google account.");
    public static readonly LocalText SttStep2 = new("왼쪽 메뉴에서 API Keys를 눌러요.", "Click API Keys in the left menu.");
    public static readonly LocalText SttStep3 = new("Create API Key를 눌러 적당한 이름(예: AlbumPlayer)을 적고 만들어요.", "Click Create API Key, enter any name (e.g. AlbumPlayer), and create it.");
    public static readonly LocalText SttStep4 = new("만들어진 gsk_… 키를 복사해 아래 ‘자막 API 키’ 칸에 붙여 넣고 [[키 저장]]을 누르면 끝이에요.", "Copy the generated gsk_… key, paste it into the ‘Subtitle API key’ box below, and click [[Save key]].");
    public static readonly LocalText SttOpenGroq = new("Groq 콘솔 열기", "Open Groq Console");
    public static readonly LocalText SttKeyLabel = new("자막 API 키 (이 컴퓨터에만 암호화 저장)", "Subtitle API key (encrypted on this PC only)");
    public static readonly LocalText SttKeyHint = new("여기에 gsk_… 또는 API 키를 붙여 넣으세요", "Paste your gsk_… or API key here");
    public static readonly LocalText SttEndpointLabel = new("자막 음성 인식 서버 주소 (OpenAI 호환)", "Subtitle speech-to-text endpoint URL (OpenAI-compatible)");
    public static readonly LocalText SttEndpointHint = new("예: http://localhost:8080/v1/audio/transcriptions", "e.g. http://localhost:8080/v1/audio/transcriptions");
    public static readonly LocalText SttMenuButton = new("자막 만들기 (AI)", "Generate subtitles (AI)");
    public static readonly LocalText SttExplorerButton = new("영상에서 자막 만들기 (AI)", "Generate subtitles from video (AI)");
    public static readonly LocalText SttMenuTip = new(
        "음성만 인식 서버로 보냅니다. 번역을 켜면 원문을 번역 서비스로 보내고 결과가 오는 대로 보여 줍니다. 전체 교정은 원문과 초벌 번역을 다시 보내므로 추가 요금이 들 수 있습니다. 설정 › 자막 만들기·번역에서 끌 수 있습니다. 직접 넣은 자막은 그대로 둡니다.",
        "Only audio goes to the speech service. With translation on, text goes to your translator and appears as it arrives. Full review sends the original and draft again and may cost extra. Turn it off under Settings › Make & translate subtitles. Your own subtitles are kept.");
    public static readonly LocalText SttNeedKey = new(
        "자막을 자동으로 만들려면 설정의 [자막 만들기·번역] › [자막 만들기 (음성 인식)]에서 Deepgram이나 Groq 등 음성 인식 API 키를 먼저 저장해 주세요.",
        "To auto-generate subtitles, save a speech-to-text API key (such as Deepgram or Groq) in Settings › [Make & translate subtitles] › [Make subtitles (speech to text)] first.");
    public static readonly LocalText SttJobTitle = new("자막 만들기 (AI): {0}", "Generate subtitles (AI): {0}");
    public static readonly LocalText SttDoing = new("자막 만드는 중", "Generating subtitles");
    public static readonly LocalText SttNoAudio = new("이 영상에서 소리 트랙을 찾지 못했어요.", "No audio track was found in this video.");
    public static readonly LocalText SttEmptyResult = new("인식된 대사가 없어 자막 파일을 만들지 않았어요.", "No speech was recognized, so no subtitle file was created.");
    public static readonly LocalText SttCancelled = new("자막 만들기를 취소했어요.", "Cancelled subtitle generation.");
    public static readonly LocalText SttSaveFailed = new("자막 파일({0})을 저장하지 못했어요: {1}", "Could not save subtitle file ({0}): {1}");
    public static readonly LocalText SttFailed = new("자막 만들기 실패: {0}", "Subtitle generation failed: {0}");
    public static readonly LocalText SttFfmpegMissing = new("FFmpeg 도구를 찾지 못했어요.", "FFmpeg tool was not found.");
    public static readonly LocalText SttNoCredit = new(
        "이 음성 인식 서비스의 크레딧이나 잔액이 없어요. 그 서비스에서 확인한 뒤 다시 시도해 주세요.",
        "This speech-to-text service has no credit or balance left. Check it there and try again.");
    public static readonly LocalText SttTooMany = new(
        "음성 인식 서비스에 요청이 한꺼번에 몰렸어요. 잠시 뒤 다시 시도해 주세요.",
        "Too many requests at once for the speech-to-text service. Please try again in a moment.");

    // One press: pieces recognised and translated as they come
    public static readonly LocalText SttChooseButton = new("자막 옵션 선택…", "Subtitle options…");
    public static readonly LocalText SttChooseTip = new(
        "이번에만 음성 인식 서비스나 번역 AI, 모델, 언어를 다르게 골라서 만들어요. 여기서 고른 것은 설정에 저장하지 않아요.",
        "Choose another speech-to-text service, translation AI, model or language for this time only. What you choose here is not saved in the settings.");
    public static readonly LocalText MakeAlready = new("이 영상의 자막은 이미 만들고 있어요. 되는 대로 화면에 나와요.", "Subtitles for this video are already being made. They appear as they are ready.");
    public static readonly LocalText MakeStarted = new("자막을 만들기 시작했어요. 완성된 부분부터 화면에 나와요.", "Started making subtitles. They appear as they are ready.");
    public static readonly LocalText MakeNoTranslateAi = new(
        "번역 AI가 연결돼 있지 않아서 번역 없이 자막만 만들어요. 설정 › 자막 만들기·번역 › 자막 번역에서 연결할 수 있어요.",
        "No translation AI is connected, so subtitles are made without translation. You can connect one in Settings › Make & translate subtitles › Subtitle translation.");
    public static readonly LocalText MakeHearing = new("{0}부터 듣는 중 ({1}%)", "{0} · Listening ({1}%)");
    public static readonly LocalText MakeTurnWait = new("음성 인식 차례를 기다리는 중 (다른 영상이 먼저예요)", "Waiting for speech recognition (another video is first)");
    public static readonly LocalText MakeLimitWait = new("{0} 한도에 걸려 기다리는 중 · {1} 뒤 이어서 해요", "{0} limit reached · going on in {1}");
    public static readonly LocalText MakeOwnServer = new("연결한 서버", "Your server");
    public static readonly LocalText MakeSkipTranslate = new("영상의 말이 이미 번역할 언어라서 번역하지 않았어요.", "The video is already in that language, so it was not translated.");
    public static readonly LocalText MakeDone = new("자막을 만들었어요: {0}", "Made subtitles: {0}");
    public static readonly LocalText MakeKeptYours = new("원래 있던 자막은 그대로 두고, 새 자막은 {0} 파일로 저장했어요.", "Your own subtitles were left as they were; saved as {0}.");
    public static readonly LocalText MakeLinesLeft = new("{0}줄이 남았습니다. 원문 파일({1})을 남겨 두었습니다. 다시 시작하면 빠진 줄만 번역합니다.", "{0} lines remain. The original ({1}) is saved. Restart to translate the missing lines.");
    public static readonly LocalText MakePartial = new("자막을 {0}%까지만 만들었어요. 다시 누르면 만든 부분은 건너뛰고 이어서 해요. 사유: {1}", "Only {0}% of the subtitles were made. Press again to go on; finished parts are not redone. Reason: {1}");
    public static readonly LocalText MakeTranslateStopped = new("번역을 다 하지 못해 원문 자막을 남겨 두었어요 ({0}). 다시 누르면 번역만 다시 해요. 사유: {1}", "The translation could not be finished, so the original is kept ({0}). Press again to translate only. Reason: {1}");
    public static readonly LocalText MakeChapter = new("자막 만들기를 누르면", "When you press Generate subtitles");
    public static readonly LocalText MakeSectionWords = new(
        "[자막 만들기]를 한 번 누르면 묻지 않고 아래에 정해 둔 대로 해요. 번역이 끝난 부분부터 화면에 띄워요.",
        "One press of [Generate subtitles] does what is set below, without asking. Translated subtitles appear as they are ready.");
    public static readonly LocalText MakeFoldOpen = new("세부 조정 보기", "Show details");
    public static readonly LocalText MakeFoldClose = new("세부 조정 접기", "Hide details");
    public static readonly LocalText MakeSwitchAi = new("{0}가 번역을 다 하지 못해 {1}로 남은 부분을 이어서 해요.", "{0} did not finish the translation, so {1} goes on with the rest.");

    // Subtitle generation quick dialog
    public static readonly LocalText SttDialogTitle = new("자막 옵션 선택", "Subtitle options");
    public static readonly LocalText SttDialogOnce = new("여기서 고른 것은 이번에만 써요. 늘 쓰는 것은 설정에서 바꿔요.", "What you choose here is used this time only. Change the usual choices in the settings.");
    public static readonly LocalText SttDialogTranslateAi = new("번역 AI", "Translation AI");
    public static readonly LocalText SttDialogTranslateModel = new("번역 모델: {0}", "Translation model: {0}");
    public static readonly LocalText SttDialogNoAi = new("연결된 번역 AI가 없어서 번역 없이 자막만 만들 수 있어요.", "No translation AI is connected, so subtitles can only be made without translation.");
    public static readonly LocalText SttDialogOpenAiSettings = new("번역 AI 설정…", "Translation AI settings…");
    public static readonly LocalText SttDialogProvider = new("음성 인식 제공자", "Speech-to-text provider");
    public static readonly LocalText SttDialogLanguage = new("영상 음성 언어", "Spoken language");
    public static readonly LocalText SttDialogAutoTranslate = new("번역할 언어", "Translate into");
    public static readonly LocalText SttDialogTranslateNone = new("안 함", "None");
    public static readonly LocalText SttDialogTranslateKo = new("한국어로 번역", "Translate to Korean");
    public static readonly LocalText SttDialogTranslateEn = new("영어로 번역", "Translate to English");
    public static readonly LocalText SttDialogOpenKeySettings = new("API 키 설정…", "API key settings…");
    public static readonly LocalText SttDialogStart = new("자막 만들기 시작", "Start generating");
    public static readonly LocalText SttDialogProviderNotReady = new("이 제공자의 API 키(또는 서버 주소)가 아직 저장되지 않았어요. [API 키 설정…]에서 먼저 등록해 주세요.", "No API key (or endpoint URL) is saved for this provider yet. Add it in [API key settings…] first.");
    public static readonly LocalText SttProviderShortDeepgram = new("Deepgram", "Deepgram");
    public static readonly LocalText SttProviderShortGroq = new("Groq", "Groq");
    public static readonly LocalText SttProviderShortOpenAi = new("OpenAI", "OpenAI");
    public static readonly LocalText SttProviderShortCustom = new("직접 입력", "Custom");
    public static readonly LocalText SttDialogCurrentModel = new("음성 인식 모델: {0}", "Speech-to-text model: {0}");
    public static readonly LocalText SttDialogChangeModel = new("모델 바꾸기", "Change model");

}
