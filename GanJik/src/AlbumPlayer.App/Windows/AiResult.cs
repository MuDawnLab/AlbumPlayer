using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal static class AiResult {
    internal static async Task<string> Open(Window owner, Catalog catalog, AiRecord record, bool folder = false) {
        if (record.Output is not { } output) return P("저장한 결과를 찾지 못했습니다.", "No saved result.");
        try {
            if (!await Task.Run(output.Current)) {
                var pick = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                    Title = P("결과가 바뀌거나 이동했습니다. 옮긴 파일을 고르세요.", "Select the moved result.")
                });
                var path = pick.FirstOrDefault()?.TryGetLocalPath();
                if (path == null || !Path.GetExtension(path).Equals(Path.GetExtension(output.Path), StringComparison.OrdinalIgnoreCase)
                    || await Task.Run(() => AiSource.Read(path)) is not { } moved || moved.Identity != output.Identity ||
                    moved.Stamp != output.Stamp) return P("저장했던 파일인지 확인하지 못했습니다.", "Could not verify the original result.");
                catalog.AiHistory.LinkedOutput(record.Id, moved, moved: true);
                output = moved;
            }
            if (folder) await Feedback.ShowFile(output.Path);
            else if (FileKinds.Of(output.Path) is MediaKind.Photo or MediaKind.Video or MediaKind.Animation) {
                var item = new ViewerItem(output.Path, Path.GetFileName(output.Path), FileKinds.Of(output.Path), output.Stamp.Size);
                ViewerWindows.Open(catalog, [item], 0, owner);
            } else if (Path.GetExtension(output.Path).ToLowerInvariant() is ".srt" or ".txt" or ".vtt" or ".ass" or ".smi" or ".ssa") {
                var contents = await Task.Run(() => {
                    if (new FileInfo(output.Path).Length > 64L * 1024 * 1024) throw new IOException();
                    var bytes = File.ReadAllBytes(output.Path);
                    return FileKinds.Of(output.Path) == MediaKind.Subtitle ? SubtitleFile.Parse(output.Path, bytes)?.Raw :
                        System.Text.Encoding.UTF8.GetString(bytes);
                });
                if (contents == null) throw new IOException();
                new TextResult(Path.GetFileName(output.Path), contents).Show();
            } else if (Path.GetExtension(output.Path).Equals(".flac", StringComparison.OrdinalIgnoreCase))
                await Feedback.Open(output.Path);
            else await Feedback.ShowFile(output.Path);
            return output.Path;
        } catch (Exception) { return P("결과를 열 수 없습니다. 파일 위치를 확인하세요.", "Cannot open this result. Check the file location."); }
    }
    internal static string? RetryProblem(AiRecord item) {
        if (item.Operation is AiOperation.VideoErase or AiOperation.VideoScale &&
            (item.Input == null || item.Video == null || item.Video.StartSec.HasValue != item.Video.EndSec.HasValue))
            return P("영상 편집 조건을 다시 골라 주세요.", "Choose the editing options again.");
        return null;
    }

    sealed class TextResult : AppWindow {
        public TextResult(string file, string text) {
            Title = file;
            SetBaseSize(560, 490, 320, 225);
            Body = new ScrollViewer { Margin = new Thickness(15), Content = new SelectableTextBlock {
                Text = text, FontSize = 15, LineHeight = 24, TextWrapping = TextWrapping.Wrap
            } };
        }
    }
}
