using Folio.App.Helpers;
using Folio.App.ViewModels;
using Folio.Core.Scanning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Folio.App.Views;

public sealed partial class StudioView : UserControl
{
    private enum DeviceState
    {
        Loading,
        Unavailable,
        None,
        Ready,
    }

    private readonly IScannerService _scanner;
    private readonly List<ScannerDevice> _devices = new();
    private ScannerDevice? _selectedDevice;
    private CancellationTokenSource? _scanCts;
    private bool _suppressDeviceChange;
    private bool _isScanning;
    private bool _isCancelling;
    private bool _isLoadingDevices;
    private bool _loaded;
    private DeviceState _deviceState = DeviceState.Loading;

    // The error banner remembers how it was produced so it can be re-rendered in another language.
    private string? _errorKey;
    private object?[]? _errorArgs;
    private string? _errorRaw;
    private ScannerException? _errorScanner;

    private int _dpi = 300;
    private ScanColorMode _colorMode = ScanColorMode.Color;
    private ScanPaperSource _source = ScanPaperSource.Auto;

    public StudioView(IScannerService scanner)
    {
        _scanner = scanner;
        InitializeComponent();
        Loaded += StudioView_Loaded;
        Loc.LanguageChanged += RefreshTexts;
    }

    public event Func<byte[], int, Task>? PageScanned;
    public event Func<Task>? ImportRequested;
    public event Func<Task>? SampleRequested;
    public event Func<string, Task>? DocumentRequested;

    public void SetRecents(IReadOnlyList<DocumentCardItem> documents)
    {
        // Keep the desk uncluttered: the newest two folios, with the sidebar carrying the rest.
        var items = documents.Take(2).ToList();
        RecentList.ItemsSource = items;
        RecentEmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentCountText.Text = documents.Count == 0
            ? Loc.T("studio.recent_count_none")
            : items.Count < documents.Count ? Loc.F("studio.recent_count_latest", items.Count, documents.Count)
            : documents.Count == 1 ? Loc.T("studio.recent_count_one") : Loc.F("studio.recent_count_many", documents.Count);
    }

    public void FocusImport()
    {
        ImportButton.Focus(FocusState.Programmatic);
    }

    public void ShowInfo(string message)
    {
        // Used when returning from the editor and the scan can't start, for example.
        ShowErrorRaw(message);
    }

