using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

/// <summary>What pasting adjustments on thumbnails came to. Changed: written. Skipped: the original is gone, in the Recycle Bin,
/// or its drive is not plugged in. Failed: it could not be read or written. Same: it had these adjustments already. Meanwhile: it was
/// changed by hand while the pictures were made, and is left as that made it. Drawn: something was drawn or hidden on it in
/// LoveMyShelf, which a picture made again here would leave out, and it is left as it is.</summary>
public sealed record LookPasteReport(int Changed, int Skipped, int Failed, int Same, int Meanwhile, bool Stopped = false, int Drawn = 0);

/// <summary>What taking a paste back came to. Back: as they were before it. Kept: changed since by hand, or gone, and left alone.</summary>
public sealed record LookUndoReport(int Back, int Kept);

/// <summary>
/// , the first of its five (made before the release: 141): the adjustments of one thumbnail, or of what the large view
/// shows, copied and pasted on several thumbnails. What is copied is the look alone: the brightness with its type and
/// the numbers of its rule, contrast, saturation, color temperature, sharpness, the light and the dark parts and
/// vibrance. Where it is cut, how it is turned and the spots adjusted on their own stay each thumbnail's own (they are
/// where they are in each picture).
///
/// Only what the person pressed is changed, and all of it at once or nothing:
///  1. Behind, one thumbnail after another, its picture is read in its drive's turn (behind what the person is waiting for), and
///     its new still picture is made under a name of its own in the working folder (its picture at the original's size too,
///     when the settings keep those). While a video plays this waits, as the few seconds of the thumbnails do (<see cref="PlayGate"/>).
///     Nothing of the records is touched meanwhile: stopped, or the program ended, and every thumbnail is as it was.
///  2. Then all the new pictures go in place as the next revision of each thumbnail, and all the records are written in one
///     transaction (<see cref="Data.LibraryStore.UpdateCovers"/>). The records never name a picture that is not there: the pictures
///     are in place before the records name them.
///  3. The few seconds that move are made again behind for each, as for a thumbnail changed by hand (<see cref="QueueClip"/>).
/// The pictures of the revision before are not taken away while the paste can be taken back (Ctrl+Z, in this run): taking it back
/// copies them in as the next revision once more (nothing is made again, and no revision number is used twice), and writes all the
/// records back in one transaction. A thumbnail changed by hand since is left as it is now. The pictures of a revision that nothing
/// can come back to any more go twenty seconds later, as those of a thumbnail changed by hand do, and at the next start
/// (<see cref="SweepOldRevisions"/>) the ones that are left.
/// </summary>
public sealed partial class Catalog {
    /// <summary>The adjustments copied last (in this run); null before anything was copied.</summary>
    public AdjustValues? CopiedLook { get; private set; }

    /// <summary>Keeps these adjustments to paste (spots are never part of it).</summary>
    public void CopyLook(AdjustValues look) => CopiedLook = look.Clamped();

    sealed record Pasted(CoverRecord Before, CoverRecord After);
    sealed record PasteEntry(IReadOnlyList<Pasted> Covers, object? From);

    readonly Lock pasteGate = new();
    PasteEntry? lastPaste;
    readonly SemaphoreSlim pastes = new(1);

    /// <summary>The last paste can be taken back. With <paramref name="from"/>: only one made from there (a large view).</summary>
    public bool CanUndoPaste(object? from = null) { lock (pasteGate) return lastPaste != null && (from == null || ReferenceEquals(lastPaste.From, from)); }

