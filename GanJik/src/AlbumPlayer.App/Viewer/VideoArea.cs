using Avalonia.Controls;
using Avalonia.Platform;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The place in a large view where the video is: a native child window (<see cref="VideoHost"/>) that the
/// toolkit keeps in position, and that mpv draws in. Nothing of the toolkit is ever drawn over it; what shows on
/// top of the picture (the bar, notices, the box) is drawn by mpv inside the video.
/// </summary>
public sealed class VideoArea : NativeControlHost {
    VideoHost? host;

    /// <summary>The native window, once the area is on screen.</summary>
    public VideoHost? Host => host;

    /// <summary>Raised on the screen thread when the native window exists.</summary>
    public event Action<VideoHost>? Ready;

    /// <summary>Every mouse message over the video, on the screen thread. Whoever listens only queues it.</summary>
    public Action<HostMouseEvent>? Mouse { get; set; }

    public VideoArea() {
        Focusable = false;
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) {
        host = new VideoHost(parent.Handle, e => Mouse?.Invoke(e));
        var made = host;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (ReferenceEquals(host, made)) Ready?.Invoke(made); });
        return new PlatformHandle(host.Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control) {
        host?.Dispose();
        host = null;
    }
}
