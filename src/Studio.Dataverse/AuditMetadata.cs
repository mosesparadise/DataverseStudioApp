using System.Runtime.CompilerServices;
using System.Text.Json;
using static Studio.Dataverse.WebApiFields;

namespace Studio.Dataverse;

public sealed partial class DataverseClient
{
    // Never allow request data to supply an entity set, primary key or readable-field list.
    // Keep provenance out of the serialized table and release it with the metadata object.
    private static readonly ConditionalWeakTable<AuditTable, VerifiedEnvironment> AuditTableScopes = new();

    public Task<AuditTable> AuditMetadataAsync(VerifiedEnvironment scope, string token, string table, CancellationToken ct) =>
        RunAsync(token, async read =>
        {
            if (!IsLogicalName(table)) throw new DataverseException("invalid_query", 400);
            table = table.ToLowerInvariant();
            const string projection = "$select=LogicalName,EntitySetName,PrimaryIdAttribute,PrimaryNameAttribute,IsAuditEnabled"
                + "&$expand=Attributes($select=LogicalName,AttributeType,IsSecured,IsAuditEnabled,IsValidForRead)";
            var url = new Uri(scope.Environment.ApiOrigin, $"{Api}EntityDefinitions(LogicalName='{table}')?{projection}");
            await CheckAuditCallerAsync(read, scope);
            using var result = await read.GetAsync(url);
            var metadata = result.RootElement;
            var set = Text(metadata, "EntitySetName");
            var id = Text(metadata, "PrimaryIdAttribute");
            var name = Text(metadata, "PrimaryNameAttribute");
            if (Text(metadata, "LogicalName") != table || !IsLogicalName(set) || !IsLogicalName(id)
                || name != null && !IsLogicalName(name) || !metadata.TryGetProperty("Attributes", out var attributes)
                || attributes.ValueKind != JsonValueKind.Array)
                throw new DataverseException("invalid_response", 502);
            if (attributes.GetArrayLength() > 4096) throw new DataverseException("response_limit", 413);

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fields = new List<AuditField>();
            foreach (var attribute in attributes.EnumerateArray())
            {
                var field = Text(attribute, "LogicalName");
                if (!IsLogicalName(field) || !names.Add(field!)) throw new DataverseException("invalid_response", 502);
                var type = Text(attribute, "AttributeType");
                fields.Add(new AuditField(field!, IsLogicalName(type) ? type! : "Unknown",
                    Flag(attribute, "IsSecured") ?? true, Auditing(attribute), Flag(attribute, "IsValidForRead") == true));
            }
            var definition = new AuditTable(table, set!, id!, name, Auditing(metadata), fields.AsReadOnly());
            AuditTableScopes.Add(definition, scope);
            return definition;
        }, ct, scope);

    public Task<IReadOnlyList<AuditRecord>> FindAuditRecordsAsync(VerifiedEnvironment scope, string token,
        AuditTable table, string prefix, CancellationToken ct) =>
        RunAsync<IReadOnlyList<AuditRecord>>(token, async read =>
        {
            ValidateAuditTable(scope, table);
            if (table.PrimaryName is not string name || prefix is not { Length: >= 2 and <= 128 }
                || prefix.Trim().Length < 2 || prefix.Any(char.IsControl)
                || !table.Fields.Any(field => field.Field == name && field.Readable && field.Type == "String"))
                throw new DataverseException("invalid_query", 400);
            var filter = Uri.EscapeDataString($"startswith({name},'{prefix.Replace("'", "''")}')");
            var path = $"{Api}{table.EntitySet}?$select={table.PrimaryId},{name}&$filter={filter}&$orderby={name},{table.PrimaryId}&$top=25";
            await CheckAuditCallerAsync(read, scope);
            using var result = await read.GetAsync(new Uri(scope.Environment.ApiOrigin, path));
            var matches = new List<AuditRecord>();
            foreach (var record in ApiRead.Values(result.RootElement))
            {
                if (matches.Count == 25) throw new DataverseException("response_limit", 413);
                var label = Text(record, name);
                if (Id(record, table.PrimaryId) is not Guid id || label?.Length > 4096)
                    throw new DataverseException("invalid_response", 502);
                matches.Add(new AuditRecord(id, label));
            }
            return matches;
        }, ct, scope, ApiRead.TextBudget);

    public Task<IReadOnlyDictionary<string, AuditValue>> AuditCurrentAsync(VerifiedEnvironment scope, string token,
        AuditTable table, Guid recordId, IReadOnlyCollection<string> fields, CancellationToken ct) =>
        RunAsync<IReadOnlyDictionary<string, AuditValue>>(token, async read =>
        {
            ValidateAuditTable(scope, table);
            if (recordId == Guid.Empty || fields.Count is < 1 or > 100) throw new DataverseException("invalid_query", 400);
            var projection = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in fields)
            {
                var field = table.Fields.FirstOrDefault(f => f.Field == name);
                if (field is not { Readable: true } || field.Type is "Unknown" or "PartyList" or "Virtual" or "File" or "Image")
                    throw new DataverseException("invalid_query", 400);
                projection[name] = field.Type is "Lookup" or "Customer" or "Owner" ? $"_{name}_value" : name;
            }

            var select = string.Join(',', projection.Values.Prepend(table.PrimaryId).Distinct(StringComparer.Ordinal));
            var url = new Uri(scope.Environment.ApiOrigin, $"{Api}{table.EntitySet}({recordId:D})?$select={select}");
            await CheckAuditCallerAsync(read, scope);
            using var result = await read.GetAsync(url, includeFieldAnnotations: true);
            var current = result.RootElement;
            if (Id(current, table.PrimaryId) != recordId) throw new DataverseException("invalid_response", 502);
            var observed = new Dictionary<string, AuditValue>(StringComparer.Ordinal);
            foreach (var (name, key) in projection)
            {
                if (current.TryGetProperty(key, out var value))
                    observed[name] = ParseAuditValue(current, key, value, name != key);
            }
            return observed;
        }, ct, scope, ApiRead.TextBudget);

    private static void ValidateAuditTable(VerifiedEnvironment scope, AuditTable table)
    {
        if (!AuditTableScopes.TryGetValue(table, out var owner) || owner != scope
            || !table.Fields.Any(field => field.Field == table.PrimaryId && field.Readable))
            throw new DataverseException("invalid_query", 400);
    }

    private static bool? Auditing(JsonElement element) =>
        element.TryGetProperty("IsAuditEnabled", out var setting) && setting.ValueKind == JsonValueKind.Object
            ? Flag(setting, "Value") : null;

    private static bool? Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : null;
}
