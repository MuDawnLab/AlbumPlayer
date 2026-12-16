using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The small popup window above [N parts] in the viewer's playback bar: shows each picked part's time range
/// and length, lets the user click a part to jump to its start, move parts up or down, remove one, clear all, or
/// join them into one new video right away, or save each as a new video of its own. Closes like a menu when deactivated, on Esc, or when the list empties.
/// </summary>
public sealed class PickedPartsWindow : ToolWindow {
    readonly StackPanel list;
    readonly Button clearButton, splitButton, joinButton;
    // The switches for the new videos made here (the settings' own, 'Saving new files').
    readonly CheckBox evenBox, quietBox, burnBox;
    IReadOnlyList<Part> lastParts = [];
    bool lastJoinWithCurrent;
    bool leaving;

    public PickedPartsWindow(ViewerWindow viewer) : base(viewer) {
        MostOfWorkArea = 0.65;
        list = new StackPanel { Spacing = 4, MinWidth = 280 };
        clearButton = Small(EditTexts.PickedClearAll.Now, () => {
            Viewer.Engine?.ClearPickedParts();
            if (!leaving) Close();
        });
        joinButton = Small(EditTexts.JoinPicked.Now, () => {
            Viewer.Engine?.JoinPickedParts();
            if (!leaving) Close();
        });
        joinButton.Classes.Add("chosen");
        splitButton = Small(EditTexts.SplitPicked.Now, () => {
            Viewer.Engine?.SplitPickedParts();
            if (!leaving) Close();
        });

        evenBox = Making.MakingParts.Check(EditTexts.SoundEven, AppState.Settings.Get(AppSettings.NewSoundEven), on => AppState.Change(AppSettings.NewSoundEven, on ? "1" : "0"));
        quietBox = Making.MakingParts.Check(EditTexts.SoundQuiet, AppState.Settings.Get(AppSettings.NewSoundQuiet), on => AppState.Change(AppSettings.NewSoundQuiet, on ? "1" : "0"));
        burnBox = Making.MakingParts.Check(EditTexts.Burn, AppState.Settings.Get(AppSettings.NewSubtitlesBurn), on => AppState.Change(AppSettings.NewSubtitlesBurn, on ? "1" : "0"));
        ToolTip.SetTip(evenBox, EditTexts.SoundEvenTip.Now);
        ToolTip.SetTip(quietBox, EditTexts.SoundQuietTip.Now);
        ToolTip.SetTip(burnBox, EditTexts.BurnTip.Now);
        burnBox.IsVisible = false;
        var switches = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { evenBox, quietBox, burnBox } };

        var actions = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
        };
        Avalonia.Controls.Grid.SetColumn(clearButton, 0);
        Avalonia.Controls.Grid.SetColumn(splitButton, 2);
        Avalonia.Controls.Grid.SetColumn(joinButton, 3);
        actions.Children.Add(clearButton);
        actions.Children.Add(splitButton);
        actions.Children.Add(joinButton);

        Inside = new StackPanel { Children = { list, switches, actions } };

        Deactivated += (_, _) => {
            if (leaving) return;
            Dispatcher.UIThread.Post(() => { if (leaving || IsActive) return; LetGoOfKeys(); Close(); }, DispatcherPriority.Background);
        };
        Closed += (_, _) => leaving = true;
    }

    protected override void Refresh(ViewerStatus s) {
        if (leaving) return;
        if (!s.VideoOn || s.PickedParts.Count == 0) {
            Dispatcher.UIThread.Post(() => { if (!leaving) Close(); });
            return;
        }
        bool withCurrent = s.PartStartMs.HasValue && s.PartEndMs.HasValue && !s.PartAll;
        // (The subtitle switch only while subtitles show; the boxes follow the settings changed elsewhere.)
        burnBox.IsVisible = s.SubtitlesVisible && (s.Subtitle != null || s.HasOwnSubtitle);
        evenBox.IsChecked = AppState.Settings.Get(AppSettings.NewSoundEven);
        quietBox.IsChecked = AppState.Settings.Get(AppSettings.NewSoundQuiet);
        burnBox.IsChecked = AppState.Settings.Get(AppSettings.NewSubtitlesBurn);
        if (SameParts(lastParts, s.PickedParts) && withCurrent == lastJoinWithCurrent) return;
        lastParts = s.PickedParts;
        lastJoinWithCurrent = withCurrent;

        double totalMs = 0;
        foreach (var p in s.PickedParts) totalMs += Math.Max(0, p.LengthMs);
        string totalText = TimeText.Length(totalMs);
        string title = s.PickedParts.Count == 1
            ? EditTexts.PickedPopupTitleOne.Format(totalText)
            : EditTexts.PickedPopupTitle.Format(s.PickedParts.Count, totalText);
        Title = title;

        bool toBin = AppState.Settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin;
        ToolTip.SetTip(joinButton, EditTexts.JoinPickedTip(s.PickedParts.Count, withCurrent, toBin).Now);
        ToolTip.SetTip(splitButton, EditTexts.SplitPickedTip(s.PickedParts.Count, withCurrent).Now);

        list.Children.Clear();
        for (int i = 0; i < s.PickedParts.Count; i++) {
            int idx = i;
            var p = s.PickedParts[i];
            var row = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto,Auto,Auto"), ColumnSpacing = 4 };

            var num = new TextBlock {
                Text = (i + 1).ToString(L.Culture),
                FontSize = 12,
                Classes = { "subtle" },
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Avalonia.Controls.Grid.SetColumn(num, 0);

            string label = TimeText.Stamp(p.StartMs) + " ~ " + TimeText.Stamp(p.EndMs) + " (" + TimeText.Length(p.LengthMs) + ")";
            var jump = Small(label, () => Viewer.Engine?.JumpToPickedPart(idx));
            jump.HorizontalAlignment = HorizontalAlignment.Stretch;
            jump.HorizontalContentAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(jump, EditTexts.PickedJumpTip.Now);
            Avalonia.Controls.Grid.SetColumn(jump, 1);

            var up = Small("↑", () => Viewer.Engine?.MovePickedPart(idx, idx - 1));
            up.IsEnabled = i > 0;
            ToolTip.SetTip(up, EditTexts.PickedUpTip.Now);
            Avalonia.Controls.Grid.SetColumn(up, 2);

            var down = Small("↓", () => Viewer.Engine?.MovePickedPart(idx, idx + 1));
            down.IsEnabled = i < s.PickedParts.Count - 1;
            ToolTip.SetTip(down, EditTexts.PickedDownTip.Now);
            Avalonia.Controls.Grid.SetColumn(down, 3);

            var remove = Small("✕", () => Viewer.Engine?.RemovePickedPart(idx));
            ToolTip.SetTip(remove, EditTexts.PickedRemoveTip.Now);
            Avalonia.Controls.Grid.SetColumn(remove, 4);

            row.Children.Add(num);
            row.Children.Add(jump);
            row.Children.Add(up);
            row.Children.Add(down);
            row.Children.Add(remove);
            list.Children.Add(row);
        }
    }

    static bool SameParts(IReadOnlyList<Part> a, IReadOnlyList<Part> b) {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
    }
}
