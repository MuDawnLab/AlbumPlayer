using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

// A file without a thumbnail shows, in the column at the right, the picture its tile shows in the grid. Only the
// tile's picture kept on C: is read, never the original's drive; without one there is no card. Where the card open
// would take something out of the bar under the video it starts folded, as the column at the left does; in full
// screen it lies in the black beside the picture as the thumbnails do. Once a thumbnail is made the column has the
// thumbnails instead.
public sealed partial class ViewerWindow {
    // The bar has everything with the card open (asked of the player, as for the column at the left), and the person opened it here.
    bool plainRoom, plainRoomKnown, plainOpenedHere;
    string plainFor = "";
    CoverStrip.PlainCard? plainCard;

    void SetupPlain() {
        strip.PlainChosen += PlainChosen;
        strip.FoldAsked += PlainFold;
    }

    bool PlainFolded => AppState.Settings.UiFlag("plainFolded") || !plainRoom && !plainOpenedHere;

    // The card of the file that is on: none where the thumbnails' column has nothing to do (a plain player opened from Windows, while
    // a thumbnail is being made here, a view that is there only to make one), with the setting off, and where the tile's picture is
    // not kept on C: (yet). Worked out once a file, from what is in memory; asking for it reads no disk.
    CoverStrip.PlainCard? PlainCardOf(ViewerStatus status, string path) {
        if (alone || pane.IsOn || onlyFor != null || onlyMoving || moving != null || path.Length == 0 || !AppState.Settings.Get(AppSettings.PlainCard)) return null;
        var settings = AppState.Settings;
        string key = path + "|" + settings.CellShape + "|" + settings.Get(AppSettings.WideTiles) + "|" + settings.Get(AppSettings.FillTiles) + "|" + KeyNames.Of(settings.ViewerKeys(), "coverWindow");
        if (key == plainFor) return plainCard;
        var (file, caseExact) = EntryOf(path);
        CoverStrip.PlainCard? card = null;
        if (file != null && PathText.Parent(path) is { } folder
            && catalog.WantFor(new Tile { Folder = folder, File = file, CaseExact = caseExact }, 260) is { SavedFile: { } saved }) {
            bool moves = status.Item?.Kind is MediaKind.Video or MediaKind.Animation || status.Motion;
            card = new CoverStrip.PlainCard(saved, settings.CellShape, settings.Get(AppSettings.WideTiles), settings.Get(AppSettings.FillTiles), moves,
                KeyNames.Of(settings.ViewerKeys(), "coverWindow"));
        }
        // (A file whose first scene is not on yet may say it moves a moment later: asked again then.)
        if (status.Showing) plainFor = key;
        plainCard = card;
        return card;
    }

    // Is the bar whole with the card open, as if it were the only column? (The column at the left asks with the card as it is, so it
    // is the one that folds first where both would not fit.)
    void AskPlainRoom() {
        if (gone || leaving || engine is not { } player || video.Bounds.Width <= 0) return;
        double dots = RenderScaling * UiScale.Current;
        double all = video.Bounds.Width + (strip.IsVisible ? strip.Bounds.Width : 0) + (made.IsVisible ? made.Bounds.Width : 0);
        double narrow = (all - CoverStrip.StripWidth) * dots, wide = narrow * 4 + 4000 * dots;
        player.BarKeeps(wide, narrow, answer => Dispatcher.UIThread.Post(() => {
            if (gone || answer is not { } keeps || plainRoomKnown && keeps == plainRoom) return;
            plainRoom = keeps;
            plainRoomKnown = true;
            ShowStrip();
        }));
    }

    void PlainFold(bool fold) {
        AppState.Remember("plainFolded", fold ? "1" : "0");
        plainOpenedHere = !fold;
        ShowStrip();
    }

    // A video's card goes to its beginning (which scene Windows took for its tile is not known); a photo's does nothing.
    void PlainChosen() {
        if (engine == null || gone || leaving || Status is not { Motion: true }) return;
        coverAsked++;
        engine.ShowOriginal(0);
    }

    // For the checks.
    internal bool PlainCardForChecks => strip.PlainForChecks;
}
