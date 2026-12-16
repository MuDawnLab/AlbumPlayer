using System.IO;
using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// The sound of a new video, by the two switches under 'Saving new files': steady noise lowered (FFmpeg's afftdn, which follows the noise
/// floor as it changes) and the loudness evened out (FFmpeg's loudnorm, EBU R128, in one pass). Both off by default; with either on, only
/// the sound is made again (AAC), the pictures are copied or made as the cut way says. Noise goes first, so the loudness is measured on
/// what is left.
/// </summary>
public static class SoundRules {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // The highest a peak may reach after evening out (dBTP), and how wide the loudness may still swing (LU): loudnorm's usual values for
    // speech and music alike.
    public const double PeakAtMost = -1.5;
    public const double RangeAtMost = 11;
    // loudnorm works at 192 kHz inside; the new file's sound goes back to 48 kHz, what video files carry.
    public const int SampleRate = 48000;

    /// <summary>The filter chain ("" when both are off).</summary>
    public static string Chain(bool even, int targetLufs, bool quiet, int strengthDb) {
        var parts = new List<string>(2);
        if (quiet) parts.Add("afftdn=nr=" + strengthDb.ToString(Inv) + ":tn=1");
        if (even) parts.Add("loudnorm=I=" + targetLufs.ToString(Inv) + ":TP=" + PeakAtMost.ToString(Inv) + ":LRA=" + RangeAtMost.ToString(Inv) +
            ",aresample=" + SampleRate.ToString(Inv));
        return string.Join(",", parts);
    }

    /// <summary>The chain the settings ask for now.</summary>
    public static string Chain(SettingsSnapshot s) => Chain(s.Get(AppSettings.NewSoundEven), s.Get(AppSettings.NewSoundEvenTarget),
        s.Get(AppSettings.NewSoundQuiet), s.Get(AppSettings.NewSoundQuietStrength));

    /// <summary>The sound's part of a copy's command line: copied as it is, or made again through the chain (Opus in a WebM, which holds no
    /// AAC; AAC in every other kind).</summary>
    public static string CopyOrMake(string chain, string into) => chain.Length == 0 ? ""
        : (Path.GetExtension(into).Equals(".webm", StringComparison.OrdinalIgnoreCase) ? " -c:a libopus -b:a 160k" : " -c:a aac -b:a 192k") +
          " -af \"" + chain.Replace("\"", "\\\"") + "\"";
}
