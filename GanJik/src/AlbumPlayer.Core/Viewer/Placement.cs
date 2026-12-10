using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// Where a large view opens, like a video player opened from File Explorer (the old app's ViewerPlacement.cs):
/// the first one where the last one was left, and one opened while others are showing in the free space beside
/// them, so two videos can be watched together without moving windows by hand. A maximized or full-screen view
/// fills its monitor: the next one fills a monitor that has none. All places are screen pixels.
/// </summary>
public static class ViewerPlacement {
    /// <summary>A large view that is showing now.</summary>
    public readonly record struct OpenView(RectD Box, bool Maximized, bool FullScreen, int Monitor) {
        public bool Whole => Maximized || FullScreen;
    }

    /// <summary>Where the new one goes. Null box: where the toolkit puts it (nothing was remembered).</summary>
    public readonly record struct Spot(RectD? Box, bool Maximized, bool FullScreen);

    // Windows may share an edge this wide (the invisible resize borders) without counting as covering each other.
    public const double Slack = 24;
    // No room beside: a step down and to the right, like a new File Explorer window.
    public const double Step = 36;

    /// <param name="open">The large views showing now, the newest last.</param>
    /// <param name="works">The part of each monitor free of the taskbar.</param>
    /// <param name="monitors">Each whole monitor (same order).</param>
    public static Spot Place(IReadOnlyList<OpenView> open, IReadOnlyList<RectD> works, IReadOnlyList<RectD> monitors, string? remembered, double scale = 1) {
        if (open.Count == 0) return Read(remembered, works, out var box, out bool maximized) ? new Spot(box, maximized, false) : new Spot(null, false, false);
        var last = open[^1];
        if (last.Whole) {
            var busy = open.Where(v => v.Whole).Select(v => v.Monitor).ToHashSet();
            int at = Math.Clamp(last.Monitor, 0, Math.Max(0, works.Count - 1));
            var free = Enumerable.Range(0, works.Count).Where(i => !busy.Contains(i)).OrderBy(i => Distance(works[i], works[at])).ToList();
            // With no free monitor it opens the same way on top, as before.
            if (free.Count == 0) return new Spot(last.Box, last.Maximized, last.FullScreen);
            var area = works[free[0]];
            // Its size once it is restored or leaves full screen.
            double w = Math.Round(area.Width * 0.7), h = Math.Round(area.Height * 0.75);
            return new Spot(new RectD(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h), !last.FullScreen, last.FullScreen);
        }
        var taken = open.Select(v => v.Whole && v.Monitor >= 0 && v.Monitor < monitors.Count ? monitors[v.Monitor] : v.Box).ToList();
        return new Spot(Beside(last.Box, taken, works, scale), false, false);
    }

    /// <summary>
    /// The place for a window the size of the last one: right of it, left, below or above when that fits on its
    /// monitor without covering another large view; else the same spot on another monitor; else a step away.
    /// </summary>
    public static RectD Beside(RectD last, IReadOnlyList<RectD> taken, IReadOnlyList<RectD> areas, double scale = 1) {
        double slack = Slack * scale, step = Step * scale;
        if (areas.Count == 0) return new RectD(last.Left + step, last.Top + step, last.Width, last.Height);
        var home = areas.OrderByDescending(a => Shared(a, last)).First();
        RectD[] beside = [
            new(last.Right, last.Top, last.Width, last.Height), new(last.Left - last.Width, last.Top, last.Width, last.Height),
            new(last.Left, last.Bottom, last.Width, last.Height), new(last.Left, last.Top - last.Height, last.Width, last.Height),
        ];
        foreach (var spot in beside)
            if (Fit(spot, home, slack, out var fit) && !taken.Any(t => Covers(t, fit, slack))) return fit;
        foreach (var area in areas.Where(a => a != home).OrderBy(a => Distance(a, home))) {
            double w = Math.Min(last.Width, area.Width), h = Math.Min(last.Height, area.Height);
            var spot = new RectD(area.Left + Math.Min(Math.Max(0, last.Left - home.Left), area.Width - w), area.Top + Math.Min(Math.Max(0, last.Top - home.Top), area.Height - h), w, h);
            if (!taken.Any(t => Covers(t, spot, slack))) return spot;
        }
        // Toward the side that still has room, so the window stays on the monitor.
        double dx = last.Right + step <= home.Right + slack ? step : last.Left - step >= home.Left - slack ? -step : 0;
        double dy = last.Bottom + step <= home.Bottom + slack ? step : last.Top - step >= home.Top - slack ? -step : 0;
        return new RectD(last.Left + dx, last.Top + dy, last.Width, last.Height);
    }

