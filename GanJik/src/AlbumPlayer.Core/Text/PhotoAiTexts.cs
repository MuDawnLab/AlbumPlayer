namespace AlbumPlayer.Core;

/// <summary>Texts for optional local AI models, photo AI editing APIs, and the Photo AI Edit window.</summary>
public static class PhotoAiTexts {
    // Menu & viewer entry points
    public static readonly LocalText MenuUpscale = new("화질 높이기 (업스케일)", "Upscale photo / video");
    public static readonly LocalText MenuUpscaleTip = new(
        "흐릿하거나 작은 사진·짧은 동영상의 해상도를 2배·4배로 높여요. 무료 로컬 AI(Real-ESRGAN) 또는 외부 AI API를 고를 수 있고 원본은 건드리지 않아요.",
        "Enlarge small or blurry photos and short videos by 2× or 4× using free local AI (Real-ESRGAN) or an external AI API without touching the original.");
    public static readonly LocalText MenuErase = new("글자·물체 지우기", "Erase text or objects");
    public static readonly LocalText MenuEraseTip = new(
        "사진이나 동영상 속 글자·워터마크·불필요한 물체를 네모나 브러시로 표시해 지워요. 무료 오프라인 방식과 선택 AI 방식을 고를 수 있고 원본은 건드리지 않아요.",
        "Mark text, watermarks, or unwanted objects on photos or videos to erase them using free offline modes or optional AI without touching the original.");

    // Settings tree sub-items under "AI 연결 (선택)"
    public static readonly LocalText TreeAiChat = new("대화·자막 번역 AI", "Chat & subtitle translation AI");
    public static readonly LocalText TreeAiStt = new("음성으로 자막 만들기", "Speech-to-text subtitles");
    public static readonly LocalText TreeAiMedia = new("화질 높이기 · 글자 지우기 (로컬·API)", "Upscale & erase (local & API)");

    // Readiness summary card
    public static readonly LocalText ReadySummaryTitle = new("지금 내 컴퓨터 준비 상태", "Your PC readiness at a glance");
    public static readonly LocalText ReadyGpuDiscrete = new("그래픽카드: {0} (외장)", "GPU: {0} (discrete)");
    public static readonly LocalText ReadyGpuIntegrated = new("그래픽카드: {0} (내장)", "GPU: {0} (integrated)");
    public static readonly LocalText ReadyGpuUnknown = new("그래픽카드: 확인 중", "GPU: detecting");
    public static readonly LocalText ReadyOfflineOk = new("오프라인 글자 지우기: 바로 가능 ✓", "Offline text erase: ready ✓");
    public static readonly LocalText ReadyLocalModels = new("로컬 AI 모델: {0}/2 설치됨", "Local AI models: {0}/2 installed");
    public static readonly LocalText ReadyApiOff = new("외부 API: 꺼짐", "External API: off");
    public static readonly LocalText ReadyApiConnected = new("외부 API: 연결됨 ({0})", "External API: connected ({0})");
    public static readonly LocalText ReadyApiNeedsKey = new("외부 API: 키 필요", "External API: key needed");

    // How-to 3-step guide & Free vs Paid comparison table
    public static readonly LocalText HowToTitle = new("어떻게 쓰나요?", "How do I use this?");
    public static readonly LocalText HowToStep1 = new(
        "① 사진·영상을 열고 뷰어 오른쪽 아래 [[⋯]] 또는 오른쪽 클릭 → [[화질 높이기 (업스케일)]] / [[글자·물체 지우기]]를 누르세요.",
        "① Open a photo or video, click [[⋯]] at the bottom-right or right-click → [[Upscale photo / video]] / [[Erase text or objects]].");
    public static readonly LocalText HowToStep2 = new(
        "② 무료로 쓰기: 동영상 고정 글자 지우기는 추가 설치 없이 바로 무료, 사진·짧은 영상 AI는 아래 [[내려받기]] 한 번만 누르면 무료예요.",
        "② Free options: Fixed-text video erasing works offline with no install. For photo and short-video AI, click [[Download]] once below to use them free.");
    public static readonly LocalText HowToStep3 = new(
        "③ 외부 API 쓰기: 내장 그래픽 노트북이거나 가장 깔끔한 결과가 필요할 때만 아래에서 연결해 쓰세요.",
        "③ External API: Connect below only if you use integrated graphics or want the cleanest cloud results.");
    public static readonly LocalText CompareTitle = new("무료 vs 유료 한눈에 비교", "Free vs. paid at a glance");
    public static readonly LocalText CompareColMethod = new("방식", "Method");
    public static readonly LocalText CompareColCost = new("요금", "Cost");
    public static readonly LocalText CompareColPrep = new("준비", "Setup");
    public static readonly LocalText CompareColUse = new("추천 용도", "Best for");
    public static readonly LocalText CompareRow1Method = new("오프라인 글자 지우기", "Offline text erase");
    public static readonly LocalText CompareRow1Cost = new("0원", "$0");
    public static readonly LocalText CompareRow1Prep = new("설치 없음", "No install");
    public static readonly LocalText CompareRow1Use = new("긴 영상 고정 글자", "Fixed text in long videos");
    public static readonly LocalText CompareRow2Method = new("무료 로컬 AI", "Free local AI");
    public static readonly LocalText CompareRow2Cost = new("0원", "$0");
    public static readonly LocalText CompareRow2Prep = new("1번 내려받기", "1-time download");
    public static readonly LocalText CompareRow2Use = new("사진 & 외장 GPU 짧은 영상", "Photos & short videos (discrete GPU)");
    public static readonly LocalText CompareRow3Method = new("외부 AI API", "External AI API");
    public static readonly LocalText CompareRow3Cost = new("사진 약 7–60원 · 짧은 영상 초당 70–200원", "Photos ~$0.005–$0.04 · Video ~$0.05–$0.15/s");
    public static readonly LocalText CompareRow3Prep = new("API 키 연결", "API key");
    public static readonly LocalText CompareRow3Use = new("내장 그래픽 & 고품질", "Integrated GPU & top quality");

