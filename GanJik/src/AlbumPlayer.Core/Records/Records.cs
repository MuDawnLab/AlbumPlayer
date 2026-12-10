namespace AlbumPlayer.Core;

// The rows of library.sqlite and cache.sqlite, as they travel through the program. Times we write ourselves are
// milliseconds since 1970 (UTC); times and numbers read from a file are kept exactly as Windows gives them
// (FILETIME, file index), because "the same file" is decided by comparing them.

public enum DriveKind { Unknown = 0, Fixed = 1, Removable = 2 }

/// <summary>A disk volume the app has seen. Covers and tags point at files through this, not through a drive letter.</summary>
public sealed record VolumeRecord {
    public long Id { get; init; }
    public required uint Serial { get; init; }
    public required long TotalBytes { get; init; }
    public required string FileSystem { get; init; }
    public string Label { get; init; } = "";
    public DriveKind Kind { get; init; }
    /// <summary>"E" when it was last seen; "" if never.</summary>
    public string LastLetter { get; init; } = "";
    public long LastSeenUtc { get; init; }
}

/// <summary>A folder added to GanJik. Inside it (and its subfolders) nothing may lag.</summary>
public sealed record ShelfFolderRecord {
    public long Id { get; init; }
    public required StoredPath Place { get; init; }
    public double Rank { get; init; }
    public bool Hidden { get; init; }
    /// <summary>Left out of the "no cover yet" collection.</summary>
    public bool OffUncovered { get; init; }
    /// <summary>Goes up when the folder is read again from scratch; late results of an older read are dropped.</summary>
    public long Generation { get; init; } = 1;
    public long AddedUtc { get; init; }
}

public enum ItemKind { Unknown = 0, Photo = 1, Video = 2, Animation = 3 }

/// <summary>An original that has a record: a cover, a tag, a face or a judgement. Files with none of these are
/// only in the cache's listing.</summary>
public sealed record ItemRecord {
    public long Id { get; init; }
    public required StoredPath Place { get; init; }
    public long Size { get; init; }
    public long ModifiedFt { get; init; }
    public long CreatedFt { get; init; }
    /// <summary>The NTFS file index; 0 when the drive's numbers can't be trusted.</summary>
    public ulong FileId { get; init; }
    public byte[]? Signature { get; init; }
    public ItemKind Kind { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public long DurationMs { get; init; }
    /// <summary>When the original was first not found; 0 while it is there.</summary>
    public long MissingSinceUtc { get; init; }
    /// <summary>When the original was sent to the Recycle Bin; 0 otherwise. The record is kept, with its covers and
    /// tags, and waits for that very file: a file that is at <see cref="Place"/> now is another one until it has been
    /// recognized, and has nothing to do with this record.</summary>
    /// <remarks>Below 0: nobody sent it to the Recycle Bin. The program made a new file under the name it had (by then it was
    /// not there any more), and the record gave way to it, then. It waits for its own file in the same way, and is also looked
    /// for by what is in it, where numbers don't last.</remarks>
    public long RecycledUtc { get; init; }
    public bool GaveWay => RecycledUtc < 0;
    public long AddedUtc { get; init; }
    /// <summary>The original is in a folder Windows was told to treat as case sensitive: this record belongs to the
    /// file named exactly like <see cref="Place"/>, and "A.jpg" and "a.jpg" there each have their own.</summary>
    public bool CaseExact { get; init; }
}

public enum UpscaleChoice { None = 0, Pending = 1, Upscaled = 2, Original = 3 }

/// <summary>
/// A cover. One original may have several (the heart of the app, above all for long videos). There is one kind:
/// a still picture kept inside the app, long side at most 2400, and for videos a few seconds starting at the
/// same scene that play when the mouse is on the tile.
/// </summary>
public sealed record CoverRecord {
    public const int LongestSide = 2400;

