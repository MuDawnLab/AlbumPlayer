using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// The adjustments put on a picture in our own code, with the same steps and the same rounding as the FFmpeg
/// filters a made file gets (its brightness is one step apart at most) and, within a step or two per color, the
/// shaders the player uses: brightness (<see cref="Light"/>) → color temperature (FFmpeg's colortemperature, pl=1) →
/// BT.601 limited YUV, contrast on Y and saturation on Cb and Cr (FFmpeg's eq) → unsharp 5×5 on Y → back to RGB.
/// (The old app's Adjust.cs, ColorAdjust.)
/// Pictures are straight BGRA, four bytes a pixel, rows one after another without padding.
/// </summary>
public static class ColorAdjust {
    public static double ContrastFactor(int contrast) => Math.Clamp(1.0 + contrast * MathParams.Current.ContrastCoeff, 0.20, 1.80);
    public static double SaturationFactor(int saturation) => Math.Clamp(1.0 + saturation * MathParams.Current.SaturationCoeff, 0.0, 2.0);
    public static double SharpnessAmount(int sharpness) => Math.Clamp(sharpness * MathParams.Current.SharpnessCoeff, 0.0, 2.0);

    public static (int Kelvin, double Mix) TemperatureMix(int temperature) {
        temperature = Math.Clamp(temperature, -100, 100);
        return temperature >= 0 ? (2600, temperature * 0.0085) : (24000, -temperature * 0.0095);
    }

    /// <summary>The red, green and blue factors of a color temperature, as FFmpeg's colortemperature works them out.</summary>
    public static (float R, float G, float B) TemperatureFactors(int temperature) {
        var (kelvin, mixD) = TemperatureMix(temperature);
        float mix = (float)mixD, k = kelvin / 100.0f, kr, kg, kb;
        if (k <= 66.0f) {
            kr = 1.0f;
            kg = Clamp01((float)(0.39008157876901960784 * Math.Log(k) - 0.63184144378862745098));
            kb = k <= 19.0f ? 0.0f : Clamp01((float)(0.54320678911019607843 * Math.Log(k - 10.0f) - 1.19625408914));
        } else {
            float t = Math.Max(k - 60.0f, 0.0f);
            kr = Clamp01((float)(1.29293618606274509804 * Math.Pow(t, -0.1332047592)));
            kg = Clamp01((float)(1.12989086089529411765 * Math.Pow(t, -0.0755148492)));
            kb = 1.0f;
        }
        return (1.0f + mix * (kr - 1.0f), 1.0f + mix * (kg - 1.0f), 1.0f + mix * (kb - 1.0f));
    }

    /// <summary>
    /// Vibrance: how much a color's distance from gray is stretched, by where it is on the Cb, Cr plane of BT.601 (u = Cb
    /// − 128, v = Cr − 128, both −128.127). It comes before contrast and saturation, where those come. chroma = √(u² +
    /// v²), pale = 1 − min(chroma / 96, 1), skin = clamp(((0.722·v − 0.692·u) / max(chroma, 1) − 0.8)·5, 0, 1) k = 1 +
    /// a·pale²·(1 − s·skin²), a = vibrance / 100, s = 0.7 when a is above 0, else 0 and u, v become u·k, v·k: the hue
    /// stays, a gray stays gray, a pale color (chroma near 0) is stretched by up to 1 + a and one as deep as 96 or more
    /// not at all. Skin is the direction (−0.692, 0.722) of that plane (an orange between red and yellow): the nearer a
    /// color is to it, up to a cos of 0.8 away, the less it is raised, down to 0.3 of the rest (lowering is the same for
    /// all). The chroma that comes out grows with the chroma that went in for every a in −1.1 (its slope is 1 +
    /// a(1−t)(1−3t) with t = chroma/96, never below 0), so no color passes another. Written in the order FFmpeg's lut2
    /// text works it out (<see cref="FilterText.Vibrance"/>), double by double; the player's shader does the same lines
    /// with floats.
    /// </summary>
    public static double VibranceFactor(int vibrance, double u, double v) {
        double a = Math.Clamp(vibrance, -100, 100) / 100.0, s = a > 0 ? MathParams.Current.VibranceSkin : 0;
        double chroma = Math.Sqrt(u * u + v * v);
        double pale = 1 - Math.Min(chroma / 96, 1);
        double skin = Math.Clamp(((0.722 * v - 0.692 * u) / Math.Max(chroma, 1) - 0.8) * 5, 0, 1);
        return 1 + a * (pale * pale) * (1 - s * (skin * skin));
    }

    /// <summary>The new Cb and the new Cr of every Cb, Cr (at Cb·256 + Cr), rounded as FFmpeg's text rounds them:
    /// clamp(⌊128 + u·k + 0.5⌋, 0, 255).</summary>
    public static (byte[] Cb, byte[] Cr) VibranceTables(int vibrance) {
        var cbs = new byte[65536];
        var crs = new byte[65536];
        for (int cb = 0; cb < 256; cb++)
            for (int cr = 0; cr < 256; cr++) {
                double u = cb - 128, v = cr - 128, k = VibranceFactor(vibrance, u, v);
                cbs[cb << 8 | cr] = (byte)Math.Clamp(Math.Floor(128 + u * k + 0.5), 0, 255);
                crs[cb << 8 | cr] = (byte)Math.Clamp(Math.Floor(128 + v * k + 0.5), 0, 255);
            }
        return (cbs, crs);
    }

    static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

