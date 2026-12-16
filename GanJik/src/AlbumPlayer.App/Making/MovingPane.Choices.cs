using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Making;

// Every choice: each is one row of its own (its name, then its control) in the column beside the preview, and all of them
// show at once.
public sealed partial class MovingPane {
    static readonly int[] Rates = [10, 12, 15, 20, 24, 30], Sides = [480, 640, 720, 960, 1280], Qualities = [MovingOptions.High, MovingOptions.Normal, MovingOptions.Low];
    static readonly string[] Formats = [AppSettings.MovingGif, AppSettings.MovingWebp, AppSettings.MovingMp4];
    static readonly LocalText[] FormatWords = [MovingTexts.FileGif, MovingTexts.FileWebp, MovingTexts.FileMp4];
    static readonly MovingPlay[] Plays = [MovingPlay.Forward, MovingPlay.ThereAndBack, MovingPlay.Backward];

    // A button that goes on while it is held.
    sealed class HoldButton : RepeatButton { protected override Type StyleKeyOverride => typeof(Button); }

    // A number that can be typed or picked from a list, or be as the original's.
    sealed class OutputNumber {
        public required TextBox Box;
        public required Button Presets, Settings;
        public required TextBlock Note, OriginalLabel;
        public string Shown = "", LimitNote = "";
    }

    readonly List<(TextBlock Name, LocalText? Text)> names = new();
    readonly List<(Control Control, double Left)> unders = new();
    Control speedField = null!, loopField = null!, rateField = null!, sideField = null!, qualityField = null!, formatField = null!, cropField = null!, flipField = null!, playsField = null!, playsRow = null!, textField = null!, styleField = null!, targetField = null!, advancedField = null!;
    Button advancedOpener = null!;
    StackPanel advancedBody = null!;
    bool advancedOpen;
    TextBlock blendNote = null!;
    readonly TextBlock speedText = MakingParts.Say(null, 14);
    Button speedReset = null!, doubleSpeed = null!;
    readonly TextBlock speedResetWords = KeyWords.Make(), doubleWords = KeyWords.Make();
    HoldButton slower = null!, faster = null!;
    readonly ResetToggle<double> speedToggle = new(1);
    Button[] loopChoices = [];
    OutputNumber rate = null!, side = null!;
    ComboBox quality = null!, format = null!;
    NumberBox qualityNumber = null!, plays = null!, hold = null!, blend = null!, limit = null!, textX = null!, textY = null!, textSize = null!;
    CheckBox sound = null!, blendOn = null!, limitOn = null!, flipX = null!, flipY = null!;
    // The MP4's sound evened out and its noise lowered: the settings' own switches for every new video ('Saving new files').
    CheckBox soundEven = null!, soundQuiet = null!;
    WrapPanel soundFix = null!;
    readonly TextBlock soundNote = MakingParts.Say(null, 12, subtle: true, wrap: true), sideNote = MakingParts.Say(null, 12, subtle: true, wrap: true), limitNote = MakingParts.Say(null, 12, subtle: true, wrap: true),
        formatNote = MakingParts.Say(null, 12, subtle: true, wrap: true);
    readonly TextBox text = new() { Classes = { "number" }, HorizontalContentAlignment = HorizontalAlignment.Left, AcceptsReturn = true, MaxLength = 200, MinWidth = 150, MinHeight = 28, MaxHeight = 84, FontSize = 12.5, Padding = new Thickness(7, 4), CornerRadius = new CornerRadius(8), TextWrapping = TextWrapping.Wrap };
    AdjustFold adjust = null!;
    TextStyleFold style = null!;
    Button explain = null!;
    readonly TextBlock queueNote = MakingParts.Say(null, 12, subtle: true, wrap: true);
    Border queueBox = null!;
    double blendSeconds = MovingOptions.FirstBlend, limitKept = 20;
    TextBlock sideName = null!;
    bool filling;

    // "Speed  [Z Reset] [X −] 1× …": the name and its control on one row. Where the room is too narrow for both, the
    // control goes under its name.
    Control Field(LocalText label, Control control) {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        var name = MakingParts.Say(label, 13);
        name.Margin = new Thickness(0, 3);
        names.Add((name, label));
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        row.Children.Add(control);
        return row;
    }

    // "File type  [WebP · … ▾]": the box takes the rest of the row.
    Control Wide(LocalText label, Control control) {
        var row = new DockPanel();
        var name = MakingParts.Say(label, 13);
        names.Add((name, label));
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        row.Children.Add(control);
        return row;
    }

