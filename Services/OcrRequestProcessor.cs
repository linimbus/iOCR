// iOCR - shared image loading and OCR execution helpers for HTTP services.
using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http;
using iOCR.App;

namespace iOCR.Services;

internal static class OcrImageLoader
{
    private const long MaxImageBytes = 48 * 1024 * 1024;
    private const long MaxImagePixels = 120_000_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<Bitmap> LoadFromPathAsync(string path, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(path.Trim());
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Image file not found: " + fullPath, fullPath);
        var info = new FileInfo(fullPath);
        if (info.Length > MaxImageBytes)
            throw new InvalidOperationException("Image file is too large (limit 48 MB).");
        byte[] bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        return DecodeBitmap(bytes);
    }

    public static async Task<Bitmap> LoadFromDataUrlOrBase64OrUrlAsync(string value, CancellationToken cancellationToken)
    {
        string trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            throw new InvalidOperationException("Image data is empty.");

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            byte[] data = await DownloadAsync(trimmed, cancellationToken).ConfigureAwait(false);
            return DecodeBitmap(data);
        }

        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = trimmed.IndexOf(',');
            if (comma < 0)
                throw new InvalidOperationException("Invalid data URL.");
            string meta = trimmed[..comma];
            string payload = trimmed[(comma + 1)..];
            if (!meta.Contains(";base64", StringComparison.OrdinalIgnoreCase))
                payload = Uri.UnescapeDataString(payload);
            byte[] bytes = DecodeBase64(payload);
            return DecodeBitmap(bytes);
        }

        return DecodeBitmap(DecodeBase64(trimmed));
    }

    private static async Task<byte[]> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaxImageBytes)
            throw new InvalidOperationException("Image is too large (limit 48 MB).");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxImageBytes)
                throw new InvalidOperationException("Image is too large (limit 48 MB).");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static byte[] DecodeBase64(string text)
    {
        string normalized = text.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        try
        {
            return Convert.FromBase64String(normalized);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Invalid base64 image data.", ex);
        }
    }

    private static Bitmap DecodeBitmap(byte[] bytes)
    {
        if (bytes.Length == 0)
            throw new InvalidOperationException("Image data is empty.");
        if (bytes.Length > MaxImageBytes)
            throw new InvalidOperationException("Image is too large (limit 48 MB).");
        try
        {
            using var stream = new MemoryStream(bytes);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            if ((long)image.Width * image.Height > MaxImagePixels)
                throw new InvalidOperationException("Image resolution is too large.");
            return new Bitmap(image);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Unsupported or invalid image data: " + ex.Message, ex);
        }
    }
}

internal static class OcrRequestProcessor
{
    public static async Task<OcrDetailedResult> RecognizeAsync(
        Bitmap bitmap,
        string? requestedModel,
        string? language,
        CancellationToken cancellationToken)
    {
        var settings = SettingsStore.Load();
        string model = OcrEngineService.ResolveModel(requestedModel, settings.OcrModelSize);
        string? resolvedLanguage = ResolveLanguage(language);
        return await OcrEngineService.RecognizeAsync(bitmap, model, resolvedLanguage, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? ResolveLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return null;
        string value = language.Trim();
        if (value.Equals("auto", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("multilingual", StringComparison.OrdinalIgnoreCase))
            return null;
        var info = OcrLanguageService.QueryLanguage(value);
        if (info == null || !info.Supported)
            throw new InvalidOperationException(Localization.Format("ocr_language_unsupported", value, value));
        return info.Tag;
    }
}
