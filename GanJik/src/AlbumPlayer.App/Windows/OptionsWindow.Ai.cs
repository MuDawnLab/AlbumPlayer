using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Settings chapters "AI 연결 (선택)" and "자막 만들기·번역" — staged 1→2→3→4 step UI:
/// - General AI: Step 1 (Off / ChatGPT subscription / API key) → Step 2 (ChatGPT login OR API company chips) → Step 3 (Key/Model/Effort/Test + collapsible guides) + conditional Ask AI card
/// - Subtitle Translation AI: Step 1 (provider chips, none chosen at first) → Step 2 (Key/Model/Effort/Test) → Step 3 (collapsible details, hidden when both off)
/// - Subtitle Speech-to-Text (STT): Step 1 (Off / Deepgram / Groq / OpenAI / Custom) → Step 2 (Key/Model/Guide) → Step 3 (Language) → Step 4 (collapsible line splitting, all 2–4 hidden when Off)
/// </summary>
public sealed partial class OptionsWindow {
    static readonly (string Id, LocalText Label)[] ApiCompanyChips = [
        (AppSettings.AiAnthropic, AiConnectTexts.ChipClaude),
        (AppSettings.AiOpenAi, AiConnectTexts.ChipOpenAi),
        (AppSettings.AiGemini, AiConnectTexts.ChipGemini),
        (AppSettings.AiDeepSeek, AiConnectTexts.ChipDeepSeek),
        (AppSettings.AiGrok, AiConnectTexts.ChipGrok),
        (AppSettings.AiOpenRouter, AiConnectTexts.ChipOpenRouter),
        (AppSettings.AiCustom, AiConnectTexts.ChipCustom),
    ];

    static readonly (string Id, LocalText Label)[] SubDedicatedChips = [
        (AppSettings.AiChatGpt, AiConnectTexts.ChipChatGpt),
        (AppSettings.AiDeepSeek, AiConnectTexts.ChipDeepSeek),
        (AppSettings.AiAnthropic, AiConnectTexts.ChipClaude),
        (AppSettings.AiOpenAi, AiConnectTexts.ChipOpenAi),
        (AppSettings.AiGemini, AiConnectTexts.ChipGemini),
        (AppSettings.AiGrok, AiConnectTexts.ChipGrok),
        (AppSettings.AiOpenRouter, AiConnectTexts.ChipOpenRouter),
        (AppSettings.AiCustom, AiConnectTexts.ChipCustom),
    ];

    static readonly (string Id, LocalText Label)[] EffortChoices = [
        (AppSettings.EffortAuto, AiConnectTexts.EffortAutoLabel),
        (AppSettings.EffortLow, AiConnectTexts.EffortLowLabel),
        (AppSettings.EffortMedium, AiConnectTexts.EffortMediumLabel),
        (AppSettings.EffortHigh, AiConnectTexts.EffortHighLabel),
    ];

    static readonly (string Id, LocalText Label)[] SttModeChips = [
        (AppSettings.SttOff, AiConnectTexts.SttModeOff),
        (AppSettings.SttDeepgram, AiConnectTexts.SttProviderShortDeepgram),
        (AppSettings.SttGroq, AiConnectTexts.SttProviderShortGroq),
        (AppSettings.SttOpenAi, AiConnectTexts.SttProviderShortOpenAi),
        (AppSettings.SttCustom, AiConnectTexts.SttProviderShortCustom),
    ];

    static bool IsApiKeyProvider(string provider) =>
        provider is AppSettings.AiAnthropic or AppSettings.AiOpenAi or AppSettings.AiGemini
            or AppSettings.AiDeepSeek or AppSettings.AiGrok or AppSettings.AiOpenRouter or AppSettings.AiCustom;

    void AddAi(Section ai, Section subtitles) {
        var chat = ai.Child("ai.chat", PhotoAiTexts.TreeAiChat.Now);
        // 1. General AI (staged 1 -> 2 -> 3)
        chat.Add(new Part(GeneralAiSectionCard, () => [
            AiTaskChatWindow.Label, T("대화 모델 비교", "Compare chat models"), "Ctrl+I",
            AiConnectTexts.Step1GeneralTitle.Now, AiConnectTexts.ModeOff.Now, AiConnectTexts.ModeChatGpt.Now, AiConnectTexts.ModeApiKey.Now,
            AiConnectTexts.Step2CompanyTitle.Now, AiConnectTexts.Step3ConnectTitle.Now, AiConnectTexts.ChatGptStepTitle.Now,
            AiConnectTexts.OfflineShortLine.Now, AiConnectTexts.ApiKeyLabel.Now, AiConnectTexts.SaveKey.Now, AiConnectTexts.ClearKey.Now,
            AiConnectTexts.ModelLabel.Now, AiConnectTexts.LoadModels.Now, AiConnectTexts.RefreshModels.Now, AiConnectTexts.ManualModelInput.Now, AiConnectTexts.ChatGptLoadModels.Now, AiConnectTexts.EffortLabel.Now,
            AiConnectTexts.EndpointLabel.Now, AiConnectTexts.TestConnection.Now, AiConnectTexts.ChatGptSignInBtn.Now, AiConnectTexts.ChatGptManageUsage.Now,
            AiConnectTexts.CreditsTitle.Now,
            "API", "ChatGPT", "OAuth", "Claude", "Anthropic", "OpenAI", "Gemini", "DeepSeek", "Grok", "xAI", "OpenRouter", "Ollama", "DPAPI", "추론 수준", "Reasoning effort",
        ]));

        // 2. Quick direct-ask card (only visible when General AI is connected)
        var askPart = new Part(ConditionalAskAiCard, () => [
            AskAiTexts.Ask.Now, AskAiTexts.AboutConnected.Now, AiConnectTexts.DirectTitle.Now, AiConnectTexts.DirectAsk.Now,
        ]);
        chat.Add(askPart);
        chat.More(askPart);

        // 3. What one press of [Generate subtitles] does, first in the subtitles chapter
        subtitles.Child("ai.make", AiConnectTexts.MakeChapter.Now).Add(new Part(SubtitleMakeSectionCard, () => [
            AppSettings.SubStart.Title.Now, .. AppSettings.SubStart.Choices.Select(c => c.Label.Now),
            AppSettings.SubAfterMake.Title.Now, AppSettings.SubKeepOriginal.Title.Now, AppSettings.SttFirstPieceMinutes.Title.Now,
            AppSettings.SttPieceMinutes.Title.Now, AppSettings.SubAtOnce.Title.Now, AppSettings.SubPieceMode.Title.Now,
            AppSettings.SubOpeningSeconds.Title.Now, AppSettings.SubReview.Title.Now, "초벌", "교정", "문맥", "추가 요금", "첫 대사",
            AiConnectTexts.MakeFoldOpen.Now, AiConnectTexts.SttChooseButton.Now,
            "AI 사용 안내", "AI guide", "자막 만들기", "자막 파일 이름", "원문 자막", "동시에", "SRT",
        ]));

        // 4. Making subtitles from speech (STT) (staged 1 -> 2 -> 3 -> 4; 2–4 hidden when Off), in the subtitles chapter
        var stt = subtitles.Child("ai.stt", PhotoAiTexts.TreeAiStt.Now);
        stt.Add(new Part(SttSectionCard, () => [
            AiConnectTexts.SttStep1Title.Now, AiConnectTexts.SttModeOff.Now, AiConnectTexts.SttStep2Title.Now,
            AiConnectTexts.SttStep3Title.Now, AiConnectTexts.SttStep4FoldOpen.Now,
            AiConnectTexts.SttKeyLabel.Now, AiConnectTexts.SttEndpointLabel.Now,
            AiConnectTexts.SttDeepgramGuideTitle.Now, AiConnectTexts.SttGuideTitle.Now,
            AppSettings.SttProvider.Title.Now, AppSettings.SttLanguage.Title.Now,
            AppSettings.SttMaxChars.Title.Now, AppSettings.SttMaxSeconds.Title.Now, AppSettings.SttPauseSeconds.Title.Now,
            "Deepgram", "nova-3", "nova-2", "Groq", "Whisper", "STT", "gsk_", "whisper.cpp", "SRT", "자막 만들기", "음성 인식",
        ]));

        // 5. The AI for subtitle translation, chosen apart from the general AI (staged 1 -> 2 -> 3), beside making subtitles
        var translate = subtitles.Child("ai.subtitle", PhotoAiTexts.TreeSubTranslate.Now);
        translate.Add(new Part(SubtitleAiSectionCard, () => [
            AiConnectTexts.SubStep1Title.Now, AiConnectTexts.SubNotChosen.Now, AiConnectTexts.SubNoneYet.Now,
            AiConnectTexts.SubStep2Title.Now, AiConnectTexts.SubStep3FoldOpen.Now,
            AppSettings.SubAiProvider.Title.Now, AppSettings.SubAiModel.Title.Now, AppSettings.SubAiEndpoint.Title.Now,
            AppSettings.SubPreScan.Title.Now, AppSettings.SubChunkLines.Title.Now,
            "자막 번역", "번역", "ChatGPT", "DeepSeek", "Claude", "OpenAI", "Gemini", "Grok", "OpenRouter",
        ]));

        // 6. Local AI models & optional photo/video AI editing API
        var media = ai.Child("ai.media", PhotoAiTexts.TreeAiMedia.Now);
        media.Add(new Part(PhotoAiEditSectionCard, () => [
            PhotoAiTexts.SectionTitle.Now, PhotoAiTexts.ReadySummaryTitle.Now, PhotoAiTexts.HowToTitle.Now, PhotoAiTexts.CompareTitle.Now,
            PhotoAiTexts.LocalModelsTitle.Now, PhotoAiTexts.RealEsrganName.Now, PhotoAiTexts.LamaName.Now,
            PhotoAiTexts.GpuAdviceTitle.Now, PhotoAiTexts.ApiStep1Title.Now, PhotoAiTexts.ApiStep2Title.Now, PhotoAiTexts.ApiPricingTitle.Now,
            PhotoAiTexts.OpenKeyPage.Now, PhotoAiTexts.TestConnBtn.Now,
            AppSettings.ImgEditProvider.Title.Now, AppSettings.ImgEditUpscaleModel.Title.Now, AppSettings.ImgEditEraseModel.Title.Now,
            "Real-ESRGAN", "LaMa", "ONNX", "fal.ai", "Replicate", "upscale", "inpaint", "업스케일", "화질 높이기", "글자 지우기", "물체 지우기",
        ]));
    }

