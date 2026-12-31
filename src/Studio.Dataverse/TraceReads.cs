using Studio.Correlation;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    /// <summary>Maximum elapsed UTC days in a trace search, including a full leap year.</summary>
    public const int MaxSearchDays = 366;
    private const int RowLimit = 1000;

    public Task<TracePage> SearchAsync(VerifiedEnvironment scope, string token, TraceQuery query, CancellationToken ct) =>
        RunAsync(token, read => ReadRowsAsync(read, scope, BuildFilter(query), query.RequestId, null, null), ct, scope);

    public Task<TracePage> OpenAsync(VerifiedEnvironment scope, string token, Guid? correlationId, Guid? traceId, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if ((correlationId is null && traceId is null) || correlationId == Guid.Empty || traceId == Guid.Empty)
                throw new DataverseException("invalid_query", 400);
            var warnings = new HashSet<string>();
            TraceRow? anchor = null;
            if (traceId is Guid id)
            {
                anchor = await GetTraceAsync(read, scope, id, Expanded, warnings);
                if (correlationId.HasValue && anchor.CorrelationId != correlationId)
                    throw new DataverseException("trace_mismatch", 409);
                if (anchor.CorrelationId is null) return new TracePage([anchor], false, [.. warnings]);
                correlationId = anchor.CorrelationId;
            }
            return await ReadRowsAsync(read, scope, $"correlationid eq {correlationId}", null, correlationId, anchor, warnings);
        }, ct, scope);

    private static Uri Traces(VerifiedEnvironment scope) => new(scope.Environment.ApiOrigin, Api + "plugintracelogs");

    private static async Task<TraceRow> GetTraceAsync(ApiRead read, VerifiedEnvironment scope, Guid id,
        string projection, HashSet<string> warnings)
    {
        using var single = await read.GetAsync(new($"{Traces(scope)}({id})?$select={projection}"));
        var row = ParseRow(single.RootElement, scope.Environment.OrganizationId, warnings);
        if (row == null || row.Id != id) throw new DataverseException("trace_mismatch", 409);
        return row;
    }

    private static async Task<TracePage> ReadRowsAsync(ApiRead read, VerifiedEnvironment scope, string filter,
        Guid? request, Guid? correlation, TraceRow? anchor, HashSet<string>? warnings = null)
    {
        var collection = Traces(scope);
        var projection = correlation.HasValue ? Expanded : Metadata;
        var order = correlation.HasValue ? "asc" : "desc";
        var pageSize = correlation.HasValue ? 250 : 100;
        Uri? uri = new($"{collection}?$select={projection}&$filter={Uri.EscapeDataString(filter)}"
            + $"&$orderby=createdon%20{order},plugintracelogid%20asc");
        var seen = new HashSet<string>(StringComparer.Ordinal) { uri.OriginalString };
        var found = new Dictionary<Guid, TraceRow>();
        var contested = new Dictionary<Guid, TraceRow>();
        if (anchor != null) found.Add(anchor.Id, anchor);
        warnings ??= [];
        var dropped = 0;
        var limited = false;
        while (uri != null)
        {
            if (seen.Count > 10 || found.Count >= RowLimit)
            {
                limited = true;
                break;
            }
            try
            {
                using var page = await read.GetAsync(uri, pageSize);
                foreach (var item in ApiRead.Values(page.RootElement))
                {
                    var row = ParseRow(item, scope.Environment.OrganizationId, warnings);
                    if (row is null) { dropped++; continue; }
                    if ((request.HasValue && row.RequestId != request) || (correlation.HasValue && row.CorrelationId != correlation))
                        throw new DataverseException("trace_mismatch", 409);
                    if (found.TryGetValue(row.Id, out var prior))
                    {
                        if (prior != row) contested.TryAdd(row.Id, row);
                    }
                    else if (found.Count >= RowLimit) limited = true;
                    else found.Add(row.Id, row);
                }
                uri = ApiRead.Next(page.RootElement, collection, projection, seen);
            }
            catch (DataverseException ex) when (ex.Code == "response_limit" && found.Count > 0)
            {
                limited = true;
                break;
            }
        }

        // A duplicate with different metadata has no trusted value until observed again.
        foreach (var (id, alternate) in contested)
        {
            TraceRow? confirmed = null;
            try { confirmed = await GetTraceAsync(read, scope, id, projection, warnings); }
            catch (DataverseException ex) when (ex.StatusCode == 404) { }
            if (confirmed != null && (confirmed == found[id] || confirmed == alternate))
                found[id] = confirmed;
            else
            {
                if (id == anchor?.Id) throw new DataverseException("trace_mismatch", 409);
                found.Remove(id);
                warnings.Add("Rows with unresolved conflicting metadata were omitted.");
            }
        }
        if (limited) warnings.Add("The automatic read limit was reached. Results are partial.");
        if (dropped > 0) warnings.Add($"Skipped {dropped} rows without a valid trace ID.");
        return new TracePage([.. found.Values], limited, [.. warnings]);
    }

    private static string BuildFilter(TraceQuery query)
    {
        if (query.RequestId is Guid id)
        {
            if (id == Guid.Empty || query != new TraceQuery(RequestId: id))
                throw new DataverseException("invalid_query", 400);
            return $"requestid eq {id}";
        }
        if (query.From is not DateTimeOffset from || query.To is not DateTimeOffset to
            || from >= to || to - from > TimeSpan.FromDays(MaxSearchDays) || query.Mode is not (null or 0 or 1)
            || query.StepId == Guid.Empty || query.MinDurationMs < 0 || query.MinDepth <= 0 || query.MaxDepth <= 0
            || query.MinDepth > query.MaxDepth)
            throw new DataverseException("invalid_query", 400);

        var terms = new List<string> {
            $"createdon ge {from.UtcDateTime:O}", $"createdon lt {to.UtcDateTime:O}"
        };
        Exact("typename", query.TypeName, 1024);
        Exact("messagename", query.Message, 256);
        Exact("primaryentity", query.Entity, 256);
        if (query.StepId is Guid step) terms.Add($"pluginstepid eq {step}");
        if (query.Mode is int mode) terms.Add($"mode eq {mode}");
        if (query.MinDepth is int min) terms.Add($"depth ge {min}");
        if (query.MaxDepth is int max) terms.Add($"depth le {max}");
        if (query.MinDurationMs is int duration) terms.Add($"performanceexecutionduration ge {duration}");
        return string.Join(" and ", terms);

        void Exact(string field, string? value, int maxLength)
        {
            if (value == null) return;
            if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl))
                throw new DataverseException("invalid_query", 400);
            terms.Add($"{field} eq '{value.Replace("'", "''")}'");
        }
    }
}
