using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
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
/// Step 6d with what was only played before:
/// - similarbin: the real Windows Recycle Bin from the collection page and the compare window, every question
///   answered by pressing its buttons (Delete, [Keep only this, tidy the copies…], [Tidy up…], choosing in the compare
///   window), covers and tags of a copy moving to the photo that stays. Made-up files in a temporary folder only;
///   every file sent to the Recycle Bin is taken out of it again.
/// - similarreal: local sample test media, read only (nothing is moved or sent):
///   finding with them, a HEIC photo's fingerprint (through FFmpeg), moving pictures told apart, the compare window
///   with a big real photo. A few made-up copies of them go in a temporary folder beside, so there is something to find.
/// </summary>
public static class SimilarRealChecks {
    static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static async Task<T?> Asked<T>(Window owner, int ms = 8000) where T : Window {
        T? found = null;
        await MadeUp.Until(() => (found = owner.OwnedWindows.OfType<T>().FirstOrDefault(w => w.IsVisible)) != null, ms);
        if (found != null) await Settle(found, 150);
        return found;
    }

    static Button? MainOf(AskingWindow window) => window.ActionsForChecks.Children.OfType<Button>().FirstOrDefault(b => b.IsDefault);
    static Button? Cancel(AskingWindow window) => window.ActionsForChecks.Children.OfType<Button>().FirstOrDefault(b => !b.IsDefault);

    // The big answer of a choice window whose heading is this.
    static Button? Answer(ChoiceWindow window, string heading) => window.PageForChecks.GetLogicalDescendants().OfType<Button>()
        .FirstOrDefault(b => b.Content is StackPanel p && p.Children.OfType<TextBlock>().FirstOrDefault()?.Text == TextRules.KeepWords(heading));

    static string Words(AskingWindow window) => string.Join(" / ", window.PageForChecks.Children.OfType<TextBlock>().Select(t => t.Text));

    static int TileOf(FolderWindow window, SimilarFile file) {
        for (int i = 0; i < window.Tiles.Tiles.Count; i++) if (window.Tiles.Tiles[i].Similar is { } m && ReferenceEquals(m.File, file)) return i;
        return -1;
    }

    static SimilarFile? Named(SimilarSearch search, string name) => search.Files.FirstOrDefault(f => f.Name == name);

    public static async Task Bin() {
        Say("== similar photos with the real Windows Recycle Bin: every question answered by its buttons (made-up files) ==");
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.UseForChecks(basic);
        string source = await Task.Run(() => SimilarChecks.Folder(1000));
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "similar-bin-" + Guid.NewGuid().ToString("N")[..8]);
        string photos = Path.Combine(root, "사진");
        // 102 pictures: exact copies at 20, 40, 60, 80, 100 (of the one before), smaller copies at 21, 41, 61, 81, 101.
        await Task.Run(() => {
            Directory.CreateDirectory(photos);
            foreach (string file in Directory.GetFiles(source, "*.jpg", SearchOption.AllDirectories).Order().Take(102)) File.Copy(file, Path.Combine(photos, Path.GetFileName(file)));
        });
        var world = await MadeUp.Open(Path.Combine(root, "data"));
        var catalog = world.Catalog;
        var sent = new List<string>();   // what went to the real Recycle Bin, to take out again
        var windows = new List<Window>();
        try {
            await catalog.AddFolder(photos);
            await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0, 30000);
            string P(int i) => Path.Combine(photos, "사진 " + i.ToString("D5") + ".jpg");
            // A cover on the exact copy 20 and on the smaller copy 41.
            var c20 = await catalog.SaveCover(new CoverDraft { Path = P(20) });
            var c41 = await catalog.SaveCover(new CoverDraft { Path = P(41) });
            Check(c20.Cover != null && c41.Cover != null, "covers made for the copies 20 and 41");
            await MadeUp.Until(() => catalog.Jobs.Summary().Open == 0, 30000);

            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
            windows.Add(window);
            Place(window, 1280, 672);
            FolderWindows.Track(window);
            window.Show();
            await Settle(window);
            var search = catalog.Similar;
            search.Folders.Clear();
            search.AddFolder(photos);
            search.Start(quick: false);
            await MadeUp.Until(() => !search.Busy && !search.Grouping && window.Tiles.Tiles.Count > 0, 60000);
            await Settle(window, 300);
            Say($"      found: {search.Exact.Count} exact groups, {search.Near.Count} nearly-the-same groups");
            // A tag on the copy 20 (put on through its tile, as the tags window does).
            var f20 = Named(search, "사진 00020.jpg")!;
            int t20 = TileOf(window, f20);
            if (t20 >= 0) await catalog.SetTag([window.Tiles.Tiles[t20]], "검사 태그", true);
            Check(catalog.RecordsOf(f20) == (1, 1), $"the copy 20 has a cover and a tag ({catalog.RecordsOf(f20)})");

