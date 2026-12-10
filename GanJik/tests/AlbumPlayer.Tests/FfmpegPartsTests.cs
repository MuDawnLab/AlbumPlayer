using System.Globalization;
using System.Text;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.Tests;

/// <summary>
/// The parts check of the bundled FFmpeg (design 12.2): every name the code asks for is in the build, and each
/// kind of job really runs once, read → filter → write → read back, with made-up pictures and sound only.
/// Run on the day a build of FFmpeg is brought in, and with every test run after. The tools are looked for in
/// App\.ffmpeg\bin; on a PC that does not have them these tests are skipped.
/// </summary>
[Collection("shared state")]
public class FfmpegPartsTests {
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

    static string Probe() {
        if (Tools.Ffprobe == null) Assert.Skip(@"ffprobe is not on this PC (App\.ffmpeg\bin).");
        return Tools.Ffprobe!;
    }

    // Runs FFmpeg and insists that it worked. What it wrote to its pipe comes back.
    static byte[] Do(string arguments) {
        var (exit, output, errors) = Ffmpeg.Run(Tool(), "-v error -nostdin -y " + arguments, 120000);
        Assert.True(exit == 0, "ffmpeg " + arguments + "\n" + errors);
        return output;
    }

    static string Q(string path) => Ffmpeg.Quote(path);

    static string Png(TempFolder temp, string name, int width, int height, int seed = 3) {
        using var bitmap = Pictures.MadeUp(width, height, seed);
        Pictures.SavePng(bitmap, temp.File(name));
        return temp.File(name);
    }

