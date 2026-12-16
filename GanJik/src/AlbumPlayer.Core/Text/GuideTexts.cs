namespace AlbumPlayer.Core;

/// <summary>The guide's own words, the first-run window, the news and the box for writing to the makers. Korean first.</summary>
public static class GuideTexts {
    // Finding a setting: the box at the top of the list of chapters, and what shows when nothing has the words.
    public static readonly LocalText FindHint = new("설정 찾기   Ctrl+F", "Find a setting   Ctrl+F");
    public static readonly LocalText FindName = new("설정 찾기", "Find a setting");
    public static readonly LocalText FindNothing = new("찾는 설정이 없어요", "No setting has that");
    public static readonly LocalText VideoAppBody = new(
        "앨범 플레이어는 처음 켤 때 사진·영상을 오른쪽 클릭하면 나오는 [연결 프로그램] 목록에 들어가요. 두 번 눌렀을 때도 이 앱의 창 하나만 뜨게 하려면 아래 버튼을 눌러 주세요. Windows 설정이 열리면 [기본값 설정]을 한 번 누르면 돼요. 되돌리고 싶으면 Windows 설정에서 다른 앱을 고르면 돼요.",
        "When Album Player first starts, it adds itself to the [Open with] list you get by right-clicking a photo or video. To have a double-click open just this program's window too, press the button below. In the Windows settings page that opens, press [Set default] once. To go back, pick another app there.");
    public static readonly LocalText VideoAppButton = new("사진과 영상을 이 앱으로 열기", "Open photos and videos with this app");
    // A newer version on GitHub (the copy from GitHub only; the old app's GalleryWindow.cs 1374-1377).
    public static readonly LocalText NewVersionTitle = new("새 버전({0})이 나왔어요", "Version {0} is out");
    public static readonly LocalText NewVersionBody = new(
        "[다운로드 페이지]를 누르면 페이지가 열려요. 거기서 새 설치 파일이나 ZIP을 받아 업데이트할 수 있어요. 썸네일·태그·설정은 그대로 남아요.",
        "[Download page] opens the page. Get the new installer or ZIP there to update. Your thumbnails, tags and settings stay as they are.");
    public static readonly LocalText NewVersionAutoBody = new(
        "지금 바로 업데이트하거나 새 소식을 먼저 볼 수 있어요. 원본 파일·썸네일·설정은 그대로 남아요.",
        "You can update right away or see what's new first. Your original files, thumbnails and settings stay as they are.");
    public static readonly LocalText DownloadPage = new("다운로드 페이지", "Download page");
    public static readonly LocalText UpdateNow = new("지금 업데이트", "Update now");
    public static readonly LocalText UpdateRightAway = new("바로 업데이트", "Update now");
    public static readonly LocalText UpdateLater = new("나중에", "Later");
    public static readonly LocalText UpdateWindowTitle = new("새 버전 소식", "What's new");
    public static readonly LocalText UpdateVersionOut = new("버전 {0}이 나왔어요", "Version {0} is out");
    public static readonly LocalText UpdateHeadline = new("이번에는 이런 점이 좋아졌어요", "Here's what got better");
    public static readonly LocalText UpdateSafeNote = new(
        "원본 사진과 영상, 썸네일, 설정은 그대로 남아요.",
        "Your original photos and videos, thumbnails and settings stay as they are.");
    public static readonly LocalText UpdateCheckingSize = new("다운로드 용량을 확인하고 있어요…", "Checking download size…");
    public static readonly LocalText UpdateDownloadSize = new("다운로드 용량 {0}", "Download size: {0}");
    public static readonly LocalText UpdateAlreadyDownloaded = new("이미 다운로드해 뒀어요", "Already downloaded");
    public static readonly LocalText UpdateGroupNew = new("새 기능", "New");
    public static readonly LocalText UpdateGroupBetter = new("편리해진 점", "Easier to use");
    public static readonly LocalText UpdateGroupFixed = new("고친 점", "Fixed");
    public static readonly LocalText UpdateNoNotes = new("새 버전({0})으로 업데이트할 준비가 되었어요.", "Ready to update to version {0}.");
    public static readonly LocalText UpdateDownloading = new("업데이트 파일을 받는 중… {0} / {1} ({2}%)", "Downloading update… {0} / {1} ({2}%)");
    public static readonly LocalText UpdatePreparing = new("업데이트를 준비하는 중…", "Preparing update…");
    public static readonly LocalText UpdateReadyToRestart = new(
        "다운로드가 끝났어요. [지금 다시 켜기]를 누르면 새 버전으로 바뀌어요.",
        "Download complete. Press [Restart now] to switch to the new version.");
    public static readonly LocalText UpdateRestartNow = new("지금 다시 켜기", "Restart now");
    public static readonly LocalText UpdateFailedDownload = new(
        "업데이트 파일을 받지 못했어요. 인터넷 연결을 확인하거나 다운로드 페이지에서 직접 받아 주세요.",
        "Could not download the update. Check your connection or get it from the download page.");
    public static readonly LocalText UpdateRetry = new("다시 시도", "Try again");
    public static readonly LocalText UpdateRolledBackTitle = new(
        "업데이트에 실패해 이전 버전으로 되돌렸어요",
        "Update failed — previous version restored");
    public static readonly LocalText UpdateRolledBackBody = new(
        "새 버전({0})을 켜지 못해 원래 쓰던 버전으로 안전하게 되돌렸어요. 다운로드 페이지에서 직접 받을 수 있어요.",
        "Version {0} could not start, so your previous version was safely restored. You can download it from the download page.");
    public static readonly LocalText RecordsTitle = new("썸네일과 태그는 어디에 있나요", "Where thumbnails and tags are kept");
    public static readonly LocalText RecordsBody = new(
        "썸네일, 태그, 설정은 원본 폴더가 아니라 이 컴퓨터의 기록 폴더 한곳에 모여 있어요. 원본 폴더에는 아무것도 남기지 않으려고 그렇게 했어요.\n\n그래서 꼭 알아 두셔야 할 것이 있어요.\n\n● 기록 폴더를 지우거나 Windows를 새로 깔면 썸네일과 태그도 함께 없어져요.\n● Microsoft Store에서 받은 버전은 앱을 제거하면 기록 폴더까지 함께 지워져요.\n● 원본 사진과 영상은 어느 경우에도 지워지지 않아요.\n\n위 카드의 [백업 만들기…]를 누르면 앱을 닫지 않고도 .zip 파일 하나로 백업할 수 있고, [백업에서 복원…]으로 지금 기록과 합치거나 백업 시점으로 되돌릴 수 있어요.\n\n직접 폴더를 복사해 두고 싶을 때는 아래 순서로 하면 돼요.\n\n1. 아래 [기록 폴더 열기]를 눌러 파일 탐색기 창을 열어요.\n2. 앨범 플레이어 창을 모두 닫아요. 닫아야 기록이 빠짐없이 저장돼요.\n3. 열린 폴더를 외장하드나 USB에 복사해요.",
        "Thumbnails, tags and settings are not in the folders of the originals but together in one records folder on this computer, so nothing is left among your files.\n\nThere are things you should know because of that.\n\n● Deleting the records folder, or installing Windows anew, takes the thumbnails and tags with it.\n● The Microsoft Store version removes the records folder together with the app.\n● Original photos and videos are not deleted in any of these cases.\n\nPress [Create backup…] above to save a single portable .zip file without closing the app, and [Restore from backup…] to merge with your current records or restore to that backup point.\n\nIf you prefer copying the folder manually:\n\n1. Press [Open the records folder] below to open File Explorer.\n2. Close every window of this program so all records finish writing.\n3. Copy the opened folder to an external drive or USB stick.");
    public static readonly LocalText OpenRecords = new("기록 폴더 열기", "Open the records folder");

