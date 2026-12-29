using System.Reflection;
using System.Runtime.InteropServices;
using Folio.Core.Imaging;

namespace Folio.Core.Scanning;

/// <summary>
/// Drives WIA-compatible scanners through Windows' built-in WIA automation objects.
/// Every call runs on its own STA thread, which is what WIA expects.
/// </summary>
/// <remarks>
/// Scanners from different brands (Canon, Epson, HP, Brother, Fujitsu, Xerox, ...) all ship WIA
/// drivers, but they differ in which properties they expose, which resolutions they accept and
/// which image formats they can transfer. Settings are therefore negotiated defensively by name
/// and by WIA property ID, verified by reading them back, and the transfer falls back through
/// several formats before giving up.
/// </remarks>
public sealed class WiaScannerService : IScannerService
{
    // WIA image format GUIDs (WiaDef.h). Transfer treats the value as a preference, not a promise.
    private const string PngFormatId = "{B96B3CAF-0728-11D3-9D7B-0000F81EF32E}";
    private const string JpegFormatId = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
    private const string BmpFormatId = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";

    // Lossless PNG first, then JPEG (the most widely supported transfer format), then BMP.
    private static readonly string[] TransferFormats = { PngFormatId, JpegFormatId, BmpFormatId };

    // Common scanner resolutions used when the requested DPI is rejected by the driver.
    private static readonly int[] CommonDpis = { 75, 100, 150, 200, 240, 300, 400, 600, 1200 };

    // WIA property IDs (WiaDef.h), used as a fallback when a driver does not resolve a property by name.
    private const int IdHorizontalBedSize = 3074;
    private const int IdVerticalBedSize = 3075;
    private const int IdHorizontalSheetFeedSize = 3076;
    private const int IdVerticalSheetFeedSize = 3077;
    private const int IdDocumentHandlingCapabilities = 3086;
    private const int IdDocumentHandlingSelect = 3088;
    private const int IdPages = 3096;
    private const int IdDataType = 4103;
    private const int IdCurrentIntent = 6146;
    private const int IdXResolution = 6147;
    private const int IdYResolution = 6148;
    private const int IdXExtent = 6151;
    private const int IdYExtent = 6152;

    private const int MaxScanAttempts = 3;

