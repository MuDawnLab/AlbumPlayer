using System.IO;
using Avalonia.Platform;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Background;

/// <summary>
/// What the large view needs on disk, got ready behind after the first folder is on screen (never on the screen
/// thread): GanJik's fonts as files (mpv draws its text and the subtitles with them, and it reads font files, not
/// the copies inside the program), and the player's library loaded ahead (125 MB: reading it is the slow part of
/// opening the very first video).
/// </summary>
public static class ViewerSetup {
    static readonly string[] FontFiles = ["Pretendard-Regular.otf", "Pretendard-Medium.otf", "Pretendard-SemiBold.otf", "Pretendard-Bold.otf"];
    static volatile bool fontsReady;

    /// <summary>The folder the font files are put in. Known at once; the files are there once <see cref="FontsReady"/>.</summary>
    public static string FontsFolder(AppPaths paths) => Path.Combine(paths.Root, "fonts");
    public static bool FontsReady => fontsReady;

    public static string ShaderCacheFolder(AppPaths paths) => Path.Combine(paths.Root, "shader-cache");

    /// <summary>The one folder newly made files go to when "all in one folder" is chosen, or the place asked for can't be
    /// written to: the user-chosen folder, or the default folder.</summary>
    public static string NewFilesFolder() => NewFilesFolderForChecks ??
        (AppState.Settings.Get(AppSettings.NewFilesFolder) is { Length: > 0 } chosen ? chosen : FirstNewFilesFolder());

    /// <summary>"Album Player edits" in the person's Pictures: where new files gather until another folder is chosen, and
    /// where they go when the chosen one can't be written to (it is gone, or its drive is not plugged in).</summary>
    public static string FirstNewFilesFolder() => NewFilesFolderForChecks ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), L.P("앨범 플레이어 편집", "Album Player edits"));

    /// <summary>Where a new file is tried, in this order: the place asked for, the one folder, the first folder.</summary>
    public static string[] NewFilePlaces(string wanted) {
        var places = new List<string> { wanted };
        foreach (string other in new[] { NewFilesFolder(), FirstNewFilesFolder() })
            if (!places.Any(p => PathText.Same(p, other))) places.Add(other);
        return places.ToArray();
    }

    /// <summary>For the checks: where newly made files go instead (nothing of a check is left in the person's Pictures).</summary>
    internal static string? NewFilesFolderForChecks { get; set; }

    public static Task Begin(AppPaths paths) => Task.Run(() => {
        try { PutFonts(paths); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        try { MpvLibrary.EnsureLoaded(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        // Copies of subtitles handed to the player by a run that ended badly are not left lying about.
        try {
            if (Directory.Exists(paths.WorkDir))
                foreach (string file in Directory.EnumerateFiles(paths.WorkDir, "moving-*"))
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1)) File.Delete(file);
            string old = Path.Combine(paths.WorkDir, "subtitles");
            if (Directory.Exists(old))
                foreach (string file in Directory.EnumerateFiles(old))
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1)) File.Delete(file);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        // What a cut that was being written when the program ended suddenly left behind.
        CutJournal.Settle(CutJournal.FileIn(paths));
    });

    static readonly Lock fontsGate = new();
    static volatile bool playerFontsReady;

    /// <summary>
    /// The four font files the player draws with are there. A large view opened before <see cref="Begin"/> has got to them (a
    /// video opened from File Explorer, or within a moment of the program starting) has its player's worker call this
    /// before the player is made: the old app had its fonts beside the program, so they were always there. After the very
    /// first run the files are there already and this only looks at them.
    /// </summary>
    public static void PutPlayerFonts(AppPaths paths) {
        if (playerFontsReady) return;
        IoGuard.AssertOffUi();
        lock (fontsGate) {
            if (playerFontsReady) return;
            string folder = FontsFolder(paths);
            Directory.CreateDirectory(folder);
            foreach (string name in FontFiles) {
                string file = Path.Combine(folder, name);
                using var source = AssetLoader.Open(new Uri("avares://AlbumPlayer/Assets/Fonts/" + name));
                if (File.Exists(file) && new FileInfo(file).Length == source.Length) continue;
                using var target = File.Create(file);
                source.CopyTo(target);
            }
            playerFontsReady = true;
        }
    }

    /// <summary>For the checks: the same once more, as if it had never been done.</summary>
    internal static void PutPlayerFontsForChecks(AppPaths paths) { playerFontsReady = false; PutPlayerFonts(paths); }

    /// <summary>Makes sure the fonts are there (the checks call this themselves; the app does it in <see cref="Begin"/>).</summary>
    public static void PutFonts(AppPaths paths) {
        IoGuard.AssertOffUi();
        PutPlayerFonts(paths);
        string folder = FontsFolder(paths);
        // The fonts that are only for the text of moving pictures: in a folder of their own, which the player does not read.
        string text = Path.Combine(folder, AlbumPlayer.Media.TextFonts.Folder);
        Directory.CreateDirectory(text);
        foreach (var (id, name, _) in AlbumPlayer.Media.TextFonts.Bundled) {
            if (id.Length == 0) continue;
            string file = Path.Combine(text, name);
            using var source = AssetLoader.Open(new Uri("avares://AlbumPlayer/Assets/TextFonts/" + name));
            if (File.Exists(file) && new FileInfo(file).Length == source.Length) continue;
            using var target = File.Create(file);
            source.CopyTo(target);
        }
        fontsReady = true;
    }
}
