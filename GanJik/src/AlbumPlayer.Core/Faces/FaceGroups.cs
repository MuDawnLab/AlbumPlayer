using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace AlbumPlayer.Core;

/// <summary>A person shown in the window: faces the user named, and unnamed faces that look like them ("new"). By their numbers
/// in the list that was grouped.</summary>
public sealed class FaceGroup {
    /// <summary>Null for a group nobody named yet.</summary>
    public string? Name { get; init; }
    /// <summary>Named faces, or the faces of an unnamed group.</summary>
    public List<int> Faces { get; init; } = new();
    /// <summary>Unnamed faces that look like this named person.</summary>
    public List<int> New { get; } = new();
}

/// <summary>The faces to be grouped, as they are at one moment: what is said of them may change while they are grouped behind.</summary>
public sealed class FaceQuestion {
    public required FaceNumbers Numbers { get; init; }
    public required int[] Rows { get; init; }
    public required string[] Names { get; init; }
    public required IReadOnlyList<string>[] Nots { get; init; }
    public int Count => Rows.Length;

    public static FaceQuestion Of(IReadOnlyList<FaceInfo> faces, FaceNumbers numbers) {
        var q = new FaceQuestion { Numbers = numbers, Rows = new int[faces.Count], Names = new string[faces.Count], Nots = new IReadOnlyList<string>[faces.Count] };
        for (int i = 0; i < faces.Count; i++) (q.Rows[i], q.Names[i], q.Nots[i]) = (faces[i].Row, faces[i].Name, faces[i].Not);
        return q;
    }
}

/// <summary>
/// Puts faces that look alike together: the old app's rules (FaceGroups.Build), made for very many faces.
///  1) Faces the user named stay with their person. 2) An unnamed face that looks like a named person (on average, against all
///  of that person's named faces) is offered to that person, unless the user said it isn't them. 3) The rest are grouped among
///  themselves: a first pass in order joins only what is almost surely the same, then the two groups most alike, on average
///  over every pair of their faces, join first, until none are as alike as asked.
/// The old app kept a table of every pair of groups, and left the last step out when there were more than 9,000; here nothing
/// grows with the square of their number. An average over every pair is the likeness of the two groups' mean rows, and a
/// group made of two can't be more alike to a third than the nearer of the two was: so a group looks for its nearest again
/// only when its turn to join comes and the one it had in mind is not there any more. What comes out is the same.
/// </summary>
public sealed class FaceGroups {
    /// <summary>Named people (most faces first), then unnamed groups (the biggest first).</summary>
    public required List<FaceGroup> Groups { get; init; }
    /// <summary>Faces that are on their own.</summary>
    public required List<int> Singles { get; init; }

    const int Per = FaceNumbers.PerFace;
    // Short sums are a little off; what is this near a limit is worked out again in double, as the old app did.
    const float Near = 1e-4f;
    // Pairs of groups kept at most (8 bytes each, twice).
    static int MostPairs => MostPairsForChecks ?? 4_000_000;
    public static int? MostPairsForChecks { get; set; }

