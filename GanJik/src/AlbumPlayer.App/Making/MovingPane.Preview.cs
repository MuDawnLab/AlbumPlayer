using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.App.Making;

// The preview, the real file, and what is said about them.
public sealed partial class MovingPane {
    // Longer files keep the lighter copies instead of reading every one of their pictures.
    const int ExactPreviewLimit = 300;
    // What the pictures of the made file may take together.
    const long RealBytes = 300L << 20;

    readonly DispatcherTimer prepareSoon = new() { Interval = TimeSpan.FromMilliseconds(700) };
    DraftScenes? draft;
    PlayFrames? draftFrames, realFrames;
    CancellationTokenSource? draftWork, prepareWork;
    string draftKey = "";
    bool draftFilling, draftOwed, draftOn, showingOwn, realOwn, held, handedOver;
    double preparing = -1;   // 0..1 while the real file is being made
    MovingResult? prepared;
    string preparedKey = "", problem = "";
    long preparedBytes;
    int preparedWidth, preparedHeight, preparedPictures = -1;
    double preparedSeconds;

    MovingRequest Request() => new() {
        Source = start.Path, Part = new Part(model.Start, model.End), Width = width, Height = height, Crop = crop, Turn = turn, Adjust = adjust.Values, Spots = spots, Options = Effective,
    };

    bool PreparedFor(MovingRequest request) => prepared is { Made: true } && preparedKey == Catalog.WithWork(request).Key;

    // How long the scenes of the preview are: as big as they show on the screen, so they are sharp without wasting memory.
    int PreviewSide() {
        double scale = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * UiScale.Current, shown = Math.Max(previewFrame.Bounds.Width, previewFrame.Bounds.Height);
        return (int)Math.Round((shown > 60 ? shown : 480) * scale);
    }

    // ----- the preview -----

    void NewDraft() {
        draft?.Dispose();
        draft = null;
        draftKey = "";
        if (ready) SchedulePrepare();
    }

    bool NeedsEffectPreview => options.Play != MovingPlay.Forward || options.Hold > 0 ||
        options.FlipX || options.FlipY || Effective.UsesBlend;

    void SchedulePrepare() {
        if (!ready || gone) return;
        prepareSoon.Stop();
        // A real file being made for the old choices is out of date now.
        prepareWork?.Cancel();
        preparing = -1;
        problem = "";
        // The live player replaces only the draft. Automatic preparation, when chosen,
        // still follows the delay and cancellation rules for the actual result.
        if (LiveActive && liveShowingReal && PreparedFor(Request())) { SetStatus(); return; }
        if (AutoMake) { prepareSoon.Interval = TimeSpan.FromMilliseconds(Math.Max(200, AppState.Settings.Get(AppSettings.MovingDelay))); prepareSoon.Start(); }
        if (LiveActive) {
            draftWork?.Cancel();
            CloseRealPreview();
            SyncLive(seekToStart: false);
            if (NeedsEffectPreview && cropHost == null) _ = ShowDraft();
            SetStatus();
            return;
        }
        _ = ShowDraft();
        SetStatus();
    }

    // What the preview's pictures depend on: with nothing of it changed they go on playing as they are.
    string DraftKeyNow() => string.Join("|", model.Start.ToString("R", Inv), model.End.ToString("R", Inv), options.Speed.ToString("R", Inv), options.Play, options.Hold.ToString("R", Inv), options.Blend.ToString("R", Inv), Effective.UsesBlend, adjust.Values.LookKey(), spots.LookKey(), crop, turn.ToString("R", Inv), previewStep.ToString(Inv));

