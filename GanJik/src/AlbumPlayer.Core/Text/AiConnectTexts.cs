namespace AlbumPlayer.Core;

/// <summary>Texts for the optional external AI connection and the 3 first-stage AI helpers.</summary>
public static class AiConnectTexts {
    public static readonly LocalText Chapter = new("AI 연결 (선택)", "AI connection (optional)");
    public static readonly LocalText IntroTitle = new("API 키 없이 쓰는 것이 기본이에요", "Using Album Player without an API key is the default");
    public static readonly LocalText IntroLine1 = new(
        "API 키를 입력하지 않는 것이 기본 사용법이에요. 외부 AI를 전혀 쓰지 않아도 앨범 플레이어의 모든 기본 기능을 100% 오프라인으로 쓸 수 있어요.",
        "Using Album Player without an API key is the default. Every core feature works 100% offline without any external AI.");
    public static readonly LocalText IntroLine2 = new(
        "이미 Gemini·ChatGPT·Claude 등을 쓰면서 남는 API 키나 사용량이 있는데 쓸 데가 없다면, 여기에 연결해서 말로 설정 바꾸기·자막 번역·렉 진단 같은 편의 기능을 바로 써 보세요.",
        "If you already use Gemini, ChatGPT or Claude and have spare API keys or credits sitting unused, connect them here to change settings in plain words, translate subtitles, or diagnose playback lag.");
    public static readonly LocalText IntroLine3 = new(
        "사진·영상 파일과 파일 이름은 절대 밖으로 보내지 않아요. 직접 실행할 때만 질문 글·자막 텍스트·영상 기술 정보만 보내고, API 키는 이 컴퓨터의 Windows 계정 전용 암호화로 안전하게 저장해요.",
        "Your photos, videos and file names are never sent anywhere. Only your question text, subtitle lines, or technical video specs are sent when you trigger a helper, and your API key is encrypted locally for your Windows account only.");

