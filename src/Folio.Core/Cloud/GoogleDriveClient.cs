using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Folio.Core.Cloud;

public enum GoogleDriveErrorKind
{
    NotConfigured,
    InvalidClient,
    NotSignedIn,
    AuthDenied,
    Authentication,
    Forbidden,
    NotFound,
    Server,
    Network,
    Certificate,
    Timeout,
}

/// <summary>A Google Drive request or sign-in step that could not be completed.</summary>
public sealed class GoogleDriveException : Exception
{
    public GoogleDriveException(GoogleDriveErrorKind kind, string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        StatusCode = statusCode;
    }

    public GoogleDriveErrorKind Kind { get; }

    public int? StatusCode { get; }
}

public sealed record GoogleTokenResult(string AccessToken, string RefreshToken, string Email, int ExpiresIn);

public sealed record GoogleAccountInfo(string Email, string DisplayName);

public sealed record GoogleSignInResult(string RefreshToken, string Email, string DisplayName);

public sealed record GoogleDriveUploadResult(string Id, string FileName, string Folder);

public sealed record GoogleOAuthCallback(string? Code, string? Error, string? State, bool IsCallback);

/// <summary>
/// Minimal Google Drive client for a desktop app: OAuth 2.0 authorization-code flow with PKCE
/// through a loopback redirect, folder discovery/creation and multipart PDF uploads.
/// </summary>
public sealed class GoogleDriveClient
{
    public const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    public const string ApiBase = "https://www.googleapis.com/drive/v3";
    public const string UploadBase = "https://www.googleapis.com/upload/drive/v3";
    public const string Scope = "https://www.googleapis.com/auth/drive openid email";

    private const string FolderMime = "application/vnd.google-apps.folder";
    private const string AboutUrl = ApiBase + "/about?fields=" + "user(emailAddress,displayName)";
    private const int MaxListedFolders = 2000;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TokenTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;

    private string? _cachedAccessToken;
    private DateTimeOffset _cachedAccessTokenUntil;
    private string _cachedTokenKey = string.Empty;

    public GoogleDriveClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    // ───────────────────────────── Folder paths & PKCE helpers ─────────────────────────────

    /// <summary>Cleans the target folder into safe path segments; falls back to "Folio".</summary>
    public static string NormalizeFolder(string? input) => CloudFolders.Normalize(input);

    /// <summary>Creates a high-entropy PKCE code verifier (43–128 unreserved characters).</summary>
    public static string CreateCodeVerifier() => Base64Url(RandomNumberGenerator.GetBytes(64));

    public static string CreateState() => Base64Url(RandomNumberGenerator.GetBytes(24));

    /// <summary>S256 PKCE challenge for <paramref name="verifier"/>.</summary>
    public static string CreateCodeChallenge(string verifier)
    {
        ArgumentNullException.ThrowIfNull(verifier);
        return Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    }

