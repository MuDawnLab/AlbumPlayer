using Avalonia.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Automation;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using T = AlbumPlayer.Core.SlideTexts;

namespace AlbumPlayer.App.Viewer;

public sealed partial class ViewerWindow {
    internal double InitialSlideSeconds { get; init; }
    SlideshowWindow? slideshow;

    internal PlaylistWindow OpenPlaylists() => PlaylistWindow.Open(catalog, this);

    internal SlideshowWindow OpenSlideshow() {
        if (slideshow == null) {
            slideshow = new SlideshowWindow(this);
            slideshow.Closed += (_, _) => slideshow = null;
            slideshow.Show();
        } else AlbumPlayerApp.ComeUp(slideshow);
        return slideshow;
    }

    internal sealed record PlayingList(SavedPlaylist Saved, ViewerItem[] Order, int[] Rows);
    internal PlayingList? PlaylistInUse { get; set; }
    internal PlayingList? ActivePlaylist => PlaylistInUse is { } playing && ReferenceEquals(items, playing.Order) ? playing : null;

    internal bool StartSlides(IReadOnlyList<ViewerItem>? chosen, decimal seconds, int startIndex = 0, PlayingList? playing = null) {
        if (!CanTake || engine == null || Status.SubtitleDirty) return false;
        var list = chosen ?? items;
        if (list.Count == 0 || (uint)startIndex >= (uint)list.Count) return false;
        engine.OpenOther(list, () => Dispatcher.UIThread.Post(() => {
            if (gone) return;
            if (chosen != null) { album = null; PlaylistInUse = playing; }
            if (chosen != null && relistFolder.Length > 0) {
                catalog.ListingsChanged -= ListingsCame;
                relistFolder = "";
            }
            items = list;
            firstPath = list[startIndex].Path;
            AlbumPlayerApp.ComeUp(this);
        }), (double)seconds, startIndex);
        return true;
    }
}

