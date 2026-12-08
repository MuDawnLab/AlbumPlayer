using GanJik.Core;
using static GanJik.Windows.Native;

namespace GanJik.Windows;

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

    /// <summary>
    /// First-run migration for unpackaged builds: renames %LOCALAPPDATA%\PyeongsaengAlbum to %LOCALAPPDATA%\AlbumPlayer
    /// when the new folder does not exist yet. Failures (e.g. locked files) are swallowed so startup continues normally.
    /// </summary>
    public static void MigrateLegacyDataFolder() {
        try {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local)) return;
            string legacyDir = Path.Combine(local, AppInfo.LegacyDataName);
            string newDir = Path.Combine(local, AppInfo.DataName);
            if (!Directory.Exists(newDir) && Directory.Exists(legacyDir))
                Directory.Move(legacyDir, newDir);
        } catch (Exception) { }
    }
}
