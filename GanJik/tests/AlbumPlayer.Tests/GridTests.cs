namespace AlbumPlayer.Tests;

/// <summary>
/// The old app's way of laying wide covers out, copied line for line from LoveMyShelf\src\GalleryWindow.cs
/// (PadForTest, 2527~2557) and Covers.cs (TakesTwoCells, 44): a flat list with empty slots, where slot p is row
/// p ÷ columns, column p mod columns, and a wide tile is followed by the empty slot it also covers. The new
/// layout must give the very same cells wherever the two overlap.
/// </summary>
static class OldApp {
    public sealed record Photo(int Index, double Aspect, int Family);

    public static bool TakesTwoCells(double aspect, double cell) => aspect > cell * Math.Sqrt(2) + 1e-9;

    public static List<Photo?> PadForTest(List<Photo> list, int columns, Func<Photo, bool> wide, bool fill, out HashSet<int> wideSlots) {
        wideSlots = new HashSet<int>();
        if (columns < 3 || !list.Any(p => p != null && wide(p))) return list.Cast<Photo?>().ToList();
        var padded = new List<Photo?>(list.Count + 16);
        Dictionary<int, int>? familyCounts = null;
        for (int i = 0; i < list.Count; i++) {
            var photo = list[i];
            bool isWide = photo != null && wide(photo);
            if (isWide && padded.Count % columns == columns - 1) {
                Photo? next = fill && i + 1 < list.Count ? list[i + 1] : null;
                Photo? filler = null;
                if (next != null && !wide(next)) {
                    familyCounts ??= list.Where(p => p != null).GroupBy(p => p.Family).ToDictionary(g => g.Key, g => g.Count());
                    var previous = i > 0 ? list[i - 1] : null;
                    bool splitsFamily = previous != null && previous.Family == photo!.Family;
                    if (!splitsFamily && familyCounts[next.Family] == 1) {
                        filler = next;
                        i++;
                    }
                }
                padded.Add(filler);
            }
            if (isWide) wideSlots.Add(padded.Count);
            padded.Add(photo);
            if (isWide) padded.Add(null);
        }
        return padded;
    }
}

public class GridLayoutTests {
    static readonly double[] Shapes = [9.0 / 16, 3.0 / 4, 1.0];

    static GridLayout Layout(double[] aspects, int[] families, int columns, double shape, bool wide = true, bool fill = true,
        int nameLines = 0, byte[]? whole = null, bool[]? newRow = null, double cellWidth = 100) =>
        GridLayout.Compute(new GridInput {
            Aspects = aspects, Families = families, Columns = columns, CellShape = shape, Wide = wide, FillGaps = fill,
            CellWidth = cellWidth, NameLines = nameLines, WholeNameLines = whole, NewRow = newRow,
        });

