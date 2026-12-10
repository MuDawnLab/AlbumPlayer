using AlbumPlayer.Core;

namespace AlbumPlayer.Media;

/// <summary>The masks of a picture's spots as files FFmpeg reads: each one picture of plain planes (green, blue and red, all the
/// same), as big as the dots its spot reaches. Deleted when it is let go of.</summary>
public sealed class SpotMasks : IDisposable {
    readonly List<(string File, (int X, int Y, int Width, int Height) Box, AdjustValues Values)> all = new();

    /// <param name="map">Where the dots of what is made are on the upright picture.</param>
    public SpotMasks(AdjustSpots spots, SpotMap map, int width, int height, string folder) {
        IoGuard.AssertOffUi();
        try {
            foreach (var spot in spots.Showing) {
                var place = SpotPlace.Of(spot, map);
                var box = place.Bounds(width, height);
                if (box.Width <= 0) continue;
                byte[] mask = place.Mask(box);
                string file = Path.Combine(folder, "spot-" + Guid.NewGuid().ToString("N")[..10] + ".raw");
                all.Add((file, box, spot.Values));
                using var to = new FileStream(file, FileMode.Create, FileAccess.Write);
                for (int plane = 0; plane < 3; plane++) to.Write(mask);
            }
        } catch { Dispose(); throw; }
    }

    public int Count => all.Count;

    /// <summary>The inputs, as the command line takes them.</summary>
    public string Inputs => string.Concat(all.Select(m => FormattableString.Invariant($"-f rawvideo -pix_fmt gbrp -s {m.Box.Width}x{m.Box.Height} -i {Ffmpeg.Quote(m.File)} ")));

    /// <summary>What the graph is given of them, the first one being this input. <paramref name="numbers"/>: the brightness rule's
    /// numbers, the whole picture's (null: the first ones).</summary>
    public List<SpotCut> Cuts(int first, LightNumbers? numbers = null) => all.Select((m, i) => new SpotCut(m.Box, m.Values with { Numbers = numbers }, first + i)).ToList();

    public void Dispose() {
        foreach (var (file, _, _) in all) try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        all.Clear();
    }
}
