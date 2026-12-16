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
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.App.Viewer;

public enum PhotoAiMode {
    Upscale,
    Erase,
}

/// <summary>
/// Interactive window for photo upscaling (Real-ESRGAN / external API) and text/object erasing (LaMa ONNX / external API),
/// complete with box/brush masking, inline model download, transparent API cost confirmation, and a zoomable before/after comparison slider.
/// </summary>
public sealed class PhotoAiEditWindow : AppWindow {
    readonly Catalog catalog;
    readonly string sourcePath;
    readonly Action<string>? notifyViewer;

    PhotoAiMode mode;
    bool useLocalEngine = true;
    int upscaleScale = 2;
    bool upscaleAnime;
    bool isComparePhase;
    bool isRunning;
    bool closed;

    SKBitmap? sourceSk;
    SKBitmap? resultSk;
    Bitmap? sourceAvalonia;
    Bitmap? resultAvalonia;
    long sourceFileBytes;

    CancellationTokenSource? runCts;
    CancellationTokenSource? dlCts;

    // UI references
    readonly PhotoAiCanvas canvas;
    readonly Button modeUpscaleBtn, modeEraseBtn;
    readonly StackPanel upscaleBar, eraseBar;
    readonly Button scale2Btn, scale4Btn, kindPhotoBtn, kindAnimeBtn;
    readonly Button toolBoxBtn, toolBrushBtn, toolEraserBtn, undoMaskBtn, clearMaskBtn;
    readonly StackPanel brushSizePanel;
    readonly Slider brushSlider;
    readonly Button engineLocalBtn, engineApiBtn;

    readonly Border downloadBanner;
    readonly TextBlock dlBannerMsg;
    readonly ProgressBar dlProgress;
    readonly Button dlStartBtn, dlCancelBtn;

    readonly Border stepGuideBar;
    readonly TextBlock stepGuideText;

    readonly Border confirmCard;
    readonly TextBlock confirmCostText, confirmTransferText;

    readonly StackPanel editFooter, compareFooter;
    readonly Button runBtn, cancelRunBtn;
    readonly TextBlock statusText, compareInfoText;
    readonly Button saveNewBtn, replaceBtn;

