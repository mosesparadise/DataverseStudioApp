// A hit is one matching execution. The investigation expands independently.
function defaultFilters() {
    return {
        query: '',
        lookup: 'all',
        window: '0.25',
        from: '',
        to: '',
        status: 'all',
        mode: 'all',
        message: 'all',
        source: 'all',
        entity: 'all',
        version: 'all',
        coverage: 'all',
        minDepth: '',
        maxDepth: '',
        step: '',
        minDuration: ''
    };
}

function asTime(ex) {
    const created = Date.parse(ex.createdAt);
    return Number.isFinite(created) ? created : ex.startMs;
}

function filteredGroups(s, groups) {
    const f = s.filters, q = f.query.trim().replace(/^\{(.+)\}$/, '$1').toLowerCase();
    const restricted = s.settings.access === 'metadata';
    const idField = {correlation: 'correlationId', request: 'requestId', execution: 'id'}[f.lookup];
    const strict = Boolean(q && (idField || guidPattern.test(q)));
    const low = f.window === 'custom' ? (f.from ? Date.parse(f.from + 'Z') : NaN) : s.anchorMs - Number(f.window) * 3600000;
    const high = f.window === 'custom' ? (f.to ? Date.parse(f.to + 'Z') + 59999 : NaN) : s.anchorMs;
    const step = f.step.trim().replace(/^\{(.+)\}$/, '$1').toLowerCase();
    const tokens = q.split(/\s+/).filter(Boolean);
    s.filterProblem = strict && !isGuid(q) ? 'Enter a valid, nonzero GUID or switch to All fields.'
        : step && !isGuid(step) ? 'Enter a full, nonzero step ID.'
            : !strict && f.window === 'custom' && (!Number.isFinite(low) || !Number.isFinite(high) || low > high || high - low >= 86400000) ? 'Choose a valid UTC range of up to 24 hours.'
                : f.maxDepth && (+f.minDepth > +f.maxDepth || +f.maxDepth < 1) ? 'Maximum depth must be at least the minimum.'
                    : +f.minDuration < 0 || +f.minDepth < 0 ? 'Use nonnegative numeric filters.' : '';
    if (s.filterProblem) return [];
    const hits = [];
    for (const g of groups) {
        if (s.subset && !s.subset.ids.has(g.id)) continue;
        if (f.coverage !== 'all' && (restricted ? 'metadata-only' : g.coverage || 'unknown') !== f.coverage) continue;
        const matches = g.executions.filter(ex => {
            if (s.subset?.rows && !s.subset.rows.has(ex.id)) return false;
            const t = asTime(ex);
            if (!strict && f.window !== 'all' && (!Number.isFinite(t) || t < low || t > high)) return false;
            if (f.status !== 'all' && ex.status !== f.status) return false;
            if (f.source !== 'all' && ex.source !== f.source) return false;
            if (f.version !== 'all' && ex.version !== f.version) return false;
            if (f.entity !== 'all' && ex.entity !== f.entity) return false;
            if (f.mode !== 'all' && ex.mode !== f.mode) return false;
            if (f.message !== 'all' && ex.message !== f.message) return false;
            if (f.minDepth && (!ex.depth || ex.depth < +f.minDepth)) return false;
            if (f.maxDepth && (!ex.depth || ex.depth > +f.maxDepth)) return false;
            if (f.minDuration && (ex.durationMs == null || ex.durationMs < +f.minDuration)) return false;
            if (step && step !== ex.stepId?.toLowerCase()) return false;
            if (!q) return true;
            if (strict) return idField ? ex[idField]?.toLowerCase() === q :
                [ex.correlationId, ex.requestId, ex.id, ex.stepId, ex.recordId, ex.asyncJobId, ex.initiatingUserId].some(id => id?.toLowerCase() === q);
            const hay = [g.correlationId, g.businessReference, g.customer, g.scenario, ex.typeName, ex.name, ex.message, ex.entity, ex.requestId, ex.id, ex.stepId, ex.version, ex.initiatingUser, ex.initiatingUserId, ex.recordId, ex.asyncJobId,
                restricted || ex.payloadState === 'restricted' ? null : ex.exception].join(' ').toLowerCase();
            return tokens.every(t => hay.includes(t));
        });
        if (!matches.length) continue;
        if (matches.length === g.executions.length) {
            hits.push(g);
            continue;
        }
        const match = groupExecutions(matches)[0];
        hits.push({
            ...g, ...match,
            scenario: g.scenario,
            coverage: g.coverage,
            title: g.title,
            fullCount: g.executions.length
        });
    }
    return hits;
}

