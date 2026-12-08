namespace GanJik.Core;

/// <summary>Why something of the old app did not come in (or not yet).</summary>
public enum OldAppWhy { DriveAway, FolderGone, NoPicture, Damaged, InsideTheProgram, Failed }

/// <summary>The words for bringing things over from the old app (LoveMyShelf).</summary>
public static class OldAppTexts {
    // The work behind
    public static readonly LocalText Job = new("LoveMyShelf에서 가져오기", "Bringing over from LoveMyShelf");
    public static readonly LocalText Doing = new("가져오는 중", "Bringing over");
    public static readonly LocalText JobReading = new("기록을 읽고 있어요", "Reading its records");
    public static readonly LocalText JobTags = new("태그를 가져오고 있어요", "Bringing the tags over");
    public static readonly LocalText JobCovers = new("{1:N0}개 중 {0:N0}개", "{0:N0} of {1:N0}");
    public static readonly LocalText JobWhole = new("큰 그림으로 바꾸기: {1:N0}개 중 {0:N0}개", "Getting the whole pictures: {0:N0} of {1:N0}");
    public static readonly LocalText JobFiles = new("jpg와 움짤을 원본에 붙이기: {1:N0}개 중 {0:N0}개", "Tying the JPGs and GIFs to their originals: {0:N0} of {1:N0}");
    public static readonly LocalText JobLooking = new("원본이 있는지 보기: {1:N0}개 중 {0:N0}개", "Looking for the originals: {0:N0} of {1:N0}");
    public static readonly LocalText JobWaits = new("영상이 재생되는 동안 쉬고 있어요", "Resting while a video plays");
    public static readonly LocalText JobDone = new("썸네일 {0:N0}개", "{0:N0} thumbnails");
    public static readonly LocalText ClipJob = new("가져온 썸네일의 움직이는 몇 초 만들기", "Making the moving seconds of the thumbnails brought over");
    public static readonly LocalText JobClips = new("{1:N0}개 중 {0:N0}번째", "{0:N0} of {1:N0}");

    // The line of the folder window, and what is said while it goes on
    public static readonly LocalText Offer = new("LoveMyShelf에서 쓰던 썸네일과 태그를 가져올 수 있어요", "You can bring over the thumbnails and tags you used in LoveMyShelf");
    public static readonly LocalText Bring = new("가져오기", "Bring them over");
    public static readonly LocalText OfferOff = new("이 줄 닫기 (설정 및 설명의 [기록]에서 언제든 가져올 수 있어요)", "Close this line (you can bring them over at any time from [Records] in Settings & Guide)");
    public static readonly LocalText Started = new("LoveMyShelf에서 가져오고 있어요", "Bringing over from LoveMyShelf");
    public static readonly LocalText StartedBody = new("뒤에서 하니까 그냥 써도 돼요. 아래 줄의 ‘가져오는 중’을 누르면 몇 개까지 됐는지 보이고, 거기서 멈출 수도 있어요.",
        "It goes on behind, so you can carry on. Click ‘Bringing over’ in the bottom row to see how far it is, or to stop it.");
    public static readonly LocalText StoppedNotice = new("가져오기를 멈췄어요", "Bringing over was stopped");
    public static readonly LocalText StoppedBody = new("여기까지 가져온 것은 그대로 있어요.", "What came over so far stays.");
    public static readonly LocalText GoOn = new("이어서 가져오기", "Go on");
    public static readonly LocalText Again = new("다시 가져오기", "Bring over again");
    public static readonly LocalText Stop = new("멈추기", "Stop");
    public static readonly LocalText MoreCame = new("LoveMyShelf에서 더 가져왔어요", "More came over from LoveMyShelf");
    public static readonly LocalText NothingNew = new("더 가져올 것이 없어요", "There is nothing more to bring over");
    public static readonly LocalText AllCame = new("LoveMyShelf에서 다 가져왔어요", "Everything came over from LoveMyShelf");
    public static readonly LocalText See = new("보기", "See");

