namespace AlbumPlayer.Core;

/// <summary>The rules of the grid that are plain numbers: how many cells a picture takes and how many cells fit.</summary>
public static class GridRules {
    public const int MostSpan = 3;
    /// <summary>Tile sizes the person can pick ("cover size"): the width a cell aims for, in screen units.</summary>
    public const int SmallestTile = 60, LargestTile = 480, DefaultTile = 120;
    public static readonly IReadOnlyList<int> NamedSizes = [88, 120, 164, 220];
    /// <summary>The old 9:16 cell the sizes were first meant for; other shapes are made a little wider so a tile
    /// keeps about the same size on screen whatever its shape.</summary>
    public const double TallShape = 9.0 / 16;
    /// <summary>One pixel between tiles.</summary>
    public const double Gap = 1;
    /// <summary>The name under a tile.</summary>
    public const double NameFont = 11.5, NameLine = 16, NamePadding = 5;
    /// <summary>One very long name must not make a row a screen tall.</summary>
    public const int MostNameLines = 12;
    /// <summary>How many places further on in the list an original may stand and still come first when places are swapped to fill
    /// the end of a row: one or two; in a shuffled order, which means nothing, more.</summary>
    public const int NearReach = 2, ShuffledReach = 48, MostReach = 48;

    static readonly double Root2 = Math.Sqrt(2), Root6 = Math.Sqrt(6);

    /// <summary>
    /// How many cells side by side (1 to 3) a picture of this shape takes: the number at which it fills its box
    /// best when fitted whole. A box of n cells has the shape n·cell, and a picture of shape a fills
    /// min(a ÷ (n·cell), (n·cell) ÷ a) of it; the best n changes at a = cell·√2 (two cells) and cell·√6 (three).
    /// The two-cell point is the old app's (Covers.TakesTwoCells), with the same tiny margin so a shape exactly on
    /// the line never flickers. With fewer than three cells in a row nothing is widened, as before.
    /// </summary>
    public static int SpanOf(double aspect, double cellShape, int columns, bool wide) {
        if (!wide || columns < MostSpan || !(aspect > 0) || double.IsInfinity(aspect)) return 1;
        if (aspect > cellShape * Root6 + 1e-9) return 3;
        if (aspect > cellShape * Root2 + 1e-9) return 2;
        return 1;
    }

    /// <summary>How much of a box a picture fills when fitted whole inside it (0..1).</summary>
    public static double Fill(double aspect, double box) => aspect > box ? box / aspect : aspect / box;

    /// <summary>A picture that would leave only a thin line of its cells empty is drawn so much bigger that it fills them:
    /// of all of it at most this part is not seen then (16:9 and 16:10 in three 9:16 cells).</summary>
    public const double MostCut = 0.06;

    /// <summary>Is a picture of this shape drawn that way in cells of this shape (how many there are, times the shape of one)? Only
    /// shapes are compared, so it is the same at any size of the window.</summary>
    public static bool Fills(double aspect, double cells) => aspect > 0 && cells > 0 && Fill(aspect, cells) >= 1 - MostCut;

    /// <summary>What has no thumbnail yet fills its cells too, as long as no more of it is lost than an ordinary shape
    /// loses at most in the cells it takes: at the shape where one cell becomes two, 1 − 1/√2 (29.3%). What is longer than
    /// that (a webtoon, a long screenshot, a panorama) is shown whole.</summary>
    public static readonly double MostCutPlain = 1 - 1 / Math.Sqrt(2);

    /// <summary>Of what is cut off above and below such a picture, this part is cut off above: faces are in the upper part.
    /// (Left and right the same is cut off on both sides.)</summary>
    public const double PlainTop = 0.25;

    /// <summary>The same question for a tile that may have no thumbnail (<paramref name="plain"/>: it has none, and the person
    /// has such tiles fill their cells).</summary>
    public static bool Fills(double aspect, double cells, bool plain) =>
        plain ? aspect > 0 && cells > 0 && Fill(aspect, cells) >= 1 - MostCutPlain - 1e-6 : Fills(aspect, cells);

    /// <summary>How much of its cells a picture takes up as it is drawn (0..1).</summary>
    public static double Shown(double aspect, double cells) => Fills(aspect, cells) ? 1 : Fill(aspect, cells);

