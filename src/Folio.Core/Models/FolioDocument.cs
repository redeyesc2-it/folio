namespace Folio.Core.Models;

/// <summary>A saved folio: an ordered set of pages that belongs to one title.</summary>
public sealed class FolioDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "Untitled scan";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PageDocument> Pages { get; set; } = new();
}

/// <summary>Lightweight description of a saved folio, used by the library and sidebar.</summary>
public sealed record DocumentSummary(string Id, string Title, int PageCount, DateTime UpdatedAt);
