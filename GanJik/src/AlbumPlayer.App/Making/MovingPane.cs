using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Making;

/// <summary>What making a moving picture begins with.</summary>
public sealed record MovingStart {
    public required string Path { get; init; }
    public double PositionMs { get; init; }
    public Part? Part { get; init; }
    public AdjustValues Adjust { get; init; }
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public CropFraction Crop { get; init; } = CropFraction.Whole;
    public double Turn { get; init; }
}

/// <summary>
/// "Make a GIF": a strip of scenes around the moment it was opened at to drag a start and an end on, start and
/// end times that can be nudged, speed and play style, and a preview. The old app's window (MotionWindow in
/// LoveMyShelf\src\Motion.cs) part by part; what is only in this program (the frame that is cut out, the sound, the
/// biggest size of the options) is put in the same shape. It stands in a large view, where the video
/// was (Viewer\ViewerWindow.Moving.cs), or in one that was opened for it from the album.
///
/// The preview plays scenes read from the original at a fixed step; the file itself is made, behind, when the person
/// asks for it (or after every change, when the options say so), and [Make] ends this and goes on behind.
///
/// Its keys are the window's it stands in while it is there. It says when it is done (<see cref="Done"/>), and whoever shows
/// it takes it out and has it let go of everything (<see cref="LetGo"/>).
/// </summary>
public sealed partial class MovingPane : Panel {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly Catalog catalog;
    readonly MovingStart start;
    readonly Window? owner;
    readonly StripModel model = new();
    readonly SceneStrip strip;
    readonly PreviewStage stage = new();
    readonly CancellationTokenSource lifetime = new();
    // Takes the keyboard from a box, so the keys are the window's again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly HashSet<PhysicalKey> down = new();
    // Keys that were down in the large view when it opened this (the key that opened it, still held): theirs until they are
    // let go, so a key held a little long does nothing here (its [ would move the start of the part). Let go here or in one
    // of the large view's small windows, this hears of it; let go while another program had the keyboard, it is found out
    // when the window has the keyboard again (no key is down then).
    readonly HashSet<PhysicalKey> carried = new();
    internal static Func<bool>? KeysDownForChecks { get; set; }
    ScenePeek? scenes, exactScenes;
    MovingOptions options;
    CropFraction crop = CropFraction.Whole;
    // The spots adjusted on their own, as parts of the original's upright picture: they are this file's, and not remembered.
    AdjustSpots spots => adjust.Spots.Kept;
    double turn, sourceRate, frameMs, cutPixels, atMs = double.NaN;
    string? untagged;
    int width = 16, height = 9, round;
    bool ready, gone, fromPart, ownLimit, unreadable;

    static readonly List<MovingPane> open = new();   // screen thread only

    /// <summary>Is a moving picture being put together, anywhere, from a file that fits?</summary>
    internal static bool AnyOn(Func<string, bool> fits) => open.Any(p => fits(p.start.Path));

    /// <summary>The file it is for.</summary>
    public string Path => start.Path;
    /// <summary>It is done with ([Make], [Cancel], Esc): whoever shows it takes it out.</summary>
    public event Action? Done;
    void Close() => Done?.Invoke();

    /// <summary>The window it stands in.</summary>
    internal AppWindow? Shell { get; private set; }

    /// <summary>The keys that are down, and whether the key that came last was one that repeats by itself.</summary>
    internal IReadOnlyCollection<PhysicalKey> KeysDown => [.. down, .. carried];
    internal bool Repeats { get; private set; }
    /// <summary>[Make] was pressed: the file is being made behind.</summary>
    internal bool Began { get; private set; }

    /// <summary>A key was let go in a small window of the large view (while that window still had the keyboard).</summary>
    internal void Released(PhysicalKey key) => carried.Remove(key);

    // The large view the part was marked in.
    readonly ViewerWindow? partGiver;
    // A part that lies farther from the scene than this was marked for something else.
    const double PartNearMs = 2000;

