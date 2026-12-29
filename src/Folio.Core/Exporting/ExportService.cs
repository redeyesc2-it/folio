using Folio.Core.Imaging;
using Folio.Core.Models;
using SkiaSharp;

namespace Folio.Core.Exporting;

public enum PdfPageSizeMode
{
    /// <summary>Every page is A4, with the image fitted inside a margin.</summary>
    A4Fit = 0,

    /// <summary>Page dimensions follow the scan's physical size at its source DPI.</summary>
    MatchScan = 1,

    /// <summary>Every page is A4 and the image fills it edge to edge.</summary>
    A4FullBleed = 2,
}

/// <summary>Options for turning a folio into a PDF or a set of page images.</summary>
public sealed record ExportOptions
{
    public ExportFormat Format { get; init; } = ExportFormat.Pdf;
    public ExportFidelity Fidelity { get; init; } = ExportFidelity.High;
    public PdfPageSizeMode PdfPageSize { get; init; } = PdfPageSizeMode.A4Fit;
    public bool IncludeMarkup { get; init; } = true;
}

public sealed record ExportArtifact(string FileName, string MediaType, byte[] Bytes);

/// <summary>Builds export files in memory so the UI can save them wherever the user chooses.</summary>
public sealed class ExportService
{
    private const float A4Width = 595.28f;
    private const float A4Height = 841.89f;
    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly PageRenderer _renderer;

    public ExportService(PageRenderer? renderer = null)
    {
        _renderer = renderer ?? new PageRenderer();
    }

    public ExportArtifact BuildArtifact(FolioDocument document, Func<PageDocument, byte[]> sourceResolver, ExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(sourceResolver);
        ArgumentNullException.ThrowIfNull(options);
        if (document.Pages.Count == 0)
        {
            throw new InvalidOperationException("There are no pages to export.");
        }

        return options.Format switch
        {
            ExportFormat.Pdf => new ExportArtifact(
                $"{SanitizeFileName(document.Title)}.pdf",
                "application/pdf",
                BuildPdf(document, sourceResolver, options)),
            ExportFormat.Png => BuildImages(document, sourceResolver, options, ExportFormat.Png),
            ExportFormat.Jpg => BuildImages(document, sourceResolver, options, ExportFormat.Jpg),
            _ => throw new ArgumentOutOfRangeException(nameof(options), "Unknown export format."),
        };
    }

    public byte[] BuildPdf(FolioDocument document, Func<PageDocument, byte[]> sourceResolver, ExportOptions options)
    {
        int jpegQuality = options.Fidelity switch
        {
            ExportFidelity.High => 94,
            ExportFidelity.Balanced => 86,
            ExportFidelity.Compact => 74,
            _ => 90,
        };

        float margin = options.Fidelity switch
        {
            ExportFidelity.High => 34f,
            ExportFidelity.Balanced => 28f,
            ExportFidelity.Compact => 22f,
            _ => 28f,
        };

        var metadata = new SKDocumentPdfMetadata
        {
            Title = string.IsNullOrWhiteSpace(document.Title) ? "Folio Scan" : document.Title.Trim(),
            Author = "Folio Scan Studio",
            Subject = "Scanned document",
            Creator = "Folio Scan Studio",
            Creation = document.CreatedAt.ToLocalTime(),
            Modified = DateTime.Now,
        };

        using var stream = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(stream, metadata)
            ?? throw new InvalidOperationException("The PDF writer could not be created."))
        {
            foreach (var page in document.Pages)
            {
                byte[] source = sourceResolver(page);
                using var bitmap = _renderer.Render(source, page, maxEdge: null, includeMarkup: options.IncludeMarkup);
                using var image = SKImage.FromBitmap(bitmap);
                using var jpegData = image.Encode(SKEncodedImageFormat.Jpeg, jpegQuality)
                    ?? throw new InvalidOperationException("A page could not be encoded for PDF export.");
                using var embedded = SKImage.FromEncodedData(jpegData);

                float imageWidth = bitmap.Width;
                float imageHeight = bitmap.Height;
                (float pageWidth, float pageHeight, SKRect destination) = LayoutPdfPage(
                    imageWidth, imageHeight, page.SourceDpi <= 0 ? 150 : page.SourceDpi, options.PdfPageSize, margin);

                using (var canvas = pdf.BeginPage(pageWidth, pageHeight))
                {
                    canvas.Clear(SKColors.White);
                    canvas.DrawImage(embedded, destination, Sampling, null);
                    canvas.Flush();
                }

                pdf.EndPage();
            }

            pdf.Close();
        }

