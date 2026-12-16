using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>Typed exception carrying a user-facing localized error message for backup/restore operations.</summary>
public sealed class BackupException : Exception {
    public BackupException(string userMessage, Exception? inner = null) : base(userMessage, inner) { }
}

/// <summary>A full restore failed and putting the previous records back could not be finished either. The program does not open
/// its records (that would start empty ones in their place); <see cref="SafetyDir"/> holds what is still set aside.</summary>
public sealed class RestoreUndoBlockedException(string safetyDir) : Exception("Putting the records back after a failed full restore did not finish: " + safetyDir) {
    public string SafetyDir { get; } = safetyDir;
}

/// <summary>User choices when creating a backup archive.</summary>
public sealed record BackupOptions(bool IncludeClips = true, bool IncludeFaces = true);

/// <summary>Live progress reported from background backup or restore work.</summary>
public sealed record BackupProgress(string Stage, int DoneFiles, int TotalFiles, long DoneBytes, long TotalBytes) {
    public double Fraction => TotalBytes > 0
        ? Math.Clamp(DoneBytes / (double)TotalBytes, 0, 1)
        : TotalFiles > 0 ? Math.Clamp(DoneFiles / (double)TotalFiles, 0, 1) : 0;
}

/// <summary>Current record counts and disk byte sizes on this PC, computed off the UI thread.</summary>
public sealed record BackupSummary(
    int FolderCount,
    int ItemCount,
    int CoverCount,
    int TagCount,
    long FacePictureCount,
    long FacePersonCount,
    long LibraryBytes,
    long CoverImageBytes,
    long ClipBytes,
    long FaceBytes,
    int CoverImageCount,
    int ClipCount,
    bool HasFacesFile) {
    public long CoreBytes => LibraryBytes + CoverImageBytes;
    public long TotalBytes(bool includeClips, bool includeFaces) =>
        CoreBytes + (includeClips ? ClipBytes : 0) + (includeFaces && HasFacesFile ? FaceBytes : 0);
}

/// <summary>Parsed metadata and validation result of a backup .zip file.</summary>
public sealed record BackupInspection(
    string ZipPath,
    long ZipBytes,
    int FormatVersion,
    string AppVersion,
    int SchemaVersion,
    DateTimeOffset CreatedUtc,
    int FolderCount,
    int ItemCount,
    int CoverCount,
    int TagCount,
    int FacePersonCount,
    bool IncludesClips,
    bool IncludesFaces,
    bool HasFaceEntry,
    bool HasFaceLikenessEntry,
    long UnpackedBytes,
    int CoverFileCount,
    int ClipFileCount) {
    public bool NeedsSchemaUpgrade => SchemaVersion < LibrarySchema.Version;
}

/// <summary>Summary returned after a backup .zip file is atomically created.</summary>
public sealed record BackupResult(
    string ZipPath,
    long ZipBytes,
    int FolderCount,
    int ItemCount,
    int CoverCount,
    int TagCount,
    int FacePersonCount,
    int CoverFileCount,
    int ClipFileCount,
    bool IncludedFaces);

/// <summary>Summary returned after merging a backup into the current live records.</summary>
public sealed record MergeRestoreResult(
    RestoreReport Report,
    int CopiedCoverFiles,
    bool FacesAdopted,
    bool FacesKeptExisting,
    string SafetyBackupDir) {
    /// <summary>Thumbnail picture files that could not be moved into place. Merging the same backup again fills them in.</summary>
    public int MissedCoverFiles { get; init; }
    /// <summary>The records were merged, but bringing the face records failed.</summary>
    public bool FacesFailed { get; init; }
}

/// <summary>Summary returned after staging a full restore for the next startup.</summary>
public sealed record FullRestoreStageResult(
    BackupInspection Inspection,
    string StagingDir);

/// <summary>One-time notification shown on the first window after startup applied or rolled back a full restore.</summary>
public sealed record StartupRestoreNotice(
    bool Success,
    int FolderCount,
    int CoverCount,
    int TagCount,
    string SafetyBackupDir);

/// <summary>
/// Portable, atomic backup and restore engine for Album Player records.
/// - Backup produces a single .zip written via a .part file and moved atomically when verified.
/// - Open WAL SQLite databases are snapshotted via VACUUM INTO on their serialized DbWorker threads.
/// - Only an explicit allowlist (manifest.json, library.sqlite, covers/, optional faces.sqlite + face-likeness.txt)
///   is ever archived; caches, tiles, playcopies, work, models, DPAPI secrets, and machine metrics are excluded.
/// - Full restore stages validated files into restore-staging/ and swaps atomically on startup before any DB opens,
///   moving live data to backup-before-restore/ first with full rollback on any failure.
/// </summary>
public static partial class BackupEngine {
    public const int CurrentFormatVersion = 1;
    public const string RestartWaitSwitch = "--wait-restart";

    const string ManifestEntry = "manifest.json";
    const string LibraryEntry = "library.sqlite";
    const string FacesEntry = "faces.sqlite";
    const string FaceLikenessEntry = "face-likeness.txt";
    const string PlanFileName = "restore-plan.json";
    const string ReadyFileName = "READY";
    const string UndoLeftFileName = "restore-undo-left.json";
    /// <summary>Safety folders made before a full restore start with this; they are never pruned.</summary>
    const string FullSafetyPrefix = "full-";
    const long MinBackupHeadroomBytes = 32L * 1024 * 1024;
    const long MinRestoreHeadroomBytes = 64L * 1024 * 1024;
    const long MaxArchiveUnpackedBytes = 128L * 1024 * 1024 * 1024;
    const int MaxSafetyBackupsToKeep = 5;

