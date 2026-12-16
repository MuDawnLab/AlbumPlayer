using System.Globalization;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

public enum BatchState { Waiting, Running, Paused, Done, Cancelled }

/// <summary>What became of one file of a batch, for the queue window's file list.</summary>
public enum FileOutcome {
    Pending = 0, Moved = 1, Copied = 2, Skipped = 3, AlreadyThere = 4, Failed = 5,
    /// <summary>Copied whole, but the original is still in its old place (it couldn't be deleted, or it changed).</summary>
    CopiedOriginalKept = 6,
    /// <summary>The program could not make sure what happened to it; the person is asked to look.</summary>
    NeedsPerson = 7,
}

/// <summary>One file to send: where it is, which folder it goes to, and what was answered if a file with the
/// same name was there when the person was asked.</summary>
public sealed record TransferItem {
    public required string From { get; init; }
    public required string TargetFolder { get; init; }
    public ConflictChoice? Decided { get; init; }
    /// <summary>The same-name file the answer was about; -1 when nothing was looked at.</summary>
    public long SeenSize { get; init; } = -1;
    public long SeenModifiedFt { get; init; }
    public ulong SeenFileId { get; init; }
    /// <summary>Undo only: the name to give the file back.</summary>
    public string RestoreName { get; init; } = "";
    /// <summary>The target folder is made first if it is not there yet.</summary>
    public bool MakeFolder { get; init; }
    /// <summary>Not needed when queueing: a folder is told from a file by looking, and whether it can move in one
    /// step inside its drive is found out then. (Set on what an undo puts back, for reading.)</summary>
    public bool WholeFolder { get; init; }
    /// <summary>Undo only: what is put back by it (the old path, and the one it has now).</summary>
    internal (string From, string To)? Back { get; init; }
}

/// <summary>A file that would meet a file of the same name at the place it goes to: what the person is asked about
/// before the batch is queued. <see cref="SeenSize"/> and <see cref="SeenModifiedFt"/> are the file that is there.</summary>
public sealed record SameName(string From, string To, long SeenSize, long SeenModifiedFt) {
    public ulong SeenFileId { get; init; }
}

/// <summary>The answer for one such file. It holds for the file that was there when the person was asked: another
/// file that turns up under that name later is not replaced on its strength.</summary>
public sealed record SameNameAnswer(ConflictChoice Choice, long SeenSize = -1, long SeenModifiedFt = 0) {
    public ulong SeenFileId { get; init; }
}

public sealed record TransferRequest {
    public required IReadOnlyList<TransferItem> Items { get; init; }
    /// <summary>What was answered for files with a same-name file at the new place, by the file's full path
    /// (<see cref="SameName.From"/>): also for files inside folders that are sent.</summary>
    public IReadOnlyDictionary<string, SameNameAnswer>? Answers { get; init; }
    public bool Copy { get; init; }
    /// <summary>After each copy, read it back from the drive and compare it with the original.</summary>
    public bool Verify { get; init; }
    public bool Undo { get; init; }
    public string Title { get; init; } = "";
    /// <summary>The one file is the cut original of a photo, sent onto the original's place: see <see cref="JobOptions.Cropped"/>.</summary>
    public PhotoCrop? Cropped { get; init; }
    /// <summary>The one file is a video made from the original, sent onto the original's place: see <see
    /// cref="JobOptions.Trimmed"/>. A video's box kept may come with <see cref="Cropped"/> too.</summary>
    public VideoTrim? Trimmed { get; init; }
    // Undo only: the folders the move had sent file by file (where each is now, where it goes back to), the ones
    // that were empty, and the folders the move itself had made (only those go away again when they are emptied).
    internal IReadOnlyList<(string From, string To)> Roots { get; init; } = [];
    internal IReadOnlyList<(string From, string To)> EmptyDirs { get; init; } = [];
    internal IReadOnlySet<string>? OnlyThese { get; init; }
    internal TransferEngine.UndoEntry? UndoOf { get; init; }
}

/// <summary>What became of the part of an undo that was not put back.</summary>
public enum UndoRest {
    /// <summary>There is none.</summary>
    None,
    /// <summary>The next Ctrl+Z puts it back.</summary>
    Again,
    /// <summary>It was tried more than once and nothing of it could be put back: what was moved before it comes first.</summary>
    Later,
}

public sealed record EnqueueResult(Batch? Batch, IReadOnlyList<string> Rejected) {
    /// <summary>For an undo none of which could be queued.</summary>
    public UndoRest Rest { get; init; }
}

