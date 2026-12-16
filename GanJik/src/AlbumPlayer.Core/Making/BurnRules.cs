using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// The subtitles shown in the large view, drawn into the pictures of a new video ([Burn subtitles in]): a subtitle file beside the
/// video (as the player has it, with its lines as they are now), or one of the video's own subtitle streams. Drawn with the
/// player's font, size and delay.
/// </summary>
public sealed record SubtitleBurn {
    /// <summary>The subtitle file shown, as the player was given it ("" for the video's own subtitles). Written to
    /// <see cref="File"/> when the new file is asked for, and not kept in memory after that.</summary>
    public string Text { get; init; } = "";
    /// <summary>Its kind: .srt, .ass or .ssa.</summary>
    public string Ending { get; init; } = ".srt";
    /// <summary>Where <see cref="Text"/> was written for the making ("" before that, and for the video's own subtitles).</summary>
    public string File { get; init; } = "";
    /// <summary>The video's own subtitles shown: which of its subtitle streams, counted from 0 (-1: a file beside it).</summary>
    public int Stream { get; init; } = -1;
    /// <summary>ASS subtitles keep their own look (fonts, places, colours), as the player shows them; only the size is changed.</summary>
    public bool Styled { get; init; }
    /// <summary>The player's subtitle delay: positive shows them later.</summary>
    public double DelaySeconds { get; init; }
    /// <summary>The player's subtitle size, in percent.</summary>
    public int ScalePercent { get; init; } = 100;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One line for the list of what waits (the file's path last: it has no '|').</summary>
    public string ToStored() => string.Join("|", Stream.ToString(Inv), Styled ? "1" : "0", DelaySeconds.ToString("R", Inv), ScalePercent.ToString(Inv), Ending, File);

    public static SubtitleBurn? Parse(string text) {
        var p = text.Split('|', 6);
        if (p.Length != 6 || !int.TryParse(p[0], NumberStyles.AllowLeadingSign, Inv, out int stream) || !double.TryParse(p[2], NumberStyles.Float, Inv, out double delay)
            || !int.TryParse(p[3], NumberStyles.None, Inv, out int scale)) return null;
        var burn = new SubtitleBurn { Stream = stream, Styled = p[1] == "1", DelaySeconds = delay, ScalePercent = scale, Ending = p[4], File = p[5] };
        return burn.Stream >= 0 || burn.File.Length > 0 ? burn : null;
    }
}

/// <summary>
/// How subtitles are drawn into a new video with FFmpeg's subtitles filter (libass, the library the player draws them with).
/// </summary>
public static class BurnRules {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // The player's look for plain subtitles: font size 38, border 3 and bottom margin 22 on a screen 720 high, bold. FFmpeg gives
    // plain subtitles a screen 288 high, so each is 288/720 of that there.
    public const double PlayerFont = 38, PlayerBorder = 3, PlayerMargin = 22, PlayerHeight = 720, FilterHeight = 288;

    /// <summary>The look given to plain subtitles (SRT and the like), at this size in percent. ASS subtitles keep their own look
    /// and are only made bigger or smaller.</summary>
    public static string Style(bool styled, int scalePercent) {
        double k = FilterHeight / PlayerHeight, s = Math.Clamp(scalePercent, 10, 1000) / 100.0;
        if (styled) return scalePercent == 100 ? "" : "ScaleX=" + N(100 * s) + ",ScaleY=" + N(100 * s);
        return "FontName=" + Ass.Font + ",Bold=1,FontSize=" + N(PlayerFont * k * s) + ",Outline=" + N(PlayerBorder * k * s) + ",Shadow=0,MarginV=" + N(PlayerMargin * k);
    }

    /// <summary>
    /// The filters that draw the subtitles in <paramref name="file"/> onto pictures whose times begin at 0 where the original's are
    /// <paramref name="startSeconds"/> (a part read from there). The pictures' clock is moved to the subtitles' own while they are
    /// drawn, by the start and the player's delay, and back after.
    /// </summary>
    public static string Filter(string file, SubtitleBurn burn, string fontsFolder, double startSeconds) {
        double shift = Math.Round(startSeconds - burn.DelaySeconds, 6);
        string style = Style(burn.Styled, burn.ScalePercent);
        string draw = "subtitles=filename=" + Escape(file) + (fontsFolder.Length > 0 ? ":fontsdir=" + Escape(fontsFolder) : "") + (style.Length > 0 ? ":force_style=" + Escape(style) : "");
        if (shift == 0) return draw;
        return "setpts=PTS" + (shift > 0 ? "+" : "-") + N(Math.Abs(shift)) + "/TB," + draw + ",setpts=PTS" + (shift > 0 ? "-" : "+") + N(Math.Abs(shift)) + "/TB";
    }

    /// <summary>ffmpeg: the video's own subtitle stream <paramref name="stream"/> (counted among its subtitles) written out on its
    /// own, as ASS when it is styled and as SRT otherwise.</summary>
    public static string TakeOutArguments(string source, int stream, bool styled, string into) =>
        "-v error -nostdin -y -i " + CutRules.Quote(source) + " -map 0:s:" + stream.ToString(Inv) + " -c:s " + (styled ? "ass" : "srt") + " " + CutRules.Quote(into);

    /// <summary>Subtitles the filter can't draw: those kept as pictures (Blu-ray, DVD, DVB).</summary>
    public static bool Pictured(string codec) => codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle" or "xsub" or "dvb_teletext" or "pgssub" or "dvdsub" or "dvbsub";

    /// <summary>A value as one filter option inside a filter graph: escaped for the option (\ ' :), then for the graph (\ ' [ ] , ;).
    /// Folders are written with / (FFmpeg reads them).</summary>
    public static string Escape(string value) {
        var o = new System.Text.StringBuilder();
        foreach (char c in value.Replace('\\', '/')) { if (c is '\\' or '\'' or ':') o.Append('\\'); o.Append(c); }
        var g = new System.Text.StringBuilder();
        foreach (char c in o.ToString()) { if (c is '\\' or '\'' or '[' or ']' or ',' or ';') g.Append('\\'); g.Append(c); }
        return g.ToString();
    }

    static string N(double v) => Math.Round(v, 3).ToString("0.###", Inv);
}
