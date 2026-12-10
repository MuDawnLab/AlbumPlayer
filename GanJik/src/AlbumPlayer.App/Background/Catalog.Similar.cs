using System.IO;
using AlbumPlayer.Data;
using AlbumPlayer.Core;
using AlbumPlayer.Files;

namespace AlbumPlayer.App.Background;

/// <summary>What sending one file of the similar-photo collection to the Recycle Bin came to.</summary>
public sealed record SimilarOutcome(bool Gone, int CoversMoved, string? Problem);

public sealed partial class Catalog {
    SimilarSearch? similar;

    /// <summary>The one similar-photo search of the program (made the first time it is asked for, on the screen thread).</summary>
    public SimilarSearch Similar => similar ??= new SimilarSearch(this, library, cache);

    /// <summary>The record of a file of the collection, made if it has none yet (a judgement or a cover is about to be kept for it).</summary>
    internal async Task<ItemRecord?> ItemForSimilar(SimilarFile file) {
        ItemRecord? made = null;
        var entry = new FileEntry { Name = file.Name, Size = file.Size, ModifiedFt = file.ModifiedFt, CreatedFt = file.CreatedFt, FileId = file.FileId, Kind = file.Kind, Width = file.Width, Height = file.Height };
        await OnRecordsLine(async () => made = await EnsureItemFor(file.Path, entry, file.CaseExact).ConfigureAwait(false)).ConfigureAwait(false);
        return made;
    }

    ItemRecord? ItemOf(SimilarFile file) => model.Volumes.TryStore(file.Path, out var place) ? model.ItemAt(place, file.CaseExact) : null;

    /// <summary>How many covers (shown ones) and tags a file of the collection has now.</summary>
    public (int Covers, int Tags) RecordsOf(SimilarFile file) {
        var item = ItemOf(file);
        return item == null ? (0, 0) : (model.AllCoversOf(item.Id).Count(c => c.TrashedUtc == 0), model.Tags.Of(item.Id).Count);
    }

    /// <summary>The tags of a file of the collection (for the search box).</summary>
    public IReadOnlyList<string> TagsOf(SimilarFile file) => ItemOf(file) is { } item ? model.Tags.Of(item.Id) : [];

    /// <summary>
    /// One file of the collection to the Windows Recycle Bin while a file of its groups stays (held open meanwhile,
    /// compared byte for byte for exact copies). With <paramref name="coversTo"/>, its covers and tags and what was made from it
    /// first become that file's; if it can't go after all, they come back. Without it, its record keeps them and waits for it, or
    /// (<paramref name="coversToBin"/>) its covers go to the cover bin once it has gone.
    /// </summary>
    /// <paramref name="tagsTo"/>: without covers to hand over, its tags and what was made from it still go to that file (as in the old app).
    public async Task<SimilarOutcome> RecycleSimilar(SimilarFile file, IReadOnlyList<SimilarGroup> groups, IReadOnlyCollection<SimilarFile> leaving, SimilarFile? coversTo, SimilarFile? tagsTo = null, bool coversToBin = false) {
        if (files == null) return new SimilarOutcome(false, 0, SimilarTexts.ChangedOrGone.Now);
        SimilarHold? hold = null;
        // What was handed on; null again once the file has really gone (or it was given back).
        (long From, long To, LibraryStore.Handed What)? handed = null;
        try {
            hold = await Task.Run(() => SimilarHold.Lock(file, groups, leaving)).ConfigureAwait(false);
            if (hold == null) {
                string why = await Task.Run(() => WhyCouldNotHold(file, groups, leaving, coversTo, tagsTo)).ConfigureAwait(false);
                return new SimilarOutcome(false, 0, why);
            }
            if (Guard.Holds(file.Path) || coversTo != null && Guard.Holds(coversTo.Path)) return new SimilarOutcome(false, 0, SimilarTexts.BeingEdited.Now);
            var held = hold;
            // Covers and tags that can't be shown to be this file's own (an earlier file had its name) are not handed on and not
            // put away, and the file stays. Nor do any go to a record that is not the staying file's (CoversBelongTo).
            if (coversTo != null || tagsTo != null || coversToBin) {
                var its = ItemOf(file);
                if (its != null && (model.AllCoversOf(its.Id).Count > 0 || model.Tags.Of(its.Id).Count > 0 || (coversTo ?? tagsTo) != null && await library.HasMadeOrOld(its.Id).ConfigureAwait(false))) {
                    var stays = coversTo ?? tagsTo;
                    var theirs = stays == null ? null : ItemOf(stays);
                    var volumes = model.Volumes;
                    bool known = await Task.Run(() => OriginalFinder.Matches(its, file.Path, volumes) && (theirs == null || OriginalFinder.Matches(theirs, stays!.Path, volumes))).ConfigureAwait(false);
                    if (!known) return new SimilarOutcome(false, 0, SimilarTexts.NotItsOwn.Now);
                }
            }
            if (coversTo != null && ItemOf(file) is { } from && (model.AllCoversOf(from.Id).Count > 0 || model.Tags.Of(from.Id).Count > 0 || await library.HasMadeOrOld(from.Id).ConfigureAwait(false))) {
                var to = await ItemForSimilar(coversTo).ConfigureAwait(false);
                if (to == null) return new SimilarOutcome(false, 0, SimilarTexts.ChangedOrGone.Now);
                if (to.Id == from.Id) return new SimilarOutcome(false, 0, SimilarTexts.ChangedOrGone.Now);
                var what = await library.HandOver(from.Id, to.Id).ConfigureAwait(false);
                handed = (from.Id, to.Id, what);
                MoveRecordsInMemory(to.Id, what, model.Tags.Of(from.Id));
            } else if (coversTo == null && tagsTo != null && ItemOf(file) is { } tagged && (model.Tags.Of(tagged.Id).Count > 0 || await library.HasMadeOrOld(tagged.Id).ConfigureAwait(false))) {
                var to = await ItemForSimilar(tagsTo).ConfigureAwait(false);
                if (to != null && to.Id != tagged.Id) {
                    var what = await library.HandOver(tagged.Id, to.Id, withCovers: false).ConfigureAwait(false);
                    handed = (tagged.Id, to.Id, what);
                    MoveRecordsInMemory(to.Id, what, model.Tags.Of(tagged.Id));
                }
            }
            // Right before it goes: the path still leads to the very file that was checked (and the engine sends it only
            // when its size and time are still the ones looked at).
            if (!await Task.Run(() => held.StillAt(file.Path)).ConfigureAwait(false)) {
                await GiveBack().ConfigureAwait(false);
                return new SimilarOutcome(false, 0, SimilarTexts.BeingEdited.Now);
            }
            // (Asked for before it goes: afterwards nothing is at its place any more.)
            var toBin = coversToBin && coversTo == null && ItemOf(file) is { } own ? model.AllCoversOf(own.Id).Where(c => c.TrashedUtc == 0).Select(c => c.Id).ToList() : [];
            // Whatever goes wrong from here, covers handed over come back unless the file really went.
            RecycleReport? report = null;
            try { report = await RecycleOriginals([file.Path], new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase) { [file.Path] = (file.Size, file.ModifiedFt) }).ConfigureAwait(false); }
            catch (Exception failed) { ErrorLog.Quiet(failed); }
            bool gone = report != null && report.Recycled.Count == 1;
            int covers = gone ? handed?.What.Covers.Count ?? 0 : 0;
            if (gone && handed is { } moved && moved.What.Covers.Count > 0) coversTo!.HasCover = model.ShownCoversOf(moved.To).Count > 0;
            if (gone) handed = null; else await GiveBack().ConfigureAwait(false);
            if (gone && toBin.Count > 0) TrashCovers(toBin);
            string? problem = gone ? null : report == null ? SimilarTexts.ChangedOrGone.Now
                : report.Held > 0 ? SimilarTexts.BeingEdited.Now : report.Failed.FirstOrDefault() ?? SimilarTexts.ChangedOrGone.Now;
            return new SimilarOutcome(gone, covers, problem);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) {
            try { await GiveBack().ConfigureAwait(false); }
            catch (Exception worse) when (worse is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(worse); }
            return new SimilarOutcome(false, 0, problem.Message);
        } finally {
            if (hold != null) { var h = hold; await Task.Run(h.Dispose).ConfigureAwait(false); }
        }

