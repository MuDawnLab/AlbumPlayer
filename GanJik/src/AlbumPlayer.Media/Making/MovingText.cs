using System.Globalization;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>A font the text of a moving picture can be written in: one of ours, or one of this computer's.</summary>
public sealed record TextFont(string Id, string Name, bool Korean, bool Ours);

/// <summary>
/// The fonts for the text: free ones that come with the program (SIL Open Font License) and the ones installed on
/// this computer. The preview and the file are drawn with the very same font here.
/// </summary>
public static class TextFonts {
    /// <summary>Ours, in the order they are shown. The first is the usual one and is kept with the program's own fonts.</summary>
    public static readonly (string Id, string File, LocalText Name)[] Bundled = [
        ("", "Pretendard-Bold.otf", new LocalText("프리텐다드 (기본)", "Pretendard (basic)")),
        ("blackhansans", "BlackHanSans-Regular.ttf", new LocalText("검은고딕 (굵은 제목)", "Black Han Sans (bold titles)")),
        ("dohyeon", "DoHyeon-Regular.ttf", new LocalText("도현 (간판 글씨)", "Do Hyeon (sign letters)")),
        ("gowundodum", "GowunDodum-Regular.ttf", new LocalText("고운돋움 (부드러운 글씨)", "Gowun Dodum (soft)")),
    ];

    /// <summary>The folder inside the fonts folder with the fonts that are only for text (the player does not read them).</summary>
    public const string Folder = "text";

    const string System = "sys:";
    static readonly Dictionary<string, SKTypeface?> Faces = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<TextFont> Ours() => Bundled.Select(b => new TextFont(b.Id, b.Name.Now, true, true)).ToArray();

    static Task<IReadOnlyList<TextFont>>? installed;
    /// <summary>The fonts of this computer, read once, behind, and kept.</summary>
    public static Task<IReadOnlyList<TextFont>> Installed() => installed ??= Task.Run(ReadInstalled);

