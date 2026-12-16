namespace AlbumPlayer.Core;

/// <summary>One sample per second while making a file beside a playing video.</summary>
public sealed class EncodingBudget {
    double average = -1, integral, cap;
    bool below;
    public bool Resting { get; private set; }
    public int Limit => (int)Math.Round(cap);

    public void Configure(int maximum, int busy) {
        if (maximum == 0 || busy == 100 || cap == 0) {
            cap = maximum;
            Resting = below = false;
            average = -1;
            integral = 0;
        } else {
            cap = Math.Min(cap, maximum);
            integral = Math.Max(integral, 1 - maximum);
        }
    }

    public void Dropped() {
        if (cap == 0 || Resting) return;
        double next = Math.Max(1, cap / 2);
        integral += next - cap;
        cap = next;
    }

    public void Sample(int percent, int maximum, int busy, MathValues m) {
        Configure(maximum, busy);
        if (maximum == 0 || busy == 100) return;
        if (percent < 0) { below = false; return; }
        if (percent > busy) {
            Resting = true;
            below = false;
            average = -1;
            return;
        }
        if (Resting) {
            // Require consecutive readings with room for the smallest running share.
            bool room = percent + 1 <= busy;
            if (!room || !below) { below = room; return; }
            Resting = below = false;
            cap = 1;
            integral = 1 - maximum;
            return;
        }
        average = average < 0 ? percent : 0.35 * percent + 0.65 * average;
        double error = Math.Max(0, busy - m.MakeCpuTargetMargin) - average;
        // Positional PI. The integral is a correction in percentage points.
        double p = maximum + m.MakePiKp * error;
        if (m.MakePiKi == 0) integral = 0;
        else if (error > 0 && p + integral < maximum || error < 0 && p + integral > 1)
            integral = Math.Clamp(integral + m.MakePiKi * error, 1 - maximum, 0);
        cap = Math.Clamp(p + integral, 1, maximum);
    }
}