    // Reuse key / ChatGPT notice / collapsible model picker / key guides / test connection
    public static readonly LocalText GoChatAiForKey = new("대화·자막 번역 AI로 이동해 키 넣기", "Go to Chat & subtitle AI to add key");
    public static readonly LocalText ChatGptSubNotice = new(
        "ChatGPT 구독 로그인은 대화·자막 번역 전용이고, 사진 편집은 OpenAI 또는 Gemini API 키가 따로 필요해요.",
        "ChatGPT subscription sign-in is for chat and subtitle translation only; photo editing requires a separate OpenAI or Gemini API key.");
    public static readonly LocalText ModelAutoSummary = new("추천 모델 자동 사용 ({0})", "Using recommended model automatically ({0})");
    public static readonly LocalText ModelCustomSummary = new("직접 지정한 모델 사용 ({0})", "Using custom model ({0})");
    public static readonly LocalText ModelChangeOpen = new("모델 직접 바꾸기 ▾", "Change model manually ▾");
    public static readonly LocalText ModelChangeClose = new("모델 직접 바꾸기 ▴", "Hide model options ▴");
    public static readonly LocalText ModelAutoChip = new("자동 추천", "Auto recommended");
    public static readonly LocalText ModelRecommendedTag = new("{0} (추천)", "{0} (recommended)");

    public static readonly LocalText FalIntro = new(
        "fal.ai는 사진·영상 AI 모델을 쓴 만큼만 빠르게 실행해 주는 클라우드 API 서비스예요.",
        "fal.ai is a pay-as-you-go cloud API service that runs photo and video AI models quickly.");
    public static readonly LocalText FalStep1 = new("1. 아래 [키 발급 페이지 열기]를 눌러 fal.ai에 로그인하세요.", "1. Click [Open key page] below and sign in to fal.ai.");
    public static readonly LocalText FalStep2 = new("2. [+ Add Key]를 눌러 새 API 키를 만들고 복사하세요.", "2. Click [+ Add Key], create a new key, and copy it.");
    public static readonly LocalText FalStep3 = new("3. 아래 입력 칸에 붙여 넣고 [키 저장] → [연결 시험]을 누르면 끝이에요.", "3. Paste it below, then click [Save key] → [Test connection].");

    public static readonly LocalText ReplicateIntro = new(
        "Replicate는 오픈소스 사진·영상 AI 모델을 API 토큰 하나로 간편하게 실행해 주는 클라우드 서비스예요.",
        "Replicate is a cloud service that runs open-source photo and video AI models with a single API token.");
    public static readonly LocalText ReplicateStep1 = new("1. 아래 [키 발급 페이지 열기]를 눌러 Replicate에 로그인하세요.", "1. Click [Open key page] below and sign in to Replicate.");
    public static readonly LocalText ReplicateStep2 = new("2. 토큰 이름을 적고 [Create token]을 눌러 r8_… 토큰을 복사하세요.", "2. Enter a token name, click [Create token], and copy the r8_… token.");
    public static readonly LocalText ReplicateStep3 = new("3. 아래 입력 칸에 붙여 넣고 [키 저장] → [연결 시험]을 누르면 끝이에요.", "3. Paste it below, then click [Save key] → [Test connection].");

    public static readonly LocalText OpenKeyPage = new("키 발급 페이지 열기", "Open key page");
    public static readonly LocalText TestConnBtn = new("연결 시험", "Test connection");
    public static readonly LocalText TestConnTesting = new("연결 확인 중…", "Testing connection…");
    public static readonly LocalText TestConnOk = new("연결됐어요 ({0} 키 확인 완료)", "Connected ({0} key verified)");
    public static readonly LocalText TestConnFail = new("연결하지 못했어요: {0}", "Connection failed: {0}");

    // 1-click download & run + step guide bars
    public static readonly LocalText DownloadAndUpscale = new("모델 내려받고 바로 화질 높이기", "Download model & upscale");
    public static readonly LocalText DownloadAndErase = new("모델 내려받고 바로 지우기", "Download model & erase");
    public static readonly LocalText DownloadAndStart = new("모델 내려받고 바로 시작", "Download model & start");
    public static readonly LocalText Step1DragErase = new("1단계: 지울 글자나 물체를 마우스로 드래그해 주세요", "Step 1: Drag with your mouse over the text or object to erase");
    public static readonly LocalText Step2PhotoRun = new("2단계: 아래 버튼을 누르면 결과를 바로 확인할 수 있어요", "Step 2: Click the button below to see the result right away");
    public static readonly LocalText Step2VideoRun = new("2단계: [지금 장면만 미리 보기]로 확인하거나 [작업 대기열에 올리기]를 눌러 주세요", "Step 2: Click [Preview this frame] to check, or [Add to job queue] to run");

    // Settings section: Photo & video AI editing API + Local AI models
    public static readonly LocalText SectionTitle = new("사진·영상 AI 편집 (선택)", "Photo & video AI editing (optional)");
    public static readonly LocalText SectionIntro = new(
        "무료 로컬 AI 모델만 내려받아도 사진 화질 높이기와 글자·물체 지우기를 요금 없이 완전 오프라인으로 쓸 수 있어요. 외부 API는 클라우드 고속 처리나 고급 지우기가 필요할 때만 선택해 연결하세요.",
        "With free local AI models, you can upscale photos and erase text or objects completely offline at no cost. Connect an external API only if you want faster cloud processing or cloud inpainting.");

