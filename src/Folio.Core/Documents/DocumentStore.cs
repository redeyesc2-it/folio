using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Folio.Core.Imaging;
using Folio.Core.Models;

namespace Folio.Core.Documents;

/// <summary>
/// Local, file-based library. Each folio lives in its own folder with a JSON manifest and the
/// untouched original page images. Nothing is written outside the library root.
/// </summary>
public sealed partial class DocumentStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _root;

    public DocumentStore(string? root = null)
    {
        _root = Path.GetFullPath(root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio", "Library"));
        Directory.CreateDirectory(_root);
    }

    public string Root => _root;

    public static string CreateDefaultTitle() =>
        $"Scan — {DateTime.Now.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";

    public FolioDocument CreateDocument(string? title = null)
    {
        var now = DateTime.UtcNow;
        var document = new FolioDocument
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Title = NormalizeTitle(title),
            CreatedAt = now,
            UpdatedAt = now,
        };

        Directory.CreateDirectory(GetPagesFolder(document.Id));
        return document;
    }

    /// <summary>Copies an image into the folio and appends a new untouched page.</summary>
    public PageDocument AddPage(FolioDocument document, byte[] imageBytes, int sourceDpi = 150)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureValidId(document.Id);

        var (width, height) = ImageLoader.Probe(imageBytes);
        var extension = ImageLoader.DetectExtension(imageBytes);
        var page = new PageDocument
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            OriginalWidth = width,
            OriginalHeight = height,
            SourceDpi = Math.Clamp(sourceDpi, 72, 1200),
            AddedAt = DateTime.UtcNow,
        };
        page.SourceFile = $"pages/{page.Id}{extension}";

        string pagesFolder = GetPagesFolder(document.Id);
        Directory.CreateDirectory(pagesFolder);
        File.WriteAllBytes(Path.Combine(pagesFolder, page.Id + extension), imageBytes);

        document.Pages.Add(page);
        document.UpdatedAt = DateTime.UtcNow;
        return page;
    }

    public void Save(FolioDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureValidId(document.Id);

        document.Title = NormalizeTitle(document.Title);
        document.UpdatedAt = DateTime.UtcNow;

        string folder = GetDocumentFolder(document.Id);
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, "document.json");
        string temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(document, JsonOptions), new UTF8Encoding(false));
        File.Move(temporary, target, true);
    }

    public FolioDocument? Load(string id)
    {
        if (!IsValidId(id))
        {
            return null;
        }

        string manifest = Path.Combine(GetDocumentFolder(id), "document.json");
        if (!File.Exists(manifest))
        {
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize<FolioDocument>(File.ReadAllText(manifest), JsonOptions);
            if (document is null || document.Id != id)
            {
                return null;
            }

            document.Pages ??= new List<PageDocument>();
            foreach (var page in document.Pages)
            {
                page.Strokes ??= new List<Stroke>();
                page.Crop = page.Crop?.Normalized();
                page.Rotation = ((page.Rotation % 360) + 360) % 360;
            }

            return document;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public IReadOnlyList<FolioDocument> LoadAll()
    {
        var documents = new List<FolioDocument>();
        if (!Directory.Exists(_root))
        {
            return documents;
        }

        foreach (string folder in Directory.EnumerateDirectories(_root))
        {
            string id = Path.GetFileName(folder);
            var document = Load(id);
            if (document is not null)
            {
                documents.Add(document);
            }
        }

        return documents.OrderByDescending(d => d.UpdatedAt).ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<DocumentSummary> ListSummaries() =>
        LoadAll().Select(d => new DocumentSummary(d.Id, d.Title, d.Pages.Count, d.UpdatedAt)).ToList();

    public void Delete(string id)
    {
        EnsureValidId(id);
        string folder = GetDocumentFolder(id);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    public byte[] ReadPageSource(FolioDocument document, PageDocument page)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(page);
        return File.ReadAllBytes(ResolvePagePath(document.Id, page.SourceFile));
    }

    public string ResolvePagePath(string documentId, string sourceFile)
    {
        EnsureValidId(documentId);
        if (string.IsNullOrWhiteSpace(sourceFile))
        {
            throw new InvalidDataException("The page has no source image.");
        }

        string folder = GetDocumentFolder(documentId);
        string relative = sourceFile.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(folder, relative));
        string prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The page image points outside the document folder.");
        }

        return full;
    }

    private string GetDocumentFolder(string id) => Path.Combine(_root, id);

    private string GetPagesFolder(string id) => Path.Combine(GetDocumentFolder(id), "pages");

    private static string NormalizeTitle(string? title)
    {
        string value = (title ?? string.Empty).Trim();
        return string.IsNullOrEmpty(value) ? CreateDefaultTitle() : value;
    }

    private static void EnsureValidId(string id)
    {
        if (!IsValidId(id))
        {
            throw new ArgumentException("The document id is not valid.", nameof(id));
        }
    }

    private static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    [GeneratedRegex("^[a-z0-9]{10,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
