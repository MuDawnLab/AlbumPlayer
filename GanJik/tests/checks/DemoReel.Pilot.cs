using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

// 31: one continuous take for an edited demo. Several scenes of one video are saved as thumbnails (the first one made
// brighter), each is clicked at the right of the player to jump back to it, and the album shows the saved scenes.
// The take is recorded at the screen's own size with no scaling, and a log of every action and of the pointer is
// written next to it, so the editing afterwards (zoom, cuts, captions) can follow what happened and where.
public static partial class DemoReel {
    sealed class TakeLog {
        public readonly Stopwatch Clock = new();
        public readonly List<string> Events = [];
        public readonly List<int[]> Pointer = [];   // [ms, x, y] in screen dots
        public void Add(string kind, params (string Name, object? Value)[] data) {
            string line = "{\"ms\":" + Clock.ElapsedMilliseconds + ",\"kind\":" + Json(kind) + string.Concat(data.Select(d => "," + Json(d.Name) + ":" + Json(d.Value))) + "}";
            lock (Events) Events.Add(line);
            Say("      " + line);
        }
        static string Json(object? v) => v switch {
            null => "null",
            string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
            bool b => b ? "true" : "false",
            double d => d.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            System.Collections.IEnumerable e => "[" + string.Join(",", e.Cast<object?>().Select(Json)) + "]",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => Json(v.ToString()),
        };
    }

    static TakeLog? take;

