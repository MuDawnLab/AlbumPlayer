using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using T = AlbumPlayer.Core.SlideTexts;

namespace AlbumPlayer.App.Viewer;

internal sealed partial class PlaylistWindow {
    static readonly List<PlaylistWindow> editors = [];
    internal static IReadOnlyList<PlaylistWindow> Editors => editors;
    internal static event Action? AllClosed;
    readonly Action busyChanged;
    FolderWindow? picker;
    CancellationTokenSource? reading;
    bool changing, saving, confirming, discarded;
    internal bool Busy => saving || reading != null;
    bool Dirty => (name.Text?.Trim() ?? "") != (selected?.Name ?? "") ||
        seconds.Value != (selected?.Seconds ?? 5) || !paths.SequenceEqual(selected?.Files ?? []);
    internal string DisplayName => string.IsNullOrWhiteSpace(name.Text) ? T.Untitled.Now : name.Text.Trim();

    protected override void OnClosing(WindowClosingEventArgs e) {
        if (!discarded && (saving || Dirty)) {
            e.Cancel = true;
            if (!saving && !confirming) AskDiscard();
            return;
        }
        if (AlbumPlayer.App.Shell.LastWindowGuard.Holds(this, e)) return;
        base.OnClosing(e);
    }

    async void AskDiscard() {
        confirming = true;
        try {
            if (await AskWindow.Ask(this, T.Title, T.DiscardAsk.Now, DisplayName, T.Discard.Now)) {
                discarded = true;
                Close();
            }
        } catch (Exception e) { ErrorLog.Quiet(e); }
        finally { confirming = false; }
    }

    static PlaylistWindow NewEditor(Catalog catalog, ViewerWindow? viewer, SavedPlaylist? list = null) {
        var editor = new PlaylistWindow(catalog, viewer);
        editors.Add(editor);
        if (list != null) editor.LoadList(list);
        editor.Show();
        return editor;
    }

    internal static PlaylistWindow Open(Catalog catalog, ViewerWindow? viewer = null) {
        var current = editors.LastOrDefault(w => w.catalog == catalog && (viewer == null || w.viewer == viewer));
        var playing = viewer?.ActivePlaylist;
        if (current == null) current = NewEditor(catalog, viewer, playing?.Saved);
        else AlbumPlayerApp.ComeUp(current);
        if (playing != null && current.selected == playing.Saved && !current.Dirty &&
            viewer?.Status is { Index: int index, Item: { } item } &&
            (uint)index < (uint)playing.Rows.Length && PathText.Same(item.Path, playing.Order[index].Path)) {
            int row = playing.Rows[index];
            current.files.SelectedIndex = row;
            current.files.ScrollIntoView(row);
        }
        return current;
    }

    internal static async void FromAlbum(Catalog catalog, FolderWindow album, PlaylistBatch batch, bool create) {
        try {
            if (create) { NewEditor(catalog, null).Append(batch); return; }
            var stored = await catalog.Library.Playlists(catalog.PlaybackVolumes);
            if (!album.IsVisible) return;
            var open = editors.Where(w => w.catalog == catalog).ToArray();
            if (stored.Count == 0 && open.Length <= 1) {
                (open.FirstOrDefault() ?? NewEditor(catalog, null)).Append(batch);
                return;
            }
            new Destination(catalog, batch, open, stored).Show();
        } catch (Exception e) {
            ErrorLog.Quiet(e);
            if (album.IsVisible) album.Notices.Show(new Notice(T.Error.Now, null, NoticeKind.Warning));
        }
    }

