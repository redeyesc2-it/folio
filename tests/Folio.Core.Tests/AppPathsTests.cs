using Folio.Core;
using Xunit;

namespace Folio.Core.Tests;

public sealed class AppPathsTests
{
    [Fact]
    public void Default_root_is_the_dedicated_Folio_Studio_folder_not_the_legacy_Folio_folder()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string expected = Path.Combine(local, "Folio Studio");
        string legacy = Path.Combine(local, "Folio");

        Assert.Equal(Path.GetFullPath(expected), AppPaths.DataRoot);
        Assert.NotEqual(Path.GetFullPath(legacy), AppPaths.DataRoot);
        Assert.Equal(Path.Combine(expected, "Library"), AppPaths.LibraryRoot);
        Assert.EndsWith("Folio Studio", Path.GetDirectoryName(AppPaths.SettingsPath));
    }

    [Fact]
    public void Every_data_file_lives_under_the_configured_root()
    {
        string previous = AppPaths.DataRoot;
        string temp = Path.Combine(Path.GetTempPath(), "folio-paths-" + Guid.NewGuid().ToString("N"));

        try
        {
            AppPaths.DataRoot = temp;

            Assert.Equal(Path.GetFullPath(temp), AppPaths.DataRoot);
            Assert.Equal(Path.Combine(Path.GetFullPath(temp), "Library"), AppPaths.LibraryRoot);
            Assert.Equal(Path.Combine(Path.GetFullPath(temp), "settings.json"), AppPaths.SettingsPath);
            Assert.Equal(Path.Combine(Path.GetFullPath(temp), "nextcloud.json"), AppPaths.NextcloudSettingsPath);
            Assert.Equal(Path.Combine(Path.GetFullPath(temp), "gdrive.json"), AppPaths.GoogleDriveSettingsPath);

            var store = new Folio.Core.Documents.DocumentStore();
            Assert.Equal(AppPaths.LibraryRoot, store.Root);
        }
        finally
        {
            AppPaths.DataRoot = previous;
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }
}