    static Button MakeChipButton(string label, Action onClick, bool prominent = false) {
        var btn = new Button {
            Classes = { "plain" },
            Content = label,
            FontSize = prominent ? 13.5 : 13,
            Padding = prominent ? new Thickness(14, 7) : new Thickness(11, 5),
            MinHeight = prominent ? 34 : 30,
            CornerRadius = new CornerRadius(prominent ? 10 : 14),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    static (Button ToggleBtn, Border Body) MakeCollapsible(string openLabel, string closeLabel, Control content, params Setting[] controls) {
        string description = openLabel;
        bool advanced = controls.Length > 0;
        if (advanced) {
            string title = T("세부 조정", "Details");
            openLabel = "▸   " + title;
            closeLabel = "▾   " + title;
        }
        var body = new Border {
            IsVisible = false,
            Margin = new Thickness(0, 6, 0, 0),
            Child = content,
        };
        Button? toggle = null;
        void Reveal(bool show) {
            body.IsVisible = show;
            toggle!.Content = show ? closeLabel : openLabel;
        }
        toggle = Press(openLabel, () => Reveal(!body.IsVisible));
        if (advanced) {
            ToolTip.SetTip(toggle, description);
            toggle.Classes.Remove("plain");
            toggle.Classes.Add("flat");
            body.Tag = (Action)(() => Reveal(true));
            if (marking is { } query && (query.In(openLabel) || query.In(description) || controls.Any(s => WordsOf(s).Any(query.In) || s.Of.Any(d => query.In(d.Title.Now))))) Reveal(true);
        }
        return (toggle, body);
    }

    Control BuildEffortRow(ChoiceSetting effortSetting, Page on) {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(Words(AiConnectTexts.EffortLabel.Now, 13, bold: true));
        var hint = Words("", 12, subtle: true);
        panel.Children.Add(hint);
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        bool deep = false;
        var btns = new List<(string Id, Button Btn)>();
        foreach (var (id, label) in EffortChoices.Append((AppSettings.EffortMax, new LocalText("가장 높게", "Max")))) {
            string chosen = id;
            var b = MakeChipButton(label.Now, () => {
                string value = chosen == "auto" && deep ? "off" : chosen;
                if (AppState.Settings.Get(effortSetting) != value) {
                    AppState.Change(effortSetting, value);
                    AiConnectionNotice.Raise();
                }
            });
            btns.Add((id, b));
            row.Children.Add(b);
        }
        panel.Children.Add(row);

        void Sync() {
            string cur = AppState.Settings.Get(effortSetting);
            bool sub = effortSetting == AppSettings.SubAiEffort;
            var settings = AppState.Settings;
            string provider = settings.Get(sub ? AppSettings.SubAiProvider : AppSettings.AiProvider);
            string model = settings.Get(sub ? AppSettings.SubAiModel : AppSettings.AiModel);
            string version = AiConnectTexts.ModelVersion(provider, model);
            deep = version.Length > 0;
            string selected = deep ? cur switch {
                "medium" or "xhigh" => "high", "auto" when model.Contains("reasoner", StringComparison.OrdinalIgnoreCase) => "high",
                "off" => "auto", _ => cur
            } : cur is "off" or "max" ? "auto" : cur;
            hint.Text = (deep ? version + "\n" : "") + (deep && cur is "medium" or "xhigh"
                ? L.P("전에 고른 ‘보통’은 이 모델에서 ‘높게’로 적용됩니다. ", "This model treats the saved Medium setting as High. ") : "") +
                (sub ? T("생각하기를 켜면 첫 자막이 늦게 나오고 요금이 늘 수 있습니다.", "Thinking may delay the first subtitle and cost more.") : AiConnectTexts.EffortHint.Now);
            foreach (var (id, b) in btns) {
                b.IsVisible = id != (deep ? "medium" : "max");
                if (id == "auto") b.Content = deep ? T("끄기", "Off") : AiConnectTexts.EffortAutoLabel.Now;
                if (id == "low") b.Content = T("낮게", "Low");
                if (id == "high") b.Content = T("높게", "High");
                b.Classes.Set("chosen", selected == id);
            }
        }
        Sync();
        on.Updates.Add(Sync);
        return panel;
    }

    Control ConditionalAskAiCard(Page on) {
        var card = AskAiCard();
        void Sync() {
            card.IsVisible = AiClient.IsReady(AppState.Settings, AppState.Paths);
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnNotice;
        return card;
    }

    // ───────── General AI (Staged 1 -> 2 -> 3) ─────────

    Control GeneralAiSectionCard(Page on) {
        var root = new StackPanel { Spacing = 10, Tag = AppSettings.AiProvider.Key };
        var chatButton = Press(AiTaskChatWindow.Label + "   Ctrl+I", () => {
            if (AppState.Catalog is { } catalog) new AiTaskChatWindow(catalog, []).Show();
        });
        chatButton.IsEnabled = AppState.Catalog != null;
        root.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = {
            chatButton, AiHelp.Guide(() => AiHelp.Topic.Chat, T("대화 모델 비교", "Compare chat models"))
        } });
        string lastApiProvider = IsApiKeyProvider(AppState.Settings.Get(AppSettings.AiProvider))
            ? AppState.Settings.Get(AppSettings.AiProvider)
            : AppSettings.AiAnthropic;

        // Step 1 card: 3 horizontal mode buttons + concise 1-line offline note
        var step1Box = Box(false);
        var step1Stack = new StackPanel { Spacing = 8 };
        step1Box.Child = step1Stack;
        step1Stack.Children.Add(Heading(AiConnectTexts.Step1GeneralTitle.Now));
        step1Stack.Children.Add(Words(AiConnectTexts.OfflineShortLine.Now, 13, subtle: true));
        step1Stack.Children.Add(Words(
            T("설정에서 AI에게 질문하거나 자막 탐색기에서 [AI 번역·다듬기]를 사용할 수 있습니다.",
              "Ask a question in Settings or use [AI translate/polish] in Subtitle Explorer."),
            12.5, subtle: true));

        var btnOff = MakeChipButton(AiConnectTexts.ModeOff.Now, () => {
            if (AppState.Settings.Get(AppSettings.AiProvider) != AppSettings.AiOff) {
                AppState.Change(AppSettings.AiProvider, AppSettings.AiOff);
                AiConnectionNotice.Raise();
            }
        }, prominent: true);
        var btnChatGpt = MakeChipButton(AiConnectTexts.ModeChatGpt.Now, () => {
            if (AppState.Settings.Get(AppSettings.AiProvider) != AppSettings.AiChatGpt) {
                AppState.Change(AppSettings.AiProvider, AppSettings.AiChatGpt);
                AiConnectionNotice.Raise();
            }
        }, prominent: true);
        var btnApiKey = MakeChipButton(AiConnectTexts.ModeApiKey.Now, () => {
            string cur = AppState.Settings.Get(AppSettings.AiProvider);
            if (!IsApiKeyProvider(cur)) {
                AppState.Change(AppSettings.AiProvider, lastApiProvider);
                AiConnectionNotice.Raise();
            }
        }, prominent: true);
        step1Stack.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { btnOff, btnChatGpt, btnApiKey } });
        root.Children.Add(step1Box);

        // ChatGPT Subscription Panel (shown ONLY when AiChatGpt is selected)
        var chatGptBox = BuildChatGptCard(
            on,
            modelSetting: AppSettings.AiModel,
            effortSetting: AppSettings.AiEffort,
            getConfig: () => AiClient.CurrentConfig(AppState.Settings, AppState.Paths),
            isVisibleProvider: () => AppState.Settings.Get(AppSettings.AiProvider) == AppSettings.AiChatGpt,
            heading: AiConnectTexts.ChatGptStepTitle.Now);
        root.Children.Add(chatGptBox);

        // Step 2 card: API Company chips (shown ONLY when API key mode is selected)
        var step2Box = Box(false);
        var step2Stack = new StackPanel { Spacing = 8 };
        step2Box.Child = step2Stack;
        step2Stack.Children.Add(Heading(AiConnectTexts.Step2CompanyTitle.Now));
        var companyRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var companyBtns = new List<(string Id, Button Btn)>();
        foreach (var (id, label) in ApiCompanyChips) {
            string chosen = id;
            var chip = MakeChipButton(label.Now, () => {
                lastApiProvider = chosen;
                if (AppState.Settings.Get(AppSettings.AiProvider) != chosen) {
                    AppState.Change(AppSettings.AiProvider, chosen);
                    AiConnectionNotice.Raise();
                }
            });
            companyBtns.Add((id, chip));
            companyRow.Children.Add(chip);
        }
        step2Stack.Children.Add(companyRow);
        root.Children.Add(step2Box);

        // Step 3 card: Selected API company key + model + effort + test + collapsible guide & credits
        var step3Box = BuildApiKeyConnectionCard(
            on,
            providerSetting: AppSettings.AiProvider,
            modelSetting: AppSettings.AiModel,
            endpointSetting: AppSettings.AiEndpoint,
            effortSetting: AppSettings.AiEffort,
            getConfig: () => AiClient.CurrentConfig(AppState.Settings, AppState.Paths),
            isReady: () => AiClient.IsReady(AppState.Settings, AppState.Paths),
            isDedicatedSubtitle: false,
            heading: AiConnectTexts.Step3ConnectTitle.Now);
        root.Children.Add(step3Box);

        void Sync() {
            string prov = AppState.Settings.Get(AppSettings.AiProvider);
            bool isOff = prov == AppSettings.AiOff;
            bool isGpt = prov == AppSettings.AiChatGpt;
            bool isApi = IsApiKeyProvider(prov);
            if (isApi) lastApiProvider = prov;

            btnOff.Classes.Set("chosen", isOff);
            btnChatGpt.Classes.Set("chosen", isGpt);
            btnApiKey.Classes.Set("chosen", isApi);

            step2Box.IsVisible = isApi;
            foreach (var (id, b) in companyBtns)
                b.Classes.Set("chosen", id == prov);
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnNotice;
        return root;
    }

