using System.Text.Json.Serialization;

namespace Folio.Core.Models;

/// <summary>
/// A non-destructive description of one scanned page. The original bitmap stays untouched on disk;
/// rotation, crop, finish and markup are re-applied whenever the page is rendered.
/// </summary>
public sealed class PageDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>Path relative to the owning document folder, for example <c>pages/ab12cd34ef.jpg</c>.</summary>
    public string SourceFile { get; set; } = string.Empty;

    /// <summary>Pixel size of the oriented source image.</summary>
    public int OriginalWidth { get; set; }
    public int OriginalHeight { get; set; }

    /// <summary>Physical resolution of the source; used to size "match scan" PDF pages.</summary>
    public int SourceDpi { get; set; } = 150;

    /// <summary>Clockwise rotation in degrees: 0, 90, 180 or 270.</summary>
    public int Rotation { get; set; }

    public CropRect? Crop { get; set; }
    public PageFilter Filter { get; set; } = PageFilter.Original;
    public List<Stroke> Strokes { get; set; } = new();
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public bool HasCrop => Crop is not null && !Crop.IsFullFrame;

    [JsonIgnore]
    public bool HasMarkup => Strokes.Count > 0;

    [JsonIgnore]
    public bool IsEdited => Rotation != 0 || HasCrop || Filter != PageFilter.Original || Strokes.Count > 0;

    /// <summary>Pixel size of the page after rotation and crop have been applied.</summary>
    public (int Width, int Height) GetOutputPixelSize()
    {
        double w = OriginalWidth;
        double h = OriginalHeight;
        if (NormalizedRotation is 90 or 270)
        {
            (w, h) = (h, w);
        }

        if (Crop is not null)
        {
            w *= Math.Clamp(Crop.Width, 0.02, 1);
            h *= Math.Clamp(Crop.Height, 0.02, 1);
        }

        return (Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));
    }

    [JsonIgnore]
    public int NormalizedRotation => ((Rotation % 360) + 360) % 360;

    [JsonIgnore]
    public double OutputAspectRatio
    {
        get
        {
            var (w, h) = GetOutputPixelSize();
            return (double)w / h;
        }
    }

    /// <summary>Short label used on filmstrip cards and library covers.</summary>
    public string BadgeLabel()
    {
        string label = Filter switch
        {
            PageFilter.Clean => "Clean",
            PageFilter.Gray => "Gray",
            PageFilter.Ink => "Ink",
            _ => string.Empty,
        };

        if (string.IsNullOrEmpty(label))
        {
            if (HasCrop)
            {
                label = "Crop";
            }
            else if (NormalizedRotation != 0)
            {
                label = "Turned";
            }
            else
            {
                label = "Original";
            }
        }

        if (HasMarkup)
        {
            label += " · marked";
        }

        return label;
    }
}
