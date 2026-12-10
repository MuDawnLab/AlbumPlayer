using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>
/// A thumbnail's picture made from the picture file of a cover of the old app (see <see cref="OldCoverCut"/>). The file is
/// given as bytes: it is read in one go and let go of. The adjustments are in it already, and so is what was drawn on it.
/// </summary>
public static class OldStill {
    /// <param name="fullFile">Also written there at the file's own size (the settings may ask for that); "" for not.</param>
    /// <returns>What the record keeps of it, or null when these bytes are no picture.</returns>
    public static OldCoverCut? Make(byte[] bytes, CropFraction crop, double turn, double aspect, string target, int nativeWidth = 0, int sourceWidth = 0, int sourceHeight = 0, string fullFile = "") {
        IoGuard.AssertOffUi();
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.Info.Width < 1 || codec.Info.Height < 1) return null;
        int fileW = codec.Info.Width, fileH = codec.Info.Height;
        var cut = OldCoverCut.Of(fileW, fileH, crop, turn, aspect, nativeWidth, sourceWidth, sourceHeight);
        double shrink = cut.Width / (double)cut.Source.Width;
        // A JPEG much bigger than the thumbnail is read smaller (by whole eighths) to begin with.
        var size = new SKSizeI(fileW, fileH);
        if (shrink < 1 && fullFile.Length == 0) {
            var smaller = codec.GetScaledDimensions(TileSupply<object>.EighthAtOrAbove((float)shrink));
            if (smaller.Width >= fileW * shrink - 1 && smaller.Height >= fileH * shrink - 1) size = smaller;
        }
        using var read = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var result = codec.GetPixels(read.Info, read.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) return null;
        double sx = size.Width / (double)fileW, sy = size.Height / (double)fileH;
        Write(target, cut.Width, cut.Height, cut.PadTop, cut.Padded, CoverRender.JpegQuality);
        if (fullFile.Length > 0 && cut.Padded == cut.Height) Write(fullFile, cut.Source.Width, cut.Source.Height, 0, cut.Source.Height, 100);
        return cut;

        void Write(string file, int width, int height, int padTop, int padded, int quality) {
            using var still = new SKBitmap(new SKImageInfo(width, padded, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(still)) {
                canvas.Clear(SKColors.Black);
                var from = SKRect.Create((float)(cut.Source.X * sx), (float)(cut.Source.Y * sy), (float)(cut.Source.Width * sx), (float)(cut.Source.Height * sy));
                var to = SKRect.Create(0, padTop, width, height);
                double less = width / (double)Math.Max(1, from.Width);
                bool asIs = Math.Abs(less - 1) < 1e-6 && Math.Abs(height / (double)Math.Max(1, from.Height) - 1) < 1e-6;
                var sampling = asIs ? new SKSamplingOptions(SKFilterMode.Nearest) : less < 0.6 ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKCubicResampler.Mitchell);
                using var image = SKImage.FromBitmap(read);
                canvas.DrawImage(image, from, to, sampling, null);
            }
            Pictures.SaveJpeg(still, file, quality);
        }
    }
}
