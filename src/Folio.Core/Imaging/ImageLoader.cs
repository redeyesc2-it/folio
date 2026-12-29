using SkiaSharp;

namespace Folio.Core.Imaging;

/// <summary>Decodes image bytes into an opaque, oriented BGRA bitmap ready for editing.</summary>
public static class ImageLoader
{
    public static SKBitmap DecodeOriented(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("The image is empty.");
        }

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("The file is not a supported image.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new InvalidDataException("The image has no pixels.");
        }

        using var raw = new SKBitmap(info);
        var result = codec.GetPixels(info, raw.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            throw new InvalidDataException($"The image could not be decoded ({result}).");
        }

        return ApplyOrigin(raw, codec.EncodedOrigin);
    }

    /// <summary>Returns the oriented pixel size without keeping the decoded bitmap.</summary>
    public static (int Width, int Height) Probe(byte[] bytes)
    {
        using var bitmap = DecodeOriented(bytes);
        return (bitmap.Width, bitmap.Height);
    }

    /// <summary>Returns a file extension suitable for storing these bytes in the library.</summary>
    public static string DetectExtension(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        return codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Png => ".png",
            SKEncodedImageFormat.Webp => ".webp",
            SKEncodedImageFormat.Bmp => ".bmp",
            SKEncodedImageFormat.Gif => ".gif",
            _ => ".img",
        };
    }

    private static SKBitmap ApplyOrigin(SKBitmap raw, SKEncodedOrigin origin)
    {
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int width = swap ? raw.Height : raw.Width;
        int height = swap ? raw.Width : raw.Height;

        var dest = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(dest);
        using var paint = new SKPaint { IsAntialias = false };
        canvas.Clear(SKColors.White);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(raw.Width, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(width, height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop: // transpose
                canvas.Concat(new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1));
                break;
            case SKEncodedOrigin.RightTop: // rotate 90° clockwise
                canvas.Translate(raw.Height, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom: // transverse
                canvas.Concat(new SKMatrix(0, -1, raw.Height, -1, 0, raw.Width, 0, 0, 1));
                break;
            case SKEncodedOrigin.LeftBottom: // rotate 270° clockwise
                canvas.Translate(0, raw.Width);
                canvas.RotateDegrees(270);
                break;
        }

        canvas.DrawBitmap(raw, 0, 0, paint);
        canvas.Flush();
        return dest;
    }
}
