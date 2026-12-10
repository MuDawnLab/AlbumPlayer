using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The [렉 줄이기] window, opened from the small window that comes up when a lag was judged or from the controls window:
/// explains the current stutter cause and video spec in plain language, offers 1-click
/// [렉 줄이는 설정 자동 적용] with 1-click [원래대로 되돌리기] snapshot rollback,
/// links to [직접 설정 보러 가기] and (when AI is ready) [AI로 원인 자세히 보기],
/// and, while that small window may come up, a link that turns it off (<see cref="AppSettings.LagAutoHint"/>).
/// </summary>
public sealed class LagFixWindow : ToolWindow {
    readonly TextBlock title, specLine, causeLine, helpLine, resultLine;
    readonly Button applyButton, undoButton, optionsButton, aiButton, hideButton;
    bool leaving;

    // Session-level snapshot of settings modified by [렉 줄이는 설정 자동 적용] so [원래대로 되돌리기] survives popup reopen.
    static List<(Action Restore, string Label)>? appliedSnapshot;

    public LagFixWindow(ViewerWindow viewer) : base(viewer) {
        MostOfWorkArea = 0.65;
        Title = ViewerTexts.LagFixButton.Now;

        // Header: orange dot + title
        var dot = new Ellipse {
            Width = 9, Height = 9,
            Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        title = new TextBlock {
            Text = ViewerTexts.LagFixTitle.Now,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { dot, title } };

        specLine = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 370, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
        causeLine = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 370, Margin = new Thickness(0, 4, 0, 0), LineHeight = 19 };
        helpLine = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 370, Margin = new Thickness(0, 3, 0, 0), LineHeight = 18, IsVisible = false };

