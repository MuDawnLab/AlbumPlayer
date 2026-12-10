using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// How long each drive keeps the large view waiting for what it reads, learned while videos play, so that a slow drive
/// gets more read ahead.
///
/// The formula is the internet's retransmission timer (RFC 6298, section 2), put to another use. There a sender learns how long an
/// answer takes (R, one round trip) and how much that varies, and waits SRTT + 4·RTTVAR before it gives a packet up. Here R is one wait
/// of the player for a drive (what it was told to read had not come yet; a drive waking up is in it), and the seconds read ahead are
/// SRTT + 4·RTTVAR, so a drive that keeps the player waiting longer, or now short and now long, gets more:
///   first R:    SRTT = R, RTTVAR = R / 2
///   each next:  RTTVAR = ¾·RTTVAR + ¼·|SRTT − R|, then SRTT = ⅞·SRTT + ⅛·R   (RTTVAR with the SRTT before it, as the RFC says)
/// Example: waits of 0.6 s that vary by 0.4 s → 0.6 + 4·0.4 = 2.2 s.
///
/// Beside it, how long the drive took to wake (the longest wait after a rest, so it comes back at once when it is longer, and is lowered
/// only by waits after rests of a minute or more, an eighth at a time): while a video is paused, twice that is read ahead.
///
/// Each drive is known by its volume's serial number (a letter may be another drive tomorrow); a network folder by its server and share.
/// Kept in memory while the program runs, and written to C: only when it closes (a small file of its own beside the records, which are
/// not touched): never while a video plays.
/// </summary>
public static class DriveWaits {
    const double Alpha = 1.0 / 8, Beta = 1.0 / 4, MostWait = 120;
    static double K => MathParams.Current.DriveK;
    static double WakeDecay => MathParams.Current.DriveWakeDecay;
    const int MostDrives = 64;
    const double DefaultSleepEstSecs = 180.0, MinSleepEstSecs = 15.0, MaxSleepEstSecs = 3600.0;
    const int ConcMinSamples = 12;
    const string Head = "# Album Player: how long each drive kept the video waiting (seconds). key, SRTT, RTTVAR, wake, conc, sleepEst";

    /// <summary>
    /// Per-drive read concurrency learner using throughput slope + Little's law (L = λ·W ⇒ T(N) = L / W).
    /// After at least 12 non-wake samples, increases N up to SSD/HDD ceiling when throughput gains >= MinGain
    /// without latency degradation, and steps back to max(1, N - 1) when throughput flattens or latency rises.
    /// </summary>
    public sealed class ConcurrencyController {
        public int CurrentN;
        int prevN;
        double prevThroughput;
        double minAvgWait = double.PositiveInfinity;
        int samples;
        double sumWait;
        double sumInFlight;
        int cooldownWindows;

        public int Effective(bool isSsd) {
            var mp = MathParams.Current;
            int maxN = Math.Max(1, isSsd ? mp.DiskConcMaxSsd : mp.DiskConcMaxHdd);
            int n = CurrentN > 0 ? CurrentN : (isSsd ? 4 : 2);
            return Math.Clamp(n, 1, maxN);
        }

