using System.Globalization;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Ai;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>One chosen scene and its automatic framing for a video's automatic thumbnail.</summary>
public sealed record AutoCoverPick(double SceneMs, CropFraction Crop, double Score, bool HasFace);

/// <summary>A face found in a candidate scene: where it is (parts of the picture), the detector's score, how straight it looks
/// (1 straight – 0 from the side) and its 128 numbers (null when only the detector is there).</summary>
public readonly record struct AutoFace(float X, float Y, float W, float H, float Score, float Frontal, float[]? Numbers);

/// <summary>
/// Finds faces for the automatic thumbnails, in this process: with SFace's 128 numbers and the detector's points when both
/// models are beside the program (to tell people apart and how straight a face looks), else with the detector alone.
/// </summary>
public sealed class AutoFaceFinder : IDisposable {
    readonly FaceEngine? engine;
    readonly YuNetDetector? detector;

    AutoFaceFinder(FaceEngine? engine, YuNetDetector? detector) { this.engine = engine; this.detector = detector; }

    /// <summary>Null when the face models are not there (scenes are then scored without faces).</summary>
    public static AutoFaceFinder? Open(string folder, int threads) {
        IoGuard.AssertOffUi();
        try {
            if (FaceEngine.Available(folder)) return new AutoFaceFinder(new FaceEngine(folder, threads), null);
            if (YuNetDetector.Available(folder)) return new AutoFaceFinder(null, new YuNetDetector(folder, threads));
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
        }
        return null;
    }

    public List<AutoFace> Find(SKBitmap bitmap) {
        var faces = new List<AutoFace>();
        try {
            if (engine != null) {
                foreach (var f in engine.Find(bitmap)) faces.Add(new AutoFace(f.X, f.Y, f.W, f.H, f.Score, f.Frontal, f.Vector));
            } else if (detector != null) {
                foreach (var f in detector.Detect(bitmap)) faces.Add(new AutoFace(f.X, f.Y, f.W, f.H, f.Score, 1, null));
            }
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
        }
        return faces;
    }

    public void Dispose() {
        engine?.Dispose();
        detector?.Dispose();
    }
}

/// <summary>
/// Chooses the scenes of a video's automatic thumbnails and where to cut them, offline, with the bundled FFmpeg.
/// <para>FFmpeg reads the video once and hands over only its keyframes, small (a few hundred at most, spread evenly; a video
/// with too few is filled up with evenly spread scenes). The start and end of the video are left out (titles, credits).
/// The small pictures are split into scenes where their 64-bin color distribution changes, and blank scenes (one flat
/// color) are left out. Only a few pictures of the longest scenes are read again at a larger size and scored for faces,
/// sharpness and brightness; the person seen most often (a person named in the face records first) adds to a scene's
/// score, and a long scene counts more. With two or more thumbnails, a scene like one chosen already counts less.</para>
/// <para>Each chosen scene is cut in the shape of the cells nearest the video's own shape, at the place where the most
/// important things are: faces, what moves and outlines, never cutting through the face that matters most.</para>
/// When nothing can be read that way, or every scene is blank, it goes back to evenly spaced scenes.
/// </summary>
public static class AutoCoverAnalyzer {
    public const int CandidateMaxSide = 640;
    public const double IdealFaceMin = 0.10, IdealFaceMax = 0.35;
    public const double SharpnessHalf = 250.0;
    const int Bins = 64;
    // A range longer than this is filled up with single scenes rather than by reading every picture of it.
    const double FillReadAllSeconds = 240;

