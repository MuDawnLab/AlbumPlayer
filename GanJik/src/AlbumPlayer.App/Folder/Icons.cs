using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Folder;

/// <summary>The app's own line drawings (the old app's, stroke for stroke) and the small buttons made with them.</summary>
public static class Icons {
    public const string Back = "M 15,9 L 3.5,9 M 8,4 L 3,9 L 8,14";
    public const string Forward = "M 3,9 L 14.5,9 M 10,4 L 15,9 L 10,14";
    public const string Up = "M 9,15 L 9,3.5 M 4,8 L 9,3 L 14,8";
    public const string Refresh = "M 14.5,9 A 5.5,5.5 0 1 1 12.8,5 M 13,1.8 L 13,5.3 L 9.5,5.3";
    public const string Tree = "M 2.5,3.5 L 15.5,3.5 L 15.5,14.5 L 2.5,14.5 Z M 7,3.5 L 7,14.5";
    public const string NewWindow = "M 6,2.5 L 15.5,2.5 L 15.5,11 L 6,11 Z M 2.5,6 L 2.5,15.5 L 11.5,15.5 L 11.5,13";
    public const string Search = "M 12.2,12.2 L 16,16 M 13.5,7.75 A 5.75,5.75 0 1 1 2,7.75 A 5.75,5.75 0 1 1 13.5,7.75";
    public const string Folder = "M 1.5,4 L 1.5,14.5 L 16.5,14.5 L 16.5,6 L 8.5,6 L 6.8,4 Z";
    public const string Drive = "M 2,6 L 16,6 L 16,13 L 2,13 Z M 4.5,10.5 L 7,10.5";
    /// <summary>An arrow up over a line: taking a drive out.</summary>
    public const string Eject = "M 3.5,10.5 L 9,4 L 14.5,10.5 Z M 3.5,14 L 14.5,14";
    public const string Pc = "M 2,3.5 L 16,3.5 L 16,12 L 2,12 Z M 6,15 L 12,15 M 9,12 L 9,15";
    public const string Network = "M 9,2.5 A 6.5,6.5 0 1 1 8.99,2.5 M 2.5,9 L 15.5,9 M 9,2.5 C 5.5,6 5.5,12 9,15.5 M 9,2.5 C 12.5,6 12.5,12 9,15.5";
    public const string Cloud = "M 5,13.5 A 3.2,3.2 0 0 1 4.6,7.2 A 4.4,4.4 0 0 1 13,6.4 A 3.6,3.6 0 0 1 13.4,13.5 Z";
    public const string Pin = "M 6.5,2.5 L 11.5,2.5 L 11,7 L 13.5,10 L 4.5,10 L 7,7 Z M 9,10 L 9,15.5";
    public const string Grid4 = "M 2.5,2.5 L 8,2.5 L 8,8 L 2.5,8 Z M 10,2.5 L 15.5,2.5 L 15.5,8 L 10,8 Z M 2.5,10 L 8,10 L 8,15.5 L 2.5,15.5 Z M 10,10 L 15.5,10 L 15.5,15.5 L 10,15.5 Z";
    public const string CoverYes = "M 3,2.5 L 15,2.5 L 15,15.5 L 3,15.5 Z M 6,9.2 L 8.2,11.4 L 12.2,6.8";
    /// <summary>Two pictures one over the other: the similar-photo collection.</summary>
    public const string Similar = "M 2.5,5 L 11,5 L 11,15.5 L 2.5,15.5 Z M 6.5,2.5 L 15.5,2.5 L 15.5,12.5 L 13,12.5";
    public const string CoverNo = "M 3,2.5 L 15,2.5 L 15,15.5 L 3,15.5 Z M 6.4,6.4 L 11.6,11.6 M 11.6,6.4 L 6.4,11.6";
    public const string Chevron = "M 0,0 L 3.5,3.5 L 0,7";
    public const string Gear = "M 9,6.2 A 2.8,2.8 0 1 1 8.99,6.2 M 9,1.8 L 9,3.6 M 9,14.4 L 9,16.2 M 1.8,9 L 3.6,9 M 14.4,9 L 16.2,9 M 3.9,3.9 L 5.2,5.2 M 12.8,12.8 L 14.1,14.1 M 3.9,14.1 L 5.2,12.8 M 12.8,5.2 L 14.1,3.9";
    public const string Funnel = "M 2.5,3.5 L 15.5,3.5 L 10.5,9.5 L 10.5,14.5 L 7.5,13 L 7.5,9.5 Z";
    public const string Sort = "M 5.5,3 L 5.5,15 M 2.5,6 L 5.5,3 L 8.5,6 M 12.5,15 L 12.5,3 M 9.5,12 L 12.5,15 L 15.5,12";
    public const string Size = "M 2.5,2.5 L 15.5,2.5 L 15.5,15.5 L 2.5,15.5 Z M 2.5,9 L 15.5,9 M 9,2.5 L 9,15.5";
    public const string Check = "M 3,9.5 L 7,13.5 L 15,4.5";
    public const string Work = "M 3,6 L 12,6 M 9.5,3 L 12.5,6 L 9.5,9 M 15,12 L 6,12 M 8.5,9 L 5.5,12 L 8.5,15";
    public const string Close = "M 4,4 L 14,14 M 14,4 L 4,14";
    /// <summary>A folder with a plus on it: a named set of folders shown together.</summary>
    public const string Together = "M 1.5,4 L 1.5,14.5 L 16.5,14.5 L 16.5,6 L 8.5,6 L 6.8,4 Z M 9,8.3 L 9,12.7 M 6.8,10.5 L 11.2,10.5";
    public const string Tag = "M 2.5,3 L 9,3 L 15.5,9.5 L 10,15 L 2.5,7.5 Z M 6.3,5.6 A 0.7,0.7 0 1 1 6.29,5.6";
    /// <summary>A clock: the files looked at lately.</summary>
    public const string Recent = "M 9,2.5 A 6.5,6.5 0 1 1 8.99,2.5 M 9,5.3 L 9,9 L 11.8,10.8";

