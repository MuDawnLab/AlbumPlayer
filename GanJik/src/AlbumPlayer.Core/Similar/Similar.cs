namespace AlbumPlayer.Core;

/// <summary>
/// One file looked at by "find similar photos". What the disk listed is fixed; what the search works out (the
/// picture's size, its fingerprint, the whole file's SHA-256) arrives later from a worker and is read under
/// <see cref="SimilarFiles.Gate"/>.
/// </summary>
public sealed class SimilarFile {
    public required string Path { get; init; }
    public required string Folder { get; init; }
    public required string Name { get; init; }
    public long Size { get; init; }
    /// <summary>File times exactly as Windows gives them (FILETIME): checked again right before anything is done to the file.</summary>
    public long ModifiedFt { get; init; }
    public long CreatedFt { get; init; }
    public ulong FileId { get; init; }
    public MediaKind Kind { get; init; }
    public bool CaseExact { get; init; }

    /// <summary>The picture's upright size; 0 when unknown (videos, files that could not be read).</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>The picture's fingerprint (pHash, 64 bits).</summary>
    public ulong Hash { get; set; }
    public bool HasHash { get; set; }
    /// <summary>Nearly one colour: its fingerprint says little, so it only joins exact copies.</summary>
    public bool Flat { get; set; }
    public double? BrightnessSpread { get; set; }
    /// <summary>A moving picture (animated GIF or WebP): only exact copies are found.</summary>
    public bool Moving { get; set; }
    public bool Failed { get; set; }
    /// <summary>The whole file's SHA-256 (hex), worked out only when another file has the same size.</summary>
    public string? Sha { get; set; }
    /// <summary>The original has a cover (from the records when the groups were made).</summary>
    public bool HasCover { get; set; }
    /// <summary>Its record in library.sqlite; 0 while it has none.</summary>
    public long ItemId { get; set; }
    /// <summary>When the photo was taken (EXIF, as FILETIME of local time); 0 when unknown or not read yet.</summary>
    public long TakenFt { get; set; }
    public bool DatesRead { get; set; }

    public bool IsPicture => Kind is MediaKind.Photo or MediaKind.Animation;
    public long Pixels => (long)Width * Height;
    public DateTime Modified => ModifiedFt > 0 ? DateTime.FromFileTimeUtc(ModifiedFt).ToLocalTime() : DateTime.MinValue;
    public DateTime Created => CreatedFt > 0 ? DateTime.FromFileTimeUtc(CreatedFt).ToLocalTime() : DateTime.MinValue;
    public DateTime Taken => TakenFt > 0 ? DateTime.FromFileTimeUtc(TakenFt) : DateTime.MinValue;

    /// <summary>A file seen in a folder's list.</summary>
    public static SimilarFile Of(string folder, FileEntry file, bool caseExact) => new() {
        Path = PathText.Join(folder, file.Name), Folder = folder, Name = file.Name, Size = file.Size, ModifiedFt = file.ModifiedFt,
        CreatedFt = file.CreatedFt, FileId = file.FileId, Kind = file.Kind, CaseExact = caseExact,
    };

    /// <summary>The same file as it was listed (path, size and time): what the cache and the next search match on.</summary>
    public bool SameAs(SimilarFile other) => Size == other.Size && ModifiedFt == other.ModifiedFt &&
        string.Equals(Path, other.Path, CaseExact || other.CaseExact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>A copy as it is now (handed to the screen while the search goes on changing the original).</summary>
    public SimilarFile Copy() { lock (SimilarFiles.Gate) return (SimilarFile)MemberwiseClone(); }
}

/// <summary>One group: exact copies, or nearly the same pictures. The first file is the one suggested to keep.</summary>
public sealed class SimilarGroup {
    public required IReadOnlyList<SimilarFile> Files { get; init; }
    public bool Exact { get; init; }
    /// <summary>Only a suggestion: the person chooses.</summary>
    public SimilarFile? Keep => Files.Count > 0 ? Files[0] : null;
    /// <summary>What keeping only the suggested one frees.</summary>
    public long Saving { get { long sum = 0; for (int i = 1; i < Files.Count; i++) sum += Files[i].Size; return sum; } }
}

/// <summary>What a tile of the similar-photo collection carries: its group, its file, the lines it shows and the
/// drive the file is on, named as the folder tree names it.</summary>
public sealed record SimilarMark(SimilarGroup Group, SimilarFile File, int Number, bool StartsGroup, bool IsKeep, string Info, int Covers, string Drive = "");

/// <summary>The rules of "similar photos" that are numbers and comparisons only.</summary>
public static class SimilarFiles {
    /// <summary>Held while a worker writes what it found into the files and while grouping copies it out.</summary>
    public static readonly Lock Gate = new();
    /// <summary>How many bits of the fingerprint may differ: strict, normal, loose.</summary>
    public static IReadOnlyList<int> Levels => [MathParams.Current.SimilarStrict, MathParams.Current.SimilarNormal, MathParams.Current.SimilarLoose];
    /// <summary>The fingerprint model written into the cache (a new way of reading makes the old ones useless).</summary>
    public const int Model = 1;
    public const int Side = 32;