    /// <summary>
    /// Puts the adjustments on a BGRA picture, in place. Fully see-through pixels are left alone (a veil would leave
    /// a grey edge around them). Rows are worked on side by side: a 4K scene takes a fraction of a second.
    /// </summary>
    public static void Apply(byte[] bgra, int width, int height, AdjustValues values, bool hasAlpha = false) {
        values = values.Clamped();
        if (values.IsIdentity || width < 1 || height < 1) return;
        int stride = width * 4;
        byte[]? light = values.Brightness != 0 || values.Highlights != 0 || values.Shadows != 0 ? Light.Table(values.Brightness, values.Numbers, values.Highlights, values.Shadows) : null;
        bool temperature = values.Temperature != 0;
        var (mr, mg, mb) = temperature ? TemperatureFactors(values.Temperature) : (1f, 1f, 1f);
        bool tone = values.Contrast != 0 || values.Saturation != 0 || values.Sharpness > 0 || values.Vibrance != 0;
        var (vividCb, vividCr) = values.Vibrance != 0 ? VibranceTables(values.Vibrance) : (null, null);
        byte[]? lutY = null, lutC = null;
        if (values.Contrast != 0) {
            double c = ContrastFactor(values.Contrast);
            lutY = new byte[256];
            for (int v = 0; v < 256; v++) lutY[v] = (byte)Clamp255((int)((((v / 255.0) - 0.5) * c + 0.5) * 256.0));
        }
        if (values.Saturation != 0) {
            double s = SaturationFactor(values.Saturation);
            lutC = new byte[256];
            for (int v = 0; v < 256; v++) lutC[v] = (byte)Clamp255((int)((((v / 255.0) - 0.5) * s + 0.5) * 256.0));
        }
        bool sharpen = values.Sharpness > 0 && width >= 5 && height >= 5;
        byte[]? yPlane = sharpen ? new byte[width * height] : null, cbPlane = sharpen ? new byte[width * height] : null, crPlane = sharpen ? new byte[width * height] : null;

        // Pass 1, row by row: brightness, temperature, and (without sharpening) contrast and saturation straight back to RGB.
        Parallel.For(0, height, y => {
            int row = y * stride;
            for (int x = 0; x < width; x++) {
                int i = row + x * 4;
                if (hasAlpha && bgra[i + 3] == 0) {
                    if (sharpen) { int at = y * width + x; yPlane![at] = 16; cbPlane![at] = 128; crPlane![at] = 128; }
                    continue;
                }
                int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                if (light != null) Light.Keep(light, ref r, ref g, ref b);
                if (temperature) {
                    int nr = Clamp255((int)Math.Round(r * mr)), ng = Clamp255((int)Math.Round(g * mg)), nb = Clamp255((int)Math.Round(b * mb));
                    int max0 = Math.Max(r, Math.Max(g, b)), min0 = Math.Min(r, Math.Min(g, b));
                    int max1 = Math.Max(nr, Math.Max(ng, nb)), min1 = Math.Min(nr, Math.Min(ng, nb));
                    int l0 = max0 + min0, l1 = max1 + min1;
                    if (l1 > 0 && l0 != l1) {
                        float scale = (float)l0 / l1;
                        nr = Clamp255((int)(nr * scale + 0.5f));
                        ng = Clamp255((int)(ng * scale + 0.5f));
                        nb = Clamp255((int)(nb * scale + 0.5f));
                    }
                    r = nr; g = ng; b = nb;
                }
                if (tone) {
                    int yy = Clamp255(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);
                    int cb = Clamp255(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);
                    int cr = Clamp255(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);
                    if (vividCb != null) { int at = cb << 8 | cr; cb = vividCb[at]; cr = vividCr![at]; }
                    if (lutY != null) yy = lutY[yy];
                    if (lutC != null) { cb = lutC[cb]; cr = lutC[cr]; }
                    if (sharpen) {
                        int at = y * width + x;
                        yPlane![at] = (byte)yy; cbPlane![at] = (byte)cb; crPlane![at] = (byte)cr;
                        continue;
                    }
                    int c = yy - 16, d = cb - 128, e = cr - 128;
                    r = Clamp255((298 * c + 409 * e + 128) >> 8);
                    g = Clamp255((298 * c - 100 * d - 208 * e + 128) >> 8);
                    b = Clamp255((298 * c + 516 * d + 128) >> 8);
                }
                bgra[i] = (byte)b; bgra[i + 1] = (byte)g; bgra[i + 2] = (byte)r;
            }
        });
        if (!sharpen) return;

        // Pass 2: unsharp 5×5 on Y (weights 1 4 6 4 1 each way), then back to RGB.
        int amount = (int)(SharpnessAmount(values.Sharpness) * 65536.0);
        int[] rowBlur = new int[width * height];
        Parallel.For(0, height, y => {
            int row = y * width;
            for (int x = 0; x < width; x++) {
                int x0 = x - 2 < 0 ? 0 : x - 2, x1 = x - 1 < 0 ? 0 : x - 1, x3 = x + 1 >= width ? width - 1 : x + 1, x4 = x + 2 >= width ? width - 1 : x + 2;
                rowBlur[row + x] = yPlane![row + x0] + 4 * yPlane[row + x1] + 6 * yPlane[row + x] + 4 * yPlane[row + x3] + yPlane[row + x4];
            }
        });
        Parallel.For(0, height, y => {
            int y0 = (y - 2 < 0 ? 0 : y - 2) * width, y1 = (y - 1 < 0 ? 0 : y - 1) * width, y2 = y * width,
                y3 = (y + 1 >= height ? height - 1 : y + 1) * width, y4 = (y + 2 >= height ? height - 1 : y + 2) * width;
            for (int x = 0; x < width; x++) {
                int i = y * stride + x * 4;
                if (hasAlpha && bgra[i + 3] == 0) continue;
                int sum = rowBlur[y0 + x] + 4 * rowBlur[y1 + x] + 6 * rowBlur[y2 + x] + 4 * rowBlur[y3 + x] + rowBlur[y4 + x];
                int blurred = (sum + 128) >> 8, source = yPlane![y2 + x];
                int yy = Clamp255(source + (int)(((long)(source - blurred) * amount) >> 16));
                int c = yy - 16, d = cbPlane![y2 + x] - 128, e = crPlane![y2 + x] - 128;
                bgra[i + 2] = (byte)Clamp255((298 * c + 409 * e + 128) >> 8);
                bgra[i + 1] = (byte)Clamp255((298 * c - 100 * d - 208 * e + 128) >> 8);
                bgra[i] = (byte)Clamp255((298 * c + 516 * d + 128) >> 8);
            }
        });
    }

