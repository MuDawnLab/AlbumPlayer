namespace AlbumPlayer.Core;

/// <summary>The words of the file queue window, the same-name question, copy-or-move, renaming, the Recycle Bin and
/// the clipboard, as the screen says them. Korean first; the English follows it closely. Most are the old app's.</summary>
public static class WorkTexts {
    // ----- menu lines and keys -----
    public static readonly LocalText Cut = new("잘라내기", "Cut");
    public static readonly LocalText Copy = new("복사", "Copy");
    public static readonly LocalText Paste = new("붙여넣기", "Paste");
    public static readonly LocalText PasteInto = new("이 폴더에 붙여넣기", "Paste into this folder");
    public static readonly LocalText Rename = new("이름 바꾸기", "Rename");
    public static readonly LocalText DeleteFolder = new("삭제", "Delete");
    public static readonly LocalText DeleteFolders = new("폴더 {0:N0}개 삭제", "Delete {0:N0} folders");
    public static readonly LocalText FolderNotDeleted = new("폴더를 지우지 못했어요", "The folder could not be deleted");
    public static readonly LocalText RecycleOriginal = new("원본 파일 휴지통으로 보내기", "Move the original file to the Recycle Bin");
    public static readonly LocalText RecycleOriginals = new("원본 {0:N0}개 휴지통으로 보내기", "Move {0:N0} originals to the Recycle Bin");
    public static readonly LocalText CopyCover = new("썸네일 복사", "Copy the thumbnail");
    public static readonly LocalText CopyCoverForUpload = new("썸네일 올리기용 복사", "Copy thumbnail for upload");
    public static readonly LocalText CopyClip = new("움직이는 썸네일 복사", "Copy the moving thumbnail");
    public static readonly LocalText CopyClips = new("움직이는 썸네일 {0:N0}개 복사", "Copy {0:N0} moving thumbnails");
    public static readonly LocalText AboutCopyClip = new(
        "움직이는 몇 초를 MP4 파일로 복사해요. 소리는 없어요. 채팅창이나 폴더에서 Ctrl+V를 누르면 붙어요.",
        "Copies the few seconds that move as an MP4 file. It has no sound. Press Ctrl+V in a chat window or a folder to paste it.");
    public static readonly LocalText ClipFileGone = new("움직이는 썸네일 파일을 찾지 못했어요.", "The moving thumbnail's file could not be found.");
    // (The same two lines for a cover that has its picture at the original's size too: that picture is what is copied.)
    public static readonly LocalText AboutCopyCoverFull = new(
        "썸네일 그림을 JPG 파일로 복사해요. 채팅창이나 폴더에서 Ctrl+V를 누르면 붙어요. 원본 크기 그대로예요.",
        "Copies the thumbnail's picture as a JPG file. Press Ctrl+V in a chat window or a folder to paste it. It is at the original's own size.");
    public static readonly LocalText AboutCopyCoverForUploadFull = new(
        "사이트의 파일 고르는 창에서 Ctrl+V와 Enter를 누르면 이 그림이 바로 골라져요. 원본 크기 그대로예요.",
        "In a site's window for choosing a file, press Ctrl+V and Enter, and this picture is chosen at once. It is at the original's own size.");
    // (Said beside the menu while the line is the chosen one: CoverTexts.AboutDelete and the lines after it.)
    public static readonly LocalText AboutCopyCover = new(
        "썸네일 그림을 JPG 파일로 복사해요. 채팅창이나 폴더에서 Ctrl+V를 누르면 붙어요. 긴 쪽은 2,400픽셀까지예요. 원본 크기가 필요하면 [썸네일 새 파일로 저장(원본화질)]을 쓰세요.",
        "Copies the thumbnail's picture as a JPG file. Press Ctrl+V in a chat window or a folder to paste it. Its long side is 2,400 pixels at most. For the original's size, use [Save the thumbnail as a new file (original quality)].");
    public static readonly LocalText AboutCopyCoverForUpload = new(
        "사이트의 파일 고르는 창에서 Ctrl+V와 Enter를 누르면 이 그림이 바로 골라져요. 긴 쪽은 2,400픽셀까지예요.",
        "In a site's window for choosing a file, press Ctrl+V and Enter, and this picture is chosen at once. Its long side is 2,400 pixels at most.");
    public static readonly LocalText UndoMove = new("옮기기 되돌리기", "Undo the move");
    public static readonly LocalText FindOriginal = new("원본 다시 찾기", "Find the original again");
    public static readonly LocalText OpenQueue = new("대기열 열기", "Open the file queue");
    public static readonly LocalText ShowInExplorer = new("파일 탐색기에서 보기", "Show in File Explorer");