    public static readonly LocalText LocalModelsTitle = new("무료 로컬 AI 모델 (내 컴퓨터에서 0원 · 오프라인)", "Free local AI models (0 cost · offline on this PC)");
    public static readonly LocalText LocalModelsZeroBase = new(
        "앱 기본 설치 용량을 늘리지 않기 위해 모델은 포함되어 있지 않아요. 필요할 때 아래 [내려받기]를 누르면 공식 저장소에서 한 번만 받아 두고, 원할 때 [지우기]로 바로 비울 수 있어요.",
        "Models are not bundled so the base app stays small. Click [Download] to fetch them once from their official repositories, and [Delete] anytime to free disk space.");

    public static readonly LocalText RealEsrganName = new("Real-ESRGAN (사진 화질 높이기 · MIT)", "Real-ESRGAN (Photo upscaling · MIT)");
    public static readonly LocalText RealEsrganDesc = new(
        "일반 사진(realesrgan-x4plus)과 일러스트·애니(realesr-animevideov3)를 2배·4배 선명하게 키워요. Vulkan 그래픽 카드로 자동 가속해요 (약 43 MB).",
        "Upscales photos (realesrgan-x4plus) and illustrations/anime (realesr-animevideov3) by 2× or 4× with automatic Vulkan GPU acceleration (~43 MB).");
    public static readonly LocalText LamaName = new("LaMa ONNX (글자·물체 지우기 · Apache 2.0)", "LaMa ONNX (Erase text & objects · Apache 2.0)");
    public static readonly LocalText LamaDesc = new(
        "표시한 영역 주변만 정밀하게 추론해 원본 해상도에 자연스럽게 합성해요. 사진이 외부로 전혀 나가지 않아요 (약 198 MB).",
        "Runs inpainting on the marked region and blends smoothly back into full resolution. Photos never leave your PC (~198 MB).");

    public static readonly LocalText ModelInstalled = new("설치됨 · {0}", "Installed · {0}");
    public static readonly LocalText ModelNotInstalled = new("미설치 · 필요할 때 내려받기", "Not installed · download on demand");
    public static readonly LocalText ModelDownload = new("내려받기", "Download");
    public static readonly LocalText ModelDelete = new("지우기", "Delete");
    public static readonly LocalText ModelCancel = new("취소", "Cancel");
    public static readonly LocalText ModelDownloading = new("내려받는 중… {0}% ({1} / {2})", "Downloading… {0}% ({1} / {2})");
    public static readonly LocalText ModelExtracting = new("압축 풀고 확인하는 중…", "Extracting and verifying…");
    public static readonly LocalText ModelVerifying = new("파일 무결성 확인 중…", "Verifying file integrity…");
    public static readonly LocalText ModelDownloadDone = new("모델을 준비했어요.", "The model is ready.");
    public static readonly LocalText ModelDownloadCancelled = new("내려받기를 취소했어요.", "Download cancelled.");
    public static readonly LocalText ModelDownloadFailed = new("내려받지 못했어요: {0}", "Download failed: {0}");
    public static readonly LocalText ModelDeleted = new("모델을 지우고 {0}를 비웠어요.", "Deleted model and freed {0}.");

    // GPU automatic advice
    public static readonly LocalText GpuAdviceTitle = new("내 컴퓨터 그래픽 카드 맞춤 안내", "Advice for your PC's graphics card");
    public static readonly LocalText GpuDiscrete = new(
        "감지된 그래픽 카드: {0} (외장 GPU)\n• 무료 로컬 AI 추천: 그래픽 카드 가속으로 사진 업스케일 2–5초, LaMa 지우기 1–3초 안에 0원으로 처리돼요.\n• 외부 API는 아주 복잡한 배경을 새로 그려 넣어야 할 때만 선택해도 충분해요.",
        "Detected GPU: {0} (Discrete GPU)\n• Free local AI recommended: Graphics card acceleration finishes photo upscaling in ~2–5 s and LaMa erasing in ~1–3 s at $0.\n• Use external APIs only when you need generative cloud inpainting for complex backgrounds.");
    public static readonly LocalText GpuIntegrated = new(
        "감지된 그래픽 카드: {0} (내장 그래픽)\n• 무료 로컬 AI(0원): 사진 1장당 업스케일 8–25초, LaMa 지우기 3–8초 정도 걸리지만 개인정보 유출 없이 무제한 무료예요.\n• 외부 AI API: 1장당 약 7–60원 수준으로 2–5초 만에 끝나서, 큰 사진을 자주 다룰 때 보조로 쓰기 좋아요.",
        "Detected GPU: {0} (Integrated graphics)\n• Free local AI ($0): Photo upscaling takes ~8–25 s and LaMa erasing takes ~3–8 s, completely private and free.\n• External AI API: Costs roughly $0.005–$0.04 per photo and finishes in ~2–5 s—handy when editing large photos frequently.");
    public static readonly LocalText GpuUnknown = new(
        "감지된 그래픽 카드: 확인 안 됨\n• 무료 로컬 AI(0원)로 먼저 시험해 보고, 속도가 느리게 느껴지면 외부 AI API를 선택해 연결할 수 있어요.",
        "Detected GPU: Unknown\n• Try the free local AI ($0) first; if it feels slow on your PC, you can connect an external AI API anytime.");

