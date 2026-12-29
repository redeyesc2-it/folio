using Folio.Core.Documents;
using Folio.Core.Exporting;
using Folio.Core.Imaging;
using Folio.Core.Models;
using SkiaSharp;
using Xunit;

namespace Folio.Core.Tests;

public sealed class PageRendererTests
{
    private readonly PageRenderer _renderer = new();

    private static PageDocument NewPage(byte[] bytes, int dpi = 150)
    {
        var (w, h) = ImageLoader.Probe(bytes);
        return new PageDocument { OriginalWidth = w, OriginalHeight = h, SourceDpi = dpi };
    }

    [Fact]
    public void Original_render_keeps_dimensions_and_pixels()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);

        using var bitmap = _renderer.Render(source, page);

        Assert.Equal(500, bitmap.Width);
        Assert.Equal(300, bitmap.Height);
        Assert.Equal(TestImages.BeigeColour, TestImages.Pixel(bitmap, 150, 150 - 80));
        Assert.Equal(TestImages.CharcoalColour, TestImages.Pixel(bitmap, 35, 35));
        Assert.Equal(TestImages.VermilionColour, TestImages.Pixel(bitmap, 420, 140));
    }

    [Fact]
    public void Max_edge_scales_proportionally_for_previews()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);

        using var bitmap = _renderer.Render(source, page, maxEdge: 250);

        Assert.Equal(250, bitmap.Width);
        Assert.Equal(150, bitmap.Height);
        Assert.True(TestImages.Pixel(bitmap, 125, 75).Red < 100, "Centre bar should survive preview downscaling.");
    }

    [Fact]
    public void Rotating_clockwise_swaps_size_and_moves_content()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);
        PageTransforms.RotateClockwise(page);

        using var bitmap = _renderer.Render(source, page);

        Assert.Equal(300, bitmap.Width);
        Assert.Equal(500, bitmap.Height);
        // The top-left square rotates into the top-right corner.
        Assert.True(TestImages.Luma(TestImages.Pixel(bitmap, 265, 35)) < 100);
        Assert.True(TestImages.Luma(TestImages.Pixel(bitmap, 35, 35)) > 150);
    }

    [Fact]
    public void Rotating_counter_clockwise_moves_the_square_into_the_bottom_left()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);
        PageTransforms.RotateCounterClockwise(page);

        using var bitmap = _renderer.Render(source, page);

        Assert.Equal(300, bitmap.Width);
        Assert.Equal(500, bitmap.Height);
        Assert.True(TestImages.Luma(TestImages.Pixel(bitmap, 35, 465)) < 100);
        Assert.True(TestImages.Luma(TestImages.Pixel(bitmap, 35, 35)) > 150);
    }

    [Fact]
    public void Crop_uses_normalised_coordinates_in_rotated_space()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);
        PageTransforms.ApplyCrop(page, new CropRect(0.5, 0.5, 0.5, 0.5));

        using var bitmap = _renderer.Render(source, page);

        Assert.Equal(250, bitmap.Width);
        Assert.Equal(150, bitmap.Height);
        // Top-left anchor square is cropped away; vermilion block remains visible.
        Assert.True(TestImages.Luma(TestImages.Pixel(bitmap, 100, 100)) > 150);
        Assert.True(TestImages.Pixel(bitmap, 190, 25).Red > 140);
    }

    [Fact]
    public void Crop_and_rotation_survive_a_round_trip()
    {
        var page = new PageDocument
        {
            OriginalWidth = 1000,
            OriginalHeight = 2000,
            Crop = new CropRect(0.1, 0.2, 0.6, 0.5),
            Strokes =
            {
                new Stroke
                {
                    Points =
                    {
                        new NormalizedPoint(0.25, 0.6),
                        new NormalizedPoint(0.75, 0.4),
                    },
                },
            },
        };

        var originalCrop = page.Crop.Clone();
        var originalPoints = page.Strokes[0].Points.Select(p => (p.X, p.Y)).ToList();

        PageTransforms.RotateClockwise(page);
        // After 90° clockwise the page should be wider than it is tall.
        var rotatedSize = page.GetOutputPixelSize();
        Assert.True(rotatedSize.Width > rotatedSize.Height);

        PageTransforms.RotateCounterClockwise(page);

        Assert.Equal(0, page.NormalizedRotation);
        Assert.Equal(originalCrop.X, page.Crop!.X, 9);
        Assert.Equal(originalCrop.Y, page.Crop.Y, 9);
        Assert.Equal(originalCrop.Width, page.Crop.Width, 9);
        Assert.Equal(originalCrop.Height, page.Crop.Height, 9);
        for (int i = 0; i < originalPoints.Count; i++)
        {
            Assert.Equal(originalPoints[i].X, page.Strokes[0].Points[i].X, 9);
            Assert.Equal(originalPoints[i].Y, page.Strokes[0].Points[i].Y, 9);
        }
    }

    [Fact]
    public void Clean_finish_lifts_paper_tone_and_keeps_colour()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);

        using var original = _renderer.Render(source, page);
        page.Filter = PageFilter.Clean;
        using var clean = _renderer.Render(source, page);

        double originalPaper = TestImages.Luma(TestImages.Pixel(original, 150, 100));
        double cleanPaper = TestImages.Luma(TestImages.Pixel(clean, 150, 100));
        var cleanRed = TestImages.Pixel(clean, 420, 140);

        Assert.True(cleanPaper > originalPaper + 8, $"Paper should brighten: {originalPaper:F1} -> {cleanPaper:F1}");
        Assert.True(cleanRed.Red > cleanRed.Green + 50, "Vermilion block should stay clearly red.");
    }

    [Fact]
    public void Gray_finish_produces_neutral_pixels()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source) ;
        page.Filter = PageFilter.Gray;

        using var bitmap = _renderer.Render(source, page);
        var redBlock = TestImages.Pixel(bitmap, 420, 140);
        var paper = TestImages.Pixel(bitmap, 150, 100);

        Assert.Equal(redBlock.Red, redBlock.Green);
        Assert.Equal(redBlock.Green, redBlock.Blue);
        Assert.Equal(paper.Red, paper.Green);
        Assert.Equal(paper.Green, paper.Blue);
    }

    [Fact]
    public void Ink_finish_pushes_paper_white_and_ink_black()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);
        page.Filter = PageFilter.Ink;

        using var bitmap = _renderer.Render(source, page);

        var paper = TestImages.Pixel(bitmap, 150, 100);
        var ink = TestImages.Pixel(bitmap, 35, 35);

        Assert.True(paper.Red >= 245, $"Paper should be near white, was {paper.Red}.");
        Assert.Equal(paper.Red, paper.Green);
        Assert.Equal(paper.Green, paper.Blue);
        Assert.True(ink.Red <= 25, $"Charcoal should be near black, was {ink.Red}.");
    }

    [Fact]
    public void Pen_markup_is_burned_into_the_render()
    {
        byte[] source = TestImages.CreateWhiteSheet();
        var page = NewPage(source);
        using var before = _renderer.Render(source, page);
        Assert.True(TestImages.Pixel(before, 100, 150).Red > 250);

        page.Strokes.Add(new Stroke
        {
            Tool = StrokeTool.Pen,
            Color = "#E25732",
            Width = 0.035,
            Points = { new NormalizedPoint(0.2, 0.5), new NormalizedPoint(0.8, 0.5) },
        });

        using var after = _renderer.Render(source, page);
        var strokePixel = TestImages.Pixel(after, 100, 150);

        Assert.True(strokePixel.Red > 180);
        Assert.True(strokePixel.Green < 130);
        Assert.True(strokePixel.Blue < 100);
    }

    [Fact]
    public void Markup_is_hidden_when_requested()
    {
        byte[] source = TestImages.CreateWhiteSheet();
        var page = NewPage(source);
        page.Strokes.Add(new Stroke
        {
            Tool = StrokeTool.Pen,
            Color = "#1B1814",
            Width = 0.04,
            Points = { new NormalizedPoint(0.2, 0.5), new NormalizedPoint(0.8, 0.5) },
        });

        using var withMarkup = _renderer.Render(source, page, includeMarkup: true);
        using var withoutMarkup = _renderer.Render(source, page, includeMarkup: false);

        Assert.True(TestImages.Luma(TestImages.Pixel(withMarkup, 100, 150)) < 80);
        Assert.True(TestImages.Luma(TestImages.Pixel(withoutMarkup, 100, 150)) > 245);
    }

    [Fact]
    public void Highlighter_tints_paper_but_leaves_dark_text_dark()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);
        page.Strokes.Add(new Stroke
        {
            Tool = StrokeTool.Highlighter,
            Color = "#F1C45B",
            Width = 0.08,
            Points = { new NormalizedPoint(0.1, 0.5), new NormalizedPoint(0.9, 0.5) },
        });

        using var bitmap = _renderer.Render(source, page);

        var onPaper = TestImages.Pixel(bitmap, 100, 150);
        var onBar = TestImages.Pixel(bitmap, 250, 150);

        Assert.True(onPaper.Red > onPaper.Blue + 25, "Highlighter should warm the paper.");
        Assert.True(TestImages.Luma(onBar) < 110, "Dark text under a highlighter should remain legible.");
    }

    [Fact]
    public void Png_and_jpeg_encoders_return_decodable_images()
    {
        byte[] source = TestImages.CreateSheet();
        var page = NewPage(source);

        byte[] png = _renderer.RenderPng(source, page, maxEdge: 200);
        byte[] jpg = _renderer.RenderJpeg(source, page, quality: 85, maxEdge: 200);

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, jpg.Take(2).ToArray());
        Assert.Equal((200, 120), ImageLoader.Probe(png));
        Assert.Equal((200, 120), ImageLoader.Probe(jpg));
    }

    [Fact]
    public void Invalid_image_data_is_rejected_with_a_clear_error()
    {
        Assert.Throws<InvalidDataException>(() => ImageLoader.Probe([1, 2, 3, 4, 5]));
        Assert.Throws<InvalidDataException>(() => ImageLoader.Probe(Array.Empty<byte>()));
    }
}
