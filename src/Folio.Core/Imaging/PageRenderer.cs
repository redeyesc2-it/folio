using System.Globalization;
using Folio.Core.Models;
using SkiaSharp;

namespace Folio.Core.Imaging;

/// <summary>
/// Renders a page by replaying its non-destructive edits: rotation, crop, colour finish, then markup.
/// The same renderer powers previews, thumbnails, image export and PDF export.
/// </summary>
public sealed class PageRenderer
{
    public const int DefaultPreviewMaxEdge = 1400;
    public const int DefaultThumbnailMaxEdge = 300;

    private static readonly SKSamplingOptions HighQualitySampling =
        new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public byte[] RenderPng(byte[] sourceBytes, PageDocument page, int? maxEdge = null, bool includeMarkup = true)
    {
        using var bitmap = Render(sourceBytes, page, maxEdge, includeMarkup);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("The page could not be encoded as PNG.");
        return data.ToArray();
    }

    public byte[] RenderJpeg(byte[] sourceBytes, PageDocument page, int quality = 90, int? maxEdge = null, bool includeMarkup = true)
    {
        using var bitmap = Render(sourceBytes, page, maxEdge, includeMarkup);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 1, 100))
            ?? throw new InvalidOperationException("The page could not be encoded as JPEG.");
        return data.ToArray();
    }

    /// <summary>Renders a page to a fresh, fully opaque BGRA bitmap. The caller owns the result.</summary>
    public SKBitmap Render(byte[] sourceBytes, PageDocument page, int? maxEdge = null, bool includeMarkup = true)
    {
        ArgumentNullException.ThrowIfNull(sourceBytes);
        ArgumentNullException.ThrowIfNull(page);

        using var decoded = ImageLoader.DecodeOriented(sourceBytes);
        int rotation = page.NormalizedRotation;
        bool swapped = rotation is 90 or 270;
        int rotatedWidth = swapped ? decoded.Height : decoded.Width;
        int rotatedHeight = swapped ? decoded.Width : decoded.Height;

        // Resolve the normalised crop in rotated pixel space.
        var crop = page.Crop?.Normalized() ?? new CropRect(0, 0, 1, 1);
        double cropLeft = crop.X * rotatedWidth;
        double cropTop = crop.Y * rotatedHeight;
        double cropRight = Math.Min(rotatedWidth, (crop.X + crop.Width) * rotatedWidth);
        double cropBottom = Math.Min(rotatedHeight, (crop.Y + crop.Height) * rotatedHeight);
        int cx = Math.Clamp((int)Math.Floor(cropLeft), 0, rotatedWidth - 1);
        int cy = Math.Clamp((int)Math.Floor(cropTop), 0, rotatedHeight - 1);
        int cw = Math.Max(1, Math.Min(rotatedWidth - cx, (int)Math.Ceiling(cropRight) - cx));
        int ch = Math.Max(1, Math.Min(rotatedHeight - cy, (int)Math.Ceiling(cropBottom) - cy));

        double scale = 1;
        if (maxEdge is > 0)
        {
            scale = Math.Min(1.0, maxEdge.Value / (double)Math.Max(cw, ch));
        }

        int outWidth = Math.Max(1, (int)Math.Round(cw * scale));
        int outHeight = Math.Max(1, (int)Math.Round(ch * scale));

        // First pass: rotate (and pre-scale when rendering a preview).
        int preWidth = Math.Max(1, (int)Math.Round(rotatedWidth * scale));
        int preHeight = Math.Max(1, (int)Math.Round(rotatedHeight * scale));
        using var rotated = new SKBitmap(new SKImageInfo(preWidth, preHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        rotated.Erase(SKColors.White);

        using (var rotatedCanvas = new SKCanvas(rotated))
        using (var sourceImage = SKImage.FromBitmap(decoded))
        {
            rotatedCanvas.Save();
            switch (rotation)
            {
                case 90:
                    rotatedCanvas.Translate(preWidth, 0);
                    rotatedCanvas.RotateDegrees(90);
                    break;
                case 180:
                    rotatedCanvas.Translate(preWidth, preHeight);
                    rotatedCanvas.RotateDegrees(180);
                    break;
                case 270:
                    rotatedCanvas.Translate(0, preHeight);
                    rotatedCanvas.RotateDegrees(270);
                    break;
            }

            rotatedCanvas.DrawImage(
                sourceImage,
                new SKRect(0, 0, decoded.Width, decoded.Height),
                new SKRect(0, 0, (float)(decoded.Width * scale), (float)(decoded.Height * scale)),
                HighQualitySampling,
                null);
            rotatedCanvas.Restore();
            rotatedCanvas.Flush();
        }

        // Second pass: crop and fit to the requested output size.
        var output = new SKBitmap(new SKImageInfo(outWidth, outHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        output.Erase(SKColors.White);
        using (var outputCanvas = new SKCanvas(output))
        using (var rotatedImage = SKImage.FromBitmap(rotated))
        {
            var sourceRect = new SKRect(
                (float)(cx * scale),
                (float)(cy * scale),
                (float)((cx + cw) * scale),
                (float)((cy + ch) * scale));
            var destRect = new SKRect(0, 0, outWidth, outHeight);
            outputCanvas.DrawImage(rotatedImage, sourceRect, destRect, HighQualitySampling, null);
            outputCanvas.Flush();
        }

        ColorAdjustments.Apply(output, page.Filter);

        if (includeMarkup && page.Strokes.Count > 0)
        {
            DrawStrokes(output, page.Strokes, output.Width, output.Height);
        }

        return output;
    }

    private static void DrawStrokes(SKBitmap bitmap, IReadOnlyList<Stroke> strokes, int width, int height)
    {
        using var canvas = new SKCanvas(bitmap);
        float minEdge = Math.Min(width, height);

        foreach (var stroke in strokes)
        {
            if (stroke.Points.Count == 0)
            {
                continue;
            }

            using var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Max(2f, (float)(stroke.Width * minEdge)),
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
            };

            var color = ParseHexColor(stroke.Color);
            if (stroke.Tool == StrokeTool.Highlighter)
            {
                paint.Color = color.WithAlpha(108);
                paint.BlendMode = SKBlendMode.Multiply;
            }
            else
            {
                paint.Color = color;
            }

            if (stroke.Points.Count == 1)
            {
                var only = stroke.Points[0];
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawCircle((float)(only.X * width), (float)(only.Y * height), paint.StrokeWidth / 2f, paint);
                continue;
            }

            using var path = BuildSmoothPath(stroke.Points, width, height);
            canvas.DrawPath(path, paint);
        }

        canvas.Flush();
    }

    private static SKPath BuildSmoothPath(IReadOnlyList<NormalizedPoint> points, int width, int height)
    {
        var path = new SKPath();
        float firstX = (float)(points[0].X * width);
        float firstY = (float)(points[0].Y * height);
        path.MoveTo(firstX, firstY);

        if (points.Count == 2)
        {
            path.LineTo((float)(points[1].X * width), (float)(points[1].Y * height));
            return path;
        }

        for (int i = 1; i < points.Count - 1; i++)
        {
            float px = (float)(points[i].X * width);
            float py = (float)(points[i].Y * height);
            float nx = (float)(points[i + 1].X * width);
            float ny = (float)(points[i + 1].Y * height);
            path.QuadTo(px, py, (px + nx) / 2f, (py + ny) / 2f);
        }

        var last = points[^1];
        path.LineTo((float)(last.X * width), (float)(last.Y * height));
        return path;
    }

    public static SKColor ParseHexColor(string hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            var text = hex.Trim().TrimStart('#');
            if (text.Length == 6 && int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            {
                return new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            }

            if (text.Length == 8 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
            {
                return new SKColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
            }
        }

        return new SKColor(0x1B, 0x18, 0x14);
    }
}
