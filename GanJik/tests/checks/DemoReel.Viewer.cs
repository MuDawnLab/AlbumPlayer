using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class DemoReel {
    // ----- finding what is on screen by its words -----

    static string TextOf(TextBlock t) => t.Text is { Length: > 0 } text ? text
        : t.Inlines is { } inlines ? string.Concat(inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : "";

    static string WordsOf(Control c) => c switch {
        TextBlock t => TextOf(t),
        ContentControl { Content: string s } => s,
        HeaderedSelectingItemsControl { Header: string h } => h,
        _ => "",
    };

    /// <summary>The first visible control under a root whose words (or the tip over it) are these, or start with them.</summary>
    static Control? Find(Visual root, string words, bool start = false) {
        foreach (var v in root.GetVisualDescendants().Prepend(root)) {
            if (v is not Control c || !c.IsEffectivelyVisible || c.Bounds.Width < 1) continue;
            string said = WordsOf(c);
            string tip = ToolTip.GetTip(c) as string ?? "";
            if (Matches(said) || Matches(tip)) return c is TextBlock ? (c.FindAncestorOfType<Button>() as Control ?? c.FindAncestorOfType<MenuItem>() ?? c) : c;
        }
        return null;
        bool Matches(string s) {
            s = s.Trim();
            if (s.Length == 0) return false;
            if (start) return s.StartsWith(words, StringComparison.OrdinalIgnoreCase);
            return string.Equals(s, words, StringComparison.OrdinalIgnoreCase)
                || s.StartsWith(words + "(", StringComparison.OrdinalIgnoreCase) || s.StartsWith(words + " (", StringComparison.OrdinalIgnoreCase);
        }
    }

    static async Task<Control?> FindSoon(Func<Visual?> root, string words, bool start = false, int ms = 6000) {
        Control? found = null;
        await Until(() => root() is { } r && (found = Find(r, words, start)) != null, ms);
        return found;
    }

    static async Task<bool> ClickWords(Visual root, string words, bool start = false, int ms = 500) {
        var c = await FindSoon(() => root, words, start);
        if (c == null) { Say("      not found: " + words); return false; }
        await Click(c, null, ms);
        return true;
    }

    static string HeaderWords(MenuItem item) => item.Header switch {
        string s => s,
        Panel p => string.Join(" ", p.Children.OfType<TextBlock>().OrderBy(t => DockPanel.GetDock(t) == Dock.Right ? 1 : 0).Select(TextOf).Where(t => t.Trim().Length > 0)).Trim(),
        Control c => string.Join(" ", c.GetVisualDescendants().Prepend(c).OfType<TextBlock>().Select(TextOf).Where(t => t.Trim().Length > 0)).Trim(),
        _ => "",
    };

    // Where the playback bar is: a little above the bottom row of buttons of the player.
    static Point BarAt(ViewerWindow viewer, double share) {
        double width = viewer.Bounds.Width, bottom = viewer.Bounds.Height;
        return new Point(12 + (width - 24 - StripWidth(viewer)) * share, bottom - 62);
    }

    static double StripWidth(ViewerWindow viewer) => viewer.StripForChecks.IsEffectivelyVisible ? viewer.StripForChecks.Bounds.Width : 0;

    // ----- 05: a tall video made into a wide thumbnail three cells across -----
    // Files[0]: a tall video. At[0]: the scene (ms).
    static async Task WideTurn(Variant v, string file) {
        string video = Full(v.Files[0]);
        // The album is opened first, behind the player, so its folder is read before the thumbnail changes.
        var album = await OpenAlbum(AlbumPlayer.Core.Place.Folder(Path.GetDirectoryName(video)!), 0, shuffle: false);
        var viewer = await OpenViewer(video, v.At.ElementAtOrDefault(0), paused: true);
        await Glide(viewer, new Point(Wide * 0.45, High * 0.4), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1000);
            await Key(viewer, VK_PERIOD);
            var maker = ViewerWindows.Open_.LastOrDefault() ?? viewer;
            await Until(() => maker.PaneForChecks.IsOn, 8000);
            if (maker != viewer) await Front(maker);
            await Task.Delay(1400);
                        if (!await ClickWords(maker, CoverTexts.RotateQuarter.Now)) maker.Engine!.Command("coverTurnRight");
            await Task.Delay(1400);
            if (!await ClickWords(maker, CoverTexts.ThreeCells.Now)) maker.Engine!.FrameFill(3);
            await Task.Delay(1600);
            await ClickWords(maker, CoverTexts.Save.Now);
            await Task.Delay(1500);
            // The album with the new wide thumbnail.
            await Until(() => !ViewerWindows.Open_.Contains(maker) || !maker.PaneForChecks.IsOn, 15000);
            foreach (var w in ViewerWindows.Open_.ToList()) { w.Close(); }
            await Task.Delay(300);
            album.Activate();
            await Settle(album, 300);
            await Until(() => album.Tiles.IsSettled, 8000);
            int tile = TileOf(album, video);
            if (tile >= 0) album.Tiles.Reveal(tile);
            await Settle(album, 500);
            if (tile >= 0) await GlideToTile(album, tile, 700);
            await Task.Delay(3200);
        }
    }

    // ----- 06: the playback bar's thumbnail follows the pointer, with the time and nothing else -----
    static async Task SeekbarThumb(Variant v, string file) {
        string video = Full(v.Files[0]);
        var viewer = await OpenViewer(video, v.At.ElementAtOrDefault(0), paused: false);
        await Glide(viewer, new Point(Wide * 0.5, High * 0.45), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1300);
            await Glide(viewer, BarAt(viewer, 0.1), 700);
            await Task.Delay(700);
            await Glide(viewer, BarAt(viewer, 0.85), 3800);
            await Task.Delay(500);
            await Glide(viewer, BarAt(viewer, 0.35), 2400);
            await Task.Delay(1000);
            await Glide(viewer, new Point(Wide * 0.5, High * 0.4), 600);
            await Task.Delay(1300);
        }
    }

    // ----- 07: the right-click menu, its submenus with the keys in round caps, and a click on the video closing it -----
    // Files[0]: a video. Files[1..]: the submenus the pointer goes through (their words).
    static async Task ContextMenuScene(Variant v, string file) {
        string video = Full(v.Files[0]);
        var viewer = await OpenViewer(video, v.At.ElementAtOrDefault(0), paused: false);
        await Until(() => viewer.ControlsReadyForChecks, 6000);
        var openAt = new Point(Wide * 0.42, High * 0.3);
        await Glide(viewer, new Point(Wide * 0.3, High * 0.5), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1300);
            await Glide(viewer, openAt, 600);
            await Task.Delay(200);
            Mouse(RIGHTDOWN); await Task.Delay(60); Mouse(RIGHTUP);
            if (!await Until(() => viewer.ControlsForChecks?.MenuForChecks.IsOpen == true, 1500)) viewer.OpenControlsForChecks(Spot(viewer, openAt));
            await Until(() => viewer.ControlsForChecks?.MenuForChecks.IsOpen == true, 4000);
            await Task.Delay(900);
            var menu = viewer.ControlsForChecks!;
            foreach (string sub in v.Files.Skip(1)) {
                var line = menu.MenuForChecks.Items.OfType<MenuItem>().FirstOrDefault(i => HeaderWords(i).StartsWith(sub, StringComparison.OrdinalIgnoreCase));
                if (line == null || !line.IsEffectivelyVisible) { Say("      no menu line: " + sub); continue; }
                await Glide(line, new Point(line.Bounds.Width * 0.35, line.Bounds.Height / 2), 500);
                await Task.Delay(1500);
                // Down the submenu a little, over its lines and their keys.
                if (line.IsSubMenuOpen && line.Items.OfType<MenuItem>().Where(i => i.IsEffectivelyVisible).Take(4).ToList() is { Count: > 0 } inner) {
                    await Glide(inner[0], new Point(inner[0].Bounds.Width * 0.5, inner[0].Bounds.Height / 2), 500);
                    foreach (var item in inner.Skip(1)) { await Task.Delay(450); await Glide(item, new Point(item.Bounds.Width * 0.5, item.Bounds.Height / 2), 300); }
                    await Task.Delay(900);
                    await Glide(line, new Point(line.Bounds.Width * 0.35, line.Bounds.Height / 2), 400);
                }
            }
            await Task.Delay(600);
            // A click on the video: the menu closes, the video goes on.
            await Glide(viewer, new Point(Wide * 0.2, High * 0.55), 700);
            await Task.Delay(200);
            Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
            await Task.Delay(2600);
        }
    }

    // ----- 08–10: brightness types side by side, each from 0 to +90 and back -----
    // Files[0]: a video. Files[1..]: the types (Soft, Dark, Clean, Even, Sheet). At[0]: the scene.
    static async Task Curves(Variant v, string file) {
        string video = Full(v.Files[0]);
        var styles = v.Files.Skip(1).Select(Enum.Parse<LightStyle>).ToList();
        var viewer = await OpenViewer(video, v.At.ElementAtOrDefault(0), paused: true);
        await Glide(viewer, new Point(Wide * 0.95, High * 0.3), 200);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Task.Delay(1000);
            await Key(viewer, VK_5);
            await Task.Delay(1300);
            foreach (var style in styles) {
                for (int i = 0; i < 6 && viewer.Status.Style != style; i++) {
                    await Key(viewer, VK_4);
                    await Until(() => viewer.Status.Style == style, 700);
                }
                await Task.Delay(1100);
                for (int i = 0; i < 30; i++) { await Key(viewer, VK_E, 30); await Task.Delay(25); }
                await Task.Delay(1800);
                for (int i = 0; i < 30; i++) { await Key(viewer, VK_W, 30); await Task.Delay(10); }
                await Task.Delay(900);
            }
            await Task.Delay(600);
        }
    }
}
