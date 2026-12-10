using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// How long the graphics card takes for one scene, and how much that jumps, as the large views last saw it while a
/// video played. Each scene's time R (mpv's vo-passes, the passes of one new scene added) goes into the same formula
/// as the drives' waits (RFC 6298, 174's 1; <see cref="DriveWaits"/>): first R: SRTT = R, RTTVAR = R / 2 each next:
/// RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|, then SRTT = ⅞·SRTT + ⅛·R the jump: SRTT + 4·RTTVAR Each view keeps its own while
/// it plays (<see cref="Estimate"/>); the last one any view saw is kept here, so that the next large view's speaker is
/// opened with a sound buffer that fits (<see cref="SoundSecs"/>), and written to C: only when the program closes.
/// </summary>
public static class DrawJitter {
    const string Head = "# Album Player: what one scene took the graphics card, as last seen (milliseconds). SRTT, RTTVAR";
    /// <summary>The sound buffer never goes under the minimum seconds setting (default 0.2 s).</summary>
    public static double LeastSoundSecs => MathParams.Current.SoundMinSecs;

    static readonly Lock Gate = new();
    static double srtt = -1, rttvar;
    static bool changed;

    /// <summary>One view's running estimate. Not shared: the view's worker only.</summary>
    public sealed class Estimate {
        public double Srtt { get; private set; } = -1;
        public double Rttvar { get; private set; }
        public bool Known => Srtt >= 0;
        /// <summary>SRTT + K·RTTVAR in milliseconds; -1 while nothing was seen.</summary>
        public double JumpMs => Srtt < 0 ? -1 : Srtt + MathParams.Current.JitterK * Rttvar;

        public void Add(double ms) {
            if (!double.IsFinite(ms) || ms <= 0) return;
            if (Srtt < 0) { Srtt = ms; Rttvar = ms / 2; return; }
            var m = MathParams.Current;
            Rttvar = (1 - m.JitterBeta) * Rttvar + m.JitterBeta * Math.Abs(Srtt - ms);
            Srtt = (1 - m.JitterAlpha) * Srtt + m.JitterAlpha * ms;
        }

        public void Clear() { Srtt = -1; Rttvar = 0; }
    }

    /// <summary>A view's estimate after a second of playing: kept as the last seen.</summary>
    public static void Keep(Estimate estimate) {
        if (!estimate.Known) return;
        lock (Gate) { srtt = estimate.Srtt; rttvar = estimate.Rttvar; changed = true; }
    }

    /// <summary>SRTT + K·RTTVAR as last seen, in milliseconds; -1 while nothing was.</summary>
    public static double JumpMs { get { lock (Gate) return srtt < 0 ? -1 : srtt + MathParams.Current.JitterK * rttvar; } }

    /// <summary>The sound buffer for a speaker opened now: SoundJumpMult × jump, at least LeastSoundSecs, at most <paramref name="mostSecs"/>.</summary>
    public static double SoundSecs(double mostSecs) {
        double jump = JumpMs;
        double least = LeastSoundSecs;
        double most = Math.Max(least, mostSecs);
        return jump <= 0 ? least : Math.Clamp(MathParams.Current.SoundJumpMult * jump / 1000, least, most);
    }

    /// <summary>What was seen before (at the start, off the screen thread). A missing or spoiled file is nothing seen.</summary>
    public static void Load(string file) {
        try {
            if (!File.Exists(file)) return;
            foreach (string line in File.ReadLines(file)) {
                if (line.StartsWith('#')) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 2 || !Number(parts[0], out double s) || !Number(parts[1], out double v)) continue;
                lock (Gate) if (srtt < 0) { srtt = s; rttvar = v; }
                return;
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value >= 0 && value <= 10000;

    /// <summary>Written when the program closes, if anything was seen: to a file beside, which then takes the name.</summary>
    public static void Save(string file) {
        string text;
        lock (Gate) {
            if (!changed || srtt < 0) return;
            changed = false;
            text = Head + "\n" + srtt.ToString("0.###", CultureInfo.InvariantCulture) + "\t" + rttvar.ToString("0.###", CultureInfo.InvariantCulture) + "\n";
        }
        string temp = file + ".tmp";
        try {
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
