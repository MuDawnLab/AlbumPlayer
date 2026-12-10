using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>How the player draws a moving picture that is shown smaller than it is stored.</summary>
/// <param name="Plain">The last making-smaller is done the plain way (see <see cref="Drawing"/>).</param>
/// <param name="Part">Before anything else the stored picture is made this much of its size (1: left as it is).</param>
public readonly record struct DrawPlan(bool Plain, double Part) {
    public static readonly DrawPlan Fine = new(false, 1);
    public bool Smaller => Part < 1;
}

/// <summary>
/// Lightweight scaling for high-resolution videos (<see cref="AppSettings.LightDrawing"/>). A video stored larger than the display costs the GPU the stored
/// size, not the shown one, unless it is told otherwise.
///
/// Two things are done, both only while a moving picture is shown smaller than it is stored:
/// 1. The player makes the picture smaller the plain way (bilinear) instead of its fine way (hermite, corrected, in
///    linear light: three passes over the stored picture). Down to about half size the plain way still reads every
///    stored dot.
/// 2. Where that is not enough, a shader makes the stored picture smaller before anything else is done with it
///    (on its brightness part as it comes from the decoder; the color part of a video is stored at half size
///    anyway), so the color step, the adjustments, the turn and the last scaling all work on fewer dots. Below
///    0.45 of its size it is halved: there the plain way would skip dots. A turned picture is always made as
///    small as it shows (in steps, never smaller than shown): the turn and the adjustments work on the stored
///    picture, which is what made a turned 4K video stutter.
///
/// Measured with `AlbumPlayer.Checks mpvlight` and `mpvsmall` on a real 3840x2160 video at 60 scenes a second (AV1) on the
/// laptop's built-in graphics, milliseconds of graphics work a scene (16.7 is all there is), fine -> light: in
/// 1920x1080: 8.1 -> 1.9; brighter and more contrast 11.2 -> 4.1; that and turned 5 degrees 34.8 -> 8.4; turned 20
/// degrees 43.1 -> 12.9 in 2560x1440: 10.6 -> 2.1; brighter 16.1 -> 6.5; turned 5 degrees 28.2 -> 14.8; turned 20
/// degrees 38.9 -> 9.3 in 1280x720: 7.2 -> 2.9; brighter 8.6 -> 3.7 The picture, a paused scene against the fine way:
/// 0.3 to 0.5 of 255 apart on average, 0.1 to 0.4% of the numbers by more than 8 (in 1280x720 without the halving it
/// would be 1.5 and 1.9%). Stills are left alone (one picture costs nothing to draw finely), and so is a picture at
/// its own size or enlarged. Tried and left out: the corrected scalers without linear light (no cheaper), the turn
/// drawn straight at the shown size (no steady gain over the shader above), and a hardware filter that makes frames
/// smaller right after decoding (d3d11vpp with a scale: the player stopped answering). (Still left out for 4K videos. Nothing
/// that was found says why it stopped answering, and the bundled player is the same one.)
///
/// For a 4K video (<see cref="FourKClass"/>) the person may choose the size (<see cref="DrawWay.Size"/>: as
/// above, always a percent of their own, or never smaller) and the last making-smaller (plain, fine, or fine until it
/// stutters). Below half its size a picture is halved first and then made smaller again by the rest (<see
/// cref="Options"/>), so every pass reads every dot it stands for; an upright picture shown at less than 0.225 of its
/// size is quartered the same way.
/// </summary>
public static class Drawing {
    public const string SmallerFile = "smaller-2.glsl";

    static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>The player's scaler options for the fine way (its own first values) and for the plain way.</summary>
    public static IReadOnlyList<(string Name, string Value)> ScalerOptions(bool plain) => plain
        ? [("dscale", "bilinear"), ("correct-downscaling", "no"), ("linear-downscaling", "no")]
        : [("dscale", "hermite"), ("correct-downscaling", "yes"), ("linear-downscaling", "yes")];

    /// <summary>The numbers the "smaller" shader is given: the part of the first pass, and of the second (1: none). Under half, the
    /// first halves and the second makes that smaller by the rest, so no pass skips dots.</summary>
    public static string Options(DrawPlan plan) => !plan.Smaller ? "" : plan.Part >= 0.5 ? "gj_f=" + N(plan.Part) + ",gj_g=1" : "gj_f=0.5,gj_g=" + N(plan.Part / 0.5);

