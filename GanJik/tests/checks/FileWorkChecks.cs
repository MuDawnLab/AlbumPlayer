using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Step 5 in the program as it is shipped (compiled ahead of time): files really move, copy, get another name and
/// go to the Windows Recycle Bin; the Windows clipboard takes and gives lists of files; File Explorer's own menu is
/// built; the list of files a drag hands to Windows can be read by Windows. Only made-up files in a temporary
/// folder are used. The one file sent to the real Recycle Bin is taken out of it again.
/// And, with a sleeping drive played by a delay: beginning a drag, right-clicking and sending an original to the
/// Recycle Bin keep nothing on screen waiting.
/// </summary>
public static class FileWorkChecks {
    static string Temp(string name) => Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", name + "-" + Guid.NewGuid().ToString("N")[..10]);

    static string Make(string folder, string name, int bytes, int seed) {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        var content = new byte[bytes];
        new Random(seed).NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    static bool SameBytes(string a, string b) => File.Exists(a) && File.Exists(b) && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    // Takes a file this check sent to the Recycle Bin out of it again (only that file: found by where it came from).
    internal static int TakeOutOfBin(string originalPath) {
        string? letter = VolumeTable.LetterOf(originalPath);
        string? sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (letter == null || sid == null) return 0;
        string bin = letter + @":\$Recycle.Bin\" + sid;
        if (!Directory.Exists(bin)) return 0;
        byte[] wanted = System.Text.Encoding.Unicode.GetBytes(originalPath);
        int removed = 0;
        foreach (string info in Directory.GetFiles(bin, "$I*")) {
            try {
                if (new FileInfo(info).Length > 4096 || File.ReadAllBytes(info).AsSpan().IndexOf(wanted) < 0) continue;
                string file = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
                if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
                File.SetAttributes(info, FileAttributes.Normal);
                File.Delete(info);
                removed++;
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    public static async Task Files() {
        Say("== file work, compiled ahead of time: moving, the Recycle Bin, the clipboard, Explorer's menu ==");
        string data = Temp("data"), root = Temp("files");
        string from = Path.Combine(root, "보낼 곳"), to = Path.Combine(root, "받을 곳");
        var world = await MadeUp.Open(data);
        var catalog = world.Catalog;
        try {
            var (dog, cat, big) = await Task.Run(() => {
                Directory.CreateDirectory(to);
                return (Make(from, "강아지 1.jpg", 30_000, 1), Make(from, "고양이 2.png", 20_000, 2), Make(from, "산책 영상.mp4", 9_500_000, 3));
            });
            var engine = catalog.Files;
            if (!Check(engine != null, "the file queue is there")) return;

            // Moving inside a drive, and putting it back.
            var moved = await engine!.Enqueue(new TransferRequest { Items = [new TransferItem { From = dog, TargetFolder = to }, new TransferItem { From = cat, TargetFolder = to }] });
            await MadeUp.Until(() => !engine.Busy, 30000);
            bool there = await Task.Run(() => File.Exists(Path.Combine(to, "강아지 1.jpg")) && File.Exists(Path.Combine(to, "고양이 2.png")) && !File.Exists(dog) && !File.Exists(cat));
            Check(there && moved.Batch?.Count(FileOutcome.Moved) == 2, "two files moved to another folder (" + moved.Batch?.State + ", rejected " + moved.Rejected.Count + ")");

            // Copying: 4 MB at a time under a hidden name, then compared with the original byte by byte.
            var clock = Stopwatch.StartNew();
            var copied = await engine.Enqueue(new TransferRequest { Items = [new TransferItem { From = big, TargetFolder = to }], Copy = true, Verify = true });
            await MadeUp.Until(() => !engine.Busy, 60000);
            bool same = await Task.Run(() => SameBytes(big, Path.Combine(to, "산책 영상.mp4")) && Directory.GetFiles(to, FileCopier.TempPrefix + "*").Length == 0);
            Check(same && copied.Batch?.Count(FileOutcome.Copied) == 1, $"a 9.5 MB file was copied and checked against its original in {clock.ElapsedMilliseconds} ms, nothing half-copied left");

            // A new name, and the old one back.
            string named = await engine.RenameFile(big, "새 이름.mp4");
            bool renamed = await Task.Run(() => File.Exists(named) && !File.Exists(big));
            await engine.UndoLast();
            Check(renamed && await Task.Run(() => File.Exists(big) && !File.Exists(named)), "a file got another name and, with undo, its old one back");

            var undone = await engine.UndoLast();
            await MadeUp.Until(() => !engine.Busy, 30000);
            Check(await Task.Run(() => File.Exists(dog) && File.Exists(cat) && !File.Exists(Path.Combine(to, "강아지 1.jpg"))) && undone?.Batch?.Count(FileOutcome.Moved) == 2,
                "undo put the two moved files back where they came from");

            // The real Windows Recycle Bin (Windows' own file operation, on a thread of the kind it asks for).
            string doomed = await Task.Run(() => Make(from, "간직 검사 " + Guid.NewGuid().ToString("N")[..8] + ".txt", 1200, 4));
            clock.Restart();
            var report = await catalog.RecycleOriginals([doomed]);
            long binMs = clock.ElapsedMilliseconds;
            bool gone = await Task.Run(() => !File.Exists(doomed));
            Check(report is { Recycled.Count: 1 } && gone, $"a made-up file went to the Windows Recycle Bin in {binMs} ms" + (report is { Failed.Count: > 0 } ? " (" + report.Failed[0] + ")" : ""));
            int tidied = await Task.Run(() => TakeOutOfBin(doomed));
            Check(tidied >= 1, "and was taken out of the Recycle Bin again (" + tidied + ")");

            // The Windows clipboard. What the person had on it (text or files) is put back afterwards.
            string clipboardSays = await Task.Run(() => {
                var hadFiles = FileClipboard.ReadFiles();
                string? hadText = FileClipboard.ReadText();
                try {
                    string[] paths = [dog, cat];
                    if (!FileClipboard.SetFiles(paths, cut: true)) return "the clipboard could not be had";
                    var cut = FileClipboard.ReadFiles();
                    if (cut == null || !cut.Value.Paths.SequenceEqual(paths) || !cut.Value.Cut) return "files that were cut did not come back as cut";
                    if (!FileClipboard.SetFiles(paths, cut: false, text: "\"" + dog + "\"")) return "the clipboard could not be had the second time";
                    var copy = FileClipboard.ReadFiles();
                    if (copy == null || !copy.Value.Paths.SequenceEqual(paths) || copy.Value.Cut) return "files that were copied did not come back as copied";
                    if (FileClipboard.ReadText() != "\"" + dog + "\"") return "the path that went along as text did not come back";
                    FileClipboard.Clear();
                    if (FileClipboard.HasFiles()) return "the clipboard still has files after it was emptied";
                    return "";
                } finally {
                    if (hadFiles != null) FileClipboard.SetFiles(hadFiles.Value.Paths, hadFiles.Value.Cut, hadText);
                    else if (hadText != null) FileClipboard.SetText(hadText);
                }
            });
            Check(clipboardSays.Length == 0, "files go on the Windows clipboard cut or copied, with a path as text, and come back the same" + (clipboardSays.Length > 0 ? ": " + clipboardSays : ""));

            // File Explorer's own menu, built on its own thread, without the lines GanJik does itself.
            var leaveOut = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "delete", "rename", "cut", "copy", "paste" };
            var menu = await AlbumPlayer.Windows.Shell.ExplorerMenu.Open([dog, cat], null, 0, false, leaveOut);
            int rows = menu?.Rows.Count ?? 0, under = menu?.Rows.Count(r => r.Under != null) ?? 0;
            bool noneOfOurs = menu != null && !menu.Rows.Any(r => leaveOut.Contains(r.Verb));
            Check(menu != null && rows >= 2 && noneOfOurs, $"File Explorer's menu for two files: {rows} lines ({under} with more under them) in {menu?.BuiltMs:F0} ms, none of the lines GanJik does itself");
            if (menu != null) Say("      " + string.Join(" | ", menu.Rows.Take(12).Select(r => r.IsDivider ? "—" : r.Label + (r.Under != null ? " ▸" + r.Under.Count : ""))));
            menu?.Close();
            var page = await AlbumPlayer.Windows.Shell.ExplorerMenu.Open([], from, 0);
            Check(page != null && page.Rows.Count >= 2, $"File Explorer's menu for a folder's empty space: {page?.Rows.Count ?? 0} lines in {page?.BuiltMs:F0} ms");
            page?.Close();

            // The list of files a drag hands to Windows: Windows itself reads it (through the same door it uses in a drag).
            string[] carried = [dog, cat, big];
            var files = new OleDrag.FileData(carried);
            byte[]? read = OleDrag.FilesOf(files);
            int asked = OleDrag.AskedByWindows(files);
            Check(read != null && read.AsSpan().SequenceEqual(FileClipboard.DropList(carried)) && asked > 0,
                $"the files of a drag can be read back as Windows reads them ({read?.Length ?? 0} bytes; Windows asked {asked} times)");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            await MadeUp.Close(catalog, world.Library, world.Cache);
            await Task.Run(() => { foreach (string folder in new[] { root, data }) try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } });
        }
    }

    public static async Task Sleeping() {
        Say("== file work while the drive sleeps: nothing on screen waits ==");
        string data = Temp("data"), bin = Temp("bin");
        string photos = await Task.Run(() => { Directory.CreateDirectory(bin); return MadeUp.PhotoFolder("끌기 시험", 24, 0); });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var world = await MadeUp.Open(data);
        var catalog = world.Catalog;
        var pretend = new FileClipboard.Pretend();
        FileClipboard.ForChecks = pretend;
        FolderWindow? window = null;
        try {
            window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(photos));
            Place(window, 1138, 663);
            FolderWindows.Track(window);
            window.Show();
            await MadeUp.Until(() => window.Tiles.IsSettled, 60000);
            var tiles = window.Tiles.Tiles;
            if (!Check(tiles.Count >= 12, "the folder shows its " + tiles.Count + " made-up photos")) return;
            catalog.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)));
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            await Task.Delay(300);

