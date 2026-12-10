using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// The text FFmpeg is given to do to a video what our own code does to a picture: cut and turn it the way a cover
/// is cut (<see cref="CoverPlan"/>), and put the adjustments on it (<see cref="ColorAdjust"/>). Made files (the few
/// seconds of video under a cover now, GIFs and MP4s at step 6) all get their text from here.
///
/// What was measured at step 4 (FFmpeg n8.1, the old app's GPL build beside the bundled LGPL one): - The GPL-only eq
/// filter does not use the table its source also has (256·(c·(v/255−0.5)+0.5)); with gamma 1 it works in whole
/// numbers, ((v·⌊c·4096⌋) >> 12) + 127 − ⌊c·4096⌋/32, and is 0.83 of 255 away from our own table on average, 3 at
/// most. Our own code, the player's shader and the old app's covers all use the table, so that is what lutyuv is given
/// here: 154,368 of 154,368 values equal to <see cref="ColorAdjust"/>. - The brightness curve written as a formula
/// (the old app's lutrgb text) is off by one in 118 of 153,600 values (pow against exp·log, numbers written with 8
/// decimals). So every curve is handed over as its table, value by value, and no formula is left for FFmpeg to work
/// out. - The curve goes on the greatest and the least of red, green and blue only (<see cref="Light"/>), which no
/// table on each color can do. Measured on 600,000 made-up colors against our own code: the curve by a table and the
/// one between put right by a lut3d after it is up to 33 of 255 off (what the curve pressed together in 8 bits is
/// gone), one lut3d with the curve in it is 1 off at most but takes 40 to 50 ms a 1080p picture on one thread, and
/// <see cref="Brightness"/> is 1 off at most (0.07 on average) and takes about 4. - FFmpeg's own change from RGB to
/// YUV and back differs from the whole-number arithmetic of our code by 1 in about a tenth of the values, whatever its
/// flags. Tables can't change that; a whole picture adjusted by FFmpeg is therefore "within a step or two of 255" of
/// ours, like the player's shader, never bit for bit.
/// </summary>
public static class FilterText {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(double v) => v.ToString("R", Inv);

    /// <summary>
    /// A table of 256 values as an expression of "val": a tree of if(lt(val,N),…,…) that is looked up, not worked
    /// out, so FFmpeg's result is the table itself. Runs of one value take one leaf.
    /// </summary>
    public static string Table(ReadOnlySpan<byte> table) {
        if (table.Length != 256) throw new ArgumentException("a table has 256 values", nameof(table));
        var text = new StringBuilder(2048);
        Node(text, table, 0, 256);
        return text.ToString();
    }

    static void Node(StringBuilder text, ReadOnlySpan<byte> table, int from, int to) {
        bool same = true;
        for (int i = from + 1; i < to; i++) if (table[i] != table[from]) { same = false; break; }
        if (same) { text.Append(table[from].ToString(Inv)); return; }
        int middle = (from + to) / 2;
        text.Append("if(lt(val,").Append(middle.ToString(Inv)).Append("),");
        Node(text, table, from, middle);
        text.Append(',');
        Node(text, table, middle, to);
        text.Append(')');
    }

    /// <summary>The table contrast puts on Y and saturation puts on Cb and Cr (the same arithmetic as <see cref="ColorAdjust.Apply"/>).</summary>
    public static byte[] ToneTable(double factor) {
        var table = new byte[256];
        for (int v = 0; v < 256; v++) table[v] = (byte)Math.Clamp((int)((((v / 255.0) - 0.5) * factor + 0.5) * 256.0), 0, 255);
        return table;
    }

