using System.Net;
using System.Text.RegularExpressions;

namespace Studio.Dataverse;

public static partial class DataverseTransport
{
    /// <summary>Resolve a commercial environment's tenant before sign-in. The caller must still
    /// verify the tenant and organization with Dataverse after Microsoft authentication.</summary>
    public static async Task<Guid> DiscoverTenantAsync(Uri origin, CancellationToken ct)
    {
        using var handler = CreateHandler();
        return await DiscoverTenantAsync(origin, handler, ct).ConfigureAwait(false);
    }

    internal static async Task<Guid> DiscoverTenantAsync(Uri origin, HttpMessageHandler handler, CancellationToken ct)
    {
        var resource = ValidateOrigin(origin.OriginalString);
        // The Web API returns the resource tenant without credentials. Never follow an endpoint or
        // request a token from a header value. Only the validated tenant GUID crosses this boundary.
        var endpoint = new Uri(resource, "api/data/v9.2/WhoAmI");
        using var client = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(12) };
        try
        {
            ct.ThrowIfCancellationRequested();
            using var response = await client.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Unauthorized ||
                response.RequestMessage?.RequestUri is { } actual && actual != endpoint ||
                !response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var challenges) ||
                challenges.Count != 1)
                throw DiscoveryFailed();

            return ReadTenant(challenges.Single(), resource);
        }
        catch (HttpRequestException) { throw DiscoveryFailed(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw DiscoveryFailed(); }
    }

    private static DataverseException DiscoveryFailed() => new("tenant_discovery", 502);

    // Accept the two simple URI parameters returned by the Dataverse SDK challenge,
    // with or without surrounding quotes. Reject ambiguous schemes or repeated keys.
    private static Guid ReadTenant(string challenge, Uri origin)
    {
        if (challenge.Length is < 8 or > 4096 || challenge.Any(c => c is < ' ' or > '~') ||
            !challenge.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            throw DiscoveryFailed();

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in challenge[7..].Split(','))
        {
            var separator = pair.IndexOf('=');
            if (separator < 1) throw DiscoveryFailed();
            var key = pair[..separator].Trim();
            var value = pair[(separator + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            if (!values.TryAdd(key, value)) throw DiscoveryFailed();
        }

        if (values.Count != 2 || !values.TryGetValue("authorization_uri", out var authority) ||
            !values.TryGetValue("resource_id", out var resource) ||
            !CommercialOrigin().IsMatch(resource.ToLowerInvariant()) || new Uri(resource) != origin)
            throw DiscoveryFailed();

        var match = TenantAuthority().Match(authority.ToLowerInvariant());
        if (!match.Success || !Guid.TryParseExact(match.Groups[1].Value, "D", out var tenant) || tenant == Guid.Empty)
            throw DiscoveryFailed();
        return tenant;
    }

    [GeneratedRegex(@"\Ahttps://login\.(?:microsoftonline\.com|windows\.net)/([a-f0-9-]{36})(?:/oauth2/(?:v2\.0/)?authorize)?/?\z")]
    private static partial Regex TenantAuthority();
}