function rowFilter(s, key, id, field, title) {
    const items = [...new Set(s.environmentGroups.flatMap(g => g.executions.map(e => e[field])))].filter(Boolean).sort();
    if (s.filters[key] !== 'all' && !items.includes(s.filters[key])) items.unshift(s.filters[key]);
    return selectControl(id, s.filters[key], [['all', 'Any ' + title.toLowerCase()], ...items.map(x => [x, x])], title);
}

function renderExplorer(s) {
    const f = s.filters;
    const activeFilters = ['mode', 'source', 'entity', 'message', 'lookup', 'version', 'coverage'].some(k => f[k] !== 'all') || f.minDepth || f.maxDepth || f.minDuration || f.step;
    const env = activeEnvironment(s);
    const exact = f.query.trim() && (f.lookup !== 'all' || guidPattern.test(f.query.trim().replace(/[{}]/g, '')));
    const isLocal = s.envId === 'local-import';
    const message = s.filterProblem || (exact ? 'Exact ID lookup across all available times.' : s.subset ? s.subset.title : 'Select a result to see all related executions.');
    const now = new Date(s.anchorMs).toISOString();
    const filters = s.showFilters ? `<div class="filter-grid">
    ${selectControl('lookup-filter', f.lookup, [['all', 'All fields'], ['correlation', 'Correlation ID'], ['request', 'Request ID'], ['execution', 'Trace row ID']], 'Lookup type')}
    ${selectControl('mode-filter', f.mode, [['all', 'Any mode'], ['sync', 'Synchronous'], ['async', 'Asynchronous'], ['unknown', 'Unknown mode']], 'Execution mode')}
    ${rowFilter(s, 'message', 'message-filter', 'message', 'Message')}
    ${rowFilter(s, 'entity', 'entity-filter', 'entity', 'Table')}
    ${rowFilter(s, 'version', 'version-filter', 'version', 'Assembly version')}
    ${selectControl('coverage-filter', f.coverage, [['all', 'Any coverage'], ...(s.settings.access === 'metadata' ? [['metadata-only', 'Metadata only']] : [['instrumented', 'Instrumented sample'], ['unknown', 'Coverage unknown'], ['partial', 'Partial evidence'], ['exceptions-only', 'Exception-only capture']])], 'Coverage')}
    ${selectControl('source-filter', f.source, [['all', 'Any evidence'], ['native', 'Native logs'], ['enhanced', 'Instrumented']], 'Source')}
    ${[['minDepth', 'depth-filter', 'Min. depth'], ['maxDepth', 'max-depth-filter', 'Max. depth'], ['minDuration', 'duration-filter', 'Min. ms']].map(([key, id, label]) => `<label>${label} <input type="number" id="${id}" min="${key === 'minDuration' ? 0 : 1}" value="${h(f[key])}" placeholder="Any"></label>`).join('')}
    <input id="step-filter" aria-label="Step ID" placeholder="Step ID" value="${h(f.step)}">
    ${button('Reset filters', 'clear-filters', 'refresh', 'text-btn')}
  </div>` : '';
    return `${pageHeading('OBSERVABILITY', 'Trace Explorer', 'Investigate plug-in activity across requests and execution depths.', `${button('Import logs', 'import', 'upload', 'secondary')}${button('Export', 'export', 'download', 'secondary')}${button('Refresh', 'refresh', 'refresh', 'primary')}`)}
    ${metrics(s)}
    <div class="query-toolbar"><div class="search-field">${icon('search', 18)}<input id="trace-search" autocomplete="off" placeholder="${f.lookup === 'all' ? 'Search ID, plug-in, table, business reference or exception…' : 'Paste a full ' + ({
        correlation: 'correlation',
        execution: 'trace row',
        request: 'request'
    }[f.lookup]) + ' ID…'}" aria-label="Search traces" value="${h(f.query)}">${f.query ? iconButton('close', 'clear-search', 'Clear search') : '<kbd>/</kbd>'}</div>
    ${selectControl('time-filter', f.window, [['0.25', 'Last 15 min'], ['1', 'Last hour'], ['6', 'Last 6 hours'], ['24', 'Last 24 hours'], ['168', 'Last 7 days'], ['336', 'Last 14 days'], ['all', 'All available'], ['custom', 'Custom range']], 'Time range')}
    ${selectControl('status-filter', f.status, [['all', 'All outcomes'], ...(s.settings.access === 'metadata' ? [] : [['exception', 'With exceptions'], ['completed', 'Completed scopes'], ['unknown', 'Unknown outcome']])], 'Outcome')}
    ${button('Filters' + (activeFilters ? ' •' : ''), 'toggle-filters', 'filter', `secondary ${s.showFilters || activeFilters ? 'is-active' : ''}`, `aria-expanded="${s.showFilters}"`)}
    ${iconButton('folder', 'views-menu', 'Saved search views')}</div>
    ${viewNotice(s)}
    ${f.window === 'custom' ? `<div class="range-fields"><label>From (UTC) <input type="datetime-local" id="range-from" value="${h(f.from)}"></label><label>Through (UTC) <input type="datetime-local" id="range-to" value="${h(f.to)}"></label></div>` : ''}
    ${filters}
    <div class="results-meta"><span class="${s.filterProblem ? 'text-error' : ''}" aria-live="polite">${icon('info', 13)} ${h(message)}
      ${s.subset || activeFilters || f.status !== 'all' || f.query || f.window === 'custom' ? button('Clear filters', 'clear-filters', '', 'text-btn') : ''}
    </span><span>Tracing · ${h(env.logging || 'Unknown')} &nbsp; / &nbsp; ${isLocal ? 'Local' : 'Sample'} · ${now.slice(0, 10)} ${now.slice(11, 16)} UTC</span></div>
    ${s.importInfo && isLocal ? `<div class="ingest-meta">${h(s.importInfo)}</div>` : ''}
    <div class="explorer-workspace"><section class="trace-list-panel" aria-label="Correlation group results"><div class="panel-heading"><strong>Correlation groups <span class="count-pill">${s.filtered.length}</span></strong>${selectControl('sort-select', s.sort, [['recent', 'Most recent'], ['duration', 'Longest'], ['depth', 'Deepest']], 'Sort groups')}</div><div class="trace-list">${renderTraceList(s)}</div>${s.filtered.length > 12 ? `<div class="list-pagination"><span>${s.page * 12 + 1}–${Math.min((s.page + 1) * 12, s.filtered.length)} of ${s.filtered.length}</span><div>${iconButton('chevron', 'prev-page', 'Previous page', `data-direction="back" ${s.page === 0 ? 'disabled' : ''}`)}${iconButton('chevron', 'next-page', 'Next page', `${(s.page + 1) * 12 >= s.filtered.length ? 'disabled' : ''}`)}</div></div>` : ''}</section><section class="investigation-panel" aria-label="Selected correlation group">${s.current ? renderInvestigation(s) : emptyState('No matching traces', 'Try a wider time range or remove a filter.')}</section></div>`;
}

