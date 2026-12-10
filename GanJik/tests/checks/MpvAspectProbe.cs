using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// A video whose picture dots are not square (720x480 shown as 16:9): what does mpv show it as when
// video-aspect-override is "no", "-1" or a number? The large view sets this option when a picture is turned and
// has to put it back exactly as the file wants it.
public static partial class MpvProbe {
    public static async Task Aspect() {
        Say("== mpv probe: a video with dots that are not square, and video-aspect-override ==");
        if (!await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no libmpv"); return; }
        string? file = await Task.Run(() => TestMedia.Made("v10-wide-dots.mp4", "-f lavfi -i testsrc2=size=720x480:rate=30:duration=3 -vf setsar=32/27 -c:v h264_mf -g 30"));
        if (file == null) { Fail("the made-up video could not be made"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var player = new Player();
        await player.Open(640, 400);
        await player.Events.Ready.Task;
        await player.Load(file, "pause=yes");
        async Task<string> Shown(string what) {
            await Task.Delay(400);
            var value = await player.Get("video-params") as Dictionary<string, object?>;
            return $"{what}: shown as {value?.GetValueOrDefault("dw")}x{value?.GetValueOrDefault("dh")} (the option reads back as {await player.Get("video-aspect-override")})";
        }
        Say("      " + await Shown("as the file comes"));
        foreach (string value in new[] { "no", "-1", "1.5", "-1", "0", "original" }) {
            await player.Do(s => s.Set("video-aspect-override", value));
            Say("      " + await Shown("video-aspect-override=" + value));
        }
        await player.Close();
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
