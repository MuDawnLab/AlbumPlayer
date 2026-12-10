using Avalonia.Threading;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The copy from GitHub: once a run, after the first screen, checks whether a previous update was rolled back and
/// asks GitHub behind whether a newer version is out. When a signed update manifest is available, offers one-click
/// update ([See what's new] / [Update now]) with a preview window; otherwise offers [Download page].
/// Never runs in the Microsoft Store copy, never for checks or custom --data folders, and respects the setting.
/// </summary>
public static class NewVersionNotice {
    static bool asked, told, toldUndone;
    static string? found, undoneVersion, dataRoot;
    static UpdatePlan? foundPlan;

    static bool Wanted => AppState.Settings.Get(AppSettings.CheckUpdates) == AppSettings.UpdatesOn;

    /// <summary>Starts the background rollback check and GitHub version check (once a run). Returns at once.</summary>
    public static void Begin() {
        IoGuard.AssertOnUi();
        var args = AlbumPlayerApp.Args;
        if (asked || Packaging.IsPackaged || AppEdition.IsPersonal || args.DataRoot != null || args.NoFocus || args.Check != null) return;
        asked = true;
        dataRoot = AppState.Paths?.Root ?? Packaging.DataRoot(null);
        ViewerWindows.AllClosed += TellIfYouCan;

        string root = dataRoot;
        Task.Run(() => AppUpdater.UndoneUpdate(root)).ContinueWith(task => {
            if (task.IsCompletedSuccessfully && task.Result is { } failed)
                Dispatcher.UIThread.Post(() => { undoneVersion = failed; TellIfYouCan(); });
        }, TaskScheduler.Default);

        if (!Wanted) return;
        Task.Run(async () => {
            string? newer = await NewVersion.NewerAsync().ConfigureAwait(false);
            if (newer == null) return;
            UpdatePlan? plan = await AppUpdater.LoadAsync(newer, root).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() => {
                found = newer;
                foundPlan = plan;
                TellIfYouCan();
            });
        });
    }

    /// <summary>Shows pending update or rollback notices when a folder window is visible and no viewer is open.</summary>
    public static void TellIfYouCan() {
        if (ViewerWindows.Open_.Count > 0) return;
        if (FolderWindows.Front is not { IsVisible: true } window) return;

        if (undoneVersion != null && !toldUndone) {
            toldUndone = true;
            string failed = undoneVersion;
            string page = NewVersion.ReleasesPage;
            window.Notices.Show(new Notice(GuideTexts.UpdateRolledBackTitle.Now, GuideTexts.UpdateRolledBackBody.Format(failed), NoticeKind.Warning) {
                Seconds = NoticeRules.WithButtons,
                Stays = true,
                Actions = [new NoticeAction(GuideTexts.DownloadPage.Now, () => _ = Feedback.Open(page))],
            });
        }

        if (found == null || told || !Wanted) return;
        told = true;
        string root = dataRoot ?? Packaging.DataRoot(null);
        if (foundPlan is { } plan) {
            window.Notices.Show(new Notice(GuideTexts.NewVersionTitle.Format(found), GuideTexts.NewVersionAutoBody.Now) {
                Seconds = NoticeRules.WithButtons,
                Actions = [
                    new NoticeAction(GuideTexts.NewsSee.Now, () => UpdateNewsWindow.Open(window, plan, root, autoStart: false)),
                    new NoticeAction(GuideTexts.UpdateRightAway.Now, () => UpdateNewsWindow.Open(window, plan, root, autoStart: true)),
                ],
            });
        } else {
            string page = NewVersion.ReleasesPage;
            window.Notices.Show(new Notice(GuideTexts.NewVersionTitle.Format(found), GuideTexts.NewVersionBody.Now) {
                Seconds = NoticeRules.WithButtons,
                Actions = [new NoticeAction(GuideTexts.DownloadPage.Now, () => _ = Feedback.Open(page))],
            });
        }
    }
}