    static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".avif", ".heic", ".tif", ".tiff",
    };

    [GeneratedRegex(@"^[0-9a-fA-F]{2}$")]
    private static partial Regex HexBucketRegex();

    [GeneratedRegex(@"^[0-9]{1,18}$")]
    private static partial Regex CoverIdRegex();

    [GeneratedRegex(@"^(cover|full)-[0-9]+\.jpg$", RegexOptions.IgnoreCase)]
    private static partial Regex CoverImageRegex();

    [GeneratedRegex(@"^clip-[0-9]+\.mp4$", RegexOptions.IgnoreCase)]
    private static partial Regex ClipFileRegex();

    public static string DefaultBackupFileName() =>
        "AlbumPlayer-Backup-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip";

    public static bool HasPendingFullRestore(string dataRoot) {
        try { return File.Exists(Path.Combine(new AppPaths(dataRoot).RestoreStagingDir, ReadyFileName)); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Cancels a staged full restore. READY is what the next start acts on, so it goes first and is looked for again
    /// afterwards; the staged files are only cleaned up once it is gone. False when READY could not be removed: the
    /// restore would still be applied at the next start.
    /// </summary>
    public static bool CancelPendingFullRestore(string dataRoot) {
        IoGuard.AssertOffUi();
        var paths = new AppPaths(dataRoot);
        string ready = Path.Combine(paths.RestoreStagingDir, ReadyFileName);
        try {
            if (File.Exists(ready)) RetryIo(() => File.Delete(ready));
        } catch (Exception failed) when (failed is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(failed);
        }
        if (File.Exists(ready)) return false;
        DeleteDirectoryQuietly(paths.RestoreStagingDir);
        DeleteDirectoryQuietly(paths.RestoreStagingDir + ".part");
        return true;
    }

    /// <summary>Measures counts and byte breakdown of the records currently stored on this PC.</summary>
    public static async Task<BackupSummary> MeasureCurrentAsync(
        AppPaths paths,
        LibraryStore library,
        Func<Task<FaceStore?>> getFaceStore,
        CancellationToken ct = default) {
        IoGuard.AssertOffUi();
        ct.ThrowIfCancellationRequested();

        var (folders, items, covers, tags) = await library.SummaryCounts().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        long libraryBytes = FileSize(paths.LibraryDb) + FileSize(paths.LibraryDb + "-wal");
        long coverImageBytes = 0, clipBytes = 0;
        int coverImageCount = 0, clipCount = 0;
        if (Directory.Exists(paths.CoversDir) && !IsReparsePoint(paths.CoversDir)) {
            foreach (var item in EnumerateCoverFiles(paths.CoversDir, includeClips: true, ct)) {
                if (item.IsClip) { clipBytes += item.Length; clipCount++; }
                else { coverImageBytes += item.Length; coverImageCount++; }
            }
        }

        bool hasFaces = File.Exists(paths.FacesDb);
        long faceBytes = hasFaces
            ? FileSize(paths.FacesDb) + FileSize(paths.FacesDb + "-wal") + FileSize(paths.FaceLikenessFile)
            : 0;
        long facePictures = 0, facePeople = 0;
        if (hasFaces) {
            try {
                var store = await getFaceStore().ConfigureAwait(false);
                if (store != null && await store.Opened.ConfigureAwait(false) == DbOpenState.Ready) {
                    var (pics, _, people) = await store.Stats().ConfigureAwait(false);
                    facePictures = pics;
                    facePeople = people;
                }
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        }

        return new BackupSummary(
            folders, items, covers, tags,
            facePictures, facePeople,
            libraryBytes, coverImageBytes, clipBytes, faceBytes,
            coverImageCount, clipCount, hasFaces);
    }

    /// <summary>
    /// Creates an atomic, portable backup .zip file at <paramref name="destinationZipPath"/>.
    /// Open WAL databases are snapshotted via VACUUM INTO before archiving.
    /// </summary>
    public static async Task<BackupResult> CreateBackupAsync(
        AppPaths paths,
        LibraryStore library,
        Func<Task<FaceStore?>> getFaceStore,
        string destinationZipPath,
        BackupOptions options,
        IProgress<BackupProgress>? progress = null,
        CancellationToken ct = default) {
        IoGuard.AssertOffUi();
        if (string.IsNullOrWhiteSpace(destinationZipPath))
            throw new BackupException(BackupTexts.ErrNotZip.Now);

        string fullTarget = Path.GetFullPath(destinationZipPath);
        string? targetDir = Path.GetDirectoryName(fullTarget);
        if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

        string tempWork = Path.Combine(paths.WorkDir, "backup-" + Guid.NewGuid().ToString("N"));
        string partZip = fullTarget + ".part";
        Directory.CreateDirectory(tempWork);

        try {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new BackupProgress(BackupTexts.StageSnapshot.Now, 0, 1, 0, 0));

            // 1. Snapshot library.sqlite via VACUUM INTO on DbWorker's serialized thread.
            string snapLibrary = Path.Combine(tempWork, LibraryEntry);
            await library.ExportForBackup(snapLibrary).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            // When clips are intentionally excluded from the backup, clear has_clip on the snapshot so restored
            // thumbnails do not reference missing clip-*.mp4 files (clip_ms and clip_from_ms are kept for remaking).
            if (!options.IncludeClips) {
                using var editSnap = DbWorker.Open(snapLibrary, readOnly: false);
                editSnap.Exec("UPDATE cover SET has_clip=0 WHERE has_clip<>0");
                editSnap.Exec("PRAGMA journal_mode=DELETE;");
            }

            // Read exact counts from the consistent snapshot itself so manifest matches 100%.
            int folderCount, itemCount, coverCount, tagCount;
            var outsideIds = new HashSet<string>(StringComparer.Ordinal);
            using (var snapConn = DbWorker.Open(snapLibrary, readOnly: true)) {
                folderCount = (int)snapConn.Long("SELECT COUNT(*) FROM shelf_folder");
                itemCount = (int)snapConn.Long("SELECT COUNT(*) FROM item WHERE recycled_utc=0");
                coverCount = (int)snapConn.Long("SELECT COUNT(*) FROM cover WHERE trashed_utc=0");
                tagCount = (int)snapConn.Long("SELECT COUNT(*) FROM tag");
                using var sources = snapConn.CreateCommand();
                sources.CommandText = "SELECT id FROM cover WHERE outside_picture<>''";
                using var reader = sources.ExecuteReader();
                while (reader.Read()) outsideIds.Add(reader.GetInt64(0).ToString(CultureInfo.InvariantCulture));
            }

            // 2. Optionally snapshot faces.sqlite via VACUUM INTO on FaceStore's serialized thread.
            string? snapFaces = null;
            string? faceLikenessPath = null;
            int facePersonCount = 0;
            if (options.IncludeFaces && File.Exists(paths.FacesDb)) {
                var faceStore = await getFaceStore().ConfigureAwait(false);
                string candidate = Path.Combine(tempWork, FacesEntry);
                if (faceStore != null && await faceStore.Opened.ConfigureAwait(false) == DbOpenState.Ready) {
                    await faceStore.ExportForBackup(candidate).ConfigureAwait(false);
                    snapFaces = candidate;
                } else {
                    // Fallback when FaceStore isn't active: snapshot from an isolated read-only handle.
                    using var conn = DbWorker.Open(paths.FacesDb, readOnly: true);
                    LibraryStore.WriteCleanSnapshot(conn, candidate);
                    snapFaces = candidate;
                }
                using (var fc = DbWorker.Open(snapFaces, readOnly: true)) {
                    facePersonCount = (int)fc.Long("SELECT COUNT(DISTINCT name) FROM face WHERE name<>''");
                }
                if (File.Exists(paths.FaceLikenessFile) && !IsReparsePoint(paths.FaceLikenessFile))
                    faceLikenessPath = paths.FaceLikenessFile;
            }
            ct.ThrowIfCancellationRequested();

            // Export display thumbnails, never the source picture imported from another file.
            var coverFiles = Directory.Exists(paths.CoversDir) && !IsReparsePoint(paths.CoversDir)
                ? EnumerateCoverFiles(paths.CoversDir, options.IncludeClips, ct, outsideIds).ToList()
                : new List<CoverEntry>();

            int coverFileCount = 0, clipFileCount = 0;
            long unpackedBytes = FileSize(snapLibrary)
                + (snapFaces != null ? FileSize(snapFaces) : 0)
                + (faceLikenessPath != null ? FileSize(faceLikenessPath) : 0);
            foreach (var cf in coverFiles) {
                unpackedBytes += cf.Length;
                if (cf.IsClip) clipFileCount++; else coverFileCount++;
            }

            // 4. Verify free disk space on the destination drive before writing the archive.
            EnsureDiskSpace(fullTarget, unpackedBytes + MinBackupHeadroomBytes);

            int totalFiles = 2 + (snapFaces != null ? 1 : 0) + (faceLikenessPath != null ? 1 : 0) + coverFiles.Count;
            int doneFiles = 0;
            long doneBytes = 0;
            long lastProgressTick = 0;

            void ReportPacking(bool force = false) {
                long tick = Environment.TickCount64;
                if (!force && tick - lastProgressTick < 60) return;
                lastProgressTick = tick;
                progress?.Report(new BackupProgress(
                    BackupTexts.StagePacking.Format(doneFiles, totalFiles, FileTexts.Bytes(doneBytes), FileTexts.Bytes(unpackedBytes)),
                    doneFiles, totalFiles, doneBytes, unpackedBytes));
            }

            ReportPacking(force: true);

            if (File.Exists(partZip)) File.Delete(partZip);
            byte[] manifestBytes = BuildManifestBytes(
                folderCount, itemCount, coverCount, tagCount, facePersonCount,
                options.IncludeClips, snapFaces != null, unpackedBytes);

            using (var zipStream = new FileStream(partZip, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8)) {
                // Write manifest.json first so inspecting a backup reads instantly.
                var manifestEntry = archive.CreateEntry(ManifestEntry, CompressionLevel.Optimal);
                using (var entryStream = manifestEntry.Open()) {
                    entryStream.Write(manifestBytes, 0, manifestBytes.Length);
                }
                doneFiles++;
                ReportPacking(force: true);

                // Write library.sqlite (compressed).
                WriteFileToZip(archive, LibraryEntry, snapLibrary, CompressionLevel.Optimal, ref doneBytes, () => ReportPacking(), ct);
                doneFiles++;
                ReportPacking(force: true);

                // Write optional faces.sqlite and face-likeness.txt.
                if (snapFaces != null) {
                    WriteFileToZip(archive, FacesEntry, snapFaces, CompressionLevel.Optimal, ref doneBytes, () => ReportPacking(), ct);
                    doneFiles++;
                    ReportPacking(force: true);
                }
                if (faceLikenessPath != null) {
                    WriteFileToZip(archive, FaceLikenessEntry, faceLikenessPath, CompressionLevel.Optimal, ref doneBytes, () => ReportPacking(), ct);
                    doneFiles++;
                    ReportPacking(force: true);
                }

                // Write cover images and clips with NoCompression (Store): JPG/MP4 are already compressed.
                foreach (var cf in coverFiles) {
                    ct.ThrowIfCancellationRequested();
                    if (!File.Exists(cf.FullPath)) { doneFiles++; continue; }
                    WriteFileToZip(archive, cf.ZipPath, cf.FullPath, CompressionLevel.NoCompression, ref doneBytes, () => ReportPacking(), ct);
                    doneFiles++;
                    ReportPacking();
                }
            }
            ReportPacking(force: true);

            // 5. Verify the finished archive opens cleanly before moving into final place.
            progress?.Report(new BackupProgress(BackupTexts.StageVerifying.Now, totalFiles, totalFiles, unpackedBytes, unpackedBytes));
            using (var verify = ZipFile.OpenRead(partZip)) {
                if (verify.GetEntry(ManifestEntry) == null || verify.GetEntry(LibraryEntry) == null)
                    throw new BackupException(BackupTexts.ErrNotZip.Now);
            }

            File.Move(partZip, fullTarget, overwrite: true);
            long finalSize = FileSize(fullTarget);

            return new BackupResult(
                fullTarget, finalSize, folderCount, itemCount, coverCount, tagCount, facePersonCount,
                coverFileCount, clipFileCount, snapFaces != null);
        } catch (OperationCanceledException) {
            throw;
        } catch (BackupException) {
            throw;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            throw WrapFriendly(problem, fullTarget);
        } finally {
            DeleteFileQuietly(partZip);
            DeleteDirectoryQuietly(tempWork);
        }
    }

    /// <summary>
    /// Validates a backup .zip archive (path traversal, symlinks, allowlist, manifest, schema version)
    /// and returns a preview summary without writing anything to disk.
    /// </summary>
    public static Task<BackupInspection> InspectBackupAsync(string zipPath, CancellationToken ct = default) => Task.Run(() => {
        IoGuard.AssertOffUi();
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new BackupException(BackupTexts.ErrNotZip.Now);

        string fullPath = Path.GetFullPath(zipPath);
        long zipBytes = FileSize(fullPath);

        try {
            using var archive = ZipFile.OpenRead(fullPath);
            ZipArchiveEntry? manifestEntry = null;
            ZipArchiveEntry? libraryEntry = null;
            bool hasFaces = false, hasFaceLikeness = false;
            int coverFiles = 0, clipFiles = 0;
            long totalEntriesLength = 0;

            foreach (var entry in archive.Entries) {
                ct.ThrowIfCancellationRequested();
                var kind = ValidateZipEntry(entry);
                if (kind == ZipEntryKind.Directory) continue;
                if (entry.Length < 0) throw new BackupException(BackupTexts.ErrNotZip.Now);
                totalEntriesLength += entry.Length;
                if (totalEntriesLength > MaxArchiveUnpackedBytes)
                    throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

                switch (kind) {
                    case ZipEntryKind.Manifest: manifestEntry = entry; break;
                    case ZipEntryKind.Library: libraryEntry = entry; break;
                    case ZipEntryKind.Faces: hasFaces = true; break;
                    case ZipEntryKind.FaceLikeness: hasFaceLikeness = true; break;
                    case ZipEntryKind.CoverImage: coverFiles++; break;
                    case ZipEntryKind.CoverClip: clipFiles++; break;
                }
            }

            if (manifestEntry == null || libraryEntry == null || libraryEntry.Length == 0)
                throw new BackupException(BackupTexts.ErrMissingManifest.Now);
            if (manifestEntry.Length > 1024 * 1024)
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

            using var manifestStream = manifestEntry.Open();
            using var doc = JsonDocument.Parse(manifestStream);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new BackupException(BackupTexts.ErrMissingManifest.Now);

            int formatVersion = GetInt(root, "formatVersion", 0);
            if (formatVersion <= 0) throw new BackupException(BackupTexts.ErrMissingManifest.Now);
            if (formatVersion > CurrentFormatVersion)
                throw new BackupException(BackupTexts.ErrNewerVersion.Format(formatVersion));

            int schemaVersion = GetInt(root, "schemaVersion", 0);
            if (schemaVersion <= 0) throw new BackupException(BackupTexts.ErrMissingManifest.Now);
            if (schemaVersion > LibrarySchema.Version)
                throw new BackupException(BackupTexts.ErrNewerVersion.Format(schemaVersion));

            string appVersion = GetString(root, "appVersion", "");
            DateTimeOffset createdUtc = ParseCreatedUtc(root);
            int folderCount = Math.Max(0, GetInt(root, "folderCount", 0));
            int itemCount = Math.Max(0, GetInt(root, "itemCount", 0));
            int coverCount = Math.Max(0, GetInt(root, "coverCount", 0));
            int tagCount = Math.Max(0, GetInt(root, "tagCount", 0));
            int facePersonCount = Math.Max(0, GetInt(root, "facePersonCount", 0));
            bool includesClips = GetBool(root, "includesClips", clipFiles > 0);
            bool includesFaces = GetBool(root, "includesFaces", hasFaces);
            long manifestBytes = Math.Max(0, GetLong(root, "unpackedBytes", 0));
            long unpackedBytes = Math.Max(totalEntriesLength, manifestBytes);

            return new BackupInspection(
                fullPath, zipBytes, formatVersion, appVersion, schemaVersion, createdUtc,
                folderCount, itemCount, coverCount, tagCount, facePersonCount,
                includesClips, includesFaces && hasFaces, hasFaces, hasFaceLikeness,
                unpackedBytes, coverFiles, clipFiles);
        } catch (OperationCanceledException) {
            throw;
        } catch (BackupException) {
            throw;
        } catch (Exception problem) when (problem is InvalidDataException or JsonException or FormatException) {
            ErrorLog.Quiet(problem);
            throw new BackupException(BackupTexts.ErrNotZip.Now, problem);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            throw WrapFriendly(problem, fullPath);
        }
    }, ct);

    /// <summary>
    /// Safe merge restore: validates and pre-extracts the archive, snapshots current records into
    /// backup-before-restore/, merges missing records inside one durable SQLite transaction, moves new cover
    /// files into place, and optionally adopts faces.sqlite if this PC has no face records yet.
    /// </summary>
    public static async Task<MergeRestoreResult> MergeRestoreAsync(
        AppPaths paths,
        LibraryStore library,
        Func<Task<FaceStore?>> getFaceStore,
        Func<Task> closeFacesForRestore,
        string zipPath,
        bool overwriteSettings,
        IProgress<BackupProgress>? progress = null,
        CancellationToken ct = default) {
        IoGuard.AssertOffUi();
        progress?.Report(new BackupProgress(BackupTexts.StageValidating.Now, 0, 1, 0, 0));

        var inspection = await InspectBackupAsync(zipPath, ct).ConfigureAwait(false);
        long currentLibSize = FileSize(paths.LibraryDb) + FileSize(paths.LibraryDb + "-wal");
        EnsureDiskSpace(paths.Root, inspection.UnpackedBytes + currentLibSize + MinRestoreHeadroomBytes);

        string tempWork = Path.Combine(paths.WorkDir, "restore-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempWork);

        try {
            // 1. Extract and validate every entry BEFORE touching any live record or file.
            await Task.Run(() => ExtractAndValidateArchive(inspection.ZipPath, tempWork, progress, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            string extractedLibrary = Path.Combine(tempWork, LibraryEntry);
            PrepareExtractedLibrary(extractedLibrary, clearMissingClips: !inspection.IncludesClips && inspection.ClipFileCount == 0);

            string extractedFaces = Path.Combine(tempWork, FacesEntry);
            bool hasExtractedFaces = File.Exists(extractedFaces);
            if (hasExtractedFaces) ValidateExtractedFaces(extractedFaces);

            // 2. Save automatic safety snapshot of current live library.sqlite before modifying anything.
            progress?.Report(new BackupProgress(BackupTexts.StageSafetyCopy.Now, 1, 2, inspection.UnpackedBytes, inspection.UnpackedBytes));
            string safetyDir = CreateSafetyFolder(paths);
            await library.SnapshotTo(Path.Combine(safetyDir, LibraryEntry)).ConfigureAwait(false);
            PruneSafetyFolders(paths);

            // 3. Merge into live library.sqlite inside one atomic SQLite transaction.
            progress?.Report(new BackupProgress(BackupTexts.StageMerging.Now, 1, 2, inspection.UnpackedBytes, inspection.UnpackedBytes));
            var report = await library.RestoreFromBackup(extractedLibrary, overwriteSettings).ConfigureAwait(false);

            // From here on the records are merged: a later step that fails is told as that step's own problem, not as a
            // failed restore.
            // 4. Cover pictures from tempWork/covers/<oldAb>/<oldId>: all of them for the covers added now, and for covers that
            //    were already here (an earlier merge of the same backup) only the files that are missing, so merging again
            //    fills in pictures an earlier merge could not move. A file that can not be moved is counted and skipped.
            int copiedCoverFiles = 0, missedCoverFiles = 0;
            string extractedCoversRoot = Path.Combine(tempWork, "covers");
            if (Directory.Exists(extractedCoversRoot)) {
                void Bring(long oldId, long hereId, bool keepExisting) {
                    string srcDir = Path.Combine(extractedCoversRoot, (oldId & 0xFF).ToString("x2", CultureInfo.InvariantCulture), oldId.ToString(CultureInfo.InvariantCulture));
                    if (!Directory.Exists(srcDir)) return;
                    string dstDir = paths.CoverFolder(hereId);
                    foreach (string srcFile in Directory.EnumerateFiles(srcDir)) {
                        string dstFile = Path.Combine(dstDir, Path.GetFileName(srcFile));
                        if (keepExisting && File.Exists(dstFile)) continue;
                        try {
                            Directory.CreateDirectory(dstDir);
                            File.Move(srcFile, dstFile, overwrite: !keepExisting);
                            copiedCoverFiles++;
                        } catch (Exception failed) when (failed is IOException or UnauthorizedAccessException) {
                            ErrorLog.Quiet(failed);
                            missedCoverFiles++;
                        }
                    }
                }
                foreach (var (oldId, newId) in report.NewCoverIds) Bring(oldId, newId, keepExisting: false);
                foreach (var (oldId, hereId) in report.KnownCoverIds) Bring(oldId, hereId, keepExisting: true);
            }

            // 5. Faces: adopt only if this PC currently has no face records; otherwise preserve existing.
            bool facesAdopted = false, facesKeptExisting = false, facesFailed = false;
            if (hasExtractedFaces) try {
                bool pcHasFaces = false;
                if (File.Exists(paths.FacesDb)) {
                    try {
                        var existingFace = await getFaceStore().ConfigureAwait(false);
                        if (existingFace != null && await existingFace.Opened.ConfigureAwait(false) == DbOpenState.Ready) {
                            var (pics, faces) = await existingFace.Count().ConfigureAwait(false);
                            pcHasFaces = pics > 0 || faces > 0;
                        } else {
                            using var probe = DbWorker.Open(paths.FacesDb, readOnly: true);
                            pcHasFaces = probe.OwnTables() > 0 && (probe.Long("SELECT COUNT(*) FROM picture") > 0 || probe.Long("SELECT COUNT(*) FROM face") > 0);
                        }
                    } catch (Exception quiet) {
                        ErrorLog.Quiet(quiet);
                        pcHasFaces = true; // Err on the side of preserving existing face file.
                    }
                }

                if (pcHasFaces) {
                    facesKeptExisting = true;
                } else {
                    await closeFacesForRestore().ConfigureAwait(false);
                    string birth = await library.Birth().ConfigureAwait(false);
                    var restoredCovers = report.NewCoverIds.Concat(report.KnownCoverIds).ToDictionary(pair => pair.Key, pair => pair.Value);
                    FaceStore.AdoptForMerge(extractedFaces, paths.FacesDb, birth, report.VolumeIds, report.ItemIds, restoredCovers);
                    string extractedLikeness = Path.Combine(tempWork, FaceLikenessEntry);
                    if (File.Exists(extractedLikeness) && !File.Exists(paths.FaceLikenessFile))
                        File.Move(extractedLikeness, paths.FaceLikenessFile, overwrite: false);
                    facesAdopted = true;
                }
            } catch (Exception failed) when (failed is not OperationCanceledException) {
                // The library merge above is done and stays; only the face records did not come.
                ErrorLog.Quiet(failed);
                facesFailed = true;
            }

            return new MergeRestoreResult(report, copiedCoverFiles, facesAdopted, facesKeptExisting, safetyDir) {
                MissedCoverFiles = missedCoverFiles,
                FacesFailed = facesFailed,
            };
        } catch (OperationCanceledException) {
            throw;
        } catch (BackupException) {
            throw;
        } catch (RecordsClosedException ex) {
            throw new BackupException(BackupTexts.ErrReadOnlyRecords.Now, ex);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            throw WrapFriendly(problem, paths.Root);
        } finally {
            DeleteDirectoryQuietly(tempWork);
        }
    }

    /// <summary>
    /// Full restore staging: extracts, upgrades, and verifies the entire backup into restore-staging/
    /// without touching any currently open database. The actual swap runs atomically on next startup
    /// in <see cref="ApplyPendingFullRestore"/> before any SQLite connection opens.
    /// </summary>
    public static async Task<FullRestoreStageResult> StageFullRestoreAsync(
        AppPaths paths,
        string zipPath,
        IProgress<BackupProgress>? progress = null,
        CancellationToken ct = default) {
        IoGuard.AssertOffUi();
        progress?.Report(new BackupProgress(BackupTexts.StageValidating.Now, 0, 1, 0, 0));

        var inspection = await InspectBackupAsync(zipPath, ct).ConfigureAwait(false);
        EnsureDiskSpace(paths.Root, inspection.UnpackedBytes + MinRestoreHeadroomBytes);

        string stagingPart = paths.RestoreStagingDir + ".part";
        DeleteDirectoryQuietly(stagingPart);
        Directory.CreateDirectory(stagingPart);

        try {
            await Task.Run(() => ExtractAndValidateArchive(inspection.ZipPath, stagingPart, progress, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            progress?.Report(new BackupProgress(BackupTexts.StageStaging.Now, 1, 1, inspection.UnpackedBytes, inspection.UnpackedBytes));

            string stagedLibrary = Path.Combine(stagingPart, LibraryEntry);
            PrepareExtractedLibrary(stagedLibrary, clearMissingClips: !inspection.IncludesClips && inspection.ClipFileCount == 0);
            using (var db = DbWorker.Open(stagedLibrary, readOnly: false)) {
                db.Exec("BEGIN IMMEDIATE");
                LibraryStore.BindRestoredPlayback(db);
                db.Exec("COMMIT");
                db.Exec("PRAGMA journal_mode=DELETE;");
            }

            int folders, covers, tags;
            using (var conn = DbWorker.Open(stagedLibrary, readOnly: true)) {
                folders = (int)conn.Long("SELECT COUNT(*) FROM shelf_folder");
                covers = (int)conn.Long("SELECT COUNT(*) FROM cover WHERE trashed_utc=0");
                tags = (int)conn.Long("SELECT COUNT(*) FROM tag");
            }

            string stagedFaces = Path.Combine(stagingPart, FacesEntry);
            bool hasFaces = File.Exists(stagedFaces);
            if (hasFaces) ValidateExtractedFaces(stagedFaces);
            bool hasLikeness = File.Exists(Path.Combine(stagingPart, FaceLikenessEntry));

            WriteRestorePlan(Path.Combine(stagingPart, PlanFileName), folders, covers, tags, hasFaces, hasLikeness);

            // Atomically replace any prior staging folder and mark READY last.
            DeleteDirectoryQuietly(paths.RestoreStagingDir);
            Directory.Move(stagingPart, paths.RestoreStagingDir);
            string readyPart = Path.Combine(paths.RestoreStagingDir, ReadyFileName + ".part");
            string readyFinal = Path.Combine(paths.RestoreStagingDir, ReadyFileName);
            File.WriteAllText(readyPart, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            File.Move(readyPart, readyFinal, overwrite: true);

            return new FullRestoreStageResult(inspection, paths.RestoreStagingDir);
        } catch (OperationCanceledException) {
            DeleteDirectoryQuietly(stagingPart);
            throw;
        } catch (BackupException) {
            DeleteDirectoryQuietly(stagingPart);
            throw;
        } catch (Exception problem) {
            DeleteDirectoryQuietly(stagingPart);
            ErrorLog.Quiet(problem);
            throw WrapFriendly(problem, paths.Root);
        }
    }

    /// <summary>
    /// Runs at the very start of Startup.Begin, while SingleInstance holds the lock and BEFORE LibraryStore,
    /// CacheStore, or FaceStore opens any file. Moves live records to backup-before-restore/ first, swaps
    /// staged records in, verifies integrity, and rolls back on any error.
    /// When the rollback itself can not be finished, what is left of it is written down, and
    /// <see cref="RestoreUndoBlockedException"/> is thrown: the records are not in their place, and opening the library
    /// now would start an empty one there. Every later start tries the rest of the rollback again first.
    /// </summary>
    public static void ApplyPendingFullRestore(AppPaths paths) {
        IoGuard.AssertOffUi();
        FinishLeftUndo(paths);
        string stagingDir = paths.RestoreStagingDir;
        string readyPath = Path.Combine(stagingDir, ReadyFileName);
        if (!File.Exists(readyPath)) return;

        string safetyDir = CreateSafetyFolder(paths, full: true);
        var movedToSafety = new List<UndoMove>();
        var placedLive = new List<UndoPlaced>();

        void PlanMove(string livePath, string safetyRelName, bool isDir) {
            if (isDir ? !Directory.Exists(livePath) : !File.Exists(livePath)) return;
            string dst = Path.Combine(safetyDir, safetyRelName);
            string? parent = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            movedToSafety.Add(new UndoMove(livePath, dst, isDir));
        }

        void MoveDbSetToSafety(string liveDbPath, string baseName) {
            foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" })
                PlanMove(liveDbPath + suffix, baseName + suffix, isDir: false);
        }

        try {
            var (folders, covers, tags, hasFaces, hasLikeness) = ReadRestorePlan(Path.Combine(stagingDir, PlanFileName));
            string stagedLibrary = Path.Combine(stagingDir, LibraryEntry);
            if (!File.Exists(stagedLibrary)) throw new InvalidDataException("Staged library.sqlite is missing.");

            // 1. Move all live records safely aside into backup-before-restore/<timestamp>/.
            MoveDbSetToSafety(paths.LibraryDb, LibraryEntry);
            PlanMove(paths.CoversDir, "covers", isDir: true);
            MoveDbSetToSafety(paths.FacesDb, FacesEntry);
            PlanMove(paths.FaceLikenessFile, FaceLikenessEntry, isDir: false);
            // Reset cache.sqlite so folder/volume IDs from the previous library never collide with restored IDs.
            MoveDbSetToSafety(paths.CacheDb, Path.Combine("cache-old", "cache.sqlite"));
            // A process can disappear between any two renames. Record the entire plan before
            // the first move. A missing safety copy means that step never ran or was undone.
            placedLive.Add(new UndoPlaced(paths.LibraryDb, false));
            placedLive.Add(new UndoPlaced(paths.CoversDir, true));
            if (hasFaces) placedLive.Add(new UndoPlaced(paths.FacesDb, false));
            if (hasLikeness) placedLive.Add(new UndoPlaced(paths.FaceLikenessFile, false));
            WriteUndoLeft(paths, safetyDir, placedLive, movedToSafety, required: true);
            foreach (var move in movedToSafety) {
                if (move.IsDir) RetryIo(() => Directory.Move(move.LivePath, move.SafetyPath));
                else RetryIo(() => File.Move(move.LivePath, move.SafetyPath));
            }

            // 2. Move staged files into live locations.
            RetryIo(() => File.Move(stagedLibrary, paths.LibraryDb));

            string stagedCovers = Path.Combine(stagingDir, "covers");
            if (Directory.Exists(stagedCovers)) {
                RetryIo(() => Directory.Move(stagedCovers, paths.CoversDir));
            } else {
                Directory.CreateDirectory(paths.CoversDir);
            }

            if (hasFaces) {
                string stagedFaces = Path.Combine(stagingDir, FacesEntry);
                if (File.Exists(stagedFaces)) {
                    RetryIo(() => File.Move(stagedFaces, paths.FacesDb));
                }
            }
            if (hasLikeness) {
                string stagedLikeness = Path.Combine(stagingDir, FaceLikenessEntry);
                if (File.Exists(stagedLikeness)) {
                    RetryIo(() => File.Move(stagedLikeness, paths.FaceLikenessFile));
                }
            }

            // 3. Verify the swapped live database opens cleanly and passes quick_check.
            using (var check = DbWorker.Open(paths.LibraryDb, readOnly: true)) {
                if (check.Long("PRAGMA application_id") != LibrarySchema.ApplicationId
                    || check.Long("PRAGMA user_version") > LibrarySchema.Version
                    || check.Text("PRAGMA quick_check") != "ok") {
                    throw new InvalidDataException("Restored library.sqlite failed verification.");
                }
                folders = (int)check.Long("SELECT COUNT(*) FROM shelf_folder");
                covers = (int)check.Long("SELECT COUNT(*) FROM cover WHERE trashed_utc=0");
                tags = (int)check.Long("SELECT COUNT(*) FROM tag");
            }

            WriteStartupNotice(paths.RestoreNoticeFile, new StartupRestoreNotice(true, folders, covers, tags, safetyDir));
            File.Delete(readyPath);
            File.Delete(UndoLeftFile(paths));
            DeleteDirectoryQuietly(stagingDir);
            PruneSafetyFolders(paths);
        } catch (Exception failed) {
            ErrorLog.Serious("Full restore at startup failed; rolling back to previous records", failed);
            var (leftPlaced, leftMoved) = Undo(placedLive, movedToSafety);
            DeleteFileQuietly(readyPath);
            DeleteDirectoryQuietly(stagingDir);
            if (leftPlaced.Count > 0 || leftMoved.Count > 0) {
                WriteUndoLeft(paths, safetyDir, leftPlaced, leftMoved);
                throw new RestoreUndoBlockedException(safetyDir);
            }
            File.Delete(UndoLeftFile(paths));
            WriteStartupNotice(paths.RestoreNoticeFile, new StartupRestoreNotice(false, 0, 0, 0, safetyDir));
        }
    }

    readonly record struct UndoMove(string LivePath, string SafetyPath, bool IsDir);
    readonly record struct UndoPlaced(string LivePath, bool IsDir);

    /// <summary>
    /// Takes away what the restore placed, then moves what it set aside back, last first. Returns the steps that could not be
    /// done. A set-aside item that is no longer in the safety folder is not touched (it was moved back before), so the live
    /// one is never deleted without its original to put in its place; and a place an original went back to is no longer
    /// treated as something the restore placed.
    /// </summary>
    static (List<UndoPlaced> Placed, List<UndoMove> Moved) Undo(IReadOnlyList<UndoPlaced> placed, IReadOnlyList<UndoMove> moved) {
        var leftPlaced = new List<UndoPlaced>();
        var leftMoved = new List<UndoMove>();
        var putBack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = placed.Count - 1; i >= 0; i--) {
            var step = placed[i];
            if (moved.Any(move => string.Equals(move.LivePath, step.LivePath, StringComparison.OrdinalIgnoreCase))) continue;
            try {
                if (step.IsDir) { if (Directory.Exists(step.LivePath)) RetryIo(() => Directory.Delete(step.LivePath, recursive: true)); }
                else { if (File.Exists(step.LivePath)) RetryIo(() => File.Delete(step.LivePath)); }
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); leftPlaced.Add(step); }
        }
        for (int i = moved.Count - 1; i >= 0; i--) {
            var step = moved[i];
            try {
                if (step.IsDir) {
                    if (!Directory.Exists(step.SafetyPath)) continue;
                    if (Directory.Exists(step.LivePath)) RetryIo(() => Directory.Delete(step.LivePath, recursive: true));
                    RetryIo(() => Directory.Move(step.SafetyPath, step.LivePath));
                } else {
                    if (!File.Exists(step.SafetyPath)) continue;
                    if (File.Exists(step.LivePath)) RetryIo(() => File.Delete(step.LivePath));
                    RetryIo(() => File.Move(step.SafetyPath, step.LivePath));
                }
                putBack.Add(step.LivePath);
            } catch (Exception quiet) { ErrorLog.Quiet(quiet); leftMoved.Add(step); }
        }
        leftPlaced.RemoveAll(step => putBack.Contains(step.LivePath));
        leftPlaced.Reverse();
        leftMoved.Reverse();
        return (leftPlaced, leftMoved);
    }

    static string UndoLeftFile(AppPaths paths) => Path.Combine(paths.Root, UndoLeftFileName);

    static void WriteUndoLeft(AppPaths paths, string safetyDir, IReadOnlyList<UndoPlaced> placed, IReadOnlyList<UndoMove> moved, bool required = false) {
        try {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) {
                w.WriteStartObject();
                w.WriteString("safetyBackupDir", safetyDir);
                w.WriteStartArray("placed");
                foreach (var step in placed) {
                    w.WriteStartObject();
                    w.WriteString("live", step.LivePath);
                    w.WriteBoolean("dir", step.IsDir);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("moved");
                foreach (var step in moved) {
                    w.WriteStartObject();
                    w.WriteString("live", step.LivePath);
                    w.WriteString("saved", step.SafetyPath);
                    w.WriteBoolean("dir", step.IsDir);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            string file = UndoLeftFile(paths);
            using (var stream = File.Create(file + ".part")) {
                ms.WriteTo(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(file + ".part", file, overwrite: true);
        } catch (Exception quiet) when (!required) { ErrorLog.Quiet(quiet); }
    }

    /// <summary>The rest of a rollback an earlier start could not finish. Throws <see cref="RestoreUndoBlockedException"/>
    /// while some of it still can not be done; when all of it is done the person is told the original records are back.</summary>
    static void FinishLeftUndo(AppPaths paths) {
        string file = UndoLeftFile(paths);
        if (!File.Exists(file)) return;
        string safetyDir = paths.BackupBeforeRestoreDir;
        var placed = new List<UndoPlaced>();
        var moved = new List<UndoMove>();
        try {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = doc.RootElement;
            safetyDir = GetString(root, "safetyBackupDir", safetyDir);
            if (root.TryGetProperty("placed", out var p) && p.ValueKind == JsonValueKind.Array)
                foreach (var step in p.EnumerateArray())
                    placed.Add(new UndoPlaced(GetString(step, "live", ""), GetBool(step, "dir", false)));
            if (root.TryGetProperty("moved", out var m) && m.ValueKind == JsonValueKind.Array)
                foreach (var step in m.EnumerateArray())
                    moved.Add(new UndoMove(GetString(step, "live", ""), GetString(step, "saved", ""), GetBool(step, "dir", false)));
        } catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or JsonException) {
            ErrorLog.Quiet(failed);
            throw new RestoreUndoBlockedException(safetyDir);
        }
        placed.RemoveAll(step => step.LivePath.Length == 0);
        moved.RemoveAll(step => step.LivePath.Length == 0 || step.SafetyPath.Length == 0);
        var (leftPlaced, leftMoved) = Undo(placed, moved);
        if (leftPlaced.Count > 0 || leftMoved.Count > 0) {
            WriteUndoLeft(paths, safetyDir, leftPlaced, leftMoved);
            throw new RestoreUndoBlockedException(safetyDir);
        }
        if (Directory.Exists(paths.RestoreStagingDir)) {
            File.Delete(Path.Combine(paths.RestoreStagingDir, ReadyFileName));
            DeleteDirectoryQuietly(paths.RestoreStagingDir);
        }
        File.Delete(file);
        WriteStartupNotice(paths.RestoreNoticeFile, new StartupRestoreNotice(false, 0, 0, 0, safetyDir));
    }

    /// <summary>Reads and deletes the one-time startup restore notice, if any.</summary>
    public static StartupRestoreNotice? TakeStartupNotice(string dataRoot) {
        string file = new AppPaths(dataRoot).RestoreNoticeFile;
        if (!File.Exists(file)) return null;
        try {
            string json = File.ReadAllText(file, Encoding.UTF8);
            DeleteFileQuietly(file);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return new StartupRestoreNotice(
                GetBool(root, "success", false),
                GetInt(root, "folderCount", 0),
                GetInt(root, "coverCount", 0),
                GetInt(root, "tagCount", 0),
                GetString(root, "safetyBackupDir", ""));
        } catch (Exception quiet) {
            ErrorLog.Quiet(quiet);
            DeleteFileQuietly(file);
            return null;
        }
    }

    // ----- internal helpers -----

    readonly record struct CoverEntry(string FullPath, string ZipPath, long Length, bool IsClip);

    static IEnumerable<CoverEntry> EnumerateCoverFiles(string coversRoot, bool includeClips, CancellationToken ct, HashSet<string>? outsideIds = null) {
        var rootDir = new DirectoryInfo(coversRoot);
        foreach (var bucket in rootDir.EnumerateDirectories()) {
            ct.ThrowIfCancellationRequested();
            if ((bucket.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if (!HexBucketRegex().IsMatch(bucket.Name)) continue;
            foreach (var idDir in bucket.EnumerateDirectories()) {
                ct.ThrowIfCancellationRequested();
                if ((idDir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (!CoverIdRegex().IsMatch(idDir.Name)) continue;
                IEnumerable<FileInfo> files;
                try { files = idDir.EnumerateFiles(); }
                catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); continue; }
                foreach (var file in files) {
                    ct.ThrowIfCancellationRequested();
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    string name = file.Name;
                    if (IsTempFile(name)) continue;
                    bool isClip = ClipFileRegex().IsMatch(name);
                    if (isClip) {
                        if (!includeClips) continue;
                    } else {
                        if (!CoverImageRegex().IsMatch(name)) continue;
                        if (name.StartsWith(AppPaths.FullStem, StringComparison.OrdinalIgnoreCase) && outsideIds?.Contains(idDir.Name) == true) continue;
                    }
                    string zipRel = "covers/" + bucket.Name.ToLowerInvariant() + "/" + idDir.Name + "/" + name;
                    yield return new CoverEntry(file.FullName, zipRel, file.Length, isClip);
                }
            }
        }
    }

    enum ZipEntryKind { Directory, Manifest, Library, Faces, FaceLikeness, CoverImage, CoverClip }

    static ZipEntryKind ValidateZipEntry(ZipArchiveEntry entry) {
        string raw = entry.FullName;
        if (string.IsNullOrEmpty(raw) || raw.Contains('\0'))
            throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
        // Reject POSIX symlinks (S_IFLNK = 0xA000 in upper 16 bits of ExternalAttributes).
        int posixMode = (entry.ExternalAttributes >> 16) & 0xF000;
        if (posixMode == 0xA000)
            throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

        string norm = raw.Replace('\\', '/');
        if (norm.StartsWith('/') || norm.Contains(':') || norm.Contains("//", StringComparison.Ordinal))
            throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

        bool isDir = norm.EndsWith('/');
        string trimmed = isDir ? norm.TrimEnd('/') : norm;
        if (trimmed.Length == 0)
            throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

        string[] parts = trimmed.Split('/');
        foreach (string part in parts) {
            if (part.Length == 0 || part is "." or ".." || part.EndsWith(' ') || part.EndsWith('.'))
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
            if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
        }

        if (isDir) {
            if (!parts[0].Equals("covers", StringComparison.OrdinalIgnoreCase))
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
            return ZipEntryKind.Directory;
        }

        if (parts.Length == 1) {
            if (parts[0].Equals(ManifestEntry, StringComparison.OrdinalIgnoreCase)) return ZipEntryKind.Manifest;
            if (parts[0].Equals(LibraryEntry, StringComparison.OrdinalIgnoreCase)) return ZipEntryKind.Library;
            if (parts[0].Equals(FacesEntry, StringComparison.OrdinalIgnoreCase)) return ZipEntryKind.Faces;
            if (parts[0].Equals(FaceLikenessEntry, StringComparison.OrdinalIgnoreCase)) return ZipEntryKind.FaceLikeness;
            throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
        }

        if (parts.Length == 4
            && parts[0].Equals("covers", StringComparison.OrdinalIgnoreCase)
            && HexBucketRegex().IsMatch(parts[1])
            && CoverIdRegex().IsMatch(parts[2])) {
            string file = parts[3];
            if (IsTempFile(file)) throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
            if (ClipFileRegex().IsMatch(file)) return ZipEntryKind.CoverClip;
            if (AllowedImageExtensions.Contains(Path.GetExtension(file))) return ZipEntryKind.CoverImage;
        }

        throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
    }

    static void ExtractAndValidateArchive(string zipPath, string destRoot, IProgress<BackupProgress>? progress, CancellationToken ct) {
        string fullRoot = Path.GetFullPath(destRoot);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar)) fullRoot += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        var files = new List<(ZipArchiveEntry Entry, ZipEntryKind Kind)>();
        long totalBytes = 0;
        foreach (var entry in archive.Entries) {
            ct.ThrowIfCancellationRequested();
            var kind = ValidateZipEntry(entry);
            if (kind is ZipEntryKind.Directory or ZipEntryKind.Manifest) continue;
            files.Add((entry, kind));
            totalBytes += Math.Max(0, entry.Length);
        }

        int doneFiles = 0;
        long doneBytes = 0;
        long lastTick = 0;
        byte[] buffer = new byte[256 * 1024];

        void Report(bool force = false) {
            long tick = Environment.TickCount64;
            if (!force && tick - lastTick < 60) return;
            lastTick = tick;
            progress?.Report(new BackupProgress(
                BackupTexts.StageExtracting.Format(doneFiles, files.Count, FileTexts.Bytes(doneBytes), FileTexts.Bytes(totalBytes)),
                doneFiles, files.Count, doneBytes, totalBytes));
        }

        Report(force: true);
        foreach (var (entry, kind) in files) {
            ct.ThrowIfCancellationRequested();
            string norm = entry.FullName.Replace('\\', '/');
            string target = Path.GetFullPath(Path.Combine(fullRoot, norm.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

            if (kind == ZipEntryKind.FaceLikeness && entry.Length > 64 * 1024)
                throw new BackupException(BackupTexts.ErrUnsafeZip.Now);

            string? parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            long maxAllowed = entry.Length + 64L * 1024;
            long written = 0;
            using (var input = entry.Open())
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024)) {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
                    ct.ThrowIfCancellationRequested();
                    written += read;
                    if (written > maxAllowed)
                        throw new BackupException(BackupTexts.ErrUnsafeZip.Now);
                    output.Write(buffer, 0, read);
                    doneBytes += read;
                    Report();
                }
            }
            doneFiles++;
            Report();
        }
        Report(force: true);
    }

    static void PrepareExtractedLibrary(string dbPath, bool clearMissingClips) {
        if (!File.Exists(dbPath))
            throw new BackupException(BackupTexts.ErrMissingManifest.Now);
        int version;
        try {
            using var probe = DbWorker.Open(dbPath, readOnly: true);
            if (probe.Long("PRAGMA application_id") != LibrarySchema.ApplicationId)
                throw new BackupException(BackupTexts.ErrWrongDatabase.Now);
            version = (int)probe.Long("PRAGMA user_version");
            if (version <= 0) throw new BackupException(BackupTexts.ErrWrongDatabase.Now);
            if (version > LibrarySchema.Version)
                throw new BackupException(BackupTexts.ErrNewerVersion.Format(version));
        } catch (BackupException) {
            throw;
        } catch (Exception ex) when (ex is SqliteException or InvalidDataException) {
            throw new BackupException(BackupTexts.ErrWrongDatabase.Now, ex);
        }

        try {
            using (var conn = DbWorker.Open(dbPath, readOnly: false)) {
                if (version < LibrarySchema.Version) {
                    var state = LibrarySchema.Prepare(conn);
                    if (state != DbOpenState.Ready)
                        throw new BackupException(BackupTexts.ErrWrongDatabase.Now);
                }
                // Strip any transient file-work journal so unfinished moves/deletes never replay after restore.
                conn.Exec("DELETE FROM job_step; DELETE FROM job; DELETE FROM meta WHERE key='batch_seq';");
                if (clearMissingClips) conn.Exec("UPDATE cover SET has_clip=0 WHERE has_clip<>0;");
                conn.Exec("PRAGMA journal_mode=DELETE;");
                if (conn.Text("PRAGMA quick_check") != "ok")
                    throw new BackupException(BackupTexts.ErrWrongDatabase.Now);
            }
            string formatCopy = LibrarySchema.CopyName(dbPath, version);
            if (File.Exists(formatCopy)) {
                foreach (string s in new[] { "", "-wal", "-shm", "-journal" }) DeleteFileQuietly(formatCopy + s);
            }
            foreach (string s in new[] { "-wal", "-shm", "-journal" }) DeleteFileQuietly(dbPath + s);
        } catch (BackupException) {
            throw;
        } catch (Exception ex) when (ex is SqliteException or InvalidDataException) {
            throw new BackupException(BackupTexts.ErrWrongDatabase.Now, ex);
        }
    }

    static void ValidateExtractedFaces(string facesDbPath) {
        try {
            using var conn = DbWorker.Open(facesDbPath, readOnly: false);
            if (conn.Long("PRAGMA application_id") != FaceStore.ApplicationId
                || conn.Long("PRAGMA user_version") > FaceStore.Version
                || conn.Text("PRAGMA quick_check") != "ok") {
                throw new BackupException(BackupTexts.ErrWrongDatabase.Now);
            }
            conn.Exec("PRAGMA journal_mode=DELETE;");
            foreach (string s in new[] { "-wal", "-shm", "-journal" }) DeleteFileQuietly(facesDbPath + s);
        } catch (BackupException) {
            throw;
        } catch (Exception ex) when (ex is SqliteException or InvalidDataException) {
            throw new BackupException(BackupTexts.ErrWrongDatabase.Now, ex);
        }
    }

    static void WriteFileToZip(ZipArchive archive, string entryName, string sourcePath, CompressionLevel level,
        ref long doneBytes, Action onChunk, CancellationToken ct) {
        var entry = archive.CreateEntry(entryName, level);
        byte[] buffer = new byte[256 * 1024];
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 256 * 1024);
        using var output = entry.Open();
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
            ct.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            doneBytes += read;
            onChunk();
        }
    }

    static byte[] BuildManifestBytes(
        int folderCount, int itemCount, int coverCount, int tagCount, int facePersonCount,
        bool includesClips, bool includesFaces, long unpackedBytes) {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) {
            w.WriteStartObject();
            w.WriteNumber("formatVersion", CurrentFormatVersion);
            w.WriteString("appVersion", AppInfo.Version);
            w.WriteNumber("schemaVersion", LibrarySchema.Version);
            w.WriteString("createdUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            w.WriteNumber("folderCount", folderCount);
            w.WriteNumber("itemCount", itemCount);
            w.WriteNumber("coverCount", coverCount);
            w.WriteNumber("tagCount", tagCount);
            w.WriteNumber("facePersonCount", facePersonCount);
            w.WriteBoolean("includesClips", includesClips);
            w.WriteBoolean("includesFaces", includesFaces);
            w.WriteNumber("unpackedBytes", unpackedBytes);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    static void WriteRestorePlan(string file, int folders, int covers, int tags, bool hasFaces, bool hasLikeness) {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) {
            w.WriteStartObject();
            w.WriteNumber("version", 1);
            w.WriteNumber("folderCount", folders);
            w.WriteNumber("coverCount", covers);
            w.WriteNumber("tagCount", tags);
            w.WriteBoolean("hasFaces", hasFaces);
            w.WriteBoolean("hasFaceLikeness", hasLikeness);
            w.WriteEndObject();
        }
        File.WriteAllBytes(file, ms.ToArray());
    }

    static (int Folders, int Covers, int Tags, bool HasFaces, bool HasLikeness) ReadRestorePlan(string file) {
        if (!File.Exists(file)) return (0, 0, 0, false, false);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
        var root = doc.RootElement;
        return (
            GetInt(root, "folderCount", 0),
            GetInt(root, "coverCount", 0),
            GetInt(root, "tagCount", 0),
            GetBool(root, "hasFaces", false),
            GetBool(root, "hasFaceLikeness", false));
    }

    static void WriteStartupNotice(string file, StartupRestoreNotice notice) {
        try {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) {
                w.WriteStartObject();
                w.WriteBoolean("success", notice.Success);
                w.WriteNumber("folderCount", notice.FolderCount);
                w.WriteNumber("coverCount", notice.CoverCount);
                w.WriteNumber("tagCount", notice.TagCount);
                w.WriteString("safetyBackupDir", notice.SafetyBackupDir);
                w.WriteEndObject();
            }
            string part = file + ".part";
            File.WriteAllBytes(part, ms.ToArray());
            File.Move(part, file, overwrite: true);
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    static string CreateSafetyFolder(AppPaths paths, bool full = false) {
        Directory.CreateDirectory(paths.BackupBeforeRestoreDir);
        string stamp = (full ? FullSafetyPrefix : "") + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string dir = Path.Combine(paths.BackupBeforeRestoreDir, stamp);
        for (int n = 2; Directory.Exists(dir); n++)
            dir = Path.Combine(paths.BackupBeforeRestoreDir, stamp + "-" + n.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Keeps the newest few safety copies made before a merge and deletes older ones. The records set aside before a full
    /// restore are the person's whole previous records and are never deleted here: those folders start with
    /// <see cref="FullSafetyPrefix"/>, and an older one without it is told by holding anything besides one library.sqlite.
    /// </summary>
    static void PruneSafetyFolders(AppPaths paths) {
        try {
            if (!Directory.Exists(paths.BackupBeforeRestoreDir)) return;
            static bool MergeSnapshot(DirectoryInfo dir) {
                if (dir.Name.StartsWith(FullSafetyPrefix, StringComparison.OrdinalIgnoreCase)) return false;
                var entries = dir.EnumerateFileSystemInfos().Take(2).ToList();
                return entries.Count == 1 && entries[0] is FileInfo only && string.Equals(only.Name, LibraryEntry, StringComparison.OrdinalIgnoreCase);
            }
            var dirs = new DirectoryInfo(paths.BackupBeforeRestoreDir)
                .EnumerateDirectories()
                .Where(MergeSnapshot)
                .OrderByDescending(d => d.CreationTimeUtc)
                .Skip(MaxSafetyBackupsToKeep)
                .ToList();
            foreach (var old in dirs) DeleteDirectoryQuietly(old.FullName);
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    static void EnsureDiskSpace(string pathOnDrive, long neededBytes) {
        if (neededBytes <= 0) return;
        try {
            string? root = Path.GetPathRoot(Path.GetFullPath(pathOnDrive));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return;
            long free = new DriveInfo(root).AvailableFreeSpace;
            if (free < neededBytes) {
                throw new BackupException(BackupTexts.ErrDiskSpace.Format(
                    root.TrimEnd('\\'), FileTexts.Bytes(neededBytes), FileTexts.Bytes(free)));
            }
        } catch (BackupException) {
            throw;
        } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException or ArgumentException) {
            ErrorLog.Quiet(quiet);
        }
    }

    static BackupException WrapFriendly(Exception ex, string pathHint) {
        if (ex is BackupException b) return b;
        var inner = ex.GetBaseException();
        if (inner is IOException io && io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027)) {
            string drive = (Path.GetPathRoot(Path.GetFullPath(pathHint)) ?? "").TrimEnd('\\');
            long free = 0;
            try { if (drive.Length > 0) free = new DriveInfo(drive + "\\").AvailableFreeSpace; } catch (Exception) { }
            if (drive.Length > 0)
                return new BackupException(BackupTexts.ErrDiskSpace.Format(drive, FileTexts.Bytes(MinBackupHeadroomBytes), FileTexts.Bytes(free)), ex);
        }
        return new BackupException(FriendlyError.Explain(ex), ex);
    }

    static void RetryIo(Action action) {
        for (int attempt = 0; ; attempt++) {
            try { action(); return; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(150); }
            catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(150); }
        }
    }

    static bool IsTempFile(string name) =>
        name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".github-part", StringComparison.OrdinalIgnoreCase);

    static bool IsReparsePoint(string path) {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception) { return false; }
    }

    static long FileSize(string path) {
        try { var info = new FileInfo(path); return info.Exists ? info.Length : 0; }
        catch (Exception) { return 0; }
    }

    static void DeleteFileQuietly(string path) {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); }
    }

    static void DeleteDirectoryQuietly(string path) {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(quiet); }
    }

    static int GetInt(JsonElement obj, string name, int fallback) =>
        obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : fallback;

    static long GetLong(JsonElement obj, string name, long fallback) =>
        obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out long v) ? v : fallback;

    static string GetString(JsonElement obj, string name, string fallback) =>
        obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? fallback : fallback;

    static bool GetBool(JsonElement obj, string name, bool fallback) =>
        obj.TryGetProperty(name, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : fallback;

    static DateTimeOffset ParseCreatedUtc(JsonElement root) {
        if (!root.TryGetProperty("createdUtc", out var p)) return DateTimeOffset.MinValue;
        if (p.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(p.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            return dto;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out long ms))
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        return DateTimeOffset.MinValue;
    }
}
