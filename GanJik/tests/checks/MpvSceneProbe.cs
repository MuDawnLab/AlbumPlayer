using System.Diagnostics;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// The second, windowless player draws small scenes for the seek bar in software. With one real file (4K, 60
// scenes a second, AV1) mpv ended the whole program there ("Assertion failed ... repack.c"). This asks it for
// small scenes of a file at several sizes, with the player's options as they are or with others given in
// GANJIK_SCENE_OPTS ("name=value;name=value"), one run for each try (a failed try ends the run).
//   GANJIK_SCENE_FILE   path to the sample video file (optional override)
public static partial class MpvProbe {
    public static async Task Scenes() {
        string? file = Environment.GetEnvironmentVariable("GANJIK_SCENE_FILE") is { Length: > 0 } asked ? asked
            : TestMedia.RealFile("4K60p 테스트.mp4");
        if (file == null) { Say("      (no sample video: skipped)"); return; }
        string options = Environment.GetEnvironmentVariable("GANJIK_SCENE_OPTS") ?? "";
        Say($"== small scenes of {Path.GetFileName(file)} from the second player; options: {(options.Length > 0 ? options : "as they are")} ==");
        if (!await Task.Run(() => File.Exists(file)) || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no such file, or no libmpv"); return; }
        SceneSource.ExtraOptionsForChecks = options.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', 2)).Where(p => p.Length == 2).Select(p => new KeyValuePair<string, string>(p[0], p[1])).ToList();
        var source = new SceneSource();
        try {
            var clock = new Stopwatch();
            foreach (int side in new[] { 540, 360, 240, 426, 427, 303, 126 })
                foreach (double at in new[] { 20000.0, 90000.0 }) {
                    var done = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    clock.Restart();
                    Say($"      asking for a scene at most {side} on a side, at {at / 1000:F0} s ...");
                    source.Small(file, "", at, side, frame => done.TrySetResult(frame));
                    var got = await Task.WhenAny(done.Task, Task.Delay(8000)) == done.Task ? done.Task.Result : null;
                    Say(got == null ? "      ... nothing came" : $"      ... {got.Width}x{got.Height} after {clock.Elapsed.TotalMilliseconds:F0} ms");
                }
            // And the video's own scene at exact moments (what "save as new JPG" and automatic adjustment ask for
            // while adjustments are on).
            foreach (double at in new[] { 1234.0, 45678.0, 45711.0 }) {
                var done = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
                clock.Restart();
                source.Exact(file, "", at, frame => done.TrySetResult(frame));
                var got = await Task.WhenAny(done.Task, Task.Delay(9000)) == done.Task ? done.Task.Result : null;
                Say(got == null ? $"      exact scene at {at / 1000:F3} s: nothing came ({clock.Elapsed.TotalMilliseconds:F0} ms)" : $"      exact scene at {at / 1000:F3} s: {got.Width}x{got.Height} after {clock.Elapsed.TotalMilliseconds:F0} ms");
            }
            Check(true, "the program is still here after every size");
        } finally {
            source.Close();
            SceneSource.ExtraOptionsForChecks = [];
            await MpvSessions.ShutdownAll(4000);
        }
    }
}
