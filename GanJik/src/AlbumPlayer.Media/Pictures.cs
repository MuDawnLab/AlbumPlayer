using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>Reading and saving pictures with Skia. The first, small version: what step 1 needs to make its
/// made-up test pictures and to see that Skia works however the program is built.</summary>
public static class Pictures {
    /// <summary>A made-up picture (a gradient with circles and a number), so tests never need a person's file.</summary>
    public static SKBitmap MadeUp(int width, int height, int seed) {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        var a = new SKColor((byte)(40 + seed * 37 % 200), (byte)(60 + seed * 53 % 180), (byte)(90 + seed * 71 % 160));
        var b = new SKColor((byte)(200 - seed * 29 % 150), (byte)(30 + seed * 17 % 200), (byte)(120 + seed * 13 % 120));
        using var paint = new SKPaint { IsAntialias = true };
        paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [a, b], SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, width, height, paint);
        paint.Shader = null;
        for (int i = 0; i < 12; i++) {
            paint.Color = new SKColor((byte)(i * 20), (byte)(255 - i * 15), (byte)(seed * 40 % 255), 90);
            canvas.DrawOval((i * 137 + seed * 61) % width, (i * 89 + seed * 43) % height, width / 9f, height / 7f, paint);
        }
        return bitmap;
    }

    public static void SaveJpeg(SKBitmap bitmap, string path, int quality = 90) => Save(bitmap, path, SKEncodedImageFormat.Jpeg, quality);
    public static void SavePng(SKBitmap bitmap, string path) => Save(bitmap, path, SKEncodedImageFormat.Png, 100);

    static void Save(SKBitmap bitmap, string path, SKEncodedImageFormat format, int quality) {
        IoGuard.AssertOffUi();
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        // Written under another name first: a disk that fills up halfway leaves no broken picture behind.
        string temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try {
            using (var stream = File.Create(temp)) data.SaveTo(stream);
            File.Move(temp, path, true);
        } catch {
            try { File.Delete(temp); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>
    /// A name for a new file that nothing has yet: "stem.ext", or "stem (2).ext" and so on. The name is taken at
    /// once (an empty file is put there), so two savers asking at the same moment never get the same one and a
    /// file that was already there is never written over. Whoever asked writes over the empty file, or deletes it.
    /// </summary>
    public static string ReserveName(string folder, string stem, string extension) {
        IoGuard.AssertOffUi();
        Directory.CreateDirectory(folder);
        for (int i = 1; ; i++) {
            string file = Path.Combine(folder, i == 1 ? stem + extension : stem + " (" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" + extension);
            try {
                using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                return file;
            } catch (IOException) when (i < 100000 && File.Exists(file)) { }
        }
    }

    /// <summary>Reads a picture file whole. Null when it can't be read.</summary>
    public static SKBitmap? Read(string path) {
        IoGuard.AssertOffUi();
        return SKBitmap.Decode(path);
    }
}
