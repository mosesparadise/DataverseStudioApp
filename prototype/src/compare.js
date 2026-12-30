// Compare two complete, visible correlations from one active account.
// Row matching describes two observations. It never modifies the causal graph.
function comparisonRoot(g) {
    if (!isGuid(g?.correlationId)) return null;
    const roots = g.executions.filter(e => e.depth === 1);
    const first = roots[0];
    if (roots.some(e => e.message !== first.message || e.entity !== first.entity || e.mode !== first.mode)) return null;
    if (!first || !['sync', 'async'].includes(first.mode) || !first.message || !first.entity ||
        [first.message, first.entity].includes('Unknown')) return null;
    return JSON.stringify([first.message, first.entity, first.mode, g.coverage || 'unknown', g.source]);
}

function comparableGroups(s, selected) {
    const signature = comparisonRoot(selected);
    if (!signature || selected.envId !== s.envId) return [];
    return s.environmentGroups.filter(g => g.id !== selected.id && g.correlationId !== selected.correlationId && g.envId === selected.envId && comparisonRoot(g) === signature)
        .sort((a, b) => Number(b.id === selected.compareId) - Number(a.id === selected.compareId) ||
            Number(b.status === 'completed') - Number(a.status === 'completed') ||
            Math.abs(a.startMs - selected.startMs) - Math.abs(b.startMs - selected.startMs));
}

function pairedExecutions(baseline, selected) {
    function keyRows(g) {
        const counts = new Map();
        const rows = new Map();
        for (const row of g.executions) {
            const id = JSON.stringify([row.typeName, row.message, row.entity, row.mode]);
            const ordinal = (counts.get(id) || 0) + 1;
            counts.set(id, ordinal);
            rows.set(id + ':' + ordinal, {row, ordinal});
        }
        return rows;
    }

    const left = keyRows(baseline), right = keyRows(selected);
    return Array.from(new Set([...left.keys(), ...right.keys()]), key => {
        const a = left.get(key)?.row, b = right.get(key)?.row;
        const diff = Number.isFinite(a?.durationMs) && Number.isFinite(b?.durationMs) ? b.durationMs - a.durationMs : null;
        const changedVersion = !!(a?.version && b?.version && a.version !== b.version);
        const change = !a ? 'Added' : !b ? 'Removed' : changedVersion ? 'Version changed' :
            a.status !== b.status ? 'Outcome changed' : diff === null ? 'Unknown timing' : diff ? 'Timing changed' : 'Unchanged';
        return {a, b, diff, change, changedVersion, ordinal: (left.get(key) || right.get(key)).ordinal};
    });
}

function resetComparison(s) {
    s.compareId = s.current?.id || s.environmentGroups[0]?.id || null;
    s.compareBase = null;
    s.compareQuery = '';
    s.compareZoom = 1;
    s.changesOnly = false;
}

function comparisonDuration(g, sync = false) {
    const rows = sync ? g.executions.filter(e => e.mode === 'sync') : g.executions;
    if (!rows.length || rows.some(e => !Number.isFinite(e.startMs) || !Number.isFinite(e.durationMs))) return null;
    return observedInterval(rows).durationMs;
}

function durationChange(diff, base) {
    if (!Number.isFinite(diff)) return '<span class="v4-muted">Unknown</span>';
    const sign = diff > 0 ? '+' : diff < 0 ? '−' : '';
    const percent = base > 0 && diff ? ' (' + sign + Math.abs(100 * diff / base).toFixed(1) + '%)' : '';
    return `<span class="v4-change ${diff > 0 ? 'up' : diff < 0 ? 'down' : ''}">${sign}${formatDuration(Math.abs(diff))}${percent}</span>`;
}

function comparisonPicker(g) {
    return [g.id, [g.title, g.businessReference, shortId(g.correlationId), utcLabel(g.executions[0].startedAt), formatDuration(comparisonDuration(g))].filter(Boolean).join(' · ')];
}