    void BuildChoices() {
        speedField = Field(MovingTexts.Speed, SpeedControl());
        var (loopBox, loopButtons) = MakingParts.Segment([MovingTexts.Forward, MovingTexts.ThereAndBack, MovingTexts.Backward], MovingTexts.How, i => Change(o => o with { Play = Plays[i] }));
        loopChoices = loopButtons;

        // Smooth loop: on or off, and how many seconds the end fades into the start.
        blendSeconds = options.Blend >= 0.01 ? options.Blend : MovingOptions.FirstBlend;
        blendOn = MakingParts.Check(MovingTexts.BlendOn, options.Blend >= 0.01, on => { if (!filling) Change(o => o with { Blend = on ? blendSeconds : 0 }); }).Tip(MovingTexts.BlendTip, MovingTexts.BlendOn);
        blend = Number(blendSeconds, 0.01, 30, 0.1, MovingTexts.Second, MovingTexts.BlendSeconds, v => { blendSeconds = v; if (blendOn.IsChecked == true) Change(o => o with { Blend = v }); }, fine: 0.01);
        blendNote = MakingParts.Say(MovingTexts.BlendNote, 12, subtle: true, wrap: true);
        blendNote.Margin = new Thickness(0, 0, 0, 4);
        var blendRow = new WrapPanel { Orientation = Orientation.Horizontal, Children = { blendOn, blend } };
        loopField = new StackPanel { Children = { Field(MovingTexts.How, loopBox), Field(MovingTexts.Blend, new StackPanel { Children = { blendRow, blendNote } }) } };

        (rateField, rate, _) = NumberField(MovingTexts.Rate, true);
        (sideField, side, sideName) = NumberField(MovingTexts.Height, false);
        sideNote.Margin = new Thickness(1, 0, 0, 6);
        sideNote.IsVisible = false;
        ((Panel)sideField).Children.Add(sideNote);
        unders.Add((sideNote, 1));

        quality = MakingParts.Combo([MovingTexts.QualityHigh, MovingTexts.QualityNormal, MovingTexts.QualityLow], MovingTexts.Quality, i => { if (!filling) Change(o => o with { Quality = Qualities[i] }); });
        // Quality as a number under the three: they fill it in, typing makes it your own.
        qualityNumber = Number(options.Quality, 1, 100, 5, null, MovingTexts.QualityNumber, v => Change(o => o with { Quality = (int)v }));
        qualityNumber.Margin = new Thickness(0, 4, 0, 6);
        unders.Add((qualityNumber, 0));
        qualityField = new StackPanel { Children = { Wide(MovingTexts.Quality, quality), qualityNumber } };

        format = MakingParts.Combo(FormatWords, MovingTexts.File, i => { if (!filling) Change(o => o with { Format = Formats[i] }); }, nameInBox: true);
        // The box says the type's name; what it is like is under it, whole.
        formatNote.Margin = new Thickness(1, 3, 0, 6);
        unders.Add((formatNote, 1));
        Tx.Follow(formatNote, _ => ShowFormatNote());
        // Sound: only an MP4 can carry it, only a video has it, and only plain forward play keeps it in step.
        sound = MakingParts.Check(MovingTexts.Sound, options.Sound, on => { if (!filling) Change(o => o with { Sound = on }); });
        sound.Margin = new Thickness(1, 2, 0, 2);
        soundNote.Margin = new Thickness(1, 0, 0, 6);
        soundEven = MakingParts.Check(EditTexts.SoundEven, AppState.Settings.Get(AppSettings.NewSoundEven), on => { if (!filling) AppState.Change(AppSettings.NewSoundEven, on ? "1" : "0"); });
        soundQuiet = MakingParts.Check(EditTexts.SoundQuiet, AppState.Settings.Get(AppSettings.NewSoundQuiet), on => { if (!filling) AppState.Change(AppSettings.NewSoundQuiet, on ? "1" : "0"); });
        soundEven.Tip(EditTexts.SoundEvenTip, EditTexts.SoundEven);
        soundQuiet.Tip(EditTexts.SoundQuietTip, EditTexts.SoundQuiet);
        soundFix = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(1, 0, 0, 2), Children = { soundEven, soundQuiet } };
        unders.Add((sound, 1));
        unders.Add((soundFix, 1));
        unders.Add((soundNote, 1));
        formatField = new StackPanel { Children = { Wide(MovingTexts.File, format), formatNote, sound, soundFix, soundNote } };

