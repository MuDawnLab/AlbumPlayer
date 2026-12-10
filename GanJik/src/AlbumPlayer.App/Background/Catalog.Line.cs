using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Background;

// The line the files made behind stand in (MakeLine).
public sealed partial class Catalog {
    MakeLine? line;

    /// <summary>Where GIFs, cut parts, moving pictures made smaller and a thumbnail's few seconds wait for their turn.</summary>
    public MakeLine Line {
        get {
            if (line != null) return line;
            var made = new MakeLine(Playing);
            if (Interlocked.CompareExchange(ref line, made, null) == null) made.Changed += LineChanged;
            return line;
        }
    }

    void LineChanged() {
        jobSignal.Raise();
        KeepWaiting();
    }

    /// <summary>
    /// An original as the records know it, followed while its making waits (moved or renamed meanwhile, it is made from
    /// where it is now). Now: where it is (null while it is in the Recycle Bin, or its record is gone); Ready: its drive
    /// is plugged in; Id: its record (0: a file the records do not know, taken where it was). Known: the record it was
    /// followed by before (a making kept from the last run), used while that record is still there.
    /// </summary>
    (Func<string?> Now, Func<bool> Ready, long Id) Follow(string path, long known = 0) {
        var now = model;
        long id = known > 0 && now.Item(known) != null ? known
            : now.Volumes.TryStore(path, out var place) && now.ItemAt(place) is { } found ? found.Id : 0;
        if (id == 0) return (() => path, () => true, 0);
        string? Where() => model.Item(id) is { RecycledUtc: 0 } item ? model.Volumes.FullPath(item.Place) : null;
        bool Ready() => model.Item(id) is not { } item || item.Place.VolumeId == StoredPath.NoVolume || model.Volumes.IsPluggedIn(item.Place.VolumeId);
        return (Where, Ready, id);
    }
}
