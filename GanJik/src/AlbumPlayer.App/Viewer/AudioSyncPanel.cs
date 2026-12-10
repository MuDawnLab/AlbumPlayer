using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// Compact non-blocking panel for adjusting video audio sync: quick step buttons, direct numeric input with wheel
/// fine-tuning, 2-tap automatic timing alignment, and lossless stream-copy export (-itsoffset + -c copy).
/// </summary>
public sealed class AudioSyncPanel : ToolWindow {
    public const double PanelWidth = 372;

    enum TapStage { Off, Step1, Step2 }

    readonly StackPanel rows;
    readonly TextBlock statusText;
    readonly TextBox delayBox;
    readonly Button minusBig, minusSmall, plusSmall, plusBig, resetButton;
    readonly Button tapToggleButton, tapSceneFirstButton, tapSoundFirstButton, tapSecondButton, tapCancelButton;
    readonly Border tapCard;
    readonly TextBlock tapGuideText;
    readonly StackPanel tapStep1Row, tapStep2Row;
    readonly Button saveButton;
    readonly TextBlock saveHint;

    double lastDelay = double.NaN;
    string lastPath = "";
    bool saving;
    TapStage tapStage = TapStage.Off;
    bool tapSceneFirst;
    long tapStartTicks;

    bool moved, following;
    (int Right, int Bottom)? apart;
    bool followAsked;

    protected override void WidthLimited(double most) {
        rows.Width = Math.Max(220, Math.Min(PanelWidth - 24, most));
    }

    public AudioSyncPanel(ViewerWindow viewer) : base(viewer) {
        Title = ViewerTexts.SoundSyncOpen.Now;
        MostOfWorkArea = 0.65;
        rows = new StackPanel { Width = PanelWidth - 24, Spacing = 8 };

        // Header: draggable grip, back to controls, close.
        var head = new DockPanel { LastChildFill = true };
        var close = Small("✕", Close);
        Button? backButton = null;
        var back = Small(ViewerTexts.BackToMenu.Now, () => {
            var place = Position;
            var pointer = backButton is { } b ? b.PointToScreen(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2)) : place;
            Close();
            Viewer.ShowControlsAt(place, pointer);
        });
        backButton = back;
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(back, Dock.Right);
        back.Margin = new Thickness(0, 0, 4, 0);
        head.Children.Add(close);
        head.Children.Add(back);
        var grip = new Border {
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new TextBlock { Text = "⠿  " + ViewerTexts.SoundSyncOpen.Now, FontWeight = FontWeight.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
        };
        grip.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { moved = true; BeginMoveDrag(e); } };
        head.Children.Add(grip);
        rows.Children.Add(head);