    public static readonly LocalText VersionLine = new("앨범 플레이어 {0}", "Album Player {0}");
    public static readonly LocalText NewsOpen = new("새 소식", "What's new");
    public static readonly LocalText LicensesOpen = new("오픈소스 라이선스", "Open-source licenses");
    public static readonly LocalText Write = new("원하는 기능 적으러 가기", "Write what you want");

    // ----- About MuDawn card in [버전과 새 소식] (v1.0.1) -----
    public static readonly LocalText MuDawnAboutTitle = new("MuDawn 소개", "About MuDawn");
    public static readonly LocalText MuDawnAboutBody = new(
        "원하는 기능이나 불편한 부분이 있다면, 앱 내에서 적고 '보내기 버튼'만 누르면 해결될 수 있습니다.\n\n다른 이용자에게 영향이 가지 않도록 옵션에 추가되므로 어떤 것이든 부담없이 요청할 수 있습니다. \n지금 있는 많은 옵션 및 기능도 기존 사용자분들께서 원해서 넣은 것입니다.\n\n불가능한 경우 업데이트 공지에 구체적인 이유를 기재합니다.\n만약 이메일 주소를 입력하신다면 그곳으로 보내드립니다.\n\n모든 앱의 소스코드는 GitHub에서 볼 수 있습니다.\n활용된 계산식은 앱 안에서 볼 수 있으며, 수치를 조정할 수 있습니다.",
        "If you have a feature in mind or run into a problem, describing it in the app and pressing 'Send' may be all it takes.\n\nFeel free to ask for anything. We make new features optional so they don't affect other users.\nMany of the options and features available today came from user requests.\n\nIf we can't fulfill a request, we explain exactly why in the release notes.\nIf you provide an email address, we'll send the explanation there.\n\nThe source code for all our apps is available on GitHub.\nIn each app, you can see the formulas it uses and adjust their values.");
    public static readonly LocalText MuDawnAboutGithub = new("GitHub 소스코드 보기", "View source on GitHub");
    public static readonly LocalText MuDawnAboutFormulas = new("계산식 보러 가기", "View formulas");

