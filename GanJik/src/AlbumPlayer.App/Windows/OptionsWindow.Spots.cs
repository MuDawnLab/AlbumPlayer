using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

public sealed partial class OptionsWindow {
    // "Adjusting only a part": a small scene with a dark place in it, and the same with an ellipse drawn there and the place
    // brighter. The lines are in the colors of the words around them, so they read on the light and on the dark ground alike.
    static Control SpotDrawing() {
        Control Scene(bool spotted) {
            const double w = 150, h = 96;
            var box = new Canvas { Width = w, Height = h, ClipToBounds = true, IsHitTestVisible = false };
            void Fill(string data, Color color) => box.Children.Add(new Path { Data = Geometry.Parse(data), Fill = new SolidColorBrush(color) });
            Fill("M 0,0 L 150,0 L 150,96 L 0,96 Z", Color.FromRgb(0xBF, 0xD3, 0xE2));
            Fill("M 0,58 L 34,34 L 66,60 L 96,40 L 150,66 L 150,96 L 0,96 Z", Color.FromRgb(0x8E, 0xA6, 0xB0));
            // The one who stands against the light: dark, or brightened inside the ellipse.
            Fill("M 75,24 A 13,13 0 1 1 74.99,24 M 52,96 L 52,74 A 23,20 0 0 1 98,74 L 98,96 Z", spotted ? Color.FromRgb(0xC9, 0x9A, 0x7E) : Color.FromRgb(0x4B, 0x42, 0x40));
            if (spotted) {
                box.Children.Add(new Ellipse { Width = 72, Height = 80, Stroke = Brushes.Black, StrokeThickness = 2.5, Opacity = 0.85, [Canvas.LeftProperty] = 39.0, [Canvas.TopProperty] = 9.0 });
                box.Children.Add(new Ellipse { Width = 70.5, Height = 78.5, Stroke = Brushes.White, StrokeThickness = 1, StrokeDashArray = [4, 4], [Canvas.LeftProperty] = 39.75, [Canvas.TopProperty] = 9.75 });
                foreach (var (x, y) in new[] { (39.0, 49.0), (111.0, 49.0), (75.0, 10.0), (75.0, 88.0) })
                    box.Children.Add(new Rectangle { Width = 7, Height = 7, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, [Canvas.LeftProperty] = x - 3.5, [Canvas.TopProperty] = y - 3.5 });
            }
            var frame = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1), Child = box };
            frame[!Border.BorderBrushProperty] = frame.GetResourceObservable("Line").ToBinding();
            return frame;
        }
        var arrow = new TextBlock { Text = "→", FontSize = 18, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center };
        return new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 12, LineSpacing = 6, Margin = new Thickness(0, 12, 0, 0), Children = { Scene(false), arrow, Scene(true) } };
    }
}
