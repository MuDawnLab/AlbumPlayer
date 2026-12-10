using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// Changing the large view's keys (the last chapter), and the skips with their times and keys.
public sealed partial class OptionsWindow {
    CommandDef? waitingFor;                   // the row waiting for a key to be pressed
    bool waitingSecond;                       // … for its second key
    CommandDef? clashFor, clashWith;          // a key that is already used: the row, and the job that has the key
    KeyChord clashKey;
    bool clashSecond;
    string? keyNote;                          // a line under the row waiting for a key (a key that can't be used)
    // [Reset] works both ways: after it, [Undo] brings the keys from just before back. Choosing a key forgets them.
    KeyMap? keysBeforeReset;
    (string Id, KeyChord Key)? keyBeforeReset;

    // The keys in force, made once for all the rows.
    SettingsSnapshot? keysOf;
    KeyMap keysNow = KeyMap.Defaults;
    KeyMap Keys() {
        if (!ReferenceEquals(keysOf, AppState.Settings)) { keysOf = AppState.Settings; keysNow = keysOf.ViewerKeys(); }
        return keysNow;
    }

    const string KeysCard = "keys", OldKeysCard = "oldKeys", OldAppId = "oldApp";
    // Is there anything to say about the old app? Then the chapters have what is about it.
    bool oldApp;

    void OldAppChanged() {
        if (closed) return;
        if (oldApp != OldAppScreens.Any(AppState.Catalog)) Changed(); else Update();
    }
    void OldAppMoved() { if (!closed && AppState.Catalog is { OldAppRunning: true }) Update(); }

    static Control Spaced(Border card) { card.Margin = new Thickness(0, 0, 0, 14); return card; }

