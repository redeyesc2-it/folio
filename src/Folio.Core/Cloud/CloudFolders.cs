using System.Text;

namespace Folio.Core.Cloud;

/// <summary>Shared folder-path helpers for the cloud destinations.</summary>
public static class CloudFolders
{
    public const string Default = "Folio";
    public const int MaxSaved = 12;

    /// <summary>Cleans the target folder into safe path segments; falls back to "Folio".</summary>
    public static string Normalize(string? input)
    {
        string raw = (input ?? string.Empty).Trim().Replace('\\', '/');
        var segments = new List<string>();
        foreach (string piece in raw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (piece.Length == 0 || piece == "." || piece == "..")
            {
                continue;
            }

            var cleaned = new StringBuilder(piece.Length);
            foreach (char c in piece)
            {
                cleaned.Append(c is '"' or '<' or '>' or '|' or '*' or '?' or ':' or '\0' ? '-' : c);
            }

            string segment = cleaned.ToString().Trim();
            if (segment.Length > 0 && segment != "." && segment != "..")
            {
                segments.Add(segment);
            }
        }

        return segments.Count == 0 ? Default : string.Join("/", segments);
    }

    /// <summary>
    /// Puts <paramref name="folder"/> first (most recently used) and appends the remembered
    /// folders after it, removing blanks and case-insensitive duplicates.
    /// </summary>
    public static IReadOnlyList<string> Remember(IEnumerable<string>? saved, string? folder)
    {
        var result = new List<string>();
        string seed = Normalize(folder);
        result.Add(seed);

        if (saved is not null)
        {
            foreach (string item in saved)
            {
                if (string.IsNullOrWhiteSpace(item))
                {
                    continue;
                }

                string normalized = Normalize(item);
                if (result.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(normalized);
                if (result.Count >= MaxSaved)
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>Remember only a folder that was actually used; returns the list unchanged when it is blank.</summary>
    public static IReadOnlyList<string> Add(IReadOnlyList<string>? saved, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return saved ?? Array.Empty<string>();
        }

        return Remember(saved, folder);
    }
}