function renderTraceList(s) {
    if (!s.filtered.length) return emptyState('Nothing matched', 'Try another plug-in, identifier, or outcome.');
    return s.filtered.slice(s.page * 12, (s.page + 1) * 12).map(g => `<button aria-pressed="${g.id === s.selectedGroup}" class="trace-card ${g.id === s.selectedGroup ? 'selected' : ''}" data-action="select-group" data-id="${h(g.id)}"><div class="trace-card-top"><span class="outcome-symbol ${g.status}">${icon(g.status === 'exception' ? 'error' : g.status === 'completed' ? 'checkCircle' : 'help', 16)}</span><strong>${h(g.title)}</strong><time>${timeLabel(g.executions[0]?.startedAt)}</time></div><div class="trace-card-id"><span class="mono">${h(shortId(g.correlationId))}</span><span class="scenario-label">${h(g.scenario || (g.envId === 'local-import' ? 'Imported trace' : 'Metadata only'))}</span></div><div class="trace-card-bottom"><span>${icon('clock', 12)}${formatDuration(g.durationMs)}</span><span>${icon('layers', 12)}${g.executions.length}${g.fullCount ? `/${g.fullCount}` : ""} ${g.executions.length === 1 && !g.fullCount ? "execution" : "executions"}</span><span class="depth-chip">D${g.maxDepth || '?'}</span>${g.hasAsync ? '<span class="async-dot" title="Contains asynchronous execution"></span>' : ''}${g.id === s.selectedGroup ? icon('chevron', 14) : ''}</div></button>`).join('');
}

