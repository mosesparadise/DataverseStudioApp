using Studio.Correlation;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record SearchRequest(DateTimeOffset? From = null, DateTimeOffset? To = null,
    Guid? RequestId = null, string? TypeName = null, string? Message = null, string? Entity = null,
    int? Mode = null, int? MinDepth = null, int? MaxDepth = null, int? MinDurationMs = null,
    Guid? StepId = null, bool Classify = false);
internal sealed record OpenRequest(Guid? CorrelationId = null, Guid? TraceId = null, bool Classify = false);
internal sealed record DetailRequest(string SnapshotId, Guid TraceId, string Field);

internal sealed partial class StudioSessions
{
    private ActiveScope Authorize(Workspace tab, string handle, bool classify, bool detail)
    {
        Check(tab);
        Recheck(tab);
        if (tab.Active is not { } active || active.Handle != handle) throw StudioError.Changed();
        if (!active.Verified.TraceAccess)
            throw new StudioError(403, "trace_forbidden", "This account can administer audit policy only.");
        var grants = Effective(active.Verified.Environment, active.Application);
        if (classify && !grants.Classify || detail && !grants.Detail)
            throw new StudioError(403, "policy", "The customer policy does not allow this action.");
        return active;
    }

    private async Task<T> ReadAsync<T>(Workspace tab, string handle, bool classify, bool detail, CancellationToken ct,
        Func<ActiveScope, string, CancellationToken, Task<T>> read)
    {
        ActiveScope active;
        lock (gate)
        {
            active = Authorize(tab, handle, classify, detail);
            if (active.Application is { } app)
            {
                var target = active.Verified.Environment;
                var access = Access(tab.Owner, target, app);
                Store.AuditDecision(tab.Owner, target, app.Identity.ObjectId,
                    detail ? "detail" : classify ? "classify" : "metadata", access.Revision, true);
            }
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, active.Revoked.Token);
        try
        {
            string token;
            try { token = await active.Delegation.AccessAsync(active.Verified.Environment.ResourceOrigin, linked.Token); }
            catch (StudioError error) when (active.Application != null &&
                error.Code is "certificate_expired" or "credential_rejected" or "stale_scope")
            {
                throw new StudioError(401, "application_reconnect", "Verify this application credential again to reconnect.");
            }
            await dataverse.RevalidateAsync(active.Verified, token, linked.Token);
            lock (gate) Authorize(tab, handle, classify, detail);
            var result = await read(active, token, linked.Token);
            lock (gate) Authorize(tab, handle, classify, detail);
            return result;
        }
        catch (Exception exception)
        {
            var error = StudioError.Map(exception);
            lock (gate)
            {
                if (tab.Active != active) throw StudioError.Changed();
                if (error.Status is 401 or 403 || error.Code is "organization_mismatch" or "user_mismatch")
                    tab.Close(interrupted: true);
            }
            throw error;
        }
    }

    private long StartSelection(Workspace tab, string handle, bool classify)
    {
        lock (gate)
        {
            var active = Authorize(tab, handle, classify, false);
            active.Snapshot = null;
            return ++active.LatestOpen;
        }
    }

    public Task<TracePage> SearchAsync(Workspace tab, string handle, SearchRequest request, CancellationToken ct)
    {
        StartSelection(tab, handle, request.Classify);
        return ReadAsync(tab, handle, request.Classify, false, ct, async (active, token, cancellation) =>
        {
            var query = new TraceQuery(request.From, request.To, request.RequestId, request.TypeName, request.Message,
                request.Entity, request.Mode, request.MinDepth, request.MaxDepth, request.MinDurationMs, request.StepId);
            var page = await dataverse.SearchAsync(active.Verified, token, query, cancellation);
            if (!request.Classify) return page;
            var rows = await dataverse.ClassifyAsync(active.Verified, token, page.Rows, cancellation);
            return page with { Rows = rows };
        });
    }

    public Task<object> OpenAsync(Workspace tab, string handle, OpenRequest request, CancellationToken ct)
    {
        var sequence = StartSelection(tab, handle, request.Classify);
        return ReadAsync<object>(tab, handle, request.Classify, false, ct, async (active, token, cancellation) =>
        {
            var page = await dataverse.OpenAsync(active.Verified, token, request.CorrelationId, request.TraceId, cancellation);
            var rows = request.Classify
                ? await dataverse.ClassifyAsync(active.Verified, token, page.Rows, cancellation)
                : page.Rows;
            var projection = CorrelationEngine.Build(rows, page.Limited);
            var snapshot = new Snapshot(Handles.New(), projection.Rows.ToDictionary(r => r.Id, r => r.CorrelationId),
                Now.AddMinutes(10));
            lock (gate)
            {
                Authorize(tab, handle, request.Classify, false);
                if (active.LatestOpen != sequence) throw StudioError.Changed();
                active.Snapshot = snapshot;
            }
            return new
            {
                projection.Rows,
                projection.Operations,
                projection.Links,
                projection.Metrics,
                projection.Partial,
                page.Warnings,
                snapshotId = snapshot.Id
            };
        });
    }

    public Task<TraceDetail> DetailAsync(Workspace tab, string handle, DetailRequest request, CancellationToken ct)
    {
        Guid? correlation;
        lock (gate)
        {
            var snapshot = Authorize(tab, handle, true, true).Snapshot;
            if (snapshot == null || snapshot.Id != request.SnapshotId ||
                !snapshot.Rows.TryGetValue(request.TraceId, out correlation)) throw StudioError.Changed();
            if (request.Field is not ("exceptiondetails" or "messageblock")) throw StudioError.Invalid();
        }
        return ReadAsync(tab, handle, true, true, ct, async (active, token, cancellation) =>
        {
            var detail = await dataverse.DetailAsync(active.Verified, token, request.TraceId, correlation, request.Field, cancellation);
            var masked = detail.Text == null ? detail : detail with { Text = TraceMask.Mask(detail.Text) };
            lock (gate)
            {
                Authorize(tab, handle, true, true);
                if (active.Snapshot?.Id != request.SnapshotId) throw StudioError.Changed();
            }
            return masked;
        });
    }
}