internal sealed partial class PlaylistWindow : AppWindow {
    readonly Catalog catalog;
    ViewerWindow? viewer;
    readonly LibraryStore library;
    readonly AvaloniaList<string> paths = [];
    readonly List<FileFacts?> originals = [];
    readonly ListBox files = new() { Classes = { "contents" } };
    readonly TextBox name = new() { PlaceholderText = T.Name.Now, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "plain" } };
    readonly ComboBox saved = new() { PlaceholderText = T.Saved.Now, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly NumericUpDown seconds = new() { Minimum = 0.1m, Maximum = 86400m, Value = 5, Increment = 0.5m, Width = 130 };
    readonly TextBlock message = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, LineHeight = 19 };
    List<SavedPlaylist> lists = [];
    SavedPlaylist? selected;
    int drag = -1;

    PlaylistWindow(Catalog catalog, ViewerWindow? owner) {
        this.catalog = catalog;
        viewer = owner;
        library = catalog.Library;
        Title = T.Title.Now;
        SetBaseSize(740, 500, 450, 410);
        files.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((path, _) => {
            // Virtualized rows briefly lose their content during a reorder or reload.
            if (path == null) return null;
            var row = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), Margin = new Thickness(5, 3) };
            var parent = PathText.Parent(path) ?? "";
            var folder = new TextBlock { Text = PathText.NameOf(parent) is { Length: > 0 } leaf ? leaf : parent,
                TextTrimming = TextTrimming.PrefixCharacterEllipsis, Margin = new Thickness(12, 0, 0, 0) };
            Avalonia.Controls.Grid.SetColumn(folder, 1);
            var prefix = LibraryStore.PlaylistFile(path) ? "" : "?  ";
            row.Children.Add(new TextBlock { Text = prefix + PathText.NameOf(path), FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(folder);
            AutomationProperties.SetName(row, path);
            ToolTip.SetTip(row, path);
            return row;
        });
        Avalonia.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(files, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        files.ItemsSource = paths;
        files.AddHandler(PointerPressedEvent, (_, e) => {
            drag = e.GetCurrentPoint(files).Properties.IsLeftButtonPressed ? RowAt(e) : -1;
        }, RoutingStrategies.Tunnel, true);
        files.AddHandler(PointerReleasedEvent, (_, e) => {
            MoveTo(drag, RowAt(e));
            drag = -1;
        }, RoutingStrategies.Tunnel, true);
        files.PointerMoved += (_, e) => {
            if (drag < 0 || !e.GetCurrentPoint(files).Properties.IsLeftButtonPressed) return;
            var y = e.GetPosition(files).Y;
            if (files.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll) {
                if (y < 12) scroll.LineUp();
                if (y > files.Bounds.Height - 12) scroll.LineDown();
            }
            int over = RowAt(e);
            if (over >= 0) files.SelectedIndex = over;
        };
        saved.SelectionChanged += (_, _) => {
            if (changing || saved.SelectedIndex < 0 || saved.SelectedIndex >= lists.Count) return;
            var next = lists[saved.SelectedIndex];
            if (Dirty || picker != null) {
                SelectName(selected?.Name);
                NewEditor(catalog, viewer, next);
            } else LoadList(next);
        };

        AutomationProperties.SetName(seconds, T.Seconds.Now);
        AutomationProperties.SetName(name, T.Name.Now);
        AutomationProperties.SetName(saved, T.Saved.Now);
        AutomationProperties.SetName(files, T.Title.Now);
        var edit = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto,Auto"), ColumnSpacing = 7 };
        foreach (var control in new Control[] { saved, name, Button(T.Save, Save), Button(T.New, () => {
            if (Dirty || picker != null) { NewEditor(catalog, viewer); return; }
            saved.SelectedIndex = -1;
            LoadList(null);
            name.Focus();
        }) }) {
            Avalonia.Controls.Grid.SetColumn(control, edit.Children.Count);
            edit.Children.Add(control);
        }
        var remove = Button(T.Remove, () => {
            if (files.SelectedIndex is var i && i >= 0) { originals.RemoveAt(i); paths.RemoveAt(i); }
        });
        remove.IsEnabled = false;
        var fromHere = Button(T.FromHere, () => PlayOrder(files.SelectedIndex, false));
        fromHere.IsEnabled = false;
        var shuffle = Button(T.ShuffleOnce, () => PlayOrder(0, true));
        files.SelectionChanged += (_, _) => remove.IsEnabled = fromHere.IsEnabled = !Busy && files.SelectedIndex >= 0;
        var play = Button(T.Play, Play);
        play.Classes.Add("chosen");
        var count = Label(T.Saved);
        count.FontWeight = FontWeight.SemiBold;
        void UpdateCount() {
            play.IsEnabled = paths.Count > 0;
            shuffle.IsEnabled = paths.Count > 1;
            count.Text = L.PF("재생 목록 ({0})", "Playlist ({0})", paths.Count);
        }
        paths.CollectionChanged += (_, _) => { UpdateCount(); message.Text = ""; };
        UpdateCount();
        var here = Button(T.Here, () => Add(viewer?.Status.Item?.Path));
        here.IsVisible = viewer != null;
        var top = new StackPanel { Spacing = 7, Children = {
            count, edit, Row(Button(T.Add, () => PickAlbum(false)), Button(T.Folder, () => PickAlbum(true)),
                Button(T.Explorer, PickWindows), here, remove)
        }};
        var hint = Label(T.Hint);
        message.IsVisible = false;
        message.PropertyChanged += (_, e) => {
            if (e.Property != TextBlock.TextProperty) return;
            message.IsVisible = !string.IsNullOrEmpty(message.Text);
            hint.IsVisible = !message.IsVisible;
        };
        var cancel = Button(WorkTexts.Cancel, () => reading?.Cancel());
        cancel.IsVisible = false;
        var actions = Row(play, fromHere, shuffle, cancel);
        var timing = Row(Label(T.Interval), seconds, Label(T.Range));
        ToolTip.SetTip(seconds, T.Seconds.Now);
        var bottom = new StackPanel { Spacing = 7, Children = {
            hint, message, new WrapPanel { ItemSpacing = 14, LineSpacing = 4, Children = { timing, actions } }
        }};
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        files.Margin = new Thickness(0, 6);
        Body = new DockPanel { Margin = new Thickness(16, 10, 16, 12), Children = { top, bottom, files } };
        busyChanged = () => {
            top.IsEnabled = files.IsEnabled = timing.IsEnabled = !Busy;
            play.IsEnabled = !Busy && paths.Count > 0;
            shuffle.IsEnabled = !Busy && paths.Count > 1;
            remove.IsEnabled = fromHere.IsEnabled = !Busy && files.SelectedIndex >= 0;
            cancel.IsVisible = reading != null;
        };
        name.TextChanged += (_, _) => Title = T.Title.Now + (string.IsNullOrWhiteSpace(name.Text) ? "" : " · " + name.Text.Trim());
        void Detach(object? sender, EventArgs args) {
            viewer = null;
            here.IsVisible = false;
        }
        if (owner != null) owner.Closed += Detach;
        Closed += (_, _) => {
            if (owner != null) owner.Closed -= Detach;
            reading?.Cancel();
            picker?.Close();
            editors.Remove(this);
            if (editors.Count == 0) AllClosed?.Invoke();
        };
        Opened += async (_, _) => await Refresh();
    }

    static TextBlock Label(LocalText label) => new() { Text = label.Now, VerticalAlignment = VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    static WrapPanel Row(params Control[] controls) {
        var row = new WrapPanel();
        foreach (var c in controls) { c.Margin = new Thickness(0, 0, 6, 3); row.Children.Add(c); }
        return row;
    }
    static Button Button(LocalText label, Action action) {
        var b = new Button { Content = label.Now, Classes = { "plain" }, Padding = new Thickness(10, 6) };
        b.Click += (_, _) => action();
        return b;
    }

    int RowAt(PointerEventArgs e) {
        var point = e.GetPosition(files);
        foreach (var row in files.GetRealizedContainers()) {
            if (files.TranslatePoint(point, row) is { } p && new Rect(row.Bounds.Size).Contains(p)) return files.IndexFromContainer(row);
        }
        return -1;
    }

    internal void MoveTo(int from, int to) {
        if (from < 0 || to < 0 || from >= paths.Count || to >= paths.Count || from == to) return;
        var stamp = originals[from];
        originals.RemoveAt(from);
        originals.Insert(to, stamp);
        paths.Move(from, to);
        files.SelectedIndex = to;
    }

    internal void LoadList(SavedPlaylist? list) {
        selected = list;
        SelectName(list?.Name);
        name.Text = list?.Name ?? "";
        originals.Clear();
        paths.Clear();
        message.Text = "";
        seconds.Value = list?.Seconds ?? 5;
        if (list == null) return;
        for (int i = 0; i < list.Files.Length; i++) originals.Add(list.Originals?[i]);
        paths.AddRange(list.Files);
        if (list.Offline) message.Text = T.Offline.Now;
    }

    void SelectName(string? select) {
        changing = true;
        saved.SelectedIndex = lists.FindIndex(l => l.Name == select);
        changing = false;
    }

    async Task Refresh(string? justSaved = null) {
        try {
            lists = await library.Playlists(catalog.PlaybackVolumes);
            changing = true;
            saved.ItemsSource = lists.Select(l => l.Name).ToList();
            if (justSaved != null && lists.Find(l => l.Name == justSaved) is { } stored) {
                selected = stored;
                for (int i = 0; i < originals.Count; i++) originals[i] = stored.Originals?[i];
            }
            SelectName(selected?.Name);
        } catch (Exception e) { ErrorLog.Quiet(e); message.Text = T.Error.Now; }
        finally { changing = false; }
    }

    internal void Add(string? path) {
        if (path != null && LibraryStore.PlaylistFile(path)) { originals.Add(null); paths.Add(path); message.Text = ""; }
        else message.Text = T.Local.Now;
    }

    async void PickWindows() {
        try {
            var picked = await StorageProvider.OpenFilePickerAsync(new() {
                AllowMultiple = true, Title = T.Add.Now, FileTypeFilter = [new FilePickerFileType(T.Add.Now) {
                    Patterns = FileKinds.PhotoExtensions.Concat(FileKinds.VideoExtensions).Select(s => "*" + s).ToArray()
                }]
            });
            if (picked.Count > 0 && IsVisible)
                Append(new(picked.Select(file => file.TryGetLocalPath() ?? "").ToList(), []));
        } catch (Exception e) { ErrorLog.Quiet(e); message.Text = T.Local.Now; }
    }

    async void Save() {
        if (Busy) return;
        saving = true;
        using var stop = reading = new CancellationTokenSource();
        busyChanged();
        try {
            if (seconds.Value is not { } delay) { message.Text = T.Seconds.Now; return; }
            if (paths.Count == 0) { message.Text = T.NoFiles.Now; return; }
            var list = new SavedPlaylist(name.Text?.Trim() ?? "", delay, paths.ToArray());
            var previous = selected;
            var expected = originals.ToArray();
            if (list.Offline) { message.Text = T.Offline.Now; return; }
            message.Text = L.P("저장할 파일의 위치를 확인하고 있습니다.", "Checking file locations…");
            bool available = await Task.Run(async () => {
                foreach (string path in list.Files.DistinctBy(VolumeTable.LetterOf)) {
                    stop.Token.ThrowIfCancellationRequested();
                    if (await catalog.StoreFor(path).ConfigureAwait(false) is not { IsNetwork: false }) return false;
                }
                return true;
            });
            stop.Token.ThrowIfCancellationRequested();
            var mounted = catalog.PlaybackVolumes;
            if (!available || previous is { Offline: false } && !previous.Available(mounted)) { message.Text = T.Offline.Now; return; }
            var stamps = new FileFacts[list.Files.Length];
            int missing = await Task.Run(() => {
                for (int i = 0; i < list.Files.Length; i++) {
                    stop.Token.ThrowIfCancellationRequested();
                    if (i % 100 == 0) {
                        int at = i + 1;
                        Dispatcher.UIThread.Post(() => {
                            if (reading == stop) message.Text = L.PF("파일 확인 중  {0} / {1}", "Checking files  {0} / {1}", at, list.Files.Length);
                        });
                    }
                    if (FileIdentity.Of(list.Files[i]) is not { IsFolder: false } stamp ||
                        expected[i] is { } before && !stamp.Matches(before)) return i;
                    stamps[i] = stamp.Facts;
                }
                return -1;
            });
            stop.Token.ThrowIfCancellationRequested();
            if (missing >= 0) { message.Text = T.Changed.Format(PathText.NameOf(list.Files[missing])); return; }
            if (previous != selected || !paths.SequenceEqual(list.Files) || seconds.Value != delay || name.Text?.Trim() != list.Name) return;
            list = list with { Originals = stamps };
            reading = null;
            busyChanged();
            message.Text = L.P("목록을 저장하고 있습니다.", "Saving playlist…");
            if (!await library.SavePlaylist(list, previous, mounted)) { message.Text = T.Error.Now; return; }
            await Refresh(list.Name);
            foreach (var editor in editors.Where(w => w != this && w.catalog == catalog).ToArray()) _ = editor.Refresh();
            message.Text = T.Done.Now;
        } catch (OperationCanceledException) {
            message.Text = L.P("저장을 취소했습니다. 편집 내용은 창에 남아 있습니다.", "Save canceled. Your edits are still in this window.");
        } catch (Exception e) { ErrorLog.Quiet(e); message.Text = T.Error.Now; }
        finally { reading = null; saving = false; busyChanged(); }
    }

    internal void Play() => PlayOrder(0, false);

    void PlayOrder(int startIndex, bool mix) {
        if (Busy) return;
        if (seconds.Value is not { } delay) { message.Text = T.Seconds.Now; return; }
        if (paths.Count == 0) { message.Text = T.Local.Now; return; }
        if (paths.Any(p => !LibraryStore.PlaylistFile(p)) ||
            selected is { Offline: false } && !selected.Available(catalog.PlaybackVolumes)) { message.Text = T.Offline.Now; return; }
        var chosen = paths.Select((p, i) => new ViewerItem(p, PathText.NameOf(p), FileKinds.Of(p)) {
            PlaylistOriginal = originals[i]
        }).ToArray();
        if ((uint)startIndex >= (uint)chosen.Length) return;
        int[] rows = Enumerable.Range(0, chosen.Length).ToArray();
        if (mix) {
            Random.Shared.Shuffle(rows);
            if (rows.Length > 1 && rows.SequenceEqual(Enumerable.Range(0, rows.Length)))
                (rows[0], rows[1]) = (rows[1], rows[0]);
            chosen = rows.Select(i => chosen[i]).ToArray();
        }
        var playing = selected != null && !Dirty ? new ViewerWindow.PlayingList(selected, chosen, rows) : null;
        if (viewer == null) {
            viewer = ViewerWindows.Open(catalog, chosen, startIndex, this, (double)delay);
            if (viewer == null) { message.Text = T.Busy.Now; return; }
            viewer.PlaylistInUse = playing;
            void ViewerClosed(object? sender, EventArgs e) => viewer = null;
            if (Dirty || picker != null) {
                viewer.Closed += ViewerClosed;
                Closed += (_, _) => { if (viewer != null) viewer.Closed -= ViewerClosed; };
            }
        } else if (!viewer.StartSlides(chosen, delay, startIndex, playing)) { message.Text = T.Busy.Now; return; }
        if (!Dirty && picker == null) Close();
        else WindowState = WindowState.Minimized;
    }
}