        public bool Record(bool isSsd, double waitSecs, int inFlight) {
            if (!double.IsFinite(waitSecs) || waitSecs <= 0 || inFlight <= 0) return false;
            var mp = MathParams.Current;
            int maxN = Math.Max(1, isSsd ? mp.DiskConcMaxSsd : mp.DiskConcMaxHdd);
            if (CurrentN <= 0) CurrentN = Math.Clamp(isSsd ? 4 : 2, 1, maxN);
            else if (CurrentN > maxN) CurrentN = maxN;

            int before = CurrentN;
            samples++;
            sumWait += waitSecs;
            sumInFlight += Math.Clamp(inFlight, 1, CurrentN);
            if (samples < ConcMinSamples) return false;

            double avgWait = sumWait / samples;
            double avgConc = sumInFlight / samples;
            double throughput = avgConc / Math.Max(avgWait, 0.0005);
            samples = 0;
            sumWait = 0;
            sumInFlight = 0;

            if (avgWait < minAvgWait) minAvgWait = avgWait;
            double minGain = Math.Max(0.01, mp.DiskConcMinGain);
            bool latencyBad = double.IsFinite(minAvgWait) && minAvgWait > 0 && avgWait > minAvgWait * 1.45 && CurrentN > 1;

            if (prevThroughput > 0) {
                double gain = (throughput - prevThroughput) / prevThroughput;
                if (CurrentN > prevN) {
                    if (gain >= minGain && !latencyBad) {
                        prevN = CurrentN;
                        prevThroughput = throughput;
                        if (CurrentN < maxN && cooldownWindows <= 0) CurrentN++;
                    } else {
                        CurrentN = Math.Max(1, CurrentN - 1);
                        prevN = CurrentN;
                        prevThroughput = 0;
                        cooldownWindows = 3;
                    }
                } else {
                    if (latencyBad) {
                        CurrentN = Math.Max(1, CurrentN - 1);
                        prevN = CurrentN;
                        prevThroughput = 0;
                        cooldownWindows = 3;
                    } else if (cooldownWindows > 0) {
                        cooldownWindows--;
                        prevN = CurrentN;
                        prevThroughput = throughput;
                    } else if (CurrentN < maxN) {
                        prevN = CurrentN;
                        prevThroughput = throughput;
                        CurrentN++;
                    } else {
                        prevN = CurrentN;
                        prevThroughput = throughput;
                    }
                }
            } else {
                prevN = CurrentN;
                prevThroughput = throughput;
                if (latencyBad) {
                    CurrentN = Math.Max(1, CurrentN - 1);
                    prevN = CurrentN;
                    prevThroughput = 0;
                    cooldownWindows = 3;
                } else if (cooldownWindows > 0) {
                    cooldownWindows--;
                } else if (CurrentN < maxN) {
                    CurrentN++;
                }
            }
            return CurrentN != before;
        }
    }

    sealed class Drive {
        public double Srtt, Rttvar, Wake;
        public double SleepEst = DefaultSleepEstSecs;
        public readonly ConcurrencyController Conc = new();
        public long Seen;
    }

    static readonly Lock Gate = new();
    static readonly Dictionary<string, Drive> Drives = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> PlayingLines = new(StringComparer.OrdinalIgnoreCase);
    static long clock;
    static bool changed;

    /// <summary>The name a drive is known by: its volume's serial number, or (none known) the server and share or the letter.</summary>
    public static string KeyOf(string root, uint volumeSerial) =>
        volumeSerial != 0 ? "v" + volumeSerial.ToString("X8", CultureInfo.InvariantCulture) : "r" + root.TrimEnd('\\').ToUpperInvariant();

    /// <summary>One wait of the player for this drive, in seconds.</summary>
    /// <param name="afterRest">It was the first read after the drive had nothing to read (a file opened, a pause played on): it may have
    /// been waking up.</param>
    /// <param name="longRest">That rest was a minute or more: a short wait then says the drive wakes faster than was thought.</param>
    public static void Sample(string key, double seconds, bool afterRest, bool longRest = false) {
        if (key.Length == 0 || !double.IsFinite(seconds) || seconds < 0) return;
        double r = Math.Min(seconds, MostWait);
        lock (Gate) {
            if (!Drives.TryGetValue(key, out var d)) {
                if (Drives.Count >= MostDrives) Drives.Remove(Drives.MinBy(p => p.Value.Seen).Key);
                Drives[key] = d = new Drive { Srtt = r, Rttvar = r / 2 };
            } else {
                d.Rttvar = (1 - Beta) * d.Rttvar + Beta * Math.Abs(d.Srtt - r);
                d.Srtt = (1 - Alpha) * d.Srtt + Alpha * r;
            }
            if (afterRest) {
                if (r > d.Wake) d.Wake = r;
                else if (longRest) d.Wake += WakeDecay * (r - d.Wake);
            }
            d.Seen = ++clock;
            changed = true;
        }
    }

