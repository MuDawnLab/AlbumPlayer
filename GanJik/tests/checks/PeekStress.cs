using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>The small scenes of a player that was just opened are of the moment that was asked for, also on a busy computer
/// (ramp.mp4 gets brighter with time, so a scene says which moment it is).</summary>
public static class PeekStress {
    static double Ms(RawFrame f) {
        int x = f.Width / 2, y = f.Height / 2;
        return f.Data[y * f.Stride + x * 4 + 1] / 255.0 * 40000;
    }

    public static async Task Run() {
        Say("== small scenes of a player that was just opened ==");
        string media = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "movingfiles", "media");
        await Task.Run(() => { MadeUp.MovingMedia(TestMedia.Ffmpeg()!, media); MpvLibrary.EnsureLoaded(); });
        string ffprobe = TestMedia.Ffprobe()!, file = Path.Combine(media, "ramp.mp4");
        int wrong = 0, none = 0, all = 0;
        using var stop = new CancellationTokenSource();
        for (int i = 0; i < Environment.ProcessorCount; i++) _ = Task.Factory.StartNew(() => { while (!stop.IsCancellationRequested) Thread.SpinWait(20000); }, TaskCreationOptions.LongRunning);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 40; i++) {
            using var peek = await Task.Run(() => ScenePeek.Open(file, ffprobe));
            foreach (double ms in new[] { 20000.0, 9000, 31000 }) {
                var done = new TaskCompletionSource<RawFrame?>();
                peek!.Small(ms, 100, f => done.TrySetResult(f), true);
                var got = await done.Task;
                all++;
                if (got == null) none++;
                else if (Math.Abs(Ms(got) - ms) > 260) { wrong++; Say($"      round {i}: asked for {ms}, got {Ms(got):0}"); }
            }
        }
        // One player asked over and over, as the strip does when it is moved: in jumps and in steps, at once and after a rest.
        int wrongLater = 0, later = 0;
        for (int player = 0; player < 4; player++) {
            using var one = await Task.Run(() => ScenePeek.Open(file, ffprobe));
            using var two = one!.Another();
            var random = new Random(player);
            for (int i = 0; i < 160; i++) {
                double ms = i % 3 == 0 ? random.Next(500, 39000) : Math.Min(39000, 1000 + i * 200);
                var rough = new TaskCompletionSource<RawFrame?>();
                if (i % 2 == 0) one.Small(random.Next(500, 39000), 100, f => rough.TrySetResult(f)); else rough.SetResult(null);
                var done = new TaskCompletionSource<RawFrame?>();
                two.Small(ms, 100, f => done.TrySetResult(f), true);
                var got = await done.Task;
                await rough.Task;
                later++;
                if (got == null || Math.Abs(Ms(got) - ms) > 400) { wrongLater++; if (wrongLater < 12) Say($"      player {player}, request {i}: asked for {ms}, got {(got == null ? "nothing" : Ms(got).ToString("0"))}"); }
                if (i % 16 == 15) await Task.Delay(random.Next(0, 200));
            }
        }
        Check(wrongLater == 0, $"{later} more from players that go on: {wrongLater} of another moment ({watch.ElapsedMilliseconds} ms)");
        stop.Cancel();
        Check(wrong == 0 && none == 0, $"{all} scenes: {wrong} of another moment, {none} not there ({watch.ElapsedMilliseconds} ms)");
    }
}
