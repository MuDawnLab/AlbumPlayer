namespace AlbumPlayer.Core;

/// <summary>The words of the line the files made behind stand in, and of what is said when the program is closed while
/// some are still being made. Korean first; the English follows it closely.</summary>
public static class MakeTexts {
    // ----- why one waits (the short line under its title in the list of work and in the queue window) -----
    public static readonly LocalText WhilePlaying = new("영상을 보는 동안 쉬어요", "Resting while a video plays");
    public static readonly LocalText WhileOpen = new("뷰어창에 영상이 열려 있어서 쉬어요 · 닫으면 만들어요", "Resting while a video is open in the viewer · made once it is closed");
    public static readonly LocalText While4K = new("4K 영상을 보는 동안 쉬어요", "Resting while a 4K video plays");
    public static readonly LocalText SameDrive = new("재생 중인 영상과 같은 하드라서 영상을 멈추면 만들어요", "On the same drive as the video playing: made once it is paused");
    public static readonly LocalText ComputerBusy = new("컴퓨터가 바빠서 잠깐 쉬어요", "Resting while the computer is busy");
    public static readonly LocalText Slowly = new("영상을 보는 동안 천천히 만들어요", "Made slowly while a video plays");
    public static readonly LocalText Kept = new("쌓아 둠 · 대기열에서 [모두 시작]을 누르면 만들어요", "Kept · Start all in the queue makes them");
    public static readonly LocalText Held = new("일시정지됨 · [다시 진행]을 누르면 이어서 만들어요", "Paused · Select Resume to continue");
    public static readonly LocalText KeepOnExit = new("앱을 꺼도 대기열에 남아요", "Stays in the queue after you exit");
    public static readonly LocalText SubtitleOnExit = new("앱을 종료하면 남은 자막은 다시 요청해 주세요", "If you exit the app, request any remaining subtitles again");
    public static readonly LocalText Behind = new("차례를 기다려요", "Waiting its turn");
    public static readonly LocalText NeedsDrive = new("하드를 꽂으면 만들어요", "Made once its drive is plugged in");

    // ----- the queue window's part for them -----
    public static readonly LocalText Section = new("만들기", "Making");
    public static readonly LocalText Count = new("만들 것 {0:N0}개", "{0:N0} to make");
    public static readonly LocalText StartAll = new("모두 시작", "Start all");
    public static readonly LocalText StartAllTip = new("쌓아 두거나 멈춰 둔 것을 차례대로 만들어요. 영상을 보는 동안에는 설정대로 쉬어요.",
        "Makes what was kept or stopped, in order. While a video plays it rests, as the settings say.");
    public static readonly LocalText HoldAll = new("모두 멈추기", "Stop all");
    public static readonly LocalText HoldAllTip = new("만들던 것은 그 자리에 멈춰 두고, 나머지는 시작하지 않아요. [모두 시작]을 누르면 이어서 만들어요.",
        "What is being made stands still where it is, and nothing else starts. Start all goes on.");
    public static readonly LocalText MakeNow = new("지금 만들기", "Make now");
    public static readonly LocalText MakeNowTip = new("영상을 보는 중이어도 이것부터 바로 만들어요.", "Makes this one first, right away, even while a video plays.");
    public static readonly LocalText Earlier = new("위로", "Earlier");
    public static readonly LocalText Later = new("아래로", "Later");
    public static readonly LocalText TakeOff = new("취소", "Cancel");
    public static readonly LocalText TakeOffTip = new("이 작업을 취소해요. 원본은 그대로예요.", "Cancels this job. The original stays as it is.");
    public static readonly LocalText PauseQueue = new("일시정지", "Pause");
    public static readonly LocalText PauseQueueTip = new("대기열을 일시정지해요. 진행 중인 작업은 현재 단계 후 멈추고, 다음 작업은 시작하지 않아요.", "Pauses the queue. Running work pauses after its current step and queued items wait.");
    public static readonly LocalText ResumeQueue = new("다시 진행", "Resume");
    public static readonly LocalText ResumeQueueTip = new("멈춘 자리에서 그대로 이어서 진행해요.", "Resumes from where the queue was paused.");
    public static readonly LocalText PausedNow = new("일시정지됨", "Paused");
    public static readonly LocalText PausedChip = new("일시정지됨 (대기 {0})", "Paused ({0} queued)");
    public static readonly LocalText ChipWaiting = new("대기 {0}", "{0} queued");
    public static readonly LocalText ElapsedSec = new("{0}초 경과", "{0}s elapsed");
    public static readonly LocalText ElapsedMin = new("{0}분 {1}초 경과", "{0}m {1}s elapsed");
    public static readonly LocalText Making = new("진행 중", "Running");
    public static readonly LocalText Waiting = new("기다리는 중", "Waiting");
    public static readonly LocalText MadeByItself = new("저절로 만드는 것", "Made by itself");
    public static readonly LocalText WhenSetting = new("언제 만들지는 설정 › 대기열에서 바꿀 수 있어요.", "When they are made can be changed in Settings › Queue.");
    public static readonly LocalText OpenWhenSetting = new("설정 열기", "Open settings");
    public static readonly LocalText RecentSection = new("최근 완료 · 오류 기록", "Recent finished & failed");
    public static readonly LocalText ClearRecent = new("완료·오류 기록 비우기", "Clear finished & failed");
    public static readonly LocalText ClearRecentTip = new("최근 완료·오류 기록을 목록에서 비워요. 저장된 파일은 그대로예요.", "Clears recent finished and failed records from this list. Saved files are not touched.");
    public static readonly LocalText StateDone = new("완료", "Done");
    public static readonly LocalText StateFailed = new("실패", "Failed");
    public static readonly LocalText StateCancelled = new("취소됨", "Cancelled");