    /// <summary>SRTT + 4·RTTVAR for this drive; 0 while nothing is known of it.</summary>
    public static double AheadSecs(string key) {
        lock (Gate) return key.Length > 0 && Drives.TryGetValue(key, out var d) ? d.Srtt + K * d.Rttvar : 0;
    }

    /// <summary>How long this drive usually keeps the player waiting (SRTT); 0 while nothing is known of it.</summary>
    public static double TypicalSecs(string key) {
        lock (Gate) return key.Length > 0 && Drives.TryGetValue(key, out var d) ? d.Srtt : 0;
    }

    /// <summary>How long this drive took to wake, as far as is known; 0 while nothing is.</summary>
    public static double WakeSecs(string key) {
        lock (Gate) return key.Length > 0 && Drives.TryGetValue(key, out var d) ? d.Wake : 0;
    }

    /// <summary>Updates the set of drive lines currently playing video so background concurrency yields to 1 on those drives.</summary>
    public static void SetPlayingPaths(IReadOnlyList<string> paths) {
        lock (Gate) {
            PlayingLines.Clear();
            foreach (string p in paths) {
                if (string.IsNullOrEmpty(p)) continue;
                string line = VolumeQueues.LineOf(p);
                if (line.Length > 0) PlayingLines.Add(line);
            }
        }
    }

    /// <summary>True when a video is currently playing from the given drive line (e.g. "E:").</summary>
    public static bool IsPlayingOnLine(string driveLine) {
        if (string.IsNullOrEmpty(driveLine)) return false;
        lock (Gate) return PlayingLines.Contains(driveLine);
    }

    /// <summary>Target concurrent read count for a drive. Immediately yields to 1 while a video plays on that drive.</summary>
    public static int EffectiveConcurrency(string driveKey, string driveLine, bool isSsd) {
        lock (Gate) {
            if (driveLine.Length > 0 && PlayingLines.Contains(driveLine)) return 1;
            if (driveKey.Length > 0 && Drives.TryGetValue(driveKey, out var d)) return d.Conc.Effective(isSsd);
            var mp = MathParams.Current;
            int maxN = Math.Max(1, isSsd ? mp.DiskConcMaxSsd : mp.DiskConcMaxHdd);
            return Math.Clamp(isSsd ? 4 : 2, 1, maxN);
        }
    }

    /// <summary>Records one completed read sample for concurrency learning, excluding wake-up spikes and active video playback.</summary>
    public static void RecordConcurrency(string driveKey, string driveLine, bool isSsd, double waitSecs, int inFlight, bool isWake = false) {
        if (isWake || driveKey.Length == 0 || !double.IsFinite(waitSecs) || waitSecs <= 0 || inFlight <= 0) return;
        lock (Gate) {
            if (driveLine.Length > 0 && PlayingLines.Contains(driveLine)) return;
            if (!Drives.TryGetValue(driveKey, out var d)) {
                if (Drives.Count >= MostDrives) Drives.Remove(Drives.MinBy(p => p.Value.Seen).Key);
                Drives[driveKey] = d = new Drive();
            }
            // Exclude probable drive wake-up latency spikes from concurrency learning.
            double wakeSpike = d.Wake > 0 ? Math.Max(2.0, 0.6 * d.Wake) : 2.5;
            if (waitSecs >= wakeSpike) return;
            if (d.Conc.Record(isSsd, waitSecs, inFlight)) {
                d.Seen = ++clock;
                changed = true;
            }
        }
    }

    /// <summary>Learned idle-to-sleep time estimate (seconds) for this drive; defaults to 180 s.</summary>
    public static double SleepEstSecs(string key) {
        lock (Gate) return key.Length > 0 && Drives.TryGetValue(key, out var d) ? d.SleepEst : DefaultSleepEstSecs;
    }

