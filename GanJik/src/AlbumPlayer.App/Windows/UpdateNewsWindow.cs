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

    UpdateNewsWindow(UpdatePlan plan, string dataRoot, bool autoStart) : base(false) {
        this.plan = plan;
        this.dataRoot = dataRoot;
        Tx.Follow(this, w => w.Title = AppEdition.DecorateTitle(GuideTexts.UpdateWindowTitle.Now));
        SetBaseSize(620, 660, 400, 420);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; OnLaterClick(); } };

        var root = new DockPanel();

        // Header
        var head = new StackPanel { Margin = new Thickness(26, 14, 26, 12), Spacing = 4 };
        var ver = new TextBlock { Text = GuideTexts.UpdateVersionOut.Format(plan.Version), FontSize = 14, FontWeight = FontWeight.SemiBold };
        ver.Classes.Add("accent");
        head.Children.Add(ver);
        head.Children.Add(new TextBlock { Text = TextRules.KeepWords(GuideTexts.UpdateHeadline.Now), FontSize = 22, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        if (plan.Notes.Count > 0) {
            string summary = PickNoteText(plan.Notes[0].SummaryKo, plan.Notes[0].SummaryEn);
            if (summary.Length > 0)
                head.Children.Add(new TextBlock { Text = TextRules.KeepWords(summary), FontSize = 14.5, LineHeight = 22, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        }
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // Footer
        var footer = new DockPanel { Margin = new Thickness(26, 12, 26, 18), LastChildFill = true };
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
        footer.Children.Add(sizeText);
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
        var page = new StackPanel { Spacing = 10, Margin = new Thickness(26, 4, 26, 12) };
        if (plan.Notes.Count == 0) {
            page.Children.Add(new Border {
                Classes = { "card" },
                Child = new TextBlock { Text = TextRules.KeepWords(GuideTexts.UpdateNoNotes.Format(plan.Version)), FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap },
            });
        } else {
            bool several = plan.Notes.Count > 1;
            foreach (var note in plan.Notes) {
                if (several) {
                    page.Children.Add(new TextBlock {
                        Text = L.P("버전 ", "Version ") + note.Version,
                        FontSize = 18,
                        FontWeight = FontWeight.Bold,
                        Margin = new Thickness(0, note == plan.Notes[0] ? 2 : 16, 0, 2),
                    });
                    if (note != plan.Notes[0]) {
                        string past = PickNoteText(note.SummaryKo, note.SummaryEn);
                        if (past.Length > 0)
                            page.Children.Add(new TextBlock { Text = TextRules.KeepWords(past), FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap });
                    }
                }
                AddGroup(page, note, "new", GuideTexts.UpdateGroupNew.Now);
                AddGroup(page, note, "better", GuideTexts.UpdateGroupBetter.Now);
                AddGroup(page, note, "fixed", GuideTexts.UpdateGroupFixed.Now);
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

    static string PickNoteText(string ko, string en) => L.Korean ? ko : (en.Length > 0 ? en : ko);

    static void AddGroup(StackPanel page, UpdateReleaseNote note, string group, string label) {
        var items = note.Items.Where(i => string.Equals(i.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        if (items.Count == 0) return;
        var heading = new TextBlock { Text = label, FontSize = 13.5, FontWeight = FontWeight.Bold, Margin = new Thickness(2, 8, 0, 0) };
        heading.Classes.Add("accent");
        page.Children.Add(heading);
        foreach (var item in items) {
            var stack = new StackPanel { Spacing = 6 };
            stack.Children.Add(new TextBlock {
                Text = TextRules.KeepWords(PickNoteText(item.TitleKo, item.TitleEn)),
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            string body = PickNoteText(item.TextKo, item.TextEn);
            if (body.Length > 0) {
                stack.Children.Add(new TextBlock {
                    Text = TextRules.KeepWords(body),
                    FontSize = 13.5,
                    LineHeight = 22,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "subtle" },
                });
            }
            if (item.Keys.Length > 0) {
                var keys = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(0, 2, 0, 0) };
                foreach (string key in item.Keys) keys.Children.Add(OptionsWindow.KeyChip(key));
                stack.Children.Add(keys);
            }
            page.Children.Add(new Border { Classes = { "card" }, Child = stack });
        }
    }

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