    Control BuildChatGptCard(
        Page on,
        TextSetting modelSetting,
        ChoiceSetting effortSetting,
        Func<AiConfig> getConfig,
        Func<bool> isVisibleProvider,
        string? heading) {
        var box = Box(true);
        var stack = new StackPanel { Spacing = 10 };
        box.Child = stack;

        if (!string.IsNullOrEmpty(heading))
            stack.Children.Add(Heading(heading));

        var statusText = Words("", 13.5, bold: true);
        var detailText = Words("", 12.5, subtle: true);
        detailText.IsVisible = false;
        var usageBtn = Press(AiConnectTexts.ChatGptManageUsage.Now, () => _ = Feedback.Open(ChatGptOAuth.UsageUrl));
        var statusRow = new WrapPanel { ItemSpacing = 10, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { statusText, usageBtn } };

        CancellationTokenSource? loginCts = null;
        Button? signInBtn = null;
        Button? cancelLoginBtn = null;
        Button? signOutBtn = null;
        Button? otherBtn = null;
        Button? grantBtn = null;

        var modelPicker = BuildModelPicker(
            modelSetting,
            () => AppSettings.AiChatGpt,
            defaultModelFor: null,
            _ => [],
            () => { },
            ct => AiClient.ListModelsAsync(getConfig(), ct),
            isReadyForModels: () => ChatGptOAuth.IsPlanReady(AppState.Paths),
            noKeyHint: AiConnectTexts.ChatGptAutoLoadHint,
            showDefaultButton: false,
            loadButtonLabel: AiConnectTexts.ChatGptLoadModels,
            comboFirst: true);

        void StartSignIn(bool otherAccount, bool forceConsent) {
            if (AppState.Paths == null) return;
            loginCts?.Cancel();
            loginCts = new CancellationTokenSource();
            var ct = loginCts.Token;

            signInBtn!.IsEnabled = false;
            otherBtn!.IsEnabled = false;
            grantBtn!.IsEnabled = false;
            signOutBtn!.IsEnabled = false;
            cancelLoginBtn!.IsVisible = true;
            detailText.IsVisible = true;
            detailText.Classes.Set("accent", false);
            detailText.Classes.Set("subtle", true);
            detailText.Text = AiConnectTexts.ChatGptSigningIn.Now;

            var paths = AppState.Paths;
            _ = Task.Run(() => ChatGptOAuth.SignInAsync(paths, otherAccount, forceConsent, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed) return;
                signInBtn.IsEnabled = true;
                otherBtn.IsEnabled = true;
                grantBtn.IsEnabled = true;
                signOutBtn.IsEnabled = true;
                cancelLoginBtn.IsVisible = false;
                if (!t.IsCompletedSuccessfully) {
                    detailText.Text = TextRules.KeepWords(t.IsCanceled
                        ? L.P("ChatGPT 로그인을 취소했어요.", "Cancelled ChatGPT sign-in.")
                        : (t.Exception?.GetBaseException().Message ?? ""));
                    detailText.Classes.Set("accent", false);
                    detailText.Classes.Set("subtle", true);
                    return;
                }
                var res = t.Result;
                detailText.IsVisible = true;
                detailText.Text = TextRules.KeepWords(res.Message);
                detailText.Classes.Set("accent", res.Ok && res.PlanReady);
                detailText.Classes.Set("subtle", !(res.Ok && res.PlanReady));
                AiConnectionNotice.Raise();
                if (res.Ok && res.PlanReady)
                    modelPicker.FetchModels();
            }), TaskScheduler.Default);
        }

        signInBtn = Press(AiConnectTexts.ChatGptSignInBtn.Now, () => StartSignIn(otherAccount: false, forceConsent: false));
        cancelLoginBtn = Press(AiConnectTexts.ChatGptCancelSignIn.Now, () => {
            loginCts?.Cancel();
            ChatGptOAuth.CancelPendingLogin();
        });
        cancelLoginBtn.IsVisible = false;
        otherBtn = Press(AiConnectTexts.ChatGptOtherAccount.Now, () => StartSignIn(otherAccount: true, forceConsent: false));
        grantBtn = Press(AiConnectTexts.ChatGptGrantPlan.Now, () => StartSignIn(otherAccount: false, forceConsent: true));
        signOutBtn = Press(AiConnectTexts.ChatGptSignOutBtn.Now, () => {
            if (AppState.Paths == null) return;
            signOutBtn!.IsEnabled = false;
            detailText.IsVisible = true;
            detailText.Text = AiConnectTexts.ChatGptSigningOut.Now;
            detailText.Classes.Set("accent", false);
            detailText.Classes.Set("subtle", true);
            var paths = AppState.Paths;
            _ = Task.Run(() => ChatGptOAuth.SignOutAsync(paths)).ContinueWith(_ => Dispatcher.UIThread.Post(() => {
                if (closed) return;
                signOutBtn.IsEnabled = true;
                detailText.Text = TextRules.KeepWords(AiConnectTexts.ChatGptSignedOut.Now);
                modelPicker.ResetFetched();
                AiConnectionNotice.Raise();
            }), TaskScheduler.Default);
        });

        var authBtnRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { signInBtn, cancelLoginBtn, grantBtn, otherBtn, signOutBtn } };

        // Signed-in controls (model + effort + test connection)
        var signedInPanel = new StackPanel { Spacing = 10 };
        var effortRow = BuildEffortRow(effortSetting, on);

        var testStatus = Words("", 13, subtle: true);
        testStatus.IsVisible = false;
        CancellationTokenSource? testCts = null;
        Button? testBtn = null;
        testBtn = Press(AiConnectTexts.TestConnection.Now, () => {
            string m = (modelPicker.ModelBox.Text ?? "").Trim();
            if (m != AppState.Settings.Get(modelSetting)) AppState.Change(modelSetting, m);

            testCts?.Cancel();
            testCts = new CancellationTokenSource();
            var ct = testCts.Token;
            var cfg = getConfig();
            testBtn!.IsEnabled = false;
            testStatus.IsVisible = true;
            testStatus.Classes.Set("accent", false);
            testStatus.Classes.Set("subtle", true);
            testStatus.Text = AiConnectTexts.Testing.Now;

            _ = Task.Run(() => AiClient.TestConnectionAsync(cfg, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed || testCts?.Token != ct) return;
                testBtn.IsEnabled = true;
                if (!t.IsCompletedSuccessfully) {
                    string errMsg = t.IsCanceled
                        ? AiConnectTexts.TestCancelled.Now
                        : AiConnectTexts.TestError.Format(t.Exception?.GetBaseException().Message ?? "");
                    testStatus.Text = TextRules.KeepWords(errMsg);
                    testStatus.Classes.Set("accent", false);
                    testStatus.Classes.Set("subtle", true);
                    return;
                }
                var res = t.Result;
                testStatus.Text = TextRules.KeepWords(res.Ok ? AiConnectTexts.TestOk.Now : res.Error);
                testStatus.Classes.Set("accent", res.Ok);
                testStatus.Classes.Set("subtle", !res.Ok);
            }), TaskScheduler.Default);
        });

        signedInPanel.Children.Add(Words(AiConnectTexts.ModelLabel.Now, 13, bold: true));
        signedInPanel.Children.Add(modelPicker.Root);
        signedInPanel.Children.Add(effortRow);
        signedInPanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { testBtn } });
        signedInPanel.Children.Add(testStatus);

        stack.Children.Add(statusRow);
        stack.Children.Add(authBtnRow);
        stack.Children.Add(detailText);
        stack.Children.Add(Words(AiConnectTexts.ChatGptUsageNote.Now, 12, subtle: true));
        stack.Children.Add(signedInPanel);

        void Sync() {
            box.IsVisible = isVisibleProvider();
            if (!box.IsVisible) return;
            bool signedIn = ChatGptOAuth.IsSignedIn(AppState.Paths);
            bool planReady = ChatGptOAuth.IsPlanReady(AppState.Paths);
            string email = ChatGptOAuth.GetEmail(AppState.Paths);

            if (signedIn && planReady) {
                statusText.Text = string.IsNullOrWhiteSpace(email)
                    ? AiConnectTexts.ChatGptSignedInNoEmail.Now
                    : AiConnectTexts.ChatGptSignedInAs.Format(email);
                statusText.Classes.Set("accent", true);
                statusText.Classes.Set("subtle", false);
            } else if (signedIn) {
                statusText.Text = AiConnectTexts.ChatGptNoPlanScope.Format(string.IsNullOrWhiteSpace(email) ? "ChatGPT" : email);
                statusText.Classes.Set("accent", false);
                statusText.Classes.Set("subtle", false);
            } else {
                statusText.Text = AiConnectTexts.ChatGptNotSignedIn.Now;
                statusText.Classes.Set("accent", false);
                statusText.Classes.Set("subtle", true);
            }

            usageBtn.IsVisible = signedIn;
            signInBtn.IsVisible = !signedIn;
            grantBtn.IsVisible = signedIn && !planReady;
            otherBtn.IsVisible = signedIn;
            signOutBtn.IsVisible = signedIn;
            signedInPanel.IsVisible = signedIn && planReady;

            if (signedIn && planReady)
                modelPicker.SyncProvider(AppSettings.AiChatGpt);
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => {
            loginCts?.Cancel();
            AiConnectionNotice.Changed -= OnNotice;
        };
        return box;
    }

    Control BuildApiKeyConnectionCard(
        Page on,
        ChoiceSetting providerSetting,
        TextSetting modelSetting,
        TextSetting endpointSetting,
        ChoiceSetting effortSetting,
        Func<AiConfig> getConfig,
        Func<bool> isReady,
        bool isDedicatedSubtitle,
        string? heading) {
        var box = Box(true);
        var stack = new StackPanel { Spacing = 10 };
        box.Child = stack;

        if (!string.IsNullOrEmpty(heading))
            stack.Children.Add(Heading(heading));

        var keyBox = new TextBox {
            Classes = { "plain" }, PasswordChar = '•',
            PlaceholderText = AiConnectTexts.ApiKeyHint.Now,
            MinHeight = 32, FontSize = 13.5,
        };
        var keyStatus = Words("", 12.5, subtle: true);
        var endpointPanel = new StackPanel { Spacing = 4 };
        var endpointBox = new TextBox {
            Classes = { "plain" }, MinHeight = 32, FontSize = 13.5,
            PlaceholderText = AiConnectTexts.EndpointHint.Now,
        };
        endpointBox.LostFocus += (_, _) => {
            string text = (endpointBox.Text ?? "").Trim();
            if (text != AppState.Settings.Get(endpointSetting)) {
                AppState.Change(endpointSetting, text);
                AiConnectionNotice.Raise();
            }
        };
        endpointPanel.Children.Add(Words(AiConnectTexts.EndpointLabel.Now, 13, bold: true));
        endpointPanel.Children.Add(endpointBox);

        string CurrentKeyPath() => AppState.Paths?.AiKeyFileFor(AppState.Settings.Get(providerSetting)) ?? "";

        void FlushKeyAndEndpoint() {
            string enteredKey = (keyBox.Text ?? "").Trim();
            if (enteredKey.Length > 0) {
                string keyPath = CurrentKeyPath();
                if (!string.IsNullOrEmpty(keyPath) && AiSecretStore.SaveKey(keyPath, enteredKey)) {
                    keyBox.Text = "";
                    keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaved.Now);
                    keyStatus.Classes.Set("accent", true);
                    keyStatus.Classes.Set("subtle", false);
                    AiConnectionNotice.Raise();
                } else {
                    keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaveFailed.Now);
                    keyStatus.Classes.Set("accent", false);
                    keyStatus.Classes.Set("subtle", true);
                }
            }
            string ep = (endpointBox.Text ?? "").Trim();
            if (ep != AppState.Settings.Get(endpointSetting)) {
                AppState.Change(endpointSetting, ep);
                AiConnectionNotice.Raise();
            }
        }

        var modelPicker = BuildModelPicker(
            modelSetting,
            () => AppState.Settings.Get(providerSetting),
            defaultModelFor: AppSettings.DefaultAiModelFor,
            _ => [],
            FlushKeyAndEndpoint,
            ct => AiClient.ListModelsAsync(getConfig(), ct),
            isReadyForModels: isReady,
            noKeyHint: AiConnectTexts.ModelsAutoLoadHint,
            showDefaultButton: false,
            comboFirst: true);

        var saveBtn = Press(AiConnectTexts.SaveKey.Now, () => {
            string path = CurrentKeyPath();
            string entered = (keyBox.Text ?? "").Trim();
            if (entered.Length == 0) return;
            if (!string.IsNullOrEmpty(path) && AiSecretStore.SaveKey(path, entered)) {
                keyBox.Text = "";
                keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaved.Now);
                keyStatus.Classes.Set("accent", true);
                keyStatus.Classes.Set("subtle", false);
                AiConnectionNotice.Raise();
                if (getConfig().IsReady)
                    modelPicker.FetchModels();
            } else {
                keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaveFailed.Now);
                keyStatus.Classes.Set("accent", false);
                keyStatus.Classes.Set("subtle", true);
            }
        });
        var clearBtn = Press(AiConnectTexts.ClearKey.Now, () => {
            string prov = AppState.Settings.Get(providerSetting);
            AiClient.ClearKey(AppState.Paths, prov);
            keyBox.Text = "";
            keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeyCleared.Now);
            keyStatus.Classes.Set("accent", false);
            keyStatus.Classes.Set("subtle", true);
            modelPicker.ResetFetched();
            AiConnectionNotice.Raise();
        });
        var keyRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { saveBtn, clearBtn } };

        var effortRow = BuildEffortRow(effortSetting, on);

        var testStatus = Words("", 13, subtle: true);
        testStatus.IsVisible = false;
        CancellationTokenSource? testCts = null;
        Button? testBtn = null;
        testBtn = Press(AiConnectTexts.TestConnection.Now, () => {
            FlushKeyAndEndpoint();
            string m = (modelPicker.ModelBox.Text ?? "").Trim();
            if (m != AppState.Settings.Get(modelSetting)) AppState.Change(modelSetting, m);

            testCts?.Cancel();
            testCts = new CancellationTokenSource();
            var ct = testCts.Token;
            var cfg = getConfig();
            testBtn!.IsEnabled = false;
            testStatus.IsVisible = true;
            testStatus.Classes.Set("accent", false);
            testStatus.Classes.Set("subtle", true);
            testStatus.Text = AiConnectTexts.Testing.Now;

            _ = Task.Run(() => AiClient.TestConnectionAsync(cfg, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed || testCts?.Token != ct) return;
                testBtn.IsEnabled = true;
                if (!t.IsCompletedSuccessfully) {
                    string errMsg = t.IsCanceled
                        ? AiConnectTexts.TestCancelled.Now
                        : AiConnectTexts.TestError.Format(t.Exception?.GetBaseException().Message ?? "");
                    testStatus.Text = TextRules.KeepWords(errMsg);
                    testStatus.Classes.Set("accent", false);
                    testStatus.Classes.Set("subtle", true);
                    return;
                }
                var res = t.Result;
                testStatus.Text = TextRules.KeepWords(res.Ok ? AiConnectTexts.TestOk.Now : res.Error);
                testStatus.Classes.Set("accent", res.Ok);
                testStatus.Classes.Set("subtle", !res.Ok);
            }), TaskScheduler.Default);
        });

        // Collapsible single-provider API key guide + collapsible subscription credits info
        var (guideContainer, syncGuide) = BuildSingleProviderGuide(providerSetting);
        var (guideToggle, guideBody) = MakeCollapsible(AiConnectTexts.FoldKeyGuideOpen.Now, AiConnectTexts.FoldKeyGuideClose.Now, guideContainer);
        var creditsContent = Draw(new Card {
            Title = AiConnectTexts.CreditsTitle.Now,
            Lines = [
                AiConnectTexts.CreditsGemini.Now,
                AiConnectTexts.CreditsClaude.Now,
                AiConnectTexts.CreditsPolicyNote.Now,
            ],
        });
        var (creditsToggle, creditsBody) = MakeCollapsible(AiConnectTexts.FoldCreditsOpen.Now, AiConnectTexts.FoldCreditsClose.Now, creditsContent);
        var foldRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { guideToggle, creditsToggle } };

        stack.Children.Add(Words(AiConnectTexts.ApiKeyLabel.Now, 13, bold: true));
        stack.Children.Add(keyBox);
        stack.Children.Add(keyRow);
        stack.Children.Add(keyStatus);
        stack.Children.Add(endpointPanel);
        stack.Children.Add(Words(AiConnectTexts.ModelLabel.Now, 13, bold: true));
        stack.Children.Add(modelPicker.Root);
        stack.Children.Add(effortRow);
        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { testBtn } });
        stack.Children.Add(testStatus);
        if (!isDedicatedSubtitle) {
            stack.Children.Add(foldRow);
            stack.Children.Add(guideBody);
            stack.Children.Add(creditsBody);
        }

        string lastProv = "";
        void Sync() {
            string prov = AppState.Settings.Get(providerSetting);
            box.IsVisible = IsApiKeyProvider(prov);
            if (!box.IsVisible) return;
            bool provChanged = !string.IsNullOrEmpty(lastProv) && lastProv != prov;
            lastProv = prov;
            if (provChanged) {
                keyBox.Text = "";
                if (!string.IsNullOrEmpty(AppState.Settings.Get(modelSetting)))
                    AppState.Change(modelSetting, "");
                testCts?.Cancel();
                testStatus.Text = "";
                testStatus.IsVisible = false;
                if (testBtn != null) testBtn.IsEnabled = true;
            }
            endpointPanel.IsVisible = prov == AppSettings.AiCustom;
            keyBox.PlaceholderText = prov == AppSettings.AiCustom ? AiConnectTexts.ApiKeyOptionalHint.Now : AiConnectTexts.ApiKeyHint.Now;
            bool hasKey = AiClient.HasKey(AppState.Paths, prov);
            clearBtn.IsEnabled = hasKey;
            var presentText = isDedicatedSubtitle ? AiConnectTexts.SubAiKeyReused : AiConnectTexts.KeyPresent;
            if (provChanged || string.IsNullOrEmpty(keyStatus.Text) || keyStatus.Text == presentText.Now || keyStatus.Text == AiConnectTexts.KeyPresent.Now || keyStatus.Text == AiConnectTexts.KeyMissing.Now) {
                keyStatus.Text = TextRules.KeepWords((hasKey ? presentText : AiConnectTexts.KeyMissing).Now);
                keyStatus.Classes.Set("accent", hasKey);
                keyStatus.Classes.Set("subtle", !hasKey);
            }
            string curEp = AppState.Settings.Get(endpointSetting);
            if (!endpointBox.IsFocused && (endpointBox.Text ?? "") != curEp) endpointBox.Text = curEp;
            modelPicker.SyncProvider(prov);
            if (!isDedicatedSubtitle) {
                bool hasGuide = syncGuide(prov);
                guideToggle.IsVisible = hasGuide;
                if (!hasGuide) guideBody.IsVisible = false;
                creditsToggle.IsVisible = prov is AppSettings.AiGemini or AppSettings.AiAnthropic;
                if (!creditsToggle.IsVisible) creditsBody.IsVisible = false;
                foldRow.IsVisible = guideToggle.IsVisible || creditsToggle.IsVisible;
            }
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnNotice;
        return box;
    }

    (Control Panel, Func<string, bool> SyncProvider) BuildSingleProviderGuide(ChoiceSetting providerSetting) {
        var host = new StackPanel();
        var claudeCard = Draw(new Card {
            Title = T("Anthropic (Claude) API 키 발급 (3단계)", "Get an Anthropic (Claude) API key (3 steps)"),
            Steps = [
                T("아래 [[Anthropic 콘솔 열기]]를 눌러 Anthropic 계정으로 로그인해요.", "Click [[Open Anthropic Console]] below and sign in to your Anthropic account."),
                T("[[Create Key]]를 눌러 새 키를 만들고 복사해요.", "Click [[Create Key]] and copy the key."),
                T("위 ‘API 키’ 칸에 붙여 넣고 [[키 저장]] → [[연결 시험]]을 누르면 끝이에요.", "Paste it above and click [[Save key]] → [[Test connection]]."),
            ],
            Buttons = [(T("Anthropic 콘솔 열기", "Open Anthropic Console"), () => _ = Feedback.Open("https://console.anthropic.com/settings/keys"))],
        });
        var openAiCard = Draw(new Card {
            Title = T("OpenAI API 키 발급 (3단계)", "Get an OpenAI API key (3 steps)"),
            Steps = [
                T("아래 [[OpenAI API 키 페이지 열기]]를 눌러 OpenAI 계정으로 로그인해요.", "Click [[Open OpenAI API keys]] below and sign in to your OpenAI account."),
                T("[[Create new secret key]]를 눌러 새 키를 만들고 복사해요(창을 닫으면 다시 안 보여요).", "Click [[Create new secret key]] and copy the key right away (it is shown only once)."),
                T("위 ‘API 키’ 칸에 붙여 넣고 [[키 저장]] → [[연결 시험]]을 누르면 끝이에요. (※ ChatGPT 웹 구독은 1단계의 [ChatGPT 구독 로그인]을 쓰세요.)", "Paste it above and click [[Save key]] → [[Test connection]]. (Note: For ChatGPT web plans, use [Sign in with ChatGPT] in Step 1.)"),
            ],
            Buttons = [(T("OpenAI API 키 페이지 열기", "Open OpenAI API keys"), () => _ = Feedback.Open("https://platform.openai.com/api-keys"))],
        });
        var geminiCard = Draw(new Card {
            Title = T("Google Gemini API 키 발급 (3단계)", "Get a Google Gemini API key (3 steps)"),
            Steps = [
                T("아래 [[Google AI Studio 열기]]를 눌러 Google 계정으로 로그인해요.", "Click [[Open Google AI Studio]] below and sign in with your Google account."),
                T("화면의 [[API 키 만들기]] (Create API key)를 눌러 새 키를 만들어요.", "Click [[Create API key]] to generate a new key."),
                T("만들어진 키를 복사해 위 ‘API 키’ 칸에 붙여 넣고 [[키 저장]] → [[연결 시험]]을 누르면 끝이에요.", "Copy the key, paste it into the API key box above, and click [[Save key]] → [[Test connection]]."),
            ],
            Buttons = [(T("Google AI Studio 열기", "Open Google AI Studio"), () => _ = Feedback.Open("https://aistudio.google.com/apikey"))],
        });
        var deepSeekCard = Draw(new Card {
            Title = T("DeepSeek 연결과 잔액 확인", "Connect DeepSeek and check credit"),
            Steps = [
                T("[[DeepSeek 플랫폼 열기]]에서 가입하거나 로그인하세요. API 잔액이 부족하면 Top up에서 충전할 금액을 확인하세요.", "Use [[Open DeepSeek Platform]] to sign up or sign in. If API credit is low, review the amount under Top up."),
                T("API keys에서 키를 만들고 복사하세요. 앱으로 돌아와 ‘API 키’ 칸에 붙여 넣고 [[키 저장]]을 누르세요.", "Create and copy a key under API keys. Return here, paste it into the API key field and click [[Save key]]."),
                T("[[연결 시험]]은 짧은 글을 보내므로 요금이 들 수 있습니다. 401이 뜨면 키를, 402가 뜨면 잔액을 확인하세요.", "[[Test connection]] sends a short message and may incur a charge. For 401 check the key. For 402 check the balance."),
            ],
            Buttons = [(T("DeepSeek 플랫폼 열기", "Open DeepSeek Platform"), () => _ = Feedback.Open("https://platform.deepseek.com/api_keys"))],
        });
        var grokCard = Draw(new Card {
            Title = T("Grok (xAI) API 키 발급 (3단계)", "Get a Grok (xAI) API key (3 steps)"),
            Steps = [
                T("아래 [[xAI 콘솔 열기]]를 눌러 로그인해요.", "Click [[Open xAI Console]] below and sign in."),
                T("API Keys 메뉴에서 새 API 키를 만들고 복사해요.", "Create a new API key under API Keys and copy it."),
                T("위 ‘API 키’ 칸에 붙여 넣고 [[키 저장]] → [[연결 시험]]을 누르면 끝이에요.", "Paste the key into the API key box above and click [[Save key]] → [[Test connection]]."),
            ],
            Buttons = [(T("xAI 콘솔 열기", "Open xAI Console"), () => _ = Feedback.Open("https://console.x.ai"))],
        });
        var openRouterCard = Draw(new Card {
            Title = T("OpenRouter API 키 발급 (3단계)", "Get an OpenRouter API key (3 steps)"),
            Steps = [
                T("아래 [[OpenRouter 키 페이지 열기]]를 눌러 로그인해요.", "Click [[Open OpenRouter Keys]] below and sign in."),
                T("[[Create Key]]를 눌러 새 키를 만들고 복사해요.", "Click [[Create Key]] and copy the key."),
                T("위 ‘API 키’ 칸에 붙여 넣고 [[키 저장]] → [[연결 시험]]을 누르면 끝이에요.", "Paste the key into the API key box above and click [[Save key]] → [[Test connection]]."),
            ],
            Buttons = [(T("OpenRouter 키 페이지 열기", "Open OpenRouter Keys"), () => _ = Feedback.Open("https://openrouter.ai/keys"))],
        });

        host.Children.Add(claudeCard);
        host.Children.Add(openAiCard);
        host.Children.Add(geminiCard);
        host.Children.Add(deepSeekCard);
        host.Children.Add(grokCard);
        host.Children.Add(openRouterCard);

        bool Sync(string prov) {
            claudeCard.IsVisible = prov == AppSettings.AiAnthropic;
            openAiCard.IsVisible = prov == AppSettings.AiOpenAi;
            geminiCard.IsVisible = prov == AppSettings.AiGemini;
            deepSeekCard.IsVisible = prov == AppSettings.AiDeepSeek;
            grokCard.IsVisible = prov == AppSettings.AiGrok;
            openRouterCard.IsVisible = prov == AppSettings.AiOpenRouter;
            return claudeCard.IsVisible || openAiCard.IsVisible || geminiCard.IsVisible
                || deepSeekCard.IsVisible || grokCard.IsVisible || openRouterCard.IsVisible;
        }
        Sync(AppState.Settings.Get(providerSetting));
        return (host, Sync);
    }

    // ───────── Subtitle Translation AI (Staged 1 -> 2 -> 3) ─────────

    // ───────── What one press of [Generate subtitles] does ─────────

    Control SubtitleMakeSectionCard(Page on) {
        var root = new StackPanel { Spacing = 10, Tag = AppSettings.SubAfterMake.Key };
        var sttLang = Of(AppSettings.SttLanguage, T("영상에서 말하는 언어", "Spoken language"), 3,
            T("영상 속 언어를 자동으로 알아맞혀요.", "Automatically detects the spoken language."),
            T("한국어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Korean speech."),
            T("영어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for English speech."),
            T("일본어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Japanese speech."),
            T("중국어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Chinese speech."));
        sttLang.Gist = T("대부분은 ‘자동 감지’로 충분해요. 언어가 섞여 있거나 오인식이 잦으면 직접 골라 주세요.", "Auto detect works for most videos; pick a language if speech is misdetected.");
        root.Children.Add(DrawSetting(sttLang, on));
        var services = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        var speech = Press("", () => Go("ai.stt", AppSettings.SttProvider.Key));
        var translate = Press("", () => Go("ai.subtitle", AppSettings.SubAiProvider.Key));
        services.Children.Add(speech);
        services.Children.Add(translate);
        void Services() {
            var set = AppState.Settings;
            var provider = set.Get(AppSettings.SttProvider);
            speech.Content = T("음성 인식 · ", "Speech · ") + (provider == AppSettings.SttOff ? T("선택하기", "Choose") :
                AlbumPlayer.App.Viewer.SubtitleGenDialog.Providers.First(p => p.Id == provider).Label.Now);
            var ai = set.Get(AppSettings.SubAiProvider);
            bool general = ai == AppSettings.SubAiNone;
            if (general) ai = set.Get(AppSettings.AiProvider);
            string model = set.Get(general ? AppSettings.AiModel : AppSettings.SubAiModel);
            if (string.IsNullOrWhiteSpace(model)) model = AppSettings.DefaultAiModelFor(ai);
            string version = AiConnectTexts.ModelVersion(ai, model);
            translate.Content = T("번역 모델 · ", "Translator · ") + (ai == AppSettings.AiOff ? T("선택하기", "Choose") :
                version.Length > 0 ? version[(version.IndexOf(':') + 1)..].Trim() : model.Length == 0 ? AiClient.ProviderShortName(ai) : model);
        }
        Services();
        on.Updates.Add(Services);
        root.Children.Add(services);
        var start = Of(AppSettings.SubStart, AppSettings.SubStart.Title.Now, 2,
            T("지금 보는 부분을 먼저 만들고 영상 끝까지 간 뒤 앞부분도 채워요.", "Start where you are watching, then fill in the beginning after reaching the end."),
            T("영상 앞부분부터 차례로 만들어요.", "Make subtitles in order from the start."));
        start.Gist = AppSettings.SubStart.Description!.Now;
        root.Children.Add(DrawSetting(start, on));

        var after = Of(AppSettings.SubAfterMake, AppSettings.SubAfterMake.Title.Now, 2,
            T("앱 화면이 한국어면 한국어로, 다른 언어면 영어로 번역해요.", "Korean when the app is in Korean, English otherwise."),
            T("어떤 영상이든 한국어 자막으로 만들어요.", "Korean subtitles for any video."),
            T("어떤 영상이든 영어 자막으로 만들어요.", "English subtitles for any video."),
            T("영상에서 말하는 언어 그대로 자막만 만들어요.", "Subtitles in the language spoken, as they are."));
        after.Gist = T("영상의 말이 이미 그 언어면 번역하지 않아요. 이번에만 다르게 하려면 [자막 옵션 선택…]을 눌러요.", "Nothing is translated when the video is already in that language. To do it differently just once, press [Subtitle options…].");
        root.Children.Add(DrawSetting(after, on));

        var keep = OnOff(AppSettings.SubKeepOriginal, AppSettings.SubKeepOriginal.Title.Now,
            T("‘영상이름.srt’(번역) 옆에 ‘영상이름 (jap).srt’처럼 원문도 남겨요.", "Keeps the original, such as ‘video name (jap).srt’, beside ‘video name.srt’ (the translation)."),
            T("번역이 끝나면 ‘영상이름.srt’ 하나만 남아요. 번역을 다 하지 못했으면 원문도 남겨요.", "Only ‘video name.srt’ is left once the translation is done. If it could not be finished, the original is kept too."));
        keep.Gist = T("직접 넣은 ‘영상이름.srt’가 있으면 덮어쓰지 않고 ‘영상이름 (kor).srt’로 따로 저장해요.", "If ‘video name.srt’ is a file of your own, it is never overwritten: the new one is saved as ‘video name (kor).srt’.");
        var more = new StackPanel { Spacing = 8 };
        more.Children.Add(DrawSetting(keep, on));

        var review = OnOff(AppSettings.SubReview, AppSettings.SubReview.Title.Now,
            T("끝까지 번역한 뒤 인물과 호칭, 말투를 확인하고 오역이나 끊긴 문장이 있으면 고칩니다.", "After translation, check names, forms of address and tone and fix mistranslations or broken sentences."),
            T("초벌 번역까지 저장하고 마칩니다.", "Finish after saving the draft."));
        review.Gist = AppSettings.SubReview.Description!.Now;
        more.Children.Add(DrawSetting(review, on));
        var mode = Of(AppSettings.SubPieceMode, AppSettings.SubPieceMode.Title.Now, 3,
            T("재생과 번역 속도에 맞춰 길이를 정합니다.", "Adjust clip length to playback and translation speed."),
            T("처음에는 짧게 듣고 자막이 충분히 앞서면 더 길게 듣습니다.", "Start short and increase the clip length when subtitles are ahead."),
            T("아래에서 정한 분량대로 듣습니다.", "Use the minute values below."));
        mode.Gist = AppSettings.SubPieceMode.Description!.Now;
        var opening = Number(AppSettings.SubOpeningSeconds, AppSettings.SubOpeningSeconds.Title.Now, [5, 10, 15, 30], 4, AppSettings.SubOpeningSeconds.Unit!.Now, Seconds);
        opening.Gist = AppSettings.SubOpeningSeconds.Description!.Now;
        var first = Number(AppSettings.SttFirstPieceMinutes, AppSettings.SttFirstPieceMinutes.Title.Now, [5, 10, 15, 20], 4, AppSettings.SttFirstPieceMinutes.Unit!.Now, v => L.PF("{0}분", "{0} min", Plain(v)));
        first.Gist = AppSettings.SttFirstPieceMinutes.Description!.Now;
        var next = Number(AppSettings.SttPieceMinutes, AppSettings.SttPieceMinutes.Title.Now, [10, 15, 20, 30], 4, AppSettings.SttPieceMinutes.Unit!.Now, v => L.PF("{0}분", "{0} min", Plain(v)));
        next.Gist = AppSettings.SttPieceMinutes.Description!.Now;
        var many = Number(AppSettings.SubAtOnce, AppSettings.SubAtOnce.Title.Now, [1, 2, 3, 5], 4, AppSettings.SubAtOnce.Unit!.Now, v => L.PF("{0}편", "{0}", Plain(v)));
        many.Gist = AppSettings.SubAtOnce.Description!.Now;
        more.Children.Add(DrawSetting(mode, on));
        var automatic = DrawSetting(opening, on);
        var manual = new StackPanel { Spacing = 8, Children = { DrawSetting(first, on), DrawSetting(next, on) } };
        more.Children.Add(automatic);
        more.Children.Add(manual);
        void ShowLengths() {
            automatic.IsVisible = AppState.Settings.AdaptiveSubtitles;
            manual.IsVisible = !automatic.IsVisible;
        }
        ShowLengths();
        on.Updates.Add(ShowLengths);
        more.Children.Add(DrawSetting(many, on));
        var (toggle, body) = MakeCollapsible(AiConnectTexts.MakeFoldOpen.Now, AiConnectTexts.MakeFoldClose.Now, more, keep, review, mode, opening, first, next, many);
        root.Children.Add(new StackPanel { Spacing = 2, Children = { new WrapPanel { Children = { toggle } }, body } });
        root.Children.Add(AiHelp.Guide(() => AiHelp.Topic.Both));
        return root;
    }

    Control SubtitleAiSectionCard(Page on) {
        var root = new StackPanel { Spacing = 10, Tag = AppSettings.SubAiProvider.Key };
        root.Children.Add(AiHelp.Guide(() => AiHelp.Topic.Translate));
        // Step 1: which AI translates subtitles. None is chosen at first (not "the same as the general AI": a translation AI
        // such as DeepSeek is rarely the one used for questions); until one is, a connected general AI translates and says so.
        var step1Box = Box(false);
        var step1Stack = new StackPanel { Spacing = 8 };
        step1Box.Child = step1Stack;
        step1Stack.Children.Add(Heading(AiConnectTexts.SubStep1Title.Now));
        step1Stack.Children.Add(Words(
            T("기본 AI(질문·요약)와 따로, 자막 번역에만 쓸 AI를 골라요. 번역에는 DeepSeek처럼 값이 싼 AI를 많이 써요.",
              "Choose the AI used only for subtitle translation, apart from the general AI (questions and summaries). Low-cost AIs such as DeepSeek are often used for translation."),
            13, subtle: true));
        step1Stack.Children.Add(Words(
            T("자막 탐색기 상단 [AI 번역·다듬기]에서 실행해요.",
              "Run this from [AI translate/polish] in the Subtitle Explorer toolbar."),
            12.5, subtle: true));

        var subCompanyRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var subCompanyBtns = new List<(string Id, Button Btn)>();
        foreach (var (id, label) in SubDedicatedChips.Append((AppSettings.SubAiNone, AiConnectTexts.SubNotChosen))) {
            string chosen = id;
            var chip = MakeChipButton(label.Now, () => {
                if (AppState.Settings.Get(AppSettings.SubAiProvider) != chosen) {
                    AppState.Change(AppSettings.SubAiProvider, chosen);
                    AiConnectionNotice.Raise();
                }
            });
            subCompanyBtns.Add((id, chip));
            subCompanyRow.Children.Add(chip);
        }
        step1Stack.Children.Add(subCompanyRow);
        var noneLine = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0) };
        step1Stack.Children.Add(noneLine);
        root.Children.Add(step1Box);

        // Step 2: connecting the chosen AI (key, model, test). Shown once one is chosen.
        var step2Panel = new StackPanel { Spacing = 10 };
        var step2Heading = Box(false);
        step2Heading.Child = Heading(AiConnectTexts.SubStep2Title.Now);
        step2Panel.Children.Add(step2Heading);

        var subChatGptCard = BuildChatGptCard(
            on,
            modelSetting: AppSettings.SubAiModel,
            effortSetting: AppSettings.SubAiEffort,
            getConfig: () => AiClient.SubtitleConfig(AppState.Settings, AppState.Paths),
            isVisibleProvider: () => AppState.Settings.Get(AppSettings.SubAiProvider) == AppSettings.AiChatGpt,
            heading: null);
        var subApiCard = BuildApiKeyConnectionCard(
            on,
            providerSetting: AppSettings.SubAiProvider,
            modelSetting: AppSettings.SubAiModel,
            endpointSetting: AppSettings.SubAiEndpoint,
            effortSetting: AppSettings.SubAiEffort,
            getConfig: () => AiClient.SubtitleConfig(AppState.Settings, AppState.Paths),
            isReady: () => AiClient.IsSubtitleReady(AppState.Settings, AppState.Paths),
            isDedicatedSubtitle: true,
            heading: null);
        step2Panel.Children.Add(subChatGptCard);
        step2Panel.Children.Add(subApiCard);
        root.Children.Add(step2Panel);

        // Step 3: Collapsible translation details (shown ONLY when general AI OR dedicated subtitle AI is enabled)
        var subPreScan = OnOff(AppSettings.SubPreScan, AiConnectTexts.SubPreScanTitle.Now,
            T("원문에서 인물 이름과 호칭, 말투를 미리 살펴봅니다.", "Check names, forms of address and tone in the original first."),
            T("전체 훑기 없이 바로 첫 묶음부터 번역해요. 시작이 조금 더 빠르지만 긴 영상에서 호칭·말투가 흔들릴 수 있어요.", "Starts translating from the first batch right away. Starts sooner, though names and tone may drift across long videos."));
        subPreScan.Gist = AiConnectTexts.SubPreScanTip.Now;

        var subChunk = Number(AppSettings.SubChunkLines, AppSettings.SubChunkLines.Title.Now,
            [40, 80, 120, 160], 4, AppSettings.SubChunkLines.Unit!.Now,
            v => L.PF("{0}줄", "{0} lines", Plain(v)));
        subChunk.Gist = AppSettings.SubChunkLines.Description!.Now;

        var step3Content = new StackPanel { Spacing = 8 };
        step3Content.Children.Add(DrawSetting(subPreScan, on));
        step3Content.Children.Add(DrawSetting(subChunk, on));
        var (step3Toggle, step3Body) = MakeCollapsible(AiConnectTexts.SubStep3FoldOpen.Now, AiConnectTexts.SubStep3FoldClose.Now, step3Content, subPreScan, subChunk);
        var step3Host = new StackPanel { Spacing = 2, Children = { new WrapPanel { Children = { step3Toggle } }, step3Body } };
        root.Children.Add(step3Host);

        void Sync() {
            string generalProv = AppState.Settings.Get(AppSettings.AiProvider);
            string subProv = AppState.Settings.Get(AppSettings.SubAiProvider);
            bool isDedicated = subProv != AppSettings.SubAiNone && subProv != AppSettings.AiOff;

            step2Panel.IsVisible = isDedicated;
            foreach (var (id, b) in subCompanyBtns)
                b.Classes.Set("chosen", id == subProv);
            // Not chosen: one line says what happens (the general AI translates instead, or nothing can until one is connected).
            noneLine.IsVisible = !isDedicated;
            noneLine.Text = !isDedicated
                ? AiClient.SubtitleUsesGeneral(AppState.Settings, AppState.Paths) ? AiClient.SubtitleAiLine(AppState.Settings, AppState.Paths) : AiConnectTexts.SubNoneYet.Now
                : "";

            bool anyEnabled = generalProv != AppSettings.AiOff || isDedicated;
            step3Host.IsVisible = anyEnabled;
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnNotice;
        return root;
    }

    // ───────── Subtitle Speech-to-Text (STT) (Staged 1 -> 2 -> 3 -> 4) ─────────

    Control SttSectionCard(Page on) {
        var root = new StackPanel { Spacing = 10, Tag = AppSettings.SttProvider.Key };
        root.Children.Add(AiHelp.Guide(() => AiHelp.Topic.Speech));

        // Step 1: Off / Deepgram / Groq / OpenAI / Custom
        var step1Box = Box(false);
        var step1Stack = new StackPanel { Spacing = 8 };
        step1Box.Child = step1Stack;
        step1Stack.Children.Add(Heading(AiConnectTexts.SttStep1Title.Now));
        step1Stack.Children.Add(Words(
            T("처음에는 음성 인식이 꺼져 있어요. 원문 자막이 있다면 음성 인식 없이 번역만 선택할 수 있어요.",
              "Speech recognition starts off. If you have the original subtitles, you can translate them without transcription."),
            13, subtle: true));
        step1Stack.Children.Add(Words(
            T("어디서 쓰나요? 영상을 열고 화면 오른쪽 클릭 → [자막] → [자막 만들기 (AI)] 또는 자막 탐색기의 [영상에서 자막 만들기 (AI)]를 누르세요. 묻는 창 없이 바로 시작해요.",
              "Where to use it? Open a video and right-click → [Subtitles] → [Generate subtitles (AI)], or press [Generate subtitles from video (AI)] in the Subtitle Explorer. It starts at once, without a window that asks."),
            12.5, subtle: true));

        var sttRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var sttBtns = new List<(string Id, Button Btn)>();
        foreach (var (id, label) in SttModeChips) {
            string chosen = id;
            var chip = MakeChipButton(label.Now, () => {
                if (AppState.Settings.Get(AppSettings.SttProvider) != chosen) {
                    // One setting holds the model for whichever provider is chosen: a new provider starts from its own
                    // default, not from a name of the one before (Groq's whisper-large-v3 is not a Deepgram model).
                    if (AppState.Settings.Get(AppSettings.SttModel).Length > 0) AppState.Change(AppSettings.SttModel, "");
                    AppState.Change(AppSettings.SttProvider, chosen);
                    AiConnectionNotice.Raise();
                }
            }, prominent: id == AppSettings.SttOff);
            sttBtns.Add((id, chip));
            sttRow.Children.Add(chip);
        }
        step1Stack.Children.Add(sttRow);
        root.Children.Add(step1Box);

        // Steps 2–4 container (completely hidden when SttOff!)
        var activePanel = new StackPanel { Spacing = 10 };

        // Step 2: Key, Model, Endpoint, Collapsible Guide
        activePanel.Children.Add(SttConnectionCard(on));

        // Step 3: Spoken language hint
        var sttLang = Of(AppSettings.SttLanguage, AiConnectTexts.SttStep3Title.Now, 3,
            T("영상 속 언어를 자동으로 알아맞혀요.", "Automatically detects the spoken language."),
            T("한국어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Korean speech."),
            T("영어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for English speech."),
            T("일본어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Japanese speech."),
            T("중국어 영상일 때 인식 정확도를 높여요.", "Improves accuracy for Chinese speech."));
        sttLang.Gist = T("대부분은 ‘자동 감지’로 충분해요. 언어가 섞여 있거나 오인식이 잦으면 직접 골라 주세요.", "Auto detect works for most videos; pick a language if speech is misdetected.");
        activePanel.Children.Add(DrawSetting(sttLang, on));

        // Step 4: Collapsible line splitting details
        var maxChars = Number(AppSettings.SttMaxChars, T("자막 한 줄 최대 글자 수", "Max characters per subtitle cue"),
            [20, 30, 35, 45], 4, AppSettings.SttMaxChars.Unit!.Now,
            v => L.PF("{0}자", "{0} chars", Plain(v)));
        maxChars.Gist = AppSettings.SttMaxChars.Description!.Now;

        var maxSec = Number(AppSettings.SttMaxSeconds, T("자막 한 줄 최대 표시 시간", "Max duration per subtitle cue"),
            [3, 4.5, 6, 8], 4, AppSettings.SttMaxSeconds.Unit!.Now, Seconds);
        maxSec.Gist = AppSettings.SttMaxSeconds.Description!.Now;

        var pauseSec = Number(AppSettings.SttPauseSeconds, T("숨 틈(말 멈춤) 기준 시간", "Pause threshold between words"),
            [0.3, 0.45, 0.7, 1.0], 4, AppSettings.SttPauseSeconds.Unit!.Now, Seconds);
        pauseSec.Gist = AppSettings.SttPauseSeconds.Description!.Now;

        var step4Content = new StackPanel { Spacing = 8 };
        step4Content.Children.Add(DrawSetting(maxChars, on));
        step4Content.Children.Add(DrawSetting(maxSec, on));
        step4Content.Children.Add(DrawSetting(pauseSec, on));
        var (step4Toggle, step4Body) = MakeCollapsible(AiConnectTexts.SttStep4FoldOpen.Now, AiConnectTexts.SttStep4FoldClose.Now, step4Content, maxChars, maxSec, pauseSec);
        activePanel.Children.Add(new StackPanel { Spacing = 2, Children = { new WrapPanel { Children = { step4Toggle } }, step4Body } });

        root.Children.Add(activePanel);

        void Sync() {
            string prov = AppState.Settings.Get(AppSettings.SttProvider);
            foreach (var (id, b) in sttBtns)
                b.Classes.Set("chosen", id == prov);
            activePanel.IsVisible = prov != AppSettings.SttOff;
        }
        Sync();
        on.Updates.Add(Sync);
        void OnNotice() => Dispatcher.UIThread.Post(() => { if (!closed) Sync(); });
        AiConnectionNotice.Changed += OnNotice;
        Closed += (_, _) => AiConnectionNotice.Changed -= OnNotice;
        return root;
    }

    Control SttConnectionCard(Page on) {
        var box = Box(true);
        var stack = new StackPanel { Spacing = 10 };
        box.Child = stack;

        stack.Children.Add(Heading(AiConnectTexts.SttStep2Title.Now));

        var keyBox = new TextBox {
            Classes = { "plain" }, PasswordChar = '•',
            PlaceholderText = AiConnectTexts.SttKeyHint.Now,
            MinHeight = 32, FontSize = 13.5,
        };
        var keyStatus = Words("", 12.5, subtle: true);
        var endpointPanel = new StackPanel { Spacing = 4 };
        var endpointBox = new TextBox {
            Classes = { "plain" }, MinHeight = 32, FontSize = 13.5,
            PlaceholderText = AiConnectTexts.SttEndpointHint.Now,
        };
        endpointBox.LostFocus += (_, _) => {
            string text = (endpointBox.Text ?? "").Trim();
            if (text != AppState.Settings.Get(AppSettings.SttEndpoint)) {
                AppState.Change(AppSettings.SttEndpoint, text);
                AiConnectionNotice.Raise();
            }
        };
        endpointPanel.Children.Add(Words(AiConnectTexts.SttEndpointLabel.Now, 13, bold: true));
        endpointPanel.Children.Add(endpointBox);

        string CurrentSttKeyPath() => AppState.Paths?.SttKeyFileFor(AppState.Settings.Get(AppSettings.SttProvider)) ?? "";

        void FlushKeyAndEndpoint() {
            string enteredKey = (keyBox.Text ?? "").Trim();
            if (enteredKey.Length > 0) {
                string keyPath = CurrentSttKeyPath();
                if (!string.IsNullOrEmpty(keyPath) && AiSecretStore.SaveKey(keyPath, enteredKey)) {
                    keyBox.Text = "";
                    keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaved.Now);
                    keyStatus.Classes.Set("accent", true);
                    keyStatus.Classes.Set("subtle", false);
                    AiConnectionNotice.Raise();
                } else {
                    keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaveFailed.Now);
                    keyStatus.Classes.Set("accent", false);
                    keyStatus.Classes.Set("subtle", true);
                }
            }
            string ep = (endpointBox.Text ?? "").Trim();
            if (ep != AppState.Settings.Get(AppSettings.SttEndpoint)) {
                AppState.Change(AppSettings.SttEndpoint, ep);
                AiConnectionNotice.Raise();
            }
        }

        // One list (the provider's own, read with the key), [Refresh] and [Type it], as for the chat AI. A kept name the list
        // has not got is changed to the provider's default when the list comes.
        var modelPicker = BuildModelPicker(
            AppSettings.SttModel,
            () => AppState.Settings.Get(AppSettings.SttProvider),
            AppSettings.DefaultSttModelFor,
            _ => [],
            FlushKeyAndEndpoint,
            ct => SttClient.ListModelsAsync(SttClient.CurrentConfig(AppState.Settings, AppState.Paths), ct),
            isReadyForModels: () => SttClient.CurrentConfig(AppState.Settings, AppState.Paths).IsReady,
            noKeyHint: AiConnectTexts.ModelsAutoLoadHint,
            showDefaultButton: false,
            comboFirst: true,
            replaceUnknownModel: true);

        var saveBtn = Press(AiConnectTexts.SaveKey.Now, () => {
            string path = CurrentSttKeyPath();
            string entered = (keyBox.Text ?? "").Trim();
            if (entered.Length == 0) return;
            if (!string.IsNullOrEmpty(path) && AiSecretStore.SaveKey(path, entered)) {
                keyBox.Text = "";
                keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaved.Now);
                keyStatus.Classes.Set("accent", true);
                keyStatus.Classes.Set("subtle", false);
                AiConnectionNotice.Raise();
                if (SttClient.CurrentConfig(AppState.Settings, AppState.Paths).IsReady)
                    modelPicker.FetchModels();
            } else {
                keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeySaveFailed.Now);
                keyStatus.Classes.Set("accent", false);
                keyStatus.Classes.Set("subtle", true);
            }
        });
        var clearBtn = Press(AiConnectTexts.ClearKey.Now, () => {
            string path = CurrentSttKeyPath();
            AiSecretStore.ClearKey(path);
            keyBox.Text = "";
            keyStatus.Text = TextRules.KeepWords(AiConnectTexts.KeyCleared.Now);
            keyStatus.Classes.Set("accent", false);
            keyStatus.Classes.Set("subtle", true);
            modelPicker.ResetFetched();
            AiConnectionNotice.Raise();
        });
        var keyRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { saveBtn, clearBtn } };

        // Collapsible STT provider guide (Deepgram or Groq)
        var guideHost = new StackPanel();
        var deepgramCard = Draw(new Card {
            Title = AiConnectTexts.SttDeepgramGuideTitle.Now,
            Lines = [
                AiConnectTexts.SttDeepgramGuideLine1.Now,
                AiConnectTexts.SttDeepgramGuideLine2.Now,
                AiConnectTexts.SttGuideLine3.Now,
            ],
            Steps = [
                AiConnectTexts.SttDeepgramStep1.Now,
                AiConnectTexts.SttDeepgramStep2.Now,
                AiConnectTexts.SttDeepgramStep3.Now,
            ],
            Buttons = [(AiConnectTexts.SttOpenDeepgram.Now, () => _ = Feedback.Open("https://console.deepgram.com"))],
        });
        var groqCard = Draw(new Card {
            Title = AiConnectTexts.SttGuideTitle.Now,
            Lines = [
                AiConnectTexts.SttGuideLine1.Now,
                AiConnectTexts.SttGuideLine2.Now,
                AiConnectTexts.SttGuideLine3.Now,
            ],
            Steps = [
                AiConnectTexts.SttStep1.Now,
                AiConnectTexts.SttStep2.Now,
                AiConnectTexts.SttStep3.Now,
                AiConnectTexts.SttStep4.Now,
            ],
            Buttons = [(AiConnectTexts.SttOpenGroq.Now, () => _ = Feedback.Open("https://console.groq.com/keys"))],
        });
        guideHost.Children.Add(deepgramCard);
        guideHost.Children.Add(groqCard);
        var (sttGuideToggle, sttGuideBody) = MakeCollapsible(AiConnectTexts.FoldSttGuideOpen.Now, AiConnectTexts.FoldSttGuideClose.Now, guideHost);

        stack.Children.Add(Words(AiConnectTexts.SttKeyLabel.Now, 13, bold: true));
        stack.Children.Add(keyBox);
        stack.Children.Add(keyRow);
        stack.Children.Add(keyStatus);
        stack.Children.Add(endpointPanel);
        stack.Children.Add(Words(AiConnectTexts.ModelLabel.Now, 13, bold: true));
        stack.Children.Add(modelPicker.Root);
        stack.Children.Add(new WrapPanel { Children = { sttGuideToggle } });
        stack.Children.Add(sttGuideBody);

        string lastProv = "";
        void Sync() {
            string prov = AppState.Settings.Get(AppSettings.SttProvider);
            box.IsVisible = prov != AppSettings.SttOff;
            if (!box.IsVisible) return;
            bool provChanged = !string.IsNullOrEmpty(lastProv) && lastProv != prov;
            lastProv = prov;
            if (provChanged) keyBox.Text = "";
            endpointPanel.IsVisible = prov == AppSettings.SttCustom;
            keyBox.PlaceholderText = prov switch {
                AppSettings.SttCustom => AiConnectTexts.ApiKeyOptionalHint.Now,
                AppSettings.SttDeepgram => AiConnectTexts.SttDeepgramKeyHint.Now,
                _ => AiConnectTexts.SttKeyHint.Now,
            };
            bool hasKey = AiSecretStore.HasKey(AppState.Paths?.SttKeyFileFor(prov));
            clearBtn.IsEnabled = hasKey;
            if (provChanged || string.IsNullOrEmpty(keyStatus.Text) || keyStatus.Text == AiConnectTexts.KeyPresent.Now || keyStatus.Text == AiConnectTexts.KeyMissing.Now) {
                keyStatus.Text = (hasKey ? AiConnectTexts.KeyPresent : AiConnectTexts.KeyMissing).Now;
                keyStatus.Classes.Set("accent", hasKey);
                keyStatus.Classes.Set("subtle", !hasKey);
            }
            string curEp = AppState.Settings.Get(AppSettings.SttEndpoint);
            if (!endpointBox.IsFocused && (endpointBox.Text ?? "") != curEp) endpointBox.Text = curEp;
            modelPicker.SyncProvider(prov);

            bool showDg = prov == AppSettings.SttDeepgram;
            bool showGroq = prov == AppSettings.SttGroq;
            deepgramCard.IsVisible = showDg;
            groqCard.IsVisible = showGroq;
            bool hasGuide = showDg || showGroq;
            sttGuideToggle.IsVisible = hasGuide;
            if (!hasGuide) sttGuideBody.IsVisible = false;
        }
        Sync();
        on.Updates.Add(Sync);
        return box;
    }

    // ───────── Reusable Model Picker ─────────

    sealed class ModelPickerSection {
        public required StackPanel Root { get; init; }
        public required TextBox ModelBox { get; init; }
        public required Action<string> SyncProvider { get; init; }
        public required Action SyncSelection { get; init; }
        public required Action FetchModels { get; init; }
        public required Action ResetFetched { get; init; }
    }

    ModelPickerSection BuildModelPicker(
        TextSetting modelSetting,
        Func<string> getProvider,
        Func<string, string>? defaultModelFor,
        Func<string, (string Id, bool Recommended)[]> presetsFor,
        Action flushInputsBeforeFetch,
        Func<CancellationToken, Task<AiModelsResult>> listModelsAsync,
        Func<bool>? isReadyForModels = null,
        LocalText? noKeyHint = null,
        bool showDefaultButton = false,
        LocalText? loadButtonLabel = null,
        bool comboFirst = false,
        bool replaceUnknownModel = false) {
        var root = new StackPanel { Spacing = 8 };

        var chipsPanel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var chipButtons = new List<(string Id, Button Btn)>();

        var modelBox = new TextBox { Classes = { "plain" }, MinHeight = 32, FontSize = 13.5 };
        var fetchedModels = new List<string>();
        bool quietCombo = false;
        bool manualExpanded = false;
        bool fetchFailed = false;
        bool autoFetchedForCurrentProv = false;

        var modelCombo = new ComboBox {
            Classes = { "quiet" },
            MinHeight = 32,
            FontSize = 13.5,
            Padding = new Thickness(9, 3, 6, 3),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            PlaceholderText = AiConnectTexts.ModelPickHint.Now,
            IsVisible = comboFirst,
        };
        AutomationProperties.SetName(modelCombo, AiConnectTexts.ModelPickHint.Now);

        Control? modelInputControl = null;
        Button? manualToggleBtn = null;
        DockPanel? comboRow = null;
        if (showDefaultButton) {
            var modelDefaultBtn = Press(AiConnectTexts.UseDefault.Now, () => {
                modelBox.Text = "";
                AppState.Change(modelSetting, "");
                UpdateHighlights();
            });
            var modelRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(modelDefaultBtn, Dock.Right);
            modelDefaultBtn.Margin = new Thickness(8, 0, 0, 0);
            modelRow.Children.Add(modelDefaultBtn);
            modelRow.Children.Add(modelBox);
            modelInputControl = modelRow;
        } else {
            modelInputControl = modelBox;
        }

        var fetchStatus = Words("", 12.5, subtle: true);
        fetchStatus.IsVisible = false;

        CancellationTokenSource? fetchCts = null;
        Button? loadBtn = null;

        void UpdateComboFirstVisibility() {
            if (!comboFirst) return;
            string prov = getProvider();
            bool isCustom = prov == AppSettings.AiCustom;
            bool isChatGpt = prov == AppSettings.AiChatGpt;
            bool ready = isReadyForModels == null || isReadyForModels();
            bool showManual = isCustom || fetchFailed || manualExpanded;
            if (modelInputControl != null) modelInputControl.IsVisible = showManual;
            if (manualToggleBtn != null) {
                manualToggleBtn.IsVisible = !isCustom && !fetchFailed;
                manualToggleBtn.Content = manualExpanded ? AiConnectTexts.HideManualInput.Now : AiConnectTexts.ManualModelInput.Now;
            }
            if (comboRow != null) {
                comboRow.IsVisible = true;
            }
            modelCombo.IsVisible = !isCustom || fetchedModels.Count > 0;
            modelCombo.IsEnabled = fetchedModels.Count > 0 || !string.IsNullOrWhiteSpace(modelBox.Text);
            if (fetchedModels.Count == 0) {
                modelCombo.PlaceholderText = !ready
                    ? (isChatGpt ? AiConnectTexts.ModelPickChatGptHint.Now : AiConnectTexts.ModelPickNeedKey.Now)
                    : AiConnectTexts.ModelPickHint.Now;
            } else {
                modelCombo.PlaceholderText = AiConnectTexts.ModelPickHint.Now;
            }
        }

        void UpdateHighlights() {
            string prov = getProvider();
            string cur = (modelBox.Text ?? "").Trim();
            string effective = cur.Length > 0 ? cur : (defaultModelFor?.Invoke(prov) ?? "");
            foreach (var (id, btn) in chipButtons) {
                btn.Classes.Set("chosen", string.Equals(effective, id, StringComparison.OrdinalIgnoreCase));
            }
            if (fetchedModels.Count > 0) {
                int idx = fetchedModels.FindIndex(m => string.Equals(m, effective, StringComparison.OrdinalIgnoreCase));
                quietCombo = true;
                try {
                    if (modelCombo.SelectedIndex != idx) modelCombo.SelectedIndex = idx;
                } finally { quietCombo = false; }
            } else if (comboFirst) {
                quietCombo = true;
                try {
                    if (effective.Length > 0) {
                        modelCombo.ItemsSource = new[] { effective };
                        modelCombo.SelectedIndex = 0;
                    } else {
                        modelCombo.ItemsSource = null;
                        modelCombo.SelectedIndex = -1;
                    }
                } finally { quietCombo = false; }
            }
            UpdateComboFirstVisibility();
        }

        void SelectModel(string id) {
            modelBox.Text = id;
            if (id != AppState.Settings.Get(modelSetting))
                AppState.Change(modelSetting, id);
            UpdateHighlights();
        }

        modelBox.LostFocus += (_, _) => {
            string text = (modelBox.Text ?? "").Trim();
            if (text != AppState.Settings.Get(modelSetting))
                AppState.Change(modelSetting, text);
            UpdateHighlights();
        };
        modelBox.TextChanged += (_, _) => UpdateHighlights();

        modelCombo.SelectionChanged += (_, _) => {
            if (quietCombo) return;
            if (modelCombo.SelectedIndex >= 0 && modelCombo.SelectedIndex < fetchedModels.Count) {
                SelectModel(fetchedModels[modelCombo.SelectedIndex]);
            }
        };

        void ShowIdleHintIfNeeded() {
            if (noKeyHint == null || fetchedModels.Count > 0) return;
            if (isReadyForModels != null && !isReadyForModels()) {
                fetchStatus.Text = TextRules.KeepWords(noKeyHint.Now);
                fetchStatus.Classes.Set("accent", false);
                fetchStatus.Classes.Set("subtle", true);
                fetchStatus.IsVisible = true;
            } else if (fetchStatus.Text == TextRules.KeepWords(noKeyHint.Now)) {
                fetchStatus.Text = "";
                fetchStatus.IsVisible = false;
            }
        }

        void ResetFetched() {
            fetchCts?.Cancel();
            fetchedModels.Clear();
            fetchFailed = false;
            autoFetchedForCurrentProv = false;
            quietCombo = true;
            try {
                modelCombo.ItemsSource = null;
                modelCombo.SelectedIndex = -1;
            } finally { quietCombo = false; }
            if (!comboFirst) modelCombo.IsVisible = false;
            fetchStatus.Text = "";
            fetchStatus.IsVisible = false;
            if (loadBtn != null) loadBtn.IsEnabled = true;
            ShowIdleHintIfNeeded();
            UpdateHighlights();
        }

        void FetchModels() {
            flushInputsBeforeFetch();
            string requestedProv = getProvider();
            fetchCts?.Cancel();
            fetchCts = new CancellationTokenSource();
            var ct = fetchCts.Token;

            autoFetchedForCurrentProv = true;
            if (loadBtn != null) loadBtn.IsEnabled = false;
            fetchStatus.IsVisible = true;
            fetchStatus.Classes.Set("accent", false);
            fetchStatus.Classes.Set("subtle", true);
            fetchStatus.Text = AiConnectTexts.LoadingModels.Now;

            _ = Task.Run(() => listModelsAsync(ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
                if (closed || ct.IsCancellationRequested || getProvider() != requestedProv) return;
                if (loadBtn != null) loadBtn.IsEnabled = true;
                if (!t.IsCompletedSuccessfully) {
                    fetchFailed = true;
                    string errMsg = t.IsCanceled
                        ? AiConnectTexts.ModelsCancelled.Now
                        : AiConnectTexts.ModelsError.Format(t.Exception?.GetBaseException().Message ?? "");
                    fetchStatus.Text = TextRules.KeepWords(errMsg);
                    fetchStatus.Classes.Set("accent", false);
                    fetchStatus.Classes.Set("subtle", true);
                    UpdateComboFirstVisibility();
                    return;
                }
                var res = t.Result;
                if (res.Ok && res.Models.Count > 0) {
                    fetchFailed = false;
                    fetchedModels.Clear();
                    fetchedModels.AddRange(res.Models);
                    bool Listed(string id) => fetchedModels.Any(m => string.Equals(m, id, StringComparison.OrdinalIgnoreCase));
                    string savedModel = (modelBox.Text ?? "").Trim();
                    string defModel = defaultModelFor?.Invoke(requestedProv) ?? "";
                    string effective = savedModel.Length > 0 ? savedModel : defModel;
                    // (A custom server's list may not name what it runs, and a fixed list offered in place of the provider's
                    // own says nothing of what it has: a typed name stays in both.)
                    bool replace = (replaceUnknownModel || requestedProv == AppSettings.AiDeepSeek) && res.Note.Length == 0 && requestedProv != AppSettings.AiCustom && effective.Length > 0 && !Listed(AppSettings.CurrentAiModelName(requestedProv, effective));
                    if (!replace && savedModel.Length > 0 && !Listed(savedModel)) {
                        fetchedModels.Insert(0, savedModel);
                    }
                    quietCombo = true;
                    try {
                        modelCombo.ItemsSource = fetchedModels.ToArray();
                    } finally { quietCombo = false; }
                    modelCombo.IsVisible = true;
                    string loaded = res.Note.Length > 0 ? res.Note : (comboFirst ? AiConnectTexts.ModelsLoadedCompact : AiConnectTexts.ModelsLoaded).Format(res.Models.Count);
                    if (replace) loaded += " " + T("저장된 모델이 목록에 없습니다. 사용할 모델을 직접 고르세요.", "Saved model not listed. Choose a model.");
                    fetchStatus.Text = TextRules.KeepWords(loaded);
                    fetchStatus.Classes.Set("accent", !replace && res.Note.Length == 0);
                    fetchStatus.Classes.Set("subtle", replace || res.Note.Length > 0);
                    UpdateHighlights();
                } else {
                    fetchFailed = true;
                    fetchStatus.Text = TextRules.KeepWords(res.Error);
                    fetchStatus.Classes.Set("accent", false);
                    fetchStatus.Classes.Set("subtle", true);
                    UpdateComboFirstVisibility();
                }
            }), TaskScheduler.Default);
        }

        if (comboFirst) {
            loadBtn = Press(AiConnectTexts.RefreshModels.Now, FetchModels);
            loadBtn.Padding = new Thickness(10, 5);
            loadBtn.MinHeight = 32;
            manualToggleBtn = Press(AiConnectTexts.ManualModelInput.Now, () => {
                manualExpanded = !manualExpanded;
                UpdateComboFirstVisibility();
                if (manualExpanded) modelBox.Focus();
            });
            manualToggleBtn.Padding = new Thickness(9, 5);
            manualToggleBtn.MinHeight = 32;

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0) };
            rightBtns.Children.Add(loadBtn);
            rightBtns.Children.Add(manualToggleBtn);

            comboRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(rightBtns, Dock.Right);
            comboRow.Children.Add(rightBtns);
            comboRow.Children.Add(modelCombo);

            root.Children.Add(chipsPanel);
            root.Children.Add(comboRow);
            root.Children.Add(modelInputControl);
            root.Children.Add(fetchStatus);
        } else {
            loadBtn = Press((loadButtonLabel ?? AiConnectTexts.LoadModels).Now, FetchModels);
            var loadRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { loadBtn } };

            root.Children.Add(chipsPanel);
            root.Children.Add(modelInputControl);
            root.Children.Add(loadRow);
            root.Children.Add(fetchStatus);
            root.Children.Add(modelCombo);
        }

        string lastProv = "";
        void SyncProvider(string prov) {
            if (prov != lastProv) {
                lastProv = prov;
                manualExpanded = false;
                ResetFetched();
                chipsPanel.Children.Clear();
                chipButtons.Clear();
                var presets = presetsFor(prov);
                chipsPanel.IsVisible = presets.Length > 0;
                foreach (var (id, rec) in presets) {
                    string label = rec ? AiConnectTexts.RecommendedBadge.Format(id) : id;
                    var chip = new Button {
                        Classes = { "plain" },
                        Content = label,
                        FontSize = 12.5,
                        Padding = new Thickness(10, 4),
                        MinHeight = 28,
                        CornerRadius = new CornerRadius(14),
                    };
                    string chosenId = id;
                    chip.Click += (_, _) => SelectModel(chosenId);
                    chipButtons.Add((id, chip));
                    chipsPanel.Children.Add(chip);
                }
            }
            string defModel = defaultModelFor?.Invoke(prov) ?? "";
            modelBox.PlaceholderText = defModel.Length > 0
                ? AiConnectTexts.DefaultModel.Format(defModel)
                : AiConnectTexts.ModelTypeHint.Now;
            string curModel = AppState.Settings.Get(modelSetting);
            if (!modelBox.IsFocused && (modelBox.Text ?? "") != curModel) modelBox.Text = curModel;
            ShowIdleHintIfNeeded();
            UpdateHighlights();
            if (comboFirst && prov != AppSettings.AiCustom && !autoFetchedForCurrentProv && isReadyForModels != null && isReadyForModels()) {
                FetchModels();
            }
        }

        return new ModelPickerSection {
            Root = root,
            ModelBox = modelBox,
            SyncProvider = SyncProvider,
            SyncSelection = UpdateHighlights,
            FetchModels = FetchModels,
            ResetFetched = ResetFetched,
        };
    }
}
