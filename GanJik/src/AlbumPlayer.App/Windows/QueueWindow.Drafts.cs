using System.Collections.ObjectModel;
using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

public sealed partial class QueueWindow {
    internal static string AddLabel => P("AI 대기열에 추가", "Add to AI queue");
    readonly Panel pages = new();
    readonly Button filesTab = SmallButton(), draftsTab = SmallButton(), activityTab = SmallButton();
    Control filesPage = null!;
    AiQueueWindow? activity;
    DraftPage? drafts;
    readonly CancellationTokenSource lifetime = new();
    internal DraftPage Drafts => drafts ??= new DraftPage(this, catalog, lifetime.Token);

    static Button SmallButton(string? label = null, Action? action = null) {
        var button = new Button { Content = label, Classes = { "plain" }, FontSize = 13, MinWidth = 0,
            MinHeight = 27, Padding = new Thickness(9, 3) };
        if (action != null) button.Click += (_, _) => action();
        return button;
    }

    void SetupPages(Control files) {
        filesPage = files;
        filesTab.IsEnabled = transfers != null;
        filesTab.Click += (_, _) => Switch(filesPage);
        draftsTab.Click += (_, _) => ShowDrafts();
        activityTab.Click += (_, _) => ShowActivity();
        var tabs = new WrapPanel { Margin = new Thickness(12, 7, 12, 3), ItemSpacing = 6, LineSpacing = 4,
            Children = { filesTab, draftsTab, activityTab } };
        DockPanel.SetDock(tabs, Dock.Top);
        Body = new DockPanel { Children = { tabs, pages } };
        if (transfers != null) Switch(files); else ShowActivity();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => {
            if (FolderWindow.DraggingNow == null && !e.DataTransfer.Contains(DataFormat.File)) return;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) => {
            try {
                var paths = FolderWindow.DraggingNow?.ToArray() ??
                    e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
                if (paths.Length == 0) return;
                e.DragEffects = DragDropEffects.Copy;
                e.Handled = true;
                ShowDrafts();
                _ = Drafts.Add(paths);
            } catch (Exception ex) { ErrorLog.Quiet(ex); }
        });
        Closed += (_, _) => lifetime.Cancel();
    }

    void Switch(Control page) {
        if (!pages.Children.Contains(page)) pages.Children.Add(page);
        foreach (var view in pages.Children) view.IsVisible = view == page;
        filesTab.Classes.Set("chosen", page == filesPage);
        draftsTab.Classes.Set("chosen", page == drafts);
        activityTab.Classes.Set("chosen", page == activity);
        RefreshPages();
    }

    internal void ShowActivity(Guid? selected = null) {
        activity ??= new AiQueueWindow(catalog, this);
        Switch(activity);
        activity.FocusJob(selected);
    }
    internal void ShowDrafts() => Switch(Drafts);
    internal static string ProgressLabel => P("진행·결과", "Progress & results");
    internal static void OpenProgress(Catalog catalog, string[] paths) {
        var scope = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var latest = catalog.AiHistory.Snapshot().Where(x => scope.Contains(x.Source)).MaxBy(x => x.Started);
        AiQueueWindow.Open(catalog, latest?.Id);
    }
    internal static Button PreparedListButton(Catalog catalog, Window owner) {
        var list = SmallButton("", () => Show(catalog, null, true)?.ShowDrafts());
        var store = catalog.AiDrafts;
        void Refresh() => list.Content = PF("담은 목록 {0}", "Saved list ({0})", store.Snapshot.Length);
        owner.Opened += async (_, _) => {
            store.Changed += Refresh;
            await store.Ready;
            Refresh();
        };
        owner.Closed += (_, _) => store.Changed -= Refresh;
        Refresh();
        return list;
    }
    internal static void Prepare(Catalog catalog, AiSource[] sources) {
        if (Show(catalog, null, true) is not { } queue) return;
        queue.ShowDrafts();
        _ = queue.Drafts.Add(sources.Select(x => x.Path).ToArray(), expected: sources);
    }
    internal static void Prepare(Catalog catalog, string[] paths, bool folders, BatchTask? work = null) {
        if (Show(catalog, null, true) is not { } queue) return;
        queue.ShowDrafts();
        if (folders) queue.Drafts.ChooseScope(paths, work);
        else _ = queue.Drafts.Add(paths, work: work);
    }

    void RefreshPages() {
        static void Label(Button button, string text) { if (!Equals(text, button.Content)) button.Content = text; }
        Label(filesTab, P("파일 작업", "Files"));
        int count = catalog.AiDrafts.Snapshot.Length;
        Label(draftsTab, P("미리 담기", "Prepare") + (count > 0 ? $" ({count})" : ""));
        int active = catalog.AiHistory.Snapshot().Count(x => x.Active);
        Label(activityTab, P("AI 진행·결과", "AI progress") + (active > 0 ? $" ({active})" : ""));
        if (activity?.IsVisible == true) activity.Refresh();
    }

    internal sealed partial class DraftPage : UserControl {
        readonly QueueWindow owner;
        readonly Catalog catalog;
        readonly AiDrafts store;
        readonly CancellationToken stop;
        readonly ObservableCollection<AiDraft> rows = [];
        readonly ListBox items = new();
        readonly CheckBox recursive = new() { Content = P("하위 폴더 포함", "Include subfolders"), FontSize = 13 };
        readonly TextBlock message = Words(), guide = Words(), storage = Words(), scopeLabel = Words();
        readonly Button review, all, clear, remove, retry;
        readonly StackPanel scope = new() { Spacing = 4, IsVisible = false };
        readonly DockPanel main = new();
        string[] folderSelection = [];
        BatchTask? folderTask;
        readonly Button assign = SmallButton(P("작업 지정 ▾", "Set task ▾"));
        int reading;

        static TextBlock Words() => new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
        static string FolderName(string path) {
            var folder = Path.GetDirectoryName(path) ?? "";
            var root = Path.GetPathRoot(folder) ?? "";
            var last = Path.GetFileName(folder);
            return folder.Length > root.Length + last.Length ? Path.Combine(root, "…", last) : folder;
        }
        static WrapPanel Row(params Control[] controls) {
            var panel = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
            foreach (var item in controls) panel.Children.Add(item);
            return panel;
        }
        internal DraftPage(QueueWindow owner, Catalog catalog, CancellationToken stop) {
            (this.owner, this.catalog, this.stop) = (owner, catalog, stop);
            store = catalog.AiDrafts;
            Margin = new Thickness(13, 7, 13, 10);
            var add = Row(SmallButton(P("파일 추가…", "Add files…"), () => _ = Pick(false)),
                SmallButton(P("폴더 추가…", "Add folders…"), () => _ = Pick(true)),
                SmallButton(P("파일 이름으로 찾기…", "Find by name…"), ShowSearch), recursive);
            guide.Text = P("사진·영상이나 폴더를 끌어 놓으세요. 목록에 담을 때는 파일을 보내지 않으며 요금도 들지 않습니다.",
                "Drop photos and videos here. Only the list is saved. No files are sent and no charges apply.");
            guide.Classes.Add("subtle");
            scope.Children.Add(scopeLabel);
            scope.Children.Add(Row(SmallButton(P("폴더에서 담기", "Add from folders"), () => {
                var paths = folderSelection;
                folderSelection = [];
                scope.IsVisible = false;
                _ = Add(paths, work: folderTask);
            }), SmallButton(WorkTexts.Cancel.Now, () => { folderSelection = []; scope.IsVisible = false; Refresh(); })));
            var top = new StackPanel { Spacing = 5, Margin = new Thickness(0,0,0,6), Children = { add, guide, scope } };
            var scroll = new ScrollViewer { Content = top, MaxHeight = 165 };
            DockPanel.SetDock(scroll, Dock.Top);
            items.ItemsSource = rows;
            items.ItemTemplate = new FuncDataTemplate<AiDraft>((draft, _) => draft == null ? null : Draw(draft));
            all = SmallButton(P("전체 선택", "Select all"), () => store.Select(rows.Select(x => x.Id).ToHashSet(), true));
            clear = SmallButton(P("선택 해제", "Uncheck all"), () => store.Select(rows.Select(x => x.Id).ToHashSet(), false));
            remove = SmallButton(P("선택한 항목 빼기", "Remove checked"), () => store.Remove(Selected().Select(x => x.Id).ToHashSet()));
            ToolTip.SetTip(remove, P("목록에서만 뺍니다. 원본 파일은 그대로입니다.", "Removes entries from this list only. Originals are kept."));
            retry = SmallButton(P("다시 저장", "Save again"), () => { try { store.RetrySave(); } catch (InvalidOperationException) { Refresh(); } });
            assign.Click += (_, _) => ChangeWork(assign, Selected());
            review = SmallButton("", () => _ = Review());
            review.Classes.Add("chosen");
            message.MaxLines = 2;
            message.IsVisible = false;
            message.TextTrimming = TextTrimming.CharacterEllipsis;
            var bottom = new StackPanel { Spacing = 5, Margin = new Thickness(0,5,0,0), Children = {
                message, Row(all, clear, assign, remove), Row(review, storage, retry)
            }};
            DockPanel.SetDock(bottom, Dock.Bottom);
            main.Children.Add(scroll);
            main.Children.Add(bottom);
            main.Children.Add(items);
            Content = main;
            store.Changed += Refresh;
            owner.Closed += (_, _) => { store.Changed -= Refresh; LeaveReview(); };
            owner.Activated += (_, _) => InlineReview?.RefreshInQueue();
            Refresh();
            _ = Load();
        }

        async Task Load() {
            await store.Ready;
            if (!stop.IsCancellationRequested) Refresh();
        }

        Control Draw(AiDraft row) {
            var label = new TextBlock { Text = Path.GetFileName(row.Source.Path), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
                FontSize = 14, FontWeight = FontWeight.SemiBold };
            var folder = new TextBlock { Text = FolderName(row.Source.Path), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
                FontSize = 12, Classes = { "subtle" } };
            var check = new CheckBox { IsChecked = row.Selected, Content = new StackPanel { Children = { label, folder } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(check, row.Source.Path);
            check.IsCheckedChanged += (_, _) => store.Select([row.Id], check.IsChecked == true);
            var task = SmallButton(WorkLabel(row.Work) + " ▾");
            task.MaxWidth = 142;
            task.Content = new TextBlock { Text = WorkLabel(row.Work) + " ▾", MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(task, WorkLabel(row.Work));
            task.Click += (_, _) => ChangeWork(task, [row]);
            var up = SmallButton("↑", () => store.Move(row.Id, -1));
            var down = SmallButton("↓", () => store.Move(row.Id, 1));
            var drop = SmallButton("×", () => store.Remove([row.Id]));
            ToolTip.SetTip(up, WorkTexts.Earlier.Now);
            ToolTip.SetTip(down, WorkTexts.Later.Now);
            ToolTip.SetTip(drop, P("목록에서만 빼기", "Remove from list only"));
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                Children = { task, up, down, drop } };
            DockPanel.SetDock(controls, Dock.Right);
            return new DockPanel { Children = { controls, check } };
        }

        AiDraft[] Selected() => store.Snapshot.Where(x => x.Selected).ToArray();
        void Refresh() {
            var next = store.Snapshot;
            // Keep the visible rows and scroll position when checking, appending or moving an item.
            if (rows.Count > next.Length) {
                var keep = next.Select(x => x.Id).ToHashSet();
                for (int i = rows.Count - 1; i >= 0; i--) if (!keep.Contains(rows[i].Id)) rows.RemoveAt(i);
            }
            for (int i = 0; i < next.Length; i++) {
                if (i >= rows.Count) rows.Add(next[i]);
                else if (rows[i] != next[i]) rows[i] = next[i];
            }
            int count = next.Count(x => x.Selected);
            int groups = next.Where(x => x.Selected).Select(x => x.Work).Distinct().Count();
            review.Content = groups > 1 ? PF("작업 {0}종 확인…", "Review {0} tasks…", groups)
                : PF("선택한 {0}개 확인…", "Review {0} files…", count);
            assign.IsEnabled = count > 0 && reading == 0 && !store.Error;
            guide.IsVisible = next.Length == 0 && !scope.IsVisible;
            review.IsEnabled = count > 0 && reading == 0 && !store.Error;
            all.IsEnabled = count < next.Length;
            clear.IsEnabled = remove.IsEnabled = count > 0;
            retry.IsVisible = store.CanRetry;
            storage.VerticalAlignment = VerticalAlignment.Center;
            storage.Text = store.Error ? P("목록을 읽거나 저장하지 못했습니다.", "Cannot read or save the list.") :
                !store.Saved.IsCompleted ? P("저장 중", "Saving") : P("자동 저장", "Saved automatically");
            owner.RefreshPages();
        }

        void Tell(string text) {
            message.Text = text;
            message.IsVisible = text.Length > 0;
            ToolTip.SetTip(message, text);
        }

        internal void ChooseScope(string[] paths, BatchTask? work = null) {
            LeaveReview();
            folderTask = work;
            Content = main;
            folderSelection = paths;
            scopeLabel.Text = PF("폴더 {0}개 · {1}  (하위 폴더는 위에서 선택)", "{0} folders · {1}  (subfolders optional above)",
                paths.Length, Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0])));
            ToolTip.SetTip(scopeLabel, string.Join("\n", paths.Take(15)));
            if (work != null) scopeLabel.Text += " · " + WorkLabel(work);
            scope.IsVisible = true;
            guide.IsVisible = false;
        }
        async Task Pick(bool folders) {
            try {
                var paths = folders
                    ? (await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = true }))
                        .Select(f => f.TryGetLocalPath()).OfType<string>().ToArray()
                    : (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true }))
                        .Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
                if (paths.Length > 0) await Add(paths);
            } catch (Exception e) { Tell(FriendlyError.Explain(e)); }
        }
        internal async Task Add(string[] paths, bool? include = null, AiSource[]? expected = null, BatchTask? work = null) {
            LeaveReview();
            Content = main;
            folderSelection = [];
            scope.IsVisible = false;
            ++reading;
            Refresh();
            Tell(P("사진과 영상을 찾고 있습니다.", "Looking for photos and videos."));
            try {
                bool below = include ?? recursive.IsChecked == true;
                await store.Ready;
                var found = await Task.Run(() => AiDrafts.Collect(paths, below, stop), stop);
                stop.ThrowIfCancellationRequested();
                if (expected != null && !expected.SequenceEqual(found.Files)) { Tell(AiWorkWindow.Changed); return; }
                var allowed = found.Files.Where(x => work == null || AiWorkWindow.IsForFile(work.Value, x.Path)).ToArray();
                var added = store.Add(allowed, work);
                int skipped = found.Files.Count - allowed.Length;
                Tell((found.Folders == 0 ? "" : below ? P("하위 폴더 포함 · ", "Including subfolders · ") : P("선택한 폴더만 · ", "Direct only · ")) +
                    PF("담음 {0}개 · 중복 {1}개 · 열 수 없음 {2}개", "Added {0} · duplicate {1} · unavailable {2}", added, allowed.Length - added, found.Missing) +
                    (skipped == 0 ? "" : PF(" · 작업 대상 아님 {0}개", " · not applicable {0}", skipped)));
            } catch (OperationCanceledException) { }
            catch (Exception e) { Tell(FriendlyError.Explain(e)); }
            finally { --reading; Refresh(); }
        }

        internal async Task Review(AiDraft[]? group = null) {
            if (!review.IsEnabled) return;
            var selected = group ?? Selected();
            if (selected.Length == 0) return;
            if (selected.Select(x => x.Work).Distinct().Skip(1).Any()) {
                MenuFrame.Show(review, selected.GroupBy(x => x.Work).Select(g =>
                    new MenuEntry(WorkLabel(g.Key) + "  (" + g.Count() + ")", () => _ = Review(group: g.ToArray()))).ToArray());
                return;
            }
            ++reading;
            Refresh();
            try {
                var missing = await Task.Run(() => selected.Where(x => !x.Source.Current()).ToArray(), stop);
                if (stop.IsCancellationRequested || !selected.SequenceEqual(Selected().Where(x => group == null || x.Work == selected[0].Work))) return;
                if (missing.Length > 0) {
                    Tell(PF("위치나 내용이 달라진 파일 {0}개를 제외하거나 다시 담으세요. {1}",
                        "Uncheck or add these {0} changed or missing files again. {1}", missing.Length,
                        string.Join(", ", missing.Select(x => Path.GetFileName(x.Source.Path)))));
                    return;
                }
                var paths = selected.Select(x => x.Source.Path).ToArray();
                var sources = selected.Select(x => x.Source).ToArray();
                if (selected[0].Work is { } kind) {
                    ShowReview(selected, kind);
                    return;
                }
                var work = new AiWorkWindow(catalog, paths, false, expected: sources) { DraftSelection = selected };
                work.Show();
            } catch (OperationCanceledException) { }
            catch (Exception e) { Tell(FriendlyError.Explain(e)); }
            finally { --reading; Refresh(); }
        }
    }
}
