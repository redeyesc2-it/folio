using System.Collections.ObjectModel;
using System.Globalization;
using Folio.App.Helpers;
using Folio.App.ViewModels;
using Folio.App.Views;
using Folio.Core.Cloud;
using Folio.Core.Documents;
using Folio.Core.Exporting;
using Folio.Core.Imaging;
using Folio.Core.Models;
using Folio.Core.Samples;
using Folio.Core.Scanning;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace Folio.App;

public sealed partial class MainWindow : Window
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private enum TitleDetail
    {
        None,
        DocumentTitle,
        ScanningInto,
    }

    private enum CloudStatusKind
    {
        Info,
        Ok,
        Error,
    }

    private readonly StudioView _studio;
    private readonly EditorView _editor;
    private readonly LibraryView _library;

    private readonly ObservableCollection<DocumentCardItem> _allCards = new();
    private readonly ObservableCollection<DocumentCardItem> _sidebarRecents = new();
    private readonly List<(FolioDocument Document, BitmapImage? Thumbnail)> _cardSeeds = new();

    private const string NextcloudId = "nextcloud";
    private const string DriveId = "drive";

    private enum CloudOperation
    {
        None,
        Testing,
        SigningIn,
    }

    private sealed record UploadTarget(string Provider, string Folder);

    private sealed record UploadPayload(string Title, string FileName, byte[] Pdf);

    private readonly NextcloudSettingsStore _cloudStore;
    private readonly NextcloudClient _cloudClient = new();
    private readonly GoogleDriveSettingsStore _driveStore;
    private readonly GoogleDriveClient _driveClient = new();
    private NextcloudSettings _cloud;
    private GoogleDriveSettings _drive;

    private CloudOperation _cloudOperation;
    private int _cloudTestVersion;
    private CancellationTokenSource? _cloudOperationCts;
    private string _cloudTab = NextcloudId;
    private string _driveDraftRefreshToken = string.Empty;
    private string _driveDraftEmail = string.Empty;
    private string _driveDraftTokenClientId = string.Empty;
    private int _cloudFoldersVersion;
    private CancellationTokenSource? _cloudFoldersCts;
    private string? _cloudFolderLoadingProvider;
    private IReadOnlyList<string>? _cloudNextFolders;
    private IReadOnlyList<string>? _cloudDriveFolders;
    private string? _cloudNextFoldersError;
    private string? _cloudDriveFoldersError;
    private bool _driveClientSync;
    private CloudStatusKind? _cloudStatusKind;
    private CloudStatusKind? _driveStatusKind;

    private TaskCompletionSource<UploadTarget?>? _uploadTcs;
    private string _uploadProvider = NextcloudId;
    private string _uploadNextFolder = string.Empty;
    private string _uploadDriveFolder = string.Empty;
    private bool _uploadNextLoaded;
    private bool _uploadDriveLoaded;
    private IReadOnlyList<string>? _uploadNextFolders;
    private IReadOnlyList<string>? _uploadDriveFolders;
    private string? _uploadNextFoldersError;
    private string? _uploadDriveFoldersError;
    private int _uploadFoldersVersion;
    private CancellationTokenSource? _uploadFoldersCts;
    private string? _uploadFolderLoadingProvider;
    private int _activeUploads;

    private DispatcherTimer? _toastTimer;
    private TaskCompletionSource<bool>? _dialogTcs;

    private FolioDocument? _document;
    private string _currentView = "studio";
    private string _titleContextKey = "nav.studio";
    private TitleDetail _titleDetail = TitleDetail.None;
    private string? _titleDetailValue;
    private bool _appendNextScan;
    private int _refreshVersion;

    public MainWindow()
    {
        Loc.Load();
        ThemeManager.Load();
        InitializeComponent();
        WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ConfigureWindow();
        ThemeManager.ApplyTo(RootGrid);
        ThemeManager.ThemeChanged += OnThemeChanged;

        Store = new DocumentStore();
        Renderer = new PageRenderer();
        Exporter = new ExportService(Renderer);
        Scanner = new WiaScannerService();

        _cloudStore = new NextcloudSettingsStore();
        _cloud = _cloudStore.Load();
        _driveStore = new GoogleDriveSettingsStore();
        _drive = _driveStore.Load();

        _studio = new StudioView(Scanner);
        _editor = new EditorView(this);
        _library = new LibraryView();

        _studio.PageScanned += OnPageScannedAsync;
        _studio.ImportRequested += OnStudioImportRequestedAsync;
        _studio.SampleRequested += CreateSampleAsync;
        _studio.DocumentRequested += OpenDocumentAsync;

        _library.OpenRequested += OpenDocumentAsync;
        _library.DeleteRequested += id => DeleteFolioAsync(id, fromEditor: false);
        _library.SampleRequested += CreateSampleAsync;
        _library.GoStudioRequested += () =>
        {
            ShowStudio();
            return Task.CompletedTask;
        };

        SidebarRecents.ItemsSource = _sidebarRecents;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBorder.Visibility = Visibility.Collapsed;
        };

        RootGrid.KeyDown += RootGrid_KeyDown;
        RootGrid.Loaded += RootGrid_Loaded;
        Closed += MainWindow_Closed;
        Loc.LanguageChanged += OnLanguageChanged;

        ApplyLanguage();
        ApplyThemeToggles();
        UpdateCloudStatus();
        ShowStudio(scanIntoCurrent: false);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        // Slow, endless drift on the backdrop glows: brand red, navy blue and a warm amber.
        Motion.StartAmbientFloat(AmbientRed, -70f, 50f, 1.08f, 19000);
        Motion.StartAmbientFloat(AmbientBlue, 80f, -40f, 1.10f, 23000, 800);
        Motion.StartAmbientFloat(AmbientAmber, -50f, -60f, 1.06f, 26000, 1600);
    }

    private void AmbientBackdrop_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        AmbientBackdrop.Clip = new RectangleGeometry
        {
            Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height),
        };
    }

    public DocumentStore Store { get; }
    public PageRenderer Renderer { get; }
    public ExportService Exporter { get; }
    public WiaScannerService Scanner { get; }
    public nint WindowHandle { get; }

    // ───────────────────────────── Window setup ─────────────────────────────

    private void ConfigureWindow()
    {
        Title = "Folio Scan Studio";

        try
        {
            AppWindow.Title = "Folio Scan Studio";
            DisplayArea area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            RectInt32 work = area.WorkArea;

            // AppWindow works in physical pixels; XAML lays out in effective pixels.
            double scale = GetDpiForWindow(WindowHandle) / 96.0;
            if (scale <= 0)
            {
                scale = 1.0;
            }

            double desiredWidth = 1440 * scale;
            double desiredHeight = 836 * scale;
            int width = (int)Math.Round(Math.Min(desiredWidth, Math.Max(960 * scale, work.Width - 16 * scale)));
            int height = (int)Math.Round(Math.Min(desiredHeight, Math.Max(640 * scale, work.Height - 8 * scale)));
            width = Math.Min(width, work.Width);
            height = Math.Min(height, work.Height);
            int x = work.X + Math.Max(0, (work.Width - width) / 2);
            int y = work.Y + Math.Max(0, (work.Height - height) / 2);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));

            string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "folio.ico");
            if (File.Exists(icon))
            {
                AppWindow.SetIcon(icon);
            }

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarDragRegion);

            AppWindowTitleBar titleBar = AppWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonInactiveBackgroundColor = Color.FromArgb(0, 0, 0, 0);
            ApplyTitleBarTheme();
        }
        catch
        {
            // Window chrome falls back to the system default if a customization is unavailable.
        }
    }

    /// <summary>Keeps the caption buttons readable as the backdrop goes from night to day.</summary>
    private void ApplyTitleBarTheme()
    {
        try
        {
            AppWindowTitleBar titleBar = AppWindow.TitleBar;
            if (ThemeManager.IsDark)
            {
                titleBar.ButtonForegroundColor = Color.FromArgb(255, 0xE7, 0xEC, 0xF8);
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x6F, 0x7F, 0xA4);
                titleBar.ButtonHoverBackgroundColor = Color.FromArgb(255, 0x22, 0x30, 0x5A);
                titleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
                titleBar.ButtonPressedBackgroundColor = Color.FromArgb(255, 0x2C, 0x3C, 0x6C);
                titleBar.ButtonPressedForegroundColor = Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
            }
            else
            {
                titleBar.ButtonForegroundColor = Color.FromArgb(255, 0x1B, 0x25, 0x42);
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x85, 0x90, 0xAA);
                titleBar.ButtonHoverBackgroundColor = Color.FromArgb(255, 0xE1, 0xE7, 0xF3);
                titleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 0x12, 0x1A, 0x35);
                titleBar.ButtonPressedBackgroundColor = Color.FromArgb(255, 0xD2, 0xDA, 0xEA);
                titleBar.ButtonPressedForegroundColor = Color.FromArgb(255, 0x12, 0x1A, 0x35);
            }
        }
        catch
        {
            // Caption buttons keep the system colours if the title bar isn't available yet.
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _editor.SaveOnClose();
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
        {
            return;
        }

        if (CloudOverlay.Visibility == Visibility.Visible)
        {
            CloseCloudSettings();
            e.Handled = true;
        }
        else if (UploadOverlay.Visibility == Visibility.Visible)
        {
            CloseUploadOverlay(null);
            e.Handled = true;
        }
        else if (DialogOverlay.Visibility == Visibility.Visible)
        {
            CloseDialog(false);
            e.Handled = true;
        }
    }

    // ───────────────────────────── Language ─────────────────────────────

    private void ApplyLanguage()
    {
        bool rtl = Loc.IsRtl;
        FlowDirection direction = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        SidebarRoot.FlowDirection = direction;
        ViewHost.FlowDirection = direction;
        ToastBorder.FlowDirection = direction;
        DialogOverlay.FlowDirection = direction;
        CloudOverlay.FlowDirection = direction;
        UploadOverlay.FlowDirection = direction;

        // The title bar drag region itself stays left-to-right so the caption buttons keep their
        // reserved space on the right; only its content mirrors.
        TitleBarContent.FlowDirection = direction;
        TitleBarContent.HorizontalAlignment = rtl ? HorizontalAlignment.Right : HorizontalAlignment.Left;

        LangEn.IsChecked = Loc.Language == Loc.English;
        LangFr.IsChecked = Loc.Language == Loc.French;
        LangAr.IsChecked = Loc.Language == Loc.Arabic;
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string language } && !string.Equals(language, Loc.Language, StringComparison.OrdinalIgnoreCase))
        {
            Loc.SetLanguage(language);
        }
        else
        {
            // Clicking the active language shouldn't leave its toggle unchecked.
            ApplyLanguage();
        }
    }

    private void OnLanguageChanged()
    {
        ApplyLanguage();
        RefreshTitleBar();
        RebuildCards();
        UpdateSidebarRecents();
        _studio.SetRecents(_allCards);
        _library.SetDocuments(_allCards);
        UpdateCloudStatus();
        ApplyCloudBusyUi();
        HideCloudStatus();
        if (CloudOverlay.Visibility == Visibility.Visible)
        {
            UpdateCloudSavedLists();
            UpdateDriveAccountUi();
            _cloudNextFoldersError = null;
            _cloudDriveFoldersError = null;
            ShowCloudAvailable(NextcloudId);
            ShowCloudAvailable(DriveId);
            UpdateCloudFolderLoadingUi(NextcloudId);
            UpdateCloudFolderLoadingUi(DriveId);
            if (_cloudFolderLoadingProvider is null && _cloudOperation == CloudOperation.None &&
                IsCloudFormReady(_cloudTab) && GetCloudFoldersCache(_cloudTab) is null)
            {
                _ = LoadCloudFoldersAsync(_cloudTab, manual: false);
            }
        }

        if (UploadOverlay.Visibility == Visibility.Visible)
        {
            UpdateUploadSavedLists();
            _uploadNextFoldersError = null;
            _uploadDriveFoldersError = null;
            ApplyUploadProviderUi();
            if (_uploadFolderLoadingProvider is null && IsUploadProviderReady(_uploadProvider) && !IsUploadFoldersLoaded(_uploadProvider))
            {
                _ = LoadUploadFoldersAsync(_uploadProvider, manual: false);
            }
        }
    }

    // ───────────────────────────── Day / night appearance ─────────────────────────────

    private void ApplyThemeToggles()
    {
        if (ThemeDay is null || ThemeNight is null)
        {
            return;
        }

        ThemeDay.IsChecked = !ThemeManager.IsDark;
        ThemeNight.IsChecked = ThemeManager.IsDark;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string mode })
        {
            string normalized = ThemeManager.Normalize(mode);
            if (normalized != ThemeManager.Mode)
            {
                ThemeManager.SetTheme(normalized);
                return;
            }
        }

        // Clicking the active mode shouldn't leave its toggle unchecked.
        ApplyThemeToggles();
    }

    private void OnThemeChanged()
    {
        ThemeManager.ApplyTo(RootGrid);
        ApplyTitleBarTheme();
        ApplyThemeToggles();
        UpdateCloudStatus();
        UpdateDriveAccountUi();
        if (_cloudStatusKind is CloudStatusKind kind && CloudStatusMsg.Visibility == Visibility.Visible)
        {
            CloudStatusMsg.Foreground = CloudStatusBrush(kind);
        }

        if (_driveStatusKind is CloudStatusKind driveKind && DriveStatusMsg.Visibility == Visibility.Visible)
        {
            DriveStatusMsg.Foreground = CloudStatusBrush(driveKind);
        }
    }

    private static Brush CloudStatusBrush(CloudStatusKind kind) => ThemeManager.Brush(kind switch
    {
        CloudStatusKind.Ok => "MossBrush",
        CloudStatusKind.Error => "DangerTextBrush",
        _ => "MutedBrush",
    });

    private void SetTitle(string contextKey, TitleDetail detail = TitleDetail.None, string? value = null)
    {
        _titleContextKey = contextKey;
        _titleDetail = detail;
        _titleDetailValue = value;
        RefreshTitleBar();
    }

    private void RefreshTitleBar()
    {
        if (TitleContextText is null)
        {
            return;
        }

        TitleContextText.Text = Loc.T(_titleContextKey);
        string detail = _titleDetail switch
        {
            TitleDetail.ScanningInto when !string.IsNullOrWhiteSpace(_titleDetailValue) => Loc.F("title.scanning_into", _titleDetailValue.Trim()),
            TitleDetail.DocumentTitle => _titleDetailValue ?? string.Empty,
            _ => string.Empty,
        };
        bool hasDetail = detail.Length > 0;
        TitleSubtitleText.Text = detail;
        TitleSubtitleText.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
        TitleDetailDot.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ActivateView(FrameworkElement view, string viewName)
    {
        bool changed = ViewHost.Children.Count != 1 || !ReferenceEquals(ViewHost.Children[0], view);
        if (changed)
        {
            ViewHost.Children.Clear();
            ViewHost.Children.Add(view);
            Motion.FadeSlideIn(view, 0, 0f, 16f, 380);
            Motion.PopIn(view, 0, 0.985f, 380);
        }

        _currentView = viewName;
        NavStudio.IsChecked = viewName != "library";
        NavLibrary.IsChecked = viewName == "library";
    }

    // ───────────────────────────── Navigation ─────────────────────────────

    private async void NavStudio_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView == "editor")
        {
            await _editor.FlushAsync();
        }

        ShowStudio(scanIntoCurrent: false);
    }

    private async void NavLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView == "editor")
        {
            await _editor.FlushAsync();
        }

        ShowLibrary();
    }

    public void ShowStudio(bool scanIntoCurrent = false)
    {
        _appendNextScan = scanIntoCurrent;
        ActivateView(_studio, "studio");
        if (scanIntoCurrent && _document is not null)
        {
            SetTitle("nav.studio", TitleDetail.ScanningInto, _document.Title);
        }
        else
        {
            SetTitle("nav.studio");
        }

        _studio.SetRecents(_allCards);
        _ = RefreshLibraryAsync();
    }

    public void ShowLibrary()
    {
        _appendNextScan = false;
        ActivateView(_library, "library");
        SetTitle("nav.library");
        _library.SetDocuments(_allCards);
        _ = RefreshLibraryAsync();
    }

    private void EnterEditor(FolioDocument document)
    {
        _document = document;
        _currentView = "editor";
        if (ViewHost.Children.Count != 1 || !ReferenceEquals(ViewHost.Children[0], _editor))
        {
            ViewHost.Children.Clear();
            ViewHost.Children.Add(_editor);
            Motion.FadeSlideIn(_editor, 0, 0f, 16f, 380);
            Motion.PopIn(_editor, 0, 0.985f, 380);
        }

        NavStudio.IsChecked = true;
        NavLibrary.IsChecked = false;
        SetTitle("title.editing", TitleDetail.DocumentTitle, document.Title);
    }

    public async Task OpenDocumentAsync(string id)
    {
        if (_currentView == "editor")
        {
            await _editor.FlushAsync();
        }

        _appendNextScan = false;
        FolioDocument? document = null;
        string? error = null;
        try
        {
            document = await Task.Run(() => Store.Load(id));
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        if (document is null)
        {
            string detail = Loc.T("dlg.not_found_msg");
            if (!string.IsNullOrWhiteSpace(error))
            {
                detail += "\n\n" + error;
            }

            await AlertAsync(Loc.T("dlg.not_found_eyebrow"), Loc.T("dlg.not_found_title"), detail, Loc.T("dlg.not_found_ok"));
            _ = RefreshLibraryAsync();
            return;
        }

        EnterEditor(document);
        await _editor.LoadAsync(document);
    }

    private async void SidebarRecent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            await OpenDocumentAsync(id);
        }
    }

    // ───────────────────────────── Library cards ─────────────────────────────

    private async Task RefreshLibraryAsync()
    {
        int version = ++_refreshVersion;
        try
        {
            IReadOnlyList<FolioDocument> documents = await Task.Run(() => Store.LoadAll());
            var seeds = new List<(FolioDocument Document, BitmapImage? Thumbnail)>();

            foreach (FolioDocument document in documents)
            {
                if (version != _refreshVersion)
                {
                    return;
                }

                BitmapImage? thumbnail = null;
                if (document.Pages.Count > 0)
                {
                    try
                    {
                        byte[] png = await Task.Run(() =>
                        {
                            PageDocument page = document.Pages[0];
                            byte[] source = Store.ReadPageSource(document, page);
                            return Renderer.RenderPng(source, page, maxEdge: 440);
                        });
                        thumbnail = await ImageUtil.FromBytesAsync(png);
                    }
                    catch
                    {
                        thumbnail = null;
                    }
                }

                if (version != _refreshVersion)
                {
                    return;
                }

                seeds.Add((document, thumbnail));
            }

            if (version != _refreshVersion)
            {
                return;
            }

            _cardSeeds.Clear();
            _cardSeeds.AddRange(seeds);
            RebuildCards();
            UpdateSidebarRecents();
            _studio.SetRecents(_allCards);
            _library.SetDocuments(_allCards);
        }
        catch (Exception ex)
        {
            if (version == _refreshVersion)
            {
                ShowToast(Loc.F("toast.library_failed", ex.Message));
            }
        }
    }

    private void RebuildCards()
    {
        _allCards.Clear();
        foreach ((FolioDocument document, BitmapImage? thumbnail) in _cardSeeds)
        {
            _allCards.Add(BuildCard(document, thumbnail));
        }
    }

    private static DocumentCardItem BuildCard(FolioDocument document, BitmapImage? thumbnail)
    {
        string pages = document.Pages.Count == 1 ? Loc.T("card.pages_one") : Loc.F("card.pages_many", document.Pages.Count);
        DateTime local = document.UpdatedAt.ToLocalTime();
        string updated = FormatUpdated(local);
        string title = string.IsNullOrWhiteSpace(document.Title)
            ? Loc.F("time.scan_default", DateTime.Now.ToString("dd MMM yyyy", Loc.Culture))
            : document.Title;

        return new DocumentCardItem
        {
            Id = document.Id,
            Title = title,
            MetaText = $"{pages} · {updated}",
            PageCountText = pages,
            UpdatedText = updated,
            CoverLabel = pages,
            Thumbnail = thumbnail,
        };
    }

    private static string FormatUpdated(DateTime local)
    {
        DateTime now = DateTime.Now;
        TimeSpan span = now - local;
        if (span.TotalSeconds < 45)
        {
            return Loc.T("card.edited_just_now");
        }

        if (span.TotalMinutes < 60)
        {
            return Loc.F("card.edited_min", (int)Math.Max(1, span.TotalMinutes));
        }

        if (local.Date == now.Date)
        {
            return Loc.F("card.edited_at", local.ToString("HH:mm", Loc.Culture));
        }

        if (local.Date == now.Date.AddDays(-1))
        {
            return Loc.T("card.edited_yesterday");
        }

        if (span.TotalDays < 7)
        {
            return Loc.F("card.edited_day", local.ToString("dddd", Loc.Culture));
        }

        return Loc.F("card.edited_date", local.ToString("d MMM yyyy", Loc.Culture));
    }

    private void UpdateSidebarRecents()
    {
        _sidebarRecents.Clear();
        foreach (DocumentCardItem card in _allCards.Take(4))
        {
            _sidebarRecents.Add(card);
        }

        bool empty = _sidebarRecents.Count == 0;
        SidebarRecents.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        SidebarRecentsEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    public void NotifyDocumentSaved(FolioDocument document)
    {
        if (_document is null || _document.Id != document.Id)
        {
            return;
        }

        // Any in-flight library refresh would be working from an older snapshot; let it drop out.
        _refreshVersion++;

        BitmapImage? thumbnail = _allCards.FirstOrDefault(c => c.Id == document.Id)?.Thumbnail;
        _cardSeeds.RemoveAll(seed => seed.Document.Id == document.Id);
        _cardSeeds.Insert(0, (document, thumbnail));
        RebuildCards();
        UpdateSidebarRecents();
        _studio.SetRecents(_allCards);
        if (_currentView == "library")
        {
            _library.SetDocuments(_allCards);
        }

        if (_currentView == "editor")
        {
            SetTitle("title.editing", TitleDetail.DocumentTitle, document.Title);
        }
    }

    // ───────────────────────────── Cloud storage ─────────────────────────────

    public bool CloudReady => _cloud.HasCredentials;

    private void CloudButton_Click(object sender, RoutedEventArgs e)
    {
        OpenCloudSettings(NextcloudId);
    }

    private void DriveButton_Click(object sender, RoutedEventArgs e)
    {
        OpenCloudSettings(DriveId);
    }

    private static bool IsProviderId(string? value) => value == NextcloudId || value == DriveId;

    // ── Settings dialog ──

    private void OpenCloudSettings(string tab)
    {
        if (_cloudOperation != CloudOperation.None || CloudOverlay.Visibility == Visibility.Visible)
        {
            return;
        }

        _cloudTab = IsProviderId(tab) ? tab : NextcloudId;
        _cloudTestVersion++;
        _cloudOperationCts?.Cancel();
        _cloudOperationCts?.Dispose();
        _cloudOperationCts = null;
        _cloudOperation = CloudOperation.None;

        CancelCloudFolderLoad();
        _cloudFolderLoadingProvider = null;
        _cloudNextFolders = null;
        _cloudDriveFolders = null;
        _cloudNextFoldersError = null;
        _cloudDriveFoldersError = null;

        CloudServerBox.Text = _cloud.ServerUrl;
        CloudUserBox.Text = _cloud.Username;
        CloudPassBox.Password = _cloud.AppPassword;
        CloudFolderBox.Text = NextcloudClient.NormalizeFolder(_cloud.Folder);
        CloudAutoCheck.IsChecked = _cloud.AutoUpload;

        // The draft token belongs to the client ID it was signed in with. If the user edits the
        // client ID, the token is ignored until it is changed back (or a new sign-in replaces it).
        _driveDraftRefreshToken = _drive.RefreshToken;
        _driveDraftEmail = _drive.AccountEmail;
        _driveDraftTokenClientId = _drive.ClientId;
        _driveClientSync = true;
        try
        {
            DriveClientBox.Text = _drive.ClientId;
        }
        finally
        {
            _driveClientSync = false;
        }

        DriveSecretBox.Password = _drive.ClientSecret;
        DriveFolderBox.Text = GoogleDriveClient.NormalizeFolder(_drive.Folder);
        DriveAutoCheck.IsChecked = _drive.AutoUpload;

        HideCloudStatus();
        UpdateCloudSavedLists();
        UpdateDriveAccountUi();
        ApplyCloudTabUi();
        ApplyCloudBusyUi();
        ShowCloudAvailable(NextcloudId);
        ShowCloudAvailable(DriveId);
        UpdateCloudFolderLoadingUi(NextcloudId);
        UpdateCloudFolderLoadingUi(DriveId);

        CloudOverlay.Visibility = Visibility.Visible;
        Motion.PopIn(CloudCard, 0, 0.93f, 300);

        if (_cloudTab == NextcloudId)
        {
            CloudServerBox.Focus(FocusState.Programmatic);
        }
        else
        {
            DriveClientBox.Focus(FocusState.Programmatic);
        }

        _ = LoadCloudFoldersAsync(_cloudTab, manual: false);
    }

    private void CloseCloudSettings()
    {
        _cloudTestVersion++;
        _cloudOperationCts?.Cancel();
        _cloudOperationCts?.Dispose();
        _cloudOperationCts = null;
        _cloudOperation = CloudOperation.None;
        CancelCloudFolderLoad();
        _cloudFolderLoadingProvider = null;
        _cloudNextFoldersError = null;
        _cloudDriveFoldersError = null;
        CloudOverlay.Visibility = Visibility.Collapsed;
        ApplyCloudBusyUi();
    }

    private void CloudClose_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudOperation == CloudOperation.Testing)
        {
            return;
        }

        // While a browser sign-in is pending, closing or cancelling aborts it.
        CloseCloudSettings();
    }

    private void CloudTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string provider } || !IsProviderId(provider) || _cloudOperation != CloudOperation.None)
        {
            ApplyCloudTabUi();
            return;
        }

        if (provider != _cloudTab)
        {
            _cloudTab = provider;
            ApplyCloudTabUi();
            ShowCloudAvailable(provider);
            UpdateCloudFolderLoadingUi(provider);
            _ = LoadCloudFoldersAsync(provider, manual: false);
        }
        else
        {
            ApplyCloudTabUi();
        }
    }

    private void ApplyCloudTabUi()
    {
        bool next = _cloudTab == NextcloudId;
        CloudNextTab.IsChecked = next;
        CloudDriveTab.IsChecked = !next;
        NextCloudPanel.Visibility = next ? Visibility.Visible : Visibility.Collapsed;
        DriveCloudPanel.Visibility = next ? Visibility.Collapsed : Visibility.Visible;
    }

    private int BeginCloudOperation(CloudOperation operation, out CancellationToken token)
    {
        _cloudOperation = operation;
        _cloudOperationCts?.Dispose();
        _cloudOperationCts = new CancellationTokenSource();
        token = _cloudOperationCts.Token;
        int version = ++_cloudTestVersion;
        ApplyCloudBusyUi();
        return version;
    }

    private void EndCloudOperation(int version)
    {
        if (version != _cloudTestVersion)
        {
            return;
        }

        _cloudOperation = CloudOperation.None;
        _cloudOperationCts?.Dispose();
        _cloudOperationCts = null;
        ApplyCloudBusyUi();
    }

    private bool IsCloudOperationActive(int version) =>
        version == _cloudTestVersion && CloudOverlay.Visibility == Visibility.Visible;

    private void ApplyCloudBusyUi()
    {
        if (CloudTestButton is null)
        {
            return;
        }

        bool idle = _cloudOperation == CloudOperation.None;
        bool signingIn = _cloudOperation == CloudOperation.SigningIn;
        bool testing = _cloudOperation == CloudOperation.Testing;

        CloudTestRing.IsActive = !idle;
        CloudTestRing.Visibility = !idle ? Visibility.Visible : Visibility.Collapsed;
        CloudTestText.Text = testing ? Loc.T("cloud.testing") : Loc.T("cloud.test");
        CloudTestButton.IsEnabled = idle;
        CloudSaveButton.IsEnabled = idle;
        CloudCancelButton.IsEnabled = idle || signingIn;
        CloudCloseButton.IsEnabled = idle || signingIn;
        CloudNextTab.IsEnabled = idle;
        CloudDriveTab.IsEnabled = idle;
        NextCloudPanel.IsHitTestVisible = idle;
        NextCloudPanel.Opacity = idle ? 1 : 0.6;
        DriveCloudPanel.IsHitTestVisible = idle;
        DriveCloudPanel.Opacity = idle ? 1 : 0.6;

        DriveSignInRing.IsActive = signingIn;
        DriveSignInRing.Visibility = signingIn ? Visibility.Visible : Visibility.Collapsed;
        DriveSignInText.Text = signingIn ? Loc.T("drive.signing_in") : Loc.T("drive.sign_in");
        DriveSignInButton.IsEnabled = idle;
        DriveSignOutButton.IsEnabled = idle;

        UpdateCloudFolderLoadingUi(NextcloudId);
        UpdateCloudFolderLoadingUi(DriveId);
    }

    private void ShowCloudStatus(string provider, string message, CloudStatusKind kind)
    {
        if (CloudStatusMsg is null || DriveStatusMsg is null)
        {
            return;
        }

        if (provider == NextcloudId)
        {
            _cloudStatusKind = kind;
            CloudStatusMsg.Text = message;
            CloudStatusMsg.Foreground = CloudStatusBrush(kind);
            CloudStatusMsg.Visibility = Visibility.Visible;
        }
        else
        {
            _driveStatusKind = kind;
            DriveStatusMsg.Text = message;
            DriveStatusMsg.Foreground = CloudStatusBrush(kind);
            DriveStatusMsg.Visibility = Visibility.Visible;
        }
    }

    private void HideCloudStatus(string provider)
    {
        if (CloudStatusMsg is null || DriveStatusMsg is null)
        {
            return;
        }

        if (provider == NextcloudId)
        {
            _cloudStatusKind = null;
            CloudStatusMsg.Visibility = Visibility.Collapsed;
            CloudStatusMsg.Text = string.Empty;
        }
        else
        {
            _driveStatusKind = null;
            DriveStatusMsg.Visibility = Visibility.Collapsed;
            DriveStatusMsg.Text = string.Empty;
        }
    }

    private void HideCloudStatus()
    {
        HideCloudStatus(NextcloudId);
        HideCloudStatus(DriveId);
    }

    private NextcloudSettings ReadCloudForm() => new()
    {
        ServerUrl = CloudServerBox.Text.Trim(),
        Username = CloudUserBox.Text.Trim(),
        AppPassword = CloudPassBox.Password,
        Folder = NextcloudClient.NormalizeFolder(CloudFolderBox.Text),
        AutoUpload = CloudAutoCheck.IsChecked == true,
        SavedFolders = _cloud.SavedFolders,
    };

    private GoogleDriveSettings ReadDriveForm(bool includeToken)
    {
        string clientId = DriveClientBox.Text.Trim();
        bool tokenActive = IsDriveTokenActive(clientId);
        return new GoogleDriveSettings
        {
            ClientId = clientId,
            ClientSecret = DriveSecretBox.Password,
            RefreshToken = includeToken && tokenActive ? _driveDraftRefreshToken : string.Empty,
            AccountEmail = includeToken && tokenActive ? _driveDraftEmail : string.Empty,
            Folder = GoogleDriveClient.NormalizeFolder(DriveFolderBox.Text),
            AutoUpload = DriveAutoCheck.IsChecked == true,
            SavedFolders = _drive.SavedFolders,
        };
    }

    private bool IsDriveTokenActive(string clientId) =>
        !string.IsNullOrWhiteSpace(clientId) &&
        !string.IsNullOrWhiteSpace(_driveDraftRefreshToken) &&
        string.Equals(clientId, _driveDraftTokenClientId, StringComparison.Ordinal);

    private bool IsCloudFormReady(string provider)
    {
        if (provider == NextcloudId)
        {
            return ReadCloudForm().HasCredentials;
        }

        string clientId = DriveClientBox.Text.Trim();
        return clientId.Length > 0 && IsDriveTokenActive(clientId);
    }

    private bool IsUploadProviderReady(string provider) =>
        provider == NextcloudId ? _cloud.HasCredentials : _drive.IsSignedIn;

    private void UpdateDriveAccountUi()
    {
        if (DriveAccountText is null || DriveClientBox is null)
        {
            return;
        }

        bool signedIn = IsDriveTokenActive(DriveClientBox.Text.Trim());
        if (signedIn)
        {
            string who = string.IsNullOrWhiteSpace(_driveDraftEmail) ? Loc.T("drive.account_fallback") : _driveDraftEmail;
            DriveAccountText.Text = Loc.F("drive.signed_in", who);
            DriveAccountDot.Fill = ThemeManager.Brush("MossBrush");
        }
        else
        {
            DriveAccountText.Text = Loc.T("drive.not_signed_in");
            DriveAccountDot.Fill = ThemeManager.Brush("LineStrongBrush");
        }

        DriveSignInButton.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        DriveSignOutButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── Folder lists shared by the settings dialog and the upload chooser ──

    private static void UpdateSavedFolderList(ItemsControl list, TextBlock empty, IEnumerable<string> folders)
    {
        string[] items = folders.ToArray();
        list.ItemsSource = items;
        empty.Text = Loc.T("cloud.saved_empty");
        empty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void UpdateAvailableFolderList(ItemsControl list, TextBlock empty, IReadOnlyList<string>? folders, string? message)
    {
        if (folders is not null && folders.Count > 0)
        {
            list.ItemsSource = folders;
            empty.Visibility = Visibility.Collapsed;
            return;
        }

        list.ItemsSource = Array.Empty<string>();
        empty.Text = message ?? Loc.T("cloud.folders_empty");
        empty.Visibility = Visibility.Visible;
    }

    private void UpdateCloudSavedLists()
    {
        if (NextSavedList is null)
        {
            return;
        }

        UpdateSavedFolderList(NextSavedList, NextSavedEmpty, CloudFolders.Remember(_cloud.SavedFolders, _cloud.Folder));
        UpdateSavedFolderList(DriveSavedList, DriveSavedEmpty, CloudFolders.Remember(_drive.SavedFolders, _drive.Folder));
    }

    private void UpdateUploadSavedLists()
    {
        if (UploadSavedList is null)
        {
            return;
        }

        IReadOnlyList<string> folders = _uploadProvider == NextcloudId
            ? CloudFolders.Remember(_cloud.SavedFolders, _cloud.Folder)
            : CloudFolders.Remember(_drive.SavedFolders, _drive.Folder);
        UpdateSavedFolderList(UploadSavedList, UploadSavedEmpty, folders);
    }

    private void ShowCloudAvailable(string provider)
    {
        if (NextAvailableList is null)
        {
            return;
        }

        bool next = provider == NextcloudId;
        IReadOnlyList<string>? folders = next ? _cloudNextFolders : _cloudDriveFolders;
        string? error = next ? _cloudNextFoldersError : _cloudDriveFoldersError;
        IReadOnlyList<string>? show = null;
        string? message;

        if (!IsCloudFormReady(provider))
        {
            message = next ? Loc.T("cloud.folders_need_nextcloud") : Loc.T("drive.folders_need_signin");
        }
        else if (_cloudFolderLoadingProvider == provider)
        {
            message = Loc.T("cloud.folders_loading");
        }
        else if (folders is not null)
        {
            show = folders;
            message = folders.Count == 0 ? Loc.T("cloud.folders_empty") : null;
        }
        else if (error is not null)
        {
            message = error;
        }
        else
        {
            message = next ? Loc.T("cloud.folders_need_nextcloud") : Loc.T("drive.folders_need_signin");
        }

        UpdateAvailableFolderList(
            next ? NextAvailableList : DriveAvailableList,
            next ? NextAvailableEmpty : DriveAvailableEmpty,
            show,
            message);
    }

    private void UpdateCloudFolderLoadingUi(string provider)
    {
        if (NextRefreshButton is null)
        {
            return;
        }

        if (provider == NextcloudId)
        {
            bool loading = _cloudFolderLoadingProvider == NextcloudId;
            NextRefreshIcon.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
            NextFolderRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            NextFolderRing.IsActive = loading;
            NextRefreshButton.IsEnabled = _cloudOperation == CloudOperation.None && !loading && IsCloudFormReady(NextcloudId);
        }
        else
        {
            bool loading = _cloudFolderLoadingProvider == DriveId;
            DriveRefreshIcon.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
            DriveFolderRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            DriveFolderRing.IsActive = loading;
            DriveRefreshButton.IsEnabled = _cloudOperation == CloudOperation.None && !loading && IsCloudFormReady(DriveId);
        }
    }

    private void CancelCloudFolderLoad()
    {
        _cloudFoldersVersion++;
        _cloudFoldersCts?.Cancel();
        _cloudFoldersCts?.Dispose();
        _cloudFoldersCts = null;
    }

    private void CancelUploadFolderLoad()
    {
        _uploadFoldersVersion++;
        _uploadFoldersCts?.Cancel();
        _uploadFoldersCts?.Dispose();
        _uploadFoldersCts = null;
    }

    private IReadOnlyList<string>? GetCloudFoldersCache(string provider) =>
        provider == NextcloudId ? _cloudNextFolders : _cloudDriveFolders;

    private void SetCloudFolders(string provider, IReadOnlyList<string>? folders, string? error)
    {
        if (provider == NextcloudId)
        {
            _cloudNextFolders = folders;
            _cloudNextFoldersError = error;
        }
        else
        {
            _cloudDriveFolders = folders;
            _cloudDriveFoldersError = error;
        }
    }

    private async Task LoadCloudFoldersAsync(string provider, bool manual)
    {
        if (CloudOverlay.Visibility != Visibility.Visible || _cloudOperation != CloudOperation.None)
        {
            return;
        }

        if (!IsCloudFormReady(provider))
        {
            SetCloudFolders(provider, null, null);
            ShowCloudAvailable(provider);
            UpdateCloudFolderLoadingUi(provider);
            return;
        }

        if (!manual && (GetCloudFoldersCache(provider) is not null || _cloudFolderLoadingProvider == provider))
        {
            ShowCloudAvailable(provider);
            UpdateCloudFolderLoadingUi(provider);
            return;
        }

        NextcloudSettings? nextSettings = provider == NextcloudId ? ReadCloudForm() : null;
        GoogleDriveSettings? driveSettings = provider == DriveId ? ReadDriveForm(includeToken: true) : null;

        string? previous = _cloudFolderLoadingProvider;
        int version = ++_cloudFoldersVersion;
        _cloudFoldersCts?.Cancel();
        _cloudFoldersCts?.Dispose();
        var cts = new CancellationTokenSource();
        _cloudFoldersCts = cts;
        _cloudFolderLoadingProvider = provider;
        SetCloudFolders(provider, null, null);

        if (previous is not null && previous != provider)
        {
            ShowCloudAvailable(previous);
            UpdateCloudFolderLoadingUi(previous);
        }

        ShowCloudAvailable(provider);
        UpdateCloudFolderLoadingUi(provider);

        IReadOnlyList<string>? result = null;
        string? error = null;
        try
        {
            result = provider == NextcloudId
                ? await _cloudClient.ListFoldersAsync(nextSettings!, cts.Token)
                : await _driveClient.ListFoldersAsync(driveSettings!, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (NextcloudException ex)
        {
            error = Loc.F("cloud.folders_failed", Loc.CloudError(ex));
        }
        catch (GoogleDriveException ex)
        {
            error = Loc.F("cloud.folders_failed", Loc.GoogleDriveError(ex));
        }
        catch (Exception ex)
        {
            error = Loc.F("cloud.folders_failed", ex.Message);
        }
        finally
        {
            if (version == _cloudFoldersVersion)
            {
                if (_cloudFolderLoadingProvider == provider)
                {
                    _cloudFolderLoadingProvider = null;
                }

                if (ReferenceEquals(_cloudFoldersCts, cts))
                {
                    _cloudFoldersCts = null;
                }

                cts.Dispose();
                SetCloudFolders(provider, result, error);
                ShowCloudAvailable(provider);
                UpdateCloudFolderLoadingUi(provider);
            }
            else
            {
                cts.Dispose();
            }
        }
    }

    private void NextRefresh_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadCloudFoldersAsync(NextcloudId, manual: true);
    }

    private void DriveRefresh_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadCloudFoldersAsync(DriveId, manual: true);
    }

    private void DriveClientBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_driveClientSync || DriveClientBox is null || DriveAccountText is null)
        {
            return;
        }

        HideCloudStatus(DriveId);
        if (_cloudFolderLoadingProvider == DriveId)
        {
            CancelCloudFolderLoad();
            _cloudFolderLoadingProvider = null;
        }

        _cloudDriveFolders = null;
        _cloudDriveFoldersError = null;
        UpdateDriveAccountUi();
        ShowCloudAvailable(DriveId);
        UpdateCloudFolderLoadingUi(DriveId);

        if (CloudOverlay.Visibility == Visibility.Visible && _cloudTab == DriveId &&
            _cloudOperation == CloudOperation.None && IsCloudFormReady(DriveId))
        {
            _ = LoadCloudFoldersAsync(DriveId, manual: false);
        }
    }

    private async void DriveSignIn_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudOperation != CloudOperation.None)
        {
            return;
        }

        GoogleDriveSettings candidate = ReadDriveForm(includeToken: false);
        if (!candidate.HasClient)
        {
            ShowCloudStatus(DriveId, Loc.T("drive.err_not_configured"), CloudStatusKind.Error);
            return;
        }

        int version = BeginCloudOperation(CloudOperation.SigningIn, out CancellationToken token);
        ShowCloudStatus(DriveId, Loc.T("drive.signing_in"), CloudStatusKind.Info);
        bool signedIn = false;
        try
        {
            GoogleSignInResult result = await _driveClient.SignInAsync(
                candidate,
                url => DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        _ = Launcher.LaunchUriAsync(new Uri(url));
                    }
                    catch
                    {
                        // If the browser can't be opened, the sign-in wait times out on its own.
                    }
                }),
                token);
            if (IsCloudOperationActive(version))
            {
                _driveDraftRefreshToken = result.RefreshToken;
                _driveDraftEmail = result.Email;
                _driveDraftTokenClientId = candidate.ClientId;
                _cloudDriveFolders = null;
                _cloudDriveFoldersError = null;
                signedIn = true;
                UpdateDriveAccountUi();
                string who = string.IsNullOrWhiteSpace(result.Email) ? Loc.T("drive.account_fallback") : result.Email;
                ShowCloudStatus(DriveId, Loc.F("drive.signed_in", who), CloudStatusKind.Ok);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GoogleDriveException ex)
        {
            if (IsCloudOperationActive(version))
            {
                ShowCloudStatus(DriveId, Loc.F("cloud.test_fail", Loc.GoogleDriveError(ex)), CloudStatusKind.Error);
            }
        }
        catch (Exception ex)
        {
            if (IsCloudOperationActive(version))
            {
                ShowCloudStatus(DriveId, Loc.F("cloud.test_fail", ex.Message), CloudStatusKind.Error);
            }
        }
        finally
        {
            if (version == _cloudTestVersion)
            {
                _cloudOperation = CloudOperation.None;
                _cloudOperationCts?.Dispose();
                _cloudOperationCts = null;
                ApplyCloudBusyUi();
                if (signedIn && CloudOverlay.Visibility == Visibility.Visible && _cloudTab == DriveId)
                {
                    ShowCloudAvailable(DriveId);
                    _ = LoadCloudFoldersAsync(DriveId, manual: false);
                }
            }
        }
    }

    private void DriveSignOut_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudOperation != CloudOperation.None)
        {
            return;
        }

        if (_cloudFolderLoadingProvider == DriveId)
        {
            CancelCloudFolderLoad();
            _cloudFolderLoadingProvider = null;
        }

        _driveDraftRefreshToken = string.Empty;
        _driveDraftEmail = string.Empty;
        _driveDraftTokenClientId = string.Empty;
        _cloudDriveFolders = null;
        _cloudDriveFoldersError = null;
        HideCloudStatus(DriveId);
        UpdateDriveAccountUi();
        ShowCloudAvailable(DriveId);
        UpdateCloudFolderLoadingUi(DriveId);
        DriveClientBox.Focus(FocusState.Programmatic);
    }

    private async void CloudTest_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudOperation != CloudOperation.None)
        {
            return;
        }

        if (_cloudTab == NextcloudId)
        {
            NextcloudSettings candidate = ReadCloudForm();
            if (!candidate.HasCredentials)
            {
                ShowCloudStatus(NextcloudId, Loc.T("cloud.enter_details"), CloudStatusKind.Error);
                return;
            }

            int version = BeginCloudOperation(CloudOperation.Testing, out CancellationToken token);
            ShowCloudStatus(NextcloudId, Loc.T("cloud.testing"), CloudStatusKind.Info);
            try
            {
                await _cloudClient.TestConnectionAsync(candidate, token);
                if (IsCloudOperationActive(version))
                {
                    ShowCloudStatus(NextcloudId, Loc.F("cloud.test_ok", candidate.Username), CloudStatusKind.Ok);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (NextcloudException ex)
            {
                if (IsCloudOperationActive(version))
                {
                    ShowCloudStatus(NextcloudId, Loc.F("cloud.test_fail", Loc.CloudError(ex)), CloudStatusKind.Error);
                }
            }
            catch (Exception ex)
            {
                if (IsCloudOperationActive(version))
                {
                    ShowCloudStatus(NextcloudId, Loc.F("cloud.test_fail", ex.Message), CloudStatusKind.Error);
                }
            }
            finally
            {
                EndCloudOperation(version);
            }

            return;
        }

        GoogleDriveSettings driveCandidate = ReadDriveForm(includeToken: true);
        if (!driveCandidate.HasClient)
        {
            ShowCloudStatus(DriveId, Loc.T("drive.err_not_configured"), CloudStatusKind.Error);
            return;
        }

        if (!driveCandidate.IsSignedIn)
        {
            ShowCloudStatus(DriveId, Loc.T("drive.err_not_signed_in"), CloudStatusKind.Error);
            return;
        }

        int driveVersion = BeginCloudOperation(CloudOperation.Testing, out CancellationToken driveToken);
        ShowCloudStatus(DriveId, Loc.T("cloud.testing"), CloudStatusKind.Info);
        try
        {
            GoogleAccountInfo account = await _driveClient.TestConnectionAsync(driveCandidate, driveToken);
            if (IsCloudOperationActive(driveVersion) && IsDriveTokenActive(driveCandidate.ClientId))
            {
                _driveDraftEmail = account.Email;
                UpdateDriveAccountUi();
                ShowCloudStatus(DriveId, Loc.F("cloud.test_ok", account.Email), CloudStatusKind.Ok);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (GoogleDriveException ex)
        {
            if (IsCloudOperationActive(driveVersion))
            {
                ShowCloudStatus(DriveId, Loc.F("cloud.test_fail", Loc.GoogleDriveError(ex)), CloudStatusKind.Error);
            }
        }
        catch (Exception ex)
        {
            if (IsCloudOperationActive(driveVersion))
            {
                ShowCloudStatus(DriveId, Loc.F("cloud.test_fail", ex.Message), CloudStatusKind.Error);
            }
        }
        finally
        {
            EndCloudOperation(driveVersion);
        }
    }

    private void CloudSave_Click(object sender, RoutedEventArgs e)
    {
        if (_cloudOperation != CloudOperation.None)
        {
            return;
        }

        NextcloudSettings next = ReadCloudForm();
        try
        {
            if (!string.IsNullOrWhiteSpace(next.ServerUrl))
            {
                next = next with { ServerUrl = NextcloudClient.NormalizeServerUrl(next.ServerUrl) };
            }
        }
        catch (NextcloudException ex)
        {
            ShowCloudStatus(NextcloudId, Loc.CloudError(ex), CloudStatusKind.Error);
            return;
        }

        // A token that no longer matches the typed client ID is never saved.
        GoogleDriveSettings drive = ReadDriveForm(includeToken: true);

        bool nextSaved = false;
        try
        {
            _cloudStore.Save(next);
            nextSaved = true;
            _driveStore.Save(drive);
        }
        catch (Exception ex)
        {
            if (nextSaved)
            {
                _cloud = _cloudStore.Load();
            }

            UpdateCloudStatus();
            ShowCloudStatus(_cloudTab, Loc.F("cloud.save_failed", ex.Message), CloudStatusKind.Error);
            return;
        }

        _cloud = _cloudStore.Load();
        _drive = _driveStore.Load();
        CloseCloudSettings();
        UpdateCloudStatus();
        ShowToast(Loc.T("cloud.saved_toast"));
    }

    private void UpdateCloudStatus()
    {
        if (CloudStatusText is null || DriveStatusText is null)
        {
            return;
        }

        bool nextReady = _cloud.HasCredentials;
        CloudStatusText.Text = nextReady
            ? Loc.F("cloud.status_on", NextcloudClient.NormalizeFolder(_cloud.Folder))
            : Loc.T("cloud.status_off");
        CloudStatusDot.Fill = ThemeManager.Brush(nextReady ? "MossBrush" : "OnDarkMutedBrush");

        bool driveReady = _drive.IsSignedIn;
        DriveStatusText.Text = driveReady
            ? Loc.F("cloud.status_on", GoogleDriveClient.NormalizeFolder(_drive.Folder))
            : Loc.T("cloud.status_off");
        DriveStatusDot.Fill = ThemeManager.Brush(driveReady ? "MossBrush" : "OnDarkMutedBrush");
    }

    // ── Manual upload: destination chooser ──

    /// <summary>Exports the folio as an A4-fit PDF and uploads it to the cloud destination chosen by the user.</summary>
    public async Task<bool> UploadDocumentAsync(FolioDocument document)
    {
        if (document.Pages.Count == 0)
        {
            return false;
        }

        if (!_cloud.HasCredentials && !_drive.IsSignedIn)
        {
            bool setUp = await ConfirmAsync(
                Loc.T("cloud.not_setup_eyebrow"),
                Loc.T("cloud.not_setup_title"),
                Loc.T("cloud.not_setup_both_msg"),
                Loc.T("cloud.setup_now"));
            if (setUp)
            {
                OpenCloudSettings(NextcloudId);
            }

            return false;
        }

        UploadTarget? target = await PickUploadTargetAsync();
        if (target is null)
        {
            return false;
        }

        return await UploadToFolderAsync(document, target);
    }

    private async Task<UploadTarget?> PickUploadTargetAsync()
    {
        if (UploadOverlay.Visibility == Visibility.Visible)
        {
            return null;
        }

        CancelUploadFolderLoad();
        _uploadFolderLoadingProvider = null;
        _uploadNextFolders = null;
        _uploadDriveFolders = null;
        _uploadNextLoaded = false;
        _uploadDriveLoaded = false;
        _uploadNextFoldersError = null;
        _uploadDriveFoldersError = null;
        _uploadNextFolder = NextcloudClient.NormalizeFolder(_cloud.Folder);
        _uploadDriveFolder = GoogleDriveClient.NormalizeFolder(_drive.Folder);

        bool nextReady = _cloud.HasCredentials;
        bool driveReady = _drive.IsSignedIn;
        if (!nextReady && !driveReady)
        {
            return null;
        }

        if (_uploadProvider == NextcloudId ? !nextReady : !driveReady)
        {
            _uploadProvider = nextReady ? NextcloudId : DriveId;
        }

        UploadFolderBox.Text = _uploadProvider == NextcloudId ? _uploadNextFolder : _uploadDriveFolder;
        UpdateUploadSavedLists();
        ApplyUploadProviderUi();

        var tcs = new TaskCompletionSource<UploadTarget?>();
        _uploadTcs = tcs;
        UploadOverlay.Visibility = Visibility.Visible;
        Motion.PopIn(UploadCard, 0, 0.93f, 300);

        if (IsUploadProviderReady(_uploadProvider))
        {
            UploadFolderBox.Focus(FocusState.Programmatic);
            _ = LoadUploadFoldersAsync(_uploadProvider, manual: false);
        }
        else
        {
            UploadSetupButton.Focus(FocusState.Programmatic);
        }

        return await tcs.Task;
    }

    private void ApplyUploadProviderUi()
    {
        if (UploadFormPanel is null)
        {
            return;
        }

        bool next = _uploadProvider == NextcloudId;
        UploadNextTab.IsChecked = next;
        UploadDriveTab.IsChecked = !next;
        UploadAvailableLabel.Text = Loc.T(next ? "cloud.folder_available" : "drive.folder_available");

        bool ready = IsUploadProviderReady(_uploadProvider);
        UploadFormPanel.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        UploadNotConfiguredPanel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        if (!ready)
        {
            string providerName = Loc.T(next ? "cloud.tab_nextcloud" : "cloud.tab_drive");
            UploadNotConfiguredText.Text = Loc.F("cloud.not_setup_q", providerName);
        }

        UploadConfirmButton.IsEnabled = ready;
        ResetUploadAvailableMessage();
    }

    private void ResetUploadAvailableMessage()
    {
        if (UploadAvailableList is null)
        {
            return;
        }

        bool next = _uploadProvider == NextcloudId;
        bool ready = IsUploadProviderReady(_uploadProvider);
        bool loading = _uploadFolderLoadingProvider == _uploadProvider;
        IReadOnlyList<string>? folders = next
            ? (_uploadNextLoaded ? _uploadNextFolders : null)
            : (_uploadDriveLoaded ? _uploadDriveFolders : null);
        string? error = next ? _uploadNextFoldersError : _uploadDriveFoldersError;

        string? message;
        if (!ready)
        {
            message = Loc.T(next ? "cloud.folders_need_nextcloud" : "drive.folders_need_signin");
            folders = null;
        }
        else if (loading)
        {
            message = Loc.T("cloud.folders_loading");
            folders = null;
        }
        else if (folders is not null)
        {
            message = folders.Count == 0 ? Loc.T("cloud.folders_empty") : null;
        }
        else if (error is not null)
        {
            message = error;
        }
        else
        {
            message = Loc.T("cloud.folders_loading");
        }

        UpdateAvailableFolderList(UploadAvailableList, UploadAvailableEmpty, folders, message);

        bool spinning = ready && loading;
        UploadRefreshIcon.Visibility = spinning ? Visibility.Collapsed : Visibility.Visible;
        UploadFolderRing.Visibility = spinning ? Visibility.Visible : Visibility.Collapsed;
        UploadFolderRing.IsActive = spinning;
        UploadRefreshButton.IsEnabled = ready && !loading;
    }

    private bool IsUploadFoldersLoaded(string provider) =>
        provider == NextcloudId ? _uploadNextLoaded : _uploadDriveLoaded;

    private void SetUploadFolders(string provider, IReadOnlyList<string>? folders, string? error)
    {
        if (provider == NextcloudId)
        {
            _uploadNextFolders = folders;
            _uploadNextLoaded = folders is not null;
            _uploadNextFoldersError = error;
        }
        else
        {
            _uploadDriveFolders = folders;
            _uploadDriveLoaded = folders is not null;
            _uploadDriveFoldersError = error;
        }
    }

    private async Task LoadUploadFoldersAsync(string provider, bool manual)
    {
        if (UploadOverlay.Visibility != Visibility.Visible || provider != _uploadProvider)
        {
            return;
        }

        if (!IsUploadProviderReady(provider))
        {
            ResetUploadAvailableMessage();
            return;
        }

        if (!manual && IsUploadFoldersLoaded(provider))
        {
            ResetUploadAvailableMessage();
            return;
        }

        NextcloudSettings? nextSettings = provider == NextcloudId ? _cloud : null;
        GoogleDriveSettings? driveSettings = provider == DriveId ? _drive : null;

        int version = ++_uploadFoldersVersion;
        _uploadFoldersCts?.Cancel();
        _uploadFoldersCts?.Dispose();
        var cts = new CancellationTokenSource();
        _uploadFoldersCts = cts;
        _uploadFolderLoadingProvider = provider;
        SetUploadFolders(provider, null, null);
        ResetUploadAvailableMessage();

        IReadOnlyList<string>? result = null;
        string? error = null;
        try
        {
            result = provider == NextcloudId
                ? await _cloudClient.ListFoldersAsync(nextSettings!, cts.Token)
                : await _driveClient.ListFoldersAsync(driveSettings!, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (NextcloudException ex)
        {
            error = Loc.F("cloud.folders_failed", Loc.CloudError(ex));
        }
        catch (GoogleDriveException ex)
        {
            error = Loc.F("cloud.folders_failed", Loc.GoogleDriveError(ex));
        }
        catch (Exception ex)
        {
            error = Loc.F("cloud.folders_failed", ex.Message);
        }
        finally
        {
            if (version == _uploadFoldersVersion)
            {
                if (_uploadFolderLoadingProvider == provider)
                {
                    _uploadFolderLoadingProvider = null;
                }

                if (ReferenceEquals(_uploadFoldersCts, cts))
                {
                    _uploadFoldersCts = null;
                }

                cts.Dispose();
                SetUploadFolders(provider, result, error);
                if (UploadOverlay.Visibility == Visibility.Visible && _uploadProvider == provider)
                {
                    ResetUploadAvailableMessage();
                }
            }
            else
            {
                cts.Dispose();
            }
        }
    }

    private void UploadProvider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string provider } || !IsProviderId(provider))
        {
            return;
        }

        if (provider == _uploadProvider)
        {
            ApplyUploadProviderUi();
            return;
        }

        if (_uploadProvider == NextcloudId)
        {
            _uploadNextFolder = UploadFolderBox.Text;
        }
        else
        {
            _uploadDriveFolder = UploadFolderBox.Text;
        }

        if (_uploadFolderLoadingProvider is not null)
        {
            CancelUploadFolderLoad();
            _uploadFolderLoadingProvider = null;
        }

        _uploadProvider = provider;
        UploadFolderBox.Text = provider == NextcloudId ? _uploadNextFolder : _uploadDriveFolder;
        UpdateUploadSavedLists();
        ApplyUploadProviderUi();

        if (IsUploadProviderReady(provider) && !IsUploadFoldersLoaded(provider))
        {
            _ = LoadUploadFoldersAsync(provider, manual: false);
        }
    }

    private void UploadRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (UploadOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        _ = LoadUploadFoldersAsync(_uploadProvider, manual: true);
    }

    private void UploadClose_Click(object sender, RoutedEventArgs e)
    {
        CloseUploadOverlay(null);
    }

    private void CloseUploadOverlay(UploadTarget? result)
    {
        if (UploadOverlay.Visibility != Visibility.Visible)
        {
            _uploadTcs?.TrySetResult(result);
            return;
        }

        UploadOverlay.Visibility = Visibility.Collapsed;
        CancelUploadFolderLoad();
        _uploadFolderLoadingProvider = null;
        _uploadNextFolders = null;
        _uploadDriveFolders = null;
        _uploadNextLoaded = false;
        _uploadDriveLoaded = false;
        _uploadNextFoldersError = null;
        _uploadDriveFoldersError = null;
        TaskCompletionSource<UploadTarget?>? tcs = _uploadTcs;
        _uploadTcs = null;
        tcs?.TrySetResult(result);
    }

    private void UploadConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (UploadOverlay.Visibility != Visibility.Visible || !IsUploadProviderReady(_uploadProvider))
        {
            return;
        }

        string folder = CloudFolders.Normalize(UploadFolderBox.Text);
        if (_uploadProvider == NextcloudId)
        {
            _uploadNextFolder = folder;
        }
        else
        {
            _uploadDriveFolder = folder;
        }

        var target = new UploadTarget(_uploadProvider, folder);
        CloseUploadOverlay(target);
    }

    private void UploadSetupButton_Click(object sender, RoutedEventArgs e)
    {
        string provider = _uploadProvider;
        CloseUploadOverlay(null);
        OpenCloudSettings(provider);
    }

    private void FolderRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string folder } button)
        {
            return;
        }

        ItemsControl? owner = FindAncestor<ItemsControl>(button);
        if (owner is null)
        {
            return;
        }

        if (ReferenceEquals(owner, NextSavedList) || ReferenceEquals(owner, NextAvailableList))
        {
            CloudFolderBox.Text = folder;
        }
        else if (ReferenceEquals(owner, DriveSavedList) || ReferenceEquals(owner, DriveAvailableList))
        {
            DriveFolderBox.Text = folder;
        }
        else if (ReferenceEquals(owner, UploadSavedList) || ReferenceEquals(owner, UploadAvailableList))
        {
            UploadFolderBox.Text = folder;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match)
            {
                return match;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private void CloudOverlay_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        CloudCard.Width = Math.Min(700, Math.Max(320, e.NewSize.Width - 48));
        CloudCard.MaxHeight = Math.Max(280, e.NewSize.Height - 40);
    }

    private void UploadOverlay_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UploadCard.Width = Math.Min(660, Math.Max(320, e.NewSize.Width - 48));
        UploadCard.MaxHeight = Math.Max(280, e.NewSize.Height - 40);
    }

    // ── Export and upload ──

    private void BeginUploadActivity()
    {
        _activeUploads++;
        if (_activeUploads == 1)
        {
            _editor.SetUploading(true);
        }
    }

    private void EndUploadActivity()
    {
        if (_activeUploads > 0)
        {
            _activeUploads--;
        }

        if (_activeUploads == 0)
        {
            _editor.SetUploading(false);
        }
    }

    private async Task<bool> UploadToFolderAsync(FolioDocument document, UploadTarget target)
    {
        BeginUploadActivity();
        try
        {
            UploadPayload? payload = await BuildUploadPayloadAsync(document);
            if (payload is null)
            {
                return false;
            }

            return await SendPayloadAsync(target, payload);
        }
        finally
        {
            EndUploadActivity();
        }
    }

    /// <summary>Exports the PDF once and sends it to every provider configured to upload automatically.</summary>
    private async Task AutoUploadAsync(FolioDocument document)
    {
        bool next = _cloud.AutoUpload && _cloud.HasCredentials;
        bool drive = _drive.AutoUpload && _drive.IsSignedIn;
        if (!next && !drive)
        {
            return;
        }

        var targets = new List<UploadTarget>();
        if (next)
        {
            targets.Add(new UploadTarget(NextcloudId, NextcloudClient.NormalizeFolder(_cloud.Folder)));
        }

        if (drive)
        {
            targets.Add(new UploadTarget(DriveId, GoogleDriveClient.NormalizeFolder(_drive.Folder)));
        }

        BeginUploadActivity();
        try
        {
            UploadPayload? payload = await BuildUploadPayloadAsync(document);
            if (payload is null)
            {
                return;
            }

            foreach (UploadTarget target in targets)
            {
                await SendPayloadAsync(target, payload);
            }
        }
        finally
        {
            EndUploadActivity();
        }
    }

    private async Task<UploadPayload?> BuildUploadPayloadAsync(FolioDocument document)
    {
        string title = string.IsNullOrWhiteSpace(document.Title) ? DocumentStore.CreateDefaultTitle() : document.Title.Trim();
        try
        {
            // Pick up any edits still waiting on the autosave timer before exporting.
            await _editor.FlushAsync();
            byte[] pdf = await Task.Run(() =>
            {
                var options = new ExportOptions
                {
                    Format = ExportFormat.Pdf,
                    Fidelity = ExportFidelity.High,
                    PdfPageSize = PdfPageSizeMode.A4Fit,
                    IncludeMarkup = true,
                };
                return Exporter.BuildArtifact(document, page => Store.ReadPageSource(document, page), options).Bytes;
            });

            return new UploadPayload(title, ExportService.SanitizeFileName(title) + ".pdf", pdf);
        }
        catch (Exception ex)
        {
            await UploadFailedAsync(title, ex.Message);
            return null;
        }
    }

    private async Task<bool> SendPayloadAsync(UploadTarget target, UploadPayload payload)
    {
        ShowToast(Loc.F("cloud.uploading_toast", payload.Title, target.Folder));
        try
        {
            if (target.Provider == NextcloudId)
            {
                NextcloudSettings settings = _cloud;
                if (!settings.HasCredentials)
                {
                    await UploadFailedAsync(payload.Title, Loc.T("cloud.err_not_configured"));
                    return false;
                }

                await _cloudClient.UploadFileAsync(
                    settings with { Folder = target.Folder },
                    payload.FileName,
                    payload.Pdf,
                    "application/pdf");
            }
            else
            {
                GoogleDriveSettings settings = _drive;
                if (!settings.IsSignedIn)
                {
                    await UploadFailedAsync(payload.Title, Loc.T("drive.err_not_signed_in"));
                    return false;
                }

                await _driveClient.UploadFileAsync(
                    settings with { Folder = target.Folder },
                    payload.FileName,
                    payload.Pdf,
                    "application/pdf");
            }

            RecordUsedFolder(target);
            ShowToast(Loc.F("cloud.uploaded_toast", payload.Title, target.Folder));
            return true;
        }
        catch (NextcloudException ex)
        {
            await UploadFailedAsync(payload.Title, Loc.CloudError(ex));
            return false;
        }
        catch (GoogleDriveException ex)
        {
            await UploadFailedAsync(payload.Title, Loc.GoogleDriveError(ex));
            return false;
        }
        catch (Exception ex)
        {
            await UploadFailedAsync(payload.Title, ex.Message);
            return false;
        }
    }

    private Task UploadFailedAsync(string title, string detail) => AlertAsync(
        Loc.T("cloud.upload_failed_title"),
        Loc.F("cloud.upload_failed_q", title),
        Loc.F("cloud.upload_failed_msg", detail),
        Loc.T("dlg.ok"));

    /// <summary>
    /// Remembers the folder that was just used without changing the provider's default target folder.
    /// </summary>
    private void RecordUsedFolder(UploadTarget target)
    {
        try
        {
            if (target.Provider == NextcloudId)
            {
                IReadOnlyList<string> saved = CloudFolders.Add(_cloud.SavedFolders, target.Folder);
                _cloudStore.Save(_cloud with { SavedFolders = saved });
                _cloud = _cloudStore.Load();
            }
            else
            {
                IReadOnlyList<string> saved = CloudFolders.Add(_drive.SavedFolders, target.Folder);
                _driveStore.Save(_drive with { SavedFolders = saved });
                _drive = _driveStore.Load();
            }
        }
        catch
        {
            // The PDF is already uploaded; failing to remember the folder must not be reported as an upload failure.
        }

        if (CloudOverlay.Visibility == Visibility.Visible)
        {
            UpdateCloudSavedLists();
        }

        if (UploadOverlay.Visibility == Visibility.Visible)
        {
            UpdateUploadSavedLists();
        }
    }

    // ───────────────────────────── Studio: sample, import, scan ─────────────────────────────

    private async Task CreateSampleAsync()
    {
        _appendNextScan = false;
        try
        {
            string id = await Task.Run(() =>
            {
                DocumentStore store = Store;
                FolioDocument document = store.CreateDocument(SampleDocumentFactory.SuggestedTitle);
                foreach (SamplePage page in SampleDocumentFactory.CreatePages())
                {
                    store.AddPage(document, page.JpegBytes, SampleDocumentFactory.Dpi);
                }

                store.Save(document);
                return document.Id;
            });

            await OpenDocumentAsync(id);
            ShowToast(Loc.T("toast.sample_ready"));
            _ = RefreshLibraryAsync();
        }
        catch (Exception ex)
        {
            await AlertAsync(
                Loc.T("dlg.sample_fail_eyebrow"),
                Loc.T("dlg.sample_fail_title"),
                Loc.F("dlg.sample_fail_msg", ex.Message),
                Loc.T("dlg.ok"));
        }
    }

    private async Task OnStudioImportRequestedAsync()
    {
        _appendNextScan = false;
        IReadOnlyList<StorageFile> files = await PickImagesAsync();
        if (files.Count == 0)
        {
            return;
        }

        string title = DeriveTitleFromFile(files[0].Name);
        DocumentStore store = Store;
        FolioDocument document = store.CreateDocument(title);
        int added = 0;
        int failed = 0;
        string? firstError = null;

        foreach (StorageFile file in files)
        {
            try
            {
                byte[] bytes = await ReadFileBytesAsync(file);
                store.AddPage(document, bytes, sourceDpi: 150);
                added++;
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= ex.Message;
            }
        }

        if (added == 0)
        {
            try
            {
                store.Delete(document.Id);
            }
            catch
            {
                // Cleanup of an empty document is best-effort.
            }

            string detail = Loc.T("dlg.import_fail_types");
            if (!string.IsNullOrWhiteSpace(firstError))
            {
                detail += "\n\n" + firstError;
            }

            await AlertAsync(Loc.T("dlg.import_fail_eyebrow"), Loc.T("dlg.import_fail_title"), detail, Loc.T("dlg.ok"));
            return;
        }

        try
        {
            store.Save(document);
        }
        catch (Exception ex)
        {
            await AlertAsync(Loc.T("dlg.import_fail_eyebrow"), Loc.T("dlg.import_save_title"), ex.Message, Loc.T("dlg.ok"));
            return;
        }

        await OpenDocumentAsync(document.Id);
        _ = RefreshLibraryAsync();

        if (failed > 0)
        {
            string detail = Loc.T("dlg.skipped_rest_import");
            if (!string.IsNullOrWhiteSpace(firstError))
            {
                detail += "\n\n" + firstError;
            }

            await AlertAsync(
                Loc.T("dlg.skipped_eyebrow"),
                Loc.F("dlg.skipped_title", failed, files.Count),
                detail,
                Loc.T("dlg.got_it"));
        }
        else
        {
            ShowToast(added == 1 ? Loc.T("toast.imported_one") : Loc.F("toast.imported_many", added));
        }
    }

    public async Task ImportIntoCurrentAsync()
    {
        if (_document is null)
        {
            return;
        }

        IReadOnlyList<StorageFile> files = await PickImagesAsync();
        if (files.Count == 0)
        {
            return;
        }

        FolioDocument document = _document;
        var added = new List<PageDocument>();
        int failed = 0;
        string? firstError = null;

        foreach (StorageFile file in files)
        {
            try
            {
                byte[] bytes = await ReadFileBytesAsync(file);
                PageDocument page = Store.AddPage(document, bytes, sourceDpi: 150);
                added.Add(page);
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= ex.Message;
            }
        }

        if (added.Count == 0)
        {
            string detail = Loc.T("dlg.import_fail_types");
            if (!string.IsNullOrWhiteSpace(firstError))
            {
                detail += "\n\n" + firstError;
            }

            await AlertAsync(Loc.T("dlg.import_fail_eyebrow"), Loc.T("dlg.import_fail_title"), detail, Loc.T("dlg.ok"));
            return;
        }

        try
        {
            Store.Save(document);
        }
        catch (Exception ex)
        {
            await AlertAsync(Loc.T("dlg.import_fail_eyebrow"), Loc.T("dlg.import_save_title"), ex.Message, Loc.T("dlg.ok"));
            return;
        }

        await _editor.NotifyPagesAppendedAsync(added);
        NotifyDocumentSaved(document);

        if (failed > 0)
        {
            string detail = Loc.T("dlg.skipped_rest_added");
            if (!string.IsNullOrWhiteSpace(firstError))
            {
                detail += "\n\n" + firstError;
            }

            await AlertAsync(
                Loc.T("dlg.skipped_eyebrow"),
                Loc.F("dlg.skipped_title", failed, files.Count),
                detail,
                Loc.T("dlg.got_it"));
        }
        else
        {
            ShowToast(added.Count == 1 ? Loc.T("toast.page_added") : Loc.F("toast.pages_added", added.Count));
        }
    }

    private async Task OnPageScannedAsync(byte[] imageBytes, int dpi)
    {
        if (_appendNextScan && _document is not null)
        {
            _appendNextScan = false;
            FolioDocument document = _document;
            try
            {
                PageDocument page = Store.AddPage(document, imageBytes, dpi);
                Store.Save(document);
                EnterEditor(document);
                await _editor.NotifyPagesAppendedAsync([page]);
                NotifyDocumentSaved(document);
                ShowToast(Loc.F("toast.page_added_to", document.Title));
                _ = AutoUploadAsync(document);
            }
            catch (Exception ex)
            {
                await AlertAsync(
                    Loc.T("dlg.scan_fail_eyebrow"),
                    Loc.T("dlg.scan_fail_title"),
                    Loc.F("dlg.scan_fail_msg", ex.Message),
                    Loc.T("dlg.ok"));
            }

            return;
        }

        _appendNextScan = false;
        try
        {
            FolioDocument document = Store.CreateDocument();
            Store.AddPage(document, imageBytes, dpi);
            Store.Save(document);
            await OpenDocumentAsync(document.Id);
            ShowToast(Loc.F("toast.scanned_saved", document.Title));
            _ = RefreshLibraryAsync();
            _ = AutoUploadAsync(document);
        }
        catch (Exception ex)
        {
            await AlertAsync(
                Loc.T("dlg.scan_fail_eyebrow"),
                Loc.T("dlg.scan_fail_title"),
                Loc.F("dlg.scan_fail_msg", ex.Message),
                Loc.T("dlg.ok"));
        }
    }

    private static string DeriveTitleFromFile(string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName).Trim();
        if (string.IsNullOrWhiteSpace(stem))
        {
            return DocumentStore.CreateDefaultTitle();
        }

        stem = System.Text.RegularExpressions.Regex.Replace(stem, @"\s+", " ");
        return stem.Length > 64 ? stem[..64].TrimEnd(' ', '.') : stem;
    }

    // ───────────────────────────── Delete ─────────────────────────────

    public async Task DeleteFolioAsync(string id, bool fromEditor)
    {
        string title = Loc.T("editor.this_folio");
        if (fromEditor && _document is not null)
        {
            title = string.IsNullOrWhiteSpace(_document.Title) ? title : $"\u201c{_document.Title.Trim()}\u201d";
        }
        else
        {
            DocumentCardItem? existing = _allCards.FirstOrDefault(c => c.Id == id);
            if (existing is not null && !string.IsNullOrWhiteSpace(existing.Title))
            {
                title = $"\u201c{existing.Title}\u201d";
            }
        }

        if (!fromEditor)
        {
            bool confirmed = await ConfirmAsync(
                Loc.T("dlg.delete_folio_eyebrow"),
                Loc.F("dlg.delete_folio_q", title),
                Loc.T("dlg.delete_folio_msg"),
                Loc.T("dlg.delete_folio_confirm"));
            if (!confirmed)
            {
                return;
            }
        }

        try
        {
            await Task.Run(() => Store.Delete(id));
        }
        catch (Exception ex)
        {
            await AlertAsync(
                Loc.T("dlg.delete_fail_eyebrow"),
                Loc.T("dlg.delete_fail_title"),
                ex.Message + "\n\n" + Loc.T("dlg.delete_fail_tail"),
                Loc.T("dlg.ok"));
            return;
        }

        if (_document?.Id == id)
        {
            _document = null;
        }

        _cardSeeds.RemoveAll(seed => seed.Document.Id == id);
        if (_allCards.Any(c => c.Id == id))
        {
            RebuildCards();
            UpdateSidebarRecents();
            _studio.SetRecents(_allCards);
            _library.SetDocuments(_allCards);
        }

        if (fromEditor)
        {
            ShowStudio(scanIntoCurrent: false);
        }
        else
        {
            ShowToast(Loc.T("toast.folio_deleted"));
            _ = RefreshLibraryAsync();
        }
    }

    // ───────────────────────────── Pickers and file IO ─────────────────────────────

    private async Task<IReadOnlyList<StorageFile>> PickImagesAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
            foreach (string extension in new[] { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".webp" })
            {
                picker.FileTypeFilter.Add(extension);
            }

            IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
            return files?.ToList() ?? new List<StorageFile>();
        }
        catch (Exception ex)
        {
            await AlertAsync(Loc.T("dlg.picker_fail_eyebrow"), Loc.T("dlg.picker_fail_title"), ex.Message, Loc.T("dlg.ok"));
            return Array.Empty<StorageFile>();
        }
    }

    public async Task<StorageFile?> PickSaveFileAsync(string suggestedName, string extension, string typeLabel)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = suggestedName,
            };
            picker.FileTypeChoices.Add(typeLabel, new List<string> { extension });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
            return await picker.PickSaveFileAsync();
        }
        catch (Exception ex)
        {
            await AlertAsync(Loc.T("export.picker_title"), Loc.T("export.picker_q"), ex.Message, Loc.T("dlg.ok"));
            return null;
        }
    }

    public async Task WriteBytesAsync(StorageFile file, byte[] bytes)
    {
        if (!string.IsNullOrEmpty(file.Path))
        {
            await File.WriteAllBytesAsync(file.Path, bytes);
            return;
        }

        using Stream stream = await file.OpenStreamForWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    private static async Task<byte[]> ReadFileBytesAsync(StorageFile file)
    {
        if (!string.IsNullOrEmpty(file.Path))
        {
            return await File.ReadAllBytesAsync(file.Path);
        }

        IBuffer buffer = await FileIO.ReadBufferAsync(file);
        byte[] bytes = new byte[buffer.Length];
        using var reader = DataReader.FromBuffer(buffer);
        reader.ReadBytes(bytes);
        return bytes;
    }

    // ───────────────────────────── Dialogs and toast ─────────────────────────────

    public Task<bool> ConfirmAsync(string eyebrow, string title, string message, string confirmText, string? cancelText = null)
    {
        return ShowDialogAsync(eyebrow, title, message, confirmText, cancelText ?? Loc.T("dlg.cancel"));
    }

    public async Task AlertAsync(string eyebrow, string title, string message, string? okText = null)
    {
        await ShowDialogAsync(eyebrow, title, message, okText ?? Loc.T("dlg.ok"), cancelText: null);
    }

    private Task<bool> ShowDialogAsync(string eyebrow, string title, string message, string confirmText, string? cancelText)
    {
        _dialogTcs?.TrySetResult(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogTcs = tcs;

        DialogEyebrow.Text = eyebrow;
        DialogEyebrow.Visibility = string.IsNullOrWhiteSpace(eyebrow) ? Visibility.Collapsed : Visibility.Visible;
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        DialogConfirmButton.Content = confirmText;
        DialogCancelButton.Content = cancelText ?? Loc.T("dlg.cancel");
        DialogCancelButton.Visibility = cancelText is null ? Visibility.Collapsed : Visibility.Visible;
        DialogOverlay.Visibility = Visibility.Visible;
        Motion.PopIn(DialogCard, 0, 0.92f, 300);
        (cancelText is not null ? DialogCancelButton : DialogConfirmButton).Focus(FocusState.Programmatic);

        return tcs.Task;
    }

    private void DialogConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        CloseDialog(true);
    }

    private void DialogCancelButton_Click(object sender, RoutedEventArgs e)
    {
        CloseDialog(false);
    }

    private void CloseDialog(bool result)
    {
        DialogOverlay.Visibility = Visibility.Collapsed;
        TaskCompletionSource<bool>? tcs = _dialogTcs;
        _dialogTcs = null;
        tcs?.TrySetResult(result);
    }

    public void ShowToast(string message)
    {
        if (_toastTimer is null)
        {
            return;
        }

        ToastText.Text = message;
        ToastBorder.Visibility = Visibility.Visible;
        Motion.FadeSlideIn(ToastBorder, 0, 0f, 14f, 280);
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
