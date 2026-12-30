// iOCR - OCR language metadata for the bundled RapidOCR multilingual model.
using System.Text.Json.Serialization;

namespace iOCR.App;

/// <summary>One OCR language and whether the bundled engine supports it.</summary>
public sealed class OcrLanguageInfo
{
    [JsonPropertyName("tag")]
    public string Tag { get; init; } = string.Empty;

    /// <summary>Canonical language tag reported by the language service.</summary>
    [JsonPropertyName("languageTag")]
    public string LanguageTag { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("installed")]
    public bool Installed { get; init; }

    /// <summary>True when the bundled RapidOCR model supports this language.</summary>
    [JsonPropertyName("supported")]
    public bool Supported { get; init; }

    /// <summary>installed, notInstalled or unsupported.</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = OcrLanguageService.StatusUnsupported;

    [JsonPropertyName("installRequired")]
    public bool InstallRequired { get; init; }
}

/// <summary>
/// Describes the languages covered by the bundled RapidOCR PP-OCRv6 multilingual model.
/// All supported languages ship with the application, so they are reported as installed.
/// </summary>
public static class OcrLanguageService
{
    public const string ModeAuto = "auto";
    public const string ModeSpecified = "specified";

    public const string StatusInstalled = "installed";
    public const string StatusNotInstalled = "notInstalled";
    public const string StatusUnsupported = "unsupported";

    public const string AutoLanguageTag = "multilingual";

    private sealed record LanguageEntry(string Tag, string Name, string[] Aliases);

    // Languages supported by the PP-OCRv6 multilingual recognition model shipped with iOCR.
    private static readonly LanguageEntry[] KnownLanguages =
    {
        new("af-ZA", "Afrikaans", new[] { "af" }),
        new("az-AZ", "Azərbaycanca", new[] { "az" }),
        new("bs-BA", "Bosanski", new[] { "bs" }),
        new("ca-ES", "Català", new[] { "ca" }),
        new("cs-CZ", "Čeština", new[] { "cs" }),
        new("cy-GB", "Cymraeg", new[] { "cy" }),
        new("da-DK", "Dansk", new[] { "da" }),
        new("de-DE", "Deutsch", new[] { "de", "german" }),
        new("en-GB", "English (United Kingdom)", new[] { "en-GB" }),
        new("en-US", "English (United States)", new[] { "en" }),
        new("es-ES", "Español", new[] { "es" }),
        new("et-EE", "Eesti", new[] { "et" }),
        new("eu-ES", "Euskara", new[] { "eu" }),
        new("fi-FI", "Suomi", new[] { "fi" }),
        new("fr-FR", "Français", new[] { "fr", "french" }),
        new("ga-IE", "Gaeilge", new[] { "ga" }),
        new("gl-ES", "Galego", new[] { "gl" }),
        new("hr-HR", "Hrvatski", new[] { "hr" }),
        new("hu-HU", "Magyar", new[] { "hu" }),
        new("id-ID", "Bahasa Indonesia", new[] { "id" }),
        new("is-IS", "Íslenska", new[] { "is" }),
        new("it-IT", "Italiano", new[] { "it" }),
        new("ja-JP", "日本語", new[] { "ja", "japan" }),
        new("ku", "Kurdî", new[] { "ku" }),
        new("la", "Latina", new[] { "la" }),
        new("lb-LU", "Lëtzebuergesch", new[] { "lb" }),
        new("lt-LT", "Lietuvių", new[] { "lt" }),
        new("lv-LV", "Latviešu", new[] { "lv" }),
        new("mi-NZ", "Māori", new[] { "mi" }),
        new("ms-MY", "Bahasa Melayu", new[] { "ms" }),
        new("mt-MT", "Malti", new[] { "mt" }),
        new("nb-NO", "Norsk", new[] { "nb", "no" }),
        new("nl-NL", "Nederlands", new[] { "nl" }),
        new("oc", "Occitan", new[] { "oc" }),
        new("pl-PL", "Polski", new[] { "pl" }),
        new("pt-BR", "Português (Brasil)", new[] { "pt" }),
        new("pt-PT", "Português (Portugal)", new[] { "pt-PT" }),
        new("rm-CH", "Rumantsch", new[] { "rm" }),
        new("ro-RO", "Română", new[] { "ro" }),
        new("sk-SK", "Slovenčina", new[] { "sk" }),
        new("sl-SI", "Slovenščina", new[] { "sl" }),
        new("sq-AL", "Shqip", new[] { "sq" }),
        new("sr-Latn-RS", "Srpski (latinica)", new[] { "rs_latin", "sr-Latn" }),
        new("sv-SE", "Svenska", new[] { "sv" }),
        new("sw", "Kiswahili", new[] { "sw" }),
        new("tl-PH", "Filipino", new[] { "tl" }),
        new("tr-TR", "Türkçe", new[] { "tr" }),
        new("uz-UZ", "Oʻzbekcha", new[] { "uz" }),
        new("vi-VN", "Tiếng Việt", new[] { "vi" }),
        new("zh-Hans", "简体中文", new[] { "zh", "zh-CN", "zh-SG", "ch" }),
        new("zh-Hant", "繁體中文", new[] { "zh-TW", "zh-HK", "zh-MO", "chinese_cht" })
    };

