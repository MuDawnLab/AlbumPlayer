namespace AlbumPlayer.Core;

/// <summary>
/// How the picture file of a cover of the old app (LoveMyShelf) becomes a thumbnail's: which of its dots are picture, and
/// how big the frame is. The old app's file is the frame at the original's own size, black where the frame reaches past the
/// picture; empty rows above and below were left off when it was saved (empty columns were not, nor any rows of a cover that
/// was drawn on). A thumbnail holds only what is picture; at an angle the frame stays whole. (CoverImages.NativeCover and
/// VisibleRows; here CoverPlan.Inside and CoverTrim.)
/// </summary>
/// <param name="Frame">What the record keeps: the cut, the turn and the frame's size, as if the thumbnail had been made here.</param>
/// <param name="Source">The dots of the file that are used.</param>
/// <param name="Width">The thumbnail's picture.</param>
/// <param name="PadTop">Black rows put back above the picture, and (Padded) how tall it is with them: a turned cover whose empty rows were left off.</param>
public sealed record OldCoverCut(CoverPlan Frame, (int X, int Y, int Width, int Height) Source, int Width, int Height, int PadTop, int Padded) {
    /// <param name="nativeWidth">How wide the file is at the original's own size, when this one was made bigger (upscaled); 0: as it is.</param>
    /// <param name="sourceWidth">The original's size, when it is known (0: worked out from the file).</param>
    public static OldCoverCut Of(int fileWidth, int fileHeight, CropFraction crop, double turn, double aspect, int nativeWidth = 0, int sourceWidth = 0, int sourceHeight = 0, int longest = CoverRecord.LongestSide) {
        turn = CoverPlan.NormalTurn(turn);
        if (!(aspect > 0)) aspect = fileHeight > 0 ? fileWidth / (double)fileHeight : 1;
        // (The old app's own rule for "still has the frame's whole shape".)
        bool whole = fileWidth < 1 || Math.Abs(fileHeight / (double)fileWidth - 1 / aspect) <= 0.012 / aspect;
        double frameWidth = fileWidth, frameHeight = whole ? fileHeight : fileWidth / aspect;
        double native = nativeWidth > 0 ? nativeWidth : fileWidth, shrink = fileWidth > 0 ? native / fileWidth : 1;
        int guessW = Math.Max(1, (int)Math.Round(native / crop.Width)), guessH = Math.Max(1, (int)Math.Round(frameHeight * shrink / crop.Height));
        var frame = CoverPlan.From(guessW, guessH, crop, turn, longest);
        if (sourceWidth > 0 && sourceHeight > 0) {
            var known = CoverPlan.From(sourceWidth, sourceHeight, crop, turn, longest);
            // (What is known of the original is used when it fits, or when the file is only a small copy.)
            if (Math.Abs(known.Width / (double)known.Height - aspect) <= 0.02 * aspect && known.Width >= frame.Width - 4) frame = known;
        }
        var trim = CoverTrim.Of(crop, turn, frame.Width, frame.Height);
        bool angled = trim == null && Math.Abs(turn) > 0.0001 && Math.Abs(Math.Abs(turn) - 90) > 0.0001 && Math.Abs(Math.Abs(turn) - 180) > 0.0001;
        var (top, bottom) = whole ? (0.0, 1.0) : Rows(crop, turn, aspect);
        (int X, int Y, int Width, int Height) source = (0, 0, fileWidth, fileHeight);
        if (trim != null) {
            double perRow = fileHeight / Math.Max(1e-9, bottom - top);
            // (Beside black a dot is left off: a JPEG has some of it in the picture's own edge.)
            int left = trim.Inside.X <= 1e-9 ? 0 : (int)Math.Ceiling(trim.Inside.X * fileWidth - 1e-6) + 1;
            int right = trim.Inside.Right >= 1 - 1e-9 ? fileWidth : (int)Math.Floor(trim.Inside.Right * fileWidth + 1e-6) - 1;
            int up = trim.Inside.Y <= top + 0.5 / perRow ? 0 : (int)Math.Ceiling((trim.Inside.Y - top) * perRow - 1e-6) + 1;
            int down = trim.Inside.Bottom >= bottom - 0.5 / perRow ? fileHeight : (int)Math.Floor((trim.Inside.Bottom - top) * perRow + 1e-6) - 1;
            left = Math.Clamp(left, 0, Math.Max(0, fileWidth - 1));
            up = Math.Clamp(up, 0, Math.Max(0, fileHeight - 1));
            source = (left, up, Math.Max(1, Math.Clamp(right, 0, fileWidth) - left), Math.Max(1, Math.Clamp(down, 0, fileHeight) - up));
        }
        double scale = Math.Min(1, longest / Math.Max(1, Math.Max(frameWidth, frameHeight)));
        int width = Math.Max(1, (int)Math.Round(source.Width * scale)), height = Math.Max(1, (int)Math.Round(source.Height * scale));
        if (!angled || whole) return new OldCoverCut(frame, source, width, height, 0, height);
        int padded = Math.Max(height, (int)Math.Round(frameHeight * scale));
        return new OldCoverCut(frame, source, width, height, Math.Clamp((int)Math.Round(top * frameHeight * scale), 0, padded - height), padded);
    }

    /// <summary>Which part of the frame's height holds picture (0..1): what the old app kept of the rows.</summary>
    public static (double Top, double Bottom) Rows(CropFraction crop, double turn, double aspect) {
        // The picture and the frame in units of the frame's height, the frame's middle at 0.
        double h = 1 / crop.Height, w = aspect / crop.Width;   // the source's height and width
        double x0 = -(crop.X + crop.Width / 2) * w, y0 = -(crop.Y + crop.Height / 2) * h;
        double a = turn * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        var shape = new List<PointD>(8);
        foreach (var (x, y) in new[] { (x0, y0), (x0 + w, y0), (x0 + w, y0 + h), (x0, y0 + h) }) shape.Add(new PointD(x * c - y * s, x * s + y * c));
        // Cut off at the frame's four sides.
        shape = Cut(shape, p => p.X + aspect / 2);
        shape = Cut(shape, p => aspect / 2 - p.X);
        shape = Cut(shape, p => p.Y + 0.5);
        shape = Cut(shape, p => 0.5 - p.Y);
        if (shape.Count == 0) return (0, 1);
        double top = Math.Max(0, shape.Min(p => p.Y) + 0.5), bottom = Math.Min(1, shape.Max(p => p.Y) + 0.5);
        return bottom - top < 1e-6 ? (0, 1) : (top, bottom);
    }

    // The part of a shape where this is not negative.
    static List<PointD> Cut(List<PointD> shape, Func<PointD, double> inside) {
        var kept = new List<PointD>(shape.Count + 2);
        for (int i = 0; i < shape.Count; i++) {
            PointD from = shape[i], to = shape[(i + 1) % shape.Count];
            double f = inside(from), t = inside(to);
            if (f >= 0) kept.Add(from);
            if (f >= 0 != t >= 0) kept.Add(new PointD(from.X + (to.X - from.X) * f / (f - t), from.Y + (to.Y - from.Y) * f / (f - t)));
        }
        return kept;
    }
}
