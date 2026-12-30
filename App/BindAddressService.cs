// iOCR - local bind address enumeration.
using System.Net;
using System.Net.NetworkInformation;

namespace iOCR.App;

public sealed record BindAddressOption(string Value, string Display);

public static class BindAddressService
{
    public const string LoopbackIPv4 = "127.0.0.1";
    public const string LoopbackIPv6 = "::1";
    public const string AnyIPv4 = "0.0.0.0";
    public const string AnyIPv6 = "::";

    public static IReadOnlyList<BindAddressOption> GetOptions(string? savedAddress = null)
    {
        var result = new List<BindAddressOption>
        {
            new(LoopbackIPv4, Localization.T("ipv4_loopback")),
            new(LoopbackIPv6, Localization.T("ipv6_loopback")),
            new(AnyIPv4, Localization.T("ipv4_any")),
            new(AnyIPv6, Localization.T("ipv6_any"))
        };
        var seen = new HashSet<string>(result.Select(item => item.Value), StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                    continue;
                foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily is not (System.Net.Sockets.AddressFamily.InterNetwork or
                        System.Net.Sockets.AddressFamily.InterNetworkV6))
                        continue;
                    if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
                        address.IsIPv6LinkLocal)
                        continue;
                    string value = address.ToString();
                    if (!seen.Add(value))
                        continue;
                    result.Add(new BindAddressOption(value, $"{value} ({networkInterface.Name})"));
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to enumerate network interfaces: " + ex.Message);
        }

        if (!string.IsNullOrWhiteSpace(savedAddress) && seen.Add(savedAddress.Trim()))
            result.Add(new BindAddressOption(savedAddress.Trim(), savedAddress.Trim()));

        return result;
    }

    public static IPAddress Parse(string? address)
    {
        string value = (address ?? string.Empty).Trim();
        if (value.Equals(AnyIPv4, StringComparison.Ordinal))
            return IPAddress.Any;
        if (value.Equals(AnyIPv6, StringComparison.Ordinal))
            return IPAddress.IPv6Any;
        if (IPAddress.TryParse(value, out var parsed))
            return parsed;
        return IPAddress.Loopback;
    }

    public static bool IsIPv6(string? address) =>
        IPAddress.TryParse((address ?? string.Empty).Trim(), out var parsed) &&
        parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    public static string FormatHost(string? address)
    {
        string value = string.IsNullOrWhiteSpace(address) ? LoopbackIPv4 : address.Trim();
        return IsIPv6(value) ? $"[{value}]" : value;
    }

    public static string BuildEndpoint(string? address, int port, string path) =>
        $"http://{FormatHost(address)}:{port}{path}";
}