        async Task GiveBack() {
            var back = handed;
            handed = null;
            await HandBackIfAny(back).ConfigureAwait(false);
        }
    }

    static string WhyCouldNotHold(SimilarFile file, IReadOnlyList<SimilarGroup> groups, IReadOnlyCollection<SimilarFile> leaving, SimilarFile? coversTo, SimilarFile? tagsTo) {
        var paths = new List<string> { file.Path };
        if (coversTo != null) paths.Add(coversTo.Path);
        if (tagsTo != null) paths.Add(tagsTo.Path);
        foreach (var group in groups)
            foreach (var other in group.Files)
                if (!ReferenceEquals(other, file) && !leaving.Contains(other)) paths.Add(other.Path);
        foreach (string p in paths) {
            string? root = Path.GetPathRoot(p);
            if (!string.IsNullOrEmpty(root) && !Directory.Exists(root)) return SimilarTexts.DriveDisconnected.Now;
        }
        foreach (string p in paths) {
            if (!File.Exists(p)) return SimilarTexts.FileAlreadyGone.Now;
        }
        return SimilarTexts.ChangedOrGone.Now;
    }

    async Task HandBackIfAny((long From, long To, LibraryStore.Handed What)? handed) {
        if (handed is not { } back) return;
        await library.HandBack(back.From, back.To, back.What).ConfigureAwait(false);
        MoveRecordsInMemory(back.From, back.What, []);
        if (back.What.NewTags.Count > 0) Swap(m => m.WithTags(back.What.NewTags.Aggregate(m.Tags, (t, tag) => t.Without([back.To], tag))));
    }

    // The records in memory follow what was just written: the covers and what was made belong to the other original, and it carries the tags too.
    void MoveRecordsInMemory(long to, LibraryStore.Handed what, IReadOnlyList<string> tags) {
        Swap(m => {
            var changed = what.Covers.Select(id => m.Cover(id)).Where(c => c != null).Select(c => c! with { ItemId = to }).ToList();
            var next = changed.Count > 0 ? m.WithCovers(changed) : m;
            var made = what.Made.Select(id => m.Made.Find(id)).Where(r => r != null).Select(r => r! with { SourceItemId = to }).ToList();
            if (made.Count > 0) next = next.WithMade(next.Made.With(made));
            foreach (string tag in tags) if (!next.Tags.Carries(to, tag)) next = next.WithTags(next.Tags.With([to], tag));
            return next;
        });
    }
}