    /// <summary>
    /// Selects up to <paramref name="countPerVideo"/> (1–4) scenes from <paramref name="videoPath"/>, each cut in the shape of
    /// the number of cells (of shape <paramref name="cellAspect"/>) nearest the video's shape, or of one cell when
    /// <paramref name="fitCells"/> is false. Never runs on the UI thread; rests between scenes while
    /// <paramref name="waitWhilePaused"/> says so.
    /// </summary>
    public static async Task<(List<AutoCoverPick> Picks, double DurationMs)> AnalyzeAsync(
        string ffmpeg,
        string? ffprobe,
        string videoPath,
        int countPerVideo,
        double cellAspect,
        bool fitCells,
        AutoFaceFinder? faces,
        IReadOnlyList<(string Name, float[] Numbers)>? named,
        Action<double>? progress,
        Func<CancellationToken, Task>? waitWhilePaused,
        CancellationToken stop) {
        IoGuard.AssertOffUi();
        countPerVideo = Math.Clamp(countPerVideo, 1, 4);

        var facts = MediaFactsReader.Read(videoPath, ffmpeg, ffprobe);
        if (facts == null) return ([], 0);
        double durationMs = facts.DurationMs;
        var (uprightW, uprightH) = facts.Upright;
        if (uprightW <= 0 || uprightH <= 0) return ([], durationMs);
        double targetAspect = CoverShapes.Limit(CoverShapes.Cells(cellAspect, fitCells ? CoverShapes.NearestCells(cellAspect, uprightW / (double)uprightH) : 1));

        var mp = MathParams.Current;
        double rStart = Math.Clamp(mp.AutoRangeStart, 0, 40) / 100.0;
        double rEnd = Math.Max(rStart + 0.05, Math.Clamp(mp.AutoRangeEnd, 60, 100) / 100.0);
        bool shortVideo = durationMs < 2000;
        double fromMs = shortVideo ? 0 : durationMs * rStart, toMs = shortVideo ? Math.Max(durationMs, 1) : durationMs * rEnd;

        async Task Rest() {
            stop.ThrowIfCancellationRequested();
            if (waitWhilePaused != null) await waitWhilePaused(stop).ConfigureAwait(false);
        }

        var looks = new Looks(ffmpeg, videoPath, faces, targetAspect, mp);
        List<Candidate>? candidates = null;
        {
            var small = ReadSmall(ffmpeg, videoPath, uprightW, uprightH, fromMs, toMs, mp, share => progress?.Invoke(0.35 * share), stop);
            await Rest().ConfigureAwait(false);
            var scenes = SplitScenes(small, fromMs, toMs, durationMs, mp);
            var kept = scenes.Where(s => !s.Blank).OrderByDescending(s => s.Share).Take(Math.Max(mp.AutoScenesScored, countPerVideo + 1)).ToList();
            if (kept.Count > 0) {
                candidates = [];
                // AutoFramesPerScene from each, more when the scenes are too few for the thumbnails asked.
                var times = new List<(Scene Scene, double Ms)>();
                for (int each = Math.Clamp(mp.AutoFramesPerScene, 1, 4); ; each++) {
                    times.Clear();
                    foreach (var scene in kept)
                        foreach (double ms in scene.Pick(each, mp.AutoBlankEntropy)) times.Add((scene, ms));
                    if (times.Count > countPerVideo || each >= Math.Max(4, countPerVideo + 1) || each >= kept.Max(s => s.Pictures.Count)) break;
                }
                for (int i = 0; i < times.Count; i++) {
                    await Rest().ConfigureAwait(false);
                    if (looks.Look(times[i].Ms, times[i].Scene, stop) is { } one) candidates.Add(one);
                    progress?.Invoke(0.35 + 0.45 * (i + 1) / times.Count);
                }
            }
        }

        List<Candidate> chosen;
        if (candidates is { Count: > 0 }) {
            MarkLead(candidates, named, mp);
            foreach (var c in candidates) c.Final = (c.Base + (c.HasLead ? mp.AutoLeadBonus : 0)) * Math.Pow(Math.Max(c.Scene!.Share, 1e-6), mp.AutoSceneAlpha);
            chosen = Different(candidates, countPerVideo, mp.AutoMmrLambda, toMs - fromMs);
        } else {
            // Back to the evenly spaced scenes: as many sections as thumbnails, the best of a few scenes in each.
            chosen = [];
            int segments = shortVideo ? 1 : countPerVideo;
            int perSegment = shortVideo ? 1 : segments == 1 ? 7 : 4;
            int done = 0;
            var even = new List<Candidate>();
            for (int seg = 0; seg < segments; seg++) {
                double segStart = shortVideo ? 0 : durationMs * (rStart + (rEnd - rStart) * seg / segments);
                double segEnd = shortVideo ? durationMs : durationMs * (rStart + (rEnd - rStart) * (seg + 1) / segments);
                var inSegment = new List<Candidate>();
                for (int c = 0; c < perSegment; c++) {
                    await Rest().ConfigureAwait(false);
                    double ms = shortVideo ? 0 : segStart + (segEnd - segStart) * (c + 0.5) / perSegment;
                    if (looks.Look(ms, null, stop) is { } one) inSegment.Add(one);
                    progress?.Invoke(0.80 * ++done / (segments * perSegment));
                }
                even.AddRange(inSegment);
                if (inSegment.Count > 0) chosen.Add(inSegment.MaxBy(x => x.Base)!);
            }
            MarkLead(even, named, mp);
            foreach (var c in even) c.Final = c.Base;
        }

        var picks = new List<AutoCoverPick>(chosen.Count);
        foreach (var c in chosen.OrderBy(c => c.Ms)) {
            await Rest().ConfigureAwait(false);
            var crop = looks.Cut(c, durationMs, stop);
            picks.Add(new AutoCoverPick(c.Ms, crop, c.Final, c.Faces.Count > 0));
        }
        return (picks, durationMs);
    }