    public static int Distance(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);

    /// <summary>A photo or video the search looks at (subtitles and other files are not).</summary>
    public static bool Looks(MediaKind kind) => kind is MediaKind.Photo or MediaKind.Video or MediaKind.Animation;

    // Made once before any reader asks (several threads of the helper read at once).
    static readonly double[,] cosines = MakeCosines();

    /// <summary>
    /// pHash: the picture as 32×32 brightness values, the low frequencies of its DCT, each above or below their
    /// middle value. <paramref name="flat"/>: nearly one colour, so the fingerprint says little.
    /// </summary>
    public static ulong Fingerprint(double[,] gray, out bool flat) => Fingerprint(gray, out flat, out _);

    public static ulong Fingerprint(double[,] gray, out bool flat, out double deviation) {
        double mean = 0, spread = 0;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) mean += gray[y, x];
        mean /= Side * Side;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) spread += (gray[y, x] - mean) * (gray[y, x] - mean);
        deviation = Math.Sqrt(spread / (Side * Side));
        flat = deviation < MathParams.Current.SimilarFlatStd;
        var c = cosines;
        var low = new double[64];
        Span<double> rows = stackalloc double[Side];
        for (int v = 0; v < 8; v++) {
            for (int y = 0; y < Side; y++) {
                double row = 0;
                for (int x = 0; x < Side; x++) row += gray[y, x] * c[v, x];
                rows[y] = row;
            }
            for (int u = 0; u < 8; u++) {
                double total = 0;
                for (int y = 0; y < Side; y++) total += rows[y] * c[u, y];
                low[u * 8 + v] = total;
            }
        }
        // The first value is the overall brightness: left out of the middle.
        var sorted = low.Skip(1).Order().ToArray();
        double middle = (sorted[31] + sorted[32]) / 2;
        ulong hash = 0;
        for (int i = 0; i < 64; i++) if (low[i] > middle) hash |= 1UL << i;
        return hash;
    }

    static double[,] MakeCosines() {
        var c = new double[8, Side];
        for (int u = 0; u < 8; u++) for (int x = 0; x < Side; x++) c[u, x] = Math.Cos((2 * x + 1) * u * Math.PI / (2 * Side));
        return c;
    }

    /// <summary>A BGRA picture (any size) as 32×32 brightness values; see-through parts laid on white.</summary>
    public static double[,] Gray(ReadOnlySpan<byte> bgra, int width, int height, int stride) {
        var sum = new double[Side, Side];
        var count = new double[Side, Side];
        for (int y = 0; y < height; y++) {
            int gy = Math.Min(Side - 1, y * Side / height);
            for (int x = 0; x < width; x++) {
                int gx = Math.Min(Side - 1, x * Side / width), i = y * stride + x * 4;
                double a = bgra[i + 3] / 255.0;
                double lum = 0.114 * bgra[i] + 0.587 * bgra[i + 1] + 0.299 * bgra[i + 2];
                sum[gy, gx] += lum * a + 255 * (1 - a);
                count[gy, gx] += 1;
            }
        }
        // A picture smaller than 32 pixels leaves cells empty: those take the nearest pixel.
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++) {
                if (count[y, x] > 0) { sum[y, x] /= count[y, x]; continue; }
                int sx = Math.Min(width - 1, x * width / Side), sy = Math.Min(height - 1, y * height / Side), i = sy * stride + sx * 4;
                double a = bgra[i + 3] / 255.0;
                sum[y, x] = (0.114 * bgra[i] + 0.587 * bgra[i + 1] + 0.299 * bgra[i + 2]) * a + 255 * (1 - a);
            }
        return sum;
    }

    /// <summary>Downloads, Desktop and temporary folders (or a folder inside one): where an extra copy usually is.</summary>
    static readonly string[] ThrowawayNames = ["downloads", "download", "다운로드", "desktop", "바탕 화면", "바탕화면", "temp", "tmp", "임시"];
    static string[]? throwawayRoots;

    public static bool Throwaway(string folder) {
        if (string.IsNullOrEmpty(folder)) return false;
        throwawayRoots ??= new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), System.IO.Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile ? System.IO.Path.Combine(profile, "Downloads") : "",
        }.Where(r => r.Length > 0).Select(r => r.TrimEnd('\\') + "\\").ToArray();
        string full = folder.TrimEnd('\\') + "\\";
        if (throwawayRoots.Any(r => full.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return true;
        return full.Split('\\').Any(part => ThrowawayNames.Contains(part.Trim().ToLowerInvariant()));
    }

    /// <summary>Width over height, the same whichever way the picture is turned.</summary>
    public static double Aspect(SimilarFile f) { double w = f.Width, h = f.Height; return Math.Max(w, h) / Math.Max(1, Math.Min(w, h)); }

    /// <summary>The same shape (within 2%), so a cover's frame (kept as fractions of the original) fits the other one.</summary>
    public static bool SameShape(SimilarFile a, SimilarFile b) {
        if (a.Width <= 0 || b.Width <= 0) return false;
        double x = Aspect(a), y = Aspect(b);
        return Math.Abs(x - y) / y <= 0.02;
    }
}

