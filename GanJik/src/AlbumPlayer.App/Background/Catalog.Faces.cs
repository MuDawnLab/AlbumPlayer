using System.Collections.Concurrent;
using System.IO;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Background;

// What the rest of the program has to do with finding people by face: the store of what was found (its own file, opened only
// for who looked for faces once), the tags that names become, and what changes about the files and the tags meanwhile. The
// search itself is FaceSearch, which lives as long as its window is open.
public sealed partial class Catalog {
    readonly Lock facesGate = new();
    FaceStore? faceStore;
    Task<FaceStore?>? faceOpening;
    Task facesLine = Task.CompletedTask;
    volatile FaceSearch? faceSearch;

    /// <summary>For the window about faces: a search of its own (screen thread). Closed with the window.</summary>
    internal FaceSearch NewFaceSearch() => faceSearch = new FaceSearch(this, library, cache);
    internal void FaceSearchEnded(FaceSearch search) { if (ReferenceEquals(faceSearch, search)) faceSearch = null; }

    /// <summary>What was found so far. Null: nobody looked for faces yet (and it is not to be made).</summary>
    internal Task<FaceStore?> FaceStoreNow(bool make) {
        lock (facesGate) {
            if (faceOpening != null) return faceOpening;
            if (closed) return Task.FromResult<FaceStore?>(null);
            return faceOpening = Open();
        }
        async Task<FaceStore?> Open() {
            await Task.Yield();
            try {
                if (!make && !await Task.Run(() => File.Exists(paths.FacesDb)).ConfigureAwait(false)) { lock (facesGate) faceOpening = null; return null; }
                string birth = await library.Birth().ConfigureAwait(false);
                var store = new FaceStore(paths.FacesDb, birth);
                lock (facesGate) faceStore = store;
                await store.Opened.ConfigureAwait(false);
                return store;
            } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) {
                ErrorLog.Quiet(problem);
                lock (facesGate) faceOpening = null;
                return null;
            }
        }
    }

    /// <summary>Closes any open FaceStore cleanly so a backup restore can adopt faces.sqlite without file locks.</summary>
    internal Task CloseFacesForRestore() => OnFacesLine(async () => {
        faceSearch?.Stop();
        FaceStore? store;
        lock (facesGate) { store = faceStore; faceStore = null; faceOpening = null; }
        if (store != null) { store.Close(); await store.Closed.ConfigureAwait(false); }
    });

    /// <summary>All face information goes: the file itself is deleted, with everything in it. The tags stay.</summary>
    internal async Task<bool> DeleteFaces() {
        bool gone = false;
        await OnFacesLine(async () => {
            FaceStore? store;
            lock (facesGate) { store = faceStore; faceStore = null; faceOpening = null; }
            if (store != null) { store.Close(); await store.Closed.ConfigureAwait(false); }
            gone = await Task.Run(() => {
                foreach (string file in FaceStore.FilesOf(paths.FacesDb)) File.Delete(file);
                return !File.Exists(paths.FacesDb);
            }).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return gone;
    }

    // What has to be written about faces goes one after another (a file that is renamed twice is followed in that order).
    Task OnFacesLine(Func<Task> work) {
        lock (facesGate)
            return facesLine = facesLine.ContinueWith(async _ => {
                try { await work().ConfigureAwait(false); }
                catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    internal Task FacesLineForChecks { get { lock (facesGate) return facesLine; } }

    void OnFaces(Func<FaceStore, Task> write, Action<FaceSearch>? tell) => OnFacesLine(async () => {
        // (Nothing happens for who never looked for faces.)
        if (await FaceStoreNow(make: false).ConfigureAwait(false) is not { } store || await store.Opened.ConfigureAwait(false) != DbOpenState.Ready) return;
        await write(store).ConfigureAwait(false);
        if (tell != null && faceSearch is { } search) Dispatcher.UIThread.Post(() => tell(search));
    });

    /// <summary>A tag has another name, or (null) is gone: so has the person, or they are forgotten (the old app's FaceNames).</summary>
    void FacesRenamed(string name, string? newName) => OnFaces(store => store.Rename(name, newName), search => search.Renamed(name, newName));

    // Files that were moved or renamed here: what was found about them goes along.
    void FacesWent(IReadOnlyList<FileWent> files) => OnFaces(store => store.FilesWent(files), search => search.LoadSoon());

    void FacesFolderWent(LibraryModel before, string from, string to) {
        if (before.Volumes.TryStore(from, out var was) && model.Volumes.TryStore(to, out var now)) OnFaces(store => store.FolderWent(was, now), search => search.LoadSoon());
    }

    // A folder was taken out of GanJik: what was found in the tile pictures of its files goes as they do, except where the person
    // said something of a face.
    void FacesOfRemovedFolder(StoredPath folder) {
        var still = model.Shelf.Select(f => f.Place).ToList();
        OnFaces(store => store.DeleteUnjudgedUnder(folder, still), search => search.LoadSoon());
    }

    void CloseFaces() {
        faceSearch?.Stop();
        FaceStore? store;
        lock (facesGate) store = faceStore;
        store?.Close();
    }

    /// <summary>Done when the file about faces is closed (at once when it was never opened).</summary>
    internal Task FacesClosed { get { lock (facesGate) return faceStore?.Closed ?? Task.CompletedTask; } }

    // ----- names become tags -----

    /// <summary>The record of the original a file's people are tags of: of a new file made from an original, the original's.</summary>
    internal static long FaceOwner(LibraryModel now, long itemId) =>
        itemId != 0 && now.Made.ByItem(itemId) is { Tied: true } row && now.Item(row.SourceItemId) is { RecycledUtc: 0, MissingSinceUtc: 0 } ? row.SourceItemId : itemId;

    /// <summary>
    /// Puts a tag on the originals of these pictures (or takes it off). A file without a record gets one when a tag is put on it,
    /// the very one it gets when the tag is put on it in the album. Comes back: the record of each tile's file.
    /// </summary>
    internal async Task<Dictionary<FacePicture, long>> TagFaces(IReadOnlyCollection<FacePicture> pictures, string tag, bool on) {
        var records = new Dictionary<FacePicture, long>();
        string name = TagTable.Clean(tag);
        if (!canWrite || name.Length == 0 || pictures.Count == 0) return records;
        await OnRecordsLine(async () => {
            var now = model;
            var missing = new List<FacePicture>();
            foreach (var p in pictures) {
                long id = p.Kind == FacePictureKind.Cover ? now.Cover(p.CoverId)?.ItemId ?? 0
                    : p.ItemId != 0 && now.Item(p.ItemId) != null ? p.ItemId : now.ItemAt(p.Place, p.CaseExact)?.Id ?? 0;
                // (The list of its folder says that the file is not the one the record of its place is of: looked at below.)
                if (id != 0 && on && p.Kind == FacePictureKind.Tile && now.Item(id) is { } its && EntryFor(p) is { } seen && !LooksSame(its, seen)) { missing.Add(p); continue; }
                if (id != 0) records[p] = id; else if (on && p.Kind == FacePictureKind.Tile) missing.Add(p);
            }
            // (A file that was in the Recycle Bin and is back has its record, and is asked for one by one as everywhere. All the
            // others are written in one go: a person may be in thousands of files.)
            foreach (var p in missing.Where(p => p.Path != null && (now.RecycledFrom(p.Place).Count > 0 || now.ItemAt(p.Place, p.CaseExact) != null)).ToList()) {
                if ((await EnsureItemFor(p.Path!, EntryFor(p), p.CaseExact).ConfigureAwait(false))?.Id is { } id) records[p] = id;
                missing.Remove(p);
            }
            if (missing.Count > 0) {
                var made = await library.EnsureItems(missing.Select(p => {
                    var file = EntryFor(p);
                    return new ItemRecord { Place = p.Place, Size = p.Size, ModifiedFt = p.ModifiedFt, CreatedFt = file?.CreatedFt ?? 0, FileId = file?.FileId ?? 0, Kind = (ItemKind)(int)FileKinds.Of(p.Name),
                        Width = file?.Width ?? 0, Height = file?.Height ?? 0, CaseExact = p.CaseExact };
                }).ToList()).ConfigureAwait(false);
                for (int i = 0; i < missing.Count; i++) records[missing[i]] = made[i].Id;
                Swap(m => m.WithItems(made.Where(i => m.Item(i.Id) == null).DistinctBy(i => i.Id).ToList()));
            }
            now = model;
            var owners = records.Values.Select(id => FaceOwner(now, id)).Where(id => id != 0).ToHashSet();
            if (owners.Count == 0) return;
            name = now.Tags.SpellingOf(name);
            if (on) await library.TagItems(owners, name).ConfigureAwait(false); else await library.UntagItems(owners, name).ConfigureAwait(false);
            Swap(m => m.WithTags(on ? m.Tags.With(owners, name) : m.Tags.Without(owners, name)));
        }).ConfigureAwait(false);
        return records;
    }

    // The file as its folder's list in memory has it, if it still is the one that was looked at.
    FileEntry? EntryFor(FacePicture p) => p.Path != null && Listed(p.Path).File is { } file && file.Size == p.Size && file.ModifiedFt == p.ModifiedFt ? file : null;

    // ----- tile pictures that are not on C: yet, made because the person asked for it -----

    sealed class TilesForFaces {
        public readonly ConcurrentDictionary<string, ConcurrentQueue<TileWant>> Lines = new(StringComparer.OrdinalIgnoreCase);
        public required Action<TileWant> Ended;
        public required CancellationToken Stop;
    }

    volatile TilesForFaces? faceTiles;

    /// <summary>
    /// Tile pictures are made on C: for these files, each drive's by its own worker, after whatever is on screen, and none while a
    /// video plays. (It is the work that is done ahead when nothing else is going on; here the person asked for it, so a sleeping
    /// drive is read too.) <paramref name="ended"/> is told of each, made or not, on a worker thread.
    /// </summary>
    internal void MakeTilesForFaces(IEnumerable<TileWant> wants, Action<TileWant> ended, CancellationToken stop) {
        var work = new TilesForFaces { Ended = ended, Stop = stop };
        foreach (var want in wants) work.Lines.GetOrAdd(VolumeQueues.LineOf(want.Path), _ => new()).Enqueue(want);
        faceTiles = work;
        Tiles.AheadEnded -= FaceTileEnded;
        Tiles.AheadEnded += FaceTileEnded;
        NudgeFaceTiles();
    }

    /// <summary>One that could not be made just now is tried again after the others.</summary>
    internal void MakeFaceTileLater(TileWant want) {
        if (faceTiles is { } work) work.Lines.GetOrAdd(VolumeQueues.LineOf(want.Path), _ => new()).Enqueue(want);
    }

    internal void NoMoreFaceTiles() {
        faceTiles = null;
        Tiles.AheadEnded -= FaceTileEnded;
    }

    /// <summary>The workers look whether there is something to do (they wait while a video plays).</summary>
    internal void NudgeFaceTiles() {
        if (faceTiles is not { } work || Playing.Busy) return;
        foreach (var (line, left) in work.Lines) if (!left.IsEmpty) Tiles.NudgeAhead(line.Length == 1 ? line + @":\" : line);
    }

    void FaceTileEnded(TileWant want) => faceTiles?.Ended(want);

    TileWant? NextTileForFaces(string line) =>
        faceTiles is { } work && !work.Stop.IsCancellationRequested && !Playing.Busy && work.Lines.TryGetValue(line, out var left) && left.TryDequeue(out var want) ? want : null;
}
