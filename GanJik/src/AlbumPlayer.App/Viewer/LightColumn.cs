using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The brightness formula in a column at the right of the large view. Beside the picture as the thumbnail's column is,
/// never over it: the video only gets narrower. While a thumbnail is being made its column shows the formula instead,
/// with [Back to the thumbnail]; what was being made stays. The same part as in the options.
/// </summary>
sealed class LightColumn {
    readonly ViewerWindow viewer;
    readonly Covers.CoverPane pane;
    readonly ScrollViewer own;
    readonly StackPanel inside;
    readonly LightFormula formula;
    readonly Button close;
    readonly Action takeKeys;
    bool inPane;

    public LightColumn(ViewerWindow viewer, Covers.CoverPane pane, Action takeKeys) {
        this.viewer = viewer;
        this.pane = pane;
        this.takeKeys = takeKeys;
        formula = new LightFormula(inViewer: true) { Peek = on => viewer.Engine?.PeekFirstNumbers(on), Pick = style => viewer.Engine?.SetLightStyle(style), Done = takeKeys };
        close = new Button { Classes = { "plain" }, MinHeight = 27, MinWidth = 0, Padding = new Thickness(10, 2, 10, 3), FontSize = 12.5, Focusable = false };
        close.Click += (_, _) => Off();
        var title = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }.Text(LightTexts.Title);
        DockPanel.SetDock(close, Dock.Right);
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4), Children = { close, title } };
        inside = new StackPanel { Spacing = 5, Margin = SideColumn.Around, Width = SideColumn.Inside, Children = { head, formula } };
        own = SideColumn.Make(null!);
        own.Content = null;
        own.IsVisible = false;
        pane.Switched += Place;
        Tx.Follow(close, _ => Words());
    }

    /// <summary>The column of its own (when no thumbnail is being made).</summary>
    public Control Column => own;
    public bool IsOn { get; private set; }

    public void Toggle() { if (IsOn) Off(); else On(); }

    /// <summary>A number box or a line here no longer holds the keyboard (a click on the picture).</summary>
    public void LetGoOfKeys() { if (inside.IsKeyboardFocusWithin) takeKeys(); }

    public void On() {
        if (IsOn) return;
        IsOn = true;
        formula.Show(viewer.Status, fresh: true);
        Place();
    }

    public void Off() {
        if (!IsOn) return;
        IsOn = false;
        Place();
        viewer.Engine?.PeekFirstNumbers(false);
    }

    /// <summary>The large view's state: what the formula says of the screen (nothing is read from the picture).</summary>
    public void Show(ViewerStatus status) { if (IsOn) formula.Show(status); }

    void Words() => close.Content = (inPane ? LightTexts.BackToCover : LightTexts.Close).Now;

    // In the thumbnail's column while one is being made, else in its own; nowhere while it is off.
    // (Where it is now is read from the columns themselves: a thumbnail's column that is shown for another one has let it go.)
    void Place() {
        bool intoPane = IsOn && pane.IsOn;
        bool alone = IsOn && !pane.IsOn;
        if (!intoPane && pane.Shows(inside)) pane.ShowInstead(null);
        if (!alone && own.Content != null) own.Content = null;
        if (intoPane && !pane.Shows(inside)) pane.ShowInstead(inside);
        if (alone && own.Content == null) own.Content = inside;
        if (own.IsVisible != alone) own.IsVisible = alone;
        if (alone) Layouts.Renew(own);
        inPane = intoPane;
        Words();
        // (W and E offer the way to it only while it is not open.)
        viewer.Engine?.FormulaShown(IsOn);
    }

    // For the checks.
    internal LightFormula FormulaForChecks => formula;
}
