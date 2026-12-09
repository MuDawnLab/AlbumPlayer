namespace GanJik.Core;

/// <summary>The words of covers and tags. Korean first, the way people say it; the English follows it closely.</summary>
public static class CoverTexts {
    // A thumbnail brought over from LoveMyShelf that something was drawn on
    public static readonly LocalText DrawnNote = new(
        "이 썸네일에는 LoveMyShelf에서 그리거나 가린 것이 들어 있어요. 고쳐서 저장하면 그것이 빠져요.",
        "Something was drawn or hidden on this thumbnail in LoveMyShelf. Change and save it, and that is gone from it.");

    // The large view's bar
    public static readonly LocalText OpenWindow = new("썸네일 만들기", "Make a thumbnail");
    public static readonly LocalText SetNow = new("지금 화면 썸네일로 설정", "Set this as the thumbnail");
    public static readonly LocalText OpenWindowTip = new("옆에서 모양, 회전, 장면, 보정을 정해서 썸네일을 만들어요", "Make a thumbnail beside the picture: shape, turn, scene, adjustments");
    public static readonly LocalText SetNowTip = new("보이는 그대로 썸네일로 정해요", "Set what shows as the thumbnail");
    // While a drawn box stands ready.
    public static readonly LocalText SetBoxNow = new("지금 네모 썸네일로 설정", "Set this box as the thumbnail");
    public static readonly LocalText SetBoxNowTip = new("그린 네모 그대로 썸네일로 정해요", "Set the box as drawn as the thumbnail");
    public static readonly LocalText SetAndAdded = new("썸네일을 정하고 ‘{0}’ 폴더를 [간직하기]에 추가했어요", "The thumbnail is set, and the folder ‘{0}’ is added to Album Player");
    public static readonly LocalText SetDone = new("썸네일을 정했어요", "The thumbnail is set");
    // The first time only: the album comes forward to show where thumbnails go.
    public static readonly LocalText FirstTitle = new("썸네일이 앨범 맨 앞에 정리됐어요", "The thumbnail is first in the album");
    public static readonly LocalText FirstBody = new(
        "방금 고른 장면이 이렇게 모여요. 두 번 누르면 그 장면부터 다시 볼 수 있어요.\n\n다음부터는 뒤에서 조용히 정리할게요. 보던 창은 내려가지 않으니 계속 보시면 돼요. 모아 둔 썸네일은 아래 줄의 [앨범]에서 볼 수 있어요.",
        "The scenes you choose gather here. Double-click one to watch from that scene.\n\nFrom now on this is done quietly behind. The window you are watching stays in front. Your thumbnails are under [Album] in its bottom row.");
    public static readonly LocalText FirstBack = new("보던 화면으로 돌아가기", "Back to what I was watching");
    public static readonly LocalText ShapeHint = new(
        "앨범 바둑판의 칸 모양을 바꿀 수 있어요. 지금은 {0}이고, 아래에서 눌러 보면 바로 바뀌어요. 나중에는 설정 및 설명의 '칸 모양'에서 바꿔요.",
        "The shape of the grid that shows in-app thumbnails can be changed. It is {0} now; press one below to try it. Later it is in Settings & Guide, 'Shape of the cells'.");

    // The cover window
    public static readonly LocalText MakeTitle = new("썸네일 만들기", "Make a thumbnail");
    public static readonly LocalText ChangeTitle = new("썸네일 수정", "Change the thumbnail");
    public static readonly LocalText Save = new("썸네일 저장", "Save thumbnail");
    public static readonly LocalText SaveChange = new("이대로 고치기", "Save the change");
    public static readonly LocalText OneMore = new("썸네일 하나 더 만들기", "Make one more thumbnail");
    public static readonly LocalText OneMoreTip = new(
        "지금 썸네일은 그대로 두고, 이 모양으로 썸네일을 하나 더 만들어요.",
        "Leaves the thumbnail as it is and makes one more thumbnail from what is in the frame now.");
    public static readonly LocalText SaveAsFile = new("새 파일로 저장", "Save as new file");
    public static readonly LocalText SaveAsFileTip = new(
        "틀 안의 그림을 원래 화질 그대로 JPG 파일로 따로 저장해요. 원본은 그대로예요. 어디에 둘지는 설정 및 설명의 '새로 만든 파일 저장하기'에서 정해요.",
        "Saves what is in the frame as a JPG file of its own, at the picture's own quality. The original stays as it is. Where it goes is set in Settings & Guide under Saving new files.");
    public static readonly LocalText Close = new("닫기", "Close");
    public static readonly LocalText Cancel = new("취소", "Cancel");
    public static readonly LocalText CancelTip = new("저장하지 않고, 여기서 바꾼 것을 되돌려요 (Esc)", "Puts back what was changed here, without saving (Esc)");
    // ✕ at the right of the column's title: the same as [Cancel].
    public static readonly LocalText CloseMaking = new("썸네일 만들기 닫기 (Esc)", "Close Make a thumbnail (Esc)");
    public static readonly LocalText CloseTip = new("썸네일 만들기 닫기 (Esc). [취소]와 같아요. 저장하지 않으니 여기서 바꾼 것이 있으면 사라져요.",
        "Close Make a thumbnail (Esc). The same as [Cancel]: nothing is saved, so whatever was changed here is gone.");
    public static readonly LocalText FrameNumbers = new("위치·크기 숫자", "Position and size in numbers");