    /// <summary>Builds the Google consent URL that opens in the user's browser.</summary>
    public static string BuildAuthorizationUrl(GoogleDriveSettings settings, string redirectUri, string state, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string clientId = settings.ClientId.Trim();
        if (clientId.Length == 0)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.NotConfigured, "Enter your Google OAuth client ID.");
        }

        string[] parts =
        [
            "client_id=" + Uri.EscapeDataString(clientId),
            "redirect_uri=" + Uri.EscapeDataString(redirectUri),
            "response_type=code",
            "scope=" + Uri.EscapeDataString(Scope),
            "access_type=offline",
            "prompt=consent",
            "state=" + Uri.EscapeDataString(state),
            "code_challenge=" + Uri.EscapeDataString(codeChallenge),
            "code_challenge_method=S256",
        ];
        return AuthEndpoint + "?" + string.Join("&", parts);
    }

    /// <summary>Parses the query of the loopback callback request (path or full URL).</summary>
    public static GoogleOAuthCallback ParseCallback(string? requestTarget)
    {
        string target = requestTarget ?? string.Empty;
        int fragment = target.IndexOf('#');
        if (fragment >= 0)
        {
            target = target[..fragment];
        }

        int queryStart = target.IndexOf('?');
        if (queryStart < 0)
        {
            return new GoogleOAuthCallback(null, null, null, false);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in target[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=');
            string key = equals >= 0 ? pair[..equals] : pair;
            string value = equals >= 0 ? pair[(equals + 1)..] : string.Empty;
            values[DecodeQuery(key).Replace('+', ' ')] = DecodeQuery(value).Replace('+', ' ');
        }

        values.TryGetValue("code", out string? code);
        values.TryGetValue("error", out string? error);
        values.TryGetValue("state", out string? state);
        bool isCallback = values.ContainsKey("code") || values.ContainsKey("error");
        return new GoogleOAuthCallback(code, error, state, isCallback);
    }

    // ───────────────────────────── OAuth sign-in (loopback + PKCE) ─────────────────────────────

    /// <summary>
    /// Opens the system browser at Google's consent page, waits for the loopback callback,
    /// exchanges the code for tokens and confirms the signed-in Google account.
    /// </summary>
    public async Task<GoogleSignInResult> SignInAsync(
        GoogleDriveSettings settings,
        Action<string> openBrowser,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(openBrowser);
        if (!settings.HasClient)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.NotConfigured, "Enter your Google OAuth client ID.");
        }

        string verifier = CreateCodeVerifier();
        string challenge = CreateCodeChallenge(verifier);
        string state = CreateState();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(SignInTimeout);
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string redirectUri = $"http://127.0.0.1:{port}/";
            string authorizationUrl = BuildAuthorizationUrl(settings, redirectUri, state, challenge);
            openBrowser(authorizationUrl);

            string? code = null;
            while (code is null)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new GoogleDriveException(GoogleDriveErrorKind.Timeout, "Google sign-in timed out.");
                }
                catch (SocketException ex)
                {
                    throw new GoogleDriveException(GoogleDriveErrorKind.Network, "Google sign-in couldn't listen for the browser callback.", innerException: ex);
                }

                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    string? requestLine;
                    try
                    {
                        requestLine = await ReadRequestLineAsync(stream, timeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException)
                    {
                        if (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                        {
                            throw new GoogleDriveException(GoogleDriveErrorKind.Timeout, "Google sign-in timed out.");
                        }

                        if (ex is OperationCanceledException)
                        {
                            throw;
                        }

                        continue;
                    }

                    string target = ExtractRequestTarget(requestLine);
                    GoogleOAuthCallback callback = ParseCallback(target);
                    if (!callback.IsCallback)
                    {
                        await WriteBrowserResponseAsync(stream, 404, "Not found", Page("Folio", "This is not the Google sign-in callback.")).ConfigureAwait(false);
                        continue;
                    }

                    if (!string.Equals(callback.State, state, StringComparison.Ordinal))
                    {
                        await WriteBrowserResponseAsync(stream, 400, "Bad request", Page("Sign-in link expired", "Return to Folio and start the sign-in again.")).ConfigureAwait(false);
                        continue;
                    }

                    if (!string.IsNullOrEmpty(callback.Error))
                    {
                        await WriteBrowserResponseAsync(stream, 200, "OK", Page("Sign-in was not completed", "You can close this tab and return to Folio.")).ConfigureAwait(false);
                        if (callback.Error == "access_denied")
                        {
                            throw new GoogleDriveException(GoogleDriveErrorKind.AuthDenied, "Google sign-in was cancelled or denied.");
                        }

                        throw new GoogleDriveException(GoogleDriveErrorKind.Authentication, $"Google sign-in failed: {callback.Error}");
                    }

                    if (string.IsNullOrEmpty(callback.Code))
                    {
                        await WriteBrowserResponseAsync(stream, 400, "Bad request", Page("Sign-in link incomplete", "Return to Folio and start the sign-in again.")).ConfigureAwait(false);
                        continue;
                    }

                    code = callback.Code;
                    await WriteBrowserResponseAsync(stream, 200, "OK", Page("Signed in", "You can close this tab and return to Folio.")).ConfigureAwait(false);
                }
            }

            GoogleTokenResult token = await ExchangeCodeAsync(settings, code, redirectUri, verifier, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token.RefreshToken))
            {
                throw new GoogleDriveException(GoogleDriveErrorKind.Authentication, "Google didn't return a refresh token.");
            }

            GoogleDriveSettings signedIn = settings with { RefreshToken = token.RefreshToken, AccountEmail = token.Email };
            string email = token.Email;
            string name = string.Empty;
            try
            {
                GoogleAccountInfo account = await GetAccountAsync(signedIn, token.AccessToken, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(account.Email))
                {
                    email = account.Email;
                }

                name = account.DisplayName;
            }
            catch (GoogleDriveException)
            {
                // The token is valid; the profile lookup is only used for the account label.
            }

            return new GoogleSignInResult(token.RefreshToken, email, name);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Exchanges an authorization code for access and refresh tokens.</summary>
    public async Task<GoogleTokenResult> ExchangeCodeAsync(
        GoogleDriveSettings settings,
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = settings.ClientId.Trim(),
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier,
        };
        if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            form["client_secret"] = settings.ClientSecret.Trim();
        }

        TokenResponse token = await RequestTokenAsync(form, cancellationToken).ConfigureAwait(false);
        string refresh = string.IsNullOrWhiteSpace(token.RefreshToken) ? settings.RefreshToken : token.RefreshToken;
        CacheAccessToken(settings with { RefreshToken = refresh }, token.AccessToken, token.ExpiresIn);
        return new GoogleTokenResult(token.AccessToken, refresh, token.Email, token.ExpiresIn);
    }

    /// <summary>Verifies the stored sign-in and returns the Google account's email and name.</summary>
    public async Task<GoogleAccountInfo> TestConnectionAsync(GoogleDriveSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string accessToken = await GetAccessTokenAsync(settings, cancellationToken).ConfigureAwait(false);
        return await GetAccountAsync(settings, accessToken, cancellationToken).ConfigureAwait(false);
    }

    // ───────────────────────────── Drive folders ─────────────────────────────

    /// <summary>Lists every folder in My Drive as a path such as "Folio" or "Archive/Scans".</summary>
    public async Task<IReadOnlyList<string>> ListFoldersAsync(GoogleDriveSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string token = await GetAccessTokenAsync(settings, cancellationToken).ConfigureAwait(false);

        var entries = new List<FolderEntry>();
        string? pageToken = null;
        int pages = 0;
        do
        {
            string query = "mimeType='application/vnd.google-apps.folder' and trashed=false";
            var url = new StringBuilder(ApiBase);
            url.Append("/files?q=").Append(Uri.EscapeDataString(query));
            url.Append("&fields=").Append(Uri.EscapeDataString("nextPageToken,files(id,name,parents)"));
            url.Append("&pageSize=1000&spaces=drive");
            if (!string.IsNullOrEmpty(pageToken))
            {
                url.Append("&pageToken=").Append(Uri.EscapeDataString(pageToken));
            }

            using HttpRequestMessage request = CreateApiRequest(HttpMethod.Get, url.ToString(), token);
            using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw MapStatus(response.StatusCode);
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;
                if (root.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement file in files.EnumerateArray())
                    {
                        string id = GetString(file, "id");
                        string name = GetString(file, "name");
                        if (id.Length == 0 || name.Length == 0)
                        {
                            continue;
                        }

                        string parent = string.Empty;
                        if (file.TryGetProperty("parents", out JsonElement parents) && parents.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in parents.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String)
                                {
                                    parent = item.GetString() ?? string.Empty;
                                    break;
                                }
                            }
                        }

                        entries.Add(new FolderEntry(id, name, parent));
                    }
                }

                pageToken = GetString(root, "nextPageToken");
            }
            catch (JsonException ex)
            {
                throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive returned an unreadable folder list.", innerException: ex);
            }

            pages++;
        }
        while (!string.IsNullOrEmpty(pageToken) && entries.Count < MaxListedFolders && pages < 20);

        var byId = new Dictionary<string, FolderEntry>(StringComparer.Ordinal);
        foreach (FolderEntry entry in entries)
        {
            byId.TryAdd(entry.Id, entry);
        }

        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in byId.Keys)
        {
            string path = ResolveFolderPath(id, byId, resolved, new HashSet<string>(StringComparer.Ordinal));
            if (path.Length > 0)
            {
                paths.Add(path);
            }
        }

        var result = paths.ToList();
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    // ───────────────────────────── Upload ─────────────────────────────

    /// <summary>
    /// Uploads bytes as a new file in the configured folder (creating the folder path when
    /// needed) with a multipart upload and returns the created file's id.
    /// </summary>
    public async Task<GoogleDriveUploadResult> UploadFileAsync(
        GoogleDriveSettings settings,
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

        string token = await GetAccessTokenAsync(settings, cancellationToken).ConfigureAwait(false);
        string folder = CloudFolders.Normalize(settings.Folder);
        string folderId = await EnsureFolderAsync(token, folder, cancellationToken).ConfigureAwait(false);

        string metadata = JsonSerializer.Serialize(new
        {
            name = fileName,
            parents = new[] { folderId },
        });

        var multipart = new MultipartContent("related", "folio" + Guid.NewGuid().ToString("N"));
        var metadataPart = new StringContent(metadata, Encoding.UTF8, "application/json");
        multipart.Add(metadataPart);
        var mediaPart = new ByteArrayContent(bytes);
        mediaPart.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        multipart.Add(mediaPart);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            UploadBase + "/files?uploadType=multipart&fields=" + Uri.EscapeDataString("id,name"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = multipart;

        using HttpResponseMessage response = await SendAsync(request, UploadTimeout, cancellationToken).ConfigureAwait(false);
        string responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw MapStatus(response.StatusCode);
        }

        string id = string.Empty;
        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            id = GetString(document.RootElement, "id");
        }
        catch (JsonException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive returned an unreadable upload response.", innerException: ex);
        }

        if (id.Length == 0)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive didn't return the uploaded file id.");
        }

        return new GoogleDriveUploadResult(id, fileName, folder);
    }

    // ───────────────────────────── Internals ─────────────────────────────

    private static string ResolveFolderPath(
        string id,
        Dictionary<string, FolderEntry> byId,
        Dictionary<string, string> resolved,
        HashSet<string> visiting)
    {
        if (resolved.TryGetValue(id, out string? known))
        {
            return known;
        }

        if (!byId.TryGetValue(id, out FolderEntry? entry))
        {
            return string.Empty;
        }

        if (!visiting.Add(id))
        {
            return entry.Name;
        }

        string parentPath = string.Empty;
        if (entry.ParentId.Length > 0 && entry.ParentId != "root" && byId.ContainsKey(entry.ParentId))
        {
            parentPath = ResolveFolderPath(entry.ParentId, byId, resolved, visiting);
        }

        visiting.Remove(id);
        string path = parentPath.Length == 0 ? entry.Name : parentPath + "/" + entry.Name;
        resolved[id] = path;
        return path;
    }

    private async Task<string> EnsureFolderAsync(string token, string folder, CancellationToken cancellationToken)
    {
        string parentId = "root";
        foreach (string segment in folder.Split('/'))
        {
            string? existing = await FindChildFolderAsync(token, parentId, segment, cancellationToken).ConfigureAwait(false);
            parentId = existing ?? await CreateFolderAsync(token, parentId, segment, cancellationToken).ConfigureAwait(false);
        }

        return parentId;
    }

    private async Task<string?> FindChildFolderAsync(string token, string parentId, string name, CancellationToken cancellationToken)
    {
        string query = $"name = '{EscapeQueryValue(name)}' and mimeType = '{FolderMime}' and '{EscapeQueryValue(parentId)}' in parents and trashed = false";
        var url = new StringBuilder(ApiBase);
        url.Append("/files?q=").Append(Uri.EscapeDataString(query));
        url.Append("&fields=").Append(Uri.EscapeDataString("files(id,name)"));
        url.Append("&pageSize=1&spaces=drive");
        using HttpRequestMessage request = CreateApiRequest(HttpMethod.Get, url.ToString(), token);
        using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw MapStatus(response.StatusCode);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement file in files.EnumerateArray())
                {
                    string id = GetString(file, "id");
                    if (id.Length > 0)
                    {
                        return id;
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive returned an unreadable folder response.", innerException: ex);
        }

        return null;
    }

    private async Task<string> CreateFolderAsync(string token, string parentId, string name, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(new
        {
            name,
            mimeType = FolderMime,
            parents = new[] { parentId },
        });
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            ApiBase + "/files?fields=" + Uri.EscapeDataString("id,name") + "&supportsAllDrives=true");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw MapStatus(response.StatusCode);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            string id = GetString(document.RootElement, "id");
            if (id.Length > 0)
            {
                return id;
            }
        }
        catch (JsonException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive returned an unreadable folder response.", innerException: ex);
        }

        throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive didn't return the new folder id.");
    }

    private async Task<string> GetAccessTokenAsync(GoogleDriveSettings settings, CancellationToken cancellationToken)
    {
        if (!settings.HasClient)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.NotConfigured, "Enter your Google OAuth client ID.");
        }

        if (string.IsNullOrWhiteSpace(settings.RefreshToken))
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.NotSignedIn, "Sign in with Google first.");
        }

        if (_cachedAccessToken is not null &&
            string.Equals(_cachedTokenKey, CacheKey(settings), StringComparison.Ordinal) &&
            DateTimeOffset.UtcNow < _cachedAccessTokenUntil)
        {
            return _cachedAccessToken;
        }

        var form = new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId.Trim(),
            ["refresh_token"] = settings.RefreshToken,
            ["grant_type"] = "refresh_token",
        };
        if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            form["client_secret"] = settings.ClientSecret.Trim();
        }

        TokenResponse token = await RequestTokenAsync(form, cancellationToken).ConfigureAwait(false);
        CacheAccessToken(settings, token.AccessToken, token.ExpiresIn);
        return token.AccessToken;
    }

    private async Task<GoogleAccountInfo> GetAccountAsync(GoogleDriveSettings settings, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, AboutUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw MapStatus(response.StatusCode);
        }

        string email = string.Empty;
        string name = string.Empty;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("user", out JsonElement user) && user.ValueKind == JsonValueKind.Object)
            {
                email = GetString(user, "emailAddress");
                name = GetString(user, "displayName");
            }
        }
        catch (JsonException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google Drive returned an unreadable profile response.", innerException: ex);
        }

        if (email.Length == 0)
        {
            email = settings.AccountEmail;
        }

        return new GoogleAccountInfo(email, name);
    }

    private async Task<TokenResponse> RequestTokenAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using HttpResponseMessage response = await SendAsync(request, TokenTimeout, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string? code = ReadJsonString(body, "error");
            int status = (int)response.StatusCode;
            if (code is "invalid_client" or "unauthorized_client")
            {
                throw new GoogleDriveException(GoogleDriveErrorKind.InvalidClient, "Google rejected the OAuth client ID or secret.", status);
            }

            if (code is "invalid_grant" or "invalid_request" or "access_denied" or "invalid_scope")
            {
                throw new GoogleDriveException(GoogleDriveErrorKind.Authentication, $"Google sign-in was rejected ({code}).", status);
            }

            throw MapStatus(response.StatusCode);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            string access = GetString(root, "access_token");
            if (access.Length == 0)
            {
                throw new GoogleDriveException(GoogleDriveErrorKind.Authentication, "Google didn't return an access token.");
            }

            string refresh = GetString(root, "refresh_token");
            int expiresIn = 3600;
            if (root.TryGetProperty("expires_in", out JsonElement expires))
            {
                if (expires.ValueKind == JsonValueKind.Number && expires.TryGetInt32(out int numeric))
                {
                    expiresIn = numeric;
                }
                else if (expires.ValueKind == JsonValueKind.String && int.TryParse(expires.GetString(), out int parsed))
                {
                    expiresIn = parsed;
                }
            }

            string email = string.Empty;
            string idToken = GetString(root, "id_token");
            if (idToken.Length > 0)
            {
                email = ReadEmailFromIdToken(idToken);
            }

            return new TokenResponse(access, refresh, email, expiresIn);
        }
        catch (JsonException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Server, "Google returned an unreadable token response.", innerException: ex);
        }
    }

    private void CacheAccessToken(GoogleDriveSettings settings, string accessToken, int expiresIn)
    {
        _cachedAccessToken = accessToken;
        _cachedTokenKey = CacheKey(settings);
        int lifetime = expiresIn <= 0 ? 3600 : expiresIn;
        _cachedAccessTokenUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, lifetime - 60));
    }

    private static string CacheKey(GoogleDriveSettings settings) =>
        settings.ClientId.Trim() + "\n" + settings.RefreshToken;

    private static string ReadEmailFromIdToken(string jwt)
    {
        int first = jwt.IndexOf('.');
        int second = first >= 0 ? jwt.IndexOf('.', first + 1) : -1;
        if (first < 0 || second <= first + 1)
        {
            return string.Empty;
        }

        string payload = jwt[(first + 1)..second];
        payload = payload.Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - payload.Length % 4) % 4), '=');
        try
        {
            byte[] json = Convert.FromBase64String(payload);
            using JsonDocument document = JsonDocument.Parse(json);
            return GetString(document.RootElement, "email");
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return string.Empty;
        }
    }

    private static HttpRequestMessage CreateApiRequest(HttpMethod method, string url, string accessToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", "Folio/1.0 (Windows)");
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
            throw new GoogleDriveException(GoogleDriveErrorKind.Network, "Google Drive took too long to respond.");
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException ||
            ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Certificate, "Google's certificate couldn't be verified.", innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new GoogleDriveException(GoogleDriveErrorKind.Network, "Google Drive couldn't be reached.", innerException: ex);
        }
    }

    private static GoogleDriveException MapStatus(HttpStatusCode status)
    {
        int code = (int)status;
        return code switch
        {
            401 => new GoogleDriveException(GoogleDriveErrorKind.Authentication, "Google rejected the sign-in. Sign in again.", code),
            403 => new GoogleDriveException(GoogleDriveErrorKind.Forbidden, "Google Drive denied access to this item.", code),
            404 => new GoogleDriveException(GoogleDriveErrorKind.NotFound, "That Google Drive item wasn't found.", code),
            _ => new GoogleDriveException(GoogleDriveErrorKind.Server, $"Google Drive returned an error ({code} {status}).", code),
        };
    }

    private static string EscapeQueryValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    private static string GetString(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(property, out JsonElement value) &&
            value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ReadJsonString(string body, string property)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return GetString(document.RootElement, property);
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static string DecodeQuery(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<string?> ReadRequestLineAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (text.Length < 16384)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            text.Append(Encoding.ASCII.GetString(buffer, 0, read));
            if (text.ToString().Contains("\r\n", StringComparison.Ordinal) || text.ToString().Contains('\n'))
            {
                break;
            }
        }

        string all = text.ToString();
        int end = all.IndexOf('\n');
        if (end < 0)
        {
            end = all.Length;
        }

        return all[..end].Trim();
    }

    private static string ExtractRequestTarget(string? requestLine)
    {
        if (string.IsNullOrWhiteSpace(requestLine))
        {
            return string.Empty;
        }

        string[] parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : requestLine;
    }

    private static async Task WriteBrowserResponseAsync(NetworkStream stream, int statusCode, string reason, string html)
    {
        byte[] body = Encoding.UTF8.GetBytes(html);
        string headers =
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers)).ConfigureAwait(false);
            await stream.WriteAsync(body).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The browser closed the connection early; the flow continues regardless.
        }
    }

    private static string Page(string title, string message) =>
        "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
        $"<title>{WebUtility.HtmlEncode(title)} · Folio</title></head>" +
        "<body style=\"margin:0;font-family:'Segoe UI',system-ui,sans-serif;background:#0a1022;color:#f5f7fd;display:flex;min-height:100vh;align-items:center;justify-content:center\">" +
        "<main style=\"max-width:420px;padding:32px;text-align:center;background:#101830;border:1px solid #2d3b68;border-radius:20px\">" +
        "<div style=\"font-size:12px;letter-spacing:.16em;font-weight:600;color:#9aa8c8;margin-bottom:10px\">FOLIO · GOOGLE DRIVE</div>" +
        $"<h1 style=\"margin:0 0 10px;font-size:22px\">{WebUtility.HtmlEncode(title)}</h1>" +
        $"<p style=\"margin:0;line-height:1.55;color:#9aa8c8\">{WebUtility.HtmlEncode(message)}</p>" +
        "</main></body></html>";

    private sealed record FolderEntry(string Id, string Name, string ParentId);

    private sealed record TokenResponse(string AccessToken, string RefreshToken, string Email, int ExpiresIn);
}
