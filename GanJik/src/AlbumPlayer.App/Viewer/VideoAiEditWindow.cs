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
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// Interactive window for erasing text and watermarks from videos.
/// Displays the current video frame with a time scrub slider, supports drawing/moving/resizing/deleting
/// multiple boxes, range selection, four processing modes (offline delogo, offline temporal median,
/// local LaMa ONNX, external AI API with >30 s cost-bomb guard), and enqueuing to MakeLine.
/// </summary>
public sealed class VideoAiEditWindow : AppWindow {
    readonly Catalog catalog;
    readonly string sourcePath;
    readonly Action<VideoEraseJobRequest> onEnqueue;

    double durationSec;
    double currentSec;
    long sourceFileBytes;
    bool useRange;
    VideoEraseMethod selectedMethod = VideoEraseMethod.Delogo;
    bool closed;
    bool syncingControls;

    Bitmap? previewBitmap;
    Bitmap? previewErasedBitmap;
    CancellationTokenSource? frameCts;
    CancellationTokenSource? previewCts;
    CancellationTokenSource? dlCts;
    DispatcherTimer? seekDebounce;
    bool isPreviewing;

    // UI elements
    readonly VideoBoxCanvas canvas;
    readonly TextBlock boxCountText, seekTimeText, frameStatusText;
    readonly Button deleteBoxBtn, clearBoxesBtn;
    readonly Border stepGuideBar, previewCompareBar;
    readonly TextBlock stepGuideText;
    readonly Button cmpSplitBtn, cmpBeforeBtn, cmpAfterBtn, cmpBackBtn;
    readonly Slider seekSlider;

    readonly Button rangeWholeBtn, rangePartBtn;
    readonly StackPanel rangeInputsPanel;
    readonly TextBox startSecBox, endSecBox;
    readonly TextBlock rangeSummaryText;

    readonly List<(VideoEraseMethod Method, Button Btn)> methodButtons = [];
    readonly TextBlock methodDescText, gpuAdviceText;

    readonly Border lamaBanner;
    readonly TextBlock lamaBannerMsg;
    readonly ProgressBar lamaProgress;
    readonly Button lamaDlBtn, lamaCancelBtn;

    readonly Border apiCard;
    readonly Border apiLongWarnBanner;
    readonly TextBlock apiCostText, apiSetupText;
    readonly Button apiOpenSettingsBtn;

    readonly TextBlock errorText;
    // Second-click confirmation before sending a clip to an external API.
    Border? apiConfirmCard;
    TextBlock? apiConfirmCostText, apiConfirmTransferText;
    bool apiConfirmed;
    readonly Button previewFrameBtn, enqueueBtn;

    public VideoAiEditWindow(
        Catalog catalog,
        string sourcePath,
        double initialTimeSec,
        double durationMs,
        double? initialStartMs,
        double? initialEndMs,
        Action<VideoEraseJobRequest> onEnqueue)
        : base(canFullScreen: false) {
        this.catalog = catalog;
        this.sourcePath = sourcePath;
        this.onEnqueue = onEnqueue;

        durationSec = Math.Max(0.1, durationMs / 1000.0);
        currentSec = Math.Clamp(initialTimeSec, 0, Math.Max(0, durationSec - 0.05));
        useRange = initialStartMs.HasValue && initialEndMs.HasValue && initialEndMs.Value > initialStartMs.Value + 50;

        // The file's size (for the size estimate) is read on a worker; the estimate fills in when it comes.
        _ = Task.Run(() => { try { return new FileInfo(sourcePath).Length; } catch { return 0L; } }).ContinueWith(size => Dispatcher.UIThread.Post(() => {
            sourceFileBytes = size.IsCompletedSuccessfully ? size.Result : 0;
            if (!closed) SyncUi();
        }), TaskScheduler.Default);

        SetBaseSize(950, 620, 760, 500);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = VideoAiTexts.WindowTitle.Now + " — " + PathText.NameOf(sourcePath);

        // ── Left column: Box toolbar + Preview canvas + Seek slider ──
        boxCountText = new TextBlock {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = BrushOf("TextMuted"),
        };
        deleteBoxBtn = SmallBtn(VideoAiTexts.DeleteBox.Now, () => { canvas?.DeleteSelected(); UpdateBoxUi(); });
        clearBoxesBtn = SmallBtn(VideoAiTexts.ClearBoxes.Now, () => { canvas?.ClearAll(); UpdateBoxUi(); });

        var leftTopBar = new DockPanel { Margin = new Thickness(12, 8, 8, 4) };
        var boxActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { deleteBoxBtn, clearBoxesBtn } };
        DockPanel.SetDock(boxActions, Dock.Right);
        leftTopBar.Children.Add(boxActions);
        leftTopBar.Children.Add(boxCountText);

        // 1-line step guide bar above the video canvas (outside the video, never covering it)
        stepGuideText = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        stepGuideBar = new Border {
            Margin = new Thickness(12, 0, 8, 6),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = BrushOf("Surface"),
            Child = stepGuideText,
        };

