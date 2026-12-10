namespace AlbumPlayer.Core;

/// <summary>
/// The scene strip that moving pictures are made with: what part of the video shows, where the two ends of the
/// chosen part are, and what the mouse and the keys do to them. The old app's rules, one by one (MotionWindow in
/// LoveMyShelf\src\Motion.cs); nothing here draws or waits for anything. Times are in milliseconds, places in the
/// strip's own units.
/// </summary>
public sealed class StripModel {
    /// <summary>Room at each end of the strip for a handle and a little empty gap, so a handle at the clip's very start
    /// or end stays whole. In the middle of a clip this room shows the neighboring pictures.</summary>
    public const double EdgeRoom = 18;
    /// <summary>The empty rows over and under the pictures: every mark is there, so nothing lies on a picture.</summary>
    public const double TopRail = 14, BottomRail = 12, ThumbGap = 2;
    /// <summary>How tall the pictures may be made.</summary>
    public const int Low = 56, High = 320, Usual = 72;

    public const int None = 0, StartHandle = 1, EndHandle = 2, Panning = 3;

    double width;

    /// <summary>The clip's length; NaN while it is not known.</summary>
    public double Duration { get; private set; } = double.NaN;
    /// <summary>The scene the window was opened at (the old app's cover scene).</summary>
    public double Moment { get; set; }
    public double ViewStart { get; private set; }
    public double Span { get; private set; } = 4000;
    public double Start { get; private set; }
    public double End { get; private set; } = 2000;
    /// <summary>The time one picture of the strip stands for.</summary>
    public double CellMs { get; private set; } = 4000.0 / 14;
    /// <summary>"One scene", everywhere: the handles move by it and stay at least one apart.</summary>
    public double SceneMs { get; set; } = 200;
    /// <summary>The handle the arrow keys move.</summary>
    public int Active { get; set; } = EndHandle;
    public int Dragging { get; private set; }
    /// <summary>-1 and 1 while a handle is held at the strip's end: the strip follows it.</summary>
    public int EdgeDirection { get; private set; }
    /// <summary>Goes up whenever the grid of pictures is a new one.</summary>
    public int Grid { get; private set; }

    double dragFrom, dragView;

    public double Width { get => width; set => width = Math.Max(0, value); }
    public bool Known => !double.IsNaN(Duration) && Duration > 0;
    public double InnerWidth => Math.Max(1, width - 2 * EdgeRoom);
    public double PixelsPerMs => width > 0 ? InnerWidth / Span : 0;
    public double RoomMs => PixelsPerMs > 0 ? EdgeRoom / PixelsPerMs : 0;
    public double X(double ms) => EdgeRoom + (ms - ViewStart) * PixelsPerMs;
    public double Ms(double x) => ViewStart + (x - EdgeRoom) / Math.Max(1e-9, PixelsPerMs);

    /// <summary>The whole clip shows, so there is nothing more to drag to.</summary>
    public bool WholeClipShown => Known && Duration <= Span + 1;

    double Clamp(double ms) => Math.Max(0, Known ? Math.Min(Duration, ms) : ms);
    public double ClampView(double view) {
        if (Known) view = Math.Min(view, Math.Max(0, Duration - Span));
        return Math.Max(0, view);
    }

    /// <summary>A time on the scene grid that passes through the moment the window was opened at.</summary>
    public double Snap(double ms) {
        double step = Math.Max(1, SceneMs);
        return Moment + Math.Round((ms - Moment) / step) * step;
    }

    // ----- how the window opens -----

    /// <summary>The part from before to after the moment, the moment in the middle of the strip.</summary>
    public void Open(double moment, double spanMs, double sideMs) {
        Moment = moment;
        Span = Math.Max(500, spanMs);
        CellMs = Span / 14;
        Start = Math.Max(0, moment - sideMs);
        End = moment + sideMs;
        ViewStart = Math.Max(0, moment - Span / 2);
        End = Math.Max(End, Start + Math.Max(50, SceneMs));
        Grid++;
    }

    /// <summary>A part that was marked already: the window opens on it, and the strip widens to show all of it.</summary>
    public void OpenOn(double moment, double spanMs, double from, double to, bool snap = true) {
        Moment = moment;
        Start = Math.Max(0, snap ? Snap(from) : from);
        End = snap ? Snap(to) : to;
        End = Math.Max(End, Start + Math.Max(50, SceneMs));
        Span = Math.Max(Math.Max(500, spanMs), (End - Start) * 1.25);
        CellMs = Span / 14;
        ViewStart = Math.Max(0, (Start + End) / 2 - Span / 2);
        Grid++;
    }

