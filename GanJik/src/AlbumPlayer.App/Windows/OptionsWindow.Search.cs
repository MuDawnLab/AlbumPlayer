using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// Finding a setting: a box at the top of the list of chapters, in the list's own column. What is typed is looked for
// in the words of every chapter (the titles, the explanations, the choices' names and the keys) and only the cards
// that have it show at the right, under the names of their chapters, the letters found in color. A card found is the
// card itself: what is chosen on it is saved and applied as on its page. Only the words are looked in, and only the
// cards found are made, a few at once and the rest between the screen's own work, as on a page. Ctrl+F goes to the
// box; Esc empties it and the chapter from before comes back. Not looked in: the overview of all settings (the same
// settings again) and the versions' news.
public sealed partial class OptionsWindow {
    /// <summary>A part of a chapter that draws itself, with the words it is found by.</summary>
    sealed class Part(Func<Page, Control> make, Func<string[]> words) {
        public readonly Func<Page, Control> Make = make;
        public readonly Func<string[]> Words = words;
    }

    /// <summary>A viewer key's row of [Change shortcuts], found.</summary>
    sealed record KeyFound(CommandDef Command);

    readonly TextBox find = new() { Classes = { "plain" }, FontSize = 13.5, MinHeight = 36, Margin = new Thickness(12, 12, 12, 0) };
    static readonly LocalText SearchBack = new("‹  검색 결과로", "‹  Back to search results");
    (string Query, double Offset, string? From, double FromOffset)? returnSearch;
    TextPresenter? findPresenter;
    readonly DispatcherTimer findTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    // The letters looked for last, and what shows them (null: no search shows).
    string typed = "";
    Finding? finding;
    Page? foundPage;
    // The chapter, and how far down it was, when the search began.
    string? findFromId;
    double findOffset;
    /// <summary>While a card found is made: the letters to color.</summary>
    static Finding? marking;

    Control FindBox() {
        Tx.Follow(find, b => { b.PlaceholderText = GuideTexts.FindHint.Now; AutomationProperties.SetName(b, GuideTexts.FindName.Now); });
        find.TextChanged += (_, _) => Typed();
        // (A Korean letter still being put together is not in the text yet: it is looked for as it is typed.)
        find.TemplateApplied += (_, e) => {
            findPresenter = e.NameScope.Find<TextPresenter>("PART_TextPresenter");
            if (findPresenter != null) findPresenter.PropertyChanged += (_, change) => { if (change.Property == TextPresenter.PreeditTextProperty) Typed(); };
        };
        findTimer.Tick += (_, _) => Search();
        DockPanel.SetDock(find, Dock.Top);
        return find;
    }

    // What is in the box, with the letter still being put together where the cursor is.
    string FindWords() {
        string text = find.Text ?? "", being = findPresenter?.PreeditText ?? "";
        return being.Length == 0 ? text : text.Insert(Math.Clamp(find.CaretIndex, 0, text.Length), being);
    }

    void Typed() {
        string now = Finding.Of(FindWords())?.Letters ?? "";
        if (now == typed) return;
        typed = now;
        findTimer.Stop();
        // (Emptied: back at once. Else after a moment, so that fast typing doesn't make the cards of every letter on the way.)
        if (now.Length == 0) Search(); else findTimer.Start();
    }

    void Search() {
        findTimer.Stop();
        var now = Finding.Of(FindWords());
        if (now == null) { EndFind(back: true); return; }
        bool began = finding == null;
        if (began) {
            findFromId = currentSection?.Id;
            findOffset = scroller.Offset.Y;
            backBar.IsVisible = false;
            rebuilding = true;
            contents.SelectedIndex = -1;
            rebuilding = false;
        }
        finding = now;
        ShowFound(now, toTop: true);
        // (The monitors' cards are there once their speakers have been read: asked for once a search begins.)
        if (began) AskSpeakers();
    }

    /// <summary>Ctrl+F: to the box, what is in it chosen.</summary>
    void GoFind() {
        find.Focus();
        find.SelectAll();
    }

    // Esc, or the box emptied: the search goes. back: to the chapter it began from, as far down as it was.
    void EndFind(bool back) {
        findTimer.Stop();
        typed = "";
        if ((find.Text ?? "").Length > 0) find.Text = "";
        if (finding == null) return;
        finding = null;
        if (foundPage != null) { foundPage.Waiting.Clear(); host.Children.Remove(foundPage.Cards); foundPage = null; }
        if (!back) return;
        var target = ResolveLeaf(FindSection(findFromId) ?? sections[0]);
        if (target.ParentId is { } pid) expanded.Add(pid);
        RefreshTree(target.Id);
        Show(target, toTop: false);
        FillAll();
        UpdateLayout();
        scroller.Offset = new Vector(0, findOffset);
    }

