using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.App.Viewer;

public enum SharpFrameMode {
    FindSharpest,
    StackFrames,
}

/// <summary>
/// Dedicated window for finding the sharpest frame around a video timestamp and stacking multiple
/// neighboring frames into one cleaner low-noise photo, with a zoomable before/after comparison slider.
/// </summary>
public sealed class SharpFrameWindow : AppWindow {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly Catalog catalog;
    readonly string videoPath;
    readonly double centerMs;
    readonly Action<double, Action<bool>>? jumpViewerToMs;
    readonly Action<string>? notifyViewer;

    SharpFrameMode mode = SharpFrameMode.FindSharpest;
    bool saveAsPng;
    bool isRunning;
    bool closed;

    double? foundBestMs;
    SKBitmap? beforeSk;
    SKBitmap? afterSk;
    Bitmap? beforeAvalonia;
    Bitmap? afterAvalonia;

    CancellationTokenSource? runCts;

    // UI controls
    readonly SharpCompareCanvas canvas;
    readonly Button modeFindBtn, modeStackBtn;
    readonly Button zoomFitBtn, zoom100Btn;
    readonly StackPanel findControlsRow, stackControlsRow;
    readonly TextBlock radiusLabel, stackCountLabel, framesUnitLabel, formatLabel;
    readonly TextBox radiusBox, stackCountBox;
    readonly Button fmtJpgBtn, fmtPngBtn;
    readonly Button runBtn, cancelBtn, closeBtn;
    readonly Button jumpBtn, saveBtn;
    readonly ProgressBar progressBar;
    readonly TextBlock statusText;

