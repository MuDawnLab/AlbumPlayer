using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>What decides whether the bar and the full-screen title bar show (all of it, nothing else is looked at).</summary>
public readonly record struct BarInputs(
    /// <summary>The pointer is over the video area of a window that is in front.</summary>
    bool PointerInside,
    double PointerY, double ViewHeight, double BarHeight,
    bool FullScreen, bool Playing, bool Paused,
    /// <summary>A "where to cut" box is being drawn (drawing mode on).</summary>
    bool AreaEditing,
    /// <summary>The box is being dragged right now.</summary>
    bool AreaDragging,
    /// <summary>A thumbnail is being made here: the bar has a strip of its own under the picture.</summary>
    bool CoverOpen,
    bool PointerOverBar, bool BarShown,
    /// <summary>The bar holds the mouse (the seek bar or the volume is being dragged).</summary>
    bool BarDragging,
    bool TitleHeld,
    /// <summary>Screen scale × "text and button size".</summary>
    double Scale);

/// <summary>
/// When the bar and the full-screen title bar show: one table (the old app's Viewer.UpdateFullscreenControls). The bar
/// floats over the picture, so it shows only when asked for: the pointer near the bottom, or, in a window, a paused
/// video (nothing moves under it). While a box is being drawn neither the pointer near an edge nor a pause brings
/// anything up over the picture, so a box can reach the very top and the very bottom.
/// </summary>
public static class BarVisibility {
    public const double TopDistance = 40, BottomDistance = 64;

    public static bool Bar(BarInputs s) {
        // In a window it always shows: it has the strip under the picture to itself and covers nothing (the old app's
        // SetPanelVisible, "windowed: always shown"). What follows is full screen, where it floats over the picture.
        if (!s.FullScreen) return true;
        bool nearBar = s.PointerInside && s.ViewHeight - s.PointerY <= Math.Max(BottomDistance * s.Scale, s.BarHeight);
        bool pausedHere = !s.FullScreen && s.Playing && s.Paused;
        // While a box is drawn the bar is never there: it took the mouse at the bottom of the picture.
        if (s.AreaEditing) return false;
        return !s.AreaDragging && (s.CoverOpen || nearBar || pausedHere || s.BarDragging);
    }

    public static bool Title(BarInputs s) {
        if (!s.FullScreen) return false;
        bool nearTitle = s.PointerInside && s.PointerY <= TopDistance * s.Scale && !s.AreaEditing && !s.CoverOpen;
        return nearTitle || s.TitleHeld;
    }
}

/// <summary>How times are written everywhere a moment of a video is shown: 00:01:02.34.</summary>
public static class TimeText {
    public static string Stamp(double ms) {
        if (double.IsNaN(ms) || ms < 0) ms = 0;
        long hundredths = (long)Math.Floor(ms / 10 + 0.0000001);
        long h = hundredths / 360000, m = hundredths / 6000 % 60, s = hundredths / 100 % 60, f = hundredths % 100;
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}.{f:00}");
    }

    /// <summary>A length without parts of a second: 1:02:03 or 2:03.</summary>
    public static string Length(double ms) {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes}:{t.Seconds:00}");
    }

    public static string Size(long bytes) {
        var inv = CultureInfo.InvariantCulture;
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.##", inv) + "GB";
        if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString(bytes >= 100L << 20 ? "0" : "0.#", inv) + "MB";
        return Math.Max(1, (long)Math.Round(bytes / 1024.0)).ToString(inv) + "KB";
    }
}

/// <summary>
/// The part of a video marked for a GIF (the old app's Viewer.MarkPart, PointPart, CyclePart). One key, \, goes start
/// → end (it repeats at once) → clear; the two ends can also be set one by one, and two right-clicks on the bar mark
/// them. A part is at least one scene long, and as long as the video allows (the old app's minute at most,
/// PartLongestMs, was a number nobody chose).
/// </summary>
public sealed class PartMarks {
    public double? Start { get; private set; }
    public double? End { get; private set; }
    /// <summary>The part plays again and again (the controls window can turn that off; the marks stay).</summary>
    public bool Repeat { get; set; } = true;

