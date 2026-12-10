namespace AlbumPlayer.Core;

/// <summary>
/// Which tile is in which cell of which row, in numbers of cells alone: how wide a cell is on screen does not come into
/// it, so while the window's edge is dragged and the number of columns stays the same, the same packing is used again.
///
/// Rows fill from the left in the order of the list. A wide tile that does not fit in what is left of a row would leave
/// cells empty there. What is done about that:
///
/// <b>Places are swapped</b> (<see cref="GridInput.Reach"/> over 0). Only around such a row another tile comes first: the covers of
/// one original may come in another order among themselves, and an original may come before one that stands at most
/// "reach" places before it in the list. The covers of one original are never taken apart, no tile is made smaller or
/// cut, and as long as no cell would be left empty nothing is moved. A row is looked through from its end backward (what
/// moves is as near to its end as can be), and of the ways to fill it one is taken after which the next row can be filled
/// too. If none of the ways fills it, the full rows right before it (a few) may be filled another way; more than that is
/// not looked at, so a file that comes or goes moves nothing further up. The first cover of an original stays the leftmost
/// of its covers; only where a row can't be filled that way may another one of them come before it.
///
/// <b>The next file comes in</b> (<see cref="GridInput.FillGaps"/>, the old app's way): the empty cells are filled with the very
/// next tiles of the list, one cell each and in order, as long as each is a one-cell tile whose original has no other
/// tile anywhere in the list, and the wide tile is not a cover of the same original as the tile just before it (pulling
/// one in would then split that original's covers). The first tile that does not qualify ends the filling: nothing is
/// skipped to reach a later one.
///
/// <b>Cut to fit</b> (<see cref="GridInput.Crop"/>): nothing moves. Either the wide tile is made as narrow as the
/// cells left (a), or the tile right before them as wide as the rest of the row and the wide one goes to the next (b):
/// the one that keeps more of its picture, min(a, b) ÷ max(a, b) with a the picture's width over height and b that of
/// the cells it is given; equal, (a). The same part of a box is filled when a picture is shown whole in it, so the
/// same number chooses for what is drawn whole (a thumbnail, a very long one). How each is drawn is the screen's (<see
/// cref="Placement.Fitted"/>).
///
/// <b>Neither</b>: the cells stay empty.
/// </summary>
public sealed class GridPacking {
    internal readonly Placement[] Placements;
    internal readonly int[] RowStart;        // rows + 1 entries: the first placement of each row
    internal readonly int[] PlacementOfTile; // tile → its placement

    public int Columns { get; }
    public int Count => Placements.Length;
    public int Rows => RowStart.Length - 1;
    /// <summary>Cells left empty at the ends of rows, the last row aside.</summary>
    public int Empty { get; }

    /// <summary>The same without the last so many rows (at the end of a part of a list there is nothing left to fill a row with).</summary>
    public int EmptyBefore(int lastRows) {
        int empty = 0;
        for (int row = 0; row < Rows - lastRows; row++) {
            var last = Placements[RowStart[row + 1] - 1];
            empty += Columns - last.Column - last.Span;
        }
        return empty;
    }

    GridPacking(int columns, Placement[] placements, int[] rowStart, int[] placementOfTile, int empty) {
        Columns = columns; Placements = placements; RowStart = rowStart; PlacementOfTile = placementOfTile; Empty = empty;
    }

    public static GridPacking Make(GridInput input, CancellationToken stop = default) {
        int count = input.Count, columns = Math.Max(1, input.Columns);
        if (count == 0) return new GridPacking(columns, [], [0], [], 0);
        bool anyWide = false;
        var span = new byte[count];
        for (int i = 0; i < count; i++) {
            span[i] = (byte)GridRules.SpanOf(input.Aspects[i], input.CellShape, columns, input.Wide);
            if (span[i] > 1) anyWide = true;
        }
        var into = new RowsMade(columns, count);
        if (anyWide && input.Reach > 0 && input.NewRow == null) new Swapping(input, span, into, stop).Run();
        else InOrder(input, span, anyWide, into, stop);
        return new GridPacking(columns, into.Placements, into.Finish(), into.PlacementOfTile, into.Empty);
    }