    public SharpFrameWindow(
        Catalog catalog,
        string videoPath,
        double centerMs,
        Action<double, Action<bool>>? jumpViewerToMs = null,
        Action<string>? notifyViewer = null,
        SharpFrameMode initialMode = SharpFrameMode.FindSharpest)
        : base(canFullScreen: false) {
        this.catalog = catalog;
        this.videoPath = videoPath;
        this.centerMs = Math.Max(0, centerMs);
        this.jumpViewerToMs = jumpViewerToMs;
        this.notifyViewer = notifyViewer;
        this.mode = initialMode;
        this.saveAsPng = string.Equals(AppState.Settings.Get(AppSettings.SaveFormat), AppSettings.SavePng, StringComparison.OrdinalIgnoreCase);

        SetBaseSize(920, 600, 720, 480);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ── Top Toolbar ──
        var topPanel = new StackPanel { Spacing = 6, Margin = new Thickness(12, 8, 12, 6) };

        modeFindBtn = Chip("", () => SwitchMode(SharpFrameMode.FindSharpest));
        modeStackBtn = Chip("", () => SwitchMode(SharpFrameMode.StackFrames));

        zoomFitBtn = SmallBtn("", () => canvas?.ResetView());
        zoom100Btn = SmallBtn("", () => canvas?.SetZoomOneToOne());

        var row1 = new DockPanel { LastChildFill = false };
        var leftModes = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { modeFindBtn, modeStackBtn } };
        var rightZoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { zoomFitBtn, zoom100Btn } };
        DockPanel.SetDock(rightZoom, Dock.Right);
        row1.Children.Add(rightZoom);
        row1.Children.Add(leftModes);
        topPanel.Children.Add(row1);

        // Mode A controls: Search radius (s)
        radiusLabel = SubLabel("");
        radiusBox = new TextBox {
            Width = 64,
            MinHeight = 28,
            FontSize = 12.5,
            Text = MathParams.Current.SharpSearchRadius.ToString("0.#", Inv),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        findControlsRow = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { radiusLabel, radiusBox },
        };

        // Mode B controls: Frame count (3–25)
        stackCountLabel = SubLabel("");
        stackCountBox = new TextBox {
            Width = 58,
            MinHeight = 28,
            FontSize = 12.5,
            Text = MathParams.Current.SharpStackCount.ToString(Inv),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        framesUnitLabel = SubLabel("");
        stackControlsRow = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { stackCountLabel, stackCountBox, framesUnitLabel },
        };

        // Save format selector (follows SaveFormat default, overridable here)
        formatLabel = SubLabel("");
        fmtJpgBtn = Chip("JPG", () => { saveAsPng = false; SyncUi(); });
        fmtPngBtn = Chip("PNG", () => { saveAsPng = true; SyncUi(); });

        runBtn = AccentBtn("", StartRun);
        cancelBtn = SmallBtn("", () => runCts?.Cancel());
        cancelBtn.IsVisible = false;

        var row2 = new WrapPanel {
            ItemSpacing = 8,
            LineSpacing = 6,
            Children = {
                findControlsRow,
                stackControlsRow,
                Sep(),
                formatLabel,
                fmtJpgBtn,
                fmtPngBtn,
                Sep(),
                runBtn,
                cancelBtn,
            },
        };
        topPanel.Children.Add(row2);

        progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 5, IsVisible = false };
        topPanel.Children.Add(progressBar);

        // ── Center Comparison Canvas ──
        canvas = new SharpCompareCanvas { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        var canvasBorder = new Border {
            Background = new SolidColorBrush(Color.FromRgb(22, 22, 24)),
            ClipToBounds = true,
            Child = canvas,
        };

        // ── Bottom Footer ──
        statusText = new TextBlock { FontSize = 12.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        jumpBtn = SmallBtn("", OnJumpClicked);
        saveBtn = AccentBtn("", () => _ = SaveResultAsync());
        closeBtn = SmallBtn("", Close);

        var footerRight = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { jumpBtn, saveBtn, closeBtn },
        };
        var bottomBar = new Avalonia.Controls.Grid {
            Margin = new Thickness(12, 8, 12, 10),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
        };
        Avalonia.Controls.Grid.SetColumn(statusText, 0);
        Avalonia.Controls.Grid.SetColumn(footerRight, 1);
        bottomBar.Children.Add(statusText);
        bottomBar.Children.Add(footerRight);

        var layout = new DockPanel();
        DockPanel.SetDock(topPanel, Dock.Top);
        DockPanel.SetDock(bottomBar, Dock.Bottom);
        layout.Children.Add(topPanel);
        layout.Children.Add(bottomBar);
        layout.Children.Add(canvasBorder);
        Body = layout;

        KeyDown += OnWindowKeyDown;
        Closed += (_, _) => {
            closed = true;
            runCts?.Cancel();
            DisposeBitmaps();
        };

        void OnLangChanged() => Dispatcher.UIThread.Post(() => { if (!closed) { ApplyWords(); SyncUi(); } });
        L.Changed += OnLangChanged;
        Closed += (_, _) => L.Changed -= OnLangChanged;

        ApplyWords();
        SyncUi();
        LoadInitialPreview();
    }

    void ApplyWords() {
        Title = SharpFrameTexts.WindowTitle.Now + " — " + PathText.NameOf(videoPath);
        modeFindBtn.Content = SharpFrameTexts.ModeFind.Now;
        modeStackBtn.Content = SharpFrameTexts.ModeStack.Now;
        zoomFitBtn.Content = PhotoAiTexts.ZoomFit.Now;
        zoom100Btn.Content = PhotoAiTexts.Zoom100.Now;
        radiusLabel.Text = SharpFrameTexts.RadiusLabel.Now;
        ToolTip.SetTip(radiusBox, TextRules.KeepWords(SharpFrameTexts.RadiusTip.Now));
        stackCountLabel.Text = SharpFrameTexts.StackCountLabel.Now;
        ToolTip.SetTip(stackCountBox, TextRules.KeepWords(SharpFrameTexts.StackCountTip.Now));
        framesUnitLabel.Text = SharpFrameTexts.FramesUnit.Now;
        formatLabel.Text = SharpFrameTexts.FormatLabel.Now;
        cancelBtn.Content = SharpFrameTexts.CancelBtn.Now;
        closeBtn.Content = SharpFrameTexts.CloseBtn.Now;
        jumpBtn.Content = SharpFrameTexts.JumpToSceneBtn.Now;
        UpdateCanvasLabels();
    }

    void UpdateCanvasLabels() {
        if (mode == SharpFrameMode.FindSharpest) {
            canvas.SetLabels(SharpFrameTexts.LabelOriginal.Now, SharpFrameTexts.LabelBest.Now);
        } else {
            canvas.SetLabels(SharpFrameTexts.LabelSingle.Now, SharpFrameTexts.LabelStacked.Now);
        }
    }

    void SwitchMode(SharpFrameMode next) {
        if (isRunning || mode == next) return;
        mode = next;
        foundBestMs = null;
        ClearAfter();
        canvas.SetCompareMode(false, null);
        UpdateCanvasLabels();
        statusText.Text = DefaultHintText();
        SyncUi();
    }

    string DefaultHintText() {
        string stamp = TimeText.Stamp(centerMs);
        return mode == SharpFrameMode.FindSharpest
            ? SharpFrameTexts.FindHint.Format(stamp)
            : SharpFrameTexts.StackHint.Format(stamp);
    }

    void SyncUi() {
        modeFindBtn.Classes.Set("chosen", mode == SharpFrameMode.FindSharpest);
        modeStackBtn.Classes.Set("chosen", mode == SharpFrameMode.StackFrames);
        modeFindBtn.IsEnabled = !isRunning;
        modeStackBtn.IsEnabled = !isRunning;

        findControlsRow.IsVisible = mode == SharpFrameMode.FindSharpest;
        stackControlsRow.IsVisible = mode == SharpFrameMode.StackFrames;
        radiusBox.IsEnabled = !isRunning;
        stackCountBox.IsEnabled = !isRunning;

        fmtJpgBtn.Classes.Set("chosen", !saveAsPng);
        fmtPngBtn.Classes.Set("chosen", saveAsPng);
        fmtJpgBtn.IsEnabled = !isRunning;
        fmtPngBtn.IsEnabled = !isRunning;

        runBtn.Content = mode == SharpFrameMode.FindSharpest ? SharpFrameTexts.RunFindBtn.Now : SharpFrameTexts.RunStackBtn.Now;
        runBtn.IsEnabled = !isRunning;
        cancelBtn.IsVisible = isRunning;
        progressBar.IsVisible = isRunning;

        bool hasResult = afterSk != null && !isRunning;
        jumpBtn.IsVisible = mode == SharpFrameMode.FindSharpest && foundBestMs.HasValue && jumpViewerToMs != null;
        jumpBtn.IsEnabled = hasResult && foundBestMs.HasValue;
        saveBtn.Content = mode == SharpFrameMode.FindSharpest ? SharpFrameTexts.SaveThisFrameBtn.Now : SharpFrameTexts.SaveStackedBtn.Now;
        saveBtn.IsVisible = hasResult;
        saveBtn.IsEnabled = hasResult;
    }

    void LoadInitialPreview() {
        statusText.Text = DefaultHintText();
        _ = Task.Run(() => {
            var (ffmpeg, _) = Ffmpeg.Find();
            if (ffmpeg == null) return null;
            return Ffmpeg.SceneAt(ffmpeg, videoPath, centerMs);
        }).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed) {
                if (t.IsCompletedSuccessfully) t.Result?.Dispose();
                return;
            }
            if (t.IsCompletedSuccessfully && t.Result != null) {
                ReplaceBefore(t.Result);
                if (afterSk == null) canvas.SetSource(beforeAvalonia!, beforeSk!.Width, beforeSk.Height);
            }
        }), TaskScheduler.Default);
    }

    void StartRun() {
        if (isRunning) return;
        runCts?.Cancel();
        runCts = new CancellationTokenSource();
        var ct = runCts.Token;

        isRunning = true;
        progressBar.Value = 0;
        foundBestMs = null;
        ClearAfter();
        canvas.SetCompareMode(false, null);

        var curMode = mode;
        double radiusSec = ParseDouble(radiusBox.Text, MathParams.Current.SharpSearchRadius, 0.1, 3.0);
        int stackCount = ParseInt(stackCountBox.Text, MathParams.Current.SharpStackCount, 3, 25);
        radiusBox.Text = radiusSec.ToString("0.#", Inv);
        stackCountBox.Text = stackCount.ToString(Inv);

        statusText.Text = curMode == SharpFrameMode.FindSharpest
            ? SharpFrameTexts.FindingProgress.Format(0)
            : SharpFrameTexts.StackingProgress.Format(0);
        SyncUi();

        void ReportProgress(double p) => Dispatcher.UIThread.Post(() => {
            if (closed || !isRunning) return;
            int pct = (int)Math.Clamp(Math.Round(p * 100), 0, 100);
            progressBar.Value = pct;
            statusText.Text = curMode == SharpFrameMode.FindSharpest
                ? SharpFrameTexts.FindingProgress.Format(pct)
                : SharpFrameTexts.StackingProgress.Format(pct);
        });

        if (curMode == SharpFrameMode.FindSharpest) {
            _ = Task.Run(async () => {
                var (ffmpeg, ffprobe) = Ffmpeg.Find();
                if (ffmpeg == null) throw new InvalidOperationException(SharpFrameTexts.FfmpegMissing.Now);
                return await SharpFrameEngine.FindSharpestAsync(
                    ffmpeg, ffprobe, videoPath, centerMs / 1000.0,
                    searchRadiusSec: radiusSec,
                    includeFrames: true,
                    progress: ReportProgress,
                    stop: ct).ConfigureAwait(false);
            }, ct).ContinueWith(t => Dispatcher.UIThread.Post(() => OnFindFinished(t)), TaskScheduler.Default);
        } else {
            _ = Task.Run(async () => {
                var (ffmpeg, ffprobe) = Ffmpeg.Find();
                if (ffmpeg == null) throw new InvalidOperationException(SharpFrameTexts.FfmpegMissing.Now);
                return await SharpFrameEngine.StackFramesAsync(
                    ffmpeg, ffprobe, videoPath, centerMs / 1000.0,
                    frameCount: stackCount,
                    progress: ReportProgress,
                    stop: ct).ConfigureAwait(false);
            }, ct).ContinueWith(t => Dispatcher.UIThread.Post(() => OnStackFinished(t)), TaskScheduler.Default);
        }
    }

    void OnFindFinished(Task<SharpestFrameResult?> t) {
        isRunning = false;
        runCts?.Dispose();
        runCts = null;
        if (closed) {
            if (t.IsCompletedSuccessfully) t.Result?.Dispose();
            return;
        }
        if (t.IsCanceled) {
            statusText.Text = SharpFrameTexts.CancelledNotice.Now;
            SyncUi();
            return;
        }
        if (!t.IsCompletedSuccessfully) {
            statusText.Text = TextRules.KeepWords(FriendlyError.Explain(t.Exception));
            SyncUi();
            return;
        }
        var res = t.Result;
        if (res == null || res.BestFrame == null) {
            res?.Dispose();
            statusText.Text = SharpFrameTexts.NoFramesFound.Now;
            SyncUi();
            return;
        }

        foundBestMs = res.BestTimeMs;
        if (res.CenterFrame != null) ReplaceBefore(res.CenterFrame.Copy());
        ReplaceAfter(res.BestFrame.Copy());
        res.Dispose();

        if (beforeAvalonia != null && beforeSk != null) {
            canvas.SetSource(beforeAvalonia, beforeSk.Width, beforeSk.Height);
            canvas.SetCompareMode(true, afterAvalonia);
        }

        double diffMs = Math.Abs(res.BestTimeMs - res.CenterMs);
        if (diffMs < 15 || res.ImprovementPercent < 0.5) {
            statusText.Text = SharpFrameTexts.FindSameSummary.Format(TimeText.Stamp(res.BestTimeMs), res.Candidates.Count);
        } else {
            string pctText = "+" + Math.Round(res.ImprovementPercent, 1).ToString("0.#", Inv) + "%";
            statusText.Text = SharpFrameTexts.FindDoneSummary.Format(TimeText.Stamp(res.BestTimeMs), pctText, res.Candidates.Count);
        }
        SyncUi();
    }

    void OnStackFinished(Task<StackedFrameResult?> t) {
        isRunning = false;
        runCts?.Dispose();
        runCts = null;
        if (closed) {
            if (t.IsCompletedSuccessfully) t.Result?.Dispose();
            return;
        }
        if (t.IsCanceled) {
            statusText.Text = SharpFrameTexts.CancelledNotice.Now;
            SyncUi();
            return;
        }
        if (!t.IsCompletedSuccessfully) {
            statusText.Text = TextRules.KeepWords(FriendlyError.Explain(t.Exception));
            SyncUi();
            return;
        }
        var res = t.Result;
        if (res == null) {
            statusText.Text = SharpFrameTexts.NoFramesFound.Now;
            SyncUi();
            return;
        }

        ReplaceBefore(res.ReferenceFrame.Copy());
        ReplaceAfter(res.StackedFrame.Copy());
        int framesUsed = res.FramesUsed, w = res.Width, h = res.Height;
        double avgShift = res.AverageShiftPx, ghostPct = res.GhostMaskedPercent;
        res.Dispose();

        canvas.SetSource(beforeAvalonia!, beforeSk!.Width, beforeSk.Height);
        canvas.SetCompareMode(true, afterAvalonia);
        statusText.Text = SharpFrameTexts.StackDoneSummary.Format(
            framesUsed, w, h,
            avgShift.ToString("0.0", Inv),
            ghostPct.ToString("0.0", Inv));
        SyncUi();
    }

    void OnJumpClicked() {
        if (!foundBestMs.HasValue || jumpViewerToMs == null) return;
        double target = foundBestMs.Value;
        jumpViewerToMs(target, ok => Dispatcher.UIThread.Post(() => {
            if (!ok) {
                statusText.Text = L.P("뷰어에서 이 영상을 다시 열면 해당 장면으로 이동할 수 있습니다.", "Reopen this video in the viewer to jump to this scene.");
                return;
            }
            notifyViewer?.Invoke(SharpFrameTexts.JumpedNotice.Format(TimeText.Stamp(target)));
            Close();
        }));
    }

    async Task SaveResultAsync() {
        if (afterSk == null) return;
        saveBtn.IsEnabled = false;
        jumpBtn.IsEnabled = false;
        try {
            var bmpCopy = afterSk.Copy();
            string saveExt = saveAsPng ? ".png" : ".jpg";
            string suffix = SharpFrameTexts.SuffixSharp.Now;
            double? sceneMs = mode == SharpFrameMode.FindSharpest ? foundBestMs ?? centerMs : centerMs;
            string wanted = NewFiles.FolderFor(videoPath, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
            string stem = NewFiles.StemFor(PathText.NameOf(videoPath), null, suffix);

            string? savedPath = await Task.Run(() => {
                try {
                    using var img = SKImage.FromBitmap(bmpCopy);
                    var fmt = saveAsPng ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
                    using var data = img.Encode(fmt, saveAsPng ? 100 : 95);
                    byte[] encoded = data.ToArray();
                    foreach (string dir in ViewerSetup.NewFilePlaces(wanted)) {
                        try {
                            string final = Pictures.ReserveName(dir, stem, saveExt);
                            File.WriteAllBytes(final, encoded);
                            _ = catalog.NoteMade(final, videoPath, MadeHow.NewFile, sceneMs);
                            return final;
                        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                            ErrorLog.Quiet(ex);
                        }
                    }
                    return null;
                } finally {
                    bmpCopy.Dispose();
                }
            });

            if (closed) return;
            if (savedPath != null) {
                string msg = SharpFrameTexts.SavedNotice.Format(PathText.NameOf(savedPath));
                notifyViewer?.Invoke(msg);
                SavedNotice.Tell(savedPath, elsewhere: false);
                Close();
            } else {
                statusText.Text = ReplaceTexts.Failed.Now;
                SyncUi();
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            if (!closed) {
                statusText.Text = TextRules.KeepWords(FriendlyError.Explain(ex));
                SyncUi();
            }
        }
    }

    void ReplaceBefore(SKBitmap bmp) {
        beforeAvalonia?.Dispose();
        beforeSk?.Dispose();
        beforeSk = bmp;
        beforeAvalonia = ScreenBitmaps.From(bmp);
    }

    void ReplaceAfter(SKBitmap bmp) {
        afterAvalonia?.Dispose();
        afterSk?.Dispose();
        afterSk = bmp;
        afterAvalonia = ScreenBitmaps.From(bmp);
    }

    void ClearAfter() {
        afterAvalonia?.Dispose();
        afterAvalonia = null;
        afterSk?.Dispose();
        afterSk = null;
    }

    void DisposeBitmaps() {
        ClearAfter();
        beforeAvalonia?.Dispose();
        beforeAvalonia = null;
        beforeSk?.Dispose();
        beforeSk = null;
    }

    void OnWindowKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            if (isRunning) { runCts?.Cancel(); e.Handled = true; return; }
            Close();
            e.Handled = true;
        }
    }

    static double ParseDouble(string? text, double fallback, double min, double max) {
        text = (text ?? "").Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v) ||
            double.TryParse(text, NumberStyles.Float, Inv, out v)) {
            return Math.Clamp(v, min, max);
        }
        return Math.Clamp(fallback, min, max);
    }

    static int ParseInt(string? text, int fallback, int min, int max) {
        text = (text ?? "").Trim();
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int v) ||
            int.TryParse(text, NumberStyles.Integer, Inv, out v)) {
            return Math.Clamp(v, min, max);
        }
        return Math.Clamp(fallback, min, max);
    }

    static Button Chip(string label, Action onClick) {
        var b = new Button {
            Classes = { "plain" },
            Content = label,
            FontSize = 12.5,
            Padding = new Thickness(10, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(14),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button SmallBtn(string label, Action onClick) {
        var b = new Button {
            Classes = { "plain" },
            Content = label,
            FontSize = 12.5,
            Padding = new Thickness(10, 5),
            MinHeight = 30,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button AccentBtn(string label, Action onClick) {
        var b = new Button {
            Classes = { "accent" },
            Content = label,
            FontSize = 12.5,
            Padding = new Thickness(14, 6),
            MinHeight = 30,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static TextBlock SubLabel(string text) => new() {
        Text = text,
        FontSize = 12,
        Classes = { "subtle" },
        VerticalAlignment = VerticalAlignment.Center,
    };

    static Border Sep() => new() {
        Width = 1,
        Height = 18,
        Background = new SolidColorBrush(Color.FromArgb(60, 140, 140, 140)),
        Margin = new Thickness(2, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };
}

/// <summary>
/// Zoomable and pannable before/after image comparison canvas with draggable split handle and custom corner labels.
/// </summary>
internal sealed class SharpCompareCanvas : Control {
    Bitmap? beforeBmp;
    Bitmap? afterBmp;
    int imgW, imgH;
    string beforeLabel = "";
    string afterLabel = "";

    double zoom = 1.0;
    Vector pan = default;
    bool compareMode;
    double splitRatio = 0.5;

    bool draggingPan;
    bool draggingSplit;
    Point dragStartScreen;
    Vector panStart;

    static readonly IPen SplitPen = new Pen(Brushes.White, 2);
    static readonly IBrush BadgeBg = new SolidColorBrush(Color.FromArgb(185, 20, 20, 24));
    static readonly IBrush HandleBg = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
    static readonly IBrush HandleFg = new SolidColorBrush(Color.FromRgb(25, 25, 28));

    public void SetLabels(string left, string right) {
        beforeLabel = left;
        afterLabel = right;
        InvalidateVisual();
    }

    public void SetSource(Bitmap bmp, int width, int height) {
        beforeBmp = bmp;
        imgW = width;
        imgH = height;
        ResetView();
    }

    public void SetCompareMode(bool on, Bitmap? after) {
        compareMode = on;
        afterBmp = after;
        splitRatio = 0.5;
        InvalidateVisual();
    }

    public void ResetView() {
        zoom = 1.0;
        pan = default;
        InvalidateVisual();
    }

    public void SetZoomOneToOne() {
        if (imgW <= 0 || imgH <= 0 || Bounds.Width <= 1 || Bounds.Height <= 1) return;
        double fitScale = Math.Min(Bounds.Width / imgW, Bounds.Height / imgH);
        zoom = Math.Clamp(1.0 / Math.Max(0.01, fitScale), 0.25, 10.0);
        pan = default;
        InvalidateVisual();
    }

    Rect ImageDisplayRect() {
        if (imgW <= 0 || imgH <= 0 || Bounds.Width <= 1 || Bounds.Height <= 1) return default;
        double fit = Math.Min(Bounds.Width / imgW, Bounds.Height / imgH);
        double w = imgW * fit * zoom;
        double h = imgH * fit * zoom;
        double x = (Bounds.Width - w) / 2 + pan.X;
        double y = (Bounds.Height - h) / 2 + pan.Y;
        return new Rect(x, y, w, h);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        if (imgW <= 0) return;
        double factor = e.Delta.Y > 0 ? 1.18 : 1.0 / 1.18;
        double nextZoom = Math.Clamp(zoom * factor, 0.25, 12.0);
        if (Math.Abs(nextZoom - zoom) < 0.0001) return;
        var pos = e.GetPosition(this);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var rel = pos - center - pan;
        pan = pan - rel * (nextZoom / zoom - 1.0);
        zoom = nextZoom;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var props = e.GetCurrentPoint(this).Properties;
        var pos = e.GetPosition(this);

        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) || (!compareMode && props.IsLeftButtonPressed)) {
            draggingPan = true;
            dragStartScreen = pos;
            panStart = pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (compareMode && props.IsLeftButtonPressed) {
            draggingSplit = true;
            UpdateSplitFromScreenX(pos.X);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        if (draggingPan) {
            pan = panStart + (pos - dragStartScreen);
            InvalidateVisual();
            return;
        }
        if (draggingSplit) {
            UpdateSplitFromScreenX(pos.X);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (draggingPan) {
            draggingPan = false;
            e.Pointer.Capture(null);
            return;
        }
        if (draggingSplit) {
            draggingSplit = false;
            e.Pointer.Capture(null);
        }
    }

    void UpdateSplitFromScreenX(double x) {
        var r = ImageDisplayRect();
        if (r.Width <= 1) return;
        splitRatio = Math.Clamp((x - r.X) / r.Width, 0.0, 1.0);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) {
        base.Render(context);
        if (beforeBmp == null || imgW <= 0 || imgH <= 0) return;

        var r = ImageDisplayRect();
        var srcFull = new Rect(0, 0, beforeBmp.PixelSize.Width, beforeBmp.PixelSize.Height);

        if (compareMode && afterBmp != null) {
            double splitX = r.X + r.Width * splitRatio;

            using (context.PushClip(new Rect(0, 0, Math.Max(0, splitX), Bounds.Height))) {
                context.DrawImage(beforeBmp, srcFull, r);
            }

            var afterFull = new Rect(0, 0, afterBmp.PixelSize.Width, afterBmp.PixelSize.Height);
            using (context.PushClip(new Rect(splitX, 0, Math.Max(0, Bounds.Width - splitX), Bounds.Height))) {
                context.DrawImage(afterBmp, afterFull, r);
            }

            context.DrawLine(SplitPen, new Point(splitX, Math.Max(0, r.Y)), new Point(splitX, Math.Min(Bounds.Height, r.Bottom)));
            double midY = Math.Clamp(r.Y + r.Height / 2, 24, Math.Max(24, Bounds.Height - 24));
            context.DrawEllipse(HandleBg, SplitPen, new Point(splitX, midY), 15, 15);
            var arrows = new FormattedText("◀▶", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 11, HandleFg);
            context.DrawText(arrows, new Point(splitX - arrows.Width / 2, midY - arrows.Height / 2));

            DrawBadge(context, beforeLabel, 12, 12);
            var afterFt = new FormattedText(afterLabel, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
            DrawBadge(context, afterLabel, Math.Max(12, Bounds.Width - afterFt.Width - 28), 12);
            return;
        }

        context.DrawImage(beforeBmp, srcFull, r);
    }

    static void DrawBadge(DrawingContext ctx, string text, double x, double y) {
        if (string.IsNullOrEmpty(text)) return;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        ctx.DrawRectangle(BadgeBg, null, new RoundedRect(new Rect(x, y, ft.Width + 16, ft.Height + 8), 6));
        ctx.DrawText(ft, new Point(x + 8, y + 4));
    }
}
