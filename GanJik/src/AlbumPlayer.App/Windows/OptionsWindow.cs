using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Settings and guide (the old app's "Guide and options"): the old app's window (LoveMyShelf\src\Guide.cs), chapter by chapter. A list of chapters at the
/// left; the one chosen shows at the right, each setting right after the words about it. A choice is saved and applied
/// the moment it is clicked. The words are in OptionsWindow.Words.cs, the keys and the skips in OptionsWindow.Keys.cs.
/// A page is made when it is first asked for and then kept while the window is open; what is below the first
/// screenful is made behind, so opening a page never waits for all of it.
/// </summary>
public sealed partial class OptionsWindow : AppWindow {
    // Text may contain [[button name]] (drawn like the real button) and {{key}} (drawn like a keyboard key).
    sealed class Card {
        public string Title = "";
        public string[] Lines = [], Steps = [], Example = [], Tips = [];
        public Shortcut[] Keys = [];
        public (string Label, Action Click)[] Buttons = [];
        /// <summary>A drawing under the lines (null: none).</summary>
        public Func<Control>? Picture;
    }

    sealed record Choice(string Title, string Detail = "") {
        /// <summary>A small drawing at the left of the words (null: none).</summary>
        public Func<Control>? Picture { get; init; }
    }

    sealed class Setting {
        public required string Id;
        public required string Title;
        public string[] Lines = [], Tips = [], ExtraSearch = [];
        public Choice[] Choices = [];
        /// <summary>What a choice is called now, where that depends on another setting.</summary>
        public Func<int, string>? TitleOf;
        public int Default = -1, Columns = 1;
        /// <summary>Which choice is in force; -1 for a number that is none of them.</summary>
        public Func<int> Get = () => -1;
        public Action<int> Set = _ => { };
        /// <summary>A setting that is a number, in the unit shown.</summary>
        public Func<double>? Number;
        public Action<double>? SetNumber;
        public Func<double, string> Name = v => Plain(v);
        public string Unit = "";
        public double Min, Max, Step;
        /// <summary>The smallest difference that is kept, in the unit shown.</summary>
        public double Grain;
        /// <summary>A number that means something of its own and is no number to the person (0: one picture at a time): the box is empty while it is that.</summary>
        public double? Blank;
        /// <summary>A line that has to be found out first (off this thread).</summary>
        public Func<Task<string>>? Found;
        /// <summary>False while something else has to be turned on first: the card is hidden, and its value is kept.</summary>
        public Func<bool>? Shown;
        /// <summary>The setting that has to be chosen for this one to show: asked to go to this one while it is hidden, the window goes there.</summary>
        public string? Under;
        /// <summary>What comes under the choices, inside the card (the folder that is chosen, with its buttons).</summary>
        public Func<Setting, Page, Control>? Extra;
        public string? NoteWhenMore;
        /// <summary>What the overview says when there are no choices (the skips).</summary>
        public Func<string>? Now;
        /// <summary>Said in a tile of its own when what is in force is none of the choices and is no number (a speaker that is not plugged in).</summary>
        public Func<string>? Missing;
        public SettingDef[] Of = [];
        /// <summary>The lag mark of each choice, from the setting's declaration where it has one; a number has one mark for
        /// all its values (<see cref="LagPerChoice"/> false) and says which way it weighs more.</summary>
        public required Func<int, Lag> LagAt;
        public bool LagPerChoice = true;
        public Heavier Heavier;
        /// <summary>What it costs in memory or in reading a drive, apart from lag (null: nothing).</summary>
        public string? Weight;
        /// <summary>One line right under the title, on its card and in its row of the overview (what turning it on costs, in
        /// numbers).</summary>
        public string? Gist;

        /// <summary>The mark of what is chosen now.</summary>
        public Lag LagNow() => LagPerChoice && Get() is >= 0 and var at ? LagAt(at) : LagAt(0);
        /// <summary>One of its values may lag (including number settings that may lag when changed heavier than their default).</summary>
        public bool CanLag => LagPerChoice
            ? Enumerable.Range(0, Choices.Length).Any(i => LagAt(i).Kind == LagKind.MayLag)
            : LagAt(0).Kind == LagKind.MayLag || Of.Any(d => d is NumberSetting { Lag.Kind: LagKind.MayLag } or DecimalSetting { Lag.Kind: LagKind.MayLag });
    }

    sealed class FoldGroup(string id, string title, params object[] items) {
        public readonly string Id = id, Title = title;
        public readonly object[] Items = items;
    }

    sealed class Section(string id, string name, string? parentId = null) {
        public readonly string Id = id, Name = name;
        public readonly string? ParentId = parentId;
        public readonly List<object> Items = [];
        public readonly List<Section> Children = [];
        public bool IsGroup => Children.Count > 0;
        public bool IsChild => ParentId != null;
        public void Add(object item) => Items.Add(item);
        readonly HashSet<object> details = [];
        /// <summary>The name of the chapter's fold of finer settings, where it is not the usual one.</summary>
        public string? DetailsTitle;
        public void Details(params object[] controls) => details.UnionWith(controls);
        public void AddDetails(params object[] controls) {
            Items.AddRange(controls);
            Details(controls);
        }
        public void FinishDetails() {
            if (details.Count == 0) return;
            object[] optional = Items.Where(details.Contains).ToArray();
            Items.RemoveAll(details.Contains);
            Add(new FoldGroup(Id + ".details", DetailsTitle ?? T("더 세밀하게 설정하기", "More settings"), optional));
            details.Clear();
        }

        // Settings of features most people do not need: one closed [더 보기] fold at the end of the chapter.
        readonly HashSet<object> more = [];
        public void More(params object[] items) => more.UnionWith(items);
        public void FinishMore() {
            if (more.Count == 0) return;
            object[] folded = Items.Where(more.Contains).ToArray();
            Items.RemoveAll(more.Contains);
            Add(new FoldGroup(Id + ".more", T("더 보기", "More"), folded));
            more.Clear();
        }

        // Settings that a button of the album or viewer window changes as well: one closed fold at the very end of the chapter.
        public void FinishMain() {
            object[] mine = Items.Where(item => item is Setting s && MainScreenIds.Contains(s.Id)).ToArray();
            if (mine.Length == 0) return;
            Items.RemoveAll(mine.Contains);
            Add(new FoldGroup(Id + ".main", MainScreenTitle(), mine));
        }

        public Section Child(string id, string name) {
            var sub = new Section(id, name, Id);
            Children.Add(sub);
            return sub;
        }
    }

    sealed class TreeRow(Section section, bool isExpanded) {
        public readonly Section Section = section;
        public readonly bool IsExpanded = isExpanded;
        public override string ToString() => Section.Name;
    }

    sealed class Page {
        public readonly StackPanel Cards = new() { Margin = new Thickness(20, 16, 20, 26), MaxWidth = 744 };
        public readonly List<Action> Updates = [];
        public readonly Queue<Action> Waiting = new();
    }

    static OptionsWindow? open;

    /// <summary>One window at a time; asking again moves it to the chapter asked for (none: it stays where it is).</summary>
    /// <param name="setting">The key of a setting of that chapter to scroll to.</param>
    public static OptionsWindow Open(Window? owner, string? section = null, string? setting = null) {
        if (open != null) {
            if (section != null) open.Go(section, setting);
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return open;
        }
        open = new OptionsWindow(section);
        open.Closed += (_, _) => open = null;
        if (owner != null) open.Show(owner); else open.Show();
        if (setting != null) open.Go(section!, setting);
        return open;
    }

    readonly ListBox contents = new() { Classes = { "contents" }, Margin = new Thickness(8, 12) };
    readonly ScrollViewer scroller = new() { Classes = { "paper" }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    // [‹ Back to all settings]: at the top of the page, over what scrolls, while a setting's explanation was opened from
    // the overview; gone when another chapter is chosen in the list.
    static readonly LocalText BackWords = new("‹  한눈에 보기로", "‹  Back to all settings");
    readonly Border backBar = new() { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(28, 8), IsVisible = false };
    // The overview's rows by their setting, the one whose explanation was opened, and how far from the top of the page it stood.
    readonly Dictionary<string, Control> overviewRows = new();
    string? backTo;
    Control? backRow;
    double backDelta = double.NaN;
    readonly Panel host = new();
    readonly DispatcherTimer savedTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    readonly Dictionary<string, Page> pages = new();
    readonly HashSet<string> expanded = [];
    readonly HashSet<string> openFolds = [];
    List<Section> sections = [];
    List<TreeRow> treeRows = [];
    Section? currentSection;
    Page page = new();
    string? savedId;
    bool rebuilding, filling, swallow;
    AppLanguage language;
    bool highRate, largeSide;   // (what the chapter about GIFs was made for)

    public OptionsWindow() : this(null) { }

    OptionsWindow(string? start) : base(false) {
        Tx.Follow(this, w => w.Title = AppEdition.DecorateTitle(FolderTexts.Options.Now));
        SetBaseSize(980, 760, 600, 440);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // (The box that finds a setting stands at the top of the list's own column: nothing over the page.)
        contents.ItemTemplate = new FuncDataTemplate<TreeRow>(DrawTreeRow, supportsRecycling: false);
        var side = new Border { Classes = { "side" }, Width = 244, Child = new DockPanel { Children = { FindBox(), contents } } };
        DockPanel.SetDock(side, Dock.Left);
        SizeChanged += (_, e) => side.Width = Math.Clamp(e.NewSize.Width * 0.26, 176, 256);
        scroller.Content = host;
        var back = Press("", Back);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        Tx.Follow(back, b => b.Content = returnSearch == null ? BackWords.Now : SearchBack.Now);
        backBar.Child = back;
        AlbumPlayer.App.Making.MakingParts.Paint(backBar, Border.BackgroundProperty, "Paper");
        AlbumPlayer.App.Making.MakingParts.Paint(backBar, Border.BorderBrushProperty, "Line");
        DockPanel.SetDock(backBar, Dock.Top);
        Body = new DockPanel { Children = { side, new DockPanel { Children = { backBar, scroller } } } };
        contents.SelectionChanged += (_, _) => {
            if (rebuilding || contents.SelectedItem is not TreeRow row) return;
            EndFind(back: false);
            returnSearch = null;
            backBar.IsVisible = false;
            SelectTreeRow(row);
        };
        // The mouse's back button goes back to the overview too.
        AddHandler(PointerPressedEvent, (_, e) => {
            if (backBar.IsVisible && e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed) { e.Handled = true; Back(); }
        }, RoutingStrategies.Tunnel);
        savedTimer.Tick += (_, _) => { savedTimer.Stop(); savedId = null; Update(); };
        // The keys of the window, before the button or list that has the focus takes them.
        AddHandler(KeyDownEvent, KeyFirst, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Escape) swallow = false; }, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, e) => { if (e.Source is TextBox && waitingFor != null) { waitingFor = null; Update(); } });
        AppState.SettingsChanged += Changed;
        SpeakerChoices.Changed += Update;
        Activated += (_, _) => { Update(); AskSpeakers(); };   // (the sort and the folders' view may have been changed in a folder window)
        var catalog = AppState.Catalog;
        if (catalog != null) { catalog.OldAppChanged += OldAppChanged; catalog.JobsChanged += OldAppMoved; }
        Closed += (_, _) => {
            if (catalog != null) { catalog.OldAppChanged -= OldAppChanged; catalog.JobsChanged -= OldAppMoved; }
            closed = true; AppState.SettingsChanged -= Changed; SpeakerChoices.Changed -= Update; savedTimer.Stop(); findTimer.Stop(); foreach (var p in pages.Values) p.Waiting.Clear(); foundPage?.Waiting.Clear(); };
        Build();
        Go(start ?? "start", null);
    }

    void Changed() {
        // (Another value was chosen, here or elsewhere: there is nothing to give back any more.)
        foreach (var setting in LeafSections().SelectMany(SettingsOf))
            if (setting.Number != null && !AtFirst(setting)) beforeReset.Remove(setting.Id);
        if (language != L.Current || highRate != AppState.Settings.Get(AppSettings.MovingHighRate) || largeSide != AppState.Settings.Get(AppSettings.MovingLargeSide) || oldApp != OldAppScreens.Any(AppState.Catalog)) {
            string keepId = currentSection?.Id ?? "start";
            double offset = scroller.Offset.Y;
            Build();
            // (A search that shows is looked for again in the new words.)
            if (finding != null) {
                ShowFound(finding, toTop: true);
                FillAll();
                UpdateLayout();
                scroller.Offset = new Vector(0, offset);
                return;
            }
            var target = ResolveLeaf(FindSection(keepId) ?? sections[0]);
            if (target.ParentId is { } pid) expanded.Add(pid);
            RefreshTree(target.Id);
            Show(target, false);
            FillAll();
            UpdateLayout();
            scroller.Offset = new Vector(0, offset);
        } else Update();
    }

    void Build() {
        language = L.Current;
        highRate = AppState.Settings.Get(AppSettings.MovingHighRate);
        largeSide = AppState.Settings.Get(AppSettings.MovingLargeSide);
        oldApp = OldAppScreens.Any(AppState.Catalog);
        foreach (var p in pages.Values) p.Waiting.Clear();
        pages.Clear();
        foundPage?.Waiting.Clear();
        foundPage = null;
        host.Children.Clear();
        speakersSign = "";
        redrawSpeakers = null;
        sections = BuildSections();
        RefreshTree(currentSection?.Id);
    }

    IEnumerable<Section> LeafSections() {
        foreach (var s in sections) {
            if (s.IsGroup) foreach (var c in s.Children) yield return c;
            else yield return s;
        }
    }

    Section? FindSection(string? id) {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var s in sections) {
            if (s.Id == id) return s;
            foreach (var c in s.Children) if (c.Id == id) return c;
        }
        return null;
    }

    Section ResolveLeaf(Section section) => section.IsGroup ? section.Children[0] : section;

    Section? FindOwnerOfSetting(string settingId) {
        foreach (var leaf in LeafSections()) {
            foreach (var s in SettingsOf(leaf))
                if (s.Id == settingId || s.Of.Any(d => d.Key == settingId)) return leaf;
        }
        return null;
    }

    string DisplayPath(Section section) {
        if (section.ParentId is { } pid && FindSection(pid) is { } parent)
            return parent.Name + " › " + section.Name;
        return section.Name;
    }

    static string TreeLabel(Section section) {
        if (L.Current != AppLanguage.Korean) return section.Name;
        return section.Id switch {
            "browse.basic" => "보기·선택·검색",
            "browse.move" => "옮기기·하드 꺼내기",
            "browse.speed" => "미리 읽기·깨우기",
            "queue.make" => "작업 시점·속도",
            "editor" => "썸네일·새 파일 만들기",
            "editor.frame" => "틀·회전·여러 장",
            "editor.motion" => "화질·움직임",
            "save" => "새 파일 저장하기",
            "save.cut" => "자르기·원본 처리",
            "save.show" => "왼쪽 칸·앨범 표시",
            "gif.guide" => "만드는 법·형식",
            "large.basic" => "화면·열기·종료",
            "large.cache" => "미리 읽기·메모리",
            "large.fourk" => "4K·버벅임",
            "math.drive" => "읽기·메모리·냉각",
            "math.auto" => "자동 썸네일",
            "math.cut" => "자르기·소리",
            "system" => "연결·업데이트",
            _ => section.Name,
        };
    }

    Control DrawTreeRow(TreeRow? row, INameScope _) {
        if (row == null) return new TextBlock();
        var s = row.Section;
        if (s.IsGroup) {
            var chevron = new Button {
                Classes = { "flat" },
                Content = new TextBlock { Text = row.IsExpanded ? "▾" : "▸", FontSize = 11.5, Classes = { "subtle" }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Width = 20, Height = 20, MinWidth = 0, MinHeight = 0, Padding = default, Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Focusable = false,
            };
            string groupId = s.Id;
            chevron.Click += (_, e) => { e.Handled = true; ToggleGroup(groupId); };
            DockPanel.SetDock(chevron, Dock.Right);
            var title = new TextBlock {
                Text = TextRules.KeepWords(TreeLabel(s)), FontSize = 13.5, FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(4, 0, 0, 0),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            };
            var dock = new DockPanel { Children = { chevron, title } };
            ToolTip.SetTip(dock, s.Name);
            return dock;
        }
        if (s.IsChild) {
            var guide = new Border {
                Width = 2, Height = 13, CornerRadius = new CornerRadius(1),
                Margin = new Thickness(12, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.55,
            };
            guide[!Border.BackgroundProperty] = guide.GetResourceObservable("Subtle").ToBinding();
            DockPanel.SetDock(guide, Dock.Left);
            var childLabel = new TextBlock {
                Text = TextRules.KeepWords(TreeLabel(s)),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var dock = new DockPanel { Children = { guide, childLabel } };
            ToolTip.SetTip(dock, DisplayPath(s));
            return dock;
        }
        var label = new TextBlock {
            Text = TextRules.KeepWords(TreeLabel(s)),
            FontSize = 13.5,
            Margin = new Thickness(4, 0, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(label, DisplayPath(s));
        return label;
    }

    void ToggleGroup(string groupId) {
        if (!expanded.Remove(groupId)) expanded.Add(groupId);
        RefreshTree(finding != null ? null : currentSection?.Id);
    }

    void SelectTreeRow(TreeRow row) {
        if (row.Section.IsGroup) {
            bool wasExpanded = expanded.Contains(row.Section.Id);
            var first = row.Section.Children[0];
            if (!wasExpanded) {
                expanded.Add(row.Section.Id);
                RefreshTree(first.Id);
                Show(first, true);
            } else if (currentSection?.ParentId == row.Section.Id) {
                expanded.Remove(row.Section.Id);
                RefreshTree(null);
            } else {
                RefreshTree(first.Id);
                Show(first, true);
            }
            return;
        }
        Show(row.Section, true);
    }

    void RefreshTree(string? selectId) {
        var rows = new List<TreeRow>();
        foreach (var s in sections) {
            bool isOpen = s.IsGroup && expanded.Contains(s.Id);
            rows.Add(new TreeRow(s, isOpen));
            if (isOpen)
                foreach (var c in s.Children) rows.Add(new TreeRow(c, false));
        }
        treeRows = rows;
        rebuilding = true;
        contents.ItemsSource = treeRows;
        int idx = selectId == null ? -1 : treeRows.FindIndex(r => r.Section.Id == selectId);
        contents.SelectedIndex = idx;
        if (idx >= 0) contents.ScrollIntoView(idx);
        rebuilding = false;
    }

    void Update() {
        foreach (var update in page.Updates.ToArray()) update();
    }

    internal void Go(string sectionId, string? settingId) {
        EndFind(back: false);
        returnSearch = null;
        backBar.IsVisible = false;
        if (sectionId == "ai.photo" || sectionId == AppSettings.ImgEditProvider.Key) sectionId = "ai.media";
        Section? target = settingId != null ? FindOwnerOfSetting(settingId) : null;
        if (target == null && settingId != null) {
            if (settingId == AppSettings.SubStart.Key || settingId == AppSettings.SubAfterMake.Key || settingId == AppSettings.SubKeepOriginal.Key || settingId == AppSettings.SttFirstPieceMinutes.Key
                || settingId == AppSettings.SttPieceMinutes.Key || settingId == AppSettings.SubAtOnce.Key || settingId == AppSettings.SubReview.Key
                || settingId == AppSettings.SubOpeningSeconds.Key || settingId == AppSettings.SubPieceMode.Key)
                target = FindSection("ai.make");
            else if (settingId == AppSettings.SttProvider.Key || settingId.StartsWith("stt.", StringComparison.Ordinal))
                target = FindSection("ai.stt");
            else if (settingId == AppSettings.ImgEditProvider.Key || settingId.StartsWith("imgedit.", StringComparison.Ordinal))
                target = FindSection("ai.media");
            else if (settingId == AppSettings.SubAiProvider.Key || settingId == AppSettings.SubPreScan.Key || settingId == AppSettings.SubChunkLines.Key)
                target = FindSection("ai.subtitle");
            else if (settingId == AppSettings.AiProvider.Key)
                target = FindSection("ai.chat");
        }
        target ??= FindSection(sectionId) ?? sections[0];
        if (target.IsGroup) {
            expanded.Add(target.Id);
            target = target.Children[0];
        } else if (target.ParentId is { } pid) {
            expanded.Add(pid);
        }
        RefreshTree(target.Id);
        Show(target, true);
        if (settingId == null) return;
        settingId = SettingsOf(target).FirstOrDefault(s => s.Id == settingId || s.Of.Any(d => d.Key == settingId))?.Id ?? settingId;
        OpenFoldsFor(target, settingId);
        OpenFourKFor(settingId);
        FillAll();
        UpdateLayout();
        var card = FindCard(page.Cards, settingId);
        for (Control? node = card; node != null; node = node.Parent as Control)
            if (node is Border { Tag: Action reveal }) reveal();
        // A setting that is hidden now: the one above it, which has to be chosen first.
        for (int i = 0; i < 3 && card is { IsVisible: false } && SettingsOf(target).FirstOrDefault(s => s.Id == settingId)?.Under is { } above; i++) { settingId = above; card = FindCard(page.Cards, above); }
        if (card is Border border) {
            border.Classes.Add("located");
            DispatcherTimer.RunOnce(() => border.Classes.Remove("located"), TimeSpan.FromSeconds(2));
        }
        if (card != null) ScrollToCard(card);
    }

    void ScrollToCard(Control card) {
        UpdateLayout();
        if (card.TranslatePoint(default, page.Cards) is { } at)
            scroller.Offset = new Vector(0, Math.Max(0, at.Y + page.Cards.Margin.Top - 12));
    }

    static Control? FindCard(Panel container, string id) {
        foreach (var child in container.Children) {
            if (Equals(child.Tag, id)) return child;
            if (child is Panel inner && FindCard(inner, id) is { } found) return found;
            if (child is Border { Child: Panel nested } && FindCard(nested, id) is { } inside) return inside;
        }
        return null;
    }

    void OpenFoldsFor(Section section, string settingId) {
        bool opened = false;
        void Check(IEnumerable<object> items, List<string> chain) {
            foreach (var item in items) {
                if (item is FoldGroup fold) {
                    chain.Add(fold.Id);
                    Check(fold.Items, chain);
                    chain.RemoveAt(chain.Count - 1);
                } else if (item is Setting s && (s.Id == settingId || s.Of.Any(d => d.Key == settingId))) {
                    foreach (var fid in chain) if (openFolds.Add(fid)) opened = true;
                } else if (item is Part && settingId == MeasureId) {
                    foreach (var fid in chain) if (openFolds.Add(fid)) opened = true;
                }
            }
        }
        Check(section.Items, []);
        if (opened) Update();
    }

    internal static OptionsWindow? OpenForChecks => open;
    internal IReadOnlyList<string> SectionIds => sections.Select(s => s.Id).Concat(LeafSections().Select(s => s.Id)).Distinct().ToList();
    internal IEnumerable<SettingDef> SettingsForChecks => LeafSections().SelectMany(SettingsOf).SelectMany(s => s.Of);
    internal IEnumerable<string> SettingIdsForChecks => LeafSections().SelectMany(SettingsOf).Select(s => s.Id);
    internal ScrollViewer ScrollerForChecks => scroller;
    internal ListBox ContentsForChecks => contents;
    /// <summary>For the checks: the chapter chosen in the contents (a line of the tree), or "(none)".</summary>
    internal string ChapterForChecks => contents.SelectedItem is TreeRow row ? row.Section.Id : "(none)";
    /// <summary>Everything of the page that is open, made and laid out now.</summary>
    internal StackPanel PageForChecks() { FillAll(); UpdateLayout(); return page.Cards; }

    // keep: the overview as it was left (coming back to it from an explanation); otherwise it is made anew each time it is chosen.
    void Show(Section section, bool toTop, bool keep = false) {
        StopKeys();
        currentSection = section;
        if (section.Id == "all" && !keep && pages.Remove("all", out var stale)) host.Children.Remove(stale.Cards);
        if (!pages.TryGetValue(section.Id, out var next)) {
            pages[section.Id] = next = new Page();
            if (section.ParentId is { } pid && FindSection(pid) is { } parent) {
                var crumb = Words(parent.Name, 12.5, subtle: true, bold: true);
                crumb.Margin = new Thickness(2, 0, 0, 2);
                next.Cards.Children.Add(crumb);
            }
            next.Cards.Children.Add(new TextBlock { Text = section.Name, FontSize = 21, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 14) });
            if (SettingsOf(section).Any()) {
                var lagNote = Words(LagTexts.NoMarkMeansNoLag.Now, 12.5, subtle: true);
                lagNote.Margin = new Thickness(2, -8, 0, 12);
                next.Cards.Children.Add(lagNote);
            }
            if (FormulaLinks(section.Id, null) is { } links) next.Cards.Children.Add(links);
            var made = next;
            foreach (object item in section.Items)
                made.Waiting.Enqueue(() => made.Cards.Children.Add(DrawItem(item, made)));
            if (section.Id == "all") Overview(made);
            if (section.Id == "news") News(made);
            if (section.Id == "advanced") Advanced(made);
            Take(made, 3);
        }
        page = next;
        // (A page stays where it is and only hides: coming back to it, nothing has to be laid out again.)
        if (page.Cards.Parent == null) host.Children.Add(page.Cards);
        Update();
        foreach (var child in host.Children) child.IsVisible = ReferenceEquals(child, page.Cards);
        if (toTop) scroller.Offset = default;
        Fill();
        AskSpeakers();
    }

    static void Take(Page page, int count) {
        while (count-- > 0 && page.Waiting.TryDequeue(out var make)) make();
    }

    void FillAll() => Take(page, int.MaxValue);

    // The rest of the page, a card at a time, between the screen's own work.
    void Fill() {
        if (filling || page.Waiting.Count == 0) return;
        filling = true;
        Dispatcher.UIThread.Post(() => {
            filling = false;
            Take(page, 1);
            Fill();
        }, DispatcherPriority.Background);
    }

    // ----- drawing -----

    static string Plain(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    static TextBlock Words(string text, double size, bool subtle = false, bool bold = false) {
        var block = new TextBlock { Text = TextRules.KeepWords(text), FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (subtle) block.Classes.Add("subtle");
        if (bold) block.FontWeight = FontWeight.SemiBold;
        return block;
    }

    static TextBlock Rich(string text, double size, bool subtle) {
        var block = Words("", size, subtle);
        block.LineHeight = Math.Round(size * 1.6);
        if (!text.Contains("[[", StringComparison.Ordinal) && !text.Contains("{{", StringComparison.Ordinal)) { Put(block, TextRules.KeepWords(text), marking); return block; }
        int at = 0;
        bool afterChip = false;
        var inlines = block.Inlines!;
        void Say(string words) {
            if (words.Length == 0) return;
            // (A chip and the syllable written right after it stay on one line.)
            string kept = (afterChip && !char.IsWhiteSpace(words[0]) ? "⁠" : "") + TextRules.KeepWords(words);
            if (marking?.Where(kept) is { Count: > 0 } places) AddFound(inlines, kept, places, block);
            else inlines.Add(new Run(kept));
            afterChip = false;
        }
        while (at < text.Length) {
            int button = text.IndexOf("[[", at, StringComparison.Ordinal), key = text.IndexOf("{{", at, StringComparison.Ordinal);
            int next = button < 0 ? key : key < 0 ? button : Math.Min(button, key);
            if (next < 0) { Say(text[at..]); break; }
            Say(text[at..next]);
            bool isKey = next == key;
            int close = text.IndexOf(isKey ? "}}" : "]]", next + 2, StringComparison.Ordinal);
            if (close < 0) { Say(text[next..]); break; }
            string label = text[(next + 2)..close];
            var chip = isKey ? KeyChip(label) : ButtonChip(label, size);
            // A chip wider than the whole width of the sentence (large text in a narrow tile) is drawn a little smaller to
            // fit, whole and on one line: two lines would not fit in the sentence's line, and a cut name can't be looked for.
            var fit = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = chip };
            // An inline control stands on the text's baseline: what hangs below it keeps the chip in the middle of the letters.
            fit.Margin = new Thickness(1, 0, 1, -5.5);
            inlines.Add(new InlineUIContainer(fit));
            // In the last line it hangs below the text's own place, and a TextBlock cuts off what is outside of it.
            block.ClipToBounds = false;
            afterChip = true;
            at = close + 2;
        }
        return block;
    }

    // A button's name drawn like the button, so people know what to look for on the screen.
    static Border ButtonChip(string label, double size) => new() { Classes = { "chip" }, Child = ChipWords(label, Math.Max(12, size - 1)) };

    // A key drawn like a small rounded keyboard key.
    internal static Border KeyChip(string label) {
        var words = ChipWords(label, 12);
        words.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Classes = { "guidekey" }, Child = words };
    }

    // A chip's line is low enough to stay inside a line of a sentence. It is one line: the sentence around it wraps, and
    // the chip does not take that from it (a TextBlock inside another one has its wrapping otherwise).
    static TextBlock ChipWords(string label, double size) {
        var words = new TextBlock { FontSize = size, FontWeight = FontWeight.SemiBold, LineHeight = Math.Round(size * 1.3), TextWrapping = TextWrapping.NoWrap };
        Put(words, label, marking);
        return words;
    }

    static Border Box(bool setting) {
        var box = new Border { Classes = { "card", "guide" }, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(16, 14), CornerRadius = new CornerRadius(10) };
        if (setting) box.Classes.Add("setting");
        return box;
    }

    static TextBlock Heading(string text) => Marked(Words(text, 17, bold: true), text);

    static TextBlock Accent(string text, double size) {
        var block = Words(text, size, bold: true);
        block.Classes.Add("accent");
        return block;
    }

    TextBlock SavedLine(string id, Page on) {
        var saved = Accent(T("✓  저장됐어요. 바로 적용돼요.", "✓  Saved. It applies right away."), 13);
        saved.Margin = new Thickness(0, 10, 0, 0);
        void Show() => saved.IsVisible = savedId == id;
        Show();
        on.Updates.Add(Show);
        return saved;
    }

    // (With records that can't be written, nothing is said to be saved.)
    void NoteSaved(string id) {
        savedId = AppState.Loaded && AppState.LibraryState != AlbumPlayer.Data.DbOpenState.Ready ? null : id;
        savedTimer.Stop();
        savedTimer.Start();
    }

    static void AddLines(StackPanel stack, string[] lines, double top) {
        foreach (string line in lines) {
            var text = Rich(line, 14, false);
            text.Margin = new Thickness(0, top, 0, 0);
            stack.Children.Add(text);
        }
    }

    static void AddTips(StackPanel stack, string[] tips) {
        if (tips.Length == 0) return;
        var list = new StackPanel();
        foreach (string tip in tips) {
            var dot = new TextBlock { Text = "•", FontSize = 13, LineHeight = 21, Classes = { "subtle" }, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(dot, Dock.Left);
            list.Children.Add(new DockPanel { Margin = new Thickness(0, 2), Children = { dot, Rich(tip, 13, true) } });
        }
        stack.Children.Add(new Border { Classes = { "inset" }, Margin = new Thickness(0, 12, 0, 0), Child = list });
    }

    static bool With(string key) => key is "Ctrl+" or "Shift+" or "Alt+";

    static Border Draw(Card card, Page? on = null) {
        var box = Box(false);
        var stack = new StackPanel();
        box.Child = stack;
        if (card.Title.Length > 0) stack.Children.Add(Heading(card.Title));
        AddLines(stack, card.Lines, 7);
        if (card.Picture is { } drawn) stack.Children.Add(drawn());
        for (int i = 0; i < card.Steps.Length; i++) {
            var number = new Border { Classes = { "round" }, Width = 22, Height = 22, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 12, FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            DockPanel.SetDock(number, Dock.Left);
            stack.Children.Add(new DockPanel { Margin = new Thickness(0, 9, 0, 0), Children = { number, Rich(card.Steps[i], 14, false) } });
        }
        foreach (var shortcut in card.Keys) {
            var chips = new WrapPanel { ItemSpacing = 4, LineSpacing = 3, VerticalAlignment = VerticalAlignment.Center };
            string? last = null;
            void FillKeys() {
                var keys = shortcut.Keys;
                string now = string.Join("|", keys);
                if (last == now) return;
                last = now;
                chips.Children.Clear();
                for (int i = 0; i < keys.Length; i++) {
                    if (i > 0 && With(keys[i - 1]))
                        chips.Children.Add(new TextBlock { Text = "+", FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center });
                    chips.Children.Add(KeyChip(With(keys[i]) ? keys[i][..^1] : keys[i]));
                }
            }
            FillKeys();
            if (shortcut.Bindings != null) on?.Updates.Add(FillKeys);
            var text = Rich(shortcut.What, 14, false);
            text.Margin = new Thickness(0, 0, 8, 0);
            stack.Children.Add(new NameAndKeys { Margin = new Thickness(0, 9, 0, 0), Children = { text, chips } });
        }
        if (card.Example.Length > 0) {
            var lines = new StackPanel();
            foreach (string line in card.Example) {
                var text = Marked(Words(line, 13, !line.StartsWith(' ')), line);
                text.Margin = new Thickness(0, 1);
                lines.Children.Add(text);
            }
            stack.Children.Add(new Border { Classes = { "inset" }, Margin = new Thickness(0, 12, 0, 0), Child = lines });
        }
        if (card.Buttons.Length > 0) {
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var (label, click) in card.Buttons) row.Children.Add(Press(label, click));
            stack.Children.Add(row);
        }
        AddTips(stack, card.Tips);
        return box;
    }

    Control DrawItem(object item, Page on) => item switch {
        Card card => Draw(card, on),
        Speakers => DrawSpeakers(on),
        Part part => part.Make(on),
        FoldGroup fold => DrawFold(fold, on),
        _ => DrawSetting((Setting)item, on),
    };

    Control DrawFold(FoldGroup fold, Page on) {
        var label = Accent(fold.Title, 14);
        var btn = new Button {
            Classes = { "flat" }, Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 12),
            Padding = new Thickness(14, 10),
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
        };
        var body = new StackPanel();
        foreach (var child in fold.Items) body.Children.Add(DrawItem(child, on));
        TextBlock.SetTextWrapping(btn, TextWrapping.Wrap);
        AutomationProperties.SetName(btn, fold.Title);
        var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = btn };
        line[!Border.BorderBrushProperty] = line.GetResourceObservable("Line").ToBinding();
        var wrap = new StackPanel { Children = { line, body } };
        void Sync() {
            bool visible = body.Children.Any(c => c.IsVisible);
            wrap.IsVisible = visible;
            bool isOpen = openFolds.Contains(fold.Id);
            label.Text = (isOpen ? "▾   " : "▸   ") + fold.Title;
            body.IsVisible = isOpen;
        }
        btn.Click += (_, _) => {
            if (!openFolds.Remove(fold.Id)) openFolds.Add(fold.Id);
            Sync();
            if (openFolds.Contains(fold.Id)) Layouts.Renew(body);
        };
        Sync();
        on.Updates.Add(Sync);
        return wrap;
    }

    static Button Press(string label, Action click) {
        var button = new Button { Classes = { "plain" }, Content = label };
        // (A label wider than its row goes on to a second line instead of being cut: large text, a narrow window.)
        TextBlock.SetTextWrapping(button, TextWrapping.Wrap);
        button.Click += (_, _) => click();
        return button;
    }

    // The privacy policy's line in the [기록] chapter: underlined like a link, it opens the page in the browser.
    // The Store edition keeps the mudawnlab.com page; the GitHub edition opens PRIVACY.md in its public repository.
    static (string Line, string Address) PrivacyWords() => AlbumPlayer.Windows.Packaging.IsPackaged
        ? (GuideTexts.PrivacyLine.Now, GuideTexts.PrivacyAddress.Now)
        : (GuideTexts.GitHubPrivacyLine.Now, GuideTexts.GitHubPrivacyAddress.Now);

    static Border PrivacyLine() {
        var (line, address) = PrivacyWords();
        var words = Rich(line, 14, false);
        words.TextDecorations = TextDecorations.Underline;
        var link = new Button { Classes = { "flat" }, Padding = new Thickness(0), MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left, Cursor = new Cursor(StandardCursorType.Hand), Content = words };
        AutomationProperties.SetName(link, line);
        link.Click += (_, _) => _ = AlbumPlayer.Windows.Feedback.Open(address);
        var box = Box(false);
        box.Child = link;
        return box;
    }

    Border DrawSetting(Setting setting, Page on) {
        var box = Box(true);
        box.Tag = setting.Id;
        var stack = new StackPanel();
        box.Child = stack;
        stack.Children.Add(Heading(setting.Title));
        AddLines(stack, setting.Gist is { } gist ? [gist, .. setting.Lines] : setting.Lines, 7);
        if (setting.Id == AppSettings.SkipCount.Key) stack.Children.Add(SkipLines(on));
        if (setting.Choices.Length > 0) {
            Panel list = setting.Columns > 1 ? new EvenGrid { Columns = setting.Columns } : new StackPanel { Spacing = 8 };
            list.Margin = new Thickness(0, 10, 0, 0);
            for (int i = 0; i < setting.Choices.Length; i++) list.Children.Add(ChoiceTile(setting, i, on));
            if (setting.Missing is { } missing) list.Children.Add(MissingTile(setting, missing, on));
            stack.Children.Add(list);
        }
        if (setting.Number != null) stack.Children.Add(EntryTile(setting, on));
        // A number's one mark for all its values, then what it costs in memory or drives.
        if (!setting.LagPerChoice) {
            var mark = LagLine(setting.LagAt(0), setting.Heavier, 13);
            mark.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(mark);
            // (Said again when what is chosen makes it another: the 4 key's types, with Even among them or not.)
            on.Updates.Add(() => Relabel(mark, setting.LagAt(0), setting.Heavier));
        }
        if (setting.Weight is { } weight) {
            var cost = Words(weight, 12.5, true);
            cost.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(cost);
        }
        if (setting.Extra is { } extra) stack.Children.Add(extra(setting, on));
        if (setting.NoteWhenMore is { } more) {
            var note = Words(more, 13);
            note.Margin = new Thickness(0, 8, 0, 0);
            void Say() => note.IsVisible = setting.Number!() > ((NumberSetting)setting.Of[0]).Default;
            Say();
            on.Updates.Add(Say);
            stack.Children.Add(note);
        }
        if (setting.Found is { } found) {
            var line = Words("", 13, true);
            line.Margin = new Thickness(0, 8, 0, 0);
            line.IsVisible = false;
            async void Find() {
                try { line.Text = TextRules.KeepWords(await found()); line.IsVisible = true; } catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            Find();
            stack.Children.Add(line);
        }
        AddTips(stack, setting.Tips);
        if (FormulaLinks("", setting.Id) is { } links) stack.Children.Add(links);
        stack.Children.Add(SavedLine(setting.Id, on));
        if (setting.Shown is { } shown) {
            void Appear() => box.IsVisible = shown();
            Appear();
            on.Updates.Add(Appear);
        }
        return box;
    }

    // "렉 없음", making-only queue notice, or "렉이 걸리는 경우 이것 때문일 수 있어요: …": subtle gray text, with a small amber dot before
    // may-lag, and a concrete reason in the tooltip on hover (200 &).
    static readonly IBrush AmberDot = new SolidColorBrush(Color.Parse("#FFB7791F"));

    sealed class LagMark : Avalonia.Controls.Grid {
        readonly Border dot;
        readonly TextBlock text;
        string? lastTip;

        public LagMark(Lag lag, Heavier heavier, double size) {
            ColumnDefinitions = new ColumnDefinitions("Auto,*");
            Background = Brushes.Transparent;
            Margin = new Thickness(0, 4, 0, 0);
            dot = new Border {
                Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                Background = AmberDot,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, size >= 13 ? 6 : 5, 6, 0),
            };
            text = Words("", size, subtle: true);
            SetColumn(text, 1);
            Children.Add(dot);
            Children.Add(text);
            Set(lag, heavier);
        }

        public void Set(Lag lag, Heavier heavier) {
            if (lag.Kind == LagKind.None) {
                IsVisible = false;
                if (lastTip != null) { lastTip = null; ToolTip.SetTip(this, null); }
                return;
            }
            IsVisible = true;
            string words = TextRules.KeepWords(lag.WordsWith(heavier));
            if (marking != null || text.Inlines is { Count: > 0 }) Put(text, words, marking);
            else if (text.Text != words) text.Text = words;
            dot.IsVisible = lag.Kind == LagKind.MayLag;
            string? tip = lag.Tip(heavier);
            if (tip != lastTip) {
                lastTip = tip;
                ToolTip.SetTip(this, tip == null ? null : new TextBlock {
                    Text = TextRules.KeepWords(tip), MaxWidth = 420, TextWrapping = TextWrapping.Wrap,
                });
            }
        }
    }

    static LagMark LagLine(Lag lag, Heavier heavier, double size) => new(lag, heavier, size);

    static void Relabel(LagMark mark, Lag lag, Heavier heavier) => mark.Set(lag, heavier);

    Button ChoiceTile(Setting setting, int index, Page on) {
        var choice = setting.Choices[index];
        var row = new DockPanel();
        if (index == setting.Default) {
            var badge = new Border { Classes = { "badge" }, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = Words(T("기본값", "Default"), 11, true) };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
        }
        var title = Words("", 14, bold: true);
        // The badge stands beside the title only: the words under it have the tile's whole width (beside the badge all
        // the way down they would have half of it, a word to a line with large text).
        bool narrow = setting.Columns > 2;
        row.Children.Add(title);
        var text = new StackPanel { Children = { row } };
        if (choice.Detail.Length > 0)
            foreach (string part in choice.Detail.Split('\n')) {
                var detail = Rich(part, 13, true);
                detail.Margin = new Thickness(0, 3, 0, 0);
                text.Children.Add(detail);
            }
        if (setting.LagPerChoice && setting.LagAt(index).Kind != LagKind.None) text.Children.Add(LagLine(setting.LagAt(index), setting.Heavier, 12));
        Control content = text;
        if (!narrow && choice.Picture is { } draw) {
            var picture = draw();
            picture.Margin = new Thickness(0, 2, 14, 2);
            DockPanel.SetDock(picture, Dock.Left);
            content = new DockPanel { Children = { picture, text } };
        }
        var tile = new Button { Classes = { "choice" }, Content = content };
        AutomationProperties.SetName(tile, choice.Title);
        bool? was = null;
        string called = "";
        var mark = marking;
        void Mark() {
            bool chosen = setting.Get() == index;
            string name = setting.TitleOf?.Invoke(index) ?? choice.Title;
            if (chosen == was && name == called) return;
            was = chosen;
            if (called.Length > 0 && name != called) AutomationProperties.SetName(tile, name);
            called = name;
            Put(title, (chosen ? "✓  " : "") + TextRules.KeepWords(name), mark);
            title.Classes.Set("accent", chosen);
            tile.Classes.Set("chosen", chosen);
            AutomationProperties.SetItemStatus(tile, chosen ? T("골라져 있음", "chosen") : "");
        }
        Mark();
        on.Updates.Add(Mark);
        tile.Click += (_, _) => Choose(setting, index);
        return tile;
    }

    // A choice pressed, on its card or in the overview: saved and applied at once.
    void Choose(Setting setting, int index) {
        // The first value pressed again right away: what it was before.
        if (setting.Number != null && index == setting.Default) { ToFirst(setting); return; }
        NoteSaved(setting.Id);
        setting.Set(index);
        Update();
    }

    // ----- the one folder new files gather in (the old app's EditedFolderPicker) -----

    // Under "All in one folder", while that is chosen: the folder, [Select another folder…], [Open this folder], and
    // [Back to the first folder] once another was chosen. Whether the folder is there is not looked at for this (a drive
    // that sleeps is not woken to draw a card); opening it is what looks.
    Control NewFilesFolderPicker(Setting setting, Page on) {
        var label = Words(T("새 파일을 모으는 폴더", "The folder new files gather in"), 13, bold: true);
        var path = new TextBox { Classes = { "entry" }, IsReadOnly = true, FontSize = 13, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(path, T("새 파일을 모으는 폴더", "The folder new files gather in"));
        var said = Words("", 13, true);
        said.Margin = new Thickness(0, 8, 0, 0);
        said.IsVisible = false;
        void Say(string words) { said.Text = TextRules.KeepWords(words); said.IsVisible = words.Length > 0; }
        void Use(string folder) {
            NoteSaved(setting.Id);
            AppState.Change(AppSettings.NewFilesFolder, folder);
            Say("");
            Update();
        }
        var pick = new Button { Classes = { "plain", "chosen" }, Content = T("다른 폴더 선택…", "Select another folder…") };
        pick.Click += (_, _) => FolderPickerWindow.Choose(this, AlbumPlayer.App.Background.ViewerSetup.NewFilesFolder(), chosen => { if (!closed) Use(chosen); });
        var show = Press(T("이 폴더 열기", "Open this folder"), async () => {
            string folder = AlbumPlayer.App.Background.ViewerSetup.NewFilesFolder();
            bool there = false;
            // (Made if it is not there yet, as the first file saved would make it. Off this thread: its drive may have to wake.)
            try { there = await Task.Run(() => { try { System.IO.Directory.CreateDirectory(folder); return true; } catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; } }); }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            if (closed) return;
            if (there) { Say(""); _ = AlbumPlayer.Windows.Feedback.Open(folder, folder: true); }
            else Say(T("이 폴더를 열 수 없어요. 드라이브가 연결되어 있는지 봐 주세요. 그동안 새 파일은 사진 폴더의 ‘앨범 플레이어 편집’에 저장돼요.",
                "This folder can't be opened. See that its drive is connected. Until then new files are saved in ‘Album Player edits’ in your Pictures."));
        });
        var first = Press(T("기본 폴더로 되돌리기", "Back to the first folder"), () => Use(""));
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { pick, show, first } };
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { label, path, buttons, said } };
        void Show() {
            panel.IsVisible = AppState.Settings.Get(AppSettings.NewFilePlace) == AppSettings.NewFileTogether;
            if (!panel.IsVisible) return;
            string folder = AlbumPlayer.App.Background.ViewerSetup.NewFilesFolder();
            if (path.Text != folder) path.Text = folder;
            first.IsVisible = AppState.Settings.Get(AppSettings.NewFilesFolder).Length > 0;
        }
        Show();
        on.Updates.Add(Show);
        return panel;
    }

    // ----- a number's first value, and back -----

    // What a number was right before it was put back to its first value, while it still is at its first value.
    readonly Dictionary<string, double> beforeReset = new();

    static double First(Setting setting) => setting.Of[0] is DecimalSetting point ? point.Default : ((NumberSetting)setting.Of[0]).Default * Unit(setting);
    static bool AtFirst(Setting setting) => Math.Abs(setting.Number!() - First(setting)) < 1e-9;

    void ToFirst(Setting setting) {
        double now = setting.Number!();
        if (!AtFirst(setting)) {
            NoteSaved(setting.Id);
            setting.SetNumber!(Math.Round(First(setting), 6));
            beforeReset[setting.Id] = now;
        } else if (beforeReset.Remove(setting.Id, out double before)) {
            NoteSaved(setting.Id);
            setting.SetNumber!(before);
        } else if (setting.Choices.Length > 0) NoteSaved(setting.Id);
        Update();
    }

    // The speaker that was chosen but is not plugged in: named, and kept.
    static Border MissingTile(Setting setting, Func<string> says, Page on) {
        var words = Accent("", 14);
        var tile = new Border { Classes = { "entry", "chosen" }, Child = words };
        void Show() {
            tile.IsVisible = setting.Get() < 0;
            if (tile.IsVisible) words.Text = TextRules.KeepWords("✓  " + says());
        }
        Show();
        on.Updates.Add(Show);
        return tile;
    }

    sealed class Stepper : RepeatButton { protected override Type StyleKeyOverride => typeof(Button); }

    // "Type your own": the last card of a number setting. It is the chosen one when the value is none of the choices.
    Border EntryTile(Setting setting, Page on) {
        string own = T("직접 입력", "Type your own");
        var title = Words("", 14, bold: true);
        var tile = new Border { Classes = { "entry" }, Margin = new Thickness(0, 8, 0, 0) };
        double told = double.NaN;
        void Show() {
            double now = setting.Number!();
            bool chosen = setting.Get() < 0;
            if (told.Equals(now) && tile.Classes.Contains("chosen") == chosen) return;
            told = now;
            tile.Classes.Set("chosen", chosen);
            title.Classes.Set("accent", chosen);
            title.Text = TextRules.KeepWords(chosen ? "✓  " + own + "  ·  " + T("지금 ", "now ") + setting.Name(now) : own);
        }
        tile.Child = new StackPanel { Children = { title, NumberEntry(setting, on, own) } };
        Show();
        on.Updates.Add(Show);
        return tile;
    }

    // − the number + [Apply] [Reset], and under it what can be entered: on a number's card, and in its row of the
    // overview, both with the same reading and saving.
    StackPanel NumberEntry(Setting setting, Page on, string? called = null) {
        double local = setting.Number!();
        var box = new TextBox { Classes = { "entry" }, Width = 88 };
        AutomationProperties.SetName(box, called == null ? setting.Title : setting.Title + ": " + called);
        string lowest = setting.Min == 0 ? L.PF("0{0}", "0 {0}", setting.Unit) : setting.Name(setting.Min), highest = setting.Name(setting.Max);
        string range = L.PF("{0}부터 {1}까지 넣을 수 있어요.", "You can enter from {0} to {1}.", lowest, highest);
        var hint = Words(range, 13, true);
        hint.Margin = new Thickness(0, 8, 0, 0);
        string shown = "";
        string InBox(double v) => setting.Blank is { } none && Math.Abs(v - none) < 1e-9 ? "" : Plain(v);
        void Put(double v) { local = v; shown = InBox(v); box.Text = shown; }
        AutomationProperties.SetHelpText(box, range);
        void Say(string text, bool wrong = false) {
            hint.Text = TextRules.KeepWords(text);
            hint.Classes.Set("error", wrong);
            box.Classes.Set("invalid", wrong);
            AutomationProperties.SetHelpText(box, wrong ? text + " " + range : range);
        }
        box.TextChanged += (_, _) => {
            if ((box.Text ?? "") == shown) { Say(range); return; }
            Say(range + " " + T("Enter를 누르거나 다른 곳을 누르면 저장됩니다. Esc로 입력을 취소할 수 있습니다.",
                "Enter or leaving the field saves your edit. Esc cancels it."));
        };
        var reset = Press(Texts.Reset.Now, () => { ToFirst(setting); Put(setting.Number!()); Say(range); });
        reset.MinHeight = 34;
        void Show() {
            double now = setting.Number!();
            // While a number is being typed it is left alone; a box that only has the cursor in it follows.
            if (!box.IsFocused || (box.Text ?? "") == shown) { if ((box.Text ?? "") != InBox(now)) Put(now); }
            bool undo = beforeReset.ContainsKey(setting.Id) && AtFirst(setting);
            reset.Content = (undo ? Texts.Undo : Texts.Reset).Now;
            reset.IsEnabled = undo || !AtFirst(setting);
        }
        void Commit(double value) {
            double next = Math.Clamp(Math.Round(value / Unit(setting)) * Unit(setting), setting.Min, setting.Max);
            // (Where 0 means something of its own, a very small number is not taken for it.)
            if (value > 0 && next == 0 && setting.Of[0] is DecimalSetting) next = Unit(setting);
            next = Math.Round(next, 6);
            Say(value > setting.Max + 1e-9 ? T(setting.Name(next) + "보다 큰 값은 넣을 수 없어서 " + setting.Name(next) + "에 맞췄어요.", "Nothing bigger than " + setting.Name(next) + " can be entered, so it was set to " + setting.Name(next) + ".")
                : value < setting.Min - 1e-9 ? T(setting.Name(next) + "보다 작은 값은 넣을 수 없어서 " + setting.Name(next) + "에 맞췄어요.", "Nothing smaller than " + setting.Name(next) + " can be entered, so it was set to " + setting.Name(next) + ".") : range);
            Put(next);
            if (Math.Abs(next - setting.Number!()) < 1e-9) return;
            NoteSaved(setting.Id);
            beforeReset.Remove(setting.Id);
            setting.SetNumber!(next);
            Update();
        }
        static bool Read(string? text, out double value) =>
            double.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        void Typed() {
            if ((box.Text ?? "") == shown) { Say(range); return; }
            if (Read(box.Text, out double value)) Commit(value);
            else Say(T("숫자만 넣어 주세요.", "Enter numbers only."), wrong: true);
        }
        box.LostFocus += (_, _) => {
            if ((box.Text ?? "") == shown) return;
            Typed();
            if ((box.Text ?? "") != shown) Put(setting.Number!());
        };
        // To the next step on the grid (0.07 to 0.08; 20 to 25), inside the range.
        double Stepped(int direction) {
            double at = ((box.Text ?? "") != shown && Read(box.Text, out double typed) ? typed : local) / setting.Step;
            double next = direction > 0 ? Math.Floor(at + 1e-6) + 1 : Math.Ceiling(at - 1e-6) - 1;
            return Math.Clamp(Math.Round(next * setting.Step, 6), setting.Min, setting.Max);
        }
        box.KeyDown += (_, e) => {
            if (e.Key is Key.Enter) Typed();
            else if (e.Key is Key.Up) Commit(Stepped(1));
            else if (e.Key is Key.Down) Commit(Stepped(-1));
            else if (e.Key is Key.Escape) { Put(setting.Number!()); Say(range); scroller.Focus(); FocusManager?.Focus(null); }
            else return;
            e.Handled = true;
        };
        // The wheel scrolls the guide, including when a number box still has focus.
        Stepper Sign(string glyph, int direction, string name) {
            var button = new Stepper { Classes = { "plain" }, Content = glyph, Width = 34, MinHeight = 34, Padding = default, FontSize = 17, Delay = 420, Interval = 90, ClickMode = ClickMode.Press,
                HorizontalContentAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            bool held = false;
            button.AddHandler(PointerPressedEvent, (_, _) => held = true, RoutingStrategies.Tunnel);
            void Let() { if (held) { held = false; Commit(local); } }
            button.AddHandler(PointerReleasedEvent, (_, _) => Let(), RoutingStrategies.Bubble, handledEventsToo: true);
            button.PointerCaptureLost += (_, _) => Let();
            // Held down, the number keeps going in the box and is saved once, when the button is let go.
            button.Click += (_, _) => { if (held) Put(Stepped(direction)); else Commit(Stepped(direction)); };
            return button;
        }
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(Sign("−", -1, T("한 단계 줄이기", "One step smaller")));
        row.Children.Add(box);
        if (setting.Unit.Length > 0) row.Children.Add(new TextBlock { Text = setting.Unit, FontSize = 14, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center });
        var plus = Sign("+", 1, T("한 단계 늘리기", "One step bigger"));
        plus.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(plus);
        var apply = Press(T("적용", "Apply"), Typed);
        apply.MinHeight = 34;
        apply.Focusable = false;
        row.Children.Add(apply);
        row.Children.Add(reset);
        var entry = new StackPanel { Children = { row, hint } };
        Show();
        on.Updates.Add(Show);
        return entry;
    }

    // The smallest difference that is kept (a thousandth of a second, one pixel …).
    static double Unit(Setting setting) => setting.Of[0] is NumberSetting ? setting.Grain : setting.Of[0] is DecimalSetting ? 0.01 : 1e-6;

    // [Only what may lag] of the overview, while it is pressed.
    bool lagOnly;

    // "All settings at a glance": every setting in a row of its own, with its lag mark, what changes it right there, and
    // [See the explanation ›] at its right. At the top [Only what may lag]: then only the settings one of whose values
    // may lag, those whose chosen value may come first. Made a row at a time between the screen's own work, as every page
    // is.
    /// <summary>Settings that a button of the album window changes the same way (the sort button, the [View] of the subfolders'
    /// line): in every chapter and in the overview they are in a fold of their own at the very end, closed at first.</summary>
    static readonly HashSet<string> MainScreenIds = ["folderView", "sort", "direction", AppSettings.ShuffleTogether.Key];
    const string MainFoldId = "all.main";
    static string MainScreenTitle() => T("메인 화면에서도 바꿀 수 있는 설정", "Settings the main windows change too");

    /// <summary>At the top of the overview, open: the settings worth a look first. They are in their own places below as well,
    /// and the rows are of one page, so a change in one shows in the other at once.</summary>
    static readonly string[] CoreIds = [AppSettings.TileShape.Key, AppSettings.WideTiles.Key, AppSettings.FillGaps.Key, AppSettings.GapLook.Key,
        AppSettings.GapDateUnit.Key, AppSettings.HoverPlay.Key, AppSettings.SubStart.Key, AppSettings.CloseWhileWorking.Key];

    void Overview(Page on) {
        overviewRows.Clear();
        on.Waiting.Enqueue(() => {
            var only = Press(lagOnly ? LagTexts.AllAgain.Now : LagTexts.OnlyLag.Now, () => { lagOnly = !lagOnly; if (FindSection("all") is { } allSec) Show(allSec, true); });
            only.Classes.Set("chosen", lagOnly);
            only.HorizontalAlignment = HorizontalAlignment.Left;
            var header = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 14), Children = { only } };
            if (!lagOnly) header.Children.Add(Words(LagTexts.NoMarkMeansNoLag.Now, 12.5, subtle: true));
            on.Cards.Children.Add(header);
        });
        if (lagOnly) { LagOverview(on); return; }
        var core = CoreIds.Select(id => LeafSections().SelectMany(leaf => SettingsOf(leaf).Where(s => s.Id == id).Select(s => (Leaf: leaf, Setting: s))).FirstOrDefault())
            .Where(pair => pair.Setting != null).ToList();
        if (core.Count > 0) {
            var coreStack = new StackPanel { Children = { Heading(T("★ 먼저 보면 좋은 핵심 설정", "★ The settings worth a look first")) } };
            on.Waiting.Enqueue(() => {
                var about = Words(T("아래 제자리에도 같은 설정이 있어요. 어느 쪽에서 바꿔도 함께 바뀌어요.", "Each is in its own place below too; changing either changes both."), 12.5, subtle: true);
                about.Margin = new Thickness(0, 4, 0, 0);
                coreStack.Children.Add(about);
                var box = Box(false);
                box.Child = coreStack;
                on.Cards.Children.Add(box);
            });
            foreach (var (leaf, setting) in core) on.Waiting.Enqueue(() => coreStack.Children.Add(OverviewRow(leaf, setting, on, chapter: true)));
        }
        foreach (var top in sections) {
            var pairs = (top.IsGroup ? top.Children : [top])
                .SelectMany(leaf => SettingsOf(leaf).Where(s => !MainScreenIds.Contains(s.Id)).Select(s => (Leaf: leaf, Setting: s))).ToList();
            if (pairs.Count == 0) continue;
            var stack = new StackPanel { Children = { Heading(top.Name) } };
            on.Waiting.Enqueue(() => {
                var box = Box(false);
                box.Child = stack;
                on.Cards.Children.Add(box);
            });
            // (Every row is made, the hidden ones too: one that something else turns on appears under it the moment it is.)
            foreach (var (leaf, setting) in pairs) on.Waiting.Enqueue(() => stack.Children.Add(OverviewRow(leaf, setting, on, chapter: false)));
        }
        // Last, closed: what the album window's own buttons change as well.
        var main = LeafSections().SelectMany(leaf => SettingsOf(leaf).Where(s => MainScreenIds.Contains(s.Id)).Select(s => (Leaf: leaf, Setting: s))).ToList();
        if (main.Count == 0) return;
        var body = new StackPanel();
        on.Waiting.Enqueue(() => {
            var label = Accent("", 15);
            var fold = new Button {
                Classes = { "flat" }, Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0, 2), FontWeight = FontWeight.SemiBold,
            };
            TextBlock.SetTextWrapping(fold, TextWrapping.Wrap);
            AutomationProperties.SetName(fold, MainScreenTitle());
            var about = Words(T("앨범창의 정렬 버튼과 하위폴더 줄의 [보기]로도 똑같이 바꿀 수 있어요.", "The album window's sort button and the [View] of the subfolders' line change these in the same way."), 12.5, subtle: true);
            about.Margin = new Thickness(0, 2, 0, 0);
            void Sync() {
                bool isOpen = openFolds.Contains(MainFoldId);
                label.Text = (isOpen ? "▾   " : "▸   ") + MainScreenTitle();
                body.IsVisible = isOpen;
            }
            fold.Click += (_, _) => {
                if (!openFolds.Remove(MainFoldId)) openFolds.Add(MainFoldId);
                Sync();
                if (openFolds.Contains(MainFoldId)) Layouts.Renew(body);
            };
            Sync();
            on.Updates.Add(Sync);
            var box = Box(false);
            box.Child = new StackPanel { Children = { fold, about, body } };
            on.Cards.Children.Add(box);
        });
        foreach (var (leaf, setting) in main) on.Waiting.Enqueue(() => body.Children.Add(OverviewRow(leaf, setting, on, chapter: true)));
    }

    string NowWords(Setting setting) {
        int at = setting.Get();
        return setting.Now?.Invoke() ?? (at >= 0 ? setting.TitleOf?.Invoke(at) ?? setting.Choices[at].Title : setting.Missing != null ? setting.Missing() : setting.Name(setting.Number!()) + T(" (직접 입력한 값)", " (typed in)"));
    }

    // Only the settings that may lag: those whose chosen value may lag first, then the rest, each with its chapter.
    readonly Dictionary<string, int> lagOrder = new();
    void LagOverview(Page on) {
        var all = LeafSections().SelectMany(group => SettingsOf(group).Where(s => s.CanLag).Select(s => (Group: group, Setting: s)))
            .OrderBy(x => lagOrder.GetValueOrDefault(x.Setting.Id, x.Setting.LagNow().Kind == LagKind.MayLag ? 0 : 1)).ToList();
        for (int i = 0; i < all.Count; i++) lagOrder[all[i].Setting.Id] = i;
        var stack = new StackPanel { Children = { Heading(LagTexts.OnlyLagTitle.Now) } };
        on.Waiting.Enqueue(() => {
            var box = Box(false);
            var about = Words(LagTexts.OnlyLagAbout.Now, 13, true);
            about.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(about);
            box.Child = stack;
            on.Cards.Children.Add(box);
        });
        foreach (var (group, setting) in all) on.Waiting.Enqueue(() => stack.Children.Add(OverviewRow(group, setting, on, chapter: true)));
    }

    // One row of the overview: (its chapter,) its name, what changes it, its lag mark as the value now makes it, "Saved" as on its card,
    // and [See the explanation ›]. A setting that doesn't fit in a row (the skips and their keys, a speaker for each monitor) says what
    // it is now instead, and has the button only; one whose words say more than its choice (where new files go) says both.
    Control OverviewRow(Section group, Setting setting, Page on, bool chapter) {
        var lines = new StackPanel();
        if (chapter) lines.Children.Add(Words(DisplayPath(group), 12, true));
        lines.Children.Add(Rich(setting.Title, 14, false));
        if (setting.Gist is { } gist) {
            var said = Words(gist, 12.5, true);
            said.Margin = new Thickness(0, 2, 0, 0);
            lines.Children.Add(said);
        }
        var control = DirectControl(setting, on);
        if (control != null) lines.Children.Add(control);
        // (What it is now, where nothing changes it here, or where it says more than its choice: the folder new files gather in.)
        if (control == null || setting.Now != null) {
            var current = Words("", 13);
            current.Classes.Add("accent");
            current.Margin = new Thickness(0, 2, 0, 0);
            void SayNow() { string text = TextRules.KeepWords(T("지금: ", "Now: ") + NowWords(setting)); if (current.Text != text) current.Text = text; }
            SayNow();
            on.Updates.Add(SayNow);
            lines.Children.Add(current);
        }
        var mark = LagLine(setting.LagNow(), setting.LagPerChoice ? Heavier.Neither : setting.Heavier, 12);
        mark.Margin = new Thickness(0, 3, 0, 0);
        void Mark() => mark.Set(setting.LagNow(), setting.LagPerChoice ? Heavier.Neither : setting.Heavier);
        on.Updates.Add(Mark);
        lines.Children.Add(mark);
        var saved = SavedLine(setting.Id, on);
        saved.Margin = new Thickness(0, 4, 0, 0);
        lines.Children.Add(saved);
        // A pale color behind the row, for a moment, when the overview is come back to from its explanation.
        var shine = new Border { IsHitTestVisible = false, Opacity = 0, CornerRadius = new CornerRadius(8), Margin = new Thickness(-10, -5) };
        AlbumPlayer.App.Making.MakingParts.Paint(shine, Border.BackgroundProperty, "Accent");
        shine.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(450) }];
        var row = new Panel { Margin = new Thickness(0, chapter ? 14 : 12, 0, 0), Tag = shine };
        var explain = Press(T("설명 보기", "See the explanation") + "  ›", () => Explain(group, setting, row));
        explain.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(shine);
        row.Children.Add(new BesideOrUnder { Children = { lines, explain } });
        if (setting.Shown is { } shown) {
            void Appear() => row.IsVisible = shown();
            Appear();
            on.Updates.Add(Appear);
        }
        overviewRows[setting.Id] = row;
        return row;
    }

    // What changes a setting right in its row: a number's − box + as on its card; a few short choices side by side; more or longer
    // ones in a list that opens. Null: it has no one-line way (a speaker that is chosen and not plugged in, the skips).
    Control? DirectControl(Setting setting, Page on) {
        if (setting.Missing != null) return null;
        if (setting.Number != null) {
            var entry = NumberEntry(setting, on);
            entry.Margin = new Thickness(0, -2, 0, 0);
            return entry;
        }
        int count = setting.Choices.Length;
        if (count == 0) return null;
        string Name(int i) => setting.TitleOf?.Invoke(i) ?? setting.Choices[i].Title;
        int letters = Enumerable.Range(0, count).Sum(i => Name(i).Length);
        var control = count <= 4 && letters <= (language == AppLanguage.English ? 44 : 28) ? ChoiceButtons(setting, on, Name) : ChoiceList(setting, on, Name);
        control.Margin = new Thickness(0, 6, 0, 0);
        return control;
    }

    // The choices side by side as one control; the one in force is raised.
    Control ChoiceButtons(Setting setting, Page on, Func<int, string> name) {
        // (Where the row is narrower than the choices, the last ones go on to a second line instead of out of the card.)
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        var buttons = new Button[setting.Choices.Length];
        for (int i = 0; i < buttons.Length; i++) {
            int mine = i;
            buttons[i] = new Button { Classes = { "segment" }, FontSize = 13, Content = name(i) };
            buttons[i].Click += (_, _) => Choose(setting, mine);
            row.Children.Add(buttons[i]);
        }
        var box = new Border { Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left };
        AlbumPlayer.App.Making.MakingParts.Paint(box, Border.BackgroundProperty, "Panel");
        AlbumPlayer.App.Making.MakingParts.Paint(box, Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(box, setting.Title);
        void Mark() {
            int now = setting.Get();
            for (int i = 0; i < buttons.Length; i++) {
                buttons[i].Classes.Set("chosen", i == now);
                string words = name(i);
                if (!Equals(buttons[i].Content, words)) buttons[i].Content = words;
            }
        }
        Mark();
        on.Updates.Add(Mark);
        return box;
    }

    // The choices in a list that opens.
    Control ChoiceList(Setting setting, Page on, Func<int, string> name) {
        var list = new ComboBox { Classes = { "quiet" }, MinHeight = 30, FontSize = 13, Padding = new Thickness(9, 2, 4, 3), CornerRadius = new CornerRadius(8), MinWidth = 180, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
        // Where the row is narrow (bigger text, half a screen), a long name ends in "…"; the tip has all of it.
        list.ItemTemplate = new FuncDataTemplate<string>((text, _) => new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }, true);
        AutomationProperties.SetName(list, setting.Title);
        bool quiet = false;
        string said = "";
        void Mark() {
            var names = Enumerable.Range(0, setting.Choices.Length).Select(name).ToArray();
            string sign = string.Join("\n", names);
            quiet = true;
            try {
                if (sign != said) { said = sign; list.ItemsSource = names; }
                int now = setting.Get();
                if (list.SelectedIndex != now) list.SelectedIndex = now;
                ToolTip.SetTip(list, now >= 0 && now < names.Length ? names[now] : null);
            } finally { quiet = false; }
        }
        list.SelectionChanged += (_, _) => { if (!quiet && list.SelectedIndex >= 0 && list.SelectedIndex != setting.Get()) Choose(setting, list.SelectedIndex); };
        Mark();
        on.Updates.Add(Mark);
        return list;
    }

    // [See the explanation ›]: to the setting's card, and [‹ Back to all settings] at the top until another chapter is chosen.
    void Explain(Section group, Setting setting, Control row) {
        ((Button)backBar.Child!).Content = BackWords.Now;
        backTo = setting.Id;
        backRow = row;
        backDelta = row.TranslatePoint(default, page.Cards) is { } at ? at.Y + page.Cards.Margin.Top - scroller.Offset.Y : double.NaN;
        Go(group.Id, setting.Id);
        backBar.IsVisible = true;
        if (FindCard(page.Cards, setting.Id) is { } card) ScrollToCard(card);
    }

    // Back to the overview as it was left: the row that was opened where it stood, and pale for a moment.
    void Back() {
        if (!backBar.IsVisible) return;
        backBar.IsVisible = false;
        if (returnSearch is { } saved) {
            returnSearch = null;
            find.Text = saved.Query;
            typed = Finding.Of(saved.Query)?.Letters ?? "";
            Search();
            findFromId = saved.From;
            findOffset = saved.FromOffset;
            FillAll();
            UpdateLayout();
            scroller.Offset = new Vector(0, saved.Offset);
            GoFind();
            return;
        }
        var allSec = FindSection("all");
        if (allSec == null) return;
        RefreshTree(allSec.Id);
        Show(allSec, toTop: false, keep: true);
        FillAll();
        UpdateLayout();
        string? opened = backTo;
        Control? before = backRow;
        backTo = null;
        backRow = null;
        if (opened != null && MainScreenIds.Contains(opened) && openFolds.Add(MainFoldId)) { Update(); UpdateLayout(); }
        Control? row = before != null && page.Cards.IsVisualAncestorOf(before) ? before : opened != null ? overviewRows.GetValueOrDefault(opened) : null;
        if (opened == null || row == null || !row.IsVisible || row.TranslatePoint(default, page.Cards) is not { } at) return;
        scroller.Offset = new Vector(0, Math.Max(0, at.Y + page.Cards.Margin.Top - (double.IsNaN(backDelta) ? 12 : backDelta)));
        if (row.Tag is Border shine) {
            shine.Opacity = 0.14;
            DispatcherTimer.RunOnce(() => shine.Opacity = 0, TimeSpan.FromMilliseconds(1100));
        }
    }

    // The version in use, then what each version brought, newest first.
    void News(Page on) {
        on.Waiting.Enqueue(() => {
            var box = Box(false);
            var number = Accent(GuideTexts.VersionLine.Format(AppInfo.Version), 22);
            number.FontWeight = FontWeight.Bold;
            Control versionRow = number;
            if (AppEdition.IsPersonal) {
                var badge = new Border {
                    CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center,
                    Child = Accent(AppEdition.PersonalBadge.Now, 12.5),
                };
                AlbumPlayer.App.Making.MakingParts.Paint(badge, Border.BorderBrushProperty, "Accent");
                versionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 3, 0, 12), Children = { number, badge } };
            } else number.Margin = new Thickness(0, 3, 0, 12);
            box.Child = new StackPanel { Children = { Words(T("지금 쓰고 있는 버전", "The version you're using now"), 13, true), versionRow,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = {
                    Press(GuideTexts.NewsSee.Now, () => NewsWindow.Open(this)),
                    Press(GuideTexts.LicensesOpen.Now, () => LicensesWindow.Open(this)) } } } };
            on.Cards.Children.Add(box);
        });
        if (AppEdition.IsPersonal) {
            on.Waiting.Enqueue(() => {
                var box = Box(true);
                var body = Words(AppEdition.PersonalCardBody.Now, 13.5, true);
                body.Margin = new Thickness(0, 6, 0, 0);
                var stack = new StackPanel { Children = { Heading(AppEdition.PersonalCardTitle.Now), body } };
                box.Child = stack;
                on.Cards.Children.Add(box);
            });
        }
        on.Waiting.Enqueue(() => on.Cards.Children.Add(NewsPage.Current(this)));
        on.Waiting.Enqueue(() => {
            var box = Box(false);
            var body = Words(GuideTexts.MuDawnAboutBody.Now, 14);
            body.LineHeight = 22;
            body.Margin = new Thickness(0, 8, 0, 12);
            var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
            var gh = Press(GuideTexts.MuDawnAboutGithub.Now, () => _ = AlbumPlayer.Windows.Feedback.Open("https://github.com/MuDawnLab/AlbumPlayer"));
            gh.Margin = new Thickness(0, 0, 8, 4);
            var formulas = Press(GuideTexts.MuDawnAboutFormulas.Now, () => Go("math", null));
            formulas.Margin = new Thickness(0, 0, 0, 4);
            buttons.Children.Add(gh);
            buttons.Children.Add(formulas);
            box.Child = new StackPanel { Children = { Heading(GuideTexts.MuDawnAboutTitle.Now), body, buttons } };
            on.Cards.Children.Add(box);
        });
        foreach (var news in GuideTexts.AllNews) on.Waiting.Enqueue(() => {
            var box = Box(false);
            box.Child = NewsPage.History(news);
            on.Cards.Children.Add(box);
        });
    }

    // ----- the window's keys -----

    void KeyFirst(object? sender, KeyEventArgs e) {
        if (waitingFor != null) { TakeKey(e); return; }
        // Alt+← goes back to the overview, as the mouse's back button does.
        if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt && backBar.IsVisible) { e.Handled = true; Back(); return; }
        // Ctrl+F: to the box that finds a setting, from anywhere in the window.
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; GoFind(); return; }
        // Esc in that box empties it and the chapter from before comes back, and the box lets go of the keys; in the box empty and
        // nothing found showing, Esc closes the window, as anywhere.
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None && ReferenceEquals(e.Source, find)) { e.Handled = true; Close(); return; }
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && ReferenceEquals(e.Source, find)) {
            e.Handled = true;
            if (finding == null && (find.Text ?? "").Length == 0) { if (!swallow) Close(); return; }
            swallow = true;
            EndFind(back: true);
            Focus();
            return;
        }
        // Text being typed keeps its keys, and an open list its Esc.
        if (e.Source is TextBox or ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
        // Esc held after it cancelled something: the repeats don't close the window.
        if (e.Key == Key.Escape && swallow) { e.Handled = true; return; }
        if (e.Key == Key.Escape && clashFor != null) { clashFor = null; swallow = true; Update(); e.Handled = true; return; }
        // Esc while cards found show (the focus on one of them): the search goes, not the window.
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && finding != null) { e.Handled = true; swallow = true; EndFind(back: true); return; }
        if (e.Key is Key.Escape or Key.F1 && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; Close(); }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Source is TextBox) return;
        base.OnKeyDown(e);
    }

    /// <summary>Equal columns, the tiles of a row equally tall. Fewer columns where a tile would get too narrow for its words.</summary>
    // A row's words with its button beside them, on the right; where that would leave the words less than about 220 wide
    // (large text, a narrow window), the button goes under them instead, on the left.
    sealed class BesideOrUnder : Panel {
        const double Gap = 10, LeastWords = 220;
        bool under;

        protected override Size MeasureOverride(Size space) {
            if (Children.Count < 2) return default;
            Control words = Children[0], button = Children[1];
            button.Measure(Size.Infinity);
            double all = space.Width;
            under = !double.IsInfinity(all) && all - button.DesiredSize.Width - Gap < LeastWords;
            if (under) {
                words.Measure(new Size(all, double.PositiveInfinity));
                button.Measure(new Size(all, double.PositiveInfinity));
                return new Size(Math.Max(words.DesiredSize.Width, button.DesiredSize.Width), words.DesiredSize.Height + Gap * 0.6 + button.DesiredSize.Height);
            }
            words.Measure(new Size(double.IsInfinity(all) ? all : all - button.DesiredSize.Width - Gap, double.PositiveInfinity));
            return new Size(words.DesiredSize.Width + Gap + button.DesiredSize.Width, Math.Max(words.DesiredSize.Height, button.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size space) {
            if (Children.Count < 2) return space;
            Control words = Children[0], button = Children[1];
            if (under) {
                words.Arrange(new Rect(0, 0, space.Width, words.DesiredSize.Height));
                double top = words.DesiredSize.Height + Gap * 0.6;
                button.Arrange(new Rect(0, top, Math.Min(space.Width, button.DesiredSize.Width), button.DesiredSize.Height));
            } else {
                double side = button.DesiredSize.Width;
                words.Arrange(new Rect(0, 0, Math.Max(0, space.Width - side - Gap), space.Height));
                button.Arrange(new Rect(space.Width - side, 0, side, button.DesiredSize.Height));
            }
            return space;
        }
    }

    sealed class EvenGrid : Panel {
        const double Gap = 8, Least = 124;
        public int Columns { get; init; } = 2;
        int columns = 1;
        double width;

        protected override Size MeasureOverride(Size space) {
            double all = double.IsInfinity(space.Width) ? Columns * 200 : space.Width;
            columns = Math.Clamp((int)((all + Gap) / (Least + Gap)), 1, Columns);
            // (Four that would go three and one go two and two.)
            if (Columns == 4 && columns == 3) columns = 2;
            width = (all - Gap * (columns - 1)) / columns;
            foreach (var child in Children) child.Measure(new Size(width, double.PositiveInfinity));
            double height = 0;
            for (int i = 0; i < Children.Count; i += columns) height += RowHeight(i) + (i > 0 ? Gap : 0);
            return new Size(all, height);
        }

        double RowHeight(int first) {
            double tall = 0;
            for (int i = first; i < Math.Min(first + columns, Children.Count); i++) tall = Math.Max(tall, Children[i].DesiredSize.Height);
            return tall;
        }

        protected override Size ArrangeOverride(Size space) {
            double top = 0;
            for (int i = 0; i < Children.Count; i += columns) {
                double tall = RowHeight(i);
                for (int c = 0; c < columns && i + c < Children.Count; c++) Children[i + c].Arrange(new Rect(c * (width + Gap), top, width, tall));
                top += tall + Gap;
            }
            return space;
        }
    }
}