    public Task<IReadOnlyList<ScannerDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        return RunStaAsync<IReadOnlyList<ScannerDevice>>(EnumerateDevices, cancellationToken)
            .WaitAsync(cancellationToken);
    }

    public Task<ScanResult> ScanAsync(string deviceId, ScanSettings settings, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new ArgumentException("A scanner must be selected first.", nameof(deviceId));
        }

        ArgumentNullException.ThrowIfNull(settings);

        return RunStaAsync(() => ScanCore(deviceId, settings), cancellationToken)
            .WaitAsync(cancellationToken);
    }

    // ───────────────────────────── Device discovery ─────────────────────────────

    private static IReadOnlyList<ScannerDevice> EnumerateDevices()
    {
        var devices = new List<ScannerDevice>();
        dynamic? manager = null;
        try
        {
            manager = CreateDeviceManager();
            int count = Convert.ToInt32(manager!.DeviceInfos.Count);
            for (int i = 1; i <= count; i++)
            {
                dynamic info = manager.DeviceInfos.Item(i);
                try
                {
                    string id = Convert.ToString(info.DeviceID) ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    // WIA also lists cameras and video capture devices; those are not scanners.
                    int type = 0;
                    try
                    {
                        type = Convert.ToInt32(info.Type);
                    }
                    catch
                    {
                        // Unspecified device types are kept so that unusual scanner drivers still show up.
                    }

                    if (type is 2 or 3)
                    {
                        continue;
                    }

                    string name = ReadDeviceName(info);

                    int caps = 0;
                    try
                    {
                        caps = TryGetInt((object)info.Properties, "Document Handling Capabilities", IdDocumentHandlingCapabilities) ?? 0;
                    }
                    catch
                    {
                        // An unknown capability mask falls back to flatbed-only below.
                    }

                    bool hasFeeder = (caps & 1) != 0;
                    bool hasFlatbed = (caps & 2) != 0 || !hasFeeder;
                    devices.Add(new ScannerDevice(id, name, hasFlatbed, hasFeeder));
                }
                finally
                {
                    Release((object)info);
                }
            }
        }
        catch (ScannerException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ScannerErrorKind kind = ClassifyException(ex);
            if (kind is ScannerErrorKind.Unknown or ScannerErrorKind.General)
            {
                kind = ScannerErrorKind.WiaUnavailable;
            }

            throw new ScannerException(
                kind,
                "Windows could not list the installed scanners. Check that the Windows Image Acquisition service is running, then refresh.",
                ex);
        }
        finally
        {
            Release((object?)manager);
        }

        return devices;
    }

    private static string ReadDeviceName(dynamic info)
    {
        try
        {
            string? fromProperty = Convert.ToString(((dynamic)info.Properties).Item("Name").Value);
            if (!string.IsNullOrWhiteSpace(fromProperty))
            {
                return fromProperty.Trim();
            }
        }
        catch
        {
            // Some drivers omit the property; fall through to the DeviceInfo members.
        }

        try
        {
            string? fromInfo = Convert.ToString(info.Name);
            if (!string.IsNullOrWhiteSpace(fromInfo))
            {
                return fromInfo.Trim();
            }
        }
        catch
        {
            // Keep the generic fallback below.
        }

        return "Scanner";
    }

    // ───────────────────────────── Scanning ─────────────────────────────

    private static ScanResult ScanCore(string deviceId, ScanSettings settings)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return ScanOnce(deviceId, settings);
            }
            catch (ScannerException ex) when (attempt < MaxScanAttempts && IsTransient(ex.Kind))
            {
                // Inkjet and laser multifunction devices often report BUSY or WARMING_UP for the
                // first few seconds after waking; wait briefly and try again.
                Thread.Sleep(ex.Kind == ScannerErrorKind.ConnectFailed ? 1200 : 1500 * attempt);
            }
        }
    }

    private static bool IsTransient(ScannerErrorKind kind) =>
        kind is ScannerErrorKind.Busy or ScannerErrorKind.WarmingUp or ScannerErrorKind.ConnectFailed;

    private static ScanResult ScanOnce(string deviceId, ScanSettings settings)
    {
        dynamic? manager = null;
        dynamic? info = null;
        dynamic? device = null;
        dynamic? item = null;
        object? image = null;
        string? temporaryFile = null;

        try
        {
            manager = CreateDeviceManager();
            info = FindDeviceInfo(manager, deviceId);
            if (info is null)
            {
                throw new ScannerException(ScannerErrorKind.DeviceNotFound, DescribeFailure(ScannerErrorKind.DeviceNotFound));
            }

            int caps = TryGetInt((object)info.Properties, "Document Handling Capabilities", IdDocumentHandlingCapabilities) ?? 0;
            bool hasFeeder = (caps & 1) != 0;
            bool hasFlatbed = (caps & 2) != 0 || !hasFeeder;
            bool useFeeder = settings.Source == ScanPaperSource.Feeder
                || (settings.Source == ScanPaperSource.Auto && !hasFlatbed && hasFeeder);
            if (useFeeder && !hasFeeder)
            {
                throw new ScannerException(ScannerErrorKind.FeederUnavailable, DescribeFailure(ScannerErrorKind.FeederUnavailable));
            }

            if (!useFeeder && !hasFlatbed)
            {
                throw new ScannerException(ScannerErrorKind.FlatbedUnavailable, DescribeFailure(ScannerErrorKind.FlatbedUnavailable));
            }

            try
            {
                device = info.Connect();
            }
            catch (Exception ex) when (ex is not ScannerException)
            {
                ScannerErrorKind kind = ClassifyException(ex);
                if (kind == ScannerErrorKind.Unknown)
                {
                    kind = ScannerErrorKind.ConnectFailed;
                }

                throw new ScannerException(kind, DescribeFailure(kind), ex);
            }

            if (device is null)
            {
                throw new ScannerException(ScannerErrorKind.ConnectFailed, DescribeFailure(ScannerErrorKind.ConnectFailed));
            }

            // Select the paper source on the device, then configure its single scan item.
            object deviceProps = (object)device.Properties;
            if (useFeeder)
            {
                // Some ADF drivers refuse to scan unless the feeder is selected explicitly.
                if (!TrySetProperty(deviceProps, "Document Handling Select", IdDocumentHandlingSelect, 1))
                {
                    throw new ScannerException(ScannerErrorKind.FeederUnavailable, DescribeFailure(ScannerErrorKind.FeederUnavailable));
                }

                // One page per click: the folio editor owns paging and ordering.
                TrySetProperty(deviceProps, "Pages", IdPages, 1);
            }
            else
            {
                // Many flatbed drivers own this value or reject it; their default is already flatbed.
                TrySetProperty(deviceProps, "Document Handling Select", IdDocumentHandlingSelect, 2);
            }

            int itemCount = 0;
            try
            {
                itemCount = Convert.ToInt32(device.Items.Count);
            }
            catch
            {
                // Treated as "no item" below.
            }

            if (itemCount < 1)
            {
                throw new ScannerException(ScannerErrorKind.NoScanItem, DescribeFailure(ScannerErrorKind.NoScanItem));
            }

            try
            {
                item = device.Items.Item(1);
            }
            catch (Exception ex)
            {
                throw new ScannerException(ScannerErrorKind.NoScanItem, DescribeFailure(ScannerErrorKind.NoScanItem), ex);
            }

            if (item is null)
            {
                throw new ScannerException(ScannerErrorKind.NoScanItem, DescribeFailure(ScannerErrorKind.NoScanItem));
            }

            // Negotiate settings in the order drivers expect: image type, resolution, then page size.
            object itemProps = (object)item.Properties;
            ApplyColorMode(itemProps, settings.ColorMode);
            int actualDpi = ApplyResolution(itemProps, settings.Dpi);
            TrySetExtents(deviceProps, itemProps, useFeeder, actualDpi);

            image = TransferImage((object)item);
            if (image is null)
            {
                throw new ScannerException(ScannerErrorKind.NoImage, DescribeFailure(ScannerErrorKind.NoImage));
            }

            temporaryFile = Path.Combine(Path.GetTempPath(), $"folio-wia-{Guid.NewGuid():N}.img");
            try
            {
                ((dynamic)image).SaveFile(temporaryFile);
            }
            catch (Exception ex)
            {
                throw new ScannerException(ScannerErrorKind.TransferFailed, DescribeFailure(ScannerErrorKind.TransferFailed), ex);
            }

            if (!File.Exists(temporaryFile))
            {
                throw new ScannerException(ScannerErrorKind.NoImage, DescribeFailure(ScannerErrorKind.NoImage));
            }

            byte[] bytes = File.ReadAllBytes(temporaryFile);
            if (bytes.Length == 0)
            {
                throw new ScannerException(ScannerErrorKind.NoImage, DescribeFailure(ScannerErrorKind.NoImage));
            }

            var (width, height) = ImageLoader.Probe(bytes);
            return new ScanResult(bytes, width, height, actualDpi);
        }
        catch (ScannerException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ScannerErrorKind kind = ClassifyException(ex);
            if (kind == ScannerErrorKind.Unknown)
            {
                kind = ScannerErrorKind.General;
            }

            throw new ScannerException(kind, DescribeFailure(kind), ex);
        }
        finally
        {
            if (temporaryFile is not null)
            {
                try
                {
                    File.Delete(temporaryFile);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }

            Release(image);
            Release((object?)item);
            Release((object?)device);
            Release((object?)info);
            Release((object?)manager);
        }
    }

    private static dynamic? FindDeviceInfo(dynamic manager, string deviceId)
    {
        int count = Convert.ToInt32(manager.DeviceInfos.Count);
        for (int i = 1; i <= count; i++)
        {
            dynamic candidate = manager.DeviceInfos.Item(i);
            string id;
            try
            {
                id = Convert.ToString(candidate.DeviceID) ?? string.Empty;
            }
            catch
            {
                id = string.Empty;
            }

            if (string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }

            Release((object)candidate);
        }

        return null;
    }

    // ───────────────────────────── Settings negotiation ─────────────────────────────

    /// <summary>
    /// Asks for the requested colour mode through the WIA intent, then through the data type, and
    /// keeps whichever value the driver actually accepted.
    /// </summary>
    private static void ApplyColorMode(object itemProps, ScanColorMode mode)
    {
        int intent = mode == ScanColorMode.Grayscale ? 2 : 1; // WIA_INTENT_IMAGE_TYPE_GRAYSCALE / COLOR
        int dataType = mode == ScanColorMode.Grayscale ? 2 : 3; // WIA_DATA_GRAYSCALE / WIA_DATA_COLOR

        if (TrySetProperty(itemProps, "Current Intent", IdCurrentIntent, intent))
        {
            int? readBack = TryGetInt(itemProps, "Current Intent", IdCurrentIntent);
            if (readBack is null || (readBack.Value & 0xF) == intent)
            {
                return;
            }
        }

        // Some drivers only expose the image type through Data Type.
        if (TrySetProperty(itemProps, "Data Type", IdDataType, dataType))
        {
            int? readBack = TryGetInt(itemProps, "Data Type", IdDataType);
            if (readBack is null || readBack.Value == dataType)
            {
                return;
            }
        }

        // Last attempt: setting Data Type can reset the intent on a few drivers.
        TrySetProperty(itemProps, "Current Intent", IdCurrentIntent, intent);
    }

    /// <summary>
    /// Sets horizontal and vertical resolution together and returns the resolution the scanner
    /// actually applied. If the requested value is rejected, common scanner resolutions are tried
    /// from nearest to farthest. A driver that hides the property is trusted to have applied it.
    /// </summary>
    private static int ApplyResolution(object itemProps, int requested)
    {
        int? baseline = TryGetInt(itemProps, "Horizontal Resolution", IdXResolution)
            ?? TryGetInt(itemProps, "Vertical Resolution", IdYResolution);

        foreach (int dpi in BuildResolutionCandidates(requested))
        {
            bool wroteX = TrySetProperty(itemProps, "Horizontal Resolution", IdXResolution, dpi);
            bool wroteY = TrySetProperty(itemProps, "Vertical Resolution", IdYResolution, dpi);
            int? readX = TryGetInt(itemProps, "Horizontal Resolution", IdXResolution);
            int? readY = TryGetInt(itemProps, "Vertical Resolution", IdYResolution);

            bool xOk = readX is null ? wroteX : readX.Value == dpi;
            bool yOk = readY is null ? wroteY : readY.Value == dpi;
            if (!xOk || !yOk)
            {
                continue;
            }

            // A handful of drivers accept different values per axis; make both match when we can.
            if (readX is not null && readY is not null && readX.Value != readY.Value)
            {
                TrySetProperty(itemProps, "Vertical Resolution", IdYResolution, readX.Value);
                int? fixedY = TryGetInt(itemProps, "Vertical Resolution", IdYResolution);
                if (fixedY is not null && fixedY.Value != readX.Value)
                {
                    continue;
                }

                return readX.Value;
            }

            return dpi;
        }

        int? actual = TryGetInt(itemProps, "Horizontal Resolution", IdXResolution) ?? baseline;
        return actual is > 0 ? actual.Value : requested;
    }

    /// <summary>Requested resolution first, then common scanner resolutions ordered by distance.</summary>
    public static int[] BuildResolutionCandidates(int requested)
    {
        requested = Math.Clamp(requested, 50, 2400);
        var candidates = new List<int> { requested };
        foreach (int dpi in CommonDpis.OrderBy(d => Math.Abs(d - requested)).ThenByDescending(d => d))
        {
            if (dpi != requested)
            {
                candidates.Add(dpi);
            }
        }

        return candidates.ToArray();
    }

    private static void TrySetExtents(object deviceProps, object itemProps, bool useFeeder, int dpi)
    {
        // WIA stores bed/feeder sizes in thousandths of an inch. Prefer the active source's size,
        // fall back to the other source, then to Letter/A4-ish defaults.
        int widthLimit = useFeeder
            ? ReadSize(deviceProps, "Horizontal Sheet Feed Size", IdHorizontalSheetFeedSize, "Horizontal Bed Size", IdHorizontalBedSize, 8500)
            : ReadSize(deviceProps, "Horizontal Bed Size", IdHorizontalBedSize, "Horizontal Sheet Feed Size", IdHorizontalSheetFeedSize, 8500);
        int heightLimit = useFeeder
            ? ReadSize(deviceProps, "Vertical Sheet Feed Size", IdVerticalSheetFeedSize, "Vertical Bed Size", IdVerticalBedSize, 11000)
            : ReadSize(deviceProps, "Vertical Bed Size", IdVerticalBedSize, "Vertical Sheet Feed Size", IdVerticalSheetFeedSize, 11000);

        int targetWidth = Math.Max(1, (int)Math.Floor(dpi * (widthLimit / 1000.0)));
        int targetHeight = Math.Max(1, (int)Math.Floor(dpi * (heightLimit / 1000.0)));

        int? oldWidth = TryGetInt(itemProps, "Horizontal Extent", IdXExtent);
        int? oldHeight = TryGetInt(itemProps, "Vertical Extent", IdYExtent);

        if (!TrySetProperty(itemProps, "Horizontal Extent", IdXExtent, targetWidth) && oldWidth is > 0)
        {
            // If the driver rejects an explicit size, restore its own aspect instead of leaving a distorted one.
            TrySetProperty(itemProps, "Horizontal Extent", IdXExtent, oldWidth.Value);
        }

        if (!TrySetProperty(itemProps, "Vertical Extent", IdYExtent, targetHeight) && oldHeight is > 0)
        {
            TrySetProperty(itemProps, "Vertical Extent", IdYExtent, oldHeight.Value);
        }
    }

    private static int ReadSize(object deviceProps, string name, int id, string fallbackName, int fallbackId, int fallback)
    {
        int value = TryGetInt(deviceProps, name, id) ?? 0;
        if (value <= 0)
        {
            value = TryGetInt(deviceProps, fallbackName, fallbackId) ?? 0;
        }

        return value > 0 ? value : fallback;
    }

    // ───────────────────────────── Transfer ─────────────────────────────

    private static object? TransferImage(object item)
    {
        var dynamicItem = (dynamic)item;
        Exception? lastError = null;

        foreach (string formatId in TransferFormats)
        {
            try
            {
                object? result = dynamicItem.Transfer(formatId);
                if (result is not null)
                {
                    return result;
                }

                lastError = null;
            }
            catch (Exception ex)
            {
                lastError = ex;
                ScannerErrorKind kind = ClassifyException(ex);
                if (!IsFormatRecoverable(kind))
                {
                    // Paper out, jammed, offline, locked, ... : trying another format cannot help.
                    throw new ScannerException(kind, DescribeFailure(kind), ex);
                }
            }
        }

        if (lastError is not null)
        {
            ScannerErrorKind kind = ClassifyException(lastError);
            if (kind == ScannerErrorKind.Unknown)
            {
                kind = ScannerErrorKind.TransferFailed;
            }

            throw new ScannerException(kind, DescribeFailure(kind), lastError);
        }

        return null;
    }

    private static bool IsFormatRecoverable(ScannerErrorKind kind) =>
        kind is ScannerErrorKind.Unknown
            or ScannerErrorKind.General
            or ScannerErrorKind.InvalidSettings
            or ScannerErrorKind.DriverError;

    // ───────────────────────────── Error classification ─────────────────────────────

    /// <summary>Maps a WIA or Windows HRESULT to a scanner failure category.</summary>
    public static ScannerErrorKind ClassifyHResult(int hresult)
    {
        switch (hresult)
        {
            // WIA errors: 0x80210000 | code (FACILITY_WIA = 33), from WiaDef.h.
            case unchecked((int)0x80210001): return ScannerErrorKind.General;
            case unchecked((int)0x80210002): return ScannerErrorKind.PaperJam;
            case unchecked((int)0x80210003): return ScannerErrorKind.PaperEmpty;
            case unchecked((int)0x80210004): return ScannerErrorKind.PaperProblem;
            case unchecked((int)0x80210005): return ScannerErrorKind.Offline;
            case unchecked((int)0x80210006): return ScannerErrorKind.Busy;
            case unchecked((int)0x80210007): return ScannerErrorKind.WarmingUp;
            case unchecked((int)0x80210008): return ScannerErrorKind.UserIntervention;
            case unchecked((int)0x80210009): return ScannerErrorKind.DeviceNotFound;
            case unchecked((int)0x8021000A): return ScannerErrorKind.Communication;
            case unchecked((int)0x8021000B): return ScannerErrorKind.InvalidSettings;
            case unchecked((int)0x8021000C): return ScannerErrorKind.InvalidSettings;
            case unchecked((int)0x8021000D): return ScannerErrorKind.DeviceLocked;
            case unchecked((int)0x8021000E): return ScannerErrorKind.DriverError;
            case unchecked((int)0x8021000F): return ScannerErrorKind.DriverError;
            case unchecked((int)0x80210010): return ScannerErrorKind.CoverOpen;
            case unchecked((int)0x80210011): return ScannerErrorKind.LampOff;
            case unchecked((int)0x80210012): return ScannerErrorKind.NoImage; // WIA_ERROR_DESTINATION
            case unchecked((int)0x80210013): return ScannerErrorKind.Communication; // network reservation failed
            case unchecked((int)0x80210014): return ScannerErrorKind.MultiFeed;

            // Common Windows HRESULTs surfaced by WIA drivers.
            case unchecked((int)0x80040154): return ScannerErrorKind.WiaUnavailable; // REGDB_E_CLASSNOTREG
            case unchecked((int)0x80070005): return ScannerErrorKind.DeviceLocked; // E_ACCESSDENIED
            case unchecked((int)0x800700AA): return ScannerErrorKind.Busy; // ERROR_BUSY
            case unchecked((int)0x80070015): return ScannerErrorKind.Offline; // ERROR_NOT_READY
            case unchecked((int)0x8007048F): return ScannerErrorKind.Offline; // ERROR_DEVICE_NOT_CONNECTED
            case unchecked((int)0x8007001F): return ScannerErrorKind.Communication; // ERROR_GEN_FAILURE
            case unchecked((int)0x80070002): return ScannerErrorKind.DeviceNotFound; // ERROR_FILE_NOT_FOUND
            case unchecked((int)0x80070490): return ScannerErrorKind.DeviceNotFound; // ERROR_NOT_FOUND
            default: return ScannerErrorKind.Unknown;
        }
    }

    /// <summary>Extracts the scanner failure category from a WIA/COM exception chain.</summary>
    public static ScannerErrorKind ClassifyException(Exception? exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is ScannerException scanner)
            {
                return scanner.Kind;
            }

            if (current is COMException com)
            {
                ScannerErrorKind kind = ClassifyHResult(com.HResult);
                if (kind != ScannerErrorKind.Unknown)
                {
                    return kind;
                }
            }

            current = current.InnerException;
        }

        return ScannerErrorKind.Unknown;
    }

    /// <summary>English fallback message used by the core library; the app localises via the exception kind.</summary>
    internal static string DescribeFailure(ScannerErrorKind kind) => kind switch
    {
        ScannerErrorKind.PaperJam => "Paper is jammed in the scanner. Clear the feeder or flatbed, then try again.",
        ScannerErrorKind.PaperEmpty => "No paper was detected in the document feeder. Load the pages and try again.",
        ScannerErrorKind.PaperProblem => "There is a problem with the paper in the scanner. Check the feeder or flatbed, then try again.",
        ScannerErrorKind.MultiFeed => "More than one sheet was pulled through at once. Fan the pages, reload the feeder and try again.",
        ScannerErrorKind.Offline => "The scanner is offline. Check that it is switched on and connected to the same network or USB port, then try again.",
        ScannerErrorKind.Busy => "The scanner is busy. Wait a moment for it to finish, then try again.",
        ScannerErrorKind.WarmingUp => "The scanner is still warming up. Wait a few seconds, then try again.",
        ScannerErrorKind.UserIntervention => "The scanner needs attention on its panel or lid before it can continue.",
        ScannerErrorKind.DeviceLocked => "Another program is using the scanner. Close it, then try again.",
        ScannerErrorKind.CoverOpen => "The scanner lid or cover is open. Close it, then try again.",
        ScannerErrorKind.LampOff => "The scanner lamp is off or the scanner is in sleep mode. Wake it up, then try again.",
        ScannerErrorKind.Communication => "Windows lost contact with the scanner. Check the cable or network connection, then try again.",
        ScannerErrorKind.DriverError => "The scanner driver reported an error. Check that the scanner is switched on and not busy, then try again.",
        ScannerErrorKind.InvalidSettings => "The scanner rejected these scan settings. Try another resolution or colour mode.",
        ScannerErrorKind.WiaUnavailable => "The Windows Image Acquisition (WIA) service is not available on this PC. Install the scanner's Windows driver and try again.",
        ScannerErrorKind.DeviceNotFound => "That scanner is no longer connected. Refresh the device list and try again.",
        ScannerErrorKind.ConnectFailed => "Windows found the scanner but could not connect to it. Check that it is powered on and awake.",
        ScannerErrorKind.FeederUnavailable => "The document feeder is not available on this scanner or did not accept the setting. Check that paper is loaded, or choose Flatbed and try again.",
        ScannerErrorKind.FlatbedUnavailable => "This scanner only has a document feeder. Choose Feeder and try again.",
        ScannerErrorKind.NoScanItem => "The scanner did not expose a scanning item. Its driver may need to be reinstalled.",
        ScannerErrorKind.NoImage => "The scanner did not return a page. Make sure it is switched on, awake and connected. If you are using the feeder, check that paper is loaded.",
        ScannerErrorKind.TransferFailed => "Windows could not hand the scanned image to Folio. Please try again.",
        _ => "Windows could not talk to the scanner. Check that it is powered on, connected to the same network or USB port, and not busy, then try again.",
    };

    // ───────────────────────────── WIA helpers ─────────────────────────────

    private static dynamic CreateDeviceManager()
    {
        Type? type = Type.GetTypeFromProgID("WIA.DeviceManager");
        if (type is null)
        {
            throw new ScannerException(ScannerErrorKind.WiaUnavailable, DescribeFailure(ScannerErrorKind.WiaUnavailable));
        }

        try
        {
            return Activator.CreateInstance(type)
                ?? throw new ScannerException(ScannerErrorKind.WiaUnavailable, "The Windows Image Acquisition (WIA) service could not be started.");
        }
        catch (ScannerException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ScannerException(
                ScannerErrorKind.WiaUnavailable,
                "The Windows Image Acquisition (WIA) service could not be started. Install the scanner's Windows driver and try again.",
                ex);
        }
    }

    private static bool TrySetProperty(object properties, string name, int id, object value)
    {
        var dynamicProperties = (dynamic)properties;
        try
        {
            dynamicProperties.Item(name).Value = value;
            return true;
        }
        catch
        {
            // Fall back to the numeric WIA property ID below.
        }

        try
        {
            dynamicProperties.Item(id).Value = value;
            return true;
        }
        catch
        {
            // Leave properties the driver does not support at their negotiated defaults.
            return false;
        }
    }

    private static bool TryGetPropertyValue(object properties, string name, int id, out object? value)
    {
        var dynamicProperties = (dynamic)properties;
        try
        {
            value = dynamicProperties.Item(name).Value;
            return true;
        }
        catch
        {
            // Fall back to the numeric WIA property ID below.
        }

        try
        {
            value = dynamicProperties.Item(id).Value;
            return true;
        }
        catch
        {
            value = null;
            return false;
        }
    }

    private static int? TryGetInt(object properties, string name, int id)
    {
        if (!TryGetPropertyValue(properties, name, id, out object? value) || value is null)
        {
            return null;
        }

        try
        {
            return Convert.ToInt32(value);
        }
        catch
        {
            return null;
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
        catch
        {
            // Releasing a COM wrapper is best-effort.
        }
    }

    private static Task<T> RunStaAsync<T>(Func<T> action, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    completion.TrySetCanceled(cancellationToken);
                    return;
                }

                completion.TrySetResult(action());
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Folio WIA",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
