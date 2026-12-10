using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

public enum MovingPlay { Forward = 0, Backward = 1, ThereAndBack = 2 }

/// <summary>
/// Everything that says how a moving picture (GIF, WebP, MP4) is made of a part of a video. The window that makes them
/// and the; key of the large view both hand one of these to the maker. Every number has its range here. The first
/// values are the person's: webp, high quality, 30 pictures a second, 1280.
/// </summary>
public sealed record MovingOptions {
    /// <summary>The three buttons of the quality, as the number they fill in.</summary>
    public const int High = 90, Normal = 75, Low = 55;
    /// <summary>What can be typed while "high frame rates" and "large sizes" are off in the options, and on.</summary>
    public const int UsualRate = 30, HighestRate = 60, UsualSide = 1280, LargestSide = 3840, SmallestSide = 240;
    /// <summary>Programs show a GIF evenly only up to this many pictures a second.</summary>
    public const int GifRate = 50;

    public string Format { get; init; } = AppSettings.MovingWebp;
    public MovingPlay Play { get; init; }
    public double Speed { get; init; } = 1;
    public int Rate { get; init; } = 30;
    public int Side { get; init; } = 1280;
    public int Quality { get; init; } = High;
    /// <summary>As many pictures a second, and as big, as the original has.</summary>
    public bool RateOriginal { get; init; }
    public bool SideOriginal { get; init; }
    /// <summary>How often it plays (0: for ever). GIF and WebP only.</summary>
    public int Plays { get; init; }
    /// <summary>The last picture stands still this long before it begins again, in seconds.</summary>
    public double Hold { get; init; }
    /// <summary>Default loop crossfade duration in seconds.</summary>
    public const double FirstBlend = 0.02;
    /// <summary>The end melts into the beginning over this many seconds (0: not at all).</summary>
    public double Blend { get; init; }
    /// <summary>The file is made smaller until it is at most this big, in MB (0: whatever it is).</summary>
    public double LimitMb { get; init; }
    public bool FlipX { get; init; }
    public bool FlipY { get; init; }
    public bool Sound { get; init; } = true;
    /// <summary>One piece of text laid over it, where its middle is (parts of the picture) and how tall (% of the height).</summary>
    public string Text { get; init; } = "";
    public double TextX { get; init; } = 0.5;
    public double TextY { get; init; } = 0.88;
    public double TextSize { get; init; } = 8;
    public uint TextColor { get; init; } = 0xFFFFFFFF;
    public uint EdgeColor { get; init; } = 0xFF000000;
    /// <summary>How thick the letters' edge is, in % of their height.</summary>
    public double Edge { get; init; } = 8;
    /// <summary>The letters' font: "" the usual one, the name of one of ours, or "sys:" and a font of this computer.</summary>
    public string Font { get; init; } = "";
    /// <summary>A band behind the text: its color and how solid it is (%).</summary>
    public bool Band { get; init; }
    public uint BandColor { get; init; } = 0xFF000000;
    public double BandStrength { get; init; } = 60;

    public MovingOptions Clamped() => this with {
        Format = Format is AppSettings.MovingGif or AppSettings.MovingWebp or AppSettings.MovingMp4 ? Format : AppSettings.MovingWebp,
        Play = Enum.IsDefined(Play) ? Play : MovingPlay.Forward,
        Speed = In(Speed, 0.2, 4, 1), Rate = Math.Clamp(Rate, 1, HighestRate), Side = Math.Clamp(Side, 64, LargestSide),
        Quality = Math.Clamp(Quality, 1, 100), Plays = Math.Clamp(Plays, 0, 10000), Hold = In(Hold, 0, 30, 0), Blend = In(Blend, 0, 30, 0), LimitMb = In(LimitMb, 0, 4000, 0) is > 0 and < 0.01 ? 0.01 : In(LimitMb, 0, 4000, 0),
        Text = Text.Length > 200 ? Text[..200] : Text, TextX = In(TextX, 0, 1, 0.5), TextY = In(TextY, 0, 1, 0.88), TextSize = In(TextSize, 1, 60, 8), Edge = In(Edge, 0, 40, 8),
        Font = Font ?? "", BandStrength = In(BandStrength, 0, 100, 60),
    };

    static double In(double v, double lo, double hi, double otherwise) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : otherwise;

    public static int RateLimit(bool high) => high ? HighestRate : UsualRate;
    public static int SideLimit(bool large) => large ? LargestSide : UsualSide;

