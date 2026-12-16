using System.Diagnostics;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class SeekHoverCheck {
    public static async Task Run() {
        if (await NightCheck.Open() is not { } room) return;
        try {
            foreach (string name in new[] { "short", "long", "k4" }) {
                string? file = await Task.Run(() => name switch {
                    "short" => TestMedia.Video("v1-1080p30.mp4", 1920, 1080, 30, 20),
                    "long" => TestMedia.Video("seekhover-hour.mp4", 1920, 1080, 10, 3600, defaultKeyInterval: true, timeoutMs: 360000),
                    _ => TestMedia.Video("seekhover-4k.mp4", 3840, 2160, 30, 300)
                        ?? TestMedia.Video("seekhover-4k.mp4", 3840, 2160, 30, 300, codec: "mpeg4")
                });
                if (file == null) {
                    if (name == "k4") Say("SKIP k4: both h264_mf and mpeg4 failed to encode the video");
                    else Fail("Could not create " + name);
                    continue;
                }
                var item = new ViewerItem(file, Path.GetFileName(file), FileKinds.Of(file), new FileInfo(file).Length);
                var window = ViewerWindows.Open(room.Catalog, [item], 0, null)!;
                try {
                    Place(window, 960, 600);
                    if (!await MadeUp.Until(() => window.Status is { Showing: true, Motion: true } && window.Engine is { SeekLine.IsEmpty: false }, 15000)) {
                        Fail("Could not open " + name);
                        continue;
                    }
                    await Measure(window, name, false);
                    await Measure(window, name, true);
                } finally {
                    var ended = window.Engine?.Ended;
                    window.Close();
                    if (ended != null) await ended;
                }
            }
        } finally {
            await NightCheck.Close(room);
        }
    }

    static async Task Measure(ViewerWindow window, string name, bool paused) {
        string label = name + (paused ? " paused" : " playing");
        void Report(string key, double value) => Say(FormattableString.Invariant($"MEASURE {label} {key}={value:0.######}"));
        var engine = window.Engine!;
        engine.SetPaused(paused);
        if (!await MadeUp.Until(() => window.Status.Paused == paused, 8000)) {
            Fail("Could not start " + label);
            return;
        }
        if (!paused) await Task.Delay(3000);
        var bar = engine.SeekLine;
        int X(double fraction) => (int)Math.Round(bar.Left + bar.Width * fraction);
        int y = (int)Math.Round(bar.Top + bar.Height / 2);
        void Move(double x, double top) => engine.Mouse(new HostMouseEvent(HostMouse.Move, (int)Math.Round(x), (int)Math.Round(top)));
        var area = engine.AreaSize;
        Move(area.Width / 2, area.Height / 2);
        if (!paused) {
            long idle = (await engine.SeekHoverForChecks()).Drops;
            await Task.Delay(2000);
            Report("idleDrops", (await engine.SeekHoverForChecks()).Drops - idle);
        }

        // Use absolute deadlines so the time to read each sample does not accumulate.
        var clock = Stopwatch.StartNew();
        async Task WaitUntil(int ms) {
            int delay = ms - (int)clock.ElapsedMilliseconds;
            if (delay > 0) await Task.Delay(delay);
        }
        for (int ms = 16; ms < 316; ms += 16) {
            await WaitUntil(Math.Min(ms, 300));
            double f = Math.Min(ms, 300) / 300.0;
            Move(area.Width / 2 * (1 - f) + X(.4) * f, area.Height / 2 * (1 - f) + (y - 60) * f);
        }
        clock.Restart();
        Move(X(.4), y);
        var previous = await engine.SeekHoverForChecks();
        while (!previous.Shown && clock.ElapsedMilliseconds < 4000) {
            await Task.Delay(5);
            previous = await engine.SeekHoverForChecks();
        }
        long first = clock.ElapsedMilliseconds;
        Report("firstMs", previous.Shown && first <= 4000 ? first : -1);

        int samples = 0, shown = 0, hides = 0, tipMoves = 0, stale = 0, updates = 0;
        bool seen = previous.Shown;
        double? lastStamp = previous.Stamp;
        long drops = previous.Drops;
        Task? sweepShot = null;
        async Task Step(int x, int deadline, bool reversed) {
            Move(x, y);
            await WaitUntil(deadline);
            var current = await engine.SeekHoverForChecks();
            seen |= current.Shown;
            if (seen) samples++;
            if (current.Shown) shown++;
            if (previous.Shown && !current.Shown) hides++;
            if (previous.TipTop is double a && current.TipTop is double b && a != b) tipMoves++;
            if (current.Stamp is double stamp) {
                if (lastStamp.HasValue && lastStamp != stamp) updates++;
                lastStamp = stamp;
                if (reversed && previous.Stamp is double old && current.Target is double target
                    && previous.Target is double before && Math.Abs(stamp - target) > Math.Abs(old - before)) stale++;
            }
            previous = current;
            if (!paused && sweepShot == null && deadline >= 1100)
                sweepShot = ViewerChecks.Save(window, $"seekhover-{name}-sweep");
        }
        async Task Sweep(double from, double to, int start, int length) {
            int count = (int)Math.Round(length / 16.0);
            for (int i = 1; i <= count; i++) {
                double f = (double)i / count;
                await Step(X(from + (to - from) * f), start + (int)Math.Round(length * f), start > 0);
            }
        }
        clock.Restart();
        await Sweep(.4, .8, 0, 1500);
        await Sweep(.8, .3, 1500, 1000);
        for (int x = X(.3) + 1; x <= X(.32); x++)
            await Step(x, 2500 + 16 * (x - X(.3)), true);
        Report("sweepMs", clock.ElapsedMilliseconds);
        Report("sweepDrops", previous.Drops - drops);
        Report("shownRatio", samples == 0 ? 0 : (double)shown / samples);
        Report("hides", hides);
        Report("tipMoves", tipMoves);
        Report("stale", stale);
        Report("updates", updates);

        await Task.Delay(1500);
        var rest = await engine.SeekHoverForChecks();
        Check(seen || rest.Shown, label + " preview appears");
        Check(rest.Shown, label + " preview visible at rest");
        Report("restErrMs", rest.Stamp is double time && rest.Target is double pointed ? Math.Abs(time - pointed) : -1);
        Report("restPrecise", rest.Precise ? 1 : 0);
        if (paused) return;
        if (sweepShot != null) await sweepShot;
        await ViewerChecks.Save(window, $"seekhover-{name}-rest");
        clock.Restart();
        Move(X(.32), y - 12);
        bool hidden = false;
        do {
            hidden |= !(await engine.SeekHoverForChecks()).Shown;
            await Task.Delay(5);
        } while (clock.ElapsedMilliseconds < 200);
        Move(X(.32), y);
        Report("leftHide", hidden ? 1 : 0);
    }
}
