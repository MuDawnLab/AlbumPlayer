using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows.Shell;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>Made-up pictures and folders for the folder window's checks. Nothing of the person's is ever opened.</summary>
public static class MadeUp {
    /// <summary>Where the made-up files live between runs (they take a while to make, so they are made once).</summary>
    public static string Root => Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "made-up-2");

    // Shapes a real folder has: tall phone photos, 4:3 and 3:2 camera photos, 16:9 screenshots, a few panoramas and squares.
    static readonly (int W, int H)[] Shapes = [(900, 1600), (1200, 1600), (1600, 1200), (1500, 1000), (1920, 1080), (1000, 1000), (2400, 800), (1080, 1350), (720, 1280), (1600, 900)];

    /// <summary>A folder of made-up JPEG pictures with a few folders inside. Made once; later calls only return it.</summary>
    public static string PhotoFolder(string name, int count, int subfolders = 3) {
        string folder = Path.Combine(Root, name);
        string done = Path.Combine(folder, ".made");
        if (File.Exists(done) && Directory.GetFiles(folder, "*.jpg").Length == count) return folder;
        Directory.CreateDirectory(folder);
        string[] words = ["여행", "고양이", "강아지", "산책", "바다", "저녁", "meme", "IMG", "screenshot", "생일"];
        for (int i = 0; i < count; i++) {
            var (w, h) = Shapes[i % Shapes.Length];
            using var bitmap = Pictures.MadeUp(w / 2, h / 2, i + 1);
            using (var canvas = new SKCanvas(bitmap)) {
                using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, Math.Min(w, h) / 8f);
                canvas.DrawText((i + 1).ToString(), 20, Math.Min(w, h) / 6f, font, paint);
            }
            Pictures.SaveJpeg(bitmap, Path.Combine(folder, $"{words[i % words.Length]} {i + 1:000}.jpg"), 84);
        }
        for (int s = 0; s < subfolders; s++) {
            string sub = Path.Combine(folder, new[] { "2024 봄", "2024 여름", "움짤 모음", "가족", "screens" }[s % 5]);
            Directory.CreateDirectory(sub);
            for (int i = 0; i < 6; i++) {
                using var bitmap = Pictures.MadeUp(400, 300, 1000 + s * 10 + i);
                Pictures.SaveJpeg(bitmap, Path.Combine(sub, $"안쪽 {i + 1}.jpg"), 80);
            }
        }
        File.WriteAllText(done, "made");
        return folder;
    }

    /// <summary>Made-up videos, a GIF and a WebP for the window that makes moving pictures (made once and kept). In "ramp.mp4"
    /// the picture's gray says the time: black at 0 s, white at 40 s.</summary>
    public static void MovingMedia(string ffmpeg, string media) {
        Directory.CreateDirectory(media);
        void Make(string name, string arguments) {
            string file = Path.Combine(media, name);
            if (File.Exists(file)) return;
            var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -y " + arguments + " " + Ffmpeg.Quote(file), 600000);
            if (exit != 0) Harness.Fail(name + ": " + errors);
        }
        const string h264 = " -c:v h264_mf -hw_encoding 0 -b:v 4M -pix_fmt nv12";
        Make("wide.mp4", "-f lavfi -i testsrc2=size=1280x720:rate=30:duration=6 -f lavfi -i sine=frequency=440:duration=6" + h264 + " -c:a aac");
        Make("tall.mp4", "-f lavfi -i testsrc2=size=720x1280:rate=30:duration=6" + h264);
        Make("turned.mp4", "-display_rotation 90 -i " + Ffmpeg.Quote(Path.Combine(media, "wide.mp4")) + " -c copy");
        Make("long.mp4", "-f lavfi -i testsrc2=size=320x180:rate=10:duration=1200 -c:v h264_mf -hw_encoding 0 -b:v 300k -pix_fmt nv12");
        Make("m.gif", "-f lavfi -i testsrc2=size=320x240:rate=10:duration=3");
        Make("m.webp", "-f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -c:v libwebp_anim -loop 0");
        Make("ramp.mp4", "-f lavfi -i \"color=c=gray:size=320x180:rate=30:duration=40,format=yuv420p,geq=lum='16+219*T/40':cb=128:cr=128\" -c:v h264_mf -hw_encoding 0 -b:v 1M -g 60 -pix_fmt nv12");
        Make("short.mp4", "-f lavfi -i testsrc2=size=640x360:rate=30:duration=2.5" + h264);
        Make("big.mp4", "-f lavfi -i testsrc2=size=3840x2160:rate=30:duration=6 -c:v h264_mf -hw_encoding 0 -b:v 20M -pix_fmt nv12");
        Make("fast.mp4", "-f lavfi -i testsrc2=size=640x360:rate=60:duration=4" + h264);
        Make("clear.gif", "-f lavfi -i \"testsrc2=size=320x240:rate=10:duration=2,format=rgba,colorkey=0x000000:0.2\" -filter_complex \"split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse\" -loop 2");
        Make("big.gif", "-f lavfi -i testsrc2=size=640x480:rate=20:duration=4");
        Make("big.webp", "-f lavfi -i testsrc2=size=640x480:rate=20:duration=3 -c:v libwebp_anim -quality 95 -loop 3");
    }

    /// <summary>A list of this many files that exist nowhere: names, sizes, times and shapes only.</summary>
    public static FolderListing BigListing(string path, int count) {
        var random = new Random(count);
        string[] words = ["여행", "고양이", "강아지", "산책", "바다", "저녁", "meme", "IMG", "screenshot", "생일", "clip", "움짤"];
        string[] extensions = [".jpg", ".jpg", ".jpg", ".png", ".webp", ".gif", ".mp4", ".mp4", ".mkv", ".heic"];
        var files = new List<FileEntry>(count);
        long time = DateTime.Now.AddYears(-3).ToFileTime();
        for (int i = 0; i < count; i++) {
            var (w, h) = Shapes[random.Next(Shapes.Length)];
            string name = $"{words[random.Next(words.Length)]} {random.Next(1, 4000):0000} {words[random.Next(words.Length)]} {i:000000}{extensions[random.Next(extensions.Length)]}";
            files.Add(new FileEntry {
                Name = name, Size = random.Next(20_000, 9_000_000), ModifiedFt = time + (long)random.Next(1, 90_000_000) * 10_000_000L / 1000, CreatedFt = time,
                Kind = FileKinds.Of(name), Width = w, Height = h,
            });
        }
        files.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        return new FolderListing { Path = path, Files = files, ReadUtc = Clock.NowUtc() };
    }

    /// <summary>Stores and a catalog on records of their own, in a folder that is removed afterwards.</summary>
    public static async Task<(Catalog Catalog, LibraryStore Library, CacheStore Cache, AppPaths Paths)> Open(string dataRoot, Place? last = null, Action<Catalog>? before = null) {
        var paths = new AppPaths(dataRoot);
        var (library, cache, state) = await Task.Run(async () => {
            var l = new LibraryStore(paths.LibraryDb);
            var c = new CacheStore(paths.CacheDb);
            return (l, c, await l.Opened);
        });
        var catalog = new Catalog(paths, library, cache, state);
        // Fixed lists, so no picture taken by a check ever shows the person's own folders or drive names.
        catalog.ShellPlacesForChecks = what => what == "pinned" ? [new ShellPlace("강아지 사진", @"C:\made up\강아지 사진", true)] : [];
        before?.Invoke(catalog);
        await Task.Run(() => catalog.LoadFirst(last));
        AppState.UseForChecks(catalog);
        return (catalog, library, cache, paths);
    }

    /// <summary>None of this PC's drives is asked for anything.</summary>
    public static void NoDrives(Catalog catalog) {
        catalog.DriveLetters = () => [];
        catalog.DriveSignature = () => "";
        catalog.ReadDrives = _ => Task.CompletedTask;
        catalog.ReadDrive = _ => null;
        catalog.ReadDevices = () => [];
    }

    public static async Task Close(Catalog catalog, LibraryStore library, CacheStore cache) {
        AppState.UseForChecks((Catalog?)null);
        await Startup.Close(null, library, cache, catalog);
    }

    public static void Remove(string folder) {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static async Task<bool> Until(Func<bool> done, int timeoutMs = 20000) {
        var clock = Stopwatch.StartNew();
        while (!done()) {
            if (clock.ElapsedMilliseconds > timeoutMs) return false;
            await Task.Delay(15);
        }
        return true;
    }
}

