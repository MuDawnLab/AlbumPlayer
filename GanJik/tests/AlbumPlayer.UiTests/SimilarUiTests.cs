using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;

namespace AlbumPlayer.UiTests;

/// <summary>Made-up groups of the similar-photo collection (the files are not on any disk).</summary>
static class SimilarMadeUp {
    static SimilarFile File(string path, long size, int width, int height, long modified, string? sha = null, ulong hash = 0) {
        var f = new SimilarFile { Path = path, Folder = PathText.Parent(path)!, Name = PathText.NameOf(path), Size = size, ModifiedFt = modified, Kind = MediaKind.Photo };
        f.Width = width; f.Height = height; f.Sha = sha; f.Hash = hash; f.HasHash = true; f.DatesRead = true;
        return f;
    }

    public static (List<SimilarFile> All, SimilarGroup Exact, SimilarGroup Near) Groups() {
        string far = MadeUpWorld.Root + @"\아주 긴 이름을 가진 폴더 for the summer trip 2024\그 안의 폴더";
        var exact = new SimilarGroup { Exact = true, Files = [
            File(MadeUpWorld.Dogs + @"\강아지 산책.jpg", 2_400_000, 4032, 3024, 132_000_000_000_000_000, "aa"),
            File(far + @"\강아지 산책 (2) 2024 여름 휴가 제주도에서 찍은 아주 긴 이름.jpg", 2_400_000, 4032, 3024, 133_000_000_000_000_000, "aa"),
            File(MadeUpWorld.Root + @"\Downloads\강아지 산책.jpg", 2_400_000, 4032, 3024, 134_000_000_000_000_000, "aa"),
        ] };
        var near = new SimilarGroup { Files = [
            File(MadeUpWorld.Dogs + @"\고양이 원본.jpg", 3_100_000, 4000, 3000, 132_000_000_000_000_000, hash: 0),
            File(MadeUpWorld.Dogs + @"\고양이 작은 사본.jpg", 400_000, 1600, 1200, 133_000_000_000_000_000, hash: 3),
            File(far + @"\고양이 잘린 사본 아주 긴 이름 really-final.webp", 600_000, 3000, 3000, 133_100_000_000_000_000, hash: 5),
            File(MadeUpWorld.Dogs + @"\고양이 워터마크.jpg", 3_000_000, 4000, 3000, 133_200_000_000_000_000, hash: 9),
        ] };
        return (exact.Files.Concat(near.Files).ToList(), exact, near);
    }
}

public partial class FolderWindowTests {
    [Fact]
    public async Task The_similar_page_shows_each_group_on_rows_of_its_own_with_its_buttons_in_the_bottom_row() {
        var world = await MadeUpWorld.Make();
        try {
            app.Run(() => {
                var found = new List<string>();
                var (all, exact, near) = SimilarMadeUp.Groups();
                foreach (var shape in new[] { Usual, new Shape(1280, 672, 100, true, true), new Shape(960, 672, 150, true, true), new Shape(1138, 663, 150, false, true),
                             new Shape(700, 663, 125, true, true), new Shape(560, 663, 100, true, true) }) {
                    AppState.UseForChecks(world.Catalog);
                    var search = world.Catalog.Similar;
                    search.Folders.Clear();
                    search.Folders.Add(MadeUpWorld.Root);
                    search.UseForChecks(all, [exact], [near]);
                    foreach (bool showNear in new[] { false, true }) {
                        search.ShowNear = showNear;
                        var window = Open(world, shape, Place.Similar);
                        int want = showNear ? near.Files.Count : exact.Files.Count;
                        Assert.True(Pump(() => window.Tiles.Tiles.Count == want), $"{shape}: {window.Tiles.Tiles.Count} tiles");
                        Rest(60);
                        string page = "similar photos, " + (showNear ? "nearly the same" : "exact");
                        Inspect(window, shape, found, page);
                        var tiles = window.Tiles.Tiles;
                        if (tiles[0].Similar is not { StartsGroup: true, IsKeep: true }) found.Add($"{shape} {page}: the first tile does not start its group");
                        if (window.Tiles.Layout.PlacementOf(0).Column != 0) found.Add($"{shape} {page}: the group does not start a row");
                        foreach (var button in new[] { window.SimilarLookButton, window.SimilarListButtons[0], window.SimilarListButtons[1], window.SimilarFindButton })
                            if (!button.IsEffectivelyVisible) found.Add($"{shape} {page}: a button of the collection is not in its bar");
                        // The bar above the tiles: nothing sticks out of it, and in a window of 960 or wider it takes two lines at most.
                        var bar = window.SimilarBar;
                        var barBox = InWindow(bar, window);
                        double line = bar.Children.Where(c => c.IsVisible).Max(c => c.Bounds.Height);
                        foreach (var child in bar.Children.Where(c => c.IsVisible)) {
                            var box = InWindow(child, window);
                            if (box.Right > barBox.Right + 0.5 || box.Left < barBox.Left - 0.5) found.Add($"{shape} {page}: something sticks out of the bar ({box.Left:F0}..{box.Right:F0} in {barBox.Left:F0}..{barBox.Right:F0})");
                            if (child is Button b && b.DesiredSize.Width > b.Bounds.Width + 0.5) found.Add($"{shape} {page}: a bar button is too narrow for what it shows");
                        }
                        if (shape.Width >= 960 && bar.Bounds.Height > 2 * line + 3) found.Add($"{shape} {page}: the bar takes {bar.Bounds.Height / line:F1} lines");
                        if (window.Tiles.Bounds.Top < 0 || InWindow(window.Center, window).Top < barBox.Bottom - 0.5) found.Add($"{shape} {page}: the tiles lie under the bar");
                        if (window.FilterButtons.Any(b => b.IsVisible)) found.Add($"{shape} {page}: All / Cover O / Cover X show on the collection");
                        if (window.SimilarTidyButton.IsVisible == showNear) found.Add($"{shape} {page}: [Tidy up] {(showNear ? "shows for nearly the same photos" : "is missing")}");
                        var entries = window.SimilarEntriesForChecks(tiles[1]).Select(e => e.Label).ToList();
                        if (!showNear && !entries.Contains(SimilarTexts.KeepOnly.Now)) found.Add($"{shape}: no [Keep only this one] on an exact copy");
                        if (showNear && !entries.Contains(SimilarTexts.ThisOneDiffers.Now)) found.Add($"{shape}: no [This one is a different photo]");
                        window.OpenSimilarListForChecks();
                        Rest(40);
                        window.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
                }
                // The toolkit keeps hold of the last window closed; a plain one is the last, so no window of ours stays held.
                var plain = new Window();
                plain.Show();
                plain.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(found.Count == 0, string.Join("\n", found.Take(40)));
            });
        } finally { await world.Close(app); }
    }
}

[Collection("headless")]
public class SimilarUiTests(HeadlessFixture app) {
    static readonly (int W, int H)[] Sizes = [(1280, 672), (1138, 663), (960, 672)];

