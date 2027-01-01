// iOCR - OpenAI-compatible chat completions and models endpoints.
using System.Drawing;
using System.Text.Json;
using iOCR.App;

namespace iOCR.Services;

internal static class OpenAiOcrEndpoints
{
    public static async Task<HttpResponseData> HandleAsync(
        HttpRequestData request,
        string serviceName,
        string apiKey,
        CancellationToken cancellationToken)
    {
        string path = request.Path.TrimEnd('/');
        if (path.Length == 0)
            path = "/";

        if (request.Method == "OPTIONS")
            return HttpResponseData.Empty(204);

        if (ApiKeyAuth.Authenticate(request, apiKey) is { } unauthorized)
            return unauthorized;

        if (request.Method == "GET" && path == "/health")
        {
            return HttpResponseData.Json(200, new Dictionary<string, object?>
            {
                ["status"] = "ok",
                ["service"] = serviceName,
                ["name"] = "iOCR",
                ["version"] = typeof(OpenAiOcrEndpoints).Assembly.GetName().Version?.ToString(3) ?? "1.1.0"
            });
        }

        if (request.Method == "GET" && path == "/")
        {
            return HttpResponseData.Json(200, new Dictionary<string, object?>
            {
                ["name"] = "iOCR",
                ["service"] = serviceName,
                ["endpoints"] = new[] { "/v1/models", "/v1/chat/completions", "/health" }
            });
        }

        if (request.Method == "GET" && path == "/v1/models")
            return Models();

        if (request.Method == "POST" && path == "/v1/chat/completions")
            return await ChatCompletionsAsync(request, cancellationToken).ConfigureAwait(false);

        if (path is "/v1/models" or "/v1/chat/completions")
            return Error(405, "Method not allowed.", "invalid_request_error");
        return Error(404, "Endpoint not found.", "invalid_request_error");
    }

    private static HttpResponseData Models()
    {
        long created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var data = new List<Dictionary<string, object?>>();
        foreach (string id in new[] { "rapidocr-mobile", "rapidocr-small", "rapidocr-medium", "rapidocr-server" })
        {
            data.Add(new Dictionary<string, object?>
            {
                ["id"] = id,
                ["object"] = "model",
                ["created"] = created,
                ["owned_by"] = "iOCR"
            });
        }
        return HttpResponseData.Json(200, new Dictionary<string, object?>
        {
            ["object"] = "list",
            ["data"] = data
        });
    }

