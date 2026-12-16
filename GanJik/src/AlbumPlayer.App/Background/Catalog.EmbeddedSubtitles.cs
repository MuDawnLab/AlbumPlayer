using System.IO;
using System.Text.Json;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Background;

internal sealed record EmbeddedTrack(AiSource Video, int Index, string Label, bool Picture);

public sealed partial class Catalog {
    async Task<T> ReadTrack<T>(string video, Func<T> read, CancellationToken stop) {
        while (files?.Running == true && !closed) await Task.Delay(250, stop).ConfigureAwait(false);
        if (closed) throw new OperationCanceledException();
        return await Disk.Run(video, WorkRank.Behind, read, stop).ConfigureAwait(false);
    }

    internal Task<EmbeddedTrack[]> Tracks(string video, CancellationToken stop) => ReadTrack(video, () => {
        if (FfprobePath == null || AiSource.Read(video) is not { } input) throw new IOException();
        var probe = Ffmpeg.Run(FfprobePath, "-v error -protocol_whitelist file -select_streams s -show_entries stream=index,codec_name:stream_tags=language,title -of json "
            + Ffmpeg.Quote(video), stop: stop, idle: true);
        if (probe.ExitCode != 0) throw new IOException();
        using var json = JsonDocument.Parse(probe.Output);
        var tracks = new List<EmbeddedTrack>();
        foreach (var stream in json.RootElement.GetProperty("streams").EnumerateArray()) {
            string codec = stream.TryGetProperty("codec_name", out var value) ? value.GetString() ?? "" : "";
            string Tag(string name) => stream.TryGetProperty("tags", out var tags) && tags.TryGetProperty(name, out var field) ? field.GetString() ?? "" : "";
            string label = string.Join(" · ", new[] { (tracks.Count + 1).ToString(), Tag("language"), Tag("title"), codec }.Where(x => x.Length != 0));
            tracks.Add(new(input, stream.GetProperty("index").GetInt32(), label, BurnRules.Pictured(codec)));
        }
        return tracks.ToArray();
    }, stop);

    internal Task<SubtitleFile> ExtractTrack(EmbeddedTrack track, CancellationToken stop) => ReadTrack(track.Video.Path, () => {
        if (track.Picture || FfmpegPath == null || !track.Video.Current()) throw new IOException();
        var video = track.Video.Path;
        var result = Ffmpeg.Run(FfmpegPath, $"-nostdin -v error -protocol_whitelist file -i {Ffmpeg.Quote(video)} -map 0:{track.Index} -c:s srt -f srt pipe:1",
            int.MaxValue, stop, idle: true);
        if (result.ExitCode != 0 || !track.Video.Current()) throw new IOException();
        string candidate = Path.ChangeExtension(video, ".srt");
        for (int n = 1; File.Exists(candidate); n++) {
            stop.ThrowIfCancellationRequested();
            candidate = Path.Combine(Path.GetDirectoryName(video)!, Path.GetFileNameWithoutExtension(video) + $" ({n}).srt");
        }
        var file = SubtitleFile.Parse(candidate, result.Output, 0);
        if (file == null || file.Cues.Count == 0) throw new IOException();
        file.Extracted = true;
        return file;
    }, stop);
}
