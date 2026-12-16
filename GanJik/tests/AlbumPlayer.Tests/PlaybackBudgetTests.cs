using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.Tests;

[Collection("shared state")]
public class PlaybackBudgetTests {
    [Fact]
    public void Video_edit_range_never_exposes_unselected_frames() {
        Assert.Equal((0d, 0.02, true), CutRules.VideoRangeSeconds(0.02, null, null));
        Assert.Equal((1.98, 2d, true), CutRules.VideoRangeSeconds(2, 1.98, 3));
        Assert.Equal((1.123, 1.125, true), CutRules.VideoRangeSeconds(2, 1.123, 1.125));
        Assert.False(CutRules.VideoRangeSeconds(2, 2, 3).Valid);
        Assert.False(CutRules.VideoRangeSeconds(2, 1.5, 1).Valid);
        Assert.False(CutRules.VideoRangeSeconds(2, double.NaN, 2).Valid);
    }

    [Fact]
    public void Cap_and_pause_follow_the_chosen_limits() {
        var b = new EncodingBudget();
        foreach (int limit in new[] { 1, 2, 5, 100 }) {
            b.Configure(limit, 70);
            Assert.InRange(b.Limit, 1, limit);
            b.Sample(71, limit, 70, MathParams.Default);
            b.Configure(limit, 70);
            Assert.True(b.Resting);
            b.Sample(69, limit, 70, MathParams.Default);
            Assert.True(b.Resting);
            b.Sample(70, limit, 70, MathParams.Default);
            b.Sample(40, limit, 70, MathParams.Default);
            Assert.True(b.Resting);
            b.Sample(40, limit, 70, MathParams.Default);
            Assert.False(b.Resting);
            Assert.Equal(1, b.Limit);
            b.Sample(100, limit, 100, MathParams.Default);
            Assert.Equal(limit, b.Limit);
            b.Dropped();
            Assert.InRange(b.Limit, 1, limit);
            b.Configure(0, 70);
            Assert.Equal(0, b.Limit);
        }
    }

    [Fact]
    public void Proportional_error_is_not_integrated_twice() {
        var b = new EncodingBudget();
        var m = MathParams.Default with { MakePiKp = 0.4, MakePiKi = 0.1, MakeCpuTargetMargin = 10 };
        b.Sample(70, 20, 70, m);
        Assert.Equal(15, b.Limit);
        b.Sample(70, 20, 70, m);
        Assert.Equal(14, b.Limit);
        for (int i = 0; i < 40; i++) b.Sample(70, 20, 70, m);
        Assert.Equal(1, b.Limit);
        b.Sample(0, 20, 70, m);
        Assert.True(b.Limit > 1);
        for (int i = 0; i < 10; i++) b.Sample(70, 20, 70, m with { MakePiKi = 0 });
        Assert.Equal(16, b.Limit);
    }

    [Fact]
    public void Both_directions_and_all_views_share_one_pool() {
        const long mb = 1L << 20;
        var a = ViewerEngine.CacheShares(256 * mb, [(150 * mb, 50 * mb, 1), (150 * mb, 50 * mb, 1)]);
        Assert.All(a, item => Assert.Equal((96 * mb, 32 * mb), item));
        var b = ViewerEngine.CacheShares(300, [(15, 5, 1), (300, 100, 2), (300, 100, 1)]);
        Assert.Equal((15L, 5L), b[0]);
        Assert.True(b[1].Ahead > b[2].Ahead);
        Assert.True(b.Sum(item => item.Ahead + item.Back) <= 300);
    }

    [Fact]
    public void Scene_budget_and_sound_maximum() {
        Assert.Equal(1000d / 60, ViewerEngine.SceneBudgetMs(1000d / 30, 2, 60, 0), 8);
        Assert.Equal(1000d / 60, ViewerEngine.SceneBudgetMs(1000d / 30, 4, 60, 0), 8);
        Assert.Equal(1000d / 15, ViewerEngine.SceneBudgetMs(1000d / 30, 0.5, 60, 20), 8);
        Assert.Equal(1000d / 20, ViewerEngine.SceneBudgetMs(1000d / 30, 2, 60, 20), 8);
        Assert.Equal(0.1, DrawJitter.SoundSecs(0.1));
    }

