using System.Globalization;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>A picture several hold at once (the scenes that are kept, the part that plays): it is let go when the last
/// of them drops it.</summary>
public sealed class ScenePicture {
    int holders = 1;
    public SKBitmap Bitmap { get; }
    public ScenePicture(SKBitmap bitmap) { Bitmap = bitmap; }

    /// <summary>One more holds it. Null when it has been let go already.</summary>
    public ScenePicture? Take() {
        while (true) {
            int now = Volatile.Read(ref holders);
            if (now <= 0) return null;
            if (Interlocked.CompareExchange(ref holders, now + 1, now) == now) return this;
        }
    }

    public void Drop() { if (Interlocked.Decrement(ref holders) == 0) Bitmap.Dispose(); }
}

/// <summary>
/// The scenes the preview of a moving picture plays before the file itself is made (the old app's DraftScenes). They
/// are read at a fixed step, already cut and small (smaller still for big videos), and kept: moving a handle only reads
/// the scenes that are new, and shortening the part reads nothing. Speed matters more here than exact frames or quality.
/// The adjustments are not in them, so those can change without anything being read again.
/// </summary>
public sealed class DraftScenes : IDisposable {
    public const int Most = 400;
    // What the kept scenes may take together.
    const long MostBytes = 220L << 20;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly string ffmpeg, path, before;
    readonly Mpv.MovingPicture? moving;
    readonly string chain;
    readonly Dictionary<long, ScenePicture> scenes = new();
    readonly Lock gate = new();
    readonly int mostScenes;
    long keepFirst, keepLast = -1;
    bool gone;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Milliseconds between scenes; never smaller than the time between the original's own pictures.</summary>
    public long Step { get; }

    /// <param name="width">The original's upright size.</param>
    /// <param name="side">How long the scenes' long side is at most.</param>
    /// <param name="frameMs">How long one of the original's pictures shows (0: not known).</param>
    public DraftScenes(string ffmpeg, string path, Mpv.MovingPicture? moving, int width, int height, CropFraction crop, double turn, long stepMs, double frameMs, int side, string? untagged = null) {
        this.ffmpeg = ffmpeg;
        this.path = path;
        this.moving = moving;
        Step = Math.Clamp(Math.Max(stepMs, (long)Math.Ceiling(frameMs - 0.001)), 1, 2000);
        // The bigger the original, the smaller the preview.
        if ((long)width * height >= 8000000) side = Math.Min(side, 400);
        var plan = CoverPlan.From(width, height, crop, turn, Math.Max(64, side));
        Width = plan.Width;
        Height = plan.Height;
        mostScenes = (int)Math.Clamp(MostBytes / Math.Max(1, (long)Width * Height * 4), 40, Most);
        var steps = FilterText.Cut(plan, Width, Height);
        bool rgb = moving != null || path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
        steps.AddRange(FilterText.ToRgb(untagged, rgb ? 0 : Width, Height));
        chain = FilterText.Chain(steps);
        before = moving == null ? " -i " + Ffmpeg.Quote(path) : "";
    }

    long First(double from) => (long)Math.Ceiling(Math.Max(0, from) / Step - 0.001);
    long Last(double to) => (long)Math.Floor(Math.Max(0, to) / Step + 0.001);
    // A long part reads every 2nd, 3rd... scene so that it never needs more pictures than may be kept.
    long Stride(long first, long last) => (last - first) / mostScenes + 1;
    static long Align(long slot, long stride) => (slot + stride - 1) / stride * stride;

    /// <summary>The real time between the scenes of this part.</summary>
    public long PartStep(double from, double to) { long first = First(from); return Step * Stride(first, Math.Max(first, Last(to))); }

    bool Has(long slot) { lock (gate) return scenes.ContainsKey(slot); }

    /// <summary>Reads whatever scenes of the part are not kept yet. On a worker.</summary>
    /// <param name="playing">This is the part that plays: its pictures are not let go for the strip's sake.</param>
    public void Fill(double from, double to, CancellationToken stop, bool playing = false) {
        IoGuard.AssertOffUi();
        long first = First(from), last = Math.Max(first, Last(to)), stride = Stride(first, last);
        if (playing) lock (gate) { keepFirst = first; keepLast = last; }
        long run = -1, chunk = Math.Max(4, 3000 / (Step * stride));
        for (long slot = Align(first, stride); slot <= last + stride; slot += stride) {
            bool missing = slot <= last && !Has(slot);
            if (missing && run < 0) run = slot;
            // Long parts are read a few seconds at a time, so a change that stops the reading loses little.
            if (missing && run >= 0 && (slot - run) / stride >= chunk) { stop.ThrowIfCancellationRequested(); ReadRun(run, slot - stride, stride, stop, quiet: !playing); run = slot; }
            if (!missing && run >= 0) { stop.ThrowIfCancellationRequested(); ReadRun(run, slot - stride, stride, stop, quiet: !playing); run = -1; }
        }
        Trim(first, last, stride);
    }

