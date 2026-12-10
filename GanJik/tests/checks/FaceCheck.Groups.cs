using System.Diagnostics;
using System.Text;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class FaceCheck {
    // Made-up faces: people with a face of their own (and some nearly like another's), each seen many times, more or less alike.
    internal static (FaceNumbers Numbers, List<FaceInfo> Faces) Made(int count, int people, int seed, double spread, double named = 0, double not = 0, double alone = 0) {
        var random = new Random(seed);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        float[] Unit(Func<int, double> of) {
            var v = new double[FaceNumbers.PerFace];
            double length = 0;
            for (int i = 0; i < v.Length; i++) { v[i] = of(i); length += v[i] * v[i]; }
            length = Math.Sqrt(length);
            return v.Select(x => (float)(x / length)).ToArray();
        }
        var centers = new List<float[]>();
        for (int p = 0; p < people; p++) {
            // (Faces are a little alike all of them; every tenth person resembles the one before.)
            var like = p % 10 == 9 ? centers[^1] : null;
            centers.Add(Unit(i => Gauss() + (like != null ? like[i] * 9 : 0) + (i == 0 ? 2.2 : 0)));
        }
        var numbers = new FaceNumbers();
        var faces = new List<FaceInfo>(count);
        var picture = new FacePicture { Kind = FacePictureKind.Cover, Current = true };
        for (int n = 0; n < count; n++) {
            int p = (int)(people * Math.Pow(random.NextDouble(), 1.7));
            double noise = spread * (0.4 + random.NextDouble());
            var c = centers[p];
            var face = new FaceInfo { Id = n + 1, Picture = picture, Row = numbers.Add(Unit(i => c[i] + noise * Gauss() / 11.3)) };
            if (random.NextDouble() < named && p < people / 2) face.Name = (p % 3 == 0 && random.Next(2) == 0 ? "PERSON " : "Person ") + p;
            else if (random.NextDouble() < not) face.Not = ["Person " + p, "Person " + (p + 1)];
            else if (random.NextDouble() < alone) face.Not = ["*"];
            faces.Add(face);
        }
        return (numbers, faces);
    }

    static string Text(FaceGroups groups) {
        var text = new StringBuilder();
        foreach (var g in groups.Groups) text.Append(g.Name ?? "-").Append('\t').AppendJoin(' ', g.Faces).Append('\t').AppendJoin(' ', g.New).Append('\n');
        return text.Append("singles\t").AppendJoin(' ', groups.Singles).Append("\t\n").ToString();
    }

    /// <summary>The same groups as the old app's own code makes of the same numbers, whatever is named and however alike is asked.</summary>
    public static async Task Groups() {
        Say("== the groups of faces, against the old app's own code ==");
        if (!File.Exists(Maker)) { Fail("no OldMaker.exe: run tests\\oldapp\\build.ps1 first"); return; }
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "facegroups-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            await Task.Run(() => {
                var asked = new List<(FaceQuestion Q, double T, string What)>();
                int seed = 1;
                foreach (var (count, people, spread, named, not, alone) in new[] {
                    (1, 1, 1.0, 0.0, 0.0, 0.0), (2, 1, 0.5, 0, 0, 0), (40, 6, 0.8, 0, 0, 0), (300, 30, 1.0, 0.2, 0.1, 0.05), (1500, 120, 1.1, 0, 0, 0), (1500, 120, 0.9, 0.15, 0.05, 0.02),
                    (3000, 900, 1.2, 0, 0, 0), (3000, 60, 1.4, 0.05, 0.02, 0.01), (4000, 2500, 0.9, 0.02, 0.01, 0.01) })
                    foreach (double t in new[] { 0.20, 0.36, 0.50, 0.70 }) {
                        var (numbers, faces) = Made(count, people, seed++, spread, named, not, alone);
                        asked.Add((FaceQuestion.Of(faces, numbers), t, $"{count} faces of {people}, {t:0.00}"));
                    }
                string input = Path.Combine(folder, "in.txt"), output = Path.Combine(folder, "out.txt");
                using (var writer = new StreamWriter(input, false, new UTF8Encoding(false))) {
                    foreach (var (q, t, _) in asked) {
                        writer.Write(t.ToString("R", Inv) + "\n");
                        for (int i = 0; i < q.Count; i++)
                            writer.Write(q.Names[i] + "\t" + string.Join("|", q.Nots[i]) + "\t" + Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(q.Numbers.At(q.Rows[i]))) + "\n");
                        writer.Write("=\n");
                    }
                }
                if (!OldAppCheck.RunMaker("groups", input, output)) return;
                var answers = File.ReadAllText(output).Split("=\n", StringSplitOptions.RemoveEmptyEntries);
                foreach (int? pairs in new int?[] { null, 0 }) {
                FaceGroups.MostPairsForChecks = pairs;
                int same = 0;
                foreach (var ((q, t, what), answer) in asked.Zip(answers)) {
                    string old = answer[(answer.IndexOf('\n') + 1)..];
                    double oldMs = double.Parse(answer[5..answer.IndexOf('\n')], Inv);
                    var clock = Stopwatch.StartNew();
                    string mine = Text(FaceGroups.Build(q, t, 4, default));
                    if (mine == old) same++;
                    else Fail($"{what}: different groups ({old.Count(c => c == '\n')} lines there, {mine.Count(c => c == '\n')} here): {string.Join(" // ", old.Split('\n').Zip(mine.Split('\n')).Where(x => x.First != x.Second).Take(2).Select(x => x.First[..Math.Min(90, x.First.Length)] + " ## " + x.Second[..Math.Min(90, x.Second.Length)]))}");
                    if (pairs == null) Say($"      {what}: {mine.Count(c => c == '\n') - 1} groups, {clock.ElapsedMilliseconds} ms here, {oldMs:F0} ms there");
                }
                Check(same == asked.Count, $"{same} of {asked.Count}: the very same groups, in the same order, each face in its place{(pairs == 0 ? " (also when the pairs are too many to keep)" : "")}");
                }
                FaceGroups.MostPairsForChecks = null;
            });
        } finally { await Task.Run(() => Directory.Delete(folder, true)); }
    }

    /// <summary>Very many faces: how long grouping takes and how much memory, with made-up numbers.</summary>
    public static async Task Many() {
        Say("== grouping very many faces ==");
        await Task.Run(() => {
            foreach (var (count, people, what) in new[] { (10000, 800, "10,000 faces of 800 people"), (100000, 4000, "100,000 faces of 4,000 people"), (100000, 60000, "100,000 faces of 60,000 people (most of them once or twice)") }) {
                var (numbers, faces) = Made(count, people, 5, 1.0);
                foreach (double t in new[] { 0.36, 0.20, 0.70 }) {
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                    long before = Environment.WorkingSet;
                    var q = FaceQuestion.Of(faces, numbers);
                    var clock = Stopwatch.StartNew();
                    long most = before;
                    using var watch = new Timer(_ => most = Math.Max(most, Environment.WorkingSet), null, 50, 50);
                    var thread = Thread.CurrentThread.Priority;
                    var groups = FaceGroups.Build(q, t, 4, default);
                    double ms = clock.Elapsed.TotalMilliseconds;
                    most = Math.Max(most, Environment.WorkingSet);
                    Say($"      {what}, {t:0.00}: {ms / 1000:F1} s, {groups.Groups.Count} groups and {groups.Singles.Count} alone; memory {before >> 20} → {most >> 20} MB at most");
                }
                // Stopped: a moment later nothing of it is going on any more.
                using var stop = new CancellationTokenSource();
                var asked = FaceQuestion.Of(faces, numbers);
                var running = Task.Run(() => FaceGroups.Build(asked, 0.36, 4, stop.Token));
                Thread.Sleep(count > 50000 ? 1500 : 60);
                var after = Stopwatch.StartNew();
                stop.Cancel();
                try { running.Wait(); Say("      (done before it was stopped)"); } catch (AggregateException) { Say($"      stopped within {after.ElapsedMilliseconds} ms"); }
            }
        });
    }
}