    // The part a video's cover moves in, chosen on a strip that comes up from below. The button's words are the user's
    // own.
    public static readonly LocalText Part = new("썸네일이 움직이는 구간 정하기", "Set the part where the thumbnail moves");
    public static readonly LocalText PartTip = new(
        "아래에서 장면 띠가 올라와요. 썸네일에 마우스를 올렸을 때 움직이는 구간을 처음과 끝 손잡이로 정해요. 썸네일 장면보다 앞에서 시작해도 돼요. 이 버튼을 다시 누르거나 Esc로 닫아요.",
        "A strip of scenes comes up from below. With its start and end handles, set the part that moves while the mouse is on the thumbnail. It may start before the thumbnail's scene. Press this button again or Esc to close it.");
    public static readonly LocalText PartCantMake = new(
        "지금은 움직이는 몇 초를 만들 수 없어서 구간도 정할 수 없어요. 기록을 읽기만 하는 중이거나, 영상을 만드는 FFmpeg가 없어요.",
        "The moving seconds can't be made right now, so their part can't be set either: the records are read only, or FFmpeg, which makes the videos, is missing.");
    public static readonly LocalText PartOutside = new(
        "다른 그림으로 만드는 썸네일은 움직이지 않아서 정할 구간이 없어요.",
        "A thumbnail made from another picture doesn't move, so there is no part to set.");
    public static readonly LocalText PartStart = new("시작", "Start");
    public static readonly LocalText PartEnd = new("끝", "End");
    public static readonly LocalText PartTimeTip = new("시간을 적고 Enter. 1:02.5처럼 분:초로 적어도 돼요.", "Type a time and press Enter. Minutes and seconds like 1:02.5 work too.");
    public static readonly LocalText PartLength = new("길이 {0}초", "Length {0} s");
    public static readonly LocalText PartSize = new("약 {0} (어림)", "about {0} (a guess)");
    public static readonly LocalText PartSizeTip = new(
        "이미 만든 썸네일들의 움직이는 몇 초가 차지한 크기로 어림한 값이에요. 실제 크기는 장면에 따라 달라요.",
        "Guessed from how much the moving seconds of the thumbnails you already have take. The real size depends on the scenes.");
    public static readonly LocalText PartNote = new(
        "점선이 썸네일 장면이에요. 길게 할수록 C 드라이브를 더 쓰고 만드는 데 오래 걸려요. 썸네일이 움직일 때 렉은 길이와 상관없어요.",
        "The dotted line is the thumbnail's scene. The longer it is, the more of drive C: it takes and the longer it takes to make. How smoothly the thumbnail moves doesn't depend on the length.");
    public static readonly LocalText PartReset = new("썸네일 장면부터 {0}초로", "From the thumbnail's scene, {0} s");
    public static readonly LocalText PartResetTip = new(
        "구간을 처음처럼 돌려요. 썸네일 장면에서 시작해서 설정의 '썸네일이 움직이는 시간'만큼 움직여요.",
        "Puts the part back as it begins: it starts at the thumbnail's scene and moves for 'How long a thumbnail moves' in the settings.");
    public static readonly LocalText PartOk = new("확인", "OK");
    public static readonly LocalText PartOkTip = new("띠를 닫아요. 정한 구간은 썸네일을 저장할 때 같이 저장돼요 (Enter)", "Closes the strip. The part is saved with the thumbnail when you save it (Enter)");
    public static readonly LocalText PartPreview = new("움직이는 구간 미리보기", "Preview of the moving part");
    // One line over the strip's cells while nothing shows in them (194).
    public static readonly LocalText PartReading = new("장면을 읽는 중…", "Reading the scenes…");
    public static readonly LocalText PartMissing = new(
        "파일을 찾지 못해 장면을 읽지 못했어요. 옮겨졌거나 드라이브가 빠졌을 수 있어요.",
        "The file wasn't found, so its scenes couldn't be read. It may have moved, or its drive may be out.");
    public static readonly LocalText PartUnreadable = new(
        "이 영상의 크기와 길이를 읽지 못해서 장면을 보여 줄 수 없어요.",
        "This video's size and length couldn't be read, so its scenes can't be shown.");
    public static readonly LocalText PartNoLength = new(
        "이 영상은 길이를 알 수 없어서 장면을 보여 줄 수 없어요.",
        "This video's length isn't known, so its scenes can't be shown.");
    public static readonly LocalText PartNoScenes = new(
        "장면을 읽지 못했어요. 파일이 손상됐거나 이 앱이 열 수 없는 형식일 수 있어요.",
        "Its scenes couldn't be read. The file may be damaged, or in a format this app can't open.");
    public static readonly LocalText PartPlay = new("미리보기", "Preview");
    public static readonly LocalText PartPause = new("멈춤", "Pause");
    public static readonly LocalText Unsaved = new("만들던 썸네일이 아직 저장되지 않았어요.", "The thumbnail you were making is not saved yet.");
    public static readonly LocalText SaveAndGo = new("저장하고 넘어가기", "Save and go on");
    public static readonly LocalText DropAndGo = new("저장하지 않기", "Don't save");
    public static readonly LocalText Stay = new("계속 만들기", "Keep making it");
    public static readonly LocalText CouldNotRead = new("이 파일은 읽을 수 없어요", "This file can't be read");