function renderInvestigation(s) {
    const g = s.current, graph = s.graph, saved = visibleSaved(s).some(x => x.groupId === g.id);
    const errors = g.executions.filter(e => e.status === 'exception').sort((a, b) => (a.startMs + a.durationMs) - (b.startMs + b.durationMs));
    const selected = s.currentNode;
    const match = s.filtered.find(x => x.id === g.id);
    const requests = graph.operations.filter(op => op.requestId).length;
    const sync = g.executions.filter(e => e.mode === 'sync');
    const syncMs = observedInterval(sync).durationMs;
    const coverageText = s.settings.access === 'metadata' ? 'Metadata only' : g.coverage === 'instrumented' ? 'Instrumented sample' : g.coverage === 'exceptions-only' ? 'Exception-only capture' : g.coverage === 'partial' ? 'Partial evidence' : 'Coverage unknown';
    return `<div class="investigation-header" tabindex="-1"><div class="investigation-title"><button class="mobile-back" data-action="back-list">← Correlation groups</button><div class="title-with-badge"><h2>${h(g.title)}</h2>${statusBadge(g.status)}</div><div class="correlation-id"><span>Correlation</span><code title="${h(g.correlationId || 'Missing correlation ID')}">${h(g.correlationId || 'Not captured')}</code>${iconButton('copy', 'copy-correlation', 'Copy correlation ID')}</div></div><div class="investigation-actions">${iconButton('sort', 'compare-current', 'Compare this investigation')}${iconButton('link', 'copy-link', 'Copy investigation link')}${iconButton('bookmark', 'save', saved ? 'Edit saved investigation' : 'Save investigation', `aria-pressed="${saved}"`)}</div></div>
  ${businessContext(s, g)}
  <div class="trace-summary"><span>${icon('clock', 14)}<strong>${formatDuration(g.hasAsync ? syncMs : g.durationMs)}</strong> ${g.hasAsync ? "sync window" : "observed"}</span><span>${icon('code', 14)}<strong>${g.executions.length}</strong> ${g.executions.length === 1 ? "execution" : "executions"}</span><span>${icon('tree', 14)}<strong>${requests}</strong> ${requests === 1 ? "request" : "requests"}</span><span>Max. depth <strong>${g.maxDepth || '?'}</strong></span><span class="source-chip">${icon(g.source === 'enhanced' ? 'bolt' : 'database', 12)} ${g.source === 'enhanced' ? 'Enhanced' : 'Native'}</span></div>
   ${match?.fullCount || g.hasAsync || s.settings.access === 'metadata' ? `<div class="expansion-note">${match?.fullCount ? `${match.executions.length} matched · ${g.executions.length} loaded with context. ` : ''}${g.hasAsync ? `Async included · ${formatDuration(g.durationMs)} total span across modes. ` : ''}${s.settings.access === 'metadata' ? 'Metadata only · status and text unavailable.' : ''}</div>` : ''}
  ${g.importWarnings?.length ? `<details class="source-gap-note"><summary>${icon('alert', 13)} Partial import · ${g.importWarnings.length} source warning${g.importWarnings.length === 1 ? '' : 's'}</summary><p>${g.importWarnings.slice(0, 5).map(w => h(w)).join('<br>')}${g.importWarnings.length > 5 ? `<br>${g.importWarnings.length - 5} additional records were skipped.` : ''}</p></details>` : ''}
  ${errors.length ? `<div class="finding-banner error-finding">${icon('error', 16)}<div><strong>${errors.every(e => Number.isFinite(e.startMs) && Number.isFinite(e.durationMs)) ? 'First observed exception' : 'Recorded exception'} · ${h(errors[0].name)}</strong><span>${h(s.settings.access === 'metadata' || errors[0].payloadState === 'restricted' ? 'Exception text is unavailable under this access level.' : (errors[0].exception || 'Recorded exception').split('\n')[0].split(': ').slice(1).join(': ') || 'An exception was recorded.')}</span></div>${button('Inspect', 'focus-error', 'arrow', 'text-btn')}</div>` : graph.unresolved ? `<div class="finding-banner warning-finding">${icon('help', 16)}<div><strong>${graph.unresolved} unresolved relationship${graph.unresolved === 1 ? '' : 's'}</strong><span>No parent is chosen when the evidence is ambiguous.</span></div>${button('Evidence', 'show-evidence', 'arrow', 'text-btn')}</div>` : g.hasAsync ? `<div class="finding-banner info-finding">${icon('info', 16)}<div><strong>Includes asynchronous activity</strong><span>Observed timespan is not the synchronous request latency.</span></div></div>` : graph.inferred ? `<div class="finding-banner warning-finding">${icon('spark', 16)}<div><strong>${graph.inferred} parent relationship inferred</strong><span>Timing and depth suggest this link; causality is not proven.</span></div>${button('Evidence', 'show-evidence', 'arrow', 'text-btn')}</div>` : ''}
  <div class="graph-toolbar"><div class="segmented" role="tablist" aria-label="Trace visualisation">${[['waterfall', 'waterfall', 'Waterfall'], ['tree', 'tree', 'Operation tree'], ['executions', 'list', 'Executions']].map(([v, i, label]) => `<button role="tab" aria-selected="${s.view === v}" class="${s.view === v ? 'active' : ''}" data-action="graph-view" data-view="${v}">${icon(i, 14)}<span>${label}</span></button>`).join('')}</div><div class="graph-tools">${s.view === 'waterfall' ? `${iconButton('minus', 'zoom-out', 'Zoom out', s.zoom === 1 ? 'disabled' : '')}<span>${s.zoom}×</span>${iconButton('plus', 'zoom-in', 'Zoom in', s.zoom === 4 ? 'disabled' : '')}` : s.view === 'executions' ? selectControl('exec-order', s.execOrder, [['start', 'Start time'], ['depth', 'Depth'], ['duration', 'Duration']], 'Sort executions') : ''}${s.view !== 'executions' ? iconButton('layers', 'expand-all', 'Expand all operations') : ''}</div></div>
  <div class="waterfall-viewport ${s.view === 'tree' ? 'tree-view' : ''}" id="graph-scroll"><div class="waterfall-inner" style="--zoom:${s.view === 'waterfall' ? s.zoom : 1}">${s.view === 'executions' ? executionTable(s) : renderGraph(s)}</div></div>
  <div class="graph-footer"><span class="legend-item"><i class="legend-swatch"></i>Plug-in</span><span class="legend-item"><i class="legend-swatch error"></i>Exception</span><span class="legend-item"><i class="legend-swatch dependency"></i>Dependency</span><button class="evidence-key" data-action="evidence-help">${icon('link', 12)} Explicit <span>·</span> <span class="dashed-sample"></span> Inferred</button><span class="coverage-note">${icon('shield', 12)}${coverageText}</span></div>
  ${selected ? renderInspector(s) : ''}`;
}

