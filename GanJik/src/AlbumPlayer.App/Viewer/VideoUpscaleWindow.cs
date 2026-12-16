using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// Interactive window for upscaling short video clips using either free local Real-ESRGAN-ncnn-vulkan
/// (with on-demand download inside the window) or an external AI API (fal.ai / Replicate) with
/// upfront resolution/frame-count preview, GPU-tailored guidance, and >30 s safety warnings.
/// </summary>
public sealed class VideoUpscaleWindow : AppWindow {
    readonly Catalog catalog;
    readonly string sourcePath;
    readonly Action<VideoUpscaleJobRequest> onEnqueue;

    double durationSec;
    long sourceFileBytes;
    int sourceW;
    int sourceH;
    double sourceFps = 30.0;
    bool infoLoaded;
    GpuAdviceInfo gpuInfo = new(GpuTier.Unknown, "");

    bool useRange;
    VideoUpscaleMethod selectedMethod = VideoUpscaleMethod.LocalRealEsrgan;
    int selectedScale = 2;
    VideoUpscaleModel selectedModel = VideoUpscaleModel.FastAnime;
    bool closed;

    CancellationTokenSource? probeCts;
    CancellationTokenSource? dlCts;

    // UI elements
    readonly TextBlock resolutionText, frameEstimateText;

    readonly Button rangeWholeBtn, rangePartBtn;
    readonly StackPanel rangeInputsPanel;
    readonly TextBox startSecBox, endSecBox;
    readonly TextBlock rangeSummaryText;

    readonly Button engineLocalBtn, engineApiBtn;
    readonly Button scale2Btn, scale4Btn;
    readonly Border modelCard;
    readonly Button modelFastBtn, modelGeneralBtn;
    readonly TextBlock modelDescText;

    readonly Border esrganBanner;
    readonly TextBlock esrganBannerMsg;
    readonly ProgressBar esrganProgress;
    readonly Button esrganDlBtn, esrganCancelBtn;

    readonly Border gpuCard;
    readonly TextBlock gpuAdviceText;
    readonly Border localLongWarnBanner;

    readonly Border apiCard;
    readonly Border apiLongWarnBanner;
    readonly TextBlock apiCostText, apiSetupText;
    readonly Button apiOpenSettingsBtn;

    readonly TextBlock errorText;
    // Second-click confirmation before sending a clip to an external API.
    Border? apiConfirmCard;
    TextBlock? apiConfirmCostText, apiConfirmTransferText;
    bool apiConfirmed;
    readonly Button enqueueBtn;

