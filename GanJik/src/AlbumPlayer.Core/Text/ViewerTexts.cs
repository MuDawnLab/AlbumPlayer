namespace AlbumPlayer.Core;

/// <summary>The words of the large view: the bar inside the video, the corner notes, the controls window, the
/// adjust panel, the "where to cut" panel and the subtitle explorer. Korean first, the way people say it.</summary>
public static class ViewerTexts {
    // ----- the bar -----
    public static readonly LocalText Close = new("닫기", "Close");
    public static readonly LocalText AlbumButton = new("앨범", "Album");
    public static readonly LocalText AlbumOpen = new("앨범 열기", "Open the album");
    public static readonly LocalText TipAlbum = new("이 파일이 있는 폴더를 앨범으로 열어요", "Opens this file's folder as an album");
    public static readonly LocalText AreaDone = new("✓ 다 그렸어요", "✓ Done drawing");
    public static readonly LocalText AreaFree = new("자유", "Free");
    public static readonly LocalText AreaFreeTip = new("비율을 고정하지 않고 아무 모양으로나 그려요", "Draws any shape, without keeping one");
    public static readonly LocalText AreaMoreTip = new("썸네일 만들기를 열어요", "Opens the thumbnail settings");
    public static readonly LocalText TipPlay = new("재생 / 일시정지", "Play / pause");
    public static readonly LocalText TipMute = new("소리 끄기 / 켜기", "Sound off / on");
    public static readonly LocalText TipVolume = new("볼륨 (↑ ↓)", "Volume (↑ ↓)");
    public static readonly LocalText TipPrevious = new("이전 파일", "Previous file");
    public static readonly LocalText TipNext = new("다음 파일", "Next file");
    public static readonly LocalText TipControls = new("조작 창 (오른쪽 클릭)", "Controls (right-click)");
    public static readonly LocalText TipWorkChip = new("클릭하면 작업 대기열을 열어요 (일시정지 · 취소)", "Click to open the work queue (pause · cancel)");
    // (The key it has now is put after it:, 13.)
    public static readonly LocalText TipClose = new("닫기", "Close");
    public static readonly LocalText TipMinimize = new("최소화", "Minimize");
    public static readonly LocalText TipWindowed = new("창 모드로 (F11)", "Back to a window (F11)");
    public static readonly LocalText SeekTip = new(
        "재생바의 두 곳을 오른쪽 클릭하면 그 사이가 반복돼요. Shift+오른쪽 클릭이면 지워져요.",
        "Right-click two places on the bar: the part between them repeats. Shift + right-click clears it.");

