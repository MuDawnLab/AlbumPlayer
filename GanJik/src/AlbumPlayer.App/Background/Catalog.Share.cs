using System.Globalization;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

// Copies of the program's own files under their originals' names ("강아지 산책.jpg" instead of "cover-3.jpg"), for the
// clipboard and for what is dragged to another program. Kept in the working folder on C:; copies older than two days go.
public sealed partial class Catalog {
    /// <summary>
    /// A copy of a cover under its original's name, for the clipboard: what is pasted into a chat window or a site carries
    /// a name that says what it is. Null when the cover's file is not there.
    /// </summary>
    /// <remarks>A cover that has its picture at the original's size too is copied as that one.</remarks>
    public Task<string?> NamedCoverCopy(CoverRecord cover, string originalName) => Task.Run(() => CoverCopy(cover, originalName));

    string? CoverCopy(CoverRecord cover, string originalName) {
        try {
            string source = FullOf(cover) ?? CoverPicture(cover);
            return File.Exists(source) ? ShareCopy(source, originalName, ".jpg") : null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
    }

    /// <summary>The same for many at once, in their order (null where there is nothing to copy), a few side by side: a drag
    /// of two thousand thumbnails waits for the last of them. Not on the screen thread. Throws when nobody wants them any more.</summary>
    public string?[] NamedCoverCopies(IReadOnlyList<(CoverRecord Cover, string Name)> covers, CancellationToken stop) =>
        NamedCoverCopies(covers.Select(c => (c.Cover, c.Name, "", MediaKind.Other, 0L)).ToList(), null, stop);

    /// <summary>Like <see cref="NamedCoverCopies(IReadOnlyList{ValueTuple{CoverRecord, string}}, CancellationToken)"/>,
    /// but hands over an original-quality picture even when CoverFull was off: existing full-size file → attached LoveMyShelf
    /// cover file → rendered on demand from the original. Failed renders never substitute the original.</summary>
    public string?[] NamedCoverCopies(IReadOnlyList<(CoverRecord Cover, string Name, string OriginalPath, MediaKind Kind, long ItemId)> covers, LibraryModel? model, CancellationToken stop) {
        IoGuard.AssertOffUi();
        var side = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = stop };
        var from = new FileInfo?[covers.Count];
        var temps = new string?[covers.Count];
        try {
            Parallel.For(0, covers.Count, side, i => {
                try {
                    var (cover, _, originalPath, kind, itemId) = covers[i];
                    string? path = FullOf(cover) ?? OldCoverPictureOf(model, itemId, cover.Id);
                    if (path == null && (cover.IsOutside || originalPath.Length > 0)) {
                        if (!cover.Drawings.IsEmpty || !cover.IsOutside && model != null && !SameSource(model, itemId, originalPath)) return;
                        temps[i] = RenderFullForShare(cover, originalPath, kind, stop);
                        if (!cover.IsOutside && model != null && !SameSource(model, itemId, originalPath)) return;
                        path = temps[i];
                    }
                    if (path == null && originalPath.Length > 0) return;
                    path ??= CoverPicture(cover);
                    var file = new FileInfo(path);
                    if (file.Exists) from[i] = file;
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or OperationCanceledException) {
                    if (problem is OperationCanceledException) throw;
                    ErrorLog.Quiet(problem);
                }
            });
            // The names are given out one after another: of two thumbnails of one original the first is "name", the second "name (2)".
            var copies = new string?[covers.Count];
            var places = new SharePlace?[covers.Count];
            try {
                for (int i = 0; i < covers.Count; i++) {
                    stop.ThrowIfCancellationRequested();
                    if (from[i] is { } file) places[i] = TakeShareName(file, covers[i].Name, Path.GetExtension(file.Name) is { Length: > 1 } ext ? ext : ".jpg", deferCheck: true);
                }
                Parallel.For(0, covers.Count, side, i => {
                    if (places[i] is not { } place) return;
                    try {
                        // Compare both files outside the name lock. Only competing names need a second lookup.
                        if (place.There && Digest(place.Target) != Digest(place.Source))
                            places[i] = place = TakeShareName(from[i]!, covers[i].Name, Path.GetExtension(place.Target));
                        copies[i] = WriteShare(place);
                    }
                    catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                });
            } finally { foreach (var place in places) if (place is { } one) LetShareNameGo(one); }
            return copies;
        } finally {
            foreach (string? temp in temps) if (temp != null) DeleteQuietly(temp);
        }
    }

