using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Faces;

/// <summary>
/// Find people by face (the old app's FaceWindow): looks for faces in the pictures there are, shows faces that look alike
/// together, and puts the name the person gives a group on the originals as a tag. Nothing is tagged without the person saying
/// so, and nothing is looked for before the button is pressed. What is behind it is <see cref="FaceSearch"/>; here is only what
/// is seen: the buttons and the slider stay in place, and under them the cards of the groups, made only where they are in sight.
/// </summary>
public sealed class FaceWindow : AppWindow, FaceGrid.IOwner {
    const int FirstFaces = 14, FirstGroups = 40;
    static FaceWindow? open;

    /// <summary>One window at a time.</summary>
    public static FaceWindow Open(Catalog catalog, Window owner) {
        if (open != null) {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return open;
        }
        open = new FaceWindow(catalog) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        open.Closed += (_, _) => open = null;
        open.Show(owner);
        return open;
    }

    // A group as it is on screen.
    sealed class Group {
        public string? Name;
        public List<FaceInfo> Faces = new(), New = new();
        public int ShownFaces = FirstFaces, ShownNew = FaceGrid.MoreFaces;
    }

    readonly Catalog catalog;
    readonly FaceSearch search;
    readonly FacePictures pictures = new();
    readonly HashSet<FaceInfo> chosen = new();
    readonly Button start, stop, reset, forget, missingFind;
    readonly TextBlock status = new() { FontSize = 13, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 19, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock missingText = new() { FontSize = 13, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 19, VerticalAlignment = VerticalAlignment.Center };
    readonly DockPanel missingRow;
    readonly StackPanel likenessSection;
    readonly Slider likeness = new() { Classes = { "quiet" }, Minimum = 0.15, Maximum = 0.85, SmallChange = 0.01, LargeChange = 0.05, TickFrequency = 0.01, IsSnapToTickEnabled = true, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -6, 0, -6) };
    readonly TextBox number = new() { Classes = { "number" }, MinWidth = 58, Width = 58, MinHeight = 28, Padding = new Thickness(7, 3), Margin = new Thickness(8, 0, 0, 0) };
    readonly TextBlock none = new() { FontSize = 14, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new Thickness(0, 10, 0, 10), IsVisible = false };
    readonly TextBlock groupingText = new() { FontSize = 13, Classes = { "subtle" }, Margin = new Thickness(0, 2, 0, 8), IsVisible = false };
    readonly ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly FaceList list;
    readonly NameCard names = new();
    readonly DispatcherTimer regroupSoon = new() { Interval = TimeSpan.FromMilliseconds(350) }, groupingSoon = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly List<WeakReference<FaceGrid>> grids = new();
    bool gone, setting;

