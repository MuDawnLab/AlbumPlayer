using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>
/// The list of drives that can be taken out: [Eject all] at the top and a line for each device with [Eject]. It stays
/// open while drives are taken out; only the line of the one taken out changes. It shows what is known already and
/// waits for no drive.
/// </summary>
public sealed class EjectList : StackPanel {
    readonly Catalog catalog;
    readonly StackPanel rows = new() { Spacing = 2 };
    readonly Button all;
    readonly DispatcherTimer look = new() { Interval = TimeSpan.FromSeconds(1) };
    // The devices in the order they were first seen here; one that has been taken out keeps its line.
    readonly List<DriveDevice> shown = new();
    readonly Dictionary<string, Row> made = new();
    // The drive each device was when it was last plugged in: taken out, it keeps its place.
    readonly Dictionary<string, long> driveOf = new();
    readonly TextBlock none = new() { Margin = new Thickness(9, 4, 8, 8) };

    sealed class Row {
        public required Border Box;
        public required TextBlock Name, Note, Room;
        public required StackPanel Words;
        public required Button Blink, Eject, Slow, FindBlockers;
        public required TextBlock Fast;
    }

    // What to try with a drive that is connected slowly (only after the person asked).
    readonly Border guideBox = new() { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(9, 6, 6, 2), Padding = new Thickness(0, 8, 0, 4), IsVisible = false };
    readonly TextBlock guideName = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock guideWords = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    readonly Button guideNext = new() { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(10, 2), Focusable = false };
    readonly Button guideClose = new() { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(10, 2), Focusable = false };