    public static readonly LocalText Shape = new("모양", "Shape");
    public static readonly LocalText KeepShape = new("비율 고정", "Keep this shape");
    public static readonly LocalText KeepShapeTip = new(
        "켜 두면 모서리와 변을 어떻게 끌어도 모양은 그대로이고 크기만 바뀌어요. 모양은 버튼이나 숫자로 골라요. 새 썸네일도 이 모양으로 시작해요.",
        "While on, however the corners and edges are dragged the shape stays and only the size changes. Pick the shape with the buttons or the numbers. New thumbnails start in this shape too.");
    public static readonly LocalText OneCell = new("1칸", "1 cell");
    public static readonly LocalText TwoCells = new("2칸", "2 cells");
    public static readonly LocalText ThreeCells = new("3칸", "3 cells");
    public static readonly LocalText OneCellTip = new(
        "바둑판 칸과 같은 모양으로 잘라요. 칸에 빈 띠 없이 꽉 차요.",
        "Cuts the thumbnail in the shape of the grid's cells, so it fills its cell with no empty bands.");
    public static readonly LocalText TwoCellsTip = new(
        "칸 두 개를 나란히 차지하는 넓은 썸네일로 잘라요. 두 칸에 빈 띠 없이 꽉 차요.",
        "Cuts a wide thumbnail that takes two cells side by side and fills both with no empty bands.");
    public static readonly LocalText ThreeCellsTip = new(
        "칸 세 개를 나란히 차지하는 아주 넓은 썸네일로 잘라요. 세 칸에 빈 띠 없이 꽉 차요.",
        "Cuts a very wide thumbnail that takes three cells side by side and fills all three with no empty bands.");
    /// <summary>What one of the three says when the mouse is on it: its words and the shape ("… (9:16)").</summary>
    public static string CellsTip(int cells, double cellShape) =>
        (cells == 1 ? OneCellTip : cells == 2 ? TwoCellsTip : ThreeCellsTip).Now + " (" + CoverShapes.Name(CoverShapes.Cells(cellShape, cells)) + ")";
    public static readonly LocalText Whole = new("원본 그대로", "Uncropped");
    public static readonly LocalText WholeTip = new("원본 사진 전체를 원래 모양 그대로 써요.", "Goes back to the whole picture, in its own shape.");
    public static readonly LocalText WidthBox = new("가로 (16이나 1080처럼 아무 숫자)", "Width (any number, like 16 or 1080)");
    public static readonly LocalText HeightBox = new("세로 (9나 1920처럼 아무 숫자)", "Height (any number, like 9 or 1920)");
    public static readonly LocalText ZoomWithFrame = new("틀 따라 사진 확대·축소", "Zoom the picture with the frame");
    public static readonly LocalText ZoomWithFrameTip = new(
        "꺼 두면 사진은 가만히 있고 틀만 움직여요. 켜면 틀이 늘 가운데를 채우고 사진이 틀을 따라 커지고 작아져요.",
        "Off: the picture stays still and only the frame moves. On: the frame always fills the middle and the picture zooms in and out with it.");
    public static readonly LocalText FitWindow = new("화면에 맞추기", "Fit to the window");
    public static readonly LocalText FitWindowTip = new("사진 전체와 틀이 창에 다 보이게 해요.", "Shows the whole picture and the frame in the window.");
    public static readonly LocalText Rotation = new("회전", "Rotation");
    public static readonly LocalText RatioPositionNumbers = new("비율·위치 숫자", "Ratio & position numbers");
    public static readonly LocalText FineRotation = new("미세 회전", "Fine rotation");
    public static readonly LocalText ColorBrightnessAdjust = new("색·밝기 보정", "Color & brightness");
    public static readonly LocalText RotateLeft = new("왼쪽으로 0.1° 돌리기", "Turn 0.1° to the left");
    public static readonly LocalText RotateRight = new("오른쪽으로 0.1° 돌리기", "Turn 0.1° to the right");
    public static readonly LocalText RotateQuarterLeft = new("왼쪽으로 90° 돌리기", "Turn 90° to the left");
    public static readonly LocalText RotateQuarter = new("오른쪽으로 90° 돌리기", "Turn 90° to the right");
    public static readonly LocalText RotationBox = new("각도 (-180 ~ 180)", "Angle (-180 to 180)");
    // The turn's bar.
    public static readonly LocalText RotationBar = new(
        "끌거나 누른 곳의 각도로 바로 돌아가요(-180° ~ 180°, 0.1°씩). 막대 위에서 휠을 한 칸 굴리면 0.1°씩 돌아요. 한 번 끈 것은 Ctrl+Z 한 번으로 되돌아가요.",
        "Drag it, or click on it, and the picture turns to that angle at once (-180° to 180°, in steps of 0.1°). One notch of the wheel on the bar turns it 0.1°. One Ctrl+Z takes back a whole drag.");
    public static readonly LocalText TurnUndone = new("회전을 되돌렸어요", "Turn taken back");

    public static readonly LocalText Peek = new("내 바둑판에서는 이렇게 보여요", "How it shows in your grid");
    public static readonly LocalText PeekFills = new("칸에 꽉 차요.", "It fills its cell exactly.");
    public static readonly LocalText PeekOne = new("칸의 {0}%를 채워요.", "It fills {0}% of its cell.");
    public static readonly LocalText PeekTwo = new("가로로 길어서 칸 두 개를 차지해요 (두 칸의 {0}%).", "It is wide, so it takes two cells ({0}% of them).");
    public static readonly LocalText PeekThree = new("가로로 길어서 칸 세 개를 차지해요 (세 칸의 {0}%).", "It is wide, so it takes three cells ({0}% of them).");
    public static readonly LocalText PeekSize = new("썸네일 크기 {0} × {1}", "Thumbnail size {0} × {1}");
    public static readonly LocalText FoldColumn = new("옆 설정 접기", "Fold the settings at the side");
    public static readonly LocalText ShowColumn = new("옆 설정 펴기", "Show the settings at the side");

