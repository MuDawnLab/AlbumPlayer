using System.Collections.Concurrent;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// On a drive that makes up its file numbers (exFAT, FAT32, a network folder) a file that was renamed or moved by another
// program is known only by what is in it (the old app's OriginalLocator: FoundBeside, Nearby, Indexed). What is in an
// original is written down while its drive is read anyway: when a thumbnail is made of it and when it is opened. Looking
// for a lost one goes through the folder lists in memory and no others: no folder is read for it and no sleeping drive is
// woken. Only files of its size and kind on a drive that is awake are read, in the last place of the drive's line.
public sealed partial class Catalog {
    sealed record Signed(LibraryModel Model, Dictionary<long, List<ItemRecord>> BySize, Dictionary<StoredPath, List<ItemRecord>> ByFolder);
    volatile Signed? signed;
    readonly SemaphoreSlim contentLine = new(1);
    // What was read of other files in this run, so that none is read twice.
    readonly ConcurrentDictionary<string, (long Size, long ModifiedFt, byte[] Content)> contents = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<long, byte> contentAsked = new();

    sealed record Alike(string Path, FileEntry File, bool CaseExact);

    static bool NumbersDontLast(StoredPath place, LibraryModel now) =>
        place.IsNetwork || now.Volumes.Mounted(place.VolumeId) is { FileIdsTrusted: false };

    static bool FoundByContent(ItemRecord item, LibraryModel now) =>
        item.Signature != null && item.Size > 0 && (item.RecycledUtc == 0 || item.GaveWay) && NumbersDontLast(item.Place, now);

    Signed SignedNow() {
        var now = model;
        if (signed is { } have && ReferenceEquals(have.Model, now)) return have;
        var made = new Signed(now, new(), new());
        foreach (var item in now.Items) {
            if (!FoundByContent(item, now)) continue;
            if (!made.BySize.TryGetValue(item.Size, out var sizes)) made.BySize[item.Size] = sizes = new(1);
            sizes.Add(item);
            var folder = item.Place.Parent;
            if (!made.ByFolder.TryGetValue(folder, out var here)) made.ByFolder[folder] = here = new(1);
            here.Add(item);
        }
        return signed = made;
    }

    // ----- what is in an original is written down -----

    /// <summary>The large view has this file on screen (its drive was just read). Called on the screen thread: only what
    /// is in memory is asked here, the rest is done behind, a moment later.</summary>
    public void NoteOpened(string path, FileEntry? file, bool caseExact) {
        if (!canWrite || closed || files == null) return;
        var now = model;
        if (!now.Volumes.TryStore(path, out var place) || !NumbersDontLast(place, now) || now.ItemAt(place, caseExact) is not { } item) return;
        if (item.Signature != null && (file == null || file.Size == item.Size && file.ModifiedFt == item.ModifiedFt)) return;
        NoteContentSoon(item.Id, 3000);
    }

    /// <summary>The large view could not open this file: it may have been renamed or moved. Called on the screen thread.</summary>
    public void NoteNotOpened(string path, bool caseExact) {
        if (!canWrite || closed) return;
        var now = model;
        if (now.Volumes.TryStore(path, out var place) && now.ItemAt(place, caseExact) is { } item && FoundByContent(item, now)) _ = LookForMoved([item.Id]);
    }

    /// <param name="whenIdle">Not before the file work is done and while no video plays (what came by the file work is read
    /// after it, so nothing it sends waits for this).</param>
    void NoteContentSoon(long itemId, int afterMs, bool whenIdle = false) {
        if (!contentAsked.TryAdd(itemId, 0)) return;
        _ = Task.Run(async () => {
            try {
                await Task.Delay(afterMs, sweepStop.Token).ConfigureAwait(false);
                while (whenIdle && (files?.Busy == true || Playing.Busy)) await Task.Delay(1000, sweepStop.Token).ConfigureAwait(false);
                if (model.Item(itemId) is { RecycledUtc: 0 } item && model.PathOf(item) is { } path)
                    await Disk.Run(path, WorkRank.Behind, () => NoteContent(itemId, path)).ConfigureAwait(false);
            } catch (OperationCanceledException) { }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            finally { contentAsked.TryRemove(itemId, out _); }
        });
    }