    static bool Covers(RectD a, RectD b, double slack) {
        double w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left), h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return w > slack && h > slack;
    }

    // A spot that sticks out of the monitor a little is moved back in; one that sticks out more does not fit.
    static bool Fit(RectD spot, RectD area, double slack, out RectD fit) {
        fit = spot;
        if (!Shift(spot.Left, spot.Right, area.Left, area.Right, slack, out double dx) || !Shift(spot.Top, spot.Bottom, area.Top, area.Bottom, slack, out double dy)) return false;
        fit = new RectD(spot.X + dx, spot.Y + dy, spot.Width, spot.Height);
        return true;
    }

    // One direction of Fit. A window as long as the monitor (snapped, with its invisible borders outside) stays as it is.
    static bool Shift(double from, double to, double areaFrom, double areaTo, double slack, out double by) {
        by = 0;
        if (to - from > areaTo - areaFrom) return from >= areaFrom - slack && to <= areaTo + slack;
        by = from < areaFrom ? areaFrom - from : to > areaTo ? areaTo - to : 0;
        return Math.Abs(by) <= slack;
    }

    static double Shared(RectD a, RectD b) {
        double w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left), h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return w <= 0 || h <= 0 ? 0 : w * h;
    }

    static double Distance(RectD a, RectD b) => Math.Abs(a.Middle.X - b.Middle.X) + Math.Abs(a.Middle.Y - b.Middle.Y);

    /// <summary>"left,top,width,height,maximized": where the large view closed last was (its restored place when
    /// it was maximized or in full screen). Null when the window has no usable place.</summary>
    public static string? Write(RectD box, bool maximized) {
        if (box.IsEmpty || double.IsNaN(box.Left) || double.IsNaN(box.Top) || box.Width < 200 || box.Height < 150) return null;
        var inv = CultureInfo.InvariantCulture;
        return string.Join(",", new[] { box.Left, box.Top, box.Width, box.Height }.Select(v => Math.Round(v).ToString(inv))) + (maximized ? ",1" : ",0");
    }

    /// <summary>False when nothing was remembered or its monitor is gone (the window must not open where nobody can reach it).</summary>
    public static bool Read(string? text, IReadOnlyList<RectD> areas, out RectD box, out bool maximized) {
        box = RectD.Empty;
        maximized = false;
        var parts = (text ?? "").Split(',');
        if (parts.Length < 4 || !Number(parts[0], out double l) || !Number(parts[1], out double t) || !Number(parts[2], out double w) || !Number(parts[3], out double h)) return false;
        if (w < 200 || h < 150 || areas.Count == 0) return false;
        var grip = new RectD(l, t, w, 40);
        var area = areas.OrderByDescending(a => Shared(a, grip)).First();
        if (Shared(area, grip) <= 0) return false;
        // A monitor that became smaller: the window still fits on it.
        if (w > area.Width + Slack) { w = area.Width; l = area.Left; }
        if (h > area.Height + Slack) { h = area.Height; t = area.Top; }
        box = new RectD(l, t, w, h);
        maximized = parts.Length > 4 && parts[4] == "1";
        return true;
    }

    static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>How a monitor is called when there are several: by where it is, the way a person would point at it.</summary>
    public static string MonitorName(int index, int count, bool sideBySide, int width, int height) {
        string name = count == 1 ? L.P("모니터", "Monitor")
            : count == 2 && sideBySide ? (index == 0 ? L.P("왼쪽 모니터", "Left monitor") : L.P("오른쪽 모니터", "Right monitor"))
            : count == 2 ? (index == 0 ? L.P("위쪽 모니터", "Upper monitor") : L.P("아래쪽 모니터", "Lower monitor"))
            : L.PF("왼쪽에서 {0}번째 모니터", "Monitor {0} from the left", index + 1);
        return name + " (" + width + "×" + height + ")";
    }
}
