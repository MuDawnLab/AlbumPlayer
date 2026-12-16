#if STORE_PREVIEW
namespace AlbumPlayer.Core;

public enum StorePhase { Preview, Unverified, Trial, Expired, Owned }
public enum StoreFeature { View, ReadRecords, ExportRecords, AdditionalTools }

/// <summary>The base app remains usable even when a license cannot be checked.</summary>
public sealed record StoreAccess(StorePhase Phase, DateTimeOffset? TrialEnd = null) {
    public const int TrialDays = 30;

    // Only the Store can establish ownership or an acquisition date. Reinstalling
    // the app or restoring a local backup must not start a new trial.
    public static StoreAccess Resolve(bool configured, bool validApp, bool ownsUpgrade,
        DateTimeOffset? acquired, DateTimeOffset now) {
        if (!configured) return new(StorePhase.Preview);
        if (!validApp) return new(StorePhase.Unverified);
        if (ownsUpgrade) return new(StorePhase.Owned);
        if (acquired is not { } start || start <= DateTimeOffset.UnixEpoch || start > now ||
            start > DateTimeOffset.MaxValue.AddDays(-TrialDays)) return new(StorePhase.Unverified);
        var end = start.ToUniversalTime().AddDays(TrialDays);
        return new(now < end ? StorePhase.Trial : StorePhase.Expired, end);
    }

    public bool Allows(StoreFeature feature, DateTimeOffset now) => feature switch {
        StoreFeature.View or StoreFeature.ReadRecords or StoreFeature.ExportRecords => true,
        StoreFeature.AdditionalTools => Phase is StorePhase.Preview or StorePhase.Owned ||
            Phase == StorePhase.Trial && now < TrialEnd,
        _ => false
    };
}
#endif