    // Records the file work brought to a drive where file numbers don't last (exFAT, FAT32, a network place), of files told by
    // nothing there but their content, which they do not have yet (they came from a drive where numbers last): it is read behind,
    // on that drive's own line, after the file work and while no video plays. Without it, a file renamed or moved there by
    // another program afterwards could not be followed. (The old app read it at once after every move: Move.cs, OriginalLocator.Remember.)
    void SignArrived(IEnumerable<ItemRecord> moved) {
        if (!canWrite || closed) return;
        var now = model;
        foreach (var item in moved)
            if (item is { RecycledUtc: 0, Signature: null, Size: > 0 } && NumbersDontLast(item.Place, now)) NoteContentSoon(item.Id, 3000, whenIdle: true);
    }

    // On the worker of the file's drive.
    void NoteContent(long itemId, string path) {
        var now = model;
        if (closed || now.Item(itemId) is not { RecycledUtc: 0 } item || !NumbersDontLast(item.Place, now) || !PathText.Same(now.PathOf(item), path)) return;
        // Only when the file that is there is this original (another one may have its name by now). One that was saved
        // again where it is has its facts renewed, and what is in it with them.
        var check = OriginalFinder.Check(item, now.Volumes);
        if (check.State is not (OriginalState.There or OriginalState.Edited)) return;
        item = OriginalFinder.Note(library, this, check).GetAwaiter().GetResult() ?? item;
        if (item.Signature != null) return;
        byte[] content = OriginalFinder.Signature(path);
        // (Written to while it was read: the next time it is opened.)
        if (FileIdentity.Of(path) is not { IsFolder: false } after || after.Size != item.Size || after.ModifiedFt != item.ModifiedFt) return;
        // Put on the record as it is in memory now, not on the one that was read before the file was: the file may have
        // been moved or changed by then, and the older record would have taken its old place back in memory (the records
        // on disk were right, and so was memory after the next start).
        if (library.NoteItemSignature(item.Id, content).GetAwaiter().GetResult())
            Swap(m => m.Item(item.Id) is { RecycledUtc: 0 } current ? m.WithItem(current with { Signature = content }) : m);
    }

    // ----- a lost one is looked for -----

