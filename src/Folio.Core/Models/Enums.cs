namespace Folio.Core.Models;

/// <summary>Finishing treatment applied to a scanned page.</summary>
public enum PageFilter
{
    Original = 0,
    Clean = 1,
    Gray = 2,
    Ink = 3,
}

public enum StrokeTool
{
    Pen = 0,
    Highlighter = 1,
}

public enum ExportFormat
{
    Pdf = 0,
    Png = 1,
    Jpg = 2,
}

public enum ExportFidelity
{
    High = 0,
    Balanced = 1,
    Compact = 2,
}
