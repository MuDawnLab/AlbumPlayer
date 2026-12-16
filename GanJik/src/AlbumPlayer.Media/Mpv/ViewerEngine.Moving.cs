using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

/// <summary>Live playback state pushed from MovingPane to ViewerEngine while making a GIF in the viewer.</summary>
public sealed record MovingLiveState {
    public double StartMs { get; init; }
    public double EndMs { get; init; }
    public double Speed { get; init; } = 1;
    public AdjustValues Adjust { get; init; }
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public CropFraction Crop { get; init; } = CropFraction.Whole;
    public double Turn { get; init; }
    public bool Paused { get; init; }
    public MovingOptions? TextOptions { get; init; }
    public string FontsFolder { get; init; } = "";
}

// Live video playback inside the viewer while making a GIF: mpv stays visible in the center and loops [StartMs.
// EndMs] with real-time adjustments, rotation, speed, crop overlay and text overlay; when MovingPane closes, the
// viewer's previous state is cleanly restored.
public sealed partial class ViewerEngine {
    const string MovingTextId = "2";

    sealed class MovingSaved {
        public required Look Look;
        public required ViewPose Pose;
        public required int Turn;
        public required bool FitTurned;
        public CropFraction? FitCrop;
        public ViewPose? FitCropPose;
        public required double Speed;
        public required bool Paused;
        public double? PartStart, PartEnd;
        public required bool PartRepeat;
        public DrawnArea? EnlargedArea;
        public DrawnArea? Area;
        public required bool AreaEditing;
        public required bool SpotsEditing;
    }

    sealed class MovingLive(MovingSaved saved, MovingLiveState state) {
        public readonly MovingSaved Saved = saved;
        public MovingLiveState State = state;
        public bool PartDropped;
        public bool ClickDown;
        public bool DraggingText;
        public bool TextMoved;
        public PointD TextGrab;
        public RectD PictureBox;
        public RectD TextBox;
        public bool TextOverlayOn;
        public string TextOverlayKey = "";
        public long TextOverlayRound;
    }

    MovingLive? movingLive;

    /// <summary>True while the viewer's live player is driving MovingPane.</summary>
    public bool MovingOn => movingLive != null;

    /// <summary>Raised on the worker when the user clicks the live video to toggle pause/play.</summary>
    public event Action<bool>? MovingPausedChanged;
    /// <summary>Raised on the worker while the user drags the text overlay on the live video.</summary>
    public event Action<double, double>? MovingTextMoved;
    /// <summary>Raised on the worker when the user finishes dragging the text overlay.</summary>
    public event Action? MovingTextMoveEnded;

    /// <summary>Enters live GIF mode, saving the viewer's current state to restore on <see cref="EndMoving"/>.</summary>
    public void BeginMoving(MovingLiveState state) => session.Post(() => {
        if (letGo) return;
        if (movingLive == null) {
            if (drag != Drag.None) CancelDrags();
            CloseStyleBar(back: false);
            HidePreview();
            var saved = new MovingSaved {
                Look = LookNow,
                Pose = pose,
                Turn = turn,
                FitTurned = fitTurned,
                FitCrop = fitCrop,
                FitCropPose = fitCropPose,
                Speed = speed,
                Paused = paused,
                PartStart = part.Start,
                PartEnd = part.End,
                PartRepeat = part.Repeat,
                EnlargedArea = enlargedArea,
                Area = area.Area,
                AreaEditing = area.Editing,
                SpotsEditing = spots.Editing,
            };
            enlargedArea = null;
            if (area.Editing) area.StopEditing(AreaViewNow);
            if (spots.Editing) spots.SetEditing(false);
            movingLive = new MovingLive(saved, state);
            barVisible = false;
            titleVisible = false;
            ApplyMovingState(state, first: true, seekToStart: true);
            ApplyEndWay(force: true);
            dirty = true;
            Publish();
        } else {
            ApplyMovingState(state, first: false, seekToStart: false);
        }
    });

    /// <summary>Updates loop range, speed, adjustments, rotation, crop, pause or text while in live GIF mode.</summary>
    public void UpdateMoving(MovingLiveState state, bool seekToStart = false) => session.Post(() => {
        if (letGo || movingLive == null) return;
        ApplyMovingState(state, first: false, seekToStart: seekToStart);
    });

