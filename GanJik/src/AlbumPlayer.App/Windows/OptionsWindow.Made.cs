using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace AlbumPlayer.App.Windows;

// The small drawing beside the choices of "Show the 'New files made from this file' column?": the player with the
// column of thumbnails at its right and, at its left, the column of new files (or without it).
public sealed partial class OptionsWindow {
    // Lines drawn here, in the color of the words around them, so they read on the light and on the dark ground alike.
    static Control ColumnDrawing(bool left) {
        const string frame = "M 4,4 L 50,4 A 2,2 0 0 1 52,6 L 52,34 A 2,2 0 0 1 50,36 L 4,36 A 2,2 0 0 1 2,34 L 2,6 A 2,2 0 0 1 4,4 Z";
        const string rightColumn = "M 42,4 L 42,36 M 44.5,8 L 49.5,8 L 49.5,14 L 44.5,14 Z M 44.5,17 L 49.5,17 L 49.5,23 L 44.5,23 Z";
        const string leftColumn = "M 12,4 L 12,36 M 4.5,8 L 9.5,8 L 9.5,14 L 4.5,14 Z M 4.5,17 L 9.5,17 L 9.5,23 L 4.5,23 Z";
        const string leftFace = "M 2,6 A 2,2 0 0 1 4,4 L 12,4 L 12,36 L 4,36 A 2,2 0 0 1 2,34 Z";
        string play = left ? "M 24,15 L 32,20 L 24,25 Z" : "M 19,15 L 27,20 L 19,25 Z";
        var box = new Canvas { Width = 54, Height = 40, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        void Add(string data, bool face) {
            var path = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.4, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
            if (face) { path[!Shape.FillProperty] = path.GetResourceObservable("Accent").ToBinding(); path.Opacity = 0.22; }
            else path[!Shape.StrokeProperty] = path.GetResourceObservable("Subtle").ToBinding();
            box.Children.Add(path);
        }
        if (left) Add(leftFace, face: true);
        Add(frame, face: false);
        Add(rightColumn, face: false);
        if (left) Add(leftColumn, face: false);
        Add(play, face: false);
        return box;
    }
}
