// iOCR - shared HTTP client creation with optional user-configured proxy.
using System.Net;
using System.Net.Http;

namespace iOCR.App;

public static class ProxyHttpClientFactory
{
    /// <summary>
    /// Creates an HttpClient using the configured proxy, or the process http_proxy/HTTP_PROXY
    /// environment variable when no proxy is configured in settings.
    /// </summary>
    public static HttpClient Create(string? configuredProxy, TimeSpan? timeout = null)
    {
        string proxy = ResolveProxy(configuredProxy);
        var handler = new HttpClientHandler { UseProxy = true };
        if (proxy.Length > 0)
            handler.Proxy = new WebProxy(proxy);
        return new HttpClient(handler)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(60)
        };
    }

    /// <summary>Validates and returns the effective proxy URL (empty string means no proxy).</summary>
    public static string ResolveProxy(string? configuredProxy)
    {
        string value = (configuredProxy ?? string.Empty).Trim();
        bool fromSettings = value.Length > 0;
        if (!fromSettings)
        {
            value = (Environment.GetEnvironmentVariable("http_proxy")
                ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
                ?? string.Empty).Trim();
        }
        if (value.Length == 0)
            return string.Empty;

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            // A malformed environment variable should not block saving settings.
            if (fromSettings)
                throw new InvalidOperationException(Localization.T("proxy_invalid"));
            AppLog.Warn("Ignoring invalid http_proxy environment variable: " + value);
            return string.Empty;
        }
        return value;
    }
}