    internal sealed class Destination : AppWindow {
        internal Destination(Catalog catalog, PlaylistBatch batch, PlaylistWindow[] open, List<SavedPlaylist> stored) {
            Title = T.Append.Now;
            SetBaseSize(450, 360, 330, 230);
            var rows = new StackPanel { Spacing = 5 };
            var lead = Label(T.Choose);
            lead.FontWeight = FontWeight.SemiBold;
            lead.Margin = new Thickness(0, 0, 0, 10);
            void Choice(string label, Func<PlaylistWindow> choose) {
                var button = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis } };
                ToolTip.SetTip(button, label);
                button.Click += (_, _) => {
                    var target = choose();
                    if (editors.Contains(target) && target.Append(batch)) Close();
                    else lead.Text = T.Busy.Now;
                };
                rows.Children.Add(button);
            }
            foreach (var editor in open)
                Choice(L.PF("{0}  ·  편집 중 ({1})", "{0}  ·  Open ({1})", editor.DisplayName, editor.paths.Count), () => editor);
            foreach (var list in stored)
                Choice(L.PF("{0}  ·  저장됨 ({1})", "{0}  ·  Saved ({1})", list.Name, list.Files.Length), () => NewEditor(catalog, null, list));
            var cancel = Button(WorkTexts.Cancel, Close);
            cancel.HorizontalAlignment = HorizontalAlignment.Right;
            cancel.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(lead, Dock.Top);
            DockPanel.SetDock(cancel, Dock.Bottom);
            Body = new DockPanel { Margin = new Thickness(15), Children = { lead, cancel, new ScrollViewer { Content = rows } } };
        }
    }

    internal bool Append(PlaylistBatch batch) {
        AlbumPlayerApp.ComeUp(this);
        if (Busy || confirming) { message.Text = T.Busy.Now; return false; }
        _ = ReadBatch(batch);
        return true;
    }

    async Task ReadBatch(PlaylistBatch batch) {
        using var stop = reading = new CancellationTokenSource();
        busyChanged();
        message.Text = T.Reading.Now;
        try {
            var result = await Task.Run(() => batch.Read(stop.Token), stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            originals.AddRange(result.Originals);
            paths.AddRange(result.Files);
            message.Text = result.Files.Count == 0 ? T.NoFiles.Now :
                result.Skipped > 0 ? L.PF("{0}개를 담았습니다. 열 수 없는 항목 {1}개는 건너뛰었습니다.",
                    "Added {0}. Skipped {1} unavailable items.", result.Files.Count, result.Skipped) :
                L.PF("{0}개를 담았습니다. ‘목록 저장’을 누르면 변경 사항이 저장됩니다.",
                    "Added {0}. Choose Save list to keep your changes.", result.Files.Count);
        } catch (OperationCanceledException) { message.Text = ""; }
        catch (Exception e) { ErrorLog.Quiet(e); message.Text = T.NoFiles.Now; }
        finally { reading = null; busyChanged(); }
    }

    void PickAlbum(bool folders) {
        if (picker != null) { AlbumPlayerApp.ComeUp(picker); return; }
        var start = FolderWindows.Front?.View.Place ??
            (viewer?.Status.Item?.Path is { } file && LibraryStore.PlaylistFile(file) && PathText.Parent(file) is { } parent
                ? Place.Folder(parent) : Place.ThisPc);
        picker = new FolderWindow(catalog, start, this, folders) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        picker.Closed += (_, _) => picker = null;
        FolderWindows.Track(picker);
        picker.Show();
    }
}

internal sealed class SlideshowWindow : AppWindow {
    internal SlideshowWindow(ViewerWindow viewer) : base(false) {
        Title = T.Show.Now;
        SetBaseSize(430, 215, 340, 200);
        double playing = viewer.Engine?.SlideSeconds ?? 0;
        var interval = new NumericUpDown { Minimum = 0.1m, Maximum = 86400m, Value = playing > 0 ? (decimal)playing : 5m, Increment = 0.5m, Width = 130 };
        ToolTip.SetTip(interval, T.Seconds.Now);
        var label = new TextBlock { Text = T.Seconds.Now, TextWrapping = TextWrapping.Wrap };
        var start = new Button { Classes = { "plain", "chosen" }, Content = playing > 0 ? T.ApplyInterval.Now : T.Current.Now };
        var stop = new Button { Classes = { "plain" }, Content = T.Stop.Now };
        start.Click += (_, _) => {
            if (interval.Value is not { } seconds) { label.Text = T.Seconds.Now; return; }
            if (playing > 0 && viewer.Engine is { SlideSeconds: > 0 } engine) {
                engine.ChangeSlideInterval((double)seconds);
                Close();
            } else if (viewer.StartSlides(null, seconds, viewer.Status.Index)) Close();
            else label.Text = T.Busy.Now;
        };
        stop.Click += (_, _) => { viewer.Engine?.StopSlideshow(); Close(); };
        Body = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = {
            label, interval, new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = { start, stop } }
        } } };
        void End(object? sender, EventArgs e) => Close();
        viewer.Closed += End;
        Closed += (_, _) => viewer.Closed -= End;
    }
}