    /// <summary>
    /// Puts the spots on a BGRA picture that has the whole picture's adjustments on it already, in place: each in its turn, on
    /// the picture as it is after the ones before it (the old app's AdjustAreas.Apply). The dots a spot reaches and a little
    /// around them are adjusted as any picture is, and laid over what was there by the spot's weight, with the rounding of
    /// FFmpeg's maskedmerge, which does the same in a made file.
    /// </summary>
    /// <param name="map">Where the dots of this picture are on the upright one.</param>
    /// <param name="numbers">The brightness rule's numbers: the whole picture's (null: the first ones).</param>
    public static void ApplySpots(byte[] bgra, int width, int height, AdjustSpots spots, SpotMap map, LightNumbers? numbers = null) {
        foreach (var spot in spots.Showing) {
            var place = SpotPlace.Of(spot, map);
            var box = place.Bounds(width, height);
            if (box.Width <= 0) continue;
            var around = SpotPlace.Padded(box, width, height);
            var part = GC.AllocateUninitializedArray<byte>(around.Width * 4 * around.Height);
            for (int y = 0; y < around.Height; y++)
                Buffer.BlockCopy(bgra, ((around.Y + y) * width + around.X) * 4, part, y * around.Width * 4, around.Width * 4);
            Apply(part, around.Width, around.Height, spot.Values with { Numbers = numbers });
            Parallel.For(0, box.Height, row => {
                int to = ((box.Y + row) * width + box.X) * 4, from = ((box.Y - around.Y + row) * around.Width + box.X - around.X) * 4;
                for (int x = 0; x < box.Width; x++, to += 4, from += 4) {
                    int m = place.Mask(box.X + x, box.Y + row);
                    if (m == 0) continue;
                    for (int c = 0; c < 3; c++) bgra[to + c] = (byte)(bgra[to + c] + ((m * (part[from + c] - bgra[to + c]) + 128) >> 8));
                }
            });
        }
    }

    // ----- auto adjust: four steps, each with a dead zone so a picture that is fine is left alone -----

    public sealed class Diagnosis {
        public double MeanLuma, MedianLuma, P2Luma, P5Luma, P95Luma, P98Luma, Spread5To95, Spread2To98;
        public double WarmBiasRB, NeutralFraction, MeanChroma, MeanEdgeGrad;
    }

    /// <summary>
    /// Works out adjustments for a scene (the = key and [Auto]): color temperature from the least colorful
    /// midtones, then brightness, contrast for haze, saturation and a little sharpening. The picture is looked at
    /// no larger than 320 on its long side.
    /// </summary>
    /// <param name="numbers">The brightness rule's numbers it works with, and that come with what it found (null: the first ones).</param>
    public static AdjustValues EstimateAuto(byte[] bgra, int width, int height, LightNumbers? numbers = null) {
        var rule = numbers ?? LightNumbers.First;
        if (width < 2 || height < 2 || bgra.Length < width * height * 4) return AdjustValues.None;
        int aw = width, ah = height, longSide = Math.Max(width, height);
        if (longSide > 320) {
            double scale = 320.0 / longSide;
            aw = Math.Max(8, (int)Math.Round(width * scale));
            ah = Math.Max(8, (int)Math.Round(height * scale));
        }
        var sample = new byte[aw * ah * 4];
        for (int y = 0; y < ah; y++) {
            int sy = Math.Min(height - 1, (y * height + height / 2) / ah);
            for (int x = 0; x < aw; x++) {
                int sx = Math.Min(width - 1, (x * width + width / 2) / aw);
                int s = (sy * width + sx) * 4, d = (y * aw + x) * 4;
                sample[d] = bgra[s]; sample[d + 1] = bgra[s + 1]; sample[d + 2] = bgra[s + 2]; sample[d + 3] = 255;
            }
        }
        var diag = Analyze(sample, aw, ah);
        int temperature = 0, contrast = 0, saturation = 0, sharpness = 0;

        // 1. Color temperature.
        double rb = diag.WarmBiasRB;
        if (diag.MeanChroma >= 4.0 && diag.NeutralFraction < 0.15) {
            if (rb > 0.16) {
                int cool = -(int)Math.Round(Math.Min(88.0, (rb - 0.10) * 185.0));
                if (Math.Abs(cool) >= 5) temperature = cool;
            } else if (rb < -0.16) {
                int warm = (int)Math.Round(Math.Min(80.0, (-rb - 0.10) * 170.0));
                if (warm >= 5) temperature = warm;
            }
        }
        byte[] work = sample;
        Diagnosis after = diag;
        if (temperature != 0) { work = (byte[])sample.Clone(); Apply(work, aw, ah, new AdjustValues(Temperature: temperature)); after = Analyze(work, aw, ah); }
        // (The Soft curve's n = Base^k: what n is wanted gives k. With a Base of 1 the curve can't lift anything.)
        double perStep = Math.Log(rule.Base);

        // 2. Brightness (the Soft curve). Ordinary midtones (95..160) stay as they are.
        int level = 0;
        double mid = 0.60 * after.MedianLuma + 0.40 * after.MeanLuma;
        if (mid < 95.0) {
            double now = Math.Max(0.06, mid / 255.0), target = 115.0 + Math.Max(0.0, (95.0 - mid) * 0.10);
            if (after.P98Luma > 225.0) target = Math.Min(target, 108.0);
            double want = Math.Min(0.50, target / 255.0);
            double s = Math.Log(1.0 - want) / Math.Log(1.0 - now), k = perStep > 0 ? Math.Log(Math.Max(1.0, s)) / perStep : 0;
            int value = (int)Math.Round(k * 100.0 * 0.88 * Math.Min(1.0, (95.0 - mid) / 15.0));
            if (value >= 4) level = Math.Min(70, value);
        } else if (mid > 160.0 && after.P2Luma > 40.0) {
            int value = -(int)Math.Round((mid - 142.0) * 0.65 * Math.Min(1.0, (mid - 160.0) / 22.0));
            if (value <= -4) level = Math.Max(-32, value);
        } else if (after.Spread2To98 < 135.0 && after.P2Luma > 52.0 && mid > 130.0) {
            int pull = -(int)Math.Round(Math.Min(14.0, (mid - 122.0) * 0.60));
            if (pull <= -4) level = pull;
        }
        int brightness = Light.Encode(level, LightStyle.Soft);
        if (brightness != 0) {
            if (ReferenceEquals(work, sample)) work = (byte[])sample.Clone();
            Apply(work, aw, ah, new AdjustValues(Brightness: brightness) { Numbers = numbers });
            after = Analyze(work, aw, ah);
        }

        // 3. Contrast: only real haze or a squeezed range of tones.
        if (after.Spread2To98 < 152.0 || (after.P2Luma > 42.0 && after.Spread5To95 < 118.0)) {
            double wanted = 192.0 / Math.Max(60.0, after.Spread2To98), veil = Math.Max(0.0, (after.P2Luma - 34.0) * 0.004);
            int value = (int)Math.Round((Math.Min(1.58, 1.0 + (wanted - 1.0) * 0.75 + veil) - 1.0) / Math.Max(0.001, MathParams.Current.ContrastCoeff));
            if (value >= 5) contrast = Math.Min(68, value);
        }
        if (contrast != 0) {
            if (ReferenceEquals(work, sample)) work = (byte[])sample.Clone();
            Apply(work, aw, ah, new AdjustValues(Contrast: contrast));
            after = Analyze(work, aw, ah);
        }

        // 4. Saturation and sharpness.
        double chroma = after.MeanChroma;
        if (chroma >= 4.5 && chroma < 25.0) {
            int value = (int)Math.Round(Math.Min(36.0, (28.0 - chroma) * 1.45));
            if (value >= 5) saturation = value;
        } else if (chroma > 96.0) {
            int value = -(int)Math.Round(Math.Min(16.0, (chroma - 92.0) * 0.45));
            if (value <= -5) saturation = value;
        }
        if (diag.MeanLuma >= 75.0 && (diag.Spread2To98 < 135.0 || diag.MeanEdgeGrad < 3.6)) {
            double haze = diag.Spread2To98 < 135.0 ? (135.0 - diag.Spread2To98) * 0.22 : 0.0, soft = diag.MeanEdgeGrad < 3.6 ? (3.6 - diag.MeanEdgeGrad) * 4.5 : 0.0;
            int value = (int)Math.Round(Math.Min(24.0, haze + soft));
            if (value >= 8) sharpness = value;
        }
        return new AdjustValues(brightness, contrast, saturation, temperature, sharpness) { Numbers = numbers }.Clamped();
    }

