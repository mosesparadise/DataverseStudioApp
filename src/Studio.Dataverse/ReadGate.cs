namespace Studio.Dataverse;

/// <summary>Shared by live reads against this organization and Dataverse user, across active tabs.</summary>
internal sealed class ReadGate
{
    private readonly Dictionary<(Guid Tenant, Guid Organization, Guid User), Entry> entries = [];
    private readonly Lock sync = new();

    private sealed class Entry
    {
        internal readonly SemaphoreSlim Slots = new(2, 2);
        internal int References;
        internal DateTimeOffset Cooldown;
    }

    internal async Task<T> RunAsync<T>(
        VerifiedEnvironment scope, Func<Task<T>> read, CancellationToken ct)
    {
        var key = (scope.Environment.TenantId, scope.Environment.OrganizationId, scope.UserId);
        Entry entry;
        lock (sync)
        {
            if (!entries.TryGetValue(key, out entry!))
            {
                foreach (var stale in entries.Where(p => p.Value.References == 0 && p.Value.Cooldown <= DateTimeOffset.UtcNow).ToArray())
                    entries.Remove(stale.Key);
                entries.Add(key, entry = new());
            }
            entry.References++;
        }
        try
        {
            await entry.Slots.WaitAsync(ct);
            try
            {
                lock (sync)
                {
                    var remaining = (entry.Cooldown - DateTimeOffset.UtcNow).TotalSeconds;
                    if (remaining > 0)
                        throw new DataverseException("throttled", 429, (int)Math.Ceiling(remaining));
                }

                try { return await read(); }
                catch (DataverseException ex) when (ex.StatusCode == 429)
                {
                    var retry = DateTimeOffset.UtcNow.AddSeconds(ex.RetryAfterSeconds ?? 5);
                    lock (sync)
                    {
                        if (retry > entry.Cooldown) entry.Cooldown = retry;
                    }
                    throw;
                }
            }
            finally { entry.Slots.Release(); }
        }
        finally
        {
            lock (sync)
            {
                if (--entry.References == 0 && entry.Cooldown <= DateTimeOffset.UtcNow)
                    entries.Remove(key);
            }
        }
    }
}