    // ----- the small pictures -----

    /// <summary>One small picture: when it is (ms from the start of the video), its 64-bin color distribution and how evenly the
    /// colors are spread (H, 0–6).</summary>
    sealed record Small(double Ms, float[] Hist, double Entropy);

    /// <summary>The keyframes of the range, small, in one reading: thinned evenly to at most AutoKeyMax, filled up with
    /// evenly spread scenes when there are fewer than AutoKeyMin.</summary>
    static List<Small> ReadSmall(string ffmpeg, string path, int uprightW, int uprightH, double fromMs, double toMs, MathValues mp,
        Action<double> share, CancellationToken stop) {
        int w = Math.Clamp(mp.AutoKeyWidth, 32, 640) / 2 * 2;
        int h = Math.Clamp((int)Math.Round(w * (double)uprightH / uprightW / 2) * 2, 2, 4 * w);
        double from = fromMs / 1000, length = Math.Max(0.04, (toMs - fromMs) / 1000);
        int most = Math.Max(2, mp.AutoKeyMax), fewest = Math.Clamp(mp.AutoKeyMin, 2, most);
        string range = "-ss " + Num(from) + " -t " + Num(length) + " -i " + Ffmpeg.Quote(path) + " -an -sn -dn -map 0:V:0 ";
        string output = " -fps_mode passthrough -f rawvideo -pix_fmt rgb24 pipe:1";

        // Keyframes only: the decoder skips every other picture (and the reader their data, where the file kind allows it).
        var found = Run(ffmpeg, "-hide_banner -nostats -v info -nostdin -discard nokey -skip_frame nokey " + range +
            "-vf \"select='isnan(prev_selected_t)+gte(t-prev_selected_t," + Num(length / most) + ")',scale=" + w + ":" + h + ":flags=area,showinfo\"" + output,
            w, h, fromMs, length, x => share(0.6 * x), stop);
        if (found.Count >= fewest) { share(1); return found; }

        var more = new List<Small>();
        if (length <= FillReadAllSeconds) {
            // Every picture of the range is read, and one taken every length ÷ AutoKeyMin seconds.
            // Pictures no other picture is made from are not even put together (-skip_frame noref).
            more = Run(ffmpeg, "-hide_banner -nostats -v info -nostdin -skip_frame noref " + range +
                "-vf \"select='isnan(prev_selected_t)+gte(t-prev_selected_t," + Num(length / fewest) + ")',scale=" + w + ":" + h + ":flags=area,showinfo\"" + output,
                w, h, fromMs, length, x => share(0.6 + 0.4 * x), stop);
        } else {
            // A long range with few keyframes: one scene at each of the evenly spread moments.
            for (int i = 0; i < fewest; i++) {
                stop.ThrowIfCancellationRequested();
                double at = from + length * (i + 0.5) / fewest;
                var one = Run(ffmpeg, "-hide_banner -nostats -v info -nostdin -ss " + Num(at) + " -i " + Ffmpeg.Quote(path) + " -an -sn -dn -map 0:V:0 -frames:v 1 " +
                    "-vf \"scale=" + w + ":" + h + ":flags=area,showinfo\"" + output, w, h, at * 1000, 0, null, stop);
                more.AddRange(one);
                share(0.6 + 0.4 * (i + 1) / fewest);
            }
        }
        var all = found.Concat(more).OrderBy(s => s.Ms).ToList();
        var joined = new List<Small>(all.Count);
        foreach (var s in all) if (joined.Count == 0 || s.Ms - joined[^1].Ms > 1) joined.Add(s);
        share(1);
        return joined;
    }

    // Runs FFmpeg once and turns each raw picture it writes into a Small; showinfo tells each one's time from the start of the reading.
    static List<Small> Run(string ffmpeg, string arguments, int w, int h, double baseMs, double lengthSeconds, Action<double>? share, CancellationToken stop) {
        int size = w * h * 3;
        var hists = new List<(float[] Hist, double Entropy)>();
        var times = new List<double>();
        try {
            var buffer = new byte[size];
            Ffmpeg.Read(ffmpeg, arguments, stop, output => {
                while (true) {
                    if (output.ReadAtLeast(buffer, size, throwOnEndOfStream: false) < size) return;
                    hists.Add(Histogram(buffer));
                    stop.ThrowIfCancellationRequested();
                }
            }, quiet: true, said: line => {
                if (Seconds(line) is not { } t) return;
                lock (times) times.Add(t);
                if (lengthSeconds > 0 && !double.IsNaN(t)) share?.Invoke(Math.Clamp(t / lengthSeconds, 0, 1));
            });
        } catch (Exception problem) when (problem is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
        }
        var result = new List<Small>();
        lock (times) {
            for (int i = 0; i < Math.Min(hists.Count, times.Count); i++)
                if (!double.IsNaN(times[i])) result.Add(new Small(baseMs + times[i] * 1000, hists[i].Hist, hists[i].Entropy));
        }
        return result;
    }

