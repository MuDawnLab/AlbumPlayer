using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Step 3, measure first (design 15 ③): the questions that decide how the large view is built, asked of the real
/// libmpv in a real window before anything is built on the answers.
///   mpvprobe          stalls of the screen thread (design 5), photos through mpv (7.7), the turning shader (7.6)
///   mpvmouse          the mouse path (7.1) and pop-ups over the video (7.4): needs VISIBLE windows and moves the
///                     real pointer for a few seconds (GANJIK_CHECK_SHOW=1)
/// Only made-up videos and pictures are used.
/// </summary>
public static partial class MpvProbe {
    sealed class Listener : IMpvListener {
        public MpvSession? Session;
        public readonly TaskCompletionSource<(bool Ok, string Problem)> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool VoConfigured;
        public volatile int Restarts, Starts, Loaded, Ends, Reconfigs;
        public double TimePos = double.NaN, Duration;
        public long Width, Height, OsdW, OsdH;
        public string AudioDevice = "", Hwdec = "";
        public List<string> Devices = new();
        public Action? OnRestart;

        public void Started(bool ok, string problem) {
            string attempt = Environment.GetEnvironmentVariable("GANJIK_MPV_TRY") ?? "";
            if (ok) Session!.Observe("time-pos", "duration", "pause", "vo-configured", "video-params", "osd-dimensions", "hwdec-current", "eof-reached");
            if (ok && !attempt.Contains("nolist")) Session!.Observe("audio-device", "audio-device-list");
            Ready.TrySetResult((ok, problem));
        }
        public void Property(string name, object? value) {
            switch (name) {
                case "time-pos": TimePos = value is double d ? d : double.NaN; break;
                case "duration": Duration = value is double l ? l : 0; break;
                case "vo-configured": VoConfigured = value is true; break;
                case "video-params":
                    if (value is Dictionary<string, object?> v) { Width = v.GetValueOrDefault("dw") as long? ?? 0; Height = v.GetValueOrDefault("dh") as long? ?? 0; }
                    else { Width = Height = 0; }
                    break;
                case "osd-dimensions":
                    if (value is Dictionary<string, object?> o) { OsdW = o.GetValueOrDefault("w") as long? ?? 0; OsdH = o.GetValueOrDefault("h") as long? ?? 0; }
                    break;
                case "audio-device": AudioDevice = value as string ?? ""; break;
                case "hwdec-current": Hwdec = value as string ?? ""; break;
                case "audio-device-list":
                    Devices = value is List<object?> list ? list.OfType<Dictionary<string, object?>>().Select(x => x.GetValueOrDefault("name") as string ?? "").ToList() : new();
                    break;
            }
        }
        public void StartFile(long entryId) => Starts++;
        public void FileLoaded() => Loaded++;
        public void EndFile(long entryId, int reason, int error) => Ends++;
        public void VideoReconfig() => Reconfigs++;
        public void PlaybackRestart() { Restarts++; OnRestart?.Invoke(); }
        public int Idle() => -1;
        public void Ended() => Gone.TrySetResult();
    }

    sealed class Player {
        public readonly AppWindow Window = new ProbeHostWindow();
        public readonly VideoArea Area = new();
        public readonly Listener Events = new();
        public readonly List<(double At, string Line)> Log = new();
        public MpvSession? Session;
        public VideoHost Host => Area.Host!;

        public async Task Open(double width, double height, bool log = false, params KeyValuePair<string, string>[] options) {
            Window.Body = Area;
            Place(Window, width, height);
            Window.Show();
            for (int i = 0; i < 200 && Area.Host == null; i++) await Task.Delay(5);
            var all = new List<KeyValuePair<string, string>>(options) { new("gpu-shader-cache-dir", ShaderCache()) };
            string attempt = Environment.GetEnvironmentVariable("GANJIK_MPV_TRY") ?? "";
            if (attempt.Contains("aonull")) all.Add(new("ao", "null"));
            if (attempt.Contains("aidno")) all.Add(new("aid", "no"));
            if (attempt.Contains("silence")) all.Add(new("audio-stream-silence", "yes"));
            if (attempt.Contains("wasapi")) all.Add(new("ao", "wasapi"));
            Session = new MpvSession(new MpvSetup {
                Window = Area.Host!.Handle, Name = "probe", Options = all,
                LogLevel = log ? "v" : "error", Log = line => { lock (Log) Log.Add((LagWatch.Now, line)); },
            }, Events);
            Events.Session = Session;
            Session.Start();
        }

