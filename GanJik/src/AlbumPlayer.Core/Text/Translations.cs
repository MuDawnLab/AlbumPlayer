using System.Collections.Frozen;
using System.Text.Json;

namespace AlbumPlayer.Core;

/// <summary>
/// Native AOT-safe translation tables loaded lazily from embedded UTF-8 JSON resources
/// using <see cref="JsonDocument"/> (zero reflection).
/// </summary>
public static class Translations {
    static readonly Lazy<FrozenDictionary<string, string>> Japanese = new(() => Load("AlbumPlayer.Core.Text.Locale.ja.json"));
    static readonly Lazy<FrozenDictionary<string, string>> ChineseSimplified = new(() => Load("AlbumPlayer.Core.Text.Locale.zh-Hans.json"));
    static readonly Lazy<FrozenDictionary<string, string>> ChineseTraditional = new(() => Load("AlbumPlayer.Core.Text.Locale.zh-Hant.json"));

    public static string Lookup(AppLanguage language, string korean, string english) {
        var map = MapOf(language);
        if (map != null && korean.Length > 0 && map.TryGetValue(korean, out string? found) && found.Length > 0)
            return found;
        return english;
    }

    public static int Count(AppLanguage language) => MapOf(language)?.Count ?? 0;

    static FrozenDictionary<string, string>? MapOf(AppLanguage language) => language switch {
        AppLanguage.Japanese => Japanese.Value,
        AppLanguage.ChineseSimplified => ChineseSimplified.Value,
        AppLanguage.ChineseTraditional => ChineseTraditional.Value,
        _ => null,
    };

    static FrozenDictionary<string, string> Load(string resourceName) {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(Translations).Assembly.GetManifestResourceStream(resourceName);
        if (stream == null) return dict.ToFrozenDictionary(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind == JsonValueKind.Object) {
            foreach (var prop in doc.RootElement.EnumerateObject()) {
                if (prop.Value.ValueKind == JsonValueKind.String) {
                    string? val = prop.Value.GetString();
                    if (!string.IsNullOrEmpty(val)) dict[prop.Name] = val;
                }
            }
        }
        return dict.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