    // Scenes of a video
    public static readonly LocalText Scene = new("장면", "Scene");
    // (The keys they have now are put after them:, 13.)
    public static readonly LocalText PreviousScene = new("이전 장면", "Previous scene");
    public static readonly LocalText NextScene = new("다음 장면", "Next scene");
    public static readonly LocalText SkipBack = new("뒤로 건너뛰기", "Skip back");
    public static readonly LocalText SkipForward = new("앞으로 건너뛰기", "Skip forward");
    public static readonly LocalText ChooseScene = new("장면 고르기…", "Choose a scene…");
    public static readonly LocalText ChooseSceneTip = new(
        "이 장면 앞뒤의 장면들을 한눈에 보고 골라요.",
        "Shows the scenes before and after this one side by side, to pick from.");
    public static readonly LocalText SceneTime = new("{0} / {1}", "{0} / {1}");
    public static readonly LocalText ScenePlaying = new("재생 중 · 미리보기를 누르면 그 장면으로 돌아가요", "Playing · Click the preview to go back to it");

    // The scene picker
    public static readonly LocalText PickerTitle = new("장면 고르기", "Choose a scene");
    public static readonly LocalText PickerSize = new("장면 크기", "Scene size");
    public static readonly LocalText PickerStep = new("장면 사이 간격", "Time between scenes");
    public static readonly LocalText PickerEarlier = new("더 앞 장면", "Earlier scenes");
    public static readonly LocalText PickerLater = new("더 뒤 장면", "Later scenes");
    public static readonly LocalText PickerUse = new("이 장면으로", "Use this scene");
    public static readonly LocalText PickerHint = new("장면을 누르면 골라지고, 두 번 누르면 바로 그 장면으로 가요.", "Click a scene to choose it; double-click to go straight to it.");
    public static readonly LocalText Seconds = new("초", "s");

    // What happened
    public static readonly LocalText Made = new("썸네일을 만들었어요", "The thumbnail is made");
    public static readonly LocalText MadeMore = new("썸네일을 하나 더 만들었어요", "One more thumbnail is made");
    public static readonly LocalText Changed = new("썸네일을 고쳤어요", "The thumbnail is changed");
    public static readonly LocalText CouldNotMake = new("썸네일을 만들지 못했어요", "The thumbnail could not be made");
    public static readonly LocalText CouldNotMakeBody = new(
        "원본을 읽을 수 없거나 기록을 쓸 수 없었어요. 무슨 일이 있었는지는 errors.txt에 적어 두었어요.",
        "The original could not be read, or the record could not be written. What happened is written in errors.txt.");
    public static readonly LocalText Making = new("썸네일을 만드는 중…", "Making the thumbnail…");
    public static readonly LocalText NothingToCover = new("아직 화면에 뜬 장면이 없어요", "There is no scene on screen yet");
    public static readonly LocalText ClipJob = new("‘{0}’ 썸네일의 움직이는 부분 만들기", "Making the moving part of the thumbnail of ‘{0}’");
    public static readonly LocalText ClipWaits = new("동영상을 보는 동안 기다려요", "Waits while a video plays");
    public static readonly LocalText ClipNoOriginal = new("원본을 찾지 못했어요", "The original was not found");
    public static readonly LocalText ClipTitle = new("움직이는 길이", "How long it moves");
    public static readonly LocalText ClipLead = new("마우스를 올렸을 때 움직이는 길이", "How long it moves while the mouse is on it");
    public static readonly LocalText ClipLeadMany = new("고른 썸네일 {0}개가 움직이는 길이", "How long the {0} chosen thumbnails move");
    public static readonly LocalText ClipEnds = new("원본이 먼저 끝나면 거기까지만 움직여요.", "It moves only as far as the original goes.");
    public static readonly LocalText ClipSet = new("바꾸기", "Change");
    public static readonly LocalText ClipChanging = new("움직이는 길이를 {0}초로 바꾸고 있어요", "Changing how long it moves to {0} s");
    public static readonly LocalText ClipChangingWaits = new("동영상 재생을 멈추면 만들기 시작해요.", "It is made once the video stops playing.");
    public static readonly LocalText ClipNotChanged = new("움직이는 길이를 바꾸지 못했어요", "How long it moves could not be changed");
    public static readonly LocalText ClipPlugIn = new("원본이 든 드라이브를 연결한 다음 다시 해 주세요.", "Connect the drive the original is on and try again.");
    public static readonly LocalText ClipLogged = new("무슨 일이 있었는지는 errors.txt에 적어 두었어요.", "What happened is written in errors.txt.");
    public static readonly LocalText FileSaved = new("새 파일로 저장했어요 · {0}", "Saved as a new file · {0}");
    public static readonly LocalText FileSavedElsewhere = new("그 폴더에 쓸 수 없어서 여기에 저장했어요 · {0}", "That folder can't be written to, so it was saved here · {0}");
    public static readonly LocalText FileNotSaved = new("새 파일로 저장하지 못했어요", "The new file could not be saved");
    // Thumbnail context menu items.
    public static readonly LocalText MenuSaveFile = new("썸네일 새 파일로 저장(원본화질)", "Save the thumbnail as a new file (original quality)");
    public static readonly LocalText AboutSaveFile = new(
        "이 썸네일의 자른 곳과 보정 그대로, 원본 화질의 JPG 파일을 새로 만들어요. 원본과 썸네일은 그대로예요. 어디에 놓을지는 설정의 ‘새로 만든 파일 저장하기’를 따라요.",
        "Makes a new JPG file at the original's quality, cut and adjusted just as this thumbnail is. The original and the thumbnail stay as they are. Where it goes follows ‘Saving new files’ in the settings.");
    public static readonly LocalText SaveFileNoOriginal = new("원본을 찾을 수 없어서 저장하지 못했어요. 원본이 있는 하드가 꽂혀 있는지 봐 주세요.",
        "The original can't be found, so nothing was saved. See that the drive it is on is plugged in.");
    public static readonly LocalText MenuMovingFromCover = new("이 썸네일 기준으로 움짤 만들기", "Make a GIF from this thumbnail");
    public static readonly LocalText EditedSuffix = new("_편집", "_edited");