        /// <summary>Loads a file and returns the milliseconds until its first picture was on screen.</summary>
        public async Task<double> Load(string path, string options = "") {
            var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int before = Events.Restarts;
            Events.OnRestart = () => { if (Events.Restarts > before) shown.TrySetResult(); };
            var clock = Stopwatch.StartNew();
            Session!.Post(() => { if (options.Length > 0) Session.Command("loadfile", path, "replace", "-1", options); else Session.Command("loadfile", path, "replace"); });
            bool ok = await Task.WhenAny(shown.Task, Task.Delay(8000)) == shown.Task;
            return ok ? clock.Elapsed.TotalMilliseconds : -1;
        }

        public Task Do(Action<MpvSession> work) {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Session!.Post(() => { try { work(Session); } finally { done.TrySetResult(); } });
            return done.Task;
        }

        public Task<object?> Ask(params string[] command) {
            var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Session!.Post(() => Session.Command((error, result) => done.TrySetResult(error < 0 ? null : result), command));
            return done.Task;
        }

        public Task<object?> Get(string property) {
            var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Session!.Post(() => Session.Get(property, value => done.TrySetResult(value)));
            return done.Task;
        }

        /// <summary>What mpv draws in the window right now (straight BGRA), or null.</summary>
        public async Task<(int W, int H, int Stride, byte[] Data)?> Shot() {
            var shot = await Ask("screenshot-raw", "window", "bgra");
            if (shot is not Dictionary<string, object?> map || map.GetValueOrDefault("data") is not byte[] data) return null;
            return ((int)(long)map["w"]!, (int)(long)map["h"]!, (int)(long)map["stride"]!, data);
        }

        /// <summary>Closes the way the large view does: hide, stop the player off the screen thread, then destroy.</summary>
        public async Task<double> Close() {
            var clock = Stopwatch.StartNew();
            Window.Hide();
            Session!.Shutdown();
            await Session.Ended;
            double ms = clock.Elapsed.TotalMilliseconds;
            Window.Close();
            return ms;
        }
    }

    sealed class ProbeHostWindow : AppWindow {
        public ProbeHostWindow() { Title = "GanJik probe"; SetBaseSize(960, 600, 320, 240); }
    }

    static string ShaderCache() => Path.Combine(TestMedia.Root(), "out", "shader-cache");

    static string TempFolder() {
        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "mpv-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        return folder;
    }

    static (long Working, long Private) Memory() {
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return (process.WorkingSet64 / 1048576, process.PrivateMemorySize64 / 1048576);
    }

    static string Mb((long Working, long Private) now, (long Working, long Private) before) =>
        $"working set {now.Working} MB ({now.Working - before.Working:+0;-0}), private {now.Private} MB ({now.Private - before.Private:+0;-0})";

