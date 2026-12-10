using System.Globalization;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Background;

// A drive's Windows Recycle Bin emptied from here. The records of the originals that were in it stay as they are,
// thumbnails, tags and all (as when it is emptied outside); only what is said of them changes: an original sent to
// the bin before it was emptied is not said to be in it any more. When it was emptied is kept for each drive, with
// the program's other small states.
public sealed partial class Catalog {
    static string BinKey(long volumeId) => "binEmptied." + volumeId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The Recycle Bin of the drive with this root was emptied from here, now.</summary>
    public void BinEmptied(string root) {
        if (model.Volumes.TryStore(root, out var place) && place.VolumeId != StoredPath.NoVolume)
            AppState.Remember(BinKey(place.VolumeId), Clock.NowUtc().ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Whether a record's original is still in the Recycle Bin as far as the program knows: sent there, and its drive's bin not
    /// emptied from here since.</summary>
    public bool InBin(ItemRecord item) {
        if (item.RecycledUtc == 0) return false;
        string emptied = AppState.Settings.Ui(BinKey(item.Place.VolumeId));
        return emptied.Length == 0 || !long.TryParse(emptied, NumberStyles.None, CultureInfo.InvariantCulture, out long at) || Math.Abs(item.RecycledUtc) > at;
    }
}