    // ----- a moving picture made smaller, as a job -----
    public static readonly LocalText ShrinkJob = new("‘{0}’ 용량 줄이기", "Making ‘{0}’ smaller");
    public static readonly LocalText ShrinkDoing = new("용량 줄이는 중", "Making smaller");

    // ----- the large view's corner -----
    public static readonly LocalText GifWaits = new("영상을 멈추면 움짤을 만들어요", "The GIF is made once the video is paused");
    public static readonly LocalText GifWaitsClosed = new("영상을 닫으면 움짤을 만들어요", "The GIF is made once the video is closed");
    public static readonly LocalText CutWaits = new("영상을 멈추면 잘라요", "The part is cut once the video is paused");
    public static readonly LocalText CutWaitsClosed = new("영상을 닫으면 잘라요", "The part is cut once the video is closed");
    public static readonly LocalText GifKept = new("움짤을 쌓아 뒀어요 · 대기열에서 시작할 수 있어요", "The GIF is kept · start it in the queue");
    public static readonly LocalText CutKept = new("자르기를 쌓아 뒀어요 · 대기열에서 시작할 수 있어요", "The cut is kept · start it in the queue");

    // ----- the program closed while what the person asked for is still being done -----
    // (Each of these ends in 개, 기 or 사: "와" and "를" follow them.)
    public static readonly LocalText GifOne = new("움짤 {0:N0}개", "{0:N0} GIF");
    public static readonly LocalText GifMany = new("움짤 {0:N0}개", "{0:N0} GIFs");
    public static readonly LocalText CutOne = new("자른 영상 {0:N0}개", "{0:N0} cut part");
    public static readonly LocalText CutMany = new("자른 영상 {0:N0}개", "{0:N0} cut parts");
    public static readonly LocalText MoveFiles = new("파일 {0:N0}개 옮기기", "moving {0:N0} file(s)");
    public static readonly LocalText CopyFiles = new("파일 {0:N0}개 복사", "copying {0:N0} file(s)");
    public static readonly LocalText SendFiles = new("파일 {0:N0}개 옮기기·복사", "moving and copying {0:N0} file(s)");
    public static readonly LocalText And = new("와 ", " and ");
    public static readonly LocalText GoingOnMaking = new("{0}를 마저 만들고 있어요. 끝나면 알려 줄게요.", "Still making {0}. You'll be told when it's done.");
    public static readonly LocalText GoingOnDoing = new("{0}를 마저 하고 있어요. 끝나면 알려 줄게요.", "Still working on {0}. You'll be told when it's done.");
    public static readonly LocalText ToStop = new("그만두려면 이 알림이나 작업 표시줄 오른쪽의 아이콘을 누르세요.", "To stop, click this notification or the icon at the right of the taskbar.");
    public static readonly LocalText StopNote = new("그만두면 못 만든 것은 다음에 켤 때 이어서 만들어요. 옮기던 파일은 원본이 그대로 남아요.",
        "If you stop, what was not made is made the next time the program starts. Files being moved stay where they were.");
    public static readonly LocalText StopNow = new("지금 그만두기", "Stop now");
    public static readonly LocalText AiJobs = new("AI 작업 {0:N0}개", "{0:N0} AI job(s)");
    public static readonly LocalText OpenAgain = new("창 다시 열기", "Open the window again");
    public static readonly LocalText RunningNow = new("진행 중: {0}", "Running: {0}");
    public static readonly LocalText StillRunning = new("작업이 아직 진행 중이에요", "Work is still running");
    public static readonly LocalText KeepInTray = new("트레이에서 계속 진행", "Keep going in the tray");
    public static readonly LocalText StopAndQuit = new("작업 중단하고 종료", "Stop and quit");
    public static readonly LocalText RememberChoice = new("이 선택을 기억합니다(설정에서 언제든 변경 가능)", "Remember this choice (you can change it in Settings any time)");
    public static readonly LocalText TrayNote = new("트레이로 가면 작업 표시줄 오른쪽 아이콘에서 진행을 볼 수 있고, 다 끝나면 앱이 저절로 꺼져요.",
        "In the tray, the icon at the right of the taskbar shows the progress, and the app quits by itself when everything is done.");
    public static readonly LocalText DoneMaking = new("{0}를 다 만들었어요.", "{0} made.");
    public static readonly LocalText DoneDoing = new("{0}를 다 했어요.", "Done: {0}.");
    public static readonly LocalText FailedSome = new("{0:N0}개는 못 했어요.", "{0:N0} could not be done.");
    public static readonly LocalText FailedWhy = new("{0:N0}개는 못 했어요: {1}", "{0:N0} could not be done: {1}");
    public static readonly LocalText LeftForDrive = new("{0:N0}개는 하드가 빠져 있어서 다음에 켤 때 이어서 해요.", "{0:N0} wait for their drive and go on at the next start.");
    public static readonly LocalText LeftStopped = new("{0:N0}개는 멈췄어요: {1}", "{0:N0} stopped: {1}");
    public static readonly LocalText NothingDone = new("하던 일이 끝났어요.", "The work is over.");
    public static readonly LocalText ClickOpens = new("알림을 누르면 폴더가 열려요.", "Click to open the folder.");
    public static readonly LocalText OpenFolder = new("폴더 열기", "Open folder");
    public static readonly LocalText Close = new("닫기", "Close");
}
