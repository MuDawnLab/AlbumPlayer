#if STORE_PREVIEW
using AlbumPlayer.Core;
using Windows.Services.Store;

namespace AlbumPlayer.Windows;

public enum StoreNotice { None, NotPurchased, Unavailable, Changed, Confirming }

public sealed record StoreReview(StoreAccess Access, string? Price = null, StoreNotice Notice = StoreNotice.None) {
    public bool CanBuy => Access.Phase is StorePhase.Trial or StorePhase.Expired &&
        !string.IsNullOrWhiteSpace(Price) && Notice is StoreNotice.None or StoreNotice.NotPurchased;
}

/// <summary>No account identifiers, receipts, purchase flags or trial dates are stored by the app.</summary>
public static class StoreUpgrade {
    internal sealed record Catalog(string Family, string AppId, string ProductId, string SkuId,
        bool TrialFromAcquisition, bool PurchasesEnabled) {
        public bool Matches(string? family) => TrialFromAcquisition && !string.IsNullOrWhiteSpace(Family) &&
            Family.Equals(family, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(AppId) &&
            !string.IsNullOrWhiteSpace(ProductId) && !ProductId.Equals(AppId, StringComparison.OrdinalIgnoreCase) &&
            SkuId.StartsWith(ProductId + "/", StringComparison.OrdinalIgnoreCase) && SkuId.Length > ProductId.Length + 1;
    }

    // Only an approved, non-expiring durable add-on for the specified package may be offered.
    // No command-line switch or user preference can supply product identifiers.
    static Catalog? ApprovedCatalog => null;
    public static bool Configured => ApprovedCatalog is { } plan && plan.Matches(Packaging.FamilyName());
    static readonly StoreReview Preview = new(new(StorePhase.Preview));
    static readonly StoreReview Unavailable = new(new(StorePhase.Unverified), Notice: StoreNotice.Unavailable);
    static int purchasing;

    // Microsoft Store dialogs must be owned by the window that initiated the action.
    // https://learn.microsoft.com/windows/uwp/monetize/in-app-purchases-and-trials
    static StoreContext Connect(nint owner) {
        var store = StoreContext.GetDefault();
        WinRT.Interop.InitializeWithWindow.Initialize(store, owner);
        return store;
    }

    static bool Same(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    static async Task<StoreAccess> ReadAccess(StoreContext store, Catalog plan) {
        // GetAppLicenseAsync also returns the Store's cached licenses when offline.
        var license = await store.GetAppLicenseAsync();
        if (!license.IsActive || license.IsTrial ||
            !license.SkuStoreId.StartsWith(plan.AppId + "/", StringComparison.OrdinalIgnoreCase))
            return Unavailable.Access;
        bool owned = license.AddOnLicenses.Any(p => Same(p.Key, plan.SkuId) && p.Value.IsActive &&
            Same(p.Value.SkuStoreId, plan.SkuId));
        if (owned) return StoreAccess.Resolve(true, true, true, null, DateTimeOffset.UtcNow);

        var current = await store.GetStoreProductForCurrentAppAsync();
        if (current.ExtendedError != null || current.Product is not { } app || !Same(app.StoreId, plan.AppId))
            return Unavailable.Access;
        var sku = app.Skus.SingleOrDefault(x => Same(x.StoreId, license.SkuStoreId) && x.IsInUserCollection && !x.IsTrial);
        return StoreAccess.Resolve(true, true, false, sku?.CollectionData?.AcquiredDate, DateTimeOffset.UtcNow);
    }

    static async Task<StoreSku?> Offer(StoreContext store, Catalog plan) {
        var listing = await store.GetStoreProductsAsync(new[] { "Durable" }, new[] { plan.ProductId });
        if (listing.ExtendedError != null || !listing.Products.TryGetValue(plan.ProductId, out var product) ||
            !Same(product.StoreId, plan.ProductId) || product.ProductKind != "Durable" || product.IsInUserCollection)
            return null;
        return product.Skus.SingleOrDefault(x => Same(x.StoreId, plan.SkuId) &&
            !x.IsSubscription && !x.IsTrial && !x.IsInUserCollection);
    }

    public static async Task<StoreReview> CheckAsync(nint owner) {
        if (ApprovedCatalog is not { } plan || !plan.Matches(Packaging.FamilyName())) return Preview;
        if (owner == 0) return Unavailable;
        try {
            var store = Connect(owner);
            var access = await ReadAccess(store, plan);
            if (!plan.PurchasesEnabled || access.Phase is not (StorePhase.Trial or StorePhase.Expired))
                return new(access);
            try {
                string? price = (await Offer(store, plan))?.Price?.FormattedPrice;
                if (!string.IsNullOrWhiteSpace(price)) return new(access, price);
            } catch (Exception) { /* A catalog failure must not invalidate an existing license. */ }
            return new(access, Notice: StoreNotice.Unavailable);
        } catch (Exception) { return Unavailable; }
    }

    // Called only from the purchase button on the UI thread. A purchase result alone
    // does not grant access. Re-read the entitlement even when the Store reports success.
    public static async Task<StoreReview> PurchaseAsync(nint owner, StoreReview shown, Func<bool> stillOpen) {
        if (ApprovedCatalog is not { PurchasesEnabled: true } plan || !plan.Matches(Packaging.FamilyName()))
            return Preview;
        if (!shown.CanBuy || owner == 0 || Interlocked.Exchange(ref purchasing, 1) != 0)
            return shown with { Notice = StoreNotice.Unavailable };
        try {
            var store = Connect(owner);
            var access = await ReadAccess(store, plan);
            if (access.Phase is not (StorePhase.Trial or StorePhase.Expired)) return new(access);
            var sku = await Offer(store, plan);
            if (sku == null || sku.Price?.FormattedPrice != shown.Price || !stillOpen())
                return new(access, Notice: StoreNotice.Changed);
            var result = await sku.RequestPurchaseAsync();
            if (result.Status == StorePurchaseStatus.NotPurchased)
                return shown with { Notice = StoreNotice.NotPurchased };
            if (result.ExtendedError != null ||
                result.Status is not (StorePurchaseStatus.Succeeded or StorePurchaseStatus.AlreadyPurchased))
                return new(access, Notice: StoreNotice.Unavailable);
            var verified = await ReadAccess(store, plan);
            return new(verified, Notice: verified.Phase == StorePhase.Owned ? StoreNotice.None : StoreNotice.Confirming);
        } catch (Exception) { return shown with { Notice = StoreNotice.Unavailable }; }
        finally { Volatile.Write(ref purchasing, 0); }
    }
}
#endif
