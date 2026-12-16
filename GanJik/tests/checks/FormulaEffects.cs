using System.Diagnostics;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using Avalonia.Controls;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class FormulaEffects {
    public static async Task Run() {
        if (TestMedia.RealFolder() is not { } samples) throw new InvalidOperationException("Select a sample folder.");
        string full = Directory.GetFiles(samples, "*3840_2160*.mp4").First();
        string shortVideo = Directory.GetFiles(samples, "*1080_1920*.mp4").First();
        string photo = Directory.GetFiles(samples, "*.jpg").First();
        if (await NightCheck.Open() is not { } room) return;
        ViewerWindow.TreatAsActive = false;
        ViewerSetup.NewFilesFolderForChecks = room.Media;
        var catalog = room.Catalog;
        using var proc = Process.GetCurrentProcess();
        long Private() { proc.Refresh(); return proc.PrivateMemorySize64 / 1048576; }
        async Task<ViewerWindow> Open(string file) {
            var viewer = ViewerWindows.Open(catalog,[new ViewerItem(file,Path.GetFileName(file),MediaKind.Video,new FileInfo(file).Length)],0,null)!;
            Place(viewer,960,660);
            Check(await MadeUp.Until(() => viewer.Status.Showing && viewer.Status.PositionMs > 0,30000), "video playing " + Path.GetFileName(file));
            return viewer;
        }
        try {
            var defaults = AppState.Settings.With(AppSettings.NewFilePlace,AppSettings.NewFileTogether);
            var timer = Stopwatch.StartNew();
            var main = await Open(full);
            Say($"first open {timer.ElapsedMilliseconds} ms");
            async Task Measure(string name, int rate = 1, bool make = false, ViewerWindow? other = null) {
                var e = main.Engine!;
                e.SetPaused(true);
                await MadeUp.Until(() => main.Status.Paused);
                if (main.Status.Speed != rate) e.Command(rate == 1 ? "speedReset" : "double");
                e.Seek(0);
                if (!await MadeUp.Until(() => main.Status.Speed == rate && main.Status.PositionMs < 200,30000)) {
                    Fail($"Could not return to the start: {name}, speed {main.Status.Speed}, position {main.Status.PositionMs}");
                    return;
                }
                other?.Engine?.Seek(0);
                main.Activate();
                e.SetPaused(false);
                if (!await MadeUp.Until(() => !main.Status.Paused && main.Status.PositionMs > 200,30000)) {
                    Fail($"Playback didn't start: {name}");
                    return;
                }
                var pos = main.Status.PositionMs;
                long lost = main.Status.DroppedFrames;
                long mem = Private();
                var cpu = proc.TotalProcessorTime;
                var watch = Stopwatch.StartNew();
                var limits = new HashSet<int>();
                double reduced = 0, prev = 0, lowest = 1;
                int recoveries = 0;
                bool down = false;
                Task<CutOutcome>? cut = null;
                if (make) {
                    cut = catalog.CutPart(shortVideo, new Part(0,1000), CutHow.Exact);
                    catalog.Line.StartAll();
                }
                while (watch.Elapsed.TotalSeconds < 3) {
                    await Task.Delay(100);
                    double now = watch.Elapsed.TotalSeconds;
                    var part = e.DrawPlanForChecks.Part;
                    if (part < 1) { reduced += now - prev; lowest = Math.Min(lowest,part); }
                    else if (down) recoveries++;
                    down = part < 1;
                    prev = now;
                    limits.Add(MakeLine.LastPiCap);
                    mem = Math.Max(mem,Private());
                    if (other != null && now >= 1 && now < 1.2) other.Activate();
                }
                double wall = watch.Elapsed.TotalSeconds;
                long after = main.Status.DroppedFrames;
                double advanced = (main.Status.PositionMs - pos) / 1000;
                double percent = (proc.TotalProcessorTime - cpu).TotalSeconds / wall / Environment.ProcessorCount * 100;
                Say($"{name}: wall {wall:F2} advance {advanced:F3} s, start {pos:F0} ms; drops {lost}..{after}; low {reduced:F2}s min scale {lowest:F3} recoveries {recoveries}, process CPU {percent:F2}% caps {string.Join(",",limits)}, private peak {mem} MiB");
                if (after < lost || advanced <= 0) Fail("Invalid sample: position or drop counter reset");
                if (cut != null) {
                    e.SetPaused(true);
                    var outcome = await cut.WaitAsync(TimeSpan.FromMinutes(2));
                    Check(File.Exists(outcome.File), $"finished at {watch.Elapsed.TotalSeconds:F2} s, first {outcome.StartMs} last {outcome.EndMs} ms, {outcome.Trouble}");
                }
            }
            await Measure("single");
            await Measure("single-fast",2);
            AppState.UseForChecks(defaults.With(AppSettings.MakeWhen, AppSettings.MakeOnPress));
            await Measure("single-fast-making",2,true);
            AppState.UseForChecks(defaults);
            var second = await Open(full);
            await Measure("two-switch",1,false,second);
            second.WindowState = WindowState.Minimized;
            await Measure("second-minimized");
            second.Close();
            main.Engine!.Command("brighter");
            main.Engine.Command("turnRight");
            AppState.UseForChecks(defaults.With(AppSettings.EaseWhenBusy,false));
            await Measure("turned-adjusted-fixed",2);
            AppState.UseForChecks(defaults.With(AppSettings.EaseWhenBusy,true));
            await Measure("turned-adjusted-adaptive",2);
            await Snap(main,"formula-video");
            main.Close();
            await MadeUp.Until(() => ViewerWindows.Open_.Count == 0);
            timer.Restart();
            main = await Open(full);
            Say($"repeat open {timer.ElapsedMilliseconds} ms");
            main.Close();
            await MadeUp.Until(() => ViewerWindows.Open_.Count == 0);
            Say($"after close {Private()} MiB");
            AppState.UseForChecks(defaults);
            using var sharp = await SharpFrameEngine.FindSharpestAsync(room.Ffmpeg,room.Ffprobe,shortVideo,2.4);
            Check(sharp != null && sharp.Candidates.Count > 0,$"sharp {sharp?.BestTimeMs}ms samples {sharp?.Candidates.Count}, {sharp?.CenterScore} -> {sharp?.BestScore}");
            foreach (int count in new[] {3,7}) {
                timer.Restart();
                using var stack = await SharpFrameEngine.StackFramesAsync(room.Ffmpeg,room.Ffprobe,shortVideo,2.4,frameCount:count);
                Check(stack?.FramesUsed == count,$"stack {count} {timer.ElapsedMilliseconds}ms shift {stack?.AverageShiftPx:F2} rejected {stack?.GhostMaskedPercent:F3}% private {Private()} MiB");
            }
            foreach (bool fit in new[] { false,true }) {
                timer.Restart();
                var result = await Task.Run(() => AutoCoverAnalyzer.AnalyzeAsync(room.Ffmpeg,room.Ffprobe,shortVideo,2,.30,fit,null,null,null,null,default));
                Check(result.Picks.Count == 2, $"auto fit {fit} {timer.ElapsedMilliseconds} ms {string.Join(" | ",result.Picks.Select(p => $"{p.SceneMs:F2} {p.Score:F4} {p.Crop}"))}");
            }
            var gaps = await Task.Run(() => VideoAnalysis.Scan(shortVideo,false,5305,defaults,default,Path.GetDirectoryName(room.Ffmpeg)));
            Check(gaps.Any(g => g.Kind == VideoMarkKind.Quiet && g.Start == 0 && g.End == 5305),"whole silent movie " + string.Join(" ",gaps));
            foreach (var style in Enum.GetValues<LightStyle>()) {
                var table = Light.Table(Light.Encode(50,style));
                int r=172,g=109,b=32;
                Light.Keep(table,ref r,ref g,ref b);
                Say($"color {style} Y=128->{table[128]} RGB 172,109,32->{r},{g},{b}");
            }
            var gray = await Task.Run(() => SimilarReader.Read(photo,room.Ffmpeg,room.Ffprobe));
            Check(gray.HasHash && gray.BrightnessSpread.HasValue, $"fingerprint {gray.Hash:X} spread {gray.BrightnessSpread:F2}");
        } finally {
            foreach (var v in ViewerWindows.Open_.ToArray()) v.Close();
            catalog.Jobs.CancelAll();
            await NightCheck.Close(room);
        }
    }
}
