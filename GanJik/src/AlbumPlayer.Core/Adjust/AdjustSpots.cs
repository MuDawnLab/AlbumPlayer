using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

public enum SpotShape { Box = 0, Ellipse = 1 }

/// <summary>
/// One spot of the picture that is adjusted on its own: a box or an ellipse with the same five values as the whole picture
/// and a soft edge (the old app's "only a part": AdjustAreas.cs and the kinds 'g' and 'o' of MotionDraw.cs). Called a spot
/// everywhere in the program: a "part" is a piece of time here, an "area" the box that says where to cut.
/// </summary>
/// <param name="Place">Where it is, as parts of the upright picture, in the picture turned by <paramref name="Turn"/>
/// degrees (the view's turn when it was drawn), as a <see cref="DrawnArea"/>: so it sits still on the picture.</param>
/// <param name="Feather">How soft its edge is, 0..100: the edge is as wide, inward and outward, as this much of half its smaller side.</param>
public sealed record AdjustSpot(SpotShape Shape, RectD Place, double Turn, AdjustValues Values, int Feather) {
    /// <summary>As many as there can be (the old app's MaxAreas).</summary>
    public const int Most = 8;
    public const int FirstFeather = 30;
    /// <summary>What the first one begins with: a little brighter, so that it shows at once.</summary>
    public static AdjustValues FirstValues => new(Light.Encode(20, LightStyle.Soft));

    public DrawnArea Area => new(Place, Turn);
    /// <summary>It changes something of the picture.</summary>
    public bool Shows => !Values.IsIdentity && !Place.IsEmpty;

    /// <summary>The same in the numbers it is kept in. (The bright areas, the dark areas and vibrance are the whole picture's only.)</summary>
    public AdjustSpot Tidy() => this with {
        Shape = Shape == SpotShape.Ellipse ? SpotShape.Ellipse : SpotShape.Box,
        Place = new RectD(Kept(Place.X), Kept(Place.Y), Kept(Place.Width), Kept(Place.Height)),
        Turn = CoverPlan.NormalTurn(Turn), Values = Values.Clamped().WithoutMore(), Feather = Math.Clamp(Feather, 0, 100),
    };

    static double Kept(double v) => Math.Round(v, 5);
}

/// <summary>
/// The spots of a picture, in the order they are put on it: the whole picture's adjustments come first, then each spot on
/// the picture as it is after the ones before it (the old app's order). It never changes; another list is another one of
/// these, and two with the same spots are equal. It is written as text (one value of a thumbnail's record): "s1", then for
/// each spot | its kind (g: a box, o: an ellipse), place, turn and, after ~, its five values and its soft edge.
/// </summary>
public sealed class AdjustSpots : IEquatable<AdjustSpots> {
    public static readonly AdjustSpots None = new([]);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public IReadOnlyList<AdjustSpot> All { get; }
    /// <summary>Those that change something.</summary>
    public IReadOnlyList<AdjustSpot> Showing { get; }
    public string Text { get; }

    AdjustSpots(AdjustSpot[] all) {
        All = all;
        Showing = all.Where(s => s.Shows).ToArray();
        Text = Write(all);
    }

    public bool IsEmpty => All.Count == 0;
    public bool Shows => Showing.Count > 0;

    public static AdjustSpots Of(IEnumerable<AdjustSpot> spots) {
        var all = spots.Where(s => double.IsFinite(s.Place.X + s.Place.Y + s.Place.Width + s.Place.Height)).Select(s => s.Tidy()).Where(s => !s.Place.IsEmpty).Take(AdjustSpot.Most).ToArray();
        return all.Length == 0 ? None : new AdjustSpots(all);
    }

    /// <summary>What a made picture is used again by; "" where nothing of it shows.</summary>
    public string LookKey() => Shows ? Write(Showing) + ":" + Light.Rule.ToString(Inv) : "";

    static string Write(IReadOnlyList<AdjustSpot> all) {
        if (all.Count == 0) return "";
        var text = new StringBuilder("s1");
        foreach (var s in all) {
            text.Append('|').Append(s.Shape == SpotShape.Ellipse ? 'o' : 'g');
            foreach (double v in new[] { s.Place.X, s.Place.Y, s.Place.Width, s.Place.Height, s.Turn }) text.Append(',').Append(v.ToString("0.#####", Inv));
            text.Append(",~").Append(s.Values.KeyText()).Append(':').Append(s.Feather.ToString(Inv));
        }
        return text.ToString();
    }

