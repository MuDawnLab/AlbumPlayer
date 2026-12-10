using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Where subtitles are drawn when the video leaves black bars (a 16:9 video in a square window): inside the
/// picture, or partly in the bar below it, and whether the part in the bar is cut off. Asked of the real libmpv,
/// both from what mpv says it draws and from what Windows shows for the window.
/// </summary>
public static partial class MpvProbe {
    public static async Task Subtitles() {
        Say("== subtitles and black bars ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5) { Fail("the made-up videos could not be made"); return; }
        if (!await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("libmpv-2.dll was not found"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        string srt = await Task.Run(() => {
            string file = Path.Combine(TempFolder(), "bars.srt");
            File.WriteAllText(file, "1\n00:00:00,000 --> 00:00:19,000\nMMMMMMMMMM 가나다라마\n\n");
            return file;
        });
        foreach (string vo in new[] { "gpu-next", "gpu" }) {
            var player = new Player();
            await player.Open(520, 520, false, new("vo", vo), new("sub-auto", "no"), new("sub-color", "#FFFFFF"), new("sub-border-size", "0"));
            var ready = await player.Events.Ready.Task;
            if (!ready.Ok) { Fail(vo + ": " + ready.Problem); continue; }
            for (int i = 0; i < 400 && !player.Events.VoConfigured; i++) await Task.Delay(5);
            await player.Load(videos[0], "pause=yes,start=1,aid=no");
            await player.Ask("sub-add", srt, "select");
            await Task.Delay(500);
            async Task Report(string what) {
                await Task.Delay(350);
                var shot = await player.Shot();
                if (shot is not { } s) { Fail(vo + " " + what + ": no picture"); return; }
                Say($"      {vo}, {what}: mpv says {Where(s.W, s.H, s.Stride, s.Data, 0, 0)}");
                var real = WindowTools.Capture(player.Host.Handle);
                if (real != null) Say($"      {vo}, {what}: Windows shows {Where(real.Width, real.Height, real.Width * 4, real.Bgra, real.ClientLeft, real.ClientTop)}");
            }
            await Report("as it comes");
            await player.Do(s => s.Set("sub-use-margins", false));
            await Report("sub-use-margins=no");
            await player.Do(s => s.Set("sub-use-margins", true));
            await player.Do(s => s.Set("sub-pos", 80.0));
            await Report("sub-pos=80");
            foreach (double at in new[] { 86.0, 88.0, 90.0 }) {
                await player.Do(s => s.Set("sub-pos", at));
                await Report("sub-pos=" + at);
            }
            await player.Do(s => s.Set("sub-pos", 100.0));
            await player.Close();
        }
    }

    // The rows that hold pure white (the subtitle's letters; the made-up video has no pure white low down), and
    // how they lie against the picture's bottom edge.
    static string Where(int w, int h, int stride, byte[] data, int left, int top) {
        int pictureHeight = (int)Math.Round((w - left * 2) * 9 / 16.0), barTop = top + (h - top - pictureHeight) / 2 + pictureHeight;
        int first = -1, last = -1, inBar = 0, inPicture = 0;
        for (int y = h / 2; y < h; y++) {
            int white = 0;
            for (int x = 0; x < w; x++) {
                int i = y * stride + x * 4;
                if (data[i] > 250 && data[i + 1] > 250 && data[i + 2] > 250) white++;
            }
            if (white < 3) continue;
            if (first < 0) first = y;
            last = y;
            if (y >= barTop) inBar += white; else inPicture += white;
        }
        return $"{w}x{h}, picture ends at row {barTop}; white rows {first}..{last}; white dots in the picture {inPicture}, in the bar {inBar}";
    }
}
