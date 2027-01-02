using System.Net.Http.Headers;
using System.Text.Json;

namespace Studio.Dataverse;

/// <summary>One bounded request chain. No credentials or HTTP headers are shared across chains.</summary>
internal sealed class ApiRead(HttpClient http, string token, int byteLimit, CancellationToken ct)
{
    internal const int MetadataBudget = 8 * 1024 * 1024;
    internal const int TextBudget = 2 * 1024 * 1024;
    private int remaining = byteLimit;

    public async Task<JsonDocument> GetAsync(Uri uri, int? pageSize = null, bool includeFieldAnnotations = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.Add("OData-MaxVersion", "4.0");
                request.Headers.Add("OData-Version", "4.0");
                if (pageSize != null) request.Headers.Add("Prefer", $"odata.maxpagesize={pageSize}");
                if (includeFieldAnnotations)
                    request.Headers.Add("Prefer", "odata.include-annotations=\"OData.Community.Display.V1.FormattedValue,Microsoft.Dynamics.CRM.lookuplogicalname\"");

                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.RequestMessage?.RequestUri is Uri final && final != uri)
                    throw new DataverseException("invalid_response", 502);
                if (response.IsSuccessStatusCode) return await ParseAsync(response.Content);
                if ((int)response.StatusCode is not (500 or 502 or 503 or 504) || attempt >= 2)
                    throw Failure(response);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                if (attempt >= 2) throw new DataverseException("unavailable", 503);
            }

            await Task.Delay((150 << attempt) + Random.Shared.Next(100), ct);
        }
    }

    private async Task<JsonDocument> ParseAsync(HttpContent content)
    {
        if (content.Headers.ContentLength > remaining) throw new DataverseException("response_limit", 413);
        await using var source = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int count;
        while ((count = await source.ReadAsync(chunk, ct)) > 0)
        {
            if ((remaining -= count) < 0) throw new DataverseException("response_limit", 413);
            buffer.Write(chunk, 0, count);
        }

        var json = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), new JsonDocumentOptions
        {
            MaxDepth = 32,
            AllowDuplicateProperties = false
        });
        if (json.RootElement.ValueKind == JsonValueKind.Object) return json;
        json.Dispose();
        throw new DataverseException("invalid_response", 502);
    }

    private static DataverseException Failure(HttpResponseMessage response)
    {
        if ((int)response.StatusCode == 429)
        {
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(5);
            return new DataverseException("throttled", 429, (int)Math.Clamp(Math.Ceiling(delay.TotalSeconds), 1, int.MaxValue));
        }

        return (int)response.StatusCode switch
        {
            400 => new("invalid_query", 400),
            401 => new("unauthorized", 401),
            403 => new("forbidden", 403),
            404 => new("not_found", 404),
            >= 500 => new("unavailable", 503),
            _ => new("invalid_response", 502)
        };
    }

    public static JsonElement.ArrayEnumerator Values(JsonElement page)
    {
        if (!page.TryGetProperty("value", out var records) || records.ValueKind != JsonValueKind.Array)
            throw new DataverseException("invalid_response", 502);
        return records.EnumerateArray();
    }

    public static Uri? Next(JsonElement page, Uri collection, string projection, HashSet<string> seen)
    {
        if (!page.TryGetProperty("@odata.nextLink", out var link) || link.ValueKind == JsonValueKind.Null)
            return null;

        // Verify the raw origin and resource prefix, then pass the *original* link to HttpClient.
        var raw = link.ValueKind == JsonValueKind.String ? link.GetString() : null;
        if (raw is not { Length: > 0 and <= 32768 } || raw.Any(char.IsControl) || raw.Contains('#')
            || !raw.StartsWith(collection.AbsoluteUri + "?", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(raw, UriKind.Absolute, out var next)
            || next.AbsolutePath != collection.AbsolutePath || next.Query.Length < 2 || !seen.Add(raw))
            throw new DataverseException("invalid_continuation", 502);

        // A continuation cannot add a navigation expansion or widen the authorized field set.
        // Inspect only the query option names and projection. Leave all other values opaque.
        foreach (var term in next.Query[1..].Split('&'))
        {
            var pair = term.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            if (pair.Length != 2 || key is not ("$select" or "$filter" or "$orderby" or "$skiptoken")
                || (key == "$select" && !Uri.UnescapeDataString(pair[1]).Split(',').ToHashSet(StringComparer.Ordinal)
                    .SetEquals(projection.Split(','))))
                throw new DataverseException("invalid_continuation", 502);
        }
        return next;
    }
}
