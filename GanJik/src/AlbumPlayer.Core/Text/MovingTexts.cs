namespace AlbumPlayer.Core;

/// <summary>The words of making a moving picture: the old app's, with what is called differently here changed (a GIF
/// cover is a GIF, the cover's scene is the scene that was on when it was opened).</summary>
public static class MovingTexts {
    public static readonly LocalText Title = new("움짤 만들기", "Make a GIF");
    public static readonly LocalText Loading = new("영상을 읽는 중…", "Reading the video…");
    public static readonly LocalText CouldNotRead = new("이 파일에서는 움짤을 만들 수 없어요", "A GIF can't be made from this file");
    public static readonly LocalText Reset = new("원래대로", "Reset");
    public static readonly LocalText UndoReset = new("되돌리기", "Undo reset");
    public static readonly LocalText UndoResetTip = new("원래대로 누르기 바로 전 설정으로 돌아가요.", "Brings back the settings from just before Reset.");
    public static readonly LocalText Cancel = new("취소", "Cancel");
    public static readonly LocalText Make = new("만들기", "Make");
    public static readonly LocalText MakeTip = new("새 파일로 저장해요. 저장은 뒤에서 하고 움짤 만들기는 바로 닫혀요. 어디에 저장할지는 설정 및 설명의 [새로 만든 파일 저장하기]에서 바꿀 수 있어요. 원본은 그대로예요.",
        "Saves it as a new file, in the background, and this closes at once. Where it goes can be changed in Settings & Guide → Saving new files. The original stays as it is.");
    public static readonly LocalText Preview = new("미리보기", "Preview");

    // The strip
    public static readonly LocalText Drag = new("끌기", "Drag");
    public static readonly LocalText DragWords = new("손잡이로 시작과 끝을 정해요", "Set the start and the end with the handles");
    public static readonly LocalText Wheel = new("휠", "Wheel");
    public static readonly LocalText WheelWords = new("앞뒤 장면을 넘겨 봐요", "See earlier and later scenes");
    public static readonly LocalText DoubleClick = new("더블클릭", "Double-click");
    public static readonly LocalText DoubleClickWords = new("구간 바깥이면 그곳까지 늘어나고, 안쪽이면 보던 장면보다 앞일 때 시작이, 뒤일 때 끝이 그곳으로 와요",
        "Outside the part it grows to there; inside, the end on that side of your scene comes there");
    public static readonly LocalText StripGrip = new("위아래로 끌면 장면 띠와 미리보기 크기가 바뀌어요. 두 번 누르면 원래 크기로 돌아가요.",
        "Drag up or down to change the size of the scene strip and the preview. Double-click for the usual size.");
    public static readonly LocalText StripSize = new("장면 띠 크기", "Scene strip size");
    public static readonly LocalText Strip = new("장면 띠", "Scene strip");
    public static readonly LocalText MomentHere = new("처음에 보던 장면이 여기 있어요.", "The scene you were on is here.");
    public static readonly LocalText BackToMoment = new("보던 장면으로", "Back to your scene");
    public static readonly LocalText BackToMomentTip = new("장면 띠를 처음에 보던 장면이 있는 곳으로 되돌려요. 그림 위쪽의 작은 카드 표시가 그 장면이에요.",
        "Brings the strip back to the scene you were on. The small card over the pictures marks that scene.");
    public static readonly LocalText FromPart = new("영상을 보면서 정해 둔 구간으로 시작해요.", "It starts from the part you marked while watching.");
    public static readonly LocalText WholeClip = new("영상 전체({0:0.0}초)가 띠에 다 보여요.", "The whole video ({0:0.0} s) shows on the strip.");

    // Start and end
    public static readonly LocalText Start = new("시작", "Start");
    public static readonly LocalText End = new("끝", "End");
    public static readonly LocalText StartEarlier = new("시작을 한 장면 앞으로", "Start one scene earlier");
    public static readonly LocalText StartLater = new("시작을 한 장면 뒤로", "Start one scene later");
    public static readonly LocalText EndEarlier = new("끝을 한 장면 앞으로", "End one scene earlier");
    public static readonly LocalText EndLater = new("끝을 한 장면 뒤로", "End one scene later");
    public static readonly LocalText TypeTime = new("두 번 누르면 시간을 적을 수 있어요", "Double-click to type the time");
    public static readonly LocalText Play = new("재생", "Play");
    public static readonly LocalText Pause = new("멈춤", "Pause");
    public static readonly LocalText PlayTip = new("미리보기 멈춤·재생 (Space)", "Pause or play the preview (Space)");
    public static readonly LocalText StartHere = new("여기부터", "Start here");
    public static readonly LocalText StartHereTip = new("미리보기에 보이는 장면에서 시작해요 ( [ )", "Starts at the scene the preview shows ( [ )");
    public static readonly LocalText EndHere = new("여기까지", "End here");
    public static readonly LocalText EndHereTip = new("미리보기에 보이는 장면에서 끝나요 ( ] )", "Ends at the scene the preview shows ( ] )");