    /// <summary>
    /// Pastes the copied adjustments on these thumbnails (see the class's note). Answers when all of it is written (or nothing).
    /// <paramref name="from"/>: whoever asked, so that its own Ctrl+Z takes it back (a large view); null for the album.
    /// </summary>
    public Task<LookPasteReport> PasteLook(IReadOnlyList<long> coverIds, AdjustValues look, object? from = null) {
        look = look.Clamped();
        var targets = coverIds.Distinct().Select(id => model.Cover(id)).OfType<CoverRecord>().ToList();
        int same = targets.Count(c => c.Adjust.Clamped() == look);
        targets = targets.Where(c => c.Adjust.Clamped() != look).ToList();
        // Something drawn or hidden on it in LoveMyShelf: a picture made again here would leave that out without a word, and
        // what was hidden would show in its few seconds. It stays; changed by hand it says so first (CoverTexts.DrawnNote).
        int drawn = targets.Count(c => !c.Drawings.IsEmpty);
        targets = targets.Where(c => c.Drawings.IsEmpty).ToList();
        if (!canWrite) return Task.FromResult(new LookPasteReport(0, 0, targets.Count, same, 0, Drawn: drawn));
        if (targets.Count == 0) return Task.FromResult(new LookPasteReport(0, 0, 0, same, 0, Drawn: drawn));
        var job = Jobs.Start(JobKind2.Make, CoverTexts.PasteJob.Format(targets.Count), doing: CoverTexts.DoingPaste.Now);
        return Task.Run(async () => {
            var made = new List<(CoverRecord Before, CoverPlan Plan, string Still, string Full)>();
            int skipped = 0, failed = 0, meanwhile = 0, sameLater = 0;
            bool stopped = false;
            try {
                await pastes.WaitAsync(job.Stop).ConfigureAwait(false);
                try {
                    bool full = AppState.Settings.Get(AppSettings.CoverFull);
                    // 1. The new pictures, one after another, each under a name of its own.
                    for (int i = 0; i < targets.Count; i++) {
                        if (closed) { stopped = true; break; }
                        if (Playing.Busy) {
                            job.Report(-1, CoverTexts.ClipWaits.Now);
                            await Playing.WhenFree().WaitAsync(job.Stop).ConfigureAwait(false);
                        }
                        job.Report(i / (double)targets.Count, "");
                        var cover = model.Cover(targets[i].Id) ?? targets[i];
                        // (A paste asked for while another was going on waited for it: what it put on already is not made again, and the
                        // paste before stays the one Ctrl+Z takes back.)
                        if (cover.Adjust.Clamped() == look) { sameLater++; continue; }
                        var (answer, plan, still, whole) = await PasteOne(cover, look, full, job.Stop).ConfigureAwait(false);
                        if (answer == PasteAnswer.Made && plan != null) made.Add((cover, plan, still, whole));
                        else if (answer == PasteAnswer.NoOriginal) skipped++;
                        else if (answer == PasteAnswer.Meanwhile) meanwhile++;
                        else failed++;
                    }
                    if (stopped || closed) throw new OperationCanceledException();
                    // 2. All of them in place, and all the records in one go.
                    var report = await PutPasted(made, look, from).ConfigureAwait(false);
                    meanwhile += report.Meanwhile;
                    failed += report.Failed;
                    job.Done();
                    return new LookPasteReport(report.Changed, skipped, failed, same + sameLater, meanwhile, Drawn: drawn);
                } finally { pastes.Release(); }
            } catch (OperationCanceledException) {
                job.Cancelled();
                return new LookPasteReport(0, skipped, failed, same + sameLater, 0, Stopped: true, Drawn: drawn);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or Data.RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) {
                ErrorLog.Quiet(problem);
                job.Failed(problem.Message);
                return new LookPasteReport(0, skipped, targets.Count - skipped - sameLater - meanwhile, same + sameLater, meanwhile, Drawn: drawn);
            } finally {
                // (Whatever did not go in place: what did is not at these names any more.)
                foreach (var (_, _, still, whole) in made) { DeleteQuietly(still); if (whole.Length > 0) DeleteQuietly(whole); }
            }
        });
    }

    // Meanwhile: its original photo was being cut, or put back as it was, while its picture was read.
    enum PasteAnswer { Made, NoOriginal, Failed, Meanwhile }

    // The beginning of the name of a new still picture in the working folder until it is put in place (one left there by a
    // program that ended goes at the next start, with the pictures at the original's size: SweepFullParts).
    const string PastePart = "paste-";

