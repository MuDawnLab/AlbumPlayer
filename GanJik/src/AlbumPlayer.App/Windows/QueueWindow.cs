using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Files;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The file queue: every move and copy that is waiting, running, paused or done, with how far each one is. Each
/// has its own buttons (pause, go on, cancel, earlier, later, to the front, change to copy, take off the list) and
/// a list of its files that can be unfolded. Files the program could not make sure about after a restart are
/// listed at the top until the person says they have looked. The window only reads what the queue holds; closing
/// it stops nothing.
/// </summary>
public sealed partial class QueueWindow : AppWindow {
    static QueueWindow? open;

    readonly Catalog catalog;
    readonly TransferEngine? transfers;
    TransferEngine engine => transfers ?? throw new InvalidOperationException();
    readonly StackPanel list = new() { Margin = new Thickness(10, 0, 6, 10) };
    readonly TextBlock summary = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button pauseAll = new() { Classes = { "plain" }, Margin = new Thickness(6, 0, 0, 0) }, clear = new() { Classes = { "plain" }, Margin = new Thickness(6, 0, 0, 0) };
    readonly TextBlock empty = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } };
    // [대기열 설정]: always in the top row, opens the settings at the queue chapter.
    readonly Button settings = new() { Classes = { "plain" }, Margin = new Thickness(6, 0, 0, 0) };
    readonly StackPanel emptyPanel = new() { Spacing = 8, Margin = new Thickness(4, 10, 4, 0) };
    readonly List<Card> cards = new();
    readonly StackPanel attention = new() { Margin = new Thickness(0, 0, 4, 8) };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(400) };
    string attentionShown = "";

    /// <summary>Raised when the window was closed while files are still being sent (they go on being sent).</summary>
    public static event Action? ClosedWhileWorking;

    public static QueueWindow? Current => open;

    /// <summary>Opens the queue window (or brings the open one up). It is a window of its own, not owned by a folder
    /// window: it stays when that one is closed.</summary>
    public static QueueWindow? Show(Catalog catalog, Window? near, bool activate) {
        if (open == null) {
            open = new QueueWindow(catalog, catalog.Files) { ShowActivated = activate };
            if (near != null) {
                open.WindowStartupLocation = WindowStartupLocation.Manual;
                open.Position = new PixelPoint(near.Position.X + 60, near.Position.Y + 60);
            } else open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            open.Show();
            return open;
        }
        if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
        if (activate) open.Activate();
        return open;
    }

    public static void CloseIfOpen() => open?.Close();

    internal QueueWindow(Catalog catalog) : this(catalog, catalog.Files) => ShowActivity();
    internal QueueWindow(Catalog catalog, TransferEngine? transfers) : base(false) {
        this.catalog = catalog;
        this.transfers = transfers;
        SetBaseSize(720, 560, 380, 345);
        var top = new DockPanel { Margin = new Thickness(14, 10, 14, 8), LastChildFill = true };
        var buttons = new WrapPanel { LineSpacing = 5 };
        DockPanel.SetDock(buttons, Dock.Top);
        pauseAll.Click += (_, _) => { if (Working) engine.PauseAll(); else engine.ResumeAll(); };
        clear.Click += (_, _) => { engine.ClearEnded(); catalog.Jobs.ClearFinished(); };
        buttons.Children.Add(pauseAll);
        buttons.Children.Add(clear);
        settings.Click += (_, _) => OptionsWindow.Open(this, "queue");
        buttons.Children.Add(settings);
        top.Children.Add(buttons);
        top.Children.Add(summary);
        var whole = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(top, Dock.Top);
        whole.Children.Add(top);
        whole.Children.Add(new ScrollViewer { Content = list, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        SetupPages(whole);
        list.Children.Add(attention);
        BuildMaking();
        list.Children.Add(makingCard);
        emptyPanel.Children.Add(empty);
        list.Children.Add(emptyPanel);
        catalog.FileWorkChanged += Refresh;
        tick.Tick += (_, _) => Refresh();
        tick.Start();
        Closed += (_, _) => {
            tick.Stop();
            catalog.FileWorkChanged -= Refresh;
            if (ReferenceEquals(open, this)) open = null;
            if (Working) ClosedWhileWorking?.Invoke();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        // Runs at once too (Tx.Follow does): only now, when the parts on top are in the list, so the cards come after them.
        Tx.Follow(this, w => { w.Title = L.P("대기열", "Queue"); Refresh(); });
    }

    bool Working => transfers?.Batches.Any(b => b.State is BatchState.Running or BatchState.Waiting) == true;

    void Refresh() {
        RefreshPages();
        if (transfers == null) return;
        using var doing = LagWatch.Doing("queue window: refresh");
        var batches = engine.Batches;
        if (batches.Count != cards.Count || batches.Where((b, i) => !ReferenceEquals(cards[i].Batch, b)).Any()) {
            var old = cards.ToDictionary(c => c.Batch);
            cards.Clear();
            // Its own rows only, wherever they stand: a card left in the list would be added a second time, which Avalonia
            // refuses, and the list's children and what it draws would no longer agree.
            for (int i = list.Children.Count - 1; i >= 0; i--)
                if (list.Children[i] is Card || ReferenceEquals(list.Children[i], emptyPanel)) list.Children.RemoveAt(i);
            foreach (var batch in batches) {
                if (!old.TryGetValue(batch, out var card)) card = new Card(this, batch);
                cards.Add(card);
                list.Children.Add(card);
            }
            if (batches.Count == 0) list.Children.Add(emptyPanel);
        }

        empty.Text = TextRules.KeepWords(WorkTexts.QueueEmpty.Now);
        if (!Equals(settings.Content, WorkTexts.QueueSettings.Now)) settings.Content = WorkTexts.QueueSettings.Now;
        for (int i = 0; i < cards.Count; i++) cards[i].Update(i, cards.Count);
        int waiting = batches.Count(b => b.State == BatchState.Waiting), paused = batches.Count(b => b.State == BatchState.Paused);
        bool running = batches.Any(b => b.State == BatchState.Running);
        long left = batches.Where(b => b.Active).Sum(b => b.TotalBytes - b.DoneBytes);
        string words;
        if (!batches.Any(b => b.Active)) words = batches.Count == 0 ? "" : WorkTexts.QueueAllDone.Now;
        else {
            var parts = new List<string> { WorkTexts.QueueLeft.Format(FileTexts.Bytes(left)) };
            if (running) parts.Add(WorkTexts.QueueSendingOne.Now);
            if (waiting > 0) parts.Add(WorkTexts.QueueWaiting.Format(waiting));
            if (paused > 0) parts.Add(WorkTexts.QueuePaused.Format(paused));
            words = string.Join(" · ", parts);
        }
        summary.IsVisible = words.Length > 0;
        if (summary.Text != words) { summary.Text = words; ToolTip.SetTip(summary, words); }
        bool working = running || waiting > 0;
        string pauseWords = (working ? WorkTexts.PauseAll : WorkTexts.ResumeAll).Now;
        if (!Equals(pauseAll.Content, pauseWords)) pauseAll.Content = pauseWords;
        pauseAll.IsEnabled = working || paused > 0;
        if (!Equals(clear.Content, WorkTexts.ClearFinished.Now)) { clear.Content = WorkTexts.ClearFinished.Now; ToolTip.SetTip(clear, WorkTexts.ClearFinishedTip.Now); }
        clear.IsEnabled = batches.Any(b => !b.Active) || catalog.Jobs.Snapshot().Any(j => !j.IsOpen && j.Kind != JobKind2.Transfer);
        ShowAttention();
        RefreshMaking();
    }

    // Files the program could not make sure about: listed first, each with what to look at, until dismissed.
    void ShowAttention() {
        var files = engine.NeedsPerson;
        string key = L.Code + "|" + string.Join("|", files.Select(f => f.JobId));
        if (key == attentionShown) return;
        attentionShown = key;
        attention.Children.Clear();
        attention.IsVisible = files.Count > 0;
        if (files.Count == 0) return;
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10) };
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Panel").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("Accent").ToBinding();
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = WorkTexts.NeedsPersonTitle.Format(files.Count), FontSize = 13, FontWeight = FontWeight.SemiBold });
        stack.Children.Add(new TextBlock { Text = TextRules.KeepWords(WorkTexts.NeedsPersonHint.Now), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 4), Classes = { "subtle" } });
        var table = catalog.Model.Volumes;
        foreach (var file in files) {
            var line = new DockPanel { Margin = new Thickness(0, 5, 0, 0), LastChildFill = true };
            var looked = new Button { Classes = { "plain" }, Content = WorkTexts.Looked.Now, MinHeight = 26, Padding = new Thickness(9, 2), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
            looked.Click += (_, _) => engine.Dismiss(file).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
            DockPanel.SetDock(looked, Dock.Right);
            line.Children.Add(looked);
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = TextRules.KeepWords(file.Name), FontSize = 13, TextWrapping = TextWrapping.Wrap });
            string from = table.FullPath(file.Source) is { } source ? PathText.Parent(source) ?? "" : "", to = table.FullPath(file.TargetFolder) ?? "";
            if (from.Length + to.Length > 0)
                words.Children.Add(new TextBlock { Text = (from + "  →  " + to).Replace("\\", "\\​"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } });
            if (!string.IsNullOrEmpty(file.Why)) words.Children.Add(new TextBlock { Text = TextRules.KeepWords(file.Why), FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } });
            line.Children.Add(words);
            stack.Children.Add(line);
        }
        card.Child = stack;
        attention.Children.Add(card);
    }

    static string Time(double seconds) {
        if (seconds < 60) return WorkTexts.SecondsLeft.Format(Math.Max(1, Math.Round(seconds)));
        if (seconds < 3600) return WorkTexts.MinutesLeft.Format(Math.Round(seconds / 60));
        return WorkTexts.HoursLeft.Format(Math.Floor(seconds / 3600), Math.Round(seconds % 3600 / 60));
    }

    static readonly Color MoveColor = Color.FromRgb(0xE0, 0x8A, 0x2E), CopyColor = Color.FromRgb(0x31, 0x82, 0xF6);

    /// <summary>One batch in the list.</summary>
    sealed class Card : Border {
        public readonly Batch Batch;
        readonly QueueWindow window;
        readonly TextBlock kind = new() { FontSize = 12, FontWeight = FontWeight.SemiBold };
        readonly Border pill = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 2), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock title = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock state = new() { FontSize = 12, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
        readonly TextBlock path = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "subtle" } };
        readonly TextBlock detail = new() { FontSize = 12, Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "subtle" } };
        readonly TextBlock failed = new() { FontSize = 12, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        readonly TextBlock counts = new() { FontSize = 12, Margin = new Thickness(9, 0, 9, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
        readonly ProgressBar bar = new() { Height = 6, MinHeight = 6, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 7, 0, 0), CornerRadius = new CornerRadius(3) };
        readonly WrapPanel actions = new() { Margin = new Thickness(0, 6, 0, 0) };
        readonly DockPanel listHead = new() { Margin = new Thickness(0, 7, 0, 0), LastChildFill = true };
        readonly Button toggle = new() { Classes = { "plain" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(9, 1) };
        readonly FileRows rows;
        string drawn = "";
        bool showFailed;
        // null: open while the batch is being sent, closed otherwise. Set once the person opens or closes it.
        bool? opened;
        int lastIndex, lastCount;
        long sampleBytes, sampleTick;
        double speed;

        public Card(QueueWindow window, Batch batch) {
            this.window = window;
            Batch = batch;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(12, 9, 12, 10);
            Margin = new Thickness(0, 0, 4, 8);
            this[!BackgroundProperty] = this.GetResourceObservable("Panel").ToBinding();
            this[!BorderBrushProperty] = this.GetResourceObservable("Line").ToBinding();
            var stack = new StackPanel();
            var head = new DockPanel { LastChildFill = true };
            pill.Child = kind;
            DockPanel.SetDock(pill, Dock.Left);
            head.Children.Add(pill);
            DockPanel.SetDock(state, Dock.Right);
            head.Children.Add(state);
            head.Children.Add(title);
            stack.Children.Add(head);
            stack.Children.Add(path);
            stack.Children.Add(bar);
            stack.Children.Add(detail);
            toggle.Click += (_, _) => { opened = !IsOpen(Batch.State); Update(lastIndex, lastCount); };
            DockPanel.SetDock(toggle, Dock.Left);
            listHead.Children.Add(toggle);
            listHead.Children.Add(counts);
            stack.Children.Add(listHead);
            rows = new FileRows(batch) { Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
            stack.Children.Add(rows);
            stack.Children.Add(failed);
            stack.Children.Add(actions);
            Child = stack;
        }

        bool IsOpen(BatchState now) => opened ?? (now == BatchState.Running || now == BatchState.Paused && Batch.WasStarted);

        Button Small(string label, string? tip, Action action, bool main = false) {
            var button = new Button { Classes = { "plain" }, Content = label, FontSize = 12, MinHeight = 24, Padding = new Thickness(9, 1), Margin = new Thickness(0, 0, 6, 4) };
            if (main) button.Classes.Add("chosen");
            if (tip != null) ToolTip.SetTip(button, tip);
            Avalonia.Automation.AutomationProperties.SetName(button, tip ?? label);
            button.Click += (_, _) => action();
            actions.Children.Add(button);
            return button;
        }

        public void Update(int index, int count) {
            var batch = Batch;
            var now = batch.State;
            bool copy = batch.Copy;
            var engine = window.engine;
            lastIndex = index;
            lastCount = count;
            int files = batch.Files.Count, position = batch.Position;
            int failures = batch.Files.Count(f => f.Outcome is FileOutcome.Failed or FileOutcome.NeedsPerson or FileOutcome.CopiedOriginalKept);
            bool open = files > 0 && IsOpen(now);
            long total = batch.TotalBytes, sent = batch.DoneBytes;
            double part = now == BatchState.Done ? 1 : total > 0 ? Math.Clamp((double)sent / total, 0, 1) : files > 0 ? (double)position / files : 0;
            string kindWords = batch.Undo ? WorkTexts.KindPutBack.Now : copy ? WorkTexts.Copy.Now : WorkTexts.Move.Now;
            var color = new SolidColorBrush(copy ? CopyColor : MoveColor);
            if (kind.Text != kindWords) { kind.Text = kindWords; kind.Foreground = color; pill.BorderBrush = color; bar.Foreground = color; }
            int wholes = batch.Files.Count(f => f.IsWholeFolder);
            int folders = batch.FolderCount, single = Math.Max(0, files - wholes);
            string titleWords = (folders > 0 ? WorkTexts.FoldersCount.Format(folders) + (single > 0 ? " · " : "") : "")
                + (single > 0 || folders == 0 ? WorkTexts.FilesCount.Format(single) : "") + (total > 0 ? " · " + FileTexts.Bytes(total) : "");
            if (title.Text != titleWords) title.Text = titleWords;
            if (path.Text != batch.Title) { path.Text = batch.Title; ToolTip.SetTip(path, batch.Title); }
            path.IsVisible = batch.Title.Length > 0;
            bar.Value = part;
            bar.Opacity = now is BatchState.Paused or BatchState.Cancelled ? 0.45 : 1;

            if (now == BatchState.Running) {
                // Speed over the last second or so, smoothed so the time left doesn't jump about.
                long tickNow = Environment.TickCount64;
                if (sampleTick == 0) { sampleTick = tickNow; sampleBytes = sent; }
                double seconds = (tickNow - sampleTick) / 1000.0;
                if (seconds >= 1) {
                    double fresh = Math.Max(0, sent - sampleBytes) / seconds;
                    speed = speed <= 0 ? fresh : speed * 0.6 + fresh * 0.4;
                    sampleTick = tickNow;
                    sampleBytes = sent;
                }
            } else { sampleTick = 0; speed = 0; }

            bool verifying = batch.ComparedBytes >= 0;
            bool cooling = batch.Cooling;
            string percent = Math.Floor(part * 100).ToString("0", CultureInfo.InvariantCulture);
            string stateWords, detailWords;
            switch (now) {
                case BatchState.Running: {
                    stateWords = (batch.Pausing ? WorkTexts.StatePausing : batch.Cancelling ? WorkTexts.StateCancelling : cooling ? WorkTexts.StateCooling : verifying ? WorkTexts.StateChecking : WorkTexts.StateSending).Now;
                    var words = new List<string>();
                    var current = position < files ? batch.Files[position] : null;
                    if (cooling) {
                        double leftSec = Math.Max(1.0, (batch.CoolUntilTick - Environment.TickCount64) / 1000.0);
                        string waitText = Time(leftSec);
                        var tmpl = batch.CoolMeasured ? WorkTexts.DetailCoolingMeasured : WorkTexts.DetailCoolingEstimated;
                        words.Add(tmpl.Format(waitText, batch.CoolTempC, batch.CoolTargetC));
                    } else if (verifying) {
                        long of = current?.Size ?? 0;
                        words.Add(WorkTexts.DetailChecking.Format(of > 0 ? Math.Floor(100.0 * batch.ComparedBytes / of) : 0));
                    } else {
                        // The numbers come first: a long file name is what gets cut off when the window is narrow.
                        words.Add(percent + "%");
                        if (speed > 0) {
                            words.Add(FileTexts.Bytes((long)speed) + WorkTexts.PerSecond.Now);
                            words.Add(Time((total - sent) / speed));
                        }
                    }
                    if (!cooling) {
                        words.Add(WorkTexts.DetailNth.Format(Math.Min(files, position + 1), files));
                        if (batch.CurrentName != null && !open) words.Add(batch.CurrentName);
                    }
                    detailWords = string.Join(" · ", words);
                    break;
                }
                case BatchState.Waiting:
                    stateWords = WorkTexts.StateWaiting.Now;
                    detailWords = batch.WasStarted ? WorkTexts.WaitGoesOn.Format(percent) : (copy ? WorkTexts.WaitCopy : WorkTexts.WaitMove).Now;
                    break;
                case BatchState.Paused:
                    stateWords = WorkTexts.StatePaused.Now;
                    detailWords = batch.Note ?? WorkTexts.PausedAt.Format(percent);
                    break;
                default: {
                    int moved = batch.Count(FileOutcome.Moved), copied = batch.Count(FileOutcome.Copied) + batch.Count(FileOutcome.CopiedOriginalKept);
                    int skipped = batch.Count(FileOutcome.Skipped), bad = batch.Count(FileOutcome.Failed) + batch.Count(FileOutcome.NeedsPerson);
                    int untouched = batch.Count(FileOutcome.Pending);
                    stateWords = now == BatchState.Done ? (failures > 0 ? WorkTexts.StateDoneSomeLeft : WorkTexts.StateDone).Now : WorkTexts.StateCancelled.Now;
                    var told = new List<string>();
                    if (moved > 0) told.Add((batch.Undo ? WorkTexts.ToldPutBack : WorkTexts.ToldMoved).Format(moved));
                    if (copied > 0) told.Add(WorkTexts.ToldCopied.Format(copied));
                    if (skipped > 0) told.Add(WorkTexts.ToldSkipped.Format(skipped));
                    if (bad > 0) told.Add(WorkTexts.ToldNotDone.Format(bad));
                    if (now == BatchState.Cancelled && untouched > 0) told.Add(WorkTexts.ToldLeft.Format(untouched));
                    detailWords = told.Count > 0 ? string.Join(" · ", told) : WorkTexts.NothingChanged.Now;
                    break;
                }
            }
            if (state.Text != stateWords) state.Text = stateWords;
            detailWords = TextRules.KeepWords(detailWords);
            if (detail.Text != detailWords) { detail.Text = detailWords; ToolTip.SetTip(detail, detailWords); }
            var wrap = now == BatchState.Paused ? TextWrapping.Wrap : TextWrapping.NoWrap;
            if (detail.TextWrapping != wrap) detail.TextWrapping = wrap;

            // The file list. How many are done, being sent, still to go and not done is told beside its button.
            listHead.IsVisible = files > 0;
            int ended = 0, badFiles = 0, sending = 0, left = 0;
            for (int i = 0; i < files; i++) {
                var outcome = batch.Files[i].Outcome;
                if (outcome is FileOutcome.Failed or FileOutcome.NeedsPerson) badFiles++;
                else if (outcome != FileOutcome.Pending) ended++;
                else if (i == position && now == BatchState.Running) sending = 1;
                else left++;
            }
            var tally = new List<string>();
            if (ended > 0) tally.Add(WorkTexts.TallyDone.Format(ended));
            if (sending > 0) tally.Add(WorkTexts.TallySending.Now);
            if (left > 0) tally.Add((now == BatchState.Cancelled ? WorkTexts.TallyLeftAsWas : WorkTexts.TallyToGo).Format(left));
            if (badFiles > 0) tally.Add(WorkTexts.TallyNotDone.Format(badFiles));
            string tallyWords = string.Join(" · ", tally);
            if (counts.Text != tallyWords) counts.Text = tallyWords;
            string toggleWords = (open ? WorkTexts.HideFiles : WorkTexts.ShowFiles).Now;
            if (!Equals(toggle.Content, toggleWords)) { toggle.Content = toggleWords; ToolTip.SetTip(toggle, open ? null : WorkTexts.ShowFilesTip.Now); }
            if (rows.IsVisible != open) { rows.IsVisible = open; if (open) Layouts.Renew(rows); }
            if (open) rows.Show(copy ? CopyColor : MoveColor);
            if (showFailed && failures > 0) {
                var lines = batch.Failures();
                failed.Text = TextRules.KeepWords(string.Join("\n", lines.Take(30)) + (lines.Count > 30 ? "\n" + WorkTexts.AndMore.Format(lines.Count - 30) : ""));
                failed.IsVisible = true;
            } else failed.IsVisible = false;

            // The buttons are made again only when what they should be has changed.
            bool canSwitch = engine.CanSwitch(batch);
            string key = string.Join("|", now, copy, batch.WasStarted, failures > 0, showFailed, index == 0, index == count - 1, batch.Pausing, batch.Cancelling, cooling, canSwitch, L.Code);
            if (key == drawn) return;
            drawn = key;
            actions.Children.Clear();
            bool active = batch.Active;
            if (cooling) Small(WorkTexts.SkipCooling.Now, WorkTexts.SkipCoolingTip.Now, () => engine.SkipCooling(batch), main: true);
            if (now is BatchState.Running or BatchState.Waiting)
                Small(WorkTexts.Pause.Now, WorkTexts.PauseTip.Now, () => engine.Pause(batch)).IsEnabled = !batch.Pausing && !batch.Cancelling;
            if (now == BatchState.Paused) Small(WorkTexts.GoOn.Now, WorkTexts.GoOnTip.Now, () => engine.Resume(batch), main: true);
            if (active) Small(WorkTexts.Cancel.Now, WorkTexts.CancelTip.Now, () => engine.Cancel(batch)).IsEnabled = !batch.Cancelling;
            if (now is BatchState.Waiting or BatchState.Paused) {
                Small("↑", WorkTexts.Earlier.Now, () => engine.Reorder(batch, -1)).IsEnabled = index > 0;
                Small("↓", WorkTexts.Later.Now, () => engine.Reorder(batch, 1)).IsEnabled = index < count - 1;
                Small(WorkTexts.ToFront.Now, WorkTexts.ToFrontTip.Now, () => engine.Reorder(batch, 0)).IsEnabled = index > 0;
            }
            if (canSwitch)
                Small((copy ? WorkTexts.ToMove : WorkTexts.ToCopy).Now, (copy ? WorkTexts.ToMoveTip : WorkTexts.ToCopyTip).Now,
                    () => engine.Switch(batch).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted));
            if (failures > 0) Small((showFailed ? WorkTexts.HideList : WorkTexts.SeeNotDone).Now, null, () => { showFailed = !showFailed; Update(lastIndex, lastCount); });
            if (!active) Small(WorkTexts.OffList.Now, WorkTexts.OffListTip.Now, () => engine.Remove(batch));
            Layouts.Renew(actions);
        }

        internal WrapPanel ActionsForChecks => actions;
        internal FileRows RowsForChecks => rows;
    }

    /// <summary>
    /// The files of one batch, in the order they are sent, each with what has become of it. Only the rows in view
    /// are drawn, so a batch of thousands of files costs no more than one of five. It keeps the file being sent in
    /// view until the person scrolls it themselves.
    /// </summary>
    internal sealed class FileRows : Panel {
        public const double RowHeight = 28;
        const int Shown = 5;
        readonly Batch batch;
        readonly Surface surface;
        readonly ScrollBar bar = new() { Orientation = Orientation.Vertical, AllowAutoHide = true, Focusable = false, HorizontalAlignment = HorizontalAlignment.Right };
        double offset;
        bool follow = true;
        Color color = CopyColor;

        public FileRows(Batch batch) {
            this.batch = batch;
            surface = new Surface(this);
            Children.Add(surface);
            Children.Add(bar);
            ClipToBounds = true;
            bar.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - offset) > 0.01) { offset = e.NewValue; follow = false; surface.InvalidateVisual(); } };
        }

        double Tall => Math.Min(batch.Files.Count, Shown) * RowHeight;

        protected override Size MeasureOverride(Size available) {
            double width = double.IsInfinity(available.Width) ? 400 : available.Width;
            bar.Measure(new Size(width, Tall));
            surface.Measure(new Size(width, Tall));
            return new Size(width, Tall);
        }

        protected override Size ArrangeOverride(Size final) {
            surface.Arrange(new Rect(0, 0, final.Width, final.Height));
            bar.Arrange(new Rect(final.Width - bar.DesiredSize.Width, 0, bar.DesiredSize.Width, final.Height));
            double most = Math.Max(0, batch.Files.Count * RowHeight - final.Height);
            bar.Maximum = most;
            bar.ViewportSize = final.Height;
            bar.LargeChange = Math.Max(1, final.Height * 0.8);
            bar.IsVisible = most > 0.5;
            return final;
        }

        public void Show(Color color) {
            this.color = color;
            if (follow) {
                // One finished file stays in view above the one being sent.
                int count = batch.Files.Count;
                double target = Math.Clamp((Math.Min(batch.Position, count - 1) - 1) * RowHeight, 0, Math.Max(0, (count - Shown) * RowHeight));
                if (Math.Abs(target - offset) > 0.5) { offset = target; bar.Value = target; follow = true; }
            }
            surface.InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
            base.OnPointerWheelChanged(e);
            double most = Math.Max(0, batch.Files.Count * RowHeight - Bounds.Height);
            double next = Math.Clamp(offset - e.Delta.Y * RowHeight * 2, 0, most);
            // At its top or bottom the wheel goes on to the queue itself instead of stopping dead here.
            if (Math.Abs(next - offset) < 0.5) return;
            offset = next;
            follow = false;
            bar.Value = offset;
            surface.InvalidateVisual();
            e.Handled = true;
        }

        sealed class Surface(FileRows owner) : Control {
            static readonly IBrush Good = new SolidColorBrush(Color.FromRgb(0x2F, 0xA8, 0x62)), Bad = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

            IBrush Brush(string key) =>
                Application.Current != null && Application.Current.TryGetResource(key, ActualThemeVariant, out object? value) && value is IBrush brush ? brush : Brushes.Gray;

            public override void Render(DrawingContext context) {
                var batch = owner.batch;
                int count = batch.Files.Count;
                double width = Bounds.Width, height = Bounds.Height;
                if (count == 0 || width <= 0 || height <= 0) return;
                IBrush text = Brush("Text"), subtle = Brush("Subtle"), paper = Brush("Paper"), raised = Brush("Raised");
                var family = Application.Current != null && Application.Current.TryGetResource("AppFont", ActualThemeVariant, out object? font) && font is FontFamily f ? f : FontFamily.Default;
                var plain = new Typeface(family);
                var heavy = new Typeface(family, FontStyle.Normal, FontWeight.SemiBold);
                var ink = new SolidColorBrush(owner.color);
                context.FillRectangle(paper, new Rect(0, 0, width, height), 6);
                var state = batch.State;
                int position = batch.Position;
                int first = Math.Max(0, (int)Math.Floor(owner.offset / RowHeight)), last = Math.Min(count - 1, (int)Math.Floor((owner.offset + height - 0.5) / RowHeight));
                FormattedText Words(string words, Typeface face, IBrush brush, double room) =>
                    new(words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 12.5, brush) { MaxTextWidth = Math.Max(10, room), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                for (int at = first; at <= last; at++) {
                    var file = batch.Files[at];
                    var outcome = file.Outcome;
                    double top = at * RowHeight - owner.offset;
                    string amount = file.IsWholeFolder ? WorkTexts.RowFolder.Now : FileTexts.Bytes(file.Size);
                    string sign, words;
                    IBrush mark = subtle, told = subtle;
                    bool lit = false, faint = false;
                    double part = -1;
                    if (outcome == FileOutcome.Failed) { sign = "✕"; words = WorkTexts.RowNotDone.Now; mark = Bad; told = Bad; }
                    else if (outcome == FileOutcome.NeedsPerson) { sign = "!"; words = WorkTexts.RowNeedsLook.Now; mark = Bad; told = Bad; }
                    else if (outcome == FileOutcome.CopiedOriginalKept) { sign = "!"; words = WorkTexts.RowCopiedKept.Now; mark = ink; }
                    else if (outcome == FileOutcome.Skipped) { sign = "–"; words = WorkTexts.RowSkipped.Now; }
                    else if (outcome == FileOutcome.AlreadyThere) { sign = "–"; words = WorkTexts.RowAlready.Now; }
                    else if (outcome != FileOutcome.Pending) {
                        sign = "✓";
                        mark = Good;
                        words = (outcome == FileOutcome.Copied ? WorkTexts.RowCopied : batch.Undo ? WorkTexts.RowPutBack : WorkTexts.RowMoved).Now + " · " + amount;
                    } else if (at == position && state is BatchState.Running or BatchState.Paused && at == position) {
                        long size = file.Size, sent = Math.Clamp(batch.CurrentFileBytes, 0, Math.Max(0, size));
                        double share = size > 0 ? Math.Clamp((double)sent / size, 0, 1) : 0;
                        if (state == BatchState.Running) {
                            sign = "▶"; mark = ink; lit = true; part = share; told = text;
                            if (batch.ComparedBytes >= 0) {
                                part = size > 0 ? Math.Clamp((double)batch.ComparedBytes / size, 0, 1) : 0;
                                words = WorkTexts.RowChecking.Format(Math.Floor(part * 100));
                            } else if (file.IsWholeFolder || size <= 0) { words = WorkTexts.StateSending.Now; part = -1; }
                            else words = Math.Floor(share * 100).ToString("0", CultureInfo.InvariantCulture) + "% · " + FileTexts.Bytes(sent) + " / " + FileTexts.Bytes(size);
                        } else if (sent > 0) {
                            sign = "Ⅱ"; mark = ink; lit = true; part = share; told = text;
                            words = WorkTexts.RowPaused.Format(Math.Floor(share * 100));
                        } else { sign = "•"; words = WorkTexts.RowWaiting.Now + " · " + amount; faint = true; }
                    } else if (state is BatchState.Cancelled or BatchState.Done) { sign = "–"; words = WorkTexts.RowLeft.Now; faint = true; }
                    else { sign = "•"; words = WorkTexts.RowWaiting.Now + " · " + amount; faint = true; }

                    if (lit) context.FillRectangle(new SolidColorBrush(owner.color, 0.18), new Rect(3, top + 1, width - 6, RowHeight - 2), 5);
                    var signText = Words(sign, plain, mark, 20);
                    context.DrawText(signText, new Point(14 - signText.Width / 2, top + (RowHeight - signText.Height) / 2 - (part >= 0 ? 2 : 0)));
                    var status = Words(words, plain, told, width * 0.5);
                    double statusLeft = width - 12 - status.Width - (owner.bar.IsVisible ? 10 : 0);
                    context.DrawText(status, new Point(statusLeft, top + (RowHeight - status.Height) / 2 - (part >= 0 ? 2 : 0)));
                    var name = Words(file.Name, lit ? heavy : plain, faint ? subtle : text, statusLeft - 28 - 12);
                    context.DrawText(name, new Point(28, top + (RowHeight - name.Height) / 2 - (part >= 0 ? 2 : 0)));
                    if (part >= 0) {
                        var track = new Rect(28, top + RowHeight - 5, Math.Max(10, width - 28 - 14), 3);
                        context.FillRectangle(raised, track, 1.5f);
                        context.FillRectangle(ink, new Rect(track.X, track.Y, track.Width * part, track.Height), 1.5f);
                    }
                }
            }
        }
    }

    // For the checks.
    internal StackPanel ListForChecks => list;
    internal Button PauseAllForChecks => pauseAll;
    internal Button ClearForChecks => clear;
    internal TextBlock SummaryForChecks => summary;
    internal int CardCountForChecks => cards.Count;
    /// <summary>For the checks: the list from the top ("attention", "making", "card", "empty").</summary>
    internal string ListOrderForChecks => string.Join(",", list.Children.Select(c => ReferenceEquals(c, attention) ? "attention"
        : ReferenceEquals(c, makingCard) ? "making" : ReferenceEquals(c, emptyPanel) ? "empty" : c is Card ? "card" : c.GetType().Name));
    internal IEnumerable<WrapPanel> CardActionsForChecks => cards.Select(c => c.ActionsForChecks);
    internal void RefreshForChecks() => Refresh();
}