    // The folder window's menus
    public static readonly LocalText MenuMake = new("썸네일 만들기", "Make a thumbnail");
    public static readonly LocalText MenuChange = new("썸네일 수정", "Change the thumbnail");
    public static readonly LocalText MenuClip = new("움직이는 길이…", "How long it moves…");
    public static readonly LocalText MenuOneMore = new("썸네일 하나 더 만들기", "Make one more thumbnail");
    public static readonly LocalText MenuOutside = new("밖에서 만든 그림을 썸네일로…", "Use a picture made elsewhere as a thumbnail…");
    public static readonly LocalText MenuHide = new("썸네일 숨기기", "Hide the thumbnail");
    public static readonly LocalText MenuHideMany = new("썸네일 {0}장 숨기기", "Hide {0} thumbnails");
    public static readonly LocalText MenuShowHidden = new("숨긴 썸네일 다시 표시 ({0})", "Show hidden thumbnails again ({0})");
    public static readonly LocalText MenuOrder = new("썸네일 순서", "Order of thumbnails");
    public static readonly LocalText OrderEarlier = new("앞으로", "Earlier");
    public static readonly LocalText OrderLater = new("뒤로", "Later");
    public static readonly LocalText OrderFirst = new("맨 앞으로", "To the front");
    public static readonly LocalText OrderAuto = new("자동 순서로", "Back to the automatic order");
    public static readonly LocalText MenuDelete = new("썸네일 지우기", "Delete the thumbnail");
    /// <summary>In the large view, where the Delete key sends the original to the Recycle Bin.</summary>
    public static readonly LocalText MenuDeleteKeeps = new("썸네일 지우기 (원본은 그대로)", "Delete the thumbnail (the original stays)");
    public static readonly LocalText MenuDeleteMany = new("썸네일 {0}개 지우기", "Delete {0} thumbnails");
    // What each of those lines does, said beside the menu while the line is the chosen one. The same line has the same
    // words in the album and in the large view.
    public static readonly LocalText AboutDelete = new(
        "썸네일 휴지통으로 가요. 30일 안에는 되살릴 수 있어요. 원본은 그대로예요.",
        "Goes to the thumbnail bin. It can be brought back within 30 days. The original stays as it is.");
    public static readonly LocalText AboutDeleteMany = new(
        "고른 썸네일이 썸네일 휴지통으로 가요. 30일 안에는 되살릴 수 있어요. 원본은 그대로예요.",
        "The chosen thumbnails go to the thumbnail bin. They can be brought back within 30 days. The originals stay as they are.");
    public static readonly LocalText AboutHide = new(
        "이 썸네일만 앨범에서 안 보여요. 지워지지 않아요.",
        "Only this thumbnail is not shown in the album. Nothing is deleted.");
    public static readonly LocalText AboutHideMany = new(
        "고른 썸네일만 앨범에서 안 보여요. 지워지지 않아요.",
        "Only the chosen thumbnails are not shown in the album. Nothing is deleted.");
    public static readonly LocalText AboutShowHidden = new("숨겨 둔 썸네일이 앨범에 다시 보여요.", "The hidden thumbnails show in the album again.");
    public static readonly LocalText AboutChange = new("이 썸네일의 장면, 자를 곳, 보정을 고쳐요.", "Changes this thumbnail's scene, where it is cut and its adjustments.");
    public static readonly LocalText AboutOneMore = new(
        "같은 파일에 썸네일을 하나 더 만들어요. 썸네일마다 앨범에 칸이 하나씩 생겨요.",
        "Makes one more thumbnail for the same file. Each thumbnail gets a tile of its own in the album.");
    public static readonly LocalText AboutClip = new("마우스를 올렸을 때 움직이는 길이만 바꿔요.", "Changes only how long it moves under the mouse.");
    public static readonly LocalText AboutOrder = new("한 파일에 썸네일이 여럿일 때 놓이는 차례를 바꿔요.", "Changes the order the thumbnails stand in when a file has several.");
    public static readonly LocalText AboutOutside = new(
        "다른 프로그램에서 만든 그림 파일을 이 파일의 썸네일로 써요.",
        "Uses a picture file made in another program as this file's thumbnail.");
    public static readonly LocalText Deleted = new("썸네일을 썸네일 휴지통에 넣었어요", "The thumbnail was put in the thumbnail bin");
    public static readonly LocalText DeletedMany = new("썸네일 {0}개를 썸네일 휴지통에 넣었어요", "{0} thumbnails were put in the thumbnail bin");
    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText Hidden = new("썸네일을 숨겼어요", "The thumbnail is hidden");
    public static readonly LocalText HiddenBody = new("썸네일을 오른쪽 클릭하면 [숨긴 썸네일 다시 표시]가 있어요.", "Right-click the thumbnail for [Show hidden thumbnails again].");
    public static readonly LocalText OutsidePick = new("썸네일로 쓸 그림 고르기", "Choose the picture to use as a thumbnail");
    public static readonly LocalText OutsideKinds = new("그림 (jpg, png, webp, bmp)", "Pictures (jpg, png, webp, bmp)");
    public static readonly LocalText OtherPicture = new("다른 그림 고르기", "Choose another picture");
    public static readonly LocalText OtherPictureTip = new(
        "밝기와 색, 모양은 그대로 두고 그림만 바꿔요. 자를 곳은 새 그림에 맞춰 다시 잡고, 일부만 보정한 곳은 빠져요. 되돌리기 Ctrl+Z",
        "Only the picture changes; the brightness and colors and the shape stay. Where to cut is set anew for the new picture, and the parts adjusted on their own go. Undo Ctrl+Z");
    public static readonly LocalText OtherCame = new("그림을 바꿨어요 · 되돌리기 Ctrl+Z", "The picture is another one now · Undo Ctrl+Z");
    public static readonly LocalText OtherBack = new("앞의 그림으로 되돌렸어요", "The picture before is back");
    public static readonly LocalText OtherUnread = new("그 그림은 읽을 수 없어서 앞의 그림을 그대로 뒀어요", "That picture can't be read, so the one before stays");