        // A size to stay under: made smaller by itself until it fits. Without one typed here, the options' is used.
        limitKept = options.LimitMb > 0 ? options.LimitMb : 20;
        limitOn = MakingParts.Check(MovingTexts.LimitOn, options.LimitMb > 0, on => { if (!filling) SetLimit(on ? limitKept : 0); });
        limit = Number(limitKept, 0.1, 4000, 0.5, new LocalText("MB", "MB"), MovingTexts.LimitBox, SetLimit, fine: 0.01, emptied: LimitFromOptions);
        limitNote.Margin = new Thickness(0, 0, 0, 4);
        unders.Add((limitNote, 0));
        targetField = new StackPanel { Children = { Field(MovingTexts.Limit, new WrapPanel { Orientation = Orientation.Horizontal, Children = { limitOn, limit } }), limitNote } };

        // Flip: left-right, up-down.
        flipX = MakingParts.Check(MovingTexts.FlipX, options.FlipX, on => { if (!filling) { Change(o => o with { FlipX = on }); UpdateLook(); } });
        flipY = MakingParts.Check(MovingTexts.FlipY, options.FlipY, on => { if (!filling) { Change(o => o with { FlipY = on }); UpdateLook(); } });
        flipField = Field(MovingTexts.Flip, new WrapPanel { Orientation = Orientation.Horizontal, Children = { flipX, flipY } });

        var cropButton = MakingParts.Btn(MovingTexts.Crop, EditCrop).Tip(MovingTexts.CropTip, MovingTexts.Crop);
        cropButton.HorizontalAlignment = HorizontalAlignment.Left;
        cropButton.Margin = new Thickness(0, 4);
        cropField = cropButton;
        CropButton = cropButton;

        // The ends can be put at the scene the preview shows (they stand beside the two times).
        StartHereButton = MakingParts.Btn(MovingTexts.StartHere, () => EndHere(StripModel.StartHandle)).Tip(MovingTexts.StartHereTip, MovingTexts.StartHere);
        EndHereButton = MakingParts.Btn(MovingTexts.EndHere, () => EndHere(StripModel.EndHandle)).Tip(MovingTexts.EndHereTip, MovingTexts.EndHere);
        foreach (var button in new[] { StartHereButton, EndHereButton }) button.VerticalAlignment = VerticalAlignment.Center;

        // How many times it plays (0: forever) and a pause on the last picture.
        plays = Number(options.Plays, 0, 10000, 1, MovingTexts.PlaysUnit, MovingTexts.PlaysBox, v => Change(o => o with { Plays = (int)v }));
        hold = Number(options.Hold, 0, 30, 0.5, MovingTexts.Second, MovingTexts.HoldBox, v => Change(o => o with { Hold = v }));
        playsRow = Field(MovingTexts.Plays, plays);
        playsField = new StackPanel { Children = { playsRow, Field(MovingTexts.Hold, hold) } };

        // Advanced options fold: collapsed by default unless a non-default value is already set.
        advancedOpen = HasAdvancedOptions();
        advancedOpener = MakingParts.Btn(null, ToggleAdvanced).Tip(MovingTexts.AdvancedOptionsTip, MovingTexts.AdvancedOptions);
        advancedOpener.HorizontalAlignment = HorizontalAlignment.Left;
        advancedOpener.Margin = new Thickness(0, 2);
        advancedBody = new StackPanel { Margin = new Thickness(0, 6, 0, 4), IsVisible = advancedOpen };
        foreach (var adv in new Control[] { flipField, targetField, loopField, playsField }) {
            adv.Margin = new Thickness(0, 0, 0, 6);
            advancedBody.Children.Add(adv);
        }
        advancedField = new StackPanel { Children = { advancedOpener, advancedBody } };
        Tx.Follow(advancedOpener, _ => ShowAdvancedOpener());