    /// <summary>What was written; what can't be read of it is left out.</summary>
    public static AdjustSpots Parse(string? text) {
        if (string.IsNullOrEmpty(text)) return None;
        var entries = text.Split('|');
        if (entries[0] != "s1") return None;
        var found = new List<AdjustSpot>();
        for (int i = 1; i < entries.Length && found.Count < AdjustSpot.Most; i++) {
            var fields = entries[i].Split(',');
            if (fields.Length != 7 || fields[0] is not ("g" or "o") || !fields[6].StartsWith('~')) continue;
            var numbers = new double[5];
            bool good = true;
            for (int n = 0; n < 5 && good; n++) good = double.TryParse(fields[1 + n], NumberStyles.Float, Inv, out numbers[n]) && double.IsFinite(numbers[n]);
            int colon = fields[6].LastIndexOf(':');
            if (!good || numbers[2] <= 0 || numbers[3] <= 0 || colon < 1) continue;
            if (!AdjustValues.TryParse(fields[6][1..colon], out var values) || !int.TryParse(fields[6].AsSpan(colon + 1), NumberStyles.Integer, Inv, out int feather)) continue;
            found.Add(new AdjustSpot(fields[0] == "o" ? SpotShape.Ellipse : SpotShape.Box, new RectD(numbers[0], numbers[1], numbers[2], numbers[3]), numbers[4], values, feather));
        }
        return Of(found);
    }

    public bool Equals(AdjustSpots? other) => other is not null && Text == other.Text;
    public override bool Equals(object? other) => Equals(other as AdjustSpots);
    public static bool operator ==(AdjustSpots? a, AdjustSpots? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(AdjustSpots? a, AdjustSpots? b) => !(a == b);
    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);
    public override string ToString() => Text;
}

/// <summary>Where the dots of an image are on the upright picture: u and v are parts of its width and height, of the place
/// (x, y) in dots of the image. <paramref name="Aspect"/>: the upright picture's shape, width over height.</summary>
public readonly record struct SpotMap(double Ux, double Uy, double U0, double Vx, double Vy, double V0, double Aspect) {
    /// <summary>An image that is the whole upright picture.</summary>
    public static SpotMap Whole(int width, int height) => new(1.0 / Math.Max(1, width), 0, 0, 0, 1.0 / Math.Max(1, height), 0, (double)Math.Max(1, width) / Math.Max(1, height));

    /// <summary>The whole picture as it is stored, for a video that says it is to be turned this far (clockwise) to stand
    /// upright. u and v of a place in parts of the stored picture.</summary>
    public static SpotMap Stored(int metaRotate, double uprightAspect) => ((metaRotate % 360 + 360) % 360) switch {
        90 => new(0, -1, 1, 1, 0, 0, uprightAspect),
        180 => new(-1, 0, 1, 0, -1, 1, uprightAspect),
        270 => new(0, 1, 0, -1, 0, 1, uprightAspect),
        _ => new(1, 0, 0, 0, 1, 0, uprightAspect),
    };

    /// <summary>What a plan cuts out, made this big (a thumbnail, its few seconds, a moving picture): the same arithmetic as
    /// CoverRender.Render draws it with and FilterText.Cut cuts it with.</summary>
    public static SpotMap Of(CoverPlan plan, int width, int height) {
        double a = plan.Turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        // From the image's middle, in dots of the source, then turned back.
        double acrossX = (double)plan.CutWidth / Math.Max(1, width), downY = (double)plan.CutHeight / Math.Max(1, height);
        double w = Math.Max(1, plan.SourceWidth), h = Math.Max(1, plan.SourceHeight);
        double x0 = -plan.CutWidth / 2.0, y0 = -plan.CutHeight / 2.0;
        return new SpotMap(cos * acrossX / w, sin * downY / w, (plan.MiddleX + cos * x0 + sin * y0) / w,
            -sin * acrossX / h, cos * downY / h, (plan.MiddleY - sin * x0 + cos * y0) / h, w / h);
    }

    /// <summary>The same for an image whose place (x, y) is this one's (xx·x + xy·y + x0, yx·x + yy·y + y0).</summary>
    public SpotMap Through(double xx, double xy, double x0, double yx, double yy, double y0) => new(
        Ux * xx + Uy * yx, Ux * xy + Uy * yy, Ux * x0 + Uy * y0 + U0,
        Vx * xx + Vy * yx, Vx * xy + Vy * yy, Vx * x0 + Vy * y0 + V0, Aspect);
}