    // Speed and how it plays
    public static readonly LocalText Speed = new("속도", "Speed");
    public static readonly LocalText SpeedTimes = new("{0}배", "{0}×");
    public static readonly LocalText Two = new("2배", "2×");
    public static readonly LocalText SpeedOriginal = new("원래 속도", "Original speed");
    public static readonly LocalText Slower = new("느리게", "Slower");
    public static readonly LocalText Faster = new("빠르게", "Faster");
    public static readonly LocalText TwoTip = new("2배 속도로 바꿔요. 다시 누르면 1배로 돌아와요", "2× speed. Press again for 1×");
    public static readonly LocalText How = new("재생 방식", "Play style");
    public static readonly LocalText Forward = new("반복", "Loop");
    public static readonly LocalText ThereAndBack = new("왕복", "Back and forth");
    public static readonly LocalText Backward = new("거꾸로", "Backward");
    public static readonly LocalText Blend = new("부드러운 반복", "Smooth loop");
    public static readonly LocalText BlendOn = new("끝과 처음 잇기", "Join end and start");
    public static readonly LocalText BlendTip = new("끝과 처음을 부드럽게 이어서 반복할 때 튀지 않아요.", "Fades the end into the start, so the loop has no jump.");
    public static readonly LocalText BlendSeconds = new("끝이 처음으로 섞이는 시간 (초)", "Seconds the end fades into the start");
    public static readonly LocalText BlendNote = new("재생 방식이 [반복]일 때만 이어요. 끝에서 멈춤을 쓰거나 MP4에 소리를 넣으면 잇지 않아요. 이으면 파일이 그만큼 짧아져요.", "Joined only when the play style is [Loop], and not with a pause at the end or with sound in an MP4. Joined, the file gets this much shorter.");
    public static readonly LocalText Second = new("초", "s");

    // The file
    public static readonly LocalText Rate = new("부드러움", "Smoothness");
    public static readonly LocalText RateUnit = new("장/초", "a second");
    public static readonly LocalText Width = new("가로 크기", "Width");
    public static readonly LocalText Height = new("세로 크기", "Height");
    public static readonly LocalText Presets = new("목록에서 골라요", "Pick a preset");
    public static readonly LocalText AsOriginal = new("원본대로", "As the original");
    public static readonly LocalText OriginalSize = new("원본 크기", "Original size");
    public static readonly LocalText RateSet = new("1초에 {0}장으로 맞췄어요.", "Set to {0} pictures a second.");
    public static readonly LocalText SideSet = new("{0}px로 맞췄어요.", "Set to {0} px.");
    public static readonly LocalText GifRate = new("GIF는 1초에 50장까지만 고르게 보여요. 60장은 WebP나 MP4로 만들어요.", "GIF shows at most 50 pictures a second evenly. Make 60 with WebP or MP4.");
    public static readonly LocalText Smaller = new("원본에서 자른 부분이 {0}px라서 {0}px로 만들어요.", "The cut is {0} px in the original, so it will be made at {0} px.");
    public static readonly LocalText OpenSettings = new("설정 열기", "Open settings");
    public static readonly LocalText Quality = new("화질", "Picture quality");
    public static readonly LocalText QualityHigh = new("높게", "High");
    public static readonly LocalText QualityNormal = new("보통", "Normal");
    public static readonly LocalText QualityLow = new("낮게", "Low");
    public static readonly LocalText QualityNumber = new("화질 숫자 (높을수록 선명)", "Picture quality as a number (higher is sharper)");
    public static readonly LocalText File = new("파일 종류", "File type");
    public static readonly LocalText FileGif = new("GIF · 어디서나 움직여요 · 용량이 커요", "GIF · moves everywhere · big size");
    public static readonly LocalText FileWebp = new("WebP · 색이 곱고 용량이 작아요 · 안 되는 곳도 있어요", "WebP · smooth colors, small size · doesn't work in some places");
    public static readonly LocalText FileMp4 = new("MP4 · 용량이 가장 작고 선명해요 · 동영상으로 올라가요", "MP4 · smallest size and sharp · goes up as a video");
    public static readonly LocalText Sound = new("소리 넣기", "Put the sound in");
    public static readonly LocalText SoundForward = new("소리는 재생 방식이 [반복]일 때만 들어가요.", "Sound goes in only when the play style is [Loop].");
    public static readonly LocalText SoundNote = new("썸네일에 마우스를 올려 움직일 때는 소리가 나지 않아요. 파일을 다른 곳에서 열거나 공유하면 소리가 나요.", "It is silent while its thumbnail moves under the mouse. The sound plays when you open or share the file somewhere else.");
    public static readonly LocalText Explain = new("도움말 (F1)", "What do these mean? (F1)");
    public static readonly LocalText Limit = new("목표 용량", "Size limit");
    public static readonly LocalText LimitOn = new("이 크기 안으로", "Fit under");
    public static readonly LocalText LimitBox = new("목표 용량 (MB). 비우면 설정에서 정한 용량을 써요.", "Size to stay under (MB). Left empty, the one in the settings is used.");
    public static readonly LocalText LimitFromOptions = new("설정에서 정한 용량이에요", "As set in the settings");
    public static readonly LocalText LimitOwn = new("여기에 따로 적은 용량이에요. 빈칸으로 두면 설정 값({0})으로 돌아가요.", "Set here. Leave it empty to go back to the one in the settings ({0}).");
    public static readonly LocalText NoLimit = new("제한 없음", "no limit");

