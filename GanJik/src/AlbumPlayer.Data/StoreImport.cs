using System.Globalization;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>How bringing over the records of the copy from GitHub went, this start.</summary>
public enum ImportOutcome {
    /// <summary>Nothing to say: done before and told, or there was nothing to bring.</summary>
    Nothing,
    /// <summary>Everything came over (not told yet).</summary>
    Imported,
    /// <summary>The copy from GitHub is running: nothing was copied. Tried again at the next start.</summary>
    OtherRunning,
    /// <summary>Too little room where the Store's copy keeps its records: nothing was copied. Tried again at the next start.</summary>
    NoRoom,
    /// <summary>It stopped part way (a file could not be read or written): what came over stays, and the rest comes at the next start.</summary>
    Stopped,
    /// <summary>The Store's copy has records of its own already (made while bringing over had to wait): the others are left where they are.</summary>
    KeptOwn,
}

/// <summary>The outcome, with the room asked for and the room there was (NoRoom), and the drive ("C:").</summary>
public sealed record ImportResult(ImportOutcome Outcome, long Needed = 0, long Free = -1, string Drive = "");

/// <summary>
/// The Store's copy, at its start: the thumbnails and records somebody made with the copy from GitHub
/// (%LOCALAPPDATA%\AlbumPlayer, or legacy %LOCALAPPDATA%\PyeongsaengAlbum) are copied once into its own place (the
/// package's LocalState), without asking (the old app's StoreImport). From then on each copy keeps its own. The GitHub
/// copy's folder is only read: nothing there is changed, written or deleted, and while it is read that copy is held
/// from running (<c>holdOther</c>). <para>What comes: library.sqlite, cache.sqlite and faces.sqlite, each through
/// SQLite's own copy and looked over afterwards; covers\ (the thumbnails' pictures and their few seconds) and tiles\
/// (the small pictures of the folders); and the three notes tied to those records (face-likeness.txt,
/// clips-waiting.txt, clips-odd-edge.txt). Nothing else: not work\ and what is unfinished there (the file queue's
/// journal is emptied in the copy too, so only the GitHub copy finishes its own file work), not errors*.txt or the
/// notes of the last run, not what is made again by itself (fonts\, shader-cache\, encoder.txt), not the copies kept
/// before an upgrade. A folder or file that is a link (a junction) is not followed.</para> <para>The marker file
/// decides, as in the old app: written when everything has come over, or at once when there is nothing to bring. A run
/// that stops part way leaves none, and the next start goes on (files that came whole are kept). library.sqlite is put
/// in its place last of all, so the Store's copy never opens records that have not all arrived.</para>
/// </summary>
public static class StoreImport {
    public const string MarkerName = "imported-from-github.txt";
    const string StagingName = "importing-from-github";
    const string ImportedKey = "imported_from_github";
    const string MarkNone = "none", MarkPending = "pending", MarkTold = "told", MarkOwn = "own", MarkOwnTold = "own-told";

    static readonly string[] Notes = ["face-likeness.txt", "clips-waiting.txt", "clips-odd-edge.txt"];

    static int done, total;
    static volatile bool busy;

    /// <summary>Files are being copied now (the window that says so is shown while this is true).</summary>
    public static bool Busy => busy;
    /// <summary>How many of how many have come over (files, and each record file as one).</summary>
    public static (int Done, int Total) Progress => (Volatile.Read(ref done), Volatile.Read(ref total));
    /// <summary>What happened at this start (null: not asked, as for the copy from GitHub itself).</summary>
    public static ImportResult? Last { get; private set; }

    /// <summary>
    /// Picks the GitHub edition's records folder to import from: prefers %LOCALAPPDATA%\AlbumPlayer,
    /// falling back to the legacy %LOCALAPPDATA%\PyeongsaengAlbum folder if it holds records.
    /// </summary>
    public static string FindGitHubRoot(string primary, string legacy) =>
        !File.Exists(Path.Combine(primary, "library.sqlite")) && File.Exists(Path.Combine(legacy, "library.sqlite"))
            ? legacy
            : primary;

