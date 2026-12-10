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
/// join them into one new video right away. Closes like a menu when deactivated, on Esc, or when the list empties.
/// </summary>
public sealed class PickedPartsWindow : ToolWindow {
    readonly TextBlock heading;
    readonly StackPanel list;
    readonly Button clearButton, joinButton;
    IReadOnlyList<Part> lastParts = [];
    bool lastJoinWithCurrent;
    bool leaving;

    public PickedPartsWindow(ViewerWindow viewer) : base(viewer) {
        MostOfWorkArea = 0.65;
        heading = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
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

        var actions = new Avalonia.Controls.Grid {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(0, 10, 0, 0),
        };
        Avalonia.Controls.Grid.SetColumn(clearButton, 0);
        Avalonia.Controls.Grid.SetColumn(joinButton, 2);
        actions.Children.Add(clearButton);
        actions.Children.Add(joinButton);

        Inside = new StackPanel { Children = { heading, list, actions } };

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
        heading.Text = title;

        bool toBin = AppState.Settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin;
        ToolTip.SetTip(joinButton, EditTexts.JoinPickedTip(s.PickedParts.Count, withCurrent, toBin).Now);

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
