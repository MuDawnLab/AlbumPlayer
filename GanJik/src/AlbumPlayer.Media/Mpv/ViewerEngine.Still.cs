using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media.Mpv;

// The thumbnail first: while the original of a video opened from one of its thumbnails is being opened (a drive that
// was asleep can take seconds), the thumbnail's own picture, which is on C:, shows in the very place its part of the
// scene will be, and the original takes over there at that scene. What showed before (black around it) is as it was.
//
// Only where nothing can move or change color at the switch: the video opens at the thumbnail's scene (so its first scene is the one
// the thumbnail was cut from: hr-seek=yes), and the thumbnail has no adjustments, no spots and no turn, is cut from inside the scene,
// and nothing else is put on the view (no zoom, no turn, no look). Otherwise everything is as before. The still picture, not the few
// seconds that move: those would be ahead of the scene the original starts at.
//
// The place: where mpv draws the video in the window, worked out as mpv does it (video/out/aspect.c, mp_get_src_dst_rects with nothing
// zoomed, moved or turned, mpv v0.42.0: the same float sums and the same cutting to whole dots), from the size the records know, and
// from the real size once mpv says it (video-params, before the first scene). The thumbnail's part of it follows from the cut. Put
// again when the window's size changes; taken away the moment the first scene is up, when the file fails, or when another comes.
//
// The bar, the title bar and the words drawn on the video stay on top of it: mpv draws a picture put with overlay-add over everything
// drawn with osd-overlay (sub/osd_state.h, mp_osdtype: EXTERNAL2 after EXTERNAL, v0.42.0), so the picture is left clear (see-through)
// wherever one of them lies, and made clear there before they are sent (Draw: StillBefore, then the words, then StillAfter).
public sealed partial class ViewerEngine {
    // mpv draws what overlay-add puts in the order of the numbers: the small picture above the bar (PreviewId) comes over this one.
    const string StillId = "0", PreviewId = "1";
    // A picture bigger than this on its long side is made smaller before it is handed over (the place is never bigger than the screen).
    const int StillLongest = 3840;

    // What is shown, the picture (BGRA, opaque) and its size, where it was put last ("": not put), and for which file (-1: none).
    SceneStill? stillOf;
    byte[]? stillPixels;
    int stillWidth, stillHeight, stillStride;
    string stillPlaced = "";
    long stillFor = -1;
    // Where the picture is clear (window dots), where it is to be clear once what comes is sent, and what was drawn last.
    RectD[] stillClear = [], stillNext = [];
    OsdFrame? drawn;

