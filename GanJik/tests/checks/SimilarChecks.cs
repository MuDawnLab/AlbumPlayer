using System.Diagnostics;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first: finding similar photos among 1,000 and 10,000 made-up pictures (one in twenty an exact
/// copy, one in twenty a recompressed smaller copy), how long it takes, and that the screen never waits meanwhile.
/// The pictures are read by the helper copy of the program (this program started with --similar), as in the app.
/// </summary>
public static class SimilarChecks {
    /// <summary>Made once and kept between runs (they take a while to make).</summary>
    public static string Folder(int count) {
        string folder = Path.Combine(MadeUp.Root, "similar-" + count);
        string done = Path.Combine(folder, ".made");
        if (File.Exists(done)) return folder;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        for (int i = 0; i < count; i++) {
            string sub = Path.Combine(folder, "묶음 " + (i / 500 + 1));
            Directory.CreateDirectory(sub);
            string file = Path.Combine(sub, "사진 " + i.ToString("D5") + ".jpg");
            string Before(int back) => Path.Combine(folder, "묶음 " + ((i - back) / 500 + 1), "사진 " + (i - back).ToString("D5") + ".jpg");
            if (i % 20 == 0 && i > 0) { File.Copy(Before(1), file); continue; }       // an exact copy of the one before
            if (i % 20 == 1 && i > 1) {                                                 // the one before that, smaller and recompressed
                using var original = Pictures.Read(Before(2))!;
                using var smaller = original.Resize(new SKImageInfo(288, 216, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear));
                Pictures.SaveJpeg(smaller, file, 55);
                continue;
            }
            using var picture = Blocks(i);
            Pictures.SaveJpeg(picture, file, 88);
        }
        File.WriteAllText(done, "");
        return folder;
    }

    // A picture of 8×6 blocks of colours from the seed: pictures of different seeds look different to the fingerprint.
    static SKBitmap Blocks(int seed) {
        var random = new Random(seed * 7919 + 17);
        var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint();
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 8; x++) {
                paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                canvas.DrawRect(x * 40, y * 40, 40, 40, paint);
            }
        return bitmap;
    }

    /// <summary>
    /// The collection as a person uses it, on 42 copies of the made-up pictures (two exact pairs, two nearly-the-same
    /// trios): the page, the compare window for both kinds, choosing, putting back, closing (the choice goes then),
    /// with pictures to look at in light colours at the sizes the person uses. The Recycle Bin is played by a folder.
    /// </summary>
    public static async Task Flow() {
        Say("== similar photos as used: the page, the compare window, choosing and closing; pictures in out\\ ==");
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.UseForChecks(basic);
        string source = await Task.Run(() => Folder(1000));
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "similar-flow-" + Guid.NewGuid().ToString("N")[..8]);
        string photos = Path.Combine(root, "사진"), bin = Path.Combine(root, "휴지통 대신");
        await Task.Run(() => {
            Directory.CreateDirectory(photos);
            Directory.CreateDirectory(bin);
            foreach (string file in Directory.GetFiles(source, "*.jpg", SearchOption.AllDirectories).Order().Take(42)) File.Copy(file, Path.Combine(photos, Path.GetFileName(file)));
        });
        string data = Path.Combine(root, "data");
        var world = await MadeUp.Open(data, before: catalog => MadeCheck.OnlyOwnDrive(catalog, data));
        var catalog = world.Catalog;
        catalog.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)));
        var windows = new List<Avalonia.Controls.Window>();
        try {
            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
            windows.Add(window);
            Place(window, 1280, 672);
            FolderWindows.Track(window);
            window.Show();
            await Settle(window);
            var search = catalog.Similar;
            search.Folders.Clear();
            search.AddFolder(photos);
            // A stall over 50 ms is written down with the name of what was going on.
            ErrorLog.Use(root);
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input), logOverMs: 50);
            // Each step is measured on its own (taking pictures and setting sizes for them belong to the check, not to the person).
            var steps = new List<(string Name, LagWatch.Report Lag)>();
            double from = 0;
            void Begin() => from = LagWatch.Now;
            void End(string name) {
                var lag = watch.Between(from, LagWatch.Now);
                steps.Add((name, lag));
                if (lag.Over16 > 0) Say($"      {name}: {lag}; " + string.Join(", ", watch.Stalls(from, LagWatch.Now, 16).Take(8).Select(x => $"{x.WaitMs:F0} ms at {x.StartMs - from:F0}")));
            }
            Begin();
            search.Start(quick: false);
            await MadeUp.Until(() => !search.Busy && !search.Grouping && window.Tiles.Tiles.Count > 0, 60000);
            await Settle(window, 400);
            End("finding and the page coming");
            Check(search.Exact.Count == 2 && search.Near.Count == 2 && window.Tiles.Tiles.Count == 4,
                $"42 pictures: {search.Exact.Count} exact and {search.Near.Count} nearly-the-same groups, {window.Tiles.Tiles.Count} tiles on the page");
            foreach (var (w, h) in new[] { (1280, 672), (1138, 663), (960, 672) }) {
                window.Width = w; window.Height = h;
                await Settle(window, 300);
                await Snap(window, $"similar-page-exact-{w}x{h}");
            }
            window.Width = 1280; window.Height = 672;
            await Settle(window, 400);
            Begin();
            search.ShowNear = true;
            search.ViewChanged();
            await MadeUp.Until(() => window.Tiles.Tiles.Count == 6, 5000);
            await Settle(window, 400);
            End("the other list");
            await Snap(window, "similar-page-near-1280x672");
            Begin();
            window.OpenSimilarListForChecks();
            await Settle(window, 300);
            End("the [Look in] list opening");

            // Nearly the same: two pictures side by side; keep the left one, the right one goes when the window closes.
            var group = search.Near[0];
            Begin();
            var compare = SimilarCompareWindow.Open(window, catalog, group, null, null);
            windows.Add(compare);
            Place(compare, 1280, 672);
            await MadeUp.Until(() => compare.ReadyForChecks, 8000);
            await Settle(compare, 300);
            End("the compare window opening");
            await Snap(compare, "similar-compare-near-1280x672");
            compare.Width = 960; compare.Height = 672;
            await Settle(compare, 300);
            await Snap(compare, "similar-compare-near-960x672");
            Begin();
            compare.ToggleInfoForChecks();
            await Settle(compare, 200);
            End("details (Tab)");
            await Snap(compare, "similar-compare-near-details");
            // Full screen: the window's title bar floats with the top band and takes no room, so the
            // pictures reach the top of the screen; both go when the mouse is away, and all is as before afterwards.
            compare.ToggleFullScreen();
            await Settle(compare, 500);
            double top = Avalonia.VisualExtensions.TranslatePoint(compare.RootForChecks, default, compare)?.Y ?? -1;
            bool shown = compare.TitleBar.IsVisible && compare.TitleBar.Bounds.Height > 20;
            await Snap(compare, "similar-compare-full-bars");
            await Task.Delay(2900);
            await Settle(compare, 200);
            bool barsGone = !compare.TitleBar.IsVisible;
            await Snap(compare, "similar-compare-full");
            compare.ToggleFullScreen();
            await Settle(compare, 500);
            double back = Avalonia.VisualExtensions.TranslatePoint(compare.RootForChecks, default, compare)?.Y ?? -1;
            Check(compare.IsFullScreen == false && shown && barsGone && Math.Abs(top) < 1 && compare.TitleBar.IsVisible && back > 20,
                $"full screen: the title bar is over the pictures (they begin at {top:F0}), it goes with the bars ({barsGone}), and afterwards it is above them again ({back:F0})");
            var right = compare.SlotsForChecks[1]!;
            Begin();
            compare.ChooseForChecks(0);
            await MadeUp.Until(() => compare.ReadyForChecks, 8000);
            await Settle(compare, 300);
            End("choosing 1");
            bool stillThere = await Task.Run(() => File.Exists(right.Path));
            Begin();
            compare.Close();
            await MadeUp.Until(() => SimilarCompareWindow.ChainForChecks.IsCompleted && !search.Working, 10000);
            await SimilarCompareWindow.ChainForChecks;
            await MadeUp.Until(() => !search.Grouping, 5000);
            await Settle(window, 200);
            End("closing (the photo goes)");
            bool gone = await Task.Run(() => !File.Exists(right.Path) && File.Exists(Path.Combine(bin, right.Name)));
            Check(stillThere && gone && !search.Files.Contains(right),
                $"choosing the left photo keeps the right one until the window closes, then it goes to the Recycle Bin and leaves the groups (stayed meanwhile {stillThere}, gone after {gone})");

            // Exactly the same: the folder list, number 1 keeps it there, the copy goes with the next group or closing.
            search.ShowNear = false;
            search.ViewChanged();
            var exact = search.Exact[0];
            var keeper = exact.Files[0];
            var copy = exact.Files[1];
            await Task.Run(() => { File.Move(copy.Path, copy.Path + ".old"); File.Copy(copy.Path + ".old", copy.Path); });
            var refused = await catalog.RecycleSimilar(copy, [exact], [copy], null);
            Check(!refused.Gone && File.Exists(copy.Path) && !File.Exists(Path.Combine(bin, copy.Name)),
                $"a namesake of the duplicate stays even if its contents, size and modification time are identical (id {copy.FileId}, gone {refused.Gone}, {refused.Problem})");
            if (refused.Gone) return;
            await Task.Run(() => { File.Move(copy.Path, copy.Path + ".other"); File.Move(copy.Path + ".old", copy.Path); });
            Begin();
            var tidy = SimilarCompareWindow.Open(window, catalog, exact, null, null);
            windows.Add(tidy);
            Place(tidy, 1138, 663);
            await MadeUp.Until(() => tidy.ReadyForChecks, 8000);
            await Settle(tidy, 300);
            End("the exact-copies window opening");
            await Snap(tidy, "similar-compare-exact-1138x663");
            Begin();
            tidy.PickForChecks(0);
            await Settle(tidy, 200);
            End("number 1");
            await Snap(tidy, "similar-compare-exact-card");
            Begin();
            tidy.Close();
            await MadeUp.Until(() => SimilarCompareWindow.ChainForChecks.IsCompleted && !search.Working, 10000);
            await SimilarCompareWindow.ChainForChecks;
            await Settle(window, 200);
            End("closing (the copy goes)");
            bool copyGone = await Task.Run(() => !File.Exists(copy.Path) && File.Exists(keeper.Path));
            Check(copyGone, $"the folder chosen keeps “{keeper.Name}”, its copy went to the Recycle Bin when the window closed");

            // At 150% "text and button size".
            AppState.UseForChecks(basic.With(AppSettings.UiScale, 150));
            var bigger = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
            windows.Add(bigger);
            Place(bigger, 1138, 663);
            bigger.Show();
            await MadeUp.Until(() => bigger.Tiles.Tiles.Count > 0, 5000);
            await Settle(bigger, 400);
            await Snap(bigger, "similar-page-1138x663-150");
            Begin();
            var near150 = SimilarCompareWindow.Open(bigger, catalog, search.Near[^1], null, null);
            windows.Add(near150);
            Place(near150, 1138, 663);
            await MadeUp.Until(() => near150.ReadyForChecks, 8000);
            await Settle(near150, 300);
            End("the compare window opening at 150%");
            await Snap(near150, "similar-compare-near-1138x663-150");
            var pair = near150.SlotsForChecks.OfType<SimilarFile>().ToArray();
            await near150.KeepBothForChecks();
            near150.Close();
            await SimilarCompareWindow.ChainForChecks;
            Check(pair.Length == 2 && await Task.Run(() => pair.All(f => File.Exists(f.Path))), "keeping both leaves both originals in place");
            AppState.UseForChecks(basic);

            foreach (var (name, lag) in steps) Say($"      {name}: {lag}");
            await Task.Delay(500);
            string errors = Path.Combine(root, "errors.txt");
            if (File.Exists(errors)) foreach (string line in File.ReadAllLines(errors).Where(l => l.Contains("stalled", StringComparison.OrdinalIgnoreCase) || l.Contains(" ms while", StringComparison.Ordinal))) Say("      " + line);
        } finally {
            foreach (var w in windows) { try { w.Close(); } catch (InvalidOperationException) { } }
            await MadeUp.Close(catalog, world.Library, world.Cache);
            MadeUp.Remove(root);
        }
    }

    public static async Task Run() {
        Say("== similar photos: 1,000 and 10,000 made-up pictures, the helper reading them, the screen never waiting ==");
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        // GANJIK_SIMILAR_FRESH=1: the pictures are copied to a new folder first, so the virus scanner has not seen them
        // (what a first search is like after its signatures were updated). GANJIK_READERS=n: files read at once.
        bool fresh = Environment.GetEnvironmentVariable("GANJIK_SIMILAR_FRESH") == "1";
        if (int.TryParse(Environment.GetEnvironmentVariable("GANJIK_READERS"), out int readers)) SimilarSearch.ReadersForChecks = readers;
        foreach (int count in new[] { 1000, 10000 }) {
            var clock = Stopwatch.StartNew();
            string photos = await Task.Run(() => Folder(count));
            string? copy = null;
            if (fresh) {
                copy = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "similar-fresh-" + Guid.NewGuid().ToString("N")[..8]);
                string from = photos;
                await Task.Run(() => {
                    foreach (string file in Directory.GetFiles(from, "*.jpg", SearchOption.AllDirectories)) {
                        string target = Path.Combine(copy, Path.GetRelativePath(from, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(file, target);
                    }
                });
                photos = copy;
                await Task.Delay(5000);
            }
            string where = photos;
            int atOnce = await Task.Run(() => SimilarSearch.ReadersFor(Directory.EnumerateFiles(where, "*.jpg", SearchOption.AllDirectories).Take(1).Select(f => new SimilarFile { Path = f, Folder = where, Name = Path.GetFileName(f) })));
            Say($"      {count:N0} made-up pictures ready in {clock.Elapsed.TotalSeconds:F1} s{(fresh ? " (a fresh copy)" : "")}, {atOnce} read at once");
            string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
            var world = await MadeUp.Open(data);
            var catalog = world.Catalog;
            FolderWindow? window = null;
            try {
                window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
                Place(window, 1280, 672);
                FolderWindows.Track(window);
                window.Show();
                await Settle(window);
                var search = catalog.Similar;
                search.Folders.Clear();
                search.AddFolder(photos);
                using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
                for (int round = 1; round <= 2; round++) {
                    double t0 = LagWatch.Now;
                    clock.Restart();
                    search.Start(quick: false);
                    bool ended = await MadeUp.Until(() => !search.Busy && !search.Grouping, 900_000);
                    double seconds = clock.Elapsed.TotalSeconds;
                    await Settle(window);
                    var lag = watch.Between(t0, LagWatch.Now);
                    var times = search.LastTimes;
                    int exact = search.Exact.Count, near = search.Near.Count, wantPairs = count / 20 - 1;
                    Check(ended && exact >= wantPairs && near >= wantPairs,
                        $"{count:N0} pictures, {(round == 1 ? "first search" : "again in the same run")}: {seconds:F1} s (listing {times.ListMs:F0} ms, exact copies {times.ExactMs:F0} ms, " +
                        $"pictures {times.ReadMs / 1000:F1} s, groups {times.GroupMs:F0} ms), {exact} exact groups and {near} nearly-the-same groups (at least {wantPairs} each wanted), " +
                        $"{search.Failed} unread; {lag}");
                    if (lag.Over16 > 0)
                        Say("      stalls over 16 ms: " + string.Join(", ", watch.Stalls(t0, LagWatch.Now, 16).Take(12).Select(s => $"{s.WaitMs:F0} ms at {s.StartMs - t0:F0}")));
                }
            } finally {
                window?.Close();
                await MadeUp.Close(catalog, world.Library, world.Cache);
                MadeUp.Remove(data);
                if (copy != null) MadeUp.Remove(copy);
            }
        }
    }
}
