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

/// <summary>The biggest size of a moving picture: from the options, from the window, really kept to (made-up video, no drive of this PC is looked at).</summary>
public static class GifSizeCheck {
    static Task<bool> Until(Func<bool> done, int ms = 120000) => MadeUp.Until(done, ms);

    public static async Task Run(bool onlyOver = false) {
        Say("== the biggest size of a moving picture ==");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "gifsize-" + Guid.NewGuid().ToString("N")[..8]), video = Path.Combine(root, "소리 영상.mp4");
        string ffmpeg = TestMedia.Ffmpeg()!, ffprobe = TestMedia.Ffprobe()!;
        await Task.Run(() => {
            Directory.CreateDirectory(root);
            // (Noise on it: much harder to make small than a drawing.)
            Ffmpeg.Run(ffmpeg, "-v error -y -f lavfi -i testsrc2=size=1280x720:rate=30:duration=4,noise=alls=25:allf=t -f lavfi -i sine=frequency=440:duration=4 -c:v h264_mf -hw_encoding 0 -b:v 8M -pix_fmt nv12 -c:a aac " + Ffmpeg.Quote(video));
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether));
        var opened = await MadeUp.Open(Path.Combine(root, "data"), before: MadeUp.NoDrives);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(root, "saves");
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        MovingRequest Of(MovingOptions o) => new() { Source = video, Part = new Part(0, 3000), Width = 1280, Height = 720, Options = o };
        MovingPane Open() { var w = MovingHere.Open(null, catalog, new MovingStart { Path = video, Part = new Part(0, 2000) }); Place(w, 1138, 663); return w; }
        void Options(double mb) => AppState.Change(AppSettings.MovingLimit, mb);
        try {
            if (!onlyOver) {
            // ----- ; : what the options say -----
            foreach (string format in new[] { "gif", "webp", "mp4" })
                foreach (double mb in new[] { 0, 0.5, 0.05 }) {
                    AppState.Change(AppSettings.MovingFormat, format);
                    Options(mb);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var (file, problem, over) = await catalog.SaveMoving(Of(Catalog.MovingFromSettings()));
                    long bytes = file == null ? -1 : await Task.Run(() => new FileInfo(file).Length);
                    string facts = file == null ? problem : await Task.Run(() => {
                        var (_, output, _) = Ffmpeg.Run(ffprobe, "-v error -show_entries stream=codec_type,width,height,avg_frame_rate -of csv=p=0 " + Ffmpeg.Quote(file));
                        return System.Text.Encoding.ASCII.GetString(output).Replace("\r", "").Replace("\n", " / ");
                    });
                    Check(bytes > 60 && over == 0 && (mb == 0 || bytes <= mb * 1048576), $"; {format} at most {mb} MB: {bytes / 1048576.0:F3} MB, {facts}{clock.ElapsedMilliseconds} ms");
                }
            // Not to be had: made as small as it goes, and said.
            foreach (string format in new[] { "gif", "webp", "mp4" }) {
                AppState.Change(AppSettings.MovingFormat, format);
                Options(0.01);
                var (file, _, over) = await catalog.SaveMoving(Of(Catalog.MovingFromSettings()));
                long bytes = file == null ? -1 : await Task.Run(() => new FileInfo(file).Length);
                Check(file != null && (over == 0 ? bytes <= 10485 : over == bytes), $"; {format} at most 0.01 MB: {bytes} bytes; " + (over > 0 ? "said: " + MovingPane.OverWords(Catalog.MovingFromSettings(), over) : "kept to"));
            }
            // ----- the window -----
            Options(0.4);
            var w = Open();
            Check(await Until(() => w.ReadyForChecks), "the window opens");
            Check(w.LimitForChecks is { Mb: 0.4, Own: false } && w.LimitForChecks.Note == MovingTexts.LimitFromOptions.Now, "nothing typed in it yet: the options' 0.4 (" + w.LimitForChecks.Note + ")");
            w.ChangeForChecks(o => o with { Format = "gif" });
            await w.HoldForMaking();
            w.MakeForChecks();
            await Until(() => w.LastMadeForChecks != null);
            if (w.LastMadeForChecks == null) { Fail("nothing was made: " + MovingHere.LineSays(catalog) + $"; held {w.StateForChecks.Held}; shell {w.Shell?.GetType().Name}, paused {(w.Shell as AlbumPlayer.App.Viewer.ViewerWindow)?.Engine?.Status.Paused}, motion {(w.Shell as AlbumPlayer.App.Viewer.ViewerWindow)?.Engine?.Status.Motion}, views {AlbumPlayer.App.Viewer.ViewerWindows.Open_.Count}"); return; }
            long size = await Task.Run(() => new FileInfo(w.LastMadeForChecks!).Length);
            Check(w.OverForChecks == 0 && size <= 0.4 * 1048576, $"made: {size / 1048576.0:F3} MB");
            Options(0.6);
            Check(w.LimitForChecks is { Mb: 0.6, Own: false }, "changed in the options, the window follows");
            w.ChangeForChecks(o => o with { LimitMb = 0.2 });
            w.SideForChecks.Offset = new Avalonia.Vector(0, 330);
            await Settle(w, 400);
            await Snap(w, "gifsize-own");
            Check(w.LimitForChecks is { Mb: 0.2, Own: true }, "typed in the window: " + w.LimitForChecks.Note);
            Options(0.9);
            Check(w.LimitForChecks.Mb == 0.2, "the options don't touch what was typed here");
            w.MakeForChecks();
            await Until(() => w.LastMadeForChecks != null);
            size = await Task.Run(() => new FileInfo(w.LastMadeForChecks!).Length);
            Check(size <= 0.2 * 1048576, $"and that is what it is made to: {size / 1048576.0:F3} MB");
            w.Close();
            w = Open();
            Check(w.LimitForChecks is { Mb: 0.2, Own: true }, "opened again it still has its own 0.2");
            w.ChangeForChecks(o => o with { LimitMb = 0 });
            w.Close();
            w = Open();
            Check(w.LimitForChecks is { Mb: 0, Own: true }, "0 typed in the window is no limit there, whatever the options say");
            w.ChangeForChecks(o => o with { LimitMb = 0.9 });
            Check(!w.LimitForChecks.Own, "the options' own number typed: it follows the options again");
            w.Close();
            Check(MovingOptions.Parse(AppState.Settings.Ui("moving"), new MovingOptions()).LimitMb == 0 && AppState.Settings.Ui("movingOwnLimit") == "0", "the options' number is not kept as the window's");
            // What an earlier version remembered (no mark of its own beside it).
            foreach (double old in new[] { 3.0, 0 }) {
                AppState.Remember("movingOwnLimit", null);
                AppState.Remember("moving", new MovingOptions { LimitMb = old, Rate = 24 }.ToStored());
                w = Open();
                Check(w.LimitForChecks.Mb == (old > 0 ? old : 0.9) && w.OptionsForChecks.Rate == 24, $"remembered before with {old}: {w.LimitForChecks.Mb}");
                w.Close();
            }
            }
            // Slow: ten seconds of noise do not go into 10 KB.
            AppState.Remember("movingOwnLimit", null);
            AppState.Remember("moving", null);
            Options(0.01);
            var last = Open();
            await Until(() => last.ReadyForChecks);
            last.ChangeForChecks(o => o with { Format = "gif", Speed = 0.2 });
            await last.HoldForMaking();
            last.MakeForChecks();
            await Until(() => last.LastMadeForChecks != null);
            await Settle(last, 300);
            await Snap(last, "gifsize-over");
            Check(last.OverForChecks > 10485, "not to be had: said in the window (" + last.OverForChecks + " bytes" + (last.LastMadeForChecks == null ? "; nothing made yet: " + MovingHere.LineSays(catalog) : "") + ")");
            last.SeeForChecks();
            Check(await Until(() => last.ResultForChecks > 0), "[see the result] says it too");
            await Settle(last, 300);
            await Snap(last, "gifsize-over-see");
            last.Close();
            await Task.Delay(300);
            string[] left = await Task.Run(() => Directory.Exists(opened.Paths.WorkDir) ? Directory.GetFiles(opened.Paths.WorkDir, "moving-*") : []);
            Check(left.Length == 0, "nothing is left in the work folder");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }
}
