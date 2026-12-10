using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media.Ai;

/// <summary>One face found in a picture: where it is (as parts of the picture's width and height) and the 128 numbers that
/// describe it (length 1).</summary>
public sealed record FoundFace(float X, float Y, float W, float H, float Score, float[] Vector) {
    /// <summary>How much the face looks straight ahead (1: straight, 0: from the side): 1 − |nose x − middle of the eyes x| ÷
    /// the eyes' distance, from the detector's points, never below 0. Only known where the face was just found here (1 when not).</summary>
    public float Frontal { get; init; } = 1;
}

/// <summary>A detected face box (normalized 0..1 coordinates and YuNet confidence score) without SFace recognition.</summary>
public readonly record struct DetectedFace(float X, float Y, float W, float H, float Score);

/// <summary>
/// Lightweight YuNet-only face detector reusing the bundled ONNX model (<c>face_detection_yunet_2023mar.onnx</c>)
/// without loading SFace. Used for offline automatic thumbnail scene scoring and upper-body framing.
/// </summary>
public sealed class YuNetDetector : IDisposable {
    const string DetectorFile = "face_detection_yunet_2023mar.onnx", RuntimeFile = "onnxruntime.dll";
    const int Side = 640;
    const float MinScore = 0.65f, Overlap = 0.3f;
    const int MinFace = 16;
    static readonly string[] DetectorOutputs = ["cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32", "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32"];

    readonly OnnxSession detector;
    readonly float[] input = new float[3 * Side * Side];
    byte[] pixels = [];

    public static bool Available(string? folder = null) {
        IoGuard.AssertOffUi();
        folder ??= FaceEngine.DefaultFolder;
        return File.Exists(Path.Combine(folder, RuntimeFile)) && File.Exists(Path.Combine(folder, DetectorFile));
    }

    public YuNetDetector(string? folder = null, int threads = 2) {
        folder ??= FaceEngine.DefaultFolder;
        detector = new OnnxSession(Path.Combine(folder, RuntimeFile), Path.Combine(folder, DetectorFile), threads, gpu: false);
    }

    public void Dispose() => detector.Dispose();

    public List<DetectedFace> Detect(SKBitmap bitmap) {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 1 || h < 1 || (long)w * h > 120000000 || bitmap.ColorType != SKColorType.Bgra8888) return [];
        if (pixels.Length < w * 3 * h) pixels = new byte[w * 3 * h];
        for (int y = 0, to = 0; y < h; y++) {
            var row = bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes, w * 4);
            for (int x = 0; x < row.Length; x += 4, to += 3) { pixels[to] = row[x]; pixels[to + 1] = row[x + 1]; pixels[to + 2] = row[x + 2]; }
        }
        double scale = Math.Min(1.0, (double)Side / Math.Max(w, h));
        int sw = Math.Max(1, (int)Math.Round(w * scale)), sh = Math.Max(1, (int)Math.Round(h * scale));
        Array.Clear(input);
        Shrink(pixels, w, h, sw, sh);
        float[][] o = detector.RunAll("input", DetectorOutputs, input, [1, 3, Side, Side]);
        float kx = (float)w / sw, ky = (float)h / sh;
        var rows = new List<(float X, float Y, float W, float H, float Score)>();
        for (int s = 0; s < 3; s++) {
            int stride = 8 << s, cols = Side / stride, lines = Side / stride;
            float[] cls = o[s], obj = o[3 + s], box = o[6 + s];
            for (int r = 0; r < lines; r++)
                for (int c = 0; c < cols; c++) {
                    int i = r * cols + c;
                    float score = (float)Math.Sqrt(Clamp(cls[i]) * Clamp(obj[i]));
                    if (score < MinScore) continue;
                    float cx = (c + box[i * 4]) * stride, cy = (r + box[i * 4 + 1]) * stride;
                    float bw = (float)Math.Exp(box[i * 4 + 2]) * stride, bh = (float)Math.Exp(box[i * 4 + 3]) * stride;
                    float fx = (cx - bw / 2) * kx, fy = (cy - bh / 2) * ky, fw = bw * kx, fh = bh * ky;
                    if (Math.Min(fw, fh) < MinFace) continue;
                    rows.Add((fx, fy, fw, fh, score));
                }
        }
        rows.Sort((a, b) => b.Score.CompareTo(a.Score));
        var kept = new List<(float X, float Y, float W, float H, float Score)>();
        foreach (var row in rows) {
            bool again = false;
            foreach (var k in kept) if (Shared(row, k) > Overlap) { again = true; break; }
            if (!again) kept.Add(row);
        }
        var result = new List<DetectedFace>(kept.Count);
        foreach (var k in kept)
            result.Add(new DetectedFace(k.X / w, k.Y / h, k.W / w, k.H / h, k.Score));
        return result;
    }

    static float Clamp(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    static float Shared((float X, float Y, float W, float H, float Score) a, (float X, float Y, float W, float H, float Score) b) {
        float x1 = Math.Max(a.X, b.X), y1 = Math.Max(a.Y, b.Y), x2 = Math.Min(a.X + a.W, b.X + b.W), y2 = Math.Min(a.Y + a.H, b.Y + b.H);
        float inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1), union = a.W * a.H + b.W * b.H - inter;
        return union <= 0 ? 0 : inter / union;
    }

    void Shrink(byte[] bgr, int w, int h, int sw, int sh) {
        const int plane = Side * Side;
        for (int y = 0; y < sh; y++) {
            int y0 = (int)((long)y * h / sh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / sh));
            for (int x = 0; x < sw; x++) {
                int x0 = (int)((long)x * w / sw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / sw));
                long b = 0, g = 0, r = 0;
                for (int yy = y0; yy < y1; yy++) {
                    int p = (yy * w + x0) * 3;
                    for (int xx = x0; xx < x1; xx++, p += 3) { b += bgr[p]; g += bgr[p + 1]; r += bgr[p + 2]; }
                }
                int count = (y1 - y0) * (x1 - x0), d = y * Side + x;
                input[d] = (float)b / count; input[plane + d] = (float)g / count; input[2 * plane + d] = (float)r / count;
            }
        }
    }
}

