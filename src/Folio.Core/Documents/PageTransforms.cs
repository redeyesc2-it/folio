using Folio.Core.Models;

namespace Folio.Core.Documents;

/// <summary>Small, testable geometry operations on non-destructive page edits.</summary>
public static class PageTransforms
{
    /// <summary>Rotates the rendered page 90° clockwise, carrying crop and markup along with it.</summary>
    public static void RotateClockwise(PageDocument page)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Rotation = (page.NormalizedRotation + 90) % 360;

        if (page.Crop is not null)
        {
            var c = page.Crop;
            page.Crop = new CropRect(1 - (c.Y + c.Height), c.X, c.Height, c.Width).Normalized();
        }

        foreach (var point in page.Strokes.SelectMany(s => s.Points))
        {
            (point.X, point.Y) = (1 - point.Y, point.X);
        }
    }

    /// <summary>Rotates the rendered page 90° counter-clockwise, carrying crop and markup along with it.</summary>
    public static void RotateCounterClockwise(PageDocument page)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Rotation = (page.NormalizedRotation + 270) % 360;

        if (page.Crop is not null)
        {
            var c = page.Crop;
            page.Crop = new CropRect(c.Y, 1 - (c.X + c.Width), c.Height, c.Width).Normalized();
        }

        foreach (var point in page.Strokes.SelectMany(s => s.Points))
        {
            (point.X, point.Y) = (point.Y, 1 - point.X);
        }
    }

    public static void ApplyCrop(PageDocument page, CropRect? crop)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Crop = crop is null ? null : crop.Normalized();
    }

    public static void ResetEdits(PageDocument page)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Rotation = 0;
        page.Crop = null;
        page.Filter = PageFilter.Original;
        page.Strokes.Clear();
    }
}
