using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// The numbers of the brightness rule a person may change. The shape of the rule stays; only these go in: Soft,
/// brighter: n = Base^k, y = Veil·k + (1 − Veil·k)·(1 − (1 − x)^n) Soft, darker: y = x − Down·|k|·x(1 − x) See in the
/// dark, brighter: p = Dark^(−k), starting gently Toe above black Clean: y = x / (1 + q(1 − x)), q = 1/m − 2, m = 0.5
/// + (Mid − 0.5)·k Even (CIE L*): L′ = L + Strength·k·L(100 − L)/100, or with Ends linear L′ = L + Step·k. What
/// each may be is what keeps the rule whole (it stays in 0.1 and never turns back), not a choice of taste. Null stands
/// for the first ones everywhere they are kept (a cover's record, the keys of made pictures, the settings): for
/// whoever never changes them, everything is written exactly as it was before there were these numbers. The four of
/// 177 are written only when one of them is not its first value, so what was kept with the first five is written as it
/// always was.
/// </summary>
public sealed record LightNumbers(double Base, double Veil, double Down, double Dark, double Toe) {
    /// <summary>Clean: where the middle (0.5) goes at +100; more than 0.5 and less than 1.</summary>
    public double Mid { get; init; } = 0.85;
    /// <summary>Even: how strongly it moves L* with black and white staying; 0..1.</summary>
    public double Strength { get; init; } = 1;
    /// <summary>Linear CIE L* shift (<see cref="Ends"/>): the L* added at +100; 0..100.</summary>
    public double Step { get; init; } = 10;
    /// <summary>Linear CIE L* shift (L′ = L + Step·k): moves black and white endpoints too.</summary>
    public bool Ends { get; init; }
    /// <summary>Milky: the cap c on how far +100 lifts black (and −100 dims white), so +100 never turns the screen all white; 0 &lt; c &lt; 1.</summary>
    public double SheetCap { get; init; } = 0.5;

    /// <summary>The ones the rule had from the start (the old app's), the ones added next, and the Milky cap added last.</summary>
    public static readonly LightNumbers First = new(3, 0.04, 1, 3.5, 0.01);

    /// <summary>The numbers that are typed: the five of the first types, then Mid, Strength, Step and SheetCap (<see cref="Ends"/> is a switch).</summary>
    public const int Count = 9;
    /// <summary>How many were kept before</summary>
    public const int OldCount = 5;
    /// <summary>How many were kept before the Milky cap was added.</summary>
    public const int Count177 = 8;

    public bool IsFirst => Equals(First);

    /// <summary>The numbers added after the first five are at their first values (what is kept and shown is then the five of before).</summary>
    public bool NewAreFirst => Mid == First.Mid && Strength == First.Strength && Step == First.Step && Ends == First.Ends && SheetCap == First.SheetCap;

    public double this[int field] => field switch { 0 => Base, 1 => Veil, 2 => Down, 3 => Dark, 4 => Toe, 5 => Mid, 6 => Strength, 7 => Step, _ => SheetCap };

    public LightNumbers With(int field, double value) => field switch {
        0 => this with { Base = value }, 1 => this with { Veil = value }, 2 => this with { Down = value }, 3 => this with { Dark = value }, 4 => this with { Toe = value },
        5 => this with { Mid = value }, 6 => this with { Strength = value }, 7 => this with { Step = value }, _ => this with { SheetCap = value },
    };

    /// <summary>Why a number can't go in that place of these (in plain words), or null when it can. Only what breaks the rule.</summary>
    public LocalText? WhyNot(int field, double value) {
        if (!double.IsFinite(value)) return LightTexts.NotANumber;
        bool fits = field switch {
            0 => value >= 1,
            1 => value >= 0 && value < 1,
            2 => value >= 0 && value <= 1,
            3 => value >= 1,
            4 => value > 0,
            5 => value > 0.5 && value < 1,
            6 => value >= 0 && value <= 1,
            7 => value >= 0 && value <= 100,
            _ => value > 0 && value < 1,
        };
        if (!fits) return field switch {
            0 => LightTexts.BaseWhy, 1 => LightTexts.VeilWhy, 2 => LightTexts.DownWhy, 3 => LightTexts.DarkWhy, 4 => LightTexts.ToeWhy,
            5 => LightTexts.MidWhy, 6 => LightTexts.StrengthWhy, 7 => LightTexts.StepWhy, _ => LightTexts.SheetCapWhy,
        };
        // So big that the picture can no longer be worked out (the graphics card counts with fewer places than this program).
        return With(field, value).Breaks() ? LightTexts.TooBig : null;
    }

    // At +100 and −100 in the types with numbers, worked out the way a graphics card does (in float, the shader's lines): what comes
    // out must be a number in 0..1 that never goes down as what goes in goes up.
    public bool Breaks() {
        foreach (int level in new[] { 100, -100 })
            foreach (var style in new[] { LightStyle.Soft, LightStyle.Dark, LightStyle.Clean, LightStyle.Even, LightStyle.Sheet }) {
                var c = Light.CurveOf(Light.Encode(level, style), this);
                float last = -1;
                for (int v = 0; v <= 255; v++) {
                    float x = v / 255f, f = x;
                    if (c.P != 1) {
                        float floor = MathF.Pow((float)c.E / (1 + (float)c.E), (float)c.P);
                        f = (MathF.Pow((x + (float)c.E) / (1 + (float)c.E), (float)c.P) - floor) / (1 - floor);
                    }
                    if (c.S != 1) f = 1 - MathF.Pow(1 - f, (float)c.S);
                    f += (float)c.C * f * (1 - f);
                    if (c.Q != 0) f /= 1 + (float)c.Q * (1 - f);
                    if (c.Lf != 0 || c.La != 0) f = PerceivedOnCard(f, (float)c.Lf, (float)c.La);
                    f = (float)c.B + (1 - (float)c.B - (float)c.D) * f;
                    if (!float.IsFinite(f) || f < -1e-4f || f > 1 + 1e-4f || f < last - 1e-4f) return true;
                    last = f;
                }
            }
        return false;
    }