    // A folder was just read from its disk (never on the screen thread). The records it has something to say about: those
    // of files that are no longer in it, and those of files elsewhere that one of its files may be.
    List<long> LostAround(string path, FolderListing listing) {
        var found = new List<long>();
        if (!canWrite || closed || files == null || path.Contains(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) return found;
        var known = SignedNow();
        if (known.BySize.Count == 0 || !known.Model.Volumes.TryStore(path, out var place)) return found;
        if (known.ByFolder.TryGetValue(place, out var from)) {
            var names = new Dictionary<string, long>(listing.Files.Count, listing.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            foreach (var file in listing.Files) names[file.Name] = file.Size;
            foreach (var item in from)
                if (!names.TryGetValue(item.Place.Name, out long size) || size != item.Size && !OriginalRules.SizeNear(item.Place.Name, item.Size, size)) found.Add(item.Id);
        }
        foreach (var file in listing.Files) {
            if (!known.BySize.TryGetValue(file.Size, out var sizes)) continue;
            var here = place.Child(file.Name);
            if (known.Model.ItemAt(here, listing.CaseSensitive) != null) continue;
            // (On this drive it is asked whether the other is still there, for the list of its folder may be old; on another
            // one, which may be asleep, that list has to do.)
            foreach (var item in sizes)
                if (OriginalRules.SameKindOfName(file.Name, item.Place.Name) && (item.Place.VolumeId == place.VolumeId || !ListedAt(item, known.Model))) found.Add(item.Id);
        }
        return found;
    }

    // The folder list in memory, read in this run, has a file at the record's place.
    bool ListedAt(ItemRecord item, LibraryModel now) {
        // (What is at the place it gave up is another file.)
        if (item.GaveWay) return false;
        string? path = now.PathOf(item);
        if (path == null || PathText.Parent(path) is not { } folder || Listings.Find(folder) is not { Remembered: false } listing) return false;
        foreach (var file in listing.Files) if (string.Equals(file.Name, item.Place.Name, listing.NameComparison)) return file.Size == item.Size || OriginalRules.SizeNear(file.Name, item.Size, file.Size);
        return false;
    }

    // A moment later: a program that saves a file or moves several has it at neither place, or at both, meanwhile, and a
    // folder sent to the Recycle Bin is not noted as such yet.
    void LookSoon(string path, IReadOnlyCollection<long> ids) {
        if (ids.Count == 0) return;
        string line = VolumeQueues.LineOf(path);
        _ = Task.Run(async () => {
            try {
                await Task.Delay(ContentWaitMs, sweepStop.Token).ConfigureAwait(false);
                await FollowByContent(ids, line).ConfigureAwait(false);
            } catch (OperationCanceledException) { }
        });
    }

    /// <summary>How long is waited before a lost original is looked for.</summary>
    public int ContentWaitMs { get; set; } = 2500;

    /// <summary>Looks for the originals of these records by what is in them, if they are lost (asked when the person opens
    /// one). The records in memory have caught up when the task ends.</summary>
    public Task LookForMoved(IReadOnlyCollection<long> itemIds) => Task.Run(async () => {
        var now = model;
        var lost = itemIds.Select(now.Item).Where(i => i != null && FoundByContent(i, now)).Select(i => i!).ToList();
        foreach (var group in lost.GroupBy(i => VolumeQueues.LineOf(now.PathOf(i) ?? ""), StringComparer.OrdinalIgnoreCase))
            await FollowByContent(group.Select(i => i.Id).ToList(), group.Key).ConfigureAwait(false);
        Task flush;
        lock (recordsFlushGate) flush = recordsFlush;
        await flush.ConfigureAwait(false);
    });

    /// <param name="line">The line of the drive that was read just now.</param>
    async Task FollowByContent(IReadOnlyCollection<long> ids, string line) {
        if (!canWrite || closed || !restLoaded || files == null) return;
        bool entered = false;
        try {
            await contentLine.WaitAsync(sweepStop.Token).ConfigureAwait(false);
            entered = true;
            var now = model;
            var lost = ids.Distinct().Select(now.Item).Where(i => i != null && FoundByContent(i, now)).Select(i => i!).ToList();
            if (lost.Count == 0) return;
            var alike = AlikeInMemory(lost, now);
            foreach (var item in lost) {
                // (A file the queue is sending is at neither place for a moment, and its record is the queue's to bring along.)
                if (closed || files.Busy) return;
                if (alike.TryGetValue(item.Id, out var candidates)) await FollowOne(item, candidates, line).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) { }
        catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        finally { if (entered) contentLine.Release(); }
    }

    // Every file in the lists in memory that may be one of these: the same size and kind. First those in the folder the
    // original was in (FoundBeside), then those on its drive (Nearby), then the others that are remembered (Indexed).
    Dictionary<long, List<Alike>> AlikeInMemory(IReadOnlyList<ItemRecord> lost, LibraryModel now) {
        var bySize = lost.GroupBy(i => i.Size).ToDictionary(g => g.Key, g => g.Select(i => (Item: i, Path: now.PathOf(i) ?? "")).ToList());
        var found = new Dictionary<long, List<(int Rank, Alike File)>>();
        foreach (var listing in Listings.All) {
            if (listing.Path.Contains(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var file in listing.Files) {
                if (!bySize.TryGetValue(file.Size, out var items)) continue;
                string path = PathText.Join(listing.Path, file.Name);
                foreach (var (item, old) in items) {
                    if (!OriginalRules.SameKindOfName(file.Name, item.Place.Name)) continue;
                    if (listing.CaseSensitive ? string.Equals(path, old, StringComparison.Ordinal) : PathText.Same(path, old)) continue;
                    int rank = PathText.Same(listing.Path, PathText.Parent(old) ?? "") ? 0
                        : string.Equals(VolumeQueues.LineOf(path), VolumeQueues.LineOf(old), StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                    if (!found.TryGetValue(item.Id, out var list)) found[item.Id] = list = new(1);
                    list.Add((rank, new Alike(path, file, listing.CaseSensitive)));
                }
            }
        }
        return found.ToDictionary(p => p.Key, p => p.Value.OrderBy(f => f.Rank).Select(f => f.File).ToList());
    }

    // The covers and tags of this record go to the one file that holds the same. Two such files, or one that can't be
    // looked at now (its drive may be asleep), and everything stays as it is.
    async Task FollowOne(ItemRecord item, IReadOnlyList<Alike> candidates, string line) {
        var now = model;
        string? old = now.PathOf(item);
        if (old == null || IsGoing(old) || Guard.Holds(old)) return;
        bool Awake(string path) => string.Equals(VolumeQueues.LineOf(path), line, StringComparison.OrdinalIgnoreCase) || Disk.AwakeLately(path);
        if (Awake(old)) {
            if (!await Disk.Run(old, WorkRank.Behind, () => IsLost(item, old)).ConfigureAwait(false)) return;
        } else if (item.MissingSinceUtc == 0 || ListedAt(item, now)) return;
        Alike? match = null;
        foreach (var candidate in candidates) {
            if (await SameContent(item, candidate, Awake).ConfigureAwait(false) is not { } same) return;
            if (!same) continue;
            if (match != null) return;
            match = candidate;
        }
        if (match == null || IsGoing(match.Path) || Guard.Holds(match.Path) || !now.Volumes.TryStore(match.Path, out var here)) return;
        var stamp = await Disk.Run(match.Path, WorkRank.Behind, () => FileIdentity.Of(match.Path)).ConfigureAwait(false);
        if (stamp is not { IsFolder: false } there || there.Size != item.Size) return;
        // The record as it is now: file work may have moved it meanwhile. And another original's record keeps its place.
        if (closed || files!.Busy || model.Item(item.Id) is not { } current || current.RecycledUtc != item.RecycledUtc || !current.Place.Equals(item.Place) || model.ItemAt(here, match.CaseExact) != null) return;
        // (One that gave way is not the record of its place any more.)
        if (!item.GaveWay && (await library.ItemAt(item.Place).ConfigureAwait(false) is not { } written || written.Id != item.Id)) return;
        ulong number = NumbersDontLast(here, now) ? 0 : there.FileId;
        var followed = await library.FollowItem(item.Id, here, new FileFacts(there.Size, there.ModifiedFt, there.CreatedFt, number)).ConfigureAwait(false);
        if (followed != null) ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = [followed] });
    }

    // Nothing is at its place any more and its drive is there, or what is there is certainly another file.
    bool IsLost(ItemRecord item, string path) {
        if (FileIdentity.NothingAt(path)) return DriveIsThere(path, item.Place);
        if (FileIdentity.Of(path) is not { IsFolder: false } there) return false;
        // (The new file it gave way to may be the same to the last byte: it has a record of its own.)
        if (item.GaveWay && model.ItemAt(item.Place, item.CaseExact) is { } its && OriginalRules.LooksSame(its, there.Size, there.ModifiedFt, there.CreatedFt, 0)) return true;
        return OriginalFinder.Check(item, model.Volumes).State == OriginalState.Missing;
    }

    bool DriveIsThere(string path, StoredPath place) =>
        place.IsNetwork ? Path.GetPathRoot(path) is { Length: > 0 } root && Directory.Exists(root) : SameVolumeNow(path, place);

    // Null: that can't be told now.
    async Task<bool?> SameContent(ItemRecord item, Alike file, Func<string, bool> awake) {
        var now = model;
        bool placed = now.Volumes.TryStore(file.Path, out var place);
        // Known without reading it: from its own record, or from a look earlier in this run.
        if (placed && now.ItemAt(place, file.CaseExact) is { Signature: { } own } record && record.Size == file.File.Size && record.ModifiedFt == file.File.ModifiedFt)
            return own.AsSpan().SequenceEqual(item.Signature);
        if (contents.TryGetValue(file.Path, out var seen) && seen.Size == file.File.Size && seen.ModifiedFt == file.File.ModifiedFt)
            return seen.Content.AsSpan().SequenceEqual(item.Signature);
        if (!awake(file.Path)) return null;
        return await Disk.Run(file.Path, WorkRank.Behind, () => {
            try {
                if (FileIdentity.Of(file.Path) is not { IsFolder: false } stamp)
                    return placed && FileIdentity.NothingAt(file.Path) && DriveIsThere(file.Path, place) ? false : (bool?)null;
                if (stamp.Size != item.Size) return false;
                byte[] content = OriginalFinder.Signature(file.Path);
                contents[file.Path] = (stamp.Size, stamp.ModifiedFt, content);
                return content.AsSpan().SequenceEqual(item.Signature);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
        }).ConfigureAwait(false);
    }
}
