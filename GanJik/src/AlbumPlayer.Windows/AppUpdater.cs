using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlbumPlayer.Core;
using Microsoft.Win32;

namespace AlbumPlayer.Windows;

public sealed class UpdateFile {
    public required string RelativePath { get; init; }
    public required string Hash { get; init; }
    public required string Url { get; init; }
    public long Size { get; init; }
    public long Download { get; init; }
}

public sealed class UpdateNoteItem {
    public string Group { get; init; } = "better";
    public string Icon { get; init; } = "";
    public bool Star { get; init; }
    public string TryKo { get; init; } = "";
    public string TryEn { get; init; } = "";
    public string TitleKo { get; init; } = "";
    public string TitleEn { get; init; } = "";
    public string TextKo { get; init; } = "";
    public string TextEn { get; init; } = "";
    public string[] Keys { get; init; } = [];
}

public sealed class UpdateReleaseNote {
    public required string Version { get; init; }
    public string SummaryKo { get; init; } = "";
    public string SummaryEn { get; init; } = "";
    public List<UpdateNoteItem> Items { get; } = [];
}

public sealed class UpdatePlan {
    public required string Version { get; init; }
    public List<UpdateFile> Files { get; } = [];
    public List<UpdateReleaseNote> Notes { get; set; } = [];
    public required byte[] Manifest { get; init; }
    public required byte[] Signature { get; init; }
}

/// <summary>
/// One-click updater for the GitHub distribution (both ZIP and Inno Setup installs).
/// Downloads the signed manifest (AlbumPlayer-update.xml + .sig), verifies RSA-SHA256 with the embedded
/// public key, fetches only changed .gz files, verifies SHA-256 of every file, then spawns a copied helper
/// (--apply-update) to swap files safely after the app exits, with automatic rollback if the new version
/// fails to open its first window.
/// </summary>
public static partial class AppUpdater {
    public const string ApplySwitch = "--apply-update";

    // RSA-3072 public key used to verify update manifest signatures.
    public const string PublicKey = "<RSAKeyValue><Modulus>wxM32nH3FGcnI311po06EwQ88/DUMPyRncGqf/Hmmo3vm8EZHAePQMuhtWySVVDsTqPkt4AeanBz2uUsHuk4f/GYASNsb1urqvvU4ExsBMXo3eSGZH2tMovUfhXpGuOL8cH+9pIy2tdTKTPVCRlHnCsdDJNxkUCAyN39AwL4K6oNPXNN2D7ipSlevotDqboUp2e1Sq3BVM4Qm0CIaJ28WqUtHJqF1X/OyRsIG5DkOT6dOo2ejGdG4YGHznjA9xp8rJMX/6Z3GdyrUmz+de9/9KS2VA9i0dQ7dE/BmawKO8SCM/A6uIGp8WdaKCMoUGO/M+Pvtg2WtbAxber0UIpgyBl0CLBCnrgqLwY1mGDSAUOvScqe/sy0cTid+kYqGo6CKZD1GHBRaiJ7b9q/Eyt7+91nx5c+PalIjkJ463wzohdEeGT17qEHptFPPWwhqH2WF374l8SYYmMH3LafZGPedK9L3swrhqRlSZaH7srv8f5VJKHIM8PwS+xFvIUp1gFB</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

    const string DownloadPrefix = "https://github.com/MuDawnLab/AlbumPlayer/releases/download/";
    const string ManifestName = "AlbumPlayer-update.xml";
    const string SignatureName = "AlbumPlayer-update.sig";
    const string ExeName = "AlbumPlayer.exe";
    const string HelperName = "AlbumPlayer-apply.exe";
    const string FailedName = "failed.txt";
    const string ToldMark = "told";
    const string BackupFolder = ".albumplayer-update-backup";
    const string NewSuffix = ".albumplayer-new";
    const string SetupKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{A7E4C912-3D58-4B6E-9A21-8F04D2E6B3C7}_is1";