        // The text: what it says, where it goes and how big.
        text.Tip(MovingTexts.TextTip, MovingTexts.TextBox);
        Tx.Follow(text, b => b.PlaceholderText = L.P("움짤 위에 넣을 글자를 적어 주세요 (비워 두면 글자 없음)", "Type text to place on the GIF (leave blank for none)"));
        text.TextChanged += (_, _) => { if (!filling) { Change(o => o with { Text = text.Text ?? "" }); UpdateLook(); } };
        text.KeyDown += (_, e) => { if (e.Key == Key.Escape) { TakeKeys(); e.Handled = true; } };
        textX = Number(Math.Round(options.TextX * 1000) / 10, 0, 100, 5, MovingTexts.TextXUnit, MovingTexts.TextXBox, v => { Change(o => o with { TextX = v / 100 }); UpdateLook(); }, fine: 0.1);
        textY = Number(Math.Round(options.TextY * 1000) / 10, 0, 100, 5, MovingTexts.TextYUnit, MovingTexts.TextYBox, v => { Change(o => o with { TextY = v / 100 }); UpdateLook(); }, fine: 0.1);
        textSize = Number(options.TextSize, 1, 60, 1, new LocalText("%", "%"), MovingTexts.TextSizeBox, v => { Change(o => o with { TextSize = v }); UpdateLook(); }, fine: 0.1);
        var dragNote = MakingParts.Say(MovingTexts.TextDrag, 12, subtle: true, wrap: true);
        dragNote.Margin = new Thickness(0, 0, 0, 6);
        textField = new StackPanel { Children = {
            Field(MovingTexts.Text, text), Field(MovingTexts.TextPlace, new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 3, Children = { textX, textY } }), dragNote, Field(MovingTexts.TextSize, textSize),
        } };

        adjust = new AdjustFold(start.Adjust, start.Spots, SceneForAuto) { Margin = new Thickness(0, 0, 0, 6) };
        // The spots are drawn over the preview. (The strip's small pictures are without them.)
        stage.Spots.Use(adjust.Spots, SpotsOn);
        adjust.SpotsChanged += () => { stage.Spots.InvalidateVisual(); SyncLive(); Changed(); };
        bool drew = false;
        adjust.SpotsSeen += () => { stage.Spots.InvalidateVisual(); if (drew != adjust.Spots.Editing) { drew = !drew; Fit(); SetStatus(); } };
        stage.Spots.Changed += () => adjust.SpotsMoved(true);
        stage.Spots.Chose += () => adjust.SpotsMoved(false);
        stage.Spots.Full += () => Shell?.Notices.Show(new Notice(ViewerTexts.SpotsFull.Format(AdjustSpot.Most)) { Seconds = 3 });
        adjust.Changed += () => { strip.Look = adjust.Values; strip.Renew(keep: true); SyncLive(); Changed(); };
        adjust.OpenChanged += () => Fit();
        // All text controls (input, position, size, style) are folded together under [Add text].
        style = new TextStyleFold(Field, () => options, change => { Change(change); UpdateLook(); }, textField) { Margin = new Thickness(0, 0, 0, 6) };
        style.Done += TakeKeys;
        styleField = style;

        // One-line queue guidance reflecting AppSettings.MakeWhen, with quick links to the queue and setting.
        var openQueueBtn = MakingParts.Btn(MovingTexts.OpenQueue, () => QueueWindow.Show(catalog, Shell, true));
        var changeWhenBtn = MakingParts.Btn(MovingTexts.ChangeQueueSetting, () => OptionsWindow.Open(Shell, "queue.make", AppSettings.MakeWhen.Key));
        foreach (var b in new[] { openQueueBtn, changeWhenBtn }) { b.FontSize = 12; b.MinHeight = 25; b.Padding = new Thickness(8, 1); }
        var queueLinks = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(0, 6, 0, 0), Children = { openQueueBtn, changeWhenBtn } };
        queueBox = new Border {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8),
            Child = new StackPanel { Children = { queueNote, queueLinks } },
        };
        MakingParts.Paint(queueBox, Border.BackgroundProperty, "Panel");
        MakingParts.Paint(queueBox, Border.BorderBrushProperty, "Line");

        // What these mean, in plain words, and the place to choose what they start as.
        explain = MakingParts.Btn(MovingTexts.Explain, () => OptionsWindow.Open(Shell, "gif"));
        explain.HorizontalAlignment = HorizontalAlignment.Left;
    }

    void UpdateQueueNote() {
        queueNote.Text = TextRules.KeepWords(QueueHintNow());
    }

    internal Button CropButton { get; private set; } = null!;
    internal Button StartHereButton { get; private set; } = null!;
    internal Button EndHereButton { get; private set; } = null!;

    NumberBox Number(double value, double least, double most, double step, LocalText? unit, LocalText name, Action<double> changed, double fine = 0, Action? emptied = null) {
        var box = new NumberBox(value, least, most, step, unit, name, changed, fine, emptied);
        box.Done += TakeKeys;
        return box;
    }

    // ----- speed -----

    // [Z Reset] [X −] 1.2× [C +] [V 2×]. One press is 0.1; a held button keeps going, like a held key. V goes straight to
    // 2×, and from 2× back to 1×.
    Control SpeedControl() {
        // Wraps in a narrow side column instead of running past its edge, where nothing scrolls sideways.
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        T Key<T>(T button) where T : Button {
            button.Classes.Add("plain");
            button.MinHeight = 30;
            button.MinWidth = 0;
            button.Padding = new Thickness(8, 1, 8, 2);
            button.FontSize = 12.5;
            button.Focusable = false;
            button.VerticalAlignment = VerticalAlignment.Center;
            return button;
        }
        speedReset = Key(new Button { Content = speedResetWords });
        speedReset.Click += (_, _) => PressSpeedReset();
        slower = Key(new HoldButton { Content = KeyWords.Make("−"), Delay = 420, Interval = 90, Margin = new Thickness(4, 0, 0, 0) }).Tip(MovingTexts.Slower);
        slower.Click += (_, _) => StepSpeed(-1);
        faster = Key(new HoldButton { Content = KeyWords.Make("+"), Delay = 420, Interval = 90 }).Tip(MovingTexts.Faster);
        faster.Click += (_, _) => StepSpeed(1);
        doubleSpeed = Key(new Button { Margin = new Thickness(4, 0, 0, 0), Content = doubleWords }).Tip(MovingTexts.TwoTip);
        doubleSpeed.Click += (_, _) => ToggleDouble();
        speedText.FontWeight = FontWeight.SemiBold;
        speedText.TextAlignment = TextAlignment.Center;
        speedText.Width = 50;
        foreach (var part in new Control[] { speedReset, slower, speedText, faster, doubleSpeed }) row.Children.Add(part);
        return row;
    }

    void ShowSpeed() {
        speedText.Text = MovingTexts.SpeedTimes.Format(options.Speed.ToString("0.##", L.Culture));
        var keys = AppState.Settings.ViewerKeys();
        KeyWords.Write(speedResetWords, (speedToggle.OffersUndo ? MovingTexts.UndoReset : MovingTexts.Reset).Now, KeyNames.Assigned(keys, "speedReset"));
        KeyWords.Write((TextBlock)slower.Content!, "−", KeyNames.Assigned(keys, "slower"));
        KeyWords.Write((TextBlock)faster.Content!, "+", KeyNames.Assigned(keys, "faster"));
        ToolTip.SetTip(slower, MovingTexts.Slower.Now + KeyNames.InTip(keys, "slower"));
        ToolTip.SetTip(faster, MovingTexts.Faster.Now + KeyNames.InTip(keys, "faster"));
        ToolTip.SetTip(doubleSpeed, MovingTexts.TwoTip.Now + KeyNames.InTip(keys, "double"));
        ToolTip.SetTip(speedReset, TextRules.KeepWords((speedToggle.OffersUndo ? MovingTexts.UndoResetTip : MovingTexts.SpeedOriginal).Now + KeyNames.InTip(keys, "speedReset")));
        AutomationProperties.SetName(speedReset, (speedToggle.OffersUndo ? MovingTexts.UndoReset : MovingTexts.SpeedOriginal).Now);
        bool two = Math.Abs(options.Speed - 2) < 0.0001;
        KeyWords.Write(doubleWords, MovingTexts.Two.Now, KeyNames.Assigned(keys, "double"));
        doubleSpeed.FontWeight = two ? FontWeight.Bold : FontWeight.Normal;
        doubleSpeed.Classes.Set("lined", two);
    }

    void SetSpeed(double value, bool byHand = true) {
        value = Math.Clamp(Math.Round(value, 2), 0.2, 4);
        if (Math.Abs(value - options.Speed) < 0.0001) return;
        if (byHand) speedToggle.Changed();
        Change(o => o with { Speed = value });
    }

    // Z / [Reset] goes to 1×; pressed again right away, back to the speed from before.
    void PressSpeedReset() { SetSpeed(speedToggle.Press(options.Speed), byHand: false); ShowSpeed(); }
    void ToggleDouble() => SetSpeed(Math.Abs(options.Speed - 2) < 0.0001 ? 1 : 2);

    // The next step on the 0.1 grid, so 0.75× goes to 0.8× or 0.7×.
    void StepSpeed(int direction) {
        double at = options.Speed / 0.1;
        SetSpeed((direction > 0 ? Math.Floor(at + 1e-6) + 1 : Math.Ceiling(at - 1e-6) - 1) * 0.1);
    }

    // ----- smoothness and size -----

    (Control Field, OutputNumber Number, TextBlock Name) NumberField(LocalText label, bool isRate) {
        var box = new TextBox { Classes = { "number" }, Width = 64, MinWidth = 0, MinHeight = 27, Padding = new Thickness(4, 2), FontSize = 12.5, MaxLength = 15, HorizontalContentAlignment = HorizontalAlignment.Center };
        Tx.Follow(box, b => AutomationProperties.SetName(b, label.Now));
        OutputNumber number = null!;
        var presets = MakingParts.Btn(null, () => ShowPresets(number, isRate));
        presets.Content = "▾";
        presets.Padding = new Thickness(7, 2);
        presets.Margin = new Thickness(3, 0, 0, 0);
        presets.Tip(MovingTexts.Presets);
        var unit = isRate ? MakingParts.Say(MovingTexts.RateUnit, 12, subtle: true) : new TextBlock { Text = "px", FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center };
        unit.Margin = new Thickness(5, 0, 0, 0);
        var settings = MakingParts.Btn(MovingTexts.OpenSettings, () => OptionsWindow.Open(Shell, "gif", isRate ? AppSettings.MovingHighRate.Key : AppSettings.MovingLargeSide.Key));
        settings.FontSize = 12;
        settings.Padding = new Thickness(7, 2);
        settings.HorizontalAlignment = HorizontalAlignment.Left;
        number = new OutputNumber { Box = box, Presets = presets, Settings = settings, Note = MakingParts.Say(null, 12, subtle: true, wrap: true), OriginalLabel = MakingParts.Say(isRate ? MovingTexts.AsOriginal : MovingTexts.OriginalSize, 12, subtle: true) };
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Apply(number, isRate); TakeKeys(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = number.Shown; TakeKeys(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Apply(number, isRate);
        box.PointerWheelChanged += (_, e) => {
            if (!box.IsFocused || e.Delta.Y == 0) return;
            Apply(number, isRate);
            // (From the number that shows: with "as the original" that is the original's, not the one kept from before.)
            double from = (isRate ? options.RateOriginal : options.SideOriginal) && MakingParts.Number(number.Shown) is { } shown ? shown : isRate ? options.Rate : options.Side;
            SetNumber(number, isRate, Clamp(from + (e.Delta.Y > 0 ? 1 : -1) * (isRate ? 1 : 20), isRate), false);
            e.Handled = true;
        };
        var field = Field(label, new StackPanel { Orientation = Orientation.Horizontal, Children = { box, presets, unit } });
        var panel = new StackPanel { Children = { field, number.OriginalLabel, number.Note, settings } };
        foreach (Control under in new Control[] { number.OriginalLabel, number.Note, settings }) unders.Add((under, 0));
        return (panel, number, names[^1].Name);
    }

    static int Clamp(double value, bool isRate) => (int)Math.Clamp(Math.Round(value), isRate ? 1 : MovingOptions.SmallestSide, isRate ? MovingOptions.RateLimit(HighRate) : MovingOptions.SideLimit(LargeSide));
    internal static int[] PresetsOf(bool isRate) => isRate ? HighRate ? [.. Rates, 50, 60] : Rates : LargeSide ? [.. Sides, 1920, 2160, 3840] : Sides;

    void ShowPresets(OutputNumber number, bool isRate) {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        bool original = isRate ? options.RateOriginal : options.SideOriginal;
        MenuItem Item(string words, bool on, Action pick) {
            var item = new MenuItem { Header = words, ToggleType = MenuItemToggleType.CheckBox, IsChecked = on };
            item.Click += (_, _) => pick();
            menu.Items.Add(item);
            return item;
        }
        foreach (int value in PresetsOf(isRate)) Item(value.ToString(L.Culture), !original && (isRate ? options.Rate : options.Side) == value, () => SetNumber(number, isRate, value, false));
        menu.Items.Add(new Separator());
        Item((isRate ? MovingTexts.AsOriginal : MovingTexts.OriginalSize).Now, original, () => SetNumber(number, isRate, isRate ? options.Rate : options.Side, true));
        LastMenuForChecks = menu;
        menu.ShowAt(number.Presets);
    }

    internal MenuFlyout? LastMenuForChecks { get; private set; }

    void SetNumber(OutputNumber number, bool isRate, int value, bool original) {
        number.LimitNote = "";
        Change(o => isRate ? o with { Rate = value, RateOriginal = original } : o with { Side = value, SideOriginal = original });
    }

    void Apply(OutputNumber number, bool isRate) {
        if (number.Box.Text == number.Shown) return;
        if (MakingParts.Number(number.Box.Text) is { } typed && Math.Abs(typed) < 1e9) {
            int value = Clamp(typed, isRate);
            number.LimitNote = typed > value ? (isRate ? MovingTexts.RateSet : MovingTexts.SideSet).Format(value) : "";
            number.Shown = "";
            Change(o => isRate ? o with { Rate = value, RateOriginal = false } : o with { Side = value, SideOriginal = false });
            ShowNumbers();
        } else number.Box.Text = number.Shown;
    }

    void ShowNumbers() {
        var made = Effective;
        int rateLimit = MovingOptions.RateLimit(HighRate), sideLimit = MovingOptions.SideLimit(LargeSide), originalSide = MovingOptions.OriginalSide(cutPixels, options.Side);
        bool rateLimited = options.RateOriginal && MovingOptions.Rounded(sourceRate) > rateLimit, sideLimited = options.SideOriginal && (cutPixels > 0 ? cutPixels : originalSide) > sideLimit;
        int rateNow = options.RateOriginal ? Math.Min(MovingOptions.Rounded(sourceRate), rateLimit) : options.Rate;
        Show(rate, rateNow, options.RateOriginal);
        Show(side, options.SideOriginal ? made.Side : options.Side, options.SideOriginal);
        string rateNote = rateLimited ? MovingTexts.RateSet.Format(rateNow) : rate.LimitNote;
        if (rateNow > made.Rate) rateNote = (rateNote.Length > 0 ? rateNote + "\n" : "") + MovingTexts.GifRate.Now;
        Note(rate, rateNote, rateLimited || rate.LimitNote.Length > 0);
        Note(side, sideLimited ? MovingTexts.SideSet.Format(made.Side) : side.LimitNote, sideLimited || side.LimitNote.Length > 0);
        // Said only when it applies: a cut smaller than the chosen size is made at its own size.
        bool smaller = ready && !options.SideOriginal && cutPixels > 0 && options.Side > originalSide + 1;
        sideNote.IsVisible = smaller;
        if (smaller) sideNote.Text = TextRules.KeepWords(MovingTexts.Smaller.Format(originalSide));
        // The size is the cut's long side: its height, or its width for a wide cut.
        sideName.Text = (Aspect > 1 ? MovingTexts.Width : MovingTexts.Height).Now;

        static void Show(OutputNumber n, int value, bool original) {
            n.OriginalLabel.IsVisible = original;
            string words = value.ToString(L.Culture);
            if (n.Box.IsFocused && n.Box.Text != n.Shown) return;   // being typed in
            n.Shown = words;
            if (n.Box.Text != words) n.Box.Text = words;
        }
        static void Note(OutputNumber n, string words, bool settings) {
            n.Note.IsVisible = words.Length > 0;
            n.Note.Text = TextRules.KeepWords(words);
            n.Settings.IsVisible = settings;
        }
    }

    // ----- the size to stay under -----

    void SetLimit(double mb) {
        if (mb > 0) limitKept = mb;
        ownLimit = mb != AppState.Settings.Get(AppSettings.MovingLimit);
        Change(o => o with { LimitMb = mb });
    }

    // The box left empty: back to what the options say.
    void LimitFromOptions() {
        ownLimit = false;
        double usual = AppState.Settings.Get(AppSettings.MovingLimit);
        if (usual > 0) limitKept = usual;
        Change(o => o with { LimitMb = usual });
        ShowAll();
    }

    internal static string MbWords(double v) => v.ToString("0.###", Inv) + "MB";
    internal static string OverWords(MovingOptions o, long bytes) => MovingTexts.OverLimit.Format(MbWords(o.LimitMb), TimeText.Size(bytes));

    // ----- what the choices say -----

    void Change(Func<MovingOptions, MovingOptions> change) {
        var next = change(options).Clamped();
        if (next == options) { ShowAll(); return; }
        options = next;
        Changed();
    }

    void Changed() {
        ShowAll();
        UpdateSummary();
        SchedulePrepare();
    }

    void ShowFormatNote() => formatNote.Text = TextRules.KeepWords(MakingParts.AboutOf(FormatWords[Math.Max(0, Array.IndexOf(Formats, options.Format))].Now));

    /// <summary>Puts what is chosen on every control.</summary>
    void ShowAll() {
        if (filling || gone) return;
        filling = true;
        ShowSpeed();
        MakingParts.Show(loopChoices, Array.IndexOf(Plays, options.Play));
        if (options.Blend >= 0.01) blendSeconds = options.Blend;
        bool blendActive = options.Blend >= 0.01;
        blendOn.IsChecked = blendActive;
        blend.IsVisible = blendActive;
        blendNote.IsVisible = blendActive;
        Put(blend, blendSeconds);
        quality.SelectedIndex = options.Quality >= 83 ? 0 : options.Quality >= 65 ? 1 : 2;
        Put(qualityNumber, options.Quality);
        format.SelectedIndex = Math.Max(0, Array.IndexOf(Formats, options.Format));
        ShowFormatNote();
        ShowSound();
        if (options.LimitMb > 0) limitKept = options.LimitMb;
        bool limitActive = options.LimitMb > 0;
        limitOn.IsChecked = limitActive;
        limit.IsVisible = limitActive;
        Put(limit, limitKept);
        double usual = AppState.Settings.Get(AppSettings.MovingLimit);
        limitNote.IsVisible = ownLimit ? usual != options.LimitMb : usual > 0;
        limitNote.Text = TextRules.KeepWords(ownLimit ? MovingTexts.LimitOwn.Format(usual > 0 ? MbWords(usual) : MovingTexts.NoLimit.Now) : MovingTexts.LimitFromOptions.Now);
        flipX.IsChecked = options.FlipX;
        flipY.IsChecked = options.FlipY;
        playsRow.IsVisible = options.Format != AppSettings.MovingMp4;
        Put(plays, options.Plays);
        Put(hold, options.Hold);
        ShowAdvancedOpener();
        if ((text.Text ?? "") != options.Text) text.Text = options.Text;
        Put(textX, Math.Round(options.TextX * 1000) / 10);
        Put(textY, Math.Round(options.TextY * 1000) / 10);
        Put(textSize, options.TextSize);
        style.Show();
        UpdateQueueNote();
        ShowNumbers();
        filling = false;

        static void Put(NumberBox box, double value) { if (!box.Box.IsFocused || Math.Abs(box.Value - value) > 1e-9) box.Put(value); }
    }

    // The sound box shows only when the file can have sound, and says why when it can't be used right now.
    void ShowSound() {
        // (With a stop at the end too, as in the old app: the picture stands and the sound has ended.)
        bool possible = options.Format == AppSettings.MovingMp4 && FileKinds.IsVideo(start.Path), forward = options.Play == MovingPlay.Forward;
        sound.IsVisible = soundNote.IsVisible = possible;
        sound.IsEnabled = forward;
        sound.IsChecked = options.Sound;
        soundFix.IsVisible = possible && forward && options.Sound;
        soundEven.IsChecked = AppState.Settings.Get(AppSettings.NewSoundEven);
        soundQuiet.IsChecked = AppState.Settings.Get(AppSettings.NewSoundQuiet);
        soundNote.Text = TextRules.KeepWords((!forward ? MovingTexts.SoundForward : MovingTexts.SoundNote).Now);
    }

    /// <summary>What is really made: "as the original" as numbers.</summary>
    MovingOptions Effective => options.Effective(sourceRate, cutPixels, HighRate, LargeSide) with { Sound = options.Sound && FileKinds.IsVideo(start.Path) };

    string FontsFolder => AppState.Paths is { } paths ? ViewerSetup.FontsFolder(paths) : "";

    bool HasAdvancedOptions() =>
        options.FlipX || options.FlipY ||
        options.LimitMb > 0 ||
        options.Play != MovingPlay.Forward ||
        options.Blend >= 0.01 ||
        (options.Format != AppSettings.MovingMp4 && options.Plays != 0) ||
        options.Hold > 0.001;

    void ToggleAdvanced() {
        advancedOpen = !advancedOpen;
        advancedBody.IsVisible = advancedOpen;
        if (advancedOpen) Layouts.Renew(advancedBody);
        ShowAdvancedOpener();
    }

    void ShowAdvancedOpener() => advancedOpener.Content = MovingTexts.AdvancedOptions.Now + (advancedOpen ? "  ▴" : "  ▾");

    // The flips and the text are put on as the preview shows; the made file's own pictures carry them already.
    void UpdateLook() {
        stage.Flip(!showingOwn && options.FlipX, !showingOwn && options.FlipY);
        stage.Spots.Flip(options.FlipX, options.FlipY);
        stage.Text.Set(options, showingOwn, FontsFolder);
        SyncLive();
    }
}