    // An old LoveMyShelf cover picture tied to this thumbnail (original quality).
    static string? OldCoverPictureOf(LibraryModel? model, long itemId, long coverId) {
        if (model == null || itemId == 0) return null;
        var rows = model.Made.Of(itemId);
        if (rows.Count == 0) return null;
        var covers = model.ShownCoversOf(itemId);
        foreach (var row in MadeRules.ForCover(rows, covers, coverId)) {
            if (row.How != MadeHow.OldApp || row.Kind != MadeKind.Picture) continue;
            if (model.Item(row.ItemId) is not { RecycledUtc: 0, MissingSinceUtc: 0 } item) continue;
            if (model.PathOf(item) is { } path && SameSource(model, item.Id, path)) return path;
        }
        return null;
    }

    // Renders a full-size JPEG of this thumbnail on the fly into a temp file in the working folder.
    string? RenderFullForShare(CoverRecord cover, string originalPath, MediaKind kind, CancellationToken stop) {
        stop.ThrowIfCancellationRequested();
        SKBitmap? source = null;
        try {
            if (cover.IsOutside) {
                string outside = Path.Combine(paths.CoverFolder(cover.Id), cover.OutsidePicture);
                if (!File.Exists(outside)) return null;
                source = CoverRender.ReadPicture(outside, FfmpegPath, 0);
            } else if (kind == MediaKind.Photo) {
                if (!File.Exists(originalPath)) return null;
                source = Disk.Run(originalPath, WorkRank.OnScreen, () => CoverRender.ReadPicture(originalPath, FfmpegPath, 0)).GetAwaiter().GetResult();
            } else if (kind is MediaKind.Video or MediaKind.Animation && FfmpegPath != null) {
                if (!File.Exists(originalPath)) return null;
                source = Disk.Run(originalPath, WorkRank.OnScreen, () => Ffmpeg.SceneAt(FfmpegPath, originalPath, cover.SceneMs ?? 0, stop)).GetAwaiter().GetResult();
            }
            if (source == null || stop.IsCancellationRequested) return null;
            var plan = CoverPlan.From(source.Width, source.Height, cover.Crop, cover.Rotation, FullLongest).Inside();
            using var still = CoverRender.Render(source, plan, cover.Adjust, cover.Spots);
            Directory.CreateDirectory(paths.WorkDir);
            string temp = Path.Combine(paths.WorkDir, FullPart + "share-" + Guid.NewGuid().ToString("N")[..10] + ".jpg");
            Pictures.SaveJpeg(still, temp, FullQuality);
            // The same thumbnail rendered again is the same picture: it carries the time of the thumbnail's own picture (made
            // anew whenever the thumbnail is changed), so a second drag of it hands over the copy made the first time instead
            // of one more under "name (2)".
            try {
                string own = CoverPicture(cover);
                if (File.Exists(own)) File.SetLastWriteTimeUtc(temp, File.GetLastWriteTimeUtc(own));
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            return temp;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or TaskCanceledException or ObjectDisposedException) {
            ErrorLog.Quiet(problem);
            return null;
        } finally {
            source?.Dispose();
        }
    }

    internal string? ShortShare(string source, double sceneMs, int seconds) {
        IoGuard.AssertOffUi();
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe) return null;
        double start = Math.Max(0, sceneMs - seconds * 1000d);
        double end = sceneMs + seconds * 1000d;
        Directory.CreateDirectory(paths.WorkDir);
        string temp = Path.Combine(paths.WorkDir, Guid.NewGuid().ToString("N") + Path.GetExtension(source));
        try {
            for (int w = 0; w < CutRules.Ways; w++) {
                var (exit, _) = Ffmpeg.RunLines(ffmpeg, CutRules.CopyArguments(source, temp, start, end, w), CutTimeoutMs, CancellationToken.None, _ => { });
                if (exit == 0 && Usable(ffprobe, temp, CancellationToken.None))
                    return ShareCopy(temp, PathText.NameOf(source), Path.GetExtension(source));
                DeleteQuietly(temp);
            }
            return null;
        } finally { DeleteQuietly(temp); }
    }

