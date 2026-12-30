// MODULE: core.js
/** Domain, normalisation, deterministic correlation, and safe exports.
 * No browser dependencies. Native timing/depth is evidence, not a parent ID.
 */
const SCHEMA_VERSION = 1;
const GRAPH_VERSION = 'evidence-graph/0.1';
const MAX_IMPORT_BYTES = 32 * 1024 * 1024;
const MAX_IMPORT_RECORDS = 20000;
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function isGuid(value) {
    return typeof value === 'string' && guidPattern.test(value) && value !== '00000000-0000-0000-0000-000000000000';
}

function stableId(text) {
    let n = 2166136261;
    for (const c of String(text)) n = Math.imul(n ^ c.charCodeAt(0), 16777619);
    return (n >>> 0).toString(16).padStart(8, '0');
}

function escapeHtml(value = '') {
    return String(value ?? '').replace(/[&<>"']/g, c => ({
        '&': '&amp;',
        '<': '&lt;',
        '>': '&gt;',
        '"': '&quot;',
        "'": '&#39;'
    }[c]));
}

function shortId(value) {
    return value ? String(value).slice(0, 8) + '…' : 'Not captured';
}

function formatDuration(ms) {
    if (!Number.isFinite(ms)) return 'Unknown';
    return ms >= 1000 ? `${(ms / 1000).toFixed(ms >= 10000 ? 1 : 2)} s` : `${Math.round(ms)} ms`;
}

function timeLabel(value, seconds = true) {
    if (!value || !Number.isFinite(Date.parse(value))) return 'Unknown time';
    return new Date(value).toLocaleTimeString('en-GB', {
        timeZone: 'UTC',
        hour: '2-digit',
        minute: '2-digit', ...(seconds ? {second: '2-digit'} : {})
    });
}

function utcLabel(value) {
    if (!value || !Number.isFinite(Date.parse(value))) return 'Not captured';
    return new Date(value).toISOString().replace('T', ' ').replace('Z', ' UTC');
}

function percentile(values, p) {
    const sorted = values.filter(Number.isFinite).sort((a, b) => a - b);
    if (!sorted.length) return null;
    return sorted[Math.min(sorted.length - 1, Math.max(0, Math.ceil(p * sorted.length) - 1))];
}

function intervalUnion(intervals) {
    const items = intervals.filter(([s, e]) => Number.isFinite(s) && Number.isFinite(e) && e >= s).sort((a, b) => a[0] - b[0]);
    let total = 0, start = null, end = null;
    for (const [s, e] of items) {
        if (start === null) {
            start = s;
            end = e;
        } else if (s <= end) end = Math.max(end, e);
        else {
            total += end - start;
            start = s;
            end = e;
        }
    }
    return start === null ? 0 : total + end - start;
}

function observedInterval(executions) {
    const valid = executions.filter(x => Number.isFinite(x.startMs) && Number.isFinite(x.durationMs));
    if (!valid.length) return {startMs: null, endMs: null, durationMs: null};
    const startMs = Math.min(...valid.map(x => x.startMs));
    const endMs = Math.max(...valid.map(x => x.startMs + x.durationMs));
    return {startMs, endMs, durationMs: endMs - startMs};
}

function payloadText(execution, access = 'full') {
    return access === 'metadata' || execution.payloadState === 'restricted' ? null : execution.messageBlock;
}

