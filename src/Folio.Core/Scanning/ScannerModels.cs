namespace Folio.Core.Scanning;

public enum ScanColorMode
{
    Color = 0,
    Grayscale = 1,
}

public enum ScanPaperSource
{
    Auto = 0,
    Flatbed = 1,
    Feeder = 2,
}

/// <summary>Categories of scanner failure, independent of the Windows Display Language.</summary>
public enum ScannerErrorKind
{
    Unknown = 0,
    General,
    WiaUnavailable,
    DeviceNotFound,
    ConnectFailed,
    FeederUnavailable,
    FlatbedUnavailable,
    NoScanItem,
    InvalidSettings,
    PaperJam,
    PaperEmpty,
    PaperProblem,
    MultiFeed,
    Offline,
    Busy,
    WarmingUp,
    UserIntervention,
    DeviceLocked,
    CoverOpen,
    LampOff,
    Communication,
    DriverError,
    NoImage,
    TransferFailed,
}

/// <summary>A WIA-compatible scanner discovered on this PC.</summary>
public sealed record ScannerDevice(string Id, string Name, bool HasFlatbed, bool HasFeeder)
{
    public bool HasChoiceOfSource => HasFlatbed && HasFeeder;

    public string SourceSummary
    {
        get
        {
            if (HasFlatbed && HasFeeder)
            {
                return "Flatbed + feeder";
            }

            return HasFeeder ? "Document feeder" : "Flatbed";
        }
    }
}

public sealed record ScanSettings
{
    public int Dpi { get; init; } = 300;
    public ScanColorMode ColorMode { get; init; } = ScanColorMode.Color;
    public ScanPaperSource Source { get; init; } = ScanPaperSource.Auto;
}

public sealed record ScanResult(byte[] ImageBytes, int Width, int Height, int Dpi);

public sealed class ScannerException : Exception
{
    public ScannerException(string message) : base(message) { }
    public ScannerException(string message, Exception innerException) : base(message, innerException) { }

    public ScannerException(ScannerErrorKind kind, string message) : base(message)
    {
        Kind = kind;
    }

    public ScannerException(ScannerErrorKind kind, string message, Exception innerException) : base(message, innerException)
    {
        Kind = kind;
    }

    public ScannerErrorKind Kind { get; } = ScannerErrorKind.Unknown;
}

public interface IScannerService
{
    Task<IReadOnlyList<ScannerDevice>> GetDevicesAsync(CancellationToken cancellationToken = default);
    Task<ScanResult> ScanAsync(string deviceId, ScanSettings settings, CancellationToken cancellationToken = default);
}
