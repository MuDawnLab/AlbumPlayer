namespace AlbumPlayer.Core;

/// <summary>
/// Drawing and changing the spots that are adjusted on their own: the rules without any screen toolkit (the old app's
/// MotionDrawLayer for its kinds 'g' and 'o'). Dragging draws one; a press on another spot picks it, and a drag that begins
/// there draws a new one all the same; the chosen one moves when it is dragged and has eight handles; the right button takes
/// the one under it away. The large view's player and the preview of a moving picture both use it, with the same numbers.
/// All places are in pixels of the room; a spot itself is kept as parts of the upright picture.
/// </summary>
public sealed class SpotModel {
    public const double DragFrom = 4, Handle = 4, Reach = 7;
    const int MostUndo = 50;

    // What the next one begins with, kept while the program runs (the old app's DrawPreferences): its shape, values and edge.
    sealed record Next(SpotShape Shape, AdjustValues Values, int Feather);
    static volatile Next next = new(SpotShape.Box, AdjustSpot.FirstValues, AdjustSpot.FirstFeather);

    readonly List<(AdjustSpots Spots, int Chosen)> undo = new(), redo = new();
    AdjustSpots spots = AdjustSpots.None;
    AdjustSpot? pending, from;
    LightStyle style = LightStyle.Soft;
    int chosen = -1, handle = -1, pickOnClick = -1, lastEdited = -1;
    long lastEdit;
    bool editing, dragging, drawing, started;
    PointD pressAt;

    /// <summary>Screen scale × "text and button size": handles and their reach are that much bigger.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>The spots are being drawn and changed here: they have their lines, and the mouse is theirs.</summary>
    public bool Editing => editing;
    public bool Dragging => dragging;
    public bool HasChosen => ChosenSpot != null;
    public int Chosen => chosen;
    /// <summary>The spots as they are kept.</summary>
    public AdjustSpots Kept => spots;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool Full => spots.All.Count >= AdjustSpot.Most;

    /// <summary>The spots as they show right now, the one being drawn or changed among them.</summary>
    public IReadOnlyList<AdjustSpot> Now {
        get {
            if (pending == null) return spots.All;
            var list = spots.All.ToList();
            if (drawing) list.Add(pending); else if (chosen >= 0 && chosen < list.Count) list[chosen] = pending;
            return list;
        }
    }

    /// <summary>What has to be drawn: while they are edited all of them (a spot whose values pass through 0 does not come and go), else those that change something.</summary>
    public IReadOnlyList<AdjustSpot> Drawn => editing ? Now : spots.Showing;

    public AdjustSpot? ChosenSpot => chosen >= 0 && chosen < spots.All.Count ? spots.All[chosen] : null;
    /// <summary>The values the lines show: the chosen one's, or what the next one begins with.</summary>
    public AdjustValues Values => ChosenSpot?.Values ?? next.Values;
    public int Feather => ChosenSpot?.Feather ?? next.Feather;
    public SpotShape Shape => ChosenSpot?.Shape ?? next.Shape;
    public LightStyle Style => Values.Brightness != 0 ? Light.Style(Values.Brightness) : style;

    /// <summary>All of them at once, from somewhere else (another file, a thumbnail that is changed, all back to normal): nothing
    /// is chosen, and there is nothing to undo.</summary>
    public void Put(AdjustSpots to) {
        Cancel();
        chosen = lastEdited = -1;
        undo.Clear();
        redo.Clear();
        spots = to;
    }

    public void SetEditing(bool on) {
        if (editing == on) return;
        Cancel();
        chosen = lastEdited = -1;
        editing = on;
    }

    // ----- what the lines and the buttons do -----

    /// <summary>The next one's shape; a chosen one becomes it.</summary>
    public bool SetShape(SpotShape to) {
        next = next with { Shape = to };
        if (ChosenSpot is not { } spot || spot.Shape == to) return false;
        Cancel();
        Remember();
        Replace(chosen, spot with { Shape = to });
        return true;
    }

    /// <summary>The chosen one's values and edge, or the next one's. Holding a key changes them many times a second: changes of the
    /// same one within a second are one step to undo.</summary>
    public bool SetValues(AdjustValues values, int feather) {
        values = values.Clamped();
        feather = Math.Clamp(feather, 0, 100);
        next = next with { Values = values, Feather = feather };
        if (ChosenSpot is not { } spot || spot.Values == values && spot.Feather == feather) return false;
        Cancel();
        long now = Environment.TickCount64;
        if (lastEdited != chosen || now - lastEdit > 1000 || undo.Count == 0) Remember(); else redo.Clear();
        lastEdit = now;
        lastEdited = chosen;
        Replace(chosen, spot with { Values = values, Feather = feather });
        return true;
    }

