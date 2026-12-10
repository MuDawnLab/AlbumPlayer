using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

/// <summary>
/// One-time migration on first start: copies legacy records from %LOCALAPPDATA%\GanJik into this
/// copy's own folder, and from then on neither knows of the other. The old folder is only read. File work that copy
/// has not finished is not copied: one copy finishes it, not both.
/// </summary>
public static class OldRecords {
    public static void CopyOnce(string root) => CopyOnce(root, Path.Combine(Path.GetDirectoryName(root) ?? "", AppInfo.OldDataName));

    public static void CopyOnce(string root, string old) {
        IoGuard.AssertOffUi();
        string library = Path.Combine(root, "library.sqlite");
        if (File.Exists(library) || !File.Exists(Path.Combine(old, "library.sqlite"))) return;
        Directory.CreateDirectory(root);
        foreach (string folder in new[] { "covers", "tiles" }) {
            string from = Path.Combine(old, folder);
            if (!Directory.Exists(from)) continue;
            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) {
                string to = Path.Combine(root, folder, Path.GetRelativePath(from, file));
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, true);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
            }
        }
        // The library last: while it is not there, the next try copies again.
        try { Copy(Path.Combine(old, "cache.sqlite"), Path.Combine(root, "cache.sqlite"), false); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or SqliteException) { ErrorLog.Quiet(problem); }
        Copy(Path.Combine(old, "library.sqlite"), library, true);
    }

    static void Copy(string from, string to, bool isLibrary) {
        string temp = to + ".new";
        File.Delete(temp);
        using (var source = DbWorker.Open(from, readOnly: true))
        using (var target = DbWorker.Open(temp)) {
            source.BackupDatabase(target);
            if (isLibrary) target.Exec("DELETE FROM job_step; DELETE FROM job;");
            target.Exec("PRAGMA journal_mode=DELETE;");
        }
        File.Move(temp, to, true);
    }
}
