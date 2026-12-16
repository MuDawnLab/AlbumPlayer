using System.Diagnostics;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class WorkloadCheck {
    public static async Task Media() {
        string? folder = Environment.GetEnvironmentVariable("GANJIK_REAL");
        if (string.IsNullOrEmpty(folder)) { Say("No sample folder specified"); return; }
        string ff = TestMedia.Ffmpeg()!;
        string? probe = TestMedia.Ffprobe();
        var file = Directory.GetFiles(folder, "*.mp4").Order().First();
        var timer = Stopwatch.StartNew();
        using var stack = await SharpFrameEngine.StackFramesAsync(ff, probe, file, 3, frameCount: 7);
        Check(stack?.FramesUsed == 7, $"stack {stack?.Width}x{stack?.Height}: {timer.ElapsedMilliseconds} ms, {stack?.AverageShiftPx:F3} px");
        if (stack == null) return;
        timer.Restart();
        var result = await Task.Run(() => AutoCoverAnalyzer.AnalyzeAsync(ff, probe, file, 1, (double)stack.Width / stack.Height,
            false, null, null, null, null, default));
        Check(result.Picks.Count == 1 && result.Picks[0].Crop == new CropFraction(0,0,1,1),
            $"full crop {result.Picks.FirstOrDefault()}: {timer.ElapsedMilliseconds} ms");
    }

    public static void Run() {
        var random = new Random(10);
        var gray = new double[32,32];
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) gray[y,x] = random.Next(256);
        var folders = Enumerable.Range(0,2000).Select(i => new FoundFolder(@"C:\album\day\" + i, "", "", "", "", 0, false)).ToList();
        var files = Enumerable.Range(0,5000).Select(i => new SimilarFile {
            Name = i.ToString(), Path = i.ToString(), Folder = "", Hash = (ulong)random.NextInt64(), HasHash = true,
        }).ToList();
        var pixels = new byte[3840 * 2160 * 3];
        random.NextBytes(pixels);
        var reference = new SharpFrameEngine.RawBgrFrame(3840,2160,pixels);
        var coarse = SharpFrameEngine.DownsampleLuma(reference,12,out int w,out int h);
        var next = new SharpFrameEngine.RawBgrFrame(3840,2160,new byte[pixels.Length]);
        random.NextBytes(next.Pixels);
        void Measure(string title, Func<string> test) {
            string first = test();
            var timer = Stopwatch.StartNew();
            var value = test();
            timer.Stop();
            Check(first == value, $"{title}: {timer.Elapsed.TotalMilliseconds:F2} ms, {value}");
        }
        Measure("fingerprint x1000", () => {
            ulong hash = 0;
            for (int i = 0; i < 1000; i++) { gray[0,0] = i % 256; hash ^= SimilarFiles.Fingerprint(gray, out _); }
            return hash.ToString("X");
        });
        Measure("folders 2000", () => FolderSearch.OutermostConnected(folders).Count.ToString());
        foreach (var radius in new[] { 4, 10, 16 })
            Measure($"groups 5000 radius {radius}", () => SimilarGroups.Near(files,radius,new HashSet<(long,long)>()).Count.ToString());
        Measure("4K alignment x6", () => {
            var fine = SharpFrameEngine.ReferenceSamples(reference, 8);
            (int,int) shift = default;
            for (int i = 0; i < 6; i++) shift = SharpFrameEngine.AlignToReference(reference,coarse,w,h,next,12,8,fine);
            return shift.ToString();
        });
    }
}
