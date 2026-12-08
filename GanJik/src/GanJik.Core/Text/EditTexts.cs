namespace GanJik.Core;

/// <summary>Taking parts out of a video, keeping only a box of its picture, and joining videos (23).</summary>
public static class EditTexts {
    // ----- parts taken out -----
    public static readonly LocalText Remove = new("이 구간 빼기", "Take this part out");
    public static readonly LocalText RemoveTip = new(
        "정해 둔 구간을 새 파일에서 빼요. 재생바에 빨갛게 표시되고, 여러 곳을 뺄 수 있어요. 원본은 그대로예요.",
        "Takes the marked part out of the new file. It shows red on the playback bar, and more than one part can be taken out. The original stays as it is.");
    public static readonly LocalText Save = new("뺀 곳 없이 새 파일로", "New file without them");
    public static readonly LocalText SaveTip = new(
        "빨갛게 표시한 곳을 빼고, 남은 부분을 이어서 새 파일 하나로 만들어요. 원본은 그대로예요.",
        "Joins what is left without the red parts into one new file. The original stays as it is.");
    /// <summary>The command's name in the list of keys (the button's words are short).</summary>
    public static readonly LocalText SaveCommand = new("뺀 곳 없이 새 파일로 만들기", "Make a new file without the parts taken out");

    public static readonly LocalText BandTip = new("뺄 곳 {0} ~ {1} · 누르면 되돌려요", "Taken out: {0} to {1} · click to keep it");
    public static readonly LocalText BandStaysTip = new(
        "뺄 곳 {0} ~ {1} · 옅은 곳 {2}초는 화질 그대로 만들면 남아요 · 누르면 되돌려요",
        "Taken out: {0} to {1} · the pale {2} s stays when made with the quality as is · click to keep it");

    public static readonly LocalText Removed = new("뺄 곳으로 표시했어요 · {0} ~ {1} · 다 고르면 [뺀 곳 없이 새 파일로]{2}", "Marked to be taken out · {0} to {1} · when done, [New file without them]{2}");
    public static readonly LocalText Restored = new("되돌렸어요 · {0} ~ {1}은 새 파일에 남아요", "Kept after all · {0} to {1} stays in the new file");
    public static readonly LocalText NoneRemoved = new("뺄 곳이 없어요 · 구간을 정하고 [이 구간 빼기]를 눌러요", "Nothing is marked to be taken out · mark a part, then [Take this part out]");
    public static readonly LocalText NothingLeft = new("다 빼면 남는 곳이 없어요", "Nothing would be left");
    public static readonly LocalText Begun = new("뺀 곳 없이 새 파일로 만들고 있어요", "Making a new file without the parts taken out");

    // ----- a box of the picture (a video) -----
    public static readonly LocalText Box = new("이 네모만 새 파일로", "Keep only this box as a new file");
    /// <summary>What the button does, by ‘새 파일로 남긴 뒤 원본은?’ (<paramref name="toBin"/>: the original goes to the Recycle Bin at once).</summary>
    public static LocalText BoxTip(bool toBin) => toBin ? BoxTipBin : BoxTipKeep;
    static readonly LocalText BoxTipKeep = new(
        "네모 안만 남긴 새 동영상을 만들어요. 구간을 정해 두었으면 그 구간만 만들어요. 원본은 그대로예요. 화면을 다시 만들어서 시간이 걸려요.",
        "Makes a new video of what is inside the box, only of the part when one is set. The original stays as it is. The picture is made again, so it takes a while.");
    static readonly LocalText BoxTipBin = new(
        "네모 안만 남긴 새 동영상을 만들고, 원본은 휴지통으로 보내요. 새 파일이 원본 자리에 원본 이름으로 가요. Ctrl+Z로 되돌릴 수 있어요. 구간을 정해 두었으면 그 구간만 만들어요. 화면을 다시 만들어서 시간이 걸려요.",
        "Makes a new video of what is inside the box and sends the original to the Recycle Bin. The new file takes the original’s place and name. Ctrl+Z puts it back. Only the part is made when one is set. The picture is made again, so it takes a while.");
    public static readonly LocalText BoxBegun = new("네모 안만 새 파일로 만들고 있어요", "Making a new file of what is inside the box");
    /// <summary>The key's name in the list of keys: a photo's original is cut in place, a video's box goes into a new file.</summary>
    public static readonly LocalText BoxCommand = new("원본을 이 네모로 자르기 (동영상은 이 네모만 새 파일로)", "Crop the original to this box (a video: keep only this box as a new file)");

