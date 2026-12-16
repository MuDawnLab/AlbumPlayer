namespace AlbumPlayer.Core;

/// <summary>
/// The words for telling the makers that something went wrong, right where it happened. Korean first.
/// </summary>
public static class ReportTexts {
    // Strings shown after an unexpected shutdown.
    public static readonly LocalText CrashTitle = new("지난번에 앱이 갑자기 꺼졌어요", "Last time the app closed suddenly");
    public static readonly LocalText CrashAsk = new("무엇을 하다가 그랬는지 한 줄 적어 주시면 고칠게요.", "Write a line about what you were doing, and we'll fix it.");
    public static readonly LocalText WithError = new("오류 내용도 함께 보내기", "Send the error details too");
    public static readonly LocalText DontSend = new("안 보낼래요", "Don't send");
    // ① when no error was noted: the app froze and was closed in Task Manager, or the player's side took it down.
    public static readonly LocalText NotClosedTitle = new("지난번에 앱이 제대로 닫히지 않았어요", "Last time the app didn't close properly");
    public static readonly LocalText NotClosedAsk = new(
        "멈춰서 작업 관리자로 끄셨거나 저절로 꺼진 것 같아요. 무엇을 하다가 그랬는지 한 줄 적어 주시면 고칠게요.",
        "It may have frozen and been ended in Task Manager, or closed by itself. Write a line about what you were doing, and we'll fix it.");
    public static readonly LocalText NoDetails = new("오류 내용: 남지 않음", "Error details: none were left");

    // ② The button on a notice that says something failed.
    public static readonly LocalText Tell = new("알려 주기", "Report it");
    public static readonly LocalText FailedTitle = new("하던 일이 잘 안 됐어요", "Something didn't work");
    public static readonly LocalText FailedAsk = new("무엇을 하려고 했는지 한 줄 적어 주시면 고칠게요.", "Write a line about what you were trying to do, and we'll fix it.");

    // ③ The app stopped answering for as long as Windows waits before it calls a window "not responding".
    public static readonly LocalText Froze = new("방금 앱이 멈췄었어요", "The app froze just now");
    public static readonly LocalText FrozeAsk = new("무엇을 하다가 멈췄는지 한 줄 적어 주시면 고칠게요.", "Write a line about what you were doing when it froze, and we'll fix it.");

    // ④ Any time: the menus and a key.
    public static readonly LocalText Menu = new("잘 안 되는 것 알리기", "Report something that isn't working");
    public static readonly LocalText AnyAsk = new(
        "무엇이 잘 안 되는지 적어 주시면 고칠게요. 키나 클릭이 안 먹었다면 무엇을 눌렀는지도 적어 주세요.",
        "Write what isn't working, and we'll fix it. If a key or a click did nothing, say what you pressed.");
    public static readonly LocalText WithState = new("방금 누른 키와 창 상태도 함께 보내기", "Send the keys just pressed and the window's state too");

    /// <summary>Under what goes with it.</summary>
    public static readonly LocalText NoNames = new(
        "파일·폴더 이름, 경로, 컴퓨터와 사용자 이름은 앱이 찾아서 지운 뒤 보여 줘요. 빠진 것이 있을 수 있으니 보내기 전에 읽어 봐 주세요. 보이는 이 내용만 가요.",
        "File and folder names, paths, and the computer's and the user's names are found and taken out before this is shown. Some may be missed, so read it before you send. Only what you see here goes.");
    public static readonly LocalText NothingWritten = new("한 줄 적거나 아래 내용을 함께 보내기로 해 주세요", "Write a line, or choose to send the details below");

    // ----- what goes with it, line by line -----
    public static readonly LocalText Version = new("앨범 플레이어 {0}", "Album Player {0}");
    public static readonly LocalText Ended = new("꺼진 곳: {0}", "Ended in: {0}");
    public static readonly LocalText Kind = new("종류: {0}", "Kind: {0}");
    public static readonly LocalText Places = new("코드 자리: {0}", "Code: {0}");
    public static readonly LocalText Says = new("오류 글: {0}", "Error text: {0}");
    public static readonly LocalText FailedNotice = new("실패 알림: {0}", "Failure notice: {0}");
    public static readonly LocalText Problems = new("이번 실행의 최근 오류:", "Recent errors in this run:");
    public static readonly LocalText NoProblems = new("이번 실행의 최근 오류: 없음", "Recent errors in this run: none");
    public static readonly LocalText JustDone = new("방금 누른 것:", "Just pressed:");
    public static readonly LocalText NothingDone = new("방금 누른 것: 없음", "Just pressed: nothing");
    public static readonly LocalText Ago = new("{0}초 전", "{0} s ago");
    public static readonly LocalText NoCommand = new("명령 없음", "no command");
    public static readonly LocalText NotReady = new("뷰어창이 아직 준비 안 됨", "viewer not ready yet");
    public static readonly LocalText KeyPressed = new("키 {0}", "key {0}");
    public static readonly LocalText ButtonPressed = new("버튼", "button");
    public static readonly LocalText BarPressed = new("화면 위 버튼", "button on the picture");
    public static readonly LocalText State = new("창 상태: {0}", "Window: {0}");
    public static readonly LocalText HeldFor = new("멈춘 시간: {0}초 ({1})", "Held for {0} s ({1})");
    public static readonly LocalText Doing = new("그때 하던 일: {0}", "Doing then: {0}");
    public static readonly LocalText NothingNamed = new("이름 없음", "nothing named");
    public static readonly LocalText Times = new(" ({0}번)", " ({0} times)");
    // Written into the box under the folder tree by [오류기록도 적기], after the rest.
    public static readonly LocalText LastEndHead = new("지난번에 갑자기 꺼졌을 때:", "When it last closed suddenly:");

    // ----- the state of the window it was asked in -----
    public static readonly LocalText InView = new("뷰어창", "viewer");
    public static readonly LocalText InFolder = new("앨범창", "album window");
    public static readonly LocalText FullScreen = new("전체 화면", "full screen");
    public static readonly LocalText Maximized = new("최대화", "maximized");
    public static readonly LocalText Windowed = new("창", "windowed");
    public static readonly LocalText Photo = new("사진", "photo");
    public static readonly LocalText Video = new("동영상", "video");
    public static readonly LocalText Moving = new("움짤", "GIF");
    public static readonly LocalText NoFile = new("파일 없음", "no file");
    public static readonly LocalText Playing = new("재생 중", "playing");
    public static readonly LocalText Paused = new("멈춤", "paused");
    public static readonly LocalText NotOpened = new("파일을 열지 못함", "file not opened");
    public static readonly LocalText OpenNow = new("열린 칸: {0}", "open: {0}");
    public static readonly LocalText NothingOpen = new("없음", "nothing");
    public static readonly LocalText Box = new("남길 부분 선택", "drawing a box");
    public static readonly LocalText SpotsDrawing = new("부분 보정", "adjusting parts");
    public static readonly LocalText OnTop = new("항상 위", "always on top");
    public static readonly LocalText Views = new("뷰어창 {0}개", "{0} viewers");
    public static readonly LocalText Tree = new("폴더 목록", "folder tree");
    public static readonly LocalText Picking = new("고르기", "selecting");
    public static readonly LocalText Chosen = new("고른 것 {0}개", "{0} chosen");
    public static readonly LocalText Place = new("보는 곳: {0}", "showing: {0}");
    public static readonly LocalText Stutter = new("버벅인 까닭: {0}", "Why it stuttered: {0}");
    public static readonly LocalText Similar = new("비슷한 사진 정리", "tidying similar photos");
}