    public int Field(int field) => Field(Values, field);

    /// <summary>A line of the adjust lines: 0 brightness level, 1 contrast, 2 saturation, 3 color temperature, 4 sharpness, and the
    /// whole picture's only, 5 bright areas, 6 dark areas, 7 vibrance (a spot's are always 0).</summary>
    public static int Field(AdjustValues v, int field) => field switch {
        0 => Light.Level(v.Brightness), 1 => v.Contrast, 2 => v.Saturation, 3 => v.Temperature, 4 => v.Sharpness, 5 => v.Highlights, 6 => v.Shadows, 7 => v.Vibrance, _ => 0,
    };

    /// <summary>One of its lines: 0 brightness level, 1 contrast, 2 saturation, 3 color temperature, 4 sharpness.</summary>
    /// <remarks>The bright areas, the dark areas and vibrance (5, 6, 7) are the whole picture's only: a spot takes none.</remarks>
    public bool SetField(int field, int value) => field is >= 0 and <= 4 && SetValues(field switch {
        0 => Values with { Brightness = Light.Encode(value, Style) }, 1 => Values with { Contrast = value }, 2 => Values with { Saturation = value }, 3 => Values with { Temperature = value }, _ => Values with { Sharpness = value },
    }, Feather);

    public bool SetStyle(LightStyle to) {
        style = to;
        return SetValues(Values with { Brightness = Light.Encode(Light.Level(Values.Brightness), to) }, Feather);
    }

    public bool DeleteChosen() => Delete(chosen);

    bool Delete(int index) {
        Cancel();
        if (index < 0 || index >= spots.All.Count) return false;
        Remember();
        spots = AdjustSpots.Of(spots.All.Where((_, i) => i != index));
        chosen = lastEdited = -1;
        return true;
    }

    /// <summary>The one under a place goes (the right button).</summary>
    public bool DeleteAt(AreaView view, PointD p) => editing && !dragging && Delete(SpotAt(view, p));

    public bool Undo() => Back(undo, redo);
    public bool Redo() => Back(redo, undo);

    bool Back(List<(AdjustSpots Spots, int Chosen)> source, List<(AdjustSpots Spots, int Chosen)> into) {
        Cancel();
        if (source.Count == 0) return false;
        Keep(into);
        (spots, chosen) = source[^1];
        source.RemoveAt(source.Count - 1);
        lastEdited = -1;
        return true;
    }

    void Remember() { Keep(undo); redo.Clear(); }

    void Keep(List<(AdjustSpots Spots, int Chosen)> history) {
        if (history.Count == MostUndo) history.RemoveAt(0);
        history.Add((spots, chosen));
    }

    void Replace(int index, AdjustSpot spot) => spots = AdjustSpots.Of(spots.All.Select((s, i) => i == index ? spot : s));

    // ----- places -----

    static PointD Turned(PointD v, double degrees) => ViewLayout.Turn(v, degrees);

    // A point in the spot's own frame, from its middle.
    static PointD Local(PointD p, PointD middle, double tilt) => Turned(new PointD(p.X - middle.X, p.Y - middle.Y), -tilt);

    /// <summary>Its outline on screen, clockwise.</summary>
    public static PointD[] Outline(AreaView view, AdjustSpot spot) {
        var (middle, size, tilt) = AreaModel.ToScreen(view, spot.Area);
        if (spot.Shape == SpotShape.Box) return AreaModel.Corners(middle, size, tilt);
        int steps = Math.Clamp((int)((size.Width + size.Height) / 8), 32, 160);
        var line = new PointD[steps];
        for (int i = 0; i < steps; i++) {
            double a = 2 * Math.PI * i / steps;
            var at = Turned(new PointD(Math.Cos(a) * size.Width / 2, Math.Sin(a) * size.Height / 2), tilt);
            line[i] = new PointD(middle.X + at.X, middle.Y + at.Y);
        }
        return line;
    }

    // The handles in the spot's own frame: corners clockwise from the top left, then the sides from the top.
    static readonly (int X, int Y)[] Ways = [(-1, -1), (1, -1), (1, 1), (-1, 1), (0, -1), (1, 0), (0, 1), (-1, 0)];

    // A side's middle has one only when the side is long enough to keep it apart from the corners.
    bool HasHandle(int i, SizeD size) => i < 4 || (Ways[i].X == 0 ? size.Width : size.Height) >= 6 * Handle * Scale;