    // External API staged setup (Step 1–3)
    public static readonly LocalText ApiStep1Title = new("1단계. 외부 사진·영상 AI 편집 API 고르기", "Step 1. Choose external photo/video AI editing API");
    public static readonly LocalText ApiModeOff = new("사용 안 함 (기본 · 오프라인)", "Off (default · offline)");
    public static readonly LocalText ApiModeReuse = new("이미 연결한 OpenAI / Gemini 키 쓰기", "Reuse OpenAI / Gemini key");
    public static readonly LocalText ApiModeFal = new("fal.ai", "fal.ai");
    public static readonly LocalText ApiModeReplicate = new("Replicate", "Replicate");

    public static readonly LocalText ApiStep2Title = new("2단계. API 키 및 용도별 모델 설정", "Step 2. API key & models by task");
    public static readonly LocalText ApiReuseReady = new("저장된 {0} API 키를 그대로 써요 (새로 입력하지 않아도 돼요).", "Reusing your saved {0} API key (no need to enter it again).");
    public static readonly LocalText ApiReuseMissing = new(
        "아직 OpenAI 또는 Gemini API 키가 저장되어 있지 않아요. 위 ‘일반 AI’에서 OpenAI 또는 Gemini API 키를 먼저 저장해 주세요.",
        "No OpenAI or Gemini API key is saved yet. Save an OpenAI or Gemini API key in General AI above first.");
    public static readonly LocalText ApiReuseNote = new(
        "OpenAI / Gemini 키는 ‘글자·물체 지우기’를 지원해요. ‘화질 높이기(업스케일)’는 무료 로컬 Real-ESRGAN 또는 fal.ai·Replicate를 이용해 주세요.",
        "OpenAI / Gemini keys support ‘Erase text or objects’. For photo upscaling, use free local Real-ESRGAN or fal.ai / Replicate.");
    public static readonly LocalText ApiFalKeyHint = new("여기에 fal.ai API 키를 붙여 넣으세요", "Paste your fal.ai API key here");
    public static readonly LocalText ApiReplicateKeyHint = new("여기에 Replicate API 토큰(r8_…)을 붙여 넣으세요", "Paste your Replicate API token (r8_…) here");
    public static readonly LocalText ApiUpscaleModelLabel = new("화질 높이기(업스케일) 모델", "Upscale model");
    public static readonly LocalText ApiEraseModelLabel = new("글자·물체 지우기 모델", "Erase / inpainting model");
    public static readonly LocalText ApiPricingTitle = new("대략적인 요금 안내 (참고용)", "Approximate pricing guide (for reference)");
    public static readonly LocalText ApiPricingBody = new(
        "• 사진 업스케일 (fal.ai / Replicate): 1장당 약 7–15원 ($0.005–$0.01)\n• 사진 글자·물체 지우기 (fal.ai / Replicate): 1장당 약 15–55원 ($0.01–$0.04)\n• 사진 지우기 (OpenAI gpt-image-1 / Gemini): 1장당 약 40–60원 ($0.03–$0.04)\n• 짧은 영상 편집 API (참고): 1초당 약 70–200원 ($0.05–$0.15)\n※ 실제 요금은 제공사 정책과 이미지 크기에 따라 달라질 수 있어요.",
        "• Photo upscale (fal.ai / Replicate): ~$0.005–$0.01 per photo\n• Photo erase (fal.ai / Replicate): ~$0.01–$0.04 per photo\n• Photo erase (OpenAI gpt-image-1 / Gemini): ~$0.03–$0.04 per photo\n• Short video editing API (reference): ~$0.05–$0.15 per second\n* Actual pricing varies by provider policy and image resolution.");

    // PhotoAiEditWindow UI
    public static readonly LocalText WindowTitleUpscale = new("사진 화질 높이기 (업스케일)", "Upscale photo");
    public static readonly LocalText WindowTitleErase = new("사진 글자·물체 지우기", "Erase text or objects");
    public static readonly LocalText ModeUpscale = new("화질 높이기", "Upscale");
    public static readonly LocalText ModeErase = new("글자·물체 지우기", "Erase text/objects");

    // Engine choice
    public static readonly LocalText EngineLabel = new("처리 방식", "Processing engine");
    public static readonly LocalText EngineLocalEsrgan = new("무료 로컬 AI (Real-ESRGAN · 0원)", "Free local AI (Real-ESRGAN · $0)");
    public static readonly LocalText EngineLocalLama = new("무료 로컬 AI (LaMa · 0원)", "Free local AI (LaMa · $0)");
    public static readonly LocalText EngineExternalApi = new("외부 AI API", "External AI API");
    public static readonly LocalText EngineExternalApiNamed = new("외부 AI API ({0})", "External AI API ({0})");
    public static readonly LocalText EngineApiNotReady = new("외부 AI API (설정 필요)", "External AI API (setup needed)");
    public static readonly LocalText OpenAiSettings = new("AI 연결 설정 열기", "Open AI settings");

    // Upscale options
    public static readonly LocalText ScaleLabel = new("배율", "Scale");
    public static readonly LocalText Scale2x = new("2배", "2×");
    public static readonly LocalText Scale4x = new("4배", "4×");
    public static readonly LocalText KindLabel = new("사진 종류", "Photo style");
    public static readonly LocalText KindPhoto = new("일반 사진 (realesrgan-x4plus)", "General photo (realesrgan-x4plus)");
    public static readonly LocalText KindAnime = new("일러스트·애니 (realesr-animevideov3)", "Illustration / anime (realesr-animevideov3)");