    // ----- corner notes -----
    public static readonly LocalText Loading = new("여는 중…", "Opening…");
    public static readonly LocalText CouldNotOpen = new("이 파일을 열 수 없어요", "This file can't be opened");
    // The small line under it in the middle: why, only where the player said it, and the key to go on.
    public static readonly LocalText UnopenedFormat = new("어떤 형식의 파일인지 알아보지 못했어요", "The kind of file couldn't be recognized");
    public static readonly LocalText UnopenedNothing = new("보여 줄 그림이나 소리를 찾지 못했어요", "No picture or sound to show was found in it");
    public static readonly LocalText UnopenedNext = new("{0} 다음 파일로 넘어가요", "{0} goes on to the next file");
    public static readonly LocalText UnopenedPrevious = new("{0} 앞 파일로 돌아가요", "{0} goes back to the file before");
    public static readonly LocalText CoverUnreadable = new("썸네일 파일을 읽을 수 없어서 원본을 보여 줘요", "The thumbnail's file can't be read, so the original is shown");
    public static readonly LocalText NoPlayer = new("재생기를 시작하지 못했어요", "The viewer could not start");
    public static readonly LocalText Speed = new("재생 속도 {0:0.0}×", "Playback speed {0:0.0}×");
    public static readonly LocalText VolumeNote = new("볼륨 {0}%", "Volume {0}%");
    public static readonly LocalText SoundOff = new("소리 끔", "Sound off");
    public static readonly LocalText BrightnessNormal = new("밝기: 원래대로", "Brightness: normal");
    public static readonly LocalText BrightnessNote = new("밝기 {0:+0;-0} · {1}", "Brightness {0:+0;-0} · {1}");
    public static readonly LocalText BrightnessStyleNote = new("밝기 종류: {0}", "Brightness type: {0}");
    // Display names for brightness styles; LightStyle enum and stored values remain unchanged.
    public static readonly LocalText StyleSoft = new("환하게", "Bright");
    public static readonly LocalText StyleDark = new("어두운 곳 자세히 보기", "See in the dark");
    public static readonly LocalText StyleSheet = new("뽀얗게", "Milky");
    // The two of.
    public static readonly LocalText StyleClean = new("날림 없이", "Keep highlights");
    public static readonly LocalText StyleEven = new("어두운 곳은 그대로", "Keep shadows");
    public static readonly LocalText Contrast = new("대비", "Contrast");
    public static readonly LocalText Saturation = new("채도", "Saturation");
    public static readonly LocalText Temperature = new("색 온도", "Color temp");
    public static readonly LocalText Sharpness = new("선명하게", "Sharpness");
    public static readonly LocalText Brightness = new("밝기", "Brightness");
    // [More] in the adjust lines: whole picture only.
    public static readonly LocalText Highlights = new("밝은 곳", "Bright areas");
    public static readonly LocalText Shadows = new("어두운 곳", "Dark areas");
    public static readonly LocalText Vibrance = new("생동감", "Vibrance");
    public static readonly LocalText MoreLooks = new("더 보기", "More");
    public static readonly LocalText MoreLooksSet = new("더 보기 (바꾼 값 있음)", "More (changed)");
    public static readonly LocalText MoreLooksTip = new("밝은 곳, 어두운 곳, 생동감을 따로 맞춰요. 사진 전체에만 쓰여서, 일부만 보정하는 동안에는 보이지 않아요.",
        "Set the bright areas, the dark areas and vibrance on their own. They are for the whole picture only, so they do not show while you adjust only a part.");
    public static readonly LocalText MoreLooksAbout = new("밝은 곳을 내리면 하얗게 날아간 하늘 같은 곳이 살아나고, 어두운 곳을 올리면 그늘이 밝아져요. 생동감은 옅은 색일수록 많이 바뀌고, 올릴 때 살색은 덜 진해져요.",
        "Lower the bright areas and places blown out to white, like a sky, come back; raise the dark areas and shade gets brighter. Vibrance changes pale colors more, and when raised it deepens skin tones less.");
    public static readonly LocalText SharpenOn = new("선명하게 켬 ({0})", "Sharpen on ({0})");
    public static readonly LocalText SharpenOff = new("선명하게 끔", "Sharpen off");
    public static readonly LocalText LookNormal = new("보정: 원래대로", "Adjustments: normal");
    /// <summary>{0}: the key, in Korean with how it is read behind it ("Q로").</summary>
    public static readonly LocalText LookPut = new("썸네일의 보정을 넣었어요 ({0} 끄기)", "The thumbnail's adjustments are on ({0} turns them off)");
    public static readonly LocalText LookPutNoKey = new("썸네일의 보정을 넣었어요", "The thumbnail's adjustments are on");
    public static readonly LocalText TurnPut = new("썸네일의 회전을 넣었어요", "The thumbnail's turn is on");
    public static readonly LocalText ZoomPut = new("썸네일의 확대를 넣었어요", "The thumbnail's zoom is on");
    public static readonly LocalText TurnZoomPut = new("썸네일의 회전과 확대를 넣었어요", "The thumbnail's turn and zoom are on");
    // {0}: the key the command has now (with none, the words without it).
    public static readonly LocalText LookReset = new("보정 모두 원래대로 · {0} 한 번 더: 되돌리기", "All adjustments back to normal · {0} again: undo");
    public static readonly LocalText LookResetNoKey = new("보정 모두 원래대로", "All adjustments back to normal");
    public static readonly LocalText LookBack = new("보정을 바로 전으로 되돌렸어요", "Adjustments back as they were");
    public static readonly LocalText AutoDone = new("자동 보정 · {0} 한 번 더: 되돌리기", "Auto adjusted · {0} again: undo");
    public static readonly LocalText AutoDoneNoKey = new("자동 보정", "Auto adjusted");
    public static readonly LocalText AutoNothing = new("자동 보정: 고칠 데가 없어요", "Auto adjust: nothing to fix");
    public static readonly LocalText AutoFailed = new("자동 보정을 못 했어요", "Auto adjust did not work");
    // The spots adjusted on their own (the old app's words, where it had them).
    public static readonly LocalText SpotWhole = new("사진 전체", "Whole picture");
    public static readonly LocalText SpotOnly = new("일부만", "Only a part");
    public static readonly LocalText SpotWholeTip = new("사진 전체 보정으로 돌아가요. 고친 부분은 그대로 남아요.", "Back to adjusting the whole picture. The parts you adjusted stay.");
    public static readonly LocalText SpotOnlyTip = new("화면에서 한 부분을 끌어서 고르고 그곳만 보정해요. 영상에서는 그린 자리에 그대로 있고, 움직이는 것을 따라가지는 않아요.",
        "Drag over a part of the picture and adjust only that part. In a video it stays where it was drawn and does not follow what moves.");
    public static readonly LocalText SpotBox = new("네모", "Box");
    public static readonly LocalText SpotEllipse = new("동그라미", "Ellipse");
    public static readonly LocalText SpotSays = new("화면에서 끌어서 고칠 곳을 골라요. 고른 곳만 아래 숫자대로 바뀌고, 다시 고치려면 그곳을 눌러요.",
        "Drag over the picture to pick a part. Only that part changes with the numbers below; click a part to change it again.");
    public static readonly LocalText SpotFeather = new("가장자리 부드럽게", "Soft edge");
    public static readonly LocalText SpotDelete = new("지우기", "Delete");
    // (The key it has now goes in:, 13.)
    public static readonly LocalText SpotDeleteTip = new("고른 부분을 지워요. {0} 키를 누르거나 그 부분을 오른쪽 클릭해도 돼요.", "Deletes the chosen part. The {0} key and a right-click on the part do the same.");
    public static readonly LocalText SpotDeleteTipNoKey = new("고른 부분을 지워요. 그 부분을 오른쪽 클릭해도 돼요.", "Deletes the chosen part. A right-click on the part does the same.");
    public static readonly LocalText SpotUndoTip = new("부분에 방금 한 것을 되돌려요(Ctrl+Z). Ctrl+Y를 누르면 다시 해요.", "Takes back the last thing done to the parts (Ctrl+Z). Ctrl+Y does it again.");
    public static readonly LocalText SpotHint = new("끌어서 보정할 곳 그리기 · 안쪽을 끌면 옮기기 · 모서리나 변을 끌면 크기", "Drag to draw a part to adjust · drag inside to move · drag a corner or a side to resize");
    public static readonly LocalText SpotsFull = new("부분은 {0}개까지 그릴 수 있어요", "Up to {0} parts can be drawn");
    public static readonly LocalText SpotChooseFirst = new("지울 부분을 먼저 눌러서 골라 주세요", "Click the part to delete first");
    public static readonly LocalText RotationNormal = new("회전: 원래대로", "Rotation: normal");
    public static readonly LocalText RotationNote = new("회전 {0}°", "Rotation {0}°");
    // A line drawn to level the picture.
    public static readonly LocalText LevelLine = new("선을 그어 기울기 맞추기", "Draw a line to level");
    public static readonly LocalText LevelHint = new("기울어진 수평선이나 벽을 따라 끌어 주세요 · Esc 그만두기", "Drag along a tilted horizon or wall · Esc to stop");
    public static readonly LocalText LevelTip = new(
        "누른 다음 화면에서 기울어진 수평선이나 벽을 따라 끌어요. 놓으면 그 선이 수평(세로에 가까우면 수직)이 되게 돌아가요. ‘왼쪽·오른쪽으로 조금 돌리기’와 같은 회전이고, Ctrl+Z로 되돌려요.",
        "Click, then drag along a tilted horizon or wall on the picture. When you let go, the picture turns so the line is level (or upright, when it is nearer to that). It is the same turn as ‘Turn a little to the left / right’, and Ctrl+Z takes it back.");
    public static readonly LocalText LevelDone = new("기울기를 맞췄어요: 회전 {0}° · Ctrl+Z 되돌리기", "Levelled: rotation {0}° · Ctrl+Z to undo");
    public static readonly LocalText LevelAlready = new("이미 수평이에요", "It is level already");
    public static readonly LocalText LevelShort = new("선을 조금 더 길게 끌어 주세요", "Drag a slightly longer line");
    public static readonly LocalText LevelUndone = new("기울기 맞추기를 되돌렸어요", "Levelling taken back");
    public static readonly LocalText ZoomNormal = new("확대: 원래대로", "Zoom: normal");
    public static readonly LocalText ZoomNote = new("확대 {0:0.0}×", "Zoom {0:0.0}×");
    public static readonly LocalText SubtitleNormal = new("자막 싱크: 원래대로", "Subtitle timing: normal");
    public static readonly LocalText SubtitleShift = new("자막 {0:+0.0;-0.0}초", "Subtitles {0:+0.0;-0.0} s");
    public static readonly LocalText SoundNormal = new("소리 싱크: 원래대로", "Sound timing: normal");
    public static readonly LocalText SoundShift = new("소리 {0:+0.00;-0.00}초", "Sound {0:+0.00;-0.00} s");
    public static readonly LocalText SoundSyncRemembered = new("기억된 소리 싱크: {0:+0.00;-0.00}초", "Remembered sound timing: {0:+0.00;-0.00} s");
    public static readonly LocalText SoundSyncOpen = new("소리 싱크 맞추기", "Adjust sound sync");
    public static readonly LocalText SoundSyncOpenTip = new("작은 조절 창을 열어 마우스·숫자 입력·2번 눌러 맞추기로 소리 싱크를 맞추고, 화질 손실 없이 새 파일로 저장해요.", "Opens a compact panel to adjust sound sync by clicks, typing, or 2-tap timing, and save a lossless copy.");
    public static readonly LocalText SoundSyncBar = new("싱크", "Sync");
    public static readonly LocalText SoundSyncBarTip = new("소리 싱크 맞추기 열기", "Open sound sync controls");
    public static readonly LocalText SoundSyncZero = new("원래 싱크 (0.00초)", "Original timing (0.00 s)");
    public static readonly LocalText SoundSyncLater = new("소리가 {0:0.00}초 늦게 나와요 (+{0:0.00}초)", "Sound plays {0:0.00} s later (+{0:0.00} s)");
    public static readonly LocalText SoundSyncEarlier = new("소리가 {0:0.00}초 빨리 나와요 (-{0:0.00}초)", "Sound plays {0:0.00} s earlier (-{0:0.00} s)");
    public static readonly LocalText SoundSyncUnit = new("초", "s");
    public static readonly LocalText SoundSyncReset = new("0으로", "Reset");
    public static readonly LocalText SoundSyncInputName = new("소리 싱크 (초)", "Sound sync (seconds)");
    public static readonly LocalText SoundSyncInputTip = new("숫자를 입력하고 Enter로 적용해요. 마우스 휠로 0.05초씩 미세하게 바꿀 수 있어요.", "Type a number and press Enter. Scroll the mouse wheel for ±0.05 s steps.");
    public static readonly LocalText SoundSyncTapStart = new("2번 눌러 맞추기", "2-tap sync");
    public static readonly LocalText SoundSyncTapGuide = new("입 모양·박수처럼 장면과 소리가 딱 맞는 순간에 먼저 나오는 쪽부터 누르세요.", "Pick a clear moment like speech or a clap, and press whichever comes first.");
    public static readonly LocalText SoundSyncTapSceneFirst = new("1. 입·박수 장면이 먼저 보일 때", "1. When scene appears first");
    public static readonly LocalText SoundSyncTapSoundFirst = new("1. 소리가 먼저 들릴 때", "1. When sound is heard first");
    public static readonly LocalText SoundSyncTapWaitSound = new("2. 그 소리가 들릴 때 누르기", "2. Press when that sound is heard");
    public static readonly LocalText SoundSyncTapWaitScene = new("2. 그 장면이 보일 때 누르기", "2. Press when that scene appears");
    public static readonly LocalText SoundSyncTapApplied = new("2번 눌러 싱크를 맞췄어요 ({0:+0.00;-0.00}초)", "Synced with 2 taps ({0:+0.00;-0.00} s)");
    public static readonly LocalText SoundSyncSave = new("싱크 고친 새 파일로 저장", "Save as synced new file");
    public static readonly LocalText SoundSyncSaveTip = new("화질 손실 없이(-c copy) 소리 싱크만 옮겨 새 파일로 저장해요. 원본 파일은 그대로예요.", "Copies video and audio without re-encoding (-c copy) with the new timing into a new file. The original is untouched.");
    public static readonly LocalText SoundSyncSaveHint = new("화질 손실 없이 새 파일로 저장해요 (원본 유지)", "Saves a new file with no quality loss (keeps original)");
    public static readonly LocalText SoundSyncSaving = new("싱크 새 파일 저장 중…", "Saving synced copy…");
    public static readonly LocalText SoundSyncChecking = new("영상 확인 중…", "Checking video…");
    public static readonly LocalText SoundSyncSavingPercent = new("싱크 새 파일 저장 중… ({0}%)", "Saving synced copy… ({0}%)");
    public static readonly LocalText SoundSyncFinishing = new("새 파일 마무리 중…", "Finalizing new file…");
    public static readonly LocalText SoundSyncJob = new("‘{0}’ 소리 싱크 새 파일 저장", "Saving synced copy of ‘{0}’");
    public static readonly LocalText SoundSyncDoing = new("소리 싱크 새 파일 만드는 중…", "Saving synced copy…");
    public static readonly LocalText SoundSyncMade = new("소리 싱크를 고친 새 파일로 저장했어요 · {0}", "Saved synced copy · {0}");
    public static readonly LocalText SoundSyncMadeElsewhere = new("그 폴더에 쓸 수 없어서 여기에 저장했어요 · {0}", "That folder can't be written to, so it was saved here · {0}");
    public static readonly LocalText SoundSyncFailed = new("소리 싱크 새 파일을 저장하지 못했어요", "Could not save the synced copy");
    public static readonly LocalText SubtitleSizeNote = new("자막 크기 {0}%", "Subtitle size {0}%");
    public static readonly LocalText ClearVoiceOn = new("목소리 또렷하게: {0}", "Clear voice: {0}");
    public static readonly LocalText ClearVoiceOff = new("목소리 또렷하게 끔", "Clear voice off");
    public static readonly LocalText ClearVoiceNoSound = new("이 영상에는 소리가 없어요", "This video has no sound");
    public static readonly LocalText OnTopOn = new("항상 위: 켬", "Always on top: on");
    public static readonly LocalText OnTopOff = new("항상 위: 끔", "Always on top: off");
    // {1}: the key the part's one key has now.
    public static readonly LocalText PartStarted = new("구간 시작 {0} · 끝낼 곳에서 {1} 한 번 더", "Part starts at {0} · {1} again where it ends");
    public static readonly LocalText PartStartedNoKey = new("구간 시작 {0}", "Part starts at {0}");
    public static readonly LocalText PartPointed = new("{0}부터 · 재생바에서 다른 끝을 오른쪽 클릭해 주세요", "From {0} · right-click the other end on the bar");
    public static readonly LocalText PartRepeats = new("{0}~{1} 반복", "{0}–{1} repeats");
    public static readonly LocalText PartRange = new("움짤 구간 {0} – {1} · {2:0.0}초", "GIF part {0} – {1} · {2:0.0} s");
    public static readonly LocalText PartCleared = new("구간 지웠어요", "Part cleared");
    // {0}: the key, in Korean with how it is read behind it ("' 로").
    public static readonly LocalText PartNone = new("구간이 없어요 · {0} 시작과 끝을 정해요", "No part is set · {0} marks its start and end");
    public static readonly LocalText PartNoneNoKey = new("구간이 없어요", "No part is set");
    public static readonly LocalText PartTooClose = new("시작과 너무 가까워요 · 조금 더 떨어진 곳에서 해 주세요", "Too close to the start · a little farther away, please");
    public static readonly LocalText PartStartSet = new("움짤 구간 시작 {0} · 끝낼 곳에서 [끝]", "GIF part starts at {0} · [End] where it ends");
    public static readonly LocalText PartEndSet = new("움짤 구간 끝 {0} · 시작할 곳에서 [시작]", "GIF part ends at {0} · [Start] where it starts");
    public static readonly LocalText PartRepeatOn = new("구간 반복 켬", "Part repeat on");
    public static readonly LocalText PartRepeatOff = new("구간 반복 끔 · 구간 표시는 그대로", "Part repeat off · the part stays marked");
    public static readonly LocalText Saved = new("저장했어요 · {0}", "Saved · {0}");
    public static readonly LocalText Saving = new("jpg 저장 중…", "Saving the JPG…");
    public static readonly LocalText CouldNotSave = new("이 장면을 저장하지 못했어요", "This scene could not be saved");
    public static readonly LocalText SavedElsewhere = new("그 폴더에 쓸 수 없어서 여기에 저장했어요 · {0}", "That folder can't be written to, so it was saved here · {0}");
    public static readonly LocalText AreaCleared = new("네모를 지웠어요 · 되돌리기 Ctrl+Z", "Box cleared · Undo Ctrl+Z");
    public static readonly LocalText AreaBack = new("네모를 되돌렸어요", "Box put back");
    public static readonly LocalText AreaHint = new("끌어서 그리기 · 안쪽을 끌면 옮기기 · 모서리나 변을 끌면 크기", "Drag to draw · drag inside to move · drag a corner or a side to resize");
    public static readonly LocalText GifJob = new("‘{0}’ 움짤 만들기", "Making a GIF of ‘{0}’");
    public static readonly LocalText MovingOpen = new("움짤 만들기", "Make a GIF");
    public static readonly LocalText MovingOpenTip = new("구간, 속도, 크기, 화질, 글자를 보면서 정해요", "Set the part, speed, size, quality and text while seeing it");
    public static readonly LocalText SavingGif = new("움짤 만드는 중…", "Making the GIF…");
    public static readonly LocalText SavingGifShare = new("움짤 만드는 중 · {0}%", "Making the GIF · {0}%");
    public static readonly LocalText SavingGifsShare = new("움짤 {0}개 만드는 중 · {1}%", "Making {0} GIFs · {1}%");
    public static readonly LocalText CouldNotSaveGif = new("움짤을 만들지 못했어요", "The GIF could not be made");
    public static readonly LocalText FirstFile = new("첫 파일이에요", "This is the first file");
    public static readonly LocalText LastFile = new("마지막 파일이에요", "This is the last file");
    public static readonly LocalText SubtitleFailed = new("자막 파일을 읽지 못했어요", "The subtitle file could not be read");
    // The line in the corner of a video that can be clicked (the old app's words, with this program's name).
    public static readonly LocalText MinimizeOffer = new("앨범창을 최소화해 두면 앨범 플레이어가 메모리를 덜 써요.", "Minimize the album window and Album Player uses less memory.");
    public static readonly LocalText MinimizeOfferAction = new("지금 최소화하기", "Minimize it now");

