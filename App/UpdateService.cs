// iOCR - update checks and official GitHub release package installation.
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace iOCR.App;

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required string TagName { get; init; }
    public required string ReleasePageUrl { get; init; }
    public required string AssetName { get; init; }
    public required string DownloadUrl { get; init; }
    public long Size { get; init; }
    public string? Sha256 { get; init; }
}

public static class UpdateService
{
    public const string OfficialWebsiteUrl = "https://github.com/linimbus/iOCR";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/linimbus/iOCR/releases/latest";
    private const string UserAgent = "iOCR-Updater";

    public static Version CurrentVersion
    {
        get
        {
            Version version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return Normalize(version);
        }
    }

    public static string RuntimeId =>
        RuntimeInformation.ProcessArchitecture == Architecture.X86 ? "win-x86" : "win-x64";

    /// <summary>Returns the newer official release package, or null when already up to date.</summary>
    public static async Task<UpdateInfo?> CheckForUpdateAsync(
        Version? currentVersion = null,
        string? releaseApiUrl = null,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default,
        string? downloadProxy = null)
    {
        Version current = Normalize(currentVersion ?? CurrentVersion);
        using HttpClient? ownedClient = httpClient == null ? CreateHttpClient(downloadProxy) : null;
        HttpClient client = httpClient ?? ownedClient!;

        using var request = new HttpRequestMessage(HttpMethod.Get, releaseApiUrl ?? LatestReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"GitHub returned {(int)response.StatusCode} {response.ReasonPhrase} while checking for updates.");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using JsonDocument document = await JsonDocument
            .ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unexpected GitHub release response.");

        string tagName = ReadString(root, "tag_name") ?? string.Empty;
        if (!TryParseVersion(tagName, out Version version))
            throw new InvalidDataException("Unable to parse the latest release version: " + tagName);
        if (version <= current)
            return null;

        string releaseUrl = ReadString(root, "html_url") ?? OfficialWebsiteUrl + "/releases";
        string runtime = RuntimeId;
        string preferredName = $"iOCR-v{version.ToString(3)}-{runtime}.zip";
        UpdateInfo? preferred = null;
        UpdateInfo? fallback = null;

        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object)
                    continue;
                string name = ReadString(asset, "name") ?? string.Empty;
                string downloadUrl = ReadString(asset, "browser_download_url") ?? string.Empty;
                if (downloadUrl.Length == 0 ||
                    !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                    !name.StartsWith("iOCR", StringComparison.OrdinalIgnoreCase) ||
                    !name.Contains(runtime, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long size = 0;
                if (asset.TryGetProperty("size", out JsonElement sizeElement) &&
                    sizeElement.ValueKind == JsonValueKind.Number)
                {
                    sizeElement.TryGetInt64(out size);
                }

                string? sha256 = null;
                string? digest = ReadString(asset, "digest");
                if (!string.IsNullOrWhiteSpace(digest) &&
                    digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    sha256 = digest["sha256:".Length..].Trim();
                }

                var info = new UpdateInfo
                {
                    Version = version,
                    TagName = tagName,
                    ReleasePageUrl = releaseUrl,
                    AssetName = name,
                    DownloadUrl = downloadUrl,
                    Size = size,
                    Sha256 = sha256
                };
                if (string.Equals(name, preferredName, StringComparison.OrdinalIgnoreCase))
                {
                    preferred = info;
                    break;
                }
                fallback ??= info;
            }
        }