    // One thumbnail's adjustments copied and pasted on others (the first of its five).
    public static readonly LocalText MenuCopyLook = new("보정 복사", "Copy adjustments");
    public static readonly LocalText MenuPasteLook = new("보정 붙이기", "Paste adjustments");
    public static readonly LocalText MenuPasteLookMany = new("보정 붙이기 ({0}개)", "Paste adjustments ({0})");
    public static readonly LocalText AboutCopyLook = new(
        "이 썸네일의 밝기, 대비, 채도, 색 온도, 선명하게, 밝은 곳·어두운 곳, 생동감을 기억해 둬요. 자른 곳, 회전, 일부만 보정한 곳은 복사하지 않아요.",
        "Remembers this thumbnail's brightness, contrast, saturation, color temperature, sharpness, bright and dark areas and vibrance. Where it is cut, how it is turned and the parts adjusted on their own are not copied.");
    public static readonly LocalText AboutPasteLook = new(
        "복사해 둔 보정을 이 썸네일에 똑같이 넣어요. 자른 곳과 회전은 그대로예요. 되돌리기 Ctrl+Z",
        "Puts the copied adjustments on this thumbnail. Where it is cut and how it is turned stay. Undo Ctrl+Z");
    public static readonly LocalText AboutPasteLookMany = new(
        "복사해 둔 보정을 고른 썸네일에 모두 똑같이 넣어요. 자른 곳과 회전은 그대로예요. 되돌리기 Ctrl+Z",
        "Puts the copied adjustments on every chosen thumbnail. Where each is cut and how it is turned stay. Undo Ctrl+Z");
    public static readonly LocalText AboutPasteNothing = new("먼저 다른 썸네일에서 [보정 복사]를 눌러 주세요.", "First choose [Copy adjustments] on another thumbnail.");
    public static readonly LocalText LookCopied = new("보정을 복사했어요", "The adjustments are copied");
    public static readonly LocalText LookCopiedBody = new("붙일 썸네일을 오른쪽 클릭하고 [보정 붙이기]를 누르세요.", "Right-click the thumbnail to put them on and choose [Paste adjustments].");
    public static readonly LocalText PasteJob = new("썸네일 {0}개에 보정 붙이기", "Pasting adjustments on {0} thumbnails");
    public static readonly LocalText DoingPaste = new("보정 붙이는 중", "Pasting adjustments");
    public static readonly LocalText LookPasting = new("썸네일 {0}개에 보정을 붙이고 있어요", "Pasting the adjustments on {0} thumbnails");
    public static readonly LocalText LookPasted = new("썸네일 {0}개의 보정을 바꿨어요", "The adjustments of {0} thumbnails are changed");
    public static readonly LocalText LookUndoButton = new("되돌리기 (Ctrl+Z)", "Undo (Ctrl+Z)");
    public static readonly LocalText LookPasteSkipped = new("{0}개는 원본이 없거나 하드가 빠져 있어서 건너뛰었어요.", "{0} were skipped: the original is gone or its drive is not plugged in.");
    public static readonly LocalText LookPasteSame = new("{0}개는 이미 같은 보정이에요.", "{0} had these adjustments already.");
    public static readonly LocalText LookPasteDrawn = new(
        "{0}개는 LoveMyShelf에서 그리거나 가린 것이 있어서 건너뛰었어요. 하나씩 직접 고치면 보정을 바꿀 수 있지만 그린 것은 빠져요.",
        "{0} were skipped: something was drawn or hidden on them in LoveMyShelf. Change them one at a time by hand to change their adjustments, but what was drawn is gone from them then.");
    public static readonly LocalText LookPasteMeanwhile = new("{0}개는 그사이 손으로 고쳐서 그대로 뒀어요.", "{0} were changed by hand meanwhile and stay as they are.");
    public static readonly LocalText LookPasteFailed = new("{0}개는 읽거나 쓰지 못했어요. 무슨 일이 있었는지는 errors.txt에 적어 두었어요.", "{0} could not be read or written. What happened is written in errors.txt.");
    public static readonly LocalText LookPasteNone = new("보정을 바꾼 썸네일이 없어요", "No thumbnail was changed");
    public static readonly LocalText LookPasteStopped = new("보정 붙이기를 멈췄어요. 썸네일은 그대로예요.", "Pasting adjustments stopped. The thumbnails are as they were.");
    public static readonly LocalText LookPasteUndone = new("보정 붙이기를 되돌렸어요 ({0}개)", "The pasted adjustments are taken back ({0})");
    public static readonly LocalText LookUndoKept = new("{0}개는 그사이 다시 고쳐서 그대로 뒀어요.", "{0} were changed again since and stay as they are.");

