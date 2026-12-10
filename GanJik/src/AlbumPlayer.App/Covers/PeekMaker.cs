using Avalonia;
using Avalonia.Media.Imaging;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// Makes the picture of "how it shows in your grid" in the thumbnail column: what is in the frame, turned and adjusted
/// as it will be saved, as big as it has room there. All of it is done behind; of what is asked for meanwhile only the
/// last is made, so neither the screen nor the frame that is being dragged ever waits for it.
/// </summary>
sealed class PeekMaker {
    readonly record struct Wish(CoverNow Now, AdjustValues Look, AdjustSpots Spots, PixelSize Room);

    readonly Lock gate = new();
    readonly UiSignal told;
    readonly Action<Bitmap, CoverNow, double> made;
    Wish? wish, last;
    SKBitmap? next;
    double nextMs;
    (Bitmap Picture, CoverNow Now, double Ms)? ready;
    bool running, closed;
    // Only the one at work touches these.
    SKBitmap? scene, adjusted;
    AdjustValues adjustedWith;
    AdjustSpots spotted = AdjustSpots.None;
    double sceneMs;

    /// <param name="made">Gets each picture on the screen thread, with the frame it was made for and the moment of its scene. It
    /// is the taker's to let go.</param>
    public PeekMaker(Action<Bitmap, CoverNow, double> made) {
        this.made = made;
        told = new UiSignal(Tell);
    }

    /// <summary>The scene it is cut from, upright and with nothing put on it, and its moment (any thread). It is let go here.</summary>
    public void Scene(SKBitmap picture, double ms) {
        lock (gate) {
            if (closed) { picture.Dispose(); return; }
            next?.Dispose();
            next = picture;
            nextMs = ms;
            wish ??= last;
            Begin();
        }
    }

    /// <summary>What is wanted now (any thread).</summary>
    public void Ask(CoverNow now, AdjustValues look, AdjustSpots spots, PixelSize room) {
        lock (gate) {
            if (closed) return;
            var asked = new Wish(now, look, spots, room);
            if (wish == null && last is { } done && Same(done, asked)) return;
            wish = last = asked;
            Begin();
        }
    }

    // (Being dragged or not, saved or not, makes no other picture.)
    static bool Same(Wish a, Wish b) => a.Now.Crop == b.Now.Crop && a.Now.Turn == b.Now.Turn && a.Now.Width == b.Now.Width && a.Now.Height == b.Now.Height && a.Look == b.Look && a.Spots.Equals(b.Spots) && a.Room == b.Room;

    public void Close() {
        lock (gate) {
            closed = true;
            wish = null;
            next?.Dispose();
            next = null;
            ready?.Picture.Dispose();
            ready = null;
            if (!running) LetGo();
        }
    }

    void LetGo() {
        adjusted?.Dispose();
        scene?.Dispose();
        adjusted = scene = null;
    }

    // (Under the lock.)
    void Begin() {
        if (running || wish == null || scene == null && next == null) return;
        running = true;
        Task.Run(Work);
    }

    void Work() {
        while (true) {
            Wish now;
            lock (gate) {
                if (closed) { LetGo(); running = false; return; }
                if (next != null) { LetGo(); scene = next; sceneMs = nextMs; next = null; }
                if (wish is not { } asked) { running = false; return; }
                wish = null;
                now = asked;
            }
            Bitmap? picture = null;
            try { picture = Make(now); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            if (picture == null) continue;
            lock (gate) {
                if (closed) { picture.Dispose(); continue; }
                ready?.Picture.Dispose();
                ready = (picture, now.Now, sceneMs);
            }
            told.Raise();
        }
    }

    Bitmap? Make(Wish asked) {
        if (scene == null) return null;
        var source = scene;
        if (!asked.Look.IsIdentity || asked.Spots.Shows) {
            if (adjusted == null || adjustedWith != asked.Look || !spotted.Equals(asked.Spots)) {
                adjusted?.Dispose();
                adjusted = null;
                var copy = scene.Copy();
                CoverRender.Adjust(copy, asked.Look, asked.Spots, SpotMap.Whole(copy.Width, copy.Height));
                adjusted = copy;
                adjustedWith = asked.Look;
                spotted = asked.Spots;
            }
            source = adjusted;
        }
        // The same cut as the saved one: without what the frame holds beside the picture.
        var plan = asked.Now.Plan.Inside();
        double fit = Math.Min(asked.Room.Width / (double)plan.Width, asked.Room.Height / (double)plan.Height);
        using var cut = CoverRender.Render(source, plan, default, Math.Max(1, (int)Math.Round(plan.Width * fit)), Math.Max(1, (int)Math.Round(plan.Height * fit)));
        return ScreenBitmaps.From(cut);
    }

    void Tell() {
        (Bitmap Picture, CoverNow Now, double Ms)? now;
        lock (gate) { now = ready; ready = null; }
        if (now is { } done) made(done.Picture, done.Now, done.Ms);
    }
}
