using System.Diagnostics;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Step 2b with the real Everything: GanJik asks it which folders hold photos and videos, and reads those folders.
/// Only made-up files in a folder of their own are looked for; what Everything says about the rest of the
/// computer passes through memory and is never printed or kept. No window is opened.
/// Skipped (and said so) when Everything is not running.
/// </summary>
public static class EverythingCheck {
    public static async Task Run() {
        Say("== Everything: asked for the folders that hold photos (made-up files only) ==");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "everything-" + Guid.NewGuid().ToString("N")[..8]);
        var expected = new List<string>();
        await Task.Run(() => {
            void Photo(string folder, string name) {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name), [1, 2, 3]);
            }
            Photo(Path.Combine(root, "여행 사진"), "바다 001.jpg");
            Photo(Path.Combine(root, "여행 사진"), "바다 002.png");
            Photo(Path.Combine(root, "여행 사진", "첫째 날", "아침"), "clip 1.mp4");
            Photo(Path.Combine(root, "memes"), "cat.gif");
            Photo(Path.Combine(root, "memes"), "cat 2.webp");
            Photo(Path.Combine(root, "숨긴 폴더"), "secret.jpg");
            new DirectoryInfo(Path.Combine(root, "숨긴 폴더")).Attributes |= FileAttributes.Hidden;
            Photo(Path.Combine(root, "code", "node_modules", "icons"), "icon.png");
            Directory.CreateDirectory(Path.Combine(root, "글만 있는 폴더"));
            File.WriteAllText(Path.Combine(root, "글만 있는 폴더", "notes.txt"), "x");
        });
        expected.Add(Path.Combine(root, "여행 사진"));
        expected.Add(Path.Combine(root, "여행 사진", "첫째 날", "아침"));
        expected.Add(Path.Combine(root, "memes"));
        expected.Sort(StringComparer.OrdinalIgnoreCase);
        try {
            var settings = await Task.Run(EverythingSettings.Read);
            bool answers = await Task.Run(() => { using var client = EverythingClient.Open(); return client != null; });
            if (!answers) {
                Say("      Everything is not running here: nothing to check (GanJik then looks through the folders itself).");
                return;
            }
            Check(settings != null, "Everything's own settings were found and read");
            if (settings != null)
                Say($"      as it is set up it can be trusted for GanJik's usual look: {settings.Usable(wantHidden: false, skipSystem: true)}; folders it leaves out: {settings.ExcludedFolders.Count}");
            int drive = char.ToUpperInvariant(root[0]) - 'A';
            bool indexed = await Task.Run(() => { using var client = EverythingClient.Open(); return client != null && client.DriveIndexed(drive); });
            Check(indexed, $"Everything reads drive {root[0]}: whole (NTFS, in its index)");

            // Everything follows the disk within a moment: asked until it has seen the new files (15 s at most).
            List<FolderListing> found = new();
            var progress = new ScanProgress();
            var clock = Stopwatch.StartNew();
            double lastMs = 0;
            while (clock.ElapsedMilliseconds < 15000) {
                progress = new ScanProgress();
                var one = Stopwatch.StartNew();
                var request = new ScanRequest { Roots = [root], AskEverything = true };
                found = await Task.Run(() => ComputerScan.Run(request, progress, CancellationToken.None));
                lastMs = one.Elapsed.TotalMilliseconds;
                if (progress.FromEverything && found.Count >= expected.Count) break;
                await Task.Delay(500);
            }
            Check(progress.FromEverything, "the list of folders came from Everything, not from looking through the disk");
            var got = found.Select(l => l.Path).Order(StringComparer.OrdinalIgnoreCase).ToList();
            Check(got.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase),
                $"it named the {expected.Count} folders that hold made-up photos, and left out the hidden one, node_modules and the one without photos (got {got.Count})");
            var names = found.SelectMany(l => l.Files.Select(f => f.Name)).Order(StringComparer.Ordinal).ToList();
            Check(names.SequenceEqual(new[] { "cat 2.webp", "cat.gif", "clip 1.mp4", "바다 001.jpg", "바다 002.png" }.Order(StringComparer.Ordinal)),
                "the folders were then read from the disk: their files are the ones that are there (" + names.Count + ")");
            Say($"      asking Everything about the whole computer and reading the folders took {lastMs:F0} ms (the first answer with the new files came {clock.ElapsedMilliseconds} ms after they were made)");

            // The plain way finds the same folders.
            var plainProgress = new ScanProgress();
            var plain = await Task.Run(() => ComputerScan.Run(new ScanRequest { Roots = [root], AskEverything = false }, plainProgress, CancellationToken.None));
            Check(plain.Select(l => l.Path).Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(got, StringComparer.OrdinalIgnoreCase),
                "looking through the folders without Everything finds the same ones");

            // [Stop] during the look: it ends at once and keeps what it had.
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            var stopped = await Task.Run(() => ComputerScan.Run(new ScanRequest { Roots = [root], AskEverything = true }, new ScanProgress(), stop.Token));
            Check(stopped.Count == 0, "a look stopped before it began reads nothing");
        } finally {
            await Task.Run(() => { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } });
        }
    }
}