    FaceWindow(Catalog catalog) : base(false) {
        this.catalog = catalog;
        search = catalog.NewFaceSearch();
        SetBaseSize(900, 650, 420, 280);
        ShowInTaskbar = false;
        Tx.Follow(this, w => w.Title = FaceTexts.Title.Now);

        start = new Button { Classes = { "plain", "chosen" }, FontSize = 14, MinHeight = 32, Padding = new Thickness(16, 0), Margin = new Thickness(0, 0, 6, 4) };
        start.Click += (_, _) => search.Start();
        stop = new Button { Classes = { "plain" }, FontSize = 14, MinHeight = 32, Padding = new Thickness(16, 0), Margin = new Thickness(0, 0, 6, 4), IsVisible = false }.Label(FaceTexts.Stop);
        stop.Click += (_, _) => search.Stop();
        status.Margin = new Thickness(4, 0, 0, 4);
        var actions = new DockPanel();
        DockPanel.SetDock(start, Dock.Left);
        DockPanel.SetDock(stop, Dock.Left);
        var sort = new Button { Classes = { "plain" }, Content = L.P("다시 정렬", "Sort again"), Margin = new Thickness(0, 0, 6, 4) };
        sort.Click += (_, _) => Regroup();
        DockPanel.SetDock(sort, Dock.Left);
        actions.Children.AddRange([start, stop, sort, status]);

        missingFind = new Button { Classes = { "plain" }, Margin = new Thickness(0, 0, 8, 0) }.Label(FaceTexts.MissingFind);
        missingFind.Click += (_, _) => search.StartMissing();
        Tx.Follow(missingFind, b => ToolTip.SetTip(b, TextRules.KeepWords(FaceTexts.MissingTip.Now)));
        DockPanel.SetDock(missingFind, Dock.Left);
        missingRow = new DockPanel { Margin = new Thickness(0, 2, 0, 4), IsVisible = false, Children = { missingFind, missingText } };

        var question = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }.Text(FaceTexts.Question, keepWords: true);
        reset = new Button { Classes = { "plain" }, Margin = new Thickness(8, 0, 0, 0) };
        var row = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(0, 6, 0, 0) };
        Avalonia.Controls.Grid.SetColumn(likeness, 1);
        Avalonia.Controls.Grid.SetColumn(number, 2);
        Avalonia.Controls.Grid.SetColumn(reset, 3);
        row.Children.AddRange([question, likeness, number, reset]);
        Tx.Follow(likeness, s => { AutomationProperties.SetName(s, FaceTexts.Question.Now); AutomationProperties.SetName(number, FaceTexts.Question.Now); });
        var strict = new TextBlock { FontSize = 12, Classes = { "subtle" } }.Text(FaceTexts.Strict);
        DockPanel.SetDock(strict, Dock.Right);
        var ends = new DockPanel { Margin = new Thickness(0, 1, 0, 0), Children = { strict, new TextBlock { FontSize = 12, Classes = { "subtle" } }.Text(FaceTexts.Loose) } };
        likenessSection = new StackPanel { IsVisible = false, Children = { row, ends } };
        var top = new StackPanel { Margin = new Thickness(18, 10, 18, 8), Children = { actions, missingRow, likenessSection } };
        DockPanel.SetDock(top, Dock.Top);

        // Only the buttons and the slider stay in place; the explanations scroll with the faces, so a short screen keeps its
        // room for them.
        var about = new TextBlock { FontSize = 13, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 4, 0, 6) }.Text(FaceTexts.About, keepWords: true);
        var help = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 0, 0, 10) }.Text(FaceTexts.Help, keepWords: true);
        forget = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 18) }.Label(FaceTexts.Forget);
        forget.Click += (_, _) => _ = Forget();
        groupingText.Text(FaceTexts.Grouping);
        list = new FaceList(scroller);
        scroller.Content = new StackPanel { Margin = new Thickness(18, 0, 18, 0), Children = { about, help, groupingText, none, list, forget } };
        Body = new DockPanel { Children = { top, new Panel { Children = { scroller, names } } } };

        likeness.Value = MathParams.Current.FaceLikeness;
        ShowLikeness();
        likeness.ValueChanged += (_, _) => {
            ShowLikeness();
            if (setting) return;
            ResetChanged();
            regroupSoon.Stop();   // grouping waits until the slider rests
            regroupSoon.Start();
        };
        number.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Typed(); e.Handled = true; } else if (e.Key == Key.Escape) { ShowLikeness(); e.Handled = true; }
        };
        number.LostFocus += (_, _) => Typed();
        reset.Click += (_, _) => Reset();
        regroupSoon.Tick += (_, _) => {
            regroupSoon.Stop();
            AppState.Change(AppSettings.MathFaceLikeness, likeness.Value);
            Regroup();
        };
        groupingSoon.Tick += (_, _) => { groupingSoon.Stop(); groupingText.IsVisible = true; };
        search.Changed += ShowStatus;
        search.FacesChanged += RefreshFaces;
        search.FoundSome += GroupWhatCame;
        pictures.Arrived += Redraw;
        scroller.ScrollChanged += (_, _) => names.Hide();
        Tx.Follow(this, w => { w.ShowStatus(); w.ResetWords(); w.Cards(); });
        AppState.Follow(this, () => {
            if (gone) return;
            double want = MathParams.Current.FaceLikeness;
            if (Math.Abs(likeness.Value - want) >= 0.005) {
                setting = true;
                likeness.Value = Math.Clamp(want, 0.15, 0.85);
                setting = false;
                ShowLikeness();
                regroupSoon.Stop();
                Regroup();
            }
        });
        Opened += (_, _) => Begin();
        Closed += (_, _) => {
            gone = true;
            regroupSoon.Stop();
            groupingSoon.Stop();
            grouping?.Cancel();
            search.Changed -= ShowStatus;
            search.FacesChanged -= RefreshFaces;
            search.FoundSome -= GroupWhatCame;
            search.Close();
            pictures.Dispose();
            groups = [];
            singles = [];
            chosen.Clear();
            list.Show([]);
            // (What it held is given back, behind: nothing waits for that.)
            _ = Task.Run(() => GC.Collect(2, GCCollectionMode.Forced, blocking: false));
        };
    }

    async void Begin() {
        pictures.Scaling = RenderScaling * UiScale.Current;
        double saved = MathParams.Current.FaceLikeness;
        if (gone) return;
        setting = true;
        likeness.Value = Math.Clamp(saved, 0.15, 0.85);
        setting = false;
        ShowLikeness();
        await search.Load();
    }

    // ----- how alike -----

    void ShowLikeness() { if (!number.IsFocused) number.Text = likeness.Value.ToString("0.00", CultureInfo.InvariantCulture); }

    void Typed() {
        if (double.TryParse(number.Text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) likeness.Value = Math.Clamp(Math.Round(value, 2), 0.15, 0.85);
        number.Text = likeness.Value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    // [Reset] works both ways: pressed again it brings back the value from just before (the old app's ResetToggle).
    double? before;

    void Reset() {
        if (before is { } back && Math.Abs(likeness.Value - FaceSearch.DefaultLikeness) < 0.001) {
            before = null;
            Set(back);
        } else {
            double now = likeness.Value;
            Set(FaceSearch.DefaultLikeness);
            before = Math.Abs(now - FaceSearch.DefaultLikeness) < 0.001 ? null : now;
        }
        ResetWords();
        void Set(double value) {
            setting = true;
            likeness.Value = value;
            setting = false;
            regroupSoon.Stop();
            regroupSoon.Start();
        }
    }

    void ResetChanged() { before = null; ResetWords(); }
    void ResetWords() {
        reset.Content = (before != null ? FaceTexts.ResetBack : FaceTexts.Reset).Now;
        ToolTip.SetTip(reset, before != null ? FaceTexts.ResetBackTip.Now : null);
    }

    // ----- the words and the buttons -----

    void ShowStatus() {
        if (gone) return;
        bool busy = search.Busy;
        start.IsVisible = !busy;
        stop.IsVisible = busy;
        start.IsEnabled = !search.Loading && search.Unread > 0 && !search.Closed && search.Available;
        start.Content = (search.Any ? FaceTexts.FindNew : FaceTexts.Find).Now;
        forget.IsEnabled = !busy && !search.Loading && (search.Any || search.Closed);
        string text;
        if (search.Loading) text = FaceTexts.Loading.Now;
        else if (!search.Available) text = FaceTexts.NoFiles.Now;
        else if (search.Closed) text = FaceTexts.CantOpen.Now;
        else if (busy && search.Resting) text = FaceTexts.Resting.Format(search.Done, search.Total, search.Found);
        else if (busy) text = FaceTexts.Busy.Format(search.Done, search.Total, search.Found) + (search.TilesTotal > 0 ? "\n" + FaceTexts.BusyTiles.Format(search.TilesDone, search.TilesTotal) : "");
        else if (search.Pictures == 0) text = FaceTexts.None.Now;
        else if (search.Unread == 0) text = FaceTexts.AllRead.Format(search.Pictures, search.FaceCount);
        else if (!search.Any) text = FaceTexts.NotRead.Format(search.Unread);
        else text = FaceTexts.SomeNotRead.Format(search.Unread, search.FaceCount);
        if (search.Problem is { } problem && !busy && !search.Loading) text = problem + "\n" + text;
        status.Text = TextRules.KeepWords(text);
        // (Said once everything that is on C: was looked at.)
        bool missing = !busy && !search.Loading && !search.Closed && search.Available && search.Unread == 0 && search.Missing > 0;
        bool away = !busy && !search.Loading && search.Unread == 0 && search.MissingAway > 0;
        missingRow.IsVisible = missing || away;
        missingFind.IsVisible = missing;
        missingText.Text = TextRules.KeepWords(string.Join(" ", new[] { missing ? FaceTexts.Missing.Format(search.Missing) : "", away ? FaceTexts.MissingAway.Format(search.MissingAway) : "" }.Where(s => s.Length > 0)));
        none.IsVisible = !search.Loading && search.Any && search.FaceCount == 0 && groups.Count == 0;
        none.Text = TextRules.KeepWords(FaceTexts.NoFaces.Now);
        likenessSection.IsVisible = search.FaceCount > 0 || groups.Count > 0 || singles.Count > 0;
    }

    async Task Forget() {
        if (!await AskWindow.Ask(this, FaceTexts.Title, FaceTexts.ForgetAsk.Now, FaceTexts.ForgetBody.Now, FaceTexts.ForgetYes.Now) || gone) return;
        groups = [];
        singles = [];
        chosen.Clear();
        Cards();
        await search.Forget();
    }

    // ----- groups -----

    List<Group> groups = [];
    List<FaceInfo> singles = [];
    bool singlesOpen, moreGroups;
    int singlesShown = FaceGrid.MoreFaces, groupedCount;
    CancellationTokenSource? grouping;
    double lastMs;
    int rounds;

    // The faces are grouped behind, on threads of the lowest kind; what is said of them meanwhile is not waited with. Asked for
    // again, the one that runs is given up.
    async void Regroup() {
        if (gone) return;
        grouping?.Cancel();
        var mine = grouping = new CancellationTokenSource();
        var token = mine.Token;
        var faces = search.Faces();
        var question = FaceQuestion.Of(faces, search.Numbers);
        double threshold = likeness.Value;
        int threads = catalog.Playing.Busy ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        groupingSoon.Stop();
        groupingSoon.Start();
        var clock = Stopwatch.StartNew();
        (List<Group> Groups, List<FaceInfo> Singles)? made = null;
        bool failed = false;
        try {
            var done = new TaskCompletionSource<(List<Group>, List<FaceInfo>)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => {
                try {
                    var built = FaceGroups.Build(question, threshold, threads, token);
                    done.TrySetResult((built.Groups.Select(g => new Group { Name = g.Name, Faces = g.Faces.Select(i => faces[i]).ToList(), New = g.New.Select(i => faces[i]).ToList() }).ToList(),
                        built.Singles.Select(i => faces[i]).ToList()));
                }
                catch (OperationCanceledException) { done.TrySetCanceled(); }
                catch (Exception problem) { done.TrySetException(problem); }
            }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "GanJik faces" };
            BehindThreads.Add(thread);
            thread.Start();
            made = await done.Task;
        } catch (OperationCanceledException) { }
        catch (Exception problem) { ErrorLog.Quiet(problem); failed = true; }
        if (gone || grouping != mine) return;
        grouping = null;
        groupingSoon.Stop();
        groupingText.IsVisible = false;
        if (failed) { Notices.Show(new Notice(FaceTexts.CantGroup.Now, null, NoticeKind.Warning) { Report = ProblemCase.Failed(FaceTexts.CantGroup) }); return; }
        if (made is not { } now) return;
        lastMs = clock.Elapsed.TotalMilliseconds;
        groupedCount = faces.Count;
        var earlier = groups.Where(g => g.Name != null).ToDictionary(g => g.Name!, StringComparer.OrdinalIgnoreCase);
        held.Clear();
        (groups, singles) = now;
        // (A person whose faces were opened up stays so.)
        foreach (var group in groups)
            if (group.Name != null && earlier.TryGetValue(group.Name, out var was)) (group.ShownFaces, group.ShownNew) = (was.ShownFaces, was.ShownNew);
        chosen.Clear();
        rounds++;
        Cards();
        ShowStatus();
    }

    // Pictures are being looked at and there are many more faces than when they were grouped last: they are grouped again,
    // unless the person is at something in the list.
    void GroupWhatCame() {
        if (gone || held.Count > 0 || grouping != null || chosen.Count > 0 || typing.Any(b => b.TryGetTarget(out var box) && (box.IsFocused || box.Text is { Length: > 0 }))) return;
        if (search.FaceCount >= Math.Max(30, groupedCount + Math.Max(50, groupedCount / 2))) Regroup();
    }

    readonly HashSet<FaceInfo> held = new();

    void RefreshFaces() {
        if (held.Count == 0 || search.FaceCount == 0) Regroup();
        else ShowStatus();
    }

    void AtOnce(IReadOnlyCollection<FaceInfo> faces) {
        grouping?.Cancel();
        grouping = null;
        groupingSoon.Stop();
        groupingText.IsVisible = false;
        // Keep the slots in the groups, including cards recreated after scrolling.
        // Regrouping builds fresh groups from the updated records.
        held.UnionWith(faces);
        chosen.ExceptWith(faces);
        for (int i = labels.Count - 1; i >= 0; i--) {
            if (labels[i].Label.TryGetTarget(out var label)) UpdateCount(label, labels[i].Faces);
            else labels.RemoveAt(i);
        }
        foreach (var reference in grids)
            if (reference.TryGetTarget(out var grid)) grid.AfterRemoval();
    }

    // ----- cards -----

    readonly List<WeakReference<TextBox>> typing = new();
    const double Frame = 2, PadX = 12, PadY = 10, Below = 10;

    void Cards() {
        if (gone) return;
        grids.Clear();
        labels.Clear();
        typing.Clear();
        names.Hide();
        var cards = new List<FaceCard>();
        int number = 0, shown = 0;
        foreach (var group in groups) {
            if (group.Name == null) number++;
            if (!moreGroups && shown >= FirstGroups) break;
            shown++;
            cards.Add(CardOf(group, number));
        }
        if (groups.Count > shown) {
            int more = groups.Count - shown;
            cards.Add(new FaceCard { Guess = _ => 40, Make = () => {
                var button = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, Below), Content = FaceTexts.MoreGroups.Format(more) };
                button.Click += (_, _) => { moreGroups = true; Cards(); };
                return button;
            } });
        }
        if (singles.Count > 0) cards.Add(SinglesCard());
        list.Show(cards);
    }

    static Border CardFrame(StackPanel body) => new() { Classes = { "card" }, CornerRadius = new CornerRadius(9), Padding = new Thickness(PadX, PadY), Margin = new Thickness(0, 0, 0, Below), Child = body };

    readonly List<(WeakReference<AvaloniaObject> Label, IReadOnlyList<FaceInfo> Faces)> labels = new();
    void CountLabel(AvaloniaObject label, IReadOnlyList<FaceInfo> faces) {
        labels.Add((new(label), faces));
        UpdateCount(label, faces);
    }

    void UpdateCount(AvaloniaObject label, IReadOnlyList<FaceInfo> faces) {
        int count = held.Count == 0 ? faces.Count : faces.Count(f => !held.Contains(f));
        switch (label) {
            case Avalonia.Controls.Documents.Run run: run.Text = "  ·  " + FaceTexts.Faces.Format(count); break;
            case TextBlock alike: alike.Text = FaceTexts.Alike.Format(count); break;
            case Button once: once.Content = FaceTexts.Once.Format(count); break;
        }
    }

    TextBlock Header(string title, IReadOnlyList<FaceInfo> faces) {
        var text = new TextBlock { FontSize = 15, Height = 22, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) };
        text.Inlines = [new Avalonia.Controls.Documents.Run(title) { FontWeight = FontWeight.SemiBold }];
        var rest = new Avalonia.Controls.Documents.Run();
        rest[!Avalonia.Controls.Documents.TextElement.ForegroundProperty] = text.GetResourceObservable("Subtle").ToBinding();
        text.Inlines.Add(rest);
        CountLabel(rest, faces);
        return text;
    }

    FaceGrid Grid(IReadOnlyList<FaceInfo> faces, int shown, Action<int> changed) {
        var grid = new FaceGrid(this, faces, shown, changed);
        grids.Add(new WeakReference<FaceGrid>(grid));
        return grid;
    }

    // How high the words and buttons of a kind of card are (measured on the last one made): what is not made yet is worked out from it.
    readonly Dictionary<string, (double Width, double Height)> besides = new();
    double Besides(string kind, double width, double first) => besides.TryGetValue(kind, out var known) && Math.Abs(known.Width - width) < 1 ? known.Height : first;

    Control Measured(string kind, Control card, Func<double> facesHigh) {
        card.SizeChanged += (_, e) => besides[kind] = (e.NewSize.Width, e.NewSize.Height + Below - facesHigh());
        return card;
    }

    FaceCard CardOf(Group group, int number) {
        double Faces(double width) {
            double room = width - 2 * PadX - Frame;
            return FaceGrid.HeightFor(group.Faces.Count, group.ShownFaces, room) + (group.New.Count > 0 ? FaceGrid.HeightFor(group.New.Count, group.ShownNew, room) : 0);
        }
        string kind = group.Name == null ? "unnamed" : group.New.Count > 0 ? "new" : "named";
        TextBox? box = null;
        return new FaceCard {
            Guess = width => Faces(width) + Besides(kind, width, group.Name == null ? 104 : group.New.Count > 0 ? 130 : 98),
            Keep = () => box is { Text.Length: > 0 },
            Make = () => {
                var body = new StackPanel();
                Control card = CardFrame(body);
                if (group.Name is { } name) {
                    body.Children.Add(Header(name, group.Faces));
                    body.Children.Add(Grid(group.Faces, group.ShownFaces, n => group.ShownFaces = n));
                    var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                    if (group.New.Count > 0) {
                        var alike = new TextBlock { FontSize = 13, Classes = { "subtle" }, Margin = new Thickness(0, 10, 0, 6) };
                        CountLabel(alike, group.New);
                        body.Children.Add(alike);
                        body.Children.Add(Grid(group.New, group.ShownNew, n => group.ShownNew = n));
                        var yes = new Button { Classes = { "plain", "chosen" }, Margin = new Thickness(0, 0, 6, 4), Content = FaceTexts.Yes.Format(name) };
                        ToolTip.SetTip(yes, FaceTexts.YesTip.Now);
                        yes.Click += (_, _) => { var some = Chosen(group.New); SayWho(some.Count > 0 ? some : group.New.ToList(), name); };
                        buttons.Children.Add(yes);
                    }
                    var no = new Button { Classes = { "plain" }, Margin = new Thickness(0, 0, 6, 4), Content = FaceTexts.No.Format(name) };
                    no.Click += (_, _) => {
                        var some = Chosen(group.Faces.Concat(group.New));
                        if (some.Count == 0) { Hint(); return; }
                        AtOnce(some);
                        _ = search.NotThisPerson(some, name);
                    };
                    buttons.Children.Add(no);
                    body.Children.Add(buttons);
                } else {
                    body.Children.Add(Header(FaceTexts.Person.Format(number), group.Faces));
                    body.Children.Add(Grid(group.Faces, group.ShownFaces, n => group.ShownFaces = n));
                    body.Children.Add(NameRow(group.Faces, true, out box));
                }
                return Measured(kind, card, () => Faces(card.Bounds.Width));
            },
        };
    }

    FaceCard SinglesCard() {
        TextBox? box = null;
        double Faces(double width) => singlesOpen ? FaceGrid.HeightFor(singles.Count, singlesShown, width - 2 * PadX - Frame) : 0;
        return new FaceCard {
            Guess = width => Faces(width) + (singlesOpen ? 112 : 62),
            Keep = () => box is { Text.Length: > 0 },
            Make = () => {
                var body = new StackPanel();
                var unfold = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left };
                CountLabel(unfold, singles);
                var inside = new StackPanel { Margin = new Thickness(0, 8, 0, 0), IsVisible = singlesOpen };
                void Build() {
                    if (inside.Children.Count > 0) return;
                    inside.Children.Add(Grid(singles, singlesShown, n => singlesShown = n));
                    inside.Children.Add(NameRow(singles, false, out box));
                }
                if (singlesOpen) Build();
                unfold.Click += (_, _) => { singlesOpen = !singlesOpen; if (singlesOpen) Build(); inside.IsVisible = singlesOpen; };
                body.Children.Add(unfold);
                body.Children.Add(inside);
                return CardFrame(body);
            },
        };
    }

    // A name box with its buttons. whole: with no face chosen the name goes on every face of the group.
    Control NameRow(IReadOnlyList<FaceInfo> faces, bool whole, out TextBox made) {
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var box = made = new TextBox { Classes = { "plain" }, Width = 190, MaxLength = 60, FontSize = 14, MinHeight = 30, Margin = new Thickness(0, 0, 6, 4), PlaceholderText = FaceTexts.NameHint.Now };
        AutomationProperties.SetName(box, FaceTexts.NameHint.Now);
        typing.Add(new WeakReference<TextBox>(box));
        void Give() {
            string name = TagTable.Clean(box.Text);
            if (name.Length == 0) { box.Focus(); return; }
            var some = Chosen(faces);
            if (some.Count == 0 && !whole) { Hint(); return; }
            box.Text = "";
            SayWho(some.Count > 0 ? some : faces.ToList(), name);
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Give(); e.Handled = true; } };
        var ok = new Button { Classes = { "plain", "chosen" }, Margin = new Thickness(0, 0, 6, 4), Content = (whole ? FaceTexts.NameAll : FaceTexts.NameChosen).Now };
        if (whole) ToolTip.SetTip(ok, FaceTexts.NameAllTip.Now);
        ok.Click += (_, _) => Give();
        row.Children.AddRange([box, ok]);
        if (whole) {
            var apart = new Button { Classes = { "plain" }, Margin = new Thickness(0, 0, 6, 4), Content = FaceTexts.TakeOut.Now };
            ToolTip.SetTip(apart, FaceTexts.TakeOutTip.Now);
            apart.Click += (_, _) => {
                var some = Chosen(faces);
                if (some.Count == 0) { Hint(); return; }
                AtOnce(some);
                _ = search.TakeOut(some);
            };
            row.Children.Add(apart);
        }
        return row;
    }

    void SayWho(List<FaceInfo> faces, string name) {
        faces.RemoveAll(held.Contains);
        if (faces.Count == 0) return;
        AtOnce(faces);
        _ = search.Name(faces, name);
    }

    void Hint() => Notices.Show(new Notice(FaceTexts.ChooseFirst.Now));
    List<FaceInfo> Chosen(IEnumerable<FaceInfo> faces) => faces.Where(chosen.Contains).ToList();

    // ----- the faces' own -----

    FacePictures FaceGrid.IOwner.Pictures => pictures;
    bool FaceGrid.IOwner.IsExcluded(FaceInfo face) => held.Contains(face);
    bool FaceGrid.IOwner.IsChosen(FaceInfo face) => chosen.Contains(face);
    void FaceGrid.IOwner.Toggle(FaceInfo face) { if (held.Contains(face)) return; if (!chosen.Remove(face)) chosen.Add(face); }

    void FaceGrid.IOwner.Open(FaceInfo face) {
        var p = face.Picture;
        if (p.Path == null) { Notices.Show(new Notice(FaceTexts.FileAway.Now, p.Name)); return; }
        var cover = p.Kind == FacePictureKind.Cover ? catalog.Model.Cover(p.CoverId) : null;
        FolderWindow.Opener(catalog, [new AlbumPlayer.Media.Mpv.ViewerItem(p.Path, p.Name, FileKinds.Of(p.Name), p.Size) { StartMs = cover?.SceneMs, CoverId = cover?.Id ?? 0 }], 0, this);
    }

    void FaceGrid.IOwner.Hover(FaceGrid grid, FaceInfo? face, Rect place) {
        if (face == null || gone || names.GetVisualParent() is not Visual over || grid.TranslatePoint(place.Position, over) is not { } at) { names.Hide(); return; }
        names.Soon(face.Picture.Name + (pictures.IsMissing(face) ? "\n" + FaceTexts.PictureGone.Now : ""), new Rect(at, place.Size));
    }

    void Redraw() {
        for (int i = grids.Count - 1; i >= 0; i--)
            if (grids[i].TryGetTarget(out var grid)) grid.Redraw(); else grids.RemoveAt(i);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox) return;
        double page = Math.Max(60, scroller.Viewport.Height - 60);
        double? by = e.Key switch { Key.Up => -60, Key.Down => 60, Key.PageUp => -page, Key.PageDown => page, Key.Home => double.NegativeInfinity, Key.End => double.PositiveInfinity, _ => null };
        if (by == null || e.Source is Slider) return;
        e.Handled = true;
        scroller.Offset = scroller.Offset.WithY(Math.Clamp(scroller.Offset.Y + by.Value, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
    }

    // For the checks.
    internal static FaceWindow? OpenForChecks => open;
    internal FaceSearch SearchForChecks => search;
    internal FacePictures PicturesForChecks => pictures;
    internal FaceList ListForChecks => list;
    internal ScrollViewer ScrollerForChecks => scroller;
    internal Slider LikenessForChecks => likeness;
    internal TextBox NumberForChecks => number;
    internal Button ResetForChecks => reset;
    internal Button StartForChecks => start;
    internal Button StopForChecks => stop;
    internal Button MissingForChecks => missingFind;
    internal string StatusForChecks => (status.Text ?? "").Replace("⁠", "");
    internal string MissingTextForChecks => (missingText.Text ?? "").Replace("⁠", "");
    internal int RoundsForChecks => rounds;
    internal bool GroupingForChecks => grouping != null;
    internal IReadOnlyList<(string? Name, IReadOnlyList<FaceInfo> Faces, IReadOnlyList<FaceInfo> New)> GroupsForChecks => groups.Select(g => (g.Name, (IReadOnlyList<FaceInfo>)g.Faces, (IReadOnlyList<FaceInfo>)g.New)).ToList();
    internal IReadOnlyList<FaceInfo> SinglesForChecks => singles;
    internal IReadOnlyCollection<FaceInfo> ChosenForChecks => chosen;
    internal NameCard NamesForChecks => names;
}
