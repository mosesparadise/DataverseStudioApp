using Microsoft.Identity.Client;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed class StudioError(int status, string code, string message, int? retry = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public int? Retry { get; } = retry;
    public static StudioError Changed() => new(409, "stale_scope",
        "This workspace or sign-in has changed. Refresh Studio and try again.");
    public static StudioError Invalid() => new(400, "invalid_request", "Check the request and try again.");
    public static StudioError SignIn() => new(401, "sign_in", "Sign in to Studio to continue.");
    public static StudioError Reconnect() => new(401, "reconnect",
        "Reconnect with the selected customer account. Check delegated Dynamics CRM approval in that directory.");

    public static StudioError Map(Exception exception) => exception switch
    {
        StudioError error => error,
        BadHttpRequestException or System.Text.Json.JsonException => Invalid(),
        MsalException => Reconnect(),
        OperationCanceledException => new(504, "timeout", "The request timed out. Try a smaller query."),
        DataverseException ex => new(ex.StatusCode, ex.Code, ex.Code switch
        {
            "invalid_query" => $"Check the filters and identifiers. Choose a time range of up to {DataverseClient.MaxSearchDays} days.",
            "invalid_field" => "Select a trace message or exception to view.",
            "unauthorized" => "Reconnect with your customer account to continue.",
            "forbidden" => "Check environment membership and read access to Plug-in Trace Log.",
            "not_found" => "The requested record is no longer available.",
            "organization_mismatch" or "user_mismatch" or "trace_mismatch" => "Verification changed. Reopen the environment.",
            "throttled" => "Dataverse is limiting requests. Wait before trying again.",
            "response_limit" => "The response exceeded the safety limit. Narrow the search.",
            "timeout" => "Dataverse timed out. Retry with a shorter time range.",
            _ => "A Dataverse response could not be verified. Retry or check environment access."
        }, ex.RetryAfterSeconds),
        _ => new(500, "studio_error", "Studio could not complete the operation. Retry or check local configuration.")
    };
}
