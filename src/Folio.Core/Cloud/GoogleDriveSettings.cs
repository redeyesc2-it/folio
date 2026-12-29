namespace Folio.Core.Cloud;

/// <summary>Connection details for archiving exported PDFs on Google Drive (OAuth desktop client).</summary>
public sealed record GoogleDriveSettings
{
    public string ClientId { get; init; } = string.Empty;

    /// <summary>OAuth client secret from the desktop client (stored DPAPI-encrypted).</summary>
    public string ClientSecret { get; init; } = string.Empty;

    /// <summary>Long-lived OAuth refresh token (stored DPAPI-encrypted).</summary>
    public string RefreshToken { get; init; } = string.Empty;

    public string AccountEmail { get; init; } = string.Empty;
    public string Folder { get; init; } = CloudFolders.Default;
    public bool AutoUpload { get; init; }

    /// <summary>Folders the user has sent to before, most recent first.</summary>
    public IReadOnlyList<string> SavedFolders { get; init; } = Array.Empty<string>();

    public static GoogleDriveSettings Empty { get; } = new();

    public bool HasClient => !string.IsNullOrWhiteSpace(ClientId);

    public bool IsSignedIn => HasClient && !string.IsNullOrWhiteSpace(RefreshToken);

    public bool Equals(GoogleDriveSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || !string.Equals(ClientId, other.ClientId, StringComparison.Ordinal) ||
            !string.Equals(ClientSecret, other.ClientSecret, StringComparison.Ordinal) ||
            !string.Equals(RefreshToken, other.RefreshToken, StringComparison.Ordinal) ||
            !string.Equals(AccountEmail, other.AccountEmail, StringComparison.Ordinal) ||
            !string.Equals(Folder, other.Folder, StringComparison.Ordinal) ||
            AutoUpload != other.AutoUpload ||
            SavedFolders.Count != other.SavedFolders.Count)
        {
            return false;
        }

        for (int i = 0; i < SavedFolders.Count; i++)
        {
            if (!string.Equals(SavedFolders[i], other.SavedFolders[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode() =>
        HashCode.Combine(ClientId, ClientSecret, RefreshToken, AccountEmail, Folder, AutoUpload, SavedFolders.Count);
}
