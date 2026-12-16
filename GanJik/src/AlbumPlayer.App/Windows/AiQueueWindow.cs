using System.Collections.ObjectModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

internal sealed class AiQueueWindow : UserControl {
    readonly QueueWindow owner;
    internal static string Label => L.P("AI 대기열", "AI queue");
    readonly Catalog catalog;
    readonly ListBox list = new();
    readonly ObservableCollection<TextBlock> names = [];
    readonly TextBlock status = Words(), cost = Words(), warning = Words(), detail = Words();
    readonly ProgressBar progress = new() { Height = 5, Minimum = 0, Maximum = 1 };
    readonly Button cancel, retry, result, locate, acknowledge;
    string note = "";
    AiRecord[] records = [];
    bool busy;
    static TextBlock Words() => new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    static Button ActionButton(string label, Action action) {
        var button = new Button { Content = label, Classes = { "plain" } };
        button.Click += (_, _) => action();
        return button;
    }

    public static void Open(Catalog catalog, Guid? selected = null) {
        QueueWindow.Show(catalog, null, true)?.ShowActivity(selected);
    }
    internal void FocusJob(Guid? selected) {
        Refresh();
        if (selected is not { } id) return;
        int index = Array.FindIndex(records, r => r.Id == id);
        if (index >= 0) { list.SelectedIndex = index; list.ScrollIntoView(index); }
    }

    internal static void Resume(Catalog catalog, AiRecord item) {
        if (!item.ResumeTranslation()) return;
        var work = new AiWorkWindow(catalog, [item.Source], false, initial: BatchTask.Translate,
            expected: item.Input == null ? null : [item.Input], subtitleTarget: item.Subtitles!.Target);
        work.RestoreOptions(item);
        work.Show();
    }