    // Erase tools
    public static readonly LocalText ToolBox = new("네모 지정 (기본)", "Box select (default)");
    public static readonly LocalText ToolBrush = new("자유 브러시", "Free brush");
    public static readonly LocalText ToolEraser = new("마스크 지우개", "Mask eraser");
    public static readonly LocalText BrushSize = new("굵기", "Size");
    public static readonly LocalText MaskUndo = new("되돌리기 (Ctrl+Z)", "Undo (Ctrl+Z)");
    public static readonly LocalText MaskClear = new("전체 지우기", "Clear all");
    public static readonly LocalText EraseHint = new(
        "지울 글자나 물체 위를 마우스로 드래그해 표시하세요. 네모 지정이 기본이며, 위 버튼으로 자유 브러시로 바꿀 수 있어요.",
        "Drag over text or objects you want to remove. Box select is the default; switch to Free brush above anytime.");
    public static readonly LocalText UpscaleHint = new(
        "배율과 사진 종류를 고른 뒤 [실행하기]를 누르면 원본을 건드리지 않고 선명하게 키워 전/후를 비교해 볼 수 있어요.",
        "Pick scale and photo style, then click [Run] to enlarge cleanly and compare before/after without changing the original.");
    public static readonly LocalText NeedMask = new("먼저 사진 위에서 지울 영역을 드래그해 표시해 주세요.", "Please mark an area on the photo to erase first.");

    // Action buttons & progress
    public static readonly LocalText RunUpscale = new("화질 높이기 실행", "Run upscale");
    public static readonly LocalText RunErase = new("표시한 곳 지우기", "Erase marked area");
    public static readonly LocalText RunningLocal = new("로컬 AI로 처리하는 중… (사진은 이 컴퓨터 밖으로 나가지 않아요)", "Processing with local AI… (your photo stays on this PC)");
    public static readonly LocalText RunningApi = new("외부 AI API로 처리하는 중…", "Processing with external AI API…");
    public static readonly LocalText CancelRun = new("작업 취소", "Cancel");
    public static readonly LocalText Cancelled = new("작업을 취소했어요.", "Cancelled.");
    public static readonly LocalText RemoteTimedOut = new(
        "정해 둔 시간 안에 끝나지 않아 멈췄어요. {0}에도 작업 취소를 보냈지만, 이미 처리한 만큼은 요금이 나갈 수 있어요.",
        "It did not finish in the time allowed, so it was stopped. A cancel request was sent to {0} too, but the work already done may still be charged.");
    public static readonly LocalText RemoteTimedOutNoStop = new(
        "정해 둔 시간 안에 끝나지 않아 멈췄어요. {0}에 작업 취소를 보내지 못했어요. 서버에서 끝까지 처리되면 요금이 나갈 수 있으니 {0} 사이트에서 확인해 주세요.",
        "It did not finish in the time allowed, so it was stopped. The cancel request could not be sent to {0}. If the server finishes the job it may be charged, so please check on the {0} site.");
    public static readonly LocalText RemoteCancelled = new(
        "작업을 취소했어요. {0}에도 취소를 보냈지만, 이미 처리한 만큼은 요금이 나갈 수 있어요.",
        "Cancelled. A cancel request was sent to {0} too, but the work already done may still be charged.");
    public static readonly LocalText RemoteCancelledNoStop = new(
        "작업을 취소했지만 {0}에 취소를 보내지 못했어요. 서버에서 끝까지 처리되면 요금이 나갈 수 있으니 {0} 사이트에서 확인해 주세요.",
        "Cancelled, but the cancel request could not be sent to {0}. If the server finishes the job it may be charged, so please check on the {0} site.");

    // Transparent cost & transfer confirmation card (for external API)
    public static readonly LocalText ConfirmTitle = new("외부 AI API 전송 및 예상 비용 확인", "Confirm external API upload & estimated cost");
    public static readonly LocalText ConfirmCost = new("예상 요금: {0} (실제 요금은 제공사 정책에 따라 달라질 수 있어요)", "Estimated cost: {0} (actual cost may vary by provider policy)");
    public static readonly LocalText ConfirmTransfer = new("전송 내용: 이 사진 1장 ({0}) → {1}", "Will send: 1 photo ({0}) → {1}");
    public static readonly LocalText ConfirmSafe = new("원본 파일은 덮어쓰지 않아요. 결과를 전/후 슬라이더로 확인한 뒤 저장할지 직접 고를 수 있어요.", "Your original file is never overwritten. Review the result with the before/after slider before saving.");
    public static readonly LocalText ConfirmProceed = new("외부 API로 진행하기", "Proceed with external API");
    public static readonly LocalText ConfirmTryLocal = new("무료 로컬 모델로 먼저 해 보기 (0원)", "Try free local model first ($0)");

