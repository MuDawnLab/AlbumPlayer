using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32;

namespace AlbumPlayer.Windows;

/// <summary>
/// Adds or removes [Open with Album Player] in File Explorer's right-click menu. - Non-packaged copy (ZIP or setup): writes
/// static verbs only under HKCU (no administrator rights needed), for all supported photo/video extensions
/// (SystemFileAssociations), folders (Directory), and folder background (Directory\Background). It is on from the first
/// start (Settle) unless the person has turned it off in Settings, which is recorded so the next start leaves it off.
/// Turning it off or running --unregister-menu removes every key cleanly. - Packaged (Microsoft Store MSIX) copy: the manifest registers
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
    // Non-packaged copy: 1 or 0 once the person has turned the menu on or off in Settings. No value means never chosen.
    const string ChoiceValue = "ExplorerMenuChoice";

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
        bool done = true;
        if (enabled) done = Register(exe, MenuLabel);
        else Unregister();
        RememberChoice(enabled);
        return done;
    }

    /// <summary>At each start of the non-packaged copy (run off the UI thread): a menu the person never turned off is put
    /// in, and a menu whose program is gone (its folder moved or deleted) is pointed at this copy. A menu that opens
    /// another copy that still exists is left as it is, so two copies side by side don't take it back and forth.</summary>
    public static void Settle(string exe) {
        IoGuard.AssertOffUi();
        if (Packaging.IsPackaged || string.IsNullOrWhiteSpace(exe)) return;
        try {
            // (The folder entry stands for all of them: they are written and removed together.)
            string? pointed = RegisteredExe.Of(Classes + @"Directory\shell\" + VerbName + @"\command");
            if (pointed == null) {
                if (Choice() != 0) Register(exe);
                return;
            }
            if (!RegisteredExe.Same(pointed, exe) && !File.Exists(pointed)) Register(exe);
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException or NotSupportedException) {
            ErrorLog.Quiet(problem);
        }
    }

    // -1 when the person has never turned the menu on or off in Settings.
    static int Choice() {
        using var key = Registry.CurrentUser.OpenSubKey(AppKey);
        return key?.GetValue(ChoiceValue) is int chosen ? chosen : -1;
    }

    static void RememberChoice(bool enabled) {
        try {
            using var key = Registry.CurrentUser.CreateSubKey(AppKey);
            key.SetValue(ChoiceValue, enabled ? 1 : 0, RegistryValueKind.DWord);
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) {
            ErrorLog.Quiet(problem);
        }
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