    /// <summary>What is really made: "as the original" as numbers, and never more pictures than a GIF can show.</summary>
    /// <param name="sourceRate">The original's pictures a second; 0 when not known.</param>
    /// <param name="cutPixels">The long side of what is cut out, in pixels of the original; 0 when not known.</param>
    public MovingOptions Effective(double sourceRate, double cutPixels, bool highRate, bool largeSide) {
        var o = this;
        if (o.RateOriginal) o = o with { Rate = Math.Min(Rounded(sourceRate), RateLimit(highRate)), RateOriginal = false };
        if (o.SideOriginal) o = o with { Side = Math.Min(OriginalSide(cutPixels, o.Side), SideLimit(largeSide)), SideOriginal = false };
        if (o.Format == AppSettings.MovingGif && o.Rate > GifRate) o = o with { Rate = GifRate };
        return o;
    }

    public static int Rounded(double rate) => rate > 0 && rate < int.MaxValue ? Math.Max(1, (int)Math.Round(rate, MidpointRounding.AwayFromZero)) : 30;
    public static int OriginalSide(double cutPixels, int otherwise) => cutPixels > 0 ? Math.Max(2, (int)Math.Round(cutPixels / 2) * 2) : otherwise;

    /// <summary>The sound goes in: an MP4 that plays forward, also with a stop at the end (the old app's WithSound).</summary>
    public bool TakesSound => Sound && Format == AppSettings.MovingMp4 && Play == MovingPlay.Forward;

    /// <summary>The end melts into the beginning: only where it plays forward and jumps back to the start (there and back
    /// meets its start by itself), not with a stop at the end, and where the sound goes in the sound comes first (it would
    /// be longer than the picture). The old app's UsesBlend.</summary>
    public bool UsesBlend => Blend > 0 && Play == MovingPlay.Forward && Hold <= 0 && !TakesSound;

    /// <summary>How many pictures melt, of this many, this many a second: counted here for the file, its length and the
    /// preview alike. Never more than a third (the old app's BlendCount); at least one whatever the rate.</summary>
    public int Melt(int pictures, double perSecond) => !UsesBlend || pictures < 3 || perSecond <= 0 ? 0
        : Math.Clamp((int)Math.Round(Blend * perSecond), 1, Math.Max(1, pictures / 3));

    // ----- what the quality number means in each kind of file -----
    //
    // The old app's numbers (MotionLook in MotionExtras.cs: WebpQuality, Mp4Crf, GifPalette, GifDither), number for number.
    // [High], [Normal] and [Low] are 90, 75 and 55 there too and have settings of their own; any other number goes by the
    // old app's rule for a number that was typed. (They were this program's own before: at [Normal] and [Low] a WebP was
    // made at 75 and 55 where the old app made it at 82 and 65, and an MP4 a step lower as well.)

    /// <summary>libwebp's quality.</summary>
    public int WebpQuality => Quality == Normal ? 82 : Quality == Low ? 65 : Quality;

    /// <summary>The crf the old app gave libx264: 17, 20 and 25 for the three, else from the number. (This program's
    /// encoder takes another number that looks the same: H264.QualityForCrf.)</summary>
    public int Mp4Crf => Quality == High ? 17 : Quality == Normal ? 20 : Quality == Low ? 25 : Math.Clamp((int)Math.Round(51 - Quality * 0.34), 14, 40);

    /// <summary>A GIF's colors: all 256 at [High] and [Normal], 128 at [Low]; else by the number.</summary>
    public int GifColors => Quality == High || Quality == Normal ? 256 : Quality == Low ? 128 : Quality >= 88 ? 256 : Math.Max(16, (int)Math.Round(Quality * 2.6));

    /// <summary>How a GIF's dots are spread.</summary>
    public string GifDither => Quality == High ? "sierra2_4a" : Quality == Normal ? "bayer:bayer_scale=4" : Quality == Low ? "bayer:bayer_scale=5"
        : Quality >= 85 ? "sierra2_4a" : "bayer:bayer_scale=" + (Quality >= 60 ? "4" : "5");

    /// <summary>The pictures of one way through the part.</summary>
    public int OneWay(double part) => Math.Max(1, (int)Math.Floor(part / Speed * Rate + 0.5));

    /// <summary>There and back shows neither of its two turning pictures twice, so it never stands still for a moment at its
    /// ends (the old app: "forward, then back without repeating the two turning frames, so the loop never stalls"). With
    /// fewer than three pictures there is nothing between the ends to come back through.</summary>
    public static bool TurnsOnce(int oneWay) => oneWay >= 3;

    /// <summary>The pictures of one round, before any of them melt.</summary>
    public int Whole(double part) {
        int one = OneWay(part);
        return Play != MovingPlay.ThereAndBack ? one : TurnsOnce(one) ? 2 * one - 2 : 2 * one;
    }

    /// <summary>How long the result is, for a part this long (both in seconds).</summary>
    public double Length(double part) {
        double once = Play == MovingPlay.ThereAndBack ? Whole(part) / (double)Rate : part / Speed;
        return Math.Max(0, once - BlendFor(part)) + Hold;
    }

