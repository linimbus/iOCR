// iOCR - API key authentication shared by the OpenAI-compatible and MCP services.
using System.Security.Cryptography;
using System.Text;

namespace iOCR.Services;

internal static class ApiKeyAuth
{
    private const string ErrorType = "authentication_error";
    private const string ErrorCode = "invalid_api_key";

    public static HttpResponseData? Authenticate(HttpRequestData request, string expectedApiKey)
    {
        if (request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
            return null;

        string? provided = ExtractApiKey(request);
        if (!string.IsNullOrWhiteSpace(expectedApiKey) &&
            !string.IsNullOrWhiteSpace(provided) &&
            FixedTimeEquals(provided, expectedApiKey))
        {
            return null;
        }

        return Unauthorized();
    }

    private static string? ExtractApiKey(HttpRequestData request)
    {
        string? authorization = request.Header("Authorization");
        if (!string.IsNullOrWhiteSpace(authorization))
        {
            string value = authorization.Trim();
            const string bearerPrefix = "Bearer ";
            if (value.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string token = value[bearerPrefix.Length..].Trim();
                if (token.Length > 0)
                    return token;
            }
            else if (!value.Any(char.IsWhiteSpace))
            {
                // Tolerate clients that send the key without the "Bearer" scheme.
                return value;
            }
        }

        foreach (string headerName in new[] { "X-API-Key", "Api-Key" })
        {
            string? value = request.Header(headerName);
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return null;
    }

    private static bool FixedTimeEquals(string provided, string expected)
    {
        byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }

    private static HttpResponseData Unauthorized()
    {
        var response = HttpResponseData.Json(401, new Dictionary<string, object?>
        {
            ["error"] = new Dictionary<string, object?>
            {
                ["message"] = "Invalid or missing API key. Send it as 'Authorization: Bearer <key>' or 'X-API-Key: <key>'.",
                ["type"] = ErrorType,
                ["param"] = null,
                ["code"] = ErrorCode
            }
        });
        response.Headers["WWW-Authenticate"] = "Bearer realm=\"iOCR\"";
        return response;
    }
}
