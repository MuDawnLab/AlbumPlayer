namespace AlbumPlayer.Core;

/// <summary>The words for a part of a video in the large view: kept as a new video file, or thrown away.</summary>
public static class CutTexts {
    // [Keep only this part as a new file]: the part set, saved as a new video file.
    public static readonly LocalText Button = new("이 구간만 새 파일로", "Keep only this part as a new file");
    public static readonly LocalText ButtonShort = new("새 파일로", "New file");
    /// <summary>What it does to the original, by the setting ‘새 파일로 남긴 뒤 원본은?’ (true: it goes to the Recycle Bin).</summary>
    public static LocalText KeepPartTip(bool toBin) => toBin
        ? new("이 구간만 새 동영상 파일로 저장해요. 원본은 휴지통으로 보내고 새 파일이 원본 자리와 이름을 이어받아요. 되돌릴 수 있어요 (Ctrl+Z).",
            "Saves only this part as a new video file. The original goes to the Recycle Bin and the new file takes its place and name. Ctrl+Z puts it back.")
        : new("이 구간만 새 동영상 파일로 저장해요. 원본은 그대로예요.", "Saves only this part as a new video file. The original stays as it is.");

    // [Throw this part away]: the video without the part, by the setting ‘필요 없는 구간을 버린 뒤 원본은?’ in the original's place
    // (the old file to the Recycle Bin).
    public static readonly LocalText Discard = new("이 구간 버리기", "Throw this part away");
    public static LocalText DropLabel(bool replace) => replace
        ? new("이 구간 빼고 원본 교체", "Remove part and replace original")
        : new("이 구간 빼고 새 파일로", "Save without this part");
    public static LocalText KeepLabel(bool replace) => replace
        ? new("이 구간만 남기고 원본 교체", "Keep only this part and replace original")
        : Button;
    public static readonly LocalText DiscardShort = new("버리기", "Throw away");
    public static LocalText DiscardTip(bool toBin) => toBin
        ? new("이 구간을 뺀 동영상을 원본 자리에 저장하고 옛 파일은 휴지통으로 보내요. 되돌릴 수 있어요 (Ctrl+Z).",
            "Saves the video without this part in the original’s place and sends the old file to the Recycle Bin. Ctrl+Z puts it back.")
        : new("이 구간을 뺀 동영상을 새 파일로 저장해요. 원본은 그대로예요.", "Saves the video without this part as a new file. The original stays as it is.");

    static readonly LocalText HowSetNoKey = new(
        "아래 줄에서 [구간]을 누르고 시작과 끝 손잡이를 끌어 주세요.",
        "Click [Selection] in the bottom row and drag the handles.");
    static readonly LocalText HowSetWithKey = new(
        "아래 줄의 [구간]을 누르고 손잡이를 끌거나, {0} 키를 시작과 끝에서 한 번씩 누르세요.",
        "Click [Selection] and drag the handles, or press {0} at each end.");

    // The controls window's tips: with how a part is set, with the key the part has now ({0}).
    static LocalText HowSet(string key) => key.Length == 0 ? HowSetNoKey : LocalText.Bound(HowSetWithKey, key);
    public static LocalText TipWith(bool toBin, string key) => LocalText.Combine(KeepPartTip(toBin), HowSet(key));
    public static LocalText DiscardTipWith(bool toBin, string key) => LocalText.Combine(DiscardTip(toBin), HowSet(key));

    // The scissors in the bar of the large view: on a video [Selection] marks the part's
    // start, then its end; on a photo [Crop edges] puts the box on it. The tips are one short line.
    public static readonly LocalText Entry = new("구간", "Selection");
    public static readonly LocalText EntryPhoto = new("가장자리 자르기", "Crop edges");
    public static readonly LocalText EntryTipStart = new("구간 설정: 누르면 지금이 시작이에요. 끝낼 곳에서 한 번 더 눌러요", "Set a part: click to start it here, then again where it ends");
    public static readonly LocalText EntryTipEnd = new("누르면 지금이 구간의 끝이에요 · Esc로 그만두기", "Click to end the part here · Esc to stop");
    public static readonly LocalText EntryTipAgain = new("누르면 여기서 새 구간을 시작해요 · Esc로 그만두기", "Click to start a new part here · Esc to stop");
    public static readonly LocalText AlreadySent = new("이 구간은 이미 보냈어요", "This part was already sent");
    public static readonly LocalText EntryTipPhoto = new("가장자리 자르기 · 모서리나 변을 끌어 남길 부분을 정하세요.", "Crop edges: fit the box around what to keep");
    public static readonly LocalText EntryTipDrawing = new("가장자리 자르기 그만두기", "Stop · under the box, [Save a copy] or [Crop original]");
    public static readonly LocalText EntryTipNone = new("동영상이나 사진을 열고 다시 시도해 주세요.", "Open a video or photo to use this feature.");
    public static readonly LocalText EntryTipThumbnail = new("원본을 열었을 때 할 수 있어요", "It can be done when the original is open");
    public static readonly LocalText EntryTipFailed = new("이 파일은 열지 못해서 자를 수 없어요", "This file couldn't be opened, so it can't be cut");
    public static readonly LocalText EntryTipOpening = new("파일을 여는 중이에요 · 다 열리면 할 수 있어요", "The file is opening · it can be done once it is open");
    // A part on something shown in the original's place (a file made from it, a thumbnail): the times would be that file's, not the original's.
    public static readonly LocalText PartOnOriginal = new("구간은 원본을 열었을 때 정할 수 있어요", "A part can be set when the original is open");
    public static readonly LocalText EntryStarted = new("구간 시작 {0} · 끝낼 곳에서 [구간]을 한 번 더", "Part starts at {0} · [Selection] again where it ends");
    public static readonly LocalText EntryEnded = new("{0}~{1} 구간 · [이 구간 버리기]·[이 구간만 새 파일로]·[이 구간 담기] · Esc로 그만두기", "{0}–{1} · [Throw this part away], [Keep only this part as a new file], or [Add this part] below · Esc to stop");
    public static readonly LocalText EntryDraw = new("영역을 남길 곳에 맞춘 다음, 영역 밑에서 [복사본으로 저장]이나 [원본 자르기]를 눌러요", "Fit the box around what to keep, then click [Save a copy] or [Crop original] under it");
    public static readonly LocalText PartIsAll = new("구간이 영상 전체예요", "The part is the whole video");
    public static readonly LocalText PartNotEnded = new("구간의 끝을 정하면 누를 수 있어요", "Set where the part ends first");

