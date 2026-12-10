using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// The copy from GitHub, started from inside the ZIP (File Explorer takes out only the exe, into a folder of its own) or with
/// AlbumPlayer.exe taken out alone (the old app's AllUnpacked, UI.cs 175-195). The files beside it are then missing. Without
/// them nothing can be shown at all: the window is drawn by SkiaSharp, HarfBuzz and ANGLE (libSkiaSharp.dll, libHarfBuzzSharp.dll,
/// av_libglesv2.dll), the records are SQLite (e_sqlite3.dll) and the large view is libmpv (libmpv-2.dll). So, unlike the old app,
/// which could still play videos in the Windows player, there is no [Open it anyway]: a box says how to unpack it, and the
/// program ends. (Without tools\ or ai\ alone it starts: what needs them says so where it is used.)
/// The language is the one Windows is in: the language chosen in the app is in the records, which can't be read without SQLite.
/// </summary>
public static class Unpacked {
    static readonly string[] Needed = ["libSkiaSharp.dll", "libHarfBuzzSharp.dll", "av_libglesv2.dll", "e_sqlite3.dll", "libmpv-2.dll"];

    /// <summary>Are the files it can't start without beside the program? Five looks at the program's own folder.</summary>
    public static bool AllThere() {
        try {
            string folder = AppContext.BaseDirectory;
            foreach (string name in Needed) if (!File.Exists(Path.Combine(folder, name))) return false;
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    /// <summary>The box that says how to unpack it (a notice box, not an error).</summary>
    public static void Tell() {
        L.Use(L.WindowsLanguage());
        Dialogs.Tell(L.P("압축을 전부 풀어 주세요", "Please unpack the whole ZIP first"), L.P(
            "앨범 플레이어에 필요한 파일이 옆에 없어요. 압축 파일 안에서 바로 켰거나, AlbumPlayer.exe만 따로 꺼내서 켠 것 같아요.\n\n" +
            "받은 ZIP 파일을 오른쪽 클릭해서 압축을 전부 푼 다음, 풀린 폴더에서 AlbumPlayer.exe를 다시 켜 주세요. " +
            "바탕 화면에서 바로 켜고 싶으면 AlbumPlayer.exe는 그 폴더에 그대로 두고 바로 가기를 만들어 주세요.",
            "Some files Album Player needs are not next to it. It looks like it was started from inside the ZIP file, or AlbumPlayer.exe was taken out on its own.\n\n" +
            "Right-click the ZIP file you downloaded, unpack all of it, and start AlbumPlayer.exe again from the folder that comes out. " +
            "To start it from the desktop, leave AlbumPlayer.exe in that folder and make a shortcut."));
    }
}
