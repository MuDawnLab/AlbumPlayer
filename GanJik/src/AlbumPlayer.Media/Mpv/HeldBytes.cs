using System.Collections.Concurrent;
using System.Globalization;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// A file read whole into memory, handed to mpv from there (an address that starts with "ganjik://mem-"). It plays
/// round and round without its drive being read again, and the file itself is never held open: it can be renamed,
/// moved or deleted, and its drive taken out, while it plays. The memory goes when it is disposed and mpv has let go
/// of it.
/// </summary>
public sealed class HeldBytes : IDisposable {
    static readonly ConcurrentDictionary<string, HeldBytes> open = new(StringComparer.Ordinal);
    static long counter;

    readonly byte[] bytes;
    volatile bool gone;

    /// <summary>What mpv is told to open (with the file's own ending, for the readers that look at it).</summary>
    public string Address { get; }

    public HeldBytes(byte[] bytes, string extension) {
        this.bytes = bytes;
        string ending = extension.Length is > 1 and <= 6 && extension.Skip(1).All(char.IsAsciiLetterOrDigit) ? extension.ToLowerInvariant() : "";
        Address = MovingPicture.Protocol + "://mem-" + Interlocked.Increment(ref counter).ToString(CultureInfo.InvariantCulture) + ending;
        open[Address] = this;
    }

    public void Dispose() {
        gone = true;
        open.TryRemove(Address, out _);
    }

    internal static IMpvStream? Reading(string address) => open.TryGetValue(address, out var held) && !held.gone ? new Reader(held) : null;

    sealed unsafe class Reader(HeldBytes owner) : IMpvStream {
        readonly Lock gate = new();
        long position;
        bool closed;

        public long Length => owner.bytes.Length;

        public long Read(byte* into, ulong count) {
            lock (gate) {
                if (closed || owner.gone || position >= Length || count == 0) return 0;
                int n = (int)Math.Min(Math.Min(count, 1 << 20), (ulong)(Length - position));
                owner.bytes.AsSpan((int)position, n).CopyTo(new Span<byte>(into, n));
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

        public void Dispose() { lock (gate) closed = true; }
    }
}
