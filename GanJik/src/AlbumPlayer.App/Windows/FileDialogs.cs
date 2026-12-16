using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

/// <summary>The small windows that ask one thing: built the same way, as tall as what they say, over their owner.</summary>
public abstract class AskingWindow : AppWindow {
    protected readonly StackPanel Page = new() { Margin = new Thickness(22, 16, 22, 18) };
    protected readonly WrapPanel Actions = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };

    protected AskingWindow(LocalText title, double width) : base(false) {
        Tx.Follow(this, w => w.Title = title.Now);
        SetBaseSize(width, 300, 300, 160);
        SizeToContent = SizeToContent.Height;
        Height = double.NaN;   // as tall as what it says
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Body = Page;
        // Esc closes it with nothing chosen.
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
    }

    protected TextBlock Line(string text, double size = 13, bool subtle = false, double top = 8) {
        var block = new TextBlock { Text = TextRules.KeepWords(text), FontSize = size, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.5, Margin = new Thickness(0, top, 0, 0) };
        if (subtle) block.Classes.Add("subtle");
        Page.Children.Add(block);
        return block;
    }

    protected Button Action(string label, Action click, bool main = false) {
        var button = new Button { Classes = { "plain" }, Content = label, MinHeight = 32, MinWidth = 76, Margin = new Thickness(6, 4, 0, 0), IsDefault = main };
        if (main) button.Classes.Add("chosen");
        button.Click += (_, _) => click();
        Actions.Children.Add(button);
        return button;
    }

    /// <summary>The buttons go in last, under everything else.</summary>
    protected void Finish() => Page.Children.Add(Actions);

    // For the checks.
    internal StackPanel PageForChecks => Page;
    internal WrapPanel ActionsForChecks => Actions;
}

/// <summary>A yes-or-no question (several originals to the Recycle Bin, a file that is not quite the original).</summary>
public sealed class AskWindow : AskingWindow {
    public bool Yes { get; private set; }

    public AskWindow(LocalText title, string lead, string? body, string yes) : base(title, 440) {
        Line(lead, 15, top: 0).FontWeight = FontWeight.SemiBold;
        if (!string.IsNullOrEmpty(body)) Line(body, 13, subtle: true);
        Action(WorkTexts.Cancel.Now, Close);
        Action(yes, () => { Yes = true; Close(); }, main: true);
        Finish();
    }

    public static async Task<bool> Ask(Window owner, LocalText title, string lead, string? body, string yes) {
        var window = new AskWindow(title, lead, body, yes);
        await window.ShowDialog(owner);
        return window.Yes;
    }
}

/// <summary>F2: a new name for a file (its ending stays) or a folder.</summary>
public sealed class RenameWindow : AskingWindow {
    readonly TextBox box = new() { Classes = { "plain" }, FontSize = 14, MinHeight = 32 };
    readonly TextBlock error = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };

    /// <summary>The whole new name, or null when the window was closed without one.</summary>
    public string? NewName { get; private set; }

    public RenameWindow(string name, bool folder) : base(WorkTexts.Rename, 460) {
        string extension = folder ? "" : System.IO.Path.GetExtension(name), stem = folder ? name : System.IO.Path.GetFileNameWithoutExtension(name);
        Line(WorkTexts.NewName.Now, 14, top: 0);
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
        var ending = new TextBlock { Text = extension, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Classes = { "subtle" } };
        DockPanel.SetDock(ending, Dock.Right);
        row.Children.Add(ending);
        box.Text = stem;
        Avalonia.Automation.AutomationProperties.SetName(box, WorkTexts.NewName.Now);
        row.Children.Add(box);
        Page.Children.Add(row);
        Line((folder ? WorkTexts.RenameFolderHint : WorkTexts.RenameFileHint).Now, 12.5, subtle: true);
        error.Classes.Add("error");
        Page.Children.Add(error);
        void Done() {
            string typed = (box.Text ?? "").Trim();
            if (OriginalRules.NameProblem(typed.Length == 0 ? typed : typed + extension) is { } problem) {
                error.Text = TextRules.KeepWords(problem.Now);
                error.IsVisible = true;
                box.Classes.Add("invalid");
                Avalonia.Automation.AutomationProperties.SetHelpText(box, problem.Now);
                box.Focus();
                return;
            }
            NewName = typed + extension;
            Close();
        }
        Action(WorkTexts.Cancel.Now, Close);
        Action(WorkTexts.Rename.Now, Done, main: true);
        Finish();
        box.TextChanged += (_, _) => {
            if (!error.IsVisible) return;
            error.IsVisible = false;
            box.Classes.Remove("invalid");
            Avalonia.Automation.AutomationProperties.SetHelpText(box, "");
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Done(); } };
        Opened += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    public static async Task<string?> Ask(Window owner, string name, bool folder) {
        var window = new RenameWindow(name, folder);
        await window.ShowUntilClosed(owner);
        return window.NewName;
    }

    internal TextBox BoxForChecks => box;
}