function visibleRows(s) {
    const out = [];
    let skipLevel = null;
    const input = s.view === 'executions' ? s.graph.rows.filter(x => x.kind === 'execution').map(x => ({
        ...x,
        level: 0
    })) : s.graph.rows;
    for (const row of input) {
        if (skipLevel !== null && row.level > skipLevel) continue;
        skipLevel = null;
        out.push(row);
        if (s.collapsed.has(row.id)) skipLevel = row.level;
    }
    return out;
}

function renderGraph(s) {
    const g = s.current, total = g.durationMs || 1, rows = visibleRows(s);
    const header = s.view === 'waterfall' ? `<div class="timeline-axis">${[0, .25, .5, .75, 1].map(f => `<span style="left:${f * 100}%">${formatDuration(total * f)}</span>`).join('')}</div>` : `<div class="tree-columns"><span>RELATIONSHIP</span><span>OUTCOME</span><span>DURATION</span></div>`;
    return `<div class="graph-table-header"><div>OPERATION / EXECUTION <span>${s.view === 'executions' ? '' : 'DEPTH'}</span></div>${header}</div>${rows.map(row => {
        const isOp = row.kind === 'operation', isDep = row.kind === 'dependency',
            hasChildren = isOp || s.graph.rows.some(x => x.kind === 'operation' && x.parentId === row.id) || (row.spans || []).length;
        const isSelected = s.selectedNode === row.id;
        const offset = Number.isFinite(row.startMs) && Number.isFinite(g.startMs) ? (row.startMs - g.startMs) / total * 100 : null;
        const width = Number.isFinite(row.durationMs) ? row.durationMs / total * 100 : null;
        const label = isOp ? `${row.message} ${row.entity}` : row.name;
        const selectedEvidence = isOp ? row.evidence : row.evidence === 'inferred' ? 'inferred' : isDep ? 'explicit' : null;
        return `<div class="graph-row ${isOp ? 'operation-row' : isDep ? 'dependency-row' : 'execution-row'} ${isSelected ? 'is-selected' : ''}" data-node="${h(row.id)}"><div class="graph-label" style="--level:${Math.min(row.level, 6)}">${hasChildren ? `<button class="collapse-button ${s.collapsed.has(row.id) ? 'collapsed' : ''}" data-action="collapse" data-id="${h(row.id)}" aria-label="${s.collapsed.has(row.id) ? 'Expand' : 'Collapse'} ${h(label)}">${icon('down', 12)}</button>` : '<span class="collapse-space"></span>'}<button class="node-label" aria-pressed="${isSelected}" data-action="select-node" data-id="${h(row.id)}" title="${h(label)}">${icon(isOp ? 'layers' : isDep ? 'globe' : row.status === 'exception' ? 'error' : 'code', isOp ? 14 : 13, `${row.status === 'exception' ? 'text-error' : isDep ? 'text-violet' : ''}`)}<span>${h(label)}</span></button>${isOp ? `<span class="node-depth" title="Observed depth">${row.depth ?? '?'}</span>` : ''}${row.mode === 'async' ? `<span class="mini-async" title="Asynchronous">${icon('bolt', 10)}</span>` : ''}</div>${s.view === 'waterfall' ? `<button class="timeline-track" data-action="select-node" data-id="${h(row.id)}" aria-label="Inspect ${h(label)}; ${formatDuration(row.durationMs)}" title="${h(label)} · ${formatDuration(row.durationMs)}${selectedEvidence ? ' · ' + selectedEvidence : ''}"><span class="grid-lines"></span>${offset !== null && width !== null ? `<span class="timeline-bar ${row.status} ${isOp ? 'operation-bar' : ''} ${isDep ? 'dependency-bar' : ''} ${selectedEvidence === 'inferred' ? 'inferred-bar' : ''} ${row.mode === 'async' ? 'async-bar' : ''}" style="left:${Math.max(0, offset)}%;width:max(5px, ${Math.max(.3, width)}%);">${isOp ? `<span>${selectedEvidence === 'inferred' ? 'inferred' : selectedEvidence === 'unresolved' ? 'unresolved' : row.mode === 'async' ? 'async' : ''}</span>` : ''}</span><span class="bar-duration ${offset + width > 80 ? 'inside-end' : ''}" style="left:${Math.min(98, offset + width)}%">${formatDuration(row.durationMs)}</span>` : '<span class="timing-unavailable">Timing unavailable</span>'}</button>` : `<button class="tree-row-details" data-action="select-node" data-id="${h(row.id)}"><span>${isOp ? evidenceBadge(row.evidence) : isDep ? evidenceBadge('explicit') : '<span class="muted">Request member</span>'}</span><span class="${row.status === 'exception' ? 'text-error' : 'muted'}">${row.status === 'exception' ? 'Exception' : row.status === 'completed' ? 'Completed scope' : 'Unknown'}</span><strong>${formatDuration(row.durationMs)}</strong></button>`}</div>`;
    }).join('')}`;
}

