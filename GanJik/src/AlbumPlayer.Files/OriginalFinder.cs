using System.Security.Cryptography;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

public enum OriginalState {
    /// <summary>Where its record says, and still the same file.</summary>
    There,
    /// <summary>Renamed or moved on its drive (found by its file number): the record follows it.</summary>
    Followed,
    /// <summary>Saved again where it is (turned, its tags edited): still this original, with new facts.</summary>
    Edited,
    /// <summary>Not found.</summary>
    Missing,
    /// <summary>Its drive is not plugged in (or can't be told apart): nothing is concluded.</summary>
    DriveAway,
}

/// <summary>What was found out about one original. <see cref="Path"/> is where it is now (null when not found),
/// <see cref="Facts"/> what it looks like there.</summary>
public sealed record OriginalCheck(ItemRecord Item, OriginalState State, string? Path = null, FileFacts? Facts = null);

/// <summary>
/// Finds the originals of covers again (the old app's OriginalLocator.Resolve): a file renamed or moved inside
/// its drive is known by its file number, a file edited where it is by the size rule, a file on a drive without
/// lasting numbers by its content signature. Looking never changes a file.
/// May wait for a sleeping drive: never on the screen thread, and at the start of the program only after the
/// first screen is up, slowly.
/// </summary>
public static class OriginalFinder {
    /// <summary>
    /// A signature of a file's content: all of it up to 8 MB, eight pieces of 64 KB spread over a bigger file (so
    /// a video of many gigabytes costs no more than a photo).
    /// </summary>
    public static byte[] Signature(string path) {
        IoGuard.AssertOffUi();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var hash = SHA256.Create();
        if (file.Length <= 8 * 1024 * 1024) return hash.ComputeHash(file);
        var block = new byte[65536];
        for (int i = 0; i < 8; i++) {
            file.Position = (file.Length - block.Length) / 7 * i;
            int used = 0;
            while (used < block.Length) {
                int count = file.Read(block, used, block.Length - used);
                if (count == 0) throw new EndOfStreamException();
                used += count;
            }
            hash.TransformBlock(block, 0, used, block, 0);
        }
        hash.TransformFinalBlock([], 0, 0);
        return hash.Hash!;
    }

    static FileFacts FactsOf(FileStamp stamp, bool trusted) => new(stamp.Size, stamp.ModifiedFt, stamp.CreatedFt, trusted ? stamp.FileId : 0);