    // The cover bin
    public static readonly LocalText BinOpen = new("썸네일 휴지통 ({0})", "Thumbnail bin ({0})");
    public static readonly LocalText BinRestore = new("복원", "Restore");
    public static readonly LocalText BinRestoreMany = new("썸네일 {0}개 복원", "Restore {0} thumbnails");
    public static readonly LocalText BinDelete = new("완전히 지우기", "Delete for good");
    public static readonly LocalText BinEmpty = new("썸네일 휴지통 비우기", "Empty the thumbnail bin");
    public static readonly LocalText BinIsEmpty = new("썸네일 휴지통이 비어 있어요", "The thumbnail bin is empty");
    public static readonly LocalText BinNote = new(
        "지운 썸네일은 여기에 30일 동안 있어요. 원본 파일과는 상관없어요.",
        "A deleted thumbnail stays here for 30 days. The original files have nothing to do with it.");
    public static readonly LocalText BinRestored = new("썸네일을 되살렸어요", "The thumbnail is back");

    // Tags
    public static readonly LocalText Tags = new("태그", "Tags");
    public static readonly LocalText TagsTip = new("태그 모아 보기", "Show what carries a tag");
    public static readonly LocalText MenuTags = new("태그…", "Tags…");
    public static readonly LocalText TagWindowTitle = new("태그", "Tags");
    public static readonly LocalText TagFor = new("고른 {0}개에 붙일 태그", "Tags for the {0} chosen");
    public static readonly LocalText TagForOne = new("‘{0}’에 붙일 태그", "Tags for ‘{0}’");
    public static readonly LocalText TagNew = new("새 태그 이름", "Name of a new tag");
    public static readonly LocalText TagAdd = new("붙이기", "Add");
    public static readonly LocalText TagHint = new(
        "태그를 누르면 붙고, 다시 누르면 떼어져요. 태그는 원본에 붙어서, 그 원본의 썸네일에는 모두 같이 붙어요. 원본 파일은 안 건드려요.",
        "Click a tag to put it on; click again to take it off. A tag belongs to the original, so every thumbnail of that original carries it. The original file is not touched.");
    public static readonly LocalText TagSome = new("일부에만 붙어 있어요", "On some of them only");
    public static readonly LocalText TagNone = new("아직 태그가 없어요", "There are no tags yet");
    public static readonly LocalText TagNoneBody = new(
        "썸네일을 오른쪽 클릭하고 [태그…]를 누르면 붙일 수 있어요.",
        "Right-click a thumbnail and choose [Tags…] to put one on.");
    public static readonly LocalText TagClearAll = new("고른 태그 모두 풀기", "Let go of every chosen tag");
    public static readonly LocalText TagManage = new("태그 이름 바꾸기·지우기…", "Rename or delete tags…");
    public static readonly LocalText TagManageTitle = new("태그 이름 바꾸기·지우기", "Rename or delete tags");
    public static readonly LocalText TagRename = new("이름 바꾸기", "Rename");
    public static readonly LocalText TagDelete = new("지우기", "Delete");
    public static readonly LocalText TagDeleteSure = new("한 번 더 누르면 지워요", "Press again to delete");
    public static readonly LocalText TagDeleted = new("‘{0}’ 태그를 지웠어요", "The tag ‘{0}’ is deleted");
    public static readonly LocalText TagCount = new("{0:N0}개", "{0:N0}");
    public static readonly LocalText TagOff = new("‘{0}’ 태그 떼기", "Take off the tag ‘{0}’");
    public static readonly LocalText SearchHintTags = new("이름이나 태그로 찾기 (#태그)", "Search by name or tag (#tag)");

    // The large view
    public static readonly LocalText ViewOriginal = new("원본 보기", "Show the original");
    public static readonly LocalText ViewCover = new("썸네일 보기", "Show the thumbnail");
    public static readonly LocalText CoversOfThis = new("이 파일의 썸네일", "Thumbnails of this file");
    // A file without a thumbnail: the picture its tile shows.
    public static readonly LocalText PlainHeading = new("자동으로 설정된 썸네일", "Automatic thumbnail");
    public static readonly LocalText PlainWords = new("마음에 들면 그대로 두면 돼요. 바꾸려면 {0}", "If you like it, leave it. To change it: {0}");
    public static readonly LocalText PlainMake = new("썸네일 만들기", "Make a thumbnail");
    public static readonly LocalText PlainTip = new("누르면 영상의 처음으로 가요.", "Goes to the beginning of the video.");
    public static readonly LocalText PlainFold = new("접기", "Fold");
    public static readonly LocalText PlainUnfold = new("자동으로 설정된 썸네일 보기", "Show the automatic thumbnail");