    // ----- file information (Tab) -----
    public static readonly LocalText InfoFile = new("파일", "File");
    public static readonly LocalText InfoPlace = new("위치", "Location");
    public static readonly LocalText InfoFormat = new("형식", "Format");
    public static readonly LocalText InfoVideo = new("영상", "Video");
    public static readonly LocalText InfoSound = new("소리", "Sound");
    public static readonly LocalText InfoPlay = new("재생", "Play");
    public static readonly LocalText InfoSize = new("크기", "Size");
    public static readonly LocalText InfoChannels = new("{0}채널", "{0} channels");
    public static readonly LocalText InfoHardwareOn = new("하드웨어 가속 켬", "Hardware acceleration on");
    public static readonly LocalText InfoHardwareOff = new("하드웨어 가속 끔", "Hardware acceleration off");
    public static readonly LocalText InfoDropped = new("놓친 장면 {0:N0}(이 영상을 연 뒤로)", "Dropped frames {0:N0} (since it was opened)");
    public static readonly LocalText InfoDefaultSpeaker = new("Windows 기본 스피커", "Windows default speaker");
    // why the video stuttered, said only here and in the controls window, and never for sure.
    public static readonly LocalText InfoDrawing = new("그리기", "Drawing");
    public static readonly LocalText InfoFourK = new("4K 렉 줄이기", "4K lag");
    public static readonly LocalText InfoCopy = new("재생용 사본({0})으로 트는 중", "Playing from a copy ({0})");
    public static readonly LocalText InfoFps = new("1초에 {0}장까지 보여 주는 중", "Showing up to {0} scenes a second");
    public static readonly LocalText InfoHiddenRest = new("창이 내려가 있어서 1초에 1장만 그리는 중", "Minimized: drawn once a second");
    public static readonly LocalText InfoDrawingLighter = new("원래 크기의 {0}%로 가볍게 그리는 중", "Drawn lighter, at {0}% of its size");
    public static readonly LocalText InfoStutter = new("버벅임", "Stutter");
    public static readonly LocalText RowStutter = new("버벅인 까닭", "Why it stuttered");
    public static readonly LocalText StutterAt = new("{0}에서 {1}초", "{1} s at {0}");
    public static readonly LocalText StutterAtOnly = new("{0}에서", "At {0}");
    public static readonly LocalText StutterTimes = new("이 영상에서 {0}번", "{0} times in this video");
    public static readonly LocalText StutterRead = new("하드에서 읽는 게 늦은 것 같아요. 하드가 잠들었다 깨어났거나, 다른 프로그램이 같은 하드를 많이 쓰고 있었을 수 있어요.",
        "The drive seems to have been slow to read. It may have been waking up, or other programs may have been using the same drive a lot.");
    public static readonly LocalText StutterDecode = new("영상을 푸는 게 늦은 것 같아요. 영상이 무겁거나, 다른 프로그램이 컴퓨터를 많이 쓰고 있었을 수 있어요.",
        "Decoding the video seems to have been slow. The video may be heavy, or other programs may have been using the computer a lot.");
    public static readonly LocalText StutterDecodeSoft = new("영상을 푸는 게 늦은 것 같아요. 이 영상은 그래픽 카드가 풀지 못해서 CPU가 풀고 있어요.",
        "Decoding the video seems to have been slow. The graphics card can't decode this video, so the CPU does it.");
    public static readonly LocalText StutterDraw = new("그래픽 카드가 그리는 게 늦은 것 같아요.", "The graphics card seems to have been slow to draw.");
    public static readonly LocalText StutterDrawWith = new("그래픽 카드가 그리는 게 늦은 것 같아요({0}).", "The graphics card seems to have been slow to draw ({0}).");
    public static readonly LocalText StutterDrawEase = new("설정의 ‘영상이 버벅이면 화질을 잠시 낮춰 부드럽게 재생할까요?’를 켜면 나아질 수 있어요.",
        "Turning on ‘Lower the quality for a while when a video stutters?’ in the settings may help.");
    public static readonly LocalText InfoStutterHelp = new("해 볼 것", "To try");
    public static readonly LocalText HelpVideoFirst = new("설정의 ‘다른 프로그램이 바쁠 때 영상 재생을 우선할까요?’를 켜면 나아질 수 있어요.",
        "Turning on ‘Put the video first when other programs are busy?’ in the settings may help.");
    public static readonly LocalText HelpOtherWork = new("같은 하드에서 복사나 다운로드 같은 다른 일이 끝난 뒤에 보면 나아질 수 있어요.",
        "Watching it once other work on the same drive, such as copying or downloading, is done may help.");
    public static readonly LocalText HelpClose = new("다른 프로그램을 닫고 보면 나아질 수 있어요.", "Closing other programs while you watch may help.");
    public static readonly LocalText HelpLight = new("설정의 ‘4K 영상의 렉을 줄일까요?’를 켜면 나아질 수 있어요.",
        "Turning on ‘Reduce lag for 4K videos?’ in the settings may help.");
    public static readonly LocalText HelpFps = new("설정의 ‘4K 영상이 버벅이면 1초에 보여 주는 장 수를 줄일까요?’를 ‘알아서’로 하면 나아질 수 있어요.",
        "Setting ‘Show fewer scenes a second when a 4K video stutters?’ to Automatically in the settings may help.");
    public static readonly LocalText HelpFpsLeast = new("설정의 ‘4K 영상이 버벅이면 1초에 보여 주는 장 수를 줄일까요?’에서 가장 적은 장 수를 더 작게 하면 나아질 수 있어요.",
        "A smaller fewest number under ‘Show fewer scenes a second when a 4K video stutters?’ in the settings may help.");
    public static readonly LocalText HelpCopy = new("설정의 ‘4K 영상이 버벅이면 재생용 사본을 만들까요?’를 ‘알아서’로 하면 다음에 틀 때 나아질 수 있어요.",
        "Setting ‘Make a copy to play from when a 4K video stutters?’ to Automatically in the settings may help the next time.");
    public static readonly LocalText HelpFloor = new("설정의 ‘화질을 낮출 때 원래 해상도의 몇 %까지 낮출까요?’를 더 작게 하면 나아질 수 있어요.",
        "Setting ‘How far may the quality go down?’ lower in the settings may help.");
    public static readonly LocalText HelpMeasure = new("설정 › 뷰어창의 ‘내 컴퓨터에서 재 보기’에서 [재 보기]를 한 번 눌러 두면, 이 컴퓨터에 무거운 영상은 처음부터 가볍게 그려요.",
        "Press [Measure] once under ‘Measure on my computer’ in Settings › Viewer, and a video too heavy for this computer is drawn lighter from the start.");
    public static readonly LocalText HelpLook = new("보정 없이 보면 나아질 수 있어요.", "Watching it without the adjustments may help.");
    public static readonly LocalText HelpTurn = new("돌리지 않고 보면 나아질 수 있어요.", "Watching it without turning it may help.");
    public static readonly LocalText HelpWindow = new("창을 더 작게 해서 보면 나아질 수 있어요.", "A smaller window may help.");
    public static readonly LocalText StutterEither = new("영상을 풀거나 그리는 게 늦은 것 같아요.", "Decoding or drawing the video seems to have been slow.");
    public static readonly LocalText HeavyLook = new("보정", "adjusted");
    public static readonly LocalText HeavyTurn = new("돌리기", "turned");
    public static readonly LocalText HeavyVideo = new("4K 영상", "a 4K video");
    public static readonly LocalText HeavyScreen = new("큰 화면", "a big screen");

