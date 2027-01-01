// iOCR - OCR engine configuration and dispatch to the built-in RapidOCR pipeline.
using System.Drawing;

namespace iOCR.App;

public static class OcrEngineService
{
    public const string OcrModelSmall = ModelCatalog.ModelSmall;
    public const string OcrModelMedium = ModelCatalog.ModelMedium;
    public const string OcrModelMobile = ModelCatalog.ModelMobile;
    public const string OcrModelServer = ModelCatalog.ModelServer;
    public const int DefaultOcrModelCacheMinutes = 60;
    public const int MinOcrModelCacheMinutes = 1;
    public const int MaxOcrModelCacheMinutes = 1440;

    private static readonly SemaphoreSlim OcrGate = new(1, 1);
    private static readonly HashSet<string> WarnedMissingModels = new(StringComparer.OrdinalIgnoreCase);

    public static string NormalizeOcrModelSize(string? value) => ModelCatalog.Normalize(value);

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

    /// <summary>
    /// Resolves an API model string to mobile/small/medium/server; unknown names use the saved default.
    /// If the resolved profile has not been downloaded yet, falls back to the bundled mobile model.
    /// </summary>
    public static string ResolveModel(string? requestedModel, string? defaultModel)
    {
        string fallback = NormalizeOcrModelSize(defaultModel);
        ModelProfile? requested = ModelCatalog.FromApiModelName(requestedModel);
        return EnsureInstalled(requested?.Id ?? fallback);
    }

    /// <summary>Returns the profile if installed, otherwise falls back to bundled mobile.</summary>
    public static string EnsureInstalled(string modelSize)
    {
        string normalized = NormalizeOcrModelSize(modelSize);
        if (ModelCatalog.IsInstalled(normalized))
        {
            lock (WarnedMissingModels)
                WarnedMissingModels.Remove(normalized);
            return normalized;
        }

        if (normalized != OcrModelMobile && ModelCatalog.IsInstalled(OcrModelMobile))
        {
            bool shouldWarn;
            lock (WarnedMissingModels)
                shouldWarn = WarnedMissingModels.Add(normalized);
            if (shouldWarn)
                AppLog.Warn($"OCR model '{normalized}' is not installed; using '{OcrModelMobile}' instead. Download it from Settings.");
            return OcrModelMobile;
        }

        return normalized;
    }

    public static async Task<OcrDetailedResult> RecognizeAsync(
        Bitmap bitmap,
        string modelSize,
        string? languageTag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        string resolvedModel = EnsureInstalled(modelSize);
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
                EngineName = ModelCatalog.Get(resolvedModel).EngineName,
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