    /// <summary>The same for a spot: from the scene as it is under it, with the whole picture's adjustments and the spots before
    /// it on it already (they are put on here: the scene is changed). Null where hardly anything of the spot is on the scene.</summary>
    public static AdjustValues? EstimateSpot(byte[] bgra, int width, int height, SpotMap map, AdjustValues whole, AdjustSpots under, AdjustSpot spot) {
        var box = SpotPlace.Of(spot with { Feather = 0 }, map).Bounds(width, height);
        if (box.Width < 2 || box.Height < 2) return null;
        Apply(bgra, width, height, whole);
        ApplySpots(bgra, width, height, under, map, whole.Numbers);
        byte[] part = new byte[box.Width * 4 * box.Height];
        for (int y = 0; y < box.Height; y++) Buffer.BlockCopy(bgra, ((box.Y + y) * width + box.X) * 4, part, y * box.Width * 4, box.Width * 4);
        // (A spot's values never carry numbers of their own: it is worked out with the whole picture's.)
        return EstimateAuto(part, box.Width, box.Height, whole.Numbers) with { Numbers = null };
    }

    public static Diagnosis Analyze(byte[] bgra, int w, int h) {
        var d = new Diagnosis();
        int n = w * h;
        if (n == 0) return d;
        int[] hist = new int[256];
        double sumY = 0, sumChroma = 0;
        int midCount = 0, neutralCount = 0;
        var mids = new List<(float Sat, int R, int G, int B)>(n);
        byte[] luma = new byte[n];
        for (int i = 0; i < n; i++) {
            int b = bgra[i * 4], g = bgra[i * 4 + 1], r = bgra[i * 4 + 2];
            int y = (77 * r + 150 * g + 29 * b + 128) >> 8;
            luma[i] = (byte)((77 * r + 150 * g + 29 * b) >> 8);
            hist[y]++;
            sumY += y;
            int maxC = Math.Max(r, Math.Max(g, b)), minC = Math.Min(r, Math.Min(g, b)), chr = maxC - minC;
            if (y >= 28 && y <= 232) {
                sumChroma += chr;
                midCount++;
                if (Math.Abs(r - g) <= 8 && Math.Abs(g - b) <= 8 && Math.Abs(r - b) <= 10) neutralCount++;
                mids.Add((chr / (float)Math.Max(28, maxC), r, g, b));
            }
        }
        d.MeanLuma = sumY / n;
        d.P2Luma = Percentile(hist, n, 0.02);
        d.P5Luma = Percentile(hist, n, 0.05);
        d.MedianLuma = Percentile(hist, n, 0.50);
        d.P95Luma = Percentile(hist, n, 0.95);
        d.P98Luma = Percentile(hist, n, 0.98);
        d.Spread5To95 = d.P95Luma - d.P5Luma;
        d.Spread2To98 = d.P98Luma - d.P2Luma;
        d.MeanChroma = midCount > 0 ? sumChroma / midCount : 0;
        d.NeutralFraction = midCount > 0 ? neutralCount / (double)midCount : 0;
        if (mids.Count >= 16) {
            mids.Sort((a, b) => a.Sat.CompareTo(b.Sat));
            int take = Math.Max(8, mids.Count / 5);
            double qR = 0, qG = 0, qB = 0;
            for (int i = 0; i < take; i++) { qR += mids[i].R; qG += mids[i].G; qB += mids[i].B; }
            d.WarmBiasRB = (qR - qB) / Math.Max(16.0 * take, qG);
        }
        double edgeSum = 0;
        int edgeCount = 0;
        for (int y = 1; y + 1 < h; y++)
            for (int x = 1; x + 1 < w; x++) {
                int p = y * w + x;
                edgeSum += (Math.Abs(luma[p + 1] - luma[p - 1]) + Math.Abs(luma[p + w] - luma[p - w])) * 0.25;
                edgeCount++;
            }
        d.MeanEdgeGrad = edgeCount > 0 ? edgeSum / edgeCount : 0;
        return d;
    }

    static double Percentile(int[] hist, int total, double q) {
        int target = Math.Clamp((int)Math.Round(total * q), 0, total - 1), acc = 0;
        for (int i = 0; i < 256; i++) {
            acc += hist[i];
            if (acc > target) return i;
        }
        return 255;
    }
}

