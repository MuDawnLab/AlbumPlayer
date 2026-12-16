using System.Globalization;
using System.Runtime.CompilerServices;

namespace AlbumPlayer.Core;

/// <summary>
/// View-only color and clarity adjustments, the same five numbers everywhere: the large view, the seek-bar
/// preview, covers and made files. Originals are never changed.
/// </summary>
public readonly record struct AdjustValues(int Brightness = 0, int Contrast = 0, int Saturation = 0, int Temperature = 0, int Sharpness = 0) {
    // Brightness: Light.Encode(level, style). Contrast, Saturation, Temperature: -100..+100 (temperature: - cooler,
    // + warmer). Sharpness: 0..100.
    public static readonly AdjustValues None = default;

    readonly LightNumbers? numbers;

    /// <summary>The numbers the brightness rule works with here; null: the first ones. They go with the values to every
    /// place that works the picture out (the player, covers, made files), and the spots of a picture are worked out with
    /// the whole picture's. Kept as null when they are the first ones, so values are equal whichever way the first ones
    /// were said.</summary>
    public LightNumbers? Numbers { get => numbers; init => numbers = value is { IsFirst: true } ? null : value; }

    // (made before the release: 141): three more, for the whole picture only (a spot never has them). Each -100.+100, 0
    // the first value. They are kept apart from the five above wherever those are written (KeyText, the records' own
    // columns), and only when one of them is not 0, so that everything made before them is what it was to the letter.

    /// <summary>The light parts: down brings back what is nearly white (a sky), up makes them lighter (<see cref="Light.Tones"/>).</summary>
    public int Highlights { get; init; }
    /// <summary>The dark parts: up lightens the shade, down makes it deeper (<see cref="Light.Tones"/>).</summary>
    public int Shadows { get; init; }
    /// <summary>Vibrance: the colors that are pale change more than those that are deep already, and skin less
    /// (<see cref="ColorAdjust.VibranceFactor"/>).</summary>
    public int Vibrance { get; init; }

    /// <summary>One of the three above is not 0.</summary>
    public bool HasMore => Highlights != 0 || Shadows != 0 || Vibrance != 0;

    public bool IsIdentity => Brightness == 0 && Contrast == 0 && Saturation == 0 && Temperature == 0 && Sharpness == 0 && !HasMore;
    public bool HasBeyondBrightness => Contrast != 0 || Saturation != 0 || Temperature != 0 || Sharpness > 0 || HasMore;

    public AdjustValues Clamped() => new(
        Light.Encode(Light.Level(Brightness), Light.Style(Brightness)),
        Math.Clamp(Contrast, -100, 100), Math.Clamp(Saturation, -100, 100), Math.Clamp(Temperature, -100, 100),
        Math.Clamp(Sharpness, 0, 100)) {
        Numbers = Numbers, Highlights = Math.Clamp(Highlights, -100, 100), Shadows = Math.Clamp(Shadows, -100, 100), Vibrance = Math.Clamp(Vibrance, -100, 100),
    };

    /// <summary>These values without highlights, shadows and vibrance (what a spot may have).</summary>
    public AdjustValues WithoutMore() => this with { Highlights = 0, Shadows = 0, Vibrance = 0 };

    /// <summary>"highlights:shadows:vibrance" for the records' column of them; "" while all three are 0.</summary>
    public string MoreText() {
        if (!HasMore) return "";
        var inv = CultureInfo.InvariantCulture;
        return string.Join(":", Highlights.ToString(inv), Shadows.ToString(inv), Vibrance.ToString(inv));
    }

    /// <summary>These values with highlights, shadows and vibrance read from <see cref="MoreText"/>; what can't be read is 0 for all three.</summary>
    public AdjustValues WithMore(string? text) {
        var none = WithoutMore();
        if (string.IsNullOrEmpty(text)) return none;
        var parts = text.Split(':');
        if (parts.Length != 3) return none;
        var n = new int[3];
        for (int i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return none;
        return (this with { Highlights = n[0], Shadows = n[1], Vibrance = n[2] }).Clamped();
    }

    /// <summary>"brightness:contrast:saturation:temperature:sharpness", for keys and records (the numbers of the rule are kept apart).
    /// The three added later follow, ":highlights:shadows:vibrance", only when one of them is not 0.</summary>
    public string KeyText() {
        var inv = CultureInfo.InvariantCulture;
        string five = string.Join(":", Brightness.ToString(inv), Contrast.ToString(inv), Saturation.ToString(inv),
            Temperature.ToString(inv), Sharpness.ToString(inv));
        return HasMore ? five + ":" + MoreText() : five;
    }

    /// <summary>What a made picture is used again by: the same numbers worked out by the same brightness rule, with the same numbers
    /// of the rule (written only when they are not the first ones: for those the key is what it always was). Never written into
    /// records; those have <see cref="KeyText"/>.</summary>
    public string LookKey() => KeyText() + ":" + Light.Rule.ToString(CultureInfo.InvariantCulture) + (Numbers is { } own ? ":" + own.ToStored() : "");

    public static bool TryParse(string? text, out AdjustValues values) {
        values = default;
        if (string.IsNullOrEmpty(text)) return false;
        var parts = text.Split(':');
        if (parts.Length is not (5 or 8)) return false;
        var numbers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i])) return false;
        values = new AdjustValues(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4]).Clamped();
        if (parts.Length == 8) values = (values with { Highlights = numbers[5], Shadows = numbers[6], Vibrance = numbers[7] }).Clamped();
        return true;
    }
}

