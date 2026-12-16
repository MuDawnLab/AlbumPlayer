using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// The shapes of covers. A cover keeps the shape it was cut in, any shape from 1:5 to 5:1; the cells of the grid
/// have one shape the person picks, and a cover is fitted whole inside one, two or three of them. So changing the
/// cells never calls for making the covers again. (The old app's Covers.cs; three cells are new in GanJik.)
/// </summary>
public static class CoverShapes {
    /// <summary>The narrowest and widest shape a cover can be cut in.</summary>
    public const double Narrowest = 0.2, Widest = 5;

    public static double Limit(double aspect) => double.IsNaN(aspect) ? 1 : Math.Clamp(aspect, Narrowest, Widest);

    /// <summary>The shape that fills this many cells side by side exactly (3:4 cells, two of them: 3:2).</summary>
    public static double Cells(double cell, int count) => cell * Math.Clamp(count, 1, 3);

    /// <summary>How many cells side by side (1 to 3) come closest to a picture's shape: the n with the smallest
    /// |log(n·cell ÷ aspect)|, so being twice too wide weighs as much as being twice too narrow. The cells of the grid
    /// have no gap between them, so n cells are exactly n times as wide as one.</summary>
    public static int NearestCells(double cell, double aspect) {
        if (!(cell > 0) || !(aspect > 0) || double.IsInfinity(aspect)) return 1;
        int best = 1;
        double bestGap = double.MaxValue;
        for (int n = 1; n <= 3; n++) {
            double gap = Math.Abs(Math.Log(n * cell / aspect));
            if (gap < bestGap - 1e-12) { best = n; bestGap = gap; }
        }
        return best;
    }

    /// <summary>How much of a box a picture of this shape fills when fitted whole inside it (0..1).</summary>
    public static double Fill(double aspect, double box) => aspect <= 0 || box <= 0 ? 0 : aspect > box ? box / aspect : aspect / box;

    /// <summary>A shape as "16:9", "4:3", "1:1" when it is a common one, else as "1.85:1" / "1:2.10".</summary>
    public static string Name(double aspect) {
        if (!(aspect > 0) || double.IsInfinity(aspect)) return "";
        foreach (var (w, h) in Common)
            if (Math.Abs(aspect - w / (double)h) < 0.008 * aspect) return w + ":" + h;
        var culture = L.Culture;
        return aspect >= 1 ? aspect.ToString("0.##", culture) + ":1" : "1:" + (1 / aspect).ToString("0.##", culture);
    }

    static readonly (int W, int H)[] Common = [
        (9, 16), (3, 4), (4, 5), (2, 3), (1, 1), (9, 8), (5, 4), (4, 3), (3, 2), (16, 9), (21, 9), (1, 2), (2, 1), (9, 4), (27, 16), (3, 1), (27, 8),
    ];

    /// <summary>A shape typed as two numbers ("16" and "9", or "1920" and "1080"); 0 when they are not a shape.</summary>
    public static double FromNumbers(string? width, string? height) {
        if (!TryNumber(width, out double w) || !TryNumber(height, out double h) || w <= 0 || h <= 0) return 0;
        double aspect = w / h;
        return double.IsNaN(aspect) || double.IsInfinity(aspect) ? 0 : Limit(aspect);
    }

    static bool TryNumber(string? text, out double value) {
        text = (text ?? "").Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>The two numbers shown in the width : height boxes for a shape: the common name's when it has one,
    /// else the picture's own pixels made small ("1.85" and "1").</summary>
    public static (string Width, string Height) Numbers(double aspect) {
        foreach (var (w, h) in Common)
            if (Math.Abs(aspect - w / (double)h) < 0.008 * aspect) return (w.ToString(CultureInfo.InvariantCulture), h.ToString(CultureInfo.InvariantCulture));
        var culture = L.Culture;
        return aspect >= 1 ? (aspect.ToString("0.###", culture), "1") : ("1", (1 / aspect).ToString("0.###", culture));
    }
}

/// <summary>
/// What a cover is made of, in whole numbers that every maker uses alike: which part of the upright source is cut
/// (its middle, its size, its turn) and how big the result is. The still picture (drawn by our own code) and the
/// few seconds of video (cut by FFmpeg) are both made from this, so the first scene of the video sits exactly on
/// the still picture.
/// </summary>
public sealed record CoverPlan {
    /// <summary>The upright source, in pixels.</summary>
    public required int SourceWidth { get; init; }
    public required int SourceHeight { get; init; }
    /// <summary>The middle of the cut, in whole pixels of the source (the cut's sides are even, so its edges are
    /// whole pixels too; only the whole picture of an odd size has its middle on a half).</summary>
    public required double MiddleX { get; init; }
    public required double MiddleY { get; init; }
    /// <summary>The size of the cut in pixels of the source, measured along the turned frame. Even numbers.</summary>
    public required int CutWidth { get; init; }
    public required int CutHeight { get; init; }
    /// <summary>The person's turn in degrees, clockwise; the frame stays upright and the picture turns under it.</summary>
    public required double Turn { get; init; }
    /// <summary>The cover's own size (long side at most <see cref="CoverRecord.LongestSide"/>).</summary>
    public required int Width { get; init; }
    public required int Height { get; init; }

    /// <summary>Made by <see cref="Inside"/>: nothing of the cut is outside the picture.</summary>
    public bool Trimmed { get; init; }

