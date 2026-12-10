using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// What a folder window says when a new file was saved from the large view or from the thumbnail column: its name, the
/// folder it went to, and [View], which shows it in File Explorer with the file chosen (the old app's ShowSavedCopy).
/// The large view itself says it in its corner line, where no button can be: nothing covers the video.
/// </summary>
public static class SavedNotice {
    public static Notice For(string file, bool elsewhere) =>
        new((elsewhere ? CoverTexts.FileSavedElsewhere : CoverTexts.FileSaved).Format(PathText.NameOf(file)), PathText.Parent(file), elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
            Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
        };

    /// <summary>Said in the folder window that is in front, when there is one (screen thread).</summary>
    /// <param name="reveal">A folder window that shows the folder it went to chooses the file and brings it into view (the old
    /// app's RevealSavedFile, after [Save as new file]).</param>
    public static void Tell(string file, bool elsewhere, bool reveal = false) {
        FolderWindows.Front?.Notices.Show(For(file, elsewhere));
        if (reveal) foreach (var window in FolderWindows.Open_.ToList()) window.Reveal(file);
    }
}
