using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Background;

/// <summary>What a new file made from an original does to it when it takes its place: the video's times kept (a video), the box kept
/// (a photo's pixels; a video's box in parts of its picture, with the turn it was drawn at).</summary>
public sealed record OriginalChange(VideoTrim? Trim = null, PhotoCrop? Crop = null, CropFraction? Box = null, double BoxTurn = 0, bool PhotoEdit = false, FileFacts? Seen = null);

/// <summary>How a new file took its original's place: done (the old one is in the Recycle Bin and Ctrl+Z puts it back), or why not,
/// and where the new file is then (null: nowhere, nothing was made or it went).</summary>
public sealed record ReplaceOutcome(bool Done, string Words, string? Kept = null) {
    public static ReplaceOutcome Not(string words, string? kept = null) => new(false, words, kept);
}

/// <summary>How [Throw this part away] went: the new video made (as a new file when it did not take the original's place), whether it
/// took the original's place, and why not when it was meant to (null: it was not meant to, or it did).</summary>
public sealed record DiscardOutcome(CutOutcome Made, bool Replaced, string? Why = null);

// A new file takes its original's place: a video without a part thrown away, at once; a part or a box kept as a new
// file, when the person presses [Send the original to the Recycle Bin] on its notice. Nobody is asked; the old file
// goes to the Recycle Bin and can be put back from there (Ctrl+Z, [Undo]).
//
// The order and the care are those of a photo's original cut (Catalog.PhotoCut.cs), so that no file is ever lost:
// 1. The original is held (Guard) while it is worked on.
// 2. The new file is finished and read again first: a video made in a hidden folder of the program's beside the original (on its drive,
//    under its name; the making itself reads it back, Usable), a new file moved into such a folder beside itself.
// 3. Any large view showing the original lets go of it.
// 4. It goes into the file queue onto the original's place, [Replace] for the very file that was there (its size and time): the queue
//    puts it beside the original under a hidden name, sends the old one to the Recycle Bin, gives the new one the name, and writes all
//    of it down in its journal as it goes. The record of the original, with its thumbnails and tags, stays with the new file in the same
//    step (LibraryStore.FixRecords with JobOptions.Trimmed or Cropped): a video's thumbnail times move to where they are in the new one.
//    Where there is no Recycle Bin nothing is tried (asked before anything is made).
// 5. A new file with another ending (an MP4 made from an MKV) can't take the old name: it goes beside it under the old name with its
//    own ending, then the old one goes to the Recycle Bin, then the record follows (both files are there until the old one went).
// A failure keeps the original as it was, and the new file as a new file where new files go (or where it was); nothing made is lost.
public sealed partial class Catalog {
    const string SideFolderStart = ".albumplayer-cut-";
    const string SideFoldersName = "cut-folders.txt";
    static readonly Lock SideGate = new();
    // The hidden folders made in this run: work may be going on in them, so the look at the start leaves them alone.
    readonly ConcurrentDictionary<string, byte> sidesThisRun = new(StringComparer.OrdinalIgnoreCase);

    string SideFolders => Path.Combine(paths.Root, SideFoldersName);

    // ----- the hidden folders beside the files -----

    // A hidden folder of the program's in this folder, with a note of what its file is to replace (as the work folder's cuts have), and
    // written down so that one a sudden end leaves behind is looked at the next time. Null when it can't be made.
    string? MakeSideFolder(string folder, string original, FileStamp before, string giveBack) {
        string side = Path.Combine(folder, SideFolderStart + Guid.NewGuid().ToString("N")[..10]);
        sidesThisRun[side] = 0;
        try {
            lock (SideGate) File.AppendAllText(SideFolders, side + "\n", new UTF8Encoding(false));
            Directory.CreateDirectory(side);
            File.SetAttributes(side, File.GetAttributes(side) | FileAttributes.Hidden);
            File.WriteAllLines(Path.Combine(side, CutNoteName), [original, before.Size.ToString(CultureInfo.InvariantCulture), before.ModifiedFt.ToString(CultureInfo.InvariantCulture), giveBack]);
            return side;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            ErrorLog.Quiet(problem);
            DeleteCutFolder(side);
            return null;
        }
    }

    static bool IsSideFolder(string folder) => PathText.NameOf(PathText.TrimEnd(folder)).StartsWith(SideFolderStart, StringComparison.OrdinalIgnoreCase);

