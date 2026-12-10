namespace AlbumPlayer.Core;

/// <summary>
/// What the box of a thumbnail looks like (and the shape proposed then): a thin white line, unbroken on all four
/// sides, a thick corner piece at each corner and a short bar in the middle of each side that is long enough, all just
/// outside of what will be cut, with a pale dark rim around them so that they show on a bright picture too. While it
/// is moved or resized, pale lines at its thirds. It is plain arithmetic in pixels of the screen; the player (ASS) and
/// the GIF window draw these same shapes. On a box that stands straight every line lies on whole pixels.
/// </summary>
public sealed class FrameLook {
    public const double Line = 1.25, Mark = 3.5, HotMark = 5, Rim = 1, CornerLength = 20, BarLength = 22, BarFrom = 72;
    public const double LineOpacity = 0.9, RimOpacity = 0.35, ThirdOpacity = 0.38;

    /// <summary>One thing that is drawn: outlines filled together as one, and how solid.</summary>
    public readonly record struct Piece(IReadOnlyList<PointD[]> Shape, double Opacity);

    /// <summary>The corners of what is cut, as drawn (clockwise from its top left, in its own frame).</summary>
    public PointD[] Corners { get; }
    /// <summary>Black, drawn first.</summary>
    public List<Piece> Rims { get; } = new();
    /// <summary>White, drawn over it.</summary>
    public List<Piece> Whites { get; } = new();

    readonly PointD origin, along, down;

    /// <summary>Whether a side this long has a bar in its middle.</summary>
    public static bool HasBar(double side, double u) => side >= BarFrom * u;

    /// <param name="corners">The box's corners on screen, clockwise from its top left in its own frame.</param>
    /// <param name="u">Screen scale × "text and button size".</param>
    /// <param name="handles">The corner pieces and bars are drawn too (the box can be changed).</param>
    /// <param name="hot">The handle under the pointer, or the one that is held: a little thicker.</param>
    /// <param name="thirds">It is being moved or resized.</param>
    /// <param name="room">What can be seen: a line at its edge is drawn inside of it.</param>
    public FrameLook(PointD[] corners, double u, bool handles, FrameEdges hot, bool thirds, RectD room) {
        double width = Apart(corners[0], corners[1]), height = Apart(corners[0], corners[3]);
        var a = Unit(corners[0], corners[1], width, new PointD(1, 0));
        var b = Unit(corners[0], corners[3], height, new PointD(0, 1));
        bool straight = Straight(a) && Straight(b);
        origin = corners[0];
        double line = Math.Max(1, Math.Round(Line * u)), mark = Math.Max(line + 1, Math.Round(Mark * u)), thick = Math.Max(mark + 1, Math.Round(HotMark * u)), rim = Math.Max(1, Math.Round(Rim * u));
        if (straight) {
            a = new PointD(Math.Round(a.X), Math.Round(a.Y));
            b = new PointD(Math.Round(b.X), Math.Round(b.Y));
            origin = new PointD(Math.Round(corners[0].X), Math.Round(corners[0].Y));
            width = Math.Max(1, Apart(origin, new PointD(Math.Round(corners[1].X), Math.Round(corners[1].Y))));
            height = Math.Max(1, Apart(origin, new PointD(Math.Round(corners[3].X), Math.Round(corners[3].Y))));
        }
        (along, down) = (a, b);
        double left = 0, top = 0, right = width, bottom = height;
        // How much can be seen outside of each side. A side at the very edge of what can be seen moves in by the
        // line's thickness, so the line goes round unbroken there too; one that is out of sight stays out of sight.
        double seenLeft = Seen(At(left, height / 2), -a.X, -a.Y, room, straight), seenRight = Seen(At(right, height / 2), a.X, a.Y, room, straight);
        double seenTop = Seen(At(width / 2, top), -b.X, -b.Y, room, straight), seenBottom = Seen(At(width / 2, bottom), b.X, b.Y, room, straight);
        double In(double seen) => seen < -1 || seen >= line ? 0 : line - Math.Floor(seen);
        left += In(seenLeft);
        right -= In(seenRight);
        top += In(seenTop);
        bottom -= In(seenBottom);
        double Out(double seen, double size) => seen < -1 ? size : Math.Min(size, Math.Max(line, Math.Floor(seen)));
        Corners = [At(left, top), At(right, top), At(right, bottom), At(left, bottom)];

        if (thirds) {
            double hair = Math.Max(1, Math.Round(u)), w = right - left, h = bottom - top;
            for (int i = 1; i <= 2; i++) {
                double x = left + w * i / 3 - hair / 2, y = top + h * i / 3 - hair / 2;
                if (straight) { x = Math.Round(x); y = Math.Round(y); }
                Whites.Add(new Piece([Box(x, top, x + hair, bottom)], ThirdOpacity));
                Whites.Add(new Piece([Box(left, y, right, y + hair)], ThirdOpacity));
            }
        }

        // The line, a strip for each side. (A tilted one's strips lap over each other: no seam shows between them.)
        void Strips(List<Piece> into, double thickness, double opacity) {
            double over = straight ? 0 : thickness;
            into.Add(new Piece([Box(left - thickness, top - thickness, right + thickness, top)], opacity));
            into.Add(new Piece([Box(left - thickness, bottom, right + thickness, bottom + thickness)], opacity));
            into.Add(new Piece([Box(left - thickness, top - over, left, bottom + over)], opacity));
            into.Add(new Piece([Box(right, top - over, right + thickness, bottom + over)], opacity));
        }
        Strips(Rims, line + rim, RimOpacity);
        Strips(Whites, line, LineOpacity);
        if (!handles) return;

        double longX = Math.Max(mark, Math.Round(Math.Min(CornerLength * u, (right - left) * 0.3))), longY = Math.Max(mark, Math.Round(Math.Min(CornerLength * u, (bottom - top) * 0.3)));
        foreach (int sx in new[] { -1, 1 })
            foreach (int sy in new[] { -1, 1 }) {
                double t = hot.X == sx && hot.Y == sy ? thick : mark, x = sx < 0 ? left : right, y = sy < 0 ? top : bottom;
                double outX = Out(sx < 0 ? seenLeft : seenRight, t), outY = Out(sy < 0 ? seenTop : seenBottom, t);
                // The corner piece: two strokes with round ends that share one end, the corner itself.
                PointD[] Across(double r) => Round(x + sx * (outX + r), y + sy * (outY + r), x - sx * (longX + r), y + sy * (outY - t));
                PointD[] Down(double r) => Round(x + sx * (outX + r), y + sy * (outY + r), x + sx * (outX - t), y - sy * (longY + r));
                Rims.Add(new Piece([Across(rim), Down(rim)], RimOpacity));
                Whites.Add(new Piece([Across(0), Down(0)], 1));
            }

        double bar = Math.Round(BarLength * u), barX = (left + right - bar) / 2, barY = (top + bottom - bar) / 2;
        if (straight) { barX = Math.Round(barX); barY = Math.Round(barY); }
        foreach (int way in new[] { -1, 1 }) {
            if (HasBar(right - left, u)) {
                double t = hot.X == 0 && hot.Y == way ? thick : mark, outside = (way < 0 ? top : bottom) + way * Out(way < 0 ? seenTop : seenBottom, t);
                Rims.Add(new Piece([Round(barX - rim, outside + way * rim, barX + bar + rim, outside - way * t)], RimOpacity));
                Whites.Add(new Piece([Round(barX, outside, barX + bar, outside - way * t)], 1));
            }
            if (HasBar(bottom - top, u)) {
                double t = hot.Y == 0 && hot.X == way ? thick : mark, outside = (way < 0 ? left : right) + way * Out(way < 0 ? seenLeft : seenRight, t);
                Rims.Add(new Piece([Round(outside + way * rim, barY - rim, outside - way * t, barY + bar + rim)], RimOpacity));
                Whites.Add(new Piece([Round(outside, barY, outside - way * t, barY + bar)], 1));
            }
        }
    }