        // Primary action: [렉 줄이는 설정 자동 적용] + [원래대로 되돌리기]
        applyButton = Small(ViewerTexts.LagFixApply.Now, ApplyRecommended);
        applyButton.Classes.Add("chosen");
        undoButton = Small(ViewerTexts.LagFixUndo.Now, UndoApplied);
        undoButton.IsVisible = appliedSnapshot is { Count: > 0 };
        var primaryRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 10, 0, 0), Children = { applyButton, undoButton } };

        resultLine = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 370, Margin = new Thickness(0, 6, 0, 0), LineHeight = 18, IsVisible = false };
        resultLine[!TextBlock.ForegroundProperty] = resultLine.GetResourceObservable("Accent").ToBinding();

        // Secondary actions: [직접 설정 보러 가기], [AI로 원인 자세히 보기] (only if AI is ready)
        optionsButton = Small(ViewerTexts.LagFixOpenOptions.Now, () => {
            if (!leaving) Close();
            OptionsWindow.Open(Viewer, "large.fourk", AppSettings.LightDrawing.Key);
        });
        aiButton = Small(ViewerTexts.LagFixOpenAi.Now, () => {
            if (!leaving) Close();
            Viewer.OpenLagDiagnose();
        });
        aiButton.IsVisible = AiClient.IsReady(AppState.Settings, AppState.Paths);
        var secondaryRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { optionsButton, aiButton } };

        // Bottom link: no small window when it stutters (only while it may come up).
        hideButton = new Button {
            Classes = { "plain" },
            Content = ViewerTexts.LagFixHideHint.Now,
            FontSize = 11.5,
            Padding = new Thickness(4, 2),
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
        };
        hideButton.Classes.Add("subtle");
        hideButton.Click += (_, _) => {
            AppState.Change(AppSettings.LagAutoHint, "0");
            if (!leaving) Close();
        };

        Inside = new StackPanel {
            MinWidth = 310,
            Children = { header, specLine, causeLine, helpLine, primaryRow, resultLine, secondaryRow, hideButton },
        };

        Deactivated += (_, _) => {
            if (leaving) return;
            Dispatcher.UIThread.Post(() => { if (leaving || IsActive) return; LetGoOfKeys(); Close(); }, DispatcherPriority.Background);
        };
        Closed += (_, _) => leaving = true;
    }

    protected override void Refresh(ViewerStatus s) {
        if (leaving) return;
        if (!s.VideoOn) {
            Dispatcher.UIThread.Post(() => { if (!leaving) Close(); });
            return;
        }
        // Video spec summary (e.g. 3840×2160 · 60fps · VP9)
        var specs = new List<string>();
        if (s.PictureWidth > 0 && s.PictureHeight > 0) specs.Add($"{s.PictureWidth}×{s.PictureHeight}");
        if (s.VideoFps > 0.5) specs.Add(Math.Round(s.VideoFps, 1).ToString("0.#", CultureInfo.InvariantCulture) + "fps");
        if (s.VideoCodec.Length > 0) specs.Add(CodecNames.Of(s.VideoCodec));
        if (s.VideoHdr) specs.Add("HDR");
        string specText = string.Join(" · ", specs);
        specLine.Text = specText;
        specLine.IsVisible = specText.Length > 0;

        // (Opened from the controls window, the video may not have stuttered: then it says so, and nothing was "detected".)
        title.Text = (s.Stutter.Length > 0 ? ViewerTexts.LagFixTitle : ViewerTexts.LagFixButton).Now;
        string cause = s.Stutter.Length > 0 ? s.Stutter
            : s.DroppedFrames > 0 ? ViewerTexts.LagFixDroppedOnly.Format(s.DroppedFrames)
            : ViewerTexts.LagFixNoneYet.Now;
        causeLine.Text = TextRules.KeepWords(cause);
        hideButton.IsVisible = AppState.Settings.Get(AppSettings.LagAutoHint);

        helpLine.Text = TextRules.KeepWords(s.StutterHelp);
        helpLine.IsVisible = s.StutterHelp.Length > 0;

        aiButton.IsVisible = AiClient.IsReady(AppState.Settings, AppState.Paths);
    }

    void ApplyRecommended() {
        var settings = AppState.Settings;
        var changes = new List<(Action Restore, string Label)>();

        if (!settings.Get(AppSettings.LightDrawing)) {
            AppState.Change(AppSettings.LightDrawing, "1");
            changes.Add((() => AppState.Change(AppSettings.LightDrawing, "0"), ViewerTexts.LagChangeLightDrawing.Now));
        }
        string drawSize = settings.Get(AppSettings.DrawSize);
        if (drawSize != AppSettings.FourKAuto) {
            AppState.Change(AppSettings.DrawSize, AppSettings.FourKAuto);
            changes.Add((() => AppState.Change(AppSettings.DrawSize, drawSize), ViewerTexts.LagChangeDrawSize.Now));
        }
        string drawScaler = settings.Get(AppSettings.DrawScaler);
        if (drawScaler == AppSettings.ScalerFine) {
            AppState.Change(AppSettings.DrawScaler, AppSettings.ScalerPlain);
            changes.Add((() => AppState.Change(AppSettings.DrawScaler, drawScaler), ViewerTexts.LagChangeDrawScaler.Now));
        }
        string playFps = settings.Get(AppSettings.PlayFps);
        if (playFps == AppSettings.FourKNone) {
            AppState.Change(AppSettings.PlayFps, AppSettings.FourKAuto);
            changes.Add((() => AppState.Change(AppSettings.PlayFps, playFps), ViewerTexts.LagChangePlayFps.Now));
        }
        string restOthers = settings.Get(AppSettings.RestOthers);
        if (restOthers != AppSettings.FourKAuto) {
            AppState.Change(AppSettings.RestOthers, AppSettings.FourKAuto);
            changes.Add((() => AppState.Change(AppSettings.RestOthers, restOthers), ViewerTexts.LagChangeRestOthers.Now));
        }
        if (!settings.Get(AppSettings.EaseWhenBusy)) {
            AppState.Change(AppSettings.EaseWhenBusy, "1");
            changes.Add((() => AppState.Change(AppSettings.EaseWhenBusy, "0"), ViewerTexts.LagChangeEaseBusy.Now));
        }
        if (!settings.Get(AppSettings.VideoFirst)) {
            AppState.Change(AppSettings.VideoFirst, "1");
            changes.Add((() => AppState.Change(AppSettings.VideoFirst, "0"), ViewerTexts.LagChangeVideoFirst.Now));
        }

        if (changes.Count == 0) {
            resultLine.Text = TextRules.KeepWords(ViewerTexts.LagFixAlreadyAll.Now);
            resultLine.IsVisible = true;
            undoButton.IsVisible = appliedSnapshot is { Count: > 0 };
            return;
        }

        appliedSnapshot = changes;
        string summary = string.Join(", ", changes.Select(c => c.Label));
        resultLine.Text = TextRules.KeepWords(ViewerTexts.LagFixApplied.Format(summary));
        resultLine.IsVisible = true;
        undoButton.IsVisible = true;
    }

    void UndoApplied() {
        if (appliedSnapshot == null) return;
        foreach (var (restore, _) in appliedSnapshot) restore();
        appliedSnapshot = null;
        undoButton.IsVisible = false;
        resultLine.Text = TextRules.KeepWords(ViewerTexts.LagFixUndone.Now);
        resultLine.IsVisible = true;
    }
}