    // ----- the box under the folder tree -----
    public static readonly LocalText AiWords = new(
        "원하는 기능이나 불편한 부분이 있다면 아래에 적고 보내기 버튼만 누르면 해결될 수 있습니다.\n\n옵션에 추가되므로 다른 사용자에게 영향을 주지 않아 어떤 것이든 부담없이 요청할 수 있습니다. (기존에 있는 많은 옵션도 다른 이용자들이 원해서 넣은 것입니다.)\n\n불가능한 경우 업데이트 공지에 구체적인 이유를 기재합니다. 만약 이메일 주소를 입력하신다면 그곳으로도 보내드립니다.",
        "If there is a feature you want or anything that bothers you, just write it below and press Send—it can be solved.\n\nNew requests are added as options so they don't affect other users, so feel free to ask for anything. (Many existing options were added because other users asked for them.)\n\nIf something is not possible, we explain the specific reason in the update notes. If you enter an email address, we will send the reply there too.");
    public static readonly LocalText AiOnlyText = new("아래 텍스트만 MuDawn에게 전달됩니다.", "Only the text below is sent to MuDawn.");
    public static readonly LocalText AiBoxHint = new("여기에 입력해 주세요.", "Type here.");
    public static readonly LocalText AiSend = new("보내기", "Send");
    // Optional reply email under the feedback box and in '잘 안 되는 것 알리기'.
    public static readonly LocalText AiEmailHint = new("답장 받을 이메일 (비워도 됨)", "Email for a reply (optional)");
    public static readonly LocalText AiEmailNote = new("이메일을 적어 주시면 그곳으로도 보내드립니다. 비워도 보내집니다.", "If you enter an email address, we will send a reply there too. You can leave it blank.");
    // Beside [보내기]: what '잘 안 되는 것 알리기' would send is written into the box, between these two lines.
    public static readonly LocalText AiErrors = new("오류기록도 적기", "Add the error log");
    public static readonly LocalText AiErrorsTip = new("판 번호, 이번에 난 오류, 방금 누른 키, 창 상태를 칸 끝에 적어요. 파일·폴더 이름과 경로는 찾아서 지우지만 빠진 것이 있을 수 있어요. 보내기 전에 읽고 지울 수 있어요.",
        "Writes the version, this run's errors, the keys you just pressed and the window's state at the end of the box. File and folder names and paths are taken out, but some may be missed. You can read it and delete it before you send.");
    // On [보내기] here and in '잘 안 되는 것 알리기': explains storage and direct submission.
    public static readonly LocalText AiHowLink = new("전송 원리", "How it's sent");
    public static readonly LocalText AiHowTitle = new("어떻게 보내지나요?", "How is it sent?");
    public static readonly LocalText AiHowBody = new(
        "[보내기]를 누르면 작성한 글과 포함하기로 한 정보가 MuDawn의 Google 설문지로 전송됩니다. 로그인할 필요가 없고 사진이나 영상 파일은 첨부하지 않습니다.",
        "[Send] submits your message and the information you include to MuDawn via Google Forms. No sign-in is needed. Photos and videos are not attached.");
    public static readonly LocalText AiSendTip = new("작성한 글과 선택한 정보를 MuDawn의 Google 설문지(Google Forms)로 보냅니다. 자세한 것은 [설정 및 설명] › [기록]의 개인정보 처리방침에 있어요.",
        "Send your message and selected information to MuDawn via Google Forms. Details are in the privacy policy under [Records] in [Settings & Guide].");
    // In the [기록] chapter: opens the Korean or English privacy policy page.
    public static readonly LocalText PrivacyLine = new("개인정보 처리방침: https://mudawnlab.com/privacy", "Privacy policy: https://mudawnlab.com/privacy");
    public static readonly LocalText PrivacyAddress = new("https://mudawnlab.com/privacy/", "https://mudawnlab.com/privacy/#en");
    // The GitHub edition (not a Store package) points to PRIVACY.md in its own public repository instead.
    public static readonly LocalText GitHubPrivacyLine = new("개인정보 처리방침: GitHub의 PRIVACY.md", "Privacy policy: PRIVACY.md on GitHub");
    public static readonly LocalText GitHubPrivacyAddress = new("https://github.com/MuDawnLab/AlbumPlayer/blob/main/PRIVACY.md",
        "https://github.com/MuDawnLab/AlbumPlayer/blob/main/PRIVACY.md#english");
    public static readonly LocalText AiErrorsStart = new("──── 오류기록 ────", "──── Error log ────");
    public static readonly LocalText AiErrorsEnd = new("────────────", "────────────");
    public static readonly LocalText AiSent = new("보냈습니다.", "Sent.");
    public static readonly LocalText AiFailed = new("보내지 못했습니다 · 브라우저로 보내기", "Couldn't send · Send in the browser");
    /// <summary>Under the box: never tied to the Store's ratings.</summary>
    public static readonly LocalText AiStraight = new("이 글은 스토어 평점과 상관없이 만든 사람에게 바로 전달됩니다.", "This goes straight to the makers and has nothing to do with Store ratings.");

