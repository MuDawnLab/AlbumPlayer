using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>How much room a drive had, and when that was seen (UTC ticks).</summary>
public sealed record DriveSpace(long Free, long Total, long SeenTicks) {
    /// <summary>How much of it is used, 0..1.</summary>
    public double Used => Total <= 0 ? 0 : Math.Clamp(1 - (double)Free / Total, 0, 1);

    public string ToStored() => string.Create(CultureInfo.InvariantCulture, $"{Free}|{Total}|{SeenTicks}");

    public static DriveSpace? Parse(string? stored) {
        string[] parts = (stored ?? "").Split('|');
        if (parts.Length != 3) return null;
        var style = NumberStyles.None;
        var culture = CultureInfo.InvariantCulture;
        return long.TryParse(parts[0], style, culture, out long free) && long.TryParse(parts[1], style, culture, out long total) &&
            long.TryParse(parts[2], style, culture, out long seen) && total > 0 && free <= total && seen > 0 && seen <= DateTime.MaxValue.Ticks
            ? new DriveSpace(free, total, seen) : null;
    }
}

/// <summary>One drive's added folders, as the folder tree shows them together.</summary>
public sealed record DriveGroup(long VolumeId, IReadOnlyList<ShelfFolderRecord> Folders) {
    /// <summary>The added folders by the drive they are on: the drives in the order their first folder has, the
    /// folders of each in their own order. Folders of the network come together, as one group.</summary>
    public static IReadOnlyList<DriveGroup> Of(IEnumerable<ShelfFolderRecord> shelf) {
        var order = new List<long>();
        var lists = new Dictionary<long, List<ShelfFolderRecord>>();
        foreach (var folder in shelf) {
            long id = folder.Place.IsNetwork ? StoredPath.NoVolume : folder.Place.VolumeId;
            if (!lists.TryGetValue(id, out var list)) { lists[id] = list = new List<ShelfFolderRecord>(); order.Add(id); }
            list.Add(folder);
        }
        return order.Select(id => new DriveGroup(id, lists[id])).ToList();
    }
}
