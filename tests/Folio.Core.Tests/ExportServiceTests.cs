using System.IO.Compression;
using System.Text.RegularExpressions;
using Folio.Core.Documents;
using Folio.Core.Exporting;
using Folio.Core.Imaging;
using Folio.Core.Models;
using Xunit;

namespace Folio.Core.Tests;

public sealed class ExportServiceTests
{
    private readonly ExportService _export = new();

    private static (DocumentStore Store, FolioDocument Document, TempDirectory Temp) CreateDocument(int pages)
    {
        var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Reading Room / Plan 2026");
        for (int i = 0; i < pages; i++)
        {
            store.AddPage(document, TestImages.CreateSheet(800, 1100));
        }

        store.Save(document);
        return (store, document, temp);
    }

    private static int CountPdfPages(byte[] pdf)
    {
        string text = System.Text.Encoding.Latin1.GetString(pdf);
        return Regex.Matches(text, @"/Type\s*/Page(?!s)").Count;
    }

    [Theory]
    [InlineData(ExportFidelity.High)]
    [InlineData(ExportFidelity.Balanced)]
    [InlineData(ExportFidelity.Compact)]
    public void Pdf_export_produces_a_valid_multi_page_document(ExportFidelity fidelity)
    {
        var (store, document, temp) = CreateDocument(2);
        using var _ = temp;

        var artifact = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Pdf, Fidelity = fidelity });

        Assert.Equal("application/pdf", artifact.MediaType);
        Assert.Equal("Reading Room - Plan 2026.pdf", artifact.FileName);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(artifact.Bytes, 0, 5));
        Assert.EndsWith("%%EOF", System.Text.Encoding.ASCII.GetString(artifact.Bytes, Math.Max(0, artifact.Bytes.Length - 20), Math.Min(20, artifact.Bytes.Length)).Trim());
        Assert.Equal(2, CountPdfPages(artifact.Bytes));
        Assert.True(artifact.Bytes.Length > 8_000, $"Expected a non-trivial PDF, got {artifact.Bytes.Length} bytes.");
    }

    [Fact]
    public void Pdf_page_mode_uses_a4_media_box_for_fit_and_full_bleed()
    {
        var (store, document, temp) = CreateDocument(1);
        using var _ = temp;

        byte[] fit = _export.BuildPdf(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Pdf, PdfPageSize = PdfPageSizeMode.A4Fit });
        byte[] fullBleed = _export.BuildPdf(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Pdf, PdfPageSize = PdfPageSizeMode.A4FullBleed });
        byte[] match = _export.BuildPdf(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Pdf, PdfPageSize = PdfPageSizeMode.MatchScan });

        // A4 is 595.28 × 841.89 pt. Match-scan at 150 dpi for an 800×1100 image is 384×528 pt.
        string fitText = System.Text.Encoding.Latin1.GetString(fit);
        string fullBleedText = System.Text.Encoding.Latin1.GetString(fullBleed);
        string matchText = System.Text.Encoding.Latin1.GetString(match);
        AssertMediaBox(fitText, @"595(?:\.\d+)?\s+84[12](?:\.\d+)?");
        AssertMediaBox(fullBleedText, @"595(?:\.\d+)?\s+84[12](?:\.\d+)?");
        AssertMediaBox(matchText, @"384(?:\.\d+)?\s+528(?:\.\d+)?");
    }

    private static void AssertMediaBox(string pdfText, string expectedSizePattern)
    {
        string[] boxes = Regex.Matches(pdfText, @"/MediaBox\s*\[[^\]]*\]").Select(m => m.Value).ToArray();
        Assert.True(
            boxes.Any(b => Regex.IsMatch(b, $@"^/MediaBox\s*\[\s*0\s+0\s+{expectedSizePattern}\s*\]$")),
            $"Expected MediaBox matching '{expectedSizePattern}'. Found: {string.Join(" | ", boxes)}");
    }

    [Fact]
    public void Export_excludes_markup_when_requested()
    {
        var (store, document, temp) = CreateDocument(1);
        using var _ = temp;
        document.Pages[0].Strokes.Add(new Stroke
        {
            Tool = StrokeTool.Pen,
            Color = "#1B1814",
            Width = 0.05,
            Points = { new NormalizedPoint(0.1, 0.5), new NormalizedPoint(0.9, 0.5) },
        });

        var withMarkup = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Png, IncludeMarkup = true });
        var withoutMarkup = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Png, IncludeMarkup = false });

        using var streamWith = new MemoryStream(withMarkup.Bytes);
        using var streamWithout = new MemoryStream(withoutMarkup.Bytes);
        using var imageWith = SkiaSharp.SKBitmap.Decode(streamWith);
        using var imageWithout = SkiaSharp.SKBitmap.Decode(streamWithout);
        Assert.True(TestImages.Luma(imageWith.GetPixel(400, 550)) < 80);
        Assert.True(TestImages.Luma(imageWithout.GetPixel(400, 550)) is > 40 and < 80);
        Assert.True(TestImages.Luma(imageWith.GetPixel(400, 550)) < TestImages.Luma(imageWithout.GetPixel(400, 550)));
        Assert.NotEqual(withMarkup.Bytes.Length, withoutMarkup.Bytes.Length);
    }

    [Fact]
    public void Single_page_png_export_returns_the_image_directly()
    {
        var (store, document, temp) = CreateDocument(1);
        using var _ = temp;

        var artifact = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Png });

        Assert.Equal("image/png", artifact.MediaType);
        Assert.Equal("Reading Room - Plan 2026.png", artifact.FileName);
        Assert.Equal((800, 1100), ImageLoader.Probe(artifact.Bytes));
    }

    [Fact]
    public void Single_page_jpg_export_returns_a_jpeg()
    {
        var (store, document, temp) = CreateDocument(1);
        using var _ = temp;

        var artifact = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = ExportFormat.Jpg, Fidelity = ExportFidelity.Balanced });

        Assert.Equal("image/jpeg", artifact.MediaType);
        Assert.Equal("Reading Room - Plan 2026.jpg", artifact.FileName);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, artifact.Bytes.Take(2).ToArray());
        Assert.Equal((800, 1100), ImageLoader.Probe(artifact.Bytes));
    }

    [Theory]
    [InlineData(ExportFormat.Png, "png")]
    [InlineData(ExportFormat.Jpg, "jpg")]
    public void Multi_page_image_export_arrives_as_a_zip_of_ordered_pages(ExportFormat format, string extension)
    {
        var (store, document, temp) = CreateDocument(3);
        using var _ = temp;

        var artifact = _export.BuildArtifact(document, p => store.ReadPageSource(document, p),
            new ExportOptions { Format = format });

        Assert.Equal("application/zip", artifact.MediaType);
        Assert.Equal($"Reading Room - Plan 2026-3-pages-{extension}.zip", artifact.FileName);

        using var stream = new MemoryStream(artifact.Bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(3, archive.Entries.Count);
        Assert.Equal(
            new[] { $"Reading Room - Plan 2026-01.{extension}", $"Reading Room - Plan 2026-02.{extension}", $"Reading Room - Plan 2026-03.{extension}" },
            archive.Entries.Select(e => e.FullName).ToArray());

        foreach (var entry in archive.Entries)
        {
            using var entryStream = entry.Open();
            using var pageBytes = new MemoryStream();
            entryStream.CopyTo(pageBytes);
            Assert.Equal((800, 1100), ImageLoader.Probe(pageBytes.ToArray()));
        }
    }

    [Fact]
    public void Exporting_an_empty_document_fails_clearly()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Empty");

        var error = Assert.Throws<InvalidOperationException>(() =>
            _export.BuildArtifact(document, p => store.ReadPageSource(document, p), new ExportOptions()));

        Assert.Contains("no pages", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Quarterly report", "Quarterly report")]
    [InlineData("  A/B:C*D?E  ", "A-B-C-D-E")]
    [InlineData("Line\nBreak", "Line-Break")]
    [InlineData("...", "Folio Scan")]
    [InlineData("", "Folio Scan")]
    public void File_names_are_sanitised(string input, string expected)
    {
        Assert.Equal(expected, ExportService.SanitizeFileName(input));
    }
}
