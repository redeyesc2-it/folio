using System.Collections.ObjectModel;
using System.Globalization;
using Folio.App.Helpers;
using Folio.App.ViewModels;
using Folio.Core.Documents;
using Folio.Core.Exporting;
using Folio.Core.Imaging;
using Folio.Core.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI;

namespace Folio.App.Views;

public sealed partial class EditorView : UserControl
{
    private enum CropDragMode
    {
        None,
        Move,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    private static readonly string[] PenColors = ["#1B1814", "#D9482A", "#2E5F8A", "#4F6B54"];
    private static readonly string[] HighlighterColors = ["#F1C45B", "#F39A7E", "#9CCFA8", "#9CC7E8"];
    private static readonly string[] ColorNameKeys = ["editor.color_ink", "editor.color_vermilion", "editor.color_harbour", "editor.color_moss"];

    private static readonly double[] PenWidths = [0.0032, 0.0052, 0.0090];
    private static readonly double[] HighlighterWidths = [0.040, 0.064, 0.100];

    private readonly MainWindow _host;
    private readonly ObservableCollection<PageItem> _items = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly Dictionary<string, int> _thumbVersions = new();

    private FolioDocument? _document;
    private PageItem? _selected;
    private bool _dirty;
    private int _loadVersion;
    private int _renderVersion;

    private bool _suppressTitle;
    private bool _suppressSelection;
    private bool _suppressInspector;
    private bool _updatingExportUi;

    // Crop state
    private bool _cropMode;
    private CropRect? _cropDraft;
    private CropDragMode _cropDrag;
    private Point _cropDragStartNorm;
    private CropRect? _cropStartRect;

    // Markup state
    private StrokeTool? _activeTool;
    private StrokeTool _preferredTool = StrokeTool.Pen;
    private string _penColor = PenColors[0];
    private string _highlighterColor = HighlighterColors[0];
    private int _sizeIndex = 1;
    private Stroke? _drawingStroke;
    private bool _drawing;

    // Stage state
    private double _visualAspect = 1240.0 / 1754.0;

    // Export state
    private bool _exporting;
    private bool _uploading;
    private ExportFormat _exportFormat = ExportFormat.Pdf;
    private ExportFidelity _exportFidelity = ExportFidelity.High;
    private PdfPageSizeMode _exportPdfSize = PdfPageSizeMode.A4Fit;
    private bool _includeMarkup = true;

    // Localised status state
    private bool _saved = true;
    private string? _saveErrorDetail;
    private bool _stageEmpty;
    private string? _stageErrorDetail;

    public EditorView(MainWindow host)
    {
        _host = host;
        InitializeComponent();

        PageList.ItemsSource = _items;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _saveTimer.Tick += SaveTimer_Tick;

        IncludeMarkupCheck.Checked += IncludeMarkup_Changed;
        IncludeMarkupCheck.Unchecked += IncludeMarkup_Changed;

        Loc.LanguageChanged += OnLanguageChanged;
        SetSaveStatus(saved: true);
        UpdateInspector();
        UpdateDrawHint();
        UpdateMarkupSwatches();
    }

    private void OnLanguageChanged()
    {
        UpdateStripHeader();
        UpdateStageInfo();
        RefreshStageMessage();
        UpdateDrawHint();
        UpdateInspector();
        foreach (PageItem item in _items)
        {
            item.RefreshLanguage();
        }

        ApplySaveStatus();
        if (ExportOverlay.Visibility == Visibility.Visible)
        {
            UpdateExportUi();
        }

        SetUploading(_uploading);
    }

    private void RefreshStageMessage()
    {
        if (StageMessage.Visibility != Visibility.Visible)
        {
            return;
        }

        if (_stageEmpty)
        {
            StageMessage.Text = Loc.T("editor.msg_no_pages");
        }
        else if (_stageErrorDetail is not null)
        {
            StageMessage.Text = Loc.T("editor.msg_no_preview") + "\n" + _stageErrorDetail;
        }
    }

    // ───────────────────────────── Loading and lifecycle ─────────────────────────────

    public async Task LoadAsync(FolioDocument document, int startIndex = 0)
    {
        _loadVersion++;
        _saveTimer.Stop();
        _dirty = false;
        _exporting = false;
        ExportOverlay.Visibility = Visibility.Collapsed;

        _document = document;
        _selected = null;
        _renderVersion++;
        _thumbVersions.Clear();
        // Every folio opens with markup disarmed so a stray click never marks a scan.
        _activeTool = null;
        _preferredTool = StrokeTool.Pen;
        CancelInteractions();

        _suppressTitle = true;
        TitleBox.Text = document.Title;
        _suppressTitle = false;

        _suppressSelection = true;
        _items.Clear();
        foreach (var page in document.Pages)
        {
            _items.Add(new PageItem(page));
        }

        RenumberItems();
        UpdateStripHeader();
        if (_items.Count > 0)
        {
            int index = Math.Clamp(startIndex, 0, _items.Count - 1);
            PageList.SelectedIndex = index;
            _selected = _items[index];
        }
        else
        {
            PageList.SelectedIndex = -1;
        }

        _suppressSelection = false;

        SetSaveStatus(saved: true);
        CancelInteractions();
        UpdateInspector();
        UpdateDrawHint();

        if (_selected is null)
        {
            ShowEmptyStage();
            return;
        }

        PageList.ScrollIntoView(_selected);
        await RenderStageAsync();
        _ = RefreshAllThumbnailsAsync(document);
    }

    public async Task NotifyPagesAppendedAsync(IReadOnlyList<PageDocument> addedPages)
    {
        if (_document is null || addedPages.Count == 0)
        {
            return;
        }

        _suppressSelection = true;
        PageItem? last = null;
        foreach (var page in addedPages)
        {
            last = new PageItem(page);
            _items.Add(last);
        }

        RenumberItems();
        UpdateStripHeader();
        int targetIndex = _items.Count - 1;
        PageList.SelectedIndex = targetIndex;
        _suppressSelection = false;

        if (last is null)
        {
            return;
        }

        _selected = last;
        CancelInteractions();
        UpdateInspector();
        UpdateDrawHint();
        PageList.ScrollIntoView(last);

        _ = RefreshThumbnailAsync(last, _document);
        await RenderStageAsync();
    }

    public Task FlushAsync()
    {
        _saveTimer.Stop();
        CancelInteractions();
        SaveNow();
        return Task.CompletedTask;
    }

    public void SaveOnClose()
    {
        _saveTimer.Stop();
        if (_document is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_document.Title))
        {
            _document.Title = DocumentStore.CreateDefaultTitle();
        }

        try
        {
            _host.Store.Save(_document);
            _dirty = false;
        }
        catch
        {
            // Closing the window should never be blocked by a last-moment save failure.
        }
    }

    private async Task RefreshAllThumbnailsAsync(FolioDocument document)
    {
        var snapshot = _items.ToList();
        await Task.WhenAll(snapshot.Select(item => RefreshThumbnailAsync(item, document)));
    }

