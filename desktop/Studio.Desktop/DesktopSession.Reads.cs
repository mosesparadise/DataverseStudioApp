using System.Text.Json;
using Studio.Correlation;
using Studio.Dataverse;

namespace Studio.Desktop;

internal sealed partial class DesktopSession
{
    private sealed record DesktopDetail(string State, string? Text, bool Unmasked)
    {
        public override string ToString() => State;
    }

    private async Task<object> TraceAsync(DesktopWorkspace tab, string action, JsonElement body)
    {
        var scope = tab.Scope;
        var classify = body.TryGetProperty("classify", out var check) && check.GetBoolean();
        var detail = action == "detail";
        tab.CheckAccess(scope, classify, detail);
        var live = tab.Live;
        var cancellation = tab.Cancellation;
        if (!detail)
        {
            tab.Snapshot = null;
            tab.Revision++;
        }
        var revision = tab.Revision;
        var snapshot = tab.Snapshot;
        void Current()
        {
            cancellation.ThrowIfCancellationRequested();
            tab.CheckAccess(scope, classify, detail);
            if (revision != tab.Revision) throw new DesktopError("The investigation changed. Retry the request.");
        }

        try
        {
            await reader.RevalidateAsync(live.Target, live.Token, cancellation);
            lock (gate) Current();

            if (detail)
            {
                var row = body.GetProperty("traceId").GetGuid();
                var field = Text(body, "field");
                if (field is not ("messageblock" or "exceptiondetails") || snapshot is null ||
                    snapshot.Id != body.GetProperty("snapshotId").GetGuid() || snapshot.Until <= DateTimeOffset.UtcNow ||
                    !snapshot.Rows.TryGetValue(row, out var correlation))
                    throw new DesktopError("Select an execution in the current investigation.");
                var result = await reader.DetailAsync(live.Target, live.Token, row, correlation, field, cancellation);
                var text = result.Text == null || tab.Unmasked ? result.Text : TraceMask.Mask(result.Text);
                lock (gate) Current();
                return new DesktopDetail(result.State, text, tab.Unmasked);
            }

            TracePage page;
            if (action == "search")
            {
                var query = body.Deserialize<TraceQuery>(JsonSerializerOptions.Web)!;
                page = await reader.SearchAsync(live.Target, live.Token, query, cancellation);
            }
            else
            {
                Guid? Id(string key) => body.TryGetProperty(key, out var id) ? id.GetGuid() : null;
                page = await reader.OpenAsync(live.Target, live.Token, Id("correlationId"), Id("traceId"), cancellation);
            }
            if (classify)
            {
                lock (gate) Current();
                page = page with { Rows = await reader.ClassifyAsync(live.Target, live.Token, page.Rows, cancellation) };
            }

            lock (gate)
            {
                Current();
                if (action == "search") return page;
                var investigation = CorrelationEngine.Build(page.Rows, page.Limited, null);
                tab.Snapshot = new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(10),
                    investigation.Rows.ToDictionary(r => r.Id, r => r.CorrelationId));
                return new
                {
                    investigation.Rows, investigation.Operations, investigation.Links, investigation.Metrics,
                    investigation.Partial, page.Warnings, snapshotId = tab.Snapshot.Id
                };
            }
        }
        catch (DataverseException e) when (tab.AuditEnabled && e.StatusCode == 403 &&
            e.Code is not ("organization_mismatch" or "user_mismatch"))
        {
            lock (gate) { tab.Snapshot = null; tab.Revision++; }
            throw new DesktopError("Trace access was denied. Other permitted tools are still available.");
        }
        catch (DataverseException e) when (
            (e.StatusCode is 401 or 403 || e.Code is "organization_mismatch" or "user_mismatch"))
        {
            lock (gate)
            {
                if (!disposed && ReferenceEquals(tab, active) && tab.Scope == scope)
                {
                    EndCurrent();
                    Changed?.Invoke();
                }
            }
            throw new DesktopError("Access changed. Reconnect to your environment.");
        }
    }
}
