using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

/// <summary>What a cover is to be made from: the original, the part of it, and how it is turned and adjusted.</summary>
public sealed record CoverDraft {
    public bool? Export { get; init; }
    /// <summary>The original, as Windows names it now.</summary>
    public required string Path { get; init; }
    /// <summary>What the folder's list knows of it (size, times, file number); null to ask the disk.</summary>
    public FileEntry? File { get; init; }
    public bool CaseExact { get; init; }
    /// <summary>The cover being changed; 0 for a new one.</summary>
    public long CoverId { get; init; }
    /// <summary>Where the scene is in the video; null for a photo or a picture made outside.</summary>
    public double? SceneMs { get; init; }
    public CropFraction Crop { get; init; } = CropFraction.Whole;
    public double Rotation { get; init; }
    public AdjustValues Adjust { get; init; } = AdjustValues.None;
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    /// <summary>A picture made outside, to be kept with the cover and cut from (a new outside cover, or another picture for one
    /// that is being changed); "" otherwise.</summary>
    public string OutsideFile { get; init; } = "";
    /// <summary>The upright scene the cut is taken from, when whoever asks has it already (a video's scene).
    /// Without it the picture file is read here.</summary>
    public RawFrame? Frame { get; init; }
    /// <summary>A video's length, when known (kept with the original's record).</summary>
    public double DurationMs { get; init; }
    /// <summary>The part its few seconds move in, as the person chose it in the column: how long (null: as it was, or as
    /// long as the settings say for a new one) and from where (null with a length: from its scene).</summary>
    public double? ClipSeconds { get; init; }
    public double? ClipFromMs { get; init; }
}

public sealed record CoverOutcome(CoverRecord? Cover, string Problem = "") {
    public bool Made => Cover != null;
}

// Covers and tags: making, changing, hiding, ordering, the cover bin, and the few seconds that move in a tile.
public sealed partial class Catalog {
    const long BinDays = 30;

    /// <summary>What is being worked on, so nothing else moves it away meanwhile (step 5's file work asks here).</summary>
    public EditGuard Guard { get; } = new();
    /// <summary>The player that moves the one tile the mouse is on.</summary>
    public TilePlayer TilePlayer { get; } = new();

    ClipMaker? clips;
    readonly SemaphoreSlim coverSaves = new(1);
    /// <summary>For the checks: the maker of the few seconds of video (null until the tools were found).</summary>
    internal ClipMaker? ClipsForChecks => clips;
    /// <summary>For the checks: what the last few seconds made were made with, and how long they took.</summary>
    internal (ClipResult Result, double Ms)? LastClipForChecks { get; private set; }

    /// <summary>For the checks: the tools are here (the check program has no "tools" folder beside it).</summary>
    internal void UseToolsForChecks(string? ffmpeg, string? ffprobe) {
        FfmpegPath = ffmpeg;
        FfprobePath = ffprobe;
        Tiles.FfmpegPath = ffmpeg;
        StartMaking();
    }

