using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiTaskChatWindow {
    readonly Expander progress = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    readonly ComboBox items = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ObservableCollection<string> labels = [];
    readonly TextBlock stage = Line("");
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Button stopJob = null!, retryJob = null!, openResult = null!;
    AiRecord[] rows = [];
    int revision;

    void ReadyForInput() {
        busy = false;
        message.IsEnabled = send.IsEnabled = choices.IsEnabled = nested.IsEnabled = true;
        if (IsActive) message.Focus();
    }

    AiRecord? CurrentJob => items.SelectedIndex >= 0 && items.SelectedIndex < rows.Length ? rows[items.SelectedIndex] : null;
    Control ProgressPanel() {
        items.ItemsSource = labels;
        items.SelectionChanged += (_, _) => Display();
        stopJob = ButtonFor(P("선택 취소", "Cancel job"), () => Stop(CurrentJob));
        retryJob = ButtonFor(P("남은 작업 다시…", "Retry unfinished…"), () => {
            if (CurrentJob is { } row) _ = Run(() => Resume(row));
        });
        openResult = ButtonFor(P("결과 열기", "Open result"), () => {
            if (CurrentJob is { } row) _ = Run(() => ShowOutput(row));
        });
        stage.MaxLines = 2;
        stage.TextTrimming = TextTrimming.CharacterEllipsis;
        progress.Content = new ScrollViewer { MaxHeight = 155, Content = new StackPanel { Spacing = 3, Children = {
            items, stage, new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = {
                stopJob, retryJob, openResult, ButtonFor(P("파일 추가…", "Add files…"), () => _ = Pick(false))
            } }
        } } };
        timer.Tick += (_, _) => RefreshProgress();
        Opened += (_, _) => { RefreshProgress(); timer.Start(); };
        Closed += (_, _) => timer.Stop();
        return progress;
    }

    void RefreshProgress() {
        var selectedId = CurrentJob?.Id;
        rows = catalog.AiHistory.Snapshot();
        progress.IsVisible = rows.Length != 0;
        if (rows.Length == 0) return;
        int index = -1, count = 0;
        for (int i = 0; i < rows.Length; i++) {
            var row = rows[i];
            if (row.Active) ++count;
            string name = AiQueueWindow.State(row) + " · " + row.Title;
            if (i >= labels.Count) labels.Add(name);
            else if (labels[i] != name) labels[i] = name;
            if (row.Id == selectedId && (progress.IsExpanded || row.Active)) index = i;
        }
        while (labels.Count > rows.Length) labels.RemoveAt(labels.Count - 1);
        if (index < 0) index = Array.FindIndex(rows, r => r.Active && selected.Contains(r.Source, StringComparer.OrdinalIgnoreCase));
        if (index < 0) index = Array.FindIndex(rows, r => r.Active);
        if (index < 0 && selected.Length > 0) index = Array.IndexOf(rows, rows.Where(r => selected.Contains(r.Source, StringComparer.OrdinalIgnoreCase)).MaxBy(r => r.Started));
        items.SelectedIndex = index >= 0 ? index : Array.IndexOf(rows, rows.MaxBy(r => r.Started));
        progress.Header = count > 0 ? PF("작업 중·대기 {0}개", "Active or queued · {0}", count) :
            P("작업 결과", "Results");
        Display();
    }
    void Display() {
        var item = CurrentJob;
        stopJob.IsVisible = item?.Active == true;
        retryJob.IsVisible = item?.CanRetry == true;
        openResult.IsVisible = item?.Output != null;
        if (item == null) return;
        stage.Text = item.Active ? (item.Progress < 0 ? "" : $"{item.Progress:P0} · ") + catalog.Jobs.Find(item.Job)?.Detail :
            (Path.GetFileName(item.Output?.Path) ?? item.Lines.LastOrDefault() ?? "");
        ToolTip.SetTip(stage, item.Output?.Path ?? stage.Text);
    }
    void Stop(AiRecord? item) {
        if (item is not { Active: true }) return;
        catalog.Jobs.Cancel(item.Job);
        Say(item.Title + "\n" + P("취소를 요청했습니다.", "Cancellation requested."));
        RefreshProgress();
    }
    async Task ShowOutput(AiRecord item) => Say(await AiResult.Open(this, catalog, item));

    async Task<bool> JobRequest(string text) {
        const RegexOptions opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        string request = text.TrimEnd('.', '?', '!', '？');
        if (Regex.IsMatch(request, @"^(?:대기열에?\s*(?:있는\s*)?|미리\s*담은\s*)(?:영상|사진|파일|작업)?\s*(?:전부|모두|다)?\s*(?:작업|실행|시작)(?:해\s*줘)?$|^run queue$", opt)) {
            if (QueueWindow.Show(catalog, null, true) is { } q) {
                q.ShowDrafts();
                var drafts = catalog.AiDrafts.Snapshot;
                if (drafts.Length == 0) { Say(P("미리 담은 파일이 없습니다.", "No prepared files.")); return true; }
                if (Regex.IsMatch(request, "전부|모두|다")) {
                    var ids = drafts.Where(d => request.Contains("영상") ? FileKinds.IsVideo(d.Source.Path)
                        : !request.Contains("사진") || FileKinds.Of(d.Source.Path) == MediaKind.Photo).Select(d => d.Id).ToHashSet();
                    catalog.AiDrafts.Select(drafts.Select(d => d.Id).ToHashSet(), false);
                    catalog.AiDrafts.Select(ids, true);
                }
                Say(P("미리 담기에서 선택한 파일과 요금을 확인한 뒤 시작하세요.", "Review checked files and costs in Prepare before starting."));
                await q.Drafts.Review();
            }
            return true;
        }
        if (Regex.IsMatch(request, @"^실패한\s*(?:것|작업|파일|영상)(?:만)?\s*(?:다시|재시도)(?:\s*해\s*줘)?$|^retry failed$", opt)) {
            await catalog.AiHistory.Saved;
            var failed = AiHistory.Latest(catalog.AiHistory.Snapshot()).Where(r => r.CanRetry && r.Phase == JobPhase.Failed &&
                (selected.Length == 0 || selected.Contains(r.Source,StringComparer.OrdinalIgnoreCase))).ToArray();
            if (failed.Length == 1) await Resume(failed[0]);
            else if (failed.Length == 0) Say(P("다시 시도할 실패 내역이 없습니다.", "No failed tasks to retry."));
            else {
                AiQueueWindow.Open(catalog,failed[0].Id);
                Say(PF("실패한 작업 {0}개가 있습니다. 파일별로 [다시 시작]을 눌러 조건을 확인하세요.",
                    "{0} failures. Use Restart to review each job.", failed.Length));
            }
            return true;
        }
        if (Regex.IsMatch(text, @"^(?:미리\s*담은\s*목록|담은\s*목록|준비\s*목록|saved list)(?:\s*보여\s*줘)?$", opt)) {
            QueueWindow.Show(catalog, null, true)?.ShowDrafts();
            return true;
        }
        if (Regex.IsMatch(text, @"^(?:(?:선택한\s*)?(?:파일|영상|사진)(?:을|를)?\s*)?(?:(?:대기열에\s*)?미리\s*담(?:기|아\s*줘|아\s*주세요)|대기열에\s*담아\s*줘|add for later|add to queue)$", opt)) {
            Prepare();
            return true;
        }
        if (Regex.IsMatch(text, @"^(?:파일|영상|사진)\s*추가(?:해\s*줘)?$|^add files?$", opt)) {
            var picked = (await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = true }))
                .Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
            if (picked.Length > 0) { Reset(picked, null); Say(P("추가할 작업을 적으세요.", "Describe another task.")); }
            return true;
        }
        if (Regex.IsMatch(text, @"^(남은\s*(것|작업)(만)?\s*(다시|재시도)(\s*해\s*줘)?|retry unfinished)$", opt)) {
            await Retry(false);
            return true;
        }
        bool open = Regex.IsMatch(text, @"^(?:결과|저장한 파일)\s*(?:열어\s*줘|보기|열기)$|^open result$", opt);
        bool waiting = Regex.IsMatch(text, @"^대기\s*(?:중인|중|하는)?\s*(?:것|작업)?(?:만)?\s*취소(?:해\s*줘)?$|^cancel waiting$", opt);
        if (!open && !waiting && !Regex.IsMatch(text, @"^(선택한\s*)?(작업\s*)?취소(해\s*줘)?$|^cancel( job)?$", opt)) return false;
        await catalog.AiHistory.Saved;
        RefreshProgress();
        bool Matches(AiRecord r) => open ? r.Output != null : r.Active && (!waiting || r.Phase == JobPhase.Waiting);
        var matches = rows.Where(r => Matches(r) && (selected.Length == 0 || selected.Contains(r.Source, StringComparer.OrdinalIgnoreCase))).ToArray();
        var target = progress.IsExpanded && CurrentJob is { } chosen && matches.Contains(chosen) ? chosen : matches.Length == 1 ? matches[0] : null;
        progress.IsExpanded = true;
        if (target == null) Say(P("해당하는 작업을 아래 목록에서 골라 주세요.", "Choose a matching job from the list below."));
        else if (open) await ShowOutput(target);
        else Stop(target);
        return true;
    }
}
