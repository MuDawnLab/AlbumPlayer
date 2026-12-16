using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// Cutting a video segment into a new video file (stream-copy fast mode by default, always writing a new file
/// while keeping the original intact). Builds FFmpeg/ffprobe arguments and parses results without touching files.
/// how their answers are read. Nothing here touches a file.
///
/// The quality as it is: the packets are copied as they are (no picture is made again). A copied video can only begin on a
/// picture that is stored whole (a key picture), so it begins on the last one at or before the part's start: FFmpeg's
/// "-ss" before "-i" goes there by itself (the demuxer looks backward from the time), "-avoid_negative_ts make_zero" makes the
/// file begin at 0 there, and "-t" ends it at the part's end. Where it really begins is read beforehand from the packets the
/// same way (the last packet flagged K at or before the time), so the bar can show it before the key is pressed.
/// Exactly: the video is made again from the very picture (H.264 with the encoder the PC was found to have, the sound as AAC),
/// so it is an MP4 whatever the original was.
/// </summary>
public static class CutRules {
    // Intersect the requested interval with the source. Do not extend a short
    // selection into neighboring footage or replace an invalid range with the full file.
    public static (double Start, double End, bool Valid) VideoRangeSeconds(double duration, double? start, double? end) {
        if (!double.IsFinite(duration) || duration <= 0 || !double.IsFinite(start ?? 0) || !double.IsFinite(end ?? duration))
            return (0, 0, false);
        double from = Math.Max(0, start ?? 0);
        double until = Math.Min(duration, end ?? duration);
        return (from, until, until > from);
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Writers that keep the notes of the original (the date it was taken, the place) only when asked to: the MP4 family.
    static readonly HashSet<string> MovFamily = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".mov", ".3gp", ".3g2" };

    /// <summary>How many ways the streams are tried, from all of them to the fewest (<see cref="Maps"/>).</summary>
    public const int Ways = 3;

    /// <summary>
    /// 0: every stream as it is (sound, subtitles, chapters, attachments, anything else). 1: the video, sound, subtitles and
    /// attachments: what a kind of file can't hold that people don't see (a time-code track, a phone's sensor data) is left
    /// out. 2: the video and the sound: subtitles that this kind of file can't hold are left out too. ("0:V" is the video
    /// without a cover picture stored in the file.)
    /// </summary>
    public static string Maps(int way) => way switch {
        0 => "-map 0",
        1 => "-map 0:V -map 0:a? -map 0:s? -map 0:t?",
        _ => "-map 0:V -map 0:a?",
    };

    /// <summary>The quality as it is: from <paramref name="startMs"/> (FFmpeg goes back to the key picture) to <paramref name="endMs"/>,
    /// into <paramref name="temp"/>, a file that is there already, empty and hidden ("-truncate 0": Windows refuses to make a
    /// hidden file again over itself, and opening it without that is allowed). The kind of file is the temp file's ending,
    /// which is the original's. The date and other notes go with it; rotation is copied with the video stream.</summary>
    /// <param name="sound">The sound's filters (<see cref="SoundRules"/>; "": the sound is copied too).</param>
    public static string CopyArguments(string source, string temp, double startMs, double endMs, int way, string sound = "") =>
        "-v error -nostdin -y -ss " + Seconds(startMs) + " -i " + Quote(source) + " -t " + Seconds(endMs - startMs) + " " + Maps(way) +
        " -c copy" + SoundRules.CopyOrMake(sound, temp) + " -ignore_unknown -map_metadata 0" + (MovFamily.Contains(Path.GetExtension(temp)) ? " -movflags use_metadata_tags" : "") +
        " -avoid_negative_ts make_zero -truncate 0 -progress pipe:1 -nostats " + Quote(temp);

    /// <summary>How many stream-mapping ways lossless audio sync copy tries (with subtitles/attachments, then video+audio only).</summary>
    public const int AudioSyncWays = 2;

    /// <summary>Lossless audio sync shift: copies video and audio streams without re-encoding, offsetting audio timestamps by
    /// <paramref name="delaySec"/> (matching mpv's audio-delay sign: positive delays audio, negative advances audio).</summary>
    public static string AudioSyncArguments(string source, string temp, double delaySec, int way) {
        string maps = way == 0 ? "-map 0:V -map 1:a -map 0:s? -map 0:t?" : "-map 0:V -map 1:a";
        string offset = delaySec.ToString("0.###", Inv);
        return "-v error -nostdin -y -i " + Quote(source) + " -itsoffset " + offset + " -i " + Quote(source) + " " + maps +
            " -c copy -ignore_unknown -map_metadata 0" + (MovFamily.Contains(Path.GetExtension(temp)) ? " -movflags use_metadata_tags" : "") +
            " -avoid_negative_ts make_zero -truncate 0 -progress pipe:1 -nostats " + Quote(temp);
    }

