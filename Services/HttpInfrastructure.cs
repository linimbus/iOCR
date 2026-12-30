// iOCR - minimal HTTP/1.1 server over TcpListener (no URL ACL/admin requirement).
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using iOCR.App;

namespace iOCR.Services;

internal static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

internal sealed class HttpRequestData
{
    public string Method { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string RawTarget { get; init; } = string.Empty;
    public Dictionary<string, string> Headers { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = Array.Empty<byte>();

    public string? Header(string name) =>
        Headers.TryGetValue(name, out string? value) ? value : null;
}

internal sealed class HttpResponseData
{
    public int StatusCode { get; init; } = 200;
    public string ContentType { get; init; } = "application/json; charset=utf-8";
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = Array.Empty<byte>();

    public static HttpResponseData Json(int status, object payload) => new()
    {
        StatusCode = status,
        Body = JsonSerializer.SerializeToUtf8Bytes(payload, JsonDefaults.Options)
    };

    public static HttpResponseData Text(int status, string text, string contentType = "text/plain; charset=utf-8") => new()
    {
        StatusCode = status,
        ContentType = contentType,
        Body = Encoding.UTF8.GetBytes(text)
    };

    public static HttpResponseData Empty(int status) => new() { StatusCode = status };
}

internal sealed class HttpProtocolException : Exception
{
    public HttpProtocolException(int statusCode, string message) : base(message) =>
        StatusCode = statusCode;

    public int StatusCode { get; }
}

internal sealed class SimpleHttpServer : IDisposable
{
    private const int MaxHeaderLineBytes = 32768;
    private const int MaxHeaderCount = 128;
    private const int MaxBodyBytes = 64 * 1024 * 1024;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<HttpRequestData, CancellationToken, Task<HttpResponseData>> _handler;
    private readonly object _gate = new();
    private int _stopped;

    public SimpleHttpServer(
        IPAddress address,
        int port,
        Func<HttpRequestData, CancellationToken, Task<HttpResponseData>> handler)
    {
        _handler = handler;
        _listener = new TcpListener(address, port);
        try
        {
            _listener.Start(64);
        }
        catch
        {
            _listener.Dispose();
            throw;
        }

        BoundAddress = address;
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public IPAddress BoundAddress { get; }
    public int Port { get; }
    public bool IsRunning => Volatile.Read(ref _stopped) == 0;

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex)
            {
                AppLog.Warn("HTTP accept failed: " + ex.Message);
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serviceToken)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                HttpRequestData? request;
                using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(serviceToken))
                {
                    readCts.CancelAfter(TimeSpan.FromSeconds(60));
                    try
                    {
                        request = await ReadRequestAsync(stream, readCts.Token).ConfigureAwait(false);
                    }
                    catch (HttpProtocolException ex)
                    {
                        await WriteResponseAsync(stream, HttpResponseData.Text(ex.StatusCode, ex.Message),
                            CancellationToken.None).ConfigureAwait(false);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }

                if (request == null)
                    return;

                HttpResponseData response;
                try
                {
                    response = await _handler(request, serviceToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    response = HttpResponseData.Json(503, new Dictionary<string, object?>
                    {
                        ["error"] = new Dictionary<string, object?>
                        {
                            ["message"] = "Service stopped or request cancelled.",
                            ["type"] = "service_unavailable"
                        }
                    });
                }
                catch (Exception ex)
                {
                    AppLog.Error($"HTTP handler error for {request.Method} {request.Path}: {ex}");
                    response = HttpResponseData.Json(500, new Dictionary<string, object?>
                    {
                        ["error"] = new Dictionary<string, object?>
                        {
                            ["message"] = ex.Message,
                            ["type"] = "server_error"
                        }
                    });
                }

                await WriteResponseAsync(stream, response, CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                AppLog.Warn("HTTP connection error: " + ex.Message);
            }
        }
    }

    private static async Task<HttpRequestData?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var reader = new BufferedReader(stream);
        string? requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        while (requestLine != null && requestLine.Length == 0)
            requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (requestLine == null)
            return null;

        string[] parts = requestLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new HttpProtocolException(400, "Invalid HTTP request line.");
        string method = parts[0].ToUpperInvariant();
        string rawTarget = parts[1];
        int queryIndex = rawTarget.IndexOf('?');
        string rawPath = queryIndex >= 0 ? rawTarget[..queryIndex] : rawTarget;
        string path = Uri.UnescapeDataString(rawPath);
        if (!path.StartsWith('/'))
            path = "/" + path;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int headerCount = 0;
        while (true)
        {
            string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                throw new HttpProtocolException(400, "Unexpected end of HTTP headers.");
            if (line.Length == 0)
                break;
            if (++headerCount > MaxHeaderCount)
                throw new HttpProtocolException(431, "Too many HTTP headers.");
            int colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out string? existing))
                headers[name] = existing + ", " + value;
            else
                headers[name] = value;
        }

        if (headers.TryGetValue("Expect", out string? expect) &&
            expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            byte[] continueBytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
            await stream.WriteAsync(continueBytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        byte[] body;
        bool chunked = headers.TryGetValue("Transfer-Encoding", out string? transferEncoding) &&
            transferEncoding.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        if (chunked)
        {
            body = await ReadChunkedBodyAsync(reader, cancellationToken).ConfigureAwait(false);
        }
        else if (headers.TryGetValue("Content-Length", out string? lengthText))
        {
            if (!long.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out long length) ||
                length < 0)
                throw new HttpProtocolException(400, "Invalid Content-Length header.");
            if (length > MaxBodyBytes)
                throw new HttpProtocolException(413, "Request body is too large.");
            body = await reader.ReadExactAsync((int)length, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            body = Array.Empty<byte>();
        }

        return new HttpRequestData
        {
            Method = method,
            Path = path,
            RawTarget = rawTarget,
            Headers = headers,
            Body = body
        };
    }

    private static async Task<byte[]> ReadChunkedBodyAsync(BufferedReader reader, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        while (true)
        {
            string? sizeLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new HttpProtocolException(400, "Unexpected end of chunked body.");
            int extension = sizeLine.IndexOf(';');
            string sizeText = (extension >= 0 ? sizeLine[..extension] : sizeLine).Trim();
            if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int size) ||
                size < 0)
                throw new HttpProtocolException(400, "Invalid chunk size.");
            if (size == 0)
            {
                while (true)
                {
                    string? trailer = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(trailer))
                        break;
                }
                break;
            }
            if (buffer.Length + size > MaxBodyBytes)
                throw new HttpProtocolException(413, "Request body is too large.");
            byte[] chunk = await reader.ReadExactAsync(size, cancellationToken).ConfigureAwait(false);
            buffer.Write(chunk, 0, chunk.Length);
            string? endLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (endLine is not { Length: 0 })
                throw new HttpProtocolException(400, "Invalid chunk terminator.");
        }
        return buffer.ToArray();
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream, HttpResponseData response, CancellationToken cancellationToken)
    {
        string reason = response.StatusCode switch
        {
            200 => "OK",
            201 => "Created",
            202 => "Accepted",
            204 => "No Content",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            413 => "Payload Too Large",
            415 => "Unsupported Media Type",
            431 => "Request Header Fields Too Large",
            500 => "Internal Server Error",
            503 => "Service Unavailable",
            _ => "OK"
        };

        var header = new StringBuilder();
        header.Append($"HTTP/1.1 {response.StatusCode} {reason}\r\n");
        if (response.Body.Length > 0 || response.StatusCode != 204)
            header.Append($"Content-Type: {response.ContentType}\r\n");
        header.Append($"Content-Length: {response.Body.Length}\r\n");
        header.Append("Connection: close\r\n");
        header.Append("Access-Control-Allow-Origin: *\r\n");
        header.Append("Access-Control-Allow-Headers: Content-Type, Authorization, X-API-Key, Api-Key, Mcp-Session-Id, Mcp-Protocol-Version\r\n");
        header.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
        header.Append("Access-Control-Expose-Headers: WWW-Authenticate\r\n");
        header.Append("X-Content-Type-Options: nosniff\r\n");
        foreach (var pair in response.Headers)
            header.Append($"{pair.Key}: {pair.Value}\r\n");
        header.Append("\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(header.ToString());
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        if (response.Body.Length > 0)
            await stream.WriteAsync(response.Body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return;
        lock (_gate)
        {
            try { _cts.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
            try { _listener.Dispose(); } catch { }
        }
    }

    public void Dispose() => Stop();

    private sealed class BufferedReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[8192];
        private int _position;
        private int _length;

        public BufferedReader(Stream stream) => _stream = stream;

        private async Task<int> ReadByteAsync(CancellationToken cancellationToken)
        {
            if (_position >= _length)
            {
                _length = await _stream.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                _position = 0;
                if (_length == 0)
                    return -1;
            }
            return _buffer[_position++];
        }

        public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            using var line = new MemoryStream();
            while (true)
            {
                int value = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
                if (value < 0)
                {
                    if (line.Length == 0)
                        return null;
                    return DecodeLine(line.ToArray());
                }
                if (value == '\n')
                    return DecodeLine(line.ToArray());
                line.WriteByte((byte)value);
                if (line.Length > MaxHeaderLineBytes)
                    throw new HttpProtocolException(431, "HTTP line is too long.");
            }
        }

        private static string DecodeLine(byte[] bytes)
        {
            int length = bytes.Length;
            if (length > 0 && bytes[length - 1] == '\r')
                length--;
            return Encoding.UTF8.GetString(bytes, 0, length);
        }

        public async Task<byte[]> ReadExactAsync(int count, CancellationToken cancellationToken)
        {
            if (count <= 0)
                return Array.Empty<byte>();
            byte[] result = new byte[count];
            int offset = 0;
            int buffered = Math.Min(_length - _position, count);
            if (buffered > 0)
            {
                Buffer.BlockCopy(_buffer, _position, result, 0, buffered);
                _position += buffered;
                offset += buffered;
            }
            while (offset < count)
            {
                int read = await _stream.ReadAsync(result.AsMemory(offset, count - offset), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                    throw new HttpProtocolException(400, "Unexpected end of HTTP body.");
                offset += read;
            }
            return result;
        }
    }
}