    static IReadOnlyList<TextFont> ReadInstalled() {
        var found = new List<TextFont>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manager = SKFontManager.Default;
        for (int f = 0; f < manager.FontFamilyCount; f++) {
            try {
                string family = manager.GetFamilyName(f);
                if (string.IsNullOrWhiteSpace(family) || family.StartsWith('@')) continue;
                using var styles = manager.GetFontStyles(f);
                for (int i = 0; i < styles.Count; i++) {
                    var style = styles[i];
                    if (style.Slant != SKFontStyleSlant.Upright) continue;
                    // (Not the style's own name: Windows hands over whichever language's it finds first, "Arial Negreta".)
                    string name = string.Join(" ", new[] { family, Width(style.Width), Told(family) ? "" : Weight(style.Weight) }.Where(w => w.Length > 0));
                    if (!names.Add(name)) continue;
                    using var face = styles.CreateTypeface(i);
                    if (face == null || !face.ContainsGlyph('A') && !face.ContainsGlyph('가') || MadeUp(face, style.Weight)) continue;
                    found.Add(new TextFont(System + family + ";" + style.Weight.ToString(CultureInfo.InvariantCulture) + ";" + style.Width.ToString(CultureInfo.InvariantCulture), name, face.ContainsGlyph('가'), false));
                }
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        }
        // Fonts with Korean letters first, then by name.
        return found.OrderBy(f => f.Korean ? 0 : 1).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    // A bold that Windows only makes out of a font that has none (the list has the fonts as they are).
    static bool MadeUp(SKTypeface face, int weight) {
        const uint Os2 = 0x4F532F32, Variations = 0x66766172;
        return weight >= 600 && face.TryGetTableData(Os2, out byte[] about) && about.Length > 5 && (about[4] << 8 | about[5]) < 550 && !face.TryGetTableData(Variations, out _);
    }

    // The family's own name says how heavy it is already ("나눔스퀘어 네오 Heavy").
    static readonly string[] Heavy = ["Thin", "ExtraLight", "UltraLight", "Light", "SemiLight", "Medium", "SemiBold", "DemiBold", "Bold", "ExtraBold", "UltraBold", "Heavy", "Black", "Demi"];
    static bool Told(string family) => Heavy.Contains(family.Split(' ')[^1], StringComparer.OrdinalIgnoreCase);
    static string Weight(int weight) => weight switch { < 150 => "Thin", < 250 => "ExtraLight", < 330 => "Light", < 380 => "SemiLight", < 450 => "", < 550 => "Medium", < 650 => "SemiBold", < 750 => "Bold", < 850 => "ExtraBold", _ => "Black" };
    static string Width(int width) => width switch { 1 or 2 => "ExtraCondensed", 3 => "Condensed", 4 => "SemiCondensed", 6 => "SemiExpanded", 7 => "Expanded", 8 or 9 => "ExtraExpanded", _ => "" };

    public static bool IsInstalled(string id) => id.StartsWith(System, StringComparison.Ordinal);
    /// <summary>What an installed font is called, from its id alone (before the list has been read).</summary>
    public static string NameOf(string id) => IsInstalled(id) ? id[System.Length..].Split(';')[0] : Bundled.FirstOrDefault(b => b.Id == id).Name?.Now ?? "";

    /// <summary>The font of an id; the usual one when it is not there (any more). Read from the disk the first time: never on the screen thread.</summary>
    public static SKTypeface Face(string id, string fontsFolder) {
        lock (Faces) {
            string key = id + "|" + fontsFolder;
            if (!Faces.TryGetValue(key, out var face)) Faces[key] = face = Open(id, fontsFolder) ?? Open("", fontsFolder) ?? SKTypeface.FromFamilyName("Malgun Gothic", SKFontStyle.Bold);
            return face ?? SKTypeface.Default;
        }
    }

    static SKTypeface? Open(string id, string fontsFolder) {
        try {
            if (IsInstalled(id)) {
                string[] parts = id[System.Length..].Split(';');
                int Number(int i, int otherwise) => parts.Length > i && int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : otherwise;
                var face = SKTypeface.FromFamilyName(parts[0], new SKFontStyle(Number(1, 400), Number(2, 5), SKFontStyleSlant.Upright));
                // (A font that is gone comes back as Windows' own one.)
                return face != null && face.FamilyName.Equals(parts[0], StringComparison.OrdinalIgnoreCase) ? face : null;
            }
            if (fontsFolder.Length == 0) return null;
            var (_, file, _) = Bundled.FirstOrDefault(b => b.Id == id);
            if (file == null) return null;
            string path = Path.Combine(id.Length == 0 ? fontsFolder : Path.Combine(fontsFolder, Folder), file);
            return File.Exists(path) ? SKTypeface.FromFile(path) : null;
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return null; }
    }
}

/// <summary>Where the text is on a picture: the letters' box, and how far the edge and the band reach past it.</summary>
public readonly record struct TextPlace(double Left, double Top, double Width, double Height, double Edge, double Pad) {
    public bool IsEmpty => Width <= 0;
    public double MiddleX => Left + Width / 2;
    public double MiddleY => Top + Height / 2;
    public double Keep => Math.Max(Edge, Pad);
}

/// <summary>The text of a moving picture: where it goes and how it is drawn. The maker and the window's preview both use this.</summary>
public static class MovingText {
    /// <summary>The place of the text on a picture of this size. The whole of it stays inside the picture where it can.</summary>
    public static TextPlace Place(MovingOptions o, double w, double h, string fontsFolder) {
        if (o.Text.Trim().Length == 0 || w < 1 || h < 1) return default;
        float size = (float)(h * o.TextSize / 100);
        using var letters = new SKFont(TextFonts.Face(o.Font, fontsFolder), size) { Edging = SKFontEdging.Antialias };
        string[] lines = Lines(o);
        float widest = lines.Max(l => letters.MeasureText(l)), edge = (float)(size * o.Edge / 100), tall = size * 1.22f * lines.Length;
        double pad = o.Band ? Math.Max(2, size * 0.22) : 0, keep = Math.Max(edge, pad);
        double x = Within(o.TextX * w, widest / 2 + keep, w), y = Within(o.TextY * h, tall / 2 + keep, h);
        return new TextPlace(x - widest / 2, y - tall / 2, widest, tall, edge, pad);
    }

    static string[] Lines(MovingOptions o) => o.Text.Replace("\r", "").Split('\n');
    static double Within(double middle, double half, double whole) => half * 2 >= whole ? whole / 2 : Math.Clamp(middle, half, whole - half);

    /// <summary>The text on a picture of this size.</summary>
    public static void Draw(SKCanvas canvas, MovingOptions o, int w, int h, string fontsFolder) {
        var place = Place(o, w, h, fontsFolder);
        if (!place.IsEmpty) Draw(canvas, o, place, h, fontsFolder);
    }

    static void Draw(SKCanvas canvas, MovingOptions o, TextPlace place, double h, string fontsFolder) {
        float size = (float)(h * o.TextSize / 100), edge = (float)place.Edge, step = size * 1.22f, x = (float)place.MiddleX;
        if (o.Band) {
            using var band = new SKPaint { Color = new SKColor(o.BandColor).WithAlpha((byte)Math.Round(255 * o.BandStrength / 100)), IsAntialias = true };
            canvas.DrawRect(new SKRect((float)(place.Left - place.Pad), (float)(place.Top - place.Pad * 0.4), (float)(place.Left + place.Width + place.Pad), (float)(place.Top + place.Height + place.Pad * 0.4)), band);
        }
        using var letters = new SKFont(TextFonts.Face(o.Font, fontsFolder), size) { Edging = SKFontEdging.Antialias };
        using var fill = new SKPaint { Color = new SKColor(o.TextColor), IsAntialias = true };
        using var rim = new SKPaint { Color = new SKColor(o.EdgeColor), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = edge * 2, StrokeJoin = SKStrokeJoin.Round };
        string[] lines = Lines(o);
        for (int i = 0; i < lines.Length; i++) {
            float baseline = (float)place.Top + step * i + size * 0.95f;
            if (edge > 0.2f) canvas.DrawText(lines[i], x, baseline, SKTextAlign.Center, letters, rim);
            canvas.DrawText(lines[i], x, baseline, SKTextAlign.Center, letters, fill);
        }
    }

    /// <summary>The text by itself on nothing (premultiplied), with room around it, for a picture of this size; and how far
    /// left of and above the letters' box it begins. Null without text.</summary>
    public static (SKBitmap Picture, double OverX, double OverY)? Alone(MovingOptions o, double w, double h, string fontsFolder) {
        var place = Place(o, w, h, fontsFolder);
        if (place.IsEmpty) return null;
        double over = Math.Ceiling(place.Keep + h * o.TextSize / 100 * 0.35) + 1;
        int wide = (int)Math.Clamp(Math.Ceiling(place.Width + over * 2), 1, 4096), tall = (int)Math.Clamp(Math.Ceiling(place.Height + over * 2), 1, 4096);
        var picture = new SKBitmap(new SKImageInfo(wide, tall, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(picture);
        canvas.Clear(SKColors.Transparent);
        Draw(canvas, o, place with { Left = over, Top = over }, h, fontsFolder);
        return (picture, over, over);
    }
}
