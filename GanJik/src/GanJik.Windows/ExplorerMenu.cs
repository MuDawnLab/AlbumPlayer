using System.Runtime.InteropServices;
using GanJik.Core;
using Microsoft.Win32;

namespace GanJik.Windows;

/// <summary>
/// Adds or removes [Open with Album Player] in File Explorer's right-click menu. - Non-packaged (ZIP) copy: writes
/// static verbs only under HKCU (no administrator rights needed), for all supported photo/video extensions
/// (SystemFileAssociations), folders (Directory), and folder background (Directory\Background). Turning it off or
/// running --unregister-menu removes every key cleanly. - Packaged (Microsoft Store MSIX) copy: the manifest registers
/// AlbumPlayerMenu.dll (IExplorerCommand) so the command appears directly on the Windows 11 top-level context menu and
/// is removed automatically on uninstall. Turning it off here writes a small HKCU flag so GetState returns ECS_HIDDEN
/// without touching any file or disk.
/// </summary>
public static partial class ExplorerMenu {
    public const string RegisterSwitch = "--register-menu", UnregisterSwitch = "--unregister-menu";
    const string VerbName = "AlbumPlayer";
    const string Classes = @"Software\Classes\";
    const string AppKey = @"Software\PyeongsaengAlbum";
    const string HiddenValue = "ExplorerMenuHidden";
    const string TitleValue = "ExplorerMenuTitle";

    static IEnumerable<string> Extensions => FileKinds.VideoExtensions.Concat(FileKinds.PhotoExtensions);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int what, uint flags, nint a, nint b);

    /// <summary>The label shown in File Explorer's right-click menu for the current app language.</summary>
    public static string MenuLabel => L.P("앨범 플레이어로 열기", "Open with Album Player");

    /// <summary>True when the File Explorer right-click menu is currently enabled (read-only; writes nothing).</summary>
    public static bool IsEnabled() {
        try {
            if (Packaging.IsPackaged) {
                using var key = Registry.CurrentUser.OpenSubKey(AppKey);
                if (key?.GetValue(HiddenValue) is int hidden) return hidden == 0;
                return true;
            }
            using var dir = Registry.CurrentUser.OpenSubKey(Classes + @"Directory\shell\" + VerbName + @"\command");
            return dir?.GetValue("") is string cmd && !string.IsNullOrWhiteSpace(cmd);
        } catch (Exception) { return Packaging.IsPackaged; }
    }

    /// <summary>Turns the right-click menu on or off for either the Store copy or the ZIP copy. Run off the UI thread.</summary>
    public static bool SetEnabled(bool enabled, string exe) {
        IoGuard.AssertOffUi();
        if (Packaging.IsPackaged) return SetPackagedVisible(enabled, MenuLabel);
        if (enabled) return Register(exe, MenuLabel);
        Unregister();
        return true;
    }

    /// <summary>Shows or hides the MSIX IExplorerCommand verb via HKCU flag (no admin rights).</summary>
    public static bool SetPackagedVisible(bool visible, string? title = null) {
        IoGuard.AssertOffUi();
        try {
            using var key = Registry.CurrentUser.CreateSubKey(AppKey);
            key.SetValue(HiddenValue, visible ? 0 : 1, RegistryValueKind.DWord);
            if (!string.IsNullOrWhiteSpace(title)) key.SetValue(TitleValue, title, RegistryValueKind.String);
            return true;
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    /// <summary>Registers static HKCU right-click menu entries for photos, videos, folders, and folder background (ZIP copy).</summary>
    public static bool Register(string exe, string? label = null) {
        IoGuard.AssertOffUi();
        if (string.IsNullOrWhiteSpace(exe)) return false;
        try {
            string text = string.IsNullOrWhiteSpace(label) ? MenuLabel : label;
            string icon = "\"" + exe + "\",0";
            string openArg1 = "\"" + exe + "\" \"%1\"";
            string openArgV = "\"" + exe + "\" \"%V\"";

            foreach (string ext in Extensions)
                WriteVerb(Classes + @"SystemFileAssociations\" + ext + @"\shell\" + VerbName, text, icon, openArg1);
            WriteVerb(Classes + @"Directory\shell\" + VerbName, text, icon, openArg1);
            WriteVerb(Classes + @"Directory\Background\shell\" + VerbName, text, icon, openArgV);

            SHChangeNotify(0x08000000, 0, 0, 0);
            return true;
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    /// <summary>Removes every HKCU right-click menu entry written by this app.</summary>
    public static void Unregister() {
        try {
            foreach (string ext in Extensions)
                Registry.CurrentUser.DeleteSubKeyTree(Classes + @"SystemFileAssociations\" + ext + @"\shell\" + VerbName, false);
            Registry.CurrentUser.DeleteSubKeyTree(Classes + @"Directory\shell\" + VerbName, false);
            Registry.CurrentUser.DeleteSubKeyTree(Classes + @"Directory\Background\shell\" + VerbName, false);
            using (var key = Registry.CurrentUser.OpenSubKey(AppKey, writable: true)) {
                key?.DeleteValue(HiddenValue, false);
                key?.DeleteValue(TitleValue, false);
            }
            SHChangeNotify(0x08000000, 0, 0, 0);
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) {
            ErrorLog.Quiet(problem);
        }
    }

    static void WriteVerb(string subKey, string label, string icon, string command) {
        using var verb = Registry.CurrentUser.CreateSubKey(subKey);
        verb.SetValue("", label);
        verb.SetValue("Icon", icon);
        using var cmd = verb.CreateSubKey("command");
        cmd.SetValue("", command);
    }
}
