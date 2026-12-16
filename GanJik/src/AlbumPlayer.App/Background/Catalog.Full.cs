using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

/// <summary>What the thumbnails take on the drive they are kept on: the room left on it, the thumbnails themselves (their
/// pictures, the few seconds that move, pictures made elsewhere), and the pictures at the original's size apart.</summary>
public readonly record struct CoverUsage(string Drive, long FreeBytes, long CoverBytes, long FullBytes, int FullCount);

// A thumbnail's picture at the original's own size, kept beside it when the settings ask for it. The thumbnail itself
// is what it always was (long side 2,400 at most) and is all the grid ever reads. This is one more file in the
// thumbnail's folder, "full-N.jpg" (N: the thumbnail's revision), read only where a thumbnail is copied or looked at
// large. Whether a thumbnail has one is told by the file being there; the records say nothing of it.
public sealed partial class Catalog {
    /// <summary>The longest side such a picture is given (what [Save as new file] holds to as well).</summary>
    public const int FullLongest = 16384;
    public const int FullQuality = 100;

    // One is made at a time, on a thread of its own with the lowest priority: a video that plays is not held up by it.
    readonly Lock fullGate = new();
    readonly Lock fullWorkGate = new();
    Task fullWork = Task.CompletedTask;
    int fullWaiting;

    /// <summary>Such pictures still being made (the program waits a little for them when it ends).</summary>
    public Task FullWork { get { lock (fullWorkGate) return fullWork; } }
    /// <summary>For the checks: how many are waiting or being made, and why the last one was not made ("" when it was).</summary>
    internal int FullWaitingForChecks => Volatile.Read(ref fullWaiting);
    internal string LastFullForChecks { get; private set; } = "";