    public bool Whole => Start.HasValue && End.HasValue;
    public bool Any => Start.HasValue || End.HasValue;
    public Part? AsPart => Whole ? new Part(Start!.Value, End!.Value) : null;

    public void Clear() { Start = End = null; Repeat = true; }

    /// <summary>The marks as they were (the same file is on again).</summary>
    public void Restore(double? start, double? end, bool repeat) { Start = start; End = end; Repeat = repeat; }

    public enum Outcome { Started, Completed, Cleared, TooClose, StartSet, EndSet, NothingToClear }

    /// <summary>The \ key: starts the part here, then ends it here (either order), then clears it.</summary>
    public Outcome Cycle(double now, double gapMs) {
        if (Whole) { Clear(); return Outcome.Cleared; }
        if (!Any) { Start = now; End = null; return Outcome.Started; }
        return Complete(now, gapMs);
    }

    /// <summary>A right-click on the bar: the first marks one place, the second the other; a third begins a new part.</summary>
    public Outcome Point(double at, double gapMs) {
        if (Whole || !Any) { Start = at; End = null; return Outcome.Started; }
        return Complete(at, gapMs);
    }

    Outcome Complete(double now, double gapMs) {
        double first = Start ?? End!.Value;
        double from = Math.Min(first, now), to = Math.Max(first, now);
        if (to - from < gapMs) return Outcome.TooClose;
        Start = from;
        End = to;
        Repeat = true;
        return Outcome.Completed;
    }

    /// <summary>One end set exactly (the controls window's [Start] and [End]). A mark on the wrong side of the
    /// other one starts a new part.</summary>
    public Outcome Mark(bool start, double at, double gapMs) {
        if (start) {
            Start = at;
            if (End.HasValue && End.Value < at + gapMs) End = null;
        } else {
            End = at;
            if (Start.HasValue && Start.Value > at - gapMs) Start = null;
        }
        return Whole ? Outcome.Completed : start ? Outcome.StartSet : Outcome.EndSet;
    }
}

/// <summary>
/// "Clear voice": trims low rumble, lifts the range that carries speech and raises quiet speech (the old app's
/// MpvPlayer.SetClearVoice). Strength 1..100: 25 gentle, 50 normal, 100 strong.
/// </summary>
public static class ClearVoice {
    public static string Filter(bool on, int strength) {
        if (!on) return "";
        var inv = CultureInfo.InvariantCulture;
        double s = Math.Clamp(strength, 1, 100);
        double raise = s <= 25 ? 1 + 2 * s / 25 : s <= 50 ? 3 + 3.25 * (s - 25) / 25 : 6.25 + 6.25 * (s - 50) / 50;
        double lift = Math.Min(3, 3 * s / 50);
        return "lavfi=[highpass=f=90,equalizer=f=3000:t=q:w=1:g=" + lift.ToString("0.##", inv) +
            ",speechnorm=p=0.9:e=" + raise.ToString("0.###", inv) + ":r=0.00001:l=1]";
    }
}

/// <summary>Short names of codecs people know; anything else as mpv names it, in capitals.</summary>
public static class CodecNames {
    public static string Of(string? name) {
        if (string.IsNullOrEmpty(name)) return "";
        switch (name.ToLowerInvariant()) {
            case "h264": return "H.264"; case "hevc": return "H.265 (HEVC)"; case "av1": return "AV1"; case "vp9": return "VP9"; case "vp8": return "VP8";
            case "mpeg4": return "MPEG-4"; case "mpeg2video": return "MPEG-2"; case "wmv3": return "WMV"; case "vc1": return "VC-1";
            case "aac": return "AAC"; case "mp3": return "MP3"; case "ac3": return "AC3"; case "eac3": return "E-AC3"; case "opus": return "Opus";
            case "vorbis": return "Vorbis"; case "flac": return "FLAC"; case "dts": return "DTS"; case "gif": return "GIF"; case "webp": return "WebP";
            case "mjpeg": return "JPEG"; case "png": return "PNG";
        }
        return name.StartsWith("pcm_", StringComparison.OrdinalIgnoreCase) ? "PCM" : name.ToUpperInvariant();
    }
}
