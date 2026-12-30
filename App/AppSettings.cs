// iOCR - persisted settings model.
namespace iOCR.App;

public sealed class ServiceEndpointSettings
{
    public string BindAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; }
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public string OcrModelSize { get; set; } = OcrEngineService.OcrModelSmall;
    public int OcrModelCacheMinutes { get; set; } = OcrEngineService.DefaultOcrModelCacheMinutes;
    public bool StartWithSystem { get; set; }
    public bool AutoStartServices { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public ServiceEndpointSettings OpenAi { get; set; } = new()
    {
        BindAddress = "127.0.0.1",
        Port = 5180,
        ApiKey = ApiKeyGenerator.Generate()
    };
    public ServiceEndpointSettings Mcp { get; set; } = new()
    {
        BindAddress = "127.0.0.1",
        Port = 5181,
        ApiKey = ApiKeyGenerator.Generate()
    };

    public AppSettings Clone() => new()
    {
        OcrModelSize = OcrModelSize,
        OcrModelCacheMinutes = OcrModelCacheMinutes,
        StartWithSystem = StartWithSystem,
        AutoStartServices = AutoStartServices,
        AutoUpdate = AutoUpdate,
        OpenAi = new ServiceEndpointSettings
        {
            BindAddress = OpenAi.BindAddress,
            Port = OpenAi.Port,
            ApiKey = OpenAi.ApiKey
        },
        Mcp = new ServiceEndpointSettings
        {
            BindAddress = Mcp.BindAddress,
            Port = Mcp.Port,
            ApiKey = Mcp.ApiKey
        }
    };
}