    // Opened from a folder window, any large view that shows this file gives the part that is marked in it.
    static (MovingStart Start, ViewerWindow? Giver) AskPart(Window? owner, MovingStart start) {
        if (owner is ViewerWindow mine) {
            // (Its own part too only when the scene is in it or near it: one that lies farther off was marked for something
            // else, and the window opens around the scene. The old app's Viewer.GivePart.)
            if (start.Part is { } part && part.EndMs > part.StartMs && start.PositionMs >= part.StartMs - PartNearMs && start.PositionMs <= part.EndMs + PartNearMs) return (start, mine);
            return (start with { Part = null }, null);
        }
        if (start.Part != null) return (start, null);
        foreach (var view in ViewerWindows.Open_)
            if (view.Status is { Item: { } item, PartStartMs: { } from, PartEndMs: { } to } && to > from && PathText.Same(item.Path, start.Path) && start.PositionMs >= from - PartNearMs && start.PositionMs <= to + PartNearMs)
                return (start with { Part = new Part(from, to) }, view);
        return (start, null);
    }

    /// <param name="owner">Who it was asked from: a large view, a folder window, or nobody.</param>
    /// <param name="held">The keys that are down in the window it is opened from, right now.</param>
    public MovingPane(Window? owner, Catalog catalog, MovingStart start, IEnumerable<PhysicalKey>? held = null) {
        if (held != null) carried.UnionWith(held);
        (start, partGiver) = AskPart(owner, start);
        this.catalog = catalog;
        this.start = start;
        this.owner = owner;
        // The choices stay as last used; speed and play style start fresh each time: 1×, whatever speed the video was watched
        // at (the old app's MotionWindow: speed=1. Watched at 2×, it made a 2× GIF).
        options = MovingOptions.Parse(AppState.Settings.Ui("moving"), Catalog.MovingFromSettings()) with { Speed = 1, Play = MovingPlay.Forward, Text = "" };
        // A size typed in this window is the window's own and stays so ("0" typed here too: no limit). Without one it is
        // the options'. (What was remembered before the options had it: more than 0 was typed, 0 was not.)
        string own = AppState.Settings.Ui("movingOwnLimit");
        ownLimit = own.Length > 0 ? own == "1" : options.LimitMb > 0 && AppState.Settings.Ui("moving").Length > 0;
        if (!ownLimit) options = options with { LimitMb = AppState.Settings.Get(AppSettings.MovingLimit) };
        options = options.Clamped();
        strip = new SceneStrip(model) { ExactWaits = () => preparing >= 0 || draftFilling, PictureHeight = AppState.Settings.Get(AppSettings.MovingStripHeight) };
        model.SceneMs = AppState.Settings.Get(AppSettings.SceneStep);
        crop = start.Crop.IsEmpty ? CropFraction.Whole : start.Crop;
        turn = start.Turn;

        BuildChoices();
        BuildLayout();
        Tx.Follow(this, w => w.Words());
        AppState.Follow(this, SettingsChanged);
        AttachedToVisualTree += (_, _) => Enter();
        DetachedFromVisualTree += (_, _) => Leave();

        strip.Pressed += () => { UpdateChips(); SetStatus(); };
        strip.Dragged += () => { UpdateChips(); UpdateSummary(); };
        strip.Released += held => {
            if (held is StripModel.StartHandle or StripModel.EndHandle) PartChanged();
            else if (held == StripModel.Panning) { _ = ShowDraft(draftOwed); SetStatus(); }
        };
        strip.DoubleClicked += PartChanged;
        strip.Settled += () => { _ = ShowDraft(draftOwed); SetStatus(); };
        strip.Asked += ms => Look(ms);
        strip.Pointed += PointAt;
        strip.Near = ms => draft?.Near(ms);
        stage.Shown += index => {
            if (stage.Frames is { } frames && index < frames.Times.Length) { atMs = frames.Times[index]; strip.MarkAnywhere = false; strip.PlayAt(atMs); }
        };
        stage.Text.Moving += (x, y) => { options = (options with { TextX = x, TextY = y }).Clamped(); textX.Put(Math.Round(x * 1000) / 10); textY.Put(Math.Round(y * 1000) / 10); };
        stage.Text.Moved += () => { UpdateLook(); Changed(); };
        prepareSoon.Tick += (_, _) => {
            prepareSoon.Stop();
            if (!AutoMake) { SetStatus(); return; }
            // The file waits while a handle is held or the scenes are still being read, so it never slows down what the
            // person is doing right now. It looks again shortly.
            if (model.Dragging != StripModel.None || cropHost != null || draftFilling) { prepareSoon.Interval = TimeSpan.FromMilliseconds(200); prepareSoon.Start(); return; }
            _ = Prepare();
        };
        open.Add(this);
        ShowAll();
        SetStatus();
        Begin();
    }

