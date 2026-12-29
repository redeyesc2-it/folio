using Folio.Core.Models;

namespace Folio.Core.Documents;

public static class PageOrder
{
    /// <summary>Moves a page by <paramref name="offset"/> positions. Returns true when the order changed.</summary>
    public static bool Move(List<PageDocument> pages, PageDocument page, int offset)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(page);

        int from = pages.IndexOf(page);
        int to = from + offset;
        if (from < 0 || to < 0 || to >= pages.Count)
        {
            return false;
        }

        pages.RemoveAt(from);
        pages.Insert(to, page);
        return true;
    }
}