/// <summary>One file of a batch as the queue holds it: its journal row, its last step and what became of it.</summary>
public sealed class QueuedFile {
    volatile int outcome;
    volatile string? arrived, why;

    internal QueuedFile(JobRecord job, JobStepRecord last) { Job = job; Last = last; Options = JobOptions.Parse(job.Options); }

    internal JobRecord Job { get; set; }
    internal JobStepRecord Last { get; set; }
    internal JobOptions Options { get; set; }

    public long JobId => Job.Id;
    public JobKind Kind => Job.Kind;
    public StoredPath Source => Job.Source;
    public StoredPath TargetFolder => Job.Target;
    public string Name => Job.Source.Name;
    public long Size => Job.TotalBytes;
    public JobStep LastStep => Last.Step;
    public FileOutcome Outcome { get => (FileOutcome)outcome; internal set => outcome = (int)value; }
    /// <summary>Where it is now (moved, copied).</summary>
    public string? Arrived { get => arrived; internal set => arrived = value; }
    public FileStamp? ArrivalStamp { get; internal set; }
    /// <summary>Why it was not done, or what to look at.</summary>
    public string? Why { get => why; internal set => why = value; }
    public bool Ended => outcome != 0;
    /// <summary>A folder that moves in one step, with everything inside it.</summary>
    public bool IsWholeFolder => Options.WholeFolder;
    /// <summary>The cut original of a photo that takes the original's place.</summary>
    public PhotoCrop? PhotoCut => Options.Cropped;
    /// <summary>A new file that takes its original's place (a photo cut, or a video made from it): the queue's own Ctrl+Z leaves it alone,
    /// and it is gone on with at once after a restart.</summary>
    public bool CutsOriginal => Options.Cropped != null || Options.Trimmed != null;
}