/// <summary>How many seconds a cover moves: one number box.</summary>
public sealed class ClipLengthWindow : AskingWindow {
    readonly TextBox box = new() { Classes = { "number" }, Width = 76, MaxLength = 3 };

    public int? Seconds { get; private set; }

    public ClipLengthWindow(int now, int count) : base(CoverTexts.ClipTitle, 400) {
        var setting = AppSettings.ClipSeconds;
        static string Write(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Line(count > 1 ? CoverTexts.ClipLeadMany.Format(count) : CoverTexts.ClipLead.Now, 15, top: 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        box.Text = Write(now);
        Avalonia.Automation.AutomationProperties.SetName(box, CoverTexts.ClipTitle.Now);
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = CoverTexts.Seconds.Now, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = Write(setting.Min) + "–" + Write(setting.Max), FontSize = 12, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        Page.Children.Add(row);
        Line(CoverTexts.ClipEnds.Now, 12.5, subtle: true);
        int Typed() => setting.Clamp(int.TryParse(box.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : now);
        void Done() { Seconds = Typed(); Close(); }
        void Step(int by) { box.Text = Write(setting.Clamp(Typed() + by)); box.SelectAll(); }
        box.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) { e.Handled = true; Done(); }
            else if (e.Key is Key.Up or Key.Down) { e.Handled = true; Step(e.Key == Key.Up ? 1 : -1); }
        };
        box.PointerWheelChanged += (_, e) => { if (!box.IsFocused || e.Delta.Y == 0) return; e.Handled = true; Step(e.Delta.Y > 0 ? 1 : -1); };
        Action(WorkTexts.Cancel.Now, Close);
        Action(CoverTexts.ClipSet.Now, Done, main: true);
        Finish();
        Opened += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    public static async Task<int?> Ask(Window owner, int now, int count) {
        var window = new ClipLengthWindow(now, count);
        await window.ShowUntilClosed(owner);
        return window.Seconds;
    }

    internal TextBox BoxForChecks => box;
}

/// <summary>Asked when files are dropped on another drive without Ctrl or Shift: copy them or move them?</summary>
public sealed class CopyOrMoveWindow : AskingWindow {
    readonly CheckBox remember = new() { Margin = new Thickness(0, 12, 0, 0) };

    /// <summary>Null: closed without choosing. True: copy. False: move.</summary>
    public bool? CopyChosen { get; private set; }
    public bool Remember { get; private set; }

    public CopyOrMoveWindow(int count, string folderName) : base(WorkTexts.ChoiceTitle, 460) {
        Line(WorkTexts.ChoiceLead.Format(count, folderName), 15, top: 0);
        Line(WorkTexts.ChoiceLines.Now, 13, subtle: true);
        Line(WorkTexts.ChoiceKeys.Now, 12, subtle: true);
        remember.Content = new TextBlock { Text = WorkTexts.ChoiceRemember.Now, TextWrapping = TextWrapping.Wrap };
        Page.Children.Add(remember);
        Line(WorkTexts.ChoiceLater.Now, 12, subtle: true, top: 4);
        void Choose(bool copy) { CopyChosen = copy; Remember = remember.IsChecked == true; Close(); }
        Action(WorkTexts.Cancel.Now, Close);
        Action(WorkTexts.Move.Now, () => Choose(false));
        Action(WorkTexts.Copy.Now, () => Choose(true), main: true);   // what File Explorer does between drives
        Finish();
    }

    public static async Task<(bool? Copy, bool Remember)> Ask(Window owner, int count, string folderName) {
        var window = new CopyOrMoveWindow(count, folderName);
        await window.ShowDialog(owner);
        return (window.CopyChosen, window.Remember);
    }
}

/// <summary>What the same-name question is about.</summary>
public sealed record SameNameInfo(string From, string To, string FolderName, int Number, int Total, bool Copy);

/// <summary>A picture shown large, from the same-name question (of a video, its first scene). It is read behind; a click or Esc closes it.</summary>
public sealed class LargePictureWindow : AppWindow {
    const int Longest = 1800;
    readonly TextBlock note = new() { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
    readonly Image picture = new() { Stretch = Stretch.Uniform, Margin = new Thickness(10) };

    public LargePictureWindow(Catalog catalog, string path) : base(false) {
        Title = PathText.NameOf(path);
        SetBaseSize(1000, 900, 320, 240);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        note.Text = WorkTexts.PictureLoading.Now;
        RenderOptions.SetBitmapInterpolationMode(picture, BitmapInterpolationMode.HighQuality);
        var room = new Panel { Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Children = { note, picture } };
        room.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) { e.Handled = true; Close(); } };
        Body = room;
        bool open = true;
        Closed += (_, _) => { open = false; picture.Source = null; };
        Opened += (_, _) => {
            if (Screens.ScreenFromWindow(this) is { } screen) {
                Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling * 0.8);
                Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling * 0.85);
            }
            bool video = FileKinds.Of(PathText.NameOf(path)) == MediaKind.Video;
            catalog.Disk.Run(path, WorkRank.OnScreen, () => {
                using var read = video ? catalog.FfmpegPath is { } ffmpeg ? Ffmpeg.FirstScene(ffmpeg, path, Longest, default) : null
                    : CoverRender.ReadPicture(path, catalog.FfmpegPath, Longest);
                return read == null ? null : Catalog.ToScreenBitmap(read);
            }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                var made = task.IsCompletedSuccessfully ? task.Result : null;
                if (!open) { made?.Dispose(); return; }
                if (made == null) { note.Text = WorkTexts.NoPicture.Now; return; }
                note.IsVisible = false;
                picture.Source = made;
            }), TaskScheduler.Default);
        };
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (!e.Handled && e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        base.OnKeyDown(e);
    }
}

