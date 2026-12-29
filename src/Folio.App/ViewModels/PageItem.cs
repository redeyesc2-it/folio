using System.ComponentModel;
using System.Runtime.CompilerServices;
using Folio.App.Helpers;
using Folio.Core.Models;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Folio.App.ViewModels;

/// <summary>Observable wrapper around a page document for the filmstrip.</summary>
public sealed class PageItem : INotifyPropertyChanged
{
    private int _number;
    private string _rawBadge;
    private BitmapImage? _thumbnail;

    public PageItem(PageDocument page)
    {
        Page = page;
        _rawBadge = page.BadgeLabel();
    }

    public PageDocument Page { get; }

    public int Number
    {
        get => _number;
        private set
        {
            if (_number != value)
            {
                _number = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(NumberLabel));
            }
        }
    }

    public string NumberLabel => _number.ToString("00");

    /// <summary>The Core badge label ("Ink · marked") rendered in the current language.</summary>
    public string BadgeLabel => Loc.Badge(_rawBadge);

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (!ReferenceEquals(_thumbnail, value))
            {
                _thumbnail = value;
                OnPropertyChanged();
            }
        }
    }

    public void SetNumber(int oneBased)
    {
        Number = oneBased;
    }

    public void RefreshFromPage()
    {
        _rawBadge = Page.BadgeLabel();
        OnPropertyChanged(nameof(BadgeLabel));
    }

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(BadgeLabel));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