/// <summary>"Move these files to that folder", waiting in the queue or being worked on.</summary>
public sealed class Batch {
    readonly Lock pairsGate = new();
    readonly List<(string From, string To)> moved = new();
    volatile BatchState state = BatchState.Waiting;
    volatile string? note, currentName;
    volatile bool copy;
    internal long DoneBase, FileDone, CompareDone;
    internal volatile bool PauseRequested, CancelRequested, Started;
    internal volatile bool cooling, skipCoolRequested, coolMeasured;
    internal long coolUntilTick;
    internal double coolTempC, coolTargetC;
    internal int Next;
    internal PartialCopy? Partial;
    internal JobRegistry.Handle? Handle;
    internal long LastReportTick;
    // Folders that are sent file by file: where each one is and where it goes; and folders with nothing in them,
    // made at the new place when the batch is done. Kept only while the program runs: a batch carried over a
    // restart sends its files and leaves the emptied folders where they are.
    internal readonly List<(string From, string To)> Roots = new();
    internal readonly List<(string From, string To)> EmptyDirs = new();
    // Folders this batch made at the new place (an undo takes away only these), and, for an undo, the folders the
    // move it puts back had made.
    internal readonly HashSet<string> Created = new(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlySet<string>? OnlyThese;
    // For an undo: what it undoes, what of it could not even be queued, and (by job) what each of its files puts back.
    internal TransferEngine.UndoEntry? UndoOf;
    internal IReadOnlyList<(string From, string To)> LeftBehind = [];
    internal IReadOnlyDictionary<long, (string From, string To)>? Backs;
    volatile int rest;

    /// <summary>For an undo that has ended: what became of the part of it that was not put back.</summary>
    public UndoRest Rest { get => (UndoRest)rest; internal set => rest = (int)value; }

    internal Batch(long id, IReadOnlyList<QueuedFile> files, bool copy, JobOptions shared, double rank, bool loaded) {
        Id = id; Files = files; this.copy = copy; Undo = shared.Undo; Verify = shared.Verify; Title = shared.Title; Rank = rank; Loaded = loaded;
        TotalBytes = files.Sum(f => f.Size);
    }

    public long Id { get; }
    public IReadOnlyList<QueuedFile> Files { get; }
    public bool Copy { get => copy; internal set => copy = value; }
    public bool Undo { get; }
    public bool Verify { get; }
    public string Title { get; }
    /// <summary>Read back from the journal at this start of the program.</summary>
    public bool Loaded { get; }
    public double Rank { get; internal set; }
    public long TotalBytes { get; }
    public BatchState State { get => state; internal set => state = value; }
    /// <summary>What the queue window says under a paused batch (why it waits).</summary>
    public string? Note { get => note; internal set => note = value; }
    public string? CurrentName { get => currentName; internal set => currentName = value; }
    public long DoneBytes => Math.Min(TotalBytes, Interlocked.Read(ref DoneBase) + Interlocked.Read(ref FileDone));
    /// <summary>How far the comparing of the copy with its original is, while that runs; -1 otherwise.</summary>
    public long ComparedBytes => Interlocked.Read(ref CompareDone);
    public bool Active => state is BatchState.Waiting or BatchState.Running or BatchState.Paused;
    /// <summary>How many of its files have had their turn (the one at this place is being sent, or is next).</summary>
    public int Position => Math.Min(Volatile.Read(ref Next), Files.Count);
    /// <summary>It has begun (some file was sent, or is half sent).</summary>
    public bool WasStarted => Started;
    public bool Pausing => PauseRequested && state == BatchState.Running;
    public bool Cancelling => CancelRequested && state == BatchState.Running;
    /// <summary>Resting between files to let a drive cool down.</summary>
    public bool Cooling => cooling && state == BatchState.Running;
    public long CoolUntilTick => Interlocked.Read(ref coolUntilTick);
    public double CoolTempC => Volatile.Read(ref coolTempC);
    public double CoolTargetC => Volatile.Read(ref coolTargetC);
    public bool CoolMeasured => coolMeasured;
    /// <summary>How much of the file being sent has been written.</summary>
    public long CurrentFileBytes => Interlocked.Read(ref FileDone);
    /// <summary>The folders that are sent along (file by file, or in one step).</summary>
    public int FolderCount { get { lock (Roots) return Roots.Count + Files.Count(f => f.Options.WholeFolder); } }
    public int Count(FileOutcome outcome) => Files.Count(f => f.Outcome == outcome);
    public IReadOnlyList<string> Failures() => Files.Where(f => f.Outcome is FileOutcome.Failed or FileOutcome.NeedsPerson or FileOutcome.CopiedOriginalKept)
        .Select(f => f.Name + " — " + f.Why).ToList();

    /// <summary>The files this batch moved (old path, new path), for an undo.</summary>
    public IReadOnlyList<(string From, string To)> MovedPairs { get { lock (pairsGate) return moved.ToList(); } }
    internal Dictionary<string, FileStamp> MovedStamps { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    internal void NoteMoved(string from, string to, FileStamp? stamp = null) {
        stamp ??= FileIdentity.Of(to);
        lock (pairsGate) {
            moved.Add((from, to));
            if (stamp is { } expected) MovedStamps[from] = expected;
        }
    }
    internal void RebaseMoved(Func<string, string> now) {
        lock (pairsGate) {
            for (int i = 0; i < moved.Count; i++) moved[i] = (now(moved[i].From), now(moved[i].To));
            MovedStamps = MovedStamps.ToDictionary(p => now(p.Key), p => p.Value, StringComparer.OrdinalIgnoreCase);
        }
    }
}

/// <summary>What changed in the records, told to whoever keeps them in memory. File work never takes a record or a cover
/// away.</summary>
public sealed record RecordsChange {
    /// <summary>Records that are not as they were: at another place, with other facts, or their file went to the Recycle
    /// Bin or came back from it.</summary>
    public IReadOnlyList<ItemRecord> Moved { get; init; } = [];
    /// <summary>A whole folder went to another name or place; every record under it was changed.</summary>
    public (string From, string To)? Folder { get; init; }
    /// <summary>With <see cref="Folder"/>: only the added folder ([Keep]) is at the new place. Its files were sent one by one and
    /// their records came with them (in <see cref="Moved"/>, each in its turn); the records of files that were not there to be
    /// sent stay where they were, in memory as on the disk.</summary>
    public bool AddedFolderOnly { get; init; }
    public bool IsEmpty => Moved.Count == 0 && Folder == null;
}

/// <summary>What the file work needs from the rest of the program.</summary>
public interface IFileWorkHost {
    /// <summary>The drives as they are plugged in right now.</summary>
    VolumeTable Volumes { get; }
    /// <summary>The stored form of a path, making the record of its drive if this is the first time the drive is used.
    /// Null when the drive can't be told apart or is not there.</summary>
    Task<StoredPath?> StoreFor(string fullPath);
    /// <summary>A folder that was sent file by file is at another path now, whole (nothing of it is left where it was). The
    /// windows that show it or something in it follow it.</summary>
    void FolderWent(string from, string to) { }
    /// <summary>Sends a file to the Recycle Bin (never deletes for good); throws when that can't be done.</summary>
    void Recycle(string path);
    string RecycleWithPath(string path) { Recycle(path); return ""; }
    string RecycleChecked(string path, FileStamp expected) => RecycleWithPath(path);
    void RestoredFromBin(string path, string binned) { }
    void RecordsChanged(RecordsChange change);
    /// <summary>These files are at another place now, or have another name (files with a record and files without one).</summary>
    void FilesWent(IReadOnlyList<AlbumPlayer.Data.FileWent> files) { }
    void FilesRenamed(IReadOnlyList<(string From, string To)> pairs) { }
    /// <summary>Files came or went in these folders: windows showing them read them again.</summary>
    void FilesChanged(IReadOnlyCollection<string> folders);
    /// <summary>GanJik's own folder; nothing in it is ever moved or renamed as a folder of the person's.</summary>
    string? DataRoot { get; }
}

/// <summary>How the file work is set up. The switches are for the tests.</summary>
public sealed class FileWorkOptions {
    public Func<string, bool> TrustIds { get; init; } = FileIdentity.IdsTrusted;
    /// <summary>Every move goes the long way (copy, put in place, delete the original), as if to another drive.</summary>
    public bool AlwaysCopyAcross { get; init; }
    /// <summary>Called at named points of the work with the job's number (the tests stop the process there).</summary>
    public Action<string, long>? Checkpoint { get; init; }
    /// <summary>The serial number of the disk a folder is really on (asked of the folder itself, not worked out
    /// from its drive letter).</summary>
    public Func<string, uint> SerialOf { get; init; } = FileIdentity.VolumeSerialOf;
    /// <summary>How many plain moves inside one drive are written to the journal together.</summary>
    public int ChunkSize { get; init; } = 64;
    /// <summary>The path a path really is, when its drive letter only stands for a folder or a share
    /// (<see cref="Volumes.RealPath"/>).</summary>
    public Func<string, string> RealPath { get; init; } = Volumes.RealPath;
    /// <summary>Do two paths on different drive letters lead to the very same folder?</summary>
    public Func<string, string, bool> SamePlace { get; init; } = FileIdentity.SameFolder;
    /// <summary>Drive cooling settings for long cross-drive transfers; null disables cooling (used by unit tests).</summary>
    public Func<CoolSettings>? CoolSettings { get; init; }
    /// <summary>Reads a drive's temperature without admin rights, when supported.</summary>
    public Func<string, DriveTemp?> ReadTemperature { get; init; } = DriveDevices.ReadTemperature;
    /// <summary>Holds or releases background reads on the drives while resting to cool (true = hold, false = release).</summary>
    public Action<IReadOnlyList<string>, bool>? HoldDrives { get; init; }
}

/// <summary>What a journal step notes besides its numbers: how the file travels, whether it replaces another,
/// and what the original looked like when it was copied.</summary>
static class StepNote {
    public const string InPlace = "inplace", Copy = "copy", Replace = "replace", Partial = "partial";

    public static string Build(bool inPlace, bool replace, CopiedFile? copied = null) {
        string note = inPlace ? InPlace : Copy;
        if (replace) note += ";" + Replace;
        if (copied != null) {
            var c = CultureInfo.InvariantCulture;
            note += ";src=" + copied.SourceSize.ToString(c) + "," + copied.SourceModifiedFt.ToString(c) + "," +
                copied.SourceSerial.ToString(c) + "," + copied.SourceFileId.ToString(c);
        }
        return note;
    }

    public static bool Has(string note, string word) {
        foreach (string part in note.Split(';')) if (part == word) return true;
        return false;
    }

    public static bool TryGetSource(string note, out long size, out long modifiedFt, out uint serial, out ulong fileId) {
        size = 0; modifiedFt = 0; serial = 0; fileId = 0;
        var c = CultureInfo.InvariantCulture;
        foreach (string part in note.Split(';')) {
            if (!part.StartsWith("src=", StringComparison.Ordinal)) continue;
            string[] f = part[4..].Split(',');
            return f.Length == 4 && long.TryParse(f[0], NumberStyles.Integer, c, out size) && long.TryParse(f[1], NumberStyles.Integer, c, out modifiedFt)
                && uint.TryParse(f[2], NumberStyles.Integer, c, out serial) && ulong.TryParse(f[3], NumberStyles.Integer, c, out fileId);
        }
        return false;
    }
}
