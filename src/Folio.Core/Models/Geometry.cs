namespace Folio.Core.Models;

/// <summary>A point in page space. Coordinates are always 0..1 relative to the rendered page.</summary>
public sealed class NormalizedPoint
{
    public double X { get; set; }
    public double Y { get; set; }

    public NormalizedPoint() { }

    public NormalizedPoint(double x, double y)
    {
        X = x;
        Y = y;
    }
}

/// <summary>A crop rectangle in 0..1 page space, applied after rotation.</summary>
public sealed class CropRect
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 1;
    public double Height { get; set; } = 1;

    public CropRect() { }

    public CropRect(double x, double y, double width, double height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public bool IsFullFrame => X <= 0.0005 && Y <= 0.0005 && Width >= 0.999 && Height >= 0.999;

    public CropRect Clone() => new(X, Y, Width, Height);

    public CropRect Normalized()
    {
        double w = Math.Clamp(Width, 0.02, 1);
        double h = Math.Clamp(Height, 0.02, 1);
        double x = Math.Clamp(X, 0, 1 - w);
        double y = Math.Clamp(Y, 0, 1 - h);
        return new CropRect(x, y, w, h);
    }
}

/// <summary>An ink or highlighter stroke. Width is a fraction of the page's shorter edge.</summary>
public sealed class Stroke
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public StrokeTool Tool { get; set; } = StrokeTool.Pen;
    public string Color { get; set; } = "#1B1814";
    public double Width { get; set; } = 0.0045;
    public List<NormalizedPoint> Points { get; set; } = new();

    public Stroke Clone() => new()
    {
        Id = Id,
        Tool = Tool,
        Color = Color,
        Width = Width,
        Points = Points.Select(p => new NormalizedPoint(p.X, p.Y)).ToList(),
    };
}
