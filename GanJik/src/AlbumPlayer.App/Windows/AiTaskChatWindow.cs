using System.IO;
using System.Text.RegularExpressions;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiTaskChatWindow : AppWindow {
    readonly Catalog catalog;
    readonly ViewerWindow? viewer;
    readonly TextBox message = new() { PlaceholderText = P("파일 이름이나 할 일을 적어 주세요.", "Enter a file name or task."),
        TextWrapping = TextWrapping.Wrap, MaxHeight = 90 };
    readonly StackPanel lines = new() { Spacing = 10 };
    readonly WrapPanel choices = new() { ItemSpacing = 6, LineSpacing = 6 };
    readonly ScrollViewer scroll = new();
    readonly TextBlock target = Line("");
    readonly CheckBox nested = new() { Content = P("하위 폴더 포함", "Include subfolders"), IsVisible = false };
    readonly CancellationTokenSource lifetime = new();
    readonly Button send;
    readonly (string Path, ClipRange Part)[] marks;
    string[] selected;
    string? folder;
    bool busy, greeted;
    AiSource[]? expected;
    AiDraft[]? draftSelection;
    string? subtitleTarget;
    AiRequest? pending;
    AiMatch[] candidates = [];
    internal AiWorkWindow? Work { get; private set; }
    internal string Reply { get; private set; } = "";
    internal string[] Paths => selected;
    internal int Matches => candidates.Length;
    internal static string Label => P("AI 채팅", "AI chat");

    static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap,
        FontSize = 14, LineHeight = 22 };
    static Button ButtonFor(string text, Action click) {
        var button = new Button { Content = text, Classes = { "plain" } };
        button.Click += (_, _) => click();
        return button;
    }
    internal AiTaskChatWindow(Catalog catalog, string[] paths, ViewerWindow? viewer = null,
        (string Path, ClipRange Part)[]? marks = null, string? folder = null, bool recursive = false,
        AiSource[]? sources = null, AiDraft[]? drafts = null, string? language = null, AiWorkWindow? work = null) {
        this.catalog = catalog;
        this.viewer = viewer;
        this.marks = marks ?? [];
        selected = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        this.folder = folder;
        (expected, draftSelection, subtitleTarget, Work) = (sources, drafts, language, work);
        nested.IsChecked = recursive;
        Title = Label;
        SetBaseSize(615, 555, 355, 326);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        target.MaxLines = 2;
        target.TextTrimming = TextTrimming.CharacterEllipsis;
        target.FontWeight = FontWeight.SemiBold;
        bool compact = false;
        var sourceMenu = new MenuFlyout();
        void Source(string name, Action pick) {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => pick();
            sourceMenu.Items.Add(item);
        }
        Source(P("파일 선택…", "Choose files…"), () => _ = Pick(false));
        Source(P("폴더 선택…", "Choose folder…"), () => _ = Pick(true));
        Source(P("등록한 폴더에서 찾기", "Search library"), () => { if (!busy) Reset([], null); });
        var attach = new Button { Content = "＋", Classes = { "plain" }, Flyout = sourceMenu, MinWidth = 32, Padding = new Thickness(6, 2), FontSize = 18,
            HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        string sourceTip = P("파일이나 폴더 선택 · 등록한 폴더에서 찾기", "Choose files or a folder, or search the library");
        ToolTip.SetTip(attach, sourceTip);
        Avalonia.Automation.AutomationProperties.SetName(attach, sourceTip);
        DockPanel.SetDock(attach, Dock.Left);
        var direct = ButtonFor("", () => {
            if (folder == null && selected.Length == 0) _ = Pick(false, new(AiIntent.Plan));
            else _ = Run(() => OpenWork(null));
        });
        var queue = ButtonFor("", () => QueueWindow.OpenProgress(catalog, Work?.Batch?.Files ?? selected));
        var save = ButtonFor(P("미리 담기", "Add for later"), Prepare);
        var saved = QueueWindow.PreparedListButton(catalog, this);
        var help = AiHelp.Guide(() => AiHelp.Topic.Chat, P("사용법", "Help"));
        var settings = ButtonFor("", () => OptionsWindow.Open(this, "ai", AppSettings.AiProvider.Key));
        var actions = new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = { direct, save, saved, queue, settings, help } };
        foreach (var b in actions.Children.OfType<Button>()) {
            b.MinWidth = 0;
            b.Padding = new Thickness(8, 3);
            b.FontSize = 13;
        }
        void LabelButton(Button b, string name, string small) {
            b.Content = compact ? small : name;
            ToolTip.SetTip(b, name);
            Avalonia.Automation.AutomationProperties.SetName(b, name);
        }
        void Toolbar() {
            LabelButton(direct, P("직접 작업 선택", "Choose task"), P("작업", "Task"));
            LabelButton(settings, P("AI 연결 설정", "AI connections"), P("연결", "Setup"));
            LabelButton(queue, QueueWindow.ProgressLabel, P("진행·결과", "Results"));
            LabelButton(help, P("사용법", "Help"), "?");
        }
        actions.SizeChanged += (_, e) => {
            bool narrow = e.NewSize.Width < 416;
            if (compact != narrow) { compact = narrow; Toolbar(); }
        };
        Toolbar();
        var scope = new DockPanel { Children = { nested, target } };
        DockPanel.SetDock(nested, Dock.Right);
        var top = new StackPanel { Spacing = 7, Children = { actions, scope } };
        DockPanel.SetDock(top, Dock.Top);
        send = ButtonFor(P("보내기", "Send"), () => _ = Ask(message.Text ?? ""));
        send.Classes.Add("chosen");
        DockPanel.SetDock(send, Dock.Right);
        send.Margin = new Thickness(7, 0, 0, 0);
        message.KeyDown += (_, e) => {
            if (!e.Handled && e.Key == Key.Enter) { e.Handled = true; _ = Ask(message.Text ?? ""); }
        };
        var hint = Line(P("이 PC에서 찾습니다. 외부 전송 전에는 보낼 자료와 비용을 확인합니다.",
            "Search is local. Review uploads and costs before sending."));
        hint.FontSize = 12;
        hint.Opacity = .8;
        var progressArea = new ScrollViewer { Content = ProgressPanel(), MaxHeight = 205 };
        var bottom = new StackPanel { Spacing = 4, Children = { progressArea, hint, new DockPanel { Children = { attach, send, message } } } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        scroll.Margin = new Thickness(0, 12);
        scroll.Content = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 10, 0), Children = { lines, choices } };
        var layout = new DockPanel { Margin = new Thickness(16, 14), Children = { top, bottom, scroll } };
        layout.SizeChanged += (_, e) => progressArea.MaxHeight = Math.Clamp(e.NewSize.Height - 320, 54, 205);
        Body = layout;
        Describe();
        Greet();
        Opened += (_, _) => message.Focus();
        Closed += (_, _) => lifetime.Cancel();
    }

    void Prepare() {
        if (candidates.Length > 0) { Say(P("목록에서 원본을 먼저 고르세요.", "Choose an original first.")); return; }
        if (folder != null) {
            Say(P("대기열에서 하위 폴더를 포함할지 확인한 뒤 담을 수 있습니다.", "Check the subfolder option in the queue before adding files."));
            QueueWindow.Prepare(catalog, [folder], true);
            return;
        }
        if (selected.Length == 0) {
            Say(P("대기열에서 파일이나 폴더를 고르세요.", "Choose files or folders in the queue."));
            QueueWindow.Show(catalog, null, true)?.ShowDrafts();
            return;
        }
        Say(P("담은 목록을 열었습니다. 파일을 보내거나 작업을 시작하지 않습니다.", "Opened the saved list. No uploads or jobs started."));
        if (expected != null) QueueWindow.Prepare(catalog, expected);
        else QueueWindow.Prepare(catalog, selected, false);
    }

    void Greet() {
        if (greeted) return;
        lines.Children.Clear();
        Say(selected.Length == 0 && folder == null
            ? P("파일 이름의 일부와 할 일을 함께 적어 보세요.\n\n바다 여행 원문 자막 만들어 줘",
                "Search registered folders by title, with or without a task.\n\nSummer trip transcribe")
            : P("선택한 파일로 할 일을 적어 주세요.\n\n원문 자막 만들어 줘\n기존 자막만 번역해 줘",
                "Describe a task for this selection.\n\nTranscribe\nTranslate only"));
    }

    void Describe() {
        nested.IsVisible = folder != null;
        target.Text = folder ?? (selected.Length switch {
            0 => P("등록한 폴더에서 파일 찾기", "Search registered folders"),
            1 => Path.GetFileName(selected[0]),
            _ => PF("선택한 원본 {0}개", "{0} selected originals", selected.Length)
        });
        ToolTip.SetTip(target, folder ?? string.Join("\n", selected.Take(20)));
    }
    void Reset(string[] files, string? directory, AiSource[]? existing = null, bool narrow = false) {
        draftSelection = narrow ? draftSelection?.Where(x => files.Contains(x.Source.Path, StringComparer.OrdinalIgnoreCase)).ToArray() : null;
        folder = directory;
        selected = files;
        expected = existing;
        nested.IsChecked = false;
        candidates = [];
        pending = null;
        choices.Children.Clear();
        Work = null;
        Describe();
        Greet();
        message.Focus();
    }
    void Say(string words, bool user = false) {
        if (!user) Reply = words;
        var line = Line(words);
        if (user) { line.FontWeight = FontWeight.SemiBold; line.TextAlignment = TextAlignment.Right; }
        lines.Children.Add(new Border { Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(10),
            HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = new SolidColorBrush(user ? Color.FromArgb(40, 49, 128, 249) : Color.FromArgb(24, 128, 128, 128)), Child = line });
        Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Background);
    }
    Task Pick(bool directory, AiRequest? direct = null) => Run(async () => {
        var files = directory
            ? (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions())).Select(f => f.TryGetLocalPath())
            : (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true })).Select(f => f.TryGetLocalPath());
        var paths = files.OfType<string>().ToArray();
        if (paths.Length == 0 || lifetime.IsCancellationRequested) return;
        var plan = direct ?? pending;
        Reset(directory ? [] : paths, directory ? paths[0] : null);
        if (direct is { Work: null } && !directory) await OpenWork(null);
        else if (plan?.Work != null && !directory && (direct != null || paths.Length == 1 && AiRequest.Fold(Path.GetFileNameWithoutExtension(paths[0])).Contains(AiRequest.Fold(plan.Title))))
            await OpenWork(plan);
        else Say(P("새로 고른 범위에 할 일을 적어 주세요.", "Describe a task for this selection."));
    });
    async Task Run(Func<Task> action) {
        if (busy || lifetime.IsCancellationRequested) return;
        int started = ++revision;
        busy = true;
        message.IsEnabled = send.IsEnabled = choices.IsEnabled = nested.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception) { Say(P("요청을 마치지 못했습니다. 파일과 선택한 작업을 확인하세요.", "Could not complete the request. Check your files and task.")); }
        finally {
            if (started == revision) ReadyForInput();
        }
    }

    internal Task Ask(string text) => Run(async () => {
        if (string.IsNullOrWhiteSpace(text)) return;
        var safe = Regex.Replace(text, @"(?<!\d)(?:\d+:){1,2}\d+(?:\.\d+)?", "0");
        safe = Regex.Replace(safe, @"\.(?:mp4|mov|mkv|avi|jpg|jpeg|png)(?=\s|$)", "", RegexOptions.IgnoreCase);
        if (AiWorkWindow.Sensitive(safe)) {
            message.Text = "";
            Say(P("경로와 키는 입력하지 마세요. 파일은 입력칸 옆 [＋]에서 고를 수 있습니다.", "Omit paths and credentials. You can use [+] to pick files."));
            return;
        }
        message.Text = "";
        if (!greeted) { lines.Children.Clear(); greeted = true; }
        Say(text.Trim(), true);
        if (candidates.Length > 0 && int.TryParse(text.Trim().TrimEnd('번'), out int number)) {
            if (number > 0 && number <= candidates.Length) await Choose(candidates[number - 1], pending!);
            else Say(P("목록의 번호를 다시 확인하세요.", "Check the number in the list."));
            return;
        }
        if (await JobRequest(text.Trim())) return;
        if (Work?.Batch is { } activeBatch && folder == null && !activeBatch.Files.SequenceEqual(selected, StringComparer.OrdinalIgnoreCase)) Work = null;
        var plan = AiRequest.Parse(text);
        switch (plan.Intent) {
            case AiIntent.Help:
                Say(P("파일 이름의 일부만 적어도 됩니다. ‘여름 여행 01 한국어로 번역해 줘’처럼 요청하세요. [사용법]에서 요금과 모델을 볼 수 있습니다.",
                    "Enter part of a filename and a task, e.g. “Summer trip 01 translate to Korean”. See Help for pricing and models."));
                return;
            case AiIntent.Settings:
                OptionsWindow.Open(this, text.Contains("음성") ? "ai.stt" : text.Contains("번역") ? "ai.subtitle" : "ai.chat");
                Say(P("설정을 열었습니다. 작업은 시작하지 않았습니다.", "Opened settings. No work started."));
                return;
            case AiIntent.Status:
                await catalog.AiHistory.Saved;
                RefreshProgress();
                progress.IsExpanded = true;
                Say(rows.Length > 0 ? P("아래에서 파일을 고르면 진행 상황과 결과를 볼 수 있습니다.", "Select an item below for progress or results.") :
                    P("아직 등록한 작업이 없습니다.", "There are no jobs yet."));
                return;
            case AiIntent.Unknown:
                Say(P("작업이나 구간을 구별하지 못했습니다. 한 가지씩 적거나 직접 선택하세요.", "Check the task and range or choose the task directly."));
                return;
            case AiIntent.Explain:
            case AiIntent.Retry:
                await Retry(plan.Intent == AiIntent.Explain);
                return;
        }
        if (plan.Recursive is { } include) {
            if (folder == null && include) { Say(P("하위 폴더를 포함하려면 먼저 폴더를 고르세요.", "Select a folder before including subfolders.")); return; }
            nested.IsChecked = include;
        }
        if (plan.Title.Length > 0) { await Find(plan); return; }
        if (candidates.Length > 0) { Say(P("어느 파일인지 먼저 번호를 적거나 눌러 주세요.", "Choose a file by number first.")); return; }
        if (plan.Work == null) { Say(P("원하는 작업을 적어 주세요.", "Describe the task.")); return; }
        await OpenWork(plan);
    });

    async Task Find(AiRequest plan) {
        candidates = [];
        choices.Children.Clear();
        pending = plan;
        bool recursive = nested.IsChecked == true;
        var matches = await Task.Run(() => AiMatches.Find(catalog, plan.Title, selected, folder, recursive, lifetime.Token));
        lifetime.Token.ThrowIfCancellationRequested();
        var sources = matches.Rows.Where(r => !r.Result).ToArray();
        string note = matches.Offline ? P(" 연결되지 않은 폴더가 있습니다.", " Some folders are offline.") :
            matches.Loading ? P(" 등록한 폴더를 읽고 있습니다.", " Library still loading.") : "";
        if (sources.Length == 1 && sources[0].Source != null && !matches.Offline && !matches.Loading) {
            await Choose(sources[0], plan);
            return;
        }
        if (sources.Length == 0) {
            Say((matches.Rows.Length > 0 ? P("복원본만 찾았습니다. 원본을 골라 주세요.", "Only restored copies found. Choose the original.") :
                selected.Length > 0 || folder != null ? P("선택한 범위에 일치하는 파일이 없습니다. [＋]에서 [등록한 폴더에서 찾기]로 범위를 바꿀 수 있습니다.", "No match in the selection. Try Search library.") :
                P("등록한 폴더에서 찾지 못했습니다. 파일이나 폴더를 직접 고를 수 있습니다.", "No match. Pick a file or folder.")) + note);
            return;
        }
        candidates = sources;
        Say(P("같은 파일과 복원본은 뺐습니다. 원하는 원본을 누르거나 번호를 적으세요.", "Pick an original or type its number. Duplicates and restored copies excluded.") + note);
        string Summary(AiMatch row, int i) {
            var dir = Path.GetDirectoryName(row.Path)!;
            var place = Path.GetPathRoot(dir) + "…\\" + Path.GetFileName(dir);
            return $"{i + 1}. {Path.GetFileName(row.Path)}" + (row.Source == null
                ? P(" · 연결 또는 파일 확인", " · unavailable or changed") : $" · {row.Source.Stamp.Size / 1048576d:N1} MB") + "\n" + place;
        }
        var list = new ListBox { MaxHeight = 190, ItemsSource = sources.Select(Summary).ToArray() };
        list.ContainerPrepared += (_, e) => ToolTip.SetTip(e.Container, sources[e.Index].Path);
        list.SelectionChanged += (_, _) => {
            if (list.SelectedIndex >= 0 && candidates == sources) _ = Run(() => Choose(sources[list.SelectedIndex], plan));
        };
        list.Width = Math.Max(250, scroll.Bounds.Width - 24);
        choices.Children.Add(list);
    }
    async Task Choose(AiMatch row, AiRequest plan) {
        if (row.Source == null || expected != null && !expected.Contains(row.Source) || !await Task.Run(row.Source.Current)) {
            Say(AiWorkWindow.Changed);
            return;
        }
        Reset([row.Path], null, [row.Source], true);
        Say(PF("선택한 파일  {0}", "Selected file  {0}", Path.GetFileName(row.Path)));
        if (plan.Work != null) await OpenWork(plan);
    }
    async Task Retry(bool explain) {
        await catalog.AiHistory.Saved;
        var paths = folder == null ? selected : Work?.Batch?.Files ?? Work?.Submitted ?? [];
        var last = AiHistory.Latest(catalog.AiHistory.Snapshot().Where(r => paths.Contains(r.Source, StringComparer.OrdinalIgnoreCase)))
            .FirstOrDefault(r => r.CanRetry && (r.Phase == JobPhase.Failed || r.Job == 0 && r.Phase != JobPhase.Cancelled));
        if (last == null) { Say(P("선택한 파일에서 실패한 작업을 찾지 못했습니다. [AI 대기열]에서 다른 작업을 볼 수 있습니다.", "No failed jobs for the selection. See the AI queue.")); return; }
        if (explain) { Say(last.Title + "\n" + (last.Lines.LastOrDefault() ?? P("이전 실행의 자세한 기록이 없습니다.", "No earlier log available."))); return; }
        await Resume(last);
    }
    async Task Resume(AiRecord last) {
        if (!last.CanRetry) return;
        if (AiResult.RetryProblem(last) is { } issue) { Say(issue); return; }
        var kind = last.RetryTask();
        if (kind == null) { AiQueueWindow.Open(catalog); Say(P("AI 대기열에서 해당 작업을 다시 선택하세요.", "Select this job in the AI queue.")); return; }
        Reset([last.Source], null, last.Input == null ? expected?.Where(e => PathText.Same(e.Path, last.Source)).ToArray() : [last.Input]);
        await OpenWork(new(AiIntent.Retry, Work: kind, Range: last.Range) { SubtitleTarget = last.Subtitles?.Target ?? last.Language ?? (last.Operation == AiOperation.HearEnglish ? "en" : null) }, last);
    }

    async Task OpenWork(AiRequest? plan, AiRecord? retry = null) {
        if (selected.Length == 0 && folder == null) {
            Say(P("먼저 파일 이름을 입력하거나 목록에서 고르세요.", "Enter a filename or pick a file first.")); return;
        }
        var part = plan?.Range;
        if (plan == null && Work is { IsVisible: true } existing && folder == null && existing.Batch is { } available &&
            available.Files.SequenceEqual(selected, StringComparer.OrdinalIgnoreCase)) {
            existing.Activate();
            return;
        }
        var manual = new AiWorkWindow(catalog, folder == null ? selected : [folder], folder != null, viewer, plan?.Work,
            part: part, expected: expected, recursive: nested.IsChecked == true, subtitleTarget: plan?.SubtitleTarget ?? subtitleTarget,
            marks: marks) { DraftSelection = draftSelection };
        if (retry != null) manual.RestoreOptions(retry);
        if (plan?.Work == BatchTask.Edit && retry == null) manual.UseErase();
        Work = manual;
        manual.Show();
        await manual.Ready;
        if (lifetime.IsCancellationRequested || !manual.IsVisible) return;
        if (manual.Batch == null) { Say(manual.Notice.Length > 0 ? manual.Notice : manual.Summary); return; }
        if (folder == null) expected = manual.Batch.Sources.Values.ToArray();
        if (plan == null) { Say(P("작업창에서 직접 고를 수 있습니다.", "Choose a task in the task window.")); return; }
        await manual.PrepareForChat();
        if (lifetime.IsCancellationRequested || !manual.IsVisible || manual.Batch == null || manual.Selected != plan.Work) return;
        Say(manual.DescriptionForChat + "\n" + manual.Summary + "\n" + manual.Preparation);
        if (!manual.CanStart || plan.Intent == AiIntent.Retry) return;
        await manual.Start();
        if (manual.Notice.Length > 0) Say(manual.Notice);
    }
}