    /// <summary>The clip's length became known.</summary>
    public void Know(double duration) {
        Duration = duration;
        if (!Known) return;
        // A clip shorter than the strip fills the strip instead of leaving it mostly empty.
        if (Duration < Span) { Span = Math.Max(500, Duration); Grid++; }
        End = Math.Min(End, Duration);
        // A part that began at the very end of the file (a mark there, a rounded scene) still gets a scene.
        if (Start > End - Math.Max(50, SceneMs)) Start = Math.Max(0, End - Math.Max(50, SceneMs));
        ViewStart = ClampView(ViewStart);
    }

    // ----- the pictures -----

    /// <summary>A new grid when the strip's width (or the clip's length) changed. True: the pictures are other ones now.</summary>
    public bool Regrid(double cellWidth, double pictureHeight, bool force = false) {
        // At least six pictures, or three for a wide cut, so each still shows whole.
        int count = width > 0 ? Math.Max(cellWidth > pictureHeight ? 3 : 6, (int)Math.Round(InnerWidth / Math.Max(1, cellWidth))) : 14;
        double next = Span / count;
        if (!force && Math.Abs(next - CellMs) < 1e-6) return false;
        CellMs = next;
        Grid++;
        return true;
    }

    /// <summary>A cell exists if it starts before the clip ends (1 ms of slack for rounding).</summary>
    public bool Exists(int k) => k >= 0 && (!Known || k * CellMs < Duration - 1);
    public int VisibleFirst => Math.Max(0, (int)Math.Floor((ViewStart - RoomMs) / CellMs));
    public int VisibleLast => (int)Math.Ceiling((ViewStart + Span + RoomMs) / CellMs);
    public double MiddleOf(int k) => k * CellMs + CellMs / 2;

    /// <summary>The best next cell: on screen first, nearest the middle first, then one strip-width on each side in advance.
    /// -1 when none is wanted.</summary>
    public int Pick(Func<int, bool> wanted) {
        double center = ViewStart + Span / 2;
        int from = (int)Math.Floor((ViewStart - Span) / CellMs), to = (int)Math.Ceiling((ViewStart + 2 * Span) / CellMs);
        int best = -1;
        double bestScore = double.MaxValue;
        for (int k = Math.Max(0, from); k <= to; k++) {
            if (!Exists(k) || !wanted(k)) continue;
            double middle = MiddleOf(k);
            bool onScreen = middle >= ViewStart - CellMs && middle <= ViewStart + Span + CellMs;
            double score = (onScreen ? 0 : 1e12) + Math.Abs(middle - center);
            if (score < bestScore) { bestScore = score; best = k; }
        }
        return best;
    }

    // ----- the mouse -----

    /// <summary>The handle a press at x takes hold of. In a short part both are within reach, and then it is the nearer one.</summary>
    public int HandleAt(double x) {
        double left = X(Start), right = X(End);
        bool onStart = Math.Abs(x - left) <= 14 || x < left && left - x <= 16, onEnd = Math.Abs(x - right) <= 14 || x > right && x - right <= 16;
        if (onStart && onEnd) return Math.Abs(x - left) <= Math.Abs(x - right) ? StartHandle : EndHandle;
        return onStart ? StartHandle : onEnd ? EndHandle : None;
    }

    /// <summary>What the pointer can do at x: 0 a handle, 1 the pictures, 2 outside the part (which hint lights up).</summary>
    public int HintAt(double x) => HandleAt(x) != None ? 0 : x < X(Start) || x > X(End) ? 2 : 1;

    /// <summary>The pointer is a double arrow here.</summary>
    public bool ArrowsAt(double x) => Math.Abs(x - X(Start)) <= 14 || Math.Abs(x - X(End)) <= 14;

    public void Press(double x) {
        int handle = HandleAt(x);
        if (handle != None) { Dragging = handle; Active = handle; } else { Dragging = Panning; dragFrom = x; dragView = ViewStart; }
        EdgeDirection = 0;
    }

    public void Move(double x) {
        if (Dragging == None) return;
        if (Dragging == Panning) { ViewStart = ClampView(dragView - (x - dragFrom) / Math.Max(1e-9, PixelsPerMs)); return; }
        Place(Dragging, Ms(x));
        // Near the strip's ends, the strip follows the handle so the range can reach past what's shown.
        double zone = EdgeRoom + 12;
        EdgeDirection = x < zone ? -1 : x > width - zone ? 1 : 0;
    }

