namespace AlbumPlayer.Core;

/// <summary>Screen text that is not tied to one command or one setting. Korean first, English after it.</summary>
public static class Texts {
    // Window buttons
    public static readonly LocalText Close = new("닫기", "Close");
    public static readonly LocalText Minimize = new("최소화", "Minimize");
    public static readonly LocalText Maximize = new("최대화", "Maximize");
    public static readonly LocalText RestoreWindow = new("이전 크기로", "Restore window");
    public static readonly LocalText FullScreen = new("전체 화면", "Full screen");
    public static readonly LocalText Windowed = new("창 모드", "Windowed");
    public static readonly LocalText ToggleFullScreen = new("전체 화면 켜기 / 끄기 (F11)", "Toggle full screen (F11)");

    // Shared buttons
    public static readonly LocalText Reset = new("원래대로", "Reset");
    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText On = new("켜기", "On");
    public static readonly LocalText Off = new("끄기", "Off");

    public static readonly LocalText Ok = new("확인", "OK");

    // Records that could not be opened
    public static readonly LocalText RecordsClosedTitle = new("기록 파일을 열 수 없어요", "The record file can't be opened");
    public static readonly LocalText RecordsClosedBody = new(
        "지금 바꾸는 설정은 저장되지 않아요. 무슨 일이 있었는지는 errors.txt에 적어 두었어요.",
        "Settings changed now are not saved. What happened is written in errors.txt.");
    // The copy of the records before an upgrade could not be made
    public static readonly LocalText RecordsCopyTitle = new("기록의 사본을 만들지 못해서 앨범 플레이어를 켜지 않았어요", "Album Player was not opened, because a copy of the records could not be made");
    public static readonly LocalText RecordsCopyRoom = new(
        "새 앨범 플레이어는 기록을 바꾸기 전에 사본을 먼저 만들어 두는데, {0} 드라이브에 자리가 모자라요.\n\n{0}에 빈자리가 {1}쯤 있어야 해요. 지금은 {2} 남았어요. 휴지통을 비우거나 쓰지 않는 파일을 지운 다음 다시 켜 주세요.",
        "The new Album Player makes a copy of the records before it changes them, and there is not enough room on the {0} drive.\n\n{0} needs about {1} of free room. There is {2} now. Empty the Recycle Bin or delete files you don't use, then open it again.");
    public static readonly LocalText RecordsCopyRoomUnknown = new(
        "새 앨범 플레이어는 기록을 바꾸기 전에 사본을 먼저 만들어 두는데, {0} 드라이브에 자리가 모자라요.\n\n{0}에 빈자리가 {1}쯤 있어야 해요. 휴지통을 비우거나 쓰지 않는 파일을 지운 다음 다시 켜 주세요.",
        "The new Album Player makes a copy of the records before it changes them, and there is not enough room on the {0} drive.\n\n{0} needs about {1} of free room. Empty the Recycle Bin or delete files you don't use, then open it again.");
    public static readonly LocalText RecordsCopyOther = new(
        "새 앨범 플레이어는 기록을 바꾸기 전에 사본을 먼저 만들어 두는데, 백신이나 백업 프로그램이 그 파일을 쓰고 있을 수 있어요.\n\n조금 뒤에 다시 켜 주세요. 그래도 안 되면 컴퓨터를 다시 켠 다음 열어 보세요. 무슨 일이 있었는지는 errors.txt에 적어 두었어요.",
        "The new Album Player makes a copy of the records before it changes them. An antivirus or backup program may be using that file.\n\nOpen it again in a little while. If that doesn't help, restart the computer and try once more. What happened is written in errors.txt.");
    public static readonly LocalText RecordsCopyKept = new("썸네일과 태그, 설정은 하나도 바뀌지 않았어요.", "None of your thumbnails, tags and settings were changed.");
    public static readonly LocalText ShortcutAdd = new("키 하나 더 쓰기", "Use one more key");
    public static readonly LocalText ShortcutTakeOff = new("이 키 빼기", "Take this key off");
    public static readonly LocalText ShortcutUsed = new("그 키({0})는 ‘{1}’에서 쓰고 있어요. 다른 키를 눌러 주세요.", "{0} is used by “{1}”. Another key, please.");
    public static readonly LocalText RecordsNewerTitle = new("더 새 앨범 플레이어가 만든 기록이에요", "These records were made by a newer Album Player");
    public static readonly LocalText RecordsNewerBody = new(
        "기록이 상하지 않게 이번에는 읽기만 해요. 앨범 플레이어를 최신 판으로 올려 주세요.",
        "To keep them safe they are only read this time. Please update Album Player.");

