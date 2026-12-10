namespace AlbumPlayer.Core;

public enum NoticeKind { Info, Busy, Warning, Done }

/// <summary>A button on a notice card. A card opens something only through one of these, never by itself.</summary>
public sealed record NoticeAction(string Label, Action Run) {
    /// <summary>Pressing it leaves the card up.</summary>
    public bool Keeps { get; init; }
}

/// <summary>
/// A message for the person: a bold line, an optional explanation and optional buttons. A folder window shows it as a
/// card in a corner; while a large view is up it is said there as one line of see-through text instead, because
/// nothing may cover the video or the photo.
/// </summary>
public sealed record Notice(string Title, string? Body = null, NoticeKind Kind = NoticeKind.Info) {
    public IReadOnlyList<NoticeAction> Actions { get; init; } = [];
    /// <summary>Seconds on screen of one with a button; 0 uses the usual time.</summary>
    public double Seconds { get; init; }
    /// <summary>Stays until one of its buttons is pressed, and is never said in a large view instead.</summary>
    public bool Stays { get; init; }
    /// <summary>It says that something failed (or the app froze): it has [Report it] at its end, which opens the box for
    /// telling the makers. Nothing opens by itself.</summary>
    public ProblemCase? Report { get; init; }
}

public static class NoticeRules {
    public const double WithoutButtons = 2, WithButtons = 6, CornerLine = 1.6;

    /// <summary>
    /// Cards close by themselves: after 2 seconds without a button, whatever they say; 2 to 6 with one; and the clock stops
    /// while the mouse is on the card. A "working on it" card only goes out of sight after 2 seconds: its work goes on
    /// (the old app's UpscaleToast). One that stays waits for a button (0 here).
    /// </summary>
    public static double SecondsOnScreen(Notice notice) {
        if (notice.Stays) return 0;
        if (notice.Actions.Count == 0) return WithoutButtons;
        return notice.Seconds > 0 ? Math.Clamp(notice.Seconds, WithoutButtons, WithButtons) : WithButtons;
    }

    /// <summary>In the large view: redirected folder-window notices auto-dismiss instead of staying pinned over video playback.</summary>
    public static bool CornerLineStays(Notice notice) => false;
}
