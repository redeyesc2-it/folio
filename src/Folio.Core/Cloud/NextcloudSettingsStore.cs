using System.Text;
using System.Text.Json;

namespace Folio.Core.Cloud;

/// <summary>
/// Persists Nextcloud connection details under %LocalAppData%\Folio\nextcloud.json.
/// The app password is encrypted for the current Windows user with DPAPI, so the file alone
/// never contains a readable secret.
/// </summary>
public sealed class NextcloudSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _filePath;

    public NextcloudSettingsStore(string? filePath = null)
    {
        _filePath = System.IO.Path.GetFullPath(filePath ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio", "nextcloud.json"));
    }

    public string FilePath => _filePath;

    public NextcloudSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return NextcloudSettings.Empty;
            }

            Persisted? stored = JsonSerializer.Deserialize<Persisted>(File.ReadAllText(_filePath), JsonOptions);
            if (stored is null)
            {
                return NextcloudSettings.Empty;
            }

            string folder = CloudFolders.Normalize(stored.Folder);
            return new NextcloudSettings
            {
                ServerUrl = stored.ServerUrl ?? string.Empty,
                Username = stored.Username ?? string.Empty,
                AppPassword = Dpapi.Unprotect(stored.PasswordProtected),
                Folder = folder,
                AutoUpload = stored.AutoUpload,
                SavedFolders = CloudFolders.Remember(stored.SavedFolders, folder),
            };
        }
        catch
        {
            return NextcloudSettings.Empty;
        }
    }

    public void Save(NextcloudSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string? directory = System.IO.Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string folder = CloudFolders.Normalize(settings.Folder);
        var stored = new Persisted
        {
            ServerUrl = settings.ServerUrl.Trim(),
            Username = settings.Username.Trim(),
            Folder = folder,
            AutoUpload = settings.AutoUpload,
            SavedFolders = CloudFolders.Remember(settings.SavedFolders, folder).ToList(),
            PasswordProtected = Dpapi.Protect(settings.AppPassword, "Folio Nextcloud"),
        };

        string target = _filePath;
        string temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(stored, JsonOptions), new UTF8Encoding(false));
        File.Move(temporary, target, true);
    }

    private sealed class Persisted
    {
        public string ServerUrl { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Folder { get; set; } = CloudFolders.Default;
        public bool AutoUpload { get; set; }
        public List<string>? SavedFolders { get; set; }
        public string PasswordProtected { get; set; } = string.Empty;
    }
}