public enum LightStyle { Soft = 0, Sheet = 1, Dark = 2, Clean = 3, Even = 4 }

/// <summary>
/// E / W brightness, one rule for every place that shows it. Five styles: - Soft (the usual one): a thin white veil
/// and the middle tones lifted, highlights kept. Brighter is 1-(1-x)^n with n=3^k. It never goes past white and never
/// turns back. - See in the dark: a gamma curve that lifts the dark parts a lot, but eases off just above black so the
/// blocks a video's compression leaves there aren't blown up. +100 is gamma 3.5. - Milky: a white or black sheet laid
/// over the picture, x·(1-k)+k brighter, x·(1-k) darker. - Clean (Sol's curve, Schlick's bias): y = x / (1 + q(1 −
/// x)), q = 1/m − 2, m = 0.5 + (Mid − 0.5)·k. Black stays black and white stays white; the middle moves most; −k
/// undoes +k exactly. - Even (CIE L*, 0..100): shifts perceptual lightness:
/// L′ = L + Strength·k·L(100 − L)/100 preserving black/white; or linear shift L′ = L + Step·k, the
/// ends moving too. A value carries both: the -100.100 level, plus 1000 (Milky), 2000 (See in the dark), 3000 (Clean)
/// or 4000 (Even) away from zero. The numbers of the first three are the old app's (LoveMyShelf\src\Light.cs).
///
/// The curve is put on the greatest and the least of a dot's red, green and blue, and the one between keeps its place
/// between those two: c' = f(lo) + (f(hi) - f(lo))·(c - lo)/(hi - lo). So a color keeps the direction it had. (The old
/// Applying the curve to each RGB channel independently shifts mid-channel hues (e.g., orange toward yellow).)
/// Scaling the middle channel proportionally preserves hue.
/// Milky is a straight line and comes out the same either way.
/// </summary>
public static class Light {
    /// <summary>Which rule works the brightness out, for keys of made pictures. 1: the curve on red, green and blue by
    /// themselves; 2: hue-preserving curve applied to min/max channels while interpolating the middle channel.</summary>
    public const int Rule = 2;

    // The numbers of the rule (LightNumbers.First, and what the person set instead): Base 3 (Soft brighter, n = 3^k), Veil 0.04 (the
    // veil at +100: black becomes 10 of 255), Down 1 (Soft darker), Dark 3.5 (See in the dark, +100 is gamma 3.5), Toe 0.01 (how
    // gently See in the dark starts just above black); Mid 0.85 (Clean: where the middle goes at +100), Strength 1 (Even), and for Even
    // for the linear L* mode, Ends off and Step 10 (the L* added at +100).

