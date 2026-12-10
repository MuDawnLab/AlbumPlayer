using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Shown when ejecting an external drive fails because something is still using it.
/// Lists Explorer windows, user apps (from Kernel-PnP Event 225), SMB shares, and protected system items,
/// lets the user close/disconnect safe items, and retry ejecting in one click.
/// </summary>
public sealed class EjectBlockedWindow : AppWindow {
    static readonly Dictionary<string, EjectBlockedWindow> openByDevice = new(StringComparer.OrdinalIgnoreCase);

    readonly Catalog catalog;
    readonly DriveDevice device;
    readonly string driveName;
    readonly TextBlock heading = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
    readonly TextBlock feedback = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 19, IsVisible = false };
    readonly StackPanel itemsPanel = new() { Spacing = 8 };
    readonly Button refreshBtn, retryEjectBtn, closeBtn;
    CancellationTokenSource? scanCts;
    bool closed, ejecting;
    LocalText headingTemplate = DriveTexts.BlockedHeadingScanning;
    IReadOnlyList<DriveBlocker>? lastBlockers;

    public static void Open(Window? owner, Catalog catalog, DriveDevice device) {
        if (openByDevice.TryGetValue(device.Id, out var existing) && !existing.closed) {
            existing.Activate();
            existing.Scan();
            return;
        }
        var win = new EjectBlockedWindow(catalog, device);
        openByDevice[device.Id] = win;
        if (owner != null) { win.WindowStartupLocation = WindowStartupLocation.CenterOwner; win.Show(owner); }
        else win.Show();
    }

    EjectBlockedWindow(Catalog catalog, DriveDevice device) : base(false) {
        this.catalog = catalog;
        this.device = device;
        driveName = catalog.NameOf(device);
        Tx.Follow(this, w => {
            w.Title = DriveTexts.BlockedTitle.Now;
            heading.Text = TextRules.KeepWords(headingTemplate.Format(driveName));
            if (lastBlockers != null) RenderBlockers(lastBlockers);
        });
        SetBaseSize(580, 440, 400, 320);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };

        refreshBtn = new Button { Classes = { "plain" }, MinHeight = 32, Padding = new Thickness(12, 3) }.Label(DriveTexts.BlockerRefresh);
        refreshBtn.Click += (_, _) => Scan();
        retryEjectBtn = new Button { Classes = { "plain", "chosen" }, MinHeight = 32, Padding = new Thickness(14, 3) };
        Tx.Follow(retryEjectBtn, b => b.Content = (ejecting ? DriveTexts.BlockerRetryEjecting : DriveTexts.BlockerRetryEject).Now);
        retryEjectBtn.Click += (_, _) => RetryEject();
        closeBtn = new Button { Classes = { "plain" }, MinHeight = 32, Padding = new Thickness(12, 3), IsCancel = true }.Label(Texts.Close);
        closeBtn.Click += (_, _) => Close();

        var bottom = new WrapPanel {
            ItemSpacing = 8, LineSpacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 8, 16, 14),
            Children = { refreshBtn, retryEjectBtn, closeBtn },
        };
        DockPanel.SetDock(bottom, Dock.Bottom);

        var header = new StackPanel { Spacing = 6, Margin = new Thickness(16, 14, 16, 8), Children = { heading, feedback } };
        DockPanel.SetDock(header, Dock.Top);

        var scroll = new ScrollViewer {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border { Padding = new Thickness(16, 4, 16, 12), Child = itemsPanel },
        };

        Body = new DockPanel { LastChildFill = true, Children = { header, bottom, scroll } };
        Closed += (_, _) => {
            closed = true;
            scanCts?.Cancel();
            scanCts?.Dispose();
            if (openByDevice.TryGetValue(device.Id, out var current) && ReferenceEquals(current, this))
                openByDevice.Remove(device.Id);
        };

        Scan();
    }

    void SetFeedback(string? text, bool subtle = false) {
        feedback.Text = TextRules.KeepWords(text ?? "");
        feedback.IsVisible = !string.IsNullOrEmpty(text);
        feedback.Classes.Set("subtle", subtle);
    }

    void Scan() {
        scanCts?.Cancel();
        scanCts?.Dispose();
        scanCts = new CancellationTokenSource();
        var ct = scanCts.Token;

        headingTemplate = DriveTexts.BlockedHeadingScanning;
        lastBlockers = null;
        heading.Text = TextRules.KeepWords(headingTemplate.Format(driveName));
        refreshBtn.IsEnabled = false;
        itemsPanel.Children.Clear();

        _ = Task.Run(() => DriveLockFinder.FindAsync(device.Letters, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || scanCts?.Token != ct) return;
            refreshBtn.IsEnabled = !ejecting;
            IReadOnlyList<DriveBlocker> list = t.IsCompletedSuccessfully ? t.Result : [];
            lastBlockers = list;
            RenderBlockers(list);
        }), TaskScheduler.Default);
    }

    void RenderBlockers(IReadOnlyList<DriveBlocker> list) {
        itemsPanel.Children.Clear();
        if (list.Count == 0) {
            headingTemplate = DriveTexts.BlockedHeadingNone;
            heading.Text = TextRules.KeepWords(headingTemplate.Format(driveName));
            ShowEmptyCard();
            return;
        }
        headingTemplate = DriveTexts.BlockedHeadingFound;
        heading.Text = TextRules.KeepWords(headingTemplate.Format(driveName));
        foreach (var blocker in list) itemsPanel.Children.Add(MakeCard(blocker));
    }

    Border MakeCardShell(Control child) {
        var card = new Border {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9),
            Child = child,
        };
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Panel").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("Line").ToBinding();
        return card;
    }

    void ShowEmptyCard() {
        var body = new TextBlock {
            Text = TextRules.KeepWords(DriveTexts.BlockedNoneBody.Now),
            FontSize = 13, LineHeight = 20, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" },
        };
        var rowStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var shareBtn = new Button {
            Classes = { "plain" }, MinHeight = 30, Padding = new Thickness(12, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = DriveTexts.BlockerDisconnectShare.Now,
        };
        shareBtn.Click += (_, _) => RunDisconnectShares(shareBtn, rowStatus);
        itemsPanel.Children.Add(MakeCardShell(new StackPanel { Spacing = 8, Children = { body, shareBtn, rowStatus } }));
    }

    static readonly object ShareArmed = new();

    Border MakeCard(DriveBlocker blocker) {
        var title = new TextBlock { FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var detail = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var rowStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        Button? actionBtn = null;

        switch (blocker.Kind) {
            case DriveBlockerKind.ExplorerWindow: {
                title.Text = DriveTexts.BlockerExplorer.Now;
                detail.Text = blocker.Detail;
                detail.IsVisible = blocker.Detail.Length > 0;
                var btn = actionBtn = new Button {
                    Classes = { "plain" }, MinHeight = 30, Padding = new Thickness(10, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = DriveTexts.BlockerExplorerClose.Now,
                };
                btn.Click += (_, _) => {
                    btn.IsEnabled = false;
                    rowStatus.Text = DriveTexts.BlockerStatusClosing.Now;
                    rowStatus.Classes.Set("subtle", true);
                    rowStatus.IsVisible = true;
                    _ = Task.Run(() => DriveLockFinder.CloseExplorerWindowAsync(blocker.WindowHandle)).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                        if (closed) return;
                        bool ok = t.IsCompletedSuccessfully && t.Result;
                        rowStatus.Text = (ok ? DriveTexts.BlockerStatusClosed : DriveTexts.BlockerStatusFailed).Now;
                        rowStatus.Classes.Set("subtle", ok);
                        btn.IsEnabled = !ok;
                    }), TaskScheduler.Default);
                };
                break;
            }
            case DriveBlockerKind.Process: {
                title.Text = DriveTexts.BlockerProcessLine.Format(blocker.Name, blocker.ProcessId);
                detail.Text = blocker.Detail;
                detail.IsVisible = blocker.Detail.Length > 0;
                bool needsForce = false;
                var btn = actionBtn = new Button {
                    Classes = { "plain" }, MinHeight = 30, Padding = new Thickness(10, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = DriveTexts.BlockerClose.Now,
                };
                btn.Click += (_, _) => {
                    btn.IsEnabled = false;
                    rowStatus.Text = DriveTexts.BlockerStatusClosing.Now;
                    rowStatus.Classes.Set("subtle", true);
                    rowStatus.IsVisible = true;
                    bool forceNow = needsForce;
                    _ = Task.Run(() => forceNow
                        ? Task.FromResult(DriveLockFinder.ForceKillProcess(blocker))
                        : DriveLockFinder.TryCloseProcessAsync(blocker)).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                        if (closed) return;
                        var res = t.IsCompletedSuccessfully ? t.Result : CloseProcessResult.Failed;
                        if (res == CloseProcessResult.Closed) {
                            rowStatus.Text = DriveTexts.BlockerStatusClosed.Now;
                            rowStatus.Classes.Set("subtle", true);
                            btn.IsEnabled = false;
                        } else if (res == CloseProcessResult.StillRunning) {
                            needsForce = true;
                            rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerStatusStillRunning.Now);
                            rowStatus.Classes.Set("subtle", false);
                            btn.Content = DriveTexts.BlockerForceKill.Now;
                            btn.IsEnabled = true;
                        } else if (res == CloseProcessResult.AccessDenied) {
                            rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerStatusDenied.Now);
                            rowStatus.Classes.Set("subtle", false);
                            btn.IsEnabled = true;
                        } else {
                            rowStatus.Text = DriveTexts.BlockerStatusFailed.Now;
                            rowStatus.Classes.Set("subtle", false);
                            btn.IsEnabled = true;
                        }
                    }), TaskScheduler.Default);
                };
                break;
            }
            case DriveBlockerKind.NetworkShare: {
                title.Text = DriveTexts.BlockerNetworkTitle.Now;
                if (blocker.OpenFileCount > 0) {
                    detail.Text = DriveTexts.BlockerNetworkOpenFiles.Format(blocker.OpenFileCount, blocker.Detail);
                } else if (blocker.Name.Length > 0) {
                    detail.Text = DriveTexts.BlockerNetworkShareName.Format(blocker.Name);
                } else {
                    detail.Text = TextRules.KeepWords(DriveTexts.BlockerNetworkHint.Now);
                }
                detail.IsVisible = true;
                var btn = actionBtn = new Button {
                    Classes = { "plain" }, MinHeight = 30, Padding = new Thickness(10, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = DriveTexts.BlockerDisconnectShare.Now,
                };
                btn.Click += (_, _) => RunDisconnectShares(btn, rowStatus);
                break;
            }
            case DriveBlockerKind.SystemProtected: {
                title.Text = DriveTexts.BlockerSystemTitle.Format(blocker.Name, blocker.ProcessId);
                detail.Text = TextRules.KeepWords(DriveTexts.BlockerSystemNote.Now);
                detail.IsVisible = true;
                break;
            }
        }

        var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, detail, rowStatus } };
        var dock = new DockPanel { LastChildFill = true };
        if (actionBtn != null) {
            actionBtn.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(actionBtn, Dock.Right);
            dock.Children.Add(actionBtn);
        }
        dock.Children.Add(left);
        return MakeCardShell(dock);
    }

    void RunDisconnectShares(Button btn, TextBlock rowStatus) {
        // Cutting a share closes files another PC has open, so the first click only explains that; the second one cuts.
        if (!ReferenceEquals(btn.Tag, ShareArmed)) {
            btn.Tag = ShareArmed;
            btn.Content = DriveTexts.BlockerDisconnectShareAnyway.Now;
            rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerShareWarn.Now);
            rowStatus.Classes.Set("subtle", false);
            rowStatus.IsVisible = true;
            return;
        }
        btn.Tag = null;
        btn.Content = DriveTexts.BlockerDisconnectShare.Now;
        btn.IsEnabled = false;
        rowStatus.Text = DriveTexts.BlockerStatusClosing.Now;
        rowStatus.Classes.Set("subtle", true);
        rowStatus.IsVisible = true;
        _ = Task.Run(() => DriveLockFinder.DisconnectNetworkSharesAsync(device.Letters)).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed) return;
            var res = t.IsCompletedSuccessfully ? t.Result : DisconnectShareResult.Failed;
            if (res == DisconnectShareResult.Done) {
                rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerShareDisconnected.Now);
                rowStatus.Classes.Set("subtle", true);
                btn.IsEnabled = true;
            } else if (res == DisconnectShareResult.Cancelled) {
                rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerShareCancelled.Now);
                rowStatus.Classes.Set("subtle", true);
                btn.IsEnabled = true;
            } else {
                rowStatus.Text = TextRules.KeepWords(DriveTexts.BlockerShareFailed.Now);
                rowStatus.Classes.Set("subtle", false);
                btn.IsEnabled = true;
            }
        }), TaskScheduler.Default);
    }

    void RetryEject() {
        if (ejecting) return;
        ejecting = true;
        retryEjectBtn.IsEnabled = false;
        refreshBtn.IsEnabled = false;
        retryEjectBtn.Content = DriveTexts.BlockerRetryEjecting.Now;
        SetFeedback(null);

        catalog.Eject(device).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed) return;
            ejecting = false;
            retryEjectBtn.IsEnabled = true;
            refreshBtn.IsEnabled = true;
            retryEjectBtn.Content = DriveTexts.BlockerRetryEject.Now;

            if (!t.IsCompletedSuccessfully) {
                SetFeedback(DriveTexts.EjectRefused.Now);
                return;
            }
            var state = t.Result;
            if (state.Phase == EjectPhase.Done) {
                if (Owner is AppWindow ownerApp) {
                    ownerApp.Notices.Show(new Notice(DriveTexts.EjectedNamed.Format(state.Name), null, NoticeKind.Done) { Seconds = 6 });
                }
                catalog.ForgetEnded();
                Close();
                return;
            }
            SetFeedback(state.Why);
            // Re-scan to pick up any fresh Kernel-PnP Event 225 from the eject attempt just made.
            Scan();
        }), TaskScheduler.Default);
    }
}