    public VideoUpscaleWindow(
        Catalog catalog,
        string sourcePath,
        double durationMs,
        double? initialStartMs,
        double? initialEndMs,
        Action<VideoUpscaleJobRequest> onEnqueue)
        : base(canFullScreen: false) {
        this.catalog = catalog;
        this.sourcePath = sourcePath;
        this.onEnqueue = onEnqueue;

        durationSec = Math.Max(0.1, durationMs / 1000.0);
        useRange = initialStartMs.HasValue && initialEndMs.HasValue && initialEndMs.Value > initialStartMs.Value + 50;

        // The file's size (for the size estimate) is read on a worker; the estimate fills in when it comes.
        _ = Task.Run(() => { try { return new FileInfo(sourcePath).Length; } catch { return 0L; } }).ContinueWith(size => Dispatcher.UIThread.Post(() => {
            sourceFileBytes = size.IsCompletedSuccessfully ? size.Result : 0;
            if (!closed) SyncUi();
        }), TaskScheduler.Default);

        SetBaseSize(620, 560, 480, 420);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = VideoUpscaleTexts.WindowTitle.Now + " — " + PathText.NameOf(sourcePath);

        var scrollContent = new StackPanel { Spacing = 10, Margin = new Thickness(14, 12, 14, 12) };

        // 1. Expected output summary (resolution + frame count)
        resolutionText = new TextBlock {
            Text = VideoUpscaleTexts.ReadingInfo.Now,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        frameEstimateText = new TextBlock {
            FontSize = 12,
            Foreground = BrushOf("TextMuted"),
            TextWrapping = TextWrapping.Wrap,
        };
        scrollContent.Children.Add(CardSection(VideoUpscaleTexts.SummaryTitle.Now, resolutionText, frameEstimateText));

        // 2. Range card
        rangeWholeBtn = Chip(VideoAiTexts.RangeWhole.Now, () => { useRange = false; SyncUi(); });
        rangePartBtn = Chip(VideoAiTexts.RangePart.Now, () => { useRange = true; SyncUi(); });

        double initStart = useRange ? Math.Clamp(initialStartMs!.Value / 1000.0, 0, durationSec) : 0;
        double initEnd = useRange ? Math.Clamp(initialEndMs!.Value / 1000.0, initStart, durationSec) : Math.Min(durationSec, 10.0);

        startSecBox = NumBox(initStart);
        endSecBox = NumBox(initEnd);
        startSecBox.TextChanged += (_, _) => UpdateDynamicEstimates();
        endSecBox.TextChanged += (_, _) => UpdateDynamicEstimates();

        rangeInputsPanel = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = {
                SubLabel(VideoAiTexts.RangeStart.Now), startSecBox,
                SubLabel(VideoAiTexts.RangeEnd.Now), endSecBox,
            },
        };
        rangeSummaryText = new TextBlock { FontSize = 12, Foreground = BrushOf("TextMuted") };

        scrollContent.Children.Add(CardSection(VideoAiTexts.RangeLabel.Now,
            new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { rangeWholeBtn, rangePartBtn } },
            rangeInputsPanel,
            rangeSummaryText));

