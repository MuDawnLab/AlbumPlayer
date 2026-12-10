using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// The spots adjusted on their own. Their rules are SpotModel's; here are the mouse and the keys, what the player
// draws of them, and the buttons of the adjust panel and the thumbnail column. They go in and out with the whole
// look, all at once, through SetLook.
public sealed partial class ViewerEngine {
    readonly SpotModel spots = new();

    AdjustSpots Spots => spots.Kept;
    // With the one being drawn or changed right now.
    AdjustSpots SpotsNow => spots.Dragging ? AdjustSpots.Of(spots.Now) : spots.Kept;

    // The stored picture's size in dots, as it is stored (of the piece of it that is shown: a file may say that some of its rim
    // is not), and its size as the player shows it, upright.
    (int Width, int Height) storedSize, shownSize;
    // How far the drawn picture is from the room's sides: what the player said last and for which zoom and place; and what the
    // spots were put on with.
    (int Left, int Top, int Right, int Bottom) saidMargins, usedMargins;
    string saidFor = "";
    readonly HashSet<string> spotFiles = new();
    bool shiftDown;
    // Auto adjust of a spot, for the second press: which one it was, what it had, and what it got.
    (int Index, AdjustValues Before, AdjustValues After)? spotAuto;

    bool SpotsAvailable => !awaitingStart && uprightAspect > 0 && coverShown == null;
    bool CanUndoSpotAuto => spotAuto is { } auto && auto.Index == spots.Chosen && spots.ChosenSpot?.Values == auto.After;

    SpotStatus SpotNow => SpotStatus.Of(spots, SpotsAvailable, CanUndoSpotAuto);

    // What the player has to draw; nothing before it is known how the picture is stored.
    IReadOnlyList<AdjustSpot> SpotsDrawn => storedSize.Width > 0 ? spots.Drawn : [];

    // The piece of the stored picture the player hands to the shaders. A turned one is handed over whole.
    RectD PieceDrawn(bool turned) {
        if (turned) return RectD.Whole;
        bool side = metaRotate % 180 != 0;
        int wide = side ? storedSize.Height : storedSize.Width, tall = side ? storedSize.Width : storedSize.Height;
        var place = View.ForPlayer();
        usedMargins = saidFor.Length > 0 && saidFor == placement ? saidMargins
            : PlayerCrop.Margins((int)Room.Width, (int)Room.Height, wide, tall, shownSize.Width, shownSize.Height, place.Zoom, place.PanX, place.PanY);
        return PlayerCrop.Piece(usedMargins, (int)Room.Width, (int)Room.Height, wide, tall, metaRotate);
    }

    // The player says how it has placed the picture: the spots are put right where it came out a dot another way.
    void MarginsSaid(Dictionary<string, object?> osd) {
        int N(string of) => (int)(osd.GetValueOrDefault(of) as long? ?? 0);
        // (Its bottom one is from the bottom of the whole area: the strip under the picture in a window is not the picture's.)
        saidMargins = (N("ml"), N("mt"), N("mr"), N("mb") - BandDots);
        saidFor = placement;
        if (SpotsDrawn.Count > 0 && keepAspect && saidMargins != usedMargins) ApplyShaders();
    }

    // The text of a shader of these spots, put where the player reads it. False: it could not be written.
    bool WriteSpotShader(string name) {
        if (spotFiles.Contains(name)) return true;
        if (SpotShaders.TextOf(name) is not { } text) return false;
        try {
            string folder = Path.Combine(host.WorkFolder, "shaders"), file = Path.Combine(folder, name);
            Directory.CreateDirectory(folder);
            if (!File.Exists(file) || new FileInfo(file).Length != System.Text.Encoding.UTF8.GetByteCount(text)) File.WriteAllText(file, text);
            spotFiles.Add(name);
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return false; }
    }

    void SpotsChanged() {
        ApplyShaders();
        dirty = true;
        SayCoverMoved();
        Publish();
    }