    /// <summary>The part of the picture that is seen when it fills a box, in parts of it (0..1): the middle, as much off one side as
    /// off the other.</summary>
    public static RectD SeenPart(double aspect, double box) => SeenPart(aspect, box, 0.5);

    /// <summary>The same, with this part of what is not seen above and below being above (0.5: the middle).</summary>
    public static RectD SeenPart(double aspect, double box, double top) =>
        aspect > box ? new RectD((1 - box / aspect) / 2, 0, box / aspect, 1) : new RectD(0, (1 - aspect / box) * top, 1, aspect / box);

    /// <summary>The room all of the picture takes when it fills a box: past it on two sides.</summary>
    public static RectD FillWhole(double aspect, RectD box) {
        double width = Math.Max(box.Width, box.Height * aspect), height = Math.Max(box.Height, box.Width / aspect);
        return new RectD(box.X - (width - box.Width) / 2, box.Y - (height - box.Height) / 2, width, height);
    }

    /// <summary>Cells in a row for this width (both in screen units): at least two.</summary>
    public static int ColumnsFor(double width, double tileSize, double cellShape) =>
        Math.Max(2, (int)Math.Floor(width / (tileSize * Math.Sqrt(cellShape / TallShape))));

    /// <summary>The height of the picture part of a row: the cell keeps its shape, the one-pixel gap aside.</summary>
    public static double PictureHeight(double cellWidth, double cellShape) => (cellWidth - Gap) / cellShape + Gap;

    /// <summary>The box a picture is drawn in when fitted whole inside a cell box: centered, nothing cut.</summary>
    public static RectD FitWhole(double aspect, RectD box) {
        if (!(aspect > 0) || box.IsEmpty) return box;
        double boxAspect = box.Width / box.Height;
        if (aspect > boxAspect) {
            double height = box.Width / aspect;
            return new RectD(box.X, box.Y + (box.Height - height) / 2, box.Width, height);
        }
        double width = box.Height * aspect;
        return new RectD(box.X + (box.Width - width) / 2, box.Y, width, box.Height);
    }
}

/// <summary>Where one tile sits: which tile of the list, its first column, and how many cells it takes.</summary>
public readonly record struct Placement(int Tile, int Column, int Span) {
    /// <summary>Where it takes another number of cells than its shape asks for (<see cref="GridInput.Crop"/>): the number its shape asks
    /// for. 0: it takes that number.</summary>
    public int Natural { get; init; }
    /// <summary>It was made narrower or wider to fill the end of its row.</summary>
    public bool Fitted => Natural > 0 && Natural != Span;
}

/// <summary>What the layout is worked out from. Arrays, so a hundred thousand tiles are a few passes over numbers.</summary>
public sealed class GridInput {
    /// <summary>Width over height of each tile; 0 while not known (it takes one cell).</summary>
    public required double[] Aspects { get; init; }
    /// <summary>The same number for tiles of one original, in the order of the list.</summary>
    public required int[] Families { get; init; }
    /// <summary>Tiles that must start a row of their own (each group of the similar-photo collection); null for none.</summary>
    public bool[]? NewRow { get; init; }
    public required int Columns { get; init; }
    public required double CellShape { get; init; }
    public bool Wide { get; init; } = true;
    public bool FillGaps { get; init; } = true;
    /// <summary>With <see cref="Reach"/> 0: a wide tile that does not fit at the end of a row is made as narrow as the cells left there,
    /// or the tile before it as wide as the row, whichever keeps more of its picture (see <see cref="GridPacking"/>). Over
    /// <see cref="FillGaps"/>.</summary>
    public bool Crop { get; init; }
    /// <summary>Over 0: the ends of rows are filled by swapping places, an original coming at most so many places sooner (see
    /// <see cref="GridPacking"/>). 0: the order of the list stays, and <see cref="Crop"/> or <see cref="FillGaps"/> says what becomes of the empty cells.</summary>
    public int Reach { get; init; }
    public required double CellWidth { get; init; }
    /// <summary>Lines of name under each tile: 0, 1 or 2 for every row alike.</summary>
    public int NameLines { get; init; }
    /// <summary>"Whole name": the lines each tile's name needs in one cell (rows then differ in height); null otherwise.</summary>
    public byte[]? WholeNameLines { get; init; }

    public int Count => Aspects.Length;
}

