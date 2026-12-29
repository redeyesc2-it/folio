namespace Folio.Core;

/// <summary>
/// Single source of truth for every per-user file Folio writes: the folio library,
/// interface settings and cloud connections. Unpackaged builds (installer, portable
/// folder) use their own folder under %LocalAppData%, separate from any other app.
/// Packaged MSIX / Microsoft Store builds replace <see cref="DataRoot"/> at startup
/// with the package's isolated LocalState folder.
/// </summary>
public static class AppPaths
{
    /// <summary>Folder used under %LocalAppData% by unpackaged builds.</summary>
    public const string UnpackagedFolderName = "Folio Studio";

    private static string? _dataRoot;

    /// <summary>Root folder holding all of the user's Folio data.</summary>
    public static string DataRoot
    {
        get => _dataRoot ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            UnpackagedFolderName);
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("The data root cannot be empty.", nameof(value));
            }

            _dataRoot = Path.GetFullPath(value);
        }
    }

    public static string LibraryRoot => Path.Combine(DataRoot, "Library");

    public static string SettingsPath => Path.Combine(DataRoot, "settings.json");

    public static string NextcloudSettingsPath => Path.Combine(DataRoot, "nextcloud.json");

    public static string GoogleDriveSettingsPath => Path.Combine(DataRoot, "gdrive.json");
}
