using System.Buffers;

namespace AlbumPlayer.Media;

/// <summary>
/// Where the bytes of a few moments of a video lie in its file, so that they can be read ahead into Windows' memory of
/// the file and a jump to one of them does not wait for the drive (the scenes of the video's thumbnails).
///
/// An MP4 or MOV file says it exactly, in its index (the moov box): for each picture of the video when it is (stts), whether it can be
/// started from (stss), and where in the file it lies (stsc, stsz, stco or co64; ISO/IEC 14496-12). A jump to a moment starts from the
/// last picture before it that can be started from, so the span read is from that picture to a few seconds past the moment, with half
/// a mebibyte more on each side for the sound of those moments, which lies beside the pictures. In any other file (MKV, AVI, WebM...)
/// the place is guessed from the moment's share of the length, with two seconds more on each side.
/// </summary>
public static class ScenePlaces {
    /// <summary>A part of the file, in bytes: from <see cref="Start"/> up to (not with) <see cref="End"/>.</summary>
    public readonly record struct Part(long Start, long End) {
        public long Length => End - Start;
    }

    const long MostIndexBytes = 64L << 20;
    const int MostSamples = 8_000_000, MostBoxes = 4096;
    const long Margin = 512 << 10;
    const double GuessRoomSecs = 2;

