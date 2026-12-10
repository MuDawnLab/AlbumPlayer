using System.Runtime.InteropServices;

namespace AlbumPlayer.Windows;

/// <summary>The one plain Windows message box: for a problem that ends the program, when our own windows may no
/// longer be able to draw.</summary>
public static partial class Dialogs {
    const uint MB_OK = 0, MB_ICONERROR = 0x10, MB_ICONINFORMATION = 0x40, MB_SETFOREGROUND = 0x10000;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);

    public static void Error(string caption, string text) {
        try { MessageBox(0, text, caption, MB_OK | MB_ICONERROR | MB_SETFOREGROUND); } catch (Exception) { }
    }

    /// <summary>The same box as a notice, not an error: for what the program can't open its own windows for (started from inside
    /// the ZIP).</summary>
    public static void Tell(string caption, string text) {
        try { MessageBox(0, text, caption, MB_OK | MB_ICONINFORMATION | MB_SETFOREGROUND); } catch (Exception) { }
    }
}