    /// <param name="threads">How many threads work on it, all of the lowest kind.</param>
    public static FaceGroups Build(FaceQuestion q, double threshold, int threads, CancellationToken stop) {
        IoGuard.AssertOffUi();
        using var crew = new Crew(threads);
        // 1) the named
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var people = new List<FaceGroup>();
        var sums = new List<double[]>();
        for (int i = 0; i < q.Count; i++) {
            if (q.Names[i].Length == 0) continue;
            if (!index.TryGetValue(q.Names[i], out int p)) {
                index[q.Names[i]] = p = people.Count;
                people.Add(new FaceGroup { Name = q.Names[i] });
                sums.Add(new double[Per]);
            }
            people[p].Faces.Add(i);
            AddTo(sums[p], q.Numbers.At(q.Rows[i]));
        }
        // 2) the unnamed that look like one of them
        var singles = new List<int>();
        var unnamed = new List<int>();
        for (int i = 0; i < q.Count; i++) {
            if (q.Names[i].Length > 0) continue;
            if (Has(q.Nots[i], "*")) singles.Add(i); else unnamed.Add(i);
        }
        var rest = unnamed;
        if (people.Count > 0) {
            var rows = new Rows();
            for (int p = 0; p < people.Count; p++) rows.Set(rows.Add(), sums[p], people[p].Faces.Count);
            var offered = new int[unnamed.Count];
            const int lot = 128;
            crew.Run((unnamed.Count + lot - 1) / lot, (_, part) => {
                stop.ThrowIfCancellationRequested();
                int from = part * lot, to = Math.Min(unnamed.Count, from + lot);
                var ask = new float[(to - from + 3) / 4 * 4 * Per];
                for (int i = from; i < to; i++) q.Numbers.At(q.Rows[unnamed[i]]).CopyTo(ask.AsSpan((i - from) * Per, Per));
                var maybe = new List<(int Ask, int Row, float Like)>();
                for (int b = 0; b < rows.Blocks; b++) rows.Find(b, ask, to - from, (float)threshold - Near, maybe);
                maybe.Sort((x, y) => x.Ask != y.Ask ? x.Ask - y.Ask : x.Row - y.Row);
                Array.Fill(offered, -1, from, to - from);
                double best = threshold;
                int at = -1;
                foreach (var (ask1, p, _) in maybe) {
                    if (ask1 != at) { at = ask1; best = threshold; }
                    int face = unnamed[from + ask1];
                    if (Has(q.Nots[face], people[p].Name!)) continue;
                    double score = Dot(sums[p], q.Numbers.At(q.Rows[face])) / people[p].Faces.Count;
                    if (score >= best) { best = score; offered[from + ask1] = p; }
                }
            });
            rest = new List<int>(unnamed.Count);
            for (int i = 0; i < unnamed.Count; i++) if (offered[i] >= 0) people[offered[i]].New.Add(unnamed[i]); else rest.Add(unnamed[i]);
        }
        var result = people.OrderByDescending(g => g.Faces.Count + g.New.Count).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // 3) the rest among themselves
        foreach (var members in Cluster(q, rest, threshold, crew, stop))
            if (members.Count == 1) singles.Add(members[0]); else result.Add(new FaceGroup { Faces = members });
        return new FaceGroups { Groups = result, Singles = singles };
    }

