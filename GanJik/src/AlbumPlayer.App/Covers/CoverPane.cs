using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Covers;

/// <summary>What a thumbnail is made for in a large view.</summary>
public sealed record CoverRequest {
    /// <summary>The original, as Windows names it now.</summary>
    public required string Path { get; init; }
    public FileEntry? File { get; init; }
    public bool CaseExact { get; init; }
    /// <summary>The cover to change; null for a new one.</summary>
    public CoverRecord? Existing { get; init; }
    /// <summary>A picture made outside to cut the cover from; "" otherwise.</summary>
    public string OutsideFile { get; init; } = "";
    /// <summary>Where to start in a video; null for "wherever is usual".</summary>
    public double? SceneMs { get; init; }

    public bool Outside => OutsideFile.Length > 0 || Existing is { IsOutside: true };

    /// <summary>What the player is told to begin with.</summary>
    public CoverStart Start(bool alone) => new() {
        Alone = alone, Existing = Existing != null, SceneMs = Outside ? null : SceneMs ?? Existing?.SceneMs,
        Crop = Existing?.Crop ?? default, Turn = Existing?.Rotation ?? 0, Adjust = Existing?.Adjust ?? default, Spots = Existing?.Spots ?? AdjustSpots.None,
    };
}

/// <summary>
/// The thumbnail settings of a large view: a column beside the picture, with at its top what can be done with what is
/// in the frame (save, a new file, one more, cancel, fold) and under that how it shows in the grid, the scene, the
/// shape, the turn, the adjustments. Folded, a thin strip at the right keeps the way back, save and cancel (the strip
/// under the picture is gone, and the picture has its room). The picture, the frame on it and the scene are the large
/// view's own player's; this shows what it says and tells it what was pressed. The preview of the grid shows what is
/// in the frame (<see cref="PeekMaker"/>) and follows it; while a video plays it keeps the scene it has, and takes the
/// one that stands still when it is paused. A press on it goes back to exactly that scene; the scenes the video was
/// stopped on stay under it, small, to go back to.
/// </summary>
public sealed class CoverPane {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly ViewerWindow viewer;
    readonly Catalog catalog;
    readonly GridPeek peek = new() { Margin = new Thickness(0, 6, 0, 4) };
    readonly TextBlock peekNote = new() { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
    readonly TextBlock sceneTime = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
    readonly Button sharpSceneButton;
    readonly TextBlock sharpSceneNote = new() { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, LineHeight = 16, IsVisible = false };
    CancellationTokenSource? sharpSceneCts;
    // A thumbnail that came from the old app with something drawn on it: what is drawn is in its picture only.
    readonly TextBlock drawnNote = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 0, 0, 4), IsVisible = false };
    readonly TextBlock heading = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    readonly TextBox widthBox = Box(56), heightBox = Box(56), turnBox = Box(64), leftBox = Box(54), topBox = Box(54), wideBox = Box(54), tallBox = Box(54);
    // The turn's bar under [Rotation]. turnHeld: the pointer holds it; turnBegins: the next angle it says begins a pull
    // (or a roll of the wheel), which one Ctrl+Z takes back whole; turnSaid: the last angle it said, and when, shown
    // until the player shows it too.
    readonly Slider turnSlider;
    bool turnHeld, turnBegins, turnSyncing;
    double? turnSaid;
    long turnSaidAt, turnWheeled;
    double wheelRest;
    // Only for a picture made outside: another one in its place.
    readonly WrapPanel otherRow;
    readonly Button lockButton, zoomButton, fitButton, resetButton, saveButton, moreButton, fileButton, oneCell, twoCells, threeCells, wholeButton, foldButton, playButton, styleButton, autoButton, normalButton, numbersButton,
        fineTurnButton, adjustFoldButton, unfoldButton, foldedSave, foldedCancel, closeButton;
    readonly StackPanel sceneRows = new() { Spacing = 6, IsVisible = false }, numberRows = new() { Spacing = 5, IsVisible = false },
        fineTurnRows = new() { Spacing = 5, IsVisible = false }, adjustFoldRows = new() { Spacing = 5, IsVisible = false };
    bool fineTurnTouched, adjustFoldTouched;
    readonly List<(int Field, Making.AdjustRow Line)> adjustLines = new();
    readonly Making.MoreLooks more;
    readonly Making.SpotBar spotBar;
    // The column grows by what the names need with their keys behind them: the sliders stay as wide as they were.
    readonly NamesWithKeys names = new(66);
    readonly StackPanel column;
    readonly Button sceneBackButton, sceneForwardButton, skipBackButton, skipForwardButton;
    readonly TextBlock turnKeys = NamesWithKeys.Keys(), styleWords = new() { TextWrapping = TextWrapping.Wrap };
    // The list of the five brightness types under [밝기 종류].
    readonly Making.StyleList styleList;
    // The words of the buttons that write their keys, each key behind its words (KeyWords).
    readonly TextBlock saveWords = KeyWords.Make(), backWords = KeyWords.Make(), forwardWords = KeyWords.Make(), playWords = KeyWords.Make(),
        autoWords = KeyWords.Make(), normalWords = KeyWords.Make(), levelWords = KeyWords.Make();
    KeyMap keys = KeyMap.Defaults;
    readonly ScrollViewer side;
    // The whole of it at the right: the top (title, save, the rest), what scrolls under it, and the thin strip of the folded column.
    readonly Panel holder;
    readonly DockPanel open;
    readonly StackPanel top;
    readonly StackPanel foldedStrip;
    // Takes the keyboard from a number box, so the keys are the large view's again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left };
    // The scene of the small grid: asked for once the place has rested a moment, and cut behind.
    const int PeekLongest = 1600, PeekTries = 4;
    readonly DispatcherTimer peekRest = new() { Interval = TimeSpan.FromMilliseconds(120) };
    PeekMaker? peekMaker;
    string peekFile = "";
    Bitmap? peekPicture;
    ViewerEngine? peekEngine;
    PixelSize peekRoom;
    double peekAt = double.NaN, peekMs = double.NaN;
    int peekTries;
    ScenePeek? scenes;
    ScenePickerWindow? picker;
    // The part a video's few seconds move in, on a band under the picture. partFrom null: it goes with the scene, for
    // partSeconds (as long as the thumbnail moves now, or as the settings say for a new one); else it starts there. Only
    // a part the person moved or put back (partTouched), or one the thumbnail had already, is handed to the saving.
    readonly ClipPartBand band;
    readonly Button partButton;
    readonly TextBlock partWords = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    double? partFrom;
    double partSeconds;
    bool partTouched;
    CoverRequest? request;
    EditGuard.Hold? hold;
    bool showing, working, picking, foldedByHand, folded, gone;
    int round;

    /// <summary>The column beside the picture (folded: a thin strip).</summary>
    public Control Column => holder;
    /// <summary>The band under the picture where the part a video's thumbnail moves in is set.</summary>
    public Control Band => band;
    public bool IsOn => request != null;
    public CoverRequest? Request => request;
    public bool Working => working;

    /// <summary>The column was shown for a thumbnail, or is gone (whatever stood in its place is gone with it).</summary>
    public event Action? Switched;

    // Something else that stands in the column for a while (null: the thumbnail's settings).
    Control? instead;

    /// <summary>That stands in the column now, instead of the thumbnail's settings.</summary>
    public bool Shows(Control other) => IsOn && ReferenceEquals(instead, other);

    /// <summary>Temporarily swaps the column content (e.g., for the brightness formula panel);
    /// null: the thumbnail's settings again, as they were. What is being made is not touched, and the column is
    /// shown.</summary>
    public void ShowInstead(Control? other) {
        if (ReferenceEquals(instead, other)) return;
        styleList.Close();
        instead = other;
        LetGoOfKeys();
        side.Content = other ?? column;
        if (other != null && folded) Fold(false);
        Layouts.Renew(side);
        if (other == null) Dispatcher.UIThread.Post(() => Show(viewer.Status), DispatcherPriority.Background);
    }

    /// <summary>A thumbnail was saved (the request it was made for, whether it was one more, and what to say).</summary>
    public event Action<CoverRequest, string>? Saved;
    readonly CheckBox export = new() { Content = L.P("원본 화질 그림도 저장", "Save full-resolution picture too"), MinHeight = 24 };
    public event Action? Cancelled;

    public CoverPane(ViewerWindow viewer) {
        this.viewer = viewer;
        catalog = viewer.Catalog;
        column = new StackPanel { Spacing = 5, Margin = SideColumn.Around, Width = SideColumn.Inside };
        drawnNote.Text(CoverTexts.DrawnNote);
        column.Children.Add(drawnNote);
        // (The small grid itself is in the top that stays, above [Save]. What goes with it scrolls.)
        var peekHeading = Heading(CoverTexts.Peek);
        RenderOptions.SetBitmapInterpolationMode(peek, BitmapInterpolationMode.HighQuality);
        peekRest.Tick += (_, _) => { peekRest.Stop(); TakePeekScene(); };
        peek.Pressed += () => { if (!double.IsNaN(peekMs)) Engine?.GoToScene(peekMs); };
        column.Children.Add(stopRow);
        column.Children.Add(peekNote);
        otherRow = Row(Plain(CoverTexts.OtherPicture, CoverTexts.OtherPictureTip, () => _ = ChooseOther()));
        otherRow.Margin = new Thickness(0, 6, 0, 0);
        column.Children.Add(otherRow);

        // A video's scene comes first: it is chosen before the cut is (and stays in view on a small screen).
        column.Children.Add(sceneRows);
        playButton = Plain("", null, () => Engine?.Command("play"));
        playButton.Content = playWords;
        sceneRows.Children.Add(Heading(CoverTexts.Scene, top: 10));
        // (Their tips say the keys they have now: Words., 13.)
        sceneBackButton = Plain("", null, () => Engine?.Command("sceneBack"));
        sceneForwardButton = Plain("", null, () => Engine?.Command("sceneForward"));
        skipBackButton = Plain("←", null, () => Engine?.Command(SkipSlots.Ids[0].Back));
        skipForwardButton = Plain("→", null, () => Engine?.Command(SkipSlots.Ids[0].Forward));
        sceneBackButton.Content = backWords;
        sceneForwardButton.Content = forwardWords;
        sceneRows.Children.Add(Row(sceneBackButton, sceneForwardButton, skipBackButton, skipForwardButton));
        sharpSceneButton = Plain(SharpFrameTexts.CoverFindBtn, SharpFrameTexts.CoverFindTip, FindSharpestSceneHere);
        sharpSceneButton.Padding = new Thickness(8, 2, 8, 3);
        sharpSceneButton.MinHeight = 24;
        sharpSceneButton.FontSize = 11.5;
        sceneRows.Children.Add(Row(sceneTime, sharpSceneButton));
        sceneRows.Children.Add(sharpSceneNote);
        sceneRows.Children.Add(Row(playButton, Plain(CoverTexts.ChooseScene, CoverTexts.ChooseSceneTip, OpenScenePicker)));

        column.Children.Add(Heading(CoverTexts.Shape, top: 10));
        lockButton = Plain(CoverTexts.KeepShape, CoverTexts.KeepShapeTip, () => { if (Now is { } now) Engine?.FrameLock(!now.Locked); });
        wholeButton = Plain(CoverTexts.Whole, CoverTexts.WholeTip, () => Engine?.FrameWhole());
        oneCell = Plain("", null, () => Engine?.FrameFill(1));
        twoCells = Plain("", null, () => Engine?.FrameFill(2));
        threeCells = Plain("", null, () => Engine?.FrameFill(3));
        column.Children.Add(Row(lockButton, wholeButton));
        column.Children.Add(Row(oneCell, twoCells, threeCells));
        widthBox.Hint(CoverTexts.WidthBox);
        heightBox.Hint(CoverTexts.HeightBox);
        // Taken with Enter, or once the keyboard has left both boxes: not between typing the width and the height.
        shapeRow = Row(widthBox, Small(":"), heightBox);
        shapeRow.PropertyChanged += (_, e) => { if (e.Property == InputElement.IsKeyboardFocusWithinProperty && !shapeRow.IsKeyboardFocusWithin) TakeShape(); };
        foreach (var box in new[] { widthBox, heightBox }) {
            box.TextChanged += (_, _) => { if (box.IsFocused) shapeTyped = true; };
            box.KeyDown += (_, e) => {
                if (e.Key == Key.Enter) { TakeShape(); sink.Focus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { shapeTyped = false; sink.Focus(); e.Handled = true; }
            };
        }
        zoomButton = Plain(CoverTexts.ZoomWithFrame, CoverTexts.ZoomWithFrameTip, () => {
            if (Now is not { } now) return;
            Engine?.FrameStill(!now.Still);
            AppState.Remember("cropZoom", now.Still ? "1" : "0");
        });
        fitButton = Plain(CoverTexts.FitWindow, CoverTexts.FitWindowTip, () => Engine?.FrameFit());
        // Stage 2 fold: ratio boxes, zoom/fit, and position/size numbers.
        numbersButton = Plain("", null, () => { numberRows.IsVisible = !numberRows.IsVisible; if (numberRows.IsVisible) Layouts.Renew(numberRows); Words(); });
        column.Children.Add(Row(numbersButton));
        numberRows.Children.Add(shapeRow);
        numberRows.Children.Add(Row(zoomButton, fitButton));
        numberRows.Children.Add(Numbers(ViewerTexts.FromLeft, leftBox, 'x', ViewerTexts.FromTop, topBox, 'y'));
        numberRows.Children.Add(Numbers(ViewerTexts.BoxWidth, wideBox, 'w', ViewerTexts.BoxHeight, tallBox, 'h'));
        column.Children.Add(numberRows);

        column.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 2), Children = { Heading(CoverTexts.Rotation, bottom: 0), turnKeys } });
        // Stage 1: basic rotation (±90° and level line).
        var level = Plain("", ViewerTexts.LevelTip, () => Engine?.Command("levelLine"));
        level.Content = levelWords;
        column.Children.Add(Row(
            Plain("−90°", CoverTexts.RotateQuarterLeft, () => Engine?.FrameQuarter(-1)),
            Plain("+90°", CoverTexts.RotateQuarter, () => Engine?.FrameQuarter(1)),
            level));
        // Stage 2 fold: fine rotation (slider + ±0.1° + angle box). Auto-expands if angle != 0°.
        fineTurnButton = Plain("", null, () => { fineTurnTouched = true; fineTurnRows.IsVisible = !fineTurnRows.IsVisible; if (fineTurnRows.IsVisible) Layouts.Renew(fineTurnRows); Words(); });
        column.Children.Add(Row(fineTurnButton));
        // The turn's bar right under the heading: a row of its own, as wide as the column. The old app's (Crop.cs
        // RotationBar): -180° to +180° in tenths of a degree, and a press goes right there. It is never dropped for room, as
        // the adjustment lines' sliders are.
        turnSlider = new Slider {
            Classes = { "quiet" }, Minimum = -180, Maximum = 180, TickFrequency = CropFrame.RotationStep, IsSnapToTickEnabled = true,
            SmallChange = CropFrame.RotationStep, LargeChange = 1, Focusable = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, -6, 0, -4),
        };
        Tx.Follow(turnSlider, s => {
            ToolTip.SetTip(s, TextRules.KeepWords(CoverTexts.RotationBar.Now));
            Avalonia.Automation.AutomationProperties.SetName(s, CoverTexts.Rotation.Now);
        });
        turnSlider.ValueChanged += (_, e) => { if (!turnSyncing) SlideTurn(e.NewValue); };
        // (Taken on the way down through the column, so it is known before the bar moves to where it was pressed.)
        column.AddHandler(InputElement.PointerPressedEvent, (_, e) => {
            if (ReferenceEquals((e.Source as Visual)?.FindAncestorOfType<Slider>(includeSelf: true), turnSlider) && e.GetCurrentPoint(turnSlider).Properties.IsLeftButtonPressed) {
                turnSlider.Focus();
                turnHeld = true;
                turnBegins = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        turnSlider.AddHandler(InputElement.KeyDownEvent, (_, e) => {
            if (e.Key == Key.Escape) { sink.Focus(); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        turnSlider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => LetGoOfTurn(),
            Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        turnSlider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => LetGoOfTurn(),
            Avalonia.Interactivity.RoutingStrategies.Direct | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        fineTurnRows.Children.Add(turnSlider);
        turnBox.Hint(CoverTexts.RotationBox);
        Commit(turnBox, () => { if (Number((turnBox.Text ?? "").Trim().TrimEnd('°')) is { } typed) Engine?.FrameTurn(typed); });
        fineTurnRows.Children.Add(Row(Plain("−0.1°", CoverTexts.RotateLeft, () => Engine?.FrameTurnBy(-CropFrame.RotationStep)), turnBox,
            Plain("+0.1°", CoverTexts.RotateRight, () => Engine?.FrameTurnBy(CropFrame.RotationStep))));
        column.Children.Add(fineTurnRows);

        // Stage 2 fold: color & brightness adjustments. Auto-expands if any adjustment != 0.
        adjustFoldButton = Plain("", null, () => { adjustFoldTouched = true; adjustFoldRows.IsVisible = !adjustFoldRows.IsVisible; if (adjustFoldRows.IsVisible) Layouts.Renew(adjustFoldRows); Words(); });
        adjustFoldButton.Margin = new Thickness(0, 10, 0, 0);
        column.Children.Add(Row(adjustFoldButton));
        spotBar = new Making.SpotBar(on => Engine?.SetSpotMode(on), shape => Engine?.SetSpotShape(shape), feather => { if (!showing && IsOn) Engine?.SetSpotFeather(feather); },
            () => Engine?.DeleteSpot(), () => Engine?.UndoSpots(), () => sink.Focus(), 130, () => KeyNames.Of(AppState.Settings.ViewerKeys(), "recycle"));
        adjustFoldRows.Children.Add(spotBar);
        adjustFoldRows.Children.Add(AdjustLine(0, ViewerTexts.Brightness, -100, "darker", "brighter"));
        adjustFoldRows.Children.Add(AdjustLine(1, ViewerTexts.Contrast, -100, "contrastDown", "contrastUp"));
        adjustFoldRows.Children.Add(AdjustLine(2, ViewerTexts.Saturation, -100, "saturationDown", "saturationUp"));
        adjustFoldRows.Children.Add(AdjustLine(3, ViewerTexts.Temperature, -100, "cooler", "warmer"));
        adjustFoldRows.Children.Add(AdjustLine(4, ViewerTexts.Sharpness, 0, "sharpen"));
        // The bright areas, the dark areas and vibrance, folded.
        more = new Making.MoreLooks((field, name, least) => AdjustLine(field, name, least));
        adjustFoldRows.Children.Add(more);
        spotBar.Feather.Margin = new Thickness(0, 1, 16, 1);
        adjustFoldRows.Children.Add(spotBar.Feather);
        styleButton = Plain("", MovingTexts.LightStyleTip, PressStyle);
        styleButton.Content = styleWords;
        styleList = new Making.StyleList(to => Engine?.SetLightStyle(to)) { Owner = styleButton };
        autoButton = Plain("", ViewerTexts.AutoTip, () => Engine?.Command("autoAdjust"));
        autoButton.Content = autoWords;
        normalButton = Plain("", null, () => Engine?.Command("brightnessReset"));
        normalButton.Content = normalWords;
        adjustFoldRows.Children.Add(Row(autoButton, normalButton, styleButton));
        adjustFoldRows.Children.Add(styleList);
        column.Children.Add(adjustFoldRows);

        resetButton = Plain("", null, () => Engine?.FrameReset());
        resetButton.Margin = new Thickness(0, 12, 0, 0);
        column.Children.Add(Row(resetButton));
        side = SideColumn.Make(column);
        side.IsVisible = false;
        side.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) => WheelOverColumn(e), Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // The top of the column, over what scrolls: the title and the fold, [Save] as wide as the column, then a new file,
        // one more (while a thumbnail is changed) and cancel. How to drag the frame is in the guide, not on the screen.
        fileButton = Plain(CoverTexts.SaveAsFile, CoverTexts.SaveAsFileTip, SaveAsFile);
        moreButton = Plain(CoverTexts.OneMore, CoverTexts.OneMoreTip, () => Save(asNew: true));
        saveButton = Plain("", null, () => Save(asNew: false));
        saveButton.Classes.Add("chosen");
        saveButton.Content = saveWords;
        saveButton.MinHeight = 32;
        saveButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        saveButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        var cancel = Plain(CoverTexts.Cancel, CoverTexts.CancelTip, () => Cancelled?.Invoke());
        // Under them, for a video only: the clip range its thumbnail plays. Not in the folded strip.
        partButton = Plain("", null, TogglePart);
        partButton.Content = partWords;
        partButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        partButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        ToolTip.SetShowOnDisabled(partButton, true);
        Tx.Follow(partWords, w => w.Text = CoverTexts.Part.Now);
        band = new ClipPartBand(catalog);
        band.Moved += (from, to) => { partFrom = from; partSeconds = Math.Max(0.05, (to - from) / 1000); partTouched = true; };
        band.ResetAsked += () => {
            partFrom = null;
            partSeconds = AppState.Settings.Get(AppSettings.ClipSeconds);
            partTouched = true;
            band.Put(PartNow().From, PartNow().To);
        };
        band.CloseAsked += () => ShowBand(false);
        foldButton = SideColumn.FoldButton(() => Fold(true));
        heading.Margin = new Thickness(0);
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        // ✕ beside the fold: the same as [Cancel] and Esc, and its tip says that what was changed here goes. [Cancel] stays
        // where it is.
        closeButton = new Button { Classes = { "flat" }, MinWidth = 30, Padding = new Thickness(6, 2), Focusable = false, Content = "✕" };
        closeButton.Click += (_, _) => Cancelled?.Invoke();
        var titleRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(closeButton, Dock.Right);
        DockPanel.SetDock(foldButton, Dock.Right);
        titleRow.Children.Add(closeButton);
        titleRow.Children.Add(foldButton);
        titleRow.Children.Add(heading);
        // Fixed top section: title, grid preview, and [Save] button, followed by scrollable options.
        top = new StackPanel {
            Spacing = 6, Margin = new Thickness(SideColumn.Around.Left, 8, SideColumn.Around.Right, 8),
            Children = { titleRow, peekHeading, peek, saveButton, Row(fileButton, moreButton, cancel), export, partButton },
        };
        // A line under the top, so what scrolls under it (the turn's heading, say) is seen to go under it and not to be
        // covered by its buttons (saw that, in English most of all, where [Cancel] goes onto a second line).
        var topEdge = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = top };
        Making.MakingParts.Paint(topEdge, Border.BorderBrushProperty, "Line");
        open = new DockPanel { LastChildFill = true, IsVisible = false };
        DockPanel.SetDock(topEdge, Dock.Top);
        open.Children.Add(topEdge);
        open.Children.Add(side);
        // Folded: a thin strip at the right with the way back, and [Save] and [Cancel] as small pictures (their names and keys in
        // their tips).
        unfoldButton = SideColumn.FoldButton(() => Fold(false));
        foldedSave = Folder.Icons.Button(Folder.Icons.Check, CoverTexts.Save, () => Save(asNew: false));
        foldedCancel = Folder.Icons.Button(Folder.Icons.Close, CoverTexts.Cancel, () => Cancelled?.Invoke());
        foreach (var small in new[] { foldedSave, foldedCancel }) { small.Focusable = false; small.MinWidth = 30; small.Padding = new Thickness(6, 5); }
        foldedStrip = new StackPanel { Spacing = 6, Margin = new Thickness(4, 8, 4, 8), IsVisible = false, Children = { unfoldButton, foldedSave, foldedCancel } };
        holder = new Panel { Children = { sink, open, foldedStrip }, IsVisible = false };
        holder[!Panel.BackgroundProperty] = holder.GetResourceObservable("Panel").ToBinding();

        holder.AddHandler(InputElement.PointerPressedEvent, (_, e) => {
            if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) == null) LetGoOfKeys();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        Tx.Follow(side, _ => { if (!gone) Words(); });
        AppState.Follow(viewer, () => { if (!gone && IsOn) Words(); });
        viewer.StatusChanged += Show;
        viewer.SizeChanged += (_, e) => { if (e.WidthChanged) FitWidth(); };
        viewer.Closed += (_, _) => { gone = true; Off(); };
    }

    ViewerEngine? Engine => viewer.Engine;
    CoverNow? Now => viewer.Status.Cover;

    // ----- on and off -----

    /// <summary>The column is shown for this; the player is told by the window.</summary>
    public void On(CoverRequest made) {
        Off(tell: false);
        request = made;
        export.IsChecked = AppState.Settings.Get(AppSettings.CoverExport);
        hold = catalog.Guard.Take(made.Path, made.Existing?.Id ?? 0, "cover window");
        foldedByHand = false;
        numberRows.IsVisible = false;
        fineTurnTouched = false;
        fineTurnRows.IsVisible = made.Existing != null && Math.Abs(made.Existing.Rotation) > 0.01;
        adjustFoldTouched = false;
        adjustFoldRows.IsVisible = made.Existing != null && (!made.Existing.Adjust.IsIdentity || !made.Existing.Spots.IsEmpty);
        moreButton.IsVisible = made.Existing != null;
        otherRow.IsVisible = made.Outside;
        // The part begins as the thumbnail has it: its own, or from its scene for as long as it moves (the settings' length for a new one).
        partTouched = false;
        partFrom = made.Existing is { ClipFromMs: { } from } && !made.Outside ? from : null;
        partSeconds = made.Existing is { } had && !made.Outside ? catalog.ClipPartOf(had).Seconds : AppState.Settings.Get(AppSettings.ClipSeconds);
        drawnNote.IsVisible = made.Existing is { Drawings.IsEmpty: false };
        if (drawnNote.IsVisible) Dispatcher.UIThread.Post(() => { if (IsOn && request == made) Engine?.Say(CoverTexts.DrawnNote.Now); }, DispatcherPriority.Background);
        holder.IsVisible = true;
        folded = Narrow;
        peekMaker = new PeekMaker(PeekMade);
        peekAt = peekMs = double.NaN;
        peekTries = 0;
        peekFile = "";
        peek.Paint = PaintPeek;
        ShowFold();
        Words();
        Layouts.Renew(holder);
        Show(viewer.Status);
        Switched?.Invoke();
    }

    public void Off() => Off(tell: true);

    void Off(bool tell) {
        if (request == null) return;
        styleList.Close();
        if (instead != null) { instead = null; side.Content = column; }
        round++;
        request = null;
        peekRest.Stop();
        if (peekEngine != null) peekEngine.CoverMoved -= PeekMoved;
        peekEngine = null;
        peekMaker?.Close();
        peekMaker = null;
        peekPicture?.Dispose();
        peekPicture = null;
        peek.Paint = null;
        peek.CanPress = false;
        ForgetStops();
        hold?.Dispose();
        hold = null;
        picker?.Close();
        picker = null;
        sharpSceneCts?.Cancel();
        sharpSceneCts?.Dispose();
        sharpSceneCts = null;
        sharpSceneNote.IsVisible = false;
        sharpSceneNote.Text = "";
        sharpSceneButton.IsEnabled = true;
        scenes?.Dispose();
        scenes = null;
        // (A part that was set and not saved goes with what was being made: [Cancel] throws it away.)
        band.Close();
        partButton.Classes.Set("chosen", false);
        partTouched = false;
        partFrom = null;
        picking = false;
        working = false;
        LetGoOfTurn();
        turnSaid = null;
        LetGoOfKeys();
        side.IsVisible = open.IsVisible = foldedStrip.IsVisible = holder.IsVisible = false;
        if (tell) Switched?.Invoke();
    }

    bool Narrow => viewer.Bounds.Width / UiScale.Current < 760;

    void FitWidth() {
        if (IsOn && !foldedByHand && folded != Narrow) { folded = Narrow; ShowFold(); }
    }

    /// <summary>Folds the column away, or shows it again.</summary>
    public void Fold(bool fold) {
        foldedByHand = true;
        folded = fold;
        if (fold) Engine?.SetSpotMode(false);
        ShowFold();
    }

    public void ToggleFold() => Fold(!folded);

    void ShowFold() {
        bool shown = IsOn && !folded;
        if (shown != side.IsVisible) {
            if (!shown) { LetGoOfKeys(); styleList.Close(); }
            side.IsVisible = open.IsVisible = shown;
            if (shown) Layouts.Renew(open);
            if (shown) Dispatcher.UIThread.Post(() => Show(viewer.Status), DispatcherPriority.Background);
        }
        bool strip = IsOn && folded;
        if (foldedStrip.IsVisible != strip) { foldedStrip.IsVisible = strip; if (strip) Layouts.Renew(foldedStrip); }
        SideColumn.Show(foldButton, false, CoverTexts.ShowColumn, CoverTexts.FoldColumn);
        SideColumn.Show(unfoldButton, true, CoverTexts.ShowColumn, CoverTexts.FoldColumn);
    }

    // ----- the list of brightness types -----

    // [밝기 종류]: with the list chosen, it opens under the button (pressed again, it closes); else the next type, as before.
    void PressStyle() {
        if (AppState.Settings.LightList) {
            if (styleList.IsOpen) styleList.Close(); else OpenStyleList();
            return;
        }
        if (viewer.Status.Spot.Editing) Engine?.NextSpotStyle(); else Engine?.Command("brightnessStyle");
    }

    /// <summary>The 4 key with the list chosen: the list opens under [밝기 종류] while the column shows the thumbnail's settings (open
    /// already: the next row). False when the column is not there (folded, something else in it, no thumbnail being made): the list
    /// is never put over the picture, and the type goes on to the next, as before.</summary>
    public bool OpenStyleList() {
        if (!IsOn || folded || instead != null || !side.IsVisible) return false;
        if (!adjustFoldRows.IsVisible) { adjustFoldRows.IsVisible = true; Layouts.Renew(adjustFoldRows); UpdateFoldButtons(); }
        var status = viewer.Status;
        styleList.Open(status.Spot.Editing ? status.Spot.Style : status.Style);
        // (The keys come here, not to a number box: ↑ ↓, Enter, Esc and 1 to 5 are the list's.)
        if (viewer.FocusManager?.GetFocusedElement() is TextBox or Making.AdjustRow or Slider) sink.Focus();
        return true;
    }

    /// <summary>A key while the list is open: true when it was the list's.</summary>
    public bool StyleKey(KeyCode key, KeyMods mods, bool repeat) => styleList.Key(key, mods, repeat);

    /// <summary>A number box no longer holds the keyboard (what was typed in it is taken).</summary>
    public void LetGoOfKeys() {
        if (viewer.FocusManager?.GetFocusedElement() is TextBox or Making.AdjustRow or Slider) sink.Focus();
    }

    // ----- small parts -----

    static TextBox Box(double width) => new() { Classes = { "number" }, Width = width, MinWidth = 0, MinHeight = 28, Padding = new Thickness(7, 3), FontSize = 12.5, MaxLength = 8 };

    static TextBlock Heading(LocalText text, double top = 0, double bottom = 2) =>
        new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, top, 0, bottom) }.Text(text);

    static TextBlock Small(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0) };

    static Button Plain(LocalText label, LocalText? tip, Action click) {
        var button = Plain("", tip, click);
        button.Label(label);
        return button;
    }

    // (No button takes the keyboard: every key of the large view goes on working.)
    static Button Plain(string label, LocalText? tip, Action click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 28, MinWidth = 0, Padding = new Thickness(10, 3, 10, 4), FontSize = 12.5, Focusable = false, Content = label };
        if (tip != null) Tx.Follow(button, b => ToolTip.SetTip(b, TextRules.KeepWords(tip.Now)));
        button.Click += (_, _) => click();
        return button;
    }

    static WrapPanel Row(params Control[] parts) {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 5, LineSpacing = 5 };
        foreach (var part in parts) row.Children.Add(part);
        return row;
    }

    StackPanel Numbers(LocalText first, TextBox one, char oneIs, LocalText second, TextBox two, char twoIs) {
        var rows = new StackPanel { Spacing = 5 };
        foreach (var (name, box, kind) in new[] { (first, one, oneIs), (second, two, twoIs) }) {
            Commit(box, () => Engine?.FrameNumbers(kind == 'x' ? Number(box.Text) : null, kind == 'y' ? Number(box.Text) : null, kind == 'w' ? Number(box.Text) : null, kind == 'h' ? Number(box.Text) : null, kind));
            box.Hint(name);
            rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { FontSize = 12.5, Width = 76, VerticalAlignment = VerticalAlignment.Center }.Text(name), box, Small("%") } });
        }
        return rows;
    }

    static double? Number(string? text) {
        text = (text ?? "").Trim().TrimEnd('%').Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v) || double.TryParse(text, NumberStyles.Float, Inv, out v) ? v : null;
    }

    // A number box says its number on Enter or when the keyboard leaves it, and takes the old one back on Esc. With Enter,
    // Esc, and a press anywhere else the keys are the large view's again (the old app's ReturnKeys).
    void Commit(TextBox box, Action commit) {
        string before = "";
        box.GotFocus += (_, _) => before = box.Text ?? "";
        box.LostFocus += (_, _) => { if (!showing && IsOn && (box.Text ?? "") != before) commit(); Show(viewer.Status); };
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { before = box.Text ?? ""; commit(); sink.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = before; sink.Focus(); e.Handled = true; }
        };
    }

    // The old app's line: click it once and hold ← / →, or roll the wheel over it; ↑ / ↓ go to the next line, Esc ends, and
    // then the arrows are the video's again.
    Control AdjustLine(int field, LocalText name, int least, params string[] commands) {
        var line = new Making.AdjustRow(names, name, least, 100, value => { if (!showing && IsOn) Engine?.SetAdjust(field, value); }, commands) {
            Done = () => sink.Focus(), SliderFrom = 180, Margin = new Thickness(0, 1, 16, 1),
        };
        adjustLines.Add((field, line));
        return line;
    }

    // ----- what the buttons and boxes say -----

    void Words() {
        double cell = AppState.Settings.CellShape;
        oneCell.Content = CoverTexts.OneCell.Now;
        twoCells.Content = CoverTexts.TwoCells.Now;
        threeCells.Content = CoverTexts.ThreeCells.Now;
        ToolTip.SetTip(oneCell, TextRules.KeepWords(CoverTexts.CellsTip(1, cell)));
        ToolTip.SetTip(twoCells, TextRules.KeepWords(CoverTexts.CellsTip(2, cell)));
        ToolTip.SetTip(threeCells, TextRules.KeepWords(CoverTexts.CellsTip(3, cell)));
        // Two and three cells are offered only while wide covers take more cells.
        twoCells.IsVisible = threeCells.IsVisible = AppState.Settings.Get(AppSettings.WideTiles);
        heading.Text = (request?.Existing != null ? CoverTexts.ChangeTitle : CoverTexts.MakeTitle).Now;
        // The keys written in the column are the ones the commands have now.
        keys = AppState.Settings.ViewerKeys();
        // (On the accent color the key keeps the words' color: a pale one would not read there.)
        KeyWords.Write(saveWords, (request?.Existing != null ? CoverTexts.SaveChange : CoverTexts.Save).Now, KeyNames.Of(keys, "makeCover"), pale: false);
        // (The folded strip's pictures say their names and keys in their tips.)
        string saveName = (request?.Existing != null ? CoverTexts.SaveChange : CoverTexts.Save).Now, saveKey = KeyNames.Of(keys, "makeCover");
        ToolTip.SetTip(foldedSave, saveKey.Length > 0 ? saveName + " (" + saveKey + ")" : saveName);
        Avalonia.Automation.AutomationProperties.SetName(foldedSave, saveName);
        ToolTip.SetTip(foldedCancel, CoverTexts.Cancel.Now + " (Esc)");
        Avalonia.Automation.AutomationProperties.SetName(foldedCancel, CoverTexts.Cancel.Now);
        ToolTip.SetTip(closeButton, TextRules.KeepWords(CoverTexts.CloseTip.Now));
        Avalonia.Automation.AutomationProperties.SetName(closeButton, CoverTexts.CloseMaking.Now);
        ToolTip.SetTip(sceneBackButton, CoverTexts.PreviousScene.Now + KeyNames.InTip(keys, "sceneBack"));
        ToolTip.SetTip(sceneForwardButton, CoverTexts.NextScene.Now + KeyNames.InTip(keys, "sceneForward"));
        ToolTip.SetTip(skipBackButton, CoverTexts.SkipBack.Now + KeyNames.InTip(keys, SkipSlots.Ids[0].Back));
        ToolTip.SetTip(skipForwardButton, CoverTexts.SkipForward.Now + KeyNames.InTip(keys, SkipSlots.Ids[0].Forward));
        string SkipKey(string id, string arrow) {
            string key = KeyNames.Assigned(keys, id);
            return key == arrow ? arrow : arrow + KeyNames.Behind(key);
        }
        skipBackButton.Content = SkipKey(SkipSlots.Ids[0].Back, "←");
        skipForwardButton.Content = SkipKey(SkipSlots.Ids[0].Forward, "→");
        KeyWords.Write(backWords, "◀", KeyNames.Assigned(keys, "sceneBack"));
        KeyWords.Write(forwardWords, "▶", KeyNames.Assigned(keys, "sceneForward"));
        turnKeys.Text = KeyNames.Pair(keys, "turnLeft", "turnRight");
        KeyWords.Write(levelWords, ViewerTexts.LevelLine.Now, KeyNames.Of(keys, "levelLine"));
        names.Write();
        column.Width = SideColumn.Inside + names.Extra;
        // (The top is as wide as the column under it: its buttons go onto a second line rather than widen it.)
        top.Width = column.Width;
        UpdateFoldButtons();
        ToolTip.SetTip(partButton, TextRules.KeepWords((request is { Outside: true } ? CoverTexts.PartOutside : !catalog.CanMakeClips ? CoverTexts.PartCantMake : CoverTexts.PartTip).Now));
        SideColumn.Show(foldButton, false, CoverTexts.ShowColumn, CoverTexts.FoldColumn);
        SideColumn.Show(unfoldButton, true, CoverTexts.ShowColumn, CoverTexts.FoldColumn);
        Show(viewer.Status);
    }

    void UpdateFoldButtons() {
        numbersButton.Content = CoverTexts.RatioPositionNumbers.Now + (numberRows.IsVisible ? "  ▴" : "  ▾");
        fineTurnButton.Content = CoverTexts.FineRotation.Now + (fineTurnRows.IsVisible ? "  ▴" : "  ▾");
        adjustFoldButton.Content = CoverTexts.ColorBrightnessAdjust.Now + (adjustFoldRows.IsVisible ? "  ▴" : "  ▾");
    }

    static void Put(TextBox box, string text) { if (!box.IsFocused && box.Text != text) box.Text = text; }
    static void Say(ContentControl control, string text) { if (!Equals(control.Content, text)) control.Content = text; }

    void Show(ViewerStatus status) {
        if (gone || !IsOn || showing) return;
        showing = true;
        try {
            var now = status.Cover;
            bool on = now != null && !working;
            foreach (var button in new[] { saveButton, moreButton, fileButton, foldedSave }) if (button.IsEnabled != on) button.IsEnabled = on;
            if (side.IsEnabled != (now != null)) side.IsEnabled = now != null;
            if (now == null) { if (band.IsVisible) ShowBand(false); return; }
            bool motion = status.Motion && !request!.Outside;
            ShowPart(status, now);
            if (sceneRows.IsVisible != motion) { sceneRows.IsVisible = motion; if (motion) Layouts.Renew(sceneRows); }
            bool playing = status.Motion && !status.Paused;
            if (motion) KeyWords.Write(playWords, (playing ? ViewerTexts.Pause : ViewerTexts.Play).Now, KeyNames.Of(keys, "play"));
            // (The bar under the picture runs with the video; here the time is written when it stands still.)
            string words = playing ? CoverTexts.ScenePlaying.Now : CoverTexts.SceneTime.Format(TimeText.Stamp(status.PositionMs), TimeText.Length(status.DurationMs));
            if (sceneTime.Text != words) sceneTime.Text = words;
            bool canSharp = motion && request is { Outside: false } r && FileKinds.IsVideo(r.Path);
            if (sharpSceneButton.IsVisible != canSharp) sharpSceneButton.IsVisible = canSharp;
            if (!canSharp && sharpSceneNote.IsVisible) sharpSceneNote.IsVisible = false;
            ShowStops(now, motion, playing, status.PositionMs);
            // (While spots are drawn the lines are the chosen spot's, or what the next one begins with.)
            var spot = status.Spot;
            spotBar.Show(spot);
            // (The bright areas, the dark areas and vibrance are always the whole picture's.)
            foreach (var (field, line) in adjustLines) line.Show(SpotModel.Field(spot.Editing && field < 5 ? spot.Values : status.Adjust, field));
            more.Show(status.Adjust, spot.Editing);
            KeyWords.Write(styleWords, ViewerTexts.StyleButtonWords(spot.Editing ? spot.Style : status.Style), KeyNames.Of(keys, "brightnessStyle"));
            autoButton.IsEnabled = !spot.Editing || spot.Chosen;
            KeyWords.Write(autoWords, ((spot.Editing ? spot.CanUndoAuto : status.CanUndoAuto) ? ViewerTexts.Undo : ViewerTexts.Auto).Now, KeyNames.Of(keys, "autoAdjust"));
            KeyWords.Write(normalWords, (status.CanUndoLook ? ViewerTexts.Undo : ViewerTexts.AllNormal).Now, KeyNames.Of(keys, "brightnessReset"));
            Say(resetButton, (now.CanUndo ? Texts.Undo : Texts.Reset).Now);
            lockButton.Classes.Set("chosen", now.Locked);
            zoomButton.Classes.Set("chosen", !now.Still);
            if (fitButton.IsVisible != now.Still) fitButton.IsVisible = now.Still;
            WantPeek(status, now);
            if (now.Dragging) return;
            if (!shapeRow.IsKeyboardFocusWithin) {
                var (w, h) = CoverShapes.Numbers(now.Aspect);
                Put(widthBox, w);
                Put(heightBox, h);
            }
            // Auto-expand fine rotation or color/brightness fold when non-zero unless user manually folded it.
            bool foldsChanged = false;
            if (!fineTurnTouched && !fineTurnRows.IsVisible && Math.Abs(now.Turn) > 0.01) {
                fineTurnRows.IsVisible = true;
                Layouts.Renew(fineTurnRows);
                foldsChanged = true;
            }
            if (!adjustFoldTouched && !adjustFoldRows.IsVisible && (!status.Adjust.IsIdentity || spot.Count > 0 || spot.Editing)) {
                adjustFoldRows.IsVisible = true;
                Layouts.Renew(adjustFoldRows);
                foldsChanged = true;
            }
            if (foldsChanged) UpdateFoldButtons();
            ShowTurn(now.Turn);
            Put(leftBox, (now.Crop.X * 100).ToString("0.##", Inv));
            Put(topBox, (now.Crop.Y * 100).ToString("0.##", Inv));
            Put(wideBox, (now.Crop.Width * 100).ToString("0.##", Inv));
            Put(tallBox, (now.Crop.Height * 100).ToString("0.##", Inv));
            ShowPeek(now);
        } finally { showing = false; }
    }

    // ----- the turn's bar -----

    // (-0 is written 0.)
    static string Angle(double turn) => (turn == 0 ? 0 : turn).ToString("0.#", L.Culture) + "°";

    // An angle from the bar (a step of a pull, a notch of the wheel): the box says it at once, and the player is told. It draws only
    // the last one that has come (ViewerEngine.FrameSlide), so a quick pull never piles up turns.
    void SlideTurn(double value) {
        if (showing || !IsOn || Now == null) return;
        double to = CoverPlan.NormalTurn(value);
        if (to == 0) to = 0;
        turnSaid = to;
        turnSaidAt = Environment.TickCount64;
        if (!turnBox.IsFocused) turnBox.Text = Angle(to);
        Engine?.FrameSlide(to, turnBegins);
        turnBegins = false;
    }

    void LetGoOfTurn() { turnHeld = false; turnBegins = false; }

    void FindSharpestSceneHere() {
        if (!IsOn || request is not { Outside: false } req || !FileKinds.IsVideo(req.Path)) return;
        sharpSceneCts?.Cancel();
        sharpSceneCts?.Dispose();
        sharpSceneCts = new CancellationTokenSource();
        var ct = sharpSceneCts.Token;
        int myRound = round;
        string path = viewer.Status.MadeView ?? req.Path;
        double centerSec = Math.Max(0, viewer.Status.PositionMs / 1000.0);

        sharpSceneButton.IsEnabled = false;
        sharpSceneNote.Text = SharpFrameTexts.CoverSearching.Now;
        sharpSceneNote.IsVisible = true;

        _ = Task.Run(async () => {
            var (ffmpeg, ffprobe) = Ffmpeg.Find();
            if (ffmpeg == null) return null;
            return await SharpFrameEngine.FindSharpestAsync(
                ffmpeg, ffprobe, path, centerSec, includeFrames: false, stop: ct).ConfigureAwait(false);
        }, ct).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (gone || !IsOn || round != myRound) {
                if (t.IsCompletedSuccessfully) t.Result?.Dispose();
                return;
            }
            sharpSceneButton.IsEnabled = true;
            if (t.IsCanceled) return;
            if (!t.IsCompletedSuccessfully || t.Result == null) {
                sharpSceneNote.Text = SharpFrameTexts.CoverFindFailed.Now;
                sharpSceneNote.IsVisible = true;
                return;
            }
            using var res = t.Result;
            double deltaMs = res.BestTimeMs - res.CenterMs;
            if (Math.Abs(deltaMs) < 15.0 || res.ImprovementPercent < 0.5) {
                sharpSceneNote.Text = SharpFrameTexts.CoverAlreadyBest.Now;
            } else {
                Engine?.GoToScene(res.BestTimeMs);
                string secText = (Math.Abs(deltaMs) / 1000.0).ToString("0.00", Inv);
                string pctText = Math.Round(res.ImprovementPercent).ToString("0", Inv);
                sharpSceneNote.Text = deltaMs >= 0
                    ? SharpFrameTexts.CoverMovedAhead.Format(secText, pctText)
                    : SharpFrameTexts.CoverMovedBehind.Format(secText, pctText);
            }
            sharpSceneNote.IsVisible = true;
        }), TaskScheduler.Default);
    }

    // The bar and the box say the same angle, whatever turned it (the bar, the buttons, the box, A and S, a line drawn to level,
    // Ctrl+Z, [Undo]): the player's; while the bar is held, and until the player has caught up with it, the one the bar said last.
    void ShowTurn(double turn) {
        if (turnSaid is { } said) {
            if (turnHeld || Math.Abs(said - turn) > 0.05 && Environment.TickCount64 - turnSaidAt < 500) turn = said;
            else turnSaid = null;
        }
        Put(turnBox, Angle(turn));
        if (turnHeld || Math.Abs(turnSlider.Value - turn) < 0.001) return;
        turnSyncing = true;
        turnSlider.Value = turn;
        turnSyncing = false;
    }

    // The wheel on the bar turns the picture a tenth of a degree a notch only when the bar has been clicked (focused).
    // Otherwise the wheel passes straight through to the scroll viewer so scrolling never accidentally moves the slider.
    void WheelOverColumn(PointerWheelEventArgs e) {
        if (e.Delta.Y == 0) return;
        bool onBar = ReferenceEquals((e.Source as Visual)?.FindAncestorOfType<Slider>(includeSelf: true), turnSlider);
        if (!onBar || !turnSlider.IsKeyboardFocusWithin || !turnSlider.IsEffectivelyEnabled || !IsOn || Now == null) return;
        long now = Environment.TickCount64;
        e.Handled = true;
        // (A roll after a rest is a new one, for Ctrl+Z.)
        if (now - turnWheeled > 600) { wheelRest = 0; turnBegins = true; }
        turnWheeled = now;
        wheelRest += e.Delta.Y;
        int steps = (int)Math.Truncate(wheelRest);
        if (steps == 0) return;
        wheelRest -= steps;
        double from = turnSaid ?? turnSlider.Value;
        // (Setting the bar says it, as a step of a pull does.)
        turnSlider.Value = Math.Clamp(Math.Round(from / CropFrame.RotationStep + steps) * CropFrame.RotationStep, -180, 180);
    }

    // ----- the part the thumbnail moves in -----

    // Where the part is now, in ms of the video: from its start, or from the scene the video stands on.
    (double From, double To) PartNow() {
        double from = partFrom ?? viewer.Status.PositionMs;
        return (from, from + partSeconds * 1000);
    }

    // The button is there for a video only, and can be pressed where its few seconds can be made.
    void ShowPart(ViewerStatus status, CoverNow now) {
        bool video = request is { } made && FileKinds.IsVideo(made.Path) && status.Motion;
        bool can = video && !request!.Outside && catalog.CanMakeClips;
        if (partButton.IsVisible != video) partButton.IsVisible = video;
        if (partButton.IsEnabled != can) partButton.IsEnabled = can;
        if (!can) { if (band.IsVisible) ShowBand(false); return; }
        if (!band.IsVisible) return;
        // (The scene is the one the video stands on; while it plays it is not one yet.)
        if (status.Paused) {
            band.Scene(status.PositionMs);
            if (partFrom == null) band.Put(PartNow().From, PartNow().To);
        }
        band.Cut(now.Crop, now.Turn, status.Adjust, status.Spots, now.Dragging);
    }

    void TogglePart() => ShowBand(!band.IsVisible);

    void ShowBand(bool show) {
        if (!show) {
            band.Close();
            partButton.Classes.Set("chosen", false);
            return;
        }
        if (request is not { } made || Now is not { } now || !partButton.IsEnabled) return;
        LetGoOfKeys();
        var status = viewer.Status;
        var (from, to) = PartNow();
        band.Open(made.Path, status.PositionMs, from, to, now.Crop, now.Turn, status.Adjust, status.Spots);
        partButton.Classes.Set("chosen", true);
    }

    (double, double, bool, int, int, AppLanguage, double) peeked;

    // Drawn only when the frame (or the grid) is another one than it was drawn for.
    void ShowPeek(CoverNow now) {
        double cell = AppState.Settings.CellShape;
        bool wide = AppState.Settings.Get(AppSettings.WideTiles);
        // What is saved is the picture without what the frame holds beside it: that is what is shown, in the frame's cells.
        var plan = now.Plan.Inside();
        double picture = plan.Trimmed ? (double)plan.CutWidth / plan.CutHeight : 0;
        var key = (now.Aspect, cell, wide, plan.Width, plan.Height, L.Current, picture);
        if (key == peeked) return;
        peeked = key;
        // (Its picture comes a moment later, and brings the shape with it: until then the one before it stays as it is.)
        if (peekPicture == null) peek.Show(now.Aspect, cell, wide, picture);
        peek.InvalidateMeasure();
        var (span, fill) = GridPeek.Fit(now.Aspect, cell, wide);
        if (picture > 0) fill = GridRules.Shown(picture, cell * span);
        int percent = (int)Math.Round(fill * 100);
        string fits = span > 1 ? (span == 2 ? CoverTexts.PeekTwo : CoverTexts.PeekThree).Format(percent >= 99 ? 100 : percent)
            : percent >= 99 ? CoverTexts.PeekFills.Now : CoverTexts.PeekOne.Format(percent);
        peekNote.Text = TextRules.KeepWords(fits) + "\n" + CoverTexts.PeekSize.Format(plan.Width, plan.Height);
        PeeksForChecks++;
    }

    // ----- the picture in the small grid -----

    void WantPeek(ViewerStatus status, CoverNow now) {
        if (peekMaker is not { } maker || Engine is not { } engine || !side.IsVisible) return;
        if (!ReferenceEquals(peekEngine, engine)) {
            if (peekEngine != null) peekEngine.CoverMoved -= PeekMoved;
            peekEngine = engine;
            engine.CoverMoved += PeekMoved;
        }
        // As big as its room on the screen, in the screen's pixels.
        double dots = viewer.RenderScaling * UiScale.Current;
        dots /= 1 - GridRules.MostCut;   // (a little of it may lie past its cells)
        peekRoom = new PixelSize(Math.Max(1, (int)Math.Ceiling(peek.Bounds.Width * dots)), Math.Max(1, (int)Math.Ceiling(peek.Bounds.Height * dots)));
        if (peek.Bounds.Width > 0) maker.Ask(now, status.Adjust, status.Spots, peekRoom);
        // The scene: a photo's once; a video's where it stands still, never while it plays.
        bool still = request!.Outside || !status.Motion;
        // (Another picture came in its place: its own is read, and what is still on its way for the one before goes nowhere.)
        if (request.Outside && status.Item?.Path is { } on && on != peekFile) {
            if (peekFile.Length > 0) {
                maker.Close();
                peekMaker = maker = new PeekMaker(PeekMade);
                if (peek.Bounds.Width > 0) maker.Ask(now, status.Adjust, status.Spots, peekRoom);
            }
            peekFile = on;
            peekAt = double.NaN;
        }
        if (!still && !status.Paused) {
            // (Played on before it was read.)
            if (peekRest.IsEnabled) { peekRest.Stop(); peekAt = double.NaN; }
            return;
        }
        double at = still ? -1 : status.PositionMs;
        if (Math.Abs(at - peekAt) < 0.01) return;
        peekAt = at;
        peekTries = 0;
        peekRest.Stop();
        peekRest.Start();
    }

    // (On the player's worker: the frame is being dragged.)
    void PeekMoved(CoverNow now, AdjustValues look, AdjustSpots spots) => peekMaker?.Ask(now, look, spots, peekRoom);

    void TakePeekScene() {
        if (peekMaker is not { } maker || request is not { } made || Engine is not { } engine || viewer.Status is not { Item: { } item } status) return;
        if (status.Motion && !made.Outside && !status.Paused) { peekAt = double.NaN; return; }
        int mine = round;
        double at = peekAt;
        peekTries++;
        void Came(SkiaSharp.SKBitmap? picture) {
            if (picture != null) { maker.Scene(picture, double.NaN); return; }
            Dispatcher.UIThread.Post(() => {
                if (mine != round || gone || at != peekAt) return;
                // It could not be had just now (a move on its way, a busy drive). At last the plain box stands for it.
                if (peekTries < PeekTries) peekRest.Start();
                else if (peekPicture == null) { peek.Paint = null; peek.InvalidateVisual(); }
            });
        }
        if (made.Outside || !status.Motion) {
            string? ffmpeg = catalog.FfmpegPath;
            string file = item.Path;
            _ = catalog.Disk.Run(file, WorkRank.OnScreen, () => CoverRender.ReadPicture(file, ffmpeg, PeekLongest) is { } read ? CoverRender.NoLongerThan(read, PeekLongest) : null)
                .ContinueWith(task => Came(task.IsCompletedSuccessfully ? task.Result : null), TaskScheduler.Default);
        } else {
            double dots = viewer.RenderScaling * UiScale.Current;
            engine.CoverPicture(PeekLongest, (frame, keep) => {
                if (frame == null) { Came(null); return; }
                // (On a worker: the scene, and the same picture small.)
                var scene = CoverRender.NoLongerThan(CoverRender.FromFrame(frame), PeekLongest);
                Bitmap small;
                var (w, h) = StopSize(scene.Width, scene.Height);
                using (var made = scene.Resize(new SkiaSharp.SKImageInfo(Math.Max(1, (int)Math.Round(w * dots)), Math.Max(1, (int)Math.Round(h * dots)), SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque),
                    new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear))) small = ScreenBitmaps.From(made ?? scene);
                Dispatcher.UIThread.Post(() => {
                    if (mine != round || gone) { scene.Dispose(); small.Dispose(); return; }
                    SceneCame(maker, scene, new Stop(frame.TimeMs, small), keep);
                });
            });
        }
    }

    void PaintPeek(DrawingContext context, Rect room) {
        if (peekPicture is not { } picture) return;
        context.FillRectangle(Brushes.Black, room);
        context.DrawImage(picture, new Rect(picture.Size), room);
    }

    void PeekMade(Bitmap picture, CoverNow now, double ms) {
        if (gone || !IsOn) { picture.Dispose(); return; }
        var old = peekPicture;
        peekPicture = picture;
        // (The plain box stood for it after the first scene could not be read: with a picture it is drawn again.)
        peek.Paint = PaintPeek;
        peekMs = ms;
        peek.CanPress = !double.IsNaN(ms);
        var plan = now.Plan.Inside();
        peek.Show(now.Aspect, AppState.Settings.CellShape, AppState.Settings.Get(AppSettings.WideTiles), plan.Trimmed ? (double)plan.CutWidth / plan.CutHeight : 0);
        peek.InvalidateVisual();
        old?.Dispose();
    }

    // ----- the scenes the video was stopped on -----

    // A scene and its moment: exactly the one that stood on screen, to go back to.
    sealed class Stop(double ms, Bitmap picture) {
        public readonly double Ms = ms;
        public readonly Bitmap Picture = picture;
        public Button? Tile;
        public bool Same(double other) => Math.Abs(Ms - other) < 1;
    }

    // In a row at the top of what scrolls: the scene the column was opened with, always, and the others as they came. It
    // takes no room until there are two to choose between (since the small grid went up into the top that stays, the
    // empty row it kept stood as a blank line over a video's settings).
    const double StopWide = 51, StopTall = 40, StopGap = 4;
    readonly StackPanel stopRow = new() { Orientation = Orientation.Horizontal, Spacing = StopGap, IsVisible = false, Opacity = 0, IsHitTestVisible = false, ClipToBounds = true };
    readonly List<Stop> stops = new();
    // What is to come into the row as soon as the video stands still: nothing is drawn while it plays.
    readonly List<Stop> held = new();
    // The scene that was read last.
    Stop? latest;

    static (double Width, double Height) StopSize(double width, double height) {
        double fit = Math.Min(StopWide / Math.Max(1, width), StopTall / Math.Max(1, height));
        return (Math.Max(8, width * fit), Math.Max(8, height * fit));
    }

    // (On the screen thread. Read while the video stood still; it may play again by now.)
    void SceneCame(PeekMaker maker, SkiaSharp.SKBitmap scene, Stop stop, bool keep) {
        if (viewer.Status is { Motion: true, Paused: false } status) {
            scene.Dispose();
            peekAt = double.NaN;
            if (keep || status.Cover?.LeftMs is { } left && stop.Same(left)) held.Add(stop); else stop.Picture.Dispose();
            return;
        }
        maker.Scene(scene, stop.Ms);
        var before = latest;
        latest = stop;
        if (before != null && !stops.Contains(before) && !held.Contains(before)) before.Picture.Dispose();
        if (keep) Keep(stop);
        MarkStops(stop.Ms);
    }

    void Keep(Stop stop) {
        if (stops.Any(s => s.Same(stop.Ms))) { if (!ReferenceEquals(stop, latest) && !stops.Contains(stop)) stop.Picture.Dispose(); return; }
        var tile = new Button { Classes = { "plain" }, Padding = new Thickness(1), CornerRadius = new CornerRadius(3), MinWidth = 0, MinHeight = 0, Focusable = false, Cursor = new Cursor(StandardCursorType.Hand), VerticalAlignment = VerticalAlignment.Top };
        var (w, h) = StopSize(stop.Picture.PixelSize.Width, stop.Picture.PixelSize.Height);
        tile.Content = new Image { Source = stop.Picture, Width = w - 4, Height = h - 4, Stretch = Stretch.Fill };
        ToolTip.SetTip(tile, TimeText.Stamp(stop.Ms));
        tile.Click += (_, _) => Engine?.GoToScene(stop.Ms);
        stop.Tile = tile;
        stops.Add(stop);
        stopRow.Children.Add(tile);
        // With no more room the first stays, and the oldest after it goes.
        int most = Math.Max(2, (int)((column.Width + StopGap) / (w + StopGap)));
        while (stops.Count > most) {
            var old = stops[1];
            stops.RemoveAt(1);
            stopRow.Children.RemoveAt(1);
            if (!ReferenceEquals(old, latest)) old.Picture.Dispose();
        }
        bool seen = stops.Count > 1;
        stopRow.Opacity = seen ? 1 : 0;
        stopRow.IsHitTestVisible = seen;
        if (stopRow.IsVisible != seen) stopRow.IsVisible = seen;
    }

    void MarkStops(double ms) { foreach (var stop in stops) stop.Tile?.Classes.Set("chosen", stop.Same(ms)); }

    void ShowStops(CoverNow now, bool motion, bool playing, double at) {
        bool seen = motion && stops.Count > 1;
        if (stopRow.IsVisible != seen) stopRow.IsVisible = seen;
        if (!motion) return;
        double tall = StopSize(now.Width, now.Height).Height;
        if (Math.Abs(stopRow.Height - tall) > 0.1 || double.IsNaN(stopRow.Height)) stopRow.Height = tall;
        if (playing) {
            // Played on from a scene that was come to by steps: that one is kept too.
            if (now.LeftMs is { } left && latest is { } last && last.Same(left) && !stops.Any(s => s.Same(left)) && !held.Any(s => s.Same(left))) held.Add(last);
            return;
        }
        if (held.Count > 0) {
            foreach (var stop in held) Keep(stop);
            held.Clear();
        }
        MarkStops(at);
    }

    void ForgetStops() {
        foreach (var stop in stops.Concat(held).Append(latest).OfType<Stop>().Distinct().ToList()) stop.Picture.Dispose();
        stops.Clear();
        held.Clear();
        latest = null;
        stopRow.Children.Clear();
        stopRow.Opacity = 0;
        stopRow.IsHitTestVisible = false;
        stopRow.IsVisible = false;
    }

    readonly WrapPanel shapeRow;
    bool shapeTyped;

    void TakeShape() {
        bool typed = shapeTyped;
        shapeTyped = false;
        if (typed && !showing && IsOn) ShapeTyped();
        Show(viewer.Status);
    }

    void ShapeTyped() {
        double typed = CoverShapes.FromNumbers(widthBox.Text, heightBox.Text);
        if (typed > 0) Engine?.FrameAspect(typed);
    }

    // ----- the list of scenes -----

    // The scenes come from a player of their own, there only while the list is open.
    void OpenScenePicker() {
        if (picker is { IsVisible: true }) { picker.Activate(); return; }
        var status = viewer.Status;
        if (picking || request == null || status.Cover == null || !status.Motion) return;
        picking = true;
        Engine?.SetPaused(true);
        int mine = round;
        string path = request.Path;
        string? ffprobe = catalog.FfprobePath;
        _ = catalog.Disk.Run(path, WorkRank.OnScreen, () => ScenePeek.Open(path, ffprobe)).ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() => {
            var made = task.IsCompletedSuccessfully ? task.Result : null;
            if (gone || mine != round) { made?.Dispose(); return; }
            picking = false;
            if (made == null) { Engine?.Say(CoverTexts.CouldNotRead.Now); return; }
            scenes = made;
            var now = viewer.Status;
            double step = Math.Max(made.FrameMs, AppState.Settings.Get(AppSettings.SceneStep));
            picker = ScenePickerWindow.Choose(viewer, made, now.PositionMs, now.DurationMs, step, now.Adjust, now.Cover is { Framed: true } framed ? (framed.Crop, framed.Turn) : null, ms => {
                if (gone || !IsOn) return;
                if (latest is { } there && there.Same(ms)) Keep(there);
                Engine?.GoToScene(ms, keeps: true);
            });
            var window = picker;
            window.Closed += (_, _) => {
                if (ReferenceEquals(scenes, made)) scenes = null;
                if (ReferenceEquals(picker, window)) picker = null;
                made.Dispose();
            };
        }), TaskScheduler.Default);
    }

    // ----- another picture made outside -----

    bool choosing;

    // Where the records keep the picture of the thumbnail that is being changed; "" when there is none.
    string KeptPicture(CoverRequest made) => made.Existing is { IsOutside: true } e ? PathText.Join(catalog.Paths.CoverFolder(e.Id), e.OutsidePicture) : "";

    async Task ChooseOther() {
        LetGoOfKeys();
        if (request is not { Outside: true } made || working || choosing || Now == null || viewer.Status.Item is not { } on) return;
        int mine = round;
        choosing = true;
        try {
            // It opens where the picture that is on came from. (The folder the records keep a thumbnail's in is nobody's to look into:
            // Windows opens the one it had open last.) Whether it is there is asked behind: its drive may be asleep.
            string folder = PathText.Same(on.Path, KeptPicture(made)) ? "" : PathText.Parent(on.Path) ?? "";
            var windows = viewer.StorageProvider;
            Avalonia.Platform.Storage.IStorageFolder? start = null;
            if (folder.Length > 0) {
                var asked = Task.Run(() => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetFolderFromPathAsync(windows, folder.EndsWith(':') ? folder + "\\" : folder));
                if (await Task.WhenAny(asked, Task.Delay(1500)) == asked) start = await asked;
            }
            if (gone || mine != round) return;
            var picked = await windows.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions {
                Title = CoverTexts.OutsidePick.Now, AllowMultiple = false, SuggestedStartLocation = start,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType(CoverTexts.OutsideKinds.Now) { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp"] }],
            });
            string? path = picked.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) : null;
            if (gone || mine != round || string.IsNullOrEmpty(path)) return;
            await TakeOther(path, mine);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { choosing = false; }
    }

    // Read once behind before the one that is on gives its place: one that can't be read changes nothing.
    async Task TakeOther(string path, int mine) {
        string? ffmpeg = catalog.FfmpegPath, ffprobe = catalog.FfprobePath;
        Busy(true);
        bool reads = false;
        try {
            reads = await catalog.Disk.Run(path, WorkRank.OnScreen, () => {
                if (CoverRender.SizeOf(path, ffmpeg, ffprobe) == null) return false;
                using var read = CoverRender.ReadPicture(path, ffmpeg, 256);
                return read != null;
            });
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        if (gone || mine != round) return;
        Busy(false);
        if (!reads) Engine?.Say(CoverTexts.OtherUnread.Now);
        else Engine?.OtherPicture(new ViewerItem(path, PathText.NameOf(path), MediaKind.Photo, 0) { OnePicture = true });
    }

    // ----- saving -----

    CoverDraft Draft(CoverRequest made, CoverShot shot, bool asNew) => new() {
        Path = made.Path, File = made.File, CaseExact = made.CaseExact,
        CoverId = asNew ? 0 : made.Existing?.Id ?? 0,
        SceneMs = shot.SceneMs, Crop = shot.Crop, Rotation = shot.Turn, Adjust = shot.Adjust, Spots = shot.Spots,
        // The picture it was cut from, which is kept with it; "" where the thumbnail that is changed keeps that one already. (A new
        // cover cut from the picture an outside cover keeps: that picture is kept with the new one too.)
        OutsideFile = !made.Outside || !asNew && PathText.Same(shot.Path, KeptPicture(made)) ? "" : shot.Path,
        Frame = shot.Frame, DurationMs = shot.DurationMs,
        // The part its few seconds move in, when it was set here or the thumbnail had one; else as it was.
        ClipSeconds = made.Outside || !partTouched && partFrom == null ? null : partSeconds,
        ClipFromMs = made.Outside || !partTouched && partFrom == null ? null : partFrom,
    };

    /// <summary>Saves what is in the frame; the answer says whether it was written.</summary>
    public void Save(bool asNew, Action<bool>? answer = null) {
        var engine = Engine;
        LetGoOfKeys();
        if (request is not { } made || engine == null || working || Now == null) { answer?.Invoke(false); return; }
        bool change = made.Existing != null && !asNew;
        bool together = export.IsChecked == true;
        int mine = round;
        Busy(true);
        engine.CoverScene(made.Outside, shot => {
            // On a worker: the cover is made behind.
            (shot == null ? Task.FromResult(new CoverOutcome(null, "no scene")) : catalog.SaveCover(Draft(made, shot, asNew) with { Export = together })).ContinueWith(task => {
                var outcome = task.IsCompletedSuccessfully ? task.Result : new CoverOutcome(null, task.Exception?.GetBaseException().Message ?? "");
                string says = (!outcome.Made ? CoverTexts.CouldNotMake : change ? CoverTexts.Changed : asNew ? CoverTexts.MadeMore : CoverTexts.Made).Now;
                engine.CoverTaken(says, outcome.Made);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    LastOutcomeForChecks = outcome;
                    if (mine == round && !gone) Busy(false);
                    answer?.Invoke(outcome.Made);
                    // One more cover: the column stays, for the next one. Otherwise the work is done.
                    if (outcome.Made && !asNew && answer == null) Saved?.Invoke(made, says);
                });
            }, TaskScheduler.Default);
        });
    }

    public void SaveAsFile() {
        var engine = Engine;
        LetGoOfKeys();
        if (request is not { } made || engine == null || working || Now == null) return;
        int mine = round;
        Busy(true);
        engine.CoverScene(made.Outside, shot => {
            // (A new file is not a thumbnail: what is not saved stays not saved.)
            (shot == null ? Task.FromResult<(string?, bool)>((null, false)) : catalog.SaveNewFile(Draft(made, shot, asNew: true))).ContinueWith(task => {
                var (file, elsewhere) = task.IsCompletedSuccessfully ? task.Result : (null, false);
                engine.CoverTaken(file == null ? CoverTexts.FileNotSaved.Now : (elsewhere ? CoverTexts.FileSavedElsewhere : CoverTexts.FileSaved).Format(PathText.NameOf(file)), false);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    LastFileForChecks = file;
                    if (file != null) Shell.SavedNotice.Tell(file, elsewhere, reveal: true);
                    if (mine == round && !gone) Busy(false);
                });
            }, TaskScheduler.Default);
        });
    }

    void Busy(bool on) {
        working = on;
        Show(viewer.Status);
    }

    // For the checks.
    internal CoverOutcome? LastOutcomeForChecks { get; private set; }
    internal string? LastFileForChecks { get; private set; }
    internal int PeeksForChecks { get; private set; }
    internal bool PeekPictureForChecks => peekPicture != null;
    internal ScenePickerWindow? PickerForChecks => picker;
    internal void OpenPickerForChecks() => OpenScenePicker();
    /// <summary>The moments of the scenes in the row under the small grid, and presses on it and on one of them.</summary>
    internal IReadOnlyList<double> StopsForChecks => stops.Select(s => s.Ms).ToList();
    internal void PressPeekForChecks() { if (!double.IsNaN(peekMs)) Engine?.GoToScene(peekMs); }
    internal void PressStopForChecks(double ms) => stops.First(s => s.Same(ms)).Tile!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    internal ScrollViewer SideForChecks => side;
    internal void ShowNumbersForChecks() { numberRows.IsVisible = true; Words(); }
}
