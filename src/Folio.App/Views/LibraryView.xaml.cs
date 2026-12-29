using Folio.App.Helpers;
using Folio.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Folio.App.Views;

public sealed partial class LibraryView : UserControl
{
    private readonly List<DocumentCardItem> _all = new();
    private bool _suppressSearch;

    public LibraryView()
    {
        InitializeComponent();
        Loc.LanguageChanged += ApplyFilter;
    }

    public event Func<string, Task>? OpenRequested;
    public event Func<string, Task>? DeleteRequested;
    public event Func<Task>? SampleRequested;
    public event Func<Task>? GoStudioRequested;

    public void SetDocuments(IReadOnlyList<DocumentCardItem> documents, bool clearSearch = false)
    {
        _all.Clear();
        _all.AddRange(documents);
        if (clearSearch)
        {
            _suppressSearch = true;
            SearchBox.Text = string.Empty;
            _suppressSearch = false;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string query = SearchBox.Text.Trim();
        bool hasAny = _all.Count > 0;
        var filtered = query.Length == 0
            ? _all.ToList()
            : _all.Where(d => d.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        FolioGrid.ItemsSource = filtered;
        FolioGrid.Visibility = filtered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyLibraryPanel.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
        NoResultsPanel.Visibility = hasAny && filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (hasAny && filtered.Count == 0)
        {
            NoResultsTitle.Text = Loc.F("lib.no_results", query);
        }

        CountText.Text = !hasAny
            ? Loc.T("lib.count_none")
            : query.Length == 0
                ? (hasAny && _all.Count == 1 ? Loc.T("lib.count_one") : Loc.F("lib.count_many", _all.Count))
                : Loc.F("lib.count_filtered", filtered.Count, _all.Count);
        SearchBox.IsEnabled = hasAny;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressSearch)
        {
            ApplyFilter();
        }
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus(FocusState.Programmatic);
    }

    private async void Card_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: DocumentCardItem item })
        {
            var handler = OpenRequested;
            if (handler is not null)
            {
                await handler(item.Id);
            }
        }
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is ButtonBase)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private async void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            var handler = OpenRequested;
            if (handler is not null)
            {
                await handler(id);
            }
        }
    }

    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            var handler = DeleteRequested;
            if (handler is not null)
            {
                await handler(id);
            }
        }
    }

    private async void GoStudioButton_Click(object sender, RoutedEventArgs e)
    {
        var handler = GoStudioRequested;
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

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1.02f, 220);

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) =>
        Motion.HoverScale(sender as FrameworkElement, 1f, 260);
}
