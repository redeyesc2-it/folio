using Folio.Core.Models;
using SkiaSharp;

namespace Folio.Core.Imaging;

/// <summary>
/// Fast, document-aware colour finishes: auto-levels for Clean, a gentler neutral curve for Gray,
/// and a smooth black/white curve for Ink.
/// </summary>
internal static class ColorAdjustments
{
    public static void Apply(SKBitmap bitmap, PageFilter filter)
    {
        if (filter == PageFilter.Original)
        {
            return;
        }

        if (bitmap.ColorType != SKColorType.Bgra8888)
        {
            throw new InvalidOperationException("Colour finishes require a BGRA8888 bitmap.");
        }

        int pixelCount = bitmap.Width * bitmap.Height;
        if (pixelCount == 0)
        {
            return;
        }

        Span<int> histogram = stackalloc int[256];
        histogram.Clear();

        unsafe
        {
            byte* pixels = (byte*)bitmap.GetPixels().ToPointer();
            for (int i = 0; i < pixelCount; i++)
            {
                byte* p = pixels + i * 4;
                histogram[Luma(p[2], p[1], p[0])]++;
            }

            switch (filter)
            {
                case PageFilter.Clean:
                    ApplyClean(pixels, pixelCount, histogram);
                    break;
                case PageFilter.Gray:
                    ApplyGray(pixels, pixelCount, histogram);
                    break;
                case PageFilter.Ink:
                    ApplyInk(pixels, pixelCount, histogram);
                    break;
            }
        }
    }

    private static unsafe void ApplyClean(byte* pixels, int pixelCount, Span<int> histogram)
    {
        var (black, white) = RobustRange(histogram, pixelCount, 0.012, 0.988);
        Span<byte> lut = stackalloc byte[256];
        double span = white - black;
        for (int c = 0; c < 256; c++)
        {
            double t = Math.Clamp((c - black) / span, 0, 1);
            t = Math.Clamp((t - 0.5) * 1.07 + 0.5 + 0.018, 0, 1);
            lut[c] = (byte)(t * 255 + 0.5);
        }

        Span<byte> grayLut = stackalloc byte[256];
        for (int c = 0; c < 256; c++)
        {
            grayLut[c] = lut[c];
        }

        for (int i = 0; i < pixelCount; i++)
        {
            byte* p = pixels + i * 4;
            int nr = lut[p[2]];
            int ng = lut[p[1]];
            int nb = lut[p[0]];
            int luma = (nr * 77 + ng * 150 + nb * 29) >> 8;

            // A whisper of desaturation calms coloured paper casts without flattening photos.
            p[2] = (byte)((nr * 240 + luma * 15 + 128) >> 8);
            p[1] = (byte)((ng * 240 + luma * 15 + 128) >> 8);
            p[0] = (byte)((nb * 240 + luma * 15 + 128) >> 8);
            p[3] = 255;
        }
    }

    private static unsafe void ApplyGray(byte* pixels, int pixelCount, Span<int> histogram)
    {
        var (black, white) = RobustRange(histogram, pixelCount, 0.012, 0.988);
        Span<byte> lut = stackalloc byte[256];
        double span = white - black;
        for (int c = 0; c < 256; c++)
        {
            double t = Math.Clamp((c - black) / span, 0, 1);
            t = Math.Clamp((t - 0.5) * 1.04 + 0.5 + 0.012, 0, 1);
            lut[c] = (byte)(t * 255 + 0.5);
        }

        for (int i = 0; i < pixelCount; i++)
        {
            byte* p = pixels + i * 4;
            byte value = lut[Luma(p[2], p[1], p[0])];
            p[0] = value;
            p[1] = value;
            p[2] = value;
            p[3] = 255;
        }
    }

    private static unsafe void ApplyInk(byte* pixels, int pixelCount, Span<int> histogram)
    {
        var (black, white) = RobustRange(histogram, pixelCount, 0.010, 0.985);
        double span = white - black;
        Span<byte> lut = stackalloc byte[256];
        for (int c = 0; c < 256; c++)
        {
            double t = Math.Clamp((c - black) / span, 0, 1);
            double s = SmoothStep(0.22, 0.70, t);
            lut[c] = (byte)(s * 255 + 0.5);
        }

        for (int i = 0; i < pixelCount; i++)
        {
            byte* p = pixels + i * 4;
            byte value = lut[Luma(p[2], p[1], p[0])];
            p[0] = value;
            p[1] = value;
            p[2] = value;
            p[3] = 255;
        }
    }

    private static (double Black, double White) RobustRange(Span<int> histogram, int total, double lowPercentile, double highPercentile)
    {
        double black = Percentile(histogram, total, lowPercentile);
        double white = Percentile(histogram, total, highPercentile);
        if (white - black < 36)
        {
            double mid = (black + white) / 2;
            black = Math.Max(0, mid - 24);
            white = Math.Min(255, mid + 24);
            if (white - black < 12)
            {
                black = Math.Max(0, mid - 12);
                white = Math.Min(255, mid + 12);
            }
        }

        if (white <= black)
        {
            white = Math.Min(255, black + 1);
            if (white <= black)
            {
                black = 254;
                white = 255;
            }
        }

        return (black, white);
    }

    private static double Percentile(ReadOnlySpan<int> histogram, int total, double percentile)
    {
        long target = (long)Math.Ceiling(total * percentile);
        long cumulative = 0;
        for (int i = 0; i < histogram.Length; i++)
        {
            cumulative += histogram[i];
            if (cumulative >= target)
            {
                return i;
            }
        }

        return 255;
    }

    private static int Luma(int r, int g, int b) => (r * 77 + g * 150 + b * 29) >> 8;

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