    /// <summary>How many pictures the result has (a stop at the end is one that stays).</summary>
    public int Pictures(double part) => Math.Max(1, Whole(part) - Melt(Whole(part), Rate));

    /// <summary>How much shorter the melting makes it (seconds).</summary>
    public double BlendFor(double part) => Melt(Whole(part), Rate) / (double)Rate;

    /// <summary>A guide until the file is made (MB), from sizes measured on real videos: bytes a pixel of a picture.</summary>
    /// <param name="aspect">The cut's shape, width over height.</param>
    public double Guess(double part, double cutPixels, double aspect) {
        double side = cutPixels > 2 ? Math.Min(Side, cutPixels) : Side;
        double pixels = Math.Round(side * Math.Min(aspect, 1 / Math.Max(0.01, aspect))) * side * Pictures(part);
        double share = Math.Clamp((Quality - Low) / (double)(High - Low), 0, 1);
        var (low, normal, high) = Format switch { AppSettings.MovingGif => (0.33, 0.44, 0.52), AppSettings.MovingWebp => (0.03, 0.05, 0.07), _ => (0.02, 0.035, 0.05) };
        return Math.Max(0.01, pixels * (Quality == Normal ? normal : low + (high - low) * share) / 1048576);
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>How it is remembered (the text too: it is the person's own).</summary>
    public string ToStored() => string.Join("|", Format, ((int)Play).ToString(Inv), Speed.ToString("R", Inv), Rate.ToString(Inv), Side.ToString(Inv), Quality.ToString(Inv),
        Plays.ToString(Inv), Hold.ToString("R", Inv), Blend.ToString("R", Inv), LimitMb.ToString("R", Inv), FlipX ? "1" : "0", FlipY ? "1" : "0", Sound ? "1" : "0",
        TextX.ToString("R", Inv), TextY.ToString("R", Inv), TextSize.ToString("R", Inv), TextColor.ToString(Inv), EdgeColor.ToString(Inv), Edge.ToString("R", Inv),
        RateOriginal ? "1" : "0", SideOriginal ? "1" : "0", Font.Replace('|', ' '), Band ? "1" : "0", BandColor.ToString(Inv), BandStrength.ToString("R", Inv), "1");

    // Legacy default values for migrating older saved presets.
    const string OldFormat = AppSettings.MovingGif;
    const int OldRate = 15, OldSide = 720, OldQuality = 80;

    /// <summary>What was remembered; the first values for anything that can't be read. What an earlier version remembered
    /// (it had fewer values) keeps every value that was changed; one still at that version's own first value moves to
    /// today's first value.</summary>
    public static MovingOptions Parse(string? stored, MovingOptions first) {
        var p = (stored ?? "").Split('|');
        if (p.Length != 19 && p.Length != 25 && p.Length != 26) return first.Clamped();
        double D(int i, double otherwise) => double.TryParse(p[i], NumberStyles.Float, Inv, out double v) ? v : otherwise;
        int I(int i, int otherwise) => int.TryParse(p[i], NumberStyles.Integer, Inv, out int v) ? v : otherwise;
        uint U(int i, uint otherwise) => uint.TryParse(p[i], NumberStyles.Integer, Inv, out uint v) ? v : otherwise;
        var o = first with {
            Format = p[0], Play = (MovingPlay)I(1, 0), Speed = D(2, 1), Rate = I(3, first.Rate), Side = I(4, first.Side), Quality = I(5, first.Quality), Plays = I(6, 0), Hold = D(7, 0),
            Blend = D(8, 0), LimitMb = D(9, 0), FlipX = p[10] == "1", FlipY = p[11] == "1", Sound = p[12] == "1", TextX = D(13, 0.5), TextY = D(14, 0.88), TextSize = D(15, 8),
            TextColor = U(16, 0xFFFFFFFF), EdgeColor = U(17, 0xFF000000), Edge = D(18, 8),
        };
        // Migrate legacy presets (< 26 fields) where smooth loop defaulted to off; newer presets store field 26 explicitly.
        if (p.Length < 26 && o.Blend <= 0) o = o with { Blend = first.Blend };
        if (p.Length >= 25) o = o with { RateOriginal = p[19] == "1", SideOriginal = p[20] == "1", Font = p[21], Band = p[22] == "1", BandColor = U(23, 0xFF000000), BandStrength = D(24, 60) };
        else o = o with { Format = o.Format == OldFormat ? first.Format : o.Format, Rate = o.Rate == OldRate ? first.Rate : o.Rate, Side = o.Side == OldSide ? first.Side : o.Side, Quality = o.Quality == OldQuality ? first.Quality : o.Quality };
        return o.Clamped();
    }
}
