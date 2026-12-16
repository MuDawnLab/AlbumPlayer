using System.IO;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// Subtitles drawn into a new video ([Burn subtitles in]): the subtitle file shown in the large view is written down when the new
// file is asked for (it waits with it, also through a restart), and the video's own subtitles are taken out on their own when its
// turn comes; FFmpeg's subtitles filter draws them while the pictures are made again (CutRules/EditRules, BurnRules).
public sealed partial class Catalog {
    string BurnFolder => Path.Combine(paths.Root, "burn");

    // Keep an empty request on a write failure, so the result can report the missing subtitles.
    SubtitleBurn? KeepBurn(SubtitleBurn? burn) {
        if (burn == null || burn.Text.Length == 0) return burn;
        if (burn.Ending is not (".srt" or ".ass" or ".ssa")) return burn with { Text = "", File = "" };
        try {
            Directory.CreateDirectory(BurnFolder);
            string file = Path.Combine(BurnFolder, "burn-" + Guid.NewGuid().ToString("N")[..12] + burn.Ending);
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(output, new UTF8Encoding(false))) writer.Write(burn.Text);
            return burn with { Text = "", File = file };
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            return burn with { Text = "", File = "" };
        }
    }

    // A queued request may contain an external path. Only remove a snapshot created here.
    void LetGoOfBurn(SubtitleBurn? burn) {
        if (closed || burn is not { File.Length: > 0, Stream: < 0, Ending: ".srt" or ".ass" or ".ssa" }) return;
        try {
            string name = Path.GetFileNameWithoutExtension(burn.File);
            if (name.Length != 17 || !name.StartsWith("burn-", StringComparison.Ordinal) || !name.Skip(5).All(char.IsAsciiHexDigit)) return;
            string own = Path.Combine(BurnFolder, name + burn.Ending);
            if (string.Equals(own, burn.File, StringComparison.OrdinalIgnoreCase)) File.Delete(own);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { ErrorLog.Quiet(problem); }
    }

    // The subtitles to draw, as a file: the one shown, or the video's own taken out into the work folder (<paramref name="taken"/>,
    // to go once the video is made). Null: there are none to draw.
    string? BurnFile(string ffmpeg, string source, SubtitleBurn burn, CancellationToken stop, out string taken) {
        taken = "";
        if (burn.Stream < 0) return burn.File.Length > 0 && File.Exists(burn.File) ? burn.File : null;
        try {
            Directory.CreateDirectory(paths.WorkDir);
            taken = Path.Combine(paths.WorkDir, "burn-" + Guid.NewGuid().ToString("N")[..12] + (burn.Styled ? ".ass" : ".srt"));
            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, BurnRules.TakeOutArguments(source, burn.Stream, burn.Styled, taken), CutTimeoutMs, stop, _ => { });
            if (exit == 0 && File.Exists(taken) && new FileInfo(taken).Length > 0) return taken;
            ErrorLog.Note("Taking out subtitles to draw in", LastLines(errors));
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return null;
    }

    static void DeleteTaken(string taken) {
        if (taken.Length == 0) return;
        try { File.Delete(taken); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }
}
