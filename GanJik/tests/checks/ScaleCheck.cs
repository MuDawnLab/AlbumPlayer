using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first, step 1, number 2: "text and button size" is a layout transform around each window. Pop-ups,
/// menus, lists and tooltips are drawn in roots of their own; the official switch Popup.InheritsTransform (set
/// for every Popup in App.axaml) is meant to hand them the scale of whatever opened them. This checks, in real
/// windows, that every kind gets the scale exactly once: not missing (1x) and not twice (scale squared), that
/// the pop-up opens where it should, that it is big enough for its last item to be pressed, and that the arrow
/// keys still move through it.
/// </summary>
public static class ScaleCheck {
    sealed class ProbeWindow : AppWindow {
        public readonly ComboBox Combo = new() { Width = 180, ItemsSource = new[] { "하나", "둘", "셋", "넷", "다섯" }, SelectedIndex = 0 };
        public readonly Button MenuTarget = new() { Content = "오른쪽 클릭 메뉴" };
        public readonly Button TipTarget = new() { Content = "풍선말" };
        public readonly Button FlyoutTarget = new() { Content = "펼침" };
        public readonly Button PopupTarget = new() { Content = "숫자 입력 펼침" };
        public readonly Menu Bar = new();
        public readonly TextBlock TipText = new() { Text = "풍선말 글자" };
        public readonly TextBox FlyoutBox = new() { Text = "123", Width = 90 };
        public readonly TextBox PopupBox = new() { Text = "45", Width = 90 };
        public readonly Popup Plain = new(), Low = new();
        public readonly Button LowTarget = new() { Content = "아래쪽 펼침" };
        public readonly ContextMenu Context = new();
        public readonly MenuItem ContextFirst = new() { Header = "첫 줄" }, ContextSub = new() { Header = "하위 메뉴" }, ContextSubFirst = new() { Header = "하위 첫 줄" },
            ContextSubLast = new() { Header = "하위 끝 줄" }, ContextLast = new() { Header = "끝 줄" };
        public readonly MenuItem BarTop = new() { Header = "메뉴" }, BarFirst = new() { Header = "메뉴 첫 줄" }, BarSub = new() { Header = "메뉴 하위" },
            BarSubFirst = new() { Header = "메뉴 하위 첫 줄" }, BarLast = new() { Header = "메뉴 끝 줄" };

        public ProbeWindow() {
            Title = "크기 배율 확인";
            ContextSub.ItemsSource = new[] { ContextSubFirst, ContextSubLast };
            Context.ItemsSource = new[] { ContextFirst, ContextSub, ContextLast };
            MenuTarget.ContextMenu = Context;
            ToolTip.SetTip(TipTarget, TipText);
            FlyoutTarget.Flyout = new Flyout { Content = new StackPanel { Children = { new TextBlock { Text = "펼침 안 글자" }, FlyoutBox } } };
            Plain.PlacementTarget = PopupTarget;
            Plain.Placement = PlacementMode.Bottom;
            Plain.Child = new Border { Padding = new Thickness(10), Background = Avalonia.Media.Brushes.White, Child = PopupBox };
            BarSub.ItemsSource = new[] { BarSubFirst };
            BarTop.ItemsSource = new[] { BarFirst, BarSub, BarLast };
            Bar.ItemsSource = new[] { BarTop };
            Low.PlacementTarget = LowTarget;
            Low.Placement = PlacementMode.Bottom;
            Low.Child = new Border { Padding = new Thickness(10), Background = Avalonia.Media.Brushes.White, Child = new TextBox { Text = "67", Width = 90 } };
            LowTarget.VerticalAlignment = VerticalAlignment.Bottom;
            LowTarget.HorizontalAlignment = HorizontalAlignment.Left;
            LowTarget.Margin = new Thickness(24, 0, 0, 6);
            Body = new Panel {
                Children = {
                    new StackPanel {
                        Margin = new Thickness(24), Spacing = 14, HorizontalAlignment = HorizontalAlignment.Left,
                        Children = { Bar, PopupTarget, Combo, MenuTarget, TipTarget, FlyoutTarget, Plain, Low },
                    },
                    LowTarget,
                },
            };
        }
    }

    public static async Task Run() {
        Say("== text and button size on pop-ups ==");
        foreach (int percent in new[] { 70, 100, 150, 200 }) {
            double s = percent / 100.0;
            AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.UiScale, percent));
            var window = new ProbeWindow();
            Place(window, 900, 620);
            window.Show();
            await Settle(window, 300);
            Say($"-- {percent}% --");
            Check(Math.Abs(window.ScaleNow - s) < 0.0001, $"the window's own scale is {s:F2}");
            Check(Near(Scale(window.Combo, window), s), $"in the window: {Scale(window.Combo, window):F3}");

