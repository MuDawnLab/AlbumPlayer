using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;

namespace AlbumPlayer.Media.Mpv;

/// <summary>What mpv reads from the program itself, through its stream callbacks (an address that starts with "ganjik://").</summary>
internal unsafe interface IMpvStream : IDisposable {
    long Read(byte* into, ulong count);
    long Seek(long offset);
    long Length { get; }
}

/// <summary>
/// A moving GIF with one picture more at its end, for the large view. Beside a file without sound the player is given
/// a short silence (<see cref="Core.SilentSound"/>), and when the sound ends before the pictures do, the player never
/// shows the last picture: it goes round the moment that one is due. Measured with four pictures of 200, 200, 280 and
/// 480 ms: round after 680 ms; with one more picture at the end, or without the silence, after 1160 ms, as the old app
/// did. So the file is handed over as it is, with one dot that can't be seen put behind its last picture: that is the
/// picture that is never shown. The file on the disk is only read.
/// </summary>
public sealed class HeldGif : IDisposable {
    const long MostBytes = 512L << 20;

    static readonly ConcurrentDictionary<string, HeldGif> open = new(StringComparer.Ordinal);
    static long counter;

    // A picture of 20 ms: one dot of the first color of a table of its own, which is the see-through one; what is there stays.
    static readonly byte[] Dot = [0x21, 0xF9, 4, 5, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 0, 2, 2, 0x44, 1, 0, 0x3B];

    readonly string path;
    readonly long end, keepsAt;
    readonly byte keeps;
    volatile bool gone;

    /// <summary>What mpv is told to open.</summary>
    public string Address { get; }
    /// <summary>How long the file itself plays, and when its last picture comes.</summary>
    public double DurationMs { get; }
    public double LastMs { get; }
    public int Pictures { get; }

    HeldGif(string path, long end, long keepsAt, byte keeps, double durationMs, double lastMs, int pictures) {
        this.path = path;
        this.end = end;
        this.keepsAt = keepsAt;
        this.keeps = keeps;
        DurationMs = durationMs;
        LastMs = lastMs;
        Pictures = pictures;
        Address = MovingPicture.Protocol + "://gif-" + Interlocked.Increment(ref counter).ToString(CultureInfo.InvariantCulture);
        open[Address] = this;
    }

    /// <summary>Looks through a GIF (on its drive's worker). Null: it holds one picture only, or it is not whole; mpv opens it by itself then.</summary>
    public static HeldGif? Open(string path) {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 18, FileOptions.SequentialScan);
        if (file.Length > MostBytes) return null;
        Span<byte> head = stackalloc byte[13];
        if (file.ReadAtLeast(head, 13, false) < 13 || !(head[..6].SequenceEqual("GIF89a"u8) || head[..6].SequenceEqual("GIF87a"u8))) return null;
        bool Pass(long count) {
            if (file.Position + count > file.Length) return false;
            file.Seek(count, SeekOrigin.Current);
            return true;
        }
        bool PassBlocks() {
            while (true) {
                int size = file.ReadByte();
                if (size <= 0) return size == 0;
                if (!Pass(size)) return false;
            }
        }
        static int Table(int packed) => (packed & 0x80) != 0 ? 3 * (2 << (packed & 7)) : 0;
        if (!Pass(Table(head[10]))) return null;
        int pictures = 0, shown = 10, packed = 0;
        long hundredths = 0, last = 0, control = -1, lastControl = -1;
        int lastPacked = 0;
        Span<byte> part = stackalloc byte[9];
        while (true) {
            long here = file.Position;
            int what = file.ReadByte();
            if (what is 0x3B or < 0) {
                if (pictures < 2) return null;
                // What is taken away again after the last picture would be taken away before the dot comes: it stays.
                return new HeldGif(path, here, lastControl, (byte)(lastPacked & ~0x1C | 0x04), hundredths * 10.0, last * 10.0, pictures);
            }
            if (what == 0x21) {
                int label = file.ReadByte();
                if (label == 0xF9) {
                    if (file.ReadByte() != 4) return null;
                    control = file.Position;
                    if (file.ReadAtLeast(part[..4], 4, false) < 4) return null;
                    packed = part[0];
                    // (The times as mpv's reader takes them: under two hundredths of a second it is a tenth.)
                    shown = BinaryPrimitives.ReadUInt16LittleEndian(part[1..]) is >= 2 and var written ? written : 10;
                }
                if (label < 0 || !PassBlocks()) return null;
            } else if (what == 0x2C) {
                if (file.ReadAtLeast(part, 9, false) < 9 || !Pass(Table(part[8])) || file.ReadByte() < 0 || !PassBlocks()) return null;
                pictures++;
                last = hundredths;
                hundredths += shown;
                (lastControl, lastPacked) = (control, packed);
                (control, packed, shown) = (-1, 0, 10);
            } else return null;
        }
    }

    public void Dispose() {
        gone = true;
        open.TryRemove(Address, out _);
    }

    internal static IMpvStream? Reading(string address) => open.TryGetValue(address, out var gif) && !gif.gone ? new Reader(gif) : null;

    sealed unsafe class Reader(HeldGif owner) : IMpvStream {
        readonly FileStream file = new(owner.path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        readonly Lock gate = new();
        long position;
        bool closed;

        public long Length => owner.end + Dot.Length;

        public long Read(byte* into, ulong count) {
            lock (gate) {
                if (closed || owner.gone || position >= Length || count == 0) return 0;
                long left = position < owner.end ? owner.end - position : Length - position;
                int n = (int)Math.Min(Math.Min(count, 1 << 20), (ulong)left);
                var room = new Span<byte>(into, n);
                if (position < owner.end) {
                    file.Position = position;
                    n = file.Read(room);
                    if (n <= 0) return n;
                    if (owner.keepsAt >= position && owner.keepsAt < position + n) room[(int)(owner.keepsAt - position)] = owner.keeps;
                } else Dot.AsSpan((int)(position - owner.end), n).CopyTo(room);
                position += n;
                return n;
            }
        }

        public long Seek(long offset) {
            lock (gate) {
                if (closed || offset < 0 || offset > Length) return -1;
                return position = offset;
            }
        }

        public void Dispose() {
            lock (gate) {
                if (closed) return;
                closed = true;
                file.Dispose();
            }
        }
    }
}
