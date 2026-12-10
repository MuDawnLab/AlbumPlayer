using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>The open-source parts and their licenses. The texts are inside the program.</summary>
public sealed class LicensesWindow : AppWindow {
    public static readonly (string Name, string About, string File)[] Parts = [
        ("mpv / libmpv 0.42.0", "LGPL 2.1 or later · https://github.com/mpv-player/mpv (v0.42.0)", "libmpv-LGPL-2.1.txt"),
        ("FFmpeg n8.1", "LGPL 3 · https://ffmpeg.org · build and source: https://github.com/BtbN/FFmpeg-Builds (win64-lgpl-shared-8.1)", "ffmpeg-LGPL-3.txt"),
        ("GNU GPL 3 (referred to by LGPL 3)", "https://www.gnu.org/licenses/gpl-3.0.html", "gpl-3.0.txt"),
        ("Avalonia 12.2.0", "MIT · https://github.com/AvaloniaUI/Avalonia", "avalonia-MIT.txt"),
        ("ANGLE (Avalonia.Angle.Windows.Natives)", "BSD · https://chromium.googlesource.com/angle/angle", "angle.txt"),
        ("SkiaSharp 3.119.4, Skia", "MIT, BSD · https://github.com/mono/SkiaSharp", "skiasharp.txt"),
        ("SkiaSharp: third-party notices", "Skia and the libraries inside it", "skiasharp-notices.txt"),
        ("HarfBuzzSharp 8.3.1.3, HarfBuzz", "MIT · https://github.com/mono/SkiaSharp", "harfbuzzsharp.txt"),
        ("libjpeg-turbo 3.2.1 (cuts JPG originals)", "BSD-3-Clause, IJG, zlib · https://github.com/libjpeg-turbo/libjpeg-turbo (3.2.1) · This software is based in part on the work of the Independent JPEG Group.", "libjpeg-turbo.txt"),
        ("SQLite", "Public domain · https://sqlite.org", "sqlite.txt"),
        ("SQLitePCLRaw 2.1.14", "Apache 2.0 · https://github.com/ericsink/SQLitePCL.raw", "apache-2.0.txt"),
        ("Microsoft.Data.Sqlite 10.0.15, .NET 10", "MIT · https://github.com/dotnet", "dotnet.txt"),
        (".NET: third-party notices", "The libraries inside .NET", "dotnet-notices.txt"),
        ("YuNet (finds faces)", "MIT · https://github.com/opencv/opencv_zoo (face_detection_yunet_2023mar.onnx)", "yunet-MIT.txt"),
        ("SFace (tells faces apart)", "Apache 2.0 · https://github.com/opencv/opencv_zoo (face_recognition_sface_2021dec.onnx)", "apache-2.0.txt"),
        ("ONNX Runtime 1.24.4", "MIT · https://github.com/microsoft/onnxruntime", "onnxruntime-MIT.txt"),
        // (In three parts: all of it at once would hold the window up while it is laid out.)
        ("ONNX Runtime: third-party notices (1/3)", "The libraries inside ONNX Runtime", "onnxruntime-notices.txt#1/3"),
        ("ONNX Runtime: third-party notices (2/3)", "The libraries inside ONNX Runtime", "onnxruntime-notices.txt#2/3"),
        ("ONNX Runtime: third-party notices (3/3)", "The libraries inside ONNX Runtime", "onnxruntime-notices.txt#3/3"),
        ("Pretendard", "SIL Open Font License 1.1 · https://github.com/orioncactus/pretendard", "../Fonts/OFL-Pretendard.txt"),
        ("Black Han Sans", "SIL Open Font License 1.1 · https://github.com/zesstype/Black-Han-Sans", "../TextFonts/OFL-BlackHanSans.txt"),
        ("Do Hyeon", "SIL Open Font License 1.1 · https://fonts.google.com/specimen/Do+Hyeon", "../TextFonts/OFL-DoHyeon.txt"),
        ("Gowun Dodum", "SIL Open Font License 1.1 · https://github.com/yangheeryu/Gowun-Dodum", "../TextFonts/OFL-GowunDodum.txt"),
    ];

    readonly TextBox text = new() { IsReadOnly = true, AcceptsReturn = true, FontSize = 12, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Padding = new Thickness(14) };
    int round;

    public static void Open(Window? owner) {
        var window = new LicensesWindow();
        if (owner != null) { window.WindowStartupLocation = WindowStartupLocation.CenterOwner; window.Show(owner); } else window.Show();
    }

    public LicensesWindow() : base(false) {
        Tx.Follow(this, w => w.Title = GuideTexts.LicensesTitle.Now);
        SetBaseSize(860, 620, 460, 320);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };
        var names = new StackPanel { Spacing = 2, Margin = new Thickness(10) };
        names.Children.Add(new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Classes = { "subtle" }, Margin = new Thickness(4, 0, 4, 8) }.Text(GuideTexts.LicensesNote, keepWords: true));
        foreach (var part in Parts) {
            var mine = part;
            var b = new Button { Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Content = new TextBlock { Text = part.Name, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 } };
            b.Click += (_, _) => Show(mine.About, mine.File);
            names.Children.Add(b);
        }
        var left = new ScrollViewer { Content = names, Width = 250, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(left, Dock.Left);
        Body = new DockPanel { Children = { left, text } };
        Show(Parts[0].About, Parts[0].File);
    }

    void Show(string about, string file) {
        int mine = ++round;
        Task.Run(() => Read(file)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (mine != round) return;
            text.Text = about + "\n\n" + (task.IsCompletedSuccessfully ? task.Result : "");
            text.CaretIndex = 0;
        }), TaskScheduler.Default);
    }

    internal static string Read(string file) {
        // "name#2/3": the second of three parts of about the same length, cut where a line ends.
        if (file.Split('#') is [var whole, var part] && part.Split('/') is [var which, var parts] && int.TryParse(which, out int n) && int.TryParse(parts, out int of)) {
            string all = Read(whole);
            int At(int k) => k <= 0 ? 0 : k >= of ? all.Length : all.IndexOf('\n', (int)((long)all.Length * k / of)) + 1;
            return all[At(n - 1)..At(n)];
        }
        string address = file.StartsWith("../", StringComparison.Ordinal) ? "avares://AlbumPlayer/Assets/" + file[3..] : "avares://AlbumPlayer/Assets/Licenses/" + file;
        using var stream = AssetLoader.Open(new Uri(address));
        using var reader = new System.IO.StreamReader(stream);
        return reader.ReadToEnd();
    }
}