/// <summary>
/// The shaders the player puts on the picture while it is watched, and their numbers. Each is loaded only while
/// its values are not 0, so nothing costs anything when all are 0. They follow the same steps as
/// <see cref="ColorAdjust"/>; graphics cards may differ from the whole-number math by a step or two per color.
/// The turn is a shader as well. It gets the whole stored picture (the player fits nothing: keepaspect=no) and draws it turned,
/// zoomed and moved straight at the size of the room, so nothing is left for the player to scale after it.
///
/// Where they run (measured at step 3 on a real 3840x2160 video at 60 scenes a second, shown 2561x1424, on the
/// laptop's built-in graphics: 16.7 ms is all there is for one scene). Brightness and the color values are one
/// shader, one pass over the picture, not two. And while the picture is shown smaller than it is stored, they run
/// after the player has made it smaller ("late": fewer dots to work on) instead of on the stored picture:
/// brightness and contrast together went from 34 ms a scene to 18 ms, and the picture differs by 0.4 of 255 on
/// average. A turned picture keeps them on the stored picture, so the black around it stays black.
///
/// An HDR picture (PQ, HLG) is another thing: its stored numbers mean a light of their own, and the same +30 put on
/// them gives another brightness than the same +30 put on what the screen shows (+63 on 50 nits: 160 of 255 late, 141
/// early). It has them late always, also enlarged and turned: after the player has made the screen's colors of it, the
/// only numbers the curves were made for. Turned, the late shaders leave the black around the picture alone (<see
/// cref="LookLateTurnedFile"/>). Nothing of that is loaded for any other picture.
/// </summary>
public static class Shaders {
    public const string LookFile = "look-3.glsl", LookLateFile = "look-3-late.glsl", SharpFile = "sharp-2.glsl", SharpLateFile = "sharp-2-late.glsl", TurnFile = "turn-2.glsl";
    /// <summary>The late ones for a turned picture (only an HDR one is ever both).</summary>
    public const string LookLateTurnedFile = "look-3-late-turned.glsl", SharpLateTurnedFile = "sharp-2-late-turned.glsl";
    /// <summary>The look with the light and the dark parts and vibrance in it, loaded instead of the one above only while
    /// one of those is not 0: with all three 0 the list of files and their numbers are what they always were.</summary>
    public const string LookMoreFile = "look-4.glsl", LookMoreLateFile = "look-4-late.glsl", LookMoreLateTurnedFile = "look-4-late-turned.glsl";

    static string N(double v) => v.ToString("0.########", CultureInfo.InvariantCulture);

    static bool HasLight(AdjustValues a) => a.Brightness != 0 || a.Highlights != 0 || a.Shadows != 0;
    static bool HasTone(AdjustValues a) => a.Temperature != 0 || a.Contrast != 0 || a.Saturation != 0 || a.Vibrance != 0;

    /// <summary>The shader files to load, in order, for these adjustments and this turn. <paramref name="late"/>:
    /// the picture is shown smaller than it is stored (and not turned), so the look is put on after it was made smaller.
    /// <paramref name="hdr"/>: the look goes on the screen's colors, whatever else.</summary>
    public static List<string> Files(AdjustValues a, bool turned, bool late = false, bool hdr = false) {
        late = hdr || late && !turned;
        var files = new List<string>(3);
        if (HasLight(a) || HasTone(a))
            files.Add(a.HasMore ? !late ? LookMoreFile : turned ? LookMoreLateTurnedFile : LookMoreLateFile : !late ? LookFile : turned ? LookLateTurnedFile : LookLateFile);
        if (a.Sharpness > 0) files.Add(!late ? SharpFile : turned ? SharpLateTurnedFile : SharpLateFile);
        if (turned) files.Add(TurnFile);
        return files;
    }

    /// <summary>The parameters of the loaded shaders, as the player's glsl-shader-opts wants them.</summary>
    public static string Options(AdjustValues a, PlayerPlacement place, bool hdr = false, Light.Curve? curveOverride = null) {
        var parts = new List<string>(25);
        bool tone = HasTone(a);
        // (The color step hands its numbers to the sharpness as they are, as Y, Cb, Cr, and spares one rounding. Not where the edge
        // of a turned picture is mixed with the black around it in between.)
        bool hands = tone && a.Sharpness > 0 && !(hdr && place.Turned);
        if (HasLight(a) || tone) {
            parts.Add("gj_light=" + (HasLight(a) ? "1" : "0"));
            parts.Add("gj_tone=" + (tone ? "1" : "0"));
        }
        if (HasLight(a)) {
            var c = curveOverride ?? Light.CurveOf(a.Brightness, a.Numbers);
            parts.Add("gj_p=" + N(c.P)); parts.Add("gj_e=" + N(c.E)); parts.Add("gj_s=" + N(c.S));
            parts.Add("gj_c=" + N(c.C)); parts.Add("gj_b=" + N(c.B)); parts.Add("gj_d=" + N(c.D));
            parts.Add("gj_q=" + N(c.Q)); parts.Add("gj_lf=" + N(c.Lf)); parts.Add("gj_la=" + N(c.La));
        }
        if (tone) {
            var (r, g, b) = ColorAdjust.TemperatureFactors(a.Temperature);
            parts.Add("gj_tr=" + N(r)); parts.Add("gj_tg=" + N(g)); parts.Add("gj_tb=" + N(b));
            parts.Add("gj_ton=" + (a.Temperature != 0 ? "1" : "0"));
            parts.Add("gj_ct=" + N(ColorAdjust.ContrastFactor(a.Contrast)));
            parts.Add("gj_sa=" + N(ColorAdjust.SaturationFactor(a.Saturation)));
            parts.Add("gj_yuvout=" + (hands ? "1" : "0"));
        }
        // (Only for the look with them in it: with all three 0 nothing here is said.)
        if (a.HasMore) {
            parts.Add("gj_hs=" + N(Light.ShadowAmount(a.Shadows))); parts.Add("gj_hh=" + N(Light.HighlightAmount(a.Highlights)));
            parts.Add("gj_vi=" + N(Math.Clamp(a.Vibrance, -100, 100) / 100.0));
            parts.Add("gj_vs=" + N(MathParams.Current.VibranceSkin));
        }
        if (a.Sharpness > 0) {
            parts.Add("gj_sh=" + N(ColorAdjust.SharpnessAmount(a.Sharpness)));
            parts.Add("gj_yuvin=" + (hands ? "1" : "0"));
        }
        if (place.Turned) {
            parts.Add("gj_cos=" + N(place.Cos)); parts.Add("gj_sin=" + N(place.Sin));
            parts.Add("gj_pw=" + N(place.PictureWidth)); parts.Add("gj_ph=" + N(place.PictureHeight));
            parts.Add("gj_px=" + N(place.ShiftX)); parts.Add("gj_py=" + N(place.ShiftY));
        }
        return string.Join(",", parts);
    }

    // The same shader for the picture once the player has made it the size it shows at.
    static string Late(string text) => text.Replace("//!HOOK MAIN", "//!HOOK PREOUTPUT");

    // The late one for a turned picture: worked out as ever, and put on only where the picture is (the arithmetic of the turn's
    // shader once more: the numbers are the same ones). Its edge, where a dot is part picture and part black, gets its part.
    // margin: how many dots of the picture's rim are left alone (the sharpness looks two dots away, into the black).
    static string LateTurned(string text, int margin) {
        string late = Late(text);
        int last = late.LastIndexOf("vec4 hook() {", StringComparison.Ordinal);
        return Where + late[..last] + WhereTurned + "vec4 gj_whole() {" + late[(last + "vec4 hook() {".Length)..] + $$"""
            vec4 hook() {
                vec4 before = HOOKED_texOff(0);
                float part = gj_part({{margin}}.0);
                return part <= 0.0 ? before : mix(before, gj_whole(), part);
            }

            """;
    }

