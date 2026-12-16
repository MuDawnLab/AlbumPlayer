using Avalonia.Controls;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

internal sealed class SelectionWindow : ToolWindow {
    readonly TextBox begin, end;
    readonly Button repeat;
    public SelectionWindow(ViewerWindow viewer) : base(viewer) {
        Title = ViewerTexts.RowPart.Now;
        var row = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, MaxWidth = 870 };
        TextBox Edge(bool first) {
            string label = (first ? ViewerTexts.Start : ViewerTexts.End).Now;
            var box = NumberBox(98, text => {
                if (Number(text) is { } seconds) Viewer.Engine?.SetEdge(first, seconds * 1000);
            }, label);
            box.MaxLength = 14;
            row.Children.Add(Small(label, () => Viewer.Engine?.SetEdge(first, null)));
            row.Children.Add(Small("‹", () => Viewer.Engine?.SetEdge(first, null, -1)));
            row.Children.Add(box);
            row.Children.Add(Small("›", () => Viewer.Engine?.SetEdge(first, null, 1)));
            ToolTip.SetTip(box, L.P("초 단위로 입력합니다. 시작이나 끝을 누르면 지금 위치로 맞춥니다.", "Enter seconds. Click Start or End to use the current time."));
            return box;
        }
        begin = Edge(true);
        end = Edge(false);
        row.Children.Add(repeat = Small("", () => Viewer.Run("partRepeat")));
        row.Children.Add(Small(CutTexts.DropLabel(AppState.Settings.Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin).Now, () => Viewer.Run("removePart")));
        row.Children.Add(Small(CutTexts.KeepLabel(AppState.Settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin).Now, () => Viewer.Run("cutPart")));
        row.Children.Add(Small(EditTexts.PickShort.Now, () => Viewer.Engine?.PickCurrent()));
        row.Children.Add(Small(ControlsList.GapText.Now, () => Viewer.FindGaps()));
        row.Children.Add(Small(ViewerTexts.ClearPart.Now, () => { Viewer.Run("partClear"); Close(); }));
        Inside = row;
    }
    protected override void Refresh(ViewerStatus status) {
        if (!status.VideoOn || !status.PartStartMs.HasValue || !status.PartEndMs.HasValue) { if (IsVisible) Close(); return; }
        if (!begin.IsFocused) begin.Text = (status.PartStartMs.Value / 1000).ToString("0.###");
        if (!end.IsFocused) end.Text = (status.PartEndMs.Value / 1000).ToString("0.###");
        repeat.Content = (status.PartRepeat ? "◉ " : "○ ") + ViewerTexts.RepeatPart.Now;
    }
}