            // 0. The first menu of a run costs more than the ones after it, so the program opens one ahead a moment
            // after its first screen, with the lines a right click would show. Nobody may see it (it is far outside
            // every monitor all the time it is up), it takes neither the keyboard nor the front, and making it
            // holds the screen thread less than 50 ms at a time.
            MenuFrame.ResetForChecks();
            {
            nint aheadWindow = 0;
            bool aheadOnAMonitor = false, aheadUnseen = true;
            string aheadPlace = "";
            void LookAtAhead() {
                if (aheadWindow == 0 || !WindowTools.IsShownToWindows(aheadWindow)) return;
                var rect = WindowTools.WindowRect(aheadWindow);
                aheadOnAMonitor |= Monitors.All().Any(m => rect.Left < m.Monitor.Right && rect.Right > m.Monitor.Left && rect.Top < m.Monitor.Bottom && rect.Bottom > m.Monitor.Top);
                aheadUnseen &= NoFocusHook.Installed ? NoFocusHook.IsHidden(aheadWindow) : WindowTools.IsUnseen(aheadWindow);
                if (aheadPlace.Length == 0) aheadPlace = rect.ToString();
            }
            MenuFrame.AheadShownForChecks = handle => { aheadWindow = handle; LookAtAhead(); };
            nint frontBefore = WindowTools.Foreground();
            var focusBefore = window.FocusManager?.GetFocusedElement();
            double aheadFrom = LagWatch.Now;
            var aheadClock = Stopwatch.StartNew();
            MenuFrame.OpenOneAhead(window.Tiles, window.LinesForAhead());
            double aheadMs = aheadClock.Elapsed.TotalMilliseconds;
            while (!MenuFrame.AheadDoneForChecks && aheadClock.ElapsedMilliseconds < 3000) { LookAtAhead(); await Task.Delay(1); }
            double aheadGoneMs = aheadClock.Elapsed.TotalMilliseconds;
            await Frames(window, 2);
            await Task.Delay(100);
            var aheadLag = watch.Between(aheadFrom, LagWatch.Now);
            Check(aheadWindow != 0 && MenuFrame.AheadDoneForChecks && !aheadOnAMonitor && aheadUnseen
                    && WindowTools.Foreground() == frontBefore && ReferenceEquals(window.FocusManager?.GetFocusedElement(), focusBefore),
                $"a menu opened ahead: made in {aheadMs:F1} ms, closed again after {aheadGoneMs:F0} ms; its window was at {aheadPlace} (ever on a monitor: {aheadOnAMonitor}; unseen all the time: {aheadUnseen}); " +
                $"the keyboard and the front stayed where they were; {aheadLag}");
            }
            await Task.Delay(300);