    /// <summary>A video the "4K" settings are for: about 1440p or more dots (a vertical 4K video too).</summary>
    public static bool FourKClass(double width, double height) => width * height >= 2560.0 * 1440 * 0.95;

    // A turned picture is made as small as it shows in these steps; an upright one is only ever halved, or quartered.
    static readonly double[] Parts = [0.25, 0.3125, 0.375, 0.4375, 0.5, 0.625, 0.75, 0.875];
    const double HalfBelow = 0.45, QuarterBelow = 0.225, Slack = 0.03;

    /// <summary>
    /// What to do for a picture of which one stored dot is shown <paramref name="scale"/> dots wide.
    /// <paramref name="before"/> is what was being done: a size right at a line does not flip back and forth.
    /// </summary>
    /// <param name="way">How a 4K video is to be drawn (null: as every other video, the light way above).</param>
    public static DrawPlan For(bool wanted, bool moving, bool turned, double scale, DrawPlan before, DrawWay? way = null) {
        if (!wanted || !moving || scale <= 0) return DrawPlan.Fine;
        var w = way ?? DrawWay.Usual;
        bool smaller = before != DrawPlan.Fine ? scale < 1.02 : scale < 0.975;
        if (!smaller) return DrawPlan.Fine;
        if (w.Size == AppSettings.FourKNone) return new DrawPlan(w.Plain, 1);
        if (w.Size == AppSettings.FourKFixed) return new DrawPlan(w.Plain, Math.Clamp(w.FixedPart, 0.25, 1));
        if (!turned) {
            double quarter = before.Part == 0.25 ? QuarterBelow + Slack : QuarterBelow, half = before.Part == 0.5 ? HalfBelow + Slack : HalfBelow;
            return new DrawPlan(w.Plain, scale <= quarter ? 0.25 : scale <= half ? 0.5 : 1);
        }
        // The part in use stays while the picture is not enlarged by more than a little and the next smaller part
        // would not do either.
        int was = Array.IndexOf(Parts, before.Part);
        if (was >= 0 && scale <= before.Part + Slack && (was == 0 || scale > Parts[was - 1] - Slack)) return new DrawPlan(w.Plain, before.Part);
        foreach (double part in Parts) if (scale <= part) return new DrawPlan(w.Plain, part);
        return new DrawPlan(w.Plain, 1);
    }

    /// <summary>
    /// Makes the stored picture smaller before the player does anything else with it: one reading between the
    /// dots for each dot of the result (at half size that is the average of four).
    /// </summary>
    public const string Smaller = """
        //!PARAM gj_f
        //!TYPE float
        0.5
        //!PARAM gj_g
        //!TYPE float
        1.0
        //!HOOK LUMA
        //!HOOK RGB
        //!HOOK XYZ
        //!BIND HOOKED
        //!WIDTH HOOKED.w gj_f *
        //!HEIGHT HOOKED.h gj_f *
        //!DESC GanJik smaller
        vec4 hook() { return HOOKED_tex(HOOKED_pos); }

        //!HOOK LUMA
        //!HOOK RGB
        //!HOOK XYZ
        //!BIND HOOKED
        //!WHEN gj_g 1 <
        //!WIDTH HOOKED.w gj_g *
        //!HEIGHT HOOKED.h gj_g *
        //!DESC GanJik smaller again
        vec4 hook() { return HOOKED_tex(HOOKED_pos); }

        """;
}

/// <summary>How a 4K video is to be drawn (<see cref="Drawing.For"/>): <paramref name="Size"/> is AppSettings.DrawSize's value
/// (FourKAuto, FourKFixed, FourKNone), <paramref name="FixedPart"/> the part for FourKFixed, <paramref name="Plain"/> the plain way
/// of making it smaller.</summary>
public readonly record struct DrawWay(string Size, double FixedPart, bool Plain) {
    /// <summary>As every video that is not 4K is drawn: the steps of the light drawing, the plain way.</summary>
    public static readonly DrawWay Usual = new(AppSettings.FourKAuto, 0.5, true);
}