            async Task<bool> Gone(string path) => await MadeUp.Until(() => !File.Exists(path), 15000);

            // 1) Delete on the page, nearly the same: first answered "cancel" (stays), then "send".
            search.ShowNear = true;
            search.ViewChanged();
            await MadeUp.Until(() => window.Tiles.Tiles.Any(t => t.Similar is { Group.Exact: false }), 5000);
            await Settle(window, 300);
            var f61 = Named(search, "사진 00061.jpg")!;
            for (int round = 0; round < 2; round++) {
                window.Tiles.SelectOnly([TileOf(window, f61)]);
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, Source = window });
                var ask = await Asked<AskWindow>(window);
                if (!Check(ask != null, $"Delete on a nearly-the-same photo asks first: {(ask == null ? "no question" : Words(ask))}")) break;
                if (round == 0) {
                    Press(Cancel(ask!)!);
                    await Task.Delay(800);
                    Check(File.Exists(f61.Path), "answered “cancel”, the photo stays");
                } else {
                    Press(MainOf(ask!)!);
                    bool gone = await Gone(f61.Path);
                    if (gone) sent.Add(f61.Path);
                    await MadeUp.Until(() => !search.Working, 10000);
                    Check(gone && !search.Files.Contains(f61), "answered “send”, it went to the Windows Recycle Bin and left the groups");
                }
            }

            // 2) [Keep only this, tidy the copies…] on 19: its copy 20 hands over its cover and tag, then goes.
            search.ShowNear = false;
            search.ViewChanged();
            await MadeUp.Until(() => window.Tiles.Tiles.Any(t => t.Similar is { Group.Exact: true }), 5000);
            await Settle(window, 300);
            var f19 = Named(search, "사진 00019.jpg")!;
            int t19 = TileOf(window, f19);
            var keepOnly = t19 < 0 ? null : window.SimilarEntriesForChecks(window.Tiles.Tiles[t19]).FirstOrDefault(e => e.Label == SimilarTexts.KeepOnly.Now);
            if (Check(keepOnly?.Run != null, "the right-click menu of an exact copy has [Keep only this, tidy the copies…]")) {
                keepOnly!.Run!();
                var ask = await Asked<AskWindow>(window);
                if (Check(ask != null, $"it asks first: {(ask == null ? "no question" : Words(ask))}")) {
                    Press(MainOf(ask!)!);
                    bool gone = await Gone(f20.Path);
                    if (gone) sent.Add(f20.Path);
                    await MadeUp.Until(() => !search.Working, 10000);
                    Check(gone && File.Exists(f19.Path) && catalog.RecordsOf(f19) == (1, 1),
                        $"the copy went to the Windows Recycle Bin and its cover and tag are now on the one that stays ({catalog.RecordsOf(f19)})");
                }
            }

            // 3) The compare window, nearly the same: 41 (with a cover) loses; asked about its cover, "move it".
            var f41 = Named(search, "사진 00041.jpg")!;
            var nearGroup = search.Near.FirstOrDefault(g => g.Files.Contains(f41));
            if (Check(nearGroup != null && nearGroup.Keep != null && nearGroup.Keep != f41, "41 is in a nearly-the-same group whose suggested photo is another")) {
                var keep = nearGroup!.Keep!;
                var compare = SimilarCompareWindow.Open(window, catalog, nearGroup, f41, keep);
                windows.Add(compare);
                Place(compare, 1280, 672);
                await MadeUp.Until(() => compare.ReadyForChecks, 8000);
                await Settle(compare, 300);
                int keepSide = compare.SlotsForChecks[0] == keep ? 0 : 1;
                Check(compare.SlotsForChecks[1 - keepSide] == f41, "41 and the suggested photo side by side");
                compare.ChooseForChecks(keepSide);
                var ask = await Asked<ChoiceWindow>(compare);
                var move = ask == null ? null : Answer(ask, CompareTexts.MoveCovers.Now);
                if (Check(move != null, $"choosing the other asks what happens to 41's cover: {(ask == null ? "no question" : Words(ask))}")) {
                    Press(move!);
                    await Task.Delay(400);
                    bool stayed = File.Exists(f41.Path);
                    compare.Close();
                    await MadeUp.Until(() => SimilarCompareWindow.ChainForChecks.IsCompleted, 15000);
                    await SimilarCompareWindow.ChainForChecks;
                    bool gone = await Gone(f41.Path);
                    if (gone) sent.Add(f41.Path);
                    Check(stayed && gone && catalog.RecordsOf(keep).Covers == 1 && keep.HasCover,
                        $"41 stayed until the window closed, then went to the Windows Recycle Bin; its cover is now on “{keep.Name}” ({catalog.RecordsOf(keep)})");
                }
            }

            // 4) The compare window, exactly the same: number 1, then closing; the copy goes.
            await MadeUp.Until(() => !search.Working && !search.Grouping, 10000);
            var f79 = Named(search, "사진 00079.jpg");
            var exactGroup = search.Exact.FirstOrDefault(g => f79 != null && g.Files.Contains(f79));
            if (Check(exactGroup != null, "79 and its copy are an exact group")) {
                var tidy = SimilarCompareWindow.Open(window, catalog, exactGroup!, null, null);
                windows.Add(tidy);
                Place(tidy, 1138, 663);
                await MadeUp.Until(() => tidy.ReadyForChecks, 8000);
                await Settle(tidy, 300);
                var keeper = exactGroup!.Files[0];
                var copy = exactGroup.Files[1];
                tidy.PickForChecks(0);
                await Settle(tidy, 200);
                tidy.Close();
                await MadeUp.Until(() => SimilarCompareWindow.ChainForChecks.IsCompleted, 15000);
                await SimilarCompareWindow.ChainForChecks;
                bool gone = await Gone(copy.Path);
                if (gone) sent.Add(copy.Path);
                Check(gone && File.Exists(keeper.Path), $"number 1 kept “{keeper.Name}” in its folder; the copy went to the Windows Recycle Bin when the window closed");
            }

            // 5) [Tidy up…]: asked how ("automatically"), then asked to send; every exact group left keeps one.
            await MadeUp.Until(() => !search.Working && !search.Grouping, 10000);
            await Settle(window, 300);
            var copies = search.Exact.Where(g => g.Keep != null).SelectMany(g => g.Files.Where(f => f != g.Keep)).ToList();
            var keepers = search.Exact.Where(g => g.Keep != null).Select(g => g.Keep!).ToList();
            Press(window.SimilarTidyButton);
            var how = await Asked<ChoiceWindow>(window);
            var auto = how == null ? null : Answer(how, SimilarTexts.Automatically.Now);
            if (Check(auto != null && copies.Count > 0, $"[Tidy up…] asks how ({copies.Count} copies in {keepers.Count} groups): {(how == null ? "no question" : Words(how))}")) {
                Press(auto!);
                var ask = await Asked<AskWindow>(window);
                if (Check(ask != null, $"then asks to send: {(ask == null ? "no question" : Words(ask)[..Math.Min(160, Words(ask).Length)])}")) {
                    Press(MainOf(ask!)!);
                    bool all = true;
                    foreach (var f in copies) { bool gone = await Gone(f.Path); all &= gone; if (gone) sent.Add(f.Path); }
                    await MadeUp.Until(() => !search.Working, 10000);
                    Check(all && keepers.All(k => File.Exists(k.Path)) && search.Exact.Count == 0,
                        $"every copy went to the Windows Recycle Bin, every group kept its suggested photo ({search.Exact.Count} exact groups left)");
                }
            }
        } finally {
            foreach (var w in windows) { try { w.Close(); } catch (InvalidOperationException) { } }
            await MadeUp.Close(catalog, world.Library, world.Cache);
            int taken = await Task.Run(() => sent.Sum(FileWorkChecks.TakeOutOfBin));
            Check(taken == sent.Count, $"the {sent.Count} made-up files sent to the Windows Recycle Bin were taken out of it again ({taken})");
            MadeUp.Remove(root);
        }
    }

    /// <summary>The person's test files, read only, and a few made-up copies of them beside.</summary>
    public static async Task Real() {
        Say("== similar photos with the sample media files (read only) ==");
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean);
        AppState.UseForChecks(basic);
        if (TestMedia.RealFolder() is not { } real) { Say("      (no sample media folder: skipped)"); return; }
        string? ffmpeg = TestMedia.Ffmpeg();
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "similar-real-" + Guid.NewGuid().ToString("N")[..8]);
        string extra = Path.Combine(root, "사본");
        string heic = Path.Combine(real, "heic 테스트.heic"), big = Path.Combine(real, "High-Resolution Photo.jpg"), small = Path.Combine(real, "JPEG Sample.jpeg"), video = Path.Combine(real, "1.61 MB MP4 Sample.mp4");
        if (new[] { heic, big, small, video }.Where(f => !File.Exists(f)).Select(Path.GetFileName).ToList() is { Count: > 0 } missing) {
            Say("      (not in the sample media folder: " + string.Join(", ", missing) + ": skipped)");
            return;
        }
        string made = await Task.Run(() => {
            Directory.CreateDirectory(extra);
            var said = new List<string>();
            // The HEIC photo as a JPEG (by FFmpeg, its first picture): its fingerprint must come out nearly the same.
            if (ffmpeg != null && File.Exists(heic)) {
                var p = Process.Start(new ProcessStartInfo(ffmpeg, ["-v", "error", "-i", heic, "-frames:v", "1", "-q:v", "4", Path.Combine(extra, "heic 사본.jpg")]) { CreateNoWindow = true, UseShellExecute = false });
                p?.WaitForExit(30000);
                said.Add(File.Exists(Path.Combine(extra, "heic 사본.jpg")) ? "HEIC as JPEG" : "HEIC as JPEG FAILED");
            }
            // The big photo at half its size, saved again.
            if (File.Exists(big)) {
                using var picture = Pictures.Read(big);
                if (picture != null) {
                    using var half = picture.Resize(new SKImageInfo(picture.Width / 2, picture.Height / 2, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear));
                    Pictures.SaveJpeg(half, Path.Combine(extra, "큰 사진 절반.jpg"), 70);
                    said.Add($"half of a {picture.Width}×{picture.Height} photo");
                }
            }
            // Byte copies of a small photo and of a video.
            if (File.Exists(small)) { File.Copy(small, Path.Combine(extra, "JPEG 사본.jpeg")); said.Add("a JPEG copy"); }
            if (File.Exists(video)) { File.Copy(video, Path.Combine(extra, "영상 사본.mp4")); said.Add("a video copy"); }
            return string.Join(", ", said);
        });
        Say("      made beside: " + made);
        var world = await MadeUp.Open(Path.Combine(root, "data"));
        var catalog = world.Catalog;
        catalog.UseToolsForChecks(ffmpeg, TestMedia.Ffprobe());
        catalog.RecycleForChecks = _ => throw new IOException("nothing is sent in this check");
        var windows = new List<Window>();
        try {
            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Similar);
            windows.Add(window);
            Place(window, 1280, 672);
            FolderWindows.Track(window);
            window.Show();
            await Settle(window);
            var search = catalog.Similar;
            search.Folders.Clear();
            search.AddFolder(real);
            search.AddFolder(extra);
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            double t0 = LagWatch.Now;
            var clock = Stopwatch.StartNew();
            search.Start(quick: false);
            bool ended = await MadeUp.Until(() => !search.Busy && !search.Grouping, 300_000);
            await Settle(window, 300);
            var times = search.LastTimes;
            var lag = watch.Between(t0, LagWatch.Now);
            int pictures = search.Files.Count(f => f.IsPicture), videos = search.Files.Count - pictures, moving = search.Files.Count(f => f.Kind == MediaKind.Animation);
            Check(ended, $"found in {clock.Elapsed.TotalSeconds:F1} s (listing {times.ListMs:F0} ms, exact copies {times.ExactMs:F0} ms, pictures {times.ReadMs / 1000:F1} s): " +
                $"{pictures} pictures ({moving} moving) and {videos} videos, {search.Exact.Count} exact and {search.Near.Count} nearly-the-same groups, {search.Failed} unread; {lag}");
            foreach (var f in search.Files.Where(f => f.Failed)) Say("      unread: " + f.Name);
            foreach (var g in search.Exact.Concat(search.Near)) Say($"      {(g.Exact ? "exact" : "near")}: " + string.Join(" | ", g.Files.Select(f => f.Name + (f == g.Keep ? " ★" : ""))));
            foreach (var f in search.Files.Where(f => f.Name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)))
                Say($"      {f.Name}: {f.Kind}");

            bool Together(string a, string b, bool exact) => (exact ? search.Exact : search.Near).Any(g => g.Files.Any(f => f.Name == a) && g.Files.Any(f => f.Name == b));
            var heicFile = search.Files.FirstOrDefault(f => f.Name == "heic 테스트.heic");
            Check(heicFile is { HasHash: true, Failed: false } && Together("heic 테스트.heic", "heic 사본.jpg", false),
                $"the HEIC photo got a fingerprint through FFmpeg and is grouped with its JPEG ({(heicFile == null ? "not listed" : $"{heicFile.Width}×{heicFile.Height}, fingerprint {heicFile.HasHash}")})");
            Check(Together("High-Resolution Photo.jpg", "큰 사진 절반.jpg", false), "the big photo and its half-size copy are nearly the same");
            Check(Together("JPEG Sample.jpeg", "JPEG 사본.jpeg", true), "the JPEG and its byte copy are exactly the same");
            Check(Together("1.61 MB MP4 Sample.mp4", "영상 사본.mp4", true), "the video and its byte copy are exactly the same");
            var gif = search.Files.FirstOrDefault(f => f.Name == "GIF Sample.gif");
            Check(gif is { Kind: MediaKind.Animation }, $"a moving GIF counts as moving ({gif?.Kind})");

            // The compare window with the big real photo and with the HEIC one.
            foreach (string name in new[] { "High-Resolution Photo.jpg", "heic 테스트.heic" }) {
                var group = search.Near.FirstOrDefault(g => g.Files.Any(f => f.Name == name));
                if (group == null) continue;
                double from = LagWatch.Now;
                var open = Stopwatch.StartNew();
                var compare = SimilarCompareWindow.Open(window, catalog, group, null, null);
                windows.Add(compare);
                Place(compare, 1280, 672);
                bool ready = await MadeUp.Until(() => compare.ReadyForChecks, 15000);
                long readyMs = open.ElapsedMilliseconds;
                await Settle(compare, 400);
                var shown = compare.PicturesForChecks;
                Check(ready && shown.All(s => s.Width > 0), $"the compare window shows “{name}” and its copy: pictures {string.Join(" and ", shown.Select(s => $"{s.Width}×{s.Height}"))} " +
                    $"in {readyMs} ms; {watch.Between(from, LagWatch.Now)}");
                await Snap(compare, "similar-real-" + (name.EndsWith(".heic") ? "heic" : "big"));
                compare.Close();
                await Settle(window, 600);
            }
        } finally {
            foreach (var w in windows) { try { w.Close(); } catch (InvalidOperationException) { } }
            await MadeUp.Close(catalog, world.Library, world.Cache);
            MadeUp.Remove(root);
        }
    }
}