    // ----- what is new -----
    public static readonly LocalText NewsNotice = new("새 판으로 바뀌었어요 · {0}", "Updated · {0}");
    public static readonly LocalText NewsSee = new("새 소식 보기", "See what's new");
    public sealed record News(string Version, string Date, LocalText Highlight, LocalText Body);
    public static readonly IReadOnlyList<News> AllNews = [
        new("1.0.6", "2026-12-16", new("자막을 조각마다 바로 띄우기, 뷰어 오른쪽 클릭 메뉴 개편, 빠르고 정확한 구간 자르기", "Subtitles shown piece by piece, a new viewer right-click menu, and quick, exact cuts"), new(
            "● [자막 만들기]를 누르면 바로 시작하고, 조각마다 만들어 번역한 뒤 바로 화면에 띄웁니다. 처음 값은 영상 처음부터이며, 설정에서 ‘지금 보는 곳부터’로 바꿀 수 있습니다.\n● 뷰어 오른쪽 클릭 메뉴를 한 줄짜리 메뉴와 하위 메뉴로 바꿨습니다. 배속·볼륨·밝기 같은 값은 [숫자로 넣기]에서 숫자로 넣을 수 있습니다.\n● 동영상 구간을 고른 장면에 딱 맞게 자르고, 자른 자리 근처만 다시 만들어 빠르게 저장합니다. 담은 구간을 하나씩 따로 저장하거나 소리 고르게·잡음 줄이기·자막 넣기를 켜고 만들 수 있습니다(처음에는 꺼짐).\n● 썸네일 영역을 직접 그려 한 장면을 어디까지 담을지 고르고, 움직이는 썸네일만 복사해 채팅에 붙여 넣을 수 있습니다.\n● 정렬에 ‘최근 본 순서’가 생겼고, 작업 중에 마지막 창을 닫으면 트레이에서 계속할지 묻습니다. 자주 쓰지 않는 기능은 [더 보기] 안으로 옮겼습니다.",
            "● [Transcribe] starts right away, and each piece is transcribed, translated, and shown as soon as it is ready. It starts from the beginning of the video by default; choose “From the current position” in Settings to change that.\n● The viewer's right-click menu is now a one-line menu with submenus. Values such as speed, volume, and brightness can be entered under [Type a number].\n● Video parts are cut exactly at the chosen frames and saved quickly by making again only the area near each cut. Collected parts can be saved one by one, and even sound, noise reduction, and burned-in subtitles can be turned on (all start off).\n● Draw a thumbnail box to choose how much of a scene to keep, and copy just a moving thumbnail to paste into a chat.\n● A “Recently viewed first” sort is new, and closing the last window during work asks whether to keep going in the tray. Less common features have moved under [More].")),
        new("1.0.5", "2026-12-10", new("파일을 옮길 때 꺼지던 문제, 의견 보내기 글자 깨짐, 큰 글자에서 잘리던 글자 고침", "Fixes a crash while moving files, garbled feedback text, and cut-off labels at large text sizes"), new(
            "● 대기열에 일이 있을 때 대기열 창을 열어 두고 파일을 더 옮기면 앱이 꺼질 수 있던 문제를 고쳤습니다.\n● 의견 보내기에서 한글, 일본어, 중국어처럼 영어가 아닌 글자로 쓴 의견이 깨진 글자로 도착하던 문제를 고쳤습니다. 이제 쓴 그대로 도착합니다.\n● 설정의 [글자·버튼 크기]를 150–200%로 키우면 설정 창의 단추 글자가 잘리던 것을 두 줄로 보여 줍니다. 긴 선택지 목록은 \"…\"로 줄이고 마우스를 올리면 전체 이름을 보여 주며, 좁은 창에서 움짤 창 [자르기]를 열면 그림이 보이지 않던 문제도 고쳤습니다.\n● 메뉴의 흐린 줄에 마우스를 올리면 지금 누를 수 없는 까닭을 보여 줍니다. 같은 썸네일을 두 번 끌어 건네도 '이름 (2)' 복사본이 더 생기지 않고, 닫은 앨범창이 몇 초 동안 메모리를 붙잡던 문제를 고쳤습니다. 사진의 [화질 높이기 (업스케일)]·[글자·물체 지우기] 창은 창을 먼저 띄우고 사진을 뒤에서 읽어 들이며, 앱 안 AI 도우미가 사진·영상 AI 편집 설정 3가지도 읽고 바꿀 수 있습니다.",
            "● Fixed a crash that could happen when the queue window was open while the queue had work and you moved more files.\n● Fixed feedback written in Korean, Japanese, Chinese, or other non-English characters arriving garbled. It now arrives exactly as written.\n● With [Text and button size] set to 150–200%, button labels in the Settings window that used to be cut off now wrap onto two lines. Long option lists end in \"…\" with the full name shown on hover, and opening [Crop] in the GIF window in a narrow window no longer hides the picture.\n● Hovering over a grayed-out menu item now shows why it can't be used right now. Dragging the same thumbnail out twice no longer makes another \"name (2)\" copy, and a closed album window no longer holds on to memory for a few seconds. For photos, the [Upscale photo] and [Erase text or objects] windows now open first and load the photo in the background, and the in-app AI assistant can also read and change the three photo and video AI editing settings.")),
        new("1.0.4", "2026-12-09", new("기록 백업·복원, 새 자동 썸네일, 가장 선명한 장면 찾기, 설정 '대기열' 장", "Record backup & restore, smarter auto-thumbnails, sharpest-frame finder, new Queue settings page"), new(
            "● 설정 › 기록에서 썸네일·태그·추가한 폴더·설정을 .zip 파일 하나로 백업할 수 있습니다. 복원할 때는 지금 기록과 합치거나 백업 시점으로 통째로 되돌릴 수 있습니다.\n● [내용 파악 도와주는 자동 썸네일 만들기]는 영상을 한 번에 훑어 장면을 나누고, 오래 나오는 장면과 서로 다른 장면, 자주 나오는 인물을 먼저 고릅니다. 가로로 긴 영상은 칸 1–3개 모양에 맞춰 중요한 곳을 자르고, 고른 영상은 묻지 않고 바로 만듭니다. 쓰인 식과 수치는 [계산식] 장에서 보고 바꿀 수 있습니다.\n● 동영상에서 가장 선명한 장면을 찾아 옮기거나, 앞뒤 여러 장면을 겹쳐 노이즈가 적은 사진 한 장으로 저장할 수 있습니다. 뷰어창 오른쪽 클릭의 [선명한 장면 뽑기 · 겹쳐 저장…]에서 엽니다.\n● 설정에 '대기열' 장을 두어 언제·얼마나 빨리 만들지, 파일 옮기기·복사, 하드 식히기를 한곳에 모았습니다. 언제 만들지의 처음 값은 '뷰어창에서 영상을 닫으면 만들기'입니다.\n● GitHub 판도 처음 켤 때 탐색기 오른쪽 클릭 [앨범 플레이어로 열기]와 사진·영상 [연결 프로그램] 목록에 들어갑니다. 기본 앱은 바꾸지 않으며, 탐색기 메뉴는 설정에서 끌 수 있습니다.\n● [렉 줄이기]는 재생바 버튼 대신 오른쪽 클릭 조작 창에 두었습니다. 버벅임을 알아챘을 때만 재생바 위 구석에 작은 창이 뜨고, 파일을 열거나 옮긴 직후 잠깐 놓친 장면은 렉으로 세지 않습니다.\n● AI가 연결되어 있으면 [내 AI에게 물어보기]에서 앱 안에서 바로 물을 수 있고, 사용법 질문에도 답하도록 조작법과 단축키를 함께 보냅니다. 음성 인식은 제공자를 바꾸면 그 제공자의 모델로 맞추고, Deepgram은 실제 모델 목록을 불러옵니다.\n● 옛 기록 폴더 옮기기나 복원 되돌리기가 실패해도 기록을 잃지 않게 고쳤습니다. 외부 API로 영상을 보내기 전에는 보낼 용량과 예상 요금을 보여 주고, 취소하면 그쪽 서버에도 취소를 보냅니다. 옆으로 누운 사진은 바로 세워 불러오고, 전체 화면에서 재생바 미리보기가 썸네일 줄에 가리지 않습니다.",
            "● Back up thumbnails, tags, added folders and settings to a single .zip file from Settings › Records. When restoring, you can merge with your current records or roll everything back to the backup.\n● [Auto-create thumbnails to preview content] now reads a video in one pass, splits it into scenes, and favors long-running scenes, scenes that differ from each other, and the person who appears most. Wide videos are cropped around the important area to fit 1–3 tiles, and selected videos start right away without a prompt. The formulas and numbers can be viewed and changed in [Formulas].\n● Find the sharpest frame in a video and jump to it, or stack several nearby frames into one low-noise photo. Open it from the viewer's right-click menu: [Sharp frame & multi-frame stack…].\n● A new Queue page in Settings gathers when and how fast to make files, file moves and copies, and drive cooling. When to make files now defaults to [Once no video is open in the viewer].\n● The GitHub build now adds [Open with Album Player] to File Explorer's right-click menu and joins the photo and video [Open with] list on first launch. Your default apps are not changed, and the Explorer menu can be turned off in Settings.\n● [Reduce lag] moved from the playback bar to the right-click controls. A small notice appears above the playback bar only when stutter is detected, and frames missed right after opening or moving a file no longer count as lag.\n● When an AI is connected, [Ask my AI] lets you ask right inside the app, and the app sends its controls and shortcuts so how-to questions get answered. Speech recognition switches to the new provider's model when you change providers, and Deepgram loads its actual model list.\n● Fixed cases where moving the old records folder or undoing a restore could lose records. Before sending a video to a cloud API, the app shows the upload size and estimated cost, and canceling also cancels on the provider's server. Sideways photos now load upright, and in full screen the seek-bar preview is no longer hidden by the thumbnail strip.")),
        new("1.0.3", "2026-12-08", new("로컬 AI 화질 높이기·글자 지우기, ChatGPT 구독 로그인, 24개 계산식 수치 조정", "Local AI upscale & erase, ChatGPT subscription sign-in, 24 editable formulas"), new(
            "● 원할 때만 무료 로컬 AI 모델(Real-ESRGAN·LaMa ONNX)을 내려받아 사진·짧은 영상 화질 높이기와 글자·워터마크 지우기를 오프라인으로 실행할 수 있습니다. 동영상 오프라인 주변 보간·앞뒤 장면 배경 복원, 한 장면 미리 보기, 선택적 외부 API(fal.ai·Replicate·OpenAI·Gemini) 및 실행 전 안내를 지원합니다.\n● ChatGPT 구독 로그인(OAuth), Grok·OpenRouter·추론 수준을 추가했습니다. AI 연결 설정을 대화·자막 번역, 음성 자막, 화질·글자 지우기 3개 항목으로 나누고 준비 상태, 비교표, 연결 시험, 1클릭 내려받기 실행 안내를 넣었습니다.\n● 앱 내부 계산식 24개 전체의 수치를 직접 조정할 수 있게 열었습니다. 썸네일 캐시(GDSF), 적응형 메모리 한도, 다중 창 GPU·메모리 배분, 재생바 미리보기 캐시, 드라이브별 동시 읽기 학습, 절전 직전 다음 영상 선제 읽기, 백그라운드 인코딩 CPU 제어, 검색 관련도를 추가했습니다.\n● 설정과 보조 창을 단계별로 접고 필요한 항목만 보이게 정리했으며, 슬라이더 휠 스크롤 보호, 영문 오류 문구 한글화·빈 화면 바로가기 버튼·어려운 용어 순화 등 10가지 개선을 반영했습니다. 진행 중이 아닌 상태 표시 정리, 삭제된 만든 파일 자동 숨김, 짧은 구간 버리기 헛복사 방지도 함께 적용했습니다.",
            "● Download free local AI models (Real-ESRGAN and LaMa ONNX) on demand to upscale photos and short videos or erase text and watermarks offline. Also supports offline video interpolation, surrounding-frame background restoration, single-frame preview, and optional cloud APIs (fal.ai, Replicate, OpenAI, Gemini) with pre-run summaries.\n● Added ChatGPT subscription sign-in (OAuth), Grok, OpenRouter, and reasoning effort levels. Split AI connection settings into three sections (Chat & subtitle translation, Speech-to-subtitles, Upscale & erase) with readiness status, comparison table, connection test, and one-click download-and-run.\n● Opened numeric tuning across all 24 in-app formulas and added 9 performance formulas: thumbnail cache (GDSF), adaptive memory limit, multi-window GPU and memory allocation, seek-bar preview cache, per-drive concurrency learning, pre-sleep next-video preloading, background encoding CPU control, and search relevance.\n● Organized settings and secondary windows with progressive sections, added slider wheel-scroll protection, and applied 10 usability updates including localized error messages, empty-state shortcuts, and clearer terms. Also cleaned up idle status badges, hid deleted output files automatically, and prevented no-op copies when trimming short segments.")),
        new("1.0.2", "2026-12-08", new("AI·자막 기본값 정리, 하드 잠그기 개편, 안정성 수정", "Cleaner AI/subtitle defaults, VeraCrypt drive-lock guide & stability fixes"), new(
            "● 구형 AI 기본 모델을 없애고, API 키로 불러온 목록에서 최신 모델을 자동으로 고르게 바꿨습니다.\n● 자막 음성 인식 기본값을 '사용 안 함'으로 두고, Deepgram 기본 모델을 'nova-3'로 맞추며 카드 순서를 정리했습니다.\n● [보안 관련 정보 › 하드 잠그기]를 무료 VeraCrypt 중심으로 개편하고, 의견 보내기 칸 문구를 다듬었습니다.\n● [렉 줄이기] 되돌리기 유지, 자동 썸네일 이어 만들기, 보조 창 Esc 닫기, 자막 중복 번역 방지, 5개 언어 번역 보완, 두 번째 뷰어창 소리 안전장치를 반영했습니다.",
            "● Removed outdated hardcoded AI defaults so the app automatically selects the latest available model from your API key.\n● Set subtitle speech recognition to Off by default, updated Deepgram's default model to 'nova-3', and aligned the settings card order.\n● Reorganized [Security info › Lock a drive] around free VeraCrypt and refined the feedback panel wording.\n● Preserved [Reduce lag] undo state, resumed auto-thumbnails on restart, added Esc-to-close on secondary windows, prevented duplicate subtitle translations, filled 5-language translation gaps, and added an audio safeguard for second viewer windows.")),
        new("1.0.1", "2026-12-08", new("자막·자동 썸네일·렉 줄이기·의견 칸 개편", "Subtitles, auto thumbnails, lag fix & feedback overhaul"), new(
            "● 내용 파악 도와주는 자동 썸네일 만들기(100% 오프라인)와 재생바 자동 [렉 줄이기] 버튼을 더했습니다.\n● 동영상 자막 자동 생성(Groq·Deepgram)과 번역 전용 AI 분리, 자막 탐색기 글자 크기·[현재 위치] 이동을 지원합니다.\n● 소리 싱크 맞추기, 검색 범위 선택, 대기열 일시정지, 외장하드 안전 연결 끊기, 유령 파일 중복 정리를 반영했습니다.\n● 설정창 '수학'을 '계산식'으로 통일하고, 의견 보내기 칸과 [버전과 새 소식]의 MuDawn 소개 카드를 새로 다듬었습니다.",
            "● Added 100% offline auto-thumbnails for previewing video content and an automatic [Reduce lag] button on the playback bar.\n● Added automatic subtitle generation (Groq & Deepgram), a separate subtitle translation AI, and subtitle explorer text size & [Current position] jump.\n● Added audio sync controls, search scope selection, queue pause, safe external drive disconnect, and a ghost-file duplicate fix.\n● Renamed the Settings 'Math' chapter to 'Formulas', updated the feedback box, and added the About MuDawn card in [Version and what's new].")),
        new("1.0.0", "2026-12-01", new("첫 판이에요", "The first release"), new(
            "동영상과 사진을 보다가 마음에 드는 장면을 썸네일로 남기면, 다음부터 앨범에서 그 썸네일을 보고 찾을 수 있어요. 구간을 골라 움짤로 저장할 수도 있어요.\n\n불편한 점이나 원하는 기능은 폴더 목록 아래 글 칸에 적어 주세요. 읽고 고칠게요.",
            "While you watch videos and look at photos, set the scenes you like as thumbnails. From then on you can find them in the album by those thumbnails. You can also pick a part and save it as a GIF.\n\nIf something bothers you, or there is a feature you want, write it in the box under the folder list. We read it and fix things.")),
    ];

    public static readonly LocalText LicensesTitle = new("오픈소스 라이선스", "Open-source licenses");
    public static readonly LocalText LicensesNote = new(
        "이 프로그램에 들어 있는 다른 사람들의 프로그램과 글꼴이에요. 이름을 누르면 라이선스 전문이 나와요.",
        "Programs and fonts by others that are part of this one. Click a name for its license.");
}