    /// <summary>Looks where one original is now. Only looks: the records are the caller's to bring up to date
    /// (<see cref="Note"/>).</summary>
    public static OriginalCheck Check(ItemRecord item, VolumeTable table, Func<string, bool>? trustIds = null) {
        IoGuard.AssertOffUi();
        trustIds ??= FileIdentity.IdsTrusted;
        string? path = table.FullPath(item.Place);
        if (path == null) return new OriginalCheck(item, OriginalState.DriveAway);
        string? root = Path.GetPathRoot(path);
        if (!string.IsNullOrEmpty(root) && !Directory.Exists(root)) return new OriginalCheck(item, OriginalState.DriveAway);
        bool trusted = trustIds(path);
        var now = FileIdentity.Of(path);
        // Another disk on the letter the records know the original's drive by (the table of drives is a moment old, and at the
        // start only assumed from last time): whatever is at that place there, nothing of it is this original's, and the record
        // is left as it is (the old app's EditedInPlace and SameDriveAsBefore). Asked of the file, or of the drive's top folder.
        if (OtherDisk(item, table, now ?? (string.IsNullOrEmpty(root) ? null : FileIdentity.Of(root)))) return new OriginalCheck(item, OriginalState.DriveAway);
        if (item.RecycledUtc != 0) {
            // It went to the Recycle Bin. A file that is at its place now is the original only when it is certain to be
            // that very file (restored): never because it has the name and about the size.
            if (now is { IsFolder: false } back && CertainlySame(item, path, back, trusted)) return new OriginalCheck(item, OriginalState.There, path, FactsOf(back, trusted));
            if (trusted && item.FileId != 0 && table.Mounted(item.Place.VolumeId) is { } on) {
                // Restored, and moved or renamed since. (A file that still is in the bin is not found this way.)
                string? at = FileIdentity.PathById(path, on.Serial, item.FileId, item.CreatedFt);
                if (at != null && !PathText.Same(at, path) && FileIdentity.Of(at) is { IsFolder: false } elsewhere && elsewhere.Links <= 1)
                    return new OriginalCheck(item, OriginalState.Followed, at, FactsOf(elsewhere, trusted));
            }
            return new OriginalCheck(item, OriginalState.Missing);
        }
        if (now is { IsFolder: false } stamp) {
            bool sameNumber = trusted && item.FileId != 0 && stamp.FileId == item.FileId && stamp.CreatedFt == item.CreatedFt;
            bool sameLook = OriginalRules.LooksSame(item, stamp.Size, stamp.ModifiedFt, stamp.CreatedFt, trusted ? stamp.FileId : 0);
            // A record made before anything was known about the file takes the file that is there.
            bool neverSeen = item.Size == 0 && item.ModifiedFt == 0 && item.FileId == 0;
            if (sameNumber || sameLook || neverSeen) return new OriginalCheck(item, OriginalState.There, path, FactsOf(stamp, trusted));
        }
        // Not there, or another file has its name: on its own drive the original is known by its number.
        if (trusted && item.FileId != 0 && table.Mounted(item.Place.VolumeId) is { } drive) {
            string? moved = FileIdentity.PathById(path, drive.Serial, item.FileId, item.CreatedFt);
            if (moved != null && !PathText.Same(moved, path) && FileIdentity.Of(moved) is { IsFolder: false } found && found.Links <= 1)
                return new OriginalCheck(item, OriginalState.Followed, moved, FactsOf(found, trusted));
        }
        // A tag editor may have saved it as a new file under the same name: same place, nearly the same size.
        if (now is { IsFolder: false } edited && (!trusted || item.FileId == 0) && OriginalRules.SizeNear(item.Place.Name, item.Size, edited.Size))
            return new OriginalCheck(item, OriginalState.Edited, path, FactsOf(edited, trusted));
        return new OriginalCheck(item, OriginalState.Missing);
    }

    // The file or folder was looked at on a disk that is not the one the record's drive is: its serial number is another.
    // (A place on the network, and a drive whose number is not known, are not asked.)
    static bool OtherDisk(ItemRecord item, VolumeTable table, FileStamp? seen) =>
        seen is { VolumeSerial: not 0 } stamp && !item.Place.IsNetwork && table.Find(item.Place.VolumeId) is { Serial: not 0 } record && record.Serial != stamp.VolumeSerial;

