using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// The part a video's cover moves in: a band that comes up under the picture while a thumbnail is made in a large
/// view, with the strip of scenes of "Make a GIF" itself (<see cref="SceneStrip"/> and <see cref="StripModel"/>: its
/// handles, keys, dragging and wheel), the cover's scene on it as a dotted line, and the part playing over and over at
/// its left the way the GIF's preview plays (<see cref="DraftScenes"/>, read at the preview's step and cut and
/// adjusted as the cover is). Nothing of the GIF's own (its format, size, playing backward) is in it. The player above
/// is left as it is: the thumbnail's scene, its frame and its adjustments are still made there.
///
/// It only shows and moves the part: what the part is belongs to the cover column (<see cref="CoverPane"/>), which is told of every
/// change (<see cref="Moved"/>) and saves it with the thumbnail.
/// </summary>
public sealed class ClipPartBand : Border {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly Catalog catalog;
    readonly StripModel model = new();
    // (Both are let go of for good when it goes down: it has new ones each time it comes up.)
    SceneStrip strip;
    PreviewStage stage;
    readonly Border previewFrame, stripFrame;
    readonly TextBox startBox = TimeBox(), endBox = TimeBox();
    readonly TextBlock lengthWords = MakingParts.Say(null, 13), sizeWords = MakingParts.Say(null, 13, subtle: true), note = MakingParts.Say(CoverTexts.PartNote, 12, subtle: true, wrap: true),
        lag = MakingParts.Say(null, 12, subtle: true, wrap: true), playWords = KeyWords.Make(), okWords = KeyWords.Make();
    readonly Button playButton, resetButton, okButton;
    // One line over the strip's cells while nothing shows in them: the scenes are being read, or why they can't be. The cells
    // are always dark gray then, in either theme; it lets every click through to the strip. Once the cells have pictures and the
    // preview is still being read, the line is over the preview (black until it plays) instead.
    readonly TextBlock stateWords = new() { FontSize = 12.5, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1)) },
        previewWaitWords = new() { FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1)) };
    readonly Border stateBox, previewWait;
    readonly Panel stripRoom, previewRoom;
    LocalText? state;
    readonly DispatcherTimer soon = new() { Interval = TimeSpan.FromMilliseconds(350) };
    // Takes the keyboard from a time box, so the keys are the large view's (and this band's) again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    CancellationTokenSource? life, work;
    ScenePeek? scenes, exactScenes;
    DraftScenes? draft;
    PlayFrames? frames;
    TopLevel? shell;
    string path = "";
    string? untagged;
    int width = 16, height = 9, round, looks;
    double frameMs, atMs = double.NaN, scene;
    CropFraction crop = CropFraction.Whole;
    double turn;
    AdjustValues look = AdjustValues.None;
    AdjustSpots spots = AdjustSpots.None;
    double? bytesEach;
    bool ready, held, filling, cutChanged;

    /// <summary>The person moved the part (a handle, a typed time, a key): where it starts and ends now, in ms of the video.</summary>
    public event Action<double, double>? Moved;
    /// <summary>[Back to the cover's scene] was pressed.</summary>
    public event Action? ResetAsked;
    /// <summary>[OK], Enter or Esc: whoever showed it closes it.</summary>
    public event Action? CloseAsked;

    public ClipPartBand(Catalog catalog) {
        this.catalog = catalog;
        IsVisible = false;
        BorderThickness = new Thickness(0, 1, 0, 0);
        Padding = new Thickness(12, 8, 12, 8);
        MakingParts.Paint(this, BackgroundProperty, "Panel");
        MakingParts.Paint(this, BorderBrushProperty, "Line");
        strip = MakeStrip();
        stage = MakeStage();
        model.SceneMs = AppState.Settings.Get(AppSettings.SceneStep);

        previewWait = new Border { Padding = new Thickness(6, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, IsVisible = false, Child = previewWaitWords };
        previewRoom = new Panel { Children = { stage, previewWait } };
        previewFrame = new Border { Background = Brushes.Black, ClipToBounds = true, Cursor = new Cursor(StandardCursorType.Hand), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0), Child = previewRoom };
        Tx.Follow(previewFrame, f => AutomationProperties.SetName(f, CoverTexts.PartPreview.Now));
        previewFrame.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left && !e.Handled) TogglePause(); };

        playButton = MakingParts.Btn(null, TogglePause).Tip(MovingTexts.PlayTip, CoverTexts.PartPlay);
        playButton.Content = playWords;
        playButton.Focusable = false;
        resetButton = MakingParts.Btn(null, () => ResetAsked?.Invoke()).Tip(CoverTexts.PartResetTip);
        resetButton.Focusable = false;
        okButton = MakingParts.Btn(null, () => CloseAsked?.Invoke(), primary: true).Tip(CoverTexts.PartOkTip, CoverTexts.PartOk);
        okButton.Content = okWords;
        okButton.Focusable = false;
        Tx.Follow(sizeWords, s => ToolTip.SetTip(s, TextRules.KeepWords(CoverTexts.PartSizeTip.Now)));
        foreach (var (box, which) in new[] { (startBox, StripModel.StartHandle), (endBox, StripModel.EndHandle) }) {
            Tx.Follow(box, b => ToolTip.SetTip(b, TextRules.KeepWords(CoverTexts.PartTimeTip.Now)));
            string before = "";
            box.GotFocus += (_, _) => before = box.Text ?? "";
            box.KeyDown += (_, e) => {
                if (e.Key == Key.Enter) { Typed(box, which); sink.Focus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { box.Text = before; sink.Focus(); e.Handled = true; }
            };
            box.LostFocus += (_, _) => { if ((box.Text ?? "") != before) Typed(box, which); ShowTimes(); };
        }

        // One line of the times and the size, the strip, and under it what it costs and the buttons.
        var times = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        times.Children.Add(MakingParts.Say(CoverTexts.PartStart, 13));
        times.Children.Add(startBox);
        times.Children.Add(MakingParts.Say(CoverTexts.PartEnd, 13));
        times.Children.Add(endBox);
        lengthWords.Margin = new Thickness(6, 0, 0, 0);
        times.Children.Add(lengthWords);
        times.Children.Add(sizeWords);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { playButton, resetButton, okButton } };
        var under = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        under.Children.Add(buttons);
        note.Margin = new Thickness(0, 0, 12, 0);
        lag.FontWeight = FontWeight.SemiBold;
        under.Children.Add(new StackPanel { Spacing = 2, Children = { lag, note } });
        stateBox = new Border {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x2B, 0x2E, 0x33)), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 3),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, StripModel.TopRail, 8, StripModel.BottomRail), IsHitTestVisible = false, IsVisible = false, Child = stateWords,
        };
        stripRoom = new Panel { Children = { strip, stateBox } };
        stripFrame = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 6, 0, 0), Child = stripRoom };
        var main = new StackPanel { Children = { times, stripFrame, under } };
        var whole = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(previewFrame, Dock.Left);
        whole.Children.Add(previewFrame);
        whole.Children.Add(main);
        Child = new Panel { Children = { sink, whole } };

        soon.Tick += (_, _) => {
            soon.Stop();
            if (!IsVisible) return;
            // A cut that is still being dragged is waited for.
            if (cutChanged) { NewDraft(); return; }
            _ = Fill(play: true);
        };
        Tx.Follow(this, _ => Words());
        AppState.Follow(this, () => { if (IsVisible) { Words(); model.SceneMs = AppState.Settings.Get(AppSettings.SceneStep); } });
        PreviewSize();
    }

    SceneStrip MakeStrip() {
        var made = new SceneStrip(model) { ExactWaits = () => filling, PictureHeight = AppState.Settings.Get(AppSettings.MovingStripHeight), MomentAsLine = true };
        Tx.Follow(made, s => AutomationProperties.SetName(s, MovingTexts.Strip.Now));
        made.Pressed += ShowTimes;
        made.Dragged += ShowTimes;
        made.Released += which => {
            if (which is StripModel.StartHandle or StripModel.EndHandle) PartChanged();
            else if (which == StripModel.Panning) _ = Fill(play: false);
        };
        made.DoubleClicked += PartChanged;
        made.Settled += () => _ = Fill(play: false);
        made.Asked += Look;
        made.Near = ms => draft?.Near(ms);
        // (A picture in a cell takes back a line that said none could be read.)
        made.Pictured += () => { if (state != null) { if (ReferenceEquals(state, CoverTexts.PartReading)) ShowState(); else Tell(null); } };
        return made;
    }

    PreviewStage MakeStage() {
        var made = new PreviewStage();
        made.Shown += index => {
            if (made.Frames is { } now && index < now.Times.Length) { atMs = now.Times[index]; strip.MarkAnywhere = false; strip.PlayAt(atMs); }
        };
        return made;
    }

    static TextBox TimeBox() => new() { Classes = { "number" }, Width = 82, MinWidth = 0, MinHeight = 27, Padding = new Thickness(6, 2), FontSize = 12.5, MaxLength = 12, HorizontalContentAlignment = HorizontalAlignment.Center };

    /// <summary>The part it shows now, in ms of the video.</summary>
    public (double From, double To) Part => (model.Start, model.End);

    /// <summary>
    /// Comes up for a video: its strip around the part, the cover's scene marked, and the part playing at its left. What the video
    /// is like (its length, its size, its pictures) is read on its drive's line first; until then the strip has its ends only.
    /// </summary>
    public void Open(string file, double sceneMs, double from, double to, CropFraction cut, double angle, AdjustValues adjust, AdjustSpots spotsNow) {
        Close();
        path = file;
        scene = sceneMs;
        crop = cut.IsEmpty ? CropFraction.Whole : cut;
        turn = angle;
        look = adjust;
        spots = spotsNow;
        held = false;
        atMs = double.NaN;
        bytesEach = catalog.ClipBytesEach;
        var mine = life = new CancellationTokenSource();
        int opened = ++round;
        model.SceneMs = AppState.Settings.Get(AppSettings.SceneStep);
        model.OpenOn(sceneMs, StripMs, from, Math.Max(to, from + 50), snap: false);
        IsVisible = true;
        Words();
        Tell(CoverTexts.PartReading);
        ShowTimes();
        TakeKeys();
        string? ffprobe = catalog.FfprobePath;
        // The size of the few seconds is guessed from the ones there are (read behind once a run).
        if (bytesEach == null) _ = catalog.AskClipBytes().ContinueWith(t => Dispatcher.UIThread.Post(() => { if (opened == round && IsVisible) { bytesEach = t.IsCompletedSuccessfully ? t.Result : null; ShowTimes(); } }), TaskScheduler.Default);
        _ = catalog.Disk.Run(file, WorkRank.OnScreen, () => {
            var peek = ScenePeek.Open(file, ffprobe);
            // (Why it could not be: the file is not there, or what it is could not be read.)
            if (peek == null) return (null, (string?)null, System.IO.File.Exists(file) ? CoverTexts.PartUnreadable : CoverTexts.PartMissing);
            return ((ScenePeek?)peek, peek.Moving != null ? null : catalog.Untagged(file), (LocalText?)null);
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var (peek, colors, why) = task.IsCompletedSuccessfully ? task.Result : (null, null, task.IsFaulted ? CoverTexts.PartUnreadable : null);
            if (mine.IsCancellationRequested || opened != round) { peek?.Dispose(); return; }
            if (peek == null || peek.DurationMs <= 0) { Tell(peek == null ? why : CoverTexts.PartNoLength); peek?.Dispose(); return; }
            scenes = peek;
            exactScenes = peek.Another();
            width = peek.Width;
            height = peek.Height;
            frameMs = peek.FrameMs;
            untagged = colors;
            model.Know(peek.DurationMs);
            strip.Rough = scenes;
            strip.Exact = exactScenes;
            strip.SourceWidth = width;
            strip.SourceHeight = height;
            ready = true;
            UseCut();
            ShowTimes();
            strip.Update();
            _ = Fill(play: true);
        }), TaskScheduler.Default);
    }

    /// <summary>Goes down: what is being read is stopped, and everything it holds is let go of.</summary>
    public void Close() {
        bool was = IsVisible;
        IsVisible = false;
        round++;
        ready = false;
        soon.Stop();
        life?.Cancel();
        life = null;
        work?.Cancel();
        work = null;
        LetGoOfKeys();
        // (Only a band that was up lets go of its strip and preview. A band that was down has new ones that nothing has used yet,
        // and Open closes it first: had they been let go of there, the band that came up would never draw a scene in them, 194.)
        if (was) {
            stage.Stop();
            strip.Forget();
        }
        frames?.Dispose();
        frames = null;
        draft?.Dispose();
        draft = null;
        exactScenes?.Dispose();
        exactScenes = null;
        scenes?.Dispose();
        scenes = null;
        // (The strip and the preview let go of their pictures for good: a band that comes up again has new ones.)
        if (was) {
            stripRoom.Children.RemoveAt(0);
            stripRoom.Children.Insert(0, strip = MakeStrip());
            previewRoom.Children.RemoveAt(0);
            previewRoom.Children.Insert(0, stage = MakeStage());
        }
        Tell(null);
    }

    /// <summary>The cover's scene moved (the person went to another one).</summary>
    public void Scene(double ms) {
        if (!IsVisible || Math.Abs(ms - scene) < 0.5) return;
        scene = ms;
        model.Moment = ms;
        strip.Update();
    }

    /// <summary>The part, as the column says it is now (its scene moved under a part that follows it, or it was put back).</summary>
    public void Put(double from, double to) {
        if (!IsVisible) return;
        if (Math.Abs(from - model.Start) < 0.5 && Math.Abs(to - model.End) < 0.5) return;
        model.Set(StripModel.EndHandle, Math.Max(to, model.Start + 1));
        model.Set(StripModel.StartHandle, from);
        model.Set(StripModel.EndHandle, to);
        strip.Update();
        ShowTimes();
        Later();
    }

    /// <summary>The frame, the turn or the adjustments of the thumbnail changed: the preview and the strip are cut and adjusted anew.
    /// <paramref name="dragging"/>: the frame is still being dragged (nothing is read until it rests).</summary>
    public void Cut(CropFraction cut, double angle, AdjustValues adjust, AdjustSpots spotsNow, bool dragging) {
        if (!IsVisible) return;
        cut = cut.IsEmpty ? CropFraction.Whole : cut;
        bool framed = cut != crop || Math.Abs(angle - turn) > 0.001;
        bool looked = adjust.LookKey() != look.LookKey() || spotsNow.LookKey() != spots.LookKey();
        if (!framed && !looked) return;
        crop = cut;
        turn = angle;
        look = adjust;
        spots = spotsNow;
        if (framed) cutChanged = true;
        if (dragging) { soon.Stop(); return; }
        if (ready) UseCut();
        Later();
    }

    void UseCut() {
        var plan = CoverPlan.From(width, height, crop, turn);
        strip.Crop = crop;
        strip.Turn = turn;
        strip.Look = look;
        strip.Aspect = (double)plan.CutWidth / Math.Max(1, plan.CutHeight);
        strip.Renew(keep: true);
        PreviewSize();
    }

    // The preview is as tall as the strip and what is under it, and as wide as the cut's shape makes it (at most a third of the band).
    void PreviewSize() {
        double tall = strip.PictureHeight + StripModel.TopRail + StripModel.BottomRail + 40;
        var plan = CoverPlan.From(width, height, crop, turn);
        double shape = (double)plan.CutWidth / Math.Max(1, plan.CutHeight);
        double wide = Math.Clamp(tall * shape, 48, 320);
        previewFrame.Width = wide;
        previewFrame.Height = Math.Min(tall, wide / Math.Max(0.05, shape));
    }

    static double StripMs => AppState.Settings.Get(AppSettings.MovingStripSeconds) * 1000.0;

    void Later() { soon.Stop(); soon.Start(); }

    void NewDraft() {
        cutChanged = false;
        draft?.Dispose();
        draft = null;
        if (ready) { UseCut(); _ = Fill(play: true); }
    }

    void PartChanged() {
        ShowTimes();
        Moved?.Invoke(model.Start, model.End);
        Later();
    }

    // A time typed in a box: that handle goes there (between two scenes too).
    void Typed(TextBox box, int which) {
        if (MakingParts.Seconds(box.Text) is not { } seconds) { ShowTimes(); return; }
        double ms = Math.Max(0, seconds * 1000);
        if (which == StripModel.StartHandle && ms >= model.End) model.Set(StripModel.EndHandle, ms + Math.Max(50, model.SceneMs));
        if (which == StripModel.EndHandle && ms <= model.Start) model.Set(StripModel.StartHandle, ms - Math.Max(50, model.SceneMs));
        model.Set(which, ms);
        strip.Update();
        PartChanged();
    }

    void Nudge(int which, double delta) {
        model.Nudge(which, delta);
        strip.Update();
        PartChanged();
    }

    // "Start here" ([ and ]): an end goes to the scene the preview shows.
    void EndHere(int which) {
        double here = double.IsNaN(atMs) ? model.Moment : atMs;
        if (which == StripModel.StartHandle && here >= model.End - 1) model.Set(StripModel.EndHandle, here + Math.Max(50, model.SceneMs));
        if (which == StripModel.EndHandle && here <= model.Start + 1) model.Set(StripModel.StartHandle, here - Math.Max(50, model.SceneMs));
        model.Set(which, here);
        strip.Update();
        PartChanged();
    }

    // ----- what it says -----

    void Words() {
        KeyWords.Write(playWords, (held ? CoverTexts.PartPlay : CoverTexts.PartPause).Now, "Space");
        KeyWords.Write(okWords, CoverTexts.PartOk.Now, "Enter", pale: false);
        resetButton.Content = CoverTexts.PartReset.Format(AppState.Settings.Get(AppSettings.ClipSeconds));
        lag.Text = TextRules.KeepWords(Lags.Making.Words);
        ToolTip.SetTip(lag, Lags.Making.Tip(Heavier.Neither) is { } lagTip
            ? new TextBlock { Text = TextRules.KeepWords(lagTip), MaxWidth = 420, TextWrapping = TextWrapping.Wrap }
            : null);
        ShowState();
    }

    // The line over the strip's cells (null: none).
    void Tell(LocalText? what) {
        state = what;
        ShowState();
    }

    void ShowState() {
        bool waiting = ReferenceEquals(state, CoverTexts.PartReading) && strip.HasPictures;
        stateWords.Text = previewWaitWords.Text = state?.Now ?? "";
        stateBox.IsVisible = state != null && !waiting;
        previewWait.IsVisible = waiting;
    }

    void ShowTimes() {
        double from = model.Start, to = model.End, seconds = Math.Max(0, (to - from) / 1000);
        if (!startBox.IsFocused) startBox.Text = StripModel.Clock(from);
        if (!endBox.IsFocused) endBox.Text = StripModel.Clock(to);
        lengthWords.Text = CoverTexts.PartLength.Format(seconds.ToString("0.00", Inv));
        // (Bytes for each dot of the picture and each second, from the few seconds there are, times this cut and this length.)
        var (w, h) = CoverPlan.From(width, height, crop, turn).Inside().ClipSize;
        bool guess = bytesEach is > 0 && ready;
        sizeWords.IsVisible = guess;
        if (guess) sizeWords.Text = CoverTexts.PartSize.Format(FileTexts.Bytes((long)Math.Round(bytesEach!.Value * w * h * seconds)));
    }

    // ----- the preview -----

    int PreviewSide() {
        double scale = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * UiScale.Current, shown = Math.Max(previewFrame.Width, previewFrame.Height);
        // (Small: it is the tile's picture, and a long part keeps hundreds of them.)
        return (int)Math.Clamp(Math.Round((double.IsNaN(shown) || shown < 40 ? 200 : shown) * scale), 120, 320);
    }

    // The part's scenes are read (the ones not kept yet) and played over and over; then the scenes of the strip on screen, so the
    // strip shows those same ones. play false: only the strip's.
    async Task Fill(bool play) {
        if (!ready || !IsVisible || catalog.FfmpegPath is not { } ffmpeg || life is not { } alive) return;
        // (A preview that has not played yet is read whoever asks: the strip moved while it was read must not leave it black.)
        play |= frames == null;
        work?.Cancel();
        var mine = work = CancellationTokenSource.CreateLinkedTokenSource(alive.Token);
        double from = model.Start, to = model.End;
        var lookNow = look;
        var spotsNow = spots;
        var plan = CoverPlan.From(width, height, crop, turn);
        filling = true;
        try {
            var scenesNow = draft ??= new DraftScenes(ffmpeg, path, null, width, height, crop, turn, AppState.Settings.Get(AppSettings.MovingPreviewStep), frameMs, PreviewSide(), untagged);
            if (play) {
                await Task.Run(() => scenesNow.Fill(from, to, mine.Token, true), mine.Token);
                if (mine.IsCancellationRequested) return;
                var made = await Task.Run(() => MovingPane.ArrangeDraft(scenesNow, from, to, new MovingOptions(), lookNow, spotsNow, SpotMap.Of(plan, scenesNow.Width, scenesNow.Height)));
                if (mine.IsCancellationRequested || !IsVisible) { made?.Dispose(); return; }
                if (made != null) {
                    var old = frames;
                    frames = made;
                    int index = held && !double.IsNaN(atMs) ? made.Nearest(atMs) : 0;
                    stage.Hold = held;
                    stage.Start(made, index);
                    if (old != null && !ReferenceEquals(old, made)) old.Dispose();
                    Tell(null);
                } else Unplayed("no scene of the part came");
                strip.Update();
            }
            double a = Math.Max(0, model.ViewStart - model.RoomMs), b = Math.Min(model.Duration, model.ViewStart + model.Span + model.RoomMs);
            await Task.Run(() => scenesNow.Fill(a, b, mine.Token), mine.Token);
            if (mine.IsCancellationRequested) return;
            strip.Update();
        } catch (OperationCanceledException) {
        } catch (Exception quiet) {
            ErrorLog.Quiet(quiet);
            if (!mine.IsCancellationRequested && IsVisible && frames == null) Unplayed(quiet.GetType().Name);
        } finally {
            if (work == mine) { filling = false; if (IsVisible) strip.Wake(); }
        }
    }

    // The preview could not be read. With pictures in the cells it is no longer said to be read; with none at all, nothing of the
    // scenes could be read: the band says so, and the error record too (without the file's name).
    void Unplayed(string what) {
        if (strip.HasPictures) { if (ReferenceEquals(state, CoverTexts.PartReading)) Tell(null); return; }
        if (ReferenceEquals(state, CoverTexts.PartNoScenes)) return;
        Tell(CoverTexts.PartNoScenes);
        ErrorLog.Note("The part band", what + " (" + System.IO.Path.GetExtension(path) + ", " + width + "x" + height + ")");
    }

    void TogglePause() {
        if (!ready) return;
        held = !held;
        if (!held && stage.Index < 0 && stage.Frames != null) stage.Seek(0);
        stage.Hold = held;
        Words();
    }

    // Ctrl and a click on the strip: it stops on that scene (one of the part's; outside it, the video's own).
    void Look(double ms) {
        if (!ready) return;
        ms = Math.Clamp(ms, 0, Math.Max(0, model.Duration - 1));
        held = true;
        stage.Hold = true;
        Words();
        int mine = ++looks;
        atMs = ms;
        if (stage.Frames is { Count: > 0 } now && ms >= model.Start - 1 && ms <= model.End + 1) { stage.Seek(now.Nearest(ms)); return; }
        strip.MarkAnywhere = true;
        strip.PlayAt(ms);
        var plan = CoverPlan.From(width, height, crop, turn, PreviewSide());
        var lookNow = look;
        var spotsNow = spots;
        (exactScenes ?? scenes)?.Exact(ms, got => {
            Avalonia.Media.Imaging.Bitmap? picture = null;
            try { if (got != null) { using var whole = CoverRender.FromFrame(got); using var cut = CoverRender.Render(whole, plan, lookNow, spotsNow); picture = ScreenBitmaps.From(cut); } }
            catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            Dispatcher.UIThread.Post(() => { if (mine != looks || !held || !IsVisible || picture == null) picture?.Dispose(); else stage.ShowOnly(picture); });
        });
    }

    // ----- the keys -----

    // While it is up, the keys of "Make a GIF"'s strip are its own: ← → move the handle in use by a scene (Shift: a second), [ and ]
    // put the start or the end where the preview is, Space stops and plays the preview, Enter is [OK] and Esc closes it. Every other
    // key is the large view's as before (a number being typed and a line of the adjustments keep theirs).
    void TakeKeys() {
        if (TopLevel.GetTopLevel(this) is not { } window || ReferenceEquals(window, shell)) return;
        LetGoOfKeys();
        shell = window;
        window.AddHandler(KeyDownEvent, KeysFirst, RoutingStrategies.Tunnel);
    }

    void LetGoOfKeys() {
        if (shell is not { } window) return;
        shell = null;
        window.RemoveHandler(KeyDownEvent, KeysFirst);
        if (startBox.IsFocused || endBox.IsFocused) window.Focus();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (IsVisible) TakeKeys(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); LetGoOfKeys(); }

    void KeysFirst(object? sender, KeyEventArgs e) {
        if (!IsVisible || e.Handled) return;
        var focused = shell?.FocusManager?.GetFocusedElement();
        if (focused is TextBox || AdjustRow.OwnsKey(focused, e.Key) || e.Source is ComboBox or ComboBoxItem or MenuItem) return;
        var mods = e.KeyModifiers;
        if (mods == KeyModifiers.None) {
            switch (e.PhysicalKey) {
                case PhysicalKey.Escape: CloseAsked?.Invoke(); e.Handled = true; return;
                case PhysicalKey.Enter: case PhysicalKey.NumPadEnter: CloseAsked?.Invoke(); e.Handled = true; return;
                case PhysicalKey.Space: TogglePause(); e.Handled = true; return;
                case PhysicalKey.BracketLeft: if (ready) EndHere(StripModel.StartHandle); e.Handled = true; return;
                case PhysicalKey.BracketRight: if (ready) EndHere(StripModel.EndHandle); e.Handled = true; return;
            }
        }
        if (e.Key is not (Key.Left or Key.Right) || mods is not (KeyModifiers.None or KeyModifiers.Shift) || !ready) return;
        Nudge(model.Active, (e.Key == Key.Left ? -1 : 1) * (mods == KeyModifiers.Shift ? 1000 : model.SceneMs));
        e.Handled = true;
    }

    // ----- for the checks -----
    internal StripModel ModelForChecks => model;
}