    // In a window: its keys are this one's first, wherever in it the keyboard is.
    void Enter() {
        if (TopLevel.GetTopLevel(this) is not AppWindow window || gone) return;
        Shell = window;
        window.AddHandler(KeyDownEvent, KeysFirst, RoutingStrategies.Tunnel);
        window.AddHandler(KeyUpEvent, KeyLetGo, RoutingStrategies.Tunnel, true);
        window.Deactivated += ShellLeft;
        window.Activated += ShellBack;
        ShellBack(window, EventArgs.Empty);
        // (Its words are measured once everything in it is in the window.)
        Dispatcher.UIThread.Post(() => { if (gone || Shell == null) return; Words(); Fit(); if (ready) TakeKeys(); }, DispatcherPriority.Loaded);
    }

    void Leave() {
        if (Shell is not { } window) return;
        Shell = null;
        window.RemoveHandler(KeyDownEvent, KeysFirst);
        window.RemoveHandler(KeyUpEvent, KeyLetGo);
        window.Deactivated -= ShellLeft;
        window.Activated -= ShellBack;
    }

    void KeyLetGo(object? sender, KeyEventArgs e) { down.Remove(e.PhysicalKey); carried.Remove(e.PhysicalKey); }
    void ShellLeft(object? sender, EventArgs e) => down.Clear();
    void ShellBack(object? sender, EventArgs e) { if (carried.Count > 0 && !(KeysDownForChecks?.Invoke() ?? AlbumPlayer.Windows.WindowTools.AnyKeyDown())) carried.Clear(); }

    /// <summary>It is over: what is being read or made is stopped, and everything it holds is let go of.</summary>
    public void LetGo() {
        if (gone) return;
        gone = true;
        open.Remove(this);
        lifetime.Cancel();
        draftWork?.Cancel();
        prepareWork?.Cancel();
        prepareSoon.Stop();
        Keep();
        stage.Stop();
        strip.Forget();
        cropSurface?.Show(null);
        draftFrames?.Dispose();
        draftFrames = null;
        realFrames?.Dispose();
        realFrames = null;
        draft?.Dispose();
        draft = null;
        // The second player first: it reads what the first one holds.
        exactScenes?.Dispose();
        exactScenes = null;
        scenes?.Dispose();
        scenes = null;
        // A file that was only made to look at goes, except the one handed to [Make].
        if (prepared is { Made: true } file && !handedOver) { string path = file.File; Task.Run(() => MovingMaker.Delete(path)); }
    }

    // What the options say is not kept as the window's own.
    void Keep() {
        AppState.Remember("moving", (ownLimit ? options : options with { LimitMb = 0 }).ToStored());
        AppState.Remember("movingOwnLimit", ownLimit ? "1" : "0");
    }

    // ----- reading the file -----

    static bool HighRate => AppState.Settings.Get(AppSettings.MovingHighRate);
    static bool LargeSide => AppState.Settings.Get(AppSettings.MovingLargeSide);
    static bool AutoMake => AppState.Settings.Get(AppSettings.MovingReal) == AppSettings.MovingAuto;
    static double StripMs => AppState.Settings.Get(AppSettings.MovingStripSeconds) * 1000.0;
    static double AroundMs => AppState.Settings.Get(AppSettings.MovingAround) * 1000;

