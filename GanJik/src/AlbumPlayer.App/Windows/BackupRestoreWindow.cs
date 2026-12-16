using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

public enum BackupRestoreTab { Backup, Restore }

/// <summary>
/// Dedicated two-mode (Backup / Restore) window following the app's light/dark theme, DPI scale,
/// live language switching, and compact layouts (including 960px half-screen and 1138x663 displays).
/// </summary>
public sealed class BackupRestoreWindow : AppWindow {
    static BackupRestoreWindow? open;
    internal static BackupRestoreWindow? OpenForChecks => open;
    static readonly Color SuccessGreen = Color.FromRgb(0x3D, 0xD6, 0x8C);

    /// <summary>Raised on the UI thread when backup/restore state changes (merge applied, full restore staged or cancelled).</summary>
    public static event Action? StateChanged;

    internal static void RaiseStateChanged() => StateChanged?.Invoke();

    BackupRestoreTab activeTab;
    BackupSummary? summary;
    bool measuring;
    bool includeClips = true;
    bool includeFaces = true;

    string? pickedZipPath;
    BackupInspection? inspection;
    string? inspectError;
    bool inspecting;
    bool fullRestoreMode;
    bool overwriteSettings;

    bool busy;
    CancellationTokenSource? workCts;
    CancellationTokenSource? measureCts;

    BackupResult? backupResult;
    string? backupError;
    MergeRestoreResult? mergeResult;
    FullRestoreStageResult? stagedResult;
    string? restoreError;

    // Live UI controls updated during progress without full rebuild.
    Button? tabBackupBtn, tabRestoreBtn;
    ProgressBar? activeProgressBar;
    TextBlock? activeProgressText;
    Button? activeCancelBtn;
    bool closed;

    public static void Open(Window? owner, BackupRestoreTab tab = BackupRestoreTab.Backup) {
        if (open != null) {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            if (!open.busy && open.activeTab != tab) {
                open.activeTab = tab;
                open.RebuildUi();
            }
            open.Activate();
            return;
        }
        open = new BackupRestoreWindow(tab);
        open.Closed += (_, _) => open = null;
        if (owner != null && owner.IsVisible) {
            open.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            open.Show(owner);
        } else {
            open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            open.Show();
        }
    }

    BackupRestoreWindow(BackupRestoreTab initialTab) : base(false) {
        activeTab = initialTab;
        Tx.Follow(this, w => w.Title = AppEdition.DecorateTitle(BackupTexts.WindowTitle.Now));
        SetBaseSize(640, 620, 440, 400);
        CanResize = true;
        ShowInTaskbar = true;

        KeyDown += (_, e) => {
            if (e.Key == Key.Escape && !e.Handled) {
                e.Handled = true;
                if (busy) CancelActiveWork();
                else Close();
            }
        };

        L.Changed += OnLanguageChanged;
        Closed += (_, _) => {
            closed = true;
            L.Changed -= OnLanguageChanged;
            try { workCts?.Cancel(); } catch (ObjectDisposedException) { }
            workCts?.Dispose();
            try { measureCts?.Cancel(); } catch (ObjectDisposedException) { }
            measureCts?.Dispose();
        };

        RebuildUi();
        StartMeasureAsync();
    }

    void OnLanguageChanged() {
        if (closed || busy) return;
        RebuildUi();
    }

    void CancelActiveWork() {
        try { workCts?.Cancel(); } catch (ObjectDisposedException) { }
        if (activeCancelBtn != null) activeCancelBtn.IsEnabled = false;
    }