    public static readonly LocalText OnlyVideos = new("구간은 동영상에만 정할 수 있어요", "Parts are only for videos");
    public static readonly LocalText Begun = new("이 구간만 새 파일로 저장하고 있어요", "Saving only this part as a new file");
    public static readonly LocalText DiscardBegun = new("이 구간을 버리고 있어요", "Throwing this part away");
    public static readonly LocalText Working = new("구간 저장하는 중…", "Saving the part…");
    public static readonly LocalText WorkingShare = new("구간 저장하는 중 · {0}%", "Saving the part · {0}%");
    public static readonly LocalText Job = new("‘{0}’ 구간만 새 파일로", "Only a part of ‘{0}’ as a new file");
    public static readonly LocalText Doing = new("구간 저장하는 중", "Saving a part");

    // After it is made: the name, then where it really begins and ends.
    public static readonly LocalText Made = new("이 구간만 새 파일로 저장했어요 · {0} ({1} ~ {2})", "Only this part is saved as a new file · {0} ({1} to {2})");
    public static readonly LocalText MadeElsewhere = new("그 폴더에 쓸 수 없어서 여기에 저장했어요 · {0} ({1} ~ {2})", "That folder can't be written to, so the part was saved here · {0} ({1} to {2})");
    // [Throw this part away], made: in the original's place, or as a new file (the setting, or why it could not take the place).
    public static readonly LocalText Discarded = new("구간을 버리고 원본 자리에 저장했어요. 옛 파일은 휴지통에 있어요 · {0} ({1})", "The part is thrown away and the video saved in the original’s place. The old file is in the Recycle Bin · {0} ({1})");
    public static readonly LocalText DiscardedNew = new("구간을 뺀 동영상을 새 파일로 저장했어요 · {0} ({1})", "The video without the part is saved as a new file · {0} ({1})");
    public static readonly LocalText PulledBack = new(" · 시작이 {0}초 앞으로 당겨졌어요", " · the start came {0} s earlier");
    // What is on for new videos (settings 'Save new files'), said after a making button's tip.
    public static readonly LocalText OnNow = new("켜짐: {0}", "On: {0}");
    public static readonly LocalText OnEven = new("소리 고르게", "even sound");
    public static readonly LocalText OnQuiet = new("잡음 줄이기", "less noise");
    public static readonly LocalText OnBurn = new("자막 넣기", "subtitles drawn in");
    public static readonly LocalText BurnSlower = new(" · 자막을 그려 넣느라 조금 더 걸려요", " · drawing the subtitles in takes a little longer");
    public static readonly LocalText BurnLeft = new(" · 자막은 그려 넣지 못했어요", " · the subtitles couldn't be drawn in");
    public static readonly LocalText SubtitlesLeft = new(" · 자막은 이 형식에 넣을 수 없어서 뺐어요", " · the subtitles can't go into this kind of file, so they were left out");
    // Quick and exact could not be done for this video on this PC, so it was made again whole (one line on the notice).
    public static readonly LocalText FellBack = new(" · 이 영상은 '빠르고 정확하게'로 자를 수 없어서 '정확히'로 만들었어요", " · this video couldn't be cut 'Quick and exact', so it was made 'Exactly'");

    // Quality as is can't be done for this file: why, in plain words, and one button that makes it again exactly.
    public static readonly LocalText CantCopy = new("이 동영상은 형식 때문에 화질 그대로는 자를 수 없어요.", "This video's format doesn't let it be cut with the quality as is.");
    public static readonly LocalText DoExact = new("정확히 자르기", "Cut exactly");

    public static readonly LocalText Failed = new("구간을 저장하지 못했어요", "The part could not be saved");
    public static readonly LocalText NoEncoder = new("이 컴퓨터에서 동영상을 다시 만들 수 없었어요", "The video could not be made again on this computer");
    public static readonly LocalText Unreadable = new("이 동영상을 읽지 못했어요", "This video could not be read");
}