    static bool Has(IReadOnlyList<string> names, string name) {
        foreach (string n in names) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static IEnumerable<List<int>> Cluster(FaceQuestion q, List<int> faces, double threshold, Crew crew, CancellationToken stop) {
        // A first pass in order joins only faces that are almost surely the same, so the order of the pictures matters little.
        double first = Math.Min(0.95, threshold + 0.15);
        var members = new List<List<int>>();
        var sums = new List<double[]?>();        // (a group of one is its face: no sum of its own)
        var rows = new Rows();
        // A lot of faces at a time against the groups there are (on several threads), then one by one in their order against
        // the groups that came or changed within the lot: each comes out where it would have alone.
        const int lot = 256;
        var ask = new float[lot * Per];
        var changed = new List<int>();
        var isChanged = new HashSet<int>();
        for (int from = 0; from < faces.Count; from += lot) {
            stop.ThrowIfCancellationRequested();
            int many = Math.Min(lot, faces.Count - from);
            Array.Clear(ask);
            for (int i = 0; i < many; i++) q.Numbers.At(q.Rows[faces[from + i]]).CopyTo(ask.AsSpan(i * Per, Per));
            var maybe = new List<(int Ask, int Row, float Like)>[rows.Blocks];
            crew.Run(rows.Blocks, (_, b) => rows.Find(b, ask, many, (float)first - Near, maybe[b] = new()));
            var asked = new List<int>?[many];
            foreach (var part in maybe) foreach (var (a, row, _) in part) (asked[a] ??= new()).Add(row);
            changed.Clear();
            isChanged.Clear();
            for (int i = 0; i < many; i++) {
                int face = faces[from + i];
                var own = q.Numbers.At(q.Rows[face]);
                int best = -1;
                double bestScore = first;
                // (Of equally alike groups the later one, as when each is looked at in turn.)
                void Look(int g, ReadOnlySpan<float> numbers) {
                    double score = Score(g, numbers);
                    if (score > bestScore || score == bestScore && g > best) { bestScore = score; best = g; }
                }
                if (asked[i] != null) foreach (int g in asked[i]!) if (!isChanged.Contains(g)) Look(g, own);
                foreach (int g in changed) Look(g, own);
                if (best < 0) {
                    members.Add([face]);
                    sums.Add(null);
                    int at = rows.Add();
                    own.CopyTo(rows.At(at));
                    changed.Add(at);
                    isChanged.Add(at);
                } else {
                    var sum = sums[best];
                    if (sum == null) { sums[best] = sum = new double[Per]; AddTo(sum, q.Numbers.At(q.Rows[members[best][0]])); }
                    members[best].Add(face);
                    AddTo(sum, own);
                    rows.Set(best, sum, members[best].Count);
                    if (isChanged.Add(best)) changed.Add(best);
                }
            }
        }
        double Score(int g, ReadOnlySpan<float> numbers) => sums[g] is { } sum ? Dot(sum, numbers) / members[g].Count : FaceNumbers.Like(q.Numbers.At(q.Rows[members[g][0]]), numbers);
        int count = members.Count;
        if (count < 2) return members;
        Join(q, members, sums, rows, threshold, crew, stop);
        return members.Where(m => m.Count > 0).OrderByDescending(m => m.Count);
    }

    // The two groups most alike join first. A group that joined another has no members left.
    static void Join(FaceQuestion q, List<List<int>> members, List<double[]?> sums, Rows rows, double threshold, Crew crew, CancellationToken stop) {
        int count = members.Count;
        float least = (float)threshold;
        var nearest = new int[count];                  // the group most alike (-1: none is alike enough)
        var value = new float[count];
        var seen = new int[count];                     // the turn of that group when it was looked for
        var turn = new int[count];                     // goes up when a group changes
        double[] SumOf(int g) { if (sums[g] is { } have) return have; var sum = new double[Per]; AddTo(sum, q.Numbers.At(q.Rows[members[g][0]])); return sums[g] = sum; }
        bool Enough(int a, int b, float like) {
            if (like >= least + Near) return true;
            if (like < least - Near) return false;
            // (At the very limit: in double.)
            double sum = sums[a] is { } x ? sums[b] is { } y ? DotSums(x, y) : Dot(x, q.Numbers.At(q.Rows[members[b][0]]))
                : sums[b] is { } z ? Dot(z, q.Numbers.At(q.Rows[members[a][0]])) : FaceNumbers.Like(q.Numbers.At(q.Rows[members[a][0]]), q.Numbers.At(q.Rows[members[b][0]]));
            return sum / ((double)members[a].Count * members[b].Count) >= threshold;
        }
        Array.Fill(nearest, -1);
        Array.Fill(value, float.NegativeInfinity);
        // Every pair once, tile by tile (a tile of rows fits into the processor's own memory). Who is alike enough to whom is
        // kept, while that is not too much: then a group never has to be compared with all the others again.
        var found = new (int[] Nearest, float[] Value)[crew.Threads];
        var kept = new List<(int, int)>[crew.Threads];
        int keptCount = 0;
        var tiles = new List<(int A, int B)>();
        for (int b = 0; b < rows.Blocks; b++) for (int a = 0; a <= b; a++) tiles.Add((a, b));
        crew.Run(tiles.Count, (worker, part) => {
            stop.ThrowIfCancellationRequested();
            var (a, b) = tiles[part];
            if (found[worker].Nearest == null) {
                found[worker] = (new int[count], new float[count]);
                Array.Fill(found[worker].Nearest, -1);
                Array.Fill(found[worker].Value, float.NegativeInfinity);
            }
            var (mine, best) = found[worker];
            var pairs = kept[worker] ??= new();
            int before = pairs.Count;
            rows.Pairs(a, b, least - Near, (i, j, like) => {
                if (like < least + Near && !Enough(i, j, like)) return;
                if (Volatile.Read(ref keptCount) <= MostPairs) pairs.Add((i, j));
                if (like > best[i] || like == best[i] && j < mine[i]) { best[i] = like; mine[i] = j; }
                if (like > best[j] || like == best[j] && i < mine[j]) { best[j] = like; mine[j] = i; }
            });
            if (Interlocked.Add(ref keptCount, pairs.Count - before) > MostPairs) { pairs.Clear(); pairs.Capacity = 0; }
        });
        foreach (var (mine, best) in found) {
            if (mine == null) continue;
            for (int i = 0; i < count; i++)
                if (mine[i] >= 0 && (best[i] > value[i] || best[i] == value[i] && mine[i] < nearest[i])) { value[i] = best[i]; nearest[i] = mine[i]; }
        }
        found = [];
        List<int>?[]? near = null;
        if (keptCount <= MostPairs) {
            var degree = new int[count];
            foreach (var pairs in kept) foreach (var (i, j) in pairs ?? []) { degree[i]++; degree[j]++; }
            near = new List<int>?[count];
            for (int i = 0; i < count; i++) if (degree[i] > 0) near[i] = new List<int>(degree[i]);
            foreach (var pairs in kept) foreach (var (i, j) in pairs ?? []) { near[i]!.Add(j); near[j]!.Add(i); }
        }
        kept = [];
        // Only groups that have a neighbor alike enough can ever join: nobody gets nearer by joining.
        var linked = new List<int>();
        var place = new int[count];
        var line = new PriorityQueue<int, (float, int)>();
        for (int i = 0; i < count; i++) {
            place[i] = -1;
            if (nearest[i] < 0) continue;
            place[i] = linked.Count;
            linked.Add(i);
            line.Enqueue(i, (-value[i], i));
        }
        void Leave(int g) {
            int at = place[g], last = linked[^1];
            linked[at] = last;
            place[last] = at;
            linked.RemoveAt(linked.Count - 1);
            place[g] = -1;
        }
        bool Holds(int g) => nearest[g] >= 0 && place[nearest[g]] >= 0 && turn[nearest[g]] == seen[g];
        var stale = new List<int>();
        int rounds = 0;
        // Among those that were alike enough (or whose group has taken one in that was).
        void LookNear(int g) {
            var mine = near![g]!;
            (nearest[g], value[g]) = (-1, float.NegativeInfinity);
            int keep = 0;
            for (int i = 0; i < mine.Count; i++) {
                int k = mine[i];
                if (place[k] < 0 || k == g) continue;
                float like = rows.Like(g, k);
                if (like < least - Near || like < least + Near && !Enough(g, k, like)) continue;
                mine[keep++] = k;
                if (like > value[g] || like == value[g] && k < nearest[g]) (nearest[g], value[g]) = (k, like);
            }
            mine.RemoveRange(keep, mine.Count - keep);
        }
        var marked = near == null ? [] : new int[count];
        int mark = 0;
        void LookAgain(List<int> these) {
            if (near != null) {
                foreach (int g in these) LookNear(g);
                Enter(these);
                return;
            }
            int parts = Math.Max(1, Math.Min(crew.Threads * 4, linked.Count / 2048));
            var ask = new float[(these.Count + 3) / 4 * 4 * Per];
            for (int i = 0; i < these.Count; i++) rows.At(these[i]).CopyTo(ask.AsSpan(i * Per, Per));
            var best = new (int Row, float Like)[parts][];
            void Part(int part) {
                int from = (int)((long)linked.Count * part / parts), to = (int)((long)linked.Count * (part + 1) / parts);
                var mine = best[part] = new (int, float)[these.Count];
                Array.Fill(mine, (-1, float.NegativeInfinity));
                rows.Nearest(linked, from, to, ask, these.Count, least - Near, (i, row, like) => {
                    if (row == these[i] || like < least + Near && !Enough(these[i], row, like)) return;
                    if (like > mine[i].Like || like == mine[i].Like && row < mine[i].Row) mine[i] = (row, like);
                });
            }
            if (parts == 1) Part(0); else crew.Run(parts, (_, part) => Part(part));
            for (int i = 0; i < these.Count; i++) {
                int g = these[i];
                (nearest[g], value[g]) = (-1, float.NegativeInfinity);
                foreach (var part in best)
                    if (part[i].Row >= 0 && (part[i].Like > value[g] || part[i].Like == value[g] && part[i].Row < nearest[g])) (nearest[g], value[g]) = part[i];
            }
            Enter(these);
        }
        void Enter(List<int> these) {
            foreach (int g in these) {
                if (nearest[g] < 0) { Leave(g); continue; }
                seen[g] = turn[nearest[g]];
                line.Enqueue(g, (-value[g], g));
            }
        }
        while (line.TryDequeue(out int at, out var order)) {
            if ((++rounds & 63) == 0) stop.ThrowIfCancellationRequested();
            if (place[at] < 0 || -order.Item1 != value[at]) continue;   // (it joined another, or has a newer turn in the line)
            if (!Holds(at)) {
                // The one it had in mind has joined another. The next in the line that stand so too are looked for with it.
                stale.Clear();
                stale.Add(at);
                while (stale.Count < 32 && line.TryPeek(out int next, out var behind)) {
                    if (place[next] >= 0 && -behind.Item1 == value[next]) {
                        if (Holds(next)) break;
                        if (stale.Contains(next)) { line.Dequeue(); continue; }
                        stale.Add(next);
                    }
                    line.Dequeue();
                }
                LookAgain(stale);
                continue;
            }
            // (The later one joins the earlier, whichever of the two had its turn.)
            int other = nearest[at];
            if (other < at) (at, other) = (other, at);
            var sum = SumOf(at);
            var more = SumOf(other);
            for (int i = 0; i < Per; i++) sum[i] += more[i];
            sums[other] = null;
            members[at].AddRange(members[other]);
            members[other] = [];
            rows.Set(at, sum, members[at].Count);
            turn[at]++;
            Leave(other);
            if (near != null) {
                mark++;
                foreach (int k in near[at]!) marked[k] = mark;
                foreach (int k in near[other]!) {
                    if (k == at || place[k] < 0) continue;
                    if (marked[k] != mark) near[at]!.Add(k);
                    near[k]!.Add(at);
                }
                near[other] = null;
            }
            stale.Clear();
            stale.Add(at);
            LookAgain(stale);
        }
    }

    // ----- sums -----

    static void AddTo(double[] sum, ReadOnlySpan<float> numbers) { for (int i = 0; i < Per; i++) sum[i] += numbers[i]; }
    static double Dot(double[] sum, ReadOnlySpan<float> numbers) { double score = 0; for (int i = 0; i < Per; i++) score += sum[i] * numbers[i]; return score; }
    static double DotSums(double[] a, double[] b) { double score = 0; for (int i = 0; i < Per; i++) score += a[i] * b[i]; return score; }

    /// <summary>Rows of 128 short numbers (a face, or the mean of a group's faces) in blocks, and how alike they are to others:
    /// four at a time.</summary>
    sealed unsafe class Rows {
        const int PerBlock = 256;
        readonly List<float[]> blocks = new();
        public int Count { get; private set; }
        public int Blocks => blocks.Count;

        public int Add() {
            if (Count == blocks.Count * PerBlock) blocks.Add(GC.AllocateArray<float>(PerBlock * Per, pinned: true));
            return Count++;
        }

        public Span<float> At(int row) => blocks[row / PerBlock].AsSpan(row % PerBlock * Per, Per);

        public void Set(int row, double[] sum, int count) {
            var to = At(row);
            for (int i = 0; i < Per; i++) to[i] = (float)(sum[i] / count);
        }

        public float Like(int a, int b) {
            fixed (float* x = &blocks[a / PerBlock][a % PerBlock * Per], y = &blocks[b / PerBlock][b % PerBlock * Per]) {
                // (Added up in the same order as four at a time: the same two rows give the same number wherever they are compared.)
                if (Fma.IsSupported) {
                    var s = Vector256<float>.Zero;
                    for (int i = 0; i < Per; i += 8) s = Fma.MultiplyAdd(Avx.LoadVector256(x + i), Avx.LoadVector256(y + i), s);
                    var two = Avx.HorizontalAdd(s, s);
                    two = Avx.HorizontalAdd(two, two);
                    return two.GetLower().ToScalar() + two.GetUpper().ToScalar();
                }
                var s0 = Vector128<float>.Zero;
                var s1 = s0;
                for (int i = 0; i < Per; i += 8) {
                    s0 += Vector128.Load(x + i) * Vector128.Load(y + i);
                    s1 += Vector128.Load(x + i + 4) * Vector128.Load(y + i + 4);
                }
                return Vector128.Sum(s0 + s1);
            }
        }

        /// <summary>Which rows of a block are at least this alike to which of those asked (their rows one after another).</summary>
        public void Find(int block, float[] ask, int asked, float least, List<(int Ask, int Row, float Like)> found) {
            int here = Math.Min(PerBlock, Count - block * PerBlock);
            float* of = stackalloc float[4];
            fixed (float* asks = ask, rows = blocks[block])
                for (int a = 0; a < asked; a += 4)
                    for (int r = 0; r < here; r++) {
                        if (!Four(rows + r * Per, asks + a * Per, least, of)) continue;
                        for (int k = 0; k < 4 && a + k < asked; k++) if (of[k] >= least) found.Add((a + k, block * PerBlock + r, of[k]));
                    }
        }

        /// <summary>Every pair of a row of one block and a later row of another (or of the same) that is at least this alike.</summary>
        public void Pairs(int blockA, int blockB, float least, Action<int, int, float> found) {
            int hereA = Math.Min(PerBlock, Count - blockA * PerBlock), hereB = Math.Min(PerBlock, Count - blockB * PerBlock);
            float* of = stackalloc float[4];
            fixed (float* rowsA = blocks[blockA], rowsB = blocks[blockB])
                for (int a = 0; a < hereA; a += 4)
                    for (int b = blockA == blockB ? a + 1 : 0; b < hereB; b++) {
                        if (!Four(rowsB + b * Per, rowsA + a * Per, least, of)) continue;
                        for (int k = 0; k < 4 && a + k < hereA; k++)
                            if (of[k] >= least && (blockA != blockB || a + k < b)) found(blockA * PerBlock + a + k, blockB * PerBlock + b, of[k]);
                    }
        }

        /// <summary>The same for some of the rows.</summary>
        public void Nearest(List<int> which, int from, int to, float[] ask, int asked, float least, Action<int, int, float> found) {
            float* of = stackalloc float[4];
            fixed (float* asks = ask)
                for (int w = from; w < to; w += 64)
                    for (int a = 0; a < asked; a += 4)
                        for (int i = w; i < Math.Min(to, w + 64); i++) {
                            int row = which[i];
                            fixed (float* one = &blocks[row / PerBlock][row % PerBlock * Per])
                                if (!Four(one, asks + a * Per, least, of)) continue;
                            for (int k = 0; k < 4 && a + k < asked; k++) if (of[k] >= least) found(a + k, row, of[k]);
                        }
        }

        // How alike one row is to four others. False: to none of them at least this much.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Four(float* row, float* asks, float least, float* of) {
            if (Fma.IsSupported) {
                var s0 = Vector256<float>.Zero;
                var s1 = s0;
                var s2 = s0;
                var s3 = s0;
                for (int i = 0; i < Per; i += 8) {
                    var r = Avx.LoadVector256(row + i);
                    s0 = Fma.MultiplyAdd(r, Avx.LoadVector256(asks + i), s0);
                    s1 = Fma.MultiplyAdd(r, Avx.LoadVector256(asks + Per + i), s1);
                    s2 = Fma.MultiplyAdd(r, Avx.LoadVector256(asks + 2 * Per + i), s2);
                    s3 = Fma.MultiplyAdd(r, Avx.LoadVector256(asks + 3 * Per + i), s3);
                }
                var two = Avx.HorizontalAdd(Avx.HorizontalAdd(s0, s1), Avx.HorizontalAdd(s2, s3));
                var sums = Sse.Add(two.GetLower(), two.GetUpper());
                if (Sse.MoveMask(Sse.CompareGreaterThanOrEqual(sums, Vector128.Create(least))) == 0) return false;
                Sse.Store(of, sums);
                return true;
            }
            bool any = false;
            for (int k = 0; k < 4; k++) {
                var sum = Vector128<float>.Zero;
                for (int i = 0; i < Per; i += 4) sum += Vector128.Load(row + i) * Vector128.Load(asks + k * Per + i);
                of[k] = Vector128.Sum(sum);
                any |= of[k] >= least;
            }
            return any;
        }
    }

