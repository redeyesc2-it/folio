using System.Net;
using System.Text;
using Folio.Core.Cloud;
using Xunit;

namespace Folio.Core.Tests;

public sealed class NextcloudTests
{
    private static NextcloudSettings Settings(string folder = "Folio", bool autoUpload = false) => new()
    {
        ServerUrl = "https://cloud.example.com",
        Username = "alice",
        AppPassword = "app-pass-123",
        Folder = folder,
        AutoUpload = autoUpload,
    };

    private sealed record Sent(string Method, Uri Uri, string? Authorization, byte[]? Body, string? Depth, string? ContentType, string? OcsApiRequest);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<Sent, HttpResponseMessage> _respond;
        private readonly string? _ocsUserId;

        public FakeHandler(Func<Sent, HttpResponseMessage> respond, string? ocsUserId = null)
        {
            _respond = respond;
            _ocsUserId = ocsUserId;
        }

        /// <summary>DAV requests (everything except the OCS user lookup).</summary>
        public List<Sent> Requests { get; } = new();

        public List<Sent> OcsRequests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[]? body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var sent = new Sent(
                request.Method.Method,
                request.RequestUri!,
                request.Headers.Authorization?.Parameter,
                body,
                request.Headers.TryGetValues("Depth", out IEnumerable<string>? depth) ? depth.First() : null,
                request.Content?.Headers.ContentType?.MediaType,
                request.Headers.TryGetValues("OCS-APIRequest", out IEnumerable<string>? ocs) ? ocs.First() : null);