    // ----- the clipboard -----
    public static readonly LocalText Copied = new("복사했어요", "Copied");
    public static readonly LocalText CopiedBody = new("채팅창이나 폴더에서 Ctrl+V를 누르면 붙여 넣어져요.", "Press Ctrl+V in a chat window or a folder to paste.");
    public static readonly LocalText CutDone = new("잘라냈어요", "Cut");
    public static readonly LocalText CutBody = new("옮길 폴더에서 Ctrl+V를 누르면 그 폴더로 옮겨져요.", "Press Ctrl+V in the folder they should move to.");
    public static readonly LocalText UploadBody = new(
        "사이트에서 [파일 올리기]를 누르고, 뜨는 창에서 Ctrl+V와 Enter를 누르세요.",
        "On the site, press its upload button, then Ctrl+V and Enter in the window that opens.");
    public static readonly LocalText NothingToPasteHere = new("여기에는 붙여 넣을 수 없어요", "Nothing can be pasted here");
    public static readonly LocalText NothingToPasteHereBody = new("먼저 폴더를 열어 주세요. 모음은 폴더가 아니에요.", "Open a folder first. The collections aren't folders.");
    public static readonly LocalText CoverFileGone = new("썸네일 파일을 찾지 못했어요.", "The thumbnail's file could not be found.");
    public static readonly LocalText ClipboardBusy = new("클립보드를 쓸 수 없었어요. 다시 해 주세요.", "The clipboard could not be used. Please try again.");
    public static readonly LocalText CoverOnlyHere = new(
        "썸네일 모음에서는 썸네일을 복사해요. 썸네일은 원본을 따라서만 옮겨져요.",
        "In the thumbnail collection a thumbnail is copied. Thumbnails move only with their original.");

