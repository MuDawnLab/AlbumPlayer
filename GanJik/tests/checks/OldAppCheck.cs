using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Bringing things over from the old app (LoveMyShelf). The records are made by the old app's own code (tests\oldapp) about
/// made-up files in a folder of the check's own: no real record of anybody is looked for or read. Every kind of cover there
/// is, what happened to the originals since, pressing it twice, stopping and going on, what was here before, and that
/// nothing of the old app's is changed by a byte.
/// </summary>
public static class OldAppCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);

    static string Maker => Path.Combine(TestMedia.Root(), "out", "oldapp", "OldMaker.exe");

    internal static bool RunMaker(params string[] arguments) {
        var info = new ProcessStartInfo(Maker) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = System.Text.Encoding.UTF8 };
        foreach (string a in arguments) info.ArgumentList.Add(a);
        info.Environment["PATH"] = Path.GetFullPath(Path.Combine(TestMedia.Root(), "..", "LoveMyShelf", "tools")) + ";" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(info)!;
        var errors = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(280000)) { process.Kill(); Fail("the maker of old records did not end"); return false; }
        if (process.ExitCode != 0) { Fail("the maker of old records: " + errors.Result); return false; }
        return true;
    }

    sealed record Said(string Key, string Folder, string Thumb, string File, string Motion);

    internal static List<(string Key, string Folder, string File)> ExpectationsForFaces(string data) => Expectations(data).Where(e => !e.Key.EndsWith("-motion")).Select(e => (e.Key, e.Folder, e.File)).ToList();

    static List<Said> Expectations(string data) => File.ReadAllLines(Path.Combine(data, "expect.txt")).Select(l => l.Split('\t')).Where(p => p.Length == 5)
        .Select(p => new Said(p[0], p[1], p[2], p[3], p[4])).ToList();

    // The files the old records are about.
    internal static void Media(string media, string ffmpeg) {
        string trip = Path.Combine(media, "여행"), inner = Path.Combine(trip, "안쪽"), second = Path.Combine(media, "둘째"), hidden = Path.Combine(media, "숨긴 폴더"), other = Path.Combine(media, "다른 하드");
        foreach (string folder in new[] { trip, inner, second, hidden, other }) Directory.CreateDirectory(folder);
        string video = TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20)!;
        foreach (string to in new[] { Path.Combine(trip, "video.mp4"), Path.Combine(trip, "side.mp4"), Path.Combine(inner, "clip.mp4"), Path.Combine(second, "film.mp4"), Path.Combine(second, "drawn.mp4"), Path.Combine(second, "existing.mp4") }) File.Copy(video, to);
        int seed = 20;
        void Photo(string to, int w, int h) { using var picture = Pictures.MadeUp(w, h, seed++); Pictures.SaveJpeg(picture, to, 92); }
        Photo(Path.Combine(trip, "photo.jpg"), 1600, 1200);
        Photo(Path.Combine(trip, "tall.jpg"), 900, 1600);
        Photo(Path.Combine(second, "small.jpg"), 320, 240);
        foreach (string name in new[] { "oldstyle", "gone", "renamed", "moved", "damaged", "nofile", "smallkept", "smallaway", "only tag", "tag renamed", "plain" }) Photo(Path.Combine(second, name + ".jpg"), 1600, 1200);
        Photo(Path.Combine(hidden, "hidden.jpg"), 1600, 1200);
        Photo(Path.Combine(other, "other.jpg"), 1600, 1200);
        Photo(Path.Combine(media, "outside.png"), 1000, 1500);
        void Make(string to, string arguments) { var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -y " + arguments + " " + Ffmpeg.Quote(to), 120000); if (exit != 0) Fail(errors); }
        Make(Path.Combine(inner, "moving.gif"), "-f lavfi -i testsrc2=size=320x240:rate=10:duration=3");
        Make(Path.Combine(media, "made.gif"), "-f lavfi -i testsrc2=size=160x120:rate=8:duration=1");
        Make(Path.Combine(media, "made.webp"), "-f lavfi -i testsrc2=size=160x120:rate=8:duration=1 -c:v libwebp_anim -loop 0");
        Make(Path.Combine(media, "made.mp4"), "-f lavfi -i testsrc2=size=160x120:rate=15:duration=1 -c:v h264_mf -hw_encoding 0 -b:v 1M -pix_fmt nv12");
    }

    // Every file under a folder: its name, its size, its time and what is in it.
    internal static Dictionary<string, string> Fingerprint(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => {
        using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)) + "|" + File.GetLastWriteTimeUtc(f).Ticks;
    });

    internal static bool Same(Dictionary<string, string> a, Dictionary<string, string> b, string what) {
        var changed = a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).ToList();
        return Check(changed.Count == 0, $"{what}: all {a.Count} files are what they were, byte for byte" + (changed.Count > 0 ? " — changed: " + string.Join(", ", changed.Take(4).Select(Path.GetFileName)) : ""));
    }

    internal static async Task<Dictionary<string, List<string>>> Dump(LibraryStore library) => await library.Worker.Read(conn => {
        var all = new Dictionary<string, List<string>>();
        foreach (string table in LibrarySchema.Tables)
            all[table] = conn.Rows("SELECT * FROM " + table, r => string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.GetName(i) + "=" + (r.IsDBNull(i) ? "NULL" : r.GetValue(i) is byte[] b ? Convert.ToHexString(b) : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)))));
        return all;
    });

    internal static bool StillThere(Dictionary<string, List<string>> before, Dictionary<string, List<string>> after, string what) {
        var gone = new List<string>();
        foreach (var (table, rows) in before) {
            if (table == "meta" || table == "volume") continue;   // (when a drive was last seen is written at every look at the drives)
            var now = after[table].ToHashSet();
            gone.AddRange(rows.Where(r => !now.Contains(r)).Select(r => table + ": " + r));
        }
        return Check(gone.Count == 0, $"{what}: every row that was here before is here, unchanged" + (gone.Count > 0 ? " — " + string.Join(" // ", gone.Take(3)) : ""));
    }

    static SKBitmap? Small(string file, int side = 200) => TileSupply<object>.ReadSaved(file, side);

    // How far apart two pictures of the same thing are, on average, in 255ths (1000: they can't be compared).
    internal static double Apart(SKBitmap? a, SKBitmap? b) {
        if (a == null || b == null) return 1000;
        using var one = a.Resize(new SKImageInfo(96, 96), new SKSamplingOptions(SKFilterMode.Linear));
        using var two = b.Resize(new SKImageInfo(96, 96), new SKSamplingOptions(SKFilterMode.Linear));
        double sum = 0;
        for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++) {
                SKColor p = one.GetPixel(x, y), q = two.GetPixel(x, y);
                sum += (Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue)) / 3.0;
            }
        return sum / (96 * 96);
    }

    public static async Task Run() {
        Say("== bringing things over from LoveMyShelf ==");
        if (!File.Exists(Maker)) { Fail("no OldMaker.exe: run tests\\oldapp\\build.ps1 first"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        string old = Path.Combine(room.Data, "LoveMyShelf"), media = Path.Combine(room.Data, "파일");
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(room.Data, "together");
        try {
            Directory.CreateDirectory(media);
            await Task.Run(() => Media(media, room.Ffmpeg));
            if (!await Task.Run(() => RunMaker("make", old, media))) return;
            var expect = Expectations(old);
            string second = Path.Combine(media, "둘째"), trip = Path.Combine(media, "여행"), inner = Path.Combine(trip, "안쪽");
            Say($"      the old app's own code made {expect.Count(e => !e.Key.EndsWith("-motion") && !e.Key.EndsWith("-file"))} covers");

            // ----- what is here before: a folder, a thumbnail of a video that has covers there too, a tag, a hidden one, one in the bin
            string mine = Path.Combine(room.Data, "media"), own = Path.Combine(second, "existing.mp4");
            await catalog.AddFolder(mine);
            await Until(() => catalog.Listings.Find(mine) != null);
            async Task<CoverRecord> MakeHere(string path, double ms) {
                var peek = await Task.Run(() => AlbumPlayer.Media.Mpv.ScenePeek.Open(path, room.Ffprobe));
                var frame = await CoverChecks.Scene(peek!, (int)ms);
                peek!.Dispose();
                var made = await catalog.SaveCover(new CoverDraft { Path = path, SceneMs = ms, Frame = frame, DurationMs = 20000, Crop = new CropFraction(0.2, 0.1, 0.45, 0.8) });
                await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
                return catalog.Model.Cover(made.Cover!.Id)!;
            }
            var late = await MakeHere(own, 15000);
            var hidden = await MakeHere(own, 12000);
            catalog.HideCovers([hidden.Id], true);
            await catalog.SetTag([new Tile { Folder = second, File = new FileEntry { Name = "existing.mp4" } }], "내 태그", true);
            await catalog.RecordsLineForChecks;
            var rowsBefore = await Dump(room.Library);
            var oldBefore = await Task.Run(() => Fingerprint(old));
            var mediaBefore = await Task.Run(() => Fingerprint(media));
            Check(!catalog.OldAppThere && !catalog.OldAppRan && await catalog.BringOldApp() == null, "nothing of the old app is known until it is looked for");

            // ----- found, and nothing happens by itself
            catalog.FindOldApp = () => [old];
            await Task.Run(catalog.StartOldApp);
            Check(catalog.OldAppThere && !catalog.OldAppRan && catalog.Model.Covers.Count() == 2, "it is found, and nothing comes in before the button is pressed");
            StillThere(rowsBefore, await Dump(room.Library), "before the button is pressed");

            // ----- the button
            var clock = Stopwatch.StartNew();
            var report = await catalog.BringOldApp();
            Say($"      {clock.Elapsed.TotalSeconds:F1} s: {report?.Covers} thumbnails, {report?.Tags} tags, {report?.Folders} folders, {report?.Files} files; left: " + string.Join(", ", report?.Left.Select(l => $"{l.Why} {l.Count} ({string.Join("; ", l.Names.Select(Path.GetFileName))})") ?? []));
            if (report == null) { Fail("it did not run"); return; }
            var rows = (await room.Library.LoadOldApp()).Covers;
            CoverRecord? Of(string key) => expect.FirstOrDefault(e => e.Key == key) is { } said && rows.FirstOrDefault(r => r.Revision == said.Thumb) is { CoverId: not 0 } row ? catalog.Model.Cover(row.CoverId) : null;
            ItemRecord? ItemOf(string key) => Of(key) is { } c ? catalog.Model.Item(c.ItemId) : null;
            string? PathOf(string key) => ItemOf(key) is { } i ? catalog.Model.PathOf(i) : null;
            Check(report is { Covers: 24, Stopped: false } && rows.Count == 24, $"24 covers came in (of 27: one is damaged, one has no picture anywhere, one is on a drive that is not here): {report.Covers}");
            Check(report.Left.Any(l => l is { Why: OldAppWhy.Damaged, Count: 1 }) && report.Left.Any(l => l is { Why: OldAppWhy.NoPicture, Count: 1 }) && report.Left.Any(l => l is { Why: OldAppWhy.DriveAway, Count: 2 }), "what did not come in is counted, with why");

            // ----- folders, in the order of the old app's list; hidden ones not
            var shelf = catalog.Model.Shelf.Select(f => catalog.Model.PathOf(f)).ToList();
            Check(shelf.Count == 3 && PathText.Same(shelf[0], mine) && PathText.Same(shelf[1], trip) && PathText.Same(shelf[2], second) && report.Folders == 2, "the two folders of its list, in its order, after the one that was here: " + string.Join(" | ", shelf.Select(PathText.NameOf!)));

            // ----- tags
            var model = catalog.Model;
            IReadOnlyList<string> TagsAt(string path) => model.Volumes.TryStore(path, out var p) && model.ItemAt(p) is { } i ? model.Tags.Of(i.Id) : [];
            Check(TagsAt(Path.Combine(trip, "photo.jpg")).SequenceEqual(["강아지 산책", "여행"]) && TagsAt(Path.Combine(trip, "video.mp4")).Count == 2 && TagsAt(Path.Combine(second, "only tag.jpg")).SequenceEqual(["태그만"]), "the tags are on their originals");
            Check(TagsAt(Path.Combine(second, "태그 새 이름.jpg")).SequenceEqual(["이름 바뀐 것"]), "a tagged file that was renamed since is found by its number, with its tag");
            Check(TagsAt(own).SequenceEqual(["내 태그"]), "and a tag put on here is as it was");

            // ----- the values, one by one
            void Values(string key, CropFraction crop, double turn, AdjustValues adjust, double? scene, bool isHidden = false) {
                var c = Of(key);
                Check(c != null && Math.Abs(c.Crop.X - crop.X) + Math.Abs(c.Crop.Y - crop.Y) + Math.Abs(c.Crop.Width - crop.Width) + Math.Abs(c.Crop.Height - crop.Height) < 1e-9 && c.Rotation == turn && c.Adjust == adjust && c.SceneMs == scene && c.Hidden == isHidden,
                    $"{key}: its cut, turn, adjustments, scene and whether it is hidden ({c?.Width}x{c?.Height}, {c?.Adjust.KeyText()}, {c?.SceneMs}, turn {c?.Rotation})");
            }
            Values("tall", new(0.3, 0, 0.421875, 1), 0, AdjustValues.None, null);
            Values("turned", new(0.25, 0.2, 0.45, 0.8), 7.5, new AdjustValues(40, 10, -20, 15, 30), null);
            Values("hidden", new(0.1, 0.1, 0.375, 0.5), 0, AdjustValues.None, null, isHidden: true);
            Values("columns", new(-0.5, 0.25, 2, 0.5), 0, AdjustValues.None, null);
            Values("rows", new(0.35, -0.5, 0.3, 2), 0, new AdjustValues(2060), 1500);
            Values("second", new(0.2, 0, 0.31640625, 1), 0, new AdjustValues(-1030), 9000);
            Values("whole", CropFraction.Whole, 0, AdjustValues.None, 5000);
            Values("quarter", new(0.1, -0.2, 0.5, 1.4), 90, AdjustValues.None, 3000);
            Values("webp", new(0.3, 0, 0.31640625, 1), 0, AdjustValues.None, 2000);
            Check(Of("gif") is { SceneMs: > 400 and < 600 } g && FileKinds.Of(PathText.NameOf(PathOf("gif")!)) == MediaKind.Animation, $"gif: the scene of its fifth picture ({Of("gif")?.SceneMs})");
            (string Key, int W, int H)[] sizes = [("tall", 675, 1200), ("turned", 720, 960), ("hidden", 600, 600), ("columns", 1800, 800), ("rows", 384, 1440), ("second", 405, 720), ("whole", 1280, 720), ("quarter", 640, 1008), ("film", 405, 720), ("upscaled", 160, 192)];
            foreach (var (key, w, h) in sizes) Check(Of(key) is { } c && Math.Abs(c.Width - w) <= 3 && Math.Abs(c.Height - h) <= 3, $"{key}: the frame is {Of(key)?.Width}x{Of(key)?.Height} (made here it would be {w}x{h})");

            // ----- the pictures: the old cover file's own, without what is black around it
            foreach (string key in new[] { "tall", "turned", "hidden", "columns", "rows", "second", "whole", "quarter", "gif", "webp", "mp4", "outside", "film", "upscaled-file", "drawn", "unlisted", "gone", "renamed", "moved", "existing", "existing2" }) {
                var said = expect.First(e => e.Key == key);
                var c = rows.First(r => r.Revision == said.Thumb) is { } row ? model.Cover(row.CoverId) : null;
                string file = c == null ? "" : room.Paths.CoverFile(c.Id, c.Revision);
                using var now = c == null ? null : await Task.Run(() => Small(file, 0));
                using var was = await Task.Run(() => Small(said.File, 0));
                if (now == null || was == null || c == null) { Fail(key + ": no picture"); continue; }
                var trim = CoverTrim.Of(c);
                using var part = trim == null ? null : Inside(was, c, trim);
                double apart = Apart(now, part ?? was), shape = now.Width / (double)now.Height;
                Check(apart < 4 && Math.Abs(shape - c.PictureAspect) < 0.02 * c.PictureAspect && Math.Max(now.Width, now.Height) <= 2400,
                    $"{key}: the picture is the old cover's own ({apart:F2} of 255 apart; {now.Width}x{now.Height} of its {was.Width}x{was.Height})");
                if (key is "columns" or "rows" or "quarter") Check(EdgeIsPicture(now), key + ": nothing black at its edges");
            }
            Check(Of("columns") is { } col && CoverTrim.Of(col) != null && Of("upscaled-file") is { } upscaled && new FileInfo(room.Paths.CoverFile(upscaled.Id, 1)).Length > 0 && await Task.Run(() => { using var s = Small(room.Paths.CoverFile(upscaled.Id, 1), 0); return s!.Width > 400; }), "the upscaled one is the picture where it was chosen");
            Check(Of("oldstyle") is { } oldStyle && await Task.Run(() => { using var a = Small(room.Paths.CoverFile(oldStyle.Id, 1), 0); using var b = Small(Path.ChangeExtension(Path.Combine(expect.First(e => e.Key == "oldstyle").Folder, expect.First(e => e.Key == "oldstyle").Thumb), ".view.png"), 0); return Apart(a, b) < 2.5 && a!.Height > 448; }), "a cover of an old version, without a file of its own, has the picture its record kept");
            Check(Of("smallkept") is { } small && await Task.Run(() => { using var s = Small(room.Paths.CoverFile(small.Id, 1), 0); return Math.Max(s!.Width, s.Height) == 448; }) && rows.First(r => r.CoverId == small.Id).State == OldCoverState.Whole, "one whose file was deleted has the small picture its record kept, and waits for nothing");
            Check(Of("nofile") == null, "one with no picture anywhere does not come in");
            Check(Of("smallaway") is { Revision: 1 } away && rows.First(r => r.CoverId == away.Id) is { State: OldCoverState.Small }, "one whose file is on a drive that is not here has the small picture for now");
            Check(Of("outside") is { IsOutside: true, SceneMs: null } o && File.Exists(Path.Combine(room.Paths.CoverFolder(o.Id), o.OutsidePicture)) && Math.Abs(o.Width - 500) <= 2 && Math.Abs(o.Height - 1200) <= 2, "a picture made outside is kept with its thumbnail, and the cut is of it");

            // ----- the order
            string[] KeysAt(string path) => model.Volumes.TryStore(path, out var p) && model.ItemAt(p) is { } i ? model.AllCoversOf(i.Id).Where(c => !c.Hidden).Select(c => expect.FirstOrDefault(e => rows.Any(r => r.CoverId == c.Id && r.Revision == e.Thumb))?.Key ?? "here " + c.SceneMs).ToArray() : [];
            Check(KeysAt(Path.Combine(trip, "photo.jpg")).SequenceEqual(["turned", "tall"]), "arranged by hand there: the same order here: " + string.Join(", ", KeysAt(Path.Combine(trip, "photo.jpg"))));
            Check(KeysAt(Path.Combine(trip, "video.mp4")).SequenceEqual(["rows", "whole", "second"]), "by their scenes: " + string.Join(", ", KeysAt(Path.Combine(trip, "video.mp4"))));
            Check(KeysAt(Path.Combine(second, "film.mp4")).SequenceEqual(["outside", "film"]), "a picture from outside first: " + string.Join(", ", KeysAt(Path.Combine(second, "film.mp4"))));
            Check(KeysAt(own).SequenceEqual(["here 15000", "existing2", "existing"]), "a video with thumbnails of its own here: those first, the ones that came after them: " + string.Join(", ", KeysAt(own)));
            Check(Of("tall")!.CreatedUtc > 0 && Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Of("tall")!.CreatedUtc) < 600000, "each keeps the moment it was made there");

            // ----- the originals since
            Check(PathText.Same(PathOf("renamed"), Path.Combine(second, "새 이름.jpg")), "renamed outside: found by its number: " + PathOf("renamed"));
            Check(PathText.Same(PathOf("moved"), Path.Combine(second, "옮긴 곳", "moved.jpg")), "moved outside: found by its number");
            Check(ItemOf("gone") is { MissingSinceUtc: not 0 } && Of("gone") != null, "gone: its thumbnail is here, and it is one of those that can't be found");
            Check(PathText.Same(PathOf("unlisted"), Path.Combine(media, "숨긴 폴더", "hidden.jpg")), "a cover in a folder that was hidden in the list came in too");
            Check(!rows.Any(r => r.Revision == expect.First(e => e.Key == "elsewhere").Thumb) && (!model.Volumes.TryStore(Path.Combine(media, "다른 하드", "other.jpg"), out var op) || model.ItemAt(op) == null), "where the letter is another drive's now, nothing is put on that drive's files");

            // ----- the cover files in the column at the left
            foreach (var (path, count) in new[] { (Path.Combine(trip, "photo.jpg"), 4), (Path.Combine(trip, "video.mp4"), 3), (Path.Combine(inner, "moving.gif"), 2), (Path.Combine(inner, "clip.mp4"), 4), (Path.Combine(second, "small.jpg"), 2) })
                Check(catalog.MadeOf(path).Count == count, $"{PathText.NameOf(path)}: {catalog.MadeOf(path).Count} files in the column (with the edited copy beside photo.jpg): " + string.Join(", ", catalog.MadeOf(path).Select(m => m.Name)));
            var webp = catalog.MadeOf(Path.Combine(inner, "clip.mp4")).FirstOrDefault(m => m.Name.EndsWith(".webp"));
            Check(webp is { Row: { How: MadeHow.OldApp, Kind: MadeKind.Moving, SceneMs: 1500, EndMs: 3500 }, Usable: true }, "a GIF cover is tied with the part it was made from");
            Check(catalog.MadeOf(Path.Combine(trip, "photo.jpg")).Count(m => m.Row.How == MadeHow.FoundByName) == 1, "and the edited copy the old app made beside the photo, in a folder of its list");
            Check(AppState.Settings.Get(AppSettings.TileShape) == AppSettings.Shape11, "the shape of the cells is the old app's");

            // ----- in the album those files are no tiles of their own (the folder opened itself, too)
            var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(trip))!;
            Place(folder, 1280, 672);
            await Until(() => folder.View.Place.Path == trip && !folder.View.Busy && folder.Tiles.Tiles.Count > 0, 8000);
            await Settle(folder, 500);
            Check(!folder.Tiles.Tiles.Any(t => OldAppReader.IsCoverName(t.Name)) && folder.Tiles.Tiles.Any(t => t.Name == "photo_편집.jpg") && folder.View.HiddenMade == 1,
                $"the cover saved beside its original is no tile in its folder; counted among those that don't show ({folder.View.HiddenMade}); the edited copy is a tile: " + string.Join(", ", folder.Tiles.Tiles.Select(t => t.Name).Distinct()));
            folder.Go(AlbumPlayer.Core.Place.Folder(Path.Combine(media, "표지 모음")));
            await Until(() => folder.View.Place.Path.EndsWith("표지 모음") && !folder.View.Busy && catalog.Listings.Find(folder.View.Place.Path) != null, 8000);
            await Settle(folder, 800);
            Check(folder.Tiles.Tiles.Count == 0 || folder.Tiles.Tiles.All(t => t.Name.StartsWith("other-cover") || t.Name.StartsWith("gone-cover") || t.Name.StartsWith("damaged-cover") || t.Name.StartsWith("smallaway-cover")),
                "its cover folder shows only those tied to nothing (so far), or whose original is gone: " + string.Join(", ", folder.Tiles.Tiles.Select(t => t.Name)) + $" ({folder.View.HiddenMade} don't show)");
            AppState.Change(AppSettings.OldCoverTiles, "1");
            Check(await Until(() => !folder.View.Busy && folder.View.HiddenMade == 0 && folder.Tiles.Tiles.Count > 15, 8000), "the setting turned on: they are tiles");
            AppState.Change(AppSettings.OldCoverTiles, "0");
            folder.Close();

            // ----- the few seconds that move: made behind, never of one that was drawn on
            Check(Of("drawn") is { HasClip: false } drawn && drawn.Drawings.Text.StartsWith("v1|b,", StringComparison.Ordinal) && rows.First(r => r.CoverId == drawn.Id).Clip == OldClip.None, "what was drawn on a cover is kept as text with it");
            await Until(() => !catalog.OldClipsRunning, 240000);
            Check(new[] { "rows", "second", "whole", "quarter", "gif", "webp", "mp4", "film", "existing" }.All(k => Of(k) is { HasClip: true }) && Of("drawn") is { HasClip: false } && Of("outside") is { HasClip: false } && Of("tall") is { HasClip: false },
                "the few seconds that move were made of " + string.Join(", ", expect.Where(e => Of(e.Key) is { HasClip: true }).Select(e => e.Key)));
            foreach (string key in new[] { "rows", "second", "whole", "quarter", "film" }) {
                var c = Of(key)!;
                using var first = await Task.Run(() => { var (exit, _, _) = Ffmpeg.Run(room.Ffmpeg, "-v error -y -i " + Ffmpeg.Quote(room.Paths.ClipFile(c.Id, c.Revision)) + " -frames:v 1 " + Ffmpeg.Quote(Path.Combine(room.Data, "first.png")), 30000); return exit == 0 ? Small(Path.Combine(room.Data, "first.png"), 0) : null; });
                using var still = await Task.Run(() => Small(room.Paths.CoverFile(c.Id, c.Revision), 0));
                await Task.Run(() => { Directory.CreateDirectory(OutFolder); File.Copy(Path.Combine(room.Data, "first.png"), Path.Combine(OutFolder, "old-" + key + "-moves.png"), true); File.Copy(room.Paths.CoverFile(c.Id, c.Revision), Path.Combine(OutFolder, "old-" + key + "-still.jpg"), true); });
                Say($"      {key}: the first scene that moves is {Apart(first, still):F2} of 255 from the picture ({first?.Width}x{first?.Height}, {still?.Width}x{still?.Height})");
            }

            // ----- nothing of the old app's and nothing that was here was changed
            Same(oldBefore, await Task.Run(() => Fingerprint(old)), "the old app's records");
            Same(mediaBefore, await Task.Run(() => Fingerprint(media)), "the originals and the cover files");
            StillThere(rowsBefore, await Dump(room.Library), "after bringing everything over");

            // ----- the drive of that one's file is here: it gets its whole picture
            var real0 = expect.First(e => e.Key == "smallaway-real");
            string photoXml = Path.Combine(real0.Folder, "photo.xml");
            await Task.Run(() => {
                var x = System.Xml.Linq.XElement.Load(photoXml);
                x.SetAttributeValue("coverFile", real0.File);
                x.Save(photoXml);
            });
            var more = await catalog.BringOldApp();
            rows = (await room.Library.LoadOldApp()).Covers;
            Check(more is { Covers: 0 } && Of("smallaway") is { Revision: 2 } whole2 && rows.First(r => r.CoverId == whole2.Id) is { State: OldCoverState.Whole } && await Task.Run(() => { using var a = Small(room.Paths.CoverFile(whole2.Id, 2), 0); using var b = Small(real0.File, 0); return a!.Height == b!.Height && Apart(a, b) < 2.5; }), "its drive is here now: the small picture is replaced by the whole one");
            Check(catalog.MadeOf(Path.Combine(second, "smallaway.jpg")).Count == 1, "and its file is in the column");

            // ----- again: nothing comes in twice, and nothing comes back
            await catalog.SetTag([new Tile { Folder = second, File = new FileEntry { Name = "only tag.jpg" } }], "태그만", false);
            catalog.TrashCovers([Of("film")!.Id]);
            await catalog.RecordsLineForChecks;
            catalog.PurgeCovers([Of("film")!.Id]);
            await catalog.RecordsLineForChecks;
            var taken = catalog.Model.Shelf.First(f => PathText.Same(catalog.Model.PathOf(f), second));
            await catalog.RemoveFolder(taken.Id);
            int covers = catalog.Model.Covers.Count(), items = catalog.Model.ItemCount, made = catalog.Model.Made.Count;
            var again = await catalog.BringOldApp();
            Check(again is { Covers: 0, Tags: 0, Folders: 0, Files: 0 } && catalog.Model.Covers.Count() == covers && catalog.Model.ItemCount == items && catalog.Model.Made.Count == made, $"pressed again: nothing comes in twice ({again?.Covers}, {again?.Tags}, {again?.Folders}, {again?.Files})");
            Check(TagsAtNow(Path.Combine(second, "only tag.jpg")).Count == 0 && Of("film") == null && !catalog.Model.Shelf.Any(f => PathText.Same(catalog.Model.PathOf(f), second)), "and what was taken away here stays away: a tag, a thumbnail, a folder");
            IReadOnlyList<string> TagsAtNow(string path) => catalog.Model.Volumes.TryStore(path, out var p) && catalog.Model.ItemAt(p) is { } i ? catalog.Model.Tags.Of(i.Id) : [];

            // ----- the drive that was not here comes: by itself
            string letter = room.Data[..1];
            var real = await Task.Run(() => AlbumPlayer.Windows.Volumes.Read(letter)!);
            uint waited = 305419896;
            var came = real with { Letter = letter, Serial = waited };
            bool bySelf = false;
            void Ended(OldAppReport r) => bySelf = r.ByItself;
            catalog.OldAppEnded += Ended;
            catalog.ReadDrives = answered => Task.Run(() => answered(came));
            catalog.ReadDrive = asked => string.Equals(asked, letter, StringComparison.OrdinalIgnoreCase) ? came : null;
            await Task.Run(() => catalog.CheckDrivesForChecks());
            Check(await Until(() => bySelf, 20000) && catalog.OldAppLast is { Covers: 1 }, $"the drive that was not here is plugged in: what waited for it comes in by itself ({catalog.OldAppLast?.Covers})");
            rows = (await room.Library.LoadOldApp()).Covers;
            Check(Of("elsewhere") is { } e1 && catalog.Model.Volumes.Find(catalog.Model.Item(e1.ItemId)!.Place.VolumeId) is { Serial: 305419896 }, "onto its own drive");
            catalog.OldAppEnded -= Ended;
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            ViewerSetup.NewFilesFolderForChecks = null;
            foreach (var w in FolderWindows.Open_.ToArray()) w.Close();
            await NightCheck.Close(room);
        }
    }

    /// <summary>The drive of everything had another letter when the old app wrote it all down (Q:, which is none now): it is found by
    /// its number. And the program was closed in the middle: at the next start it goes on by itself.</summary>
    public static async Task Letter() {
        Say("== LoveMyShelf's drive has another letter now ==");
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        string old = Path.Combine(room.Data, "LoveMyShelf"), media = Path.Combine(room.Data, "파일");
        try {
            Directory.CreateDirectory(media);
            await Task.Run(() => Media(media, room.Ffmpeg));
            if (!await Task.Run(() => RunMaker("make", old, media))) return;
            int texts = 0;
            foreach (string file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".txt" or ".xml" && Path.GetFileName(f) != "expect.txt")) {
                string text = File.ReadAllText(file), then = text.Replace(media, "Q" + media[1..], StringComparison.OrdinalIgnoreCase);
                if (then != text) { File.WriteAllText(file, then); texts++; }
            }
            var before = await Task.Run(() => Fingerprint(old));
            catalog.FindOldApp = () => [old];
            OldAppReport? report = null;
            catalog.OldAppEnded += r => report = r;
            // (As it was left by a program that was closed in the middle.)
            await room.Library.SetOldAppState("running");
            await Task.Run(catalog.StartOldApp);
            Check(await Until(() => report != null, 60000), "it goes on by itself at the start");
            Check(report is { Covers: 24, Files: 25, Folders: 2, Tags: 7, Stopped: false }, $"{texts} records with the old letter: {report?.Covers} thumbnails, {report?.Files} files, {report?.Folders} folders, {report?.Tags} tags; left: " +
                string.Join(", ", report?.Left.Select(l => l.Why + " " + l.Count) ?? []));
            string letter = room.Data[..1];
            Check(catalog.Model.Covers.All(c => catalog.Model.Item(c.ItemId) is { } i && catalog.Model.PathOf(i)?.StartsWith(letter + ":", StringComparison.OrdinalIgnoreCase) == true), "every original is on the drive, under the letter it has now");
            Check(catalog.Model.Made.All.Where(m => m.Tied).All(m => catalog.Model.Item(m.ItemId) is { } i && File.Exists(catalog.Model.PathOf(i))), "and every file that is tied is there");
            Same(before, await Task.Run(() => Fingerprint(old)), "the old app's records");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally { await NightCheck.Close(room); }
    }

    /// <summary>
    /// Five thousand covers (1080x1920, a thousand originals): how long it takes, what memory, and how the grid scrolls
    /// meanwhile beside how it scrolls with nothing going on. Stopped in the middle, and gone on with. (GANJIK_OLD_COUNT: another number.)
    /// </summary>
    public static async Task Many() {
        int count = int.TryParse(Environment.GetEnvironmentVariable("GANJIK_OLD_COUNT"), out int asked) ? asked : 5000;
        Say($"== {count} covers of LoveMyShelf brought over ==");
        if (!File.Exists(Maker)) { Fail("no OldMaker.exe: run tests\\oldapp\\build.ps1 first"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        string old = Path.Combine(room.Data, "LoveMyShelf"), media = Path.Combine(room.Data, "파일"), many = Path.Combine(media, "많은 사진");
        try {
            await Task.Run(() => {
                Directory.CreateDirectory(many);
                for (int i = 0; i < 8; i++) { using var p = Pictures.MadeUp(2560, 1920, 60 + i); Pictures.SaveJpeg(p, Path.Combine(many, $"0 큰 사진 {i}.jpg"), 92); }
                using var small = Pictures.MadeUp(64, 48, 3);
                for (int i = 0; i < 992; i++) { string to = Path.Combine(many, $"사진 {i:0000}.jpg"); Pictures.SaveJpeg(small, to, 60); File.AppendAllText(to, i.ToString()); }
            });
            if (!await Task.Run(() => RunMaker("many", old, media, count.ToString()))) return;
            long bytes = Directory.EnumerateFiles(Path.Combine(media, "표지 모음")).Average(f => new FileInfo(f).Length) is var a ? (long)a : 0;
            Say($"      {count} covers of 1080x1920, {bytes / 1024} KB each on average");
            var before = await Task.Run(() => Fingerprint(old));
            // A page of this program's own with tiles in it, to scroll meanwhile: a folder of ordinary photos.
            string photos = await Task.Run(() => MadeUp.PhotoFolder("가져오는 동안", 400, 0));
            await catalog.AddFolder(photos);
            await Until(() => catalog.Listings.Find(photos) is { Files.Count: >= 400 } && catalog.Jobs.Summary().Open == 0, 30000);
            catalog.FindOldApp = () => [old];
            await Task.Run(catalog.StartOldApp);
            var window = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(photos))!;
            Place(window, 1280, 672);
            await Until(() => window.Tiles.Tiles.Count >= 400, 10000);
            window.Tiles.TileSize = 160;
            await Settle(window, 500);
            await Until(() => window.Tiles.PicturesInViewReady(), 10000);
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            long Mb() { using var me = Process.GetCurrentProcess(); me.Refresh(); return me.PrivateMemorySize64 >> 20; }
            async Task Scroll(string what, int ms = 4000) {
                var draws = new List<double>(); var gaps = new List<double>();
                double last = LagWatch.Now, start = last, y = 0, dir = 1;
                bool going = true;
                void Step(TimeSpan _) {
                    double now = LagWatch.Now;
                    gaps.Add(now - last); draws.Add(window.Tiles.LastDrawMs);
                    double most = Math.Max(0, window.Tiles.Layout.Height - window.Tiles.Bounds.Height);
                    y += dir * 3000 * (now - last) / 1000;
                    if (y >= most) { y = most; dir = -1; } else if (y <= 0) { y = 0; dir = 1; }
                    window.Tiles.ScrollForChecks(y);
                    last = now;
                    if (going) window.RequestAnimationFrame(Step);
                }
                window.RequestAnimationFrame(Step);
                await Task.Delay(ms);
                going = false;
                double stopped = LagWatch.Now;
                draws.Sort(); gaps.Sort();
                Say($"      scrolling, {what}: {draws.Count} frames in {ms / 1000} s; drawing median {draws[draws.Count / 2]:F2} ms, longest {draws[^1]:F2} ms, over 5 ms {draws.Count(d => d > 5)}; frame gap median {gaps[gaps.Count / 2]:F1}, 99% {gaps[(int)(gaps.Count * 0.99)]:F1}, longest {gaps[^1]:F1} ms; {watch.Between(start, stopped)}");
            }
            await Scroll("first time");
            await Scroll("nothing going on");
            long mb = Mb(), top = mb;
            // Stopped in the middle.
            var clock = Stopwatch.StartNew();
            var running = catalog.BringOldApp();
            await Until(() => catalog.Model.Covers.Count() > 300, 120000);
            await Scroll("while it comes in");
            foreach (var j in catalog.Jobs.Snapshot().Where(j => j.IsOpen && j.Title == OldAppTexts.Job.Now)) catalog.Jobs.Cancel(j.Id);
            var part = await running;
            int came = catalog.Model.Covers.Count();
            Check(part is { Stopped: true } && came > 300 && came < count && part.Covers == came, $"stopped in the middle: {came} are in ({clock.Elapsed.TotalSeconds:F1} s)");
            var rows = (await room.Library.LoadOldApp()).Covers;
            int whole = await Task.Run(() => catalog.Model.Covers.Count(c => { using var p = Small(room.Paths.CoverFile(c.Id, c.Revision), 64); return p != null; }));
            Check(rows.Count == came && whole == came && Directory.EnumerateFiles(room.Paths.CoversDir, "cover-*.jpg", SearchOption.AllDirectories).Count() == came, $"every one of them is whole, and no picture is without its record ({whole}, {rows.Count})");
            Check((await room.Library.LoadOldAppState()).State == "stopped", "it does not go on by itself then");
            // And gone on with.
            clock.Restart();
            running = catalog.BringOldApp();
            await Until(() => catalog.Model.Covers.Count() > came + 300 || running.IsCompleted, 120000);
            for (int i = 0; i < 3 && !running.IsCompleted; i++) { await Scroll("while it goes on"); top = Math.Max(top, Mb()); }
            while (!running.IsCompleted) { await Task.WhenAny(running, Task.Delay(500)); top = Math.Max(top, Mb()); }
            var rest = await running;
            Say($"      the rest, {rest?.Covers} covers: {clock.Elapsed.TotalSeconds:F1} s ({clock.Elapsed.TotalMilliseconds / Math.Max(1, rest?.Covers ?? 1):F1} ms each); memory {mb} MB before, {top} MB at most, {Mb()} MB after");
            Check(rest is { Stopped: false } && came + rest.Covers == count && catalog.Model.Covers.Count() == count && catalog.Model.Covers.Select(c => c.Id).Distinct().Count() == count, $"all {count} are in, each once");
            Check(catalog.Model.Made.Count == count, $"and their files are tied: {catalog.Model.Made.Count}");
            // The page of all of them.
            clock.Restart();
            window.Go(AlbumPlayer.Core.Place.Covered);
            await Until(() => window.Tiles.Tiles.Count == count, 20000);
            Say($"      the collection of thumbnails with {window.Tiles.Tiles.Count}: {clock.ElapsedMilliseconds} ms");
            await Settle(window, 500);
            await Scroll("the collection of all of them");
            clock.Restart();
            var again = await catalog.BringOldApp();
            Check(again is { Covers: 0, Files: 0 }, $"pressed again, nothing comes twice ({clock.Elapsed.TotalSeconds:F1} s to find that out)");
            Same(before, await Task.Run(() => Fingerprint(old)), "the old app's records");
            // Cut off (the program ends in the middle): it goes on by itself at the next start.
            window.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            foreach (var w in FolderWindows.Open_.ToArray()) w.Close();
            await NightCheck.Close(room);
        }
    }

    // The picture's part of an old cover file: what is black around it left off (and a dot more).
    static SKBitmap Inside(SKBitmap file, CoverRecord cover, CoverTrim trim) {
        var cut = OldCoverCut.Of(file.Width, file.Height, cover.Crop, cover.Rotation, cover.Aspect);
        var part = new SKBitmap(cut.Source.Width, cut.Source.Height);
        file.ExtractSubset(part, SKRectI.Create(cut.Source.X, cut.Source.Y, cut.Source.Width, cut.Source.Height));
        return part;
    }

    // No edge of the picture is a black line.
    static bool EdgeIsPicture(SKBitmap picture) {
        double Mean(Func<int, SKColor> at, int count) { double sum = 0; for (int i = 0; i < count; i++) { var c = at(i); sum += c.Red + c.Green + c.Blue; } return sum / count / 3; }
        return Mean(i => picture.GetPixel(0, i), picture.Height) > 20 && Mean(i => picture.GetPixel(picture.Width - 1, i), picture.Height) > 20
            && Mean(i => picture.GetPixel(i, 0), picture.Width) > 20 && Mean(i => picture.GetPixel(i, picture.Height - 1), picture.Width) > 20;
    }

    /// <summary>The old app's brightness and color rules and this program's, side by side, on the same made-up colors.</summary>
    public static Task Colors() => Task.Run(() => {
        Say("== the old app's brightness and colors beside this program's ==");
        string file = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "old-light.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (!RunMaker("light", file)) return;
        byte[] source = [];
        int tables = 0, same = 0;
        // Milky has a cap (+100 lifts black only by SheetCap of the way to white): its level k is the old app's
        // level k·SheetCap. It is held against that one of the old app's tables, where the old app has it.
        var theirTables = new Dictionary<int, byte[]>();
        var milky = new List<int>();
        double cap = LightNumbers.First.SheetCap;
        foreach (string line in File.ReadLines(file)) {
            var p = line.Split(' ');
            if (p[0] == "table") {
                int value = int.Parse(p[1]);
                theirTables[value] = Convert.FromBase64String(p[2]);
                if (Light.Style(value) == LightStyle.Sheet) { milky.Add(value); continue; }
                tables++;
                if (Light.Table(value).AsSpan().SequenceEqual(theirTables[value])) same++;
            }
            else if (p[0] == "source") source = Convert.FromBase64String(p[1]);
            else if (p[0] == "apply" && AdjustValues.TryParse(p[1], out var values)) {
                var theirs = Convert.FromBase64String(p[2]);
                var ours = (byte[])source.Clone();
                ColorAdjust.Apply(ours, 64, 64, values);
                int most = 0; long sum = 0;
                for (int i = 0; i < ours.Length; i++) { int d = Math.Abs(ours[i] - theirs[i]); most = Math.Max(most, d); sum += d; }
                Say($"      {p[1],-18} at most {most} of 255 apart, {sum / (double)(ours.Length * 3 / 4):F2} on average");
                bool curves = values.Brightness != 0 && Light.Style(values.Brightness) != LightStyle.Sheet;
                bool capped = values.Brightness != 0 && Light.Style(values.Brightness) == LightStyle.Sheet;
                if (!curves && !capped) Check(most <= 2, p[1] + ": the same colors");
            }
        }
        Check(same == tables, $"the brightness curves are the old app's: {same} of {tables} levels and styles, number for number (Milky apart)");
        int milkyHeld = 0, milkySame = 0;
        foreach (int value in milky) {
            double level = Light.Level(value) * cap;
            if (level != Math.Round(level) || !theirTables.TryGetValue(Light.Encode((int)level, LightStyle.Sheet), out var theirs)) continue;
            milkyHeld++;
            if (Light.Table(value).AsSpan().SequenceEqual(theirs)) milkySame++;
        }
        Check(milkyHeld > 0 && milkySame == milkyHeld, $"Milky at k is the old app's Milky at k·{cap}: {milkySame} of {milkyHeld} levels, number for number");
    });
}