    // ----- while it is made, and after -----
    public static readonly LocalText Working = new("새 파일 만드는 중…", "Making a new file…");
    public static readonly LocalText WorkingShare = new("새 파일 만드는 중 · {0}%", "Making a new file · {0}%");
    public static readonly LocalText Job = new("‘{0}’에서 새 파일 만들기", "A new file from ‘{0}’");
    public static readonly LocalText Doing = new("새 파일 만드는 중", "Making a new file");

    public static readonly LocalText Made = new("뺀 곳 없이 새 파일로 만들었어요 · {0} ({1})", "Made a new file without the parts taken out · {0} ({1})");
    public static readonly LocalText MadeBox = new("네모 안만 새 파일로 만들었어요 · {0} ({1})", "Made a new file of what is inside the box · {0} ({1})");
    public static readonly LocalText Elsewhere = new(" · 그 폴더에 쓸 수 없어서 새 파일 모으는 폴더에 저장했어요", " · that folder can't be written to, so it went to the folder for new files");
    public static readonly LocalText Stayed = new(" · 화질 그대로라 뺀 곳 가운데 {0}초가 남았어요", " · {0} s of what was taken out stays (quality as is)");
    public static readonly LocalText DoExact = new("정확히 다시 만들기", "Make it exactly");
    public static readonly LocalText TooShortForCopy = new(
        "이 구간은 기준 장면(키프레임) 사이가 너무 짧아 ‘화질 그대로’로는 잘리지 않아요. ‘정확히’ 방식으로 다시 인코딩하면 이 구간을 깔끔하게 뺄 수 있어요.",
        "This part is too short between reference frames (keyframes) to cut with ‘Quality as is’. Re-encoding with ‘Exactly’ removes it cleanly.");
    public static readonly LocalText ProceedExact = new("정확히 자르기로 진행", "Cut with ‘Exactly’");
    public static readonly LocalText Failed = new("새 파일을 만들지 못했어요", "The new file could not be made");

    // ----- joining videos -----
    public static readonly LocalText Join = new("동영상 이어 붙이기", "Join the videos");
    public static readonly LocalText JoinTip = new(
        "고른 동영상을 바둑판 순서대로 이어서 새 파일 하나로 만들어요. 원본은 그대로예요.",
        "Joins the chosen videos into one new file, in the order of the grid. The originals stay as they are.");
    public static readonly LocalText JoinNeedTwo = new("이어 붙이려면 동영상을 두 개 이상 골라요", "Choose two or more videos to join them");
    public static readonly LocalText JoinRemakeTitle = new("화질 그대로는 이어 붙일 수 없어요", "These can't be joined with the quality as is");
    public static readonly LocalText JoinRemake = new(
        "형식이나 크기가 서로 달라서예요. 다시 만들면 시간이 걸리고 화질이 조금 변해요. 크기는 첫 동영상에 맞추고, 남는 곳은 검게 채워요. 원본은 그대로예요.",
        "They differ in format or size. Making them again takes a while and changes the quality a little. The size follows the first video, with black where the picture doesn't fill it. The originals stay as they are.");
    public static readonly LocalText JoinRemakeAction = new("다시 만들어 이어 붙이기", "Make them again and join");
    public static readonly LocalText JoinBegun = new("동영상 {0}개를 이어 붙이고 있어요", "Joining {0} videos");
    public static readonly LocalText JoinJob = new("동영상 {0}개 이어 붙이기", "Joining {0} videos");
    public static readonly LocalText JoinMade = new("이어 붙였어요 · {0} ({1})", "Joined · {0} ({1})");
    public static readonly LocalText JoinFailed = new("이어 붙이지 못했어요", "The videos could not be joined");

    // ----- picking several parts of one video to join (207-8) -----
    public static readonly LocalText Pick = new("이 구간 담기", "Add this part");
    public static readonly LocalText PickShort = new("담기", "Add");
    public static readonly LocalText PickTip = new(
        "지금 잡아 둔 구간을 목록에 담아 두고, 바로 다음 구간을 고를 수 있어요. 여러 구간을 담은 뒤 한 번에 이어 붙일 수 있어요.",
        "Adds this part to the list and clears the marks so you can set the next part right away, then join them all at once.");