    // ----- [Reduce lag]: the small window that comes up when a lag was judged, the controls window's button, and its window -----
    public static readonly LocalText LagFixButton = new("렉 줄이기", "Reduce lag");
    public static readonly LocalText LagFixShort = new("렉", "Lag");
    public static readonly LocalText LagFixTip = new("영상이 버벅이는 원인을 보고 한 번에 설정을 줄여요", "See why the video stutters and apply lag-reducing settings in one click");
    public static readonly LocalText LagFixTitle = new("버벅임이 감지됐어요", "Stutter detected");
    public static readonly LocalText LagFixNoneYet = new(
        "이 영상에서는 아직 버벅임이 없었어요. 버벅인다고 느끼시면 아래 버튼으로 렉을 줄이는 설정을 한 번에 켤 수 있어요.",
        "This video hasn't stuttered so far. If it feels choppy, the button below turns on the lag-reducing settings at once.");
    /// <summary>The line of the small window in the corner, beside [Reduce lag] and X.</summary>
    public static readonly LocalText LagHintWords = new("영상이 버벅였어요", "The video stuttered");
    public static readonly LocalText LagHintCloseTip = new("닫기 · 이 영상에서는 다시 뜨지 않아요", "Close · it won't come up again for this video");
    public static readonly LocalText LagFixDroppedOnly = new("재생 중 장면 {0:N0}개를 놓쳤어요.", "{0:N0} frames were dropped during playback.");
    public static readonly LocalText LagFixApply = new("렉 줄이는 설정 자동 적용", "Auto-apply lag-reducing settings");
    public static readonly LocalText LagFixUndo = new("원래대로 되돌리기", "Undo changes");
    public static readonly LocalText LagFixApplied = new("적용했어요: {0}", "Applied: {0}");
    public static readonly LocalText LagFixUndone = new("방금 바꾼 설정을 원래대로 되돌렸어요.", "Restored the settings to how they were.");
    public static readonly LocalText LagFixAlreadyAll = new(
        "이미 렉 줄이기 설정이 다 켜져 있어요. 더 가볍게 보려면 아래에서 직접 조절하거나 모니터 크기 사본을 써 보세요.",
        "All recommended lag-reducing settings are already on. To make playback even lighter, adjust settings below or use a monitor-sized playback copy.");
    public static readonly LocalText LagFixOpenOptions = new("직접 설정 보러 가기", "Open lag settings");
    public static readonly LocalText LagFixOpenAi = new("AI로 원인 자세히 보기", "Inspect cause with AI");
    public static readonly LocalText LagFixHideHint = new("버벅일 때 작은 창 띄우지 않기", "Don't show the small window when it stutters");
    public static readonly LocalText LagFixTabHint = new("영상을 오른쪽 클릭해 [렉 줄이기]를 누르면 한 번에 설정을 바꿀 수 있어요.", "Right-click the video and press [Reduce lag] to change the settings in one go.");
    public static readonly LocalText LagFixControlsBtn = new("렉 줄이기 설정 열기", "Open lag settings");
    public static readonly LocalText LagChangeLightDrawing = new("4K 렉 줄이기 켜기", "Turn on 4K lag reduction");
    public static readonly LocalText LagChangeDrawSize = new("4K 그릴 크기 ‘알아서’", "4K draw size ‘Automatically’");
    public static readonly LocalText LagChangeDrawScaler = new("4K 줄이는 방식 ‘가볍게’", "4K scaling ‘Lightly’");
    public static readonly LocalText LagChangePlayFps = new("4K 초당 장 수 ‘알아서’", "4K frame rate ‘Automatically’");
    public static readonly LocalText LagChangeRestOthers = new("4K 재생 중 다른 일 쉬기", "Rest other work during 4K");
    public static readonly LocalText LagChangeEaseBusy = new("버벅일 때 화질 잠시 낮추기 켜기", "Turn on lower quality on stutter");
    public static readonly LocalText LagChangeVideoFirst = new("영상 재생 우선 켜기", "Turn on video playback priority");