function comparisonCard(group, role) {
    const first = group.executions.find(e => e.depth === 1) || group.executions[0];
    return `<article class="surface v4-side"><div class="v4-labelrow"><div class="eyebrow">${role}</div>${statusBadge(group.status, true)}</div>
        <h2>${h(group.title)}</h2><div class="v4-id">${h(group.businessReference || group.scenario || 'Trace')} · ${h(utcLabel(first.startedAt))}</div>
        <div class="v4-row-kpis"><span><b>${formatDuration(comparisonDuration(group))}</b>Total span</span>
        <span><b>${formatDuration(comparisonDuration(group, true))}</b>Sync window</span>
        <span><b>${group.executions.length}</b>Executions</span>
        <span><b>${group.status === 'unknown' && !group.exceptionCount ? '—' : group.exceptionCount}</b>Exceptions</span></div>
        <div class="v4-labelrow"><code>${h(group.correlationId || 'Uncorrelated')}</code>${button('Inspect', 'open-group', 'arrow', 'text-btn', `data-id="${h(group.id)}"`)}</div></article>`;
}

function comparisonCell(g, ex, scale, which) {
    if (!ex) return '<div class="v4-absent">Absent</div>';
    const timed = Number.isFinite(ex.startMs) && Number.isFinite(g.startMs) && Number.isFinite(ex.durationMs);
    const left = timed ? Math.max(0, (ex.startMs - g.startMs) * 100 / scale) : 0;
    const width = timed ? Math.max(.5, Math.min(100 - left, ex.durationMs * 100 / scale)) : 0;
    return `<button data-action="compare-inspect" data-group="${h(g.id)}" data-id="${h(ex.id)}" class="v4-lane ${which} ${ex.status === 'exception' ? 'failed' : ''}" title="Inspect ${h(ex.typeName)} · ${h(ex.status)}">
        <span><small>${ex.version ? 'v' + h(ex.version) : 'Version unknown'}${ex.status === 'exception' ? ' · Exception' : ''}</small><b>${formatDuration(ex.durationMs)}</b></span>
        <i>${timed ? `<u style="left:${left}%;width:${width}%"></u>` : ''}</i></button>`;
}

