using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// [Ask my AI] + optional Direct AI Ask (Feature 1). When no external AI is connected: works 100% offline by copying
/// the AI guide text, plus a quiet link to [AI connection settings]. When an external AI is connected: lets the user
/// type a question in plain words, sends only the question and setting keys/values (never file names or photos), shows
/// proposed setting changes / search query, and applies them on one click.
/// </summary>
public sealed class AskAiPanel : StackPanel {
    readonly bool small;
    readonly Button ask;
    readonly Button directOpenBtn;
    readonly Button aiSettingsLink;
    readonly TextBlock said = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    readonly WrapPanel more;
    readonly Button save;

    // Inline direct-ask controls (shown when small == false and AI is connected)
    readonly StackPanel directBox = new() { Spacing = 6, IsVisible = false };
    readonly TextBox questionBox = new() { Classes = { "plain" }, MinHeight = 32, FontSize = 13.5 };
    readonly Button sendDirectBtn;
    readonly TextBlock directAnswer = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, IsVisible = false };
    readonly StackPanel proposalList = new() { Spacing = 4, IsVisible = false };
    readonly Button applyProposalBtn;
    IReadOnlyList<SettingProposal> lastProposals = [];
    string lastSearch = "";
    CancellationTokenSource? directCts;

    string made = "";
    bool making;

    /// <param name="small">Under the box for writing to the makers: a quiet line, not a button that takes the eye.</param>
    public AskAiPanel(bool small) {
        this.small = small;
        Spacing = 6;
        ask = small
            ? new Button { Classes = { "flat" }, Padding = new Thickness(0, 2), MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 12.5 }
            : new Button { Classes = { "plain", "chosen" }, MinHeight = 32, Padding = new Thickness(14, 3), HorizontalAlignment = HorizontalAlignment.Left };
        ask.Label(AskAiTexts.Ask);
        Tx.Follow(ask, b => ToolTip.SetTip(b, TextRules.KeepWords(AskAiTexts.Tip.Now)));
        ask.Click += (_, _) => Ask();

        directOpenBtn = new Button { Classes = { "flat" }, Padding = new Thickness(0, 2), MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 12.5, IsVisible = false };
        directOpenBtn.Label(AiConnectTexts.DirectAsk);
        directOpenBtn.Click += (_, _) => AskAiDirectWindow.Open(TopLevel.GetTopLevel(this) as Window);

        aiSettingsLink = new Button {
            Classes = { small ? "flat" : "plain" },
            MinHeight = small ? 0 : 32, Padding = small ? new Thickness(0, 2) : new Thickness(12, 3),
            HorizontalAlignment = HorizontalAlignment.Left, FontSize = small ? 12 : 13,
        };
        aiSettingsLink.Label(AiConnectTexts.OpenSettings);
        aiSettingsLink.Click += (_, _) => OptionsWindow.Open(TopLevel.GetTopLevel(this) as Window, "ai");

        said.FontSize = small ? 12 : 13;
        var what = Small(AskAiTexts.WhatGoes, () => { if (made.Length > 0) AskAiWindow.Open(TopLevel.GetTopLevel(this) as Window, made); });
        save = Small(AskAiTexts.SaveFile, Save);
        more = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, IsVisible = false, Children = { what, save } };

        // Direct ask inline UI (for Settings cards)
        Tx.Follow(questionBox, b => b.PlaceholderText = AiConnectTexts.DirectHint.Now);
        questionBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; SendDirect(); } };
        sendDirectBtn = new Button { Classes = { "plain", "chosen" }, MinHeight = 32, Padding = new Thickness(14, 3) }.Label(AiConnectTexts.DirectAsk);
        sendDirectBtn.Click += (_, _) => SendDirect();
        applyProposalBtn = new Button { Classes = { "plain", "chosen" }, MinHeight = 30, Padding = new Thickness(12, 2), HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false }.Label(AiConnectTexts.DirectApply);
        applyProposalBtn.Click += (_, _) => ApplyProposals();
        var safeNote = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap };
        Tx.Follow(safeNote, t => t.Text = TextRules.KeepWords(AiConnectTexts.DirectSafeNote.Now));

        var qRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(sendDirectBtn, Dock.Right);
        sendDirectBtn.Margin = new Thickness(8, 0, 0, 0);
        qRow.Children.Add(sendDirectBtn);
        qRow.Children.Add(questionBox);
        directBox.Children.Add(qRow);

        // One-click example question chips
        var chipRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        foreach (var (ko, en) in new (string Ko, string En)[] {
            ("4K 영상이 버벅여", "4K video is stuttering"),
            ("어두운 화면으로 바꿔 줘", "Switch to dark mode"),
            ("어제 본 파일 찾아 줘", "Find files I viewed yesterday"),
        }) {
            string k = ko, e = en;
            var chip = new Button {
                Classes = { "plain" }, MinHeight = 24, MinWidth = 0,
                Padding = new Thickness(9, 2, 9, 3), FontSize = 12,
            };
            Tx.Follow(chip, b => b.Content = L.P(k, e));
            chip.Click += (_, _) => {
                questionBox.Text = L.P(k, e);
                SendDirect();
            };
            chipRow.Children.Add(chip);
        }
        directBox.Children.Add(chipRow);

        directBox.Children.Add(safeNote);
        directBox.Children.Add(directAnswer);
        directBox.Children.Add(proposalList);
        directBox.Children.Add(applyProposalBtn);

        if (small) {
            var topRow = new WrapPanel { ItemSpacing = 10, LineSpacing = 2, Children = { ask, directOpenBtn } };
            Children.Add(topRow);
        } else {
            Children.Add(directBox);
            var btnRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { ask, aiSettingsLink } };
            Children.Add(btnRow);
        }
        Children.Add(said);
        Children.Add(more);

        AttachedToVisualTree += (_, _) => {
            AppState.SettingsChanged += RefreshMode;
            AiConnectionNotice.Changed += RefreshMode;
            RefreshMode();
        };
        DetachedFromVisualTree += (_, _) => {
            AppState.SettingsChanged -= RefreshMode;
            AiConnectionNotice.Changed -= RefreshMode;
            directCts?.Cancel();
        };
        RefreshMode();
    }

    void RefreshMode() {
        bool ready = AiClient.IsReady(AppState.Settings, AppState.Paths);
        if (small) {
            directOpenBtn.IsVisible = ready;
            aiSettingsLink.IsVisible = false;
        } else {
            directBox.IsVisible = ready;
            ask.Classes.Set("chosen", !ready);
            ask.Content = (ready ? AiConnectTexts.CopyGuide : AskAiTexts.Ask).Now;
            aiSettingsLink.IsVisible = !ready;
        }
    }

    static Button Small(LocalText label, Action click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 24, MinWidth = 0, Padding = new Thickness(8, 1, 8, 2), FontSize = 12 }.Label(label);
        button.Click += (_, _) => click();
        return button;
    }

    void SendDirect() {
        string q = (questionBox.Text ?? "").Trim();
        if (q.Length == 0) return;
        directCts?.Cancel();
        directCts = new CancellationTokenSource();
        var ct = directCts.Token;
        var settings = AppState.Settings;
        var cfg = AiClient.CurrentConfig(settings, AppState.Paths);
        sendDirectBtn.IsEnabled = false;
        directAnswer.IsVisible = true;
        directAnswer.Classes.Set("subtle", true);
        directAnswer.Text = AiConnectTexts.DirectAsking.Now;
        proposalList.Children.Clear();
        proposalList.IsVisible = false;
        applyProposalBtn.IsVisible = false;
        lastProposals = [];
        lastSearch = "";

        _ = Task.Run(() => AiAssistant.AskDirectAsync(q, settings, cfg, ct), ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (directCts?.Token != ct) return;
            sendDirectBtn.IsEnabled = true;
            if (!t.IsCompletedSuccessfully) {
                directAnswer.Classes.Set("subtle", false);
                directAnswer.Text = TextRules.KeepWords(t.IsCanceled
                    ? L.P("요청을 취소했어요.", "Request cancelled.")
                    : FriendlyError.Explain(t.Exception));
                if (!small && !t.IsCanceled) aiSettingsLink.IsVisible = true;
                return;
            }
            var res = t.Result;
            directAnswer.Classes.Set("subtle", false);
            if (!res.Ok) {
                directAnswer.Text = TextRules.KeepWords(res.Error);
                if (!small) aiSettingsLink.IsVisible = true;
                return;
            }
            if (!small) aiSettingsLink.IsVisible = !AiClient.IsReady(AppState.Settings, AppState.Paths);
            directAnswer.Text = TextRules.KeepWords(res.Answer);
            lastProposals = res.Changes;
            lastSearch = res.SearchQuery;
            foreach (var p in lastProposals) {
                proposalList.Children.Add(new TextBlock {
                    Text = $"• {p.Def.Title.Now}: {p.CurrentDisplay} → {p.ProposedDisplay}" + (p.Reason.Length > 0 ? $" ({p.Reason})" : ""),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 18,
                });
            }
            if (lastSearch.Length > 0) {
                proposalList.Children.Add(new TextBlock {
                    Text = "• " + AiConnectTexts.DirectSearchPreview.Format(lastSearch),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 18,
                });
            }
            bool any = lastProposals.Count > 0 || lastSearch.Length > 0;
            proposalList.IsVisible = any;
            applyProposalBtn.IsVisible = any;
            applyProposalBtn.IsEnabled = any;
            applyProposalBtn.Content = AiConnectTexts.DirectApply.Now;
        }), TaskScheduler.Default);
    }

    void ApplyProposals() {
        foreach (var p in lastProposals) AppState.Change(p.Def, p.RawValue);
        if (lastSearch.Length > 0) FolderWindows.Front?.ApplyAiSearch(lastSearch);
        applyProposalBtn.IsEnabled = false;
        applyProposalBtn.Content = AiConnectTexts.DirectApplied.Now;
    }

    void Ask() {
        if (making) return;
        making = true;
        // (What the guide says of this person: read here, on the screen thread, where they live; the writing is behind.)
        var mine = new AiGuide.Mine(AppState.Settings, AppInfo.Version);
        bool korean = L.IsKorean;
        Task.Run(() => {
            string text = AiGuide.Write(korean, mine);
            bool copied = FileClipboard.SetText(text);
            return (text, copied);
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            making = false;
            if (!task.IsCompletedSuccessfully) { if (task.Exception != null) ErrorLog.Quiet(task.Exception); return; }
            (made, bool copied) = task.Result;
            said.Text = TextRules.KeepWords((copied ? AskAiTexts.Copied : AskAiTexts.NotCopied).Now);
            said.Classes.Set("accent", copied);
            said.IsVisible = more.IsVisible = true;
            save.Content = AskAiTexts.SaveFile.Now;
        }), TaskScheduler.Default);
    }

    async void Save() {
        if (made.Length == 0 || TopLevel.GetTopLevel(this) is not { } top) return;
        try {
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                SuggestedFileName = L.IsKorean ? AiGuide.FileKo : "Album Player guide for AI.md", DefaultExtension = "md",
                FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            string text = made;
            bool done = await Task.Run(() => {
                try { File.WriteAllText(path, text, new UTF8Encoding(false)); return true; }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return false; }
            });
            if (done) save.Content = AskAiTexts.Saved.Now;
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }
}

