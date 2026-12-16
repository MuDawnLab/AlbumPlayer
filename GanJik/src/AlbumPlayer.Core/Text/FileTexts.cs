using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>The words of moving, copying, renaming and deleting files. Korean first, the way people say it; the
/// English follows it closely. Most are the old app's sentences.</summary>
public static class FileTexts {
    public static readonly LocalText NotThere = new("파일이 그 자리에 없어요.", "The file is not in that place.");
    public static readonly LocalText TargetFolderGone = new("보낼 폴더가 그 자리에 없어요.", "The folder to send it to is not there.");
    public static readonly LocalText FolderWithThatName = new("그 이름의 폴더가 있어요.", "There is a folder with that name.");
    public static readonly LocalText FileWithThatName = new("그 이름의 파일이 있어요.", "There is a file with that name.");
    public static readonly LocalText AppearedLater = new(
        "대기열에 넣은 뒤에 그 폴더에 같은 이름의 파일이 생겼어요. 아무것도 바꾸지 않았어요.",
        "A file with the same name appeared in that folder after this was queued. Nothing was changed.");
    public static readonly LocalText ChangedAfterAnswer = new(
        "답한 뒤에 그 폴더의 같은 이름 파일이 바뀌었어요. 아무것도 바꾸지 않았어요.",
        "The file with the same name in that folder changed after you answered. Nothing was changed.");
    public static readonly LocalText ChangedWhileCopying = new(
        "복사하는 동안 파일이 바뀌어서 복사본을 버렸어요. 원본은 그대로예요.",
        "The file changed while it was being copied, so the copy was thrown away. The original is as it was.");
    public static readonly LocalText CopyDiffers = new(
        "복사본이 원본과 다르게 나와서 버렸어요. 원본은 그대로예요. 드라이브나 케이블에 문제가 있을 수 있어요.",
        "The copy did not come out the same as the original, so it was thrown away. The original is as it was. The drive or its cable may have a problem.");
    public static readonly LocalText NoRoom = new(
        "보낼 드라이브에 남은 공간이 모자라요. {0}가 더 필요해요.",
        "There isn't enough room on the drive it goes to. {0} more is needed.");
    public static readonly LocalText CoverBeingMade = new("지금 이 파일로 썸네일을 만들고 있어요.", "A thumbnail is being made from this file right now.");
    public static readonly LocalText CoverBeingMadeInFolder = new(
        "지금 이 폴더 안의 파일로 썸네일을 만들고 있어요.", "A thumbnail is being made from a file in this folder right now.");
    public static readonly LocalText OldRecordsLeft = new(
        "그 이름을 쓰던 옛 파일의 썸네일이나 태그가 아직 남아 있어요. 다른 이름을 쓰거나, 그 썸네일을 먼저 정리해 주세요.",
        "Thumbnails or tags of an older file that had that name are still left. Use another name, or tidy those thumbnails first.");
    public static readonly LocalText ReplacedNotRecycled = new(
        "원래 있던 파일을 휴지통으로 보내지 못했어요. 아무것도 바꾸지 않았어요.",
        "The file that was already there couldn't be moved to the Recycle Bin. Nothing was changed.");
    public static readonly LocalText ReplacedButNotNamed = new(
        "원래 있던 파일은 휴지통으로 보냈는데 새 파일의 이름을 바꾸지 못했어요. 새 파일은 그 폴더에 ‘{0}’ 이름으로 있고, 원본도 그대로예요.",
        "The file that was already there went to the Recycle Bin, but the new file couldn't be given its name. It is in that folder under the name “{0}”, and the original is as it was.");
    public static readonly LocalText OriginalChanged = new(
        "복사는 다 됐는데 그사이 원본이 바뀌어서, 원본을 지우지 않았어요.",
        "It was copied whole, but the original changed meanwhile, so it was not deleted.");
    public static readonly LocalText OriginalNotDeleted = new(
        "복사는 다 됐는데 원본을 지우지 못해서, 원본이 원래 자리에 그대로 남아 있어요.",
        "It was copied whole, but the original couldn't be deleted and is still in its old place.");
    public static readonly LocalText ChangedSinceQueued = new(
        "대기열에 넣은 뒤에 파일이 바뀌어서 보내지 않았어요.", "This file changed after it was queued, so it was not sent.");
    public static readonly LocalText DriveNotConnected = new(
        "드라이브가 연결되어 있지 않아요. 다시 연결한 뒤 [이어서]를 눌러 주세요.",
        "A drive isn't connected. Connect it again and click [Go on].");
    public static readonly LocalText DriveUnclear = new(
        "같은 드라이브로 보이는 것이 둘 연결되어 있어서 어느 쪽인지 알 수 없어요. 아무것도 보내지 않았어요. 하나만 연결한 뒤 [이어서]를 눌러 주세요.",
        "Two connected drives look like the same drive, so it can't be told which one is meant. Nothing was sent. Leave only one connected and click [Go on].");
    public static readonly LocalText LeftUnfinished = new(
        "지난번에 끝내지 못한 작업이에요. [이어서]를 누르면 멈춘 곳부터 계속해요.",
        "Left unfinished the last time. Click [Go on] and it goes on from where it stopped.");
    public static readonly LocalText LostWhileSending = new(
        "이 파일을 보내는 중에 프로그램이 꺼졌어요. 원래 자리에는 이제 없으니, 보내던 폴더에서 확인해 주세요.",
        "The program stopped while this file was being sent. It is not in its old place any more: please look in the folder it was going to.");
    public static readonly LocalText CantTellCopy = new(
        "프로그램이 꺼졌다 켜진 뒤, 새 자리에 있는 파일이 복사해 둔 그 파일인지 확인하지 못했어요. 원본은 그대로 뒀어요. 두 파일을 직접 확인해 주세요.",
        "After the program stopped and started again, it could not be made sure that the file at the new place is the copy that was made. The original was left as it is. Please look at both files.");
    public static readonly LocalText NoFreeName = new("쓸 수 있는 이름을 찾지 못했어요.", "Couldn't find a name that can be used.");
    public static readonly LocalText WholeDrive = new("드라이브를 통째로 폴더처럼 보낼 수는 없어요.", "A whole drive can't be sent as a folder.");
    public static readonly LocalText IntoItself = new("폴더를 자기 안으로 보낼 수는 없어요.", "A folder can't be sent into itself.");
    public static readonly LocalText OwnRecordsFolder = new("앨범 플레이어가 기록을 보관하는 폴더예요.", "Album Player keeps its own records in this folder.");