    // Before/After comparison & save actions
    public static readonly LocalText CompareHint = new(
        "가운데 선을 좌우로 끌어 전/후를 비교하세요 · 휠로 확대/축소, 마우스 가운데 버튼 또는 Shift+드래그로 이동",
        "Drag the center line left/right to compare · Wheel to zoom, middle-drag or Shift+drag to pan");
    public static readonly LocalText LabelBefore = new("전 (원본)", "Before");
    public static readonly LocalText LabelAfter = new("후 (결과)", "After");
    public static readonly LocalText SaveNewFile = new("새 파일로 저장", "Save as new file");
    public static readonly LocalText ReplaceOriginal = new("원본을 휴지통으로 보내고 교체", "Send original to Recycle Bin & replace");
    public static readonly LocalText TryAgain = new("다시 하기", "Try again");
    public static readonly LocalText Discard = new("버리기", "Discard");
    public static readonly LocalText SavedNewNotice = new("새 파일로 저장했어요: {0}", "Saved as new file: {0}");
    public static readonly LocalText ReplacedNotice = new("원본을 휴지통으로 보내고 바꿨어요 (Ctrl+Z로 되돌리기 가능).", "Original sent to Recycle Bin and replaced (Ctrl+Z to undo).");
    public static readonly LocalText SuffixUpscale = new("_업스케일", "_upscale");
    public static readonly LocalText SuffixErase = new("_지움", "_erased");
    public static readonly LocalText ZoomFit = new("화면 맞춤", "Fit");
    public static readonly LocalText Zoom100 = new("100%", "100%");
    public static readonly LocalText SizeInfo = new("원본 {0}×{1} → 결과 {2}×{3}", "Original {0}×{1} → Result {2}×{3}");
    public static readonly LocalText PhotoOnly = new("이 기능은 사진 파일(JPG·PNG·WebP·BMP)에서 쓸 수 있어요.", "This feature works on photo files (JPG, PNG, WebP, BMP).");
    public static readonly LocalText ModelNeedDownloadHere = new(
        "무료 로컬 AI 모델이 아직 설치되어 있지 않아요. 여기서 바로 한 번만 내려받으면 계속 0원으로 쓸 수 있어요.",
        "The free local AI model is not installed yet. Download it once right here to use it offline for free.");
    public static readonly LocalText DownloadNow = new("지금 모델 내려받기", "Download model now");
}

/// <summary>Texts for the Video Text/Watermark Erasing window and background queue jobs.</summary>
public static class VideoAiTexts {
    public static readonly LocalText WindowTitle = new("동영상 글자·워터마크 지우기", "Erase text or watermark from video");
    public static readonly LocalText VideoOnly = new("이 기능은 동영상 파일에서 쓸 수 있어요.", "This feature works on video files.");

    // Preview & box editing toolbar
    public static readonly LocalText CanvasHint = new(
        "영상 위에서 마우스로 드래그해 지울 글자·워터마크를 네모로 표시하세요 (여러 개 가능). 네모를 눌러 이동·크기 조절, Delete 키로 지울 수 있어요.",
        "Drag on the video frame to draw one or more boxes over text or watermarks. Click a box to move or resize it, or press Delete to remove it.");
    public static readonly LocalText BoxCount = new("표시한 네모 {0}개", "{0} box(es)");
    public static readonly LocalText BoxNone = new("네모 없음", "No boxes");
    public static readonly LocalText DeleteBox = new("선택 네모 삭제", "Delete box");
    public static readonly LocalText ClearBoxes = new("모두 지우기", "Clear all");
    public static readonly LocalText SeekLabel = new("장면 위치", "Scene time");
    public static readonly LocalText LoadingFrame = new("장면을 불러오는 중…", "Loading frame…");
    public static readonly LocalText NeedBox = new("먼저 영상 위에서 지울 글자·워터마크 영역을 네모로 표시해 주세요.", "Please draw at least one box over the text or watermark to erase.");

    // Range selection
    public static readonly LocalText RangeLabel = new("적용 범위", "Range");
    public static readonly LocalText RangeWhole = new("전체 영상", "Whole video");
    public static readonly LocalText RangePart = new("지정 구간", "Selected range");
    public static readonly LocalText RangeStart = new("시작(초)", "Start (s)");
    public static readonly LocalText RangeEnd = new("끝(초)", "End (s)");
    public static readonly LocalText SetStartHere = new("현재 시각을 시작으로", "Use current as start");
    public static readonly LocalText SetEndHere = new("현재 시각을 끝으로", "Use current as end");
    public static readonly LocalText RangeSummary = new("선택 길이: {0}", "Selected length: {0}");
    public static readonly LocalText InvalidRange = new("시작 시각이 끝 시각보다 앞서야 해요.", "Start time must be earlier than end time.");

    // Four erasing methods
    public static readonly LocalText MethodLabel = new("지우기 방식", "Erase method");
    public static readonly LocalText MethodDelogo = new("무료 오프라인 — 빠름 (주변 색으로 빠르게 채우기 · 0원)", "Free offline — Fast (fill from surrounding colors · $0)");
    public static readonly LocalText MethodDelogoDesc = new(
        "지정한 네모 바깥쪽 색으로 안쪽을 부드럽게 채워요. 속도가 가장 빨라 긴 동영상에도 부담이 적어요.",
        "Smoothly interpolates pixels from the box border inward. Fastest option, suitable for long videos.");
    public static readonly LocalText MethodMedian = new("무료 오프라인 — 앞뒤 장면 배경 복원 (0원)", "Free offline — Temporal median background ($0)");
    public static readonly LocalText MethodMedianDesc = new(
        "글자·로고는 고정되어 있고 뒤 배경이나 카메라가 움직일 때 앞뒤 장면에서 실제 배경을 복원해 경계를 부드럽게 합성해요 (계산식 장에서 수치 조정 가능).",
        "When text/logo is fixed and the background moves, reconstructs the real background from neighboring frames with smooth feathered edges (tunable in Formulas).");
    public static readonly LocalText MethodLama = new("무료 로컬 AI (LaMa · 0원 · 짧은 구간 권장)", "Free local AI (LaMa · $0 · short clips recommended)");
    public static readonly LocalText MethodLamaDesc = new(
        "프레임마다 로컬 LaMa AI 모델로 자연스럽게 지워요. 완전 오프라인·0원이지만 장면마다 AI로 자연스럽게 채우므로 5–15초 짧은 구간에 권장해요.",
        "Runs local LaMa AI frame-by-frame to fill naturally. Completely offline and free, recommended for short 5–15 s clips.");
    public static readonly LocalText MethodApi = new("외부 AI API (짧은 구간 권장 · 예상 요금 표시)", "External AI API (short clips · cost estimate shown)");
    public static readonly LocalText MethodApiNamed = new("외부 AI API ({0} · 짧은 구간 권장)", "External AI API ({0} · short clips)");
    public static readonly LocalText MethodApiDesc = new(
        "fal.ai 또는 Replicate의 동영상 AI(ProPainter)로 클라우드에서 지워요. 실행 전 전송 용량과 예상 요금을 먼저 확인해요.",
        "Uses cloud video inpainting (ProPainter) via fal.ai or Replicate. Shows upload size and estimated cost before running.");

