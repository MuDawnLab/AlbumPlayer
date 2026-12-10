using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// What became of a video whose original was replaced by a new file made from it: the parts of the old video that the
/// new one holds, in its order (where each really begins and ends in the old one), and how long the old one was. The
/// times of thumbnails chosen on the old video are moved by it onto the new one. Kept with the queue's job, so a start
/// after a stop does the same.
/// </summary>
public sealed record VideoTrim(IReadOnlyList<Part> Pieces, double OldMs) {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>How long the new video is.</summary>
    public double NewMs => Pieces.Sum(p => Math.Max(0, p.EndMs - p.StartMs));

    /// <summary>
    /// A moment of the old video in the new one. A moment that was taken out goes to the place right after where it was (the first moment
    /// of what comes next); one after the end of the new video, to a little before its end.
    /// </summary>
    public double Map(double oldMs) {
        double at = 0;
        foreach (var p in Pieces) {
            if (oldMs >= p.StartMs && oldMs < p.EndMs) return at + oldMs - p.StartMs;
            at += Math.Max(0, p.EndMs - p.StartMs);
        }
        at = 0;
        foreach (var p in Pieces) {
            if (oldMs < p.StartMs) return at;
            at += Math.Max(0, p.EndMs - p.StartMs);
        }
        return Math.Max(0, at - 100);
    }

    public string ToText() => string.Join(";", Pieces.Select(p => p.StartMs.ToString("0.###", Inv) + "-" + p.EndMs.ToString("0.###", Inv)))
        + "|" + OldMs.ToString("0.###", Inv);

    public static VideoTrim? Parse(string? text) {
        string[] two = (text ?? "").Split('|');
        if (two.Length != 2 || !double.TryParse(two[1], NumberStyles.Float, Inv, out double old) || old <= 0) return null;
        var pieces = new List<Part>();
        foreach (string one in two[0].Split(';')) {
            int cut = one.IndexOf('-', 1);
            if (cut <= 0 || !double.TryParse(one[..cut], NumberStyles.Float, Inv, out double a) || !double.TryParse(one[(cut + 1)..], NumberStyles.Float, Inv, out double b) || a < 0 || b <= a) return null;
            pieces.Add(new Part(a, b));
        }
        return pieces.Count == 0 ? null : new VideoTrim(pieces, old);
    }
}
