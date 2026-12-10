namespace AlbumPlayer.Core;

/// <summary>
/// Where a file is, in a way that survives a drive letter change: the volume it is on and the path without the
/// letter ("\Photos\Trip\a.mp4"). A network place has no volume and keeps its whole path ("\\server\share\a.mp4").
/// </summary>
public readonly record struct StoredPath(long VolumeId, string Path) {
    public const long NoVolume = 0;
    public bool IsNetwork => VolumeId == NoVolume;
    public bool IsEmpty => string.IsNullOrEmpty(Path);

    public string Name => System.IO.Path.GetFileName(Path);
    public StoredPath Parent {
        get {
            int cut = Path.LastIndexOf('\\');
            return cut <= 0 ? new(VolumeId, "\\") : new(VolumeId, Path[..cut]);
        }
    }
    public StoredPath Child(string name) => new(VolumeId, Path.EndsWith('\\') ? Path + name : Path + "\\" + name);

    public bool Equals(StoredPath other) => VolumeId == other.VolumeId && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(VolumeId, StringComparer.OrdinalIgnoreCase.GetHashCode(Path ?? ""));
    // (The one a record writes for itself prints every property, so also Parent, which has a Parent of its own, without
    // end: the stack runs out and the program is gone. Whatever prints a record that has a place in it comes here.)
    public override string ToString() => VolumeId + "|" + Path;

    /// <summary>True when this is the folder itself or something inside it.</summary>
    public bool IsUnder(StoredPath folder) {
        if (VolumeId != folder.VolumeId) return false;
        string root = folder.Path.TrimEnd('\\');
        return Path.Length == root.Length ? string.Equals(Path, root, StringComparison.OrdinalIgnoreCase)
            : Path.Length > root.Length && Path[root.Length] == '\\' && Path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>A part of a video, start and end in milliseconds.</summary>
public readonly record struct Part(double StartMs, double EndMs) {
    public double LengthMs => EndMs - StartMs;
    public bool IsValid => EndMs > StartMs && StartMs >= 0;
}

/// <summary>
/// How the picture sits in the window: the person's turn (degrees, any angle), the zoom (1 = fits) and how far the
/// picture is moved from the middle, as parts of the window (0 = middle).
/// </summary>
public readonly record struct ViewPose(double Rotation = 0, double Zoom = 1, double PanX = 0, double PanY = 0) {
    public static readonly ViewPose Plain = new(0, 1, 0, 0);
    public bool IsPlain => Rotation == 0 && Zoom == 1 && PanX == 0 && PanY == 0;
}

/// <summary>
/// A scene, handed on as one bundle: which original, when in it, which part, how it is turned and zoomed, how it
/// is adjusted, and where it is cut. The scene seen in the large view is the same scene in the cover window, the
/// seek-bar preview, a capture and a made file, because all of them are given this and nothing else.
/// </summary>
public sealed record SceneRef {
    public required StoredPath Source { get; init; }
    /// <summary>Where in the video, in milliseconds; null for a photo.</summary>
    public double? TimeMs { get; init; }
    public Part? Part { get; init; }
    public ViewPose Pose { get; init; } = ViewPose.Plain;
    public AdjustValues Adjust { get; init; } = AdjustValues.None;
    /// <summary>Where to cut, or null for what the pose shows.</summary>
    public CropFraction? Crop { get; init; }
    public Drawings Drawings { get; init; } = Drawings.None;
}