    // Called once the bundled tools were looked for (after the first screen).
    void StartMaking() {
        // (Tidying the covers' folders needs no tools.)
        PurgeOldBin();
        SweepOldRevisions();
        SweepFullParts();
        // (The copies to play 4K videos from: their list, read behind. One there plays without the tools.)
        StartCopies();
        ReadWaiting();
        if (FfmpegPath == null) return;
        ReadWants();
        string driver = "";
        try { driver = Graphics.DriverSignature(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        clips = new ClipMaker(FfmpegPath, paths.WorkDir, new H264Chooser(FfmpegPath, Path.Combine(paths.Root, "encoder.txt"), driver), FfprobePath);
    }

    // A changed cover's old picture and video are taken away twenty seconds after the change. When the program was
    // closed before that, they are still there: taken away now, behind (the folders of the covers that were ever
    // changed are looked into, on C:).
    void SweepOldRevisions() {
        var changed = model.Covers.Where(c => c.Revision > 1).Select(c => (c.Id, c.Revision, c.OutsidePicture)).ToList();
        if (changed.Count == 0) return;
        _ = Task.Run(() => {
            foreach (var (id, revision, outside) in changed) {
                try {
                    string folder = paths.CoverFolder(id);
                    if (!Directory.Exists(folder)) continue;
                    // The pictures made outside that another one took the place of, while that one is there.
                    int kept = OutsideNumber(outside);
                    if (kept > 0 && !File.Exists(Path.Combine(folder, outside))) kept = 0;
                    foreach (string file in Directory.EnumerateFiles(folder)) {
                        if (OutsideNumber(Path.GetFileName(file)) is >= 0 and var of0 && of0 < kept) { DeleteQuietly(file); continue; }
                        // "cover-3.jpg", "clip-3.mp4": the number is the cover's revision.
                        string name = Path.GetFileNameWithoutExtension(file);
                        int dash = name.LastIndexOf('-');
                        // "full-3.jpg", the picture at the original's size, goes with them (by its whole name and its place).
                        if (AppPaths.FullRevision(file) is >= 0 and var of) { if (of < revision) DeleteFull(file); continue; }
                        if (dash <= 0 || name[..dash] is not ("cover" or "clip")) continue;
                        if (int.TryParse(name.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number < revision) DeleteQuietly(file);
                    }
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            }
        });
    }

    // "outside.jpg" is the picture a thumbnail was first made from (0), "outside-3.png" the one it was cut from anew as its third
    // revision (3); -1 for any other name.
    static int OutsideNumber(string name) {
        string stem = Path.GetFileNameWithoutExtension(name);
        if (stem == "outside") return 0;
        return stem.StartsWith("outside-", StringComparison.Ordinal) && int.TryParse(stem.AsSpan(8), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0 ? number : -1;
    }

    // ----- where an original is, for the records -----

    // The place of a file as the records write it. A drive the records have not met yet is asked now (the person
    // is looking at a file on it, so it is awake) and gets its record. Null when it can't be told (a cloned disk).
    // A letter that only stands for a folder or a share (a network drive, subst) is taken for what it stands for, the way the
    // file work and [Keep] take it: a file there has one record, whichever way it was opened.
    internal async Task<StoredPath?> StoreFor(string path) {
        path = Volumes.RealPath(path);
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return new StoredPath(StoredPath.NoVolume, path);
        // The table of drives is a moment old, and at the start only assumed from last time until every drive has answered (a
        // sleeping one seconds later): the disk on the letter is asked whether it is the one the table takes it for (at most once a
        // second, see SameVolumeNow). Another disk there is no record's drive yet: the drives are asked as for a drive not met yet.
        if (model.Volumes.TryStore(path, out var known) && model.Volumes.IsPluggedIn(known.VolumeId) && (IoGuard.OnUi || SameVolumeNow(path, known))) return known;
        string? letter = VolumeTable.LetterOf(path);
        if (letter == null) return null;
        var mounted = new ConcurrentBag<MountedVolume>();
        await ReadDrives(mounted.Add).ConfigureAwait(false);
        var all = mounted.ToList();
        var drive = all.FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
        if (drive == null) return null;
        if (await library.EnsureVolume(drive, all).ConfigureAwait(false) == null) return null;
        var volumes = await library.LoadVolumes().ConfigureAwait(false);
        var table = new VolumeTable(volumes, all);
        Swap(m => m.WithVolumes(table));
        drives = all;
        return table.TryStore(path, out var place) ? place : null;
    }

    // A file as its folder list would have it, read from the disk in its drive's line: its size, times, and number where numbers last
    // (NTFS on a drive of this computer; 0 elsewhere, as a folder list has it). Null when it can't be read.
    async Task<FileEntry?> EntryOnDisk(string path) {
        try {
            var (stamp, trusted) = await Disk.Run(path, WorkRank.OnScreen, () => (FileIdentity.Of(path), FileIdentity.IdsTrusted(path))).ConfigureAwait(false);
            if (stamp is not { IsFolder: false } now) return null;
            string name = PathText.NameOf(path);
            return new FileEntry { Name = name, Size = now.Size, ModifiedFt = now.ModifiedFt, CreatedFt = now.CreatedFt, FileId = trusted ? now.FileId : 0, Kind = FileKinds.Of(name) };
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TaskCanceledException) { ErrorLog.Quiet(problem); return null; }
    }

    // The record of an original, made if it has none yet (a cover or a tag is about to be put on it).
    async Task<ItemRecord?> EnsureItemFor(string path, FileEntry? file, bool caseExact, int width = 0, int height = 0, double durationMs = 0, bool justMade = false) {
        var place = await StoreFor(path).ConfigureAwait(false);
        if (place == null) return null;
        // Not in a folder list in memory (opened straight from File Explorer, say): its number and times are read from the
        // disk, as the old app's OriginalLocator.Remember always did, so the record follows it when it is renamed or moved
        // outside the program, and a record of another file at this place is not taken for its own.
        file ??= await EntryOnDisk(path).ConfigureAwait(false);
        var have = model.ItemAt(place.Value, caseExact);
        // (Another file may have the name by now: the record goes to its own first, where that is found.)
        if (have != null && file != null && !LooksSame(have, file)) have = await StillAt(have, path, place.Value, caseExact).ConfigureAwait(false);
        if (have != null && file != null && !MayBeSame(have, file)) {
            if (!await MakeRoom(path, file, caseExact).ConfigureAwait(false)) return null;
            have = null;
        }
        if (have != null) return have;
        // Restored from the Recycle Bin, and its folder was not read since: it has its record, no new one is made.
        // (Of a file the program made this moment it is never asked: it may be the same to the last byte, and is not that one.)
        if (!justMade) foreach (var waiting in model.RecycledFrom(place.Value)) {
            if (caseExact && !string.Equals(waiting.Place.Path, place.Value.Path, StringComparison.Ordinal)) continue;
            try {
                var check = await Disk.Run(path, WorkRank.OnScreen, () => AlbumPlayer.Files.OriginalFinder.Check(waiting, model.Volumes)).ConfigureAwait(false);
                if (check.State != AlbumPlayer.Files.OriginalState.There || await AlbumPlayer.Files.OriginalFinder.Note(library, this, check).ConfigureAwait(false) is not { } back) continue;
                Swap(m => m.WithItem(back));
                return back;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TaskCanceledException) { ErrorLog.Quiet(problem); }
        }
        long size = file?.Size ?? 0, modified = file?.ModifiedFt ?? 0, created = file?.CreatedFt ?? 0;
        ulong fileId = file?.FileId ?? 0;
        var made = await library.EnsureItem(new ItemRecord {
            Place = place.Value, Size = size, ModifiedFt = modified, CreatedFt = created, FileId = fileId,
            Kind = (ItemKind)(int)FileKinds.Of(PathText.NameOf(path)), Width = width > 0 ? width : file?.Width ?? 0, Height = height > 0 ? height : file?.Height ?? 0,
            DurationMs = (long)Math.Max(0, durationMs), CaseExact = caseExact,
        }).ConfigureAwait(false);
        Swap(m => m.Item(made.Id) == null ? m.WithItem(made) : m);
        return made;
    }

    // ----- making and changing a cover -----

    // The upright picture a cover is cut from, and its true size. A photo for a small cover is read no bigger than needed.
    async Task<(SKBitmap? Picture, int Width, int Height)> ReadSource(CoverDraft draft, CoverRecord? existing, int longest) {
        if (draft.Frame != null) {
            var frame = CoverRender.FromFrame(draft.Frame);
            return (frame, frame.Width, frame.Height);
        }
        string file = draft.OutsideFile.Length > 0 ? draft.OutsideFile
            : existing is { IsOutside: true } ? Path.Combine(paths.CoverFolder(existing.Id), existing.OutsidePicture) : draft.Path;
        return await Disk.Run(file, WorkRank.OnScreen, () => {
            var size = CoverRender.SizeOf(file, FfmpegPath, FfprobePath);
            if (size == null) return ((SKBitmap?)null, 0, 0);
            var (w, h) = size.Value;
            var plan = CoverPlan.From(w, h, draft.Crop, draft.Rotation, longest);
            // How much of the source's size the cover needs (a cut of the whole 8,000 into 2,400: three tenths).
            double share = Math.Min(1.0, Math.Max(plan.Width / (double)plan.CutWidth, plan.Height / (double)plan.CutHeight));
            int need = (int)Math.Ceiling(Math.Max(w, h) * share);
            var picture = CoverRender.ReadPicture(file, FfmpegPath, need >= Math.Max(w, h) ? 0 : need);
            return (picture, w, h);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes a cover, or changes one: the still picture is written (long side 2,400 at most), the record is saved,
    /// and the grid shows it. For a video or a moving picture the few seconds that move in the tile are then made
    /// behind, as a job. The original is held in place until all of it is done.
    /// </summary>
    public Task<CoverOutcome> SaveCover(CoverDraft draft) => Task.Run(async () => {
        if (!canWrite) return new CoverOutcome(null, "the records are read only");
        var hold = Guard.Take(draft.Path, draft.CoverId, "cover");
        bool keepHold = false, entered = false;
        string tempStill = "", tempOutside = "";
        try {
            // One cover is saved at a time: a cover changed twice, one right after the other, is changed the second
            // time from what the first left (its picture's number and all), never from the same start.
            await coverSaves.WaitAsync().ConfigureAwait(false);
            entered = true;
            var existing = draft.CoverId != 0 ? model.Cover(draft.CoverId) : null;
            if (draft.CoverId != 0 && existing == null) return new CoverOutcome(null, "the cover is gone");
            var (picture, sourceWidth, sourceHeight) = await ReadSource(draft, existing, CoverRecord.LongestSide).ConfigureAwait(false);
            if (picture == null) return new CoverOutcome(null, "the source could not be read");
            // (Disposed here, unless it is handed on to make the picture at the original's size from.)
            bool handedOn = false;
            try {
                var plan = CoverPlan.From(sourceWidth, sourceHeight, draft.Crop, draft.Rotation);
                var adjust = draft.Adjust.Clamped();
                // Where the frame reaches past the picture there is nothing in the cover (no black). What the record keeps is
                // the frame: how many cells it takes, and where it is when the cover is changed.
                using var still = CoverRender.Render(picture, plan.Inside(), adjust, draft.Spots);
                bool outside = draft.OutsideFile.Length > 0 || existing is { IsOutside: true };
                var item = existing != null ? model.Item(existing.ItemId)
                    : await EnsureItemFor(draft.Path, draft.File, draft.CaseExact, outside ? 0 : sourceWidth, outside ? 0 : sourceHeight, draft.DurationMs).ConfigureAwait(false);
                if (item == null) return new CoverOutcome(null, "the drive can't be told apart");
                if (!outside && (item.Width != sourceWidth || item.Height != sourceHeight || draft.DurationMs > 0 && item.DurationMs == 0)) {
                    // The original's real size and length, now that they are known.
                    var better = item with { Width = sourceWidth, Height = sourceHeight, DurationMs = draft.DurationMs > 0 ? (long)draft.DurationMs : item.DurationMs };
                    WriteBehind(library.NoteItemFacts(item.Id, sourceWidth, sourceHeight, (long)draft.DurationMs));
                    Swap(m => m.WithItem(better));
                }
                CoverRecord? saved;
                // How long its few seconds are and where they start: the part the person chose in the column, else as they were (a
                // new one: from its scene, as long as the settings say).
                double seconds = draft.ClipSeconds ?? (existing == null ? AppState.Settings.Get(AppSettings.ClipSeconds) : ClipSecondsFor(existing));
                double? clipFrom = outside ? null : draft.ClipSeconds != null ? draft.ClipFromMs : existing?.ClipFromMs;
                if (existing == null) {
                    string outsideName = draft.OutsideFile.Length > 0 ? "outside" + Path.GetExtension(draft.OutsideFile).ToLowerInvariant() : "";
                    // The files are written first, under names of their own, and put in place the moment the record
                    // is there: a program that ends halfway leaves no cover without its picture.
                    try {
                        Directory.CreateDirectory(paths.WorkDir);
                        tempStill = Path.Combine(paths.WorkDir, "new-cover-" + Guid.NewGuid().ToString("N")[..10] + ".jpg");
                        CoverRender.SaveJpeg(still, tempStill);
                        if (outsideName.Length > 0) {
                            tempOutside = tempStill + ".outside";
                            File.Copy(draft.OutsideFile, tempOutside, true);
                        }
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                        ErrorLog.Quiet(problem);
                        return new CoverOutcome(null, problem.Message);
                    }
                    saved = await library.AddCover(new CoverRecord {
                        ItemId = item.Id, SceneMs = outside ? null : draft.SceneMs, Width = plan.Width, Height = plan.Height, Crop = plan.Crop, Rotation = plan.Turn,
                        Adjust = adjust, Spots = draft.Spots, OutsidePicture = outsideName, Revision = 1, ClipFromMs = clipFrom,
                    }).ConfigureAwait(false);
                    try {
                        Directory.CreateDirectory(paths.CoverFolder(saved.Id));
                        if (tempOutside.Length > 0) File.Move(tempOutside, Path.Combine(paths.CoverFolder(saved.Id), outsideName), true);
                        File.Move(tempStill, paths.CoverFile(saved.Id, saved.Revision), true);
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                        // A record without its picture is taken back.
                        ErrorLog.Quiet(problem);
                        await library.DeleteCovers([saved.Id]).ConfigureAwait(false);
                        DeleteFolderQuietly(paths.CoverFolder(saved.Id));
                        return new CoverOutcome(null, problem.Message);
                    }
                    // Keep the picture on disk while handing it to the preview job.
                    hold.Dispose();
                    hold = Guard.Take(draft.Path, saved.Id, "cover", allowsCoverBin: true);
                } else {
                    // A changed cover is written as a new file beside the old one; the record then points at the new one.
                    int revision = existing.Revision + 1;
                    // So is another picture made outside that it is cut from now: under a name of its own, so the one before and the
                    // record that names it are whole until the record names this one.
                    string otherName = draft.OutsideFile.Length > 0 ? "outside-" + revision.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(draft.OutsideFile).ToLowerInvariant() : "";
                    string other = otherName.Length > 0 ? Path.Combine(paths.CoverFolder(existing.Id), otherName) : "";
                    bool written = false;
                    try {
                        if (other.Length > 0) {
                            Directory.CreateDirectory(paths.WorkDir);
                            tempOutside = Path.Combine(paths.WorkDir, "new-cover-" + Guid.NewGuid().ToString("N")[..10] + ".outside");
                            File.Copy(draft.OutsideFile, tempOutside, true);
                        }
                        CoverRender.SaveJpeg(still, paths.CoverFile(existing.Id, revision));
                        written = true;
                        if (other.Length > 0) File.Move(tempOutside, other, true);
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                        ErrorLog.Quiet(problem);
                        if (written) DeleteQuietly(paths.CoverFile(existing.Id, revision));
                        return new CoverOutcome(null, problem.Message);
                    }
                    saved = await library.UpdateCover(existing with {
                        SceneMs = outside ? null : draft.SceneMs ?? existing.SceneMs, Width = plan.Width, Height = plan.Height, Crop = plan.Crop, Rotation = plan.Turn,
                        OutsidePicture = otherName.Length > 0 ? otherName : existing.OutsidePicture,
                        Adjust = adjust, Spots = draft.Spots, Revision = revision, HasClip = false,   // (the length is kept: what is made anew is as long)
                        ClipFromMs = clipFrom,
                        // (What the old app had drawn on it is not in the new picture: the pane said so. Its text is kept in old_cover.)
                        Drawings = Drawings.None,
                    }).ConfigureAwait(false);
                    if (saved == null) {
                        DeleteQuietly(paths.CoverFile(existing.Id, revision));
                        if (other.Length > 0) DeleteQuietly(other);
                        return new CoverOutcome(null, "the cover is gone");
                    }
                    // The old files go a little later: something may still be reading them to show them.
                    int old = existing.Revision;
                    long id = existing.Id;
                    string before = other.Length > 0 && existing.OutsidePicture.Length > 0 ? Path.Combine(paths.CoverFolder(id), existing.OutsidePicture) : "";
                    _ = Task.Delay(20000).ContinueWith(_ => {
                        DeleteQuietly(paths.CoverFile(id, old));
                        DeleteQuietly(paths.ClipFile(id, old));
                        DeleteFull(paths.FullFile(id, old));
                        if (before.Length > 0) DeleteQuietly(before);
                    }, TaskScheduler.Default);
                }
                // What is in the original is written down with it, where a file can be told by nothing else. (Its drive was read
                // for this; for a cover made of a picture from elsewhere it was not, and it may be asleep.)
                if (item.Signature == null && NumbersDontLast(item.Place, model) && (!outside || Disk.AwakeLately(draft.Path))) NoteContentSoon(item.Id, 1000);
                var cover = saved;
                // (Whether it is hidden, its place among its sisters and the bin are not this work's to say: they
                // may have been changed elsewhere meanwhile, and stay as they are now.)
                Swap(m => m.WithCover(m.Cover(cover.Id) is { } now ? cover with { Hidden = now.Hidden, Rank = now.Rank, TrashedUtc = now.TrashedUtc } : cover));
                // A scene time means the original moves (a video, a GIF, a moving WebP): there is something to play in the tile.
                if (!outside && cover.SceneMs != null && clips != null) {
                    keepHold = true;
                    _ = QueueClip(cover, seconds, hold);
                }
                // The picture at the original's size too, when the settings ask for it: behind, now that the thumbnail is
                // saved and shown. From the picture in hand when that is at the original's size (a video's scene always is),
                // else from the file, read again whole (a photo was read no bigger than the thumbnail needed).
                Task? full = null;
                if (AppState.Settings.Get(AppSettings.CoverFull)) {
                    bool whole = picture.Width == sourceWidth && picture.Height == sourceHeight;
                    string file = draft.Frame != null ? "" : outside ? Path.Combine(paths.CoverFolder(cover.Id), cover.OutsidePicture) : draft.Path;
                    handedOn = whole;
                    full = QueueFull(cover, draft.Crop, draft.Rotation, adjust, draft.Spots, whole ? picture : null, sourceWidth, sourceHeight, file);
                }
                UpdateExport(cover, draft.Export, full);
                return new CoverOutcome(cover);
            } finally { if (!handedOn) picture.Dispose(); }
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or TaskCanceledException) {
            ErrorLog.Quiet(problem);
            return new CoverOutcome(null, problem.Message);
        } finally {
            if (tempStill.Length > 0) DeleteQuietly(tempStill);
            if (tempOutside.Length > 0) DeleteQuietly(tempOutside);
            if (entered) coverSaves.Release();
            if (!keepHold) hold.Dispose();
        }
    });

    /// <summary>
    /// [Save as new file]: what is in the frame as a JPG file of its own, at the picture's own size (not the
    /// cover's 2,400), in the place the settings name. The original is not touched. Answers the file written and
    /// whether it had to go to the one folder for everything instead; null when it could not be saved.
    /// </summary>
    public async Task<(string? File, bool Elsewhere)> SaveNewFile(CoverDraft draft) {
        var job = Jobs.Start(JobKind2.Make, FolderTexts.NewFileJob.Format(PathText.NameOf(draft.Path)), canCancel: false, doing: FolderTexts.DoingNewFile.Now);
        bool saved = false;
        try {
            var written = await WriteNewFile(draft).ConfigureAwait(false);
            saved = written.File != null;
            return written;
        } finally { if (saved) job.Done(); else job.Failed(""); }
    }

    /// <summary>
    /// [Save the cover as a new file (original quality)] of a thumbnail's menu: what [Save as new file] of [Change the
    /// cover] makes, without opening anything. From the thumbnail's picture at the original's size when it has one (that
    /// is the very cut, already adjusted); else from what it was cut from: a video's scene at the thumbnail's moment read
    /// again at its own size, behind and in the turn of its drive, or the photo or the picture made outside as [Save as
    /// new file] reads it. The original and the thumbnail are not touched; the new file is tied to the original as [Save
    /// as new file]'s is. Why not, in plain words, when it can't be done.
    /// </summary>
    public async Task<(string? File, bool Elsewhere, LocalText? Why)> SaveCoverAsFile(CoverRecord cover) {
        var job = Jobs.Start(JobKind2.Make, FolderTexts.NewFileJob.Format(PathText.NameOf(OriginalOf(cover) ?? "")), canCancel: false, doing: FolderTexts.DoingNewFile.Now);
        bool saved = false;
        try {
            var written = await Task.Run(() => CoverAsFile(cover)).ConfigureAwait(false);
            saved = written.File != null;
            return written;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TaskCanceledException) {
            ErrorLog.Quiet(problem);
            return (null, false, CoverTexts.FileNotSaved);
        } finally { if (saved) job.Done(); else job.Failed(""); }
    }

    async Task<(string? File, bool Elsewhere, LocalText? Why)> CoverAsFile(CoverRecord cover) {
        string? original = OriginalOf(cover);
        // Its picture at the original's size: copied as it is, under a name of its own.
        if (FullOf(cover) is { } full) {
            string together = ViewerSetup.NewFilesFolder();
            string wanted = original != null ? NewFiles.FolderFor(original, AppState.Settings.Get(AppSettings.NewFilePlace), together) : together;
            string stem = NewFiles.StemFor(PathText.NameOf(original ?? full), cover.SceneMs, CoverTexts.EditedSuffix.Now);
            foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
                try {
                    string? written = await Disk.Run(where, WorkRank.OnScreen, () =>
                        SaveNewJpg(where, stem, part => File.Copy(full, part))).ConfigureAwait(false);
                    if (written != null && original != null && SameSource(Model, cover.ItemId, original))
                        _ = NoteMade(written, original, MadeHow.NewFile, cover.SceneMs);
                    if (written != null) return (written, !PathText.Same(where, wanted), null);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(problem); }
            }
            return (null, false, CoverTexts.FileNotSaved);
        }
        // (Without its original there is no place to put the new file beside, and nothing to tie it to.)
        if (original == null || !cover.IsOutside && !SameSource(Model, cover.ItemId, original))
            return (null, false, CoverTexts.SaveFileNoOriginal);
        if (!cover.Drawings.IsEmpty) return (null, false, CoverTexts.FileNotSaved);
        var draft = new CoverDraft {
            Path = original, CoverId = cover.Id, SceneMs = cover.SceneMs, Crop = cover.Crop, Rotation = cover.Rotation, Adjust = cover.Adjust, Spots = cover.Spots,
        };
        SKBitmap? scene = null;
        if (!cover.IsOutside) {
            // (A video's scene is read at its own size in the turn of its drive; a photo is read by WriteNewFile the same way.)
            bool video = cover.SceneMs != null;
            if (video && FfmpegPath == null) return (null, false, CoverTexts.FileNotSaved);
            var read = await Disk.Run(original, WorkRank.OnScreen, () => {
                if (!File.Exists(original)) return (false, (SKBitmap?)null);
                return (true, video ? AlbumPlayer.Media.Ffmpeg.SceneAt(FfmpegPath!, original, cover.SceneMs!.Value) : null);
            }).ConfigureAwait(false);
            if (!read.Item1) return (null, false, CoverTexts.SaveFileNoOriginal);
            if (video && read.Item2 == null) return (null, false, CoverTexts.FileNotSaved);
            scene = read.Item2;
        }
        var (file, elsewhere) = await WriteNewFile(draft, scene, cover).ConfigureAwait(false);
        return file != null ? (file, elsewhere, null) : (null, false, CoverTexts.FileNotSaved);
    }

    // A partly written file never takes the final name. A simultaneous save wins its own name.
    static string SaveNewJpg(string folder, string stem, Action<string> write) {
        Directory.CreateDirectory(folder);
        string part = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            write(part);
            for (int n = 1; ; n++) {
                string target = Path.Combine(folder, (n == 1 ? stem : $"{stem} ({n})") + ".jpg");
                try { File.Move(part, target); return target; }
                catch (IOException) when (File.Exists(target)) { }
            }
        } finally { DeleteQuietly(part); }
    }

    // The picture is the upright source when it is given (it is disposed here); else it is read as a cover is.
    Task<(string? File, bool Elsewhere)> WriteNewFile(CoverDraft draft, SKBitmap? source = null, CoverRecord? saved = null) => Task.Run(async () => {
        using var hold = Guard.Take(draft.Path, draft.CoverId, "new file");
        try {
            var existing = draft.CoverId != 0 ? model.Cover(draft.CoverId) : null;
            var (picture, sourceWidth, sourceHeight) = source != null ? (source, source.Width, source.Height) : await ReadSource(draft, existing, 16384).ConfigureAwait(false);
            if (picture == null) return ((string?)null, false);
            using (picture) {
                if (saved is { IsOutside: false } && !SameSource(Model, saved.ItemId, draft.Path)) return ((string?)null, false);
                var plan = CoverPlan.From(sourceWidth, sourceHeight, draft.Crop, draft.Rotation, 16384);
                using var still = CoverRender.Render(picture, plan.Inside(), draft.Adjust.Clamped(), draft.Spots);
                string together = ViewerSetup.NewFilesFolder();
                string wanted = NewFiles.FolderFor(draft.Path, AppState.Settings.Get(AppSettings.NewFilePlace), together);
                string stem = NewFiles.StemFor(PathText.NameOf(draft.Path), draft.SceneMs, CoverTexts.EditedSuffix.Now);
                foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
                    try {
                        string? written = await Disk.Run(where, WorkRank.OnScreen, () =>
                            SaveNewJpg(where, stem, part => Pictures.SaveJpeg(still, part, saved == null ? 95 : FullQuality))).ConfigureAwait(false);
                        // The new file stays tied to its original (behind; whoever asked does not wait for it).
                        if (written != null && (saved == null || SameSource(Model, saved.ItemId, draft.Path)))
                            _ = NoteMade(written, draft.Path, MadeHow.NewFile, draft.SceneMs);
                        return (written, !PathText.Same(where, wanted));
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(problem); }
                }
                return ((string?)null, false);
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TaskCanceledException) {
            ErrorLog.Quiet(problem);
            return ((string?)null, false);
        }
    });

    /// <summary>How the ; key makes a moving picture: what the settings say.</summary>
    public static MovingOptions MovingFromSettings() {
        var s = AppState.Settings;
        return new MovingOptions { Format = s.Get(AppSettings.MovingFormat), Side = s.Get(AppSettings.MovingSide), Rate = s.Get(AppSettings.MovingRate), Quality = s.Get(AppSettings.MovingQuality), LimitMb = s.Get(AppSettings.MovingLimit), Blend = MovingOptions.FirstBlend };
    }

    /// <summary>The matrix a video's colors are read with when its file doesn't say (null: it says).</summary>
    public string? Untagged(string path) { try { return clips?.Untagged(path, default); } catch (Exception quiet) { ErrorLog.Quiet(quiet); return null; } }

    Task moving = Task.CompletedTask;
    /// <summary>Moving pictures still being made (the program waits a little for them when it ends).</summary>
    public Task MovingWork => moving;

    MovingMaker? Moving => FfmpegPath == null || clips == null ? null : new MovingMaker(FfmpegPath, FfprobePath, paths.WorkDir, clips);

    /// <summary>Saves a part as a GIF, WebP or MP4 where new files go, as a job behind. File is null when it could not be made.
    /// Over: how big it is when it could not be made as small as asked (0 when it is).</summary>
    /// <param name="prepared">A file that was made already with exactly this request (it is moved into place; whoever made it
    /// does not delete it). Null: it is made now.</param>
    /// <param name="how">Where it was asked for: "Make a GIF", or the key of the large view.</param>
    /// <param name="why">Told why it waits, whenever that changes ("" while it is made), any thread.</param>
    public Task<(string? File, string Problem, long Over)> SaveMoving(MovingRequest request, MovingResult? prepared = null, Action<double>? told = null, MadeHow how = MadeHow.MovingWindow, Action<string>? why = null) =>
        SaveMoving(request, prepared, told, how, why, known: 0, kept: false);

    /// <param name="known">The record its original was followed by in the last run (0: none).</param>
    /// <param name="kept">It was kept from the last run (it keeps the line stopped when it was stopped then).</param>
    Task<(string? File, string Problem, long Over)> SaveMoving(MovingRequest request, MovingResult? prepared, Action<double>? told, MadeHow how, Action<string>? why, long known, bool kept) {
        request = WithWork(request);
        string title = ViewerTexts.GifJob.Format(PathText.NameOf(request.Source));
        var job = Jobs.Start(JobKind2.Make, title, doing: FolderTexts.DoingGif.Now);
        // In the line of makings (one at a time, resting while a video plays as the settings say), from the moment it is
        // asked for: in that order, and kept in the list of what waits on C: (made at the next start when the program is
        // closed or the computer goes off first). The original is followed while it waits, and held (not moved, renamed or
        // sent away) only while it is read.
        MakeEntry? entry = null;
        Func<string?> now = () => null;
        void ToLine() {
            var (where, ready, id) = Follow(request.Source, known);
            now = where;
            entry = Line.Add(job, asked: true, title, where, ready, GifLine(request, how, id), kept);
            entry.Told = why;
        }
        if (prepared is not { Made: true } && Moving != null) ToLine();
        var work = Task.Run(async () => {
            string made = "";
            long over = 0;
            try {
                if (Moving is not { } maker) { job.Failed(""); return ((string?)null, "no FFmpeg", 0L); }
                if (entry == null && prepared is { Made: true } && File.Exists(prepared.File)) { made = prepared.File; over = prepared.Over; }
                else {
                    if (entry == null) ToLine();
                    while (true) {
                        using var turn = await Line.Take(entry!, job.Stop).ConfigureAwait(false);
                        request = request with { Source = now() ?? request.Source };
                        MovingResult result;
                        using (Guard.Take(request.Source, 0, "new file")) {
                            using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                            try {
                                // (Steps down while a video goes first. No await inside: it ends on this thread.)
                                using (turn.Tools()) using (BehindThreads.Enter())
                                    result = maker.Make(request, ViewerSetup.FontsFolder(paths), share => { job.Report(share); told?.Invoke(share); }, either.Token);
                            } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { continue; }
                        }
                        if (!result.Made) { job.Failed(result.Problem); return (null, result.Problem, 0); }
                        made = result.File;
                        over = result.Over;
                        break;
                    }
                }
                string together = ViewerSetup.NewFilesFolder(), format = request.Options.Format;
                string wanted = NewFiles.FolderFor(request.Source, AppState.Settings.Get(AppSettings.NewFilePlace), together);
                string stem = NewFiles.StemFor(PathText.NameOf(request.Source), request.Part.StartMs, "");
                foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
                    try {
                        string file = await Disk.Run(where, WorkRank.OnScreen, () => {
                            Directory.CreateDirectory(where);
                            string target = Pictures.ReserveName(where, stem, "." + format);
                            try { File.Copy(made, target, true); } catch { DeleteQuietly(target); throw; }
                            return target;
                        }).ConfigureAwait(false);
                        job.Done();
                        Made(file);
                        _ = NoteMade(file, request.Source, how, request.Part.StartMs, request.Part.EndMs);
                        return (file, "", over);
                    } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(problem); }
                }
                job.Failed("");
                return (null, "", 0);
            } catch (OperationCanceledException) { job.Cancelled(); return (null, "stopped", 0); }
            catch (Exception problem) { ErrorLog.Quiet(problem); job.Failed(problem.Message); return (null, problem.Message, 0); }
            finally {
                if (made.Length > 0) DeleteQuietly(made);
                if (entry != null) Line.Leave(entry);
            }
        });
        moving = Task.WhenAll(moving, work);
        return work;
    }

    /// <summary>Makes the file only to look at it (the window's "see the result"); whoever asked deletes it.</summary>
    public Task<MovingResult> TryMoving(MovingRequest request, CancellationToken stop, Action<double>? progress = null) => Task.Run(() => {
        using var behind = BehindThreads.Enter();
        return Moving is { } maker ? maker.Make(WithWork(request), ViewerSetup.FontsFolder(paths), progress, stop) : new MovingResult(false, "", "no FFmpeg");
    }, stop);

    /// <summary>The request as it is made: how hard a webp is worked on is the options' to say.</summary>
    public static MovingRequest WithWork(MovingRequest request) => request with {
        WebpWork = AppState.Settings.Get(AppSettings.MovingWebpWork) switch { AppSettings.WebpQuick => 1, AppSettings.WebpQuickest => 2, _ => 0 },
        SoundChain = SoundRules.Chain(AppState.Settings),
    };

    /// <summary>Makes a GIF or WebP that is there already smaller: a copy beside it, never over anything. Null: it is not a moving picture.
    /// It stands in the line of makings as a job of its own (one at a time, resting while a video plays as the settings say).</summary>
    /// <param name="why">Told why it waits, whenever that changes ("" while it is made), any thread.</param>
    public Task<MovingShrink.Result?> ShrinkMoving(string path, double targetMb, int quality, Action<double> progress, CancellationToken stop, Action<string>? why = null) => Task.Run(async () => {
        if (FfmpegPath == null) throw new InvalidOperationException("no FFmpeg");
        string title = MakeTexts.ShrinkJob.Format(PathText.NameOf(path));
        var job = Jobs.Start(JobKind2.Make, title, doing: MakeTexts.ShrinkDoing.Now);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, job.Stop);
        var entry = Line.Add(job, asked: true, title, () => path);
        entry.Told = why;
        try {
            while (true) {
                using var turn = await Line.Take(entry, both.Token).ConfigureAwait(false);
                // Only the reading is in the drive's line. The making tries one size after another (it can take minutes) and asks
                // nothing of that drive: in the line, everything else the drive is asked for waited behind it.
                byte[] read = await Disk.Run(path, WorkRank.OnScreen, () => MovingShrink.Read(path), both.Token).ConfigureAwait(false);
                MovingShrink.Result? made;
                using (var either = CancellationTokenSource.CreateLinkedTokenSource(both.Token, turn.Again)) {
                    try {
                        using (turn.Tools()) using (BehindThreads.Enter())
                            made = MovingShrink.Make(FfmpegPath, read, path, paths.WorkDir, targetMb, quality, share => { job.Report(share); progress(share); }, either.Token);
                    } catch (OperationCanceledException) when (!both.IsCancellationRequested && turn.Again.IsCancellationRequested) { continue; }
                }
                if (made == null) { job.Failed(""); return null; }
                try {
                    string folder = PathText.Parent(path) ?? ViewerSetup.NewFilesFolder();
                    string file = await Disk.Run(folder, WorkRank.OnScreen, () => {
                        string target = Pictures.ReserveName(folder, MovingTexts.ShrinkName.Format(System.IO.Path.GetFileNameWithoutExtension(path)), System.IO.Path.GetExtension(made.File));
                        try { File.Copy(made.File, target, true); } catch { DeleteQuietly(target); throw; }
                        return target;
                    }).ConfigureAwait(false);
                    // (It goes with what the moving picture was made from, when that is known; else with the moving picture.)
                    _ = NoteMade(file, path, MadeHow.Shrunk, null);
                    job.Done();
                    return made with { File = file };
                } finally { DeleteQuietly(made.File); }
            }
        } catch (OperationCanceledException) { job.Cancelled(); throw; }
        catch (Exception problem) { job.Failed(problem.Message); throw; }
        finally { Line.Leave(entry); }
    });

    // ----- hiding, ordering, the cover bin -----

    void WriteBehind(Task write) => write.ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);

    // Changes to covers and tags asked for on the screen go through one line, one after another, on a worker. The
    // screen neither works the new records out (every record is gone through for that) nor waits for whoever holds
    // them, and two changes made one right after the other are written in the order they were made.
    readonly Lock lineGate = new();
    Task recordsLine = Task.CompletedTask;

    Task OnRecordsLine(Func<Task> work) {
        lock (lineGate) {
            return recordsLine = recordsLine.ContinueWith(async _ => {
                try { await work().ConfigureAwait(false); }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>For the checks: everything asked for so far has been done.</summary>
    internal Task RecordsLineForChecks { get { lock (lineGate) return recordsLine; } }

    /// <summary>Hides covers, or shows them again. Shown a moment later, written behind.</summary>
    public void HideCovers(IReadOnlyCollection<long> coverIds, bool hidden) {
        if (!canWrite || coverIds.Count == 0) return;
        var ids = coverIds.Distinct().ToList();
        OnRecordsLine(() => {
            Swap(m => m.WithCovers(ids.Select(m.Cover).Where(c => c != null).Select(c => c! with { Hidden = hidden })));
            return library.MarkCovers(ids, hidden: hidden);
        });
    }

    /// <summary>Puts covers into the cover bin (they leave the grid; nothing is deleted). A cover that is being
    /// changed right now is left alone. Returns the ones that go.</summary>
    public IReadOnlyList<long> TrashCovers(IReadOnlyCollection<long> coverIds) {
        var seen = model;
        var going = coverIds.Where(id => !Guard.BlocksCoverBin(id) && seen.Cover(id) is { TrashedUtc: 0 }).Distinct().ToList();
        if (!canWrite || going.Count == 0) return [];
        foreach (long id in going) CancelExport(id);
        long time = Clock.NowUtc();
        OnRecordsLine(() => {
            Swap(m => m.WithCovers(going.Select(m.Cover).Where(c => c is { TrashedUtc: 0 }).Select(c => c! with { TrashedUtc = time })));
            return library.MarkCovers(going, trashedUtc: time);
        });
        return going;
    }

    /// <summary>Takes covers out of the cover bin again.</summary>
    public void RestoreCovers(IReadOnlyCollection<long> coverIds) {
        if (!canWrite || coverIds.Count == 0) return;
        var ids = coverIds.Distinct().ToList();
        OnRecordsLine(() => {
            Swap(m => m.WithCovers(ids.Select(m.Cover).Where(c => c != null).Select(c => c! with { TrashedUtc = 0 })));
            return library.MarkCovers(ids, trashedUtc: 0);
        });
    }

    /// <summary>Deletes covers that are in the bin for good: their records and their files.</summary>
    public void PurgeCovers(IReadOnlyCollection<long> coverIds) {
        if (!canWrite || coverIds.Count == 0) return;
        var asked = coverIds.Distinct().ToList();
        OnRecordsLine(async () => {
            var seen = model;
            var going = asked.Where(id => seen.Cover(id) is { TrashedUtc: not 0 } && !Guard.HoldsCover(id)).ToHashSet();
            if (going.Count == 0) return;
            Swap(m => m.WithoutCovers(going));
            await library.DeleteCovers(going).ConfigureAwait(false);
            foreach (long id in going) DeleteFolderQuietly(paths.CoverFolder(id));
        });
    }

    // Covers that have been in the bin for a month go for good.
    void PurgeOldBin() {
        if (!canWrite) return;
        long limit = Clock.NowUtc() - BinDays * 24 * 3600 * 1000;
        var old = model.TrashedCovers().Where(c => c.TrashedUtc < limit).Select(c => c.Id).ToList();
        if (old.Count > 0) PurgeCovers(old);
    }

    /// <summary>Moves a cover among the covers of its original: -1 earlier, 1 later, int.MinValue to the front.</summary>
    public void MoveCover(long coverId, int by) {
        if (!canWrite) return;
        OnRecordsLine(() => {
            // (Worked out here, from the covers as they are when its turn comes: two moves asked for one right
            // after the other each start from what the one before left.)
            var seen = model;
            var cover = seen.Cover(coverId);
            var ranks = cover == null ? null : CoverOrder.Moved(seen.ShownCoversOf(cover.ItemId), coverId, by);
            if (ranks == null) return Task.CompletedTask;
            var places = ranks.ToDictionary(r => r.CoverId, r => r.Rank);
            Swap(m => m.WithCovers(places.Keys.Select(m.Cover).Where(c => c != null).Select(c => c! with { Rank = places[c!.Id] })));
            return library.SetCoverRanks(ranks.Select(r => (r.CoverId, (double?)r.Rank)).ToList());
        });
    }

    /// <summary>Gives the covers of an original back to the automatic order.</summary>
    public void AutoOrderCovers(long itemId) {
        if (!canWrite) return;
        OnRecordsLine(() => {
            var ids = model.AllCoversOf(itemId).Where(c => c.Rank != null).Select(c => c.Id).ToList();
            if (ids.Count == 0) return Task.CompletedTask;
            Swap(m => m.WithCovers(ids.Select(m.Cover).Where(c => c != null).Select(c => c! with { Rank = null })));
            return library.SetCoverRanks(ids.Select(id => (id, (double?)null)).ToList());
        });
    }

    static void DeleteFolderQuietly(string folder) {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ----- tags -----

    /// <summary>Puts a tag on the originals of these tiles, or takes it off. An original without a record gets one
    /// when a tag is put on it.</summary>
    public Task SetTag(IReadOnlyList<Tile> tiles, string tag, bool on) {
        string name = TagTable.Clean(tag);
        if (!canWrite || name.Length == 0 || tiles.Count == 0) return Task.CompletedTask;
        return OnRecordsLine(async () => {
            var ids = new HashSet<long>();
            // (In a folder where Windows tells names apart by case, "A.jpg" and "a.jpg" are two originals.)
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in tiles) {
                if (!seen.Add(tile.CaseExact ? tile.Path : tile.Path.ToUpperInvariant())) continue;
                long id = tile.ItemId;
                // (A tile made before its original had a record: the tags window keeps the tiles it was opened with.)
                if (id == 0 && model.Volumes.TryStore(tile.Path, out var place)) id = model.ItemAt(place, tile.CaseExact)?.Id ?? 0;
                // (Not what the record of its place is of, by what its folder's list says: that is looked at first.)
                if (id != 0 && on && model.Item(id) is { RecycledUtc: 0 } its && !LooksSame(its, tile.File) && PathText.Same(model.PathOf(its), Volumes.RealPath(tile.Path))) id = 0;
                if (id == 0 && on) id = (await EnsureItemFor(tile.Path, tile.File, tile.CaseExact).ConfigureAwait(false))?.Id ?? 0;
                if (id != 0) ids.Add(id);
            }
            if (ids.Count == 0) return;
            name = model.Tags.SpellingOf(name);
            if (on) await library.TagItems(ids, name).ConfigureAwait(false); else await library.UntagItems(ids, name).ConfigureAwait(false);
            Swap(m => m.WithTags(on ? m.Tags.With(ids, name) : m.Tags.Without(ids, name)));
        });
    }

    /// <summary>Gives a tag another name (two tags of one name become one).</summary>
    public void RenameTag(string from, string to) {
        string name = TagTable.Clean(to);
        if (!canWrite || name.Length == 0 || string.Equals(from, name, StringComparison.Ordinal)) return;
        OnRecordsLine(() => {
            if (!model.Tags.Has(from)) return Task.CompletedTask;
            Swap(m => m.WithTags(m.Tags.Renamed(from, name)));
            FacesRenamed(from, model.Tags.SpellingOf(name));
            return library.RenameTag(from, name);
        });
    }

    /// <summary>Takes a tag off everything and forgets it.</summary>
    public void DeleteTag(string tag) {
        if (!canWrite) return;
        OnRecordsLine(() => {
            if (!model.Tags.Has(tag)) return Task.CompletedTask;
            Swap(m => m.WithTags(m.Tags.Removed(tag)));
            FacesRenamed(tag, null);
            return library.DeleteTag(tag);
        });
    }

    // ----- pages made from the records alone -----

    /// <summary>The file entry of an original as the page shows it: the one the folder's list holds when that folder
    /// is in memory, else put together from the record.</summary>
    FileEntry EntryOf(ItemRecord item, string full) {
        string? folder = PathText.Parent(full);
        string name = PathText.NameOf(full);
        if (folder != null && Listings.Find(folder) is { } listing)
            foreach (var file in listing.Files) if (string.Equals(file.Name, name, listing.NameComparison) && MayBeSame(item, file)) return file;
        return new FileEntry {
            Name = name, Size = item.Size, ModifiedFt = item.ModifiedFt, CreatedFt = item.CreatedFt, FileId = item.FileId,
            Kind = (MediaKind)(int)item.Kind, Width = item.Width, Height = item.Height,
        };
    }

    static string PathShown(LibraryModel model, ItemRecord item) {
        // Its file is in the Recycle Bin: what is at its place now, if anything, is another file, and must not be opened
        // in its place either.
        if (item.RecycledUtc != 0) return "?:" + item.Place.Path;
        string? full = model.Volumes.FullPath(item.Place);
        if (full != null) return full;
        // A drive that is not plugged in: the path is shown under the letter it last had, unless another drive has
        // that letter now (the same path on that drive is another file, and must not be opened in its place).
        string letter = model.Volumes.Find(item.Place.VolumeId)?.LastLetter ?? "";
        if (letter.Length > 0 && model.Volumes.PluggedIn.Any(p => string.Equals(p.Drive.Letter, letter, StringComparison.OrdinalIgnoreCase))) letter = "";
        return (letter.Length > 0 ? letter : "?") + ":" + item.Place.Path;
    }

    /// <summary>The folder a tile's original is in (for one in the Recycle Bin: the one it went from).</summary>
    public string FolderOf(Tile tile) =>
        tile.ItemId != 0 && model.Item(tile.ItemId) is { RecycledUtc: not 0 } item && model.Volumes.FullPath(item.Place) is { } full ? PathText.Parent(full) ?? tile.Folder : tile.Folder;

    /// <summary>The tiles of the originals that carry any of these tags: their covers, or the original itself
    /// without one. From the records alone, whatever folder the files are in. One that is in the Recycle Bin is left
    /// out (the old app's GalleryStore.Tagged); its tags stay.</summary>
    public List<Tile> TaggedTiles(LibraryModel now, IReadOnlyList<string> tags) {
        var tiles = new List<Tile>();
        int family = 0;
        foreach (long id in now.Tags.ItemsWithAny(tags).Order()) {
            var item = now.Item(id);
            if (item == null || item.RecycledUtc != 0) continue;
            family++;
            string full = PathShown(now, item);
            string folder = PathText.Parent(full) ?? full;
            var file = EntryOf(item, full);
            var covers = now.ShownCoversOf(id);
            var own = now.Tags.Of(id);
            if (covers.Count == 0) { tiles.Add(new Tile { Folder = folder, File = file, ItemId = id, Family = family, CaseExact = item.CaseExact, Tags = own }); continue; }
            for (int i = 0; i < covers.Count; i++)
                tiles.Add(new Tile { Folder = folder, File = file, Cover = covers[i], CoverNumber = i + 1, CoverCount = covers.Count, ItemId = id, Family = family, CaseExact = item.CaseExact, Tags = own });
        }
        return tiles;
    }

    /// <summary>The files looked at in a large view as tiles, the newest first. An original the records know shows as it
    /// does in its folder: its covers, or itself. Another shows by its folder's list when that is in memory, else by what
    /// was known of it when it was looked at (no drive is asked anything). One its folder's list says is not there any
    /// more (moved, renamed, deleted) and one in the Recycle Bin are left out; one on a drive that is away
    /// stays.</summary>
    public List<Tile> RecentTiles(LibraryModel now, IReadOnlyList<ViewedRecord> viewed) {
        var tiles = new List<Tile>();
        int family = 0;
        foreach (var seen in viewed) {
            if (PathText.Parent(seen.Path) is not { } folder) continue;
            string name = PathText.NameOf(seen.Path);
            var listing = Listings.Find(folder);
            FileEntry? listed = null;
            if (listing != null) {
                foreach (var file in listing.Files) if (string.Equals(file.Name, name, listing.NameComparison)) { listed = file; break; }
                if (listed == null) continue;
            }
            bool caseExact = listing?.CaseSensitive ?? false;
            var item = now.Volumes.TryStore(seen.Path, out var place) ? now.ItemAt(place, caseExact) : null;
            if (item is { RecycledUtc: not 0 }) continue;
            var entry = listed ?? (item != null ? EntryOf(item, seen.Path) : new FileEntry { Name = name, Size = seen.Size, ModifiedFt = seen.ModifiedFt, Kind = seen.Kind });
            if (!FileKinds.IsMedia(entry.Kind)) continue;
            family++;
            if (item == null) { tiles.Add(new Tile { Folder = folder, File = entry, Family = family, CaseExact = caseExact }); continue; }
            caseExact |= item.CaseExact;
            var covers = now.ShownCoversOf(item.Id);
            var own = now.Tags.Of(item.Id);
            if (covers.Count == 0) { tiles.Add(new Tile { Folder = folder, File = entry, ItemId = item.Id, Family = family, CaseExact = caseExact, Tags = own }); continue; }
            for (int i = 0; i < covers.Count; i++)
                tiles.Add(new Tile { Folder = folder, File = entry, Cover = covers[i], CoverNumber = i + 1, CoverCount = covers.Count, ItemId = item.Id, Family = family, CaseExact = caseExact, Tags = own });
        }
        return tiles;
    }

    /// <summary>The covers in the cover bin as tiles, the one put there last first.</summary>
    public List<Tile> BinTiles(LibraryModel now) {
        var tiles = new List<Tile>();
        int family = 0;
        foreach (var cover in now.TrashedCovers()) {
            var item = now.Item(cover.ItemId);
            if (item == null) continue;
            string full = PathShown(now, item);
            tiles.Add(new Tile { Folder = PathText.Parent(full) ?? full, File = EntryOf(item, full), Cover = cover, CoverNumber = 0, CoverCount = 0, ItemId = item.Id, Family = ++family, CaseExact = item.CaseExact });
        }
        return tiles;
    }
}
