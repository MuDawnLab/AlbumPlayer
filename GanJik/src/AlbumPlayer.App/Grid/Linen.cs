using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AlbumPlayer.App.Grid;

/// <summary>
/// Linen cloth fill: empty cells at the end of a row display an album-cover linen weave, and when sorted by date modified,
/// show the next row's date in gold foil. Nothing is read from a file: the weave is worked out once for the theme and the
/// screen's scale into a picture that repeats without a seam, and a month in foil once per month and width; drawing
/// them is only copying pictures, dot for dot.
/// </summary>
static class Linen {
    // ----- the weave -----
    // The draft at Windows' 150%: 72 threads two dots wide each way (144 dots), each thread a little lighter or darker along its
    // length and as a whole, over and under in turn, a little darker at its edge, with a fine grain, softened a little.
    const int Threads = 72, Seed = 7;
    const double Along = 0.6, Whole = 0.8, Over = 0.55, Edge = 0.35, Grain = 0.25;
    const double AlongCut = 0.02, GrainCut = 0.25;   // how smooth, in waves per dot (for threads two dots wide)
    // The cloth's color and how far a thread goes from it (0-255), as in the draft's linen_light and linen_dark.
    static readonly Color LightCloth = Color.FromRgb(0xE4, 0xE6, 0xEA), DarkCloth = Color.FromRgb(0x22, 0x24, 0x28);
    const double LightStrength = 7, DarkStrength = 8;
    // The picture holds the weave this many dots wide at least (repeated), so a box takes a few copies to cover, not dozens.
    const int LeastSide = 512;

    /// <summary>The draft's 1-dot line inside the box (box-shadow: inset 0 0 0 1px): the cloth's edge.</summary>
    public static Color EdgeOf(bool dark) => dark ? Color.FromArgb(0x40, 0, 0, 0) : Color.FromArgb(0x0A, 40, 50, 70);

    /// <summary>How many screen dots a thread takes: two at Windows' 150%, as in the draft, so the cloth looks the same at any scale.</summary>
    public static int ThreadWidth(double screen) => Math.Max(1, (int)Math.Round(screen * 4 / 3));