    // The rows as they are being filled.
    sealed class RowsMade(int columns, int count) {
        public readonly Placement[] Placements = new Placement[count];
        public readonly int[] PlacementOfTile = new int[count];
        readonly List<int> rowStart = new(count / columns + 2) { 0 };
        public readonly int Columns = columns;
        public int Placed, Column, Empty;

        public void EndRow() {
            Empty += Columns - Column;
            rowStart.Add(Placed);
            Column = 0;
        }

        public void Put(int tile, int cells, int natural = 0) {
            PlacementOfTile[tile] = Placed;
            Placements[Placed++] = new Placement(tile, Column, cells) { Natural = natural != cells ? natural : 0 };
            Column += cells;
            if (Column >= Columns) EndRow();
        }

        /// <summary>The tile placed last takes so many cells more: the rest of its row.</summary>
        public void Widen(int cells) {
            ref var last = ref Placements[Placed - 1];
            last = last with { Span = last.Span + cells, Natural = last.Span };
            Column += cells;
            if (Column >= Columns) EndRow();
        }

        /// <summary>The last rows are taken back: they had no empty cell, and are filled another way.</summary>
        public void TakeBack(int rows) {
            rowStart.RemoveRange(rowStart.Count - rows, rows);
            Placed = rowStart[^1];
            Column = 0;
        }

        public int[] Finish() {
            if (Column > 0) { rowStart.Add(Placed); Column = 0; }
            return rowStart.ToArray();
        }
    }

    static void InOrder(GridInput input, byte[] span, bool anyWide, RowsMade rows, CancellationToken stop) {
        int count = input.Count;
        // How many tiles each original has in the whole list: only a tile that is alone may be pulled into a gap.
        var familySize = new Dictionary<int, int>();
        if (anyWide && input.FillGaps)
            foreach (int family in input.Families) familySize[family] = familySize.GetValueOrDefault(family) + 1;
        int index = 0;
        while (index < count) {
            if ((index & 0x3FFF) == 0) stop.ThrowIfCancellationRequested();
            if (input.NewRow != null && input.NewRow[index] && rows.Column > 0) rows.EndRow();
            int cells = span[index];
            int left = rows.Columns - rows.Column;
            if (cells > left && input.Crop) {
                // (A row with cells left has a tile in it already: a wide tile never takes more cells than a row has.)
                var before = rows.Placements[rows.Placed - 1];
                double narrower = GridRules.Fill(input.Aspects[index], left * input.CellShape);
                double wider = GridRules.Fill(input.Aspects[before.Tile], (before.Span + left) * input.CellShape);
                if (narrower >= wider) rows.Put(index, left, cells);
                else {
                    rows.Widen(left);
                    rows.Put(index, cells);
                }
                index++;
                continue;
            }
            if (cells > left) {
                // The wide tile goes to the next row. The cells left here are filled with what follows it.
                int wide = index, next = index + 1;
                bool splits = wide > 0 && input.Families[wide - 1] == input.Families[wide];
                if (input.FillGaps && !splits) {
                    while (left > 0 && next < count && span[next] == 1 && familySize[input.Families[next]] == 1 &&
                           !(input.NewRow != null && input.NewRow[next])) {
                        rows.Put(next, 1);
                        next++;
                        left--;
                    }
                }
                if (rows.Column > 0) rows.EndRow();
                rows.Put(wide, cells);
                index = next;
                continue;
            }
            rows.Put(index, cells);
            index++;
        }
    }

    /// <summary>Filling by swapping places. Nothing here depends on time or chance: the same list always comes out the same.</summary>
    sealed class Swapping {
        // How much of the surroundings of one gap is looked at: steps of one look, and full rows before it that may be filled
        // another way. They only bound the work where hardly anything fits.
        const int Steps = 1200, RowsBack = 3;
        const int Table = 4096;

