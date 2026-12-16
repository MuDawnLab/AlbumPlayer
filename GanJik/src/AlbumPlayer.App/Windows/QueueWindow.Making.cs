using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// The queue window's part for the files made behind: what waits in the line of makings and the one being made, each
// with [Make now], earlier, later and [Remove], and [Start all] / [Stop all] for all of them. Shown above the files
// being sent, only while there is something on the line.
public sealed partial class QueueWindow {
    readonly Border makingCard = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 0, 4, 8), IsVisible = false };
    readonly StackPanel activeSection = new();
    readonly TextBlock makingCount = new() { FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
    readonly Button startAll = new() { Classes = { "plain" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(9, 1), Margin = new Thickness(6, 0, 0, 0) };
    readonly Button holdAll = new() { Classes = { "plain" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(9, 1), Margin = new Thickness(6, 0, 0, 0) };
    readonly TextBlock makingHint = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
    readonly Button openWhenSetting = new() { Classes = { "plain" }, FontSize = 11.5, MinHeight = 22, Padding = new Thickness(8, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel makingRows = new();
    readonly HashSet<long> expandedLogs = new();
    readonly Border recentDivider = new() { Height = 1, Margin = new Thickness(0, 10, 0, 8), IsVisible = false };
    readonly StackPanel recentSection = new() { IsVisible = false };
    readonly TextBlock recentTitle = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock recentCount = new() { FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
    readonly Button clearRecent = new() { Classes = { "plain" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(9, 1), Margin = new Thickness(6, 0, 0, 0) };
    readonly StackPanel recentRows = new();
    string makingShown = "";
    string recentShown = "";

    static readonly IBrush RecentDoneColor = new SolidColorBrush(Color.FromRgb(0x2F, 0xA8, 0x62));
    static readonly IBrush RecentFailColor = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
    static readonly IBrush RecentFailBg = new SolidColorBrush(Color.FromArgb(26, 0xE5, 0x48, 0x4D));
    static readonly IBrush RecentFailBorder = new SolidColorBrush(Color.FromArgb(110, 0xE5, 0x48, 0x4D));
    static readonly IBrush RecentCancelColor = new SolidColorBrush(Color.FromRgb(0x88, 0x8F, 0x99));

    void BuildMaking() {
        makingCard[!Border.BackgroundProperty] = makingCard.GetResourceObservable("Panel").ToBinding();
        makingCard[!Border.BorderBrushProperty] = makingCard.GetResourceObservable("Line").ToBinding();
        recentDivider[!Border.BackgroundProperty] = recentDivider.GetResourceObservable("Line").ToBinding();
        var head = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        startAll.Click += (_, _) => catalog.Line.StartAll();
        holdAll.Click += (_, _) => catalog.Line.HoldAll();
        buttons.Children.Add(startAll);
        buttons.Children.Add(holdAll);
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        var name = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Tx.Follow(name, n => n.Text = MakeTexts.Section.Now);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(name);
        left.Children.Add(makingCount);
        head.Children.Add(left);
        activeSection.Children.Add(head);
        var hintRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 2) };
        openWhenSetting.Click += (_, _) => OptionsWindow.Open(this, "queue.make", AppSettings.MakeWhen.Key);
        DockPanel.SetDock(openWhenSetting, Dock.Right);
        hintRow.Children.Add(openWhenSetting);
        hintRow.Children.Add(makingHint);
        activeSection.Children.Add(hintRow);
        activeSection.Children.Add(makingRows);

        var recentHead = new DockPanel { LastChildFill = true };
        clearRecent.Click += (_, _) => catalog.Jobs.ClearFinished();
        DockPanel.SetDock(clearRecent, Dock.Right);
        recentHead.Children.Add(clearRecent);
        var recentLeft = new StackPanel { Orientation = Orientation.Horizontal };
        recentLeft.Children.Add(recentTitle);
        recentLeft.Children.Add(recentCount);
        recentHead.Children.Add(recentLeft);
        recentSection.Children.Add(recentHead);
        recentSection.Children.Add(recentRows);

        var stack = new StackPanel();
        stack.Children.Add(activeSection);
        stack.Children.Add(recentDivider);
        stack.Children.Add(recentSection);
        makingCard.Child = stack;
        catalog.JobsChanged += RefreshMaking;
        Closed += (_, _) => catalog.JobsChanged -= RefreshMaking;
    }

    readonly Dictionary<long, int> waitingOrder = new();
    readonly Dictionary<long, int> completedOrder = new();
    void MoveEntry(long id, int direction) {
        waitingOrder.Clear();
        catalog.Line.Move(id, direction);
    }

    void RefreshMaking() {
        var line = catalog.Line;
        var waiting = line.Snapshot().Where(e => catalog.Jobs.Find(e.Id)?.IsOpen == true).ToArray();
        foreach (var entry in waiting) waitingOrder.TryAdd(entry.Id, waitingOrder.Count);
        IReadOnlyList<MakeEntry> entries = waiting.OrderBy(e => waitingOrder[e.Id]).ToArray();
        var finished = catalog.Jobs.Snapshot()
            .Where(j => !j.IsOpen && j.Kind != JobKind2.Transfer)
            .OrderBy(j => completedOrder.GetValueOrDefault(j.Id, int.MaxValue))
            .ThenByDescending(j => j.EndedAt)
            .ThenByDescending(j => j.Id)
            .ToList();

        foreach (var job in finished) completedOrder.TryAdd(job.Id, completedOrder.Count);
        makingCard.IsVisible = entries.Count > 0 || finished.Count > 0;
        emptyPanel.IsVisible = engine.Batches.Count == 0 && !makingCard.IsVisible && attention.Children.Count == 0;
        clear.IsEnabled = engine.Batches.Any(b => !b.Active) || finished.Count > 0;

        activeSection.IsVisible = entries.Count > 0;
        if (entries.Count == 0) {
            makingShown = "";
            makingRows.Children.Clear();
        } else {
            makingCount.Text = entries.All(line.StoppedFor)
                ? MakeTexts.Count.Format(entries.Count) + " · " + MakeTexts.PausedNow.Now
                : MakeTexts.Count.Format(entries.Count);
            bool paused = line.HeldAll;
            startAll.Content = (paused ? MakeTexts.ResumeQueue : MakeTexts.StartAll).Now;
            ToolTip.SetTip(startAll, (paused ? MakeTexts.ResumeQueueTip : MakeTexts.StartAllTip).Now +
                L.P(" 미리 담은 파일과 멈춘 외부 전송은 그대로 둡니다.", " Prepared files and paused uploads are left alone."));
            if (paused) { if (!startAll.Classes.Contains("chosen")) startAll.Classes.Add("chosen"); }
            else startAll.Classes.Remove("chosen");
            holdAll.Content = MakeTexts.PauseQueue.Now;
            ToolTip.SetTip(holdAll, MakeTexts.PauseQueueTip.Now);
            startAll.IsEnabled = entries.Any(e => !e.External && (paused || !e.Running && line.WhyOf(e) == MakeTexts.Kept.Now));
            holdAll.IsEnabled = !paused || entries.Any(e => !line.StoppedFor(e));
            // Explain a shared wait once. Other entries keep their own reason and exit behavior.
            var kept = entries.Where(e => !e.External && !e.Running && !line.StoppedFor(e) && line.WhyOf(e) == MakeTexts.Kept.Now).ToList();
            bool shared = kept.Count > 1;
            bool allStored = shared && kept.All(e => e.Stored != null);
            makingHint.Text = TextRules.KeepWords(shared
                ? L.PF("대기 중인 {0}개는 [모두 시작]을 누르면 만들어요.", "Press [Start all] to make the {0} queued items.", kept.Count)
                    + (allStored ? " " + MakeTexts.KeepOnExit.Now + "." : "")
                : MakeTexts.WhenSetting.Now);
            if (!Equals(openWhenSetting.Content, MakeTexts.OpenWhenSetting.Now))
                openWhenSetting.Content = MakeTexts.OpenWhenSetting.Now;
            // The rows are made again only when what is on the line or its order changed; their words and progress change in place.
            string shape = L.Code + "|" + paused + "|" + string.Join(",", entries.Select(e => e.Id + (e.Held ? "h" : e.Running ? "r" : "") + (e.Now ? "n" : "") + (e.LiveLog != null ? "l" : "") + (line.StoppedFor(e) ? "s" : "")));
            if (shape != makingShown) {
                makingShown = shape;
                makingRows.Children.Clear();
                for (int i = 0; i < entries.Count; i++) makingRows.Children.Add(MakingRow(entries, i));
            }
            foreach (var row in makingRows.Children.OfType<MakingRowView>()) {
                var entry = row.Entry;
                UpdateMakingBar(row.Bar, entry, line.StoppedFor(entry));
                string why = line.WhyOf(entry);
                string text = StateOf(entry, why, line.StoppedFor(entry), shared && !entry.Running && why == MakeTexts.Kept.Now, allStored);
                if (row.State.Text != text) row.State.Text = text;
                row.UpdateLiveLog(expandedLogs.Contains(entry.Id));
            }
        }

        recentDivider.IsVisible = entries.Count > 0 && finished.Count > 0;
        recentSection.IsVisible = finished.Count > 0;
        if (finished.Count == 0) {
            recentShown = "";
            recentRows.Children.Clear();
            return;
        }
        if (recentTitle.Text != MakeTexts.RecentSection.Now) recentTitle.Text = MakeTexts.RecentSection.Now;
        int failedCount = finished.Count(j => j.Phase == JobPhase.Failed);
        string countText = failedCount > 0
            ? $"{finished.Count} · {FolderTexts.JobsError.Format(failedCount)}"
            : finished.Count.ToString(CultureInfo.InvariantCulture);
        if (recentCount.Text != countText) recentCount.Text = countText;
        if (!Equals(clearRecent.Content, MakeTexts.ClearRecent.Now)) {
            clearRecent.Content = MakeTexts.ClearRecent.Now;
            ToolTip.SetTip(clearRecent, MakeTexts.ClearRecentTip.Now);
        }
        string recentShape = L.Code + "|" + string.Join("|", finished.Select(j => $"{j.Id}:{j.Phase}:{j.Error}:{j.Detail}"));
        if (recentShape != recentShown) {
            recentShown = recentShape;
            recentRows.Children.Clear();
            foreach (var job in finished) recentRows.Children.Add(RecentJobRow(job));
        }
    }

    Control RecentJobRow(JobInfo job) {
        bool isFailed = job.Phase == JobPhase.Failed;
        bool isDone = job.Phase == JobPhase.Done;
        IBrush badgeColor = isFailed ? RecentFailColor : isDone ? RecentDoneColor : RecentCancelColor;
        string badgeText = isFailed ? MakeTexts.StateFailed.Now : isDone ? MakeTexts.StateDone.Now : MakeTexts.StateCancelled.Now;

        var box = new Border {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 8),
            Margin = new Thickness(0, 6, 0, 0),
        };
        if (isFailed) {
            box.Background = RecentFailBg;
            box.BorderBrush = RecentFailBorder;
        } else {
            box[!Border.BackgroundProperty] = box.GetResourceObservable("Paper").ToBinding();
            box[!Border.BorderBrushProperty] = box.GetResourceObservable("Line").ToBinding();
        }

        var stack = new StackPanel();
        var head = new DockPanel { LastChildFill = true };
        var pill = new Border {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 1, 7, 2),
            BorderThickness = new Thickness(1),
            BorderBrush = badgeColor,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = badgeText, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = badgeColor },
        };
        DockPanel.SetDock(pill, Dock.Left);
        head.Children.Add(pill);
        head.Children.Add(new TextBlock {
            Text = TextRules.KeepWords(job.Title),
            FontSize = 13,
            FontWeight = isFailed ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(head);

        string bodyText = isFailed
            ? (!string.IsNullOrWhiteSpace(job.Error) ? job.Error : !string.IsNullOrWhiteSpace(job.Detail) ? job.Detail : job.Doing)
            : job.Detail;
        if (!string.IsNullOrWhiteSpace(bodyText)) {
            var body = new TextBlock {
                Text = TextRules.KeepWords(bodyText),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            };
            if (isFailed) body.Foreground = RecentFailColor;
            else body.Classes.Add("subtle");
            stack.Children.Add(body);
        }

        box.Child = stack;
        return box;
    }

    void UpdateMakingBar(ProgressBar bar, MakeEntry entry, bool paused) {
        var job = catalog.Jobs.Find(entry.Id);
        bool show = entry.Running || (job is { Progress: > 0 });
        bar.IsVisible = show;
        if (!show) return;
        bool held = paused || entry.Held;
        double progress = job?.Progress ?? -1;
        bar.IsIndeterminate = progress < 0 && !held;
        bar.Value = progress >= 0 ? Math.Clamp(progress, 0, 1) : 0;
        bar.Opacity = held ? 0.45 : 1;
    }

    static string ElapsedWords(double seconds) {
        int total = (int)Math.Floor(Math.Max(0, seconds));
        if (total < 60) return MakeTexts.ElapsedSec.Format(total);
        return MakeTexts.ElapsedMin.Format(total / 60, total % 60);
    }

    string StateOf(MakeEntry entry, string why, bool paused, bool shared = false, bool sharedExit = false) {
        var parts = new List<string>();
        if (!entry.Asked) parts.Add(MakeTexts.MadeByItself.Now);
        var job = catalog.Jobs.Find(entry.Id);
        if (entry.Running) {
            if (paused) {
                parts.Add(MakeTexts.PausedNow.Now);
                if (job is { Progress: >= 0 }) parts.Add(((int)Math.Floor(job.Progress * 100)).ToString(CultureInfo.InvariantCulture) + "%");
            } else if (entry.Held) {
                parts.Add(why.Length > 0 ? why : MakeTexts.Waiting.Now);
                if (job is { Progress: >= 0 }) parts.Add(((int)Math.Floor(job.Progress * 100)).ToString(CultureInfo.InvariantCulture) + "%");
            } else {
                if (why.Length > 0) parts.Add(why);
                string detail = job?.Detail ?? "";
                if (detail.Length > 0 && detail != why) {
                    parts.Add(detail);
                    if (job is { Progress: >= 0 } && !detail.Contains('%'))
                        parts.Add(((int)Math.Floor(job.Progress * 100)).ToString(CultureInfo.InvariantCulture) + "%");
                } else {
                    parts.Add(job is { Progress: >= 0 } going
                        ? MakeTexts.Making.Now + " " + ((int)Math.Floor(going.Progress * 100)).ToString(CultureInfo.InvariantCulture) + "%"
                        : MakeTexts.Making.Now);
                }
            }
            if (job is { StartedAt: > 0 }) parts.Add(ElapsedWords(job.ElapsedSeconds));
        } else {
            parts.Add(paused ? MakeTexts.PausedNow.Now : MakeTexts.Waiting.Now);
            if (why.Length > 0 && !paused && !shared) parts.Add(why);
        }
        if (entry.Stored != null && (paused || why == MakeTexts.Kept.Now)) {
            if (!shared || !sharedExit) parts.Add(MakeTexts.KeepOnExit.Now);
        }
        else if (entry.Beside) parts.Add(MakeTexts.SubtitleOnExit.Now);
        return TextRules.KeepWords(string.Join(" · ", parts));
    }

    sealed class MakingRowView : StackPanel {
        public required MakeEntry Entry { get; init; }
        public required ProgressBar Bar { get; init; }
        public required TextBlock State { get; init; }
        public Button? ToggleLogBtn { get; init; }
        public Button? OpenPartialBtn { get; init; }
        public Border? LogBox { get; init; }
        public StackPanel? MemoSection { get; init; }
        public TextBlock? MemoText { get; init; }
        public TextBlock? LogCountText { get; init; }
        public ScrollViewer? LogScroll { get; init; }
        public SelectableTextBlock? LogLinesText { get; init; }
        int lastVersion = -1;

        public void UpdateLiveLog(bool expanded) {
            if (Entry.LiveLog is not { } log) return;
            if (OpenPartialBtn != null)
                OpenPartialBtn.IsEnabled = !string.IsNullOrEmpty(log.OutputPath);
            if (ToggleLogBtn != null) {
                string label = (expanded ? AiConnectTexts.QueueHideLog : AiConnectTexts.QueueShowLog).Now;
                if (!Equals(ToggleLogBtn.Content, label)) ToggleLogBtn.Content = label;
            }
            if (LogBox != null && LogBox.IsVisible != expanded) {
                LogBox.IsVisible = expanded;
                if (expanded) Layouts.Renew(LogBox);
            }
            if (!expanded || LogLinesText == null) return;
            int ver = log.Version;
            if (ver == lastVersion) return;
            lastVersion = ver;

            var (_, memo, _, lines) = log.Snapshot();
            if (MemoSection != null && MemoText != null) {
                bool hasMemo = !string.IsNullOrWhiteSpace(memo);
                MemoSection.IsVisible = hasMemo;
                if (hasMemo) MemoText.Text = TextRules.KeepWords(memo);
            }
            if (LogCountText != null) {
                LogCountText.IsVisible = lines.Length > 0;
                if (lines.Length > 0) LogCountText.Text = AiConnectTexts.QueueLogCount.Format(lines.Length);
            }

            bool wasAtBottom = LogScroll == null
                || LogScroll.Extent.Height <= LogScroll.Viewport.Height + 2
                || LogScroll.Offset.Y >= LogScroll.Extent.Height - LogScroll.Viewport.Height - 28;

            if (lines.Length == 0) {
                LogLinesText.Text = TextRules.KeepWords(AiConnectTexts.QueueLogEmpty.Now);
                LogLinesText.Classes.Set("subtle", true);
            } else {
                var sb = new StringBuilder(lines.Length * 48);
                int start = Math.Max(0, lines.Length - 250);
                for (int i = start; i < lines.Length; i++) {
                    if (sb.Length > 0) sb.Append('\n');
                    var l = lines[i];
                    string orig = l.Original.Replace('\r', ' ').Replace('\n', ' ').Trim();
                    string tr = l.Translated.Replace('\r', ' ').Replace('\n', ' ').Trim();
                    if (orig.Length > 0)
                        sb.Append('[').Append(l.Time).Append("] ").Append(orig).Append("  →  ").Append(tr);
                    else
                        sb.Append('[').Append(l.Time).Append("] ").Append(tr);
                }
                LogLinesText.Text = sb.ToString();
                LogLinesText.Classes.Set("subtle", false);
            }

            if (wasAtBottom && LogScroll != null) {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    LogScroll.ScrollToEnd();
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
        }
    }

    static void OpenFileInDefaultApp(string? path) {
        if (string.IsNullOrWhiteSpace(path)) return;
        _ = Task.Run(() => {
            try {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            } catch (Exception ex) {
                ErrorLog.Quiet(ex);
            }
        });
    }

    MakingRowView MakingRow(IReadOnlyList<MakeEntry> entries, int index) {
        var entry = entries[index];
        var line = catalog.Line;
        var row = new DockPanel { LastChildFill = true };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 340 };
        Button Small(LocalText label, LocalText? tip, Action run) {
            var button = new Button { Classes = { "plain" }, Content = label.Now, FontSize = 12, MinHeight = 24, Padding = new Thickness(7, 1), Margin = new Thickness(5, 0, 0, 4) };
            if (tip != null) ToolTip.SetTip(button, tip.Now);
            button.Click += (_, _) => run();
            buttons.Children.Add(button);
            return button;
        }
        long id = entry.Id;
        Button? toggleLogBtn = null;
        Button? openPartialBtn = null;
        Border? logBox = null;
        StackPanel? memoSection = null;
        TextBlock? memoText = null;
        TextBlock? logCountText = null;
        ScrollViewer? logScroll = null;
        SelectableTextBlock? logLinesText = null;

        if (entry.LiveLog != null) {
            bool isExpanded = expandedLogs.Contains(id);
            toggleLogBtn = Small(isExpanded ? AiConnectTexts.QueueHideLog : AiConnectTexts.QueueShowLog, null, () => {
                if (!expandedLogs.Add(id)) expandedLogs.Remove(id);
                RefreshMaking();
            });
            openPartialBtn = Small(AiConnectTexts.QueueOpenPartial, AiConnectTexts.QueueOpenPartialTip, () => OpenFileInDefaultApp(entry.LiveLog?.OutputPath));
            openPartialBtn.IsEnabled = !string.IsNullOrEmpty(entry.LiveLog.OutputPath);

            memoText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            memoSection = new StackPanel { IsVisible = false, Margin = new Thickness(0, 0, 0, 6) };
            memoSection.Children.Add(new TextBlock { Text = AiConnectTexts.QueueLogMemoTitle.Now, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Classes = { "subtle" } });
            memoSection.Children.Add(memoText);
            var memoDivider = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 0) };
            memoDivider[!Border.BackgroundProperty] = memoDivider.GetResourceObservable("Line").ToBinding();
            memoSection.Children.Add(memoDivider);

            logCountText = new TextBlock { FontSize = 11.5, Classes = { "subtle" }, Margin = new Thickness(0, 0, 0, 4), IsVisible = false };
            logLinesText = new SelectableTextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            logScroll = new ScrollViewer {
                MaxHeight = 200,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = logLinesText,
            };

            var logStack = new StackPanel();
            logStack.Children.Add(memoSection);
            logStack.Children.Add(logCountText);
            logStack.Children.Add(logScroll);
            logBox = new Border {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 8),
                Margin = new Thickness(0, 4, 0, 2),
                IsVisible = isExpanded,
                Child = logStack,
            };
            logBox[!Border.BackgroundProperty] = logBox.GetResourceObservable("Paper").ToBinding();
            logBox[!Border.BorderBrushProperty] = logBox.GetResourceObservable("Line").ToBinding();
        }

        if (entry.External && line.StoppedFor(entry))
            Small(new("전송 재개", "Resume sending"), new("이 작업만 이어서 진행합니다. 추가 요금이 발생할 수 있습니다.",
                "Only this job resumes. Further charges may apply."), () => line.ResumeExternal(id));
        if ((!entry.Running || entry.Held) && !entry.Now && !line.StoppedFor(entry) && !entry.Beside) Small(MakeTexts.MakeNow, MakeTexts.MakeNowTip, () => line.MakeNow(id));
        if (!entry.Running) {
            // (Earlier or later among those of its kind: what the person asked for stays before what is made by itself.)
            var waiting = entries.Where(e => !e.Running).ToList();
            int at = waiting.IndexOf(entry);
            bool up = at > 0 && waiting[at - 1].Asked == entry.Asked && waiting[at - 1].Now == entry.Now;
            bool down = at >= 0 && at < waiting.Count - 1 && waiting[at + 1].Asked == entry.Asked && waiting[at + 1].Now == entry.Now;
            Small(MakeTexts.Earlier, null, () => MoveEntry(id, -1)).IsEnabled = up;
            Small(MakeTexts.Later, null, () => MoveEntry(id, 1)).IsEnabled = down;
        }
        Small(MakeTexts.TakeOff, MakeTexts.TakeOffTip, () => catalog.Jobs.Cancel(id));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = TextRules.KeepWords(entry.Title), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        var bar = new ProgressBar { Height = 5, MinHeight = 5, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 4, 8, 2), CornerRadius = new CornerRadius(2.5), IsVisible = false };
        UpdateMakingBar(bar, entry, line.StoppedFor(entry));
        words.Children.Add(bar);
        var stateBlock = new TextBlock { Text = StateOf(entry, line.WhyOf(entry), line.StoppedFor(entry)), FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } };
        words.Children.Add(stateBlock);
        row.Children.Add(words);

        var view = new MakingRowView {
            Margin = new Thickness(0, 7, 0, 0),
            Entry = entry,
            Bar = bar,
            State = stateBlock,
            ToggleLogBtn = toggleLogBtn,
            OpenPartialBtn = openPartialBtn,
            LogBox = logBox,
            MemoSection = memoSection,
            MemoText = memoText,
            LogCountText = logCountText,
            LogScroll = logScroll,
            LogLinesText = logLinesText,
        };
        view.Children.Add(row);
        if (logBox != null) view.Children.Add(logBox);
        view.UpdateLiveLog(expandedLogs.Contains(id));
        return view;
    }
}
