namespace AlbumPlayer.Core;

/// <summary>The words for cutting the original of a photo in place.</summary>
public static class PhotoCutTexts {
    public static readonly LocalText Button = new("원본을 이 네모로 자르기", "Crop the original to this box");
    public static readonly LocalText ButtonShort = new("원본 자르기", "Crop original");
    public static readonly LocalText Tip = new(
        "원본 사진을 네모 안만 남기고 그 자리에서 잘라요. 이름은 그대로고, 옛 사진은 휴지통으로 가요. Ctrl+Z로 되돌릴 수 있어요. JPG와 PNG만 돼요.",
        "Crops the original photo to what is inside the box, where it is. The name stays, and the old photo goes to the Recycle Bin. Ctrl+Z puts it back. JPG and PNG only.");

    // ----- only the box, as a new file (the original stays, or by the setting goes to the Recycle Bin) -----
    public static readonly LocalText NewFile = new("이 네모만 새 파일로", "Keep only this box as a new file");
    public static readonly LocalText NewFileShort = new("새 파일로", "New file");
    public static LocalText NewFileTip(bool toBin) => toBin ? NewFileTipBin : NewFileTipKeep;
    static readonly LocalText NewFileTipKeep = new(
        "네모 안만 새 사진 파일로 저장해요. 원본은 그대로예요. JPG와 PNG만 돼요.",
        "Saves what is inside the box as a new photo file. The original stays as it is. JPG and PNG only.");
    static readonly LocalText NewFileTipBin = new(
        "네모 안만 새 사진 파일로 저장하고, 원본은 휴지통으로 보내요. 새 파일이 원본 자리에 원본 이름으로 가요. Ctrl+Z로 되돌릴 수 있어요. JPG와 PNG만 돼요.",
        "Saves what is inside the box as a new photo file and sends the original to the Recycle Bin. The new file takes the original’s place and name. Ctrl+Z puts it back. JPG and PNG only.");
    public static readonly LocalText NewFileBegun = new("네모 안만 새 파일로 저장하고 있어요", "Saving what is inside the box as a new file");
    public static readonly LocalText NewFileWorking = new("새 파일 만드는 중…", "Making a new file…");
    public static readonly LocalText NewFileMade = new("이 네모만 새 파일로 저장했어요 · {0}", "Saved only this box as a new file · {0}");
    public static readonly LocalText NewFileFailed = new("새 파일을 만들지 못했어요. 원본은 그대로예요", "The new file couldn’t be made. The original is as it was");
    /// <summary>Said before the tip of either button while the box is the whole photo.</summary>
    public static readonly LocalText WholeFirst = new("네모가 사진 전체예요. 모서리나 변을 끌어 줄여 주세요", "The box covers the whole photo. Drag a corner or a side to make it smaller");

    // ----- the box's shape and size (a small window from the row under the box) -----
    public static readonly LocalText SizeTip = new("네모의 비율을 고르거나 가로·세로 픽셀을 숫자로 넣어요", "Choose the box’s shape, or type its width and height in pixels");
    public static readonly LocalText SizeTitle = new("네모 비율과 크기", "The box’s shape and size");
    public static readonly LocalText SizeRatio = new("비율", "Shape");
    public static readonly LocalText SizeOriginal = new("원래 비율", "As the photo");
    public static readonly LocalText SizeCell = new("지금 칸 모양", "Cell shape");
    public static readonly LocalText SizeCells = new("칸 {0}개", "{0} cells");
    public static readonly LocalText SizePixels = new("크기", "Size");
    public static readonly LocalText SizeWidth = new("가로", "Width");
    public static readonly LocalText SizeHeight = new("세로", "Height");
    public static readonly LocalText SizeRange = new("넣을 수 있는 크기: 가로 {0}–{1}, 세로 {2}–{3} px", "Can be: width {0}–{1}, height {2}–{3} px");
    public static readonly LocalText SizeKept = new("비율을 고정해 두면 한쪽만 넣어도 다른 쪽이 따라가요", "With a shape kept, the other side follows the one typed");

