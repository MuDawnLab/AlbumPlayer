using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Pre-update "What's new" preview and one-click downloader window.
/// Shows the signed release notes, differential download size, safety assurance,
/// live download progress, and a one-click [Restart now] handoff to --apply-update.
/// </summary>
public sealed class UpdateNewsWindow : AppWindow {
    static UpdateNewsWindow? open;
    static readonly Color Green = Color.FromRgb(0x3D, 0xD6, 0x8C);

    readonly UpdatePlan plan;
    readonly string dataRoot;
    readonly TextBlock sizeText, statusText;
    readonly ProgressBar progressBar;
    readonly StackPanel progressPanel;
    readonly Button primaryButton, laterButton, pageButton;
    CancellationTokenSource? downloadStop;
    string? readyStage;
    bool downloading;

    public static void Open(Window? owner, UpdatePlan plan, string dataRoot, bool autoStart = false) {
        if (open != null) {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            if (autoStart && !open.downloading && open.readyStage == null) open.StartDownload();
            return;
        }
        open = new UpdateNewsWindow(plan, dataRoot, autoStart);
        open.Closed += (_, _) => open = null;
        if (owner != null && owner.IsVisible) {
            open.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            open.Show(owner);
        } else {
            open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            open.Show();
        }
    }

    internal UpdateNewsWindow(UpdatePlan plan, string dataRoot, bool autoStart) : base(false) {
        this.plan = plan;
        this.dataRoot = dataRoot;
        Tx.Follow(this, w => w.Title = AppEdition.DecorateTitle(GuideTexts.UpdateWindowTitle.Now));
        SetBaseSize(620, 660, 400, 420);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; OnLaterClick(); } };

        var root = new DockPanel();

        // Footer
        var footer = new WrapPanel { Margin = new Thickness(18, 10, 18, 12), ItemSpacing = 4, LineSpacing = 6 };
        primaryButton = new Button { Classes = { "plain", "chosen" }, Content = GuideTexts.UpdateNow.Now, MinHeight = 36, MinWidth = 112, Margin = new Thickness(8, 0, 0, 0) };
        primaryButton.Click += (_, _) => OnPrimaryClick();
        DockPanel.SetDock(primaryButton, Dock.Right);
        footer.Children.Add(primaryButton);

        laterButton = new Button { Classes = { "plain" }, Content = GuideTexts.UpdateLater.Now, MinHeight = 36, MinWidth = 76, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        laterButton.Click += (_, _) => OnLaterClick();
        DockPanel.SetDock(laterButton, Dock.Right);
        footer.Children.Add(laterButton);

        pageButton = new Button { Classes = { "plain" }, Content = GuideTexts.DownloadPage.Now, MinHeight = 36 };
        pageButton.Click += (_, _) => _ = Feedback.Open(NewVersion.ReleasesPage);
        DockPanel.SetDock(pageButton, Dock.Right);
        footer.Children.Add(pageButton);

        sizeText = new TextBlock {
            Text = GuideTexts.UpdateCheckingSize.Now,
            FontSize = 12.5,
            Classes = { "subtle" },
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 10, 0),
        };
        footer.Children.Insert(0, sizeText);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // Progress panel (hidden until download starts)
        statusText = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, IsIndeterminate = true };
        progressPanel = new StackPanel { Margin = new Thickness(26, 8, 26, 0), IsVisible = false, Children = { statusText, progressBar } };
        DockPanel.SetDock(progressPanel, Dock.Bottom);
        root.Children.Add(progressPanel);

        // Safety note banner
        var safeCheck = new Panel {
            Width = 20, Height = 20, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Children = {
                new Ellipse { Fill = new SolidColorBrush(Green) },
                new TextBlock {
                    Text = "✓", FontSize = 11.5, FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x19)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            },
        };
        DockPanel.SetDock(safeCheck, Dock.Left);
        var safeRow = new DockPanel {
            Children = {
                safeCheck,
                new TextBlock { Text = TextRules.KeepWords(GuideTexts.UpdateSafeNote.Now), FontSize = 13.5, LineHeight = 21, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        var safeCard = new Border { Classes = { "card" }, Margin = new Thickness(26, 8, 26, 0), Padding = new Thickness(14, 10), Child = safeRow };
        DockPanel.SetDock(safeCard, Dock.Bottom);
        root.Children.Add(safeCard);

        // Release notes content
        var page = new StackPanel { Spacing = 12, Margin = new Thickness(26, 12, 26, 20) };
        page.Children.Add(NewsPage.Section(GuideTexts.UpdateVersionOut.Format(plan.Version)));
        if (plan.Notes.Count == 0)
            page.Children.Add(NewsPage.Story(GuideTexts.UpdateNoNotes.Format(plan.Version), ""));
        foreach (var note in plan.Notes) {
            if (note.Version != plan.Version) page.Children.Add(NewsPage.Section(L.P("버전 ", "Version ") + note.Version));
            string summary = PickNoteText(note.SummaryKo, note.SummaryEn);
            if (summary.Length > 0) page.Children.Add(new TextBlock { Text = TextRules.KeepWords(summary),
                FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            Control Item(UpdateNoteItem item, bool lead) => NewsPage.Story(PickNoteText(item.TitleKo, item.TitleEn),
                PickNoteText(item.TextKo, item.TextEn), PickNoteText(item.TryKo, item.TryEn), item.Keys, lead);
            var star = note.Items.FirstOrDefault(item => item.Star) ?? note.Items.FirstOrDefault();
            if (star != null) page.Children.Add(Item(star, true));
            foreach (var group in note.Items.Where(item => item != star).GroupBy(item => item.Group.ToLowerInvariant())) {
                page.Children.Add(NewsPage.Section(group.Key switch {
                    "new" => GuideTexts.UpdateGroupNew.Now, "fixed" => GuideTexts.UpdateGroupFixed.Now,
                    "better" => GuideTexts.UpdateGroupBetter.Now, _ => L.P("알림", "Notice")
                }));
                foreach (var item in group) page.Children.Add(Item(item, false));
            }
        }
        root.Children.Add(new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Body = root;

        var sizeStop = new CancellationTokenSource();
        Closed += (_, _) => {
            sizeStop.Cancel();
            sizeStop.Dispose();
            downloadStop?.Cancel();
            downloadStop?.Dispose();
            downloadStop = null;
        };

        Opened += async (_, _) => {
            if (autoStart) StartDownload();
            try {
                long bytes = await AppUpdater.DownloadSizeAsync(plan, dataRoot, sizeStop.Token);
                sizeText.Text = bytes > 0 ? GuideTexts.UpdateDownloadSize.Format(FileTexts.Bytes(bytes)) : GuideTexts.UpdateAlreadyDownloaded.Now;
            } catch (OperationCanceledException) { }
            catch (Exception) { sizeText.Text = ""; }
        };
    }

    static string PickNoteText(string ko, string en) => (L.Korean && ko.Length > 0) || en.Length == 0 ? ko : en;

    void OnPrimaryClick() {
        if (readyStage != null) {
            try {
                primaryButton.IsEnabled = false;
                AppUpdater.StartApply(readyStage, dataRoot);
                AlbumPlayerApp.RequestUpdateShutdown();
            } catch (Exception problem) {
                ErrorLog.Serious("Starting update helper failed", problem);
                primaryButton.IsEnabled = true;
                statusText.Text = TextRules.KeepWords(GuideTexts.UpdateFailedDownload.Now);
            }
            return;
        }
        if (!downloading) StartDownload();
    }

    void OnLaterClick() {
        if (downloading) {
            downloadStop?.Cancel();
            return;
        }
        Close();
    }

    async void StartDownload() {
        if (downloading || readyStage != null) return;
        downloading = true;
        downloadStop?.Dispose();
        downloadStop = new CancellationTokenSource();
        var token = downloadStop.Token;

        progressPanel.IsVisible = true;
        progressBar.IsVisible = true;
        progressBar.IsIndeterminate = true;
        statusText.Text = GuideTexts.UpdatePreparing.Now;
        primaryButton.IsEnabled = false;
        laterButton.Content = L.P("취소", "Cancel");

        try {
            string stage = await AppUpdater.PrepareAsync(plan, dataRoot, (done, total) => {
                Dispatcher.UIThread.Post(() => {
                    if (!downloading) return;
                    if (total > 0) {
                        progressBar.IsIndeterminate = false;
                        int pct = (int)Math.Clamp(done * 100L / total, 0, 100);
                        progressBar.Value = pct;
                        statusText.Text = GuideTexts.UpdateDownloading.Format(FileTexts.Bytes(done), FileTexts.Bytes(total), pct);
                    } else {
                        progressBar.IsIndeterminate = false;
                        progressBar.Value = 100;
                        statusText.Text = GuideTexts.UpdateAlreadyDownloaded.Now;
                    }
                });
            }, token);

            downloading = false;
            readyStage = stage;
            progressBar.IsIndeterminate = false;
            progressBar.Value = 100;
            statusText.Text = TextRules.KeepWords(GuideTexts.UpdateReadyToRestart.Now);
            primaryButton.Content = GuideTexts.UpdateRestartNow.Now;
            primaryButton.IsEnabled = true;
            laterButton.Content = GuideTexts.UpdateLater.Now;
        } catch (OperationCanceledException) {
            downloading = false;
            progressPanel.IsVisible = false;
            primaryButton.Content = GuideTexts.UpdateNow.Now;
            primaryButton.IsEnabled = true;
            laterButton.Content = GuideTexts.UpdateLater.Now;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            downloading = false;
            progressBar.IsVisible = false;
            statusText.Text = TextRules.KeepWords(GuideTexts.UpdateFailedDownload.Now);
            primaryButton.Content = GuideTexts.UpdateRetry.Now;
            primaryButton.IsEnabled = true;
            laterButton.Content = GuideTexts.UpdateLater.Now;
        }
    }
}