    readonly Lock shareGate = new();
    // What is in the folder of copies, so that giving a file its name asks the disk nothing: read once, with the old
    // copies taken away, and again when a day has passed.
    Dictionary<string, (long Length, DateTime Written)>? shareThere;
    readonly HashSet<string> shareWriting = new(StringComparer.OrdinalIgnoreCase);
    long shareLookedAt;
    /// <summary>For the checks: how many times the folder of copies was gone through.</summary>
    internal int ShareLooksForChecks { get; private set; }

    Dictionary<string, (long Length, DateTime Written)> ShareThere(string folder) {
        if (shareThere != null && Environment.TickCount64 - shareLookedAt < 24 * 3600 * 1000L) return shareThere;
        var there = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(folder);
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles()) {
            try {
                if (file.CreationTimeUtc < DateTime.UtcNow.AddDays(-2)) { file.Delete(); continue; }
                there[file.Name] = (file.Length, file.LastWriteTimeUtc);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        shareLookedAt = Environment.TickCount64;
        ShareLooksForChecks++;
        return shareThere = there;
    }

    // A copy that is to be made, or (There) is made already.
    readonly record struct SharePlace(string Source, string Target, (long Length, DateTime Written) About, bool There);

    static string ShareFolder(AppPaths paths) => Path.Combine(paths.WorkDir, "share");

    // The name a copy gets, taken so that nothing else gets it meanwhile.
    SharePlace TakeShareName(FileInfo from, string originalName, string ending, bool deferCheck = false) {
        string folder = ShareFolder(paths);
        string stem = Path.GetFileNameWithoutExtension(originalName);
        if (stem.Length > 80) stem = stem[..80].TrimEnd();
        if (stem.Length == 0) stem = "cover";
        (long Length, DateTime Written) about = (from.Length, from.LastWriteTimeUtc);
        lock (shareGate) {
            var there = ShareThere(folder);
            for (int n = 1; ; n++) {
                string name = n == 1 ? stem + ending : stem + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + ending;
                if (shareWriting.Contains(name)) continue;
                string target = Path.Combine(folder, name);
                bool taken = there.TryGetValue(name, out var have);
                if (taken && have != about) continue;
                // The same file copied again is the same copy again (taken away by somebody meanwhile, it is made again).
                if (File.Exists(target)) {
                    if (!taken || !deferCheck && Digest(target) != Digest(from.FullName)) continue;
                    return new SharePlace(from.FullName, target, about, true);
                }
                shareWriting.Add(name);
                return new SharePlace(from.FullName, target, about, false);
            }
        }
    }

    string WriteShare(SharePlace place) {
        if (place.There) return place.Target;
        Directory.CreateDirectory(Path.GetDirectoryName(place.Target)!);
        File.Copy(place.Source, place.Target, false);
        // (A copy has the time of what it was copied from: how old the copy itself is, is told by when it was made.)
        File.SetCreationTimeUtc(place.Target, DateTime.UtcNow);
        lock (shareGate) if (shareThere != null) shareThere[Path.GetFileName(place.Target)] = place.About;
        return place.Target;
    }

    void LetShareNameGo(SharePlace place) {
        if (!place.There) lock (shareGate) shareWriting.Remove(Path.GetFileName(place.Target));
    }

    // A file of GanJik's own under the name of its original, in the working folder.
    string ShareCopy(string source, string originalName, string ending) {
        var place = TakeShareName(new FileInfo(source), originalName, ending);
        try { return WriteShare(place); } finally { LetShareNameGo(place); }
    }
}