/// <summary>
/// Finds faces (YuNet) and turns each into 128 numbers (SFace). The old app's FaceEngine, its numbers and rules unchanged:
/// the detector's 640 x 640 input with the picture in its top left corner, a face from a score of 0.8, boxes that share
/// more than 0.3 are one face, faces under 24 pixels are left out, the five points turned onto the 112 x 112 face the
/// recognizer expects. Runs in a copy of this program (<see cref="FaceChild"/>). Pictures never leave the computer.
/// </summary>
public sealed class FaceEngine : IDisposable {
    const string DetectorFile = "face_detection_yunet_2023mar.onnx", RecognizerFile = "face_recognition_sface_2021dec.onnx", RuntimeFile = "onnxruntime.dll";
    const int Side = 640;               // the detector's fixed input
    static float MinScore => (float)MathParams.Current.FaceMinScore;
    static float Overlap => (float)MathParams.Current.FaceOverlap;
    static int MinFace => MathParams.Current.FaceMinPx;
    public const int Numbers = 128;
    static readonly string[] DetectorOutputs = ["cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32", "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32"];
    static readonly string[] RecognizerOutputs = ["fc1"];
    // Where the eyes, nose and mouth corners sit in the 112 x 112 face the recognizer expects.
    static readonly float[] Mark = [38.2946f, 51.6963f, 73.5318f, 51.5014f, 56.0252f, 71.7366f, 41.5493f, 92.3655f, 70.7299f, 92.2041f];

    readonly OnnxSession detector, recognizer;
    readonly float[] input = new float[3 * Side * Side], face = new float[3 * 112 * 112];
    byte[] pixels = [];

