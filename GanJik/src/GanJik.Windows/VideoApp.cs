using System.Runtime.InteropServices;
using GanJik.Core;
using Microsoft.Win32;

namespace GanJik.Windows;

/// <summary>
/// Tells Windows, for this person only, that this program opens videos and photos, so it can be picked as the default app.
/// Which app is the default stays the person's choice: Windows lets nobody but them make it. Removing is the other
/// way round. Nothing of another program's entries is changed. (A Store package says the same in its manifest.)
/// </summary>
public static partial class VideoApp {
    public const string RegisterSwitch = "--register-video", UnregisterSwitch = "--unregister-video";
    /// <summary>The name in Windows' list of apps (the key the settings page is opened with).</summary>
    public const string Registered = "PyeongsaengAlbum";
    const string VideoId = "PyeongsaengAlbum.Video", PhotoId = "PyeongsaengAlbum.Photo", Classes = @"Software\Classes\", Capabilities = @"Software\PyeongsaengAlbum\Capabilities";

    static string IdOf(string extension) => FileKinds.VideoExtensions.Contains(extension) ? VideoId : PhotoId;
    static IEnumerable<string> Extensions => FileKinds.VideoExtensions.Concat(FileKinds.PhotoExtensions);

    [LibraryImport("shell32.dll")] private static partial void SHChangeNotify(int what, uint flags, nint a, nint b);

    public static bool Register(string exe) {
        IoGuard.AssertOffUi();
        try {
            string name = PlaceTexts.AppName;
            foreach (string progId in new[] { VideoId, PhotoId }) {
                using (var id = Registry.CurrentUser.CreateSubKey(Classes + progId)) {
                    id.SetValue("", name);
                    id.SetValue("FriendlyTypeName", name);
                    using (var icon = id.CreateSubKey("DefaultIcon")) icon.SetValue("", "\"" + exe + "\",0");
                    using (var open = id.CreateSubKey(@"shell\open")) open.SetValue("FriendlyAppName", name);
                    using (var command = id.CreateSubKey(@"shell\open\command")) command.SetValue("", "\"" + exe + "\" \"%1\"");
                }
            }
            using (var what = Registry.CurrentUser.CreateSubKey(Capabilities)) {
                what.SetValue("ApplicationName", name);
                what.SetValue("ApplicationDescription", name);
                what.SetValue("ApplicationIcon", "\"" + exe + "\",0");
                using var types = what.CreateSubKey("FileAssociations");
                foreach (string extension in Extensions) types.SetValue(extension, IdOf(extension));
            }
            foreach (string extension in Extensions)
                using (var list = Registry.CurrentUser.CreateSubKey(Classes + extension + @"\OpenWithProgids")) list.SetValue(IdOf(extension), Array.Empty<byte>(), RegistryValueKind.None);
            using (var apps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications")) apps.SetValue(Registered, Capabilities);
            SHChangeNotify(0x08000000, 0, 0, 0);
            return true;
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) { ErrorLog.Quiet(problem); return false; }
    }

    public static void Unregister() {
        try {
            using (var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true)) apps?.DeleteValue(Registered, false);
            foreach (string extension in Extensions)
                using (var list = Registry.CurrentUser.OpenSubKey(Classes + extension + @"\OpenWithProgids", writable: true)) list?.DeleteValue(IdOf(extension), false);
            foreach (string progId in new[] { VideoId, PhotoId }) Registry.CurrentUser.DeleteSubKeyTree(Classes + progId, false);
            ExplorerMenu.Unregister();
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\PyeongsaengAlbum", false);
            SHChangeNotify(0x08000000, 0, 0, 0);
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException) { ErrorLog.Quiet(problem); }
    }

    /// <summary>The same for a process that has no screen thread.</summary>
    public static void OpenSettingsNow() => Task.Run(OpenSettings).GetAwaiter().GetResult();

    /// <summary>Windows' page where this program is made the default (one button for every kind at once).</summary>
    public static Task OpenSettings() => Feedback.Open("ms-settings:defaultapps?registeredAppUser=" + Registered);
}