        return stream.ToArray();
    }

    private ExportArtifact BuildImages(
        FolioDocument document,
        Func<PageDocument, byte[]> sourceResolver,
        ExportOptions options,
        ExportFormat format)
    {
        int jpegQuality = options.Fidelity switch
        {
            ExportFidelity.High => 94,
            ExportFidelity.Balanced => 86,
            ExportFidelity.Compact => 74,
            _ => 90,
        };

        using var bundle = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(bundle, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            if (document.Pages.Count == 1)
            {
                // Single-page image sets are saved directly by the app; the artifact carries the only page.
                var page = document.Pages[0];
                var bytes = RenderImage(page, sourceResolver(page), format, jpegQuality, options.IncludeMarkup);
                return new ExportArtifact(
                    $"{SanitizeFileName(document.Title)}.{ExtensionFor(format)}",
                    MediaTypeFor(format),
                    bytes);
            }

            string baseTitle = SanitizeFileName(document.Title);
            for (int i = 0; i < document.Pages.Count; i++)
            {
                var page = document.Pages[i];
                var bytes = RenderImage(page, sourceResolver(page), format, jpegQuality, options.IncludeMarkup);
                string fileName = $"{baseTitle}-{i + 1:00}.{ExtensionFor(format)}";
                var entry = archive.CreateEntry(fileName, System.IO.Compression.CompressionLevel.NoCompression);
                using var entryStream = entry.Open();
                entryStream.Write(bytes, 0, bytes.Length);
            }
        }

        // Multiple pages are delivered as one tidy bundle so a single save dialog is enough.
        return new ExportArtifact(
            $"{SanitizeFileName(document.Title)}-{document.Pages.Count}-pages-{ExtensionFor(format)}.zip",
            "application/zip",
            bundle.ToArray());
    }

    private byte[] RenderImage(PageDocument page, byte[] source, ExportFormat format, int jpegQuality, bool includeMarkup)
    {
        return format == ExportFormat.Jpg
            ? _renderer.RenderJpeg(source, page, jpegQuality, maxEdge: null, includeMarkup: includeMarkup)
            : _renderer.RenderPng(source, page, maxEdge: null, includeMarkup: includeMarkup);
    }

    private static (float PageWidth, float PageHeight, SKRect Destination) LayoutPdfPage(
        float imageWidth, float imageHeight, int sourceDpi, PdfPageSizeMode mode, float margin)
    {
        if (mode == PdfPageSizeMode.MatchScan)
        {
            float width = imageWidth * 72f / sourceDpi;
            float height = imageHeight * 72f / sourceDpi;
            return (width, height, new SKRect(0, 0, width, height));
        }

        bool landscape = imageWidth > imageHeight;
        float pageWidth = landscape ? A4Height : A4Width;
        float pageHeight = landscape ? A4Width : A4Height;

        if (mode == PdfPageSizeMode.A4FullBleed)
        {
            // Cover the page while keeping proportions; a tiny centre crop is preferable to distortion.
            float scale = Math.Max(pageWidth / imageWidth, pageHeight / imageHeight);
            float width = imageWidth * scale;
            float height = imageHeight * scale;
            float x = (pageWidth - width) / 2f;
            float y = (pageHeight - height) / 2f;
            return (pageWidth, pageHeight, new SKRect(x, y, x + width, y + height));
        }

        float availableWidth = pageWidth - margin * 2;
        float availableHeight = pageHeight - margin * 2;
        float fit = Math.Min(availableWidth / imageWidth, availableHeight / imageHeight);
        float drawWidth = imageWidth * fit;
        float drawHeight = imageHeight * fit;
        float left = (pageWidth - drawWidth) / 2f;
        float top = (pageHeight - drawHeight) / 2f;
        return (pageWidth, pageHeight, new SKRect(left, top, left + drawWidth, top + drawHeight));
    }

    private static string ExtensionFor(ExportFormat format) => format == ExportFormat.Jpg ? "jpg" : "png";

    private static string MediaTypeFor(ExportFormat format) => format == ExportFormat.Jpg ? "image/jpeg" : "image/png";

    /// <summary>Makes a title safe to use as a file name on Windows.</summary>
    public static string SanitizeFileName(string? title)
    {
        string raw = string.IsNullOrWhiteSpace(title) ? "Folio Scan" : title.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            builder.Append(invalid.Contains(c) ? '-' : c);
        }

        string cleaned = System.Text.RegularExpressions.Regex.Replace(builder.ToString(), @"\s+", " ").Trim(' ', '.');
        if (cleaned.Length > 80)
        {
            cleaned = cleaned[..80].TrimEnd(' ', '.');
        }

        return string.IsNullOrWhiteSpace(cleaned) ? "Folio Scan" : cleaned;
    }
}
