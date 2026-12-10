using System.IO;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Background;

// The photos on either side of the one in a large view, read before they are asked for (the old app's PrepareNeighbours), so
// that the next one does not wait for its drive. The bytes go to Windows' own file memory and no picture is kept here.
public sealed partial class Catalog {
    // As much as the old app prepared; a bigger file is left to the moment it is asked for.
    const long AheadLimit = 60L << 20;

    /// <summary>Reads these photos behind, one after the other. Only from the drive the photo on screen is on (it was read a
    /// moment ago, so no sleeping drive is woken), and given up the moment anything plays or that drive has other work.</summary>
    /// <param name="onScreen">The photo that is on screen.</param>
    /// <param name="wanted">Asked from the drive's worker: is it still the one that is on?</param>
    public void ReadAhead(IReadOnlyList<string> paths, string onScreen, Func<bool> wanted) {
        string line = VolumeQueues.LineOf(onScreen);
        var here = paths.Where(p => string.Equals(VolumeQueues.LineOf(p), line, StringComparison.OrdinalIgnoreCase)).ToList();
        if (here.Count > 0 && AtRest(onScreen)) _ = Disk.Run(onScreen, WorkRank.Behind, () => { foreach (string path in here) ReadIn(path, wanted); });
    }

    // Nothing plays, nothing is moved or made, and this drive has nothing else to do.
    bool AtRest(string path) => !closed && !quiet && !Playing.Busy && files?.Running != true && Jobs.RunningBesides(JobKind2.Faces) == 0 && !Tiles.Running(path) && !Disk.IsWanted(path);

    void ReadIn(string path, Func<bool> wanted) {
        if (!wanted() || !AtRest(path)) return;
        SlowDiskSim.Touch(path);
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (stream.Length > AheadLimit) return;
            byte[] part = System.Buffers.ArrayPool<byte>.Shared.Rent(256 << 10);
            try { while (wanted() && AtRest(path) && stream.Read(part, 0, part.Length) > 0) { } }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(part); }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }   // (it is read when it is asked for)
    }

    const long TailMetaBytes = 2L << 20;

    /// <summary>Preloads the first <paramref name="preloadMb"/> MB (plus the final 2 MB moov metadata for MP4/MOV/M4V)
    /// of the next video on the same HDD/external drive into the OS file cache, once per file, at <see cref="WorkRank.Behind"/>.</summary>
    public void PreloadVideoHead(string nextPath, string onScreen, int preloadMb) {
        if (preloadMb <= 0 || closed || quiet) return;
        string line = VolumeQueues.LineOf(onScreen);
        if (!string.Equals(VolumeQueues.LineOf(nextPath), line, StringComparison.OrdinalIgnoreCase)) return;
        if (Disk.IsWanted(onScreen)) return;
        _ = Disk.Run(onScreen, WorkRank.Behind, () => {
            if (closed || quiet || files?.Running == true || Disk.IsWanted(onScreen)) return;
            SlowDiskSim.Touch(nextPath);
            try {
                using var stream = new FileStream(nextPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                long headLimit = Math.Min(stream.Length, (long)preloadMb << 20);
                byte[] part = System.Buffers.ArrayPool<byte>.Shared.Rent(256 << 10);
                try {
                    long remaining = headLimit;
                    while (remaining > 0 && !closed && !quiet && !Disk.IsWanted(onScreen)) {
                        int want = (int)Math.Min(part.Length, remaining);
                        int got = stream.Read(part, 0, want);
                        if (got <= 0) break;
                        remaining -= got;
                    }
                    string ext = Path.GetExtension(nextPath);
                    bool hasTailMeta = ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".mov", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase);
                    if (hasTailMeta && stream.Length > headLimit + TailMetaBytes && !closed && !quiet && !Disk.IsWanted(onScreen)) {
                        stream.Seek(-TailMetaBytes, SeekOrigin.End);
                        long tailLeft = TailMetaBytes;
                        while (tailLeft > 0 && !closed && !quiet && !Disk.IsWanted(onScreen)) {
                            int want = (int)Math.Min(part.Length, tailLeft);
                            int got = stream.Read(part, 0, want);
                            if (got <= 0) break;
                            tailLeft -= got;
                        }
                    }
                } finally {
                    System.Buffers.ArrayPool<byte>.Shared.Return(part);
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        });
    }
}
