using System.IO;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Background;

internal sealed record AiMatch(string Path, AiSource? Source, bool Result);
internal sealed record AiMatches(AiMatch[] Rows, bool Offline, bool Loading) {
    // Never crawl a disk for a title. Only inspect the matching entries of the registered library,
    // the files already selected, or a folder explicitly opened in this chat.
    public static AiMatches Find(Catalog catalog, string query, string[] selected, string? folder,
        bool recursive, CancellationToken stop) => Find(catalog, [AiRequest.Fold(query)], selected, folder, recursive, stop);

    internal static AiMatches Find(Catalog catalog, string[] keys, string[] selected, string? folder,
        bool recursive, CancellationToken stop) {
        if (keys.All(string.IsNullOrEmpty)) return new([], false, false);
        bool Matches(string title) => keys.Any(key => key.Length > 0 && title.Contains(key, StringComparison.Ordinal));
        var model = catalog.Model;
        var known = new Dictionary<string, FileFacts?>(StringComparer.OrdinalIgnoreCase);
        bool offline = false;
        void Add(string path, FileFacts? facts = null) {
            stop.ThrowIfCancellationRequested();
            if (FileKinds.Of(path) is not (MediaKind.Video or MediaKind.Photo)) return;
            var title = AiRequest.Fold(Path.GetFileNameWithoutExtension(path));
            if (Matches(title)) known.TryAdd(path, facts);
        }
        if (folder != null) {
            try {
                var options = new EnumerationOptions { RecurseSubdirectories = recursive,
                    IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden };
                foreach (var file in Directory.EnumerateFiles(folder, "*", options)) Add(file);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { offline = true; }
        } else if (selected.Length > 0) {
            foreach (var path in selected) Add(path);
        } else {
            foreach (var place in model.Shelf.Where(p => !p.Hidden)) {
                if (model.PathOf(place) is not { } root) { offline = true; continue; }
                foreach (var list in catalog.Listings.Tree(root)) {
                    stop.ThrowIfCancellationRequested();
                    if (model.ShelfFor(list.Path) is not { Hidden: false }) continue;
                    foreach (var f in list.Files) {
                        if (!Matches(AiRequest.Fold(Path.GetFileNameWithoutExtension(f.Name)))) continue;
                        Add(PathText.Join(list.Path, f.Name), new FileFacts(f.Size, f.ModifiedFt, f.CreatedFt, f.FileId));
                    }
                }
            }
            foreach (var item in model.Items) {
                stop.ThrowIfCancellationRequested();
                if (item.RecycledUtc != 0 || model.ShelfFor(item.Place) is not { Hidden: false }) continue;
                if (!Matches(AiRequest.Fold(Path.GetFileNameWithoutExtension(item.Place.Path)))) continue;
                if (model.PathOf(item) is not { } path) { offline = true; continue; }
                Add(path, new FileFacts(item.Size, item.ModifiedFt, item.CreatedFt, item.FileId));
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<AiMatch>();
        foreach (var (file, facts) in known) {
            stop.ThrowIfCancellationRequested();
            var src = AiSource.Read(file);
            if (facts is { } expected && src != null && !src.Stamp.Matches(expected)) src = null;
            if (src != null && !seen.Add(src.Identity)) continue;
            rows.Add(new(file, src, ClipRange.IsResult(file)));
        }
        return new(rows.OrderBy(x => x.Result).ThenBy(x => x.Source == null).ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToArray(),
            offline, selected.Length == 0 && folder == null && !catalog.RestLoaded);
    }
}
