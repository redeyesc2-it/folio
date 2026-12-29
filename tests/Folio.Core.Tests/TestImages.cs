using SkiaSharp;

namespace Folio.Core.Tests;

internal static class TestImages
{
    public static readonly SKColor PaperColour = new(0xF4, 0xEF, 0xE6);
    public static readonly SKColor BeigeColour = new(0xD9, 0xCE, 0xBC);
    public static readonly SKColor CharcoalColour = new(0x3A, 0x38, 0x35);
    public static readonly SKColor VermilionColour = new(0xC9, 0x3A, 0x24);

    /// <summary>
    /// 500×300 test sheet: a beige background, a charcoal square in the top-left (10..60 × 10..60),
    /// a vermilion block on the right, and a charcoal bar across the centre.
    /// </summary>
    public static byte[] CreateSheet(int width = 500, int height = 300)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(BeigeColour);

        using var charcoal = new SKPaint { Color = CharcoalColour, IsAntialias = false };
        using var vermilion = new SKPaint { Color = VermilionColour, IsAntialias = false };

        // Anchor square in the top-left.
        canvas.DrawRect(new SKRect(10, 10, 60, 60), charcoal);

        // Vermilion block on the right-hand side.
        canvas.DrawRect(new SKRect(width - 110, 80, width - 30, 200), vermilion);

        // Centre bar used for markup tests.
        canvas.DrawRect(new SKRect(width / 2f - 60, height / 2f - 18, width / 2f + 60, height / 2f + 18), charcoal);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static byte[] CreateWhiteSheet(int width = 500, int height = 300)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static SKColor Pixel(SKBitmap bitmap, int x, int y) => bitmap.GetPixel(x, y);

    public static double Luma(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory(string label = "folio-tests")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{label}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
        catch
        {
            // Test cleanup is best-effort.
        }
    }
}
