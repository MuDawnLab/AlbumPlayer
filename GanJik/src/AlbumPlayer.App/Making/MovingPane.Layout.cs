using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Making;

using Grid = Avalonia.Controls.Grid;

// Where everything stands in the large view: the preview where the video was, every choice in the column at its right
// (the place, the width and the folding of a thumbnail's: Viewer.SideColumn), and under both the strip and one row,
// over the whole width. The card that says what is happening stands at the left of the preview where a preview that
// is not wide leaves the room, else on top of the choices; with the choices folded away one line over the strip says
// it. Where things go is decided from the sizes alone, so it can't flip back and forth.
public sealed partial class MovingPane {
    const double UnderRoom = 180, SideGap = 14, SideMin = 236, SideMax = 480;
    // In a large view this wide or narrower the choices begin folded away.
    const double Narrow = 960;
    double HostWidth => liveMounted && liveBack != null ? liveBack.Bounds.Width : page.Bounds.Width;
    double HostHeight => liveMounted && liveBack != null ? liveBack.Bounds.Height : page.Bounds.Height;
    double ColumnWidth => Math.Min(SideColumn.Whole + Math.Max(0, adjust.Wider - 4), Math.Max(0, HostWidth));

    // The choices folded away, so the preview takes the width. Kept while the program runs; a narrow view begins with them
    // folded whatever was kept, and opening them there is for that view alone.
    static bool columnFolded;
    bool openedHere;
    bool NarrowNow => HostWidth <= Narrow;
    bool Folded => NarrowNow ? !openedHere : columnFolded;