    // The time showinfo gives a picture ("... n: 12 pts: 1234 pts_time:4.8 ..."); NaN when it has none, null for other lines.
    static double? Seconds(string line) {
        int at = line.IndexOf("pts_time:", StringComparison.Ordinal);
        if (at < 0 || !line.Contains(" n:", StringComparison.Ordinal)) return null;
        int start = at + "pts_time:".Length, end = start;
        while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
        return double.TryParse(line.AsSpan(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ? t : double.NaN;
    }

    static string Num(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>The 64-bin color distribution of a picture (4 steps each of red, green and blue) and H = −Σ p·log₂ p.</summary>
    static (float[] Hist, double Entropy) Histogram(byte[] rgb) {
        var counts = new int[Bins];
        int n = rgb.Length / 3;
        for (int p = 0; p < rgb.Length - 2; p += 3) counts[(rgb[p] >> 6) << 4 | (rgb[p + 1] >> 6) << 2 | rgb[p + 2] >> 6]++;
        var hist = new float[Bins];
        for (int k = 0; k < Bins; k++) hist[k] = n > 0 ? counts[k] / (float)n : 0;
        return (hist, Entropy(hist));
    }

    static double Entropy(float[] hist) {
        double h = 0;
        foreach (float p in hist) if (p > 0) h -= p * Math.Log2(p);
        return h;
    }

    /// <summary>How different two color distributions are: d = ½ Σ |h₁[k] − h₀[k]| (0 the same – 1 nothing alike).</summary>
    public static double Difference(float[] a, float[] b) {
        double d = 0;
        for (int k = 0; k < Bins; k++) d += Math.Abs(a[k] - b[k]);
        return d / 2;
    }

    // ----- scenes -----

    sealed class Scene {
        public required double StartMs, EndMs;
        public readonly List<Small> Pictures = [];
        public float[] Hist = new float[Bins];
        /// <summary>w = the scene's length ÷ the video's length.</summary>
        public double Share;
        public double Entropy;
        public bool Blank;

        /// <summary>Up to <paramref name="count"/> moments spread evenly over the scene, at its own pictures (keyframes are quick
        /// to read again), leaving out blank pictures (a fade inside a scene).</summary>
        public IEnumerable<double> Pick(int count, double blankBelow) {
            var usable = Pictures.Where(p => p.Entropy >= blankBelow).ToList();
            if (usable.Count == 0) usable = Pictures;
            var taken = new HashSet<int>();
            for (int j = 0; j < count; j++) {
                int i = Math.Clamp((int)((j + 0.5) * usable.Count / count), 0, usable.Count - 1);
                if (taken.Add(i)) yield return usable[i].Ms;
            }
        }
    }

    /// <summary>A new scene starts where the color distributions of two pictures in a row differ by more than AutoSceneCut. The cut
    /// is put halfway between them. A scene whose colors spread less than AutoBlankEntropy is blank.</summary>
    static List<Scene> SplitScenes(List<Small> small, double fromMs, double toMs, double durationMs, MathValues mp) {
        var scenes = new List<Scene>();
        for (int i = 0; i < small.Count; i++) {
            if (i == 0 || Difference(small[i - 1].Hist, small[i].Hist) > mp.AutoSceneCut) {
                double start = i == 0 ? fromMs : (small[i - 1].Ms + small[i].Ms) / 2;
                if (scenes.Count > 0) scenes[^1].EndMs = start;
                scenes.Add(new Scene { StartMs = start, EndMs = toMs });
            }
            scenes[^1].Pictures.Add(small[i]);
        }
        foreach (var scene in scenes) {
            foreach (var p in scene.Pictures)
                for (int k = 0; k < Bins; k++) scene.Hist[k] += p.Hist[k] / scene.Pictures.Count;
            scene.Share = Math.Max(0, scene.EndMs - scene.StartMs) / Math.Max(1, durationMs);
            scene.Entropy = Entropy(scene.Hist);
            scene.Blank = scene.Entropy < mp.AutoBlankEntropy;
        }
        return scenes;
    }

    // ----- scoring the candidates -----

    sealed class Candidate {
        public required double Ms;
        public Scene? Scene;
        public required List<AutoFace> Faces;
        public required float[] Luma;
        public required int GridW, GridH;
        public required double FrameAspect;
        /// <summary>The color distribution of this picture, compared when several are chosen.</summary>
        public required float[] Hist;
        public double Base, Final;
        public bool HasLead;
        /// <summary>The faces of the main person in this scene (indexes into <see cref="Faces"/>).</summary>
        public readonly List<int> LeadFaces = [];
    }

    /// <summary>Reads scenes again at the larger size and scores them; cuts the chosen ones.</summary>
    sealed class Looks(string ffmpeg, string path, AutoFaceFinder? faces, double targetAspect, MathValues mp) {
        int GridWidth => Math.Clamp(mp.AutoKeyWidth, 32, 640);

        public Candidate? Look(double ms, Scene? scene, CancellationToken stop) {
            using var frame = Ffmpeg.SceneAtScaled(ffmpeg, path, ms, CandidateMaxSide, stop);
            if (frame == null || frame.Width < 3 || frame.Height < 3) return null;
            var (meanY, varLap) = MeasureLuminanceAndSharpness(frame);
            double bright = BrightnessScore(meanY), sharp = SharpnessScore(varLap);
            var found = faces?.Find(frame) ?? [];
            double bestFace = found.Count == 0 ? -1 : found.Max(FaceScore);
            var (luma, gw, gh) = Grid(frame, GridWidth);
            return new Candidate {
                Ms = ms, Scene = scene, Faces = found, Luma = luma, GridW = gw, GridH = gh, FrameAspect = frame.Width / (double)frame.Height,
                Hist = ColorsOf(frame), Base = Combine(bestFace, sharp, bright, mp),
            };
        }

        /// <summary>Where to cut a chosen scene: the rectangle of the target shape, as large as the picture allows, at the place where
        /// s = face·F + motion·M + outline·E adds up to the most (a summed-area table gives each place's sum at once). When there is
        /// a face, only places that hold that face whole with the room above the head are looked at.</summary>
        public CropFraction Cut(Candidate c, double durationMs, CancellationToken stop) {
            int gw = c.GridW, gh = c.GridH;
            // The rectangle: as large as fits, so it slides along one side only.
            double fa = c.FrameAspect, cw = Math.Min(1, targetAspect / fa), ch = Math.Min(1, fa / targetAspect);
            bool across = cw < 1;
            int length = across ? gw : gh, rect = Math.Clamp((int)Math.Round((across ? cw : ch) * length), 1, length);
            int last = length - rect;

            // The face that has to stay whole: the main person's, else the best.
            int lo = 0, hi = last;
            if (MainFace(c) is { } face) {
                double margin = mp.AutoHeadMargin;
                double a0 = across ? face.X : Math.Max(0, face.Y - margin * face.H), a1 = across ? face.X + face.W : face.Y + face.H;
                int need0 = (int)Math.Floor(Math.Clamp(a0, 0, 1) * length), need1 = (int)Math.Ceiling(Math.Clamp(a1, 0, 1) * length);
                int from = Math.Max(0, need1 - rect), to = Math.Min(last, need0);
                if (from <= to) { lo = from; hi = to; }
                else { lo = hi = Math.Clamp((int)Math.Round((need0 + need1) / 2.0 - rect / 2.0), 0, last); }
            }
            CropFraction At(int position) {
                double offset = last <= 0 ? 0 : position / (double)last * (across ? 1 - cw : 1 - ch);
                return across ? new CropFraction(offset, 0, cw, 1) : new CropFraction(0, offset, 1, ch);
            }
            if (lo == hi) return At(lo);

            var s = new double[gw * gh];
            // F: 1 inside each face.
            if (mp.AutoSalFace > 0)
                foreach (var f in c.Faces) {
                    int x0 = Math.Clamp((int)Math.Floor(f.X * gw), 0, gw), x1 = Math.Clamp((int)Math.Ceiling((f.X + f.W) * gw), 0, gw);
                    int y0 = Math.Clamp((int)Math.Floor(f.Y * gh), 0, gh), y1 = Math.Clamp((int)Math.Ceiling((f.Y + f.H) * gh), 0, gh);
                    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) s[y * gw + x] = mp.AutoSalFace;
                }
            // M: how much each place changed AutoMotionGapMs later (going back instead at the very end), as parts of the most.
            if (mp.AutoSalMotion > 0) {
                double gap = Math.Max(1, mp.AutoMotionGapMs), at = c.Ms + gap <= durationMs - 1 || durationMs <= 0 ? c.Ms + gap : Math.Max(0, c.Ms - gap);
                using var later = Ffmpeg.SceneAtScaled(ffmpeg, path, at, CandidateMaxSide, stop);
                if (later != null && later.Width >= 3 && later.Height >= 3) {
                    var (other, ow, oh) = Grid(later, gw);
                    if (ow == gw && oh == gh) {
                        float most = 0;
                        var moved = new float[gw * gh];
                        for (int i = 0; i < moved.Length; i++) { moved[i] = Math.Abs(c.Luma[i] - other[i]); most = Math.Max(most, moved[i]); }
                        // Below a few steps of brightness it is noise, not motion.
                        if (most >= 4) for (int i = 0; i < moved.Length; i++) s[i] += mp.AutoSalMotion * moved[i] / most;
                    }
                }
            }
            // E: how sharply the brightness changes at each place, as parts of the most.
            if (mp.AutoSalEdge > 0) {
                var edge = new float[gw * gh];
                float most = 0;
                for (int y = 1; y < gh - 1; y++)
                    for (int x = 1; x < gw - 1; x++) {
                        int i = y * gw + x;
                        float dx = c.Luma[i + 1] - c.Luma[i - 1], dy = c.Luma[i + gw] - c.Luma[i - gw];
                        edge[i] = MathF.Sqrt(dx * dx + dy * dy);
                        most = Math.Max(most, edge[i]);
                    }
                if (most > 0) for (int i = 0; i < edge.Length; i++) s[i] += mp.AutoSalEdge * edge[i] / most;
            }

            // The rectangle spans one entire axis. Preserve row-wise addition order
            // but retain only the final row or column of the summed-area table.
            var sums = new double[length + 1];
            for (int y = 0; y < gh; y++) {
                double row = 0;
                for (int x = 0; x < gw; x++) {
                    row += s[y * gw + x];
                    if (across) sums[x + 1] += row;
                }
                if (!across) sums[y + 1] = sums[y] + row;
            }
            int best = lo;
            double bestSum = double.MinValue, middle = last / 2.0;
            for (int at = lo; at <= hi; at++) {
                double sum = sums[at + rect] - sums[at];
                // Equal sums (a plain picture): the place nearer the middle.
                if (sum > bestSum + 1e-9 || Math.Abs(sum - bestSum) <= 1e-9 && Math.Abs(at - middle) < Math.Abs(best - middle)) { best = at; bestSum = sum; }
            }
            return At(best);
        }
    }

    static AutoFace? MainFace(Candidate c) {
        if (c.Faces.Count == 0) return null;
        if (c.LeadFaces.Count > 0) return c.LeadFaces.Select(i => c.Faces[i]).MaxBy(FaceScore);
        return c.Faces.MaxBy(FaceScore);
    }

    /// <summary>A face's score: conf × (0.40 + 0.60 × sizeFit) × (0.40 + 0.60 × f), f = how straight it looks.</summary>
    static double FaceScore(AutoFace f) => f.Score * (0.40 + 0.60 * FaceSizeFit(f.H)) * (0.40 + 0.60 * Math.Clamp(f.Frontal, 0, 1));

    /// <summary>The scene's own score (faces, sharpness, brightness); <paramref name="faceScore"/> below 0: no face.</summary>
    static double Combine(double faceScore, double sharp, double bright, MathValues mp) {
        double wFace = mp.AutoWeightFace, wSharp = mp.AutoWeightSharp, wBright = mp.AutoWeightBright;
        double raw;
        if (faceScore >= 0) {
            double wSum = wFace + wSharp + wBright;
            raw = wSum > 1e-6
                ? (wFace * faceScore + wSharp * sharp + wBright * bright) / wSum
                : 0.55 * faceScore + 0.30 * sharp + 0.15 * bright;
        } else {
            bool defaultNoFace = Math.Abs(wSharp - 0.30) < 1e-6 && Math.Abs(wBright - 0.15) < 1e-6;
            double sbSum = wSharp + wBright;
            raw = defaultNoFace || sbSum <= 1e-6
                ? 0.65 * sharp + 0.35 * bright
                : (wSharp * sharp + wBright * bright) / sbSum;
        }
        return raw * (0.30 + 0.70 * bright);
    }

    /// <summary>
    /// Finds the main person: a person named in the face records who is in the most scenes; when none of them is, the person
    /// (faces alike by at least FaceLikeness, grouped with SFace) seen in the most scenes, two at least. Marks the scenes with
    /// that person.
    /// </summary>
    static void MarkLead(List<Candidate> candidates, IReadOnlyList<(string Name, float[] Numbers)>? named, MathValues mp) {
        double like = mp.FaceLikeness;
        var faces = new List<(int Candidate, int Face, float[] Numbers)>();
        for (int c = 0; c < candidates.Count; c++)
            for (int f = 0; f < candidates[c].Faces.Count; f++)
                if (candidates[c].Faces[f].Numbers is { } numbers) faces.Add((c, f, numbers));
        if (faces.Count == 0) return;

        List<(int Candidate, int Face)>? lead = null;
        if (named is { Count: > 0 }) {
            var byName = new Dictionary<int, List<(int Candidate, int Face)>>();
            foreach (var (c, f, numbers) in faces) {
                int who = -1;
                double closest = like;
                for (int p = 0; p < named.Count; p++) {
                    double alike = FaceNumbers.Like(numbers, named[p].Numbers);
                    if (alike >= closest) { closest = alike; who = p; }
                }
                if (who < 0) continue;
                if (!byName.TryGetValue(who, out var list)) byName[who] = list = [];
                list.Add((c, f));
            }
            if (byName.Count > 0) lead = byName.Values.MaxBy(list => list.Select(x => x.Candidate).Distinct().Count());
        }
        if (lead == null) {
            // Greedy grouping: each face joins the group whose average it is most alike, when alike enough; else it starts one.
            var groups = new List<(double[] Sum, List<(int Candidate, int Face)> Members)>();
            foreach (var (c, f, numbers) in faces.OrderByDescending(x => candidates[x.Candidate].Faces[x.Face].Score)) {
                int join = -1;
                double closest = like;
                for (int g = 0; g < groups.Count; g++) {
                    double alike = Alike(numbers, groups[g].Sum);
                    if (alike >= closest) { closest = alike; join = g; }
                }
                if (join < 0) { groups.Add((new double[FaceNumbers.PerFace], [])); join = groups.Count - 1; }
                for (int i = 0; i < FaceNumbers.PerFace; i++) groups[join].Sum[i] += numbers[i];
                groups[join].Members.Add((c, f));
            }
            var most = groups.MaxBy(g => g.Members.Select(x => x.Candidate).Distinct().Count());
            if (most.Members != null && most.Members.Select(x => x.Candidate).Distinct().Count() >= 2) lead = most.Members;
        }
        if (lead == null) return;
        foreach (var (c, f) in lead) {
            candidates[c].HasLead = true;
            candidates[c].LeadFaces.Add(f);
        }
    }

    // Cosine of a face's numbers (length 1) and a group's sum.
    static double Alike(float[] numbers, double[] sum) {
        double dot = 0, length = 0;
        for (int i = 0; i < FaceNumbers.PerFace; i++) { dot += numbers[i] * sum[i]; length += sum[i] * sum[i]; }
        return length > 0 ? dot / Math.Sqrt(length) : 0;
    }

    /// <summary>
    /// Chooses <paramref name="count"/> scenes that are good and not alike (maximal marginal relevance): each next one has the
    /// highest score − λ × max over the chosen (1 − d), the scores made parts of the highest (it is 1).
    /// d is the larger of the two pictures' color difference and their distance in time as a part of the searched range, so
    /// a video that is one long shot still gets moments far apart instead of two pictures side by side.
    /// </summary>
    static List<Candidate> Different(List<Candidate> candidates, int count, double lambda, double rangeMs) {
        double top = candidates.Max(c => c.Final);
        double Relevance(Candidate c) => top > 0 ? c.Final / top : 0;
        var chosen = new List<Candidate>();
        var left = new List<Candidate>(candidates);
        while (chosen.Count < count && left.Count > 0) {
            Candidate? best = null;
            double bestValue = double.MinValue;
            foreach (var c in left) {
                double alike = 0;
                foreach (var d in chosen) alike = Math.Max(alike, 1 - Apart(c, d, rangeMs));
                double value = Relevance(c) - (chosen.Count == 0 ? 0 : lambda * alike);
                if (value > bestValue) { bestValue = value; best = c; }
            }
            chosen.Add(best!);
            left.Remove(best!);
        }
        return chosen;
    }

    /// <summary>d between two candidates: the larger of their color difference and their time apart ÷ the searched range (0–1).</summary>
    static double Apart(Candidate a, Candidate b, double rangeMs) {
        double time = rangeMs > 0 ? Math.Min(1, Math.Abs(a.Ms - b.Ms) / rangeMs) : 0;
        return Math.Max(Difference(a.Hist, b.Hist), time);
    }

    // ----- measuring pictures -----

    /// <summary>The brightness of a picture shrunk to <paramref name="width"/> across (each small pixel the average of those it covers).</summary>
    static (float[] Luma, int W, int H) Grid(SKBitmap bitmap, int width) {
        int w = bitmap.Width, h = bitmap.Height;
        int gw = Math.Clamp(width, 2, w), gh = Math.Clamp((int)Math.Round(gw * (double)h / w), 2, h);
        var luma = new float[gw * gh];
        var span = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        for (int y = 0; y < gh; y++) {
            int y0 = (int)((long)y * h / gh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / gh));
            for (int x = 0; x < gw; x++) {
                int x0 = (int)((long)x * w / gw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / gw));
                double sum = 0;
                for (int yy = y0; yy < y1; yy++) {
                    int p = yy * rowBytes + x0 * 4;
                    for (int xx = x0; xx < x1; xx++, p += 4) sum += 0.114 * span[p] + 0.587 * span[p + 1] + 0.299 * span[p + 2];
                }
                luma[y * gw + x] = (float)(sum / ((y1 - y0) * (x1 - x0)));
            }
        }
        return (luma, gw, gh);
    }