    /// <summary>One step of the strip following a handle that is held at its end (every 40 ms).</summary>
    public void EdgeStep() {
        if (Dragging is not (StartHandle or EndHandle) || EdgeDirection == 0) return;
        double next = ClampView(ViewStart + EdgeDirection * Span / 40);
        // (The video ends here: the handle stays where the pointer put it, which may be the very end.)
        if (next == ViewStart) return;
        ViewStart = next;
        Place(Dragging, EdgeDirection < 0 ? ViewStart : ViewStart + Span);
    }

    /// <summary>The button was let go. What had been held.</summary>
    public int Release() {
        int held = Dragging;
        Dragging = None;
        EdgeDirection = 0;
        return held;
    }

    /// <summary>One notch moves a quarter of the strip: down goes later (right), up goes earlier (left).</summary>
    public bool Wheel(double notches) {
        if (Dragging != None || notches == 0) return false;
        double moved = ClampView(ViewStart - notches * Span / 4);
        if (moved == ViewStart) return false;
        ViewStart = moved;
        return true;
    }

    /// <summary>Widens and narrows what shows around a place of the strip (Ctrl and the wheel).</summary>
    public bool Zoom(double notches, double x) {
        if (Dragging != None || notches == 0) return false;
        double ms = Ms(x), share = Math.Clamp((x - EdgeRoom) / InnerWidth, 0, 1);
        double most = Known ? Math.Max(500, Duration) : Math.Max(Span, 600000), length = Math.Clamp(Span * Math.Pow(1.35, -notches), Math.Min(400, most), most);
        if (Math.Abs(length - Span) < 0.01) return false;
        Span = length;
        ViewStart = ClampView(ms - share * length);
        Grid++;
        return true;
    }

    /// <summary>A double click outside the chosen part brings the nearer end there: left of it the start, right of it the
    /// end. Inside the part it pulls an end in to there, the one on that side of the moment: before it the start, after it
    /// the end (a moment outside the part: the nearer end).</summary>
    public int DoubleClick(double x) {
        int which = x < X(Start) ? StartHandle : x > X(End) ? EndHandle : None;
        if (which == None) {
            double at = Ms(x);
            if (Moment > Start && Moment < End) which = at < Moment ? StartHandle : EndHandle;
            else which = at - Start <= End - at ? StartHandle : EndHandle;
        }
        Active = which;
        Place(which, Ms(x));
        return which;
    }

    // ----- the buttons and keys -----

    /// <summary>Moves a handle by a small step and keeps it on screen.</summary>
    public void Nudge(int which, double delta) {
        Active = which;
        // Always at least one scene, so Shift + an arrow (a second) still moves when a scene is longer than that.
        if (delta != 0 && Math.Abs(delta) < SceneMs) delta = Math.Sign(delta) * SceneMs;
        Place(which, (which == StartHandle ? Start : End) + delta);
        double at = which == StartHandle ? Start : End;
        if (at < ViewStart || at > ViewStart + Span) ViewStart = ClampView(at - Span / 2);
    }

    /// <summary>A handle put at an exact time (typed, or "start here"); it may lie between two scenes.</summary>
    public void Set(int which, double ms) {
        Active = which;
        Place(which, ms, snap: false);
        double at = which == StartHandle ? Start : End;
        if (at < ViewStart || at > ViewStart + Span) ViewStart = ClampView(at - Span / 2);
    }

    /// <summary>Back to the scene the window was opened at.</summary>
    public void BackToMoment() => ViewStart = ClampView(Moment - Span / 2);

    // Handles sit on the scene grid, and the two stay at least one scene apart.
    void Place(int which, double ms, bool snap = true) {
        double gap = Math.Max(30, SceneMs), at = Clamp(snap ? Snap(ms) : ms);
        if (which == StartHandle) {
            Start = Math.Max(0, Math.Min(at, End - gap));
        } else {
            End = Clamp(Math.Max(at, Start + gap));
        }
    }

    /// <summary>"1:02.50", with hundredths: a scene can be as short as 0.03 s.</summary>
    public static string Clock(double ms) {
        long hundredths = (long)Math.Round(Math.Max(0, ms) / 10), seconds = hundredths / 100, minutes = seconds / 60;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return minutes >= 60 ? string.Format(c, "{0}:{1:00}:{2:00}.{3:00}", minutes / 60, minutes % 60, seconds % 60, hundredths % 100)
            : string.Format(c, "{0}:{1:00}.{2:00}", minutes, seconds % 60, hundredths % 100);
    }
}
