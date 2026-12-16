using System.IO;
using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Background;

public sealed partial class Catalog {
    readonly SemaphoreSlim selectionFiles = new(1);
    string SelectionFile(string path, string suffix) {
        var file = new FileInfo(path);
        string key = FileIdentity.Of(path) is { FileId: not 0, Links: 1 } stamp && FileIdentity.IdsTrusted(path)
            ? FormattableString.Invariant($"{stamp.VolumeSerial}:{stamp.FileId}:{stamp.Size}:{stamp.ModifiedFt}")
            : FormattableString.Invariant($"{path.ToUpperInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");
        return Path.Combine(Paths.Root, "selections", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + suffix);
    }

    async Task WriteSelection(string path, string suffix, IEnumerable<string>? lines) {
        await selectionFiles.WaitAsync().ConfigureAwait(false);
        try {
            string file = SelectionFile(path, suffix);
            if (lines == null) {
                // Clearing a crop before the first selection was saved needs no directory.
                try { File.Delete(file); }
                catch (DirectoryNotFoundException) { }
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file + ".tmp", lines);
            File.Move(file + ".tmp", file, true);
        } finally { selectionFiles.Release(); }
    }

    public void SaveLocalCrop(string path, DrawnArea? crop) => _ = Task.Run(async () => {
        try {
            var r = crop?.Fraction ?? default;
            await WriteSelection(path, ".edges", crop == null ? null :
                [FormattableString.Invariant($"{r.X} {r.Y} {r.Width} {r.Height} {crop.Turn}")]);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    });

    public Task<(DrawnArea? Crop, List<VideoMark> Marks)> ReadSelection(string path) => Task.Run(async () => {
        DrawnArea? box = null;
        List<VideoMark> marks = [];
        await selectionFiles.WaitAsync().ConfigureAwait(false);
        try {
            string crop = SelectionFile(path, ".edges"), gaps = Path.ChangeExtension(crop, ".marks");
            static double[] Values(string line) => line.Trim().Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (File.Exists(crop) && Values(File.ReadAllText(crop)) is [var x, var y, var w, var h, var tilt] &&
                w > 0 && h > 0 && double.IsFinite(x + y + w + h + tilt)) box = new(new RectD(x, y, w, h), tilt);
            if (File.Exists(gaps)) foreach (var line in File.ReadLines(gaps))
                if (Values(line) is [var kind, var from, var to] && from >= 0 && to >= from && double.IsFinite(to))
                    marks.Add(new((VideoMarkKind)kind, from, to));
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { selectionFiles.Release(); }
        return (box, marks);
    });

    public Task<List<VideoMark>?> FindGaps(string path, bool sound, double duration) {
        var settings = AppState.Settings;
        var title = ControlsList.GapText.Now;
        var job = Jobs.Start(JobKind2.Make, title + " · " + Path.GetFileName(path), doing: title);
        var entry = Line.Add(job, true, title, () => path);
        return Task.Run<List<VideoMark>?>(async () => {
            try {
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                using var scope = turn.Tools();
                var marks = VideoAnalysis.Scan(path, sound, duration, settings, job.Stop, Path.GetDirectoryName(FfmpegPath));
                await WriteSelection(path, ".marks", marks.Select(m => FormattableString.Invariant($"{(int)m.Kind} {m.Start} {m.End}")));
                job.Done();
                return marks;
            } catch (OperationCanceledException) { job.Cancelled(); }
            catch (Exception problem) { ErrorLog.Quiet(problem); job.Failed(problem.Message); }
            finally { Line.Leave(entry); }
            return null;
        });
    }
}
