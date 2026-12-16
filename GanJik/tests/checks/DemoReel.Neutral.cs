using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Layout;

namespace AlbumPlayer.Checks;

// The demo library sits in a folder on a real drive. So that the recordings show neither that drive's letter nor the
// folders above the library, the words on screen that name them are given a neutral name ("Demo") right after each
// layout, before the frame is drawn: the drive's own name and letter are not changed, only the text the app shows.
public static partial class DemoReel {
    const string NeutralName = "Demo";
    static string? hideLetter;            // "E:"
    static string[] hideFolders = [];     // the folders between the drive and the library ("MuDawnLab_Demo_20261215")
    static string? hidePath;              // the library's parent, as text ("E:\MuDawnLab_Demo_20261215")
    static readonly HashSet<Layoutable> watched = [];
    static DispatcherTimer? neutralTimer;

    static void StartNeutral(string library) {
        string full = Path.GetFullPath(library).TrimEnd('\\');
        string root = Path.GetPathRoot(full)!.TrimEnd('\\');
        hideLetter = root;
        string? parent = Path.GetDirectoryName(full);
        hidePath = parent;
        hideFolders = parent == null ? [] : parent[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        // New windows and popups are looked for often; each is then put right after every layout of its own.
        neutralTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => {
            foreach (var top in AllTops().OfType<Layoutable>()) {
                if (watched.Add(top)) top.LayoutUpdated += (_, _) => Neutral(top);
                Neutral(top);
            }
            watched.RemoveWhere(w => w is TopLevel { IsVisible: false } && w is not Window { IsVisible: true });
        });
        neutralTimer.Start();
    }

    static void StopNeutral() { neutralTimer?.Stop(); neutralTimer = null; }

    static void Neutral(Visual top) {
        if (hideLetter == null) return;
        foreach (var visual in top.GetVisualDescendants()) {
            // A tip shown on hover (a folder's full path) opens in its own popup: its words are changed at the source.
            if (visual is Control tipped && ToolTip.GetTip(tipped) is string tip && tip.Length > 0) {
                string plain = NeutralText(tip);
                if (plain != tip) ToolTip.SetTip(tipped, plain);
            }
            switch (visual) {
                // The similar-photo cards draw their facts ("Demo (E:) · Modified …") onto the grid, not as text in the tree:
                // the words kept on each tile are given the neutral drive name before they are drawn.
                case AlbumPlayer.App.Grid.TileGrid grid:
                    bool any = false;
                    foreach (var tile in grid.Tiles) {
                        if (tile.Similar is not { } mark) continue;
                        string info = NeutralText(mark.Info), drive = NeutralText(mark.Drive);
                        if (info == mark.Info && drive == mark.Drive) continue;
                        SimilarOf.SetValue(tile, mark with { Info = info, Drive = drive });
                        any = true;
                    }
                    if (any) grid.InvalidateVisual();
                    break;
                case Button { Tag: string tag } crumb when crumb.Content is TextBlock words:
                    if (string.Equals(tag, hideLetter, StringComparison.OrdinalIgnoreCase)) {
                        if (words.Text != NeutralName) words.Text = NeutralName;
                    } else if (hideFolders.Contains(tag, StringComparer.OrdinalIgnoreCase) && crumb.IsVisible) {
                        crumb.IsVisible = false;
                        // and the "›" that follows it
                        if (crumb.Parent is Panel panel) {
                            int at = panel.Children.IndexOf(crumb);
                            if (at + 1 < panel.Children.Count && panel.Children[at + 1] is Button { Tag: "›" } more) more.IsVisible = false;
                        }
                    }
                    break;
                // The made-up drive's room ("402GB / 931GB") is not shown: it is no real drive's.
                case TextBlock room when room.IsVisible && room.Text is { Length: > 0 } t && RoomText.IsMatch(t):
                    room.IsVisible = false;
                    break;
                case TextBlock block when block.Text is { Length: > 0 } text:
                    string changed = NeutralText(text);
                    if (!ReferenceEquals(changed, text) && changed != text) block.Text = changed;
                    break;
            }
        }
    }

    static readonly System.Reflection.PropertyInfo SimilarOf = typeof(AlbumPlayer.Core.Tile).GetProperty(nameof(AlbumPlayer.Core.Tile.Similar))!;

    static readonly System.Text.RegularExpressions.Regex RoomText = new(@"^\s*[\d.,]+\s*[KMGT]B\s*/\s*[\d.,]+\s*[KMGT]B\s*$");

    static string NeutralText(string text) {
        if (hideLetter == null) return text;
        string letterIn = "(" + hideLetter + ")";
        if (hidePath != null && text.Contains(hidePath, StringComparison.OrdinalIgnoreCase))
            text = text.Replace(hidePath + "\\", "", StringComparison.OrdinalIgnoreCase).Replace(hidePath, NeutralName, StringComparison.OrdinalIgnoreCase);
        if (text.Contains(letterIn, StringComparison.OrdinalIgnoreCase)) text = text.Replace(" " + letterIn, "", StringComparison.OrdinalIgnoreCase).Replace(letterIn, "", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(text, hideLetter, StringComparison.OrdinalIgnoreCase)) text = NeutralName;
        return text;
    }
}