    void StartMeasureAsync() {
        if (AppState.Paths is not { } paths || AppState.Library is not { } library) return;
        measureCts?.Cancel();
        measureCts?.Dispose();
        measureCts = new CancellationTokenSource();
        var token = measureCts.Token;
        measuring = true;
        var catalog = AppState.Catalog;
        _ = Task.Run(() => BackupEngine.MeasureCurrentAsync(
            paths,
            library,
            () => catalog != null ? catalog.FaceStoreNow(make: false) : Task.FromResult<FaceStore?>(null),
            token), token).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || token.IsCancellationRequested) return;
            measuring = false;
            if (t.IsCompletedSuccessfully) summary = t.Result;
            if (!busy) RebuildUi();
        }), TaskScheduler.Default);
    }

    void RebuildUi() {
        activeProgressBar = null;
        activeProgressText = null;
        activeCancelBtn = null;

        var root = new DockPanel();

        // Top segmented tab switcher.
        var tabGrid = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,4,*") };
        tabBackupBtn = MakeTabButton(BackupTexts.TabBackup.Now, activeTab == BackupRestoreTab.Backup, () => {
            if (busy || activeTab == BackupRestoreTab.Backup) return;
            activeTab = BackupRestoreTab.Backup;
            RebuildUi();
        });
        tabRestoreBtn = MakeTabButton(BackupTexts.TabRestore.Now, activeTab == BackupRestoreTab.Restore, () => {
            if (busy || activeTab == BackupRestoreTab.Restore) return;
            activeTab = BackupRestoreTab.Restore;
            RebuildUi();
        });
        Avalonia.Controls.Grid.SetColumn(tabBackupBtn, 0);
        Avalonia.Controls.Grid.SetColumn(tabRestoreBtn, 2);
        tabGrid.Children.Add(tabBackupBtn);
        tabGrid.Children.Add(tabRestoreBtn);

        var tabBar = new Border {
            Classes = { "inset" },
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(20, 12, 20, 10),
            Child = tabGrid,
        };
        DockPanel.SetDock(tabBar, Dock.Top);
        root.Children.Add(tabBar);

        var contentStack = new StackPanel { Margin = new Thickness(20, 2, 20, 20), Spacing = 12 };
        if (activeTab == BackupRestoreTab.Backup) BuildBackupTab(contentStack);
        else BuildRestoreTab(contentStack);

        root.Children.Add(new ScrollViewer {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = contentStack,
        });

        Body = root;
    }

    Button MakeTabButton(string label, bool selected, Action onClick) {
        var btn = new Button {
            Classes = { "segment" },
            Content = label,
            FontSize = 13.5,
            FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
            Padding = new Thickness(10, 7),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsEnabled = !busy,
        };
        if (selected) btn.Classes.Add("chosen");
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // ===== BACKUP TAB =====

    void BuildBackupTab(StackPanel host) {
        // Step 1: Select items and preview live byte sizes.
        var step1 = new StackPanel { Spacing = 10 };
        step1.Children.Add(StepTitle(BackupTexts.BackupStep1Title.Now));

        string coreSizeText = summary != null ? FileTexts.Bytes(summary.CoreBytes) : (measuring ? "…" : "");
        string coreCountText = summary != null
            ? (summary.HasFacesFile && summary.FacePersonCount > 0
                ? BackupTexts.SummaryCountsWithFaces.Format(summary.FolderCount, summary.CoverCount, summary.TagCount, summary.FacePersonCount)
                : BackupTexts.SummaryCounts.Format(summary.FolderCount, summary.CoverCount, summary.TagCount))
            : (measuring ? BackupTexts.Measuring.Now : "");

        step1.Children.Add(ItemOptionRow(
            BackupTexts.ItemCoreName.Now,
            BackupTexts.ItemCoreHint.Now + (coreCountText.Length > 0 ? "\n" + coreCountText : ""),
            coreSizeText,
            isChecked: true,
            enabled: false,
            onToggle: null));

        var totalValueText = new TextBlock {
            FontSize = 15,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        totalValueText.Classes.Add("accent");

        void SyncTotal() {
            if (summary == null) {
                totalValueText.Text = measuring ? BackupTexts.Measuring.Now : "";
            } else {
                totalValueText.Text = FileTexts.Bytes(summary.TotalBytes(includeClips, includeFaces));
            }
        }

        string clipsSizeText = summary != null ? FileTexts.Bytes(summary.ClipBytes) : "";
        step1.Children.Add(ItemOptionRow(
            BackupTexts.ItemClipsName.Now,
            BackupTexts.ItemClipsHint.Now,
            clipsSizeText,
            isChecked: includeClips,
            enabled: !busy,
            onToggle: v => { includeClips = v; SyncTotal(); }));

        if (summary?.HasFacesFile == true) {
            step1.Children.Add(ItemOptionRow(
                BackupTexts.ItemFacesName.Now,
                BackupTexts.ItemFacesHint.Now,
                FileTexts.Bytes(summary.FaceBytes),
                isChecked: includeFaces,
                enabled: !busy,
                onToggle: v => { includeFaces = v; SyncTotal(); }));
        }

        step1.Children.Add(new Border { Classes = { "line" }, Height = 1, Margin = new Thickness(0, 2) });

        SyncTotal();
        var totalRow = new DockPanel();
        DockPanel.SetDock(totalValueText, Dock.Right);
        totalRow.Children.Add(totalValueText);
        totalRow.Children.Add(Words(BackupTexts.EstimatedTotal.Now, 13.5, bold: true));
        step1.Children.Add(totalRow);

        step1.Children.Add(new Border {
            Classes = { "inset" },
            Child = Words(BackupTexts.BackupExcludedNote.Now, 12.5, subtle: true),
        });

        host.Children.Add(new Border { Classes = { "card" }, Child = step1 });

        // Step 2: Save location and start.
        var step2 = new StackPanel { Spacing = 8 };
        step2.Children.Add(StepTitle(BackupTexts.BackupStep2Title.Now));
        step2.Children.Add(Words(BackupTexts.BackupStep2Hint.Now, 13, subtle: true));

        var startBtn = new Button {
            Classes = { "plain", "chosen" },
            Content = BackupTexts.StartBackupButton.Now,
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0),
            IsEnabled = !busy && AppState.Paths != null && AppState.Library != null,
        };
        startBtn.Click += (_, _) => _ = RunBackupAsync();
        step2.Children.Add(startBtn);

        host.Children.Add(new Border { Classes = { "card" }, Child = step2 });

        // Active progress, completion, or error card.
        if (busy) {
            host.Children.Add(BuildProgressCard(BackupTexts.StageSnapshot.Now));
        } else if (backupResult is { } done) {
            var res = new StackPanel { Spacing = 8 };
            res.Children.Add(SuccessHeader(BackupTexts.BackupDoneTitle.Now));
            res.Children.Add(Words(
                BackupTexts.BackupDoneDetail.Format(FileTexts.Bytes(done.ZipBytes), done.FolderCount, done.CoverCount, done.TagCount),
                13.5));
            res.Children.Add(Words(done.ZipPath, 12, subtle: true));
            var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            var openLoc = new Button { Classes = { "plain", "chosen" }, Content = BackupTexts.OpenBackupLocation.Now, MinHeight = 34 };
            openLoc.Click += (_, _) => _ = Feedback.ShowFile(done.ZipPath);
            actions.Children.Add(openLoc);
            var again = new Button { Classes = { "plain" }, Content = BackupTexts.BackupAgain.Now, MinHeight = 34 };
            again.Click += (_, _) => _ = RunBackupAsync();
            actions.Children.Add(again);
            res.Children.Add(actions);
            host.Children.Add(new Border { Classes = { "card" }, Child = res });
        } else if (!string.IsNullOrEmpty(backupError)) {
            host.Children.Add(ErrorBanner(backupError));
        }
    }

    async Task RunBackupAsync() {
        if (busy || AppState.Paths is not { } paths || AppState.Library is not { } library) return;

        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = BackupTexts.SaveDialogTitle.Now,
            SuggestedFileName = BackupEngine.DefaultBackupFileName(),
            DefaultExtension = "zip",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(BackupTexts.ZipFileType.Now) { Patterns = ["*.zip"] }],
        });
        string? destPath = picked?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(destPath)) return;

        busy = true;
        backupResult = null;
        backupError = null;
        workCts?.Dispose();
        workCts = new CancellationTokenSource();
        var token = workCts.Token;
        var options = new BackupOptions(IncludeClips: includeClips, IncludeFaces: includeFaces);
        var catalog = AppState.Catalog;

        RebuildUi();

        var progress = new Progress<BackupProgress>(p => {
            if (closed || !busy) return;
            UpdateProgressUi(p);
        });

        try {
            var result = await Task.Run(() => BackupEngine.CreateBackupAsync(
                paths,
                library,
                () => catalog != null ? catalog.FaceStoreNow(make: false) : Task.FromResult<FaceStore?>(null),
                destPath,
                options,
                progress,
                token), token);
            backupResult = result;
        } catch (OperationCanceledException) {
            backupError = BackupTexts.ErrCancelled.Now;
        } catch (BackupException ex) {
            backupError = ex.Message;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            backupError = FriendlyError.Explain(ex);
        } finally {
            busy = false;
            if (!closed) {
                RebuildUi();
                RaiseStateChanged();
            }
        }
    }

    // ===== RESTORE TAB =====

    void BuildRestoreTab(StackPanel host) {
        // If a full restore is already staged on disk, show a clear top banner with restart/cancel buttons.
        if (AppState.Paths is { } paths && BackupEngine.HasPendingFullRestore(paths.Root) && stagedResult == null && !busy) {
            var banner = new StackPanel { Spacing = 8 };
            banner.Children.Add(Words(BackupTexts.PendingBanner.Now, 13));
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
            var restartBtn = new Button { Classes = { "plain", "chosen" }, Content = BackupTexts.RestartNow.Now, MinHeight = 34 };
            restartBtn.Click += (_, _) => TriggerAppRestart();
            var cancelBtn = new Button { Classes = { "plain" }, Content = BackupTexts.CancelStaged.Now, MinHeight = 34 };
            cancelBtn.Click += (_, _) => CancelStagedRestore();
            row.Children.Add(restartBtn);
            row.Children.Add(cancelBtn);
            banner.Children.Add(row);
            host.Children.Add(new Border { Classes = { "asks" }, Child = banner });
        }

        // Step 1: Pick a backup .zip and preview manifest contents.
        var step1 = new StackPanel { Spacing = 10 };
        step1.Children.Add(StepTitle(BackupTexts.RestoreStep1Title.Now));

        var pickRow = new DockPanel { LastChildFill = true };
        var pickBtn = new Button {
            Classes = { "plain", "primary" },
            Content = BackupTexts.PickBackupButton.Now,
            MinHeight = 34,
            Margin = new Thickness(0, 0, 10, 0),
            IsEnabled = !busy && !inspecting,
        };
        pickBtn.Click += (_, _) => _ = PickBackupFileAsync();
        DockPanel.SetDock(pickBtn, Dock.Left);
        pickRow.Children.Add(pickBtn);

        var fileLabel = new TextBlock {
            Text = string.IsNullOrEmpty(pickedZipPath) ? BackupTexts.NoBackupPicked.Now : PathText.NameOf(pickedZipPath),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (string.IsNullOrEmpty(pickedZipPath)) fileLabel.Classes.Add("subtle");
        else ToolTip.SetTip(fileLabel, pickedZipPath);
        pickRow.Children.Add(fileLabel);
        step1.Children.Add(pickRow);

        if (inspecting) {
            step1.Children.Add(Words(BackupTexts.InspectingBackup.Now, 13, subtle: true));
        } else if (!string.IsNullOrEmpty(inspectError)) {
            step1.Children.Add(ErrorBanner(inspectError));
        } else if (inspection is { } info) {
            var preview = new StackPanel { Spacing = 5 };
            string createdText = info.CreatedUtc != DateTimeOffset.MinValue
                ? info.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", L.Culture)
                : "-";
            string verText = string.IsNullOrEmpty(info.AppVersion) ? "-" : "v" + info.AppVersion;
            preview.Children.Add(Words(BackupTexts.ManifestCreated.Format(createdText, verText), 13, bold: true));

            string countLine = info.IncludesFaces && info.FacePersonCount > 0
                ? BackupTexts.SummaryCountsWithFaces.Format(info.FolderCount, info.CoverCount, info.TagCount, info.FacePersonCount)
                : BackupTexts.SummaryCounts.Format(info.FolderCount, info.CoverCount, info.TagCount);
            preview.Children.Add(Words(countLine, 13));

            preview.Children.Add(Words(
                BackupTexts.ManifestIncludes.Format(
                    info.IncludesClips ? BackupTexts.Included.Now : BackupTexts.NotIncluded.Now,
                    info.IncludesFaces ? BackupTexts.Included.Now : BackupTexts.NotIncluded.Now,
                    FileTexts.Bytes(info.UnpackedBytes)),
                12.5, subtle: true));

            if (info.NeedsSchemaUpgrade) {
                var upgradeNote = Words(BackupTexts.OlderSchemaNote.Now, 12.5);
                upgradeNote.Classes.Add("accent");
                preview.Children.Add(upgradeNote);
            }

            step1.Children.Add(new Border { Classes = { "inset" }, Child = preview });
        }

        host.Children.Add(new Border { Classes = { "card" }, Child = step1 });

        // Step 2: Restore mode selection (only visible once a valid backup is loaded).
        if (inspection != null) {
            var step2 = new StackPanel { Spacing = 10 };
            step2.Children.Add(StepTitle(BackupTexts.RestoreStep2Title.Now));

            // Mode 1: Merge (default, safe).
            step2.Children.Add(ModeChoiceCard(
                BackupTexts.ModeMergeTitle.Now,
                BackupTexts.ModeMergeDesc.Now,
                selected: !fullRestoreMode,
                onSelect: () => { if (!busy && fullRestoreMode) { fullRestoreMode = false; RebuildUi(); } }));

            if (!fullRestoreMode) {
                var settingsBox = new StackPanel { Margin = new Thickness(14, 0, 0, 2), Spacing = 2 };
                var check = new CheckBox {
                    Classes = { "quiet" },
                    IsChecked = overwriteSettings,
                    IsEnabled = !busy,
                    Content = Words(BackupTexts.OverwriteSettingsCheck.Now, 13),
                };
                check.IsCheckedChanged += (_, _) => overwriteSettings = check.IsChecked == true;
                settingsBox.Children.Add(check);
                var hint = Words(BackupTexts.OverwriteSettingsHint.Now, 12, subtle: true);
                hint.Margin = new Thickness(24, 0, 0, 0);
                settingsBox.Children.Add(hint);
                step2.Children.Add(settingsBox);
            }

            // Mode 2: Full replace (for new PC / Windows reinstall).
            step2.Children.Add(ModeChoiceCard(
                BackupTexts.ModeFullTitle.Now,
                BackupTexts.ModeFullDesc.Now,
                selected: fullRestoreMode,
                onSelect: () => { if (!busy && !fullRestoreMode) { fullRestoreMode = true; RebuildUi(); } }));

            if (fullRestoreMode) {
                step2.Children.Add(new Border {
                    Classes = { "asks" },
                    Child = Words(BackupTexts.ModeFullSafetyNote.Now, 12.5),
                });
            }

            var restoreBtn = new Button {
                Classes = { "plain", "chosen" },
                Content = BackupTexts.StartRestoreButton.Now,
                MinHeight = 36,
                MinWidth = 124,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 0),
                IsEnabled = !busy && AppState.Paths != null && AppState.Library != null,
            };
            restoreBtn.Click += (_, _) => _ = RunRestoreAsync();
            step2.Children.Add(restoreBtn);

            host.Children.Add(new Border { Classes = { "card" }, Child = step2 });
        }

        // Restore progress, result, or error.
        if (busy) {
            host.Children.Add(BuildProgressCard(BackupTexts.StageValidating.Now));
        } else if (mergeResult is { } merged) {
            var res = new StackPanel { Spacing = 6 };
            res.Children.Add(SuccessHeader(BackupTexts.MergeDoneTitle.Now));
            var r = merged.Report;
            bool anyAdded = r.ShelfFolders > 0 || r.Items > 0 || r.Covers > 0 || r.Tags > 0 || r.TogetherSets > 0 || r.Viewed > 0 || r.Resume > 0 || r.AudioSync > 0;
            res.Children.Add(Words(
                anyAdded
                    ? BackupTexts.MergeDoneAdded.Format(r.ShelfFolders, r.Items, r.Covers, r.Tags)
                    : BackupTexts.MergeDoneNothingNew.Now,
                13.5));
            if (r.SettingsOverwritten) res.Children.Add(Words(BackupTexts.MergeDoneSettings.Now, 13));
            if (merged.FacesAdopted) res.Children.Add(Words(BackupTexts.MergeDoneFacesAdopted.Now, 13));
            else if (merged.FacesKeptExisting) res.Children.Add(Words(BackupTexts.MergeDoneFacesKept.Now, 13, subtle: true));
            else if (merged.FacesFailed) res.Children.Add(Words(BackupTexts.MergeFacesFailed.Now, 13));
            if (merged.MissedCoverFiles > 0) res.Children.Add(Words(BackupTexts.MergeMissedCovers.Format(merged.MissedCoverFiles), 13));
            res.Children.Add(Words(BackupTexts.SafetyCopySavedNote.Now, 12.5, subtle: true));
            host.Children.Add(new Border { Classes = { "card" }, Child = res });
        } else if (stagedResult != null) {
            var res = new StackPanel { Spacing = 8 };
            res.Children.Add(SuccessHeader(BackupTexts.FullStagedTitle.Now));
            res.Children.Add(Words(BackupTexts.FullStagedBody.Now, 13.5));
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            var restartBtn = new Button { Classes = { "plain", "chosen" }, Content = BackupTexts.RestartNow.Now, MinHeight = 36 };
            restartBtn.Click += (_, _) => TriggerAppRestart();
            var laterBtn = new Button { Classes = { "plain" }, Content = BackupTexts.RestartLater.Now, MinHeight = 36 };
            laterBtn.Click += (_, _) => Close();
            var cancelBtn = new Button { Classes = { "plain" }, Content = BackupTexts.CancelStaged.Now, MinHeight = 36 };
            cancelBtn.Click += (_, _) => CancelStagedRestore();
            row.Children.Add(restartBtn);
            row.Children.Add(laterBtn);
            row.Children.Add(cancelBtn);
            res.Children.Add(row);
            host.Children.Add(new Border { Classes = { "card" }, Child = res });
        } else if (!string.IsNullOrEmpty(restoreError)) {
            host.Children.Add(ErrorBanner(restoreError));
        }
    }

    async Task PickBackupFileAsync() {
        if (busy || inspecting) return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = BackupTexts.PickDialogTitle.Now,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(BackupTexts.ZipFileType.Now) { Patterns = ["*.zip"] }],
        });
        string? path = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path)) return;

        pickedZipPath = path;
        inspection = null;
        inspectError = null;
        mergeResult = null;
        stagedResult = null;
        restoreError = null;
        inspecting = true;
        RebuildUi();

        try {
            var info = await BackupEngine.InspectBackupAsync(path);
            if (!closed) inspection = info;
        } catch (BackupException ex) {
            if (!closed) inspectError = ex.Message;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            if (!closed) inspectError = FriendlyError.Explain(ex);
        } finally {
            inspecting = false;
            if (!closed) RebuildUi();
        }
    }

    async Task RunRestoreAsync() {
        if (busy || inspection == null || AppState.Paths is not { } paths || AppState.Library is not { } library) return;

        if (!fullRestoreMode && AppState.LibraryState != DbOpenState.Ready) {
            restoreError = BackupTexts.ErrReadOnlyRecords.Now;
            RebuildUi();
            return;
        }

        if (fullRestoreMode) {
            bool confirmed = await AskWindow.Ask(
                this,
                BackupTexts.ConfirmFullTitle,
                BackupTexts.ConfirmFullLead.Now,
                BackupTexts.ConfirmFullBody.Now,
                BackupTexts.ConfirmFullYes.Now);
            if (!confirmed || closed) return;
        }

        busy = true;
        mergeResult = null;
        stagedResult = null;
        restoreError = null;
        workCts?.Dispose();
        workCts = new CancellationTokenSource();
        var token = workCts.Token;
        string zipPath = inspection.ZipPath;
        bool isFull = fullRestoreMode;
        bool applySettings = overwriteSettings;
        var catalog = AppState.Catalog;

        RebuildUi();

        var progress = new Progress<BackupProgress>(p => {
            if (closed || !busy) return;
            UpdateProgressUi(p);
        });

        try {
            if (isFull) {
                var staged = await Task.Run(() => BackupEngine.StageFullRestoreAsync(paths, zipPath, progress, token), token);
                stagedResult = staged;
            } else {
                var merged = await Task.Run(() => BackupEngine.MergeRestoreAsync(
                    paths,
                    library,
                    () => catalog != null ? catalog.FaceStoreNow(make: false) : Task.FromResult<FaceStore?>(null),
                    () => catalog != null ? catalog.CloseFacesForRestore() : Task.CompletedTask,
                    zipPath,
                    applySettings,
                    progress,
                    token), token);

                // Refresh live in-memory state immediately so album, viewer, and settings windows reflect merged data.
                if (catalog != null)
                    await catalog.ReloadAfterMergeRestore();
                var reloadedSettings = await library.LoadSettings();
                AppState.ReloadSettings(reloadedSettings);
                TogetherSets.NotifyChanged();
                mergeResult = merged;
                StartMeasureAsync();
            }
        } catch (OperationCanceledException) {
            restoreError = BackupTexts.ErrCancelled.Now;
        } catch (BackupException ex) {
            restoreError = ex.Message;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            restoreError = FriendlyError.Explain(ex);
        } finally {
            busy = false;
            if (!closed) {
                RebuildUi();
                RaiseStateChanged();
            }
        }
    }

    static bool restarting;

    internal static async Task<bool> RestartForPendingRestore(Window? ownerForNotice) {
        if (restarting) return true;
        restarting = true;
        // Starting the new copy is process work, so it is done on a worker.
        if (!await Task.Run(Program.LaunchRestartProcess)) {
            restarting = false;
            if (ownerForNotice is AppWindow appWin)
                appWin.Notices.Show(new Notice(BackupTexts.ErrRestartFailed.Now, null, NoticeKind.Warning) { Seconds = 6 });
            return false;
        }
        AlbumPlayerApp.RequestUpdateShutdown();
        return true;
    }

    async void TriggerAppRestart() {
        if (!await RestartForPendingRestore(this) && !closed) {
            restoreError = BackupTexts.ErrRestartFailed.Now;
            RebuildUi();
        }
    }

    void CancelStagedRestore() {
        if (AppState.Paths is not { } paths) return;
        string root = paths.Root;
        _ = Task.Run(() => BackupEngine.CancelPendingFullRestore(root)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (closed) return;
            if (task is not { IsCompletedSuccessfully: true, Result: true }) {
                Notices.Show(new Notice(BackupTexts.StagedCancelFailed.Now, null, NoticeKind.Warning) { Seconds = 8 });
                RaiseStateChanged();
                return;
            }
            stagedResult = null;
            Notices.Show(new Notice(BackupTexts.StagedCancelled.Now, null, NoticeKind.Done) { Seconds = 4 });
            RebuildUi();
            RaiseStateChanged();
        }), TaskScheduler.Default);
    }

    // ===== UI BUILDING HELPERS =====

    void UpdateProgressUi(BackupProgress p) {
        if (activeProgressText != null) activeProgressText.Text = TextRules.KeepWords(p.Stage);
        if (activeProgressBar != null) {
            bool hasKnown = p.TotalBytes > 0 || p.TotalFiles > 1;
            activeProgressBar.IsIndeterminate = !hasKnown;
            if (hasKnown) activeProgressBar.Value = Math.Clamp(p.Fraction * 100.0, 0, 100);
        }
    }

    Border BuildProgressCard(string initialStage) {
        var stack = new StackPanel { Spacing = 8 };
        activeProgressText = Words(initialStage, 13.5, bold: true);
        activeProgressBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, IsIndeterminate = true };
        activeCancelBtn = new Button {
            Classes = { "plain" },
            Content = WorkTexts.Cancel.Now,
            MinHeight = 32,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        activeCancelBtn.Click += (_, _) => CancelActiveWork();
        stack.Children.Add(activeProgressText);
        stack.Children.Add(activeProgressBar);
        stack.Children.Add(activeCancelBtn);
        return new Border { Classes = { "card" }, Child = stack };
    }

    static Control ItemOptionRow(string title, string hint, string sizeText, bool isChecked, bool enabled, Action<bool>? onToggle) {
        var row = new DockPanel { LastChildFill = true };
        if (sizeText.Length > 0) {
            var sizeBlock = new TextBlock {
                Text = sizeText,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12, 2, 0, 0),
                Classes = { "subtle" },
            };
            DockPanel.SetDock(sizeBlock, Dock.Right);
            row.Children.Add(sizeBlock);
        }

        var description = new StackPanel {
            Spacing = 2,
            Children = {
                Words(title, 13.5, bold: true),
                Words(hint, 12, subtle: true),
            },
        };
        var check = new CheckBox {
            Classes = { "quiet" },
            IsChecked = isChecked,
            IsEnabled = enabled,
            VerticalAlignment = VerticalAlignment.Top,
            Content = onToggle != null ? description : null,
        };
        if (onToggle != null) check.IsCheckedChanged += (_, _) => onToggle(check.IsChecked == true);
        else DockPanel.SetDock(check, Dock.Left);
        row.Children.Add(check);
        if (onToggle == null) row.Children.Add(description);
        return row;
    }

    Button ModeChoiceCard(string title, string desc, bool selected, Action onSelect) {
        var stack = new StackPanel { Spacing = 4 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(new TextBlock {
            Text = selected ? "●" : "○",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { selected ? "accent" : "subtle" },
        });
        head.Children.Add(Words(title, 14, bold: true));
        stack.Children.Add(head);
        var body = Words(desc, 12.5, subtle: true);
        body.Margin = new Thickness(20, 0, 0, 0);
        stack.Children.Add(body);

        var btn = new Button {
            Classes = { "choice" },
            Content = stack,
            IsEnabled = !busy,
        };
        if (selected) btn.Classes.Add("chosen");
        btn.Click += (_, _) => onSelect();
        return btn;
    }

    static Control SuccessHeader(string title) {
        var badge = new Panel {
            Width = 20, Height = 20, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Children = {
                new Ellipse { Fill = new SolidColorBrush(SuccessGreen) },
                new TextBlock {
                    Text = "✓", FontSize = 11.5, FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x19)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            },
        };
        DockPanel.SetDock(badge, Dock.Left);
        return new DockPanel { Children = { badge, Words(title, 15, bold: true) } };
    }

    static Border ErrorBanner(string message) => new() {
        Classes = { "asks" },
        Child = Words(message, 13),
    };

    static TextBlock StepTitle(string text) => Words(text, 15, bold: true);

    static TextBlock Words(string text, double size, bool subtle = false, bool bold = false) {
        var block = new TextBlock {
            Text = TextRules.KeepWords(text),
            FontSize = size,
            LineHeight = Math.Round(size * 1.5),
            TextWrapping = TextWrapping.Wrap,
        };
        if (subtle) block.Classes.Add("subtle");
        if (bold) block.FontWeight = FontWeight.SemiBold;
        return block;
    }
}
