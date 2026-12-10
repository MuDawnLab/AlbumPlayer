using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using SkiaSharp;
using static AlbumPlayer.Media.Mpv.MpvNative;

namespace AlbumPlayer.Media.Mpv;

/// <summary>A scene as mpv hands it over: four bytes a pixel (blue, green, red, and a fourth that is not used).</summary>
/// <param name="Turn">How far it still has to be turned (clockwise: 0, 90, 180 or 270) to stand upright. The player with a window
/// hands every scene over upright; the one without a window hands them over as they are stored, whatever the file says
/// of its turn (seen with files that say 90, 180 and 270, wide and square, decoded with and without hardware).</param>
public sealed record RawFrame(int Width, int Height, int Stride, byte[] Data, double TimeMs, int Turn = 0) {
    /// <summary>From what "screenshot-raw" answers; null when it is not a picture.</summary>
    public static RawFrame? From(object? result, double timeMs, int turn = 0) {
        if (result is not Dictionary<string, object?> map || map.GetValueOrDefault("data") is not byte[] data) return null;
        if (map.GetValueOrDefault("w") is not long w || map.GetValueOrDefault("h") is not long h || map.GetValueOrDefault("stride") is not long stride) return null;
        if (w <= 0 || h <= 0 || stride < w * 4 || data.Length < stride * h) return null;
        return new RawFrame((int)w, (int)h, (int)stride, data, timeMs, turn);
    }
}

/// <summary>
/// A second player without a window, kept only while it is used: it gives scenes of the same file that the large
/// view's own player can't give without disturbing what is on screen (design 6.3).
///   - small scenes for the seek bar, quickly: the nearest key scene, drawn small in software;
///   - the video's own scene at an exact moment, with nothing put on it (the player on screen has its
///     adjustments in the picture; measured at step 3).
/// It has its own worker. Requests are answered there; a newer small-scene request replaces one still waiting.
/// </summary>
internal sealed unsafe class SceneSource : IMpvListener {
    sealed record Request(string Path, string Options, double Ms, int MaxSide, bool Exact, bool Precise, Action<RawFrame?> Done);

    readonly MpvSession session;
    nint render;
    string path = "";
    bool opening, fileReady;
    int rotate;    // how far the file says it has to be turned to stand upright
    long entry = -1, wantEntry = -1;
    int videoWidth, videoHeight;
    Request? current, waitingSmall;
    bool seen;     // a scene that had not been there came to the renderer since the player was asked to move
    bool unsure;   // the renderer may still hold another scene than the one the player was moved to
    readonly Queue<Request> waitingExact = new();
    /// <summary>For the checks: the way it was before (the move asked for the moment the file is open), to show what that did.</summary>
    internal static bool SeekAtOnceForChecks { get; set; }

    enum Step { Idle, Opening, Starting, First, Seeking, Frame, Shot }
    Step step;
    double deadline;
    int signal;
    GCHandle self;

    /// <summary>When it was last asked for anything, on the clock of <see cref="Environment.TickCount64"/>.</summary>
    public long LastUsed = Environment.TickCount64;

    /// <summary>For the checks: more options for the player, to try what a change does.</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> ExtraOptionsForChecks { get; set; } = [];

    public SceneSource() {
        session = new MpvSession(new MpvSetup {
            Name = "scene source",
            Options = [
                new("vo", "libmpv"), new("ao", "null"), new("aid", "no"), new("sid", "no"), new("pause", "yes"), new("hr-seek", "yes"),
                new("hwdec", "auto-copy-safe"), new("video-latency-hacks", "yes"), new("keep-open", "yes"), new("force-window", "no"),
                new("loop-file", "no"), new("demuxer-max-bytes", "32MiB"), new("demuxer-max-back-bytes", "8MiB"),
                // (A small scene's sides are rounded to whole fours: it fills them, without a line of black at two of its edges.)
                new("keepaspect", "no"),
                .. ExtraOptionsForChecks,
            ],
        }, this);
        session.Start();
    }