    // The new layout as the old app's flat list: slot → tile index, -1 for an empty slot (a wide tile's own second
    // cell included), and which slots hold a wide tile.
    static (List<int> Slots, HashSet<int> Wide) Flatten(GridLayout layout) {
        var slots = new List<int>();
        var wide = new HashSet<int>();
        for (int row = 0; row < layout.Rows; row++) {
            int from = row * layout.Columns;
            while (slots.Count < from) slots.Add(-1);
            for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                var placement = layout.Placements[p];
                while (slots.Count < from + placement.Column) slots.Add(-1);
                if (placement.Span > 1) wide.Add(slots.Count);
                slots.Add(placement.Tile);
                for (int k = 1; k < placement.Span; k++) slots.Add(-1);
            }
        }
        return (slots, wide);
    }

    static string Compare(double[] aspects, int[] families, int columns, double shape, bool fill) {
        var photos = aspects.Select((a, i) => new OldApp.Photo(i, a, families[i])).ToList();
        // The old app: an option for wide covers, at least three columns, and the cover wider than cell × √2.
        Func<OldApp.Photo, bool> wide = p => columns >= 3 && OldApp.TakesTwoCells(p.Aspect, shape);
        var old = OldApp.PadForTest(photos, columns, wide, fill, out var oldWide);
        var (slots, newWide) = Flatten(Layout(aspects, families, columns, shape, wide: true, fill: fill));
        var oldSlots = old.Select(p => p?.Index ?? -1).ToList();
        // Empty slots at the very end mean nothing (the old list ends with a wide tile's own second cell).
        while (oldSlots.Count > 0 && oldSlots[^1] == -1) oldSlots.RemoveAt(oldSlots.Count - 1);
        while (slots.Count > 0 && slots[^1] == -1) slots.RemoveAt(slots.Count - 1);
        if (!oldSlots.SequenceEqual(slots))
            return $"columns {columns}, shape {shape:F4}, fill {fill}\n aspects  {string.Join(" ", aspects.Select(a => a.ToString("F3")))}\n families {string.Join(" ", families)}\n old {string.Join(" ", oldSlots)}\n new {string.Join(" ", slots)}";
        if (!oldWide.SetEquals(newWide)) return $"wide slots differ: old {string.Join(",", oldWide.Order())} new {string.Join(",", newWide.Order())}";
        return "";
    }

    [Fact]
    public void Up_to_two_cells_the_layout_is_the_old_apps_cell_for_cell() {
        // The range the two share: covers up to two cells wide (no shape past cell × √6), wide covers on, three or
        // more columns, not the similar-photo collection. Tried: shapes right at the line and a hair on either
        // side, filling on and off, originals whose covers sit together or apart in the list, and 1 to 9 columns.
        var random = new Random(20261129);
        int compared = 0;
        foreach (double shape in Shapes) {
            double line = shape * Math.Sqrt(2), most = shape * Math.Sqrt(6);
            double[] pool = [
                shape * 0.5, shape, line - 1e-6, line - 1e-10, line, line + 1e-10, line + 5e-10, line + 2e-9, line + 1e-6,
                shape * 2, (line + most) / 2, most - 1e-6, most, 0.2, 9.0 / 16, 3.0 / 4, 1, 4.0 / 3, 16.0 / 9 > most ? most : 16.0 / 9,
            ];
            for (int columns = 1; columns <= 9; columns++)
                foreach (bool fill in new[] { true, false })
                    for (int round = 0; round < 700; round++) {
                        int count = random.Next(0, 41);
                        var aspects = new double[count];
                        var families = new int[count];
                        int family = 0;
                        for (int i = 0; i < count; i++) {
                            aspects[i] = Math.Min(pool[random.Next(pool.Length)], most);
                            // Mostly each file is its own original; sometimes a few covers of one original in a
                            // row; sometimes a cover of an original seen earlier (apart in the list).
                            int kind = random.Next(10);
                            if (i > 0 && kind < 3) families[i] = families[i - 1];
                            else if (i > 2 && kind == 3) families[i] = families[random.Next(i)];
                            else families[i] = ++family;
                        }
                        string difference = Compare(aspects, families, columns, shape, fill);
                        Assert.True(difference.Length == 0, difference);
                        compared++;
                    }
        }
        Assert.Equal(3 * 9 * 2 * 700, compared);
    }

    [Fact]
    public void The_old_apps_own_cases_come_out_the_same() {
        // A wide cover landing on the last cell of a row, with the next file free to be pulled in.
        double s = 3.0 / 4, wide = 1.5, tall = 0.6;
        Assert.Equal("", Compare([tall, tall, wide, tall, tall], [1, 2, 3, 4, 5], 3, s, true));
        var layout = Layout([tall, tall, wide, tall, tall], [1, 2, 3, 4, 5], 3, s);
        // Row 0: tiles 0, 1 and the pulled-in 3. Row 1: the wide 2, then 4.
        Assert.Equal([0, 1, 3, 2, -1, 4], Flatten(layout).Slots);
        // Filling off: the cell stays empty.
        Assert.Equal([0, 1, -1, 2, -1, 3, 4], Flatten(Layout([tall, tall, wide, tall, tall], [1, 2, 3, 4, 5], 3, s, fill: false)).Slots);
        // The next file is another cover of some original elsewhere in the list: not pulled in.
        Assert.Equal([0, 1, -1, 2, -1, 3, 4], Flatten(Layout([tall, tall, wide, tall, tall], [1, 2, 3, 1, 5], 3, s)).Slots);
        // The wide cover is the second cover of the original just before it: pulling one in would split them.
        Assert.Equal([0, 1, -1, 2, -1, 3, 4], Flatten(Layout([tall, tall, wide, tall, tall], [1, 2, 2, 4, 5], 3, s)).Slots);
        // The next file is wide itself: not pulled in. (The second wide cover then leaves a gap of its own, which
        // the last file fills.)
        Assert.Equal([0, 1, -1, 2, -1, 4, 3, -1], Flatten(Layout([tall, tall, wide, wide, tall], [1, 2, 3, 4, 5], 3, s)).Slots);
        Assert.Equal("", Compare([tall, tall, wide, wide, tall], [1, 2, 3, 4, 5], 3, s, true));
    }

    [Theory]
    [InlineData(9.0 / 16, 16.0 / 9, 3)]   // a 16:9 video in 9:16 cells fills three cells best (95% of the box)
    [InlineData(9.0 / 16, 4.0 / 3, 2)]    // a 4:3 photo takes two
    [InlineData(3.0 / 4, 16.0 / 9, 2)]    // in 3:4 cells 16:9 takes two
    [InlineData(3.0 / 4, 3.0 / 4, 1)]
    [InlineData(3.0 / 4, 2.4, 3)]
    [InlineData(1.0, 16.0 / 9, 2)]
    [InlineData(1.0, 1.4, 1)]
    [InlineData(1.0, 1.42, 2)]
    [InlineData(1.0, 2.44, 2)]
    [InlineData(1.0, 2.46, 3)]
    [InlineData(1.0, 0.3, 1)]
    public void A_picture_takes_the_number_of_cells_it_fills_best(double cell, double aspect, int expected) {
        Assert.Equal(expected, GridRules.SpanOf(aspect, cell, 5, wide: true));
        // The rule in words: of one, two and three cells, the count whose box the picture fills most; the smaller on a tie.
        int best = 1;
        for (int n = 2; n <= 3; n++)
            if (GridRules.Fill(aspect, n * cell) > GridRules.Fill(aspect, best * cell) + 1e-12) best = n;
        Assert.Equal(best, expected);
    }

    [Fact]
    public void Nothing_is_widened_with_fewer_than_three_columns_or_with_the_option_off() {
        Assert.Equal(1, GridRules.SpanOf(3.0, 0.75, 2, wide: true));
        Assert.Equal(1, GridRules.SpanOf(3.0, 0.75, 1, wide: true));
        Assert.Equal(1, GridRules.SpanOf(3.0, 0.75, 6, wide: false));
        Assert.Equal(3, GridRules.SpanOf(3.0, 0.75, 3, wide: true));
        // A shape that is not known yet (0), or nonsense, takes one cell.
        Assert.Equal(1, GridRules.SpanOf(0, 0.75, 6, wide: true));
        Assert.Equal(1, GridRules.SpanOf(double.NaN, 0.75, 6, wide: true));
        Assert.Equal(1, GridRules.SpanOf(double.PositiveInfinity, 0.75, 6, wide: true));
    }

    [Fact]
    public void A_shape_right_on_the_line_does_not_flicker() {
        foreach (double cell in Shapes) {
            double two = cell * Math.Sqrt(2), three = cell * Math.Sqrt(6);
            Assert.Equal(1, GridRules.SpanOf(two, cell, 6, true));
            Assert.Equal(1, GridRules.SpanOf(two + 5e-10, cell, 6, true));
            Assert.Equal(2, GridRules.SpanOf(two + 2e-9, cell, 6, true));
            Assert.Equal(2, GridRules.SpanOf(three, cell, 6, true));
            Assert.Equal(2, GridRules.SpanOf(three + 5e-10, cell, 6, true));
            Assert.Equal(3, GridRules.SpanOf(three + 2e-9, cell, 6, true));
            // The same answer as the old app's own function at the two-cell line.
            foreach (double a in new[] { two - 1e-9, two, two + 5e-10, two + 2e-9, two + 1e-6 })
                Assert.Equal(OldApp.TakesTwoCells(a, cell), GridRules.SpanOf(a, cell, 6, true) >= 2);
        }
    }

    [Fact]
    public void A_three_cell_tile_leaves_up_to_two_cells_which_are_filled_in_order_without_skipping() {
        double s = 9.0 / 16, three = 16.0 / 9, one = 0.5;
        // Four columns: two tiles, then a three-cell tile that needs a new row. Two cells are left; the next two
        // one-cell tiles are pulled in, in order.
        var filled = Flatten(Layout([one, one, three, one, one, one], [1, 2, 3, 4, 5, 6], 4, s)).Slots;
        Assert.Equal([0, 1, 3, 4, 2, -1, -1, 5], filled);
        // The first that follows qualifies, the second does not (its original has another cover in the list): one
        // cell is filled, the other stays empty, and the tile after it is NOT skipped to.
        var stopped = Flatten(Layout([one, one, three, one, one, one, one], [1, 2, 3, 4, 5, 6, 5], 4, s)).Slots;
        Assert.Equal([0, 1, 3, -1, 2, -1, -1, 4, 5, 6], stopped);
        // A gap of two is never filled with one two-cell tile.
        double two = 1.0;
        Assert.Equal(2, GridRules.SpanOf(two, s, 4, true));
        var notByWide = Flatten(Layout([one, one, three, two, one], [1, 2, 3, 4, 5], 4, s)).Slots;
        Assert.Equal([0, 1, -1, -1, 2, -1, -1, 4, 3, -1], notByWide);   // (the two-cell tile's own gap takes the last file)
        // Filling off: both cells stay empty.
        Assert.Equal([0, 1, -1, -1, 2, -1, -1, 3, 4, 5], Flatten(Layout([one, one, three, one, one, one], [1, 2, 3, 4, 5, 6], 4, s, fill: false)).Slots);
    }

    [Fact]
    public void Every_tile_is_placed_once_inside_its_row_and_none_overlap() {
        var random = new Random(7);
        for (int round = 0; round < 400; round++) {
            int count = random.Next(0, 300), columns = random.Next(1, 12);
            var aspects = Enumerable.Range(0, count).Select(_ => random.NextDouble() < 0.1 ? 0 : 0.2 + random.NextDouble() * 4.5).ToArray();
            var families = Enumerable.Range(0, count).Select(i => random.Next(3) == 0 && i > 0 ? i - 1 : i).ToArray();
            for (int i = 1; i < count; i++) if (families[i] == i - 1) families[i] = families[i - 1];
            var layout = Layout(aspects, families, columns, Shapes[random.Next(3)], fill: random.Next(2) == 0);
            Assert.Equal(count, layout.Count);
            var seen = new HashSet<int>();
            for (int row = 0; row < layout.Rows; row++) {
                Assert.True(layout.RowEnd(row) > layout.RowStart(row), "an empty row");
                int next = 0;
                for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                    var placement = layout.Placements[p];
                    Assert.True(seen.Add(placement.Tile), "a tile placed twice");
                    Assert.True(placement.Column >= next, "tiles overlap");
                    Assert.True(placement.Column + placement.Span <= columns, "a tile hangs out of its row");
                    next = placement.Column + placement.Span;
                    Assert.Equal(row, layout.RowOfTile(placement.Tile));
                    Assert.Equal(placement, layout.PlacementOf(placement.Tile));
                }
            }
            Assert.Equal(count, seen.Count);
        }
    }

    [Fact]
    public void Tiles_keep_the_order_of_the_list_except_those_pulled_into_a_gap() {
        var random = new Random(11);
        for (int round = 0; round < 200; round++) {
            int count = random.Next(1, 200), columns = random.Next(3, 9);
            var aspects = Enumerable.Range(0, count).Select(_ => 0.3 + random.NextDouble() * 3).ToArray();
            var families = Enumerable.Range(0, count).ToArray();
            // With filling off nothing moves at all.
            var plain = Layout(aspects, families, columns, 0.75, fill: false);
            for (int p = 0; p < plain.Count; p++) Assert.Equal(p, plain.Placements[p].Tile);
            // With filling on, a tile is at most two places away from where the list had it (a gap is two cells at most).
            var filled = Layout(aspects, families, columns, 0.75, fill: true);
            for (int p = 0; p < filled.Count; p++) Assert.True(Math.Abs(filled.Placements[p].Tile - p) <= 2);
        }
    }

    [Fact]
    public void Rows_are_one_height_unless_whole_names_are_shown() {
        double[] aspects = [0.75, 0.75, 0.75, 0.75, 0.75, 0.75, 0.75];
        int[] families = [1, 2, 3, 4, 5, 6, 7];
        double picture = GridRules.PictureHeight(100, 0.75);
        var none = Layout(aspects, families, 3, 0.75);
        Assert.Equal(3, none.Rows);
        Assert.Equal(picture, none.RowHeight(0), 9);
        Assert.Equal(picture * 3, none.Height, 9);
        var two = Layout(aspects, families, 3, 0.75, nameLines: 2);
        Assert.Equal(picture + 2 * GridRules.NameLine + GridRules.NamePadding, two.RowHeight(1), 9);
        // Whole names: each row is as tall as its longest name needs, so rows differ.
        byte[] lines = [1, 3, 1, 1, 1, 1, 40];
        var whole = Layout(aspects, families, 3, 0.75, whole: lines);
        Assert.Equal(picture + 3 * GridRules.NameLine + GridRules.NamePadding, whole.RowHeight(0), 9);
        Assert.Equal(picture + 1 * GridRules.NameLine + GridRules.NamePadding, whole.RowHeight(1), 9);
        // One very long name does not make a row a screen tall.
        Assert.Equal(picture + GridRules.MostNameLines * GridRules.NameLine + GridRules.NamePadding, whole.RowHeight(2), 9);
        Assert.Equal(whole.RowTop(2) + whole.RowHeight(2), whole.Height, 9);
        Assert.Equal(1, whole.RowAt(whole.RowTop(1) + 1));
        Assert.Equal(2, whole.RowAt(whole.Height + 500));
        Assert.Equal(0, whole.RowAt(-5));
    }

    [Fact]
    public void A_point_finds_its_tile_and_an_empty_cell_finds_none() {
        double s = 0.75;
        var layout = Layout([0.6, 0.6, 1.5, 0.6], [1, 2, 3, 4], 3, s, fill: false);   // row 0: 0 1 (empty); row 1: 2 2 3
        Assert.Equal(0, layout.TileAt(10, 10));
        Assert.Equal(1, layout.TileAt(150, 10));
        Assert.Equal(-1, layout.TileAt(250, 10));
        double second = layout.RowTop(1) + 5;
        Assert.Equal(2, layout.TileAt(10, second));
        Assert.Equal(2, layout.TileAt(190, second));
        Assert.Equal(3, layout.TileAt(210, second));
        Assert.Equal(-1, layout.TileAt(10, layout.Height + 1));
        Assert.Equal(-1, layout.TileAt(-1, 10));
        var box = layout.BoxOf(2);
        Assert.Equal(new RectD(0, layout.RowTop(1), 200, layout.RowHeight(1)), box);
        // A range drawn over the right half of both rows touches 1 (row 0) and 2, 3 (row 1).
        Assert.Equal([1, 2, 3], layout.TilesIn(new RectD(120, 0, 150, layout.Height)));
    }

    [Fact]
    public void Arrow_keys_walk_naturally_through_tiles_of_mixed_widths() {
        double s = 0.75;
        // Four columns. Row 0: a(1) b(1) c(1) d(1). Row 1: W(2 cells) e(1) f(1). Row 2: g h i j.
        double w = 1.5, n = 0.6;
        var layout = Layout([n, n, n, n, w, n, n, n, n, n, n], Enumerable.Range(1, 11).ToArray(), 4, s);
        Assert.Equal(1, layout.Beside(0, 1));
        Assert.Equal(4, layout.Beside(3, 1));     // from the end of a row to the start of the next
        Assert.Equal(3, layout.Beside(4, -1));
        Assert.Equal(0, layout.Beside(0, -1));    // stays at the very first
        Assert.Equal(10, layout.Beside(10, 1));   // and at the very last
        // Down from b (second column) lands on the wide tile under it; down again comes back to the second column.
        double keep = layout.MiddleX(1);
        Assert.Equal(4, layout.Vertical(1, 1, keep));
        Assert.Equal(8, layout.Vertical(4, 1, keep));
        Assert.Equal(4, layout.Vertical(8, -1, keep));
        Assert.Equal(1, layout.Vertical(4, -1, keep));
        // From a (first column) the same wide tile, and back to the first column.
        Assert.Equal(4, layout.Vertical(0, 1, layout.MiddleX(0)));
        Assert.Equal(7, layout.Vertical(4, 1, layout.MiddleX(0)));
        // Past the top or the bottom nothing moves.
        Assert.Equal(1, layout.Vertical(1, -1, keep));
        Assert.Equal(8, layout.Vertical(8, 1, keep));
        // Under an empty cell at the end of a short last row: the nearest tile of that row.
        var shortLast = Layout([n, n, n, n, n], [1, 2, 3, 4, 5], 4, s);
        Assert.Equal(4, shortLast.Vertical(3, 1, shortLast.MiddleX(3)));
        Assert.Equal(0, layout.FirstTile);
        Assert.Equal(10, layout.LastTile);
    }

    [Fact]
    public void A_group_that_must_start_a_row_does_and_is_never_pulled_into_a_gap() {
        double n = 0.6;
        var layout = Layout([n, n, n, n, n], [1, 2, 3, 4, 5], 4, 0.75, newRow: [false, false, true, false, false]);
        Assert.Equal([0, 1, -1, -1, 2, 3, 4], Flatten(layout).Slots);
        // A wide tile leaves a gap; the tile after it starts a group, so the gap stays.
        var gap = Layout([n, n, n, 1.5, n], [1, 2, 3, 4, 5], 4, 0.75, newRow: [false, false, false, false, true]);
        Assert.Equal([0, 1, 2, -1, 3, -1, -1, -1, 4], Flatten(gap).Slots);
    }

    [Fact]
    public void Columns_follow_the_width_the_tile_size_and_the_cell_shape() {
        // The old app: columns = max(2, floor(width ÷ (size × √(shape ÷ 9:16)))).
        Assert.Equal(10, GridRules.ColumnsFor(1200, 120, 9.0 / 16));
        Assert.Equal(8, GridRules.ColumnsFor(1200, 120, 3.0 / 4));
        Assert.Equal(7, GridRules.ColumnsFor(1200, 120, 1.0));
        Assert.Equal(2, GridRules.ColumnsFor(100, 480, 1.0));
        Assert.Equal((100 - 1) / 0.75 + 1, GridRules.PictureHeight(100, 0.75), 9);
    }

    [Fact]
    public void A_picture_is_fitted_whole_inside_its_box_and_centered() {
        var box = new RectD(10, 20, 200, 100);
        Assert.Equal(new RectD(60, 20, 100, 100), GridRules.FitWhole(1, box));     // a square in a wide box: bands left and right
        Assert.Equal(new RectD(10, 45, 200, 50), GridRules.FitWhole(4, box));      // a panorama: bands above and below
        Assert.Equal(box, GridRules.FitWhole(2, box));
        Assert.Equal(box, GridRules.FitWhole(0, box));                              // shape unknown: the whole box
    }

    [Fact]
    public void A_hundred_thousand_tiles_are_laid_out_in_a_few_milliseconds() {
        var random = new Random(3);
        const int count = 100_000;
        var aspects = new double[count];
        var families = new int[count];
        var lines = new byte[count];
        for (int i = 0; i < count; i++) { aspects[i] = 0.4 + random.NextDouble() * 2.6; families[i] = i; lines[i] = (byte)random.Next(1, 4); }
        // Warm up, then the best of several: a number for the notes, and a loose limit so a slow machine does not fail.
        Layout(aspects, families, 9, 0.75, whole: lines);
        double best = double.MaxValue;
        for (int round = 0; round < 8; round++) {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var layout = Layout(aspects, families, 9, 0.75, whole: lines);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
            Assert.Equal(count, layout.Count);
        }
        Assert.True(best < 60, $"laying out 100,000 tiles took {best:F1} ms");
    }

    [Fact]
    public void Laying_out_stops_when_told_to() {
        var stop = new CancellationTokenSource();
        stop.Cancel();
        var input = new GridInput { Aspects = new double[50_000], Families = new int[50_000], Columns = 5, CellShape = 0.75, CellWidth = 100 };
        Assert.Throws<OperationCanceledException>(() => GridLayout.Compute(input, stop.Token));
    }

    [Fact]
    public void Lines_of_a_name_are_counted_without_laying_text_out_and_never_too_few() {
        var measure = NameMeasure.Rough();
        Assert.Equal(1, measure.Lines("a.jpg", 100));
        Assert.Equal(1, measure.Lines("", 100));
        int lines = measure.Lines(new string('가', 40), 100);
        // 40 wide letters of 11.5 (with the slack) in 100: at most 8 a line, so at least 5 lines.
        Assert.True(lines >= 5 && lines <= 6, lines.ToString());
        Assert.Equal(GridRules.MostNameLines, measure.Lines(new string('가', 4000), 100));
        Assert.True(measure.WidthOf('가') > measure.WidthOf('a'));
    }
}

