using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>
/// The room left on a drive, always in sight in the folder tree: what is left and the whole size, small and pale at the
/// end of its row. It follows the numbers by itself, so the tree's rows are not made again while files are being sent.
/// </summary>
public sealed class DriveRoom : TextBlock {
    readonly long volumeId;
    readonly bool away;
    Catalog? catalog;

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public DriveRoom(long volumeId, bool away) {
        this.volumeId = volumeId;
        this.away = away;
        FontSize = 11;
        Classes.Add("subtle");
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(6, 0, 4, 0);
        AttachedToVisualTree += (_, _) => {
            catalog = AppState.Catalog;
            if (catalog != null) catalog.SpaceChanged += Fill;
            Fill();
        };
        DetachedFromVisualTree += (_, _) => {
            if (catalog != null) catalog.SpaceChanged -= Fill;
            catalog = null;
        };
        // (Filled before it is first measured, so the row has its widths from the start.)
        catalog = AppState.Catalog;
        Fill();
    }

    void Fill() {
        var space = catalog?.SpaceOf(volumeId);
        IsVisible = space != null;
        if (space != null) Text = DriveTexts.Room2(space.Free, space.Total);
    }

    /// <summary>The same in words; for a drive that is away, with the day it was seen. "" when nothing is known.</summary>
    /// <remarks>The tree row's tip says it too, so it is still there when the row has no room to show it.</remarks>
    public string Tip {
        get {
            if ((catalog ?? AppState.Catalog)?.SpaceOf(volumeId) is not { } space) return "";
            string words = DriveTexts.Room.Format(DriveTexts.Size(space.Free), DriveTexts.Size(space.Total));
            return away ? words + "\n" + DriveTexts.SeenOn.Format(new DateTime(space.SeenTicks, DateTimeKind.Utc).ToLocalTime().ToString("d", L.Culture)) : words;
        }
    }
}

/// <summary>
/// A drive's name and its room in one tree row: the name is whole first, and the room stands at the right end only
/// when it fits in what is left; otherwise it is not drawn (the row's tip still says it). Before, the room took its
/// width first and cut the name ("Backup (…" in English once the room said both units).
/// </summary>
public sealed class NameThenRoom : Panel {
    readonly TextBlock name;
    readonly Control room;
    bool roomFits;

    public NameThenRoom(TextBlock name, Control room) {
        this.name = name;
        this.room = room;
        room.ClipToBounds = true;
        Children.Add(name);
        Children.Add(room);
    }

    protected override Size MeasureOverride(Size available) {
        room.Measure(Size.Infinity);
        name.Measure(new Size(double.PositiveInfinity, available.Height));
        double whole = name.DesiredSize.Width, side = room.IsVisible ? room.DesiredSize.Width : 0;
        roomFits = side > 0 && whole + side <= available.Width;
        if (whole > available.Width || !roomFits) name.Measure(available);
        double height = Math.Max(name.DesiredSize.Height, roomFits ? room.DesiredSize.Height : 0);
        return new Size(Math.Min(available.Width, whole + (roomFits ? side : 0)), height);
    }

    protected override Size ArrangeOverride(Size final) {
        double side = roomFits ? room.DesiredSize.Width : 0;
        name.Arrange(new Rect(0, 0, Math.Max(0, final.Width - side), final.Height));
        room.Arrange(roomFits ? new Rect(final.Width - side, 0, side, final.Height) : new Rect(final.Width, 0, 0, final.Height));
        return final;
    }
}
