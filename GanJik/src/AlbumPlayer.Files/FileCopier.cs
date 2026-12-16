using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

/// <summary>Thrown out of a copy when the job it belongs to was paused. The half-copied file stays for later.</summary>
public sealed class CopyPausedException : Exception;

/// <summary>A file that was being copied when its job was paused: enough to go on from the same byte, and to
/// know that it is still the same original.</summary>
public sealed record PartialCopy(string Landing, long Offset, long SourceSize, long SourceModifiedFt, uint SourceSerial, ulong SourceFileId) {
    public FileStamp? Written { get; init; }
}

/// <summary>A finished copy under its hidden temporary name, written through to the disk.</summary>
public sealed record CopiedFile {
    public FileStamp Written { get; init; }
    public required string Landing { get; init; }
    /// <summary>What the original looked like while it was open for copying; it is deleted later only if it still looks like this.</summary>
    public required long SourceSize { get; init; }
    public required long SourceModifiedFt { get; init; }
    public required long SourceCreatedFt { get; init; }
    /// <summary>Which file the original was (local NTFS only; 0 where that isn't known).</summary>
    public uint SourceSerial { get; init; }
    public ulong SourceFileId { get; init; }
    /// <summary>Who the copy is, so that after a restart a file of the same size in its place is not taken for it.</summary>
    public uint CopySerial { get; init; }
    public ulong CopyFileId { get; init; }
}

/// <summary>
/// Copies one file in pieces of 4 MB under a hidden temporary name, so the queue can show how far it is, pause it
/// and cancel it. A paused copy lets go of both files completely (the drive can be removed safely) and goes on
/// later from the same byte. The copy is flushed to the disk before anything is done with the original.
/// One copier belongs to one worker thread.
/// </summary>
public sealed class FileCopier {
    public const string TempPrefix = "~GanJik-";
    const int Block = 4 << 20;
    const long Spare = 16 << 20;
    readonly byte[] buffer = new byte[Block];
    byte[]? second;

    public Func<bool> PauseAsked { get; set; } = () => false;
    public Func<bool> CancelAsked { get; set; } = () => false;
    /// <summary>How many bytes of this file are copied so far.</summary>
    public Action<long>? Progress { get; set; }
    /// <summary>How many bytes of the finished copy have been compared with the original (the "check the copy" option).</summary>
    public Action<long>? Comparing { get; set; }
    public Func<string, bool> TrustIds { get; set; } = FileIdentity.IdsTrusted;
    /// <summary>The half-copied file of a paused job, set when a copy pauses.</summary>
    public PartialCopy? Paused { get; private set; }

    /// <summary>A hidden temporary name for a file that is on its way into a folder.</summary>
    public static string LandingName(string name) => TempPrefix + Guid.NewGuid().ToString("N")[..12] + Path.GetExtension(name);

