using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

public sealed partial class ViewerEngine {
    IReadOnlyList<VideoMark> gaps = [];
    public event Action<string, DrawnArea?>? CropSaved;
    string RebuildTip => VideoOnScreen ? L.P(" · 영상을 다시 만드는 데 시간이 걸립니다.", " · Re-encoding the video takes time.") : "";

    bool thumbnailBox;
    void BeginEdges() {
        if (cover != null || !area.Available) return;
        if (area.Editing) { AreaEditing(false); return; }
        if (enlargedArea != null) ToggleAreaView();
        thumbnailBox = false;
        WholeBox();
        AreaEditing(true);
    }

    void RememberCrop() {
        if (index >= items.Count || area.Area == null || BoxIsWholePhoto) return;
        AreaEditing(false);
        CropSaved?.Invoke(items[index].Path, area.Area);
        if (enlargedArea == null) ToggleAreaView();
    }

    public void RestoreSelection(string path, DrawnArea? crop, IReadOnlyList<VideoMark>? marks) => session.Post(() => {
        if (index >= items.Count || items[index].Path != path || coverShown != null || cover != null) return;
        if (marks != null) { gaps = marks; dirty = true; }
        if (crop == null || !area.Available || area.Area != null || area.Editing || enlargedArea != null) return;
        area.Restore(crop);
        ToggleAreaView();
    });

    void DetectBars() {
        if (index >= items.Count) return;
        string path = items[index].Path;
        session.Command((error, result) => {
            if (error < 0 || RawFrame.From(result, positionMs) is not { } raw) return;
            _ = Task.Run(() => {
                var bounds = BlackBorders(raw);
                session.Post(() => {
                    if (index >= items.Count || items[index].Path != path || !area.Editing || bounds.IsEmpty) return;
                    area.SetLocked(false, AreaViewNow);
                    area.Restore(new DrawnArea(bounds, 0));
                    area.StartEditing();
                    dirty = true;
                    Publish();
                });
            });
        }, "screenshot-raw", "video", "bgra");
    }

    public static RectD BlackBorders(RawFrame frame) {
        int w = frame.Width, h = frame.Height;
        bool Dark(int x, int y) {
            int p = y * frame.Stride + x * 4;
            return frame.Data[p] <= 24 && frame.Data[p + 1] <= 24 && frame.Data[p + 2] <= 24;
        }
        int Count(bool rows, bool reverse) {
            int count = rows ? h : w, length = rows ? w : h;
            for (int n = 0; n < count; n++) {
                int bright = 0, at = reverse ? count - n - 1 : n;
                for (int i = 0; i < length; i++) {
                    if (!(rows ? Dark(i, at) : Dark(at, i)) && ++bright * 100 > length) return n;
                }
            }
            return count;
        }
        int left = Count(false, false), top = Count(true, false);
        int width = w - left - Count(false, true), height = h - top - Count(true, true);
        return width <= 0 || height <= 0 ? RectD.Empty : new RectD((double)left / w, (double)top / h, (double)width / w, (double)height / h);
    }

    public void PickCurrent() => session.Post(PickPart);

    void SelectRange(double begin, double end) {
        if (end - begin < PartGap) return;
        part.Restore(begin, end, false);
        ApplyPartLoop(false);
        dirty = true;
        Publish();
    }

    public void SetEdge(bool start, double? milliseconds, int steps = 0) => session.Post(() => {
        if (!part.Whole) return;
        double current = (start ? part.Start : part.End)!.Value;
        ChangeEdge(start, steps == 0 ? milliseconds ?? Here : current + steps * (frameMs > 0 ? frameMs : host.Settings().Get(AppSettings.SceneStep)), false);
    });

    void ChangeEdge(bool start, double ms, bool preview) {
        if (!part.Whole || !double.IsFinite(ms)) return;
        double from = part.Start!.Value, to = part.End!.Value;
        if (start) from = Math.Clamp(ms, 0, Math.Max(0, to - PartGap));
        else to = Math.Clamp(ms, Math.Min(durationMs, from + PartGap), durationMs);
        part.Restore(from, to, part.Repeat);
        if (preview) ShowPreview(start ? from : to);
        else {
            ApplyPartLoop(false);
            SeekTo(Math.Min(start ? from : to, Math.Max(0, durationMs - 1)));
        }
        dirty = true;
        Publish();
    }

    bool CatchMarker(PointD point) {
        if (!VideoOnScreen || layout.Track.Width <= 0 || durationMs <= 0) return false;
        double at = layout.TimeAt(point.X, durationMs);
        double dx = durationMs * scale / layout.Track.Width;
        if (part.Whole) {
            var first = Math.Abs(at - part.Start!.Value);
            var last = Math.Abs(at - part.End!.Value);
            if (Math.Min(first, last) <= dx * 7) {
                drag = first <= last ? Drag.StartHandle : Drag.EndHandle;
                return true;
            }
        }
        var match = gaps.Where(m => m.Kind == VideoMarkKind.Scene ? Math.Abs(m.Start - at) <= 4 * dx :
            at >= m.Start && at <= m.End).OrderBy(m => m.Kind == VideoMarkKind.Scene ? 0 :
                (m.Kind == VideoMarkKind.Black) == (point.Y > layout.TrackY) ? 1 : 2).FirstOrDefault();
        if (match == default || Math.Abs(point.Y - layout.TrackY) < 4 * scale) return false;
        if (match.Kind != VideoMarkKind.Scene) SelectRange(match.Start, match.End);
        SeekTo(match.Start);
        return true;
    }
}