    /// <summary>Seeks the live video to an exact moment (e.g., clicking on the scene strip or D/F stepping).</summary>
    public void MovingSeek(double ms, bool pause = true) => session.Post(() => {
        if (letGo || movingLive == null || !Motion) return;
        if (pause && !paused) {
            paused = true;
            movingLive.State = movingLive.State with { Paused = true };
            session.Set("pause", true);
        }
        SeekTo(ms);
        dirty = true;
        Publish();
    });

    /// <summary>Pauses or resumes the live video while in GIF mode.</summary>
    public void MovingSetPaused(bool pause) => session.Post(() => {
        if (letGo || movingLive == null || !Motion) return;
        SetMovingPaused(pause, notify: false);
    });

    /// <summary>Leaves live GIF mode and restores the viewer's previous look, pose, speed, loop and bar.</summary>
    public void EndMoving() => session.Post(() => {
        if (letGo || movingLive is not { } live) return;
        ClearMovingTextOverlay(live);
        movingLive = null;
        var s = live.Saved;
        enlargedArea = s.EnlargedArea;
        SetLook(s.Look);
        if (spots.Editing != s.SpotsEditing) spots.SetEditing(s.SpotsEditing);
        turn = s.Turn;
        pose = s.Pose;
        fitTurned = s.FitTurned;
        fitCrop = s.FitCrop;
        fitCropPose = s.FitCropPose;
        speed = s.Speed;
        session.Set("speed", speed);
        RateChanged();
        if (!live.PartDropped) {
            part.Clear();
            if (s.PartStart is { } a) part.Mark(true, a, PartGap);
            if (s.PartEnd is { } b) part.Mark(false, b, PartGap);
            part.Repeat = s.PartRepeat;
        }
        ApplyPartLoop(false);
        ApplyPose();
        ApplyEndWay(force: true);
        if (Motion && paused != s.Paused) {
            paused = s.Paused;
            session.Set("pause", paused);
            if (!paused) KeepSilence();
        }
        Arrange();
        dirty = true;
        Publish();
    });

    void SetMovingPaused(bool pause, bool notify) {
        if (movingLive is not { } live) return;
        live.State = live.State with { Paused = pause };
        if (Motion) {
            if (!pause && live.State.EndMs > live.State.StartMs + 20 && (positionMs < live.State.StartMs - 50 || positionMs > live.State.EndMs + 50))
                SeekTo(live.State.StartMs);
            if (paused != pause) {
                paused = pause;
                session.Set("pause", paused);
                if (!paused) KeepSilence();
            }
        }
        dirty = true;
        Publish();
        if (notify) MovingPausedChanged?.Invoke(pause);
    }

    void ApplyMovingState(MovingLiveState state, bool first, bool seekToStart) {
        if (movingLive is not { } live) return;
        var prev = live.State;
        live.State = state;

        // 1. A-B loop range
        bool loopChanged = first || Math.Abs(state.StartMs - prev.StartMs) > 0.5 || Math.Abs(state.EndMs - prev.EndMs) > 0.5;
        if (loopChanged && Motion) {
            if (state.EndMs > state.StartMs + 20) {
                session.Set("ab-loop-a", (state.StartMs / 1000.0).ToString("0.######", Inv));
                session.Set("ab-loop-b", (state.EndMs / 1000.0).ToString("0.######", Inv));
            } else {
                session.Set("ab-loop-a", "no");
                session.Set("ab-loop-b", "no");
            }
        }
        if (Motion && (seekToStart || (loopChanged && !paused && state.EndMs > state.StartMs + 20 && (positionMs < state.StartMs - 50 || positionMs > state.EndMs + 50)))) {
            SeekTo(state.StartMs);
        }

        // 2. Speed
        double targetSpeed = Math.Clamp(state.Speed, 0.2, 4);
        if (first || Math.Abs(targetSpeed - speed) > 0.001) {
            speed = targetSpeed;
            session.Set("speed", speed);
            RateChanged();
        }

        // 3. Adjustments & spots
        var targetLook = new Look(Light.Level(state.Adjust.Brightness), Light.Style(state.Adjust.Brightness), state.Adjust, state.Spots);
        if (first || targetLook != LookNow) SetLook(targetLook);

        // 4. Rotation
        if (first || Math.Abs(state.Turn - prev.Turn) > 0.01) {
            turn = (((int)Math.Round(state.Turn) % 360) + 360) % 360;
            pose = new ViewPose(state.Turn, 1, 0, 0);
            fitTurned = Math.Abs(state.Turn) > 0.01;
            ApplyPose();
        } else if (first) {
            ApplyPose();
        }

        // 5. Pause
        if (Motion && (first || state.Paused != paused)) {
            paused = state.Paused;
            session.Set("pause", paused);
            if (!paused) KeepSilence();
        }

        // 6. Crop overlay + text overlay
        if (first || state.Crop != prev.Crop || Math.Abs(state.Turn - prev.Turn) > 0.01) dirty = true;
        UpdateMovingTextOverlay(live);
        Publish();
    }

