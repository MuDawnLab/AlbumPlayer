using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>A box in whole pixels.</summary>
public readonly record struct PixelBox(int X, int Y, int Width, int Height) {
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>
/// What became of a photo whose original was cut, in pixels of the upright picture: where the part that was kept began
/// in the old picture, how big it is, and how big the old picture was. Thumbnails and spots that were drawn on the old
/// picture are moved by it onto the new one (and back, for an undo). Kept with the queue's job, so a start after a
/// stop does the same.
/// </summary>
public sealed record PhotoCrop(int X, int Y, int Width, int Height, int OldWidth, int OldHeight) {
    public string ToText() => string.Join(",", new[] { X, Y, Width, Height, OldWidth, OldHeight }.Select(n => n.ToString(CultureInfo.InvariantCulture)));

    public static PhotoCrop? Parse(string? text) {
        var parts = (text ?? "").Split(',');
        if (parts.Length != 6) return null;
        var n = new int[6];
        for (int i = 0; i < 6; i++) if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return null;
        var crop = new PhotoCrop(n[0], n[1], n[2], n[3], n[4], n[5]);
        return crop.Width > 0 && crop.Height > 0 && crop.OldWidth > 0 && crop.OldHeight > 0 ? crop : null;
    }

    /// <summary>
    /// A cut (a thumbnail's, a spot's, the box's) drawn on the old picture, on the new one: the same pixels. Its middle moves by the
    /// corner of what was kept, and its sides keep their length in pixels; a cut that reaches outside what was kept reaches outside
    /// the new picture the same way (its picture is not made again; when it is changed later, the frame shows what is not there).
    /// <paramref name="back"/>: from the new picture to the old one (an undo).
    /// </summary>
    public CropFraction Move(CropFraction cut, bool back = false) {
        (double fromW, double fromH, double toW, double toH, double dx, double dy) = back
            ? (Width, Height, OldWidth, OldHeight, X, Y) : (OldWidth, OldHeight, Width, Height, -X, -Y);
        double middleX = (cut.X + cut.Width / 2) * fromW + dx, middleY = (cut.Y + cut.Height / 2) * fromH + dy;
        double w = cut.Width * fromW / toW, h = cut.Height * fromH / toH;
        return new CropFraction(middleX / toW - w / 2, middleY / toH - h / 2, w, h);
    }

    /// <summary>The spots of a thumbnail moved the same way.</summary>
    public AdjustSpots Move(AdjustSpots spots, bool back = false) {
        if (spots.IsEmpty) return spots;
        return AdjustSpots.Of(spots.All.Select(s => {
            var moved = Move(new CropFraction(s.Place.X, s.Place.Y, s.Place.Width, s.Place.Height), back);
            return s with { Place = new RectD(moved.X, moved.Y, moved.Width, moved.Height) };
        }));
    }
}

/// <summary>
/// The rules for cutting the original of a photo in place, without any picture library: which files can be, and where
/// the box falls in the file's own pixels.
///
/// JPG is cut without being compressed again (libjpeg-turbo moves its stored blocks as they are): its left and top edges can only
/// fall on the edge of a block, 8 or 16 pixels (rarely 32), so a little more may stay there. PNG is read and written again with the
/// very same pixels. Other kinds (WebP, HEIC, AVIF, BMP, TIFF, GIF) are not cut yet: they can't be written again without a loss, or
/// are moving pictures, or the program writes no such file.
/// </summary>
public static class PhotoCut {
    public enum Kind { None, Jpeg, Png }

    public static Kind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => Kind.Jpeg,
        ".png" => Kind.Png,
        _ => Kind.None,
    };

    /// <summary>
    /// The box in whole pixels of the upright picture, as much of it as is inside the picture. The box is kept like a thumbnail's
    /// cut (<see cref="CoverPlan.From"/>): its middle as parts of the picture, its sides measured along it, turned by
    /// <paramref name="turn"/>. Null when it is turned by other than a quarter (the cut would not be upright) or nothing is left.
    /// </summary>
    public static PixelBox? Upright(int width, int height, CropFraction box, double turn) {
        if (width <= 0 || height <= 0 || box.Width <= 0 || box.Height <= 0) return null;
        double t = CoverPlan.NormalTurn(turn), quarters = Math.Round(t / 90);
        if (Math.Abs(t - quarters * 90) > 0.05) return null;
        bool sideways = ((long)quarters & 1) != 0;
        double middleX = (box.X + box.Width / 2) * width, middleY = (box.Y + box.Height / 2) * height;
        double across = box.Width * width, down = box.Height * height;
        double w = sideways ? down : across, h = sideways ? across : down;
        int left = Math.Clamp((int)Math.Round(middleX - w / 2), 0, width), right = Math.Clamp((int)Math.Round(middleX + w / 2), 0, width);
        int top = Math.Clamp((int)Math.Round(middleY - h / 2), 0, height), bottom = Math.Clamp((int)Math.Round(middleY + h / 2), 0, height);
        return right - left < 1 || bottom - top < 1 ? null : new PixelBox(left, top, right - left, bottom - top);
    }

    /// <summary>The box drawn the way the view keeps it, around these upright pixels (to show what was really cut).</summary>
    public static DrawnArea AreaOf(PixelBox upright, int width, int height, double turn) {
        double t = CoverPlan.NormalTurn(turn);
        bool sideways = ((long)Math.Round(t / 90) & 1) != 0;
        double across = sideways ? upright.Height : upright.Width, down = sideways ? upright.Width : upright.Height;
        double w = across / width, h = down / height;
        double middleX = (upright.X + upright.Width / 2.0) / width, middleY = (upright.Y + upright.Height / 2.0) / height;
        return new DrawnArea(new RectD(middleX - w / 2, middleY - h / 2, w, h), turn);
    }

    /// <summary>Whether the picture is upright as it is kept, or lies on its side (orientation 5 to 8 of its EXIF header).</summary>
    public static bool Lying(int orientation) => orientation is >= 5 and <= 8;

    /// <summary>
    /// Upright pixels as the file keeps them. <paramref name="orientation"/> is the EXIF orientation, 1 to 8 (anything else: 1);
    /// <paramref name="storedWidth"/> and <paramref name="storedHeight"/> are the picture as it is kept, before it is turned.
    /// </summary>
    public static PixelBox ToStored(PixelBox b, int storedWidth, int storedHeight, int orientation) {
        int w = storedWidth, h = storedHeight;
        return orientation switch {
            2 => new(w - b.Right, b.Y, b.Width, b.Height),
            3 => new(w - b.Right, h - b.Bottom, b.Width, b.Height),
            4 => new(b.X, h - b.Bottom, b.Width, b.Height),
            5 => new(b.Y, b.X, b.Height, b.Width),
            6 => new(b.Y, h - b.Right, b.Height, b.Width),
            7 => new(w - b.Bottom, h - b.Right, b.Height, b.Width),
            8 => new(w - b.Bottom, b.X, b.Height, b.Width),
            _ => b,
        };
    }

    /// <summary>The other way: pixels as the file keeps them, upright.</summary>
    public static PixelBox ToUpright(PixelBox s, int storedWidth, int storedHeight, int orientation) {
        int w = storedWidth, h = storedHeight;
        return orientation switch {
            2 => new(w - s.Right, s.Y, s.Width, s.Height),
            3 => new(w - s.Right, h - s.Bottom, s.Width, s.Height),
            4 => new(s.X, h - s.Bottom, s.Width, s.Height),
            5 => new(s.Y, s.X, s.Height, s.Width),
            6 => new(h - s.Bottom, s.X, s.Height, s.Width),
            7 => new(h - s.Bottom, w - s.Right, s.Height, s.Width),
            8 => new(s.Y, w - s.Right, s.Height, s.Width),
            _ => s,
        };
    }

    /// <summary>
    /// A JPG keeps its picture in blocks of this many pixels (8 or 16, rarely 32): the left and top edges of a cut that is not
    /// compressed again fall on a block's edge, so they move left and up to the nearest one. The right and bottom edges stay.
    /// </summary>
    public static PixelBox OnBlocks(PixelBox stored, int blockWidth, int blockHeight) {
        int x = stored.X / blockWidth * blockWidth, y = stored.Y / blockHeight * blockHeight;
        return new PixelBox(x, y, stored.Right - x, stored.Bottom - y);
    }
}
