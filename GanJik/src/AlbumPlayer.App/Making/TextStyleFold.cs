using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Making;

/// <summary>[Add text ▾]: folded away until wanted. Holds all text controls: text input, position, size, quick looks,
/// font, letter/edge colors, edge thickness and band behind the text.</summary>
public sealed class TextStyleFold : StackPanel {
    // Open or closed is kept for the next time, also after the app is closed (closed at first).
    const string OpenKey = "gifTextOpen";
    static bool forgotForChecks;
    static bool lastOpen {
        get => !forgotForChecks && AppState.Settings.Ui(OpenKey) == "1";
        set { forgotForChecks = false; AppState.Remember(OpenKey, value ? "1" : null); }
    }

    readonly Button opener;
    readonly StackPanel body = new() { Margin = new Thickness(0, 6, 0, 4) };
    readonly WrapPanel looks = new() { Orientation = Orientation.Horizontal };
    readonly ComboBox fonts = new() { Classes = { "quiet" }, MinWidth = 180, MaxWidth = 320, MinHeight = 28, FontSize = 13, Padding = new Thickness(9, 2, 4, 3), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock fontNote = MakingParts.Say(null, 12, subtle: true, wrap: true);
    readonly ColorRow letters, edges, bands;
    readonly NumberBox edge, strength;
    readonly CheckBox band;
    readonly StackPanel bandRows = new();
    readonly Func<MovingOptions> read;
    readonly Action<Func<MovingOptions, MovingOptions>> change;
    IReadOnlyList<TextFont> listed = [];
    bool filling, loaded, asked;

    sealed class FontItem(TextFont? font, string words) { public TextFont? Font => font; public override string ToString() => words; }

    public TextStyleFold(Func<LocalText, Control, Control> field, Func<MovingOptions> read, Action<Func<MovingOptions, MovingOptions>> change, Control? textControls = null) {
        this.read = read;
        this.change = change;
        opener = MakingParts.Btn(null, Toggle).Tip(MovingTexts.AddTextTip, MovingTexts.AddText);
        opener.HorizontalAlignment = HorizontalAlignment.Left;
        opener.Margin = new Thickness(0, 2);
        Children.Add(opener);
        Children.Add(body);

        if (textControls != null) body.Children.Add(textControls);

        looks.Children.Add(Look(MovingTexts.QuickWhite, 0xFFFFFFFF, false));
        looks.Children.Add(Look(MovingTexts.QuickYellow, 0xFFFFE14D, false));
        looks.Children.Add(Look(MovingTexts.QuickBand, 0xFFFFFFFF, true));
        body.Children.Add(field(MovingTexts.Quick, looks));

        fonts.SelectionChanged += (_, _) => {
            if (filling || fonts.SelectedItem is not FontItem { Font: { } font }) return;
            change(o => o with { Font = font.Id });
            ShowFontNote();
        };
        fonts.DropDownOpened += (_, _) => LoadInstalled();
        Tx.Follow(fonts, f => { AutomationProperties.SetName(f, MovingTexts.Font.Now); FillFonts(); });
        fontNote.MaxWidth = 320;
        fontNote.HorizontalAlignment = HorizontalAlignment.Left;
        fontNote.Margin = new Thickness(1, 2, 0, 4);
        body.Children.Add(field(MovingTexts.Font, new StackPanel { Children = { fonts, fontNote } }));

        letters = new ColorRow(MovingTexts.TextColor, c => change(o => o with { TextColor = c }), PickColor);
        body.Children.Add(field(MovingTexts.TextColor, letters));
        edges = new ColorRow(MovingTexts.EdgeColor, c => change(o => o with { EdgeColor = c }), PickColor);
        body.Children.Add(field(MovingTexts.EdgeColor, edges));
        edge = new NumberBox(read().Edge, 0, 40, 1, MovingTexts.EdgeUnit, MovingTexts.Edge, v => change(o => o with { Edge = v }));
        body.Children.Add(field(MovingTexts.Edge, edge));

        band = MakingParts.Check(MovingTexts.BandOn, read().Band, on => { if (filling) return; bandRows.IsVisible = on; if (on) Layouts.Renew(bandRows); change(o => o with { Band = on }); });
        body.Children.Add(field(MovingTexts.Band, band));
        bands = new ColorRow(MovingTexts.BandColor, c => change(o => o with { BandColor = c }), PickColor);
        bandRows.Children.Add(field(MovingTexts.BandColor, bands));
        strength = new NumberBox(read().BandStrength, 5, 100, 5, MovingTexts.BandUnit, MovingTexts.BandStrength, v => change(o => o with { BandStrength = v }));
        bandRows.Children.Add(field(MovingTexts.BandStrength, strength));
        body.Children.Add(bandRows);
        var note = MakingParts.Say(MovingTexts.BandNote, 12, subtle: true, wrap: true);
        note.MaxWidth = 420;
        note.HorizontalAlignment = HorizontalAlignment.Left;
        note.Margin = new Thickness(0, 2, 0, 4);
        body.Children.Add(note);

        body.IsVisible = lastOpen || !string.IsNullOrWhiteSpace(read().Text);
        Tx.Follow(opener, _ => ShowOpener());
        AttachedToVisualTree += (_, _) => { if (body.IsVisible) LoadInstalled(); };
        Show();
    }

    public bool IsOpen => body.IsVisible;

    public void SetOpen(bool open) {
        if (body.IsVisible == open) return;
        lastOpen = open;
        body.IsVisible = open;
        if (open) { Layouts.Renew(body); LoadInstalled(); }
        ShowOpener();
    }

    /// <summary>Enter or Esc in one of the number boxes.</summary>
    public event Action? Done { add { edge.Done += value; strength.Done += value; } remove { edge.Done -= value; strength.Done -= value; } }

    void Toggle() => SetOpen(!body.IsVisible);

    void ShowOpener() {
        string label = MovingTexts.AddText.Now;
        if (!body.IsVisible) {
            string trimmed = (read().Text ?? "").Trim().Replace("\r", "").Replace("\n", " ");
            if (trimmed.Length > 0) label += " (" + (trimmed.Length > 10 ? trimmed[..10] + "…" : trimmed) + ")";
        }
        opener.Content = label + (body.IsVisible ? "  ▴" : "  ▾");
    }

    static readonly LocalText SampleGlyph = new("가", "Aa");

    // One click sets the colors, the edge and the band together.
    Button Look(LocalText label, uint text, bool withBand) {
        var glyph = new TextBlock { FontWeight = FontWeight.Bold, FontSize = 12, Foreground = new SolidColorBrush(text), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Tx.Follow(glyph, g => g.Text = SampleGlyph.Now);
        var sample = new Border {
            Width = 26, Height = 18, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(0xFF6B7684),
            Background = new SolidColorBrush(withBand ? 0xFF202020 : 0xFF8A9099),
            Child = glyph,
        };
        var button = MakingParts.Btn(null, () => {
            change(o => o with { TextColor = text, EdgeColor = 0xFF000000, Edge = 8, Band = withBand, BandColor = 0xFF000000, BandStrength = 60 });
            Show();
        });
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { sample, MakingParts.Say(label, 12.5) } };
        button.Padding = new Thickness(6, 1, 8, 1);
        button.Margin = new Thickness(0, 0, 6, 4);
        Tx.Follow(button, b => AutomationProperties.SetName(b, label.Now));
        return button;
    }

    // ----- the fonts -----

    // Ours first; the installed ones join the list once read (the first time the list or the fold opens).
    void FillFonts() {
        filling = true;
        string id = read().Font;
        var items = new List<object>(TextFonts.Ours().Select(f => new FontItem(f, f.Name)));
        if (!loaded) {
            // (A font of this computer picked earlier, before the list is read.)
            if (TextFonts.IsInstalled(id)) items.Add(new FontItem(new TextFont(id, TextFonts.NameOf(id), true, false), TextFonts.NameOf(id)));
            items.Add(new ComboBoxItem { Content = MovingTexts.FontLoad.Now, IsEnabled = false });
        } else {
            var line = new Border { Height = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
            MakingParts.Paint(line, BackgroundProperty, "Line");
            items.Add(new ComboBoxItem { Content = line, IsEnabled = false, MinHeight = 0, Padding = new Thickness(8, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch });
            items.AddRange(listed.Select(f => new FontItem(f, f.Korean ? f.Name : MovingTexts.FontNotKorean.Format(f.Name))));
        }
        fonts.ItemsSource = items;
        fonts.SelectedItem = items.FirstOrDefault(i => (i as FontItem)?.Font?.Id == id) ?? items[0];
        filling = false;
        ShowFontNote();
    }

    async void LoadInstalled() {
        if (asked) return;
        asked = true;
        try { listed = await TextFonts.Installed(); } catch (Exception problem) { ErrorLog.Quiet(problem); return; }
        loaded = true;
        bool open = fonts.IsDropDownOpen;
        FillFonts();
        if (open) fonts.IsDropDownOpen = true;
    }

    void ShowFontNote() {
        var font = (fonts.SelectedItem as FontItem)?.Font;
        var note = font == null || font.Ours ? null : !font.Korean ? MovingTexts.FontNoKorean : MovingTexts.FontOwn;
        fontNote.IsVisible = note != null;
        fontNote.Text = note == null ? "" : TextRules.KeepWords(note.Now);
    }

    // The Windows color window, on a thread of its own (the screen thread waits for nothing).
    async Task<uint?> PickColor(uint now) {
        nint owner = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle ?? 0;
        if (PickForChecks is { } play) return play(now);
        return await StaWorker.Run(() => ColorWindow.Ask(now, owner), "GanJik color");
    }

    internal Func<uint, uint?>? PickForChecks { get; set; }

    /// <summary>Puts what is chosen on the controls.</summary>
    public void Show() {
        filling = true;
        var o = read();
        letters.Show(o.TextColor);
        edges.Show(o.EdgeColor);
        bands.Show(o.BandColor);
        edge.Put(o.Edge);
        strength.Put(o.BandStrength);
        band.IsChecked = o.Band;
        if (bandRows.IsVisible != o.Band) { bandRows.IsVisible = o.Band; if (o.Band) Layouts.Renew(bandRows); }
        ShowOpener();
        filling = false;
    }

    internal Button OpenerForChecks => opener;
    internal ComboBox FontsForChecks => fonts;
    internal string FontNoteForChecks => fontNote.IsVisible ? (fontNote.Text ?? "").Replace("⁠", "") : "";
    internal (ColorRow Letters, ColorRow Edges, ColorRow Bands) ColorsForChecks => (letters, edges, bands);
    internal (NumberBox Edge, NumberBox Strength, CheckBox Band, StackPanel Rows) BandForChecks => (edge, strength, band, bandRows);
    internal IReadOnlyList<Button> LooksForChecks => looks.Children.OfType<Button>().ToArray();
    internal static void ForgetForChecks() => forgotForChecks = true;
}