    // GPU advice summary line (compact)
    public static readonly LocalText GpuLineDiscrete = new("그래픽 카드({0}): 오프라인 2종 매우 빠름 · 로컬 LaMa 짧은 구간 추천", "GPU ({0}): both offline modes very fast · local LaMa great for short clips");
    public static readonly LocalText GpuLineIntegrated = new("그래픽 카드({0}): 오프라인 2종 추천 · 로컬 LaMa는 아주 짧은 구간(5초 안팎) 권장", "GPU ({0}): offline modes recommended · local LaMa best for very short clips (~5 s)");

    // External API safety & cost guard (>30s warning)
    public static readonly LocalText ApiLongWarning = new(
        "영상 길이가 길어 예상 요금이 크게 나올 수 있어요. 구간 설정으로 필요한 짧은 구간만 고르거나 무료 오프라인 방식을 써 보세요",
        "This video is long, so the estimated API cost may be high. Select only a short range or use a free offline method instead.");
    public static readonly LocalText ApiCostSummary = new(
        "예상 전송 용량: 약 {0}  ·  예상 요금: {1}  ({2})",
        "Estimated upload: ~{0}  ·  Estimated cost: {1}  ({2})");
    public static readonly LocalText ConfirmTransfer = new(
        "전송 내용: 이 영상의 {0} 구간 (약 {1}) → {2}",
        "Will send: {0} of this video (~{1}) → {2}");
    public static readonly LocalText ApiNeedSetup = new(
        "외부 동영상 AI 지우기는 fal.ai 또는 Replicate API 키가 필요해요. 아래 버튼으로 설정 창에서 키를 연결할 수 있어요.",
        "External video AI erasing requires a fal.ai or Replicate API key. Connect a key in Settings below.");

    // Queue & completion actions
    public static readonly LocalText PreviewFrameBtn = new("지금 장면만 미리 보기", "Preview this frame");
    public static readonly LocalText PreviewFrameRunning = new("현재 장면 미리 보기 만드는 중…", "Generating single-frame preview…");
    public static readonly LocalText PreviewFrameApiNote = new("한 장면 미리 보기는 무료 오프라인 2종과 로컬 LaMa 방식에서 지원해요.", "Single-frame preview is available for the two free offline modes and local LaMa.");
    public static readonly LocalText PreviewFrameFailed = new("미리 보기를 만들지 못했어요: {0}", "Could not create preview: {0}");
    public static readonly LocalText PreviewModeSplit = new("좌우 비교", "Split compare");
    public static readonly LocalText PreviewModeBefore = new("원본 보기", "Before");
    public static readonly LocalText PreviewModeAfter = new("지운 뒤 보기", "After");
    public static readonly LocalText PreviewBackToEdit = new("네모 편집으로 돌아가기", "Back to box editing");
    public static readonly LocalText PreviewCompareHint = new("가운데 선을 좌우로 끌어 원본과 지운 뒤를 비교해 보세요.", "Drag the divider left or right to compare before and after.");

    public static readonly LocalText EnqueueBtn = new("작업 대기열에 올리기", "Add to job queue");
    public static readonly LocalText CloseBtn = new("닫기", "Close");
    public static readonly LocalText QueuedNotice = new("동영상 글자 지우기를 작업 대기열에 올렸어요.", "Added video text erasing to the job queue.");
    public static readonly LocalText JobTitle = new("{0} — 글자 지우기", "{0} — Erase text");
    public static readonly LocalText JobDoing = new("동영상 글자 지우는 중", "Erasing text from video");
    public static readonly LocalText JobPercent = new("글자 지우는 중… {0}%", "Erasing text… {0}%");
    public static readonly LocalText MadeNotice = new("새 동영상으로 저장했어요: {0} ({1})", "Saved erased video: {0} ({1})");
    public static readonly LocalText SuffixVideoErase = new("_글자지움", "_erased");
}

/// <summary>Texts for the Short Video Upscaling window and background queue jobs.</summary>
public static class VideoUpscaleTexts {
    public static readonly LocalText WindowTitle = new("짧은 영상 화질 높이기 (업스케일)", "Upscale short video");
    public static readonly LocalText VideoOnly = new("이 기능은 동영상 파일에서 쓸 수 있어요.", "This feature works on video files.");

    // Resolution & frame summary
    public static readonly LocalText SummaryTitle = new("예상 결과", "Expected output");
    public static readonly LocalText ReadingInfo = new("영상 해상도와 프레임 정보를 읽는 중…", "Reading video resolution and frame rate…");
    public static readonly LocalText ResolutionLine = new("해상도: {0}×{1} → {2}×{3} ({4}×)", "Resolution: {0}×{1} → {2}×{3} ({4}×)");
    public static readonly LocalText FrameEstimateLine = new("예상 처리량: 약 {0}프레임 ({1} fps · {2})", "Estimated frames: ~{0} frames ({1} fps · {2})");