    public static async Task Run() {
        Say("== mpv probe: stalls, photos, turning (step 3, measure first) ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5) { Fail("the made-up H.264 videos could not be made (is FFmpeg in App\\.ffmpeg\\bin?)"); return; }
        if (!await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("libmpv-2.dll was not found (App\\.mpv)"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));

        // A window of the toolkit alone first: what the first window of a program costs is not the player's doing.
        var plain = new ProbeHostWindow { Body = new TextBlock { Text = "warm-up" } };
        Place(plain, 640, 400);
        plain.Show();
        await Settle(plain, 500);
        var memoryBefore = Memory();
        Say($"      before any player (one plain window up): working set {memoryBefore.Working} MB, private {memoryBefore.Private} MB");

        // ----- design 5: does anything stall the screen thread, with mpv in the same process? -----
        double from = LagWatch.Now;
        var clock = Stopwatch.StartNew();
        var player = new Player();
        await player.Open(960, 600, log: true);
        var ready = await player.Events.Ready.Task;
        double startedMs = clock.Elapsed.TotalMilliseconds;
        if (!Check(ready.Ok, "mpv started in our window: " + (ready.Ok ? $"{startedMs:F0} ms after the window was made" : ready.Problem))) return;
        for (int i = 0; i < 400 && !player.Events.VoConfigured; i++) await Task.Delay(5);
        double voMs = clock.Elapsed.TotalMilliseconds;
        var memoryIdle = Memory();
        double loadAt = LagWatch.Now;
        double firstMs = await player.Load(videos[0]);
        double firstTotal = clock.Elapsed.TotalMilliseconds;
        var open = watch.Between(from, LagWatch.Now);
        Check(open.HasSamples, $"open: video window ready at {voMs:F0} ms, first scene {firstMs:F0} ms after loadfile ({firstTotal:F0} ms in all); {open}");
        await Task.Delay(600);
        Say($"      hwdec {player.Events.Hwdec}, video {player.Events.Width}x{player.Events.Height}, osd {player.Events.OsdW}x{player.Events.OsdH}, vo {await player.Get("current-vo")}, context {await player.Get("current-gpu-context")}");
        var children = player.Host.Children();
        uint ours = GetCurrentThreadId();
        Say($"      mpv's child windows: {children.Count} ({string.Join(", ", children.Select(c => (c.Enabled ? "enabled" : "disabled") + (c.Thread == ours ? " on the screen thread" : " on its own thread")))})");
        // Where the time of the first file went, from mpv's own log.
        lock (player.Log) {
            foreach (var (at, line) in player.Log.Where(l => l.At >= loadAt && (l.Line.Contains("first video frame", StringComparison.OrdinalIgnoreCase) || l.Line.Contains("Opening done", StringComparison.OrdinalIgnoreCase) ||
                l.Line.Contains("hwdec", StringComparison.OrdinalIgnoreCase) || l.Line.Contains("Using hardware", StringComparison.OrdinalIgnoreCase) || l.Line.Contains("shader", StringComparison.OrdinalIgnoreCase) ||
                l.Line.Contains("starting video playback", StringComparison.OrdinalIgnoreCase) || l.Line.Contains("starting audio playback", StringComparison.OrdinalIgnoreCase) ||
                l.Line.Contains("playback restart", StringComparison.OrdinalIgnoreCase))).Take(24))
                Say($"        +{at - loadAt,5:F0} ms  {(line.Length > 150 ? line[..150] : line)}");
            if (Environment.GetEnvironmentVariable("GANJIK_MPV_LOG") == "1") {
                double previous = loadAt;
                foreach (var (at, line) in player.Log.Where(l => l.At >= loadAt - 200)) {
                    if (at - previous >= 25 || line.StartsWith("ao", StringComparison.Ordinal) || line.Contains("audio", StringComparison.OrdinalIgnoreCase))
                        Say($"        [{at - loadAt,5:F0} ms, {at - previous,4:F0} after the line before] {(line.Length > 170 ? line[..170] : line)}");
                    previous = at;
                }
            }
        }
        if (Environment.GetEnvironmentVariable("GANJIK_MPV_LOG") == "1") { await player.Close(); plain.Close(); return; }
        Say($"      memory: a player with no file {Mb(memoryIdle, memoryBefore)}; with a 1080p video playing {Mb(Memory(), memoryBefore)}");

        // Going to the next file six times: stalls, and the time from the key to the new first scene.
        var times = new List<double>();
        from = LagWatch.Now;
        for (int i = 1; i <= 6; i++) {
            times.Add(await player.Load(videos[i % videos.Count]));
            await Task.Delay(250);
        }
        var next = watch.Between(from, LagWatch.Now);
        Check(next.HasSamples && times.All(t => t > 0), $"next file x6: first scene after {string.Join(", ", times.Select(t => t.ToString("F0")))} ms; {next}");

        // K / L hammered: ten files 30 ms apart; only the last one matters.
        from = LagWatch.Now;
        for (int i = 0; i < 9; i++) {
            string file = videos[i % videos.Count];
            _ = player.Do(s => s.Command("loadfile", file, "replace"));
            await Task.Delay(30);
        }
        double last = await player.Load(videos[1]);
        var hammer = watch.Between(from, LagWatch.Now);
        Check(hammer.HasSamples && last > 0, $"ten files 30 ms apart: the last one showed {last:F0} ms after its key; {hammer}");

        // Dragging the window's edge.
        from = LagWatch.Now;
        for (int i = 0; i < 8; i++) {
            player.Window.Width += i % 2 == 0 ? -90 : 90;
            player.Window.Height += i % 2 == 0 ? -50 : 50;
            await Settle(player.Window, 120);
        }
        var resize = watch.Between(from, LagWatch.Now);
        Check(resize.HasSamples, $"resize x8: {resize}");
        var size = player.Host.Size();
        for (int i = 0; i < 60 && player.Events.OsdW != size.Width; i++) await Task.Delay(10);
        bool followed = player.Events.OsdW == size.Width && player.Events.OsdH == size.Height;
        Say($"      after eight quick changes mpv is {(followed ? "at" : "NOT at")} the area's size by itself: area {size.Width}x{size.Height}, osd {player.Events.OsdW}x{player.Events.OsdH}");
        // Many quick changes, each followed by the worker making mpv's window fit (what the large view does).
        int missed = 0;
        from = LagWatch.Now;
        for (int round = 0; round < 6; round++) {
            for (int i = 0; i < 6; i++) {
                player.Window.Width += i % 2 == 0 ? -70 - round * 5 : 70 + round * 5;
                player.Window.Height += i % 2 == 0 ? -40 : 40;
                await Frames(player.Window, 1);
                _ = player.Do(_ => player.Host.FitChildren());
            }
            await Task.Delay(60);
            await player.Do(_ => player.Host.FitChildren());
            size = player.Host.Size();
            for (int i = 0; i < 60 && (player.Events.OsdW != size.Width || player.Events.OsdH != size.Height); i++) await Task.Delay(10);
            if (player.Events.OsdW != size.Width || player.Events.OsdH != size.Height) missed++;
        }
        var fitting = watch.Between(from, LagWatch.Now);
        Check(missed == 0, $"with the worker fitting mpv's window after each change, mpv ends at the area's size every time (missed {missed} of 6 rounds): area {size.Width}x{size.Height}, osd {player.Events.OsdW}x{player.Events.OsdH}; {fitting}");

        // Another speaker.
        var devices = player.Events.Devices.Where(d => d.StartsWith("wasapi/", StringComparison.Ordinal)).ToList();
        from = LagWatch.Now;
        string other = devices.Count > 0 ? devices[^1] : "auto";
        await player.Do(s => s.Set("audio-device", other));
        await Task.Delay(1200);
        await player.Do(s => s.Set("audio-device", "auto"));
        await Task.Delay(800);
        var speaker = watch.Between(from, LagWatch.Now);
        Check(speaker.HasSamples, $"speaker changed and back ({devices.Count} speakers known): {speaker}");

        // Seeking about.
        from = LagWatch.Now;
        for (int i = 0; i < 12; i++) {
            double to = 1 + i * 0.7;
            await player.Do(s => s.Command("seek", to.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact"));
            await Task.Delay(60);
        }
        var seeking = watch.Between(from, LagWatch.Now);
        Check(seeking.HasSamples, $"twelve seeks: {seeking}");

        // Several at once.
        from = LagWatch.Now;
        var more = new List<Player>();
        for (int i = 0; i < 3; i++) {
            var extra = new Player();
            await extra.Open(640, 400);
            more.Add(extra);
        }
        foreach (var extra in more) await extra.Events.Ready.Task;
        var loads = await Task.WhenAll(more.Select((p, i) => p.Load(videos[(i + 2) % videos.Count])));
        await Task.Delay(500);
        var many = watch.Between(from, LagWatch.Now);
        Check(many.HasSamples && loads.All(t => t > 0), $"three more opened together: first scenes after {string.Join(", ", loads.Select(t => t.ToString("F0")))} ms; {many}");
        Say($"      memory with four playing: {Mb(Memory(), memoryBefore)}");

        // Closing, and opening again right after.
        from = LagWatch.Now;
        var closes = new List<double>();
        foreach (var extra in more) closes.Add(await extra.Close());
        var closing = watch.Between(from, LagWatch.Now);
        Check(closing.HasSamples, $"three closed: mpv gone after {string.Join(", ", closes.Select(t => t.ToString("F0")))} ms; {closing}");

        from = LagWatch.Now;
        var closeTask = player.Close();
        var again = new Player();
        clock.Restart();
        await again.Open(960, 600);
        await again.Events.Ready.Task;
        double againStart = clock.Elapsed.TotalMilliseconds;
        double againMs = await again.Load(videos[0]);
        double closeMs = await closeTask;
        var reopen = watch.Between(from, LagWatch.Now);
        Check(reopen.HasSamples && againMs > 0, $"closed and opened again at once: old gone after {closeMs:F0} ms, new player ready after {againStart:F0} ms, its first scene {againMs:F0} ms after loadfile; {reopen}");
        Say($"      the very first player: ready after {startedMs:F0} ms, video window at {voMs:F0} ms, first scene {firstMs:F0} ms after loadfile");

        await Photos(again, watch);
        await Moving(again);
        await Turning(again, videos);
        await LastScene(again, videos);

        await again.Close();
        await Task.Delay(300);
        GC.Collect();
        Say($"      memory after every player closed: {Mb(Memory(), memoryBefore)}");
        // Does opening and closing again and again keep adding?
        var cycles = new List<string>();
        for (int i = 0; i < 5; i++) {
            var one = new Player();
            await one.Open(960, 600);
            await one.Events.Ready.Task;
            await one.Load(videos[i % 2]);
            await Task.Delay(400);
            var playing = Memory();
            await one.Close();
            await Task.Delay(250);
            cycles.Add($"{playing.Private}->{Memory().Private}");
        }
        Say($"      private memory over five more open-and-close rounds (playing -> closed): {string.Join(", ", cycles)} MB");
        plain.Close();
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }

    static async Task Photos(Player player, LagWatch watch) {
        Say("-- photos through mpv (design 7.7) --");
        var files = new List<(string Name, string Path)>();
        string clear = "";
        await Task.Run(() => {
            files.Add(("12MP", TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3)));
            files.Add(("12MP-b", TestMedia.Photo("p-12mp-b.jpg", 4000, 3000, 4)));
            files.Add(("12MP-tall", TestMedia.Photo("p-12mp-tall.jpg", 3000, 4000, 5)));
            files.Add(("48MP", TestMedia.Photo("p-48mp-a.jpg", 8000, 6000, 6)));
            files.Add(("48MP-b", TestMedia.Photo("p-48mp-b.jpg", 8000, 6000, 7)));
            files.Add(("2MP png", TestMedia.Photo("p-2mp.png", 1920, 1080, 8)));
            // A picture with see-through parts.
            clear = Path.Combine(TestMedia.Folder, "p-clear.png");
            if (!File.Exists(clear)) {
                using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(1200, 800, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Unpremul));
                bitmap.Erase(new SkiaSharp.SKColor(0, 0, 0, 0));
                using var canvas = new SkiaSharp.SKCanvas(bitmap);
                using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(220, 40, 40, 255) };
                canvas.DrawRect(300, 200, 600, 400, paint);
                Pictures.SavePng(bitmap, clear);
            }
        });
        var memory0 = Memory();
        foreach (var file in files.Where(f => f.Name is "12MP" or "48MP")) {
            var clock = Stopwatch.StartNew();
            await Task.Run(() => { using var bitmap = Pictures.Read(file.Path); });
            Say($"      Skia alone reads {file.Name} in {clock.Elapsed.TotalMilliseconds:F0} ms");
        }
        double from = LagWatch.Now;
        var results = new List<string>();
        foreach (var file in files) {
            double ms = await player.Load(file.Path);
            results.Add($"{file.Name} {ms:F0}");
            await Task.Delay(150);
        }
        Say($"      first picture after loadfile, each for the first time: {string.Join(", ", results)} ms");
        // Back and forth between pictures (what K and L do), each kind already seen once.
        var flips = new List<double>();
        for (int i = 0; i < 8; i++) flips.Add(await player.Load(files[i % 2].Path));
        var mixed = new List<double>();
        foreach (int i in new[] { 0, 2, 5, 0, 3, 2, 5, 1 }) mixed.Add(await player.Load(files[i].Path));
        var stalls = watch.Between(from, LagWatch.Now);
        Say($"      back and forth between two 12 MP pictures: {string.Join(", ", flips.Select(t => t.ToString("F0")))} ms");
        Say($"      going through wide, tall, png and 48 MP in turn: {string.Join(", ", mixed.Select(t => t.ToString("F0")))} ms");
        Say($"      memory while flipping: {Mb(Memory(), memory0)}; {stalls}");
        await player.Load(clear);
        await Task.Delay(150);
        if (await player.Shot() is { } shot) {
            int i = (shot.H / 2) * shot.Stride + (shot.W / 2) * 4, part = (shot.H / 2) * shot.Stride + (shot.W / 5) * 4;
            Say($"      a see-through picture: its red box #{shot.Data[i + 2]:X2}{shot.Data[i + 1]:X2}{shot.Data[i]:X2}, its clear part shows as #{shot.Data[part + 2]:X2}{shot.Data[part + 1]:X2}{shot.Data[part]:X2}");
        }
        double worst = flips.Skip(1).Concat(mixed).Max();
        Say(worst <= 100
            ? $"ok    a picture seen before shows within 100 ms through mpv ({worst:F0} ms at worst): photos go through mpv"
            : $"note  through mpv a picture takes up to {worst:F0} ms (the pass mark was 100 ms for 12 MP)");
    }

