using AlbumPlayer.Core;
using AlbumPlayer.Media.Ai;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Background;

internal sealed record VideoPlan(double? StartSec, double? EndSec, int Scale, VideoUpscaleModel Model,
    VideoUpscaleMethod? ScaleMethod, VideoEraseMethod? EraseMethod, VideoEraseBox[]? Boxes);

internal static class AiProgress {
    internal static BatchTask? RetryTask(this AiRecord item) =>
        item.Operation is AiOperation.Both or AiOperation.HearEnglish &&
        item.Subtitles is { OriginalComplete: true, Target: not null } ? BatchTask.Translate : item.Operation.TaskFor();

    internal static BatchTask? TaskFor(this AiOperation op) => op switch {
        AiOperation.Both or AiOperation.HearEnglish => BatchTask.Both, AiOperation.Listen => BatchTask.Recognise,
        AiOperation.Translate => BatchTask.Translate, AiOperation.Restore => BatchTask.Restore,
        AiOperation.Smooth => BatchTask.Smooth, AiOperation.Summary => BatchTask.Summary,
        AiOperation.Enlarge => BatchTask.Enlarge, AiOperation.Voice => BatchTask.Voice,
        AiOperation.VideoScale => BatchTask.VideoScale,
        AiOperation.Edit or AiOperation.VideoErase => BatchTask.Edit, _ => null
    };
    internal static string Bytes(long done, long total, double seconds) {
        var text = $"{done / 1048576d:N2} / {total / 1048576d:N2} MB";
        if (seconds > 0 && done > 0 && done < total) text += PF(" · 초당 {0:N2} MB · 약 {1:N0}초 남음",
            " · {0:N2} MB/s · about {1:N0}s left", done / 1048576d / seconds, (total - done) * seconds / done);
        return text;
    }
}