        UpdateInfo? selected = preferred ?? fallback;
        if (selected == null)
        {
            throw new InvalidDataException(
                $"Release {tagName} does not contain an official update package for {runtime} ({preferredName}).");
        }
        return selected;
    }

    /// <summary>Downloads and extracts the official release zip into a staging folder; returns the staging path.</summary>
    public static async Task<string> DownloadUpdateAsync(
        UpdateInfo update,
        IProgress<double>? progress = null,
        string? destinationRoot = null,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default,
        string? downloadProxy = null)
    {
        string root = destinationRoot ?? Path.Combine(Path.GetTempPath(), "iOCR", "updates");
        string updateDir = Path.Combine(root, "v" + update.Version.ToString(3));
        if (Directory.Exists(updateDir))
            Directory.Delete(updateDir, recursive: true);
        string stagingDir = Path.Combine(updateDir, "staging");
        Directory.CreateDirectory(stagingDir);
        string zipPath = Path.Combine(updateDir, "package.zip");

        using HttpClient? ownedClient = httpClient == null ? CreateHttpClient(downloadProxy) : null;
        HttpClient client = httpClient ?? ownedClient!;
        using HttpResponseMessage response = await client
            .GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long expectedBytes = update.Size > 0
            ? update.Size
            : response.Content.Headers.ContentLength ?? -1;
        await using (Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var output = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None,
                        81920, useAsync: true))
        {
            byte[] buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                if (expectedBytes > 0)
                    progress?.Report(Math.Clamp((double)received / expectedBytes, 0d, 1d));
            }
        }

        var downloaded = new FileInfo(zipPath);
        if (expectedBytes > 0 && downloaded.Length != expectedBytes)
        {
            throw new InvalidDataException(
                $"Update package size mismatch: expected {expectedBytes} bytes, got {downloaded.Length} bytes.");
        }

        if (!string.IsNullOrWhiteSpace(update.Sha256))
        {
            await using FileStream hashInput = File.OpenRead(zipPath);
            byte[] hash = await SHA256.HashDataAsync(hashInput, cancellationToken).ConfigureAwait(false);
            string actual = Convert.ToHexString(hash);
            if (!actual.Equals(update.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update package SHA256 verification failed.");
        }

        ExtractPackage(zipPath, stagingDir);
        progress?.Report(1d);
        return stagingDir;
    }

    public static void DiscardDownload(string stagingDir)
    {
        try
        {
            string? updateDir = Path.GetDirectoryName(Path.GetFullPath(stagingDir));
            if (!string.IsNullOrEmpty(updateDir) && Directory.Exists(updateDir))
                Directory.Delete(updateDir, recursive: true);
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to clean update staging folder: " + ex.Message);
        }
    }

    /// <summary>Starts a hidden PowerShell script that replaces the app files after this process exits and relaunches iOCR.</summary>
    public static void LaunchInstaller(string stagingDir, string installDir, int? waitForProcessId = null, bool relaunch = true)
    {
        string staging = Path.GetFullPath(stagingDir);
        string target = Path.GetFullPath(installDir);
        string scriptDir = Path.GetDirectoryName(staging) ?? Path.Combine(Path.GetTempPath(), "iOCR", "updates");
        Directory.CreateDirectory(scriptDir);
        string scriptPath = Path.Combine(scriptDir, "apply-update.ps1");
        string logPath = Path.Combine(scriptDir, "apply-update.log");
        int pid = waitForProcessId ?? Environment.ProcessId;

        string script = $$"""
            $ErrorActionPreference = 'Stop'
            $pidToWait = {{pid}}
            $relaunch = {{(relaunch ? 1 : 0)}}
            $source = '{{EscapePowerShell(staging)}}'
            $target = '{{EscapePowerShell(target)}}'
            $log = '{{EscapePowerShell(logPath)}}'
            $exe = Join-Path $target 'iOCR.exe'
            try {
                if ($pidToWait -gt 0) {
                    try { Wait-Process -Id $pidToWait -Timeout 60 -ErrorAction SilentlyContinue } catch {}
                    Start-Sleep -Milliseconds 500
                }
                $copied = $false
                for ($i = 0; $i -lt 20 -and -not $copied; $i++) {
                    try {
                        Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force -ErrorAction Stop
                        $copied = $true
                    } catch {
                        Start-Sleep -Milliseconds 500
                    }
                }
                if (-not $copied) { throw 'Failed to copy update files into the installation folder.' }
                if ($relaunch -eq 1) { Start-Process -FilePath $exe -WorkingDirectory $target }
                "OK $(Get-Date -Format o)" | Set-Content -LiteralPath $log -Encoding UTF8
            } catch {
                "ERROR $($_.Exception.Message)" | Set-Content -LiteralPath $log -Encoding UTF8
            }
            Remove-Item -LiteralPath $source -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """;

        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (Process.Start(startInfo) == null)
            throw new InvalidOperationException("Unable to start the update installer script.");
    }

    private static void ExtractPackage(string zipPath, string stagingDir)
    {
        string stagingFull = Path.GetFullPath(stagingDir);
        string prefix = stagingFull.EndsWith(Path.DirectorySeparatorChar)
            ? stagingFull
            : stagingFull + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        bool hasExe = false;
        bool hasModels = false;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('\\', '/');
            if (relative.Length == 0 || relative.EndsWith('/'))
                continue;
            while (relative.StartsWith("./", StringComparison.Ordinal))
                relative = relative[2..];
            if (relative.Length == 0 || Path.IsPathRooted(relative))
                throw new InvalidDataException("Update package contains an invalid path: " + entry.FullName);

            string[] parts = relative.Split('/');
            if (parts.Any(part => part.Length == 0 || part == "." || part == ".."))
                throw new InvalidDataException("Update package contains an invalid path: " + entry.FullName);

            string destination = Path.GetFullPath(
                Path.Combine(stagingFull, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update package contains an unsafe path: " + entry.FullName);

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
            if (string.Equals(relative, "iOCR.exe", StringComparison.OrdinalIgnoreCase))
                hasExe = true;
            if (relative.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                hasModels = true;
        }

        if (!hasExe || !hasModels || !File.Exists(Path.Combine(stagingFull, "iOCR.exe")))
            throw new InvalidDataException("Update package is incomplete: iOCR.exe and models/ are required.");
    }

    private static HttpClient CreateHttpClient(string? downloadProxy) =>
        ProxyHttpClientFactory.Create(downloadProxy, TimeSpan.FromSeconds(60));

    private static Version Normalize(Version version) =>
        new(Math.Max(version.Major, 0), Math.Max(version.Minor, 0), Math.Max(version.Build, 0));

    private static bool TryParseVersion(string text, out Version version)
    {
        version = new Version(0, 0, 0);
        string value = (text ?? string.Empty).Trim().TrimStart('v', 'V');
        if (!Version.TryParse(value, out Version? parsed))
            return false;
        version = Normalize(parsed);
        return true;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string EscapePowerShell(string value) => value.Replace("'", "''");
}