function renderInspector(s) {
    const row = s.currentNode,
        ex = row.kind === 'execution' ? row : row.kind === 'dependency' ? s.current.executions.find(x => x.id === row.executionId) : null;
    const title = row.kind === 'operation' ? `${row.message} ${row.entity}` : row.name;
    const tabs = row.kind === 'operation' ? [['overview', 'Overview'], ['evidence', 'Evidence']] : row.kind === 'dependency' ? [['overview', 'Overview'], ['evidence', 'Evidence']] : [['logs', 'Trace messages'], ['events', 'Events'], ['exception', 'Exception'], ['context', 'Context'], ['evidence', 'Evidence']];
    const active = tabs.some(x => x[0] === s.detailTab) ? s.detailTab : tabs[0][0];
    return `<section class="execution-inspector" tabindex="-1" aria-label="Selected execution details"><div class="inspector-heading"><div>${icon(row.kind === 'operation' ? 'layers' : row.kind === 'dependency' ? 'globe' : 'code', 16)}<strong>${h(title)}</strong><span class="inspector-type">${row.kind === 'operation' ? 'Request' : row.kind === 'dependency' ? 'Dependency' : 'Plug-in execution'}</span></div><span class="inspector-duration">${formatDuration(row.durationMs)}</span></div><div class="inspector-tabs" role="tablist" aria-label="Execution details">${tabs.map(([id, label]) => `<button role="tab" aria-selected="${active === id}" class="${active === id ? 'active' : ''}" data-action="detail-tab" data-tab="${id}">${label}${id === 'exception' && ex?.exception ? '<span class="exception-count">1</span>' : ''}</button>`).join('')}<div class="inspector-tab-actions">${active === 'logs' ? `<input class="log-search" id="log-search" placeholder="Find in trace…" aria-label="Find in trace messages" value="${h(s.logQuery)}">` : ''}${iconButton('copy', 'copy-detail', 'Copy visible details')}</div></div><div class="inspector-content" id="inspector-content">${active === 'exception' ? errorNav(s) : ''}${active === 'logs' ? renderLogs(s, ex) : active === 'events' ? renderEvents(s, ex) : active === 'exception' ? renderException(s, ex) : active === 'context' ? renderContext(s, ex) : active === 'evidence' ? renderEvidence(s, row) : renderNodeOverview(s, row)}</div></section>`;
}