    /// <summary>Where the chosen one's handles are on screen.</summary>
    public List<PointD> Handles(AreaView view, AdjustSpot spot) {
        var (middle, size, tilt) = AreaModel.ToScreen(view, spot.Area);
        var list = new List<PointD>(8);
        for (int i = 0; i < 8; i++) {
            if (!HasHandle(i, size)) continue;
            var at = Turned(new PointD(Ways[i].X * size.Width / 2, Ways[i].Y * size.Height / 2), tilt);
            list.Add(new PointD(middle.X + at.X, middle.Y + at.Y));
        }
        return list;
    }

    // The nearest handle of the chosen one within reach (corners first on a tie), -1 for none.
    int HandleAt(AreaView view, PointD p) {
        if (ChosenSpot is not { } spot) return -1;
        var (middle, size, tilt) = AreaModel.ToScreen(view, spot.Area);
        var local = Local(p, middle, tilt);
        int best = -1;
        double reach = Reach * Scale + 0.0001;
        for (int i = 0; i < 8; i++) {
            if (!HasHandle(i, size)) continue;
            double dx = local.X - Ways[i].X * size.Width / 2, dy = local.Y - Ways[i].Y * size.Height / 2, distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < reach) { best = i; reach = distance; }
        }
        return best;
    }

    int SpotAt(AreaView view, PointD p) {
        for (int i = spots.All.Count - 1; i >= 0; i--) {
            var (middle, size, tilt) = AreaModel.ToScreen(view, spots.All[i].Area);
            var at = Local(p, middle, tilt);
            double x = at.X / Math.Max(1e-9, size.Width / 2), y = at.Y / Math.Max(1e-9, size.Height / 2);
            if (spots.All[i].Shape == SpotShape.Ellipse ? x * x + y * y <= 1 : Math.Abs(x) <= 1 && Math.Abs(y) <= 1) return i;
        }
        return -1;
    }

    /// <summary>What the pointer would do at a place.</summary>
    public AreaPointer PointerAt(AreaView view, PointD p) {
        int at = HandleAt(view, p);
        if (at >= 0) {
            var pull = Turned(new PointD(Ways[at].X, Ways[at].Y), AreaModel.ToScreen(view, ChosenSpot!.Area).Tilt);
            if (at < 4) return (pull.X < 0) == (pull.Y < 0) ? AreaPointer.DiagonalDown : AreaPointer.DiagonalUp;
            return Math.Abs(pull.X) >= Math.Abs(pull.Y) ? AreaPointer.Horizontal : AreaPointer.Vertical;
        }
        return chosen >= 0 && SpotAt(view, p) == chosen ? AreaPointer.Move : AreaPointer.Cross;
    }

    // ----- the mouse -----

    /// <summary>A press in the room. True: it is held from here on. <paramref name="full"/>: a drag here would draw one more than there can be.</summary>
    public bool Press(AreaView view, PointD p, out bool full) {
        full = false;
        if (!editing || !view.Usable) return false;
        Cancel();
        pressAt = p;
        pickOnClick = -1;
        handle = HandleAt(view, p);
        if (handle < 0) {
            int hit = SpotAt(view, p);
            if (hit >= 0 && hit != chosen) { pickOnClick = hit; hit = -1; }
            if (hit != chosen) lastEdited = -1;
            chosen = hit;
        }
        drawing = chosen < 0;
        from = ChosenSpot;
        full = drawing && pickOnClick < 0 && Full;
        dragging = true;
        started = false;
        return true;
    }

    public void Drag(AreaView view, PointD p, bool square = false) {
        if (!dragging || !view.Usable) return;
        if (!started && Math.Abs(p.X - pressAt.X) <= DragFrom * Scale && Math.Abs(p.Y - pressAt.Y) <= DragFrom * Scale) return;
        if (drawing && Full) return;
        started = true;
        pending = drawing ? Drawing(view, p, square) : handle >= 0 ? Resized(view, p, square) : Moved(view, p);
    }

    /// <summary>The button came up. True: the spots are other ones now.</summary>
    public bool Release(AreaView view, PointD p, bool square = false) {
        if (!dragging) return false;
        Drag(view, p, square);
        var made = pending;
        int pick = pickOnClick;
        bool drew = drawing, moved = started;
        Cancel();
        if (!moved) { if (drew && pick >= 0) chosen = pick; return false; }
        if (made == null || made.Place.IsEmpty) return false;
        made = made.Tidy();
        if (drew) {
            if (Full) return false;
            Remember();
            spots = AdjustSpots.Of(spots.All.Append(made));
            chosen = spots.All.Count - 1;
        } else {
            if (ChosenSpot == null || made == ChosenSpot) return false;
            Remember();
            Replace(chosen, made);
        }
        lastEdited = -1;
        return true;
    }

    /// <summary>A drag that ends without changing anything. True: there was one.</summary>
    public bool Cancel() {
        bool was = dragging;
        dragging = false;
        started = false;
        pending = null;
        handle = pickOnClick = -1;
        return was;
    }

    const double Smallest = 3;

    static bool Upright(double turn) => Math.Abs(turn % 360) < 0.01;

    // Upright, what reaches past the picture is cut off (there is nothing outside to adjust).
    static AdjustSpot? OnPicture(AdjustSpot spot, AreaView view) {
        if (!Upright(spot.Turn)) return spot;
        return AreaModel.KeepOnPicture(spot.Area, view.Upright, 0) is { } kept ? spot with { Place = kept.Fraction } : null;
    }

    static PointD Inside(RectD room, PointD p) => new(Math.Clamp(p.X, room.Left, room.Right), Math.Clamp(p.Y, room.Top, room.Bottom));

    AdjustSpot? Drawing(AreaView view, PointD p, bool square) {
        p = Inside(view.Room, p);
        double w = p.X - pressAt.X, h = p.Y - pressAt.Y;
        if (square) { double side = Math.Max(Math.Abs(w), Math.Abs(h)); w = w < 0 ? -side : side; h = h < 0 ? -side : side; }
        if (Math.Abs(w) < Smallest * Scale || Math.Abs(h) < Smallest * Scale) return pending;
        var area = AreaModel.FromScreen(view, new PointD(pressAt.X + w / 2, pressAt.Y + h / 2), new SizeD(Math.Abs(w), Math.Abs(h)), view.Turn);
        return OnPicture(new AdjustSpot(next.Shape, area.Fraction, area.Turn, next.Values, next.Feather), view) ?? pending;
    }

    AdjustSpot Moved(AreaView view, PointD p) {
        var spot = from!;
        var (middle, size, _) = AreaModel.ToScreen(view, spot.Area);
        var area = AreaModel.FromScreen(view, Inside(view.Room, new PointD(middle.X + p.X - pressAt.X, middle.Y + p.Y - pressAt.Y)), size, spot.Turn);
        var f = area.Fraction;
        // Upright, all of it stays on the picture.
        if (Upright(spot.Turn)) f = f with { X = Math.Clamp(f.X, 0, Math.Max(0, 1 - f.Width)), Y = Math.Clamp(f.Y, 0, Math.Max(0, 1 - f.Height)) };
        return spot with { Place = f };
    }

    AdjustSpot Resized(AreaView view, PointD p, bool square) {
        var spot = from!;
        var (middle, size, tilt) = AreaModel.ToScreen(view, spot.Area);
        var at = Local(p, middle, tilt);
        var (wayX, wayY) = Ways[handle];
        double least = Smallest * Scale, left = -size.Width / 2, right = -left, top = -size.Height / 2, bottom = -top;
        // A corner pulls from the opposite corner, a side only itself.
        if (wayX != 0) { double stay = -wayX * size.Width / 2, to = Math.Abs(at.X - stay) < least ? stay + wayX * least : at.X; (left, right) = (Math.Min(stay, to), Math.Max(stay, to)); }
        if (wayY != 0) { double stay = -wayY * size.Height / 2, to = Math.Abs(at.Y - stay) < least ? stay + wayY * least : at.Y; (top, bottom) = (Math.Min(stay, to), Math.Max(stay, to)); }
        if (square && wayX != 0 && wayY != 0) {
            double side = Math.Max(right - left, bottom - top), stayX = -wayX * size.Width / 2, stayY = -wayY * size.Height / 2;
            (left, right) = at.X < stayX ? (stayX - side, stayX) : (stayX, stayX + side);
            (top, bottom) = at.Y < stayY ? (stayY - side, stayY) : (stayY, stayY + side);
        }
        var mid = Turned(new PointD((left + right) / 2, (top + bottom) / 2), tilt);
        var area = AreaModel.FromScreen(view, new PointD(middle.X + mid.X, middle.Y + mid.Y), new SizeD(right - left, bottom - top), spot.Turn);
        return OnPicture(spot with { Place = area.Fraction }, view) ?? pending ?? spot;
    }
}

