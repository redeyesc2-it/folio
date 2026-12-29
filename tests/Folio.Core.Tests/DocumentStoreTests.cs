using Folio.Core.Documents;
using Folio.Core.Models;
using Xunit;

namespace Folio.Core.Tests;

public sealed class DocumentStoreTests
{
    [Fact]
    public void AddPage_save_load_round_trips_and_keeps_original_bytes()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Quarterly report");
        byte[] source = TestImages.CreateSheet();

        var page = store.AddPage(document, source, sourceDpi: 300);
        store.Save(document);

        var loaded = store.Load(document.Id);

        Assert.NotNull(loaded);
        Assert.Equal("Quarterly report", loaded!.Title);
        Assert.Single(loaded.Pages);
        Assert.Equal(500, loaded.Pages[0].OriginalWidth);
        Assert.Equal(300, loaded.Pages[0].OriginalHeight);
        Assert.Equal(300, loaded.Pages[0].SourceDpi);
        Assert.Equal(PageFilter.Original, loaded.Pages[0].Filter);
        Assert.Equal(source, store.ReadPageSource(loaded, loaded.Pages[0]));
        Assert.Equal(source, store.ReadPageSource(document, page));
    }

    [Fact]
    public void CreateDocument_uses_dated_default_title_and_starts_empty()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);

        var document = store.CreateDocument();

        Assert.StartsWith("Scan — ", document.Title);
        Assert.Empty(document.Pages);
        Assert.Equal(10, document.Id.Length);
        Assert.True(Directory.Exists(Path.Combine(temp.Path, document.Id, "pages")));
    }

    [Fact]
    public void Edits_serialize_and_deserialize_with_enums_and_optional_crop()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Edits");
        var page = store.AddPage(document, TestImages.CreateSheet());
        page.Filter = PageFilter.Ink;
        page.Crop = new CropRect(0.1, 0.2, 0.7, 0.6);
        page.Strokes.Add(new Stroke
        {
            Tool = StrokeTool.Highlighter,
            Color = "#F1C45B",
            Width = 0.03,
            Points = { new NormalizedPoint(0.15, 0.3), new NormalizedPoint(0.85, 0.35) },
        });
        PageTransforms.RotateClockwise(page);
        store.Save(document);

        var loaded = store.Load(document.Id)!;
        var loadedPage = loaded.Pages[0];

        Assert.Equal(PageFilter.Ink, loadedPage.Filter);
        Assert.Equal(90, loadedPage.Rotation);
        Assert.NotNull(loadedPage.Crop);
        Assert.Single(loadedPage.Strokes);
        Assert.Equal(StrokeTool.Highlighter, loadedPage.Strokes[0].Tool);
        Assert.Equal(2, loadedPage.Strokes[0].Points.Count);
        Assert.True(loadedPage.IsEdited);
    }

    [Fact]
    public void ListSummaries_orders_newest_first_and_delete_removes_folder()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var first = store.CreateDocument("First");
        store.AddPage(first, TestImages.CreateSheet());
        store.Save(first);
        Thread.Sleep(15);
        var second = store.CreateDocument("Second");
        store.AddPage(second, TestImages.CreateSheet());
        store.AddPage(second, TestImages.CreateSheet());
        store.Save(second);

        var summaries = store.ListSummaries();

        Assert.Equal(2, summaries.Count);
        Assert.Equal("Second", summaries[0].Title);
        Assert.Equal(2, summaries[0].PageCount);

        store.Delete(second.Id);

        Assert.Null(store.Load(second.Id));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, second.Id)));
        Assert.Single(store.ListSummaries());
        Assert.Equal(first.Id, store.ListSummaries()[0].Id);
    }

    [Fact]
    public void Invalid_id_and_traversal_paths_are_rejected()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Safe");
        store.Save(document);

        Assert.Null(store.Load("../../outside"));
        Assert.Null(store.Load("not-an-id"));
        Assert.Throws<ArgumentException>(() => store.Delete("../outside"));
        Assert.Throws<InvalidDataException>(() => store.ResolvePagePath(document.Id, "../../outside.jpg"));
        Assert.Throws<InvalidDataException>(() => store.ResolvePagePath(document.Id, "pages/../../../outside.jpg"));
    }

    [Fact]
    public void AddPage_rejects_non_images_without_changing_the_document()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var document = store.CreateDocument("Rejects junk");

        Assert.Throws<InvalidDataException>(() => store.AddPage(document, [1, 2, 3, 4]));
        Assert.Empty(document.Pages);
    }

    [Fact]
    public void Corrupt_manifest_is_skipped_instead_of_crashing_the_library()
    {
        using var temp = new TempDirectory();
        var store = new DocumentStore(temp.Path);
        var good = store.CreateDocument("Good");
        store.Save(good);
        string brokenFolder = Path.Combine(temp.Path, "abcdef0123");
        Directory.CreateDirectory(brokenFolder);
        File.WriteAllText(Path.Combine(brokenFolder, "document.json"), "{ not valid json");

        var all = store.LoadAll();

        Assert.Single(all);
        Assert.Equal("Good", all[0].Title);
    }
}
