namespace AlbumPlayer.Core;

/// <summary>
/// Which part of a cover's frame is picture, worked out from what its record keeps (the cut, the turn and the frame's
/// size): no original is read and no pixels are inspected. Current covers store only the cropped region; legacy covers
/// saved before has the rest in its file too, black: its file is as big as the frame, which is how it is told from a
/// new one, and only this part of it is shown (the file itself is left as it is).
/// </summary>
/// <param name="Width">The frame's size in the cover's dots: how big the file of a cover saved before is.</param>
/// <param name="Inside">The picture's part of the frame, in parts of it (0..1).</param>
public sealed record CoverTrim(int Width, int Height, RectD Inside) {
    /// <summary>The picture's own shape, width over height.</summary>
    public double Aspect => Inside.Width * Width / (Inside.Height * Height);

    /// <summary>Null: all of the frame is picture (or it was turned to an angle, where the black corners stay).</summary>
    public static CoverTrim? Of(CoverRecord cover) => Of(cover.Crop, cover.Rotation, cover.Width, cover.Height);

    public static CoverTrim? Of(CropFraction crop, double turn, int width, int height) {
        if (width < 1 || height < 1 || crop.IsEmpty) return null;
        // (The usual cover: upright and not past any edge of its picture.)
        if (turn == 0 && crop.X >= 0 && crop.Y >= 0 && crop.X + crop.Width <= 1 && crop.Y + crop.Height <= 1) return null;
        // The source, in the cover's dots, around the middle of the frame.
        turn = CoverPlan.NormalTurn(turn);
        bool sideways = Math.Abs(Math.Abs(turn) - 90) < 0.0001;
        double wide = width / crop.Width, tall = height / crop.Height;
        double x = (crop.X + crop.Width / 2) * wide, y = (crop.Y + crop.Height / 2) * tall;
        if (!Box(-x, -y, wide - x, tall - y, turn, out double left, out double top, out double right, out double bottom)) return null;
        left += width / 2.0; right += width / 2.0; top += height / 2.0; bottom += height / 2.0;
        // Less than a dot is no black. (Sideways the frame's size, which is in whole dots, is all that says how big the
        // source was: what comes of that rounding is not taken for black either.)
        double least = sideways ? 1.5 : 1 - 1e-6;
        if (left < least) left = 0;
        if (top < least) top = 0;
        if (right > width - least) right = width;
        if (bottom > height - least) bottom = height;
        if (right - left < 1 || bottom - top < 1 || left <= 0 && top <= 0 && right >= width && bottom >= height) return null;
        return new CoverTrim(width, height, new RectD(left / width, top / height, (right - left) / width, (bottom - top) / height));
    }

    /// <summary>A box around a middle after the person's turn (clockwise). False at an angle, where it is no box any more.</summary>
    internal static bool Box(double x0, double y0, double x1, double y1, double turn, out double left, out double top, out double right, out double bottom) {
        double angle = Math.Abs(turn);
        (left, top, right, bottom) = angle < 0.0001 ? (x0, y0, x1, y1)
            : Math.Abs(angle - 180) < 0.0001 ? (-x1, -y1, -x0, -y0)
            : turn > 0 ? (-y1, x0, -y0, x1) : (y0, -x1, y1, -x0);
        return angle < 0.0001 || Math.Abs(angle - 90) < 0.0001 || Math.Abs(angle - 180) < 0.0001;
    }

    /// <summary>A picture file of this size has the black in it (it was saved before).</summary>
    public bool IsWhole(int width, int height) => width == Width && height == Height;

    /// <summary>The same for the few seconds of video (see <see cref="CoverPlan.ClipSize"/>).</summary>
    public bool IsWholeClip(long width, long height) => width == Math.Max(2, Width / 2 * 2) && height == Math.Max(2, Height / 2 * 2);

    /// <summary>The whole dots that are picture when the whole frame is this big. One dot more is left off beside the
    /// black, where a JPEG (and a video) has some of it in the picture's own edge.</summary>
    public (int X, int Y, int Width, int Height) Dots(int width, int height) {
        int left = Inside.X <= 0 ? 0 : (int)Math.Ceiling(Inside.X * width - 1e-6) + 1;
        int top = Inside.Y <= 0 ? 0 : (int)Math.Ceiling(Inside.Y * height - 1e-6) + 1;
        int right = Inside.Right >= 1 - 1e-9 ? width : (int)Math.Floor(Inside.Right * width + 1e-6) - 1;
        int bottom = Inside.Bottom >= 1 - 1e-9 ? height : (int)Math.Floor(Inside.Bottom * height + 1e-6) - 1;
        left = Math.Clamp(left, 0, width - 1);
        top = Math.Clamp(top, 0, height - 1);
        return (left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }
}