    // Scenes already read are used again, only new ones are read, and it plays as soon as they are there. Then every scene
    // of the strip on screen is read too, so the next change inside it plays at once and the strip shows those same scenes.
    // play false only reads the strip (after panning).
    async Task ShowDraft(bool play = true) {
        if (gone || !ready || (LiveActive && (!NeedsEffectPreview || cropHost != null || liveShowingReal && !draftOn)) ||
            catalog.FfmpegPath is not { } ffmpeg) return;
        draftWork?.Cancel();
        var work = draftWork = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        double from = model.Start, to = model.End;
        var o = Effective;
        var look = adjust.Values;
        var spotsNow = spots;
        var plan = CoverPlan.From(width, height, crop, turn);
        string key = DraftKeyNow();
        draftFilling = true;
        if (play) draftOwed = true;
        try {
            var scenesNow = draft ??= new DraftScenes(ffmpeg, start.Path, scenes?.Moving, width, height, crop, turn, AppState.Settings.Get(AppSettings.MovingPreviewStep), frameMs, Math.Clamp(PreviewSide(), 240, 640), untagged);
            if (play) {
                if (key != draftKey || draftFrames == null) {
                    await Task.Run(() => scenesNow.Fill(from, to, work.Token, true), work.Token);
                    if (work.IsCancellationRequested || gone) return;
                    var frames = await Task.Run(() => ArrangeDraft(scenesNow, from, to, o, look, spotsNow, SpotMap.Of(plan, scenesNow.Width, scenesNow.Height)));
                    if (work.IsCancellationRequested || gone || cropHost != null) { frames?.Dispose(); return; }
                    if (frames != null) StartDraft(frames, key);
                } else if (!draftOn) StartDraft(draftFrames, key);
                draftOwed = false;
                strip.Update();
                SetStatus();
            }
            double a = Math.Max(0, model.ViewStart - model.RoomMs), b = Math.Min(model.Duration, model.ViewStart + model.Span + model.RoomMs);
            await Task.Run(() => scenesNow.Fill(a, b, work.Token), work.Token);
            if (work.IsCancellationRequested || gone) return;
            strip.Update();
        } catch (OperationCanceledException) {
        } catch (Exception quiet) {
            ErrorLog.Quiet(quiet);
            if (draftWork == work) draftOwed = false;
        } finally {
            if (draftWork == work && !gone) { draftFilling = false; strip.Wake(); }
        }
    }

    void StartDraft(PlayFrames frames, string key) {
        var old = draftFrames;
        // Paused: it stays on the scene being looked at instead of jumping to the first one.
        int index = held && !double.IsNaN(atMs) && frames.Times.Length > 0 ? frames.Nearest(atMs) : 0;
        draftFrames = frames;
        draftKey = key;
        draftOn = true;
        showingOwn = false;
        if (LiveActive) ShowLiveResultOverlay(true);
        stage.Hold = held;
        stage.Start(frames, index);
        if (old != null && !ReferenceEquals(old, frames)) old.Dispose();
        UpdateLook();
        ReadyForChecks = true;
    }

    // The scenes in the order the file will play them, with the adjustments on them. On a worker.
    internal static PlayFrames? ArrangeDraft(DraftScenes draft, double from, double to, MovingOptions o, AdjustValues look, AdjustSpots spots, SpotMap map) {
        var list = draft.Scenes(from, to);
        if (list.Count == 0) return null;
        // Each picture shows at least 20 ms; with a smaller gap, every k-th scene keeps the real speed.
        double each = draft.PartStep(from, to) / o.Speed;
        if (each < 20 && list.Count > 1) {
            int k = (int)Math.Ceiling(20 / Math.Max(0.001, each));
            for (int i = list.Count - 1; i >= 0; i--) if (i % k != 0) { list[i].Scene.Drop(); list.RemoveAt(i); }
            each *= k;
        }
        if (!look.IsIdentity || spots.Shows) {
            for (int i = 0; i < list.Count; i++) {
                var copy = list[i].Scene.Bitmap.Copy();
                CoverRender.Adjust(copy, look, spots, map);
                list[i].Scene.Drop();
                list[i] = (new ScenePicture(copy), list[i].Ms);
            }
        }
        var order = new List<(ScenePicture Scene, double Ms)>(list);
        if (o.Play == MovingPlay.Backward) order.Reverse();
        else if (o.Play == MovingPlay.ThereAndBack) {
            // (Back without the two turning pictures a second time, as the file is made: MovingOptions.TurnsOnce.)
            int skip = MovingOptions.TurnsOnce(list.Count) ? 1 : 0;
            for (int i = list.Count - 1 - skip; i >= skip; i--) if (list[i].Scene.Take() is { } again) order.Add((again, list[i].Ms));
        }
        int melt = o.Melt(order.Count, 1000 / Math.Max(20, each));
        if (melt >= 1) order = Blend(order, melt);
        var delays = Enumerable.Repeat(Math.Max(20, each), order.Count).ToArray();
        if (o.Hold > 0.01) delays[^1] += o.Hold * 1000;
        return new PlayFrames(order.Select(p => p.Scene).ToList(), delays, order.Select(p => p.Ms).ToArray());
    }

