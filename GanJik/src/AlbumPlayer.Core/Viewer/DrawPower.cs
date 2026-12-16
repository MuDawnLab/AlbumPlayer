using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>What [내 컴퓨터에서 재 보기] found: a video of <paramref name="Width"/>×<paramref name="Height"/> at
/// <paramref name="Fps"/> scenes a second, drawn the fine way, took the graphics card <paramref name="DrawMs"/> a scene, and in
/// <paramref name="Seconds"/> seconds of playing <paramref name="Dropped"/> scenes were not shown in time. <paramref name="Work"/> is how
/// much more an adjusted or turned picture costs than a plain one (<see cref="DrawPower.Work"/>), so that
/// <paramref name="PixelsPerSecond"/> is what this computer draws of a plain picture: <c>W × H × work × 1000 ÷ DrawMs</c>.</summary>
public sealed record DrawMeasure(int Width, int Height, double Fps, double DrawMs, int Dropped, double Seconds, double Work, double PixelsPerSecond, DateTime When);

/// <summary>
/// How much this computer's graphics card draws in a second, measured only when the person presses [내 컴퓨터에서 재 보기], and
/// the formulas that use it so that a video does not stutter for want of drawing.
///
/// 1. The load of a video, in dots drawn a second: L = width × height × scenes a second × work, where work is 1 for a
/// plain picture, ×1.4 with adjustments and ×4 turned (from the measurements written in <see cref="Drawing"/>:
/// brighter and more contrast 11.2 against 8.1 ms in 1920×1080 and 16.1 against 10.6 in 2560×1440, about 1.4; turned
/// 34.8 to 43.1 against 8.1, and 28.2 to 38.9 against 10.6, about 4). Zoom is not counted: the stored picture is
/// worked on whole however big it shows, and what it shows at is in the light drawing's own rule. 2. What the computer
/// can do, C, from the measuring: C = W × H × work × 1000 ÷ T, T the milliseconds the card took for one scene. 3.
/// Drawn at a part s of its size, a picture costs s² of the work (the dots are s·W × s·H). So a video whose load is
/// more than the room there is (C × <see cref="Room"/>) starts at s = √(C × Room ÷ L): the most that fits. 4. While it
/// plays the same rule is used with what is measured (the dynamic resolution of games): the scene took T at s, the
/// scene's time is 1000 ÷ scenes a second, and T × (s'/s)² should be Room of it: s' = s × √(Room × 1000 ÷ scenes a
/// second ÷ T). 5. When scenes begin to be missed for want of drawing, s is cut at once to <see cref="Cut"/> of itself
/// (0.71² ≈ ½: half the work, as a sender on the internet halves what it sends when packets are lost, AIMD of TCP),
/// and raised by <see cref="Rise"/> a second once it has been quiet for <see cref="QuietSecs"/> seconds, only while
/// rule 4 says the whole step fits. So it comes to rest where the picture fits instead of going up and down. Room is ¾
/// of a scene's time: the card also draws the rest of the screen, and a scene now and then takes longer than the
/// average.
/// </summary>
public static class DrawPower {
    public static double Room => MathParams.Current.DrawRoom;
    public static double LookWork => MathParams.Current.DrawLookWork;
    public static double TurnWork => MathParams.Current.DrawTurnWork;
    public static double Cut => MathParams.Current.AimdCut;
    public static double Rise => MathParams.Current.AimdRise;
    public static double QuietSecs => MathParams.Current.AimdQuietSecs;
    /// <summary>Changes smaller than this are not made: each one is a new size for the card, and the picture would not look steadier.</summary>
    public const double Step = 0.03;
    const string Head = "# Album Player: what [내 컴퓨터에서 재 보기] measured. key, value";

    static readonly Lock Gate = new();
    static DrawMeasure? last;

    /// <summary>The last measuring, kept on C: (null: never measured).</summary>
    public static DrawMeasure? Last { get { lock (Gate) return last; } }

    /// <summary>Dots of a plain picture this computer draws in a second; 0 while it has not been measured.</summary>
    public static double Capacity { get { lock (Gate) return last?.PixelsPerSecond ?? 0; } }

    /// <summary>How much more an adjusted or turned picture costs than a plain one.</summary>
    public static double Work(bool looked, bool turned) => (looked ? LookWork : 1) * (turned ? TurnWork : 1);

    /// <summary>Rule 1: the dots a video asks to be drawn a second.</summary>
    public static double Burden(double width, double height, double fps, double work) => width * height * fps * work;

    /// <summary>Rule 2: what was measured, made into the dots of a plain picture a second.</summary>
    public static double PixelsPerSecond(double width, double height, double work, double drawMs) =>
        drawMs > 0 ? width * height * work * 1000 / drawMs : 0;