    /// <summary>Updates the learned sleep-time estimate after an idle gap of <paramref name="idleSecs"/> followed by a read wait of <paramref name="readWaitSecs"/>.</summary>
    public static void SampleIdleRead(string key, double idleSecs, double readWaitSecs) {
        if (key.Length == 0 || !double.IsFinite(idleSecs) || !double.IsFinite(readWaitSecs) || idleSecs < 10 || readWaitSecs < 0) return;
        lock (Gate) {
            if (!Drives.TryGetValue(key, out var d)) {
                if (Drives.Count >= MostDrives) Drives.Remove(Drives.MinBy(p => p.Value.Seen).Key);
                Drives[key] = d = new Drive();
            }
            double wakeThresh = Math.Max(2.0, 0.6 * d.Wake);
            if (readWaitSecs >= wakeThresh) {
                double weight = idleSecs < d.SleepEst ? 0.3 : 0.15;
                d.SleepEst = Math.Clamp((1.0 - weight) * d.SleepEst + weight * idleSecs, MinSleepEstSecs, MaxSleepEstSecs);
                d.Seen = ++clock;
                changed = true;
            } else if (readWaitSecs < 0.5 && idleSecs > d.SleepEst * 0.85) {
                d.SleepEst = Math.Clamp(Math.Max(d.SleepEst, idleSecs * 1.15), MinSleepEstSecs, MaxSleepEstSecs);
                d.Seen = ++clock;
                changed = true;
            }
        }
    }

    /// <summary>Count of drives with learned concurrency or sleep-time data, for the Math options summary.</summary>
    public static (int ConcurrencyDrives, int SleepDrives, double MinSleepSecs) LearnedSummary() {
        lock (Gate) {
            int conc = 0, sleep = 0;
            double minSleep = double.PositiveInfinity;
            foreach (var d in Drives.Values) {
                if (d.Conc.CurrentN > 0) conc++;
                if (Math.Abs(d.SleepEst - DefaultSleepEstSecs) > 0.5) {
                    sleep++;
                    if (d.SleepEst < minSleep) minSleep = d.SleepEst;
                }
            }
            return (conc, sleep, double.IsFinite(minSleep) ? minSleep : DefaultSleepEstSecs);
        }
    }

    /// <summary>What was learned before (at the start, off the screen thread). A missing or spoiled file is nothing learned.</summary>
    public static void Load(string file) {
        try {
            if (!File.Exists(file)) return;
            var read = new List<(string, Drive)>();
            foreach (string line in File.ReadLines(file)) {
                if (line.StartsWith('#')) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 4 || parts[0].Length == 0) continue;
                if (!Number(parts[1], out double srtt) || !Number(parts[2], out double rttvar) || !Number(parts[3], out double wake)) continue;
                var d = new Drive { Srtt = srtt, Rttvar = rttvar, Wake = wake };
                if (parts.Length >= 5 && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int conc) && conc >= 1 && conc <= 12)
                    d.Conc.CurrentN = conc;
                if (parts.Length >= 6 && double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double sleepEst) && double.IsFinite(sleepEst) && sleepEst >= MinSleepEstSecs && sleepEst <= MaxSleepEstSecs)
                    d.SleepEst = sleepEst;
                read.Add((parts[0], d));
            }
            lock (Gate) {
                foreach (var (key, d) in read.Take(MostDrives)) {
                    if (Drives.ContainsKey(key)) continue;
                    d.Seen = ++clock;
                    Drives[key] = d;
                }
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value >= 0 && value <= MostWait * 10;

    /// <summary>Written when the program closes, if anything was learned: all of it to a file beside, which then takes the name.</summary>
    public static void Save(string file) {
        string text;
        lock (Gate) {
            if (!changed) return;
            changed = false;
            var lines = new List<string> { Head };
            foreach (var (key, d) in Drives.OrderByDescending(p => p.Value.Seen))
                lines.Add(string.Join('\t', key,
                    d.Srtt.ToString("0.###", CultureInfo.InvariantCulture),
                    d.Rttvar.ToString("0.###", CultureInfo.InvariantCulture),
                    d.Wake.ToString("0.###", CultureInfo.InvariantCulture),
                    d.Conc.CurrentN.ToString(CultureInfo.InvariantCulture),
                    d.SleepEst.ToString("0.#", CultureInfo.InvariantCulture)));
            text = string.Join("\n", lines) + "\n";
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