    // The look
    public static readonly LocalText Flip = new("뒤집기", "Flip");
    public static readonly LocalText FlipX = new("좌우", "Left ↔ right");
    public static readonly LocalText FlipY = new("위아래", "Up ↕ down");
    public static readonly LocalText Crop = new("자르기", "Crop");
    public static readonly LocalText CropTip = new("장면 전체를 보여 주고, 썸네일 만들 때처럼 테두리를 옮기고 크기를 바꿀 수 있어요.", "Shows the scene whole and lets you move and resize the frame, like when you make a thumbnail.");
    public static readonly LocalText CropNote = new("테두리의 모서리와 변을 끌거나 휠을 굴려요.", "Drag the frame's corners and edges, or roll the wheel.");
    public static readonly LocalText CropHere = new("이대로 자르기", "Crop here");
    public static readonly LocalText NoCrop = new("자르지 않기", "No crop");
    public static readonly LocalText CellOne = new("칸의 {0}%", "{0}% of the cell");
    public static readonly LocalText CellMany = new("칸 {1}개 · {0}%", "{1} cells · {0}%");
    public static readonly LocalText Plays = new("재생 횟수", "Plays");
    public static readonly LocalText PlaysUnit = new("번", "times");
    public static readonly LocalText PlaysBox = new("재생 횟수 (0이면 계속)", "How many times it plays (0 = forever)");
    public static readonly LocalText Hold = new("끝에서 멈춤", "Pause at the end");
    public static readonly LocalText HoldBox = new("끝에서 멈추는 시간 (초)", "Seconds the last picture stays");
    public static readonly LocalText Text = new("글자", "Text");
    public static readonly LocalText TextBox = new("움짤에 넣을 글자", "Text on the picture");
    public static readonly LocalText TextTip = new("200자까지예요. Enter를 누르면 다음 줄이에요. 비워 두면 글자를 넣지 않아요.", "Up to 200 letters; Enter begins another line. Leave it empty for no text.");
    public static readonly LocalText TextPlace = new("정확한 자리", "Exact place");
    public static readonly LocalText TextXUnit = new("% 가로", "% across");
    public static readonly LocalText TextXBox = new("가로 위치: 글자 가운데가 오는 곳 (0 왼쪽, 100 오른쪽)", "Across: where the middle of the text is (0 = left, 100 = right)");
    public static readonly LocalText TextYUnit = new("% 세로", "% down");
    public static readonly LocalText TextYBox = new("세로 위치: 글자 가운데가 오는 곳 (0 위, 100 아래)", "Down: where the middle of the text is (0 = top, 100 = bottom)");
    public static readonly LocalText TextDrag = new("미리보기 위의 글자를 마우스로 끌어서 옮길 수도 있어요.", "You can also drag the text on the preview with the mouse.");
    public static readonly LocalText TextDragTip = new("글자를 끌어서 옮겨요", "Drag the text to move it");
    public static readonly LocalText TextSize = new("글자 크기", "Text size");
    public static readonly LocalText TextSizeBox = new("글자 크기 (그림 높이의 %)", "Text size (% of the picture's height)");
    public static readonly LocalText Style = new("글자 꾸미기", "Text style");
    public static readonly LocalText StyleTip = new("글꼴, 글자색, 테두리, 글자 뒤 띠를 바꿔요.", "The font, the color of the letters and their edge, and a band behind them.");
    public static readonly LocalText AddText = new("글자 넣기", "Add text");
    public static readonly LocalText AddTextTip = new("움짤 위에 넣을 글자와 위치, 크기, 글꼴, 색, 테두리, 띠를 정해요.", "Set the text on the GIF, its place, size, font, colors, edge and band.");
    public static readonly LocalText BackToVideo = new("동영상으로 돌아가기", "Back to video");
    public static readonly LocalText BackToVideoTip = new("결과 보기를 닫고 동영상 재생 화면으로 돌아가요.", "Close the result preview and go back to the video player.");
    public static readonly LocalText QueueWhenClosed = new("지금 설정에서는 작업 대기열에 쌓이고, 뷰어창에서 영상을 닫으면 차례로 만들어요.", "With your current setting, it joins the queue and is made in order once no video is open in the viewer.");
    public static readonly LocalText QueueAfterPlay = new("지금 설정에서는 작업 대기열에 쌓이고, 영상 재생이 끝나면 차례로 만들어요.", "With your current setting, it joins the queue and is made in order once video playback stops.");
    public static readonly LocalText QueueOnPress = new("지금 설정에서는 작업 대기열에 쌓아 두고, 대기열에서 [모두 시작]을 누를 때 만들어요.", "With your current setting, it stays in the queue until you click [Start all] in the queue.");
    public static readonly LocalText QueueSlowly = new("지금 설정에서는 작업 대기열에 쌓이고, 영상을 보는 동안에도 천천히 차례로 만들어요.", "With your current setting, it joins the queue and is made slowly in order even while a video plays.");
    public static readonly LocalText QueueStartedWhenClosed = new("작업 대기열에 넣었어요 · 뷰어창에서 영상을 닫으면 차례로 만들어요.", "Added to the queue · it will be made in order once no video is open in the viewer.");
    public static readonly LocalText QueueStartedAfterPlay = new("작업 대기열에 넣었어요 · 영상 재생이 끝나면 차례로 만들어요.", "Added to the queue · it will be made in order once video playback stops.");
    public static readonly LocalText QueueStartedOnPress = new("작업 대기열에 쌓아 뒀어요 · 대기열에서 [모두 시작]을 누르면 만들어요.", "Kept in the queue · click [Start all] in the queue to make it.");
    public static readonly LocalText QueueStartedSlowly = new("작업 대기열에 넣었어요 · 영상을 보는 동안에도 천천히 차례로 만들어요.", "Added to the queue · it will be made slowly in order even while a video plays.");
    public static readonly LocalText OpenQueue = new("대기열 보기", "Open queue");
    public static readonly LocalText ChangeQueueSetting = new("설정 바꾸기", "Change setting");
    public static readonly LocalText Quick = new("빠른 스타일", "Quick look");
    public static readonly LocalText QuickWhite = new("흰 글자·검은 테두리", "White, black edge");
    public static readonly LocalText QuickYellow = new("노란 글자·검은 테두리", "Yellow, black edge");
    public static readonly LocalText QuickBand = new("검은 띠 위 흰 글자", "White on a dark band");
    public static readonly LocalText Font = new("글꼴", "Font");
    public static readonly LocalText FontLoad = new("내 컴퓨터 글꼴은 목록을 열면 불러와요", "Fonts on this computer: open the list to load them");
    public static readonly LocalText FontNotKorean = new("{0} (한글 없음)", "{0} (no Korean letters)");
    public static readonly LocalText FontNoKorean = new("이 글꼴에는 한글이 없어서 한글이 빈 네모로 나와요.", "This font has no Korean letters, so Korean shows as empty boxes.");
    public static readonly LocalText FontOwn = new("내 컴퓨터에 깔린 글꼴이에요. 개인적으로 쓰는 건 괜찮고, 일로 쓸 때는 그 글꼴의 사용 조건을 확인해 주세요.",
        "A font on this computer: fine for your own use. Check its own terms before using it for work.");
    public static readonly LocalText TextColor = new("글자색", "Letter color");
    public static readonly LocalText EdgeColor = new("테두리 색", "Edge color");
    public static readonly LocalText Edge = new("테두리 두께", "Edge thickness");
    public static readonly LocalText EdgeUnit = new("% (글자 크기 기준, 0이면 없음)", "% of the letters (0 = none)");
    public static readonly LocalText Band = new("띠", "Band");
    public static readonly LocalText BandOn = new("글자 뒤에 띠 깔기", "A band behind the text");
    public static readonly LocalText BandColor = new("띠 색", "Band color");
    public static readonly LocalText BandStrength = new("띠 진하기", "Band strength");
    public static readonly LocalText BandUnit = new("% (100이면 안 비쳐요)", "% (100 = can't see through)");
    public static readonly LocalText BandNote = new("GIF는 색이 256개뿐이라 비치는 띠가 조금 거칠게 보일 수 있어요. WebP와 MP4는 매끈해요.",
        "A GIF has only 256 colors, so a see-through band can look a little rough. WebP and MP4 keep it smooth.");
    public static readonly LocalText OtherColor = new("다른 색…", "Other color…");
    public static readonly LocalText Adjust = new("보정", "Adjust");
    public static readonly LocalText AdjustTip = new("움짤의 밝기, 대비, 채도, 색 온도, 선명하게를 조절해요.", "Adjust brightness, contrast, saturation, color temperature and sharpness for this GIF.");
    public static readonly LocalText Auto = new("자동 보정", "Auto adjust");
    public static readonly LocalText AutoUndo = new("자동 보정 되돌리기", "Undo auto");
    public static readonly LocalText AutoTip = new("한 번 누르면 사진에 맞는 밝기와 색을 찾아 줘요. 이미 괜찮은 사진은 그대로 둬요.", "Finds natural brightness and color settings in one click. Pictures that already look good stay as they are.");
    public static readonly LocalText AutoBack = new("자동 보정 전으로 되돌렸어요.", "Back as it was before auto adjust.");
    public static readonly LocalText AutoSame = new("이미 균형이 괜찮아서 그대로 두었어요.", "Already looks balanced, so nothing was changed.");
    public static readonly LocalText AdjustResetTip = new("보정 숫자를 모두 0으로 되돌려요. 한 번 더 누르면 바로 전 숫자로 돌아가요.", "Puts all adjustment numbers back to 0. Press again to bring back the numbers from before.");
    public static readonly LocalText LightStyleTip = new("밝기 종류를 골라요: 환하게, 어두운 곳 보기, 뽀얗게, 날림 없이, 어두운 곳은 그대로", "Choose the brightness type: Bright, See in the dark, Milky, Keep highlights, Keep shadows");
    public static readonly LocalText RowTip = new("줄을 한 번 누른 뒤 ←/→를 꾹 누르면 빠르게 바뀌어요. 고른 줄 위에서 휠을 굴려도 돼요. 이름을 두 번 누르면 0이 돼요.",
        "Click the line once, then hold ← or → and it changes quickly. Rolling the wheel over the chosen line works too. Double-click the name for 0.");
    public static readonly LocalText RowHint = new("줄을 누르고 ←/→를 꾹 눌러요.", "Click a line, then hold ← or →.");
    public static readonly LocalText RowHintChosen = new("←/→를 꾹 누르거나 휠을 굴려 바꿔요. ↑/↓는 다른 줄, Esc는 끝이에요.", "Hold ← → or roll the wheel to change it. ↑ ↓ for another line, Esc to finish.");
    public static readonly LocalText AndMore = new(" 외 {0}", " +{0}");
    public static readonly LocalText Settings = new("설정", "Settings");
    public static readonly LocalText FoldTip = new("설정 칸을 접어서 미리보기를 크게 봐요. 다시 누르면 펴져요.", "Fold the settings away so the preview gets the room. Press again to bring them back.");
    public static readonly LocalText UnfoldTip = new("설정 칸을 펴요", "Show the settings");