        readonly byte[] span;
        readonly RowsMade rows;
        readonly int columns, reach;
        readonly CancellationToken stop;
        readonly int families;
        readonly int[] start;      // families + 1 entries: the first tile of each original
        readonly int[] familyOf;   // tile → its original
        readonly int[] bySpan;     // within each original: its one-cell tiles, then its two-cell ones, then its three-cell ones
        readonly int[] two, three; // where those parts begin
        readonly int[] kind;       // originals with the same numbers of tiles of each width have the same kind
        readonly int[] kindFirst;  // the same, for those whose first tile is as wide too
        readonly bool mixed;       // an original has a tile of another width than its first

        // Where the filling stands: every original before First is placed, and of those from First on the ones marked in
        // Started. Open is the one being placed now (-1: none), with so many of its tiles of each width placed.
        struct State {
            public int First, Open, One, Two, Three;
            public ulong Started;
        }

        // Where the rows before this one began, as many as are full one after the other (the newest last).
        readonly State[] before = new State[RowsBack];
        int full;

        // One look: the tiles on the way, the best way so far and what it fills, and where the filling stood already.
        readonly int[] path, best, kept;
        readonly ulong[] keyA = new ulong[Table], keyB = new ulong[Table];
        readonly int[] mark = new int[Table];
        int stamp, taken, goal, bestLength, bestRows, bestGap;
        bool firstFirst;
        State from;

        public Swapping(GridInput input, byte[] span, RowsMade rows, CancellationToken stop) {
            this.span = span;
            this.rows = rows;
            this.stop = stop;
            columns = rows.Columns;
            reach = Math.Min(input.Reach, GridRules.MostReach);
            int count = span.Length;
            start = new int[count + 1];
            familyOf = new int[count];
            for (int i = 0; i < count; i++) {
                if (i == 0 || input.Families[i] != input.Families[i - 1]) start[families++] = i;
                familyOf[i] = families - 1;
            }
            start[families] = count;
            bySpan = new int[count];
            two = new int[families];
            three = new int[families];
            kind = new int[families];
            kindFirst = new int[families];
            Dictionary<(int, int, int), int> kinds = new();
            Dictionary<(int, int, int, int), int> kindsFirst = new();
            for (int f = 0; f < families; f++) {
                int ones = 0, twos = 0;
                for (int i = start[f]; i < start[f + 1]; i++) if (span[i] == 1) ones++; else if (span[i] == 2) twos++;
                two[f] = start[f] + ones;
                three[f] = two[f] + twos;
                int a = start[f], b = two[f], c = three[f];
                for (int i = start[f]; i < start[f + 1]; i++) if (span[i] == 1) bySpan[a++] = i; else if (span[i] == 2) bySpan[b++] = i; else bySpan[c++] = i;
                var numbers = (ones, twos, start[f + 1] - three[f]);
                if (!kinds.TryGetValue(numbers, out kind[f])) kinds[numbers] = kind[f] = kinds.Count;
                int first = span[start[f]];
                var withFirst = (ones, twos, start[f + 1] - three[f], first);
                if (!kindsFirst.TryGetValue(withFirst, out kindFirst[f])) kindsFirst[withFirst] = kindFirst[f] = kindsFirst.Count;
                mixed |= start[f + 1] - start[f] != (first == 1 ? ones : first == 2 ? twos : start[f + 1] - three[f]);
            }
            int most = (RowsBack + 1) * columns + 1;
            path = new int[most];
            best = new int[most];
            kept = new int[most];
        }

        bool Ended(in State s) => s.Open < 0 && s.First >= families;