public sealed class StableGridTests {
    [Fact]
    public void More_scenes_are_inserted_in_place_without_moving_the_prefix_or_interleaving_files() {
        var input = new GridInput { Aspects = [1, 1, 1, 1], Families = [1, 2, 3, 4], Columns = 4, CellShape = 1, CellWidth = 100 };
        var before = GridLayout.Compute(input);
        var after = before.KeepCells([3, 0, 4, 5], 6, (_, at) => at == 1 ? 3 : 1, new Dictionary<int, int> { [0] = 2 });
        Assert.Equal(new[] { 3, 0, 1, 2, 4, 5 }, after.Placements.ToArray().Select(p => p.Tile));
        Assert.Equal(before.BoxOf(0), after.BoxOf(3));
        Assert.Equal(new Placement(1, 0, 3), after.PlacementOf(1));
        Assert.Equal(1, after.RowOfTile(1));
        Assert.Equal(2, after.Beside(1, 1));
        Assert.Equal(4, after.Beside(2, 1));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, 0)]
    [InlineData(3, 1, 0)]
    public void Changed_covers_wrap_whole_without_reordering_or_moving_the_prefix(int changed, int row, int column) {
        var input = new GridInput { Aspects = [1, 1, 1, 1, 1, 1], Families = [1, 2, 3, 4, 5, 6], Columns = 4, CellShape = 1, CellWidth = 100 };
        var before = GridLayout.Compute(input);
        int[] map = [1, 2, 3, 4, 5, 0];
        var after = before.KeepCells(map, 7, (old, _) => old == changed || old == -1 ? 3 : 0);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 0, 6 }, after.Placements.ToArray().Select(p => p.Tile));
        for (int i = 0; i < changed; i++) Assert.Equal(before.BoxOf(i), after.BoxOf(map[i]));
        Assert.Equal(row, after.RowOfTile(map[changed]));
        Assert.Equal(new Placement(map[changed], column, 3), after.PlacementOf(map[changed]));
        Assert.Equal(3, after.PlacementOf(6).Span);
        foreach (var p in after.Placements) {
            Assert.InRange(p.Column + p.Span, 1, after.Columns);
            var box = after.BoxOf(p.Tile);
            Assert.Equal(p.Tile, after.TileAt(box.Right - 1, box.Top + 1));
        }
        var smaller = after.KeepCells([0, 1, 2, 3, 4, 5, 6], 7, (_, i) => i == map[changed] ? 1 : 0);
        Assert.Equal(1, smaller.PlacementOf(map[changed]).Span);
        Assert.Equal(3, smaller.PlacementOf(6).Span);
    }

    [Fact]
    public void Removal_and_addition_respect_the_width_of_each_cover_in_display_order() {
        var input = new GridInput { Aspects = [1, 1, 1, 3, 1], Families = [1, 2, 3, 4, 5], Columns = 4, CellShape = 1, CellWidth = 100 };
        var before = GridLayout.Compute(input);
        var after = before.KeepCells([0, -1, 1, 2, 3], 5, (old, _) => old == -1 ? 3 : 0);
        Assert.Equal(new[] { 0, 1, 3, 2, 4 }, after.Placements.ToArray().Select(p => p.Tile));
        Assert.Equal(3, after.PlacementOf(2).Span);
        Assert.Equal(3, after.PlacementOf(4).Span);
        Assert.Equal(2, after.RowOfTile(4));
    }

    [Fact]
    public void KeepCells() {
        var input = new GridInput { Aspects = [1, 1, 1, 1, 1, 1], Families = [1, 2, 3, 4, 5, 6], Columns = 2, CellShape = 1, CellWidth = 100 };
        var first = GridLayout.Compute(input);
        var after = first.KeepCells([2, 0, -1, -1, 1, -1], 4);
        Assert.Equal(first.BoxOf(0), after.BoxOf(2));
        Assert.Equal(first.BoxOf(2), after.BoxOf(1));
        Assert.Equal(1, after.TileAt(10, first.RowTop(1) + 5));
        Assert.Equal(1, after.Vertical(2, 1, 50));
        Assert.Equal(1, after.RowOfTile(3));
        Assert.Equal(2, after.Rows);
        var again = after.KeepCells([-1, 0, 1, 2], 3);
        Assert.Equal(first.BoxOf(0), again.BoxOf(1));
        Assert.Equal(first.BoxOf(1), again.BoxOf(0));
        Assert.Equal(first.BoxOf(2), again.BoxOf(2));
    }
}