function renderLogs(s, ex) {
    const text = payloadText(ex, s.settings.access);
    if (text === null) return `<div class="payload-warning">${icon('lock', 22)}<div><strong>Trace text ${s.settings.access === 'metadata' || ex.payloadState === 'restricted' ? 'restricted' : 'unavailable'}</strong><p>${s.settings.access === 'metadata' ? 'Metadata-only preview hides trace bodies and exceptions. This is a UI simulation, not an authentication boundary.' : ex.payloadState === 'restricted' ? 'This sample models a trace body that is not readable by the current identity.' : 'This import did not include a message block. It may be missing, empty, or unavailable to the exporting identity.'}</p></div></div>`;
    const lines = text.split('\n').map((text, index) => ({
        text,
        index
    })).filter(x => !s.logQuery || x.text.toLowerCase().includes(s.logQuery.toLowerCase()));
    return `<div class="log-meta"><span>${icon('list', 12)} Raw trace · line order preserved</span><span>${lines.length} of ${text.split('\n').length} lines · no per-line timestamps assumed</span></div><div class="log-console">${lines.length ? lines.map(({
                                                                                                                                                                                                                                                                   text,
                                                                                                                                                                                                                                                                   index
                                                                                                                                                                                                                                                               }) => `<div class="log-line ${/exception|reject|throw|422|failed/i.test(text) ? 'error-line' : ''}"><span class="line-number">${String(index + 1).padStart(2, '0')}</span><code>${highlightText(text, s.logQuery)}</code></div>`).join('') : '<div class="log-no-match">No trace lines match this search.</div>'}</div>`;
}

function highlightText(text, query) {
    if (!query) return h(text);
    const q = query.toLowerCase(), t = text.toLowerCase();
    let at = 0, out = '', found;
    while ((found = t.indexOf(q, at)) >= 0) {
        out += h(text.slice(at, found)) + `<mark>${h(text.slice(found, found + q.length))}</mark>`;
        at = found + q.length;
    }
    return out + h(text.slice(at));
}

function renderException(s, ex) {
    if (s.settings.access === 'metadata' || ex?.payloadState === 'restricted') return '<div class="inline-notice">Exception text is hidden in metadata-only preview.</div>';
    if (!ex?.exception) return '<div class="inline-notice">No exception was recorded for this execution. This alone does not establish transaction success.</div>';
    return `<div class="exception-summary">${icon('error', 16)}<strong>Recorded exception</strong><span>Not automatically classified as root cause</span></div><pre class="exception-stack">${h(ex.exception)}</pre>`;
}

function kv(label, value, code = false) {
    return `<div class="kv-item"><dt>${label}</dt><dd class="${code ? 'mono' : ''}">${h(value ?? 'Not captured')}</dd></div>`;
}

function renderContext(s, ex) {
    return `<dl class="context-grid">${kv('Plug-in type', ex.typeName, true)}${kv('Correlation ID', ex.correlationId, true)}${kv('Operation', ex.message + ' · ' + ex.entity)}${kv('Business reference', s.current.businessReference, true)}${kv('Customer', s.current.customer)}${kv('Record ID', ex.recordId, true)}${kv('Initiating user', ex.initiatingUser)}${kv('Initiating user ID', ex.initiatingUserId, true)}${kv('Async job ID', ex.asyncJobId, true)}${kv('Log created', utcLabel(ex.createdAt))}${kv('Constructor start', utcLabel(ex.constructorStart))}${kv('Constructor duration', formatDuration(ex.constructorMs))}${kv('Request ID', ex.requestId, true)}${kv('Trace-log ID', ex.id, true)}${kv('Step ID', ex.stepId, true)}${kv('Execution start', utcLabel(ex.startedAt))}${kv('Execution duration', formatDuration(ex.durationMs))}${kv('Depth / mode', `${ex.depth ?? '?'} / ${ex.mode}`)}${kv('Pipeline stage', ex.stage === null ? 'Not captured' : `${ex.stage} · ${ex.stage === 10 ? 'PreValidation' : ex.stage === 20 ? 'PreOperation' : 'PostOperation'}`)}${kv('Stage provenance', ex.stageSource === 'instrumentation' ? 'Captured by instrumentation (sample)' : ex.stageSource === 'current-registration' ? 'Current registration; historical accuracy unproven' : 'Not available in native trace record')}${kv('Assembly version', ex.version)}${kv('Outcome', ex.status === 'completed' ? 'Scope completed; transaction commit unknown' : ex.status === 'exception' ? 'Exception observed' : 'Unknown')}${kv('Source', ex.source === 'enhanced' ? 'Synthetic instrumented fixture' : 'Native trace shape')}</dl>`;
}