    public static readonly LocalText CreditsTitle = new(
        "구독 중이라면 남는 API 크레딧이 있을 수 있어요",
        "You may already have API credits from your subscription");
    public static readonly LocalText CreditsGemini = new(
        "Google AI Pro · Ultra (제미나이 구독): Pro는 매달 $10, Ultra는 요금제에 따라 다른 금액의 Google Cloud 크레딧을 받아요. 받으려면 Google Developer Program 프로필과 결제 계정이 있어야 하고, Gemini API에 쓰려면 결제 계정에 $5 이상을 미리 넣어 두어야 해요. 매달 받은 크레딧은 받은 날부터 12개월 동안 쓸 수 있고, 먼저 끝나는 것부터 쓰여요.",
        "Google AI Pro / Ultra (Gemini): Pro comes with $10 of Google Cloud credits a month; with Ultra the amount depends on the plan. You need a Google Developer Program profile and a billing account to get them, and a prepaid balance of at least $5 to use them for the Gemini API. Each month's credits can be used for 12 months from the day you get them, and the ones that expire first are used first.");
    public static readonly LocalText CreditsClaude = new(
        "Claude Max · Ultra · Team (클로드 구독): 매달 API 크레딧을 받아요. Max는 $100, Ultra는 $200, Team은 좌석마다 Standard $20·Premium $100이고 합쳐서 최대 $500이에요. Pro·Free·Enterprise에는 없어요. 쓰지 않은 크레딧은 결제 주기가 끝나면 사라지고 다음 달로 넘어가지 않아요. claude.ai의 Settings › Billing에서 API credits를 받고(Team은 Organization settings › Billing), 잔액과 만료일은 Claude Console의 Billing 페이지에 있는 Promotional credits에서 볼 수 있어요.",
        "Claude Max / Ultra / Team (Claude): these plans come with API credits every month: Max $100, Ultra $200, and Team $20 per Standard seat or $100 per Premium seat, up to $500 in all. Pro, Free and Enterprise do not include them. Credits you don't use expire at the end of the billing cycle and do not carry over. Claim them in claude.ai under Settings › Billing › API credits (Team: Organization settings › Billing), and see the balance and expiry date under Promotional credits on the Billing page of the Claude Console.");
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
        "기본값은 ‘끄기’예요. 연결하지 않아도 모든 기본 기능이 100% 오프라인으로 동작하고, 사진·영상·파일 이름은 절대 밖으로 보내지 않아요.",
        "Off by default. Every core feature works 100% offline without connecting AI, and photos, videos, and file names are never sent out.");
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
    public static readonly LocalText EffortLabel = new("추론 수준", "Reasoning effort");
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
    public static readonly LocalText SubModeSame = new("일반 AI와 같게 (기본)", "Same as general AI (default)");
    public static readonly LocalText SubModeDedicated = new("전용 AI 따로 고르기", "Use a dedicated AI");
    public static readonly LocalText SubStep2Title = new("2단계. 자막 번역 전용 AI 설정", "Step 2. Configure dedicated translation AI");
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
    public static readonly LocalText SubNeedAi = new("AI 연결 설정에서 제공자와 API 키를 연결하면 자막을 번역하거나 다듬을 수 있어요.", "Connect a provider and API key in AI connection settings to translate or polish subtitles.");
    public static readonly LocalText SubCancelled = new("자막 처리를 취소했어요.", "Cancelled subtitle processing.");
    public static readonly LocalText SubAiKeyReused = new("이 제공자의 저장된 API 키를 그대로 써요 (새 키를 입력해 바꿀 수도 있어요)", "Using the saved API key for this provider (you can also enter a new key to replace it)");
    public static readonly LocalText SubAiCurrentLabel = new("번역 AI: {0}", "Translation AI: {0}");
    public static readonly LocalText SubPreScanning = new("전체 자막 훑는 중 (인물·호칭·말투 파악 · {0}초)", "Scanning full subtitles (characters & tone · {0}s)");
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
        "영상에서 자막 자동 생성 — Deepgram ($200 무료 크레딧 · 추천)",
        "Auto-generate subtitles from video — Deepgram ($200 free credit · recommended)");
    public static readonly LocalText SttDeepgramGuideLine1 = new(
        "신용카드 등록 없이 가입 즉시 $200 무료 크레딧을 줘요. 긴 영상도 수백 시간 분량까지 여유롭게 자막(.srt)으로 만들 수 있어요.",
        "Sign up with no credit card required to get $200 in free credits—enough for hundreds of hours of video subtitles (.srt).");
    public static readonly LocalText SttDeepgramGuideLine2 = new(
        "한국어·일본어·중국어·영어 모두 최신 nova-3와 안정적인 nova-2 모델을 지원하며, 단어별 시간 정보로 1~2줄 짧고 읽기 편하게 줄을 끊어 줘요.",
        "Supports the latest nova-3 and stable nova-2 models for Korean, Japanese, Chinese, and English, splitting cues into short 1–2 line subtitles with word timestamps.");
    public static readonly LocalText SttDeepgramStep1 = new("아래 [[Deepgram 콘솔 열기]]를 눌러 무료 계정을 만들어요(카드 등록 필요 없음).", "Click [[Open Deepgram Console]] below to create a free account (no credit card needed).");
    public static readonly LocalText SttDeepgramStep2 = new("콘솔 왼쪽 메뉴에서 API Keys → Create a New API Key를 눌러 키를 만들어요.", "In the console left menu, open API Keys → Create a New API Key.");
    public static readonly LocalText SttDeepgramStep3 = new("만들어진 키를 복사해 아래에서 Deepgram을 고른 뒤 ‘자막 API 키’ 칸에 붙여 넣고 [[키 저장]]을 누르면 끝이에요.", "Copy the key, select Deepgram below, paste it into ‘Subtitle API key’, and click [[Save key]].");
    public static readonly LocalText SttOpenDeepgram = new("Deepgram 콘솔 열기", "Open Deepgram Console");
    public static readonly LocalText SttDeepgramKeyHint = new("여기에 Deepgram API 키를 붙여 넣으세요", "Paste your Deepgram API key here");

    public static readonly LocalText SttGuideTitle = new("영상에서 자막 자동 생성 (Groq Whisper · 선택)", "Auto-generate subtitles from video (Groq Whisper · optional)");
    public static readonly LocalText SttGuideLine1 = new(
        "이게 뭔가요? 1시간짜리 긴 영상도 10~20초 만에 .srt 자막 파일로 만들어 주는 무료 고속 음성 인식이에요. 단어별 시간 정보로 1~2줄 짧고 읽기 편하게 자동으로 줄을 끊어 줘요.",
        "What is this? Fast speech-to-text that turns even a 1-hour video into an .srt subtitle file in 10–20 seconds, automatically splitting lines into short, easy-to-read cues using word timestamps.");
    public static readonly LocalText SttGuideLine2 = new(
        "결제 걱정 없음: 신용카드를 등록하지 않으면 자동 결제가 절대 일어나지 않아요. 무료 한도(시간당 약 2시간 / 하루 약 8시간 분량 음성)를 넘으면 결제가 아니라 ‘한도 초과’ 안내만 떠요.",
        "No surprise charges: Without a credit card on file, you are never billed automatically. If you hit the free limit (about 2 hours of audio/hour, 8 hours/day), it simply shows a rate-limit notice.");
    public static readonly LocalText SttGuideLine3 = new(
        "개인정보 안내: 기본값은 100% 오프라인이에요. API 키를 저장하고 [자막 만들기 (AI)]를 눌렀을 때만 영상 화면은 빼고 말소리(오디오)만 선택한 서버로 보내요. API 키는 이 컴퓨터의 Windows 계정 전용 암호화로 안전하게 저장해요.",
        "Privacy: 100% offline by default. Only when you save an API key and click [Generate subtitles (AI)] is the audio track alone (never the video picture) sent to the chosen server. Your API key is encrypted locally for your Windows account only.");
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
        "영상 화면은 빼고 말소리(오디오)만 선택한 음성 인식 서버로 보내 .srt 자막 파일을 만들어요. 기존 자막 파일은 덮어쓰지 않아요.",
        "Sends only the audio track (never the video picture) to your chosen speech-to-text server to create an .srt file. Never overwrites existing subtitles.");
    public static readonly LocalText SttNeedKey = new(
        "자막을 자동으로 만들려면 설정의 [AI 연결 (선택)]에서 Deepgram이나 Groq 등 음성 인식 API 키를 먼저 저장해 주세요.",
        "To auto-generate subtitles, save a speech-to-text API key (such as Deepgram or Groq) in Settings › [AI connection (optional)] first.");
    public static readonly LocalText SttJobTitle = new("자막 만들기 (AI): {0}", "Generate subtitles (AI): {0}");
    public static readonly LocalText SttDoing = new("자막 만드는 중", "Generating subtitles");
    public static readonly LocalText SttExtracting = new("소리 추출 중…", "Extracting audio…");
    public static readonly LocalText SttTranscribing = new("음성 인식 중… ({0}/{1} 조각)", "Transcribing audio… (part {0}/{1})");
    public static readonly LocalText SttSending = new("AI 서버에 보내는 중 ({0}/{1} 조각, {2}%)", "Sending to AI server (part {0}/{1}, {2}%)");
    public static readonly LocalText SttGroqFallback = new("한도 초과로 {0} 모델로 전환해 재시도 중 ({1}/{2} 조각)…", "Rate limit hit—switching to {0} and retrying (part {1}/{2})…");
    public static readonly LocalText SttPartialSaved = new("{0}개 중 {1}개 조각까지 저장했어요 ({2}) — 사유: {3}", "Saved {1} of {0} parts ({2}) — reason: {3}");
    public static readonly LocalText SttSaving = new("자막 파일 저장 중…", "Saving subtitle file…");
    public static readonly LocalText SttDone = new("자막을 만들고 불러왔어요: {0}", "Generated and loaded subtitles: {0}");
    public static readonly LocalText SttNoAudio = new("이 영상에서 소리 트랙을 찾지 못했어요.", "No audio track was found in this video.");
    public static readonly LocalText SttEmptyResult = new("인식된 대사가 없어 자막 파일을 만들지 않았어요.", "No speech was recognized, so no subtitle file was created.");
    public static readonly LocalText SttCancelled = new("자막 만들기를 취소했어요.", "Cancelled subtitle generation.");
    public static readonly LocalText SttSaveFailed = new("자막 파일({0})을 저장하지 못했어요: {1}", "Could not save subtitle file ({0}): {1}");
    public static readonly LocalText SttFailed = new("자막 만들기 실패: {0}", "Subtitle generation failed: {0}");
    public static readonly LocalText SttFfmpegMissing = new("FFmpeg 도구를 찾지 못했어요.", "FFmpeg tool was not found.");

    // Subtitle generation quick dialog
    public static readonly LocalText SttDialogTitle = new("자막 만들기 (AI)", "Generate subtitles (AI)");
    public static readonly LocalText SttDialogProvider = new("음성 인식 제공자", "Speech-to-text provider");
    public static readonly LocalText SttDialogModel = new("모델", "Model");
    public static readonly LocalText SttDialogLanguage = new("영상 음성 언어", "Spoken language");
    public static readonly LocalText SttDialogAutoTranslate = new("자막 완성 후 바로 번역", "Translate right after generating");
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
    public static readonly LocalText SttDialogCurrentModel = new("현재 모델: {0}", "Current model: {0}");
    public static readonly LocalText SttDialogChangeModel = new("모델 바꾸기", "Change model");

    // Lag diagnosis (Feature 3)
    public static readonly LocalText LagButton = new("AI로 렉 원인 진단", "Diagnose lag with AI");
    public static readonly LocalText LagTip = new("파일 이름과 경로는 빼고 영상 코덱·해상도·프레임률·드라이브 종류·렉 관련 설정만 보내 원인과 추천 설정을 받아요.", "Sends only codec, resolution, frame rate, drive type and lag settings (never file names or paths) to get a diagnosis and one-click fixes.");
    public static readonly LocalText LagTitle = new("AI 렉·버벅임 진단", "AI playback lag diagnosis");
    public static readonly LocalText LagSendingNote = new("보내는 기술 정보 (파일 이름·경로 제외)", "Technical info sent (no file name or path)");
    public static readonly LocalText LagAnalyzing = new("AI가 렉 원인을 분석하는 중…", "Analyzing playback lag with AI…");
    public static readonly LocalText LagApply = new("추천 설정 바로 적용", "Apply recommended settings");
    public static readonly LocalText LagApplied = new("추천 설정을 바로 적용했어요.", "Applied the recommended settings.");
    public static readonly LocalText LagRetry = new("다시 진단하기", "Diagnose again");
    public static readonly LocalText LagNeedAi = new("AI 연결이 꺼져 있어요. [AI 연결 설정]에서 API 키를 연결하면 원클릭 진단을 쓸 수 있어요.", "External AI is off. Connect an API key in [AI connection settings] to use one-click diagnosis.");
    public static readonly LocalText LagCancelled = new("진단을 취소했어요.", "Diagnosis cancelled.");
    public static readonly LocalText LagError = new("진단 중 오류가 났어요: {0}", "Diagnosis error: {0}");
}
