#if STORE_PREVIEW
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using Avalonia;
using Avalonia.Controls;

namespace AlbumPlayer.App.Windows;

public sealed partial class OptionsWindow {
    Card StoreCard() => new() {
        Title = T("Microsoft Store에서 구매 내역 확인과 복원", "Check and restore Microsoft Store purchases"),
        Lines = [
            T("사진과 영상을 보고 기존 기록을 열거나 내보낼 때는 구매할 필요가 없습니다.",
                "Viewing photos and videos and opening or exporting existing records are free."),
            T("추가 기능은 30일 동안 무료로 체험할 수 있습니다. 체험이 끝나도 자동으로 결제되지 않습니다. 외부 AI 서비스 이용료는 별도입니다.",
                "Try additional features free for 30 days. There is no automatic charge when the trial ends. External AI services may charge separately.")
        ],
        Picture = StoreActions
    };

    Control StoreActions() {
        var status = Words("", 14, bold: true);
        var details = Words("", 13, subtle: true);
        var area = new StackPanel { Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { status, details } };
        if (!StoreUpgrade.Configured) {
            status.Text = T("스토어 연결 전 미리보기입니다.", "Store preview · not connected");
            details.Text = T("이 버전에서는 체험 기간이 시작되지 않습니다. 결제되거나 사용할 수 있는 기능이 줄어들지 않습니다.",
                "This version does not start a trial, charge you, or restrict features.");
            return area;
        }

        StoreReview? current = null;
        bool busy = false;
        var check = Press(T("구매 내역 확인·복원", "Check and restore purchases"), () => _ = Review(false));
        var buy = Press("", () => _ = Review(true));
        buy.IsVisible = false;
        status.Text = T("구매한 적이 있다면 여기에서 복원할 수 있습니다.", "You can restore an earlier purchase here.");
        details.Text = T("구매할 때 사용한 계정으로 Microsoft Store에 로그인해 주세요. 구매 내역을 확인할 때는 결제되지 않습니다.",
            "Sign in to Microsoft Store with the account you used for your purchase. Checking never charges you.");
        area.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { check, buy } });

        async Task Review(bool purchase) {
            if (busy || !area.IsEffectivelyVisible || this.TryGetPlatformHandle()?.Handle is not { } owner || owner == 0) return;
            if (purchase && current is not { CanBuy: true }) return;
            busy = true;
            check.IsEnabled = buy.IsEnabled = false;
            status.Text = T("Microsoft Store에서 확인하고 있습니다.", "Checking with Microsoft Store.");
            details.Text = "";
            try {
                current = purchase
                    ? await StoreUpgrade.PurchaseAsync(owner, current!, () => IsVisible && area.IsEffectivelyVisible &&
                        this.TryGetPlatformHandle()?.Handle == owner)
                    : await StoreUpgrade.CheckAsync(owner);
                status.Text = current.Access.Phase switch {
                    StorePhase.Owned => T("구매를 확인했습니다. 다시 구매할 필요가 없습니다.", "Purchase verified. No need to buy again."),
                    StorePhase.Trial => L.PF("무료 체험은 {0:g}에 끝납니다.", "Your free trial ends on {0:g}.", current.Access.TrialEnd?.LocalDateTime),
                    StorePhase.Expired => T("무료 체험이 끝났습니다. 자동 결제는 없습니다.", "Your free trial has ended. No automatic charge was made."),
                    _ => T("구매 내역을 확인하지 못했습니다.", "Your purchase could not be verified.")
                };
                details.Text = current.Notice switch {
                    StoreNotice.NotPurchased => T("구매를 마치지 않았습니다.", "Purchase not completed."),
                    StoreNotice.Changed => T("구매 화면을 열지 않았습니다. 상품과 가격을 다시 확인해 주세요.", "The purchase dialog did not open. Check the product and price again."),
                    StoreNotice.Confirming => T("구매가 반영되기를 기다리고 있습니다. 다시 결제하지 말고 구매 내역을 확인해 주세요.", "Waiting for your license. Check your purchase again without paying a second time."),
                    StoreNotice.Unavailable => T("인터넷과 Microsoft Store 로그인 상태를 확인한 뒤 구매 내역을 다시 확인해 주세요.", "Check your connection and Microsoft Store sign-in, then check your purchases again."),
                    _ when current.CanBuy => T("Microsoft Store에서 가격을 확인한 뒤 한 번만 결제할 수 있습니다.", "Review the price in Microsoft Store before making a one-time purchase."),
                    _ => ""
                };
                buy.IsVisible = current.CanBuy;
                if (current.CanBuy) buy.Content = L.PF("한 번 구매 · {0}", "One-time purchase · {0}", current.Price);
                details.IsVisible = details.Text?.Length > 0;
            } finally {
                busy = false;
                check.IsEnabled = buy.IsEnabled = true;
            }
        }
        return area;
    }
}
#endif