function nativeRecord(raw, envId, index = 0) {
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) throw new Error(`Record ${index + 1} is not an object.`);
    if (!raw.typename && !raw.plugintracelogid) throw new Error(`Record ${index + 1} has no plug-in type or trace-log ID.`);
    const id = isGuid(raw.plugintracelogid) ? raw.plugintracelogid.toLowerCase() : `import-${stableId(JSON.stringify(raw))}`;
    const startValue = raw.performanceexecutionstarttime;
    const parsed = startValue ? Date.parse(startValue) : NaN;
    const startMs = Number.isFinite(parsed) ? parsed : null;
    const duration = raw.performanceexecutionduration;
    const durationMs = typeof duration === 'number' && Number.isFinite(duration) && duration >= 0 ? duration : null;
    const constructorTime = typeof raw.performanceconstructorstarttime === 'string' ? Date.parse(raw.performanceconstructorstarttime) : NaN;
    const constructorDuration = raw.performanceconstructorduration;
    const exception = typeof raw.exceptiondetails === 'string' && raw.exceptiondetails.trim() ? raw.exceptiondetails.slice(0, 100000) : null;
    return {
        id,
        envId,
        correlationId: isGuid(raw.correlationid) ? raw.correlationid.toLowerCase() : null,
        requestId: isGuid(raw.requestid) ? raw.requestid.toLowerCase() : null,
        name: String(raw.typename || 'Unknown plug-in').split('.').at(-1),
        typeName: String(raw.typename || 'Unknown plug-in'),
        message: String(raw.messagename || 'Unknown'),
        entity: String(raw.primaryentity || 'Unknown'),
        depth: Number.isInteger(raw.depth) && raw.depth >= 1 ? raw.depth : null,
        mode: raw.mode === 1 ? 'async' : raw.mode === 0 ? 'sync' : 'unknown',
        operationType: raw.operationtype === 2 ? 'Workflow activity' : raw.operationtype === 1 ? 'Plug-in' : 'Unknown',
        stepId: isGuid(raw.pluginstepid) ? raw.pluginstepid : null,
        constructorStart: Number.isFinite(constructorTime) ? new Date(constructorTime).toISOString() : null,
        constructorMs: Number.isFinite(constructorDuration) && constructorDuration >= 0 ? constructorDuration : null,
        stage: null,
        stageSource: 'not-captured',
        version: null,
        rank: null,
        startMs,
        durationMs,
        startedAt: startMs === null ? null : new Date(startMs).toISOString(),
        createdAt: typeof raw.createdon === 'string' ? raw.createdon : null,
        status: exception ? 'exception' : 'unknown',
        exception,
        messageBlock: typeof raw.messageblock === 'string' ? raw.messageblock.slice(0, 100000) : null,
        payloadState: typeof raw.messageblock === 'string' ? 'available' : 'unavailable',
        parentExecutionId: null,
        parentEvidence: null,
        spans: [],
        events: [],
        source: 'native',
        warnings: [...(startMs === null ? ['Missing execution start time'] : []), ...(durationMs === null ? ['Missing duration'] : []), ...(typeof raw.messageblock === 'string' && raw.messageblock.length >= 10000 ? ['Trace text may be truncated'] : [])]
    };
}

function groupExecutions(executions, options = {}) {
    const groups = new Map(), seen = new Set();
    for (const ex of executions) {
        const sourceKey = `${ex.envId}:${ex.id}`;
        if (seen.has(sourceKey)) continue;
        seen.add(sourceKey);
        const key = `${ex.envId}:${ex.correlationId || `unresolved-${ex.id}`}`;
        if (!groups.has(key)) groups.set(key, {
            id: key,
            envId: ex.envId,
            correlationId: ex.correlationId,
            executions: [],
            coverage: options.coverage || 'unknown',
            source: ex.source,
            title: null,
            scenario: null
        });
        groups.get(key).executions.push(ex);
    }
    for (const group of groups.values()) {
        group.executions.sort((a, b) => (a.startMs ?? Infinity) - (b.startMs ?? Infinity) || a.id.localeCompare(b.id));
        Object.assign(group, observedInterval(group.executions));
        const root = group.executions.find(x => x.depth === 1) || group.executions[0];
        group.title = `${root.message} ${root.entity}`;
        group.status = group.executions.some(x => x.status === 'exception') ? 'exception' : group.executions.every(x => x.status === 'completed') ? 'completed' : 'unknown';
        group.maxDepth = Math.max(0, ...group.executions.map(x => x.depth || 0));
        group.hasAsync = group.executions.some(x => x.mode === 'async');
        group.exceptionCount = group.executions.filter(x => x.status === 'exception').length;
        group.source = group.executions.some(x => x.source === 'enhanced') ? 'enhanced' : 'native';
    }
    return [...groups.values()].sort((a, b) => (b.startMs ?? 0) - (a.startMs ?? 0) || a.id.localeCompare(b.id));
}