    // ----- getting ready, and what came of it -----
    public static readonly LocalText GettingReady = new("보낼 파일을 살펴보고 있어요…", "Getting the files ready…");
    public static readonly LocalText SomeRejected = new("일부는 보낼 수 없어요", "Some couldn’t be taken");
    public static readonly LocalText AndMore = new("외 {0:N0}개", "and {0:N0} more");
    public static readonly LocalText Moved = new("옮겼어요", "Moved");
    public static readonly LocalText MovedTo = new("{0:N0}개를 ‘{1}’ 폴더로 옮겼어요.", "Moved {0:N0} to “{1}”.");
    public static readonly LocalText CopiedTo = new("{0:N0}개를 ‘{1}’ 폴더로 복사했어요.", "Copied {0:N0} to “{1}”.");
    public static readonly LocalText CanUndo = new("Ctrl+Z를 누르면 되돌릴 수 있어요.", "You can undo with Ctrl+Z.");
    public static readonly LocalText SkippedSame = new("같은 이름이 있어서 {0:N0}개는 건너뛰었어요.", "{0:N0} were skipped because the same name was there.");
    public static readonly LocalText AlreadyHere = new("{0:N0}개는 이미 이 폴더에 있었어요.", "{0:N0} were already in this folder.");
    public static readonly LocalText NothingMoved = new("옮긴 파일이 없어요", "Nothing was moved");
    public static readonly LocalText SomeNotMoved = new("옮기지 못한 파일이 있어요", "Some files couldn’t be moved");
    public static readonly LocalText RestCancelled = new("나머지는 취소해서 원래 자리에 그대로 있어요.", "The rest was cancelled and is where it was.");
    public static readonly LocalText PutBack = new("되돌렸어요", "Put back");
    public static readonly LocalText PutBackBody = new("{0:N0}개를 원래 자리로 되돌렸어요.", "{0:N0} files were put back in their original place.");
    public static readonly LocalText SomeNotPutBack = new("되돌리지 못한 파일이 있어요", "Some files couldn’t be put back");
    public static readonly LocalText StillPuttingBack = new("아직 되돌리는 중이에요", "Still putting files back");
    public static readonly LocalText StillPuttingBackBody = new(
        "파일 대기열에 있는 되돌리기가 끝난 뒤에 Ctrl+Z를 다시 눌러 주세요.", "Press Ctrl+Z again when the one in the file queue has ended.");
    public static readonly LocalText NothingToUndo = new("되돌릴 것이 없어요", "There is nothing to undo");
    public static readonly LocalText UndoGivenUp = new("되돌리기를 그만뒀어요", "Putting back was called off");
    public static readonly LocalText UndoGivenUpBody = new("아무것도 되돌리지 않았어요. Ctrl+Z를 다시 누르면 되돌릴 수 있어요.", "Nothing was put back. Press Ctrl+Z again to put it back.");
    public static readonly LocalText UndoCancelled = new("되돌리기를 취소했어요", "Putting back was cancelled");
    public static readonly LocalText RestAgain = new("되돌리지 않은 나머지는 Ctrl+Z를 다시 누르면 되돌릴 수 있어요.", "Press Ctrl+Z again to put back the rest.");
    public static readonly LocalText RestLater = new("두 번 해도 되돌리지 못한 파일은 뒤로 미뤄 뒀어요. 다음 Ctrl+Z는 그 전에 옮긴 것부터 되돌려요.",
        "Files that could not be put back twice are kept for later. The next Ctrl+Z puts back what was moved before them.");
    public static readonly LocalText UndoHeld = new("썸네일을 만드는 중인 파일이 있어서 아직 되돌리지 않았어요", "Nothing was put back yet: a thumbnail is being made from one of the files");
    public static readonly LocalText UndoHeldBody = new("썸네일을 다 만든 뒤에 Ctrl+Z를 다시 눌러 주세요.", "Press Ctrl+Z again when the thumbnail is done.");
    public static readonly LocalText OriginalFolder = new("원래 폴더", "the original folder");
    public static readonly LocalText InQueue = new("파일 대기열에 넣었어요", "It is in the file queue");
    public static readonly LocalText InQueueBody = new(
        "파일 대기열 창에서 얼마나 보냈는지 볼 수 있고, 일시정지·취소·순서 바꾸기도 거기서 해요. 그 창을 닫아도 이 창 아래 줄의 [⇄ 대기열] 버튼을 누르면 다시 열려요.",
        "The file queue shows how far it is. You can pause there, cancel, or change the order. If you close that window, the [⇄ Queue] button in the bottom row of this window opens it again.");
    public static readonly LocalText StillSending = new("뒤에서 계속 보내고 있어요", "Still sending in the background");
    public static readonly LocalText StillSendingBody = new(
        "아래 줄의 [⇄ 대기열] 버튼이나 여기의 [대기열 열기]를 누르면 파일 대기열이 다시 열려요.",
        "The [⇄ Queue] button in the bottom row, or [Open the file queue] here, opens it again.");
    public static readonly LocalText Leftover = new("끝내지 못한 작업이 파일 대기열에 있어요", "Unfinished jobs are in the file queue");
    public static readonly LocalText LeftoverBody = new(
        "지난번에 보내던 작업 {0:N0}개가 멈춘 채 기다리고 있어요. [대기열 열기]를 누르면 파일 대기열이 열려요. [이어서]를 누르면 멈춘 곳부터 계속하고, [취소]를 누르면 그만둬요.",
        "{0:N0} jobs from the last time are waiting, paused. [Open the file queue] opens it: [Go on] continues one from where it stopped, [Cancel] drops it.");
    public static readonly LocalText NeedsLook = new("직접 확인할 파일이 있어요", "Some files need a look");
    public static readonly LocalText NeedsLookBody = new(
        "지난번에 프로그램이 꺼지면서 끝까지 확인하지 못한 파일이 {0:N0}개 있어요. 아무것도 지우지 않았어요. [대기열 열기]에서 볼 수 있어요.",
        "{0:N0} files could not be made sure about when the program stopped last time. Nothing was deleted. [Open the file queue] shows them.");
    public static readonly LocalText HeldByCover = new("지금 썸네일을 만드는 파일은 그대로 뒀어요", "Files a thumbnail is being made from were left as they are");

    // ----- dragging -----
    public static readonly LocalText DropAsk = new(
        "지금 놓으면 {0:N0}개를 ‘{1}’ 폴더로 복사할지 옮길지 물어봐요. Ctrl을 누른 채 놓으면 복사, Shift를 누른 채 놓으면 옮기기예요.",
        "Let go and you are asked whether to copy or move {0:N0} to “{1}”. Hold Ctrl to copy, Shift to move.");
    public static readonly LocalText DropCopyInto = new("놓으면 {0:N0}개가 ‘{1}’ 폴더로 복사돼요.", "Let go and {0:N0} are copied into the “{1}” folder.");
    public static readonly LocalText DropMoveInto = new("놓으면 {0:N0}개가 ‘{1}’ 폴더로 옮겨져요.", "Let go and {0:N0} move into the “{1}” folder.");
    public static readonly LocalText DropCopyHere = new("지금 놓으면 {0:N0}개를 ‘{1}’ 폴더로 복사해요.", "Let go to copy {0:N0} to “{1}”.");
    public static readonly LocalText DropMoveHere = new(
        "지금 놓으면 {0:N0}개를 ‘{1}’ 폴더로 옮겨요. Ctrl을 누른 채 놓으면 복사해요.", "Let go to move {0:N0} to “{1}”. Hold Ctrl to copy instead.");