    /// <summary>The file of a thumbnail's picture at the original's size, when it has one. A file on the program's own drive
    /// is looked for: on a worker.</summary>
    public string? FullOf(CoverRecord cover) {
        string file = paths.FullFile(cover.Id, cover.Revision);
        try { return File.Exists(file) ? file : null; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Makes that picture behind, after the thumbnail itself is saved and shown. From the very picture the thumbnail was cut
    /// from when that is at the original's size (a video's scene always is: the same scene, dot for dot); else the file is
    /// read again, whole. Nothing of the thumbnail depends on it: when it can't be made, the thumbnail has none.
    /// </summary>
    /// <param name="native">The upright source at its own size, handed over (it is disposed here); null to read the file.</param>
    /// <param name="sourceFile">The picture file to read when there is no <paramref name="native"/>; "" when there is none to read (a video).</param>
    Task QueueFull(CoverRecord cover, CropFraction crop, double turn, AdjustValues adjust, AdjustSpots spots, SKBitmap? native, int sourceWidth, int sourceHeight, string sourceFile) {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (fullWorkGate) fullWork = Task.WhenAll(fullWork, done.Task);
        Interlocked.Increment(ref fullWaiting);
        var thread = new Thread(() => {
            try {
                lock (fullGate) LastFullForChecks = MakeFull(cover, crop, turn, adjust, spots, native, sourceWidth, sourceHeight, sourceFile);
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                LastFullForChecks = problem.Message;
            } finally {
                native?.Dispose();
                Interlocked.Decrement(ref fullWaiting);
                done.TrySetResult();
            }
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "GanJik full picture" };
        BehindThreads.Add(thread);
        thread.Start();
        return done.Task;
    }

    // "" when it was made; else why not.
    string MakeFull(CoverRecord cover, CropFraction crop, double turn, AdjustValues adjust, AdjustSpots spots, SKBitmap? native, int sourceWidth, int sourceHeight, string sourceFile) {
        bool Current() => !closed && model.Cover(cover.Id) is { } now && now.Revision == cover.Revision;
        if (!canWrite || !Current()) return "the thumbnail was changed meanwhile";
        SKBitmap? read = null;
        string temp = "";
        try {
            var picture = native;
            if (picture == null) {
                if (sourceFile.Length == 0) return "no picture at the original's size";
                // (In the drive's own line, behind everything the person is waiting for.)
                read = Disk.Run(sourceFile, WorkRank.Behind, () => CoverRender.ReadPicture(sourceFile, FfmpegPath, 0)).GetAwaiter().GetResult();
                picture = read;
            }
            if (picture == null) return "the source could not be read";
            // (Another size than the thumbnail was cut from: the file is another one now.)
            if (picture.Width != sourceWidth || picture.Height != sourceHeight) return "the source has another size now";
            if (!Current()) return "the thumbnail was changed meanwhile";
            // The same cut as the thumbnail's, the same turn, the same adjustments, without what lies outside the picture:
            // only not made smaller.
            var plan = CoverPlan.From(sourceWidth, sourceHeight, crop, turn, FullLongest).Inside();
            using var still = CoverRender.Render(picture, plan, adjust, spots);
            read?.Dispose();
            read = null;
            // Written under another name in the working folder, and put in place when it is whole.
            Directory.CreateDirectory(paths.WorkDir);
            temp = Path.Combine(paths.WorkDir, FullPart + Guid.NewGuid().ToString("N")[..10] + ".jpg");
            Pictures.SaveJpeg(still, temp, FullQuality);
            string target = paths.FullFile(cover.Id, cover.Revision);
            if (!Current() || !Directory.Exists(paths.CoverFolder(cover.Id))) return "the thumbnail was changed meanwhile";
            File.Move(temp, target, true);
            temp = "";
            // Changed in that very moment: its old files were taken away already, and this one would be left behind.
            if (!Current()) { DeleteFull(target); return "the thumbnail was changed meanwhile"; }
            return "";
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or TaskCanceledException or OperationCanceledException or ObjectDisposedException) {
            ErrorLog.Quiet(problem);
            return problem.Message;
        } finally {
            read?.Dispose();
            if (temp.Length > 0) DeleteQuietly(temp);
        }
    }

    const string FullPart = "full-part-";

    // A picture that was being written when the program was ended, in the working folder.
    void SweepFullParts() {
        _ = Task.Run(() => {
            try {
                if (!Directory.Exists(paths.WorkDir)) return;
                foreach (string file in Directory.EnumerateFiles(paths.WorkDir, FullPart + "*.jpg*")) DeleteQuietly(file);
                // (And a new still picture of a paste of adjustments that was not put in place: Catalog.LookPaste.)
                foreach (string file in Directory.EnumerateFiles(paths.WorkDir, PastePart + "*.jpg")) DeleteQuietly(file);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        });
    }

    // Deletes a picture at the original's size, and nothing else: its name and its place are looked at first.
    bool DeleteFull(string file) {
        if (!paths.IsFullFile(file)) return false;
        try { File.Delete(file); return true; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>How much room the thumbnails take, counted from the files (on a worker; a few thousand small folders on the
    /// program's own drive).</summary>
    public CoverUsage CoverUsage() {
        long covers = 0, full = 0, free = -1;
        int count = 0;
        string drive = Path.GetPathRoot(paths.Root) ?? "";
        try {
            if (Directory.Exists(paths.CoversDir))
                foreach (var file in new DirectoryInfo(paths.CoversDir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })) {
                    if (paths.IsFullFile(file.FullName)) { full += file.Length; count++; } else covers += file.Length;
                }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        try { if (drive.Length > 0) free = new DriveInfo(drive).AvailableFreeSpace; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new CoverUsage(drive.TrimEnd('\\'), free, covers, full, count);
    }

    /// <summary>[Delete all saved original-size pictures]: every "full-N.jpg" in a thumbnail's folder goes, and nothing else
    /// (the thumbnails' own pictures, the few seconds that move and the originals are not looked at). One that is being
    /// made right now is made to the end and stays. Answers how many went. On a worker.</summary>
    public int DeleteAllFull() {
        if (!canWrite) return 0;
        int gone = 0;
        try {
            if (!Directory.Exists(paths.CoversDir)) return 0;
            var files = Directory.EnumerateFiles(paths.CoversDir, AppPaths.FullStem + "*.jpg", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }).ToList();
            foreach (string file in files) if (DeleteFull(file)) gone++;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return gone;
    }

    /// <summary>
    /// A copy of the few seconds that move in a thumbnail's tile under its original's name ("강아지 산책.mp4" instead of
    /// "clip-3.mp4"), for the clipboard. Kept in the working folder with the copies of pictures; null when the thumbnail
    /// has none (it does not move, or they are still being made).
    /// </summary>
    public Task<string?> NamedClipCopy(CoverRecord cover, string originalName) =>
        Task.Run(() => CopyClipOnWorker(cover, originalName));

    internal string? CopyClipOnWorker(CoverRecord cover, string originalName) {
        IoGuard.AssertOffUi();
        try {
            if (!cover.HasClip) return null;
            string source = paths.ClipFile(cover.Id, cover.Revision);
            return File.Exists(source) ? ShareCopy(source, originalName, ".mp4") : null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return null; }
    }
}
