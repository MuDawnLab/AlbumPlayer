using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Making;

/// <summary>The small parts making a moving picture is put together from (the old app's UI.Btn, UI.Text,
/// Segment, MotionLook.Number, …), with the same sizes.</summary>
static class MakingParts {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    internal static Button Btn(LocalText? label, Action act, bool primary = false) {
        var button = new Button { Classes = { "plain" }, MinHeight = 27, MinWidth = 0, Padding = new Thickness(10, 1, 10, 2), FontSize = 12.5 };
        if (primary) button.Classes.Add("primary");
        if (label != null) button.Label(label);
        button.Click += (_, _) => act();
        return button;
    }

    internal static TextBlock Say(LocalText? text, double size, bool subtle = false, bool wrap = false) {
        var block = new TextBlock { FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        if (subtle) block.Classes.Add("subtle");
        if (wrap) block.TextWrapping = TextWrapping.Wrap;
        if (text != null) block.Text(text, keepWords: wrap);
        return block;
    }

    /// <summary>A tooltip, and the name screen readers say.</summary>
    internal static T Tip<T>(this T control, LocalText tip, LocalText? name = null) where T : Control =>
        Tx.Follow(control, c => { ToolTip.SetTip(c, TextRules.KeepWords(tip.Now)); AutomationProperties.SetName(c, (name ?? tip).Now); });

    internal static CheckBox Check(LocalText label, bool on, Action<bool> changed) {
        var box = new CheckBox { Classes = { "quiet" }, IsChecked = on, FontSize = 13, MinHeight = 26, MinWidth = 0, Padding = new Thickness(6, 0, 0, 0), Margin = new Thickness(0, 1, 12, 1), VerticalAlignment = VerticalAlignment.Center };
        Tx.Follow(box, b => b.Content = label.Now);
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    /// <summary>A row of choices that look like one control; the picked one is raised. <paramref name="columns"/>: so many to a row,
    /// all as wide as each other (where one row would be wider than the room: the four brightness types in the column at the right).</summary>
    internal static (Border Box, Button[] Buttons) Segment(LocalText[] labels, LocalText name, Action<int> picked, int columns = 0) {
        Panel row = columns > 0 ? new UniformGrid { Columns = columns } : new StackPanel { Orientation = Orientation.Horizontal };
        var made = new Button[labels.Length];
        for (int i = 0; i < labels.Length; i++) {
            int mine = i;
            made[i] = new Button { Classes = { "segment" } }.Label(labels[i]);
            if (columns > 0) { made[i].HorizontalAlignment = HorizontalAlignment.Stretch; made[i].HorizontalContentAlignment = HorizontalAlignment.Center; }
            made[i].Click += (_, _) => picked(mine);
            row.Children.Add(made[i]);
        }
        var box = new Border { Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        Paint(box, Border.BackgroundProperty, "Panel");
        Paint(box, Border.BorderBrushProperty, "Line");
        Tx.Follow(box, b => AutomationProperties.SetName(b, name.Now));
        return (box, made);
    }

    internal static void Show(Button[] buttons, int picked) { for (int i = 0; i < buttons.Length; i++) buttons[i].Classes.Set("chosen", i == picked); }

    /// <summary>A control's color follows the theme's, by name.</summary>
    internal static void Paint(Control control, AvaloniaProperty property, string key) => control[!property] = control.GetResourceObservable(key).ToBinding();

    /// <param name="nameInBox">Each choice is a name and what it is like after a middle dot (the file types: "WebP · …"): the closed box
    /// shows the name alone, the open list all of it (the box ended in … in the column).</param>
    internal static ComboBox Combo(LocalText[] options, LocalText name, Action<int> picked, bool nameInBox = false) {
        var combo = new ComboBox { Classes = { "quiet" }, MinHeight = 28, FontSize = 13, Padding = new Thickness(9, 2, 4, 3), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
        bool filling = false;
        Tx.Follow(combo, c => {
            filling = true;
            int at = c.SelectedIndex;
            // (A long name ends in … in the box when the column is narrow; the open list shows it whole.)
            c.ItemsSource = options.Select(o => o.Now).ToArray();
            c.SelectedIndex = at;
            filling = false;
            AutomationProperties.SetName(c, name.Now);
        });
        combo.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) => new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
        if (nameInBox) combo.SelectionBoxItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((text, _) => new TextBlock { Text = NameOf(text ?? ""), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
        combo.SelectionChanged += (_, _) => { if (!filling && combo.SelectedIndex >= 0) picked(combo.SelectedIndex); };
        return combo;
    }

    /// <summary>"WebP · smooth colors, small size · …": the name before the first middle dot, and what follows it ("" when nothing does).</summary>
    internal static string NameOf(string text) { int dot = text.IndexOf(" · ", StringComparison.Ordinal); return dot < 0 ? text : text[..dot]; }
    internal static string AboutOf(string text) { int dot = text.IndexOf(" · ", StringComparison.Ordinal); return dot < 0 ? "" : text[(dot + 3)..]; }

    /// <summary>Takes it out of whatever panel holds it.</summary>
    internal static void Detach(Control item) { if (item.Parent is Panel panel) panel.Children.Remove(item); else if (item.Parent is Decorator decorator) decorator.Child = null; }

    internal static double? Number(string? typed) {
        string t = (typed ?? "").Trim().TrimEnd('%').Trim();
        return (double.TryParse(t, NumberStyles.Float, L.Culture, out double v) || double.TryParse(t, NumberStyles.Float, Inv, out v)) && double.IsFinite(v) ? v : null;
    }

    /// <summary>Seconds, or "1:02.5": a minute and two and a half seconds.</summary>
    internal static double? Seconds(string? typed) {
        string t = (typed ?? "").Trim();
        double all = 0;
        foreach (string part in t.Split(':')) {
            if (Number(part) is not { } v) return null;
            all = all * 60 + v;
        }
        return t.Length == 0 ? null : all;
    }
}

/// <summary>[−] [number] [+] unit: a number can be typed or stepped. Applied with Enter, on leaving the box, or a step.
/// A typed number stays as typed; only [−] [+] (and the wheel while the box is being used) move by the step.</summary>
sealed class NumberBox : StackPanel {
    readonly TextBox box = new() { Classes = { "number" }, Width = 54, MinWidth = 0, MinHeight = 27, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 9, Margin = new Thickness(3, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly double least, most, step, grain;
    readonly string pattern;
    readonly Action<double> changed;
    readonly Action? emptied;
    string shown = "";

    public double Value { get; private set; }
    public TextBox Box => box;

    /// <param name="fine">The smallest typed step when it is finer than the [−] [+] step.</param>
    /// <param name="emptied">What an empty box means (null: the number from before comes back).</param>
    public NumberBox(double value, double least, double most, double step, LocalText? unit, LocalText name, Action<double> changed, double fine = 0, Action? emptied = null) {
        this.least = least; this.most = most; this.step = step; this.changed = changed; this.emptied = emptied;
        grain = fine > 0 ? fine : step < 1 ? 0.1 : 1;
        pattern = grain < 0.1 ? "0.0#" : grain < 1 ? step < 1 ? "0.0" : "0.#" : "0";
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        box.Tip(name);
        var less = MakingParts.Btn(null, () => Set(Math.Ceiling(Value / this.step - 1e-9) * this.step - this.step));
        var more = MakingParts.Btn(null, () => Set(Math.Floor(Value / this.step + 1e-9) * this.step + this.step));
        less.Content = "−"; more.Content = "+";
        foreach (var (b, sign) in new[] { (less, "−"), (more, "+") }) {
            b.MinWidth = 26;
            b.Padding = new Thickness(6, 0, 6, 1);
            Tx.Follow(b, x => AutomationProperties.SetName(x, name.Now + " " + sign));
        }
        Less = less; More = more;
        // (A commit by Enter hands the keyboard back, so the window's keys work again.)
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Apply(); e.Handled = true; Done?.Invoke(); }
            else if (e.Key == Key.Escape) { Put(Value); e.Handled = true; Done?.Invoke(); }
            else if (e.Key is Key.Up or Key.Down) { Apply(); Set((e.Key == Key.Up ? Math.Floor(Value / this.step + 1e-9) + 1 : Math.Ceiling(Value / this.step - 1e-9) - 1) * this.step); e.Handled = true; }
        };
        box.LostFocus += (_, _) => { if (box.Text != shown) Apply(); };
        box.PointerWheelChanged += (_, e) => {
            if (!box.IsFocused) return;
            Apply();
            Set((e.Delta.Y > 0 ? Math.Floor(Value / this.step + 1e-9) + 1 : Math.Ceiling(Value / this.step - 1e-9) - 1) * this.step);
            e.Handled = true;
        };
        Children.Add(less);
        Children.Add(box);
        Children.Add(more);
        if (unit != null) {
            var u = MakingParts.Say(unit, 12, subtle: true);
            u.Margin = new Thickness(4, 0, 0, 0);
            Children.Add(u);
        }
        Put(value);
    }

    /// <summary>Enter or Esc was pressed in the box.</summary>
    public event Action? Done;
    internal Button Less { get; }
    internal Button More { get; }

    void Apply() {
        if (box.Text == shown) return;
        if (emptied != null && string.IsNullOrWhiteSpace(box.Text)) { emptied(); Put(Value); return; }
        if (MakingParts.Number(box.Text) is { } v) Set(v); else Put(Value);
    }

    void Set(double v) {
        v = Math.Clamp(Math.Round(v / grain) * grain, least, most);
        bool differs = Math.Abs(v - Value) > 1e-9;
        Put(v);
        if (differs) changed(v);
    }

    /// <summary>Shows a number set from elsewhere.</summary>
    public void Put(double v) {
        Value = v;
        shown = v.ToString(Math.Abs(v - Math.Round(v, 1)) > 1e-9 ? "0.0##" : pattern, L.Culture);
        if (box.Text != shown) box.Text = shown;
    }
}

/// <summary>A row of color chips plus [Other color…] (the Windows color window, where numbers can be typed too).</summary>
sealed class ColorRow : WrapPanel {
    static readonly uint[] Chips = [0xFFFFFFFF, 0xFF000000, 0xFFFFE14D, 0xFFFF4D4D, 0xFFFF9F1C, 0xFF3DDC84, 0xFF4DB8FF, 0xFFFF7EB6];
    readonly List<(Border Chip, uint Color)> chips = new();
    readonly Border own;
    uint color;

    public ColorRow(LocalText name, Action<uint> pick, Func<uint, Task<uint?>> other) {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        foreach (uint one in Chips) {
            var chip = Round(one);
            chip.Focusable = true;
            chip.Cursor = new Cursor(StandardCursorType.Hand);
            string code = (one & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
            ToolTip.SetTip(chip, "#" + code);
            Tx.Follow(chip, c => AutomationProperties.SetName(c, name.Now + " " + code));
            chip.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) { Show(one); pick(one); e.Handled = true; } };
            chip.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Show(one); pick(one); e.Handled = true; } };
            chips.Add((chip, one));
            Children.Add(chip);
        }
        own = Round(0);
        own.IsVisible = false;
        Children.Add(own);
        var button = MakingParts.Btn(MovingTexts.OtherColor, async () => {
            try { if (await other(color) is { } chosen) { Show(chosen); pick(chosen); } } catch (Exception problem) { ErrorLog.Quiet(problem); }
        });
        button.MinHeight = 24;
        button.Margin = new Thickness(2, 0, 0, 0);
        Tx.Follow(button, b => AutomationProperties.SetName(b, name.Now + " · " + MovingTexts.OtherColor.Now));
        Children.Add(button);
    }

    static Border Round(uint color) => new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 2, 5, 2), BorderThickness = new Thickness(2), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center };

    public uint Color => color;
    internal IReadOnlyList<(Border Chip, uint Color)> ChipsForChecks => chips;

    public void Show(uint value) {
        color = value;
        bool listed = false;
        foreach (var (chip, one) in chips) {
            listed |= one == value;
            MakingParts.Paint(chip, Border.BorderBrushProperty, one == value ? "Accent" : "StrongLine");
        }
        own.IsVisible = !listed;
        own.Background = new SolidColorBrush(value);
        MakingParts.Paint(own, Border.BorderBrushProperty, "Accent");
        ToolTip.SetTip(own, "#" + (value & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture));
    }
}
