using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>The window that makes moving pictures: every format and way of playing, read back.</summary>
public static class MovingCheck {
    static Task<bool> Until(Func<bool> done, int ms = 60000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== the window that makes moving pictures ==");
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N")), media = Path.Combine(data, "media"), saves = Path.Combine(data, "saves");
        string ffmpeg = TestMedia.Ffmpeg()!, ffprobe = TestMedia.Ffprobe()!, video = Path.Combine(media, "소리 영상.mp4"), webp = Path.Combine(media, "움짤.webp"), gif = Path.Combine(media, "m.gif");
        await Task.Run(() => {
            Directory.CreateDirectory(media);
            Ffmpeg.Run(ffmpeg, "-v error -y -f lavfi -i testsrc2=size=1280x720:rate=30:duration=6 -f lavfi -i sine=frequency=440:duration=6 -c:v h264_mf -hw_encoding 0 -b:v 4M -pix_fmt nv12 -c:a aac " + Ffmpeg.Quote(video));
            Ffmpeg.Run(ffmpeg, "-v error -y -f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -c:v libwebp_anim -loop 0 " + Ffmpeg.Quote(webp));
            Ffmpeg.Run(ffmpeg, "-v error -y -f lavfi -i testsrc2=size=320x240:rate=10:duration=2 " + Ffmpeg.Quote(gif));
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether));
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerSetup.NewFilesFolderForChecks = saves;
        var window = MovingHere.Open(null, catalog, new MovingStart { Path = video, PositionMs = 2000, Part = new Part(1000, 3000) });
        Place(window, 1138, 663);
        Check(await Until(() => window.ReadyForChecks, 30000), "the part's pictures are read");
        var tall = new CropFrame(1280, 720);
        tall.FillShape(9.0 / 16);
        window.CutTheseForChecks(tall.Fraction, 0);
        window.ChangeForChecks(o => o with { Text = "강아지 산책", TextSize = 9 });
        await Settle(window, 2500);
        await Snap(window, "moving-window");
        await window.HoldForMaking();
        async Task Make(string what, Func<MovingOptions, MovingOptions> change, double seconds, bool sound = false) {
            window.ChangeForChecks(change);
            window.MakeForChecks();
            await Until(() => window.LastMadeForChecks != null, 120000);
            string file = window.LastMadeForChecks ?? "";
            if (!Check(file.Length > 0, what + ": made")) return;
            string facts = await Task.Run(() => {
                var (_, output, _) = Ffmpeg.Run(ffprobe, "-v error -count_frames -show_entries stream=codec_type,width,height,nb_read_frames,duration -of csv=p=0 " + Ffmpeg.Quote(file));
                return System.Text.Encoding.ASCII.GetString(output).Replace("\r", "").Replace("\n", " / ") + " " + new FileInfo(file).Length;
            });
            Check(sound == facts.Contains("audio"), $"{what}: {facts} (about {seconds} s{(sound ? ", with sound" : "")})");
        }
        var plain = new MovingOptions { Side = 480, Rate = 20 };
        await Make("gif forward", _ => plain with { Format = "gif", Text = "글자" }, 2);
        await Make("webp backward, twice as fast, mirrored", _ => plain with { Format = "webp", Play = MovingPlay.Backward, Speed = 2, FlipX = true }, 1);
        await Make("mp4 with sound at half speed", _ => plain with { Format = "mp4", Speed = 0.5 }, 4, sound: true);
        await Make("mp4 there and back, a stop at the end", _ => plain with { Format = "mp4", Play = MovingPlay.ThereAndBack, Hold = 0.5 }, 4.5);
        await Make("gif with a smooth loop, twice", _ => plain with { Format = "gif", Blend = 0.5, Plays = 2 }, 1.5);
        await Make("gif at most 0.2 MB", _ => plain with { Format = "gif", LimitMb = 0.2 }, 2);
        window.ChangeForChecks(_ => plain with { Format = "webp", Text = "결과" });
        window.SeeForChecks();
        Check(await Until(() => window.ResultForChecks > 5), $"[see the result] plays {window.ResultForChecks} pictures");
        await Settle(window, 800);
        await Snap(window, "moving-result");
        window.Close();
        foreach (string other in new[] { webp, gif }) {
            var w = MovingHere.Open(null, catalog, new MovingStart { Path = other });
            Place(w, 960, 620);
            Check(await Until(() => w.ReadyForChecks, 30000), Path.GetFileName(other) + " opens");
            w.ChangeForChecks(o => o with { Format = "gif", Text = "" });
            w.MakeForChecks();
            Check(await Until(() => w.LastMadeForChecks is { Length: > 0 }), Path.GetFileName(other) + " becomes a gif");
            w.Close();
        }
        AlbumPlayer.Windows.Feedback.Sender = text => Task.FromResult(false);
        var options = AlbumPlayer.App.Windows.OptionsWindow.Open(null);
        Place(options, 1138, 663);
        await Settle(options, 600);
        await Snap(options, "guide");
        options.Close();
        var licenses = new AlbumPlayer.App.Windows.LicensesWindow();
        Place(licenses, 860, 620);
        licenses.Show();
        await Settle(licenses, 500);
        await Snap(licenses, "licenses");
        licenses.Close();
        foreach (var part in AlbumPlayer.App.Windows.LicensesWindow.Parts) {
            string words = await Task.Run(() => { try { return AlbumPlayer.App.Windows.LicensesWindow.Read(part.File); } catch (Exception problem) { return problem.Message; } });
            Check(words.Length > 60, part.Name + ": " + words.Length + " letters");
        }
        AppState.UseForChecks(catalog);
        var folder = AlbumPlayer.App.Windows.FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
        Place(folder, 1138, 663);
        await Settle(folder, 1200);
        await Snap(folder, "folder-with-box");
        folder.Close();
        await Task.Delay(1000);
        ErrorLog.Flush(500);
        string errors = Path.Combine(data, "errors.txt");
        if (File.Exists(errors)) Fail("errors: " + await Task.Run(() => File.ReadAllText(errors)));
        string[] left = await Task.Run(() => Directory.Exists(opened.Paths.WorkDir) ? Directory.GetFiles(opened.Paths.WorkDir, "moving-*") : []);
        Check(left.Length == 0, "nothing is left in the work folder: " + string.Join(", ", left));
        catalog.Close();
    }
}