            // The drive falls asleep: from here on every read of an original takes five seconds.
            SlowDiskSim.Set(MadeUp.Root, 5000);

            // 1. Beginning a drag: the paths in memory are handed over; the drive is not asked anything.
            IReadOnlyList<string>? dragged = null;
            double buildMs = 0;
            FolderWindow.DragForChecks = paths => {
                long start = Stopwatch.GetTimestamp();
                var list = new OleDrag.FileData(paths);
                buildMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                GC.KeepAlive(list);
                dragged = paths;
            };
            tiles = window.Tiles.Tiles;
            window.Tiles.SelectForChecks(0, 1, 2, 3, 4, 5);
            int touched = SlowDiskSim.Touched;
            double t0 = LagWatch.Now;
            var clock = Stopwatch.StartNew();
            window.Tiles.DragForChecks(tiles[2]);
            double dragMs = clock.Elapsed.TotalMilliseconds;
            await Frames(window, 2);
            var dragLag = watch.Between(t0, LagWatch.Now);
            Check(dragged?.Count == 6 && SlowDiskSim.Touched == touched,
                $"dragging {dragged?.Count ?? 0} files begins in {dragMs:F2} ms (the list for Windows built in {buildMs:F2} ms), the sleeping drive was read {SlowDiskSim.Touched - touched} times; {dragLag}");

