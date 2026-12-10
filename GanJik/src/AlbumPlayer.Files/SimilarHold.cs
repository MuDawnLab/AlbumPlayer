using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

/// <summary>
/// Right before a file of the similar-photo collection goes to the Recycle Bin. It must still be exactly what was
/// looked at, and another file of its group must stay. Until the file is in the Recycle Bin it is held so nothing
/// can write to it (opened with "delete allowed", so the Recycle Bin can still take it), and the one that stays is
/// held so nothing can delete, move or change it. For exact copies the one that stays is compared byte for byte
/// once more; the same file reached by two names (a link) is not a second copy.
/// </summary>
public sealed class SimilarHold : IDisposable {
    FileStream? going, staying;
    /// <summary>The file that stays while this one goes.</summary>
    public SimilarFile? Stays { get; private set; }

    SimilarHold() { }

    /// <summary>
    /// Holds <paramref name="file"/> and the first file of its groups that stays (one not in <paramref name="leaving"/>).
    /// Null when the file changed or is gone, or no file of a group can be held as the one that stays.
    /// </summary>
    public static SimilarHold? Lock(SimilarFile file, IReadOnlyList<SimilarGroup> groups, IReadOnlyCollection<SimilarFile> leaving, CancellationToken stop = default) {
        IoGuard.AssertOffUi();
        if (groups.Count == 0) return null;
        var hold = new SimilarHold();
        try {
            hold.going = Open(file, FileShare.Read | FileShare.Delete);
            if (hold.going == null) { hold.Dispose(); return null; }
            var self = FileIdentity.Read(hold.going.SafeFileHandle);
            foreach (var group in groups)
                foreach (var other in group.Files) {
                    if (ReferenceEquals(other, file) || leaving.Contains(other)) continue;
                    var stays = Open(other, FileShare.Read);
                    if (stays == null) continue;
                    try {
                        var id = FileIdentity.Read(stays.SafeFileHandle);
                        bool same = self is { FileId: not 0 } a && id is { FileId: not 0 } b ? a.FileId == b.FileId && a.VolumeSerial == b.VolumeSerial
                            // (No file number, as on a network drive: the same real path is the same file.)
                            : string.Equals(Volumes.RealPath(file.Path), Volumes.RealPath(other.Path), StringComparison.OrdinalIgnoreCase);
                        if (same || (group.Exact && !SameBytes(hold.going, stays, stop))) { stays.Dispose(); continue; }
                    } catch { stays.Dispose(); throw; }
                    hold.staying = stays;
                    hold.Stays = other;
                    return hold;
                }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        hold.Dispose();
        return null;
    }

    /// <summary>Right before the Recycle Bin: the path still leads to the very file that was checked (not one put there meanwhile).</summary>
    public bool StillAt(string path) {
        IoGuard.AssertOffUi();
        if (going == null) return false;
        try {
            var held = FileIdentity.Read(going.SafeFileHandle);
            if (held is not { FileId: not 0 }) return true;
            using var now = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var there = FileIdentity.Read(now.SafeFileHandle);
            return there is { } t && t.FileId == held.Value.FileId && t.VolumeSerial == held.Value.VolumeSerial;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose() {
        going?.Dispose();
        staying?.Dispose();
        going = staying = null;
    }

    // Opened only when it is still the same size and has the same time as when it was looked at.
    static FileStream? Open(SimilarFile file, FileShare share) {
        FileStream? stream = null;
        try {
            stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, share);
            // (When the listing knew the file's number, it must be the same file too, not another of the same size and time.)
            if (FileIdentity.Read(stream.SafeFileHandle) is { } stamp && stamp.Size == file.Size && stamp.ModifiedFt == file.ModifiedFt &&
                (file.FileId == 0 || stamp.FileId == 0 || stamp.FileId == file.FileId)) return stream;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        stream?.Dispose();
        return null;
    }

    /// <summary>Byte for byte the same.</summary>
    public static bool SameBytes(Stream x, Stream y, CancellationToken stop) {
        const int Chunk = 1 << 20;
        if (x.Length != y.Length) return false;
        x.Position = 0; y.Position = 0;
        var p = new byte[Chunk];
        var q = new byte[Chunk];
        for (;;) {
            stop.ThrowIfCancellationRequested();
            int n = x.ReadAtLeast(p, Chunk, throwOnEndOfStream: false), m = y.ReadAtLeast(q, Chunk, throwOnEndOfStream: false);
            if (n != m) return false;
            if (n == 0) return true;
            if (!p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, m))) return false;
        }
    }
}
