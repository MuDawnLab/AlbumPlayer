using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Covers;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.App.Faces;

/// <summary>
/// The small pictures of faces, cut for the moment out of the pictures that are on C: (a thumbnail's, or a tile's) and kept in
/// memory only, as long as the window is open and only so many. Nothing of them is written anywhere, and no drive of the
/// person's is read for one: where the tile's picture is not on C: any more there is none.
/// Asked for by what is on screen (screen thread); read on workers, three at a time, newest wishes first.
/// </summary>
internal sealed class FacePictures : IDisposable {
    /// <summary>A face in the window is drawn this big (the old app's FaceSize).</summary>
    public const double Side = 72;
    const int AtOnce = 3, Most = 260;

    sealed class Held {
        public required Bitmap Picture;
        public required LinkedListNode<FaceInfo> Node;
    }

    readonly Dictionary<FaceInfo, Held> held = new();
    readonly LinkedList<FaceInfo> recent = new();
    readonly HashSet<FaceInfo> working = new(), failed = new();
    readonly Dictionary<object, IReadOnlyList<FaceInfo>> wishes = new();
    int running;
    bool gone;

    /// <summary>How many dots of the screen one unit is (a picture is cut sharp enough for it).</summary>
    public double Scaling { get; set; } = 1;
    /// <summary>A picture came, or it turned out that there is none (screen thread).</summary>
    public event Action? Arrived;

    public Bitmap? Get(FaceInfo face) {
        if (!held.TryGetValue(face, out var have)) return null;
        if (have.Node != recent.First) { recent.Remove(have.Node); recent.AddFirst(have.Node); }
        return have.Picture;
    }

    /// <summary>There is no picture to cut it from.</summary>
    public bool IsMissing(FaceInfo face) => failed.Contains(face);

    /// <summary>What one part of the window shows right now and has no picture of yet (none: it shows nothing any more).</summary>
    public void Want(object who, IReadOnlyList<FaceInfo> faces) {
        if (gone) return;
        if (faces.Count == 0) wishes.Remove(who); else wishes[who] = faces;
        Pump();
    }

    void Pump() {
        while (!gone && running < AtOnce) {
            FaceInfo? next = null;
            foreach (var list in wishes.Values) {
                foreach (var face in list)
                    if (!held.ContainsKey(face) && !failed.Contains(face) && !working.Contains(face)) { next = face; break; }
                if (next != null) break;
            }
            if (next == null) return;
            working.Add(next);
            running++;
            var mine = next;
            int dots = (int)Math.Ceiling(Side * Math.Clamp(Scaling, 1, 3));
            Task.Run(() => Cut(mine, dots)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                running--;
                working.Remove(mine);
                var picture = task.IsCompletedSuccessfully ? task.Result : null;
                if (gone) { picture?.Dispose(); return; }
                if (picture == null) failed.Add(mine);
                else {
                    held[mine] = new Held { Picture = picture, Node = recent.AddFirst(mine) };
                    while (held.Count > Most && recent.Last is { } last && last.Value != mine) {
                        recent.RemoveLast();
                        if (held.Remove(last.Value, out var old)) old.Picture.Dispose();
                    }
                }
                Arrived?.Invoke();
                Pump();
            }, DispatcherPriority.Background), TaskScheduler.Default);
        }
    }

    // The face with some room around it (the old app's CutFace: half as big again as the face, square, inside the picture).
    static Bitmap? Cut(FaceInfo face, int dots) {
        try {
            var p = face.Picture;
            if (p.File.Length == 0) return null;
            // Read only as large as the face needs to fill its place sharply.
            double part = Math.Max(0.02, 1.5 * Math.Min(face.W, face.H));
            using var read = TileSupply<object>.ReadSaved(p.File, (int)Math.Clamp(1.3 * dots / part, 160, 2400), p.Trim);
            if (read == null) return null;
            int w = read.Width, h = read.Height;
            double side = Math.Min(Math.Max(face.W * w, face.H * h) * 1.5, Math.Min(w, h)), cx = (face.X + face.W / 2) * w, cy = (face.Y + face.H / 2) * h;
            int size = Math.Max(1, (int)Math.Round(side));
            int x = (int)Math.Round(Math.Max(0, Math.Min(w - size, cx - side / 2))), y = (int)Math.Round(Math.Max(0, Math.Min(h - size, cy - side / 2)));
            size = Math.Min(size, Math.Min(w - x, h - y));
            if (size < 1) return null;
            int to = Math.Max(1, Math.Min(size, dots));
            using var cut = new SKBitmap(new SKImageInfo(to, to, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(cut))
            using (var image = SKImage.FromBitmap(read))
                canvas.DrawImage(image, SKRect.Create(x, y, size, size), SKRect.Create(to, to), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
            return ScreenBitmaps.From(cut);
        } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
    }

    /// <summary>Other faces may have the same pictures now: what could not be had is asked for again.</summary>
    public void Again() => failed.Clear();

    public int CountForChecks => held.Count;

    public void Dispose() {
        gone = true;
        wishes.Clear();
        foreach (var have in held.Values) have.Picture.Dispose();
        held.Clear();
        recent.Clear();
    }
}