    static double Apart(PointD p, PointD q) => Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
    static PointD Unit(PointD from, PointD to, double length, PointD otherwise) => length < 1e-9 ? otherwise : new PointD((to.X - from.X) / length, (to.Y - from.Y) / length);
    static bool Straight(PointD v) => Math.Min(Math.Abs(v.X), Math.Abs(v.Y)) < 1e-4;

    // From the box's own frame to the screen.
    PointD At(double x, double y) => new(origin.X + along.X * x + down.X * y, origin.Y + along.Y * x + down.Y * y);

    static double Seen(PointD p, double wayX, double wayY, RectD room, bool straight) =>
        !straight ? double.MaxValue : wayX < -0.5 ? p.X - room.Left : wayX > 0.5 ? room.Right - p.X : wayY < 0 ? p.Y - room.Top : room.Bottom - p.Y;

    PointD[] Box(double x0, double y0, double x1, double y1) => [At(x0, y0), At(x1, y0), At(x1, y1), At(x0, y1)];

    // A stroke with round ends that fills the box between two opposite corners, whichever two.
    PointD[] Round(double xa, double ya, double xb, double yb) {
        double x0 = Math.Min(xa, xb), x1 = Math.Max(xa, xb), y0 = Math.Min(ya, yb), y1 = Math.Max(ya, yb), r = Math.Min(x1 - x0, y1 - y0) / 2;
        int steps = Math.Clamp((int)Math.Ceiling(r), 3, 8);
        var points = new List<PointD>((steps + 1) * 4);
        foreach (var (cx, cy, from) in new[] { (x1 - r, y0 + r, -90), (x1 - r, y1 - r, 0), (x0 + r, y1 - r, 90), (x0 + r, y0 + r, 180) })
            for (int i = 0; i <= steps; i++) {
                double angle = (from + 90.0 * i / steps) * Math.PI / 180;
                points.Add(At(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle)));
            }
        return points.ToArray();
    }
}
