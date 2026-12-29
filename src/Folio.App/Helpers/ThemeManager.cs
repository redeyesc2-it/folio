using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Folio.App.Helpers;

/// <summary>
/// Day / night appearance. The choice is remembered in %LocalAppData%\Folio\settings.json
/// next to the language. XAML picks up the change through {ThemeResource}; code-behind
/// asks <see cref="Brush"/> for the active palette.
/// </summary>
public static class ThemeManager
{
    public const string Light = "light";
    public const string Dark = "dark";

    private const string DarkKey = "Dark";
    private const string LightKey = "Light";

    private static string _mode = Dark;
    private static ResourceDictionary? _darkPalette;
    private static ResourceDictionary? _lightPalette;

    public static event Action? ThemeChanged;

    public static string Mode => _mode;

    public static bool IsDark => _mode == Dark;

    public static ElementTheme ElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio");

    private static string SettingsPath => Path.Combine(SettingsFolder, "settings.json");

    public static void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                if (document.RootElement.TryGetProperty("theme", out JsonElement value))
                {
                    _mode = Normalize(value.GetString());
                }
            }
        }
        catch
        {
            _mode = Dark;
        }
    }

    public static void SetTheme(string? mode)
    {
        string next = Normalize(mode);
        if (next == _mode)
        {
            return;
        }

        _mode = next;
        Save();
        ThemeChanged?.Invoke();
    }

    public static string Normalize(string? mode)
    {
        string value = (mode ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "light" or "day" or "jour" => Light,
            _ => Dark,
        };
    }

    /// <summary>Applies the chosen mode to a visual root and everything beneath it.</summary>
    public static void ApplyTo(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.RequestedTheme = ElementTheme;
    }

    /// <summary>Returns a brush from the active theme dictionary.</summary>
    public static Brush Brush(string key)
    {
        EnsurePalettes();
        ResourceDictionary? palette = IsDark ? _darkPalette : _lightPalette;
        if (palette is not null && palette.TryGetValue(key, out object? value) && value is Brush brush)
        {
            return brush;
        }

        // Fall back to the other palette and finally to app-level resources so a missing
        // theme entry never takes the UI down.
        ResourceDictionary? other = IsDark ? _lightPalette : _darkPalette;
        if (other is not null && other.TryGetValue(key, out value) && value is Brush fallback)
        {
            return fallback;
        }

        if (Application.Current.Resources.TryGetValue(key, out value) && value is Brush appBrush)
        {
            return appBrush;
        }

        throw new KeyNotFoundException($"Theme brush '{key}' was not found.");
    }

    internal static void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new { language = Loc.Language, theme = _mode }));
        }
        catch
        {
            // Remembering the appearance is best-effort.
        }
    }

    private static void EnsurePalettes()
    {
        if (_darkPalette is not null && _lightPalette is not null)
        {
            return;
        }

        foreach (ResourceDictionary merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.Count == 0)
            {
                continue;
            }

            if (merged.ThemeDictionaries.TryGetValue(DarkKey, out object? dark) && dark is ResourceDictionary darkDictionary)
            {
                _darkPalette = darkDictionary;
            }

            if (merged.ThemeDictionaries.TryGetValue(LightKey, out object? light) && light is ResourceDictionary lightDictionary)
            {
                _lightPalette = lightDictionary;
            }

            if (_darkPalette is not null && _lightPalette is not null)
            {
                return;
            }
        }
    }
}
