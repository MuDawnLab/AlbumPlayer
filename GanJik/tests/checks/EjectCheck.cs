using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Taking a drive out, with Windows' part played by the check: no real device is ever asked to go (the real call is
/// not allowed outside the program itself, which is checked first). The drive letter the made-up files are on plays
/// the drive: while "Windows" is asked, nothing of the program may have a file or a folder of it open.
/// </summary>
public static class EjectCheck {
    static Task<bool> Until(Func<bool> done, int ms = 10000) => MadeUp.Until(done, ms);

    // Nobody has the file open: it can be had alone.
    static bool Free(string path) {
        try { using var alone = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return true; } catch (IOException) { return false; }
    }

    public static async Task Run() {
        Say("== taking a drive out (Windows is played by the check) ==");
        Check(!DriveDevices.RealEjectAllowed, "the real call is not allowed here");
        bool refused = await Task.Run(() => { try { DriveDevices.Eject(new DriveDevice { Id = "none", Letters = ["?"] }); return false; } catch (InvalidOperationException) { return true; } });
        Check(refused, "asking for it anyway ends before Windows is asked");
        // Reading is allowed, and shows what this PC has: letters, and nothing Windows runs from.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var real = await Task.Run(DriveDevices.Read);
        Say($"      this PC's devices that can be taken out, read in {clock.ElapsedMilliseconds} ms: " + string.Join(" | ", real.Select(d => string.Join(",", d.Letters.Select(l => l + ":")))));
        Say("      how they are connected: " + string.Join(" | ", real.Select(d => d.Letters[0] + ": " + d.Speed)));
        Check(real.All(d => !d.Letters.Contains("C")), "C: is not among them");

        var videos = await Task.Run(TestMedia.Videos);
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "eject-" + Guid.NewGuid().ToString("N")[..10]);
        string data = Path.Combine(root, "data"), media = Path.Combine(root, "외장하드인 척");
        var files = await Task.Run(() => {
            Directory.CreateDirectory(media);
            var list = new List<string>();
            for (int i = 1; i <= 3; i++) { string f = Path.Combine(media, $"영상 {i}.mp4"); File.Copy(videos[i % 2], f); list.Add(f); }
            return list;
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        string letter = media[..1].ToUpperInvariant();
        catalog.DriveLetters = () => [];
        FolderWindow? folder = null;
        try {
            var device = new DriveDevice { Id = "USB\\MADE&UP", Letters = [letter] };
            catalog.ReadDevices = () => [device];
            folder = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(media));
            folder.Show();
            await Settle(folder, 600);
            var items = files.Select(f => new ViewerItem(f, Path.GetFileName(f), FileKinds.Of(f), new FileInfo(f).Length)).ToList();
            var viewer = ViewerWindows.Open(catalog, items, 1, folder)!;
            Harness.Place(viewer, 1000, 600);
            await Until(() => viewer.Status is { Showing: true, Index: 1 } s && s.PositionMs > 400);
            bool heldBefore = await Task.Run(() => !Free(files[1]));

            // ----- Windows refuses: everything was let go while it was asked, and comes back -----
            int asked = 0;
            bool freeWhenAsked = true, movable = true;
            void Look() {
                freeWhenAsked &= Free(files[1]);
                // A folder that is watched can't be given another name.
                try { Directory.Move(media, media + "-x"); Directory.Move(media + "-x", media); } catch (IOException) { movable = false; }
            }
            double at = 0;
            catalog.EjectDevice = _ => { asked++; Look(); return EjectAnswer.InUse; };
            at = viewer.Status.PositionMs;
            var state = await catalog.Eject(device);
            Check(heldBefore && freeWhenAsked && movable && asked == 3, $"the video was open ({heldBefore}); each of the {asked} times Windows was asked nothing had it open ({freeWhenAsked}) and the folder was not watched ({movable})");
            Check(state.Phase == EjectPhase.Failed && state.Why == DriveTexts.EjectInUse.Now, "refused, it is said why and nothing is forced: " + state.Why);
            bool back = await Until(() => viewer.Status is { Showing: true, Index: 1 } s && s.PositionMs > 0);
            Check(back && Math.Abs(viewer.Status.PositionMs - at) < 4000, $"the video is on again where it was ({at:F0} → {viewer.Status.PositionMs:F0} ms)");
            // The watching goes on: a new file shows by itself.
            await Task.Delay(400);
            File.Copy(videos[0], Path.Combine(media, "새 영상.mp4"));
            Check(await Until(() => folder.View.Result.Tiles.Any(t => t.Name == "새 영상.mp4")), "a file that comes to the folder afterwards shows by itself");

            // ----- a window that may hold unsaved work: Windows is not asked at all -----
            asked = 0;
            using (catalog.Guard.Take(files[0], 0, "check")) state = await catalog.Eject(device);
            Check(state.Phase == EjectPhase.Failed && state.Why == DriveTexts.EjectMaking.Now && asked == 0 && viewer.Status.Showing, "while a thumbnail is being made from it, Windows is not asked and the video plays on");

            // ----- files are being sent: Windows is not asked -----
            string big = Path.Combine(root, "큰 파일.bin"), to = Path.Combine(root, "받을 곳");
            await Task.Run(() => { Directory.CreateDirectory(to); using var made = new FileStream(big, FileMode.Create); made.SetLength(1L << 30); });
            var sent = await catalog.Files!.Enqueue(new AlbumPlayer.Files.TransferRequest { Items = [new AlbumPlayer.Files.TransferItem { From = big, TargetFolder = to }], Copy = true });
            bool sending = sent.Batch is { State: AlbumPlayer.Files.BatchState.Waiting or AlbumPlayer.Files.BatchState.Running };
            state = await catalog.Eject(device);
            Check(sending && state.Phase == EjectPhase.Failed && state.Why == DriveTexts.EjectSending.Now && asked == 0, $"while a file is being copied ({sending}) Windows is not asked: {state.Why}");
            if (sent.Batch is { } batch) catalog.Files.Cancel(batch);
            await Until(() => !catalog.Files.Busy, 30000);

            // ----- Windows says yes -----
            freeWhenAsked = movable = true;
            catalog.EjectDevice = _ => { asked++; Look(); return EjectAnswer.Done; };
            var ended = viewer.Engine!.Ended;
            state = await catalog.Eject(device);
            Check(asked == 1 && state.Phase == EjectPhase.Done && freeWhenAsked && movable, "Windows said yes: it is done, and only then");
            await Task.WhenAny(ended, Task.Delay(5000));
            Check(await Until(() => ViewerWindows.Open_.Count == 0), "the large view of its file is closed");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            foreach (var open in ViewerWindows.Open_.ToArray()) { var ending = open.Engine?.Ended; open.Close(); if (ending != null) await Task.WhenAny(ending, Task.Delay(4000)); }
            folder?.Close();
            await Pictures(catalog);
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }

    // The tree with two drives and the list, to look at (made-up drives).
    static async Task Pictures(Catalog catalog) {
        const long GB = 1L << 30;
        var one = new MountedVolume { Letter = "Q", Serial = 1, TotalBytes = 1863 * GB, FreeBytes = 812 * GB, FileSystem = "NTFS", Label = "WD", Kind = DriveKind.Fixed };
        var two = new MountedVolume { Letter = "R", Serial = 2, TotalBytes = 3726 * GB, FreeBytes = 120 * GB, FileSystem = "NTFS", Label = "ADATA SLIM", Kind = DriveKind.Fixed };
        var three = new MountedVolume { Letter = "S", Serial = 3, TotalBytes = 465 * GB, FreeBytes = 60 * GB, FileSystem = "NTFS", Label = "여행", Kind = DriveKind.Fixed };
        var plugged = new List<MountedVolume> { one, two, three };
        catalog.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
        catalog.ReadDrives = answered => { foreach (var d in plugged) answered(d); return Task.CompletedTask; };
        catalog.ReadDrive = l => plugged.FirstOrDefault(d => d.Letter == l);
        catalog.ReadFolder = (path, _, _) => MadeUp.BigListing(path, 0);
        string Sign() => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        catalog.DriveSignature = Sign;
        foreach (string f in new[] { @"Q:\강아지 사진", @"Q:\여행", @"R:\영상", @"S:\2024 봄" }) await catalog.AddFolder(f);
        string was = Sign();
        plugged.Remove(three);
        await catalog.CheckChangedForChecks(was, Sign());
        var a = new DriveDevice { Id = "A", Letters = ["Q"], Speed = ConnectionSpeed.Fast };
        var b = new DriveDevice { Id = "B", Letters = ["R"], Speed = ConnectionSpeed.Slow };
        var c = new DriveDevice { Id = "C", Letters = ["T", "U"] };
        catalog.ForgetEnded();
        catalog.ReadDevices = () => [a, b, c];
        catalog.EjectDevice = d => d.Id == "A" ? EjectAnswer.Done : EjectAnswer.InUse;
        foreach (var (w, h, percent) in new[] { (1280, 672, 100), (1138, 663, 100), (960, 672, 150) }) {
            AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.UiScale, percent));
            var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Everything);
            Harness.Place(window, w, h);
            window.Show();
            await Settle(window, 500);
            await Snap(window, $"drives-{w}x{h}-{percent}");
            window.Close();
        }
        var host = new Window { Width = 460, Height = 330 };
        var list = new EjectList(catalog) { Margin = new Thickness(12) };
        host.Content = list;
        host.Show();
        await Until(() => list.RowsForChecks.Count == 3);
        await Settle(host, 300);
        await Snap(host, "eject-list-before");
        catalog.StartGuide(b);
        await Settle(host, 200);
        await Snap(host, "eject-list-slow");
        catalog.EndGuide();
        await Task.WhenAll(catalog.Eject(a), catalog.Eject(b));
        await Settle(host, 300);
        await Snap(host, "eject-list-after");
        Check(list.RowsForChecks[0].Note == DriveTexts.Ejected.Now && list.RowsForChecks.Count == 3, "the list stays, and the line of the one taken out says it can be unplugged: " + string.Join(" / ", list.RowsForChecks.Select(r => r.Name + " = " + r.Note)) + " / " + string.Join(", ", catalog.Ejects));
        host.Close();
    }
}