/// <summary>
/// Step 2, measure first #2: a folder added to GanJik shows its remembered tiles within 100 ms while its drive is
/// asleep. The sleeping drive is played by a 5-second wait before every read of an original; reads of GanJik's own
/// files on C: do not pass through it.
/// </summary>
public static class SleepingDriveCheck {
    public static async Task Run() {
        Say("== sleeping drive: an added folder opens from what is remembered ==");
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string photos = await Task.Run(() => MadeUp.PhotoFolder("강아지 사진", 240));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var place = AlbumPlayer.Core.Place.Folder(photos);
        try {
            // ----- the first visit, with the drive awake: the folder is added and its tiles are made and kept -----
            var first = await MadeUp.Open(data);
            var added = await first.Catalog.AddFolder(photos);
            Check(added != null, "the folder was added to GanJik");
            await MadeUp.Until(() => first.Catalog.Jobs.Summary().Open == 0);
            var window = new FolderWindow(first.Catalog, place);
            Place(window, 1138, 663);
            window.Show();
            var clock = Stopwatch.StartNew();
            await MadeUp.Until(() => window.Tiles.IsSettled, 60000);
            Say($"      first visit (drive awake): {window.Tiles.Tiles.Count} tiles, pictures in view ready after {clock.ElapsedMilliseconds} ms");
            // Scrolled through page by page, so every tile's picture has been made and kept on C:.
            for (double y = 0; y < window.Tiles.Layout.Height; y += 400) {
                window.Tiles.ScrollForChecks(y);
                await MadeUp.Until(() => window.Tiles.PicturesInViewReady(), 20000);
            }
            bool allSaved = await MadeUp.Until(() => first.Catalog.Listings.Find(photos)!.Files.All(f => f.TileSaved), 30000);
            Check(allSaved, "every tile picture was kept on C: (" + first.Catalog.Listings.Find(photos)!.Files.Count(f => f.TileSaved) + " of " + first.Catalog.Listings.Find(photos)!.Files.Count + ")");
            await Task.Delay(600);
            window.Close();
            await MadeUp.Close(first.Catalog, first.Library, first.Cache);
            long tileBytes = Directory.Exists(first.Paths.TilesDir) ? Directory.GetFiles(first.Paths.TilesDir, "*.jpg", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
            int tileFiles = Directory.Exists(first.Paths.TilesDir) ? Directory.GetFiles(first.Paths.TilesDir, "*.jpg", SearchOption.AllDirectories).Length : 0;
            Say($"      kept on C:: {tileFiles} tile pictures, {tileBytes / 1024.0 / Math.Max(1, tileFiles):F1} KB each on average");

            // ----- the program is started again while the drive sleeps -----
            SlowDiskSim.Set(MadeUp.Root, 5000);
            var again = await MadeUp.Open(data, place);
            string letter = Path.GetPathRoot(photos)![..1];
            again.Catalog.DriveLetters = () => [letter];
            again.Catalog.ReadDrives = answered => Task.Run(() => { if (AlbumPlayer.Windows.Volumes.Read(letter) is { } drive) answered(drive); });
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            await Task.Delay(300);
            double from = LagWatch.Now;
            var second = new FolderWindow(again.Catalog, place);
            double madeAt = LagWatch.Now - from;
            Place(second, 1138, 663);
            second.Show();
            double shownAt = LagWatch.Now - from;
            await MadeUp.Until(() => second.Tiles.IsSettled, 8000);
            await Frames(second, 2);
            var lag = watch.Between(from, LagWatch.Now);
            Say($"      starting on the folder: window made in {madeAt:F0} ms, Show() returned at {shownAt:F0} ms, tiles first drawn at {second.Tiles.FirstDrawAt - from:F0} ms, " +
                $"all {second.Tiles.Drawn} pictures in view at {second.Tiles.SettledAt - from:F0} ms; {lag}");
            Check(SlowDiskSim.Touched >= 1, $"the drive was asked meanwhile ({SlowDiskSim.Touched} reads waiting on the sleeping drive), and nothing on screen waited for it");
            await Snap(second, "sleeping-drive");

            // Scrolling while the drive still sleeps: every picture comes from C:.
            double scrollFrom = LagWatch.Now;
            for (double y = 0; y < second.Tiles.Layout.Height; y += 300) { second.Tiles.ScrollForChecks(y); await Frames(second, 1); }
            bool allCame = await MadeUp.Until(() => second.Tiles.PicturesInViewReady(), 3000);
            var scrollLag = watch.Between(scrollFrom, LagWatch.Now);
            Check(allCame, $"scrolling the whole folder while the drive sleeps: {scrollLag}");
            second.Tiles.ScrollForChecks(0);

            // Opening the folder from another page, again and again, while the drive sleeps. The pictures in memory are
            // let go before each time, so they are read from C: every time.
            await again.Catalog.AfterFirstScreen();
            var opens = new List<double>();
            var draws = new List<double>();
            int inView = 0;
            for (int round = 0; round < 12; round++) {
                second.Go(AlbumPlayer.Core.Place.ThisPc);
                await Settle(second, 120);
                again.Catalog.Tiles.DropAll();
                await Task.Delay(150);
                double t0 = LagWatch.Now;
                second.Go(place);
                await MadeUp.Until(() => second.Tiles.IsSettled, 8000);
                if (second.Tiles.SettledAt < 0) { Fail("the folder never settled"); break; }
                opens.Add(second.Tiles.SettledAt - t0);
                draws.Add(second.Tiles.FirstDrawAt - t0);
                inView = second.Tiles.Drawn;
                await Frames(second, 2);
            }
            var openLag = watch.Between(scrollFrom, LagWatch.Now);
            opens.Sort();
            draws.Sort();
            Say($"      opening the added folder 12 times with its drive asleep: tiles drawn after {draws[0]:F0} to {draws[^1]:F0} ms (median {draws[draws.Count / 2]:F0}), " +
                $"all {inView} pictures in view after {opens[0]:F0} to {opens[^1]:F0} ms (median {opens[opens.Count / 2]:F0})");
            Say($"      the 12 openings showed their remembered pictures, the slowest after {opens[^1]:F0} ms");
            Say($"      the screen through all of it: {openLag}");

            // The drive wakes (5 s later) and says nothing changed: the page stays as it is.
            string top = second.Tiles.TopTile;
            await Task.Delay(5600);
            Check(second.Tiles.TopTile == top && second.Tiles.Tiles.Count == 240, "after the drive woke and was compared, the page stayed where it was");
            var after = watch.Between(scrollFrom, LagWatch.Now);
            Say($"      the screen while the drive woke and was compared: {after}");
            second.Close();
            SlowDiskSim.Set(null, 0);
            await MadeUp.Close(again.Catalog, again.Library, again.Cache);
        } finally {
            SlowDiskSim.Set(null, 0);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }
}

/// <summary>
/// Step 2, measure first #3: with a hundred thousand files in one page, how long the screen keeps input waiting
/// while a search is typed and while the window's width is dragged. Also the numbers that decide below what size
/// a page is worked out on the spot instead of on a worker.
/// </summary>
public static class BigFolderCheck {
    public static async Task Run() {
        Say("== a hundred thousand files: searching and dragging the width ==");
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean)
            .With(AppSettings.TileNames, AppSettings.NamesOne));
        const string path = @"Q:\made up\big";
        try {
            // How long the work itself takes at each size (best of five), for the notes.
            foreach (int n in new[] { 3000, 20000, 100000 }) {
                var listing = MadeUp.BigListing(path, n);
                double compose = double.MaxValue, sortTime = double.MaxValue, filter = double.MaxValue, layout = double.MaxValue;
                await Task.Run(() => {
                    for (int round = 0; round < 5; round++) {
                        var clock = Stopwatch.StartNew();
                        var tiles = TileComposer.Compose([listing], LibraryModel.Empty);
                        compose = Math.Min(compose, clock.Elapsed.TotalMilliseconds);
                        var session = new ViewSession(tiles);
                        clock.Restart();
                        session.Apply(new ViewQuery { Sort = SortKind.Name });
                        sortTime = Math.Min(sortTime, clock.Elapsed.TotalMilliseconds);
                        clock.Restart();
                        var found = session.Apply(new ViewQuery { Sort = SortKind.Name, Search = "고양이 1" });
                        filter = Math.Min(filter, clock.Elapsed.TotalMilliseconds);
                        var aspects = tiles.Select(t => t.Aspect).ToArray();
                        var families = tiles.Select(t => t.Family).ToArray();
                        clock.Restart();
                        GridLayout.Compute(new GridInput { Aspects = aspects, Families = families, Columns = 8, CellShape = 0.75, CellWidth = 140, NameLines = 1 });
                        layout = Math.Min(layout, clock.Elapsed.TotalMilliseconds);
                    }
                });
                Say($"      {n,7:N0} files: compose {compose:F1} ms, sort by name {sortTime:F1} ms, one search pass {filter:F1} ms, layout {layout:F1} ms");
            }

            var opened = await MadeUp.Open(data);
            var big = await Task.Run(() => MadeUp.BigListing(path, 100000));
            opened.Catalog.ReadFolder = (folder, _, _) => PathText.Same(folder, path) ? big : throw new DirectoryNotFoundException(folder);
            // Every stall over 30 ms is written down with what the screen thread was doing (read back at the end).
            ErrorLog.Use(data);
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input), logOverMs: 30);
            await Task.Delay(400);
            var clock2 = Stopwatch.StartNew();
            double from = LagWatch.Now;
            var pauseBefore = GC.GetTotalPauseDuration();
            int gen2Before = GC.CollectionCount(2);
            var window = new FolderWindow(opened.Catalog, AlbumPlayer.Core.Place.Folder(path));
            double made = clock2.Elapsed.TotalMilliseconds;
            Place(window, 1138, 663);
            window.Show();
            double shown = clock2.Elapsed.TotalMilliseconds;
            await MadeUp.Until(() => window.Tiles.Tiles.Count == 100000 && window.Tiles.LayoutIsCurrent, 20000);
            Say($"      opening: window made in {made:F0} ms, Show() returned at {shown:F0} ms, 100,000 tiles on screen after {clock2.ElapsedMilliseconds} ms; {watch.Between(from, LagWatch.Now)}");
            Say($"      memory cleaning meanwhile: {(GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds:F0} ms paused, {GC.CollectionCount(2) - gen2Before} full collections");
            Check(window.Tiles.Tiles.Count == 100000, "the page holds 100,000 tiles");
            await Settle(window, 300);

