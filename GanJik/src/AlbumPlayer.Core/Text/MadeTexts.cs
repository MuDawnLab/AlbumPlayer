namespace AlbumPlayer.Core;

/// <summary>The words for new files that stay tied to their original: the column at the left of the large view, what a
/// tile hands out when it is dragged, and the settings for both.</summary>
public static class MadeTexts {
    // The column at the left of the large view
    public static readonly LocalText Title = new("이 파일로 새로 만든 파일", "New files made from this file");
    public static readonly LocalText Fold = new("이 칸 접기", "Fold this column");
    public static readonly LocalText Unfold = new("이 파일로 새로 만든 파일 {0:N0}개 보기", "Show the {0:N0} new files made from this file");
    public static readonly LocalText DragTip = new("누르면 여기서 보여요. 끌면 이 파일이 카카오톡이나 폴더로 복사돼요.", "Click to see it here. Drag it out and this file is copied to a chat or a folder.");
    public static readonly LocalText DriveAway = new("이 파일이 있는 하드({0})가 연결되어 있지 않아요.", "The drive this file is on ({0}) is not connected.");
    public static readonly LocalText DriveAwayNoName = new("이 파일이 있는 하드가 연결되어 있지 않아요.", "The drive this file is on is not connected.");
    public static readonly LocalText FileGone = new("파일을 찾을 수 없어요. 지웠거나 다른 곳으로 옮긴 것 같아요.", "The file can't be found. It seems to have been deleted or moved elsewhere.");
    public static readonly LocalText InRecycleBin = new("이 파일은 휴지통에 있어요.", "This file is in the Recycle Bin.");
    public static readonly LocalText CantOpen = new("이 파일은 열 수 없어요.", "This file can't be opened.");
    public static readonly LocalText ViewOriginal = new("원본 보기", "Show the original");

    // A made file's menu
    public static readonly LocalText MenuCopy = new("파일 복사", "Copy the file");
    public static readonly LocalText AboutCopy = new(
        "이 파일을 복사해요. 카카오톡 대화창이나 폴더에서 Ctrl+V를 누르면 붙어요.",
        "Copies this file. Press Ctrl+V in a chat window or a folder and it is pasted.");
    public static readonly LocalText MenuShow = new("폴더에서 보기", "Show in its folder");
    public static readonly LocalText AboutShow = new(
        "파일 탐색기에서 이 파일이 있는 폴더를 열고 이 파일을 골라 줘요.",
        "Opens the folder this file is in with File Explorer, with this file chosen.");
    public static readonly LocalText MenuSource = new("원본의 그 장면으로", "Go to that scene of the original");
    public static readonly LocalText AboutSource = new(
        "이 파일을 만든 원본을 열고, 만들 때의 그 장면으로 가요.",
        "Opens the original this file was made from, at the scene it was made at.");
    public static readonly LocalText MenuRecycle = new("휴지통으로 보내기", "Send to the Recycle Bin");
    public static readonly LocalText AboutRecycle = new(
        "이 파일만 Windows 휴지통으로 보내요. 원본은 그대로 있어요.",
        "Sends only this file to the Windows Recycle Bin. The original stays as it is.");
    public static readonly LocalText MenuDetach = new("이 원본에서 떼기", "Take it off this original");
    public static readonly LocalText AboutDetach = new(
        "이 칸에서만 빼요. 파일은 지워지지 않고 있던 자리에 그대로 있어요.",
        "Only takes it out of this column. The file is not deleted and stays where it is.");
    public static readonly LocalText Detached = new("이 원본에서 뗐어요", "Taken off this original");
    public static readonly LocalText Recycled = new("새로 만든 파일을 휴지통으로 보냈어요", "The new file was sent to the Recycle Bin");
    public static readonly LocalText Copied = new("파일을 복사했어요", "The file was copied");
    public static readonly LocalText SourceAway = new("원본이 있는 하드({0})가 연결되어 있지 않아요.", "The drive the original is on ({0}) is not connected.");
    public static readonly LocalText SourceAwayNoName = new("원본이 있는 하드가 연결되어 있지 않아요.", "The drive the original is on is not connected.");
    public static readonly LocalText SourceGone = new("원본을 찾을 수 없어요.", "The original can't be found.");
    public static readonly LocalText SourceUnknown = new("이 파일을 어느 원본으로 만들었는지 적혀 있지 않아요.", "It is not written down which original this file was made from.");

    // What a tile hands out when it is dragged out of the program
    public static readonly LocalText MarkTip = new("이 표시를 끌면 이 파일만 나가요.", "Drag this mark and only this file goes.");
    public static readonly LocalText HiddenCount = new("새로 만든 파일 {0:N0}개는 안 보여요", "{0:N0} new files are not shown");
    public static readonly LocalText HiddenTip = new("눌러서 설정에서 바꿀 수 있어요.", "Click to change this in the settings.");
}
