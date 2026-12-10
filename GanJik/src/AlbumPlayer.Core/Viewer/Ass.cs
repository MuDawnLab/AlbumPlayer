using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>A color with how solid it is (1 = solid), for what is drawn inside the video.</summary>
public readonly record struct OsdColor(byte R, byte G, byte B, double Opacity = 1) {
    public static readonly OsdColor White = new(255, 255, 255), Black = new(0, 0, 0);
    public OsdColor With(double opacity) => this with { Opacity = opacity };
    internal string Tag(int which) =>
        string.Create(CultureInfo.InvariantCulture, $"\\{which}c&H{B:X2}{G:X2}{R:X2}&\\{which}a&H{(int)Math.Round((1 - Math.Clamp(Opacity, 0, 1)) * 255):X2}&");
}

/// <summary>
/// Builds what mpv draws inside the video (its "osd-overlay", ASS events): shapes as vector drawings and text.
/// One line is one event. Places are pixels of the video area, 1:1. Text a person or a file name supplies is
/// escaped the way mpv's own scripts do it, so braces and backslashes show as they are (the lab build replaced
/// "{" with "(", which changed names).
/// </summary>
public sealed class Ass {
    readonly StringBuilder text = new();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly ITextMeasure measure;
    // Where each thing drawn lies, for Parts: shapes as they are drawn, texts measured only when asked.
    readonly List<RectD> shapes = [];
    List<(string Value, PointD At, double Size, int Anchor, bool Bold, double Outline, RectD? Clip)>? texts;

    /// <param name="measure">How wide text is drawn, for <see cref="Parts"/> (an estimate when none is given).</param>
    public Ass(ITextMeasure? measure = null) { this.measure = measure ?? EstimatedText.Instance; }

    /// <summary>
    /// Where each thing drawn lies (pixels of the video area): a shape's box, and a text's a little wider than drawn (its outline and
    /// the font's room above and below), inside its clip. For what must leave them clear (a picture put over the video).
    /// </summary>
    public IEnumerable<RectD> Parts {
        get {
            foreach (var r in shapes) yield return r;
            if (texts == null) yield break;
            foreach (var t in texts) {
                var lines = t.Value.Split('\n');
                double width = 0;
                foreach (string line in lines) width = Math.Max(width, measure.Width(line, t.Size, t.Bold));
                width *= 1.1;
                double height = lines.Length * t.Size * 1.3, pad = t.Outline + t.Size * 0.2 + 2;
                double x = t.Anchor % 3 == 1 ? t.At.X : t.Anchor % 3 == 2 ? t.At.X - width / 2 : t.At.X - width;
                double y = t.Anchor >= 7 ? t.At.Y : t.Anchor >= 4 ? t.At.Y - height / 2 : t.At.Y - height;
                double x0 = x - pad, y0 = y - pad, x1 = x + width + pad, y1 = y + height + pad;
                if (t.Clip is { } c) { x0 = Math.Max(x0, c.Left); y0 = Math.Max(y0, c.Top); x1 = Math.Min(x1, c.Right); y1 = Math.Min(y1, c.Bottom); }
                if (x1 > x0 && y1 > y0) yield return new RectD(x0, y0, x1 - x0, y1 - y0);
            }
        }
    }

