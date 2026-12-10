using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// "Details" for one tile: where the original is, its type, size, resolution, length, date, and how many covers
/// it has. What the folder list already knows shows at once; the resolution and a video's length are read from the
/// file behind and filled in when they arrive.
/// </summary>
public sealed class DetailsWindow : AppWindow {
    readonly StackPanel rows = new();
    readonly Dictionary<string, TextBox> values = new();

    public static DetailsWindow Open(Window owner, Catalog catalog, Tile tile) {
        var window = new DetailsWindow(catalog, tile);
        window.Show(owner);
        return window;
    }

    DetailsWindow(Catalog catalog, Tile tile) : base(false) {
        Tx.Follow(this, w => w.Title = FolderTexts.DetailsTitle.Now);
        SetBaseSize(480, 340, 320, 220);
        SizeToContent = SizeToContent.Height;
        Height = double.NaN;   // as tall as its rows: a height of its own would stand in the way of that
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var page = new StackPanel { Margin = new Thickness(22, 14, 22, 18) };
        page.Children.Add(new TextBlock { Text = TextRules.KeepWords(tile.Name), FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        rows.Margin = new Thickness(0, 10, 0, 0);
        page.Children.Add(rows);
        var close = new Button { Classes = { "plain" }, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), IsCancel = true, IsDefault = true }.Label(Texts.Close);
        close.Click += (_, _) => Close();
        page.Children.Add(close);
        Body = page;

        // Known already, from the folder list and the records: no disk is asked for these.
        Row(FolderTexts.Location, catalog.FolderOf(tile), path: true);
        Row(FolderTexts.FileType, FileKinds.FormatOf(tile.Name));
        Row(FolderTexts.SizeOnDisk, SizeText(tile.File.Size));
        Row(FolderTexts.Resolution, "");
        if (tile.IsVideo) Row(FolderTexts.Length, "");
        if (tile.File.ModifiedFt > 0) Row(FolderTexts.Modified, DateTime.FromFileTime(tile.File.ModifiedFt).ToString("g", L.Culture));
        int covers = tile.ItemId != 0 ? catalog.Model.ShownCoversOf(tile.ItemId).Count : 0;
        if (covers > 0) Row(FolderTexts.Covers, covers.ToString("N0", L.Culture));

        bool open = true;
        Closed += (_, _) => open = false;
        catalog.Facts(tile.Path, facts => {
            if (!open) return;
            if (facts == null) { Set(FolderTexts.Resolution, FolderTexts.OriginalGone.Now); return; }
            Set(FolderTexts.Resolution, facts.Width > 0 ? facts.Width + " × " + facts.Height + " px" : "");
            if (tile.IsVideo) Set(FolderTexts.Length, facts.DurationMs > 0 ? Stamp(facts.DurationMs) : "");
        });
    }

    // A long path goes on to the next line after a "\", not in the middle of a folder's name: an invisible place
    // to break is put after each one. It is taken out again when the path is copied, so what is pasted elsewhere
    // is the path and nothing more.
    const string BreakHere = "\u200B";
    static string Breakable(string path) => path.Replace("\\", "\\" + BreakHere);

    void Row(LocalText label, string value, bool path = false) {
        var line = new DockPanel { Margin = new Thickness(0, 3) };
        var name = new TextBlock { Width = 120, VerticalAlignment = VerticalAlignment.Top, FontSize = 13, Classes = { "subtle" } }.Text(label);
        DockPanel.SetDock(name, Dock.Left);
        // A read-only box, so the value can be selected and copied.
        var text = new TextBox {
            Text = path ? Breakable(value) : value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 13,
            TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), MinHeight = 0,
        };
        if (path) text.CopyingToClipboard += (_, e) => {
            e.Handled = true;
            string chosen = (text.SelectedText ?? "").Replace(BreakHere, "");
            if (chosen.Length > 0 && GetTopLevel(text)?.Clipboard is { } clipboard)
                Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, chosen).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        };
        line.Children.Add(name);
        line.Children.Add(text);
        rows.Children.Add(line);
        values[label.Ko] = text;
    }

    void Set(LocalText label, string value) {
        if (values.TryGetValue(label.Ko, out var box)) box.Text = value;
    }

    public static string SizeText(long bytes) {
        if (bytes >= 1024L * 1024 * 1024) return (bytes / 1073741824.0).ToString("0.##", L.Culture) + " GB";
        if (bytes >= 1024 * 1024) return (bytes / 1048576.0).ToString("0.#", L.Culture) + " MB";
        return Math.Max(1, (bytes + 1023) / 1024).ToString("N0", L.Culture) + " KB";
    }

    /// <summary>"1:02:03" or "2:03".</summary>
    public static string Stamp(double milliseconds) {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    // For the checks.
    internal string ValueOf(LocalText label) => values.TryGetValue(label.Ko, out var box) ? (box.Text ?? "").Replace(BreakHere, "") : "";
    internal TextBox BoxOf(LocalText label) => values[label.Ko];
}
