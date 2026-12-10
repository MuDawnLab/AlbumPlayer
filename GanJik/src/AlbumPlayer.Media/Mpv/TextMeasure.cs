using System.Buffers.Binary;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// How wide a text will be when mpv draws it inside the video, measured with the same font files mpv is given.
/// mpv's text drawing (libass) sizes a font so that its Windows ascent plus descent equals the font size, not
/// its em: the em used here is size × unitsPerEm / (winAscent + winDescent), read from the font's own tables.
/// Characters the font does not have (signs, arrows) are measured in Segoe UI, which is what Windows falls back to.
/// </summary>
public sealed class SkiaTextMeasure : ITextMeasure, IDisposable {
    readonly SKTypeface? regular, bold, fallback;
    readonly double emRatioRegular = 0.84, emRatioBold = 0.84, emRatioFallback = 0.75;
    readonly Lock gate = new();
    readonly Dictionary<(string, int, bool), double> known = new();

    /// <param name="fontsFolder">The folder with Pretendard-Regular.otf and Pretendard-Bold.otf.</param>
    public SkiaTextMeasure(string fontsFolder) {
        IoGuard.AssertOffUi();
        regular = Load(Path.Combine(fontsFolder, "Pretendard-Regular.otf"), ref emRatioRegular);
        bold = Load(Path.Combine(fontsFolder, "Pretendard-Bold.otf"), ref emRatioBold) ?? regular;
        try {
            fallback = SKTypeface.FromFamilyName("Segoe UI Symbol") ?? SKTypeface.FromFamilyName("Segoe UI");
            if (fallback != null) emRatioFallback = EmRatio(fallback) ?? emRatioFallback;
        } catch (Exception) { fallback = null; }
    }

    static SKTypeface? Load(string file, ref double ratio) {
        try {
            if (!File.Exists(file)) return null;
            var face = SKTypeface.FromFile(file);
            if (face != null) ratio = EmRatio(face) ?? ratio;
            return face;
        } catch (Exception) { return null; }
    }

    // unitsPerEm / (usWinAscent + usWinDescent), from the font's 'head' and 'OS/2' tables.
    static double? EmRatio(SKTypeface face) {
        byte[]? head = face.GetTableData(0x68656164 /* head */), os2 = face.GetTableData(0x4F532F32 /* OS/2 */);
        if (head == null || os2 == null || head.Length < 20 || os2.Length < 78) return null;
        int unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18));
        int winAscent = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(74)), winDescent = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(76));
        return unitsPerEm > 0 && winAscent + winDescent > 0 ? (double)unitsPerEm / (winAscent + winDescent) : null;
    }

    public double Width(string text, double size, bool isBold = false) {
        if (string.IsNullOrEmpty(text) || regular == null) return EstimatedText.Instance.Width(text, size, isBold);
        // Sizes come in a handful of values and the texts repeat (button names, digits): each is measured once.
        var key = (text, (int)Math.Round(size * 4), isBold);
        lock (gate) {
            if (known.TryGetValue(key, out double width)) return width;
            width = Measure(text, size, isBold);
            if (known.Count > 4000) known.Clear();
            known[key] = width;
            return width;
        }
    }

    double Measure(string text, double size, bool isBold) {
        var face = isBold ? bold! : regular!;
        double ratio = isBold ? emRatioBold : emRatioRegular, width = 0;
        using var font = new SKFont(face, (float)(size * ratio));
        using var other = fallback == null ? null : new SKFont(fallback, (float)(size * emRatioFallback));
        // Runs the font has are measured together (so spacing between letters counts); the rest one by one in the fallback.
        int start = 0;
        for (int i = 0; i <= text.Length; i++) {
            bool end = i == text.Length;
            bool has = !end && (char.IsSurrogate(text[i]) ? false : face.GetGlyph(text[i]) != 0);
            if (!end && has) continue;
            if (i > start) width += font.MeasureText(text.AsSpan(start, i - start));
            if (!end) {
                int length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1;
                width += other != null ? other.MeasureText(text.AsSpan(i, length)) : size * 0.8;
                i += length - 1;
            }
            start = i + 1;
        }
        return width;
    }

    /// <summary>A time inside a small picture, at its bottom in the middle: white with a black outline, every digit as wide as any
    /// other, so a changing time does not shimmer (the old app's OutlinedText). Any thread.</summary>
    public void DrawStamp(SKCanvas canvas, string stamp, double width, double height, double scale) {
        lock (gate) {
            if (gone || bold == null) return;
            float size = (float)(15 * scale);
            using var font = new SKFont(bold, size) { Subpixel = true };
            float cell = font.MeasureText("0"), whole = 0;
            foreach (char c in stamp) whole += char.IsAsciiDigit(c) ? cell : font.MeasureText(c.ToString());
            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(3.2 * scale), StrokeJoin = SKStrokeJoin.Round, Color = new SKColor(0, 0, 0, 0xE6) };
            using var fill = new SKPaint { IsAntialias = true, Color = SKColors.White };
            float x = (float)(width - whole) / 2, y = (float)(height - 8 * scale - font.Metrics.Descent);
            foreach (char c in stamp) {
                string one = c.ToString();
                float own = font.MeasureText(one), room = char.IsAsciiDigit(c) ? cell : own, at = x + (room - own) / 2;
                canvas.DrawText(one, at, y, font, line);
                canvas.DrawText(one, at, y, font, fill);
                x += room;
            }
        }
    }

    bool gone;

    public void Dispose() {
        lock (gate) {
            gone = true;
            regular?.Dispose();
            if (!ReferenceEquals(bold, regular)) bold?.Dispose();
            fallback?.Dispose();
        }
    }
}
