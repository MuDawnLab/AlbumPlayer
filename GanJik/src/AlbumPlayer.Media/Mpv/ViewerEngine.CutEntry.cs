using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// The scissors in the bar: the way in to cutting that can be seen, where cutting was found only by a right-click or a
// key. On a video it is [Set a part]: a click marks the part's start, a click marks its end (the part repeats), and
// the bottom row then has [Throw this part away] and [Keep only this part as a new file]; a click once more starts a
// new part, Esc stops. On a photo it is [Crop to a box]: it starts and stops the box, whose own row has [Keep only
// this box as a new file] and [Crop the original to this box] (P), so the scissors never change an original by
// themselves.
public sealed partial class ViewerEngine {
    enum CutWay { None, Thumbnail, Video, Photo }

    CutWay CutWayNow() {
        if (index >= items.Count || cover != null) return CutWay.None;
        var item = items[index];
        if (coverShown != null) return CutWay.Thumbnail;
        if (FileKinds.IsVideo(item.Path)) return CutWay.Video;
        if (item.Kind == MediaKind.Photo) return CutWay.Photo;
        return CutWay.None;
    }

    bool CutCanNow => loaded && !failed && CutWayNow() switch { CutWay.Video => Motion, CutWay.Photo => area.Available, _ => false };

    // Why the scissors can't do anything yet: the file could not be opened, or it is still opening (a video not playing yet, a photo
    // whose box can't be drawn yet). Said by the tip and by a click, which used to say nothing.
    string? CutNotNow() {
        if (failed) return CutTexts.EntryTipFailed.Now;
        bool opening = CutWayNow() switch {
            CutWay.Video => !loaded || !Motion,
            CutWay.Photo => !loaded || !area.Available,
            _ => false,
        };
        return opening ? CutTexts.EntryTipOpening.Now : null;
    }

    // The part that was last sent to be cut from this file: pressed again, the scissors start a new part instead of cutting it once more.
    (string Path, double Start, double End)? partSent;

    bool PartWasSent => partSent is { } sent && part.Start is { } start && part.End is { } end && index < items.Count
        && PathText.Same(sent.Path, items[index].Path) && sent.Start == start && sent.End == end;

    // What the scissors are called: [Crop to a box] on a photo, [Set a part] on anything else.
    bool IsPhotoCut => index < items.Count && items[index].Kind == MediaKind.Photo && coverShown == null;
    string CutLabel() => IsPhotoCut ? CutTexts.EntryPhoto.Now : CutTexts.Entry.Now;
    string CutKeyNow() => IsPhotoCut ? "" : partCycleKey;

    string CutTipNow() => CutNotNow() ?? CutWayNow() switch {
        CutWay.Video => L.P("지금부터 끝까지 선택합니다. 시작과 끝 손잡이를 끌어 구간을 바꿀 수 있습니다.", "Select from here to the end, then drag either handle to adjust.") + KeyNote("partCycle"),
        CutWay.Photo => area.Editing ? CutTexts.EntryTipDrawing.Now : CutTexts.EntryTipPhoto.Now,
        CutWay.Thumbnail => CutTexts.EntryTipThumbnail.Now,
        _ => CutTexts.EntryTipNone.Now,
    };

    void CutEntry() {
        if (CutNotNow() is { } why) { Note(why); return; }
        switch (CutWayNow()) {
            case CutWay.Video when Motion: {
                if (!part.Whole && durationMs >= PartGap)
                    SelectRange(Math.Min(Here, durationMs - PartGap), durationMs);
                AskAt(ViewerAsk.PartTimes, layout.Of(OsdHit.Cut));
                return;
            }
            case CutWay.Photo when area.Available:
                BeginEdges();
                return;
            case CutWay.Thumbnail: Note(CutTexts.EntryTipThumbnail.Now); return;
            case CutWay.None: Note(CutTexts.EntryTipNone.Now); return;
        }
    }
}