    public static int Clamp(int level) => Math.Clamp(level, -100, 100);

    public static int Encode(int level, LightStyle style) {
        level = Clamp(level);
        int mark = style switch { LightStyle.Sheet => 1000, LightStyle.Dark => 2000, LightStyle.Clean => 3000, LightStyle.Even => 4000, _ => 0 };
        return level > 0 ? level + mark : level < 0 ? level - mark : 0;
    }

    public static LightStyle Style(int value) {
        int a = Math.Abs(value);
        return a > 4000 ? LightStyle.Even : a > 3000 ? LightStyle.Clean : a > 2000 ? LightStyle.Dark : a > 1000 ? LightStyle.Sheet : LightStyle.Soft;
    }

    /// <summary>The -100..100 number shown on the slider, whichever way it is drawn.</summary>
    public static int Level(int value) {
        int a = Math.Abs(value), level = a > 4000 ? a - 4000 : a > 3000 ? a - 3000 : a > 2000 ? a - 2000 : a > 1000 ? a - 1000 : a;
        return value < 0 ? -Clamp(level) : Clamp(level);
    }

    /// <summary>The order the 4 key goes in: Bright → Keep shadows → See in the dark → Keep highlights → Milky.</summary>
    public static readonly LightStyle[] Order = [LightStyle.Soft, LightStyle.Even, LightStyle.Dark, LightStyle.Clean, LightStyle.Sheet];

    /// <summary>The 4 key: the next type in <see cref="Order"/> that is among <paramref name="among"/> (the ones the person keeps on
    /// the key; null: all of them). With none other there, the type stays.</summary>
    public static LightStyle NextStyle(LightStyle style, IReadOnlyCollection<LightStyle>? among = null) {
        int at = Math.Max(0, Array.IndexOf(Order, style));
        for (int i = 1; i <= Order.Length; i++) {
            var next = Order[(at + i) % Order.Length];
            if (among == null || among.Contains(next)) return next;
        }
        return style;
    }

    /// <summary>
    /// The curve on one value, 0..1 in and out: first a gamma that eases off near black (P, E), then the middle
    /// tones lifted (S, Soft brighter) or lowered (C, Soft darker), then Clean's bend (Q) and Even's move in L* (Lf, La), then a
    /// veil (B) or a dark sheet (D): out = B + (1-B-D)·f. C#, the FFmpeg filter text and the player's shader all use these numbers.
    /// </summary>
    public readonly record struct Curve(double P, double E, double S, double C, double B, double D) {
        public static readonly Curve Identity = new(1, 0, 1, 0, 0, 0);

        /// <summary>Clean: f / (1 + Q(1 − f)) (0: nothing).</summary>
        public double Q { get; init; }
        /// <summary>Even: what L* moves by, Lf·L(100 − L)/100 + La (both 0: nothing).</summary>
        public double Lf { get; init; }
        public double La { get; init; }

        public double Bend(double x) {
            double f = x;
            if (P != 1) {
                double floor = Math.Pow(E / (1 + E), P);
                f = (Math.Pow((x + E) / (1 + E), P) - floor) / (1 - floor);
            }
            if (S != 1) f = 1 - Math.Pow(1 - f, S);
            f += C * f * (1 - f);
            if (Q != 0) f /= 1 + Q * (1 - f);
            if (Lf != 0 || La != 0) f = Perceived(f, Lf, La);
            return B + (1 - B - D) * f;
        }
    }

    // ----- Even: a value where the eye reads brightness (CIE 1976 L*, from an sRGB value) -----

    // κ = 24389/27 (903.3) and ε = 216/24389 (0.008856): L* is κ·Y below ε, 116·∛Y − 16 above; they meet at L* 8.
    const double Kappa = 24389.0 / 27, Epsilon = 216.0 / 24389;