/// <summary>
/// How much of a spot a place gets (0..1): the one formula of all three ways a spot is put on a picture. Our own code works
/// it out here, the player's shader in <see cref="SpotShaders"/> (the same lines), and FFmpeg is given masks made here.
///
/// A place is taken into the spot's own frame, in heights of the picture: (a, b) from its middle, along its sides.
///   a box:      w = E(hx − |a|) · E(hy − |b|)
///   an ellipse: w = E(d), d the distance to its line: k0·(1 − k0)/k1, k0 = |(a/hx, b/hy)|, k1 = |(a/hx², b/hy²)|
/// E goes from 0 at −soft to 1 at +soft along a cubic of three pieces: exactly what the old app's three box blurs of a
/// sharp edge come to (AdjustAreas.Mask: three passes of a third of the soft edge each), and for a box the two ways
/// multiplied are exactly its blurred box.
/// </summary>
public readonly struct SpotPlace {
    /// <summary>The narrowest edge, in heights of the picture: at soft 0 the edge is smooth over about a dot each way.</summary>
    public const double Least = 0.001;

    // (a, b) = (Ax·x + Ay·y + A0, Bx·x + By·y + B0)
    public double Ax { get; init; }
    public double Ay { get; init; }
    public double A0 { get; init; }
    public double Bx { get; init; }
    public double By { get; init; }
    public double B0 { get; init; }
    public double Hx { get; init; }
    public double Hy { get; init; }
    public double Soft { get; init; }
    public bool Ellipse { get; init; }

    /// <summary>Of places given as parts of the upright picture.</summary>
    public static SpotPlace Of(AdjustSpot spot, double aspect) {
        double turn = spot.Turn * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn);
        double hx = spot.Place.Width * aspect / 2, hy = spot.Place.Height / 2;
        double mx = (spot.Place.X + spot.Place.Width / 2) * aspect, my = spot.Place.Y + spot.Place.Height / 2;
        return new SpotPlace {
            Ax = cos * aspect, Ay = -sin, A0 = -(cos * mx - sin * my), Bx = sin * aspect, By = cos, B0 = -(sin * mx + cos * my),
            Hx = hx, Hy = hy, Soft = Math.Max(spot.Feather / 100.0 * Math.Min(hx, hy), Least), Ellipse = spot.Shape == SpotShape.Ellipse,
        };
    }

    /// <summary>The same of places in dots of an image.</summary>
    public static SpotPlace Of(AdjustSpot spot, SpotMap map) {
        var p = Of(spot, map.Aspect);
        return p with {
            Ax = p.Ax * map.Ux + p.Ay * map.Vx, Ay = p.Ax * map.Uy + p.Ay * map.Vy, A0 = p.Ax * map.U0 + p.Ay * map.V0 + p.A0,
            Bx = p.Bx * map.Ux + p.By * map.Vx, By = p.Bx * map.Uy + p.By * map.Vy, B0 = p.Bx * map.U0 + p.By * map.V0 + p.B0,
        };
    }

    static double Edge(double d, double soft) {
        double s = Math.Clamp(d / soft, -1, 1) * 1.5, t = Math.Abs(s);
        if (t <= 0.5) return 0.5 + s * (0.75 - s * s / 3);
        t = 1.5 - t;
        double e = t * t * t / 6;
        return s > 0 ? 1 - e : e;
    }

    public double Weight(double x, double y) {
        double a = Ax * x + Ay * y + A0, b = Bx * x + By * y + B0;
        if (Ellipse) {
            double nx = a / Hx, ny = b / Hy, k0 = Math.Sqrt(nx * nx + ny * ny), k1 = Math.Sqrt(nx / Hx * (nx / Hx) + ny / Hy * (ny / Hy));
            return Edge(k1 > 1e-6 ? k0 * (1 - k0) / k1 : Soft, Soft);
        }
        return Edge(Hx - Math.Abs(a), Soft) * Edge(Hy - Math.Abs(b), Soft);
    }

    /// <summary>The weight of a dot as a mask has it, 0..255 (a dot's own place is its middle).</summary>
    public byte Mask(int x, int y) => (byte)(Weight(x + 0.5, y + 0.5) * 255 + 0.5);

    /// <summary>The dots of an image this big that it reaches (a box around them), empty when it reaches none.</summary>
    public (int X, int Y, int Width, int Height) Bounds(int width, int height) {
        double det = Ax * By - Ay * Bx;
        if (Math.Abs(det) < 1e-30 || width < 1 || height < 1) return default;
        // (An ellipse's distance is worked out from its middle, and reaches a little farther than the soft edge along its longer way.)
        double reach = Soft * (Ellipse ? Math.Max(1, Math.Max(Hx, Hy) / Math.Max(1e-9, Math.Min(Hx, Hy))) : 1);
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) {
            double a = sx * (Hx + reach) - A0, b = sy * (Hy + reach) - B0;
            double x = (By * a - Ay * b) / det, y = (Ax * b - Bx * a) / det;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        int x0 = (int)Math.Clamp(Math.Floor(left) - 1, 0, width), y0 = (int)Math.Clamp(Math.Floor(top) - 1, 0, height);
        int x1 = (int)Math.Clamp(Math.Ceiling(right) + 1, 0, width), y1 = (int)Math.Clamp(Math.Ceiling(bottom) + 1, 0, height);
        return x1 <= x0 || y1 <= y0 ? default : (x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Room around those dots, so that sharpening near the edge sees the same dots in all ways (the old app's Pad).</summary>
    public const int Pad = 16;

    public static (int X, int Y, int Width, int Height) Padded((int X, int Y, int Width, int Height) b, int width, int height) {
        int x = Math.Max(0, b.X - Pad), y = Math.Max(0, b.Y - Pad);
        return (x, y, Math.Min(width, b.X + b.Width + Pad) - x, Math.Min(height, b.Y + b.Height + Pad) - y);
    }

    /// <summary>The mask of those dots, row by row.</summary>
    public byte[] Mask((int X, int Y, int Width, int Height) box) {
        var mask = new byte[box.Width * box.Height];
        var place = this;
        Parallel.For(0, box.Height, row => {
            for (int x = 0, at = row * box.Width; x < box.Width; x++) mask[at + x] = place.Mask(box.X + x, box.Y + row);
        });
        return mask;
    }
}