    /// <summary>A file is being opened (worker, from Load, after what a thumbnail puts on it is in): its thumbnail's picture comes up
    /// in its place when it can (read from C: behind).</summary>
    void StillBegin(ViewerItem item, double? opensAt) {
        StillOff();
        if (coverShown != null || madeShown != null || item.Kind != MediaKind.Video || opensAt is not { } at || item.StartMs is not { } start || Math.Abs(at - start) > 0.5) return;
        if (!FullAdjust.IsIdentity || Spots.Shows || turn != 0 || pose != ViewPose.Plain || hidden) return;
        if (host.StillOf(item) is not { } still) return;
        long mine = serial;
        stillFor = mine;
        stillOf = still;
        var box = StillBox(still);
        Task.Run(() => {
            byte[]? pixels = null;
            int width = 0, height = 0, stride = 0;
            try {
                using var read = SKBitmap.Decode(still.File);
                if (read != null && read.Width > 0 && read.Height > 0) {
                    // As big as its place now (or, not known yet, its own size up to the screen's): mpv draws it there dot for dot.
                    double shrink = box.W > 0 ? Math.Min(1, Math.Min(box.W / (double)read.Width, box.H / (double)read.Height))
                        : Math.Min(1, StillLongest / (double)Math.Max(read.Width, read.Height));
                    var info = new SKImageInfo(Math.Max(1, (int)Math.Round(read.Width * shrink)), Math.Max(1, (int)Math.Round(read.Height * shrink)), SKColorType.Bgra8888, SKAlphaType.Premul);
                    using var made = info.Width == read.Width && info.Height == read.Height ? read.Copy(SKColorType.Bgra8888) : read.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    if (made != null) {
                        pixels = made.GetPixelSpan().ToArray();
                        (width, height, stride) = (made.Width, made.Height, made.RowBytes);
                    }
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException) { pixels = null; }
            session.Post(() => {
                if (stillFor != mine || mine != serial || firstScene || failed || pixels == null) return;
                (stillPixels, stillWidth, stillHeight, stillStride) = (pixels, width, height, stride);
                stillClear = stillNext = drawn is { } frame ? Clear(frame) : [];
                PlaceStill();
            });
        });
    }

    /// <summary>Takes the thumbnail's picture away (its file's first scene is up, it failed, or another file comes; worker).</summary>
    void StillOff() {
        stillFor = -1;
        stillOf = null;
        stillPixels = null;
        stillClear = stillNext = [];
        if (stillPlaced.Length == 0) return;
        stillPlaced = "";
        session.Command("overlay-remove", StillId);
    }

    /// <summary>Puts the picture where its part of the scene is now (again, when the window's size or what mpv says of the video changed).</summary>
    unsafe void PlaceStill() {
        if (stillPixels is not { } pixels || stillOf is not { } still || stillFor != serial || firstScene) return;
        var box = StillBox(still);
        if (box.W < 2 || box.H < 2) return;
        string where = string.Create(Inv, $"{box.X},{box.Y},{box.W},{box.H}") + string.Concat(stillClear.Select(r => string.Create(Inv, $";{r.X},{r.Y},{r.Width},{r.Height}")));
        if (where == stillPlaced) return;
        stillPlaced = where;
        // (mpv copies the dots when the command runs: they are kept until its answer has come.)
        byte* block = (byte*)NativeMemory.Alloc((nuint)pixels.Length);
        pixels.AsSpan().CopyTo(new Span<byte>(block, pixels.Length));
        // Clear (no color, see-through) where the bar, the title bar and the words lie, one dot wider (mpv smooths the picture when it
        // draws it bigger or smaller).
        double sx = stillWidth / (double)box.W, sy = stillHeight / (double)box.H;
        foreach (var hole in stillClear) {
            int x0 = Math.Clamp((int)Math.Floor((hole.Left - box.X) * sx) - 1, 0, stillWidth), x1 = Math.Clamp((int)Math.Ceiling((hole.Right - box.X) * sx) + 1, 0, stillWidth);
            int y0 = Math.Clamp((int)Math.Floor((hole.Top - box.Y) * sy) - 1, 0, stillHeight), y1 = Math.Clamp((int)Math.Ceiling((hole.Bottom - box.Y) * sy) + 1, 0, stillHeight);
            if (x1 <= x0 || y1 <= y0) continue;
            for (int y = y0; y < y1; y++) new Span<byte>(block + (long)y * stillStride + x0 * 4, (x1 - x0) * 4).Clear();
        }
        ulong number = ++overlayNumber;
        overlayBlocks[number] = (nint)block;
        session.Command((_, _) => { if (overlayBlocks.Remove(number, out nint kept)) NativeMemory.Free((void*)kept); },
            "overlay-add", StillId, box.X.ToString(Inv), box.Y.ToString(Inv), "&" + ((ulong)block).ToString(Inv), "0", "bgra",
            stillWidth.ToString(Inv), stillHeight.ToString(Inv), stillStride.ToString(Inv), box.W.ToString(Inv), box.H.ToString(Inv));
    }

    /// <summary>Before the bar, the title bar and the words on the video change (Draw, worker): the picture is made clear where both what
    /// is drawn now and what comes lie, before it comes. Returns whether to make it clear only where what came lies, once that is sent.</summary>
    bool StillBefore(OsdFrame frame) {
        drawn = frame;
        if (stillFor != serial || stillOf == null || firstScene) return false;
        stillNext = Clear(frame);
        if (stillNext.SequenceEqual(stillClear)) return false;
        if (stillPlaced.Length == 0) { stillClear = stillNext; return false; }
        stillClear = Tidy(stillClear.Concat(stillNext));
        PlaceStill();
        return true;
    }

    /// <summary>What came is sent: the picture is clear only where it lies (worker).</summary>
    void StillAfter() {
        if (stillNext.SequenceEqual(stillClear)) return;
        stillClear = stillNext;
        PlaceStill();
    }

    // Where the things drawn on the video lie, in whole window dots (rounded outward).
    static RectD[] Clear(OsdFrame frame) => Tidy(frame.Parts().Where(r => !r.IsEmpty)
        .Select(r => new RectD(Math.Floor(r.Left), Math.Floor(r.Top), Math.Ceiling(r.Right) - Math.Floor(r.Left), Math.Ceiling(r.Bottom) - Math.Floor(r.Top))));

    // Each place once, and none that lies inside another.
    static RectD[] Tidy(IEnumerable<RectD> places) {
        var all = places.Distinct().ToList();
        return all.Where((r, i) => !all.Where((o, j) => j != i).Any(o => o.Left <= r.Left && o.Top <= r.Top && o.Right >= r.Right && o.Bottom >= r.Bottom)).ToArray();
    }

    // Where mpv will draw the thumbnail's part of the scene in the window (in its dots); empty while the window's size is not known.
    (int X, int Y, int W, int H) StillBox(SceneStill still) {
        int windowW = (int)size.Width, windowH = (int)size.Height;
        // The video's size as shown: what mpv said of it, else what the records know.
        int shownW = pixelWidth > 0 ? (int)pixelWidth : still.Width, shownH = pixelHeight > 0 ? (int)pixelHeight : still.Height;
        if (windowW <= 0 || windowH <= 0 || shownW <= 0 || shownH <= 0) return default;
        // calc_margin: the strip under the picture (video-margin-ratio-bottom, a float in mpv), in whole dots.
        int bottom = Math.Clamp((int)((float)(Band / size.Height) * windowH), 0, windowH);
        if (bottom >= windowH) bottom = Math.Max(0, windowH - 1);
        int roomW = windowW, roomH = windowH - bottom;
        // aspect_calc_panscan (no panscan, not unscaled, the monitor's dots square).
        int fitW = roomW, fitH = (int)((float)roomW / shownW * shownH / 1.0);
        if (fitH > roomH || fitH < shownH) {
            int tryW = (int)((float)roomH / shownH * shownW * 1.0);
            if (tryW <= roomW) { fitH = roomH; fitW = tryW; }
        }
        // src_dst_split_scaling (no zoom, no pan, scale 1, in the middle).
        int left = (int)((roomW - fitW) * 0.5f), top = (int)((roomH - fitH) * 0.5f);
        var cut = still.Crop;
        int x0 = (int)Math.Round(left + cut.X * fitW), y0 = (int)Math.Round(top + cut.Y * fitH);
        int x1 = (int)Math.Round(left + (cut.X + cut.Width) * fitW), y1 = (int)Math.Round(top + (cut.Y + cut.Height) * fitH);
        return (x0, y0, x1 - x0, y1 - y0);
    }
}
