using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Folio.Core.Cloud;

public enum NextcloudErrorKind
{
    NotConfigured,
    InvalidUrl,
    Authentication,
    NotFound,
    Server,
    Network,
    Certificate,
}

/// <summary>A Nextcloud request that could not be completed. The UI turns <see cref="Kind"/> into a localised message.</summary>
public sealed class NextcloudException : Exception
{
    public NextcloudException(NextcloudErrorKind kind, string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        StatusCode = statusCode;
    }

    public NextcloudErrorKind Kind { get; }

    public int? StatusCode { get; }
}

/// <summary>
/// Minimal Nextcloud WebDAV client: checks the account and uploads files into a target folder
/// (creating the folder chain when needed). Uses app passwords over HTTP Basic auth, the
/// standard way Nextcloud exposes WebDAV to third-party clients.
/// </summary>
public sealed class NextcloudClient
{
    private const string DavPrefix = "/remote.php/dav/files/";
    private const string OcsUserPath = "/ocs/v2.php/cloud/user?format=json";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;

    public NextcloudClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
    }

    /// <summary>Turns user input like "cloud.example.com/" into "https://cloud.example.com".</summary>
    public static string NormalizeServerUrl(string? input)
    {
        string raw = (input ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            throw new NextcloudException(NextcloudErrorKind.InvalidUrl, "Enter the Nextcloud server address.");
        }

        if (!raw.Contains("://", StringComparison.Ordinal))
        {
            raw = "https://" + raw;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new NextcloudException(NextcloudErrorKind.InvalidUrl, "That doesn't look like a valid server URL.");
        }

        // Keep only the server root. People often paste a page from the Nextcloud web UI
        // (".../login", ".../index.php/login") or the WebDAV URL (".../remote.php/dav/files/name").
        string path = uri.AbsolutePath;
        int remote = path.IndexOf("/remote.php", StringComparison.OrdinalIgnoreCase);
        if (remote >= 0)
        {
            path = path[..remote];
        }

        path = path.TrimEnd('/');
        foreach (string suffix in new[] { "/index.php/login", "/login", "/index.php" })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^suffix.Length].TrimEnd('/');
                break;
            }
        }

        return uri.GetLeftPart(UriPartial.Authority) + path;
    }

    /// <summary>Cleans the target folder into safe path segments; falls back to "Folio".</summary>
    public static string NormalizeFolder(string? input) => CloudFolders.Normalize(input);

    /// <summary>Builds the WebDAV URI for the user's root, a folder, or a file inside that folder.</summary>
    public static Uri BuildDavUri(NextcloudSettings settings, string? folder = null, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.HasCredentials)
        {
            throw new NextcloudException(NextcloudErrorKind.NotConfigured, "Nextcloud isn't set up yet.");
        }

        var builder = new StringBuilder(NormalizeServerUrl(settings.ServerUrl));
        builder.Append(DavPrefix).Append(Uri.EscapeDataString(settings.Username.Trim())).Append('/');
        if (folder is not null)
        {
            foreach (string segment in NormalizeFolder(folder).Split('/'))
            {
                builder.Append(Uri.EscapeDataString(segment)).Append('/');
            }

            if (!string.IsNullOrWhiteSpace(fileName))
            {
                builder.Append(Uri.EscapeDataString(fileName.Trim()));
            }
        }

        return new Uri(builder.ToString());
    }

    /// <summary>Verifies the server, username and app password. Throws <see cref="NextcloudException"/> on failure.</summary>
    public async Task TestConnectionAsync(NextcloudSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        NextcloudSettings effective = settings with { Username = await ResolveUserIdAsync(settings, cancellationToken).ConfigureAwait(false) };
        Uri uri = BuildDavUri(effective);
        using var request = CreatePropfindRequest("0", uri, effective);
        using HttpResponseMessage response = await SendAsync(request, TestTimeout, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.MultiStatus or HttpStatusCode.OK)
        {
            return;
        }

        throw MapStatus(response.StatusCode);
    }

    /// <summary>Uploads a file into the configured folder, creating folders as needed. Returns the file's WebDAV URI.</summary>
    public async Task<Uri> UploadFileAsync(
        NextcloudSettings settings,
        string fileName,
        byte[] bytes,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(bytes);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("A file name is required.", nameof(fileName));
        }

        if (!settings.HasCredentials)
        {
            throw new NextcloudException(NextcloudErrorKind.NotConfigured, "Nextcloud isn't set up yet.");
        }

        // Nextcloud's WebDAV folders are addressed by user ID, which can differ from the login
        // (for example when signing in with an email address), so ask the server who we are first.
        NextcloudSettings effective = settings with { Username = await ResolveUserIdAsync(settings, cancellationToken).ConfigureAwait(false) };
        string folder = NormalizeFolder(effective.Folder);

        // Make sure each folder in the chain exists. Nextcloud answers 405 when a collection already exists.
        string current = string.Empty;
        foreach (string segment in folder.Split('/'))
        {
            current = current.Length == 0 ? segment : current + "/" + segment;
            Uri folderUri = BuildDavUri(effective, current + "/");
            using var mkcol = CreateRequest(new HttpMethod("MKCOL"), folderUri, effective);
            using HttpResponseMessage mkcolResponse = await SendAsync(mkcol, TestTimeout, cancellationToken).ConfigureAwait(false);
            if (mkcolResponse.IsSuccessStatusCode ||
                mkcolResponse.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.Conflict)
            {
                continue;
            }

            throw MapStatus(mkcolResponse.StatusCode);
        }

        Uri target = BuildDavUri(effective, folder + "/", fileName);
        using var put = CreateRequest(HttpMethod.Put, target, effective);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        put.Content = content;

        using HttpResponseMessage putResponse = await SendAsync(put, UploadTimeout, cancellationToken).ConfigureAwait(false);
        if (putResponse.IsSuccessStatusCode)
        {
            return target;
        }

        throw MapStatus(putResponse.StatusCode);
    }

    /// <summary>
    /// Lists the folders in the user's Nextcloud files as paths relative to the root
    /// (for example "Archive" and "Archive/Scans"). Folders are discovered breadth-first
    /// with Depth: 1 PROPFIND requests, up to <see cref="MaxListedFolders"/> entries and
    /// <see cref="MaxFolderDepth"/> levels deep.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListFoldersAsync(NextcloudSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.HasCredentials)
        {
            throw new NextcloudException(NextcloudErrorKind.NotConfigured, "Nextcloud isn't set up yet.");
        }

        NextcloudSettings effective = settings with { Username = await ResolveUserIdAsync(settings, cancellationToken).ConfigureAwait(false) };
        Uri serverUri = new(NormalizeServerUrl(effective.ServerUrl));
        string rootPath = serverUri.AbsolutePath.TrimEnd('/') + DavPrefix + effective.Username.Trim() + "/";
        // WebDAV hrefs carry decoded absolute paths, so compare against a decoded prefix that
        // keeps any sub-folder the Nextcloud install lives under (for example "/nextcloud").
        string rootPrefix = Uri.UnescapeDataString(rootPath);

        // One Depth: infinity PROPFIND returns the whole tree in a single round trip, which keeps
        // the list quick on accounts with many folders.
        using (var deepRequest = CreatePropfindRequest("infinity", BuildDavUri(effective), effective))
        {
            using HttpResponseMessage deepResponse = await SendAsync(deepRequest, ListTimeout, cancellationToken).ConfigureAwait(false);
            if (deepResponse.IsSuccessStatusCode)
            {
                string xml = await deepResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                return NormalizeListedFolders(ParseChildCollections(xml, rootPrefix));
            }

            if (!IsInfinityDepthRejected(deepResponse.StatusCode))
            {
                throw MapStatus(deepResponse.StatusCode);
            }
        }

        // Some servers refuse Depth: infinity; fall back to breadth-first Depth: 1 PROPFIND requests,
        // up to MaxListedFolders entries and MaxFolderDepth levels deep.
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((string.Empty, 0));

        while (queue.Count > 0 && found.Count < MaxListedFolders)
        {
            (string parent, int depth) = queue.Dequeue();
            Uri uri = parent.Length == 0 ? BuildDavUri(effective) : BuildDavUri(effective, parent + "/");
            using var request = CreatePropfindRequest("1", uri, effective);
            using HttpResponseMessage response = await SendAsync(request, TestTimeout, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw MapStatus(response.StatusCode);
            }

            string xml = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            foreach (string child in ParseChildCollections(xml, rootPrefix))
            {
                if (!seen.Add(child))
                {
                    continue;
                }

                found.Add(child);
                if (found.Count >= MaxListedFolders)
                {
                    break;
                }

                if (depth + 1 < MaxFolderDepth)
                {
                    queue.Enqueue((child, depth + 1));
                }
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    private static bool IsInfinityDepthRejected(HttpStatusCode status) =>
        status is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented;

    private static IReadOnlyList<string> NormalizeListedFolders(IEnumerable<string> folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (string raw in folders)
        {
            string folder = raw.Trim('/');
            if (folder.Length == 0 || !seen.Add(folder))
            {
                continue;
            }

            if (folder.Count(c => c == '/') + 1 > MaxFolderDepth)
            {
                continue;
            }

            list.Add(folder);
        }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list.Count <= MaxListedFolders ? list : list.GetRange(0, MaxListedFolders);
    }

    public const int MaxListedFolders = 250;
    public const int MaxFolderDepth = 5;

    /// <summary>
    /// Reads the collection children from a WebDAV multistatus response. Returns paths relative
    /// to the user's root (folder names decoded, nested paths separated by "/").
    /// </summary>
    internal static IReadOnlyList<string> ParseChildCollections(string xml, string rootDavPrefix)
    {
        var folders = new List<string>();
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            return folders;
        }

        XNamespace dav = "DAV:";
        string prefix = rootDavPrefix.EndsWith('/') ? rootDavPrefix : rootDavPrefix + "/";
        foreach (XElement response in document.Descendants(dav + "response"))
        {
            if (!response.Descendants(dav + "collection").Any())
            {
                continue;
            }

            string? href = response.Element(dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }

            string decoded;
            if (Uri.TryCreate(href.Trim(), UriKind.Absolute, out Uri? absolute))
            {
                decoded = Uri.UnescapeDataString(absolute.AbsolutePath);
            }
            else
            {
                string path = href.Trim();
                int query = path.IndexOf('?');
                if (query >= 0)
                {
                    path = path[..query];
                }

                decoded = Uri.UnescapeDataString(path);
            }

            decoded = decoded.Replace('\\', '/');
            if (!decoded.StartsWith(prefix, StringComparison.Ordinal))
            {
                // The WebDAV root itself may be reported exactly as the prefix without the trailing slash.
                continue;
            }

            string relative = decoded[prefix.Length..].Trim('/');
            if (relative.Length > 0)
            {
                folders.Add(relative);
            }
        }

        return folders;
    }

    /// <summary>
    /// Asks Nextcloud for the authenticated account's user ID (via the OCS user endpoint).
    /// Falls back to the username as typed whenever that lookup isn't available.
    /// </summary>
    private async Task<string> ResolveUserIdAsync(NextcloudSettings settings, CancellationToken cancellationToken)
    {
        if (!settings.HasCredentials)
        {
            throw new NextcloudException(NextcloudErrorKind.NotConfigured, "Nextcloud isn't set up yet.");
        }

        string entered = settings.Username.Trim();
        string server = NormalizeServerUrl(settings.ServerUrl);
        using var request = CreateRequest(HttpMethod.Get, new Uri(server + OcsUserPath), settings);
        request.Headers.TryAddWithoutValidation("OCS-APIRequest", "true");
        using HttpResponseMessage response = await SendAsync(request, TestTimeout, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return entered;
        }

        try
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("ocs", out JsonElement ocs) &&
                ocs.TryGetProperty("data", out JsonElement data) &&
                data.TryGetProperty("id", out JsonElement id))
            {
                string? resolved = id.ValueKind switch
                {
                    JsonValueKind.String => id.GetString(),
                    JsonValueKind.Number => id.GetRawText(),
                    _ => null,
                };
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved.Trim();
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (for example a login page or a proxy notice): keep the typed username.
        }

        return entered;
    }

    private const string PropfindBody =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/></d:prop></d:propfind>";

    /// <summary>Builds a PROPFIND asking only for resourcetype, which keeps responses small and fast.</summary>
    private static HttpRequestMessage CreatePropfindRequest(string depth, Uri uri, NextcloudSettings settings)
    {
        HttpRequestMessage request = CreateRequest(new HttpMethod("PROPFIND"), uri, settings);
        request.Headers.TryAddWithoutValidation("Depth", depth);
        request.Content = new StringContent(PropfindBody, Encoding.UTF8, "application/xml");
        return request;
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, NextcloudSettings settings)
    {
        var request = new HttpRequestMessage(method, uri);
        string pair = settings.Username.Trim() + ":" + settings.AppPassword;
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(pair)));
        request.Headers.TryAddWithoutValidation("User-Agent", "Folio/1.0 (Windows)");
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NextcloudException(NextcloudErrorKind.Network, "The Nextcloud server took too long to respond.");
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException ||
            ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
        {
            throw new NextcloudException(NextcloudErrorKind.Certificate, "The server's certificate couldn't be verified.", innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new NextcloudException(NextcloudErrorKind.Network, "The Nextcloud server couldn't be reached.", innerException: ex);
        }
    }

    private static NextcloudException MapStatus(HttpStatusCode status)
    {
        int code = (int)status;
        return code switch
        {
            401 or 403 => new NextcloudException(NextcloudErrorKind.Authentication, "Nextcloud rejected the username or app password.", code),
            404 => new NextcloudException(NextcloudErrorKind.NotFound, "The Nextcloud server or WebDAV endpoint wasn't found.", code),
            _ => new NextcloudException(NextcloudErrorKind.Server, $"Nextcloud returned an error ({code} {status}).", code),
        };
    }
}
