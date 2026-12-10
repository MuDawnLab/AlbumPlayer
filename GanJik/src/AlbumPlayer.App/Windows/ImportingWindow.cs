using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The Store's copy, the first time it starts after the copy from GitHub was used: while the thumbnails and records come over
/// (StoreImport), the first folder window waits for them, and this small window says so, with how many of how many files are here.
/// Nothing to choose: it closes by itself when the first window comes. Closed by the person, the bringing over goes on behind it.
/// </summary>
public sealed class ImportingWindow : AskingWindow {
    readonly ProgressBar bar = new() { Height = 8, MinHeight = 0, Maximum = 1, Margin = new Thickness(0, 14, 0, 0) };
    readonly TextBlock count;
    readonly DispatcherTimer ticker;

    public ImportingWindow() : base(Texts.ImportTitle, 440) {
        // Nothing else is on screen yet: in the middle of it, and in the taskbar, so the program can be found while it waits.
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Line(Texts.ImportLead.Now, 15, top: 0).FontWeight = FontWeight.SemiBold;
        Line(Texts.ImportBody.Now, 13, subtle: true);
        Page.Children.Add(bar);
        count = Line("", 12.5, subtle: true, top: 6);
        // Four times a second, two numbers read: nothing else runs on the screen thread while this waits.
        ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick());
        Opened += (_, _) => { Tick(); ticker.Start(); };
        Closed += (_, _) => ticker.Stop();
    }

    void Tick() {
        var (done, total) = StoreImport.Progress;
        if (total <= 0) return;
        bar.Value = Math.Clamp((double)done / total, 0, 1);
        count.Text = Texts.ImportCount.Format(done, total);
    }
}