    /// <summary>Exactly: made again from the very start to the end, as an MP4. <paramref name="encoder"/> is the encoder's part of the
    /// command line (<see cref="H264.Arguments"/>). Subtitles are not taken: an MP4 holds only one kind of them.</summary>
    public static string ExactArguments(string source, string temp, double startMs, double endMs, string chain, string encoder, string sound = "") =>
        "-v error -nostdin -y -ss " + Seconds(startMs) + " -i " + Quote(source) + " -t " + Seconds(endMs - startMs) +
        " -map 0:V:0 -map 0:a? -sn -dn -vf " + Quote(chain) + " " + encoder + " -c:a aac -b:a 192k" + (sound.Length > 0 ? " -af " + Quote(sound) : "") +
        " -map_metadata 0 -movflags use_metadata_tags" +
        " -truncate 0 -progress pipe:1 -nostats -f mp4 " + Quote(temp);

    /// <summary>What the pictures go through before Windows' encoder: an even size (it takes no odd one), the matrix the player reads
    /// them with, and NV12 (<see cref="FilterText.ForH264"/>).</summary>
    public static string ExactChain(int width, int height, string? untagged) =>
        "scale=w=trunc(iw/2)*2:h=trunc(ih/2)*2:" + (untagged == null ? "" : "in_color_matrix=" + untagged + ":") +
        "out_color_matrix=" + FilterText.MatrixFor(width, height) + ":out_range=tv,format=nv12";

    /// <summary>ffprobe: the time the file's own clock begins at (a TS file's is often not 0); the player counts from there.</summary>
    public static string StartArguments(string source) => "-v error -show_entries format=start_time -of default=nw=1:nk=1 " + Quote(source);

    /// <summary>ffprobe: the first video stream's packets from 20 seconds before the time to just after it, without making any picture
    /// (only their times and flags are read).</summary>
    public static string KeyArguments(string source, double fileStart, double atMs) {
        double at = fileStart + atMs / 1000;
        return "-v error -select_streams V:0 -read_intervals " + Seconds(Math.Max(fileStart, at - 20) * 1000) + "%" + Seconds((at + 0.05) * 1000) +
            " -show_entries packet=pts_time,dts_time,flags -of csv=p=0 " + Quote(source);
    }

    /// <summary>The seconds of a line that is a number ("0.000000"); 0 for anything else.</summary>
    public static double SecondsOf(string text) {
        foreach (string line in text.Split('\n'))
            if (double.TryParse(line.Trim(), NumberStyles.Float, Inv, out double s) && double.IsFinite(s)) return s;
        return 0;
    }

    /// <summary>Where a copied part that begins at <paramref name="atMs"/> really begins: the last key picture at or before it, counted from
    /// the file's start as the player counts. <paramref name="packets"/> are ffprobe's "pts_time,dts_time,flags" lines (flags "K__": key,
    /// "_D_": thrown away, "__C": broken). Null when none is found.</summary>
    public static double? KeyBefore(string packets, double fileStart, double atMs) {
        double? best = null;
        foreach (string raw in packets.Split('\n')) {
            string[] parts = raw.Trim().Split(',');
            if (parts.Length < 3) continue;
            string flags = parts[^1];
            if (flags.Length == 0 || flags[0] != 'K' || flags.Length > 1 && flags[1] == 'D') continue;
            if (!Time(parts[0], out double t) && !Time(parts[1], out t)) continue;
            double ms = (t - fileStart) * 1000;
            if (ms <= atMs + 1 && (best == null || ms > best)) best = ms;
        }
        return best is { } found ? Math.Max(0, found) : null;

        static bool Time(string text, out double seconds) => double.TryParse(text, NumberStyles.Float, Inv, out seconds) && double.IsFinite(seconds);
    }

    /// <summary>The seconds written so far, from one line of FFmpeg's -progress ("out_time_us=1234567"); null for any other line.</summary>
    public static double? Written(string line) =>
        line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), NumberStyles.Integer, Inv, out long us) && us >= 0 ? us / 1e6 : null;

    /// <summary>About how big the copied part is: its share of the whole file.</summary>
    public static long Expected(long fileBytes, double fileMs, double partMs) =>
        fileBytes <= 0 || fileMs <= 0 ? 0 : (long)(fileBytes * Math.Clamp(partMs / fileMs, 0, 1) * 1.02);

    static string Seconds(double ms) => Math.Max(0, ms / 1000).ToString("0.######", Inv);
    internal static string Quote(string argument) => "\"" + argument.Replace("\"", "\\\"") + "\"";
}