            // 2. Ctrl+C: the same paths go to the clipboard, behind.
            t0 = LagWatch.Now;
            clock.Restart();
            window.FileKeyForChecks(Avalonia.Input.Key.C, control: true);
            double copyMs = clock.Elapsed.TotalMilliseconds;
            await MadeUp.Until(() => pretend.Paths != null, 3000);
            await Frames(window, 4);
            await Task.Delay(120);
            var copyLag = watch.Between(t0, LagWatch.Now);
            Check(pretend.Paths?.Count == 6 && SlowDiskSim.Touched == touched, $"Ctrl+C on six files returns in {copyMs:F2} ms with no read of the sleeping drive; {copyLag}");

            // 3. Right click: our own lines are on screen at once; File Explorer's part joins when Windows has built it,
            // a few lines a turn. The first right click of the run counts like every other (a menu was opened ahead).
            var menuTimes = new List<(double Made, double Opened, double Shown, double Joined, int Ours, int All, LagWatch.Report Lag, LagWatch.Report Opening, LagWatch.Report Joining)>();
            string menuPlace = "";
            for (int round = 0; round < 4; round++) {
                window.Tiles.SelectForChecks(1 + round);
                t0 = LagWatch.Now;
                clock.Restart();
                window.MenuForChecks(tiles[1 + round]);
                double menuMs = clock.Elapsed.TotalMilliseconds;
                var menu = MenuFrame.LastForChecks;
                int ours = menu?.Items.Count ?? 0;
                await Frames(window, 2);
                double shownAt = LagWatch.Now - t0;
                if (round == 0 && menu != null && TopLevel.GetTopLevel(menu) is { } popup)
                    menuPlace = $"the menu's window is at {WindowTools.WindowRect(Handle(popup))}; the tiles are at {window.Tiles.PointToScreen(default)}, {window.Tiles.Bounds.Width * window.RenderScaling:F0}x{window.Tiles.Bounds.Height * window.RenderScaling:F0} px";
                double joinedAt = -1;
                for (int i = 0; i < 400 && joinedAt < 0; i++) {
                    await Task.Delay(10);
                    // (The "loading" line gives way to Explorer's lines, or goes after three seconds; the lines are all in.)
                    if (menu != null && MenuFrame.FillingForChecks == 0 && menu.Items.OfType<MenuItem>().All(item => item.IsEnabled || item.Header as string != FolderTexts.MoreLoading.Now)) joinedAt = LagWatch.Now - t0;
                }
                await Frames(window, 2);
                double end = LagWatch.Now;
                if (round == 3 && menu != null && TopLevel.GetTopLevel(menu) is { } joined) await Snap(joined, "files-menu-joined");
                // (When the screen stood still too long, where in the round: for whoever looks into it.)
                if (watch.Between(t0, end).Over50 > 0)
                    Say($"      right click {round + 1}: File Explorer's lines began to go in at {MenuFrame.LastArrivedAtForChecks - t0:F0} ms; stalls over 16 ms: " +
                        string.Join(", ", watch.Stalls(t0, end, 16).Select(s => $"{s.WaitMs:F0} ms at {s.StartMs - t0:F0}")));
                menuTimes.Add((menuMs, MenuFrame.LastOpenMsForChecks, shownAt, joinedAt, ours, menu?.Items.Count ?? 0, watch.Between(t0, end), watch.Between(t0, t0 + shownAt), watch.Between(t0 + shownAt, end)));
                menu?.Close();
                await Frames(window, 2);
                await Task.Delay(500);
            }
            var firstMenu = menuTimes[0];
            Say($"      the first right click of the run: our {firstMenu.Ours} lines made in {firstMenu.Made:F1} ms (the menu's window opened in {firstMenu.Opened:F1} of them), drawn by {firstMenu.Shown:F0} ms, File Explorer's part after {firstMenu.Joined:F0} ms ({firstMenu.All} lines then); {firstMenu.Lag}");
            Say("      " + menuPlace);
            Check(menuTimes.All(m => m.Ours >= 8),
                "right click, four times from the first of the run: our lines made in " + string.Join(", ", menuTimes.Select(m => m.Made.ToString("F1"))) + " ms (opening the menu's window " + string.Join(", ", menuTimes.Select(m => m.Opened.ToString("F1")))
                + "), drawn by " + string.Join(", ", menuTimes.Select(m => m.Shown.ToString("F0"))) + " ms, File Explorer's part after " + string.Join(", ", menuTimes.Select(m => m.Joined.ToString("F0")))
                + " ms; longest stall while it opened " + string.Join(", ", menuTimes.Select(m => m.Opening.LongestMs.ToString("F0"))) + " ms, while File Explorer's lines went in " + string.Join(", ", menuTimes.Select(m => m.Joining.LongestMs.ToString("F0"))) + " ms");