    // The very file: by its number where numbers last, else by its size and time to the tick, or by its content where the
    // record knows that.
    static bool CertainlySame(ItemRecord item, string path, FileStamp there, bool trusted) {
        if (trusted && item.FileId != 0) return OriginalRules.LooksSame(item, there.Size, there.ModifiedFt, there.CreatedFt, there.FileId);
        if (there.Size != item.Size) return false;
        if (item.ModifiedFt != 0 && there.ModifiedFt == item.ModifiedFt && item.CreatedFt != 0 && item.CreatedFt == there.CreatedFt) return true;
        if (item.Signature == null) return false;
        try { return Signature(path).AsSpan().SequenceEqual(item.Signature); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Is this file the original of this record (the person pointed at it with [Find the original again])? Yes when
    /// it is the same file by number, has the same content signature, or is the file at the record's own place
    /// with nearly the same size.
    /// </summary>
    public static bool Matches(ItemRecord item, string path, VolumeTable table, Func<string, bool>? trustIds = null) {
        IoGuard.AssertOffUi();
        trustIds ??= FileIdentity.IdsTrusted;
        if (FileIdentity.Of(path) is not { IsFolder: false } stamp) return false;
        if (!OriginalRules.SameKindOfName(path, item.Place.Name)) return false;
        if (trustIds(path) && item.FileId != 0 && stamp.FileId == item.FileId && stamp.CreatedFt == item.CreatedFt
            && table.TryStore(path, out var place) && place.VolumeId == item.Place.VolumeId) return true;
        if (item.Signature != null && stamp.Size == item.Size) {
            try { if (Signature(path).AsSpan().SequenceEqual(item.Signature)) return true; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
        }
        if (trustIds(path) && item.FileId != 0) return false;
        if (item.RecycledUtc != 0) return CertainlySame(item, path, stamp, trusted: false);
        // (At the record's own place: on its own drive, not on another disk that has its letter now.)
        return PathText.Same(table.FullPath(item.Place), path) && !OtherDisk(item, table, stamp) && OriginalRules.SizeNear(item.Place.Name, item.Size, stamp.Size);
    }

    /// <summary>
    /// The first of these files that holds the same content as the original (for drives whose file numbers don't
    /// last, and for a file copied somewhere else): same size, a name of the same kind, the same signature.
    /// Null when the record has no signature or none fits.
    /// </summary>
    public static string? FindAmong(ItemRecord item, IEnumerable<string> candidates, CancellationToken stop = default) {
        IoGuard.AssertOffUi();
        if (item.Signature == null) return null;
        foreach (string path in candidates) {
            stop.ThrowIfCancellationRequested();
            try {
                if (!OriginalRules.SameKindOfName(path, item.Place.Name)) continue;
                if (FileIdentity.Of(path) is not { IsFolder: false } stamp || stamp.Size != item.Size) continue;
                if (Signature(path).AsSpan().SequenceEqual(item.Signature)) return path;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>
    /// Writes down what a check found: a record follows its file, an edited file's facts are renewed, a missing
    /// one is marked as missing since now (a drive that is away changes nothing). Returns the record as it is now,
    /// or null when nothing changed.
    /// </summary>
    public static async Task<ItemRecord?> Note(LibraryStore library, IFileWorkHost host, OriginalCheck check) {
        if (check.Item.RecycledUtc != 0) {
            // The record waits for a file that went to the Recycle Bin: it is back, or nothing is to be written down.
            StoredPath? at = check.State switch {
                OriginalState.There => check.Item.Place,
                OriginalState.Followed => await host.StoreFor(check.Path!).ConfigureAwait(false),
                _ => null,
            };
            return at == null ? null : await BringBack(library, host, check, at.Value).ConfigureAwait(false);
        }
        // The record as it is now: file work may have moved it (or it may be gone) since the list of originals to
        // look over was made. What was found for its old place is then about nothing, and is dropped.
        var item = await library.ItemAt(check.Item.Place).ConfigureAwait(false);
        if (item == null || item.Id != check.Item.Id) return null;
        switch (check.State) {
            case OriginalState.There:
            case OriginalState.Edited: {
                var facts = check.Facts!.Value;
                if (item.MissingSinceUtc == 0 && item.Size == facts.Size && item.ModifiedFt == facts.ModifiedFt && item.CreatedFt == facts.CreatedFt && item.FileId == facts.FileId)
                    return null;
                await library.NoteItemSeen(item.Id, facts).ConfigureAwait(false);
                var seen = item with { Size = facts.Size, ModifiedFt = facts.ModifiedFt, CreatedFt = facts.CreatedFt, FileId = facts.FileId, MissingSinceUtc = 0 };
                // Saved again since: what is known of its content was of the file before (the drive was asked just now).
                if (item.Signature != null && check.Path != null && (item.Size != facts.Size || item.ModifiedFt != facts.ModifiedFt)) {
                    try {
                        byte[] signature = await Task.Run(() => Signature(check.Path)).ConfigureAwait(false);
                        if (FileIdentity.Of(check.Path) is { } still && still.Size == facts.Size && still.ModifiedFt == facts.ModifiedFt
                            && await library.NoteItemSignature(item.Id, signature).ConfigureAwait(false)) seen = seen with { Signature = signature };
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                }
                host.RecordsChanged(new RecordsChange { Moved = [seen] });
                return seen;
            }
            case OriginalState.Followed: {
                var place = await host.StoreFor(check.Path!).ConfigureAwait(false);
                if (place == null) return null;
                var followed = await library.FollowItem(item.Id, place.Value, check.Facts).ConfigureAwait(false);
                if (followed != null) host.RecordsChanged(new RecordsChange { Moved = [followed] });
                return followed;
            }
            case OriginalState.Missing: {
                if (item.MissingSinceUtc != 0) return null;
                long since = Clock.NowUtc();
                await library.NoteItemsMissing([item.Id], since).ConfigureAwait(false);
                var missing = item with { MissingSinceUtc = since };
                host.RecordsChanged(new RecordsChange { Moved = [missing] });
                return missing;
            }
            default: return null;
        }
    }

    /// <summary>
    /// A file that had gone to the Recycle Bin was found again (<see cref="Check"/>): its record is the file's again. A
    /// record of another file that is at that place by now gives way when the file there is certainly not its own (it
    /// waits for its own from then on); otherwise nothing changes.
    /// </summary>
    static async Task<ItemRecord?> BringBack(LibraryStore library, IFileWorkHost host, OriginalCheck found, StoredPath at) {
        string path = found.Path!;
        var there = await library.ItemAt(at).ConfigureAwait(false);
        if (there != null) {
            bool known = there.Size != 0 || there.ModifiedFt != 0 || there.FileId != 0;
            if (!known || FileIdentity.Of(path) is not { IsFolder: false } stamp || CertainlySame(there, path, stamp, FileIdentity.IdsTrusted(path))) return null;
        }
        var (back, aside) = await library.BringBack(found.Item.Id, at, found.Facts!.Value, there?.Id ?? 0).ConfigureAwait(false);
        if (back == null) return null;
        host.RecordsChanged(new RecordsChange { Moved = aside != null ? [aside, back] : [back] });
        return back;
    }

    /// <summary>How a look over the originals went.</summary>
    public sealed record SweepReport(int Looked, int There, int Followed, int Edited, int Missing, int DriveAway);

    /// <summary>
    /// Looks over these originals one after another and writes down what was found (the check when the program
    /// starts, after the first screen is up, and again when a drive is plugged in or F5 is pressed). Slow on
    /// purpose when asked to be: between two files it waits, so it never crowds the drive the person is using.
    /// </summary>
    public static async Task<SweepReport> Sweep(LibraryStore library, IFileWorkHost host, IEnumerable<ItemRecord> items,
            CancellationToken stop = default, int pauseMs = 0, Func<string, bool>? trustIds = null, Func<bool>? hold = null, Action<ItemRecord>? lost = null) {
        int looked = 0, there = 0, followed = 0, edited = 0, missing = 0, away = 0;
        foreach (var item in items) {
            if (stop.IsCancellationRequested) break;
            // While files are being sent the look waits: a file on its way is at neither place for a moment, and
            // its record is the sender's to bring along.
            try { while (hold != null && hold()) await Task.Delay(200, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            OriginalCheck check;
            try { check = await Task.Run(() => Check(item, host.Volumes, trustIds), stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); continue; }
            looked++;
            switch (check.State) {
                case OriginalState.There: there++; break;
                case OriginalState.Followed: followed++; break;
                case OriginalState.Edited: edited++; break;
                case OriginalState.Missing: missing++; break;
                default: away++; break;
            }
            try { await Note(library, host, check).ConfigureAwait(false); }
            catch (RecordsClosedException) { break; }
            if (check.State == OriginalState.Missing) lost?.Invoke(item);
            if (pauseMs > 0) { try { await Task.Delay(pauseMs, stop).ConfigureAwait(false); } catch (OperationCanceledException) { break; } }
        }
        return new SweepReport(looked, there, followed, edited, missing, away);
    }

    /// <summary>The person chose this file as the original: the record goes to it whatever it looks like, and
    /// learns its content signature.</summary>
    public static async Task<ItemRecord?> Link(LibraryStore library, IFileWorkHost host, ItemRecord item, string path, Func<string, bool>? trustIds = null) {
        IoGuard.AssertOffUi();
        trustIds ??= FileIdentity.IdsTrusted;
        if (FileIdentity.Of(path) is not { IsFolder: false } stamp) return null;
        var place = await host.StoreFor(path).ConfigureAwait(false);
        if (place == null) return null;
        var linked = await library.FollowItem(item.Id, place.Value, FactsOf(stamp, trustIds(path))).ConfigureAwait(false);
        if (linked == null) return null;
        try {
            byte[] signature = Signature(path);
            await library.NoteItemSignature(item.Id, signature).ConfigureAwait(false);
            linked = linked with { Signature = signature };
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        host.RecordsChanged(new RecordsChange { Moved = [linked] });
        return linked;
    }
}