    /// <summary>A few threads of the lowest kind that share the parts of a piece of work, and wait between two pieces.</summary>
    sealed class Crew : IDisposable {
        readonly SemaphoreSlim go = new(0);
        readonly CountdownEvent done = new(1);
        Action<int, int>? work;
        int parts, next;
        Exception? failed;
        volatile bool over;

        public int Threads { get; }

        public Crew(int threads) {
            Threads = Math.Clamp(threads, 1, 16);
            for (int k = 1; k < Threads; k++) {
                int worker = k;
                var helper = new Thread(() => Help(worker)) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "GanJik faces" };
                BehindThreads.Add(helper);
                helper.Start();
            }
        }

        /// <summary>Calls <paramref name="what"/> (which thread, which part) once for every part; returns when all are done.</summary>
        public void Run(int count, Action<int, int> what) {
            if (count <= 0) return;
            work = what;
            parts = count;
            next = -1;
            failed = null;
            int helpers = Math.Min(Threads, count) - 1;
            if (helpers > 0) { done.Reset(helpers); go.Release(helpers); }
            Do(0);
            if (helpers > 0) done.Wait();
            if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
        }

        void Help(int worker) {
            for (;;) {
                go.Wait();
                if (over) return;
                Do(worker);
                done.Signal();
            }
        }

        void Do(int worker) {
            try {
                int i;
                while (Volatile.Read(ref failed) == null && (i = Interlocked.Increment(ref next)) < parts) work!(worker, i);
            } catch (Exception problem) { Interlocked.CompareExchange(ref failed, problem, null); }
        }

        public void Dispose() {
            over = true;
            if (Threads > 1) go.Release(Threads - 1);
        }
    }
}
