using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.Tests;

/// <summary>
/// Step 4's makers, run for real with the bundled FFmpeg and made-up pictures only: the still picture of a cover
/// (our own code) and the few seconds of video under it (FFmpeg) must be the same cut and the same adjustments.
/// On a PC without the tools these tests are skipped.
/// </summary>
[Collection("shared state")]
public class MakingTests {
    static readonly (string? Ffmpeg, string? Ffprobe) Tools = Locate();

    static (string?, string?) Locate() {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent) {
            string bin = Path.Combine(folder.FullName, ".ffmpeg", "bin");
            if (File.Exists(Path.Combine(bin, "ffmpeg.exe"))) return Ffmpeg.Find(bin);
        }
        return (null, null);
    }

    static string Tool() {
        if (Tools.Ffmpeg == null) Assert.Skip(@"FFmpeg is not on this PC (App\.ffmpeg\bin).");
        return Tools.Ffmpeg!;
    }

    static string Q(string path) => Ffmpeg.Quote(path);

    static byte[] Do(string arguments) {
        var (exit, output, errors) = Ffmpeg.Run(Tool(), "-v error -nostdin -y " + arguments, 180000);
        Assert.True(exit == 0, "ffmpeg " + arguments + "\n" + errors);
        return output;
    }

    // A picture without hard edges whose every spot differs from its neighbors: moved by half a dot it is another
    // picture, while two ways of making it smaller or turning it stay within a step or two of each other.
    static SKBitmap Waves(int width, int height) {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        byte[] row = new byte[width * 4];
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                row[x * 4] = (byte)((x + y) * 255 / (width + height));
                row[x * 4 + 1] = (byte)Math.Round(127 + 120 * Math.Sin(2 * Math.PI * y / 80));
                row[x * 4 + 2] = (byte)Math.Round(127 + 120 * Math.Sin(2 * Math.PI * x / 80));
                row[x * 4 + 3] = 255;
            }
            Marshal.Copy(row, 0, bitmap.GetPixels() + y * bitmap.RowBytes, row.Length);
        }
        return bitmap;
    }

    static byte[] Bytes(SKBitmap bitmap) {
        byte[] pixels = new byte[bitmap.Width * bitmap.Height * 4];
        for (int y = 0; y < bitmap.Height; y++) Marshal.Copy(bitmap.GetPixels() + y * bitmap.RowBytes, pixels, y * bitmap.Width * 4, bitmap.Width * 4);
        return pixels;
    }

    // How far two pictures are apart: the mean and the most, over blue, green and red.
    static (double Mean, int Most) Apart(byte[] a, byte[] b) {
        Assert.Equal(a.Length, b.Length);
        long sum = 0;
        int most = 0;
        for (int i = 0; i < a.Length; i++) {
            if (i % 4 == 3) continue;
            int d = Math.Abs(a[i] - b[i]);
            sum += d;
            if (d > most) most = d;
        }
        return (sum / (a.Length * 0.75), most);
    }

    // What FFmpeg makes of a picture with these steps, as BGRA.
    static byte[] ByFfmpeg(TempFolder temp, string picture, IEnumerable<string> steps, int width, int height) {
        string chain = temp.File("chain-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(chain, FilterText.Chain(steps), new UTF8Encoding(false));
        byte[] made = Do("-i " + Q(picture) + " -/vf " + Q(chain) + " -frames:v 1 -pix_fmt bgra -f rawvideo pipe:1");
        Assert.Equal(width * height * 4, made.Length);
        return made;
    }

    [Fact]
    public void The_video_under_a_cover_is_cut_exactly_where_the_still_picture_is() {
        using var temp = new TempFolder();
        using var source = Waves(1000, 700);
        Pictures.SavePng(source, temp.File("in.png"));
        var cuts = new (string Name, CropFraction Crop, double Turn, double Within)[] {
            ("a part, at its own size", new CropFraction(0.2, 0.1, 0.5, 0.6), 0, 0),
            ("past the left and the top edge", new CropFraction(-0.2, -0.1, 0.8, 0.7), 0, 0.2),
            ("past the right and the bottom edge", new CropFraction(0.5, 0.45, 0.8, 0.7), 0, 0.2),
            ("turned a little", new CropFraction(0.2, 0.2, 0.6, 0.6), 7.5, 2.5),
            ("turned the other way, off the middle", new CropFraction(0.05, 0.3, 0.5, 0.6), -31.7, 2.5),
            ("a quarter turn", new CropFraction(0.3, 0.2, 0.4, 0.6), 90, 2.5),
            ("upside down", new CropFraction(0.1, 0.1, 0.6, 0.5), 180, 2.5),
        };
        foreach (var (name, crop, turn, within) in cuts) {
            var plan = CoverPlan.From(1000, 700, crop, turn);
            var (width, height) = plan.ClipSize;
            using var still = CoverRender.Render(source, plan, AdjustValues.None, width, height);
            byte[] theirs = ByFfmpeg(temp, temp.File("in.png"), FilterText.Cut(plan, width, height), width, height);
            var (mean, most) = Apart(Bytes(still), theirs);
            Assert.True(mean <= within, $"{name}: {mean:F2} apart on average ({most} at most); a cut half a dot off would be about 3");
        }
        // Made smaller as well: 4,000 wide to 2,400.
        using var big = Waves(4000, 1200);
        Pictures.SavePng(big, temp.File("big.png"));
        var small = CoverPlan.From(4000, 1200, new CropFraction(0.1, 0, 0.9, 1), 0);
        Assert.Equal(2400, small.Width);
        using var ours = CoverRender.Render(big, small, AdjustValues.None, small.ClipSize.Width, small.ClipSize.Height);
        var apart = Apart(Bytes(ours), ByFfmpeg(temp, temp.File("big.png"), FilterText.Cut(small, small.ClipSize.Width, small.ClipSize.Height), small.ClipSize.Width, small.ClipSize.Height));
        Assert.True(apart.Mean <= 1.5, $"made smaller: {apart.Mean:F2} apart on average ({apart.Most} at most)");
    }

    [Fact]
    public void FFmpeg_puts_the_adjustments_on_as_our_own_code_does() {
        using var temp = new TempFolder();
        using var source = Pictures.MadeUp(480, 270, 7);
        Pictures.SavePng(source, temp.File("in.png"));
        var settings = new (AdjustValues Values, double Mean, int Most)[] {
            // Brightness: the one between the greatest and the least is worked out in 255ths by FFmpeg, one apart at most.
            (new AdjustValues(Brightness: 35), 1, 1),
            (new AdjustValues(Brightness: -60), 1, 1),
            (new AdjustValues(Brightness: Light.Encode(50, LightStyle.Dark)), 1, 1),
            // Contrast and saturation go through YUV, where FFmpeg's own change from RGB and back differs by one in
            // about a tenth of the values (measured at step 4): a quarter of a step apart on average, a few steps at the
            // odd spot where more color multiplies that one, never bit for bit.
            (new AdjustValues(Contrast: 30), 0.6, 4),
            (new AdjustValues(Saturation: -40), 0.6, 4),
            (new AdjustValues(Brightness: 20, Contrast: -25, Saturation: 35), 0.6, 8),
            (new AdjustValues(Contrast: 15, Saturation: 20), 0.6, 8),
            // Color temperature is worked out in fractions by FFmpeg and in whole numbers by us: half a step apart.
            (new AdjustValues(Temperature: 40), 0.7, 3),
            (new AdjustValues(Temperature: -30), 0.7, 3),
            (new AdjustValues(Temperature: -100), 0.7, 3),
            (new AdjustValues(Temperature: 100), 0.7, 3),
            (new AdjustValues(Sharpness: 50), 0.5, 8),
            // Everything at once: one step apart on average.
            (new AdjustValues(Brightness: 10, Contrast: 15, Saturation: 20, Temperature: -30), 1.3, 8),
            (new AdjustValues(Brightness: -15, Contrast: -10, Saturation: -20, Temperature: 25, Sharpness: 30), 1.3, 10),
        };
        var beyond = new List<string>();
        var all = new List<string>();
        foreach (var (values, mean, most) in settings) {
            byte[] ours = Bytes(source);
            ColorAdjust.Apply(ours, source.Width, source.Height, values);
            byte[] theirs = ByFfmpeg(temp, temp.File("in.png"), FilterText.Adjust(values), source.Width, source.Height);
            var apart = Apart(ours, theirs);
            string line = $"{values.KeyText()}: {apart.Mean:F3} apart on average, {apart.Most} at most (allowed {mean} and {most})";
            all.Add(line);
            if (apart.Mean > mean || apart.Most > most) beyond.Add(line);
        }
        Assert.True(beyond.Count == 0, string.Join(" | ", beyond.Append("every setting:").Concat(all)));
    }

    static string MadeUpVideo(TempFolder temp, string name, int width, int height, double seconds = 2, int rate = 30) {
        string file = temp.File(name);
        Do($"-f lavfi -i testsrc2=size={width}x{height}:rate={rate}:duration={seconds.ToString("0.###", CultureInfo.InvariantCulture)} -c:v h264_mf -rate_control quality -quality 80 -g {rate} -pix_fmt yuv420p -an " + Q(file));
        return file;
    }

    static ClipMaker Maker(TempFolder temp) => new(Tool(), temp.File("work"), new H264Chooser(Tool(), temp.File("encoder.txt"), "tests"), Tools.Ffprobe);

    // A scene of a made-up video as the player shows it: a file that does not say which matrix its colors are in
    // is taken by its size (HD: BT.709), and the still picture of a cover is made from that.
    static SKBitmap SceneAsShown(string source, int width, int height, double atSeconds) {
        string matrix = FilterText.MatrixFor(width, height) == "bt709" ? "bt709" : "smpte170m";
        byte[] scene = Do("-ss " + (atSeconds - 0.0005).ToString("0.####", CultureInfo.InvariantCulture) + " -i " + Q(source) + " -vf setparams=colorspace=" + matrix + " -frames:v 1 -pix_fmt bgra -f rawvideo pipe:1");
        Assert.Equal(width * height * 4, scene.Length);
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(scene, 0, bitmap.GetPixels(), scene.Length);
        return bitmap;
    }

    // The mean of every square of 16 by 16 dots: what compressing does to single dots is gone, a color that is off stays.
    static byte[] Coarse(byte[] bgra, int width, int height) {
        int across = width / 16, down = height / 16;
        byte[] small = new byte[across * down * 4];
        for (int by = 0; by < down; by++)
            for (int bx = 0; bx < across; bx++)
                for (int c = 0; c < 3; c++) {
                    int sum = 0;
                    for (int y = 0; y < 16; y++)
                        for (int x = 0; x < 16; x++) sum += bgra[((by * 16 + y) * width + bx * 16 + x) * 4 + c];
                    small[(by * across + bx) * 4 + c] = (byte)((sum + 128) / 256);
                }
        return small;
    }

    [Fact]
    public void A_few_seconds_of_video_are_made_cut_like_the_cover_and_read_back() {
        using var temp = new TempFolder();
        string source = MadeUpVideo(temp, "source.mp4", 1280, 720, seconds: 3, rate: 60);
        var maker = Maker(temp);
        var plan = CoverPlan.From(1280, 720, new CropFraction(0.25, 0, 0.5, 1), 0);
        var made = maker.Make(new ClipRequest { Source = source, StartMs = 500, Seconds = 1.5, Plan = plan, Target = temp.File(@"covers\ab\clip-1.mp4") });
        Assert.True(made.Made, made.Problem);
        Assert.NotEqual(H264Encoder.None, made.Encoder);
        Assert.InRange(made.LengthMs, 1300, 1700);
        Assert.Equal(new FileInfo(temp.File(@"covers\ab\clip-1.mp4")).Length, made.Bytes);
        var facts = Ffmpeg.Probe(Tools.Ffprobe!, temp.File(@"covers\ab\clip-1.mp4"));
        Assert.NotNull(facts);
        Assert.Equal((640, 720), (facts!.Width, facts.Height));
        Assert.InRange(facts.DurationMs, 1300, 1700);
        // No more than 30 pictures a second, whatever the source has; no sound; nothing left beside it.
        var (_, output, _) = Ffmpeg.Run(Tools.Ffprobe!, "-v error -show_entries stream=codec_name,codec_type,avg_frame_rate -of csv=p=0 " + Q(temp.File(@"covers\ab\clip-1.mp4")), 60000);
        string streams = Encoding.UTF8.GetString(output).Trim();
        Assert.Contains("h264", streams);
        Assert.DoesNotContain("audio", streams);
        Assert.Contains("30/1", streams);
        Assert.Equal(["clip-1.mp4"], Directory.GetFiles(temp.File(@"covers\ab")).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFiles(temp.File("work")));
        // The answer of the try is kept, and the next maker does not try again.
        Assert.True(File.Exists(temp.File("encoder.txt")));
        Assert.Equal(made.Encoder, new H264Chooser(Tool(), temp.File("encoder.txt"), "tests").Choose());
        // Its first picture is the scene the cover shows, cut the same way.
        using var whole = SceneAsShown(source, 1280, 720, 0.5);
        using var still = CoverRender.Render(whole, plan, AdjustValues.None, 640, 720);
        byte[] first = Do("-i " + Q(temp.File(@"covers\ab\clip-1.mp4")) + " -frames:v 1 -pix_fmt bgra -f rawvideo pipe:1");
        var apart = Apart(Coarse(Bytes(still), 640, 720), Coarse(first, 640, 720));
        Assert.True(apart.Mean <= 2.5, $"the clip's first picture is {apart.Mean:F2} away from the still picture ({apart.Most} at most), seen coarsely");
    }

    [Fact]
    public void The_videos_colors_are_the_still_pictures_also_when_the_file_does_not_say_its_matrix() {
        using var temp = new TempFolder();
        // (Windows' encoder writes no note about the matrix: FFmpeg would take this HD video for BT.601, the player
        // takes it for BT.709. A matrix read wrong is 6.6 of 255 off on average on this picture.)
        string source = MadeUpVideo(temp, "hd.mp4", 1280, 720, seconds: 1.5);
        var maker = Maker(temp);
        using var scene = SceneAsShown(source, 1280, 720, 0.5);
        var kinds = new (string Name, CropFraction Crop, AdjustValues Adjust)[] {
            ("the whole picture", CropFraction.Whole, AdjustValues.None),
            ("a small part (the made video is under HD size and says BT.601)", new CropFraction(0.1, 0.1, 0.4, 0.6), AdjustValues.None),
            ("the whole picture, adjusted", CropFraction.Whole, new AdjustValues(15, 10, 20, 0, 0)),
            ("a small part, adjusted", new CropFraction(0.1, 0.1, 0.4, 0.6), new AdjustValues(-10, 10, -20, 20, 0)),
        };
        var lines = new List<string>();
        bool good = true;
        foreach (var (name, crop, adjust) in kinds) {
            var plan = CoverPlan.From(1280, 720, crop, 0);
            var (width, height) = plan.ClipSize;
            var made = maker.Make(new ClipRequest { Source = source, StartMs = 500, Seconds = 0.5, Plan = plan, Adjust = adjust, Target = temp.File("made.mp4") });
            Assert.True(made.Made, name + ": " + made.Problem);
            using var still = CoverRender.Render(scene, plan, adjust, width, height);
            byte[] first = Do("-i " + Q(temp.File("made.mp4")) + " -frames:v 1 -pix_fmt bgra -f rawvideo pipe:1");
            var apart = Apart(Coarse(Bytes(still), width, height), Coarse(first, width, height));
            lines.Add($"{name}: {apart.Mean:F2} on average, {apart.Most} at most");
            if (apart.Mean > 2.5) good = false;
        }
        Assert.True(good, string.Join(" | ", lines));
    }

    [Fact]
    public async Task A_small_video_turned_and_adjusted_is_made_too() {
        using var temp = new TempFolder();
        // Under HD size the encoder is told BT.601 by its own name (step 4: "bt601" there made no file at all).
        string source = MadeUpVideo(temp, "small.mp4", 854, 480, seconds: 1.5);
        var maker = Maker(temp);
        var plain = maker.Make(new ClipRequest { Source = source, StartMs = 0, Seconds = 1, Plan = CoverPlan.From(854, 480, CropFraction.Whole, 0), Target = temp.File("plain.mp4") });
        Assert.True(plain.Made, plain.Problem);
        var facts = Ffmpeg.Probe(Tools.Ffprobe!, temp.File("plain.mp4"));
        Assert.Equal((854, 480), (facts!.Width, facts.Height));
        var plan = CoverPlan.From(854, 480, new CropFraction(0.2, 0.1, 0.5, 0.8), -12.5);
        var made = maker.Make(new ClipRequest {
            Source = source, StartMs = 200, Seconds = 1, Plan = plan, Adjust = new AdjustValues(20, 15, -20, 30, 40), Target = temp.File("turned.mp4"),
        });
        Assert.True(made.Made, made.Problem);
        facts = Ffmpeg.Probe(Tools.Ffprobe!, temp.File("turned.mp4"));
        Assert.Equal(plan.ClipSize, (facts!.Width, facts.Height));
        // A source that is not there: no file, and the reason.
        var none = maker.Make(new ClipRequest { Source = temp.File("not there.mp4"), StartMs = 0, Seconds = 1, Plan = plan, Target = temp.File("none.mp4") });
        Assert.False(none.Made);
        Assert.NotEqual("", none.Problem);
        Assert.False(File.Exists(temp.File("none.mp4")));
        // Stopped: nothing half-made stays.
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => maker.Make(new ClipRequest { Source = source, StartMs = 0, Seconds = 1, Plan = plan, Target = temp.File("stopped.mp4") }, stop.Token));
        Assert.DoesNotContain(Directory.GetFiles(temp.Path), f => f.Contains("stopped", StringComparison.Ordinal));
        // Stopped halfway through the making: the same, in the folder it was being written to and in the maker's own.
        using var later = new CancellationTokenSource();
        var slow = Task.Run(() => maker.Make(new ClipRequest {
            Source = source, StartMs = 0, Seconds = 1.4, Plan = plan, Adjust = new AdjustValues(20, 15, -20, 30, 40), Target = temp.File(@"half\made.mp4"),
        }, later.Token));
        later.CancelAfter(250);
        bool stoppedHalfway = false;
        try { await slow; } catch (OperationCanceledException) { stoppedHalfway = true; }
        Assert.Empty(Directory.GetFiles(temp.File("work")));
        if (stoppedHalfway) Assert.Empty(Directory.Exists(temp.File("half")) ? Directory.GetFiles(temp.File("half")) : []);
        else Assert.Equal(["made.mp4"], Directory.GetFiles(temp.File("half")).Select(Path.GetFileName));
    }

    [Fact]
    public void A_cover_is_drawn_from_a_picture_read_smaller_just_as_from_the_whole_one() {
        using var big = Waves(4000, 3000);
        var plan = CoverPlan.From(4000, 3000, new CropFraction(0.1, 0.2, 0.6, 0.6), 0);
        Assert.Equal((2400, 1800), (plan.Width, plan.Height));
        using var whole = CoverRender.Render(big, plan, AdjustValues.None, 600, 450);
        using var half = CoverRender.NoLongerThan(big.Copy(), 2000);
        Assert.Equal((2000, 1500), (half.Width, half.Height));
        using var fromHalf = CoverRender.Render(half, plan, AdjustValues.None, 600, 450);
        var apart = Apart(Bytes(whole), Bytes(fromHalf));
        Assert.True(apart.Mean <= 1.5, $"{apart.Mean:F2} apart on average ({apart.Most} at most)");
        // The adjustments on the still picture are the ones our own code puts on any picture.
        var values = new AdjustValues(25, 10, -15, 20, 0);
        using var adjusted = CoverRender.Render(big, plan, values, 600, 450);
        byte[] expected = Bytes(whole);
        ColorAdjust.Apply(expected, 600, 450, values);
        Assert.Equal(expected, Bytes(adjusted));
        // Saved under another name first and put in place whole.
        using var temp = new TempFolder();
        long bytes = CoverRender.SaveJpeg(adjusted, temp.File("cover-1.jpg"));
        Assert.Equal(new FileInfo(temp.File("cover-1.jpg")).Length, bytes);
        Assert.Equal(["cover-1.jpg"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
        using var read = CoverRender.ReadPicture(temp.File("cover-1.jpg"), null);
        Assert.Equal((600, 450), (read!.Width, read.Height));
        Assert.Equal((600, 450), CoverRender.SizeOf(temp.File("cover-1.jpg"), null, null));
        Assert.Null(CoverRender.ReadPicture(temp.File("not there.jpg"), null));
    }
}
