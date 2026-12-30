// iOCR - random API key generation for the HTTP services.
using System.Security.Cryptography;

namespace iOCR.App;

public static class ApiKeyGenerator
{
    public const string Prefix = "sk-iocr-";

    /// <summary>Creates a new URL-safe random key (192 bits of entropy).</summary>
    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[24];
        RandomNumberGenerator.Fill(bytes);
        string token = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        return Prefix + token;
    }
}