    static volatile bool reported;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    [GeneratedRegex(@"^[A-Za-z0-9._ -]+(/[A-Za-z0-9._ -]+)*$")]
    private static partial Regex SafeRelativePath();

    public static string AppFolder => Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    static string UpdateRoot(string dataRoot) => Path.Combine(dataRoot, "Update");
    public static string ReadyEventName(string dataRoot) => @"Local\PyeongsaengAlbum.UpdateStarted." + SingleInstance.SuffixFor(dataRoot);
    static string Staged(string stage, UpdateFile file) => Path.Combine(stage, "files", file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
    static string Installed(string appDir, UpdateFile file) => Path.Combine(appDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Loads and verifies the signed update plan for <paramref name="version"/>. Null if unavailable or not writable.</summary>
    public static Task<UpdatePlan?> LoadAsync(string version, string dataRoot) {
        return Task.Run(async () => {
            try {
                if (Packaging.IsPackaged || AppEdition.IsPersonal) return null;
                if (File.Exists(Path.Combine(UpdateRoot(dataRoot), version, FailedName))) return null;
                if (!CanWrite(AppFolder)) return null;
                string baseUrl = DownloadPrefix + "v" + version + "/";
                using var client = MakeClient(TimeSpan.FromSeconds(30));
                byte[] manifest = await FetchBytesAsync(client, baseUrl + ManifestName).ConfigureAwait(false);
                byte[] signature = await FetchBytesAsync(client, baseUrl + SignatureName).ConfigureAwait(false);
                return Read(manifest, signature, version, PublicKey);
            } catch (Exception) { return null; }
        });
    }

    static HttpClient MakeClient(TimeSpan timeout) {
        var handler = new HttpClientHandler { UseCookies = false };
        var client = new HttpClient(handler, disposeHandler: true) { Timeout = timeout };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "AlbumPlayer");
        return client;
    }

    static async Task<byte[]> FetchBytesAsync(HttpClient client, string url) {
        const int limit = 1024 * 1024;
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await body.ReadAsync(buffer).ConfigureAwait(false)) > 0) {
            memory.Write(buffer, 0, read);
            if (memory.Length > limit) throw new InvalidDataException("Manifest too large.");
        }
        return memory.ToArray();
    }

    static bool CanWrite(string folder) {
        string probe = Path.Combine(folder, ".albumplayer-update-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllBytes(probe, []); File.Delete(probe); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Verifies the RSA-SHA256 signature first, then parses and validates the update manifest.</summary>
    public static UpdatePlan? Read(byte[] manifest, byte[] signature, string expectedVersion, string key) {
        try {
            using (var rsa = RSA.Create()) {
                rsa.FromXmlString(key);
                if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return null;
            }
            XElement? root;
            using (var memory = new MemoryStream(manifest)) root = XDocument.Load(memory).Root;
            if (root == null || root.Name != "update") return null;
            string? version = (string?)root.Attribute("version");
            if (version == null || version != expectedVersion || !AppInfo.IsNewer(version, AppInfo.Version)) return null;
            var plan = new UpdatePlan { Version = version, Manifest = manifest, Signature = signature };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in root.Elements("file")) {
                string? path = (string?)item.Attribute("path");
                string? hash = (string?)item.Attribute("sha256");
                string? url = (string?)item.Attribute("url");
                long? size = (long?)item.Attribute("size");
                if (path == null || hash == null || url == null || size == null || size.Value < 0) return null;
                long download = Math.Max(0, (long?)item.Attribute("download") ?? size.Value);
                if (!SafePath(path) || !seen.Add(path) || !Sha256Hex().IsMatch(hash)
                    || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) return null;
                plan.Files.Add(new UpdateFile { RelativePath = path, Hash = hash, Url = url, Size = size.Value, Download = download });
            }
            if (!seen.Contains(ExeName)) return null;
            plan.Notes = ReadNotes(root, v => AppInfo.IsNewer(v, AppInfo.Version) && !AppInfo.IsNewer(v, plan.Version));
            return plan;
        } catch (Exception) { return null; }
    }

    static List<UpdateReleaseNote> ReadNotes(XElement root, Func<string, bool> wanted) {
        var notes = new List<UpdateReleaseNote>();
        try {
            foreach (var release in root.Elements("release")) {
                string? version = (string?)release.Attribute("version");
                if (string.IsNullOrWhiteSpace(version) || !wanted(version)) continue;
                var note = new UpdateReleaseNote {
                    Version = version,
                    SummaryKo = (string?)release.Attribute("summaryKo") ?? "",
                    SummaryEn = (string?)release.Attribute("summaryEn") ?? "",
                };
                foreach (var item in release.Elements("item")) {
                    string keys = (string?)item.Attribute("keys") ?? "";
                    var entry = new UpdateNoteItem {
                        Group = (string?)item.Attribute("group") ?? "better",
                        Icon = (string?)item.Attribute("icon") ?? "",
                        Star = (string?)item.Attribute("star") is "1" or "true",
                        TryKo = (string?)item.Attribute("tryKo") ?? "",
                        TryEn = (string?)item.Attribute("tryEn") ?? "",
                        TitleKo = (string?)item.Attribute("titleKo") ?? "",
                        TitleEn = (string?)item.Attribute("titleEn") ?? "",
                        TextKo = (string?)item.Attribute("textKo") ?? "",
                        TextEn = (string?)item.Attribute("textEn") ?? "",
                        Keys = keys.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    };
                    if (entry.TitleKo.Length > 0 && entry.TitleEn.Length > 0) note.Items.Add(entry);
                }
                if (note.Items.Count > 0) notes.Add(note);
            }
            notes.Sort((a, b) => CompareVersions(b.Version, a.Version));
            return notes;
        } catch (Exception) { return notes; }
    }

    static int CompareVersions(string a, string b) {
        if (AppInfo.IsNewer(a, b)) return 1;
        if (AppInfo.IsNewer(b, a)) return -1;
        return 0;
    }

    static bool SafePath(string path) {
        if (!SafeRelativePath().IsMatch(path)) return false;
        foreach (string part in path.Split('/'))
            if (part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')) return false;
        return true;
    }

    /// <summary>Computes how many compressed bytes actually need to be downloaded (unchanged or already staged files are skipped).</summary>
    public static Task<long> DownloadSizeAsync(UpdatePlan plan, string dataRoot, CancellationToken token) {
        return Task.Run(() => {
            string stage = Path.Combine(UpdateRoot(dataRoot), plan.Version), appDir = AppFolder;
            long total = 0;
            foreach (var file in plan.Files) {
                token.ThrowIfCancellationRequested();
                if (!Matches(Installed(appDir, file), file, token) && !Matches(Staged(stage, file), file, token)) total += file.Download;
            }
            return total;
        }, token);
    }

    /// <summary>Downloads and verifies only the files that differ from this copy. Returns the staging folder.</summary>
    public static async Task<string> PrepareAsync(UpdatePlan plan, string dataRoot, Action<long, long>? progress, CancellationToken token) {
        string stage = Path.Combine(UpdateRoot(dataRoot), plan.Version), appDir = AppFolder;
        Directory.CreateDirectory(stage);
        var needed = new List<UpdateFile>();
        long totalBytes = 0;
        foreach (var file in plan.Files) {
            token.ThrowIfCancellationRequested();
            string staged = Staged(stage, file);
            if (Matches(Installed(appDir, file), file, token)) {
                if (File.Exists(staged)) File.Delete(staged);
                continue;
            }
            if (!Matches(staged, file, token)) {
                needed.Add(file);
                totalBytes += file.Download;
            }
        }
        progress?.Invoke(0, totalBytes);
        long doneBefore = 0;
        using var client = MakeClient(TimeSpan.FromMinutes(10));
        foreach (var file in needed) {
            token.ThrowIfCancellationRequested();
            string staged = Staged(stage, file);
            await FetchAsync(client, file, staged, readSoFar => progress?.Invoke(Math.Min(totalBytes, doneBefore + readSoFar), totalBytes), token).ConfigureAwait(false);
            doneBefore += file.Download;
            progress?.Invoke(Math.Min(totalBytes, doneBefore), totalBytes);
        }
        await File.WriteAllBytesAsync(Path.Combine(stage, ManifestName), plan.Manifest, token).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(stage, SignatureName), plan.Signature, token).ConfigureAwait(false);
        return stage;
    }

    static bool Matches(string path, UpdateFile file, CancellationToken token) {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != file.Size) return false;
        using var sha = SHA256.Create();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] buffer = new byte[1024 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
            token.ThrowIfCancellationRequested();
            sha.TransformBlock(buffer, 0, read, null, 0);
        }
        sha.TransformFinalBlock(buffer, 0, 0);
        return Hex(sha.Hash!) == file.Hash;
    }

    static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    static async Task FetchAsync(HttpClient client, UpdateFile file, string target, Action<long>? onCompressedRead, CancellationToken token) {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string part = target + ".part";
        try {
            using (var response = await client.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                await using var rawBody = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var counting = new CountingStream(rawBody, onCompressedRead);
                await using var unzip = new GZipStream(counting, CompressionMode.Decompress);
                await using var output = File.Create(part);
                using var sha = SHA256.Create();
                byte[] buffer = new byte[256 * 1024];
                int read;
                long total = 0;
                while ((read = await unzip.ReadAsync(buffer, token).ConfigureAwait(false)) > 0) {
                    token.ThrowIfCancellationRequested();
                    total += read;
                    if (total > file.Size) throw new InvalidDataException("Decompressed file exceeded declared size.");
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                if (total != file.Size || Hex(sha.Hash!) != file.Hash) throw new InvalidDataException("SHA-256 mismatch.");
            }
            if (File.Exists(target)) File.Delete(target);
            File.Move(part, target);
        } finally {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException quiet) { ErrorLog.Quiet(quiet); } catch (UnauthorizedAccessException quiet) { ErrorLog.Quiet(quiet); }
        }
    }

    sealed class CountingStream(Stream inner, Action<long>? onRead) : Stream {
        long readTotal;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) {
            int n = inner.Read(buffer, offset, count);
            if (n > 0) { readTotal += n; onRead?.Invoke(readTotal); }
            return n;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            int n = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (n > 0) { readTotal += n; onRead?.Invoke(readTotal); }
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Copies this exe to the staging folder as AlbumPlayer-apply.exe and launches it. The caller must exit right away.</summary>
    public static void StartApply(string stage, string dataRoot) {
        string self = Environment.ProcessPath ?? Path.Combine(AppFolder, ExeName);
        string helper = Path.Combine(stage, HelperName);
        File.Copy(self, helper, overwrite: true);
        var psi = new ProcessStartInfo(helper) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(ApplySwitch);
        psi.ArgumentList.Add(stage);
        psi.ArgumentList.Add(AppFolder);
        psi.ArgumentList.Add(dataRoot);
        Process.Start(psi);
    }

    public static int RunApply(string stage, string appDir, string dataRoot) =>
        Apply(stage, appDir, dataRoot, PublicKey, SingleInstance.MutexNameFor(dataRoot), ReadyEventName(dataRoot), ExeName, 120);

    public static int Apply(string stage, string appDir, string dataRoot, string key, string mutexName, string readyName, string exeName, int readySeconds) {
        string exe = Path.Combine(appDir, exeName);
        string backup = Path.Combine(appDir, BackupFolder);
        var swapped = new List<(string Target, string? Saved)>();
        var fresh = new List<string>();
        bool customData = !string.Equals(Path.GetFullPath(dataRoot).TrimEnd('\\'), Path.GetFullPath(Packaging.DataRoot(null)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        using var guard = new Mutex(false, mutexName);
        if (!Take(guard, 60)) return 2;
        try {
            var plan = Read(
                File.ReadAllBytes(Path.Combine(stage, ManifestName)),
                File.ReadAllBytes(Path.Combine(stage, SignatureName)),
                Path.GetFileName(stage.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                key);
            if (plan == null) throw new InvalidDataException("Update manifest verification failed.");
            var work = plan.Files.Where(f => File.Exists(Staged(stage, f))).ToList();
            foreach (var file in work)
                if (!Matches(Staged(stage, file), file, CancellationToken.None)) throw new InvalidDataException("Staged file hash mismatch: " + file.RelativePath);
            if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);

            // Copy everything to .albumplayer-new first so a full disk aborts before any live file moves.
            foreach (var file in work) {
                string target = Installed(appDir, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string next = target + NewSuffix;
                fresh.Add(next);
                File.Copy(Staged(stage, file), next, overwrite: true);
            }
            foreach (var file in work) {
                string target = Installed(appDir, file);
                string? saved = null;
                if (File.Exists(target)) {
                    saved = Path.Combine(backup, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                    string from = target, to = saved;
                    Retry(() => File.Move(from, to));
                }
                swapped.Add((target, saved));
                string next = target + NewSuffix, finalPath = target;
                Retry(() => File.Move(next, finalPath));
            }
        } catch (Exception failed) {
            ErrorLog.Serious("Update could not be put in place", failed);
            Undo(swapped, fresh);
            MarkFailed(stage);
            guard.ReleaseMutex();
            guard.Close();
            Launch(exe, appDir, customData ? dataRoot : null);
            return 1;
        }

        using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName)) {
            guard.ReleaseMutex();
            if (StartedWell(Launch(exe, appDir, customData ? dataRoot : null), ready, readySeconds)) return 0;
        }
        if (Take(guard, 30)) {
            Undo(swapped, fresh);
            MarkFailed(stage);
            guard.ReleaseMutex();
            guard.Close();
            Launch(exe, appDir, customData ? dataRoot : null);
        }
        return 1;
    }

    static bool Take(Mutex guard, int seconds) {
        try { return guard.WaitOne(TimeSpan.FromSeconds(seconds)); }
        catch (AbandonedMutexException) { return true; }
    }

    static void Retry(Action action) {
        for (int attempt = 0; ; attempt++) {
            try { action(); return; }
            catch (IOException) { if (attempt >= 40) throw; }
            catch (UnauthorizedAccessException) { if (attempt >= 40) throw; }
            Thread.Sleep(250);
        }
    }

    static void Undo(List<(string Target, string? Saved)> swapped, List<string> fresh) {
        for (int i = swapped.Count - 1; i >= 0; i--) {
            var (target, saved) = swapped[i];
            try {
                Retry(() => { if (File.Exists(target)) File.Delete(target); });
                if (saved != null) Retry(() => File.Move(saved, target));
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        }
        foreach (string path in fresh)
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    static void MarkFailed(string stage) {
        try { File.WriteAllText(Path.Combine(stage, FailedName), DateTime.UtcNow.ToString("o")); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        try { string files = Path.Combine(stage, "files"); if (Directory.Exists(files)) Directory.Delete(files, recursive: true); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    static Process? Launch(string exe, string appDir, string? customDataRoot) {
        try {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = appDir };
            if (!string.IsNullOrWhiteSpace(customDataRoot)) {
                psi.ArgumentList.Add("--data");
                psi.ArgumentList.Add(customDataRoot);
            }
            return Process.Start(psi);
        } catch (Exception) { return null; }
    }

    static bool StartedWell(Process? process, EventWaitHandle ready, int seconds) {
        if (process == null) return false;
        using (process) {
            var waited = Stopwatch.StartNew();
            bool noted = false;
            while (waited.Elapsed.TotalSeconds < seconds * 5.0) {
                if (ready.WaitOne(250)) return true;
                if (process.HasExited) return ready.WaitOne(0);
                if (!noted && waited.Elapsed.TotalSeconds >= seconds) {
                    noted = true;
                    ErrorLog.Note("Update", "The new version has not shown its first window after " + seconds + " seconds. Still waiting for it.");
                }
            }
            ErrorLog.Note("Update", "The new version never reported its first window. It is left running, and the backup files are kept.");
            return true;
        }
    }

    /// <summary>Returns the highest newer version whose update was rolled back and not yet reported to the user (once).</summary>
    public static string? UndoneUpdate(string dataRoot) {
        try {
            string root = UpdateRoot(dataRoot);
            if (!Directory.Exists(root)) return null;
            string? found = null;
            foreach (string folder in Directory.GetDirectories(root)) {
                string version = Path.GetFileName(folder);
                string mark = Path.Combine(folder, FailedName);
                try {
                    if (!AppInfo.IsNewer(version, AppInfo.Version) || !File.Exists(mark)) continue;
                    if (File.ReadAllText(mark).Contains(ToldMark, StringComparison.Ordinal)) continue;
                    File.AppendAllText(mark, Environment.NewLine + ToldMark);
                    if (found == null || AppInfo.IsNewer(version, found)) found = version;
                } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
            return found;
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return null; }
    }

    /// <summary>True while the update helper is waiting for this new version to open its first window.</summary>
    public static bool HelperWaiting(string dataRoot) {
        if (reported) return false;
        try {
            if (!EventWaitHandle.TryOpenExisting(ReadyEventName(dataRoot), out var ready)) return false;
            ready.Dispose();
            return true;
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return false; }
    }

    static void SyncInstalledVersion(string appDir) {
        if (Packaging.IsPackaged) return;
        using (var look = Registry.CurrentUser.OpenSubKey(SetupKey, writable: false)) {
            if (look == null) return;
            string? place = look.GetValue("InstallLocation") as string;
            if (string.IsNullOrWhiteSpace(place)) return;
            if (!string.Equals(Path.GetFullPath(place).TrimEnd('\\'), Path.GetFullPath(appDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            if (look.GetValue("DisplayVersion") as string == AppInfo.Version) return;
        }
        using var key = Registry.CurrentUser.OpenSubKey(SetupKey, writable: true);
        if (key == null) return;
        if (Version.TryParse(AppInfo.Version, out var parsed)) {
            foreach (string name in new[] { "MajorVersion", "VersionMajor" })
                if (key.GetValue(name) != null) key.SetValue(name, parsed.Major, RegistryValueKind.DWord);
            foreach (string name in new[] { "MinorVersion", "VersionMinor" })
                if (key.GetValue(name) != null) key.SetValue(name, parsed.Minor, RegistryValueKind.DWord);
        }
        key.SetValue("DisplayVersion", AppInfo.Version, RegistryValueKind.String);
    }

    /// <summary>Called once the first window is visible: signals the helper, cleans up backup/old staging, and syncs Setup registry version.</summary>
    public static void ReportStarted(string dataRoot) {
        if (reported) return;
        reported = true;
        if (Packaging.IsPackaged) return;
        try {
            if (EventWaitHandle.TryOpenExisting(ReadyEventName(dataRoot), out var ready))
                using (ready) ready.Set();
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }

        string appDir = AppFolder;
        string root = UpdateRoot(dataRoot);
        _ = Task.Delay(5000).ContinueWith(delayTask => {
            try { string backup = Path.Combine(appDir, BackupFolder); if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            try { SyncInstalledVersion(appDir); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            try {
                if (!Directory.Exists(root)) return;
                foreach (string folder in Directory.GetDirectories(root)) {
                    string ver = Path.GetFileName(folder);
                    if (Version.TryParse(ver, out _) && !AppInfo.IsNewer(ver, AppInfo.Version))
                        try { Directory.Delete(folder, recursive: true); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                }
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        }, TaskScheduler.Default);
    }
}
