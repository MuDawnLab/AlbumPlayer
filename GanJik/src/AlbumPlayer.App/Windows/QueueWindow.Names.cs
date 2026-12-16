using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

public sealed partial class QueueWindow {
    internal sealed partial class DraftPage {
        sealed record Choice(AiMatch Row, string Name, bool Unique) {
            internal bool Picked { get; set; } = Unique && Row.Source != null && !Row.Result;
        }
        readonly TextBox pasted = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 78,
            PlaceholderText = P("파일 이름이나 이름의 일부를 한 줄에 하나씩 입력하세요.\n예) 여름 여행 01", "Enter one full or partial filename per line.\nExample: Summer trip 01") };
        readonly TextBlock found = Words();
        readonly ListBox matches = new();
        readonly Button pickMatches = SmallButton();
        DockPanel? search;
        Choice[] choices = [];
        int generation;
        internal void ShowSearch() {
            if (search == null) {
                search = new DockPanel();
                matches.ItemTemplate = new FuncDataTemplate<Choice>((item, _) => {
                    if (item == null) return null;
                    var row = item.Row;
                    var text = Path.GetFileName(row.Path) + (row.Source == null ? P(" · 연결 또는 파일 확인", " · unavailable or changed") :
                        row.Result ? P(" · 복원본", " · restored copy") : "");
                    var box = new CheckBox { IsChecked = item.Picked, IsEnabled = row.Source != null,
                        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Content = new StackPanel { Children = {
                            new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, FontSize = 14 },
                            new TextBlock { Text = item.Name + "   ·   " + FolderName(row.Path), FontSize = 12, MaxLines = 1,
                                Classes = { "subtle" }, TextTrimming = TextTrimming.CharacterEllipsis }
                        }} };
                    ToolTip.SetTip(box, row.Path);
                    box.IsCheckedChanged += (_, _) => { item.Picked = box.IsChecked == true; CountMatches(); };
                    return box;
                });
                var find = SmallButton(P("등록한 폴더에서 찾기", "Search library"), () => _ = FindNames());
                var back = SmallButton(P("목록으로", "Back"), () => { ++generation; Content = main; });
                pickMatches.Classes.Add("chosen");
                pickMatches.Click += (_, _) => _ = AddMatches();
                pasted.TextChanged += (_, _) => {
                    ++generation;
                    choices = [];
                    matches.ItemsSource = null;
                    found.Text = "";
                    CountMatches();
                };
                found.MaxLines = 3;
                found.TextTrimming = TextTrimming.CharacterEllipsis;
                var top = new StackPanel { Spacing = 6, Margin = new Thickness(0,0,0,4),
                    Children = { pasted, Row(find, back), found } };
                var bottom = Row(pickMatches);
                bottom.Margin = new Thickness(0,5,0,0);
                DockPanel.SetDock(top, Dock.Top);
                DockPanel.SetDock(bottom, Dock.Bottom);
                search.Children.Add(top);
                search.Children.Add(bottom);
                search.Children.Add(matches);
                CountMatches();
            }
            Content = search;
            pasted.Focus();
        }

        void CountMatches() {
            int count = choices.Count(c => c.Picked);
            pickMatches.Content = PF("선택한 {0}개 담기", "Add {0} checked", count);
            pickMatches.IsEnabled = count > 0;
        }

        internal async Task FindNames() {
            var names = (pasted.Text ?? "").Split(['\n','\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (names.Length == 0) return;
            int version = ++generation;
            choices = [];
            matches.ItemsSource = null;
            CountMatches();
            found.Text = P("파일 이름을 찾고 있습니다.", "Looking up names.");
            try {
                var result = await Task.Run(() => {
                    var words = names.Select(name => name.Trim('"')).Select(n => (Name: n,
                        Key: AiRequest.Fold(FileKinds.Of(n) is MediaKind.Photo or MediaKind.Video ? Path.GetFileNameWithoutExtension(n) : n)))
                        .DistinctBy(n => n.Key).ToArray();
                    var lookup = AiMatches.Find(catalog, words.Select(n => n.Key).ToArray(), [], null, false, stop);
                    var selected = new List<Choice>();
                    var notFound = new List<string>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var word in words) {
                        stop.ThrowIfCancellationRequested();
                        var rows = lookup.Rows.Where(r => word.Key.Length > 0 &&
                            AiRequest.Fold(Path.GetFileNameWithoutExtension(r.Path)).Contains(word.Key, StringComparison.Ordinal)).ToArray();
                        if (rows.Length == 0) notFound.Add(word.Name);
                        foreach (var row in rows)
                            if (seen.Add(row.Path)) selected.Add(new(row, word.Name, rows.Length == 1 && !lookup.Loading && !lookup.Offline));
                    }
                    return (selected, notFound, repeated: names.Length - words.Length, lookup.Loading, lookup.Offline);
                }, stop);
                if (version != generation || stop.IsCancellationRequested) return;
                choices = result.selected.ToArray();
                matches.ItemsSource = choices;
                found.Text = PF("찾은 파일 {0}개 · 중복 입력 {1}개 · 찾지 못한 이름 {2}개", "Files found {0} · repeated {1} · unmatched {2}",
                    choices.Length, result.repeated, result.notFound.Count) +
                    (result.Loading ? P(" · 목록 읽는 중", " · still loading") : "") +
                    (result.Offline ? P(" · 연결되지 않은 폴더 있음", " · some folders offline") : "") +
                    (result.notFound.Count == 0 ? "" : "\n" + string.Join(", ", result.notFound));
                ToolTip.SetTip(found, found.Text);
                CountMatches();
            } catch (OperationCanceledException) { }
            catch (Exception ex) { found.Text = FriendlyError.Explain(ex); }
        }

        internal async Task AddMatches() {
            var sources = choices.Where(x => x.Picked).Select(x => x.Row.Source).OfType<AiSource>().ToArray();
            if (sources.Length == 0) return;
            int version = ++generation;
            pickMatches.IsEnabled = false;
            try {
                await store.Ready;
                var current = await Task.Run(() => sources.Where(x => x.Current()).ToArray(), stop);
                if (version != generation || stop.IsCancellationRequested) return;
                int added = store.Add(current);
                Tell(PF("담음 {0}개 · 중복 {1}개 · 바뀌거나 열 수 없음 {2}개", "Added {0} · duplicate {1} · changed or unavailable {2}",
                    added, current.Length - added, sources.Length - current.Length));
                Content = main;
            } catch (OperationCanceledException) { }
            catch (Exception ex) { found.Text = FriendlyError.Explain(ex); }
            finally { CountMatches(); }
        }
    }
}