    /// <summary>
    /// A brightness table put on the greatest and the least of red, green and blue, with all three keeping their places
    /// between those two, as <see cref="Light.Keep"/> does it: each color becomes a gray picture of its own, the greatest and
    /// the least of the three are found (lighten, darken), and (c − lo)/(hi − lo) of 255 says how much of the way from
    /// the table's lo to its hi a color goes (subtract, divide, maskedmerge). It takes one picture of red, green and
    /// blue planes and gives one, so it stands between other steps like any of them; its labels begin with "gj".
    /// The last step brings the picture's own notes back (how long it stays, what its colors are): mergeplanes drops them.
    /// </summary>
    /// <param name="labels">What its labels begin with: another beginning for each time it stands in one graph.</param>
    public static string Brightness(ReadOnlySpan<byte> table, string labels = "gj") {
        string curve = "lut=c0='" + Table(table) + "'";
        const string Lighter = "blend=all_mode=lighten", Darker = "blend=all_mode=darken", Minus = "blend=all_mode=subtract", Over = "blend=all_mode=divide";
        string text = "split[gjown][gjall];[gjall]extractplanes=r+g+b[gjr][gjg][gjb];" +
            "[gjr]split=3[gjr1][gjr2][gjr3];[gjg]split=3[gjg1][gjg2][gjg3];[gjb]split=3[gjb1][gjb2][gjb3];" +
            "[gjr1][gjg1]" + Lighter + "[gjh];[gjh][gjb1]" + Lighter + ",split[gjh1][gjh2];" +
            "[gjr2][gjg2]" + Darker + "[gjl];[gjl][gjb2]" + Darker + ",split=5[gjl1][gjl2][gjl3][gjl4][gjl5];" +
            "[gjh1][gjl1]" + Minus + ",split=3[gjw1][gjw2][gjw3];" +
            "[gjh2]" + curve + ",split=3[gjm1][gjm2][gjm3];[gjl2]" + curve + ",split=3[gjn1][gjn2][gjn3];" +
            "[gjr3][gjl3]" + Minus + "[gjr4];[gjr4][gjw1]" + Over + "[gjr5];[gjn1][gjm1][gjr5]maskedmerge[gjr6];" +
            "[gjg3][gjl4]" + Minus + "[gjg4];[gjg4][gjw2]" + Over + "[gjg5];[gjn2][gjm2][gjg5]maskedmerge[gjg6];" +
            "[gjb3][gjl5]" + Minus + "[gjb4];[gjb4][gjw3]" + Over + "[gjb5];[gjn3][gjm3][gjb5]maskedmerge[gjb6];" +
            "[gjg6][gjb6][gjr6]mergeplanes=0x001020:gbrp[gjnew];[gjown][gjnew]blend=all_mode=normal:all_opacity=0";
        return labels == "gj" ? text : text.Replace("[gj", "[" + labels, StringComparison.Ordinal);
    }

    /// <summary>
    /// Vibrance (<see cref="ColorAdjust.VibranceFactor"/>) on a picture of Y, Cb and Cr planes (yuv444p): Cb and Cr are each made
    /// from both by lut2, whose text works the factor out with the same numbers in the same order as our own code, double by double
    /// (st and ld keep what is worked out once; x is the plane made, y the other), so its 65,536 values are those of
    /// <see cref="ColorAdjust.VibranceTables"/>. Y goes through as it is. Its labels begin with what is given and "v".
    /// </summary>
    public static string Vibrance(int vibrance, string labels = "gj") {
        double a = Math.Clamp(vibrance, -100, 100) / 100.0;
        string share = a > 0 ? N(MathParams.Current.VibranceSkin) : "0", l = labels + "v";
        // x and y as u and v (Cb made) or as v and u (Cr made): the skin's line is 0.722·v − 0.692·u either way.
        string Of(bool cb) => "st(0,x-128);st(1,y-128);st(2,sqrt(ld(0)*ld(0)+ld(1)*ld(1)));st(3,1-min(ld(2)/96,1));" +
            "st(4,clip(((" + (cb ? "0.722*ld(1)-0.692*ld(0)" : "0.722*ld(0)-0.692*ld(1)") + ")/max(ld(2),1)-0.8)*5,0,1));" +
            "clip(floor(128+ld(0)*(1+" + N(a) + "*(ld(3)*ld(3))*(1-" + share + "*(ld(4)*ld(4))))+0.5),0,255)";
        return "split[" + l + "own][" + l + "all];[" + l + "all]extractplanes=y+u+v[" + l + "y][" + l + "u][" + l + "v];" +
            "[" + l + "u]split[" + l + "u1][" + l + "u2];[" + l + "v]split[" + l + "v1][" + l + "v2];" +
            "[" + l + "u1][" + l + "v1]lut2=c0='" + Of(true) + "'[" + l + "u3];[" + l + "v2][" + l + "u2]lut2=c0='" + Of(false) + "'[" + l + "v3];" +
            "[" + l + "y][" + l + "u3][" + l + "v3]mergeplanes=0x001020:yuv444p[" + l + "new];[" + l + "own][" + l + "new]blend=all_mode=normal:all_opacity=0";
    }

