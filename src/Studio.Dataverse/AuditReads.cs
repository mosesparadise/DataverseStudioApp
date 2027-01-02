using System.Globalization;
using System.Text.Json;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    private const string AuditFields =
        "auditid,createdon,objecttypecode,_objectid_value,_userid_value,_callinguserid_value,operation,action,transactionid";
    private const string AuditOrder = "createdon desc,auditid desc";

    /// <summary>One bounded half-open UTC window, newest first. Never fetch field values in a summary query.</summary>
    public Task<AuditPage> AuditPageAsync(VerifiedEnvironment scope, string token, AuditQuery query,
        AuditCursor? cursor, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            var filter = AuditFilter(query);
            if (cursor != null && (cursor.Query != query || cursor.Scope != scope))
                throw new DataverseException("invalid_continuation", 400);

            var environment = scope.Environment;
            var collection = new Uri(environment.ApiOrigin, Api + "audits");
            var first = new Uri($"{collection}?$select={AuditFields}&$filter={Uri.EscapeDataString(filter)}&$orderby={Uri.EscapeDataString(AuditOrder)}");
            await CheckAuditCallerAsync(read, scope);
            using var result = await read.GetAsync(cursor?.Next ?? first, query.PageSize);
            var rows = new List<AuditEvent>();
            foreach (var data in ApiRead.Values(result.RootElement))
            {
                if (rows.Count == query.PageSize) throw new DataverseException("response_limit", 413);
                var row = ParseAuditEvent(data, environment.OrganizationId);
                if (row.CreatedOn < query.From || row.CreatedOn >= query.To
                    || query.Table != null && !string.Equals(query.Table, row.Table, StringComparison.OrdinalIgnoreCase)
                    || query.RecordId != null && query.RecordId != row.RecordId
                    || query.ActorId != null && query.ActorId != row.ActorId
                    || query.Operation != null && query.Operation != row.Operation
                    || query.TransactionId != null && query.TransactionId != row.TransactionId)
                    throw new DataverseException("invalid_response", 502);
                rows.Add(row);
            }

            var seen = cursor is null ? new HashSet<string>(StringComparer.Ordinal) : new(cursor.Seen, StringComparer.Ordinal);
            var next = ApiRead.Next(result.RootElement, collection, AuditFields, seen);
            if (next is null) return new AuditPage(rows, null);
            if (seen.Count > 1000 || seen.Sum(url => url.Length) > 2_000_000)
                throw new DataverseException("response_limit", 413);
            CheckAuditContinuation(next, filter);
            return new AuditPage(rows, new AuditCursor(scope, query, next, seen));
        }, ct, scope, ApiRead.TextBudget);

    public Task<AuditEvent> AuditByIdAsync(VerifiedEnvironment scope, string token, Guid auditId, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (auditId == Guid.Empty) throw new DataverseException("invalid_query", 400);
            await CheckAuditCallerAsync(read, scope);
            var url = new Uri(scope.Environment.ApiOrigin, $"{Api}audits({auditId:D})?$select={AuditFields}");
            using var result = await read.GetAsync(url);
            var row = ParseAuditEvent(result.RootElement, scope.Environment.OrganizationId);
            return row.AuditId == auditId ? row : throw new DataverseException("invalid_response", 502);
        }, ct, scope, ApiRead.TextBudget);

    private static async Task CheckAuditCallerAsync(ApiRead read, VerifiedEnvironment scope)
    {
        if (await WhoAmIAsync(read, scope.Environment) != scope.UserId)
            throw new DataverseException("user_mismatch", 409);
    }

    private static bool IsLogicalName(string? value) =>
        value is { Length: > 0 and <= 128 } && char.IsAsciiLetter(value[0])
            && value.All(c => c == '_' || char.IsAsciiLetterOrDigit(c));

    private static string AuditFilter(AuditQuery query)
    {
        if (query.From >= query.To || query.To - query.From > TimeSpan.FromDays(31)
            || query.Table != null && !IsLogicalName(query.Table)
            || query.RecordId != null && query.Table is null
            || query.RecordId == Guid.Empty || query.ActorId == Guid.Empty || query.TransactionId == Guid.Empty
            || query.Operation is < 1 or > 4 || query.PageSize is < 1 or > 250)
            throw new DataverseException("invalid_query", 400);

        var conditions = new List<string> { $"createdon ge {Utc(query.From)}", $"createdon lt {Utc(query.To)}" };
        if (query.Table != null) conditions.Add($"objecttypecode eq '{query.Table.ToLowerInvariant()}'");
        if (query.RecordId != null) conditions.Add($"_objectid_value eq {query.RecordId:D}");
        if (query.ActorId != null) conditions.Add($"_userid_value eq {query.ActorId:D}");
        if (query.Operation != null) conditions.Add($"operation eq {query.Operation}");
        if (query.TransactionId != null) conditions.Add($"transactionid eq {query.TransactionId:D}");
        return string.Join(" and ", conditions);

        static string Utc(DateTimeOffset time) =>
            time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
    }

    private static void CheckAuditContinuation(Uri next, string filter)
    {
        // ApiRead.Next validates origin, path, projection and allowed keys. Also require the
        // original constraints and exactly one paging cookie. Never rebuild the returned URL.
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var term in next.Query[1..].Split('&'))
        {
            var pair = term.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            if (!keys.Add(key) || pair[1].Length == 0
                || key == "$filter" && Decode(pair[1]) != filter
                || key == "$orderby" && Decode(pair[1]) != AuditOrder)
                throw new DataverseException("invalid_continuation", 502);
        }
        if (!keys.SetEquals(["$filter", "$orderby", "$select", "$skiptoken"]))
            throw new DataverseException("invalid_continuation", 502);

        static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
    }

    private static AuditEvent ParseAuditEvent(JsonElement data, Guid organization)
    {
        VerifyOrganization(data, organization);
        var table = Text(data, "objecttypecode");
        if (Id(data, "auditid") is not Guid auditId || table != null && !IsLogicalName(table)
            || Text(data, "createdon") is not { Length: >= 16 } raw || !(raw.EndsWith('Z') || raw[^6] is '+' or '-')
            || !data.GetProperty("createdon").TryGetDateTimeOffset(out var instant)
            || Number(data, "operation") is not int operation || Number(data, "action") is not int action)
            throw new DataverseException("invalid_response", 502);
        return new AuditEvent(auditId, instant.ToUniversalTime(), table?.ToLowerInvariant(), Id(data, "_objectid_value"),
            Id(data, "_userid_value"), Id(data, "_callinguserid_value"), operation, action, Id(data, "transactionid"));
    }
}