    // The rectangle on screen (in mpv pixels) where the cropped GIF picture sits.
    RectD MovingPictureRect(MovingLive live) {
        if (AreaViewNow is not { } v) return default;
        var c = live.State.Crop;
        if (c.IsEmpty || c == CropFraction.Whole) {
            var left = v.Middle.X - v.Picture.Width / 2;
            var top = v.Middle.Y - v.Picture.Height / 2;
            return new RectD(left, top, v.Picture.Width, v.Picture.Height);
        }
        var shown = new DrawnArea(new RectD(c.X, c.Y, c.Width, c.Height), live.State.Turn);
        var (middle, boxSize, tilt) = AreaModel.ToScreen(v, shown);
        var corners = AreaModel.Corners(middle, boxSize, tilt);
        return AreaModel.Bounds(corners);
    }

    void ClearMovingTextOverlay(MovingLive live) {
        live.TextOverlayRound++;
        live.TextOverlayKey = "";
        live.TextBox = default;
        if (live.TextOverlayOn) {
            live.TextOverlayOn = false;
            session.Command("overlay-remove", MovingTextId);
        }
    }

    void UpdateMovingTextOverlay(MovingLive live) {
        if (live.State.TextOptions is not { } o || string.IsNullOrWhiteSpace(o.Text) || size.Width <= 0 || size.Height <= 0) {
            ClearMovingTextOverlay(live);
            return;
        }
        var pic = MovingPictureRect(live);
        if (pic.Width < 16 || pic.Height < 16) {
            ClearMovingTextOverlay(live);
            return;
        }
        live.PictureBox = pic;
        string key = string.Create(Inv, $"{o.Text}|{o.TextX:0.###}|{o.TextY:0.###}|{o.TextSize:0.##}|{o.TextColor}|{o.EdgeColor}|{o.Edge:0.##}|{o.Font}|{o.Band}|{o.BandColor}|{o.BandStrength:0.##}|{(int)pic.Left},{(int)pic.Top},{(int)pic.Width},{(int)pic.Height}");
        if (key == live.TextOverlayKey && live.TextOverlayOn) return;
        live.TextOverlayKey = key;
        long round = ++live.TextOverlayRound;
        string fonts = live.State.FontsFolder;
        Task.Run(() => {
            var made = MovingText.Alone(o, pic.Width, pic.Height, fonts);
            if (made == null) return ((SkiaSharp.SKBitmap?)null, default(TextPlace), 0.0, 0.0);
            var place = MovingText.Place(o, pic.Width, pic.Height, fonts);
            return ((SkiaSharp.SKBitmap?)made.Value.Picture, place, made.Value.OverX, made.Value.OverY);
        }).ContinueWith(task => {
            if (!task.IsCompletedSuccessfully) return;
            var (bitmap, place, overX, overY) = task.Result;
            if (bitmap == null) return;
            session.Post(() => {
                try {
                    if (letGo || movingLive != live || live.TextOverlayRound != round) return;
                    live.TextBox = new RectD(pic.Left + place.Left, pic.Top + place.Top, place.Width, place.Height);
                    int x = Math.Clamp((int)Math.Round(pic.Left + place.Left - overX), 0, Math.Max(0, (int)size.Width - 1));
                    int y = Math.Clamp((int)Math.Round(pic.Top + place.Top - overY), 0, Math.Max(0, (int)size.Height - 1));
                    int w = bitmap.Width, h = bitmap.Height, stride = bitmap.RowBytes;
                    if (w <= 0 || h <= 0 || stride <= 0) return;
                    PutMovingTextBitmap(live, bitmap.GetPixels(), w, h, stride, x, y);
                } finally {
                    bitmap.Dispose();
                }
            });
        }, TaskScheduler.Default);
    }