    void Begin() {
        string path = start.Path;
        string? ffprobe = catalog.FfprobePath;
        // At first the strip is there with its ends, and gets its pictures when the file has been looked at.
        model.Open(start.PositionMs, StripMs, AroundMs);
        _ = catalog.Disk.Run(path, WorkRank.OnScreen, () => {
            var peek = ScenePeek.Open(path, ffprobe);
            if (peek == null) return (null, 0.0, (string?)null);
            double rate = peek.FrameMs > 0 ? 1000 / peek.FrameMs : ffprobe == null ? 0 : Ffmpeg.PicturesASecond(ffprobe, path);
            return ((ScenePeek?)peek, rate, peek.Moving != null ? null : catalog.Untagged(path));
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var (peek, rate, colors) = task.IsCompletedSuccessfully ? task.Result : (null, 0, null);
            if (gone) { peek?.Dispose(); return; }
            if (peek == null || peek.DurationMs <= 0 || catalog.FfmpegPath == null) { peek?.Dispose(); unreadable = true; SetStatus(); return; }
            scenes = peek;
            exactScenes = peek.Another();
            width = peek.Width;
            height = peek.Height;
            sourceRate = rate;
            frameMs = rate > 0 ? 1000 / rate : 0;
            untagged = colors;
            UseCut(crop, turn);
            // A part that was marked while watching: the window opens on it.
            if (start.Part is { } part && part.LengthMs > 0) {
                model.OpenOn(start.PositionMs, StripMs, part.StartMs, part.EndMs, snap: false);
                fromPart = true;
            }
            model.Know(peek.DurationMs);
            atMs = start.PositionMs;
            strip.Rough = scenes;
            strip.Exact = exactScenes;
            strip.SourceWidth = width;
            strip.SourceHeight = height;
            ready = true;
            rightScroll.IsEnabled = chips.IsEnabled = strip.IsEnabled = makeButton.IsEnabled = true;
            Words();
            ShowAll();
            Fit();
            strip.Update();
            SyncLive(begin: true, seekToStart: true);
            // (Inside a large view the video itself is the preview: the window is ready now. Otherwise the first draft makes it so.)
            if (LiveActive) ReadyForChecks = true;
            SchedulePrepare();
            TakeKeys();
        }), TaskScheduler.Default);
    }

    /// <summary>The cut's shape, width over height.</summary>
    double Aspect { get { var plan = CoverPlan.From(width, height, crop, turn); return (double)plan.CutWidth / Math.Max(1, plan.CutHeight); } }

    // How a preview this big shows the original's upright picture: the cut fills it, turned.
    AreaView SpotsOn(double across, double tall) {
        var plan = CoverPlan.From(width, height, crop, turn);
        double dots = across / Math.Max(1, plan.CutWidth);
        var middle = ViewLayout.Turn(new PointD((width / 2.0 - plan.MiddleX) * dots, (height / 2.0 - plan.MiddleY) * dots), plan.Turn);
        return new AreaView(new PointD(across / 2 + middle.X, tall / 2 + middle.Y), new SizeD(width * dots, height * dots), plan.Turn, new RectD(0, 0, across, tall));
    }

    void UseCut(CropFraction cut, double angle) {
        crop = cut;
        turn = angle;
        var plan = CoverPlan.From(width, height, crop, turn);
        cutPixels = Math.Max(plan.CutWidth, plan.CutHeight);
        strip.Crop = crop;
        strip.Turn = turn;
        strip.Look = adjust.Values;
        strip.Aspect = Aspect;
    }

    // The options changed (here or in the options window): what is the options' to say is read again.
    void SettingsChanged() {
        if (gone) return;
        double usual = AppState.Settings.Get(AppSettings.MovingLimit);
        if (!ownLimit && usual != options.LimitMb) { options = options with { LimitMb = usual }; Changed(); }
        // A first value that was just changed in the options is meant: the window takes it, whatever was used last.
        var said = Catalog.MovingFromSettings();
        var next = options;
        if (said.Format != lastSaid.Format) next = next with { Format = said.Format };
        if (said.Rate != lastSaid.Rate) next = next with { Rate = said.Rate, RateOriginal = false };
        if (said.Side != lastSaid.Side) next = next with { Side = said.Side, SideOriginal = false };
        if (said.Quality != lastSaid.Quality) next = next with { Quality = said.Quality };
        lastSaid = said;
        if (next != options) { options = next.Clamped(); Changed(); }
        int tall = AppState.Settings.Get(AppSettings.MovingStripHeight);
        if (tall != stripPictures) { stripPictures = tall; Fit(); }
        model.SceneMs = AppState.Settings.Get(AppSettings.SceneStep);
        int step = AppState.Settings.Get(AppSettings.MovingPreviewStep);
        if (step != previewStep) { previewStep = step; NewDraft(); }
        ShowAll();
        UpdateQueueNote();
        // Coming back from the options: the way the preview works may have been changed there.
        // So may what "as the original" is held to.
        bool auto = AutoMake, held = options.RateOriginal && seenHighRate != HighRate || options.SideOriginal && seenLargeSide != LargeSide;
        seenHighRate = HighRate;
        seenLargeSide = LargeSide;
        if (auto != lastAuto || held) { lastAuto = auto; if (ready) SchedulePrepare(); }
        else if (ready) { UpdateSummary(); SetStatus(); }
    }

    MovingOptions lastSaid = Catalog.MovingFromSettings();
    bool lastAuto = AutoMake, seenHighRate = HighRate, seenLargeSide = LargeSide;
    int previewStep = AppState.Settings.Get(AppSettings.MovingPreviewStep), stripPictures = AppState.Settings.Get(AppSettings.MovingStripHeight);

    // ----- the part -----

    void PartChanged() { UpdateChips(); UpdateSummary(); SyncLive(seekToStart: true); SchedulePrepare(); }

    void Nudge(int which, double delta) {
        if (!ready) return;
        model.Nudge(which, delta);
        strip.Update();
        PartChanged();
    }

    void SetEnd(int which, double ms) {
        if (!ready || double.IsNaN(ms)) return;
        model.Set(which, ms);
        strip.Update();
        PartChanged();
    }

    // "Start here": an end goes to the scene the preview shows. A part that would be turned around is moved there instead.
    void EndHere(int which) {
        double here = Here;
        if (which == StripModel.StartHandle && here >= model.End - 1) model.Set(StripModel.EndHandle, here + Math.Max(50, model.SceneMs));
        if (which == StripModel.EndHandle && here <= model.Start + 1) model.Set(StripModel.StartHandle, here - Math.Max(50, model.SceneMs));
        SetEnd(which, here);
    }

    /// <summary>The moment of the original the preview shows now.</summary>
    double Here => double.IsNaN(atMs) ? model.Moment : atMs;

    // ----- the keys -----

    /// <summary>The keys are the window's again (no box and no line has them).</summary>
    public void TakeKeys() => sink.Focus();

    void KeysFirst(object? sender, KeyEventArgs e) {
        if (gone) return;
        if (carried.Contains(e.PhysicalKey)) { e.Handled = true; return; }
        var focused = Shell?.FocusManager?.GetFocusedElement();
        bool repeat = Repeats = !down.Add(e.PhysicalKey);
        var mods = e.KeyModifiers;
        if (e.Key == Key.F1) { OptionsWindow.Open(Shell, "gif"); e.Handled = true; return; }
        if (cropHost != null) {
            // While the frame is open, Esc closes only the frame and Enter uses it.
            if (e.Key == Key.Escape && focused is not TextBox) { CloseCrop(); e.Handled = true; }
            else if (e.Key == Key.Enter && focused is not TextBox and not Button) { UseCrop(); e.Handled = true; }
            return;
        }
        if (!ready) { if (e.Key == Key.Escape) { Close(); e.Handled = true; } return; }
        // While the list of brightness types is open, ↑ ↓, Enter, Esc, 1 to 5 and the 4 key are its; another key closes it.
        if (KeyCodes.From(e.PhysicalKey) is var listKey and not KeyCode.None && adjust.StyleListKey(listKey, KeyCodes.From(mods), repeat)) { e.Handled = true; return; }
        if (AdjustRow.OwnsKey(focused, e.Key)) return;
        // Typing text or a number: Space and the letters stay in the box.
        if (focused is TextBox) return;
        // While spots are drawn: Esc ends a drag, then the drawing; Ctrl+Z, Ctrl+Y and Delete are theirs.
        if (adjust.Spots.Editing) {
            if (e.Key == Key.Escape && mods == KeyModifiers.None) { if (!stage.Spots.Cancel()) adjust.SetSpotMode(false); e.Handled = true; return; }
            if (adjust.SpotKey(e.Key, mods)) { e.Handled = true; return; }
        }
        if ((focused is CheckBox or ComboBox) && (e.Key is Key.Enter or Key.Space)) return;
        if (e.Source is ComboBox or ComboBoxItem) return;
        // (Also in full screen, as everything else of a large view: the window stays as it is.)
        if (e.Key == Key.Escape && mods == KeyModifiers.None) {
            if (liveShowingReal) { CloseRealPreview(); e.Handled = true; return; }
            Close();
            e.Handled = true;
            return;
        }
        if (mods == KeyModifiers.None) {
            switch (e.PhysicalKey) {
                case PhysicalKey.Space: if (!repeat) TogglePause(); e.Handled = true; return;
                case PhysicalKey.BracketLeft: EndHere(StripModel.StartHandle); e.Handled = true; return;
                case PhysicalKey.BracketRight: EndHere(StripModel.EndHandle); e.Handled = true; return;
                case PhysicalKey.Enter: case PhysicalKey.NumPadEnter:
                    if (focused is Button) return;
                    if (!repeat) MakeIt();
                    e.Handled = true;
                    return;
            }
        }
        var keyMods = (mods.HasFlag(KeyModifiers.Shift) ? KeyMods.Shift : 0) | (mods.HasFlag(KeyModifiers.Control) ? KeyMods.Ctrl : 0) | (mods.HasFlag(KeyModifiers.Alt) ? KeyMods.Alt : 0);
        var command = AppState.Settings.ViewerKeys().CommandFor(KeyCodes.From(e.PhysicalKey), keyMods);
        switch (command?.Id) {
            case "speedReset": if (!repeat) PressSpeedReset(); e.Handled = true; return;
            case "slower": StepSpeed(-1); e.Handled = true; return;
            case "faster": StepSpeed(1); e.Handled = true; return;
            case "double": if (!repeat) ToggleDouble(); e.Handled = true; return;
            case "sceneBack":
            case "sceneForward":
                // The arrows adjust the handles at the strip interval. Stepping the
                // paused preview follows the viewing interval, at least one frame.
                double step = Math.Max(frameMs > 0 ? frameMs : 1, AppState.Settings.Get(AppSettings.PictureStep));
                Look(Here + (command.Id == "sceneBack" ? -step : step), exact: true);
                e.Handled = true;
                return;
        }
        if (adjust.HandleKey(KeyCodes.From(e.PhysicalKey), keyMods, repeat)) { e.Handled = true; return; }
        if (e.Key is not (Key.Left or Key.Right) || mods is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        // ← → move the handle one scene (the scene step); Shift + ← → about a whole second.
        Nudge(model.Active, (e.Key == Key.Left ? -1 : 1) * (mods == KeyModifiers.Shift ? 1000 : model.SceneMs));
        e.Handled = true;
    }
}
