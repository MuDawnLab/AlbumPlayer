namespace GanJik.Core;

/// <summary>
/// Where a hand that is moving something (the seek bar's place, the album's scroll) will be a moment from now, so that
/// what it is going to need is read before it gets there (and 6).
///
/// The α-β filter of radar tracking (Kalman's steady state for a thing moving at an even speed): with each new place z, dt after the
/// last, the guess is x + v·dt, what it missed by is r = z − guess, and then x = guess + α·r, v = v + (β ÷ dt)·r. Where it will be after
/// h more: x + v·(time since the last place + h). α = 0.6 follows the hand closely; β = α² ÷ (2 − α) ≈ 0.26 (Benedict and Bordner's
/// pair, which smooths the speed best for that α). Nothing is guessed once the hand has rested <see cref="StillMs"/> or has turned
/// back (its last move goes against the speed): what was going to be read for it is let go.
/// </summary>
public sealed class Lead {
    public static double Alpha => MathParams.Current.LeadAlpha;
    public static double Beta { get { double a = Alpha; return a * a / (2 - a); } }
    public static double StillMs => MathParams.Current.LeadStillMs;

    double x, v, at = -1, last, lastMove;

    /// <summary>The hand let go, or something else moved the place: nothing is known of where it goes.</summary>
    public void Clear() { at = -1; v = 0; lastMove = 0; }

    /// <summary>The place now (<paramref name="now"/> in milliseconds).</summary>
    public void Note(double now, double place) {
        if (at < 0 || now - at > StillMs) { x = last = place; v = 0; at = now; lastMove = 0; return; }
        double dt = Math.Max(1, now - at), guess = x + v * dt, missed = place - guess;
        x = guess + Alpha * missed;
        v += Beta / dt * missed;
        if (place != last) lastMove = place - last;
        last = place;
        at = now;
    }

    /// <summary>Where it will be <paramref name="aheadMs"/> from now; null while it rests, turns back or has not moved yet.</summary>
    public double? Ahead(double now, double aheadMs) {
        if (at < 0 || now - at > StillMs || v == 0 || lastMove == 0 || Math.Sign(lastMove) != Math.Sign(v)) return null;
        return x + v * (now - at + aheadMs);
    }

    /// <summary>How fast it moves now (place per millisecond; 0 while it rests).</summary>
    public double Speed(double now) => at < 0 || now - at > StillMs ? 0 : v;
}
