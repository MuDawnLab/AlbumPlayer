using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media;

public static class VideoAnalysis {
    static readonly Regex Times = new(@"(silence_start|silence_end|black_start|black_end|lavfi\.scd\.time)[:=]\s*([-+0-9.eE]+)", RegexOptions.CultureInvariant);

    public static List<VideoMark> Scan(string path, bool sound, double duration, SettingsSnapshot settings, CancellationToken stop, string? tools = null) {
        var exe = Ffmpeg.Find(tools).Ffmpeg ?? throw new IOException(ControlsMissing.Now);
        string Seconds(NumberSetting def) => (settings.Get(def) / 1000d).ToString("0.###", CultureInfo.InvariantCulture);
        string black = (settings.Get(AppSettings.GapBlack) / 100d).ToString("0.##", CultureInfo.InvariantCulture);
        var audio = sound ? $" -map 0:a:0? -af silencedetect=noise={settings.Get(AppSettings.GapDb)}dB:d={Seconds(AppSettings.GapQuiet)}" : " -an";
        string filters = $"blackdetect=d={Seconds(AppSettings.GapDark)}:pix_th={black}:pic_th=0.98,scdet=threshold={settings.Get(AppSettings.GapChange)}";
        var args = $"-hide_banner -nostdin -nostats -i {Ffmpeg.Quote(path)} -map 0:v:0 -vf {filters}{audio} -sn -dn -f null -";
        List<VideoMark> found = [];
        double? quiet = null, dark = null;
        void End(VideoMarkKind kind, ref double? begin, double end, NumberSetting limit) {
            if (begin is { } start && end - start >= settings.Get(limit)) found.Add(new(kind, start, end));
            begin = null;
        }
        void Parse(string line) {
            foreach (Match m in Times.Matches(line)) {
                if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)) continue;
                double ms = Math.Clamp(seconds * 1000, 0, duration);
                switch (m.Groups[1].Value) {
                    case "silence_start": quiet = ms; break;
                    case "silence_end": End(VideoMarkKind.Quiet, ref quiet, ms, AppSettings.GapQuiet); break;
                    case "black_start": dark = ms; break;
                    case "black_end": End(VideoMarkKind.Black, ref dark, ms, AppSettings.GapDark); break;
                    case "lavfi.scd.time": found.Add(new(VideoMarkKind.Scene, ms, ms)); break;
                }
            }
        }
        if (!Ffmpeg.Read(exe, args, stop, stream => stream.CopyTo(Stream.Null), quiet: true, said: Parse))
            throw new IOException(ControlsMissing.Now);
        stop.ThrowIfCancellationRequested();
        End(VideoMarkKind.Quiet, ref quiet, duration, AppSettings.GapQuiet);
        End(VideoMarkKind.Black, ref dark, duration, AppSettings.GapDark);
        if (!sound && duration >= settings.Get(AppSettings.GapQuiet)) found.Add(new(VideoMarkKind.Quiet, 0, duration));
        return found.OrderBy(m => m.Start).ToList();
    }
    static readonly LocalText ControlsMissing = new("영상에서 빈 곳을 찾지 못했습니다.", "Could not analyze the video for gaps.");
}
