using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// Visual diagrams for the BitLocker guide chapter. Drawn with Avalonia controls so they match light/dark theme, UI
// scale, and Korean/English cleanly.
public sealed partial class OptionsWindow {
    static Control BitLockerCompareDiagram() {
        Control PanelBox(string badge, string title, string sub, bool locked) {
            var badgeText = new TextBlock {
                Text = badge, FontSize = 11.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
                Foreground = locked ? Brushes.White : null,
            };
            var badgePill = new Border {
                CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Left,
                Background = locked ? new SolidColorBrush(Color.Parse("#FF2B6CB0")) : new SolidColorBrush(Color.Parse("#22888888")),
                Child = badgeText,
            };
            var stack = new StackPanel {
                Spacing = 5,
                Children = {
                    badgePill,
                    new TextBlock { Text = TextRules.KeepWords(title), FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = TextRules.KeepWords(sub), FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                },
            };
            var box = new Border {
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10),
                Child = stack,
            };
            box[!Border.BackgroundProperty] = box.GetResourceObservable("Surface").ToBinding();
            box[!Border.BorderBrushProperty] = box.GetResourceObservable(locked ? "Accent" : "Line").ToBinding();
            return box;
        }

        var grid = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("*,10,*"),
            Margin = new Thickness(0, 6, 0, 2),
        };
        var left = PanelBox(
            T("안 잠근 하드", "Unlocked drive"),
            T("다른 PC에 꽂으면 사진·영상이 바로 열림", "Photos & videos open right away on another PC"),
            T("Windows 로그인 비밀번호는 하드를 빼 가는 것까지 막지 못해요.", "Your Windows sign-in password doesn't protect a drive plugged into another PC."),
            locked: false);
        var right = PanelBox(
            T("🔒 잠근 하드", "🔒 Locked drive"),
            T("암호 입력 창이 먼저 뜸", "Asks for the password first"),
            T("암호를 아는 사람만 열 수 있어요. 하드를 잃어버려도 파일 내용을 볼 수 없어요.", "Only someone with the password can open it—files stay unreadable even if the drive is lost."),
            locked: true);
        Avalonia.Controls.Grid.SetColumn(left, 0);
        Avalonia.Controls.Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    static Control BitLockerStepsDiagram() {
        // Left mockup: Windows BitLocker Control Panel with highlighted [BitLocker 켜기] button.
        var turnOnButton = new Border {
            CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.Parse("#FF2B6CB0")),
            Background = new SolidColorBrush(Color.Parse("#1F2B6CB0")),
            Padding = new Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock {
                Text = T("BitLocker 켜기", "Turn on BitLocker"),
                FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            },
        };
        var manageMock = new Border {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    new TextBlock { Text = T("Windows · BitLocker 드라이브 암호화", "Windows · BitLocker Drive Encryption"), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = T("외장하드 (예: E:)", "External drive (e.g. E:)"), FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    turnOnButton,
                    new TextBlock { Text = T("→ 암호 설정 → 복구 키 저장(2곳 이상)", "→ Set password → Save recovery key (2+ places)"), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        manageMock[!Border.BackgroundProperty] = manageMock.GetResourceObservable("Surface").ToBinding();
        manageMock[!Border.BorderBrushProperty] = manageMock.GetResourceObservable("Line").ToBinding();

        // Right mockup: Windows unlock dialog (clarifying passwords are entered only in Windows, never in Album Player).
        var fakeInput = new Border {
            CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4),
            Child = new TextBlock { Text = "••••••••  (" + T("Windows 창에서 입력", "Entered in Windows") + ")", FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
        };
        fakeInput[!Border.BorderBrushProperty] = fakeInput.GetResourceObservable("Line").ToBinding();
        var unlockMock = new Border {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10),
            Child = new StackPanel {
                Spacing = 6,
                Children = {
                    new TextBlock { Text = T("Windows · BitLocker 잠금 해제", "Windows · Unlock BitLocker drive"), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = T("🔒 잠긴 하드를 열 때", "🔒 When opening a locked drive"), FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    fakeInput,
                    new TextBlock { Text = T("Windows 창에서 잠금을 푼 뒤 F5를 누르면 보여요.", "Unlock in Windows, then press F5 here."), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        unlockMock[!Border.BackgroundProperty] = unlockMock.GetResourceObservable("Surface").ToBinding();
        unlockMock[!Border.BorderBrushProperty] = unlockMock.GetResourceObservable("Line").ToBinding();

        var grid = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("*,10,*"),
            Margin = new Thickness(0, 6, 0, 2),
        };
        Avalonia.Controls.Grid.SetColumn(manageMock, 0);
        Avalonia.Controls.Grid.SetColumn(unlockMock, 2);
        grid.Children.Add(manageMock);
        grid.Children.Add(unlockMock);
        return grid;
    }
}