function renderCompare(s) {
    const selected = s.compareId ? s.index.get(s.compareId) : s.current || s.environmentGroups[0];
    const heading = pageHeading('OBSERVABILITY', 'Compare', 'Compare two runs of the same operation in the active environment.',
        button('Trace Explorer', 'nav-explorer', 'activity', 'secondary'));
    if (!selected) return heading + emptyState('No selected trace available', 'Choose a visible investigation in Trace Explorer to start a comparison.', 'nav-explorer', 'Trace Explorer', 'activity');
    const pool = comparableGroups(s, selected);
    const baseline = s.compareBase ? pool.find(x => x.id === s.compareBase) : pool[0];
    s.compareBase = baseline?.id || null;
    s.compareId = selected.id;
    const q = (s.compareQuery || '').trim().toLowerCase();
    const matches = g => !q || [g.title, g.correlationId, g.businessReference, g.customer, g.scenario].join(' ').toLowerCase().includes(q);
    const options = (items, current) => {
        const all = items.filter(matches);
        if (current && !all.includes(current)) all.unshift(current);
        return all.map(comparisonPicker);
    };
    const picker = `<section class="surface v4-pickers"><div class="search-field">${icon('search', 16)}<input type="search" id="compare-query" aria-label="Find correlations" autocomplete="off" value="${h(s.compareQuery || '')}" placeholder="Find by correlation ID, operation or business reference"></div>
        <div class="v4-pair"><div><label for="compare-base">Baseline · ${pool.filter(matches).length} matching</label>
        ${selectControl('compare-base', baseline?.id || '', baseline ? options(pool, baseline) : [['', 'No comparable baseline']], 'Baseline', baseline ? '' : 'disabled')}</div>
        ${iconButton('sort', 'compare-swap', 'Swap baseline and selection', baseline ? '' : 'disabled')}
        <div><label for="compare-current">Selected investigation</label>${selectControl('compare-current', selected.id, options(s.environmentGroups, selected), 'Selected investigation')}</div></div>
        <p>Baselines match the root message, table, execution mode, source and coverage. The current pair stays pinned while you search.</p></section>`;
    if (!baseline) return heading + picker + `<div class="surface v4-unavailable">${icon('info', 20)}<h2>No comparable baseline</h2><p>Choose another investigation or load a second run with the same operation and capture conditions. A missing root or unknown mode prevents matching.</p>${button('Inspect selected trace', 'open-group', 'arrow', 'secondary', `data-id="${h(selected.id)}"`)}</div>`;
    const elapsed = comparisonDuration(selected), baseTime = comparisonDuration(baseline);
    const delta = Number.isFinite(baseTime) && Number.isFinite(elapsed) ? elapsed - baseTime : null;
    const selectedSync = comparisonDuration(selected, true), baseSync = comparisonDuration(baseline, true);
    const syncDelta = Number.isFinite(selectedSync) && Number.isFinite(baseSync) ? selectedSync - baseSync : null;
    const scale = Math.max(1, selected.durationMs || 0, baseline.durationMs || 0);
    const all = pairedExecutions(baseline, selected);
    const changes = all.filter(r => r.change !== 'Unchanged');
    const rows = s.changesOnly ? changes : all;
    const versionCount = all.filter(r => r.changedVersion).length;
    const axis = () => `<div class="v4-axis"><span>0 ms</span><span>${formatDuration(scale / 2)}</span><span>${formatDuration(scale)}</span></div>`;
    return heading + picker + `<div class="v4-cards">${comparisonCard(baseline, 'Baseline')}${comparisonCard(selected, 'Selected investigation')}</div>
        <section class="surface v4-comparison"><div class="section-title"><div><h2>Execution changes</h2><p>Total span ${durationChange(delta, baseTime)} · Sync ${durationChange(syncDelta, baseSync)} · ${versionCount} version changes · ${changes.length} of ${all.length} rows differ or have incomplete timing</p></div>
        <div class="v4-actions"><label><input type="checkbox" id="compare-changes" ${s.changesOnly ? 'checked' : ''}> Changes only</label>
        ${iconButton('minus', 'compare-out', 'Zoom out', s.compareZoom <= 1 ? 'disabled' : '')}<b>${s.compareZoom}×</b>${iconButton('plus', 'compare-in', 'Zoom in', s.compareZoom >= 4 ? 'disabled' : '')}</div></div>
        <div id="v4-panes" role="region" tabindex="0" aria-label="Synchronized waterfalls">
        <div class="v4-compare-grid" style="--compare-size:${100 * s.compareZoom}%">
        <div class="v4-compare-row v4-cols"><div>Plug-in / operation</div><div>Baseline${axis()}</div><div>Selected${axis()}</div><div>Selected − baseline</div></div>
        ${rows.map(r => {
        const ex = r.a || r.b;
        return `<div class="v4-compare-row"><div title="${h(ex.typeName)}"><strong>${h(ex.name)}${r.ordinal > 1 ? ' #' + r.ordinal : ''}</strong><small>${h(ex.message)} · ${h(ex.entity)} · ${h(ex.mode)}</small></div>
                ${comparisonCell(baseline, r.a, scale, 'base')}${comparisonCell(selected, r.b, scale, 'selection')}
                <div>${r.a && r.b ? durationChange(r.diff, r.a.durationMs) : '—'}<small>${h(r.change)}</small></div></div>`;
    }).join('')}</div></div>
        ${!rows.length ? '<p class="v4-foot">No changes in the captured executions.</p>' : ''}
        <p class="v4-foot">Both timelines start at the first observed execution and use one time scale. Rows align by full plug-in type, message, table, mode and call order. Repeated calls and incomplete capture can make alignment uncertain. Select a bar to inspect it. Overlapping durations cannot be added to infer elapsed time. Differences alone do not establish a regression.</p></section>`;
}

function compareAction(action, target) {
    if (!action.startsWith('compare-')) return false;
    if (action === 'compare-current') {
        navigate('compare');
        return true;
    }
    if (action === 'compare-inspect') {
        const g = state.index.get(target.dataset.group);
        if (g?.executions.some(e => e.id === target.dataset.id)) openGroup(g.id, target.dataset.id);
        return true;
    }
    if (action === 'compare-swap') [state.compareBase, state.compareId] = [state.compareId, state.compareBase];
    if (action === 'compare-in') state.compareZoom = Math.min(4, state.compareZoom * 2);
    if (action === 'compare-out') state.compareZoom = Math.max(1, state.compareZoom / 2);
    render();
    return true;
}

function compareChange(el) {
    if (el.id === 'compare-base') state.compareBase = el.value;
    else if (el.id === 'compare-current') {
        state.compareId = el.value;
        state.compareBase = null;
        state.compareQuery = '';
    } else if (el.id === 'compare-changes') state.changesOnly = el.checked;
    else return false;
    render();
    return true;
}

function compareInput(el) {
    if (el.id !== 'compare-query') return false;
    state.compareQuery = el.value;
    render();
    return true;
}
