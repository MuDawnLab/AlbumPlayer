using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace AlbumPlayer.Media;

/// <summary>Finds a break in the opening audio without removing quiet samples.</summary>
public sealed class SpeechEdge(double openingSeconds, double minimumEnd = 0) {
    const int Rate = 16000, FrameMs = 20, FrameBytes = Rate * 2 * FrameMs / 1000;
    // A syllable can have a much shorter internal break than the pause between phrases.
    const int PauseMs = 320;
    // Shorter speech is sent alone only when nothing follows it: one syllable says little about the spoken language.
    const int EnoughSpeechMs = 1000, LongPauseMs = 1200;
    // Clicks and knocks are not speech.
    const int MinimumSpeechMs = 240;
    // Speech stands out from steady noise and music, which are followed by the floor.
    const double AboveFloor = 3.5, BelowPeak = .12, Faintest = 6;
    // Without a pause or without anything that stands out, the cut goes to the quietest moment just before the limit.
    const int LookBackMs = 3000, SoundLimit = 2;
    public const double LookBackSeconds = LookBackMs / 1000.0;
    readonly List<double> levels = [];
    double floor, peak, loudest;
    int start, onset = -1, sound = -1;

    /// <summary>Takes the level of the next 20 ms. Returns the second to cut at once it is known.</summary>
    public double? Push(double rms) {
        int at = levels.Count * FrameMs, now = at + FrameMs;
        if (levels.Count == 0) floor = rms;
        levels.Add(rms);
        floor = Math.Max(1, floor + (rms - floor) * (rms < floor ? .25 : .003));
        peak = Math.Max(rms, peak * .995);
        double threshold = Math.Max(Faintest, Math.Max(floor * AboveFloor, peak * BelowPeak));
        loudest = Math.Max(rms, loudest);
        if (sound < 0 && rms > Faintest / 2) sound = at;
        if (rms >= threshold && onset < 0) onset = at;
        // Measured back from here each time: the floor, and with it what counts as quiet, is only known after a moment without speech.
        int quiet = 0;
        for (int i = levels.Count - 1; i >= start && levels[i] < threshold && quiet < LongPauseMs; i--) quiet += FrameMs;
        if (quiet >= PauseMs && loudest >= threshold) {
            int voiced = 0;
            for (int i = start; i < levels.Count; i++) if (levels[i] >= threshold) voiced += FrameMs;
            double cut = (now - quiet / 2) / 1000.0;
            if (cut >= minimumEnd && voiced >= (quiet < LongPauseMs ? EnoughSpeechMs : MinimumSpeechMs)) return cut;
            if (quiet >= LongPauseMs) { onset = -1; loudest = 0; start = levels.Count; }
        }
        double limit = onset >= 0 ? onset / 1000.0 + openingSeconds : sound >= 0 ? sound / 1000.0 + SoundLimit * openingSeconds : double.PositiveInfinity;
        return now / 1000.0 >= Math.Max(limit, minimumEnd) ? Quietest() : null;
    }

    double Quietest() {
        const int width = 5;
        int from = Math.Max(Math.Max(levels.Count - LookBackMs / FrameMs, levels.Count / 2), (int)Math.Ceiling(minimumEnd * 1000 / FrameMs) - width / 2);
        double best = double.PositiveInfinity;
        int where = levels.Count;
        for (int i = from; i + width <= levels.Count; i++) {
            double sum = 0;
            for (int k = 0; k < width; k++) sum += levels[i + k];
            // The latest of equals keeps as much sound as possible.
            if (sum <= best) (best, where) = (sum, i + width / 2);
        }
        return where * FrameMs / 1000.0;
    }

    public static (double Seconds, bool Silent, bool Ended) Cut(string ffmpeg, string video, string wav,
        double from, double limit, double opening, double lead, int timeout, CancellationToken stop) {
        var edge = new SpeechEdge(opening, lead);
        using var pcm = new MemoryStream();
        using var deadline = new CancellationTokenSource(timeout);
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
        string Sec(double n) => n.ToString("0.######", CultureInfo.InvariantCulture);
        string args = $"-v error -nostdin -ss {Sec(from)} -i {Ffmpeg.Quote(video)} -t {Sec(limit)} -map 0:a:0 -vn -sn -dn -af aresample=async=1:first_pts=0 -ac 1 -ar 16000 -f s16le pipe:1";
        long bytes = 0;
        bool silent = true;
        double? cut = null;
        try {
            bool ok = Ffmpeg.Read(ffmpeg, args, reading.Token, stream => {
                byte[] frame = new byte[FrameBytes];
                while (true) {
                    int n = stream.ReadAtLeast(frame, frame.Length, throwOnEndOfStream: false);
                    if (n < 2) break;
                    long energy = 0;
                    foreach (int sample in MemoryMarshal.Cast<byte, short>(frame.AsSpan(0, n))) {
                        energy += sample * sample;
                        if (Math.Abs(sample) > 1) silent = false;
                    }
                    if (bytes < Rate * 2 * 30) pcm.Write(frame, 0, n);
                    bytes += n;
                    cut = edge.Push(Math.Sqrt(energy / (n / 2.0)));
                    if (cut != null) { reading.Cancel(); break; }
                }
            });
            if (!ok) throw new InvalidDataException("Audio extraction failed");
        } catch (OperationCanceledException) when (cut != null || deadline.IsCancellationRequested) { }
        stop.ThrowIfCancellationRequested();
        if (deadline.IsCancellationRequested) throw new TimeoutException("Audio extraction timed out");
        bool ended = cut == null && bytes / (2.0 * Rate) < limit - .001;
        if (cut == null && !ended && double.IsPositiveInfinity(opening)) cut = edge.Quietest();
        double seconds = Math.Min(cut ?? limit, Math.Min(limit, bytes / (2.0 * Rate)));
        if (!silent && seconds is > 0 and < 30) {
            int size = (int)Math.Round(seconds * Rate) * 2;
            using var writer = new BinaryWriter(File.Create(wav), Encoding.ASCII);
            writer.Write("RIFF"u8); writer.Write(size + 36); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(Rate); writer.Write(Rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(size);
            writer.Write(pcm.GetBuffer(), 0, size);
        }
        return (seconds, silent, ended);
    }
}