            // 4. Delete: the tile leaves the page at once; the file goes to the bin behind, where the drive is waited for.
            string victim = tiles[7].Path;
            window.Tiles.SelectForChecks(7);
            touched = SlowDiskSim.Touched;
            t0 = LagWatch.Now;
            clock.Restart();
            window.DeleteForChecks(null);
            double deleteMs = clock.Elapsed.TotalMilliseconds;
            // (The page is made again without the tile within a frame or two; how long that took is told.)
            bool leftAtOnce = await MadeUp.Until(() => window.Tiles.Tiles.All(t => t.Path != victim), 100);
            double leftAt = LagWatch.Now - t0;
            await Frames(window, 2);
            await MadeUp.Until(() => !catalog.AnyGoing, 60000);
            double binAt = LagWatch.Now - t0;
            await Frames(window, 2);
            var deleteLag = watch.Between(t0, LagWatch.Now);
            bool inBin = await Task.Run(() => File.Exists(Path.Combine(bin, Path.GetFileName(victim))) && !File.Exists(victim));
            Check(leftAtOnce && inBin && SlowDiskSim.Touched > touched,
                $"Delete: the call returned in {deleteMs:F2} ms, the tile had left the page by {leftAt:F0} ms, the file was in the bin after {binAt:F0} ms " +
                $"({SlowDiskSim.Touched - touched} reads waited for the sleeping drive, none of them on screen); {deleteLag}");
            Check(window.Tiles.Tiles.All(t => t.Path != victim), "and the tile stays away once the file is in the bin");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            SlowDiskSim.Set(null, 0);
            FileClipboard.ForChecks = null;
            FolderWindow.DragForChecks = null;
            MenuFrame.AheadShownForChecks = null;
            window?.Close();
            FolderWindows.ResetForChecks();
            await MadeUp.Close(catalog, world.Library, world.Cache);
            await Task.Run(() => { foreach (string folder in new[] { bin, data }) try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } });
        }
    }
}
