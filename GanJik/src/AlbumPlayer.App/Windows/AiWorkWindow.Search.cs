using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow {
    readonly StackPanel searchPane = new() { Spacing = 6, IsVisible = false };
    readonly WrapPanel searchBar = new() { ItemSpacing = 5, LineSpacing = 4 };
    readonly TextBox query = new() { PlaceholderText = P("파일 이름이나 일부를 입력하세요.", "Enter all or part of a filename.") };
    readonly TextBlock found = Words();
    readonly ListBox hits = new() { MaxHeight = 220 };
    readonly HashSet<AiSource> picked = [];
    AiSource[]? filtered;
    Button restore = null!, apply = null!;
    int queryId;
    Control SelectionHeader() {
        var search = Compact(Press(P("파일 이름 찾기", "Find by name"), () => {
            if (searchPane.IsVisible) ClearSearch();
            else {
                searchPane.IsVisible = true;
                query.Focus();
            }
            Update();
        }));
        restore = Compact(Press(P("처음 선택으로", "Reset files"), () => {
            filtered = null;
            Ready = Read();
        }));
        searchBar.Children.Add(search);
        searchBar.Children.Add(restore);
        searchBar.Children.Add(nested);
        searchBar.Children.Add(Compact(Press(P("다시 확인", "Refresh"), () => { Ready = Read(); })));
        var searchIn = Compact(Press(P("선택 안에서 찾기", "Search selection"), () => _ = FindFiles(false)));
        var library = Compact(Press(P("등록한 폴더에서 찾기", "Search library"), () => _ = FindFiles(true)));
        searchPane.Children.Add(query);
        searchPane.Children.Add(new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = { searchIn, library } });
        searchPane.Children.Add(found);
        hits.ItemTemplate = new FuncDataTemplate<AiMatch>((row, _) => {
            if (row == null) return null;
            var label = Words(Path.GetFileName(row.Path) + (row.Source == null ? P(" · 파일 확인 필요", " · unavailable") : ""));
            label.MaxLines = 1;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var folder = Path.GetDirectoryName(row.Path) ?? "";
            var root = Path.GetPathRoot(folder) ?? "";
            var dir = Words(folder.Length > root.Length + Path.GetFileName(folder).Length
                ? Path.Combine(root, "…", Path.GetFileName(folder)) : folder);
            dir.MaxLines = 1;
            dir.TextTrimming = TextTrimming.CharacterEllipsis;
            dir.Classes.Add("subtle");
            var check = new CheckBox { Content = new StackPanel { Children = { label, dir } },
                IsEnabled = row.Source != null, IsChecked = row.Source != null && picked.Contains(row.Source),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(check, row.Path);
            check.IsCheckedChanged += (_, _) => {
                if (row.Source == null) return;
                if (check.IsChecked == true) picked.Add(row.Source); else picked.Remove(row.Source);
                UpdateCount();
            };
            return check;
        });
        searchPane.Children.Add(hits);
        apply = Compact(Press("", () => {
            if (picked.Count == 0 || !CheckSelection()) return;
            filtered = hits.ItemsSource!.Cast<AiMatch>().Select(x => x.Source).OfType<AiSource>().Where(picked.Contains).ToArray();
            if (filtered.Length > 0) Ready = Read();
        }));
        apply.Classes.Add("chosen");
        searchPane.Children.Add(new WrapPanel { ItemSpacing = 5, Children = { apply, Compact(Press(P("돌아가기", "Back"), () => { ClearSearch(); Update(); })) } });
        query.TextChanged += (_, _) => ResetHits();
        query.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = FindFiles(false); } };
        searchPane.PropertyChanged += (_, e) => {
            if (e.Property == IsVisibleProperty && searchPane.IsVisible) {
                library.IsVisible = CanSearchLibrary;
                UpdateCount();
            }
        };
        return new StackPanel { Spacing = 5, Children = { location, searchBar } };
    }
    bool CanSearchLibrary => DraftSelection == null && retryOriginal == null && retryVideo == null;
    void UpdateCount() {
        apply.Content = PF("선택한 {0}개로 작업 준비", "Use {0} checked", picked.Count);
        apply.IsEnabled = picked.Count > 0;
    }
    void ResetHits() {
        ++queryId;
        hits.ItemsSource = null;
        picked.Clear();
        found.Text = "";
        UpdateCount();
    }
    void ClearSearch() {
        searchPane.IsVisible = false;
        ResetHits();
    }
    internal async Task FindFiles(bool library) {
        if (!searchPane.IsVisible || library && !CanSearchLibrary) return;
        ResetHits();
        string name = (query.Text ?? "").Trim().Trim('"');
        if (FileKinds.Of(name) is MediaKind.Video or MediaKind.Photo) name = Path.GetFileNameWithoutExtension(name);
        if (AiRequest.Fold(name).Length == 0) { found.Text = P("찾을 파일 이름을 적으세요.", "Enter a filename."); return; }
        var scope = Batch;
        if (!library && scope?.Files.Length is not > 0) { found.Text = P("선택한 파일을 확인하세요.", "Check the selected files."); return; }
        int id = queryId;
        found.Text = P("이 PC에서 찾고 있습니다.", "Searching locally…");
        try {
            var result = await Task.Run(() => AiMatches.Find(catalog, name, library ? [] : scope!.Files, null, false, lifetime.Token));
            if (lifetime.IsCancellationRequested || id != queryId) return;
            if (!library && result.Rows.Any(r => r.Source != scope!.Sources.GetValueOrDefault(r.Path))) { found.Text = Changed; return; }
            if (result.Rows is [{ Source: { } only }] && !result.Loading && !result.Offline) picked.Add(only);
            hits.ItemsSource = result.Rows;
            found.Text = (result.Rows.Length == 0 ? P("일치하는 파일이 없습니다.", "No matching files.")
                : PF("찾은 파일 {0}개 · 작업할 파일을 고르세요.", "{0} matches · Choose files to use.", result.Rows.Length))
                + (result.Offline ? P(" 연결되지 않은 폴더가 있습니다.", " Some folders are offline.") : "")
                + (result.Loading ? P(" 목록을 읽고 있습니다.", " Still loading.") : "");
            UpdateCount();
        } catch (OperationCanceledException) { }
        catch (Exception ex) { if (queryId == id) found.Text = FriendlyError.Explain(ex); }
    }
}