    // The color distribution of a picture read for the evenly spaced scenes (which have no small picture of their own).
    static float[] ColorsOf(SKBitmap bitmap) {
        var counts = new int[Bins];
        var span = bitmap.GetPixelSpan();
        int n = 0;
        int step = Math.Max(1, Math.Max(bitmap.Width, bitmap.Height) / 160);
        for (int y = 0; y < bitmap.Height; y += step)
            for (int x = 0, p = y * bitmap.RowBytes; x < bitmap.Width; x += step, p += 4 * step) {
                counts[(span[p + 2] >> 6) << 4 | (span[p + 1] >> 6) << 2 | span[p] >> 6]++;
                n++;
            }
        var hist = new float[Bins];
        for (int k = 0; k < Bins; k++) hist[k] = n > 0 ? counts[k] / (float)n : 0;
        return hist;
    }

    /// <summary>Brightness suitability (0..1): penalizes very dark (&lt;25) and blown-out (&gt;235) frames.</summary>
    public static double BrightnessScore(double meanY) {
        if (meanY < 25.0) return Math.Max(0.0, meanY / 25.0) * 0.2;
        if (meanY < 40.0) return 0.2 + 0.8 * (meanY - 25.0) / 15.0;
        if (meanY <= 215.0) return 1.0;
        if (meanY <= 235.0) return 0.2 + 0.8 * (235.0 - meanY) / 20.0;
        return Math.Max(0.0, (255.0 - meanY) / 20.0) * 0.2;
    }