        // Preview before/after comparison bar (replaces stepGuideBar while comparing a single-frame preview)
        cmpSplitBtn = Chip(VideoAiTexts.PreviewModeSplit.Now, () => SetCompareView(VideoCompareView.Split));
        cmpBeforeBtn = Chip(VideoAiTexts.PreviewModeBefore.Now, () => SetCompareView(VideoCompareView.Before));
        cmpAfterBtn = Chip(VideoAiTexts.PreviewModeAfter.Now, () => SetCompareView(VideoCompareView.After));
        cmpBackBtn = SmallBtn(VideoAiTexts.PreviewBackToEdit.Now, ExitPreviewCompare);
        var cmpDock = new DockPanel();
        DockPanel.SetDock(cmpBackBtn, Dock.Right);
        cmpDock.Children.Add(cmpBackBtn);
        cmpDock.Children.Add(new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = { cmpSplitBtn, cmpBeforeBtn, cmpAfterBtn } });
        previewCompareBar = new Border {
            Margin = new Thickness(12, 0, 8, 6),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Accent"),
            Background = BrushOf("Surface"),
            IsVisible = false,
            Child = cmpDock,
        };

        canvas = new VideoBoxCanvas();
        canvas.BoxesChanged += UpdateBoxUi;

        frameStatusText = new TextBlock {
            Text = VideoAiTexts.LoadingFrame.Now,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = BrushOf("TextMuted"),
            IsHitTestVisible = false,
        };

        var canvasHost = new Border {
            Margin = new Thickness(12, 0, 8, 6),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Border"),
            Background = new SolidColorBrush(Color.FromRgb(22, 22, 26)),
            Child = new Avalonia.Controls.Grid { Children = { canvas, frameStatusText } },
        };

        seekSlider = new Slider {
            Minimum = 0,
            Maximum = durationSec,
            Value = currentSec,
            VerticalAlignment = VerticalAlignment.Center,
        };
        seekSlider.PropertyChanged += (_, e) => {
            if (e.Property == Slider.ValueProperty && !syncingControls) {
                currentSec = seekSlider.Value;
                ExitPreviewCompare();
                UpdateSeekTimeText();
                ScheduleFrameLoad();
            }
        };
        seekTimeText = new TextBlock {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = BrushOf("TextMuted"),
            Margin = new Thickness(8, 0, 0, 0),
        };
        var seekRow = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(12, 0, 8, 4),
        };
        var seekLbl = new TextBlock {
            Text = VideoAiTexts.SeekLabel.Now,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = BrushOf("TextMuted"),
            Margin = new Thickness(0, 0, 8, 0),
        };
        Avalonia.Controls.Grid.SetColumn(seekLbl, 0);
        Avalonia.Controls.Grid.SetColumn(seekSlider, 1);
        Avalonia.Controls.Grid.SetColumn(seekTimeText, 2);
        seekRow.Children.Add(seekLbl);
        seekRow.Children.Add(seekSlider);
        seekRow.Children.Add(seekTimeText);

        var hintText = new TextBlock {
            Text = VideoAiTexts.CanvasHint.Now,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = BrushOf("TextMuted"),
            Margin = new Thickness(12, 0, 8, 10),
        };

        var leftCol = new DockPanel();
        DockPanel.SetDock(leftTopBar, Dock.Top);
        DockPanel.SetDock(stepGuideBar, Dock.Top);
        DockPanel.SetDock(previewCompareBar, Dock.Top);
        DockPanel.SetDock(hintText, Dock.Bottom);
        DockPanel.SetDock(seekRow, Dock.Bottom);
        leftCol.Children.Add(leftTopBar);
        leftCol.Children.Add(stepGuideBar);
        leftCol.Children.Add(previewCompareBar);
        leftCol.Children.Add(hintText);
        leftCol.Children.Add(seekRow);
        leftCol.Children.Add(canvasHost);

        // ── Right column: Range + 4 Methods + Inline LaMa DL + API Cost Guard + Enqueue ──
        var rightScrollContent = new StackPanel { Spacing = 10, Margin = new Thickness(8, 8, 12, 10) };

        // 1. Range card
        rangeWholeBtn = Chip(VideoAiTexts.RangeWhole.Now, () => { ExitPreviewCompare(); useRange = false; SyncUi(); });
        rangePartBtn = Chip(VideoAiTexts.RangePart.Now, () => { ExitPreviewCompare(); useRange = true; SyncUi(); });

        double initStart = useRange ? Math.Clamp(initialStartMs!.Value / 1000.0, 0, durationSec) : 0;
        double initEnd = useRange ? Math.Clamp(initialEndMs!.Value / 1000.0, initStart, durationSec) : Math.Min(durationSec, 10.0);

        startSecBox = NumBox(initStart);
        endSecBox = NumBox(initEnd);
        startSecBox.TextChanged += (_, _) => { if (!syncingControls) { ExitPreviewCompare(); UpdateRangeAndApiUi(); } };
        endSecBox.TextChanged += (_, _) => { if (!syncingControls) { ExitPreviewCompare(); UpdateRangeAndApiUi(); } };

        var setStartBtn = SmallBtn(VideoAiTexts.SetStartHere.Now, () => {
            syncingControls = true;
            startSecBox.Text = currentSec.ToString("0.0#####", CultureInfo.InvariantCulture);
            syncingControls = false;
            ExitPreviewCompare();
            UpdateRangeAndApiUi();
        });
        var setEndBtn = SmallBtn(VideoAiTexts.SetEndHere.Now, () => {
            syncingControls = true;
            endSecBox.Text = currentSec.ToString("0.0#####", CultureInfo.InvariantCulture);
            syncingControls = false;
            ExitPreviewCompare();
            UpdateRangeAndApiUi();
        });

        rangeInputsPanel = new StackPanel {
            Spacing = 6,
            Children = {
                new StackPanel {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = {
                        SubLabel(VideoAiTexts.RangeStart.Now), startSecBox,
                        SubLabel(VideoAiTexts.RangeEnd.Now), endSecBox,
                    },
                },
                new WrapPanel {
                    ItemSpacing = 6,
                    LineSpacing = 4,
                    Children = { setStartBtn, setEndBtn },
                },
            },
        };
        rangeSummaryText = new TextBlock { FontSize = 12, Foreground = BrushOf("TextMuted") };

        rightScrollContent.Children.Add(CardSection(VideoAiTexts.RangeLabel.Now,
            new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { rangeWholeBtn, rangePartBtn } },
            rangeInputsPanel,
            rangeSummaryText));

        // 2. Method card
        var methodStack = new StackPanel { Spacing = 5 };
        AddMethodButton(methodStack, VideoEraseMethod.Delogo, VideoAiTexts.MethodDelogo.Now);
        AddMethodButton(methodStack, VideoEraseMethod.TemporalMedian, VideoAiTexts.MethodMedian.Now);
        AddMethodButton(methodStack, VideoEraseMethod.LocalLama, VideoAiTexts.MethodLama.Now);
        AddMethodButton(methodStack, VideoEraseMethod.ExternalApi, VideoAiTexts.MethodApi.Now);

        methodDescText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = BrushOf("TextMuted") };
        gpuAdviceText = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = BrushOf("TextMuted") };

        rightScrollContent.Children.Add(CardSection(VideoAiTexts.MethodLabel.Now, methodStack, methodDescText, gpuAdviceText));

        // 3. Inline LaMa download banner
        lamaBannerMsg = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = PhotoAiTexts.ModelNeedDownloadHere.Now };
        lamaProgress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, IsVisible = false };
        lamaDlBtn = AccentBtn(PhotoAiTexts.DownloadNow.Now, () => _ = DownloadLamaAsync(afterDownload: null));
        lamaCancelBtn = SmallBtn(PhotoAiTexts.ModelCancel.Now, () => dlCts?.Cancel());
        lamaCancelBtn.IsVisible = false;
        lamaBanner = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushOf("Accent"),
            Background = BrushOf("Surface"),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    lamaBannerMsg,
                    lamaProgress,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { lamaDlBtn, lamaCancelBtn } },
                },
            },
        };
        rightScrollContent.Children.Add(lamaBanner);

        // 4. External API cost & >30s safety card
        apiLongWarnBanner = new Border {
            IsVisible = false,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6)),
            Background = new SolidColorBrush(Color.FromArgb(28, 245, 158, 11)),
            Child = new TextBlock {
                Text = VideoAiTexts.ApiLongWarning.Now,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            },
        };
        apiCostText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        apiSetupText = new TextBlock {
            Text = VideoAiTexts.ApiNeedSetup.Now,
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
        rightScrollContent.Children.Add(apiCard);

        errorText = new TextBlock {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(210, 60, 60)),
            IsVisible = false,
        };
        rightScrollContent.Children.Add(errorText);

        var rightScroll = new ScrollViewer { Content = rightScrollContent };

        previewFrameBtn = SmallBtn(VideoAiTexts.PreviewFrameBtn.Now, () => _ = RunSingleFramePreviewAsync());
        previewFrameBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        previewFrameBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        previewFrameBtn.Padding = new Thickness(10, 6);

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
        var rightFooter = new Border {
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = BrushOf("Border"),
            Padding = new Thickness(8, 8, 12, 10),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    previewFrameBtn,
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

        var rightCol = new DockPanel { Width = 340 };
        DockPanel.SetDock(rightFooter, Dock.Bottom);
        rightCol.Children.Add(rightFooter);
        rightCol.Children.Add(rightScroll);

        var mainGrid = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Avalonia.Controls.Grid.SetColumn(leftCol, 0);
        Avalonia.Controls.Grid.SetColumn(rightCol, 1);
        mainGrid.Children.Add(leftCol);
        mainGrid.Children.Add(rightCol);
        Content = mainGrid;

        KeyDown += OnWindowKeyDown;
        Closed += (_, _) => {
            closed = true;
            seekDebounce?.Stop();
            frameCts?.Cancel();
            previewCts?.Cancel();
            dlCts?.Cancel();
            previewBitmap?.Dispose();
            previewErasedBitmap?.Dispose();
        };

        UpdateSeekTimeText();
        UpdateBoxUi();
        SyncUi();
        LoadGpuAdviceAsync();
        LoadFrameAt(currentSec);
    }

    void AddMethodButton(StackPanel parent, VideoEraseMethod method, string label) {
        var btn = new Button {
            Classes = { "plain" },
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 6),
        };
        btn.Click += (_, _) => {
            selectedMethod = method;
            errorText.IsVisible = false;
            ExitPreviewCompare();
            SyncUi();
        };
        methodButtons.Add((method, btn));
        parent.Children.Add(btn);
    }

    void OnWindowKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            Close();
            e.Handled = true;
        } else if (e.Key is Key.Delete or Key.Back && FocusManager?.GetFocusedElement() is not TextBox) {
            canvas.DeleteSelected();
            UpdateBoxUi();
            e.Handled = true;
        }
    }

    void LoadGpuAdviceAsync() {
        _ = Task.Run(LocalAiModels.DetectGpuAdvice).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || !t.IsCompletedSuccessfully) return;
            var info = t.Result;
            gpuAdviceText.Text = info.Tier switch {
                GpuTier.Discrete => VideoAiTexts.GpuLineDiscrete.Format(info.GpuName),
                GpuTier.Integrated => VideoAiTexts.GpuLineIntegrated.Format(info.GpuName),
                _ => "",
            };
            gpuAdviceText.IsVisible = !string.IsNullOrEmpty(gpuAdviceText.Text);
        }), TaskScheduler.Default);
    }

    void ScheduleFrameLoad() {
        seekDebounce ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        seekDebounce.Stop();
        seekDebounce.Tick -= OnSeekDebounceTick;
        seekDebounce.Tick += OnSeekDebounceTick;
        seekDebounce.Start();
    }

    void OnSeekDebounceTick(object? sender, EventArgs e) {
        seekDebounce?.Stop();
        LoadFrameAt(currentSec);
    }

    void LoadFrameAt(double sec) {
        frameCts?.Cancel();
        var cts = new CancellationTokenSource();
        frameCts = cts;
        string? ffmpeg = catalog.FfmpegPath;
        if (ffmpeg == null) {
            frameStatusText.Text = TextRules.KeepWords(L.P(
                "영상 처리 도구를 찾지 못했어요. 앱을 압축에서 완전히 풀어 실행했는지 확인하거나 다시 설치해 주세요.",
                "Could not find the video processing tool. Make sure you extracted the app completely or reinstall it."));
            frameStatusText.IsVisible = true;
            return;
        }

        _ = Task.Run(() => {
            using var sk = VideoEraser.ExtractFrameBitmap(ffmpeg, sourcePath, sec, cts.Token);
            if (sk == null || cts.IsCancellationRequested) return (byte[]?)null;
            using var img = SKImage.FromBitmap(sk);
            using var data = img.Encode(SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }, cts.Token).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || cts.IsCancellationRequested || !t.IsCompletedSuccessfully || t.Result == null) return;
            try {
                using var ms = new MemoryStream(t.Result);
                var bmp = new Bitmap(ms);
                previewBitmap?.Dispose();
                previewBitmap = bmp;
                canvas.SetFrame(bmp);
                frameStatusText.IsVisible = false;
            } catch (Exception ex) {
                ErrorLog.Quiet(ex);
            }
        }), TaskScheduler.Default);
    }

    void UpdateSeekTimeText() {
        seekTimeText.Text = $"{TimeText.Length(currentSec * 1000)} / {TimeText.Length(durationSec * 1000)}";
    }

    void UpdateBoxUi() {
        int count = canvas.Boxes.Count;
        boxCountText.Text = count > 0 ? VideoAiTexts.BoxCount.Format(count) : VideoAiTexts.BoxNone.Now;
        deleteBoxBtn.IsEnabled = canvas.SelectedIndex >= 0 && !canvas.InCompareMode;
        clearBoxesBtn.IsEnabled = count > 0 && !canvas.InCompareMode;
        if (count > 0) errorText.IsVisible = false;
        UpdateStepGuideBar();
    }

    void UpdateStepGuideBar() {
        bool inCmp = canvas.InCompareMode;
        stepGuideBar.IsVisible = !inCmp;
        previewCompareBar.IsVisible = inCmp;
        if (!inCmp) {
            bool hasBoxes = canvas.Boxes.Count > 0;
            stepGuideText.Text = hasBoxes ? PhotoAiTexts.Step2VideoRun.Now : PhotoAiTexts.Step1DragErase.Now;
            stepGuideText.Classes.Set("accent", hasBoxes);
        } else {
            cmpSplitBtn.Classes.Set("chosen", canvas.CompareView == VideoCompareView.Split);
            cmpBeforeBtn.Classes.Set("chosen", canvas.CompareView == VideoCompareView.Before);
            cmpAfterBtn.Classes.Set("chosen", canvas.CompareView == VideoCompareView.After);
        }
    }

    void SetCompareView(VideoCompareView view) {
        canvas.SetCompareView(view);
        UpdateStepGuideBar();
    }

    void ExitPreviewCompare() {
        previewCts?.Cancel();
        if (!canvas.InCompareMode && previewErasedBitmap == null) return;
        canvas.ClearPreviewResult();
        previewErasedBitmap?.Dispose();
        previewErasedBitmap = null;
        UpdateBoxUi();
    }

    async Task RunSingleFramePreviewAsync() {
        if (isPreviewing || dlCts != null) return;
        var boxes = canvas.Boxes;
        if (boxes.Count == 0) {
            ShowError(VideoAiTexts.NeedBox.Now);
            return;
        }
        if (selectedMethod == VideoEraseMethod.ExternalApi) {
            ShowError(VideoAiTexts.PreviewFrameApiNote.Now);
            return;
        }
        if (selectedMethod == VideoEraseMethod.LocalLama && !LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.LaMa).Installed) {
            errorText.IsVisible = false;
            await DownloadLamaAsync(afterDownload: () => _ = RunSingleFramePreviewAsync());
            return;
        }
        string? ffmpeg = catalog.FfmpegPath;
        if (ffmpeg == null) {
            ShowError(L.P(
                "영상 처리 도구를 찾지 못했어요. 앱을 압축에서 완전히 풀어 실행했는지 확인하거나 다시 설치해 주세요.",
                "Could not find the video processing tool. Make sure you extracted the app completely or reinstall it."));
            return;
        }

        var (from, until, valid) = ReadEffectiveRange();
        if (!valid) { ShowError(VideoAiTexts.InvalidRange.Now); return; }
        if (currentSec < from || currentSec >= until) {
            ShowError(L.P("선택한 구간 안으로 재생 막대를 옮겨 주세요.", "Move the playhead inside the selected range."));
            return;
        }
        errorText.IsVisible = false;
        isPreviewing = true;
        previewFrameBtn.IsEnabled = false;
        previewFrameBtn.Content = VideoAiTexts.PreviewFrameRunning.Now;

        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = new CancellationTokenSource();
        var ct = previewCts.Token;

        var boxList = boxes.ToList();
        var method = selectedMethod;
        double tSec = currentSec;
        string? ffprobe = catalog.FfprobePath;
        int winRadius = MathParams.Current.VideoEraseWindow;
        int featherPx = MathParams.Current.VideoEraseFeather;
        var paths = AppState.Paths;

        try {
            byte[]? pngBytes = await Task.Run(() => {
                using var sk = VideoEraser.PreviewSingleFrame(ffmpeg, ffprobe, sourcePath, tSec, boxList, method, winRadius, featherPx, paths, ct, from, until);
                if (sk == null || ct.IsCancellationRequested) return null;
                using var img = SKImage.FromBitmap(sk);
                using var data = img.Encode(SKEncodedImageFormat.Png, 92);
                return data.ToArray();
            }, ct);

            if (closed || ct.IsCancellationRequested) return;
            if (pngBytes == null) {
                ShowError(VideoAiTexts.PreviewFrameFailed.Format(""));
                return;
            }
            using var ms = new MemoryStream(pngBytes);
            var erasedBmp = new Bitmap(ms);
            previewErasedBitmap?.Dispose();
            previewErasedBitmap = erasedBmp;
            canvas.SetPreviewResult(erasedBmp);
            UpdateBoxUi();
        } catch (OperationCanceledException) {
            // Cancelled by user or seek
        } catch (Exception ex) {
            if (!closed) ShowError(VideoAiTexts.PreviewFrameFailed.Format(ex.Message));
        } finally {
            isPreviewing = false;
            if (!closed) {
                previewFrameBtn.IsEnabled = dlCts == null;
                previewFrameBtn.Content = VideoAiTexts.PreviewFrameBtn.Now;
            }
        }
    }

    internal void Resume(VideoPlan plan) {
        selectedMethod = plan.EraseMethod!.Value;
        useRange = plan.StartSec != null || plan.EndSec != null;
        canvas.Restore(plan.Boxes ?? []);
        SyncUi();
    }
    void SyncUi() {
        rangeWholeBtn.Classes.Set("chosen", !useRange);
        rangePartBtn.Classes.Set("chosen", useRange);
        rangeInputsPanel.IsVisible = useRange;

        var apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        foreach (var (m, btn) in methodButtons) {
            btn.Classes.Set("chosen", m == selectedMethod);
            if (m == VideoEraseMethod.ExternalApi && btn.Content is TextBlock tb) {
                tb.Text = apiCfg.CanVideoErase
                    ? VideoAiTexts.MethodApiNamed.Format(apiCfg.ProviderDisplayName)
                    : VideoAiTexts.MethodApi.Now;
            }
        }

        methodDescText.Text = selectedMethod switch {
            VideoEraseMethod.Delogo => VideoAiTexts.MethodDelogoDesc.Now,
            VideoEraseMethod.TemporalMedian => VideoAiTexts.MethodMedianDesc.Now,
            VideoEraseMethod.LocalLama => VideoAiTexts.MethodLamaDesc.Now,
            VideoEraseMethod.ExternalApi => VideoAiTexts.MethodApiDesc.Now,
            _ => "",
        };

        bool lamaInstalled = LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.LaMa).Installed;
        bool needLamaDl = selectedMethod == VideoEraseMethod.LocalLama && !lamaInstalled;
        lamaBanner.IsVisible = needLamaDl;
        enqueueBtn.Content = needLamaDl ? PhotoAiTexts.DownloadAndStart.Now : VideoAiTexts.EnqueueBtn.Now;
        enqueueBtn.IsEnabled = dlCts == null;
        previewFrameBtn.IsVisible = selectedMethod != VideoEraseMethod.ExternalApi;
        previewFrameBtn.IsEnabled = !isPreviewing && dlCts == null;

        apiCard.IsVisible = selectedMethod == VideoEraseMethod.ExternalApi;
        UpdateRangeAndApiUi();
    }

    (double Start, double End, bool Valid) ReadEffectiveRange() {
        if (!useRange) return (0, durationSec, true);
        return CutRules.VideoRangeSeconds(durationSec, ParseDouble(startSecBox.Text, double.NaN), ParseDouble(endSecBox.Text, double.NaN));
    }

    void UpdateRangeAndApiUi() {
        if (apiConfirmCard != null) apiConfirmCard.IsVisible = false;
        var (s, e, valid) = ReadEffectiveRange();
        double clipSec = valid ? e - s : 0;
        rangeSummaryText.Text = valid
            ? VideoAiTexts.RangeSummary.Format(TimeText.Length(clipSec * 1000))
            : VideoAiTexts.InvalidRange.Now;

        if (selectedMethod != VideoEraseMethod.ExternalApi) return;

        var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
        bool ready = cfg.CanVideoErase;
        apiSetupText.IsVisible = !ready;
        apiOpenSettingsBtn.IsVisible = !ready;

        // >30 seconds cost-bomb safety banner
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
            ImageEditApiClient.EstimateVideoCost(cfg, clipSec),
            ready ? cfg.ProviderDisplayName : "fal.ai / Replicate");
    }

    async Task DownloadLamaAsync(Action? afterDownload = null) {
        if (AppState.Paths == null || dlCts != null) return;
        dlCts = new CancellationTokenSource();
        lamaDlBtn.IsEnabled = false;
        enqueueBtn.IsEnabled = false;
        previewFrameBtn.IsEnabled = false;
        lamaCancelBtn.IsVisible = true;
        lamaProgress.IsVisible = true;
        lamaProgress.Value = 0;

        var progress = new Progress<ModelDownloadProgress>(p => Dispatcher.UIThread.Post(() => {
            if (closed) return;
            lamaProgress.Value = p.Percent;
            lamaBannerMsg.Text = p.StageText;
        }));

        bool succeeded = false;
        try {
            await LocalAiModels.DownloadModelAsync(AppState.Paths, LocalModelKind.LaMa, progress, dlCts.Token);
            if (closed) return;
            succeeded = true;
            lamaBannerMsg.Text = PhotoAiTexts.ModelDownloadDone.Now;
        } catch (OperationCanceledException) {
            if (!closed) lamaBannerMsg.Text = PhotoAiTexts.ModelDownloadCancelled.Now;
        } catch (Exception ex) {
            if (!closed) lamaBannerMsg.Text = PhotoAiTexts.ModelDownloadFailed.Format(ex.Message);
        } finally {
            dlCts?.Dispose();
            dlCts = null;
            if (!closed) {
                lamaDlBtn.IsEnabled = true;
                enqueueBtn.IsEnabled = true;
                previewFrameBtn.IsEnabled = !isPreviewing;
                lamaCancelBtn.IsVisible = false;
                lamaProgress.IsVisible = false;
                SyncUi();
            }
        }
        if (succeeded && afterDownload != null && !closed) {
            afterDownload();
        }
    }

    void EnqueueAndClose() {
        var boxes = canvas.Boxes;
        if (boxes.Count == 0) {
            ShowError(VideoAiTexts.NeedBox.Now);
            return;
        }
        var (s, e, valid) = ReadEffectiveRange();
        if (!valid) {
            ShowError(VideoAiTexts.InvalidRange.Now);
            return;
        }
        if (selectedMethod == VideoEraseMethod.LocalLama && !LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.LaMa).Installed) {
            errorText.IsVisible = false;
            _ = DownloadLamaAsync(afterDownload: EnqueueAndClose);
            return;
        }
        ImageEditApiConfig? apiCfg = null;
        if (selectedMethod == VideoEraseMethod.ExternalApi) {
            apiCfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            if (!apiCfg.CanVideoErase) {
                ShowError(VideoAiTexts.ApiNeedSetup.Now);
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

        var req = new VideoEraseJobRequest {
            SourcePath = sourcePath,
            Boxes = boxes.ToList(),
            Method = selectedMethod,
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

enum VideoCompareView { Split, Before, After }

/// <summary>
/// Interactive preview canvas that renders a video frame and lets the user draw, select, move,
/// resize (via 8 handles), and delete one or more normalized erase rectangles, as well as
/// compare single-frame before/after previews via split slider or toggle.
/// </summary>
sealed class VideoBoxCanvas : Control {
    enum DragMode { None, DrawNew, Move, ResizeNW, ResizeN, ResizeNE, ResizeE, ResizeSE, ResizeS, ResizeSW, ResizeW, SplitDivider }

    readonly List<VideoEraseBox> boxes = [];
    Bitmap? frame;
    Bitmap? previewErased;
    VideoCompareView compareView = VideoCompareView.Split;
    double splitRatio = 0.5;
    int selectedIndex = -1;
    DragMode dragMode = DragMode.None;
    Point dragStartNorm;
    VideoEraseBox dragOrigBox;

    static readonly IBrush BoxFill = new SolidColorBrush(Color.FromArgb(64, 239, 68, 68));
    static readonly IBrush BoxFillSelected = new SolidColorBrush(Color.FromArgb(90, 239, 68, 68));
    static readonly IPen BoxStroke = new Pen(new SolidColorBrush(Color.FromRgb(239, 68, 68)), 1.5);
    static readonly IPen BoxStrokeSelected = new Pen(new SolidColorBrush(Color.FromRgb(255, 255, 255)), 2.0);
    static readonly IBrush HandleFill = Brushes.White;
    static readonly IPen HandleStroke = new Pen(new SolidColorBrush(Color.FromRgb(239, 68, 68)), 1.2);
    static readonly IPen DividerPen = new Pen(Brushes.White, 2.0);
    static readonly IPen DividerShadowPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 4.0);

    internal void Restore(VideoEraseBox[] saved) {
        boxes.Clear();
        boxes.AddRange(saved);
        BoxesChanged?.Invoke();
        InvalidateVisual();
    }
    public IReadOnlyList<VideoEraseBox> Boxes => boxes;
    public int SelectedIndex => selectedIndex;
    public bool InCompareMode => previewErased != null;
    public VideoCompareView CompareView => compareView;
    public event Action? BoxesChanged;

    public VideoBoxCanvas() {
        ClipToBounds = true;
    }

    public void SetFrame(Bitmap bmp) {
        frame = bmp;
        InvalidateVisual();
    }

    public void SetPreviewResult(Bitmap erased) {
        previewErased = erased;
        compareView = VideoCompareView.Split;
        splitRatio = 0.5;
        InvalidateVisual();
    }

    public void SetCompareView(VideoCompareView view) {
        compareView = view;
        InvalidateVisual();
    }

    public void ClearPreviewResult() {
        previewErased = null;
        if (dragMode == DragMode.SplitDivider) dragMode = DragMode.None;
        InvalidateVisual();
    }

    public void DeleteSelected() {
        if (selectedIndex < 0 || selectedIndex >= boxes.Count) return;
        boxes.RemoveAt(selectedIndex);
        selectedIndex = boxes.Count > 0 ? Math.Min(selectedIndex, boxes.Count - 1) : -1;
        InvalidateVisual();
        BoxesChanged?.Invoke();
    }

    public void ClearAll() {
        boxes.Clear();
        selectedIndex = -1;
        InvalidateVisual();
        BoxesChanged?.Invoke();
    }

    Rect GetFrameRect() {
        if (frame == null || Bounds.Width <= 1 || Bounds.Height <= 1) return default;
        double fw = frame.PixelSize.Width;
        double fh = frame.PixelSize.Height;
        if (fw <= 0 || fh <= 0) return default;
        double scale = Math.Min(Bounds.Width / fw, Bounds.Height / fh);
        double w = fw * scale, h = fh * scale;
        return new Rect((Bounds.Width - w) * 0.5, (Bounds.Height - h) * 0.5, w, h);
    }

    Rect BoxToScreen(VideoEraseBox b, Rect imgRect) => new(
        imgRect.X + b.X * imgRect.Width,
        imgRect.Y + b.Y * imgRect.Height,
        b.W * imgRect.Width,
        b.H * imgRect.Height);

    Point ScreenToNorm(Point pt, Rect imgRect) => new(
        Math.Clamp((pt.X - imgRect.X) / Math.Max(1, imgRect.Width), 0, 1),
        Math.Clamp((pt.Y - imgRect.Y) / Math.Max(1, imgRect.Height), 0, 1));

    DragMode HitTestHandle(Point pt, Rect r) {
        const double h = 8;
        bool left = Math.Abs(pt.X - r.Left) <= h;
        bool right = Math.Abs(pt.X - r.Right) <= h;
        bool top = Math.Abs(pt.Y - r.Top) <= h;
        bool bottom = Math.Abs(pt.Y - r.Bottom) <= h;
        bool midX = Math.Abs(pt.X - r.Center.X) <= h;
        bool midY = Math.Abs(pt.Y - r.Center.Y) <= h;

        if (left && top) return DragMode.ResizeNW;
        if (right && top) return DragMode.ResizeNE;
        if (right && bottom) return DragMode.ResizeSE;
        if (left && bottom) return DragMode.ResizeSW;
        if (midX && top) return DragMode.ResizeN;
        if (midX && bottom) return DragMode.ResizeS;
        if (left && midY) return DragMode.ResizeW;
        if (right && midY) return DragMode.ResizeE;
        return DragMode.None;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var imgRect = GetFrameRect();
        if (imgRect.Width <= 1) return;

        Point pt = e.GetPosition(this);
        Point norm = ScreenToNorm(pt, imgRect);

        // In single-frame compare mode, dragging adjusts the split divider (no box editing).
        if (previewErased != null) {
            if (compareView == VideoCompareView.Split && imgRect.Width > 1) {
                dragMode = DragMode.SplitDivider;
                splitRatio = Math.Clamp((pt.X - imgRect.X) / imgRect.Width, 0.02, 0.98);
                e.Pointer.Capture(this);
                InvalidateVisual();
                e.Handled = true;
            }
            return;
        }

        // 1. Check resize handles on selected box first
        if (selectedIndex >= 0 && selectedIndex < boxes.Count) {
            var sr = BoxToScreen(boxes[selectedIndex], imgRect);
            var handle = HitTestHandle(pt, sr);
            if (handle != DragMode.None) {
                dragMode = handle;
                dragStartNorm = norm;
                dragOrigBox = boxes[selectedIndex];
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        // 2. Check clicking inside any existing box (topmost first)
        for (int i = boxes.Count - 1; i >= 0; i--) {
            var sr = BoxToScreen(boxes[i], imgRect);
            if (sr.Contains(pt)) {
                selectedIndex = i;
                dragMode = DragMode.Move;
                dragStartNorm = norm;
                dragOrigBox = boxes[i];
                e.Pointer.Capture(this);
                InvalidateVisual();
                BoxesChanged?.Invoke();
                e.Handled = true;
                return;
            }
        }

        // 3. Start drawing a new box
        if (!imgRect.Contains(pt)) return;
        dragMode = DragMode.DrawNew;
        dragStartNorm = norm;
        var created = new VideoEraseBox(norm.X, norm.Y, 0.001, 0.001);
        boxes.Add(created);
        selectedIndex = boxes.Count - 1;
        dragOrigBox = created;
        e.Pointer.Capture(this);
        InvalidateVisual();
        BoxesChanged?.Invoke();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        if (dragMode == DragMode.SplitDivider) {
            var r = GetFrameRect();
            if (r.Width > 1) {
                splitRatio = Math.Clamp((e.GetPosition(this).X - r.X) / r.Width, 0.02, 0.98);
                InvalidateVisual();
            }
            return;
        }
        if (dragMode == DragMode.None || selectedIndex < 0 || selectedIndex >= boxes.Count) return;
        var imgRect = GetFrameRect();
        if (imgRect.Width <= 1) return;

        Point cur = ScreenToNorm(e.GetPosition(this), imgRect);
        double dx = cur.X - dragStartNorm.X;
        double dy = cur.Y - dragStartNorm.Y;

        if (dragMode == DragMode.DrawNew) {
            double x0 = Math.Min(dragStartNorm.X, cur.X);
            double y0 = Math.Min(dragStartNorm.Y, cur.Y);
            double w = Math.Abs(cur.X - dragStartNorm.X);
            double h = Math.Abs(cur.Y - dragStartNorm.Y);
            boxes[selectedIndex] = new VideoEraseBox(x0, y0, w, h);
        } else if (dragMode == DragMode.Move) {
            double nx = Math.Clamp(dragOrigBox.X + dx, 0, Math.Max(0, 1 - dragOrigBox.W));
            double ny = Math.Clamp(dragOrigBox.Y + dy, 0, Math.Max(0, 1 - dragOrigBox.H));
            boxes[selectedIndex] = dragOrigBox with { X = nx, Y = ny };
        } else {
            double l = dragOrigBox.X, t = dragOrigBox.Y;
            double r = dragOrigBox.X + dragOrigBox.W, b = dragOrigBox.Y + dragOrigBox.H;
            const double minSize = 0.01;
            if (dragMode is DragMode.ResizeNW or DragMode.ResizeW or DragMode.ResizeSW) l = Math.Clamp(l + dx, 0, r - minSize);
            if (dragMode is DragMode.ResizeNE or DragMode.ResizeE or DragMode.ResizeSE) r = Math.Clamp(r + dx, l + minSize, 1);
            if (dragMode is DragMode.ResizeNW or DragMode.ResizeN or DragMode.ResizeNE) t = Math.Clamp(t + dy, 0, b - minSize);
            if (dragMode is DragMode.ResizeSW or DragMode.ResizeS or DragMode.ResizeSE) b = Math.Clamp(b + dy, t + minSize, 1);
            boxes[selectedIndex] = new VideoEraseBox(l, t, r - l, b - t);
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        if (dragMode == DragMode.None) return;
        e.Pointer.Capture(null);

        // Discard tiny accidental clicks when drawing a new box
        if (dragMode == DragMode.DrawNew && selectedIndex >= 0 && selectedIndex < boxes.Count) {
            var b = boxes[selectedIndex];
            if (b.W < 0.008 || b.H < 0.008) {
                boxes.RemoveAt(selectedIndex);
                selectedIndex = boxes.Count - 1;
            }
        }
        dragMode = DragMode.None;
        InvalidateVisual();
        BoxesChanged?.Invoke();
    }

    public override void Render(DrawingContext ctx) {
        base.Render(ctx);
        var imgRect = GetFrameRect();
        if (frame == null || imgRect.Width <= 1) return;

        if (previewErased != null) {
            if (compareView == VideoCompareView.Before) {
                ctx.DrawImage(frame, imgRect);
            } else if (compareView == VideoCompareView.After) {
                ctx.DrawImage(previewErased, imgRect);
            } else {
                double splitX = imgRect.X + imgRect.Width * splitRatio;
                using (ctx.PushClip(new Rect(imgRect.X, imgRect.Y, Math.Max(0, splitX - imgRect.X), imgRect.Height))) {
                    ctx.DrawImage(frame, imgRect);
                }
                using (ctx.PushClip(new Rect(splitX, imgRect.Y, Math.Max(0, imgRect.Right - splitX), imgRect.Height))) {
                    ctx.DrawImage(previewErased, imgRect);
                }
                var top = new Point(splitX, imgRect.Top);
                var bot = new Point(splitX, imgRect.Bottom);
                ctx.DrawLine(DividerShadowPen, top, bot);
                ctx.DrawLine(DividerPen, top, bot);
                var center = new Point(splitX, imgRect.Center.Y);
                ctx.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(40, 40, 44)), 1.5), center, 10, 10);
            }
            return;
        }

        ctx.DrawImage(frame, imgRect);

        for (int i = 0; i < boxes.Count; i++) {
            var sr = BoxToScreen(boxes[i], imgRect);
            bool sel = i == selectedIndex;
            ctx.DrawRectangle(sel ? BoxFillSelected : BoxFill, sel ? BoxStrokeSelected : BoxStroke, sr);

            if (sel) {
                DrawHandle(ctx, sr.TopLeft);
                DrawHandle(ctx, new Point(sr.Center.X, sr.Top));
                DrawHandle(ctx, sr.TopRight);
                DrawHandle(ctx, new Point(sr.Right, sr.Center.Y));
                DrawHandle(ctx, sr.BottomRight);
                DrawHandle(ctx, new Point(sr.Center.X, sr.Bottom));
                DrawHandle(ctx, sr.BottomLeft);
                DrawHandle(ctx, new Point(sr.Left, sr.Center.Y));
            }
        }
    }

    static void DrawHandle(DrawingContext ctx, Point center) {
        ctx.DrawRectangle(HandleFill, HandleStroke, new Rect(center.X - 4, center.Y - 4, 8, 8));
    }
}
