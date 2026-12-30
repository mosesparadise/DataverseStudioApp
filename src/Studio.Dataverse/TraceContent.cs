using System.Text;
using System.Text.Json;
using Studio.Correlation;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    /// <summary>Pass only authorized snapshot rows. No diagnostic text leaves this method.</summary>
    public Task<IReadOnlyList<TraceRow>> ClassifyAsync(VerifiedEnvironment scope, string token, IReadOnlyList<TraceRow> rows,
        CancellationToken ct) =>
        RunAsync<IReadOnlyList<TraceRow>>(token, async read =>
        {
            var result = rows.ToArray();
            var candidates = Enumerable.Range(0, rows.Count).Where(i => rows[i].HasException == null).Take(200).ToArray();
            if (candidates.Any(i => rows[i].Id == Guid.Empty)
                || candidates.Select(i => rows[i].Id).Distinct().Count() != candidates.Length)
                throw new DataverseException("invalid_query", 400);

            foreach (var group in candidates.Chunk(25))
            {
                var expected = group.ToDictionary(i => rows[i].Id);
                var predicate = "(" + string.Join(" or ", expected.Keys.Select(id => $"plugintracelogid eq {id}")) + ")";
                var collection = Traces(scope);
                Uri? url = new($"{collection}?$select={Identity},exceptiondetails&$filter={Uri.EscapeDataString(predicate)}");
                var seen = new HashSet<string>(StringComparer.Ordinal) { url.OriginalString };
                try
                {
                    while (url != null && seen.Count <= 25)
                    {
                        using var page = await read.GetAsync(url, 25);
                        foreach (var item in ApiRead.Values(page.RootElement))
                        {
                            VerifyOrganization(item, scope.Environment.OrganizationId);
                            if (Id(item, "plugintracelogid") is not Guid id || !expected.Remove(id, out var index)
                                || Id(item, "correlationid") != rows[index].CorrelationId)
                                throw new DataverseException("trace_mismatch", 409);
                            if (item.TryGetProperty("exceptiondetails", out var field)
                                && field.ValueKind is JsonValueKind.String or JsonValueKind.Null)
                                result[index] = rows[index] with { HasException = !string.IsNullOrWhiteSpace(field.GetString()) };
                        }
                        url = ApiRead.Next(page.RootElement, collection, Identity + ",exceptiondetails", seen);
                    }
                }
                catch (DataverseException ex) when (ex.Code == "response_limit")
                {
                    // Rows beyond the scan budget remain unchecked.
                    break;
                }
            }
            return result;
        }, ct, scope, ApiRead.TextBudget);

    /// <summary>Pass an approved snapshot ID. The returned field is private and must be masked by the host.</summary>
    public Task<TraceDetail> DetailAsync(VerifiedEnvironment scope, string token, Guid traceId, Guid? correlationId,
        string field, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (field is not ("messageblock" or "exceptiondetails")) throw new DataverseException("invalid_field", 400);
            if (traceId == Guid.Empty || correlationId == Guid.Empty) throw new DataverseException("invalid_query", 400);
            using var response = await read.GetAsync(new($"{Traces(scope)}({traceId})?$select={Identity},{field}"));
            var row = response.RootElement;
            VerifyOrganization(row, scope.Environment.OrganizationId);
            if (Id(row, "plugintracelogid") != traceId || Id(row, "correlationid") != correlationId)
                throw new DataverseException("trace_mismatch", 409);
            var text = Text(row, field);
            if (string.IsNullOrWhiteSpace(text)) return new TraceDetail("emptyOrRestricted", null);
            const int maxBytes = 128 * 1024;
            if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return new TraceDetail("available", text);
            var bytes = 0;
            var chars = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                bytes += rune.Utf8SequenceLength;
                if (bytes > maxBytes) break;
                chars += rune.Utf16SequenceLength;
            }
            return new TraceDetail("clipped", text[..chars]);
        }, ct, scope, ApiRead.TextBudget);
}