/** Returns a graph projection. Exact request membership does not establish causality.
 * Uninstrumented ambiguous parents remain candidates and never become solid edges.
 */
function correlate(group, {infer = true} = {}) {
    const executions = [...group.executions].sort((a, b) => (a.startMs ?? Infinity) - (b.startMs ?? Infinity) || a.id.localeCompare(b.id));
    const byId = new Map(executions.map(x => [x.id, x])), opMap = new Map(), exToOp = new Map();
    for (const ex of executions) {
        const key = ex.requestId || `unresolved-${ex.id}`;
        if (!opMap.has(key)) opMap.set(key, {
            id: `op:${key}`,
            requestId: ex.requestId,
            message: ex.message,
            entity: ex.entity,
            mode: ex.mode,
            depth: ex.depth,
            executions: [],
            parentId: null,
            evidence: 'root',
            candidates: [],
            conflict: false
        });
        const op = opMap.get(key);
        op.executions.push(ex);
        exToOp.set(ex.id, op);
        if (op.depth !== ex.depth || op.mode !== ex.mode || op.entity !== ex.entity || op.message !== ex.message) op.conflict = true;
    }
    const operations = [...opMap.values()];
    for (const op of operations) {
        Object.assign(op, observedInterval(op.executions));
        op.status = op.executions.some(x => x.status === 'exception') ? 'exception' : op.executions.every(x => x.status === 'completed') ? 'completed' : 'unknown';
        const explicit = [...new Set(op.executions.map(x => x.parentExecutionId).filter(Boolean))];
        if (explicit.length === 1 && !op.conflict) {
            const parent = byId.get(explicit[0]);
            if (parent && exToOp.get(parent.id) !== op) {
                op.parentId = parent.id;
                op.evidence = 'explicit';
            } else {
                op.evidence = 'unresolved';
                op.reason = 'The captured parent is not present in this correlation group.';
            }
        } else if (explicit.length > 1) {
            op.evidence = 'unresolved';
            op.reason = 'Conflicting explicit parent identities.';
            op.candidates = explicit;
        } else if (op.conflict) {
            op.evidence = 'unresolved';
            op.reason = 'Request records disagree on operation context; no parent inferred.';
        } else if (op.depth === 1) {
            op.evidence = 'root';
            op.reason = 'Top-level observed operation; no caller captured.';
        } else if (op.mode === 'async') {
            op.evidence = 'unresolved';
            op.reason = 'Asynchronous causality cannot be inferred from interval containment.';
        } else if (infer && op.mode === 'sync' && Number.isFinite(op.startMs) && Number.isFinite(op.endMs) && Number.isFinite(op.depth)) {
            const candidates = executions.filter(x => exToOp.get(x.id) !== op && x.mode === 'sync' && x.depth === op.depth - 1 && Number.isFinite(x.startMs) && Number.isFinite(x.durationMs) && x.startMs < op.startMs && x.startMs + x.durationMs > op.endMs);
            op.candidates = candidates.map(x => x.id);
            const uncertain = op.executions.some(x => !Number.isFinite(x.durationMs) || !Number.isFinite(x.startMs)) || executions.some(x => x.depth === op.depth - 1 && x.mode !== 'async' && (!Number.isFinite(x.startMs) || !Number.isFinite(x.durationMs) || x.mode === 'unknown' || x.startMs === op.startMs || x.startMs + x.durationMs === op.endMs));
            if (uncertain) {
                op.evidence = 'unresolved';
                op.reason = 'Missing or tied timing prevents a unique caller assignment.';
            } else if (candidates.length === 1) {
                op.parentId = candidates[0].id;
                op.evidence = 'inferred';
                op.reason = 'One same-correlation, previous-depth synchronous execution contains this operation interval. This is not proof of causality.';
            } else {
                op.evidence = 'unresolved';
                op.reason = candidates.length > 1 ? 'Multiple executions satisfy depth and timing; no parent was chosen.' : 'No supported parent identity or uniquely compatible timing/depth candidate.';
            }
        } else {
            op.evidence = 'unresolved';
            op.reason = infer ? 'Insufficient timing or context to infer a parent.' : 'Native parent inference is disabled.';
        }
    }
    // Break cycles deterministically, including corrupt instrumentation.
    for (const op of operations) {
        const visited = new Set([op.id]);
        let cursor = op;
        while (cursor.parentId) {
            const next = exToOp.get(cursor.parentId);
            if (!next) break;
            if (visited.has(next.id)) {
                op.parentId = null;
                op.evidence = 'unresolved';
                op.reason = 'A cyclic parent claim was rejected.';
                break;
            }
            visited.add(next.id);
            cursor = next;
        }
    }
    const rows = [], emitted = new Set(), nestedById = new Map();
    for (const operation of operations) if (operation.parentId) {
        if (!nestedById.has(operation.parentId)) nestedById.set(operation.parentId, []);
        nestedById.get(operation.parentId).push(operation);
    }

    function visit(op, level) {
        if (emitted.has(op.id)) return;
        emitted.add(op.id);
        rows.push({...op, kind: 'operation', level});
        for (const ex of op.executions) {
            rows.push({...ex, kind: 'execution', level: level + 1, evidence: op.evidence, operationId: op.id});
            const nested = (nestedById.get(ex.id) || []).map(o => ({time: o.startMs ?? Infinity, type: 'op', data: o}));
            for (const span of ex.spans || []) nested.push({time: span.startMs ?? Infinity, type: 'span', data: span});
            nested.sort((a, b) => a.time - b.time);
            for (const item of nested) if (item.type === 'op') visit(item.data, level + 2); else rows.push({
                ...item.data,
                kind: 'dependency',
                level: level + 2,
                executionId: ex.id,
                evidence: 'explicit'
            });
        }
    }

    operations.filter(x => !x.parentId).sort((a, b) => (a.startMs ?? Infinity) - (b.startMs ?? Infinity) || a.id.localeCompare(b.id)).forEach(x => visit(x, 0));
    operations.forEach(x => visit(x, 0));
    return {
        version: GRAPH_VERSION,
        operations,
        rows,
        edges: operations.filter(x => x.parentId).map(x => ({
            from: x.parentId,
            to: x.id,
            type: x.mode === 'async' ? 'spawned_async' : 'calls',
            evidence: x.evidence,
            reason: x.reason || 'Captured parent execution identity.'
        })),
        unresolved: operations.filter(x => x.evidence === 'unresolved').length,
        inferred: operations.filter(x => x.evidence === 'inferred').length
    };
}

