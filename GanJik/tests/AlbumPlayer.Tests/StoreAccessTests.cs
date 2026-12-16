#if STORE_PREVIEW
using AlbumPlayer.Windows;

namespace AlbumPlayer.Tests;

public class StoreAccessTests {
    static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(9));

    [Fact]
    public async Task Unconfigured_preview_never_opens_the_store_or_locks_tools() {
        Assert.False(StoreUpgrade.Configured);
        var review = await StoreUpgrade.CheckAsync(0);
        Assert.Equal(StorePhase.Preview, review.Access.Phase);
        Assert.True(review.Access.Allows(StoreFeature.AdditionalTools, Start));
        Assert.Null(review.Price);
        Assert.False(review.CanBuy);
        Assert.Equal(review, await StoreUpgrade.PurchaseAsync(0, review, () => throw new InvalidOperationException()));
    }

    [Fact]
    public void Viewing_and_record_access_survive_every_state() {
        foreach (StorePhase phase in Enum.GetValues<StorePhase>()) {
            var state = new StoreAccess(phase);
            Assert.True(state.Allows(StoreFeature.View, Start));
            Assert.True(state.Allows(StoreFeature.ReadRecords, Start));
            Assert.True(state.Allows(StoreFeature.ExportRecords, Start));
        }
    }

    [Fact]
    public void Reinstalling_does_not_restart_the_acquisition_based_trial() {
        var boundary = Start.AddDays(30);
        var original = StoreAccess.Resolve(true, true, false, Start, Start);
        Assert.Equal(StorePhase.Trial, original.Phase);
        Assert.True(original.Allows(StoreFeature.AdditionalTools, boundary.AddTicks(-1)));
        Assert.False(original.Allows(StoreFeature.AdditionalTools, boundary));
        var reinstalled = StoreAccess.Resolve(true, true, false, Start.ToUniversalTime(), boundary);
        Assert.Equal(StorePhase.Expired, reinstalled.Phase);
        Assert.Equal(original.TrialEnd, reinstalled.TrialEnd);
    }

    [Fact]
    public void Missing_dates_and_unverified_licenses_do_not_establish_new_trials_or_sales() {
        var noDate = StoreAccess.Resolve(true, true, false, null, Start);
        Assert.Equal(StorePhase.Unverified, noDate.Phase);
        Assert.Equal(noDate, StoreAccess.Resolve(true, true, false, Start.AddDays(1), Start));
        Assert.Equal(noDate, StoreAccess.Resolve(true, false, true, Start, Start));
        Assert.False(new StoreReview(noDate, "price").CanBuy);
        var restored = StoreAccess.Resolve(true, true, true, null, Start);
        Assert.Equal(StorePhase.Owned, restored.Phase);
        Assert.False(new StoreReview(restored, "price").CanBuy);
        Assert.Null(restored.TrialEnd);
    }

    [Fact]
    public void Conflicting_packages_and_product_ids_are_not_accepted() {
        var catalog = new StoreUpgrade.Catalog("family", "app", "upgrade", "upgrade/sku", true, false);
        Assert.True(catalog.Matches("family"));
        Assert.False(catalog.Matches(null));
        Assert.False(catalog.Matches("other-family"));
        Assert.False((catalog with { SkuId = "upgrade-extra/sku" }).Matches("family"));
        Assert.False((catalog with { TrialFromAcquisition = false }).Matches("family"));
    }

    [Fact]
    public void A_pending_or_changed_offer_cannot_be_purchased_again() {
        var expired = StoreAccess.Resolve(true, true, false, Start, Start.AddDays(30));
        Assert.False(new StoreReview(expired).CanBuy);
        Assert.True(new StoreReview(expired, "price").CanBuy);
        Assert.False(new StoreReview(expired, "price", StoreNotice.Confirming).CanBuy);
        Assert.False(new StoreReview(expired, "price", StoreNotice.Changed).CanBuy);
        Assert.False(new StoreReview(expired, "price", StoreNotice.Unavailable).CanBuy);
    }
}
#endif
