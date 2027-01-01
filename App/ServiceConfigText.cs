// iOCR - ready-to-copy client configuration snippets for both HTTP services.
using System.Text.Json;

namespace iOCR.App;

public static class ServiceConfigText
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string OpenAi(string chatCompletionsEndpoint, string apiKey)
    {
        string endpoint = (chatCompletionsEndpoint ?? string.Empty).Trim();
        const string chatSuffix = "/chat/completions";
        string baseUrl = endpoint.EndsWith(chatSuffix, StringComparison.OrdinalIgnoreCase)
            ? endpoint[..^chatSuffix.Length]
            : endpoint.TrimEnd('/');

        var config = new Dictionary<string, object?>
        {
            ["name"] = "iOCR",
            ["baseUrl"] = baseUrl,
            ["chatCompletionsUrl"] = endpoint,
            ["apiKey"] = (apiKey ?? string.Empty).Trim(),
            ["model"] = "rapidocr-mobile",
            ["models"] = new[] { "rapidocr-mobile", "rapidocr-small", "rapidocr-medium", "rapidocr-server" }
        };
        return JsonSerializer.Serialize(config, JsonOptions);
    }

    public static string Mcp(string mcpEndpoint, string apiKey)
    {
        var config = new Dictionary<string, object?>
        {
            ["mcpServers"] = new Dictionary<string, object?>
            {
                ["iOCR"] = new Dictionary<string, object?>
                {
                    ["type"] = "http",
                    ["url"] = (mcpEndpoint ?? string.Empty).Trim(),
                    ["headers"] = new Dictionary<string, object?>
                    {
                        ["Authorization"] = "Bearer " + (apiKey ?? string.Empty).Trim()
                    }
                }
            }
        };
        return JsonSerializer.Serialize(config, JsonOptions);
    }
}
