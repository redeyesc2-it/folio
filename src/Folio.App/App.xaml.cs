using Folio.Core;
using Microsoft.UI.Xaml;

namespace Folio.App;

public partial class App : Application
{
    public static MainWindow? Shell { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        ConfigureStorage();
        Shell = new MainWindow();
        Shell.Activate();
    }

    /// <summary>
    /// Picks the folder all Folio data lives in. MSIX / Microsoft Store builds use their
    /// package's isolated LocalState folder; unpackaged builds (installer, portable folder)
    /// use their own %LocalAppData%\Folio Studio folder. Either way every launch starts from
    /// the isolated data root and never reads another app's library or settings.
    /// </summary>
    private static void ConfigureStorage()
    {
        try
        {
            string localState = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
            if (!string.IsNullOrWhiteSpace(localState))
            {
                AppPaths.DataRoot = localState;
                return;
            }
        }
        catch
        {
            // No package identity: fall through to the dedicated unpackaged folder.
        }
    }
}
