// iOCR - settings persistence under %APPDATA%\iOCR\settings.json.
using System.Text.Json;

namespace iOCR.App;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string Directory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "iOCR");

    public static string FilePath => Path.Combine(Directory, "settings.json");

    public static AppSettings Load()
    {
        AppSettings? loaded = null;
        try
        {
            if (File.Exists(FilePath))
            {
                loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (loaded != null)
                    Normalize(loaded);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to load settings: " + ex.Message);
        }

        if (loaded != null)
        {
            try
            {
                // Persist upgraded settings (for example auto-generated API keys from older files).
                Save(loaded);
            }
            catch (Exception ex)
            {
                AppLog.Warn("failed to save upgraded settings: " + ex.Message);
            }
            return loaded;
        }

        var defaults = new AppSettings();
        Normalize(defaults);
        try
        {
            Save(defaults);
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to save default settings: " + ex.Message);
        }
        return defaults;
    }

    public static void Save(AppSettings settings)
    {
        Normalize(settings);
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static void Normalize(AppSettings settings)
    {
        settings.OcrModelSize = ModelCatalog.Normalize(settings.OcrModelSize);
        settings.OcrModelCacheMinutes =
            OcrEngineService.NormalizeOcrModelCacheMinutes(settings.OcrModelCacheMinutes);
        settings.DownloadProxy = (settings.DownloadProxy ?? string.Empty).Trim();
        settings.OpenAi ??= new ServiceEndpointSettings();
        settings.Mcp ??= new ServiceEndpointSettings();
        NormalizeEndpoint(settings.OpenAi, "127.0.0.1", 5180);
        NormalizeEndpoint(settings.Mcp, "127.0.0.1", 5181);
    }

    private static void NormalizeEndpoint(ServiceEndpointSettings endpoint, string defaultAddress, int defaultPort)
    {
        string address = (endpoint.BindAddress ?? string.Empty).Trim();
        endpoint.BindAddress = string.IsNullOrWhiteSpace(address) ? defaultAddress : address;
        if (endpoint.Port is < 1 or > 65535)
            endpoint.Port = defaultPort;
        string apiKey = (endpoint.ApiKey ?? string.Empty).Trim();
        endpoint.ApiKey = apiKey.Length == 0 ? ApiKeyGenerator.Generate() : apiKey;
    }
}