/// <summary>Compact modal/popup window for asking the connected AI directly from the folder tree panel.</summary>
public sealed class AskAiDirectWindow : AppWindow {
    public static void Open(Window? owner) {
        var win = new AskAiDirectWindow();
        if (owner != null) { win.WindowStartupLocation = WindowStartupLocation.CenterOwner; win.Show(owner); }
        else win.Show();
    }

    AskAiDirectWindow() : base(false) {
        Tx.Follow(this, w => w.Title = AiConnectTexts.DirectTitle.Now);
        SetBaseSize(560, 400, 380, 280);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };
        Body = new ScrollViewer {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border { Padding = new Thickness(16), Child = new AskAiPanel(small: false) },
        };
    }
}

/// <summary>[What goes in]: the text the AI gets, just as it is.</summary>
public sealed class AskAiWindow : AppWindow {
    public static void Open(Window? owner, string text) {
        var window = new AskAiWindow(text);
        if (owner != null) { window.WindowStartupLocation = WindowStartupLocation.CenterOwner; window.Show(owner); } else window.Show();
    }

    AskAiWindow(string text) : base(false) {
        Tx.Follow(this, w => w.Title = AskAiTexts.WindowTitle.Now);
        SetBaseSize(760, 620, 420, 320);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };
        Body = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Padding = new Thickness(14), Text = text, CaretIndex = 0 };
    }
}