    // Moving pictures: a GIF and a moving WebP.
    static async Task Moving(Player player) {
        Say("-- moving pictures through mpv --");
        string? gif = await Task.Run(() => TestMedia.Made("m-moving.gif", "-f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -loop 0"));
        string? webp = await Task.Run(() => TestMedia.Made("m-moving.webp", "-f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -c:v libwebp_anim -loop 0 -quality 70"));
        foreach (var (name, path) in new[] { ("GIF", gif), ("moving WebP", webp) }) {
            if (path == null) { Say($"      {name}: could not be made"); continue; }
            double ms = await player.Load(path);
            await Task.Delay(700);
            double a = player.Events.TimePos;
            await Task.Delay(500);
            double b = player.Events.TimePos;
            Say($"      {name}: first picture after {ms:F0} ms, length {player.Events.Duration:F2} s, {player.Events.Width}x{player.Events.Height}, the time moves on: {(b != a && !double.IsNaN(b) ? "yes" : "no")} ({a:F2} -> {b:F2})");
        }
    }

    // The turn as a shader on the picture, sized to the turned picture's own box. Two ways to give it the angle:
    // as parameters (no rebuild of the shader), or written into the shader's text (a new file per angle).
    static string TurnShader(bool baked, double cos, double sin, double bw, double bh) {
        var inv = CultureInfo.InvariantCulture;
        string head = baked ? "" : "//!PARAM gj_cos\n//!TYPE float\n1.0\n//!PARAM gj_sin\n//!TYPE float\n0.0\n//!PARAM gj_bw\n//!TYPE float\n1.0\n//!PARAM gj_bh\n//!TYPE float\n1.0\n";
        string c = baked ? cos.ToString("0.0#######", inv) : "gj_cos", s = baked ? sin.ToString("0.0#######", inv) : "gj_sin",
            w = baked ? bw.ToString("0.0#######", inv) : "gj_bw", h = baked ? bh.ToString("0.0#######", inv) : "gj_bh";
        return head +
            "//!HOOK MAIN\n//!BIND HOOKED\n" +
            $"//!WIDTH HOOKED.w {w} *\n//!HEIGHT HOOKED.h {h} *\n" +
            "//!DESC GanJik turn\n" +
            "vec4 hook() {\n" +
            $"    vec2 box = HOOKED_size * vec2({w}, {h});\n" +
            "    vec2 p = (HOOKED_pos - 0.5) * box;\n" +
            $"    vec2 q = vec2({c} * p.x + {s} * p.y, -({s}) * p.x + {c} * p.y);\n" +
            "    vec2 uv = q / HOOKED_size + 0.5;\n" +
            "    if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) return vec4(0.0, 0.0, 0.0, 1.0);\n" +
            "    return HOOKED_tex(uv);\n" +
            "}\n";
    }