        // The tile that comes next in the order of the list.
        int Next(in State s) {
            if (s.Open < 0) return start[s.First];
            int f = s.Open, next = int.MaxValue;
            if (start[f] + s.One < two[f]) next = bySpan[start[f] + s.One];
            if (two[f] + s.Two < three[f]) next = Math.Min(next, bySpan[two[f] + s.Two]);
            if (three[f] + s.Three < start[f + 1]) next = Math.Min(next, bySpan[three[f] + s.Three]);
            return next;
        }

        // The next tile of a width of the original being placed, or of one that would be begun; int.MaxValue: it has none left.
        int Head(in State s, int family, int cells) {
            bool open = s.Open == family;
            if (cells == 1) { int at = start[family] + (open ? s.One : 0); return at < two[family] ? bySpan[at] : int.MaxValue; }
            if (cells == 2) { int at = two[family] + (open ? s.Two : 0); return at < three[family] ? bySpan[at] : int.MaxValue; }
            int last = three[family] + (open ? s.Three : 0);
            return last < start[family + 1] ? bySpan[last] : int.MaxValue;
        }

        void Take(ref State s, int family, int cells) {
            if (s.Open != family) {
                s.Open = family;
                s.One = s.Two = s.Three = 0;
                s.Started |= 1ul << (family - s.First);
                while ((s.Started & 1) != 0) { s.Started >>= 1; s.First++; }
            }
            if (cells == 1) s.One++; else if (cells == 2) s.Two++; else s.Three++;
            if (s.One + s.Two + s.Three == start[family + 1] - start[family]) { s.Open = -1; s.One = s.Two = s.Three = 0; }
        }

        public void Run() {
            var s = new State { Open = -1 };
            for (int row = 0; !Ended(s); row++) {
                if ((row & 0x3FF) == 0) stop.ThrowIfCancellationRequested();
                // In the order of the list, if the row comes out full that way.
                var next = s;
                int length = 0, column = 0;
                while (column < columns && !Ended(next)) {
                    int tile = Next(next);
                    if (span[tile] > columns - column) break;
                    kept[length++] = tile;
                    Take(ref next, familyOf[tile], span[tile]);
                    column += span[tile];
                }
                if (column == columns || Ended(next)) { Place(ref s, kept, length); continue; }
                // Another way, with the first cover of every original before its others; where there is none, without that.
                int gap = int.MaxValue;
                firstFirst = true;
                if (Fill(ref s, ref length, ref gap)) continue;
                firstFirst = false;
                if (mixed && Fill(ref s, ref length, ref gap)) continue;
                Place(ref s, kept, length);
                rows.EndRow();
                full = 0;
            }
        }

        // False: the row can't be filled. The way that leaves the fewest cells is kept then, if it leaves fewer than the one that is.
        bool Fill(ref State s, ref int length, ref int gap) {
            // A way after which the row that follows can be filled too. (That one is looked at again when its turn comes.)
            if (Look(s, 2) || bestRows > 0) {
                int tiles = 0;
                for (int column = 0; column < columns; tiles++) column += span[best[tiles]];
                Place(ref s, best, tiles);
                return true;
            }
            if (bestGap < gap) {
                gap = bestGap;
                length = bestLength;
                Array.Copy(best, kept, length);
            }
            // It can't be filled as it begins: one or a few of the full rows before it may be filled another way.
            for (int back = 1; back <= full; back++) {
                var began = before[full - back];
                if (!Look(began, back + 1)) continue;
                rows.TakeBack(back);
                full -= back;
                s = began;
                Place(ref s, best, bestLength);
                return true;
            }
            return false;
        }

        void Place(ref State s, int[] tiles, int length) {
            for (int i = 0; i < length; i++) {
                if (rows.Column == 0) {
                    if (full == RowsBack) { Array.Copy(before, 1, before, 0, RowsBack - 1); full--; }
                    before[full++] = s;
                }
                Take(ref s, familyOf[tiles[i]], span[tiles[i]]);
                rows.Put(tiles[i], span[tiles[i]]);
            }
        }