    [Fact]
    public void Legacy_extreme_coefficients_never_reverse_tones() {
        Assert.Equal("3", AppSettings.MathShadowsPos.Normalize("4"));
        Assert.Equal("1", AppSettings.MathShadowsNeg.Normalize("4"));
        Assert.Equal("3", AppSettings.MathHighlightsNeg.Normalize("4"));
        Assert.Equal("1", AppSettings.MathHighlightsPos.Normalize("4"));
        var settings = SettingsSnapshot.Empty.With(AppSettings.MathShadowsPos, 4d).With(AppSettings.MathShadowsNeg, 4d)
            .With(AppSettings.MathHighlightsPos, 4d).With(AppSettings.MathHighlightsNeg, 4d);
        try {
            MathParams.Apply(settings);
            foreach (int h in new[] { -100, 0, 100 })
                foreach (int s in new[] { -100, 0, 100 }) {
                    var table = Light.Table(0, null, h, s);
                    Assert.Equal(0, table[0]);
                    Assert.Equal(255, table[255]);
                    Assert.True(table.SequenceEqual(table.Order()));
                }
        } finally { MathParams.Apply(SettingsSnapshot.Empty); }
    }

    [Fact]
    public void Identical_flat_and_repeating_frames_stay_in_place() {
        var f = new SharpFrameEngine.RawBgrFrame(3840, 2160, new byte[3840 * 2160 * 3]);
        foreach (byte value in new byte[] { 0, 255 }) {
            for (int i = 0; i < f.Pixels.Length; i += 6) f.Pixels[i] = value;
            var coarse = SharpFrameEngine.DownsampleLuma(f, 12, out int w, out int h);
            Assert.Equal((0, 0), SharpFrameEngine.AlignToReference(f, coarse, w, h, f, 12, 8));
        }
    }

    [Fact]
    public void Median_window_moves_at_either_edge() {
        for (int n = 1; n <= 50; n++)
            for (int i = 0; i < n; i++) {
                var actual = VideoEraser.Samples(i, 15, n);
                var expected = Enumerable.Range(0, n).Where(k => Math.Abs(i - k) <= 15).ToArray();
                Assert.Equal((expected[0], expected.Length), actual);
            }
        var strip = VideoEraser.Strip([new(0, 0, 1600, 80), new(0, 0, 100, 800)]);
        Assert.Equal((2400, 100), (strip.Width, strip.Height));
        Assert.True(strip.Turn[1]);
        Assert.Equal(1, VideoEraser.EffectiveRadius(15, 3840 * 2160 * 3));
    }

    [Fact]
    public async Task Median_preview_and_saved_range_follow_a_ramp() {
        string? bin = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent) {
            var path = Path.Combine(d.FullName, ".ffmpeg", "bin");
            if (File.Exists(Path.Combine(path, "ffmpeg.exe"))) { bin = path; break; }
        }
        if (bin == null) Assert.Skip("FFmpeg not installed");
        var (ff, probe) = Ffmpeg.Find(bin!);
        using var temp = new TempFolder();
        string input = temp.File("in.mkv"), output = temp.File("out.mp4");
        var (exit, _, errors) = Ffmpeg.Run(ff!, "-v error -nostdin -f lavfi -i nullsrc=size=320x240:rate=10,geq=lum=20+10*N:cb=128:cr=128 -frames:v 20 -c:v ffv1 " + Ffmpeg.Quote(input), 30000);
        Assert.True(exit == 0, errors);
        var req = new VideoEraseRequest {
            Method = VideoEraseMethod.TemporalMedian, SourcePath = input, OutputTempPath = output,
            StartSec = 0.4, EndSec = 1.6, WindowRadius = 3, FeatherPx = 0,
            Boxes = [new(0.1, 0.1, 0.3, 0.3), new(0.7, 0.1, 0.11, 0.8)]
        };
        var result = await VideoEraser.RunAsync(ff!, probe!, new H264Chooser(ff!, temp.File("state"), ""), req, null, default);
        Assert.True(result.Ok, result.Error);
        foreach (int i in new[] { 0, 1, 6, 9, 10, 11 }) {
            using var preview = VideoEraser.PreviewSingleFrame(ff!, probe, input, 0.4 + i / 10d, req.Boxes, req.Method, 3, 0, null, default, 0.4, 1.6);
            using var saved = VideoEraser.ExtractFrameBitmap(ff!, output, i / 10d, default);
            Assert.NotNull(preview);
            Assert.NotNull(saved);
            var samples = VideoEraser.Samples(i, 3, 12);
            using var expected = VideoEraser.ExtractFrameBitmap(ff!, input, 0.4 + (samples.First + samples.Count / 2) / 10d, default);
            Assert.NotNull(expected);
            int target = expected.GetPixel(70, 50).Red;
            foreach (var (x, y) in new[] { (70, 50), (240, 160) }) {
                int actual = preview.GetPixel(x, y).Red, encoded = saved.GetPixel(x, y).Red;
                Assert.True(Math.Abs(target - actual) <= 2 && Math.Abs(target - encoded) <= 4,
                    $"frame {i} at {x},{y}: expected {target}, preview {actual}, saved {encoded}");
            }
        }
    }
}