    /// <summary>
    /// The steps that put these adjustments on a picture, in the order our own code does them: brightness →
    /// color temperature → (BT.601 limited YUV) contrast on Y, saturation on Cb and Cr → sharpen Y → back.
    /// Whatever comes in is taken as it is and RGB comes out; nothing at all for no adjustment.
    /// </summary>
    public static List<string> Adjust(AdjustValues values, string labels = "gj") {
        values = values.Clamped();
        var steps = new List<string>();
        if (values.IsIdentity) return steps;
        // (The light and the dark parts are in the brightness table: Light.Tones. With both 0 it is the table it always was.)
        bool light = values.Brightness != 0 || values.Highlights != 0 || values.Shadows != 0;
        if (light || values.Temperature != 0) steps.Add("format=gbrp");
        if (light) {
            steps.Add(Brightness(Light.Table(values.Brightness, values.Numbers, values.Highlights, values.Shadows), labels));
        }
        if (values.Temperature != 0) {
            var (kelvin, mix) = ColorAdjust.TemperatureMix(values.Temperature);
            steps.Add("colortemperature=temperature=" + kelvin.ToString(Inv) + ":mix=" + N(mix) + ":pl=1");
        }
        if (values.Contrast != 0 || values.Saturation != 0 || values.Sharpness > 0 || values.Vibrance != 0) {
            // The matrix is said outright: left to itself FFmpeg would pick one by the picture's size.
            steps.Add("scale=out_color_matrix=bt601:out_range=tv");
            steps.Add("format=yuv444p");
            if (values.Vibrance != 0) steps.Add(Vibrance(values.Vibrance, labels));
            var planes = new List<string>(3);
            if (values.Contrast != 0) planes.Add("y='" + Table(ToneTable(ColorAdjust.ContrastFactor(values.Contrast))) + "'");
            if (values.Saturation != 0) {
                string color = Table(ToneTable(ColorAdjust.SaturationFactor(values.Saturation)));
                planes.Add("u='" + color + "'");
                planes.Add("v='" + color + "'");
            }
            if (planes.Count > 0) steps.Add("lutyuv=" + string.Join(":", planes));
            if (values.Sharpness > 0) steps.Add("unsharp=lx=5:ly=5:la=" + N(ColorAdjust.SharpnessAmount(values.Sharpness)) + ":cx=5:cy=5:ca=0");
            steps.Add("scale=in_color_matrix=bt601:in_range=tv");
            steps.Add("format=gbrp");
        }
        return steps;
    }

    /// <summary>
    /// The part of a graph that puts spots on a picture of RGB planes (<see cref="ColorAdjust.ApplySpots"/> in FFmpeg's steps):
    /// for each in its turn, the dots it reaches and a little around them are cut out and adjusted as any picture is, what was
    /// there and what came of it are merged by the spot's mask, and that is laid back where it was cut out. The picture's own
    /// notes (how long it stays, what its colors are) are those of the one it is laid on.
    /// The masks are inputs of their own, one picture each; their time is made long ago, so that they are there before the first
    /// picture of the video whatever its time is, and stay for all of it.
    /// </summary>
    public static string Spots(IReadOnlyList<SpotCut> spots, int width, int height, string from, string to) {
        var graph = new StringBuilder();
        for (int i = 0; i < spots.Count; i++) {
            var (b, values, input) = spots[i];
            var r = SpotPlace.Padded(b, width, height);
            string id = "sp" + i.ToString(Inv), next = i == spots.Count - 1 ? to : id + "z";
            graph.Append(Inv, $";[{from}]split=3[{id}a][{id}b][{id}c];[{id}b]crop={r.Width}:{r.Height}:{r.X}:{r.Y}:exact=1,")
                .Append(string.Join(",", Adjust(values, id)))
                .Append(Inv, $",crop={b.Width}:{b.Height}:{b.X - r.X}:{b.Y - r.Y}:exact=1[{id}d];[{id}c]crop={b.Width}:{b.Height}:{b.X}:{b.Y}:exact=1[{id}e];")
                .Append(Inv, $"[{input}:v]format=gbrp,setpts=PTS-3600/TB[{id}m];[{id}e][{id}d][{id}m]maskedmerge[{id}f];[{id}a][{id}f]overlay={b.X}:{b.Y}:format=gbrp[{next}]");
            from = next;
        }
        return graph.ToString();
    }