    void SpotMode(bool on) {
        if (on && !SpotsAvailable) return;
        if (spots.Editing == on) return;
        // (The list of brightness types in the bar was the other one's: it closes with what shows.)
        CloseStyleBar(back: false);
        // (A box that says where to cut is not drawn at the same time.)
        if (on) area.StopEditing(AreaViewNow);
        if (drag == Drag.Spot) { drag = Drag.None; host.Video.DropCapture(); }
        spots.SetEditing(on);
        SetHot(OsdHit.None);
        if (on) Note(ViewerTexts.SpotHint.Now);
        SpotsChanged();
    }

    // ----- what the buttons and lines ask for (any thread) -----

    /// <summary>[Only a part] or [Whole picture].</summary>
    public void SetSpotMode(bool on) => session.Post(() => SpotMode(on));

    void OnSpots(Func<SpotModel, bool> change) => session.Post(() => { if (spots.Editing) { change(spots); SpotsChanged(); } });

    public void SetSpotShape(SpotShape to) => OnSpots(s => s.SetShape(to));
    public void SetSpotFeather(int to) => OnSpots(s => s.SetValues(s.Values, to));
    /// <summary>The brightness style of the chosen spot, or of the next one.</summary>
    public void NextSpotStyle() => OnSpots(s => s.SetStyle(Light.NextStyle(s.Style, host.Settings().KeyCycle)));
    public void DeleteSpot() => OnSpots(s => s.DeleteChosen());
    public void UndoSpots() => OnSpots(s => s.Undo());

    // ----- keys -----

    // A command while spots are drawn; false: it does what it always does. The adjust keys are the chosen spot's; with none
    // chosen they are the whole picture's. Delete never sends the original away meanwhile.
    bool SpotCommand(string id, bool repeat, SettingsSnapshot settings) {
        if (!spots.Editing) return false;
        switch (id) {
            case "escape":
                if (repeat) return true;
                if (drag == Drag.Spot) CancelDrags(); else SpotMode(false);
                return true;
            case "areaRestore": if (spots.Undo()) SpotsChanged(); return true;
            case "spotRedo": if (spots.Redo()) SpotsChanged(); return true;
            case "recycle":
                if (repeat) return true;
                if (spots.DeleteChosen()) SpotsChanged(); else Note(ViewerTexts.SpotChooseFirst.Now);
                return true;
            // (The other box: one of the two is drawn at a time.)
            case "areaEdit": SpotMode(false); return false;
        }
        if (!spots.HasChosen) return false;
        int step = settings.Get(AppSettings.BrightnessStep);
        switch (id) {
            case "brighter": case "darker":
                int held = HeldStep(id, repeat, settings);
                spots.SetField(0, spots.Field(0) + (id == "brighter" ? held : -held));
                Note(spots.Field(0) == 0 ? ViewerTexts.BrightnessNormal.Now : ViewerTexts.BrightnessNote.Format(spots.Field(0), ViewerTexts.StyleName(spots.Style).Now));
                break;
            case "contrastDown": case "contrastUp": StepSpot(1, id == "contrastUp" ? 1 : -1, id, repeat, step); break;
            case "saturationDown": case "saturationUp": StepSpot(2, id == "saturationUp" ? 1 : -1, id, repeat, step); break;
            case "cooler": case "warmer": StepSpot(3, id == "warmer" ? 1 : -1, id, repeat, step); break;
            case "sharpen":
                if (repeat) return true;
                if (spots.Field(4) > 0) { lastSharpness = spots.Field(4); spots.SetField(4, 0); } else spots.SetField(4, lastSharpness);
                Note(spots.Field(4) > 0 ? ViewerTexts.SharpenOn.Format(spots.Field(4)) : ViewerTexts.SharpenOff.Now);
                break;
            case "brightnessStyle":
                if (repeat) return true;
                spots.SetStyle(Light.NextStyle(spots.Style, host.Settings().KeyCycle));
                Note(ViewerTexts.BrightnessStyleNote.Format(ViewerTexts.StyleName(spots.Style).Now));
                break;
            case "autoAdjust": if (!repeat) AutoSpot(); return true;
            default: return false;
        }
        SpotsChanged();
        return true;
    }