    public static readonly LocalText LinkedFolder = new(
        "다른 폴더로 이어지는 연결 폴더예요. 따라가지 않고 그 자리에 둬요.",
        "This is a link to another folder. It isn't followed and stays where it is.");

    // The Recycle Bin
    public static readonly LocalText DifferentFile = new(
        "처음 본 파일과 달라 그대로 두었어요. 폴더를 새로 고친 뒤 파일을 확인해 주세요.",
        "The file has changed, so it was left in place. Refresh the folder and check the file.");
    public static readonly LocalText RestoreFailed = new(
        "휴지통에서 복원하지 못한 파일이 있어요", "Some files could not be restored from the Recycle Bin");
    public static readonly LocalText BinChanged = new(
        "휴지통에서 같은 파일을 찾지 못했어요. Windows 휴지통을 확인해 주세요.",
        "The original file could not be identified. Check the Windows Recycle Bin.");
    public static readonly LocalText BinBlocked = new(
        "원래 자리에 같은 이름이 있어요. 그 이름을 바꾼 뒤 다시 되돌릴 수 있어요.",
        "The original name is taken. Rename the other item before trying again.");
    public static readonly LocalText NoRecycleBinHere = new(
        "이 위치에서는 Windows 휴지통을 쓸 수 없어 원본을 그대로 두었어요. 편집한 결과는 새 파일로 저장할 수 있어요.",
        "The Windows Recycle Bin is unavailable here. The original was left in place. You can save edits as a new file.");
    public static readonly LocalText RecycleFailed = new(
        "원본 파일을 휴지통으로 보내지 못했어요.", "Could not move the original file to the Recycle Bin.");
    public static readonly LocalText NotDeletedAfterRestart = new(
        "지우려던 중에 프로그램이 꺼져서 이 파일은 지우지 않았어요.", "The program stopped before this file was deleted, so it was left as it is.");

    // Renaming
    public static readonly LocalText NameEmpty = new("이름을 입력해 주세요.", "Please type a name.");
    public static readonly LocalText NameBadChars = new("이름에는 \\ / : * ? \" < > | 를 쓸 수 없어요.", "A name can't contain \\ / : * ? \" < > |");
    public static readonly LocalText NameEndsBad = new("이름은 마침표나 빈칸으로 끝날 수 없어요.", "A name can't end with a dot or a space.");
    public static readonly LocalText AlreadyNamed = new("여기에 이미 ‘{0}’ 파일이 있어요.", "There is already a file named “{0}” here.");
    public static readonly LocalText AlreadyNamedEither = new("여기에 이미 ‘{0}’ 폴더나 파일이 있어요.", "There is already a folder or file named “{0}” here.");
    public static readonly LocalText FolderInUse = new(
        "이 폴더 안의 파일을 다른 프로그램이 쓰고 있어요. 그 프로그램을 닫고 다시 해 주세요.",
        "A file in this folder is in use by another program. Close that program and try again.");
    public static readonly LocalText FolderNotFound = new("폴더를 찾지 못했어요.", "The folder could not be found.");
    public static readonly LocalText OriginalMissing = new("원본 파일이 이 폴더에 없어요.", "The original is missing from this folder.");
    public static readonly LocalText DriveAway = new("이 파일이 있는 드라이브가 연결되어 있지 않아요.", "The drive with this file isn't connected.");

    /// <summary>"1.25 GB", "3.4 MB", "12 KB".</summary>
    public static string Bytes(long bytes) {
        var culture = CultureInfo.InvariantCulture;
        if (bytes >= 1024L * 1024 * 1024) return (bytes / 1073741824.0).ToString("0.##", culture) + " GB";
        if (bytes >= 1024 * 1024) return (bytes / 1048576.0).ToString("0.#", culture) + " MB";
        return Math.Max(bytes > 0 ? 1 : 0, (bytes + 1023) / 1024).ToString("N0", culture) + " KB";
    }
}
