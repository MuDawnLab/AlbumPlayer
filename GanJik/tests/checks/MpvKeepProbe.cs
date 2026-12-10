using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// Looking through a folder of photos, moving pictures and videos, the speaker is closed at every file without
// sound and opened again at the next one with sound, and each of those holds the next file back. Measured here:
// the same walk through such a folder the plain way, and with a short silent sound file given to every file, so
// there is always a sound track and the speaker, once open, stays open.
public static partial class MpvProbe {
    public static async Task KeepSpeaker() {
        Say("== mpv probe: keeping the speaker open through files without sound ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5 || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no test videos or no libmpv"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var (photo, moving, silent, quiet) = await Task.Run(() => {
            string p = TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3);
            string? g = TestMedia.Made("m-moving.gif", "-f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -loop 0");
            string? s = TestMedia.Video("v8-5fps.mp4", 1280, 720, 5, 8, sound: false);
            string wav = Path.Combine(TempFolder(), SilentSound.FileName);
            File.WriteAllBytes(wav, SilentSound.Wav(0.2));
            return (p, g, s, wav);
        });
        if (moving == null || silent == null) { Fail("the made-up moving picture or silent video could not be made"); return; }
        // A folder as it is looked through: sound, photo, sound, moving picture, silent video, sound, photo, sound.
        (string Name, string Path)[] walk = [
            ("tall video", videos[1]), ("photo", photo), ("60 fps video", videos[3]), ("moving picture", moving), ("silent video", silent),
            ("video", videos[0]), ("photo", photo), ("tall video", videos[1]), ("moving picture", moving), ("60 fps video", videos[3]),
        ];
        foreach (bool keep in new[] { false, true }) {
            foreach (int pause in new[] { 200, 1000 }) {
                var player = new Player();
                var options = new List<KeyValuePair<string, string>> { new("audio-channels", "stereo"), new("audio-samplerate", "48000"), new("audio-format", "floatp") };
                if (keep) options.Add(new("audio-files", quiet));
                await player.Open(800, 500, false, options.ToArray());
                await player.Events.Ready.Task;
                string sound = keep ? "aid=1" : "aid=auto";
                await player.Load(videos[0], sound);
                await Task.Delay(2500);   // the speaker is open by now
                var times = new List<string>();
                foreach (var (name, path) in walk) {
                    double ms = await player.Load(path, sound);
                    await Task.Delay(pause);
                    string ao = await player.Get("current-ao") as string ?? "";
                    times.Add($"{name} {ms:F0}{(ao.Length > 0 ? "" : " (speaker closed)")}");
                }
                Say($"      {(keep ? "a silent sound file with every file" : "the plain way")}, {pause} ms on each file: {string.Join(", ", times)}");
                if (keep) {
                    // The moving picture must still go round, and a video must still end and start again.
                    await player.Load(moving, sound);
                    var seen = new List<double>();
                    for (int i = 0; i < 9; i++) { await Task.Delay(500); seen.Add(player.Events.TimePos); }
                    bool wrapped = seen.Zip(seen.Skip(1), (a, b) => b < a - 0.5).Any(x => x);
                    Check(wrapped, $"with the silent sound file a moving picture of 3 s still goes round ({string.Join(" ", seen.Select(t => t.ToString("F1")))})");
                    var tracks = await player.Get("track-list") as List<object?>;
                    Say("        its tracks: " + string.Join("; ", (tracks ?? []).OfType<Dictionary<string, object?>>().Select(t => $"{t.GetValueOrDefault("type")} id {t.GetValueOrDefault("id")} external {t.GetValueOrDefault("external")} selected {t.GetValueOrDefault("selected")}")));
                    await player.Load(videos[0], sound);
                    await Task.Delay(400);
                    tracks = await player.Get("track-list") as List<object?>;
                    Say("        a video's tracks: " + string.Join("; ", (tracks ?? []).OfType<Dictionary<string, object?>>().Select(t => $"{t.GetValueOrDefault("type")} id {t.GetValueOrDefault("id")} external {t.GetValueOrDefault("external")} selected {t.GetValueOrDefault("selected")}")));
                    await player.Load(photo, sound);
                    await Task.Delay(1500);
                    Say($"        a photo: duration {await player.Get("duration")}, time {await player.Get("time-pos")}, idle {await player.Get("core-idle")}, speaker {await player.Get("current-ao")}");
                }
                await player.Close();
                await Task.Delay(1500);
            }
        }
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
