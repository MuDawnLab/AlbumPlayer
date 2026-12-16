using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Files;

namespace AlbumPlayer.App.Background;

// Whose record is it? A record is found by the place of a file, and another file may have that place by now: the one the
// record is of was renamed or moved by another program. Nothing of it may pass to the other file, and it must still be
// found again. (What counts as the same file is OriginalFinder's to say, everywhere.)
public sealed partial class Catalog {
    static bool LooksSame(ItemRecord item, FileEntry file) => OriginalRules.LooksSame(item, file.Size, file.ModifiedFt, file.CreatedFt, file.FileId);
    static bool MayBeSame(ItemRecord item, FileEntry file) => OriginalRules.MayBeSame(item, file.Size, file.ModifiedFt, file.CreatedFt, file.FileId);

    // The queue is sending the file of this place (or the folder it is in): for a moment it is at neither place, and its
    // record is the queue's to bring along.
    bool OnItsWay(StoredPath place) => files is { Busy: true } queue &&
        queue.Batches.Any(b => b.Active && b.Files.Any(f => !f.Ended && (f.Source.Equals(place) || f.IsWholeFolder && place.IsUnder(f.Source))));

    /// <summary>
    /// The record at the place of a file that does not look like the one it is of. Where its own file is found elsewhere (by
    /// its number, or by what is in it where numbers don't last) it goes there, with its thumbnails, its tags and what was made
    /// from it, and the place is free (null comes back). Otherwise it stays: a file saved again where it is may look like
    /// another one, and what is seen on it must not go away for that.
    /// </summary>
    async Task<ItemRecord?> StillAt(ItemRecord have, string path, StoredPath place, bool caseExact) {
        if (closed || files == null || OnItsWay(place)) return have;
        try {
            var check = await Disk.Run(path, WorkRank.OnScreen, () => OriginalFinder.Check(have, model.Volumes)).ConfigureAwait(false);
            if (check.State == OriginalState.Followed) {
                if (await OriginalFinder.Note(library, this, check).ConfigureAwait(false) is { } went) Swap(m => m.WithItem(went));
            } else if (check.State == OriginalState.Missing && FoundByContent(have, model)) await LookForMoved([have.Id]).ConfigureAwait(false);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TaskCanceledException) { ErrorLog.Quiet(problem); }
        return model.ItemAt(place, caseExact);
    }

    /// <summary>
    /// A file was just made by the program, under a name nothing had. A record that is at this place is an older file's, which
    /// is not there any more (renamed, moved or deleted by another program): it goes to its own file where that is found, else it
    /// gives its place up and waits for it (as records do whose file went to the Recycle Bin), and the new file gets a record of
    /// its own. Unless it was made of the new file itself, while that was being written. False: not now (its file is on its way).
    /// </summary>
    async Task<bool> MakeRoom(string path, FileEntry made, bool caseExact) {
        if (await StoreFor(path).ConfigureAwait(false) is not { } place) return false;
        if (model.ItemAt(place, caseExact) is not { } there) return true;
        bool sameNumber = made.FileId != 0 && there.FileId == made.FileId && there.CreatedFt == made.CreatedFt;
        if (sameNumber || (made.FileId == 0 || there.FileId == 0) && LooksSame(there, made)) return true;
        bool bare = model.AllCoversOf(there.Id).Count == 0 && model.Tags.Of(there.Id).Count == 0 && model.Made.Of(there.Id).Count == 0;
        var row = model.Made.ByItem(there.Id);
        // (Where numbers don't last: its folder was read while it was being written, and it was tied to its original by its name.
        // Or nothing was known of the older file, and nothing is kept with it.)
        if (bare && made.FileId == 0 && there.CreatedFt != 0 && there.CreatedFt == made.CreatedFt && row is null or { How: MadeHow.FoundByName or MadeHow.Shrunk }) return true;
        if (bare && row == null && there is { Size: 0, ModifiedFt: 0, FileId: 0 }) return true;
        if (OnItsWay(place)) return false;
        if (await StillAt(there, path, place, caseExact).ConfigureAwait(false) is not { } still) return true;
        if (await library.GiveWay(still.Id, still.Place).ConfigureAwait(false) is not { } waits) return false;
        Swap(m => m.WithItem(waits));
        return true;
    }
}