function parseImport(text, envId = 'local-import') {
    if (new TextEncoder().encode(text).length > MAX_IMPORT_BYTES) throw new Error('The file exceeds the 32 MB prototype limit. Export a smaller time range.');
    let data;
    try {
        data = JSON.parse(text);
    } catch {
        throw new Error('This file is not valid JSON. Choose a Dataverse OData response or Studio export.');
    }
    const rows = Array.isArray(data) ? data : Array.isArray(data?.value) ? data.value : Array.isArray(data?.records) ? data.records : null;
    if (!rows) throw new Error('Expected an array, an OData { value: [...] } response, or a Studio { records: [...] } export.');
    if (!rows.length) throw new Error('The file contains no trace records.');
    if (rows.length > MAX_IMPORT_RECORDS) throw new Error('The file contains more than 20,000 records. Import a smaller batch.');
    const warnings = [], normalised = [];
    const organizations = new Set(rows.map(row => row?.organizationid ?? row?._organizationid_value).filter(Boolean).map(v => String(v).toLowerCase()));
    if (organizations.size > 1) throw new Error('These records span more than one organization. Import one organization at a time.');
    rows.forEach((r, i) => {
        try {
            normalised.push(nativeRecord(r, envId, i));
        } catch (e) {
            warnings.push(e.message);
        }
    });
    if (!normalised.length) throw new Error(warnings[0] || 'No valid trace records were found.');
    const groups = groupExecutions(normalised, {coverage: 'unknown'});
    if (data['@odata.nextLink']) warnings.push('This response has another page. The imported dataset is incomplete; fetch all pages separately.');
    if (warnings.length) groups.forEach(g => {
        g.importWarnings = warnings;
        g.coverage = 'partial';
    });
    return {
        groups,
        recordCount: groups.reduce((n, g) => n + g.executions.length, 0),
        warnings,
        duplicateCount: normalised.length - groups.reduce((n, g) => n + g.executions.length, 0)
    };
}

