namespace AlbumPlayer.Core;

/// <summary>
/// Where the picture is in the large view, worked out in one place from four things: the room it has (the video
/// area, in pixels), the picture's own upright shape, and how the person turned, zoomed and moved it. The player
/// is told to draw it there, the box and the bar are drawn from the same numbers, and a click is judged against
/// them, so what is drawn and what is hit can't drift apart.
///
/// The rules are the old app's (Viewer.cs PictureRect, LeastZoom, CircleZoom, ApplyZoom): zoom 1 is the upright
/// picture fitted into the room; turned, its box may then stick out, and the wheel goes down only as far as the
/// whole turned picture fits.
/// </summary>
public readonly record struct ViewLayout(SizeD Room, double UprightAspect, ViewPose Pose) {
    public const double MaxZoom = 8, TurnCircle = 0.96;

    public bool HasPicture => UprightAspect > 0 && Room.Width > 0 && Room.Height > 0;

    /// <summary>The largest box of this shape (width over height) inside a room.</summary>
    public static SizeD Fit(double aspect, SizeD room) {
        if (aspect <= 0 || room.Width <= 0 || room.Height <= 0) return default;
        return room.Width / room.Height > aspect ? new SizeD(room.Height * aspect, room.Height) : new SizeD(room.Width, room.Width / aspect);
    }

    /// <summary>The box around a picture of this size turned by this many degrees.</summary>
    public static SizeD TurnedBox(SizeD upright, double degrees) {
        double angle = degrees * Math.PI / 180, cos = Math.Abs(Math.Cos(angle)), sin = Math.Abs(Math.Sin(angle));
        return new SizeD(upright.Width * cos + upright.Height * sin, upright.Width * sin + upright.Height * cos);
    }

    /// <summary>The upright picture as big as it is on screen at zoom 1.</summary>
    public SizeD UprightFit => Fit(UprightAspect, Room);

    /// <summary>The upright picture as big as it is on screen now (before its turn).</summary>
    public SizeD Picture { get { var fit = UprightFit; return new SizeD(fit.Width * Pose.Zoom, fit.Height * Pose.Zoom); } }

    /// <summary>The turned picture's box as big as it is on screen now.</summary>
    public SizeD Box => TurnedBox(Picture, Pose.Rotation);

    /// <summary>How far the picture's middle is from the room's middle, in pixels.</summary>
    public PointD PanPixels => new(Pose.PanX * Room.Width, Pose.PanY * Room.Height);

    /// <summary>The middle of the picture, in pixels of the room.</summary>
    public PointD Middle => new(Room.Width / 2 + Pose.PanX * Room.Width, Room.Height / 2 + Pose.PanY * Room.Height);

    /// <summary>Where the whole turned picture is, before the edge of the room cuts it off.</summary>
    public RectD PictureRect {
        get {
            var box = Box;
            var middle = Middle;
            return new RectD(middle.X - box.Width / 2, middle.Y - box.Height / 2, box.Width, box.Height);
        }
    }

    public bool Overflows {
        get { var box = Box; return box.Width > Room.Width + 0.5 || box.Height > Room.Height + 0.5; }
    }

    /// <summary>The zoom at which the whole turned picture just fits (never above 1).</summary>
    public double LeastZoom {
        get {
            var box = TurnedBox(UprightFit, Pose.Rotation);
            if (box.Width <= 0 || box.Height <= 0) return 1;
            return Math.Min(1, Math.Min(Room.Width / box.Width, Room.Height / box.Height));
        }
    }

    /// <summary>Small enough that the picture's corners never reach the edge of the room, at any angle.</summary>
    public double CircleZoom {
        get {
            var upright = UprightFit;
            double across = Math.Sqrt(upright.Width * upright.Width + upright.Height * upright.Height);
            return across <= 0 ? 1 : Math.Min(1, TurnCircle * Math.Min(Room.Width, Room.Height) / across);
        }
    }

    /// <summary>The pose with the picture moved only as far as it sticks out of the room.</summary>
    public ViewPose Clamped() {
        var box = Box;
        double roomX = Math.Max(0, (box.Width - Room.Width) / 2), roomY = Math.Max(0, (box.Height - Room.Height) / 2);
        var pan = PanPixels;
        double x = Math.Clamp(pan.X, -roomX, roomX), y = Math.Clamp(pan.Y, -roomY, roomY);
        return Pose with { PanX = Room.Width > 0 ? x / Room.Width : 0, PanY = Room.Height > 0 ? y / Room.Height : 0 };
    }

    /// <summary>
    /// A new zoom around a spot that stays where it is (usually the pointer; the middle when left out). The picture
    /// may get smaller only down to where it all fits, or as small as it already is. Close to 1 snaps to 1.
    /// </summary>
    public ViewPose Zoomed(double value, PointD? about = null) {
        double least = Math.Min(Pose.Zoom, LeastZoom);
        value = Math.Clamp(value, least, MaxZoom);
        if (value != least && Math.Abs(value - 1) < 0.03) value = 1;
        var middle = new PointD(Room.Width / 2, Room.Height / 2);
        var spot = about ?? middle;
        var pan = PanPixels;
        double fromX = spot.X - middle.X - pan.X, fromY = spot.Y - middle.Y - pan.Y;
        double ratio = Pose.Zoom > 0 ? value / Pose.Zoom : 1;
        double panX = spot.X - middle.X - fromX * ratio, panY = spot.Y - middle.Y - fromY * ratio;
        var next = this with { Pose = Pose with { Zoom = value, PanX = Room.Width > 0 ? panX / Room.Width : 0, PanY = Room.Height > 0 ? panY / Room.Height : 0 } };
        return next.Clamped();
    }

    /// <summary>Moved by this many pixels (a drag), kept inside what sticks out.</summary>
    public ViewPose Moved(double dx, double dy) {
        var next = this with { Pose = Pose with { PanX = Pose.PanX + (Room.Width > 0 ? dx / Room.Width : 0), PanY = Pose.PanY + (Room.Height > 0 ? dy / Room.Height : 0) } };
        return next.Clamped();
    }

    // ----- what the player is told -----

    /// <summary>
    /// The numbers for the player. Upright: it fits the picture into the room by itself, and is told how much bigger than
    /// that to draw it (as a power of two) and how far to move it (in parts of the drawn size). Turned: it keeps out of it
    /// (keepaspect=no: the whole stored picture goes to the shaders, as big as the room), and the turn's shader draws the
    /// picture where it belongs: how big it is on screen before its turn, the turn, and where its middle is (in parts of
    /// the room, from the room's middle). Told to zoom a turned picture, the player cuts off what lies outside the room
    /// before the shader gets it, so a picture cut already was turned.
    /// </summary>
    public PlayerPlacement ForPlayer() {
        if (!HasPicture) return PlayerPlacement.Plain;
        var box = Box;
        if (Math.Abs(Pose.Rotation % 360) > 0.0001) {
            double angle = Pose.Rotation * Math.PI / 180;
            var picture = Picture;
            return new PlayerPlacement(0, 0, 0, true, Math.Cos(angle), Math.Sin(angle), picture.Width, picture.Height, Pose.PanX, Pose.PanY);
        }
        var ownFit = Fit(box.Height > 0 ? box.Width / box.Height : 0, Room);
        double scale = ownFit.Width > 0 ? box.Width / ownFit.Width : 1;
        var pan = PanPixels;
        return new PlayerPlacement(
            Zoom: Math.Log2(Math.Max(0.01, scale)),
            PanX: box.Width > 0 ? pan.X / box.Width : 0,
            PanY: box.Height > 0 ? pan.Y / box.Height : 0,
            Turned: false, Cos: 1, Sin: 0, PictureWidth: box.Width, PictureHeight: box.Height, ShiftX: Pose.PanX, ShiftY: Pose.PanY);
    }

    // ----- between the screen and the picture -----

    /// <summary>A point of the room as a place on the upright picture (0..1 each way; outside when off the picture).</summary>
    public PointD ToPicture(PointD screen) {
        var middle = Middle;
        var local = Turn(new PointD(screen.X - middle.X, screen.Y - middle.Y), -Pose.Rotation);
        var picture = Picture;
        return picture.Width <= 0 || picture.Height <= 0 ? default : new PointD(0.5 + local.X / picture.Width, 0.5 + local.Y / picture.Height);
    }

    public PointD ToScreen(PointD onPicture) {
        var picture = Picture;
        var local = Turn(new PointD((onPicture.X - 0.5) * picture.Width, (onPicture.Y - 0.5) * picture.Height), Pose.Rotation);
        var middle = Middle;
        return new PointD(middle.X + local.X, middle.Y + local.Y);
    }

    public static PointD Turn(PointD v, double degrees) {
        double a = degrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        return new PointD(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    /// <summary>
    /// Everything that shows in the room right now, as a part of the upright picture at the picture's turn (the
    /// old app's ViewFraming.CoverFrame): the whole picture while it is not zoomed in. A capture "as shown" and a
    /// new cover start from this.
    /// </summary>
    public CropFraction VisibleCrop() {
        var picture = Picture;
        if (picture.Width <= 0 || picture.Height <= 0) return CropFraction.Whole;
        var box = Box;
        double shownW = Math.Min(box.Width, Room.Width), shownH = Math.Min(box.Height, Room.Height);
        var pan = PanPixels;
        // The middle of what shows, measured from the picture's middle, in the picture's own turned frame.
        double offX = Math.Clamp(-pan.X, -(box.Width - shownW) / 2, (box.Width - shownW) / 2), offY = Math.Clamp(-pan.Y, -(box.Height - shownH) / 2, (box.Height - shownH) / 2);
        var middle = Turn(new PointD(offX, offY), -Pose.Rotation);
        double w = shownW / picture.Width, h = shownH / picture.Height;
        return new CropFraction(0.5 + middle.X / picture.Width - w / 2, 0.5 + middle.Y / picture.Height - h / 2, w, h);
    }
}

/// <summary>What the player is told so the picture sits where <see cref="ViewLayout"/> says.</summary>
public readonly record struct PlayerPlacement(double Zoom, double PanX, double PanY, bool Turned, double Cos, double Sin, double PictureWidth, double PictureHeight, double ShiftX, double ShiftY) {
    public static readonly PlayerPlacement Plain = new(0, 0, 0, false, 1, 0, 1, 1, 0, 0);

    /// <summary>The same for the picture as it is stored. The player turns a video that says it lies on its side (or stands on
    /// its head) after the shaders, so for them the room is turned the other way: the two sides and the place of the middle change over.</summary>
    public PlayerPlacement ForStored(int metaRotate) => ((metaRotate % 360 + 360) % 360) switch {
        90 => this with { PictureWidth = PictureHeight, PictureHeight = PictureWidth, ShiftX = ShiftY, ShiftY = -ShiftX },
        180 => this with { ShiftX = -ShiftX, ShiftY = -ShiftY },
        270 => this with { PictureWidth = PictureHeight, PictureHeight = PictureWidth, ShiftX = -ShiftY, ShiftY = ShiftX },
        _ => this,
    };
}

/// <summary>
/// Which piece of the picture the player hands to a shader. What lies outside the room is cut off before any shader gets the
/// picture, in whole dots of the stored one, so a shader that has to know where on the picture a dot is needs the player's own
/// arithmetic for it (mpv's video/out/aspect.c, its whole numbers and its floats as they are there). The player says afterward
/// how far the picture reaches past the room ("osd-dimensions": ml, mt, mr, mb); <see cref="Margins"/> says the same at the
/// moment it is told to zoom, so that nothing lags behind the picture while that is moved.
/// </summary>
public static class PlayerCrop {
    /// <summary>How far the drawn picture is from the room's sides, in whole dots (less than 0: past it).</summary>
    public static (int Left, int Top, int Right, int Bottom) Margins(int roomWidth, int roomHeight, int width, int height, int shownWidth, int shownHeight, double zoom, double panX, double panY) {
        if (roomWidth <= 0 || roomHeight <= 0 || shownWidth <= 0 || shownHeight <= 0) return default;
        int wide = roomWidth, tall = (int)((float)roomWidth / shownWidth * shownHeight);
        if (tall > roomHeight || tall < height) {
            int narrow = (int)((float)roomHeight / shownHeight * shownWidth);
            if (narrow <= roomWidth) { tall = roomHeight; wide = narrow; }
        }
        static (int, int) Side(int room, int drawn, float zoom, float pan) {
            drawn = Math.Max(1, (int)(drawn * MathF.Pow(2, zoom)));
            int start = (int)((room - drawn) * 0.5f + pan * drawn);
            return (start, room - (start + drawn));
        }
        var (left, right) = Side(roomWidth, wide, (float)zoom, (float)panX);
        var (top, bottom) = Side(roomHeight, tall, (float)zoom, (float)panY);
        return (left, top, right, bottom);
    }

    /// <summary>The piece of the stored picture that is drawn, in parts of it. <paramref name="width"/> and <paramref name="height"/>:
    /// its size as it stands upright, in stored dots.</summary>
    public static RectD Piece((int Left, int Top, int Right, int Bottom) margins, int roomWidth, int roomHeight, int width, int height, int metaRotate) {
        static (double, double) Side(int from, int to, int room, int source) {
            int drawn = room - from - to;
            if (drawn <= 0 || source <= 0) return (0, 1);
            long start = from < 0 ? -(long)from * source / drawn : 0, end = source - (to < 0 ? -(long)to * source / drawn : 0);
            return end <= start ? (0, 1) : (start / (double)source, end / (double)source);
        }
        var (u0, u1) = Side(margins.Left, margins.Right, roomWidth, width);
        var (v0, v1) = Side(margins.Top, margins.Bottom, roomHeight, height);
        return ((metaRotate % 360 + 360) % 360) switch {
            90 => new RectD(v0, 1 - u1, v1 - v0, u1 - u0),
            180 => new RectD(1 - u1, 1 - v1, u1 - u0, v1 - v0),
            270 => new RectD(1 - v1, u0, v1 - v0, u1 - u0),
            _ => new RectD(u0, v0, u1 - u0, v1 - v0),
        };
    }
}

/// <summary>A small turn, the old app's rule (Viewer.Turn): by the chosen step, never stepping over a quarter turn.</summary>
public static class TurnRules {
    /// <summary>The angle after one press (0..359) and whether it landed on a quarter turn (a held key rests there).</summary>
    public static (int Degrees, bool Rests) Step(int turn, int direction, int step) {
        step = Math.Max(1, step);
        int to = turn + direction * step;
        int quarter = direction > 0 ? (int)Math.Floor(turn / 90.0) * 90 + 90 : (int)Math.Ceiling(turn / 90.0) * 90 - 90;
        bool rests = direction > 0 ? to >= quarter : to <= quarter;
        if (rests) to = quarter;
        return (((to % 360) + 360) % 360, rests);
    }

    /// <summary>Alt+K: a quarter turn to the right each time.</summary>
    public static int Quarter(int turn) => ((int)Math.Floor(turn / 90.0) * 90 + 90) % 360;

    /// <summary>A quarter turn to the left; from in between, to the quarter just left of it.</summary>
    public static int QuarterLeft(int turn) => ((int)Math.Ceiling(turn / 90.0) * 90 - 90 + 360) % 360;

    /// <summary>How the angle is said: -179..180.</summary>
    public static int Shown(int turn) => turn > 180 ? turn - 360 : turn;

    /// <summary>
    /// How far a line drawn on the screen is from lying level or standing straight, whichever is nearer: −45.45 degrees,
    /// clockwise, as the turn is. (dx, dy): from where it began to where it ended, y down. Its angle a = atan2(dy, dx) is
    /// taken to the nearest quarter, tilt = a − 90·round(a / 90); the picture turned by −tilt more makes the line level
    /// (or upright). A line from (100, 100) to (300, 110): a = 2.86°, so the turn goes 2.86° to the left.
    /// </summary>
    public static double Tilt(double dx, double dy) {
        double a = Math.Atan2(dy, dx) * 180 / Math.PI;
        return a - 90 * Math.Round(a / 90);
    }
}