    internal AiQueueWindow(Catalog catalog, QueueWindow owner) {
        this.owner = owner;
        this.catalog = catalog;
        cancel = ActionButton(L.P("선택한 작업 취소", "Cancel selected"), () => {
            if (Selected is { Active: true } item) { catalog.Jobs.Cancel(item.Job); Refresh(); }
        });
        retry = ActionButton(L.P("다시 시작…", "Restart…"), () => _ = Retry());
        acknowledge = ActionButton(L.P("확인했어요", "Mark as read"), () => {
            if (Selected is { } item) catalog.AiHistory.Acknowledge(item.Id);
            Refresh();
        });
        result = ActionButton(L.P("결과 열기", "Open result"), () => _ = OpenResult(false));
        locate = ActionButton(L.P("저장 위치", "Show file"), () => _ = OpenResult(true));
        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = {
            ActionButton(L.P("끝난 기록 지우기", "Clear finished"), () => {
                catalog.AiHistory.ClearFinished();
                Refresh();
            })
        } };
        var selectedActions = new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = {
            result, locate, retry, cancel, acknowledge
        } };
        foreach (var b in buttons.Children.Concat(selectedActions.Children).OfType<Button>()) {
            b.MinWidth = 0;
            b.FontSize = 13;
            b.Padding = new Thickness(9, 3);
        }
        result.Classes.Add("chosen");
        list.ItemsSource = names;
        var details = new ScrollViewer();
        list.SelectionChanged += (_, _) => { note = ""; details.Offset = default; ShowDetail(); };
        status.FontSize = 14;
        status.FontWeight = FontWeight.SemiBold;
        detail.LineHeight = 21;
        var top = new ScrollViewer { MaxHeight = 172, Margin = new Thickness(0, 0, 0, 8),
            Content = new StackPanel { Spacing = 5, Children = { buttons, warning } } };
        var mid = new StackPanel { Spacing = 7, Margin = new Thickness(3,8), Children = { progress, selectedActions } };
        var body = new StackPanel { Spacing = 7, Margin = new Thickness(3,0,9,8), Children = { status, cost, detail } };
        details.Content = body;
        var bottom = Words();
        bottom.Text = L.P("앱의 다른 창을 열어 두면 작업이 계속됩니다. 마지막 창을 닫으면 AI 작업이 중단될 수 있습니다. 이미 보낸 요청에는 요금이 들 수 있습니다.",
            "Keep another app window open to continue. Closing the last window may interrupt AI jobs. Sent requests may still incur charges.");
        bottom.Classes.Add("subtle");
        var grid = new Avalonia.Controls.Grid { RowDefinitions = new("Auto,3*,Auto,4*,Auto"), Margin = new Thickness(14,10) };
        foreach (var control in new Control[] { top, list, mid, details, bottom }) {
            Avalonia.Controls.Grid.SetRow(control, grid.Children.Count);
            grid.Children.Add(control);
        }
        Content = grid;
        Refresh();
    }

    AiRecord? Selected => list.SelectedIndex is int i && i >= 0 && i < records.Length ? records[i] : null;
    internal static string State(AiRecord x) => x.Phase switch {
        _ when x.Review is ReviewResult.Failed or ReviewResult.Cancelled or ReviewResult.Changed => x.Result(),
        JobPhase.Cancelled => MakeTexts.StateCancelled.Now,
        JobPhase.Failed when x.Subtitles is { Translated: > 0 } or { OriginalComplete: true } => L.P("일부 완료", "Partly complete"),
        JobPhase.Failed => MakeTexts.StateFailed.Now,
        JobPhase.Done => MakeTexts.StateDone.Now,
        _ when !x.Active => L.P("종료 전 미완료", "Interrupted"),
        JobPhase.Waiting => L.P("대기", "Waiting"),
        _ => L.P("진행 중", "Running")
    };
    internal void Refresh() {
        var selected = Selected?.Id;
        records = catalog.AiHistory.Snapshot();
        while (names.Count > records.Length) names.RemoveAt(names.Count - 1);
        int chosen = -1;
        for (int i = 0; i < records.Length; ++i) {
            var x = records[i];
            if (x.Id == selected) chosen = i;
            if (i == names.Count) names.Add(Words());
            var label = names[i];
            string pct = x.Progress >= 0 && x.Active ? $" {x.Progress:P0}" : "";
            label.FontWeight = x.Active || x.UnreadProblem ? FontWeight.SemiBold : FontWeight.Normal;
            label.LineHeight = 20;
            label.MaxLines = 2;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            string sub = x.Active ? catalog.Jobs.Find(x.Job)?.Detail ?? "" : "";
            string text = (x.UnreadProblem ? "● " + x.Result() : State(x)) + $"{pct}    {x.Title}    ·    {x.Started.LocalDateTime:MM/dd HH:mm:ss}" +
                (sub == "" ? "" : "\n" + sub);
            if (label.Text != text) { label.Text = text; ToolTip.SetTip(label, x.Source); }
        }
        if (chosen < 0) chosen = Array.FindIndex(records, x => x.UnreadProblem);
        if (chosen < 0) chosen = Array.FindIndex(records, x => x.Active);
        if (chosen < 0) chosen = Array.FindIndex(records, x => x.Phase == JobPhase.Failed);
        list.SelectedIndex = chosen >= 0 ? chosen : records.Length > 0 ? 0 : -1;
        ShowDetail();
    }
    void ShowDetail() {
        var item = Selected;
        acknowledge.IsVisible = item?.UnreadProblem == true;
        warning.Text = catalog.AiHistory.StorageError ? L.P("기록을 저장하거나 읽지 못했습니다.", "Could not save or read history.") :
            "";
        warning.IsVisible = warning.Text.Length > 0;
        result.IsVisible = locate.IsVisible = item?.Output != null;
        cancel.IsVisible = cancel.IsEnabled = item is { Active: true };
        retry.IsVisible = item is { CanRetry: true };
        retry.Content = item?.ResumeTranslation() == true ? AiCompletion.ResumeLabel : L.P("다시 시작…", "Restart…");
        retry.IsEnabled = !busy && item is { CanRetry: true };
        progress.IsVisible = item?.Active == true;
        if (item == null) {
            status.Text = L.P("아직 맡긴 작업이 없습니다. [미리 담기]에서 사진과 영상을 모아 보세요.", "No jobs yet. Collect photos and videos in [Prepare].");
            detail.Text = cost.Text = "";
            return;
        }
        var info = item.Active ? catalog.Jobs.Find(item.Job) : null;
        progress.IsIndeterminate = item.Active && item.Progress < 0;
        progress.Value = Math.Clamp(item.Progress, 0, 1);
        var elapsed = TimeSpan.FromSeconds(info?.ElapsedSeconds ?? item.Seconds);
        string remaining = info?.SecondsLeft is double seconds && seconds < TimeSpan.MaxValue.TotalSeconds
            ? L.PF(" · 약 {0:g} 남음", " · about {0:g} left", TimeSpan.FromSeconds(seconds)) : "";
        string timing = $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        status.Text = $"{State(item)} · {timing}{remaining}";
        if (!item.Active && item.NeedsAttention()) status.Text = item.Result() + " · " + timing +
            (item.Advice() is { Length: > 0 } next ? "\n" + next : "");
        cost.Text = item.Estimate?.Describe() ?? L.P("비용 미확인", "Cost unknown");
        if (item.Estimate != null) cost.Text += "\n" + item.Estimate.Basis();
        if (item.Subtitles != null) cost.Text += "\n" + item.Subtitles.Describe();
        var lines = string.Join("\n", item.Lines.Reverse());
        if (item.Phase == JobPhase.Failed && item.Subtitles == null && lines.Length == 0)
            lines = L.P("파일 위치와 저장 권한을 확인하세요. 연결 오류라면 설정에서 서비스와 키를 확인하세요.",
                "Check file access. For connection errors, check the service and key in Settings.");
        var file = item.Output?.Path;
        string path = file != null ? L.P("결과  ", "Result  ") + Path.GetFileName(file) : item.Target != null ?
            L.P("저장할 파일  ", "Destination  ") + Path.GetFileName(item.Target) : "";
        ToolTip.SetTip(detail, file ?? item.Target);
        var linked = item.Linked != null ? L.P("연결한 자막  ", "Linked subtitles  ") + Path.GetFileName(item.Linked.Path) : "";
        var text = string.Join("\n", new[] { note, path, linked, lines }.Where(t => t.Length > 0));
        if (detail.Text != text) detail.Text = text;

    }

    async Task OpenResult(bool folder) {
        if (Selected is not { } item) return;
        string value = await AiResult.Open(owner, catalog, item, folder);
        if (Selected?.Id == item.Id) note = value == item.Output?.Path ? "" : value;
        Refresh();
    }

    async Task Retry() {
        if (busy || Selected is not { CanRetry: true } item) return;
        catalog.AiHistory.Acknowledge(item.Id);
        busy = true;
        note = "";
        ShowDetail();
        try {
            if (item.Operation is AiOperation.Korean or AiOperation.English or AiOperation.Polish) {
                var file = await Task.Run(() => SubtitleFile.Parse(item.Source, File.ReadAllBytes(item.Source)));
                if (file == null) { note = L.P("자막을 읽지 못했습니다.", "Cannot read subtitles."); return; }
                if (!await AskWindow.Ask(owner, new("자막 다시 시작", "Restart subtitles"), item.Title,
                    L.P("현재 설정한 서비스로 자막을 다시 보냅니다. 비용은 미확인이며 이전 작업에 이어 요금이 더 나올 수 있습니다.",
                        "Resends subtitles to the current service. Cost unknown. Further charges may apply."), L.P("다시 시작", "Restart"))) return;
                _ = catalog.TranslateSubtitles(file, item.Operation == AiOperation.Korean ? SubtitleAiMode.ToKorean
                    : item.Operation == AiOperation.English ? SubtitleAiMode.ToEnglish : SubtitleAiMode.Polish);
                return;
            }
            if (item.RetryTask() is not { } task) return;
            if (item.ResumeTranslation()) { Resume(catalog, item); return; }
            if (AiResult.RetryProblem(item) is { } problem) { note = problem; return; }
            var work = new AiWorkWindow(catalog, [item.Source], false, initial: task, part: item.Range,
                expected: item.Input == null ? null : [item.Input],
                subtitleTarget: item.Operation == AiOperation.HearEnglish ? "en" : item.Subtitles?.Target ?? item.Language);
            work.RestoreOptions(item);
            work.Show();
        } catch (Exception ex) { note = FriendlyError.Explain(ex); }
        finally { busy = false; ShowDetail(); }
    }
}