            if (sent.Method == "GET" &&
                sent.Uri.AbsolutePath.EndsWith("/ocs/v2.php/cloud/user", StringComparison.Ordinal))
            {
                OcsRequests.Add(sent);
                if (_ocsUserId is null)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        $"{{\"ocs\":{{\"meta\":{{\"status\":\"ok\",\"statuscode\":200}},\"data\":{{\"id\":\"{_ocsUserId}\"}}}}}}",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            Requests.Add(sent);
            return _respond(sent);
        }
    }

    // ───────────────────────────── URL / folder normalisation ─────────────────────────────

    [Theory]
    [InlineData("cloud.example.com", "https://cloud.example.com")]
    [InlineData("  https://cloud.example.com/  ", "https://cloud.example.com")]
    [InlineData("http://192.168.1.20:8080/nextcloud/", "http://192.168.1.20:8080/nextcloud")]
    [InlineData("cloud.example.com/nextcloud/?foo=bar#x", "https://cloud.example.com/nextcloud")]
    [InlineData("https://cloud.example.com/login", "https://cloud.example.com")]
    [InlineData("https://cloud.example.com/login/", "https://cloud.example.com")]
    [InlineData("https://cloud.example.com/index.php/login", "https://cloud.example.com")]
    [InlineData("https://example.com/nextcloud/index.php/login?redirect_url=/apps/files", "https://example.com/nextcloud")]
    [InlineData("https://cloud.example.com/index.php", "https://cloud.example.com")]
    [InlineData("https://cloud.example.com/remote.php/dav/files/alice/", "https://cloud.example.com")]
    [InlineData("https://example.com/nextcloud/remote.php/dav/files/alice/Documents", "https://example.com/nextcloud")]
    [InlineData("https://cloud.example.com/my-login", "https://cloud.example.com/my-login")]
    public void NormalizeServerUrl_handles_scheme_slashes_and_subpaths(string input, string expected)
    {
        Assert.Equal(expected, NextcloudClient.NormalizeServerUrl(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://cloud.example.com")]
    [InlineData("not a url")]
    public void NormalizeServerUrl_rejects_nonsense(string input)
    {
        NextcloudException error = Assert.Throws<NextcloudException>(() => NextcloudClient.NormalizeServerUrl(input));
        Assert.Equal(NextcloudErrorKind.InvalidUrl, error.Kind);
    }

    [Theory]
    [InlineData(null, "Folio")]
    [InlineData("", "Folio")]
    [InlineData("/", "Folio")]
    [InlineData("..", "Folio")]
    [InlineData("  /Archive//2026 Scans/ ", "Archive/2026 Scans")]
    [InlineData("Archive\\Scans", "Archive/Scans")]
    [InlineData("Folio: Inbox?", "Folio- Inbox-")]
    public void NormalizeFolder_cleans_segments(string? input, string expected)
    {
        Assert.Equal(expected, NextcloudClient.NormalizeFolder(input));
    }

    [Fact]
    public void BuildDavUri_escapes_user_folder_and_file()
    {
        var settings = Settings(folder: "Archive/Été 2026");
        Uri uri = NextcloudClient.BuildDavUri(settings, settings.Folder + "/", "Scan été.pdf");

        Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/Archive/%C3%89t%C3%A9%202026/Scan%20%C3%A9t%C3%A9.pdf", uri.AbsoluteUri);
    }

    [Fact]
    public async Task TestConnection_is_rejected_when_incomplete()
    {
        var client = new NextcloudClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(
            () => client.TestConnectionAsync(new NextcloudSettings { ServerUrl = "https://cloud.example.com", Username = "alice" }));
        Assert.Equal(NextcloudErrorKind.NotConfigured, error.Kind);
    }

    // ───────────────────────────── Test connection ─────────────────────────────

    [Fact]
    public async Task TestConnection_sends_propfind_with_basic_auth()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)207));
        var client = new NextcloudClient(handler);

        await client.TestConnectionAsync(Settings());

        Sent sent = Assert.Single(handler.Requests);
        Assert.Equal("PROPFIND", sent.Method);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/", sent.Uri.AbsoluteUri);
        Assert.Equal("0", sent.Depth);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:app-pass-123")), sent.Authorization);
    }

    [Fact]
    public async Task TestConnection_uses_the_account_user_id_reported_by_ocs()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)207), ocsUserId: "mounir42");
        var client = new NextcloudClient(handler);
        var settings = new NextcloudSettings
        {
            ServerUrl = "https://cloud.example.com",
            Username = "bousbai.mounir@example.com",
            AppPassword = "app-pass-123",
        };

        await client.TestConnectionAsync(settings);

        Sent ocs = Assert.Single(handler.OcsRequests);
        Assert.Equal("GET", ocs.Method);
        Assert.Equal("https://cloud.example.com/ocs/v2.php/cloud/user?format=json", ocs.Uri.AbsoluteUri);
        Assert.Equal("true", ocs.OcsApiRequest);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("bousbai.mounir@example.com:app-pass-123")), ocs.Authorization);

        Sent dav = Assert.Single(handler.Requests);
        Assert.Equal("PROPFIND", dav.Method);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/mounir42/", dav.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Upload_addresses_folders_with_the_resolved_user_id()
    {
        var handler = new FakeHandler(
            sent => sent.Method switch
            {
                "MKCOL" => new HttpResponseMessage(HttpStatusCode.Created),
                "PUT" => new HttpResponseMessage(HttpStatusCode.Created),
                _ => new HttpResponseMessage(HttpStatusCode.BadRequest),
            },
            ocsUserId: "mounir42");
        var client = new NextcloudClient(handler);
        var settings = new NextcloudSettings
        {
            ServerUrl = "https://cloud.example.com",
            Username = "bousbai.mounir@example.com",
            AppPassword = "app-pass-123",
            Folder = "Folio",
        };

        Uri target = await client.UploadFileAsync(settings, "Scan.pdf", [1, 2, 3], "application/pdf");

        Assert.Equal("https://cloud.example.com/remote.php/dav/files/mounir42/Folio/Scan.pdf", target.AbsoluteUri);
        Assert.Equal(
            [
                "https://cloud.example.com/remote.php/dav/files/mounir42/Folio/",
                "https://cloud.example.com/remote.php/dav/files/mounir42/Folio/Scan.pdf",
            ],
            handler.Requests.Select(r => r.Uri.AbsoluteUri).ToArray());
        Sent ocs = Assert.Single(handler.OcsRequests);
        Assert.Equal("https://cloud.example.com/ocs/v2.php/cloud/user?format=json", ocs.Uri.AbsoluteUri);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("bousbai.mounir@example.com:app-pass-123")), ocs.Authorization);
    }

    [Fact]
    public async Task TestConnection_falls_back_to_the_typed_username_when_ocs_is_unavailable()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)207));
        var client = new NextcloudClient(handler);

        await client.TestConnectionAsync(Settings());

        Assert.Single(handler.OcsRequests);
        Sent dav = Assert.Single(handler.Requests);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/", dav.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task TestConnection_maps_401_to_authentication_error()
    {
        var client = new NextcloudClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)));

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(() => client.TestConnectionAsync(Settings()));

        Assert.Equal(NextcloudErrorKind.Authentication, error.Kind);
        Assert.Equal(401, error.StatusCode);
    }

    [Fact]
    public async Task TestConnection_maps_network_failure()
    {
        var client = new NextcloudClient(new FakeHandler(_ => throw new HttpRequestException("connection refused")));

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(() => client.TestConnectionAsync(Settings()));

        Assert.Equal(NextcloudErrorKind.Network, error.Kind);
    }

    [Fact]
    public async Task TestConnection_maps_tls_failure_to_certificate_error()
    {
        var client = new NextcloudClient(new FakeHandler(_ =>
            throw new HttpRequestException("The SSL connection could not be established.", new System.Security.Authentication.AuthenticationException("bad cert"))));

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(() => client.TestConnectionAsync(Settings()));

        Assert.Equal(NextcloudErrorKind.Certificate, error.Kind);
    }

    // ───────────────────────────── Upload ─────────────────────────────

    [Fact]
    public async Task Upload_creates_missing_folder_and_puts_pdf_bytes()
    {
        var handler = new FakeHandler(sent => sent.Method switch
        {
            "MKCOL" => new HttpResponseMessage(HttpStatusCode.Created),
            "PUT" => new HttpResponseMessage(HttpStatusCode.Created),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });
        var client = new NextcloudClient(handler);
        byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0x2D];

        Uri target = await client.UploadFileAsync(Settings(folder: "Folio"), "Scan 28 Dec.pdf", pdf, "application/pdf");

        Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/Folio/Scan%2028%20Dec.pdf", target.AbsoluteUri);
        Assert.Collection(
            handler.Requests,
            mkcol =>
            {
                Assert.Equal("MKCOL", mkcol.Method);
                Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/Folio/", mkcol.Uri.AbsoluteUri);
                Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:app-pass-123")), mkcol.Authorization);
            },
            put =>
            {
                Assert.Equal("PUT", put.Method);
                Assert.Equal(target.AbsoluteUri, put.Uri.AbsoluteUri);
                Assert.Equal(pdf, put.Body);
                Assert.Equal("application/pdf", put.ContentType);
                Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:app-pass-123")), put.Authorization);
            });
    }

    [Fact]
    public async Task Upload_creates_each_folder_in_a_nested_target_and_tolerates_existing_ones()
    {
        var handler = new FakeHandler(sent => sent.Method switch
        {
            "MKCOL" when sent.Uri.AbsolutePath.EndsWith("/Archive/", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.Created),
            "MKCOL" when sent.Uri.AbsolutePath.EndsWith("/Archive/Scans/", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.MethodNotAllowed),
            "PUT" => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.BadRequest),
        });
        var client = new NextcloudClient(handler);

        await client.UploadFileAsync(Settings(folder: "/Archive/Scans/"), "report.pdf", [1, 2, 3], "application/pdf");

        Assert.Equal(
            ["MKCOL", "MKCOL", "PUT"],
            handler.Requests.Select(r => r.Method).ToArray());
        Assert.Equal(
            [
                "https://cloud.example.com/remote.php/dav/files/alice/Archive/",
                "https://cloud.example.com/remote.php/dav/files/alice/Archive/Scans/",
                "https://cloud.example.com/remote.php/dav/files/alice/Archive/Scans/report.pdf",
            ],
            handler.Requests.Select(r => r.Uri.AbsoluteUri).ToArray());
    }

    [Fact]
    public async Task Upload_surfaces_authentication_failure_on_put()
    {
        var handler = new FakeHandler(sent => sent.Method == "MKCOL"
            ? new HttpResponseMessage(HttpStatusCode.MethodNotAllowed)
            : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var client = new NextcloudClient(handler);

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(
            () => client.UploadFileAsync(Settings(), "report.pdf", [1], "application/pdf"));

        Assert.Equal(NextcloudErrorKind.Authentication, error.Kind);
    }

    [Fact]
    public async Task Upload_aborts_before_put_when_folder_is_forbidden()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var client = new NextcloudClient(handler);

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(
            () => client.UploadFileAsync(Settings(folder: "Private"), "report.pdf", [1], "application/pdf"));

        Assert.Equal(NextcloudErrorKind.Authentication, error.Kind);
        Assert.Single(handler.Requests);
    }

    // ───────────────────────────── Settings persistence ─────────────────────────────

    [Fact]
    public void SettingsStore_round_trips_and_encrypts_the_password()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "nested", "nextcloud.json");
        var store = new NextcloudSettingsStore(path);
        var saved = new NextcloudSettings
        {
            ServerUrl = "https://cloud.example.com",
            Username = "alice",
            AppPassword = "super-secret-app-password",
            Folder = "Archive/Scans",
            AutoUpload = true,
            SavedFolders = ["Archive/Scans", "Clients/2026"],
        };

        store.Save(saved);
        NextcloudSettings loaded = store.Load();
        string raw = File.ReadAllText(path);

        Assert.Equal(saved, loaded);
        Assert.Equal(["Archive/Scans", "Clients/2026"], loaded.SavedFolders);
        Assert.DoesNotContain("super-secret-app-password", raw, StringComparison.Ordinal);
        Assert.Contains("passwordProtected", raw, StringComparison.Ordinal);
        Assert.Contains("savedFolders", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsStore_adds_the_current_folder_to_saved_folders_for_legacy_files()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "nextcloud.json");
        File.WriteAllText(path,
            "{\"serverUrl\":\"https://cloud.example.com\",\"username\":\"alice\",\"folder\":\"Archive/Scans\",\"autoUpload\":false,\"passwordProtected\":\"\"}");

        NextcloudSettings loaded = new NextcloudSettingsStore(path).Load();

        Assert.Equal("Archive/Scans", loaded.Folder);
        Assert.Equal(["Archive/Scans"], loaded.SavedFolders);
    }

    [Fact]
    public void Saved_folders_put_the_latest_first_and_remove_duplicates()
    {
        IReadOnlyList<string> saved = CloudFolders.Remember(["Archive/Scans", "Clients/2026", "archive/scans"], "Clients/2026");

        Assert.Equal(["Clients/2026", "Archive/Scans"], saved);
        Assert.Equal(["Folio"], CloudFolders.Remember(null, "  "));
        Assert.Equal(["Folio", "Archive"], CloudFolders.Remember(["Archive", "Folio"], ""));
    }

    [Fact]
    public void SettingsStore_returns_empty_for_missing_or_corrupt_files()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "nextcloud.json");

        Assert.Equal(NextcloudSettings.Empty, new NextcloudSettingsStore(path).Load());

        File.WriteAllText(path, "{ not json");
        Assert.Equal(NextcloudSettings.Empty, new NextcloudSettingsStore(path).Load());
    }

    // ───────────────────────────── Folder listing ─────────────────────────────

    private static HttpResponseMessage Multistatus(string xml) => new((HttpStatusCode)207)
    {
        Content = new StringContent(xml, Encoding.UTF8, "application/xml"),
    };

    private static string PropfindXml(string root, params string[] entries)
    {
        var builder = new StringBuilder();
        builder.Append("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">");
        builder.Append($"<d:response><d:href>{root}</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop></d:propstat></d:response>");
        foreach (string entry in entries)
        {
            string[] parts = entry.Split('|');
            string href = parts[0];
            bool collection = parts.Length > 1 && parts[1] == "dir";
            builder.Append($"<d:response><d:href>{href}</d:href><d:propstat><d:prop><d:resourcetype>");
            if (collection)
            {
                builder.Append("<d:collection/>");
            }

            builder.Append("</d:resourcetype></d:prop></d:propstat></d:response>");
        }

        builder.Append("</d:multistatus>");
        return builder.ToString();
    }

    [Fact]
    public async Task ListFolders_walks_nested_collections_and_decodes_names()
    {
        const string root = "https://cloud.example.com/remote.php/dav/files/alice/";
        var handler = new FakeHandler(sent =>
        {
            if (sent.Method == "PROPFIND" && sent.Depth == "infinity")
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            if (sent.Method != "PROPFIND" || sent.Depth != "1")
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }

            string uri = sent.Uri.AbsoluteUri;
            if (uri == root)
            {
                return Multistatus(PropfindXml("/remote.php/dav/files/alice/",
                    "/remote.php/dav/files/alice/Archive/|dir",
                    "/remote.php/dav/files/alice/Read%20me.pdf",
                    "/remote.php/dav/files/alice/Caf%C3%A9%20%2B%20Co/|dir"));
            }

            if (uri == root + "Archive/")
            {
                return Multistatus(PropfindXml("/remote.php/dav/files/alice/Archive/",
                    "/remote.php/dav/files/alice/Archive/2026/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/report.pdf"));
            }

            if (uri == root + "Archive/2026/" || uri == root + "Caf%C3%A9%20%2B%20Co/")
            {
                return Multistatus(PropfindXml("/remote.php/dav/files/alice/Archive/2026/"));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = new NextcloudClient(handler);

        IReadOnlyList<string> folders = await client.ListFoldersAsync(Settings());

        Assert.Equal(["Archive", "Archive/2026", "Café + Co"], folders);
    }

    [Fact]
    public async Task ListFolders_uses_the_resolved_user_id_and_absolute_hrefs()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Depth == "infinity")
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            if (sent.Uri.AbsolutePath.EndsWith("/files/mounir42/", StringComparison.Ordinal))
            {
                return Multistatus(PropfindXml("https://cloud.example.com/remote.php/dav/files/mounir42/",
                    "https://cloud.example.com/remote.php/dav/files/mounir42/Teams/|dir"));
            }

            return Multistatus(PropfindXml("https://cloud.example.com/remote.php/dav/files/mounir42/Teams/"));
        }, ocsUserId: "mounir42");
        var client = new NextcloudClient(handler);
        var settings = new NextcloudSettings
        {
            ServerUrl = "https://cloud.example.com",
            Username = "bousbai.mounir@example.com",
            AppPassword = "app-pass-123",
        };

        IReadOnlyList<string> folders = await client.ListFoldersAsync(settings);

        Assert.Equal(["Teams"], folders);
        Assert.Equal("infinity", handler.Requests[0].Depth);
        Assert.Equal("1", handler.Requests[1].Depth);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/mounir42/", handler.Requests[0].Uri.AbsoluteUri);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/mounir42/", handler.Requests[1].Uri.AbsoluteUri);
        Assert.DoesNotContain(handler.Requests, r => r.Uri.AbsolutePath.Contains("bousbai", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ListFolders_keeps_a_nextcloud_subfolder_in_the_server_url()
    {
        const string root = "/nextcloud/remote.php/dav/files/alice/";
        var handler = new FakeHandler(sent =>
        {
            if (sent.Depth == "infinity")
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            if (sent.Uri.AbsolutePath == root)
            {
                return Multistatus(PropfindXml(root,
                    root + "Teams/|dir"));
            }

            if (sent.Uri.AbsolutePath == root + "Teams/")
            {
                return Multistatus(PropfindXml(root + "Teams/"));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = new NextcloudClient(handler);
        var settings = Settings() with { ServerUrl = "https://cloud.example.com/nextcloud" };

        IReadOnlyList<string> folders = await client.ListFoldersAsync(settings);

        Assert.Equal(["Teams"], folders);
        Assert.Equal("infinity", handler.Requests[0].Depth);
        Assert.Equal("https://cloud.example.com/nextcloud/remote.php/dav/files/alice/", handler.Requests[1].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task ListFolders_uses_a_single_infinity_depth_request_when_the_server_supports_it()
    {
        var handler = new FakeHandler(sent =>
        {
            if (sent.Method == "PROPFIND" && sent.Depth == "infinity")
            {
                return Multistatus(PropfindXml("/remote.php/dav/files/alice/",
                    "/remote.php/dav/files/alice/Archive/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/Q1/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/Q1/Q2/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/Q1/Q2/Q3/|dir",
                    "/remote.php/dav/files/alice/Archive/2026/Q1/Q2/Q3/Q4/|dir",
                    "/remote.php/dav/files/alice/Read%20me.pdf",
                    "/remote.php/dav/files/alice/Caf%C3%A9%20%2B%20Co/|dir"));
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        var client = new NextcloudClient(handler);

        IReadOnlyList<string> folders = await client.ListFoldersAsync(Settings());

        Assert.Equal(
            ["Archive", "Archive/2026", "Archive/2026/Q1", "Archive/2026/Q1/Q2", "Archive/2026/Q1/Q2/Q3", "Caf\u00e9 + Co"],
            folders);
        Sent sent = Assert.Single(handler.Requests);
        Assert.Equal("infinity", sent.Depth);
        Assert.Equal("https://cloud.example.com/remote.php/dav/files/alice/", sent.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task ListFolders_surfaces_auth_and_network_failures()
    {
        var unauthorized = new NextcloudClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        NextcloudException auth = await Assert.ThrowsAsync<NextcloudException>(() => unauthorized.ListFoldersAsync(Settings()));
        Assert.Equal(NextcloudErrorKind.Authentication, auth.Kind);

        var offline = new NextcloudClient(new FakeHandler(_ => throw new HttpRequestException("connection refused")));
        NextcloudException network = await Assert.ThrowsAsync<NextcloudException>(() => offline.ListFoldersAsync(Settings()));
        Assert.Equal(NextcloudErrorKind.Network, network.Kind);
    }

    [Fact]
    public async Task ListFolders_is_rejected_when_incomplete()
    {
        var client = new NextcloudClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        NextcloudException error = await Assert.ThrowsAsync<NextcloudException>(
            () => client.ListFoldersAsync(new NextcloudSettings { ServerUrl = "https://cloud.example.com", Username = "alice" }));

        Assert.Equal(NextcloudErrorKind.NotConfigured, error.Kind);
    }

    [Fact]
    public void SettingsStore_keeps_an_empty_password_empty()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Path, "nextcloud.json");
        var store = new NextcloudSettingsStore(path);

        store.Save(new NextcloudSettings { ServerUrl = "https://cloud.example.com", Username = "alice" });
        NextcloudSettings loaded = store.Load();

        Assert.Equal(string.Empty, loaded.AppPassword);
        Assert.False(loaded.HasCredentials);
    }
}
