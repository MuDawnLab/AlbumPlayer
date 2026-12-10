using System.Collections.Concurrent;
using AlbumPlayer.Core;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// A moving picture that mpv's own readers can't read as one: a moving WebP (they give its first picture only;
/// measured at step 3 with real files). Skia reads its pictures here, and mpv is handed them as plain pictures
/// one after the other through its own way of reading from the program (stream callbacks, an address that starts
/// with "ganjik://"). So it plays, pauses, seeks, steps and goes round like any video, with the same bar, keys
/// and adjustments.
///
/// The pictures of a moving WebP each show for their own time. mpv is given pictures at one even pace (a "tick":
/// the longest time that divides them all), and a picture that shows longer is simply handed over more than once.
/// </summary>
public sealed unsafe class MovingPicture : IDisposable {
    public const string Protocol = "ganjik";
    const long MostCanvasBytes = 96L << 20;   // one picture: up to about 6000 x 4000
    const int MostTicks = 30000;

    static readonly ConcurrentDictionary<string, MovingPicture> open = new(StringComparer.Ordinal);
    static long counter;

    readonly SKData data;
    readonly int[] pictureOf;   // which of the file's pictures each tick shows
    readonly SKCodecFrameInfo[] frames;
    // For a tile: the color laid under what is see-through (0xAARRGGBB; 0: none, it comes out black), and whether pictures are kept
    // on the way for going back (a tile only goes round).
    readonly uint under;
    readonly bool keeps = true;
    volatile bool gone;

    /// <summary>The size of the file's own pictures.</summary>
    public int Width { get; }
    public int Height { get; }
    /// <summary>The size they are handed over at (the file's own, or a tile's).</summary>
    public int OutWidth { get; }
    public int OutHeight { get; }
    /// <summary>How many pictures the file holds.</summary>
    public int Pictures => frames.Length;
    public int Ticks => pictureOf.Length;
    public double TicksPerSecond { get; }
    public long TickBytes => (long)OutWidth * OutHeight * 4;
    public long Length => TickBytes * Ticks;
    /// <summary>What mpv is told to open.</summary>
    public string Address { get; }

    /// <summary>The same with the last picture once more at its end, for the large view: beside a short silence the player never shows
    /// the last one (see <see cref="HeldGif"/>).</summary>
    public string AddressHeld => Address + "+";
    /// <summary>How long it plays, and when the last tick of it comes.</summary>
    public double DurationMs => Ticks * 1000 / TicksPerSecond;
    public double LastMs => (Ticks - 1) * 1000 / TicksPerSecond;

    /// <summary>The options that go with the address: plain pictures of this size at this pace.</summary>
    public string LoadOptions => string.Create(CultureInfo.InvariantCulture,
        $"demuxer=rawvideo,demuxer-rawvideo-w={OutWidth},demuxer-rawvideo-h={OutHeight},demuxer-rawvideo-fps={TicksPerSecond:0.######},demuxer-rawvideo-mp-format=bgr0,demuxer-max-bytes=48MiB,demuxer-max-back-bytes=16MiB");

    MovingPicture(SKData data, int width, int height, SKCodecFrameInfo[] frames, int[] pictureOf, double ticksPerSecond, int outWidth = 0, int outHeight = 0, uint under = 0, bool keeps = true) {
        this.data = data;
        Width = width;
        Height = height;
        OutWidth = outWidth > 0 ? outWidth : width;
        OutHeight = outHeight > 0 ? outHeight : height;
        this.under = under;
        this.keeps = keeps;
        this.frames = frames;
        this.pictureOf = pictureOf;
        TicksPerSecond = ticksPerSecond;
        Address = Protocol + "://" + Interlocked.Increment(ref counter).ToString(CultureInfo.InvariantCulture);
        open[Address] = this;
    }