    internal const string Where = """
        //!PARAM gj_cos
        //!TYPE float
        1.0
        //!PARAM gj_sin
        //!TYPE float
        0.0
        //!PARAM gj_pw
        //!TYPE float
        1.0
        //!PARAM gj_ph
        //!TYPE float
        1.0
        //!PARAM gj_px
        //!TYPE float
        0.0
        //!PARAM gj_py
        //!TYPE float
        0.0

        """;

    internal const string WhereTurned = """
        float gj_part(float margin) {
            vec2 pic = max(vec2(gj_pw, gj_ph), vec2(1.0));
            vec2 p = (HOOKED_pos - 0.5 - vec2(gj_px, gj_py)) * abs(target_size);
            vec2 uv = vec2(gj_cos * p.x + gj_sin * p.y, -gj_sin * p.x + gj_cos * p.y) / pic + 0.5;
            vec2 inside = (0.5 - abs(uv - 0.5)) * pic + 0.5 - margin;
            return clamp(min(inside.x, inside.y), 0.0, 1.0);
        }

        """;

    /// <summary>The text of each shader file by its name.</summary>
    public static IReadOnlyDictionary<string, string> Texts { get; } = new Dictionary<string, string> {
        [LookFile] = Look, [LookLateFile] = Late(Look), [SharpFile] = Sharp, [SharpLateFile] = Late(Sharp), [TurnFile] = Turn,
        [LookLateTurnedFile] = LateTurned(Look, 0), [SharpLateTurnedFile] = LateTurned(Sharp, 3),
        [LookMoreFile] = LookMore, [LookMoreLateFile] = Late(LookMore), [LookMoreLateTurnedFile] = LateTurned(LookMore, 0),
        [Drawing.SmallerFile] = Drawing.Smaller,
    };

    // Brightness (gj_light), then color temperature, contrast and saturation (gj_tone), in one pass. The brightness
    // curve is worked out twice, for the greatest and the least of red, green and blue; all three keep their places
    // between those two (see Light). A part that is off is not worked at all (the color part works in 0..255 like the
    // C# code, with its rounding, and must not round a picture that only has its brightness changed). pow never gets
    // 0: some graphics cards turn pow(0, y) into NaN.
    internal const string Look = """
        //!PARAM gj_light
        //!TYPE float
        0.0
        //!PARAM gj_p
        //!TYPE float
        1.0
        //!PARAM gj_e
        //!TYPE float
        0.0
        //!PARAM gj_s
        //!TYPE float
        1.0
        //!PARAM gj_c
        //!TYPE float
        0.0
        //!PARAM gj_b
        //!TYPE float
        0.0
        //!PARAM gj_d
        //!TYPE float
        0.0
        //!PARAM gj_q
        //!TYPE float
        0.0
        //!PARAM gj_lf
        //!TYPE float
        0.0
        //!PARAM gj_la
        //!TYPE float
        0.0
        //!PARAM gj_tone
        //!TYPE float
        0.0
        //!PARAM gj_tr
        //!TYPE float
        1.0
        //!PARAM gj_tg
        //!TYPE float
        1.0
        //!PARAM gj_tb
        //!TYPE float
        1.0
        //!PARAM gj_ton
        //!TYPE float
        0.0
        //!PARAM gj_ct
        //!TYPE float
        1.0
        //!PARAM gj_sa
        //!TYPE float
        1.0
        //!PARAM gj_yuvout
        //!TYPE float
        0.0
        //!HOOK MAIN
        //!BIND HOOKED
        //!DESC GanJik look
        vec4 hook() {
            vec4 color = HOOKED_texOff(0);
            if (gj_light > 0.5) {
                vec3 x = clamp(color.rgb, 0.0, 1.0);
                vec2 ends = vec2(max(x.r, max(x.g, x.b)), min(x.r, min(x.g, x.b)));
                vec2 f = ends;
                if (gj_p != 1.0) {
                    float floorValue = gj_e > 0.0 ? pow(gj_e / (1.0 + gj_e), gj_p) : 0.0;
                    f = (pow(max((f + gj_e) / (1.0 + gj_e), vec2(1e-6)), vec2(gj_p)) - floorValue) / (1.0 - floorValue);
                }
                if (gj_s != 1.0) {
                    f = 1.0 - pow(max(1.0 - f, vec2(1e-6)), vec2(gj_s));
                }
                f = f + gj_c * f * (1.0 - f);
                if (gj_q != 0.0) {
                    f = f / (1.0 + gj_q * (1.0 - f));
                }
                if (gj_lf != 0.0 || gj_la != 0.0) {
                    vec2 ev = clamp(f, 0.0, 1.0);
                    vec2 elin = mix(ev / 12.92, pow(max((ev + 0.055) / 1.055, vec2(1e-6)), vec2(2.4)), step(vec2(0.04045), ev));
                    vec2 estar = mix(elin * 903.2962963, 116.0 * pow(max(elin, vec2(1e-9)), vec2(1.0 / 3.0)) - 16.0, step(vec2(0.0088564517), elin));
                    estar = clamp(estar + gj_lf * estar * (100.0 - estar) / 100.0 + gj_la, 0.0, 100.0);
                    vec2 et = (estar + 16.0) / 116.0;
                    vec2 ey = mix(estar / 903.2962963, et * et * et, step(vec2(8.0), estar));
                    f = mix(ey * 12.92, 1.055 * pow(max(ey, vec2(1e-9)), vec2(1.0 / 2.4)) - 0.055, step(vec2(0.0031308), ey));
                }
                f = gj_b + (1.0 - gj_b - gj_d) * f;
                color.rgb = f.y + (f.x - f.y) * ((x - ends.y) / max(ends.x - ends.y, 1e-6));
            }
            if (gj_tone < 0.5) return color;
            vec3 c = floor(clamp(color.rgb, 0.0, 1.0) * 255.0 + 0.5);
            if (gj_ton > 0.5) {
                vec3 n = clamp(floor(c * vec3(gj_tr, gj_tg, gj_tb) + 0.5), 0.0, 255.0);
                float l0 = max(c.r, max(c.g, c.b)) + min(c.r, min(c.g, c.b));
                float l1 = max(n.r, max(n.g, n.b)) + min(n.r, min(n.g, n.b));
                if (l1 > 0.0 && l0 != l1) n = clamp(floor(n * (l0 / l1) + 0.5), 0.0, 255.0);
                c = n;
            }
            if (gj_ct == 1.0 && gj_sa == 1.0 && gj_yuvout < 0.5) {
                color.rgb = c / 255.0;
                return color;
            }
            float y  = clamp(floor((66.0 * c.r + 129.0 * c.g + 25.0 * c.b + 128.0) / 256.0) + 16.0, 0.0, 255.0);
            float cb = clamp(floor((-38.0 * c.r - 74.0 * c.g + 112.0 * c.b + 128.0) / 256.0) + 128.0, 0.0, 255.0);
            float cr = clamp(floor((112.0 * c.r - 94.0 * c.g - 18.0 * c.b + 128.0) / 256.0) + 128.0, 0.0, 255.0);
            if (gj_ct != 1.0) y = clamp(floor(((y / 255.0 - 0.5) * gj_ct + 0.5) * 256.0), 0.0, 255.0);
            if (gj_sa != 1.0) {
                cb = clamp(floor(((cb / 255.0 - 0.5) * gj_sa + 0.5) * 256.0), 0.0, 255.0);
                cr = clamp(floor(((cr / 255.0 - 0.5) * gj_sa + 0.5) * 256.0), 0.0, 255.0);
            }
            if (gj_yuvout > 0.5) {
                color.rgb = vec3(y, cb, cr) / 255.0;
                return color;
            }
            float e = y - 16.0, d = cb - 128.0, f = cr - 128.0;
            vec3 rgb = vec3(floor((298.0 * e + 409.0 * f + 128.0) / 256.0),
                            floor((298.0 * e - 100.0 * d - 208.0 * f + 128.0) / 256.0),
                            floor((298.0 * e + 516.0 * d + 128.0) / 256.0));
            color.rgb = clamp(rgb, 0.0, 255.0) / 255.0;
            return color;
        }

        """;

