using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>
/// Making a cover's still picture: the part of an upright source that a <see cref="CoverPlan"/> names, turned
/// the person's way, as big as the plan says, with the adjustments put on it by our own code (the same code the
/// previews use). Never on the screen thread.
/// </summary>
public static class CoverRender {
    public const int JpegQuality = 90;

    /// <summary>
    /// The cover as a picture. <paramref name="source"/> is the upright source, either at its own size or read
    /// smaller (a 48 MP photo for a 2,400 cover): what counts is the plan's cut, as a part of whatever was read.
    /// </summary>
    public static SKBitmap Render(SKBitmap source, CoverPlan plan, AdjustValues adjust, int width = 0, int height = 0) {
        IoGuard.AssertOffUi();
        if (width <= 0 || height <= 0) { width = plan.Width; height = plan.Height; }
        double sx = source.Width / (double)plan.SourceWidth, sy = source.Height / (double)plan.SourceHeight;
        var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(target)) {
            canvas.Clear(SKColors.Black);
            canvas.Translate(width / 2f, height / 2f);
            // (Trimmed and on its side: what goes across comes from the source's height. Its edges must be exactly the
            // cover's edges, or a line of black would show there.)
            bool sideways = plan.Trimmed && plan.Sideways;
            canvas.Scale((float)(width / (plan.CutWidth * (sideways ? sy : sx))), (float)(height / (plan.CutHeight * (sideways ? sx : sy))));
            canvas.RotateDegrees((float)plan.Turn);
            canvas.Translate((float)(-plan.MiddleX * sx), (float)(-plan.MiddleY * sy));
            // Made much smaller: every dot of the source counts (averaged down), not only the nearest few.
            // Cut out at its own size and not turned: the source's own dots, untouched (a cubic would soften them).
            double shrink = width / (plan.CutWidth * sx), shrinkDown = height / (plan.CutHeight * sy);
            bool asIs = !plan.Turned && Math.Abs(shrink - 1) < 1e-6 && Math.Abs(shrinkDown - 1) < 1e-6;
            var sampling = asIs ? new SKSamplingOptions(SKFilterMode.Nearest)
                : shrink < 0.6 ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKCubicResampler.Mitchell);
            using var image = SKImage.FromBitmap(source);
            using var paint = new SKPaint { IsAntialias = plan.Turned && !plan.Trimmed };
            canvas.DrawImage(image, 0, 0, sampling, paint);
        }
        if (!adjust.IsIdentity) Adjust(target, adjust);
        return target;
    }

    /// <summary>The same with the spots that are adjusted on their own.</summary>
    public static SKBitmap Render(SKBitmap source, CoverPlan plan, AdjustValues adjust, AdjustSpots spots, int width = 0, int height = 0) {
        if (!spots.Shows) return Render(source, plan, adjust, width, height);
        var target = Render(source, plan, default, width, height);
        Adjust(target, adjust, spots, SpotMap.Of(plan, target.Width, target.Height));
        return target;
    }

    /// <summary>Puts the adjustments on a picture, in place (it must be opaque BGRA).</summary>
    public static void Adjust(SKBitmap bitmap, AdjustValues adjust) => Adjust(bitmap, adjust, AdjustSpots.None, default);

    /// <summary>The same with the spots that are adjusted on their own. <paramref name="map"/>: where its dots are on the upright picture.</summary>
    public static void Adjust(SKBitmap bitmap, AdjustValues adjust, AdjustSpots spots, SpotMap map) {
        if (adjust.IsIdentity && !spots.Shows) return;
        int stride = bitmap.Width * 4, bytes = stride * bitmap.Height;
        byte[] pixels = GC.AllocateUninitializedArray<byte>(bytes);
        nint at = bitmap.GetPixels();
        for (int y = 0; y < bitmap.Height; y++) Marshal.Copy(at + y * bitmap.RowBytes, pixels, y * stride, stride);
        ColorAdjust.Apply(pixels, bitmap.Width, bitmap.Height, adjust);
        if (spots.Shows) ColorAdjust.ApplySpots(pixels, bitmap.Width, bitmap.Height, spots, map, adjust.Numbers);
        for (int y = 0; y < bitmap.Height; y++) Marshal.Copy(pixels, y * stride, at + y * bitmap.RowBytes, stride);
    }

    /// <summary>A scene mpv handed over (already upright and tight) as a picture.</summary>
    public static SKBitmap FromFrame(RawFrame frame) {
        var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        nint to = bitmap.GetPixels();
        for (int y = 0; y < frame.Height; y++) Marshal.Copy(frame.Data, y * frame.Stride, to + y * bitmap.RowBytes, frame.Width * 4);
        return bitmap;
    }

    /// <summary>Writes a cover's JPEG under another name first and puts it in place when it is whole. Returns its size in bytes.</summary>
    public static long SaveJpeg(SKBitmap picture, string file, int quality = JpegQuality) {
        Pictures.SaveJpeg(picture, file, quality);
        return new FileInfo(file).Length;
    }

    /// <summary>What a picture file holds: its upright size. Null when it can't be read.</summary>
    public static (int Width, int Height)? SizeOf(string path, string? ffmpeg, string? ffprobe) {
        var facts = MediaFactsReader.Read(path, ffmpeg, ffprobe);
        return facts is { Width: > 0, Height: > 0 } ? (facts.Width, facts.Height) : null;
    }

    /// <summary>
    /// Reads a picture file upright, as opaque BGRA (see-through parts on white, as in the grid). A JPEG is read no
    /// bigger than <paramref name="longest"/> asks for when that is given (it can be read at a half, a quarter or
    /// an eighth of its size, which is how a 48 MP photo becomes a 2,400 cover without 190 MB in between).
    /// HEIC and AVIF go through FFmpeg; a GIF or WebP gives its first picture. Null when it can't be read.
    /// </summary>
    public static SKBitmap? ReadPicture(string path, string? ffmpeg, int longest = 0) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        if (ffmpeg != null && FileKinds.UsesFfmpeg(path)) return Ffmpeg.DecodeStill(ffmpeg, path, longest);
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 256 * 1024, FileOptions.SequentialScan);
            using var codec = SKCodec.Create(stream);
            if (codec == null) return null;
            var info = codec.Info;
            int longer = Math.Max(info.Width, info.Height);
            if (longer <= 0) return null;
            float scale = longest > 0 && longer > longest ? (float)longest / longer : 1f;
            // (The reader gives the eighth nearest to what it is asked: the eighth at or above what is wanted is asked for.)
            var size = scale < 1f ? codec.GetScaledDimensions(TileSupply<object>.EighthAtOrAbove(scale)) : new SKSizeI(info.Width, info.Height);
            if (Math.Max(size.Width, size.Height) < Math.Min(longer, longest)) size = new SKSizeI(info.Width, info.Height);
            using var read = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            var result = codec.GetPixels(read.Info, read.GetPixels());
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) return null;
            return Upright(read, codec.EncodedOrigin);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    // Upright and opaque in one drawing: a photo saved lying on its side says so in its header.
    public static SKBitmap Upright(SKBitmap bitmap, SKEncodedOrigin origin) {
        bool swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var upright = new SKBitmap(new SKImageInfo(swaps ? bitmap.Height : bitmap.Width, swaps ? bitmap.Width : bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(upright);
        canvas.Clear(SKColors.White);
        float w = bitmap.Width, h = bitmap.Height;
        (float a, float b, float c, float d, float e, float f) = origin switch {
            SKEncodedOrigin.TopRight => (-1f, 0f, w, 0f, 1f, 0f),
            SKEncodedOrigin.BottomRight => (-1f, 0f, w, 0f, -1f, h),
            SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, h),
            SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),
            SKEncodedOrigin.RightTop => (0f, -1f, h, 1f, 0f, 0f),
            SKEncodedOrigin.RightBottom => (0f, -1f, h, -1f, 0f, w),
            SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, w),
            _ => (1f, 0f, 0f, 0f, 1f, 0f),
        };
        canvas.SetMatrix(new SKMatrix(a, b, c, d, e, f, 0, 0, 1));
        canvas.DrawBitmap(bitmap, 0, 0);
        return upright;
    }

    /// <summary>The same picture no longer than this on its long side (for showing in the cover window). Takes over the bitmap given.</summary>
    public static SKBitmap NoLongerThan(SKBitmap bitmap, int longest) {
        int longer = Math.Max(bitmap.Width, bitmap.Height);
        if (longest <= 0 || longer <= longest) return bitmap;
        double scale = (double)longest / longer;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Opaque);
        var small = bitmap.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (small == null) return bitmap;
        bitmap.Dispose();
        return small;
    }
}
