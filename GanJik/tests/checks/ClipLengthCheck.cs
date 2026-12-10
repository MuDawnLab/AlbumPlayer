using System.Diagnostics;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Changing only how long a cover moves: the rest of the cover stays, the old moving part plays until the new one is
/// there, nothing is made while a video plays, other reading of the drive does not wait for it, and what was waiting
/// when the program was closed is made the next time. The stalls are written down.
/// </summary>
public static class ClipLengthCheck {
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== how long a cover moves ==");
        string? ffmpeg = TestMedia.Ffmpeg(), ffprobe = TestMedia.Ffprobe();
        if (ffmpeg == null || ffprobe == null) { Fail("no FFmpeg in .ffmpeg\\bin"); return; }
        var made = await Task.Run(() => (Big: TestMedia.Video("v5-4k30-20.mp4", 3840, 2160, 30, 20), Small: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20)));
        if (made.Big == null || made.Small == null) { Fail("no test videos"); return; }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(data, "media"), file = Path.Combine(media, "4K 영상.mp4"), small = Path.Combine(media, "작은 영상.mp4");
        await Task.Run(() => { Directory.CreateDirectory(media); File.Copy(made.Big, file); File.Copy(made.Small, small); });
        // (At first what is made waits until no video is open in a large view at all; this looks at the way that waits only
        // while one plays.)
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean)
            .With(AppSettings.MakeWhen, AppSettings.MakeAfterPlay));
        var opened = await MadeUp.Open(data, AlbumPlayer.Core.Place.Covered);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.UseForChecks(catalog);
        ErrorLog.Use(data);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, ffprobe); });
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        string waiting = Path.Combine(opened.Paths.Root, "clips-waiting.txt");
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
        try {
            async Task<CoverRecord?> Cover(string path, CropFraction crop) {
                var peek = await Task.Run(() => ScenePeek.Open(path, ffprobe));
                if (peek == null) return null;
                var frame = await peek.SceneForCheck(2000);
                peek.Dispose();
                var outcome = await catalog.SaveCover(new CoverDraft { Path = path, SceneMs = 2000, Frame = frame, DurationMs = 20000, Crop = crop, Adjust = new AdjustValues(10, 5, 0, 0, 0) });
                if (!outcome.Made) return null;
                await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
                return catalog.Model.Cover(outcome.Cover!.Id);
            }
            var cover = await Cover(file, new CropFraction(0.1, 0.1, 0.8, 0.8));
            if (!Check(cover is { HasClip: true }, "a cover of a 4K video")) return;
            long id = cover!.Id;
            Check(Math.Abs(cover.ClipMs - 5000) < 120, $"a new cover moves for 5 seconds ({cover.ClipMs} ms)");
            string clip = opened.Paths.ClipFile(id, cover.Revision), still = opened.Paths.CoverFile(id, cover.Revision);
            async Task<(int W, int H, long Ms)> Facts() => await Task.Run(() => Ffmpeg.Probe(ffprobe, clip) is { } f ? (f.Width, f.Height, (long)f.DurationMs) : (0, 0, 0L));
            var before = await Facts();
            byte[] stillBefore = await Task.Run(() => File.ReadAllBytes(still));
            // The first pictures of what was made, to see that the picture is the same one afterwards.
            byte[] First() => Ffmpeg.Run(ffmpeg, "-v error -nostdin -i " + Ffmpeg.Quote(clip) + " -frames:v 1 -vf scale=320:-2 -pix_fmt gray -f rawvideo pipe:1", 60000).Output;
            byte[] firstBefore = await Task.Run(First);
            Check(!File.Exists(waiting), "nothing is waiting");

            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Covered);
            Place(window, 1138, 663);
            window.Show();
            await Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count > 0);
            await Settle(window, 300);
            var tile = window.Tiles.Tiles[0];
            Check(window.CoverEntriesForChecks(tile).Any(e => e.Label == CoverTexts.MenuClip.Now && e.Run != null), "the tile's menu has the line");
            // The small window, filled in as a person would.
            var ask = new ClipLengthWindow(catalog.ClipSecondsOf(cover), 1);
            ask.Show();
            Check(ask.BoxForChecks.Text == "5", "it opens with the cover's own seconds: " + ask.BoxForChecks.Text);
            await Settle(ask, 200);
            await Snap(ask, "clip-length");
            ask.Close();

            // ----- longer, with the tile moving meanwhile -----
            window.Tiles.HoverForChecks(0);
            Check(await Until(() => window.Tiles.MovingTileForChecks == 0, 6000), "the tile moves");
            await Task.Delay(500);
            int calm = window.Tiles.MovingPicturesShown;
            var calmClock = Stopwatch.StartNew();
            await Task.Delay(3000);
            Say($"      nothing being made: {(window.Tiles.MovingPicturesShown - calm) / calmClock.Elapsed.TotalSeconds:F1} pictures a second");
            int shownBefore = window.Tiles.MovingPicturesShown;
            double from = LagWatch.Now;
            var clock = Stopwatch.StartNew();
            var change = catalog.ChangeClipLength(id, 10);
            await Until(() => catalog.Guard.HoldsCover(id), 5000);
            Check(File.Exists(waiting), "it is on the list while it is being made");
            // Another file of the same drive is read meanwhile: it must not wait for the making.
            var reading = Stopwatch.StartNew();
            long worst = 0;
            int reads = 0;
            while (!change.IsCompleted && clock.ElapsedMilliseconds < 120000) {
                reading.Restart();
                await catalog.Disk.Run(small, WorkRank.OnScreen, () => new FileInfo(small).Length);
                worst = Math.Max(worst, reading.ElapsedMilliseconds);
                reads++;
                await Task.Delay(50);
            }
            Check(await change == ClipAnswer.Made, $"made in {clock.ElapsedMilliseconds} ms");
            Say($"      while it was made: {watch.Between(from, LagWatch.Now)}; other reading of the drive waited {worst} ms at most ({reads} times); the tile showed {(window.Tiles.MovingPicturesShown - shownBefore) / clock.Elapsed.TotalSeconds:F1} pictures a second");
            Check(window.Tiles.MovingPicturesShown - shownBefore > 10, "the tile went on moving meanwhile");
            window.Tiles.HoverForChecks(-1);
            var after = await Facts();
            var now = catalog.Model.Cover(id)!;
            Check(Math.Abs(after.Ms - 10000) < 150 && now.ClipMs == after.Ms || Math.Abs(now.ClipMs - 10000) < 150, $"it is 10 seconds long now ({after.Ms} ms)");
            Check((after.W, after.H) == (before.W, before.H), $"the size is the same: {after.W} by {after.H}");
            Check(now with { ClipMs = 0 } == cover with { ClipMs = 0 }, "nothing else of the cover changed");
            Check(await Task.Run(() => stillBefore.AsSpan().SequenceEqual(File.ReadAllBytes(still))), "the still picture is byte for byte the same");
            byte[] firstAfter = await Task.Run(First);
            double apart = firstAfter.Length == firstBefore.Length && firstAfter.Length > 0 ? firstAfter.Zip(firstBefore, (a, b) => Math.Abs(a - b)).Average() : 255;
            Check(apart < 2, $"it starts with the same picture ({apart:F2} of 255 apart)");
            Check(!File.Exists(waiting), "and the list is empty again");
            window.Tiles.HoverForChecks(0);
            Check(await Until(() => window.Tiles.MovingTileForChecks == 0, 6000), "the new one moves in the tile");
            window.Tiles.HoverForChecks(-1);

            // ----- shorter, twice at once: the last one counts -----
            var one = catalog.ChangeClipLength(id, 4);
            var two = catalog.ChangeClipLength(id, 2);
            Check(await two == ClipAnswer.Made && await one is ClipAnswer.Stopped or ClipAnswer.Made, "asked for twice, the last one counts");
            Check(Math.Abs(catalog.Model.Cover(id)!.ClipMs - 2000) < 120, $"2 seconds ({catalog.Model.Cover(id)!.ClipMs} ms)");

            // ----- changed afterwards, a cover keeps its own length -----
            var changed = await catalog.SaveCover(new CoverDraft { Path = file, CoverId = id, SceneMs = 3000, Frame = await Frame(file, 3000, ffprobe), Crop = cover.Crop, DurationMs = 20000 });
            Check(changed.Made && await Until(() => catalog.Jobs.Summary().Open == 0 && catalog.Model.Cover(id)!.HasClip, 120000) && Math.Abs(catalog.Model.Cover(id)!.ClipMs - 2000) < 120,
                $"a changed cover still moves for its own 2 seconds ({catalog.Model.Cover(id)!.ClipMs} ms)");
            clip = opened.Paths.ClipFile(id, catalog.Model.Cover(id)!.Revision);

            // ----- a video plays: nothing is made until it stops -----
            var viewer = ViewerWindows.Open(catalog, [new ViewerItem(file, "4K 영상.mp4", MediaKind.Video)], 0, null)!;
            Place(viewer, 1138, 663);
            Check(await Until(() => viewer.Status is { Showing: true, Motion: true, Paused: false } && catalog.Playing.Busy), "a video plays");
            from = LagWatch.Now;
            await Task.Delay(3000);
            Say($"      just opened, nothing asked for: {watch.Between(from, LagWatch.Now)}");
            from = LagWatch.Now;
            await Task.Delay(3000);
            Say($"      playing on: {watch.Between(from, LagWatch.Now)}");
            from = LagWatch.Now;
            change = catalog.ChangeClipLength(id, 10);
            await Task.Delay(3000);
            Check(!change.IsCompleted && Running() == 0 && !catalog.Guard.Any, "nothing is made and nothing held while it plays");
            // (Why it waits is said on the line of work.)
            bool WaitsWhilePlaying(bool held) => catalog.Line.Snapshot().Any(e => (!held || e.Held) && catalog.Line.WhyOf(e) == MakeTexts.WhilePlaying.Now);
            Check(WaitsWhilePlaying(false), "the list of work says why: " + MovingHere.LineSays(catalog));
            Say($"      while it waited: {watch.Between(from, LagWatch.Now)}");
            viewer.Engine!.SetPaused(true);
            Check(await Until(() => Running() > 0, 8000), "paused: it begins");
            from = LagWatch.Now;
            clock.Restart();
            viewer.Engine!.SetPaused(false);
            // (What was begun stands still where it is, to go on from there once the video stops again.)
            Check(await Until(() => WaitsWhilePlaying(true), 5000), $"playing again: it stands still after {clock.ElapsedMilliseconds} ms ({MovingHere.LineSays(catalog)})");
            await Task.Delay(1500);
            Check(!change.IsCompleted && WaitsWhilePlaying(true), "and waits again");
            Say($"      stopping it: {watch.Between(from, LagWatch.Now)}");
            Check(Math.Abs(catalog.Model.Cover(id)!.ClipMs - 2000) < 120 && File.Exists(clip), "what was there before is still there");

            // ----- closed while it waits: made the next time -----
            viewer.Close();
            window.Close();
            await Task.Delay(50);
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            await Until(() => change.IsCompleted, 8000);
            Check(File.Exists(waiting), "closed before it was made: it is still on the list");
            opened = await MadeUp.Open(data, AlbumPlayer.Core.Place.Covered);
            catalog = opened.Catalog;
            AppState.UseForChecks(catalog);
            await Task.Run(() => catalog.UseToolsForChecks(ffmpeg, ffprobe));
            Check(catalog.ClipSecondsOf(catalog.Model.Cover(id)!) == 10, "opened again, it knows what was asked for");
            await Task.Run(catalog.ResumeClips);
            Check(await Until(() => Math.Abs(catalog.Model.Cover(id)!.ClipMs - 10000) < 150, 120000), $"and makes it ({catalog.Model.Cover(id)!.ClipMs} ms)");
            Check(await Until(() => !File.Exists(waiting), 5000), "the list is empty");

            // ----- the original is not there -----
            await Task.Run(() => File.Move(file, file + ".away"));
            Check(await catalog.ChangeClipLength(id, 3) == ClipAnswer.NoOriginal, "without the original it says so");
            Check(Math.Abs(catalog.Model.Cover(id)!.ClipMs - 10000) < 150 && catalog.Model.Cover(id)!.HasClip && !catalog.Guard.Any, "and leaves everything as it was");
            await Task.Run(() => { if (Directory.Exists(opened.Paths.WorkDir)) Check(!Directory.EnumerateFiles(opened.Paths.WorkDir, "clip-*").Any(), "nothing is left in work"); });

            // The options' card: the words come only above five seconds.
            AppState.UseForChecks(AppState.Settings.With(AppSettings.ClipSeconds, 8));
            var card = new AlbumPlayer.App.Windows.OptionsWindow { Width = 900, Height = 600 };
            card.Show();
            card.Go("gif", AppSettings.ClipSeconds.Key);
            await Settle(card, 300);
            await Snap(card, "clip-length-option");
            card.Close();
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            if (ErrorLog.FilePath is { } errors && File.Exists(errors)) {
                var lines = await Task.Run(() => File.ReadAllLines(errors));
                foreach (string line in lines.Take(12)) Say("      errors.txt: " + line);
                Check(lines.Length == 0, "nothing was written to errors.txt");
            }
        } finally {
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }

    // The FFmpegs this check started.
    static int Running() {
        int count = 0;
        foreach (var p in Process.GetProcessesByName("ffmpeg")) using (p) {
            try { if (p.MainModule?.FileName.StartsWith(TestMedia.Root(), StringComparison.OrdinalIgnoreCase) == true) count++; }
            catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        return count;
    }

    static async Task<RawFrame?> Frame(string path, double at, string ffprobe) {
        var peek = await Task.Run(() => ScenePeek.Open(path, ffprobe));
        if (peek == null) return null;
        try { return await peek.SceneForCheck(at); } finally { peek.Dispose(); }
    }

    static Task<RawFrame?> SceneForCheck(this ScenePeek peek, double at) => CoverChecks.Scene(peek, at);
}