    public EjectList(Catalog catalog) {
        this.catalog = catalog;
        MinWidth = 300;
        MaxWidth = 420;
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(9, 2, 6, 4) };
        all = new Button { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(10, 2), Focusable = false };
        all.Click += (_, _) => { foreach (var device in shown.Where(Can).ToList()) _ = catalog.Eject(device); };
        DockPanel.SetDock(all, Dock.Right);
        head.Children.Add(all);
        var title = new TextBlock { FontSize = 12.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Text = DriveTexts.EjectList.Now };
        head.Children.Add(title);
        all.Content = DriveTexts.EjectAll.Now;
        none.Text = DriveTexts.NothingToEject.Now;
        Children.Add(head);
        Children.Add(rows);
        Children.Add(none);
        guideBox[!Border.BorderBrushProperty] = guideBox.GetResourceObservable("Line").ToBinding();
        guideNext.Content = DriveTexts.StillSlow.Now;
        guideClose.Content = DriveTexts.CloseGuide.Now;
        guideNext.Click += (_, _) => catalog.NextInGuide();
        guideClose.Click += (_, _) => catalog.EndGuide();
        guideBox.Child = new StackPanel { Children = { guideName, guideWords, new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { guideNext, guideClose } } } };
        Children.Add(guideBox);
        look.Tick += (_, _) => catalog.RefreshDevices();
        AttachedToVisualTree += (_, _) => {
            catalog.DevicesChanged += Fill;
            catalog.ModelChanged += Fill;
            catalog.SpaceChanged += Fill;
            DriveOrdering.Changed += Fill;
            catalog.RefreshDevices();
            look.Start();
            Fill();
        };
        DetachedFromVisualTree += (_, _) => {
            look.Stop();
            catalog.DevicesChanged -= Fill;
            catalog.ModelChanged -= Fill;
            catalog.SpaceChanged -= Fill;
            DriveOrdering.Changed -= Fill;
            catalog.StopBlink();
            catalog.ForgetEnded();
        };
        Fill();
    }

    bool Can(DriveDevice device) => catalog.Devices.Any(d => d.Id == device.Id) && catalog.EjectOf(device.Id) is not { Phase: EjectPhase.Working or EjectPhase.Done };

    void Fill() {
        var now = catalog.Devices;
        var order = DriveOrdering.Sort(DriveGroup.Of(catalog.Model.Shelf)).Select(g => g.VolumeId).ToList();
        int Rank(long id) => order.IndexOf(id) is >= 0 and var r ? r : int.MaxValue;
        // A line goes only when its device is away without having been taken out here.
        shown.RemoveAll(d => now.All(n => n.Id != d.Id) && catalog.EjectOf(d.Id) == null);
        foreach (var device in now) {
            int at = shown.FindIndex(d => d.Id == device.Id);
            if (at >= 0) shown[at] = device; else shown.Add(device);
        }
        // In the order the person put the drives in; the others as they come.
        foreach (var device in now)
            foreach (var (record, drive) in catalog.Model.Volumes.PluggedIn)
                if (device.Letters.Contains(drive.Letter, StringComparer.OrdinalIgnoreCase)) {
                    if (!driveOf.TryGetValue(device.Id, out long was) || Rank(record.Id) < Rank(was)) driveOf[device.Id] = record.Id;
                }
        var sorted = DriveOrder.Sort(shown, order, d => driveOf.TryGetValue(d.Id, out long drive) ? drive : null);
        shown.Clear();
        shown.AddRange(sorted);
        foreach (string id in made.Keys.Where(id => shown.All(d => d.Id != id)).ToList()) { rows.Children.Remove(made[id].Box); made.Remove(id); }
        foreach (var device in shown) {
            if (!made.TryGetValue(device.Id, out var row)) {
                made[device.Id] = row = Make(device.Id);
                rows.Children.Add(row.Box);
            }
            Fill(row, device);
            int at = shown.IndexOf(device);
            if (rows.Children.IndexOf(row.Box) is var is_ && is_ != at) rows.Children.Move(is_, at);
        }
        none.IsVisible = shown.Count == 0;
        all.IsVisible = shown.Count > 0;
        var guide = catalog.Guide;
        guideBox.IsVisible = guide != null;
        if (guide != null) {
            guideName.Text = guide.Name;
            guideWords.Text = TextRules.KeepWords(guide.Words);
            guideNext.IsVisible = !guide.Solved && guide.Step < SpeedGuide.NothingLeft;
        }
        bool any = shown.Any(Can);
        if (all.IsEnabled != any) all.IsEnabled = any;
    }

    Row Make(string id) {
        var name = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        var note = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap };
        var blink = new Button { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(9, 2), Focusable = false, VerticalAlignment = VerticalAlignment.Center, Content = DriveTexts.Blink.Now };
        ToolTip.SetTip(blink, TextRules.KeepWords(DriveTexts.BlinkTip.Now));
        blink.Click += (_, _) => { if (shown.FirstOrDefault(d => d.Id == id) is { } device && Can(device)) catalog.ToggleBlink(device); };
        var eject = new Button { Classes = { "plain" }, MinHeight = 28, Padding = new Thickness(10, 2), Focusable = false, VerticalAlignment = VerticalAlignment.Center, Content = DriveTexts.Eject.Now };
        eject.Click += (_, _) => { if (shown.FirstOrDefault(d => d.Id == id) is { } device && Can(device)) _ = catalog.Eject(device); };
        var rightButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { blink, eject } };
        var fast = new TextBlock { FontSize = 12, Classes = { "subtle" }, Text = DriveTexts.Fast.Now, IsVisible = false };
        var slow = new Button { Classes = { "flat" }, FontSize = 12, MinHeight = 22, Padding = new Thickness(0, 1, 6, 1), Focusable = false, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, Content = DriveTexts.Slow.Now + "  ›" };
        ToolTip.SetTip(slow, TextRules.KeepWords(DriveTexts.SlowTip.Now));
        slow.Click += (_, _) => { if (shown.FirstOrDefault(d => d.Id == id) is { } device) catalog.StartGuide(device); };
        // The room left on it, as the tree writes it at the end of the drive's row: the list lies over the tree there.
        var room = new TextBlock { FontSize = 11, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), IsVisible = false };
        var nameLine = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(room, Dock.Right);
        nameLine.Children.Add(room);
        nameLine.Children.Add(name);
        var findBlockers = new Button {
            Classes = { "flat" }, FontSize = 12, MinHeight = 24, Padding = new Thickness(0, 2, 6, 2),
            Focusable = false, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
            Content = DriveTexts.FindBlockers.Now + "  ›",
        };
        findBlockers.Click += (_, _) => {
            if (shown.FirstOrDefault(d => d.Id == id) is { } device)
                EjectBlockedWindow.Open(TopLevel.GetTopLevel(this) as Window, catalog, device);
        };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { nameLine, fast, slow, note, findBlockers } };
        // (The button stays where it is and keeps its room when it is not shown: nothing moves under the mouse.)
        var line = new DockPanel { LastChildFill = true, MinHeight = 44, Margin = new Thickness(9, 2, 6, 2) };
        DockPanel.SetDock(rightButtons, Dock.Right);
        line.Children.Add(rightButtons);
        line.Children.Add(words);
        return new Row { Box = new Border { Child = line }, Name = name, Note = note, Room = room, Words = words, Blink = blink, Eject = eject, Slow = slow, FindBlockers = findBlockers, Fast = fast };
    }

    void Fill(Row row, DriveDevice device) {
        var state = catalog.EjectOf(device.Id);
        bool blinking = string.Equals(catalog.BlinkingDeviceId, device.Id, StringComparison.OrdinalIgnoreCase);
        string? blinkNote = catalog.BlinkNoteOf(device.Id);
        // (Taken out, its drives have left Windows' list: it keeps the name it had.)
        row.Name.Text = state?.Name ?? catalog.NameOf(device);
        string note = state switch {
            { Phase: EjectPhase.Working } => DriveTexts.Ejecting.Now,
            { Phase: EjectPhase.Done } => DriveTexts.Ejected.Now,
            { Phase: EjectPhase.Failed } => state.Why,
            _ => !string.IsNullOrEmpty(blinkNote) ? blinkNote
                : device.Letters.Count > 1 ? DriveTexts.Together.Format(string.Join(", ", device.Letters.Select(l => l + ":"))) : "",
        };
        row.Note.Text = TextRules.KeepWords(note);
        row.Note.IsVisible = note.Length > 0;
        bool done = state is { Phase: EjectPhase.Done };
        row.Note.FontWeight = done ? FontWeight.SemiBold : FontWeight.Normal;
        row.Note.Classes.Set("subtle", !done && state is not { Phase: EjectPhase.Failed });
        row.FindBlockers.IsVisible = state is { Phase: EjectPhase.Failed, Answer: EjectAnswer.InUse or EjectAnswer.Refused };
        // (Only of a drive that is there now.)
        var speed = !done && catalog.Devices.Any(d => d.Id == device.Id) ? device.Speed : ConnectionSpeed.Unknown;
        row.Fast.IsVisible = speed == ConnectionSpeed.Fast;
        row.Slow.IsVisible = speed == ConnectionSpeed.Slow;
        string room = done ? "" : RoomOf(device);
        row.Room.Text = room;
        row.Room.IsVisible = room.Length > 0;
        row.Blink.Content = (blinking ? DriveTexts.BlinkStop : DriveTexts.Blink).Now;
        row.Blink.Classes.Set("chosen", blinking);
        row.Blink.Opacity = done ? 0 : 1;
        row.Blink.IsEnabled = Can(device);
        row.Eject.Opacity = done ? 0 : 1;
        row.Eject.IsEnabled = Can(device);
    }

    // What is left on the device's drives and their whole size, from what is known already (no drive is asked): "812GB / 1.82TB", and
    // with the letters when it has more than one. "" when nothing is known.
    string RoomOf(DriveDevice device) {
        var known = catalog.Model.Volumes.PluggedIn.Where(p => device.Letters.Contains(p.Drive.Letter, StringComparer.OrdinalIgnoreCase))
            .Select(p => (p.Drive.Letter, Space: catalog.SpaceOf(p.Record.Id))).Where(p => p.Space != null).ToList();
        if (known.Count == 0) return "";
        if (known.Count == 1) return DriveTexts.Room2(known[0].Space!.Free, known[0].Space!.Total);
        return string.Join("  ·  ", known.Select(p => p.Letter + ": " + DriveTexts.Room2(p.Space!.Free, p.Space!.Total)));
    }

    // For the checks.
    internal IReadOnlyList<(string Name, string Note, Button Eject)> RowsForChecks =>
        shown.Select(d => made[d.Id]).Select(r => (r.Name.Text ?? "", r.Note.IsVisible ? (r.Note.Text ?? "").Replace("⁠", "") : "", r.Eject)).ToList();
    internal Button AllForChecks => all;
    internal IReadOnlyList<(bool Fast, Button Slow)> SpeedsForChecks => shown.Select(d => (made[d.Id].Fast.IsVisible, made[d.Id].Slow)).ToList();
    internal string GuideForChecks => guideBox.IsVisible ? (guideWords.Text ?? "").Replace("\u2060", "") : "";
    internal Button GuideNextForChecks => guideNext;
    internal Button GuideCloseForChecks => guideClose;
}
