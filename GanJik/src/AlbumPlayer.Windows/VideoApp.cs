using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32;

namespace AlbumPlayer.Windows;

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

    /// <summary>At each start of the copy from GitHub (run off the UI thread): the program goes into the [Open with] list of
    /// photos and videos, and back into it when the entries open a copy that is gone (its folder moved or deleted) or
    /// miss a kind of file. Entries that open another copy that still exists are left as they are. Nothing is written when
    /// all is there, so Windows is not told to reload its file types at every start. The default app is never changed.</summary>
    public static void Settle(string exe) {
        IoGuard.AssertOffUi();
        if (Packaging.IsPackaged || string.IsNullOrWhiteSpace(exe)) return;
        try {
            string? video = RegisteredExe.Of(Classes + VideoId + @"\shell\open\command");
            if (video != null && !RegisteredExe.Same(video, exe) && File.Exists(video)) return;
            if (video != null && RegisteredExe.Same(video, exe) && AllThere(exe)) return;
            Register(exe);
        } catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException or NotSupportedException) {
            ErrorLog.Quiet(problem);
        }
    }

    // Everything Register writes that the [Open with] list and Windows' list of apps go by.
    static bool AllThere(string exe) {
        string? photo = RegisteredExe.Of(Classes + PhotoId + @"\shell\open\command");
        if (photo == null || !RegisteredExe.Same(photo, exe)) return false;
        using (var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications"))
            if (apps?.GetValue(Registered) is not string where || where != Capabilities) return false;
        foreach (string extension in Extensions) {
            using var list = Registry.CurrentUser.OpenSubKey(Classes + extension + @"\OpenWithProgids");
            if (list == null || !list.GetValueNames().Contains(IdOf(extension))) return false;
        }
        return true;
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
