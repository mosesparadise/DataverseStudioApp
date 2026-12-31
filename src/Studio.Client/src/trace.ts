import type {TraceRow} from './contracts';

export const defaultFilters = {
    kind: 'typeName', query: '', window: '15', entity: '', message: '', mode: '', minDepth: '', maxDepth: '',
    minDurationMs: '', stepId: '', classify: false, fromDate: '', toDate: ''
};
export type Filters = typeof defaultFilters;
// Match the API's nullable Int32 fields, including zero-duration executions.
const maxInt32 = 2_147_483_647;
export const numericFilters = {
    minDepth: {min: 1, max: maxInt32},
    maxDepth: {min: 1, max: maxInt32},
    minDurationMs: {min: 0, max: maxInt32}
};
export const lookupNames: Record<string, string> = {
    typeName: 'Plug-in type',
    correlationId: 'Correlation ID',
    requestId: 'Request ID',
    traceId: 'Trace log ID'
};
export const timeRanges: Record<string, string> = {
    '15': 'Last 15 min',
    '60': 'Last hour',
    '360': 'Last 6 hours',
    '1440': 'Last 24 hours',
    '4320': 'Last 3 days',
    '10080': 'Last 7 days',
    '43200': 'Last 30 days',
    custom: 'Custom dates'
};

export function localDateInput(date: Date) {
    return [date.getFullYear(), String(date.getMonth() + 1).padStart(2, '0'), String(date.getDate()).padStart(2, '0')].join('-');
}

function createdRange(f: Filters, now: number) {
    if (!Object.hasOwn(timeRanges, f.window)) throw new Error('Select a supported time range.');
    if (f.window !== 'custom') return {from: new Date(now - Number(f.window) * 60000).toISOString(), to: new Date(now).toISOString()};
    const midnight = (value: string) => {
        const date = new Date(value + 'T00:00:00');
        if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || localDateInput(date) !== value || date.getFullYear() < 1753)
            throw new Error('Enter a valid start and end date.');
        return date;
    };
    const start = midnight(f.fromDate), end = midnight(f.toDate);
    if (start > end) throw new Error('The end date must be on or after the start date.');
    if (end.getTime() > now) throw new Error('Choose dates up to today.');
    // Calendar dates include the end day. The API uses an exclusive UTC boundary.
    // Advance one local calendar day so DST transitions include every retained record.
    end.setDate(end.getDate() + 1);
    if (end.getTime() - start.getTime() > 366 * 86400000)
        throw new Error('Choose a shorter range. A search can span up to 366 days.');
    return {from: start.toISOString(), to: end.toISOString()};
}

export function isGuid(id: string) {
    return /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id) &&
        id !== '00000000-0000-0000-0000-000000000000';
}

export function buildQuery(f: Filters, now = Date.now()): { path: 'open' | 'search'; body: Record<string, unknown> } {
    const exact = f.kind !== 'typeName';
    const query = f.query.trim();
    if (exact) {
        const id = query.replace(/^\{(.+)\}$/, '$1');
        if (!isGuid(id)) throw new Error('Enter a complete, nonzero GUID.');
        return {path: f.kind === 'requestId' ? 'search' : 'open', body: {[f.kind]: id, classify: f.classify}};
    }
    if (f.stepId && !isGuid(f.stepId.trim())) throw new Error('Enter a valid step ID.');
    const body: Record<string, unknown> = {
        ...createdRange(f, now),
        classify: f.classify
    };
    if (query) body.typeName = query;
    for (const key of ['entity', 'message', 'stepId'] as const) if (f[key].trim()) body[key] = f[key].trim();
    if (f.mode) {
        if (f.mode !== '0' && f.mode !== '1') throw new Error('Select a supported execution mode.');
        body.mode = Number(f.mode);
    }
    for (const key of ['minDepth', 'maxDepth', 'minDurationMs'] as const) if (f[key]) {
        const {min, max} = numericFilters[key], value = Number(f[key]);
        if (!/^\d+$/.test(f[key]) || value < min || value > max) {
            const label = key === 'minDurationMs' ? 'Duration' : 'Depth';
            throw new Error(`${label} must be a whole number from ${min} to ${max}.`);
        }
        body[key] = value;
    }
    if (f.minDepth && f.maxDepth && Number(f.minDepth) > Number(f.maxDepth)) throw new Error('Maximum depth must be at least the minimum.');
    return {path: 'search', body};
}

