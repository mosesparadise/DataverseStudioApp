using System.Text.Json;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    private const string DynamicsType = "#Microsoft.Dynamics.CRM.";

    /// <summary>
    /// Bind directly to one authorized audit ID. Record and attribute history collections
    /// do not reliably include AuditRecord in the Web API, so joining by position is unsafe.
    /// </summary>
    public Task<AuditDetail> AuditDetailAsync(VerifiedEnvironment scope, string token, AuditEvent row, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (row.AuditId == Guid.Empty) throw new DataverseException("invalid_query", 400);
            await CheckAuditCallerAsync(read, scope);
            // The table setting is established by the authorized summary. There are no
            // record fields to retrieve, even when Dataverse omits the detail resource.
            if (row.IsTableAuditChange) return new AuditDetail(row.OperationLabel, []);
            var url = new Uri(scope.Environment.ApiOrigin, $"{Api}audits({row.AuditId:D})/Microsoft.Dynamics.CRM.RetrieveAuditDetails");
            using var result = await read.GetAsync(url, includeFieldAnnotations: true);
            if (!result.RootElement.TryGetProperty("AuditDetail", out var detail) || detail.ValueKind != JsonValueKind.Object)
                throw new DataverseException("invalid_response", 502);
            if (detail.TryGetProperty("AuditRecord", out var audit) && audit.ValueKind != JsonValueKind.Null)
            {
                VerifyOrganization(audit, scope.Environment.OrganizationId);
                if (Id(audit, "auditid") != row.AuditId) throw new DataverseException("invalid_response", 502);
            }
            return Text(detail, "@odata.type") switch
            {
                DynamicsType + "AttributeAuditDetail" => ParseAuditChanges(detail, row.Table),
                DynamicsType + "RelationshipAuditDetail" => ParseAuditLinks(detail),
                DynamicsType + "ShareAuditDetail" => new AuditDetail("ShareAuditDetail", []),
                DynamicsType + "RolePrivilegeAuditDetail" => new AuditDetail("RolePrivilegeAuditDetail", []),
                DynamicsType + "UserAccessAuditDetail" => new AuditDetail("UserAccessAuditDetail", []),
                _ => new AuditDetail("Unknown", []) { Partial = true }
            };
        }, ct, scope, ApiRead.TextBudget);

    private static AuditDetail ParseAuditLinks(JsonElement detail)
    {
        var relationship = Text(detail, "RelationshipName");
        var links = new List<AuditLink>();
        if (!IsLogicalName(relationship) || !detail.TryGetProperty("TargetRecords", out var records)
            || records.ValueKind != JsonValueKind.Array)
            return new AuditDetail("RelationshipAuditDetail", []) { Partial = true };

        if (records.GetArrayLength() > 500) throw new DataverseException("response_limit", 413);
        foreach (var record in records.EnumerateArray())
        {
            // A primary key name differing from the conventional <table>id requires
            // independent metadata. Never use the first GUID found on the record.
            var type = Text(record, "@odata.type");
            if (type?.StartsWith(DynamicsType, StringComparison.Ordinal) != true) continue;
            var table = type[DynamicsType.Length..].ToLowerInvariant();
            if (IsLogicalName(table) && Id(record, table + "id") is Guid id)
                links.Add(new AuditLink(relationship!, table, id));
        }
        return new AuditDetail("RelationshipAuditDetail", [])
        {
            Links = links, Partial = links.Count != records.GetArrayLength() || links.Count == 0
        };
    }

    private static AuditDetail ParseAuditChanges(JsonElement detail, string? table)
    {
        var before = ReadSide("OldValue");
        var after = ReadSide("NewValue");
        var partial = detail.TryGetProperty("DeletedAttributes", out var deleted) && Number(deleted, "Count") is > 0;
        if (detail.TryGetProperty("InvalidNewValueAttributes", out var invalid) && invalid.ValueKind != JsonValueKind.Null)
        {
            if (invalid.ValueKind != JsonValueKind.Array) throw new DataverseException("invalid_response", 502);
            foreach (var field in invalid.EnumerateArray())
            {
                partial = true;
                if (field.ValueKind != JsonValueKind.String || !IsLogicalName(field.GetString()))
                    throw new DataverseException("invalid_response", 502);
                after[field.GetString()!.ToLowerInvariant()] = new AuditValue("unknown", null);
                if (after.Count > 1024) throw new DataverseException("response_limit", 413);
            }
        }
        var changes = before.Keys.Union(after.Keys)
            .Select(field => new AuditChange(field, before.GetValueOrDefault(field), after.GetValueOrDefault(field)))
            .ToArray();
        return new AuditDetail("AttributeAuditDetail", changes)
        {
            Partial = partial || changes.Length == 0 || changes.Any(change =>
                Incomplete(change.OldValue) || Incomplete(change.NewValue))
        };

        static bool Incomplete(AuditValue? value) => value is { Truncated: true } or { Kind: "unknown" };

        Dictionary<string, AuditValue> ReadSide(string name)
        {
            var fields = new Dictionary<string, AuditValue>(StringComparer.Ordinal);
            if (!detail.TryGetProperty(name, out var data) || data.ValueKind == JsonValueKind.Null) return fields;
            if (data.ValueKind != JsonValueKind.Object || table != null && Text(data, "@odata.type") is string type
                && !string.Equals(type, DynamicsType + table, StringComparison.OrdinalIgnoreCase))
                throw new DataverseException("invalid_response", 502);
            foreach (var property in data.EnumerateObject())
            {
                var key = property.Name;
                if (key.Contains('@')) continue;
                if (fields.Count >= 1024) throw new DataverseException("response_limit", 413);
                var lookup = key.StartsWith('_') && key.EndsWith("_value", StringComparison.Ordinal) && key.Length > 7;
                var logical = lookup ? key[1..^6] : key;
                if (!IsLogicalName(logical) || !fields.TryAdd(logical.ToLowerInvariant(), ParseAuditValue(data, key, property.Value, lookup)))
                    throw new DataverseException("invalid_response", 502);
            }
            return fields;
        }
    }

    private static AuditValue ParseAuditValue(JsonElement data, string key, JsonElement value, bool lookup)
    {
        if (value.ValueKind == JsonValueKind.Null) return new AuditValue("null", null);
        var label = Text(data, key + "@OData.Community.Display.V1.FormattedValue");
        if (label?.Length > 8192) label = null;
        if (lookup)
        {
            var target = Text(data, key + "@Microsoft.Dynamics.CRM.lookuplogicalname");
            return Id(data, key) is Guid id
                ? new AuditValue("lookup", id.ToString("D"), label, IsLogicalName(target) ? target!.ToLowerInvariant() : null)
                : new AuditValue("unknown", null);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!;
            if (text.Length > 65_536) return new AuditValue("unknown", null, Truncated: true);
            return new AuditValue("string", text, label, Truncated: text.EndsWith('…'));
        }
        return value.ValueKind switch
        {
            JsonValueKind.Number => new AuditValue("number", value.GetRawText(), label),
            JsonValueKind.True or JsonValueKind.False => new AuditValue("boolean", value.GetRawText(), label),
            _ => new AuditValue("unknown", null)
        };
    }
}
