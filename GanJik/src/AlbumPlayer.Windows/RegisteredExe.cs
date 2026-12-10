using Microsoft.Win32;

namespace AlbumPlayer.Windows;

/// <summary>
/// Which program an HKCU command this app wrote opens, so a copy that starts from another folder can tell whether the
/// entries still point at a copy that exists (VideoApp, ExplorerMenu).
/// </summary>
static class RegisteredExe {
    /// <summary>The first quoted part of the default value of an HKCU command key ("\"C:\...\AlbumPlayer.exe\" \"%1\""),
    /// or null when there is no such key or value.</summary>
    public static string? Of(string commandKey) {
        using var cmd = Registry.CurrentUser.OpenSubKey(commandKey);
        if (cmd?.GetValue("") is not string line || line.Length < 2 || line[0] != '"') return null;
        int end = line.IndexOf('"', 1);
        return end > 1 ? line[1..end] : null;
    }

    public static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
