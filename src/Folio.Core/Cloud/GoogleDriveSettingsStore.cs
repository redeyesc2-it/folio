using System.Text;
using System.Text.Json;

namespace Folio.Core.Cloud;

/// <summary>
/// Persists Google Drive OAuth details under %LocalAppData%\Folio\gdrive.json.
/// The client secret and refresh token are encrypted for the current Windows user with DPAPI,
/// so the file alone never contains a readable secret.
/// </summary>
public sealed class GoogleDriveSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _filePath;

    public GoogleDriveSettingsStore(string? filePath = null)
    {
        _filePath = System.IO.Path.GetFullPath(filePath ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio", "gdrive.json"));
    }

    public string FilePath => _filePath;

    public GoogleDriveSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return GoogleDriveSettings.Empty;
            }

            Persisted? stored = JsonSerializer.Deserialize<Persisted>(File.ReadAllText(_filePath), JsonOptions);
            if (stored is null)
            {
                return GoogleDriveSettings.Empty;
            }

            string folder = CloudFolders.Normalize(stored.Folder);
            return new GoogleDriveSettings
            {
                ClientId = stored.ClientId ?? string.Empty,
                ClientSecret = Dpapi.Unprotect(stored.ClientSecretProtected),
                RefreshToken = Dpapi.Unprotect(stored.RefreshTokenProtected),
                AccountEmail = stored.AccountEmail ?? string.Empty,
                Folder = folder,
                AutoUpload = stored.AutoUpload,
                SavedFolders = CloudFolders.Remember(stored.SavedFolders, folder),
            };
        }
        catch
        {
            return GoogleDriveSettings.Empty;
        }
    }

    public void Save(GoogleDriveSettings settings)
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
            ClientId = settings.ClientId.Trim(),
            AccountEmail = settings.AccountEmail.Trim(),
            Folder = folder,
            AutoUpload = settings.AutoUpload,
            SavedFolders = CloudFolders.Remember(settings.SavedFolders, folder).ToList(),
            ClientSecretProtected = Dpapi.Protect(settings.ClientSecret, "Folio Google Drive"),
            RefreshTokenProtected = Dpapi.Protect(settings.RefreshToken, "Folio Google Drive"),
        };

        string target = _filePath;
        string temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(stored, JsonOptions), new UTF8Encoding(false));
        File.Move(temporary, target, true);
    }

    private sealed class Persisted
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecretProtected { get; set; } = string.Empty;
        public string RefreshTokenProtected { get; set; } = string.Empty;
        public string AccountEmail { get; set; } = string.Empty;
        public string Folder { get; set; } = CloudFolders.Default;
        public bool AutoUpload { get; set; }
        public List<string>? SavedFolders { get; set; }
    }
}