    public long Id { get; init; }
    public required long ItemId { get; init; }
    /// <summary>The place the person gave it among its original's covers; null for the automatic order.</summary>
    public double? Rank { get; init; }
    /// <summary>Where the scene is in the video; null for a photo or a picture made outside.</summary>
    public double? SceneMs { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>The cover's own shape, width over height: the frame's. It says how many cells the cover takes. Where
    /// the frame reaches past the picture, the picture in it has a shape of its own (<see cref="PictureAspect"/>).</summary>
    public double Aspect => Height > 0 ? (double)Width / Height : 0;
    /// <summary>The shape of what is shown in those cells.</summary>
    public double PictureAspect => CoverTrim.Of(this)?.Aspect ?? Aspect;
    public CropFraction Crop { get; init; } = CropFraction.Whole;
    public double Rotation { get; init; }
    /// <summary>Its adjustments, with the numbers of the brightness rule it was made with (kept apart, in one text).</summary>
    public AdjustValues Adjust { get; init; }
    /// <summary>The spots adjusted on their own, as parts of the original's upright picture (as <see cref="Crop"/> is).</summary>
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public Drawings Drawings { get; init; }
    public bool Hidden { get; init; }
    /// <summary>In the cover recycle bin since; 0 when it is not.</summary>
    public long TrashedUtc { get; init; }
    /// <summary>The name of the copy of a picture made outside that this cover was cut from; "" otherwise.</summary>
    public string OutsidePicture { get; init; } = "";
    public bool IsOutside => OutsidePicture.Length > 0;
    public bool HasClip { get; init; }
    /// <summary>How long its few seconds are. Before they are made, for a thumbnail from the old app that moves in the
    /// part its GIF did there, how long they are to be.</summary>
    public int ClipMs { get; init; }
    /// <summary>Where its few seconds start in the video, when the person chose the part they move in; null: at <see
    /// cref="SceneMs"/>, as every thumbnail made before that does. It may be before the scene.</summary>
    public double? ClipFromMs { get; init; }
    /// <summary>A changed cover is written as a new file beside the old one; this says which is the current one.</summary>
    public int Revision { get; init; } = 1;
    public UpscaleChoice Upscale { get; init; }
    public long CreatedUtc { get; init; }
    public long UpdatedUtc { get; init; }
}

/// <summary>What kind of thing was made from an original.</summary>
public enum MadeKind { Unknown = 0, Picture = 1, Moving = 2, Video = 3 }

/// <summary>Where it was made.</summary>
public enum MadeHow {
    Unknown = 0,
    /// <summary>The scene on screen saved as a JPG with its key in the large view.</summary>
    SceneKey = 1,
    /// <summary>[Save as new file] of the thumbnail column.</summary>
    NewFile = 2,
    /// <summary>"Make a GIF" (it was a window of its own).</summary>
    MovingWindow = 3,
    /// <summary>The part saved as a moving picture with its key in the large view.</summary>
    MovingKey = 4,
    /// <summary>A moving picture made smaller.</summary>
    Shrunk = 5,
    /// <summary>Made before the records knew of such files, and tied by its name and place.</summary>
    FoundByName = 6,
    /// <summary>A cover file of the old app (LoveMyShelf), brought over.</summary>
    OldApp = 7,
    /// <summary>The part of a video cut out into a new video file in the large view.</summary>
    PartCut = 8,
    /// <summary>A new video file saved with lossless audio sync offset.</summary>
    AudioSync = 9,
}

/// <summary>
/// Something made from an original that stays tied to it: a scene saved as a JPG, [Save as new file], a moving picture.
/// The made file is a file of its own, wherever the person keeps it; it has a record of its own (<see cref="ItemId"/>),
/// so it is followed like any original when it is renamed, moved or sent to the Recycle Bin. The tie is between the two
/// records. Nothing here ever deletes a file.
/// </summary>
public sealed record MadeRecord {
    public long Id { get; init; }
    /// <summary>The made file's own record; 0 for something that is not a file (only how to make it is kept, in <see cref="Recipe"/>).</summary>
    public long ItemId { get; init; }
    /// <summary>The record of the original it was made from; 0 when that is not known any more.</summary>
    public long SourceItemId { get; init; }
    public MadeKind Kind { get; init; }
    public MadeHow How { get; init; }
    /// <summary>Where in the original it was made (the start of a part); null for a photo.</summary>
    public double? SceneMs { get; init; }
    /// <summary>The end of the part, for a moving picture.</summary>
    public double? EndMs { get; init; }
    public string Recipe { get; init; } = "";
    /// <summary>When the person took it off its original; 0 while it is tied. (The row stays: a file taken off is not
    /// tied again by its name.)</summary>
    public long DetachedUtc { get; init; }
    public long CreatedUtc { get; init; }
    public bool Tied => DetachedUtc == 0 && SourceItemId != 0;
}

public sealed record TagRecord {
    public long Id { get; init; }
    public required string Name { get; init; }
    public double Rank { get; init; }
    public long CreatedUtc { get; init; }
}

public enum JobKind { Move = 1, Copy = 2, Rename = 3, Recycle = 4, Restore = 5 }
public enum JobState { Waiting = 0, Running = 1, Paused = 2, Done = 3, Failed = 4, NeedsPerson = 5 }

/// <summary>
/// The steps of moving a file to another drive, written down one by one so that wherever the program stops it
/// can carry on next time: copy → flushed to disk → put in place → records fixed → original removed.
/// </summary>
public enum JobStep { Queued = 1, Copying = 2, CopyFlushed = 3, Placing = 4, RecordsFixed = 5, SourceRemoved = 6, Done = 7, Failed = 8 }

public sealed record JobRecord {
    public long Id { get; init; }
    public required JobKind Kind { get; init; }
    public JobState State { get; init; }
    public required StoredPath Source { get; init; }
    public StoredPath Target { get; init; }
    public long ItemId { get; init; }
    public long TotalBytes { get; init; }
    public long SourceSize { get; init; }
    public long SourceModifiedFt { get; init; }
    public ulong SourceFileId { get; init; }
    public uint SourceSerial { get; init; }
    public double QueueRank { get; init; }
    public long BatchId { get; init; }
    public string Options { get; init; } = "";
    public string Error { get; init; } = "";
    public long CreatedUtc { get; init; }
    public long UpdatedUtc { get; init; }
}

public sealed record JobStepRecord {
    public required long JobId { get; init; }
    public int Seq { get; init; }
    public required JobStep Step { get; init; }
    public long BytesDone { get; init; }
    public string TempName { get; init; } = "";
    public string PlacedName { get; init; } = "";
    // Who our copy is, so that after a restart a file of the same size in its place is not taken for it.
    public uint CopyVolumeSerial { get; init; }
    public ulong CopyFileId { get; init; }
    public long CopySize { get; init; }
    public long CopyModifiedFt { get; init; }
    public string Note { get; init; } = "";
    public long AtUtc { get; init; }
}

public static class Clock {
    /// <summary>Now, as milliseconds since 1970 (UTC).</summary>
    public static long NowUtc() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