    // What the preview is right now
    public static readonly LocalText See = new("결과 보기", "See the result");
    public static readonly LocalText SeeTip = new("저장될 파일을 지금 만들어서 그대로 보여 줘요.", "Makes the real file now and plays it just as it will be saved.");
    public static readonly LocalText Ways = new("미리보기 설정", "Change how the preview works");
    public static readonly LocalText RealFailed = new("실제 파일을 만들지 못했어요", "Couldn't make the real file");
    public static readonly LocalText RealReady = new("✓  이게 실제 파일 모습이에요", "✓  This is how the real file looks");
    public static readonly LocalText RealAsIs = new("방금 만들어진 파일을 그대로 재생하고 있어요. 움직임, 색, 용량까지 저장될 모습과 똑같아요.",
        "The file that was just made is playing as it is. The movement, the colors and the size are exactly what will be saved.");
    public static readonly LocalText RealLong = new("그림이 300장을 넘는 긴 파일이라, 화면에는 가볍게 줄인 모습을 보여 주고 있어요. 표시된 용량은 실제 파일 그대로예요.",
        "This file is long, with more than 300 pictures, so the screen shows a lighter copy of it. The size shown is the real file's.");
    public static readonly LocalText RealMake = new("마음에 들면 [{0}]를 눌러요. 이미 만들어 둔 파일이라 바로 끝나요.", "If you like it, click [{0}]. The file is already made, so it finishes right away.");
    public static readonly LocalText RealBackAsk = new("구간이나 설정을 바꾸면 다시 미리보기로 돌아가요.", "If you change the part or a setting, it goes back to the preview.");
    public static readonly LocalText RealBackAuto = new("구간이나 설정을 바꾸면 미리보기부터 다시 보여 주고, 실제 파일을 새로 만들어요.", "If you change the part or a setting, the preview shows first again and the real file is made anew.");
    public static readonly LocalText Setting = new("구간을 정하고 있어요", "You are setting the part");
    public static readonly LocalText SettingBody = new("손잡이를 놓으면 그 구간을 미리보기로 바로 보여 줘요.", "Let go of the handle and that part shows in the preview right away.");
    public static readonly LocalText SettingFoot = new("그리고 뒤에서 실제 파일을 만들기 시작해요.", "Then the real file starts being made in the background.");
    public static readonly LocalText RealMaking = new("실제 파일을 만들고 있어요", "Making the real file");
    public static readonly LocalText RealMakingShort = new("실제 파일 만드는 중 · {0}%", "Making the real file · {0}%");
    public static readonly LocalText RealMakingBody = new("다 되면 저장될 모습 그대로 재생돼요.", "When it is done, it plays exactly as it will be saved.");
    public static readonly LocalText PreviewNow = new("지금은 미리보기예요", "This is the preview for now");
    public static readonly LocalText PreviewBody = new("구간을 바꾸면 결과를 바로 볼 수 있게, 원본에서 장면을 {0}초 간격으로 뽑아 먼저 보여 주고 있어요. 그래서 실제 파일보다 조금 끊겨 보이고 덜 선명할 수 있어요. 어디서 시작해서 어디서 끝나는지만 편하게 확인해 보세요.",
        "So that you can see the result right away when you change the part, scenes are taken from the original every {0} seconds and shown first. So it can look a little choppier and less sharp than the real file. Just check where it starts and where it ends.");
    public static readonly LocalText PreviewAsk = new("실제 파일은 [{0}]를 누르면 그때 만들기 시작해요. 움짤 만들기는 바로 닫히고, 다 되면 알려 줘요.",
        "The real file starts being made when you click [{0}]. This closes right away, and you are told when it is done.");
    public static readonly LocalText RealBehind = new("뒤에서 실제 파일을 만들고 있어요 · {0}%", "The real file is being made in the background · {0}%");
    public static readonly LocalText RealSoon = new("잠시 뒤 실제 파일을 만들기 시작해요.", "The real file will start being made in a moment.");
    public static readonly LocalText PreviewAuto = new("다 될 때까지 기다리지 않아도 돼요. 언제든 [{0}]를 누르면 고른 그대로 만들어져요.", "You don't have to wait until it is done. Click [{0}] any time and it is made just as you chose.");
    public static readonly LocalText Paused = new("일시정지 · 누르면 재생", "Paused · click to play");
    public static readonly LocalText Summary = new("{0:0.0}초 · {1:N0}장 · {2}", "{0:0.0} s · {1:N0} pictures · {2}");
    public static readonly LocalText AboutKb = new("약 {0}KB", "about {0} KB");
    public static readonly LocalText AboutMb = new("약 {0}MB", "about {0} MB");
    public static readonly LocalText JustKb = new("{0}KB", "{0} KB");
    public static readonly LocalText JustMb = new("{0}MB", "{0} MB");
    public static readonly LocalText FitsUnder = new(" · {0} 안 ✓", " · fits under {0} ✓");
    public static readonly LocalText FitsNot = new(" · {0}보다 조금 커요(더 줄이면 알아보기 힘들어요)", " · as small as it goes, still over {0}");
    public static readonly LocalText FitsWill = new(" · {0}에 맞게 알아서 줄여요", " · made smaller to fit {0}");