/// <summary>
/// The grid, laid out: which tile is in which cell of which row (<see cref="GridPacking"/>), and where each row starts. It never
/// changes once made. Working it out is a pass over numbers; the screen swaps a finished one in and draws only the rows in view.
/// </summary>
public sealed class GridLayout {
    public static readonly GridLayout Empty = Compute(new GridInput { Aspects = [], Families = [], Columns = 1, CellShape = 1, CellWidth = 1 });

    readonly GridPacking packing;
    readonly Placement[] placements;
    readonly int[] rowStart;        // rows + 1 entries: the first placement of each row
    readonly double[] rowTop;       // rows + 1 entries: where each row starts; the last is the whole height
    readonly int[] placementOfTile; // tile → its placement

    public int Columns => packing.Columns;
    public double CellWidth { get; }
    public double PictureHeight { get; }
    public int Rows => rowStart.Length - 1;
    public int Count => placements.Length;
    public double Height => rowTop[^1];
    public ReadOnlySpan<Placement> Placements => placements;

    /// <summary>The rows of a packing, at this size of the cells.</summary>
    /// <param name="nameLines">Lines of name under each tile: 0, 1 or 2 for every row alike.</param>
    /// <param name="wholeNameLines">"Whole name": the lines each tile's name needs in one cell; null otherwise.</param>
    public GridLayout(GridPacking packing, double cellWidth, double cellShape, int nameLines, byte[]? wholeNameLines) {
        this.packing = packing;
        placements = packing.Placements;
        rowStart = packing.RowStart;
        placementOfTile = packing.PlacementOfTile;
        CellWidth = cellWidth;
        PictureHeight = GridRules.PictureHeight(cellWidth, cellShape);
        // Where each row starts. Rows are the same height unless whole names are shown.
        int rows = rowStart.Length - 1;
        rowTop = new double[rows + 1];
        double fixedStrip = nameLines > 0 ? nameLines * GridRules.NameLine + GridRules.NamePadding : 0;
        double top = 0;
        for (int row = 0; row < rows; row++) {
            rowTop[row] = top;
            double strip = fixedStrip;
            if (wholeNameLines != null) {
                int most = 1;
                for (int p = rowStart[row]; p < rowStart[row + 1]; p++) most = Math.Max(most, wholeNameLines[placements[p].Tile]);
                strip = Math.Min(most, GridRules.MostNameLines) * GridRules.NameLine + GridRules.NamePadding;
            }
            top += PictureHeight + strip;
        }
        rowTop[rows] = top;
    }

    public static GridLayout Compute(GridInput input, CancellationToken stop = default) =>
        new(GridPacking.Make(input, stop), input.CellWidth, input.CellShape, input.NameLines, input.WholeNameLines);

    /// <summary>Keep the displayed order. A removal or a new width only reflows the affected suffix.</summary>
    /// <param name="changes">Old tile index to new index, or -1 for a removal.</param>
    /// <param name="count">Number of tiles after the change.</param>
    /// <param name="newSpan">Old index (-1 for an addition), new index → requested width, or 0 to keep the old placement.</param>
    /// <param name="through">New index to the last consecutive index that joins it in this position.</param>
    public GridLayout KeepCells(int[] changes, int count, Func<int, int, int>? newSpan = null, IReadOnlyDictionary<int, int>? through = null) =>
        new(this, changes, count, newSpan, through);

