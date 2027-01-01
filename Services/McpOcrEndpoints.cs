// iOCR - Model Context Protocol (Streamable HTTP / JSON-RPC 2.0) endpoints.
using System.Drawing;
using System.Text.Json;
using iOCR.App;

namespace iOCR.Services;

internal static class McpOcrEndpoints
{
    private const string DefaultProtocolVersion = "2025-03-26";
    private const string ToolName = "ocr_image";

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
                ["version"] = typeof(McpOcrEndpoints).Assembly.GetName().Version?.ToString(3) ?? "1.1.0"
            });
        }

        if (request.Method == "GET" && path == "/")
        {
            return HttpResponseData.Json(200, new Dictionary<string, object?>
            {
                ["name"] = "iOCR",
                ["service"] = serviceName,
                ["transport"] = "streamable-http",
                ["endpoint"] = "/mcp",
                ["tools"] = new[] { ToolName }
            });
        }

        if (path != "/mcp")
            return HttpResponseData.Json(404, new Dictionary<string, object?>
            {
                ["error"] = new Dictionary<string, object?>
                {
                    ["message"] = "Endpoint not found. Use POST /mcp.",
                    ["type"] = "not_found"
                }
            });

        if (request.Method != "POST")
        {
            return HttpResponseData.Json(405, new Dictionary<string, object?>
            {
                ["error"] = new Dictionary<string, object?>
                {
                    ["message"] = "Use POST /mcp for JSON-RPC requests.",
                    ["type"] = "method_not_allowed"
                }
            });
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(request.Body);
        }
        catch (JsonException ex)
        {
            return HttpResponseData.Json(400, ErrorResponse(null, -32700, "Parse error: " + ex.Message));
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                var responses = new List<Dictionary<string, object?>>();
                foreach (var item in root.EnumerateArray())
                {
                    var response = await ProcessMessageAsync(item, serviceName, cancellationToken).ConfigureAwait(false);
                    if (response != null)
                        responses.Add(response);
                }
                return responses.Count == 0
                    ? HttpResponseData.Empty(202)
                    : HttpResponseData.Json(200, responses);
            }

            var single = await ProcessMessageAsync(root, serviceName, cancellationToken).ConfigureAwait(false);
            return single == null ? HttpResponseData.Empty(202) : HttpResponseData.Json(200, single);
        }
    }

    private static async Task<Dictionary<string, object?>?> ProcessMessageAsync(
        JsonElement message,
        string serviceName,
        CancellationToken cancellationToken)
    {
        if (message.ValueKind != JsonValueKind.Object)
            return ErrorResponse(null, -32600, "Invalid Request");

        bool hasId = message.TryGetProperty("id", out var idElement);
        object? id = hasId ? idElement.Clone() : null;
        if (!message.TryGetProperty("method", out var methodElement) ||
            methodElement.ValueKind != JsonValueKind.String)
            return hasId ? ErrorResponse(id, -32600, "Invalid Request") : null;

        string method = methodElement.GetString() ?? string.Empty;
        if (!hasId || method.StartsWith("notifications/", StringComparison.Ordinal))
            return null;

        JsonElement parameters = default;
        bool hasParameters = message.TryGetProperty("params", out parameters) &&
            parameters.ValueKind == JsonValueKind.Object;

        switch (method)
        {
            case "initialize":
            {
                string protocol = GetString(parameters, "protocolVersion") ?? DefaultProtocolVersion;
                return ResultResponse(id, new Dictionary<string, object?>
                {
                    ["protocolVersion"] = protocol,
                    ["capabilities"] = new Dictionary<string, object?>
                    {
                        ["tools"] = new Dictionary<string, object?>
                        {
                            ["listChanged"] = false
                        }
                    },
                    ["serverInfo"] = new Dictionary<string, object?>
                    {
                        ["name"] = "iOCR",
                        ["version"] = typeof(McpOcrEndpoints).Assembly.GetName().Version?.ToString(3) ?? "1.1.0"
                    },
                    ["instructions"] =
                        "Use the ocr_image tool to extract text and bounding boxes from images with the local RapidOCR engine. " +
                        "The tool returns VLM-style JSON {\"lines\":[{\"text\":\"...\",\"box\":[left,top,right,bottom]}]} " +
                        "with 0-1000 normalized integer coordinates (relative to image width/height, top-left origin)."
                });
            }
            case "ping":
                return ResultResponse(id, new Dictionary<string, object?>());
            case "tools/list":
                return ResultResponse(id, new Dictionary<string, object?>
                {
                    ["tools"] = new[] { CreateToolDefinition() }
                });
            case "tools/call":
                return await CallToolAsync(id, parameters, hasParameters, cancellationToken).ConfigureAwait(false);
            default:
                return ErrorResponse(id, -32601, "Method not found: " + method);
        }
    }

    private static async Task<Dictionary<string, object?>> CallToolAsync(
        object? id,
        JsonElement parameters,
        bool hasParameters,
        CancellationToken cancellationToken)
    {
        if (!hasParameters)
            return ErrorResponse(id, -32602, "Invalid params: expected an object.");
        string name = GetString(parameters, "name") ?? string.Empty;
        if (!string.Equals(name, ToolName, StringComparison.Ordinal))
            return ErrorResponse(id, -32602, "Unknown tool: " + name);

        JsonElement arguments = default;
        bool hasArguments = parameters.TryGetProperty("arguments", out arguments) &&
            arguments.ValueKind == JsonValueKind.Object;
        try
        {
            using Bitmap? bitmap = await LoadImageAsync(arguments, hasArguments, cancellationToken)
                .ConfigureAwait(false);
            if (bitmap == null)
                return ToolResult(id, "Provide image, image_path, or image_url.", isError: true);

            string? model = GetString(arguments, "model");
            string? language = GetString(arguments, "language");
            string? format = GetString(arguments, "format");
            var result = await OcrRequestProcessor.RecognizeAsync(bitmap, model, language, cancellationToken)
                .ConfigureAwait(false);
            bool vlmJson = !string.Equals(format, "text", StringComparison.OrdinalIgnoreCase);
            var vlmLines = OcrVlmFormat.BuildLines([result]);
            var structured = new Dictionary<string, object?>
            {
                ["engineId"] = result.EngineId,
                ["engineName"] = result.EngineName,
                ["language"] = result.Language,
                ["width"] = result.Width,
                ["height"] = result.Height,
                ["text"] = result.Text,
                ["lines"] = result.Lines,
                ["vlm"] = new Dictionary<string, object?> { ["lines"] = vlmLines },
                ["timings"] = result.Timings
            };
            return ResultResponse(id, new Dictionary<string, object?>
            {
                ["content"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "text",
                        ["text"] = vlmJson
                            ? OcrVlmFormat.ToJson([result])
                            : result.Text ?? string.Empty
                    }
                },
                ["structuredContent"] = structured,
                ["isError"] = false
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn("MCP OCR tool failed: " + ex.Message);
            return ToolResult(id, "OCR failed: " + ex.Message, isError: true);
        }
    }

    private static async Task<Bitmap?> LoadImageAsync(
        JsonElement arguments,
        bool hasArguments,
        CancellationToken cancellationToken)
    {
        if (!hasArguments)
            return null;

        string? path = GetString(arguments, "image_path") ??
            GetString(arguments, "path") ??
            GetString(arguments, "file");
        if (!string.IsNullOrWhiteSpace(path))
            return await OcrImageLoader.LoadFromPathAsync(path!, cancellationToken).ConfigureAwait(false);

        string? url = GetString(arguments, "image_url") ?? GetString(arguments, "url");
        if (!string.IsNullOrWhiteSpace(url))
            return await OcrImageLoader.LoadFromDataUrlOrBase64OrUrlAsync(url!, cancellationToken)
                .ConfigureAwait(false);

        string? image = GetString(arguments, "image") ?? GetString(arguments, "base64");
        if (string.IsNullOrWhiteSpace(image))
            return null;
        string trimmed = image.Trim();
        if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(trimmed))
            return await OcrImageLoader.LoadFromPathAsync(trimmed, cancellationToken).ConfigureAwait(false);
        return await OcrImageLoader.LoadFromDataUrlOrBase64OrUrlAsync(trimmed, cancellationToken)
            .ConfigureAwait(false);
    }

    private static Dictionary<string, object?> CreateToolDefinition()
    {
        return new Dictionary<string, object?>
        {
            ["name"] = ToolName,
            ["description"] =
                "Recognize text and line/word bounding boxes in an image using the local RapidOCR engine. " +
                "Provide one of image (base64 or data URL), image_path (local file path), or image_url (HTTP(S) URL). " +
                "By default content[0].text is VLM-style JSON {\"lines\":[{\"text\":\"...\",\"box\":[left,top,right,bottom]}]} " +
                "with 0-1000 normalized integer coordinates relative to image width/height (top-left origin); " +
                "structuredContent additionally carries original pixel boxes and the same VLM lines under vlm.",
            ["inputSchema"] = new Dictionary<string, object?>
            {
                ["type"] = "object",
                ["properties"] = new Dictionary<string, object?>
                {
                    ["image"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["description"] = "Base64 image data or a data:image/...;base64,... URL."
                    },
                    ["image_path"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["description"] = "Local filesystem path of the image on the iOCR machine."
                    },
                    ["image_url"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["description"] = "HTTP(S) image URL or data URL."
                    },
                    ["model"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["enum"] = new[] { "mobile", "small", "medium", "server" },
                        ["description"] = "OCR model profile: mobile (PP-OCRv5 mobile, bundled), small (PP-OCRv6 small, downloadable), medium (PP-OCRv6 medium, downloadable), or server (PP-OCRv5 server, downloadable)."
                    },
                    ["language"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["description"] = "Optional language tag such as zh-Hans, en-US, ja-JP, or auto."
                    },
                    ["format"] = new Dictionary<string, object?>
                    {
                        ["type"] = "string",
                        ["enum"] = new[] { "vlm-json", "text" },
                        ["description"] =
                            "Output format for content[0].text. vlm-json (default): JSON with lines and 0-1000 normalized [left,top,right,bottom] boxes; text: plain recognized text."
                    }
                },
                ["additionalProperties"] = false
            }
        };
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String)
            return value.GetString();
        return null;
    }

    private static Dictionary<string, object?> ResultResponse(object? id, object result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result
    };

    private static Dictionary<string, object?> ToolResult(object? id, string text, bool isError) =>
        ResultResponse(id, new Dictionary<string, object?>
        {
            ["content"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            },
            ["isError"] = isError
        });

    private static Dictionary<string, object?> ErrorResponse(object? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message
        }
    };
}
