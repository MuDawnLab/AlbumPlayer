using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

// Snapshot the selection before a different window can change the active folder.
internal sealed record PlaylistBatch(IReadOnlyList<string> Files, IReadOnlyList<string> Folders,
    bool Recursive = false, bool FilesFirst = false, int Offline = 0) {
    internal bool Empty => Files.Count == 0 && Folders.Count == 0;
    internal (List<string> Files, List<FileFacts?> Originals, int Skipped) Read(CancellationToken token) {
        IoGuard.AssertOffUi();
        var added = new List<string>();
        var originals = new List<FileFacts?>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = Offline;

        void Take(string path) {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(path)) return;
            if (!LibraryStore.PlaylistFile(path) || FileIdentity.Of(path) is not { IsFolder: false } stamp) {
                skipped++;
                return;
            }
            added.Add(path);
            originals.Add(stamp.Facts);
        }

        if (FilesFirst) foreach (var file in Files) Take(file);
        var pending = new Stack<string>(Folders.Reverse());
        while (pending.TryPop(out var directory)) {
            token.ThrowIfCancellationRequested();
            if (!visited.Add(directory)) continue;
            if (directory.Length == 2 && directory[1] == ':') directory += "\\";
            if (directory.Length < 3 || !char.IsAsciiLetter(directory[0]) || directory[1] != ':' || directory[2] != '\\') {
                skipped++;
                continue;
            }
            var files = new List<string>();
            var children = new List<string>();
            try {
                var source = new DirectoryInfo(directory);
                if ((source.Attributes & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
                foreach (var entry in source.EnumerateFileSystemInfos()) {
                    token.ThrowIfCancellationRequested();
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo) {
                        if (Recursive) children.Add(entry.FullName);
                    } else if (LibraryStore.PlaylistFile(entry.FullName)) files.Add(entry.FullName);
                }
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                skipped++;
            }
            files.Sort(NaturalNameComparer.Instance);
            foreach (var file in files) Take(file);
            children.Sort(NaturalNameComparer.Instance);
            for (int i = children.Count - 1; i >= 0; --i) pending.Push(children[i]);
        }
        if (!FilesFirst) foreach (var file in Files) Take(file);
        return (added, originals, skipped);
    }
}