    // (A folder from File Explorer.)
    public static readonly LocalText DropAdds = new("놓으면 ‘{0}’ 폴더가 [간직하기]에 추가돼요.", "Let go and the “{0}” folder is added to Album Player.");
    public static readonly LocalText DropTakesPlace = new("놓으면 목록에서 이 자리로 옮겨져요.", "Let go and it moves to this place in the list.");
    public static readonly LocalText DropAlreadyAdded = new("이미 [간직하기]에 추가한 폴더예요.", "This folder is already added to Album Player.");
    public static readonly LocalText DropOpens = new("놓으면 ‘{0}’ 폴더가 열려요.", "Let go and the “{0}” folder opens.");

    // ----- copy or move? -----
    public static readonly LocalText ChoiceTitle = new("복사할까요, 옮길까요?", "Copy or move?");
    public static readonly LocalText ChoiceLead = new("파일 {0:N0}개를 다른 드라이브의 ‘{1}’ 폴더로 보내요.", "{0:N0} files go to the “{1}” folder on another drive.");
    public static readonly LocalText ChoiceLines = new(
        "[복사]는 원본을 그 자리에 그대로 둬요.\n[옮기기]는 다 도착한 파일부터 원본을 지우고, 썸네일과 태그도 함께 따라가요.",
        "[Copy] leaves the originals where they are.\n[Move] deletes each original after it has arrived whole, and its thumbnails and tags go with it.");
    public static readonly LocalText ChoiceKeys = new(
        "Ctrl을 누른 채 놓으면 복사, Shift를 누른 채 놓으면 옮기기로 바로 넘어가요.", "Hold Ctrl while dropping to copy, or Shift to move, and this question is skipped.");
    public static readonly LocalText ChoiceRemember = new("다음부터 묻지 않고 이대로 해요", "Do the same next time, without asking");
    public static readonly LocalText ChoiceLater = new("나중에 설정 및 설명에서 바꿀 수 있어요.", "You can change this later in Settings & Guide.");
    public static readonly LocalText Move = new("옮기기", "Move");
    public static readonly LocalText Cancel = new("취소", "Cancel");

    // ----- a file with the same name -----
    public static readonly LocalText SameTitle = new("같은 이름의 파일이 있어요", "There is a file with the same name");
    public static readonly LocalText SameLead = new("‘{1}’ 폴더에 ‘{0}’ 파일이 이미 있어요.", "The “{1}” folder already has a file named “{0}”.");
    public static readonly LocalText SameCounter = new("같은 이름의 파일 {1:N0}개 중 {0:N0}번째", "{0:N0} of {1:N0} files with the same name");
    public static readonly LocalText SameMoving = new("옮기는 파일", "The file being moved");
    public static readonly LocalText SameCopying = new("복사하는 파일", "The file being copied");
    public static readonly LocalText SameExisting = new("기존 파일", "The existing file");
    public static readonly LocalText SameHint = new(
        "[…로 바꾸기]를 누르면 그 폴더에 있던 파일은 먼저 휴지통으로 가요. [둘 다 남기기]를 누르면 새로 들어오는 파일 이름 뒤에 번호가 붙어요.",
        "[Replace with …] sends the file that was in that folder to the Recycle Bin first. [Keep both] adds a number after the name of the incoming file.");
    public static readonly LocalText SameAll = new("나머지 {0:N0}개도 묻지 않고 똑같이 처리하기", "Do the same for the other {0:N0} too, without asking");
    public static readonly LocalText SameReplaceMoved = new("옮기는 파일로 바꾸기", "Replace with the moved file");
    public static readonly LocalText SameReplaceCopied = new("복사하는 파일로 바꾸기", "Replace with the copied file");
    public static readonly LocalText SameKeepExisting = new("기존 파일 유지", "Keep the existing file");
    public static readonly LocalText SameKeepBoth = new("둘 다 남기기", "Keep both");
    public static readonly LocalText SameIdentical = new(
        "똑같은 파일이에요. 어느 쪽을 남겨도 달라지는 건 없어요.", "These are exactly the same file. It makes no difference which one you keep.");
    public static readonly LocalText Size = new("크기", "Size");
    public static readonly LocalText Modified = new("수정한 날짜", "Date modified");
    public static readonly LocalText Resolution = new("해상도 (가로 × 세로)", "Resolution");
    public static readonly LocalText Length = new("길이", "Length");
    public static readonly LocalText Location = new("위치", "Location");
    public static readonly LocalText Larger = new("더 커요", "Larger");
    public static readonly LocalText Newer = new("더 최신이에요", "Newer");
    public static readonly LocalText Sharper = new("더 선명해요", "Sharper");
    public static readonly LocalText PictureLarge = new("누르면 크게 볼 수 있어요", "Click to see it large");
    public static readonly LocalText PictureLoading = new("불러오는 중…", "Loading…");
    public static readonly LocalText NoPicture = new("이 그림은 보여 줄 수 없어요.", "This picture can't be shown.");

