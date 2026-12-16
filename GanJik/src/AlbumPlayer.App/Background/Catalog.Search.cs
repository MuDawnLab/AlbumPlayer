using System.IO;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>Result of a whole-PC search via Everything (or a signal to fall back to remembered folders).</summary>
public sealed record WholePcSearchResult(
    bool UsedEverything,
    List<FolderListing> Listings,
    List<FoundFolder> Folders) {
    public bool Truncated { get; init; }
}

public sealed partial class Catalog {
    /// <summary>Safety caps for whole-PC Everything search so a broad 1-letter query stays instant and bounded.</summary>
    public const int WholePcMaxFiles = 2000;
    public const int WholePcMaxFolders = 500;
    const int WholePcRawFileLimit = 4000;
    const int WholePcRawFolderLimit = 1500;

    static readonly string MediaExtFilter = "ext:" + string.Join(";",
        FileKinds.PhotoExtensions.Concat(FileKinds.VideoExtensions).Select(e => e.TrimStart('.')).Distinct());

    static readonly HashSet<string> WholePcSkipTop = new(StringComparer.OrdinalIgnoreCase) {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "PerfLogs", "$Recycle.Bin",
        "System Volume Information", "Recovery", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS",
        "Config.Msi", "MSOCache", "OneDriveTemp",
    };

    static readonly HashSet<string> WholePcSkipSegment = new(StringComparer.OrdinalIgnoreCase) {
        "AppData", "$Recycle.Bin", "System Volume Information", "node_modules", "__pycache__", ".git",
    };