    /// <summary>
    /// The steps that cut a video the way a cover is cut and make it this big: the same whole numbers the still
    /// picture was made from. What is outside the picture is black (a cover has nothing outside: <see cref="CoverPlan.Inside"/>).
    /// </summary>
    public static List<string> Cut(CoverPlan plan, int width, int height) {
        var steps = new List<string>();
        int left = (int)Math.Round(plan.MiddleX - plan.CutWidth / 2.0), top = (int)Math.Round(plan.MiddleY - plan.CutHeight / 2.0);
        bool whole = !plan.Turned && left == 0 && top == 0 && plan.CutWidth == plan.SourceWidth && plan.CutHeight == plan.SourceHeight;
        if (!whole) {
            if (plan.Trimmed && plan.Turned) {
                // All of it is inside the picture, and it is turned by quarters: cut out first, then turned dot by dot.
                int across = plan.Sideways ? plan.CutHeight : plan.CutWidth, down = plan.Sideways ? plan.CutWidth : plan.CutHeight;
                CropAt(steps, across, down, (int)Math.Round(plan.MiddleX - across / 2.0), (int)Math.Round(plan.MiddleY - down / 2.0));
                if (plan.Sideways) steps.Add(plan.Turn > 0 ? "transpose=clock" : "transpose=cclock");
                else { steps.Add("hflip"); steps.Add("vflip"); }
            } else if (!plan.Overhangs) CropAt(steps, plan.CutWidth, plan.CutHeight, left, top);
            else {
                // The middle of the cut is made the middle of a bigger black picture; turning and cutting then both
                // work around the middle, which is how FFmpeg does them by itself.
                int halfX = (int)Math.Ceiling(Math.Max(plan.MiddleX, plan.SourceWidth - plan.MiddleX)), halfY = (int)Math.Ceiling(Math.Max(plan.MiddleY, plan.SourceHeight - plan.MiddleY));
                if (!plan.Turned) { halfX = Math.Max(halfX, plan.CutWidth / 2); halfY = Math.Max(halfY, plan.CutHeight / 2); }
                int x = (int)Math.Round(halfX - plan.MiddleX), y = (int)Math.Round(halfY - plan.MiddleY);
                steps.Add($"pad={halfX * 2}:{halfY * 2}:{x}:{y}:black");
                if (plan.Turned) steps.Add("rotate=" + N(plan.Turn * Math.PI / 180) + $":ow={plan.CutWidth}:oh={plan.CutHeight}:c=black");
                else {
                    // In the middle, where FFmpeg puts it by itself; an odd place is said, so that it is cut as any other is.
                    int middleLeft = (halfX * 2 - plan.CutWidth) / 2;
                    if ((middleLeft & 1) == 0) steps.Add($"crop={plan.CutWidth}:{plan.CutHeight}:exact=1");
                    else CropAt(steps, plan.CutWidth, plan.CutHeight, middleLeft, (halfY * 2 - plan.CutHeight) / 2);
                }
            }
        }
        if (width != plan.CutWidth || height != plan.CutHeight || whole && (width != plan.SourceWidth || height != plan.SourceHeight))
            steps.Add($"scale={width}:{height}:flags=bicubic");
        return steps;
    }

    /// <summary>
    /// The layouts that keep a color for every dot, one of which an odd left edge is cut in (<see cref="CropAt"/>). FFmpeg
    /// picks the one nearest to what comes in: the same kind of values, as many bits (measured with the bundled n8.1.3:
    /// yuv420p → yuv444p, yuvj420p → yuvj444p, 10 and 12 bits 4:2:0 and 4:2:2, nv12, p010 → yuv444p of as many bits; RGB
    /// and 4:4:4 stay as they are). No colors are worked out again on the way: no matrix is asked.
    /// </summary>
    const string EveryDot = "format=yuv444p|yuvj444p|yuv444p10le|yuv444p12le|yuv444p16le|yuva444p|gbrp|gbrp10le|gbrp12le|gbrp16le|gbrap|bgr0|rgb0|bgra|rgba|rgb24|bgr24|gray|gray10le|gray16le";

    /// <summary>
    /// A crop at this place. FFmpeg's crop moves where each part of the picture begins, and where colors are kept for
    /// every second dot it moves the colors half as far, in bytes: with more than 8 bits a value (or, in NV12, a pair of
    /// them) then begins in its middle at an odd left edge, corrupting chroma (e.g., 10/12-bit HEVC, NV12, and P010
    /// crops at an odd x-offset shift color planes by 2 to 6 dB). So an odd left edge is cut one dot
    /// further left, one dot wider (an even place, which every layout can begin at), the colors are made one for every dot
    /// there (<see cref="EveryDot"/>), and that one dot is cut off; 31 to 35 dB on those pictures, the same averages on
    /// the video. Every other crop is one step, as before.
    /// </summary>
    /// <summary>Whether this cut has an odd left edge (<see cref="CropAt"/>): what was made from it before 148 was read wrong
    /// when <see cref="OddEdgeHurt"/> says so of the video.</summary>
    public static bool CutsOddEdge(CoverPlan plan, int width, int height) => Cut(plan, width, height).Contains(EveryDot);