    // ----- [내 컴퓨터에서 재 보기] (said in the settings, why it could not measure) -----
    public static readonly LocalText MeasureAlready = new("이미 재고 있어요.", "It is already measuring.");
    public static readonly LocalText MeasureNotOpen = new("영상이 열리지 않아서 재지 못했어요.", "The video did not open, so nothing was measured.");
    public static readonly LocalText MeasureNotVideo = new("영상을 열어야 잴 수 있어요. 사진이나 썸네일 만들기에서는 재지 않아요.", "It measures with a video. Photos and thumbnail making are left out.");
    public static readonly LocalText MeasureTooShort = new("영상이 너무 짧아요. 8초보다 긴 영상으로 재 주세요.", "The video is too short. Use one longer than 8 seconds.");
    public static readonly LocalText MeasureOtherFile = new("재는 동안 다른 파일로 넘어가서 그만뒀어요.", "Another file came on while measuring, so it stopped.");
    public static readonly LocalText MeasurePaused = new("재는 동안 영상이 멈춰서 그만뒀어요.", "The video was paused while measuring, so it stopped.");
    public static readonly LocalText MeasureClosed = new("재는 동안 뷰어창이 닫혀서 그만뒀어요.", "The viewer was closed while measuring, so it stopped.");
    public static readonly LocalText MeasureNoTimes = new("이 컴퓨터에서는 그래픽 카드가 그리는 시간을 알 수 없어서 재지 못했어요.", "This computer does not tell how long the graphics card takes to draw, so nothing was measured.");