        // Looks for a way to fill so many rows from here. Every way goes as long as it can in the order of the list and is changed
        // from its end backward. False: none found (the best way is the one that fills the most rows, and then leaves the fewest cells).
        bool Look(in State s, int rowsWanted) {
            stamp++;
            taken = 0;
            goal = rowsWanted * columns;
            bestLength = 0;
            bestRows = -1;
            bestGap = int.MaxValue;
            from = s;
            return Walk(s, 0, 0);
        }

        // One more tile. True: filled.
        bool Walk(State s, int cells, int depth) {
            if (cells == goal || Ended(s)) {
                Keep(depth, cells / columns, 0);
                return true;
            }
            if (++taken > Steps && bestLength > 0) return false;
            int left = columns - cells % columns;
            bool fits = false;
            if (s.Open >= 0) {
                if (WalkFrom(s, s.Open, left, cells, depth, ref fits)) return true;
            } else {
                // The next original, then the ones after it as far as may come first; of those that are alike, the nearest.
                int[] kind = firstFirst ? kindFirst : this.kind;
                ulong seen = 0;
                for (int d = 0; d <= reach && s.First + d < families; d++) {
                    if ((s.Started >> d & 1) != 0) continue;
                    int family = s.First + d;
                    if (kind[family] < 64) {
                        if ((seen >> kind[family] & 1) != 0) continue;
                        seen |= 1ul << kind[family];
                    }
                    if (WalkFrom(s, family, left, cells, depth, ref fits)) return true;
                }
            }
            if (!fits) {
                int rowsFull = cells / columns;
                if (rowsFull > bestRows || rowsFull == bestRows && left < bestGap) Keep(depth, rowsFull, left);
            }
            return false;
        }

        // The tiles of one original that may come next: the one that is next in the list first, then one of each other width.
        bool WalkFrom(in State s, int family, int left, int cells, int depth, ref bool fits) {
            int one = Head(s, family, 1), two = Head(s, family, 2), three = Head(s, family, 3);
            int turns = firstFirst && s.Open != family ? 1 : 3;
            for (int turn = 0; turn < turns; turn++) {
                int tile = Math.Min(one, Math.Min(two, three));
                if (tile == int.MaxValue) break;
                int width = span[tile];
                if (width == 1) one = int.MaxValue; else if (width == 2) two = int.MaxValue; else three = int.MaxValue;
                if (width > left) continue;
                fits = true;
                var next = s;
                Take(ref next, family, width);
                if (Seen(next, cells + width)) continue;
                path[depth] = tile;
                if (Walk(next, cells + width, depth + 1)) return true;
            }
            return false;
        }

        void Keep(int length, int rowsFull, int gap) {
            Array.Copy(path, best, length);
            bestLength = length;
            bestRows = rowsFull;
            bestGap = gap;
        }

        // Has the filling stood exactly so before, in this look? (Then the way there that moved less was taken already.)
        bool Seen(in State s, int cells) {
            bool same = s.Open >= 0 && s.Open == from.Open;
            int open = s.Open < 0 ? 4095 : same ? 4094 : s.Open - from.First;
            int one = same ? s.One - from.One : s.One, two = same ? s.Two - from.Two : s.Two, three = same ? s.Three - from.Three : s.Three;
            ulong a = (uint)(s.First - from.First) | (ulong)(uint)open << 12 | (ulong)(uint)one << 24 | (ulong)(uint)two << 36 | (ulong)(uint)three << 48;
            ulong b = s.Started | (ulong)(uint)cells << (GridRules.MostReach + 1);
            int at = (int)((a * 0x9E3779B97F4A7C15 ^ b * 0xC2B2AE3D27D4EB4F) >> 52);
            for (int i = 0; i < 32; i++, at = (at + 1) & (Table - 1)) {
                if (mark[at] != stamp) {
                    mark[at] = stamp;
                    keyA[at] = a;
                    keyB[at] = b;
                    return false;
                }
                if (keyA[at] == a && keyB[at] == b) return true;
            }
            return false;
        }
    }
}
