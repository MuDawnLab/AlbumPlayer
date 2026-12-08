using System.IO;
using GanJik.Core;
using GanJik.Data;
using GanJik.Windows;

namespace GanJik.App.Background;

/// <summary>A made file as the screen shows it: its row, its own record, and where it is now.</summary>
/// <param name="Path">The file as Windows names it now; null while its drive is not plugged in or it is in the Recycle Bin.</param>
/// <param name="Name">Its name (known also while its drive is away).</param>
public sealed record MadeFile(MadeRecord Row, ItemRecord? Item, string? Path, string Name) {
    /// <summary>Its drive is not plugged in.</summary>
    public bool Away => Item != null && Item.RecycledUtc == 0 && Path == null;
    /// <summary>It was looked for and not found, or it is in the Recycle Bin.</summary>
    public bool Gone => Item == null || Item.RecycledUtc != 0 || Item.MissingSinceUtc != 0;
    public bool Usable => Path != null && !Gone;
    public string Mark => MadeRules.Mark(Name);
}

// New files that stay tied to their original (the "made" rows): written when a file is made, read from memory by the
// screen. A tie is between the records of two files; the files themselves are never touched here, and nothing here
// asks a sleeping drive for anything.
public sealed partial class Catalog {
    // The folder list's entry of a file (its size, times and file number), from what is in memory.
    (FileEntry? File, bool CaseExact) Listed(string path) {
        string? folder = PathText.Parent(path);
        var listing = folder == null ? null : Listings.Find(folder);
        if (listing == null) return (null, false);
        string name = PathText.NameOf(path);
        foreach (var file in listing.Files) if (string.Equals(file.Name, name, listing.NameComparison)) return (file, listing.CaseSensitive);
        return (null, listing.CaseSensitive);
    }

    /// <summary>
    /// A file was just made from an original (it is on its disk, whole): the two are tied. Behind, one after another;
    /// whoever made the file does not wait for it. The new file gets a record of its own, as an original with a
    /// thumbnail has, so it is followed when it is renamed, moved or sent to the Recycle Bin.
    /// </summary>
    /// <param name="sceneMs">Where in the original (the start of a part); null for a photo.</param>
    public Task NoteMade(string file, string original, MadeHow how, double? sceneMs, double? endMs = null) {
        if (!canWrite || closed || file.Length == 0 || original.Length == 0 || PathText.Same(file, original)) return Task.CompletedTask;
        // (A picture the program keeps for itself, as the one a thumbnail "from outside" was cut from, is nobody's original.)
        if (PathText.IsUnder(original, paths.CoversDir) || PathText.IsUnder(original, paths.TilesDir) || PathText.IsUnder(original, paths.WorkDir)) return Task.CompletedTask;
        return OnRecordsLine(async () => {
            var (stamp, trusted) = await Disk.Run(file, WorkRank.Soon, () => (FileIdentity.Of(file), FileIdentity.IdsTrusted(file))).ConfigureAwait(false);
            if (stamp is not { IsFolder: false } now) return;
            var (sourceEntry, sourceCase) = Listed(original);
            var source = await EnsureItemFor(original, sourceEntry, sourceCase).ConfigureAwait(false);
            if (source == null) return;
            // The smaller copy of a moving picture goes with what that moving picture was made from.
            if (how == MadeHow.Shrunk && model.Made.ByItem(source.Id) is { Tied: true } parent && model.Item(parent.SourceItemId) is { } root) {
                source = root;
                sceneMs = parent.SceneMs;
                endMs = parent.EndMs;
            }
            string name = PathText.NameOf(file);
            var entry = new FileEntry { Name = name, Size = now.Size, ModifiedFt = now.ModifiedFt, CreatedFt = now.CreatedFt, FileId = trusted ? now.FileId : 0, Kind = FileKinds.Of(name) };
            // (An older file's record at this name does not become the new file's.)
            bool exact = Listed(file).CaseExact;
            if (!await MakeRoom(file, entry, exact).ConfigureAwait(false)) return;
            var item = await EnsureItemFor(file, entry, exact, justMade: true).ConfigureAwait(false);
            if (item == null || item.Id == source.Id) return;
            // A record that was made of this very file while it was being written: what it looks like now.
            if (item.Size != entry.Size || item.ModifiedFt != entry.ModifiedFt || item.FileId != entry.FileId || item.MissingSinceUtc != 0) {
                if (await library.NoteItemSeen(item.Id, new FileFacts(entry.Size, entry.ModifiedFt, entry.CreatedFt, entry.FileId)).ConfigureAwait(false)) {
                    long id = item.Id;
                    Swap(m => m.Item(id) is { RecycledUtc: 0 } current
                        ? m.WithItem(current with { Size = entry.Size, ModifiedFt = entry.ModifiedFt, CreatedFt = entry.CreatedFt, FileId = entry.FileId, MissingSinceUtc = 0, Signature = null }) : m);
                }
            }
            var (row, _) = await library.AddMade(new MadeRecord {
                ItemId = item.Id, SourceItemId = source.Id, Kind = MadeRules.KindOf(name), How = how, SceneMs = sceneMs, EndMs = endMs,
            }, justMade: true).ConfigureAwait(false);
            Swap(m => m.WithMade(m.Made.With(row)));
            // Where a file can be told by nothing but what is in it, that is written down while its drive is awake from this.
            if (NumbersDontLast(item.Place, model)) NoteContentSoon(item.Id, 1000);
            if (source.Signature == null && NumbersDontLast(source.Place, model) && Disk.AwakeLately(original)) NoteContentSoon(source.Id, 1500);
        });
    }