    public static readonly LocalText NoBox = new("먼저 남길 곳을 네모로 그려 주세요", "First draw a box around what to keep");
    public static readonly LocalText OnlyPhotos = new("원본 자르기는 사진만 돼요", "Only photos can be cut this way");
    public static readonly LocalText NotThisKind = new("{0} 사진은 아직 원본을 자를 수 없어요. JPG와 PNG만 돼요", "{0} photos can’t be cut yet. JPG and PNG only");
    public static readonly LocalText Moving = new("움직이는 사진은 아직 원본을 자를 수 없어요", "Moving pictures can’t be cut yet");
    public static readonly LocalText DeepPng = new("색이 16비트인 PNG는 아직 원본을 자를 수 없어요", "16-bit PNGs can’t be cut yet");
    public static readonly LocalText UnusualJpeg = new("이 JPG는 저장 방식이 드물어서 화질 그대로 자를 수 없어요", "This JPG is stored in an unusual way and can’t be cut without a loss");
    public static readonly LocalText ManyPictures = new("사진 여러 장이 한 파일에 들어 있어서 자르지 않았어요", "This file holds more than one picture, so it wasn’t cut");
    public static readonly LocalText Slanted = new(
        "비스듬히 돌린 채 그린 네모로는 자를 수 없어요. 돌린 각도를 0°, 90°, 180°, 270° 가운데 하나로 해 주세요",
        "A box drawn with the photo turned at a slant can’t be used. Turn it to 0°, 90°, 180° or 270°");
    public static readonly LocalText Whole = new("네모가 사진 전체라서 자를 곳이 없어요", "The box covers the whole photo, so there is nothing to cut");
    public static readonly LocalText Busy = new("이 사진으로 다른 작업을 하고 있어요. 끝나면 다시 해 주세요", "Something else is being done with this photo. Try again when it’s finished");
    public static readonly LocalText Unreadable = new("사진을 읽지 못해서 자르지 않았어요", "The photo couldn’t be read, so it wasn’t cut");
    public static readonly LocalText ChangedMeanwhile = new("자르는 동안 사진이 바뀌어서 원본을 바꾸지 않았어요", "The photo changed while it was being cut, so the original wasn’t changed");
    public static readonly LocalText TooBig = new("사진이 너무 커서 지금 남은 메모리로는 자를 수 없어요", "The photo is too large to cut with the memory free now");
    public static readonly LocalText NoJpegTool = new("JPG를 자르는 부품(turbojpeg.dll)이 없어서 자를 수 없어요", "The part that cuts JPGs (turbojpeg.dll) is missing");
    public static readonly LocalText BadCut = new("자른 사진을 다시 읽어 보니 맞지 않아서 원본을 바꾸지 않았어요", "The cut photo didn’t read back right, so the original wasn’t changed");
    public static readonly LocalText QueueBusy = new("파일을 옮기거나 복사하는 중이에요. 그게 끝난 뒤에 다시 해 주세요", "Files are being moved or copied. Try again when that’s finished");
    public static readonly LocalText Paused = new("대기열에서 멈췄어요", "it was paused in the queue");
    public static readonly LocalText Unsaved = new("자막을 고친 것이 저장되지 않아서 자르지 않았어요", "A subtitle change isn’t saved yet, so the photo wasn’t cut");

    public static readonly LocalText Begun = new("원본을 자르고 있어요", "Cutting the original");
    public static readonly LocalText Working = new("원본 자르는 중…", "Cutting the original…");
    /// <summary>What the queue window calls it.</summary>
    public static readonly LocalText Job = new("원본 자르기 · {0}", "Cutting the original · {0}");
    public static readonly LocalText Done = new("원본을 잘랐어요. 옛 사진은 휴지통에 있어요", "The original is cut. The old photo is in the Recycle Bin");
    public static readonly LocalText Widened = new(" · 화질을 지키려고 가장자리를 {0}px까지 더 남겼어요", " · to keep the quality, up to {0} px more of the edge was kept");
    public static readonly LocalText Failed = new("원본을 자르지 못했어요. 사진은 그대로예요", "The original couldn’t be cut. The photo is as it was");

    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText Undone = new("자르기 전으로 되돌렸어요. 자른 사진은 휴지통에 있어요", "Back as it was before the cut. The cut photo is in the Recycle Bin");
    public static readonly LocalText UndoChanged = new("그 뒤에 사진이 바뀌어서 되돌리지 않았어요", "The photo has changed since, so it wasn’t put back");
    public static readonly LocalText UndoGone = new("휴지통에서 옛 사진을 찾지 못해서 되돌리지 않았어요", "The old photo isn’t in the Recycle Bin any more, so it wasn’t put back");
    public static readonly LocalText UndoNothing = new("되돌릴 자르기가 없어요", "There is no cut to undo");
    public static readonly LocalText UndoHalf = new(
        "자른 사진은 휴지통으로 보냈지만 옛 사진을 꺼내지 못했어요. 두 사진 모두 휴지통에 있으니 휴지통에서 옛 사진을 복원해 주세요",
        "The cut photo went to the Recycle Bin, but the old one couldn’t be taken out. Both are in the Recycle Bin: restore the old one there");
}