    // The window that says what is different now (·㉲, 207-5)
    public static readonly LocalText GuideTitle = new("표지가 썸네일로 바뀌었어요", "Covers became thumbnails");
    public static readonly IReadOnlyList<LocalText> Story = [
        new("이제 앨범창에 뜨는 썸네일은 C 드라이브의 앱 폴더 안에만 저장해요. 외장하드 같은 바깥 저장소에 두면 불러올 때 렉이 걸리기 때문이에요.",
            "Thumbnails shown in the album window are now saved only inside the app folder on drive C:. Keeping them on an external drive or other outside storage causes lag when loading."),
        new("바깥에 저장해 둔 예전 표지들은 ‘새 파일로 저장한 것’으로 연결해 두었어요. 원본을 클릭하면 뷰어창의 만든 파일 목록에 함께 떠요. 연결된 예전 표지들도 C 드라이브 앱 폴더 안에 화질과 용량을 조절해 썸네일로 만들어 두었어요.",
            "Your old covers saved outside are linked as ‘New files made from this file’. Click an original and they appear together in the made files list in the viewer. Thumbnails of those linked covers have also been made inside the app folder on drive C:, adjusted in quality and size."),
        new("현재 썸네일도 다른 프로그램으로 끌어 놓으면 바로 원본 화질로 공유할 수 있고, 파일로 따로 두고 싶을 때는 [새 파일로 저장]으로 원하는 폴더에 언제든 저장할 수 있어요.",
            "You can drag any current thumbnail straight into another program to share it at original quality, and whenever you want a separate file you can save it to any folder with [Save as new file]."),
    ];
    public static readonly LocalText LargeCoverTitle = new("예전에 ‘표지 크게 보기’를 좋아하셨다면", "If you liked viewing covers large before");
    public static readonly LocalText LargeCoverIntro = new("이제 썸네일을 누르면 원본이 열리면서 보정값이 유지돼요. 예전처럼 표지 모양 그대로 크게 보고 싶다면 두 가지 방법이 있어요.",
        "Now clicking a thumbnail opens the original while keeping its adjustments. If you want to see it large just like your cover before, there are two ways:");
    public static readonly LocalText LargeCoverWay1 = new("• 방법 1 (원본으로 열되 확대·회전도 유지): ‘썸네일의 확대도 뷰어창에 적용하기’와 ‘썸네일의 회전도 뷰어창에 적용하기’를 켜 두면 돼요.",
        "• Way 1 (open the original with zoom and turn kept): turn on ‘Put a thumbnail's zoom on the viewer too’ and ‘Put a thumbnail's turn on the viewer too’.");
    public static readonly LocalText LargeCoverWay2 = new("• 방법 2 (썸네일 그대로 크게 열기): 뷰어창 오른쪽의 [썸네일 보기]를 누르거나, 설정에서 ‘사진/영상 썸네일 열 때 썸네일 크게 보기’를 고르면 돼요.",
        "• Way 2 (open the thumbnail itself large): click [Show the thumbnail] at the right of the viewer, or choose ‘Show the thumbnail’ in Settings for opening photo or video thumbnails.");
    public static readonly LocalText TurnOnZoomTurn = new("원본에 확대·회전 유지 바로 켜기", "Turn on zoom & turn on original");
    public static readonly LocalText TurnOnZoomTurnDone = new("적용됨 ✓ (원본에 확대·회전 유지 켜짐)", "Applied ✓ (zoom & turn on original on)");
    public static readonly LocalText OpenViewerSettings = new("뷰어창 설정 보러 가기", "Open viewer settings");
    public static readonly LocalText GuideAgain = new("LoveMyShelf에서 넘어온 분 안내 다시 보기", "View the guide for LoveMyShelf users again");
    public static readonly LocalText Ok = new("확인", "OK");
    // (What the drawing says.)
    public static readonly LocalText Before = new("전", "Before"), Now = new("지금", "Now"), Original = new("원본", "Original"), CoverFiles = new("표지 파일", "Cover files"),
        CellsHave = new("칸에는 썸네일", "Thumbnails"), ColumnHas = new("뷰어창 왼쪽에 새 파일", "New files in the viewer");