    /// <summary>The screen where the window is, at its own size, from now until disposed; the log's clock starts with it.</summary>
    sealed class RawTake : IAsyncDisposable {
        readonly Process process;
        readonly string file;
        readonly CancellationTokenSource stopPointer = new();
        readonly Task pointerTask;
        public RawTake(Window window, string file, TakeLog log) {
            this.file = file;
            var r = WindowTools.ClientRect(Handle(window));
            int w = r.Width / 2 * 2, h = r.Height / 2 * 2;
            string filter = "gfxcapture=monitor_idx=0:max_framerate=60:capture_cursor=1,hwdownload,format=bgra";
            string vf = $"fps=60,crop={w}:{h}:{r.Left}:{r.Top},format=nv12";
            var psi = new ProcessStartInfo(TestMedia.Ffmpeg()!) {
                UseShellExecute = false, RedirectStandardInput = true, StandardInputEncoding = new System.Text.UTF8Encoding(false), RedirectStandardError = true, CreateNoWindow = true,
            };
            foreach (string a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", filter, "-vf", vf,
                "-c:v", "h264_qsv", "-global_quality", "16", "-bf", "0", "-g", "60", "-movflags", "+frag_keyframe+empty_moov+default_base_moof", "-frag_duration", "500000", file }) psi.ArgumentList.Add(a);
            log.Clock.Restart();
            process = Process.Start(psi)!;
            log.Add("recorder", ("left", r.Left), ("top", r.Top), ("width", w), ("height", h));
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Say("      ffmpeg: " + e.Data); };
            process.BeginErrorReadLine();
            pointerTask = Task.Run(async () => {
                while (!stopPointer.IsCancellationRequested) {
                    GetCursorPos(out var p);
                    lock (log.Pointer) log.Pointer.Add([(int)log.Clock.ElapsedMilliseconds, p.X, p.Y]);
                    await Task.Delay(16);
                }
            });
        }
        public async ValueTask DisposeAsync() {
            GetCursorPos(out var was);
            using var stopWiggle = new CancellationTokenSource();
            var wiggle = Task.Run(async () => {
                for (int i = 0; !stopWiggle.IsCancellationRequested; i++) { SetCursorPos(was.X + (i % 2), was.Y); await Task.Delay(16); }
                SetCursorPos(was.X, was.Y);
            });
            await Task.Delay(400);
            take?.Add("stop");
            try { await process.StandardInput.WriteAsync("q"); await process.StandardInput.FlushAsync(); process.StandardInput.Close(); } catch { }
            await Task.Run(() => { if (!process.WaitForExit(20000)) process.Kill(); });
            stopWiggle.Cancel();
            await wiggle;
            stopPointer.Cancel();
            await pointerTask;
            Say($"      recorder ended {process.ExitCode}, {(File.Exists(file) ? new FileInfo(file).Length / 1024 : -1)} KB");
        }
    }

    // ----- a hand's movement: a slight curve, quick in the middle, slowing into the target, a short rest before a press -----

    static int handSide = 1;

    static List<(CoverRecord Cover, Button Tile)> StripCovers(ViewerWindow viewer) {
        var strip = (CoverStrip)typeof(ViewerWindow).GetField("strip", Own)!.GetValue(viewer)!;
        return [.. (List<(CoverRecord Cover, Button Tile)>)typeof(CoverStrip).GetField("tiles", Own)!.GetValue(strip)!];
    }

    static async Task Hand(PixelPoint to, int? ms = null) {
        GetCursorPos(out var from);
        double dx = to.X - from.X, dy = to.Y - from.Y, d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 2) { SetCursorPos(to.X, to.Y); return; }
        // Fitts-like time: longer for longer moves, never a fixed one.
        int time = ms ?? (int)(260 + 170 * Math.Log2(1 + d / 60));
        // One bend to the side (alternating), a tenth of the way.
        handSide = -handSide;
        double bend = Math.Min(140, d * 0.12) * handSide;
        double nx = -dy / d, ny = dx / d;
        double c1x = from.X + dx * 0.3 + nx * bend, c1y = from.Y + dy * 0.3 + ny * bend;
        double c2x = from.X + dx * 0.75 + nx * bend * 0.5, c2y = from.Y + dy * 0.75 + ny * bend * 0.5;
        var clock = Stopwatch.StartNew();
        while (true) {
            double t = Math.Min(1, clock.ElapsedMilliseconds / (double)time);
            // Minimum-jerk profile, skewed so the end is slower than the start.
            double s = t * t * t * (10 - 15 * t + 6 * t * t);
            s = 1 - Math.Pow(1 - s, 1.35);
            double u = 1 - s;
            double x = u * u * u * from.X + 3 * u * u * s * c1x + 3 * u * s * s * c2x + s * s * s * to.X;
            double y = u * u * u * from.Y + 3 * u * u * s * c1y + 3 * u * s * s * c2y + s * s * s * to.Y;
            SetCursorPos((int)Math.Round(x), (int)Math.Round(y));
            if (t >= 1) break;
            await Task.Delay(8);
        }
        SetCursorPos(to.X, to.Y);
    }

    static Task Hand(Visual control, Point? at = null, int? ms = null) => Hand(Spot(control, at), ms);

    static async Task Press(Visual control, Point? at = null, string what = "", int restMs = 180) {
        await Hand(control, at);
        await Task.Delay(restMs);
        GetCursorPos(out var p);
        take?.Add("click", ("what", what), ("x", p.X), ("y", p.Y));
        Mouse(LEFTDOWN); await Task.Delay(70); Mouse(LEFTUP);
    }

    static async Task PressKey(TopLevel window, int vk, string label, int holdMs = 70) {
        take?.Add("key", ("label", label));
        await Key(window, vk, holdMs);
    }

    static Point BarPoint(ViewerWindow viewer, double ms) => BarAt(viewer, Math.Clamp(ms / Math.Max(1, viewer.Status.DurationMs), 0, 1));

    /// <summary>The playback bar clicked where this time is, then the time it went to put right if it is off.</summary>
    static async Task SeekByBar(ViewerWindow viewer, double ms, string what) {
        await Press(viewer, BarPoint(viewer, ms), what, 220);
        // The hand leaves the bar at once, so the bar's own preview picture doesn't stay over the video.
        await Task.Delay(120);
        await Hand(viewer, new Point(Wide * (0.45 + 0.1 * handSide), High * 0.4));
        double got = viewer.Status.PositionMs;
        take?.Add("seeked", ("want", ms), ("got", got));
        if (Math.Abs(got - ms) > 150) { viewer.Engine!.Seek(ms); await Task.Delay(300); take?.Add("seek-fixed", ("want", ms), ("got", viewer.Status.PositionMs)); }
    }

    static async Task PilotSceneThumb(Variant v, string file) {
        string video = Full(v.Files[0]);
        double sceneDark = v.At.ElementAtOrDefault(0), scenePink = v.At.ElementAtOrDefault(1), sceneTeal = v.At.ElementAtOrDefault(2);
        string raw = Path.ChangeExtension(file, ".raw.mp4"), logFile = Path.ChangeExtension(file, ".log.json");
        take = new TakeLog();
        var album = await OpenAlbum(CorePlace.Folder(Path.GetDirectoryName(video)!), (int)v.At.ElementAtOrDefault(3));
        int tile = TileOf(album, video);
        if (tile < 0) { Fail("the video is not in the album"); return; }
        album.Tiles.Reveal(tile);
        await Settle(album, 600);
        await Hand(album, new Point(Wide * 0.5, High * 0.06), 200);
        ViewerWindow? viewer = null;
        await using (var rec = new RawTake(album, raw, take)) {
            await Task.Delay(1500);
            take.Add("album");
            // The album; the pointer goes to the surfing video and opens it.
            if (TileSpot(album, tile) is not { } spot) { Fail("no tile spot"); return; }
            await Hand(spot.Surface, spot.At);
            await Task.Delay(900);
            take.Add("open", ("tile", tile));
            Mouse(LEFTDOWN); Mouse(LEFTUP); await Task.Delay(70); Mouse(LEFTDOWN); Mouse(LEFTUP);
            viewer = await UntilViewer();
            if (viewer == null) { Fail("the player did not open"); return; }
            await Front(viewer);
            take.Add("viewer", ("pos", viewer.Status.PositionMs), ("dur", viewer.Status.DurationMs));
            await Until(() => viewer.ControlsReadyForChecks, 6000);
            await Task.Delay(500);

            // Scene 1: a little before the dark surfer, played up to him and paused there.
            await SeekByBar(viewer, sceneDark - 1600, "bar-before-dark");
            if (viewer.Status.Paused) { viewer.Engine!.SetPaused(false); }
            await Until(() => viewer.Status.PositionMs >= sceneDark - 330, 6000);
            await PressKey(viewer, VK_SPACE, "Space");
            await Until(() => viewer.Status.Paused, 2000);
            take.Add("paused", ("pos", viewer.Status.PositionMs));
            await Task.Delay(800);
            // Brighter the way a person does it: a run up, a look, a little more, one step back.
            foreach (var (vk, n, gap, rest) in new[] { (VK_E, 18, 70, 700), (VK_E, 10, 130, 750), (VK_W, 2, 170, 650) }) {
                for (int i = 0; i < n; i++) { await PressKey(viewer, vk, vk == VK_E ? "E" : "W", 45); await Task.Delay(gap); }
                take.Add("brightness", ("value", viewer.Status.Adjust.Brightness));
                await Task.Delay(rest);
            }
            await PressKey(viewer, VK_SLASH, "/");
            await Until(() => StripTile(viewer, 0) != null, 6000);
            take.Add("saved", ("n", 1), ("pos", viewer.Status.PositionMs));
            await Task.Delay(1300);

            // Scene 2: the pink sunset at the start, the brightness set back.
            await SeekByBar(viewer, scenePink, "bar-pink");
            await Task.Delay(500);
            await PressKey(viewer, VK_Q, "Q");
            take.Add("brightness", ("value", viewer.Status.Adjust.Brightness));
            await Task.Delay(700);
            await PressKey(viewer, VK_SLASH, "/");
            await Until(() => StripTile(viewer, 1) != null, 6000);
            take.Add("saved", ("n", 2), ("pos", viewer.Status.PositionMs));
            await Task.Delay(1100);

            // Scene 3: the teal wave in the middle.
            await SeekByBar(viewer, sceneTeal, "bar-teal");
            await Task.Delay(600);
            await PressKey(viewer, VK_SLASH, "/");
            await Until(() => StripTile(viewer, 2) != null, 6000);
            take.Add("saved", ("n", 3), ("pos", viewer.Status.PositionMs));
            await Task.Delay(1200);

            // Back through the strip: the wave, then the bright surfer, playing.
            Button? TileAt(double ms) => StripCovers(viewer).FirstOrDefault(c => c.Cover.SceneMs is { } s && Math.Abs(s - ms) < 400).Tile;
            take.Add("strip", ("tiles", StripCovers(viewer).Select(c => c.Cover.SceneMs ?? -1).ToArray()));
            if (viewer.Status.Paused) { await PressKey(viewer, VK_SPACE, "Space"); await Task.Delay(500); }
            foreach (double at in new[] { sceneTeal, sceneDark }) {
                var b = TileAt(at) ?? StripTile(viewer, at == sceneDark ? 0 : 2);
                if (b == null) { Say("      no strip tile for " + at); continue; }
                await Press(b, null, "strip-" + at, 260);
                await Task.Delay(250);
                take.Add("jumped", ("pos", viewer.Status.PositionMs), ("brightness", viewer.Status.Adjust.Brightness), ("paused", viewer.Status.Paused));
                await Task.Delay(1900);
            }
            await Task.Delay(600);

            // Back to the album: the video's saved scenes are there.
            await PressKey(viewer, VK_ESCAPE, "Esc");
            await Until(() => !ViewerWindows.Open_.Contains(viewer), 5000);
            if (ViewerWindows.Open_.Contains(viewer)) viewer.Close();
            // The album opened afresh (as it is the next time it is opened): the video's scenes laid out with the rest.
            album.Close();
            await Task.Delay(200);
            take.Add("album-closed");
            album = await OpenAlbum(CorePlace.Folder(Path.GetDirectoryName(video)!), (int)v.At.ElementAtOrDefault(3));
            take.Add("album-back", ("tiles", album.Tiles.Tiles.Count));
            if (TileOf(album, video, 1) is int firstTile and >= 0) { album.Tiles.Reveal(TileOf(album, video, 3) is int last and >= 0 ? last : firstTile); album.Tiles.Reveal(firstTile); }
            await Settle(album, 600);
            await Hand(album, new Point(Wide * 0.5, High * 0.05), 150);
            take.Add("album-shown");
            int first = TileOf(album, video, 1);
            var sameFile = new List<int>();
            for (int n = 1; n <= 6; n++) { int t = TileOf(album, video, n); if (t >= 0) sameFile.Add(t); }
            take.Add("album-tiles", ("sameFile", sameFile));
            await Task.Delay(1200);
            foreach (int t in sameFile.Take(3)) {
                if (TileSpot(album, t) is { } s) {
                    await Hand(s.Surface, s.At);
                    var r = Spot(s.Surface, s.At);
                    take.Add("hover-tile", ("t", t), ("x", r.X), ("y", r.Y));
                    await Task.Delay(1500);
                }
            }
            await Hand(album, new Point(Wide * 0.5, High * 0.05));
            await Task.Delay(1200);
        }
        File.WriteAllText(logFile, "{\"scale\":" + album.RenderScaling.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\n\"events\":[\n" + string.Join(",\n", take.Events) + "],\n\"pointer\":[" + string.Join(",", take.Pointer.Select(p => "[" + p[0] + "," + p[1] + "," + p[2] + "]")) + "]}");
        take = null;
        album.Close();
    }
}