    private static async Task<HttpResponseData> ChatCompletionsAsync(
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(request.Body);
        }
        catch (JsonException ex)
        {
            return Error(400, "Invalid JSON body: " + ex.Message, "invalid_request_error");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Error(400, "Request body must be a JSON object.", "invalid_request_error");

            string model = ReadString(root, "model") ?? string.Empty;
            var imageUrls = new List<string>();
            string promptText = string.Empty;
            if (root.TryGetProperty("messages", out var messages) &&
                messages.ValueKind == JsonValueKind.Array)
            {
                foreach (var message in messages.EnumerateArray())
                {
                    if (message.ValueKind != JsonValueKind.Object ||
                        !message.TryGetProperty("content", out var content))
                        continue;
                    if (content.ValueKind == JsonValueKind.String)
                    {
                        promptText += "\n" + (content.GetString() ?? string.Empty);
                        continue;
                    }
                    if (content.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var part in content.EnumerateArray())
                    {
                        if (part.ValueKind != JsonValueKind.Object)
                            continue;
                        string type = ReadString(part, "type") ?? string.Empty;
                        if (type is "image_url" or "input_image")
                        {
                            string? url = ReadImageUrl(part);
                            if (!string.IsNullOrWhiteSpace(url))
                                imageUrls.Add(url!);
                        }
                        else if (type == "text" || part.TryGetProperty("text", out _))
                        {
                            promptText += "\n" + (ReadString(part, "text") ?? string.Empty);
                        }
                    }
                }
            }

            if (imageUrls.Count == 0)
                return Error(400, "No image_url content was found in the request messages.",
                    "invalid_request_error");
            if (imageUrls.Count > 16)
                return Error(400, "At most 16 images are allowed per request.", "invalid_request_error");

            string? requestedLanguage = ExtractLanguageHint(promptText);
            bool wantsVlmJson = OcrVlmFormat.WantsVlmJson(promptText) || WantsJsonResponseFormat(root);
            try
            {
                var results = new List<OcrDetailedResult>(imageUrls.Count);
                foreach (string url in imageUrls)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using Bitmap bitmap = await OcrImageLoader
                        .LoadFromDataUrlOrBase64OrUrlAsync(url, cancellationToken).ConfigureAwait(false);
                    var result = await OcrRequestProcessor
                        .RecognizeAsync(bitmap, model, requestedLanguage, cancellationToken)
                        .ConfigureAwait(false);
                    results.Add(result);
                }

                string output = wantsVlmJson
                    ? OcrVlmFormat.ToJson(results)
                    : string.Join("\n\n", results.Select(r => r.Text ?? string.Empty));
                var response = new Dictionary<string, object?>
                {
                    ["id"] = "chatcmpl-" + Guid.NewGuid().ToString("N"),
                    ["object"] = "chat.completion",
                    ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ["model"] = string.IsNullOrWhiteSpace(model) ? "rapidocr" : model,
                    ["choices"] = new List<Dictionary<string, object?>>
                    {
                        new()
                        {
                            ["index"] = 0,
                            ["message"] = new Dictionary<string, object?>
                            {
                                ["role"] = "assistant",
                                ["content"] = output
                            },
                            ["finish_reason"] = "stop"
                        }
                    },
                    ["usage"] = new Dictionary<string, object?>
                    {
                        ["prompt_tokens"] = 0,
                        ["completion_tokens"] = output.Length,
                        ["total_tokens"] = output.Length
                    }
                };
                return HttpResponseData.Json(200, response);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Warn("OpenAI OCR request failed: " + ex.Message);
                return Error(500, ex.Message, "server_error");
            }
        }
    }

    private static bool WantsJsonResponseFormat(JsonElement root)
    {
        if (!root.TryGetProperty("response_format", out var format) || format.ValueKind != JsonValueKind.Object)
            return false;
        string? type = ReadString(format, "type");
        return type is "json_object" or "json_schema";
    }

    private static string? ReadImageUrl(JsonElement part)
    {
        if (!part.TryGetProperty("image_url", out var imageUrl))
            return null;
        if (imageUrl.ValueKind == JsonValueKind.String)
            return imageUrl.GetString();
        if (imageUrl.ValueKind == JsonValueKind.Object &&
            imageUrl.TryGetProperty("url", out var url) &&
            url.ValueKind == JsonValueKind.String)
            return url.GetString();
        return null;
    }

    private static string? ReadString(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String)
            return value.GetString();
        return null;
    }

    private static string? ExtractLanguageHint(string prompt)
    {
        if (string.IsNullOrEmpty(prompt))
            return null;
        const string marker = "expected language is";
        int index = prompt.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;
        string rest = prompt[(index + marker.Length)..].Trim();
        int period = rest.IndexOf('.');
        if (period >= 0)
            rest = rest[..period];
        int open = rest.LastIndexOf('(');
        int close = rest.LastIndexOf(')');
        if (open >= 0 && close > open)
        {
            string tag = rest[(open + 1)..close].Trim();
            if (OcrLanguageService.QueryLanguage(tag) is { Supported: true } info)
                return info.Tag;
        }
        return null;
    }

    private static HttpResponseData Error(int status, string message, string type) =>
        HttpResponseData.Json(status, new Dictionary<string, object?>
        {
            ["error"] = new Dictionary<string, object?>
            {
                ["message"] = message,
                ["type"] = type,
                ["param"] = null,
                ["code"] = null
            }
        });
}
