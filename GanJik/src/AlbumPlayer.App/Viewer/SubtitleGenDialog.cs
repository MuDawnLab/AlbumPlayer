using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// Opened from [자막 옵션 선택…]: another speech-to-text service, translation AI, model or language for this one time. It opens
/// with what the settings would do (Enter = start, Esc = cancel), and nothing chosen here is kept in the settings.
/// </summary>
public sealed class SubtitleGenDialog : AskingWindow {
    internal static readonly (string Id, LocalText Label)[] Providers = [
        (AppSettings.SttDeepgram, AiConnectTexts.SttProviderShortDeepgram),
        (AppSettings.SttGroq, AiConnectTexts.SttProviderShortGroq),
        (AppSettings.SttOpenAi, AiConnectTexts.SttProviderShortOpenAi),
        (AppSettings.SttCustom, AiConnectTexts.SttProviderShortCustom),
    ];

    internal static readonly (string Id, LocalText Label)[] TranslateAis = [
        (AppSettings.AiDeepSeek, new("DeepSeek", "DeepSeek")), (AppSettings.AiChatGpt, new("ChatGPT", "ChatGPT")), (AppSettings.AiAnthropic, new("Claude", "Claude")),
        (AppSettings.AiOpenAi, new("OpenAI", "OpenAI")), (AppSettings.AiGemini, new("Gemini", "Gemini")), (AppSettings.AiGrok, new("Grok", "Grok")),
        (AppSettings.AiOpenRouter, new("OpenRouter", "OpenRouter")), (AppSettings.AiCustom, AiConnectTexts.SttProviderShortCustom),
    ];

    /// <summary>The plan with what was chosen here, null when it was closed.</summary>
    public SubtitleMakePlan? Result { get; private set; }
    /// <summary>The place in the settings that was asked for instead.</summary>
    public (string Section, string Setting)? SettingsAsked { get; private set; }

