// iOCR - controlled lifecycle wrapper for one HTTP service (OpenAI-compatible or MCP).
using System.Net;
using iOCR.App;

namespace iOCR.Services;

internal enum OcrServiceKind
{
    OpenAi,
    Mcp
}

internal sealed class OcrHttpService : IDisposable
{
    private readonly object _gate = new();
    private SimpleHttpServer? _server;
    private string _apiKey = string.Empty;

    public OcrHttpService(OcrServiceKind kind)
    {
        Kind = kind;
        ServiceName = kind == OcrServiceKind.OpenAi ? "openapi" : "mcp";
    }

    public OcrServiceKind Kind { get; }
    public string ServiceName { get; }
    public bool IsRunning
    {
        get { lock (_gate) return _server != null; }
    }
    public IPAddress? BoundAddress
    {
        get { lock (_gate) return _server?.BoundAddress; }
    }
    public int BoundPort
    {
        get { lock (_gate) return _server?.Port ?? 0; }
    }

    public void Start(string bindAddress, int port, string apiKey)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        IPAddress address = BindAddressService.Parse(bindAddress);
        lock (_gate)
        {
            if (_server != null)
                throw new InvalidOperationException("Service is already running.");
            _apiKey = apiKey.Trim();
            var server = new SimpleHttpServer(address, port, HandleAsync);
            _server = server;
        }
        AppLog.Info($"{ServiceName} service started on {BindAddressService.FormatHost(bindAddress)}:{port} (API key required)");
    }

    public void Stop()
    {
        SimpleHttpServer? server;
        lock (_gate)
        {
            server = _server;
            _server = null;
        }
        if (server == null)
            return;
        server.Dispose();
        AppLog.Info($"{ServiceName} service stopped");
    }

    private Task<HttpResponseData> HandleAsync(HttpRequestData request, CancellationToken cancellationToken) =>
        Kind == OcrServiceKind.OpenAi
            ? OpenAiOcrEndpoints.HandleAsync(request, ServiceName, _apiKey, cancellationToken)
            : McpOcrEndpoints.HandleAsync(request, ServiceName, _apiKey, cancellationToken);

    public void Dispose() => Stop();
}