/// <summary>
/// What the spots look like while they are edited (the old app's: "a thin dashed line shows where each one is", and the chosen
/// one has a dashed line on black and small square handles). Nothing like the box that says where to cut
/// (<see cref="FrameLook"/>). Plain arithmetic in pixels of the screen: the player (ASS) and the preview of a moving picture draw
/// these same shapes.
/// </summary>
public static class SpotLook {
    /// <summary>One thing that is drawn: outlines filled together as one, black or white, and how solid.</summary>
    public readonly record struct Piece(IReadOnlyList<PointD[]> Shape, bool White, double Opacity);

    public static List<Piece> Of(SpotModel model, AreaView view) {
        var pieces = new List<Piece>();
        if (!model.Editing || !view.Usable) return pieces;
        double u = model.Scale;
        var now = model.Now;
        int chosen = model.Dragging && now.Count > model.Kept.All.Count ? now.Count - 1 : model.Chosen;
        for (int i = 0; i < now.Count; i++) {
            if (i == chosen) continue;
            var line = SpotModel.Outline(view, now[i]);
            pieces.Add(new Piece(Dashes(line, Math.Max(1, Math.Round(u)) + 1, 0, 0), false, 0.22));
            pieces.Add(new Piece(Dashes(line, Math.Max(1, Math.Round(u)), 2 * u, 3 * u), true, 0.75));
        }
        if (chosen < 0 || chosen >= now.Count) return pieces;
        var outline = SpotModel.Outline(view, now[chosen]);
        pieces.Add(new Piece(Dashes(outline, Math.Max(2, Math.Round(2.5 * u)), 0, 0), false, 0.85));
        pieces.Add(new Piece(Dashes(outline, Math.Max(1, Math.Round(u)), 4 * u, 4 * u), true, 1));
        // (None while it is being drawn.)
        if (model.Dragging && now.Count > model.Kept.All.Count) return pieces;
        double half = Math.Round(SpotModel.Handle * u), rim = Math.Max(1, Math.Round(u));
        var black = new List<PointD[]>();
        var white = new List<PointD[]>();
        foreach (var at in model.Handles(view, now[chosen])) {
            black.Add(Box(at, half + rim));
            white.Add(Box(at, half));
        }
        pieces.Add(new Piece(black, false, 1));
        pieces.Add(new Piece(white, true, 1));
        return pieces;
    }