        // Intuitive current sync direction readout.
        statusText = new TextBlock {
            FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 0, 2, 0),
        };
        rows.Children.Add(statusText);

        // Manual controls: -0.5, -0.1, [ 0.00 ] s, +0.1, +0.5, Reset.
        minusBig = Small("-0.5", () => Step(-0.5));
        ToolTip.SetTip(minusBig, TextRules.KeepWords(L.P("소리를 0.5초 앞당겨요 (소리가 화면보다 늦을 때)", "Advance sound by 0.5 s (when sound is behind the picture)")));
        minusSmall = Small("-0.1", () => Step(-0.1));
        ToolTip.SetTip(minusSmall, TextRules.KeepWords(L.P("소리를 0.1초 앞당겨요 (소리가 화면보다 늦을 때)", "Advance sound by 0.1 s (when sound is behind the picture)")));
        plusSmall = Small("+0.1", () => Step(0.1));
        ToolTip.SetTip(plusSmall, TextRules.KeepWords(L.P("소리를 0.1초 늦춰요 (소리가 화면보다 빠를 때)", "Delay sound by 0.1 s (when sound is ahead of the picture)")));
        plusBig = Small("+0.5", () => Step(0.5));
        ToolTip.SetTip(plusBig, TextRules.KeepWords(L.P("소리를 0.5초 늦춰요 (소리가 화면보다 빠를 때)", "Delay sound by 0.5 s (when sound is ahead of the picture)")));
        resetButton = Small(ViewerTexts.SoundSyncReset.Now, () => Apply(0));

        delayBox = NumberBox(68, CommitBox, ViewerTexts.SoundSyncInputName.Now);
        delayBox.MaxLength = 10;
        delayBox.HorizontalContentAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(delayBox, TextRules.KeepWords(ViewerTexts.SoundSyncInputTip.Now));
        delayBox.AddHandler(PointerWheelChangedEvent, (_, e) => {
            if (!delayBox.IsEnabled || Math.Abs(e.Delta.Y) < 0.01) return;
            Step(e.Delta.Y > 0 ? 0.05 : -0.05);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var unit = new TextBlock {
            Text = ViewerTexts.SoundSyncUnit.Now, FontSize = 12.5, Classes = { "subtle" },
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-2, 0, 2, 0),
        };

        var controlsRow = new WrapPanel {
            Orientation = Orientation.Horizontal, ItemSpacing = 4, LineSpacing = 4,
            Children = { minusBig, minusSmall, delayBox, unit, plusSmall, plusBig, resetButton },
        };
        rows.Children.Add(controlsRow);

        // 2-tap automatic alignment section.
        tapToggleButton = Small(ViewerTexts.SoundSyncTapStart.Now, ToggleTapMode);
        tapGuideText = new TextBlock {
            Text = TextRules.KeepWords(ViewerTexts.SoundSyncTapGuide.Now),
            FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap,
        };
        tapSceneFirstButton = Small(ViewerTexts.SoundSyncTapSceneFirst.Now, () => BeginTapStep2(sceneFirst: true));
        tapSceneFirstButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        tapSoundFirstButton = Small(ViewerTexts.SoundSyncTapSoundFirst.Now, () => BeginTapStep2(sceneFirst: false));
        tapSoundFirstButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        tapStep1Row = new StackPanel { Spacing = 4, Children = { tapSceneFirstButton, tapSoundFirstButton } };

        tapSecondButton = Small("", FinishTapStep2);
        tapSecondButton.Classes.Add("chosen");
        tapSecondButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        tapStep2Row = new StackPanel { Spacing = 4, IsVisible = false, Children = { tapSecondButton } };

        tapCancelButton = Small(ViewerTexts.Cancel.Now, () => SetTapStage(TapStage.Off));
        tapCancelButton.HorizontalAlignment = HorizontalAlignment.Right;

        tapCard = new Border {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 7, 8, 7), IsVisible = false,
            Child = new StackPanel { Spacing = 6, Children = { tapGuideText, tapStep1Row, tapStep2Row, tapCancelButton } },
        };
        tapCard[!Border.BorderBrushProperty] = tapCard.GetResourceObservable("Line").ToBinding();
        rows.Children.Add(tapToggleButton);
        rows.Children.Add(tapCard);

        // Lossless save as new file section.
        saveButton = Small(ViewerTexts.SoundSyncSave.Now, SaveSyncedCopy);
        saveButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(saveButton, TextRules.KeepWords(ViewerTexts.SoundSyncSaveTip.Now));
        saveHint = new TextBlock {
            Text = TextRules.KeepWords(ViewerTexts.SoundSyncSaveHint.Now),
            FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, -4, 2, 0),
        };
        rows.Children.Add(saveButton);
        rows.Children.Add(saveHint);

        Inside = rows;

        PositionChanged += (_, _) => { if (following) return; NoteApart(); if (moved) RememberPlace(); };
        void Moved(object? sender, EventArgs e) => FollowSoon();
        void Changed(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == ClientSizeProperty) FollowSoon(); }
        void Shown() => FollowSoon();
        viewer.PositionChanged += Moved;
        viewer.PropertyChanged += Changed;
        viewer.ShownStateChanged += Shown;
        Closed += (_, _) => { viewer.PositionChanged -= Moved; viewer.PropertyChanged -= Changed; viewer.ShownStateChanged -= Shown; };
    }

    void Step(double delta) {
        if (!Viewer.Status.Motion || !Viewer.Status.HasSound) return;
        double next = Math.Round(Viewer.Status.AudioDelay + delta, 3);
        Apply(next);
    }

    void Apply(double seconds) {
        if (!Viewer.Status.Motion || !Viewer.Status.HasSound || !double.IsFinite(seconds)) return;
        double clean = Math.Abs(seconds) < 0.0005 ? 0 : Math.Round(seconds, 3);
        Viewer.Engine?.SetAudioDelay(clean, quiet: true);
        UpdateDelayDisplay(clean);
    }

    void CommitBox(string raw) {
        if (Number(raw) is { } parsed && double.IsFinite(parsed)) Apply(parsed);
        else UpdateDelayDisplay(Viewer.Status.AudioDelay);
    }

    void ToggleTapMode() {
        SetTapStage(tapStage == TapStage.Off ? TapStage.Step1 : TapStage.Off);
    }

    void BeginTapStep2(bool sceneFirst) {
        tapSceneFirst = sceneFirst;
        tapStartTicks = Stopwatch.GetTimestamp();
        tapSecondButton.Content = (sceneFirst ? ViewerTexts.SoundSyncTapWaitSound : ViewerTexts.SoundSyncTapWaitScene).Now;
        SetTapStage(TapStage.Step2);
    }

    void FinishTapStep2() {
        if (tapStage != TapStage.Step2) return;
        double elapsed = Stopwatch.GetElapsedTime(tapStartTicks).TotalSeconds;
        SetTapStage(TapStage.Off);
        var status = Viewer.Status;
        if (!status.Motion || !status.HasSound || elapsed <= 0 || !double.IsFinite(elapsed)) return;
        // Account for playback speed: at 0.5x speed, 1s of PTS offset takes 2s of wall-clock time.
        double mediaDt = elapsed * Math.Max(0.2, status.Speed);
        // mpv audio-delay: (+) delays audio, (-) advances audio.
        // Scene first -> sound was late by mediaDt -> subtract mediaDt to advance audio.
        // Sound first -> sound was early by mediaDt -> add mediaDt to delay audio.
        double next = Math.Round(tapSceneFirst ? status.AudioDelay - mediaDt : status.AudioDelay + mediaDt, 2);
        Viewer.Engine?.SetAudioDelay(next, quiet: true);
        Viewer.Engine?.Say(ViewerTexts.SoundSyncTapApplied.Format(next));
        UpdateDelayDisplay(next);
    }

    void SetTapStage(TapStage stage) {
        tapStage = stage;
        tapCard.IsVisible = stage != TapStage.Off;
        tapStep1Row.IsVisible = stage == TapStage.Step1;
        tapStep2Row.IsVisible = stage == TapStage.Step2;
        tapToggleButton.Classes.Set("chosen", stage != TapStage.Off);
    }

    void SaveSyncedCopy() {
        var status = Viewer.Status;
        if (saving || !status.VideoOn || !status.HasSound || status.Item is not { } item || Math.Abs(status.AudioDelay) < 0.005) return;
        string path = status.MadeView ?? item.Path;
        saving = true;
        RefreshButtons(status);
        Viewer.StartAudioSyncSave(path, status.AudioDelay, () => Dispatcher.UIThread.Post(() => {
            saving = false;
            RefreshButtons(Viewer.Status);
        }));
    }

    protected override void Refresh(ViewerStatus status) {
        string path = status.MadeView ?? status.Item?.Path ?? "";
        if (path != lastPath) {
            lastPath = path;
            if (tapStage != TapStage.Off) SetTapStage(TapStage.Off);
        }
        if (double.IsNaN(lastDelay) || Math.Abs(status.AudioDelay - lastDelay) >= 0.0005) {
            UpdateDelayDisplay(status.AudioDelay);
        }
        RefreshButtons(status);
    }

    void UpdateDelayDisplay(double delay) {
        delay = Math.Abs(delay) < 0.0005 ? 0 : Math.Round(delay, 3);
        lastDelay = delay;
        if (!delayBox.IsKeyboardFocusWithin)
            delayBox.Text = delay.ToString("0.00", CultureInfo.InvariantCulture);
        if (delay == 0) statusText.Text = ViewerTexts.SoundSyncZero.Now;
        else if (delay > 0) statusText.Text = ViewerTexts.SoundSyncLater.Format(delay);
        else statusText.Text = ViewerTexts.SoundSyncEarlier.Format(Math.Abs(delay));
        bool showSave = saving || Math.Abs(delay) >= 0.005;
        saveButton.IsVisible = showSave;
        saveHint.IsVisible = showSave;
    }

    void RefreshButtons(ViewerStatus status) {
        bool sound = status.Motion && status.HasSound;
        bool shifted = Math.Abs(status.AudioDelay) >= 0.0005;
        bool showSave = saving || Math.Abs(status.AudioDelay) >= 0.005;
        minusBig.IsEnabled = minusSmall.IsEnabled = plusSmall.IsEnabled = plusBig.IsEnabled = delayBox.IsEnabled = sound;
        resetButton.IsEnabled = sound && shifted;
        tapToggleButton.IsEnabled = tapSceneFirstButton.IsEnabled = tapSoundFirstButton.IsEnabled = tapSecondButton.IsEnabled = sound;
        if (!sound && tapStage != TapStage.Off) SetTapStage(TapStage.Off);
        saveButton.IsVisible = showSave;
        saveHint.IsVisible = showSave;
        saveButton.Content = (saving ? ViewerTexts.SoundSyncSaving : ViewerTexts.SoundSyncSave).Now;
        saveButton.IsEnabled = !saving && status.VideoOn && status.HasSound && Math.Abs(status.AudioDelay) >= 0.005;
    }

    public void ShowInCorner() {
        ShowAt(Corner(), Anchor.Pointer);
        Refresh(Viewer.Status);
        Dispatcher.UIThread.Post(NoteApart, DispatcherPriority.Background);
    }

    void FollowSoon() {
        if (followAsked || !IsVisible) return;
        followAsked = true;
        Dispatcher.UIThread.Post(() => {
            followAsked = false;
            if (!IsVisible || Viewer.WindowState == WindowState.Minimized || apart is not { } kept) return;
            var video = Viewer.VideoRect();
            var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
            double scaling = screen?.Scaling ?? 1;
            int h = (int)Math.Ceiling(ClientSize.Height * scaling);
            following = true;
            try { PlaceAt(new PixelPoint(video.Right - kept.Right, video.Bottom - kept.Bottom - h), Anchor.Pointer); } finally { following = false; }
        }, DispatcherPriority.Loaded);
    }

    void NoteApart() {
        if (!IsVisible) return;
        var video = Viewer.VideoRect();
        var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        int h = (int)Math.Ceiling(ClientSize.Height * scaling);
        apart = (video.Right - Position.X, video.Bottom - (Position.Y + h));
    }

    PixelPoint Corner() {
        var video = Viewer.VideoRect();
        var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        var inv = CultureInfo.InvariantCulture;
        string[] kept = AppState.Settings.Ui("audioSyncPlace", "14,92").Split(',');
        double dx = kept.Length == 2 && double.TryParse(kept[0], NumberStyles.Float, inv, out double x) ? x : 14;
        double dy = kept.Length == 2 && double.TryParse(kept[1], NumberStyles.Float, inv, out double y) ? y : 92;
        int width = (int)Math.Ceiling(PanelWidth * UiScale.Current * scaling);
        int estHeight = (int)Math.Ceiling(190 * UiScale.Current * scaling);
        return new PixelPoint(video.Right - width - (int)Math.Round(dx * scaling), video.Bottom - estHeight - (int)Math.Round(dy * scaling));
    }

    void RememberPlace() {
        var video = Viewer.VideoRect();
        var screen = Viewer.Screens.ScreenFromWindow(Viewer) ?? Viewer.Screens.Primary;
        double scaling = screen?.Scaling ?? 1;
        int width = (int)Math.Ceiling(ClientSize.Width * scaling);
        int height = (int)Math.Ceiling(ClientSize.Height * scaling);
        double dx = (video.Right - width - Position.X) / scaling;
        double dy = (video.Bottom - height - Position.Y) / scaling;
        if (double.IsNaN(dx) || double.IsNaN(dy)) return;
        AppState.Remember("audioSyncPlace", dx.ToString("0", CultureInfo.InvariantCulture) + "," + dy.ToString("0", CultureInfo.InvariantCulture));
    }
}
