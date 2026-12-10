using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>The box for a time in seconds, with [Reset] (the skips). Its setting says its name, range and first value.</summary>
public static class SettingCards {
    /// <summary>A number box for a time in seconds, with [Reset]. A comma is read as the point.</summary>
    internal static StackPanel DecimalBox(DecimalSetting setting) {
        var box = new TextBox { Classes = { "number" }, Width = 76, MaxLength = 7 };
        var reset = new Button { Classes = { "plain" } };
        var toggle = new ResetToggle<double>(setting.Default);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-2, 0, 6, 0) }.Text(SkipTexts.Seconds));
        row.Children.Add(reset);
        double Now() => AppState.Settings.Get(setting);
        string shown = "";
        void Put() { shown = DecimalSetting.Write(Now()); box.Text = shown; }
        void Show() {
            if (!box.IsFocused || box.Text == shown) Put();
            if (Now() != setting.Default) toggle.Changed();   // (another value was chosen: nothing to give back)
            reset.Content = (toggle.OffersUndo ? Texts.Undo : Texts.Reset).Now;
            reset.IsEnabled = toggle.OffersUndo || Now() != setting.Default;
        }
        void Set(double value, bool byHand) {
            if (byHand) toggle.Changed();
            AppState.Change(setting, value);
            Put();
            Show();
        }
        void Commit() {
            if (box.Text == shown) return;
            if (double.TryParse((box.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double typed)) Set(typed, true);
            else Put();
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down) { Commit(); Set(Now() + (e.Key == Key.Up ? setting.Step : -setting.Step), true); e.Handled = true; }
        };
        box.PointerWheelChanged += (_, e) => {
            if (!box.IsFocused) return;
            Commit();
            Set(Now() + (e.Delta.Y > 0 ? setting.Step : -setting.Step), true);
            e.Handled = true;
        };
        reset.Click += (_, _) => Set(toggle.Press(Now()), false);
        Follow(row, Show);
        Tx.Follow(reset, _ => Show());
        return row;
    }

    // Runs now and whenever a setting changes, for as long as the control lives.
    static void Follow(Control control, Action update) {
        update();
        AppState.Follow(control, update);
    }
}
