using System;
using System.Collections.Generic;

namespace AlbumPlayer.Core;

/// <summary>
/// Selects and validates preview thumbnails shown above a seek bar.
/// </summary>
public static class PreviewPick
{
    /// <summary>
    /// Maps a time in milliseconds to the start of its scene-step bucket.
    /// The time is clamped to [0, max(0, durationMs - 1)] before bucketing;
    /// a step of zero or less is treated as one millisecond.
    /// </summary>
    public static double Bucket(double ms, double stepMs, double durationMs)
    {
        double step = stepMs <= 0 ? 1 : stepMs;
        double max = Math.Max(0, durationMs - 1);
        double clamped = Math.Clamp(ms, 0, max);
        return Math.Floor(clamped / step) * step;
    }

    /// <summary>
    /// Determines whether a candidate thumbnail should replace the one currently shown.
    /// A candidate wins when nothing is shown, when it is strictly closer to the pointed
    /// time, or when it is a precise image of the same bucket replacing an imprecise one.
    /// Equal distance or a farther candidate does not replace the shown image.
    /// </summary>
    public static bool Better(
        double candidateMs,
        bool candidatePrecise,
        double? shownMs,
        bool shownPrecise,
        double pointedMs)
    {
        if (shownMs is null)
        {
            return true;
        }

        double candidateDistance = Math.Abs(candidateMs - pointedMs);
        double shownDistance = Math.Abs(shownMs.Value - pointedMs);

        if (candidateDistance < shownDistance)
        {
            return true;
        }

        if (candidateMs == shownMs.Value)
        {
            return candidatePrecise && !shownPrecise;
        }

        return false;
    }

    /// <summary>
    /// Finds the kept bucket closest to the pointed time that is allowed to replace
    /// the shown thumbnail. When nothing is shown, only times within maxDistanceMs
    /// are considered; when something is shown, any closer time is allowed.
    /// Ties choose the earlier time, and the input sequence is enumerated once.
    /// </summary>
    public static double? Nearest(
        IEnumerable<double> kept,
        double pointedMs,
        double? shownMs,
        bool shownPrecise,
        double maxDistanceMs)
    {
        double? best = null;
        double bestDistance = 0;

        foreach (double time in kept)
        {
            double distance = Math.Abs(time - pointedMs);

            if (shownMs is null && distance > maxDistanceMs)
            {
                continue;
            }

            if (!Better(time, false, shownMs, shownPrecise, pointedMs))
            {
                continue;
            }

            if (best is null || distance < bestDistance || (distance == bestDistance && time < best.Value))
            {
                best = time;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// Snaps a guessed time to the nearest point on the seek bar that the mouse can
    /// actually address, then maps it back to a scene-step bucket. Degenerate track
    /// width or duration values fall back to bucketing the original time.
    /// </summary>
    public static double SnapToPixel(
        double ms,
        double trackLeft,
        double trackWidth,
        double durationMs,
        double stepMs)
    {
        if (trackWidth <= 0 || durationMs <= 0)
        {
            return Bucket(ms, stepMs, durationMs);
        }

        double x = Math.Round(trackLeft + Math.Clamp(ms / durationMs, 0, 1) * trackWidth);
        double t = Math.Clamp((x - trackLeft) / trackWidth, 0, 1) * durationMs;
        return Bucket(t, stepMs, durationMs);
    }
}
