using System.Diagnostics;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// Step 3, measure first: opening the speaker is what makes the first scene of a video with sound late on this PC
// (about a second in the driver). These are the ways around it, measured.
public static partial class MpvProbe {
    public static async Task Audio() {
        Say("== mpv probe: the speaker's opening time and ways around it ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5 || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no test videos or no libmpv"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var plain = new ProbeHostWindow { Body = new Avalonia.Controls.TextBlock { Text = "warm-up" } };
        Place(plain, 640, 400);
        plain.Show();
        await Settle(plain, 400);

        // 1. A fresh player, nothing else playing.
        var a = new Player();
        await a.Open(800, 500);
        await a.Events.Ready.Task;
        double first = await a.Load(videos[0]);
        Say($"      a fresh player, nothing else making sound: first scene {first:F0} ms after loadfile");
        await Task.Delay(1500);

        // 2. A second fresh player while the first one is making sound.
        var b = new Player();
        await b.Open(800, 500);
        await b.Events.Ready.Task;
        double second = await b.Load(videos[2]);
        Say($"      a second fresh player while the first plays: first scene {second:F0} ms after loadfile");
        await Task.Delay(800);
        await b.Close();
        await a.Do(s => s.Set("pause", true));
        await Task.Delay(1500);
        var c = new Player();
        await c.Open(800, 500);
        await c.Events.Ready.Task;
        double third = await c.Load(videos[2]);
        Say($"      a fresh player while the first is paused: first scene {third:F0} ms after loadfile");
        await c.Close();
        await a.Close();
        // Long enough for the sound driver to go back to sleep.
        await Task.Delay(14000);

        // 3. Picture first: the file starts without its sound, and the sound is turned on at the first scene.
        var d = new Player();
        await d.Open(800, 500);
        await d.Events.Ready.Task;
        var clock = Stopwatch.StartNew();
        double picture = await d.Load(videos[0], "aid=no");
        await d.Do(s => s.Set("aid", "auto"));
        var seen = new List<string>();
        double soundAt = -1;
        for (int i = 0; i < 40; i++) {
            await Task.Delay(50);
            seen.Add(d.Events.TimePos.ToString("F2"));
            if (soundAt < 0 && await d.Get("current-ao") is string ao && ao.Length > 0) soundAt = clock.Elapsed.TotalMilliseconds;
        }
        Say($"      picture first: first scene {picture:F0} ms after loadfile; sound came at about {soundAt:F0} ms");
        Say($"        the time shown every 50 ms after turning the sound on: {string.Join(" ", seen)}");
        await d.Close();
        await Task.Delay(2500);

        // 4. A player kept ready: it has played a moment of silence, so its speaker is open; then the real file.
        var e = new Player();
        await e.Open(800, 500);
        await e.Events.Ready.Task;
        clock.Restart();
        double silence = await e.Load("av://lavfi:anullsrc=r=48000:cl=stereo", "pause=yes");
        Say($"      a player made ready with silence: ready {silence:F0} ms after it was asked (-1: it never started)");
        await Task.Delay(1500);
        var memory = Memory();
        double real = await e.Load(videos[0]);
        Say($"      then the real file in that player: first scene {real:F0} ms after loadfile (the ready player held {memory.Private} MB private in all)");
        double other = await e.Load(videos[3]);
        Say($"      and the next file: {other:F0} ms");
        await e.Close();

        // 5. One sound format for every file (stereo, 48 kHz, float), so the speaker is never opened again between files.
        string? stereo = await Task.Run(() => TestMedia.Made("v6-stereo-44k.mp4",
            "-f lavfi -i testsrc2=size=1280x720:rate=30:duration=8 -f lavfi -i \"anullsrc=r=44100:cl=stereo:d=8\" -ac 2 -c:v h264_mf -c:a aac -b:a 128k"));
        string? six = await Task.Run(() => TestMedia.Made("v7-51-48k.mkv",
            "-f lavfi -i testsrc2=size=1280x720:rate=30:duration=8 -f lavfi -i \"anullsrc=r=48000:cl=5.1:d=8\" -ac 6 -c:v h264_mf -c:a aac -b:a 256k"));
        if (stereo != null && six != null) {
            foreach (bool same in new[] { false, true }) {
                var f = new Player();
                if (same) await f.Open(800, 500, false, new("audio-channels", "stereo"), new("audio-samplerate", "48000"), new("audio-format", "floatp"));
                else await f.Open(800, 500);
                await f.Events.Ready.Task;
                await f.Load(videos[0]);
                await Task.Delay(700);
                var times = new List<string>();
                foreach (string file in new[] { stereo, videos[0], six, stereo, videos[3] }) {
                    times.Add((await f.Load(file)).ToString("F0"));
                    await Task.Delay(500);
                }
                Say($"      {(same ? "one sound format for every file" : "each file's own sound format")}: mono -> stereo 44.1k -> mono -> 5.1 -> stereo -> mono took {string.Join(", ", times)} ms to the first scene");
                await f.Close();
                await Task.Delay(1500);
            }
        }
        plain.Close();
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