    [Fact]
    public async Task The_compare_window_shows_every_word_and_button_whole() {
        var world = await MadeUpWorld.Make();
        try {
            var problems = app.Run(() => {
                var found = new List<string>();
                var (all, exact, near) = SimilarMadeUp.Groups();
                foreach (int percent in new[] { 100, 150 })
                    foreach (bool korean in new[] { true, false }) {
                        CoverUiTests.Use(percent, korean, world);
                        world.Catalog.Similar.UseForChecks(all, [exact], [near]);
                        var owner = new FolderWindow(world.Catalog, Place.Similar);
                        world.Windows.Add(owner);
                        owner.Show();
                        foreach (var group in new[] { near, exact })
                            foreach (var (w, h) in Sizes) {
                                var window = SimilarCompareWindow.Open(owner, world.Catalog, group, null, null);
                                window.Width = Math.Max(w, window.MinWidth);
                                window.Height = Math.Max(h, window.MinHeight);
                                CoverUiTests.Pump(() => window.ReadyForChecks, 4000);
                                Dispatcher.UIThread.RunJobs();
                                string where = $"compare {(group.Exact ? "exact" : "near")} {w}x{h} text {percent}% {(korean ? "ko" : "en")}";
                                CoverUiTests.NothingCut(window, window.ClientSize, where, found);
                                if (group.Exact) {
                                    if (window.TidyButtonForChecks.IsEnabled) found.Add(where + ": [keep it here] can be pressed before a folder is chosen");
                                } else {
                                    if (window.SlotsForChecks[0] != near.Keep || window.SlotsForChecks[1] == null) found.Add(where + ": the suggested photo is not on the left with another beside it");
                                    window.ToggleInfoForChecks();
                                    Dispatcher.UIThread.RunJobs();
                                    CoverUiTests.NothingCut(window, window.ClientSize, where + " (details)", found);
                                }
                                window.Close();
                                Dispatcher.UIThread.RunJobs();
                            }
                        // The questions it asks.
                        foreach (var ask in new Func<ChoiceWindow>[] {
                            () => new ChoiceWindow(CompareTexts.TitleNear, CompareTexts.CoversQuestion.Format("고양이 잘린 사본 아주 긴 이름 really-final.webp", 3), CompareTexts.CoversQuestionBody.Now, [
                                (1, CompareTexts.MoveCovers.Now, CompareTexts.MoveShape.Now, false), (2, CompareTexts.CoversToBin.Now, CompareTexts.CoversToBinBody.Now, true)],
                                CompareTexts.SameAnswer.Now, CompareTexts.CancelAgain.Now),
                            () => new ChoiceWindow(SimilarTexts.Tidy, SimilarTexts.HowTidy.Format(1234), null, [
                                (1, SimilarTexts.ByFolder.Now, SimilarTexts.ByFolderBody.Now, true), (2, SimilarTexts.Automatically.Now, SimilarTexts.AutomaticallyBody.Now, false)],
                                SimilarTexts.DontAsk.Now, CompareTexts.Cancel.Now),
                        }) {
                            var window = ask();
                            window.Show(owner);
                            Dispatcher.UIThread.RunJobs();
                            CoverUiTests.NothingCut(window, window.ClientSize, $"question {percent}% {(korean ? "ko" : "en")}", found);
                            if (percent <= 100 && window.ClientSize.Height > 663) found.Add($"question {percent}%: {window.ClientSize.Height:F0} tall");
                            window.Close();
                            Dispatcher.UIThread.RunJobs();
                        }
                        owner.Close();
                        world.Windows.Remove(owner);
                        Dispatcher.UIThread.RunJobs();
                    }
                // The toolkit keeps hold of the last window closed; a plain one is the last, so no window of ours stays held.
                var plain = new Window();
                plain.Show();
                plain.Close();
                Dispatcher.UIThread.RunJobs();
                return found;
            });
            Assert.True(problems.Count == 0, problems.Count + " layout problems:\n" + string.Join("\n", problems.Take(40)));
        } finally { await world.Close(app); }
    }
}
