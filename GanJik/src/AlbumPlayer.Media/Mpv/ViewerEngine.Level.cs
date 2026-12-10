using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// ----- levelling with a line (the fourth of its five) -----
//
// [Draw a line to level] (G) turns the way on; a press on the picture begins a line and the pointer pulls its end; when the button is
// let go the picture turns so the line lies level, or stands upright when it is nearer to that (TurnRules.Tilt), and the way is off.
// The turn is the one A and S change: the large view's whole degrees, through the same steps as a key (and its zoom stays, as with a
// key); a thumbnail's frame its tenths of a degree, as its −0.1° / +0.1° do, kept in the thumbnail's record as its turn is. Ctrl+Z and
// the [Undo] that the turn's [Reset] becomes take it back. Esc ends the way. While the line is pulled only it is drawn; the picture
// turns once, when it is let go.
public sealed partial class ViewerEngine {
    bool leveling;
    PointD levelFrom, levelTo;
    // The large view's turn before and after the last levelling, for Ctrl+Z while nothing has moved it since.
    (ViewPose Before, ViewPose After)? levelUndo;

    void ToggleLevel() {
        if (leveling) { EndLevel(); return; }
        if (uprightAspect <= 0) return;
        if (drag != Drag.None) CancelDrags();
        leveling = true;
        if (pointerInside) host.Video.Cursor = HostCursor.Cross;
        dirty = true;
        Publish();
    }

    void EndLevel() {
        if (!leveling) return;
        if (drag == Drag.Level) { drag = Drag.None; host.Video.DropCapture(); }
        leveling = false;
        if (pointerInside) UpdateCursor(pointer, layout.HitAt(pointer));
        dirty = true;
        Publish();
    }

    // A press on the picture while the way is on begins the line.
    bool LevelPressed(PointD p) {
        if (!leveling) return false;
        drag = Drag.Level;
        levelFrom = levelTo = p;
        dirty = true;
        return true;
    }

    void LevelReleased(PointD p) {
        levelTo = p;
        dirty = true;
        double dx = levelTo.X - levelFrom.X, dy = levelTo.Y - levelFrom.Y;
        // (A click, or a line too short to say a direction, is no line: the way stays on.)
        if (Math.Sqrt(dx * dx + dy * dy) < 16 * scale) { Note(ViewerTexts.LevelShort.Now); Publish(); return; }
        leveling = false;
        if (pointerInside) UpdateCursor(p, layout.HitAt(p));
        double tilt = TurnRules.Tilt(dx, dy);
        if (cover is { } made) LevelFrame(made, tilt); else LevelView(tilt);
    }

    // The large view: as A and S turn it, to the nearest whole degree.
    void LevelView(double tilt) {
        LeaveAreaView();
        var before = pose;
        int to = (((int)Math.Round(turn - tilt) % 360) + 360) % 360;
        if (to == turn) { Note(ViewerTexts.LevelAlready.Now); Publish(); return; }
        if (!turning) StartTurning();
        turnQuietAt = Now + 500;
        SetTurn(to);
        levelUndo = (before, pose);
        // (The turn's [Reset] in the controls window is [Undo] now, and brings back the turn from before.)
        turnUndo = levelUndo;
        zoomUndo = null;
        Note(ViewerTexts.LevelDone.Format(TurnRules.Shown(turn)));
        Publish();
    }

    // Ctrl+Z: the levelling, while the turn, the zoom and the place are as it left them. A photo's cut and a box taken away come first
    // (each is still there to be undone only until something else is done to its file or box).
    bool UndoLevelInstead(bool repeat) {
        if (levelUndo is not { } level || pose != level.After) { levelUndo = null; return false; }
        if (deletedArea != null && area.Area == null && area.Available) return false;
        if (repeat) return true;
        levelUndo = null;
        if (turnUndo == level) turnUndo = null;
        PutPose(level.Before);
        Note(ViewerTexts.LevelUndone.Now);
        return true;
    }

    // A thumbnail being made: its frame's turn, to the tenth of a degree as its buttons step. The frame as it was is kept as [Reset]
    // keeps it, so [Reset] reads [Undo] and Ctrl+Z brings it back.
    void LevelFrame(Making made, double tilt) {
        var frame = made.Frame;
        var before = frame.Now;
        frame.SetRotation(Math.Round((frame.Rotation - tilt) / CropFrame.RotationStep) * CropFrame.RotationStep);
        if (frame.Now == before) { Note(ViewerTexts.LevelAlready.Now); Publish(); return; }
        made.BeforeReset = before;
        made.LevelAfter = frame.Now;
        made.Slid = false;
        Note(ViewerTexts.LevelDone.Format(frame.Rotation.ToString("0.#", L.Culture)));
        FrameChanged();
    }

    bool UndoFrameLevel(Making made) {
        if (made.LevelAfter is not { } after || made.BeforeReset is not { } back || made.Frame.Now != after) return false;
        made.LevelAfter = null;
        made.BeforeReset = null;
        made.Frame.Set(back);
        Note((made.Slid ? CoverTexts.TurnUndone : ViewerTexts.LevelUndone).Now);
        FrameChanged();
        return true;
    }

    // ----- the turn's bar in the thumbnail column -----
    //
    // The bar says an angle at every step of the pointer and every notch of the wheel. Only the last one that has come is drawn: one
    // that a later one overtook before the worker got to it is dropped, so a quick pull never piles up turns to draw. Where a pull (or
    // a roll of the wheel) began is kept as a line drawn to level keeps it: [Reset] reads [Undo], and one Ctrl+Z takes the whole pull
    // back, however many small steps it took.
    readonly object slideGate = new();
    double slideTo;
    bool slideBegins, slidePosted;

    /// <summary>The turn's bar of the thumbnail column: the frame turns to this. <paramref name="begins"/>: a new pull or roll of the
    /// bar begins with it (what one Ctrl+Z goes back to).</summary>
    public void FrameSlide(double degrees, bool begins) {
        lock (slideGate) {
            slideTo = degrees;
            slideBegins |= begins;
            if (slidePosted) return;
            slidePosted = true;
        }
        session.Post(Slide);
    }

    void Slide() {
        double to;
        bool begins;
        lock (slideGate) {
            to = slideTo;
            begins = slideBegins;
            slideBegins = slidePosted = false;
        }
        if (cover is not { } made) return;
        // (As the column's other buttons do, it ends the drawing of spots.)
        SpotMode(false);
        var frame = made.Frame;
        // (Something else moved the frame since the bar's last step: that is where this pull begins.)
        if (begins || made.SlideFrom == null || made.LevelAfter is not { } after || frame.Now != after) made.SlideFrom = frame.Now;
        frame.SetRotation(to);
        if (frame.Now == made.SlideFrom) {
            // Back where it began: nothing to take back.
            made.BeforeReset = made.LevelAfter = null;
        } else {
            made.BeforeReset = made.SlideFrom;
            made.LevelAfter = frame.Now;
            made.Slid = true;
        }
        FrameChanged();
    }
}