    // ----- the controls window (right-click) -----
    public static readonly LocalText Controls = new("조작", "Controls");
    public static readonly LocalText RowPlay = new("재생", "Play");
    public static readonly LocalText Play = new("재생", "Play");
    public static readonly LocalText Pause = new("일시정지", "Pause");
    public static readonly LocalText SaveJpg = new("jpg 새로 저장", "Save as new JPG");
    public static readonly LocalText RowScene = new("장면 이동", "Move by scene");
    public static readonly LocalText PreviousScene = new("이전 장면", "Previous scene");
    public static readonly LocalText NextScene = new("다음 장면", "Next scene");
    public static readonly LocalText RowPart = new("움짤 구간", "GIF part");
    public static readonly LocalText Start = new("시작", "Start");
    public static readonly LocalText End = new("끝", "End");
    public static readonly LocalText ClearPart = new("구간 지우기", "Clear the part");
    public static readonly LocalText RepeatPart = new("구간 반복", "Repeat the part");
    public static readonly LocalText SaveGif = new("움짤 새로 저장", "Save as new GIF");
    public static readonly LocalText PartKeyTip = new("구간을 키 하나로: 여기서 시작, 다음은 끝(바로 반복), 그다음은 지우기.", "One key for the part: start here, then the end (it repeats), then clear.");
    public static readonly LocalText RowArea = new("자를 곳", "Where to cut");
    // Plain text labels for crop controls.
    public static readonly LocalText AreaNumbers = new("비율·숫자", "Shape and numbers");
    public static readonly LocalText AreaStart = new("네모 그리기", "Draw a box");
    public static readonly LocalText AreaEdit = new("네모 고치기", "Edit the box");
    public static readonly LocalText AreaStop = new("다 그렸어요", "Done drawing");
    public static readonly LocalText AreaLarge = new("네모만 크게", "Only the box, large");
    public static readonly LocalText AreaSmall = new("원래 보기", "Back to the usual view");
    public static readonly LocalText ClearArea = new("네모 지우기", "Clear the box");
    public static readonly LocalText RowSkip = new("건너뛰기", "Skip");
    public static readonly LocalText RowSpeed = new("재생 속도", "Playback speed");
    public static readonly LocalText Reset = new("원래대로", "Reset");
    public static readonly LocalText NoTip = new("", "");
    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText Slower = new("느리게", "Slower");
    public static readonly LocalText Faster = new("빠르게", "Faster");
    public static readonly LocalText Twice = new("2배속", "2×");
    public static readonly LocalText RowBrightness = new("밝기", "Brightness");
    public static readonly LocalText AllNormal = new("모두 원래대로", "All normal");
    public static readonly LocalText Darker = new("어둡게", "Darker");
    public static readonly LocalText Brighter = new("밝게", "Brighter");
    public static readonly LocalText RowAdjust = new("보정", "Adjust");
    public static readonly LocalText AdjustOpen = new("보정 패널 열기", "Open the adjust panel");
    public static readonly LocalText AdjustOpenTip = new(
        "영상 오른쪽 위에 작은 패널을 열어요. 보는 동안 밝기·대비·채도·색 온도·선명하게를 바꿔요. 파일은 그대로예요. 줄마다 그 일을 하는 키가 이름 옆에 적혀 있어요.",
        "Opens a small panel at the top right of the video: brightness, contrast, saturation, color temperature and sharpness while watching. The file stays as it is. Each line has its keys written beside its name.");
    public static readonly LocalText Auto = new("자동", "Auto");
    public static readonly LocalText AutoAdjust = new("자동 보정", "Auto adjust");
    public static readonly LocalText AutoUndo = new("자동 보정 되돌리기", "Undo auto adjust");
    public static readonly LocalText AutoTip = new("지금 장면을 기준으로 영상 전체를 자동 보정해요. 한 번 더 누르면 되돌려요.", "Auto adjust from the scene on screen, for the whole video. Press again to go back.");
    // (the adjustments on screen kept, to paste on thumbnails.)
    public static readonly LocalText CopyLookTip = new(
        "지금 화면의 보정을 기억해 둬요. 썸네일을 오른쪽 클릭하고 [보정 붙이기]를 누르면 그 썸네일에 똑같이 들어가요.",
        "Remembers the adjustments on screen. Right-click a thumbnail and choose [Paste adjustments] to put them on it.");
    public static readonly LocalText Lower = new("낮게", "Lower");
    public static readonly LocalText Higher = new("높게", "Higher");
    public static readonly LocalText Paler = new("연하게", "Paler");
    public static readonly LocalText Deeper = new("진하게", "Deeper");
    public static readonly LocalText Cooler = new("차갑게", "Cooler");
    public static readonly LocalText Warmer = new("따뜻하게", "Warmer");
    public static readonly LocalText RowRotation = new("회전", "Rotation");
    public static readonly LocalText TurnLeft = new("왼쪽으로", "To the left");
    public static readonly LocalText TurnRight = new("오른쪽으로", "To the right");
    public static readonly LocalText TurnLeft90 = new("왼쪽 90도", "90° left");
    public static readonly LocalText TurnRight90 = new("오른쪽 90도", "90° right");
    public static readonly LocalText RowZoom = new("확대 (휠)", "Zoom (wheel)");
    public static readonly LocalText Smaller = new("작게", "Smaller");
    public static readonly LocalText Bigger = new("크게", "Bigger");
    public static readonly LocalText RowMove = new("화면 옮기기", "Move the picture");
    public static readonly LocalText PanLeft = new("왼쪽", "Left");
    public static readonly LocalText PanRight = new("오른쪽", "Right");
    public static readonly LocalText PanUp = new("위", "Up");
    public static readonly LocalText PanDown = new("아래", "Down");
    public static readonly LocalText Middle = new("가운데로", "To the middle");
    public static readonly LocalText RowSound = new("소리", "Sound");
    // What a switch says is how things are now, not what pressing it does. What pressing it does is in its tip.
    public static readonly LocalText IsOn = new("켜짐 ✓", "On ✓");
    public static readonly LocalText IsOff = new("꺼짐", "Off");
    public static readonly LocalText PressForOff = new("누르면 꺼져요", "Click to turn it off");
    public static readonly LocalText PressForOn = new("누르면 켜져요", "Click to turn it on");
    public static readonly LocalText Quieter = new("작게", "Quieter");
    public static readonly LocalText Louder = new("크게", "Louder");
    public static readonly LocalText RowClearVoice = new("목소리 또렷하게", "Clear voice");
    public static readonly LocalText Strength = new("세기", "Strength");
    public static readonly LocalText StrengthTip = new(
        "1~100이에요. 25쯤이 약하게, 50이 보통, 100이 강하게예요. 세게 할수록 작은 목소리가 커지지만 조용한 장면의 잡음도 커져요. 줄을 한 번 누르고 ←/→를 꾹 누르거나 휠을 굴려요.",
        "1 to 100. About 25 is gentle, 50 normal, 100 strong. Stronger raises quiet voices more, and noise in quiet scenes too. Click the line once and hold ← or →, or roll the wheel over it.");
    public static readonly LocalText RowSubtitles = new("자막", "Subtitles");
    public static readonly LocalText OpenSubtitleExplorer = new("자막 탐색기 열기", "Open the subtitle explorer");
    public static readonly LocalText RowSubtitleSize = new("자막 크기", "Subtitle size");
    public static readonly LocalText RowSubtitleTiming = new("자막 싱크", "Subtitle timing");
    public static readonly LocalText Earlier = new("빠르게", "Earlier");
    public static readonly LocalText Later = new("느리게", "Later");
    public static readonly LocalText RowSoundTiming = new("소리 싱크", "Sound timing");
    public static readonly LocalText RowFile = new("파일", "File");
    public static readonly LocalText Previous = new("이전", "Previous");
    public static readonly LocalText Next = new("다음", "Next");
    public static readonly LocalText Info = new("정보", "Info");
    public static readonly LocalText FileLocation = new("위치", "Location");
    public static readonly LocalText FileLocationTip = new("파일 위치 열기", "Open file location");
    public static readonly LocalText FolderDown = new("앨범창 ▁", "Album window ▁");
    public static readonly LocalText FolderDownTip = new("앨범창을 최소화해요. 내려가 있는 동안 메모리를 돌려줘요.", "Minimizes the album window. It gives its memory back while it is down.");
    public static readonly LocalText OnTop = new("항상 위", "On top");
    public static readonly LocalText OnTopNow = new("항상 위 ✓", "On top ✓");
    public static readonly LocalText Recycle = new("원본을 휴지통으로 보내기", "Move the original to the Recycle Bin");
    public static readonly LocalText FullScreen = new("전체 화면", "Full screen");