    GridLayout(GridLayout prior, int[] changes, int count, Func<int, int, int>? newSpan, IReadOnlyDictionary<int, int>? through) {
        packing = prior.packing;
        CellWidth = prior.CellWidth;
        PictureHeight = prior.PictureHeight;
        placements = new Placement[count];
        placementOfTile = new int[count];
        Array.Fill(placementOfTile, -1);
        var starts = new List<int>(prior.Rows + 1);
        int at = 0, column = 0;
        bool compact = false;
        void Put(int tile, int span, bool startRow, int natural = 0) {
            if (startRow || column + span > Columns || at == 0) {
                starts.Add(at);
                column = 0;
            }
            placementOfTile[tile] = at;
            placements[at++] = new Placement(tile, column, span) { Natural = natural };
            column += span;
        }
        for (int row = 0; row < prior.Rows; row++) {
            for (int p = prior.RowStart(row); p < prior.RowEnd(row); p++) {
                var before = prior.placements[p];
                int tile = changes[before.Tile];
                if (tile < 0) { compact = true; continue; }
                if (!compact) column = before.Column;
                int requested = newSpan?.Invoke(before.Tile, tile) ?? 0;
                int span = requested > 0 ? Math.Min(Columns, requested) : before.Span;
                Put(tile, span, !compact && p == prior.RowStart(row), requested > 0 ? 0 : before.Natural);
                if (span != before.Span) compact = true;
                if (through != null && through.TryGetValue(tile, out int last)) {
                    compact = true;
                    for (int j = tile + 1; j <= last; j++)
                        Put(j, Math.Clamp(newSpan?.Invoke(-1, j) ?? 1, 1, Columns), false);
                }
            }
        }
        for (int tile = 0; tile < count; tile++)
            if (placementOfTile[tile] < 0) Put(tile, Math.Clamp(newSpan?.Invoke(-1, tile) ?? 1, 1, Columns), false);
        starts.Add(count);
        rowStart = starts.ToArray();
        rowTop = new double[rowStart.Length];
        int shared = Math.Min(Rows, prior.Rows);
        Array.Copy(prior.rowTop, rowTop, shared + 1);
        for (int row = shared; row < Rows; row++) rowTop[row + 1] = rowTop[row] + prior.RowHeight(prior.Rows - 1);
    }

    // ----- reading it -----

    public int RowStart(int row) => rowStart[row];
    public int RowEnd(int row) => rowStart[row + 1];
    public double RowTop(int row) => rowTop[row];
    public double RowHeight(int row) => rowTop[row + 1] - rowTop[row];
    /// <summary>The height of the name strip of a row.</summary>
    public double NameStrip(int row) => RowHeight(row) - PictureHeight;

    /// <summary>The row at this height; clamped to the first and last row. -1 when there are no rows.</summary>
    public int RowAt(double y) {
        int rows = Rows;
        if (rows == 0) return -1;
        if (y <= 0) return 0;
        int low = 0, high = rows - 1;
        while (low < high) {
            int middle = (low + high + 1) / 2;
            if (rowTop[middle] <= y) low = middle; else high = middle - 1;
        }
        return low;
    }

    public int RowOfPlacement(int placement) {
        int low = 0, high = Rows - 1;
        while (low < high) {
            int middle = (low + high + 1) / 2;
            if (rowStart[middle] <= placement) low = middle; else high = middle - 1;
        }
        return low;
    }

    /// <summary>Where a tile comes in the order on screen: from the left of the first row to the right of the last.</summary>
    public int IndexOf(int tile) => placementOfTile[tile];
    public Placement PlacementOf(int tile) => placements[placementOfTile[tile]];
    public int RowOfTile(int tile) => RowOfPlacement(placementOfTile[tile]);

    /// <summary>The whole box of a tile (picture and name strip), in the grid's own units.</summary>
    public RectD BoxOf(int tile) {
        int placement = placementOfTile[tile];
        int row = RowOfPlacement(placement);
        var p = placements[placement];
        return new RectD(p.Column * CellWidth, rowTop[row], p.Span * CellWidth, RowHeight(row));
    }

    /// <summary>The tile at a point, or -1 for an empty cell or outside.</summary>
    public int TileAt(double x, double y) {
        if (y < 0 || y >= Height || x < 0 || Rows == 0) return -1;
        int row = RowAt(y);
        for (int p = rowStart[row]; p < rowStart[row + 1]; p++) {
            var placement = placements[p];
            if (x >= placement.Column * CellWidth && x < (placement.Column + placement.Span) * CellWidth) return placement.Tile;
        }
        return -1;
    }

    /// <summary>Tiles whose box touches a rectangle (for drawing a range with the mouse), in grid order.</summary>
    public List<int> TilesIn(RectD area) {
        var found = new List<int>();
        if (Rows == 0) return found;
        int first = RowAt(area.Top), last = RowAt(area.Bottom);
        for (int row = first; row <= last; row++) {
            if (rowTop[row + 1] <= area.Top || rowTop[row] >= area.Bottom) continue;
            for (int p = rowStart[row]; p < rowStart[row + 1]; p++) {
                var placement = placements[p];
                double left = placement.Column * CellWidth, right = (placement.Column + placement.Span) * CellWidth;
                if (right > area.Left && left < area.Right) found.Add(placement.Tile);
            }
        }
        return found;
    }

