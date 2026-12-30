// iOCR - persisted settings model.
namespace iOCR.App;

public sealed class ServiceEndpointSettings
{
    public string BindAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; }
}

public sealed class AppSettings
{
    public string OcrModelSize { get; set; } = OcrEngineService.OcrModelSmall;
    public int OcrModelCacheMinutes { get; set; } = OcrEngineService.DefaultOcrModelCacheMinutes;
    public ServiceEndpointSettings OpenAi { get; set; } = new() { BindAddress = "127.0.0.1", Port = 5180 };
    public ServiceEndpointSettings Mcp { get; set; } = new() { BindAddress = "127.0.0.1", Port = 5181 };

    public AppSettings Clone() => new()
    {
        OcrModelSize = OcrModelSize,
        OcrModelCacheMinutes = OcrModelCacheMinutes,
        OpenAi = new ServiceEndpointSettings
        {
            BindAddress = OpenAi.BindAddress,
            Port = OpenAi.Port
        },
        Mcp = new ServiceEndpointSettings
        {
            BindAddress = Mcp.BindAddress,
            Port = Mcp.Port
        }
    };
}
