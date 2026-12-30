using System.Text.Json;
using Studio.Correlation;

namespace Studio.Dataverse;

internal static class WebApiFields
{
    internal const string Identity = "plugintracelogid,organizationid,correlationid";
    internal const string Metadata = Identity + ",requestid,createdon,typename,pluginstepid,messagename,primaryentity,"
        + "mode,operationtype,depth,performanceexecutionstarttime,performanceexecutionduration";
    internal const string Expanded = Metadata + ",performanceconstructorstarttime,performanceconstructorduration";

    private static JsonElement Field(JsonElement row, string field) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(field, out var value) ? value : default;

    internal static string? Text(JsonElement row, string field)
    {
        var value = Field(row, field);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    internal static Guid? Id(JsonElement row, string field) =>
        Guid.TryParse(Text(row, field), out var id) && id != Guid.Empty ? id : null;

    internal static int? Number(JsonElement row, string field)
    {
        var value = Field(row, field);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    }

    internal static void VerifyOrganization(JsonElement row, Guid organization, HashSet<string>? warnings = null)
    {
        if (row.ValueKind != JsonValueKind.Object) throw new DataverseException("invalid_response", 502);
        if (Field(row, "organizationid").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            warnings?.Add("An organization ID was missing. The verified environment was used.");
        else if (Id(row, "organizationid") != organization)
            throw new DataverseException("organization_mismatch", 409);
    }

    internal static TraceRow? ParseRow(JsonElement row, Guid organization, HashSet<string> warnings)
    {
        VerifyOrganization(row, organization, warnings);
        if (Id(row, "plugintracelogid") is not Guid id) return null;
        var depth = Number(row, "depth");
        if (depth is <= 0)
        {
            warnings.Add("Invalid depths are shown as unknown.");
            depth = null;
        }
        var correlation = Id(row, "correlationid");
        var request = Id(row, "requestid");
        if (correlation is null) warnings.Add("Rows without a valid correlation ID are shown separately.");
        if (request is null) warnings.Add("Some rows have no usable request ID.");
        return new TraceRow(id, correlation, request, Text(row, "typename"), Text(row, "messagename"),
            Text(row, "primaryentity"), depth, Number(row, "mode"), Number(row, "operationtype"), Id(row, "pluginstepid"),
            Instant("createdon"), Instant("performanceexecutionstarttime"), Duration("performanceexecutionduration"),
            Instant("performanceconstructorstarttime"), Duration("performanceconstructorduration"));

        DateTimeOffset? Instant(string field)
        {
            var value = Field(row, field);
            if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
            var raw = Text(row, field);
            if (raw is { Length: >= 16 } && (raw.EndsWith('Z') || raw[^6] is '+' or '-')
                && value.TryGetDateTimeOffset(out var instant)) return instant.ToUniversalTime();
            warnings.Add("Some timestamps could not be read.");
            return null;
        }

        int? Duration(string field)
        {
            var value = Number(row, field);
            if (value >= 0) return value;
            if (Field(row, field).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
                warnings.Add("Some durations could not be read.");
            return null;
        }
    }
}
