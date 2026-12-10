using System.Diagnostics;
using System.Security.Cryptography;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first, step 6d: why finding exact copies among the 10,000 made-up pictures took 0.3 s one time and 15.6 s
/// another. The same reading the search does (files that share their size, read whole, SHA-256, a few at a time),
/// timed on the kept folder and on fresh copies of it: a fresh copy is in the disk cache (just written) but new to
/// the virus scanner, so if a fresh copy is slow to read the scanner is what costs, not the disk.
/// </summary>
public static class HashProbe {
    public static async Task Run() {
        Say("== exact copies: where the time goes (disk cache or virus scanner) ==");
        string kept = await Task.Run(() => SimilarChecks.Folder(10000));
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "hash-probe-" + Guid.NewGuid().ToString("N")[..8]);
        try {
            await Task.Run(() => {
                // Opening alone first: the virus scanner looks at a file when it is opened, the disk only when it is read.
                Pass("kept folder, opened only", kept, 3, openOnly: true);
                Pass("kept folder, read", kept, 3);
                Pass("kept folder, read again", kept, 3);
                foreach (int atOnce in new[] { 3, 8, 1 }) {
                    string fresh = Path.Combine(root, "copy-" + atOnce);
                    var clock = Stopwatch.StartNew();
                    CopyAll(kept, fresh);
                    Say($"      fresh copy made in {clock.Elapsed.TotalSeconds:F1} s");
                    Thread.Sleep(3000);
                    if (atOnce == 3) Pass("fresh copy, opened only, 3 at once", fresh, 3, openOnly: true);
                    Pass($"fresh copy, read {atOnce} at once", fresh, atOnce);
                    Pass($"fresh copy, read {atOnce} at once, again", fresh, atOnce);
                }
            });
        } finally {
            MadeUp.Remove(root);
        }
    }

    static void CopyAll(string from, string to) {
        foreach (string file in Directory.GetFiles(from, "*.jpg", SearchOption.AllDirectories)) {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    static void Pass(string name, string folder, int atOnce, bool openOnly = false) {
        var files = Directory.GetFiles(folder, "*.jpg", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
        var same = files.GroupBy(f => f.Length).Where(g => g.Count() > 1).SelectMany(g => g).Select(f => f.FullName).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        long slowest = 0;
        int over20 = 0;
        Parallel.ForEach(same, new ParallelOptions { MaxDegreeOfParallelism = atOnce }, path => {
            long start = Stopwatch.GetTimestamp();
            if (openOnly) { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1); }
            else Sha(path);
            long ms = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms > 20) Interlocked.Increment(ref over20);
            long seen;
            while (ms > (seen = Interlocked.Read(ref slowest)) && Interlocked.CompareExchange(ref slowest, ms, seen) != seen) { }
        });
        var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpuBefore;
        Say($"      {name}: {same.Count:N0} of {files.Count:N0} files read in {clock.Elapsed.TotalSeconds:F2} s (slowest file {slowest} ms, {over20} over 20 ms; this program's CPU {cpu.TotalSeconds:F1} s)");
    }

    static void Sha(string path) {
        const int Chunk = 1 << 20;
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[(int)Math.Clamp(s.Length, 4096, Chunk)];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0) sha.AppendData(buffer, 0, n);
        sha.GetHashAndReset();
    }
}
