// A monotonic clock tolerates wall-clock corrections. The wall clock also counts sleep
// on platforms where performance.now() pauses while the machine is suspended.
export const sessionClock = () => ({wall: Date.now(), monotonic: performance.now()});

export function sessionExpiry(onExpire: () => void, now = sessionClock) {
    let deadline: ReturnType<typeof sessionClock> | undefined;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const lifetime = new AbortController();

    function remaining() {
        if (!deadline) return Infinity;
        const current = now();
        return Math.min(deadline.wall - current.wall, deadline.monotonic - current.monotonic);
    }

    function expired() {
        if (lifetime.signal.aborted) return true;
        if (remaining() > 0) return false;
        clearTimeout(timer);
        lifetime.abort();
        onExpire();
        return true;
    }

    function schedule() {
        if (!expired()) timer = setTimeout(schedule, Math.ceil(remaining()));
    }

    function accept(start: ReturnType<typeof sessionClock>, expiresInMs?: number) {
        // A delayed refresh must never revive an expired workspace.
        if (expired()) return false;
        clearTimeout(timer);
        const ttl = typeof expiresInMs === 'number' && Number.isFinite(expiresInMs)
            ? Math.min(expiresInMs, 3_600_000) : 0;
        deadline = {wall: start.wall + ttl, monotonic: start.monotonic + ttl};
        schedule();
        return !lifetime.signal.aborted;
    }

    return {accept, expired, signal: lifetime.signal, dispose: () => clearTimeout(timer)};
}