    /// <summary>A drawing in an 18 by 18 box, drawn in the color of the text around it.</summary>
    public static Path Draw(string data, double size = 16) => new() {
        Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform, StrokeThickness = 1.3,
        StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>A drawing that takes the color named (the folder tree's and the folders area's pictures).</summary>
    public static Path Draw(string data, double size, string brush) {
        var path = Draw(data, size);
        path[!Shape.StrokeProperty] = path.GetResourceObservable(brush).ToBinding();
        return path;
    }

    /// <summary>A quiet button showing a drawing, with its name as a tooltip (and for screen readers).</summary>
    public static Button Button(string data, LocalText name, Action click) {
        var button = new Button { Classes = { "flat" }, Content = Draw(data) }.Hint(name);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A quiet button with words.</summary>
    public static Button TextButton(LocalText label, Action click) {
        var button = new Button { Classes = { "flat" } }.Label(label);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A row of a list that opens from a button: an optional check mark, the words, and a note at the right.</summary>
    public static Button Row(string text, Action click, bool marked = false, string? note = null, bool withMarkColumn = true) {
        var line = new DockPanel { LastChildFill = true };
        if (withMarkColumn) {
            var mark = new Panel { Width = 18, Margin = new Thickness(0, 0, 4, 0) };
            if (marked) mark.Children.Add(Draw(Check, 12, "Accent"));
            DockPanel.SetDock(mark, Dock.Left);
            line.Children.Add(mark);
        }
        if (note != null) {
            var right = new TextBlock { Text = note, FontSize = 12, Classes = { "subtle" }, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
        }
        line.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Classes = { "row" }, Content = line };
        button.Click += (_, _) => click();
        return button;
    }
}