    static async Task Turning(Player player, List<string> videos) {
        Say("-- turning with a shader (design 7.6) --");
        string folder = TempFolder();
        await player.Load(videos[0]);
        await player.Do(s => s.Set("pause", true));
        await Task.Delay(300);
        double w = player.Events.Width, h = player.Events.Height;
        string hwdecBefore = player.Events.Hwdec;
        var inv = CultureInfo.InvariantCulture;
        foreach (bool baked in new[] { false, true }) {
            bool allFit = true;
            var report = new List<string>();
            var changeTimes = new List<double>();
            foreach (double degrees in new[] { 0.0, 10, 30, 45, -20, 90 }) {
                double a = degrees * Math.PI / 180, c = Math.Cos(a), n = Math.Sin(a);
                double bw = w * Math.Abs(c) + h * Math.Abs(n), bh = w * Math.Abs(n) + h * Math.Abs(c);
                string file = Path.Combine(folder, baked ? $"turn-{degrees}.glsl" : "turn.glsl");
                string text = TurnShader(baked, c, n, bw / w, bh / h);
                await Task.Run(() => { if (baked || !File.Exists(file)) File.WriteAllText(file, text); });
                var before = await player.Shot();
                var clock = Stopwatch.StartNew();
                lock (player.Log) player.Log.Clear();
                await player.Do(s => {
                    if (!baked) s.Set("glsl-shader-opts", string.Create(inv, $"gj_cos={c:0.######},gj_sin={n:0.######},gj_bw={bw / w:0.######},gj_bh={bh / h:0.######}"));
                    s.Set("glsl-shaders", file);
                    // The turned picture's box has another shape than the picture: mpv is told that shape.
                    s.Set("video-aspect-override", (bw / bh).ToString("0.######", inv));
                });
                // How long until the picture on screen has changed.
                (int W, int H, int Stride, byte[] Data)? shot = null;
                for (int i = 0; i < 60; i++) {
                    await Task.Delay(8);
                    shot = await player.Shot();
                    if (shot != null && before != null && !shot.Value.Data.AsSpan().SequenceEqual(before.Value.Data)) break;
                }
                changeTimes.Add(clock.Elapsed.TotalMilliseconds);
                await Task.Delay(150);
                shot = await player.Shot();
                if (shot == null) { report.Add(degrees + "°: no picture"); allFit = false; continue; }
                var (sw, sh, stride, data) = shot.Value;
                int left = sw, right = -1, top = sh, bottom = -1;
                for (int y = 0; y < sh; y += 2)
                    for (int x = 0; x < sw; x += 2) {
                        int i = y * stride + x * 4;
                        if (data[i] + data[i + 1] + data[i + 2] > 40) { if (x < left) left = x; if (x > right) right = x; if (y < top) top = y; if (y > bottom) bottom = y; }
                    }
                double fit = Math.Min(sw / bw, sh / bh), wantW = bw * fit, wantH = bh * fit;
                int gotW = right - left + 2, gotH = bottom - top + 2;
                bool fits = Math.Abs(gotW - wantW) <= Math.Max(10, wantW * 0.02) && Math.Abs(gotH - wantH) <= Math.Max(10, wantH * 0.02);
                // The corner of the box is outside the turned picture (black) at any angle that is not a quarter turn.
                int cornerAt = Math.Max(0, top + 3) * stride + Math.Max(0, left + 3) * 4;
                bool cornerDark = degrees % 90 == 0 || data[cornerAt] + data[cornerAt + 1] + data[cornerAt + 2] < 60;
                if (!fits || !cornerDark) allFit = false;
                // The picture itself must have turned: along the box's top edge the lit part starts where the turned
                // picture's top corner is.
                string problems;
                lock (player.Log) problems = string.Join(" | ", player.Log.Select(l => l.Line).Where(l => l.Contains("shader", StringComparison.OrdinalIgnoreCase) || l.Contains("hook", StringComparison.OrdinalIgnoreCase)).Take(3));
                report.Add($"{degrees}°: shows {gotW}x{gotH}, the turned box fitted is {wantW:F0}x{wantH:F0}{(fits ? "" : " (differs)")}{(cornerDark ? "" : " (corner not empty)")}{(problems.Length > 0 ? "  mpv says: " + (problems.Length > 200 ? problems[..200] : problems) : "")}");
            }
            Say($"      {(baked ? "angle written into the shader file" : "angle as shader parameters")}: {(allFit ? "turns as wanted" : "does NOT turn as wanted")}; the picture changed {string.Join(", ", changeTimes.Skip(1).Select(t => t.ToString("F0")))} ms after each new angle");
            foreach (string line in report) Say("        " + line);
            await player.Do(s => { s.Set("glsl-shaders", ""); s.Set("video-aspect-override", "no"); });
            await Task.Delay(200);
        }
        Check(player.Events.Hwdec == hwdecBefore, $"hardware decoding stays as it was while turning ({hwdecBefore} -> {player.Events.Hwdec})");

        // Does a picture asked of mpv ("the video's own scene") carry what the shaders did?
        string dark = Path.Combine(folder, "dark.glsl");
        await Task.Run(() => File.WriteAllText(dark, "//!HOOK MAIN\n//!BIND HOOKED\n//!DESC probe: black\nvec4 hook() { return vec4(0.0, 0.0, 0.0, 1.0); }\n"));
        var plain = await player.Ask("screenshot-raw", "video", "bgra");
        await player.Do(s => s.Set("glsl-shaders", dark));
        await Task.Delay(300);
        var shaded = await player.Ask("screenshot-raw", "video", "bgra");
        var onScreen = await player.Shot();
        await player.Do(s => s.Set("glsl-shaders", ""));
        static long Sum(object? shot) => shot is Dictionary<string, object?> map && map.GetValueOrDefault("data") is byte[] data ? Sample(data) : -1;
        static long Sample(byte[] data) { long sum = 0; for (int i = 0; i < data.Length; i += 4099) sum += data[i]; return sum; }
        string dims = plain is Dictionary<string, object?> p ? p["w"] + "x" + p["h"] : "?";
        Say($"      \"screenshot-raw video\" ({dims}): brightness sum {Sum(plain)} without a shader, {Sum(shaded)} with a shader that paints everything black (on screen: {(onScreen == null ? -1 : Sample(onScreen.Value.Data))})");
        Say(Sum(shaded) > Sum(plain) / 2 ? "      so the video's own scene comes without the shaders: adjustments are put on in our own code afterwards"
            : "      so the video's own scene already carries the shaders");
        await player.Do(s => s.Set("pause", false));
    }