    // ----- the adjust panel -----
    public static readonly LocalText AdjustTitle = new("보정", "Adjust");
    public static readonly LocalText BackToMenu = new("← 조작 창", "← Controls");
    // Prefixed button label so the current brightness style is self-explanatory.
    public static readonly LocalText StyleButton = new("밝기 종류 : {0}", "Brightness type : {0}");
    // Beside a style in the list of types (180, 200 &).
    public static readonly LocalText StyleListLag = new("렉이 걸리는 경우 이것 때문일 수 있음", "If it lags, this may be why");
    // The list of types in the bar's row: what it is, the shorter name for a narrow window, and the line said when the
    // brightness is 0 (then no type changes what shows), with the keys that change it.
    public static readonly LocalText StyleBarLabel = new("밝기 종류:", "Brightness type:");
    // Short names for the two brightness types that start with "어두운 곳" so narrow toolbars distinguish them clearly.
    public static readonly LocalText StyleDarkShort = new("어둠 보기", "Dark");
    public static readonly LocalText StyleEvenShort = new("어둠 그대로", "Keep shadows");
    public static readonly LocalText StyleBarHint = new("{0} 밝기를 바꾸면 차이가 보여요", "Change the brightness with {0} to see the difference");
    public static readonly LocalText StyleBarHintNoKey = new("밝기를 바꾸면 차이가 보여요", "Change the brightness to see the difference");

    // ----- the box -----
    public static readonly LocalText FromLeft = new("왼쪽에서", "From left");
    public static readonly LocalText FromTop = new("위에서", "From top");
    public static readonly LocalText BoxWidth = new("너비", "Width");
    public static readonly LocalText BoxHeight = new("높이", "Height");
    public static readonly LocalText OneCell = new("한 칸 {0}", "One cell {0}");
    public static readonly LocalText TwoCells = new("두 칸 {0}", "Two cells {0}");
    public static readonly LocalText ThreeCells = new("세 칸 {0}", "Three cells {0}");

