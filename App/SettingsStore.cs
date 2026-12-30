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
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (settings != null)
                {
                    Normalize(settings);
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to load settings: " + ex.Message);
        }

        var defaults = new AppSettings();
        Normalize(defaults);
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
        settings.OcrModelSize = OcrEngineService.NormalizeOcrModelSize(settings.OcrModelSize);
        settings.OcrModelCacheMinutes =
            OcrEngineService.NormalizeOcrModelCacheMinutes(settings.OcrModelCacheMinutes);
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
    }
}
