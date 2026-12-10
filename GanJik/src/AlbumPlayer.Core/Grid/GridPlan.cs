using System.Collections.Concurrent;

namespace AlbumPlayer.Core;

/// <summary>
/// The tiles of a page as numbers, with the packings made of them so far: while the window's edge is dragged only a new
/// number of columns has anything worked out again. Its work may run on any thread; it never changes what it was made of.
/// </summary>
public sealed class GridPlan {
    const int MostKept = 4;

    readonly double[] aspects;
    readonly int[] families;
    readonly bool[]? newRow;
    readonly double cellShape;
    readonly bool wide, fill, crop;
    readonly int reach;
    readonly ConcurrentDictionary<int, GridPacking> packings = new();
    readonly ConcurrentDictionary<int, int> empties = new();

    /// <summary>How many of the tiles have a known shape.</summary>
    public int Known { get; }
    public int Unknown => aspects.Length - Known;
    /// <summary>How many originals the tiles are of.</summary>
    public int Originals { get; }

    /// <param name="crop">The ends of rows are cut to fit (<see cref="GridInput.Crop"/>).</param>
    public GridPlan(double[] aspects, int[] families, bool[]? newRow, double cellShape, bool wide, bool fill, int reach, bool crop = false) {
        this.aspects = aspects; this.families = families; this.newRow = newRow;
        this.cellShape = cellShape; this.wide = wide; this.fill = fill; this.reach = reach; this.crop = crop;
        for (int i = 0; i < aspects.Length; i++) {
            if (aspects[i] > 0) Known++;
            if (i == 0 || families[i] != families[i - 1]) Originals++;
        }
    }

    /// <summary>May the number of columns be one more or one less than the tile size gives?</summary>
    public bool ChoosesColumns => reach > 0 && newRow == null && wide;

    public bool IsOf(double[] otherAspects, int[] otherFamilies, bool[]? otherNewRow, double shape, bool otherWide, bool otherFill, int otherReach, bool otherCrop = false) =>
        cellShape == shape && wide == otherWide && fill == otherFill && reach == otherReach && crop == otherCrop &&
        aspects.AsSpan().SequenceEqual(otherAspects) && families.AsSpan().SequenceEqual(otherFamilies) &&
        (newRow == null ? otherNewRow == null : otherNewRow != null && newRow.AsSpan().SequenceEqual(otherNewRow));

    GridInput Input(int columns, double[] shapes, int[] originals, bool[]? rows) => new() {
        Aspects = shapes, Families = originals, NewRow = rows, Columns = columns, CellShape = cellShape, Wide = wide, FillGaps = fill, Crop = crop, Reach = reach, CellWidth = 1,
    };

    /// <summary>The packing for so many columns when it was made before; null otherwise.</summary>
    public GridPacking? Ready(int columns) => packings.GetValueOrDefault(columns);

    public GridPacking Packing(int columns, CancellationToken stop = default) {
        if (packings.TryGetValue(columns, out var made)) return made;
        made = GridPacking.Make(Input(columns, aspects, families, newRow), stop);
        if (packings.Count >= MostKept) packings.Clear();
        return packings[columns] = made;
    }

    // The cells that would be left empty. Files whose shape is not known yet do not count: they would fill any cell.
    int Empties(int columns, CancellationToken stop) {
        if (empties.TryGetValue(columns, out int count)) return count;
        if (Unknown == 0) count = Packing(columns, stop).Empty;
        else {
            var shapes = new double[Known];
            var originals = new int[Known];
            for (int i = 0, at = 0; i < aspects.Length; i++) if (aspects[i] > 0) { shapes[at] = aspects[i]; originals[at++] = families[i]; }
            count = GridPacking.Make(Input(columns, shapes, originals, null), stop).EmptyBefore(2);
        }
        return empties[columns] = count;
    }

    /// <summary>
    /// The number of columns that leaves the fewest cells empty: this many, one less (the tiles are a little bigger) or one
    /// more. Equal: the one that shows now, then this one, then the one with the bigger tiles. Never so few that a wide
    /// tile would take fewer cells.
    /// </summary>
    /// <param name="now">The number that shows now for this one; 0 when none does.</param>
    public int Choose(int columns, int now, CancellationToken stop = default) {
        if (!ChoosesColumns || columns < GridRules.MostSpan) return columns;
        int best = columns, fewest = int.MaxValue;
        Span<int> tries = [now, columns, columns - 1, columns + 1];
        foreach (int one in tries) {
            if (one < GridRules.MostSpan || Math.Abs(one - columns) > 1) continue;
            int empty = Empties(one, stop);
            if (empty < fewest) { fewest = empty; best = one; }
            if (empty == 0) break;
        }
        return best;
    }
}