    public PhotoAiEditWindow(Catalog catalog, string sourcePath, PhotoAiMode initialMode, Action<string>? notifyViewer = null)
        : base(canFullScreen: false) {
        this.catalog = catalog;
        this.sourcePath = sourcePath;
        this.mode = initialMode;
        this.notifyViewer = notifyViewer;

        SetBaseSize(940, 620, 740, 500);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UpdateWindowTitle();

        // ── Top Toolbar (compact so photo canvas gets maximum height) ──
        var topPanel = new StackPanel { Spacing = 6, Margin = new Thickness(12, 8, 12, 6) };

        // Row 1: Mode switch + Engine switch + Zoom buttons
        modeUpscaleBtn = Chip(PhotoAiTexts.ModeUpscale.Now, () => SwitchMode(PhotoAiMode.Upscale));
        modeEraseBtn = Chip(PhotoAiTexts.ModeErase.Now, () => SwitchMode(PhotoAiMode.Erase));

        engineLocalBtn = Chip("", () => {
            useLocalEngine = true;
            confirmCard!.IsVisible = false;
            SyncUi();
        });
        engineApiBtn = Chip("", () => {
            var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            bool ready = mode == PhotoAiMode.Upscale ? cfg.CanUpscale : cfg.CanErase;
            if (!ready) {
                OptionsWindow.Open(this, "ai.media", AppSettings.ImgEditProvider.Key);
                return;
            }
            useLocalEngine = false;
            confirmCard!.IsVisible = false;
            SyncUi();
        });

        var zoomFitBtn = SmallBtn(PhotoAiTexts.ZoomFit.Now, () => canvas?.ResetView());
        var zoom100Btn = SmallBtn(PhotoAiTexts.Zoom100.Now, () => canvas?.SetZoomOneToOne());

        var row1 = new DockPanel { LastChildFill = false };
        var leftModeRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { modeUpscaleBtn, modeEraseBtn, Sep(), engineLocalBtn, engineApiBtn } };
        var rightZoomRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { zoomFitBtn, zoom100Btn } };
        DockPanel.SetDock(rightZoomRow, Dock.Right);
        row1.Children.Add(rightZoomRow);
        row1.Children.Add(leftModeRow);
        topPanel.Children.Add(row1);

        // Row 2A: Upscale options
        scale2Btn = Chip(PhotoAiTexts.Scale2x.Now, () => { upscaleScale = 2; SyncUi(); });
        scale4Btn = Chip(PhotoAiTexts.Scale4x.Now, () => { upscaleScale = 4; SyncUi(); });
        kindPhotoBtn = Chip(PhotoAiTexts.KindPhoto.Now, () => { upscaleAnime = false; SyncUi(); });
        kindAnimeBtn = Chip(PhotoAiTexts.KindAnime.Now, () => { upscaleAnime = true; SyncUi(); });
        upscaleBar = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = {
                SubLabel(PhotoAiTexts.ScaleLabel.Now), scale2Btn, scale4Btn,
                Sep(),
                SubLabel(PhotoAiTexts.KindLabel.Now), kindPhotoBtn, kindAnimeBtn,
            },
        };
        topPanel.Children.Add(upscaleBar);

        // Row 2B: Erase options (Box default, Brush, Eraser, Brush size, Undo, Clear)
        toolBoxBtn = Chip(PhotoAiTexts.ToolBox.Now, () => { canvas!.MaskTool = MaskToolKind.Box; SyncUi(); });
        toolBrushBtn = Chip(PhotoAiTexts.ToolBrush.Now, () => { canvas!.MaskTool = MaskToolKind.Brush; SyncUi(); });
        toolEraserBtn = Chip(PhotoAiTexts.ToolEraser.Now, () => { canvas!.MaskTool = MaskToolKind.Eraser; SyncUi(); });
        brushSlider = new Slider { Minimum = 6, Maximum = 140, Value = 32, Width = 110, VerticalAlignment = VerticalAlignment.Center };
        brushSlider.PropertyChanged += (_, e) => {
            if (e.Property == Slider.ValueProperty && canvas != null) canvas.BrushDiameter = brushSlider.Value;
        };
        brushSizePanel = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { SubLabel(PhotoAiTexts.BrushSize.Now), brushSlider },
        };
        undoMaskBtn = SmallBtn(PhotoAiTexts.MaskUndo.Now, () => canvas?.UndoMask());
        clearMaskBtn = SmallBtn(PhotoAiTexts.MaskClear.Now, () => canvas?.ClearMask());

        eraseBar = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { toolBoxBtn, toolBrushBtn, toolEraserBtn, brushSizePanel, Sep(), undoMaskBtn, clearMaskBtn },
        };
        topPanel.Children.Add(eraseBar);

        // Inline local model download banner
        dlBannerMsg = new TextBlock { Text = PhotoAiTexts.ModelNeedDownloadHere.Now, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        dlProgress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 6, IsVisible = false };
        dlStartBtn = SmallBtn(PhotoAiTexts.DownloadNow.Now, () => StartInlineDownload(runAfterDownload: false));
        dlCancelBtn = SmallBtn(PhotoAiTexts.ModelCancel.Now, () => dlCts?.Cancel());
        dlCancelBtn.IsVisible = false;
        downloadBanner = new Border {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            IsVisible = false,
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    dlBannerMsg,
                    dlProgress,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dlStartBtn, dlCancelBtn } },
                },
            },
        };
        downloadBanner.Classes.Add("card");
        topPanel.Children.Add(downloadBanner);

        // Inline transparent API cost & transfer confirmation card
        confirmCostText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        confirmTransferText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        var confirmTryLocalBtn = AccentBtn(PhotoAiTexts.ConfirmTryLocal.Now, () => {
            confirmCard!.IsVisible = false;
            useLocalEngine = true;
            SyncUi();
            var kind = mode == PhotoAiMode.Upscale ? LocalModelKind.RealEsrgan : LocalModelKind.LaMa;
            if (LocalAiModels.GetStatus(AppState.Paths, kind).Installed)
                StartExecution(confirmedApi: false);
        });
        var confirmProceedBtn = SmallBtn(PhotoAiTexts.ConfirmProceed.Now, () => {
            confirmCard!.IsVisible = false;
            StartExecution(confirmedApi: true);
        });
        var confirmCancelBtn = SmallBtn(PhotoAiTexts.ModelCancel.Now, () => confirmCard!.IsVisible = false);
        confirmCard = new Border {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10),
            BorderThickness = new Thickness(1),
            IsVisible = false,
            Child = new StackPanel {
                Spacing = 5,
                Children = {
                    new TextBlock { Text = PhotoAiTexts.ConfirmTitle.Now, FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                    confirmCostText,
                    confirmTransferText,
                    new TextBlock { Text = PhotoAiTexts.ConfirmSafe.Now, FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                    new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 4, 0, 0), Children = { confirmTryLocalBtn, confirmProceedBtn, confirmCancelBtn } },
                },
            },
        };
        confirmCard.Classes.Add("card");
        topPanel.Children.Add(confirmCard);

        // 1-line step guide bar above the canvas (outside the photo, never overlapping it)
        stepGuideText = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        stepGuideBar = new Border {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 5),
            BorderThickness = new Thickness(1),
            IsVisible = false,
            Child = stepGuideText,
        };
        stepGuideBar.Classes.Add("card");
        topPanel.Children.Add(stepGuideBar);

        // ── Center Canvas ──
        canvas = new PhotoAiCanvas { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        canvas.MaskChanged += () => SyncUi();
        var canvasBorder = new Border {
            Background = new SolidColorBrush(Color.FromRgb(22, 22, 24)),
            ClipToBounds = true,
            Child = canvas,
        };

        // ── Bottom Footer ──
        statusText = new TextBlock { FontSize = 12.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        runBtn = AccentBtn("", () => OnRunClicked());
        cancelRunBtn = SmallBtn(PhotoAiTexts.CancelRun.Now, () => runCts?.Cancel());
        cancelRunBtn.IsVisible = false;
        var closeBtn = SmallBtn(PhotoAiTexts.Discard.Now, Close);

        editFooter = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancelRunBtn, runBtn, closeBtn },
        };

        compareInfoText = new TextBlock { FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        saveNewBtn = AccentBtn(PhotoAiTexts.SaveNewFile.Now, () => _ = SaveAsNewFileAsync());
        replaceBtn = SmallBtn(PhotoAiTexts.ReplaceOriginal.Now, () => _ = ReplaceOriginalAsync());
        var tryAgainBtn = SmallBtn(PhotoAiTexts.TryAgain.Now, () => {
            isComparePhase = false;
            ClearResult();
            canvas.SetCompareMode(false, null);
            SyncUi();
        });
        var discardBtn = SmallBtn(PhotoAiTexts.Discard.Now, Close);

        compareFooter = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false,
            Children = { saveNewBtn, replaceBtn, tryAgainBtn, discardBtn },
        };

        var bottomBar = new DockPanel { Margin = new Thickness(12, 8, 12, 10) };
        var rightFooters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { editFooter, compareFooter } };
        DockPanel.SetDock(rightFooters, Dock.Right);
        bottomBar.Children.Add(rightFooters);
        bottomBar.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Children = { statusText, compareInfoText } });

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
            dlCts?.Cancel();
            DisposeBitmaps();
        };

        void OnAiNotice() => Dispatcher.UIThread.Post(() => { if (!closed) SyncUi(); });
        AiConnectionNotice.Changed += OnAiNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnAiNotice;

        LoadSourceImage();
        SyncUi();
    }

    // The photo is read and decoded on a worker (a big photo takes a moment), then shown; the run button waits for it.
    async void LoadSourceImage() {
        try {
            string path = sourcePath;
            var (bytes, picture) = await Task.Run(() => ReadSourceImage(path));
            if (closed) { picture?.Dispose(); return; }
            sourceFileBytes = bytes;
            if (picture == null) {
                statusText.Text = PhotoAiTexts.PhotoOnly.Now;
                runBtn.IsEnabled = false;
                return;
            }
            sourceSk = picture;
            sourceAvalonia = ScreenBitmaps.From(sourceSk);
            canvas.SetSource(sourceAvalonia, sourceSk.Width, sourceSk.Height);
            SyncUi();
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            if (closed) return;
            statusText.Text = TextRules.KeepWords(FriendlyError.Explain(ex));
            runBtn.IsEnabled = false;
        }
    }

    static (long Bytes, SKBitmap? Picture) ReadSourceImage(string path) {
        IoGuard.AssertOffUi();
        long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
        using var codec = SKCodec.Create(path);
        using var raw = codec == null ? null : SKBitmap.Decode(codec);
        if (raw == null) return (bytes, null);
        // A photo saved lying on its side says so in its header: turn it upright here as the viewer does,
        // so the AI sees, and the saved result keeps, the same direction the user sees.
        var origin = codec!.EncodedOrigin;
        using var turned = origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default ? null : CoverRender.Upright(raw, origin);
        var decoded = turned ?? raw;
        if (decoded.ColorType == SKColorType.Bgra8888) return (bytes, decoded.Copy());
        var picture = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(picture)) c.DrawBitmap(decoded, 0, 0);
        return (bytes, picture);
    }

    void DisposeBitmaps() {
        ClearResult();
        sourceAvalonia?.Dispose();
        sourceAvalonia = null;
        sourceSk?.Dispose();
        sourceSk = null;
    }

    void ClearResult() {
        resultAvalonia?.Dispose();
        resultAvalonia = null;
        resultSk?.Dispose();
        resultSk = null;
    }

    void UpdateWindowTitle() {
        string baseTitle = mode == PhotoAiMode.Upscale ? PhotoAiTexts.WindowTitleUpscale.Now : PhotoAiTexts.WindowTitleErase.Now;
        Title = baseTitle + " — " + PathText.NameOf(sourcePath);
    }

    void SwitchMode(PhotoAiMode next) {
        if (isRunning || mode == next) return;
        mode = next;
        isComparePhase = false;
        confirmCard.IsVisible = false;
        ClearResult();
        canvas.SetCompareMode(false, null);
        UpdateWindowTitle();
        SyncUi();
    }

    void SyncUi() {
        bool canEdit = !isComparePhase && !isRunning;
        modeUpscaleBtn.Classes.Set("chosen", mode == PhotoAiMode.Upscale);
        modeEraseBtn.Classes.Set("chosen", mode == PhotoAiMode.Erase);
        modeUpscaleBtn.IsEnabled = !isRunning;
        modeEraseBtn.IsEnabled = !isRunning;

        upscaleBar.IsVisible = !isComparePhase && mode == PhotoAiMode.Upscale;
        eraseBar.IsVisible = !isComparePhase && mode == PhotoAiMode.Erase;

        scale2Btn.Classes.Set("chosen", upscaleScale == 2);
        scale4Btn.Classes.Set("chosen", upscaleScale == 4);
        kindPhotoBtn.Classes.Set("chosen", !upscaleAnime);
        kindAnimeBtn.Classes.Set("chosen", upscaleAnime);

        toolBoxBtn.Classes.Set("chosen", canvas.MaskTool == MaskToolKind.Box);
        toolBrushBtn.Classes.Set("chosen", canvas.MaskTool == MaskToolKind.Brush);
        toolEraserBtn.Classes.Set("chosen", canvas.MaskTool == MaskToolKind.Eraser);
        brushSizePanel.IsVisible = canvas.MaskTool != MaskToolKind.Box;
        undoMaskBtn.IsEnabled = canEdit && canvas.CanUndoMask;
        clearMaskBtn.IsEnabled = canEdit && canvas.HasMask;

        engineLocalBtn.Content = mode == PhotoAiMode.Upscale
            ? PhotoAiTexts.EngineLocalEsrgan.Now
            : PhotoAiTexts.EngineLocalLama.Now;
        var apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        bool apiReady = mode == PhotoAiMode.Upscale ? apiCfg.CanUpscale : apiCfg.CanErase;
        engineApiBtn.Content = apiReady
            ? PhotoAiTexts.EngineExternalApiNamed.Format(apiCfg.ProviderDisplayName)
            : PhotoAiTexts.EngineApiNotReady.Now;

        if (!useLocalEngine && !apiReady) useLocalEngine = true;
        engineLocalBtn.Classes.Set("chosen", useLocalEngine);
        engineApiBtn.Classes.Set("chosen", !useLocalEngine);
        engineLocalBtn.IsEnabled = !isRunning;
        engineApiBtn.IsEnabled = !isRunning;

        var neededModel = mode == PhotoAiMode.Upscale ? LocalModelKind.RealEsrgan : LocalModelKind.LaMa;
        bool modelInstalled = LocalAiModels.GetStatus(AppState.Paths, neededModel).Installed;
        downloadBanner.IsVisible = !isComparePhase && useLocalEngine && (!modelInstalled || dlCts != null);
        if (dlCts == null && !modelInstalled) {
            dlBannerMsg.Text = PhotoAiTexts.ModelNeedDownloadHere.Now;
            dlProgress.IsVisible = false;
            dlStartBtn.IsVisible = true;
            dlCancelBtn.IsVisible = false;
        }

        canvas.EraseEditingEnabled = !isComparePhase && !isRunning && mode == PhotoAiMode.Erase;

        stepGuideBar.IsVisible = !isComparePhase && mode == PhotoAiMode.Erase;
        if (stepGuideBar.IsVisible) {
            stepGuideText.Text = canvas.HasMask ? PhotoAiTexts.Step2PhotoRun.Now : PhotoAiTexts.Step1DragErase.Now;
            stepGuideText.Classes.Set("accent", canvas.HasMask);
        }

        editFooter.IsVisible = !isComparePhase;
        compareFooter.IsVisible = isComparePhase;
        statusText.IsVisible = !isComparePhase;
        compareInfoText.IsVisible = isComparePhase;

        bool needDownload = useLocalEngine && !modelInstalled;
        runBtn.Content = needDownload
            ? (mode == PhotoAiMode.Upscale ? PhotoAiTexts.DownloadAndUpscale.Now : PhotoAiTexts.DownloadAndErase.Now)
            : (mode == PhotoAiMode.Upscale ? PhotoAiTexts.RunUpscale.Now : PhotoAiTexts.RunErase.Now);
        runBtn.IsEnabled = sourceSk != null && !isRunning && dlCts == null;
        cancelRunBtn.IsVisible = isRunning;

        if (!isComparePhase && !isRunning) {
            statusText.Text = mode == PhotoAiMode.Upscale ? PhotoAiTexts.UpscaleHint.Now : PhotoAiTexts.EraseHint.Now;
        } else if (isComparePhase && sourceSk != null && resultSk != null) {
            compareInfoText.Text = PhotoAiTexts.SizeInfo.Format(sourceSk.Width, sourceSk.Height, resultSk.Width, resultSk.Height)
                + " · " + PhotoAiTexts.CompareHint.Now;
            replaceBtn.IsEnabled = Catalog.BinFor(sourcePath);
        }
    }

    void StartInlineDownload(bool runAfterDownload = false) {
        if (AppState.Paths == null || dlCts != null) return;
        var kind = mode == PhotoAiMode.Upscale ? LocalModelKind.RealEsrgan : LocalModelKind.LaMa;
        var paths = AppState.Paths;
        dlCts = new CancellationTokenSource();
        var ct = dlCts.Token;

        dlStartBtn.IsVisible = false;
        dlCancelBtn.IsVisible = true;
        dlProgress.IsVisible = true;
        dlProgress.Value = 0;
        dlBannerMsg.Text = PhotoAiTexts.ModelDownloading.Format(0, "0 MB", "...");
        runBtn.IsEnabled = false;

        var prog = new Progress<ModelDownloadProgress>(p => Dispatcher.UIThread.Post(() => {
            if (closed || dlCts == null) return;
            dlProgress.Value = p.Percent;
            dlBannerMsg.Text = p.StageText;
        }));

        _ = Task.Run(() => LocalAiModels.DownloadModelAsync(paths, kind, prog, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            dlCts?.Dispose();
            dlCts = null;
            if (closed) return;
            if (t.IsCompletedSuccessfully) {
                SyncUi();
                if (runAfterDownload) {
                    StartExecution(confirmedApi: false);
                } else {
                    statusText.Text = PhotoAiTexts.ModelDownloadDone.Now;
                }
            } else if (t.IsCanceled) {
                SyncUi();
                statusText.Text = PhotoAiTexts.ModelDownloadCancelled.Now;
            } else {
                SyncUi();
                dlBannerMsg.Text = TextRules.KeepWords(PhotoAiTexts.ModelDownloadFailed.Format(FriendlyError.Explain(t.Exception)));
            }
        }), TaskScheduler.Default);
    }

    void OnRunClicked() {
        if (sourceSk == null || isRunning || dlCts != null) return;
        if (mode == PhotoAiMode.Erase && !canvas.HasMask) {
            statusText.Text = PhotoAiTexts.NeedMask.Now;
            return;
        }
        if (useLocalEngine) {
            var neededModel = mode == PhotoAiMode.Upscale ? LocalModelKind.RealEsrgan : LocalModelKind.LaMa;
            if (!LocalAiModels.GetStatus(AppState.Paths, neededModel).Installed) {
                StartInlineDownload(runAfterDownload: true);
                return;
            }
            StartExecution(confirmedApi: false);
            return;
        }
        var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        string cost = ImageEditApiClient.EstimateCost(cfg, isUpscale: mode == PhotoAiMode.Upscale);
        string sizeLabel = sourceFileBytes > 0 ? LocalAiModels.FormatBytes(sourceFileBytes) : $"{sourceSk.Width}×{sourceSk.Height}";
        confirmCostText.Text = PhotoAiTexts.ConfirmCost.Format(cost);
        confirmTransferText.Text = PhotoAiTexts.ConfirmTransfer.Format(sizeLabel, cfg.ProviderDisplayName);
        confirmCard.IsVisible = true;
    }

    long resultJob;
    void StartExecution(bool confirmedApi) {
        if (sourceSk == null || isRunning) return;
        string stage = useLocalEngine ? PhotoAiTexts.RunningLocal.Now : PhotoAiTexts.RunningApi.Now;
        if (catalog.AiHistory.Begin(sourcePath, AiOperation.Edit, Title ?? PathText.NameOf(sourcePath), stage) is not { } job) {
            statusText.Text = L.P("이미 편집 중인 사진입니다.", "This photo is already being edited.");
            return;
        }
        isRunning = true;
        confirmCard.IsVisible = false;
        runCts?.Cancel();
        runCts = CancellationTokenSource.CreateLinkedTokenSource(job.Stop);
        var ct = runCts.Token;

        statusText.Text = useLocalEngine ? PhotoAiTexts.RunningLocal.Now : PhotoAiTexts.RunningApi.Now;
        SyncUi();

        var srcCopy = sourceSk.Copy();
        SKBitmap? maskCopy = mode == PhotoAiMode.Erase ? canvas.RenderMaskBitmap() : null;
        var paths = AppState.Paths;
        var apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, paths);
        bool local = useLocalEngine;
        var curMode = mode;
        int scale = upscaleScale;
        bool anime = upscaleAnime;

        _ = Task.Run(async () => {
            try {
                ct.ThrowIfCancellationRequested();
                if (local) {
                    if (paths == null) throw new InvalidOperationException("AppPaths unavailable.");
                    if (curMode == PhotoAiMode.Upscale) {
                        return await LocalAiModels.RunUpscaleAsync(paths, srcCopy, scale, anime, ct).ConfigureAwait(false);
                    } else {
                        return LocalAiModels.RunLamaInpaint(paths, srcCopy, maskCopy!, ct);
                    }
                } else {
                    byte[] imgPng = EncodePng(srcCopy);
                    ImageEditApiResult res;
                    if (curMode == PhotoAiMode.Upscale) {
                        res = await ImageEditApiClient.UpscaleAsync(apiCfg, imgPng, scale, ct).ConfigureAwait(false);
                    } else {
                        byte[] whiteOnBlack = EncodeWhiteOnBlackMaskPng(maskCopy!);
                        byte[] openAiAlpha = EncodeOpenAiAlphaMaskPng(srcCopy, maskCopy!);
                        res = await ImageEditApiClient.EraseAsync(apiCfg, imgPng, whiteOnBlack, openAiAlpha, ct).ConfigureAwait(false);
                    }
                    if (!res.Ok) throw new InvalidOperationException(res.Error);
                    using var decoded = SKBitmap.Decode(res.ImageBytes) ?? throw new InvalidDataException("Could not decode returned image.");
                    var bgra = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                    using (var c = new SKCanvas(bgra)) c.DrawBitmap(decoded, 0, 0);
                    return bgra;
                }
            } finally {
                srcCopy.Dispose();
                maskCopy?.Dispose();
            }
        }).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (ct.IsCancellationRequested || t.IsCanceled) job.Cancelled();
            else if (t.IsFaulted) job.Failed(FriendlyError.Explain(t.Exception));
            else job.Done(L.P("미리보기 완료 · 저장은 편집 창에서 할 수 있습니다.", "Preview ready. Save in the editor."));
            isRunning = false;
            runCts?.Dispose();
            runCts = null;
            if (closed) {
                if (t.IsCompletedSuccessfully) t.Result.Dispose();
                return;
            }
            if (t.IsCompletedSuccessfully) {
                ClearResult();
                resultSk = t.Result;
                resultJob = job.Id;
                resultAvalonia = ScreenBitmaps.From(resultSk);
                isComparePhase = true;
                canvas.SetCompareMode(true, resultAvalonia);
                SyncUi();
            } else {
                SyncUi();
                statusText.Text = t.IsCanceled
                    ? PhotoAiTexts.Cancelled.Now
                    : TextRules.KeepWords(FriendlyError.Explain(t.Exception));
            }
        }), TaskScheduler.Default);
    }

    async Task SaveAsNewFileAsync() {
        if (resultSk == null) return;
        saveNewBtn.IsEnabled = false;
        replaceBtn.IsEnabled = false;
        try {
            var bmpCopy = resultSk.Copy();
            string suffix = mode == PhotoAiMode.Upscale ? PhotoAiTexts.SuffixUpscale.Now : PhotoAiTexts.SuffixErase.Now;
            string origExt = Path.GetExtension(sourcePath).ToLowerInvariant();
            string saveExt = origExt is ".jpg" or ".jpeg" ? origExt : ".png";
            string wanted = NewFiles.FolderFor(sourcePath, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
            string stem = NewFiles.StemFor(PathText.NameOf(sourcePath), null, suffix);

            string? savedPath = await Task.Run(() => {
                try {
                    byte[] encoded = EncodeForExtension(bmpCopy, saveExt);
                    foreach (string dir in ViewerSetup.NewFilePlaces(wanted)) {
                        try {
                            string final = Pictures.ReserveName(dir, stem, saveExt);
                            File.WriteAllBytes(final, encoded);
                            if (AiSource.Read(final) is { } output) catalog.AiHistory.RecordedOutput(resultJob, output);
                            _ = catalog.NoteMade(final, sourcePath, MadeHow.NewFile, null);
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
                string msg = PhotoAiTexts.SavedNewNotice.Format(PathText.NameOf(savedPath));
                notifyViewer?.Invoke(msg);
                SavedNotice.Tell(savedPath, elsewhere: false);
                Close();
            } else {
                compareInfoText.Text = ReplaceTexts.Failed.Now;
                saveNewBtn.IsEnabled = true;
                replaceBtn.IsEnabled = Catalog.BinFor(sourcePath);
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            if (!closed) {
                compareInfoText.Text = TextRules.KeepWords(FriendlyError.Explain(ex));
                saveNewBtn.IsEnabled = true;
                replaceBtn.IsEnabled = Catalog.BinFor(sourcePath);
            }
        }
    }

    async Task ReplaceOriginalAsync() {
        if (resultSk == null || AppState.Paths == null) return;
        saveNewBtn.IsEnabled = false;
        replaceBtn.IsEnabled = false;
        try {
            var bmpCopy = resultSk.Copy();
            string origExt = Path.GetExtension(sourcePath).ToLowerInvariant();
            string saveExt = origExt is ".jpg" or ".jpeg" ? origExt : ".png";
            string tempDir = Path.Combine(AppState.Paths.WorkDir, "ai-replace-" + Guid.NewGuid().ToString("N")[..8]);
            string tempFile = Path.Combine(tempDir, Path.GetFileNameWithoutExtension(sourcePath) + saveExt);

            await Task.Run(() => {
                try {
                    Directory.CreateDirectory(tempDir);
                    byte[] encoded = EncodeForExtension(bmpCopy, saveExt);
                    File.WriteAllBytes(tempFile, encoded);
                } finally {
                    bmpCopy.Dispose();
                }
            });

            var outcome = await catalog.ReplaceOriginal(sourcePath, tempFile, new OriginalChange(PhotoEdit: true));
            _ = Task.Run(() => { try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { } });

            if (closed) return;
            if (outcome.Done) {
                if (await Task.Run(() => AiSource.Read(sourcePath)) is { } output) catalog.AiHistory.RecordedOutput(resultJob, output);
                notifyViewer?.Invoke(PhotoAiTexts.ReplacedNotice.Now);
                Close();
            } else {
                compareInfoText.Text = outcome.Words;
                saveNewBtn.IsEnabled = true;
                replaceBtn.IsEnabled = Catalog.BinFor(sourcePath);
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            if (!closed) {
                compareInfoText.Text = TextRules.KeepWords(FriendlyError.Explain(ex));
                saveNewBtn.IsEnabled = true;
                replaceBtn.IsEnabled = Catalog.BinFor(sourcePath);
            }
        }
    }

    void OnWindowKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            if (confirmCard.IsVisible) { confirmCard.IsVisible = false; e.Handled = true; return; }
            if (isRunning) { runCts?.Cancel(); e.Handled = true; return; }
            Close();
            e.Handled = true;
        } else if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !isComparePhase && !isRunning && mode == PhotoAiMode.Erase) {
            canvas.UndoMask();
            e.Handled = true;
        }
    }

    static byte[] EncodePng(SKBitmap bmp) {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static byte[] EncodeForExtension(SKBitmap bmp, string ext) {
        using var img = SKImage.FromBitmap(bmp);
        var fmt = ext is ".jpg" or ".jpeg" ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        using var data = img.Encode(fmt, fmt == SKEncodedImageFormat.Jpeg ? 95 : 100);
        return data.ToArray();
    }

    static byte[] EncodeWhiteOnBlackMaskPng(SKBitmap mask) {
        using var outBmp = new SKBitmap(new SKImageInfo(mask.Width, mask.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var src = mask.GetPixelSpan();
        var dst = outBmp.GetPixelSpan();
        int sr = mask.RowBytes, dr = outBmp.RowBytes;
        for (int y = 0; y < mask.Height; y++) {
            int sOff = y * sr, dOff = y * dr;
            for (int x = 0; x < mask.Width; x++) {
                byte a = src[sOff + x * 4 + 3];
                byte r = src[sOff + x * 4 + 2];
                byte v = (a > 20 && r > 20) ? (byte)255 : (byte)0;
                dst[dOff + x * 4] = v;
                dst[dOff + x * 4 + 1] = v;
                dst[dOff + x * 4 + 2] = v;
                dst[dOff + x * 4 + 3] = 255;
            }
        }
        return EncodePng(outBmp);
    }

    static byte[] EncodeOpenAiAlphaMaskPng(SKBitmap source, SKBitmap mask) {
        // OpenAI Images Edits expects RGBA PNG where alpha=0 marks pixels to edit and alpha=255 keeps pixels.
        using var outBmp = new SKBitmap(new SKImageInfo(mask.Width, mask.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        var srcImg = source.GetPixelSpan();
        var srcMsk = mask.GetPixelSpan();
        var dst = outBmp.GetPixelSpan();
        int ir = source.RowBytes, mr = mask.RowBytes, dr = outBmp.RowBytes;
        for (int y = 0; y < mask.Height; y++) {
            int iOff = y * ir, mOff = y * mr, dOff = y * dr;
            for (int x = 0; x < mask.Width; x++) {
                byte ma = srcMsk[mOff + x * 4 + 3];
                byte mrVal = srcMsk[mOff + x * 4 + 2];
                bool erase = ma > 20 && mrVal > 20;
                if (erase) {
                    dst[dOff + x * 4] = 0;
                    dst[dOff + x * 4 + 1] = 0;
                    dst[dOff + x * 4 + 2] = 0;
                    dst[dOff + x * 4 + 3] = 0;
                } else {
                    dst[dOff + x * 4] = srcImg[iOff + x * 4];
                    dst[dOff + x * 4 + 1] = srcImg[iOff + x * 4 + 1];
                    dst[dOff + x * 4 + 2] = srcImg[iOff + x * 4 + 2];
                    dst[dOff + x * 4 + 3] = 255;
                }
            }
        }
        return EncodePng(outBmp);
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
        Margin = new Thickness(4, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };
}

internal enum MaskToolKind {
    Box,
    Brush,
    Eraser,
}

/// <summary>
/// Interactive photo canvas supporting:
/// - Zoom (mouse wheel) and pan (middle-drag or Shift+drag)
/// - Box-drag and free-brush/eraser masking with undo stack
/// - Smooth before/after comparison slider after processing completes
/// </summary>
internal sealed class PhotoAiCanvas : Control {
    Bitmap? beforeBmp;
    Bitmap? afterBmp;
    int imgW, imgH;

    double zoom = 1.0;
    Vector pan = default;
    bool compareMode;
    double splitRatio = 0.5;

    // Mask state stored as vector operations (boxes + brush strokes) for instant rendering & undo
    sealed record MaskOp(bool IsBox, bool IsErase, Rect BoxRect, List<Point> Points, double Diameter);
    readonly List<MaskOp> ops = [];

    bool draggingPan;
    bool draggingSplit;
    bool draggingMask;
    Point dragStartScreen;
    Vector panStart;
    Point maskStartImg;
    Rect? previewBoxImg;
    List<Point>? activeStrokeImg;

    public MaskToolKind MaskTool { get; set; } = MaskToolKind.Box;
    public double BrushDiameter { get; set; } = 32;
    public bool EraseEditingEnabled { get; set; }
    public bool HasMask => ops.Count > 0;
    public bool CanUndoMask => ops.Count > 0;
    public event Action? MaskChanged;

    static readonly IBrush MaskFill = new SolidColorBrush(Color.FromArgb(135, 255, 68, 68));
    static readonly IPen MaskBoxPen = new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 90, 90)), 2);
    static readonly IPen SplitPen = new Pen(Brushes.White, 2);
    static readonly IBrush BadgeBg = new SolidColorBrush(Color.FromArgb(180, 20, 20, 24));
    static readonly IBrush HandleBg = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
    static readonly IBrush HandleFg = new SolidColorBrush(Color.FromRgb(25, 25, 28));

    public void SetSource(Bitmap bmp, int width, int height) {
        beforeBmp = bmp;
        imgW = width;
        imgH = height;
        ops.Clear();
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
        zoom = Math.Clamp(1.0 / Math.Max(0.01, fitScale), 0.25, 8.0);
        pan = default;
        InvalidateVisual();
    }

    public void UndoMask() {
        if (ops.Count == 0) return;
        ops.RemoveAt(ops.Count - 1);
        InvalidateVisual();
        MaskChanged?.Invoke();
    }

    public void ClearMask() {
        if (ops.Count == 0) return;
        ops.Clear();
        InvalidateVisual();
        MaskChanged?.Invoke();
    }

    /// <summary>Renders the current mask operations into an image-sized SKBitmap (red/opaque where marked).</summary>
    public SKBitmap RenderMaskBitmap() {
        var bmp = new SKBitmap(new SKImageInfo(Math.Max(1, imgW), Math.Max(1, imgH), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        using var drawPaint = new SKPaint { Color = SKColors.Red, IsAntialias = false, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint { Color = SKColors.Red, IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var erasePaint = new SKPaint { BlendMode = SKBlendMode.Clear, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };

        foreach (var op in ops) {
            if (op.IsBox) {
                var r = SKRect.Create((float)op.BoxRect.X, (float)op.BoxRect.Y, (float)op.BoxRect.Width, (float)op.BoxRect.Height);
                c.DrawRect(r, drawPaint);
            } else if (op.Points.Count > 0) {
                var p = op.IsErase ? erasePaint : strokePaint;
                p.StrokeWidth = (float)op.Diameter;
                if (op.Points.Count == 1) {
                    using var dot = new SKPaint {
                        Color = SKColors.Red,
                        BlendMode = op.IsErase ? SKBlendMode.Clear : SKBlendMode.SrcOver,
                        Style = SKPaintStyle.Fill,
                    };
                    c.DrawCircle((float)op.Points[0].X, (float)op.Points[0].Y, (float)(op.Diameter / 2), dot);
                } else {
                    using var path = new SKPath();
                    path.MoveTo((float)op.Points[0].X, (float)op.Points[0].Y);
                    for (int i = 1; i < op.Points.Count; i++)
                        path.LineTo((float)op.Points[i].X, (float)op.Points[i].Y);
                    c.DrawPath(path, p);
                }
            }
        }
        return bmp;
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

    Point ScreenToImage(Point p) {
        var r = ImageDisplayRect();
        if (r.Width <= 0 || r.Height <= 0) return default;
        double ix = (p.X - r.X) / r.Width * imgW;
        double iy = (p.Y - r.Y) / r.Height * imgH;
        return new Point(Math.Clamp(ix, 0, imgW), Math.Clamp(iy, 0, imgH));
    }

    Point ImageToScreen(Point p, Rect r) =>
        new(r.X + p.X / imgW * r.Width, r.Y + p.Y / imgH * r.Height);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        if (imgW <= 0) return;
        double factor = e.Delta.Y > 0 ? 1.18 : 1.0 / 1.18;
        double nextZoom = Math.Clamp(zoom * factor, 0.25, 10.0);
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

        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift))) {
            draggingPan = true;
            dragStartScreen = pos;
            panStart = pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed) return;

        if (compareMode) {
            draggingSplit = true;
            UpdateSplitFromScreenX(pos.X);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (EraseEditingEnabled && imgW > 0) {
            draggingMask = true;
            maskStartImg = ScreenToImage(pos);
            if (MaskTool == MaskToolKind.Box) {
                previewBoxImg = new Rect(maskStartImg, maskStartImg);
            } else {
                activeStrokeImg = [maskStartImg];
            }
            e.Pointer.Capture(this);
            InvalidateVisual();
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
            return;
        }
        if (draggingMask) {
            var cur = ScreenToImage(pos);
            if (MaskTool == MaskToolKind.Box) {
                double x = Math.Min(maskStartImg.X, cur.X);
                double y = Math.Min(maskStartImg.Y, cur.Y);
                double w = Math.Abs(cur.X - maskStartImg.X);
                double h = Math.Abs(cur.Y - maskStartImg.Y);
                previewBoxImg = new Rect(x, y, w, h);
            } else if (activeStrokeImg != null) {
                activeStrokeImg.Add(cur);
            }
            InvalidateVisual();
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
            return;
        }
        if (draggingMask) {
            draggingMask = false;
            e.Pointer.Capture(null);
            if (MaskTool == MaskToolKind.Box && previewBoxImg is { Width: >= 2, Height: >= 2 } box) {
                ops.Add(new MaskOp(true, false, box, [], 0));
                MaskChanged?.Invoke();
            } else if (activeStrokeImg is { Count: > 0 } pts) {
                double scale = ImageDisplayRect().Width / Math.Max(1, imgW);
                double imgDiameter = BrushDiameter / Math.Max(0.05, scale);
                ops.Add(new MaskOp(false, MaskTool == MaskToolKind.Eraser, default, pts, imgDiameter));
                MaskChanged?.Invoke();
            }
            previewBoxImg = null;
            activeStrokeImg = null;
            InvalidateVisual();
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

            // Left: Before (original)
            using (context.PushClip(new Rect(0, 0, Math.Max(0, splitX), Bounds.Height))) {
                context.DrawImage(beforeBmp, srcFull, r);
            }

            // Right: After (result)
            var afterFull = new Rect(0, 0, afterBmp.PixelSize.Width, afterBmp.PixelSize.Height);
            using (context.PushClip(new Rect(splitX, 0, Math.Max(0, Bounds.Width - splitX), Bounds.Height))) {
                context.DrawImage(afterBmp, afterFull, r);
            }

            // Divider line + drag handle
            context.DrawLine(SplitPen, new Point(splitX, Math.Max(0, r.Y)), new Point(splitX, Math.Min(Bounds.Height, r.Bottom)));
            double midY = Math.Clamp(r.Y + r.Height / 2, 24, Math.Max(24, Bounds.Height - 24));
            context.DrawEllipse(HandleBg, SplitPen, new Point(splitX, midY), 15, 15);
            var arrows = new FormattedText("◀▶", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 11, HandleFg);
            context.DrawText(arrows, new Point(splitX - arrows.Width / 2, midY - arrows.Height / 2));

            // Corner badges
            DrawBadge(context, PhotoAiTexts.LabelBefore.Now, 12, 12);
            var afterFt = new FormattedText(PhotoAiTexts.LabelAfter.Now, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
            DrawBadge(context, PhotoAiTexts.LabelAfter.Now, Math.Max(12, Bounds.Width - afterFt.Width - 28), 12);
            return;
        }

        // Edit mode
        context.DrawImage(beforeBmp, srcFull, r);

        if (EraseEditingEnabled) {
            double scale = r.Width / Math.Max(1, imgW);
            foreach (var op in ops) {
                if (op.IsBox) {
                    var tl = ImageToScreen(op.BoxRect.TopLeft, r);
                    var br = ImageToScreen(op.BoxRect.BottomRight, r);
                    context.DrawRectangle(MaskFill, MaskBoxPen, new Rect(tl, br));
                } else if (op.Points.Count > 0) {
                    double screenDiam = Math.Max(2, op.Diameter * scale);
                    var brush = op.IsErase ? new SolidColorBrush(Color.FromArgb(140, 30, 30, 35)) : MaskFill;
                    var pen = new Pen(brush, screenDiam, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                    if (op.Points.Count == 1) {
                        context.DrawEllipse(brush, null, ImageToScreen(op.Points[0], r), screenDiam / 2, screenDiam / 2);
                    } else {
                        for (int i = 1; i < op.Points.Count; i++)
                            context.DrawLine(pen, ImageToScreen(op.Points[i - 1], r), ImageToScreen(op.Points[i], r));
                    }
                }
            }
            if (previewBoxImg is { } pb) {
                var tl = ImageToScreen(pb.TopLeft, r);
                var br = ImageToScreen(pb.BottomRight, r);
                context.DrawRectangle(MaskFill, MaskBoxPen, new Rect(tl, br));
            }
            if (activeStrokeImg is { Count: > 0 } st) {
                var brush = MaskTool == MaskToolKind.Eraser ? new SolidColorBrush(Color.FromArgb(140, 30, 30, 35)) : MaskFill;
                var pen = new Pen(brush, Math.Max(2, BrushDiameter), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                if (st.Count == 1) {
                    context.DrawEllipse(brush, null, ImageToScreen(st[0], r), BrushDiameter / 2, BrushDiameter / 2);
                } else {
                    for (int i = 1; i < st.Count; i++)
                        context.DrawLine(pen, ImageToScreen(st[i - 1], r), ImageToScreen(st[i], r));
                }
            }
        }
    }

    static void DrawBadge(DrawingContext ctx, string text, double x, double y) {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        ctx.DrawRectangle(BadgeBg, null, new RoundedRect(new Rect(x, y, ft.Width + 16, ft.Height + 8), 6));
        ctx.DrawText(ft, new Point(x + 8, y + 4));
    }
}
