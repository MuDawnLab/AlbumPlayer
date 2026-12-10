namespace AlbumPlayer.Core;

// Plain numbers for places and sizes, so the rules that work them out need no screen toolkit.

public readonly record struct PointD(double X, double Y);

public readonly record struct SizeD(double Width, double Height) {
    public double Aspect => Height > 0 ? Width / Height : 0;
}

public readonly record struct RectD(double X, double Y, double Width, double Height) {
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD Middle => new(X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public bool Contains(PointD p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public static readonly RectD Empty = default;
    /// <summary>The whole of something, as a part of it.</summary>
    public static readonly RectD Whole = new(0, 0, 1, 1);
}

/// <summary>
/// A part of a picture, as parts of its width and height (0..1 each), measured on the picture as it is shown:
/// after its own rotation flag, before the person's turn. A cover's crop and the "where to cut" box are both this.
/// It may reach outside 0..1 when the frame hangs past the picture (the outside is black).
/// </summary>
public readonly record struct CropFraction(double X, double Y, double Width, double Height) {
    public static readonly CropFraction Whole = new(0, 0, 1, 1);
    public RectD Rect => new(X, Y, Width, Height);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>The shape of the cut in pixels (width over height) on a source of this size.</summary>
    public double AspectOn(double sourceWidth, double sourceHeight) =>
        Height > 0 && sourceHeight > 0 ? (Width * sourceWidth) / (Height * sourceHeight) : 0;
}

/// <summary>
/// The shapes drawn on a cover or a made file (boxes, pen strokes, text, erased spots). Stage 6 defines what is
/// inside; until then it travels as the text it is stored as, so records and scene bundles already have room for it.
/// </summary>
public readonly record struct Drawings {
    readonly string? text;   // null for none, so "nothing drawn" is one value however it was made
    public Drawings(string? text) { this.text = string.IsNullOrEmpty(text) ? null : text; }
    public string Text => text ?? "";
    public bool IsEmpty => text == null;
    public static readonly Drawings None = default;
}
