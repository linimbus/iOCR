// iOCR - detailed OCR result models shared by the editor, batch window and headless CLI.
using System.Text.Json.Serialization;

namespace iOCR.App;

/// <summary>Pixel rectangle in the source image coordinate space.</summary>
public sealed class OcrBoundingBox
{
    [JsonPropertyName("x")]
    public int X { get; init; }

    [JsonPropertyName("y")]
    public int Y { get; init; }

    [JsonPropertyName("width")]
    public int Width { get; init; }

    [JsonPropertyName("height")]
    public int Height { get; init; }
}

/// <summary>A recognized word and its optional bounding box (omitted when the engine has no geometry).</summary>
public sealed class OcrWordResult
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("boundingBox")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OcrBoundingBox? BoundingBox { get; init; }
}

/// <summary>A recognized text line with optional bounding box and word details.</summary>
public sealed class OcrLineResult
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("boundingBox")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OcrBoundingBox? BoundingBox { get; init; }

    [JsonPropertyName("words")]
    public IReadOnlyList<OcrWordResult> Words { get; init; } = Array.Empty<OcrWordResult>();
}

/// <summary>Detailed OCR output: engine metadata, full text, lines and word boxes.</summary>
public sealed class OcrDetailedResult
{
    [JsonPropertyName("engineId")]
    public string EngineId { get; init; } = string.Empty;

    [JsonPropertyName("engineName")]
    public string EngineName { get; init; } = string.Empty;

    [JsonPropertyName("languageMode")]
    public string LanguageMode { get; init; } = OcrLanguageService.ModeAuto;

    [JsonPropertyName("language")]
    public string Language { get; init; } = string.Empty;

    [JsonPropertyName("width")]
    public int Width { get; init; }

    [JsonPropertyName("height")]
    public int Height { get; init; }

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("lines")]
    public IReadOnlyList<OcrLineResult> Lines { get; init; } = Array.Empty<OcrLineResult>();

    [JsonPropertyName("timings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OcrStageTimings? Timings { get; init; }
}

/// <summary>Per-stage timing for a built-in RapidOCR request (milliseconds).</summary>
public sealed class OcrStageTimings
{
    [JsonPropertyName("preprocessMs")]
    public double PreprocessMs { get; init; }

    [JsonPropertyName("detectionMs")]
    public double DetectionMs { get; init; }

    [JsonPropertyName("classificationMs")]
    public double ClassificationMs { get; init; }

    [JsonPropertyName("recognitionMs")]
    public double RecognitionMs { get; init; }

    [JsonPropertyName("postprocessMs")]
    public double PostprocessMs { get; init; }

    [JsonPropertyName("otherMs")]
    public double OtherMs { get; init; }

    [JsonPropertyName("totalMs")]
    public double TotalMs { get; init; }

    [JsonPropertyName("tiles")]
    public int Tiles { get; init; }
}