    void ReadRun(long a, long b, long stride, CancellationToken stop, bool quiet) {
        long gap = Step * stride, count = (b - a) / stride + 1;
        double start = a * Step / 1000.0, length = count * gap / 1000.0;
        string input;
        Action<Stream>? feed = null;
        if (moving is { } picture) {
            long first = Math.Clamp((long)(start * picture.TicksPerSecond + 0.0001), 0, Math.Max(0, picture.Ticks - 1)), ticks = Math.Max(1, Math.Min(picture.Ticks - first, (long)Math.Ceiling(length * picture.TicksPerSecond)));
            input = string.Create(Inv, $"-f rawvideo -pix_fmt bgr0 -s {picture.Width}x{picture.Height} -r {picture.TicksPerSecond:0.######} -i pipe:0");
            feed = to => MovingMaker.Feed(picture, first, ticks, to, stop);
        } else input = "-nostdin -ss " + start.ToString("0.######", Inv) + " -t " + length.ToString("0.######", Inv) + before;
        string arguments = "-v error " + input + " -an -sn -dn -map 0:V:0 -vf \"fps=" + (1000.0 / gap).ToString("0.######", Inv) + "," + chain + "\" -frames:v " + count.ToString(Inv) + " -f rawvideo -pix_fmt bgra pipe:1";
        Ffmpeg.Read(ffmpeg, arguments, stop, from => {
            int bytes = Width * Height * 4;
            for (long slot = a; slot <= b; slot += stride) {
                var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                bool whole;
                unsafe { whole = Whole(from, new Span<byte>((void*)bitmap.GetPixels(), bytes)); }
                if (!whole) { bitmap.Dispose(); break; }
                lock (gate) {
                    if (gone) { bitmap.Dispose(); return; }
                    if (scenes.TryGetValue(slot, out var old)) old.Drop();
                    scenes[slot] = new ScenePicture(bitmap);
                }
            }
        }, feed, quiet);
    }

    static bool Whole(Stream from, Span<byte> into) {
        int got = 0;
        while (got < into.Length) {
            int n = from.Read(into[got..]);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    // Keeps the memory small: the scenes farthest from the part go first.
    void Trim(long first, long last, long stride) {
        lock (gate) {
            if (scenes.Count <= mostScenes) return;
            double middle = (first + last) / 2.0;
            var slots = scenes.Keys.OrderByDescending(s => Math.Abs(s - middle)).ToList();
            bool Kept(long s) => s >= keepFirst && s <= keepLast;
            foreach (long s in slots) { if (scenes.Count <= mostScenes) break; if ((s < first || s > last) && !Kept(s)) Remove(s); }
            // Closer scenes left from a shorter part go next.
            foreach (long s in slots) { if (scenes.Count <= mostScenes) break; if (s % stride != 0 && !Kept(s)) Remove(s); }
        }
    }

    void Remove(long slot) { if (scenes.Remove(slot, out var old)) old.Drop(); }

    /// <summary>The scene nearest a moment, if it has been read (whoever asked drops it).</summary>
    public ScenePicture? Near(double ms) {
        long slot = (long)Math.Round(Math.Max(0, ms) / Step);
        lock (gate) return !gone && scenes.TryGetValue(slot, out var scene) ? scene.Take() : null;
    }

    /// <summary>The scenes of the part in time order, and the moment each shows (whoever asked drops them).</summary>
    public List<(ScenePicture Scene, double Ms)> Scenes(double from, double to) {
        long first = First(from), last = Math.Max(first, Last(to)), stride = Stride(first, last);
        var list = new List<(ScenePicture, double)>();
        lock (gate) {
            if (gone) return list;
            for (long slot = Align(first, stride); slot <= last; slot += stride)
                if (scenes.TryGetValue(slot, out var scene) && scene.Take() is { } held) list.Add((held, slot * (double)Step));
        }
        return list;
    }

    public int Count { get { lock (gate) return scenes.Count; } }

    public void Dispose() {
        lock (gate) {
            gone = true;
            foreach (var scene in scenes.Values) scene.Drop();
            scenes.Clear();
        }
    }
}
