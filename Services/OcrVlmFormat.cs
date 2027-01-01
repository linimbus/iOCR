// iOCR - VLM-style normalized OCR output: {"lines":[{"text":"...","box":[l,t,r,b]}]}.
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using iOCR.App;

namespace iOCR.Services;

internal static class OcrVlmFormat
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Builds the VLM-convention line list with 0-1000 integer coordinates
    /// relative to each image's width/height, origin at top-left, [left, top, right, bottom].
    /// </summary>
    public static List<Dictionary<string, object?>> BuildLines(IEnumerable<OcrDetailedResult> results)
    {
        var lines = new List<Dictionary<string, object?>>();
        foreach (var result in results)
        {
            foreach (var line in result.Lines)
            {
                var entry = new Dictionary<string, object?> { ["text"] = line.Text ?? string.Empty };
                if (result.Width > 0 && result.Height > 0 && line.BoundingBox is { } box)
                {
                    entry["box"] = new[]
                    {
                        Normalize(box.X, result.Width),
                        Normalize(box.Y, result.Height),
                        Normalize((double)box.X + box.Width, result.Width),
                        Normalize((double)box.Y + box.Height, result.Height)
                    };
                }
                lines.Add(entry);
            }
        }
        return lines;
    }

    /// <summary>Serializes results into the compact VLM JSON object.</summary>
    public static string ToJson(IEnumerable<OcrDetailedResult> results)
    {
        var lines = BuildLines(results);
        return JsonSerializer.Serialize(new VlmDocument(lines), JsonOptions);
    }

    /// <summary>Detects whether the request prompt asks for VLM-style JSON output.</summary>
    public static bool WantsVlmJson(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            return false;

        ReadOnlySpan<string> markers =
        [
            "json", "vlm", "bbox", "bounding", "coordinate", "coord",
            "normalize", "归一化", "坐标", "box"
        ];
        foreach (string marker in markers)
        {
            if (prompt.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int Normalize(double value, int dimension) =>
        Math.Clamp((int)Math.Round(value * 1000d / dimension, MidpointRounding.AwayFromZero), 0, 1000);

    private sealed record VlmDocument(
        [property: JsonPropertyName("lines")] List<Dictionary<string, object?>> Lines);
}