    // The same as the file: the first pictures go to the end, where they melt into the ones that are there, the j-th by j/(k+1).
    static List<(ScenePicture Scene, double Ms)> Blend(List<(ScenePicture Scene, double Ms)> order, int k) {
        int n = order.Count;
        var made = new List<(ScenePicture, double)>(n - k);
        for (int i = k; i < n - k; i++) made.Add(order[i]);
        for (int j = 0; j < k; j++) {
            var (tail, ms) = order[n - k + j];
            var mixed = tail.Bitmap.Copy();
            using (var canvas = new SKCanvas(mixed))
            using (var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255.0 * (j + 1) / (k + 1))) })
                canvas.DrawBitmap(order[j].Scene.Bitmap, 0, 0, paint);
            made.Add((new ScenePicture(mixed), ms));
        }
        for (int j = 0; j < k; j++) { order[j].Scene.Drop(); order[n - k + j].Scene.Drop(); }
        return made;
    }

    /// <summary>The scene the automatic adjustment looks at: the one on screen, with nothing put on it.</summary>
    async Task<(byte[] Bgra, int Width, int Height, SpotMap Map)?> SceneForAuto() {
        double at = Here;
        var plan = CoverPlan.From(width, height, crop, turn);
        if (draft is { } kept && (kept.Near(at) ?? kept.Near((model.Start + model.End) / 2)) is { } near) {
            try {
                var b = near.Bitmap;
                byte[] pixels = new byte[b.Width * 4 * b.Height];
                for (int y = 0; y < b.Height; y++) Marshal.Copy(b.GetPixels() + y * b.RowBytes, pixels, y * b.Width * 4, b.Width * 4);
                return (pixels, b.Width, b.Height, SpotMap.Of(plan, b.Width, b.Height));
            } finally { near.Drop(); }
        }
        if (scenes is not { } peek) return null;
        var got = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        peek.Small(at, 360, got.SetResult, precise: true);
        return await got.Task is { } frame ? (frame.Data, frame.Width, frame.Height, SpotMap.Whole(frame.Width, frame.Height)) : null;
    }

    // ----- pausing and looking -----

    public void TogglePause() {
        if (!ready) return;
        if (LiveVideoOn) {
            held = !held;
            steppedFrame = false;
            liveEngine!.MovingSetPaused(held);
            SetStatus();
            return;
        }
        held = !held;
        if (!held && stage.Index < 0 && stage.Frames != null) stage.Seek(0);
        stage.Hold = held;
        SetStatus();
    }

    /// <summary>Stops and shows a moment: one of the part's scenes, or (outside it) the video's own.</summary>
    void Look(double ms, bool exact = false) {
        if (!ready) return;
        ms = Math.Clamp(ms, 0, Math.Max(0, model.Duration - 1));
        if (LiveVideoOn) {
            held = true;
            steppedFrame = exact;
            atMs = ms;
            strip.MarkAnywhere = true;
            strip.PlayAt(ms);
            liveEngine!.MovingSeek(ms, pause: true);
            SetStatus();
            return;
        }
        held = true;
        stage.Hold = true;
        int mine = ++round;
        if (stage.Frames is { Count: > 0 } frames && ms >= model.Start - 1 && ms <= model.End + 1 &&
            (!exact || Math.Abs(frames.Times[frames.Nearest(ms)] - ms) < 1)) {
            stage.Seek(frames.Nearest(ms));
            atMs = ms;
            SetStatus();
            return;
        }
        atMs = ms;
        strip.MarkAnywhere = true;
        strip.PlayAt(ms);
        SetStatus();
        var plan = CoverPlan.From(width, height, crop, turn, Math.Clamp(PreviewSide(), 240, 1280));
        var look = adjust.Values;
        var spotsNow = spots;
        (exactScenes ?? scenes)?.Exact(ms, got => {
            Bitmap? picture = null;
            try { if (got != null) { using var whole = CoverRender.FromFrame(got); using var cut = CoverRender.Render(whole, plan, look, spotsNow); picture = ScreenBitmaps.From(cut); } }
            catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            Dispatcher.UIThread.Post(() => { if (gone || mine != round || !held || picture == null) picture?.Dispose(); else { stage.ShowOnly(picture); LookedForChecks = ms; } });
        });
    }

    internal double LookedForChecks { get; private set; } = double.NaN;

    // ----- the real file -----

    /// <summary>[See how the real file looks]: makes the real file now, for someone who has it made only when asked.</summary>
    void See() { prepareSoon.Stop(); _ = Prepare(); }

    // Makes the real file behind. Until it's done the preview keeps playing; then the file's own pictures play and its exact
    // size is shown.
    async Task Prepare() {
        prepareSoon.Stop();
        if (!ready || gone || catalog.FfmpegPath is not { } ffmpeg) return;
        var request = Request();
        string key = Catalog.WithWork(request).Key;
        if (key == preparedKey && prepared is { Made: true } && realFrames != null) {
            // The choices came back to the file already made: its own pictures show again instead of the preview.
            ShowReal();
            return;
        }
        prepareWork?.Cancel();
        var work = prepareWork = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        int side = PreviewSide();
        problem = "";
        preparing = 0;
        SetStatus();
        MovingResult? made = null;
        try {
            made = await catalog.TryMoving(request, work.Token, share => Dispatcher.UIThread.Post(() => { if (prepareWork == work && preparing >= 0 && share < 1 && !gone) { preparing = share; SetStatus(); } }));
            if (work.IsCancellationRequested || gone) { Drop(made); return; }
            if (!made.Made) { preparing = -1; problem = made.Problem == "long" ? MovingTexts.TooLong.Now : MovingTexts.Failed.Now; SetStatus(); strip.Wake(); return; }
            var o = made.EncodedRate > 0 ? request.Options with { Rate = made.EncodedRate } : request.Options;
            double seconds = request.Part.LengthMs / 1000;
            int pictures = o.Pictures(seconds) + (int)Math.Ceiling(o.Hold * o.Rate);
            string file = made.File;
            string? ffprobe = catalog.FfprobePath;
            bool own = pictures <= ExactPreviewLimit;
            var (read, rate, w, h, bytes) = await Task.Run(() => ReadMade(ffmpeg, ffprobe, file, side, own ? pictures : ExactPreviewLimit, o.Length(seconds), own ? o.Rate : 0, work.Token));
            if (work.IsCancellationRequested || gone) { foreach (var p in read) p.Dispose(); Drop(made); return; }
            if (read.Count == 0) { Drop(made); preparing = -1; problem = MovingTexts.Failed.Now; SetStatus(); strip.Wake(); return; }
            Drop(prepared);
            prepared = made;
            preparedKey = key;
            preparedBytes = bytes;
            preparedWidth = w;
            preparedHeight = h;
            preparedPictures = own ? read.Count : -1;
            preparedSeconds = read.Count / Math.Max(0.1, rate);
            var old = realFrames;
            realFrames = new PlayFrames(read.Select(p => new ScenePicture(p)).ToList(), Enumerable.Repeat(1000 / Math.Max(0.1, rate), read.Count).ToArray(), RealTimes(request with { Options = o }, read.Count));
            realOwn = true;
            preparing = -1;
            ShowReal();
            old?.Dispose();
            strip.Wake();
        } catch (OperationCanceledException) { Drop(made); }
        catch (Exception quiet) {
            ErrorLog.Quiet(quiet);
            Drop(made);
            if (!work.IsCancellationRequested && !gone) { preparing = -1; problem = MovingTexts.Failed.Now; SetStatus(); strip.Wake(); }
        }
    }

    static void Drop(MovingResult? made) { if (made is { Made: true }) { string file = made.File; Task.Run(() => MovingMaker.Delete(file)); } }

    void ShowReal() {
        if (realFrames is not { } frames) return;
        draftWork?.Cancel();
        draftOwed = false;
        int index = held && !double.IsNaN(atMs) && frames.Times.Length == frames.Count ? frames.Nearest(atMs) : 0;
        draftOn = false;
        showingOwn = realOwn;
        if (liveMounted) ShowLiveResultOverlay(true);
        stage.Hold = held;
        stage.Start(frames, index);
        UpdateLook();
        SetStatus();
        UpdateSummary();
        ResultForChecks = frames.Count;
    }

    // The made file's own pictures, as big as they show (smaller where that would take too much memory). On a worker.
    static (List<SKBitmap> Pictures, double Rate, int Width, int Height, long Bytes) ReadMade(string ffmpeg, string? ffprobe, string file, int side, int most, double seconds, double rate, CancellationToken stop) {
        IoGuard.AssertOffUi();
        int w = 0, h = 0;
        double length = seconds;
        long bytes = new System.IO.FileInfo(file).Length;
        if (file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
            using var picture = MovingPicture.Open(System.IO.File.ReadAllBytes(file));
            if (picture != null) { w = picture.Width; h = picture.Height; length = picture.Ticks / picture.TicksPerSecond; }
            else {
                // One picture only: it doesn't move.
                using var still = Pictures.Read(file);
                return still == null ? ([], 1, 0, 0, bytes) : ([still.Copy()], 1 / Math.Max(0.1, seconds), still.Width, still.Height, bytes);
            }
        } else if (ffprobe != null && Ffmpeg.Probe(ffprobe, file, stop) is { } facts) { (w, h) = facts.Upright; if (facts.DurationMs > 0) length = facts.DurationMs / 1000; }
        if (w <= 0 || h <= 0) return ([], 1, 0, 0, bytes);
        double fit = Math.Min(1, Math.Min((double)side / Math.Max(w, h), Math.Sqrt(RealBytes / Math.Max(1.0, (double)w * h * 4 * most))));
        var read = MovingMaker.Preview(ffmpeg, file, new Part(0, Math.Max(40, length * 1000)), w, h, Math.Max(2, (int)Math.Round(Math.Max(w, h) * fit)), most, rate > 0 ? rate : most / Math.Max(0.05, length), out double real, stop);
        return (read, real, w, h, bytes);
    }

    // Which moment of the original each picture of the file shows.
    static double[] RealTimes(MovingRequest request, int count) {
        var o = request.Options;
        double seconds = request.Part.LengthMs / 1000, blend = o.BlendFor(seconds), length = o.Length(seconds);
        var times = new double[count];
        for (int i = 0; i < count; i++) {
            double at = Math.Min(length * (i + 0.5) / Math.Max(1, count), length - o.Hold) + blend, once = seconds / o.Speed, all = o.Play == MovingPlay.ThereAndBack ? once * 2 : once;
            at %= Math.Max(0.001, all);
            double there = o.Play == MovingPlay.Backward ? once - at : at > once ? 2 * once - at : at;
            times[i] = request.Part.StartMs + Math.Clamp(there * o.Speed, 0, seconds) * 1000;
        }
        return times;
    }

    // ----- what is said about it -----

    // The little label over the preview: "paused", the progress when nothing else is moving, or a problem. The card (one
    // line over the strip while the choices are folded away) says the rest.
    void SetStatus() {
        if (gone) return;
        playWords.Text = (held ? MovingTexts.Play : MovingTexts.Pause).Now;
        playMark.IsVisible = held;
        pauseMark.IsVisible = !held;
        bool making = preparing >= 0;
        // While the preview plays nothing sits on it: the card (or the line over the strip) already says what it is. (While
        // spots are drawn a click on it doesn't play.)
        string words = unreadable ? MovingTexts.CouldNotRead.Now : !ready ? MovingTexts.Loading.Now : problem.Length > 0 ? problem
            : making && !draftOn ? MovingTexts.RealMakingShort.Format((int)Math.Floor(preparing * 100)) : held && !adjust.Spots.Editing ? MovingTexts.Paused.Now : "";
        status.Text = words;
        statusPill.IsVisible = words.Length > 0;
        UpdateGuide();
    }

    void ShowProgress() => guideFill.Width = Math.Max(0, guideTrack.Bounds.Width * Math.Clamp(preparing, 0, 1));

    // The card's ✕ was pressed while it said "this is the preview". From then on, for as long as this pane is open, it stays
    // away while it would say that again (the part or a choice changed) or while the part is being set (the same preview);
    // it comes back on its own when it has other news: the real file is ready, is being made with no preview to show,
    // or could not be made, or the file could not be read. The next time the pane opens it is there again.
    bool previewClosed;

    void UpdateGuide() {
        bool manual = !AutoMake, making = preparing >= 0, previewSaid = false, setting = false;
        bool real = ready && !making && !draftOn && prepared != null && PreparedFor(Request()) && (!LiveActive || liveShowingReal);
        if (LiveVideoOn && ready && problem.Length == 0 && !making && !real) {
            // Live mpv player is showing in the center: no draft preview warning card needed, keep [See the result] ready.
            guideCard.IsVisible = false;
            guideClose.IsVisible = false;
            realButton.IsEnabled = true;
            if (!realButton.IsVisible) { realButton.IsVisible = true; hintsMeasured = false; Fit(); }
            compactText.Text = prepareSoon.IsEnabled ? MovingTexts.RealSoon.Now :
                NeedsEffectPreview
                    ? L.P("편집 중에는 정방향으로 보입니다. [결과 보기]에서 효과를 확인하세요.", "The editor plays forward. Preview the result to check effects.")
                    : QueueHintNow();
            MakingParts.Paint(compactText, TextBlock.ForegroundProperty, "Subtle");
            return;
        }
        int percent = (int)Math.Floor(Math.Max(0, preparing) * 100);
        string make = MovingTexts.Make.Now, title, body, progress = "", foot = "";
        bool offer = false;
        if (!ready) { title = unreadable ? MovingTexts.CouldNotRead.Now : MovingTexts.Loading.Now; body = ""; }
        else if (problem.Length > 0) { title = MovingTexts.RealFailed.Now; body = problem; offer = manual; }
        else if (real) {
            title = MovingTexts.RealReady.Now;
            body = (preparedPictures > 0 ? MovingTexts.RealAsIs : MovingTexts.RealLong).Now;
            foot = MovingTexts.RealMake.Format(make) + "\n\n" + (manual ? MovingTexts.RealBackAsk : MovingTexts.RealBackAuto).Now;
        } else if (model.Dragging is StripModel.StartHandle or StripModel.EndHandle) {
            title = MovingTexts.Setting.Now;
            body = MovingTexts.SettingBody.Now;
            if (!manual) foot = MovingTexts.SettingFoot.Now;
            setting = true;
        } else if (!draftOn && making) {
            // The preview couldn't be shown (or isn't there yet), so only the real file's progress is.
            title = MovingTexts.RealMaking.Now;
            progress = MovingTexts.RealMakingShort.Format(percent);
            body = MovingTexts.RealMakingBody.Now;
        } else {
            title = MovingTexts.PreviewNow.Now;
            previewSaid = true;
            double apart = (draft?.PartStep(model.Start, model.End) ?? AppState.Settings.Get(AppSettings.MovingPreviewStep)) / 1000.0;
            body = MovingTexts.PreviewBody.Format(apart.ToString("0.###", L.Culture));
            if (manual) {
                foot = MovingTexts.PreviewAsk.Format(make);
                if (making) progress = MovingTexts.RealBehind.Format(percent); else offer = true;
            } else {
                progress = making ? MovingTexts.RealBehind.Format(percent) : MovingTexts.RealSoon.Now;
                foot = MovingTexts.PreviewAuto.Format(make);
            }
        }
        guideClose.IsVisible = previewSaid;
        guideCard.IsVisible = !(previewClosed && (previewSaid || setting));
        guideTitle.Text = TextRules.KeepWords(title);
        MakingParts.Paint(guideTitle, TextBlock.ForegroundProperty, real ? "Accent" : "Text");
        guideBody.Text = TextRules.KeepWords(body);
        guideBody.IsVisible = body.Length > 0;
        guideProgress.Text = TextRules.KeepWords(progress);
        guideProgress.IsVisible = progress.Length > 0;
        guideTrack.IsVisible = making && problem.Length == 0;
        ShowProgress();
        guideFoot.Text = TextRules.KeepWords(foot);
        guideFoot.IsVisible = foot.Length > 0;
        realButton.IsEnabled = offer;
        // (Made by itself, there is nothing to ask for.)
        if (realButton.IsVisible != manual) { realButton.IsVisible = manual; hintsMeasured = false; Fit(); }
        compactText.Text = title + (progress.Length == 0 ? "" : "  ·  " + progress);
        MakingParts.Paint(compactText, TextBlock.ForegroundProperty, real ? "Accent" : "Subtle");
    }

    void UpdateSummary() {
        if (gone) return;
        ShowNumbers();
        if (!ready) { summary.Text = ""; return; }
        var request = Request();
        var o = request.Options;
        double part = request.Part.LengthMs / 1000, seconds = o.Length(part), mb;
        int pictures = o.Pictures(part);
        string size;
        if (PreparedFor(request)) {
            if (prepared is { EncodedRate: > 0 } result) {
                o = o with { Rate = result.EncodedRate };
                pictures = o.Pictures(part) + (int)Math.Ceiling(o.Hold * o.Rate);
                seconds = o.Length(part);
            }
            mb = preparedBytes / 1048576.0;
            size = mb < 1 ? MovingTexts.JustKb.Format(Math.Max(1, Math.Round(preparedBytes / 1024.0)).ToString("N0", L.Culture)) : MovingTexts.JustMb.Format(Mb(mb));
            // The real picture size: a small original can't fill the size picked.
            if (preparedWidth > 0) size = preparedWidth + "×" + preparedHeight + " · " + size;
            if (preparedPictures > 0) { pictures = preparedPictures; seconds = preparedSeconds; }
        } else {
            mb = o.Guess(part, cutPixels, Aspect);
            size = mb < 1 ? MovingTexts.AboutKb.Format((Math.Max(1, Math.Round(mb * 1024 / 10)) * 10).ToString("N0", L.Culture)) : MovingTexts.AboutMb.Format(Mb(mb));
        }
        string words = MovingTexts.Summary.Format(seconds, pictures, size);
        if (o.TakesSound && PreparedFor(request) && prepared is { HasAudio: false })
            words += L.P(" · 소리 없음", " · No audio");
        if (o.LimitMb > 0) {
            string goal = Mb(o.LimitMb) + "MB";
            words += (mb <= o.LimitMb ? MovingTexts.FitsUnder : PreparedFor(request) ? MovingTexts.FitsNot : MovingTexts.FitsWill).Format(goal);
        }
        summary.Text = words;
        // Very large files are only pointed out, never blocked.
        summary.Classes.Set("amber", mb >= 50);
        summary.Classes.Set("subtle", mb < 50);
    }

    static string Mb(double mb) => mb.ToString(mb >= 10 ? "0" : mb >= 0.1 ? "0.0" : "0.0#", L.Culture);
}