export const label = (row: TraceRow) => [row.message, row.entity].filter(Boolean).join(' ') || 'Operation unavailable';
// Dataverse may append an assembly name and dotted version. Keep the raw value for identity and the inspector.
export const name = (row: TraceRow) => row.typeName?.split(',', 1)[0].trim().split('.').at(-1) || 'Unknown plug-in';
export const mode = (row: TraceRow) => row.mode === 0 ? 'Sync' : row.mode === 1 ? 'Async' : 'Unknown';
export const duration = (n?: number | null) => n == null ? 'Unknown' : n >= 1000 ? (n / 1000).toFixed(2) + ' s' : n + ' ms';
export const instant = (d?: string | null) => d && Number.isFinite(Date.parse(d)) ? Date.parse(d) : null;

export function timestamp(d?: string | null, full = false) {
    const value = instant(d);
    if (value === null) return 'Unknown';
    const utc = new Date(value).toISOString();
    return full ? utc.slice(0, 23).replace('T', ' ') + ' UTC' : utc.slice(11, 19);
}

export function timeline(rows: TraceRow[]) {
    let start = Infinity, end = -Infinity, count = 0;
    for (const row of rows) {
        const t = instant(row.startedAt);
        if (t === null || row.durationMs == null || row.durationMs < 0) continue;
        start = Math.min(start, t);
        end = Math.max(end, t + row.durationMs);
        count++;
    }
    return {start: count ? start : null, duration: count ? end - start : null, count};
}

export const groupKey = (row: TraceRow) => row.correlationId || 'row-' + row.id;

export function groupsOf(rows: TraceRow[]) {
    const map = new Map<string, TraceRow[]>();
    for (const row of rows) {
        const key = groupKey(row);
        if (!map.has(key)) map.set(key, []);
        map.get(key)!.push(row);
    }
    return Array.from(map, ([key, matches]) => {
        const first = matches.find(x => x.depth === 1) || matches[0];
        const entry = matches.find(x => x.hasException) || matches[0];
        return {
            key,
            matches,
            first,
            entry,
            span: timeline(matches).duration,
            depth: Math.max(...matches.map(x => x.depth ?? 0))
        };
    });
}

export type Group = ReturnType<typeof groupsOf>[number];

export function stats(rows: TraceRow[]) {
    const durations = rows.map(x => x.durationMs).filter((x): x is number => x != null && x >= 0).sort((a, b) => a - b);
    const n = durations.length;
    const classified = rows.filter(x => x.hasException != null);
    const errors = classified.filter(x => x.hasException);
    return {
        count: rows.length,
        correlations: new Set(rows.map(x => x.correlationId).filter(Boolean)).size,
        uncorrelated: rows.filter(x => !x.correlationId).length,
        classified: classified.length,
        errors: classified.length ? new Set(errors.map(x => x.correlationId).filter(Boolean)).size : null,
        exceptions: classified.length ? errors.length : null,
        n,
        p95: n < 20 ? null : durations[Math.ceil(n * .95) - 1],
        median: n ? (durations[Math.floor(n / 2)] + durations[Math.floor((n - 1) / 2)]) / 2 : null,
        max: n ? durations[n - 1] : null
    };
}

export function rootIdentity(rows: TraceRow[]) {
    const roots = rows.filter(r => r.depth === 1), first = roots[0];
    if (!first?.correlationId || !first.message || !first.entity || (first.mode !== 0 && first.mode !== 1) ||
        roots.some(r => r.entity !== first.entity || r.message !== first.message || r.mode !== first.mode)) return null;
    return JSON.stringify([first.entity, first.message, first.mode]);
}

export function sameOperation(a: TraceRow[], b: TraceRow[]) {
    const first = rootIdentity(a);
    return first !== null && first === rootIdentity(b) && a[0].correlationId !== b[0].correlationId;
}

export function align(base: TraceRow[], selected: TraceRow[]) {
    function index(rows: TraceRow[], side: string) {
        const slots = new Map<string, TraceRow>(), counts = new Map<string, number>();
        for (const r of rows) {
            const key = r.typeName && r.entity && r.message && r.mode != null ? JSON.stringify([r.typeName, r.entity, r.message, r.mode]) : side + r.id;
            const i = (counts.get(key) || 0) + 1;
            counts.set(key, i);
            slots.set(key + '-' + i, r);
        }
        return slots;
    }

    const a = index(base, 'a'), b = index(selected, 'b');
    return Array.from(new Set([...a.keys(), ...b.keys()]), key => ({key, base: a.get(key), selected: b.get(key)}));
}