function safeNativeExport(ex, access = 'full') {
    return {
        plugintracelogid: ex.id,
        correlationid: ex.correlationId,
        requestid: ex.requestId,
        typename: ex.typeName,
        messagename: ex.message,
        primaryentity: ex.entity,
        depth: ex.depth,
        mode: ex.mode === 'sync' ? 0 : ex.mode === 'async' ? 1 : null,
        operationtype: ex.operationType === 'Workflow activity' ? 2 : ex.operationType === 'Plug-in' ? 1 : 0,
        pluginstepid: ex.stepId,
        performanceconstructorstarttime: ex.constructorStart ?? null,
        performanceconstructorduration: ex.constructorMs ?? null,
        performanceexecutionstarttime: ex.startedAt,
        performanceexecutionduration: ex.durationMs,
        createdon: ex.createdAt,
        messageblock: payloadText(ex, access),
        exceptiondetails: access === 'metadata' || ex.payloadState === 'restricted' ? null : ex.exception
    };
}

function exportEnvelope(groups, access = 'full', infer = true) {
    return {
        schemaVersion: SCHEMA_VERSION,
        application: 'Dataverse Studio prototype',
        exportedAt: new Date().toISOString(),
        notice: 'Local diagnostic export. No secure configuration or business inputs are included. Protect trace text as potentially sensitive data.',
        access,
        records: groups.flatMap(g => g.executions.map(x => safeNativeExport(x, access))),
        investigations: groups.map(g => ({
            environmentId: g.envId,
            correlationId: g.correlationId,
            coverage: g.coverage,
            graph: (() => {
                const graph = correlate(g, {infer});
                return {
                    version: graph.version,
                    operations: graph.operations.map(o => ({
                        id: o.id,
                        requestId: o.requestId,
                        message: o.message,
                        entity: o.entity,
                        depth: o.depth,
                        mode: o.mode,
                        parentId: o.parentId,
                        evidence: o.evidence,
                        reason: o.reason || null,
                        candidates: o.candidates,
                        startMs: o.startMs,
                        durationMs: o.durationMs,
                        executionIds: o.executions.map(e => e.id)
                    })),
                    edges: graph.edges,
                    unresolved: graph.unresolved,
                    inferred: graph.inferred
                };
            })()
        }))
    };
}

function csvCell(value) {
    let text = String(value ?? '');
    if (/^[=+\-@\t\r\n]/.test(text)) text = "'" + text;
    return '"' + text.replace(/"/g, '""') + '"';
}

function exportCsv(groups) {
    const header = ['Environment', 'Correlation ID', 'Trace log ID', 'Request ID', 'Plugin', 'Message', 'Entity', 'Depth', 'Mode', 'Started UTC', 'Duration ms', 'Observed outcome'];
    return [header, ...groups.flatMap(g => g.executions.map(e => [e.envId, e.correlationId, e.id, e.requestId, e.typeName, e.message, e.entity, e.depth, e.mode, e.startedAt, e.durationMs, e.status]))].map(row => row.map(csvCell).join(',')).join('\r\n');
}
