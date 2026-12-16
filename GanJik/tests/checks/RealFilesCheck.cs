using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The large view with real local sample test media. Every file is opened;
/// videos are played, sought, stepped, turned, adjusted and saved from. Windows
/// stay hidden and no sound is made; nothing is written into that folder (records and saved pictures go to a folder of
/// the check's own). Another folder: GANJIK_REAL.
/// </summary>
public static class RealFilesCheck {
    static async Task<bool> Until(Func<bool> done, int ms = 8000) => await MadeUp.Until(done, ms);

    static Task<object?> Ask(ViewerEngine engine, string property) {
        var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.AskForChecks(property, value => done.TrySetResult(value));
        return Task.WhenAny(done.Task, Task.Delay(3000).ContinueWith(_ => (object?)null)).Unwrap();
    }

    static double Number(object? value) => value switch { double d => d, long l => l, _ => -1 };

    // What the graphics card spends on one scene, as mpv itself counts it (vo-passes): the whole, and the biggest parts.
    static async Task<string> Passes(ViewerEngine engine) {
        if (await Ask(engine, "vo-passes") is not Dictionary<string, object?> all || all.GetValueOrDefault("fresh") is not List<object?> fresh) return "no pass times";
        var parts = fresh.OfType<Dictionary<string, object?>>().Select(p => (Name: p.GetValueOrDefault("desc") as string ?? "?", Ms: Number(p.GetValueOrDefault("avg")) / 1e6)).ToList();
        return $"{parts.Sum(p => p.Ms):F1} ms a scene on the graphics card ({string.Join(", ", parts.OrderByDescending(p => p.Ms).Take(4).Select(p => $"{p.Name} {p.Ms:F1}"))})";
    }