    /// <summary>The weave as a picture of screen dots (96 dpi: one unit of it is one dot), repeating without a seam at its edges.</summary>
    public static WriteableBitmap Cloth(int thread, bool dark) {
        int size = Threads * thread;
        var weave = Weave(thread, size);
        var cloth = dark ? DarkCloth : LightCloth;
        double strength = dark ? DarkStrength : LightStrength;
        int copies = Math.Max(1, (LeastSide + size - 1) / size), side = size * copies;
        var one = new byte[size * 4];
        var row = new byte[side * 4];
        var bitmap = new WriteableBitmap(new PixelSize(side, side), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var locked = bitmap.Lock();
        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                double v = weave[y * size + x] * strength;
                int i = x * 4;
                one[i] = (byte)Math.Clamp(cloth.B + v, 0, 255);
                one[i + 1] = (byte)Math.Clamp(cloth.G + v, 0, 255);
                one[i + 2] = (byte)Math.Clamp(cloth.R + v, 0, 255);
                one[i + 3] = 255;
            }
            for (int c = 0; c < copies; c++) Buffer.BlockCopy(one, 0, row, c * size * 4, size * 4);
            for (int c = 0; c < copies; c++) Marshal.Copy(row, 0, locked.Address + (c * size + y) * locked.RowBytes, side * 4);
        }
        return bitmap;
    }

    // From -1 to 1, size by size dots.
    static double[] Weave(int thread, int size) {
        double per = 2.0 / thread;
        var random = new Random(Seed);
        var along = Kernel(size, AlongCut * per);
        var rows = new double[Threads][];
        var columns = new double[Threads][];
        for (int i = 0; i < Threads; i++) rows[i] = ThreadLine(size, along, random);
        for (int i = 0; i < Threads; i++) columns[i] = ThreadLine(size, along, random);
        var grain = FineGrain(size, Kernel(size, GrainCut * per), random);
        var v = new double[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) {
                // The thread on top here: the one going across on every other square, the one going down on the rest.
                bool across = (x / thread + y / thread) % 2 == 0;
                double t = across ? rows[y / thread][x] + Over : columns[x / thread][y] - Over;
                // (a thread is round: its last dot is a little darker)
                if (thread > 1 && (across ? y % thread : x % thread) == thread - 1) t -= Edge;
                v[y * size + x] = t + grain[y * size + x] * Grain;
            }
        // Softened: each dot half itself and an eighth of each of the four beside it, round the edges.
        var soft = new double[size * size];
        double most = 0;
        for (int y = 0; y < size; y++) {
            int up = (y + size - 1) % size, down = (y + 1) % size;
            for (int x = 0; x < size; x++) {
                int left = (x + size - 1) % size, right = (x + 1) % size;
                double s = (4 * v[y * size + x] + v[up * size + x] + v[down * size + x] + v[y * size + left] + v[y * size + right]) / 8;
                soft[y * size + x] = s;
                most = Math.Max(most, Math.Abs(s));
            }
        }
        for (int i = 0; i < soft.Length; i++) soft[i] /= most + 1e-9;
        return soft;
    }

    // One thread along the cloth: smooth changes along it, and all of it a little lighter or darker than the others.
    static double[] ThreadLine(int size, (int At, double Part)[] kernel, Random random) {
        var n = new double[size];
        for (int i = 0; i < size; i++) n[i] = Normal(random);
        var line = Standard(Smooth(n, kernel));
        double whole = Normal(random) * Whole;
        for (int i = 0; i < size; i++) line[i] = line[i] * Along + whole;
        return line;
    }

    // The grain over the whole weave, smoothed across and down.
    static double[] FineGrain(int size, (int At, double Part)[] kernel, Random random) {
        var n = new double[size * size];
        for (int i = 0; i < n.Length; i++) n[i] = Normal(random);
        var line = new double[size];
        for (int y = 0; y < size; y++) {
            Array.Copy(n, y * size, line, 0, size);
            Array.Copy(Smooth(line, kernel), 0, n, y * size, size);
        }
        for (int x = 0; x < size; x++) {
            for (int y = 0; y < size; y++) line[y] = n[y * size + x];
            var smooth = Smooth(line, kernel);
            for (int y = 0; y < size; y++) n[y * size + x] = smooth[y];
        }
        return Standard(n);
    }

    // The draft's smoothing (keeping the waves below the cut-off, exp(-f² / 2c²), round the edges) as the same sum done on the dots.
    static (int At, double Part)[] Kernel(int size, double cut) {
        var parts = new double[size];
        for (int m = 0; m < size; m++) {
            double sum = 0;
            for (int j = 0; j < size; j++) {
                double f = (j < (size + 1) / 2 ? j : j - size) / (double)size;
                sum += Math.Exp(-f * f / (2 * cut * cut)) * Math.Cos(2 * Math.PI * ((long)j * m % size) / size);
            }
            parts[m] = sum / size;
        }
        double most = parts.Max(Math.Abs);
        return parts.Select((p, m) => (m, p)).Where(p => Math.Abs(p.p) > most * 1e-7).ToArray();
    }

    static double[] Smooth(double[] n, (int At, double Part)[] kernel) {
        int size = n.Length;
        var o = new double[size];
        for (int x = 0; x < size; x++) {
            double sum = 0;
            foreach (var (at, part) in kernel) sum += n[(x - at + size) % size] * part;
            o[x] = sum;
        }
        return o;
    }

    // Moved to an average of 0 and spread to 1.
    static double[] Standard(double[] v) {
        double mean = v.Average(), spread = Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Length);
        for (int i = 0; i < v.Length; i++) v[i] = (v[i] - mean) / (spread + 1e-9);
        return v;
    }

    static double Normal(Random random) {
        double u = 1 - random.NextDouble(), w = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * w);
    }

    // ----- the month in foil -----
    // The draft's letters: 12.5 points, semibold, spaced by a fifth of their size; the foil runs light, dark, light from top to bottom
    // over the line, and a hairline of light under it (in the dark theme a hairline of shadow over it) presses it into the cloth.
    public const double FoilSize = 12.5;
    const double Spacing = 0.2;
    static readonly (double At, Color Color)[] LightFoil = [(0, Color.FromRgb(0xBB, 0xA4, 0x7A)), (0.55, Color.FromRgb(0x8F, 0x78, 0x53)), (1, Color.FromRgb(0xA8, 0x8F, 0x63))];
    static readonly (double At, Color Color)[] DarkFoil = [(0, Color.FromRgb(0xE6, 0xD6, 0xAE)), (0.52, Color.FromRgb(0xB9, 0xA1, 0x74)), (1, Color.FromRgb(0xD6, 0xC2, 0x91))];
    static readonly Color LightHairline = Color.FromArgb(0xBF, 255, 255, 255), DarkHairline = Color.FromArgb(0x80, 0, 0, 0);

    /// <summary>The words in foil as a picture of screen dots (96 dpi: one unit of it is one dot), the line in the middle of it, at most
    /// <paramref name="room"/> wide (the spacing goes first, then the letters get smaller). Null when there is no room for them.</summary>
    public static WriteableBitmap? Foil(string words, Typeface typeface, double room, double device, bool dark) {
        if (room < 12 || words.Length == 0) return null;
        var letters = new List<string>();
        var each = StringInfo.GetTextElementEnumerator(words);
        while (each.MoveNext()) letters.Add(each.GetTextElement());
        double size = FoilSize;
        FormattedText Lay(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, Brushes.White);
        double[] widths = letters.Select(l => Lay(l).WidthIncludingTrailingWhitespace).ToArray();
        double plain = widths.Sum(), spacing = Spacing * size;
        if (plain + spacing * letters.Count > room) {
            spacing = Math.Max(0, (room - plain) / letters.Count);
            if (plain > room) {
                size *= room / plain;
                widths = letters.Select(l => Lay(l).WidthIncludingTrailingWhitespace).ToArray();
            }
        }
        double line = Lay(words).Height, wide = widths.Sum() + spacing * letters.Count;
        int hair = Math.Max(1, (int)Math.Round(device / 1.5));
        int across = (int)Math.Ceiling(wide * device) + 2, down = (int)Math.Ceiling(line * device) + 2 * hair;
        // The letters in white on nothing: how much of each dot they cover.
        var cover = new byte[across * down * 4];
        using (var mask = new RenderTargetBitmap(new PixelSize(across, down), new Vector(96 * device, 96 * device))) {
            using (var context = mask.CreateDrawingContext(true))
            using (context.PushTextOptions(new TextOptions { TextRenderingMode = TextRenderingMode.Antialias })) {
                double x = 1 / device;
                for (int i = 0; i < letters.Count; i++) {
                    context.DrawText(Lay(letters[i]), new Point(x, hair / device));
                    x += widths[i] + spacing;
                }
            }
            var pin = GCHandle.Alloc(cover, GCHandleType.Pinned);
            try { mask.CopyPixels(new PixelRect(0, 0, across, down), pin.AddrOfPinnedObject(), cover.Length, across * 4); } finally { pin.Free(); }
        }
        var stops = dark ? DarkFoil : LightFoil;
        var hairline = dark ? DarkHairline : LightHairline;
        int shift = dark ? -hair : hair;
        double tall = line * device, hairPart = hairline.A / 255.0;
        var dots = new byte[across * down * 4];
        for (int y = 0; y < down; y++) {
            var foil = FoilAt(stops, Math.Clamp((y + 0.5 - hair) / tall, 0, 1));
            int from = y - shift;
            for (int x = 0; x < across; x++) {
                double a = cover[(y * across + x) * 4 + 3] / 255.0;
                double h = from >= 0 && from < down ? cover[(from * across + x) * 4 + 3] / 255.0 * hairPart : 0;
                double under = h * (1 - a);
                int i = (y * across + x) * 4;
                // (premultiplied: the foil over the hairline)
                dots[i] = (byte)Math.Round(foil.B * a + hairline.B * under);
                dots[i + 1] = (byte)Math.Round(foil.G * a + hairline.G * under);
                dots[i + 2] = (byte)Math.Round(foil.R * a + hairline.R * under);
                dots[i + 3] = (byte)Math.Round(255 * (a + under));
            }
        }
        var bitmap = new WriteableBitmap(new PixelSize(across, down), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var locked = bitmap.Lock())
            for (int y = 0; y < down; y++) Marshal.Copy(dots, y * across * 4, locked.Address + y * locked.RowBytes, across * 4);
        return bitmap;
    }

    // The foil's color this far down the line.
    static Color FoilAt((double At, Color Color)[] stops, double t) {
        for (int i = 1; i < stops.Length; i++) {
            if (t > stops[i].At) continue;
            var (at0, c0) = stops[i - 1];
            var (at1, c1) = stops[i];
            double k = at1 > at0 ? (t - at0) / (at1 - at0) : 0;
            byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * k);
            return Color.FromRgb(Mix(c0.R, c1.R), Mix(c0.G, c1.G), Mix(c0.B, c1.B));
        }
        return stops[^1].Color;
    }
}
