using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Finding people by face. The pictures are frames from local sample test media (read-
/// read), in a folder of the check's own; everything else is made up.
/// </summary>
public static partial class FaceCheck {
    internal static string Models => Path.Combine(TestMedia.Root(), ".ai");
    static string Maker => Path.Combine(TestMedia.Root(), "out", "oldapp", "OldMaker.exe");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"^\d{6,}_\d+_\d+_\d+fps\.mp4$")] private static partial Regex PexelsName();

    /// <summary>Scenes of the Pexels videos as PNG (made once and kept in App\out), a few of each.</summary>
    internal static List<string> Scenes(int perVideo = 3) {
        string folder = Path.Combine(TestMedia.Folder, "faces");
        Directory.CreateDirectory(folder);
        string? real = TestMedia.RealFolder();
        if (TestMedia.Ffmpeg() is not { } ffmpeg) return [];
        if (real != null)
            foreach (string video in Directory.GetFiles(real, "*.mp4").Where(f => PexelsName().IsMatch(Path.GetFileName(f))).Order(StringComparer.Ordinal)) {
                for (int i = 0; i < perVideo; i++) {
                    string to = Path.Combine(folder, Path.GetFileName(video)[..8] + "-" + i + ".png");
                    if (File.Exists(to) || File.Exists(to + ".no")) continue;
                    var (exit, _, _) = Ffmpeg.Run(ffmpeg, $"-v error -nostdin -y -ss {(1 + 2.5 * i).ToString(Inv)} -i {Ffmpeg.Quote(video)} -frames:v 1 -vf scale=-2:1440 {Ffmpeg.Quote(to)}", 60000);
                    if (exit != 0 || !File.Exists(to)) File.WriteAllText(to + ".no", "");
                }
            }
        return Directory.GetFiles(folder, "*.png").Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>What the old app's own code finds in these pictures (its program is never started: only its sources, in a maker of the checks' own).</summary>
    internal static List<List<FoundFace>?>? OldFaces(IReadOnlyList<string> pictures) {
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "faces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            string list = Path.Combine(folder, "list.txt"), output = Path.Combine(folder, "found.txt");
            File.WriteAllLines(list, pictures, new UTF8Encoding(false));
            if (!OldAppCheck.RunMaker("faces", list, output)) return null;
            var all = new List<List<FoundFace>?>();
            foreach (string line in File.ReadLines(output)) {
                var p = line.Split(' ');
                if (p[0] == "picture") all.Add(int.Parse(p[2], Inv) < 0 ? null : []);
                else if (p[0] == "face") all[^1]!.Add(new FoundFace(float.Parse(p[1], Inv), float.Parse(p[2], Inv), float.Parse(p[3], Inv), float.Parse(p[4], Inv), float.Parse(p[5], Inv),
                    p.Skip(6).Select(v => float.Parse(v, Inv)).ToArray()));
            }
            return all;
        } finally { Directory.Delete(folder, true); }
    }

    static double Like(float[] a, float[] b) { double sum = 0; for (int i = 0; i < a.Length; i++) sum += a[i] * b[i]; return sum; }

    /// <summary>The same pictures give the same numbers as in the old app: plain pixels exactly, JPEG (each app reads it with its
    /// own reader) nearly; how long one takes and how much memory, in a copy of the program.</summary>
    public static async Task Numbers() {
        Say("== the numbers of faces, against the old app's own code ==");
        if (!File.Exists(Maker)) { Fail("no OldMaker.exe: run tests\\oldapp\\build.ps1 first"); return; }
        var pngs = await Task.Run(() => Scenes());
        if (pngs.Count == 0) { Fail("no pictures"); return; }
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "facenumbers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            await Task.Run(() => {
                var jpgs = new List<string>();
                foreach (string png in pngs) {
                    using var picture = SKBitmap.Decode(png);
                    string jpg = Path.Combine(folder, Path.GetFileNameWithoutExtension(png) + ".jpg");
                    Pictures.SaveJpeg(picture, jpg, CoverRender.JpegQuality);
                    jpgs.Add(jpg);
                    // A tile's picture of it (448 at most).
                    string small = Path.Combine(folder, Path.GetFileNameWithoutExtension(png) + "-tile.jpg");
                    double less = 448.0 / Math.Max(picture.Width, picture.Height);
                    using var tile = picture.Resize(new SKImageInfo((int)Math.Round(picture.Width * less), (int)Math.Round(picture.Height * less), SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    Pictures.SaveJpeg(tile, small, 86);
                    jpgs.Add(small);
                }
                foreach (var (what, files, exact) in new[] { ("PNG", pngs, true), ("JPEG", jpgs, false) }) {
                    var old = OldFaces(files);
                    if (old == null) return;
                    using var engine = new FaceEngine(Models, FaceChild.Threads);
                    int faces = 0, same = 0, missing = 0, people = 0;
                    double worst = 1, far = 0, least = 1;
                    var clock = Stopwatch.StartNew();
                    for (int i = 0; i < files.Count; i++) {
                        var mine = engine.FindIn(files[i], null);
                        if (mine == null || old[i] == null) { Fail("unread: " + files[i]); continue; }
                        if (mine.Count != old[i]!.Count) missing += Math.Abs(mine.Count - old[i]!.Count);
                        if (mine.Count > 0) people++;
                        foreach (var face in old[i]!) {
                            faces++;
                            if (mine.Count == 0) continue;
                            var near = mine.MinBy(m => Math.Abs(m.X - face.X) + Math.Abs(m.Y - face.Y) + Math.Abs(m.W - face.W) + Math.Abs(m.H - face.H))!;
                            double like = Like(near.Vector, face.Vector);
                            worst = Math.Min(worst, like);
                            far = Math.Max(far, near.Vector.Zip(face.Vector, (a, b) => Math.Abs(a - b)).Max());
                            least = Math.Min(least, face.W);
                            if (near.Vector.AsSpan().SequenceEqual(face.Vector) && near.X == face.X && near.Y == face.Y && near.W == face.W && near.H == face.H && near.Score == face.Score) same++;
                        }
                    }
                    Say($"      {what}: {files.Count} pictures ({people} with faces), {faces} faces of the old app; {same} the same to the last bit; least alike {worst:F6}, a number differs by {far:E1} at most; {clock.ElapsedMilliseconds / (double)files.Count:F0} ms each here");
                    Check(missing == 0 && faces > 0 && (exact ? far < 1e-4 : worst > 0.99), $"{what}: the same faces, with {(exact ? "the same" : "nearly the same")} numbers");
                }
            });
            // In a copy of the program, as the app does it: how long a picture takes, and how much memory.
            await Task.Run(() => {
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false) };
                start.ArgumentList.Add(StartArgs.FacesSwitch);
                start.ArgumentList.Add(Models);
                AlbumPlayer.App.Background.ChildJobs.UsePaths(start, new AppPaths(folder));
                var clock = Stopwatch.StartNew();
                using var child = Process.Start(start)!;
                string? ready = child.StandardOutput.ReadLine();
                double begun = clock.Elapsed.TotalMilliseconds;
                var files = Directory.GetFiles(folder, "*.jpg").Order(StringComparer.Ordinal).ToList();
                foreach (bool tiles in new[] { true, false }) {
                    var some = files.Where(f => f.EndsWith("-tile.jpg") == tiles).ToList();
                    clock.Restart();
                    int faces = 0;
                    var reader = new FaceChild.Reader();
                    foreach (var (f, i) in some.Select((f, i) => (f, i))) {
                        child.StandardInput.WriteLine(FaceChild.Ask(i, f, null));
                        child.StandardInput.Flush();
                        while (child.StandardOutput.ReadLine() is { } line)
                            if (reader.Take(line) is { } done) { faces += done.Faces?.Count ?? 0; break; }
                    }
                    child.Refresh();
                    Say($"      a copy of the program ({child.PriorityClass}): {(tiles ? "tile pictures (448)" : "thumbnails (1440 high)")}: {clock.Elapsed.TotalMilliseconds / some.Count:F0} ms each, {faces} faces in {some.Count}; working set {child.WorkingSet64 >> 20} MB, private {child.PrivateMemorySize64 >> 20} MB");
                }
                Say($"      ready in {begun:F0} ms ({ready})");
                child.StandardInput.Close();
                Check(child.WaitForExit(5000) && child.ExitCode == 0, "when its input ends, it ends");
            });
        } finally { await Task.Run(() => Directory.Delete(folder, true)); }
    }
}