function renderEvidence(s, row) {
    const op = row.kind === 'operation' ? row : s.graph.operations.find(x => x.executions.some(e => e.id === (row.executionId || row.id)));
    const evidence = row.kind === 'dependency' ? 'explicit' : op?.evidence || 'unresolved';
    const parent = row.kind === 'dependency' ? s.current.executions.find(e => e.id === row.executionId) : op?.parentId ? s.current.executions.find(e => e.id === op.parentId) : null;
    return `<div class="evidence-detail"><div class="evidence-head">${evidenceBadge(evidence)}<strong>${evidence === 'explicit' ? 'Captured parent identity' : evidence === 'inferred' ? 'Compatible timing and depth' : evidence === 'root' ? 'Top-level observed operation' : 'Relationship not established'}</strong></div><p>${h(row.kind === 'dependency' ? 'The synthetic instrumentation fixture explicitly attaches this dependency to its execution scope.' : op?.reason || 'The instrumentation fixture records an explicit parent execution ID. The native trace table alone does not supply this relationship.')}</p><dl class="evidence-grid">${kv('Grouping evidence', op?.requestId ? 'Same environment + correlation + request ID' : 'No request ID; isolated operation')}${kv('Parent execution', parent?.name || 'No parent selected')}${kv('Candidate parents', op?.candidates?.length ? op.candidates.map(id => s.current.executions.find(x => x.id === id)?.name || id).join(', ') : 'None')}${kv('Algorithm', s.graph.version)}</dl>${evidenceLinks(s, row, op, parent)}<div class="inline-footnote">Depth is call-stack evidence, not a parent identifier. Missing records remain missing. No synthetic execution is inserted.</div></div>`;
}

function renderNodeOverview(s, row) {
    return `<dl class="context-grid">${kv(row.kind === 'dependency' ? 'Dependency' : 'Operation', row.kind === 'dependency' ? row.target : `${row.message} ${row.entity}`)}${kv('Observed interval', formatDuration(row.durationMs))}${kv('Mode', row.mode)}${kv('Request ID', row.requestId, true)}${row.kind === 'dependency' ? kv('Response status', row.code) : kv('Executions', row.executions.length)}${kv('Timing meaning', row.kind === 'dependency' ? 'Measured dependency span (synthetic fixture)' : 'Earliest observed start to latest observed end; not platform request duration')}</dl>`;
}

function executionTable(s) {
    const list = [...s.current.executions].sort((a, b) => s.execOrder === 'duration' ? (b.durationMs ?? -1) - (a.durationMs ?? -1) : s.execOrder === 'depth' ? (a.depth ?? Infinity) - (b.depth ?? Infinity) : (a.startMs ?? Infinity) - (b.startMs ?? Infinity));
    return `<table class="exec-grid"><thead><tr><th>Plug-in</th><th>Operation</th><th>Depth</th><th>Mode</th><th>Start UTC</th><th>Duration</th><th>Outcome</th></tr></thead><tbody>${list.map(e => `<tr class="${e.id === s.selectedNode ? 'picked' : ''}"><td><button data-action="select-node" data-id="${h(e.id)}" aria-pressed="${e.id === s.selectedNode}">${h(e.name)}</button></td><td>${h(e.message + ' ' + e.entity)}</td><td>${e.depth ?? '?'}</td><td>${h(e.mode)}</td><td>${timeLabel(e.startedAt)}</td><td>${formatDuration(e.durationMs)}</td><td>${statusBadge(e.status, true)}</td></tr>`).join('')}</tbody></table>`;
}

function orderedErrors() {
    return state.current.executions.filter(e => e.status === 'exception').sort((a, b) => ((a.startMs ?? Infinity) + (a.durationMs ?? Infinity)) - ((b.startMs ?? Infinity) + (b.durationMs ?? Infinity)));
}

function errorNav(s) {
    const list = orderedErrors(), i = list.findIndex(x => x.id === s.selectedNode);
    if (list.length < 2) return '';
    return `<div class="error-nav">${button('Previous', 'prev-error', '', 'text-btn')}<span>${i >= 0 ? (i + 1) + ' of ' + list.length + ' exceptions' : list.length + ' recorded exceptions'}</span>${button('Next', 'next-error', '', 'text-btn')}</div>`;
}

function evidenceLinks(s, row, op, parent) {
    const link = (x, role) => `<button data-action="follow-link" data-id="${h(x.id)}"><small>${role}</small><b>${h(x.name || x.message + ' ' + x.entity)}</b><span>D${x.depth ?? '?'} · ${formatDuration(x.durationMs)}</span>${icon('arrow', 15)}</button>`;
    const caller = parent ? link(parent, op?.evidence === 'inferred' ? 'Possible caller' : 'Recorded caller') : '';
    const candidates = parent ? '' : (op?.candidates || []).map(id => s.current.executions.find(x => x.id === id)).filter(Boolean).map(x => link(x, 'Candidate')).join('');
    const children = row.kind === 'operation' ? row.executions.map(x => link(x, 'Request member')) : s.graph.operations.filter(o => o.parentId === row.id).map(x => link(x, x.evidence === 'inferred' ? 'Possible child' : 'Nested request'));
    return `<div class="evidence-links">${caller}${candidates}${children.join('')}</div>`;
}