    // Offline auto-thumbnail making (내용 파악 도와주는 자동 썸네일 만들기)
    public static readonly LocalText AutoMenu = new("내용 파악 도와주는 자동 썸네일 만들기", "Auto-create thumbnails to preview content");
    public static readonly LocalText AutoAbout = new(
        "영상을 장면으로 나눠 오래 나오고 선명한 장면을 이 컴퓨터 안에서 골라요. 얼굴과 움직이는 곳이 잘리지 않게 영상 모양에 맞춰 잘라서 썸네일을 자동으로 만들어요.",
        "Splits the video into scenes and picks long-lasting, clear ones on this computer. Each is cut in the video's shape, keeping faces and what moves, to make thumbnails automatically.");
    public static readonly LocalText AutoTargetVideos = new("대상 동영상 {0:N0}개", "{0:N0} target videos");
    public static readonly LocalText AutoTargetFolder = new("폴더 ‘{0}’의 동영상 {1:N0}개", "{1:N0} videos in folder ‘{0}’");
    public static readonly LocalText AutoScanning = new("폴더에서 동영상을 찾는 중…", "Looking for videos in the folder…");
    public static readonly LocalText AutoNoVideos = new("이 폴더에 동영상이 없어요.", "There are no videos in this folder.");
    public static readonly LocalText AutoCountLabel = new("영상당 만들 썸네일 수", "Thumbnails per video");
    public static readonly LocalText AutoCountHint = new(
        "2장 이상이면 서로 다른 장면에서 골라요.",
        "With 2 or more, they are chosen from different scenes.");
    public static readonly LocalText AutoExistingLabel = new("이미 썸네일이 있는 영상", "Videos that already have a thumbnail");
    public static readonly LocalText AutoSkipExisting = new("건너뛰기", "Skip");
    public static readonly LocalText AutoAddExisting = new("추가로 만들기", "Make additional");
    public static readonly LocalText AutoClipNote = new(
        "움직이는 썸네일은 지금 설정(‘썸네일이 움직이는 시간’ {0}초)을 그대로 따라요.",
        "Moving thumbnails follow your current setting (‘How long a thumbnail moves’: {0} s).");
    public static readonly LocalText AutoQueueNote = new(
        "[지금 만들기]는 대기열의 차례와 [모두 시작]을 기다리지 않고 바로 시작해요. [대기열에 넣기]는 차례대로 만들어요. 영상을 보는 동안에는 둘 다 ‘언제 만들지’ 설정대로 하고, 앱을 껐다 켜도 이어서 만들어요.",
        "[Make now] starts at once, without waiting for its turn in the queue or for [Start all]. [Add to queue] makes them in turn. While you watch a video, both follow the ‘When to make’ setting, and they go on after the app is restarted.");
    public static readonly LocalText AutoEnqueue = new("대기열에 넣기", "Add to queue");
    public static readonly LocalText AutoMakeNow = new("지금 만들기", "Make now");
    public static readonly LocalText AutoStartedNotice = new("영상 {0:N0}개의 자동 썸네일을 만들어요", "Making automatic thumbnails for {0:N0} videos");
    public static readonly LocalText AutoStartedBody = new(
        "영상을 보는 동안에는 ‘언제 만들지’ 설정대로 해요. 다 되면 알려요.",
        "While you watch a video, the ‘When to make’ setting decides. You are told when they are done.");
    public static readonly LocalText AutoDoneNotice = new("자동 썸네일 {0:N0}장을 만들었어요", "Made {0:N0} automatic thumbnails");
    public static readonly LocalText AutoDoneMissed = new("자동 썸네일 {0:N0}장을 만들었어요 · 영상 {1:N0}개는 못 만들었어요", "Made {0:N0} automatic thumbnails · {1:N0} videos got none");
    public static readonly LocalText AutoJob = new("자동 썸네일 · {0}", "Auto thumbnail · {0}");
    public static readonly LocalText AutoDoing = new("장면을 골라 자동 썸네일을 만드는 중", "Picking scenes and making auto thumbnails");
    public static readonly LocalText AutoQueuedNotice = new("자동 썸네일 만들기 {0:N0}개를 대기열에 넣었어요", "Added {0:N0} auto-thumbnail jobs to the queue");
}

/// <summary>
/// Destination rules for newly created files (default: a subfolder inside the source folder).
/// One rule for "save as a new JPG" in the large view and [Save as new file] in the cover window.
/// </summary>
public static class NewFiles {
    /// <summary>The name of the folder made inside the original's folder.</summary>
    public static string SubfolderName => L.P("앨범 플레이어 편집", "Album Player edits");

    /// <summary>The folder a new file made from this original goes to, by the setting.</summary>
    /// <param name="together">The one folder for everything (also where a file goes when the place asked for can't be written to).</param>
    public static string FolderFor(string original, string placeSetting, string together) {
        string? folder = PathText.Parent(original);
        if (folder == null) return together;
        return placeSetting switch {
            AppSettings.NewFileBeside => folder,
            AppSettings.NewFileTogether => together,
            _ => PathText.Join(folder, SubfolderName),
        };
    }

    /// <summary>The name of a new file made from this original (without its extension): the original's name, the
    /// scene's time for a video, and a mark that it was made here.</summary>
    public static string StemFor(string originalName, double? sceneMs, string suffix) {
        string stem = System.IO.Path.GetFileNameWithoutExtension(originalName);
        if (stem.Length > 120) stem = stem[..120].TrimEnd();
        if (sceneMs is { } ms) {
            var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            stem += string.Create(System.Globalization.CultureInfo.InvariantCulture, $"_{(int)t.TotalHours:00}-{t.Minutes:00}-{t.Seconds:00}.{t.Milliseconds:000}");
        }
        return stem + suffix;
    }
}