    /// <summary>Takes a made file off its original, or ties it again. Only the tie: both files stay where and as they are.</summary>
    public void DetachMade(long madeId, bool off) {
        if (!canWrite) return;
        OnRecordsLine(async () => {
            var row = await library.SetMadeDetached(madeId, off ? Clock.NowUtc() : 0).ConfigureAwait(false);
            if (row != null) Swap(m => m.WithMade(m.Made.With(row)));
        });
    }

    MadeFile ToFile(LibraryModel now, MadeRecord row) {
        var item = now.Item(row.ItemId);
        string? path = item is { RecycledUtc: 0 } ? now.PathOf(item) : null;
        return new MadeFile(row, item, path, item?.Place.Name ?? "");
    }

    /// <summary>What was made from the original of this record and is still tied to it, in the order of its scenes.
    /// From memory alone.</summary>
    public IReadOnlyList<MadeFile> MadeOf(long sourceItemId) {
        var now = model;
        var rows = now.Made.Of(sourceItemId);
        if (rows.Count == 0) return [];
        var files = new List<MadeFile>(rows.Count);
        foreach (var row in rows) if (row.ItemId != 0 && now.Item(row.ItemId) != null) files.Add(ToFile(now, row));
        return files;
    }

    /// <summary>The same for the original at this path (empty when it has no record).</summary>
    public IReadOnlyList<MadeFile> MadeOf(string original, bool caseExact = false) {
        var now = model;
        if (now.Made.IsEmpty || original.Length == 0 || !now.Volumes.TryStore(original, out var place) || now.ItemAt(place, caseExact) is not { } item) return [];
        return MadeOf(item.Id);
    }

    /// <summary>When this file was made from an original and is tied to it: its row and that original's record.</summary>
    public (MadeRecord Row, ItemRecord Source)? MadeFrom(string file, bool caseExact = false) {
        var now = model;
        if (now.Made.IsEmpty || file.Length == 0 || !now.Volumes.TryStore(file, out var place) || now.ItemAt(place, caseExact) is not { } item) return null;
        return now.Made.ByItem(item.Id) is { Tied: true } row && now.Item(row.SourceItemId) is { } source ? (row, source) : null;
    }