    // Every request that has not been answered yet, on whatever thread it is. When the player ends, or never
    // starts, each of them still gets its answer (nothing), so nobody waits for a scene for ever.
    readonly System.Collections.Concurrent.ConcurrentDictionary<Request, bool> open = new(ReferenceEqualityComparer.Instance);
    volatile bool over;

    /// <summary>The player has ended (or could not start): another one has to be made.</summary>
    public bool Over => over;

    Request Track(string file, string options, double ms, int maxSide, bool exact, bool precise, Action<RawFrame?> done) {
        Request? made = null;
        made = new Request(file, options, ms, maxSide, exact, precise, frame => { if (open.TryRemove(made!, out _)) done(frame); });
        open[made] = true;
        return made;
    }

    /// <param name="file">What mpv opens: a path, or a moving picture's own address.</param>
    /// <param name="options">The options that go with it when it is opened ("" for a plain file).</param>
    /// <param name="precise">The scene at that very moment; false: the nearest key scene, which is there sooner.</param>
    public void Small(string file, string options, double ms, int maxSide, Action<RawFrame?> done, bool precise = false) {
        var request = Track(file, options, ms, maxSide, false, precise, done);
        if (over) { request.Done(null); return; }
        session.Post(() => {
            LastUsed = Environment.TickCount64;
            waitingSmall?.Done(null);
            waitingSmall = request;
            Next();
        });
    }

    public void Exact(string file, string options, double ms, Action<RawFrame?> done) => InTurn(Track(file, options, ms, 0, true, true, done));

    /// <summary>The scene at that very moment, no longer than this on its long side. Unlike <see cref="Small"/> it waits
    /// its turn, and no other request takes its place.</summary>
    public void Sized(string file, string options, double ms, int maxSide, Action<RawFrame?> done) => InTurn(Track(file, options, ms, maxSide, false, true, done));

    void InTurn(Request request) {
        if (over) { request.Done(null); return; }
        session.Post(() => {
            LastUsed = Environment.TickCount64;
            waitingExact.Enqueue(request);
            Next();
        });
    }

    /// <summary>Drops a small-scene request that has not started (the pointer left the bar, or the file changed).</summary>
    public void Forget() => session.Post(() => { waitingSmall?.Done(null); waitingSmall = null; });

    public void Close() => session.Shutdown();
    /// <summary>Completes when its player is gone (nothing of the file is open any more).</summary>
    public Task Ended => session.Ended;