    void ForgetSideFolder(string side) {
        lock (SideGate) {
            try {
                if (!File.Exists(SideFolders)) return;
                var left = File.ReadAllLines(SideFolders).Where(l => l.Length > 0 && !PathText.Same(l, side)).ToList();
                if (left.Count == 0) File.Delete(SideFolders);
                else File.WriteAllText(SideFolders, string.Join("\n", left) + "\n", new UTF8Encoding(false));
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    // At the start: a hidden folder left beside a file whose turn never came, or whose end was not seen (no batch waits for it any more).
    // Its file goes back where its note says when the original is still there as it was (the new file of [Send the original to the
    // Recycle Bin]); else it goes with the folder by the work folder's rule (DeleteCutFolder). A drive that is not there waits.
    void SideFoldersAfterRecover(IReadOnlyList<string?> waiting) {
        List<string> listed;
        lock (SideGate) {
            try { listed = File.Exists(SideFolders) ? File.ReadAllLines(SideFolders).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : []; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return; }
        }
        foreach (string side in listed) {
            if (sidesThisRun.ContainsKey(side) || waiting.Any(w => w != null && PathText.Same(w, side))) continue;
            try {
                string? root = Path.GetPathRoot(side);
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                if (!Directory.Exists(side)) { ForgetSideFolder(side); continue; }
                GiveBackFrom(side);
                ClearLeftovers(side);
                DeleteCutFolder(side);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    // The file in a hidden folder beside it goes back to where its note says it came from (a free name there), while its original is
    // still there as it was. Its file is then nobody's to replace.
    static void GiveBackFrom(string side) {
        string note = Path.Combine(side, CutNoteName);
        if (!File.Exists(note)) return;
        string[] lines = File.ReadAllLines(note);
        if (lines.Length < 4 || lines[3].Length == 0) return;
        if (!long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out long size) ||
            !long.TryParse(lines[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long time)) return;
        if (FileIdentity.Of(lines[0]) is not { IsFolder: false } there || there.Size != size || there.ModifiedFt != time) return;
        // (Only a finished file: what a making cut short left is hidden, or still empty.)
        foreach (string file in Directory.EnumerateFiles(side).Where(f => !PathText.Same(f, note) && !Unfinished(f)).ToList())
            MoveToFreeName(file, Path.ChangeExtension(lines[3], Path.GetExtension(file)));
    }

    static bool Unfinished(string file) {
        var info = new FileInfo(file);
        return info.Length == 0 || (info.Attributes & FileAttributes.Hidden) != 0;
    }

    // What a making cut short left in a hidden folder of the program's (its file under a hidden name, or the empty one that held its
    // name) goes; nothing else in it is ever touched.
    static void ClearLeftovers(string side) {
        string note = Path.Combine(side, CutNoteName);
        foreach (string file in Directory.EnumerateFiles(side).Where(f => !PathText.Same(f, note) && Unfinished(f)).ToList()) {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }
    }

    // Moved to this path, or to a free name beside it; never over anything. The path it went to.
    static string MoveToFreeName(string file, string wanted) {
        string folder = PathText.Parent(wanted) ?? "", stem = Path.GetFileNameWithoutExtension(wanted), ending = Path.GetExtension(wanted);
        Directory.CreateDirectory(folder);
        string to = wanted;
        for (int i = 2; ; i++) {
            try {
                if (!File.Exists(to)) { File.Move(file, to, false); break; }
            } catch (IOException) when (File.Exists(to) && i < 50) { }
            to = Path.Combine(folder, stem + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + ending);
        }
        try { File.SetAttributes(to, File.GetAttributes(to) & ~FileAttributes.Hidden); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return to;
    }

    /// <summary>Whether the drive this file is on keeps a Windows Recycle Bin (asked of Windows' own tables; nothing on it is read).</summary>
    public static bool BinFor(string path) => RecycleBin.RootOf(Volumes.RealPath(path)) is { } root && RecycleBin.HasBin(root);

    // ----- [Throw this part away] -----

    /// <summary>Event: a video kept from the last run that was to take its original's place, made now. Any thread.</summary>
    public event Action<string, DiscardOutcome>? DiscardResumed;

    /// <summary>
    /// [Throw this part away]: a new video without <paramref name="part"/>. By the setting, it takes the original's place
    /// and the original goes to the Recycle Bin; else, or on a drive with no Recycle Bin, it is a new file where new files
    /// go. Behind, as a new video is made; the task ends when all of it is over.
    /// </summary>
    public Task<DiscardOutcome> DiscardPart(string source, Part part, CutHow how, Action<double>? told = null, Action<string>? why = null, SubtitleBurn? burn = null, FileFacts? seen = null) =>
        DiscardPart(source, new VideoEdit { Removed = [part], Burn = burn, Seen = seen }, how, told, why, known: 0, kept: false);

    public Task<DiscardOutcome> CropOriginal(string source, VideoEdit edit, Action<double> told, Action<string> why) =>
        DiscardPart(source, edit, CutHow.Exact, told, why, known: 0, kept: false);

    Task<DiscardOutcome> DiscardPart(string source, VideoEdit edit, CutHow how, Action<double>? told, Action<string>? why, long known, bool kept) {
        bool replace = edit.Boxed || AppState.Settings.Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin;
        bool bin = replace && (BinForChecks != null || BinFor(source));
        if (!bin || !canWrite)
            return EditVideo(source, edit, how, told, why, known, kept).ContinueWith(t => {
                var made = t.IsCompletedSuccessfully ? t.Result : CutOutcome.Not(CutTrouble.Failed);
                return new DiscardOutcome(made, false, replace && made.File != null ? ReplaceTexts.NoBinKept.Now : null);
            }, TaskScheduler.Default);
        // What the original was when it was asked: a file changed meanwhile is not replaced.
        FileStamp? asked = null;
        string? side = null;
        // (Where it goes when it does not take the place after all: where new files go, as a new file.)
        string KeptPlace(string from) => Path.Combine(NewFiles.FolderFor(from, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder()),
            NewFiles.StemFor(PathText.NameOf(from), null, L.P("_편집", "_edit")) + Path.GetExtension(from));
        string? MakeSide(string from) {
            if (FileIdentity.Of(from) is not { IsFolder: false } stamp || edit.Seen is { } expected && !stamp.Matches(expected)) return null;
            asked = stamp;
            side = MakeSideFolder(PathText.Parent(from) ?? "", from, stamp, KeptPlace(from));
            return side;
        }
        return EditVideo(source, edit, how, told, why, known, kept, into: MakeSide).ContinueWith(async t => {
            var made = t.IsCompletedSuccessfully ? t.Result : CutOutcome.Not(CutTrouble.Failed);
            if (made.File is not { } file || asked is not { } before) {
                if (side != null) { DeleteCutFolder(side); }
                return new DiscardOutcome(made, false);
            }
            var change = new OriginalChange(Trim: made.Trim, Box: edit.Crop, BoxTurn: edit.Turn);
            var swapped = made.BurnLeft ? ReplaceOutcome.Not(CutTexts.BurnLeft.Now)
                : await SwapIn(source, file, before, await VideoCropOf(source, change).ConfigureAwait(false), giveBack: null).ConfigureAwait(false);
            if (swapped.Done) {
                if (side != null) DeleteCutFolder(side);
                return new DiscardOutcome(made with { File = swapped.Kept ?? source, Elsewhere = false }, true);
            }
            // (Not swapped: the new video is kept as a new file, where new files go.)
            string? keptAt = swapped.Kept;
            if (keptAt == null && File.Exists(file)) {
                try {
                    keptAt = await Disk.Run(file, WorkRank.OnScreen, () => MoveToFreeName(file, Path.ChangeExtension(KeptPlace(source), Path.GetExtension(file)))).ConfigureAwait(false);
                    _ = NoteMade(keptAt, source, MadeHow.PartCut, made.StartMs, made.EndMs);
                    Made(keptAt);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); keptAt = null; }
            }
            // (Still held by the queue, paused in the list of work: the folder stays until it is over, or the next start.)
            if (side != null && swapped.Kept == null) DeleteCutFolder(side);
            return new DiscardOutcome(keptAt == null ? CutOutcome.Not(CutTrouble.Failed) : made with { File = keptAt }, false, swapped.Words);
        }, TaskScheduler.Default).Unwrap();
    }

    // Direct crop and replacing from a saved copy must move thumbnail coordinates by the very same
    // pixel rectangle as the encoder uses, including clipping at the frame edge and even dimensions.
    async Task<OriginalChange> VideoCropOf(string original, OriginalChange change) {
        if (change.Box is not { } box || FfprobePath is not { } ffprobe) return change;
        var facts = await Disk.Run(original, WorkRank.OnScreen, () => Ffmpeg.Probe(ffprobe, original, default)).ConfigureAwait(false);
        if (facts is not { } f) return change;
        var (w, h) = f.Upright;
        if (w > 0 && h > 0 && change.Crop == null && CoverPlan.NormalTurn(change.BoxTurn) == 0) {
            var plan = CoverPlan.From(w, h, box, 0, int.MaxValue / 4).Inside();
            var (cw, ch) = plan.ClipSize;
            change = change with { Crop = new PhotoCrop((int)Math.Round(plan.MiddleX - plan.CutWidth / 2.0),
                (int)Math.Round(plan.MiddleY - plan.CutHeight / 2.0), cw, ch, w, h) };
        }
        if (change.Trim == null && f.DurationMs > 0) change = change with { Trim = new VideoTrim([new Part(0, f.DurationMs)], f.DurationMs) };
        return change;
    }

    // ----- [Send the original to the Recycle Bin] -----

    /// <summary>
    /// [Send the original to the Recycle Bin] on the notice of a new file made from <paramref name="original"/>: the new
    /// file takes the original's place and name, with its thumbnails and tags, and the original goes to the Windows
    /// Recycle Bin. Ctrl+Z puts it back. Behind; the task ends when it is over.
    /// </summary>
    public Task<ReplaceOutcome> ReplaceOriginal(string original, string made, OriginalChange change) => Task.Run(async () => {
        if (!canWrite || closed) return ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
        if (BinForChecks == null && !BinFor(original)) return ReplaceOutcome.Not(ReplaceTexts.NoBin.Now);
        if (FileIdentity.Of(original) is not { IsFolder: false } before) return ReplaceOutcome.Not(ReplaceTexts.OriginalGone.Now);
        if (change.Seen is { } expected && !before.Matches(expected)) return ReplaceOutcome.Not(ReplaceTexts.ChangedMeanwhile.Now);
        if (FileIdentity.Of(made) is not { IsFolder: false, Size: > 0 } ready) return ReplaceOutcome.Not(ReplaceTexts.MadeGone.Now);
        if (PathText.Same(original, made) || ready.FileId != 0 && ready.FileId == before.FileId && ready.VolumeSerial == before.VolumeSerial)
            return ReplaceOutcome.Not(ReplaceTexts.ChangedMeanwhile.Now);
        if (Guard.Holds(made)) return ReplaceOutcome.Not(ReplaceTexts.Busy.Now);
        using var holdMade = Guard.Take(made, 0, ReplaceTexts.Working.Now);
        change = await VideoCropOf(original, change).ConfigureAwait(false);
        // (The record stays with the new file only for what it knows was done: without any change marker, nothing is tried.)
        if (change.Trim == null && change.Crop == null && !change.PhotoEdit) return ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
        // A view showing the new file lets go of it while it moves, and opens it where it is then.
        var (letGoMade, madeViewers) = await LetGoInViewers(made, ReplaceTexts.Working.Now).ConfigureAwait(false);
        try {
            if (!letGoMade) return ReplaceOutcome.Not(ReplaceTexts.Unsaved.Now);
            var outcome = await MoveAndSwap(original, made, before, change).ConfigureAwait(false);
            // (Paused in the queue, the new file is still in the hidden folder: the view keeps its name and waits.)
            if (outcome.Kept is { } now && !PathText.Same(now, made) && !IsSideFolder(PathText.Parent(now) ?? "")) {
                var newFacts = FileIdentity.Of(now)?.Facts;
                foreach (var viewer in madeViewers) viewer.Engine?.FileReplaced(made, now, null, newFacts);
            }
            return outcome;
        } finally { TakeBackInViewers(madeViewers); }
    });

    // The new file moves into a hidden folder beside it under the original's name (with its own ending), and takes the original's place.
    async Task<ReplaceOutcome> MoveAndSwap(string original, string made, FileStamp before, OriginalChange change) {
        string stem = Path.GetFileNameWithoutExtension(PathText.NameOf(original));
        var (side, work) = await Disk.Run(made, WorkRank.OnScreen, () => {
            string? folder = MakeSideFolder(PathText.Parent(made) ?? "", original, before, made);
            if (folder == null) return ((string?)null, (string?)null);
            string to = Path.Combine(folder, stem + Path.GetExtension(made));
            try { File.Move(made, to, false); return (folder, to); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); DeleteCutFolder(folder); return (null, null); }
        }).ConfigureAwait(false);
        if (side == null || work == null) return ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
        var outcome = await SwapIn(original, work, before, change, giveBack: made).ConfigureAwait(false);
        // (Not done: the new file goes back to its own name, unless the queue still holds it.)
        if (!outcome.Done && outcome.Kept == null && File.Exists(work)) {
            try { outcome = outcome with { Kept = await Disk.Run(work, WorkRank.OnScreen, () => MoveToFreeName(work, made)).ConfigureAwait(false) }; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
        if (outcome.Done || !File.Exists(work)) DeleteCutFolder(side);
        // The new file's own record waits for its file from now on: that file is the original now.
        if (outcome.Done && model.Volumes.TryStore(made, out var madePlace) && model.ItemAt(madePlace) is { } madeItem)
            try {
                if (await library.GiveWay(madeItem.Id, madePlace).ConfigureAwait(false) is { } went) ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = [went] });
            } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        if (outcome.Done) ((IFileWorkHost)this).FilesChanged([PathText.Parent(made) ?? made]);
        return outcome;
    }

    /// <summary>What [Throw this part away] made, in words for the person: in the original's place, or a new file and why.</summary>
    public static string DiscardWords(DiscardOutcome outcome, string file) =>
        (outcome.Replaced ? CutTexts.Discarded : CutTexts.DiscardedNew).Format(PathText.NameOf(file), TimeText.Length(outcome.Made.LengthMs))
        + (outcome.Made.StayedMs >= 50 ? EditTexts.Stayed.Format((outcome.Made.StayedMs / 1000).ToString("0.0", CultureInfo.InvariantCulture)) : "")
        + (outcome.Made.SubtitlesLeft ? CutTexts.SubtitlesLeft.Now : "")
        + (outcome.Made.FellBack ? CutTexts.FellBack.Now : "")
        + (outcome.Made.BurnLeft && outcome.Why != CutTexts.BurnLeft.Now ? CutTexts.BurnLeft.Now : "")
        + (outcome.Why is { Length: > 0 } why ? " · " + why : "");

    // ----- the swap -----

    // The last swap of this run that can be put back: the old file's path, where the new one is (the same path, unless it had another
    // ending), where the old one is in the bin, both as they were, the record, and what was done to its thumbnails.
    sealed record SwapDone(string OldPath, string NowPath, string Binned, FileStamp Old, FileStamp New, long ItemId, PhotoCrop? Crop, bool Trimmed,
        long OldDurationMs, IReadOnlyList<LibraryStore.CoverTimes> Times);
    SwapDone? lastSwap;
    // Swaps being done now, by the original's path: where the old file went in the Recycle Bin ("" until it went). (The same table as a
    // photo's cut: the queue's Recycle tells it.)

    // The finished new file at <work> takes the place of <original>, which was <before> when it was asked. giveBack: where <work> came
    // from (it goes back there when this is not done); null: it was made where it is.
    async Task<ReplaceOutcome> SwapIn(string original, string work, FileStamp before, OriginalChange change, string? giveBack) {
        if (!canWrite || closed || files is not { } engine) return ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
        if (Guard.Holds(original)) return ReplaceOutcome.Not(ReplaceTexts.Busy.Now);
        if (engine.Batches.Any(b => b.State is BatchState.Waiting or BatchState.Running)) return ReplaceOutcome.Not(PhotoCutTexts.QueueBusy.Now);
        using var hold = Guard.Take(original, 0, ReplaceTexts.Working.Now);
        using var marked = MarkCutting(original);
        if (FileIdentity.Of(original) is not { IsFolder: false } now || !now.Matches(before))
            return ReplaceOutcome.Not(ReplaceTexts.ChangedMeanwhile.Now);
        // The record and its thumbnails' times as they are, for an undo.
        long itemId = 0, oldDuration = 0;
        List<LibraryStore.CoverTimes> times = [];
        var record = model.Volumes.TryStore(original, out var oldPlace) ? model.ItemAt(oldPlace) : null;
        bool known = record != null;
        if (record != null) {
            itemId = record.Id;
            oldDuration = record.DurationMs;
            try { times = await library.CoverTimesOf(record.Id).ConfigureAwait(false); }
            catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
        }
        bool sameEnding = string.Equals(Path.GetExtension(work), Path.GetExtension(original), StringComparison.OrdinalIgnoreCase);
        var (letGo, viewers) = await LetGoInViewers(original, ReplaceTexts.Working.Now).ConfigureAwait(false);
        string nowPath = original;
        FileStamp? expected;
        try {
            if (!letGo) return ReplaceOutcome.Not(ReplaceTexts.Unsaved.Now);
            string binned;
            if (sameEnding) {
                cutBins[original] = "";
                var queued = await engine.Enqueue(new TransferRequest {
                    Items = [new TransferItem { From = work, TargetFolder = PathText.Parent(original) ?? "", Decided = ConflictChoice.Replace, SeenSize = before.Size, SeenModifiedFt = before.ModifiedFt, SeenFileId = before.FileId }],
                    Copy = false, Verify = true, Title = ReplaceTexts.Job.Format(PathText.NameOf(original)), Cropped = change.Crop, Trimmed = change.Trim,
                }).ConfigureAwait(false);
                if (queued.Batch is not { } batch) return ReplaceOutcome.Not(queued.Rejected.Count > 0 ? ReplaceTexts.Failed.Now + " · " + queued.Rejected[0] : ReplaceTexts.Failed.Now);
                var ended = await Ended(batch).ConfigureAwait(false);
                var file = ended.Files[0];
                if (file.Outcome is not (FileOutcome.Moved or FileOutcome.Copied or FileOutcome.CopiedOriginalKept)) {
                    string reason = file.Why is { Length: > 0 } said ? said : ended.State == BatchState.Paused ? PhotoCutTexts.Paused.Now : "";
                    // (Paused in the list of work: the queue still holds the new file and may go on with it.)
                    return ReplaceOutcome.Not(reason.Length > 0 ? ReplaceTexts.Failed.Now + " · " + reason : ReplaceTexts.Failed.Now, ended.State == BatchState.Paused ? work : null);
                }
                if (file.Arrived is not { } destination || file.ArrivalStamp is not { } stamp)
                    return ReplaceOutcome.Not(ReplaceTexts.CheckArrival.Format(original));
                if (!string.Equals(destination, original, StringComparison.Ordinal))
                    return ReplaceOutcome.Not(ReplaceTexts.OtherName.Format(destination), destination);
                expected = stamp;
                binned = cutBins.TryGetValue(original, out string? where) ? where : "";
            } else {
                // Beside it under its name with the new ending, then the old one to the Recycle Bin, then the record follows.
                string folder = PathText.Parent(original) ?? "";
                expected = FileIdentity.Of(work);
                if (expected == null) return ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
                nowPath = await Disk.Run(original, WorkRank.OnScreen, () => MoveToFreeName(work, Path.Combine(folder, Path.GetFileNameWithoutExtension(PathText.NameOf(original)) + Path.GetExtension(work)))).ConfigureAwait(false);
                try { binned = SendToBin(original, before); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or COMException) {
                    ErrorLog.Quiet(problem);
                    ((IFileWorkHost)this).FilesChanged([folder]);
                    return ReplaceOutcome.Not(ReplaceTexts.KeptBeside.Format(PathText.NameOf(nowPath)), nowPath);
                }
                if (known && itemId != 0 && model.Volumes.TryStore(nowPath, out var newPlace) && FileIdentity.Of(nowPath) is { } arrived) {
                    var facts = new FileFacts(arrived.Size, arrived.ModifiedFt, arrived.CreatedFt, FileIdentity.IdsTrusted(nowPath) ? arrived.FileId : 0);
                    try {
                        if (await library.ReplaceMoveRecords(itemId, oldPlace, newPlace, change.Crop, change.Trim, facts).ConfigureAwait(false) is { } moved)
                            ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = [moved] });
                        await CoversAgain(itemId).ConfigureAwait(false);
                    } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
                }
                ((IFileWorkHost)this).FilesChanged([folder]);
            }
            // The views open the new file where they were (before they take it back, in the finally below).
            if (FileIdentity.Of(nowPath) is not { IsFolder: false } placed || !placed.Matches(expected.Value))
                return ReplaceOutcome.Not(ReplaceTexts.CheckArrival.Format(nowPath));
            var newFacts = placed.Facts;
            foreach (var viewer in viewers) viewer.Engine?.FileReplaced(original, nowPath, change.Trim is { } trim ? trim.Map : null, newFacts);
            // The undo: what is there now, and the thumbnails' times then and now.
            if (binned.Length > 0) {
                List<LibraryStore.CoverTimes> paired = [];
                if (change.Trim != null && itemId != 0 && times.Count > 0) {
                    try {
                        var after = (await library.CoverTimesOf(itemId).ConfigureAwait(false)).ToDictionary(c => c.CoverId);
                        foreach (var t in times) if (after.TryGetValue(t.CoverId, out var a)) paired.Add(t with { NewSceneMs = a.SceneMs, NewClipFromMs = a.ClipFromMs });
                    } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
                }
                lock (undoGate) lastSwap = new SwapDone(original, nowPath, binned, before, placed, itemId, change.Crop, change.Trim != null, oldDuration, paired);
            }
            return new ReplaceOutcome(true, ReplaceTexts.Done.Now, nowPath);
        } finally {
            cutBins.TryRemove(original, out _);
            TakeBackInViewers(viewers);
        }
    }

    /// <summary>Whether Ctrl+Z can put back the original that a new file took the place of (in this run, while the old one is in the bin).</summary>
    public bool CanUndoSwap(string path) { lock (undoGate) return lastSwap is { } s && (PathText.Same(s.NowPath, path) || PathText.Same(s.OldPath, path)); }

    /// <summary>
    /// The last swap is put back: the new file goes to the Recycle Bin, the old one comes out of it to its place, and the record takes it
    /// again with its thumbnails' times (and boxes). Not when either file has changed since. Behind; says how it went.
    /// </summary>
    public Task<(bool Done, string Words, string? Path)> UndoSwap(string path) => Task.Run(async () => {
        SwapDone? swap;
        lock (undoGate) swap = lastSwap is { } s && (PathText.Same(s.NowPath, path) || PathText.Same(s.OldPath, path)) ? s : null;
        if (swap == null || !canWrite || closed) return (false, PhotoCutTexts.UndoNothing.Now, (string?)null);
        if (Guard.Holds(swap.NowPath)) return (false, ReplaceTexts.Busy.Now, null);
        using var hold = Guard.Take(swap.NowPath, 0, PhotoCutTexts.Undo.Now);
        using var marked = MarkCutting(swap.NowPath);
        void Forget() { lock (undoGate) if (ReferenceEquals(lastSwap, swap)) lastSwap = null; }
        if (FileIdentity.Of(swap.NowPath) is not { } now || !now.Matches(swap.New)) {
            Forget();
            return (false, ReplaceTexts.UndoChanged.Now, null);
        }
        if (FileIdentity.Of(swap.Binned) is not { } old || !old.Matches(swap.Old)) {
            Forget();
            return (false, ReplaceTexts.UndoGone.Now, null);
        }
        // (With another ending, the old name may have been taken meanwhile.)
        if (!PathText.Same(swap.NowPath, swap.OldPath) && File.Exists(swap.OldPath)) { Forget(); return (false, ReplaceTexts.UndoChanged.Now, null); }
        var (letGo, viewers) = await LetGoInViewers(swap.NowPath, PhotoCutTexts.Undo.Now).ConfigureAwait(false);
        try {
            if (!letGo) return (false, ReplaceTexts.Unsaved.Now, null);
            string newBinned;
            try { newBinned = SendToBin(swap.NowPath, now); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or COMException) {
                ErrorLog.Quiet(problem);
                return (false, problem.Message, null);
            }
            try { FileIdentity.RenameChecked(swap.Binned, swap.OldPath, old); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(problem);
                // The place is not left empty: the new one comes back out of the bin.
                try {
                    if (newBinned.Length == 0) throw new IOException("not told where it went");
                    FileIdentity.RenameChecked(newBinned, swap.NowPath, now);
                    DropBinNote(newBinned);
                } catch (Exception worse) when (worse is IOException or UnauthorizedAccessException) {
                    ErrorLog.Quiet(worse);
                    Forget();
                    return (false, ReplaceTexts.UndoHalf.Now, null);
                }
                return (false, ReplaceTexts.UndoGone.Now, null);
            }
            DropBinNote(swap.Binned);
            Forget();
            if (swap.ItemId != 0 && FileIdentity.Of(swap.OldPath) is { } back && model.Volumes.TryStore(swap.OldPath, out var place) && model.Volumes.TryStore(swap.NowPath, out var from)) {
                var facts = new FileFacts(back.Size, back.ModifiedFt, back.CreatedFt, FileIdentity.IdsTrusted(swap.OldPath) ? back.FileId : 0);
                try {
                    ItemRecord? kept = null;
                    if (swap.Trimmed || !from.Equals(place)) kept = await library.UntrimRecords(swap.ItemId, from, place, facts, swap.OldDurationMs, swap.Times).ConfigureAwait(false);
                    if (swap.Crop is { } crop) kept = await library.UncutRecords(swap.ItemId, place, crop, facts).ConfigureAwait(false) ?? kept;
                    if (kept != null) ((IFileWorkHost)this).RecordsChanged(new RecordsChange { Moved = [kept] });
                    await CoversAgain(swap.ItemId).ConfigureAwait(false);
                } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException) { ErrorLog.Quiet(problem); }
            }
            var oldFacts = FileIdentity.Of(swap.OldPath)?.Facts;
            foreach (var viewer in viewers) viewer.Engine?.FileReplaced(swap.NowPath, swap.OldPath, null, oldFacts);
            ((IFileWorkHost)this).FilesChanged([PathText.Parent(swap.OldPath) ?? swap.OldPath]);
            return (true, ReplaceTexts.Undone.Now, (string?)swap.OldPath);
        } finally { TakeBackInViewers(viewers); }
    });

    // ----- a photo's box as a new file -----

    /// <summary>
    /// [Keep only this box as a new file] for a photo: crops the selected box (same
    /// checks; JPG without compressing again), saved as a new file where new files go. The original stays as it is. Behind.
    /// </summary>
    public Task<(string? File, PhotoCrop? Crop, string? Why, int Widened)> CutPhotoToNewFile(string path, DrawnArea box, FileFacts? seen = null) => Task.Run(() => {
        if (!canWrite || closed) return ((string?)null, (PhotoCrop?)null, (string?)PhotoCutTexts.Failed.Now, 0);
        var kind = PhotoCut.KindOf(path);
        if (kind == PhotoCut.Kind.None) return (null, null, PhotoCutTexts.NotThisKind.Format(Path.GetExtension(path).TrimStart('.').ToUpperInvariant()), 0);
        if (Guard.Holds(path)) return ((string?)null, (PhotoCrop?)null, (string?)PhotoCutTexts.Busy.Now, 0);
        using var hold = Guard.Take(path, 0, ReplaceTexts.Working.Now);
        var ready = PrepareCut(path, kind, box, out string? why, seen);
        if (ready == null) return (null, null, why ?? PhotoCutTexts.Failed.Now, 0);
        try {
            string wanted = NewFiles.FolderFor(path, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
            string stem = NewFiles.StemFor(PathText.NameOf(path), null, L.P("_편집", "_edit")), ending = Path.GetExtension(path);
            byte[] made = File.ReadAllBytes(ready.Temp);
            foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
                string? final = null;
                try {
                    final = Pictures.ReserveName(where, stem, ending);
                    using (var output = new FileStream(final, FileMode.Truncate, FileAccess.Write, FileShare.None)) {
                        output.Write(made);
                        output.Flush(true);
                    }
                    if (!File.ReadAllBytes(final).AsSpan().SequenceEqual(made)) throw new IOException("read back otherwise");
                    _ = NoteMade(final, path, MadeHow.NewFile, null);
                    return (final, ready.Crop, (string?)null, ready.Widened);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) {
                    ErrorLog.Quiet(problem);
                    try { if (final != null && File.Exists(final) && new FileInfo(final).Length == 0) File.Delete(final); } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { }
                }
            }
            return (null, null, PhotoCutTexts.Failed.Now, 0);
        } finally { DeleteCutFolder(Path.GetDirectoryName(ready.Temp)); }
    });
}