    /// <summary>Even's step on one value: into L*, moved by lf·L(100 − L)/100 + la (kept in 0..100), and back. The player's shader
    /// works out the same lines.</summary>
    public static double Perceived(double x, double lf, double la) {
        double l = LStar(ToLinear(Math.Clamp(x, 0, 1)));
        l = Math.Clamp(l + lf * l * (100 - l) / 100 + la, 0, 100);
        return FromLinear(FromLStar(l));
    }

    static double ToLinear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    static double FromLinear(double y) => y <= 0.0031308 ? 12.92 * y : 1.055 * Math.Pow(y, 1 / 2.4) - 0.055;
    static double LStar(double y) => y > Epsilon ? 116 * Math.Cbrt(y) - 16 : Kappa * y;
    static double FromLStar(double l) => l > 8 ? Math.Pow((l + 16) / 116, 3) : l / Kappa;

    /// <summary>The curve of a value, with the rule's numbers (null: the first ones). Every place that shows a brightness gets it
    /// from here.</summary>
    public static Curve CurveOf(int value, LightNumbers? numbers = null) {
        var n = numbers ?? LightNumbers.First;
        double p = 1, e = 0, s = 1, c = 0, b = 0, d = 0, q = 0, lf = 0, la = 0;
        double k = Level(value) / 100.0;
        switch (Style(value)) {
            case LightStyle.Sheet:
                if (k > 0) b = n.SheetCap * k; else d = n.SheetCap * (-k);
                break;
            case LightStyle.Dark:
                if (k > 0) { p = Math.Pow(n.Dark, -k); e = n.Toe; } else p = Math.Pow(2, -k);
                break;
            case LightStyle.Clean:
                // (Where the middle goes at this step: 0.5 at 0, Mid at +100, 1 − Mid at −100.)
                if (k != 0) q = 1 / (0.5 + (n.Mid - 0.5) * k) - 2;
                break;
            case LightStyle.Even:
                if (n.Ends) la = n.Step * k; else lf = n.Strength * k;
                break;
            default:
                if (k > 0) { s = Math.Pow(n.Base, k); b = n.Veil * k; }   // 1-(1-x)^s
                else c = n.Down * k;                                       // x + Down·k·x(1-x): never below black
                break;
        }
        return new Curve(p, e, s, c, b, d) { Q = q, Lf = lf, La = la };
    }

    /// <summary>Smoothly moves from one brightness curve to another (switching types doesn't snap the screen). Powers (P,
    /// S) move by ratio so brightness stays steady in between; the rest move linearly.</summary>
    public static Curve Blend(Curve a, Curve b, double t) {
        t = Math.Clamp(t, 0, 1);
        if (t <= 0) return a;
        if (t >= 1) return b;
        static double Mix(double u, double v, double k) => u + (v - u) * k;
        static double Geo(double u, double v, double k) => u > 0 && v > 0 ? Math.Pow(u, 1 - k) * Math.Pow(v, k) : Mix(u, v, k);
        double e = b.P != 1 && a.P != 1 ? Mix(a.E, b.E, t) : b.P != 1 ? b.E : a.E;
        return new Curve(Geo(a.P, b.P, t), e, Geo(a.S, b.S, t), Mix(a.C, b.C, t), Mix(a.B, b.B, t), Mix(a.D, b.D, t)) {
            Q = Mix(a.Q, b.Q, t), Lf = Mix(a.Lf, b.Lf, t), La = Mix(a.La, b.La, t),
        };
    }

    /// <summary>The curve in whole numbers: 0..255 in, 0..255 out. It goes on the greatest and the least of a dot
    /// (<see cref="Keep"/> does the one between). The light and the dark parts (<see cref="Tones"/>) come after the curve, in the
    /// same table: with both 0 it is the table it always was.</summary>
    public static byte[] Table(int value, LightNumbers? numbers = null, int highlights = 0, int shadows = 0) {
        var table = new byte[256];
        var curve = CurveOf(value, numbers);
        for (int v = 0; v < 256; v++) table[v] = (byte)Math.Clamp((int)(255 * Tones(curve.Bend(v / 255.0), highlights, shadows) + 0.5), 0, 255);
        return table;
    }