    // ----- arrow keys -----

    /// <summary>The tile before or after this one in grid order (left and right arrows), or the same at an end.</summary>
    public int Beside(int tile, int step) {
        int placement = Math.Clamp(placementOfTile[tile] + step, 0, placements.Length - 1);
        return placements[placement].Tile;
    }

    /// <summary>
    /// The tile above or below: the one in the next row that lies under the same horizontal place. Tiles differ in
    /// width, so the place kept is a point (<paramref name="keepX"/>, the middle of the tile the walk began on),
    /// and moving up and down a column of mixed tiles comes back to where it started.
    /// </summary>
    public int Vertical(int tile, int step, double keepX) {
        int row = RowOfTile(tile) + step;
        while (step != 0 && row >= 0 && row < Rows && rowStart[row] == rowStart[row + 1]) row += step;
        if (row < 0 || row >= Rows) return tile;
        int best = -1;
        double bestDistance = double.MaxValue;
        for (int p = rowStart[row]; p < rowStart[row + 1]; p++) {
            var placement = placements[p];
            double left = placement.Column * CellWidth, right = (placement.Column + placement.Span) * CellWidth;
            double distance = keepX < left ? left - keepX : keepX >= right ? keepX - right + 0.001 : 0;
            if (distance < bestDistance) { bestDistance = distance; best = placement.Tile; }
        }
        return best < 0 ? tile : best;
    }

    public double MiddleX(int tile) {
        var p = PlacementOf(tile);
        return (p.Column + p.Span / 2.0) * CellWidth;
    }

    public int FirstTile => placements.Length > 0 ? placements[0].Tile : -1;
    public int LastTile => placements.Length > 0 ? placements[^1].Tile : -1;

    /// <summary>The first tile of the row a page above or below (PageUp / PageDown).</summary>
    public int PageFrom(int tile, double pageHeight, int direction, double keepX) {
        int row = RowOfTile(tile);
        double target = rowTop[row] + direction * pageHeight;
        int to = Math.Clamp(RowAt(Math.Clamp(target, 0, Math.Max(0, Height - 1))), 0, Rows - 1);
        if (to == row) to = Math.Clamp(row + direction, 0, Rows - 1);
        if (to == row) return tile;
        // Land on the tile under the kept place in that row.
        while (direction != 0 && to >= 0 && to < Rows && rowStart[to] == rowStart[to + 1]) to += direction;
        if (to < 0 || to >= Rows || rowStart[to] == rowStart[to + 1]) return tile;
        int from = placements[rowStart[to]].Tile;
        return Vertical(from, 0, keepX);
    }
}

/// <summary>
/// How many lines a file name needs in a cell, from a table of character widths (measured once from the font):
/// a hundred thousand names are counted without laying any text out. It errs a little on the wide side, so a
/// name is never given fewer lines than it needs.
/// </summary>
public sealed class NameMeasure {
    readonly double[] ascii;     // widths of characters 32..126 at the name's font size
    readonly double wide;        // Hangul, Han, kana, full-width
    readonly double other;       // anything else
    public const double Slack = 1.04;

    public NameMeasure(double[] asciiWidths, double wideWidth, double otherWidth) {
        ascii = asciiWidths; wide = wideWidth; other = otherWidth;
    }

    /// <summary>A stand-in when no font can be asked (tests): every Latin letter 6.2 wide, every wide one 11.5.</summary>
    public static NameMeasure Rough(double fontSize = GridRules.NameFont) {
        var widths = new double[95];
        Array.Fill(widths, fontSize * 0.54);
        return new NameMeasure(widths, fontSize, fontSize * 0.6);
    }

    public double WidthOf(char c) =>
        c >= 32 && c <= 126 ? ascii[c - 32] :
        (c >= 0x1100 && c <= 0x11FF) || (c >= 0x2E80 && c <= 0xA4CF) || (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFF60) ? wide : other;

    /// <summary>Lines the name takes in this width, breaking anywhere a line is full (names have few spaces).</summary>
    public int Lines(string name, double room) {
        if (room <= 0) return 1;
        int lines = 1;
        double used = 0;
        foreach (char c in name) {
            double width = WidthOf(c) * Slack;
            if (used + width > room && used > 0) { lines++; used = 0; }
            used += width;
        }
        return Math.Min(lines, GridRules.MostNameLines);
    }
}
