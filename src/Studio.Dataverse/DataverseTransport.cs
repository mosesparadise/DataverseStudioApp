using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Studio.Dataverse;

public static partial class DataverseTransport
{
    // Commercial regions from https://learn.microsoft.com/power-platform/admin/new-datacenter-regions
    [GeneratedRegex(@"\Ahttps://([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)\.(crm(?:[2-8]|1[1245679]|2[012])?\.dynamics\.com)(?::443)?/?\z")]
    private static partial Regex CommercialOrigin();

    // Match the raw input before Uri can normalize an unsafe path, Unicode label or trailing whitespace.
    public static Uri ValidateOrigin(string url)
    {
        if (url is not { Length: > 0 and <= 128 } || !url.All(char.IsAscii))
            throw new DataverseException("invalid_environment", 400);
        var match = CommercialOrigin().Match(url.ToLowerInvariant());
        if (!match.Success) throw new DataverseException("invalid_environment", 400);
        return new Uri($"https://{match.Groups[1].Value}.{match.Groups[2].Value}");
    }

    internal static Uri ApplicationApiOrigin(Uri validatedOrigin)
    {
        var host = validatedOrigin.Host;
        return new Uri("https://" + host.Insert(host.IndexOf('.'), ".api"));
    }

    internal static bool IsSupported(Uri resource, Uri api)
    {
        if (!resource.IsAbsoluteUri || !api.IsAbsoluteUri
            || !resource.OriginalString.All(char.IsAscii) || !api.OriginalString.All(char.IsAscii))
            return false;
        var match = CommercialOrigin().Match(resource.OriginalString.ToLowerInvariant());
        if (!match.Success) return false;
        var expected = $"https://{match.Groups[1].Value}.api.{match.Groups[2].Value}";
        var value = api.OriginalString;
        return value.Equals(expected, StringComparison.OrdinalIgnoreCase)
            || value.Equals(expected + "/", StringComparison.OrdinalIgnoreCase)
            || value.Equals(expected + ":443", StringComparison.OrdinalIgnoreCase)
            || value.Equals(expected + ":443/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Use a dedicated direct connection to a validated public IP while retaining TLS hostname validation.</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        ConnectCallback = ConnectAsync
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
        if (endpoint.Port != 443 || addresses.Length == 0 || !addresses.All(IsPublic))
            throw new HttpRequestException("Invalid destination");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static readonly IPNetwork[] Excluded =
        new[] {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16",
            "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16",
            "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20"
        }.Select(IPNetwork.Parse).ToArray();

    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return (address.AddressFamily == AddressFamily.InterNetwork || GlobalV6.Contains(address))
            && !Excluded.Any(network => network.Contains(address));
    }
}