/// <summary>Puts files that are the same together.</summary>
public static class SimilarGroups {
    /// <summary>Byte-for-byte copies: same size and same SHA-256. Biggest saving first.</summary>
    public static List<SimilarGroup> Exact(IEnumerable<SimilarFile> files) {
        List<(string Key, SimilarFile File)> known;
        lock (SimilarFiles.Gate) known = files.Where(f => f.Sha != null).Select(f => (f.Size.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + f.Sha, f)).ToList();
        var groups = new List<SimilarGroup>();
        foreach (var same in known.GroupBy(k => k.Key, k => k.File, StringComparer.Ordinal)) {
            var list = same.ToList();
            if (list.Count < 2) continue;
            groups.Add(new SimilarGroup { Exact = true, Files = OrderCopies(list) });
        }
        return groups.OrderByDescending(g => g.Saving).ThenBy(g => g.Files[0].Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // The one suggested to keep of byte-for-byte copies: one with a cover, then one outside Downloads, Desktop and
    // temporary folders (a copy there is usually the extra one), then the most recently modified, then by path.
    static List<SimilarFile> OrderCopies(List<SimilarFile> files) =>
        files.OrderByDescending(f => f.HasCover).ThenBy(f => SimilarFiles.Throwaway(f.Folder)).ThenByDescending(f => f.ModifiedFt)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();

    static List<SimilarFile> Order(List<SimilarFile> files) =>
        files.OrderByDescending(f => f.HasCover).ThenByDescending(f => f.Pixels).ThenByDescending(f => f.Size)
            .ThenByDescending(f => f.ModifiedFt).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Nearly the same pictures: fingerprints at most <paramref name="most"/> bits apart. Each group has a lead
    /// picture (picked by a fixed rule, not by the order the files were read in) and every member is close to the
    /// lead itself, so a chain of small steps can't pull in a picture that looks different. Two pictures the person
    /// said are different (<paramref name="notSame"/>, pairs of records, smaller first) never meet in a group. A
    /// group made only of exact copies is left to the other list.
    /// </summary>
    public static List<SimilarGroup> Near(IReadOnlyList<SimilarFile> all, int most, IReadOnlySet<(long, long)> notSame, CancellationToken stop = default) {
        List<SimilarFile> files;
        ulong[] hashes;
        lock (SimilarFiles.Gate) {
            double threshold = MathParams.Current.SimilarFlatStd;
            files = Order(all.Where(f => f.HasHash && !f.Moving && (f.BrightnessSpread is { } sd ? sd >= threshold : !f.Flat)).ToList());
            hashes = files.Select(f => f.Hash).ToArray();
        }
        int count = files.Count;
        int bands = most + 1; // two fingerprints at most "most" bits apart share at least one of most+1 parts
        var starts = new int[bands + 1];
        for (int b = 0; b <= bands; b++) starts[b] = b * 64 / bands;
        long visits = 0, pairs = (long)count * (count - 1) / 2;
        var index = new Dictionary<ulong, List<int>>[bands];
        for (int b = 0; b < bands && visits < pairs; b++) {
            stop.ThrowIfCancellationRequested();
            index[b] = new Dictionary<ulong, List<int>>();
            for (int i = 0; i < count; i++) {
                ulong key = Part(hashes[i], starts[b], starts[b + 1]);
                if (!index[b].TryGetValue(key, out var list)) index[b][key] = list = new List<int>();
                visits += list.Count;
                list.Add(i);
            }
        }
        stop.ThrowIfCancellationRequested();
        var neighbours = new List<int>[count];
        for (int i = 0; i < count; i++) neighbours[i] = [];
        var seen = new int[count];
        // Broad or highly clustered queries can visit more buckets than there are pairs.
        bool direct = visits >= pairs;
        for (int i = 0; i < count; i++) {
            stop.ThrowIfCancellationRequested();
            void Compare(int other) {
                if (SimilarFiles.Distance(hashes[i], hashes[other]) > most) return;
                neighbours[i].Add(other);
                neighbours[other].Add(i);
            }
            if (direct) {
                for (int other = 0; other < i; other++) Compare(other);
            } else {
                for (int b = 0; b < bands; b++)
                    foreach (int other in index[b][Part(hashes[i], starts[b], starts[b + 1])]) {
                        if (other >= i) break;
                        if (seen[other] == i) continue;
                        seen[other] = i;
                        Compare(other);
                    }
                // Earlier neighbours must precede later ones even when found in different buckets.
                neighbours[i].Sort();
            }
        }
        // The picture close to the most others leads first: the middle of a group, not an edited copy at its edge.
        var leads = Enumerable.Range(0, count).OrderByDescending(i => neighbours[i].Count).ThenBy(i => i).ToList();
        var taken = new bool[count];
        var groups = new List<SimilarGroup>();
        foreach (int lead in leads) {
            stop.ThrowIfCancellationRequested();
            if (taken[lead] || neighbours[lead].Count == 0) continue;
            var members = new List<SimilarFile> { files[lead] };
            var chosen = new List<int> { lead };
            foreach (int other in neighbours[lead]) {
                if (taken[other]) continue;
                if (notSame.Count > 0 && members.Any(m => Apart(notSame, m, files[other]))) continue;
                members.Add(files[other]);
                chosen.Add(other);
            }
            if (members.Count < 2) continue;
            // Only copies of one file: that is for "exactly the same files". Only the lead is used up, so a copy of it
            // can still join another picture (one that was judged apart from the lead alone).
            if (members.All(m => m.Sha != null && m.Sha == members[0].Sha && m.Size == members[0].Size)) { taken[lead] = true; continue; }
            foreach (int i in chosen) taken[i] = true;
            groups.Add(new SimilarGroup { Files = Suggest(members) });
        }
        return groups.OrderByDescending(g => g.Files.Count).ThenByDescending(g => g.Saving).ThenBy(g => g.Files[0].Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool Apart(IReadOnlySet<(long, long)> notSame, SimilarFile a, SimilarFile b) =>
        a.ItemId != 0 && b.ItemId != 0 && notSame.Contains(a.ItemId < b.ItemId ? (a.ItemId, b.ItemId) : (b.ItemId, a.ItemId));

    // The one suggested to keep: the most pixels (the best original; a cover moves to it when the other goes), then one
    // with a cover, then the one closest to all the others (a copy with a watermark or another change sits at the
    // edge), then the most recently modified. It is listed first.
    static List<SimilarFile> Suggest(List<SimilarFile> members) {
        // For each bit, add the number of members with the opposite bit. For small
        // groups a single population count per pair takes fewer operations.
        int[]? ones = null;
        if (members.Count > 2 * 64) {
            ones = new int[64];
            foreach (var member in members)
                for (int bit = 0; bit < 64; bit++) ones[bit] += (int)(member.Hash >> bit & 1);
        }
        long DistanceSum(SimilarFile f) {
            long sum = 0;
            if (ones == null) {
                foreach (var other in members) sum += SimilarFiles.Distance(f.Hash, other.Hash);
            } else {
                for (int bit = 0; bit < 64; bit++)
                    sum += (f.Hash >> bit & 1) == 0 ? ones[bit] : members.Count - ones[bit];
            }
            return sum;
        }
        return members.OrderByDescending(f => f.Pixels).ThenByDescending(f => f.HasCover)
            .ThenBy(DistanceSum).ThenByDescending(f => f.ModifiedFt)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static ulong Part(ulong hash, int from, int to) {
        int bits = to - from;
        ulong mask = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
        return (hash >> from) & mask;
    }

    /// <summary>The groups whose files match a search (by name, or by tag; "#…" tags only; multi-word AND &amp; separator-insensitive)
    /// and the chosen formats: a group shows whole when any of its files matches.</summary>
    public static List<SimilarGroup> Filter(IReadOnlyList<SimilarGroup> groups, string search, IReadOnlySet<string>? formats, Func<SimilarFile, IReadOnlyList<string>> tagsOf) {
        string text = search.Trim();
        bool tagsOnly = text.StartsWith('#');
        string word = tagsOnly ? text[1..].Trim() : text;
        var terms = text.Length > 0 ? FolderSearch.Parse(word) : default;
        bool anyFormat = formats is not { Count: > 0 };
        if (text.Length == 0 && anyFormat) return groups.ToList();
        bool Matches(SimilarFile f) {
            if (!anyFormat && !formats!.Contains(FileKinds.FormatOf(f.Name))) return false;
            if (text.Length == 0) return true;
            return terms.MatchesFile(f.Name, tagsOf(f), tagsOnly);
        }
        return groups.Where(g => g.Files.Any(Matches)).ToList();
    }
}

/// <summary>What was worked out about a file, packed for cache.sqlite (files of added folders only).</summary>
public static class SimilarCache {
    const byte Format = 1, SpreadBit = 32;
    const byte HasHashBit = 1, FlatBit = 2, MovingBit = 4, FailedBit = 8, ShaBit = 16;

    /// <summary>Something was worked out that is worth keeping.</summary>
    public static bool Worth(SimilarFile f) { lock (SimilarFiles.Gate) return f.HasHash || f.Failed || f.Moving || f.Sha != null; }

    public static byte[] Pack(SimilarFile f) {
        lock (SimilarFiles.Gate) {
            byte[]? sha = f.Sha != null ? Convert.FromHexString(f.Sha) : null;
            var data = new byte[18 + (sha?.Length ?? 0) + (f.BrightnessSpread.HasValue ? sizeof(double) : 0)];
            data[0] = Format;
            data[1] = (byte)((f.HasHash ? HasHashBit : 0) | (f.Flat ? FlatBit : 0) | (f.Moving ? MovingBit : 0) | (f.Failed ? FailedBit : 0) | (sha != null ? ShaBit : 0));
            BitConverter.TryWriteBytes(data.AsSpan(2), f.Width);
            BitConverter.TryWriteBytes(data.AsSpan(6), f.Height);
            BitConverter.TryWriteBytes(data.AsSpan(10), f.Hash);
            sha?.CopyTo(data, 18);
            if (f.BrightnessSpread is { } spread) {
                data[1] |= SpreadBit;
                BitConverter.TryWriteBytes(data.AsSpan(data.Length - sizeof(double)), spread);
            }
            return data;
        }
    }

    /// <summary>Puts what the cache kept into the file. False when the bytes are not of this format.</summary>
    public static bool Unpack(byte[] data, SimilarFile f) {
        if (data.Length < 18 || data[0] != Format) return false;
        byte flags = data[1];
        bool hasSha = (flags & ShaBit) != 0;
        int offset = hasSha ? 50 : 18;
        bool hasSpread = (flags & SpreadBit) != 0;
        if (data.Length < offset + (hasSpread ? sizeof(double) : 0)) return false;
        double? spread = hasSpread ? BitConverter.ToDouble(data, offset) : null;
        if (spread is { } value && (!double.IsFinite(value) || value < 0 || value > 255)) return false;
        lock (SimilarFiles.Gate) {
            f.Width = BitConverter.ToInt32(data, 2);
            f.Height = BitConverter.ToInt32(data, 6);
            f.Hash = BitConverter.ToUInt64(data, 10);
            f.HasHash = (flags & HasHashBit) != 0;
            f.Flat = (flags & FlatBit) != 0;
            f.BrightnessSpread = spread;
            f.Moving = (flags & MovingBit) != 0;
            f.Failed = (flags & FailedBit) != 0;
            if (hasSha) f.Sha = Convert.ToHexStringLower(data.AsSpan(18, 32));
        }
        return true;
    }

    /// <summary>What a file found again (same path, size and time) already had worked out, taken over.</summary>
    public static void Take(SimilarFile from, SimilarFile to) {
        lock (SimilarFiles.Gate) {
            to.Width = from.Width; to.Height = from.Height; to.Hash = from.Hash; to.HasHash = from.HasHash;
            to.BrightnessSpread = from.BrightnessSpread;
            to.Flat = from.Flat; to.Moving = from.Moving; to.Failed = from.Failed; to.Sha = from.Sha;
            to.TakenFt = from.TakenFt; to.DatesRead = from.DatesRead;
        }
    }
}
