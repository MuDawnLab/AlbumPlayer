using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

// Making a moving picture in the large view itself: everything of it is Making.MovingPane, which stands where the
// video and the columns are. What the preview shows (backward, back and forth, the smooth loop, the text) no player
// can show, so the player is paused and its area is put out of sight meanwhile (it is a window of its own, which
// nothing can be drawn over). The player itself is neither closed nor opened again, and is told nothing but to pause:
// when it is over, what was on is there as it was. Each large view has its own; from the album a large view comes up
// that is there only for this, without a player.
public sealed partial class ViewerWindow {
    readonly Panel movingHost = new() { IsVisible = false };
    // Takes the keyboard when it is over, so the keys are the large view's again.
    readonly Border keySink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    MovingPane? moving;
    bool onlyMoving;
    // The small windows that were up belong to the video, and come back with it.
    bool adjustAside, explorerAside;

    /// <summary>The moving picture that is being put together here; null while none is.</summary>
    internal MovingPane? Moving => moving;

    /// <summary>Opened from the album only to make a moving picture: when that is done it goes, and the album is in front again.</summary>
    internal void MakeOnlyMoving(MovingStart start, Window? from) {
        onlyMoving = true;
        cameFrom = from;
        ShowMoving(new MovingPane(from, catalog, start));
    }

    // From the bar, the key, the controls window, or a thumbnail's menu.
    void BeginMoving(MovingStart start) {
        if (gone || leaving || moving != null) return;
        // (Not while a thumbnail is being made here, nor while the person is asked about something that is not saved.)
        if (pane.IsOn || Status.Cover != null) { engine?.Say(FileTexts.CoverBeingMade.Now); return; }
        if (saveAsk is { } asking) { asking.Activate(); return; }
        ShowMoving(new MovingPane(this, catalog, start, down.ToArray()));
    }