    readonly List<(string Id, Button Btn)> providerButtons = new();
    readonly List<(string Id, Button Btn)> modelButtons = new();
    readonly List<(string Id, Button Btn)> langButtons = new();
    readonly List<(SubtitleAiMode? Mode, Button Btn)> translateButtons = new();
    readonly List<(AiConfig Ai, Button Btn)> aiButtons = new();
    readonly StackPanel aiBox = new(), aiModelBody = new() { IsVisible = false };
    readonly TextBox aiModelBox = new() { Classes = { "plain" }, MinHeight = 32, FontSize = 13.5 };
    readonly WrapPanel aiModelChips = new() { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    readonly TextBlock aiModelSummary, aiModelNote = new() { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    readonly Button aiModelFold;
    readonly CheckBox review = new() { FontSize = 12.5, Margin = new Thickness(0, 8, 0, 0) };
    readonly SubtitleMakePlan plan;
    readonly CheckBox keep = new(), current = new(), restart = new();
    readonly decimal initialFirst, initialNext;
    readonly NumericUpDown first = Minutes(), next = Minutes();
    static NumericUpDown Minutes() => new() { Minimum = AppSettings.SttFirstPieceMinutes.Min,
        Maximum = AppSettings.SttFirstPieceMinutes.Max, Increment = 1, Width = 100, FormatString = "0" };
    AiConfig? chosenAi;

    readonly WrapPanel modelChips = new() { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBox modelBox = new() { Classes = { "plain" }, MinHeight = 32, FontSize = 13.5, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock notReadyNote, modelSummary;
    readonly StackPanel stage2Box = new(), stage3Box = new(), modelFoldBody = new() { IsVisible = false };
    readonly Button openKeyButton, startButton, modelFoldButton;
    bool modelFoldOpen;

    string chosenProvider;
    string chosenLanguage;
    SubtitleAiMode? chosenTranslate;

    public SubtitleGenDialog(SubtitleMakePlan plan) : base(AiConnectTexts.SttDialogTitle, 520) {
        this.plan = plan;
        var settings = AppState.Settings;
        var paths = AppState.Paths;

        string savedProvider = settings.Get(AppSettings.SttProvider);
        string fallbackProvider = savedProvider == AppSettings.SttOff ? AppSettings.SttDeepgram : savedProvider;
        chosenProvider = fallbackProvider;
        var limits = new StackPanel { Spacing = 4 };
        var translationDetails = new StackPanel { Spacing = 4 };
        chosenLanguage = settings.Get(AppSettings.SttLanguage);

        // 1. Target video file name
        var fileHeading = Line(PathText.NameOf(plan.VideoPath), 14, top: 0);
        fileHeading.FontWeight = FontWeight.SemiBold;
        Line(AiConnectTexts.SttDialogOnce.Now, 12, subtle: true, top: 3);

        // Stage 1: Provider chips
        AddSectionLabel(Page, AiConnectTexts.SttDialogProvider.Now, top: 12);
        var provWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (id, label) in Providers) {
            bool ready = SttClient.IsProviderReady(settings, paths, id);
            string chipText = ready ? label.Now + " ✓" : label.Now;
            var btn = Chip(chipText, () => SelectProvider(id));
            providerButtons.Add((id, btn));
            provWrap.Children.Add(btn);
        }
        Page.Children.Add(provWrap);

        notReadyNote = new TextBlock {
            Text = TextRules.KeepWords(AiConnectTexts.SttDialogProviderNotReady.Now),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false,
        };
        notReadyNote[!TextBlock.ForegroundProperty] = notReadyNote.GetResourceObservable("Accent").ToBinding();
        Page.Children.Add(notReadyNote);

        // The service's model, right under it: one line, and [Change model ▾].
        modelSummary = new TextBlock {
            FontSize = 12,
            Classes = { "subtle" },
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        modelFoldButton = new Button {
            Classes = { "plain" },
            FontSize = 12,
            Padding = new Thickness(9, 3),
            MinHeight = 26,
            Margin = new Thickness(8, 0, 0, 0),
        };
        modelFoldButton.Click += (_, _) => {
            modelFoldOpen = !modelFoldOpen;
            modelFoldBody.IsVisible = modelFoldOpen;
            UpdateModelFoldLabel();
        };
        UpdateModelFoldLabel();
        var modelHeader = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        DockPanel.SetDock(modelFoldButton, Dock.Right);
        modelHeader.Children.Add(modelFoldButton);
        modelHeader.Children.Add(modelSummary);
        stage3Box.Children.Add(modelHeader);

        modelFoldBody.Children.Add(modelChips);
        modelBox.TextChanged += (_, _) => UpdateModelHighlights();
        modelBox.KeyDown += (_, e) => {
            if (e.Key == Key.Enter && !e.Handled) {
                e.Handled = true;
                TryStart();
            }
        };
        modelFoldBody.Children.Add(modelBox);
        stage3Box.Children.Add(modelFoldBody);
        Page.Children.Add(stage3Box);

        // Shown once the service is ready: the language spoken, then what it is translated into and by which AI.
        AddSectionLabel(stage2Box, AiConnectTexts.SttDialogLanguage.Now, top: 12);
        var langWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var choice in AppSettings.SttLanguage.Choices) {
            string langVal = choice.Value;
            var btn = Chip(choice.Label.Now, () => SelectLanguage(langVal));
            langButtons.Add((langVal, btn));
            langWrap.Children.Add(btn);
        }
        stage2Box.Children.Add(langWrap);

        // (Only the AIs that are connected can be chosen.)
        var ready2 = ConnectedAis(settings, paths);
        AddSectionLabel(stage2Box, AiConnectTexts.SttDialogAutoTranslate.Now, top: 12);
        if (ready2.Count == 0) {
            stage2Box.Children.Add(new TextBlock { Text = TextRules.KeepWords(AiConnectTexts.SttDialogNoAi.Now), FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            var open = Chip(AiConnectTexts.SttDialogOpenAiSettings.Now, () => { SettingsAsked = ("ai.subtitle", AppSettings.SubAiProvider.Key); Close(); });
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 6, 0, 0);
            stage2Box.Children.Add(open);
        } else {
            var trWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            (SubtitleAiMode? Mode, LocalText Label)[] trChoices = [
                (SubtitleAiMode.ToKorean, AiConnectTexts.SttDialogTranslateKo),
                (SubtitleAiMode.ToEnglish, AiConnectTexts.SttDialogTranslateEn),
                (null, AiConnectTexts.SttDialogTranslateNone),
            ];
            foreach (var (mode, label) in trChoices) {
                var m = mode;
                var btn = Chip(label.Now, () => SelectTranslate(m));
                translateButtons.Add((m, btn));
                trWrap.Children.Add(btn);
            }
            stage2Box.Children.Add(trWrap);
        }
        aiModelSummary = new TextBlock { FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        aiModelFold = new Button { Classes = { "plain" }, FontSize = 12, Padding = new Thickness(9, 3), MinHeight = 26, Margin = new Thickness(8, 0, 0, 0) };
        aiModelFold.Click += (_, _) => { aiModelBody.IsVisible = !aiModelBody.IsVisible; UpdateAiModel(); };
        if (ready2.Count > 0) {
            AddSectionLabel(aiBox, AiConnectTexts.SttDialogTranslateAi.Now, top: 12);
            var aiWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var ai in ready2) {
                var one = ai;
                var btn = Chip(TranslateAis.First(t => t.Id == one.Provider).Label.Now, () => SelectAi(one));
                aiButtons.Add((one, btn));
                aiWrap.Children.Add(btn);
            }
            aiBox.Children.Add(aiWrap);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
            DockPanel.SetDock(aiModelFold, Dock.Right);
            row.Children.Add(aiModelFold);
            row.Children.Add(aiModelSummary);
            aiBox.Children.Add(row);
            var list = new Button { Classes = { "plain" }, Content = AiConnectTexts.LoadModels.Now, FontSize = 12, Padding = new Thickness(9, 3), MinHeight = 32, Margin = new Thickness(8, 0, 0, 0) };
            list.Click += (_, _) => _ = LoadAiModels(list);
            var boxRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            DockPanel.SetDock(list, Dock.Right);
            boxRow.Children.Add(list);
            boxRow.Children.Add(aiModelBox);
            aiModelBox.TextChanged += (_, _) => UpdateAiModel();
            aiModelBox.KeyDown += (_, e) => { if (e.Key == Key.Enter && !e.Handled) { e.Handled = true; TryStart(); } };
            aiModelBody.Children.Add(boxRow);
            aiModelBody.Children.Add(aiModelNote);
            aiModelBody.Children.Add(new ScrollViewer { Content = aiModelChips, MaxHeight = 110, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            aiBox.Children.Add(aiModelBody);
            review.Content = AppSettings.SubReview.Title.Now;
            review.IsChecked = plan.Review;
            ToolTip.SetTip(review, TextRules.KeepWords(AppSettings.SubReview.Description!.Now));
            translationDetails.Children.Add(review);
            translationDetails.Children.Add(new TextBlock { Text = TextRules.KeepWords(AppSettings.SubReview.Description!.Now), TextWrapping = TextWrapping.Wrap, FontSize = 12, Classes = { "subtle" } });
            keep.Content = AppSettings.SubKeepOriginal.Title.Now;
            keep.IsChecked = plan.KeepOriginal;
            translationDetails.Children.Add(keep);
            aiBox.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) translationDetails.IsVisible = aiBox.IsVisible; };
            stage2Box.Children.Add(aiBox);
        }
        current.Content = AppSettings.SubStart.Choices.First(c => c.Value == AppSettings.SubCurrent).Label.Now;
        current.IsChecked = plan.StartAtCurrent;
        restart.Content = L.P("이미 들은 구간도 다시 인식하기 (요금이 더 들 수 있습니다)", "Recognize completed segments again (may cost extra)");
        first.Value = initialFirst = plan.FirstMinutes ?? settings.Get(AppSettings.SttFirstPieceMinutes);
        next.Value = initialNext = plan.NextMinutes ?? settings.Get(AppSettings.SttPieceMinutes);
        stage2Box.Children.Add(current);
        limits.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = {
            new TextBlock { Text = L.P("처음", "First"), VerticalAlignment = VerticalAlignment.Center }, first,
            new TextBlock { Text = L.P("분, 이후", "min, then"), VerticalAlignment = VerticalAlignment.Center }, next,
            new TextBlock { Text = L.PF("분씩 ({0}–{1}분)", "min ({0}–{1} min)", first.Minimum, first.Maximum), VerticalAlignment = VerticalAlignment.Center }
        } });
        if (settings.AdaptiveSubtitles) limits.Children.Add(new TextBlock {
            Text = L.P("번역할 때는 자동입니다. 분을 바꾸면 이번에만 그 길이로 듣습니다.",
                "Translation uses automatic timing. Change the minutes for this run only."),
            FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap
        });
        limits.Children.Add(restart);
        limits.Children.Add(translationDetails);
        stage2Box.Children.Add(new Expander { Header = L.P("세부 조정", "Details"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Content = limits });
        Page.Children.Add(stage2Box);

        // Bottom actions: [API 키 설정…], [취소], [자막 만들기 시작]
        openKeyButton = Action(AiConnectTexts.SttDialogOpenKeySettings.Now, () => { SettingsAsked = ("ai.stt", AppSettings.SttProvider.Key); Close(); });
        Action(WorkTexts.Cancel.Now, Close);
        startButton = Action(AiConnectTexts.SttDialogStart.Now, TryStart, main: true);
        // Expanded model and segment controls can exceed the available height at high DPI.
        Body = null;
        SizeToContent = SizeToContent.Manual;
        SetBaseSize(520, 620, 320, 240);
        CanResize = true;
        Actions.Margin = new Thickness(22, 4, 22, 12);
        DockPanel.SetDock(Actions, Dock.Bottom);
        Body = new DockPanel { Children = {
            Actions, new ScrollViewer {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = Page,
            },
        } };

        // It opens with what the settings would do.
        // (A kept name of another provider's model is not offered: that provider's default is.)
        string savedModel = settings.Get(AppSettings.SttModel).Trim();
        string initialModel = chosenProvider == savedProvider && SttClient.ModelFits(chosenProvider, savedModel) ? savedModel : "";
        SelectProvider(chosenProvider, initialModel);
        SelectLanguage(chosenLanguage);
        string savedAi = settings.Get(AppSettings.SubAiProvider);
        if (savedAi == AppSettings.SubAiNone) savedAi = settings.Get(AppSettings.AiProvider);
        var preferred = ready2.FirstOrDefault(a => a.Provider == (plan.Ai?.Provider ?? savedAi));
        if (preferred != null) SelectAi(preferred);
        SelectTranslate(preferred != null ? plan.Translate ?? SubtitleMakePlan.AfterMake(settings) : null);
    }

    /// <summary>Every AI with a key (or a login, or an address) saved, the one the settings would use as it is set there.</summary>
    List<AiConfig> ConnectedAis(SettingsSnapshot settings, AppPaths? paths) {
        var all = new List<AiConfig>();
        foreach (var (id, _) in TranslateAis) {
            if (plan.Ai?.Provider == id) { all.Add(plan.Ai); continue; }
            string address = id != AppSettings.AiCustom ? "" : settings.Get(AppSettings.SubAiEndpoint) is { Length: > 0 } own ? own : settings.Get(AppSettings.AiEndpoint);
            bool has = id == AppSettings.AiChatGpt ? ChatGptOAuth.IsPlanReady(paths) : id == AppSettings.AiCustom ? address.Length > 0 : AiClient.HasKey(paths, id);
            if (!has) continue;
            // (The general AI's model goes along when it is that one.)
            string model = settings.Get(AppSettings.AiProvider) == id ? settings.Get(AppSettings.AiModel) : "";
            all.Add(new AiConfig(id, id == AppSettings.AiChatGpt ? "" : AiClient.LoadKey(paths, id), model, address, settings.Get(AppSettings.SubAiEffort), paths));
        }
        return all;
    }

    void SelectAi(AiConfig ai) {
        chosenAi = ai;
        foreach (var (one, btn) in aiButtons) btn.Classes.Set("chosen", ReferenceEquals(one, ai));
        aiModelChips.Children.Clear();
        aiModelChips.IsVisible = aiModelNote.IsVisible = false;
        aiModelBox.PlaceholderText = AppSettings.DefaultAiModelFor(ai.Provider) is { Length: > 0 } usual ? AiConnectTexts.DefaultModel.Format(usual) : AiConnectTexts.ModelPickHint.Now;
        aiModelBox.Text = ai.Model;
        UpdateAiModel();
    }

    AiConfig? WithModel => chosenAi == null ? null : chosenAi with { Model = (aiModelBox.Text ?? "").Trim() };

    void UpdateAiModel() {
        string name = WithModel?.EffectiveModel ?? "";
        aiModelSummary.TextWrapping = TextWrapping.Wrap;
        string version = AiConnectTexts.ModelVersion(chosenAi?.Provider ?? "", name);
        aiModelSummary.Text = AiConnectTexts.SttDialogTranslateModel.Format(name.Length > 0 ? name : L.P("자동", "Auto")) + (version.Length > 0 ? "\n" + version : "");
        aiModelFold.Content = AiConnectTexts.SttDialogChangeModel.Now + (aiModelBody.IsVisible ? "  ▴" : "  ▾");
        foreach (var child in aiModelChips.Children) if (child is Button b) b.Classes.Set("chosen", b.Tag is string id && string.Equals(id, name, StringComparison.OrdinalIgnoreCase));
    }

    async Task LoadAiModels(Button pressed) {
        if (chosenAi is not { } asked) return;
        pressed.IsEnabled = false;
        var listed = await AiClient.ListModelsAsync(asked);
        pressed.IsEnabled = true;
        if (!ReferenceEquals(asked, chosenAi)) return;
        aiModelNote.Text = TextRules.KeepWords(listed.Ok ? AiConnectTexts.ModelsLoadedCompact.Format(listed.Models.Count) : listed.Error);
        aiModelNote.IsVisible = true;
        aiModelChips.Children.Clear();
        foreach (string id in listed.Models.Take(200)) {
            string one = id;
            var btn = Chip(one, () => aiModelBox.Text = one);
            btn.Tag = one;
            aiModelChips.Children.Add(btn);
        }
        aiModelChips.IsVisible = aiModelChips.Children.Count > 0;
        UpdateAiModel();
    }

    static void AddSectionLabel(Panel host, string text, double top) {
        host.Children.Add(new TextBlock {
            Text = text,
            FontSize = 12.5,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, top, 0, 0),
        });
    }

    void UpdateModelFoldLabel() => modelFoldButton.Content = AiConnectTexts.SttDialogChangeModel.Now + (modelFoldOpen ? "  ▴" : "  ▾");

    static Button Chip(string text, Action onClick) {
        var btn = new Button {
            Classes = { "plain" },
            Content = text,
            FontSize = 12.5,
            Padding = new Thickness(10, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(14),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    static (string Id, bool Recommended)[] PresetsFor(string provider) => provider switch {
        AppSettings.SttDeepgram => [("nova-3", true), ("nova-2", false)],
        AppSettings.SttGroq => [("whisper-large-v3-turbo", true), ("whisper-large-v3", false)],
        AppSettings.SttOpenAi => [("whisper-1", true)],
        _ => [],
    };

    void SelectProvider(string provider, string? modelText = null) {
        chosenProvider = provider;
        foreach (var (id, btn) in providerButtons)
            btn.Classes.Set("chosen", id == provider);

        modelChips.Children.Clear();
        modelButtons.Clear();
        var presets = PresetsFor(provider);
        modelChips.IsVisible = presets.Length > 0;
        foreach (var (id, rec) in presets) {
            string label = rec ? AiConnectTexts.RecommendedBadge.Format(id) : id;
            string chosenId = id;
            var btn = Chip(label, () => {
                modelBox.Text = chosenId;
                UpdateModelHighlights();
            });
            modelButtons.Add((id, btn));
            modelChips.Children.Add(btn);
        }

        string defModel = AppSettings.DefaultSttModelFor(provider);
        modelBox.PlaceholderText = AiConnectTexts.DefaultModel.Format(defModel);
        modelBox.Text = modelText ?? "";
        UpdateModelHighlights();

        bool ready = SttClient.IsProviderReady(AppState.Settings, AppState.Paths, provider);
        notReadyNote.IsVisible = !ready;
        stage2Box.IsVisible = ready;
        stage3Box.IsVisible = ready;
        startButton.IsVisible = ready;
        startButton.IsEnabled = ready;
        openKeyButton.Classes.Set("chosen", !ready);
    }

    void UpdateModelHighlights() {
        string cur = (modelBox.Text ?? "").Trim();
        string effective = cur.Length > 0 ? cur : AppSettings.DefaultSttModelFor(chosenProvider);
        modelSummary.Text = AiConnectTexts.SttDialogCurrentModel.Format(effective);
        foreach (var (id, btn) in modelButtons)
            btn.Classes.Set("chosen", string.Equals(effective, id, StringComparison.OrdinalIgnoreCase));
    }

    void SelectLanguage(string lang) {
        chosenLanguage = lang;
        foreach (var (id, btn) in langButtons)
            btn.Classes.Set("chosen", id == lang);
    }

    void SelectTranslate(SubtitleAiMode? mode) {
        chosenTranslate = mode;
        foreach (var (m, btn) in translateButtons)
            btn.Classes.Set("chosen", m == mode);
        aiBox.IsVisible = mode != null;
    }

    void TryStart() {
        if (!SttClient.IsProviderReady(AppState.Settings, AppState.Paths, chosenProvider)) {
            notReadyNote.IsVisible = true;
            return;
        }
        string typedModel = (modelBox.Text ?? "").Trim();
        if (!SttClient.ModelFits(chosenProvider, typedModel) || first.Value is not { } a || next.Value is not { } b ||
            a != decimal.Truncate(a) || b != decimal.Truncate(b)) {
            notReadyNote.Text = L.P("선택한 회사의 모델과 분 단위 정수를 확인해 주세요.", "Check the model for this provider and enter whole minutes.");
            notReadyNote.IsVisible = true;
            return;
        }
        var ai = chosenTranslate != null ? WithModel : null;
        if (chosenTranslate != null && ai == null) {
            notReadyNote.Text = L.P("번역에 쓸 서비스를 고르세요.", "Choose a translation service.");
            notReadyNote.IsVisible = true;
            return;
        }
        Result = plan with {
            Stt = SttClient.CurrentConfig(AppState.Settings, AppState.Paths, chosenProvider, typedModel, chosenLanguage),
            Translate = ai != null ? chosenTranslate : null,
            Ai = ai,
            Review = review.IsChecked == true,
            KeepOriginal = keep.IsChecked == true,
            StartAtCurrent = current.IsChecked == true,
            Adaptive = AppState.Settings.AdaptiveSubtitles && a == initialFirst && b == initialNext,
            FirstMinutes = (int)a, NextMinutes = (int)b,
            ReuseFinished = false,
            Reuse = restart.IsChecked != true,
        };
        Close();
    }

    public static async Task<(SubtitleMakePlan? Plan, (string Section, string Setting)? Settings)> Ask(Window owner, SubtitleMakePlan plan) {
        var dialog = new SubtitleGenDialog(plan);
        await dialog.ShowUntilClosed(owner);
        return (dialog.Result, dialog.SettingsAsked);
    }
}
