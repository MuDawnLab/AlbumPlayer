using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

/// <summary>
/// Scenes of one video (or GIF, or moving WebP) for a window that is not a large view: the scene
/// picker and the GIF window. A player without a window gives the video's own scene at an exact moment, upright and with
/// nothing put on it, and small scenes quickly for a list. It is opened on a worker (the file is looked at), and
/// answers on the player's worker; the screen thread only ever asks.
/// </summary>
public sealed class ScenePeek : IDisposable {
    readonly SceneSource source = new();
    readonly MovingPicture? moving;
    readonly string address, options;
    volatile bool closed;
    bool shared;

    /// <summary>The moving WebP itself, when the file is one.</summary>
    public MovingPicture? Moving => moving;

    /// <summary>The file, as Windows names it.</summary>
    public string Path { get; }
    /// <summary>The picture's upright size and the video's length (0 when not known).</summary>
    public int Width { get; }
    public int Height { get; }
    public double DurationMs { get; }
    /// <summary>How long one picture of it shows, in milliseconds (0: not known).</summary>
    public double FrameMs { get; }

    ScenePeek(string path, MovingPicture? moving, int width, int height, double durationMs, double frameMs) {
        Path = path;
        this.moving = moving;
        address = moving?.Address ?? path;
        options = moving?.LoadOptions ?? "";
        Width = width; Height = height; DurationMs = durationMs; FrameMs = frameMs;
    }

    /// <summary>One more player for the same file, so quick and exact scenes don't wait for each other. It is let go before
    /// this one is.</summary>
    public ScenePeek Another() => new(Path, moving, Width, Height, DurationMs, FrameMs) { shared = true };

    /// <summary>Looks at the file (its size and length) and gets a player ready for it. Null when it can't be read.</summary>
    public static ScenePeek? Open(string path, string? ffprobe) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        try {
            if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                byte[] head = new byte[32];
                int got = stream.ReadAtLeast(head, head.Length, false);
                if (MovingPicture.LooksMoving(head.AsSpan(0, got)) && stream.Length <= 512L << 20) {
                    byte[] whole = GC.AllocateUninitializedArray<byte>((int)stream.Length);
                    stream.Position = 0;
                    stream.ReadExactly(whole);
                    var picture = MovingPicture.Open(whole);
                    if (picture != null)
                        return new ScenePeek(path, picture, picture.Width, picture.Height, picture.Ticks * 1000.0 / picture.TicksPerSecond, 1000.0 / picture.TicksPerSecond);
                }
                return null;
            }
            if (!File.Exists(path)) return null;
            var facts = ffprobe == null ? null : Ffmpeg.Probe(ffprobe, path);
            if (facts == null) return null;
            var (width, height) = facts.Upright;
            return new ScenePeek(path, null, width, height, facts.DurationMs, 0);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>The scene at this moment, upright, at the video's own size. Null when it could not be read.</summary>
    public void Exact(double ms, Action<RawFrame?> done) {
        if (closed) { done(null); return; }
        double aspect = Height > 0 ? (double)Width / Height : 0;
        source.Exact(address, options, Math.Max(0, ms), frame => {
            RawFrame? upright = null;
            try { if (frame != null) upright = FrameWork.Upright(frame, aspect, frame.Turn); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            done(upright);
        });
    }

    /// <summary>A small scene near this moment (the nearest key scene), no longer than <paramref name="side"/>, upright.
    /// A request that has not started when the next one comes is dropped (it answers null).</summary>
    /// <param name="precise">The scene at that very moment instead.</param>
    public void Small(double ms, int side, Action<RawFrame?> done, bool precise = false) {
        if (closed) { done(null); return; }
        double aspect = Height > 0 ? (double)Width / Height : 0;
        source.Small(address, options, Math.Max(0, ms), side, frame => {
            RawFrame? upright = null;
            try { if (frame != null) upright = FrameWork.Upright(frame, aspect, frame.Turn); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            done(upright);
        }, precise);
    }

    public void Dispose() {
        if (closed) return;
        closed = true;
        source.Close();
        if (!shared) moving?.Dispose();
    }
}
