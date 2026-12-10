using AlbumPlayer.Core;
using static AlbumPlayer.Windows.Native;

namespace AlbumPlayer.Windows;

/// <summary>
/// Whether this copy runs from a Store package, and where its records go. Store package the package's own place
/// (LocalState), chosen directly. It is not left to Windows to redirect %LOCALAPPDATA%\GanJik: where files already
/// exist there, Windows changes them in place instead. So removing the Store app removes its covers and tags with it
/// Unpackaged builds use %LOCALAPPDATA%\AlbumPlayer (or --data for tests). None of this touches the disk.
/// </summary>
public static class Packaging {
    const int Ok = 0, BufferTooSmall = 122;

    public static readonly bool IsPackaged = HasPackage();

    static unsafe bool HasPackage() {
        // Only a clear "yes" counts (0, or 122 = "your buffer is too small for the name"). 15700 means no package;
        // anything else unexpected is treated as not packaged.
        try {
            uint length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            return result == Ok || result == BufferTooSmall;
        } catch (Exception) { return false; }
    }

    /// <summary>The package family name ("Namsan.GanJik_abc123"), or null without a package.</summary>
    public static unsafe string? FamilyName() {
        try {
            uint length = 0;
            if (GetCurrentPackageFamilyName(ref length, null) != BufferTooSmall || length == 0) return null;
            char* name = stackalloc char[(int)length];
            return GetCurrentPackageFamilyName(ref length, name) == Ok ? new string(name) : null;
        } catch (Exception) { return null; }
    }

    /// <summary>Where the records go for this run.</summary>
    public static string DataRoot(string? asked) {
        if (!string.IsNullOrWhiteSpace(asked)) return Path.GetFullPath(asked);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string? family = IsPackaged ? FamilyName() : null;
        // The same folder ApplicationData.Current.LocalFolder names, built without starting the Windows runtime.
        return family != null ? Path.Combine(local, "Packages", family, "LocalState") : Path.Combine(local, AppInfo.DataName);
    }

    /// <summary>How moving the records from the previous folder name went.</summary>
    public enum LegacyMove {
        /// <summary>Nothing to move: the records are in the new folder already, or there were none in the old one.</summary>
        Nothing,
        /// <summary>The records were moved into the new folder.</summary>
        Moved,
        /// <summary>A copy of the previous version is running on the old folder: nothing was moved.</summary>
        OldRunning,
        /// <summary>The move failed every time it was tried. Nothing new may be made in the new folder this run.</summary>
        Failed,
    }

    const string SetAsideName = "before-move-from-" + AppInfo.LegacyDataName;

    /// <summary>
    /// First-run migration for unpackaged builds: moves the records in %LOCALAPPDATA%\PyeongsaengAlbum to %LOCALAPPDATA%\AlbumPlayer.
    /// Whether that is still to do is decided by the record file itself (library.sqlite missing in the new folder and present in the
    /// old one), not by whether the new folder exists: the error log, for one, may have made it already. A copy of the previous
    /// version that still runs on the old folder holds its "only one copy" lock; while it does nothing is moved. The move is tried
    /// a few times, and library.sqlite goes last, so a move that stops part way is picked up again at the next start.
    /// <paramref name="problem"/> is the last error when the outcome is <see cref="LegacyMove.Failed"/>.
    /// </summary>
    public static LegacyMove MigrateLegacyDataFolder(out string? problem) {
        problem = null;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) return LegacyMove.Nothing;
        string legacyDir = Path.Combine(local, AppInfo.LegacyDataName);
        string newDir = Path.Combine(local, AppInfo.DataName);
        if (!StillToMove(legacyDir, newDir)) return LegacyMove.Nothing;

        // The previous version names its lock after the old folder (the same naming as now). Held here for the whole move, so
        // that copy can not start meanwhile either. Let go on this same thread.
        using var other = SingleInstance.HoldOther(legacyDir);
        if (other == null) return LegacyMove.OldRunning;

        const int Attempts = 5;
        for (int attempt = 1; attempt <= Attempts; attempt++) {
            try {
                MoveRecords(legacyDir, newDir);
                if (!StillToMove(legacyDir, newDir)) return LegacyMove.Moved;
                problem = "library.sqlite is still in " + legacyDir;
            } catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) {
                problem = failure.Message;
                ErrorLog.Quiet(failure);
            }
            if (attempt < Attempts) Thread.Sleep(400 * attempt);
        }
        return LegacyMove.Failed;
    }

    static bool StillToMove(string legacyDir, string newDir) =>
        !File.Exists(Path.Combine(newDir, "library.sqlite")) && File.Exists(Path.Combine(legacyDir, "library.sqlite"));

    /// <summary>
    /// The whole folder is renamed when the new one is not there. When it is (an error log, a move that stopped part way), each entry
    /// of the old folder is moved in on its own; an entry of the same name already in the new folder is set aside under
    /// <see cref="SetAsideName"/>, never deleted. library.sqlite comes last, after its -wal and -shm files.
    /// </summary>
    static void MoveRecords(string legacyDir, string newDir) {
        if (!Directory.Exists(newDir)) {
            Directory.Move(legacyDir, newDir);
            return;
        }
        string library = Path.Combine(legacyDir, "library.sqlite");
        var entries = new DirectoryInfo(legacyDir).EnumerateFileSystemInfos()
            .Where(entry => !PathText.Same(entry.FullName, library))
            .Select(entry => entry.FullName).ToList();
        entries.Add(library);
        foreach (string from in entries) {
            string name = Path.GetFileName(from);
            string to = Path.Combine(newDir, name);
            if (File.Exists(to) || Directory.Exists(to)) {
                string aside = Path.Combine(newDir, SetAsideName);
                Directory.CreateDirectory(aside);
                string target = Path.Combine(aside, name);
                for (int n = 2; File.Exists(target) || Directory.Exists(target); n++) target = Path.Combine(aside, name + "." + n);
                if (Directory.Exists(to)) Directory.Move(to, target); else File.Move(to, target);
            }
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
        }
        // The old folder is left alone when anything is still in it.
        try { if (!Directory.EnumerateFileSystemEntries(legacyDir).Any()) Directory.Delete(legacyDir); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(failure); }
    }
}