    /// <summary>Removes a half-copied file. False when it is still there (its drive came loose): whoever keeps
    /// the journal tries again another time.</summary>
    public static bool DeleteTemp(string path) {
        try {
            if (!Path.GetFileName(path).StartsWith(TempPrefix, StringComparison.Ordinal)) return true;   // never anything but our own
            if (File.Exists(path)) {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            return !File.Exists(path);
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return false; }
    }

    // A paused copy goes on only if the last part already written is still what the original holds there (the
    // original may have been saved again with the same size and time while the job was paused).
    static bool SameTail(string source, string landing, long offset) {
        int count = (int)Math.Min(offset, 1 << 20);
        if (count == 0) return true;
        var a = new byte[count];
        var b = new byte[count];
        using var x = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var y = new FileStream(landing, FileMode.Open, FileAccess.Read, FileShare.Read);
        x.Position = offset - count;
        y.Position = offset - count;
        return ReadFully(x, a, count) == count && ReadFully(y, b, count) == count && a.AsSpan().SequenceEqual(b);
    }

    static int ReadFully(Stream stream, byte[] into, int want) {
        int total = 0;
        while (total < want) {
            int got = stream.Read(into, total, want - total);
            if (got == 0) break;
            total += got;
        }
        return total;
    }

    /// <summary>True when both files hold exactly the same bytes (read the ordinary way).</summary>
    public static bool SameBytes(string a, string b, Func<bool>? stop = null) {
        IoGuard.AssertOffUi();
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        var left = new byte[1 << 20];
        var right = new byte[1 << 20];
        while (true) {
            if (stop != null && stop()) throw new OperationCanceledException();
            int n = ReadFully(x, left, left.Length), m = ReadFully(y, right, right.Length);
            if (n != m) return false;
            if (n == 0) return true;
            if (!left.AsSpan(0, n).SequenceEqual(right.AsSpan(0, m))) return false;
        }
    }

    // Compares a finished copy with its original. The copy is read back past Windows' own memory of what was just
    // written, so what is compared is what the drive really holds; a drive that can't be read that way is read the
    // usual way, from the start.
    void Compare(string source, string landing, long length) {
        bool? same = CompareWith(source, landing, length, raw: true) ?? CompareWith(source, landing, length, raw: false);
        if (same != true) throw new IOException(FileTexts.CopyDiffers.Now);
    }

    // null: the copy couldn't be read without buffering on this drive (nothing is known yet).
    bool? CompareWith(string source, string landing, long length, bool raw) {
        second ??= new byte[Block];
        using var unbuffered = raw ? FileIdentity.RawReader.Open(landing, Block) : null;
        if (raw && unbuffered == null) return null;
        using var plain = raw ? null : new FileStream(landing, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        long done = 0;
        Comparing?.Invoke(0);
        while (done < length) {
            if (CancelAsked()) throw new OperationCanceledException();
            if (PauseAsked()) throw new CopyPausedException();
            int want = (int)Math.Min(Block, length - done);
            int n = ReadFully(input, buffer, want), m;
            if (unbuffered != null) {
                // A drive that refuses, or hands back less in the middle, is read the usual way instead.
                int read = unbuffered.Read(second);
                if (read < want) return null;
                m = want;
            } else m = ReadFully(plain!, second, want);
            if (n != want || m != want) return false;
            if (!buffer.AsSpan(0, want).SequenceEqual(second.AsSpan(0, want))) return false;
            done += want;
            Comparing?.Invoke(done);
        }
        return true;
    }

    /// <summary>
    /// Copies <paramref name="source"/> into <paramref name="targetFolder"/> under <paramref name="landingName"/>
    /// (or goes on with <paramref name="partial"/> when that is still the same copy of the same file).
    /// Throws <see cref="CopyPausedException"/> when paused (<see cref="Paused"/> then says where it stopped) and
    /// <see cref="OperationCanceledException"/> when cancelled; any failure leaves no temporary file behind.
    /// </summary>
    public CopiedFile Copy(string source, string targetFolder, string landingName, PartialCopy? partial = null, bool verify = false,
            FileStamp? expected = null, Action<FileStamp>? opened = null) {
        IoGuard.AssertOffUi();
        Paused = null;
        if (FileIdentity.Of(source) is not { } before || before.IsFolder) throw new FileNotFoundException(FileTexts.NotThere.Now, source);
        long length = before.Size, stamp = before.ModifiedFt;
        bool trusted = TrustIds(source);
        uint sourceSerial = trusted ? before.VolumeSerial : 0;
        ulong sourceId = trusted ? before.FileId : 0;
        long offset = 0;
        string? landing = null;
        bool reuse = false;
        if (partial != null) {
            var existing = FileIdentity.Of(partial.Landing);
            if (existing is { } current && (partial.Written is not { } previous || !current.Matches(previous)))
                throw new IOException(FileTexts.CantTellCopy.Now);
            bool usable = false;
            try {
                usable = partial.SourceSize == length && partial.SourceModifiedFt == stamp
                    // Another file put there meanwhile with the same size, time and ending would leave a copy that
                    // is half one file and half the other.
                    && (partial.SourceFileId == 0 || (partial.SourceSerial == sourceSerial && partial.SourceFileId == sourceId))
                    && PathText.Same(Path.GetDirectoryName(partial.Landing), targetFolder)
                    && File.Exists(partial.Landing) && new FileInfo(partial.Landing).Length == partial.Offset
                    && SameTail(source, partial.Landing, partial.Offset);
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            if (usable) { landing = partial.Landing; offset = partial.Offset; reuse = true; }
            else if (existing is { } remove && FileIdentity.DeleteIfSame(partial.Landing, remove.Size, remove.ModifiedFt, remove.VolumeSerial, remove.FileId) != Gone.Deleted)
                throw new IOException(FileTexts.CantTellCopy.Now);
        }
        landing ??= Path.Combine(targetFolder, landingName);
        Progress?.Invoke(offset);
        long free = FileIdentity.FreeBytes(targetFolder);
        if (free >= 0 && free < length - offset + Spare)
            throw new IOException(FileTexts.NoRoom.Format(FileTexts.Bytes(length - offset + Spare - free)));
        bool keep = false;
        FileStamp? landed = null;
        FileStamp? owner = null;
        try {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
            using (var output = new FileStream(landing, reuse ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan)) {
                if (FileIdentity.Read(output.SafeFileHandle) is not { } actual ||
                    reuse && (partial?.Written is not { } saved || !actual.Matches(saved))) throw new IOException(FileTexts.CantTellCopy.Now);
                owner = actual;
                if (!reuse) opened?.Invoke(actual);
                if (!reuse) { try { File.SetAttributes(landing, File.GetAttributes(landing) | FileAttributes.Hidden); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } }
                // Asked of the file as it is open for reading here: the very one whose bytes are copied.
                if (FileIdentity.Read(input.SafeFileHandle) is { } open) {
                    // Changed in the instant between the look and the opening: a half-copied file kept from before
                    // is not gone on with.
                    if (!open.Matches(expected ?? before)) throw new IOException(FileTexts.ChangedWhileCopying.Now);
                    length = open.Size;
                    stamp = open.ModifiedFt;
                    sourceSerial = trusted ? open.VolumeSerial : 0;
                    sourceId = trusted ? open.FileId : 0;
                    before = open;
                }
                input.Position = offset;
                output.Position = offset;
                long done = offset;
                while (true) {
                    if (CancelAsked()) throw new OperationCanceledException();
                    if (PauseAsked()) {
                        output.Flush(true);
                        Paused = new PartialCopy(landing, output.Position, length, stamp, sourceSerial, sourceId);
                        keep = true;
                        throw new CopyPausedException();
                    }
                    int n = input.Read(buffer, 0, buffer.Length);
                    if (n == 0) break;
                    output.Write(buffer, 0, n);
                    done += n;
                    Progress?.Invoke(done);
                }
                // Really on the disk, not only in Windows' memory, before anything is done with the original.
                output.Flush(true);
                // Which file the copy is, asked of the file while it is still open here.
                landed = FileIdentity.Read(output.SafeFileHandle);
            }
            // Writing through to a slow drive can take seconds; a cancel that came meanwhile still counts.
            if (CancelAsked()) throw new OperationCanceledException();
            var after = FileIdentity.Of(source);
            if (new FileInfo(landing).Length != length || after is not { } still || !still.Matches(before))
                throw new IOException(FileTexts.ChangedWhileCopying.Now);
            // A copy that was gone on with after a pause is always read back and compared with the original: what
            // was written before the pause was only checked at its end, and a file can be saved again with the
            // same size and time.
            if (verify || reuse) {
                try { Compare(source, landing, length); }
                catch (CopyPausedException) {
                    // The copy itself is whole; when the job goes on, only the comparing is done again.
                    Paused = new PartialCopy(landing, length, length, stamp, sourceSerial, sourceId);
                    keep = true;
                    throw;
                }
                // The comparing can take long; a cancel that came meanwhile still counts.
                if (CancelAsked()) throw new OperationCanceledException();
            }
            try {
                File.SetCreationTimeUtc(landing, DateTime.FromFileTimeUtc(before.CreatedFt));
                File.SetLastWriteTimeUtc(landing, DateTime.FromFileTimeUtc(stamp));
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            var copy = FileIdentity.Of(landing);
            bool copyTrusted = TrustIds(landing);
            // Still the very file that was written (nothing took its hidden name meanwhile).
            if (copy is not { } there || there.Size != length || (copyTrusted && landed is { } written && (there.FileId != written.FileId || there.VolumeSerial != written.VolumeSerial)))
                throw new IOException(FileTexts.CopyDiffers.Now);
            keep = true;
            return new CopiedFile {
                Landing = landing, Written = there, SourceSize = length, SourceModifiedFt = stamp, SourceCreatedFt = before.CreatedFt,
                SourceSerial = sourceSerial, SourceFileId = sourceId,
                CopySerial = copyTrusted ? copy?.VolumeSerial ?? 0 : 0, CopyFileId = copyTrusted ? copy?.FileId ?? 0 : 0,
            };
        } catch (CopyPausedException) {
            if (Paused is not { } pause || owner is not { } openedAt || FileIdentity.Of(landing) is not { } current ||
                openedAt.VolumeSerial != current.VolumeSerial || openedAt.FileId != current.FileId || current.Size != pause.Offset)
                throw new IOException(FileTexts.CantTellCopy.Now);
            Paused = pause with { Written = current };
            throw;
        } finally {
            // CreateNew can fail because another file already has this name. No handle means no ownership.
            if (!keep && owner is { FileId: not 0 } mine && FileIdentity.Of(landing) is { } file &&
                mine.VolumeSerial == file.VolumeSerial && mine.FileId == file.FileId)
                FileIdentity.DeleteIfSame(landing, file.Size, file.ModifiedFt, file.VolumeSerial, file.FileId);
        }
    }
}