    /// <summary>Checks usable made files on their drives' background lines; any whose drive is mounted yet the file is
    /// gone from disk is recorded as missing so it leaves the screen and does not come back as an empty tile.</summary>
    public void CheckMadeMissing(IReadOnlyList<MadeFile> files) {
        if (closed || files.Count == 0) return;
        var toCheck = new List<(long ItemId, string Path)>();
        foreach (var file in files) {
            if (!file.Usable || file.Item is not { Id: > 0 } item || file.Path is not { Length: > 0 } path) continue;
            toCheck.Add((item.Id, path));
        }
        if (toCheck.Count == 0) return;
        foreach (var group in toCheck.GroupBy(x => VolumeQueues.LineOf(x.Path), StringComparer.OrdinalIgnoreCase)) {
            var batch = group.ToList();
            string sample = batch[0].Path;
            _ = Disk.Run(sample, WorkRank.Behind, () => {
                if (closed) return;
                var missing = new List<long>();
                foreach (var (itemId, path) in batch) {
                    if (closed) return;
                    // Guard against a drive that was just unplugged before the volume table noticed.
                    string? root = Path.GetPathRoot(path);
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) {
                        VolumeQueues.Unanswered();
                        continue;
                    }
                    if (!File.Exists(path)) missing.Add(itemId);
                }
                if (missing.Count > 0) NoteMadeMissing(missing);
            });
        }
    }

    void NoteMadeMissing(IReadOnlyList<long> itemIds) {
        if (closed || itemIds.Count == 0) return;
        long since = Clock.NowUtc();
        if (!canWrite) {
            Swap(m => MarkMissingInModel(m, itemIds, since));
            return;
        }
        OnRecordsLine(async () => {
            var still = new List<long>(itemIds.Count);
            var now = model;
            foreach (long id in itemIds)
                if (now.Item(id) is { RecycledUtc: 0, MissingSinceUtc: 0 }) still.Add(id);
            if (still.Count == 0) return;
            await library.NoteItemsMissing(still, since).ConfigureAwait(false);
            Swap(m => MarkMissingInModel(m, still, since));
        });
    }

    static LibraryModel MarkMissingInModel(LibraryModel m, IReadOnlyList<long> itemIds, long since) {
        var updated = new List<ItemRecord>(itemIds.Count);
        foreach (long id in itemIds)
            if (m.Item(id) is { RecycledUtc: 0, MissingSinceUtc: 0 } current)
                updated.Add(current with { MissingSinceUtc = since });
        return updated.Count > 0 ? m.WithItems(updated) : m;
    }

    /// <summary>Where a record's file is now, for a line of text: its path, or the name of the drive that is not plugged in.</summary>
    public (string? Path, string Drive) WhereIs(ItemRecord item) {
        var now = model;
        string? path = item.RecycledUtc == 0 ? now.PathOf(item) : null;
        if (path != null) return (path, "");
        var volume = now.Volumes.Find(item.Place.VolumeId);
        string drive = volume == null ? "" : volume.Label.Length > 0 ? volume.Label : volume.LastLetter.Length > 0 ? volume.LastLetter + ":" : "";
        return (null, drive);
    }

    /// <summary>A moving WebP read whole, on its drive's line, to be handed to a player picture by picture (the player
    /// can't read one by itself). Null: it does not move, it is very big, or it can't be read. Whoever asked disposes of it.</summary>
    public Task<GanJik.Media.Mpv.MovingPicture?> ReadMovingWebp(string path) => Disk.Run(path, WorkRank.Soon, () => {
        try {
            var about = new FileInfo(path);
            return about.Exists && about.Length <= 96L << 20 ? GanJik.Media.Mpv.MovingPicture.Open(File.ReadAllBytes(path)) : null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    });

    // ----- files made before the records knew of such files -----

    /// <summary>For the checks: how many files the last look tied by their names.</summary>
    internal int LastTiedByNameForChecks { get; private set; }

    // Folder lists that are in memory are gone through for names GanJik gives the files it makes (the original's name and
    // the scene's time); a file whose original is certain (one file of that name in the folder above the "edits" folder,
    // or beside it) is tied to it. Only the lists in memory: no folder is read and no drive is asked. With two files of
    // the name, or none, nothing is tied. A file that has a row (tied when it was made, or taken off by the person) is
    // left alone. Never on the screen thread.
    void TieByName(IEnumerable<FolderListing> listings) {
        if (!canWrite || closed) return;
        var now = model;
        var found = new List<LibraryStore.FoundMade>();
        foreach (var listing in listings) {
            if (listing.Files.Count == 0 || listing.Path.Contains(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) continue;
            bool sub = MadeNames.IsSubfolder(PathText.NameOf(listing.Path));
            FolderListing? parent = null;
            StoredPath place = default, above = default;
            bool placed = false;
            foreach (var file in listing.Files) {
                if (MadeNames.Parse(file.Name) is not { } parsed || MadeRules.KindOf(file.Name) == MadeKind.Unknown) continue;
                // ("photo_edited.jpg" beside a photo may be any program's: it is tied only in GanJik's own folder for new files.)
                bool byOldApp = parsed.OnlyEdited && !sub;
                if (byOldApp && oldFolders.Count == 0) continue;
                if (!placed) {
                    if (!now.Volumes.TryStore(listing.Path, out place)) break;
                    placed = true;
                    if (sub && PathText.Parent(listing.Path) is { } up && Listings.Find(up) is { } upper && now.Volumes.TryStore(up, out above)) parent = upper;
                }
                // (The old app made such files beside its photos: in the folders it had, for those who brought things over from it.)
                if (byOldApp && !OldAppMade(place, file)) continue;
                var here = place.Child(file.Name);
                if (now.ItemAt(here, listing.CaseSensitive) is { } have && (now.Made.ByItem(have.Id) != null || !MayBeSame(have, file))) continue;
                if (now.RecycledFrom(here).Count > 0) continue;
                // A scene's picture or a moving picture was made from the file of that name in the folder above the
                // "edits" folder; anywhere else, and for a smaller copy, from the one beside it.
                FileEntry? original;
                FolderListing from;
                StoredPath at;
                if (sub && !parsed.Shrunk) {
                    if (parent == null) continue;
                    (original, from, at) = (MadeNames.OriginalAmong(parsed, file.Name, parent.Files, parent.NameComparison), parent, above);
                } else (original, from, at) = (MadeNames.OriginalAmong(parsed, file.Name, listing.Files, listing.NameComparison), listing, place);
                if (original == null || now.RecycledFrom(at.Child(original.Name)).Count > 0) continue;
                // (An older file's record at one of the two places: nothing is tied to it for the name alone.)
                if (now.ItemAt(at.Child(original.Name), from.CaseSensitive) is { } its && !MayBeSame(its, original)) continue;
                found.Add(new LibraryStore.FoundMade(
                    RecordFor(here, file, listing.CaseSensitive), RecordFor(at.Child(original.Name), original, from.CaseSensitive),
                    new MadeRecord {
                        Kind = MadeRules.KindOf(file.Name), How = parsed.Shrunk ? MadeHow.Shrunk : MadeHow.FoundByName, SceneMs = parsed.SceneMs,
                        CreatedUtc = file.CreatedFt > 0 ? Math.Max(1, DateTimeOffset.FromFileTime(file.CreatedFt).ToUnixTimeMilliseconds()) : 0,
                    }));
            }
        }
        if (found.Count == 0) return;
        // (A moving picture before its smaller copy: the copy goes with what the moving picture was made from.)
        found.Sort((a, b) => (a.Made.How == MadeHow.Shrunk).CompareTo(b.Made.How == MadeHow.Shrunk));
        OnRecordsLine(async () => {
            int tied = 0;
            for (int at = 0; at < found.Count && !closed; at += 200) {
                var (items, rows) = await library.AddFoundMade(found.GetRange(at, Math.Min(200, found.Count - at))).ConfigureAwait(false);
                tied += rows.Count;
                if (items.Count == 0 && rows.Count == 0) continue;
                // (Records that are in memory already stay the ones in memory: they may have been moved meanwhile.)
                Swap(m => m.WithItems(items.Where(i => m.Item(i.Id) == null).ToList()).WithMade(m.Made.With(rows)));
            }
            LastTiedByNameForChecks = tied;
        });
    }

    static ItemRecord RecordFor(StoredPath place, FileEntry file, bool caseExact) => new() {
        Place = place, Size = file.Size, ModifiedFt = file.ModifiedFt, CreatedFt = file.CreatedFt, FileId = file.FileId,
        Kind = (ItemKind)(int)FileKinds.Of(file.Name), Width = file.Width, Height = file.Height, CaseExact = caseExact,
    };

    // A folder was just read: its own files, and those of an "edits" folder inside it that is in memory.
    void TieByNameAround(string path, FolderListing listing) {
        if (!canWrite || closed) return;
        var lists = new List<FolderListing> { listing };
        foreach (var folder in listing.Folders)
            if (MadeNames.IsSubfolder(folder.Name) && Listings.Find(PathText.Join(path, folder.Name)) is { } inner) lists.Add(inner);
        TieByName(lists);
    }

    // Once after the start, when every remembered list is in memory and the drives have answered.
    void TieByNameAll() {
        try { TieByName(Listings.All.ToList()); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }
}