    private static readonly Dictionary<string, LanguageEntry> LanguageIndex = BuildIndex();

    private static Dictionary<string, LanguageEntry> BuildIndex()
    {
        var index = new Dictionary<string, LanguageEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in KnownLanguages)
        {
            index[entry.Tag] = entry;
            foreach (string alias in entry.Aliases)
                index[alias] = entry;
        }
        return index;
    }

    /// <summary>Returns all languages supported by the bundled RapidOCR model.</summary>
    public static IReadOnlyList<OcrLanguageInfo> GetLanguages()
    {
        return KnownLanguages
            .Select(entry => CreateInfo(entry.Tag, entry.Tag, entry.Name))
            .OrderBy(item => item.Tag, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Queries one BCP-47 tag and reports installed or unsupported state.</summary>
    public static OcrLanguageInfo? QueryLanguage(string? tag)
    {
        string trimmed = tag?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return null;

        string normalized = trimmed.Replace('_', '-');
        if (TryResolveEntry(normalized, out var entry))
            return CreateInfo(entry.Tag, entry.Tag, entry.Name);

        return new OcrLanguageInfo
        {
            Tag = trimmed,
            LanguageTag = trimmed,
            Name = trimmed,
            Installed = false,
            Supported = false,
            Status = StatusUnsupported,
            InstallRequired = false
        };
    }

    /// <summary>Returns the canonical supported tag for a language tag, or null when unsupported.</summary>
    public static string? ResolveSupportedTag(string? tag)
    {
        string trimmed = tag?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return null;
        string normalized = trimmed.Replace('_', '-');
        return TryResolveEntry(normalized, out var entry) ? entry.Tag : null;
    }

    private static bool TryResolveEntry(string tag, out LanguageEntry entry)
    {
        if (LanguageIndex.TryGetValue(tag, out entry!))
            return true;

        // Match region/variant suffixes such as zh-Hans-CN, en-US-extra, pt-BR-extra.
        foreach (var candidate in KnownLanguages)
        {
            if (tag.StartsWith(candidate.Tag + "-", StringComparison.OrdinalIgnoreCase))
            {
                entry = candidate;
                return true;
            }
        }

        // Match base language subtags such as "pt" when only a region tag is listed.
        int dash = tag.IndexOf('-');
        if (dash > 0)
        {
            string primary = tag[..dash];
            if (LanguageIndex.TryGetValue(primary, out entry!))
                return true;
        }

        entry = null!;
        return false;
    }

    private static OcrLanguageInfo CreateInfo(string tag, string languageTag, string name) => new()
    {
        Tag = tag,
        LanguageTag = languageTag,
        Name = name,
        Installed = true,
        Supported = true,
        Status = StatusInstalled,
        InstallRequired = false
    };
}