    /// <summary>
    /// The light and the dark parts, on one value 0.1 after the brightness curve, so they work on what the brightness
    /// made: first the dark parts, f + a·f·(1−f)², then the light parts, f + c·f²·(1−f). The first bends most at a third
    /// of the way up, the second at two thirds; both leave black at black and white at white. a and c are worked out by
    /// <see cref="ShadowAmount"/> and <see cref="HighlightAmount"/>: −1..3 and −3..1, where each curve still only goes up
    /// (its slope is 1 + a(1−f)(1−3f) and 1 + c·f(2−3f), never below 0 there), so nothing goes past white or black and
    /// nothing turns back. Being one curve put on the greatest and the least of a dot like the brightness (<see
    /// cref="Keep"/>), a color keeps its direction: nothing turns yellow. With both 0 the value comes back as it was, to
    /// the last bit. The player's shader (<see cref="Shaders.LookMore"/>) works the same lines out on the graphics card;
    /// FFmpeg is handed the table.
    /// </summary>
    public static double Tones(double f, int highlights, int shadows) {
        if (highlights == 0 && shadows == 0) return f;
        double a = ShadowAmount(shadows), c = HighlightAmount(highlights);
        f = Math.Clamp(f, 0, 1);
        f += a * f * (1 - f) * (1 - f);
        f += c * f * f * (1 - f);
        return f;
    }

    /// <summary>The dark parts' −100..100 as the a of <see cref="Tones"/>: up to 2 for lightening the shade (+100 lifts a third of the
    /// way up, 85 of 255, to 161), down to −1 for deepening it.</summary>
    public static double ShadowAmount(int shadows) {
        shadows = Clamp(shadows);
        var m = MathParams.Current;
        return Math.Clamp(shadows * ((shadows > 0 ? m.ShadowsPos : m.ShadowsNeg) / 100.0), -1, 3);
    }

    /// <summary>The light parts' −100..100 as the c of <see cref="Tones"/>: down to −2 for bringing back what is nearly white (−100 takes
    /// 242 of 255 to 219, and spreads what was left near white three times as wide), up to 1 for lightening it.</summary>
    public static double HighlightAmount(int highlights) {
        highlights = Clamp(highlights);
        var m = MathParams.Current;
        return Math.Clamp(highlights * ((highlights < 0 ? m.HighlightsNeg : m.HighlightsPos) / 100.0), -3, 1);
    }

    // 2^30 / w, rounded up: a dot needs no division.
    static readonly ulong[] Parts = Enumerable.Range(0, 256).Select(w => w == 0 ? 0UL : ((1UL << 30) + (ulong)w - 1) / (ulong)w).ToArray();

    /// <summary>Puts a <see cref="Table"/> on one dot: on its greatest and its least value, and all three keep their
    /// places between those two, rounded to the nearest: tl + ⌊(2·(th−tl)·(c−lo) + w) / 2w⌋. (What is between is worked
    /// out in 1/2^30, rounded up a hair: the same for every value there is, 31 million of them looked at.)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Keep(byte[] table, ref int r, ref int g, ref int b) {
        // (The greatest and the least by arithmetic, not by comparing: where the next dot can't be guessed, as in grain, it
        // is three times as fast. Measured: 2 ms a 1080p picture on all cores.)
        int d = g - r, less = d & (d >> 31), hi = g - less, lo = r + less;
        d = b - hi; hi = b - (d & (d >> 31));
        d = b - lo; lo += d & (d >> 31);
        int low = table[lo];
        if (hi == lo) { r = g = b = low; return; }
        ulong step = (ulong)(table[hi] - low) * Parts[hi - lo];
        r = low + (int)(((ulong)(r - lo) * step + (1UL << 29)) >> 30);
        g = low + (int)(((ulong)(g - lo) * step + (1UL << 29)) >> 30);
        b = low + (int)(((ulong)(b - lo) * step + (1UL << 29)) >> 30);
    }
}