            // A list that drops down.
            window.Combo.Focus();
            window.Combo.IsDropDownOpen = true;
            await Settle(window, 250);
            var firstItem = window.Combo.ContainerFromIndex(0) as Control;
            var lastItem = window.Combo.ContainerFromIndex(4) as Control;
            if (Check(firstItem != null && lastItem != null, "drop-down list: its rows exist")) {
                Measure("drop-down list", firstItem!, s);
                Placed("drop-down list", firstItem!, window.Combo, below: true, s);
                Pressable("drop-down list: last row", lastItem!);
                int selected = window.Combo.SelectedIndex;
                var focused = TopLevel.GetTopLevel(firstItem)?.FocusManager?.GetFocusedElement();
                Key(window, firstItem!, Avalonia.Input.Key.Down);
                await Settle(window, 120);
                var focusedAfter = TopLevel.GetTopLevel(firstItem)?.FocusManager?.GetFocusedElement();
                Check(window.Combo.SelectedIndex != selected || !ReferenceEquals(focused, focusedAfter),
                    $"drop-down list: the down key moves (selected {selected} -> {window.Combo.SelectedIndex})");
            }
            window.Combo.IsDropDownOpen = false;
            await Settle(window, 120);

            // A right-click menu and the menu that opens from one of its rows.
            window.Context.Open(window.MenuTarget);
            await Settle(window, 250);
            Measure("right-click menu", window.ContextFirst, s);
            Pressable("right-click menu: last row", window.ContextLast);
            window.ContextSub.Open();
            await Settle(window, 350);
            Measure("right-click menu: submenu", window.ContextSubFirst, s);
            Pressable("right-click menu: submenu last row", window.ContextSubLast);
            window.Context.Close();
            await Settle(window, 120);
            // The arrow keys in a scaled menu: down selects a row, down again the next one.
            window.Context.Open(window.MenuTarget);
            await Settle(window, 250);
            Key(window.Context, Avalonia.Input.Key.Down);
            await Settle(window, 100);
            var firstPick = Selected(window);
            Key(window.Context, Avalonia.Input.Key.Down);
            await Settle(window, 100);
            var secondPick = Selected(window);
            Check(firstPick != null && secondPick != null && !ReferenceEquals(firstPick, secondPick),
                $"right-click menu: the down key moves ({firstPick?.Header} -> {secondPick?.Header})");
            window.Context.Close();
            await Settle(window, 120);

            // The menu bar, its menu, and a menu inside that.
            window.BarTop.Open();
            await Settle(window, 250);
            Measure("menu", window.BarFirst, s);
            Placed("menu", window.BarFirst, window.BarTop, below: true, s);
            Pressable("menu: last row", window.BarLast);
            window.BarSub.Open();
            await Settle(window, 350);
            Measure("menu: submenu", window.BarSubFirst, s);
            window.Bar.Close();
            await Settle(window, 120);

            // A tooltip.
            ToolTip.SetIsOpen(window.TipTarget, true);
            await Settle(window, 250);
            Measure("tooltip", window.TipText, s);
            ToolTip.SetIsOpen(window.TipTarget, false);
            await Settle(window, 100);

            // A flyout with a box to type in.
            window.FlyoutTarget.Flyout!.ShowAt(window.FlyoutTarget);
            await Settle(window, 250);
            Measure("flyout", window.FlyoutBox, s);
            Pressable("flyout: the box", window.FlyoutBox);
            window.FlyoutTarget.Flyout.Hide();
            await Settle(window, 100);

            // A plain pop-up with a number box (what sits over the video for "where to cut").
            window.Plain.IsOpen = true;
            await Settle(window, 250);
            Measure("number pop-up", window.PopupBox, s);
            Placed("number pop-up", (Control)window.Plain.Child!, window.PopupTarget, below: true, s, centered: true);
            Pressable("number pop-up: the box", window.PopupBox);
            window.Plain.IsOpen = false;
            await Settle(window, 100);

            // The same pop-up with no room below it (its button sits on the window's bottom edge, which is at the
            // bottom of the screen): it must open above its button instead, still lined up with it.
            window.Low.IsOpen = true;
            await Settle(window, 250);
            var lowChild = (Control)window.Low.Child!;
            Measure("low pop-up", lowChild, s);
            var lowRoot = TopLevel.GetTopLevel(lowChild);
            if (lowRoot != null) {
                var top = lowRoot.PointToScreen(new Point(0, 0));
                var bottom = lowRoot.PointToScreen(new Point(0, lowRoot.ClientSize.Height));
                var target = window.LowTarget.PointToScreen(new Point(0, 0));
                var targetBottom = window.LowTarget.PointToScreen(new Point(0, window.LowTarget.Bounds.Height));
                var (_, work) = WindowTools.Screen(Handle(window));
                bool fitsBelow = targetBottom.Y + (bottom.Y - top.Y) <= work.Bottom;
                Check(bottom.Y <= work.Bottom + 1, $"low pop-up: stays on the screen (pop-up {top.Y}..{bottom.Y}, work area ends {work.Bottom})");
                Check(fitsBelow ? top.Y == targetBottom.Y : bottom.Y == target.Y,
                    fitsBelow ? "low pop-up: there was room, so it opened right below its button" : "low pop-up: no room below, so it opened right above its button");
            }
            window.Low.IsOpen = false;