    // The look with the light and the dark parts and vibrance in it: the very lines of Look, and these put in. - The
    // light and the dark parts after the brightness curve, on the greatest and the least alike (Light.Tones): gj_hs the
    // dark parts' a, gj_hh the light parts' c. With no brightness the curve's numbers are those that leave it as it is. -
    // Vibrance on Cb and Cr before contrast and saturation (ColorAdjust.VibranceFactor): gj_vi is a.
    static string MakeLookMore() {
        // (In lines that end as Look's own do, whatever the file was saved with.)
        string text = Look.Replace("\r\n", "\n", StringComparison.Ordinal);
        string Put(string after, string lines) {
            int at = text.IndexOf(after, StringComparison.Ordinal);
            if (at < 0 || text.IndexOf(after, at + 1, StringComparison.Ordinal) >= 0) throw new InvalidOperationException("the look's text has changed: " + after);
            return text[..(at + after.Length)] + lines.Replace("\r\n", "\n", StringComparison.Ordinal) + text[(at + after.Length)..];
        }
        text = Put("//!PARAM gj_yuvout\n//!TYPE float\n0.0\n",
            "//!PARAM gj_hs\n//!TYPE float\n0.0\n//!PARAM gj_hh\n//!TYPE float\n0.0\n//!PARAM gj_vi\n//!TYPE float\n0.0\n//!PARAM gj_vs\n//!TYPE float\n0.7\n");
        // (The lines put in stand as far in as the line they come after.)
        text = Put("f = gj_b + (1.0 - gj_b - gj_d) * f;\n", """
                    if (gj_hs != 0.0 || gj_hh != 0.0) {
                        f = clamp(f, 0.0, 1.0);
                        f = f + gj_hs * f * (1.0 - f) * (1.0 - f);
                        f = f + gj_hh * f * f * (1.0 - f);
                    }

            """);
        text = Put("float cr = clamp(floor((112.0 * c.r - 94.0 * c.g - 18.0 * c.b + 128.0) / 256.0) + 128.0, 0.0, 255.0);\n", """
                if (gj_vi != 0.0) {
                    float u = cb - 128.0, v = cr - 128.0, chroma = sqrt(u * u + v * v);
                    float pale = 1.0 - min(chroma / 96.0, 1.0);
                    float skin = clamp(((0.722 * v - 0.692 * u) / max(chroma, 1.0) - 0.8) * 5.0, 0.0, 1.0);
                    float k = 1.0 + gj_vi * (pale * pale) * (1.0 - (gj_vi > 0.0 ? gj_vs : 0.0) * (skin * skin));
                    cb = clamp(floor(128.0 + u * k + 0.5), 0.0, 255.0);
                    cr = clamp(floor(128.0 + v * k + 0.5), 0.0, 255.0);
                }

            """);
        const string Early = "if (gj_ct == 1.0 && gj_sa == 1.0 && gj_yuvout < 0.5) {";
        if (text.IndexOf(Early, StringComparison.Ordinal) < 0) throw new InvalidOperationException("the look's text has changed: " + Early);
        return text.Replace(Early, "if (gj_ct == 1.0 && gj_sa == 1.0 && gj_vi == 0.0 && gj_yuvout < 0.5) {", StringComparison.Ordinal)
            .Replace("//!DESC GanJik look", "//!DESC GanJik look (light and dark parts, vibrance)", StringComparison.Ordinal);
    }

    // (Made the first time it is asked for: the table of texts above is made before a field written down here would be.)
    static string? lookMore;
    internal static string LookMore => lookMore ??= MakeLookMore();