    /// <summary>
    /// The parts to read for these moments (seconds): from where the player starts for a jump to <paramref name="before"/> seconds ahead
    /// of each, to <paramref name="after"/> seconds past it; each at most <paramref name="mostEach"/> bytes. Empty when nothing can be told.
    /// Reads the file (its index only, which the player has just read too): on its drive's own line, never on the screen's thread.
    /// </summary>
    public static List<Part> Of(string path, IReadOnlyList<double> secs, double durationSecs, double before, double after, long mostEach) {
        var parts = new List<Part>();
        try {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
            long size = file.Length;
            if (size <= 0 || secs.Count == 0) return parts;
            if (Index.Read(file) is { } index) {
                foreach (double t in secs) if (index.PartOf(t - before, t + after) is { } part) parts.Add(Clip(part, size, mostEach));
            } else if (durationSecs > 0) {
                double perSecond = size / durationSecs;
                foreach (double t in secs)
                    parts.Add(Clip(new Part((long)((t - before - GuessRoomSecs) * perSecond), (long)((t + after + GuessRoomSecs) * perSecond)), size, mostEach));
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { parts.Clear(); }
        parts.RemoveAll(p => p.Length <= 0);
        return parts;
    }

    /// <summary>The places of one file, its index read once and asked many times (the seek bar's reading ahead).</summary>
    public sealed class Map {
        readonly Index? index;
        readonly long size;
        readonly double perSecond;

        internal Map(Index? index, long size, double durationSecs) {
            this.index = index;
            this.size = size;
            perSecond = durationSecs > 0 ? size / durationSecs : 0;
        }

        /// <summary>What to read for a jump to this moment (seconds): from where the player starts for it to <paramref name="after"/>
        /// seconds past it, at most <paramref name="most"/> bytes. Null when nothing can be told.</summary>
        public Part? For(double secs, double after, long most) {
            Part part;
            if (index != null) { if (index.PartOf(secs, secs + after) is not { } found) return null; part = found; }
            else if (perSecond > 0) part = new Part((long)((secs - GuessRoomSecs) * perSecond), (long)((secs + after + GuessRoomSecs) * perSecond));
            else return null;
            var clipped = Clip(part, size, most);
            return clipped.Length > 0 ? clipped : null;
        }
    }

    /// <summary>The places of this file (its index, or its size and length for a guess); null when it can't be read. On the drive's own
    /// line, never on the screen's thread.</summary>
    public static Map? MapOf(string path, double durationSecs) {
        try {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
            long size = file.Length;
            return size <= 0 ? null : new Map(Index.Read(file), size, durationSecs);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Reads this part of the file into Windows' memory of it (nothing of it is kept here). The file is opened only for this,
    /// and so that it can be renamed, moved or deleted meanwhile.</summary>
    public static void ReadInto(string path, long start, int length) {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Min(length, 1 << 20));
        try {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
            file.Position = start;
            for (int left = length; left > 0;) {
                int got = file.Read(buffer, 0, Math.Min(left, buffer.Length));
                if (got <= 0) break;
                left -= got;
            }
        } finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static Part Clip(Part part, long size, long most) {
        long start = Math.Clamp(part.Start - Margin, 0, size), end = Math.Clamp(part.End + Margin, 0, size);
        return new Part(start, Math.Min(end, start + most));
    }

    static uint U32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    static ulong U64(byte[] b, int at) => (ulong)U32(b, at) << 32 | U32(b, at + 4);
    static uint Type(string name) => (uint)(name[0] << 24 | name[1] << 16 | name[2] << 8 | name[3]);

    static readonly uint Moov = Type("moov"), Trak = Type("trak"), Mdia = Type("mdia"), Mdhd = Type("mdhd"), Hdlr = Type("hdlr"),
        Minf = Type("minf"), Stbl = Type("stbl"), Stts = Type("stts"), Stss = Type("stss"), Stsc = Type("stsc"), Stsz = Type("stsz"),
        Stco = Type("stco"), Co64 = Type("co64"), Vide = Type("vide");

    // The boxes inside a box (or inside the index): their kind, and where what they hold begins and ends.
    static List<(uint Kind, int Start, int End)> Children(byte[] b, int from, int to) {
        var list = new List<(uint, int, int)>();
        int at = from;
        while (at + 8 <= to && list.Count < MostBoxes) {
            long size = U32(b, at);
            uint kind = U32(b, at + 4);
            int head = 8;
            if (size == 1) {
                if (at + 16 > to) break;
                size = (long)U64(b, at + 8);
                head = 16;
            } else if (size == 0) size = to - at;
            if (size < head || size > to - at) break;
            list.Add((kind, at + head, at + (int)size));
            at += (int)size;
        }
        return list;
    }

    static (uint Kind, int Start, int End)? Child(byte[] b, (uint Kind, int Start, int End) box, uint kind) {
        foreach (var child in Children(b, box.Start, box.End)) if (child.Kind == kind) return child;
        return null;
    }

    // The index of an MP4 or MOV file's video: when each picture is, which can be started from, and where each one lies.
    internal sealed class Index {
        long scale;
        (long Count, long Delta)[] times = [];
        int[]? keys;
        long[] offsets = [];
        int[] sizes = [];

        /// <summary>Null when the file is not an MP4 or MOV, or its index can't be read.</summary>
        public static Index? Read(FileStream file) {
            try {
                if (IndexBytes(file) is not { } moov) return null;
                Index? best = null;
                foreach (var trak in Children(moov, 0, moov.Length)) {
                    if (trak.Kind != Trak || Child(moov, trak, Mdia) is not { } mdia) continue;
                    if (Child(moov, mdia, Hdlr) is not { } hdlr || hdlr.End - hdlr.Start < 12 || U32(moov, hdlr.Start + 8) != Vide) continue;
                    if (Child(moov, mdia, Minf) is not { } minf || Child(moov, minf, Stbl) is not { } stbl || Child(moov, mdia, Mdhd) is not { } mdhd) continue;
                    // (When more than one video is in the file, the one with the most pictures: a cover picture is one.)
                    if (Of(moov, mdhd, stbl) is { } index && (best == null || index.sizes.Length > best.sizes.Length)) best = index;
                }
                return best;
            } catch (Exception problem) when (problem is IndexOutOfRangeException or OverflowException or ArgumentException) { return null; }
        }

        // The index box, read whole: the boxes at the top of the file are stepped over until it comes (it is at the start or at the end).
        static byte[]? IndexBytes(FileStream file) {
            long at = 0, size = file.Length;
            var head = new byte[16];
            for (int n = 0; n < MostBoxes && at + 8 <= size; n++) {
                file.Position = at;
                if (file.ReadAtLeast(head.AsSpan(0, 8), 8, false) < 8) return null;
                long boxSize = U32(head, 0);
                uint kind = U32(head, 4);
                // (Not an MP4 or MOV: the kinds of its boxes are four letters.)
                for (int i = 4; i < 8; i++) if (head[i] is < 0x20 or > 0x7E) return null;
                int headLength = 8;
                if (boxSize == 1) {
                    if (file.ReadAtLeast(head.AsSpan(8, 8), 8, false) < 8) return null;
                    boxSize = (long)U64(head, 8);
                    headLength = 16;
                } else if (boxSize == 0) boxSize = size - at;
                if (boxSize < headLength || boxSize > size - at) return null;
                if (kind == Moov) {
                    long length = boxSize - headLength;
                    if (length > MostIndexBytes) return null;
                    var bytes = new byte[length];
                    file.Position = at + headLength;
                    return file.ReadAtLeast(bytes, bytes.Length, false) == bytes.Length ? bytes : null;
                }
                at += boxSize;
            }
            return null;
        }

        static Index? Of(byte[] b, (uint Kind, int Start, int End) mdhd, (uint Kind, int Start, int End) stbl) {
            var index = new Index();
            // mdhd: version 1 has times of eight bytes.
            index.scale = b[mdhd.Start] == 1 ? U32(b, mdhd.Start + 20) : U32(b, mdhd.Start + 12);
            if (index.scale == 0) return null;
            (uint, int Start, int End)? stts = null, stss = null, stsc = null, stsz = null, stco = null;
            bool wide = false;
            foreach (var box in Children(b, stbl.Start, stbl.End)) {
                if (box.Kind == Stts) stts = box;
                else if (box.Kind == Stss) stss = box;
                else if (box.Kind == Stsc) stsc = box;
                else if (box.Kind == Stsz) stsz = box;
                else if (box.Kind == Stco) stco = box;
                else if (box.Kind == Co64) { stco = box; wide = true; }
            }
            if (stts is not { } tt || stsc is not { } sc || stsz is not { } sz || stco is not { } co) return null;

            int Count(int start, int end, int each, int skip = 8) {
                long count = U32(b, start + skip - 4);
                if (count < 0 || count > MostSamples || skip + count * each > end - start) throw new ArgumentException("index");
                return (int)count;
            }

            int timeCount = Count(tt.Start, tt.End, 8);
            index.times = new (long, long)[timeCount];
            for (int i = 0; i < timeCount; i++) index.times[i] = (U32(b, tt.Start + 8 + i * 8), U32(b, tt.Start + 12 + i * 8));

            if (stss is { } ss) {
                int keyCount = Count(ss.Start, ss.End, 4);
                index.keys = new int[keyCount];
                for (int i = 0; i < keyCount; i++) index.keys[i] = (int)Math.Min(int.MaxValue, Math.Max(0L, U32(b, ss.Start + 8 + i * 4) - 1L));
            }

            uint fixedSize = U32(b, sz.Start + 4);
            int samples = (int)Math.Min(U32(b, sz.Start + 8), (uint)int.MaxValue);
            if (samples <= 0 || samples > MostSamples) return null;
            if (fixedSize == 0 && 12 + (long)samples * 4 > sz.End - sz.Start) return null;

            int chunks = Count(co.Start, co.End, wide ? 8 : 4);
            int runs = Count(sc.Start, sc.End, 12);
            var offsets = new long[samples];
            var sizes = new int[samples];
            int s = 0;
            for (int r = 0; r < runs && s < samples; r++) {
                long first = U32(b, sc.Start + 8 + r * 12), per = U32(b, sc.Start + 12 + r * 12);
                long next = r + 1 < runs ? U32(b, sc.Start + 8 + (r + 1) * 12) : chunks + 1L;
                for (long c = Math.Max(1, first); c < next && c <= chunks && s < samples; c++) {
                    long offset = wide ? (long)U64(b, co.Start + 8 + (int)(c - 1) * 8) : U32(b, co.Start + 8 + (int)(c - 1) * 4);
                    for (long k = 0; k < per && s < samples; k++, s++) {
                        int size = (int)Math.Min(int.MaxValue, fixedSize != 0 ? fixedSize : U32(b, sz.Start + 12 + s * 4));
                        offsets[s] = offset;
                        sizes[s] = size;
                        offset += size;
                    }
                }
            }
            if (s == 0) return null;
            index.offsets = s == samples ? offsets : offsets[..s];
            index.sizes = s == samples ? sizes : sizes[..s];
            return index;
        }

        // The picture that shows at this moment.
        int SampleAt(double secs) {
            long t = (long)(Math.Max(0, secs) * scale), passed = 0, sample = 0;
            foreach (var (count, delta) in times) {
                if (delta > 0 && t < passed + count * delta) return (int)Math.Min(sizes.Length - 1, sample + (t - passed) / delta);
                passed += count * delta;
                sample += count;
            }
            return sizes.Length - 1;
        }

        // The last picture at or before this one that the player can start from.
        int KeyAtOrBefore(int sample) {
            if (keys is not { Length: > 0 } list) return sample;
            int low = 0, high = list.Length - 1, found = 0;
            while (low <= high) {
                int mid = (low + high) / 2;
                if (list[mid] <= sample) { found = list[mid]; low = mid + 1; } else high = mid - 1;
            }
            return Math.Min(found, sample);
        }

        public Part? PartOf(double from, double to) {
            int last = SampleAt(to), start = KeyAtOrBefore(SampleAt(from));
            long low = long.MaxValue, high = 0;
            for (int i = start; i <= last; i++) {
                low = Math.Min(low, offsets[i]);
                high = Math.Max(high, offsets[i] + sizes[i]);
            }
            return high > low ? new Part(low, high) : null;
        }
    }
}