    readonly DockPanel page = new() { LastChildFill = true };
    readonly Border under = new();
    readonly StackPanel bottom = new() { Margin = new Thickness(12, 0, 12, 8) }, sidePanel = new() { Margin = SideColumn.Around };
    readonly DockPanel lastRow = new() { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true }, compactGuide = new() { Margin = new Thickness(0, 4, 0, 0), LastChildFill = true };
    readonly WrapPanel actions = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly WrapPanel chips = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid middle = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    readonly Panel stageCell = new() { Background = Brushes.Black };
    readonly TextBlock summary = MakingParts.Say(null, 13, subtle: true);
    readonly TextBlock guideTitle = MakingParts.Say(null, 16, wrap: true), guideBody = MakingParts.Say(null, 13, subtle: true, wrap: true), guideProgress = MakingParts.Say(null, 13, wrap: true), guideFoot = MakingParts.Say(null, 12.5, subtle: true, wrap: true), compactText = MakingParts.Say(null, 12.5);
    readonly Border guideFill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Panel guideTrack = new() { Height = 4, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock status = new() { Foreground = Brushes.White, FontSize = 12, TextAlignment = TextAlignment.Center };
    Border statusPill = null!, previewFrame = null!, guideCard = null!, stripFrame = null!, startChip = null!, endChip = null!, grip = null!;
    ScrollViewer leftScroll = null!, rightScroll = null!, bottomScroll = null!;
    readonly Avalonia.Controls.Shapes.Path playMark = new() { Data = Geometry.Parse("M0,0 L9,5 L0,10 Z"), Width = 9, Height = 10 }, pauseMark = new() { Data = Geometry.Parse("M0,0 H3 V10 H0 Z M6,0 H9 V10 H6 Z"), Width = 9, Height = 10 };
    readonly TextBlock playWords = MakingParts.Say(null, 13);
    Button backButton = null!, playButton = null!, makeButton = null!, cancelButton = null!, realButton = null!, waysButton = null!, foldButton = null!, guideClose = null!;
    readonly TextBlock startTime = MakingParts.Say(null, 13), endTime = MakingParts.Say(null, 13), help = MakingParts.Say(null, 12, subtle: true, wrap: true);
    readonly TextBox startType = TimeBox(), endType = TimeBox();
    readonly TextBlock[] hintCaps = new TextBlock[3], hintWords = new TextBlock[3];
    readonly StackPanel[] hintLines = new StackPanel[3];
    readonly WrapPanel hintRow = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel hintBar = new() { VerticalAlignment = VerticalAlignment.Center };
    enum HintPlace { None, Row, Column, OverStrip }
    HintPlace hintPlace;
    bool cardAside, foldedNow, arranged, hintsMeasured, fitting, stacked;
    int pointed = -1;
    double nameWidth;

    void MakeParts() {
        previewFrame = new Border { Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true, Cursor = new Cursor(StandardCursorType.Hand), Width = 0, Height = 0 };
        Tx.Follow(previewFrame, f => AutomationProperties.SetName(f, MovingTexts.Preview.Now));
        previewFrame.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left && !e.Handled) TogglePause(); };
        statusPill = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x10, 0x12, 0x14)), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12), IsHitTestVisible = false, IsVisible = false };
        guideCard = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14), BorderThickness = new Thickness(1) };
        MakingParts.Paint(guideCard, Border.BackgroundProperty, "Panel");
        MakingParts.Paint(guideCard, Border.BorderBrushProperty, "Line");
        stripFrame = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 4, 0, 0) };
        grip = StripGrip();
        guideTitle.FontWeight = FontWeight.SemiBold;
        guideBody.Margin = new Thickness(0, 8, 0, 0);
        guideBody.LineHeight = 20;
        guideProgress.FontWeight = FontWeight.SemiBold;
        guideProgress.Margin = new Thickness(0, 12, 0, 0);
        guideFoot.Margin = new Thickness(0, 12, 0, 0);
        guideFoot.LineHeight = 19;
        leftScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(SideGap, 10), Focusable = false, IsVisible = false };
        rightScroll = SideColumn.Make(sidePanel);

        backButton = MakingParts.Btn(null, () => { model.BackToMoment(); strip.Update(); _ = ShowDraft(draftOwed); }).Tip(MovingTexts.BackToMomentTip, MovingTexts.BackToMoment);
        // The button carries the same tiny card as the strip's mark, so the mark explains itself.
        var card = new Border { Width = 6, Height = 9, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        MakingParts.Paint(card, Border.BackgroundProperty, "Text");
        backButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { card, MakingParts.Say(MovingTexts.BackToMoment, 12.5) } };
        backButton.VerticalAlignment = VerticalAlignment.Center;
        // Play / pause, before start and end. Space does the same.
        playButton = MakingParts.Btn(null, TogglePause).Tip(MovingTexts.PlayTip, MovingTexts.Preview);
        playButton.MinWidth = 76;
        playButton.MinHeight = 30;
        playButton.Focusable = false;
        playButton.VerticalAlignment = VerticalAlignment.Center;
        playButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        // (Drawn: the letters for these marks come out in colors.)
        foreach (var mark in new[] { playMark, pauseMark }) {
            MakingParts.Paint(mark, Avalonia.Controls.Shapes.Shape.FillProperty, "Text");
            mark.VerticalAlignment = VerticalAlignment.Center;
            mark.Margin = new Thickness(0, 1, 6, 0);
        }
        playButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { playMark, pauseMark, playWords } };
        startChip = TimeChip(MovingTexts.Start, StripModel.StartHandle, MovingTexts.StartEarlier, MovingTexts.StartLater, startTime, startType);
        endChip = TimeChip(MovingTexts.End, StripModel.EndHandle, MovingTexts.EndEarlier, MovingTexts.EndLater, endTime, endType);
        hintLines[0] = Hint(0, MovingTexts.Drag, MovingTexts.DragWords);
        hintLines[1] = Hint(1, MovingTexts.Wheel, MovingTexts.WheelWords);
        hintLines[2] = Hint(2, MovingTexts.DoubleClick, MovingTexts.DoubleClickWords);
        // [See the result] stands before [Make]: pale while there is nothing to make only to look at.
        realButton = MakingParts.Btn(MovingTexts.See, See).Tip(MovingTexts.SeeTip, MovingTexts.See);
        cancelButton = MakingParts.Btn(MovingTexts.Close, Close).Tip(MovingTexts.CloseTip, MovingTexts.Close);
        makeButton = MakingParts.Btn(MovingTexts.Make, MakeIt, primary: true).Tip(MovingTexts.MakeTip, MovingTexts.Make);
        foreach (var button in new[] { realButton, cancelButton, makeButton }) { button.FontSize = 14; button.MinHeight = 32; button.Padding = new Thickness(13, 2); button.VerticalAlignment = VerticalAlignment.Center; }
        // Whether the real file is made by itself, how soon, and the rest are each person's to choose.
        waysButton = MakingParts.Btn(MovingTexts.Ways, () => OptionsWindow.Open(Shell, "gif", AppSettings.MovingReal.Key));
        waysButton.HorizontalAlignment = HorizontalAlignment.Left;
        waysButton.Margin = new Thickness(0, 12, 0, 0);
        // The column folds at the end of the row, as a thumbnail's does.
        foldButton = SideColumn.FoldButton(ToggleFold);
    }

    void BuildLayout() {
        MakeParts();
        Children.Add(new Panel { Children = { sink, page } });

        // Bottom: the strip, then start and end with the buttons. (In a view too low for all of it, it scrolls.)
        MakingParts.Paint(under, Border.BackgroundProperty, "Paper");
        bottomScroll = new ScrollViewer { Content = bottom, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        under.Child = bottomScroll;
        DockPanel.SetDock(under, Dock.Bottom);
        page.Children.Add(under);
        bottom.Children.Add(grip);
        compactText.TextTrimming = TextTrimming.CharacterEllipsis;
        compactGuide.Children.Add(compactText);
        bottom.Children.Add(compactGuide);
        help.Margin = new Thickness(0, 0, 0, 2);
        help.IsVisible = false;
        for (int i = 0; i < 3; i++) hintRow.Children.Add(hintLines[i]);
        hintBar.Children.Add(help);
        hintBar.Children.Add(hintRow);
        stripFrame.Child = strip;
        bottom.Children.Add(stripFrame);

        summary.TextWrapping = TextWrapping.Wrap;
        foreach (Control part in new Control[] { playButton, startChip, endChip, StartHereButton, EndHereButton, backButton }) chips.Children.Add(part);
        foreach (Control part in new Control[] { realButton, makeButton, cancelButton, foldButton }) actions.Children.Add(part);
        DockPanel.SetDock(actions, Dock.Right);
        DockPanel.SetDock(chips, Dock.Left);
        lastRow.Children.Add(actions);
        lastRow.Children.Add(chips);
        bottom.Children.Add(lastRow);

        // Middle: the preview in the cut's shape (click or Space pauses it), and at its right the choices.
        var previewBox = new Panel { Children = { previewFrame, statusPill } };
        previewFrame.Child = stage;
        statusPill.Child = status;
        stageCell.Children.Add(previewBox);
        stageCell.Children.Add(leftScroll);
        Grid.SetColumn(rightScroll, 1);
        var track = new Border { CornerRadius = new CornerRadius(2) };
        MakingParts.Paint(track, Border.BackgroundProperty, "Line");
        MakingParts.Paint(guideFill, Border.BackgroundProperty, "Accent");
        guideTrack.Children.Add(track);
        guideTrack.Children.Add(guideFill);
        guideTrack.SizeChanged += (_, _) => ShowProgress();
        // ✕ at the top right, as on the other notices; shown while the card says "this is the preview" (UpdateGuide).
        guideClose = new Button {
            Classes = { "flat" }, Content = "✕", Width = 26, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(8, -4, -8, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.7, IsVisible = false,
        };
        Tx.Follow(guideClose, c => AutomationProperties.SetName(c, Texts.Close.Now));
        guideClose.Click += (_, _) => { previewClosed = true; UpdateGuide(); };
        DockPanel.SetDock(guideClose, Dock.Right);
        var guideHead = new DockPanel { Children = { guideClose, guideTitle } };
        guideCard.Child = new StackPanel { Children = { guideHead, guideBody, guideProgress, guideTrack, guideFoot, waysButton } };
        // Order in the right settings column: Adjust open at the top, then speed/crop/output, then advanced options fold, then text fold, then queue hint & help.
        foreach (var field in new Control[] { adjust, speedField, cropField, formatField, qualityField, rateField, sideField, advancedField, styleField }) {
            field.Margin = new Thickness(0, 0, 0, 6);
            sidePanel.Children.Add(field);
        }
        queueBox.Margin = new Thickness(0, 6, 0, 4);
        sidePanel.Children.Add(queueBox);
        explain.Margin = new Thickness(0, 6, 0, 0);
        sidePanel.Children.Add(explain);
        middle.Children.Add(stageCell);
        middle.Children.Add(rightScroll);
        page.Children.Add(middle);
        rightScroll.IsEnabled = chips.IsEnabled = strip.IsEnabled = makeButton.IsEnabled = realButton.IsEnabled = false;
        page.SizeChanged += (_, _) => Fit();
        stageCell.SizeChanged += (_, _) => Fit();
        Arrange(false, false);
    }

    static TextBox TimeBox() => new() { Classes = { "number" }, MinHeight = 24, MinWidth = 0, Padding = new Thickness(3, 1), FontSize = 13, MaxLength = 12, IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Center };

    // "Start ‹ 0:58.20 ›": clicking the chip picks which handle the arrow keys move; a double click lets the time be typed.
    Border TimeChip(LocalText label, int which, LocalText earlier, LocalText later, TextBlock time, TextBox typed) {
        var name = MakingParts.Say(label, 12, subtle: true);
        name.Margin = new Thickness(10, 0, 2, 0);
        time.TextAlignment = TextAlignment.Center;
        time.FontFeatures = new FontFeatureCollection { new FontFeature { Tag = "tnum", Value = 1 } };
        time.Tip(MovingTexts.TypeTime, label);
        Button Step(string glyph, int way, LocalText tip) {
            var button = new Button { Classes = { "flat" }, Content = glyph, FontSize = 16, Padding = new Thickness(8, 0, 8, 2), MinWidth = 0, MinHeight = 24, VerticalAlignment = VerticalAlignment.Center }.Tip(tip);
            button.Click += (_, _) => Nudge(which, way * model.SceneMs);
            return button;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, Step("‹", -1, earlier), time, typed, Step("›", 1, later) } };
        var chip = new Border { Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(0, 1, 2, 1), Cursor = new Cursor(StandardCursorType.Hand) };
        MakingParts.Paint(chip, Border.BackgroundProperty, "Panel");
        Tx.Follow(chip, c => AutomationProperties.SetName(c, label.Now));
        chip.PointerPressed += (_, e) => {
            if (!ready || e.Source is TextBox) return;
            model.Active = which;
            strip.Update();
            UpdateChips();
            if (e.ClickCount == 2 && e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) {
                typed.Width = Math.Max(70, time.Bounds.Width + 14);
                typed.Text = time.Text;
                time.IsVisible = false;
                typed.IsVisible = true;
                Dispatcher.UIThread.Post(() => { typed.Focus(); typed.SelectAll(); });
                e.Handled = true;
            }
        };
        void Done(bool take) {
            if (!typed.IsVisible) return;
            string words = typed.Text ?? "";
            typed.IsVisible = false;
            time.IsVisible = true;
            if (take && words != time.Text && MakingParts.Seconds(words) is { } seconds) SetEnd(which, seconds * 1000);
            UpdateChips();
        }
        typed.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { Done(true); TakeKeys(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Done(false); TakeKeys(); e.Handled = true; }
        };
        typed.LostFocus += (_, _) => Done(true);
        return chip;
    }

    // One hint: the action in bold and what it does, in a few words. Plain text, so it never looks like one more button.
    StackPanel Hint(int which, LocalText cap, LocalText words) {
        hintCaps[which] = MakingParts.Say(cap, 12);
        hintCaps[which].FontWeight = FontWeight.SemiBold;
        hintWords[which] = MakingParts.Say(null, 12, subtle: true).Text(words, keepWords: true);
        hintWords[which].Margin = new Thickness(6, 0, 0, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 18, 1), Children = { hintCaps[which], hintWords[which] } };
    }

    // Lights up the hint for what the pointer can do where it is: 0 a handle, 1 the pictures, 2 outside the part.
    void PointAt(int which) {
        if (which == pointed) return;
        pointed = which;
        for (int i = 0; i < 3; i++) {
            MakingParts.Paint(hintCaps[i], TextBlock.ForegroundProperty, i == which ? "Accent" : "Text");
            MakingParts.Paint(hintWords[i], TextBlock.ForegroundProperty, i == which ? "Text" : "Subtle");
        }
    }

    // The line between the preview and the strip: drag it up for bigger strip pictures (easier to pick the part), down for
    // a bigger preview. Remembered. Double-click goes back to the usual height.
    Border StripGrip() {
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        MakingParts.Paint(line, Border.BackgroundProperty, "Line");
        var knob = new Border { Width = 44, Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        MakingParts.Paint(knob, Border.BackgroundProperty, "StrongLine");
        var made = new Border { Height = 12, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth), Margin = new Thickness(0, 2, 0, 0), Child = new Panel { Children = { line, knob } } }.Tip(MovingTexts.StripGrip, MovingTexts.StripSize);
        double fromY = 0, fromHeight = 0;
        bool held = false;
        void Show(double h) {
            int now = (int)Math.Clamp(Math.Round(h), StripModel.Low, StripModel.High);
            if (now == stripPictures) return;
            stripPictures = now;
            Fit();
        }
        void Remember() => AppState.Change(AppSettings.MovingStripHeight, stripPictures);
        made.PointerPressed += (_, e) => {
            if (!e.GetCurrentPoint(made).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (e.ClickCount == 2) { Show(StripModel.Usual); Remember(); return; }
            held = true;
            e.Pointer.Capture(made);
            fromY = e.GetPosition(this).Y;
            fromHeight = strip.PictureHeight;
        };
        made.PointerMoved += (_, e) => { if (held) Show(fromHeight + fromY - e.GetPosition(this).Y); };
        made.PointerReleased += (_, e) => { if (!held) return; held = false; e.Pointer.Capture(null); Remember(); e.Handled = true; };
        made.PointerCaptureLost += (_, _) => { if (held) { held = false; Remember(); } };
        return made;
    }

    // ----- the words that change with the language -----

    void Words() {
        if (gone) return;
        ShowAll();
        UpdateChips();
        UpdateSummary();
        // The names share one width (the widest of them in this language), so every control starts on the same line;
        // the notes under a control start there too.
        double widest = 0;
        foreach (var (name, _) in names) { name.Width = double.NaN; widest = Math.Max(widest, Layouts.NaturalWidth(name)); }
        nameWidth = Math.Ceiling(widest) + 14;
        foreach (var (name, _) in names) name.Width = nameWidth;
        foreach (var (control, left) in unders) { var m = control.Margin; control.Margin = new Thickness(nameWidth + left, m.Top, m.Right, m.Bottom); }
        ReserveClockWidth();
        // A note comes first only when there is something to say about how it opened.
        string note = fromPart ? MovingTexts.FromPart.Now : model.WholeClipShown ? MovingTexts.WholeClip.Format(model.Duration / 1000) : "";
        help.IsVisible = note.Length > 0;
        help.Text = TextRules.KeepWords(note);
        hintLines[1].IsVisible = !model.WholeClipShown;
        ShowFold();
        UpdateQueueNote();
        hintsMeasured = false;
        Fit();
        SetStatus();
    }

    // Room for the longest time this file can show, so the ‹ › buttons never shift while the numbers change.
    void ReserveClockWidth() {
        string widest = new(StripModel.Clock(model.Known ? model.Duration : 599000).Select(c => char.IsDigit(c) ? '0' : c).ToArray());
        foreach (var time in new[] { startTime, endTime }) {
            string now = time.Text ?? "";
            time.MinWidth = 0;
            time.Text = widest;
            time.MinWidth = Math.Ceiling(Layouts.NaturalWidth(time)) + 2;
            time.Text = now;
        }
    }

    void UpdateChips() {
        startTime.Text = StripModel.Clock(model.Start);
        endTime.Text = StripModel.Clock(model.End);
        MakingParts.Paint(startChip, Border.BorderBrushProperty, model.Active == StripModel.StartHandle ? "Accent" : "Line");
        MakingParts.Paint(endChip, Border.BorderBrushProperty, model.Active == StripModel.EndHandle ? "Accent" : "Line");
    }

    // ----- putting things where they go -----

    void ShowFold() { if (SideColumn.Show(foldButton, Folded, MovingTexts.UnfoldTip, MovingTexts.FoldTip, MovingTexts.Settings)) hintsMeasured = false; }

    void ToggleFold() {
        if (NarrowNow) openedHere = !openedHere; else columnFolded = !columnFolded;
        // (A number that was being typed in the column is taken.)
        TakeKeys();
        hintsMeasured = false;
        Fit();
    }

    // The card beside the preview or on top of the choices; the summary under the choices, or (folded) over the strip.
    void Arrange(bool aside, bool folded) {
        if (arranged && aside == cardAside && folded == foldedNow) return;
        bool opens = arranged && foldedNow && !folded;
        arranged = true;
        cardAside = aside;
        foldedNow = folded;
        MakingParts.Detach(guideCard);
        if (ReferenceEquals(leftScroll.Content, guideCard)) leftScroll.Content = null;
        if (aside) { guideCard.Margin = default; leftScroll.Content = guideCard; }
        else { guideCard.Margin = new Thickness(0, 0, 0, 12); sidePanel.Children.Insert(0, guideCard); }
        MakingParts.Detach(summary);
        if (folded) {
            summary.Margin = new Thickness(12, 0, 0, 0);
            summary.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(summary, Dock.Right);
            compactGuide.Children.Insert(0, summary);
        } else {
            summary.Margin = new Thickness(0, 12, 0, 0);
            summary.HorizontalAlignment = HorizontalAlignment.Left;
            sidePanel.Children.Insert(sidePanel.Children.IndexOf(explain) + 1, summary);
        }
        leftScroll.IsVisible = aside;
        compactGuide.IsVisible = folded;
        // (Beside the preview the card says it already.)
        compactText.Opacity = aside ? 0 : 1;
        rightScroll.IsVisible = !folded;
        // (With the choices folded away the spots' lines go too; what they adjust stays.)
        if (folded) adjust.SetSpotMode(false);
        if (opens) Layouts.Renew(rightScroll);
        Layouts.Renew(bottom);
        hintsMeasured = false;
    }

    // The hints go in the free middle of the last row (between the times and the buttons) when two lines of them fit
    // there; with less room, or with a note to show first, they go to the column, and with the column folded to a row of
    // their own over the strip. Decided from widths alone, so it can't flip back and forth.
    void PlaceHints() {
        if (!hintsMeasured) {
            hintsMeasured = true;
            for (int i = 0; i < 3; i++) hintWidths[i] = hintLines[i].IsVisible ? Layouts.NaturalWidth(hintCaps[i]) + 6 + TextWidth(hintWords[i]) + 18 : 0;
            chipsWidth = Layouts.NaturalWidth(chips);
            actionsWidth = Layouts.NaturalWidth(actions);
        }
        // (In the large view the column goes down beside the strip and the buttons too, and takes its width from them.)
        double across = HostWidth - (liveMounted && !foldedNow ? ColumnWidth : 0) - bottom.Margin.Left - bottom.Margin.Right;
        // Where the times have no room beside the buttons, the buttons have a row of their own under them.
        bool stack = across - actionsWidth < Math.Min(chipsWidth, 400);
        if (stack != stacked) {
            stacked = stack;
            DockPanel.SetDock(actions, stack ? Dock.Bottom : Dock.Right);
            actions.Margin = new Thickness(stack ? 0 : 12, stack ? 6 : 0, 0, 0);
            lastRow.InvalidateMeasure();
        }
        double need = Math.Max(hintWidths[0] + hintWidths[1], hintWidths[2]), room = across - chipsWidth - actionsWidth - 24;
        var place = !stack && !help.IsVisible && room >= need ? HintPlace.Row : foldedNow ? HintPlace.OverStrip : HintPlace.Column;
        if (place == hintPlace) { if (place == HintPlace.Row) hintRow.MaxWidth = room - 24; return; }
        hintPlace = place;
        MakingParts.Detach(hintBar);
        // In the column a hint is its name over its words, wrapped; elsewhere one line each.
        bool inColumn = place == HintPlace.Column;
        for (int i = 0; i < 3; i++) {
            hintLines[i].Orientation = inColumn ? Orientation.Vertical : Orientation.Horizontal;
            hintWords[i].TextWrapping = inColumn ? TextWrapping.Wrap : TextWrapping.NoWrap;
            hintWords[i].Margin = inColumn ? new Thickness(0, 1, 0, 4) : new Thickness(6, 0, 0, 0);
            hintLines[i].Margin = inColumn ? new Thickness(0, 1, 14, 1) : new Thickness(0, 1, 18, 1);
        }
        hintRow.MaxWidth = place == HintPlace.Row ? room - 24 : double.PositiveInfinity;
        if (place == HintPlace.Row) {
            hintBar.Margin = new Thickness(18, 0, 6, 0);
            hintBar.HorizontalAlignment = HorizontalAlignment.Center;
            lastRow.Children.Add(hintBar);
        } else if (inColumn) {
            hintBar.Margin = new Thickness(0, 12, 0, 0);
            hintBar.HorizontalAlignment = HorizontalAlignment.Left;
            sidePanel.Children.Add(hintBar);
        } else {
            hintBar.Margin = new Thickness(0, 4, 0, 0);
            hintBar.HorizontalAlignment = HorizontalAlignment.Left;
            bottom.Children.Insert(bottom.Children.IndexOf(stripFrame), hintBar);
        }
        Layouts.Renew(hintBar);
    }

    readonly double[] hintWidths = new double[3];
    double chipsWidth, actionsWidth;

    // As one line, so the choice can't flip.
    static double TextWidth(TextBlock block) {
        var wrap = block.TextWrapping;
        block.TextWrapping = TextWrapping.NoWrap;
        double width = Layouts.NaturalWidth(block) - block.Margin.Left - block.Margin.Right;
        block.TextWrapping = wrap;
        return width;
    }

    // The preview is as big as the room over the strip and beside the column lets it be.
    void Fit() {
        double pageWidth = HostWidth, pageHeight = HostHeight, a = Aspect;
        if (pageWidth <= 0 || pageHeight <= 0 || gone || fitting) return;
        fitting = true;
        bool folded = Folded;
        double tall = pageHeight - UnderRoom, across = pageWidth - (folded ? 0 : ColumnWidth);
        bool aside = !LiveVideoOn && tall >= 330 && (across - Math.Min(across, tall * a)) / 2 - SideGap >= SideMin;
        rightScroll.Width = ColumnWidth;
        Arrange(aside, folded);
        ShowFold();
        PlaceHints();
        // With the adjustments open the hints step aside, and where they would take the preview's height in a low view.
        hintBar.IsVisible = !(adjust.IsOpen && !folded) && !(hintPlace == HintPlace.OverStrip && pageHeight < 460);
        // The height the person chose, kept as long as the preview still gets about half the page.
        strip.PictureHeight = Math.Max(StripModel.Low, Math.Min(stripPictures, Math.Floor(pageHeight * 0.45 - StripModel.TopRail - StripModel.BottomRail)));
        // AdjustFold sits inside rightScroll, so let it expand naturally without a cramped inner scrollbar.
        adjust.ControlsHeight = double.PositiveInfinity;
        bottomScroll.MaxHeight = Math.Max(60, pageHeight - 60);
        FitMiddle(a);
        fitting = false;
    }

    void FitMiddle(double a) {
        var box = liveMounted && liveCenter != null ? liveCenter.Bounds : stageCell.Bounds;
        double room = box.Height, across = box.Width;
        if (room <= 0 || across <= 0) return;
        double w = Math.Max(0, Math.Floor(Math.Min(room * a, across)));
        previewFrame.Width = w;
        previewFrame.Height = Math.Floor(w / a);
        if (cardAside) leftScroll.Width = Math.Max(0, Math.Min(SideMax, Math.Floor((across - w) / 2 - SideGap * 2)));
    }
}
