using System.Text.Json;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    // App-only tokens cannot use a human's discovery list. Resolve and cross-check the
    // organization and effective user first so the caller can apply policy before any trace read.
    public Task<VerifiedEnvironment> IdentifyApplicationAsync(Guid tenantId, Uri origin, string token, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (tenantId == Guid.Empty) throw new DataverseException("invalid_scope", 400);
            var resource = DataverseTransport.ValidateOrigin(origin.OriginalString);
            var api = DataverseTransport.ApplicationApiOrigin(resource);
            const string details = "RetrieveCurrentOrganization(AccessType=@p1)?@p1=Microsoft.Dynamics.CRM.EndpointAccessType'Default'";
            using var result = await read.GetAsync(new Uri(api, Api + details));
            var root = result.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Detail", out var detail)
                || Id(detail, "TenantId") != tenantId || Id(detail, "OrganizationId") is not Guid organization
                || Text(detail, "EnvironmentId") is not { Length: > 0 and <= 128 } environment
                || !environment.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
                || (Text(detail, "State") != "Enabled" && Number(detail, "State") != 0)
                || !string.Equals(Text(detail, "UrlName"), resource.Host.Split('.')[0], StringComparison.OrdinalIgnoreCase)
                || !MatchEndpoints(detail, resource, api))
                throw new DataverseException("organization_mismatch", 409);

            var name = Text(detail, "FriendlyName");
            var target = new DataverseEnvironment(tenantId, organization, environment,
                string.IsNullOrWhiteSpace(name) ? resource.Host : name, resource, api);
            return new VerifiedEnvironment(target, await WhoAmIAsync(read, target), "unknown");
        }, ct);

    // Endpoints are evidence only. Never follow a URL supplied by an organization response.
    private static bool MatchEndpoints(JsonElement detail, Uri resource, Uri api)
    {
        if (!detail.TryGetProperty("Endpoints", out var endpoints) || endpoints.ValueKind != JsonValueKind.Object
            || !endpoints.TryGetProperty("Keys", out var keys) || keys.ValueKind != JsonValueKind.Array
            || !endpoints.TryGetProperty("Values", out var values) || values.ValueKind != JsonValueKind.Array
            || keys.GetArrayLength() != values.GetArrayLength() || keys.GetArrayLength() is < 2 or > 3)
            return false;

        var seen = new HashSet<string>();
        var webOrigin = resource.GetLeftPart(UriPartial.Authority);
        var apiOrigin = api.GetLeftPart(UriPartial.Authority);
        for (var i = 0; i < keys.GetArrayLength(); i++)
        {
            if (keys[i].ValueKind != JsonValueKind.String || values[i].ValueKind != JsonValueKind.String) return false;
            var key = keys[i].GetString()!;
            var value = values[i].GetString()!;
            if (!seen.Add(key)) return false;
            switch (key)
            {
                case "WebApplication":
                    if (!value.Equals(webOrigin, StringComparison.OrdinalIgnoreCase)
                        && !value.Equals(webOrigin + "/", StringComparison.OrdinalIgnoreCase))
                        return false;
                    break;
                case "OrganizationService":
                case "OrganizationDataService":
                    var path = key == "OrganizationService" ? "/XRMServices/2011/Organization.svc"
                        : "/XRMServices/2011/OrganizationData.svc";
                    if (!value.Equals(webOrigin + path, StringComparison.OrdinalIgnoreCase)
                        && !value.Equals(apiOrigin + path, StringComparison.OrdinalIgnoreCase))
                        return false;
                    break;
                default:
                    return false;
            }
        }
        return seen.Contains("WebApplication") && seen.Contains("OrganizationService");
    }

    // Prove administrative authority exclusively on the caller's delegated channel.
    public Task<bool> IsAdministratorAsync(VerifiedEnvironment scope, string token, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (await WhoAmIAsync(read, scope.Environment) != scope.UserId)
                throw new DataverseException("user_mismatch", 409);

            // Match the built-in System Administrator role template across business units,
            // never a display name or a role ID copied from a different environment.
            const string role = """
                <link-entity name='role' from='roleid' to='roleid'>
                  <filter><condition attribute='roletemplateid' operator='eq' value='627090ff-40a3-4053-8790-584edc5be201'/></filter>
                </link-entity>
                """;
            return await MatchesAsync($"<link-entity name='systemuserroles' from='systemuserid' to='systemuserid' intersect='true'>{role}</link-entity>")
                || await MatchesAsync($"""
                    <link-entity name='teammembership' from='systemuserid' to='systemuserid' intersect='true'>
                      <link-entity name='teamroles' from='teamid' to='teamid' intersect='true'>{role}</link-entity>
                    </link-entity>
                    """);

            async Task<bool> MatchesAsync(string relationship)
            {
                var query = $"""
                    <fetch top='1'><entity name='systemuser'>
                      <attribute name='systemuserid'/>
                      <filter>
                        <condition attribute='systemuserid' operator='eq' value='{scope.UserId:D}'/>
                        <condition attribute='isdisabled' operator='eq' value='0'/>
                        <condition attribute='applicationid' operator='null'/>
                      </filter>
                      {relationship}
                    </entity></fetch>
                    """;
                var url = new Uri(scope.Environment.ApiOrigin, Api + "systemusers?fetchXml=" + Uri.EscapeDataString(query));
                using var data = await read.GetAsync(url);
                var rows = ApiRead.Values(data.RootElement);
                if (!rows.MoveNext()) return false;
                if (Id(rows.Current, "systemuserid") != scope.UserId || rows.MoveNext())
                    throw new DataverseException("user_mismatch", 409);
                return true;
            }
        }, ct, scope);
}