    /// <summary>True for the first bytes of a WebP file that says it moves (20 bytes are enough).</summary>
    public static bool LooksMoving(ReadOnlySpan<byte> head) =>
        head.Length >= 21 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8) && head.Slice(12, 4).SequenceEqual("VP8X"u8) && (head[20] & 0x02) != 0;

    /// <summary>The time each picture shows, in milliseconds. Like browsers, a time of 10 ms or less means 100 ms.</summary>
    public static int ShownFor(int written) => written <= 10 ? 100 : written;

    /// <summary>
    /// The even pace for these times: the tick (ms) and how many ticks each picture takes. Times are counted in
    /// hundredths of a second when they have no bigger common step, and the tick is made longer when the whole
    /// would be more ticks than <paramref name="mostTicks"/>. Times that are one time rounded to whole milliseconds
    /// (30 pictures a second are written as 33, 33, 34, …) are that time again: they played a tenth too fast as 30 each.
    /// </summary>
    public static (double TickMs, int[] Each) Pace(IReadOnlyList<int> shownFor, int mostTicks = MostTicks) {
        if (shownFor.Count == 0) return (100, []);
        static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }
        int tick = 0;
        foreach (int ms in shownFor) tick = Gcd(tick, Math.Max(1, ms));
        if (tick < 10) {
            if (OneTime(shownFor, mostTicks) is { } even) return even;
            tick = 0;
            foreach (int ms in shownFor) tick = Gcd(tick, Math.Max(10, (int)Math.Round(ms / 10.0) * 10));
        }
        while (true) {
            int[] each = new int[shownFor.Count];
            long total = 0;
            for (int i = 0; i < each.Length; i++) { each[i] = Math.Max(1, (int)Math.Round(shownFor[i] / (double)tick)); total += each[i]; }
            if (total <= mostTicks || each.All(n => n == 1)) return (tick, each);
            tick *= 2;
        }
    }

    // Every time is the same one (or so many of it, where a picture stays), only rounded to whole milliseconds.
    static (double TickMs, int[] Each)? OneTime(IReadOnlyList<int> shownFor, int mostTicks) {
        int least = shownFor.Min();
        if (least < 10) return null;
        double one = shownFor.Where(ms => ms <= least + 1).Average();
        int[] each = [.. shownFor.Select(ms => Math.Max(1, (int)Math.Round(ms / one)))];
        long total = each.Sum(n => (long)n);
        if (total > mostTicks) return null;
        one = shownFor.Sum(ms => (long)ms) / (double)total;
        for (int i = 0; i < each.Length; i++) if (Math.Abs(shownFor[i] - each[i] * one) > 1.5) return null;
        return (one, each);
    }

    /// <summary>Reads a moving WebP that is wholly in memory. Null when it does not move, or can't be read.</summary>
    public static MovingPicture? Open(byte[] file) {
        if (!LooksMoving(file)) return null;
        SKData? data = null;
        try {
            data = SKData.CreateCopy(file);
            using var codec = SKCodec.Create(data);
            if (codec == null || codec.FrameCount < 2) { data.Dispose(); return null; }
            int width = codec.Info.Width, height = codec.Info.Height;
            if (width < 1 || height < 1 || (long)width * height * 4 > MostCanvasBytes) { data.Dispose(); return null; }
            var frames = codec.FrameInfo;
            var (tick, each) = Pace(frames.Select(f => ShownFor(f.Duration)).ToList());
            var pictureOf = new int[each.Sum()];
            for (int i = 0, at = 0; i < each.Length; i++) for (int k = 0; k < each[i]; k++) pictureOf[at++] = i;
            return new MovingPicture(data, width, height, frames, pictureOf, 1000.0 / tick);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            data?.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Reads a moving picture for a tile the mouse rests on: a GIF or a WebP, told by what is in it, not by its name. Its
    /// pictures are handed over at the tile's size (never bigger than its own), laid on <paramref name="under"/> where
    /// they are see-through (the color the tile's still picture lies on), and nothing is kept on the way for going back.
    /// Null when it holds one picture only, is too big, or can't be read.
    /// </summary>
    public static MovingPicture? ForTile(byte[] file, int width, int height, uint under) {
        SKData? data = null;
        try {
            data = SKData.CreateCopy(file);
            using var codec = SKCodec.Create(data);
            if (codec == null || codec.FrameCount < 2 || codec.EncodedFormat is not (SKEncodedImageFormat.Gif or SKEncodedImageFormat.Webp)) { data.Dispose(); return null; }
            int own = codec.Info.Width, ownHigh = codec.Info.Height;
            if (own < 1 || ownHigh < 1 || (long)own * ownHigh * 4 > MostCanvasBytes || width < 1 || height < 1) { data.Dispose(); return null; }
            // (No bigger than its own pictures: a small one is made bigger on the screen, as its still picture is.)
            double shrink = Math.Min(1, Math.Min(own / (double)width, ownHigh / (double)height));
            int outWidth = Math.Max(2, (int)Math.Round(width * shrink) / 2 * 2), outHeight = Math.Max(2, (int)Math.Round(height * shrink) / 2 * 2);
            var frames = codec.FrameInfo;
            var (tick, each) = Pace(frames.Select(f => ShownFor(f.Duration)).ToList());
            var pictureOf = new int[each.Sum()];
            for (int i = 0, at = 0; i < each.Length; i++) for (int k = 0; k < each[i]; k++) pictureOf[at++] = i;
            return new MovingPicture(data, own, ownHigh, frames, pictureOf, 1000.0 / tick, outWidth, outHeight, under | 0xFF000000, keeps: false);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            data?.Dispose();
            return null;
        }
    }

    /// <summary>One reading of the pictures from start to end, with its own place and its own decoder (the player
    /// on screen and the one that makes the seek bar's small pictures each have one).</summary>
    internal Reader? NewReader(bool held = false) {
        if (gone) return null;
        try { return new Reader(this, held); } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
    }

    /// <summary>mpv stops getting pictures from now on (what is still being read ends as if the file had).</summary>
    public void Dispose() {
        if (gone) return;
        gone = true;
        open.TryRemove(Address, out _);
        // (A reader still at work keeps the file's bytes alive on its own; they go when the last one is closed.)
        data.Dispose();
    }

    internal sealed class Reader : IMpvStream {
        readonly MovingPicture owner;
        readonly SKCodec codec;
        readonly SKBitmap canvas;
        // For a tile: the picture as it is handed over (its size, laid on its color), and which picture it is now.
        readonly SKBitmap? shown;
        int shownOf = -1;
        readonly Dictionary<int, byte[]> kept = new();
        readonly int keepEvery;
        readonly Lock gate = new();
        int have = -1;
        long position;
        bool closed;

        public Reader(MovingPicture owner, bool held = false) {
            this.owner = owner;
            Length = owner.Length + (held ? owner.TickBytes : 0);
            codec = SKCodec.Create(owner.data) ?? throw new InvalidOperationException("the moving picture can't be read");
            // Transparent parts come out black (the colors are already multiplied by how solid they are).
            canvas = new SKBitmap(new SKImageInfo(owner.Width, owner.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            // Going back a little must not mean reading everything from the start again: a picture is kept every so
            // often on the way, as many as fit in about 96 MB.
            keepEvery = owner.keeps ? Math.Max(8, (int)Math.Ceiling(owner.Pictures * (double)owner.TickBytes / (96L << 20))) : int.MaxValue;
            if (owner.OutWidth != owner.Width || owner.OutHeight != owner.Height || owner.under != 0)
                shown = new SKBitmap(new SKImageInfo(owner.OutWidth, owner.OutHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        }

        public long Read(byte* into, ulong count) {
            lock (gate) {
                if (closed || owner.gone || position >= Length || count == 0) return 0;
                long tick = position / owner.TickBytes, inTick = position % owner.TickBytes;
                int picture = owner.pictureOf[Math.Min(tick, owner.Ticks - 1)];
                if (!Show(picture)) return -1;
                byte* from = (byte*)canvas.GetPixels();
                if (shown != null) {
                    if (shownOf != picture) { Lay(); shownOf = picture; }
                    from = (byte*)shown.GetPixels();
                }
                long n = Math.Min((long)Math.Min(count, int.MaxValue), owner.TickBytes - inTick);
                Buffer.MemoryCopy(from + inTick, into, n, n);
                position += n;
                return n;
            }
        }

        public long Length { get; }

        /// <summary>The same reading into memory of our own (for the tests).</summary>
        internal int Read(Span<byte> into) {
            fixed (byte* to = into) return (int)Read(to, (ulong)into.Length);
        }

        public long Seek(long offset) {
            lock (gate) {
                if (closed || offset < 0 || offset > Length) return -1;
                position = offset;
                return offset;
            }
        }

        // The picture on the canvas, at the size it is handed over at and laid on its color.
        void Lay() {
            using var surface = new SKCanvas(shown!);
            surface.Clear(new SKColor(owner.under != 0 ? owner.under : 0xFF000000));
            using var image = SKImage.FromPixels(canvas.PeekPixels());
            surface.DrawImage(image, new SKRect(0, 0, owner.OutWidth, owner.OutHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), null);
        }

        // Puts this picture on the canvas. A picture is usually only what changed since the one before, so the ones
        // before it are needed: the canvas as it is when it holds one of them, else the nearest one kept on the
        // way, else from the last picture that stands by itself.
        bool Show(int picture) {
            if (picture == have) return true;
            int needs = owner.frames[picture].RequiredFrame;
            int from;
            if (have >= 0 && have < picture && have >= needs) from = have + 1;
            else {
                int best = -1;
                foreach (int k in kept.Keys) if (k < picture && k >= needs && k > best) best = k;
                if (best >= 0) {
                    Marshal.Copy(kept[best], 0, canvas.GetPixels(), kept[best].Length);
                    have = best;
                    from = best + 1;
                } else {
                    from = picture;
                    while (from > 0 && owner.frames[from].RequiredFrame >= 0) from--;
                    have = -1;
                }
            }
            for (int i = from; i <= picture; i++) {
                var result = codec.GetPixels(canvas.Info, canvas.GetPixels(), new SKCodecOptions(i, have >= 0 ? i - 1 : -1));
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) { have = -1; return false; }
                have = i;
                if (owner.keeps && i % keepEvery == 0 && !kept.ContainsKey(i)) {
                    byte[] copy = GC.AllocateUninitializedArray<byte>(checked((int)((long)owner.Width * owner.Height * 4)));
                    Marshal.Copy(canvas.GetPixels(), copy, 0, copy.Length);
                    kept[i] = copy;
                }
            }
            return true;
        }

        public void Dispose() {
            lock (gate) {
                if (closed) return;
                closed = true;
                kept.Clear();
                shown?.Dispose();
                canvas.Dispose();
                codec.Dispose();
            }
        }
    }

    // ----- what mpv calls (on its own threads; nothing may be thrown back into it) -----

    [StructLayout(LayoutKind.Sequential)]
    internal struct StreamInfo {
        public void* Cookie;
        public delegate* unmanaged[Cdecl]<void*, byte*, ulong, long> Read;
        public delegate* unmanaged[Cdecl]<void*, long, long> Seek;
        public delegate* unmanaged[Cdecl]<void*, long> Size;
        public delegate* unmanaged[Cdecl]<void*, void> Close;
        public delegate* unmanaged[Cdecl]<void*, void> Cancel;
    }

    const int LoadingFailed = -13;   // MPV_ERROR_LOADING_FAILED

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int OpenStream(void* user, byte* address, StreamInfo* info) {
        try {
            string asked = Marshal.PtrToStringUTF8((nint)address) ?? "";
            bool held = asked.EndsWith('+');
            IMpvStream? reader = HeldGif.Reading(asked) ?? HeldBytes.Reading(asked) ?? (open.TryGetValue(held ? asked[..^1] : asked, out var picture) ? picture.NewReader(held) : null);
            if (reader == null) return LoadingFailed;
            info->Cookie = (void*)GCHandle.ToIntPtr(GCHandle.Alloc(reader));
            info->Read = &ReadStream;
            info->Seek = &SeekStream;
            info->Size = &SizeStream;
            info->Close = &CloseStream;
            info->Cancel = null;
            return 0;
        } catch (Exception) { return LoadingFailed; }
    }

    static IMpvStream? Of(void* cookie) {
        try { return GCHandle.FromIntPtr((nint)cookie).Target as IMpvStream; } catch (Exception) { return null; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static long ReadStream(void* cookie, byte* into, ulong count) {
        try { return Of(cookie)?.Read(into, count) ?? -1; } catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static long SeekStream(void* cookie, long offset) {
        try { return Of(cookie)?.Seek(offset) ?? -1; } catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static long SizeStream(void* cookie) {
        try { return Of(cookie) is { } reader ? reader.Length : -1; } catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void CloseStream(void* cookie) {
        try {
            var handle = GCHandle.FromIntPtr((nint)cookie);
            (handle.Target as IMpvStream)?.Dispose();
            handle.Free();
        } catch (Exception) { }
    }
}