/// <summary>
/// "There is already a file named …": the file being moved and the one already there, side by side, so the person
/// can see which to keep. Both files are read behind (their pictures come from the tile pictures' own workers);
/// the window shows at once. Replaced files go to the Recycle Bin.
/// </summary>
public sealed class SameNameWindow : AskingWindow {
    readonly Catalog? catalog;
    readonly SameNameInfo info;
    readonly Border[] frames = new Border[2];
    readonly StackPanel[] details = new StackPanel[2];
    readonly TileWant?[] wants = new TileWant?[2];
    // Whether each of the two can be looked at large (false once it is known not to be there).
    readonly bool[] there = [true, true];
    readonly TextBlock same = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), IsVisible = false };
    readonly CancellationTokenSource closing = new();
    CheckBox? all;
    bool open = true;

    public ConflictChoice Choice { get; private set; } = ConflictChoice.Skip;
    public bool ApplyToAll { get; private set; }
    /// <summary>One of the three buttons was pressed (false: the window was closed with Esc or ✕).</summary>
    public bool Answered { get; private set; }

    public SameNameWindow(Catalog? catalog, SameNameInfo info) : base(WorkTexts.SameTitle, 720) {
        this.catalog = catalog;
        this.info = info;
        Line(WorkTexts.SameLead.Format(PathText.NameOf(info.From), info.FolderName), 15, top: 0);
        if (info.Total > 1) Line(WorkTexts.SameCounter.Format(info.Number, info.Total), 12, subtle: true, top: 4);
        var cards = new Avalonia.Controls.Grid { Margin = new Thickness(0, 12, 0, 0), ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        string[] headings = [(info.Copy ? WorkTexts.SameCopying : WorkTexts.SameMoving).Now, WorkTexts.SameExisting.Now];
        for (int side = 0; side < 2; side++) {
            var card = Card(side, headings[side]);
            Avalonia.Controls.Grid.SetColumn(card, side * 2);
            cards.Children.Add(card);
        }
        Page.Children.Add(cards);
        Page.Children.Add(same);
        Line(WorkTexts.SameHint.Now, 12, subtle: true, top: 10);
        if (info.Total > info.Number) {
            all = new CheckBox { Margin = new Thickness(0, 10, 0, 0), Content = new TextBlock { Text = WorkTexts.SameAll.Format(info.Total - info.Number), TextWrapping = TextWrapping.Wrap } };
            Page.Children.Add(all);
        }
        void Choose(ConflictChoice choice) { Choice = choice; ApplyToAll = all?.IsChecked == true; Answered = true; Close(); }
        Action((info.Copy ? WorkTexts.SameReplaceCopied : WorkTexts.SameReplaceMoved).Now, () => Choose(ConflictChoice.Replace));
        Action(WorkTexts.SameKeepExisting.Now, () => Choose(ConflictChoice.Skip));
        Action(WorkTexts.SameKeepBoth.Now, () => Choose(ConflictChoice.KeepBoth), main: true);
        Finish();
        Closed += (_, _) => {
            open = false;
            closing.Cancel();
            if (catalog != null) { catalog.TilesArrived -= PicturesArrived; catalog.Tiles.Want(this, []); }
        };
        Opened += (_, _) => Compare();
    }

    Control Card(int side, string heading) {
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12) };
        card[!Border.BackgroundProperty] = card.GetResourceObservable("Panel").ToBinding();
        card[!Border.BorderBrushProperty] = card.GetResourceObservable("Line").ToBinding();
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        var frame = new Border { Height = 190, Margin = new Thickness(0, 8, 0, 8), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        frame[!Border.BackgroundProperty] = frame.GetResourceObservable("TileBand").ToBinding();
        frame.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(frame, WorkTexts.PictureLarge.Now);
        string path = side == 0 ? info.From : info.To;
        frame.PointerReleased += (_, e) => {
            // (Not a file that is known not to be there.)
            if (catalog == null || e.InitialPressMouseButton != MouseButton.Left || !there[side]) return;
            e.Handled = true;
            new LargePictureWindow(catalog, path).Show(this);
        };
        frame.Child = new TextBlock { Text = WorkTexts.PictureLoading.Now, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" } };
        frames[side] = frame;
        stack.Children.Add(frame);
        details[side] = new StackPanel();
        details[side].Children.Add(new TextBlock { Text = TextRules.KeepWords(PathText.NameOf(side == 0 ? info.From : info.To)), FontSize = 13, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(details[side]);
        card.Child = stack;
        return card;
    }

    sealed record Side(string Path, FileStamp? Stamp, MediaFacts? Facts);

    // Both files are looked at behind, each on its own drive's line; the cards fill in when the answers come.
    void Compare() {
        if (catalog == null) return;
        string[] both = [info.From, info.To];
        var token = closing.Token;
        var looked = new Side?[2];
        int left = 2;
        for (int i = 0; i < 2; i++) {
            int side = i;
            string path = both[i];
            _ = catalog.Disk.Run(path, WorkRank.OnScreen, () => new Side(path, FileIdentity.Of(path), MediaFactsReader.Read(path, catalog.FfmpegPath, catalog.FfprobePath)))
                .ContinueWith(task => Dispatcher.UIThread.Post(() => {
                    if (!open) return;
                    looked[side] = task.IsCompletedSuccessfully ? task.Result : new Side(path, null, null);
                    if (--left > 0) return;
                    Show(0, looked[0]!, looked[1]!);
                    Show(1, looked[1]!, looked[0]!);
                    AskPictures(looked);
                    // The same size: they may be the very same file. Read behind, byte by byte.
                    if (looked[0]!.Stamp is { } a && looked[1]!.Stamp is { } b && a.Size == b.Size) {
                        Task.Run(() => FileCopier.SameBytes(info.From, info.To, () => token.IsCancellationRequested), token).ContinueWith(compared => {
                            if (!compared.IsCompletedSuccessfully || !compared.Result) return;
                            Dispatcher.UIThread.Post(() => { if (open) { same.Text = TextRules.KeepWords(WorkTexts.SameIdentical.Now); same.IsVisible = true; Identical = true; } });
                        }, TaskScheduler.Default);
                    }
                }), TaskScheduler.Default);
        }
    }

    void Show(int side, Side mine, Side other) {
        var rows = details[side];
        while (rows.Children.Count > 1) rows.Children.RemoveAt(1);
        there[side] = mine.Stamp != null;
        if (mine.Stamp is not { } stamp) {
            rows.Children.Add(new TextBlock { Text = FileTexts.NotThere.Now, FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap });
            return;
        }
        var theirs = other.Stamp;
        bool larger = theirs != null && stamp.Size > theirs.Value.Size;
        // (A second apart counts as the same moment: some drives keep times to two seconds.)
        bool newer = theirs != null && stamp.ModifiedFt > theirs.Value.ModifiedFt + 10_000_000;
        long pixels = (long)(mine.Facts?.Width ?? 0) * (mine.Facts?.Height ?? 0), otherPixels = (long)(other.Facts?.Width ?? 0) * (other.Facts?.Height ?? 0);
        Row(rows, WorkTexts.Size.Now, DetailsWindow.SizeText(stamp.Size), larger ? WorkTexts.Larger.Now : null);
        Row(rows, WorkTexts.Modified.Now, DateTime.FromFileTime(stamp.ModifiedFt).ToString("g", L.Culture), newer ? WorkTexts.Newer.Now : null);
        if (mine.Facts is { Width: > 0 } facts) Row(rows, WorkTexts.Resolution.Now, facts.Width + " × " + facts.Height + " px", pixels > otherPixels && otherPixels > 0 ? WorkTexts.Sharper.Now : null);
        if (mine.Facts is { DurationMs: > 0 } timed) Row(rows, WorkTexts.Length.Now, DetailsWindow.Stamp(timed.DurationMs), null);
        Row(rows, WorkTexts.Location.Now, PathText.Parent(mine.Path) ?? "", null);
        FactsForChecks.Add(side + ":" + (larger ? "larger" : "") + (newer ? " newer" : ""));
    }

    static void Row(StackPanel rows, string label, string value, string? badge) {
        var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0), MinHeight = 20 };
        var name = new TextBlock { Text = label, FontSize = 12, Width = 92, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" } };
        DockPanel.SetDock(name, Dock.Left);
        line.Children.Add(name);
        var cell = new WrapPanel();
        cell.Children.Add(new TextBlock { Text = value.Replace("\\", "\\​"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        if (badge != null) {
            var pill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(6, 0, 0, 0), BorderThickness = new Thickness(1) };
            pill[!Border.BorderBrushProperty] = pill.GetResourceObservable("Accent").ToBinding();
            var mark = new TextBlock { Text = badge, FontSize = 11 };
            mark[!TextBlock.ForegroundProperty] = mark.GetResourceObservable("Accent").ToBinding();
            pill.Child = mark;
            cell.Children.Add(pill);
        }
        line.Children.Add(cell);
        rows.Children.Add(line);
    }

    // The two pictures are asked of the tile pictures, like any tile: Windows' own thumbnail or a scene of the video.
    void AskPictures(Side?[] looked) {
        if (catalog == null) return;
        for (int side = 0; side < 2; side++) {
            if (looked[side]?.Stamp is not { } stamp) { NoPicture(side); continue; }
            string path = looked[side]!.Path;
            var tile = new Tile {
                Folder = PathText.Parent(path) ?? "",
                File = new FileEntry { Name = PathText.NameOf(path), Size = stamp.Size, ModifiedFt = stamp.ModifiedFt, CreatedFt = stamp.CreatedFt, Kind = FileKinds.Of(PathText.NameOf(path)) },
            };
            // (Never written to the saved pictures of an added folder from here: only shown.)
            wants[side] = catalog.WantFor(tile, 520) with { SaveTo = null };
        }
        catalog.TilesArrived += PicturesArrived;
        catalog.Tiles.Want(this, wants.Where(w => w != null).Select(w => w!).ToList());
        PicturesArrived();
    }

    void NoPicture(int side) {
        if (frames[side].Child is TextBlock words) words.Text = WorkTexts.NoPicture.Now;
    }

    void PicturesArrived() {
        if (!open || catalog == null) return;
        for (int side = 0; side < 2; side++) {
            if (wants[side] is not { } want || frames[side].Child is Image) continue;
            Bitmap? picture = catalog.Tiles.Get(want.Key);
            if (picture != null) frames[side].Child = new Image { Source = picture, Stretch = Stretch.Uniform };
            else if (catalog.Tiles.IsFailed(want.Key)) NoPicture(side);
        }
    }

    /// <summary>Closed with Esc or ✕ it is "keep the existing file" (the old app's), and Answered says it was not a button.</summary>
    public static async Task<(ConflictChoice Choice, bool All, bool Answered)> Ask(Window owner, Catalog catalog, SameNameInfo info) {
        var window = new SameNameWindow(catalog, info);
        await window.ShowDialog(owner);
        return (window.Choice, window.ApplyToAll, window.Answered);
    }

    // For the checks.
    internal List<string> FactsForChecks { get; } = new();
    internal bool Identical { get; private set; }
}