    public static readonly LocalText Came = new("가져온 것", "What came over");
    public static readonly LocalText CameCovers = new("썸네일 {0:N0}개", "{0:N0} thumbnails"), CameFiles = new("원본에 붙인 jpg와 움짤 {0:N0}개", "{0:N0} JPGs and GIFs tied to their originals"),
        CameTags = new("태그 {0:N0}개", "{0:N0} tags"), CameFolders = new("폴더 {0:N0}개", "{0:N0} folders");
    public static readonly LocalText ClipsBehind = new("움직이는 썸네일에 쓸 영상은 뒤에서 하나씩 만들고 있어요. 그동안 그냥 써도 돼요.", "The seconds of video for moving thumbnails are being made behind, one after another. You can carry on meanwhile.");
    public static readonly LocalText LeftOut = new("못 가져온 것 {0:N0}개", "{0:N0} did not come over");
    public static LocalText LeftOf(OldAppWhy why) => why switch {
        OldAppWhy.DriveAway => LeftDrive, OldAppWhy.FolderGone => LeftFolder, OldAppWhy.NoPicture => LeftPicture,
        OldAppWhy.Damaged => LeftDamaged, OldAppWhy.InsideTheProgram => LeftInside, _ => LeftFailed,
    };
    public static readonly LocalText LeftDrive = new("지금 연결되지 않은 하드에 있어요. 그 하드를 꽂으면 알아서 가져와요.", "On a drive that isn't connected now. It comes over by itself when you plug that drive in.");
    public static readonly LocalText LeftFolder = new("폴더를 찾을 수 없었어요.", "The folder could not be found.");
    public static readonly LocalText LeftPicture = new("표지 파일이 없어져서 가져올 그림이 없어요.", "The cover file is gone, so there is no picture to bring over.");
    public static readonly LocalText LeftDamaged = new("LoveMyShelf의 기록이 깨져 있어서 읽을 수 없었어요.", "LoveMyShelf's record is damaged and could not be read.");
    public static readonly LocalText LeftInside = new("사진이 LoveMyShelf 프로그램 안에 들어 있어요(예전 방식).", "The photo is inside the LoveMyShelf program itself (the old way).");
    public static readonly LocalText LeftFailed = new("가져오다가 문제가 생겼어요. [다시 가져오기]를 누르면 다시 해 봐요.", "Something went wrong. [Bring over again] tries it once more.");
    public static readonly LocalText MoreNames = new("그 밖에 {0:N0}개", "and {0:N0} more");

    // The card in the settings
    public static readonly LocalText CardTitle = new("LoveMyShelf에서 가져오기", "Bring over from LoveMyShelf");
    public static readonly LocalText CardBody = new("LoveMyShelf의 기록과 표지 파일은 읽기만 하고 아무것도 바꾸지 않아요. 여기에 이미 있는 썸네일과 태그도 그대로 있어요. 움짤 표지가 있던 썸네일은 그 움짤과 같은 구간에서 움직여요.",
        "LoveMyShelf's records and cover files are only read; nothing in them changes. The thumbnails and tags you have here stay as they are, too. A thumbnail that had a GIF cover moves in the same part as that GIF.");
    public static readonly LocalText CardRuns = new("가져오고 있어요. 뒤에서 하니까 그냥 써도 돼요.", "Bringing over. It goes on behind, so you can carry on.");
    public static readonly LocalText CardStopped = new("가져오다가 멈췄어요. 여기까지 가져온 것은 그대로 있어요.", "It was stopped. What came over so far stays.");
    public static readonly LocalText CardAgain = new("LoveMyShelf에서 새로 만든 것이 있으면 [다시 가져오기]로 그것만 더 가져와요.", "If you made something new in LoveMyShelf, [Bring over again] brings over just that.");
    public static readonly LocalText CardWaits = new("연결되지 않은 하드에 있는 것은 그 하드를 꽂으면 알아서 가져와요.", "What is on a drive that isn't connected comes over by itself when you plug it in.");

    // The keys
    public static readonly LocalText KeysTitle = new("바뀐 키", "Keys that changed");
    public static readonly LocalText KeysBody = new("뷰어창에서 LoveMyShelf와 뜻이 달라진 키예요. 손에 익은 키가 편하면 바꿀 수 있어요.", "In the viewer, these keys mean something other than in LoveMyShelf. If your hands are used to those, you can change them back.");
    public static readonly LocalText KeysUse = new("LoveMyShelf 키로 바꾸기", "Use LoveMyShelf's keys");
    public static readonly LocalText KeysBack = new("되돌리기", "Undo");
    public static readonly LocalText KeysBackTip = new("바꾸기 전의 키로 돌아가요", "Brings back the keys from before");
    public static readonly LocalText KeysWhat = new("하는 일", "What it does"), KeysNow = new("지금", "Now"), KeysThen = new("바꾸면", "Then");
    public static readonly LocalText KeysUsed = new("지금은 LoveMyShelf의 키예요.", "LoveMyShelf's keys are in use.");
    public static readonly LocalText KeysFull = new("전체 화면은 F11로도 켜고 꺼요.", "F11 also turns the full screen on and off.");
}
