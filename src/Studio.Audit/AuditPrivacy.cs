using System.Globalization;
using Studio.Dataverse;

namespace Studio.Audit;

/// <summary>Apply before search, grouping, comparison or serialization. Never use display labels as evidence.</summary>
public static class AuditPrivacy
{
    private static readonly string[] Personal =
        ["email", "phone", "mobile", "fax", "address", "name", "birth", "passport", "nationalid", "ssn",
         "bank", "accountnumber", "cardnumber", "password", "secret", "token", "description", "notes", "taxid"];

    public static bool Readable(AuditTable? table, string field) =>
        table?.Fields.FirstOrDefault(x => x.Field == field) is { Readable: true, Secured: false };

    public static bool Permitted(AuditTable? table, string field, AuditValue? value, bool reviewed)
    {
        if (!Readable(table,field) || value == null || value.Truncated ||
            Personal.Any(word => field.Contains(word,StringComparison.OrdinalIgnoreCase))) return false;
        var type = table!.Fields.First(f => f.Field == field).Type;
        return type switch
        {
            "Integer" or "BigInt" or "Decimal" or "Double" or "Money" or "State" or "Status" or "Picklist"
                => value.Kind == "null" || value.Kind == "number" &&
                   decimal.TryParse(value.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out _),
            "Boolean" => value.Kind == "null" || value.Kind == "boolean" && bool.TryParse(value.Value,out _),
            "String" when reviewed => value.Kind == "null" || value.Kind == "string" &&
                value.Value is { Length: <= 256 } text && !text.Contains('@') && !text.Any(char.IsControl) &&
                !text.Contains("://") && text.Count(char.IsDigit) < 7,
            "DateTime" when reviewed => value.Kind == "null" || value.Kind == "string" &&
                DateTimeOffset.TryParse(value.Value,CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
            _ => false
        };
    }

    public static AuditValue? Filter(AuditTable? table, string field, AuditValue? value,
        bool hidden, bool reviewed, bool reveal = false)
    {
        if (value == null) return null;
        if (hidden || !Readable(table,field) || value.Kind == "masked") return new("masked",null);
        if (value.Truncated || value.Kind == "unknown") return new(value.Kind,null,Truncated:value.Truncated);
        if (!reveal && !Permitted(table,field,value,reviewed)) return new("masked",null);
        return value with { Label = null };
    }
}
