using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Making;

// Live video mode: when opened in a ViewerWindow, mpv stays visible in the center looping [Start.End] with real-time
// adjustments, rotation, speed, crop box and text overlay; the right settings column and bottom scene strip dock
// directly around the video. [See the result] temporarily swaps the center to PreviewStage to play the actual
// generated GIF/WebP/MP4, with a button to return.
public sealed partial class MovingPane {
    ViewerWindow? liveWindow;
    DockPanel? liveBack;
    Panel? liveCenter;
    VideoArea? liveVideo;
    ViewerEngine? liveEngine;
    Button? backToVideoButton;
    bool liveMounted, liveShowingReal;

    bool LiveActive => liveMounted && liveEngine != null;
    bool LiveVideoOn => LiveActive && !liveShowingReal && cropHost == null;

    internal void MountLive(ViewerWindow window, DockPanel back, Panel centerHost, VideoArea video, ViewerEngine? engine) {
        if (liveMounted || gone) return;
        liveWindow = window;
        liveBack = back;
        liveCenter = centerHost;
        liveVideo = video;
        liveMounted = true;

        // Detach bottom strip, right settings column, and result preview host from the fallback standalone page.
        MakingParts.Detach(under);
        MakingParts.Detach(rightScroll);
        MakingParts.Detach(stageCell);
        page.IsVisible = false;

        DockPanel.SetDock(rightScroll, Dock.Right);
        DockPanel.SetDock(under, Dock.Bottom);
        int centerIndex = back.Children.IndexOf(centerHost);
        if (centerIndex < 0) centerIndex = back.Children.Count;
        back.Children.Insert(centerIndex, rightScroll);
        back.Children.Insert(centerIndex + 1, under);

        // Button to close [See the result] and return to the live video player.
        backToVideoButton = MakingParts.Btn(MovingTexts.BackToVideo, CloseRealPreview).Tip(MovingTexts.BackToVideoTip, MovingTexts.BackToVideo);
        backToVideoButton.HorizontalAlignment = HorizontalAlignment.Right;
        backToVideoButton.VerticalAlignment = VerticalAlignment.Top;
        backToVideoButton.Margin = new Thickness(0, 10, 12, 0);
        backToVideoButton.IsVisible = false;
        stageCell.Children.Add(backToVideoButton);
        stageCell.IsVisible = false;
        centerHost.Children.Add(stageCell);

        window.StatusChanged += OnLiveStatus;
        centerHost.SizeChanged += OnLiveSizeChanged;
        back.SizeChanged += OnLiveSizeChanged;

        if (engine != null) AttachLivePlayer(engine);
        Fit();
        SetStatus();
    }

    internal void AttachLivePlayer(ViewerEngine engine) {
        if (!liveMounted || liveEngine == engine || gone) return;
        liveEngine = engine;
        // A draft started while the player was opening must not replace a later live result.
        draftWork?.Cancel();
        draftOwed = draftOn = false;
        if (ready) ReadyForChecks = true;
        engine.MovingPausedChanged += OnLivePausedChanged;
        engine.MovingTextMoved += OnLiveTextMoved;
        engine.MovingTextMoveEnded += OnLiveTextMoveEnded;
        SyncLive(begin: true, seekToStart: true);
        SetStatus();
    }

    internal void UnmountLive() {
        if (!liveMounted) return;
        liveMounted = false;
        liveShowingReal = false;
        if (liveWindow != null) liveWindow.StatusChanged -= OnLiveStatus;
        if (liveCenter != null) liveCenter.SizeChanged -= OnLiveSizeChanged;
        if (liveBack != null) liveBack.SizeChanged -= OnLiveSizeChanged;
        if (liveEngine != null) {
            liveEngine.MovingPausedChanged -= OnLivePausedChanged;
            liveEngine.MovingTextMoved -= OnLiveTextMoved;
            liveEngine.MovingTextMoveEnded -= OnLiveTextMoveEnded;
            liveEngine.EndMoving();
            liveEngine = null;
        }
        if (cropHost != null && liveCenter != null) {
            liveCenter.Children.Remove(cropHost);
            cropHost = null;
        }
        if (liveBack != null) {
            liveBack.Children.Remove(rightScroll);
            liveBack.Children.Remove(under);
        }
        if (liveCenter != null) liveCenter.Children.Remove(stageCell);
        if (backToVideoButton != null) { stageCell.Children.Remove(backToVideoButton); backToVideoButton = null; }
        if (liveVideo != null) liveVideo.IsVisible = true;
        liveWindow = null;
        liveBack = null;
        liveCenter = null;
        liveVideo = null;
    }

    void OnLiveSizeChanged(object? sender, SizeChangedEventArgs e) => Fit();

    // A queued position update can predate a keyboard seek. While paused, keep the
    // exact cursor selected by the user for the next step and the range handles.
    bool steppedFrame;

    void OnLiveStatus(ViewerStatus status) {
        if (!LiveVideoOn || gone || !ready || !status.Motion) return;
        if (held && steppedFrame) return;
        atMs = status.PositionMs;
        strip.MarkAnywhere = false;
        strip.PlayAt(atMs);
    }

    void OnLivePausedChanged(bool pausedNow) => Dispatcher.UIThread.Post(() => {
        if (!liveMounted || gone || liveShowingReal) return;
        if (!pausedNow) steppedFrame = false;
        held = pausedNow;
        SetStatus();
    });

    void OnLiveTextMoved(double x, double y) => Dispatcher.UIThread.Post(() => {
        if (!liveMounted || gone) return;
        options = (options with { TextX = x, TextY = y }).Clamped();
        textX.Put(Math.Round(x * 1000) / 10);
        textY.Put(Math.Round(y * 1000) / 10);
    });

    void OnLiveTextMoveEnded() => Dispatcher.UIThread.Post(() => {
        if (!liveMounted || gone) return;
        Changed();
    });

    MovingLiveState BuildLiveState() => new() {
        StartMs = model.Start,
        EndMs = model.End,
        Speed = options.Speed,
        Adjust = adjust.Values,
        Spots = spots,
        Crop = crop,
        Turn = turn,
        Paused = held || liveShowingReal,
        TextOptions = options,
        FontsFolder = FontsFolder,
    };

    void SyncLive(bool begin = false, bool seekToStart = false) {
        if (!LiveActive || gone) return;
        if (begin || seekToStart) steppedFrame = false;
        var state = BuildLiveState();
        if (begin) liveEngine!.BeginMoving(state);
        else liveEngine!.UpdateMoving(state, seekToStart: seekToStart);
    }

    void ShowLiveResultOverlay(bool show) {
        if (!liveMounted) return;
        liveShowingReal = show;
        if (show) {
            liveEngine?.MovingSetPaused(true);
            if (liveVideo != null) liveVideo.IsVisible = false;
            stageCell.IsVisible = true;
            if (backToVideoButton != null) backToVideoButton.IsVisible = true;
            FitMiddle(Aspect);
        } else {
            stage.Hold = true;
            stageCell.IsVisible = false;
            if (backToVideoButton != null) backToVideoButton.IsVisible = false;
            if (cropHost == null && liveVideo != null) liveVideo.IsVisible = true;
            if (cropHost == null) {
                SyncLive(seekToStart: false);
                liveEngine?.MovingSetPaused(held);
            }
            SetStatus();
        }
    }

    void CloseRealPreview() {
        if (!liveShowingReal) return;
        draftOn = false;
        showingOwn = false;
        ShowLiveResultOverlay(false);
        SetStatus();
    }
}
