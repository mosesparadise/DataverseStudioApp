using System.Text.Json;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

/// <summary>Read-only Global Discovery and Dataverse v9.2 client. Use a dedicated redirect-free HttpClient.</summary>
public sealed partial class DataverseClient(HttpClient http)
{
    private readonly ReadGate gate = new();
    private static readonly Uri Discovery = new("https://globaldisco.crm.dynamics.com/api/discovery/v2.0/Instances");
    private const string Api = "/api/data/v9.2/";

    public Task<IReadOnlyList<DataverseEnvironment>> DiscoverAsync(Guid tenantId, string discoveryToken, CancellationToken ct) =>
        RunAsync<IReadOnlyList<DataverseEnvironment>>(discoveryToken, async read =>
        {
            if (tenantId == Guid.Empty) throw new DataverseException("invalid_scope", 400);
            const string fields = "TenantId,Id,EnvironmentId,Url,ApiUrl,FriendlyName,State";
            Uri? uri = new($"{Discovery}?$select={fields}");
            var results = new Dictionary<Guid, DataverseEnvironment>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { uri.OriginalString };
            while (uri != null)
            {
                if (seen.Count > 20) throw new DataverseException("response_limit", 413);
                using var data = await read.GetAsync(uri);
                foreach (var row in ApiRead.Values(data.RootElement))
                {
                    if (Id(row, "TenantId") != tenantId || Number(row, "State") != 0 || Id(row, "Id") is not Guid org
                        || !Uri.TryCreate(Text(row, "Url"), UriKind.Absolute, out var resource)
                        || !Uri.TryCreate(Text(row, "ApiUrl"), UriKind.Absolute, out var api)
                        || !DataverseTransport.IsSupported(resource, api))
                        continue;

                    var name = Text(row, "FriendlyName");
                    var target = new DataverseEnvironment(tenantId, org, Text(row, "EnvironmentId"),
                        string.IsNullOrWhiteSpace(name) ? resource.Host : name, resource, api);
                    if (!results.TryAdd(org, target) && results[org] != target)
                        throw new DataverseException("invalid_environment", 400);
                }
                uri = ApiRead.Next(data.RootElement, Discovery, fields, seen);
            }
            return results.Values.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }, ct);

    public Task<VerifiedEnvironment> VerifyAsync(
        DataverseEnvironment environment, string token, bool enrich, CancellationToken ct) =>
        VerifyAsync(environment, token, enrich, allowAuditOnly: false, ct);

    public Task<VerifiedEnvironment> VerifyDesktopAsync(
        DataverseEnvironment environment, string token, bool enrich, CancellationToken ct) =>
        VerifyAsync(environment, token, enrich, allowAuditOnly: true, ct);

    private Task<VerifiedEnvironment> VerifyAsync(
        DataverseEnvironment environment, string token, bool enrich, bool allowAuditOnly, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            Validate(environment);
            var user = await WhoAmIAsync(read, environment);
            var probe = new Uri(environment.ApiOrigin, Api + "plugintracelogs?$select=plugintracelogid,organizationid&$top=1");
            try
            {
                using var data = await read.GetAsync(probe);
                foreach (var row in ApiRead.Values(data.RootElement))
                    VerifyOrganization(row, environment.OrganizationId);
            }
            catch (DataverseException ex) when (allowAuditOnly && ex.StatusCode == 403)
            {
                var auditProbe = new Uri(environment.ApiOrigin, Api + "audits?$select=auditid&$top=1");
                using var data = await read.GetAsync(auditProbe);
                foreach (var row in ApiRead.Values(data.RootElement))
                {
                    VerifyOrganization(row, environment.OrganizationId);
                    if (Id(row, "auditid") is null) throw new DataverseException("invalid_response", 502);
                }
                return new VerifiedEnvironment(environment, user, "unknown") { TraceAccess = false };
            }

            var capture = "unknown";
            if (enrich)
            {
                try
                {
                    var url = new Uri(environment.ApiOrigin, $"{Api}organizations({environment.OrganizationId})?$select=plugintracelogsetting");
                    using var settings = await read.GetAsync(url);
                    VerifyOrganization(settings.RootElement, environment.OrganizationId);
                    capture = Number(settings.RootElement, "plugintracelogsetting") switch
                    {
                        0 => "off",
                        1 => "exceptions",
                        2 => "all",
                        _ => "unknown"
                    };
                }
                catch (DataverseException ex) when (ex.StatusCode is 403 or 404) { /* Optional enrichment. */ }
            }
            return new VerifiedEnvironment(environment, user, capture);
        }, ct);

    public Task RevalidateAsync(VerifiedEnvironment scope, string token, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (await WhoAmIAsync(read, scope.Environment) != scope.UserId)
                throw new DataverseException("user_mismatch", 409);
            return true;
        }, ct, scope);

    private static async Task<Guid> WhoAmIAsync(ApiRead read, DataverseEnvironment environment)
    {
        using var message = await read.GetAsync(new(environment.ApiOrigin, Api + "WhoAmI"));
        if (Id(message.RootElement, "OrganizationId") != environment.OrganizationId)
            throw new DataverseException("organization_mismatch", 409);
        return Id(message.RootElement, "UserId") ?? throw new DataverseException("invalid_response", 502);
    }

    private static void Validate(DataverseEnvironment environment)
    {
        if (environment.TenantId == Guid.Empty || environment.OrganizationId == Guid.Empty
            || !DataverseTransport.IsSupported(environment.ResourceOrigin, environment.ApiOrigin))
            throw new DataverseException("invalid_environment", 400);
    }

    private async Task<T> RunAsync<T>(string token, Func<ApiRead, Task<T>> action, CancellationToken ct,
        VerifiedEnvironment? scope = null, int bytes = ApiRead.MetadataBudget)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsControl))
            throw new DataverseException("unauthorized", 401);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var read = new ApiRead(http, token, bytes, deadline.Token);
            if (scope is null) return await action(read);
            Validate(scope.Environment);
            if (scope.UserId == Guid.Empty) throw new DataverseException("invalid_scope", 400);
            return await gate.RunAsync(scope, () => action(read), deadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DataverseException("timeout", 504);
        }
        catch (JsonException)
        {
            throw new DataverseException("invalid_response", 502);
        }
    }
}