    void ShowMoving(MovingPane made) {
        moving = made;
        made.Done += EndMoving;
        bool front = IsActive || OwnedWindows.Any(w => w.IsActive);
        controls?.Close();
        light.Off();
        adjustAside = adjustPanel != null;
        adjustPanel?.Close();
        // (Hidden, not closed: a line may be being changed in it.)
        explorerAside = explorer is { IsVisible: true };
        if (explorerAside) explorer!.Hide();
        floatSleep.Stop();
        floatAwake = false;
        PlaceFloat();
        // (A drag on the picture ends, and the pointer is not over it any more.)
        engine?.Mouse(new HostMouseEvent(HostMouse.CaptureLost, 0, 0));
        engine?.Mouse(new HostMouseEvent(HostMouse.Leave, 0, 0));
        ShowStrip();
        ShowMadeColumn(Status);
        // Live mpv stays visible in centerHost; MovingPane docks its right settings column and bottom scene strip into back.
        movingHost.Children.Add(made);
        movingHost.IsVisible = true;
        movingHost.IsHitTestVisible = false;
        made.MountLive(this, back, centerHost, video, engine);
        TitleBar.IsVisible = true;
        Tx.Follow(made, _ => ShowTitle(Status));
        if (front && !IsActive && IsVisible) Activate();
        Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerMoving, rightColumn: true), DispatcherPriority.Background);
    }

    // [Make], [Close] and Esc: what was on is there again, paused.
    void EndMoving() {
        if (moving is not { } made) return;
        // A key that is still down (the Esc that ended it) is no new press here.
        down.UnionWith(made.KeysDown);
        bool began = made.Began;
        string path = made.Path;
        DropMoving();
        if (onlyMoving) {
            // (The last window of the program: while the file is made behind, the album is there. The program ends with its
            // last window, and waits only a little for what is being made.)
            if (began && FolderWindows.Open_.Count == 0 && PathText.Parent(path) is { } folder) FolderWindows.Open(Place.Folder(folder));
            Close();
            return;
        }
        endedAt = Environment.TickCount64;
        movingHost.IsVisible = false;
        movingHost.IsHitTestVisible = true;
        video.IsVisible = back.IsVisible = true;
        TitleBar.IsVisible = !IsFullScreen;
        ShowTitle(Status);
        ShowStrip();
        ShowMadeColumn(Status);
        keySink.Focus();
        Tell();
        if (!adjustAside && !explorerAside) return;
        // (Once the video area is back in its place, by which the small windows place themselves.)
        Dispatcher.UIThread.Post(() => {
            if (gone || leaving || moving != null) return;
            bool front = IsActive;
            if (explorerAside && explorer is { IsVisible: false } lines) lines.Show(this);
            if (adjustAside && adjustPanel == null) ShowAdjustPanel();
            explorerAside = adjustAside = false;
            if (front) Activate();
        }, DispatcherPriority.Background);
    }

    // [Make] and [Close] stand where the player's own [Close] is: the second press of a double click on one of them is not a
    // press on what came in its place.
    long endedAt = long.MinValue;
    bool JustEnded(HostMouse kind) => kind is HostMouse.LeftDown or HostMouse.LeftDouble or HostMouse.LeftUp && endedAt != long.MinValue && Environment.TickCount64 - endedAt < 500;

    // What is being read and made for it is stopped, and everything it holds is let go of.
    void DropMoving() {
        if (moving is not { } made) return;
        moving = null;
        made.Done -= EndMoving;
        made.UnmountLive();
        movingHost.Children.Remove(made);
        made.LetGo();
    }

    // The keys it had no use for. Full screen and "always on top" are the window's, in front of anything; another file, the
    // Recycle Bin and a thumbnail wait until it is over, and it is said; the rest of the large view's keys do nothing.
    bool MovingKey(KeyEventArgs e) {
        if (moving is not { } made || e.Source is TextBox or ComboBox or ComboBoxItem or MenuItem) return false;
        bool repeat = made.Repeats;
        var command = AppState.Settings.ViewerKeys().CommandFor(KeyCodes.From(e.PhysicalKey), KeyCodes.From(e.KeyModifiers));
        switch (command?.Id) {
            // (Enter is [Make] here, also before the video has been read.)
            case "fullScreen" when e.PhysicalKey is not (PhysicalKey.Enter or PhysicalKey.NumPadEnter): if (!repeat) ToggleFullScreen(); return true;
            case "onTop": if (!repeat) SwitchOnTop(); return true;
            case "reportProblem": if (!repeat) ProblemBox.Open(this, ProblemCase.Any(StateWords())); return true;
            case "previous": case "next": case "recycle": case "coverWindow": case "makeCover":
                if (!repeat) SayMovingOn();
                return true;
        }
        return false;
    }

    void SayMovingOn() => Notices.Show(new Notice(MovingTexts.BeingMade.Now) { Seconds = 3 });

    // Says a line in the corner of the video; while the video is out of sight, as a card in the corner of the window.
    void Corner(string text, bool stays = false, double seconds = 0) {
        if (moving != null && !video.IsVisible) Notices.Show(new Notice(text) { Seconds = seconds > 0 ? seconds : 3 });
        else engine?.Say(text, stays, seconds);
    }

    /// <summary>A notice of a folder window, said here while this view is up (ViewerWindows.SayInFront).</summary>
    internal void SayNotice(Notice notice) {
        if (moving != null && !video.IsVisible) Notices.Show(notice);
        else SayInCorner(notice);
    }

    // One line in the video's corner; one that says something failed has [Report it] at its end, as a card has.
    // Redirected folder-window notices never stick permanently over a video unless Stays is explicitly requested.
    void SayInCorner(Notice notice) {
        if (notice.Report is { } report) engine?.Offer(notice.Title, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => AlbumPlayer.App.Windows.ProblemBox.Open(this, report)));
        else {
            double seconds = notice.Seconds > 0 ? notice.Seconds
                : notice.Kind == NoticeKind.Warning ? 6
                : notice.Kind == NoticeKind.Busy ? 2.5
                : 0;
            engine?.Say(notice.Title, stays: notice.Stays, seconds: seconds);
        }
    }

    void SwitchOnTop() {
        Topmost = !Topmost;
        Tell();
        Corner((Topmost ? ViewerTexts.OnTopOn : ViewerTexts.OnTopOff).Now);
    }

    internal void BeginMovingForChecks(MovingStart start) => BeginMoving(start);

    void ShowTitle(ViewerStatus status) {
        string title = moving is { } made ? MovingTexts.Title.Now + " · " + PathText.NameOf(made.Path) : onlyFor != null ? PathText.NameOf(onlyFor.Path) : status.Item?.Name ?? "";
        if (Title != title) Title = title;
    }
}