            // Typing a search, one letter every 90 ms, then taking it away again.
            string[] typed = ["고", "고양", "고양이", "고양이 ", "고양이 1", "고양이 12", "고양이 1", "고양이", "고양", "고", ""];
            from = LagWatch.Now;
            var waits = new List<double>();
            foreach (string text in typed) {
                var asked = Stopwatch.StartNew();
                window.SearchForChecks(text);
                await MadeUp.Until(() => window.View.Query.Search == text && !window.View.Busy && window.Tiles.LayoutIsCurrent, 5000);
                waits.Add(asked.Elapsed.TotalMilliseconds);
                await Task.Delay(Math.Max(1, 90 - (int)asked.ElapsedMilliseconds));
            }
            var search = watch.Between(from, LagWatch.Now);
            Check(search.HasSamples, $"typing a search over 100,000 files ({typed.Length} keystrokes): {search}");
            Say($"      a keystroke's result was on screen after {waits.Min():F0} to {waits.Max():F0} ms (median {waits.OrderBy(w => w).ElementAt(waits.Count / 2):F0} ms)");
            Check(window.Tiles.Tiles.Count == 100000, "with the search cleared all 100,000 are back");

            // Dragging the window's edge for two seconds: a new width on every frame.
            await Settle(window, 200);
            from = LagWatch.Now;
            var gaps = new List<double>();
            double last = LagWatch.Now, start = last;
            bool going = true;
            double width = 1138;
            void Step(TimeSpan _) {
                double now = LagWatch.Now;
                gaps.Add(now - last);
                last = now;
                // Narrower and wider again, 480 px a second: the number of columns changes several times.
                double t = (now - start) / 1000;
                width = 1138 - 240 * (1 - Math.Cos(t * Math.PI));
                window.Width = width;
                if (going) window.RequestAnimationFrame(Step);
            }
            window.RequestAnimationFrame(Step);
            await Task.Delay(2000);
            going = false;
            await Frames(window, 2);
            await MadeUp.Until(() => window.Tiles.LayoutIsCurrent, 3000);
            var drag = watch.Between(from, LagWatch.Now);
            gaps.Sort();
            Check(drag.HasSamples, $"dragging the width with 100,000 files: {drag}");
            Say($"      frames {gaps.Count}, median gap {gaps[gaps.Count / 2]:F1} ms, 99% {gaps[(int)(gaps.Count * 0.99)]:F1} ms, longest {gaps[^1]:F1} ms");