    // Making
    public static readonly LocalText Making = new("움짤을 만들고 있어요", "Making the GIF");
    public static readonly LocalText Made = new("움짤을 만들었어요 · {0}", "The GIF is made · {0}");
    public static readonly LocalText Show = new("폴더에서 보기", "Show in its folder");
    public static readonly LocalText OverLimit = new("적은 용량({0})까지 줄이지 못했어요. {1}로 저장했어요. 구간을 줄여 보세요.", "It could not be made as small as {0}. It was saved at {1}. Try a shorter part.");
    public static readonly LocalText Failed = new("움짤을 만들지 못했어요", "The GIF could not be made");
    public static readonly LocalText TooLong = new("거꾸로 재생하기에는 너무 길거나 커요. 구간이나 크기를 줄여 주세요.", "Too long or too big to play backward. A shorter part or a smaller size, please.");

    // Making one that is there already smaller
    public static readonly LocalText Shrink = new("움짤 용량 줄이기", "Make it smaller");
    public static readonly LocalText ShrinkMenu = new("움짤 용량 줄이기…", "Make this moving picture smaller…");
    public static readonly LocalText ShrinkNow = new("지금 {0}. 같은 폴더에 작은 사본을 따로 만들어요. 원래 파일은 그대로 둬요.", "Now {0}. A smaller copy is saved next to it; the file itself stays as it is.");
    public static readonly LocalText ShrinkUnder = new("이 크기 안으로", "Stay under");
    public static readonly LocalText ShrinkNumber = new("(1~100)", "(1–100)");
    public static readonly LocalText ShrinkQuality = new("화질 (1~100)", "Picture quality (1 to 100)");
    public static readonly LocalText ShrinkHow = new("들어갈 때까지 크기를 줄이고, 그래도 크면 1초에 보이는 장 수를 줄여요.", "It makes the picture smaller, and fewer pictures a second if it still doesn't fit, until it fits.");
    public static readonly LocalText ShrinkGo = new("줄이기", "Make it smaller");
    public static readonly LocalText ShrinkWorking = new("줄이는 중이에요…", "Making it smaller…");
    public static readonly LocalText ShrinkStopped = new("멈췄어요.", "Stopped.");
    public static readonly LocalText ShrinkFailed = new("줄이지 못했어요.", "It couldn't be made smaller.");
    public static readonly LocalText ShrinkStill = new("움직이는 그림이 아니에요.", "This is not a moving picture.");
    public static readonly LocalText ShrinkFits = new("목표 안에 들어왔어요. ✓", "It fits. ✓");
    public static readonly LocalText ShrinkOver = new("이 이상 줄이면 알아보기 힘들어서 여기서 멈췄어요. 화질을 더 낮추거나, 움짤 만들기에서 짧게 잘라 보세요.",
        "It's as small as it can go and still a little over. Try a lower quality, or cut it shorter in Make a GIF.");
    public static readonly LocalText ShrinkName = new("{0} (작게)", "{0} (smaller)");
    public static readonly LocalText ShrinkOpen = new("폴더 열기", "Show in folder");
    public static readonly LocalText Close = new("닫기", "Close");
    public static readonly LocalText CloseTip = new("아무것도 만들지 않고 닫아요 (Esc)", "Closes without making anything (Esc)");

    // While one is being put together in a large view: what can't be done there meanwhile
    public static readonly LocalText BeingMade = new("지금 이 파일로 움짤을 만들고 있어요.", "A GIF is being made from this file right now.");

    public static readonly LocalText AdvancedOptions = new("고급 옵션", "Advanced options");
    public static readonly LocalText AdvancedOptionsTip = new("뒤집기, 목표 용량, 재생 방식, 반복 횟수, 끝에서 멈춤을 정해요.", "Set flip, target size, play style, play count, and end pause.");
}
