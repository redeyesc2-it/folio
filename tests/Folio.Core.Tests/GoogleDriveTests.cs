using System.Net;
using System.Text;
using System.Text.Json;
using Folio.Core.Cloud;
using Xunit;

namespace Folio.Core.Tests;

public sealed class GoogleDriveTests
{
    private static GoogleDriveSettings Settings(string folder = "Folio", bool autoUpload = false) => new()
    {
        ClientId = "client-123.apps.googleusercontent.com",
        ClientSecret = "client-secret-xyz",
        RefreshToken = "refresh-token-abc",
        AccountEmail = "alice@example.com",
        Folder = folder,
        AutoUpload = autoUpload,
    };

    private sealed record Sent(string Method, Uri Uri, string? Authorization, string? ContentType, byte[] Body, string Text);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<Sent, HttpResponseMessage> _respond;

        public FakeHandler(Func<Sent, HttpResponseMessage> respond)
        {
            _respond = respond;
        }

        public List<Sent> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content is null
                ? Array.Empty<byte>()
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var sent = new Sent(
                request.Method.Method,
                request.RequestUri!,
                request.Headers.Authorization?.ToString(),
                request.Content?.Headers.ContentType?.ToString(),
                body,
                Encoding.UTF8.GetString(body));
            Requests.Add(sent);
            return _respond(sent);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Base64Url(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string MakeIdToken(string email) =>
        Base64Url("{\"alg\":\"none\"}") + "." + Base64Url($"{{\"email\":\"{email}\"}}") + ".";

    private static HttpResponseMessage TokenResponse(
        string accessToken = "access-1",
        string? refreshToken = "refresh-new",
        string? email = "alice@example.com",
        int expiresIn = 3600)
    {
        var payload = new Dictionary<string, object?>
        {
            ["access_token"] = accessToken,
            ["token_type"] = "Bearer",
            ["expires_in"] = expiresIn,
        };
        if (!string.IsNullOrEmpty(refreshToken))
        {
            payload["refresh_token"] = refreshToken;
        }

        if (email is not null)
        {
            payload["id_token"] = MakeIdToken(email);
        }

        return Json(JsonSerializer.Serialize(payload));
    }

    private static Dictionary<string, string> Query(Uri uri)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string query = uri.Query.TrimStart('?');
        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=');
            string key = equals >= 0 ? pair[..equals] : pair;
            string value = equals >= 0 ? pair[(equals + 1)..] : string.Empty;
            result[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(value);
        }

        return result;
    }

