using System.Diagnostics;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first: a thousand covers of 2,400 scrolled at 3000 px a second, and the tile
/// player: a 2,400 clip moving in a big tile, and what saving a cover costs in memory.
/// The pictures are cut from local sample test media (read-only; nothing is written to the source folder).
/// </summary>
public static class CoverChecks {

    static readonly (int W, int H)[] Shapes = [(2400, 1350), (2400, 1350), (1350, 2400), (1800, 2400), (2400, 1800), (2400, 2400), (2400, 1350), (2400, 800)];

    // Covers of 2,400 on the long side, cut from the test photos in the shapes covers have. Made once and kept in
    // App\out (they take a minute to make).
    static List<string> CoverPictures() {
        string folder = Path.Combine(TestMedia.Folder, "covers-2400");
        Directory.CreateDirectory(folder);
        var have = Directory.GetFiles(folder, "*.jpg").OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (have.Count >= 40) return have;
        var sources = new List<string>();
        if (TestMedia.RealFolder() is { } real) {
            foreach (string file in Directory.EnumerateFiles(real, "*.*", SearchOption.AllDirectories)) {
                string e = Path.GetExtension(file).ToLowerInvariant();
                if (e is ".jpg" or ".jpeg" or ".png" || e == ".webp" && new FileInfo(file).Length < 3_000_000) sources.Add(file);
            }
        }
        sources.Sort(StringComparer.OrdinalIgnoreCase);
        int made = 0;
        for (int round = 0; made < 48; round++) {
            for (int i = 0; i < Math.Max(1, sources.Count) && made < 48; i++) {
                using var source = sources.Count > 0 ? CoverRender.ReadPicture(sources[i], TestMedia.Ffmpeg(), 0) : Pictures.MadeUp(3000, 2000, made + 3);
                if (source == null) continue;
                var (w, h) = Shapes[(made + round) % Shapes.Length];
                // The biggest part of that shape in the middle of the photo, made exactly 2,400 on its long side.
                double shape = (double)w / h, own = (double)source.Width / source.Height;
                double cw = own > shape ? shape / own : 1, ch = own > shape ? 1 : own / shape;
                var plan = CoverPlan.From(source.Width, source.Height, new CropFraction((1 - cw) / 2, (1 - ch) / 2, cw, ch), 0);
                using var cover = CoverRender.Render(source, plan, AdjustValues.None, w, h);
                Pictures.SaveJpeg(cover, Path.Combine(folder, $"cover-{made:00}.jpg"), CoverRender.JpegQuality);
                made++;
            }
            if (sources.Count == 0 && made >= 48) break;
        }
        return Directory.GetFiles(folder, "*.jpg").OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    static readonly MountedVolume Drive = new() { Letter = "Q", Serial = 0x47414E4A, TotalBytes = 1L << 40, FileSystem = "NTFS", Label = "made up", Kind = DriveKind.Fixed };

    static void MadeUpDrive(Catalog catalog) {
        catalog.DriveLetters = () => ["Q"];
        catalog.ReadDrives = answered => { answered(Drive); return Task.CompletedTask; };
        catalog.DriveSignature = () => "Q made up";
        catalog.ReadDrive = _ => Drive;
        catalog.ReadFolder = (path, _, _) => new FolderListing { Path = path, ReadUtc = Clock.NowUtc() };
    }

    // Writes records for this many covers (one original each, on a drive that does not exist) and puts their pictures in place.
    static async Task FillCovers(LibraryStore library, AppPaths paths, int count, IReadOnlyList<string> pictures) {
        var volume = await library.EnsureVolume(Drive, [Drive]);
        var sizes = await Task.Run(() => pictures.Select(p => { using var codec = SKCodec.Create(p); return (codec.Info.Width, codec.Info.Height); }).ToList());
        long now = Clock.NowUtc();
        await library.Worker.Write(conn => {
            for (int i = 0; i < count; i++) {
                long item = conn.Insert("INSERT INTO item(volume_id, path, size, modified_ft, kind, width, height, duration_ms, added_utc) VALUES($v, $p, $s, $m, 2, 3840, 2160, 600000, $t)",
                    ("$v", volume!.Id), ("$p", $@"\made up\video {i + 1:0000}.mp4"), ("$s", 1000000L + i), ("$m", 130000000000000000L + i), ("$t", now));
                var (w, h) = sizes[i % sizes.Count];
                conn.Insert("INSERT INTO cover(item_id, scene_ms, width, height, created_utc, updated_utc) VALUES($i, $s, $w, $h, $t, $t)",
                    ("$i", item), ("$s", (i % 600) * 1000.0), ("$w", w), ("$h", h), ("$t", now + i));
            }
        }, durable: true);
        var covers = await library.LoadCovers();
        await Task.Run(() => {
            int n = 0;
            foreach (var cover in covers) {
                string file = paths.CoverFile(cover.Id, cover.Revision);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(pictures[n++ % pictures.Count], file, true);
            }
        });
    }

    static long PrivateMb() { using var me = Process.GetCurrentProcess(); me.Refresh(); return me.PrivateMemorySize64 / (1024 * 1024); }

    // ---------------------------------------------------------------- (9.5)

    public static async Task Thousand() {
        Say("== a thousand covers of 2,400, scrolled at 3000 px a second (design 9.5) ==");
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        try {
            var pictures = await Task.Run(CoverPictures);
            long bytes = pictures.Sum(p => new FileInfo(p).Length);
            Say($"      {pictures.Count} different covers cut from the test photos, {bytes / 1024.0 / pictures.Count:F0} KB each on average (JPEG quality {CoverRender.JpegQuality})");
            var first = await MadeUp.Open(data, before: MadeUp.NoDrives);
            await FillCovers(first.Library, first.Paths, 1000, pictures);
            await MadeUp.Close(first.Catalog, first.Library, first.Cache);

            // How long one cover takes to read at the sizes a tile asks for (one worker).
            foreach (int side in new[] { 300, 600, 1200 }) {
                var clock = Stopwatch.StartNew();
                await Task.Run(() => { foreach (string p in pictures) TileSupply<object>.ReadSaved(p, side)?.Dispose(); });
                Say($"      reading one 2,400 cover for a tile {side} px long: {clock.Elapsed.TotalMilliseconds / pictures.Count:F1} ms on one worker");
            }

            // Every size a tile can ask for: does each cover read at each of them?
            int unread = await Task.Run(() => {
                int bad = 0;
                foreach (string p in pictures)
                    for (int side = 60; side <= 2400; side += 37) {
                        using var read = TileSupply<object>.ReadSaved(p, side);
                        if (read == null) { if (bad++ < 6) Say($"      (could not read {Path.GetFileName(p)} at {side})"); }
                        else if (Math.Max(read.Width, read.Height) > side + 1 || Math.Max(read.Width, read.Height) < side - 1) { if (bad++ < 6) Say($"      ({Path.GetFileName(p)} at {side} came {read.Width}x{read.Height})"); }
                    }
                return bad;
            });
            Check(unread == 0, $"every cover reads at every size from 60 to 2,400 ({unread} did not)");

            var again = await MadeUp.Open(data, AlbumPlayer.Core.Place.Covered, c => { MadeUp.NoDrives(c); MadeUpDrive(c); });
            await again.Catalog.AfterFirstScreen();
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            var window = new FolderWindow(again.Catalog, AlbumPlayer.Core.Place.Covered);
            Place(window, 1138, 663);
            window.Show();
            await MadeUp.Until(() => window.Tiles.IsSettled, 20000);
            Check(window.Tiles.Tiles.Count == 1000, $"the Covers page shows {window.Tiles.Tiles.Count} covers");
            foreach (int tile in new[] { 120, 220, 480 }) {
                window.Tiles.TileSize = tile;
                await Settle(window, 300);
                window.Tiles.ScrollForChecks(0);
                again.Catalog.Tiles.DropAll();
                await MadeUp.Until(() => window.Tiles.PicturesInViewReady(), 8000);
                await Task.Delay(300);
                var draws = new List<double>();
                var gaps = new List<double>();
                int ready = 0, frames = 0;
                double last = LagWatch.Now, start = last, y = 0;
                bool going = true;
                void Step(TimeSpan _) {
                    double now = LagWatch.Now;
                    gaps.Add(now - last);
                    draws.Add(window.Tiles.LastDrawMs);
                    frames++;
                    if (window.Tiles.PicturesInViewReady()) ready++;
                    double most = Math.Max(0, window.Tiles.Layout.Height - window.Tiles.Bounds.Height);
                    y += 3000 * (now - last) / 1000;
                    if (y >= most) y = 0;
                    window.Tiles.ScrollForChecks(y);
                    last = now;
                    if (going) window.RequestAnimationFrame(Step);
                }
                window.RequestAnimationFrame(Step);
                await Task.Delay(4000);
                going = false;
                double stopped = LagWatch.Now;
                await MadeUp.Until(() => window.Tiles.PicturesInViewReady(), 8000);
                double caughtUp = LagWatch.Now - stopped;
                var lag = watch.Between(start, stopped);
                draws.Sort();
                gaps.Sort();
                int over10 = draws.Count(d => d > 10), over5 = draws.Count(d => d > 5);
                Say($"      cover size {tile}: {window.Tiles.Columns} in a row, {frames} frames in 4 s; drawing median {draws[draws.Count / 2]:F2} ms, 99% {draws[(int)(draws.Count * 0.99)]:F2} ms, longest {draws[^1]:F2} ms, " +
                    $"over 5 ms {over5}, over 10 ms {over10}; frame gap median {gaps[gaps.Count / 2]:F1} ms, 99% {gaps[(int)(gaps.Count * 0.99)]:F1} ms; " +
                    $"every picture in view was there in {ready * 100 / Math.Max(1, frames)}% of the frames, and {caughtUp:F0} ms after stopping; {lag}");
            }
            Say($"      memory after it all: {PrivateMb()} MB of the program's own, {again.Catalog.Tiles.HeldBytes / (1024 * 1024)} MB of it tile pictures ({again.Catalog.Tiles.HeldCount})");
            window.Tiles.TileSize = 220;
            await Settle(window);
            foreach (bool lead in new[] { false, true }) {
                AppState.Change(AppSettings.LeadScroll, lead ? "1" : "0");
                window.Tiles.ScrollForChecks(0);
                again.Catalog.Tiles.DropAll();
                await MadeUp.Until(() => window.Tiles.PicturesInViewReady());
                var reads = new System.Collections.Concurrent.ConcurrentBag<(string Key, long Bytes)>();
                void Read(TileWant want) { if (!want.InView) reads.Add((want.Key, new FileInfo(want.SavedFile!).Length)); }
                again.Catalog.Tiles.SavedRead += Read;
                var seen = new HashSet<string>();
                var clock = Stopwatch.StartNew();
                double highest = 0;
                int maxMissing = 0, frames = 0, blank = 0;
                while (clock.Elapsed.TotalSeconds < 4) {
                    double t = clock.Elapsed.TotalSeconds;
                    double y = 3000 * Math.Min(t, 4 - t);
                    window.Tiles.ScrollForChecks(y);
                    await Frames(window, 1);
                    var layout = window.Tiles.Layout;
                    var missing = window.Tiles.MissingInViewForChecks();
                    maxMissing = Math.Max(maxMissing, missing.Missing);
                    if (missing.Missing > 0) blank++;
                    frames++;
                    for (int row = layout.RowAt(y); row <= layout.RowAt(y + window.Tiles.Bounds.Height) && row < layout.Rows; row++)
                        for (int i = layout.RowStart(row); i < layout.RowEnd(row); i++)
                            seen.Add(Catalog.MemoryKeyOf(window.Tiles.Tiles[layout.Placements[i].Tile]));
                    highest = Math.Max(highest, again.Catalog.Tiles.HeldBytes / 1048576d);
                }
                window.Tiles.ScrollForChecks(0);
                clock.Restart();
                Check(await MadeUp.Until(() => window.Tiles.PicturesInViewReady()), "reversal returns to the first row");
                double elapsed = clock.Elapsed.TotalMilliseconds;
                again.Catalog.Tiles.SavedRead -= Read;
                var unused = reads.Where(r => !seen.Contains(r.Key)).ToArray();
                Say($"reverse lead={lead} missing {blank}/{frames} max {maxMissing}, settle {elapsed:F0} ms, prefetch {reads.Count}, not seen {unused.Length} ({unused.Sum(r => r.Bytes)} compressed file bytes), peak held {highest:F1} MiB");
            }
            long held = again.Catalog.Tiles.HeldBytes;
            again.Catalog.Tiles.DropAll();
            Say($"tile drop {held} to {again.Catalog.Tiles.HeldBytes} bytes, private {PrivateMb()} MiB");
            await Snap(window, "covers-1000");
            window.Close();
            await MadeUp.Close(again.Catalog, again.Library, again.Cache);
        } finally {
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }

    // ---------------------------------------------------------------- the first scene of a player just opened

    static double Apart(RawFrame a, RawFrame b) {
        if (a.Width != b.Width || a.Height != b.Height) return 255;
        long sum = 0, count = 0;
        for (int y = 0; y < a.Height; y += 8)
            for (int x = 0; x < a.Width; x += 8)
                for (int c = 0; c < 3; c++) { sum += Math.Abs(a.Data[y * a.Stride + x * 4 + c] - b.Data[y * b.Stride + x * 4 + c]); count++; }
        return count == 0 ? 255 : sum / (double)count;
    }

    /// <summary>
    /// A player that was only just opened is asked for the scene at a moment, and then for the same scene again
    /// (by then the file is open and there is nothing to mistake). Both must be the same picture, every time.
    /// Found at step 4: now and then the first answer was the file's first scene.
    /// </summary>
    public static async Task FirstScene() {
        Say("== the first scene asked of a player just opened is the scene asked for ==");
        string? ffprobe = TestMedia.Ffprobe();
        if (ffprobe == null || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no FFmpeg tools or no libmpv"); return; }
        var files = new List<(string Path, double AtMs)>();
        foreach (var (name, at) in new[] { ("4K60p 테스트.mp4", 8000.0), (@"download\Puppy in the Garden.mp4", 5000.0), ("GIF Sample.gif", 1500.0), ("Landscape Video.mkv", 20000.0), ("GIF Creator Test.webp", 3000.0) })
            if (TestMedia.RealFile(name) is { } path) files.Add((path, at));
        if (await Task.Run(() => TestMedia.Video("v5-4k30.mp4", 3840, 2160, 30, 10)) is { } madeUp) files.Add((madeUp, 4000));
        try {
            foreach (bool oldWay in new[] { true, false }) {
                SceneSource.SeekAtOnceForChecks = oldWay;
                Say(oldWay ? "   -- the way it was: the move is asked for the moment the file is open --" : "   -- as it is now: the move is asked for once the file has said it started --");
                foreach (var (path, at) in files) {
                    const int rounds = 10;
                    int wrong = 0, none = 0;
                    double worst = 0;
                    var times = new List<double>();
                    for (int i = 0; i < rounds; i++) {
                        var peek = await Task.Run(() => ScenePeek.Open(path, ffprobe));
                        if (peek == null) { none++; continue; }
                        var clock = Stopwatch.StartNew();
                        var first = await Scene(peek, at);
                        times.Add(clock.Elapsed.TotalMilliseconds);
                        var again = await Scene(peek, at);
                        peek.Dispose();
                        if (first == null || again == null) { none++; continue; }
                        double apart = Apart(first, again);
                        worst = Math.Max(worst, apart);
                        if (apart > 1.5) wrong++;
                        // (Not always at the same pace: the mistake depends on which of two things comes first.)
                        await Task.Delay(i % 3 * 35);
                    }
                    times.Sort();
                    string line = $"{Path.GetFileName(path)} at {at / 1000:F1} s: {wrong} of {rounds} first answers were another scene (furthest {worst:F1} of 255), {none} did not come; read in {(times.Count > 0 ? times[times.Count / 2] : 0):F0} ms (median)";
                    if (oldWay) Say("      " + line); else Check(wrong == 0 && none == 0, line);
                }
            }
        } finally {
            SceneSource.SeekAtOnceForChecks = false;
            await MpvSessions.ShutdownAll(4000);
        }
    }

    // ---------------------------------------------------------------- (9.6)

    internal static Task<RawFrame?> Scene(ScenePeek peek, double ms) {
        var done = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        peek.Exact(ms, frame => done.TrySetResult(frame));
        return done.Task;
    }

    sealed class PeakMemory : IDisposable {
        readonly CancellationTokenSource stop = new();
        readonly long before = PrivateMb();
        long most;
        public PeakMemory() {
            most = before;
            Task.Run(async () => { while (!stop.IsCancellationRequested) { most = Math.Max(most, PrivateMb()); await Task.Delay(15); } });
        }
        public long Before => before;
        public long Most => most;
        public void Dispose() => stop.Cancel();
    }

    public static async Task TilePlay() {
        Say("== the tile player: a 2,400 clip moving in a big tile, and saving a cover (design 9.6) ==");
        string? ffmpeg = TestMedia.Ffmpeg(), ffprobe = TestMedia.Ffprobe();
        if (ffmpeg == null || ffprobe == null) { Fail("no FFmpeg in .ffmpeg\\bin"); return; }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var videos = new List<(string Path, double AtMs, string What)>();
        foreach (var (name, at) in new[] { ("4K60p 테스트.mp4", 8000.0), ("Landscape Video.mkv", 20000.0), (@"download\Puppy in the Garden.mp4", 1000.0), ("GIF Sample.gif", 300.0), ("GIF Creator Test.webp", 500.0) }) {
            if (TestMedia.RealFile(name) is { } path) videos.Add((path, at, Path.GetFileName(name)));
        }
        if (await Task.Run(() => TestMedia.Video("v5-4k30.mp4", 3840, 2160, 30, 10)) is { } madeUp) videos.Add((madeUp, 2000, "made-up 4K 30"));
        try {
            ErrorLog.Use(data);
            var opened = await MadeUp.Open(data, AlbumPlayer.Core.Place.Covered);
            var catalog = opened.Catalog;
            await Task.Run(() => catalog.UseToolsForChecks(ffmpeg, ffprobe));
            var encoder = await Task.Run(() => catalog.ClipsForChecks!.Encoders.Choose());
            Say($"      the encoder that works here: {H264.NameOf(encoder)}");
            Check(encoder != H264Encoder.None, "an H.264 encoder writes a file that can be read back");

            // ----- saving covers: the still picture, the memory it takes, and the few seconds made behind -----
            var covers = new List<(CoverRecord Cover, string What)>();
            foreach (var (path, at, what) in videos) {
                var peek = await Task.Run(() => ScenePeek.Open(path, ffprobe));
                if (peek == null) { Fail("could not open " + what); continue; }
                var clock = Stopwatch.StartNew();
                var frame = await Scene(peek, at);
                double sceneMs = clock.Elapsed.TotalMilliseconds;
                peek.Dispose();
                if (frame == null) { Fail("no scene from " + what); continue; }
                using var peak = new PeakMemory();
                clock.Restart();
                var outcome = await catalog.SaveCover(new CoverDraft { Path = path, SceneMs = at, Frame = frame, DurationMs = peek.DurationMs });
                double saveMs = clock.Elapsed.TotalMilliseconds;
                if (!Check(outcome.Made, $"{what}: a cover was made from its scene at {at / 1000:F1} s ({outcome.Problem})")) continue;
                await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0, 120000);
                var now = catalog.Model.Cover(outcome.Cover!.Id)!;
                var clip = catalog.LastClipForChecks;
                long stillBytes = new FileInfo(opened.Paths.CoverFile(now.Id, now.Revision)).Length;
                long clipBytes = File.Exists(opened.Paths.ClipFile(now.Id, now.Revision)) ? new FileInfo(opened.Paths.ClipFile(now.Id, now.Revision)).Length : 0;
                Say($"      {what}: source {frame.Width}x{frame.Height} (scene read in {sceneMs:F0} ms) -> cover {now.Width}x{now.Height}, {stillBytes / 1024} KB, saved in {saveMs:F0} ms, " +
                    $"memory {peak.Before} -> {peak.Most} MB at most; the few seconds: {(now.HasClip ? $"{now.ClipMs} ms long, {clipBytes / 1024.0 / 1024:F2} MB, made in {clip?.Ms:F0} ms" : "NOT made: " + clip?.Result.Problem)}");
                Check(now.HasClip, $"{what}: the few seconds that move in the tile were made");
                covers.Add((now, what));
                frame = null;
            }
            // A big photo too (no clip): what reading it for a 2,400 cover costs.
            if (TestMedia.RealFile("High-Resolution Photo.jpg") is { } photo) {
                using var peak = new PeakMemory();
                var clock = Stopwatch.StartNew();
                var outcome = await catalog.SaveCover(new CoverDraft { Path = photo });
                Check(outcome.Made, "a cover was made from the big photo");
                if (outcome.Cover is { } c) {
                    var item = catalog.Model.Item(c.ItemId)!;
                    Say($"      big photo {item.Width}x{item.Height}: cover {c.Width}x{c.Height} saved in {clock.Elapsed.TotalMilliseconds:F0} ms, memory {peak.Before} -> {peak.Most} MB at most");
                }
            }
            await Task.Run(() => { GC.Collect(2, GCCollectionMode.Aggressive, true, true); });
            await Task.Delay(500);

            // ----- the tiles moving -----
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Covered);
            Place(window, 1138, 663);
            window.Show();
            await MadeUp.Until(() => window.Tiles.IsSettled && window.Tiles.Tiles.Count >= covers.Count, 20000);
            await Settle(window, 300);
            using var me = Process.GetCurrentProcess();
            foreach (string hwdec in new[] { "auto-copy-safe", "no" }) {
                TilePlayer.ExtraOptionsForChecks = [new("hwdec", hwdec)];
                catalog.TilePlayer.ResetForChecks();
                foreach (int tile in new[] { 164, 480 }) {
                    window.Tiles.TileSize = tile;
                    await Settle(window, 400);
                    foreach (var (cover, what) in covers) {
                        int index = -1;
                        for (int i = 0; i < window.Tiles.Tiles.Count; i++) if (window.Tiles.Tiles[i].Cover?.Id == cover.Id) { index = i; break; }
                        if (index < 0) { Fail("no tile for " + what); continue; }
                        window.Tiles.BringIntoView(index);
                        await Settle(window, 200);
                        long memoryBefore = PrivateMb();
                        int shownBefore = window.Tiles.MovingPicturesShown;
                        var drawnBefore = catalog.TilePlayer.DrawnForChecks;
                        me.Refresh();
                        var cpuBefore = me.TotalProcessorTime;
                        double from = LagWatch.Now;
                        var clock = Stopwatch.StartNew();
                        window.Tiles.HoverForChecks(index);
                        bool started = await MadeUp.Until(() => window.Tiles.MovingTileForChecks == index, 6000);
                        double firstMs = clock.Elapsed.TotalMilliseconds;
                        if (!Check(started, $"{what} at cover size {tile} ({hwdec}): the tile started to move")) { window.Tiles.HoverForChecks(-1); continue; }
                        long memoryMost = memoryBefore;
                        for (int i = 0; i < 40; i++) { await Task.Delay(100); memoryMost = Math.Max(memoryMost, PrivateMb()); }
                        me.Refresh();
                        double seconds = clock.Elapsed.TotalSeconds - firstMs / 1000, cpu = (me.TotalProcessorTime - cpuBefore).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100;
                        var drawn = catalog.TilePlayer.DrawnForChecks;
                        int shown = window.Tiles.MovingPicturesShown - shownBefore;
                        var lag = watch.Between(from, LagWatch.Now);
                        window.Tiles.HoverForChecks(-1);
                        await Settle(window, 150);
                        Say($"      {what}, cover size {tile}, hwdec={hwdec}: first moving picture after {firstMs:F0} ms; {(drawn.Count - drawnBefore.Count) / seconds:F1} pictures a second drawn, {shown / seconds:F1} put on screen; " +
                            $"drawing one took {drawn.LastMs:F1} ms (longest {drawn.MostMs:F1}); CPU {cpu:F0}% of one core; memory {memoryBefore} -> {memoryMost} MB; {lag}");
                        Check(window.Tiles.MovingTileForChecks < 0, "the tile went back to its still cover when the mouse left");
                    }
                }
            }
            TilePlayer.ExtraOptionsForChecks = [];
            if (ErrorLog.FilePath is { } errors && File.Exists(errors)) foreach (string line in File.ReadLines(errors).Where(l => l.Contains("Making")).Take(12)) Say("      errors.txt: " + line);
            await Snap(window, "tile-play");
            window.Close();
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
        } finally {
            TilePlayer.ExtraOptionsForChecks = [];
            AppState.UseForChecks(SettingsSnapshot.Empty);
            await Task.Run(() => MadeUp.Remove(data));
        }
    }
}