    // What the player draws in the window, made smaller (to look at afterwards).
    static async Task Picture(ViewerWindow window, string name, int most = 1100) {
        var done = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Engine!.WindowShot(frame => done.TrySetResult(frame));
        var frame = await done.Task;
        if (frame == null) { Say("      (no picture for " + name + ")"); return; }
        string file = Path.Combine(OutFolder, name + ".jpg");
        await Task.Run(() => {
            Directory.CreateDirectory(OutFolder);
            using var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            for (int y = 0; y < frame.Height; y++) System.Runtime.InteropServices.Marshal.Copy(frame.Data, y * frame.Stride, bitmap.GetPixels() + y * bitmap.RowBytes, frame.Width * 4);
            double scale = Math.Min(1, most / (double)Math.Max(frame.Width, frame.Height));
            using var small = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(frame.Width * scale)), Math.Max(1, (int)(frame.Height * scale))), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var image = SKImage.FromBitmap(small ?? bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
    }


    public static async Task Run(bool ratesOnly = false) {
        Say("== the large view with the sample media files (hidden windows, no sound) ==");
        if (TestMedia.RealFolder() is not { } folder) { Say("      (no sample media folder: skipped)"); return; }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string saves = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "real-saves");
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether);
        AppState.UseForChecks(basic);
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => {
            ViewerSetup.PutFonts(opened.Paths);
            MpvLibrary.EnsureLoaded();
            catalog.UseToolsForChecks(TestMedia.Ffmpeg(), TestMedia.Ffprobe());
        });
        ViewerSetup.NewFilesFolderForChecks = saves;
        ViewerWindow.StartMutedForChecks = true;
        ViewerWindow.TreatAsActive = true;
        bool measured = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
        var inv = CultureInfo.InvariantCulture;
        try {
            // The folder and the folders in it, read the way the folder window reads them.
            var folders = new List<string> { folder };
            folders.AddRange(await Task.Run(() => Directory.GetDirectories(folder)));
            var items = new List<ViewerItem>();
            foreach (string one in folders) {
                catalog.Open(one);
                if (!await Until(() => catalog.Listings.Find(one) != null, 10000)) { Fail("the folder could not be read: " + one); continue; }
                var listing = catalog.Listings.Find(one)!;
                foreach (var file in listing.Files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                    if (file.Kind is MediaKind.Photo or MediaKind.Video or MediaKind.Animation) items.Add(new ViewerItem(PathText.Join(one, file.Name), file.Name, file.Kind, file.Size));
            }
            Say($"      {items.Count} files to look at: {items.Count(i => i.Kind == MediaKind.Video)} videos, {items.Count(i => i.Kind == MediaKind.Animation)} moving pictures, {items.Count(i => i.Kind == MediaKind.Photo)} photos");
            if (items.Count == 0) { Fail("nothing to open"); return; }
            // The album and the viewer have different readers. A thumbnail alone cannot verify playback.
            var heic = items.FirstOrDefault(i => i.Name.EndsWith(".heic", StringComparison.OrdinalIgnoreCase));
            if (!ratesOnly && heic != null && PathText.Parent(heic.Path) is { } parent) {
                var album = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(parent));
                Place(album, 960, 663);
                album.Show();
                try {
                    if (await Until(() => album.Tiles.Tiles.Any(t => t.Path == heic.Path), 15000)) {
                        var tile = album.Tiles.Tiles.First(t => t.Path == heic.Path);
                        album.Tiles.Reveal(album.Tiles.Tiles.ToList().IndexOf(tile));
                        var key = Catalog.MemoryKeyOf(tile);
                        await Until(() => catalog.Tiles.Get(key) != null, 15000);
                        var size = catalog.Tiles.Get(key)?.PixelSize;
                        Check(size is { Width: > 0, Height: > 0 }, $"HEIC album thumbnail: {size}");
                        await Settle(album);
                        await Snap(album, "real-heic-album");
                    } else Fail("HEIC missing from album");
                } finally { album.Close(); }
            }

            var plain = new Window { Width = 300, Height = 200, Content = new TextBlock { Text = "warm-up" } };
            plain.Show();
            await Settle(plain, 400);
            long memoryBefore = Process.GetCurrentProcess().PrivateMemorySize64 / 1048576;

            var window = ViewerWindows.Open(catalog, items, 0, null)!;
            Place(window, 1138, 663);
            await Until(() => window.Status.Showing || window.Status.Failed, 15000);
            var engine = window.Engine!;
            await Until(() => engine.AreaSize.Width > 0, 5000);
            var area = engine.AreaSize;
            Say($"      video area {area.Width}x{area.Height}");

            // GANJIK_REAL_ONLY=<part of a name>: only the videos whose name has it, and only their own part (a quick run).
            string only = Environment.GetEnvironmentVariable("GANJIK_REAL_ONLY") ?? "";

            // ----- every file, one after the other -----
            double from = LagWatch.Now;
            var clock = new Stopwatch();
            int failed = 0, slow = 0, pictures = 0;
            var times = new List<double>();
            for (int i = 0; i < items.Count && only.Length == 0; i++) {
                var item = items[i];
                clock.Restart();
                if (i > 0) engine.Show(i);
                int at = i;
                bool up = await Until(() => window.Status.Index == at && (window.Status.Showing || window.Status.Failed), 15000);
                double ms = clock.Elapsed.TotalMilliseconds;
                var status = window.Status;
                if (!up || status.Failed) failed++;
                else if (i > 0) { times.Add(ms); if (ms > 500) slow++; }
                await Task.Delay(item.Kind == MediaKind.Photo ? 120 : 450);
                status = window.Status;
                string size = "", codec = "", hardware = "", shade = "";
                if (await Ask(engine, "video-params") is Dictionary<string, object?> v)
                    size = $"{Number(v.GetValueOrDefault("w")):F0}x{Number(v.GetValueOrDefault("h")):F0} {v.GetValueOrDefault("pixelformat")} {v.GetValueOrDefault("primaries")}/{v.GetValueOrDefault("gamma")}{(Number(v.GetValueOrDefault("rotate")) > 0 ? " stored turned " + Number(v.GetValueOrDefault("rotate")) + "°" : "")}";
                if (item.Kind != MediaKind.Photo) {
                    codec = (await Ask(engine, "video-codec") as string ?? "").Split(' ')[0] + " " + Number(await Ask(engine, "container-fps")).ToString("0.##", inv) + "fps";
                    hardware = await Ask(engine, "hwdec-current") as string ?? "";
                }
                if (pictures < 14 && (item.Kind != MediaKind.Photo || i % 5 == 0 || item.Name.EndsWith(".heic", StringComparison.OrdinalIgnoreCase))) { await Picture(window, $"real-{i:00}"); shade = " [picture real-" + i.ToString("00", inv) + "]"; pictures++; }
                Say($"      {i,2} {(up && !status.Failed ? "ok  " : "FAIL")} {ms,5:F0} ms  {item.Kind,-9} {TimeText.Size(item.Size),7}  {size}  {codec} {(hardware.Length > 0 ? "hw " + hardware : "")}  {(status.Motion ? TimeText.Length(status.DurationMs) + (status.HasSound ? " sound" : " silent") : "still")}  shape {status.UprightAspect:F3}  \"{item.Name}\"{shade}");
            }
            var walk = watch.Between(from, LagWatch.Now);
            if (only.Length == 0) Check(failed == 0, $"every file opens ({items.Count - failed} of {items.Count})");
            if (only.Length == 0) Say($"      the screen while going through all of them: {walk}");
            long memoryWalked = Process.GetCurrentProcess().PrivateMemorySize64 / 1048576;
            if (times.Count > 0) Say($"      another file on screen after: median {times.OrderBy(t => t).ElementAt(times.Count / 2):F0} ms, longest {times.Max():F0} ms, over half a second {slow}x");

            // ----- each video: playing, seeking, scene steps, the small pictures of the seek bar, turning, adjusting, saving -----
            for (int i = 0; i < items.Count; i++) {
                if (items[i].Kind != MediaKind.Video) continue;
                if (only.Length > 0 && !items[i].Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var item = items[i];
                int at = i;
                engine.Show(i);
                if (!await Until(() => window.Status.Index == at && window.Status.Showing, 15000)) { Fail("did not come up again: " + item.Name); continue; }
                Say($"   -- {item.Name} ({TimeText.Size(item.Size)}, {TimeText.Length(window.Status.DurationMs)})");
                double length = window.Status.DurationMs;

                if (ratesOnly) {
                    foreach (int playRate in new[] { 1, 2 }) {
                        engine.Command(playRate == 1 ? "speedReset" : "double");
                        engine.Seek(0);
                        engine.SetPaused(false);
                        Check(await Until(() => window.Status.Speed == playRate), $"speed set to {playRate}");
                        await Task.Delay(600);
                        var before = Number(await Ask(engine, "frame-drop-count"));
                        double pos = window.Status.PositionMs;
                        clock.Restart();
                        await Task.Delay(3000);
                        double seconds = clock.Elapsed.TotalSeconds;
                        double advanced = (window.Status.PositionMs - pos) / 1000;
                        var lastCount = Number(await Ask(engine, "frame-drop-count"));
                        string lost = before < 0 || lastCount < before || advanced <= 0 ? "counter reset or unavailable" : $"{lastCount - before}";
                        Say($"      {playRate}x: {advanced:F2} video s in {seconds:F2} s, {lost} dropped, raw {before}..{lastCount}, " + await Passes(engine));
                        await Picture(window, $"rates-{i:00}-{playRate}");
                    }
                    engine.Command("speedReset");
                    continue;
                }

                // Playing for three seconds: does the time keep up with the clock, and are scenes left out?
                await Task.Delay(600);
                double droppedBefore = Number(await Ask(engine, "frame-drop-count")), lateBefore = Number(await Ask(engine, "vo-delayed-frame-count"));
                double t0 = window.Status.PositionMs;
                from = LagWatch.Now;
                clock.Restart();
                await Task.Delay(3000);
                double wall = clock.Elapsed.TotalMilliseconds, played = window.Status.PositionMs - t0;
                double dropped = Number(await Ask(engine, "frame-drop-count")) - droppedBefore, late = Number(await Ask(engine, "vo-delayed-frame-count")) - lateBefore;
                double shown = Number(await Ask(engine, "estimated-vf-fps")), wanted = Number(await Ask(engine, "container-fps"));
                var playing = watch.Between(from, LagWatch.Now);
                bool keptUp = Math.Abs(played - wall) < 400 || length < 4000;
                // (Scenes left out are told, not judged: a hidden window is not shown by Windows the way a visible one is.)
                Say("      as it is: " + await Passes(engine) + $"; memory (private) {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
                // A video stored bigger than it is shown here: "draw big videos the light way" against the fine way.
                double storedWide = Number(await Ask(engine, "width")), storedHigh = Number(await Ask(engine, "height"));
                bool big = storedWide * storedHigh > area.Width * area.Height * 1.2;
                if (big) {
                    // While the card is busy the player also draws smaller on its own (EaseWhenBusy), whichever way is chosen:
                    // that is held off here, so the two plans are those of this setting alone.
                    bool easing = AppState.Settings.Get(AppSettings.EaseWhenBusy);
                    AppState.UseForChecks(AppState.Settings.With(AppSettings.EaseWhenBusy, false).With(AppSettings.LightDrawing, false));
                    await Until(() => engine.DrawPlanForChecks == DrawPlan.Fine, 2000);
                    await Task.Delay(1500);
                    var planFine = engine.DrawPlanForChecks;
                    Say($"      the fine way ({storedWide:F0}x{storedHigh:F0} shown in {area.Width:F0}x{area.Height:F0}): " + await Passes(engine));
                    AppState.UseForChecks(AppState.Settings.With(AppSettings.LightDrawing, true));
                    await Until(() => engine.DrawPlanForChecks.Plain, 2000);
                    await Task.Delay(300);
                    var planLight = engine.DrawPlanForChecks;
                    AppState.UseForChecks(AppState.Settings.With(AppSettings.EaseWhenBusy, easing));
                    Check(planLight.Plain && planFine == DrawPlan.Fine,
                        $"a video bigger than it is shown is drawn the light way{(planLight.Smaller ? $", made {planLight.Part} of its size first" : "")}, and the fine way when the setting is off ({planLight} / {planFine})");
                    await Task.Delay(600);
                }
                Check(keptUp, $"plays at its speed: {played / 1000:F2} s of video in {wall / 1000:F2} s, {dropped:F0} scenes left out and {late:F0} late of about {(wanted > 0 ? wanted : shown) * 3:F0} ({shown:F1} a second shown); screen {playing.LongestMs:F0} ms");

                // Seeking to three places.
                var seeks = new List<string>();
                foreach (double part in new[] { 0.3, 0.7, 0.05 }) {
                    double target = length * part;
                    clock.Restart();
                    engine.Seek(target);
                    bool there = await Until(() => Math.Abs(window.Status.PositionMs - target) < 1500, 8000);
                    seeks.Add(there ? clock.Elapsed.TotalMilliseconds.ToString("F0", inv) : "never");
                }
                Check(!seeks.Contains("never"), $"seeks to 30%, 70% and 5%: there after {string.Join(", ", seeks)} ms");

                // One scene forward five times, back three times.
                engine.SetPaused(true);
                await Task.Delay(300);
                var places = new List<double> { window.Status.PositionMs };
                var stepTimes = new List<double>();
                foreach (string command in new[] { "sceneForward", "sceneForward", "sceneForward", "sceneForward", "sceneForward", "sceneBack", "sceneBack", "sceneBack" }) {
                    double before = window.Status.PositionMs;
                    clock.Restart();
                    engine.Command(command);
                    await Until(() => Math.Abs(window.Status.PositionMs - before) > 1, 4000);
                    stepTimes.Add(clock.Elapsed.TotalMilliseconds);
                    await Task.Delay(60);
                    places.Add(window.Status.PositionMs);
                }
                bool forward = places.Take(6).Zip(places.Skip(1).Take(5), (a, b) => b > a).All(x => x), back = places.Skip(5).Zip(places.Skip(6), (a, b) => b < a).All(x => x);
                Check(forward && back && Math.Abs(places[^1] - places[2]) < 60, $"F five times and D three times: {string.Join(" ", places.Select(p => (p / 1000).ToString("F2", inv)))} s; a step shows after {stepTimes.Min():F0}-{stepTimes.Max():F0} ms");

                // The seek bar's small picture at three places.
                var line = engine.SeekLine;
                var previews = new List<string>();
                foreach (double part in new[] { 0.2, 0.6, 0.9 }) {
                    engine.Mouse(new AlbumPlayer.Windows.HostMouseEvent(AlbumPlayer.Windows.HostMouse.Move, (int)(area.Width / 2), (int)(area.Height / 2)));
                    await Task.Delay(120);
                    clock.Restart();
                    engine.Mouse(new AlbumPlayer.Windows.HostMouseEvent(AlbumPlayer.Windows.HostMouse.Move, (int)(line.Left + line.Width * part), (int)line.Top + 2));
                    bool came = await Until(() => engine.PreviewReadyForChecks, 6000);
                    previews.Add(came ? clock.Elapsed.TotalMilliseconds.ToString("F0", inv) : "never");
                    if (part == 0.6) await Picture(window, $"real-{i:00}-preview");
                }
                Check(!previews.Contains("never"), $"the seek bar's small picture comes after {string.Join(", ", previews)} ms");
                Say($"      memory (private) with this video playing and the second player up: {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
                engine.Mouse(new AlbumPlayer.Windows.HostMouseEvent(AlbumPlayer.Windows.HostMouse.Move, (int)(area.Width / 2), (int)(area.Height / 3)));

                // Turned, then adjusted while playing (the shaders run on every scene: this is the heavy part).
                for (int k = 0; k < 3; k++) { engine.Command("turnRight"); await Task.Delay(120); }
                await Task.Delay(250);
                await Picture(window, $"real-{i:00}-turned");
                engine.Command("turnReset");
                // One adjustment more at a time, to see which of them a graphics card can't keep up with.
                engine.Seek(Math.Min(length * 0.2, Math.Max(0, length - 12000)));
                engine.SetPaused(false);
                foreach (bool lightWay in big ? new[] { true, false } : new[] { true }) {
                    if (!lightWay) {
                        // The same once more the fine way, to see what the light way saves.
                        AppState.UseForChecks(AppState.Settings.With(AppSettings.LightDrawing, false));
                        await Task.Delay(600);
                    }
                    foreach (var (what, commands) in new (string, string[])[] {
                        ("brighter", ["brighter", "brighter", "brighter", "brighter", "brighter"]), ("and more contrast", ["contrastUp", "contrastUp"]), ("and sharper", ["sharpen"]), ("and turned 20°", ["turnRight", "turnRight"]) }) {
                        // Use the same interval after every change. A seek and a loop can reset the raw counters.
                        engine.SetPaused(true);
                        await Until(() => window.Status.Paused);
                        engine.Seek(0);
                        await Until(() => window.Status.PositionMs < 250);
                        foreach (string command in commands) { engine.Command(command); await Task.Delay(40); }
                        engine.SetPaused(false);
                        await Task.Delay(800);
                        droppedBefore = Number(await Ask(engine, "frame-drop-count"));
                        lateBefore = Number(await Ask(engine, "vo-delayed-frame-count"));
                        double start = window.Status.PositionMs;
                        from = LagWatch.Now;
                        await Task.Delay(2500);
                        double end = window.Status.PositionMs;
                        var after = Number(await Ask(engine, "frame-drop-count"));
                        var lateAfter = Number(await Ask(engine, "vo-delayed-frame-count"));
                        playing = watch.Between(from, LagWatch.Now);
                        var plan = engine.DrawPlanForChecks;
                        string wayNow = !big ? "" : plan.Smaller ? $" (light, {plan.Part} first)" : plan.Plain ? " (light)" : " (fine)";
                        string report = after < droppedBefore || lateAfter < lateBefore || droppedBefore < 0 || lateBefore < 0 || end <= start
                            ? "counters reset or unavailable"
                            : $"{after - droppedBefore:F0} scenes left out and {lateAfter - lateBefore:F0} late";
                        Say($"      {what}{wayNow}, seek to start then {start:F0}..{end:F0} ms: {report}, raw {droppedBefore}..{after}; screen {playing.LongestMs:F0} ms; {await Passes(engine)}");
                        if (what == "and sharper" && lightWay) await Picture(window, $"real-{i:00}-adjusted");
                    }
                    engine.Command("turnReset");
                    engine.Command("brightnessReset");
                    await Task.Delay(400);
                }
                if (big) AppState.UseForChecks(AppState.Settings.With(AppSettings.LightDrawing, true));

                // Automatic adjustment, and back.
                engine.SetPaused(true);
                await Task.Delay(300);
                clock.Restart();
                engine.Command("autoAdjust");
                // It either finds numbers, or says there is nothing to fix; it must not say it could not.
                bool auto = await Until(() => window.Status.CanUndoAuto || engine.NoteForChecks == ViewerTexts.AutoNothing.Now || engine.NoteForChecks == ViewerTexts.AutoFailed.Now, 12000);
                bool found = window.Status.CanUndoAuto;
                Check(auto && engine.NoteForChecks != ViewerTexts.AutoFailed.Now, $"automatic adjustment answered after {clock.Elapsed.TotalMilliseconds:F0} ms: " + (found ? $"brightness {Light.Level(window.Status.Adjust.Brightness)}, contrast {window.Status.Adjust.Contrast}, color {window.Status.Adjust.Saturation}, warmth {window.Status.Adjust.Temperature}" : "\"" + engine.NoteForChecks + "\""));
                if (found) { await Picture(window, $"real-{i:00}-auto"); engine.Command("autoAdjust"); await Task.Delay(250); }

                // Save the scene as a new JPG (to the check's own folder).
                string? last = engine.LastSaved;
                clock.Restart();
                engine.Command("saveJpg");
                bool saved = await Until(() => engine.LastSaved != null && engine.LastSaved != last, 15000);
                double saveMs = clock.Elapsed.TotalMilliseconds;
                if (saved && engine.LastSaved is { } file) {
                    var (w, h, bytes) = await Task.Run(() => { using var codec = SKCodec.Create(file); return (codec.Info.Width, codec.Info.Height, new FileInfo(file).Length); });
                    double shape = (double)w / h;
                    Check(file.StartsWith(saves, StringComparison.OrdinalIgnoreCase) && Math.Abs(shape - window.Status.UprightAspect) < 0.02, $"] saved the scene after {saveMs:F0} ms: {w}x{h}, {TimeText.Size(bytes)}, upright ({Path.GetFileName(file)})");
                } else Fail("] did not save a JPG of " + item.Name);
                engine.SetPaused(false);
            }

            // ----- the moving pictures go round -----
            for (int i = 0; i < items.Count && only.Length == 0; i++) {
                if (items[i].Kind != MediaKind.Animation && !(items[i].Kind == MediaKind.Photo && items[i].Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) && items[i].Size > 2_000_000)) continue;
                int at = i;
                engine.Show(i);
                if (!await Until(() => window.Status.Index == at && window.Status.Showing, 10000)) { Fail("did not come up again: " + items[i].Name); continue; }
                await Task.Delay(300);
                var status = window.Status;
                if (!status.Motion) { Say($"      note  {items[i].Name} shows as a still picture"); continue; }
                var seen = new List<double>();
                int waits = (int)Math.Clamp(status.DurationMs / 100 + 12, 15, 90);
                for (int k = 0; k < waits; k++) { await Task.Delay(100); seen.Add(window.Status.PositionMs); }
                bool wrapped = seen.Zip(seen.Skip(1), (a, b) => b < a - 1).Any(x => x);
                int moments = seen.Distinct().Count();
                Check(moments >= 2 && (wrapped || status.DurationMs > waits * 100), $"{items[i].Name} ({status.DurationMs / 1000:F2} s) moves ({moments} different moments seen in {waits / 10.0:F1} s){(wrapped ? " and goes round" : "")}");
                if (items[i].Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
                    // A moving WebP is read by us and handed to the player: it must seek and step like a video.
                    engine.SetPaused(true);
                    engine.Seek(status.DurationMs * 0.6);
                    bool sought = await Until(() => Math.Abs(window.Status.PositionMs - status.DurationMs * 0.6) < 400, 5000);
                    double before = window.Status.PositionMs;
                    engine.Command("sceneBack");
                    bool stepped = await Until(() => window.Status.PositionMs < before - 1, 5000);
                    await Picture(window, $"real-{i:00}-webp");
                    Check(sought && stepped, $"{items[i].Name}: seeks to 60% and steps one scene back ({before / 1000:F2} -> {window.Status.PositionMs / 1000:F2} s)");
                    engine.SetPaused(false);
                }
            }

            // ----- K and L hammered through everything, twice -----
            from = LagWatch.Now;
            engine.Show(0);
            await Until(() => window.Status.Index == 0 && window.Status.Showing, 10000);
            for (int round = 0; round < 2 && only.Length == 0; round++) {
                for (int i = 1; i < items.Count; i++) { engine.Command("next"); await Task.Delay(150); }
                for (int i = 1; i < items.Count; i++) { engine.Command("previous"); await Task.Delay(round == 0 ? 150 : 60); }
            }
            bool home = await Until(() => window.Status.Index == 0 && window.Status.Showing, 15000);
            var hammer = watch.Between(from, LagWatch.Now);
            long memoryAfter = Process.GetCurrentProcess().PrivateMemorySize64 / 1048576;
            Check(home, $"L and K through all {items.Count} files twice (150 ms, then 60 ms apart) ends on the first file; {hammer}");
            var done = engine.Ended;
            clock.Restart();
            window.Close();
            await done;
            Check(true, $"closed: the player was gone after {clock.Elapsed.TotalMilliseconds:F0} ms");
            await MpvSessions.ShutdownAll(4000);
            await Task.Delay(1500);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            await Task.Delay(500);
            long memoryClosed = Process.GetCurrentProcess().PrivateMemorySize64 / 1048576;
            Say($"      memory (private): {memoryBefore} MB before the large view, {memoryWalked} MB after going through every file, {memoryAfter} MB at the end, {memoryClosed} MB after it was closed");
            plain.Close();
        } finally {
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            ViewerSetup.NewFilesFolderForChecks = null;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
            MadeUp.Remove(saves);
        }
    }
}
