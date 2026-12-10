using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Windows;

public sealed partial class OptionsWindow {
    /// <summary>
    /// Prominent backup & restore card at the top of Settings › [Records].
    /// Computes current record counts and disk sizes asynchronously off the UI thread.
    /// </summary>
    Control BackupRecordsCard(Page on) {
        var box = Box(true);
        box.Tag = "backup.records";
        var stack = new StackPanel { Spacing = 10 };
        box.Child = stack;

        stack.Children.Add(Heading(BackupTexts.CardTitle.Now));
        stack.Children.Add(Rich(BackupTexts.CardLead.Now, 14, false));

        // Clear assurance & Store uninstall notice inside a subtle inset box.
        var notes = new StackPanel { Spacing = 4 };
        foreach (string line in new[] { BackupTexts.StoreWarning.Now, BackupTexts.SafeOriginals.Now, BackupTexts.SafeSecrets.Now }) {
            var dot = new TextBlock { Text = "•", FontSize = 13, LineHeight = 21, Classes = { "subtle" }, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(dot, Dock.Left);
            notes.Children.Add(new DockPanel { Children = { dot, Rich(line, 13, false) } });
        }
        stack.Children.Add(new Border { Classes = { "inset" }, Child = notes });

        // Live async summary of records currently on this PC.
        var summaryCounts = Words(BackupTexts.Measuring.Now, 13.5, bold: true);
        var summarySizes = Words("", 12.5, subtle: true);
        summarySizes.IsVisible = false;
        var summaryPanel = new StackPanel {
            Spacing = 3,
            Children = {
                Words(BackupTexts.SummaryTitle.Now, 12.5, subtle: true, bold: true),
                summaryCounts,
                summarySizes,
            },
        };
        stack.Children.Add(new Border { Classes = { "inset" }, Child = summaryPanel });

        // Pending full-restore banner (visible only when a full restore is staged waiting for restart).
        var pendingStack = new StackPanel { Spacing = 8 };
        pendingStack.Children.Add(Words(BackupTexts.PendingBanner.Now, 13));
        var pendingButtons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        var restartNowBtn = new Button { Classes = { "plain", "chosen" }, Content = BackupTexts.RestartNow.Now, MinHeight = 32 };
        restartNowBtn.Click += (_, _) => _ = BackupRestoreWindow.RestartForPendingRestore(this);
        var cancelStagedBtn = new Button { Classes = { "plain" }, Content = BackupTexts.CancelStaged.Now, MinHeight = 32 };
        pendingButtons.Children.Add(restartNowBtn);
        pendingButtons.Children.Add(cancelStagedBtn);
        pendingStack.Children.Add(pendingButtons);
        var pendingBox = new Border { Classes = { "asks" }, IsVisible = false, Child = pendingStack };
        stack.Children.Add(pendingBox);

        // Primary action buttons row.
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 2, 0, 0) };
        var backupBtn = new Button { Classes = { "plain", "chosen" }, Content = BackupTexts.OpenBackupButton.Now, MinHeight = 36 };
        backupBtn.Click += (_, _) => BackupRestoreWindow.Open(this, BackupRestoreTab.Backup);
        var restoreBtn = new Button { Classes = { "plain", "primary" }, Content = BackupTexts.OpenRestoreButton.Now, MinHeight = 36 };
        restoreBtn.Click += (_, _) => BackupRestoreWindow.Open(this, BackupRestoreTab.Restore);
        var openFolderBtn = Press(GuideTexts.OpenRecords.Now, () => {
            if (AppState.Paths is { } paths) _ = AlbumPlayer.Windows.Feedback.Open(paths.Root, folder: true);
        });
        openFolderBtn.MinHeight = 36;
        actions.Children.Add(backupBtn);
        actions.Children.Add(restoreBtn);
        actions.Children.Add(openFolderBtn);
        stack.Children.Add(actions);

        CancellationTokenSource? measureCts = null;

        void RefreshAsync() {
            if (closed || AppState.Paths is not { } paths || AppState.Library is not { } library) return;
            pendingBox.IsVisible = BackupEngine.HasPendingFullRestore(paths.Root);
            measureCts?.Cancel();
            measureCts?.Dispose();
            measureCts = new CancellationTokenSource();
            var token = measureCts.Token;
            var catalog = AppState.Catalog;
            _ = Task.Run(() => BackupEngine.MeasureCurrentAsync(
                paths,
                library,
                () => catalog != null ? catalog.FaceStoreNow(make: false) : Task.FromResult<FaceStore?>(null),
                token), token).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed || token.IsCancellationRequested || !t.IsCompletedSuccessfully) return;
                var s = t.Result;
                summaryCounts.Text = TextRules.KeepWords(
                    s.HasFacesFile && s.FacePersonCount > 0
                        ? BackupTexts.SummaryCountsWithFaces.Format(s.FolderCount, s.CoverCount, s.TagCount, s.FacePersonCount)
                        : BackupTexts.SummaryCounts.Format(s.FolderCount, s.CoverCount, s.TagCount));
                summarySizes.Text = TextRules.KeepWords(
                    s.HasFacesFile
                        ? BackupTexts.SummarySizesWithFaces.Format(FileTexts.Bytes(s.LibraryBytes), FileTexts.Bytes(s.CoverImageBytes), FileTexts.Bytes(s.ClipBytes), FileTexts.Bytes(s.FaceBytes))
                        : BackupTexts.SummarySizes.Format(FileTexts.Bytes(s.LibraryBytes), FileTexts.Bytes(s.CoverImageBytes), FileTexts.Bytes(s.ClipBytes)));
                summarySizes.IsVisible = true;
                pendingBox.IsVisible = BackupEngine.HasPendingFullRestore(paths.Root);
            }), TaskScheduler.Default);
        }

        cancelStagedBtn.Click += (_, _) => {
            if (AppState.Paths is not { } paths) return;
            string root = paths.Root;
            _ = Task.Run(() => BackupEngine.CancelPendingFullRestore(root)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                if (closed) return;
                if (task is not { IsCompletedSuccessfully: true, Result: true }) {
                    Notices.Show(new Notice(BackupTexts.StagedCancelFailed.Now, null, NoticeKind.Warning) { Seconds = 8 });
                    return;
                }
                pendingBox.IsVisible = false;
                Notices.Show(new Notice(BackupTexts.StagedCancelled.Now, null, NoticeKind.Done) { Seconds = 4 });
                BackupRestoreWindow.RaiseStateChanged();
            }), TaskScheduler.Default);
        };

        var attachedCatalog = AppState.Catalog;
        void OnExternalChange() => RefreshAsync();

        box.AttachedToVisualTree += (_, _) => {
            BackupRestoreWindow.StateChanged += OnExternalChange;
            if (attachedCatalog != null) attachedCatalog.ModelChanged += OnExternalChange;
            RefreshAsync();
        };
        box.DetachedFromVisualTree += (_, _) => {
            BackupRestoreWindow.StateChanged -= OnExternalChange;
            if (attachedCatalog != null) attachedCatalog.ModelChanged -= OnExternalChange;
            measureCts?.Cancel();
            measureCts?.Dispose();
            measureCts = null;
        };

        return box;
    }
}