    // The cards found, made a few at once as on a page: under each chapter's name, its cards in their order.
    void ShowFound(Finding f, bool toTop) {
        StopKeys();
        double offset = scroller.Offset.Y;
        if (foundPage != null) { foundPage.Waiting.Clear(); host.Children.Remove(foundPage.Cards); }
        var on = foundPage = new Page();
        var found = Found(f);
        void Make(Action make) => on.Waiting.Enqueue(() => {
            marking = f;
            try { make(); } finally { marking = null; }
        });
        on.Cards.Children.Add(Words(T("검색 결과", "Search results"), 20, bold: true));
        Section? group = null;
        for (int i = 0; i < found.Count; i++) {
            var (section, item) = found[i];
            if (item is Setting match) {
                group = null;
                Make(() => {
                    var card = DrawSetting(match, on);
                    var link = Press(DisplayPath(section) + "  ›", () => {
                        var saved = (FindWords(), scroller.Offset.Y, findFromId, findOffset);
                        Go(section.Id, match.Id);
                        returnSearch = saved;
                        ((Button)backBar.Child!).Content = SearchBack.Now;
                        backBar.IsVisible = true;
                        if (FindCard(page.Cards, match.Id) is { } target) ScrollToCard(target);
                    });
                    link.Classes.Remove("plain");
                    link.Classes.Add("flat");
                    link.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                    link.Padding = new Thickness(0, 3, 4, 6);
                    link.FontSize = 13;
                    ((StackPanel)card.Child!).Children.Insert(0, link);
                    on.Cards.Children.Add(card);
                });
                continue;
            }
            if (!ReferenceEquals(section, group)) {
                group = section;
                bool first = i == 0;
                Make(() => on.Cards.Children.Add(ChapterLine(DisplayPath(section), first)));
            }
            if (item is KeyFound) {
                // The keys found, in one card as on their page.
                var keys = new List<CommandDef>();
                for (; i < found.Count && found[i].Item is KeyFound key && ReferenceEquals(found[i].Section, section); i++) keys.Add(key.Command);
                i--;
                Make(() => on.Cards.Children.Add(KeysFound(keys, on)));
                continue;
            }
            Make(() => on.Cards.Children.Add(item switch {
                Card card => Draw(card, on),
                Part part => part.Make(on),
                _ => DrawSetting((Setting)item, on),
            }));
        }
        // (A setting that is hidden until another is chosen counts only with the one above it, which is shown with it.)
        if (!found.Any(x => x.Item is not Setting setting || setting.Shown == null || setting.Shown())) {
            var none = Words(GuideTexts.FindNothing.Now, 15, subtle: true);
            none.Margin = new Thickness(2, 4, 0, 0);
            on.Cards.Children.Add(none);
        }
        page = on;
        host.Children.Add(on.Cards);
        foreach (var child in host.Children) child.IsVisible = ReferenceEquals(child, on.Cards);
        Take(on, 4);
        Update();
        scroller.Offset = toTop ? default : new Vector(0, offset);
        Fill();
    }

    // The name of a chapter above its cards found.
    static TextBlock ChapterLine(string name, bool first) {
        var line = Words("", 13, subtle: true, bold: true);
        Put(line, TextRules.KeepWords(name), marking);
        line.Margin = new Thickness(2, first ? 8 : 10, 0, 8);
        return line;
    }

    // Every card with the words, chapter by chapter in the list's order. A setting hidden until another is chosen comes with that one.
    List<(Section Section, object Item)> Found(Finding f) {
        var found = new List<(Section, object)>();
        var map = Keys();
        bool Has(IEnumerable<string?> words) => words.Any(f.In);
        foreach (var section in LeafSections()) {
            if (section.Id is "all" or "news") continue;
            var mine = new List<object>();
            bool sectionMatches = f.In(DisplayPath(section)) || f.In(TreeLabel(section));
            void Take(object item) { if (!mine.Contains(item)) mine.Add(item); }
            void TakeSetting(Setting setting, bool forceMatch) {
                if (!forceMatch && !Has(WordsOf(setting))) return;
                if (setting.Shown is { } shown && !shown() && setting.Under is { } under && LeafSections().SelectMany(SettingsOf).FirstOrDefault(s => s.Id == under) is { } above) Take(above);
                Take(setting);
            }
            void Scan(IEnumerable<object> items, bool forceMatch) {
                foreach (object item in items) {
                    switch (item) {
                        case Card card when forceMatch || Has(WordsOf(card)): Take(card); break;
                        case Setting setting: TakeSetting(setting, forceMatch); break;
                        case Speakers many: foreach (var setting in many.Settings) TakeSetting(setting, forceMatch); break;
                        case Part part when forceMatch || Has(part.Words()): Take(part); break;
                        case FoldGroup fold: Scan(fold.Items, forceMatch || f.In(fold.Title)); break;
                    }
                }
            }
            Scan(section.Items, sectionMatches);
            if (section.Id == "advanced") {
                var intro = KeysIntro();
                if (sectionMatches || Has(WordsOf(intro))) Take(intro);
                foreach (var command in Commands.Viewer)
                    if (SkipSlots.Exists(command, AppState.Settings) && (sectionMatches || Has(KeyWords(command, map)))) Take(new KeyFound(command));
            }
            foreach (object item in mine) found.Add((section, item));
        }
        // Place directly matching controls above explanations mentioning them.
        return found.OrderByDescending(pair => pair.Item2 is Setting s && (s.Shown == null || s.Shown()) && f.In(s.Title)).ToList();
    }

