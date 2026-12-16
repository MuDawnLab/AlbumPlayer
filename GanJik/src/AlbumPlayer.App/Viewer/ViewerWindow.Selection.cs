using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

public sealed partial class ViewerWindow {
    SelectionWindow? timesWindow;
    internal SelectionWindow? TimesForChecks => timesWindow;
    internal BoxSizeWindow? BoxSizeForChecks => boxSize;
    string? selectionPath;
    int pendingRead;

    async void ReadSelection(ViewerStatus status) {
        if (status.Item is not { } item || status.CoverView || !status.Showing || !status.AreaAvailable) {
            if (selectionPath != null && (selectionPath != status.Item?.Path || status.CoverView)) { selectionPath = null; pendingRead++; }
            return;
        }
        if (selectionPath == item.Path) return;
        selectionPath = item.Path;
        int request = ++pendingRead;
        var result = await catalog.ReadSelection(item.Path);
        if (!gone && request == pendingRead) engine?.RestoreSelection(item.Path, result.Crop, result.Marks);
    }

    internal async void FindGaps() {
        if (Status is not { VideoOn: true, Item: { } item } current) return;
        var marks = await catalog.FindGaps(item.Path, current.HasSound, current.DurationMs);
        if (marks == null) return;
        if (!gone && Status.Item?.Path == item.Path) {
            pendingRead++;
            engine?.RestoreSelection(item.Path, null, marks);
        }
        FolderWindows.Front?.Notices.Show(new Notice(L.PF("구간과 장면 전환 {0}개", "{0} ranges and scene changes", marks.Count), null, NoticeKind.Done));
    }
}