    // The new still picture of one thumbnail with these adjustments (and its picture at the original's size, when asked), in the
    // working folder. Its picture is read as it was read when the thumbnail was made: a photo or a picture made outside from its file,
    // a video's scene (a GIF's, a moving WebP's) at the thumbnail's moment by a player without a window, upright and at its own size.
    async Task<(PasteAnswer, CoverPlan?, string Still, string Full)> PasteOne(CoverRecord cover, AdjustValues look, bool full, CancellationToken stop) {
        var none = (PasteAnswer.Failed, (CoverPlan?)null, "", "");
        string? original = OriginalOf(cover);
        string file = cover.IsOutside ? Path.Combine(paths.CoverFolder(cover.Id), cover.OutsidePicture) : original ?? "";
        if (file.Length == 0) return none with { Item1 = PasteAnswer.NoOriginal };
        using var hold = Guard.Take(original ?? file, cover.Id, "cover");
        SKBitmap? picture = null;
        int width, height;
        try {
            if (!cover.IsOutside && cover.SceneMs is { } scene) {
                if (FfprobePath == null) return none;
                var (there, frame) = await Disk.Run(file, WorkRank.Behind, () => {
                    if (!File.Exists(file)) return (false, (RawFrame?)null);
                    using var peek = ScenePeek.Open(file, FfprobePath);
                    if (peek == null) return (true, null);
                    var got = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    peek.Exact(scene, f => got.TrySetResult(f));
                    // (A scene that never comes is given up after a minute, as FFmpeg's reading of a scene is.)
                    return (true, got.Task.Wait(60000, stop) ? got.Task.Result : null);
                }, stop).ConfigureAwait(false);
                if (!there) return none with { Item1 = PasteAnswer.NoOriginal };
                if (frame == null) return none;
                picture = CoverRender.FromFrame(frame);
                (width, height) = (picture.Width, picture.Height);
            } else {
                // A photo whose original is being cut now could be read as the cut file with the cut of the one before. Asked again
                // once it is read: a cut that held the photo before this did may have changed the file meanwhile. (One that has ended
                // has written its records: step 2 sees that.)
                bool photo = !cover.IsOutside;
                if (photo && BeingCut(file)) return none with { Item1 = PasteAnswer.Meanwhile };
                var (there, read, w, h) = await Disk.Run(file, WorkRank.Behind, () => {
                    if (!File.Exists(file)) return (false, (SKBitmap?)null, 0, 0);
                    var size = CoverRender.SizeOf(file, FfmpegPath, FfprobePath);
                    if (size is not var (sw, sh)) return (true, null, 0, 0);
                    // (As small as the thumbnail needs, unless its picture at the original's size is made too.)
                    var want = CoverPlan.From(sw, sh, cover.Crop, cover.Rotation, CoverRecord.LongestSide);
                    double share = Math.Min(1.0, Math.Max(want.Width / (double)want.CutWidth, want.Height / (double)want.CutHeight));
                    int need = (int)Math.Ceiling(Math.Max(sw, sh) * share);
                    return (true, CoverRender.ReadPicture(file, FfmpegPath, full || need >= Math.Max(sw, sh) ? 0 : need), sw, sh);
                }, stop).ConfigureAwait(false);
                if (!there) return none with { Item1 = PasteAnswer.NoOriginal };
                if (read == null) return none;
                picture = read;
                (width, height) = (w, h);
                if (photo && BeingCut(file)) return none with { Item1 = PasteAnswer.Meanwhile };
            }
            var plan = CoverPlan.From(width, height, cover.Crop, cover.Rotation);
            Directory.CreateDirectory(paths.WorkDir);
            string still = Path.Combine(paths.WorkDir, PastePart + Guid.NewGuid().ToString("N")[..10] + ".jpg"), whole = "";
            try {
                using (var made = CoverRender.Render(picture, plan.Inside(), look, cover.Spots)) CoverRender.SaveJpeg(made, still);
                if (full && picture.Width == width && picture.Height == height) {
                    whole = Path.Combine(paths.WorkDir, FullPart + Guid.NewGuid().ToString("N")[..10] + ".jpg");
                    using var big = CoverRender.Render(picture, CoverPlan.From(width, height, cover.Crop, cover.Rotation, FullLongest).Inside(), look, cover.Spots);
                    Pictures.SaveJpeg(big, whole, FullQuality);
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(problem);
                DeleteQuietly(still);
                if (whole.Length > 0) DeleteQuietly(whole);
                return none;
            }
            return (PasteAnswer.Made, plan, still, whole);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) {
            ErrorLog.Quiet(problem);
            return none;
        } finally { picture?.Dispose(); }
    }

    // Step 2: the pictures go in place as the next revision of each thumbnail, then the records are written in one transaction.
    async Task<(int Changed, int Failed, int Meanwhile)> PutPasted(List<(CoverRecord Before, CoverPlan Plan, string Still, string Full)> made, AdjustValues look, object? from) {
        if (made.Count == 0) return (0, 0, 0);
        int failed = 0, meanwhile = 0;
        var placed = new List<(CoverRecord Before, CoverRecord After, string Full)>();
        await coverSaves.WaitAsync().ConfigureAwait(false);
        try {
            foreach (var (before, plan, still, whole) in made) {
                // Changed by hand while the pictures were made: that stays. So does one whose original photo was cut meanwhile: its
                // cut (and spots) were moved onto the cut picture with the same revision, and this picture and its plan are of the
                // one before (Pasting once more puts the adjustments on it).
                if (model.Cover(before.Id) is not { } now || now.Revision != before.Revision || now.Crop != before.Crop) { meanwhile++; continue; }
                int revision = now.Revision + 1;
                string cover = paths.CoverFile(now.Id, revision);
                try {
                    Directory.CreateDirectory(paths.CoverFolder(now.Id));
                    File.Move(still, cover, true);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                    ErrorLog.Quiet(problem);
                    DeleteQuietly(cover);
                    failed++;
                    continue;
                }
                // (The picture at the original's size goes in place only once the records name this revision: one left by a program
                // that ended in between would be taken for the picture of a later change of this thumbnail made by hand.)
                placed.Add((now, now with {
                    Width = plan.Width, Height = plan.Height, Crop = plan.Crop, Rotation = plan.Turn,
                    Adjust = look, Revision = revision, HasClip = false,   // (the length is kept: what is made anew is as long)
                }, whole));
            }
            if (placed.Count == 0) return (0, failed, meanwhile);
            List<CoverRecord> written;
            // (Each only while its record still has the cut it was made with: a cut of the original written meanwhile is not in memory yet.)
            try { written = await library.UpdateCoversWhileSame(placed.Select(p => (p.After, p.Before)).ToList()).ConfigureAwait(false); }
            catch {
                // Nothing was written: the pictures put in place for it go again.
                foreach (var (_, after, _) in placed) DeleteQuietly(paths.CoverFile(after.Id, after.Revision));
                throw;
            }
            var ids = written.Select(c => c.Id).ToHashSet();
            var kept = placed.Where(p => ids.Contains(p.After.Id)).Select(p => new Pasted(p.Before, written.First(w => w.Id == p.After.Id))).ToList();
            // (Gone meanwhile, or its original cut meanwhile: what was put in place for it goes.)
            foreach (var (_, after, _) in placed.Where(p => !ids.Contains(p.After.Id))) {
                DeleteQuietly(paths.CoverFile(after.Id, after.Revision));
                if (model.Cover(after.Id) != null) meanwhile++;
            }
            foreach (var (_, after, whole) in placed.Where(p => p.Full.Length > 0)) {
                if (!ids.Contains(after.Id)) { DeleteQuietly(whole); continue; }
                try { File.Move(whole, paths.FullFile(after.Id, after.Revision), true); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); DeleteQuietly(whole); }
            }
            // (Whether it is hidden, its place among its sisters and the bin stay as they are now. One that memory has read from the
            // records since, its original cut after this was written, is as the records have it.)
            Swap(m => {
                foreach (var p in kept)
                    if (m.Cover(p.After.Id) is not { } c) m = m.WithCover(p.After);
                    else if (c.Revision < p.After.Revision) m = m.WithCover(p.After with { Hidden = c.Hidden, Rank = c.Rank, TrashedUtc = c.TrashedUtc });
                return m;
            });
            foreach (var p in kept) {
                UpdateExport(p.After);
                if (CanChangeClip(p.After)) _ = QueueClip(p.After, ClipSecondsFor(p.Before), null);
            }
            // (Nothing changed: the paste before stays the one that can be taken back.)
            if (kept.Count > 0) Remember(new PasteEntry(kept, from));
            return (kept.Count, failed, meanwhile);
        } finally { coverSaves.Release(); }
    }

