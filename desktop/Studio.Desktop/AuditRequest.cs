using System.Text.Json;
using Studio.Dataverse;

namespace Studio.Desktop;

internal sealed record AuditSettings(string[] Hidden, string[] Visible, bool AutoTrace, string Reveal)
{
    internal static readonly AuditSettings Default = new([],[],false,"never");
}
internal sealed record SearchSpec(AuditQuery Query, string? Field, string? Value);
internal static class AuditRequest
{
    private static DesktopError Invalid() => new("Review the audit request and try again.");

    internal static string Validate(JsonElement body)
    {
        var op = body.GetProperty("op").GetString();
        var fields = op switch
        {
            "state" => "",
            "heartbeat" => "",
            "mask" => "",
            "start" => "query",
            "find" => "table text",
            "privacy" => "enabled",
            "settings" => "settings",
            "next" => "searchId",
            "cancel" => "searchId",
            "export" => "searchId",
            "inspect" => "searchId eventId",
            "transaction" => "searchId eventId",
            "traces" => "searchId eventId",
            "lifecycle" => "searchId eventId field",
            "reveal" => "searchId eventId field",
            "revealAll" => "searchId eventId",
            "compare" => "searchId eventId mode from to leftId rightId beforeLeft beforeRight recordedOnly",
            "save" => "searchId name notes eventIds caseId snapshot",
            "preview" => "searchId eventIds format profile",
            "pinComparison" => "searchId changedOnly",
            "reopen" => "caseId",
            "delete" => "caseId",
            "shared" => "",
            "openShared" => "caseId version",
            "share" => "searchId eventIds recipientId annotation snapshot archive",
            "unshare" => "caseId version",
            _ => throw Invalid()
        };
        CheckKeys(body,"op scope " + fields);
        foreach (var key in fields.Split(' ',StringSplitOptions.RemoveEmptyEntries))
        {
            if (key == "changedOnly")
            {
                if (body.TryGetProperty(key,out var filter) && filter.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw Invalid();
                continue;
            }
            if (key is "from" or "to" or "beforeLeft" or "beforeRight" or "leftId" or "rightId" or "archive"
                || key == "caseId" && op == "save") continue;
            if (!body.TryGetProperty(key,out var part)) throw Invalid();
            if (key.EndsWith("Id",StringComparison.Ordinal) &&
                (part.ValueKind != JsonValueKind.String || !part.TryGetGuid(out var id) || id == Guid.Empty)) throw Invalid();
        }
        return op;
    }

    private static void CheckKeys(JsonElement body, string fields)
    {
        var allowed = fields.Split(' ').ToHashSet(StringComparer.Ordinal);
        foreach (var p in body.EnumerateObject())
            if (!allowed.Remove(p.Name) || p.Value.ValueKind == JsonValueKind.Null) throw Invalid();
    }

    internal static bool Logical(string name) => name.Length is > 0 and <= 128 && char.IsAsciiLetter(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static AuditSettings Settings(JsonElement body)
    {
        CheckKeys(body,"hidden visible reveal autoTrace");
        var settings = body.Deserialize<AuditSettings>(JsonSerializerOptions.Web)!;
        if (settings.Reveal is not ("never" or "field" or "session") || settings.Hidden is not { Length: <= 32 }
            || settings.Visible is not { Length: <= 32 } || settings.Hidden.Concat(settings.Visible).Any(rule =>
                rule == null || rule.Split('.') is not [var table,var column] || !Logical(table) || !Logical(column)))
            throw Invalid();
        return settings with { Hidden = Normalize(settings.Hidden), Visible = Normalize(settings.Visible) };
        static string[] Normalize(string[] values) => values.Select(v => v.ToLowerInvariant()).Distinct().ToArray();
    }

    internal static DateTimeOffset Date(JsonElement body, string key)
    {
        var prop = body.GetProperty(key);
        if (!prop.TryGetDateTimeOffset(out var value) || value.Offset != TimeSpan.Zero ||
            !(prop.GetString()!.EndsWith('Z') || prop.GetString()!.EndsWith("+00:00",StringComparison.Ordinal)))
            throw Invalid();
        return value;
    }

    internal static SearchSpec Parse(JsonElement query, Uri origin, int maxDays = 30, int pageSize = 100)
    {
        CheckKeys(query,"url table recordId actorId from to operation field value");
        string? Read(string name) => query.TryGetProperty(name,out var field) ? field.GetString() : null;
        Guid? Id(string name) => query.TryGetProperty(name,out var field) ? field.GetGuid() : null;
        var from = Date(query,"from");
        var to = Date(query,"to");
        var table = Read("table")?.ToLowerInvariant();
        var record = Id("recordId");
        var actor = Id("actorId");
        int? operation = query.TryGetProperty("operation",out var number) ? number.GetInt32() : null;
        if (Read("url") is {} link)
        {
            if (record != null || table != null || link.Length > 2048 || link.Contains('\\') ||
                !Uri.TryCreate(link,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
                uri.Authority != origin.Authority || uri.UserInfo != "" || uri.Fragment != "" ||
                uri.AbsolutePath != "/main.aspx") throw new DesktopError("Use a record URL from this environment.");
            var pairs = System.Web.HttpUtility.ParseQueryString(uri.Query);
            table = pairs["etn"]?.ToLowerInvariant();
            if (pairs["pagetype"] is not (null or "entityrecord") || !Guid.TryParse(pairs["id"],out var id))
                throw Invalid();
            record = id;
        }
        var field = Read("field")?.ToLowerInvariant();
        var value = Read("value");
        var days = Math.Min(maxDays,record != null ? 30 : table != null || actor != null ? 7 : 1);
        if (to <= from || to-from > TimeSpan.FromDays(days))
            throw new DesktopError($"Choose a UTC interval of up to {days} days for this scope.");
        if (table != null && !Logical(table) || table == null && (record != null || field != null) ||
            record == Guid.Empty || actor == Guid.Empty || operation is < 1 or > 4 ||
            field != null && !Logical(field) || value != null && (field == null || value.Length is 0 or > 256))
            throw Invalid();
        return new(new(from,to,table,record,actor,operation,PageSize:pageSize),field,value);
    }
}
