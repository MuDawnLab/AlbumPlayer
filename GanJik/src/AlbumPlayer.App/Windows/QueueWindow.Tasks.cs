using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

public sealed partial class QueueWindow {
    internal static string WorkLabel(BatchTask? kind) => kind switch {
        BatchTask.Both => P("자막 만들고 번역", "Transcribe & translate"),
        BatchTask.Recognise => P("자막 만들기", "Transcribe"),
        BatchTask.Translate => P("한국어 번역", "Translate to Korean"),
        BatchTask.Restore => P("사진 색 보정", "Restore colors"),
        BatchTask.Enlarge => P("사진 2배 확대", "Enlarge photo 2×"),
        BatchTask.Smooth => P("영상 보간", "Interpolate video"),
        BatchTask.Voice => P("대화 소리 추출", "Extract dialogue"),
        _ => P("나중에 선택", "Choose later")
    };

    internal static MenuEntry[] WorkChoices(string[] paths, bool folders, Action<BatchTask?> choose,
        BatchTask? current = null, bool setting = false) {
        bool Eligible(BatchTask task) => folders || paths.Any(p => AiWorkWindow.IsForFile(task, p));
        MenuEntry Item(BatchTask task) => new(WorkLabel(task), () => choose(task)) {
            Marked = current == task,
            About = P("대기열에서 설정을 확인한 뒤 시작합니다.", "Review settings before starting from the queue.")
        };
        BatchTask[] common = [BatchTask.Recognise, BatchTask.Translate, BatchTask.Both, BatchTask.Enlarge];
        BatchTask[] other = [BatchTask.Restore, BatchTask.Smooth, BatchTask.Voice];
        var list = common.Where(Eligible).Select(Item).ToList();
        if (list.Count > 0) list.Add(MenuEntry.Divider);
        void Sub(string title, BatchTask[] tasks) {
            var lines = tasks.Where(Eligible).Select(Item).ToArray();
            if (lines.Length > 0) list.Add(new MenuEntry(title) { Under = lines });
        }
        Sub(P("내 PC에서 처리", "Process on this PC"), other);
        list.Add(new MenuEntry(setting ? WorkLabel(null) : P("나중에 작업 선택", "Choose task later"), () => choose(null)));
        return list.ToArray();
    }

    internal sealed partial class DraftPage {
        internal AiWorkWindow? InlineReview { get; private set; }
        void ChangeWork(Button sender, AiDraft[] selected) {
            if (selected.Length == 0 || store.Error) return;
            MenuFrame.Show(sender, WorkChoices(selected.Select(x => x.Source.Path).ToArray(), false, work => {
                if (store.Error || stop.IsCancellationRequested) return;
                var ids = selected.Where(x => work == null || AiWorkWindow.IsForFile(work.Value, x.Source.Path))
                    .Select(x => x.Id).ToHashSet();
                store.Assign(ids, work);
                Tell(ids.Count == selected.Length ? "" : PF("대상 파일 {0}개만 바꿨습니다. 나머지는 그대로입니다.",
                    "Changed {0} compatible files. Other tasks are unchanged.", ids.Count));
            }, selected.All(x => x.Work == selected[0].Work) ? selected[0].Work : null, true));
        }
        void LeaveReview() {
            if (InlineReview is not { } work) return;
            InlineReview = null;
            Content = main;
            work.Close();
        }
        void ShowReview(AiDraft[] selected, BatchTask kind) {
            LeaveReview();
            var sources = selected.Select(x => x.Source).ToArray();
            var work = new AiWorkWindow(catalog, sources.Select(x => x.Path).ToArray(), false,
                initial: kind, expected: sources, subtitleTarget: kind is BatchTask.Translate or BatchTask.Both ? "ko" : null,
                queueHost: owner) { DraftSelection = selected };
            InlineReview = work;
            work.DraftStarted = () => Dispatcher.UIThread.Post(() => {
                if (InlineReview == work) { LeaveReview(); }
            });
            var back = SmallButton(P("‹ 목록으로", "‹ Back to list"), LeaveReview);
            var top = Row(back);
            top.Margin = new Thickness(0,0,0,4);
            DockPanel.SetDock(top, Dock.Top);
            Content = new DockPanel { Children = { top, work.ReviewInQueue() } };
        }
    }
}
