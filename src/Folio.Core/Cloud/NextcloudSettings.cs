namespace Folio.Core.Cloud;

/// <summary>Connection details for archiving exported PDFs on a Nextcloud server.</summary>
public sealed record NextcloudSettings
{
    public string ServerUrl { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string AppPassword { get; init; } = string.Empty;
    public string Folder { get; init; } = CloudFolders.Default;
    public bool AutoUpload { get; init; }

    /// <summary>Folders the user has sent to before, most recent first.</summary>
    public IReadOnlyList<string> SavedFolders { get; init; } = Array.Empty<string>();

    public static NextcloudSettings Empty { get; } = new();

    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(ServerUrl) &&
        !string.IsNullOrWhiteSpace(Username) &&
        !string.IsNullOrWhiteSpace(AppPassword);

    public bool Equals(NextcloudSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || !string.Equals(ServerUrl, other.ServerUrl, StringComparison.Ordinal) ||
            !string.Equals(Username, other.Username, StringComparison.Ordinal) ||
            !string.Equals(AppPassword, other.AppPassword, StringComparison.Ordinal) ||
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
        HashCode.Combine(ServerUrl, Username, AppPassword, Folder, AutoUpload, SavedFolders.Count);
}