            window.Close();
            await Task.Delay(80);
        }
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 0.01;

    // How much bigger one unit of this control is drawn in its root (window or pop-up), compared with a plain root.
    static double Scale(Visual inner, Visual? root = null) {
        root ??= TopLevel.GetTopLevel(inner);
        if (root == null) return 0;
        var matrix = inner.TransformToVisual(root);
        return matrix?.M11 ?? 0;
    }

    static void Measure(string kind, Control inner, double want) {
        var root = TopLevel.GetTopLevel(inner);
        if (!Check(root != null && inner.IsEffectivelyVisible, kind + ": it opened")) return;
        double got = Scale(inner, root);
        string verdict = Near(got, want) ? "once" : Near(got, 1) ? "MISSING" : Near(got, want * want) ? "TWICE" : "wrong";
        Check(Near(got, want), $"{kind}: scale {got:F3} (want {want:F2}: {verdict})");
        // The pop-up's own window is big enough for what it holds at that scale.
        nint handle = Handle(root!);
        if (handle != 0 && root is not Window) {
            var client = WindowTools.ClientRect(handle);
            var corner = inner.TranslatePoint(new Point(inner.Bounds.Width, inner.Bounds.Height), root!) ?? default;
            double render = root!.RenderScaling;
            Check(client.Width + 1 >= corner.X * render && client.Height + 1 >= corner.Y * render,
                $"{kind}: its window ({client.Width}x{client.Height} px) holds it (needs {corner.X * render:F0}x{corner.Y * render:F0} px)");
        }
    }

    // The pop-up starts at the left edge of what opened it, right below it (a few scaled pixels of frame allowed).
    static void Placed(string kind, Control inner, Control target, bool below, double s, bool centered = false) {
        var root = TopLevel.GetTopLevel(inner);
        if (root == null) return;
        var popup = root.PointToScreen(new Point(0, 0));
        var anchor = target.PointToScreen(new Point(0, below ? target.Bounds.Height : 0));
        double slack = 14 * s * root.RenderScaling;
        // How far off, in the units of a 100% screen at this text size (so the same number at every scale means
        // "the frame of the pop-up", and a number that grows with the scale would mean a real error).
        double unit = s * root.RenderScaling;
        if (centered) {
            // "Below" puts a pop-up under the middle of what opened it (lists and menus line up left edges instead).
            double popupMiddle = popup.X + root.ClientSize.Width * root.RenderScaling / 2;
            double targetMiddle = target.PointToScreen(new Point(target.Bounds.Width / 2, 0)).X;
            Check(Math.Abs(popupMiddle - targetMiddle) <= 1.5 * unit && Math.Abs(popup.Y - anchor.Y) <= 1.5 * unit,
                $"{kind}: opens under the middle of what opened it (off by {(popupMiddle - targetMiddle) / unit:F1},{(popup.Y - anchor.Y) / unit:F1} units)");
            return;
        }
        // The same number at every scale would be the pop-up's own frame; a number that grows with the scale would
        // be a real error. Lists and menus must be exactly on the spot.
        Check(Math.Abs(popup.X - anchor.X) <= 1.5 * unit && Math.Abs(popup.Y - anchor.Y) <= 1.5 * unit,
            $"{kind}: opens at what opened it (off by {(popup.X - anchor.X) / unit:F1},{(popup.Y - anchor.Y) / unit:F1} units; slack {slack:F0} px unused)");
    }

    // The middle of the control is really hit there: nothing clips it and nothing lies over it.
    static void Pressable(string what, Control control) {
        var root = TopLevel.GetTopLevel(control);
        if (root == null) { Fail(what + ": no root"); return; }
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root);
        var hit = middle == null ? null : root.InputHitTest(middle.Value) as Visual;
        bool inside = false;
        for (Visual? v = hit; v != null; v = v.GetVisualParent()) if (ReferenceEquals(v, control)) { inside = true; break; }
        bool within = middle != null && middle.Value.X >= 0 && middle.Value.Y >= 0 && middle.Value.X <= root.ClientSize.Width && middle.Value.Y <= root.ClientSize.Height;
        Check(inside && within, what + " can be pressed");
    }

    static void Key(TopLevel _, Control at, Key key) {
        var target = (TopLevel.GetTopLevel(at)?.FocusManager?.GetFocusedElement() as Interactive) ?? at;
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });
    }

    static void Key(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });

    static MenuItem? Selected(ProbeWindow window) =>
        new[] { window.ContextFirst, window.ContextSub, window.ContextLast }.FirstOrDefault(item => item.IsSelected);
}
