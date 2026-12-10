using System.Text;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The files that are made with fixed options, one line each: size, pictures, length and a fingerprint of the
/// decoded pictures. Two versions of the program are compared by their lines (the made-up videos are kept between
/// the runs, so both read the very same files).
/// </summary>
public static class MovingFilesCheck {
    public static async Task Run() {
        Say("== the files that are made ==");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "movingfiles"), media = Path.Combine(root, "media"), data = Path.Combine(root, "data-" + Guid.NewGuid().ToString("N"));
        string ffmpeg = TestMedia.Ffmpeg()!, ffprobe = TestMedia.Ffprobe()!;
        string wide = Path.Combine(media, "wide.mp4"), tall = Path.Combine(media, "tall.mp4"), turned = Path.Combine(media, "turned.mp4"), longer = Path.Combine(media, "long.mp4"), gif = Path.Combine(media, "m.gif"), webp = Path.Combine(media, "m.webp");
        await Task.Run(() => MadeUp.MovingMedia(ffmpeg, media));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether));
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(data, "saves");
        var plain = new MovingOptions { Format = "gif", Play = MovingPlay.Forward, Speed = 1, Rate = 15, Side = 360, Quality = 80, Plays = 0, Hold = 0, Blend = 0, LimitMb = 0, FlipX = false, FlipY = false, Sound = true, Text = "", TextX = 0.5, TextY = 0.88, TextSize = 8, TextColor = 0xFFFFFFFF, EdgeColor = 0xFF000000, Edge = 8 };
        var middle = new CropFraction(0.2, 0.1, 0.5, 0.6);
        var look = new AdjustValues(12, 8, -10, 15, 20);
        (string Name, string Source, int W, int H, Part Part, CropFraction Crop, double Turn, AdjustValues Adjust, MovingOptions Options)[] jobs = [
            ("gif", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain),
            ("gif 30 a second, cut", wide, 1280, 720, new(1033, 2567), middle, 0, default, plain with { Rate = 30 }),
            ("webp high", wide, 1280, 720, new(1000, 3000), middle, 0, default, plain with { Format = "webp", Rate = 30, Quality = 90 }),
            ("webp turned, adjusted", wide, 1280, 720, new(500, 2000), middle, 12.5, look, plain with { Format = "webp", Rate = 24 }),
            ("webp backward, 2x, mirrored", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Format = "webp", Play = MovingPlay.Backward, Speed = 2, FlipX = true, FlipY = true }),
            ("webp there and back, a stop", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Format = "webp", Play = MovingPlay.ThereAndBack, Hold = 0.5 }),
            ("webp smooth loop, 3 plays", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Format = "webp", Blend = 0.5, Plays = 3 }),
            ("gif with text", wide, 1280, 720, new(1000, 2500), middle, 0, default, plain with { Text = "강아지 산책\n두 번째 줄", TextX = 0.9, TextY = 0.1, TextSize = 12, TextColor = 0xFFFFE14D, EdgeColor = 0xFF102030, Edge = 14 }),
            ("gif low quality", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Quality = 55 }),
            ("gif at most 0.3 MB", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { LimitMb = 0.3 }),
            ("mp4 with sound, half speed", wide, 1280, 720, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Format = "mp4", Speed = 0.5, Rate = 30 }),
            ("mp4 cut", wide, 1280, 720, new(1000, 3000), middle, 0, default, plain with { Format = "mp4", Rate = 30, Sound = false }),
            ("tall webp", tall, 720, 1280, new(2000, 4000), CropFraction.Whole, 0, default, plain with { Format = "webp", Rate = 30 }),
            ("tall gif cut", tall, 720, 1280, new(2000, 4000), middle, 0, default, plain),
            ("a video stored on its side, webp", turned, 720, 1280, new(1000, 3000), CropFraction.Whole, 0, default, plain with { Format = "webp" }),
            ("long video near its end, webp", longer, 320, 180, new(1195000, 1198000), CropFraction.Whole, 0, default, plain with { Format = "webp", Side = 320, Rate = 10 }),
            ("from a gif, webp", gif, 320, 240, new(500, 2500), CropFraction.Whole, 0, default, plain with { Format = "webp", Side = 320, Rate = 20 }),
            ("from a gif, gif", gif, 320, 240, new(500, 2500), middle, 0, default, plain with { Rate = 10 }),
            ("from a webp, gif", webp, 480, 360, new(500, 2500), CropFraction.Whole, 0, default, plain with { Rate = 10 }),
            ("from a webp, webp", webp, 480, 360, new(500, 2500), middle, 0, default, plain with { Format = "webp", Rate = 20 }),
        ];
        foreach (var job in jobs) {
            var (file, problem, over) = await catalog.SaveMoving(new MovingRequest { Source = job.Source, Part = job.Part, Width = job.W, Height = job.H, Crop = job.Crop, Turn = job.Turn, Adjust = job.Adjust, Options = job.Options });
            if (file == null) { Fail(job.Name + ": " + problem); continue; }
            Say("file  " + job.Name + " | " + await Task.Run(() => Facts(ffmpeg, ffprobe, file)));
        }
        catalog.Close();
        await Task.Delay(300);
        try { await Task.Run(() => Directory.Delete(data, true)); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }

    // Size, pictures, length and the pictures' fingerprint. (A moving WebP is read by our own reader.)
    static string Facts(string ffmpeg, string ffprobe, string file) {
        if (file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
            byte[] bytes = File.ReadAllBytes(file);
            using var picture = MovingPicture.Open(bytes);
            if (picture == null) return "can't be read";
            using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(bytes));
            string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(bytes))[..12];
            return $"{picture.Width}x{picture.Height} | {picture.Pictures} pictures | {picture.Ticks / picture.TicksPerSecond:0.000} s | plays {codec.RepetitionCount} | {hash}";
        }
        var (_, facts, _) = Ffmpeg.Run(ffprobe, "-v error -count_frames -show_entries stream=codec_type,width,height,nb_read_frames:format=duration -of csv=p=0 " + Ffmpeg.Quote(file));
        var (_, print, _) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -i " + Ffmpeg.Quote(file) + " -map 0:v -f md5 -");
        return Encoding.ASCII.GetString(facts).Replace("\r", "").Trim().Replace("\n", " / ") + " | " + Encoding.ASCII.GetString(print).Trim();
    }
}
