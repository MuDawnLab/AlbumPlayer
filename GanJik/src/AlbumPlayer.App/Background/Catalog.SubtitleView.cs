using System.Collections.Concurrent;
using System.IO;
using AlbumPlayer.Core;
using Avalonia.Threading;

namespace AlbumPlayer.App.Background;

public sealed partial class Catalog {
    readonly record struct LinkedSubtitle(string Path, long Created);
    readonly ConcurrentDictionary<string, LinkedSubtitle> linkedSubtitles = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, (long Size, long Modified, long Created, bool HasTrack)> embedded = new(StringComparer.Ordinal);
    internal event Action? SubtitleLinkChanged;

    // A subtitle opened explicitly in a viewer is available to the other windows in this session.
    internal void LinkSubtitle(string video, string path) {
        linkedSubtitles[video] = new(path, 0);
        Dispatcher.UIThread.Post(() => SubtitleLinkChanged?.Invoke());
    }

    internal bool HasLinkedSubtitle(string video) => linkedSubtitles.ContainsKey(video);

    internal string? FindSubtitleOnDisk(string video) {
        if (linkedSubtitles.TryGetValue(video, out var link) && File.Exists(link.Path)) return link.Path;
        return FolderListing.SubtitleOnDisk(video);
    }

    // The folder reader has already collected the sidecar names and timestamps. Only a view built
    // from records alone may need a new directory listing. Never wake an idle drive for a collection.
    internal Dictionary<string, SubtitleDates> SubtitleIndex(IReadOnlyList<Tile> tiles, List<Tile> pending, CancellationToken stop) {
        var result = new Dictionary<string, SubtitleDates>(StringComparer.Ordinal);
        var folders = new Dictionary<string, FolderListing?>(StringComparer.Ordinal);
        int? last = null;
        foreach (var tile in tiles) {
            stop.ThrowIfCancellationRequested();
            if (!tile.IsVideo || tile.Family == last) continue;
            last = tile.Family;
            if (!folders.TryGetValue(tile.Folder, out var listing)) {
                listing = Listings.Find(tile.Folder);
                if (listing == null && Awake(tile.Folder)) {
                    try { listing = ReadFolder(tile.Folder, false, stop); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
                }
                folders[tile.Folder] = listing;
            }
            string video = tile.Path;
            if (listing != null) {
                foreach (string name in listing.MatchingSubtitles(tile.Name)) {
                    long created = listing.SubtitleCreated?.GetValueOrDefault(name) ?? 0;
                    if (created >= 0) result[video] = result.GetValueOrDefault(video).Include(created);
                }
            }
            // An explicit subtitle may be on a different drive. Do not wake it just
            // to sort the album, or forget the link because it is disconnected.
            if (linkedSubtitles.TryGetValue(video, out var link)) {
                stop.ThrowIfCancellationRequested();
                if (!Awake(link.Path)) {
                    result[video] = result.GetValueOrDefault(video).Include(link.Created);
                } else try {
                    var file = new FileInfo(link.Path);
                    if (file.Exists) {
                        long created = file.CreationTimeUtc.ToFileTimeUtc();
                        result[video] = result.GetValueOrDefault(video).Include(created);
                        if (created != link.Created) linkedSubtitles.TryUpdate(video, new(link.Path, created), link);
                    } else linkedSubtitles.TryRemove(new KeyValuePair<string, LinkedSubtitle>(video, link));
                } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
            if (result.ContainsKey(video)) continue;
            var f = tile.File;
            if (embedded.TryGetValue(video, out var entry) && entry.Size == f.Size && entry.Modified == f.ModifiedFt && entry.Created == f.CreatedFt) {
                if (entry.HasTrack) result[video] = default;
            } else if (FfprobePath != null && Awake(video)) pending.Add(tile);
        }
        return result;
    }

    internal async Task<bool> CheckForTrack(Tile tile, CancellationToken stop) {
        try {
            stop.ThrowIfCancellationRequested();
            var attrs = File.GetAttributes(tile.Path);
            // A background filter must not fetch a cloud placeholder.
            if ((attrs & (FileAttributes.Offline | (FileAttributes)0x00440000)) != 0) return false;
            bool has = (await Tracks(tile.Path, stop).ConfigureAwait(false)).Length > 0;
            stop.ThrowIfCancellationRequested();
            var f = tile.File;
            embedded[tile.Path] = (f.Size, f.ModifiedFt, f.CreatedFt, has);
            return has;
        } catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }
}