    static Dictionary<string, string> Facts(string file, string entries) {
        var (exit, output, errors) = Ffmpeg.Run(Probe(), "-v error -show_entries " + entries + " -of default=nw=1 " + Q(file), 60000);
        Assert.True(exit == 0, errors);
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in Encoding.UTF8.GetString(output).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            int cut = line.IndexOf('=');
            if (cut > 0) facts.TryAdd(line[..cut], line[(cut + 1)..]);
        }
        return facts;
    }

    static HashSet<string> Names(string listSwitch) {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in Encoding.UTF8.GetString(Do("-hide_banner " + listSwitch)).Split('\n')) {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && !parts[0].StartsWith('-') && !parts[0].EndsWith(':')) foreach (string one in parts[1].Split(',')) names.Add(one);
        }
        return names;
    }

    [Fact]
    public void The_build_is_LGPL_and_has_every_part_the_code_asks_for() {
        string ffmpeg = Tool();
        var (lgpl, line) = FfmpegNeeds.License(ffmpeg);
        Assert.True(lgpl, "not an LGPL build: " + line);
        var missing = FfmpegNeeds.Missing(ffmpeg);
        Assert.True(missing.Count == 0, "missing from the bundled FFmpeg: " + string.Join(", ", missing));
        // The parts only a GPL build has are not here: code that asked for one would fail on every PC.
        var filters = Names("-filters");
        var encoders = Names("-encoders");
        foreach (string name in FfmpegNeeds.NeverAsked) Assert.False(filters.Contains(name) || encoders.Contains(name), name + " is in this build: is it really the LGPL one?");
        Assert.NotNull(Tools.Ffprobe);
    }

    [Fact]
    public void An_AVIF_photo_is_read_whole_and_no_bigger_than_asked() {
        using var temp = new TempFolder();
        string png = Png(temp, "in.png", 640, 360);
        Do("-i " + Q(png) + " -c:v libaom-av1 -still-picture 1 -crf 30 -cpu-used 8 " + Q(temp.File("photo.avif")));
        using var small = Ffmpeg.DecodeStill(Tool(), temp.File("photo.avif"), 200);
        Assert.NotNull(small);
        Assert.Equal(200, small!.Width);
        Assert.InRange(small.Height, 112, 113);                        // 16:9 kept
        using var whole = Ffmpeg.DecodeStill(Tool(), temp.File("photo.avif"), 0);
        Assert.Equal((640, 360), (whole!.Width, whole.Height));
        // It is the picture that went in (a lossy copy of it): the middle of each quarter is about the same color.
        using var source = SKBitmap.Decode(png);
        foreach (var (x, y) in new[] { (160, 90), (480, 90), (160, 270), (480, 270) }) {
            var a = source.GetPixel(x, y);
            var b = whole.GetPixel(x, y);
            Assert.True(Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) < 60, $"at {x},{y}: {a} became {b}");
        }
        Assert.Null(Ffmpeg.DecodeStill(Tool(), temp.File("not there.avif"), 200));
    }

    [Fact]
    public async Task A_tile_of_an_AVIF_photo_is_made_with_FFmpeg() {
        using var temp = new TempFolder();
        Do("-i " + Q(Png(temp, "in.png", 800, 400)) + " -c:v libaom-av1 -still-picture 1 -crf 30 -cpu-used 8 " + Q(temp.File("wide.avif")));
        using var supply = new TileSupply<FakeImage>(bitmap => new FakeImage(bitmap.Width, bitmap.Height), _ => { }) { FfmpegPath = Tool() };
        TileMade? made = null;
        supply.Made += m => made = m;
        supply.Want(this, [new TileWant { Key = "avif", Path = temp.File("wide.avif"), SaveTo = temp.File(@"tiles\wide.jpg"), Side = 160 }]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (made == null && clock.ElapsedMilliseconds < 30000) await Task.Delay(20);
        Assert.NotNull(made);
        Assert.Equal(2.0, (double)made!.Width / made.Height, 2);
        Assert.True(made.SavedBytes > 0 && File.Exists(temp.File(@"tiles\wide.jpg")));
    }

    [Fact]
    public void Words_are_drawn_on_a_picture_in_Korean_too() {
        using var temp = new TempFolder();
        string font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "malgun.ttf");
        if (!File.Exists(font)) Assert.Skip("Malgun Gothic is not on this PC.");
        string inFilter = font.Replace("\\", "/").Replace(":", "\\:");
        Do("-f lavfi -i color=c=white:s=320x120:d=1 -vf " + Q("drawtext=text='GanJik 간직':fontfile='" + inFilter + "':fontsize=40:fontcolor=black:x=10:y=30") +
            " -frames:v 1 " + Q(temp.File("words.png")));
        using var picture = SKBitmap.Decode(temp.File("words.png"));
        int dark = 0;
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
                if (picture.GetPixel(x, y).Red < 90) dark++;
        Assert.InRange(dark, 400, 20000);     // letters, not an empty sheet and not a black one
    }

    [Fact]
    public void Two_clips_are_faded_into_each_other_and_written_as_H264_with_the_Windows_encoder() {
        using var temp = new TempFolder();
        string file = temp.File("faded.mp4");
        Do("-f lavfi -i color=c=red:s=320x240:d=2:r=30 -f lavfi -i color=c=blue:s=320x240:d=2:r=30 -filter_complex " +
            Q("xfade=transition=fade:duration=1:offset=1") + " -c:v h264_mf -pix_fmt yuv420p " + Q(file));
        var facts = Ffmpeg.Probe(Probe(), file);
        Assert.NotNull(facts);
        Assert.Equal((320, 240), (facts!.Width, facts.Height));
        Assert.InRange(facts.DurationMs, 2800, 3200);
        // The first frame is the first clip, the last frames the second.
        using var first = Ffmpeg.DecodeStill(Tool(), file, 0);
        Assert.True(first!.GetPixel(160, 120).Red > 180 && first.GetPixel(160, 120).Blue < 80, first.GetPixel(160, 120).ToString());
        byte[] end = Do("-sseof -0.2 -i " + Q(file) + " -frames:v 1 -f rawvideo -pix_fmt bgra pipe:1");
        Assert.Equal(320 * 240 * 4, end.Length);
        int middle = (120 * 320 + 160) * 4;
        Assert.True(end[middle] > 180 && end[middle + 2] < 80, $"blue {end[middle]}, red {end[middle + 2]}");
        // The same file through the reader the app uses for a file's facts.
        var read = MediaFactsReader.Read(file, Tool(), Probe());
        Assert.Equal((320, 240), (read!.Width, read.Height));
    }

    [Fact]
    public void Sound_is_sped_up_and_written_as_AAC() {
        using var temp = new TempFolder();
        string file = temp.File("fast.m4a");
        Do("-f lavfi -i sine=frequency=440:duration=2 -af atempo=2.0 -c:a aac " + Q(file));
        var facts = Facts(file, "format=duration:stream=codec_name");
        Assert.Equal("aac", facts["codec_name"]);
        Assert.Equal(1.0, double.Parse(facts["duration"], CultureInfo.InvariantCulture), 1);
    }

    [Fact]
    public void A_GIF_with_its_own_colors_is_written_and_read_back_frame_by_frame() {
        using var temp = new TempFolder();
        string file = temp.File("moving.gif");
        Do("-f lavfi -i testsrc=s=160x120:d=1:r=10 -filter_complex " + Q("split[a][b];[a]palettegen[p];[b][p]paletteuse") + " " + Q(file));
        // Plain pixels through the pipe: ten frames of 160 x 120.
        byte[] frames = Do("-i " + Q(file) + " -f rawvideo -pix_fmt bgra pipe:1");
        Assert.Equal(160 * 120 * 4 * 10, frames.Length);
    }

    [Fact]
    public void A_moving_WebP_is_handed_to_the_player_picture_by_picture() {
        using var temp = new TempFolder();
        string file = temp.File("moving.webp");
        Do("-f lavfi -i testsrc=s=160x120:d=1.2:r=10 -c:v libwebp_anim -loop 0 " + Q(file));
        byte[] bytes = File.ReadAllBytes(file);
        Assert.True(AlbumPlayer.Media.Mpv.MovingPicture.LooksMoving(bytes));
        using var picture = AlbumPlayer.Media.Mpv.MovingPicture.Open(bytes)!;
        Assert.NotNull(picture);
        Assert.Equal((160, 120, 12), (picture.Width, picture.Height, picture.Pictures));
        // Ten pictures a second, each shown once: one tick for each.
        Assert.Equal(10, picture.TicksPerSecond, 3);
        Assert.Equal(12, picture.Ticks);
        Assert.Equal(160 * 120 * 4L * 12, picture.Length);
        Assert.StartsWith(AlbumPlayer.Media.Mpv.MovingPicture.Protocol + "://", picture.Address);
        Assert.Contains("demuxer=rawvideo,demuxer-rawvideo-w=160,demuxer-rawvideo-h=120,demuxer-rawvideo-fps=10,demuxer-rawvideo-mp-format=bgr0", picture.LoadOptions);

        int tick = (int)picture.TickBytes;
        using var reader = picture.NewReader()!;
        // From start to end, in pieces that do not line up with the pictures.
        byte[] whole = new byte[picture.Length];
        int got = 0;
        while (got < whole.Length) {
            int n = reader.Read(whole.AsSpan(got, Math.Min(70_001, whole.Length - got)));
            Assert.True(n > 0);
            got += n;
        }
        Assert.Equal(0, reader.Read(new byte[16]));
        // The pictures differ from each other (the test picture moves) ...
        Assert.False(whole.AsSpan(0, tick).SequenceEqual(whole.AsSpan(5 * tick, tick)));
        // ... and are what Skia gives for that picture read by itself.
        using (var codec = SKCodec.Create(file)) {
            using var frame = new SKBitmap(new SKImageInfo(160, 120, SKColorType.Bgra8888, SKAlphaType.Premul));
            Assert.Equal(SKCodecResult.Success, codec!.GetPixels(frame.Info, frame.GetPixels(), new SKCodecOptions(7)));
            byte[] alone = new byte[tick];
            System.Runtime.InteropServices.Marshal.Copy(frame.GetPixels(), alone, 0, tick);
            Assert.True(alone.AsSpan().SequenceEqual(whole.AsSpan(7 * tick, tick)));
        }
        // Going back (a scene step back, or the start again when it goes round) gives the same pictures.
        foreach (int at in new[] { 3, 9, 2, 0, 11, 10 }) {
            Assert.Equal((long)at * tick, reader.Seek((long)at * tick));
            byte[] again = new byte[tick];
            int read = 0;
            while (read < tick) read += reader.Read(again.AsSpan(read));
            Assert.True(again.AsSpan().SequenceEqual(whole.AsSpan(at * tick, tick)), "picture " + at + " read again is another picture");
        }
        Assert.Equal(-1, reader.Seek(picture.Length + 1));
        // A second reading has its own place (the player on screen and the one for the seek bar's small pictures).
        using var other = picture.NewReader()!;
        byte[] first = new byte[100];
        Assert.Equal(100, other.Read(first));
        Assert.True(first.AsSpan().SequenceEqual(whole.AsSpan(0, 100)));
        // Once it is let go, nothing more is handed over, and no new reading starts.
        picture.Dispose();
        Assert.Equal(0, reader.Read(new byte[16]));
        Assert.Null(picture.NewReader());

        // A still WebP is none of this: mpv reads it itself.
        Do("-i " + Q(Png(temp, "in.png", 320, 180)) + " -c:v libwebp " + Q(temp.File("still.webp")));
        byte[] still = File.ReadAllBytes(temp.File("still.webp"));
        Assert.False(AlbumPlayer.Media.Mpv.MovingPicture.LooksMoving(still));
        Assert.Null(AlbumPlayer.Media.Mpv.MovingPicture.Open(still));
    }

    [Fact]
    public void A_moving_WebP_is_written_by_FFmpeg_and_its_frames_are_read_by_the_picture_library() {
        using var temp = new TempFolder();
        string file = temp.File("moving.webp");
        Do("-f lavfi -i testsrc=s=160x120:d=1:r=10 -c:v libwebp_anim -loop 0 " + Q(file));
        // FFmpeg n8.1 writes moving WebP but its own reader takes still WebP only ("image data not found" for
        // a moving one): the frames are read with Skia, which the app has anyway.
        using var codec = SKCodec.Create(file);
        Assert.NotNull(codec);
        Assert.Equal(10, codec!.FrameCount);
        Assert.Equal((160, 120), (codec.Info.Width, codec.Info.Height));
        using var frame = new SKBitmap(new SKImageInfo(160, 120, SKColorType.Bgra8888, SKAlphaType.Premul));
        Assert.Equal(SKCodecResult.Success, codec.GetPixels(frame.Info, frame.GetPixels(), new SKCodecOptions(5)));
        // And a still WebP goes both ways through FFmpeg.
        Do("-i " + Q(Png(temp, "in.png", 320, 180)) + " -c:v libwebp " + Q(temp.File("still.webp")));
        Assert.Equal(320 * 180 * 4, Do("-i " + Q(temp.File("still.webp")) + " -f rawvideo -pix_fmt bgra pipe:1").Length);
    }

    [Fact]
    public void Brightness_color_and_sharpness_are_changed_without_the_GPL_only_filter() {
        using var temp = new TempFolder();
        string png = Png(temp, "in.png", 160, 120);
        // What "eq" did in the old app is done with lutyuv (design 12.4), next to the other adjusting filters.
        byte[] plain = Do("-i " + Q(png) + " -f rawvideo -pix_fmt gray pipe:1");
        byte[] brighter = Do("-i " + Q(png) + " -vf " + Q("lutyuv=y=clipval*1.3,hue=s=1.2,colortemperature=temperature=5000,unsharp") + " -f rawvideo -pix_fmt gray pipe:1");
        Assert.Equal(plain.Length, brighter.Length);
        Assert.True(brighter.Average(b => (double)b) > plain.Average(b => (double)b) * 1.1, "the picture did not get brighter");
    }
}