    private async void StudioView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        Motion.FadeSlideIn(HeroColumn, 30, -18f, 0f, 460);
        Motion.FadeSlideIn(SideColumn, 120, 22f, 0f, 500);
        await LoadDevicesAsync(userInitiated: false);
    }

    private void RefreshTexts()
    {
        ApplyDeviceText();
        if (_isScanning)
        {
            ScanBusyText.Text = _isCancelling ? Loc.T("studio.cancelling") : Loc.F("studio.scanning_at", _dpi);
        }

        if (_errorKey is not null)
        {
            ScanErrorText.Text = _errorArgs is null ? Loc.T(_errorKey) : Loc.F(_errorKey, _errorArgs);
        }
        else if (_errorRaw is not null)
        {
            ScanErrorText.Text = _errorRaw;
        }
        else if (_errorScanner is not null)
        {
            ScanErrorText.Text = Loc.ScannerError(_errorScanner);
        }
    }

    private async Task LoadDevicesAsync(bool userInitiated)
    {
        if (_isLoadingDevices || _isScanning)
        {
            return;
        }

        _isLoadingDevices = true;
        _deviceState = DeviceState.Loading;
        RefreshButton.IsEnabled = false;
        HideError();
        DeviceStatusDot.Fill = Brush("MutedLightBrush");
        ApplyDeviceText();

        string? previousId = _selectedDevice?.Id;
        try
        {
            IReadOnlyList<ScannerDevice> found = await _scanner.GetDevicesAsync();
            _devices.Clear();
            _devices.AddRange(found);

            _suppressDeviceChange = true;
            DeviceCombo.ItemsSource = null;
            DeviceCombo.ItemsSource = _devices;
            if (_devices.Count > 0)
            {
                int index = previousId is null ? 0 : _devices.FindIndex(d => string.Equals(d.Id, previousId, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    index = 0;
                }

                DeviceCombo.SelectedIndex = index;
                _selectedDevice = _devices[index];
            }
            else
            {
                DeviceCombo.SelectedIndex = -1;
                _selectedDevice = null;
                if (userInitiated)
                {
                    ShowErrorKey("studio.no_scanner_error");
                }
            }

            ApplySelectedDevice();
        }
        catch (ScannerException ex)
        {
            _devices.Clear();
            _selectedDevice = null;
            _deviceState = DeviceState.Unavailable;
            DeviceCombo.ItemsSource = null;
            DeviceCombo.Visibility = Visibility.Collapsed;
            SourceRow.Visibility = Visibility.Collapsed;
            DeviceStatusDot.Fill = Brush("AccentBrush");
            ApplyDeviceText();
            if (DeviceMetaText is not null)
            {
                OptionsPanel.IsHitTestVisible = false;
                OptionsPanel.Opacity = 0.5;
            }

            ShowErrorRaw(ex.Message);
            UpdateScanButton();
        }
        finally
        {
            _suppressDeviceChange = false;
            _isLoadingDevices = false;
            if (_deviceState == DeviceState.Loading)
            {
                _deviceState = _selectedDevice is null ? DeviceState.None : DeviceState.Ready;
            }

            ApplyDeviceText();
            UpdateScanButton();
        }
    }

    private void ApplySelectedDevice()
    {
        if (_selectedDevice is null)
        {
            _deviceState = DeviceState.None;
            DeviceStatusDot.Fill = Brush("MutedLightBrush");
            ApplyDeviceText();
            DeviceCombo.Visibility = Visibility.Collapsed;
            SourceRow.Visibility = Visibility.Collapsed;
            OptionsPanel.IsHitTestVisible = false;
            OptionsPanel.Opacity = 0.55;
            _source = ScanPaperSource.Auto;
        }
        else
        {
            _deviceState = DeviceState.Ready;
            DeviceStatusDot.Fill = Brush("MossBrush");
            ApplyDeviceText();
            DeviceCombo.Visibility = _devices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            OptionsPanel.IsHitTestVisible = true;
            OptionsPanel.Opacity = 1;

            SourceRow.Visibility = _selectedDevice.HasChoiceOfSource ? Visibility.Visible : Visibility.Collapsed;
            if (_selectedDevice.HasChoiceOfSource)
            {
                _source = ScanPaperSource.Flatbed;
                SourceFlatbed.IsChecked = true;
                SourceFeeder.IsChecked = false;
            }
            else
            {
                _source = ScanPaperSource.Auto;
            }
        }

        UpdateScanButton();
    }

    private void ApplyDeviceText()
    {
        switch (_deviceState)
        {
            case DeviceState.Loading:
                DeviceNameText.Text = Loc.T("studio.device_searching");
                DeviceMetaText.Text = Loc.T("studio.device_checking");
                break;
            case DeviceState.Unavailable:
                DeviceNameText.Text = Loc.T("studio.device_unavailable");
                DeviceMetaText.Text = Loc.T("studio.device_unavailable_meta");
                break;
            case DeviceState.None:
                DeviceNameText.Text = Loc.T("studio.device_none");
                DeviceMetaText.Text = Loc.T("studio.device_none_meta");
                break;
            default:
                DeviceNameText.Text = _selectedDevice?.Name ?? string.Empty;
                DeviceMetaText.Text = Loc.F("studio.device_ready", SourceSummary(_selectedDevice));
                break;
        }
    }

    /// <summary>Localised description of the paper sources the selected scanner offers.</summary>
    private static string SourceSummary(ScannerDevice? device)
    {
        if (device is null)
        {
            return string.Empty;
        }

        if (device.HasFlatbed && device.HasFeeder)
        {
            return $"{Loc.T("studio.source_flatbed")} + {Loc.T("studio.source_feeder")}";
        }

        return device.HasFeeder ? Loc.T("studio.source_feeder") : Loc.T("studio.source_flatbed");
    }

    private void UpdateScanButton()
    {
        ScanButton.IsEnabled = !_isScanning && !_isLoadingDevices && _selectedDevice is not null;
        ImportButton.IsEnabled = !_isScanning;
        SampleButton.IsEnabled = !_isScanning;
        DeviceCombo.IsEnabled = !_isScanning;
        RefreshButton.IsEnabled = !_isScanning && !_isLoadingDevices;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadDevicesAsync(userInitiated: true);
    }

    private void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressDeviceChange)
        {
            return;
        }

        _selectedDevice = DeviceCombo.SelectedItem as ScannerDevice;
        HideError();
        ApplySelectedDevice();
    }

    private void Dpi_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button)
        {
            return;
        }

        int dpi = button.Name switch
        {
            nameof(Dpi150) => 150,
            nameof(Dpi600) => 600,
            _ => 300,
        };

        // Toggle buttons behave like radio buttons inside each segmented control.
        Dpi150.IsChecked = dpi == 150;
        Dpi300.IsChecked = dpi == 300;
        Dpi600.IsChecked = dpi == 600;

        _dpi = dpi;
        ScanButtonHint.Text = $"{dpi} dpi";
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
        bool grayscale = ReferenceEquals(sender, GrayToggle) ||
            (GrayToggle.IsChecked == true && ColorToggle.IsChecked != true);
        if (!ReferenceEquals(sender, GrayToggle) && !ReferenceEquals(sender, ColorToggle))
        {
            grayscale = _colorMode == ScanColorMode.Grayscale;
        }

        ColorToggle.IsChecked = !grayscale;
        GrayToggle.IsChecked = grayscale;
        _colorMode = grayscale ? ScanColorMode.Grayscale : ScanColorMode.Color;
    }

    private void Source_Click(object sender, RoutedEventArgs e)
    {
        bool feeder = ReferenceEquals(sender, SourceFeeder);
        SourceFlatbed.IsChecked = !feeder;
        SourceFeeder.IsChecked = feeder;
        _source = feeder ? ScanPaperSource.Feeder : ScanPaperSource.Flatbed;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isScanning || _isLoadingDevices || _selectedDevice is null)
        {
            return;
        }

        HideError();
        var settings = new ScanSettings
        {
            Dpi = _dpi,
            ColorMode = _colorMode,
            Source = _source,
        };

        _scanCts = new CancellationTokenSource();
        _isCancelling = false;
        SetBusy(true);
        ScanBusyText.Text = Loc.F("studio.scanning_at", _dpi);
        try
        {
            ScanResult result = await _scanner.ScanAsync(_selectedDevice.Id, settings, _scanCts.Token);
            var handler = PageScanned;
            if (handler is not null)
            {
                await handler(result.ImageBytes, result.Dpi);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is a normal outcome; no error banner needed.
        }
        catch (ScannerException ex)
        {
            ShowErrorScanner(ex);
        }
        catch (Exception ex)
        {
            ShowErrorKey("studio.scan_exception", ex.Message);
        }
        finally
        {
            _scanCts?.Dispose();
            _scanCts = null;
            _isCancelling = false;
            SetBusy(false);
        }
    }

    private void CancelScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scanCts is null)
        {
            return;
        }

        _isCancelling = true;
        ScanBusyText.Text = Loc.T("studio.cancelling");
        _scanCts.Cancel();
    }

    private void SetBusy(bool busy)
    {
        _isScanning = busy;
        ScanningPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ScanBusyRing.IsActive = busy;
        if (busy)
        {
            ScanBusyText.Text = Loc.T("studio.scanning");
        }

        OptionsPanel.IsHitTestVisible = !busy && _selectedDevice is not null;
        OptionsPanel.Opacity = busy ? 0.55 : _selectedDevice is null ? 0.55 : 1;
        UpdateScanButton();
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var handler = ImportRequested;
        if (handler is not null)
        {
            await handler();
        }
    }

    private async void SampleButton_Click(object sender, RoutedEventArgs e)
    {
        var handler = SampleRequested;
        if (handler is not null)
        {
            await handler();
        }
    }

    private async void RecentButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            var handler = DocumentRequested;
            if (handler is not null)
            {
                await handler(id);
            }
        }
    }

    private void ShowErrorKey(string key, params object?[] args)
    {
        _errorKey = key;
        _errorArgs = args.Length == 0 ? null : args;
        _errorRaw = null;
        _errorScanner = null;
        ScanErrorText.Text = args.Length == 0 ? Loc.T(key) : Loc.F(key, args);
        ScanErrorBanner.Visibility = Visibility.Visible;
    }

    private void ShowErrorRaw(string message)
    {
        _errorKey = null;
        _errorArgs = null;
        _errorRaw = message;
        _errorScanner = null;
        ScanErrorText.Text = message;
        ScanErrorBanner.Visibility = Visibility.Visible;
    }

    private void ShowErrorScanner(ScannerException error)
    {
        _errorKey = null;
        _errorArgs = null;
        _errorRaw = null;
        _errorScanner = error;
        ScanErrorText.Text = Loc.ScannerError(error);
        ScanErrorBanner.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        _errorKey = null;
        _errorArgs = null;
        _errorRaw = null;
        _errorScanner = null;
        ScanErrorBanner.Visibility = Visibility.Collapsed;
    }

    private static Brush Brush(string key) => ThemeManager.Brush(key);

    private void ScanButton_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1.015f, 180);

    private void ScanButton_PointerExited(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1f, 220);

    private void RecentButton_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1.012f, 190);

    private void RecentButton_PointerExited(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1f, 230);
}