    static PointD[] Box(PointD at, double half) {
        double x = Math.Round(at.X), y = Math.Round(at.Y);
        return [new(x - half, y - half), new(x + half, y - half), new(x + half, y + half), new(x - half, y + half)];
    }

    // A closed line as strokes: whole (dash 0), or in dashes. A long line has longer dashes, never more than a few hundred.
    static List<PointD[]> Dashes(PointD[] line, double thick, double dash, double gap) {
        var strokes = new List<PointD[]>();
        double whole = 0;
        for (int i = 0; i < line.Length; i++) whole += Apart(line[i], line[(i + 1) % line.Length]);
        if (whole < 0.5) return strokes;
        if (dash <= 0) {
            for (int i = 0; i < line.Length; i++) Stroke(strokes, line[i], line[(i + 1) % line.Length], thick, line.Length == 4 ? thick / 2 : 0);
            return strokes;
        }
        double longer = Math.Max(1, whole / (dash + gap) / 240);
        dash *= longer;
        gap *= longer;
        // Whole numbers of dashes go round, so none is cut at the end.
        double step = whole / Math.Max(1, Math.Round(whole / (dash + gap))), at = 0, next = 0;
        dash = step * dash / (dash + gap);
        for (int i = 0; i < line.Length; i++) {
            PointD a = line[i], b = line[(i + 1) % line.Length];
            double length = Apart(a, b);
            if (length < 1e-9) continue;
            PointD On(double d) => new(a.X + (b.X - a.X) * d / length, a.Y + (b.Y - a.Y) * d / length);
            // The dashes that lie on this side, also the rest of one that began on the side before.
            while (next < at + length - 1e-9) {
                double f = Math.Max(0, next - at), t = Math.Min(length, next + dash - at);
                if (t > f) Stroke(strokes, On(f), On(t), thick, 0);
                if (next + dash > at + length) break;
                next += step;
            }
            at += length;
        }
        return strokes;
    }

    static double Apart(PointD a, PointD b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    // (Always clockwise: strokes that lie over each other are one shape.)
    static void Stroke(List<PointD[]> into, PointD a, PointD b, double thick, double over) {
        double length = Apart(a, b);
        if (length < 1e-6) return;
        double ux = (b.X - a.X) / length, uy = (b.Y - a.Y) / length, nx = -uy * thick / 2, ny = ux * thick / 2;
        a = new PointD(a.X - ux * over, a.Y - uy * over);
        b = new PointD(b.X + ux * over, b.Y + uy * over);
        into.Add([new(a.X - nx, a.Y - ny), new(b.X - nx, b.Y - ny), new(b.X + nx, b.Y + ny), new(a.X + nx, a.Y + ny)]);
    }
}
