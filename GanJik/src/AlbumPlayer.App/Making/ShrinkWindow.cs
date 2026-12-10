using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Making;

/// <summary>Right-click a GIF or WebP → [Make this moving picture smaller…]: a copy under a size you pick, saved beside it.
/// The file itself stays as it is.</summary>
public sealed class ShrinkWindow : AppWindow {
    readonly Catalog catalog;
    readonly string path;
    readonly StackPanel page = new() { Margin = new Thickness(24, 14, 24, 20) };
    // Takes the keyboard from a box once its number is taken, so Enter and Esc are the window's again.
    readonly Border sink = new() { Focusable = true, FocusAdorner = null, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    CancellationTokenSource? work;
    bool gone;

    public static ShrinkWindow Open(Window? owner, Catalog catalog, string path) {
        var window = new ShrinkWindow(catalog, path);
        if (owner != null) { window.WindowStartupLocation = WindowStartupLocation.CenterOwner; window.ShowInTaskbar = false; window.Show(owner); } else window.Show();
        return window;
    }

    ShrinkWindow(Catalog catalog, string path) : base(false) {
        this.catalog = catalog;
        this.path = path;
        CanResize = false;
        SetBaseSize(500, 340, 400, 240);
        SizeToContent = SizeToContent.Height;
        Tx.Follow(this, w => w.Title = MovingTexts.Shrink.Now);
        Body = new Panel { Children = { sink, page } };
        Closed += (_, _) => { gone = true; work?.Cancel(); };
        // (The size is asked of the disk behind.)
        catalog.Disk.Run(path, WorkRank.OnScreen, () => new System.IO.FileInfo(path) is { Exists: true } info ? info.Length : -1).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (gone) return;
            long bytes = task.IsCompletedSuccessfully ? task.Result : -1;
            if (bytes <= 0) { page.Children.Clear(); Line(MovingTexts.ShrinkFailed.Now, 16, strong: true); Line(FileTexts.NotThere.Now, 13, subtle: true, top: 6); AddClose(); return; }
            Ask(bytes);
        }), TaskScheduler.Default);
    }

    static string Mb(long bytes) { double mb = bytes / 1048576.0; return mb.ToString(mb < 0.1 ? "0.00" : mb < 10 ? "0.0" : "0", L.Culture) + "MB"; }

    TextBlock Line(string words, double size, bool subtle = false, bool strong = false, double top = 0) {
        var line = MakingParts.Say(null, size, subtle, wrap: true);
        line.Text = TextRules.KeepWords(words);
        if (strong) line.FontWeight = FontWeight.SemiBold;
        line.Margin = new Thickness(0, top, 0, 0);
        page.Children.Add(line);
        return line;
    }

    Button AddClose(bool primary = true) {
        var close = MakingParts.Btn(MovingTexts.Close, Close, primary);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 16, 0, 0);
        page.Children.Add(close);
        return close;
    }

    void Ask(long bytes) {
        page.Children.Clear();
        Line(PathText.NameOf(path), 16, strong: true);
        Line(MovingTexts.ShrinkNow.Format(Mb(bytes)), 13, subtle: true, top: 4);
        NumberBox Row(LocalText name, NumberBox box, double top) {
            var label = MakingParts.Say(name, 13);
            label.Width = 120;
            page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, top, 0, 0), Children = { label, box } });
            box.Done += () => sink.Focus();
            return box;
        }
        double half = Math.Clamp(Math.Round(bytes / 1048576.0 * 0.5, 1), 0.1, 20);
        target = Row(MovingTexts.ShrinkUnder, new NumberBox(half, 0.1, 500, 0.1, new LocalText("MB", "MB"), MovingTexts.LimitOn, _ => { }, fine: 0.01), 16);
        quality = Row(MovingTexts.Quality, new NumberBox(75, 1, 100, 5, MovingTexts.ShrinkNumber, MovingTexts.ShrinkQuality, _ => { }), 8);
        Line(MovingTexts.ShrinkHow.Now, 12, subtle: true, top: 10);
        var close = MakingParts.Btn(MovingTexts.Close, Close);
        close.Margin = new Thickness(0, 0, 6, 0);
        go = MakingParts.Btn(MovingTexts.ShrinkGo, () => { sink.Focus(); Run(target!.Value, (int)quality!.Value); }, primary: true);
        go.MinWidth = 96;
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { close, go } });
        Asked = true;
        sink.Focus();
    }

    NumberBox? target, quality;
    Button? go;

    void Run(double mb, int how) {
        page.Children.Clear();
        Line(MovingTexts.ShrinkWorking.Now, 16, strong: true);
        var bar = new ProgressBar { Height = 8, MinHeight = 0, Maximum = 1, Margin = new Thickness(0, 14, 0, 0) };
        page.Children.Add(bar);
        var stop = MakingParts.Btn(MovingTexts.Cancel, () => work?.Cancel());
        stop.HorizontalAlignment = HorizontalAlignment.Right;
        stop.Margin = new Thickness(0, 16, 0, 0);
        page.Children.Add(stop);
        // Why it waits, while it does (a video plays, another making goes first: the line of makings).
        var why = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = false, Classes = { "subtle" } };
        page.Children.Insert(page.Children.IndexOf(bar) + 1, why);
        work = new CancellationTokenSource();
        double told = -1;
        catalog.ShrinkMoving(path, mb, how, share => { if (Math.Abs(share - told) < 0.01) return; told = share; Dispatcher.UIThread.Post(() => bar.Value = share); }, work.Token,
                words => Dispatcher.UIThread.Post(() => { if (gone) return; why.Text = words; why.IsVisible = words.Length > 0; }))
            .ContinueWith(task => Dispatcher.UIThread.Post(() => Show(task, mb)), TaskScheduler.Default);
    }

    void Show(Task<MovingShrink.Result?> task, double mb) {
        work = null;
        if (gone) return;
        page.Children.Clear();
        var made = task.IsCompletedSuccessfully ? task.Result : null;
        if (made == null) {
            bool stopped = task.IsCanceled || task.Exception?.GetBaseException() is OperationCanceledException;
            Line((stopped ? MovingTexts.ShrinkStopped : MovingTexts.ShrinkFailed).Now, 16, strong: true);
            if (task.IsCompletedSuccessfully) Line(MovingTexts.ShrinkStill.Now, 13, subtle: true, top: 6);
            else if (!stopped && task.Exception != null) { ErrorLog.Quiet(task.Exception); Line(FriendlyError.Explain(task.Exception), 13, subtle: true, top: 6); }
        } else {
            var line = Line("", 18, strong: true);
            catalog.Disk.Run(path, WorkRank.OnScreen, () => new System.IO.FileInfo(path).Length).ContinueWith(size => Dispatcher.UIThread.Post(() => line.Text = Mb(size.IsCompletedSuccessfully ? size.Result : 0) + " → " + Mb(made.Bytes)), TaskScheduler.Default);
            Line((made.Over ? MovingTexts.ShrinkOver : MovingTexts.ShrinkFits).Now, 13, subtle: true, top: 6);
            Line(PathText.NameOf(made.File), 12, subtle: true, top: 6);
            var folder = MakingParts.Btn(MovingTexts.ShrinkOpen, () => { if (PathText.Parent(made.File) is { } where) FolderWindows.Open(AlbumPlayer.Core.Place.Folder(where)); });
            folder.HorizontalAlignment = HorizontalAlignment.Left;
            folder.Margin = new Thickness(0, 14, 0, 0);
            page.Children.Add(folder);
            // Folder windows showing it read it again.
            if (PathText.Parent(made.File) is { } changed) catalog.Open(changed, WorkRank.Soon, fresh: true);
        }
        AddClose();
        LastForChecks = made;
        DoneForChecks = true;
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.Enter && Asked && work == null && !DoneForChecks && e.Source is not Button) { Run(target!.Value, (int)quality!.Value); e.Handled = true; }
    }

    internal bool Asked { get; private set; }
    internal bool DoneForChecks { get; private set; }
    internal MovingShrink.Result? LastForChecks { get; private set; }
    internal (NumberBox? Target, NumberBox? Quality, Button? Go) PartsForChecks => (target, quality, go);
    internal string WordsForChecks => string.Join(" / ", page.Children.OfType<TextBlock>().Select(t => (t.Text ?? "").Replace("⁠", "")));
}