    // The paste that can be taken back now; the one before it can't any more, and the pictures it kept go.
    void Remember(PasteEntry entry) {
        PasteEntry? before;
        lock (pasteGate) { before = lastPaste; lastPaste = entry; }
        if (before != null) LetGo(before.Covers.Select(p => (p.Before.Id, p.Before.Revision)));
    }

    // The pictures of these revisions, twenty seconds from now (something may still be reading them to show them).
    void LetGo(IEnumerable<(long Id, int Revision)> revisions) {
        var list = revisions.ToList();
        if (list.Count == 0) return;
        _ = Task.Delay(20000).ContinueWith(_ => {
            foreach (var (id, revision) in list) {
                // (Never the one a thumbnail names now.)
                if (model.Cover(id) is { } now && now.Revision == revision) continue;
                DeleteQuietly(paths.CoverFile(id, revision));
                DeleteQuietly(paths.ClipFile(id, revision));
                DeleteFull(paths.FullFile(id, revision));
            }
        }, TaskScheduler.Default);
    }

    /// <summary>Takes the last paste back (see the class's note). Null when there is none (or, with <paramref name="from"/>, none of
    /// that one's).</summary>
    public Task<LookUndoReport?> UndoPaste(object? from = null) => Task.Run(async () => {
        PasteEntry? entry;
        lock (pasteGate) {
            entry = lastPaste;
            if (entry == null || from != null && !ReferenceEquals(entry.From, from)) return null;
            lastPaste = null;
        }
        if (!canWrite) return new LookUndoReport(0, entry.Covers.Count);
        await pastes.WaitAsync().ConfigureAwait(false);
        await coverSaves.WaitAsync().ConfigureAwait(false);
        var back = new List<(Pasted Pasted, CoverRecord To)>();
        int kept = 0;
        try {
            foreach (var p in entry.Covers) {
                // Changed by hand since, or gone: that stays. So does one whose original photo was cut since: the picture and the cut
                // from before the paste are of the photo before that.
                if (model.Cover(p.After.Id) is not { } now || now.Revision != p.After.Revision || now.Crop != p.After.Crop) { kept++; continue; }
                int revision = now.Revision + 1;
                long id = now.Id;
                bool clip = false;
                try {
                    File.Copy(paths.CoverFile(id, p.Before.Revision), paths.CoverFile(id, revision), true);
                    if (p.Before.HasClip && File.Exists(paths.ClipFile(id, p.Before.Revision))) { File.Copy(paths.ClipFile(id, p.Before.Revision), paths.ClipFile(id, revision), true); clip = true; }
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                    ErrorLog.Quiet(problem);
                    DeleteQuietly(paths.CoverFile(id, revision));
                    DeleteQuietly(paths.ClipFile(id, revision));
                    kept++;
                    continue;
                }
                back.Add((p, now with {
                    Width = p.Before.Width, Height = p.Before.Height, Crop = p.Before.Crop, Rotation = p.Before.Rotation, Adjust = p.Before.Adjust,
                    Drawings = p.Before.Drawings, Revision = revision, HasClip = clip, ClipMs = clip ? p.Before.ClipMs : now.ClipMs,
                }));
            }
            if (back.Count == 0) return new LookUndoReport(0, kept);
            List<CoverRecord> written;
            // (Each only while its record still has what the paste wrote: a cut of the original written meanwhile is not in memory yet.)
            try { written = await library.UpdateCoversWhileSame(back.Select(b => (b.To, b.Pasted.After)).ToList()).ConfigureAwait(false); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or Data.RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) {
                ErrorLog.Quiet(problem);
                foreach (var (_, to) in back) { DeleteQuietly(paths.CoverFile(to.Id, to.Revision)); DeleteQuietly(paths.ClipFile(to.Id, to.Revision)); }
                // (Nothing was written: it can be taken back again.)
                lock (pasteGate) lastPaste ??= entry;
                return new LookUndoReport(0, entry.Covers.Count);
            }
            var ids = written.Select(c => c.Id).ToHashSet();
            foreach (var (pasted, to) in back) {
                // (Gone meanwhile: what was copied for it goes.)
                if (!ids.Contains(to.Id)) { DeleteQuietly(paths.CoverFile(to.Id, to.Revision)); DeleteQuietly(paths.ClipFile(to.Id, to.Revision)); continue; }
                // The picture at the original's size once the records name this revision (as for the paste itself).
                // (Copied under a name of its own first, so that a copy cut short is never taken for the picture.)
                string full = paths.FullFile(to.Id, pasted.Before.Revision), part = "";
                try {
                    if (!File.Exists(full)) continue;
                    part = Path.Combine(paths.WorkDir, FullPart + Guid.NewGuid().ToString("N")[..10] + ".jpg");
                    File.Copy(full, part, true);
                    File.Move(part, paths.FullFile(to.Id, to.Revision), true);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); if (part.Length > 0) DeleteQuietly(part); }
            }
            // (One that memory has read from the records since, its original cut after this was written, is as the records have it.)
            Swap(m => {
                foreach (var to in written)
                    if (m.Cover(to.Id) is not { } c) m = m.WithCover(to);
                    else if (c.Revision < to.Revision) m = m.WithCover(to with { Hidden = c.Hidden, Rank = c.Rank, TrashedUtc = c.TrashedUtc });
                return m;
            });
            foreach (var to in written) {
                UpdateExport(to);
                if (!to.HasClip && CanChangeClip(to)) _ = QueueClip(to, ClipSecondsFor(to), null);
            }
            // Neither the paste nor what was before it is named by a record any more.
            LetGo(back.Where(b => ids.Contains(b.To.Id)).SelectMany(b => new[] { (b.Pasted.Before.Id, b.Pasted.Before.Revision), (b.Pasted.After.Id, b.Pasted.After.Revision) }));
            return new LookUndoReport(written.Count, kept + back.Count - written.Count);
        } finally {
            coverSaves.Release();
            pastes.Release();
        }
    });
}