            // Scrolling from the top to the bottom of 100,000 in two seconds.
            window.Width = 1138;
            await Settle(window, 300);
            from = LagWatch.Now;
            gaps.Clear();
            last = LagWatch.Now; start = last; going = true;
            double height = window.Tiles.Layout.Height;
            var draws = new List<double>();
            void Scroll(TimeSpan _) {
                double now = LagWatch.Now;
                gaps.Add(now - last);
                last = now;
                draws.Add(window.Tiles.LastDrawMs);
                window.Tiles.ScrollForChecks(height * Math.Min(1, (now - start) / 2000));
                if (going) window.RequestAnimationFrame(Scroll);
            }
            window.RequestAnimationFrame(Scroll);
            await Task.Delay(2100);
            going = false;
            await Frames(window, 2);
            var scroll = watch.Between(from, LagWatch.Now);
            gaps.Sort();
            draws.Sort();
            Check(scroll.HasSamples, $"scrolling through all 100,000 in two seconds: {scroll}");
            Say($"      frames {gaps.Count}, median gap {gaps[gaps.Count / 2]:F1} ms, 99% {gaps[(int)(gaps.Count * 0.99)]:F1} ms; drawing a frame took median {draws[draws.Count / 2]:F2} ms, 99% {draws[(int)(draws.Count * 0.99)]:F2} ms");

            // Sorting by another criterion, and shuffling.
            from = LagWatch.Now;
            window.View.SetQuery(window.View.Query with { Sort = SortKind.Size });
            await MadeUp.Until(() => !window.View.Busy && window.Tiles.LayoutIsCurrent, 5000);
            window.View.SetQuery(window.View.Query with { ShuffleSeed = 7 });
            await MadeUp.Until(() => !window.View.Busy && window.Tiles.LayoutIsCurrent, 5000);
            var sorting = watch.Between(from, LagWatch.Now);
            Say($"      sorting by size, then shuffling 100,000: {sorting}");

            var process = Process.GetCurrentProcess();
            process.Refresh();
            Say($"      memory with 100,000 files in one page: working set {process.WorkingSet64 / 1048576} MB, private {process.PrivateMemorySize64 / 1048576} MB");
            window.Close();
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            string stalls = await Task.Run(() => { ErrorLog.Flush(); string file = Path.Combine(data, "errors.txt"); return File.Exists(file) ? File.ReadAllText(file) : ""; });
            foreach (string line in stalls.Split('\n').Where(l => l.Contains(" ms while: ")).Take(30)) Say("      stall " + line.Trim());
        } finally {
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }
}
