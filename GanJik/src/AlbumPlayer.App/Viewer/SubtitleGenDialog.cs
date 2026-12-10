using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

public sealed record SubtitleGenRequest(
    string Provider,
    string Model,
    string Language,
    SubtitleAiMode? AutoTranslate);

/// <summary>
/// Compact pre-flight popup opened from [자막 만들기 (AI)] / [영상에서 자막 만들기 (AI)].
/// Lets the user pick provider, model, spoken language, and optional follow-up translation
/// in one glance (Enter = start, Esc = cancel) and remembers the choices in AppSettings.
/// </summary>
public sealed class SubtitleGenDialog : AskingWindow {
    static readonly (string Id, LocalText Label)[] Providers = [
        (AppSettings.SttDeepgram, AiConnectTexts.SttProviderShortDeepgram),
        (AppSettings.SttGroq, AiConnectTexts.SttProviderShortGroq),
        (AppSettings.SttOpenAi, AiConnectTexts.SttProviderShortOpenAi),
        (AppSettings.SttCustom, AiConnectTexts.SttProviderShortCustom),
    ];

    public SubtitleGenRequest? Result { get; private set; }
    public bool OpenSettingsRequested { get; private set; }

    readonly List<(string Id, Button Btn)> providerButtons = new();
    readonly List<(string Id, Button Btn)> modelButtons = new();
    readonly List<(string Id, Button Btn)> langButtons = new();
    readonly List<(SubtitleAiMode? Mode, Button Btn)> translateButtons = new();

    readonly WrapPanel modelChips = new() { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBox modelBox = new() { Classes = { "plain" }, MinHeight = 32, FontSize = 13.5, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock notReadyNote, modelSummary;
    readonly StackPanel stage2Box = new(), stage3Box = new(), modelFoldBody = new() { IsVisible = false };
    readonly Button openKeyButton, startButton, modelFoldButton;
    bool modelFoldOpen;

    string chosenProvider;
    string chosenLanguage;
    SubtitleAiMode? chosenTranslate;

    public SubtitleGenDialog(string videoPath) : base(AiConnectTexts.SttDialogTitle, 480) {
        var settings = AppState.Settings;
        var paths = AppState.Paths;

        string savedProvider = settings.Get(AppSettings.SttProvider);
        string fallbackProvider = savedProvider == AppSettings.SttOff ? AppSettings.SttDeepgram : savedProvider;
        chosenProvider = SttClient.IsProviderReady(settings, paths, savedProvider)
            ? savedProvider
            : SttClient.FirstReadyProvider(settings, paths) ?? fallbackProvider;
        chosenLanguage = settings.Get(AppSettings.SttLanguage);

        // 1. Target video file name
        var fileHeading = Line(PathText.NameOf(videoPath), 14, top: 0);
        fileHeading.FontWeight = FontWeight.SemiBold;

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

        // Stage 2 (shown when provider is ready): Language + optional follow-up translation
        AddSectionLabel(stage2Box, AiConnectTexts.SttDialogLanguage.Now, top: 12);
        var langWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var choice in AppSettings.SttLanguage.Choices) {
            string langVal = choice.Value;
            var btn = Chip(choice.Label.Now, () => SelectLanguage(langVal));
            langButtons.Add((langVal, btn));
            langWrap.Children.Add(btn);
        }
        stage2Box.Children.Add(langWrap);

        if (AiClient.IsSubtitleReady(settings, paths)) {
            AddSectionLabel(stage2Box, AiConnectTexts.SttDialogAutoTranslate.Now, top: 12);
            string subAiSummary = AiClient.SubtitleDisplaySummary(settings, paths);
            if (!string.IsNullOrWhiteSpace(subAiSummary)) {
                stage2Box.Children.Add(new TextBlock {
                    Text = AiConnectTexts.SubAiCurrentLabel.Format(subAiSummary),
                    FontSize = 11.5,
                    Classes = { "subtle" },
                    Margin = new Thickness(0, 2, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            var trWrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
            (SubtitleAiMode? Mode, LocalText Label)[] trChoices = [
                (null, AiConnectTexts.SttDialogTranslateNone),
                (SubtitleAiMode.ToKorean, AiConnectTexts.SttDialogTranslateKo),
                (SubtitleAiMode.ToEnglish, AiConnectTexts.SttDialogTranslateEn),
            ];
            foreach (var (mode, label) in trChoices) {
                var m = mode;
                var btn = Chip(label.Now, () => SelectTranslate(m));
                translateButtons.Add((m, btn));
                trWrap.Children.Add(btn);
            }
            stage2Box.Children.Add(trWrap);
        }
        Page.Children.Add(stage2Box);

        // Stage 3 (shown when provider is ready): Current model one-line summary + collapsible [Change model ▾]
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
        var modelHeader = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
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

        // Bottom actions: [API 키 설정…], [취소], [자막 만들기 시작]
        openKeyButton = Action(AiConnectTexts.SttDialogOpenKeySettings.Now, () => { OpenSettingsRequested = true; Close(); });
        Action(WorkTexts.Cancel.Now, Close);
        startButton = Action(AiConnectTexts.SttDialogStart.Now, TryStart, main: true);
        Finish();

        // Initialize visual state
        // (A kept name of another provider's model is not offered: that provider's default is.)
        string savedModel = settings.Get(AppSettings.SttModel).Trim();
        string initialModel = chosenProvider == savedProvider && SttClient.ModelFits(chosenProvider, savedModel) ? savedModel : "";
        SelectProvider(chosenProvider, initialModel);
        SelectLanguage(chosenLanguage);
        SelectTranslate(null);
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
    }

    void TryStart() {
        if (!SttClient.IsProviderReady(AppState.Settings, AppState.Paths, chosenProvider)) {
            notReadyNote.IsVisible = true;
            return;
        }
        string typedModel = (modelBox.Text ?? "").Trim();
        AppState.Change(AppSettings.SttProvider, chosenProvider);
        AppState.Change(AppSettings.SttModel, typedModel);
        AppState.Change(AppSettings.SttLanguage, chosenLanguage);
        Result = new SubtitleGenRequest(chosenProvider, typedModel, chosenLanguage, chosenTranslate);
        Close();
    }

    public static async Task<(SubtitleGenRequest? Request, bool OpenSettings)> Ask(Window owner, string videoPath) {
        var dialog = new SubtitleGenDialog(videoPath);
        await dialog.ShowDialog(owner);
        return (dialog.Result, dialog.OpenSettingsRequested);
    }
}