    // The Store's copy brings over the records of the copy from GitHub
    public static readonly LocalText ImportTitle = new("깃허브 판 기록 가져오기", "Bringing over the GitHub copy's records");
    public static readonly LocalText ImportLead = new("깃허브 판에서 만든 썸네일과 기록을 가져오고 있어요.", "Bringing over the thumbnails and records made with the copy from GitHub.");
    public static readonly LocalText ImportBody = new(
        "처음 한 번만 해요. 다 가져오면 앨범 플레이어가 바로 열려요. 깃허브 판 기록은 그대로 남아요.",
        "This happens only once. Album Player opens as soon as it is done. The GitHub copy's records stay as they are.");
    public static readonly LocalText ImportCount = new("{0:N0} / {1:N0}", "{0:N0} / {1:N0}");
    public static readonly LocalText ImportedTitle = new("깃허브 판에서 만든 썸네일과 기록을 가져왔어요", "The thumbnails and records made with the copy from GitHub are here");
    public static readonly LocalText ImportedBody = new(
        "이제부터 스토어 판 기록은 따로 저장돼요. 깃허브 판 기록은 원래 자리에 그대로 있어요.",
        "From now on the Store copy keeps its records separately. The GitHub copy's records stay where they were.");
    public static readonly LocalText ImportWaitNote = new(
        "그 전에 여기서 폴더를 넣거나 썸네일·태그를 만들면, 섞이지 않게 깃허브 판 기록은 가져오지 않아요.",
        "If you add a folder or make thumbnails or tags here before that, the GitHub copy's records are not brought over, so the two don't get mixed.");
    public static readonly LocalText ImportRunningTitle = new("깃허브 판이 켜져 있어서 기록을 가져오지 못했어요", "The GitHub copy is running, so its records were not brought over");
    public static readonly LocalText ImportRunningBody = new(
        "깃허브 판을 끄고 앨범 플레이어를 다시 켜면 가져와요.", "Close the GitHub copy and open Album Player again to bring them over.");
    public static readonly LocalText ImportRoomTitle = new("{0} 드라이브에 자리가 모자라서 깃허브 판 기록을 가져오지 못했어요", "There is not enough room on the {0} drive to bring over the GitHub copy's records");
    public static readonly LocalText ImportRoomBody = new(
        "빈자리가 {0}쯤 있어야 하는데 지금은 {1} 남았어요. 아무것도 바꾸지 않았어요. 휴지통을 비우거나 쓰지 않는 파일을 지운 다음 앨범 플레이어를 다시 켜면 가져와요.",
        "It needs about {0} of free room, and there is {1} now. Nothing was changed. Empty the Recycle Bin or delete files you don't use, then open Album Player again to bring them over.");
    public static readonly LocalText ImportStoppedTitle = new("깃허브 판 기록을 다 가져오지 못했어요", "Not all of the GitHub copy's records could be brought over");
    public static readonly LocalText ImportStoppedBody = new(
        "다음에 앨범 플레이어를 켤 때 이어서 가져와요. {0} 깃허브 판 기록은 그대로 있어요. 무슨 일이 있었는지는 errors.txt에 적어 두었어요.",
        "The rest comes the next time Album Player opens. {0} The GitHub copy's records are as they were. What happened is written in errors.txt.");
    public static readonly LocalText ImportKeptTitle = new("깃허브 판 기록은 가져오지 않았어요", "The GitHub copy's records were not brought over");
    public static readonly LocalText ImportKeptBody = new(
        "스토어 판에서 이미 폴더를 넣었거나 썸네일·태그를 만들어서, 섞이지 않게 그대로 두었어요. 깃허브 판 기록은 원래 자리에 그대로 있어요.",
        "Folders were added or thumbnails or tags made in the Store copy already, so nothing was brought over and the two don't get mixed. The GitHub copy's records stay where they were.");

    // The program has to close
    public static readonly LocalText CrashMessage = new(
        "문제가 생겨서 앨범 플레이어를 닫아야 해요.\n\n{0}\n\n다음에 켤 때 무엇을 하다가 그랬는지 알려 주실 수 있어요. 무슨 일이 있었는지는 이 파일에도 적어 두었어요:\n{1}",
        "Album Player ran into a problem and has to close.\n\n{0}\n\nThe next time it starts, you can tell us what you were doing. What happened is also written in this file:\n{1}");
    public static readonly LocalText CouldNotOpen = new("앨범 플레이어를 열 수 없어요", "Could not open Album Player");

    // Work behind
    public static readonly LocalText JobRemember = new("‘{0}’ 폴더를 기억하는 중", "Remembering the folder ‘{0}’");
    public static readonly LocalText JobFolders = new("폴더 {0:N0}개", "{0:N0} folders");

    // Units
    public static readonly LocalText Percent = new("%", "%");
}