        // 3. Engine & Scale card
        errorText = new TextBlock {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(210, 60, 60)),
            IsVisible = false,
        };
        engineLocalBtn = FullWidthChoiceBtn(VideoUpscaleTexts.EngineLocal.Now, () => {
            selectedMethod = VideoUpscaleMethod.LocalRealEsrgan;
            errorText.IsVisible = false;
            SyncUi();
        });
        engineApiBtn = FullWidthChoiceBtn(VideoUpscaleTexts.EngineApi.Now, () => {
            selectedMethod = VideoUpscaleMethod.ExternalApi;
            errorText.IsVisible = false;
            SyncUi();
        });

        scale2Btn = Chip(PhotoAiTexts.Scale2x.Now, () => { selectedScale = 2; SyncUi(); });
        scale4Btn = Chip(PhotoAiTexts.Scale4x.Now, () => { selectedScale = 4; SyncUi(); });
        var scaleRow = new StackPanel {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { SubLabel(PhotoAiTexts.ScaleLabel.Now), scale2Btn, scale4Btn },
        };

        scrollContent.Children.Add(CardSection(PhotoAiTexts.EngineLabel.Now,
            new StackPanel { Spacing = 5, Children = { engineLocalBtn, engineApiBtn } },
            scaleRow));

        // 4. Local Real-ESRGAN model card
        modelFastBtn = FullWidthChoiceBtn(VideoUpscaleTexts.ModelFastAnime.Now, () => {
            selectedModel = VideoUpscaleModel.FastAnime;
            SyncUi();
        });
        modelGeneralBtn = FullWidthChoiceBtn(VideoUpscaleTexts.ModelGeneral.Now, () => {
            selectedModel = VideoUpscaleModel.General;
            SyncUi();
        });
        modelDescText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = BrushOf("TextMuted") };
        modelCard = CardSection(VideoUpscaleTexts.ModelLabel.Now,
            new StackPanel { Spacing = 5, Children = { modelFastBtn, modelGeneralBtn } },
            modelDescText);
        scrollContent.Children.Add(modelCard);

        // 5. Inline Real-ESRGAN download banner (shown when local engine selected and model not installed)
        esrganBannerMsg = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = VideoUpscaleTexts.EsrganNeedDownload.Now };
        esrganProgress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, IsVisible = false };
        esrganDlBtn = AccentBtn(VideoUpscaleTexts.DownloadEsrgan.Now, () => _ = DownloadRealEsrganAsync(runAfterDownload: false));
        esrganCancelBtn = SmallBtn(PhotoAiTexts.ModelCancel.Now, () => dlCts?.Cancel());
        esrganCancelBtn.IsVisible = false;
        esrganBanner = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Accent"),
            Background = BrushOf("Surface"),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    esrganBannerMsg,
                    esrganProgress,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { esrganDlBtn, esrganCancelBtn } },
                },
            },
        };
        scrollContent.Children.Add(esrganBanner);

        // 6. GPU-tailored local guidance + >30s integrated GPU warning
        gpuAdviceText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = BrushOf("TextMuted") };
        localLongWarnBanner = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6)),
            Background = new SolidColorBrush(Color.FromArgb(28, 245, 158, 11)),
            Child = new TextBlock {
                Text = VideoUpscaleTexts.LocalLongWarning.Now,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            },
        };
        gpuCard = new Border {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = BrushOf("Surface"),
            Child = new StackPanel { Spacing = 6, Children = { gpuAdviceText, localLongWarnBanner } },
        };
        scrollContent.Children.Add(gpuCard);

        // 7. External API cost & >30s safety card
        apiLongWarnBanner = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6)),
            Background = new SolidColorBrush(Color.FromArgb(28, 245, 158, 11)),
            Child = new TextBlock {
                Text = VideoUpscaleTexts.ApiLongWarning.Now,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            },
        };
        apiCostText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        apiSetupText = new TextBlock {
            Text = VideoUpscaleTexts.ApiNeedSetup.Now,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = BrushOf("TextMuted"),
            IsVisible = false,
        };
        apiOpenSettingsBtn = SmallBtn(PhotoAiTexts.OpenAiSettings.Now, () => {
            OptionsWindow.Open(this, "ai.media", AppSettings.ImgEditProvider.Key);
        });
        apiCard = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = BrushOf("Surface"),
            Child = new StackPanel {
                Spacing = 6,
                Children = { apiLongWarnBanner, apiCostText, apiSetupText, apiOpenSettingsBtn },
            },
        };
        scrollContent.Children.Add(apiCard);
        scrollContent.Children.Add(errorText);

        var scroll = new ScrollViewer { Content = scrollContent };

        enqueueBtn = AccentBtn(VideoAiTexts.EnqueueBtn.Now, EnqueueAndClose);
        var closeBtn = SmallBtn(VideoAiTexts.CloseBtn.Now, Close);

        apiConfirmCostText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        apiConfirmTransferText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        apiConfirmCard = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = BrushOf("Surface"),
            Child = new StackPanel {
                Spacing = 5,
                Children = {
                    new TextBlock { Text = PhotoAiTexts.ConfirmTitle.Now, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    apiConfirmCostText,
                    apiConfirmTransferText,
                    new WrapPanel {
                        ItemSpacing = 8,
                        LineSpacing = 6,
                        Margin = new Thickness(0, 4, 0, 0),
                        Children = {
                            AccentBtn(PhotoAiTexts.ConfirmProceed.Now, () => {
                                apiConfirmCard!.IsVisible = false;
                                apiConfirmed = true;
                                try { EnqueueAndClose(); } finally { apiConfirmed = false; }
                            }),
                            SmallBtn(PhotoAiTexts.ModelCancel.Now, () => apiConfirmCard!.IsVisible = false),
                        },
                    },
                },
            },
        };
        var footer = new Border {
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = BrushOf("Border"),
            Padding = new Thickness(14, 8, 14, 10),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    apiConfirmCard,
                    new StackPanel {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { closeBtn, enqueueBtn },
                    },
                },
            },
        };

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(scroll);
        Content = root;

        KeyDown += OnWindowKeyDown;
        Closed += (_, _) => {
            closed = true;
            probeCts?.Cancel();
            dlCts?.Cancel();
        };

        SyncUi();
        LoadMetadataAndGpuAsync();
    }

    void OnWindowKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            Close();
            e.Handled = true;
        }
    }

    void LoadMetadataAndGpuAsync() {
        probeCts = new CancellationTokenSource();
        var ct = probeCts.Token;
        string? ffprobe = catalog.FfprobePath;

        _ = Task.Run(() => {
            var gpu = LocalAiModels.DetectGpuAdvice();
            int w = 0, h = 0;
            double durSec = durationSec;
            double fps = 30.0;
            if (ffprobe != null) {
                var facts = Ffmpeg.Probe(ffprobe, sourcePath, ct);
                if (facts != null) {
                    (w, h) = facts.Upright;
                    if (facts.DurationMs > 0) durSec = facts.DurationMs / 1000.0;
                }
                double probedFps = Ffmpeg.PicturesASecond(ffprobe, sourcePath, ct);
                if (double.IsFinite(probedFps) && probedFps > 0.1 && probedFps <= 240) fps = probedFps;
            }
            return (gpu, w, h, durSec, fps);
        }, ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || !t.IsCompletedSuccessfully) return;
            var (gpu, w, h, durSec, fps) = t.Result;
            gpuInfo = gpu;
            sourceW = w;
            sourceH = h;
            sourceFps = fps;
            if (durSec > 0.1) durationSec = durSec;
            infoLoaded = true;
            SyncUi();
        }), TaskScheduler.Default);
    }

    internal void Resume(VideoPlan plan) {
        selectedMethod = plan.ScaleMethod!.Value;
        selectedScale = plan.Scale;
        selectedModel = plan.Model;
        useRange = plan.StartSec != null || plan.EndSec != null;
        SyncUi();
    }
    void SyncUi() {
        rangeWholeBtn.Classes.Set("chosen", !useRange);
        rangePartBtn.Classes.Set("chosen", useRange);
        rangeInputsPanel.IsVisible = useRange;

        bool isLocal = selectedMethod == VideoUpscaleMethod.LocalRealEsrgan;
        engineLocalBtn.Classes.Set("chosen", isLocal);
        engineApiBtn.Classes.Set("chosen", !isLocal);

        var apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        if (engineApiBtn.Content is TextBlock apiTb) {
            apiTb.Text = apiCfg.CanVideoUpscale
                ? VideoUpscaleTexts.EngineApiNamed.Format(apiCfg.ProviderDisplayName)
                : VideoUpscaleTexts.EngineApi.Now;
        }

        scale2Btn.Classes.Set("chosen", selectedScale == 2);
        scale4Btn.Classes.Set("chosen", selectedScale == 4);

        modelCard.IsVisible = isLocal;
        modelFastBtn.Classes.Set("chosen", selectedModel == VideoUpscaleModel.FastAnime);
        modelGeneralBtn.Classes.Set("chosen", selectedModel == VideoUpscaleModel.General);
        modelDescText.Text = selectedModel == VideoUpscaleModel.General
            ? VideoUpscaleTexts.ModelGeneralDesc.Now
            : VideoUpscaleTexts.ModelFastDesc.Now;

        bool esrganInstalled = LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.RealEsrgan).Installed;
        esrganBanner.IsVisible = isLocal && !esrganInstalled;
        enqueueBtn.Content = (isLocal && !esrganInstalled)
            ? PhotoAiTexts.DownloadAndStart.Now
            : VideoAiTexts.EnqueueBtn.Now;
        enqueueBtn.IsEnabled = dlCts == null;

        gpuCard.IsVisible = isLocal;
        gpuAdviceText.Text = gpuInfo.Tier switch {
            GpuTier.Discrete => VideoUpscaleTexts.GpuDiscrete.Format(gpuInfo.GpuName),
            GpuTier.Integrated => VideoUpscaleTexts.GpuIntegrated.Format(gpuInfo.GpuName),
            _ => VideoUpscaleTexts.GpuUnknown.Now,
        };

        apiCard.IsVisible = !isLocal;
        UpdateDynamicEstimates();
    }

    (double Start, double End, bool Valid) ReadEffectiveRange() {
        if (!useRange) return (0, durationSec, true);
        return CutRules.VideoRangeSeconds(durationSec, ParseDouble(startSecBox.Text, double.NaN), ParseDouble(endSecBox.Text, double.NaN));
    }

    void UpdateDynamicEstimates() {
        if (apiConfirmCard != null) apiConfirmCard.IsVisible = false;
        var (s, e, valid) = ReadEffectiveRange();
        double clipSec = valid ? e - s : 0;
        rangeSummaryText.Text = valid
            ? VideoAiTexts.RangeSummary.Format(TimeText.Length(clipSec * 1000))
            : VideoAiTexts.InvalidRange.Now;

        if (infoLoaded && sourceW >= 8 && sourceH >= 8) {
            int outW = Math.Max(2, (sourceW * selectedScale) / 2 * 2);
            int outH = Math.Max(2, (sourceH * selectedScale) / 2 * 2);
            resolutionText.Text = VideoUpscaleTexts.ResolutionLine.Format(sourceW, sourceH, outW, outH, selectedScale);
        }

        long estFrames = Math.Max(1, (long)Math.Round(clipSec * sourceFps));
        frameEstimateText.Text = VideoUpscaleTexts.FrameEstimateLine.Format(
            estFrames.ToString("N0", CultureInfo.InvariantCulture),
            sourceFps.ToString("0.#", CultureInfo.InvariantCulture),
            TimeText.Length(clipSec * 1000));

        // Integrated/unknown GPU >30s local time warning
        localLongWarnBanner.IsVisible = selectedMethod == VideoUpscaleMethod.LocalRealEsrgan
            && gpuInfo.Tier != GpuTier.Discrete
            && clipSec > 30.0;

        if (selectedMethod != VideoUpscaleMethod.ExternalApi) return;

        var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        bool ready = cfg.CanVideoUpscale;
        apiSetupText.IsVisible = !ready;
        apiOpenSettingsBtn.IsVisible = !ready;

        // >30s cost-bomb safety banner
        apiLongWarnBanner.IsVisible = clipSec > 30.0;

        var (sizeStr, costStr, provName) = ApiEstimate(cfg, clipSec, ready);
        apiCostText.Text = VideoAiTexts.ApiCostSummary.Format(sizeStr, costStr, provName);
    }

    (string Size, string Cost, string Provider) ApiEstimate(ImageEditApiConfig cfg, double clipSec, bool ready) {
        long estBytes = durationSec > 0 && sourceFileBytes > 0
            ? (long)Math.Max(256 * 1024, sourceFileBytes * (clipSec / durationSec))
            : (long)(clipSec * 600 * 1024);
        return (
            LocalAiModels.FormatBytes(estBytes),
            ImageEditApiClient.EstimateVideoUpscaleCost(cfg, clipSec, selectedScale),
            ready ? cfg.ProviderDisplayName : "fal.ai / Replicate");
    }

    async Task DownloadRealEsrganAsync(bool runAfterDownload = false) {
        if (AppState.Paths == null || dlCts != null) return;
        dlCts = new CancellationTokenSource();
        esrganDlBtn.IsEnabled = false;
        enqueueBtn.IsEnabled = false;
        esrganCancelBtn.IsVisible = true;
        esrganProgress.IsVisible = true;
        esrganProgress.Value = 0;

        var progress = new Progress<ModelDownloadProgress>(p => Dispatcher.UIThread.Post(() => {
            if (closed) return;
            esrganProgress.Value = p.Percent;
            esrganBannerMsg.Text = p.StageText;
        }));

        bool succeeded = false;
        try {
            await LocalAiModels.DownloadModelAsync(AppState.Paths, LocalModelKind.RealEsrgan, progress, dlCts.Token);
            if (closed) return;
            succeeded = true;
            esrganBannerMsg.Text = PhotoAiTexts.ModelDownloadDone.Now;
        } catch (OperationCanceledException) {
            if (!closed) esrganBannerMsg.Text = PhotoAiTexts.ModelDownloadCancelled.Now;
        } catch (Exception ex) {
            if (!closed) esrganBannerMsg.Text = PhotoAiTexts.ModelDownloadFailed.Format(ex.Message);
        } finally {
            dlCts?.Dispose();
            dlCts = null;
            if (!closed) {
                esrganDlBtn.IsEnabled = true;
                enqueueBtn.IsEnabled = true;
                esrganCancelBtn.IsVisible = false;
                esrganProgress.IsVisible = false;
                SyncUi();
            }
        }
        if (succeeded && runAfterDownload && !closed) {
            EnqueueAndClose();
        }
    }

    void EnqueueAndClose() {
        var (s, e, valid) = ReadEffectiveRange();
        if (!valid) {
            ShowError(VideoAiTexts.InvalidRange.Now);
            return;
        }
        if (selectedMethod == VideoUpscaleMethod.LocalRealEsrgan
            && !LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.RealEsrgan).Installed) {
            errorText.IsVisible = false;
            _ = DownloadRealEsrganAsync(runAfterDownload: true);
            return;
        }
        ImageEditApiConfig? apiCfg = null;
        if (selectedMethod == VideoUpscaleMethod.ExternalApi) {
            apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            if (!apiCfg.CanVideoUpscale) {
                ShowError(VideoUpscaleTexts.ApiNeedSetup.Now);
                return;
            }
        }

        // External API: show what will be sent, where, and the estimated cost, and wait for a second click.
        if (apiCfg != null && !apiConfirmed) {
            var (sizeStr, costStr, provName) = ApiEstimate(apiCfg, (e - s), ready: true);
            apiConfirmCostText!.Text = PhotoAiTexts.ConfirmCost.Format(costStr);
            apiConfirmTransferText!.Text = VideoAiTexts.ConfirmTransfer.Format(TimeText.Length((e - s) * 1000), sizeStr, provName);
            errorText.IsVisible = false;
            apiConfirmCard!.IsVisible = true;
            return;
        }

        var req = new VideoUpscaleJobRequest {
            SourcePath = sourcePath,
            Method = selectedMethod,
            Scale = selectedScale,
            Model = selectedModel,
            StartSec = useRange ? s : null,
            EndSec = useRange ? e : null,
            ApiConfig = apiCfg,
        };
        onEnqueue(req);
        Close();
    }

    void ShowError(string msg) {
        errorText.Text = msg;
        errorText.IsVisible = true;
    }

    static double ParseDouble(string? text, double fallback) {
        string clean = (text ?? "").Trim().Replace(',', '.');
        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? v
            : fallback;
    }

    Border CardSection(string heading, params Control[] children) {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeight.SemiBold });
        foreach (var c in children) stack.Children.Add(c);
        return new Border {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = BrushOf("Surface"),
            Child = stack,
        };
    }

    static Button FullWidthChoiceBtn(string label, Action onClick) {
        var btn = new Button {
            Classes = { "plain" },
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 6),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    static TextBox NumBox(double initial) => new() {
        Classes = { "number" },
        Width = 68,
        MinHeight = 26,
        Padding = new Thickness(6, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Text = initial.ToString("0.0#####", CultureInfo.InvariantCulture),
    };

    static Button Chip(string text, Action onClick) {
        var b = new Button { Classes = { "plain" }, Content = text, Padding = new Thickness(10, 4), FontSize = 12 };
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button SmallBtn(string text, Action onClick) {
        var b = new Button { Classes = { "plain" }, Content = text, Padding = new Thickness(8, 4), FontSize = 12 };
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button AccentBtn(string text, Action onClick) {
        var b = new Button { Classes = { "accent" }, Content = text, Padding = new Thickness(12, 6), FontSize = 12.5, FontWeight = FontWeight.SemiBold };
        b.Click += (_, _) => onClick();
        return b;
    }

    TextBlock SubLabel(string text) => new() {
        Text = text,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = BrushOf("TextMuted"),
    };

    IBrush BrushOf(string key) => this.TryFindResource(key, ActualThemeVariant, out object? obj) && obj is IBrush b ? b : Brushes.Gray;
}