    void IMpvListener.Started(bool ok, string problem) {
        if (!ok) return;
        render = session.CreateSoftwareRenderer();
        if (render != 0) {
            self = GCHandle.Alloc(this);
            mpv_render_context_set_update_callback(render, &Updated, (void*)GCHandle.ToIntPtr(self));
        }
        session.Observe("video-params");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Updated(void* data) {
        try {
            if (GCHandle.FromIntPtr((nint)data).Target is SceneSource source) { Interlocked.Exchange(ref source.signal, 1); source.session.Wake(); }
        } catch (Exception) { }
    }

    // The renderer must be let go before mpv itself.
    void IMpvListener.Closing() {
        if (render != 0) { mpv_render_context_free(render); render = 0; }
    }

    void IMpvListener.Ended() {
        if (self.IsAllocated) self.Free();
        over = true;
        current?.Done(null);
        waitingSmall?.Done(null);
        while (waitingExact.TryDequeue(out var request)) request.Done(null);
        // And the ones still on their way here.
        foreach (var request in open.Keys) request.Done(null);
    }

    void IMpvListener.Property(string name, object? value) {
        if (name != "video-params" || value is not Dictionary<string, object?> v) return;
        videoWidth = (int)(v.GetValueOrDefault("dw") as long? ?? 0);
        videoHeight = (int)(v.GetValueOrDefault("dh") as long? ?? 0);
        rotate = Quarters(v.GetValueOrDefault("rotate"));
    }

    // (A turn that is not a quarter turn is done by the player's own filter, before a scene is handed over.)
    static int Quarters(object? turn) => turn is long t && t % 90 == 0 ? (int)((t % 360 + 360) % 360) : 0;

    void IMpvListener.StartFile(long entryId) { if (entryId == wantEntry) entry = entryId; }

    void IMpvListener.FileLoaded() {
        if (!opening) return;
        opening = false;
        fileReady = true;
        // The file's own start is told the same way as the end of a move ("playback restart"), and it can come
        // after a move asked for right now: the scene handed over would then be the file's first one, not the
        // one asked for (found at step 4: a cover of the first, black scene of a video). So the move is asked
        // for only once the file has said that it started.
        if (step == Step.Opening) { if (SeekAtOnceForChecks) Seek(); else step = Step.Starting; }
    }

    void IMpvListener.EndFile(long entryId, int reason, int error) {
        if (entryId != wantEntry || reason != 4) return;
        opening = false;
        fileReady = false;
        path = "";
        Finish(null);
    }

    void IMpvListener.VideoReconfig() { }

    void IMpvListener.PlaybackRestart() {
        if (step == Step.Starting) {
            if (current == null || current.Exact || render == 0) { Seek(); return; }
            // The file's own first scene is still on its way to the renderer. Taken from it before the move is asked for, or it
            // comes after that and is handed over as the scene that was asked for (on a busy computer 39 of 40 players gave the
            // first scene as theirs).
            step = Step.First;
            deadline = Environment.TickCount64 + 1000;
            return;
        }
        if (step != Step.Seeking || current == null) return;
        if (current.Exact || render == 0) Shoot();
        else {
            // The new scene reaches the renderer a moment after the move is over.
            step = Step.Frame;
            deadline = Environment.TickCount64 + 300;
        }
    }

    // The scene as mpv itself hands it over, at the video's own size.
    void Shoot() {
        if (current == null) return;
        step = Step.Shot;
        deadline = Environment.TickCount64 + 6000;
        var asked = current;
        session.Command((error, result) => {
            if (!ReferenceEquals(current, asked)) return;
            if (error < 0) { Finish(null); return; }
            // (Asked of the player, not taken from what it has told: that may still be on its way here for the first scene of a file.)
            session.Get("video-params/rotate", turn => { if (ReferenceEquals(current, asked)) Finish(RawFrame.From(result, asked.Ms, Quarters(turn))); });
        }, "screenshot-raw", "video", "bgra");
    }

    int IMpvListener.Idle() {
        long now = Environment.TickCount64;
        if (step == Step.First) {
            if (!Fresh()) { if (now < deadline) return 4; unsure = true; }
            else Take();
            Seek();
            return 4;
        }
        // (Seen while the move still goes on, too: the new scene may be drawn before mpv says that it is over, and drawn
        // once more right after it.)
        if (step is Step.Seeking or Step.Frame && Fresh()) seen = true;
        if (step == Step.Frame && current != null) {
            // A file's size (and whether it is stored lying on its side) comes a moment after its first scene:
            // nothing is drawn before it is known.
            if (videoWidth <= 0 && now < deadline + 900) return 4;
            if (videoWidth <= 0 || rotate % 180 != 0) { Shoot(); return 4; }
            // (The renderer said nothing in time, or it may still hold another scene: mpv is asked for the scene itself.)
            // (And the one after that too: what the renderer still owes may come then.)
            if (unsure || !seen && now >= deadline) { unsure = !unsure && !seen; Shoot(); return 4; }
            if (seen) Finish(Render(current)); else return 4;
        }
        if (step is Step.Opening or Step.Starting or Step.Seeking or Step.Shot) {
            if (now >= deadline) Finish(null); else return (int)Math.Max(1, deadline - now);
        }
        return -1;
    }

    void Next() {
        if (step != Step.Idle) return;
        current = waitingExact.Count > 0 ? waitingExact.Dequeue() : waitingSmall;
        if (ReferenceEquals(current, waitingSmall)) waitingSmall = null;
        if (current == null) return;
        deadline = Environment.TickCount64 + 6000;
        if (!string.Equals(current.Path, path, StringComparison.OrdinalIgnoreCase) || !fileReady) {
            path = current.Path;
            fileReady = false;
            opening = true;
            wantEntry = -1;
            videoWidth = videoHeight = 0;
            unsure = false;
            step = Step.Opening;
            session.Command((error, result) => {
                if (error < 0) { opening = false; path = ""; Finish(null); return; }
                if (result is Dictionary<string, object?> map && map.GetValueOrDefault("playlist_entry_id") is long id) wantEntry = id;
            }, "loadfile", path, "replace", "-1", current.Options);
            return;
        }
        Seek();
    }

    void Seek() {
        if (current == null) { step = Step.Idle; return; }
        step = Step.Seeking;
        Interlocked.Exchange(ref signal, 0);
        seen = false;
        // (A scene nobody took, after one that mpv itself handed over, would pass for the new one.)
        if (render != 0 && (mpv_render_context_update(render) & RenderUpdateFrame) != 0) Take();
        session.Command("seek", (Math.Max(0, current.Ms) / 1000).ToString("0.###", CultureInfo.InvariantCulture), current.Precise ? "absolute+exact" : "absolute+keyframes");
    }

    // A scene that has not been here before is in the renderer. (On its way to a new scene mpv may draw the one before it
    // once more; taken for the new one, it was handed over as the scene that was asked for.)
    bool Fresh() {
        if (Interlocked.Exchange(ref signal, 0) != 1 || (mpv_render_context_update(render) & RenderUpdateFrame) == 0) return false;
        RenderFrameInfo about;
        if (mpv_render_context_get_info(render, new RenderParam { Type = RenderNextFrameInfo, Data = &about }) < 0) return true;
        return (about.Flags & (FramePresent | FrameRedraw | FrameRepeat)) == FramePresent;
    }

    // Takes the scene the renderer holds, for nobody.
    void Take() {
        using var text = new Strings();
        int* dims = stackalloc int[2] { 16, 16 };
        nuint line = 64;
        byte* room = stackalloc byte[64 * 16 + 64];
        byte* aligned = (byte*)(((nint)room + 63) / 64 * 64);
        var parameters = stackalloc RenderParam[5];
        parameters[0] = new RenderParam { Type = RenderSwSize, Data = dims };
        parameters[1] = new RenderParam { Type = RenderSwFormat, Data = text.Add("bgr0") };
        parameters[2] = new RenderParam { Type = RenderSwStride, Data = &line };
        parameters[3] = new RenderParam { Type = RenderSwPointer, Data = aligned };
        parameters[4] = default;
        _ = mpv_render_context_render(render, parameters);
    }

    RawFrame? Render(Request request) {
        if (render == 0 || videoWidth <= 0 || videoHeight <= 0) return null;
        double shrink = Math.Min(1, Math.Min(request.MaxSide / (double)videoWidth, request.MaxSide / (double)videoHeight));
        // Width and height in whole fours (a video's color layout has one color sample for two or four picture dots,
        // and a size that divides by that is the plain case for every scaler).
        int w = SizeFor(videoWidth * shrink), h = SizeFor(videoHeight * shrink);
        int stride = (w * 4 + 63) / 64 * 64;
        byte[] pixels = GC.AllocateUninitializedArray<byte>(stride * h + 64);
        using var text = new Strings();
        int* dims = stackalloc int[2];
        dims[0] = w; dims[1] = h;
        nuint line = (nuint)stride;
        fixed (byte* buffer = pixels) {
            // The renderer wants its rows to start at an address that is a multiple of 64.
            byte* aligned = (byte*)(((nint)buffer + 63) / 64 * 64);
            var parameters = stackalloc RenderParam[5];
            parameters[0] = new RenderParam { Type = RenderSwSize, Data = dims };
            parameters[1] = new RenderParam { Type = RenderSwFormat, Data = text.Add("bgr0") };
            parameters[2] = new RenderParam { Type = RenderSwStride, Data = &line };
            parameters[3] = new RenderParam { Type = RenderSwPointer, Data = aligned };
            parameters[4] = default;
            if (mpv_render_context_render(render, parameters) < 0) return null;
            var tight = GC.AllocateUninitializedArray<byte>(w * 4 * h);
            for (int y = 0; y < h; y++) new ReadOnlySpan<byte>(aligned + y * stride, w * 4).CopyTo(tight.AsSpan(y * w * 4));
            return new RawFrame(w, h, w * 4, tight, request.Ms, rotate);
        }
    }

    /// <summary>A side of the small picture: the nearest whole four, at least four.</summary>
    internal static int SizeFor(double wanted) => Math.Max(4, (int)Math.Round(wanted / 4) * 4);

    void Finish(RawFrame? frame) {
        var done = current;
        current = null;
        step = Step.Idle;
        LastUsed = Environment.TickCount64;
        try { done?.Done(frame); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        Next();
    }
}

/// <summary>
/// Turning a scene mpv handed over into the picture a person sees (design P11): upright, turned, cut to what
/// shows, with the adjustments on it. One code for the seek-bar preview and for "save as new JPG".
/// </summary>
public static class FrameWork {
    static SKBitmap Wrap(RawFrame frame) {
        var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        nint to = bitmap.GetPixels();
        for (int y = 0; y < frame.Height; y++) Marshal.Copy(frame.Data, y * frame.Stride, to + y * bitmap.RowBytes, frame.Width * 4);
        return bitmap;
    }

    static byte[] Pixels(SKBitmap bitmap) {
        var data = GC.AllocateUninitializedArray<byte>(bitmap.Width * 4 * bitmap.Height);
        nint from = bitmap.GetPixels();
        for (int y = 0; y < bitmap.Height; y++) Marshal.Copy(from + y * bitmap.RowBytes, data, y * bitmap.Width * 4, bitmap.Width * 4);
        return data;
    }

    /// <summary>The scene as tight BGRA rows with the fourth byte solid.</summary>
    public static RawFrame Tight(RawFrame frame) {
        var data = GC.AllocateUninitializedArray<byte>(frame.Width * 4 * frame.Height);
        for (int y = 0; y < frame.Height; y++) {
            Buffer.BlockCopy(frame.Data, y * frame.Stride, data, y * frame.Width * 4, frame.Width * 4);
            for (int x = 3, row = y * frame.Width * 4; x < frame.Width * 4; x += 4) data[row + x] = 255;
        }
        return frame with { Stride = frame.Width * 4, Data = data };
    }

    // How far this scene has to be turned to stand upright. Whoever read it knows; its shape has the last word where it can be
    // seen in it (a lying scene of an upright picture).
    static int TurnOf(RawFrame frame, double uprightAspect, int storedTurn) {
        double own = (double)frame.Width / frame.Height;
        if (uprightAspect <= 0 || Math.Abs(own - 1) <= 0.02) return frame.Turn;
        bool sideways = Math.Abs(own - uprightAspect) > Math.Abs(1 / own - uprightAspect);
        return sideways == (frame.Turn % 180 != 0) ? frame.Turn : !sideways ? 0 : storedTurn % 360 == 270 ? 270 : 90;
    }

    /// <summary>
    /// The scene as it shows in a room of this size: the picture's own turn (a video stored lying on its side, or on its head),
    /// the person's turn, zoom and place, cut to the room, with the adjustments put on first (the player does
    /// them on the picture before it scales it, so this does too). <paramref name="outScale"/> makes the result
    /// smaller (the seek-bar preview) without changing what is in it; <paramref name="over"/> draws on it last, in its own pixels.
    /// </summary>
    /// <param name="spots">The spots adjusted on their own (they go on after the whole picture's adjustments, as everywhere).</param>
    public static RawFrame AsShown(RawFrame frame, SizeD room, double uprightAspect, ViewPose pose, AdjustValues adjust, double outScale = 1, int storedTurn = 90, Action<SKCanvas, int, int>? over = null, AdjustSpots? spots = null) {
        var tight = Tight(frame);
        ColorAdjust.Apply(tight.Data, tight.Width, tight.Height, adjust);
        // Is the scene upright already, or as it is stored (lying on its side, or on its head)?
        double own = (double)frame.Width / frame.Height;
        int turn = TurnOf(frame, uprightAspect, storedTurn);
        if (spots is { Shows: true })
            ColorAdjust.ApplySpots(tight.Data, tight.Width, tight.Height, spots, SpotMap.Stored(turn, uprightAspect > 0 ? uprightAspect : own)
                .Through(1.0 / tight.Width, 0, 0, 0, 1.0 / tight.Height, 0), adjust.Numbers);
        var layout = new ViewLayout(room, uprightAspect > 0 ? uprightAspect : own, pose);
        var whole = layout.PictureRect;
        double left = Math.Max(0, whole.Left), top = Math.Max(0, whole.Top), right = Math.Min(room.Width, whole.Right), bottom = Math.Min(room.Height, whole.Bottom);
        if (right - left < 1 || bottom - top < 1) { left = 0; top = 0; right = room.Width; bottom = room.Height; }
        int outWidth = Math.Max(1, (int)Math.Round((right - left) * outScale)), outHeight = Math.Max(1, (int)Math.Round((bottom - top) * outScale));
        using var source = Wrap(tight);
        using var target = new SKBitmap(new SKImageInfo(outWidth, outHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(target)) {
            canvas.Clear(SKColors.Black);
            var picture = layout.Picture;
            var middle = layout.Middle;
            // (Made smaller, the part fills the result to its very edges: no line of black where a size was rounded.)
            if (outScale == 1) canvas.Scale(1); else canvas.Scale((float)(outWidth / (right - left)), (float)(outHeight / (bottom - top)));
            canvas.Translate((float)(middle.X - left), (float)(middle.Y - top));
            canvas.RotateDegrees((float)pose.Rotation);
            // As it is stored: turned upright first (lying on its side, the stored width is the upright height), the same as in Upright below.
            if (turn != 0) canvas.RotateDegrees(turn);
            if (turn % 180 != 0) canvas.Scale((float)(picture.Height / frame.Width), (float)(picture.Width / frame.Height));
            else canvas.Scale((float)(picture.Width / frame.Width), (float)(picture.Height / frame.Height));
            using var image = SKImage.FromBitmap(source);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(image, new SKRect(-frame.Width / 2f, -frame.Height / 2f, frame.Width / 2f, frame.Height / 2f), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
            if (over != null) { canvas.ResetMatrix(); over(canvas, outWidth, outHeight); }
        }
        return new RawFrame(outWidth, outHeight, outWidth * 4, Pixels(target), frame.TimeMs);
    }

    /// <summary>The scene upright at its own size, nothing put on it.</summary>
    public static RawFrame Upright(RawFrame frame, double uprightAspect, int storedTurn) {
        int turn = TurnOf(frame, uprightAspect, storedTurn);
        if (turn == 0) return Tight(frame) with { Turn = 0 };
        bool sideways = turn % 180 != 0;
        using var source = Wrap(Tight(frame));
        using var target = new SKBitmap(new SKImageInfo(sideways ? frame.Height : frame.Width, sideways ? frame.Width : frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(target)) {
            canvas.Translate(target.Width / 2f, target.Height / 2f);
            canvas.RotateDegrees(turn);
            canvas.DrawBitmap(source, -frame.Width / 2f, -frame.Height / 2f);
        }
        return new RawFrame(target.Width, target.Height, target.Width * 4, Pixels(target), frame.TimeMs);
    }

    /// <summary>Writes a scene as a JPEG. On whatever worker calls it; never the screen thread.</summary>
    public static void SaveJpeg(RawFrame frame, string file, int quality = 95) {
        IoGuard.AssertOffUi();
        using var bitmap = Wrap(frame);
        Pictures.SaveJpeg(bitmap, file, quality);
    }

    /// <summary>Writes a scene as a PNG. On whatever worker calls it; never the screen thread.</summary>
    public static void SavePng(RawFrame frame, string file) {
        IoGuard.AssertOffUi();
        using var bitmap = Wrap(frame);
        Pictures.SavePng(bitmap, file);
    }
}