    // As StepLook: held, a step grows to two and then four steps.
    void StepSpot(int field, int direction, string command, bool repeat, int step) {
        double now = Now;
        if (!repeat || command != stepCommand) { stepCommand = command; stepSince = now; }
        double held = now - stepSince;
        spots.SetField(field, spots.Field(field) + direction * step * (held < 600 ? 1 : held < 1500 ? 2 : 4));
        var name = field == 1 ? ViewerTexts.Contrast : field == 2 ? ViewerTexts.Saturation : ViewerTexts.Temperature;
        Note(name.Now + " " + spots.Field(field).ToString("+0;-0;0", Inv));
    }

    // Auto adjust of the chosen spot: from the scene as it is under it (the whole picture's adjustments and the spots before it
    // are on it already). Again: as it was.
    void AutoSpot() {
        if (spots.ChosenSpot is not { } spot) return;
        if (CanUndoSpotAuto) {
            var back = spotAuto!.Value;
            spotAuto = null;
            spots.SetValues(back.Before, spot.Feather);
            Note(ViewerTexts.LookBack.Now);
            SpotsChanged();
            return;
        }
        long mine = serial;
        int which = spots.Chosen, stored = metaRotate;
        var whole = FullAdjust;
        var under = AdjustSpots.Of(spots.Kept.All.Take(which));
        double aspect = uprightAspect;
        OwnScene(frame => {
            if (frame == null) { session.Post(() => { if (mine == serial) Note(ViewerTexts.AutoFailed.Now); }); return; }
            Task.Run(() => {
                AdjustValues found;
                try {
                    var scene = FrameWork.Upright(frame, aspect, stored);
                    found = ColorAdjust.EstimateSpot(scene.Data, scene.Width, scene.Height, SpotMap.Whole(scene.Width, scene.Height), whole, under, spot) ?? AdjustValues.None;
                } catch (Exception problem) { ErrorLog.Quiet(problem); return; }
                session.Post(() => {
                    if (mine != serial || spots.Chosen != which || spots.ChosenSpot is not { } now) return;
                    if (found.IsIdentity) { Note(ViewerTexts.AutoNothing.Now); return; }
                    spots.SetValues(found, now.Feather);
                    spotAuto = (which, now.Values, found);
                    Note(AutoDoneWords());
                    SpotsChanged();
                });
            });
        });
    }

    // ----- the mouse -----

    // A press on the picture while spots are drawn. False: there is no picture to draw on.
    bool SpotPressed(PointD p) {
        if (!spots.Editing || AreaViewNow is not { } view || !spots.Press(view, p, out bool full)) return false;
        drag = Drag.Spot;
        if (full) Note(ViewerTexts.SpotsFull.Format(AdjustSpot.Most));
        dirty = true;
        Publish();
        return true;
    }

    void SpotDragged(PointD p) {
        if (AreaViewNow is { } view) spots.Drag(view, p, shiftDown);
        ApplyShaders();
        dirty = true;
        SayCoverMoved();
    }

    void SpotReleased(PointD p) {
        if (AreaViewNow is { } view) spots.Release(view, p, shiftDown); else spots.Cancel();
        SpotsChanged();
    }

    HostCursor SpotCursor(PointD p) => AreaViewNow is not { } view ? HostCursor.Arrow : spots.PointerAt(view, p) switch {
        AreaPointer.Move => HostCursor.SizeAll, AreaPointer.Horizontal => HostCursor.SizeWE, AreaPointer.Vertical => HostCursor.SizeNS,
        AreaPointer.DiagonalDown => HostCursor.SizeNWSE, AreaPointer.DiagonalUp => HostCursor.SizeNESW, _ => HostCursor.Cross,
    };
}