    public static readonly LocalText PickedList = new("담은 구간 {0}개", "{0} parts");
    public static readonly LocalText PickedListOne = new("담은 구간 1개", "1 part");
    public static readonly LocalText PickedListShort = new("담음 {0}", "{0} kept");
    public static readonly LocalText PickedListTip = new(
        "담아 둔 구간 목록을 열어 시간과 길이를 보거나, 순서를 바꾸고 뺄 수 있어요.",
        "Open the list of added parts to view times and lengths, jump to a part, reorder, or remove.");

    public static readonly LocalText JoinPicked = new("이어서 새 파일로", "Join into a new file");
    public static readonly LocalText JoinPickedShort = new("이어 붙이기", "Join");
    static readonly LocalText JoinPickedTipCurBin = new(
        "담은 구간 {0}개와 지금 잡아 둔 구간까지 모두 {1}개를 순서대로 이어 붙여 새 동영상 파일 하나로 만들어요. 다 만들면 원본은 휴지통으로 보내고 새 파일이 원본 자리와 이름을 이어받아요 (Ctrl+Z로 되돌리기).",
        "Joins the {0} added part(s) plus the current part ({1} total) in order into one new video. The original then goes to the Recycle Bin and the new file takes its place (Ctrl+Z puts it back).");
    static readonly LocalText JoinPickedTipCurKeep = new(
        "담은 구간 {0}개와 지금 잡아 둔 구간까지 모두 {1}개를 순서대로 이어 붙여 새 동영상 파일 하나로 만들어요. 원본은 그대로예요.",
        "Joins the {0} added part(s) plus the current part ({1} total) in order into one new video. The original stays as it is.");
    static readonly LocalText JoinPickedTipBin = new(
        "담은 구간 {0}개를 순서대로 이어 붙여 새 동영상 파일 하나로 만들어요. 다 만들면 원본은 휴지통으로 보내고 새 파일이 원본 자리와 이름을 이어받아요 (Ctrl+Z로 되돌리기).",
        "Joins the {0} added part(s) in order into one new video. The original then goes to the Recycle Bin and the new file takes its place (Ctrl+Z puts it back).");
    static readonly LocalText JoinPickedTipKeep = new(
        "담은 구간 {0}개를 순서대로 이어 붙여 새 동영상 파일 하나로 만들어요. 원본은 그대로예요.",
        "Joins the {0} added part(s) in order into one new video. The original stays as it is.");

    public static LocalText JoinPickedTip(int count, bool withCurrent, bool toBin) => withCurrent
        ? LocalText.Bound(toBin ? JoinPickedTipCurBin : JoinPickedTipCurKeep, count, count + 1)
        : LocalText.Bound(toBin ? JoinPickedTipBin : JoinPickedTipKeep, count);

    public static readonly LocalText PickedAdded = new(
        "구간 {0}개째 담았어요 · {1} ~ {2} · 다음 구간을 고르거나 [이어서 새 파일로]를 눌러요",
        "Added part #{0} · {1}–{2} · set the next part or click [Join into a new file]");
    public static readonly LocalText PickedCleared = new("담은 구간을 모두 비웠어요", "Cleared all added parts");
    public static readonly LocalText PickedRemoved = new("담은 구간을 뺐어요 · 남은 {0}개", "Removed the part · {0} left");
    public static readonly LocalText PickedNone = new("담은 구간이 없어요", "No parts added");

    public static readonly LocalText PickedPopupTitle = new("담은 구간 {0}개 · 총 {1}", "{0} parts · total {1}");
    public static readonly LocalText PickedPopupTitleOne = new("담은 구간 1개 · 총 {0}", "1 part · total {0}");
    public static readonly LocalText PickedJumpTip = new("누르면 이 구간의 시작점으로 이동해요", "Click to jump to the start of this part");
    public static readonly LocalText PickedUpTip = new("위로 옮기기", "Move up");
    public static readonly LocalText PickedDownTip = new("아래로 옮기기", "Move down");
    public static readonly LocalText PickedRemoveTip = new("이 구간 빼기", "Remove this part");
    public static readonly LocalText PickedClearAll = new("모두 비우기", "Clear all");

    public static readonly LocalText PickedBegun = new("담은 구간 {0}개를 이어 붙이고 있어요", "Joining {0} parts into a new file");
    public static readonly LocalText PickedJob = new("‘{0}’ 구간 {1}개 이어 붙이기", "Join {1} parts of ‘{0}’");
    public static readonly LocalText PickedMade = new("담은 구간 {0}개를 이어 붙였어요 · {1} ({2})", "Joined {0} parts · {1} ({2})");
}
