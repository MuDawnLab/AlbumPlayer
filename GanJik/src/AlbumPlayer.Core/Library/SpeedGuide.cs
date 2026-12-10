namespace AlbumPlayer.Core;

/// <summary>
/// What to try when a drive is connected more slowly than it can be, one thing at a time: another port, another
/// cable, straight into the computer without a hub. Whenever the drive comes back the answer is seen at once: fast
/// means it was what was changed last; still slow means the next thing. It never changes; each news makes a new one.
/// </summary>
public sealed record SpeedGuide {
    public const int Port = 0, Cable = 1, Hub = 2, NothingLeft = 3;

    /// <summary>The device, by Windows' name for it, and the disks on it: either tells it when it comes back.</summary>
    public required string DeviceId { get; init; }
    public IReadOnlyList<(uint Serial, long Total)> Disks { get; init; } = [];
    public required string Name { get; init; }
    public int Step { get; init; }
    public bool Away { get; init; }
    /// <summary>It is connected fast now: what was changed last was it.</summary>
    public bool Solved { get; init; }

    /// <summary>[It is still slow]: the next thing to try.</summary>
    public SpeedGuide Next() => Solved || Step >= NothingLeft ? this : this with { Step = Step + 1 };

    /// <summary>The device was looked for: null when it is not there. An unknown speed says nothing either way.</summary>
    public SpeedGuide See(ConnectionSpeed? speed) {
        if (Solved) return this;
        return speed switch {
            null => this with { Away = true },
            ConnectionSpeed.Fast => this with { Away = false, Solved = true },
            ConnectionSpeed.Slow when Away => (this with { Away = false }).Next(),
            _ => this,
        };
    }

    public string Words => (Solved
        ? Step switch { Port => DriveTexts.WasPort, Cable => DriveTexts.WasCable, Hub => DriveTexts.WasHub, _ => DriveTexts.NowFast }
        : Step switch { Port => DriveTexts.TryPort, Cable => DriveTexts.TryCable, Hub => DriveTexts.TryNoHub, _ => DriveTexts.TriedAll }).Now;
}