    private async Task RefreshThumbnailAsync(PageItem item, FolioDocument document)
    {
        string key = item.Page.Id;
        int token = _thumbVersions.TryGetValue(key, out int previous) ? previous + 1 : 1;
        _thumbVersions[key] = token;

        try
        {
            byte[]? png = await Task.Run(() =>
            {
                byte[] source = _host.Store.ReadPageSource(document, item.Page);
                return _host.Renderer.RenderPng(source, item.Page, PageRenderer.DefaultThumbnailMaxEdge);
            });

            if (!IsCurrentThumb(document, key, token, item))
            {
                return;
            }

            var image = await ImageUtil.FromBytesAsync(png);
            if (!IsCurrentThumb(document, key, token, item) || image is null)
            {
                return;
            }

            item.Thumbnail = image;
        }
        catch
        {
            // A missing or unreadable page simply keeps its placeholder cover.
        }
    }

    private bool IsCurrentThumb(FolioDocument document, string key, int token, PageItem item)
    {
        if (!ReferenceEquals(document, _document))
        {
            return false;
        }

        return _thumbVersions.TryGetValue(key, out int latest) && latest == token && _items.Contains(item);
    }

    private void RenumberItems()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            _items[i].SetNumber(i + 1);
        }
    }

    private void UpdateStripHeader()
    {
        StripCountText.Text = _items.Count == 1 ? Loc.T("editor.pages_one") : Loc.F("editor.pages_many", _items.Count);
    }

    // ───────────────────────────── Stage rendering ─────────────────────────────

    private async Task RenderStageAsync()
    {
        var document = _document;
        var item = _selected;
        if (document is null || item is null)
        {
            ShowEmptyStage();
            return;
        }

        int version = ++_renderVersion;
        PageDocument page = item.Page;

        PageDocument visual;
        if (_cropMode)
        {
            visual = new PageDocument
            {
                Id = page.Id,
                OriginalWidth = page.OriginalWidth,
                OriginalHeight = page.OriginalHeight,
                SourceDpi = page.SourceDpi,
                Rotation = page.Rotation,
                Crop = null,
                Filter = page.Filter,
            };
            foreach (var stroke in page.Strokes)
            {
                visual.Strokes.Add(stroke.Clone());
            }
        }
        else
        {
            visual = page;
        }

        Task<byte[]> renderTask = Task.Run(() =>
        {
            byte[] source = _host.Store.ReadPageSource(document, page);
            return _host.Renderer.RenderPng(source, visual, PageRenderer.DefaultPreviewMaxEdge);
        });

        Task finished = await Task.WhenAny(renderTask, Task.Delay(120));
        if (finished != renderTask)
        {
            StageBusy.Visibility = Visibility.Visible;
            StageBusy.IsActive = true;
        }

        try
        {
            byte[] png = await renderTask;
            if (version != _renderVersion || !ReferenceEquals(document, _document) || !ReferenceEquals(item, _selected))
            {
                return;
            }

            var image = await ImageUtil.FromBytesAsync(png);
            if (version != _renderVersion || !ReferenceEquals(document, _document) || !ReferenceEquals(item, _selected))
            {
                return;
            }

            if (image is null)
            {
                throw new InvalidOperationException("The preview image could not be decoded.");
            }

            StageImage.Source = image;
            StageImage.Visibility = Visibility.Visible;
            CanvasHost.Visibility = Visibility.Visible;
            ShadowBorder.Visibility = Visibility.Visible;
            StageMessage.Visibility = Visibility.Collapsed;
            _stageEmpty = false;
            _stageErrorDetail = null;

            if (_cropMode && _cropDraft is not null)
            {
                bool swapped = page.NormalizedRotation is 90 or 270;
                int fullWidth = swapped ? page.OriginalHeight : page.OriginalWidth;
                int fullHeight = swapped ? page.OriginalWidth : page.OriginalHeight;
                _visualAspect = (double)Math.Max(1, fullWidth) / Math.Max(1, fullHeight);
            }
            else
            {
                var size = page.GetOutputPixelSize();
                _visualAspect = (double)size.Width / Math.Max(1, size.Height);
            }

            ClearCropVisualsIfNeeded();
            ApplyStageLayout();
            if (_cropMode)
            {
                UpdateCropOverlay();
            }

            UpdateStageInfo();
        }
        catch (Exception ex)
        {
            if (version == _renderVersion)
            {
                StageImage.Source = null;
                CanvasHost.Visibility = Visibility.Collapsed;
                ShadowBorder.Visibility = Visibility.Collapsed;
                ShowStageError(ex.Message);
            }
        }
        finally
        {
            if (version == _renderVersion)
            {
                StageBusy.IsActive = false;
                StageBusy.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void ShowEmptyStage()
    {
        CanvasHost.Visibility = Visibility.Collapsed;
        ShadowBorder.Visibility = Visibility.Collapsed;
        StageInfoPill.Visibility = Visibility.Collapsed;
        StageBusy.IsActive = false;
        StageBusy.Visibility = Visibility.Collapsed;
        ShowEmptyMessage();
    }

    private void ShowEmptyMessage()
    {
        _stageEmpty = true;
        _stageErrorDetail = null;
        StageMessage.Text = Loc.T("editor.msg_no_pages");
        StageMessage.Visibility = Visibility.Visible;
    }

    private void ShowStageError(string detail)
    {
        _stageEmpty = false;
        _stageErrorDetail = detail;
        StageMessage.Text = Loc.T("editor.msg_no_preview") + "\n" + detail;
        StageMessage.Visibility = Visibility.Visible;
    }

    private void ClearCropVisualsIfNeeded()
    {
        if (!_cropMode)
        {
            SetCropVisualsVisible(false);
        }
    }

    private void StageArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyStageLayout();
    }

    private void ApplyStageLayout()
    {
        if (_selected is null || CanvasHost.Visibility != Visibility.Visible)
        {
            return;
        }

        double areaWidth = StageArea.ActualWidth;
        double areaHeight = StageArea.ActualHeight;
        if (areaWidth < 40 || areaHeight < 40)
        {
            return;
        }

        double availableWidth = Math.Max(80, areaWidth - 52);
        double availableHeight = Math.Max(80, areaHeight - 82);
        double aspect = double.IsNaN(_visualAspect) || _visualAspect <= 0 ? 0.707 : _visualAspect;

        double width = availableWidth;
        double height = width / aspect;
        if (height > availableHeight)
        {
            height = availableHeight;
            width = height * aspect;
        }

        width = Math.Max(60, Math.Floor(width));
        height = Math.Max(60, Math.Floor(height));

        CanvasHost.Width = width;
        CanvasHost.Height = height;

        // A soft offset plate gives the page a hint of paper lift on the dark stage.
        ShadowBorder.Width = width;
        ShadowBorder.Height = height;
        ShadowBorder.Margin = new Thickness(14, 16, 0, 18);
        ShadowBorder.Visibility = _selected is null ? Visibility.Collapsed : Visibility.Visible;

        if (_cropMode)
        {
            UpdateCropOverlay();
        }
    }

    private void UpdateStageInfo()
    {
        if (_selected is null || _document is null)
        {
            StageInfoPill.Visibility = Visibility.Collapsed;
            return;
        }

        PageDocument page = _selected.Page;
        bool swapped = page.NormalizedRotation is 90 or 270;
        int fullWidth = swapped ? page.OriginalHeight : page.OriginalWidth;
        int fullHeight = swapped ? page.OriginalWidth : page.OriginalHeight;

        int width;
        int height;
        if (_cropMode && _cropDraft is not null)
        {
            CropRect crop = _cropDraft.Normalized();
            width = Math.Max(1, (int)Math.Round(fullWidth * crop.Width));
            height = Math.Max(1, (int)Math.Round(fullHeight * crop.Height));
            StagePageText.Text = Loc.F("editor.cropping_page", _selected.Number.ToString("00", CultureInfo.InvariantCulture));
        }
        else
        {
            var size = page.GetOutputPixelSize();
            width = size.Width;
            height = size.Height;
            StagePageText.Text = Loc.F(
                "editor.page_of",
                _selected.Number.ToString("00", CultureInfo.InvariantCulture),
                _items.Count.ToString("00", CultureInfo.InvariantCulture));
        }

        StageDimsText.Text = $"{width} × {height} px";
        StageInfoPill.Visibility = Visibility.Visible;
    }

    // ───────────────────────────── Selection ─────────────────────────────

    private async void PageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        if (PageList.SelectedItem is not PageItem item)
        {
            return;
        }

        if (ReferenceEquals(item, _selected))
        {
            return;
        }

        _selected = item;
        CancelInteractions();
        UpdateInspector();
        UpdateDrawHint();
        await RenderStageAsync();
    }

    private async void PageList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (_document is null)
        {
            return;
        }

        await SyncOrderFromViewAsync();
    }

    private async Task SyncOrderFromViewAsync()
    {
        if (_document is null)
        {
            return;
        }

        var viewItems = PageList.Items.OfType<PageItem>().ToList();
        if (viewItems.Count != _document.Pages.Count || viewItems.Count == 0)
        {
            return;
        }

        // Keep the bound collection in step with what the list is showing.
        if (viewItems.Count == _items.Count && !viewItems.SequenceEqual(_items))
        {
            _suppressSelection = true;
            for (int i = 0; i < viewItems.Count; i++)
            {
                int oldIndex = _items.IndexOf(viewItems[i]);
                if (oldIndex >= 0 && oldIndex != i)
                {
                    _items.Move(oldIndex, i);
                }
            }

            _suppressSelection = false;
        }

        var newOrder = viewItems.Select(v => v.Page).ToList();
        bool changed = !_document.Pages.SequenceEqual(newOrder);
        if (changed)
        {
            _document.Pages.Clear();
            _document.Pages.AddRange(newOrder);
            RenumberItems();
            UpdateStageInfo();
            UpdateInspector();
            if (_selected is not null)
            {
                _suppressSelection = true;
                PageList.SelectedItem = _selected;
                _suppressSelection = false;
            }

            QueueAutosave();
            await SaveNowAsync();
        }
    }

    // ───────────────────────────── Crop ─────────────────────────────

    private async void CropButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _document is null)
        {
            return;
        }

        if (_cropMode)
        {
            await ExitCropModeAsync(keepCrop: false);
            return;
        }

        _cropMode = true;
        _cropDraft = _selected.Page.Crop?.Clone() ?? new CropRect(0.04, 0.04, 0.92, 0.92);
        _cropDrag = CropDragMode.None;
        _cropStartRect = null;
        ClearDrawingPreview();
        CropBar.Visibility = Visibility.Visible;
        UpdateInspector();
        UpdateDrawHint();
        await RenderStageAsync();
        UpdateStageInfo();
    }

    private async void CropCancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_cropMode)
        {
            return;
        }

        await ExitCropModeAsync(keepCrop: false);
    }

    private async void CropApply_Click(object sender, RoutedEventArgs e)
    {
        if (!_cropMode || _selected is null || _document is null || _cropDraft is null)
        {
            return;
        }

        CropRect draft = _cropDraft.Normalized();
        _cropMode = false;
        _cropDraft = null;
        _cropDrag = CropDragMode.None;
        _cropStartRect = null;
        CropBar.Visibility = Visibility.Collapsed;
        SetCropVisualsVisible(false);
        PageTransforms.ApplyCrop(_selected.Page, draft.IsFullFrame ? null : draft);
        await ApplyEditAsync();
    }

    private async Task ExitCropModeAsync(bool keepCrop)
    {
        _cropMode = false;
        _cropDraft = null;
        _cropDrag = CropDragMode.None;
        _cropStartRect = null;
        CropBar.Visibility = Visibility.Collapsed;
        SetCropVisualsVisible(false);
        UpdateInspector();
        UpdateDrawHint();
        await RenderStageAsync();
        UpdateStageInfo();
    }

    private void SetCropVisualsVisible(bool visible)
    {
        Visibility state = visible ? Visibility.Visible : Visibility.Collapsed;
        CropDimTop.Visibility = state;
        CropDimBottom.Visibility = state;
        CropDimLeft.Visibility = state;
        CropDimRight.Visibility = state;
        CropSelection.Visibility = state;
        CropHandleTL.Visibility = state;
        CropHandleTR.Visibility = state;
        CropHandleBL.Visibility = state;
        CropHandleBR.Visibility = state;
    }

    private void UpdateCropOverlay()
    {
        if (!_cropMode || _cropDraft is null || _selected is null || CanvasHost.Visibility != Visibility.Visible)
        {
            SetCropVisualsVisible(false);
            return;
        }

        if (!GetCanvasSize(out double width, out double height) || width < 20 || height < 20)
        {
            return;
        }

        CropRect crop = _cropDraft.Normalized();
        double x = crop.X * width;
        double y = crop.Y * height;
        double cropWidth = crop.Width * width;
        double cropHeight = crop.Height * height;
        double right = x + cropWidth;
        double bottom = y + cropHeight;

        PlaceRect(CropDimTop, 0, 0, width, y);
        PlaceRect(CropDimBottom, 0, bottom, width, height - bottom);
        PlaceRect(CropDimLeft, 0, y, x, cropHeight);
        PlaceRect(CropDimRight, right, y, width - right, cropHeight);

        PlaceRect(CropSelection, x, y, cropWidth, cropHeight);

        const double handle = 16;
        Canvas.SetLeft(CropHandleTL, x - handle / 2);
        Canvas.SetTop(CropHandleTL, y - handle / 2);
        Canvas.SetLeft(CropHandleTR, right - handle / 2);
        Canvas.SetTop(CropHandleTR, y - handle / 2);
        Canvas.SetLeft(CropHandleBL, x - handle / 2);
        Canvas.SetTop(CropHandleBL, bottom - handle / 2);
        Canvas.SetLeft(CropHandleBR, right - handle / 2);
        Canvas.SetTop(CropHandleBR, bottom - handle / 2);

        SetCropVisualsVisible(true);
    }

    private static void PlaceRect(FrameworkElement element, double left, double top, double width, double height)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        element.Width = Math.Max(0, width);
        element.Height = Math.Max(0, height);
    }

    private CropDragMode HitTestCrop(Point position, double width, double height, CropRect crop)
    {
        double left = crop.X * width;
        double top = crop.Y * height;
        double right = (crop.X + crop.Width) * width;
        double bottom = (crop.Y + crop.Height) * height;

        (CropDragMode Mode, double X, double Y)[] corners =
        [
            (CropDragMode.TopLeft, left, top),
            (CropDragMode.TopRight, right, top),
            (CropDragMode.BottomLeft, left, bottom),
            (CropDragMode.BottomRight, right, bottom),
        ];

        CropDragMode best = CropDragMode.None;
        double bestDistance = 21 * 21;
        foreach (var corner in corners)
        {
            double dx = position.X - corner.X;
            double dy = position.Y - corner.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = corner.Mode;
            }
        }

        if (best != CropDragMode.None)
        {
            return best;
        }

        return position.X >= left && position.X <= right && position.Y >= top && position.Y <= bottom
            ? CropDragMode.Move
            : CropDragMode.None;
    }

    private void ApplyCropDrag(double dx, double dy, double width, double height)
    {
        if (_cropStartRect is null || _cropDraft is null)
        {
            return;
        }

        CropRect start = _cropStartRect;
        double minWidth = Math.Max(0.05, 44.0 / Math.Max(1, width));
        double minHeight = Math.Max(0.05, 44.0 / Math.Max(1, height));
        double left = start.X;
        double top = start.Y;
        double right = start.X + start.Width;
        double bottom = start.Y + start.Height;

        switch (_cropDrag)
        {
            case CropDragMode.Move:
                double newX = Math.Clamp(start.X + dx, 0, 1 - start.Width);
                double newY = Math.Clamp(start.Y + dy, 0, 1 - start.Height);
                _cropDraft = new CropRect(newX, newY, start.Width, start.Height);
                return;

            case CropDragMode.TopLeft:
                left = Math.Clamp(start.X + dx, 0, right - minWidth);
                top = Math.Clamp(start.Y + dy, 0, bottom - minHeight);
                break;

            case CropDragMode.TopRight:
                right = Math.Clamp(start.X + start.Width + dx, left + minWidth, 1);
                top = Math.Clamp(start.Y + dy, 0, bottom - minHeight);
                break;

            case CropDragMode.BottomLeft:
                left = Math.Clamp(start.X + dx, 0, right - minWidth);
                bottom = Math.Clamp(start.Y + start.Height + dy, top + minHeight, 1);
                break;

            case CropDragMode.BottomRight:
                right = Math.Clamp(start.X + start.Width + dx, left + minWidth, 1);
                bottom = Math.Clamp(start.Y + start.Height + dy, top + minHeight, 1);
                break;
        }

        _cropDraft = new CropRect(left, top, right - left, bottom - top);
    }

    // ───────────────────────────── Stage pointer input ─────────────────────────────

    private void CanvasHost_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_selected is null || _document is null || CanvasHost.Visibility != Visibility.Visible)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(CanvasHost);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!GetCanvasSize(out double width, out double height) || width < 10 || height < 10)
        {
            return;
        }

        Point position = point.Position;
        if (position.X < 0 || position.Y < 0 || position.X > width || position.Y > height)
        {
            return;
        }

        if (_cropMode && _cropDraft is not null)
        {
            CropDragMode hit = HitTestCrop(position, width, height, _cropDraft);
            if (hit == CropDragMode.None)
            {
                return;
            }

            _cropDrag = hit;
            _cropStartRect = _cropDraft.Clone();
            _cropDragStartNorm = new Point(Math.Clamp(position.X / width, 0, 1), Math.Clamp(position.Y / height, 0, 1));
            CanvasHost.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        if (_activeTool is StrokeTool tool && !_cropMode)
        {
            _drawing = true;
            _drawingStroke = new Stroke
            {
                Tool = tool,
                Color = tool == StrokeTool.Highlighter ? _highlighterColor : _penColor,
                Width = CurrentStrokeWidth(),
            };

            AddStrokePoint(position, width, height);
            UpdateLiveStrokePreview();
            CanvasHost.CapturePointer(e.Pointer);
            e.Handled = true;
        }
    }

    private void CanvasHost_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!GetCanvasSize(out double width, out double height) || width < 10 || height < 10)
        {
            return;
        }

        Point position = e.GetCurrentPoint(CanvasHost).Position;

        if (_cropDrag != CropDragMode.None && _cropStartRect is not null && _cropMode)
        {
            double nx = Math.Clamp(position.X / width, 0, 1);
            double ny = Math.Clamp(position.Y / height, 0, 1);
            ApplyCropDrag(nx - _cropDragStartNorm.X, ny - _cropDragStartNorm.Y, width, height);
            UpdateCropOverlay();
            UpdateStageInfo();
            e.Handled = true;
            return;
        }

        if (_drawing && _drawingStroke is not null)
        {
            AddStrokePoint(position, width, height);
            UpdateLiveStrokePreview();
            e.Handled = true;
        }
    }

    private void CanvasHost_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_cropDrag != CropDragMode.None)
        {
            _cropDrag = CropDragMode.None;
            _cropStartRect = null;
            CanvasHost.ReleasePointerCapture(e.Pointer);
            UpdateCropOverlay();
            UpdateStageInfo();
            e.Handled = true;
            return;
        }

        if (_drawing && _drawingStroke is not null)
        {
            Stroke finished = _drawingStroke;
            _drawing = false;
            _drawingStroke = null;
            CanvasHost.ReleasePointerCapture(e.Pointer);
            ClearDrawingPreview();
            _ = CommitStrokeAsync(finished);
            e.Handled = true;
        }
    }

    private void CanvasHost_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        CancelPointerAction(restoreCrop: true);
    }

    private void CanvasHost_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_cropDrag != CropDragMode.None || _drawing)
        {
            CancelPointerAction(restoreCrop: false);
        }
    }

    private void CancelPointerAction(bool restoreCrop)
    {
        _cropDrag = CropDragMode.None;
        if (restoreCrop && _cropMode && _cropStartRect is not null && _cropDraft is not null)
        {
            _cropDraft = _cropStartRect.Clone();
            UpdateCropOverlay();
            UpdateStageInfo();
        }

        _cropStartRect = null;
        _drawing = false;
        _drawingStroke = null;
        ClearDrawingPreview();
    }

    private async Task CommitStrokeAsync(Stroke stroke)
    {
        if (_selected is null || _document is null || stroke.Points.Count == 0)
        {
            return;
        }

        _selected.Page.Strokes.Add(stroke);
        await ApplyEditAsync();
    }

    private void AddStrokePoint(Point position, double width, double height)
    {
        if (_drawingStroke is null)
        {
            return;
        }

        double normalizedX = Math.Clamp(position.X / width, 0, 1);
        double normalizedY = Math.Clamp(position.Y / height, 0, 1);

        if (_drawingStroke.Points.Count > 0)
        {
            NormalizedPoint last = _drawingStroke.Points[^1];
            double dx = (normalizedX - last.X) * width;
            double dy = (normalizedY - last.Y) * height;
            if (dx * dx + dy * dy < 4.0)
            {
                return;
            }
        }

        _drawingStroke.Points.Add(new NormalizedPoint(Math.Round(normalizedX, 5), Math.Round(normalizedY, 5)));
    }

    private void UpdateLiveStrokePreview()
    {
        if (_drawingStroke is null || _drawingStroke.Points.Count == 0)
        {
            ClearDrawingPreview();
            return;
        }

        if (!GetCanvasSize(out double width, out double height) || width < 10 || height < 10)
        {
            return;
        }

        double thickness = Math.Max(2.0, _drawingStroke.Width * Math.Min(width, height));
        Color color = ColorFromHex(_drawingStroke.Color);
        bool highlighter = _drawingStroke.Tool == StrokeTool.Highlighter;
        double opacity = highlighter ? 0.46 : 0.92;

        if (_drawingStroke.Points.Count == 1)
        {
            NormalizedPoint only = _drawingStroke.Points[0];
            LineVisibility(LiveStrokeLine, false);
            LiveStrokeDot.Fill = new SolidColorBrush(color);
            LiveStrokeDot.Opacity = opacity;
            LiveStrokeDot.Width = thickness;
            LiveStrokeDot.Height = thickness;
            Canvas.SetLeft(LiveStrokeDot, only.X * width - thickness / 2);
            Canvas.SetTop(LiveStrokeDot, only.Y * height - thickness / 2);
            LiveStrokeDot.Visibility = Visibility.Visible;
            return;
        }

        LiveStrokeDot.Visibility = Visibility.Collapsed;
        var points = new PointCollection();
        foreach (NormalizedPoint p in _drawingStroke.Points)
        {
            points.Add(new Point(p.X * width, p.Y * height));
        }

        LiveStrokeLine.Points = points;
        LiveStrokeLine.Stroke = new SolidColorBrush(color);
        LiveStrokeLine.StrokeThickness = thickness;
        LiveStrokeLine.Opacity = opacity;
        LiveStrokeLine.Visibility = Visibility.Visible;
    }

    private static void LineVisibility(UIElement element, bool visible)
    {
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearDrawingPreview()
    {
        if (LiveStrokeLine is null || LiveStrokeDot is null)
        {
            return;
        }

        LiveStrokeLine.Points = new PointCollection();
        LiveStrokeLine.Visibility = Visibility.Collapsed;
        LiveStrokeDot.Visibility = Visibility.Collapsed;
    }

    private bool GetCanvasSize(out double width, out double height)
    {
        width = double.IsNaN(CanvasHost.Width) ? CanvasHost.ActualWidth : CanvasHost.Width;
        height = double.IsNaN(CanvasHost.Height) ? CanvasHost.ActualHeight : CanvasHost.Height;
        if (width <= 0)
        {
            width = CanvasHost.ActualWidth;
        }

        if (height <= 0)
        {
            height = CanvasHost.ActualHeight;
        }

        return width > 0 && height > 0;
    }

    // ───────────────────────────── Inspector actions ─────────────────────────────

    private async Task ApplyEditAsync(bool refreshThumbnail = true)
    {
        if (_selected is null || _document is null)
        {
            return;
        }

        _selected.RefreshFromPage();
        UpdateInspector();
        UpdateDrawHint();
        QueueAutosave();
        await RenderStageAsync();
        if (refreshThumbnail)
        {
            await RefreshThumbnailAsync(_selected, _document);
        }
    }

    private async void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _cropMode)
        {
            return;
        }

        PageFilter filter = ReferenceEquals(sender, FinishClean) ? PageFilter.Clean
            : ReferenceEquals(sender, FinishGray) ? PageFilter.Gray
            : ReferenceEquals(sender, FinishInk) ? PageFilter.Ink
            : PageFilter.Original;

        if (_selected.Page.Filter == filter)
        {
            UpdateInspector();
            return;
        }

        _selected.Page.Filter = filter;
        await ApplyEditAsync();
    }

    private async void RotateLeftButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _cropMode)
        {
            return;
        }

        PageTransforms.RotateCounterClockwise(_selected.Page);
        await ApplyEditAsync();
    }

    private async void RotateRightButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _cropMode)
        {
            return;
        }

        PageTransforms.RotateClockwise(_selected.Page);
        await ApplyEditAsync();
    }

    private async void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _document is null || _cropMode)
        {
            return;
        }

        if (!_selected.Page.IsEdited)
        {
            return;
        }

        bool confirmed = await _host.ConfirmAsync(
            Loc.T("editor.reset_title"),
            Loc.F("editor.reset_q", _selected.Number.ToString("00", CultureInfo.InvariantCulture)),
            Loc.T("editor.reset_msg"),
            Loc.T("editor.reset_confirm"));
        if (!confirmed || _selected is null)
        {
            return;
        }

        PageTransforms.ResetEdits(_selected.Page);
        await ApplyEditAsync();
    }

    private void MarkupTool_Click(object sender, RoutedEventArgs e)
    {
        if (_cropMode)
        {
            UpdateInspector();
            return;
        }

        if (ReferenceEquals(sender, MarkupNone))
        {
            _activeTool = null;
        }
        else if (ReferenceEquals(sender, MarkupHighlight))
        {
            _activeTool = StrokeTool.Highlighter;
            _preferredTool = StrokeTool.Highlighter;
        }
        else
        {
            _activeTool = StrokeTool.Pen;
            _preferredTool = StrokeTool.Pen;
        }

        UpdateInspector();
        UpdateDrawHint();
    }

    private void Size_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, SizeFine))
        {
            _sizeIndex = 0;
        }
        else if (ReferenceEquals(sender, SizeBold))
        {
            _sizeIndex = 2;
        }
        else
        {
            _sizeIndex = 1;
        }

        UpdateInspector();
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string hex })
        {
            return;
        }

        if (_activeTool is null)
        {
            _activeTool = _preferredTool;
        }

        if (_activeTool == StrokeTool.Highlighter)
        {
            _highlighterColor = hex;
        }
        else
        {
            _penColor = hex;
        }

        UpdateInspector();
        UpdateDrawHint();
    }

    private async void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Page.Strokes.Count == 0 || _cropMode)
        {
            return;
        }

        _selected.Page.Strokes.RemoveAt(_selected.Page.Strokes.Count - 1);
        await ApplyEditAsync();
    }

    private async void ClearMarkupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _selected.Page.Strokes.Count == 0 || _cropMode)
        {
            return;
        }

        bool confirmed = await _host.ConfirmAsync(
            Loc.T("editor.clear_title"),
            Loc.F("editor.clear_q", _selected.Number.ToString("00", CultureInfo.InvariantCulture)),
            Loc.T("editor.clear_msg"),
            Loc.T("editor.clear_confirm"));
        if (!confirmed || _selected is null || _cropMode)
        {
            return;
        }

        _selected.Page.Strokes.Clear();
        await ApplyEditAsync();
    }

    private double CurrentStrokeWidth()
    {
        int index = Math.Clamp(_sizeIndex, 0, 2);
        return (_activeTool ?? StrokeTool.Pen) == StrokeTool.Highlighter ? HighlighterWidths[index] : PenWidths[index];
    }

    private void UpdateMarkupSwatches()
    {
        StrokeTool tool = _activeTool ?? _preferredTool;
        string[] colors = tool == StrokeTool.Highlighter ? HighlighterColors : PenColors;
        string selected = tool == StrokeTool.Highlighter ? _highlighterColor : _penColor;
        ToggleButton[] buttons = [Swatch1, Swatch2, Swatch3, Swatch4];

        for (int i = 0; i < buttons.Length; i++)
        {
            string hex = colors[i];
            buttons[i].Background = new SolidColorBrush(ColorFromHex(hex));
            buttons[i].Tag = hex;
            buttons[i].IsChecked = string.Equals(hex, selected, StringComparison.OrdinalIgnoreCase);
            string colorName = Loc.T(ColorNameKeys[i]);
            ToolTipService.SetToolTip(buttons[i], colorName);
            AutomationProperties.SetName(buttons[i], colorName);
        }
    }

    private void UpdateDrawHint()
    {
        if (_cropMode || _activeTool is null)
        {
            DrawHint.Visibility = Visibility.Collapsed;
            return;
        }

        DrawHintText.Text = _activeTool == StrokeTool.Highlighter
            ? Loc.T("editor.hint_highlighter")
            : Loc.T("editor.hint_pen");
        DrawHint.Visibility = Visibility.Visible;
    }

    private void UpdateInspector()
    {
        if (_suppressInspector)
        {
            return;
        }

        _suppressInspector = true;
        try
        {
            PageItem? item = _selected;
            PageDocument? page = item?.Page;
            bool hasPage = item is not null && page is not null;

            SetInteractive(FinishPanel, hasPage && !_cropMode);
            SetInteractive(FramePanel, hasPage && !_cropMode);
            SetInteractive(MarkupPanel, hasPage && !_cropMode);
            SetInteractive(PagePanel, hasPage && !_cropMode);

            if (!hasPage || page is null || item is null)
            {
                FinishOriginal.IsChecked = false;
                FinishClean.IsChecked = false;
                FinishGray.IsChecked = false;
                FinishInk.IsChecked = false;
                CropButton.IsChecked = false;
                MarkupNone.IsChecked = false;
                MarkupPen.IsChecked = false;
                MarkupHighlight.IsChecked = false;
                UndoButton.IsEnabled = false;
                ClearMarkupButton.IsEnabled = false;
                PageLabelText.Text = Loc.T("editor.no_page");
                PageDimsText.Text = string.Empty;
                return;
            }

            FinishOriginal.IsChecked = page.Filter == PageFilter.Original;
            FinishClean.IsChecked = page.Filter == PageFilter.Clean;
            FinishGray.IsChecked = page.Filter == PageFilter.Gray;
            FinishInk.IsChecked = page.Filter == PageFilter.Ink;

            CropButton.IsChecked = _cropMode;

            MarkupNone.IsChecked = _activeTool is null;
            MarkupPen.IsChecked = _activeTool == StrokeTool.Pen;
            MarkupHighlight.IsChecked = _activeTool == StrokeTool.Highlighter;

            SizeFine.IsChecked = _sizeIndex == 0;
            SizeMedium.IsChecked = _sizeIndex == 1;
            SizeBold.IsChecked = _sizeIndex == 2;

            UndoButton.IsEnabled = page.Strokes.Count > 0;
            ClearMarkupButton.IsEnabled = page.Strokes.Count > 0;

            int index = _items.IndexOf(item);
            MoveEarlierButton.IsEnabled = index > 0;
            MoveLaterButton.IsEnabled = index >= 0 && index < _items.Count - 1;
            DeletePageButton.IsEnabled = true;

            PageLabelText.Text = Loc.F(
                "editor.inspector_page",
                item.Number.ToString("00", CultureInfo.InvariantCulture),
                _items.Count.ToString("00", CultureInfo.InvariantCulture));
            var size = page.GetOutputPixelSize();
            string source = page.SourceDpi > 0 ? $" · {page.SourceDpi} dpi" : string.Empty;
            PageDimsText.Text = $"{size.Width} × {size.Height} px{source}";
        }
        finally
        {
            _suppressInspector = false;
        }

        UpdateMarkupSwatches();
    }

    private static void SetInteractive(UIElement element, bool interactive)
    {
        element.IsHitTestVisible = interactive;
        element.Opacity = interactive ? 1 : 0.48;
    }

    // ───────────────────────────── Page actions ─────────────────────────────

    private async void MoveEarlierButton_Click(object sender, RoutedEventArgs e)
    {
        await MoveSelectedAsync(-1);
    }

    private async void MoveLaterButton_Click(object sender, RoutedEventArgs e)
    {
        await MoveSelectedAsync(1);
    }

    private async Task MoveSelectedAsync(int offset)
    {
        if (_selected is null || _document is null || _cropMode)
        {
            return;
        }

        PageDocument page = _selected.Page;
        int from = _document.Pages.IndexOf(page);
        if (from < 0)
        {
            return;
        }

        int to = from + offset;
        if (to < 0 || to >= _document.Pages.Count)
        {
            return;
        }

        _suppressSelection = true;
        bool moved = PageOrder.Move(_document.Pages, page, offset);
        if (moved)
        {
            _items.Move(from, to);
            RenumberItems();
            PageList.SelectedIndex = to;
        }

        _suppressSelection = false;

        if (!moved)
        {
            return;
        }

        UpdateInspector();
        UpdateStageInfo();
        PageList.ScrollIntoView(_selected);
        QueueAutosave();
        await SaveNowAsync();
    }

    private async void DeletePageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _document is null || _cropMode)
        {
            return;
        }

        int index = _items.IndexOf(_selected);
        if (index < 0)
        {
            return;
        }

        PageDocument page = _selected.Page;
        if (_document.Pages.Count == 1)
        {
            string folioId = _document.Id;
            string title = string.IsNullOrWhiteSpace(_document.Title) ? Loc.T("editor.this_folio") : $"\u201c{_document.Title.Trim()}\u201d";
            bool confirmed = await _host.ConfirmAsync(
                Loc.T("editor.delete_folio_title"),
                Loc.T("editor.delete_folio_q"),
                Loc.F("editor.delete_folio_only_msg", title),
                Loc.T("editor.delete_folio_confirm"));
            if (!confirmed || _document is null)
            {
                return;
            }

            _saveTimer.Stop();
            _dirty = false;
            _loadVersion++;
            _renderVersion++;
            _selected = null;
            _document = null;

            _suppressSelection = true;
            _items.Clear();
            PageList.SelectedIndex = -1;
            _suppressSelection = false;

            CancelInteractions();
            UpdateInspector();
            UpdateDrawHint();
            ShowEmptyStage();
            await _host.DeleteFolioAsync(folioId, fromEditor: true);
            return;
        }

        bool remove = await _host.ConfirmAsync(
            Loc.T("editor.remove_page_title"),
            Loc.F("editor.remove_page_q", _selected.Number.ToString("00", CultureInfo.InvariantCulture)),
            Loc.T("editor.remove_page_msg"),
            Loc.T("editor.remove_page_confirm"));
        if (!remove || _selected is null || _document is null || _cropMode)
        {
            return;
        }

        int newIndex = Math.Min(index, _document.Pages.Count - 2);
        _suppressSelection = true;
        _document.Pages.Remove(page);
        _items.Remove(_selected);
        _selected = null;
        RenumberItems();
        UpdateStripHeader();
        PageList.SelectedIndex = newIndex;
        _suppressSelection = false;

        _selected = _items[newIndex];
        CancelInteractions();
        UpdateInspector();
        UpdateDrawHint();
        PageList.ScrollIntoView(_selected);

        _ = RefreshThumbnailAsync(_selected, _document);
        QueueAutosave();
        await SaveNowAsync();
        await RenderStageAsync();
    }

    private void CancelInteractions()
    {
        _cropMode = false;
        _cropDraft = null;
        _cropDrag = CropDragMode.None;
        _cropStartRect = null;
        CropBar.Visibility = Visibility.Collapsed;
        SetCropVisualsVisible(false);

        _drawing = false;
        _drawingStroke = null;
        ClearDrawingPreview();
    }

    // ───────────────────────────── Title and autosave ─────────────────────────────

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTitle || _document is null)
        {
            return;
        }

        _document.Title = TitleBox.Text;
        QueueAutosave();
    }

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_document is null)
        {
            return;
        }

        string normalised = string.IsNullOrWhiteSpace(TitleBox.Text)
            ? DocumentStore.CreateDefaultTitle()
            : TitleBox.Text.Trim();

        if (!string.Equals(TitleBox.Text, normalised, StringComparison.Ordinal))
        {
            _suppressTitle = true;
            TitleBox.Text = normalised;
            _suppressTitle = false;
        }

        _document.Title = normalised;
        QueueAutosave();
    }

    private void QueueAutosave()
    {
        if (_document is null)
        {
            return;
        }

        _dirty = true;
        SetSaveStatus(saved: false);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveTimer_Tick(object? sender, object e)
    {
        _saveTimer.Stop();
        SaveNow();
    }

    private async Task SaveNowAsync()
    {
        await Task.CompletedTask;
        SaveNow();
    }

    private void SaveNow()
    {
        if (_document is null || !_dirty)
        {
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(_document.Title))
            {
                _document.Title = DocumentStore.CreateDefaultTitle();
            }

            _host.Store.Save(_document);
            _dirty = false;
            SetSaveStatus(saved: true);
            _host.NotifyDocumentSaved(_document);
        }
        catch (Exception ex)
        {
            _saved = false;
            _saveErrorDetail = Loc.T("editor.save_failed");
            ApplySaveStatus();
            _host.ShowToast(Loc.F("editor.save_failed_toast", ex.Message));
        }
    }

    private void SetSaveStatus(bool saved)
    {
        _saved = saved;
        _saveErrorDetail = null;
        ApplySaveStatus();
    }

    private void ApplySaveStatus()
    {
        if (SaveStatusDot is null || SaveStatusText is null)
        {
            return;
        }

        bool ok = _saved;
        SaveStatusDot.Fill = ThemeManager.Brush(ok ? "MossBrush" : "GoldBrush");
        SaveStatusText.Text = _saveErrorDetail ?? (ok ? Loc.T("editor.save_saved") : Loc.T("editor.save_saving"));
    }

    // ───────────────────────────── Header actions ─────────────────────────────

    private async void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (TitleBox.FocusState != FocusState.Unfocused)
        {
            TitleBox_LostFocus(TitleBox, new RoutedEventArgs());
        }

        await FlushAsync();
        _host.ShowStudio();
    }

    private async void ScanMoreButton_Click(object sender, RoutedEventArgs e)
    {
        await FlushAsync();
        _host.ShowStudio(scanIntoCurrent: true);
    }

    private async void ImportMoreButton_Click(object sender, RoutedEventArgs e)
    {
        await FlushAsync();
        await _host.ImportIntoCurrentAsync();
    }

    private async void UploadButton_Click(object sender, RoutedEventArgs e)
    {
        if (_uploading || _document is null || _document.Pages.Count == 0)
        {
            return;
        }

        if (TitleBox.FocusState != FocusState.Unfocused)
        {
            TitleBox_LostFocus(TitleBox, new RoutedEventArgs());
        }

        await FlushAsync();
        FolioDocument? document = _document;
        if (document is null)
        {
            return;
        }

        // The host owns the busy state: choosing a destination doesn't count as uploading yet.
        await _host.UploadDocumentAsync(document);
    }

    /// <summary>Shows or clears the header's uploading state while a PDF is being sent to the cloud.</summary>
    public void SetUploading(bool busy)
    {
        _uploading = busy;
        HeaderUploadButton.IsEnabled = !busy;
        HeaderUploadText.Text = busy ? Loc.T("editor.uploading") : Loc.T("editor.upload");
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenExportSheetAsync();
    }

    // ───────────────────────────── Export sheet ─────────────────────────────

    private async Task OpenExportSheetAsync()
    {
        if (_document is null || _document.Pages.Count == 0)
        {
            return;
        }

        if (TitleBox.FocusState != FocusState.Unfocused)
        {
            TitleBox_LostFocus(TitleBox, new RoutedEventArgs());
        }

        await FlushAsync();

        _exportFormat = ExportFormat.Pdf;
        _exportFidelity = ExportFidelity.High;
        _exportPdfSize = PdfPageSizeMode.A4Fit;
        _includeMarkup = true;
        _exporting = false;

        _updatingExportUi = true;
        try
        {
            IncludeMarkupCheck.IsChecked = true;
        }
        finally
        {
            _updatingExportUi = false;
        }

        ExportOverlay.Visibility = Visibility.Visible;
        Motion.PopIn(ExportCard, 0, 0.93f, 300);
        UpdateExportUi();
        ExportConfirmButton.Focus(FocusState.Programmatic);
    }

    private void UpdateExportUi()
    {
        if (_document is null)
        {
            return;
        }

        int pageCount = _document.Pages.Count;
        string pagesText = pageCount == 1 ? Loc.T("editor.pages_one") : Loc.F("editor.pages_many", pageCount);

        _updatingExportUi = true;
        try
        {
            ExportFormatPdf.IsChecked = _exportFormat == ExportFormat.Pdf;
            ExportFormatPng.IsChecked = _exportFormat == ExportFormat.Png;
            ExportFormatJpg.IsChecked = _exportFormat == ExportFormat.Jpg;

            FidelityHigh.IsChecked = _exportFidelity == ExportFidelity.High;
            FidelityBalanced.IsChecked = _exportFidelity == ExportFidelity.Balanced;
            FidelityCompact.IsChecked = _exportFidelity == ExportFidelity.Compact;

            PdfSizeA4Fit.IsChecked = _exportPdfSize == PdfPageSizeMode.A4Fit;
            PdfSizeFullBleed.IsChecked = _exportPdfSize == PdfPageSizeMode.A4FullBleed;
            PdfSizeMatch.IsChecked = _exportPdfSize == PdfPageSizeMode.MatchScan;

            IncludeMarkupCheck.IsChecked = _includeMarkup;
        }
        finally
        {
            _updatingExportUi = false;
        }

        string title = string.IsNullOrWhiteSpace(_document.Title) ? Loc.T("editor.title_placeholder") : _document.Title.Trim();
        ExportSummaryText.Text = Loc.F("export.summary", title, pagesText);

        PdfPagePanel.Visibility = _exportFormat == ExportFormat.Pdf ? Visibility.Visible : Visibility.Collapsed;

        string markupText = _includeMarkup ? Loc.T("export.markup_included") : Loc.T("export.markup_excluded");
        string formatName = _exportFormat switch
        {
            ExportFormat.Pdf => "PDF",
            ExportFormat.Png => "PNG",
            _ => "JPG",
        };

        if (_exportFormat == ExportFormat.Pdf)
        {
            string pageStyle = _exportPdfSize switch
            {
                PdfPageSizeMode.A4Fit => Loc.T("export.style_a4_fit"),
                PdfPageSizeMode.A4FullBleed => Loc.T("export.style_a4_full"),
                _ => Loc.T("export.style_match"),
            };
            ExportNoteText.Text = Loc.F("export.note_pdf", formatName, pagesText, pageStyle, markupText);
        }
        else if (pageCount == 1)
        {
            ExportNoteText.Text = Loc.F("export.note_single", formatName, markupText);
        }
        else
        {
            ExportNoteText.Text = Loc.F("export.note_zip", pagesText, formatName, markupText);
        }

        ExportConfirmIcon.Visibility = _exporting ? Visibility.Collapsed : Visibility.Visible;
        ExportConfirmText.Text = _exporting ? Loc.T("export.preparing") : Loc.F("export.confirm", formatName);
        ExportConfirmButton.IsEnabled = !_exporting;
    }

    private void ExportFormat_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting)
        {
            UpdateExportUi();
            return;
        }

        _exportFormat = ReferenceEquals(sender, ExportFormatPng) ? ExportFormat.Png
            : ReferenceEquals(sender, ExportFormatJpg) ? ExportFormat.Jpg
            : ExportFormat.Pdf;
        UpdateExportUi();
    }

    private void ExportFidelity_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting)
        {
            UpdateExportUi();
            return;
        }

        _exportFidelity = ReferenceEquals(sender, FidelityBalanced) ? ExportFidelity.Balanced
            : ReferenceEquals(sender, FidelityCompact) ? ExportFidelity.Compact
            : ExportFidelity.High;
        UpdateExportUi();
    }

    private void PdfSize_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting)
        {
            UpdateExportUi();
            return;
        }

        _exportPdfSize = ReferenceEquals(sender, PdfSizeFullBleed) ? PdfPageSizeMode.A4FullBleed
            : ReferenceEquals(sender, PdfSizeMatch) ? PdfPageSizeMode.MatchScan
            : PdfPageSizeMode.A4Fit;
        UpdateExportUi();
    }

    private void IncludeMarkup_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingExportUi)
        {
            return;
        }

        _includeMarkup = IncludeMarkupCheck.IsChecked == true;
        UpdateExportUi();
    }

    private void ExportClose_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting)
        {
            return;
        }
        ExportOverlay.Visibility = Visibility.Collapsed;
    }

    private async void ExportConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting || _document is null || _document.Pages.Count == 0)
        {
            return;
        }

        FolioDocument document = _document;
        bool singleImage = _exportFormat != ExportFormat.Pdf && document.Pages.Count == 1;
        string extension = _exportFormat switch
        {
            ExportFormat.Pdf => ".pdf",
            ExportFormat.Png => singleImage ? ".png" : ".zip",
            _ => singleImage ? ".jpg" : ".zip",
        };
        string typeLabel = _exportFormat switch
        {
            ExportFormat.Pdf => Loc.T("export.format_pdf"),
            ExportFormat.Png => singleImage ? Loc.T("export.type_png") : Loc.T("export.type_zip"),
            _ => singleImage ? Loc.T("export.type_jpg") : Loc.T("export.type_zip"),
        };

        string suggestedName = BuildSuggestedExportName(document, _exportFormat);
        StorageFile? file = await _host.PickSaveFileAsync(suggestedName, extension, typeLabel);
        if (file is null || _document is null)
        {
            return;
        }

        ExportOptions options = new()
        {
            Format = _exportFormat,
            Fidelity = _exportFidelity,
            PdfPageSize = _exportPdfSize,
            IncludeMarkup = _includeMarkup,
        };

        SetExportBusy(true);
        try
        {
            byte[] bytes = await Task.Run(() =>
                _host.Exporter.BuildArtifact(document, page => _host.Store.ReadPageSource(document, page), options).Bytes);
            await _host.WriteBytesAsync(file, bytes);

            _exporting = false;
            ExportOverlay.Visibility = Visibility.Collapsed;
            UpdateExportUi();
            _host.ShowToast(Loc.F("export.done_toast", file.Name));
        }
        catch (Exception ex)
        {
            SetExportBusy(false);
            await _host.AlertAsync(
                Loc.T("export.failed_title"),
                Loc.T("export.failed_q"),
                Loc.F("export.failed_msg", ex.Message),
                Loc.T("export.failed_back"));
        }
    }

    private void SetExportBusy(bool busy)
    {
        _exporting = busy;
        ExportConfirmButton.IsEnabled = !busy;
        ExportConfirmIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        string formatName = _exportFormat switch
        {
            ExportFormat.Pdf => "PDF",
            ExportFormat.Png => "PNG",
            _ => "JPG",
        };
        ExportConfirmText.Text = busy ? Loc.T("export.preparing") : Loc.F("export.confirm", formatName);
    }

    private static string BuildSuggestedExportName(FolioDocument document, ExportFormat format)
    {
        string baseName = ExportService.SanitizeFileName(document.Title);
        return format switch
        {
            ExportFormat.Pdf => $"{baseName}.pdf",
            ExportFormat.Png => document.Pages.Count == 1 ? $"{baseName}.png" : $"{baseName}-{document.Pages.Count}-pages-png.zip",
            _ => document.Pages.Count == 1 ? $"{baseName}.jpg" : $"{baseName}-{document.Pages.Count}-pages-jpg.zip",
        };
    }

    // ───────────────────────────── Small helpers ─────────────────────────────

    private static Color ColorFromHex(string hex)
    {
        string text = hex.Trim().TrimStart('#');
        if (text.Length == 6 && int.TryParse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int rgb))
        {
            return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return Color.FromArgb(255, 0x1B, 0x18, 0x14);
    }
}