    /// <summary>
    /// Searches the whole PC for matching media files and folders via a running Everything instance,
    /// purely over IPC without touching any disk (sleeping external drives stay asleep).
    /// Returns <c>UsedEverything = false</c> when Everything is not running or does not answer.
    /// </summary>
    public WholePcSearchResult SearchWholePc(string rawSearch, LibraryModel model, CancellationToken stop) {
        IoGuard.AssertOffUi();
        var terms = FolderSearch.Parse(rawSearch);
        if (terms.IsEmpty) return new WholePcSearchResult(true, [], []);
        // A scan with explicit test roots must not query the computer-wide index.
        if (ScanRootsForChecks != null) return new WholePcSearchResult(false, [], []);
        try {
            using var client = EverythingClient.Open();
            if (client == null) return new WholePcSearchResult(false, [], []);

            string tokens = BuildEverythingTokens(rawSearch);
            string ownRoot = PathText.TrimEnd(paths.Root);
            var byFolder = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            int fileCount = 0;

            string fileQuery = tokens.Length > 0 ? MediaExtFilter + " " + tokens : MediaExtFilter;
            bool truncated = false;
            int totalFiles = client.Search(fileQuery, WholePcRawFileLimit, (folder, name, isFolder) => {
                if (isFolder) return;
                if (!FileKinds.IsMedia(name) || !terms.Matches(name)) return;
                string cleanFolder = PathText.TrimEnd(folder);
                if (cleanFolder.Length == 0 || IsExcludedWholePcPath(cleanFolder, ownRoot)) return;
                if (fileCount >= WholePcMaxFiles) { truncated = true; return; }
                if (!byFolder.TryGetValue(cleanFolder, out var names)) byFolder[cleanFolder] = names = new List<string>();
                names.Add(name);
                fileCount++;
            }, stop);

            stop.ThrowIfCancellationRequested();

            var foundFolders = new List<FoundFolder>();
            var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var currentDrives = Drives;
            var volumes = model.Volumes;

            string folderQuery = tokens.Length > 0 ? "folder: " + tokens : "folder:";
            int totalFolders = client.Search(folderQuery, WholePcRawFolderLimit, (parent, name, isFolder) => {
                if (!isFolder) return;
                if (string.IsNullOrEmpty(name) || !terms.Matches(name)) return;
                string full = PathText.TrimEnd(PathText.Join(parent, name));
                if (full.Length == 0 || PathText.IsRoot(full) || IsExcludedWholePcPath(full, ownRoot)) return;
                if (!seenFolders.Add(full)) return;
                if (foundFolders.Count >= WholePcMaxFolders) { truncated = true; return; }
                string driveName = DriveTexts.OfPath(full, currentDrives, volumes);
                string driveKey = FolderSearch.DriveKeyOf(full, volumes);
                foundFolders.Add(new FoundFolder(full, name, driveKey, driveName, FolderSearch.LocationOf(full, driveName), 0, Offline: false));
            }, stop);

            stop.ThrowIfCancellationRequested();

            // Build FolderListings purely from memory: reuse cached FileEntry metadata when a folder is already known.
            var listings = new List<FolderListing>(byFolder.Count);
            foreach (var (folder, names) in byFolder) {
                var known = Listings.Find(folder);
                Dictionary<string, FileEntry>? knownFiles = null;
                if (known != null && known.Files.Count > 0) {
                    knownFiles = new Dictionary<string, FileEntry>(known.Files.Count,
                        known.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
                    foreach (var f in known.Files) knownFiles.TryAdd(f.Name, f);
                }
                var entries = new List<FileEntry>(names.Count);
                var seenNames = new HashSet<string>(known?.CaseSensitive == true ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
                foreach (string name in names) {
                    if (!seenNames.Add(name)) continue;
                    if (knownFiles != null && knownFiles.TryGetValue(name, out var existing))
                        entries.Add(existing);
                    else
                        entries.Add(new FileEntry { Name = name, Kind = FileKinds.Of(name) });
                }
                if (entries.Count > 0) {
                    listings.Add(new FolderListing {
                        Path = folder,
                        Files = entries,
                        Folders = [],
                        CaseSensitive = known?.CaseSensitive ?? false,
                        Remembered = known?.Remembered ?? false,
                        ReadUtc = known?.ReadUtc ?? 0,
                    });
                }
            }
            return new WholePcSearchResult(true, listings, foundFolders) {
                Truncated = truncated || totalFiles > WholePcRawFileLimit || totalFolders > WholePcRawFolderLimit
            };
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception problem) when (problem is IOException or TimeoutException) {
            ErrorLog.Quiet(problem);
            return new WholePcSearchResult(false, [], []);
        }
    }

    // Builds an Everything search pre-filter from user text: splits on whitespace and common separators (-, _, ., etc.)
    // and splits long ASCII letter/digit runs (e.g. "abc123" -> "abc 123") so Everything finds "ABC-123" / "ABC_123",
    // which is then exact-matched by FolderSearch.Parse(rawSearch).
    internal static string BuildEverythingTokens(string rawSearch) {
        var tokens = new List<string>(6);
        var current = new StringBuilder(16);

        void Flush() {
            if (current.Length == 0) return;
            string piece = current.ToString();
            current.Clear();
            SplitLetterDigit(piece, tokens);
        }

        foreach (char c in rawSearch) {
            if (FolderSearch.IsSeparator(c) || c == '"') Flush();
            else current.Append(c);
        }
        Flush();

        if (tokens.Count == 0) return "";
        var sb = new StringBuilder();
        foreach (string t in tokens) {
            if (sb.Length > 0) sb.Append(' ');
            bool needsQuote = t.IndexOfAny(['|', '<', '>', '*', '?', ':', '!', ';', '\\', '/']) >= 0;
            if (needsQuote) sb.Append('"').Append(t).Append('"');
            else sb.Append(t);
        }
        return sb.ToString();
    }

    static void SplitLetterDigit(string piece, List<string> target) {
        if (piece.Length < 4) { target.Add(piece); return; }
        // Split transitions between ASCII letters and ASCII digits when at least one side has 2+ chars (e.g. "abc123" -> "abc", "123").
        var parts = new List<string>(3);
        int start = 0;
        static int ClassOf(char c) => char.IsAsciiLetter(c) ? 1 : char.IsAsciiDigit(c) ? 2 : 0;
        int prev = ClassOf(piece[0]);
        for (int i = 1; i < piece.Length; i++) {
            int cls = ClassOf(piece[i]);
            if (cls != 0 && prev != 0 && cls != prev) {
                parts.Add(piece[start..i]);
                start = i;
            }
            prev = cls;
        }
        parts.Add(piece[start..]);
        if (parts.Count >= 2 && parts.All(p => p.Length >= 2)) target.AddRange(parts);
        else target.Add(piece);
    }

    static bool IsExcludedWholePcPath(string path, string ownRoot) {
        if (ownRoot.Length > 0 && PathText.IsUnder(path, ownRoot)) return true;
        int start = path.Length >= 2 && path[1] == ':' ? 2 : path.StartsWith(@"\\", StringComparison.Ordinal) ? 2 : 0;
        int segmentIndex = 0;
        int i = start;
        while (i < path.Length) {
            while (i < path.Length && path[i] == '\\') i++;
            if (i >= path.Length) break;
            int next = path.IndexOf('\\', i);
            string seg = next < 0 ? path[i..] : path[i..next];
            if (segmentIndex == 0 && WholePcSkipTop.Contains(seg)) return true;
            if (WholePcSkipSegment.Contains(seg)) return true;
            segmentIndex++;
            if (next < 0) break;
            i = next + 1;
        }
        return false;
    }
}
