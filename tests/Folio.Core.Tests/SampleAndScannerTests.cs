using Folio.Core.Imaging;
using Folio.Core.Models;
using Folio.Core.Samples;
using Folio.Core.Scanning;
using Xunit;

namespace Folio.Core.Tests;

public sealed class SampleAndScannerTests
{
    [Fact]
    public void Sample_pages_are_three_valid_portrait_jpegs()
    {
        var pages = SampleDocumentFactory.CreatePages();

        Assert.Equal(3, pages.Count);
        Assert.Equal(new[] { "Invoice 0042", "Field notes", "Kiosk receipt" }, pages.Select(p => p.Name).ToArray());
        foreach (var page in pages)
        {
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, page.JpegBytes.Take(2).ToArray());
            Assert.True(page.JpegBytes.Length > 40_000, $"{page.Name} should contain real drawn detail, got {page.JpegBytes.Length} bytes.");
            Assert.Equal((SampleDocumentFactory.Width, SampleDocumentFactory.Height), ImageLoader.Probe(page.JpegBytes));
        }
    }

    [Fact]
    public void Sample_pages_render_through_every_finish()
    {
        var renderer = new PageRenderer();
        byte[] invoice = SampleDocumentFactory.CreatePages()[0].JpegBytes;

        foreach (var filter in Enum.GetValues<PageFilter>())
        {
            var page = new PageDocument { OriginalWidth = 1240, OriginalHeight = 1754, Filter = filter };
            using var preview = renderer.Render(invoice, page, maxEdge: 700);
            Assert.Equal(495, preview.Width);
            Assert.Equal(700, preview.Height);
        }
    }

    [Fact]
    public void Sample_pages_are_written_to_temp_for_visual_inspection()
    {
        string folder = Path.Combine(Path.GetTempPath(), "folio-samples");
        Directory.CreateDirectory(folder);
        foreach (var page in SampleDocumentFactory.CreatePages())
        {
            string file = Path.Combine(folder, page.Name.Replace(' ', '-').ToLowerInvariant() + ".jpg");
            File.WriteAllBytes(file, page.JpegBytes);
            Assert.True(File.Exists(file));
        }
    }

    [Fact]
    public async Task Scan_requires_a_selected_device()
    {
        var service = new WiaScannerService();
        await Assert.ThrowsAsync<ArgumentException>(() => service.ScanAsync("", new ScanSettings()));
    }

    [Fact]
    public async Task Scan_honours_an_already_cancelled_token()
    {
        var service = new WiaScannerService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ScanAsync("device", new ScanSettings(), cts.Token));
    }

    [Fact(Skip = "Requires a physical WIA scanner switched on and connected.")]
    public async Task Integration_scan_returns_a_decodable_jpeg()
    {
        var service = new WiaScannerService();
        var devices = await service.GetDevicesAsync();
        Assert.NotEmpty(devices);

        var result = await service.ScanAsync(devices[0].Id, new ScanSettings { Dpi = 150 });
        var (width, height) = ImageLoader.Probe(result.ImageBytes);
        Assert.True(width > 200 && height > 200);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, result.ImageBytes.Take(2).ToArray());
    }
}