    /// <summary>
    /// Brings the records over when it is time to. Off the screen thread; takes and lets go of <paramref name="holdOther"/> on this
    /// same thread. Never throws: what went wrong is written down and the outcome says what is left to do.
    /// </summary>
    public static ImportResult Run(string from, string to, Func<IDisposable?> holdOther) {
        IoGuard.AssertOffUi();
        ImportResult result;
        try { result = Bring(Path.GetFullPath(from), Path.GetFullPath(to), holdOther); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException) {
            ErrorLog.Quiet(problem);
            result = new ImportResult(ImportOutcome.Stopped);
        } finally { busy = false; }
        Last = result;
        return result;
    }

    /// <summary>The notice about it was shown: it is not shown again.</summary>
    public static void Told(string to) {
        IoGuard.AssertOffUi();
        string marker = Path.Combine(to, MarkerName);
        try {
            string state = ReadMarker(marker);
            if (state == MarkPending) WriteMarker(marker, MarkTold);
            else if (state == MarkOwn) WriteMarker(marker, MarkOwnTold);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static ImportResult Bring(string from, string to, Func<IDisposable?> holdOther) {
        if (PathText.Same(from, to)) return new ImportResult(ImportOutcome.Nothing);
        string marker = Path.Combine(to, MarkerName);
        string state = ReadMarker(marker);
        if (state == MarkPending) return new ImportResult(ImportOutcome.Imported);
        if (state == MarkOwn) return new ImportResult(ImportOutcome.KeptOwn);
        if (state.Length > 0) return new ImportResult(ImportOutcome.Nothing);

        Directory.CreateDirectory(to);
        // (The old app's check: its own place is never a link that leads somewhere else.)
        if (IsLink(to)) throw new IOException("The Store's records folder is a link: " + to);
        string fromLibrary = Path.Combine(from, "library.sqlite");
        // Nothing there, or a file that is not Album Player's records (looked at by the first bytes of the file only; SQLite never opens
        // the GitHub copy's file): nothing to bring, now or later.
        if (!File.Exists(fromLibrary) || !OursByHeader(fromLibrary)) { WriteMarker(marker, MarkNone); return new ImportResult(ImportOutcome.Nothing); }

        // The Store's copy has records already: brought over before, and stopped just before the marker; or made here while bringing
        // over had to wait (the copy from GitHub was running, or there was no room). Those it made are never mixed with or put aside.
        string library = Path.Combine(to, "library.sqlite");
        bool emptyHere = false;
        if (File.Exists(library)) {
            var (imported, hasRecords) = LookAtOwn(library);
            if (imported) { WriteMarker(marker, MarkPending); return new ImportResult(ImportOutcome.Imported); }
            if (hasRecords) { WriteMarker(marker, MarkOwn); return new ImportResult(ImportOutcome.KeptOwn); }
            emptyHere = true;
        }

        using var hold = holdOther();
        if (hold == null) return new ImportResult(ImportOutcome.OtherRunning);

        // Read only now, with that copy held.
        var plan = Plan(from, to);
        string[] stores = ["cache.sqlite", "faces.sqlite", "library.sqlite"];
        long need = plan.Sum(f => f.Size);
        foreach (string name in stores) {
            // Each record file is written twice for a while: its copy as it is, then SQLite's copy of that.
            long size = SizeOf(Path.Combine(from, name)) + SizeOf(Path.Combine(from, name + "-wal")) + SizeOf(Path.Combine(from, name + "-journal"));
            need += 2 * size;
        }
        string drive = (Path.GetPathRoot(to) ?? "").TrimEnd('\\');
        long free = -1;
        try { free = new DriveInfo(Path.GetPathRoot(to) ?? to).AvailableFreeSpace; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { ErrorLog.Quiet(problem); }
        if (free >= 0 && free < need) return new ImportResult(ImportOutcome.NoRoom, need, free, drive);

        busy = true;
        Volatile.Write(ref done, 0);
        Volatile.Write(ref total, plan.Count + stores.Length);
        // An empty library the Store's copy made while it had to wait goes aside (not deleted) under another name.
        if (emptyHere) PutAside(library);

        // Every thumbnail's picture has to come, or the records are not put in place: a thumbnail would have no picture. A small
        // picture of a folder or a note that can't be copied is only made again.
        bool coversWhole = true;
        foreach (var file in plan) {
            if (!CopyFile(file.From, file.To) && file.Needed) coversWhole = false;
            Interlocked.Increment(ref done);
        }
        if (!coversWhole) return new ImportResult(ImportOutcome.Stopped);

        string staging = Path.Combine(to, StagingName);
        foreach (string name in stores) {
            string source = Path.Combine(from, name);
            bool isLibrary = name == "library.sqlite";
            if (File.Exists(source)) {
                if (isLibrary) CopyRecords(source, Path.Combine(to, name), staging, true);
                else {
                    // The cache and the faces found are made again when they are missing: their copy failing stops nothing.
                    try { CopyRecords(source, Path.Combine(to, name), staging, false); }
                    catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException) { ErrorLog.Quiet(problem); }
                }
            }
            Interlocked.Increment(ref done);
        }
        try { Directory.Delete(staging, true); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        WriteMarker(marker, MarkPending);
        return new ImportResult(ImportOutcome.Imported);
    }

    // Has the Store's copy records of its own (a folder added, an original with a record, a tag, a person)? Or are they the ones brought
    // over, put in place just before a run ended? Opened for writing: it is this copy's own file and nothing else has it open now.
    static (bool Imported, bool HasRecords) LookAtOwn(string library) {
        using var conn = DbWorker.Open(library);
        if (conn.OwnTables() == 0) return (false, false);
        bool Has(string table) => conn.Long("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n", ("$n", table)) > 0;
        if (Has("meta") && conn.Text("SELECT value FROM meta WHERE key=$k", ("$k", ImportedKey)) != null) return (true, true);
        foreach (string table in new[] { "shelf_folder", "item", "tag", "person" })
            if (!Has(table) || conn.Long("SELECT EXISTS(SELECT 1 FROM " + table + ")") != 0) return (false, true);
        return (false, false);
    }

    static void PutAside(string library) {
        string aside = library + ".before-github";
        File.Move(library, aside, overwrite: true);
        foreach (string end in new[] { "-wal", "-shm", "-journal" })
            if (File.Exists(library + end)) File.Delete(library + end);
    }

    sealed record Planned(string From, string To, long Size, bool Needed);

    // What is still to come: every file under covers\ and tiles\ and the three notes, that is not here already in full. Links are not
    // followed. A folder of covers\ that can't be read stops it (a thumbnail would have no picture); one of tiles\ is left out.
    static List<Planned> Plan(string from, string to) {
        var plan = new List<Planned>();
        foreach (string folder in new[] { "covers", "tiles" }) {
            string source = Path.Combine(from, folder);
            if (Directory.Exists(source) && !IsLink(source)) Walk(source, Path.Combine(to, folder), folder == "covers", plan);
        }
        foreach (string note in Notes) {
            var file = new FileInfo(Path.Combine(from, note));
            if (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0)
                plan.Add(new Planned(file.FullName, Path.Combine(to, note), file.Length, false));
        }
        return plan;
    }

    static void Walk(string from, string to, bool needed, List<Planned> plan) {
        var stack = new Stack<(string From, string To)>();
        stack.Push((from, to));
        while (stack.Count > 0) {
            var (source, target) = stack.Pop();
            // What is there already, read once per folder: name and size.
            var here = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(target))
                foreach (var info in new DirectoryInfo(target).EnumerateFiles()) here[info.Name] = info.Length;
            List<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(source).EnumerateFileSystemInfos().ToList(); }
            catch (Exception problem) when (!needed && problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); continue; }
            foreach (var entry in entries) {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo folder) { stack.Push((folder.FullName, Path.Combine(target, folder.Name))); continue; }
                var file = (FileInfo)entry;
                // A part an earlier try left is not a file of the records.
                if (file.Name.EndsWith(".github-part", StringComparison.OrdinalIgnoreCase)) continue;
                if (here.TryGetValue(file.Name, out long size) && size == file.Length) continue;
                plan.Add(new Planned(file.FullName, Path.Combine(target, file.Name), file.Length, needed));
            }
        }
    }

    // A file comes whole or not at all: written under another name, then given its own.
    static bool CopyFile(string from, string to) {
        string part = to + ".github-part";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, part, overwrite: true);
            File.Move(part, to, overwrite: true);
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            try { File.Delete(part); } catch (Exception quiet) when (quiet is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    // One record file. The file is copied as that copy left it, with what its write-ahead file still holds (after a sudden end), into
    // a folder of this copy's own; SQLite opens that and makes its own copy of it under another name; the copy is looked over (the same
    // format and mark, SQLite's check, the same number of rows in every table); and only then does it take its name. The GitHub
    // copy's file is only ever read as bytes: SQLite never opens it, so nothing beside it is made or changed.
    static void CopyRecords(string from, string to, string staging, bool isLibrary) {
        Directory.CreateDirectory(staging);
        string staged = Path.Combine(staging, Path.GetFileName(from));
        string temp = to + ".github-new";
        DeleteSet(staged);
        DeleteSet(temp);
        File.Copy(from, staged);
        foreach (string end in new[] { "-wal", "-journal" })
            if (File.Exists(from + end)) File.Copy(from + end, staged + end);
        try {
            using (var source = DbWorker.Open(staged))
            using (var target = DbWorker.Open(temp)) {
                if (isLibrary && source.OwnTables() > 0 && source.Long("PRAGMA application_id") != LibrarySchema.ApplicationId)
                    throw new InvalidDataException("The records of the copy from GitHub are not Album Player's.");
                source.BackupDatabase(target);
                bool Has(string table) => target.Long("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n", ("$n", table)) > 0;
                bool markAdded = false;
                if (isLibrary) {
                    // One copy finishes its file work, not both: the GitHub copy keeps its journal and finishes it when it runs again.
                    if (Has("job_step")) target.Exec("DELETE FROM job_step");
                    if (Has("job")) target.Exec("DELETE FROM job");
                    if (Has("meta")) {
                        markAdded = target.Text("SELECT value FROM meta WHERE key=$k", ("$k", ImportedKey)) == null;
                        target.Exec("INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                            ("$k", ImportedKey), ("$v", Clock.NowUtc().ToString(CultureInfo.InvariantCulture)));
                    }
                }
                target.Exec("PRAGMA journal_mode=DELETE;");
                LookOver(source, target, isLibrary, markAdded);
            }
            File.Move(temp, to, overwrite: true);
            foreach (string end in new[] { "-wal", "-shm", "-journal" })
                if (File.Exists(to + end)) File.Delete(to + end);
        } finally {
            DeleteSet(staged);
            DeleteSet(temp);
        }
    }

    // The copy is what was copied: the same format number and mark, SQLite finds nothing wrong in it, and every table has as many rows
    // (but the file queue's, emptied on purpose, and the one line in meta that says the records were brought over).
    static void LookOver(SqliteConnection source, SqliteConnection target, bool isLibrary, bool markAdded) {
        if (target.Long("PRAGMA user_version") != source.Long("PRAGMA user_version") || target.Long("PRAGMA application_id") != source.Long("PRAGMA application_id"))
            throw new InvalidDataException("The copy of the records has another format than what was copied.");
        if (target.Text("PRAGMA quick_check") != "ok") throw new InvalidDataException("The copy of the records is damaged.");
        var tables = source.Rows("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'", r => r.GetString(0));
        foreach (string table in tables) {
            if (isLibrary && table is "job" or "job_step") continue;
            string count = "SELECT COUNT(*) FROM \"" + table.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            long more = isLibrary && markAdded && table == "meta" ? 1 : 0;
            if (target.Long(count) != source.Long(count) + more) throw new InvalidDataException("The copy of the records is missing rows of " + table + ".");
        }
    }

    static void DeleteSet(string file) {
        foreach (string end in new[] { "", "-wal", "-shm", "-journal" })
            if (File.Exists(file + end)) File.Delete(file + end);
    }

    static long SizeOf(string file) {
        try { var info = new FileInfo(file); return info.Exists ? info.Length : 0; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return 0; }
    }

    // SQLite's header: "SQLite format 3" and, at byte 68, the mark of the program that made it (big-endian). A file whose write-ahead
    // file still holds something may have its mark only there (the copy ended before it put it in the file): then SQLite's own look,
    // in CopyRecords, decides.
    // (A file that can't be read now throws: it is asked again at the next start.)
    static bool OursByHeader(string library) {
        if (SizeOf(library + "-wal") > 0) return true;
        Span<byte> head = stackalloc byte[72];
        using var stream = new FileStream(library, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) return false;
        if (!head[..15].SequenceEqual("SQLite format 3"u8)) return false;
        return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[68..72]) == LibrarySchema.ApplicationId;
    }

    static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    static string ReadMarker(string marker) {
        try { return File.Exists(marker) ? File.ReadAllText(marker).Trim() : ""; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return ""; }
    }

    static void WriteMarker(string marker, string state) {
        string part = marker + ".part";
        File.WriteAllText(part, state);
        File.Move(part, marker, overwrite: true);
    }
}