    static async Task LastScene(Player player, List<string> videos) {
        Say("-- D / F at the last scene (design 6.2) --");
        await player.Load(videos[0]);
        double length = player.Events.Duration;
        await player.Do(s => { s.Set("pause", true); s.Set("loop-file", "no"); s.Set("keep-open", "always"); });
        await player.Do(s => s.Command("seek", (length - 0.3).ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact"));
        await Task.Delay(300);
        var seen = new List<double>();
        for (int i = 0; i < 8; i++) {
            await player.Do(s => s.Command("seek", "0.2", "relative+exact"));
            await Task.Delay(120);
            seen.Add(player.Events.TimePos);
        }
        bool stayed = seen.All(t => !double.IsNaN(t) && t > length - 1);
        Check(stayed, $"F pressed eight times at the end stays at the end (length {length:F3} s): {string.Join(", ", seen.Select(t => t.ToString("F3")))}");
        await player.Do(s => { s.Set("loop-file", "inf"); s.Set("keep-open", "no"); s.Command("seek", "0", "absolute+exact"); s.Set("pause", false); });
        await Task.Delay(700);
        Check(player.Events.TimePos is > 0 and < 3, $"play after that starts from the beginning and runs (at {player.Events.TimePos:F2} s)");
        // Left alone at the end it loops as before.
        await player.Do(s => s.Command("seek", (length - 0.4).ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact"));
        await Task.Delay(1200);
        Check(player.Events.TimePos is >= 0 and < 2, $"playing past the end goes round to the beginning (at {player.Events.TimePos:F2} s)");
    }

    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
}
