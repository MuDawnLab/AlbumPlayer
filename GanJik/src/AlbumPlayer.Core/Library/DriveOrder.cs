namespace AlbumPlayer.Core;

/// <summary>
/// The order the person put the drives in, kept as the drives' own numbers in the records (a drive keeps its number
/// whatever its letter, plugged in or not). The network's folders are <see cref="StoredPath.NoVolume"/>.
/// </summary>
public static class DriveOrder {
    public const string Key = "driveOrder";

    public static IReadOnlyList<long> Parse(string? stored) {
        var list = new List<long>();
        foreach (string part in (stored ?? "").Split('|'))
            if (long.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long id) && !list.Contains(id)) list.Add(id);
        return list;
    }

    public static string ToStored(IEnumerable<long> ids) => string.Join("|", ids.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Those that were put in order first, then the others as they come.</summary>
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> items, IReadOnlyList<long> order, Func<T, long?> idOf) =>
        items.OrderBy(item => { long? id = idOf(item); for (int i = 0; id != null && i < order.Count; i++) if (order[i] == id) return i; return int.MaxValue; }).ToList();

    /// <summary>The whole order after one was put before another of those on screen (null: behind them all). What is
    /// not on screen keeps its place.</summary>
    public static IReadOnlyList<long> Move(IReadOnlyList<long> order, IReadOnlyList<long> shown, long id, long? before) {
        var moved = shown.Where(s => s != id).ToList();
        int at = before is { } b ? moved.IndexOf(b) : -1;
        moved.Insert(at < 0 ? moved.Count : at, id);
        var next = new Queue<long>(moved);
        var all = order.Select(o => shown.Contains(o) ? next.Dequeue() : o).ToList();
        all.AddRange(next);
        return all;
    }
}