    /// <summary>The folder beside the program that holds the two models and onnxruntime.dll.</summary>
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "ai");

    public static bool Available(string folder) {
        IoGuard.AssertOffUi();
        return File.Exists(Path.Combine(folder, RuntimeFile)) && File.Exists(Path.Combine(folder, DetectorFile)) && File.Exists(Path.Combine(folder, RecognizerFile));
    }

    public FaceEngine(string folder, int threads) {
        string runtime = Path.Combine(folder, RuntimeFile);
        detector = new OnnxSession(runtime, Path.Combine(folder, DetectorFile), threads, gpu: false);
        try { recognizer = new OnnxSession(runtime, Path.Combine(folder, RecognizerFile), threads, gpu: false); }
        catch { detector.Dispose(); throw; }
    }

    public void Dispose() {
        detector.Dispose();
        recognizer.Dispose();
    }

    /// <summary>The faces of a saved picture (a thumbnail's file or a tile's); null when it can't be read. Of a thumbnail that
    /// was saved with black around its picture, only the picture is looked at.</summary>
    public List<FoundFace>? FindIn(string file, CoverTrim? trim) {
        using var bitmap = TileSupply<object>.ReadSaved(file, 0, trim);
        return bitmap == null ? null : Find(bitmap);
    }

    public List<FoundFace> Find(SKBitmap bitmap) {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 1 || h < 1 || (long)w * h > 120000000) throw new InvalidDataException("picture size");
        if (bitmap.ColorType != SKColorType.Bgra8888) throw new InvalidDataException("picture kind");
        if (pixels.Length < w * 3 * h) pixels = new byte[w * 3 * h];
        for (int y = 0, to = 0; y < h; y++) {
            var row = bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes, w * 4);
            for (int x = 0; x < row.Length; x += 4, to += 3) { pixels[to] = row[x]; pixels[to + 1] = row[x + 1]; pixels[to + 2] = row[x + 2]; }
        }
        return Find(pixels, w, h);
    }

    /// <summary>The same for plain pixels (blue, green, red, with no gaps between the rows).</summary>
    public List<FoundFace> Find(byte[] bgr, int w, int h) {
        var found = new List<FoundFace>();
        foreach (float[] row in Detect(bgr, w, h)) {
            if (Math.Min(row[2], row[3]) < MinFace) continue;
            if (Describe(bgr, w, h, row) is not { } vector) continue;
            found.Add(new FoundFace(row[0] / w, row[1] / h, row[2] / w, row[3] / h, row[14], vector) { Frontal = Frontal(row) });
        }
        return found;
    }

    // Rows of 15 numbers in the picture's pixels: x, y, width, height, five points (x, y each), score.
    List<float[]> Detect(byte[] bgr, int w, int h) {
        double scale = Math.Min(1.0, (double)Side / Math.Max(w, h));
        int sw = Math.Max(1, (int)Math.Round(w * scale)), sh = Math.Max(1, (int)Math.Round(h * scale));
        Array.Clear(input);
        Shrink(bgr, w, h, sw, sh);
        float[][] o = detector.RunAll("input", DetectorOutputs, input, [1, 3, Side, Side]);
        float kx = (float)w / sw, ky = (float)h / sh;
        var rows = new List<float[]>();
        for (int s = 0; s < 3; s++) {
            int stride = 8 << s, cols = Side / stride, lines = Side / stride;
            float[] cls = o[s], obj = o[3 + s], box = o[6 + s], kps = o[9 + s];
            for (int r = 0; r < lines; r++)
                for (int c = 0; c < cols; c++) {
                    int i = r * cols + c;
                    float score = (float)Math.Sqrt(Clamp(cls[i]) * Clamp(obj[i]));
                    if (score < MinScore) continue;
                    float cx = (c + box[i * 4]) * stride, cy = (r + box[i * 4 + 1]) * stride;
                    float bw = (float)Math.Exp(box[i * 4 + 2]) * stride, bh = (float)Math.Exp(box[i * 4 + 3]) * stride;
                    var row = new float[15];
                    row[0] = (cx - bw / 2) * kx; row[1] = (cy - bh / 2) * ky; row[2] = bw * kx; row[3] = bh * ky;
                    for (int n = 0; n < 5; n++) {
                        row[4 + 2 * n] = (kps[i * 10 + 2 * n] + c) * stride * kx;
                        row[5 + 2 * n] = (kps[i * 10 + 2 * n + 1] + r) * stride * ky;
                    }
                    row[14] = score;
                    rows.Add(row);
                }
        }
        // Keep the best box of each face: a box that overlaps a better one is the same face again.
        rows.Sort((a, b) => b[14].CompareTo(a[14]));
        var kept = new List<float[]>();
        foreach (float[] row in rows) {
            bool again = false;
            foreach (float[] k in kept) if (Shared(row, k) > Overlap) { again = true; break; }
            if (!again) kept.Add(row);
        }
        return kept;
    }

    static float Clamp(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    // The points are the right eye, the left eye, the nose and the mouth's two corners.
    static float Frontal(float[] row) {
        float ex = (row[4] + row[6]) / 2, eyes = MathF.Sqrt((row[6] - row[4]) * (row[6] - row[4]) + (row[7] - row[5]) * (row[7] - row[5]));
        if (!(eyes > 0)) return 0;
        return Math.Clamp(1 - Math.Abs(row[8] - ex) / eyes, 0, 1);
    }

    static float Shared(float[] a, float[] b) {
        float x1 = Math.Max(a[0], b[0]), y1 = Math.Max(a[1], b[1]), x2 = Math.Min(a[0] + a[2], b[0] + b[2]), y2 = Math.Min(a[1] + a[3], b[1] + b[3]);
        float inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1), union = a[2] * a[3] + b[2] * b[3] - inter;
        return union <= 0 ? 0 : inter / union;
    }

    // Shrinks the picture into the top left corner of the detector's square (the rest stays black). Each small pixel is the
    // average of the picture's pixels it covers. Planes: blue, green, red, values 0 to 255.
    void Shrink(byte[] bgr, int w, int h, int sw, int sh) {
        const int plane = Side * Side;
        for (int y = 0; y < sh; y++) {
            int y0 = (int)((long)y * h / sh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / sh));
            for (int x = 0; x < sw; x++) {
                int x0 = (int)((long)x * w / sw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / sw));
                long b = 0, g = 0, r = 0;
                for (int yy = y0; yy < y1; yy++) {
                    int p = (yy * w + x0) * 3;
                    for (int xx = x0; xx < x1; xx++, p += 3) { b += bgr[p]; g += bgr[p + 1]; r += bgr[p + 2]; }
                }
                int count = (y1 - y0) * (x1 - x0), d = y * Side + x;
                input[d] = (float)b / count; input[plane + d] = (float)g / count; input[2 * plane + d] = (float)r / count;
            }
        }
    }

    // Turns the face upright at 112 x 112 from its five points, then asks the recognizer for its 128 numbers (length 1).
    float[]? Describe(byte[] bgr, int w, int h, float[] row) {
        // The closest turn, size and shift that moves the face's five points onto the expected places.
        double sx = 0, sy = 0, dx = 0, dy = 0;
        for (int n = 0; n < 5; n++) { sx += row[4 + 2 * n]; sy += row[5 + 2 * n]; dx += Mark[2 * n]; dy += Mark[2 * n + 1]; }
        sx /= 5; sy /= 5; dx /= 5; dy /= 5;
        double a = 0, b = 0, spread = 0;
        for (int n = 0; n < 5; n++) {
            double px = row[4 + 2 * n] - sx, py = row[5 + 2 * n] - sy, qx = Mark[2 * n] - dx, qy = Mark[2 * n + 1] - dy;
            a += px * qx + py * qy; b += px * qy - py * qx; spread += px * px + py * py;
        }
        if (spread <= 0) return null;
        a /= spread; b /= spread;
        double det = a * a + b * b;
        if (det <= 1e-12) return null;
        // Picture point for each face pixel: the reverse of x' = a x - b y + tx, y' = b x + a y + ty.
        double tx = dx - (a * sx - b * sy), ty = dy - (b * sx + a * sy);
        const int size = 112, plane = size * size;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) {
                double ux = x - tx, uy = y - ty;
                double px = (a * ux + b * uy) / det, py = (-b * ux + a * uy) / det;
                int x0 = (int)Math.Floor(px), y0 = (int)Math.Floor(py);
                double fx = px - x0, fy = py - y0;
                int d = y * size + x;
                for (int c = 0; c < 3; c++) {
                    double v = Pixel(bgr, w, h, x0, y0, c) * (1 - fx) * (1 - fy) + Pixel(bgr, w, h, x0 + 1, y0, c) * fx * (1 - fy)
                        + Pixel(bgr, w, h, x0, y0 + 1, c) * (1 - fx) * fy + Pixel(bgr, w, h, x0 + 1, y0 + 1, c) * fx * fy;
                    face[(2 - c) * plane + d] = (float)v;   // the recognizer reads red, green, blue
                }
            }
        float[] vector = recognizer.RunAll("data", RecognizerOutputs, face, [1, 3, size, size])[0];
        if (vector.Length != Numbers) return null;
        double length = 0;
        foreach (float v in vector) length += v * v;
        length = Math.Sqrt(length);
        if (length <= 0 || double.IsNaN(length) || double.IsInfinity(length)) return null;
        for (int i = 0; i < vector.Length; i++) vector[i] = (float)(vector[i] / length);
        return vector;
    }

    static int Pixel(byte[] bgr, int w, int h, int x, int y, int channel) => x < 0 || y < 0 || x >= w || y >= h ? 0 : bgr[(y * w + x) * 3 + channel];
}