    /// <summary>Rule 3: the part of its size a video starts at (1: as it is). Nothing measured: 1.</summary>
    public static double StartPart(double burden, double capacity, double floor) =>
        capacity <= 0 || burden <= capacity * Room ? 1 : Snap(Math.Max(floor, Math.Sqrt(capacity * Room / burden)));

    /// <summary>Rule 4: the part that fits, for a scene that took <paramref name="drawMs"/> at <paramref name="part"/>.</summary>
    public static double Fits(double part, double drawMs, double sceneMs) =>
        drawMs > 0 && sceneMs > 0 ? part * Math.Sqrt(Room * sceneMs / drawMs) : 1;

    /// <summary>Rounded to hundredths, and 1 when it is that close: no small making-smaller pass for a picture almost at its size.</summary>
    public static double Snap(double part) => part >= 0.97 ? 1 : Math.Round(Math.Clamp(part, 0.25, 1), 2);

    /// <summary>Target draw scale s_i = sqrt(C_i / L_i) given allocated capacity C_i and burden L_i.</summary>
    public static double TargetPart(double allocatedCapacity, double burden, double floor) =>
        burden <= 0 || allocatedCapacity <= 0 || allocatedCapacity >= burden ? 1 : Snap(Math.Max(floor, Math.Sqrt(allocatedCapacity / burden)));

    /// <summary>
    /// Weighted fair water-filling allocation of <paramref name="totalCapacity"/> across active windows.
    /// Each window receives proportional share w_i / sum(w), capped at its burden L_i; any surplus is
    /// redistributed proportionally to unsatisfied windows (2-pass / iterative until convergence).
    /// </summary>
    public static double[] AllocateWaterFill(double totalCapacity, ReadOnlySpan<(double Burden, double Weight)> items) {
        int n = items.Length;
        var alloc = new double[n];
        if (n == 0 || totalCapacity <= 0) return alloc;
        Span<bool> done = n <= 32 ? stackalloc bool[n] : new bool[n];

        done.Clear();
        double totalWeight = 0;
        for (int i = 0; i < n; i++) {
            if (items[i].Burden <= 0 || items[i].Weight <= 0) done[i] = true;
            else totalWeight += items[i].Weight;
        }
        if (totalWeight <= 0) return alloc;

        double remaining = totalCapacity;
        for (int pass = 0; pass < n && remaining > 1e-3 && totalWeight > 0; pass++) {
            double nextRemaining = 0, nextWeight = 0;
            bool cappedAny = false;
            for (int i = 0; i < n; i++) {
                if (done[i]) continue;
                double add = remaining * (items[i].Weight / totalWeight);
                if (alloc[i] + add >= items[i].Burden) {
                    nextRemaining += (alloc[i] + add) - items[i].Burden;
                    alloc[i] = items[i].Burden;
                    done[i] = true;
                    cappedAny = true;
                } else {
                    alloc[i] += add;
                    nextWeight += items[i].Weight;
                }
            }
            if (!cappedAny) break;
            remaining = nextRemaining;
            totalWeight = nextWeight;
        }
        return alloc;
    }

    /// <summary>What was measured before (at the start, off the screen thread). A missing or spoiled file is nothing measured.</summary>
    public static void Load(string file) {
        try {
            if (!File.Exists(file)) return;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(file)) {
                if (line.StartsWith('#')) continue;
                int tab = line.IndexOf('\t');
                if (tab > 0) values[line[..tab]] = line[(tab + 1)..];
            }
            double N(string key) => values.TryGetValue(key, out string? text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && v >= 0 ? v : -1;
            double w = N("width"), h = N("height"), fps = N("fps"), ms = N("drawMs"), dropped = N("dropped"), secs = N("seconds"), work = N("work"), power = N("pixelsPerSecond");
            if (w <= 0 || h <= 0 || fps <= 0 || ms <= 0 || power <= 0 || work <= 0) return;
            DateTime when = values.TryGetValue("when", out string? at) && DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
            lock (Gate) last ??= new DrawMeasure((int)w, (int)h, fps, ms, (int)Math.Max(0, dropped), Math.Max(0, secs), work, power, when);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    /// <summary>A new measuring: kept at once, and written to C: (all of it to a file beside, which then takes the name; no file: only
    /// kept). Off the screen thread.</summary>
    public static void Keep(string file, DrawMeasure measure) {
        lock (Gate) last = measure;
        if (file.Length == 0) return;
        static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        string text = string.Join("\n", Head,
            "width\t" + measure.Width, "height\t" + measure.Height, "fps\t" + N(measure.Fps), "drawMs\t" + N(measure.DrawMs),
            "dropped\t" + measure.Dropped, "seconds\t" + N(measure.Seconds), "work\t" + N(measure.Work),
            "pixelsPerSecond\t" + measure.PixelsPerSecond.ToString("0", CultureInfo.InvariantCulture),
            "when\t" + measure.When.ToString("o", CultureInfo.InvariantCulture)) + "\n";
        string temp = file + ".tmp";
        try {
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
