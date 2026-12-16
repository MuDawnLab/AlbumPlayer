using System.IO;
using Avalonia;
using Avalonia.Controls;
using AlbumPlayer.Core;
using AlbumPlayer.Files;

namespace AlbumPlayer.App.Windows;

internal sealed class BatchNamesWindow : AskingWindow {
    static readonly LocalText TitleText = new("이름 한 번에 바꾸기", "Rename selected files");
    IReadOnlyList<(string Path, string Name)>? result;

    internal static async Task<IReadOnlyList<(string Path, string Name)>?> Ask(Window owner, IReadOnlyList<string> paths) {
        var window = new BatchNamesWindow(paths);
        await window.ShowUntilClosed(owner);
        return window.result;
    }

    internal BatchNamesWindow(IReadOnlyList<string> paths) : base(TitleText, 580) {
        Body = new ScrollViewer { Content = Page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        MaxHeight = (Screens.Primary is { } screen ? screen.WorkingArea.Height / screen.Scaling : 660);
        Line(L.P("원본 파일 이름을 바꿉니다. 같은 이름의 파일이 있으면 바꾸지 않습니다.", "Renames the originals. Existing files will not be overwritten."), 13);
        var prefix = new TextBox { Text = Path.GetFileNameWithoutExtension(paths[0]) + "_", Classes = { "plain" } };
        Page.Children.Add(prefix);
        var start = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = 1, FormatString = "0", MinWidth = 156 };
        var digits = new NumericUpDown { Minimum = 1, Maximum = 20, Value = 3, FormatString = "0", MinWidth = 94 };
        var sort = new ComboBox { ItemsSource = new[] { L.P("보이는 순서", "Display order"), L.P("찍은 날짜", "Date taken"), L.P("이름", "Name") }, SelectedIndex = 0 };
        var row = new WrapPanel { ItemSpacing = 8, Margin = new Thickness(0, 8) };
        void Field(string title, Control control) => row.Children.Add(new StackPanel { Children = { new TextBlock { Text = title }, control } });
        Field(L.P("시작 번호 (0–2,147,483,647)", "First number (0–2,147,483,647)"), start);
        Field(L.P("번호 자릿수 (1–20)", "Digits (1–20)"), digits);
        Field(L.P("순서", "Order"), sort);
        Page.Children.Add(row);
        var hint = Line(L.P("찍은 날짜가 없으면 수정한 날짜로 정렬합니다.", "If the capture date is unavailable, the modified date is used."), 12);
        var preview = new ListBox { Height = 218 };
        Page.Children.Add(preview);
        var error = Line("", 12);
        List<(string Path, string Name)>? shown = null;
        Action(WorkTexts.Cancel.Now, Close);
        var apply = Action(WorkTexts.Rename.Now, () => { if (shown != null) { result = shown; Close(); } }, true);
        var dates = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var token = new CancellationTokenSource();
        Closed += (_, _) => token.Cancel();
        int generation = 0;
        async void Refresh() {
            int current = ++generation;
            apply.IsEnabled = false;
            shown = null;
            hint.IsVisible = sort.SelectedIndex == 1;
            int order = sort.SelectedIndex;
            var stem = prefix.Text?.Trim();
            error.Text = "";
            if (string.IsNullOrEmpty(stem) || start.Value is not { } first || digits.Value is not { } width ||
                first != decimal.Truncate(first) || width != decimal.Truncate(width) || width is < 1 or > 20) { preview.ItemsSource = null; return; }
            if (order == 1 && dates.Count == 0) {
                error.Text = ViewerTexts.Loading.Now;
                var loaded = await Task.Run(async () => {
                    var values = new Dictionary<string, DateTimeOffset>();
                    foreach (string path in paths) {
                        if (token.IsCancellationRequested || current != Volatile.Read(ref generation)) break;
                        try {
                            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                            var fields = await file.Properties.RetrievePropertiesAsync(["System.Photo.DateTaken", "System.Media.DateEncoded", "System.DateModified"]);
                            values[path] = new[] { "System.Photo.DateTaken", "System.Media.DateEncoded", "System.DateModified" }
                                .Select(k => fields.TryGetValue(k, out object? date) && date is DateTimeOffset d ? d : DateTimeOffset.MaxValue).FirstOrDefault(d => d != DateTimeOffset.MaxValue, DateTimeOffset.MaxValue);
                        } catch (Exception) { values[path] = DateTimeOffset.MaxValue; }
                    }
                    return values;
                });
                if (current != generation || token.IsCancellationRequested) return;
                dates = loaded;
                error.Text = "";
            }
            IEnumerable<string> ordered = order switch {
                1 => paths.OrderBy(p => dates[p]), 2 => paths.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase), _ => paths,
            };
            var plan = ordered.Select((path, i) => (Path: path, Name: stem + ((long)first + i).ToString("D" + (int)width) + Path.GetExtension(path))).ToList();
            preview.ItemsSource = plan.Select(p => Path.GetFileName(p.Path) + "   →   " + p.Name).ToArray();
            if (plan.Select(p => OriginalRules.NameProblem(p.Name)).FirstOrDefault(p => p != null) is { } problem) { error.Text = problem.Now; return; }
            shown = plan;
            apply.IsEnabled = true;
        }
        sort.SelectionChanged += (_, _) => Refresh();
        prefix.TextChanged += (_, _) => Refresh();
        start.ValueChanged += (_, _) => Refresh();
        digits.ValueChanged += (_, _) => Refresh();
        Refresh();
        Finish();
    }
}
