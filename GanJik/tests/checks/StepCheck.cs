using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// D and F in the large view (real player, a window nobody sees, made-up files): one picture at a time (the first
/// value), in videos of 30 and 60 pictures a second and in a GIF whose pictures last differently long; a time instead;
/// the ends; a key held down, which must stop when it is let go; and that the player is never said to be playing meanwhile.
/// </summary>
public static class StepCheck {
    static async Task<bool> Until(Func<bool> done, int ms = 8000) => await MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== D and F: one picture at a time ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5) { Fail("the made-up videos could not be made"); return; }
        // Twenty pictures that last 0.05, 0.1 and 0.15 seconds in turn.
        string? gif = await Task.Run(() => TestMedia.Made("m-uneven.gif",
            "-f lavfi -i testsrc2=size=320x240:rate=10:duration=2 -vf " + AlbumPlayer.Media.Ffmpeg.Quote("setpts='(floor(N/3)*0.3+if(eq(mod(N,3),0),0,if(eq(mod(N,3),1),0.05,0.15)))/TB'") + " -fps_mode passthrough -loop 0"));
        string? silent = await Task.Run(() => TestMedia.Video("v8-5fps.mp4", 1280, 720, 5, 8, sound: false));
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.UseForChecks(basic);
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        try {
            var files = new List<string> { videos[0], videos[3], videos[4] };
            if (gif != null) files.Add(gif);
            if (silent != null) files.Add(silent);
            var items = files.Select(f => new ViewerItem(f, Path.GetFileName(f), FileKinds.Of(f), new FileInfo(f).Length)).ToList();
            var plain = new Window { Width = 300, Height = 200, Content = new TextBlock { Text = "warm-up" } };
            plain.Show();
            await Settle(plain, 300);
            var window = ViewerWindows.Open(catalog, items, 0, null)!;
            Place(window, 1138, 663);
            Check(await Until(() => window.Status is { Showing: true, Motion: true }, 10000), "the first video is up");
            var engine = window.Engine!;
            int playingSaid = 0;
            bool watching = false;
            window.StatusChanged += status => { if (watching && !status.Paused) playingSaid++; };
            double At() => window.Status.PositionMs;

            async Task<List<double>> Press(string command, int times, int wait) {
                var seen = new List<double>();
                for (int i = 0; i < times; i++) { engine.Command(command); await Task.Delay(wait); seen.Add(Math.Round(At(), 1)); }
                return seen;
            }
            static string Steps(double from, List<double> seen) => string.Join(" ", seen.Select((v, i) => (v - (i == 0 ? from : seen[i - 1])).ToString("+0.#;-0.#;0")));

            // ----- one picture at a time, 30 a second -----
            // (The speaker of the first video takes about a second to open; a step asked for meanwhile comes late.)
            await Task.Delay(1500);
            engine.Seek(5000);
            await Task.Delay(400);
            engine.SetPaused(true);
            await Task.Delay(300);
            watching = true;
            double start = At();
            var forward = await Press("sceneForward", 5, 160);
            var back = await Press("sceneBack", 3, 260);
            Check(forward.Select((v, i) => Math.Abs(v - start - (i + 1) * 1000.0 / 30) < 2).All(x => x) && Math.Abs(back[^1] - forward[1]) < 2,
                $"30 a second: F five times, D three times, one picture each: from {start:F1}: {Steps(start, forward)} | {Steps(forward[^1], back)} ms");
            // Five presses at once: none is lost, none too many.
            start = At();
            for (int i = 0; i < 5; i++) engine.Command("sceneForward");
            await Task.Delay(900);
            Check(Math.Abs(At() - start - 5000.0 / 30) < 2, $"F five times at once goes five pictures ({At() - start:F1} ms)");
            start = At();
            for (int i = 0; i < 3; i++) engine.Command("sceneBack");
            await Task.Delay(1200);
            Check(Math.Abs(At() - start + 3000.0 / 30) < 2, $"D three times at once goes three pictures back ({At() - start:F1} ms)");

            // ----- a key held down: it goes on while it is held and stops when it is let go -----
            start = At();
            for (int i = 0; i < 45; i++) { engine.Command("sceneForward", repeat: i > 0); await Task.Delay(33); }
            await Task.Delay(120);
            double let = At();
            await Task.Delay(900);
            Check(let - start > 300 && At() - let < 40, $"F held for 1.5 s: {(let - start) / (1000.0 / 30):F0} pictures while held, {(At() - let) / (1000.0 / 30):F0} more after it was let go");
            start = At();
            for (int i = 0; i < 30; i++) { engine.Command("sceneBack", repeat: i > 0); await Task.Delay(33); }
            await Task.Delay(200);
            let = At();
            await Task.Delay(900);
            Check(start - let > 60 && let - At() < 40, $"D held for 1 s: {(start - let) / (1000.0 / 30):F0} pictures back while held, {(let - At()) / (1000.0 / 30):F0} more after");
            Check(playingSaid == 0 && window.Status.Paused, $"the video was never said to be playing meanwhile ({playingSaid} times)");

            // ----- the ends -----
            engine.Seek(window.Status.DurationMs - 150);
            await Task.Delay(500);
            await Press("sceneForward", 8, 120);
            await Task.Delay(300);
            double atEnd = At(), length = window.Status.DurationMs;
            Check(atEnd > length - 80 && atEnd <= length + 1, $"F at the end stays on the last picture ({atEnd / 1000:F3} of {length / 1000:F3} s)");
            var fromEnd = await Press("sceneBack", 2, 300);
            Check(fromEnd[1] < fromEnd[0] && fromEnd[0] < atEnd, $"D goes back from the last picture: {Steps(atEnd, fromEnd)} ms");
            engine.Seek(0);
            await Task.Delay(400);
            await Press("sceneBack", 3, 120);
            Check(At() < 1, $"D at the first picture stays there ({At():F1} ms)");
            var fromStart = await Press("sceneForward", 2, 160);
            Check(Math.Abs(fromStart[1] - 2000.0 / 30) < 2, $"F from the first picture: {Steps(0, fromStart)} ms");
            watching = false;
            engine.Command("play");
            Check(await Until(() => !window.Status.Paused && At() > 300, 3000), "play after stepping runs again");
            // Play asked for right after a step: it plays.
            engine.SetPaused(true);
            await Task.Delay(300);
            engine.Command("sceneForward");
            engine.Command("play");
            start = At();
            await Task.Delay(700);
            Check(!window.Status.Paused && At() - start > 300, $"Space right after F plays ({At() - start:F0} ms on, paused {window.Status.Paused})");

            // ----- a time instead of one picture -----
            engine.SetPaused(true);
            AppState.Change(AppSettings.PictureStep, 200);
            engine.Seek(5000);
            await Task.Delay(500);
            start = At();
            forward = await Press("sceneForward", 4, 250);
            back = await Press("sceneBack", 2, 250);
            Check(forward.Select((v, i) => Math.Abs(v - start - (i + 1) * 200) < 3).All(x => x) && Math.Abs(back[^1] - forward[1]) < 3, $"0.2 s a step: {Steps(start, forward)} | {Steps(forward[^1], back)} ms");
            AppState.Change(AppSettings.PictureStep, 30);
            start = At();
            forward = await Press("sceneForward", 3, 200);
            Check(Math.Abs(forward[^1] - start - 100) < 2, $"0.03 s in a video of 30 a second is one picture: {Steps(start, forward)} ms");

            // ----- 60 a second -----
            engine.Command("next");
            Check(await Until(() => window.Status is { Showing: true, Motion: true, Index: 1 }, 10000), "the 60-a-second video is up");
            engine.SetPaused(true);
            engine.Seek(3000);
            await Task.Delay(500);
            start = At();
            forward = await Press("sceneForward", 3, 200);
            Check(Math.Abs(forward[^1] - start - 100) < 2, $"0.03 s in a video of 60 a second is two pictures: {Steps(start, forward)} ms");
            AppState.Change(AppSettings.PictureStep, 0);
            start = At();
            forward = await Press("sceneForward", 4, 160);
            back = await Press("sceneBack", 2, 260);
            Check(Math.Abs(forward[^1] - start - 4000.0 / 60) < 2 && Math.Abs(back[^1] - forward[1]) < 2, $"60 a second, one picture at a time: {Steps(start, forward)} | {Steps(forward[^1], back)} ms");

            // ----- 4K: a key held down still stops when it is let go -----
            engine.Command("next");
            Check(await Until(() => window.Status is { Showing: true, Motion: true, Index: 2 }, 10000), "the 4K video is up");
            engine.SetPaused(true);
            engine.Seek(2000);
            await Task.Delay(700);
            start = At();
            for (int i = 0; i < 45; i++) { engine.Command("sceneForward", repeat: i > 0); await Task.Delay(33); }
            await Task.Delay(150);
            let = At();
            await Task.Delay(1000);
            Check(let - start > 150 && At() - let < 40, $"4K, F held for 1.5 s: {(let - start) / (1000.0 / 30):F0} pictures while held, {(At() - let) / (1000.0 / 30):F0} more after it was let go");

            // ----- a GIF whose pictures last differently long: every one is shown, forward and back -----
            if (gif != null) {
                engine.Command("next");
                Check(await Until(() => window.Status is { Showing: true, Motion: true, Index: 3 }, 10000), "the GIF is up");
                engine.SetPaused(true);
                engine.Seek(0);
                await Task.Delay(500);
                // (Each key waits until the picture before has come, so that every place is seen here.)
                async Task<(List<double> Places, string Slowest)> Walk(string command) {
                    var seen = new List<double> { Math.Round(At()) };
                    var times = new List<string>();
                    for (int i = 0; i < 24; i++) {
                        double was = At();
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        engine.Command(command);
                        if (await Until(() => Math.Abs(At() - was) > 0.5, 700)) { times.Add(clock.Elapsed.TotalMilliseconds.ToString("F0")); seen.Add(Math.Round(At())); }
                        await Task.Delay(40);
                    }
                    return (seen, string.Join(" ", times));
                }
                var (places, slowF) = await Walk("sceneForward");
                var (again, slowD) = await Walk("sceneBack");
                again.Reverse();
                Check(places.Count >= 20 && again.SequenceEqual(places), $"F through the GIF and D back show the same {places.Count} pictures (each step took {slowF} | {slowD} ms): {string.Join(" ", places)} | {string.Join(" ", again)}");
            }

            // ----- a video without sound, 5 a second -----
            if (silent != null) {
                engine.Command("next");
                Check(await Until(() => window.Status is { Showing: true, Motion: true, Index: 4 }, 10000), "the video without sound is up");
                engine.SetPaused(true);
                engine.Seek(2000);
                await Task.Delay(500);
                start = At();
                var took = System.Diagnostics.Stopwatch.StartNew();
                engine.Command("sceneForward");
                await Until(() => At() - start > 1, 1500);
                double first = took.Elapsed.TotalMilliseconds;
                await Task.Delay(100);
                took.Restart();
                engine.Command("sceneForward");
                await Until(() => At() - start > 201, 1500);
                first = took.Elapsed.TotalMilliseconds;
                engine.Command("sceneBack");
                await Task.Delay(500);
                forward = await Press("sceneForward", 2, 300);
                back = await Press("sceneBack", 2, 400);
                Check(Math.Abs(forward[^1] - start - 600) < 2 && Math.Abs(back[^1] - start - 200) < 2, $"5 a second, no sound: +200 {Steps(start + 200, forward)} | {Steps(forward[^1], back)} ms; the second step took {first:F0} ms");
            }
            // ----- the last picture of a video without sound shows for its whole time before the video goes round -----
            if (silent != null) {
                engine.Seek(7000);
                await Task.Delay(400);
                engine.Command("play");
                await Until(() => !window.Status.Paused, 2000);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                double highest = 0, lastAt = -1, roundAt = -1, first = At();
                while (clock.ElapsedMilliseconds < 2600 && roundAt < 0) {
                    double now = At();
                    if (now > highest) { highest = now; if (now >= 7790) lastAt = lastAt < 0 ? clock.Elapsed.TotalMilliseconds : lastAt; }
                    if (highest > 7300 && now < 1000) roundAt = clock.Elapsed.TotalMilliseconds;
                    await Task.Delay(8);
                }
                // What the player had then (said, to see why when it goes round early).
                var asked = new List<string>();
                foreach (string property in new[] { "current-ao", "aid", "audio-stream-silence", "audio-buffer", "loop-file", "keep-open", "keep-open-pause", "framedrop", "video-sync" }) {
                    var told = new TaskCompletionSource<string>();
                    engine.AskForChecks(property, value => told.TrySetResult(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "-"));
                    asked.Add(property + " " + (await Task.WhenAny(told.Task, Task.Delay(1000)) == told.Task ? told.Task.Result : "?"));
                }
                Say("      the player: " + string.Join(", ", asked));
                // (While it plays the place is told a few times a second only: the time it takes to go round is what is measured.
                // From 7.0 s to the end of an 8 s video is a second; without its last picture it is 0.8 s.)
                Check(roundAt > 930 && roundAt < 1400, $"5 a second, no sound, played from 7.0 s to its end: the video went round after {roundAt:F0} ms, so the last picture had its 0.2 s (from {first:F0}; highest place told {highest:F0})");
                engine.SetPaused(true);
                await Task.Delay(200);
                // Check the pictures themselves independently. Seeking while paused gives a
                // reference for each of the final five frames and the first one after the loop.
                Place(window, 640, 420);
                await Settle(window, 300);
                var samples = new Dictionary<int, RawFrame>();
                foreach (int frame in new[] { 0, 36, 37, 38, 39, 35 }) {
                    engine.Seek(frame * 200);
                    if (!await Until(() => Math.Abs(At() - frame * 200) < 2, 2500)) break;
                    await Task.Delay(100);
                    if (await ViewerChecks.Shot(window) is { } image) samples[frame] = image;
                }
                var seen = new List<int>();
                if (samples.Count == 6 && ViewerChecks.Apart(samples[39], samples[38]) > 0) {
                    engine.Command("play");
                    clock.Restart();
                    while (clock.ElapsedMilliseconds < 2600) {
                        if (await ViewerChecks.Shot(window) is not { } image) break;
                        int frame = samples.MinBy(pair => ViewerChecks.Apart(image, pair.Value)).Key;
                        if (seen.Count == 0 || seen[^1] != frame) seen.Add(frame);
                        if (frame == 0 && seen.Count > 1) break;
                        await Task.Delay(20);
                    }
                    engine.SetPaused(true);
                }
                Check(seen.Contains(39) && seen[^1] == 0, $"the final picture is visible before the loop: {string.Join(", ", seen)} ({samples.Count} references)");
                engine.Seek(7800);
                await Task.Delay(500);
                Check(window.Status.Paused && Math.Abs(At() - 7800) < 2, "the paused last picture does not loop");
                AppState.Change(AppSettings.GifEnd, AppSettings.EndStop);
                AppState.Change(AppSettings.VideoEnd, AppSettings.EndStop);
                engine.EndsChanged();
                engine.Seek(7000);
                await Task.Delay(300);
                engine.Command("play");
                bool started = await Until(() => !window.Status.Paused, 2000);
                bool stopped = started && await Until(() => window.Status.Paused && At() >= 7790, 3000);
                Check(stopped, $"a silent video set to stop stays at its end (at {At():F0}, paused {window.Status.Paused})");
            }
            window.Close();
            await Task.Delay(300);
            plain.Close();
        } finally {
            ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
        }
    }
}