    // Engine & options
    public static readonly LocalText EngineLocal = new("무료 로컬 AI (Real-ESRGAN · 0원)", "Free local AI (Real-ESRGAN · $0)");
    public static readonly LocalText EngineApi = new("외부 AI API (짧은 구간 권장 · 예상 요금 표시)", "External AI API (short clips · cost estimate shown)");
    public static readonly LocalText EngineApiNamed = new("외부 AI API ({0} · 짧은 구간 권장)", "External AI API ({0} · short clips)");
    public static readonly LocalText ModelLabel = new("로컬 업스케일 모델", "Local upscale model");
    public static readonly LocalText ModelFastAnime = new("빠른 영상·애니 (realesr-animevideov3, 권장)", "Fast video / anime (realesr-animevideov3, recommended)");
    public static readonly LocalText ModelGeneral = new("일반 영상 (realesrgan-x4plus, 고화질·느림)", "General video (realesrgan-x4plus, high detail · slower)");
    public static readonly LocalText ModelFastDesc = new(
        "영상 전용으로 가볍게 만들어져 처리 속도가 빠르고, 2배·4배 모두 바로 선명하게 키워요.",
        "Optimized for video with fast processing and direct 2× and 4× scaling.");
    public static readonly LocalText ModelGeneralDesc = new(
        "실사 영상의 질감을 세밀하게 살려 주지만 처리 시간이 더 길어요. 2배를 고르면 먼저 4배로 키운 뒤 정확히 2배 해상도로 깔끔하게 줄여요.",
        "Preserves fine live-action textures but takes longer. When 2× is chosen, it enlarges to 4× first and downsamples cleanly to exact 2× resolution.");
    public static readonly LocalText DownloadEsrgan = new("Real-ESRGAN 내려받기", "Download Real-ESRGAN");
    public static readonly LocalText EsrganNeedDownload = new(
        "무료 로컬 Real-ESRGAN 모델이 아직 설치되어 있지 않아요. 여기서 바로 내려받으면 요금 없이 오프라인으로 업스케일할 수 있어요 (약 43 MB).",
        "Free local Real-ESRGAN is not installed yet. Download it once right here for offline, zero-cost upscaling (~43 MB).");

    // GPU-aware guidance & long video warnings
    public static readonly LocalText GpuDiscrete = new(
        "감지된 그래픽 카드: {0} (외장 GPU) — 그래픽 카드 가속으로 짧은 영상(10초 안팎)을 0원으로 빠르게 업스케일할 수 있어요.",
        "Detected GPU: {0} (Discrete GPU) — Graphics card acceleration upscales short clips (~10 s) quickly at $0.");
    public static readonly LocalText GpuIntegrated = new(
        "감지된 그래픽 카드: {0} (내장 그래픽) — 메모리 과부하를 막기 위해 메모리 절약 모드(화면 조각 처리)가 자동 적용돼요. 5–15초 짧은 구간에 권장해요.",
        "Detected GPU: {0} (Integrated graphics) — Memory-saving mode (tiled processing) is applied automatically. Recommended for short 5–15 s clips.");
    public static readonly LocalText GpuUnknown = new(
        "감지된 그래픽 카드: 확인 안 됨 — 메모리 절약 모드(화면 조각 처리)로 무료 로컬 처리해요. 먼저 5–15초 짧은 구간으로 시험해 보세요.",
        "Detected GPU: Unknown — Runs locally with memory-saving mode (tiled processing). Try a short 5–15 s clip first.");
    public static readonly LocalText LocalLongWarning = new(
        "내장 그래픽에서 30초가 넘는 영상을 로컬 업스케일하면 처리 시간이 매우 길어질 수 있어요. 위에서 필요한 짧은 구간만 지정하는 것을 권장해요.",
        "Upscaling over 30 seconds locally on integrated graphics can take a very long time. Selecting a shorter range above is recommended.");
    public static readonly LocalText ApiLongWarning = new(
        "30초가 넘는 영상은 외부 API 요금이 크게 나올 수 있어요. 필요한 짧은 구간만 지정하거나 무료 로컬 AI(Real-ESRGAN · 0원)를 써 보세요.",
        "Videos over 30 seconds can incur high external API costs. Select a shorter range or use free local AI (Real-ESRGAN · $0).");
    public static readonly LocalText ApiNeedSetup = new(
        "외부 동영상 업스케일링 API는 fal.ai 또는 Replicate API 키가 필요해요. 아래 버튼으로 설정 창에서 키를 연결할 수 있어요.",
        "External video upscaling API requires a fal.ai or Replicate API key. Connect a key in Settings below.");

    // Queue & completion actions
    public static readonly LocalText QueuedNotice = new("동영상 화질 높이기를 작업 대기열에 올렸어요.", "Added video upscaling to the job queue.");
    public static readonly LocalText JobTitle = new("{0} — 화질 높이기 ({1}×)", "{0} — Upscale ({1}×)");
    public static readonly LocalText JobDoing = new("동영상 화질 높이는 중", "Upscaling video");
    public static readonly LocalText JobPercent = new("화질 높이는 중… {0}%", "Upscaling video… {0}%");
    public static readonly LocalText MadeNotice = new("화질을 높인 새 동영상으로 저장했어요: {0} ({1})", "Saved upscaled video: {0} ({1})");
    public static readonly LocalText SuffixVideoUpscale = new("_업스케일", "_upscale");
}