    // Light.Perceived in float, as the shader has it.
    static float PerceivedOnCard(float x, float lf, float la) {
        float v = Math.Clamp(x, 0, 1);
        float lin = v <= 0.04045f ? v / 12.92f : MathF.Pow(MathF.Max((v + 0.055f) / 1.055f, 1e-6f), 2.4f);
        float l = lin <= 0.0088564517f ? lin * 903.2962963f : 116 * MathF.Pow(MathF.Max(lin, 1e-9f), 1 / 3f) - 16;
        l = Math.Clamp(l + lf * l * (100 - l) / 100 + la, 0, 100);
        float y = l <= 8 ? l / 903.2962963f : MathF.Pow((l + 16) / 116, 3);
        return y <= 0.0031308f ? 12.92f * y : 1.055f * MathF.Pow(MathF.Max(y, 1e-9f), 1 / 2.4f) - 0.055f;
    }

    /// <summary>As it is kept: "3;0.04;1;3.5;0.01", and when any later number is not its first value, ";0.85;1;10;0" (and ";0.5"
    /// when SheetCap is not its first value) after it.</summary>
    public string ToStored() {
        string five = string.Join(";", new[] { Base, Veil, Down, Dark, Toe }.Select(Write));
        if (NewAreFirst) return five;
        string nine = five + ";" + string.Join(";", new[] { Mid, Strength, Step }.Select(Write)) + ";" + (Ends ? "1" : "0");
        return SheetCap == First.SheetCap ? nine : nine + ";" + Write(SheetCap);
    }

    /// <summary>A number as it is shown and kept: as many places as it has, up to eight.</summary>
    public static string Write(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);

    /// <summary>What <see cref="ToStored"/> wrote, the first five, nine, or all ten. Null for the first ones, for
    /// nothing, and for anything that can't be read or that breaks the rule: those are taken as the first ones, never thrown at.</summary>
    public static LightNumbers? Parse(string? stored) {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        string[] parts = stored.Split(';');
        if (parts.Length is not (OldCount or Count177 + 1 or Count + 1)) return null;
        var values = new double[Count];
        for (int i = 0; i < Count; i++) values[i] = First[i];
        int head = Math.Min(parts.Length, Count177);
        for (int i = 0; i < head; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || First.WhyNot(i, values[i]) is { } why && why != LightTexts.TooBig) return null;
        bool ends = false;
        if (parts.Length >= Count177 + 1) {
            if (parts[Count177] is not ("0" or "1")) return null;
            ends = parts[Count177] == "1";
        }
        if (parts.Length == Count + 1) {
            if (!double.TryParse(parts[Count], NumberStyles.Float, CultureInfo.InvariantCulture, out values[Count177]) || First.WhyNot(Count177, values[Count177]) is { } why && why != LightTexts.TooBig) return null;
        }
        var read = new LightNumbers(values[0], values[1], values[2], values[3], values[4]) { Mid = values[5], Strength = values[6], Step = values[7], Ends = ends, SheetCap = values[8] };
        return read.IsFirst || read.Breaks() ? null : read;
    }

    /// <summary>The text kept for these (empty for the first ones).</summary>
    public static string Stored(LightNumbers? numbers) => numbers == null || numbers.IsFirst ? "" : numbers.ToStored();
}

/// <summary>Where the brightness rule's numbers are set: the options' chapter "Large view" and the column at the right of the large
/// view. One setting; empty is the first ones.</summary>
public sealed class LightNumbersSetting : SettingDef {
    public required Lag Lag { get; init; }
    public override Lag LagOf(string value) => Lag;
    public override string DefaultText => "";
    public override string Normalize(string? stored) => LightNumbers.Stored(LightNumbers.Parse(stored));
}

/// <summary>Which brightness types the 4 key goes through: their names in <see cref="Light.Order"/>'s order, with
/// commas. Empty: all five (the first value). At least one always stays.</summary>
public sealed class LightCycleSetting : SettingDef {
    public required Lag Lag { get; init; }
    /// <summary>The mark while Even is among them: the player's shader works L* out (three pow on two values of each dot) where Soft
    /// has one pow, not measured. Clean has one division where Soft has its pow: nothing more (Lag.cs: followed to the end).</summary>
    public required Lag LagWithEven { get; init; }
    public override Lag LagOf(string value) => Read(value).Contains(LightStyle.Even) ? LagWithEven : Lag;
    public override string DefaultText => "";

    static string Name(LightStyle style) => style switch {
        LightStyle.Dark => "dark", LightStyle.Sheet => "milky", LightStyle.Clean => "clean", LightStyle.Even => "even", _ => "soft",
    };

    /// <summary>The types in the stored text, in the key's order; all five for empty or what can't be read.</summary>
    public static IReadOnlyList<LightStyle> Read(string? stored) {
        var names = (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = Light.Order.Where(s => names.Contains(Name(s))).ToList();
        return found.Count == 0 ? Light.Order : found;
    }

    /// <summary>The text kept for these types (empty when all five are on).</summary>
    public static string Stored(IEnumerable<LightStyle> styles) {
        var on = Light.Order.Where(styles.Contains).ToList();
        return on.Count == 0 || on.Count == Light.Order.Length ? "" : string.Join(",", on.Select(Name));
    }

    public override string Normalize(string? stored) => Stored(Read(stored));
}
