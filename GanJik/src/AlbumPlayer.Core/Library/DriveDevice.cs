namespace AlbumPlayer.Core;

/// <summary>A device with drive letters on it that Windows can take out. Every letter on it goes with it.</summary>
public sealed record DriveDevice {
    /// <summary>Windows' own name for what is taken out.</summary>
    public required string Id { get; init; }
    /// <summary>"H", "I": in order, never empty.</summary>
    public required IReadOnlyList<string> Letters { get; init; }

    public ConnectionSpeed Speed { get; init; }

    public bool Same(DriveDevice other) => Id == other.Id && Speed == other.Speed && Letters.SequenceEqual(other.Letters);
}

/// <summary>How a USB device is connected. Unknown: it can't be told, or the device has only one speed: nothing is said.</summary>
public enum ConnectionSpeed { Unknown, Fast, Slow }

/// <summary>What Windows said when it was asked to take a device out.</summary>
public enum EjectAnswer { Done, InUse, NoRights, Refused, Changed }

public enum EjectPhase { Working, Done, Failed }

/// <summary>How taking one device out stands.</summary>
public sealed record EjectState(string Id, IReadOnlyList<string> Letters, string Name, EjectPhase Phase, string Why = "", EjectAnswer? Answer = null);