    static IEnumerable<string> WordsOf(Card card) =>
        new[] { card.Title }.Concat(card.Lines).Concat(card.Steps).Concat(card.Example).Concat(card.Tips)
            .Concat(card.Keys.SelectMany(k => k.Keys.Select(KeyWord).Prepend(k.What))).Concat(card.Buttons.Select(b => b.Label)).Select(Plain);

    static IEnumerable<string> WordsOf(Setting setting) {
        var words = new[] { setting.Title, setting.Gist ?? "" }.Concat(setting.Lines).Concat(setting.Tips).Concat(setting.ExtraSearch)
            .Concat(setting.Choices.SelectMany((c, i) => new[] { c.Title, c.Detail, setting.TitleOf?.Invoke(i) ?? "" }));
        // Include MayLag marks so searching "렉" or "느려" finds settings that may be why if it lags (without matching "렉 없음").
        IEnumerable<string> mayLags;
        if (setting.LagPerChoice) {
            mayLags = Enumerable.Range(0, setting.Choices.Length).Select(i => setting.LagAt(i))
                .Where(l => l.Kind == LagKind.MayLag).Select(l => l.WordsWith(setting.Heavier));
        } else {
            var direct = setting.LagAt(0).Kind == LagKind.MayLag ? [setting.LagAt(0).WordsWith(setting.Heavier)] : Array.Empty<string>();
            var heavy = setting.Of.Select(d => d switch {
                NumberSetting { Lag.Kind: LagKind.MayLag } n => n.Lag.WordsWith(n.Heavier),
                DecimalSetting { Lag.Kind: LagKind.MayLag } dec => dec.Lag.WordsWith(dec.Heavier),
                _ => null,
            }).Where(s => s != null).Select(s => s!);
            mayLags = direct.Concat(heavy).Distinct();
        }
        return words.Concat(mayLags).Select(Plain);
    }

    // A job of the viewer by its name and its keys (the first ones, the ones in force, the extra ones).
    static IEnumerable<string> KeyWords(CommandDef command, KeyMap map) {
        yield return SkipSlots.NameOf(command, AppState.Settings);
        yield return KeyNames.Label(map.ChordOf(command));
        yield return KeyNames.Label(map.SecondOf(command));
        yield return KeyNames.Label(command.Default);
        foreach (var chord in command.Also) yield return KeyNames.Label(chord);
    }

    // "Ctrl+" before a key is the key Ctrl.
    static string KeyWord(string key) => key.EndsWith('+') && key.Length > 1 ? key[..^1] : key;

    // The words as they are read: a button's [[name]] and a {{key}} are their names.
    static string Plain(string? text) => (text ?? "").Replace("[[", "", StringComparison.Ordinal).Replace("]]", "", StringComparison.Ordinal)
        .Replace("{{", "", StringComparison.Ordinal).Replace("}}", "", StringComparison.Ordinal);

    // The viewer keys found, in a card as on [Change shortcuts]: each row changes its key there.
    Border KeysFound(List<CommandDef> keys, Page on) {
        var box = Box(true);
        box.Tag = KeysCard;
        var rows = new StackPanel { Children = { Heading(T("뷰어창 키", "Viewer keys")) } };
        for (int i = 0; i < keys.Count; i++) rows.Children.Add(KeyRow(keys[i], on, last: i == keys.Count - 1));
        rows.Children.Add(SavedLine(KeysCard, on));
        box.Child = rows;
        return box;
    }

    // ----- the letters found, in color -----

    /// <summary>
    /// Words put in a block of a card: with the letters found in color while the card was made for a search (mark), else as they are.
    /// The words are given with their letters kept together already. A block that has had colored letters keeps its words in pieces
    /// from then on, so that its words and its pieces never stand side by side.
    /// </summary>
    static void Put(TextBlock block, string kept, Finding? mark) {
        var places = mark?.Where(kept);
        var inlines = block.Inlines!;
        if (places is not { Count: > 0 } && inlines.Count == 0) {
            if (block.Text != kept) block.Text = kept;
            return;
        }
        block.Text = null;
        inlines.Clear();
        AddFound(inlines, kept, places ?? [], block);
    }

    // The words in pieces, the found ones colored and a little bolder.
    static void AddFound(InlineCollection inlines, string kept, List<(int Start, int Length)> places, TextBlock owner) {
        int at = 0;
        foreach (var (start, length) in places) {
            if (start > at) inlines.Add(new Run(kept[at..start]));
            var run = new Run(kept.Substring(start, length)) { FontWeight = owner.FontWeight > FontWeight.SemiBold ? owner.FontWeight : FontWeight.SemiBold };
            run[!TextElement.ForegroundProperty] = owner.GetResourceObservable("Found").ToBinding();
            inlines.Add(run);
            at = start + length;
        }
        if (at < kept.Length) inlines.Add(new Run(kept[at..]));
    }

    // A block's words, colored where found while a card is made for a search.
    static TextBlock Marked(TextBlock block, string text) {
        if (marking != null) Put(block, TextRules.KeepWords(text), marking);
        return block;
    }
}