    // Bringing things over from the old app: the button, how far it is, and what came.
    Control OldAppCard(Page on) {
        var catalog = AppState.Catalog!;
        var box = Box(true);
        box.Tag = OldAppId;
        var stack = new StackPanel { Spacing = 9, Children = { Heading(OldAppTexts.CardTitle.Now), OldAppParts.Words().Text(OldAppTexts.CardBody, keepWords: true) } };
        var state = OldAppParts.Words(13.5, bold: true);
        var came = OldAppParts.Came(catalog, title: false);
        var note = OldAppParts.Words(13, subtle: true);
        var bring = new Button { Classes = { "plain", "primary" } };
        var stop = new Button { Classes = { "plain" }, Content = OldAppTexts.Stop.Now };
        var guide = new Button { Classes = { "plain" }, Content = OldAppTexts.GuideAgain.Now };
        bring.Click += (_, _) => OldAppScreens.Begin(catalog);
        stop.Click += (_, _) => OldAppScreens.Stop(catalog);
        guide.Click += (_, _) => OldAppWindow.Open(catalog, this);
        stack.Children.AddRange([state, came, note, new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { bring, stop, guide } }]);
        box.Child = stack;
        void Show() {
            bool runs = catalog.OldAppRunning;
            var job = runs ? OldAppScreens.JobOf(catalog) : null;
            state.Text = TextRules.KeepWords(runs ? OldAppTexts.CardRuns.Now + (job?.Detail is { Length: > 0 } far ? "\n" + far : "") : OldAppTexts.CardStopped.Now);
            state.IsVisible = runs || catalog.OldAppStopped;
            came.IsVisible = catalog.OldAppRan && !runs;
            note.Text = TextRules.KeepWords((catalog.OldAppWaits ? OldAppTexts.CardWaits.Now + " " : "") + (catalog.OldAppThere ? OldAppTexts.CardAgain.Now : ""));
            note.IsVisible = catalog.OldAppRan && !runs && !catalog.OldAppStopped && note.Text.Length > 0;
            bring.IsVisible = catalog.OldAppCan && !runs;
            string label = (catalog.OldAppStopped ? OldAppTexts.GoOn : catalog.OldAppRan ? OldAppTexts.Again : OldAppTexts.Bring).Now;
            if (!Equals(bring.Content, label)) bring.Content = label;
            stop.IsVisible = runs;
        }
        Show();
        on.Updates.Add(Show);
        return box;
    }

    void StopKeys() { waitingFor = null; clashFor = null; keyNote = null; }

    void Wait(CommandDef command, bool second) {
        bool stop = waitingFor == command && waitingSecond == second;
        // The key to come is for the command, not for a number box the cursor may still be in. (Leaving the box may
        // change a setting, so this comes first.)
        FocusManager?.Focus(null);
        StopKeys();
        waitingFor = stop ? null : command;
        waitingSecond = second;
        keysBeforeReset = null;
        keyBeforeReset = null;
        Update();
    }

    // The very next key, with whatever Shift, Ctrl and Alt go with it, as it was pressed.
    void TakeKey(KeyEventArgs e) {
        e.Handled = true;
        var command = waitingFor!;
        var code = KeyCodes.From(e.PhysicalKey);
        if (code == KeyCode.None) return;   // Shift, Ctrl or Alt alone: the key that goes with it is still to come
        if (code == KeyCode.Escape) { StopKeys(); swallow = true; Update(); return; }
        var chord = new KeyChord(code, KeyCodes.From(e.KeyModifiers));
        if (!Commands.CanUse(chord)) {
            string label = KeyNames.Label(chord);
            if (Commands.IsUndo(chord)) {
                keyNote = L.PF("{0} 키는 언제나 되돌리기에 쓰여서 고를 수 없어요. 다른 키를 눌러 주세요.", "{0} always undoes, so it can't be used. Press another key.", label);
                Update();
                return;
            }
            if (Commands.IsWindowsOwn(chord)) {
                keyNote = L.PF("{0} 키는 Windows가 쓰는 키라 고를 수 없어요. 다른 키를 눌러 주세요.", "{0} is used by Windows itself, so it can't be used. Press another key.", label);
                Update();
                return;
            }
            string fixedTarget = code == KeyCode.F1 ? T("설정 및 설명", "Settings & Guide") : T("전체 화면", "the full screen");
            keyNote = L.PF("{0} 키는 언제나 {1}에 쓰여서 고를 수 없어요. 다른 키를 눌러 주세요.",
                "{0} always opens {1}, so it can't be used. Press another key.", label, fixedTarget);
            Update();
            return;
        }
        bool second = waitingSecond;
        var map = AppState.Settings.ViewerKeys();
        // A key that another job can't give up (it would be left with none): say so and wait for another.
        if (map.UsedBy(chord, command) is { } owner && map.ChordOf(owner) == chord && (second || map.ChordOf(command).IsNone)) {
            keyNote = Texts.ShortcutUsed.Format(KeyNames.Label(chord), SkipSlots.NameOf(owner, AppState.Settings));
            Update();
            return;
        }
        StopKeys();
        Give(command, chord, second);
    }

    // Gives a job a key, or first asks when another job uses it (also when a row goes back to its first key).
    void Give(CommandDef command, KeyChord chord, bool second) {
        var map = AppState.Settings.ViewerKeys();
        if (chord == map.ChordOf(command) || second && chord == map.SecondOf(command)) { Update(); return; }
        if (map.UsedBy(chord, command) is { } other) {
            (clashFor, clashWith, clashKey, clashSecond) = (command, other, chord, second);
            Update();
            return;
        }
        ChangeKeys(second ? map.WithSecond(command, chord) : map.With(command, chord));
    }

    void ChangeKeys(KeyMap map) {
        NoteSaved(KeysCard);
        AppState.ChangeKeys(map);
        Update();
    }

    // Two keys change places, or a second key goes from one job to another: all at once, since two jobs on one key
    // in between would not be taken.
    void TakeOver() {
        var map = AppState.Settings.ViewerKeys();
        var (command, other, key) = (clashFor!, clashWith!, clashKey);
        var mine = map.ChordOf(command);
        bool extra = map.ChordOf(other) != key;
        var next = new Dictionary<string, KeyChord>(map.Changed);
        void Put(CommandDef c, KeyChord k) { if (k == c.Default || k.IsNone) next.Remove(c.Id); else next[c.Id] = k; }
        if (map.SecondOf(other) == key) next.Remove(other.Id + KeyMap.SecondMark);
        if (clashSecond) next[command.Id + KeyMap.SecondMark] = key;
        else {
            if (!extra) Put(other, mine);
            Put(command, key);
        }
        StopKeys();
        ChangeKeys(new KeyMap(Commands.Viewer, next));
    }

    // What [Change shortcuts] says first (a search looks in it too).
    static Card KeysIntro() => new() {
            Title = T("뷰어창 단축키 바꾸기", "Change the viewer's shortcuts"),
            Lines = [
                T("뷰어창에서 쓰는 단축키를 원하는 키로 바꿀 수 있어요. 손에 익은 다른 프로그램의 키와 맞추고 싶을 때 써 보세요.",
                  "You can change the keys used in the viewer to the keys you like. Use it when you want them to match another program your hands are used to."),
                T("이 창의 설명과 단축키 모아 보기에는 언제나 처음 정해진 키로 적혀 있어요. 여기서 키를 바꿨다면 거기 적힌 키 대신 바꾼 키를 눌러 주세요.",
                  "The explanations in this window and All shortcuts always show the keys Album Player started with. If you change a key here, press your new key instead of the one written there."),
                T("오른쪽의 키를 누른 다음, 쓰고 싶은 키를 키보드에서 누르면 돼요. [[+]]를 누르면 같은 일에 키를 하나 더 쓸 수 있고, [[×]]를 누르면 그 키를 빼요.",
                  "Click a key on the right, then press the key you want to use. [[+]] adds one more key for the same job, and [[×]] takes it off.")],
            Tips = [
                T("바꾼 키는 바로 적용돼요. 이미 열려 있는 뷰어창에도요.", "A change applies right away, also to viewers that are already open."),
                T("{{Esc}}(닫기), {{F1}}(설정 및 설명), {{F11}}(전체 화면)은 바꿀 수 없어요. 어떻게 바꿔도 돌아갈 길이 남아 있게요. {{Ctrl}}+{{Z}}(되돌리기)도 다른 일에 줄 수 없어요.",
                  "{{Esc}} (close), {{F1}} (Settings & Guide) and {{F11}} (full screen) can't be changed, so you can always find your way back. {{Ctrl}}+{{Z}} (undo) can't be given to another job either."),
                T("누른 그대로 단축키가 돼요. 키 하나만 눌러도 되고, Ctrl·Alt·Shift와 함께 눌러도 돼요. 처음에 Ctrl이나 Shift가 붙어 있던 키도 키 하나로 바꿀 수 있어요.",
                  "The keys are taken as you press them: one key alone, or together with Ctrl, Alt or Shift. A key that starts with Ctrl or Shift can become a single key too."),
                T("헷갈리면 맨 아래 [[모두 원래대로]]를 누르세요. 처음 정해진 키로 한 번에 돌아가요.",
                  "If you get mixed up, [[Put all keys back]] at the bottom brings back the keys Album Player started with.")],
        };

    void Advanced(Page on) {
        on.Waiting.Enqueue(() => on.Cards.Children.Add(Draw(KeysIntro())));
        if (oldApp)
            on.Waiting.Enqueue(() => {
                var box = Box(true);
                box.Tag = OldKeysCard;
                box.Child = new StackPanel { Children = { SetHere(), new OldKeysPart(() => { StopKeys(); keysBeforeReset = null; keyBeforeReset = null; }) } };
                on.Cards.Children.Add(box);
            });
        on.Waiting.Enqueue(() => {
            var list = Box(true);
            list.Tag = KeysCard;
            var rows = new StackPanel { Children = { SetHere(), Heading(T("뷰어창 키", "Viewer keys")) } };
            list.Child = rows;
            on.Cards.Children.Add(list);
            // The rows are many: a few at a time.
            foreach (var part in Commands.Viewer.Chunk(8)) on.Waiting.Enqueue(() => { foreach (var command in part) rows.Children.Add(KeyRow(command, on)); });
            on.Waiting.Enqueue(() => {
                var all = new Button { Classes = { "plain" }, VerticalAlignment = VerticalAlignment.Center };
                var count = Words("", 13, true);
                count.VerticalAlignment = VerticalAlignment.Center;
                bool CanUndo() => keysBeforeReset != null && AppState.Settings.ViewerKeys().Changed.Count == 0;
                all.Click += (_, _) => {
                    StopKeys();
                    keyBeforeReset = null;
                    var now = AppState.Settings.ViewerKeys();
                    if (CanUndo()) { var back = keysBeforeReset!; keysBeforeReset = null; ChangeKeys(back); return; }
                    keysBeforeReset = now;
                    ChangeKeys(KeyMap.Defaults);
                };
                void Show() {
                    int changed = AppState.Settings.ViewerKeys().Changed.Count;
                    bool undo = CanUndo();
                    all.Content = undo ? T("되돌리기", "Undo reset") : T("모두 원래대로", "Put all keys back");
                    ToolTip.SetTip(all, undo ? T("모두 원래대로 누르기 바로 전 키로 돌아가요.", "Brings back the keys from just before [Put all keys back].") : null);
                    all.IsEnabled = changed > 0 || undo;
                    count.Text = changed > 0 ? L.PF("{0}개 바꿨어요", "{0} changed", changed) : T("지금은 모두 처음 키예요", "All keys are the defaults now");
                }
                Show();
                on.Updates.Add(Show);
                rows.Children.Add(new WrapPanel { ItemSpacing = 12, LineSpacing = 6, Margin = new Thickness(0, 16, 0, 0), Children = { all, count } });
                rows.Children.Add(SavedLine(KeysCard, on));
            });
        });
    }

    // A job's name and its keys. The keys are buttons drawn like keyboard keys, with the accent border when changed.
    StackPanel KeyRow(CommandDef command, Page on, bool last = false) {
        var name = Words("", 14);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(0, 0, 12, 0);
        var was = Words("", 12, true);
        var chips = new WrapPanel { ItemSpacing = 5, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center, ItemsAlignment = WrapPanelItemsAlignment.End };
        var under = new StackPanel();
        // (The name is the direct child: the line of the first key sits beneath it, inside the same cell.)
        var both = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, was } };
        var holder = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Tag = command.Id, Children = { new NameAndKeys { Children = { both, chips } }, under } };
        if (!last) holder.Children.Add(new Border { Classes = { "line" }, Height = 1, Margin = new Thickness(0, 6, 0, 0) });
        string before = "\0";
        // (Made for a search: the letters found are colored.)
        var mark = marking;
        void Fill() {
            holder.IsVisible = SkipSlots.Exists(command, AppState.Settings);
            string words = TextRules.KeepWords(SkipSlots.NameOf(command, AppState.Settings));
            Put(name, words, mark);
            var map = Keys();
            var now = map.ChordOf(command);
            var second = map.SecondOf(command);
            bool changed = now != command.Default, waiting = waitingFor == command && !waitingSecond, adding = waitingFor == command && waitingSecond;
            bool undo = keyBeforeReset is { } back && back.Id == command.Id && !changed;
            bool clash = clashFor == command;
            // The extra keys that still do this job, each written once.
            var also = new List<string>();
            foreach (var chord in command.Also)
                if (ReferenceEquals(map.CommandFor(chord), command) && KeyNames.Label(chord) is var label && label != KeyNames.Label(now) && !also.Contains(label)) also.Add(label);
            // Made again only when something is different: a button must not go away under the mouse that presses it.
            string state = $"{now.ToStored()}|{second.ToStored()}|{string.Join(',', also)}|{waiting}{adding}{undo}{clash}|{keyNote}|{clashKey.ToStored()}|{words}";
            if (state == before) return;
            before = state;

            was.IsVisible = changed && !command.Default.IsNone;
            was.Text = T("처음 키: ", "Default: ") + KeyNames.Label(command.Default);
            chips.Children.Clear();
            if (changed && !waiting) {
                // (For a job that has no first key, going back is having none; a second key then becomes its key.)
                var reset = Small(command.Default.IsNone ? SkipTexts.ClearKey.Now : T("원래대로", "Reset"), () => {
                    StopKeys();
                    keysBeforeReset = null;
                    keyBeforeReset = (command.Id, now);
                    if (command.Default.IsNone) {
                        if (!second.IsNone) keyBeforeReset = null;
                        ChangeKeys(AppState.Settings.ViewerKeys().WithSecond(command, KeyChord.None).With(command, second));
                    } else Give(command, command.Default, false);
                });
                if (!command.Default.IsNone) ToolTip.SetTip(reset, T("처음 키로 되돌려요: ", "Back to the first key: ") + KeyNames.Label(command.Default));
                chips.Children.Add(reset);
            }
            if (undo && !waiting) {
                var key = keyBeforeReset!.Value.Key;
                var again = Small(T("되돌리기", "Undo reset"), () => { StopKeys(); keyBeforeReset = null; Give(command, key, false); });
                ToolTip.SetTip(again, T("바로 전 키로 돌아가요: ", "Back to the key from just before: ") + KeyNames.Label(key));
                chips.Children.Add(again);
            }
            chips.Children.Add(KeyButton(command, waiting ? null : now.IsNone ? SkipTexts.NoKey.Now : KeyNames.Label(now), changed || waiting, false));
            foreach (string label in also) chips.Children.Add(new Border { Classes = { "guidekey" }, VerticalAlignment = VerticalAlignment.Center, Child = ChipWords(label, 12) });
            if (!second.IsNone) {
                var off = Small("×", () => { StopKeys(); ChangeKeys(AppState.Settings.ViewerKeys().WithSecond(command, KeyChord.None)); });
                ToolTip.SetTip(off, Texts.ShortcutTakeOff.Now);
                chips.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { KeyButton(command, adding ? null : KeyNames.Label(second), true, true), off } });   // never a lone × on the next line
            } else if (adding) chips.Children.Add(KeyButton(command, null, true, true));
            else if (!now.IsNone) {
                var more = Small("+", () => Wait(command, true));
                ToolTip.SetTip(more, Texts.ShortcutAdd.Now);
                chips.Children.Add(more);
            }
            under.Children.Clear();
            if (waiting || adding) {
                var line = Words(keyNote ?? T("쓰고 싶은 키를 눌러 주세요. Esc를 누르면 취소돼요.", "Press the key you want to use. Esc cancels."), 13, keyNote == null);
                if (keyNote != null) line.Classes.Add("amber");
                line.Margin = new Thickness(0, 6, 0, 0);
                under.Children.Add(line);
            }
            if (clash) under.Children.Add(ClashBox(map));
        }
        Fill();
        on.Updates.Add(Fill);
        return holder;
    }

    // The key is used by another job: swap the two, or keep things as they were.
    Border ClashBox(KeyMap map) {
        var other = clashWith!;
        string key = KeyNames.Label(clashKey), theirName = SkipSlots.NameOf(other, AppState.Settings), mine = KeyNames.Label(map.ChordOf(clashFor!));
        var theirs = map.ChordOf(other);
        bool extra = theirs != clashKey;
        var text = Words(extra
            ? L.PF("{0} 키는 지금 ‘{1}’에도 쓰고 있어요. 이쪽으로 가져올까요? ‘{1}’에는 {2} 키가 그대로 남아요.",
                "{0} also works for “{1}” now. Use it here instead? “{1}” keeps {2}.", key, theirName, KeyNames.Label(theirs))
            : L.PF("{0} 키는 지금 ‘{1}’에 쓰고 있어요. 서로 맞바꿀까요? 맞바꾸면 ‘{1}’에는 {2} 키가 들어가요.",
                "{0} is already used for “{1}”. Swap them? Then “{1}” moves to {2}.", key, theirName, mine), 13);
        var swap = Press(extra ? T("가져오기", "Use it here") : T("맞바꾸기", "Swap them"), TakeOver);
        swap.Classes.Add("chosen");
        var cancel = Press(T("취소", "Cancel"), () => { clashFor = null; Update(); });
        return new Border { Classes = { "asks" }, Margin = new Thickness(0, 8, 0, 4),
            Child = new StackPanel { Children = { text, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { swap, cancel } } } } };
    }

    Button KeyButton(CommandDef command, string? label, bool accent, bool second) {
        var words = Words(label ?? T("키를 눌러 주세요…", "Press a key…"), 13, bold: true);
        words.TextWrapping = TextWrapping.NoWrap;
        words.HorizontalAlignment = HorizontalAlignment.Center;
        var chip = new Button { Classes = { "choice", "key" }, MinWidth = second ? 48 : 96, Content = words, Focusable = false };
        if (accent) { chip.Classes.Add("chosen"); words.Classes.Add("accent"); }
        if (label == null) chip.Classes.Add("waiting");
        AutomationProperties.SetName(chip, SkipSlots.NameOf(command, AppState.Settings) + ": " + label);
        ToolTip.SetTip(chip, label == null ? T("Esc를 누르면 취소돼요", "Press Esc to cancel") : T("누른 다음 새 키를 눌러 주세요", "Click, then press the new key"));
        chip.Click += (_, _) => Wait(command, second);
        return chip;
    }

    static Button Small(string label, Action click) {
        var button = Press(label, click);
        button.FontSize = 12;
        button.Padding = new Thickness(9, 2);
        button.Focusable = false;
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    // ----- the skips -----

    // Each has its own time and its own two keys.
    StackPanel SkipLines(Page on) {
        var stack = new StackPanel();
        for (int i = 0; i < AppSettings.SkipTimes.Count; i++) {
            int slot = i;
            var time = AppSettings.SkipTimes[i];
            var head = Words(L.PF("건너뛰기 {0}", "Skip {0}", i + 1), 14, bold: true);
            head.VerticalAlignment = VerticalAlignment.Center;
            head.MinWidth = 96;
            var number = SettingCards.DecimalBox(time);
            var first = new WrapPanel { ItemSpacing = 10, LineSpacing = 4, Children = { head, number } };
            if (i >= AppSettings.SkipCount.Min) first.Children.Add(Small(SkipTexts.Remove.Now, () => RemoveSkip(slot)));
            var line = new Border { Classes = { "inset" }, Margin = new Thickness(0, 10, 0, 0), Tag = time.Key, Child = new StackPanel { Children = {
                first, KeyRow(Commands.Find(SkipSlots.Ids[i].Back)!, on), KeyRow(Commands.Find(SkipSlots.Ids[i].Forward)!, on, last: true) } } };
            void Show() => line.IsVisible = slot < AppState.Settings.Get(AppSettings.SkipCount);
            Show();
            on.Updates.Add(Show);
            stack.Children.Add(line);
        }
        var add = Press(SkipTexts.Add.Now, () => {
            NoteSaved(AppSettings.SkipCount.Key);
            AppState.Change(AppSettings.SkipCount, AppState.Settings.Get(AppSettings.SkipCount) + 1);
            Update();
        });
        add.Margin = new Thickness(0, 12, 0, 0);
        void Offer() => add.IsVisible = AppState.Settings.Get(AppSettings.SkipCount) < AppSettings.SkipCount.Max;
        Offer();
        on.Updates.Add(Offer);
        stack.Children.Add(add);
        return stack;
    }

    // The ones after it move up by one, with their times and keys.
    void RemoveSkip(int slot) {
        int last = AppState.Settings.Get(AppSettings.SkipCount) - 1;
        if (slot > last) return;
        StopKeys();
        keysBeforeReset = null;
        keyBeforeReset = null;
        NoteSaved(AppSettings.SkipCount.Key);
        var map = AppState.Settings.ViewerKeys();
        var kept = new List<(CommandDef To, KeyChord Key, KeyChord Second)>();
        for (int i = slot; i <= last; i++) {
            var (back, forward) = (Commands.Find(SkipSlots.Ids[i].Back)!, Commands.Find(SkipSlots.Ids[i].Forward)!);
            if (i > slot) {
                kept.Add((Commands.Find(SkipSlots.Ids[i - 1].Back)!, map.ChordOf(back), map.SecondOf(back)));
                kept.Add((Commands.Find(SkipSlots.Ids[i - 1].Forward)!, map.ChordOf(forward), map.SecondOf(forward)));
            }
        }
        for (int i = slot; i <= last; i++)
            foreach (string id in new[] { SkipSlots.Ids[i].Back, SkipSlots.Ids[i].Forward }) map = map.With(Commands.Find(id)!, KeyChord.None).WithSecond(Commands.Find(id)!, KeyChord.None);
        foreach (var (to, key, second) in kept) map = map.With(to, key).WithSecond(to, second);
        for (int i = slot; i < last; i++) AppState.Change(AppSettings.SkipTimes[i], AppState.Settings.Get(AppSettings.SkipTimes[i + 1]));
        AppState.Change(AppSettings.SkipTimes[last], AppSettings.SkipTimes[last].DefaultText);
        AppState.ChangeKeys(map);
        AppState.Change(AppSettings.SkipCount, last);
        Update();
    }

    /// <summary>A command's name and its keys. Side by side while that leaves the name room; otherwise the keys go
    /// under the name, on as many lines as they need.</summary>
    internal sealed class NameAndKeys : Panel {
        const double Room = 120;
        bool under;

        protected override Size MeasureOverride(Size space) {
            var (name, keys) = (Children[0], Children[1]);
            name.Measure(Size.Infinity);
            keys.Measure(Size.Infinity);
            under = space.Width - keys.DesiredSize.Width < Math.Min(name.DesiredSize.Width, Room);
            keys.Measure(new Size(space.Width, double.PositiveInfinity));
            name.Measure(new Size(under ? space.Width : Math.Max(0, space.Width - keys.DesiredSize.Width), double.PositiveInfinity));
            var (n, k) = (name.DesiredSize, keys.DesiredSize);
            return under ? new Size(Math.Max(n.Width, k.Width), n.Height + 4 + k.Height) : new Size(n.Width + k.Width, Math.Max(n.Height, k.Height));
        }

        protected override Size ArrangeOverride(Size space) {
            var (name, keys) = (Children[0], Children[1]);
            var (n, k) = (name.DesiredSize, keys.DesiredSize);
            if (under) {
                name.Arrange(new Rect(0, 0, space.Width, n.Height));
                keys.Arrange(new Rect(0, n.Height + 4, space.Width, k.Height));
            } else {
                name.Arrange(new Rect(0, 0, Math.Max(0, space.Width - k.Width), space.Height));
                keys.Arrange(new Rect(Math.Max(0, space.Width - k.Width), (space.Height - k.Height) / 2, k.Width, k.Height));
            }
            return space;
        }
    }
}
