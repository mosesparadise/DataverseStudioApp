using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

internal sealed partial class DesktopSession
{
    internal Func<nint,string,CancellationToken,Task<string?>> AuditSave { get; init; } = AuditPrompt.SaveAsync;
    internal Func<nint,string,CancellationToken,Task<bool>> AuditConfirm { get; init; } = AuditPrompt.ConfirmAsync;

    private async Task<object> AuditAsync(DesktopWorkspace tab, JsonElement body)
    {
        tab.CheckScope(tab.Scope);
        var cancellation = tab.Cancellation;
        var op = AuditRequest.Validate(body);
        var audit = tab.Audit ??= new(tab, reader, http, Owner, AuditDirectory)
            { SaveAs = AuditSave, Confirm = AuditConfirm };
        if (op is "privacy" or "mask" or "state" or "start" or "cancel" or "settings")
            audit.Interrupt(op == "cancel" ? body.GetProperty("searchId").GetGuid() : null);
        await audit.Serial.WaitAsync(cancellation);
        try
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            lock (gate)
            {
                cancellation.ThrowIfCancellationRequested();
                tab.CheckScope(tab.Scope);
                audit.Running = lifetime;
            }
            var result = await audit.ExecuteAsync(op,body,lifetime.Token);
            lock (gate)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                tab.CheckScope(tab.Scope);
                if (active != tab) throw new DesktopError(Unavailable);
                return result;
            }
        }
        catch (DataverseException ex) when (ex.StatusCode == 401 || ex.Code is "organization_mismatch" or "user_mismatch")
        {
            lock (gate)
            {
                if (!disposed && active == tab) { EndCurrent(); Changed?.Invoke(); }
            }
            throw new DesktopError("Access changed. Reconnect to the environment.");
        }
        catch (DataverseException ex)
        {
            throw new DesktopError(ex.StatusCode switch
            {
                403 => "Audit access denied for this operation. Other authorized tools remain available.",
                404 => "The requested audit evidence is unavailable.",
                429 => $"Dataverse throttled the search. Retry in {ex.RetryAfterSeconds ?? 30} seconds.",
                _ => "Dataverse could not complete the audit read. Check the scope and try again."
            });
        }
        finally
        {
            lock (gate) audit.Running = null;
            audit.Serial.Release();
        }
    }
}
