// iOCR - on-demand download and installation of standalone small/medium/server model packages.
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace iOCR.App;

/// <summary>Progress snapshot for a model package download.</summary>
public sealed record ModelDownloadProgress(
    string Stage,
    double Fraction,
    long BytesReceived,
    long TotalBytes,
    string Message);

internal sealed record ModelPackageInfo(string Url, long Size, string? Sha256);

/// <summary>
/// Downloads the standalone iOCR-models-small.zip / iOCR-models-medium.zip /
/// iOCR-models-server.zip packages from the official GitHub release, verifies them
/// and installs them into models\.
/// </summary>
public static class ModelDownloadService
{
    private const string UserAgent = "iOCR-Updater";
    private const int ProgressIntervalMs = 120;

    public static async Task DownloadAsync(
        string modelSize,
        string? downloadProxy,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? releaseApiUrl = null,
        HttpClient? httpClient = null)
    {
        ModelProfile? profile = ModelCatalog.Find(modelSize);
        if (profile == null || profile.Bundled)
            throw new InvalidOperationException(Localization.Format("model_download_unavailable", modelSize ?? string.Empty));

        using HttpClient? owned = httpClient == null
            ? ProxyHttpClientFactory.Create(downloadProxy, TimeSpan.FromMinutes(10))
            : null;
        HttpClient client = httpClient ?? owned!;

        progress?.Report(new ModelDownloadProgress(
            "resolve", 0, 0, 0, Localization.Format("model_download_resolving", profile.Id)));

        ModelPackageInfo package = await ResolvePackageAsync(
            client, profile, releaseApiUrl ?? ModelCatalog.ModelReleaseApiUrl, cancellationToken)
            .ConfigureAwait(false);

        string tempRoot = Path.Combine(Path.GetTempPath(), "iOCR", "model-packages", profile.Id);
        Directory.CreateDirectory(tempRoot);
        string zipPath = Path.Combine(tempRoot, profile.PackageAssetName);
        string stagingDir = Path.Combine(tempRoot, "staging");

        try
        {
            progress?.Report(new ModelDownloadProgress(
                "download", 0, 0, package.Size,
                Localization.Format("model_download_progress", profile.Id, "0 B", FormatSize(package.Size), 0)));

            await DownloadPackageAsync(client, package, zipPath, profile, progress, cancellationToken)
                .ConfigureAwait(false);

            progress?.Report(new ModelDownloadProgress(
                "verify", 1, package.Size, package.Size,
                Localization.Format("model_download_verifying", profile.Id)));
            await VerifyPackageAsync(zipPath, package, cancellationToken).ConfigureAwait(false);

            progress?.Report(new ModelDownloadProgress(
                "extract", 1, package.Size, package.Size,
                Localization.Format("model_download_extracting", profile.Id)));

            if (Directory.Exists(stagingDir))
                Directory.Delete(stagingDir, recursive: true);
            Directory.CreateDirectory(stagingDir);
            ExtractPackage(zipPath, stagingDir, profile);

            string installDir = ModelCatalog.InstallDirectory;
            Directory.CreateDirectory(installDir);
            foreach (string file in profile.RequiredFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Copy(Path.Combine(stagingDir, file), Path.Combine(installDir, file), overwrite: true);
            }

            RapidOcr.EvictModel(profile.Id);
            AppLog.Info($"OCR model package '{profile.Id}' installed into {installDir}");
            progress?.Report(new ModelDownloadProgress(
                "done", 1, package.Size, package.Size,
                Localization.Format("model_download_done", profile.Id)));
        }
        finally
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
        }
    }

    private static async Task<ModelPackageInfo> ResolvePackageAsync(
        HttpClient client, ModelProfile profile, string releaseApiUrl, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, releaseApiUrl);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"GitHub returned {(int)response.StatusCode} {response.ReasonPhrase} while looking up model packages.");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using JsonDocument document = await JsonDocument
            .ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unexpected GitHub release response.");

        if (!document.RootElement.TryGetProperty("assets", out JsonElement assets) ||
            assets.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException(Localization.Format("model_package_not_found", profile.Id));
        }

        string prefix = $"iOCR-models-{profile.Id}";
        JsonElement? fallback = null;
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
                continue;
            string name = ReadString(asset, "name") ?? string.Empty;
            string url = ReadString(asset, "browser_download_url") ?? string.Empty;
            if (url.Length == 0 || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.Equals(name, profile.PackageAssetName, StringComparison.OrdinalIgnoreCase))
                return BuildPackageInfo(asset, url);

            fallback ??= asset;
        }

        if (fallback is { } chosen)
            return BuildPackageInfo(chosen, ReadString(chosen, "browser_download_url")!);

        throw new InvalidDataException(Localization.Format("model_package_not_found", profile.Id));
    }

    private static ModelPackageInfo BuildPackageInfo(JsonElement asset, string url)
    {
        long size = 0;
        if (asset.TryGetProperty("size", out JsonElement sizeElement) &&
            sizeElement.ValueKind == JsonValueKind.Number)
            sizeElement.TryGetInt64(out size);

        string? sha256 = null;
        string? digest = ReadString(asset, "digest");
        if (!string.IsNullOrWhiteSpace(digest) &&
            digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            sha256 = digest["sha256:".Length..].Trim();

        return new ModelPackageInfo(url, size, sha256);
    }

    private static async Task DownloadPackageAsync(
        HttpClient client,
        ModelPackageInfo package,
        string destinationPath,
        ModelProfile profile,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client
            .GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long expected = package.Size > 0
            ? package.Size
            : response.Content.Headers.ContentLength ?? -1;

        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, useAsync: true);
        byte[] buffer = new byte[81920];
        long received = 0;
        var stopwatch = Stopwatch.StartNew();
        long lastReport = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (expected > 0 && received > expected)
                throw new InvalidDataException(Localization.T("model_download_size_mismatch"));

            if (progress != null &&
                (stopwatch.ElapsedMilliseconds - lastReport >= ProgressIntervalMs || received == expected))
            {
                lastReport = stopwatch.ElapsedMilliseconds;
                int percent = expected > 0 ? (int)Math.Round(received * 100d / expected) : 0;
                double fraction = expected > 0 ? Math.Clamp((double)received / expected, 0d, 1d) : 0d;
                progress.Report(new ModelDownloadProgress(
                    "download", fraction, received, expected,
                    Localization.Format("model_download_progress", profile.Id,
                        FormatSize(received), FormatSize(expected), percent)));
            }
        }

        if (expected > 0 && received != expected)
            throw new InvalidDataException(Localization.T("model_download_size_mismatch"));
    }

    private static async Task VerifyPackageAsync(
        string zipPath, ModelPackageInfo package, CancellationToken cancellationToken)
    {
        var info = new FileInfo(zipPath);
        if (package.Size > 0 && info.Length != package.Size)
            throw new InvalidDataException(Localization.T("model_download_size_mismatch"));

        if (!string.IsNullOrWhiteSpace(package.Sha256))
        {
            await using FileStream hashInput = File.OpenRead(zipPath);
            byte[] hash = await SHA256.HashDataAsync(hashInput, cancellationToken).ConfigureAwait(false);
            string actual = Convert.ToHexString(hash);
            if (!actual.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Localization.T("model_download_hash_mismatch"));
        }
    }

    private static void ExtractPackage(string zipPath, string stagingDir, ModelProfile profile)
    {
        string stagingFull = Path.GetFullPath(stagingDir);
        string prefix = stagingFull.EndsWith(Path.DirectorySeparatorChar)
            ? stagingFull
            : stagingFull + Path.DirectorySeparatorChar;

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('\\', '/');
            if (relative.Length == 0 || relative.EndsWith('/'))
                continue;
            while (relative.StartsWith("./", StringComparison.Ordinal))
                relative = relative[2..];
            // Accept both flat packages and packages with a models/ or models/ocr/ root.
            if (relative.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                relative = relative["models/".Length..];
            if (relative.StartsWith("ocr/", StringComparison.OrdinalIgnoreCase))
                relative = relative["ocr/".Length..];
            if (relative.Length == 0 || Path.IsPathRooted(relative))
                throw new InvalidDataException("Model package contains an invalid path: " + entry.FullName);

            string[] parts = relative.Split('/');
            if (parts.Any(part => part.Length == 0 || part == "." || part == ".."))
                throw new InvalidDataException("Model package contains an invalid path: " + entry.FullName);

            string destination = Path.GetFullPath(
                Path.Combine(stagingFull, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Model package contains an unsafe path: " + entry.FullName);

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
        }

        foreach (string required in profile.RequiredFiles)
        {
            if (!File.Exists(Path.Combine(stagingFull, required)))
                throw new InvalidDataException(
                    Localization.Format("model_package_incomplete", profile.Id, required));
        }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024d).ToString("F1", CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024d * 1024d)).ToString("F1", CultureInfo.InvariantCulture) + " MB";
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