    // Unsharp 5x5 on Y (weights 1 4 6 4 1 each way), in two passes: across, then down and sharpen.
    internal const string Sharp = """
        //!PARAM gj_sh
        //!TYPE float
        0.0
        //!PARAM gj_yuvin
        //!TYPE float
        0.0
        //!HOOK MAIN
        //!BIND HOOKED
        //!SAVE GJBLUR
        //!COMPONENTS 1
        //!DESC GanJik sharpness (across)
        float lumaAt(vec2 off) {
            vec3 c = floor(clamp(HOOKED_texOff(off).rgb, 0.0, 1.0) * 255.0 + 0.5);
            if (gj_yuvin > 0.5) return c.r;
            return clamp(floor((66.0 * c.r + 129.0 * c.g + 25.0 * c.b + 128.0) / 256.0) + 16.0, 0.0, 255.0);
        }
        vec4 hook() {
            float s = lumaAt(vec2(-2.0, 0.0)) + 4.0 * lumaAt(vec2(-1.0, 0.0)) + 6.0 * lumaAt(vec2(0.0, 0.0))
                    + 4.0 * lumaAt(vec2(1.0, 0.0)) + lumaAt(vec2(2.0, 0.0));
            return vec4(s / 4096.0, 0.0, 0.0, 1.0);
        }
        //!HOOK MAIN
        //!BIND HOOKED
        //!BIND GJBLUR
        //!DESC GanJik sharpness (down)
        vec4 hook() {
            float sum = GJBLUR_texOff(vec2(0.0, -2.0)).x + 4.0 * GJBLUR_texOff(vec2(0.0, -1.0)).x + 6.0 * GJBLUR_texOff(vec2(0.0, 0.0)).x
                      + 4.0 * GJBLUR_texOff(vec2(0.0, 1.0)).x + GJBLUR_texOff(vec2(0.0, 2.0)).x;
            float blurred = floor((sum * 4096.0 + 128.0) / 256.0);
            vec4 color = HOOKED_texOff(0);
            vec3 c = floor(clamp(color.rgb, 0.0, 1.0) * 255.0 + 0.5);
            float y = c.r, cb = c.g, cr = c.b;
            if (gj_yuvin < 0.5) {
                y  = clamp(floor((66.0 * c.r + 129.0 * c.g + 25.0 * c.b + 128.0) / 256.0) + 16.0, 0.0, 255.0);
                cb = clamp(floor((-38.0 * c.r - 74.0 * c.g + 112.0 * c.b + 128.0) / 256.0) + 128.0, 0.0, 255.0);
                cr = clamp(floor((112.0 * c.r - 94.0 * c.g - 18.0 * c.b + 128.0) / 256.0) + 128.0, 0.0, 255.0);
            }
            y = clamp(y + floor((y - blurred) * gj_sh), 0.0, 255.0);
            float e = y - 16.0, d = cb - 128.0, f = cr - 128.0;
            vec3 rgb = vec3(floor((298.0 * e + 409.0 * f + 128.0) / 256.0),
                            floor((298.0 * e - 100.0 * d - 208.0 * f + 128.0) / 256.0),
                            floor((298.0 * e + 516.0 * d + 128.0) / 256.0));
            color.rgb = clamp(rgb, 0.0, 255.0) / 255.0;
            return color;
        }

        """;

    // The whole stored picture turned, as big as it is on screen (gj_pw, gj_ph: before its turn, in dots) and where it is
    // (gj_px, gj_py: its middle from the room's middle, in parts of the room), drawn straight at the size of the room: the same
    // arithmetic as ViewLayout.ToPicture. Outside the picture is black, and the dots its edge goes through are part black (the
    // player's scaler, which came after the turn before, smoothed that edge). Nothing scales after it, so it does what the scaler
    // did: shown at less than half its size more than one place is read for each dot (four, then sixteen, across the turned dot;
    // one alone would skip stored dots), and enlarged it is drawn with a cubic curve (Catmull-Rom, sixteen stored dots in nine
    // readings) instead of the straight line between two dots, which looks soft.
    const string Turn = """
        //!PARAM gj_cos
        //!TYPE float
        1.0
        //!PARAM gj_sin
        //!TYPE float
        0.0
        //!PARAM gj_pw
        //!TYPE float
        1.0
        //!PARAM gj_ph
        //!TYPE float
        1.0
        //!PARAM gj_px
        //!TYPE float
        0.0
        //!PARAM gj_py
        //!TYPE float
        0.0
        //!HOOK MAIN
        //!BIND HOOKED
        //!WIDTH OUTPUT.w
        //!HEIGHT OUTPUT.h
        //!DESC GanJik turn
        vec3 gj_at(vec2 uv) { return HOOKED_tex(clamp(uv, 0.0, 1.0)).rgb; }
        vec3 gj_cubic(vec2 uv) {
            vec2 dot = uv * HOOKED_size, c = floor(dot - 0.5) + 0.5, f = dot - c;
            vec2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
            vec2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
            vec2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
            vec2 w3 = f * f * (-0.5 + 0.5 * f);
            vec2 w = w1 + w2, a = (c - 1.0) * HOOKED_pt, b = (c + w2 / w) * HOOKED_pt, d = (c + 2.0) * HOOKED_pt;
            vec3 sum = gj_at(vec2(b.x, b.y)) * w.x * w.y
                     + (gj_at(vec2(a.x, b.y)) * w0.x + gj_at(vec2(d.x, b.y)) * w3.x) * w.y
                     + (gj_at(vec2(b.x, a.y)) * w0.y + gj_at(vec2(b.x, d.y)) * w3.y) * w.x
                     + (gj_at(vec2(a.x, a.y)) * w0.x + gj_at(vec2(d.x, a.y)) * w3.x) * w0.y
                     + (gj_at(vec2(a.x, d.y)) * w0.x + gj_at(vec2(d.x, d.y)) * w3.x) * w3.y;
            return max(sum, vec3(0.0));
        }
        vec4 hook() {
            vec2 pic = max(vec2(gj_pw, gj_ph), vec2(1.0));
            vec2 p = (HOOKED_pos - 0.5 - vec2(gj_px, gj_py)) * abs(target_size);
            vec2 uv = vec2(gj_cos * p.x + gj_sin * p.y, -gj_sin * p.x + gj_cos * p.y) / pic + 0.5;
            vec2 inside = (0.5 - abs(uv - 0.5)) * pic + 0.5;
            float part = clamp(min(inside.x, inside.y), 0.0, 1.0);
            if (part <= 0.0) return vec4(0.0, 0.0, 0.0, 1.0);
            float many = max(HOOKED_size.x / pic.x, HOOKED_size.y / pic.y);
            if (many < 0.99) return vec4(gj_cubic(uv) * part, 1.0);
            if (many <= 2.0) return vec4(gj_at(uv) * part, 1.0);
            vec2 du = vec2(gj_cos, -gj_sin) / pic, dv = vec2(gj_sin, gj_cos) / pic;
            vec3 c = vec3(0.0);
            if (many <= 4.0) {
                c = 0.25 * (gj_at(uv - 0.25 * du - 0.25 * dv) + gj_at(uv + 0.25 * du - 0.25 * dv)
                          + gj_at(uv - 0.25 * du + 0.25 * dv) + gj_at(uv + 0.25 * du + 0.25 * dv));
            } else {
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                        c += 0.0625 * gj_at(uv + (float(x) - 1.5) * 0.25 * du + (float(y) - 1.5) * 0.25 * dv);
            }
            return vec4(c * part, 1.0);
        }

        """;
}
