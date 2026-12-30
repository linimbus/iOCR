// iOCR - OCR engine configuration and dispatch to the built-in RapidOCR pipeline.
using System.Drawing;

namespace iOCR.App;

public static class OcrEngineService
{
    public const string OcrModelSmall = "small";
    public const string OcrModelMobile = "mobile";
    public const int DefaultOcrModelCacheMinutes = 60;
    public const int MinOcrModelCacheMinutes = 1;
    public const int MaxOcrModelCacheMinutes = 1440;

    private static readonly SemaphoreSlim OcrGate = new(1, 1);

    public static string NormalizeOcrModelSize(string? value) =>
        string.Equals((value ?? string.Empty).Trim(), OcrModelMobile, StringComparison.OrdinalIgnoreCase)
            ? OcrModelMobile
            : OcrModelSmall;

    public static int NormalizeOcrModelCacheMinutes(int minutes) =>
        Math.Clamp(minutes, MinOcrModelCacheMinutes, MaxOcrModelCacheMinutes);

    public static void ApplySettings(AppSettings settings)
    {
        OcrEngineService.ConfigureModelCache(
            TimeSpan.FromMinutes(NormalizeOcrModelCacheMinutes(settings.OcrModelCacheMinutes)));
    }

    public static void ConfigureModelCache(TimeSpan duration)
    {
        RapidOcr.ConfigureModelCache(duration);
    }

    /// <summary>Resolves an API model string to small/mobile; unknown names use the saved default.</summary>
    public static string ResolveModel(string? requestedModel, string? defaultModel)
    {
        string fallback = NormalizeOcrModelSize(defaultModel);
        if (string.IsNullOrWhiteSpace(requestedModel))
            return fallback;
        string value = requestedModel.Trim().ToLowerInvariant();
        if (value.Contains("mobile", StringComparison.Ordinal) || value.Contains("v5", StringComparison.Ordinal))
            return OcrModelMobile;
        if (value.Contains("small", StringComparison.Ordinal) || value.Contains("v6", StringComparison.Ordinal))
            return OcrModelSmall;
        return fallback;
    }

    public static async Task<OcrDetailedResult> RecognizeAsync(
        Bitmap bitmap,
        string modelSize,
        string? languageTag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        string resolvedModel = NormalizeOcrModelSize(modelSize);
        await OcrGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var details = await RapidOcr.RecognizeDetailsWithTimingsAsync(
                bitmap, languageTag, cancellationToken, resolvedModel).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new OcrDetailedResult
            {
                EngineId = "builtin-rapidocr",
                EngineName = resolvedModel == OcrModelMobile
                    ? "RapidOCR (PP-OCRv5 mobile)"
                    : "RapidOCR (PP-OCRv6 small)",
                LanguageMode = string.IsNullOrWhiteSpace(languageTag)
                    ? OcrLanguageService.ModeAuto
                    : OcrLanguageService.ModeSpecified,
                Language = string.IsNullOrWhiteSpace(details.LanguageTag)
                    ? RapidOcr.AutoLanguageTag
                    : details.LanguageTag,
                Width = bitmap.Width,
                Height = bitmap.Height,
                Text = details.Text ?? string.Empty,
                Lines = details.Lines ?? Array.Empty<OcrLineResult>(),
                Timings = details.Timings
            };
        }
        finally
        {
            OcrGate.Release();
        }
    }
}
