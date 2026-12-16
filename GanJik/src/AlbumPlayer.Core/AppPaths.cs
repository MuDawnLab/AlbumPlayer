using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// Where GanJik keeps its own files. One root folder:
///   library.sqlite   what cannot be made again: added folders, covers, tags, changed settings, the file-work journal
///   cache.sqlite     what can: file lists of added folders, the index of tile pictures, similar-photo fingerprints
///   covers\ab\id\    cover-N.jpg (long side at most 2400), clip-N.mp4 (a few seconds from the cover's scene),
///                    full-N.jpg (the same cut at the original's own size, only when the settings ask for it)
///   tiles\ab\hash.jpg tile pictures of files that have no cover
///   faces.sqlite     only for who looked for faces: what was found about them (see FaceStore); face-likeness.txt: how alike
///                    two faces must be
///   work\            files being made (renamed into place when done)
///   errors.txt
/// The root is the package's own place for the Store build, %LOCALAPPDATA%\AlbumPlayer without a package, and
/// whatever --data says in the tests. Building these paths touches no disk.
/// </summary>
public sealed class AppPaths {
    public string Root { get; }
    public AppPaths(string root) { Root = Path.GetFullPath(root); }

    public string LibraryDb => Path.Combine(Root, "library.sqlite");
    public string CacheDb => Path.Combine(Root, "cache.sqlite");
    public string FacesDb => Path.Combine(Root, "faces.sqlite");
    public string FaceLikenessFile => Path.Combine(Root, "face-likeness.txt");
    /// <summary>How long each drive kept the large view waiting (<see cref="DriveWaits"/>): written when the program closes.</summary>
    public string DriveWaitsFile => Path.Combine(Root, "drive-waits.txt");
    /// <summary>What a scene last took the graphics card while a video played (<see cref="DrawJitter"/>): written when the program closes.</summary>
    public string DrawJitterFile => Path.Combine(Root, "draw-jitter.txt");
    /// <summary>What [내 컴퓨터에서 재 보기] measured (<see cref="DrawPower"/>): written when it is measured.</summary>
    public string DrawPowerFile => Path.Combine(Root, "draw-power.txt");
    /// <summary>What helped each kind of 4K video, and each file, on this computer (<see cref="PlayKinds"/>).</summary>
    public string PlayKindsFile => Path.Combine(Root, "play-kinds.txt");
    /// <summary>The copies to play 4K videos from (<see cref="PlayCopies"/>).</summary>
    public string PlayCopiesDir => Path.Combine(Root, "playcopies");
    /// <summary>The programs lowered for a video (GiveWay), put back at the next start when this run could not.</summary>
    public string GiveWayFile => Path.Combine(Root, "give-way.txt");
    /// <summary>The subtitle files this program made, known by what is in them.</summary>
    public string SubtitlesMadeFile => Path.Combine(Root, "subtitles-made.txt");
    public string CoversDir => Path.Combine(Root, "covers");
    public string TilesDir => Path.Combine(Root, "tiles");
    public string WorkDir => Path.Combine(Root, "work");
    /// <summary>Safety snapshots kept before restoring a backup, one timestamped subfolder per restore.</summary>
    public string BackupBeforeRestoreDir => Path.Combine(Root, "backup-before-restore");
    /// <summary>Staging directory for a full restore that is swapped in atomically on the next startup.</summary>
    public string RestoreStagingDir => Path.Combine(Root, "restore-staging");
    /// <summary>One-time startup notice written when a staged full restore finishes or rolls back.</summary>
    public string RestoreNoticeFile => Path.Combine(Root, "restore-notice.json");
    /// <summary>Optional local AI models downloaded by the user on demand (Real-ESRGAN, LaMa ONNX).</summary>
    public string ModelsDir => Path.Combine(Root, "models");
    public string RealEsrganDir => Path.Combine(ModelsDir, "realesrgan");
    public string LamaDir => Path.Combine(ModelsDir, "lama");
    public string ErrorsFile => Path.Combine(Root, "errors.txt");
    /// <summary>DPAPI-encrypted AI API key (legacy single-file path, kept for Gemini backward compatibility).</summary>
    public string AiKeyFile => Path.Combine(Root, "ai-key.bin");
    /// <summary>DPAPI-encrypted ChatGPT OAuth tokens and client registration (Sign in with ChatGPT).</summary>
    public string ChatGptOAuthFile => Path.Combine(Root, "chatgpt-oauth.bin");
    /// <summary>Stable random host ID sent as ext_agent_host_id during ChatGPT OAuth (non-secret).</summary>
    public string ChatGptHostIdFile => Path.Combine(Root, "chatgpt-host-id.txt");
    /// <summary>Per-provider DPAPI-encrypted AI API key file so multiple providers can be stored side-by-side.</summary>
    public string AiKeyFileFor(string provider) => provider switch {
        AppSettings.AiGemini => Path.Combine(Root, "ai-key-gemini.bin"),
        AppSettings.AiOpenAi => Path.Combine(Root, "ai-key-openai.bin"),
        AppSettings.AiAnthropic => Path.Combine(Root, "ai-key-anthropic.bin"),
        AppSettings.AiDeepSeek => Path.Combine(Root, "ai-key-deepseek.bin"),
        AppSettings.AiGrok => Path.Combine(Root, "ai-key-grok.bin"),
        AppSettings.AiOpenRouter => Path.Combine(Root, "ai-key-openrouter.bin"),
        AppSettings.AiCustom => Path.Combine(Root, "ai-key-custom.bin"),
        _ => AiKeyFile,
    };
    /// <summary>DPAPI-encrypted speech-to-text API key for Groq (kept as stt-key.bin for backward compatibility).</summary>
    public string SttKeyFile => Path.Combine(Root, "stt-key.bin");

