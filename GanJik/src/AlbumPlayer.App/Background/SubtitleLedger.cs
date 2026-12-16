using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Background;

/// <summary>What is known of one subtitle file this program wrote.</summary>
/// <param name="Original">What was heard, as it was said; false: a translation.</param>
/// <param name="Whole">All requested segments and lines are complete.</param>
/// <param name="Language">"ja", "ko", … ("" not known).</param>
/// <param name="VideoKey">A digest of the video extension and byte length, which stays the same after a rename. Empty for older records.</param>
/// <param name="Covered">The parts of the video it holds, in seconds (an original that stopped halfway goes on from there).</param>
public sealed record SubtitleMark(bool Original, bool Whole, string Language, double Duration, IReadOnlyList<(double From, double To)> Covered, string VideoKey = "") {
    // Language changes at recognition boundaries, independent of the merged coverage intervals.
    internal IReadOnlyList<(double From, string Code)> Languages { get; init; } = [];

    internal static string Key(string video) {
        try {
            var info = new FileInfo(video);
            return SubtitleLedger.HashOf(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{info.Extension.ToUpperInvariant()}\n{info.Length}")))[..16];
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    internal bool Matches(string key, double? seconds) => VideoKey.Length > 0 && key.Length > 0
        ? key == VideoKey : seconds == null || Math.Abs(Duration - seconds.Value) <= 2;
}

/// <summary>
/// Which subtitle files this program made, known by what is in them and not by their name: a file the person made, or
/// changed afterwards, is never taken for one of them, so it is never replaced or thrown away. One small text file in the
/// program's folder, a line for each, the newest last.
/// </summary>
public sealed class SubtitleLedger {
    const int Most = 3000;
    readonly string file;
    readonly Lock gate = new();
    readonly List<(string Hash, SubtitleMark Mark)> marks = new();
    bool read;

    public SubtitleLedger(string file) { this.file = file; }

    internal string ResumeFile(string video, string target) => Path.Combine(Path.GetDirectoryName(file) ?? "", "subtitle-progress",
        HashOf(Encoding.UTF8.GetBytes(Path.GetFullPath(video).ToUpperInvariant() + "\n" + target)) + ".txt");

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // A further chunk or correction replaces the contents, but belongs to the same subtitle.
    internal static void KeepCreationTime(string path, string temp) {
        try {
            var current = new FileInfo(path);
            if (current.Exists) File.SetCreationTimeUtc(temp, current.CreationTimeUtc);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(e); }
    }

    /// <summary>The file's contents as a hash, "" when it can't be read.</summary>
    public static string HashOfFile(string path) {
        IoGuard.AssertOffUi();
        try {
            var about = new FileInfo(path);
            return about.Exists && about.Length <= 64L * 1024 * 1024 ? HashOf(File.ReadAllBytes(path)) : "";
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    /// <summary>What this program wrote there, null when the file is not (or no longer) its own.</summary>
    public SubtitleMark? Of(string path) => HashOfFile(path) is { Length: > 0 } hash ? OfHash(hash) : null;

    public SubtitleMark? OfHash(string hash) {
        lock (gate) {
            Read();
            for (int i = marks.Count - 1; i >= 0; i--) if (marks[i].Hash == hash) return marks[i].Mark;
            return null;
        }
    }

    /// <summary>Keeps that a file with these contents is the program's. <paramref name="instead"/>: what the same file held before.</summary>
    public void Put(string hash, SubtitleMark mark, string? instead = null) {
        lock (gate) {
            Read();
            marks.RemoveAll(m => m.Hash == hash || m.Hash == instead);
            marks.Add((hash, mark));
            if (marks.Count > Most) marks.RemoveRange(0, marks.Count - Most);
            var text = new StringBuilder(marks.Count * 110);
            foreach (var (h, m) in marks) text.Append(Line(h, m)).Append('\n');
            try { AiAssistant.WriteAllTextAtomic(file, text.ToString()); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    static string Line(string hash, SubtitleMark m) => string.Join('\t', hash, m.Original ? "o" : "t", m.Whole ? "1" : "0", m.Language,
        m.Duration.ToString("0.###", CultureInfo.InvariantCulture),
        string.Join(';', m.Covered.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.From:0.###}-{c.To:0.###}"))), m.VideoKey,
        string.Join(';', m.Languages.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.From:0.###}:{l.Code}"))));

    void Read() {
        if (read) return;
        read = true;
        try {
            if (!File.Exists(file)) return;
            foreach (string line in File.ReadAllLines(file)) {
                string[] part = line.Split('\t');
                if (part.Length < 6 || part[0].Length != 64) continue;
                var covered = new List<(double, double)>();
                foreach (string span in part[5].Split(';', StringSplitOptions.RemoveEmptyEntries)) {
                    string[] ends = span.Split('-');
                    if (ends.Length == 2 && Number(ends[0]) is { } from && Number(ends[1]) is { } to && to > from) covered.Add((from, to));
                }
                var languages = new List<(double, string)>();
                if (part.Length > 7)
                    foreach (string item in part[7].Split(';'))
                        if (item.Split(':') is [var start, var code] && Number(start) is { } at)
                            languages.Add((at, SpokenLanguage.Code(code)));
                marks.Add((part[0], new SubtitleMark(part[1] == "o", part[2] == "1", part[3], Number(part[4]) ?? 0, covered, part.Length > 6 ? part[6] : "") { Languages = languages }));
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
}

/// <summary>
/// One subtitle file while it is being made: finds the name it may have, writes it again and again as more comes, and never
/// touches a file the person made or changed meanwhile (the next free name is taken instead).
/// </summary>
sealed class SubtitleOut(SubtitleLedger ledger, Func<int, string> nameAt, bool preserveExisting = false, string? protect = null) {
    /// <summary>For the checks: what stands for the Recycle Bin.</summary>
    internal static Action<string>? RecycleForChecks;

    string lastHash = "";
    public string LastHash => lastHash;
    string videoKey = "";

    /// <summary>Where it is now, null before the first save.</summary>
    public string? Path { get; private set; }
    /// <summary>A file of the person's stood at the first name and was left alone.</summary>
    public bool KeptYours { get; private set; }
    /// <summary>It was there before this making began (an original taken over from an earlier run).</summary>
    public bool Adopted { get; private set; }

    /// <summary>Goes on in a file the program made before.</summary>
    public void Adopt(string path) {
        Path = path;
        lastHash = SubtitleLedger.HashOfFile(path);
        Adopted = true;
    }

    public async Task SaveAsync(string text, SubtitleMark mark) {
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        string hash = SubtitleLedger.HashOf(bytes);
        // (The person changed it meanwhile: that one is theirs now.)
        if (Path != null && File.Exists(Path) && SubtitleLedger.HashOfFile(Path) != lastHash) { Path = null; lastHash = ""; KeptYours = true; Adopted = false; }
        Path ??= await PickAsync().ConfigureAwait(false);
        if (hash != lastHash || !File.Exists(Path)) {
            string temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllBytes(temp, bytes);
                // Commit a fresh file only if the name is still free. Never truncate another writer's work.
                for (int attempt = 0; ; attempt++) {
                    bool replace = lastHash.Length > 0 && SubtitleLedger.HashOfFile(Path) == lastHash;
                    if (replace) SubtitleLedger.KeepCreationTime(Path, temp);
                    try { File.Move(temp, Path, overwrite: replace); break; }
                    catch (IOException) when (!replace && File.Exists(Path) && attempt < 1000) {
                        if (ledger.Of(Path) == null) KeptYours = true;
                        Path = await PickAsync().ConfigureAwait(false);
                        lastHash = "";
                    }
                }
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        // A draft can temporarily be byte-for-byte identical to a finished file beside it.
        videoKey = mark.VideoKey;
        if (mark.Whole || ledger.OfHash(hash) is not { Whole: true })
            ledger.Put(hash, mark, lastHash.Length > 0 && ledger.OfHash(lastHash) is not { Whole: true } ? lastHash : null);
        lastHash = hash;
    }

    Task<string> PickAsync() {
        for (int n = 0; n < 1000; n++) {
            string path = nameAt(n);
            if (!File.Exists(path)) return Task.FromResult(path);
            if (SubtitleLedger.HashOfFile(path) is { Length: > 0 } hash && ledger.OfHash(hash) == null) KeptYours = true;
        }
        throw new IOException(FileTexts.NotThere.Now);
    }

    // Only a finished file can displace an earlier result. The working name is also a valid final name.
    public async Task<bool> PromoteAsync(CancellationToken stop, string? keep = null) {
        if (preserveExisting || Path is not { } source || lastHash.Length == 0) return false;
        try {
            for (int n = 0; n < 1000; n++) {
                string path = nameAt(n);
                if (PathText.Same(source, path)) break;
                if (keep != null && PathText.Same(keep, path)) continue;
                string old = SubtitleLedger.HashOfFile(path);
                if (File.Exists(path)) {
                    if (old.Length == 0) break;
                    if (ledger.OfHash(old) is not { } mark) { KeptYours = true; continue; }
                    if (!mark.Matches(videoKey, null) || protect != null && PathText.Same(protect, path)) continue;
                }
                if (SubtitleLedger.HashOfFile(source) != lastHash || stop.IsCancellationRequested) break;
                if (old.Length > 0) {
                    if (SubtitleLedger.HashOfFile(path) != old || stop.IsCancellationRequested) break;
                    SubtitleLedger.KeepCreationTime(path, source);
                    if (!await BinAsync(path).ConfigureAwait(false)) break;
                }
                if (SubtitleLedger.HashOfFile(source) != lastHash) break;
                File.Move(source, path);
                Path = path;
                return true;
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(e); }
        return false;
    }

    static async Task<bool> BinAsync(string path) {
        try {
            if (RecycleForChecks is { } bin) { bin(path); return true; }
            await StaWorker.Run(() => ShellCalls.Recycle(path), "GanJik recycle").ConfigureAwait(false);
            return true;
        } catch (Exception problem) {
            // (No Recycle Bin there: it stays, and the next name is used.)
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    /// <summary>No longer needed: deleted when it was only made on the way, to the Recycle Bin when it was there before. Left alone
    /// when the person changed it.</summary>
    public async Task RemoveAsync() {
        if (Path is not { } path || !File.Exists(path) || SubtitleLedger.HashOfFile(path) != lastHash) return;
        if (Adopted) { if (await BinAsync(path).ConfigureAwait(false)) Path = null; return; }
        try { File.Delete(path); Path = null; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }
}