    // ----- renaming -----
    public static readonly LocalText NewName = new("새 이름", "New name");
    public static readonly LocalText RenameFileHint = new("이 파일의 썸네일과 태그는 그대로 따라가요.", "This file's thumbnails and tags stay with it.");
    public static readonly LocalText RenameFolderHint = new(
        "안에 있는 파일과 썸네일의 연결은 그대로예요.", "The link between the files inside and their thumbnails stays as it is.");
    public static readonly LocalText RenamedDone = new("이름을 바꿨어요", "Renamed"), RenamedFromTo = new("‘{0}’ → ‘{1}’", "“{0}” → “{1}”");
    public static readonly LocalText CouldNotRename = new("이름을 바꾸지 못했어요", "Couldn’t rename it");

    // ----- the Recycle Bin -----
    public static readonly LocalText Recycled = new("휴지통으로 보냈어요 · {0}", "Moved to the Recycle Bin · {0}");
    public static readonly LocalText RecycledMany = new("원본 {0:N0}개를 휴지통으로 보냈어요", "Moved {0:N0} originals to the Recycle Bin");
    public static readonly LocalText RecycledBody = new("Windows 휴지통에서 복원하면 썸네일과 태그도 다시 붙어요.", "Restored from the Windows Recycle Bin, it has its thumbnails and tags again.");
    public static readonly LocalText NotRecycled = new("휴지통으로 보내지 못했어요", "Couldn't move it to the Recycle Bin");
    public static readonly LocalText RecycleAsk = new("원본 {0:N0}개를 휴지통으로 보낼까요?", "Move {0:N0} originals to the Recycle Bin?");
    public static readonly LocalText RecycleAskBody = new(
        "원본은 Windows 휴지통에서 복원할 수 있어요. 썸네일과 태그는 지우지 않아요. 복원하면 다시 붙어요.",
        "The originals can be restored from the Windows Recycle Bin. Their thumbnails and tags are not deleted. They are back when the originals are.");
    public static readonly LocalText RecycleYes = new("휴지통으로 보내기", "Move to the Recycle Bin");
    public static readonly LocalText RecycledCorner = new("Windows 휴지통에서 복원할 수 있어요", "You can restore it from the Windows Recycle Bin");

    // ----- emptying one drive's Windows Recycle Bin -----
    public static readonly LocalText EmptyBin = new("이 드라이브의 휴지통 비우기", "Empty this drive's Recycle Bin");
    public static readonly LocalText EmptyBinCount = new("이 드라이브의 휴지통 비우기 ({0:N0}개 · {1})", "Empty this drive's Recycle Bin ({0:N0} · {1})");
    public static readonly LocalText EmptyBinNone = new("이 드라이브의 휴지통 비우기 (비어 있음)", "Empty this drive's Recycle Bin (empty)");
    public static readonly LocalText EmptyBinAbout = new(
        "이 드라이브의 Windows 휴지통에 있는 파일을 영구 삭제해요. 지우면 되살릴 수 없어요. 누르면 Windows가 한 번 더 물어봐요. 다른 드라이브의 휴지통은 그대로예요.",
        "Deletes the files in this drive's Windows Recycle Bin for good. They can't be brought back. Windows asks once more first. Other drives' Recycle Bins stay as they are.");
    public static readonly LocalText BinEmptied = new("{0} 휴지통을 비웠어요 · {1:N0}개 · {2}", "Emptied the Recycle Bin of {0} · {1:N0} · {2}");
    public static readonly LocalText BinEmptiedPlain = new("{0} 휴지통을 비웠어요", "Emptied the Recycle Bin of {0}");
    public static readonly LocalText BinEmptiedBody = new("휴지통에 있던 원본의 썸네일과 태그는 그대로 남아요.", "The thumbnails and tags of the originals that were in it stay.");
    public static readonly LocalText BinPartly = new("{0} 휴지통을 다 비우지 못했어요 · {1:N0}개 남았어요", "Couldn't empty all of the Recycle Bin of {0} · {1:N0} left");
    public static readonly LocalText BinNotEmptied = new("휴지통을 비우지 못했어요", "Couldn't empty the Recycle Bin");