    private static Dictionary<string, string> Form(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=');
            string key = equals >= 0 ? pair[..equals] : pair;
            string value = equals >= 0 ? pair[(equals + 1)..] : string.Empty;
            result[Uri.UnescapeDataString(key.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }

        return result;
    }

    // ───────────────────────────── OAuth helpers ─────────────────────────────

    [Fact]
    public void BuildAuthorizationUrl_contains_pkce_offline_parameters()
    {
        GoogleDriveSettings settings = Settings();
        string verifier = GoogleDriveClient.CreateCodeVerifier();
        string challenge = GoogleDriveClient.CreateCodeChallenge(verifier);
        string url = GoogleDriveClient.BuildAuthorizationUrl(settings, "http://127.0.0.1:4567/", "state-123", challenge);

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url, StringComparison.Ordinal);
        Dictionary<string, string> query = Query(new Uri(url));
        Assert.Equal(settings.ClientId, query["client_id"]);
        Assert.Equal("http://127.0.0.1:4567/", query["redirect_uri"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Contains("https://www.googleapis.com/auth/drive", query["scope"], StringComparison.Ordinal);
        Assert.Contains("openid", query["scope"], StringComparison.Ordinal);
        Assert.Equal("offline", query["access_type"]);
        Assert.Equal("consent", query["prompt"]);
        Assert.Equal("state-123", query["state"]);
        Assert.Equal(challenge, query["code_challenge"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.DoesNotContain(verifier, url, StringComparison.Ordinal);
        Assert.InRange(verifier.Length, 43, 128);
        Assert.NotEqual(verifier, GoogleDriveClient.CreateCodeVerifier());
    }

    [Fact]
    public void CodeChallenge_matches_the_rfc7636_example()
    {
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            GoogleDriveClient.CreateCodeChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void BuildAuthorizationUrl_requires_a_client_id()
    {
        GoogleDriveException error = Assert.Throws<GoogleDriveException>(
            () => GoogleDriveClient.BuildAuthorizationUrl(new GoogleDriveSettings(), "http://127.0.0.1:1/", "s", "c"));
        Assert.Equal(GoogleDriveErrorKind.NotConfigured, error.Kind);
    }

    [Theory]
    [InlineData("/?code=4%2F0AbC&state=xyz", true, "4/0AbC", null, "xyz")]
    [InlineData("/callback?error=access_denied&state=xyz", true, null, "access_denied", "xyz")]
    [InlineData("/favicon.ico", false, null, null, null)]
    [InlineData("/?state=xyz", false, null, null, "xyz")]
    public void ParseCallback_reads_the_loopback_query(string target, bool isCallback, string? code, string? error, string? state)
    {
        GoogleOAuthCallback callback = GoogleDriveClient.ParseCallback(target);

        Assert.Equal(isCallback, callback.IsCallback);
        Assert.Equal(code, callback.Code);
        Assert.Equal(error, callback.Error);
        Assert.Equal(state, callback.State);
    }

    [Fact]
    public async Task ExchangeCode_posts_the_pkce_form_and_parses_tokens_and_email()
    {
        var handler = new FakeHandler(_ => TokenResponse("access-9", "refresh-9", "alice@example.com", 3599));
        var client = new GoogleDriveClient(handler);

        GoogleTokenResult result = await client.ExchangeCodeAsync(
            Settings(), "auth-code-1", "http://127.0.0.1:4567/", "verifier-1");

        Assert.Equal("access-9", result.AccessToken);
        Assert.Equal("refresh-9", result.RefreshToken);
        Assert.Equal("alice@example.com", result.Email);
        Assert.Equal(3599, result.ExpiresIn);

        Sent sent = Assert.Single(handler.Requests);
        Assert.Equal("POST", sent.Method);
        Assert.Equal("https://oauth2.googleapis.com/token", sent.Uri.AbsoluteUri);
        Assert.Equal("application/x-www-form-urlencoded", sent.ContentType);
        Dictionary<string, string> form = Form(sent.Text);
        Assert.Equal("auth-code-1", form["code"]);
        Assert.Equal("client-123.apps.googleusercontent.com", form["client_id"]);
        Assert.Equal("client-secret-xyz", form["client_secret"]);
        Assert.Equal("http://127.0.0.1:4567/", form["redirect_uri"]);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("verifier-1", form["code_verifier"]);
    }

    [Fact]
    public async Task ExchangeCode_omits_an_empty_client_secret()
    {
        var handler = new FakeHandler(_ => TokenResponse());
        var client = new GoogleDriveClient(handler);

        await client.ExchangeCodeAsync(Settings() with { ClientSecret = "" }, "c", "http://127.0.0.1:1/", "v");

        Assert.False(Form(Assert.Single(handler.Requests).Text).ContainsKey("client_secret"));
    }

    [Theory]
    [InlineData("{\"error\":\"invalid_client\"}", HttpStatusCode.Unauthorized, GoogleDriveErrorKind.InvalidClient)]
    [InlineData("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest, GoogleDriveErrorKind.Authentication)]
    [InlineData("{\"error\":\"access_denied\"}", HttpStatusCode.BadRequest, GoogleDriveErrorKind.Authentication)]
    public async Task ExchangeCode_maps_token_errors(string body, HttpStatusCode status, GoogleDriveErrorKind expected)
    {
        var client = new GoogleDriveClient(new FakeHandler(_ => Json(body, status)));

        GoogleDriveException error = await Assert.ThrowsAsync<GoogleDriveException>(
            () => client.ExchangeCodeAsync(Settings(), "c", "http://127.0.0.1:1/", "v"));

        Assert.Equal(expected, error.Kind);
    }

    // ───────────────────────────── Connection test ─────────────────────────────

    [Fact]
    public async Task TestConnection_refreshes_token_reads_profile_and_caches_the_token()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint)
            {
                return TokenResponse("access-1", null, null);
            }

            if (sent.Uri.AbsolutePath == "/drive/v3/about")
            {
                return Json("{\"user\":{\"emailAddress\":\"alice@gmail.com\",\"displayName\":\"Alice Martin\"}}");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = new GoogleDriveClient(handler);

        GoogleAccountInfo account = await client.TestConnectionAsync(Settings());
        GoogleAccountInfo cached = await client.TestConnectionAsync(Settings());

        Assert.Equal("alice@gmail.com", account.Email);
        Assert.Equal("Alice Martin", account.DisplayName);
        Assert.Equal(account, cached);
        // One token refresh, then a profile lookup for each of the two calls: the second call reuses the cached token.
        Assert.Equal(["POST", "GET", "GET"], handler.Requests.Select(r => r.Method).ToArray());
        Assert.Equal("Bearer access-1", handler.Requests[2].Authorization);
        Sent refresh = handler.Requests[0];
        Assert.Equal("POST", refresh.Method);
        Assert.Equal("https://oauth2.googleapis.com/token", refresh.Uri.AbsoluteUri);
        Dictionary<string, string> form = Form(refresh.Text);
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("refresh-token-abc", form["refresh_token"]);
        Assert.Equal("client-123.apps.googleusercontent.com", form["client_id"]);
        Assert.Equal("client-secret-xyz", form["client_secret"]);

        Sent about = handler.Requests[1];
        Assert.Equal("GET", about.Method);
        Assert.Equal("Bearer access-1", about.Authorization);
        Assert.Contains("user(emailAddress,displayName)", about.Uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestConnection_requires_a_client_and_refresh_token()
    {
        var client = new GoogleDriveClient(new FakeHandler(_ => TokenResponse()));

        GoogleDriveException noClient = await Assert.ThrowsAsync<GoogleDriveException>(
            () => client.TestConnectionAsync(Settings() with { ClientId = "" }));
        Assert.Equal(GoogleDriveErrorKind.NotConfigured, noClient.Kind);

        GoogleDriveException noToken = await Assert.ThrowsAsync<GoogleDriveException>(
            () => client.TestConnectionAsync(Settings() with { RefreshToken = "" }));
        Assert.Equal(GoogleDriveErrorKind.NotSignedIn, noToken.Kind);
    }

    [Fact]
    public async Task Refresh_token_rejected_maps_to_authentication()
    {
        var client = new GoogleDriveClient(new FakeHandler(_ => Json("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest)));

        GoogleDriveException error = await Assert.ThrowsAsync<GoogleDriveException>(() => client.TestConnectionAsync(Settings()));

        Assert.Equal(GoogleDriveErrorKind.Authentication, error.Kind);
    }

    // ───────────────────────────── Folders ─────────────────────────────

    [Fact]
    public async Task ListFolders_builds_paths_from_parents_and_follows_pages()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint)
            {
                return TokenResponse("access-1", null, null);
            }

            Dictionary<string, string> query = Query(sent.Uri);
            if (!query.TryGetValue("pageToken", out string? pageToken))
            {
                return Json("{\"nextPageToken\":\"page-2\",\"files\":[" +
                    "{\"id\":\"f1\",\"name\":\"Archive\",\"parents\":[\"root\"]}," +
                    "{\"id\":\"f2\",\"name\":\"Scans\",\"parents\":[\"f1\"]}," +
                    "{\"id\":\"f3\",\"name\":\"Clients\",\"parents\":[\"root\"]}]}");
            }

            Assert.Equal("page-2", pageToken);
            return Json("{\"files\":[{\"id\":\"f4\",\"name\":\"2026\",\"parents\":[\"f2\"]}]}");
        });
        var client = new GoogleDriveClient(handler);

        IReadOnlyList<string> folders = await client.ListFoldersAsync(Settings());

        Assert.Equal(["Archive", "Archive/Scans", "Archive/Scans/2026", "Clients"], folders);
        Sent list = handler.Requests[1];
        Assert.Equal("GET", list.Method);
        Assert.Equal("Bearer access-1", list.Authorization);
        Assert.Equal("/drive/v3/files", list.Uri.AbsolutePath);
        Dictionary<string, string> query = Query(list.Uri);
        Assert.Contains("mimeType='application/vnd.google-apps.folder'", query["q"], StringComparison.Ordinal);
        Assert.Contains("trashed=false", query["q"], StringComparison.Ordinal);
        Assert.Equal("nextPageToken,files(id,name,parents)", query["fields"]);
        Assert.Equal("page-2", Query(handler.Requests[2].Uri)["pageToken"]);
    }

    // ───────────────────────────── Upload ─────────────────────────────

    [Fact]
    public async Task Upload_creates_folders_and_posts_a_multipart_pdf()
    {
        var created = new List<(string Name, string Parent)>();
        var handler = new FakeHandler(sent =>
        {
            if (sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint)
            {
                return TokenResponse("access-1", null, null);
            }

            Dictionary<string, string> query = Query(sent.Uri);
            if (sent.Method == "GET" && sent.Uri.AbsolutePath == "/drive/v3/files")
            {
                Assert.Equal("Bearer access-1", sent.Authorization);
                return Json("{\"files\":[]}");
            }

            if (sent.Method == "POST" && sent.Uri.AbsolutePath == "/drive/v3/files")
            {
                using JsonDocument doc = JsonDocument.Parse(sent.Text);
                string name = doc.RootElement.GetProperty("name").GetString()!;
                string parent = doc.RootElement.GetProperty("parents")[0].GetString()!;
                Assert.Equal("application/vnd.google-apps.folder", doc.RootElement.GetProperty("mimeType").GetString());
                created.Add((name, parent));
                return Json($"{{\"id\":\"folder-{created.Count}\",\"name\":\"{name}\"}}");
            }

            if (sent.Method == "POST" && sent.Uri.AbsolutePath == "/upload/drive/v3/files")
            {
                Assert.Equal("multipart", query["uploadType"]);
                Assert.Equal("Bearer access-1", sent.Authorization);
                Assert.StartsWith("multipart/related", sent.ContentType, StringComparison.Ordinal);
                string text = sent.Text;
                Assert.Contains("Content-Type: application/json", text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Content-Type: application/pdf", text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"name\":\"Scan 28 Dec.pdf\"", text, StringComparison.Ordinal);
                Assert.Contains("\"parents\":[\"folder-2\"]", text, StringComparison.Ordinal);
                Assert.Contains("%PDF-1.7", text, StringComparison.Ordinal);
                return Json("{\"id\":\"file-1\",\"name\":\"Scan 28 Dec.pdf\"}");
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        var client = new GoogleDriveClient(handler);
        byte[] pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nbody");

        GoogleDriveUploadResult result = await client.UploadFileAsync(Settings(folder: "Folio/Scans"), "Scan 28 Dec.pdf", pdf, "application/pdf");

        Assert.Equal("file-1", result.Id);
        Assert.Equal("Scan 28 Dec.pdf", result.FileName);
        Assert.Equal("Folio/Scans", result.Folder);
        Assert.Equal([("Folio", "root"), ("Scans", "folder-1")], created);
        Assert.Equal(
            ["POST", "GET", "POST", "GET", "POST", "POST"],
            handler.Requests.Select(r => r.Method).ToArray());

        string firstQuery = Query(handler.Requests[1].Uri)["q"];
        Assert.Contains("name = 'Folio'", firstQuery, StringComparison.Ordinal);
        Assert.Contains("'root' in parents", firstQuery, StringComparison.Ordinal);
        string secondQuery = Query(handler.Requests[3].Uri)["q"];
        Assert.Contains("name = 'Scans'", secondQuery, StringComparison.Ordinal);
        Assert.Contains("'folder-1' in parents", secondQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_reuses_an_existing_folder_and_escapes_quotes_in_names()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint)
            {
                return TokenResponse("access-1", null, null);
            }

            if (sent.Method == "GET" && sent.Uri.AbsolutePath == "/drive/v3/files")
            {
                Assert.Contains("name = 'O\\'Brien'", Query(sent.Uri)["q"], StringComparison.Ordinal);
                return Json("{\"files\":[{\"id\":\"existing-folder\",\"name\":\"O'Brien\"}]}");
            }

            if (sent.Method == "POST" && sent.Uri.AbsolutePath == "/upload/drive/v3/files")
            {
                Assert.Contains("\"parents\":[\"existing-folder\"]", sent.Text, StringComparison.Ordinal);
                return Json("{\"id\":\"file-2\",\"name\":\"report.pdf\"}");
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        var client = new GoogleDriveClient(handler);

        GoogleDriveUploadResult result = await client.UploadFileAsync(Settings(folder: "O'Brien"), "report.pdf", [1, 2, 3], "application/pdf");

        Assert.Equal("file-2", result.Id);
        Assert.Equal(3, handler.Requests.Count);
        Assert.DoesNotContain(handler.Requests, r => r.Method == "POST" && r.Uri.AbsolutePath == "/drive/v3/files");
    }

    [Fact]
    public async Task Upload_maps_api_errors()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint)
            {
                return TokenResponse("access-1", null, null);
            }

            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });
        var client = new GoogleDriveClient(handler);

        GoogleDriveException error = await Assert.ThrowsAsync<GoogleDriveException>(
            () => client.UploadFileAsync(Settings(), "report.pdf", [1], "application/pdf"));

        Assert.Equal(GoogleDriveErrorKind.Forbidden, error.Kind);
        Assert.Equal(403, error.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, GoogleDriveErrorKind.Authentication)]
    [InlineData(HttpStatusCode.Forbidden, GoogleDriveErrorKind.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, GoogleDriveErrorKind.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, GoogleDriveErrorKind.Server)]
    public async Task ListFolders_maps_http_errors(HttpStatusCode status, GoogleDriveErrorKind expected)
    {
        var handler = new FakeHandler(sent => sent.Uri.AbsoluteUri == GoogleDriveClient.TokenEndpoint
            ? TokenResponse("access-1", null, null)
            : new HttpResponseMessage(status));
        var client = new GoogleDriveClient(handler);

        GoogleDriveException error = await Assert.ThrowsAsync<GoogleDriveException>(() => client.ListFoldersAsync(Settings()));

        Assert.Equal(expected, error.Kind);
        Assert.Equal((int)status, error.StatusCode);
    }

    [Fact]
    public async Task Network_and_certificate_failures_map_to_kinds()
    {
        var offline = new GoogleDriveClient(new FakeHandler(_ => throw new HttpRequestException("connection refused")));
        GoogleDriveException network = await Assert.ThrowsAsync<GoogleDriveException>(() => offline.TestConnectionAsync(Settings()));
        Assert.Equal(GoogleDriveErrorKind.Network, network.Kind);

        var tls = new GoogleDriveClient(new FakeHandler(_ =>
            throw new HttpRequestException("The SSL connection could not be established.", new System.Security.Authentication.AuthenticationException("bad cert"))));
        GoogleDriveException certificate = await Assert.ThrowsAsync<GoogleDriveException>(() => tls.TestConnectionAsync(Settings()));
        Assert.Equal(GoogleDriveErrorKind.Certificate, certificate.Kind);
    }

    // ───────────────────────────── Settings persistence ─────────────────────────────

    [Fact]
    public void SettingsStore_round_trips_and_encrypts_secrets()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "nested", "gdrive.json");
        var store = new GoogleDriveSettingsStore(path);
        var saved = new GoogleDriveSettings
        {
            ClientId = "client-123.apps.googleusercontent.com",
            ClientSecret = "super-secret-client-secret",
            RefreshToken = "super-secret-refresh-token",
            AccountEmail = "alice@gmail.com",
            Folder = "Archive/Scans",
            AutoUpload = true,
            SavedFolders = ["Archive/Scans", "Clients/2026"],
        };

        store.Save(saved);
        GoogleDriveSettings loaded = store.Load();
        string raw = File.ReadAllText(path);

        Assert.Equal(saved, loaded);
        Assert.Equal(["Archive/Scans", "Clients/2026"], loaded.SavedFolders);
        Assert.DoesNotContain("super-secret-client-secret", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-refresh-token", raw, StringComparison.Ordinal);
        Assert.Contains("clientSecretProtected", raw, StringComparison.Ordinal);
        Assert.Contains("refreshTokenProtected", raw, StringComparison.Ordinal);
        Assert.Contains("savedFolders", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsStore_returns_empty_for_missing_or_corrupt_files()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "gdrive.json");

        Assert.Equal(GoogleDriveSettings.Empty, new GoogleDriveSettingsStore(path).Load());

        File.WriteAllText(path, "{ not json");
        Assert.Equal(GoogleDriveSettings.Empty, new GoogleDriveSettingsStore(path).Load());
    }

    [Fact]
    public void SettingsStore_keeps_missing_secrets_empty()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "gdrive.json");
        var store = new GoogleDriveSettingsStore(path);

        store.Save(new GoogleDriveSettings { ClientId = "client-id" });
        GoogleDriveSettings loaded = store.Load();

        Assert.Equal("client-id", loaded.ClientId);
        Assert.Equal(string.Empty, loaded.ClientSecret);
        Assert.Equal(string.Empty, loaded.RefreshToken);
        Assert.False(loaded.IsSignedIn);
        Assert.Equal(["Folio"], loaded.SavedFolders);
    }
}
