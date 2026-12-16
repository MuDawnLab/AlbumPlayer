namespace AlbumPlayer.Core;

/// <summary>The words for a new file taking its original's place, the original going to the Recycle Bin.</summary>
public static class ReplaceTexts {
    // The button on the notice of a new file made from an original.
    public static readonly LocalText ToBin = new("원본을 휴지통으로", "Original to Recycle Bin");
    public static readonly LocalText ToBinTip = new(
        "원본은 휴지통으로 보내고, 이 새 파일을 원본 자리에 원본 이름으로 옮겨요. 썸네일과 태그도 따라가요. Ctrl+Z로 되돌릴 수 있어요.",
        "Sends the original to the Recycle Bin and moves this new file to the original’s place, under its name. Thumbnails and tags go with it. Ctrl+Z puts it back.");

    public static readonly LocalText Working = new("원본 자리에 저장하는 중…", "Saving in the original’s place…");
    /// <summary>What the queue window calls it.</summary>
    public static readonly LocalText Job = new("원본 자리에 저장 · {0}", "Saving in the original’s place · {0}");
    public static readonly LocalText Done = new("원본 자리에 저장했어요. 옛 파일은 휴지통에 있어요", "Saved in the original’s place. The old file is in the Recycle Bin");
    public static readonly LocalText Failed = new("원본 교체를 마치지 못했습니다. 원래 폴더와 휴지통을 확인하세요.", "Replacement failed. Check the original folder and the Recycle Bin.");
    public static readonly LocalText OtherName = new("같은 이름의 파일이 있어 편집본을 다른 이름으로 저장했습니다. 원본은 휴지통에서 확인하세요. 편집본 위치는 {0}입니다.", "The name was taken. Check the Recycle Bin for the original. The edited file was saved as {0}.");
    public static readonly LocalText CheckArrival = new("편집본을 확인할 수 없어 되돌리기를 중단했습니다. 휴지통과 다음 위치를 확인하세요. {0}", "The edited file could not be verified. Undo is unavailable. Check the Recycle Bin and {0}.");
    public static readonly LocalText NoBin = new("이 드라이브에는 휴지통이 없어서 원본은 그대로 두었어요", "This drive has no Recycle Bin, so the original was left as it is");
    public static readonly LocalText NoBinKept = new(
        "이 드라이브에는 휴지통이 없어서 원본은 그대로 두고 새 파일로 저장했어요",
        "This drive has no Recycle Bin, so the original was left as it is and a new file was saved");
    public static readonly LocalText KeptAsNew = new("원본은 그대로 두고 새 파일로 저장했어요", "The original was left as it is and a new file was saved");
    public static readonly LocalText OriginalGone = new("원본을 찾지 못했어요", "The original couldn’t be found");
    public static readonly LocalText MadeGone = new("새 파일을 찾지 못했어요", "The new file couldn’t be found");
    public static readonly LocalText Busy = new("이 파일로 다른 작업을 하고 있어요. 끝나면 다시 해 주세요", "Something else is being done with this file. Try again when it’s finished");
    public static readonly LocalText ChangedMeanwhile = new("그사이 원본이 바뀌어서 원본을 바꾸지 않았어요", "The original changed meanwhile, so it wasn’t replaced");
    public static readonly LocalText Unsaved = new("자막을 고친 것이 저장되지 않아서 원본을 바꾸지 않았어요", "A subtitle change isn’t saved yet, so the original wasn’t replaced");
    public static readonly LocalText KeptBeside = new(
        "원본을 휴지통으로 보내지 못해서 새 파일은 원본 옆에 ‘{0}’(으)로 두었어요. 원본은 그대로예요",
        "The original couldn’t go to the Recycle Bin, so the new file is beside it as ‘{0}’. The original is as it was");

    public static readonly LocalText Undone = new("원래대로 되돌렸어요. 새 파일은 휴지통에 있어요", "Put back as it was. The new file is in the Recycle Bin");
    public static readonly LocalText UndoChanged = new("그 뒤에 파일이 바뀌어서 되돌리지 않았어요", "The file has changed since, so it wasn’t put back");
    public static readonly LocalText UndoGone = new("휴지통에서 옛 파일을 찾지 못해서 되돌리지 않았어요", "The old file isn’t in the Recycle Bin any more, so it wasn’t put back");
    public static readonly LocalText UndoHalf = new(
        "새 파일은 휴지통으로 보냈지만 옛 파일을 꺼내지 못했어요. 두 파일 모두 휴지통에 있으니 휴지통에서 옛 파일을 복원해 주세요",
        "The new file went to the Recycle Bin, but the old one couldn’t be taken out. Both are in the Recycle Bin: restore the old one there");
}
