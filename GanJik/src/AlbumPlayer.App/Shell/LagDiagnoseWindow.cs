using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// One-click AI lag / stutter diagnosis window (Feature 3). Sends ONLY technical playback info (codec, resolution,
/// fps, hwdec, drive kind, lag settings) — NEVER file names, folder paths, or drive labels — and lets the user apply
/// recommended settings in one click.
/// </summary>
public sealed class LagDiagnoseWindow : AppWindow {
    readonly LagDiagnoseInfo info;
    readonly TextBlock statusText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 };
    readonly StackPanel proposalsPanel = new() { Spacing = 6, IsVisible = false };
    readonly Button applyBtn, retryBtn, aiSettingsBtn;
    IReadOnlyList<SettingProposal> proposals = [];
    CancellationTokenSource? cts;
    bool closed, applied;
    LocalText? liveStatus;

    public static void Open(Window? owner, LagDiagnoseInfo info) {
        var win = new LagDiagnoseWindow(info);
        if (owner != null) { win.WindowStartupLocation = WindowStartupLocation.CenterOwner; win.Show(owner); }
        else win.Show();
    }

    LagDiagnoseWindow(LagDiagnoseInfo info) : base(false) {
        this.info = info;
        Tx.Follow(this, w => w.Title = AiConnectTexts.LagTitle.Now);
        SetBaseSize(580, 480, 400, 320);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };

        var sentHeader = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Classes = { "subtle" } }.Text(AiConnectTexts.LagSendingNote);
        var sentBody = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 19, Classes = { "subtle" } };
        Tx.Follow(sentBody, t => t.Text = TextRules.KeepWords(info.SummaryText()));
        var sentCard = new Border {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9),
            Child = new StackPanel { Spacing = 4, Children = { sentHeader, sentBody } },
        };
        sentCard[!Border.BackgroundProperty] = sentCard.GetResourceObservable("Panel").ToBinding();
        sentCard[!Border.BorderBrushProperty] = sentCard.GetResourceObservable("Line").ToBinding();

        applyBtn = new Button { Classes = { "plain", "chosen" }, MinHeight = 32, Padding = new Thickness(14, 3), IsVisible = false };
        Tx.Follow(applyBtn, b => b.Content = (applied ? AiConnectTexts.LagApplied : AiConnectTexts.LagApply).Now);
        applyBtn.Click += (_, _) => Apply();
        retryBtn = new Button { Classes = { "plain" }, MinHeight = 32, Padding = new Thickness(12, 3) }.Label(AiConnectTexts.LagRetry);
        retryBtn.Click += (_, _) => RunDiagnosis();
        aiSettingsBtn = new Button { Classes = { "plain" }, MinHeight = 32, Padding = new Thickness(12, 3), IsVisible = false }.Label(AiConnectTexts.OpenSettings);
        aiSettingsBtn.Click += (_, _) => { Close(); OptionsWindow.Open(Owner as Window, "ai"); };
        var closeBtn = new Button { Classes = { "plain" }, MinHeight = 32, Padding = new Thickness(12, 3), IsCancel = true }.Label(Texts.Close);
        closeBtn.Click += (_, _) => Close();
        Tx.Follow(statusText, t => { if (liveStatus is { } ls) t.Text = TextRules.KeepWords(ls.Now); });

        var bottom = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 16, 14), Children = { aiSettingsBtn, applyBtn, retryBtn, closeBtn } };
        DockPanel.SetDock(bottom, Dock.Bottom);

        var content = new StackPanel { Spacing = 12, Margin = new Thickness(16, 14, 16, 8), Children = { sentCard, statusText, proposalsPanel } };
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = content };

        Body = new DockPanel { LastChildFill = true, Children = { bottom, scroll } };
        Closed += (_, _) => { closed = true; cts?.Cancel(); };

        RunDiagnosis();
    }

    void RunDiagnosis() {
        cts?.Cancel();
        applied = false;
        proposals = [];
        proposalsPanel.Children.Clear();
        proposalsPanel.IsVisible = false;
        applyBtn.IsVisible = false;

        if (!AiClient.IsReady(AppState.Settings, AppState.Paths)) {
            liveStatus = AiConnectTexts.LagNeedAi;
            statusText.Text = TextRules.KeepWords(AiConnectTexts.LagNeedAi.Now);
            statusText.Classes.Set("subtle", true);
            statusText.Classes.Set("accent", false);
            aiSettingsBtn.IsVisible = true;
            retryBtn.IsVisible = false;
            return;
        }

        aiSettingsBtn.IsVisible = false;
        retryBtn.IsVisible = true;
        retryBtn.IsEnabled = false;
        liveStatus = AiConnectTexts.LagAnalyzing;
        statusText.Text = AiConnectTexts.LagAnalyzing.Now;
        statusText.Classes.Set("subtle", true);
        statusText.Classes.Set("accent", false);

        cts = new CancellationTokenSource();
        var ct = cts.Token;
        var settings = AppState.Settings;
        var cfg = AiClient.CurrentConfig(settings, AppState.Paths);
        _ = Task.Run(() => AiAssistant.DiagnoseLagAsync(info, settings, cfg, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || cts?.Token != ct) return;
            retryBtn.IsEnabled = true;
            if (!t.IsCompletedSuccessfully) {
                liveStatus = t.IsCanceled ? AiConnectTexts.LagCancelled : null;
                statusText.Classes.Set("subtle", false);
                statusText.Text = TextRules.KeepWords(t.IsCanceled
                    ? AiConnectTexts.LagCancelled.Now
                    : FriendlyError.Explain(t.Exception));
                if (!t.IsCanceled) aiSettingsBtn.IsVisible = true;
                return;
            }
            var res = t.Result;
            liveStatus = null;
            if (!res.Ok) {
                statusText.Text = TextRules.KeepWords(res.Error);
                statusText.Classes.Set("subtle", false);
                aiSettingsBtn.IsVisible = true;
                return;
            }
            statusText.Text = TextRules.KeepWords(res.Answer);
            statusText.Classes.Set("subtle", false);
            proposals = res.Changes;
            if (proposals.Count > 0) {
                foreach (var p in proposals) {
                    var prop = p;
                    var line = new TextBlock {
                        TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19,
                    };
                    Tx.Follow(line, tb => tb.Text = $"• {prop.Def.Title.Now}: {prop.CurrentDisplay} → {prop.ProposedDisplay}" + (prop.Reason.Length > 0 ? $" ({prop.Reason})" : ""));
                    proposalsPanel.Children.Add(line);
                }
                proposalsPanel.IsVisible = true;
                applyBtn.IsVisible = true;
                applyBtn.IsEnabled = true;
                applyBtn.Content = AiConnectTexts.LagApply.Now;
            }
        }), TaskScheduler.Default);
    }

    void Apply() {
        foreach (var p in proposals) AppState.Change(p.Def, p.RawValue);
        applied = true;
        applyBtn.IsEnabled = false;
        applyBtn.Content = AiConnectTexts.LagApplied.Now;
    }
}