    void Lies(IReadOnlyList<PointD> points) {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in points) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
        if (x1 > x0 && y1 > y0) shapes.Add(new RectD(x0, y0, x1 - x0, y1 - y0));
    }

    /// <summary>The font every text uses (mpv is given the folder it is in).</summary>
    public const string Font = "Pretendard";

    public bool IsEmpty => text.Length == 0;
    public override string ToString() => text.ToString();

    void Begin(string tags) {
        if (text.Length > 0) text.Append('\n');
        text.Append("{\\an7\\pos(0,0)\\bord0\\shad0").Append(tags).Append('}');
    }

    static string F(double v) => Math.Round(v, 1).ToString("0.#", Inv);

    /// <summary>
    /// Text as it is, whatever is in it: "\" gets a zero-width mark after it (there is no escape for it, but it is
    /// taken literally when not followed by a tag), braces are escaped, line breaks become \N.
    /// </summary>
    public static string Escape(string? value) {
        if (string.IsNullOrEmpty(value)) return "";
        var result = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            switch (c) {
                case '\\': result.Append('\\').Append('\uFEFF'); break;
                case '{': result.Append("\\{"); break;
                case '}': result.Append("\\}"); break;
                case '\r': break;
                case '\n': result.Append('\uFEFF').Append("\\N"); break;
                case ' ' when i == 0: result.Append("\\h"); break;
                default: result.Append(c); break;
            }
        }
        return result.ToString();
    }

    // ----- shapes -----

    public void Rect(RectD r, OsdColor color) {
        if (r.IsEmpty || color.Opacity <= 0) return;
        Begin(color.Tag(1) + "\\p1");
        shapes.Add(r);
        text.Append("m ").Append(F(r.Left)).Append(' ').Append(F(r.Top)).Append(" l ").Append(F(r.Right)).Append(' ').Append(F(r.Top)).Append(' ')
            .Append(F(r.Right)).Append(' ').Append(F(r.Bottom)).Append(' ').Append(F(r.Left)).Append(' ').Append(F(r.Bottom));
    }

    public void RoundRect(RectD r, double radius, OsdColor color) {
        if (r.IsEmpty || color.Opacity <= 0) return;
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        if (radius < 0.6) { Rect(r, color); return; }
        Begin(color.Tag(1) + "\\p1");
        shapes.Add(r);
        AppendRound(r, radius);
    }

    void AppendRound(RectD r, double radius) {
        double k = radius * 0.5523, x0 = r.Left, y0 = r.Top, x1 = r.Right, y1 = r.Bottom;
        text.Append("m ").Append(F(x0 + radius)).Append(' ').Append(F(y0))
            .Append(" l ").Append(F(x1 - radius)).Append(' ').Append(F(y0))
            .Append(" b ").Append(F(x1 - radius + k)).Append(' ').Append(F(y0)).Append(' ').Append(F(x1)).Append(' ').Append(F(y0 + radius - k)).Append(' ').Append(F(x1)).Append(' ').Append(F(y0 + radius))
            .Append(" l ").Append(F(x1)).Append(' ').Append(F(y1 - radius))
            .Append(" b ").Append(F(x1)).Append(' ').Append(F(y1 - radius + k)).Append(' ').Append(F(x1 - radius + k)).Append(' ').Append(F(y1)).Append(' ').Append(F(x1 - radius)).Append(' ').Append(F(y1))
            .Append(" l ").Append(F(x0 + radius)).Append(' ').Append(F(y1))
            .Append(" b ").Append(F(x0 + radius - k)).Append(' ').Append(F(y1)).Append(' ').Append(F(x0)).Append(' ').Append(F(y1 - radius + k)).Append(' ').Append(F(x0)).Append(' ').Append(F(y1 - radius))
            .Append(" l ").Append(F(x0)).Append(' ').Append(F(y0 + radius))
            .Append(" b ").Append(F(x0)).Append(' ').Append(F(y0 + radius - k)).Append(' ').Append(F(x0 + radius - k)).Append(' ').Append(F(y0)).Append(' ').Append(F(x0 + radius)).Append(' ').Append(F(y0));
    }

    public void Circle(PointD middle, double radius, OsdColor color) =>
        RoundRect(new RectD(middle.X - radius, middle.Y - radius, radius * 2, radius * 2), radius, color);

    /// <summary>A filled shape through these points.</summary>
    public void Polygon(IReadOnlyList<PointD> points, OsdColor color) {
        if (points.Count < 3 || color.Opacity <= 0) return;
        Lies(points);
        Begin(color.Tag(1) + "\\p1");
        AppendPath(points);
    }

    /// <summary>One filled shape made of these outlines, which may lie over each other.</summary>
    public void Shape(IReadOnlyList<PointD[]> outlines, OsdColor color) {
        if (outlines.Count == 0 || color.Opacity <= 0) return;
        Begin(color.Tag(1) + "\\p1");
        for (int i = 0; i < outlines.Count; i++) {
            if (i > 0) text.Append(' ');
            Lies(outlines[i]);
            AppendPath(outlines[i]);
        }
    }

    void AppendPath(IReadOnlyList<PointD> points) {
        text.Append("m ").Append(F(points[0].X)).Append(' ').Append(F(points[0].Y)).Append(" l");
        for (int i = 1; i < points.Count; i++) text.Append(' ').Append(F(points[i].X)).Append(' ').Append(F(points[i].Y));
    }

    /// <summary>A line from a to b with round ends.</summary>
    public void Line(PointD a, PointD b, double thickness, OsdColor color) {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.01) { Circle(a, thickness / 2, color); return; }
        double nx = -dy / length * thickness / 2, ny = dx / length * thickness / 2;
        Polygon([new(a.X + nx, a.Y + ny), new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), new(a.X - nx, a.Y - ny)], color);
    }

    /// <summary>Everything in <paramref name="outer"/> except the shape through <paramref name="hole"/> (the dimmed
    /// outside of the box): the two outlines go round opposite ways, so the inside stays clear.</summary>
    public void Around(RectD outer, IReadOnlyList<PointD> hole, OsdColor color) {
        if (color.Opacity <= 0) return;
        Begin(color.Tag(1) + "\\p1");
        shapes.Add(outer);
        text.Append("m ").Append(F(outer.Left)).Append(' ').Append(F(outer.Top)).Append(" l ").Append(F(outer.Right)).Append(' ').Append(F(outer.Top)).Append(' ')
            .Append(F(outer.Right)).Append(' ').Append(F(outer.Bottom)).Append(' ').Append(F(outer.Left)).Append(' ').Append(F(outer.Bottom)).Append(' ');
        // The hole the other way round (its points come clockwise; the outer box above is clockwise too).
        var back = new PointD[hole.Count];
        for (int i = 0; i < hole.Count; i++) back[i] = hole[hole.Count - 1 - i];
        AppendPath(back);
    }

    // ----- text -----

    /// <param name="anchor">The numpad place of the text's anchor: 4 left middle, 5 middle, 6 right middle, 7 top left…</param>
    public void Text(string value, PointD at, double size, OsdColor color, int anchor = 4, bool bold = false, double outline = 0, RectD? clip = null) {
        if (string.IsNullOrEmpty(value) || color.Opacity <= 0) return;
        Head(at, size, color, anchor, bold, outline, clip);
        (texts ??= []).Add((value.Replace("\r", ""), at, size, anchor, bold, outline, clip));
        text.Append(Escape(value));
    }

    /// <summary>
    /// Words, two spaces, then underlined words, as one text mpv lays out itself from the top left: the underlined words
    /// always come after the others, however wide the font turns out. (placed apart by a measured width, the underlined
    /// words once lay over the end of the others, which mpv had drawn wider than measured.) Either may be "".
    /// </summary>
    public void TextThenUnderlined(string words, string underlined, PointD at, double size, OsdColor color, bool bold = false, double outline = 0) {
        if (string.IsNullOrEmpty(words) && string.IsNullOrEmpty(underlined) || color.Opacity <= 0) return;
        Head(at, size, color, 7, bold, outline, null);
        (texts ??= []).Add((string.IsNullOrEmpty(words) || string.IsNullOrEmpty(underlined) ? words + underlined : words + "  " + underlined, at, size, 7, bold, outline, null));
        text.Append(Escape(words));
        if (string.IsNullOrEmpty(underlined)) return;
        if (!string.IsNullOrEmpty(words)) text.Append("  ");
        text.Append("{\\u1}").Append(Escape(underlined)).Append("{\\u0}");
    }

    void Head(PointD at, double size, OsdColor color, int anchor, bool bold, double outline, RectD? clip) {
        if (text.Length > 0) text.Append('\n');
        text.Append("{\\an").Append(anchor).Append("\\pos(").Append(F(at.X)).Append(',').Append(F(at.Y)).Append(")\\fn").Append(Font)
            .Append("\\fs").Append(F(size)).Append(bold ? "\\b1" : "\\b0").Append("\\shad0").Append("\\q2").Append(color.Tag(1));
        if (outline > 0) text.Append("\\bord").Append(F(outline)).Append(new OsdColor(0, 0, 0, Math.Min(1, color.Opacity * 0.75)).Tag(3)); else text.Append("\\bord0");
        if (clip is { } c) text.Append("\\clip(").Append(F(c.Left)).Append(',').Append(F(c.Top)).Append(',').Append(F(c.Right)).Append(',').Append(F(c.Bottom)).Append(')');
        text.Append('}');
    }
}

/// <summary>How wide a text will be when mpv draws it. The player measures with the real font; this estimate
/// stands in where there is none (the tests).</summary>
public interface ITextMeasure {
    /// <summary>The width in pixels of this text at this ASS font size.</summary>
    double Width(string text, double size, bool bold = false);
}

public sealed class EstimatedText : ITextMeasure {
    public static readonly EstimatedText Instance = new();
    public double Width(string text, double size, bool bold = false) {
        double em = size * 0.84, width = 0;
        foreach (char c in text) {
            width += c switch {
                >= '\uAC00' and <= '\uD7A3' or >= '\u3131' and <= '\u318E' or >= '\u4E00' and <= '\u9FFF' or >= '\u3040' and <= '\u30FF' => 0.92,
                >= '0' and <= '9' => 0.60,
                ' ' => 0.26, '.' or ',' or ':' or ';' or '\'' or '!' or 'i' or 'l' or 'I' or '|' => 0.28,
                >= 'A' and <= 'Z' => 0.68, 'm' or 'w' or 'M' or 'W' => 0.86,
                _ => 0.55,
            } * em;
        }
        return bold ? width * 1.04 : width;
    }
}