    // ----- finding an original again -----
    public static readonly LocalText ChooseOriginal = new("옮긴 원본 파일을 골라 주세요", "Choose the original file you moved");
    public static readonly LocalText OriginalFound = new("원본을 다시 이었어요", "The original is linked again");
    public static readonly LocalText NotTheOriginal = new("이 썸네일의 원본이 아니에요", "This is not the original of this thumbnail");
    public static readonly LocalText NotTheOriginalBody = new(
        "이 썸네일을 만들 때 쓴 사진이나 영상을 골라 주세요.", "Choose the photo or video you used when you made this thumbnail.");
    public static readonly LocalText LinkAnyway = new(
        "‘{0}’ 파일은 이 썸네일을 만든 파일과 조금 달라요. 그 뒤에 고친 파일일 수 있어요. 그래도 이 파일에 이을까요?",
        "The file “{0}” is a little different from the file this thumbnail was made from. It may have been edited since then. Connect this thumbnail to this file anyway?");
    public static readonly LocalText LinkYes = new("이 파일에 잇기", "Connect to this file");
    public static readonly LocalText OriginalsBack = new("원본 {0:N0}개를 다시 찾았어요", "{0:N0} originals were found again");

    // ----- the file queue window -----
    public static readonly LocalText QueueTitle = new("파일 대기열", "File queue");
    public static readonly LocalText QueueEmpty = new(
        "기다리는 작업이 없어요. 파일 옮기기·복사나 움짤·영상 자르기·자막·AI 작업을 시작하면 여기에 차례대로 보여요.",
        "Nothing is waiting. File moves/copies, GIFs, video cuts, subtitles, and AI jobs appear here in order when started.");
    public static readonly LocalText QueueSettings = new("대기열 설정", "Queue settings");
    public static readonly LocalText QueueAllDone = new("모두 끝났어요.", "Everything is done.");
    public static readonly LocalText QueueLeft = new("남은 용량 {0}", "{0} left");
    public static readonly LocalText QueueSendingOne = new("1개 보내는 중", "Sending 1");
    public static readonly LocalText QueueWaiting = new("{0:N0}개 대기", "{0:N0} waiting");
    public static readonly LocalText QueuePaused = new("{0:N0}개 일시정지", "{0:N0} paused");
    public static readonly LocalText PauseAll = new("모두 일시정지", "Pause all");
    public static readonly LocalText ResumeAll = new("모두 이어서", "Go on with all");
    public static readonly LocalText ClearFinished = new("끝난 작업 지우기", "Clear finished");
    public static readonly LocalText ClearFinishedTip = new(
        "끝난 작업을 이 목록에서만 지워요. 파일은 건드리지 않아요.", "Takes the jobs that have ended off this list. No file is touched.");
    public static readonly LocalText KindPutBack = new("되돌리기", "Put back");
    public static readonly LocalText FoldersCount = new("폴더 {0:N0}개", "{0:N0} folders");
    public static readonly LocalText FilesCount = new("파일 {0:N0}개", "{0:N0} files");
    public static readonly LocalText PlacesCount = new("폴더 {0:N0}곳", "{0:N0} folders");
    public static readonly LocalText StatePausing = new("멈추는 중…", "Pausing…");
    public static readonly LocalText StateCancelling = new("취소하는 중…", "Cancelling…");
    public static readonly LocalText StateChecking = new("확인하는 중", "Checking");
    public static readonly LocalText StateCooling = new("하드 식히는 중", "Cooling drive");
    public static readonly LocalText StateSending = new("보내는 중", "Sending");
    public static readonly LocalText StateWaiting = new("대기 중", "Waiting");
    public static readonly LocalText StatePaused = new("일시정지됨", "Paused");
    public static readonly LocalText StateDone = new("끝났어요", "Done");
    public static readonly LocalText StateDoneSomeLeft = new("끝났어요 · 안 된 파일 있음", "Done, with some left");
    public static readonly LocalText StateCancelled = new("취소했어요", "Cancelled");
    public static readonly LocalText DetailChecking = new("복사본이 원본과 똑같은지 확인하는 중 · {0}%", "Checking that the copy is the same as the original · {0}%");
    public static readonly LocalText DetailCoolingMeasured = new("하드를 식히고 있어요 · {0} 뒤에 이어서 해요 ({1:0}°C → {2:0}°C)", "Cooling the drive · resumes in {0} ({1:0}°C → {2:0}°C)");
    public static readonly LocalText DetailCoolingEstimated = new("하드를 식히고 있어요 · {0} 뒤에 이어서 해요 (어림 {1:0}°C → {2:0}°C)", "Cooling the drive · resumes in {0} (est. {1:0}°C → {2:0}°C)");
    public static readonly LocalText SkipCooling = new("바로 이어서", "Resume now");
    public static readonly LocalText SkipCoolingTip = new("식히기를 건너뛰고 다음 파일을 바로 보내요.", "Skips the rest and sends the next file right away.");
    public static readonly LocalText DetailNth = new("{1:N0}개 중 {0:N0}번째", "{0:N0} of {1:N0}");
    public static readonly LocalText PerSecond = new("/초", "/s");
    public static readonly LocalText SecondsLeft = new("약 {0:N0}초 남음", "about {0:N0} s left");
    public static readonly LocalText MinutesLeft = new("약 {0:N0}분 남음", "about {0:N0} min left");
    public static readonly LocalText HoursLeft = new("약 {0:N0}시간 {1:N0}분 남음", "about {0:N0} h {1:N0} min left");
    public static readonly LocalText WaitGoesOn = new("차례가 오면 {0}%부터 이어서 보내요.", "It goes on from {0}% when its turn comes.");
    public static readonly LocalText WaitCopy = new("차례가 오면 시작해요.", "It starts when its turn comes.");
    public static readonly LocalText WaitMove = new(
        "차례가 오면 시작해요. 다 도착한 파일부터 원본을 지워요.", "It starts when its turn comes. Each original is deleted after it has arrived whole.");
    public static readonly LocalText PausedAt = new(
        "{0}%에서 멈춰 뒀어요. [이어서]를 누르면 거기서부터 계속해요. 파일을 잡고 있지 않아서 드라이브를 안전하게 뺄 수 있어요.",
        "Stopped at {0}%. Click [Go on] and it goes on from there. Nothing is held open, so the drive can be removed safely.");
    public static readonly LocalText ToldPutBack = new("{0:N0}개 제자리로 돌려놓음", "{0:N0} put back");
    public static readonly LocalText ToldMoved = new("{0:N0}개 옮김", "{0:N0} moved");
    public static readonly LocalText ToldCopied = new("{0:N0}개 복사", "{0:N0} copied");
    public static readonly LocalText ToldSkipped = new("{0:N0}개 건너뜀", "{0:N0} skipped");
    public static readonly LocalText ToldNotDone = new("{0:N0}개 안 됨", "{0:N0} not done");
    public static readonly LocalText ToldLeft = new("{0:N0}개는 원래 자리에 그대로", "{0:N0} left where they were");
    public static readonly LocalText NothingChanged = new("아무것도 바꾸지 않았어요.", "Nothing was changed.");
    public static readonly LocalText TallyDone = new("끝남 {0:N0}", "{0:N0} done");
    public static readonly LocalText TallySending = new("보내는 중 1", "1 being sent");
    public static readonly LocalText TallyToGo = new("남음 {0:N0}", "{0:N0} to go");
    public static readonly LocalText TallyLeftAsWas = new("그대로 둠 {0:N0}", "{0:N0} left as they were");
    public static readonly LocalText TallyNotDone = new("안 됨 {0:N0}", "{0:N0} not done");
    public static readonly LocalText HideFiles = new("파일 목록 접기  ▴", "Hide the files  ▴");
    public static readonly LocalText ShowFiles = new("파일 목록 보기  ▾", "Show the files  ▾");
    public static readonly LocalText ShowFilesTip = new(
        "이 작업의 파일을 하나씩 보여 줘요. 어느 파일이 끝났고, 어느 파일을 보내는 중이고, 어느 파일이 기다리는지 볼 수 있어요.",
        "Shows every file of this job: which are done, which is being sent, which are waiting.");
    public static readonly LocalText Pause = new("일시정지", "Pause");
    public static readonly LocalText PauseTip = new(
        "이 작업을 그 자리에서 멈춰요. 보내던 파일을 놓아 두고, 나중에 같은 곳부터 이어서 보내요.",
        "Stops this job where it is. The file being sent is let go of, and it goes on from the same place later.");
    public static readonly LocalText GoOn = new("이어서", "Go on");
    public static readonly LocalText GoOnTip = new("이 작업을 다시 줄에 세워요. 차례가 오면 이어서 보내요.", "Puts this job back in line. It goes on when its turn comes.");
    public static readonly LocalText CancelTip = new(
        "이 작업을 그만둬요. 이미 보낸 파일은 그대로 두고, 나머지는 원래 자리에 남아요.",
        "Stops this job for good. Files already sent stay sent; the rest stay where they are.");
    public static readonly LocalText Earlier = new("한 칸 앞으로", "One place earlier");
    public static readonly LocalText Later = new("한 칸 뒤로", "One place later");
    public static readonly LocalText ToFront = new("맨 앞으로", "To the front");
    public static readonly LocalText ToFrontTip = new("지금 보내는 작업이 끝나면 바로 이 작업을 보내요.", "This job goes next, right after the one being sent now.");
    public static readonly LocalText ToCopy = new("복사로 바꾸기", "Change to copy");
    public static readonly LocalText ToCopyTip = new("원본을 그 자리에 그대로 둬요.", "The originals stay where they are.");
    public static readonly LocalText ToMove = new("옮기기로 바꾸기", "Change to move");
    public static readonly LocalText ToMoveTip = new(
        "다 도착한 파일부터 원본을 지우고, 썸네일과 태그도 함께 따라가요.", "Each original is deleted after it has arrived whole, and its thumbnails and tags go with it.");
    public static readonly LocalText SeeNotDone = new("안 된 파일 보기", "See what wasn't done");
    public static readonly LocalText HideList = new("목록 접기", "Hide the list");
    public static readonly LocalText OffList = new("목록에서 지우기", "Take off the list");
    public static readonly LocalText OffListTip = new("이 줄만 목록에서 지워요. 파일은 건드리지 않아요.", "Only this line goes away. No file is touched.");
    public static readonly LocalText RowNotDone = new("안 됨", "Not done");
    public static readonly LocalText RowNeedsLook = new("직접 확인", "Needs a look");
    public static readonly LocalText RowCopiedKept = new("복사됨 · 원본 남음", "Copied · original still there");
    public static readonly LocalText RowSkipped = new("건너뜀", "Skipped");
    public static readonly LocalText RowAlready = new("이미 있음", "Already there");
    public static readonly LocalText RowCopied = new("복사함", "Copied");
    public static readonly LocalText RowPutBack = new("돌려놓음", "Put back");
    public static readonly LocalText RowMoved = new("옮김", "Moved");
    public static readonly LocalText RowFolder = new("폴더", "folder");
    public static readonly LocalText RowChecking = new("확인 중 {0}%", "Checking {0}%");
    public static readonly LocalText RowPaused = new("멈춤 · {0}%", "Paused · {0}%");
    public static readonly LocalText RowWaiting = new("대기", "Waiting");
    public static readonly LocalText RowLeft = new("그대로 둠", "Left as it was");
    public static readonly LocalText NeedsPersonTitle = new("직접 확인해 주세요 ({0:N0})", "Please look at these ({0:N0})");
    public static readonly LocalText NeedsPersonHint = new(
        "아무것도 지우지 않았어요. 두 자리의 파일을 확인한 뒤 [확인했어요]를 누르면 이 줄이 사라져요.",
        "Nothing was deleted. Look at the file in both places, then click [I looked] and this line goes away.");
    public static readonly LocalText Looked = new("확인했어요", "I looked");

    // ----- Windows Share -----
    public static readonly LocalText ShareWindows = new("Windows 공유", "Windows Share");
    public static readonly LocalText AboutShareTile = new(
        "Windows 공유 창을 열어 고른 파일(썸네일이면 썸네일)을 다른 앱이나 기기로 보내요.",
        "Opens the Windows Share window to send the selected files (or thumbnails) to another app or device.");
    public static readonly LocalText AboutShareCover = new(
        "Windows 공유 창을 열어 이 썸네일을 다른 앱이나 기기로 보내요.",
        "Opens the Windows Share window to send this thumbnail to another app or device.");
    public static readonly LocalText AboutShareFile = new(
        "Windows 공유 창을 열어 이 파일을 다른 앱이나 기기로 보내요.",
        "Opens the Windows Share window to send this file to another app or device.");
    public static readonly LocalText ShareFailed = new("Windows 공유 창을 열지 못했어요", "Couldn't open the Windows Share window");
    public static readonly LocalText ShareEmpty = new("공유할 파일이 없어요", "No file to share");
    public static readonly LocalText ShareCountTitle = new("파일 {0:N0}개", "{0:N0} files");
}