/// <summary>
/// The copy of the program that looks for faces (<c>--faces &lt;folder of the models&gt;</c>). It is handed one picture at a time
/// on its standard input and answers on its standard output, so the program that started it decides picture by picture
/// whether there is to be a next one (while a video plays there is none). When that program is gone its input ends and so
/// does this: nothing is left running, and nothing was written to any disk.
/// In: "&lt;number&gt; TAB &lt;trim or -&gt; TAB &lt;file&gt;". Out: "picture &lt;number&gt; &lt;faces, -1: it could not be read&gt;", a line
/// "face x y w h score &lt;the 128 numbers&gt;" for each, "end &lt;number&gt;".
/// </summary>
public static class FaceChild {
    /// <summary>Threads inside one calculation, as in the old app: the rest of the computer stays free.</summary>
    public const int Threads = 4;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string folder) {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 64 * 1024) { NewLine = "\n" };
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        try {
            using var engine = new FaceEngine(folder, Threads);
            output.WriteLine("ready");
            output.Flush();
            while (input.ReadLine() is { } line) {
                var parts = line.Split('\t', 3);
                if (parts.Length != 3) continue;
                List<FoundFace>? faces = null;
                try { faces = engine.FindIn(parts[2], TrimOf(parts[1])); } catch (Exception problem) when (problem is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { }
                output.Write(Answer(parts[0], faces));
                output.Flush();
            }
            return 0;
        } catch (Exception problem) {
            try { Console.Error.WriteLine(problem.Message); Console.Error.Flush(); } catch (IOException) { }
            return 1;
        }
    }

    public static string Ask(int number, string file, CoverTrim? trim) => number.ToString(Inv) + "\t" +
        (trim == null ? "-" : string.Join(" ", new[] { trim.Width, trim.Height, trim.Inside.X, trim.Inside.Y, trim.Inside.Width, trim.Inside.Height }.Select(v => v.ToString("R", Inv)))) + "\t" + file;

    static CoverTrim? TrimOf(string text) {
        var p = text.Split(' ');
        return p.Length != 6 ? null : new CoverTrim((int)double.Parse(p[0], Inv), (int)double.Parse(p[1], Inv),
            new RectD(double.Parse(p[2], Inv), double.Parse(p[3], Inv), double.Parse(p[4], Inv), double.Parse(p[5], Inv)));
    }

    static string Answer(string number, List<FoundFace>? faces) {
        var text = new StringBuilder();
        text.Append("picture ").Append(number).Append(' ').Append(faces?.Count ?? -1).Append('\n');
        foreach (var f in faces ?? [])
            text.Append("face ").Append(f.X.ToString("R", Inv)).Append(' ').Append(f.Y.ToString("R", Inv)).Append(' ').Append(f.W.ToString("R", Inv)).Append(' ')
                .Append(f.H.ToString("R", Inv)).Append(' ').Append(f.Score.ToString("R", Inv)).Append(' ').Append(Convert.ToBase64String(MemoryMarshal.AsBytes<float>(f.Vector))).Append('\n');
        return text.Append("end ").Append(number).Append('\n').ToString();
    }

    /// <summary>Reads the lines back, one after another. A picture is given out only when its closing line came: a line cut
    /// short by stopping can't slip in.</summary>
    public sealed class Reader {
        int number = -1, expected;
        List<FoundFace>? faces;

        /// <returns>The picture's number, and its faces (null: it could not be read), when this line closed it.</returns>
        public (int Number, List<FoundFace>? Faces)? Take(string line) {
            var p = line.Split(' ');
            try {
                if (p[0] == "picture" && p.Length == 3) {
                    (number, expected, faces) = (int.Parse(p[1], Inv), int.Parse(p[2], Inv), []);
                } else if (p[0] == "face" && p.Length == 7 && faces != null) {
                    byte[] bytes = Convert.FromBase64String(p[6]);
                    if (bytes.Length != FaceEngine.Numbers * sizeof(float)) return Drop();
                    faces.Add(new FoundFace(float.Parse(p[1], Inv), float.Parse(p[2], Inv), float.Parse(p[3], Inv), float.Parse(p[4], Inv), float.Parse(p[5], Inv),
                        MemoryMarshal.Cast<byte, float>(bytes).ToArray()));
                } else if (p[0] == "end" && p.Length == 2) {
                    int ended = int.Parse(p[1], Inv);
                    bool whole = faces != null && ended == number && (expected < 0 || faces.Count == expected);
                    var found = expected < 0 ? null : faces;
                    Drop();
                    return whole ? (ended, found) : null;
                }
            } catch (Exception problem) when (problem is FormatException or OverflowException) { return Drop(); }
            return null;
        }

        (int, List<FoundFace>?)? Drop() {
            number = -1;
            faces = null;
            return null;
        }
    }
}