    // ----- the subtitle explorer -----
    public static readonly LocalText SubtitleExplorer = new("자막 탐색기", "Subtitle explorer");
    public static readonly LocalText SubtitleSearch = new("자막에서 찾기", "Find in subtitles");
    public static readonly LocalText SubtitleLines = new("{0}줄", "{0} lines");
    public static readonly LocalText SubtitleShow = new("자막 보이기", "Show subtitles");

    public static readonly LocalText SyncToLine = new("고른 줄에 싱크 맞추기", "Sync to the selected line");
    public static readonly LocalText SyncTip = new("고른 줄이 지금 멈춘 장면에서 시작하도록 자막 전체를 옮겨요.", "Moves the whole subtitle so the selected line starts at the scene where you paused.");
    public static readonly LocalText SubtitleNow = new("현재 위치", "Current position");
    public static readonly LocalText SubtitleNowTip = new("영상에서 지금 재생 중인 위치의 자막 줄로 바로 이동해요.", "Jump straight to the subtitle line at the video's current playback position.");
    public static readonly LocalText SubtitleFontSmaller = new("가−", "A−");
    public static readonly LocalText SubtitleFontLarger = new("가+", "A+");
    public static readonly LocalText SubtitleFontSmallerTip = new("자막 탐색기 글자를 작게 해요. 목록 위에서 Ctrl + 휠로도 바꿀 수 있어요.", "Make subtitle explorer text smaller. You can also use Ctrl + mouse wheel over the list.");
    public static readonly LocalText SubtitleFontLargerTip = new("자막 탐색기 글자를 크게 해요. 목록 위에서 Ctrl + 휠로도 바꿀 수 있어요.", "Make subtitle explorer text larger. You can also use Ctrl + mouse wheel over the list.");
    public static readonly LocalText SubtitleFontSizeTip = new("자막 탐색기 글자 크기(10~36px)를 숫자로 입력하고 Enter를 눌러요. 목록 위에서 Ctrl + 휠로도 바꿀 수 있어요.", "Type a font size (10–36 px) and press Enter. You can also use Ctrl + mouse wheel over the list.");
    public static readonly LocalText MoveAll = new("자막 전체 옮기기", "Move the whole subtitle");
    public static readonly LocalText MoveAfter = new("이 줄부터 옮기기", "Move only this line and after");
    public static readonly LocalText Save = new("저장", "Save");
    public static readonly LocalText SaveTip = new("고친 것을 자막 파일에 덮어써요. 맨 처음 파일은 앨범 플레이어가 따로 보관해 둬요.", "Writes your changes over the subtitle file. Album Player keeps the very first version aside.");
    public static readonly LocalText EditLine = new("줄 고치기", "Edit line");
    public static readonly LocalText OpenSubtitleFile = new("자막 파일 열기…", "Open subtitle file…");
    public static readonly LocalText HideSubtitles = new("자막 숨기기", "Hide subtitles");
    public static readonly LocalText ShowSubtitles = new("자막 보이기", "Show subtitles");
    public static readonly LocalText SubtitleNoMatch = new("찾는 말이 든 자막 줄이 없어요.", "No subtitle line contains what you searched for.");
    public static readonly LocalText SubtitleNoFile = new("이 영상과 이름이 같은 자막 파일이 없어요. 위의 [자막 파일 열기…]로 골라 주세요.", "There is no subtitle file with the same name as this video. Choose one with [Open subtitle file…] above.");
    // Guidance shown when the subtitle list is empty.
    public static readonly LocalText SubtitleOwn = new("이 영상의 자막은 영상 파일 안에 들어 있어요. 화면에는 그대로 나와요. 여기에는 따로 있는 자막 파일의 줄만 보여 줄 수 있어요. 자막 파일이 있으면 [자막 파일 열기…]를 눌러 주세요.",
        "This video's subtitles are inside the video file. They show on screen as they are. Only the lines of a separate subtitle file can be shown here. If you have a subtitle file, click [Open subtitle file…].");
    public static readonly LocalText NotSavedYet = new("아직 저장 안 함", "Not saved yet");
    public static readonly LocalText SubtitleMoved = new("{0:+0.000;-0.000}초 옮김", "Moved {0:+0.000;-0.000} s");
    public static readonly LocalText Apply = new("적용", "Apply");
    public static readonly LocalText Cancel = new("취소", "Cancel");
    public static readonly LocalText SubtitleSaved = new("자막을 저장했어요", "Subtitles saved");
    public static readonly LocalText SubtitleChangedOutside = new("자막 파일이 그사이 밖에서 바뀌었어요. 그래도 덮어쓸까요?", "The subtitle file was changed by something else meanwhile. Write over it anyway?");
    public static readonly LocalText Overwrite = new("덮어쓰기", "Write over it");
    public static readonly LocalText SubtitleEarly = new("{0:N0}줄이 영상 시작보다 앞으로 밀려서, 영상 맨 앞에 맞춰 저장돼요. 그래도 저장할까요?",
        "{0:N0} lines get pushed to before the video starts, so they will be saved at the very start of the video. Save anyway?");
    public static readonly LocalText SaveAnyway = new("그래도 저장", "Save anyway");
    public static readonly LocalText SubtitleBadCharacters = new("입력한 글자 가운데 이 자막 파일에 저장할 수 없는 글자가 있어요.", "Some of the characters you typed can't be saved in this subtitle file.");
    public static readonly LocalText SubtitleSaveFailed = new("자막을 저장하지 못했어요", "The subtitles could not be saved");
    public static readonly LocalText SubtitleUnsaved = new("고친 자막을 아직 저장하지 않았어요.", "There are subtitle changes that are not saved.");
    public static readonly LocalText SaveAndGo = new("저장하고 계속", "Save and go on");
    public static readonly LocalText DropAndGo = new("버리고 계속", "Drop them and go on");
    public static readonly LocalText KeepEditing = new("계속 고치기", "Keep editing");
    public static readonly LocalText Speaker = new("스피커", "Speaker");
    public static readonly LocalText SpeakerHere = new("이 모니터에서는", "On this monitor");
    public static readonly LocalText SpeakerTip = new("이 창이 있는 모니터에서 소리를 낼 스피커예요. 모니터마다 따로 기억해요.", "The speaker used while the window is on this monitor. Each monitor remembers its own.");
    public static readonly LocalText Language = new("언어", "Language");

    /// <summary>What the button that changes it says (its key is written behind it, pale, by the button).</summary>
    public static string StyleButtonWords(LightStyle style) => StyleButton.Format(StyleName(style).Now);
    public static LocalText StyleName(LightStyle style) => style switch {
        LightStyle.Dark => StyleDark, LightStyle.Sheet => StyleSheet, LightStyle.Clean => StyleClean, LightStyle.Even => StyleEven, _ => StyleSoft,
    };
}