    unsafe void PutMovingTextBitmap(MovingLive live, nint pixels, int w, int h, int stride, int x, int y) {
        int bytes = stride * h;
        byte* block = (byte*)NativeMemory.Alloc((nuint)bytes);
        new ReadOnlySpan<byte>((void*)pixels, bytes).CopyTo(new Span<byte>(block, bytes));
        ulong number = ++overlayNumber;
        overlayBlocks[number] = (nint)block;
        live.TextOverlayOn = true;
        session.Command((_, _) => { if (overlayBlocks.Remove(number, out nint kept)) NativeMemory.Free((void*)kept); },
            "overlay-add", MovingTextId, x.ToString(Inv), y.ToString(Inv),
            "&" + ((ulong)block).ToString(Inv), "0", "bgra", w.ToString(Inv), h.ToString(Inv), stride.ToString(Inv));
    }

    bool MovingOnMouse(HostMouseEvent e) {
        if (movingLive is not { } live) return false;
        var p = new PointD(e.X, e.Y);
        switch (e.Kind) {
            case HostMouse.Move:
                pointer = p;
                pointerInside = true;
                if (live.DraggingText) {
                    var pic = live.PictureBox;
                    if (pic.Width > 1 && pic.Height > 1 && live.State.TextOptions is { } to) {
                        double cx = p.X - live.TextGrab.X, cy = p.Y - live.TextGrab.Y;
                        double nx = Math.Round(Math.Clamp((cx - pic.Left) / pic.Width, 0, 1) * 1000) / 1000;
                        double ny = Math.Round(Math.Clamp((cy - pic.Top) / pic.Height, 0, 1) * 1000) / 1000;
                        live.TextMoved = true;
                        live.State = live.State with { TextOptions = to with { TextX = nx, TextY = ny } };
                        UpdateMovingTextOverlay(live);
                        MovingTextMoved?.Invoke(nx, ny);
                    }
                    return true;
                }
                host.Video.Cursor = !live.TextBox.IsEmpty && HitTextBox(live.TextBox, p) ? HostCursor.SizeAll : HostCursor.Arrow;
                return true;
            case HostMouse.Leave:
                pointerInside = false;
                if (!live.DraggingText) host.Video.Cursor = HostCursor.Arrow;
                return true;
            case HostMouse.LeftDown:
            case HostMouse.LeftDouble:
                pointer = p;
                if (!live.TextBox.IsEmpty && HitTextBox(live.TextBox, p)) {
                    live.DraggingText = true;
                    live.TextMoved = false;
                    live.TextGrab = new PointD(p.X - (live.TextBox.Left + live.TextBox.Width / 2), p.Y - (live.TextBox.Top + live.TextBox.Height / 2));
                    host.Video.Cursor = HostCursor.SizeAll;
                } else {
                    live.ClickDown = true;
                }
                return true;
            case HostMouse.LeftUp:
                if (live.DraggingText) {
                    live.DraggingText = false;
                    host.Video.DropCapture();
                    if (live.TextMoved) MovingTextMoveEnded?.Invoke();
                    return true;
                }
                if (live.ClickDown) {
                    live.ClickDown = false;
                    SetMovingPaused(!paused, notify: true);
                }
                return true;
            case HostMouse.CaptureLost:
                if (live.DraggingText) {
                    live.DraggingText = false;
                    if (live.TextMoved) MovingTextMoveEnded?.Invoke();
                }
                live.ClickDown = false;
                return true;
            default:
                return true;
        }
    }

    static bool HitTextBox(RectD box, PointD p) => p.X >= box.Left - 8 && p.X <= box.Right + 8 && p.Y >= box.Top - 6 && p.Y <= box.Bottom + 6;
}