    /// <summary>Sharpness score (0..1) from Laplacian variance: varLap / (varLap + 250).</summary>
    public static double SharpnessScore(double varLap) => varLap <= 0 ? 0 : varLap / (varLap + SharpnessHalf);

    /// <summary>Upper-body &amp; outfit suitability of face height ratio r = faceH / imgH (best in 0.10–0.35).</summary>
    public static double FaceSizeFit(double r) {
        if (r >= IdealFaceMin && r <= IdealFaceMax) return 1.0;
        if (r < IdealFaceMin) return Math.Clamp(r / IdealFaceMin, 0.1, 1.0);
        return Math.Clamp(1.0 - (r - IdealFaceMax) / 0.45, 0.2, 1.0);
    }

    /// <summary>Computes mean luminance (0..255) and discrete Laplacian variance on an upright BGRA8888 bitmap.</summary>
    static (double MeanY, double VarLap) MeasureLuminanceAndSharpness(SKBitmap bitmap) {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 3 || h < 3 || bitmap.ColorType != SKColorType.Bgra8888) return (128, 0);

        // Downsample stride for speed while keeping accurate edge detail.
        int step = Math.Max(1, Math.Max(w, h) / 320);
        int gw = w / step, gh = h / step;
        if (gw < 3 || gh < 3) return (128, 0);

        var lum = new float[gw * gh];
        var span = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        double sumY = 0;

        for (int gy = 0; gy < gh; gy++) {
            int rowStart = (gy * step) * rowBytes;
            int dstRow = gy * gw;
            for (int gx = 0; gx < gw; gx++) {
                int p = rowStart + (gx * step) * 4;
                float y = 0.114f * span[p] + 0.587f * span[p + 1] + 0.299f * span[p + 2];
                lum[dstRow + gx] = y;
                sumY += y;
            }
        }
        double meanY = sumY / (gw * gh);

        double sumLap = 0, sumLapSq = 0;
        int count = 0;
        for (int gy = 1; gy < gh - 1; gy++) {
            int r = gy * gw;
            for (int gx = 1; gx < gw - 1; gx++) {
                double lap = 4.0 * lum[r + gx] - lum[r + gx - 1] - lum[r + gx + 1] - lum[r - gw + gx] - lum[r + gw + gx];
                sumLap += lap;
                sumLapSq += lap * lap;
                count++;
            }
        }
        if (count == 0) return (meanY, 0);
        double meanLap = sumLap / count;
        double varLap = Math.Max(0.0, sumLapSq / count - meanLap * meanLap);
        return (meanY, varLap);
    }
}
