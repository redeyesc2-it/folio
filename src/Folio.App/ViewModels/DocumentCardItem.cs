using Microsoft.UI.Xaml.Media.Imaging;

namespace Folio.App.ViewModels;

/// <summary>A document shown in the library grid or the Studio's recent strip.</summary>
public sealed class DocumentCardItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string MetaText { get; init; }
    public string PageCountText { get; init; } = string.Empty;
    public string UpdatedText { get; init; } = string.Empty;
    public string CoverLabel { get; init; } = string.Empty;
    public BitmapImage? Thumbnail { get; init; }
    public bool HasThumbnail => Thumbnail is not null;
}