    /// <summary>
    /// Whether a video in this layout (FFmpeg's name: "yuv420p10le", "nv12", …) had its colors read wrong at an odd left edge
    /// before 148: colors kept for every second dot in more than 8 bits, or kept in pairs. Those kept for every dot (4:4:4, RGB,
    /// gray) were never moved, and 8-bit planes only half a dot; any layout not known here is taken to have been hurt.
    /// </summary>
    public static bool OddEdgeHurt(string layout) {
        string l = layout.Trim().ToLowerInvariant();
        if (l.Length == 0) return true;
        if (l.Contains("444", StringComparison.Ordinal) || l.Contains("440", StringComparison.Ordinal) || l.Contains("rgb", StringComparison.Ordinal) ||
            l.Contains("bgr", StringComparison.Ordinal) || l.StartsWith("gbr", StringComparison.Ordinal) || l.StartsWith("gray", StringComparison.Ordinal) ||
            l.StartsWith("pal", StringComparison.Ordinal) || l.StartsWith("ya", StringComparison.Ordinal) || l.StartsWith("mono", StringComparison.Ordinal)) return false;
        return l is not ("yuv420p" or "yuvj420p" or "yuv422p" or "yuvj422p" or "yuv411p" or "yuvj411p" or "yuv410p" or "yuva420p" or "yuva422p");
    }

    static void CropAt(List<string> steps, int width, int height, int x, int y) {
        if ((x & 1) == 0) { steps.Add($"crop={width}:{height}:{x}:{y}:exact=1"); return; }
        steps.Add($"crop={width + 1}:{height}:{x - 1}:{y}:exact=1");
        steps.Add(EveryDot);
        steps.Add($"crop={width}:{height}:1:0:exact=1");
    }

    /// <summary>The matrix a video of this size is written with and read with when nothing says otherwise (HD: BT.709).</summary>
    public static string MatrixFor(int width, int height) => width >= 1280 || height > 576 ? "bt709" : "bt601";

    /// <summary>
    /// The step that makes a video's pictures RGB before the adjustments are put on.
    /// <paramref name="untagged"/> is for a video whose file does not say which matrix its colors are in: the matrix
    /// the player takes it to have (<see cref="MatrixFor"/> of the file's own size, as stored; the still picture of
    /// a cover is made from what the player shows). Null for a file that says, and for pictures that are RGB already.
    /// What was measured at step 4: FFmpeg takes BT.601 for such a file whatever its size (an HD video came out
    /// 6.6 of 255 off on average), also in the conversions it puts between steps by itself, and a note put on the
    /// pictures (setparams) does not reach those. So the matrix is said in the very step that reads the colors.
    /// A file that does say is read right everywhere.
    /// </summary>
    /// <param name="width">How big the pictures are here. FFmpeg's quick way from 4:2:0 to RGB leaves the last columns black
    /// when the width is 1 to 8 over a multiple of 16 and the height is even (measured with the bundled n8.1.3 on every
    /// width from 320 to 419: exactly those, and as many columns as are over). Such a picture goes by way of 4:4:4, which
    /// has no quick way; every other one is made as before, value for value. 0: not asked (pictures that are RGB
    /// already).</param>
    public static List<string> ToRgb(string? untagged, int width = 0, int height = 0) {
        var steps = new List<string>(3);
        if (width > 0 && width % 16 is >= 1 and <= 8 && height % 2 == 0) steps.Add("format=yuv444p");
        steps.Add(untagged == null ? "scale" : "scale=in_color_matrix=" + untagged);
        steps.Add("format=gbrp");
        return steps;
    }

    /// <summary>The last steps before an H.264 encoder: the layout Windows' own encoders take (NV12; measured at
    /// step 4: the hardware one refuses anything else), with the matrix players expect for the size.
    /// <paramref name="untagged"/> as in <see cref="ToRgb"/>, when the pictures come here straight from the file.
    /// (Measured: the same matrix in and out leaves every value as it was.)</summary>
    public static List<string> ForH264(int width, int height, string? untagged = null) => [
        "scale=" + (untagged == null ? "" : "in_color_matrix=" + untagged + ":") + "out_color_matrix=" + MatrixFor(width, height) + ":out_range=tv",
        "format=nv12",
    ];

