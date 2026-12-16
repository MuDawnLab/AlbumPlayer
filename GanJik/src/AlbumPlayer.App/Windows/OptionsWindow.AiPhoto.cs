using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

public sealed partial class OptionsWindow {
    static readonly (string Id, LocalText Label)[] ImgEditModeChips = [
        (AppSettings.ImgEditOff, PhotoAiTexts.ApiModeOff),
        (AppSettings.ImgEditReuse, PhotoAiTexts.ApiModeReuse),
        (AppSettings.ImgEditFal, PhotoAiTexts.ApiModeFal),
        (AppSettings.ImgEditReplicate, PhotoAiTexts.ApiModeReplicate),
    ];

    static (string Id, bool Recommended)[] UpscalePresetsFor(string provider) => provider switch {
        AppSettings.ImgEditFal => [("fal-ai/esrgan", true), ("fal-ai/clarity-upscaler", false)],
        AppSettings.ImgEditReplicate => [("nightmareai/real-esrgan", true), ("philz1337x/clarity-upscaler", false)],
        _ => [],
    };

    static (string Id, bool Recommended)[] ErasePresetsFor(string provider) => provider switch {
        AppSettings.ImgEditFal => [("fal-ai/bria/eraser", true), ("fal-ai/object-removal", false)],
        AppSettings.ImgEditReplicate => [("bria/eraser", true), ("allenhooo/lama", false)],
        AppSettings.AiOpenAi => [("gpt-image-1", true)],
        AppSettings.AiGemini => [("gemini-2.5-flash-image", true)],
        _ => [],
    };

    Control PhotoAiEditSectionCard(Page on) {
        var root = new StackPanel { Spacing = 10, Tag = AppSettings.ImgEditProvider.Key };
        root.Children.Add(AiHelp.Guide(() => AiHelp.Topic.Edit));
        GpuAdviceInfo gpuInfo = new(GpuTier.Unknown, "");

        // ── 1. Readiness Summary Card (1-line status bar at the very top) ──
        var readyBox = Box(true);
        var readyStack = new StackPanel { Spacing = 6 };
        readyBox.Child = readyStack;
        readyStack.Children.Add(Words(PhotoAiTexts.ReadySummaryTitle.Now, 13.5, bold: true));
        var readyLine = Words("", 12.5, subtle: false);
        readyStack.Children.Add(readyLine);
        root.Children.Add(readyBox);

        // ── 2. How to use (3 steps) + Free vs Paid 3-row comparison table ──
        var guideBox = Box(false);
        var guideStack = new StackPanel { Spacing = 8 };
        guideBox.Child = guideStack;
        guideStack.Children.Add(Heading(PhotoAiTexts.HowToTitle.Now));
        guideStack.Children.Add(Rich(PhotoAiTexts.HowToStep1.Now, 13, subtle: false));
        guideStack.Children.Add(Rich(PhotoAiTexts.HowToStep2.Now, 13, subtle: false));
        guideStack.Children.Add(Rich(PhotoAiTexts.HowToStep3.Now, 13, subtle: false));

        var compareTitle = Words(PhotoAiTexts.CompareTitle.Now, 13.5, bold: true);
        compareTitle.Margin = new Thickness(0, 6, 0, 0);
        guideStack.Children.Add(compareTitle);
        guideStack.Children.Add(BuildFreeVsPaidTable());
        root.Children.Add(guideBox);

        // ── 3. Free Local AI Models + GPU Advice ──
        var localBox = Box(false);
        var localStack = new StackPanel { Spacing = 10 };
        localBox.Child = localStack;
        localStack.Children.Add(Heading(PhotoAiTexts.LocalModelsTitle.Now));
        localStack.Children.Add(Words(PhotoAiTexts.LocalModelsZeroBase.Now, 12.5, subtle: true));

        var gpuCallout = Box(true);
        var gpuStack = new StackPanel { Spacing = 4 };
        gpuCallout.Child = gpuStack;
        gpuStack.Children.Add(Words(PhotoAiTexts.GpuAdviceTitle.Now, 13, bold: true));
        var gpuBody = Words(PhotoAiTexts.GpuUnknown.Now, 12.5, subtle: true);
        gpuStack.Children.Add(gpuBody);
        localStack.Children.Add(gpuCallout);

        Action refreshReady = () => {
            string gpuPart = gpuInfo.Tier switch {
                GpuTier.Discrete => PhotoAiTexts.ReadyGpuDiscrete.Format(gpuInfo.GpuName),
                GpuTier.Integrated => PhotoAiTexts.ReadyGpuIntegrated.Format(gpuInfo.GpuName),
                _ => PhotoAiTexts.ReadyGpuUnknown.Now,
            };
            int installedCount = (LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.RealEsrgan).Installed ? 1 : 0)
                + (LocalAiModels.GetStatus(AppState.Paths, LocalModelKind.LaMa).Installed ? 1 : 0);
            string localPart = PhotoAiTexts.ReadyLocalModels.Format(installedCount);
            var cfgNow = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            string apiPart;
            if (cfgNow.SelectedMode == AppSettings.ImgEditOff) {
                apiPart = PhotoAiTexts.ReadyApiOff.Now;
            } else if (cfgNow.CanErase || cfgNow.CanUpscale) {
                apiPart = PhotoAiTexts.ReadyApiConnected.Format(cfgNow.ProviderDisplayName);
            } else {
                apiPart = PhotoAiTexts.ReadyApiNeedsKey.Now;
            }
            readyLine.Text = TextRules.KeepWords(
                $"{gpuPart}  ·  {PhotoAiTexts.ReadyOfflineOk.Now}  ·  {localPart}  ·  {apiPart}");
        };