    /// <summary>Per-provider DPAPI-encrypted speech-to-text key file so multiple providers can be stored side-by-side.</summary>
    public string SttKeyFileFor(string provider) => provider switch {
        AppSettings.SttDeepgram => Path.Combine(Root, "stt-key-deepgram.bin"),
        AppSettings.SttOpenAi => Path.Combine(Root, "stt-key-openai.bin"),
        AppSettings.SttCustom => Path.Combine(Root, "stt-key-custom.bin"),
        _ => SttKeyFile,
    };

    /// <summary>Per-provider DPAPI-encrypted key file for optional photo/video AI editing APIs.</summary>
    public string ImageEditKeyFileFor(string provider) => provider switch {
        AppSettings.ImgEditFal => Path.Combine(Root, "ai-key-fal.bin"),
        AppSettings.ImgEditReplicate => Path.Combine(Root, "ai-key-replicate.bin"),
        _ => AiKeyFileFor(provider),
    };

    /// <summary>The folder of one cover: covers\ab\id (ab = the low byte of the id, so no folder grows huge).</summary>
    public string CoverFolder(long coverId) =>
        Path.Combine(CoversDir, (coverId & 0xFF).ToString("x2", CultureInfo.InvariantCulture), coverId.ToString(CultureInfo.InvariantCulture));

    /// <summary>A changed cover is written as a new revision beside the old one; the record then points at the new one.</summary>
    public string CoverFile(long coverId, int revision) =>
        Path.Combine(CoverFolder(coverId), "cover-" + revision.ToString(CultureInfo.InvariantCulture) + ".jpg");

    public string ClipFile(long coverId, int revision) =>
        Path.Combine(CoverFolder(coverId), "clip-" + revision.ToString(CultureInfo.InvariantCulture) + ".mp4");

    /// <summary>The cover's picture at the original's own size, kept beside it when the settings ask for it. Whether a cover
    /// has one is told by the file being there: the records say nothing of it.</summary>
    public string FullFile(long coverId, int revision) =>
        Path.Combine(CoverFolder(coverId), FullStem + revision.ToString(CultureInfo.InvariantCulture) + ".jpg");

    public const string FullStem = "full-";

    /// <summary>The revision in the name of such a file ("full-3.jpg": 3); -1 for any other name. Touches no disk.</summary>
    public static int FullRevision(string file) {
        string name = Path.GetFileName(file);
        if (!name.StartsWith(FullStem, StringComparison.Ordinal) || !name.EndsWith(".jpg", StringComparison.Ordinal)) return -1;
        string number = name[FullStem.Length..^4];
        if (number.Length == 0 || number.Length > 9 || !number.All(char.IsAsciiDigit)) return -1;
        return int.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// <summary>Is this the file of a cover's picture at the original's size: "full-N.jpg", in a cover's own folder (id a
    /// number, under the two letters of its low byte, under the covers folder)? Asked before one is deleted; touches no disk.</summary>
    public bool IsFullFile(string file) {
        if (FullRevision(file) < 0) return false;
        string? folder = Path.GetDirectoryName(Path.GetFullPath(file));
        string id = Path.GetFileName(folder ?? "");
        if (id.Length == 0 || id.Length > 18 || !id.All(char.IsAsciiDigit) || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long coverId)) return false;
        return string.Equals(folder, CoverFolder(coverId), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>tiles\ab\hash.jpg from the tile's key (hex).</summary>
    public string TileFile(string keyHex) => Path.Combine(TilesDir, keyHex[..2], keyHex + ".jpg");

    public static string DefaultRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.DataName);

    public static string LegacyRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.LegacyDataName);
}