    /// <summary>The steps as one chain.</summary>
    public static string Chain(IEnumerable<string> steps) {
        string chain = string.Join(",", steps.Where(s => s.Length > 0));
        return chain.Length == 0 ? "null" : chain;
    }
}

/// <summary>One spot as FFmpeg is given it: the dots it reaches, its values, and which input its mask is.</summary>
public readonly record struct SpotCut((int X, int Y, int Width, int Height) Box, AdjustValues Values, int Input);

/// <summary>
/// Which H.264 encoder a file is made with, and its settings (design 12.3). The LGPL build has no libx264:
/// Windows' own encoder is used, its hardware way first, then its software way, then OpenH264 when the bundled
/// build has it. What was measured at step 4 on the reference laptop (2400 on the long side, three seconds from
/// real videos, against libx264 -preset medium):
///   - the hardware way writes nothing unless it is given NV12 ("Could not open encoder" with yuv420p);
///   - for the same picture quality (SSIM) the file is about 1.7 to 2 times libx264's: quality 90 ≈ crf 17,
///     85 ≈ crf 20, 70 ≈ crf 25; hardware and software give the same size and quality at the same number;
///   - three seconds take 2 to 4 seconds to make.
/// The few seconds under a cover are only ever seen in a tile: quality 50 (SSIM 0.89 to 0.97 on those videos;
/// 0.7 MB for a quiet 720p scene, 2.7 to 6.5 MB at 2400 wide).
/// </summary>
public enum H264Encoder { None = 0, MediaFoundationHardware = 1, MediaFoundationSoftware = 2, OpenH264 = 3 }

public static class H264 {
    /// <summary>The quality the few seconds under a cover are made with.</summary>
    public const int ClipQuality = 50;

    /// <summary>The order they are tried in.</summary>
    public static readonly IReadOnlyList<H264Encoder> Order = [H264Encoder.MediaFoundationHardware, H264Encoder.MediaFoundationSoftware, H264Encoder.OpenH264];

    /// <summary>The quality number (0..100) that looks like libx264's crf did in the old app (17 high, 20 usual, 25 low).</summary>
    public static int QualityForCrf(int crf) => Math.Clamp((int)Math.Round(90 - (crf - 17) * 2.5), 30, 100);

    /// <summary>The encoder's part of the command line. <paramref name="quality"/> 0..100.</summary>
    public static string Arguments(H264Encoder encoder, int quality, int width, int height, double framesPerSecond) {
        int keyEvery = Math.Max(1, (int)Math.Round((framesPerSecond > 0 ? framesPerSecond : 30) * 2));
        // (The encoder option has its own names: BT.601 is "smpte170m" there. "bt601" is refused, and with it the
        // whole file: found at step 4 with a small GIF, the only source under HD size that was tried.)
        bool hd = FilterText.MatrixFor(width, height) == "bt709";
        string colors = " -colorspace " + (hd ? "bt709" : "smpte170m") + " -color_range tv";
        // Windows' encoder does not write the matrix into the file (measured at step 4: "unknown" comes back, with
        // its hardware way and its software way alike), so it is written in after the encoder: every player that
        // reads the note shows the right colors, and one that guesses by the size guesses the same.
        string note = " -bsf:v h264_metadata=matrix_coefficients=" + (hd ? "1" : "6") + ":video_full_range_flag=0";
        return encoder switch {
            H264Encoder.MediaFoundationHardware => $"-c:v h264_mf -hw_encoding 1 -rate_control quality -quality {quality} -g {keyEvery}{colors}{note}",
            H264Encoder.MediaFoundationSoftware => $"-c:v h264_mf -hw_encoding 0 -rate_control quality -quality {quality} -g {keyEvery}{colors}{note}",
            // OpenH264 has no quality number: a rate that grows with the picture, about what quality 50 gave.
            H264Encoder.OpenH264 => "-c:v libopenh264 -b:v " + Math.Max(600, (int)(width * (long)height * (0.6 + quality / 50.0) / 1000)).ToString(CultureInfo.InvariantCulture) + $"k -g {keyEvery}{colors}",
            _ => throw new ArgumentOutOfRangeException(nameof(encoder)),
        };
    }

    public static string NameOf(H264Encoder encoder) => encoder switch {
        H264Encoder.MediaFoundationHardware => "h264_mf (hardware)", H264Encoder.MediaFoundationSoftware => "h264_mf (software)",
        H264Encoder.OpenH264 => "libopenh264", _ => "none",
    };
}