        localStack.Children.Add(BuildLocalModelRow(LocalModelKind.RealEsrgan, PhotoAiTexts.RealEsrganName, PhotoAiTexts.RealEsrganDesc, refreshReady));
        localStack.Children.Add(BuildLocalModelRow(LocalModelKind.LaMa, PhotoAiTexts.LamaName, PhotoAiTexts.LamaDesc, refreshReady));
        root.Children.Add(localBox);

        _ = Task.Run(LocalAiModels.DetectGpuAdvice).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (closed || !t.IsCompletedSuccessfully) return;
            gpuInfo = t.Result;
            gpuBody.Text = TextRules.KeepWords(gpuInfo.Tier switch {
                GpuTier.Discrete => PhotoAiTexts.GpuDiscrete.Format(gpuInfo.GpuName),
                GpuTier.Integrated => PhotoAiTexts.GpuIntegrated.Format(gpuInfo.GpuName),
                _ => PhotoAiTexts.GpuUnknown.Now,
            });
            refreshReady();
        }), TaskScheduler.Default);

        // ── 4. External Photo/Video AI Editing API (Step 1 -> Step 2) ──
        var apiStep1Box = Box(false);
        var apiStep1Stack = new StackPanel { Spacing = 8 };
        apiStep1Box.Child = apiStep1Stack;
        apiStep1Stack.Children.Add(Heading(PhotoAiTexts.ApiStep1Title.Now));
        apiStep1Stack.Children.Add(Words(PhotoAiTexts.SectionIntro.Now, 12.5, subtle: true));

        var modeRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var modeBtns = new List<(string Id, Button Btn)>();
        foreach (var (id, label) in ImgEditModeChips) {
            string chosen = id;
            var chip = MakeChipButton(label.Now, () => {
                if (AppState.Settings.Get(AppSettings.ImgEditProvider) != chosen) {
                    AppState.Change(AppSettings.ImgEditProvider, chosen);
                    AiConnectionNotice.Raise();
                }
            }, prominent: id == AppSettings.ImgEditOff);
            modeBtns.Add((id, chip));
            modeRow.Children.Add(chip);
        }
        apiStep1Stack.Children.Add(modeRow);
        root.Children.Add(apiStep1Box);

        // Step 2 card (hidden when Off)
        var apiStep2Box = Box(true);
        var apiStep2Stack = new StackPanel { Spacing = 10 };
        apiStep2Box.Child = apiStep2Stack;
        apiStep2Stack.Children.Add(Heading(PhotoAiTexts.ApiStep2Title.Now));

        // Reuse OpenAI/Gemini block
        var reusePanel = new StackPanel { Spacing = 6 };
        var reuseStatus = Words("", 13, bold: true);
        var reuseChatGptNote = Words(PhotoAiTexts.ChatGptSubNotice.Now, 12.5, subtle: false);
        reuseChatGptNote.Classes.Add("accent");
        reuseChatGptNote.IsVisible = false;
        var goChatAiBtn = Press(PhotoAiTexts.GoChatAiForKey.Now, () => Go("ai.chat", AppSettings.AiProvider.Key));
        goChatAiBtn.HorizontalAlignment = HorizontalAlignment.Left;
        var reuseNote = Words(PhotoAiTexts.ApiReuseNote.Now, 12.5, subtle: true);
        reusePanel.Children.Add(reuseStatus);
        reusePanel.Children.Add(reuseChatGptNote);
        reusePanel.Children.Add(goChatAiBtn);
        reusePanel.Children.Add(reuseNote);
        apiStep2Stack.Children.Add(reusePanel);

        // Dedicated 3-step key guide + key entry block for fal.ai / Replicate
        var keyPanel = new StackPanel { Spacing = 8 };
        var providerGuideBox = Box(false);
        providerGuideBox.Margin = new Thickness(0, 0, 0, 2);
        var providerGuideStack = new StackPanel { Spacing = 4 };
        providerGuideBox.Child = providerGuideStack;
        var providerIntroText = Words("", 12.5, bold: true);
        var providerStep1 = Words("", 12, subtle: true);
        var providerStep2 = Words("", 12, subtle: true);
        var providerStep3 = Words("", 12, subtle: true);
        var openKeyPageBtn = Press(PhotoAiTexts.OpenKeyPage.Now, () => {
            string prov = AppState.Settings.Get(AppSettings.ImgEditProvider);
            string url = prov == AppSettings.ImgEditReplicate
                ? "https://replicate.com/account/api-tokens"
                : "https://fal.ai/dashboard/keys";
            _ = Feedback.Open(url);
        });
        openKeyPageBtn.HorizontalAlignment = HorizontalAlignment.Left;
        openKeyPageBtn.Margin = new Thickness(0, 4, 0, 0);
        providerGuideStack.Children.Add(providerIntroText);
        providerGuideStack.Children.Add(providerStep1);
        providerGuideStack.Children.Add(providerStep2);
        providerGuideStack.Children.Add(providerStep3);
        providerGuideStack.Children.Add(openKeyPageBtn);
        keyPanel.Children.Add(providerGuideBox);

        keyPanel.Children.Add(Words(AiConnectTexts.ApiKeyLabel.Now, 13, bold: true));
        var keyBox = new TextBox {
            PasswordChar = '•',
            MinWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var keyStatus = Words("", 12.5, subtle: true);
        var testStatusText = Words("", 12.5, subtle: true);
        testStatusText.IsVisible = false;
        CancellationTokenSource? testCts = null;
        Button? testConnBtn = null;

        void RunConnectionTest() {
            testCts?.Cancel();
            testCts?.Dispose();
            testCts = new CancellationTokenSource();
            var ct = testCts.Token;
            var cfgNow = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            testConnBtn!.IsEnabled = false;
            testStatusText.IsVisible = true;
            testStatusText.Text = TextRules.KeepWords(PhotoAiTexts.TestConnTesting.Now);
            testStatusText.Classes.Set("accent", false);
            testStatusText.Classes.Set("subtle", true);

            _ = Task.Run(() => ImageEditApiClient.TestConnectionAsync(cfgNow, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed) return;
                testConnBtn.IsEnabled = true;
                if (t.IsCompletedSuccessfully) {
                    var (ok, msg) = t.Result;
                    testStatusText.Text = TextRules.KeepWords(msg);
                    testStatusText.Classes.Set("accent", ok);
                    testStatusText.Classes.Set("subtle", !ok);
                } else {
                    testStatusText.Text = TextRules.KeepWords(PhotoAiTexts.TestConnFail.Format(t.Exception?.GetBaseException().Message ?? ""));
                    testStatusText.Classes.Set("accent", false);
                    testStatusText.Classes.Set("subtle", true);
                }
            }), TaskScheduler.Default);
        }

        var saveKeyBtn = Press(AiConnectTexts.SaveKey.Now, () => {
            string prov = AppState.Settings.Get(AppSettings.ImgEditProvider);
            if (prov is not (AppSettings.ImgEditFal or AppSettings.ImgEditReplicate)) return;
            string raw = (keyBox.Text ?? "").Trim();
            if (raw.Length == 0) return;
            bool ok = ImageEditApiClient.SaveKey(AppState.Paths, prov, raw);
            keyBox.Text = "";
            keyStatus.Text = TextRules.KeepWords(ok ? AiConnectTexts.KeySaved.Now : AiConnectTexts.KeySaveFailed.Now);
            keyStatus.Classes.Set("accent", ok);
            keyStatus.Classes.Set("subtle", !ok);
            testStatusText.IsVisible = false;
            AiConnectionNotice.Raise();
        });
        var clearKeyBtn = Press(AiConnectTexts.ClearKey.Now, () => {
            string prov = AppState.Settings.Get(AppSettings.ImgEditProvider);
            if (prov is not (AppSettings.ImgEditFal or AppSettings.ImgEditReplicate)) return;
            ImageEditApiClient.ClearKey(AppState.Paths, prov);
            keyBox.Text = "";
            keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeyCleared.Now);
            keyStatus.Classes.Set("accent", false);
            keyStatus.Classes.Set("subtle", true);
            testStatusText.IsVisible = false;
            AiConnectionNotice.Raise();
        });
        var keyBtns = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { saveKeyBtn, clearKeyBtn } };
        keyPanel.Children.Add(keyBox);
        keyPanel.Children.Add(keyBtns);
        keyPanel.Children.Add(keyStatus);
        apiStep2Stack.Children.Add(keyPanel);

        // Shared connection test bar (shown when key is saved, for fal.ai / Replicate / OpenAI / Gemini)
        testConnBtn = Press(PhotoAiTexts.TestConnBtn.Now, RunConnectionTest);
        var testRow = new StackPanel { Spacing = 4, Children = { new WrapPanel { ItemSpacing = 8, Children = { testConnBtn } }, testStatusText } };
        apiStep2Stack.Children.Add(testRow);

        // ── Collapsible Model Picker (Auto recommended summary + [모델 직접 바꾸기 ▾]) ──
        var modelSection = new StackPanel { Spacing = 6 };
        var modelSummaryText = Words("", 12.5, subtle: true);
        var upscaleModelPanel = new StackPanel { Spacing = 5 };
        upscaleModelPanel.Children.Add(Words(PhotoAiTexts.ApiUpscaleModelLabel.Now, 13, bold: true));
        var upscaleChipsRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var upscaleBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        upscaleBox.LostFocus += (_, _) => {
            string v = (upscaleBox.Text ?? "").Trim();
            if (v != AppState.Settings.Get(AppSettings.ImgEditUpscaleModel)) {
                AppState.Change(AppSettings.ImgEditUpscaleModel, v);
                AiConnectionNotice.Raise();
            }
        };
        upscaleModelPanel.Children.Add(upscaleChipsRow);
        upscaleModelPanel.Children.Add(upscaleBox);

        var eraseModelPanel = new StackPanel { Spacing = 5 };
        eraseModelPanel.Children.Add(Words(PhotoAiTexts.ApiEraseModelLabel.Now, 13, bold: true));
        var eraseChipsRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var eraseBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        eraseBox.LostFocus += (_, _) => {
            string v = (eraseBox.Text ?? "").Trim();
            if (v != AppState.Settings.Get(AppSettings.ImgEditEraseModel)) {
                AppState.Change(AppSettings.ImgEditEraseModel, v);
                AiConnectionNotice.Raise();
            }
        };
        eraseModelPanel.Children.Add(eraseChipsRow);
        eraseModelPanel.Children.Add(eraseBox);

        var modelFoldInner = new StackPanel { Spacing = 10, Children = { upscaleModelPanel, eraseModelPanel } };
        var (modelFoldBtn, modelFoldBody) = MakeCollapsible(PhotoAiTexts.ModelChangeOpen.Now, PhotoAiTexts.ModelChangeClose.Now, modelFoldInner);
        modelFoldBtn.HorizontalAlignment = HorizontalAlignment.Left;
        var modelHeaderRow = new WrapPanel { ItemSpacing = 10, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { modelSummaryText, modelFoldBtn } };
        modelSection.Children.Add(modelHeaderRow);
        modelSection.Children.Add(modelFoldBody);
        apiStep2Stack.Children.Add(modelSection);

        // Approximate pricing note
        var priceBox = Box(false);
        var priceStack = new StackPanel { Spacing = 4 };
        priceBox.Child = priceStack;
        priceStack.Children.Add(Words(PhotoAiTexts.ApiPricingTitle.Now, 12.5, bold: true));
        priceStack.Children.Add(Words(PhotoAiTexts.ApiPricingBody.Now, 12, subtle: true));
        apiStep2Stack.Children.Add(priceBox);

        root.Children.Add(apiStep2Box);

        string lastChipProvider = "";
        void RebuildModelChips(string effProvider) {
            if (lastChipProvider == effProvider) return;
            lastChipProvider = effProvider;
            upscaleChipsRow.Children.Clear();
            eraseChipsRow.Children.Clear();

            var upPresets = UpscalePresetsFor(effProvider);
            if (upPresets.Length > 0) {
                upscaleChipsRow.Children.Add(MakeChipButton(PhotoAiTexts.ModelAutoChip.Now, () => {
                    AppState.Change(AppSettings.ImgEditUpscaleModel, "");
                    upscaleBox.Text = "";
                    AiConnectionNotice.Raise();
                }));
                foreach (var (modelId, rec) in upPresets) {
                    string id = modelId;
                    string lbl = rec ? PhotoAiTexts.ModelRecommendedTag.Format(id) : id;
                    upscaleChipsRow.Children.Add(MakeChipButton(lbl, () => {
                        AppState.Change(AppSettings.ImgEditUpscaleModel, id);
                        upscaleBox.Text = id;
                        AiConnectionNotice.Raise();
                    }));
                }
            }

            var erPresets = ErasePresetsFor(effProvider);
            if (erPresets.Length > 0) {
                eraseChipsRow.Children.Add(MakeChipButton(PhotoAiTexts.ModelAutoChip.Now, () => {
                    AppState.Change(AppSettings.ImgEditEraseModel, "");
                    eraseBox.Text = "";
                    AiConnectionNotice.Raise();
                }));
                foreach (var (modelId, rec) in erPresets) {
                    string id = modelId;
                    string lbl = rec ? PhotoAiTexts.ModelRecommendedTag.Format(id) : id;
                    eraseChipsRow.Children.Add(MakeChipButton(lbl, () => {
                        AppState.Change(AppSettings.ImgEditEraseModel, id);
                        eraseBox.Text = id;
                        AiConnectionNotice.Raise();
                    }));
                }
            }
        }

        void Sync() {
            refreshReady();
            string mode = AppState.Settings.Get(AppSettings.ImgEditProvider);
            foreach (var (id, b) in modeBtns)
                b.Classes.Set("chosen", id == mode);

            bool isOff = mode == AppSettings.ImgEditOff;
            apiStep2Box.IsVisible = !isOff;
            if (isOff) return;

            bool isReuse = mode == AppSettings.ImgEditReuse;
            reusePanel.IsVisible = isReuse;
            keyPanel.IsVisible = !isReuse;

            var cfg = ImageEditApiClient.ResolveConfig(AppState.Settings, AppState.Paths);
            bool hasActiveKey = !string.IsNullOrWhiteSpace(cfg.ApiKey);

            if (isReuse) {
                if (cfg.CanErase) {
                    reuseStatus.Text = TextRules.KeepWords(PhotoAiTexts.ApiReuseReady.Format(cfg.ProviderDisplayName));
                    reuseStatus.Classes.Set("accent", true);
                    reuseStatus.Classes.Set("subtle", false);
                    reuseChatGptNote.IsVisible = false;
                    goChatAiBtn.IsVisible = false;
                } else {
                    reuseStatus.Text = TextRules.KeepWords(PhotoAiTexts.ApiReuseMissing.Now);
                    reuseStatus.Classes.Set("accent", false);
                    reuseStatus.Classes.Set("subtle", true);
                    bool onlyChatGptSub = AppState.Settings.Get(AppSettings.AiProvider) == AppSettings.AiChatGpt
                        || ChatGptOAuth.IsPlanReady(AppState.Paths);
                    reuseChatGptNote.IsVisible = onlyChatGptSub;
                    goChatAiBtn.IsVisible = true;
                }
            } else {
                bool isFal = mode == AppSettings.ImgEditFal;
                providerIntroText.Text = TextRules.KeepWords(isFal ? PhotoAiTexts.FalIntro.Now : PhotoAiTexts.ReplicateIntro.Now);
                providerStep1.Text = TextRules.KeepWords(isFal ? PhotoAiTexts.FalStep1.Now : PhotoAiTexts.ReplicateStep1.Now);
                providerStep2.Text = TextRules.KeepWords(isFal ? PhotoAiTexts.FalStep2.Now : PhotoAiTexts.ReplicateStep2.Now);
                providerStep3.Text = TextRules.KeepWords(isFal ? PhotoAiTexts.FalStep3.Now : PhotoAiTexts.ReplicateStep3.Now);

                keyBox.PlaceholderText = isFal
                    ? PhotoAiTexts.ApiFalKeyHint.Now
                    : PhotoAiTexts.ApiReplicateKeyHint.Now;
                bool has = ImageEditApiClient.HasKey(AppState.Paths, mode);
                keyStatus.Text = TextRules.KeepWords(has ? AiConnectTexts.KeyPresent.Now : AiConnectTexts.KeyMissing.Now);
                keyStatus.Classes.Set("accent", has);
                keyStatus.Classes.Set("subtle", !has);
                clearKeyBtn.IsVisible = has;
            }

            testRow.IsVisible = hasActiveKey;

            // Hide empty model inputs when reusing OpenAI/Gemini without a saved key.
            bool showModelSection = !isReuse || cfg.CanErase;
            modelSection.IsVisible = showModelSection;
            if (!showModelSection) return;

            upscaleModelPanel.IsVisible = !isReuse;
            RebuildModelChips(cfg.EffectiveProvider);

            string defUp = AppSettings.DefaultImgEditUpscaleModelFor(cfg.EffectiveProvider);
            upscaleBox.PlaceholderText = defUp.Length > 0 ? AiConnectTexts.DefaultModel.Format(defUp) : "";
            string curUp = AppState.Settings.Get(AppSettings.ImgEditUpscaleModel);
            if (!upscaleBox.IsFocused && (upscaleBox.Text ?? "") != curUp) upscaleBox.Text = curUp;

            string defEr = AppSettings.DefaultImgEditEraseModelFor(cfg.EffectiveProvider);
            eraseBox.PlaceholderText = defEr.Length > 0 ? AiConnectTexts.DefaultModel.Format(defEr) : "";
            string curEr = AppState.Settings.Get(AppSettings.ImgEditEraseModel);
            if (!eraseBox.IsFocused && (eraseBox.Text ?? "") != curEr) eraseBox.Text = curEr;

            bool anyCustom = (!isReuse && curUp.Length > 0) || curEr.Length > 0;
            string shownModels = isReuse
                ? (curEr.Length > 0 ? curEr : defEr)
                : $"{(curUp.Length > 0 ? curUp : defUp)} / {(curEr.Length > 0 ? curEr : defEr)}";
            modelSummaryText.Text = TextRules.KeepWords(anyCustom
                ? PhotoAiTexts.ModelCustomSummary.Format(shownModels)
                : PhotoAiTexts.ModelAutoSummary.Format(shownModels));
        }

        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => {
            AiConnectionNotice.Changed -= OnNotice;
            testCts?.Cancel();
            testCts?.Dispose();
        };
        return root;
    }

    Control BuildFreeVsPaidTable() {
        var grid = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("1.2*,1.4*,0.9*,1.4*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
        };

        void PutCell(int row, int col, string text, bool header = false) {
            var cell = new Border {
                BorderThickness = new Thickness(0, 0, 0, row < 3 ? 1 : 0),
                Padding = new Thickness(8, 6),
                Child = Words(text, header ? 12 : 12, subtle: header, bold: header || col == 0),
            };
            cell[!Border.BorderBrushProperty] = cell.GetResourceObservable("Line").ToBinding();
            Avalonia.Controls.Grid.SetRow(cell, row);
            Avalonia.Controls.Grid.SetColumn(cell, col);
            grid.Children.Add(cell);
        }

        PutCell(0, 0, PhotoAiTexts.CompareColMethod.Now, header: true);
        PutCell(0, 1, PhotoAiTexts.CompareColCost.Now, header: true);
        PutCell(0, 2, PhotoAiTexts.CompareColPrep.Now, header: true);
        PutCell(0, 3, PhotoAiTexts.CompareColUse.Now, header: true);

        PutCell(1, 0, PhotoAiTexts.CompareRow1Method.Now);
        PutCell(1, 1, PhotoAiTexts.CompareRow1Cost.Now);
        PutCell(1, 2, PhotoAiTexts.CompareRow1Prep.Now);
        PutCell(1, 3, PhotoAiTexts.CompareRow1Use.Now);

        PutCell(2, 0, PhotoAiTexts.CompareRow2Method.Now);
        PutCell(2, 1, PhotoAiTexts.CompareRow2Cost.Now);
        PutCell(2, 2, PhotoAiTexts.CompareRow2Prep.Now);
        PutCell(2, 3, PhotoAiTexts.CompareRow2Use.Now);

        PutCell(3, 0, PhotoAiTexts.CompareRow3Method.Now);
        PutCell(3, 1, PhotoAiTexts.CompareRow3Cost.Now);
        PutCell(3, 2, PhotoAiTexts.CompareRow3Prep.Now);
        PutCell(3, 3, PhotoAiTexts.CompareRow3Use.Now);

        var frame = new Border {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
        frame[!Border.BorderBrushProperty] = frame.GetResourceObservable("Line").ToBinding();
        return frame;
    }

    Control BuildLocalModelRow(LocalModelKind kind, LocalText title, LocalText desc, Action onChanged) {
        var box = Box(true);
        var stack = new StackPanel { Spacing = 6 };
        box.Child = stack;

        var titleText = Words(title.Now, 13, bold: true);
        var descText = Words(desc.Now, 12.5, subtle: true);
        var statusText = Words("", 12.5, subtle: true);
        var progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 6, IsVisible = false };

        CancellationTokenSource? dlCts = null;
        Button? dlBtn = null;
        Button? cancelBtn = null;
        Button? delBtn = null;

        void RefreshStatus(string? overrideMessage = null, bool accent = false) {
            var st = LocalAiModels.GetStatus(AppState.Paths, kind);
            if (overrideMessage != null) {
                statusText.Text = TextRules.KeepWords(overrideMessage);
                statusText.Classes.Set("accent", accent);
                statusText.Classes.Set("subtle", !accent);
            } else if (st.Installed) {
                statusText.Text = TextRules.KeepWords(PhotoAiTexts.ModelInstalled.Format(LocalAiModels.FormatBytes(st.SizeBytes)));
                statusText.Classes.Set("accent", true);
                statusText.Classes.Set("subtle", false);
            } else {
                statusText.Text = TextRules.KeepWords(PhotoAiTexts.ModelNotInstalled.Now);
                statusText.Classes.Set("accent", false);
                statusText.Classes.Set("subtle", true);
            }
            bool busy = dlCts != null;
            dlBtn!.IsVisible = !st.Installed && !busy;
            cancelBtn!.IsVisible = busy;
            delBtn!.IsVisible = st.Installed && !busy;
            progressBar.IsVisible = busy;
            onChanged();
        }

        dlBtn = Press(PhotoAiTexts.ModelDownload.Now, () => {
            if (AppState.Paths == null || dlCts != null) return;
            dlCts = new CancellationTokenSource();
            var ct = dlCts.Token;
            var paths = AppState.Paths;
            progressBar.Value = 0;
            RefreshStatus(PhotoAiTexts.ModelDownloading.Format(0, "0 MB", "..."));

            var prog = new Progress<ModelDownloadProgress>(p => Dispatcher.UIThread.Post(() => {
                if (closed || dlCts == null) return;
                progressBar.Value = p.Percent;
                statusText.Text = TextRules.KeepWords(p.StageText);
            }));

            _ = Task.Run(() => LocalAiModels.DownloadModelAsync(paths, kind, prog, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                dlCts?.Dispose();
                dlCts = null;
                if (closed) return;
                if (t.IsCompletedSuccessfully) {
                    RefreshStatus(PhotoAiTexts.ModelDownloadDone.Now, accent: true);
                } else if (t.IsCanceled) {
                    RefreshStatus(PhotoAiTexts.ModelDownloadCancelled.Now, accent: false);
                } else {
                    string msg = t.Exception?.GetBaseException().Message ?? "";
                    RefreshStatus(PhotoAiTexts.ModelDownloadFailed.Format(msg), accent: false);
                }
            }), TaskScheduler.Default);
        });

        cancelBtn = Press(PhotoAiTexts.ModelCancel.Now, () => dlCts?.Cancel());
        delBtn = Press(PhotoAiTexts.ModelDelete.Now, () => {
            long freed = LocalAiModels.DeleteModel(AppState.Paths, kind);
            RefreshStatus(freed > 0 ? PhotoAiTexts.ModelDeleted.Format(LocalAiModels.FormatBytes(freed)) : null);
        });

        Closed += (_, _) => dlCts?.Cancel();

        var btnRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { dlBtn, cancelBtn, delBtn } };
        stack.Children.Add(titleText);
        stack.Children.Add(descText);
        stack.Children.Add(statusText);
        stack.Children.Add(progressBar);
        stack.Children.Add(btnRow);

        RefreshStatus();
        return box;
    }
}