    public bool Turned => Math.Abs(Turn % 360) > 0.0001;
    /// <summary>A quarter turn: what goes across in the cover goes down in the source.</summary>
    public bool Sideways => Math.Abs(Math.Abs(Turn) - 90) < 0.0001;
    /// <summary>The cut reaches past the picture somewhere (what is outside is black; see <see cref="Inside"/>).</summary>
    public bool Overhangs => Turned || MiddleX - CutWidth / 2.0 < -0.001 || MiddleY - CutHeight / 2.0 < -0.001 ||
        MiddleX + CutWidth / 2.0 > SourceWidth + 0.001 || MiddleY + CutHeight / 2.0 > SourceHeight + 0.001;

    /// <summary>The few seconds of video have even sides (the H.264 encoders ask for that).</summary>
    public (int Width, int Height) ClipSize => (Math.Max(2, Width / 2 * 2), Math.Max(2, Height / 2 * 2));

    /// <summary>
    /// From a cut given as parts of the source (see <see cref="CropFraction"/>) and a turn. The cover is never made
    /// bigger than what was cut, and never longer than <paramref name="longest"/> on its long side.
    /// </summary>
    public static CoverPlan From(int sourceWidth, int sourceHeight, CropFraction crop, double turn, int longest = CoverRecord.LongestSide) {
        sourceWidth = Math.Max(1, sourceWidth);
        sourceHeight = Math.Max(1, sourceHeight);
        if (crop.IsEmpty || double.IsNaN(crop.X + crop.Y + crop.Width + crop.Height)) crop = CropFraction.Whole;
        double w = crop.Width * sourceWidth, h = crop.Height * sourceHeight;
        int cutW = Math.Max(2, (int)Math.Round(w / 2) * 2), cutH = Math.Max(2, (int)Math.Round(h / 2) * 2);
        // The whole picture stays the whole picture (an odd side is not rounded away from it).
        turn = NormalTurn(turn);
        var (wholeW, wholeH) = Math.Abs(turn) == 90 ? (sourceHeight, sourceWidth) : (sourceWidth, sourceHeight);
        bool whole = turn % 90 == 0 && Math.Abs(w - wholeW) < 1e-6 && Math.Abs(h - wholeH) < 1e-6 &&
            Math.Abs(crop.X + crop.Width / 2 - 0.5) < 1e-9 && Math.Abs(crop.Y + crop.Height / 2 - 0.5) < 1e-9;
        if (whole) { cutW = wholeW; cutH = wholeH; }
        double mx = Math.Round((crop.X + crop.Width / 2) * sourceWidth), my = Math.Round((crop.Y + crop.Height / 2) * sourceHeight);
        if (whole) { mx = sourceWidth / 2.0; my = sourceHeight / 2.0; }
        double scale = Math.Min(1, longest / (double)Math.Max(cutW, cutH));
        int outW = Math.Max(1, (int)Math.Round(cutW * scale)), outH = Math.Max(1, (int)Math.Round(cutH * scale));
        return new CoverPlan {
            SourceWidth = sourceWidth, SourceHeight = sourceHeight, MiddleX = mx, MiddleY = my, CutWidth = cutW, CutHeight = cutH,
            Turn = turn, Width = outW, Height = outH,
        };
    }

    /// <summary>
    /// The same cut without what lies outside the picture: the part that picture and frame share, as big in the cover as
    /// it was there. What a cover's picture and its few seconds are made from; the frame itself is what the record keeps,
    /// so the cells it takes stay as they were made. Upright or in quarter turns only: at any other angle the cut stays
    /// whole.
    /// </summary>
    public CoverPlan Inside() {
        if (Trimmed || !CoverTrim.Box(0 - MiddleX, 0 - MiddleY, SourceWidth - MiddleX, SourceHeight - MiddleY, Turn, out double left, out double top, out double right, out double bottom)) return this;
        left = Math.Max(left, -CutWidth / 2.0); right = Math.Min(right, CutWidth / 2.0);
        top = Math.Max(top, -CutHeight / 2.0); bottom = Math.Min(bottom, CutHeight / 2.0);
        int wide = (int)Math.Round(right - left), tall = (int)Math.Round(bottom - top);
        if (wide < 1 || tall < 1 || wide >= CutWidth && tall >= CutHeight) return this;
        // The middle of what is left, turned back into the source.
        double x = (left + right) / 2, y = (top + bottom) / 2;
        (double dx, double dy) = !Turned ? (x, y) : !Sideways ? (-x, -y) : Turn > 0 ? (y, -x) : (-y, x);
        return this with {
            Trimmed = true, MiddleX = MiddleX + dx, MiddleY = MiddleY + dy, CutWidth = wide, CutHeight = tall,
            Width = Math.Max(1, (int)Math.Round(wide * (double)Width / CutWidth)), Height = Math.Max(1, (int)Math.Round(tall * (double)Height / CutHeight)),
        };
    }

    /// <summary>A turn as it is kept: -180..180, in tenths of a degree.</summary>
    public static double NormalTurn(double angle) {
        if (!double.IsFinite(angle)) return 0;
        angle %= 360;
        if (angle > 180) angle -= 360;
        if (angle < -180) angle += 360;
        return Math.Round(angle, 1);
    }

    /// <summary>The cut as parts of the source again (what is written in the record).</summary>
    public CropFraction Crop => new(
        (MiddleX - CutWidth / 2.0) / SourceWidth, (MiddleY - CutHeight / 2.0) / SourceHeight,
        CutWidth / (double)SourceWidth, CutHeight / (double)SourceHeight);
}
